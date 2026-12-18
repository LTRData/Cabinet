using System.Diagnostics.CodeAnalysis;
using LTRData.Cabinet.Internal;

namespace LTRData.Cabinet;

/// <summary>Represents a set of InstallShield cabinet files, such as data1.hdr, data1.cab and data2.cab.</summary>
/// <remarks>
/// InstallShield cabinets share the .cab extension with Microsoft Cabinet files but are an unrelated
/// format. Use <see cref="CabinetArchive"/> for Microsoft Cabinet files.
/// </remarks>
public sealed class InstallShieldCabinet : IDisposable
{
    private readonly InstallShieldVolumeSet volumes;

    private InstallShieldCabinet(InstallShieldVolumeSet volumes, InstallShieldMetadata metadata)
    {
        this.volumes = volumes;
        Version = metadata.Version;
        MajorVersion = metadata.MajorVersion;
        Directories = Array.AsReadOnly(metadata.Directories);
        FileGroups = Array.AsReadOnly(metadata.FileGroups);

        var files = new InstallShieldFile[metadata.Files.Length];
        for (var i = 0; i < files.Length; i++)
        {
            files[i] = new InstallShieldFile(this, i, metadata.Files[i]);
        }

        Files = Array.AsReadOnly(files);
    }

    /// <summary>Format version code as stored in the header.</summary>
    public uint Version { get; }

    /// <summary>InstallShield major version. Early version 5 cabinets report zero.</summary>
    public int MajorVersion { get; }

    /// <summary>Directory names as stored. These are untrusted archive data.</summary>
    public IReadOnlyList<string> Directories { get; }

    /// <summary>File groups in the set.</summary>
    public IReadOnlyList<InstallShieldFileGroup> FileGroups { get; }

    /// <summary>All file entries, including external files and unused slots.</summary>
    public IReadOnlyList<InstallShieldFile> Files { get; }

    /// <summary>Opens the cabinet set that a header or volume file belongs to.</summary>
    /// <param name="path">
    /// Path to any file in the set, for example data1.cab or data1.hdr. Other files in the set are
    /// located in the same directory, ignoring differences in case.
    /// </param>
    /// <exception cref="FileNotFoundException">The header of the set was not found.</exception>
    /// <exception cref="CabinetFormatException">The header is malformed or not supported.</exception>
    public static InstallShieldCabinet Open(string path)
    {
        var (openVolume, baseName) = GetSiblings(path);
        return OpenCore(openVolume, baseName, isOptional: false)!;
    }

    /// <summary>Opens the cabinet set that a file belongs to if it is in InstallShield format.</summary>
    /// <param name="path">Path to any file in the set. See <see cref="Open(string)"/>.</param>
    /// <param name="cabinet">The opened cabinet set, or null if the method returns false.</param>
    /// <returns>
    /// False if the header of the set does not exist, is in another format, malformed or not
    /// supported. Other errors, such as denied access, throw exceptions. Missing volumes after the
    /// first are not detected until a file that needs them is opened.
    /// </returns>
    public static bool TryOpen(string path, [NotNullWhen(true)] out InstallShieldCabinet? cabinet)
    {
        var (openVolume, baseName) = GetSiblings(path);
        cabinet = OpenCore(openVolume, baseName, isOptional: true);
        return cabinet is not null;
    }

    /// <summary>Opens a cabinet set where files are located by a callback.</summary>
    /// <param name="openVolume">
    /// Returns a readable and seekable stream for a file in the set, or null if it does not exist.
    /// Requested names are composed of <paramref name="baseName"/>, a volume number and a lower case
    /// extension, for example data1.hdr, data1.cab and data2.cab. Volumes are requested when first
    /// needed, possibly while files are opened on different threads, but never concurrently. Returned
    /// streams are owned and disposed by the cabinet.
    /// </param>
    /// <param name="baseName">File name without volume number and extension.</param>
    /// <exception cref="FileNotFoundException">The header of the set was not found.</exception>
    /// <exception cref="CabinetFormatException">The header is malformed or not supported.</exception>
    public static InstallShieldCabinet Open(Func<string, Stream?> openVolume, string baseName = "data") =>
        OpenCore(openVolume, baseName, isOptional: false)!;

    /// <summary>Opens a cabinet set located by a callback if it is in InstallShield format.</summary>
    /// <param name="openVolume">
    /// Returns a stream for a file in the set, or null if it does not exist. See
    /// <see cref="Open(Func{string, Stream}, string)"/>. Returned streams are disposed if the method
    /// returns false.
    /// </param>
    /// <param name="cabinet">The opened cabinet set, or null if the method returns false.</param>
    /// <param name="baseName">File name without volume number and extension.</param>
    /// <returns>False in the same cases as <see cref="TryOpen(string, out InstallShieldCabinet)"/>.</returns>
    public static bool TryOpen(Func<string, Stream?> openVolume,
        [NotNullWhen(true)] out InstallShieldCabinet? cabinet, string baseName = "data")
    {
        cabinet = OpenCore(openVolume, baseName, isOptional: true);
        return cabinet is not null;
    }

    /// <summary>Closes all volumes. Streams opened from the set can no longer be read.</summary>
    public void Dispose() => volumes.Dispose();

    internal Stream OpenFile(InstallShieldFile file)
    {
        volumes.ThrowIfDisposed();

        if (!file.IsValid)
        {
            throw new InvalidOperationException("The entry is an unused slot without file data.");
        }

        var index = file.Index;
        var record = file.Record;

        // Identical files are stored once and linked together. Follow links back to the stored one.
        for (var steps = 0; record.PreviousLink is { } previous; steps++)
        {
            if (previous >= (uint)Files.Count || steps >= Files.Count)
            {
                throw new CabinetFormatException("The file has an invalid link to another file.");
            }

            index = (int)previous;
            record = Files[index].Record;

            if (!record.IsValid || record.Length != file.Length)
            {
                throw new CabinetFormatException("The file is linked to a file that does not match.");
            }
        }

        if (record.IsExternal)
        {
            throw new InvalidOperationException(
                "The file is not stored in the cabinet set. It is distributed as a separate file.");
        }

        var segments = volumes.GetSegments(index, record, MajorVersion);
        var data = new InstallShieldDataStream(volumes, segments,
            (record.Flags & InstallShieldFileFlags.Obfuscated) != 0);

        return new InstallShieldFileStream(data, record.Length,
            (record.Flags & InstallShieldFileFlags.Compressed) != 0, record.Md5);
    }

    private static InstallShieldCabinet? OpenCore(Func<string, Stream?> openVolume, string baseName,
        bool isOptional)
    {
        ThrowIfNull(openVolume, nameof(openVolume));
        ThrowIfNull(baseName, nameof(baseName));

        var volumes = new InstallShieldVolumeSet(openVolume, baseName);
        try
        {
            if (volumes.ReadMetadata(isOptional) is { } metadata)
            {
                return new InstallShieldCabinet(volumes, InstallShieldParser.Parse(metadata));
            }
        }
        catch (CabinetFormatException) when (isOptional)
        {
        }
        catch
        {
            volumes.Dispose();
            throw;
        }

        volumes.Dispose();
        return null;
    }

    private static (Func<string, Stream?> OpenVolume, string BaseName) GetSiblings(string path)
    {
        ThrowIfNull(path, nameof(path));

        var directory = Path.GetDirectoryName(Path.GetFullPath(path))
            ?? throw new ArgumentException("The path does not name a file.", nameof(path));

        var baseName = Path.GetFileNameWithoutExtension(path).TrimEnd(
            '0', '1', '2', '3', '4', '5', '6', '7', '8', '9');

        return (name => OpenSibling(directory, name), baseName);
    }

    private static Stream? OpenSibling(string directory, string name)
    {
        var path = Path.Combine(directory, name);
        if (!File.Exists(path))
        {
            if (!Directory.Exists(directory))
            {
                return null;
            }

            path = Directory.EnumerateFiles(directory).FirstOrDefault(
                file => string.Equals(Path.GetFileName(file), name, StringComparison.OrdinalIgnoreCase));

            if (path is null)
            {
                return null;
            }
        }

        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
    }

    private static void ThrowIfNull(object? value, string parameterName)
    {
        if (value is null)
        {
            throw new ArgumentNullException(parameterName);
        }
    }
}
