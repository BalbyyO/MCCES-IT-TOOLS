namespace Workbench.Core.Config;

/// <summary>
/// Loaded configuration document paired with its SHA-256 concurrency token and tamper detection state.
/// </summary>
public sealed record ConfigDocument<T>(
    T Value,
    string ContentHash,
    string FilePath,
    bool OutOfBandEditDetected,
    DateTimeOffset LoadedAtUtc);
