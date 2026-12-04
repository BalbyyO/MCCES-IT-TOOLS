namespace Workbench.Core.Import;

/// <summary>
/// Row-level validation diagnostic emitted during roster parsing.
/// </summary>
public sealed record RosterValidationDiagnostic(
    int RowNumber,
    string ColumnName,
    RosterDiagnosticSeverity Severity,
    string Code,
    string Message,
    string? RawValue = null);
