using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Workbench.Core.Logging;
using Workbench.Core.Orchestration;
using Xunit;

namespace Workbench.Tests;

public sealed class ClassTeardownOrchestratorTests
{
    [Fact]
    public async Task ExecuteAsync_RunsReverseOffboardingOrderUnderSingleCorrelationId()
    {
        var invoker = new RecordingPluginInvoker();
        var auditLogger = new RecordingAuditLogger();
        var orchestrator = new ClassTeardownOrchestrator(invoker, auditLogger);

        var correlationId = Guid.NewGuid();
        var request = new ClassTeardownRequest(
            CorrelationId: correlationId,
            OperatorSam: @"CORP\lead.admin",
            InitiatorUpn: "lead.admin@mil",
            RdpSessionId: 42,
            MachineName: "JUMPBOX-01",
            PinnedDcFqdn: "dc01.corp.example.mil",
            CourseCode: "CRSA",
            RoomCode: "LAB101",
            ClassId: "2026-04",
            Users: [new TeardownUserTarget("jane.doe", "1234567890117274@mil", "5001", "CRSA")],
            RebuildRoomComputers: true);

        var plugins = new ClassTeardownPlugins(
            CiscoCucmPlugin: CreateManifest("Mod.CiscoCUCM"),
            ExchangePlugin: CreateManifest("Mod.Exchange"),
            AdUsersPlugin: CreateManifest("Mod.ADUsers"),
            AdComputersPlugin: CreateManifest("Mod.ADComputers"));

        var security = new CoreSecurityConfig
        {
            Environment = new EnvironmentSecurityConfig { DomainControllers = ["dc01.corp.example.mil"] }
        };
        var mappings = new OperationalMappingsConfig();

        var dryRun = await orchestrator.RunDryRunAsync(request, security, mappings, plugins);
        Assert.True(dryRun.Success);
        Assert.Equal(correlationId, dryRun.CorrelationId);
        Assert.Equal(["Mod.CiscoCUCM", "Mod.Exchange", "Mod.ADUsers", "Mod.ADComputers"], dryRun.ExecutedStages);
        Assert.All(invoker.Calls, c => Assert.True(c.Context.WhatIf));

        invoker.Calls.Clear();
        var exec = await orchestrator.ExecuteAsync(request, security, mappings, plugins);
        Assert.True(exec.Success);
        Assert.Equal(correlationId, exec.CorrelationId);
        Assert.Equal(
            [
                ("Mod.CiscoCUCM", "TeardownUserPhones"),
                ("Mod.Exchange", "DisableMailbox"),
                ("Mod.ADUsers", "DisableUser"),
                ("Mod.ADComputers", "RebuildRoom")
            ],
            invoker.Calls.Select(c => (c.PluginId, c.ActionName)).ToArray());

        Assert.All(invoker.Calls, c =>
        {
            Assert.Equal(correlationId, c.Context.CorrelationId);
            Assert.False(c.Context.WhatIf);
        });

        Assert.Contains(auditLogger.Events, e =>
            e.Category == "ClassTeardown" &&
            e.CorrelationId == correlationId &&
            e.ActionName == "ClassTeardownExecute");
    }

    private static PluginManifest CreateManifest(string id) => new()
    {
        Id = id,
        Name = id,
        Version = "1.0.0",
        ModulePath = $"{id}.psm1"
    };

    private sealed class RecordingPluginInvoker : IPluginInvoker
    {
        public List<(string PluginId, string ActionName, JobContext Context)> Calls { get; } = [];

        public Task<IReadOnlyList<PluginStepResult>> RunPreFlightAsync(
            PluginManifest plugin,
            JobContext context,
            IReadOnlyList<object?>? items = null,
            object? config = null,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((plugin.Id, context.ActionName ?? "PreFlight", context));
            return Task.FromResult<IReadOnlyList<PluginStepResult>>([
                new PluginStepResult
                {
                    PluginId = plugin.Id,
                    StepName = "PreFlight",
                    Success = true,
                    Status = "Ready",
                    Message = $"PreFlight OK for {plugin.Id}"
                }
            ]);
        }

        public Task<IReadOnlyList<PluginStepResult>> InvokeActionAsync(
            PluginManifest plugin,
            JobContext context,
            string actionName,
            IReadOnlyList<object?>? items = null,
            object? config = null,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((plugin.Id, actionName, context));
            return Task.FromResult<IReadOnlyList<PluginStepResult>>([
                new PluginStepResult
                {
                    PluginId = plugin.Id,
                    StepName = actionName,
                    Success = true,
                    Status = "Completed",
                    Message = $"Executed {actionName}"
                }
            ]);
        }
    }

    private sealed class RecordingAuditLogger : IAuditLogger
    {
        public string CurrentLogFilePath => string.Empty;
        public List<AuditEvent> Events { get; } = [];

        public void Log(AuditEvent auditEvent) => Events.Add(auditEvent);
        public void LogPluginResult(JobContext context, PluginStepResult result) { }
    }
}
