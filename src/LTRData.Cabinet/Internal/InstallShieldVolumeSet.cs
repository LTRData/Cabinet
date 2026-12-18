namespace LTRData.Cabinet.Internal;

/// <summary>Opens the files of an InstallShield cabinet set on demand and locates data in them.</summary>
internal sealed class InstallShieldVolumeSet(Func<string, Stream?> openVolume, string baseName) : IDisposable
{
    private const int MaximumMetadataSize = 64 * 1024 * 1024;
    private const int LegacyVolumeHeaderSize = 40;
    private const int VolumeHeaderSize = 64;
    private const long NoLastFile = 0x7FFFFFFF;

#if NET9_0_OR_GREATER
    private readonly Lock streamLock = new();
#else
    private readonly object streamLock = new();
#endif
    private readonly Dictionary<int, Volume> volumes = [];
    private volatile bool disposed;

    /// <summary>Reads the file list from the separate header file or from the first volume.</summary>
    /// <param name="isOptional">
    /// Whether to return null instead of throwing an exception if the file is missing or is not an
    /// InstallShield cabinet.
    /// </param>
    internal byte[]? ReadMetadata(bool isOptional)
    {
        using (var header = OpenStream($"{baseName}1.hdr"))
        {
            if (header is not null)
            {
                if (isOptional && !HasSignature(header))
                {
                    return null;
                }

                if (header.Length > MaximumMetadataSize)
                {
                    throw new CabinetFormatException("The InstallShield header file is too large.");
                }

                return ReadStart(header, (int)header.Length);
            }
        }

        lock (streamLock)
        {
            if (isOptional)
            {
                var stream = OpenStream(GetVolumeName(1));
                if (stream is null)
                {
                    return null;
                }

                if (!HasSignature(stream))
                {
                    stream.Dispose();
                    return null;
                }

                AddVolume(1, stream);
            }

            // File data follows the header in a volume.
            var volume = GetVolume(1);
            var size = volume.DataOffset > InstallShieldParser.CommonHeaderSize
                ? Math.Min(volume.DataOffset, volume.Stream.Length)
                : volume.Stream.Length;

            return ReadStart(volume.Stream, (int)Math.Min(size, MaximumMetadataSize));
        }
    }

    /// <summary>Finds the ranges that hold the stored data of a file.</summary>
    internal List<InstallShieldSegment> GetSegments(int fileIndex, InstallShieldFileRecord file, int majorVersion)
    {
        var segments = new List<InstallShieldSegment>();
        var remaining = file.StoredLength;
        if (remaining == 0)
        {
            return segments;
        }

        lock (streamLock)
        {
            ThrowIfDisposed();

            var isLegacy = majorVersion <= 5;
            var number = file.Volume ?? FindLegacyVolume(fileIndex);
            var volume = GetVolume(number);

            // Version 5 does not always set the flag for files that continue in the next volume.
            var isSplit = (file.Flags & InstallShieldFileFlags.Split) != 0
                || (isLegacy && fileIndex == volume.LastFileIndex && volume.LastFile.Offset != 0
                    && volume.LastFile.Length != file.CompressedLength);

            if (!isSplit)
            {
                segments.Add(CreateSegment(number, volume, file.DataOffset, remaining));
                return segments;
            }

            while (true)
            {
                var part = fileIndex == volume.LastFileIndex && volume.LastFile.Offset is not (0 or NoLastFile)
                    ? volume.LastFile
                    : fileIndex == volume.FirstFileIndex
                    ? volume.FirstFile
                    : throw new CabinetFormatException($"Volume {number} does not contain the expected file part.");

                if (part.Length <= 0 || part.Length > remaining)
                {
                    throw new CabinetFormatException($"The file part in volume {number} has an invalid size.");
                }

                segments.Add(CreateSegment(number, volume, part.Offset, part.Length));
                remaining -= part.Length;
                if (remaining == 0)
                {
                    return segments;
                }

                volume = GetVolume(++number);
            }
        }
    }

    internal void ReadExactly(Stream stream, long position, byte[] buffer, int offset, int count)
    {
        lock (streamLock)
        {
            ThrowIfDisposed();
            ReadExactlyCore(stream, position, buffer, offset, count);
        }
    }

    internal void ThrowIfDisposed()
    {
        if (disposed)
        {
            throw new ObjectDisposedException(nameof(InstallShieldCabinet));
        }
    }

    public void Dispose()
    {
        lock (streamLock)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            foreach (var volume in volumes.Values)
            {
                volume.Stream.Dispose();
            }

            volumes.Clear();
        }
    }

    private int FindLegacyVolume(int fileIndex)
    {
        for (var number = 1; ; number++)
        {
            if (fileIndex <= GetVolume(number).LastFileIndex)
            {
                return number;
            }
        }
    }

    private static InstallShieldSegment CreateSegment(int number, Volume volume, long offset, long length) =>
        offset >= InstallShieldParser.CommonHeaderSize && length <= volume.Stream.Length - offset
            ? new InstallShieldSegment(volume.Stream, offset, length)
            : throw new CabinetFormatException($"The file data is outside of volume {number}.");

    private Volume GetVolume(int number)
    {
        if (volumes.TryGetValue(number, out var volume))
        {
            return volume;
        }

        var name = GetVolumeName(number);
        return AddVolume(number, OpenStream(name)
            ?? throw new FileNotFoundException($"The InstallShield cabinet volume {name} was not found.", name));
    }

    private Volume AddVolume(int number, Stream stream)
    {
        try
        {
            var volume = ReadVolume(stream);
            volumes.Add(number, volume);
            return volume;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private string GetVolumeName(int number) => $"{baseName}{number}.cab";

    private static bool HasSignature(Stream stream)
    {
        stream.Position = 0;
        return CabinetFormatDetector.Detect(stream) == CabinetFormat.InstallShield;
    }

    private Stream? OpenStream(string name)
    {
        var stream = openVolume(name);
        if (stream is { CanRead: false } or { CanSeek: false })
        {
            stream.Dispose();
            throw new NotSupportedException("InstallShield cabinet volumes must be readable and seekable.");
        }

        return stream;
    }

    private static Volume ReadVolume(Stream stream)
    {
        var common = ReadStart(stream, InstallShieldParser.CommonHeaderSize);
        var isLegacy = InstallShieldParser.GetMajorVersion(ReadUInt32(common, 4)) <= 5;
        var header = new byte[isLegacy ? LegacyVolumeHeaderSize : VolumeHeaderSize];
        ReadExactlyCore(stream, common.Length, header, 0, header.Length);

        // Both layouts: data offset, file indexes, then offset, expanded size and compressed size
        // of the first and last file. The expanded size can be that of the whole file even when
        // the volume only holds a part of it, so only the compressed size is used.
        return isLegacy
            ? new Volume(stream, ReadUInt32(header, 0), ReadUInt32(header, 8), ReadUInt32(header, 12),
                (ReadUInt32(header, 16), ReadUInt32(header, 24)),
                (ReadUInt32(header, 28), ReadUInt32(header, 36)))
            : new Volume(stream, ReadInt64(header, 0), ReadUInt32(header, 8), ReadUInt32(header, 12),
                (ReadInt64(header, 16), ReadInt64(header, 32)),
                (ReadInt64(header, 40), ReadInt64(header, 56)));
    }

    /// <summary>Reads the beginning of a file and verifies the signature.</summary>
    private static byte[] ReadStart(Stream stream, int count)
    {
        if (count < InstallShieldParser.CommonHeaderSize)
        {
            throw new CabinetFormatException("Unexpected end of InstallShield cabinet data.");
        }

        var buffer = new byte[count];
        ReadExactlyCore(stream, 0, buffer, 0, count);
        return ReadUInt32(buffer, 0) == InstallShieldParser.Signature
            ? buffer
            : throw new CabinetFormatException("The stream does not contain an InstallShield cabinet.");
    }

    private static void ReadExactlyCore(Stream stream, long position, byte[] buffer, int offset, int count)
    {
        stream.Position = position;
        while (count > 0)
        {
            var read = stream.Read(buffer, offset, count);
            if (read == 0)
            {
                throw new CabinetFormatException("Unexpected end of InstallShield cabinet data.");
            }

            offset += read;
            count -= read;
        }
    }

    private static uint ReadUInt32(byte[] buffer, int offset) =>
        (uint)(buffer[offset] | (buffer[offset + 1] << 8) | (buffer[offset + 2] << 16) | (buffer[offset + 3] << 24));

    private static long ReadInt64(byte[] buffer, int offset)
    {
        var value = ReadUInt32(buffer, offset) | ((ulong)ReadUInt32(buffer, offset + sizeof(uint)) << 32);
        return value <= long.MaxValue
            ? (long)value
            : throw new CabinetFormatException("A size or offset in an InstallShield volume header is invalid.");
    }

    private sealed class Volume(Stream stream, long dataOffset, uint firstFileIndex, uint lastFileIndex,
        (long Offset, long Length) firstFile, (long Offset, long Length) lastFile)
    {
        internal Stream Stream { get; } = stream;
        internal long DataOffset { get; } = dataOffset;
        internal uint FirstFileIndex { get; } = firstFileIndex;
        internal uint LastFileIndex { get; } = lastFileIndex;
        internal (long Offset, long Length) FirstFile { get; } = firstFile;
        internal (long Offset, long Length) LastFile { get; } = lastFile;
    }
}

/// <summary>A range of stored file data in one volume.</summary>
internal sealed class InstallShieldSegment(Stream stream, long offset, long length)
{
    internal Stream Stream { get; } = stream;
    internal long Offset { get; } = offset;
    internal long Length { get; } = length;
}
