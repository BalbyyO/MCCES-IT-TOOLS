using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Workbench.Contracts;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Workbench.Contracts.Serialization;
using Workbench.Core.Security;

namespace Workbench.Core.Logging;

/// <summary>
/// Appends strict single-line UTF-8 JSONL audit events per RDP session for VMware Aria Operations for Logs,
/// computes after-hours status, redacts secrets, and safely mirrors high-severity Event IDs to Windows Event Log.
/// </summary>
public sealed class AuditLogger : IAuditLogger
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly AuditLoggingConfig _config;
    private readonly string _operatorSam;
    private readonly int _sessionId;
    private readonly string _machineName;
    private readonly IWindowsEventLogWriter _eventLogWriter;
    private readonly TimeProvider _timeProvider;
    private readonly SecretRedactor _redactor;
    private readonly HashSet<int> _mirroredEventIds;
    private readonly TimeZoneInfo _localTimeZone;
    private readonly Lock _writeLock = new();

    public AuditLogger(
        AuditLoggingConfig config,
        string operatorSam,
        int? sessionId = null,
        IWindowsEventLogWriter? eventLogWriter = null,
        TimeProvider? timeProvider = null,
        string? machineName = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        if (string.IsNullOrWhiteSpace(_config.LogDirectory))
        {
            throw new ArgumentException("LogDirectory must be configured.", nameof(config));
        }

        _operatorSam = string.IsNullOrWhiteSpace(operatorSam) ? Environment.UserName : operatorSam.Trim();
        _sessionId = sessionId ?? Process.GetCurrentProcess().SessionId;
        _machineName = string.IsNullOrWhiteSpace(machineName) ? Environment.MachineName : machineName.Trim();
        _eventLogWriter = eventLogWriter ?? new WindowsEventLogWriter();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _redactor = new SecretRedactor(_config.RedactedKeys);
        _mirroredEventIds = new HashSet<int>(
            _config.WindowsEventLogMirrorEventIds is { Count: > 0 }
                ? _config.WindowsEventLogMirrorEventIds
                : WorkbenchEventIds.DefaultMirroredEventIds);
        _localTimeZone = ResolveTimeZone(_config.LocalTimeZoneId);

        Directory.CreateDirectory(_config.LogDirectory);
    }

    public string CurrentLogFilePath => BuildLogFilePath(_timeProvider.GetUtcNow());

    public void Log(AuditEvent auditEvent)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);

        var timestamp = auditEvent.TimestampUtc == default ? _timeProvider.GetUtcNow() : auditEvent.TimestampUtc;
        var sanitizedEvent = auditEvent with
        {
            TimestampUtc = timestamp,
            OperatorSam = string.IsNullOrWhiteSpace(auditEvent.OperatorSam) ? _operatorSam : auditEvent.OperatorSam,
            SessionId = auditEvent.SessionId != 0 ? auditEvent.SessionId : _sessionId,
            MachineName = string.IsNullOrWhiteSpace(auditEvent.MachineName) ? _machineName : auditEvent.MachineName,
            Message = _redactor.RedactString(auditEvent.Message),
            Target = auditEvent.Target is null ? null : _redactor.RedactString(auditEvent.Target),
            IsAfterHours = ComputeIsAfterHours(timestamp),
            Details = _redactor.RedactDictionary(auditEvent.Details)
        };

        var jsonLine = JsonSerializer.Serialize(sanitizedEvent, WorkbenchJsonOptions.AuditJsonOptions);
        var logFilePath = PathSafetyValidator.EnsureSafeLocalPath(BuildLogFilePath(timestamp), _config.LogDirectory);

        lock (_writeLock)
        {
            Directory.CreateDirectory(_config.LogDirectory);
            using var stream = new FileStream(
                logFilePath,
                FileMode.Append,
                FileAccess.Write,
                FileShare.Read);
            using var writer = new StreamWriter(stream, Utf8NoBom);
            writer.Write(jsonLine);
            writer.Write('\n');
            writer.Flush();
        }

        if (ShouldMirrorToEventLog(sanitizedEvent))
        {
            _eventLogWriter.TryWriteEntry(
                _config.EventLogSource,
                _config.EventLogName,
                sanitizedEvent.EventId,
                sanitizedEvent.Severity,
                jsonLine);
        }
    }

    public void LogPluginResult(JobContext context, PluginStepResult result)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(result);

        var details = new Dictionary<string, object?>(result.Details, StringComparer.OrdinalIgnoreCase)
        {
            ["duration_ms"] = Math.Round(result.Duration.TotalMilliseconds, 2),
            ["status"] = result.Status,
            ["what_if"] = context.WhatIf
        };

        if (!string.IsNullOrWhiteSpace(context.TicketReference))
        {
            details["ticket_reference"] = context.TicketReference;
        }

        if (!string.IsNullOrWhiteSpace(context.CourseCode))
        {
            details["course_code"] = context.CourseCode;
        }

        if (!string.IsNullOrWhiteSpace(context.RoomCode))
        {
            details["room_code"] = context.RoomCode;
        }

        if (result.BeforeState is not null)
        {
            details["before_state"] = result.BeforeState;
        }

        if (result.AfterState is not null)
        {
            details["after_state"] = result.AfterState;
        }

        if (!string.IsNullOrWhiteSpace(result.TechnicalError))
        {
            details["technical_error"] = result.TechnicalError;
        }

        // Explicitly never read or forward result.TransientSecrets
        var auditEvent = new AuditEvent
        {
            TimestampUtc = _timeProvider.GetUtcNow(),
            EventId = result.EventId,
            Severity = result.Severity,
            Category = "PluginExecution",
            Message = result.Message,
            OperatorSam = context.OperatorSam,
            SessionId = context.RdpSessionId,
            MachineName = context.MachineName,
            CorrelationId = context.CorrelationId,
            PluginId = result.PluginId,
            ActionName = result.StepName,
            Target = result.Target,
            Outcome = result.Success ? "success" : "failure",
            Details = details
        };

        Log(auditEvent);
    }

    public bool ComputeIsAfterHours(DateTimeOffset timestampUtc)
    {
        var localTime = TimeZoneInfo.ConvertTime(timestampUtc, _localTimeZone);
        if (_config.WorkDays.Count > 0 && !_config.WorkDays.Contains(localTime.DayOfWeek))
        {
            return true;
        }

        var timeOfDay = TimeOnly.FromDateTime(localTime.DateTime);
        var start = _config.WorkHoursStart;
        var end = _config.WorkHoursEnd;

        var withinWorkHours = start <= end
            ? timeOfDay >= start && timeOfDay < end
            : timeOfDay >= start || timeOfDay < end;

        return !withinWorkHours;
    }

    public string BuildLogFilePath(DateTimeOffset timestampUtc)
    {
        var localTime = TimeZoneInfo.ConvertTime(timestampUtc, _localTimeZone);
        var safeSam = SanitizeSamForFileName(_operatorSam);
        var fileName = $"audit-{localTime:yyyy-MM-dd}-S{_sessionId}-{safeSam}.jsonl";
        return Path.Combine(_config.LogDirectory, fileName);
    }

    private bool ShouldMirrorToEventLog(AuditEvent auditEvent)
    {
        return _mirroredEventIds.Contains(auditEvent.EventId)
            || auditEvent.Severity is AuditSeverity.Critical or AuditSeverity.Error or AuditSeverity.Security;
    }

    private static string SanitizeSamForFileName(string sam)
    {
        var sb = new StringBuilder(sam.Length);
        foreach (var ch in sam)
        {
            sb.Append(char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-' ? ch : '_');
        }

        var sanitized = sb.ToString().Trim('_');
        return string.IsNullOrEmpty(sanitized) ? "unknown" : sanitized;
    }

    private static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return TimeZoneInfo.Local;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Local;
        }
        catch (InvalidTimeZoneException)
        {
            return TimeZoneInfo.Local;
        }
    }
}
