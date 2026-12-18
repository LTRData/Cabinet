using LTRData.Cabinet.Internal;

namespace LTRData.Cabinet;

/// <summary>A file described by an InstallShield cabinet set.</summary>
public sealed class InstallShieldFile
{
    private readonly InstallShieldCabinet cabinet;
    private readonly InstallShieldFileRecord record;

    internal InstallShieldFile(InstallShieldCabinet cabinet, int index, InstallShieldFileRecord record)
    {
        this.cabinet = cabinet;
        Index = index;
        this.record = record;
    }

    /// <summary>Index of the file in <see cref="InstallShieldCabinet.Files"/>.</summary>
    public int Index { get; }

    /// <summary>File name without directory. Empty for entries that are not valid.</summary>
    /// <remarks>Names are untrusted archive data. See <see cref="FullName"/>.</remarks>
    public string Name => record.Name;

    /// <summary>Directory name, or an empty string for the root directory.</summary>
    /// <remarks>Names are untrusted archive data. See <see cref="FullName"/>.</remarks>
    public string DirectoryName => record.DirectoryName;

    /// <summary>Directory and file name separated by a backslash.</summary>
    /// <remarks>
    /// Names are untrusted archive data and are returned as stored. They are not necessarily unique
    /// and can contain parent directory references, rooted paths or even URLs. Validate them before
    /// using them as file system paths.
    /// </remarks>
    public string FullName => DirectoryName.Length == 0 ? Name : $@"{DirectoryName}\{Name}";

    /// <summary>Uncompressed size in bytes.</summary>
    public long Length => record.Length;

    /// <summary>Stored size in bytes.</summary>
    public long CompressedLength => record.CompressedLength;

    /// <summary>Time of last modification, without time zone, or null if not available.</summary>
    public DateTime? LastWriteTime => record.LastWriteTime;

    /// <summary>File attributes as stored.</summary>
    public FileAttributes Attributes => record.Attributes;

    /// <summary>Storage flags.</summary>
    public InstallShieldFileFlags Flags => record.Flags;

    /// <summary>
    /// Number of the volume where the file data starts, or null for format versions before 6,
    /// where the volume is found through the volume headers when the file is opened.
    /// </summary>
    public int? Volume => record.Volume;

    /// <summary>Whether the entry describes a file. Unused slots are not valid.</summary>
    public bool IsValid => record.IsValid;

    /// <summary>
    /// Whether the file is only listed in the cabinet set and distributed as a separate file
    /// next to it. Such files cannot be opened through the cabinet.
    /// </summary>
    public bool IsExternal => record.IsExternal;

    /// <summary>Opens the uncompressed file contents as a forward-only stream.</summary>
    /// <remarks>The owning <see cref="InstallShieldCabinet"/> must remain open while reading.</remarks>
    /// <exception cref="InvalidOperationException">The entry is not valid or is an external file.</exception>
    /// <exception cref="FileNotFoundException">A volume needed for the file is missing.</exception>
    /// <exception cref="CabinetFormatException">The file description is malformed.</exception>
    public Stream Open() => cabinet.OpenFile(this);

    internal InstallShieldFileRecord Record => record;
}
