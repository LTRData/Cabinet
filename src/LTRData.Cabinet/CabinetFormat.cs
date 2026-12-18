namespace LTRData.Cabinet;

/// <summary>Container formats that use the .cab file extension.</summary>
public enum CabinetFormat
{
    /// <summary>The data is not in a known cabinet format.</summary>
    Unknown = 0,

    /// <summary>Microsoft Cabinet, read by <see cref="CabinetArchive"/>.</summary>
    Microsoft = 1,

    /// <summary>InstallShield cabinet set, read by <see cref="InstallShieldCabinet"/>.</summary>
    InstallShield = 2,
}
