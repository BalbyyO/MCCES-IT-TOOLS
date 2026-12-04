using System.Collections.ObjectModel;
using Workbench.App.Mvvm;
using Workbench.App.Services;
using Workbench.Contracts.Models;

namespace Workbench.App.ViewModels;

public sealed record ActionLogEntry(
    DateTimeOffset TimestampUtc,
    string Level,
    int EventId,
    string StepName,
    string Target,
    string Message,
    string FixGuidance);

/// <summary>
/// Persistent collapsible Live Action Console tracking <c>[OK] / [WARN] / [FAIL]</c> step outcomes
/// and active <see cref="CorrelationId"/> for Aria Operations for Logs tracing.
/// </summary>
public sealed class ActionConsoleViewModel : ObservableObject
{
    private readonly IClipboardService _clipboardService;
    private Guid _correlationId;
    private bool _isExpanded = true;

    public ActionConsoleViewModel(IClipboardService clipboardService, Guid? initialCorrelationId = null)
    {
        _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));
        _correlationId = initialCorrelationId ?? Guid.NewGuid();

        CopyCorrelationIdCommand = new RelayCommand(() => _clipboardService.SetPlainText(CorrelationIdText));
        ClearCommand = new RelayCommand(() => Entries.Clear());
        NewCorrelationIdCommand = new RelayCommand(() => RotateCorrelationId());
    }

    public ObservableCollection<ActionLogEntry> Entries { get; } = [];

    public Guid CorrelationId
    {
        get => _correlationId;
        private set
        {
            if (SetProperty(ref _correlationId, value))
            {
                OnPropertyChanged(nameof(CorrelationIdText));
            }
        }
    }

    public string CorrelationIdText => CorrelationId.ToString("D");

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public RelayCommand CopyCorrelationIdCommand { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand NewCorrelationIdCommand { get; }

    public Guid RotateCorrelationId()
    {
        CorrelationId = Guid.NewGuid();
        return CorrelationId;
    }

    public void AppendEntry(
        string level,
        int eventId,
        string stepName,
        string? target,
        string message,
        string? fixGuidance = null)
    {
        var entry = new ActionLogEntry(
            DateTimeOffset.UtcNow,
            level,
            eventId,
            stepName,
            string.IsNullOrWhiteSpace(target) ? "-" : target,
            message,
            fixGuidance ?? string.Empty);

        Entries.Insert(0, entry);
    }

    public void RecordStepResult(PluginStepResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var level = !result.Success || result.Severity is AuditSeverity.Error or AuditSeverity.Critical
            ? "FAIL"
            : result.Severity == AuditSeverity.Warning
                ? "WARN"
                : "OK";

        var guidance = DeriveFixGuidance(result);
        AppendEntry(level, result.EventId, result.StepName, result.Target, result.Message, guidance);
    }

    public static string DeriveFixGuidance(PluginStepResult result)
    {
        if (result.Success && result.Severity != AuditSeverity.Warning)
        {
            return string.Empty;
        }

        var msg = result.Message;
        if (msg.Contains("ReasonTicket", StringComparison.OrdinalIgnoreCase))
        {
            return "Enter a valid incident/change ticket number in the Reason / Ticket field before querying or revealing secrets.";
        }

        if (msg.Contains("PinnedDcFqdn", StringComparison.OrdinalIgnoreCase) || msg.Contains("not operational", StringComparison.OrdinalIgnoreCase))
        {
            return "Verify the active Domain Controller FQDN in Core Security settings and test LDAP connectivity.";
        }

        if (msg.Contains("Authenticode", StringComparison.OrdinalIgnoreCase) || result.EventId == 1010)
        {
            return "Sign the PowerShell plugin with an Enterprise Code Signing certificate listed in AllowedCodeSigningThumbprints.";
        }

        if (msg.Contains("already exists", StringComparison.OrdinalIgnoreCase) || msg.Contains("msFVE-RecoveryInformation", StringComparison.OrdinalIgnoreCase))
        {
            return "Review the existing AD computer and BitLocker child count in Dry-Run; executing will purge and recreate the object.";
        }

        if (msg.Contains("permissions", StringComparison.OrdinalIgnoreCase) || msg.Contains("Access is denied", StringComparison.OrdinalIgnoreCase))
        {
            return "Verify your delegated OU permissions or run under a Smartcard-authenticated IT Admin / Lead Admin session.";
        }

        return result.TechnicalError is not null
            ? $"Technical detail: {result.TechnicalError}"
            : string.Empty;
    }
}
