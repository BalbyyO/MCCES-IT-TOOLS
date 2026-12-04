using Workbench.Contracts.Models;
using Workbench.Core.Orchestration;

namespace Workbench.App.Services;

/// <summary>
/// Adapts <see cref="IPluginExecutionService"/> to <see cref="IPluginInvoker"/> for <see cref="ClassTeardownOrchestrator"/>.
/// </summary>
public sealed class PluginInvokerAdapter : IPluginInvoker
{
    private readonly IPluginExecutionService _pluginService;

    public PluginInvokerAdapter(IPluginExecutionService pluginService)
    {
        _pluginService = pluginService ?? throw new ArgumentNullException(nameof(pluginService));
    }

    public Task<IReadOnlyList<PluginStepResult>> RunPreFlightAsync(
        PluginManifest plugin,
        JobContext context,
        IReadOnlyList<object?>? items = null,
        object? config = null,
        CancellationToken cancellationToken = default)
        => _pluginService.RunPreFlightAsync(plugin, context, items, config, cancellationToken);

    public Task<IReadOnlyList<PluginStepResult>> InvokeActionAsync(
        PluginManifest plugin,
        JobContext context,
        string actionName,
        IReadOnlyList<object?>? items = null,
        object? config = null,
        CancellationToken cancellationToken = default)
        => _pluginService.InvokeActionAsync(plugin, context, actionName, items, config, cancellationToken);
}
