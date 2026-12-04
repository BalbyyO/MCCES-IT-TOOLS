using Workbench.App.ViewModels;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Xunit;

namespace Workbench.Tests.ViewModels;

public sealed class ComputerLifecycleViewModelTests
{
    [Fact]
    public async Task QuickSerialPaste_ParsesRawSerialLinesIntoValidWorkstationNamesAndUnlocksExecuteOnDryRun()
    {
        var pluginSvc = new FakePluginExecutionService
        {
            PreFlightHandler = (_, _, items, _) =>
            {
                var list = items?.OfType<IDictionary<string, object?>>().ToList() ?? [];
                return list.Select((d, idx) => new PluginStepResult
                {
                    PluginId = "Mod.ADComputers",
                    StepName = "PreFlight",
                    Success = true,
                    Status = idx == 0 ? "ExistsWarning" : "Ready",
                    EventId = 2000,
                    Severity = idx == 0 ? AuditSeverity.Warning : AuditSeverity.Info,
                    Message = idx == 0 ? "2 BitLocker objects will be purged" : "Ready",
                    Target = d["ComputerName"]?.ToString(),
                    BeforeState = new Dictionary<string, object?>
                    {
                        ["Exists"] = idx == 0,
                        ["BitLockerChildCount"] = idx == 0 ? 2 : 0
                    }
                }).ToList();
            }
        };

        var plugin = new PluginManifest
        {
            Id = "Mod.ADComputers",
            Name = "AD Computers",
            Version = "1.0.0",
            ModulePath = "Mod.ADComputers.psm1"
        };

        var vm = CreateViewModel(pluginSvc, plugin);
        vm.InputMode = ComputerInputMode.QuickSerialPaste;
        vm.RawSerialPasteText = "PF-001928-8F9A\n5CD1234XYZ";

        Assert.Equal(2, vm.QuickSerialPreviews.Count);
        Assert.Equal("LAB101-WKS-8F9A", vm.QuickSerialPreviews[0].FormattedComputerName);
        Assert.Equal("LAB101-WKS-4XYZ", vm.QuickSerialPreviews[1].FormattedComputerName);
        Assert.False(vm.ExecuteCommand.CanExecute(null));

        await vm.RunDryRunCommand.ExecuteAsync();
        Assert.Equal(0, vm.BlockingErrorCount);
        Assert.Equal(2, vm.TotalBitLockerObjectsToPurge);
        Assert.True(vm.ExecuteCommand.CanExecute(null));
    }

    [Fact]
    public async Task QuickSerialPaste_FlagsTooShortSerialAndKeepsExecuteDisabled()
    {
        var vm = CreateViewModel(new FakePluginExecutionService());
        vm.InputMode = ComputerInputMode.QuickSerialPaste;
        vm.RawSerialPasteText = "12";

        Assert.Single(vm.QuickSerialPreviews);
        Assert.False(vm.QuickSerialPreviews[0].IsValid);

        await vm.RunDryRunCommand.ExecuteAsync();
        Assert.Equal(1, vm.BlockingErrorCount);
        Assert.False(vm.ExecuteCommand.CanExecute(null));
    }

    private static ComputerLifecycleViewModel CreateViewModel(
        FakePluginExecutionService pluginSvc,
        PluginManifest? plugin = null)
    {
        var mappings = new OperationalMappingsConfig
        {
            Rooms =
            [
                new RoomConfig
                {
                    RoomCode = "LAB101",
                    SectionPrefix = "LAB101",
                    TargetComputerOuDn = "OU=Workstations,OU=Lab101,DC=corp,DC=example,DC=mil"
                }
            ]
        };

        var security = new CoreSecurityConfig
        {
            Environment = new EnvironmentSecurityConfig
            {
                DomainControllers = ["dc01.corp.example.mil"]
            }
        };

        return new ComputerLifecycleViewModel(
            mappings,
            security,
            pluginSvc,
            new FakeFileDialogService(),
            new FakeUserSessionContext(),
            ViewModelTestData.CreateConsole(),
            plugin);
    }
}
