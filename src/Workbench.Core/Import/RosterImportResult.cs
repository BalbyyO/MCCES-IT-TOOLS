namespace Workbench.Core.Import;

/// <summary>
/// Result of importing and validating an offline CSV or XLSX roster file.
/// </summary>
public sealed record RosterImportResult(
    IReadOnlyList<RosterEntry> ValidRows,
    IReadOnlyList<RosterValidationDiagnostic> Diagnostics,
    int TotalRowsProcessed)
{
    public bool HasErrors => Diagnostics.Any(d => d.Severity == RosterDiagnosticSeverity.Error);
}
