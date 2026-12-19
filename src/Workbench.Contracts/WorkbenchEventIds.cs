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
    public const int LapsForceExpired = 2051;
    public const int LapsHistoryLookup = 2052;
    public const int LapsDecryptUnauthorized = 2053;
    public const int ConfigRollbackExecuted = 2055;
    public const int RoomEscrowAuditCompleted = 2056;
    public const int BitLockerPinReset = 2057;

    public const int OperationalConfigSaved = 1030;
    public const int AdTopologyDriftDetected = 1040;
    public const int AdSubOuCreated = 1041;
    public const int PluginStepSucceeded = 2000;
    public const int PluginStepFailed = 2001;

    // GPO Inspector (Mod.ADGPO) — strictly Read-Only
    public const int GpoObjectInspected = 5001;
    public const int GpoKeywordSearched = 5002;
    public const int GpoSimulatedRsop = 5003;
    public const int GpoReportExported = 5004;
    public const int GpoInspectorError = 5099;

    // DNS Records Explorer (Mod.DNS) — strictly Read-Only in v2.0.1
    public const int DnsRecordsSearched = 6001;
    public const int DnsPtrMismatchScan = 6002;
    public const int DnsDuplicateIpScan = 6003;
    public const int DnsStaleRecordsScan = 6004;
    public const int DnsAdOrphanCrossCheck = 6005;
    public const int DnsExplorerError = 6099;

    // DHCP Diagnostics & Gated Management (Mod.DHCP)
    public const int DhcpLeasesSearched = 7001;
    public const int DhcpScopeDashboard = 7002;
    public const int DhcpBadAddressScan = 7003;
    public const int DhcpLeaseConvertedToReservation = 7010;
    public const int DhcpReservationCreated = 7011;
    public const int DhcpReservationRemoved = 7012;
    public const int DhcpLeaseCleared = 7013;
    public const int DhcpFailoverReplicated = 7014;
    public const int DhcpOperationError = 7099;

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
        LapsDecryptUnauthorized,
        ConfigRollbackExecuted,
        BitLockerPinReset,
        DhcpLeaseConvertedToReservation,
        DhcpReservationCreated,
        DhcpReservationRemoved,
        DhcpLeaseCleared,
        DhcpFailoverReplicated
    ];
}
