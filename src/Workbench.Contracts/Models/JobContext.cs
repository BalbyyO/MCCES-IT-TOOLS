namespace Workbench.Contracts.Models;

/// <summary>
/// Execution context passed to PowerShell plugins and correlated across audit events.
/// </summary>
public sealed record JobContext
{
    public required Guid CorrelationId { get; init; }
    public required string OperatorSam { get; init; }
    public required int RdpSessionId { get; init; }
    public required string MachineName { get; init; }
    public DateTimeOffset StartedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public string? TicketReference { get; init; }
    public bool WhatIf { get; init; }
    public string? CourseCode { get; init; }
    public string? RoomCode { get; init; }
    public string? PinnedDcFqdn { get; init; }
    public string? ReasonTicket { get; init; }
    public string? InitiatorUpn { get; init; }
    public string? ClassId { get; init; }
    public string? ActionName { get; init; }
    public IReadOnlyDictionary<string, object?> Parameters { get; init; } = new Dictionary<string, object?>();
}
