using Workbench.Contracts;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Workbench.Core.Config;
using Workbench.Core.Logging;
using Xunit;

namespace Workbench.Tests;

public sealed class ConfigManagerTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _configDir;
    private readonly string _logDir;

    public ConfigManagerTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mcces-cfg-tests-{Guid.NewGuid():N}");
        _configDir = Path.Combine(_tempRoot, "Config");
        _logDir = Path.Combine(_tempRoot, "Logs");
        Directory.CreateDirectory(_configDir);
        Directory.CreateDirectory(_logDir);
    }

    [Fact]
    public async Task SaveAndLoad_AtomicWriteCreatesSidecarAndEnforcesLeadAdminRole()
    {
        var logger = CreateAuditLogger();
        using var manager = new ConfigManager(_configDir, logger, enableFileWatcher: false);

        var security = new CoreSecurityConfig
        {
            Environment = new EnvironmentSecurityConfig
            {
                DomainFqdn = "corp.example.mil",
                AllowedCodeSigningThumbprints = ["AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"]
            }
        };

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            manager.SaveCoreSecurityAsync(security, expectedHash: null, isLeadAdmin: false));

        var saved = await manager.SaveCoreSecurityAsync(security, expectedHash: null, isLeadAdmin: true, operatorSam: "lead.admin");
        Assert.True(File.Exists(manager.CoreSecurityPath));
        Assert.True(File.Exists(ConfigManager.GetSidecarHashPath(manager.CoreSecurityPath)));
        Assert.Empty(Directory.GetFiles(_configDir, "*.tmp"));

        var loaded = await manager.LoadCoreSecurityAsync();
        Assert.Equal(saved.ContentHash, loaded.ContentHash);
        Assert.False(loaded.OutOfBandEditDetected);
        Assert.Equal("corp.example.mil", loaded.Value.Environment.DomainFqdn);
    }

    [Fact]
    public async Task Save_ThrowsConfigConcurrencyExceptionOnStaleHash()
    {
        using var manager = new ConfigManager(_configDir, CreateAuditLogger(), enableFileWatcher: false);
        var doc1 = await manager.SaveOperationalMappingsAsync(
            new OperationalMappingsConfig { SchemaVersion = "1.0" },
            expectedHash: null);

        await manager.SaveOperationalMappingsAsync(
            new OperationalMappingsConfig
            {
                Courses = [new CourseConfig { CourseCode = "C1", TargetUserOuDn = "OU=C1,DC=example,DC=mil" }]
            },
            expectedHash: doc1.ContentHash);

        var ex = await Assert.ThrowsAsync<ConfigConcurrencyException>(() =>
            manager.SaveOperationalMappingsAsync(
                new OperationalMappingsConfig { SchemaVersion = "2.0" },
                expectedHash: doc1.ContentHash));

        Assert.Equal(doc1.ContentHash, ex.ExpectedHash);
        Assert.NotEqual(doc1.ContentHash, ex.ActualHash);
    }

    [Fact]
    public async Task Save_RotatesBackupsToMax30AndRollbackRestoresPreviousAndLogs2055()
    {
        var recordingLogger = new RecordingAuditLogger();
        using var manager = new ConfigManager(_configDir, recordingLogger, maxBackupRevisions: 30, enableFileWatcher: false);

        var current = await manager.SaveOperationalMappingsAsync(
            new OperationalMappingsConfig { SchemaVersion = "1.0" },
            expectedHash: null);

        for (var i = 1; i <= 35; i++)
        {
            current = await manager.SaveOperationalMappingsAsync(
                new OperationalMappingsConfig
                {
                    SchemaVersion = $"1.{i}",
                    Courses = [new CourseConfig { CourseCode = $"CRS{i:D2}", TargetUserOuDn = $"OU=CRS{i:D2},DC=example,DC=mil" }]
                },
                expectedHash: current.ContentHash);
        }

        var backups = manager.ListBackups(ConfigTier.OperationalMappings);
        Assert.Equal(30, backups.Count);
        Assert.Equal("1.35", current.Value.SchemaVersion);

        var oldestRetained = backups.Last();
        var rolledBack = await manager.RollbackAsync<OperationalMappingsConfig>(
            ConfigTier.OperationalMappings,
            oldestRetained.FilePath,
            current.ContentHash);

        Assert.NotEqual("1.35", rolledBack.Value.SchemaVersion);
        Assert.Contains(recordingLogger.Events, e => e.EventId == WorkbenchEventIds.ConfigRollbackExecuted);
    }

    [Fact]
    public async Task Load_DetectsOutOfBandEditAndEmitsEvent1036()
    {
        var recordingLogger = new RecordingAuditLogger();
        using var manager = new ConfigManager(_configDir, recordingLogger, enableFileWatcher: false);

        await manager.SaveCoreSecurityAsync(
            new CoreSecurityConfig { Environment = new EnvironmentSecurityConfig { SiteCode = "INITIAL" } },
            expectedHash: null,
            isLeadAdmin: true);

        // Tamper directly on disk without updating .sha256 sidecar
        var tamperedJson = File.ReadAllText(manager.CoreSecurityPath).Replace("INITIAL", "TAMPERED");
        File.WriteAllText(manager.CoreSecurityPath, tamperedJson);

        var loaded = await manager.LoadCoreSecurityAsync();
        Assert.True(loaded.OutOfBandEditDetected);
        Assert.Equal("TAMPERED", loaded.Value.Environment.SiteCode);
        Assert.Contains(recordingLogger.Events, e => e.EventId == WorkbenchEventIds.ConfigOutOfBandEditDetected);
    }

    [Fact]
    public async Task FileSystemWatcher_RaisesConfigChangedAndEvent1036OnExternalEdit()
    {
        var recordingLogger = new RecordingAuditLogger();
        using var manager = new ConfigManager(_configDir, recordingLogger, enableFileWatcher: true);

        await manager.SaveOperationalMappingsAsync(
            new OperationalMappingsConfig { SchemaVersion = "1.0" },
            expectedHash: null);

        var tcs = new TaskCompletionSource<ConfigChangedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.ConfigChanged += (_, args) =>
        {
            if (args.Tier == ConfigTier.OperationalMappings && args.OutOfBandEditDetected)
            {
                tcs.TrySetResult(args);
            }
        };

        // Brief pause so FileSystemWatcher is actively listening before external write
        await Task.Delay(100);
        var updated = File.ReadAllText(manager.OperationalMappingsPath).Replace("\"1.0\"", "\"9.9\"");
        File.WriteAllText(manager.OperationalMappingsPath, updated);

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(tcs.Task, completed);
        var eventArgs = await tcs.Task;
        Assert.True(eventArgs.OutOfBandEditDetected);
        Assert.Contains(recordingLogger.Events, e => e.EventId == WorkbenchEventIds.ConfigOutOfBandEditDetected);
    }

    private AuditLogger CreateAuditLogger()
    {
        return new AuditLogger(
            new AuditLoggingConfig { LogDirectory = _logDir },
            "admin.test",
            sessionId: 1);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }

    private sealed class RecordingAuditLogger : IAuditLogger
    {
        public string CurrentLogFilePath => string.Empty;
        public List<AuditEvent> Events { get; } = [];

        public void Log(AuditEvent auditEvent)
        {
            lock (Events)
            {
                Events.Add(auditEvent);
            }
        }

        public void LogPluginResult(JobContext context, PluginStepResult result) { }
    }
}
