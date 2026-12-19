using System.Text.Json;
using Workbench.App.ViewModels;
using Workbench.Contracts.Config;
using Workbench.Contracts.Serialization;
using Workbench.Core.Config;
using Workbench.Core.Security;
using Workbench.Core.Topology;
using Workbench.Tests.ViewModels;
using Xunit;

namespace Workbench.Tests;

public sealed class SecurityHardeningV201Tests : IDisposable
{
    private readonly string _tempDir;

    public SecurityHardeningV201Tests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mcces-v201-sec-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void WorkbenchJsonOptions_EnforcesMaxDepth32_AndRejectsDeepNesting()
    {
        Assert.Equal(32, WorkbenchJsonOptions.AuditJsonOptions.MaxDepth);
        Assert.Equal(32, WorkbenchJsonOptions.ConfigJsonOptions.MaxDepth);

        var deepJson = string.Concat(Enumerable.Repeat("{\"a\":", 40)) + "1" + string.Concat(Enumerable.Repeat("}", 40));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<JsonElement>(deepJson, WorkbenchJsonOptions.ConfigJsonOptions));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<JsonElement>(deepJson, WorkbenchJsonOptions.AuditJsonOptions));
    }

    [Theory]
    [InlineData(@"\\server.example.local\share\config.json")]
    [InlineData(@"//server.example.local/share/config.json")]
    [InlineData(@"\\.\NUL")]
    [InlineData(@"C:\ProgramData\ITAdminWorkbench\CON.json")]
    [InlineData(@"C:\ProgramData\ITAdminWorkbench\file.json:hiddenstream")]
    [InlineData(@"C:\ProgramData\ITAdminWorkbench\sub\nul.csv")]
    public void PathSafetyValidator_RejectsUnsafeWindowsPaths(string candidate)
    {
        Assert.ThrowsAny<ArgumentException>(() => PathSafetyValidator.EnsureSafeLocalPath(candidate));
    }

    [Fact]
    public void PathSafetyValidator_RejectsRootEscape()
    {
        var root = Path.Combine(_tempDir, "root");
        var outside = Path.Combine(_tempDir, "outside.json");
        Directory.CreateDirectory(root);
        File.WriteAllText(outside, "{}");

        Assert.Throws<UnauthorizedAccessException>(() => PathSafetyValidator.EnsureSafeLocalPath(outside, root));
    }

    [Fact]
    public async Task ConfigManager_RollbackAsync_RejectsBackupOutsideBackupDirectory()
    {
        using var manager = new ConfigManager(_tempDir, enableFileWatcher: false);
        var outsideDir = Path.Combine(_tempDir, "evil");
        Directory.CreateDirectory(outsideDir);
        var rogueFile = Path.Combine(outsideDir, "rogue.json");
        await File.WriteAllTextAsync(rogueFile, "{}");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            manager.RollbackAsync<OperationalMappingsConfig>(ConfigTier.OperationalMappings, rogueFile));
    }

    [Theory]
    [InlineData("OU=Program-A,DC=corp,DC=example,DC=local", true)]
    [InlineData("CN=SG-IT-Admins,OU=Groups,DC=corp,DC=example,DC=local", true)]
    [InlineData("OU=Lab 101,OU=Workstations,DC=corp,DC=example,DC=local", true)]
    [InlineData("OU=Evil)(objectClass=*,DC=corp,DC=example,DC=local", false)]
    [InlineData("OU=Evil/Inject,DC=corp,DC=example,DC=local", false)]
    [InlineData("OU=Evil\r\n,DC=corp,DC=example,DC=local", false)]
    [InlineData("not-a-dn", false)]
    [InlineData("", false)]
    public void AdTopologyService_IsSafeDistinguishedName_ValidatesStrictly(string dn, bool expected)
    {
        Assert.Equal(expected, AdTopologyService.IsSafeDistinguishedName(dn));
    }

    [Fact]
    public void AdTopologyService_EscapeRdnValue_EscapesRfc4514Characters()
    {
        var escaped = AdTopologyService.EscapeRdnValue("#Test,A+B=C;D<E>F\"G\\H ");
        Assert.Equal(@"\#Test\,A\+B\=C\;D\<E\>F\""G\\H\ ", escaped);
        Assert.Equal(@"\ Leading", AdTopologyService.EscapeRdnValue(" Leading"));
    }

    [Fact]
    public async Task SettingsViewModel_BlocksInvalidDnsDhcpAndEndpointManagerUrls()
    {
        using var manager = new ConfigManager(_tempDir, enableFileWatcher: false);
        var sec = new CoreSecurityConfig
        {
            Environment = new EnvironmentSecurityConfig
            {
                DomainFqdn = "corp.example.local",
                DomainControllers = ["dc01.corp.example.local"],
                DnsServers = ["dns01.corp.example.local"],
                DhcpServers = ["dhcp01.corp.example.local"],
                CucmEndpointFqdn = "cucm01.corp.example.local"
            },
            Rbac = new RbacConfig
            {
                LeadAdminGroupName = @"CORP\SG-IT-LeadAdmins",
                LeadAdminGroups = [@"CORP\SG-IT-LeadAdmins"]
            }
        };
        var op = new OperationalMappingsConfig();

        var secDoc = await manager.SaveCoreSecurityAsync(sec, null, isLeadAdmin: true);
        var opDoc = await manager.SaveOperationalMappingsAsync(op, null);

        var leadSession = new FakeUserSessionContext();
        leadSession.Groups.Add(@"CORP\SG-IT-LeadAdmins");
        var vm = new SettingsViewModel(manager, leadSession, new FakeAdBrowserService(), ViewModelTestData.CreateConsole());
        vm.ApplyLoadedDocuments(secDoc, opDoc);

        // Invalid DNS IP literal
        vm.DnsServersCsv = "10.0.0.5";
        await vm.SaveCoreSecurityAsync();
        Assert.True(vm.HasValidationErrors);
        Assert.Contains(vm.ValidationErrors, e => e.Contains("DNS Server", StringComparison.OrdinalIgnoreCase));

        // Valid DNS, invalid DHCP single-label .local
        vm.DnsServersCsv = "dns01.corp.example.local";
        vm.DhcpServersCsv = "dhcp.local";
        await vm.SaveCoreSecurityAsync();
        Assert.True(vm.HasValidationErrors);
        Assert.Contains(vm.ValidationErrors, e => e.Contains("DHCP Server", StringComparison.OrdinalIgnoreCase));

        // Valid DNS & DHCP, invalid Endpoint Manager http:// URL
        vm.DhcpServersCsv = "dhcp01.corp.example.local";
        vm.EndpointManagerEnabled = true;
        vm.EndpointManagerUrl = "http://em01.corp.example.local/api";
        await vm.SaveCoreSecurityAsync();
        Assert.True(vm.HasValidationErrors);
        Assert.Contains(vm.ValidationErrors, e => e.Contains("https://", StringComparison.OrdinalIgnoreCase));

        // IP-literal https URL blocked
        vm.EndpointManagerUrl = "https://10.0.0.9/api";
        await vm.SaveCoreSecurityAsync();
        Assert.True(vm.HasValidationErrors);
        Assert.Contains(vm.ValidationErrors, e => e.Contains("Endpoint Manager URL host", StringComparison.OrdinalIgnoreCase));

        // Valid https FQDN succeeds
        vm.EndpointManagerUrl = "https://em01.corp.example.local/api";
        await vm.SaveCoreSecurityAsync();
        Assert.False(vm.HasValidationErrors);
        Assert.DoesNotContain("blocked", vm.SaveStatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Best-effort temp cleanup
        }
    }
}
