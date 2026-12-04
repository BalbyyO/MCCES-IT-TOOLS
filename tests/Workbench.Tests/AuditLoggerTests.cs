using System.Text;
using System.Text.Json;
using Workbench.Contracts;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Workbench.Contracts.Serialization;
using Workbench.Core.Logging;
using Xunit;

namespace Workbench.Tests;

public sealed class AuditLoggerTests : IDisposable
{
    private readonly string _tempDir;

    public AuditLoggerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mcces-audit-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void Log_WritesSingleLineUtf8JsonlWithSessionFilenameAndFileShareRead()
    {
        var fakeTime = new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 17, 30, 0, TimeSpan.Zero)); // 10:30 PDT (UTC-7)
        var config = CreateTestAuditConfig();
        var mirror = new RecordingEventLogWriter();
        var logger = new AuditLogger(config, @"CORP\j.smith", sessionId: 42, mirror, fakeTime, "JUMPBOX-01");

        logger.Log(new AuditEvent
        {
            TimestampUtc = fakeTime.GetUtcNow(),
            EventId = WorkbenchEventIds.SessionSecurityStart,
            Severity = AuditSeverity.Security,
            Category = "Session",
            Message = "Admin session initialized",
            Outcome = "success"
        });

        var expectedFile = Path.Combine(_tempDir, "audit-2026-06-15-S42-CORP_j.smith.jsonl");
        Assert.Equal(expectedFile, logger.CurrentLogFilePath);
        Assert.True(File.Exists(expectedFile));

        // Verify FileShare.Read allows concurrent read while logger is active
        using var readStream = new FileStream(expectedFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(readStream, Encoding.UTF8);
        var content = reader.ReadToEnd();
        var lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Single(lines);
        using var doc = JsonDocument.Parse(lines[0]);
        var root = doc.RootElement;
        Assert.Equal(1001, root.GetProperty("event_id").GetInt32());
        Assert.Equal("security", root.GetProperty("severity").GetString());
        Assert.Equal(@"CORP\j.smith", root.GetProperty("operator_sam").GetString());
        Assert.Equal(42, root.GetProperty("session_id").GetInt32());
        Assert.False(root.GetProperty("is_after_hours").GetBoolean());
    }

    [Fact]
    public void Log_RedactsConfiguredSecretKeysRecursivelyAnd48DigitBitLockerKey()
    {
        var config = CreateTestAuditConfig();
        var logger = new AuditLogger(config, "admin.test", sessionId: 7, new RecordingEventLogWriter());

        var bitLockerKey = "123456-654321-111111-222222-333333-444444-555555-666666";
        logger.Log(new AuditEvent
        {
            EventId = WorkbenchEventIds.SecretAccess,
            Severity = AuditSeverity.Security,
            Category = "Security",
            Message = $"Retrieved key {bitLockerKey} for workstation",
            Target = $"Key={bitLockerKey}",
            Outcome = "success",
            Details = new Dictionary<string, object?>
            {
                ["password"] = "P@ss1",
                ["authorization"] = "Bearer abc.def",
                ["recoveryPassword"] = "RecPass!",
                ["msFVE-RecoveryPassword"] = bitLockerKey,
                ["msLAPS-Password"] = "Laps123!",
                ["ms-Mcs-AdmPwd"] = "LegacyLaps!",
                ["secret"] = "ClientSecret",
                ["token"] = "RefreshTok",
                ["nested"] = new Dictionary<string, object?>
                {
                    ["api_token"] = "NestedToken",
                    ["notes"] = $"Embedded {bitLockerKey} inside nested notes",
                    ["safe_field"] = "AllowedValue"
                }
            }
        });

        var line = File.ReadAllLines(logger.CurrentLogFilePath).Single();
        Assert.DoesNotContain("P@ss1", line);
        Assert.DoesNotContain("Bearer abc.def", line);
        Assert.DoesNotContain("RecPass!", line);
        Assert.DoesNotContain(bitLockerKey, line);
        Assert.DoesNotContain("Laps123!", line);
        Assert.DoesNotContain("LegacyLaps!", line);
        Assert.DoesNotContain("ClientSecret", line);
        Assert.DoesNotContain("RefreshTok", line);
        Assert.DoesNotContain("NestedToken", line);
        Assert.Contains("AllowedValue", line);
        Assert.Contains(SecretRedactor.RedactedValue, line);
        Assert.Contains(SecretRedactor.RedactedBitLockerValue, line);
    }

    [Fact]
    public void LogPluginResult_NeverSerializesTransientSecrets()
    {
        var config = CreateTestAuditConfig();
        var logger = new AuditLogger(config, "admin.test", sessionId: 9, new RecordingEventLogWriter());

        var stepResult = new PluginStepResult
        {
            PluginId = "cucm-sync",
            StepName = "ProvisionPhone",
            Success = true,
            Status = "Completed",
            EventId = WorkbenchEventIds.PluginStepSucceeded,
            Severity = AuditSeverity.Info,
            Message = "Phone provisioned",
            Target = "SEP001122334455",
            Duration = TimeSpan.FromMilliseconds(250),
            Details = new Dictionary<string, object?> { ["extension"] = "4001" },
            TransientSecrets = new Dictionary<string, string>
            {
                ["pin"] = "ULTRA-SECRET-PIN-9988"
            }
        };

        var directJson = JsonSerializer.Serialize(stepResult, WorkbenchJsonOptions.AuditJsonOptions);
        Assert.DoesNotContain("ULTRA-SECRET-PIN-9988", directJson);
        Assert.DoesNotContain("transient_secrets", directJson);

        var context = new JobContext
        {
            CorrelationId = Guid.NewGuid(),
            OperatorSam = "admin.test",
            RdpSessionId = 9,
            MachineName = "JUMPBOX-01"
        };

        logger.LogPluginResult(context, stepResult);
        var line = File.ReadAllLines(logger.CurrentLogFilePath).Single();
        Assert.DoesNotContain("ULTRA-SECRET-PIN-9988", line);
        Assert.DoesNotContain("transient_secrets", line);
        Assert.Contains("4001", line);
    }

    [Theory]
    [InlineData(2026, 6, 15, 16, 0, false)]  // Mon 09:00 PDT -> in hours
    [InlineData(2026, 6, 15, 12, 59, true)]  // Mon 05:59 PDT -> before hours
    [InlineData(2026, 6, 16, 1, 0, true)]    // Mon 18:00 PDT -> end boundary (after hours)
    [InlineData(2026, 6, 13, 18, 0, true)]   // Sat 11:00 PDT -> weekend
    public void ComputeIsAfterHours_RespectsWorkHoursAndWorkDays(
        int year, int month, int day, int utcHour, int utcMinute, bool expectedAfterHours)
    {
        var config = CreateTestAuditConfig();
        var logger = new AuditLogger(config, "admin.test", sessionId: 1, new RecordingEventLogWriter());
        var timestamp = new DateTimeOffset(year, month, day, utcHour, utcMinute, 0, TimeSpan.Zero);

        Assert.Equal(expectedAfterHours, logger.ComputeIsAfterHours(timestamp));
    }

    [Fact]
    public void Log_MirrorsConfiguredCriticalSecurityEventIdsAndSkipsInfoEvents()
    {
        var config = CreateTestAuditConfig();
        var mirror = new RecordingEventLogWriter();
        var logger = new AuditLogger(config, "admin.test", sessionId: 3, mirror);

        int[] mirroredIds = [1001, 1010, 1035, 1036, 2015, 2050, 2055];
        foreach (var id in mirroredIds)
        {
            logger.Log(new AuditEvent
            {
                EventId = id,
                Severity = AuditSeverity.Security,
                Category = "Test",
                Message = $"Mirrored event {id}",
                Outcome = "success"
            });
        }

        logger.Log(new AuditEvent
        {
            EventId = WorkbenchEventIds.PluginStepSucceeded,
            Severity = AuditSeverity.Info,
            Category = "Test",
            Message = "Non-mirrored info event",
            Outcome = "success"
        });

        Assert.Equal(mirroredIds, mirror.Entries.Select(e => e.EventId).ToArray());
    }

    private AuditLoggingConfig CreateTestAuditConfig() => new()
    {
        LogDirectory = _tempDir,
        EventLogSource = "MCCES-IT-TOOLS-Test",
        EventLogName = "Application",
        LocalTimeZoneId = "Pacific Standard Time",
        WorkHoursStart = new TimeOnly(6, 0, 0),
        WorkHoursEnd = new TimeOnly(18, 0, 0),
        WorkDays =
        [
            DayOfWeek.Monday,
            DayOfWeek.Tuesday,
            DayOfWeek.Wednesday,
            DayOfWeek.Thursday,
            DayOfWeek.Friday
        ]
    };

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }

    private sealed class RecordingEventLogWriter : IWindowsEventLogWriter
    {
        public List<(string Source, string LogName, int EventId, AuditSeverity Severity, string Message)> Entries { get; } = [];

        public void TryWriteEntry(string source, string logName, int eventId, AuditSeverity severity, string message)
        {
            Entries.Add((source, logName, eventId, severity, message));
        }
    }

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
