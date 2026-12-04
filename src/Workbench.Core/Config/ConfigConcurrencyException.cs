namespace Workbench.Core.Config;

/// <summary>
/// Thrown when a configuration save fails optimistic SHA-256 concurrency verification.
/// </summary>
public sealed class ConfigConcurrencyException : Exception
{
    public ConfigConcurrencyException(string filePath, string? expectedHash, string? actualHash)
        : base($"Optimistic concurrency check failed for '{filePath}'. Expected SHA-256 '{expectedHash ?? "<none>"}', actual '{actualHash ?? "<none>"}'.")
    {
        FilePath = filePath;
        ExpectedHash = expectedHash;
        ActualHash = actualHash;
    }

    public string FilePath { get; }
    public string? ExpectedHash { get; }
    public string? ActualHash { get; }
}
