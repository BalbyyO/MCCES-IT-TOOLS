namespace Workbench.Contracts.Models;

/// <summary>
/// Severity levels for audit events and plugin step results.
/// </summary>
public enum AuditSeverity
{
    Info = 0,
    Warning = 1,
    Error = 2,
    Critical = 3,
    Security = 4
}
