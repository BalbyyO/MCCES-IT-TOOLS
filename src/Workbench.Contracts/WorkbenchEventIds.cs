namespace Workbench.Contracts;

/// <summary>
/// Canonical security and operational Event IDs audited by MCCES-IT-TOOLS and mirrored to Windows Event Log.
/// </summary>
public static class WorkbenchEventIds
{
    public const int SessionSecurityStart = 1001;
    public const int PluginSignatureBlocked = 1010;
    public const int CoreSecurityConfigSaved = 1035;
    public const int ConfigOutOfBandEditDetected = 1036;
    public const int SecretAccess = 2015;
    public const int HighImpactActionFailure = 2050;
    public const int ConfigRollbackExecuted = 2055;

    public const int OperationalConfigSaved = 1030;
    public const int PluginStepSucceeded = 2000;
    public const int PluginStepFailed = 2001;

    /// <summary>
    /// Default set of critical, error, and security Event IDs mirrored to the Windows Event Log.
    /// </summary>
    public static IReadOnlyList<int> DefaultMirroredEventIds { get; } =
    [
        SessionSecurityStart,
        PluginSignatureBlocked,
        CoreSecurityConfigSaved,
        ConfigOutOfBandEditDetected,
        SecretAccess,
        HighImpactActionFailure,
        ConfigRollbackExecuted
    ];
}
