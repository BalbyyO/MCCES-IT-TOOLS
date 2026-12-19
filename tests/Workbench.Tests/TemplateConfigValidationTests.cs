using System.Text.Json;
using Workbench.Contracts;
using Workbench.Contracts.Config;
using Workbench.Contracts.Serialization;
using Xunit;

namespace Workbench.Tests;

public sealed class TemplateConfigValidationTests
{
    [Fact]
    public void CoreSecurityTemplate_ParsesCleanlyIntoCoreSecurityConfig()
    {
        var path = LocateRepoFile("config", "core-security.template.json");
        var json = File.ReadAllText(path);

        var config = JsonSerializer.Deserialize<CoreSecurityConfig>(json, WorkbenchJsonOptions.ConfigJsonOptions);

        Assert.NotNull(config);
        Assert.Equal("2.0", config.SchemaVersion);
        Assert.Equal("corp.example.local", config.Environment.DomainFqdn);
        Assert.Contains("dns01.corp.example.local", config.Environment.DnsServers);
        Assert.Contains("dhcp01.corp.example.local", config.Environment.DhcpServers);
        Assert.NotNull(config.Rbac.Matrix);
        Assert.Contains("CORP\\SG-IT-LapsDecryptors", config.Rbac.Matrix.LapsDecrypt);
        Assert.True(config.Environment.RequireAuthenticodeForPlugins);
        Assert.NotEmpty(config.Environment.AllowedCodeSigningThumbprints);
        Assert.Equal(30, config.ConfigRetention.MaxBackupRevisions);
        Assert.Equal(WorkbenchEventIds.DefaultMirroredEventIds, config.Audit.WindowsEventLogMirrorEventIds);
        Assert.Contains("msFVE-RecoveryPassword", config.Audit.RedactedKeys);
        Assert.Contains("msLAPS-EncryptedPasswordHistory", config.Audit.RedactedKeys);
        Assert.Contains("temporaryPin", config.Audit.RedactedKeys);
    }

    [Fact]
    public void OperationalMappingsTemplate_ParsesCleanlyIntoOperationalMappingsConfig()
    {
        var path = LocateRepoFile("config", "operational-mappings.template.json");
        var json = File.ReadAllText(path);

        var config = JsonSerializer.Deserialize<OperationalMappingsConfig>(json, WorkbenchJsonOptions.ConfigJsonOptions);

        Assert.NotNull(config);
        Assert.Equal("2.0", config.SchemaVersion);
        Assert.Equal("EnterpriseEmployeeId", config.NamingRules.UpnFormatMode);
        Assert.Equal("corp.example.local", config.NamingRules.UpnDomain);
        Assert.Equal("117274", config.NamingRules.ActiveReserveAffiliationCode);
        Assert.Equal("117272", config.NamingRules.CivilianAffiliationCode);
        Assert.Equal(20, config.NamingRules.MaxSamAccountNameLength);
        Assert.Equal(15, config.NamingRules.MaxComputerNameLength);
        Assert.Equal("DirectAxlSwap", config.Cucm.RoomSwapMode);
        Assert.NotEmpty(config.Cucm.DnPools);
        Assert.NotEmpty(config.Cucm.Instructors);
        Assert.Equal(30, config.VaultRules.ClipboardClearSeconds);
        Assert.NotEmpty(config.Courses);
        Assert.True(config.Courses[0].EnableDynamicChildOus);
        Assert.NotNull(config.Courses[0].TargetUserOuGuid);
        Assert.NotEmpty(config.Courses[0].DefaultSecurityGroupRefs);
        Assert.NotEmpty(config.Rooms);
        Assert.NotNull(config.Rooms[0].TargetComputerOuGuid);
        Assert.StartsWith("SEP", config.Rooms[0].InstructorPhoneMac);
    }

    private static string LocateRepoFile(params string[] relativeSegments)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MCCES-IT-TOOLS.sln")))
            {
                return Path.Combine([dir.FullName, .. relativeSegments]);
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("Could not locate repository root containing MCCES-IT-TOOLS.sln.");
    }
}
