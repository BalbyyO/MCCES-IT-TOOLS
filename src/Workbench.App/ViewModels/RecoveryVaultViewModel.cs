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
    BitLockerKeyId8 = 2,
    RoomEscrowScan = 3
}

public sealed record LapsHistoryEntryRow(
    int Index,
    string AccountName,
    string UpdateTimeUtc,
    string DecryptionStatus,
    string SecretValue);

public sealed record RoomEscrowHostRow(
    string ComputerName,
    string OperatingSystem,
    int BitLockerKeyCount,
    string LapsSchemaType,
    string EscrowStatus);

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
    private bool _isLapsHistoryExpanded;
    private string _lapsSourceBadge = string.Empty;
    private string _lapsDecryptDeniedMessage = string.Empty;
    private string _pinResetTargetHost = string.Empty;
    private string _pinResetTemporaryPin = string.Empty;
    private bool _hasPassedPinResetDryRun;
    private string _pinResetStatusMessage = "Active Directory never stores pre-boot TPM+PIN values — AD escrows 48-digit Recovery Passwords.";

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
        LoadLapsHistoryCommand = new AsyncRelayCommand(LoadLapsHistoryAsync, CanForceExpireLaps);
        PreFlightPinResetCommand = new AsyncRelayCommand(RunPinResetPreFlightAsync, CanRunPinResetPreFlight);
        ExecutePinResetCommand = new AsyncRelayCommand(ExecutePinResetAsync, () => CanRunPinResetPreFlight() && HasPassedPinResetDryRun);
        ClearClipboardCommand = new RelayCommand(ClearClipboardImmediately);
    }

    public ObservableCollection<RecoverySecretRecord> SearchResults { get; } = [];
    public ObservableCollection<LapsHistoryEntryRow> LapsHistoryEntries { get; } = [];
    public ObservableCollection<RoomEscrowHostRow> EscrowScanRows { get; } = [];

    public bool CanResetBitLockerPin => _sessionContext.IsMemberOfAnyGroup(
        _securityConfig.Rbac.Matrix.BitLockerPinReset.Count > 0
            ? _securityConfig.Rbac.Matrix.BitLockerPinReset
            : _securityConfig.Rbac.LeadAdminGroups);

    public string PinArchitectureNotice =>
        "Active Directory never stores BitLocker pre-boot TPM+PIN values — AD escrows 48-digit Recovery Passwords to bypass forgotten PINs.";

    public bool IsLapsHistoryExpanded
    {
        get => _isLapsHistoryExpanded;
        set => SetProperty(ref _isLapsHistoryExpanded, value);
    }

    public string LapsSourceBadge
    {
        get => _lapsSourceBadge;
        private set => SetProperty(ref _lapsSourceBadge, value);
    }

    public string LapsDecryptDeniedMessage
    {
        get => _lapsDecryptDeniedMessage;
        private set => SetProperty(ref _lapsDecryptDeniedMessage, value);
    }

    public string PinResetTargetHost
    {
        get => _pinResetTargetHost;
        set
        {
            if (SetProperty(ref _pinResetTargetHost, value))
            {
                HasPassedPinResetDryRun = false;
                PreFlightPinResetCommand.NotifyCanExecuteChanged();
                ExecutePinResetCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string PinResetTemporaryPin
    {
        get => _pinResetTemporaryPin;
        set
        {
            if (SetProperty(ref _pinResetTemporaryPin, value))
            {
                HasPassedPinResetDryRun = false;
                PreFlightPinResetCommand.NotifyCanExecuteChanged();
                ExecutePinResetCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool HasPassedPinResetDryRun
    {
        get => _hasPassedPinResetDryRun;
        private set
        {
            if (SetProperty(ref _hasPassedPinResetDryRun, value))
            {
                ExecutePinResetCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string PinResetStatusMessage
    {
        get => _pinResetStatusMessage;
        private set => SetProperty(ref _pinResetStatusMessage, value);
    }

    public AsyncRelayCommand LoadLapsHistoryCommand { get; }
    public AsyncRelayCommand PreFlightPinResetCommand { get; }
    public AsyncRelayCommand ExecutePinResetCommand { get; }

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
                OnPropertyChanged(nameof(IsRoomEscrowScanMode));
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

    public bool IsRoomEscrowScanMode
    {
        get => SearchMode == RecoverySearchMode.RoomEscrowScan;
        set { if (value) SearchMode = RecoverySearchMode.RoomEscrowScan; }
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
                LoadLapsHistoryCommand.NotifyCanExecuteChanged();
                PreFlightPinResetCommand.NotifyCanExecuteChanged();
                ExecutePinResetCommand.NotifyCanExecuteChanged();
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
                LoadLapsHistoryCommand.NotifyCanExecuteChanged();
                PreFlightPinResetCommand.NotifyCanExecuteChanged();
                ExecutePinResetCommand.NotifyCanExecuteChanged();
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
                LoadLapsHistoryCommand.NotifyCanExecuteChanged();
                PreFlightPinResetCommand.NotifyCanExecuteChanged();
                ExecutePinResetCommand.NotifyCanExecuteChanged();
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

        if (SearchMode != RecoverySearchMode.RoomEscrowScan && !HasReasonTicket)
        {
            _console.AppendEntry("FAIL", 2050, "VaultSearch", SearchQuery, "Reason / Ticket is required before querying LAPS or BitLocker recovery keys.");
            return;
        }

        IsBusy = true;
        try
        {
            SearchResults.Clear();
            EscrowScanRows.Clear();
            LapsSourceBadge = string.Empty;
            LapsDecryptDeniedMessage = string.Empty;
            SelectedRecord = null;
            _console.RotateCorrelationId();

            if (_adRecoveryPlugin is null)
            {
                _console.AppendEntry("WARN", 2050, "VaultSearch", SearchQuery, "Mod.ADRecovery plugin is not loaded in this session.");
                return;
            }

            var query = SearchQuery.Trim();
            var combinedConfig = CombinedConfigEnvelope.Build(_securityConfig, _mappings);

            if (SearchMode == RecoverySearchMode.RoomEscrowScan)
            {
                var scanCtx = BuildJobContext(actionName: "ScanRoomEscrow");
                var scanRes = await _pluginService.InvokeActionAsync(
                    _adRecoveryPlugin,
                    scanCtx,
                    "ScanRoomEscrow",
                    [new Dictionary<string, object?> { ["RoomOu"] = query }],
                    combinedConfig);
                IngestEscrowScanResults(scanRes);
                return;
            }

            var context = BuildJobContext(actionName: SearchMode == RecoverySearchMode.ComputerName ? "GetLaps" : "GetBitLocker");

            if (SearchMode == RecoverySearchMode.ComputerName)
            {
                var lapsResults = await _pluginService.InvokeActionAsync(
                    _adRecoveryPlugin,
                    context,
                    "GetLaps",
                    [new Dictionary<string, object?> { ["ComputerName"] = query }],
                    combinedConfig);
                IngestPluginResults(lapsResults, "LAPS");

                var blContext = context with { ActionName = "GetBitLocker" };
                var blResults = await _pluginService.InvokeActionAsync(
                    _adRecoveryPlugin,
                    blContext,
                    "GetBitLocker",
                    [new Dictionary<string, object?> { ["ComputerName"] = query }],
                    combinedConfig);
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

                var blResults = await _pluginService.InvokeActionAsync(_adRecoveryPlugin, context, "GetBitLocker", [item], combinedConfig);
                IngestPluginResults(blResults, "BitLocker");
            }
            else
            {
                var blResults = await _pluginService.InvokeActionAsync(
                    _adRecoveryPlugin,
                    context,
                    "GetBitLocker",
                    [new Dictionary<string, object?> { ["RecoveryKeyId"] = query }],
                    combinedConfig);
                IngestPluginResults(blResults, "BitLocker");
            }

            SelectedRecord = SearchResults.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(query) && SearchMode == RecoverySearchMode.ComputerName && string.IsNullOrWhiteSpace(PinResetTargetHost))
            {
                PinResetTargetHost = query;
            }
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

    public async Task LoadLapsHistoryAsync()
    {
        if (!CanForceExpireLaps() || _adRecoveryPlugin is null) return;
        IsBusy = true;
        try
        {
            LapsHistoryEntries.Clear();
            var target = SelectedRecord?.TargetName ?? SearchQuery.Trim();
            var ctx = BuildJobContext(actionName: "GetLapsHistory");
            var results = await _pluginService.InvokeActionAsync(
                _adRecoveryPlugin,
                ctx,
                "GetLapsHistory",
                [new Dictionary<string, object?> { ["ComputerName"] = target }],
                CombinedConfigEnvelope.Build(_securityConfig, _mappings));
            foreach (var res in results)
            {
                _console.RecordStepResult(res);
                if (res.EventId == 2053)
                {
                    LapsDecryptDeniedMessage = res.Message;
                    continue;
                }
                if (res.Success && res.AfterState is not null && res.TransientSecrets is not null &&
                    res.AfterState.TryGetValue("Entries", out var rawEntries) && rawEntries is IEnumerable<object> objs)
                {
                    foreach (var o in objs)
                    {
                        if (o is IDictionary<string, object?> d)
                        {
                            var idx = d.TryGetValue("Index", out var iv) ? Convert.ToInt32(iv) : 0;
                            var acct = d.TryGetValue("AccountName", out var av) ? av?.ToString() ?? string.Empty : string.Empty;
                            var upd = d.TryGetValue("UpdateTimeUtc", out var uv) ? uv?.ToString() ?? string.Empty : string.Empty;
                            var dec = d.TryGetValue("DecryptionStatus", out var dv) ? dv?.ToString() ?? string.Empty : string.Empty;
                            res.TransientSecrets.TryGetValue($"LapsHistory_{idx}", out var pwd);
                            LapsHistoryEntries.Add(new LapsHistoryEntryRow(idx, acct, upd, dec, pwd ?? string.Empty));
                        }
                    }
                }
            }
            IsLapsHistoryExpanded = LapsHistoryEntries.Count > 0;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void CopyHistorySecret(LapsHistoryEntryRow? row)
    {
        if (row is null || !HasReasonTicket || string.IsNullOrEmpty(row.SecretValue)) return;
        _clipboardService.SetSecretText(row.SecretValue, excludeFromHistory: true);
        _countdownTimer.Stop();
        ClipboardSecondsRemaining = ClipboardTimeoutSeconds;
        ClipboardStatusMessage = $"Copied LAPS history entry #{row.Index} (history excluded). Auto-clearing in {ClipboardSecondsRemaining}s.";
        _countdownTimer.Start(TimeSpan.FromSeconds(1));
    }

    private bool CanRunPinResetPreFlight()
        => !IsBusy && CanResetBitLockerPin && HasReasonTicket &&
           !string.IsNullOrWhiteSpace(PinResetTargetHost) &&
           PinResetTemporaryPin.Length is >= 6 and <= 20;

    public async Task RunPinResetPreFlightAsync()
    {
        if (!CanRunPinResetPreFlight() || _adRecoveryPlugin is null) return;
        IsBusy = true;
        try
        {
            var ctx = BuildJobContext(actionName: "ResetBitLockerPin") with { WhatIf = true };
            var results = await _pluginService.RunPreFlightAsync(
                _adRecoveryPlugin,
                ctx,
                [new Dictionary<string, object?> { ["ComputerName"] = PinResetTargetHost.Trim() }],
                CombinedConfigEnvelope.Build(_securityConfig, _mappings));
            foreach (var r in results) _console.RecordStepResult(r);
            HasPassedPinResetDryRun = results.Count > 0 && results.All(r => r.Success);
            PinResetStatusMessage = HasPassedPinResetDryRun
                ? $"Pre-Flight passed for '{PinResetTargetHost}'. Execute PIN Reset is unlocked (PIN is NEVER logged)."
                : results.FirstOrDefault()?.Message ?? "PIN reset pre-flight failed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ExecutePinResetAsync()
    {
        if (!CanRunPinResetPreFlight() || !HasPassedPinResetDryRun || _adRecoveryPlugin is null) return;
        IsBusy = true;
        try
        {
            var ctx = BuildJobContext(actionName: "ResetBitLockerPin") with { WhatIf = false };
            var results = await _pluginService.InvokeActionAsync(
                _adRecoveryPlugin,
                ctx,
                "ResetBitLockerPin",
                [new Dictionary<string, object?> { ["ComputerName"] = PinResetTargetHost.Trim(), ["NewPin"] = PinResetTemporaryPin }],
                CombinedConfigEnvelope.Build(_securityConfig, _mappings));
            foreach (var r in results) _console.RecordStepResult(r);
            PinResetStatusMessage = results.FirstOrDefault()?.Message ?? "Online PIN reset completed.";
            // Wipe in-memory PIN immediately after submission
            PinResetTemporaryPin = string.Empty;
            HasPassedPinResetDryRun = false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void IngestEscrowScanResults(IReadOnlyList<PluginStepResult> results)
    {
        foreach (var res in results)
        {
            _console.RecordStepResult(res);
            if (!res.Success || res.AfterState is null) continue;
            if (res.AfterState.TryGetValue("Hosts", out var raw) && raw is IEnumerable<object> objs)
            {
                foreach (var o in objs)
                {
                    if (o is IDictionary<string, object?> d)
                    {
                        EscrowScanRows.Add(new RoomEscrowHostRow(
                            d.TryGetValue("ComputerName", out var c) ? c?.ToString() ?? string.Empty : string.Empty,
                            d.TryGetValue("OperatingSystem", out var os) ? os?.ToString() ?? string.Empty : string.Empty,
                            d.TryGetValue("BitLockerKeyCount", out var bl) ? Convert.ToInt32(bl) : 0,
                            d.TryGetValue("LapsSchemaType", out var lp) ? lp?.ToString() ?? "Missing" : "Missing",
                            d.TryGetValue("EscrowStatus", out var es) ? es?.ToString() ?? "MISSING ESCROW" : "MISSING ESCROW"));
                    }
                }
            }
        }
    }

    private void IngestPluginResults(IReadOnlyList<PluginStepResult> results, string kind)
    {
        foreach (var res in results)
        {
            _console.RecordStepResult(res);
            if (res.EventId == 2053)
            {
                LapsDecryptDeniedMessage = res.Message;
                LapsSourceBadge = "DECRYPT DENIED";
                continue;
            }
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
                LapsSourceBadge = schema;
                SearchResults.Add(new RecoverySecretRecord("LAPS", compName, dn, schema, exp, lapsSecret));
            }
            else if (kind == "BitLocker")
            {
                if (res.AfterState is not null && res.AfterState.TryGetValue("Records", out var recObj) && recObj is IEnumerable<object> recList)
                {
                    var addedAny = false;
                    foreach (var r in recList)
                    {
                        if (r is IDictionary<string, object?> d)
                        {
                            var rGuid = d.TryGetValue("RecoveryGuid", out var gv) ? gv?.ToString() ?? string.Empty : string.Empty;
                            var rDn = d.TryGetValue("ComputerDn", out var dv) ? dv?.ToString() ?? string.Empty : string.Empty;
                            var rWhen = d.TryGetValue("WhenCreated", out var wv) ? wv?.ToString() ?? "Newest-First" : "Newest-First";
                            var keyId8 = d.TryGetValue("RecoveryKeyId8", out var kv) ? kv?.ToString() ?? string.Empty : rGuid.Replace("-", "");
                            if (keyId8.Length > 8) keyId8 = keyId8[..8];
                            if (!res.TransientSecrets.TryGetValue($"RecoveryPassword_{rGuid}", out var pwd) &&
                                !res.TransientSecrets.TryGetValue("RecoveryPassword", out pwd))
                            {
                                continue;
                            }
                            SearchResults.Add(new RecoverySecretRecord("BitLocker", ExtractCn(rDn), rDn, $"{keyId8} ({rGuid})", rWhen, pwd));
                            addedAny = true;
                        }
                    }
                    if (addedAny) continue;
                }

                if (res.TransientSecrets.TryGetValue("RecoveryPassword", out var blSecret))
                {
                    var compDn = GetStateString(res.AfterState, "ComputerDistinguishedName") ?? string.Empty;
                    var guid = GetStateString(res.AfterState, "RecoveryGuid") ?? res.Target ?? string.Empty;
                    SearchResults.Add(new RecoverySecretRecord("BitLocker", ExtractCn(compDn), compDn, guid, "Newest-First", blSecret));
                }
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
