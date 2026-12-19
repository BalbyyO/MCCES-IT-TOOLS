namespace Workbench.Contracts.Config;

/// <summary>
/// Classroom / lab workstation naming and OU mapping.
/// </summary>
public sealed record RoomConfig
{
    public required string RoomCode { get; init; }
    public string Building { get; init; } = string.Empty;
    public required string SectionPrefix { get; init; }
    public required string TargetComputerOuDn { get; init; }
    public Guid? TargetComputerOuGuid { get; init; }
    public string? VlanName { get; init; }
    public int SeatCapacity { get; init; }
    public string? InstructorPhoneMac { get; init; }
    public string? CurrentInstructorName { get; init; }
}
