using Workbench.Contracts.Models;

namespace Workbench.Core.Logging;

/// <summary>
/// Writes structured, secret-redacted audit events to per-RDP-session JSONL files and Windows Event Log.
/// </summary>
public interface IAuditLogger
{
    string CurrentLogFilePath { get; }
    void Log(AuditEvent auditEvent);
    void LogPluginResult(JobContext context, PluginStepResult result);
}
