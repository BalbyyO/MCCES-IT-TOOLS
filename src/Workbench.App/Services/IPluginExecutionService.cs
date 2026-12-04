using Workbench.Contracts.Models;
using Workbench.PluginHost;

namespace Workbench.App.Services;

/// <summary>
/// Abstraction over <see cref="PowerShellPluginRunner"/> for MVVM ViewModel consumption and unit testing.
/// </summary>
public interface IPluginExecutionService
{
    IReadOnlyList<PluginManifest> DiscoverPlugins(string pluginsRootDirectory);

    Task<IReadOnlyList<PluginStepResult>> RunPreFlightAsync(
        PluginManifest plugin,
        JobContext context,
        IReadOnlyList<object?>? items = null,
        object? config = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PluginStepResult>> InvokeActionAsync(
        PluginManifest plugin,
        JobContext context,
        string actionName,
        IReadOnlyList<object?>? items = null,
        object? config = null,
        CancellationToken cancellationToken = default);
}

public sealed class PluginExecutionService : IPluginExecutionService
{
    private readonly PowerShellPluginRunner _runner;

    public PluginExecutionService(PowerShellPluginRunner runner)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
    }

    public IReadOnlyList<PluginManifest> DiscoverPlugins(string pluginsRootDirectory)
        => _runner.DiscoverPlugins(pluginsRootDirectory);

    public Task<IReadOnlyList<PluginStepResult>> RunPreFlightAsync(
        PluginManifest plugin,
        JobContext context,
        IReadOnlyList<object?>? items = null,
        object? config = null,
        CancellationToken cancellationToken = default)
        => _runner.RunPreFlightAsync(plugin, context, items, config, cancellationToken);

    public Task<IReadOnlyList<PluginStepResult>> InvokeActionAsync(
        PluginManifest plugin,
        JobContext context,
        string actionName,
        IReadOnlyList<object?>? items = null,
        object? config = null,
        CancellationToken cancellationToken = default)
        => _runner.InvokeActionAsync(plugin, context, actionName, items, config, cancellationToken);
}
