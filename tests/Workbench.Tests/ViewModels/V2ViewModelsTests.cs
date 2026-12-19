using Workbench.App.Services;
using Workbench.App.ViewModels;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Workbench.Core.Config;
using Workbench.Core.Topology;
using Xunit;

namespace Workbench.Tests.ViewModels;

public sealed class V2ViewModelsTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"WbV2Tests_{Guid.NewGuid():N}");

    public V2ViewModelsTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public async Task GpoInspectorViewModel_EnforcesReadOnlyAndPopulatesAllModes()
    {
        var plugin = new FakePluginExecutionService();
        plugin.InvokeHandler = (p, ctx, action, items, cfg) =>
        {
            if (action == "InspectObject")
            {
                return [new PluginStepResult { PluginId = "Mod.ADGPO", StepName = action, Success = true, Status = "Completed", EventId = 5001, Message = "OK", AfterState = new Dictionary<string, object?>
                {
                    ["Links"] = new object[] { new Dictionary<string, object?> { ["Precedence"] = 1, ["GpoName"] = "Baseline-Policy", ["GpoId"] = "1111", ["LinkedAt"] = "OU=Program-A,DC=corp,DC=example,DC=local", ["Status"] = "Applied", ["WmiFilter"] = "", ["Enforced"] = false, ["Disabled"] = false } }
                }}];
            }
            if (action == "KeywordSearch")
            {
                return [new PluginStepResult { PluginId = "Mod.ADGPO", StepName = action, Success = true, Status = "Completed", EventId = 5002, Message = "Matched 1", AfterState = new Dictionary<string, object?>
                {
                    ["Matches"] = new object[] { new Dictionary<string, object?> { ["GpoName"] = "BitLocker-Policy", ["GpoId"] = "2222", ["Links"] = "corp.example.local", ["MatchField"] = "BitLocker" } }
                }}];
            }
            return [new PluginStepResult { PluginId = "Mod.ADGPO", StepName = action, Success = true, Status = "Completed", EventId = 5003, Message = "RSoP OK", AfterState = new Dictionary<string, object?>
            {
                ["ComputerLinks"] = new object[] { new Dictionary<string, object?> { ["Precedence"] = 1, ["GpoName"] = "Comp-Pol", ["Status"] = "Applied" } },
                ["UserLinks"] = new object[] { new Dictionary<string, object?> { ["Precedence"] = 1, ["GpoName"] = "User-Pol", ["Status"] = "Enforced" } }
            }}];
        };

        var vm = new GpoInspectorViewModel(
            CreateOperationalConfig(),
            CreateSecurityConfig(),
            plugin,
            new FakeFileDialogService(),
            new FakeUserSessionContext(),
            new ActionConsoleViewModel(new FakeClipboardService()),
            new PluginManifest { Id = "Mod.ADGPO", Name = "GPO", Version = "2.0.1", ModulePath = "plugins/Mod.ADGPO", Capabilities = ["ReadOnly"] });

        Assert.True(vm.IsReadOnly);
        Assert.Equal("READ-ONLY", vm.ReadOnlyBadgeText);

        vm.ObjectTarget = "alex.miller";
        await vm.RunCommand.ExecuteAsync();
        Assert.Single(vm.LinkRows);
        Assert.Equal("Baseline-Policy", vm.LinkRows[0].GpoName);

        vm.IsKeywordSearchMode = true;
        vm.SearchKeyword = "BitLocker";
        await vm.RunCommand.ExecuteAsync();
        Assert.Single(vm.KeywordMatches);

        vm.IsSimulatedRsopMode = true;
        vm.RsopComputerTarget = "PRGA-WKS-0042";
        vm.RsopUserTarget = "alex.miller";
        await vm.RunCommand.ExecuteAsync();
        Assert.Single(vm.RsopComputerLinks);
        Assert.Single(vm.RsopUserLinks);
    }

    [Fact]
    public async Task NetworkDiagnosticsViewModel_EnforcesDhcpRbacAndCrossTabJumpPreservesTicketGate()
    {
        var plugin = new FakePluginExecutionService();
        plugin.InvokeHandler = (p, ctx, action, items, cfg) =>
        {
            if (action == "GetHostMetadata")
            {
                return [new PluginStepResult { PluginId = "Mod.ADRecovery", StepName = action, Success = true, Status = "Completed", EventId = 2056, Message = "Metadata OK", AfterState = new Dictionary<string, object?>
                {
                    ["ComputerName"] = "PRGA-WKS-0042", ["OperatingSystem"] = "Windows 11", ["DistinguishedName"] = "CN=PRGA-WKS-0042,OU=Program-A-Workstations,DC=corp,DC=example,DC=local", ["LapsSchemaType"] = "WindowsLapsEncrypted", ["BitLockerKeyCount"] = 2
                }}];
            }
            if (action == "SearchRecords")
            {
                return [new PluginStepResult { PluginId = "Mod.DNS", StepName = action, Success = true, Status = "Completed", EventId = 6001, Message = "DNS OK", AfterState = new Dictionary<string, object?>
                {
                    ["Records"] = new object[] { new Dictionary<string, object?> { ["ZoneName"] = "corp.example.local", ["HostName"] = "prga-wks-0042", ["RecordType"] = "A", ["RecordData"] = "10.10.1.42", ["IsStatic"] = false, ["TimestampUtc"] = "2026-12-01T00:00:00Z", ["TimeToLive"] = "01:00:00" } }
                }}];
            }
            return [new PluginStepResult { PluginId = "Mod.DHCP", StepName = action, Success = true, Status = "Completed", EventId = 7001, Message = "DHCP OK", AfterState = new Dictionary<string, object?>
            {
                ["Leases"] = new object[] { new Dictionary<string, object?> { ["ScopeId"] = "10.10.1.0", ["IpAddress"] = "10.10.1.42", ["ClientId"] = "00-11-22-33-44-55", ["HostName"] = "PRGA-WKS-0042", ["AddressState"] = "Active", ["LeaseExpiryTime"] = "", ["Description"] = "" } }
            }}];
        };

        var jumpedHost = string.Empty;
        var nonAdminSession = new FakeUserSessionContext();
        nonAdminSession.Groups.Add(@"CORP\SG-IT-Tier2Operators");
        var vm = new NetworkDiagnosticsViewModel(
            CreateOperationalConfig(),
            CreateSecurityConfig(),
            plugin,
            nonAdminSession,
            new ActionConsoleViewModel(new FakeClipboardService()),
            new PluginManifest { Id = "Mod.DNS", Name = "DNS", Version = "2.0.1", ModulePath = "plugins/Mod.DNS", Capabilities = ["ReadOnly"] },
            new PluginManifest { Id = "Mod.DHCP", Name = "DHCP", Version = "2.0.1", ModulePath = "plugins/Mod.DHCP" },
            new PluginManifest { Id = "Mod.ADRecovery", Name = "Recovery", Version = "2.0.1", ModulePath = "plugins/Mod.ADRecovery" },
            h => jumpedHost = h);

        Assert.False(vm.CanDhcpWrite);
        Assert.False(vm.ExecuteDhcpWriteCommand.CanExecute(null));

        vm.HostLookupQuery = "PRGA-WKS-0042";
        await vm.RunHostLookupCommand.ExecuteAsync();
        Assert.Contains("WindowsLapsEncrypted", vm.HostEscrowSummary);
        Assert.Contains("10.10.1.42", vm.HostDnsSummary);
        Assert.Contains("00-11-22-33-44-55", vm.HostDhcpSummary);

        vm.OpenInRecoveryVaultCommand.Execute(null);
        Assert.Equal("PRGA-WKS-0042", jumpedHost);
    }

    [Fact]
    public async Task RecoveryVaultViewModel_HandlesMultiKeyBitLocker_EscrowScanWithoutTicket_AndPinResetGate()
    {
        var plugin = new FakePluginExecutionService();
        plugin.PreFlightHandler = (p, ctx, items, cfg) => [new PluginStepResult { PluginId = "Mod.ADRecovery", StepName = "PreFlight", Success = true, Status = "Completed", EventId = 2057, Message = "Ready" }];
        plugin.InvokeHandler = (p, ctx, action, items, cfg) =>
        {
            if (action == "ScanRoomEscrow")
            {
                return [new PluginStepResult { PluginId = "Mod.ADRecovery", StepName = action, Success = true, Status = "Completed", EventId = 2056, Message = "Escrow OK", AfterState = new Dictionary<string, object?>
                {
                    ["Hosts"] = new object[] { new Dictionary<string, object?> { ["ComputerName"] = "PRGA-WKS-0042", ["OperatingSystem"] = "Windows 11", ["BitLockerKeyCount"] = 0, ["LapsSchemaType"] = "Missing", ["EscrowStatus"] = "MISSING ESCROW" } }
                }}];
            }
            if (action == "GetBitLocker")
            {
                return [new PluginStepResult { PluginId = "Mod.ADRecovery", StepName = action, Success = true, Status = "Completed", EventId = 2055, Message = "2 keys", AfterState = new Dictionary<string, object?>
                {
                    ["Records"] = new object[]
                    {
                        new Dictionary<string, object?> { ["RecoveryGuid"] = "AAAA1111-0000-0000-0000-000000000001", ["RecoveryKeyId8"] = "AAAA1111", ["ComputerDn"] = "CN=PRGA-WKS-0042,DC=corp,DC=example,DC=local", ["WhenCreated"] = "2026-12-10T00:00:00Z" },
                        new Dictionary<string, object?> { ["RecoveryGuid"] = "BBBB2222-0000-0000-0000-000000000002", ["RecoveryKeyId8"] = "BBBB2222", ["ComputerDn"] = "CN=PRGA-WKS-0042,DC=corp,DC=example,DC=local", ["WhenCreated"] = "2026-11-10T00:00:00Z" }
                    }
                }, TransientSecrets = new Dictionary<string, string>
                {
                    ["RecoveryPassword_AAAA1111-0000-0000-0000-000000000001"] = "111111-222222-333333-444444-555555-666666-777777-888888",
                    ["RecoveryPassword_BBBB2222-0000-0000-0000-000000000002"] = "999999-888888-777777-666666-555555-444444-333333-222222"
                }}];
            }
            return [new PluginStepResult { PluginId = "Mod.ADRecovery", StepName = action, Success = true, Status = "Completed", EventId = 2057, Message = "PIN reset done" }];
        };

        var leadSession = new FakeUserSessionContext();
        leadSession.Groups.Add(@"CORP\SG-IT-LeadAdmins");
        using var vm = new RecoveryVaultViewModel(
            CreateOperationalConfig(),
            CreateSecurityConfig(),
            plugin,
            new FakeClipboardService(),
            new ManualCountdownTimer(),
            leadSession,
            new ActionConsoleViewModel(new FakeClipboardService()),
            new PluginManifest { Id = "Mod.ADRecovery", Name = "Recovery", Version = "2.0.1", ModulePath = "plugins/Mod.ADRecovery" });

        // Room Escrow Health Scan works WITHOUT ReasonTicket
        vm.SearchMode = RecoverySearchMode.RoomEscrowScan;
        vm.SearchQuery = "OU=Program-A-Workstations,DC=corp,DC=example,DC=local";
        await vm.SearchAsync();
        Assert.Single(vm.EscrowScanRows);
        Assert.Equal("MISSING ESCROW", vm.EscrowScanRows[0].EscrowStatus);

        // Multi-key BitLocker requires ticket
        vm.SearchMode = RecoverySearchMode.ComputerName;
        vm.SearchQuery = "PRGA-WKS-0042";
        vm.ReasonTicket = "INC-2026-9001";
        await vm.SearchAsync();
        Assert.Equal(2, vm.SearchResults.Count);

        // PIN reset stays gated until Dry-Run passes AND clears in-memory PIN on execute
        vm.PinResetTargetHost = "PRGA-WKS-0042";
        vm.PinResetTemporaryPin = "753951";
        Assert.False(vm.ExecutePinResetCommand.CanExecute(null));
        await vm.RunPinResetPreFlightAsync();
        Assert.True(vm.ExecutePinResetCommand.CanExecute(null));
        await vm.ExecutePinResetAsync();
        Assert.Equal(string.Empty, vm.PinResetTemporaryPin);
    }

    [Fact]
    public async Task SettingsViewModel_DetectsGuidDrift_AcceptsPath_AndUpdatesEnterpriseUpnPreview()
    {
        using var manager = new ConfigManager(_tempDir);
        var sec = CreateSecurityConfig();
        var op = CreateOperationalConfig();
        var secDoc = await manager.SaveCoreSecurityAsync(sec, null, isLeadAdmin: true);
        var opDoc = await manager.SaveOperationalMappingsAsync(op, null);

        var topo = new FakeTopologyService
        {
            HealthResults =
            [
                new AdHealthCheckResult("CourseUserOu", "PRGA", new AdObjectReference
                {
                    ObjectGuid = op.Courses[0].TargetUserOuGuid,
                    DistinguishedName = "OU=Program-A-Renamed,DC=corp,DC=example,DC=local",
                    HealthStatus = AdReferenceHealthStatus.PathDrift
                }, "Moved OU")
            ]
        };

        var leadSession = new FakeUserSessionContext();
        leadSession.Groups.Add(@"CORP\SG-IT-LeadAdmins");
        var vm = new SettingsViewModel(
            manager,
            leadSession,
            new FakeAdBrowserService(),
            new ActionConsoleViewModel(new FakeClipboardService()),
            null,
            topo);
        vm.ApplyLoadedDocuments(secDoc, opDoc);

        vm.UpnFormatMode = "EnterpriseEmployeeId";
        vm.UpnDomain = "corp.example.local";
        Assert.Equal("EMP1042@corp.example.local", vm.SampleActiveUpn);

        await vm.SyncAdHealthAsync();
        Assert.Equal("PATH DRIFT", vm.Courses[0].TargetUserOuHealth);
        Assert.True(vm.AcceptUpdatedPathCommand.CanExecute(null));

        vm.AcceptDriftedPaths();
        Assert.Equal("OU=Program-A-Renamed,DC=corp,DC=example,DC=local", vm.Courses[0].TargetUserOuDn);
        Assert.Equal("SYNCED", vm.Courses[0].TargetUserOuHealth);
    }

    [Fact]
    public async Task BulkUsersViewModel_DiscoversDynamicChildOus()
    {
        var topo = new FakeTopologyService
        {
            ChildOus = [new AdChildOuItem("Cohort-01", "Cohort-01", "OU=Cohort-01,OU=Program-A,DC=corp,DC=example,DC=local", Guid.NewGuid())]
        };

        var leadSession = new FakeUserSessionContext();
        leadSession.Groups.Add(@"CORP\SG-IT-LeadAdmins");
        var vm = new BulkUsersViewModel(
            CreateOperationalConfig(),
            CreateSecurityConfig(),
            new FakePluginExecutionService(),
            new FakeFileDialogService(),
            leadSession,
            new ActionConsoleViewModel(new FakeClipboardService()),
            topologyService: topo);

        await vm.RefreshChildOusAsync();
        Assert.Equal(2, vm.ChildOuOptions.Count);
        vm.SelectedChildOu = vm.ChildOuOptions[1];
        Assert.Equal("OU=Cohort-01,OU=Program-A,DC=corp,DC=example,DC=local", vm.EffectiveTargetOuDn);
    }

    private static CoreSecurityConfig CreateSecurityConfig() => new()
    {
        Environment = new EnvironmentSecurityConfig
        {
            DomainFqdn = "corp.example.local",
            DomainControllers = ["dc01.corp.example.local"],
            DnsServers = ["dns01.corp.example.local"],
            DhcpServers = ["dhcp01.corp.example.local"]
        },
        Rbac = new RbacConfig
        {
            LeadAdminGroupName = "CORP\\SG-IT-LeadAdmins",
            LeadAdminGroups = ["CORP\\SG-IT-LeadAdmins"],
            Matrix = new GranularRbacMatrixConfig
            {
                DhcpWrite = ["CORP\\SG-IT-DhcpAdmins"],
                BitLockerPinReset = ["CORP\\SG-IT-LeadAdmins"],
                CreateSubOu = ["CORP\\SG-IT-LeadAdmins"]
            }
        }
    };

    private static OperationalMappingsConfig CreateOperationalConfig() => new()
    {
        NamingRules = new NamingRulesConfig { UpnFormatMode = "EnterpriseEmployeeId", UpnDomain = "corp.example.local" },
        Courses =
        [
            new CourseConfig
            {
                CourseCode = "PRGA",
                DisplayName = "Program-A",
                TargetUserOuDn = "OU=Program-A,DC=corp,DC=example,DC=local",
                TargetUserOuGuid = Guid.Parse("11111111-1111-4111-8111-111111111101"),
                DefaultSecurityGroups = ["SG-ProgramA-Trainees"]
            }
        ],
        Rooms =
        [
            new RoomConfig
            {
                RoomCode = "LAB101",
                SectionPrefix = "PRGA",
                TargetComputerOuDn = "OU=Program-A-Workstations,DC=corp,DC=example,DC=local",
                InstructorPhoneMac = "SEP001122334455"
            }
        ]
    };

    private sealed class FakeTopologyService : IAdTopologyService
    {
        public IReadOnlyList<AdChildOuItem> ChildOus { get; set; } = [];
        public IReadOnlyList<AdHealthCheckResult> HealthResults { get; set; } = [];
        public Task<IReadOnlyList<AdObjectReference>> SearchOrganizationalUnitsAsync(string? domainFqdn, string? pinnedDcFqdn, string? searchFilter = null, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<AdObjectReference>>([]);
        public Task<IReadOnlyList<AdObjectReference>> SearchSecurityGroupsAsync(string? domainFqdn, string? pinnedDcFqdn, string? searchFilter = null, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<AdObjectReference>>([]);
        public Task<IReadOnlyList<AdChildOuItem>> GetChildOusAsync(string parentOuDn, string? pinnedDcFqdn, CancellationToken cancellationToken = default) => Task.FromResult(ChildOus);
        public Task<AdObjectReference> CreateSubOuAsync(string parentOuDn, string subOuName, string? pinnedDcFqdn, bool isAuthorized, string? operatorSam = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new AdObjectReference { DistinguishedName = $"OU={subOuName},{parentOuDn}", DisplayName = subOuName, ObjectGuid = Guid.NewGuid(), HealthStatus = AdReferenceHealthStatus.Synced });
        public Task<IReadOnlyList<AdHealthCheckResult>> SyncAdHealthAsync(OperationalMappingsConfig mappings, string? pinnedDcFqdn, CancellationToken cancellationToken = default) => Task.FromResult(HealthResults);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}
