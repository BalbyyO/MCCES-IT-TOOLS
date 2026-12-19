using Workbench.App.ViewModels;
using Workbench.Contracts.Config;
using Workbench.Core.Config;
using Xunit;

namespace Workbench.Tests.ViewModels;

public sealed class RoomSwapAndMainViewModelTests : IDisposable
{
    private readonly string _tempDir;

    public RoomSwapAndMainViewModelTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mcces-main-vm-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public async Task RoomSwapViewModel_AutoResolvesSepMacAndRequiresDryRun()
    {
        var mappings = new OperationalMappingsConfig
        {
            Cucm = new CucmMappingsConfig
            {
                RoomSwapMode = "ExtensionMobility",
                Instructors =
                [
                    new InstructorProfileConfig
                    {
                        InstructorId = "INST-01",
                        DisplayName = "Miller SSgt Alex",
                        Extension = "4101"
                    }
                ]
            },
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
        };

        var vm = new RoomSwapViewModel(
            mappings,
            new CoreSecurityConfig(),
            new FakePluginExecutionService(),
            new FakeUserSessionContext(),
            ViewModelTestData.CreateConsole());

        Assert.Equal("ExtensionMobility", vm.ConfiguredSwapMode);
        Assert.Equal("SEP001122334455", vm.DestinationPhoneMac);
        Assert.False(vm.ExecuteCommand.CanExecute(null));

        await vm.RunDryRunCommand.ExecuteAsync();
        Assert.True(vm.HasCompletedDryRun);
        Assert.True(vm.ExecuteCommand.CanExecute(null));
        Assert.Contains("SEP001122334455", vm.PreviewSummary);
    }

    [Fact]
    public async Task MainViewModel_ShowsConfigReloadBannerWhenConfigManagerDetectsChange()
    {
        using var manager = new ConfigManager(_tempDir, enableFileWatcher: true);
        var sec = new CoreSecurityConfig
        {
            Environment = new EnvironmentSecurityConfig { DomainControllers = ["dc01.corp.example.mil"] }
        };
        var op = new OperationalMappingsConfig();

        var secDoc = await manager.SaveCoreSecurityAsync(sec, null, isLeadAdmin: true);
        var opDoc = await manager.SaveOperationalMappingsAsync(op, null);

        var clipboard = new FakeClipboardService();
        var timer = new ManualCountdownTimer();
        using var mainVm = new MainViewModel(
            manager,
            sec,
            op,
            secDoc,
            opDoc,
            [],
            new FakePluginExecutionService(),
            new FakeFileDialogService(),
            clipboard,
            timer,
            new FakeAdBrowserService(),
            new FakeUserSessionContext());

        Assert.False(mainVm.IsConfigReloadBannerVisible);

        var bannerRaised = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        mainVm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.IsConfigReloadBannerVisible) && mainVm.IsConfigReloadBannerVisible)
            {
                bannerRaised.TrySetResult(true);
            }
        };

        await Task.Delay(100);
        var updatedJson = File.ReadAllText(manager.OperationalMappingsPath).Replace("\"2.0\"", "\"2.1\"");
        File.WriteAllText(manager.OperationalMappingsPath, updatedJson);

        var completed = await Task.WhenAny(bannerRaised.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(bannerRaised.Task, completed);
        Assert.True(mainVm.IsConfigReloadBannerVisible);
        Assert.True(mainVm.IsOutOfBandWarning);

        await mainVm.ReloadConfigCommand.ExecuteAsync();
        Assert.False(mainVm.IsConfigReloadBannerVisible);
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
