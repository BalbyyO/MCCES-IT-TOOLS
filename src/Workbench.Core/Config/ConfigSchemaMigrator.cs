using Workbench.Contracts.Config;

namespace Workbench.Core.Config;

/// <summary>
/// Performs non-breaking in-memory Schema v1 -&gt; v2 migration for <see cref="CoreSecurityConfig"/>
/// and <see cref="OperationalMappingsConfig"/> without modifying disk files on read.
/// When an authorized admin subsequently saves, <see cref="ConfigManager"/> backs up the v1 file first.
/// </summary>
public static class ConfigSchemaMigrator
{
    public const string CurrentSchemaVersion = "2.0";

    public static CoreSecurityConfig MigrateCoreSecurity(CoreSecurityConfig config, out bool wasMigrated)
    {
        ArgumentNullException.ThrowIfNull(config);
        wasMigrated = false;

        var isLegacyVersion = IsLegacyVersion(config.SchemaVersion);
        var matrix = config.Rbac.Matrix ?? new GranularRbacMatrixConfig();
        var needsMatrixDefaults =
            matrix.CoreSecurity.Count == 0 &&
            matrix.OperationalMappings.Count == 0 &&
            matrix.BulkProvisioning.Count == 0 &&
            matrix.LapsDecrypt.Count == 0 &&
            matrix.DhcpWrite.Count == 0;

        if (!isLegacyVersion && !needsMatrixDefaults)
        {
            return config;
        }

        var leadGroups = config.Rbac.LeadAdminGroups.Count > 0
            ? config.Rbac.LeadAdminGroups
            : (string.IsNullOrWhiteSpace(config.Rbac.LeadAdminGroupName) ? [] : new[] { config.Rbac.LeadAdminGroupName });

        var operatorGroups = config.Rbac.ItAdminGroups.Count > 0
            ? config.Rbac.ItAdminGroups
            : leadGroups;

        var upgradedMatrix = needsMatrixDefaults
            ? new GranularRbacMatrixConfig
            {
                CoreSecurity = leadGroups,
                OperationalMappings = operatorGroups,
                BulkProvisioning = operatorGroups,
                CreateSubOu = leadGroups,
                ComputerLifecycle = operatorGroups,
                LapsDecrypt = operatorGroups,
                BitLockerRecovery = operatorGroups,
                BitLockerPinReset = leadGroups,
                GpoInspector = operatorGroups,
                DnsExplorer = operatorGroups,
                DhcpRead = operatorGroups,
                DhcpWrite = leadGroups,
                RoomSwap = operatorGroups
            }
            : matrix;

        wasMigrated = true;
        return config with
        {
            SchemaVersion = CurrentSchemaVersion,
            Rbac = config.Rbac with
            {
                LeadAdminGroups = leadGroups,
                Matrix = upgradedMatrix
            }
        };
    }

    public static OperationalMappingsConfig MigrateOperationalMappings(OperationalMappingsConfig config, out bool wasMigrated)
    {
        ArgumentNullException.ThrowIfNull(config);
        wasMigrated = false;

        var isLegacyVersion = IsLegacyVersion(config.SchemaVersion);
        var anyCourseNeedsRefs = config.Courses.Any(c => c.DefaultSecurityGroups.Count > 0 && c.DefaultSecurityGroupRefs.Count == 0);

        if (!isLegacyVersion && !anyCourseNeedsRefs)
        {
            return config;
        }

        var upgradedCourses = config.Courses.Select(course =>
        {
            if (course.DefaultSecurityGroups.Count == 0 || course.DefaultSecurityGroupRefs.Count > 0)
            {
                return course;
            }

            var refs = course.DefaultSecurityGroups
                .Where(g => !string.IsNullOrWhiteSpace(g))
                .Select(g => new AdObjectReference
                {
                    ObjectGuid = null,
                    DistinguishedName = g.Trim(),
                    DisplayName = ExtractLeafName(g.Trim()),
                    HealthStatus = AdReferenceHealthStatus.Unknown
                })
                .ToList();

            return course with { DefaultSecurityGroupRefs = refs };
        }).ToList();

        wasMigrated = true;
        return config with
        {
            SchemaVersion = CurrentSchemaVersion,
            Courses = upgradedCourses
        };
    }

    public static bool IsLegacyVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return true;
        }

        var trimmed = version.Trim();
        return !trimmed.StartsWith("2", StringComparison.Ordinal);
    }

    private static string ExtractLeafName(string value)
    {
        if (!value.Contains('='))
        {
            return value;
        }

        var first = value.Split(',', 2)[0];
        var eq = first.IndexOf('=');
        return eq >= 0 && eq + 1 < first.Length ? first[(eq + 1)..].Trim() : value;
    }
}
