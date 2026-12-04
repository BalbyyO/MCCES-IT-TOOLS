using System.Text.Json.Serialization;

namespace Workbench.Contracts.Models;

/// <summary>
/// Structured outcome returned by a PowerShell plugin step.
/// </summary>
public sealed record PluginStepResult
{
    public required string PluginId { get; init; }
    public required string StepName { get; init; }
    public required bool Success { get; init; }
    public required string Status { get; init; }
    public int EventId { get; init; } = WorkbenchEventIds.PluginStepSucceeded;
    public AuditSeverity Severity { get; init; } = AuditSeverity.Info;
    public required string Message { get; init; }
    public string? Target { get; init; }
    public TimeSpan Duration { get; init; }
    public IReadOnlyDictionary<string, object?> Details { get; init; } = new Dictionary<string, object?>();
    public IReadOnlyDictionary<string, object?>? BeforeState { get; init; }
    public IReadOnlyDictionary<string, object?>? AfterState { get; init; }
    public string? TechnicalError { get; init; }

    /// <summary>
    /// Ephemeral secrets returned in-memory to callers; strictly excluded from JSON serialization and logs.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, string>? TransientSecrets { get; init; }
}
