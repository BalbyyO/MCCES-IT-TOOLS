using Workbench.Core.Validation;

namespace Workbench.Core.Import;

/// <summary>
/// Sanitized, validated student/personnel roster record ready for provisioning workflows.
/// </summary>
public sealed record RosterEntry
{
    public required int RowNumber { get; init; }
    public required string Edipi { get; init; }
    public required string FirstName { get; init; }
    public required string LastName { get; init; }
    public string Rank { get; init; } = string.Empty;
    public required PersonnelComponent Component { get; init; }
    public string? CourseCode { get; init; }
}
