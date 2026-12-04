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
        Assert.Equal("1.0", config.SchemaVersion);
        Assert.Equal("corp.example.mil", config.Environment.DomainFqdn);
        Assert.True(config.Environment.RequireAuthenticodeForPlugins);
        Assert.NotEmpty(config.Environment.AllowedCodeSigningThumbprints);
        Assert.Equal(30, config.ConfigRetention.MaxBackupRevisions);
        Assert.Equal(WorkbenchEventIds.DefaultMirroredEventIds, config.Audit.WindowsEventLogMirrorEventIds);
        Assert.Contains("msFVE-RecoveryPassword", config.Audit.RedactedKeys);
    }

    [Fact]
    public void OperationalMappingsTemplate_ParsesCleanlyIntoOperationalMappingsConfig()
    {
        var path = LocateRepoFile("config", "operational-mappings.template.json");
        var json = File.ReadAllText(path);

        var config = JsonSerializer.Deserialize<OperationalMappingsConfig>(json, WorkbenchJsonOptions.ConfigJsonOptions);

        Assert.NotNull(config);
        Assert.Equal("1.0", config.SchemaVersion);
        Assert.Equal("mil", config.NamingRules.UpnDomain);
        Assert.Equal("117274", config.NamingRules.ActiveReserveAffiliationCode);
        Assert.Equal("117272", config.NamingRules.CivilianAffiliationCode);
        Assert.Equal(20, config.NamingRules.MaxSamAccountNameLength);
        Assert.Equal(15, config.NamingRules.MaxComputerNameLength);
        Assert.Equal("DirectAxlSwap", config.Cucm.RoomSwapMode);
        Assert.NotEmpty(config.Cucm.DnPools);
        Assert.NotEmpty(config.Cucm.Instructors);
        Assert.Equal(30, config.VaultRules.ClipboardClearSeconds);
        Assert.NotEmpty(config.Courses);
        Assert.NotEmpty(config.Rooms);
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
