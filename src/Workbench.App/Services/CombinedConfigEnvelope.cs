using Workbench.Contracts.Config;

namespace Workbench.App.Services;

/// <summary>
/// Builds a unified configuration envelope combining CoreSecurityConfig and OperationalMappingsConfig
/// for PowerShell plugins that need server lists, RBAC matrix entries, or endpoint-manager metadata.
/// </summary>
public static class CombinedConfigEnvelope
{
    public static Dictionary<string, object?> Build(
        CoreSecurityConfig securityConfig,
        OperationalMappingsConfig operationalConfig)
    {
        ArgumentNullException.ThrowIfNull(securityConfig);
        ArgumentNullException.ThrowIfNull(operationalConfig);

        return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["SchemaVersion"] = operationalConfig.SchemaVersion,
            ["Environment"] = securityConfig.Environment,
            ["Rbac"] = securityConfig.Rbac,
            ["NamingRules"] = operationalConfig.NamingRules,
            ["Cucm"] = operationalConfig.Cucm,
            ["VaultRules"] = operationalConfig.VaultRules,
            ["Courses"] = operationalConfig.Courses,
            ["Rooms"] = operationalConfig.Rooms
        };
    }
}
