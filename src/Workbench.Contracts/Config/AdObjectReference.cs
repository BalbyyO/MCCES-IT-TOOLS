namespace Workbench.Contracts.Config;

/// <summary>
/// Health status of an Active Directory object reference after GUID-based drift verification.
/// </summary>
public enum AdReferenceHealthStatus
{
    Unknown = 0,
    Synced = 1,
    PathDrift = 2,
    Missing = 3
}

/// <summary>
/// Tracks an Active Directory OU or Security Group using both its immutable <see cref="ObjectGuid"/>
/// and cached <see cref="DistinguishedName"/> so renames/moves can be detected and reconciled.
/// </summary>
public sealed record AdObjectReference
{
    public Guid? ObjectGuid { get; init; }
    public required string DistinguishedName { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public AdReferenceHealthStatus HealthStatus { get; init; } = AdReferenceHealthStatus.Unknown;
    public string? DriftedFromDn { get; init; }
}
