namespace Workbench.Core.Config;

/// <summary>
/// Event payload raised when <see cref="ConfigManager"/> detects a configuration file change on disk.
/// </summary>
public sealed class ConfigChangedEventArgs : EventArgs
{
    public ConfigChangedEventArgs(
        ConfigTier tier,
        string filePath,
        string? currentHash,
        bool outOfBandEditDetected)
    {
        Tier = tier;
        FilePath = filePath;
        CurrentHash = currentHash;
        OutOfBandEditDetected = outOfBandEditDetected;
    }

    public ConfigTier Tier { get; }
    public string FilePath { get; }
    public string? CurrentHash { get; }
    public bool OutOfBandEditDetected { get; }
}
