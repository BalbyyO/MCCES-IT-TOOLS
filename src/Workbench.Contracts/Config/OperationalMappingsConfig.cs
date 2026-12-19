using System.Text.Json.Serialization;
using Workbench.Contracts.Serialization;

namespace Workbench.Contracts.Config;

/// <summary>
/// Tier 2 (IT Admin editable) operational mappings for naming rules, courses, classroom labs, CUCM, and vault rules.
/// </summary>
public sealed record OperationalMappingsConfig
{
    [JsonConverter(typeof(LenientSchemaVersionConverter))]
    public string SchemaVersion { get; init; } = "2.0";
    public NamingRulesConfig NamingRules { get; init; } = new();
    public CucmMappingsConfig Cucm { get; init; } = new();
    public VaultRulesConfig VaultRules { get; init; } = new();
    public IReadOnlyList<CourseConfig> Courses { get; init; } = [];
    public IReadOnlyList<RoomConfig> Rooms { get; init; } = [];
}

/// <summary>
/// Cisco CUCM room swap mode, directory number pools, and instructor hardware mappings.
/// </summary>
public sealed record CucmMappingsConfig
{
    public string RoomSwapMode { get; init; } = "DirectAxlSwap";
    public bool TriggerLdapSyncOnProvision { get; init; }
    public IReadOnlyList<DnPoolConfig> DnPools { get; init; } = [];
    public IReadOnlyList<InstructorProfileConfig> Instructors { get; init; } = [];
}

/// <summary>
/// Contiguous directory number allocation pool for a CUCM route partition.
/// </summary>
public sealed record DnPoolConfig
{
    public required string PoolName { get; init; }
    public required int StartDn { get; init; }
    public required int EndDn { get; init; }
    public string RoutePartition { get; init; } = string.Empty;
}

/// <summary>
/// Instructor profile used for 8811 room swap workflows.
/// </summary>
public sealed record InstructorProfileConfig
{
    public required string InstructorId { get; init; }
    public required string DisplayName { get; init; }
    public string Upn { get; init; } = string.Empty;
    public string Extension { get; init; } = string.Empty;
    public string? AssignedRoomCode { get; init; }
}

/// <summary>
/// Recovery Vault clipboard and ticket-gating policies.
/// </summary>
public sealed record VaultRulesConfig
{
    public int ClipboardClearSeconds { get; init; } = 30;
    public bool RequireReasonTicket { get; init; } = true;
}
