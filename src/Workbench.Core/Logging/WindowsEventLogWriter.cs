using System.Diagnostics;
using Workbench.Contracts.Models;

namespace Workbench.Core.Logging;

/// <summary>
/// Abstraction over Windows Event Log writing so audit mirroring can be safely tested and hardened.
/// </summary>
public interface IWindowsEventLogWriter
{
    void TryWriteEntry(string source, string logName, int eventId, AuditSeverity severity, string message);
}

/// <summary>
/// Defensive Windows Event Log writer that never throws on missing event sources or restricted permissions.
/// </summary>
public sealed class WindowsEventLogWriter : IWindowsEventLogWriter
{
    private const int MaxEventLogMessageChars = 30000;

    public void TryWriteEntry(string source, string logName, int eventId, AuditSeverity severity, string message)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        try
        {
            var entryType = severity switch
            {
                AuditSeverity.Error or AuditSeverity.Critical => EventLogEntryType.Error,
                AuditSeverity.Warning or AuditSeverity.Security => EventLogEntryType.Warning,
                _ => EventLogEntryType.Information
            };

            var boundedMessage = message.Length > MaxEventLogMessageChars
                ? message[..MaxEventLogMessageChars]
                : message;

            var normalizedEventId = eventId is >= 0 and <= ushort.MaxValue ? eventId : 0;

            if (!EventLog.SourceExists(source))
            {
                EventLog.CreateEventSource(new EventSourceCreationData(source, string.IsNullOrWhiteSpace(logName) ? "Application" : logName));
            }

            EventLog.WriteEntry(source, boundedMessage, entryType, normalizedEventId);
        }
        catch
        {
            // Intentionally swallowed: non-elevated or STIG-restricted sessions must not fail primary operations
            // if Windows Event Log source creation or writing is denied. JSONL audit log remains authoritative.
        }
    }
}
