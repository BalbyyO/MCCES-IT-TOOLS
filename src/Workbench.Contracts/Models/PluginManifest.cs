namespace Workbench.Contracts.Models;

/// <summary>
/// Metadata describing a discovered PowerShell plugin module.
/// </summary>
public sealed record PluginManifest
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Version { get; init; }
    public string Description { get; init; } = string.Empty;
    public string Author { get; init; } = string.Empty;
    public string Category { get; init; } = "General";
    public required string ModulePath { get; init; }
    public string? ManifestPath { get; init; }
    public bool RequiresElevation { get; init; }
    public IReadOnlyList<string> RequiredRoles { get; init; } = [];
    public IReadOnlyList<string> SupportedActions { get; init; } = [];
    public IReadOnlyList<string> Capabilities { get; init; } = [];
}
