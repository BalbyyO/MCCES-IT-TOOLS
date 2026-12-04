using Workbench.Contracts;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Workbench.Core.Logging;

namespace Workbench.Core.Orchestration;

/// <summary>
/// Coordinates Class Teardown in strict reverse offboarding order under a single <c>CorrelationId</c>:
/// <c>Mod.CiscoCUCM</c> -> <c>Mod.Exchange</c> -> <c>Mod.ADUsers</c> -> <c>Mod.ADComputers</c>.
/// </summary>
public sealed class ClassTeardownOrchestrator
{
    private readonly IPluginInvoker _pluginInvoker;
    private readonly IAuditLogger? _auditLogger;

    public ClassTeardownOrchestrator(IPluginInvoker pluginInvoker, IAuditLogger? auditLogger = null)
    {
        _pluginInvoker = pluginInvoker ?? throw new ArgumentNullException(nameof(pluginInvoker));
        _auditLogger = auditLogger;
    }

    public Task<ClassTeardownResult> RunDryRunAsync(
        ClassTeardownRequest request,
        CoreSecurityConfig securityConfig,
        OperationalMappingsConfig mappingsConfig,
        ClassTeardownPlugins plugins,
        CancellationToken cancellationToken = default)
        => ExecuteInternalAsync(request, securityConfig, mappingsConfig, plugins, isDryRun: true, cancellationToken);

    public Task<ClassTeardownResult> ExecuteAsync(
        ClassTeardownRequest request,
        CoreSecurityConfig securityConfig,
        OperationalMappingsConfig mappingsConfig,
        ClassTeardownPlugins plugins,
        CancellationToken cancellationToken = default)
        => ExecuteInternalAsync(request, securityConfig, mappingsConfig, plugins, isDryRun: false, cancellationToken);

    private async Task<ClassTeardownResult> ExecuteInternalAsync(
        ClassTeardownRequest request,
        CoreSecurityConfig securityConfig,
        OperationalMappingsConfig mappingsConfig,
        ClassTeardownPlugins plugins,
        bool isDryRun,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(securityConfig);
        ArgumentNullException.ThrowIfNull(mappingsConfig);
        ArgumentNullException.ThrowIfNull(plugins);

        var executedStages = new List<string>();
        var stepResults = new List<PluginStepResult>();
        var pinnedDc = !string.IsNullOrWhiteSpace(request.PinnedDcFqdn)
            ? request.PinnedDcFqdn
            : securityConfig.Environment.DomainControllers.FirstOrDefault();

        var userItems = request.Users.Select(u => (object?)new Dictionary<string, object?>
        {
            ["SamAccountName"] = u.SamAccountName,
            ["UserPrincipalName"] = u.UserPrincipalName,
            ["DirectoryNumber"] = u.DirectoryNumber,
            ["CourseCode"] = u.CourseCode ?? request.CourseCode
        }).ToList();

        // Stage 1: Mod.CiscoCUCM -> TeardownUserPhones
        if (plugins.CiscoCucmPlugin is not null && userItems.Count > 0)
        {
            executedStages.Add("Mod.CiscoCUCM");
            var ctx = BuildStageContext(request, pinnedDc, isDryRun, "TeardownUserPhones");
            var stageResults = isDryRun
                ? await _pluginInvoker.RunPreFlightAsync(plugins.CiscoCucmPlugin, ctx, userItems, BuildCombinedConfig(securityConfig, mappingsConfig), cancellationToken)
                : await _pluginInvoker.InvokeActionAsync(plugins.CiscoCucmPlugin, ctx, "TeardownUserPhones", userItems, BuildCombinedConfig(securityConfig, mappingsConfig), cancellationToken);
            stepResults.AddRange(stageResults);
        }

        // Stage 2: Mod.Exchange -> DisableMailbox
        if (plugins.ExchangePlugin is not null && userItems.Count > 0)
        {
            executedStages.Add("Mod.Exchange");
            var ctx = BuildStageContext(request, pinnedDc, isDryRun, "DisableMailbox");
            var stageResults = isDryRun
                ? await _pluginInvoker.RunPreFlightAsync(plugins.ExchangePlugin, ctx, userItems, BuildCombinedConfig(securityConfig, mappingsConfig), cancellationToken)
                : await _pluginInvoker.InvokeActionAsync(plugins.ExchangePlugin, ctx, "DisableMailbox", userItems, BuildCombinedConfig(securityConfig, mappingsConfig), cancellationToken);
            stepResults.AddRange(stageResults);
        }

        // Stage 3: Mod.ADUsers -> DisableUser
        if (plugins.AdUsersPlugin is not null && userItems.Count > 0)
        {
            executedStages.Add("Mod.ADUsers");
            var ctx = BuildStageContext(request, pinnedDc, isDryRun, "DisableUser");
            var stageResults = isDryRun
                ? await _pluginInvoker.RunPreFlightAsync(plugins.AdUsersPlugin, ctx, userItems, mappingsConfig, cancellationToken)
                : await _pluginInvoker.InvokeActionAsync(plugins.AdUsersPlugin, ctx, "DisableUser", userItems, mappingsConfig, cancellationToken);
            stepResults.AddRange(stageResults);
        }

        // Stage 4: Mod.ADComputers -> RebuildRoom (optional room computer purge/recreate)
        if (request.RebuildRoomComputers && plugins.AdComputersPlugin is not null && !string.IsNullOrWhiteSpace(request.RoomCode))
        {
            executedStages.Add("Mod.ADComputers");
            var ctx = BuildStageContext(request, pinnedDc, isDryRun, "RebuildRoom");
            var stageResults = isDryRun
                ? await _pluginInvoker.RunPreFlightAsync(plugins.AdComputersPlugin, ctx, Array.Empty<object?>(), mappingsConfig, cancellationToken)
                : await _pluginInvoker.InvokeActionAsync(plugins.AdComputersPlugin, ctx, "RebuildRoom", Array.Empty<object?>(), mappingsConfig, cancellationToken);
            stepResults.AddRange(stageResults);
        }

        var allSucceeded = stepResults.All(r => r.Success);

        _auditLogger?.Log(new AuditEvent
        {
            EventId = allSucceeded ? WorkbenchEventIds.PluginStepSucceeded : WorkbenchEventIds.HighImpactActionFailure,
            Severity = allSucceeded ? AuditSeverity.Info : AuditSeverity.Error,
            Category = "ClassTeardown",
            Message = $"Class Teardown {(isDryRun ? "Dry-Run" : "Execution")} finished across stages [{string.Join(" -> ", executedStages)}] with {stepResults.Count} step result(s).",
            OperatorSam = request.OperatorSam,
            SessionId = request.RdpSessionId,
            MachineName = request.MachineName,
            CorrelationId = request.CorrelationId,
            ActionName = isDryRun ? "ClassTeardownDryRun" : "ClassTeardownExecute",
            Target = request.ClassId ?? request.CourseCode ?? request.RoomCode,
            Outcome = allSucceeded ? "success" : "failure",
            Details = new Dictionary<string, object?>
            {
                ["stages"] = executedStages,
                ["dry_run"] = isDryRun,
                ["user_count"] = request.Users.Count,
                ["rebuild_room"] = request.RebuildRoomComputers
            }
        });

        return new ClassTeardownResult(request.CorrelationId, allSucceeded, executedStages, stepResults);
    }

    private static JobContext BuildStageContext(
        ClassTeardownRequest request,
        string? pinnedDc,
        bool isDryRun,
        string actionName)
    {
        return new JobContext
        {
            CorrelationId = request.CorrelationId,
            OperatorSam = request.OperatorSam,
            InitiatorUpn = request.InitiatorUpn,
            RdpSessionId = request.RdpSessionId,
            MachineName = request.MachineName,
            PinnedDcFqdn = pinnedDc,
            CourseCode = request.CourseCode,
            RoomCode = request.RoomCode,
            ClassId = request.ClassId,
            WhatIf = isDryRun,
            ActionName = actionName
        };
    }

    private static Dictionary<string, object?> BuildCombinedConfig(
        CoreSecurityConfig securityConfig,
        OperationalMappingsConfig mappingsConfig)
    {
        return new Dictionary<string, object?>
        {
            ["Environment"] = securityConfig.Environment,
            ["Cucm"] = mappingsConfig.Cucm,
            ["Courses"] = mappingsConfig.Courses,
            ["Rooms"] = mappingsConfig.Rooms,
            ["NamingRules"] = mappingsConfig.NamingRules
        };
    }
}
