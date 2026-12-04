using System.Collections.ObjectModel;
using Workbench.App.Mvvm;
using Workbench.App.Services;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;

namespace Workbench.App.ViewModels;

public enum RecoverySearchMode
{
    ComputerName = 0,
    RoomOu = 1,
    BitLockerKeyId8 = 2
}

public sealed record RecoverySecretRecord(
    string Kind,
    string TargetName,
    string DistinguishedName,
    string IdentifierOrSchema,
    string ExpirationOrTimestamp,
    string SecretValue);

/// <summary>
/// Tab 3 ViewModel: Recovery Vault (LAPS & BitLocker) with mandatory Reason/Ticket gate,
/// masked secret display, clipboard-history exclusion, 30-second auto-clear countdown,
/// and Force Expire LAPS action.
/// </summary>
public sealed class RecoveryVaultViewModel : ObservableObject, IDisposable
{
    public const string MaskedPlaceholder = "••••••••••••";

    private readonly IPluginExecutionService _pluginService;
    private readonly IClipboardService _clipboardService;
    private readonly ICountdownTimer _countdownTimer;
    private readonly IUserSessionContext _sessionContext;
    private readonly ActionConsoleViewModel _console;

    private OperationalMappingsConfig _mappings;
    private CoreSecurityConfig _securityConfig;
    private PluginManifest? _adRecoveryPlugin;

    private RecoverySearchMode _searchMode = RecoverySearchMode.ComputerName;
    private string _searchQuery = string.Empty;
    private string _reasonTicket = string.Empty;
    private RecoverySecretRecord? _selectedRecord;
    private bool _isSecretRevealed;
    private int _clipboardSecondsRemaining;
    private string _clipboardStatusMessage = string.Empty;
    private bool _isBusy;

    public RecoveryVaultViewModel(
        OperationalMappingsConfig mappings,
        CoreSecurityConfig securityConfig,
        IPluginExecutionService pluginService,
        IClipboardService clipboardService,
        ICountdownTimer countdownTimer,
        IUserSessionContext sessionContext,
        ActionConsoleViewModel console,
        PluginManifest? adRecoveryPlugin = null)
    {
        _mappings = mappings ?? throw new ArgumentNullException(nameof(mappings));
        _securityConfig = securityConfig ?? throw new ArgumentNullException(nameof(securityConfig));
        _pluginService = pluginService ?? throw new ArgumentNullException(nameof(pluginService));
        _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));
        _countdownTimer = countdownTimer ?? throw new ArgumentNullException(nameof(countdownTimer));
        _sessionContext = sessionContext ?? throw new ArgumentNullException(nameof(sessionContext));
        _console = console ?? throw new ArgumentNullException(nameof(console));
        _adRecoveryPlugin = adRecoveryPlugin;

        _countdownTimer.Tick += OnCountdownTick;

        SearchCommand = new AsyncRelayCommand(SearchAsync, () => !IsBusy && !string.IsNullOrWhiteSpace(SearchQuery));
        RevealCommand = new RelayCommand(ToggleReveal, CanRevealOrCopy);
        CopySecretCommand = new RelayCommand(CopySecretToClipboard, CanRevealOrCopy);
        ForceExpireLapsCommand = new AsyncRelayCommand(ForceExpireLapsAsync, CanForceExpireLaps);
        ClearClipboardCommand = new RelayCommand(ClearClipboardImmediately);
    }

    public ObservableCollection<RecoverySecretRecord> SearchResults { get; } = [];

    public RecoverySearchMode SearchMode
    {
        get => _searchMode;
        set
        {
            if (SetProperty(ref _searchMode, value))
            {
                OnPropertyChanged(nameof(IsComputerNameMode));
                OnPropertyChanged(nameof(IsRoomOuMode));
                OnPropertyChanged(nameof(IsBitLockerKeyIdMode));
            }
        }
    }

    public bool IsComputerNameMode
    {
        get => SearchMode == RecoverySearchMode.ComputerName;
        set { if (value) SearchMode = RecoverySearchMode.ComputerName; }
    }

    public bool IsRoomOuMode
    {
        get => SearchMode == RecoverySearchMode.RoomOu;
        set { if (value) SearchMode = RecoverySearchMode.RoomOu; }
    }

    public bool IsBitLockerKeyIdMode
    {
        get => SearchMode == RecoverySearchMode.BitLockerKeyId8;
        set { if (value) SearchMode = RecoverySearchMode.BitLockerKeyId8; }
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value))
            {
                SearchCommand.NotifyCanExecuteChanged();
                ForceExpireLapsCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string ReasonTicket
    {
        get => _reasonTicket;
        set
        {
            if (SetProperty(ref _reasonTicket, value))
            {
                OnPropertyChanged(nameof(HasReasonTicket));
                RevealCommand.NotifyCanExecuteChanged();
                CopySecretCommand.NotifyCanExecuteChanged();
                ForceExpireLapsCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool HasReasonTicket => !string.IsNullOrWhiteSpace(ReasonTicket);

    public RecoverySecretRecord? SelectedRecord
    {
        get => _selectedRecord;
        set
        {
            if (SetProperty(ref _selectedRecord, value))
            {
                IsSecretRevealed = false;
                OnPropertyChanged(nameof(DisplayedSecret));
                RevealCommand.NotifyCanExecuteChanged();
                CopySecretCommand.NotifyCanExecuteChanged();
                ForceExpireLapsCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsSecretRevealed
    {
        get => _isSecretRevealed;
        private set
        {
            if (SetProperty(ref _isSecretRevealed, value))
            {
                OnPropertyChanged(nameof(DisplayedSecret));
                OnPropertyChanged(nameof(RevealButtonLabel));
            }
        }
    }

    public string RevealButtonLabel => IsSecretRevealed ? "Hide" : "Reveal";

    public string DisplayedSecret
    {
        get
        {
            if (SelectedRecord is null)
            {
                return string.Empty;
            }

            return IsSecretRevealed ? SelectedRecord.SecretValue : MaskedPlaceholder;
        }
    }

    public int ClipboardTimeoutSeconds
        => _mappings.VaultRules.ClipboardClearSeconds > 0 ? _mappings.VaultRules.ClipboardClearSeconds : 30;

    public int ClipboardSecondsRemaining
    {
        get => _clipboardSecondsRemaining;
        private set
        {
            if (SetProperty(ref _clipboardSecondsRemaining, value))
            {
                OnPropertyChanged(nameof(IsClipboardCountdownActive));
            }
        }
    }

    public bool IsClipboardCountdownActive => ClipboardSecondsRemaining > 0;

    public string ClipboardStatusMessage
    {
        get => _clipboardStatusMessage;
        private set => SetProperty(ref _clipboardStatusMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                SearchCommand.NotifyCanExecuteChanged();
                ForceExpireLapsCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public AsyncRelayCommand SearchCommand { get; }
    public RelayCommand RevealCommand { get; }
    public RelayCommand CopySecretCommand { get; }
    public AsyncRelayCommand ForceExpireLapsCommand { get; }
    public RelayCommand ClearClipboardCommand { get; }

    public void RefreshMappings(
        OperationalMappingsConfig mappings,
        CoreSecurityConfig securityConfig,
        PluginManifest? adRecoveryPlugin = null)
    {
        _mappings = mappings ?? throw new ArgumentNullException(nameof(mappings));
        _securityConfig = securityConfig ?? throw new ArgumentNullException(nameof(securityConfig));
        if (adRecoveryPlugin is not null)
        {
            _adRecoveryPlugin = adRecoveryPlugin;
        }

        OnPropertyChanged(nameof(ClipboardTimeoutSeconds));
    }

    public async Task SearchAsync()
    {
        if (string.IsNullOrWhiteSpace(SearchQuery))
        {
            return;
        }

        if (!HasReasonTicket)
        {
            _console.AppendEntry("FAIL", 2050, "VaultSearch", SearchQuery, "Reason / Ticket is required before querying LAPS or BitLocker recovery keys.");
            return;
        }

        IsBusy = true;
        try
        {
            SearchResults.Clear();
            SelectedRecord = null;
            _console.RotateCorrelationId();

            if (_adRecoveryPlugin is null)
            {
                _console.AppendEntry("WARN", 2050, "VaultSearch", SearchQuery, "Mod.ADRecovery plugin is not loaded in this session.");
                return;
            }

            var query = SearchQuery.Trim();
            var context = BuildJobContext(actionName: SearchMode == RecoverySearchMode.ComputerName ? "GetLaps" : "GetBitLocker");

            if (SearchMode == RecoverySearchMode.ComputerName)
            {
                var lapsResults = await _pluginService.InvokeActionAsync(
                    _adRecoveryPlugin,
                    context,
                    "GetLaps",
                    [new Dictionary<string, object?> { ["ComputerName"] = query }],
                    _mappings);
                IngestPluginResults(lapsResults, "LAPS");

                var blContext = context with { ActionName = "GetBitLocker" };
                var blResults = await _pluginService.InvokeActionAsync(
                    _adRecoveryPlugin,
                    blContext,
                    "GetBitLocker",
                    [new Dictionary<string, object?> { ["ComputerName"] = query }],
                    _mappings);
                IngestPluginResults(blResults, "BitLocker");
            }
            else if (SearchMode == RecoverySearchMode.RoomOu)
            {
                var item = new Dictionary<string, object?>();
                if (query.Contains('=', StringComparison.Ordinal))
                {
                    item["RoomOu"] = query;
                }
                else
                {
                    item["RoomCode"] = query;
                }

                var blResults = await _pluginService.InvokeActionAsync(_adRecoveryPlugin, context, "GetBitLocker", [item], _mappings);
                IngestPluginResults(blResults, "BitLocker");
            }
            else
            {
                var blResults = await _pluginService.InvokeActionAsync(
                    _adRecoveryPlugin,
                    context,
                    "GetBitLocker",
                    [new Dictionary<string, object?> { ["RecoveryKeyId"] = query }],
                    _mappings);
                IngestPluginResults(blResults, "BitLocker");
            }

            SelectedRecord = SearchResults.FirstOrDefault();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ForceExpireLapsAsync()
    {
        if (!CanForceExpireLaps() || _adRecoveryPlugin is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            _console.RotateCorrelationId();
            var targetComputer = SelectedRecord?.TargetName ?? SearchQuery.Trim();
            var context = BuildJobContext(actionName: "ForceExpireLaps");
            var results = await _pluginService.InvokeActionAsync(
                _adRecoveryPlugin,
                context,
                "ForceExpireLaps",
                [new Dictionary<string, object?> { ["ComputerName"] = targetComputer }],
                _mappings);

            foreach (var res in results)
            {
                _console.RecordStepResult(res);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void ClearClipboardImmediately()
    {
        _countdownTimer.Stop();
        ClipboardSecondsRemaining = 0;
        _clipboardService.Clear();
        ClipboardStatusMessage = "Clipboard cleared.";
    }

    private bool CanRevealOrCopy()
        => SelectedRecord is not null && HasReasonTicket && !string.IsNullOrEmpty(SelectedRecord.SecretValue);

    private bool CanForceExpireLaps()
        => !IsBusy && HasReasonTicket && (!string.IsNullOrWhiteSpace(SelectedRecord?.TargetName) || !string.IsNullOrWhiteSpace(SearchQuery));

    private void ToggleReveal()
    {
        if (!CanRevealOrCopy())
        {
            return;
        }

        IsSecretRevealed = !IsSecretRevealed;
    }

    private void CopySecretToClipboard()
    {
        if (!CanRevealOrCopy() || SelectedRecord is null)
        {
            return;
        }

        _clipboardService.SetSecretText(SelectedRecord.SecretValue, excludeFromHistory: true);
        _countdownTimer.Stop();
        ClipboardSecondsRemaining = ClipboardTimeoutSeconds;
        ClipboardStatusMessage = $"Copied to clipboard (history excluded). Auto-clearing in {ClipboardSecondsRemaining}s.";
        _countdownTimer.Start(TimeSpan.FromSeconds(1));
    }

    private void OnCountdownTick(object? sender, EventArgs e)
    {
        if (ClipboardSecondsRemaining <= 1)
        {
            _countdownTimer.Stop();
            ClipboardSecondsRemaining = 0;
            _clipboardService.Clear();
            ClipboardStatusMessage = "Clipboard cleared automatically after 30s security timeout.";
            return;
        }

        ClipboardSecondsRemaining--;
        ClipboardStatusMessage = $"Copied to clipboard (history excluded). Auto-clearing in {ClipboardSecondsRemaining}s.";
    }

    private void IngestPluginResults(IReadOnlyList<PluginStepResult> results, string kind)
    {
        foreach (var res in results)
        {
            _console.RecordStepResult(res);
            if (!res.Success || res.TransientSecrets is null)
            {
                continue;
            }

            if (kind == "LAPS" && res.TransientSecrets.TryGetValue("LapsPassword", out var lapsSecret))
            {
                var compName = GetStateString(res.AfterState, "ComputerName") ?? res.Target ?? SearchQuery;
                var dn = GetStateString(res.AfterState, "DistinguishedName") ?? string.Empty;
                var schema = GetStateString(res.AfterState, "SchemaType") ?? "LAPS";
                var exp = GetStateString(res.AfterState, "ExpirationTimeUtc") ?? string.Empty;
                SearchResults.Add(new RecoverySecretRecord("LAPS", compName, dn, schema, exp, lapsSecret));
            }
            else if (kind == "BitLocker" && res.TransientSecrets.TryGetValue("RecoveryPassword", out var blSecret))
            {
                var compDn = GetStateString(res.AfterState, "ComputerDistinguishedName") ?? string.Empty;
                var guid = GetStateString(res.AfterState, "RecoveryGuid") ?? res.Target ?? string.Empty;
                SearchResults.Add(new RecoverySecretRecord("BitLocker", ExtractCn(compDn), compDn, guid, "Newest-First", blSecret));
            }
        }
    }

    private JobContext BuildJobContext(string actionName)
    {
        return new JobContext
        {
            CorrelationId = _console.CorrelationId,
            OperatorSam = _sessionContext.OperatorSam,
            InitiatorUpn = _sessionContext.OperatorUpn,
            RdpSessionId = _sessionContext.RdpSessionId,
            MachineName = _sessionContext.MachineName,
            PinnedDcFqdn = _securityConfig.Environment.DomainControllers.FirstOrDefault(),
            ReasonTicket = ReasonTicket.Trim(),
            ActionName = actionName
        };
    }

    private static string ExtractCn(string dn)
    {
        if (string.IsNullOrWhiteSpace(dn))
        {
            return string.Empty;
        }

        var firstPart = dn.Split(',')[0];
        return firstPart.StartsWith("CN=", StringComparison.OrdinalIgnoreCase)
            ? firstPart[3..]
            : firstPart;
    }

    private static string? GetStateString(IReadOnlyDictionary<string, object?>? dict, string key)
        => dict is not null && dict.TryGetValue(key, out var val) ? val?.ToString() : null;

    public void Dispose()
    {
        _countdownTimer.Tick -= OnCountdownTick;
        ClearClipboardImmediately();
        _countdownTimer.Dispose();
    }
}
