namespace Workbench.Contracts.Config;

/// <summary>
/// Course-specific Active Directory OU, security group, and home directory mappings.
/// </summary>
public sealed record CourseConfig
{
    public required string CourseCode { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public required string TargetUserOuDn { get; init; }
    public IReadOnlyList<string> DefaultSecurityGroups { get; init; } = [];
    public string? HomeDriveBaseUnc { get; init; }
    public string? ExchangeDistributionGroup { get; init; }
    public int DefaultAccountExpirationDays { get; init; } = 90;
}
