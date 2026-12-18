namespace LTRData.Cabinet;

/// <summary>A named range of consecutive files in an InstallShield cabinet set.</summary>
public sealed class InstallShieldFileGroup
{
    internal InstallShieldFileGroup(string name, int firstFileIndex, int lastFileIndex)
    {
        Name = name;
        FirstFileIndex = firstFileIndex;
        LastFileIndex = lastFileIndex;
    }

    /// <summary>Name of the file group.</summary>
    public string Name { get; }

    /// <summary>Stored index of the first file in the group. Not validated against the file list.</summary>
    public int FirstFileIndex { get; }

    /// <summary>Stored index of the last file in the group. Not validated against the file list.</summary>
    public int LastFileIndex { get; }
}
