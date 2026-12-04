using Workbench.App.ViewModels;
using Workbench.Contracts;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Xunit;

namespace Workbench.Tests.ViewModels;

public sealed class BulkUsersViewModelTests
{
    [Fact]
    public async Task ExecuteCommand_RemainsDisabledUntilDryRunPassesWithZeroBlockingErrors()
    {
        var pluginSvc = new FakePluginExecutionService();
        var vm = CreateViewModel(pluginSvc);

        Assert.False(vm.ExecuteCommand.CanExecute(null));

        // Paste invalid row (bad EDIPI)
        vm.PastedRosterText = "12345\tJane\tDoe\tSSgt\tActive";
        vm.ParsePastedRoster();
        Assert.False(vm.ExecuteCommand.CanExecute(null));

        await vm.RunDryRunCommand.ExecuteAsync();
        Assert.True(vm.BlockingErrorCount > 0);
        Assert.False(vm.ExecuteCommand.CanExecute(null));

        // Replace with valid Excel TSV rows
        vm.PastedRosterText = "1234567890\tJANE\tDOE\tSSgt\tActive\n0987654321\tJOHN\tSMITH\tCIV\tCivilian";
        vm.ParsePastedRoster();
        Assert.False(vm.ExecuteCommand.CanExecute(null)); // Still requires Dry-Run after edit

        await vm.RunDryRunCommand.ExecuteAsync();
        Assert.Equal(0, vm.BlockingErrorCount);
        Assert.Equal(2, vm.PreviewRows.Count);
        Assert.Equal("1234567890117274@mil", vm.PreviewRows[0].ResolvedUpn);
        Assert.Equal("0987654321117272@mil", vm.PreviewRows[1].ResolvedUpn);
        Assert.True(vm.ExecuteCommand.CanExecute(null));

        // Changing a service checkbox invalidates Dry-Run and re-locks Execute
        vm.ProvisionExchangeMailbox = false;
        Assert.False(vm.ExecuteCommand.CanExecute(null));
    }

    [Fact]
    public async Task RunDryRun_SurfacesSamCollisionFromAdUsersPlugin()
    {
        var pluginSvc = new FakePluginExecutionService
        {
            PreFlightHandler = (_, _, _, _) =>
            [
                new PluginStepResult
                {
                    PluginId = "Mod.ADUsers",
                    StepName = "PreFlight",
                    Success = true,
                    Status = "SamCollisionIncremented",
                    EventId = 2002,
                    Severity = AuditSeverity.Warning,
                    Message = "Collision incremented",
                    Target = "jane.doe1",
                    AfterState = new Dictionary<string, object?>
                    {
                        ["UserPrincipalName"] = "1234567890117274@mil",
                        ["SamAccountName"] = "jane.doe1",
                        ["DisplayName"] = "Doe SSgt Jane",
                        ["OrganizationalUnit"] = "OU=Students,DC=corp,DC=example,DC=mil",
                        ["SamCollisionIncremented"] = true
                    }
                }
            ]
        };

        var fakePlugin = new PluginManifest
        {
            Id = "Mod.ADUsers",
            Name = "AD Users",
            Version = "1.0.0",
            ModulePath = "Mod.ADUsers.psm1"
        };

        var vm = CreateViewModel(pluginSvc, fakePlugin);
        vm.PastedRosterText = "1234567890\tJane\tDoe\tSSgt\tActive";
        vm.ParsePastedRoster();

        await vm.RunDryRunCommand.ExecuteAsync();
        Assert.Equal(1, vm.CollisionCount);
        Assert.Equal(0, vm.BlockingErrorCount);
        Assert.True(vm.PreviewRows[0].HasSamCollision);
        Assert.Equal("jane.doe1", vm.PreviewRows[0].SamAccountName);
        Assert.True(vm.ExecuteCommand.CanExecute(null));
    }

    private static BulkUsersViewModel CreateViewModel(
        FakePluginExecutionService pluginSvc,
        PluginManifest? plugin = null)
    {
        var mappings = new OperationalMappingsConfig
        {
            Courses =
            [
                new CourseConfig
                {
                    CourseCode = "CRSA",
                    DisplayName = "Course A",
                    TargetUserOuDn = "OU=Students,DC=corp,DC=example,DC=mil",
                    DefaultSecurityGroups = ["SG-CourseA"]
                }
            ],
            Rooms =
            [
                new RoomConfig
                {
                    RoomCode = "LAB101",
                    SectionPrefix = "LAB101",
                    TargetComputerOuDn = "OU=Workstations,DC=corp,DC=example,DC=mil"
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

        return new BulkUsersViewModel(
            mappings,
            security,
            pluginSvc,
            new FakeFileDialogService(),
            new FakeUserSessionContext(),
            ViewModelTestData.CreateConsole(),
            plugin);
    }
}
