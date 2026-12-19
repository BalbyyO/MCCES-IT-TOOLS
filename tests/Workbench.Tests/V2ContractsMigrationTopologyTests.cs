using System.Text.Json;
using Workbench.Contracts;
using Workbench.Contracts.Config;
using Workbench.Contracts.Serialization;
using Workbench.Core.Config;
using Workbench.Core.Import;
using Workbench.Core.Logging;
using Workbench.Core.Topology;
using Workbench.Core.Validation;
using Xunit;

namespace Workbench.Tests;

public sealed class V2ContractsMigrationTopologyTests : IDisposable
{
    private readonly string _tempDir;

    public V2ContractsMigrationTopologyTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mcces-v2-core-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public async Task ConfigManager_MigratesV1SchemaInMemoryWithoutModifyingDiskOnRead()
    {
        using var manager = new ConfigManager(_tempDir, enableFileWatcher: false);
        const string legacyCoreJson = """
            {
              "schemaVersion": "1.0",
              "environment": {
                "domainFqdn": "corp.example.local",
                "domainControllers": ["dc01.corp.example.local"]
              },
              "rbac": {
                "leadAdminGroupName": "CORP\\SG-IT-LeadAdmins",
                "leadAdminGroups": ["CORP\\SG-IT-LeadAdmins"],
                "itAdminGroups": ["CORP\\SG-IT-Tier2Operators"]
              }
            }
            """;

        const string legacyOpJson = """
            {
              "schemaVersion": 1,
              "courses": [
                {
                  "courseCode": "PRGA",
                  "displayName": "Program-A",
                  "targetUserOuDn": "OU=Program-A,DC=corp,DC=example,DC=local",
                  "defaultSecurityGroups": ["SG-ProgramA-Trainees"]
                }
              ],
              "rooms": []
            }
            """;

        await File.WriteAllTextAsync(manager.CoreSecurityPath, legacyCoreJson);
        await File.WriteAllTextAsync(manager.OperationalMappingsPath, legacyOpJson);

        var loadedCore = await manager.LoadCoreSecurityAsync();
        var loadedOp = await manager.LoadOperationalMappingsAsync();

        // Upgraded strictly in-memory
        Assert.Equal("2.0", loadedCore.Value.SchemaVersion);
        Assert.Contains(@"CORP\SG-IT-LeadAdmins", loadedCore.Value.Rbac.Matrix.CoreSecurity);
        Assert.Contains(@"CORP\SG-IT-Tier2Operators", loadedCore.Value.Rbac.Matrix.GpoInspector);
        Assert.Equal("2.0", loadedOp.Value.SchemaVersion);
        Assert.Single(loadedOp.Value.Courses[0].DefaultSecurityGroupRefs);
        Assert.Equal("SG-ProgramA-Trainees", loadedOp.Value.Courses[0].DefaultSecurityGroupRefs[0].DisplayName);

        // Disk untouched (no sidecar mismatch / no Event 1036 for read-only users)
        Assert.Contains("\"1.0\"", await File.ReadAllTextAsync(manager.CoreSecurityPath));
        Assert.Contains("\"schemaVersion\": 1", await File.ReadAllTextAsync(manager.OperationalMappingsPath));

        // Saving v2 backs up original v1 file automatically
        var saved = await manager.SaveCoreSecurityAsync(loadedCore.Value, loadedCore.ContentHash, isLeadAdmin: true);
        Assert.Equal("2.0", saved.Value.SchemaVersion);
        Assert.NotEmpty(manager.ListBackups(ConfigTier.CoreSecurity));
    }

    [Fact]
    public void SecretRedactor_RedactsPinsAndLapsEncryptedHistory()
    {
        var redactor = new SecretRedactor();
        var input = new Dictionary<string, object?>
        {
            ["newPin"] = "994821",
            ["temporaryPin"] = "112233",
            ["bitlockerPin"] = "445566",
            ["msLAPS-EncryptedPasswordHistory"] = "encrypted-blob",
            ["lapsPasswordHistory"] = "old-pass",
            ["note"] = "Key: 123456-234567-345678-456789-567890-678901-789012-890123"
        };

        var redacted = redactor.RedactDictionary(input)!;
        Assert.Equal(SecretRedactor.RedactedValue, redacted["newPin"]);
        Assert.Equal(SecretRedactor.RedactedValue, redacted["temporaryPin"]);
        Assert.Equal(SecretRedactor.RedactedValue, redacted["bitlockerPin"]);
        Assert.Equal(SecretRedactor.RedactedValue, redacted["msLAPS-EncryptedPasswordHistory"]);
        Assert.Equal(SecretRedactor.RedactedValue, redacted["lapsPasswordHistory"]);
        Assert.Contains(SecretRedactor.RedactedBitLockerValue, redacted["note"]?.ToString());
    }

    [Fact]
    public void IdentityFormatter_And_RosterImporter_SupportEnterpriseAndDodModes()
    {
        var entRules = new NamingRulesConfig { UpnFormatMode = "EnterpriseEmployeeId", UpnDomain = "corp.example.local" };
        Assert.Equal("EMP-4092@corp.example.local", IdentityFormatter.FormatUpn("EMP-4092", PersonnelComponent.Active, entRules));

        var dodRules = new NamingRulesConfig { UpnFormatMode = "DodAffiliationCode", UpnDomain = "mil" };
        Assert.Equal("1234567890117274@mil", IdentityFormatter.FormatUpn("1234567890", PersonnelComponent.Active, dodRules));
        Assert.Equal("1234567890117272@mil", IdentityFormatter.FormatUpn("1234567890", PersonnelComponent.Civilian, dodRules));

        var importer = new RosterImporter();
        const string entCsv = """
            EmployeeID,FirstName,LastName,Rank,Component,CourseCode
            EMP-4092,Jordan,Rivera,Staff,Active,PRGA
            """;
        var res = importer.ImportCsvContent(entCsv, upnFormatMode: "EnterpriseEmployeeId");
        Assert.False(res.HasErrors);
        Assert.Single(res.ValidRows);
        Assert.Equal("EMP-4092", res.ValidRows[0].Edipi);
    }

    [Fact]
    public async Task AdTopologyService_DetectsGuidPathDrift_EnumeratesNestedChildOus_AndEnforcesRbacOnCreate()
    {
        var movedGuid = Guid.Parse("11111111-1111-4111-8111-111111111101");
        var missingGuid = Guid.Parse("99999999-9999-4999-8999-999999999999");
        const string parentOu = "OU=Program-A,OU=Accounts,OU=Trainees,OU=Division-Alpha,OU=Operations,DC=corp,DC=example,DC=local";
        const string movedNewDn = "OU=Program-A-Renamed,OU=Division-Alpha,OU=Operations,DC=corp,DC=example,DC=local";

        var fakeAdapter = new FakeDirectoryAdapter
        {
            ByGuid =
            {
                [movedGuid] = new AdObjectReference
                {
                    ObjectGuid = movedGuid,
                    DistinguishedName = movedNewDn,
                    DisplayName = "Program-A-Renamed"
                }
            },
            SearchItems =
            [
                new AdObjectReference { DistinguishedName = parentOu, DisplayName = "Program-A" },
                new AdObjectReference { DistinguishedName = $"OU=Cohort-01,{parentOu}", DisplayName = "Cohort-01" },
                new AdObjectReference { DistinguishedName = $"OU=Cohort-01.5,OU=Overflow-Cohorts,{parentOu}", DisplayName = "Cohort-01.5" }
            ]
        };

        var topology = new AdTopologyService(auditLogger: null, fakeAdapter);
        var mappings = new OperationalMappingsConfig
        {
            Courses =
            [
                new CourseConfig
                {
                    CourseCode = "PRGA",
                    TargetUserOuDn = parentOu,
                    TargetUserOuGuid = movedGuid
                }
            ],
            Rooms =
            [
                new RoomConfig
                {
                    RoomCode = "LAB999",
                    SectionPrefix = "LAB999",
                    TargetComputerOuDn = "OU=Deleted,DC=corp,DC=example,DC=local",
                    TargetComputerOuGuid = missingGuid
                }
            ]
        };

        var health = await topology.SyncAdHealthAsync(mappings, "dc01.corp.example.local");
        Assert.Contains(health, h => h.Reference.HealthStatus == AdReferenceHealthStatus.PathDrift && h.Reference.DistinguishedName == movedNewDn && h.Reference.DriftedFromDn == parentOu);
        Assert.Contains(health, h => h.Reference.HealthStatus == AdReferenceHealthStatus.Missing && h.EntityLabel == "LAB999");

        var children = await topology.GetChildOusAsync(parentOu, "dc01.corp.example.local");
        Assert.Equal(2, children.Count);
        Assert.Equal("Cohort-01", children[0].RelativePath);
        Assert.Equal("Overflow-Cohorts/Cohort-01.5", children[1].RelativePath);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            topology.CreateSubOuAsync(parentOu, "Cohort-03", "dc01.corp.example.local", isAuthorized: false));

        var created = await topology.CreateSubOuAsync(parentOu, "Cohort-03", "dc01.corp.example.local", isAuthorized: true);
        Assert.Equal("Cohort-03", created.DisplayName);
        Assert.Contains("OU=Cohort-03,", created.DistinguishedName);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class FakeDirectoryAdapter : IAdDirectoryAdapter
    {
        public Dictionary<Guid, AdObjectReference> ByGuid { get; } = [];
        public Dictionary<string, AdObjectReference> ByDn { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<AdObjectReference> SearchItems { get; set; } = [];

        public IReadOnlyList<AdObjectReference> Search(string targetHost, string baseDn, string ldapFilter, int sizeLimit)
            => SearchItems;

        public AdObjectReference? ResolveByGuid(string targetHost, Guid objectGuid)
            => ByGuid.GetValueOrDefault(objectGuid);

        public AdObjectReference? ResolveByDn(string targetHost, string distinguishedName)
            => ByDn.GetValueOrDefault(distinguishedName);

        public AdObjectReference CreateOrganizationalUnit(string targetHost, string parentOuDn, string ouName)
            => new()
            {
                ObjectGuid = Guid.NewGuid(),
                DistinguishedName = $"OU={ouName},{parentOuDn}",
                DisplayName = ouName,
                HealthStatus = AdReferenceHealthStatus.Synced
            };
    }
}
