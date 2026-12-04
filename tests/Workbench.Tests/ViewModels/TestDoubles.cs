using Workbench.App.Services;
using Workbench.App.ViewModels;
using Workbench.Contracts.Models;

namespace Workbench.Tests.ViewModels;

internal sealed class FakeClipboardService : IClipboardService
{
    public string? LastSecretText { get; private set; }
    public bool LastExcludedFromHistory { get; private set; }
    public string? LastPlainText { get; private set; }
    public int ClearCount { get; private set; }
    public bool HasActiveClipboardContent { get; private set; }

    public void SetSecretText(string secretText, bool excludeFromHistory = true)
    {
        LastSecretText = secretText;
        LastExcludedFromHistory = excludeFromHistory;
        HasActiveClipboardContent = true;
    }

    public void SetPlainText(string text)
    {
        LastPlainText = text;
        HasActiveClipboardContent = true;
    }

    public void Clear()
    {
        ClearCount++;
        HasActiveClipboardContent = false;
    }
}

internal sealed class ManualCountdownTimer : ICountdownTimer
{
    public bool IsRunning { get; private set; }
    public TimeSpan LastInterval { get; private set; }
    public event EventHandler? Tick;

    public void Start(TimeSpan interval)
    {
        LastInterval = interval;
        IsRunning = true;
    }

    public void Stop() => IsRunning = false;

    public void AdvanceSeconds(int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            if (!IsRunning)
            {
                break;
            }

            Tick?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose() => Stop();
}

internal sealed class FakeFileDialogService(string? nextPath = null) : IFileDialogService
{
    public string? OpenRosterFile() => nextPath;
}

internal sealed class FakeUserSessionContext : IUserSessionContext
{
    public string OperatorUpn { get; init; } = "it.admin@mil";
    public string OperatorSam { get; init; } = @"CORP\it.admin";
    public int RdpSessionId { get; init; } = 12;
    public string MachineName { get; init; } = "JUMPBOX-01";
    public HashSet<string> Groups { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsMemberOfAnyGroup(IEnumerable<string> groupNames)
        => groupNames.Any(g => Groups.Contains(g.Trim()));
}

internal sealed class FakeAdBrowserService : IAdBrowserService
{
    public string? NextBrowseResult { get; set; }
    public ConnectionTestResult NextDcResult { get; set; } = new(true, "DC OK");
    public ConnectionTestResult NextCucmResult { get; set; } = new(true, "CUCM OK");

    public Task<string?> BrowseDistinguishedNameAsync(AdObjectBrowseKind kind, string? domainFqdn, string? pinnedDcFqdn)
        => Task.FromResult(NextBrowseResult);

    public Task<ConnectionTestResult> TestDomainControllerConnectionAsync(string? dcFqdn, CancellationToken cancellationToken = default)
        => Task.FromResult(NextDcResult);

    public Task<ConnectionTestResult> TestCucmConnectionAsync(string? cucmEndpointFqdn, string? secretFilePath, CancellationToken cancellationToken = default)
        => Task.FromResult(NextCucmResult);
}

internal sealed class FakePluginExecutionService : IPluginExecutionService
{
    public Func<PluginManifest, JobContext, IReadOnlyList<object?>?, object?, IReadOnlyList<PluginStepResult>>? PreFlightHandler { get; set; }
    public Func<PluginManifest, JobContext, string, IReadOnlyList<object?>?, object?, IReadOnlyList<PluginStepResult>>? InvokeHandler { get; set; }

    public int PreFlightCallCount { get; private set; }
    public int InvokeCallCount { get; private set; }

    public IReadOnlyList<PluginManifest> DiscoverPlugins(string pluginsRootDirectory) => [];

    public Task<IReadOnlyList<PluginStepResult>> RunPreFlightAsync(
        PluginManifest plugin,
        JobContext context,
        IReadOnlyList<object?>? items = null,
        object? config = null,
        CancellationToken cancellationToken = default)
    {
        PreFlightCallCount++;
        var res = PreFlightHandler?.Invoke(plugin, context, items, config) ?? [];
        return Task.FromResult(res);
    }

    public Task<IReadOnlyList<PluginStepResult>> InvokeActionAsync(
        PluginManifest plugin,
        JobContext context,
        string actionName,
        IReadOnlyList<object?>? items = null,
        object? config = null,
        CancellationToken cancellationToken = default)
    {
        InvokeCallCount++;
        var res = InvokeHandler?.Invoke(plugin, context, actionName, items, config) ?? [];
        return Task.FromResult(res);
    }
}

internal static class ViewModelTestData
{
    public static ActionConsoleViewModel CreateConsole() => new(new FakeClipboardService());
}
