using System.Text.Json.Serialization;
using Workbench.Contracts.Serialization;

namespace Workbench.Contracts.Config;

/// <summary>
/// Tier 1 (Lead Admin only) security, environment, RBAC, audit, and config retention settings.
/// </summary>
public sealed record CoreSecurityConfig
{
    [JsonConverter(typeof(LenientSchemaVersionConverter))]
    public string SchemaVersion { get; init; } = "2.0";
    public EnvironmentSecurityConfig Environment { get; init; } = new();
    public RbacConfig Rbac { get; init; } = new();
    public AuditLoggingConfig Audit { get; init; } = new();
    public ConfigRetentionConfig ConfigRetention { get; init; } = new();
}

/// <summary>
/// Active Directory, DNS/DHCP, Authenticode code-signing, and CUCM/BitLocker source settings.
/// </summary>
public sealed record EnvironmentSecurityConfig
{
    public string DomainFqdn { get; init; } = string.Empty;
    public string DomainNetBios { get; init; } = string.Empty;
    public string SiteCode { get; init; } = string.Empty;
    public IReadOnlyList<string> DomainControllers { get; init; } = [];
    public IReadOnlyList<string> DnsServers { get; init; } = [];
    public IReadOnlyList<string> DhcpServers { get; init; } = [];
    public EndpointManagerBitLockerSourceConfig? EndpointManagerBitLockerSource { get; init; }
    public IReadOnlyList<string> AllowedCodeSigningThumbprints { get; init; } = [];
    public bool RequireAuthenticodeForPlugins { get; init; } = true;
    public bool RequireTimestampOnSignature { get; init; }
    public string CucmEndpointFqdn { get; init; } = string.Empty;
    public string CucmSecretFilePath { get; init; } = string.Empty;
    public string CucmProtectionDescriptor { get; init; } = "LOCAL=machine";
    public string ExchangeEndpointFqdn { get; init; } = string.Empty;
    public bool RequireValidTlsCert { get; init; } = true;
}

/// <summary>
/// Pluggable future integration slot for external Endpoint Manager (MECM/Intune) BitLocker recovery sources.
/// </summary>
public sealed record EndpointManagerBitLockerSourceConfig
{
    public bool Enabled { get; init; }
    public string ProviderName { get; init; } = "None";
    public string EndpointUrl { get; init; } = string.Empty;
}

/// <summary>
/// Role-based access control group mappings for Lead Admins, Tier 1/2 Admins, and granular features.
/// </summary>
public sealed record RbacConfig
{
    public string LeadAdminGroupName { get; init; } = string.Empty;
    public IReadOnlyList<string> LeadAdminGroups { get; init; } = [];
    public IReadOnlyList<string> ItAdminGroups { get; init; } = [];
    public GranularRbacMatrixConfig Matrix { get; init; } = new();
}

/// <summary>
/// Fine-grained feature-to-AD-group authorization matrix introduced in Schema v2.
/// Empty feature lists fall back cleanly to <see cref="RbacConfig.LeadAdminGroups"/> or <see cref="RbacConfig.ItAdminGroups"/>.
/// </summary>
public sealed record GranularRbacMatrixConfig
{
    public IReadOnlyList<string> CoreSecurity { get; init; } = [];
    public IReadOnlyList<string> OperationalMappings { get; init; } = [];
    public IReadOnlyList<string> BulkProvisioning { get; init; } = [];
    public IReadOnlyList<string> CreateSubOu { get; init; } = [];
    public IReadOnlyList<string> ComputerLifecycle { get; init; } = [];
    public IReadOnlyList<string> LapsDecrypt { get; init; } = [];
    public IReadOnlyList<string> BitLockerRecovery { get; init; } = [];
    public IReadOnlyList<string> BitLockerPinReset { get; init; } = [];
    public IReadOnlyList<string> GpoInspector { get; init; } = [];
    public IReadOnlyList<string> DnsExplorer { get; init; } = [];
    public IReadOnlyList<string> DhcpRead { get; init; } = [];
    public IReadOnlyList<string> DhcpWrite { get; init; } = [];
    public IReadOnlyList<string> RoomSwap { get; init; } = [];
}

/// <summary>
/// Audit logging, after-hours detection, secret redaction, and Windows Event Log mirroring configuration.
/// </summary>
public sealed record AuditLoggingConfig
{
    public string LogDirectory { get; init; } = @"C:\ProgramData\MCCES-IT-TOOLS\Logs";
    public string EventLogSource { get; init; } = "MCCES-IT-TOOLS";
    public string EventLogName { get; init; } = "Application";
    public string LocalTimeZoneId { get; init; } = TimeZoneInfo.Local.Id;
    public TimeOnly WorkHoursStart { get; init; } = new(6, 0, 0);
    public TimeOnly WorkHoursEnd { get; init; } = new(18, 0, 0);
    public IReadOnlyList<DayOfWeek> WorkDays { get; init; } =
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday
    ];
    public IReadOnlyList<string> RedactedKeys { get; init; } =
    [
        "password",
        "authorization",
        "recoveryPassword",
        "msFVE-RecoveryPassword",
        "msLAPS-Password",
        "msLAPS-EncryptedPassword",
        "msLAPS-EncryptedPasswordHistory",
        "ms-Mcs-AdmPwd",
        "lapsPasswordHistory",
        "pin",
        "newPin",
        "temporaryPin",
        "bitlockerPin",
        "secret",
        "token"
    ];
    public IReadOnlyList<int> WindowsEventLogMirrorEventIds { get; init; } =
        WorkbenchEventIds.DefaultMirroredEventIds;
}

/// <summary>
/// Backup rotation and retention settings for configuration files.
/// </summary>
public sealed record ConfigRetentionConfig
{
    public int MaxBackupRevisions { get; init; } = 30;
    public string BackupSubdirectory { get; init; } = "Backups";
}
