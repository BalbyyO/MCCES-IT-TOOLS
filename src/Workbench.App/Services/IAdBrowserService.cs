namespace Workbench.App.Services;

public enum AdObjectBrowseKind
{
    OrganizationalUnit = 0,
    SecurityGroup = 1
}

public sealed record AdBrowseItem(string Name, string DistinguishedName, string Category);

public sealed record ConnectionTestResult(bool Success, string Summary);

/// <summary>
/// Provides AD OU/Group browsing dialogs and connectivity checks for Core Security settings.
/// </summary>
public interface IAdBrowserService
{
    Task<string?> BrowseDistinguishedNameAsync(
        AdObjectBrowseKind kind,
        string? domainFqdn,
        string? pinnedDcFqdn);

    Task<ConnectionTestResult> TestDomainControllerConnectionAsync(
        string? dcFqdn,
        CancellationToken cancellationToken = default);

    Task<ConnectionTestResult> TestCucmConnectionAsync(
        string? cucmEndpointFqdn,
        string? secretFilePath,
        CancellationToken cancellationToken = default);
}
