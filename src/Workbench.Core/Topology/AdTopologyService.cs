using System.DirectoryServices;
using System.Text.RegularExpressions;
using Workbench.Contracts;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Workbench.Core.Logging;
using Workbench.Core.Validation;

namespace Workbench.Core.Topology;

/// <summary>
/// Low-level directory query abstraction enabling deterministic unit testing of <see cref="AdTopologyService"/>.
/// </summary>
public interface IAdDirectoryAdapter
{
    IReadOnlyList<AdObjectReference> Search(string targetHost, string baseDn, string ldapFilter, int sizeLimit);
    AdObjectReference? ResolveByGuid(string targetHost, Guid objectGuid);
    AdObjectReference? ResolveByDn(string targetHost, string distinguishedName);
    AdObjectReference CreateOrganizationalUnit(string targetHost, string parentOuDn, string ouName);
}

/// <summary>
/// Active Directory topology service providing live OU/Group discovery, nested child-OU enumeration,
/// RBAC-gated sub-OU creation, and GUID-based path drift detection.
/// </summary>
public sealed partial class AdTopologyService : IAdTopologyService
{
    private readonly IAdDirectoryAdapter _adapter;
    private readonly IAuditLogger? _auditLogger;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._\-\s]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeOuNameRegex();

    [GeneratedRegex(@"^(?:OU|CN|DC)=(?:\\.|[^,=+\""\\<>#;\r\n\0()*\/])+(?:,(?:OU|CN|DC)=(?:\\.|[^,=+\""\\<>#;\r\n\0()*\/])+)*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SafeDistinguishedNameRegex();

    public AdTopologyService(IAuditLogger? auditLogger = null, IAdDirectoryAdapter? adapter = null)
    {
        _auditLogger = auditLogger;
        _adapter = adapter ?? new LdapDirectoryAdapter();
    }

    public Task<IReadOnlyList<AdObjectReference>> SearchOrganizationalUnitsAsync(
        string? domainFqdn,
        string? pinnedDcFqdn,
        string? searchFilter = null,
        CancellationToken cancellationToken = default)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var targetHost = ResolveSafeHost(pinnedDcFqdn, domainFqdn);
            var baseDn = BuildBaseDn(domainFqdn);
            if (targetHost is null || baseDn is null)
            {
                return (IReadOnlyList<AdObjectReference>)[];
            }

            var filter = string.IsNullOrWhiteSpace(searchFilter)
                ? "(objectClass=organizationalUnit)"
                : $"(&(objectClass=organizationalUnit)(name=*{EscapeLdapFilterValue(searchFilter.Trim())}*))";

            return _adapter.Search(targetHost, baseDn, filter, 500)
                .OrderBy(o => o.DistinguishedName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, cancellationToken);

    public Task<IReadOnlyList<AdObjectReference>> SearchSecurityGroupsAsync(
        string? domainFqdn,
        string? pinnedDcFqdn,
        string? searchFilter = null,
        CancellationToken cancellationToken = default)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var targetHost = ResolveSafeHost(pinnedDcFqdn, domainFqdn);
            var baseDn = BuildBaseDn(domainFqdn);
            if (targetHost is null || baseDn is null)
            {
                return (IReadOnlyList<AdObjectReference>)[];
            }

            var filter = string.IsNullOrWhiteSpace(searchFilter)
                ? "(&(objectCategory=group)(groupType:1.2.840.113556.1.4.803:=2147483648))"
                : $"(&(objectCategory=group)(groupType:1.2.840.113556.1.4.803:=2147483648)(name=*{EscapeLdapFilterValue(searchFilter.Trim())}*))";

            return _adapter.Search(targetHost, baseDn, filter, 500)
                .OrderBy(o => o.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, cancellationToken);

    public Task<IReadOnlyList<AdChildOuItem>> GetChildOusAsync(
        string parentOuDn,
        string? pinnedDcFqdn,
        CancellationToken cancellationToken = default)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(parentOuDn) ||
                !IsSafeDistinguishedName(parentOuDn) ||
                !EndpointValidator.TryValidateFqdn(pinnedDcFqdn, out _))
            {
                return (IReadOnlyList<AdChildOuItem>)[];
            }

            var found = _adapter.Search(pinnedDcFqdn!.Trim(), parentOuDn.Trim(), "(objectClass=organizationalUnit)", 300);
            var parentSuffix = "," + parentOuDn.Trim();
            var children = new List<AdChildOuItem>();

            foreach (var item in found)
            {
                if (string.Equals(item.DistinguishedName.Trim(), parentOuDn.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var relPath = ComputeRelativeOuPath(item.DistinguishedName, parentSuffix);
                children.Add(new AdChildOuItem(item.DisplayName, relPath, item.DistinguishedName, item.ObjectGuid));
            }

            return (IReadOnlyList<AdChildOuItem>)children
                .OrderBy(c => c.RelativePath, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, cancellationToken);

    public Task<AdObjectReference> CreateSubOuAsync(
        string parentOuDn,
        string subOuName,
        string? pinnedDcFqdn,
        bool isAuthorized,
        string? operatorSam = null,
        CancellationToken cancellationToken = default)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!isAuthorized)
            {
                throw new UnauthorizedAccessException("Creating child OUs requires membership in the configured CreateSubOu RBAC group.");
            }

            if (string.IsNullOrWhiteSpace(parentOuDn) || !IsSafeDistinguishedName(parentOuDn))
            {
                throw new ArgumentException("A valid Parent OU Distinguished Name is required.", nameof(parentOuDn));
            }

            if (string.IsNullOrWhiteSpace(subOuName) || !SafeOuNameRegex().IsMatch(subOuName.Trim()))
            {
                throw new ArgumentException("Sub-OU name must start with an alphanumeric character and contain only letters, numbers, spaces, dots, hyphens, or underscores (max 64 chars).", nameof(subOuName));
            }

            if (!EndpointValidator.TryValidateFqdn(pinnedDcFqdn, out var fqdnErr))
            {
                throw new ArgumentException($"Invalid Pinned DC: {fqdnErr}", nameof(pinnedDcFqdn));
            }

            var created = _adapter.CreateOrganizationalUnit(pinnedDcFqdn!.Trim(), parentOuDn.Trim(), subOuName.Trim());

            _auditLogger?.Log(new AuditEvent
            {
                EventId = WorkbenchEventIds.AdSubOuCreated,
                Severity = AuditSeverity.Security,
                Category = "AdTopology",
                OperatorSam = operatorSam ?? string.Empty,
                ActionName = "CreateSubOu",
                Target = created.DistinguishedName,
                Outcome = "success",
                Message = $"Created child OU '{created.DisplayName}' under '{parentOuDn.Trim()}'.",
                Details = new Dictionary<string, object?>
                {
                    ["object_guid"] = created.ObjectGuid?.ToString("D"),
                    ["parent_ou"] = parentOuDn.Trim()
                }
            });

            return created;
        }, cancellationToken);

    public Task<IReadOnlyList<AdHealthCheckResult>> SyncAdHealthAsync(
        OperationalMappingsConfig mappings,
        string? pinnedDcFqdn,
        CancellationToken cancellationToken = default)
        => Task.Run(() =>
        {
            ArgumentNullException.ThrowIfNull(mappings);
            cancellationToken.ThrowIfCancellationRequested();

            if (!EndpointValidator.TryValidateFqdn(pinnedDcFqdn, out var fqdnErr))
            {
                throw new ArgumentException($"Invalid Pinned DC for AD health sync: {fqdnErr}", nameof(pinnedDcFqdn));
            }

            var dc = pinnedDcFqdn!.Trim();
            var results = new List<AdHealthCheckResult>();

            foreach (var course in mappings.Courses)
            {
                results.Add(EvaluateReference(
                    dc,
                    "Program Accounts OU",
                    course.CourseCode,
                    new AdObjectReference
                    {
                        ObjectGuid = course.TargetUserOuGuid,
                        DistinguishedName = course.TargetUserOuDn,
                        DisplayName = course.CourseCode
                    }));

                if (!string.IsNullOrWhiteSpace(course.OffboardingTargetOuDn))
                {
                    results.Add(EvaluateReference(
                        dc,
                        "Offboarding OU",
                        course.CourseCode,
                        new AdObjectReference
                        {
                            ObjectGuid = course.OffboardingTargetOuGuid,
                            DistinguishedName = course.OffboardingTargetOuDn,
                            DisplayName = $"{course.CourseCode} Offboarding"
                        }));
                }

                foreach (var groupRef in course.DefaultSecurityGroupRefs)
                {
                    results.Add(EvaluateReference(dc, "Security Group", $"{course.CourseCode}:{groupRef.DisplayName}", groupRef));
                }
            }

            foreach (var room in mappings.Rooms)
            {
                results.Add(EvaluateReference(
                    dc,
                    "Computers OU",
                    room.RoomCode,
                    new AdObjectReference
                    {
                        ObjectGuid = room.TargetComputerOuGuid,
                        DistinguishedName = room.TargetComputerOuDn,
                        DisplayName = room.RoomCode
                    }));
            }

            var driftCount = results.Count(r => r.Reference.HealthStatus == AdReferenceHealthStatus.PathDrift);
            var missingCount = results.Count(r => r.Reference.HealthStatus == AdReferenceHealthStatus.Missing);
            if (driftCount > 0 || missingCount > 0)
            {
                _auditLogger?.Log(new AuditEvent
                {
                    EventId = WorkbenchEventIds.AdTopologyDriftDetected,
                    Severity = missingCount > 0 ? AuditSeverity.Error : AuditSeverity.Warning,
                    Category = "AdTopology",
                    ActionName = "SyncAdHealth",
                    Target = dc,
                    Outcome = "drift_detected",
                    Message = $"AD Health Sync detected {driftCount} path drift(s) and {missingCount} missing target(s)."
                });
            }

            return (IReadOnlyList<AdHealthCheckResult>)results;
        }, cancellationToken);

    private AdHealthCheckResult EvaluateReference(string dc, string entityKind, string label, AdObjectReference reference)
    {
        try
        {
            AdObjectReference? live = null;
            if (reference.ObjectGuid.HasValue && reference.ObjectGuid.Value != Guid.Empty)
            {
                live = _adapter.ResolveByGuid(dc, reference.ObjectGuid.Value);
            }

            if (live is null)
            {
                if (!IsSafeDistinguishedName(reference.DistinguishedName))
                {
                    return new AdHealthCheckResult(
                        entityKind,
                        label,
                        reference with { HealthStatus = AdReferenceHealthStatus.Unknown },
                        $"Invalid Distinguished Name '{reference.DistinguishedName}'.");
                }

                // Fall back to DN lookup when GUID is not yet cached (e.g., freshly migrated v1 config)
                live = _adapter.ResolveByDn(dc, reference.DistinguishedName);
                if (live is null)
                {
                    return new AdHealthCheckResult(
                        entityKind,
                        label,
                        reference with { HealthStatus = AdReferenceHealthStatus.Missing },
                        $"Target '{reference.DistinguishedName}' was not found on '{dc}'.");
                }
            }

            if (!string.Equals(live.DistinguishedName, reference.DistinguishedName, StringComparison.OrdinalIgnoreCase))
            {
                return new AdHealthCheckResult(
                    entityKind,
                    label,
                    live with
                    {
                        HealthStatus = AdReferenceHealthStatus.PathDrift,
                        DriftedFromDn = reference.DistinguishedName
                    },
                    $"PATH DRIFT: '{reference.DistinguishedName}' moved/renamed to '{live.DistinguishedName}'.");
            }

            return new AdHealthCheckResult(
                entityKind,
                label,
                live with { HealthStatus = AdReferenceHealthStatus.Synced, DriftedFromDn = null },
                "Synced with Active Directory.");
        }
        catch (Exception ex)
        {
            return new AdHealthCheckResult(
                entityKind,
                label,
                reference with { HealthStatus = AdReferenceHealthStatus.Unknown },
                $"Unable to verify against '{dc}': {ex.Message}");
        }
    }

    public static string ComputeRelativeOuPath(string childDn, string parentSuffixWithComma)
    {
        var trimmed = childDn.Trim();
        var prefix = trimmed.EndsWith(parentSuffixWithComma, StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^parentSuffixWithComma.Length]
            : trimmed;

        var parts = prefix.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.StartsWith("OU=", StringComparison.OrdinalIgnoreCase) ? p[3..] : p)
            .Reverse();

        return string.Join("/", parts);
    }

    public static bool IsSafeDistinguishedName(string? distinguishedName)
    {
        if (string.IsNullOrWhiteSpace(distinguishedName))
        {
            return false;
        }

        var trimmed = distinguishedName.Trim();
        if (trimmed.Length > 1024)
        {
            return false;
        }

        return SafeDistinguishedNameRegex().IsMatch(trimmed);
    }

    public static string EscapeRdnValue(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var sb = new System.Text.StringBuilder(value.Length + 8);
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            var mustEscape = ch is '\\' or ',' or '+' or '"' or '<' or '>' or ';' or '='
                || (i == 0 && ch is ' ' or '#')
                || (i == value.Length - 1 && ch == ' ');
            if (mustEscape)
            {
                sb.Append('\\');
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    public static string EscapeLdapFilterValue(string value) =>
        value
            .Replace("\\", "\\5c")
            .Replace("*", "\\2a")
            .Replace("(", "\\28")
            .Replace(")", "\\29")
            .Replace("\0", "\\00");

    public static string? BuildBaseDn(string? domainFqdn)
    {
        if (string.IsNullOrWhiteSpace(domainFqdn))
        {
            return null;
        }

        var parts = domainFqdn.Trim().Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? null : string.Join(",", parts.Select(p => $"DC={p}"));
    }

    private static string? ResolveSafeHost(string? pinnedDcFqdn, string? domainFqdn)
    {
        if (EndpointValidator.TryValidateFqdn(pinnedDcFqdn, out _))
        {
            return pinnedDcFqdn!.Trim();
        }

        if (EndpointValidator.TryValidateFqdn(domainFqdn, out _))
        {
            return domainFqdn!.Trim();
        }

        return null;
    }

    private sealed class LdapDirectoryAdapter : IAdDirectoryAdapter
    {
        private const AuthenticationTypes SecureBindFlags =
            AuthenticationTypes.Secure | AuthenticationTypes.Signing | AuthenticationTypes.Sealing;

        private static DirectoryEntry CreateSecureEntry(string adsPath) =>
            new(adsPath, username: null, password: null, SecureBindFlags);

        public IReadOnlyList<AdObjectReference> Search(string targetHost, string baseDn, string ldapFilter, int sizeLimit)
        {
            var results = new List<AdObjectReference>();
            using var entry = CreateSecureEntry($"LDAP://{targetHost}/{baseDn}");
            using var searcher = new DirectorySearcher(entry)
            {
                SearchScope = SearchScope.Subtree,
                SizeLimit = sizeLimit,
                Filter = ldapFilter,
                ClientTimeout = TimeSpan.FromSeconds(15),
                ServerTimeLimit = TimeSpan.FromSeconds(15)
            };
            searcher.PropertiesToLoad.Add("name");
            searcher.PropertiesToLoad.Add("distinguishedName");
            searcher.PropertiesToLoad.Add("objectGUID");

            using var found = searcher.FindAll();
            foreach (SearchResult sr in found)
            {
                var dn = sr.Properties["distinguishedName"] is { Count: > 0 } d ? d[0]?.ToString() ?? string.Empty : string.Empty;
                var name = sr.Properties["name"] is { Count: > 0 } n ? n[0]?.ToString() ?? string.Empty : string.Empty;
                Guid? guid = sr.Properties["objectGUID"] is { Count: > 0 } g && g[0] is byte[] bytes && bytes.Length == 16
                    ? new Guid(bytes)
                    : null;

                if (!string.IsNullOrWhiteSpace(dn))
                {
                    results.Add(new AdObjectReference
                    {
                        ObjectGuid = guid,
                        DistinguishedName = dn,
                        DisplayName = name,
                        HealthStatus = AdReferenceHealthStatus.Synced
                    });
                }
            }

            return results;
        }

        public AdObjectReference? ResolveByGuid(string targetHost, Guid objectGuid)
        {
            using var entry = CreateSecureEntry($"LDAP://{targetHost}/<GUID={objectGuid:D}>");
            var dn = entry.Properties["distinguishedName"]?.Value?.ToString();
            if (string.IsNullOrWhiteSpace(dn))
            {
                return null;
            }

            var name = entry.Properties["name"]?.Value?.ToString() ?? string.Empty;
            return new AdObjectReference
            {
                ObjectGuid = objectGuid,
                DistinguishedName = dn,
                DisplayName = name,
                HealthStatus = AdReferenceHealthStatus.Synced
            };
        }

        public AdObjectReference? ResolveByDn(string targetHost, string distinguishedName)
        {
            using var entry = CreateSecureEntry($"LDAP://{targetHost}/{distinguishedName}");
            var dn = entry.Properties["distinguishedName"]?.Value?.ToString();
            if (string.IsNullOrWhiteSpace(dn))
            {
                return null;
            }

            var name = entry.Properties["name"]?.Value?.ToString() ?? string.Empty;
            Guid? guid = entry.Properties["objectGUID"]?.Value is byte[] bytes && bytes.Length == 16
                ? new Guid(bytes)
                : null;
            return new AdObjectReference
            {
                ObjectGuid = guid,
                DistinguishedName = dn,
                DisplayName = name,
                HealthStatus = AdReferenceHealthStatus.Synced
            };
        }

        public AdObjectReference CreateOrganizationalUnit(string targetHost, string parentOuDn, string ouName)
        {
            using var parent = CreateSecureEntry($"LDAP://{targetHost}/{parentOuDn}");
            var escapedRdn = EscapeRdnValue(ouName);
            using var child = parent.Children.Add($"OU={escapedRdn}", "organizationalUnit");
            child.CommitChanges();

            var dn = child.Properties["distinguishedName"]?.Value?.ToString() ?? $"OU={escapedRdn},{parentOuDn}";
            Guid? guid = child.Properties["objectGUID"]?.Value is byte[] bytes && bytes.Length == 16
                ? new Guid(bytes)
                : null;

            return new AdObjectReference
            {
                ObjectGuid = guid,
                DistinguishedName = dn,
                DisplayName = ouName,
                HealthStatus = AdReferenceHealthStatus.Synced
            };
        }
    }
}
