using Workbench.App.ViewModels;
using Workbench.Contracts.Config;
using Workbench.Core.Config;
using Xunit;

namespace Workbench.Tests.ViewModels;

public sealed class SettingsViewModelTests : IDisposable
{
    private readonly string _tempDir;

    public SettingsViewModelTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mcces-settings-vm-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public async Task CoreSecurity_IsReadOnlyUnlessUserIsInLeadAdminGroupName()
    {
        using var manager = new ConfigManager(_tempDir, enableFileWatcher: false);
        var sec = new CoreSecurityConfig
        {
            Rbac = new RbacConfig
            {
                LeadAdminGroupName = @"CORP\SG-MCCES-IT-LeadAdmins",
                LeadAdminGroups = [@"CORP\SG-MCCES-IT-LeadAdmins"]
            }
        };
        var op = new OperationalMappingsConfig();

        var secDoc = await manager.SaveCoreSecurityAsync(sec, null, isLeadAdmin: true);
        var opDoc = await manager.SaveOperationalMappingsAsync(op, null);

        var nonLeadSession = new FakeUserSessionContext();
        var vmNonLead = new SettingsViewModel(manager, nonLeadSession, new FakeAdBrowserService(), ViewModelTestData.CreateConsole());
        vmNonLead.ApplyLoadedDocuments(secDoc, opDoc);

        Assert.False(vmNonLead.IsLeadAdmin);
        Assert.True(vmNonLead.IsCoreSecurityReadOnly);
        Assert.False(vmNonLead.SaveCoreSecurityCommand.CanExecute(null));

        var leadSession = new FakeUserSessionContext();
        leadSession.Groups.Add(@"CORP\SG-MCCES-IT-LeadAdmins");
        var vmLead = new SettingsViewModel(manager, leadSession, new FakeAdBrowserService(), ViewModelTestData.CreateConsole());
        vmLead.ApplyLoadedDocuments(secDoc, opDoc);

        Assert.True(vmLead.IsLeadAdmin);
        Assert.False(vmLead.IsCoreSecurityReadOnly);
        Assert.True(vmLead.SaveCoreSecurityCommand.CanExecute(null));
    }

    [Fact]
    public async Task PreSaveValidationGate_BlocksMalformedSepMacAndOverlappingDnPools()
    {
        using var manager = new ConfigManager(_tempDir, enableFileWatcher: false);
        var secDoc = await manager.SaveCoreSecurityAsync(new CoreSecurityConfig(), null, isLeadAdmin: true);
        var opDoc = await manager.SaveOperationalMappingsAsync(new OperationalMappingsConfig(), null);

        var vm = new SettingsViewModel(manager, new FakeUserSessionContext(), new FakeAdBrowserService(), ViewModelTestData.CreateConsole());
        vm.ApplyLoadedDocuments(secDoc, opDoc);

        vm.Rooms.Add(new EditableRoomItem
        {
            RoomCode = "LAB101",
            SectionPrefix = "LAB101",
            TargetComputerOuDn = "OU=Workstations,DC=corp,DC=example,DC=mil",
            InstructorPhoneMac = "INVALID-MAC-123"
        });

        vm.DnPools.Add(new EditableDnPoolItem { PoolName = "PoolA", StartDn = 4100, EndDn = 4200, RoutePartition = "PT_INT" });
        vm.DnPools.Add(new EditableDnPoolItem { PoolName = "PoolB", StartDn = 4150, EndDn = 4250, RoutePartition = "PT_INT" });

        await vm.SaveOperationalMappingsCommand.ExecuteAsync();

        Assert.True(vm.HasValidationErrors);
        Assert.Contains(vm.ValidationErrors, e => e.Contains("SEP", StringComparison.Ordinal));
        Assert.Contains(vm.ValidationErrors, e => e.Contains("overlap", StringComparison.OrdinalIgnoreCase));
        // Hash must remain unchanged because Save was blocked
        var reloaded = await manager.LoadOperationalMappingsAsync();
        Assert.Equal(opDoc.ContentHash, reloaded.ContentHash);
    }

    [Fact]
    public async Task LiveNamingPreview_UpdatesDynamicallyWhenRulesChange()
    {
        using var manager = new ConfigManager(_tempDir, enableFileWatcher: false);
        var secDoc = await manager.SaveCoreSecurityAsync(new CoreSecurityConfig(), null, isLeadAdmin: true);
        var opDoc = await manager.SaveOperationalMappingsAsync(new OperationalMappingsConfig(), null);

        var vm = new SettingsViewModel(manager, new FakeUserSessionContext(), new FakeAdBrowserService(), ViewModelTestData.CreateConsole());
        vm.ApplyLoadedDocuments(secDoc, opDoc);

        Assert.Equal("1234567890117274@mil", vm.SampleActiveUpn);
        Assert.Equal("LAB101-WKS-8F9A", vm.SampleComputerName);

        vm.UpnDomain = "usmc.mil";
        vm.WorkstationInfix = "-PC-";

        Assert.Equal("1234567890117274@usmc.mil", vm.SampleActiveUpn);
        Assert.Equal("LAB101-PC-8F9A", vm.SampleComputerName);
    }

    [Fact]
    public async Task SaveOperationalMappings_CatchesConfigConcurrencyExceptionAndSupportsReloadAndRollback()
    {
        using var manager = new ConfigManager(_tempDir, enableFileWatcher: false);
        var secDoc = await manager.SaveCoreSecurityAsync(new CoreSecurityConfig(), null, isLeadAdmin: true);
        var opDoc1 = await manager.SaveOperationalMappingsAsync(new OperationalMappingsConfig
        {
            Rooms =
            [
                new RoomConfig
                {
                    RoomCode = "LAB101",
                    SectionPrefix = "LAB101",
                    TargetComputerOuDn = "OU=Workstations,DC=corp,DC=example,DC=mil",
                    InstructorPhoneMac = "SEP001122334455"
                }
            ]
        }, null);

        var vm = new SettingsViewModel(manager, new FakeUserSessionContext(), new FakeAdBrowserService(), ViewModelTestData.CreateConsole());
        vm.ApplyLoadedDocuments(secDoc, opDoc1);

        // Simulate concurrent save by another admin
        await manager.SaveOperationalMappingsAsync(opDoc1.Value with { SchemaVersion = "1.1" }, opDoc1.ContentHash);

        await vm.SaveOperationalMappingsCommand.ExecuteAsync();

        Assert.True(vm.HasConcurrencyConflict);
        Assert.Contains("Reload From Disk", vm.ConcurrencyConflictMessage);

        await vm.ReloadFromDiskCommand.ExecuteAsync();
        Assert.False(vm.HasConcurrencyConflict);

        vm.RefreshBackups();
        Assert.NotEmpty(vm.Backups);
        vm.SelectedBackup = vm.Backups.First(b => b.Tier == ConfigTier.OperationalMappings);
        await vm.RollbackSelectedBackupCommand.ExecuteAsync();
        Assert.Contains("Rolled back", vm.SaveStatusMessage);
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
            // Ignore cleanup errors
        }
    }
}
