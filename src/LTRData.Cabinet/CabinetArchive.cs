using System.Diagnostics.CodeAnalysis;
using LTRData.Cabinet.Internal;

namespace LTRData.Cabinet;

/// <summary>Represents a parsed Microsoft Cabinet archive.</summary>
public sealed class CabinetArchive : IDisposable
{
    private readonly Stream originalStream;
    private readonly Stream backingStream;
    private readonly bool leaveOpen;
    private readonly string? temporaryPath;
#if NET9_0_OR_GREATER
    private readonly Lock streamLock = new();
#else
    private readonly object streamLock = new();
#endif
    private bool disposed;

    private CabinetArchive(Stream originalStream, Stream backingStream,
        CabinetOptions options, string? temporaryPath, ParsedCabinet parsed)
    {
        this.originalStream = originalStream;
        this.backingStream = backingStream;
        leaveOpen = options.LeaveOpen;
        this.temporaryPath = temporaryPath;
        CabinetSize = parsed.CabinetSize;
        MajorVersion = parsed.MajorVersion;
        MinorVersion = parsed.MinorVersion;
        Flags = parsed.Flags;
        SetId = parsed.SetId;
        CabinetIndex = parsed.CabinetIndex;
        DataReserveSize = parsed.DataReserveSize;
        ReservedData = parsed.ReservedData;
        PreviousCabinet = parsed.PreviousCabinet;
        PreviousDisk = parsed.PreviousDisk;
        NextCabinet = parsed.NextCabinet;
        NextDisk = parsed.NextDisk;
        Folders = Array.AsReadOnly(parsed.Folders);
        Files = Array.AsReadOnly(parsed.Files);

        foreach (CabinetFile file in parsed.Files)
        {
            file.Attach(this);
        }
    }

    public uint CabinetSize { get; }
    public byte MajorVersion { get; }
    public byte MinorVersion { get; }
    public ushort Flags { get; }
    public ushort SetId { get; }
    public ushort CabinetIndex { get; }
    public byte DataReserveSize { get; }
    public ReadOnlyMemory<byte> ReservedData { get; }
    public string? PreviousCabinet { get; }
    public string? PreviousDisk { get; }
    public string? NextCabinet { get; }
    public string? NextDisk { get; }
    public IReadOnlyList<CabinetFolder> Folders { get; }
    public IReadOnlyList<CabinetFile> Files { get; }

    /// <summary>Opens a Microsoft Cabinet file.</summary>
    /// <exception cref="CabinetFormatException">The data is not a supported Microsoft Cabinet file.</exception>
    public static CabinetArchive Open(Stream stream, CabinetOptions? options = null) =>
        OpenCore(stream, options, isOptional: false)!;

    /// <summary>Opens a Microsoft Cabinet file.</summary>
    /// <exception cref="CabinetFormatException">The data is not a supported Microsoft Cabinet file.</exception>
    public static async Task<CabinetArchive> OpenAsync(Stream stream,
        CabinetOptions? options = null, CancellationToken cancellationToken = default) =>
        (await OpenCoreAsync(stream, options, isOptional: false, cancellationToken).ConfigureAwait(false))!;

    /// <summary>Opens a Microsoft Cabinet file if the data is in that format.</summary>
    /// <param name="stream">
    /// Cabinet data. If the method returns false, the stream remains open and the position of a
    /// seekable stream is restored. A stream that is not seekable has then been read to its end. Use
    /// <see cref="CabinetFormatDetector"/> with the first bytes to avoid that.
    /// </param>
    /// <param name="archive">The opened archive, or null if the method returns false.</param>
    /// <param name="options">Input ownership and buffering options.</param>
    /// <returns>
    /// False if the data is in another format, malformed or not supported. Other errors, such as
    /// failures to read the stream, throw exceptions.
    /// </returns>
    public static bool TryOpen(Stream stream, [NotNullWhen(true)] out CabinetArchive? archive,
        CabinetOptions? options = null)
    {
        archive = OpenCore(stream, options, isOptional: true);
        return archive is not null;
    }

    /// <summary>Opens a Microsoft Cabinet file if the data is in that format.</summary>
    /// <returns>The opened archive, or null in the cases where <see cref="TryOpen"/> returns false.</returns>
    public static Task<CabinetArchive?> TryOpenAsync(Stream stream,
        CabinetOptions? options = null, CancellationToken cancellationToken = default) =>
        OpenCoreAsync(stream, options, isOptional: true, cancellationToken);

    private static CabinetArchive? OpenCore(Stream stream, CabinetOptions? options, bool isOptional)
    {
        ValidateInput(stream);
        options ??= new CabinetOptions();
        ValidateOptions(options);

        long? start = stream.CanSeek ? stream.Position : null;
        Stream? backing = null;
        string? path = null;
        try
        {
            backing = SeekableInput.Create(stream, options, out path);
            if (!isOptional || CabinetFormatDetector.Detect(backing) == CabinetFormat.Microsoft)
            {
                return new CabinetArchive(stream, backing, options, path, CabinetParser.Parse(backing));
            }
        }
        catch (CabinetFormatException) when (isOptional)
        {
        }
        catch
        {
            ReleaseBacking(stream, backing, path);
            throw;
        }

        ReleaseBacking(stream, backing, path);
        RestorePosition(stream, start);
        return null;
    }

    private static async Task<CabinetArchive?> OpenCoreAsync(Stream stream, CabinetOptions? options,
        bool isOptional, CancellationToken cancellationToken)
    {
        ValidateInput(stream);
        options ??= new CabinetOptions();
        ValidateOptions(options);

        long? start = stream.CanSeek ? stream.Position : null;
        Stream? backing = null;
        string? path = null;
        try
        {
            (backing, path) = await SeekableInput.CreateAsync(stream, options, cancellationToken)
                .ConfigureAwait(false);
            if (!isOptional || CabinetFormatDetector.Detect(backing) == CabinetFormat.Microsoft)
            {
                return new CabinetArchive(stream, backing, options, path, CabinetParser.Parse(backing));
            }
        }
        catch (CabinetFormatException) when (isOptional)
        {
        }
        catch
        {
            ReleaseBacking(stream, backing, path);
            throw;
        }

        ReleaseBacking(stream, backing, path);
        RestorePosition(stream, start);
        return null;
    }

    private static void ValidateInput(Stream stream)
    {
#if NET6_0_OR_GREATER
        ArgumentNullException.ThrowIfNull(stream);
#else
        if (stream is null)
        {
            throw new ArgumentNullException(nameof(stream));
        }
#endif

        if (!stream.CanRead)
        {
            throw new ArgumentException("The stream must be readable.", nameof(stream));
        }
    }

    private static void ReleaseBacking(Stream stream, Stream? backing, string? path)
    {
        if (backing is not null && !ReferenceEquals(backing, stream))
        {
            backing.Dispose();
        }

        DeleteTemporary(path);
    }

    private static void RestorePosition(Stream stream, long? position)
    {
        if (position is { } value)
        {
            stream.Position = value;
        }
    }

    internal Stream OpenFile(CabinetFile file)
    {
        ThrowIfDisposed();

        if (!ReferenceEquals(file.Archive, this))
        {
            throw new ArgumentException("The file does not belong to this cabinet.", nameof(file));
        }

        if (file.ContinuesFromPreviousCabinet || file.ContinuesToNextCabinet)
        {
            throw new NotSupportedException("Files spanning multiple cabinets are not supported.");
        }

        if (file.FolderIndex >= Folders.Count)
        {
            throw new CabinetFormatException("The file refers to an invalid cabinet folder.");
        }

        var folderStream = new CabinetFolderStream(this, Folders[file.FolderIndex]);
        return new CabinetFileStream(folderStream, file.FolderOffset, file.Length);
    }

    internal void ReadExactly(long position, byte[] buffer, int offset, int count)
    {
        lock (streamLock)
        {
            ThrowIfDisposed();
            backingStream.Position = position;

            while (count > 0)
            {
                int read = backingStream.Read(buffer, offset, count);
                if (read == 0)
                {
                    throw new CabinetFormatException("Unexpected end of cabinet data.");
                }

                offset += read;
                count -= read;
            }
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
            if (!ReferenceEquals(backingStream, originalStream))
            {
                backingStream.Dispose();
            }

            if (!leaveOpen)
            {
                originalStream.Dispose();
            }
        }

        DeleteTemporary(temporaryPath);
    }

    private static void ValidateOptions(CabinetOptions options)
    {
        if (options.MemoryBufferThreshold < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Invalid memory buffer threshold.");
        }
    }

    private void ThrowIfDisposed()
    {
#if NET7_0_OR_GREATER
        ObjectDisposedException.ThrowIf(disposed, this);
#else
        if (disposed)
        {
            throw new ObjectDisposedException(nameof(CabinetArchive));
        }
#endif
    }

    private static void DeleteTemporary(string? path)
    {
        if (path is null)
        {
            return;
        }

        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
