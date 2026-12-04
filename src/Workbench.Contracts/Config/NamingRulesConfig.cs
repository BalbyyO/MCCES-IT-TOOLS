namespace Workbench.Contracts.Config;

/// <summary>
/// Identity and workstation naming rules enforced by <c>IdentityFormatter</c>.
/// </summary>
public sealed record NamingRulesConfig
{
    public string UpnDomain { get; init; } = "mil";
    public string ActiveReserveAffiliationCode { get; init; } = "117274";
    public string CivilianAffiliationCode { get; init; } = "117272";
    public int MaxSamAccountNameLength { get; init; } = 20;
    public int MaxComputerNameLength { get; init; } = 15;
    public string WorkstationInfix { get; init; } = "-WKS-";
    public int SerialSuffixLength { get; init; } = 4;
}
