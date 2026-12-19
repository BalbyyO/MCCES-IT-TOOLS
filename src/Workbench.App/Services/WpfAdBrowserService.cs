using System.DirectoryServices;
using System.IO;
using System.Net.Sockets;
using System.Windows;
using Workbench.App.Views;

namespace Workbench.App.Services;

/// <summary>
/// Active Directory picker & endpoint verification service backed by <see cref="DirectorySearcher"/>
/// and local TCP socket probes (zero external network dependencies).
/// </summary>
public sealed class WpfAdBrowserService : IAdBrowserService
{
    public async Task<string?> BrowseDistinguishedNameAsync(
        AdObjectBrowseKind kind,
        string? domainFqdn,
        string? pinnedDcFqdn)
    {
        var items = await Task.Run(() => QueryAdObjects(kind, domainFqdn, pinnedDcFqdn));

        return Application.Current?.Dispatcher.Invoke(() =>
        {
            var dialog = new AdBrowserDialog(kind, items);
            if (Application.Current?.MainWindow is { IsVisible: true } owner)
            {
                dialog.Owner = owner;
            }

            return dialog.ShowDialog() == true ? dialog.SelectedDistinguishedName : null;
        });
    }

    public async Task<ConnectionTestResult> TestDomainControllerConnectionAsync(
        string? dcFqdn,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(dcFqdn))
        {
            return new ConnectionTestResult(false, "Domain Controller FQDN is empty.");
        }

        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            await client.ConnectAsync(dcFqdn.Trim(), 389, cts.Token);
            return new ConnectionTestResult(true, $"Connected to LDAP (389) on '{dcFqdn.Trim()}'.");
        }
        catch (Exception ex)
        {
            return new ConnectionTestResult(false, $"Could not reach '{dcFqdn.Trim()}:389': {ex.Message}");
        }
    }

    public async Task<ConnectionTestResult> TestCucmConnectionAsync(
        string? cucmEndpointFqdn,
        string? secretFilePath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(cucmEndpointFqdn))
        {
            return new ConnectionTestResult(false, "CUCM Endpoint FQDN is empty.");
        }

        var secretExists = !string.IsNullOrWhiteSpace(secretFilePath) && File.Exists(secretFilePath);
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            await client.ConnectAsync(cucmEndpointFqdn.Trim(), 8443, cts.Token);
            return new ConnectionTestResult(
                true,
                $"Connected to CUCM AXL (8443) on '{cucmEndpointFqdn.Trim()}'. Secret file present: {secretExists}.");
        }
        catch (Exception ex)
        {
            return new ConnectionTestResult(
                false,
                $"Could not reach '{cucmEndpointFqdn.Trim()}:8443' (Secret file present: {secretExists}): {ex.Message}");
        }
    }

    private static IReadOnlyList<AdBrowseItem> QueryAdObjects(
        AdObjectBrowseKind kind,
        string? domainFqdn,
        string? pinnedDcFqdn)
    {
        var results = new List<AdBrowseItem>();
        var targetHost = !string.IsNullOrWhiteSpace(pinnedDcFqdn) ? pinnedDcFqdn.Trim() : domainFqdn?.Trim();
        var baseDn = BuildBaseDn(domainFqdn);

        if (!string.IsNullOrWhiteSpace(targetHost) && !string.IsNullOrWhiteSpace(baseDn))
        {
            try
            {
                using var rootEntry = new DirectoryEntry($"LDAP://{targetHost}/{baseDn}");
                using var searcher = new DirectorySearcher(rootEntry)
                {
                    SearchScope = SearchScope.Subtree,
                    SizeLimit = 200,
                    Filter = kind == AdObjectBrowseKind.OrganizationalUnit
                        ? "(objectClass=organizationalUnit)"
                        : "(objectCategory=group)"
                };
                searcher.PropertiesToLoad.Add("name");
                searcher.PropertiesToLoad.Add("distinguishedName");

                using var found = searcher.FindAll();
                foreach (SearchResult sr in found)
                {
                    var name = sr.Properties["name"] is { Count: > 0 } n ? n[0]?.ToString() ?? string.Empty : string.Empty;
                    var dn = sr.Properties["distinguishedName"] is { Count: > 0 } d ? d[0]?.ToString() ?? string.Empty : string.Empty;
                    if (!string.IsNullOrWhiteSpace(dn))
                    {
                        results.Add(new AdBrowseItem(
                            name,
                            dn,
                            kind == AdObjectBrowseKind.OrganizationalUnit ? "OU" : "Group"));
                    }
                }
            }
            catch
            {
                // Non-domain-joined or unreachable DC: fall back to curated placeholder suggestions below
            }
        }

        if (results.Count == 0 && !string.IsNullOrWhiteSpace(baseDn))
        {
            if (kind == AdObjectBrowseKind.OrganizationalUnit)
            {
                results.Add(new AdBrowseItem("Program-A", $"OU=Program-A,OU=Accounts,OU=Trainees,OU=Division-Alpha,OU=Operations,{baseDn}", "OU (Template)"));
                results.Add(new AdBrowseItem("Program-A-Workstations", $"OU=Program-A-Workstations,OU=Computers,OU=Trainees,OU=Division-Alpha,OU=Operations,{baseDn}", "OU (Template)"));
                results.Add(new AdBrowseItem("PendingDeletion", $"OU=PendingDeletion,OU=Admin,{baseDn}", "OU (Template)"));
            }
            else
            {
                results.Add(new AdBrowseItem("SG-ProgramA-Trainees", $"CN=SG-ProgramA-Trainees,OU=Staging,OU=Admin,{baseDn}", "Group (Template)"));
                results.Add(new AdBrowseItem("SG-IT-Tier2Operators", $"CN=SG-IT-Tier2Operators,OU=Staging,OU=Admin,{baseDn}", "Group (Template)"));
            }
        }

        return results.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string BuildBaseDn(string? domainFqdn)
    {
        if (string.IsNullOrWhiteSpace(domainFqdn))
        {
            return "DC=corp,DC=example,DC=local";
        }

        var parts = domainFqdn.Trim().Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0
            ? "DC=corp,DC=example,DC=mil"
            : string.Join(",", parts.Select(p => $"DC={p}"));
    }
}
