using Workbench.App.ViewModels;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Xunit;

namespace Workbench.Tests.ViewModels;

public sealed class RecoveryVaultViewModelTests
{
    [Fact]
    public void RevealAndCopy_StayDisabledWithoutReasonTicketAndRemainMaskedByDefault()
    {
        var clipboard = new FakeClipboardService();
        var timer = new ManualCountdownTimer();
        var vm = CreateViewModel(clipboard, timer, new FakePluginExecutionService());

        vm.SearchResults.Add(new RecoverySecretRecord(
            "LAPS",
            "LAB101-WKS-8F9A",
            "CN=LAB101-WKS-8F9A,OU=Workstations,DC=corp,DC=example,DC=mil",
            "WindowsLaps",
            "2026-12-30T00:00:00Z",
            "TopSecretLaps#99"));
        vm.SelectedRecord = vm.SearchResults[0];

        Assert.Equal(RecoveryVaultViewModel.MaskedPlaceholder, vm.DisplayedSecret);
        Assert.False(vm.RevealCommand.CanExecute(null));
        Assert.False(vm.CopySecretCommand.CanExecute(null));

        vm.ReasonTicket = "INC-2026-9901";
        Assert.True(vm.RevealCommand.CanExecute(null));
        Assert.True(vm.CopySecretCommand.CanExecute(null));

        vm.RevealCommand.Execute(null);
        Assert.Equal("TopSecretLaps#99", vm.DisplayedSecret);
    }

    [Fact]
    public void CopySecret_ExcludesClipboardHistoryAndAutoClearsAfter30Seconds()
    {
        var clipboard = new FakeClipboardService();
        var timer = new ManualCountdownTimer();
        var vm = CreateViewModel(clipboard, timer, new FakePluginExecutionService());

        vm.SearchResults.Add(new RecoverySecretRecord(
            "BitLocker",
            "LAB101-WKS-8F9A",
            "CN=LAB101-WKS-8F9A,OU=Workstations,DC=corp,DC=example,DC=mil",
            "ABCDEF12-1111-2222-3333-444444444444",
            "Newest-First",
            "111111-222222-333333-444444-555555-666666-777777-888888"));
        vm.SelectedRecord = vm.SearchResults[0];
        vm.ReasonTicket = "INC-2026-9902";

        vm.CopySecretCommand.Execute(null);

        Assert.Equal("111111-222222-333333-444444-555555-666666-777777-888888", clipboard.LastSecretText);
        Assert.True(clipboard.LastExcludedFromHistory);
        Assert.True(clipboard.HasActiveClipboardContent);
        Assert.True(timer.IsRunning);
        Assert.Equal(30, vm.ClipboardSecondsRemaining);

        timer.AdvanceSeconds(29);
        Assert.Equal(1, vm.ClipboardSecondsRemaining);
        Assert.True(clipboard.HasActiveClipboardContent);

        timer.AdvanceSeconds(1);
        Assert.Equal(0, vm.ClipboardSecondsRemaining);
        Assert.False(timer.IsRunning);
        Assert.False(clipboard.HasActiveClipboardContent);
        Assert.Equal(1, clipboard.ClearCount);
    }

    [Fact]
    public void ClearClipboardImmediately_StopsCountdownAndClearsClipboardOnWindowClose()
    {
        var clipboard = new FakeClipboardService();
        var timer = new ManualCountdownTimer();
        var vm = CreateViewModel(clipboard, timer, new FakePluginExecutionService());

        vm.SearchResults.Add(new RecoverySecretRecord("LAPS", "LAB101-WKS-8F9A", "CN=...", "WindowsLaps", "", "Sec!123"));
        vm.SelectedRecord = vm.SearchResults[0];
        vm.ReasonTicket = "INC-100";
        vm.CopySecretCommand.Execute(null);

        vm.ClearClipboardImmediately();
        Assert.False(timer.IsRunning);
        Assert.Equal(0, vm.ClipboardSecondsRemaining);
        Assert.False(clipboard.HasActiveClipboardContent);
    }

    private static RecoveryVaultViewModel CreateViewModel(
        FakeClipboardService clipboard,
        ManualCountdownTimer timer,
        FakePluginExecutionService pluginSvc)
    {
        return new RecoveryVaultViewModel(
            new OperationalMappingsConfig(),
            new CoreSecurityConfig
            {
                Environment = new EnvironmentSecurityConfig { DomainControllers = ["dc01.corp.example.mil"] }
            },
            pluginSvc,
            clipboard,
            timer,
            new FakeUserSessionContext(),
            ViewModelTestData.CreateConsole(),
            new PluginManifest
            {
                Id = "Mod.ADRecovery",
                Name = "AD Recovery",
                Version = "1.0.0",
                ModulePath = "Mod.ADRecovery.psm1"
            });
    }
}
