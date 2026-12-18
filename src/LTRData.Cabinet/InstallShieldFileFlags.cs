namespace LTRData.Cabinet;

/// <summary>Storage flags of a file in an InstallShield cabinet set.</summary>
[Flags]
public enum InstallShieldFileFlags : ushort
{
    /// <summary>No flags are set.</summary>
    None = 0x0000,

    /// <summary>The file data continues in one or more following volumes.</summary>
    Split = 0x0001,

    /// <summary>The stored file data is obfuscated.</summary>
    Obfuscated = 0x0002,

    /// <summary>The file data is compressed.</summary>
    Compressed = 0x0004,

    /// <summary>The entry is an unused slot without file data.</summary>
    Invalid = 0x0008,
}
