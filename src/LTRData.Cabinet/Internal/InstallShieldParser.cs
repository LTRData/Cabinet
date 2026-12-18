using System.Text;

namespace LTRData.Cabinet.Internal;

/// <summary>Parses the header of an InstallShield cabinet set.</summary>
/// <remarks>The layout is described in docs/InstallShield-format.md.</remarks>
internal static class InstallShieldParser
{
    internal const uint Signature = 0x28635349; // ISc(
    internal const int CommonHeaderSize = 20;

    private const int FileGroupListCount = 71;
    private const int FileGroupListsOffset = 0x3E;
    private const int FileDescriptorSize = 0x57;
    private const int LegacyFileDescriptorSize = 0x2A;
    private const int FirstUnicodeVersion = 17;

    internal static int GetMajorVersion(uint version)
    {
        var major = (version >> 24) switch
        {
            1 => (int)((version >> 12) & 0x0F),
            2 or 4 => (int)((version & 0xFFFF) / 100),
            _ => -1,
        };

        // Early version 5 files store zero. Nothing is known about versions 1 to 4.
        return major is 0 or >= 5
            ? major
            : throw new CabinetFormatException($"Unsupported InstallShield cabinet version 0x{version:X8}.");
    }

    internal static InstallShieldMetadata Parse(byte[] header)
    {
        var data = new MetadataReader(header);
        var version = data.UInt32(4);
        var majorVersion = GetMajorVersion(version);
        long descriptor = data.UInt32(12);
        if (data.UInt32(16) == 0 || descriptor < CommonHeaderSize)
        {
            throw new CabinetFormatException("The InstallShield cabinet has no file list.");
        }

        var fileTable = descriptor + data.UInt32(descriptor + 0x0C);
        var directoryCount = data.Count(descriptor + 0x1C, fileTable, sizeof(uint));
        var strings = new StringTable(data, majorVersion >= FirstUnicodeVersion);

        var directories = new string[directoryCount];
        for (var i = 0; i < directories.Length; i++)
        {
            directories[i] = strings.Get(fileTable + data.UInt32(fileTable + ((long)i * sizeof(uint))));
        }

        var files = majorVersion <= 5
            ? ParseLegacyFiles(data, strings, version, descriptor, fileTable, directories)
            : ParseFiles(data, strings, descriptor, fileTable, directories);

        var groups = ParseFileGroups(data, strings, descriptor, majorVersion);
        return new InstallShieldMetadata(version, majorVersion, directories, groups, files);
    }

    private static InstallShieldFileRecord[] ParseLegacyFiles(MetadataReader data, StringTable strings,
        uint version, long descriptor, long fileTable, string[] directories)
    {
        var offsets = fileTable + ((long)directories.Length * sizeof(uint));
        var files = new InstallShieldFileRecord[data.Count(descriptor + 0x28, offsets, sizeof(uint))];

        // Records of versions before 5.2 end where the MD5 hash is stored in later ones.
        var hasMd5 = (version & 0xFFFF) >= 0x5200;

        for (var i = 0; i < files.Length; i++)
        {
            var offset = fileTable + data.UInt32(offsets + ((long)i * sizeof(uint)));
            files[i] = CreateRecord(strings, fileTable, directories,
                nameOffset: data.UInt32(offset),
                directoryIndex: data.UInt16(offset + 0x04),
                flags: (InstallShieldFileFlags)data.UInt16(offset + 0x08),
                length: data.UInt32(offset + 0x0A),
                compressedLength: data.UInt32(offset + 0x0E),
                dataOffset: data.UInt32(offset + 0x26),
                md5: hasMd5 ? data.Md5(offset + LegacyFileDescriptorSize) : null,
                attributes: data.UInt32(offset + 0x12),
                date: data.UInt16(offset + 0x16),
                time: data.UInt16(offset + 0x18),
                previousLink: null,
                volume: null);
        }

        return files;
    }

    private static InstallShieldFileRecord[] ParseFiles(MetadataReader data, StringTable strings,
        long descriptor, long fileTable, string[] directories)
    {
        var offset = fileTable + data.UInt32(descriptor + 0x2C);
        var files = new InstallShieldFileRecord[data.Count(descriptor + 0x28, offset, FileDescriptorSize)];
        for (var i = 0; i < files.Length; i++, offset += FileDescriptorSize)
        {
            files[i] = CreateRecord(strings, fileTable, directories,
                nameOffset: data.UInt32(offset + 0x3A),
                directoryIndex: data.UInt16(offset + 0x3E),
                flags: (InstallShieldFileFlags)data.UInt16(offset),
                length: data.Int64(offset + 0x02),
                compressedLength: data.Int64(offset + 0x0A),
                dataOffset: data.Int64(offset + 0x12),
                md5: data.Md5(offset + 0x1A),
                attributes: data.UInt32(offset + 0x40),
                date: data.UInt16(offset + 0x44),
                time: data.UInt16(offset + 0x46),
                previousLink: (data.Byte(offset + 0x54) & 1) != 0 ? data.UInt32(offset + 0x4C) : null,
                volume: data.UInt16(offset + 0x55));
        }

        return files;
    }

    private static InstallShieldFileRecord CreateRecord(StringTable strings, long fileTable,
        string[] directories, uint nameOffset, int directoryIndex, InstallShieldFileFlags flags,
        long length, long compressedLength, long dataOffset, byte[]? md5, uint attributes,
        ushort date, ushort time, uint? previousLink, int? volume)
    {
        var isValid = (flags & InstallShieldFileFlags.Invalid) == 0 && nameOffset != 0;
        if (isValid && directoryIndex >= directories.Length)
        {
            throw new CabinetFormatException("A file refers to an invalid directory.");
        }

        return new InstallShieldFileRecord(
            isValid ? strings.Get(fileTable + nameOffset) : string.Empty,
            isValid ? directories[directoryIndex] : string.Empty,
            isValid, flags, length, compressedLength, dataOffset, md5,
            CabinetParser.DecodeDosDateTime(date, time), (FileAttributes)attributes,
            previousLink, volume);
    }

    private static InstallShieldFileGroup[] ParseFileGroups(MetadataReader data, StringTable strings,
        long descriptor, int majorVersion)
    {
        var groups = new List<InstallShieldFileGroup>();
        var visited = new HashSet<uint>();
        var rangeOffset = majorVersion <= 5 ? 0x4C : 0x16;

        for (var i = 0; i < FileGroupListCount; i++)
        {
            var next = data.UInt32(descriptor + FileGroupListsOffset + (i * sizeof(uint)));
            while (next != 0)
            {
                if (!visited.Add(next))
                {
                    throw new CabinetFormatException("The InstallShield file group list is circular.");
                }

                var node = descriptor + next;
                var group = descriptor + data.UInt32(node + 0x04);
                groups.Add(new InstallShieldFileGroup(
                    strings.Get(descriptor + data.UInt32(group)),
                    (int)data.UInt32(group + rangeOffset),
                    (int)data.UInt32(group + rangeOffset + sizeof(uint))));

                next = data.UInt32(node + 0x08);
            }
        }

        return [.. groups];
    }

    /// <summary>Bounds checked little-endian access to the header.</summary>
    private sealed class MetadataReader(byte[] data)
    {
        internal int Length => data.Length;

        internal byte Byte(long offset) => data[Check(offset, 1)];

        internal ushort UInt16(long offset)
        {
            var i = Check(offset, sizeof(ushort));
            return (ushort)(data[i] | (data[i + 1] << 8));
        }

        internal uint UInt32(long offset)
        {
            var i = Check(offset, sizeof(uint));
            return (uint)(data[i] | (data[i + 1] << 8) | (data[i + 2] << 16) | (data[i + 3] << 24));
        }

        internal long Int64(long offset)
        {
            var value = UInt32(offset) | ((ulong)UInt32(offset + sizeof(uint)) << 32);
            return value <= long.MaxValue
                ? (long)value
                : throw new CabinetFormatException("A size or offset in the InstallShield header is invalid.");
        }

        /// <summary>Reads an element count and verifies that the elements fit in the header.</summary>
        internal int Count(long offset, long elements, int elementSize)
        {
            var count = UInt32(offset);
            return elements <= data.Length && count <= (data.Length - elements) / elementSize
                ? (int)count
                : throw new CabinetFormatException("A table in the InstallShield header is out of bounds.");
        }

        /// <summary>Reads an MD5 hash, or null if none is stored.</summary>
        internal byte[]? Md5(long offset)
        {
            var hash = data.AsSpan(Check(offset, 16), 16).ToArray();
            return Array.TrueForAll(hash, value => value == 0) ? null : hash;
        }

        internal string String(long offset, Encoding encoding, int terminatorSize)
        {
            var start = Check(offset, terminatorSize);
            for (var end = start; end <= data.Length - terminatorSize; end += terminatorSize)
            {
                if (data[end] == 0 && data[end + terminatorSize - 1] == 0)
                {
                    return encoding.GetString(data, start, end - start);
                }
            }

            throw new CabinetFormatException("A string in the InstallShield header is not null terminated.");
        }

        private int Check(long offset, int size) =>
            offset >= 0 && offset <= data.Length - size
                ? (int)offset
                : throw new CabinetFormatException("An offset in the InstallShield header is out of bounds.");
    }

    /// <summary>Reads each string once and limits the memory that overlapping strings can use.</summary>
    private sealed class StringTable(MetadataReader data, bool isUnicode)
    {
        private readonly Encoding encoding = isUnicode ? Encoding.Unicode : Encoding.GetEncoding(0);
        private readonly Dictionary<long, string> strings = [];
        private long remaining = 4L * data.Length;

        internal string Get(long offset)
        {
            if (!strings.TryGetValue(offset, out var value))
            {
                value = data.String(offset, encoding, isUnicode ? sizeof(char) : 1);
                remaining -= value.Length;
                if (remaining < 0)
                {
                    throw new CabinetFormatException("Strings in the InstallShield header overlap excessively.");
                }

                strings.Add(offset, value);
            }

            return value;
        }
    }
}

internal sealed class InstallShieldMetadata(uint version, int majorVersion, string[] directories,
    InstallShieldFileGroup[] fileGroups, InstallShieldFileRecord[] files)
{
    internal uint Version { get; } = version;
    internal int MajorVersion { get; } = majorVersion;
    internal string[] Directories { get; } = directories;
    internal InstallShieldFileGroup[] FileGroups { get; } = fileGroups;
    internal InstallShieldFileRecord[] Files { get; } = files;
}

internal sealed class InstallShieldFileRecord(string name, string directoryName, bool isValid,
    InstallShieldFileFlags flags, long length, long compressedLength, long dataOffset, byte[]? md5,
    DateTime? lastWriteTime, FileAttributes attributes, uint? previousLink, int? volume)
{
    internal string Name { get; } = name;
    internal string DirectoryName { get; } = directoryName;
    internal bool IsValid { get; } = isValid;
    internal InstallShieldFileFlags Flags { get; } = flags;
    internal long Length { get; } = length;
    internal long CompressedLength { get; } = compressedLength;
    internal long DataOffset { get; } = dataOffset;
    internal byte[]? Md5 { get; } = md5;
    internal DateTime? LastWriteTime { get; } = lastWriteTime;
    internal FileAttributes Attributes { get; } = attributes;

    /// <summary>Index of an identical file that holds the data, or null.</summary>
    internal uint? PreviousLink { get; } = previousLink;

    internal int? Volume { get; } = volume;

    internal bool IsExternal => IsValid && DataOffset == 0 && PreviousLink is null;

    /// <summary>Number of bytes stored in the volumes.</summary>
    internal long StoredLength => (Flags & InstallShieldFileFlags.Compressed) != 0 ? CompressedLength : Length;
}
