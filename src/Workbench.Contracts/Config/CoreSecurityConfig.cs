namespace Workbench.Contracts.Config;

/// <summary>
/// Tier 1 (Lead Admin only) security, environment, RBAC, audit, and config retention settings.
/// </summary>
public sealed record CoreSecurityConfig
{
    public string SchemaVersion { get; init; } = "1.0";
    public EnvironmentSecurityConfig Environment { get; init; } = new();
    public RbacConfig Rbac { get; init; } = new();
    public AuditLoggingConfig Audit { get; init; } = new();
    public ConfigRetentionConfig ConfigRetention { get; init; } = new();
}

/// <summary>
/// Active Directory, Authenticode code-signing, and CUCM secret protection settings.
/// </summary>
public sealed record EnvironmentSecurityConfig
{
    public string DomainFqdn { get; init; } = string.Empty;
    public string DomainNetBios { get; init; } = string.Empty;
    public string SiteCode { get; init; } = string.Empty;
    public IReadOnlyList<string> DomainControllers { get; init; } = [];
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
/// Role-based access control group mappings for Lead Admins and IT Admins.
/// </summary>
public sealed record RbacConfig
{
    public string LeadAdminGroupName { get; init; } = string.Empty;
    public IReadOnlyList<string> LeadAdminGroups { get; init; } = [];
    public IReadOnlyList<string> ItAdminGroups { get; init; } = [];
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
        "ms-Mcs-AdmPwd",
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
