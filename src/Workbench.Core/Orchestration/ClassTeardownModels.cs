using Workbench.Contracts.Models;

namespace Workbench.Core.Orchestration;

public sealed record TeardownUserTarget(
    string SamAccountName,
    string UserPrincipalName,
    string? DirectoryNumber = null,
    string? CourseCode = null);

public sealed record ClassTeardownRequest(
    Guid CorrelationId,
    string OperatorSam,
    string InitiatorUpn,
    int RdpSessionId,
    string MachineName,
    string? PinnedDcFqdn,
    string? CourseCode,
    string? RoomCode,
    string? ClassId,
    IReadOnlyList<TeardownUserTarget> Users,
    bool RebuildRoomComputers = false);

public sealed record ClassTeardownPlugins(
    PluginManifest? CiscoCucmPlugin = null,
    PluginManifest? ExchangePlugin = null,
    PluginManifest? AdUsersPlugin = null,
    PluginManifest? AdComputersPlugin = null);

public sealed record ClassTeardownResult(
    Guid CorrelationId,
    bool Success,
    IReadOnlyList<string> ExecutedStages,
    IReadOnlyList<PluginStepResult> StepResults);
