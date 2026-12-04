using Workbench.Contracts.Models;

namespace Workbench.Core.Orchestration;

/// <summary>
/// Abstraction allowing core orchestrators to invoke discovered PowerShell plugins without coupling to <c>Workbench.PluginHost</c>.
/// </summary>
public interface IPluginInvoker
{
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
