namespace Workbench.Core.Config;

/// <summary>
/// Metadata describing a rotated configuration backup snapshot.
/// </summary>
public sealed record ConfigBackupInfo(
    ConfigTier Tier,
    string FilePath,
    string FileName,
    DateTimeOffset CreatedAtUtc,
    long SizeBytes);
