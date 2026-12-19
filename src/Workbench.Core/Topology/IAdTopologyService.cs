using Workbench.Contracts.Config;

namespace Workbench.Core.Topology;

public sealed record AdChildOuItem(
    string Name,
    string RelativePath,
    string DistinguishedName,
    Guid? ObjectGuid);

public sealed record AdHealthCheckResult(
    string EntityKind,
    string EntityLabel,
    AdObjectReference Reference,
    string Message);

/// <summary>
/// Provides live Active Directory topology discovery, GUID-based path drift detection,
/// dynamic child-OU enumeration, and RBAC-gated sub-OU creation.
/// </summary>
public interface IAdTopologyService
{
    Task<IReadOnlyList<AdObjectReference>> SearchOrganizationalUnitsAsync(
        string? domainFqdn,
        string? pinnedDcFqdn,
        string? searchFilter = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AdObjectReference>> SearchSecurityGroupsAsync(
        string? domainFqdn,
        string? pinnedDcFqdn,
        string? searchFilter = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AdChildOuItem>> GetChildOusAsync(
        string parentOuDn,
        string? pinnedDcFqdn,
        CancellationToken cancellationToken = default);

    Task<AdObjectReference> CreateSubOuAsync(
        string parentOuDn,
        string subOuName,
        string? pinnedDcFqdn,
        bool isAuthorized,
        string? operatorSam = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AdHealthCheckResult>> SyncAdHealthAsync(
        OperationalMappingsConfig mappings,
        string? pinnedDcFqdn,
        CancellationToken cancellationToken = default);
}
