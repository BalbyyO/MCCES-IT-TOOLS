namespace Workbench.Contracts.Models;

/// <summary>
/// Immutable audit record serialized to snake_case JSONL for VMware Aria Operations for Logs.
/// </summary>
public sealed record AuditEvent
{
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public required int EventId { get; init; }
    public required AuditSeverity Severity { get; init; }
    public required string Category { get; init; }
    public required string Message { get; init; }
    public string OperatorSam { get; init; } = string.Empty;
    public int SessionId { get; init; }
    public string MachineName { get; init; } = Environment.MachineName;
    public Guid? CorrelationId { get; init; }
    public string? PluginId { get; init; }
    public string? ActionName { get; init; }
    public string? Target { get; init; }
    public required string Outcome { get; init; }
    public bool IsAfterHours { get; init; }
    public IReadOnlyDictionary<string, object?>? Details { get; init; }
}
