using System.Collections.ObjectModel;
using System.Text.Json;
using Workbench.App.Mvvm;
using Workbench.App.Services;
using Workbench.Contracts;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;

namespace Workbench.App.ViewModels;

public sealed record DnsRecordRow(
    string ZoneName,
    string HostName,
    string RecordType,
    string RecordData,
    bool IsStatic,
    string TimestampUtc,
    string TimeToLive);

public sealed record DnsFindingRow(
    string Category,
    string Subject,
    string IpAddress,
    string Detail);

public sealed record DhcpScopeRow(
    string ScopeId,
    string Name,
    string State,
    int InUse,
    int Free,
    double PercentageInUse,
    string Option003Router,
    string Option006Dns,
    string Option015Domain,
    string Option066Boot,
    string Option067File,
    string Option150Tftp)
{
    public bool IsWarning => PercentageInUse >= 80.0 && PercentageInUse < 90.0;
    public bool IsCritical => PercentageInUse >= 90.0;
    public string HealthLabel => IsCritical ? "CRITICAL" : IsWarning ? "WARNING" : "HEALTHY";
}

public sealed record DhcpLeaseRow(
    string ScopeId,
    string IpAddress,
    string ClientId,
    string HostName,
    string AddressState,
    string LeaseExpiryTime,
    string Description);

/// <summary>
/// Tab 6 ViewModel hosting three sub-tabs: DNS Explorer (READ-ONLY), DHCP Scopes & Leases (RBAC-gated writes),
/// and 360° Host Lookup with cross-tab navigation to Recovery Vault.
/// </summary>
public sealed class NetworkDiagnosticsViewModel : ObservableObject
{
    private readonly IPluginExecutionService _pluginService;
    private readonly IUserSessionContext _sessionContext;
    private readonly ActionConsoleViewModel _console;
    private readonly PluginManifest? _dnsPlugin;
    private readonly PluginManifest? _dhcpPlugin;
    private readonly PluginManifest? _recoveryPlugin;
    private readonly Action<string>? _openInRecoveryVaultCallback;

    private CoreSecurityConfig _securityConfig;
    private OperationalMappingsConfig _operationalConfig;
    private int _selectedSubTabIndex;
    private string _selectedDnsServer = string.Empty;
    private string _dnsZoneName = string.Empty;
    private string _dnsQuery = string.Empty;
    private string _dnsRecordType = "ALL";
    private int _dnsStaleDays = 30;
    private string _dnsStatusSummary = "DNS Explorer is strictly READ-ONLY (Mod.DNS).";

    private string _selectedDhcpServer = string.Empty;
    private string _dhcpQuery = string.Empty;
    private string _dhcpScopeFilter = string.Empty;
    private string _writeScopeId = string.Empty;
    private string _writeIpAddress = string.Empty;
    private string _writeClientId = string.Empty;
    private string _writeName = string.Empty;
    private string _writeAction = "ConvertLeaseToReservation";
    private bool _hasPassedDhcpWriteDryRun;
    private string _dhcpStatusSummary = "DHCP Diagnostics ready. Write actions require SG-IT-DhcpAdmins RBAC and Pre-Flight Dry-Run.";

    private string _hostLookupQuery = string.Empty;
    private string _hostAdSummary = "(Not queried)";
    private string _hostDnsSummary = "(Not queried)";
    private string _hostDhcpSummary = "(Not queried)";
    private string _hostEscrowSummary = "(Not queried)";
    private string _hostResolvedName = string.Empty;
    private bool _isBusy;

    public NetworkDiagnosticsViewModel(
        OperationalMappingsConfig operationalConfig,
        CoreSecurityConfig securityConfig,
        IPluginExecutionService pluginService,
        IUserSessionContext sessionContext,
        ActionConsoleViewModel console,
        PluginManifest? dnsPlugin,
        PluginManifest? dhcpPlugin,
        PluginManifest? recoveryPlugin,
        Action<string>? openInRecoveryVaultCallback = null)
    {
        _operationalConfig = operationalConfig ?? throw new ArgumentNullException(nameof(operationalConfig));
        _securityConfig = securityConfig ?? throw new ArgumentNullException(nameof(securityConfig));
        _pluginService = pluginService ?? throw new ArgumentNullException(nameof(pluginService));
        _sessionContext = sessionContext ?? throw new ArgumentNullException(nameof(sessionContext));
        _console = console ?? throw new ArgumentNullException(nameof(console));
        _dnsPlugin = dnsPlugin;
        _dhcpPlugin = dhcpPlugin;
        _recoveryPlugin = recoveryPlugin;
        _openInRecoveryVaultCallback = openInRecoveryVaultCallback;

        DnsRecordTypes = ["ALL", "A", "AAAA", "PTR", "CNAME", "SRV", "TXT", "MX", "NS"];
        DhcpWriteActions = ["ConvertLeaseToReservation", "CreateReservation", "RemoveReservation", "ClearLease", "InvokeFailoverReplication"];

        RefreshServerLists();

        SearchDnsCommand = new AsyncRelayCommand(() => RunDnsActionAsync("SearchRecords"), () => !IsBusy);
        CheckPtrMismatchCommand = new AsyncRelayCommand(() => RunDnsActionAsync("DetectPtrMismatch"), () => !IsBusy);
        ScanDuplicateIpsCommand = new AsyncRelayCommand(() => RunDnsActionAsync("ScanDuplicateIps"), () => !IsBusy);
        FindStaleDnsCommand = new AsyncRelayCommand(() => RunDnsActionAsync("FindStaleRecords"), () => !IsBusy);
        CheckAdOrphansCommand = new AsyncRelayCommand(() => RunDnsActionAsync("CrossCheckAdOrphans"), () => !IsBusy);

        LoadScopeDashboardCommand = new AsyncRelayCommand(LoadScopeDashboardAsync, () => !IsBusy);
        SearchLeasesCommand = new AsyncRelayCommand(SearchLeasesAsync, () => !IsBusy);
        FindBadAddressesCommand = new AsyncRelayCommand(FindBadAddressesAsync, () => !IsBusy);
        PreFlightDhcpWriteCommand = new AsyncRelayCommand(RunDhcpWritePreFlightAsync, () => !IsBusy && CanDhcpWrite);
        ExecuteDhcpWriteCommand = new AsyncRelayCommand(ExecuteDhcpWriteAsync, () => !IsBusy && CanDhcpWrite && HasPassedDhcpWriteDryRun);

        RunHostLookupCommand = new AsyncRelayCommand(Run360HostLookupAsync, () => !IsBusy && !string.IsNullOrWhiteSpace(HostLookupQuery));
        OpenInRecoveryVaultCommand = new RelayCommand(
            () => _openInRecoveryVaultCallback?.Invoke(string.IsNullOrWhiteSpace(HostResolvedName) ? HostLookupQuery.Trim() : HostResolvedName),
            () => !string.IsNullOrWhiteSpace(HostResolvedName) || !string.IsNullOrWhiteSpace(HostLookupQuery));
    }

    public bool IsDnsReadOnly => true;
    public IReadOnlyList<string> DnsRecordTypes { get; }
    public IReadOnlyList<string> DhcpWriteActions { get; }

    public ObservableCollection<string> DnsServers { get; } = [];
    public ObservableCollection<string> DhcpServers { get; } = [];
    public ObservableCollection<DnsRecordRow> DnsRecords { get; } = [];
    public ObservableCollection<DnsFindingRow> DnsFindings { get; } = [];
    public ObservableCollection<DhcpScopeRow> DhcpScopes { get; } = [];
    public ObservableCollection<DhcpLeaseRow> DhcpLeases { get; } = [];

    public int SelectedSubTabIndex
    {
        get => _selectedSubTabIndex;
        set => SetProperty(ref _selectedSubTabIndex, value);
    }

    public bool CanDhcpWrite => _sessionContext.IsMemberOfAnyGroup(
        _securityConfig.Rbac.Matrix.DhcpWrite.Count > 0
            ? _securityConfig.Rbac.Matrix.DhcpWrite
            : _securityConfig.Rbac.LeadAdminGroups);

    public string DhcpWritePermissionBadge => CanDhcpWrite ? "WRITE ENABLED (DRY-RUN GATED)" : "READ-ONLY (NO DHCP WRITE ROLE)";

    public string SelectedDnsServer { get => _selectedDnsServer; set => SetProperty(ref _selectedDnsServer, value); }
    public string DnsZoneName { get => _dnsZoneName; set => SetProperty(ref _dnsZoneName, value); }
    public string DnsQuery { get => _dnsQuery; set => SetProperty(ref _dnsQuery, value); }
    public string DnsRecordType { get => _dnsRecordType; set => SetProperty(ref _dnsRecordType, value); }
    public int DnsStaleDays { get => _dnsStaleDays; set => SetProperty(ref _dnsStaleDays, Math.Clamp(value, 1, 3650)); }
    public string DnsStatusSummary { get => _dnsStatusSummary; private set => SetProperty(ref _dnsStatusSummary, value); }

    public string SelectedDhcpServer { get => _selectedDhcpServer; set => SetProperty(ref _selectedDhcpServer, value); }
    public string DhcpQuery { get => _dhcpQuery; set => SetProperty(ref _dhcpQuery, value); }
    public string DhcpScopeFilter { get => _dhcpScopeFilter; set => SetProperty(ref _dhcpScopeFilter, value); }

    public string WriteScopeId { get => _writeScopeId; set { if (SetProperty(ref _writeScopeId, value)) InvalidateDhcpWriteDryRun(); } }
    public string WriteIpAddress { get => _writeIpAddress; set { if (SetProperty(ref _writeIpAddress, value)) InvalidateDhcpWriteDryRun(); } }
    public string WriteClientId { get => _writeClientId; set { if (SetProperty(ref _writeClientId, value)) InvalidateDhcpWriteDryRun(); } }
    public string WriteName { get => _writeName; set { if (SetProperty(ref _writeName, value)) InvalidateDhcpWriteDryRun(); } }
    public string WriteAction { get => _writeAction; set { if (SetProperty(ref _writeAction, value)) InvalidateDhcpWriteDryRun(); } }

    public bool HasPassedDhcpWriteDryRun
    {
        get => _hasPassedDhcpWriteDryRun;
        private set
        {
            if (SetProperty(ref _hasPassedDhcpWriteDryRun, value))
            {
                ExecuteDhcpWriteCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string DhcpStatusSummary { get => _dhcpStatusSummary; private set => SetProperty(ref _dhcpStatusSummary, value); }

    public string HostLookupQuery
    {
        get => _hostLookupQuery;
        set
        {
            if (SetProperty(ref _hostLookupQuery, value))
            {
                RunHostLookupCommand.NotifyCanExecuteChanged();
                OpenInRecoveryVaultCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string HostAdSummary { get => _hostAdSummary; private set => SetProperty(ref _hostAdSummary, value); }
    public string HostDnsSummary { get => _hostDnsSummary; private set => SetProperty(ref _hostDnsSummary, value); }
    public string HostDhcpSummary { get => _hostDhcpSummary; private set => SetProperty(ref _hostDhcpSummary, value); }
    public string HostEscrowSummary { get => _hostEscrowSummary; private set => SetProperty(ref _hostEscrowSummary, value); }

    public string HostResolvedName
    {
        get => _hostResolvedName;
        private set
        {
            if (SetProperty(ref _hostResolvedName, value))
            {
                OpenInRecoveryVaultCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                SearchDnsCommand.NotifyCanExecuteChanged();
                CheckPtrMismatchCommand.NotifyCanExecuteChanged();
                ScanDuplicateIpsCommand.NotifyCanExecuteChanged();
                FindStaleDnsCommand.NotifyCanExecuteChanged();
                CheckAdOrphansCommand.NotifyCanExecuteChanged();
                LoadScopeDashboardCommand.NotifyCanExecuteChanged();
                SearchLeasesCommand.NotifyCanExecuteChanged();
                FindBadAddressesCommand.NotifyCanExecuteChanged();
                PreFlightDhcpWriteCommand.NotifyCanExecuteChanged();
                ExecuteDhcpWriteCommand.NotifyCanExecuteChanged();
                RunHostLookupCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public AsyncRelayCommand SearchDnsCommand { get; }
    public AsyncRelayCommand CheckPtrMismatchCommand { get; }
    public AsyncRelayCommand ScanDuplicateIpsCommand { get; }
    public AsyncRelayCommand FindStaleDnsCommand { get; }
    public AsyncRelayCommand CheckAdOrphansCommand { get; }

    public AsyncRelayCommand LoadScopeDashboardCommand { get; }
    public AsyncRelayCommand SearchLeasesCommand { get; }
    public AsyncRelayCommand FindBadAddressesCommand { get; }
    public AsyncRelayCommand PreFlightDhcpWriteCommand { get; }
    public AsyncRelayCommand ExecuteDhcpWriteCommand { get; }

    public AsyncRelayCommand RunHostLookupCommand { get; }
    public RelayCommand OpenInRecoveryVaultCommand { get; }

    public void UpdateConfigs(OperationalMappingsConfig operationalConfig, CoreSecurityConfig securityConfig)
    {
        _operationalConfig = operationalConfig ?? throw new ArgumentNullException(nameof(operationalConfig));
        _securityConfig = securityConfig ?? throw new ArgumentNullException(nameof(securityConfig));
        RefreshServerLists();
        OnPropertyChanged(nameof(CanDhcpWrite));
        OnPropertyChanged(nameof(DhcpWritePermissionBadge));
        PreFlightDhcpWriteCommand.NotifyCanExecuteChanged();
        ExecuteDhcpWriteCommand.NotifyCanExecuteChanged();
    }

    private void RefreshServerLists()
    {
        DnsServers.Clear();
        foreach (var s in _securityConfig.Environment.DnsServers) DnsServers.Add(s);
        if (DnsServers.Count == 0 && _securityConfig.Environment.DomainControllers.Count > 0)
            DnsServers.Add(_securityConfig.Environment.DomainControllers[0]);
        SelectedDnsServer = DnsServers.FirstOrDefault() ?? string.Empty;

        DhcpServers.Clear();
        foreach (var s in _securityConfig.Environment.DhcpServers) DhcpServers.Add(s);
        SelectedDhcpServer = DhcpServers.FirstOrDefault() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(DnsZoneName))
        {
            DnsZoneName = _securityConfig.Environment.DomainFqdn;
        }
    }

    private void InvalidateDhcpWriteDryRun() => HasPassedDhcpWriteDryRun = false;

    private async Task RunDnsActionAsync(string actionName)
    {
        if (_dnsPlugin is null)
        {
            DnsStatusSummary = "Mod.DNS plugin is not loaded or failed Authenticode verification.";
            _console.AppendEntry("FAIL", WorkbenchEventIds.PluginSignatureBlocked, "DNS", "Mod.DNS", DnsStatusSummary);
            return;
        }

        IsBusy = true;
        try
        {
            var item = new Dictionary<string, object?>
            {
                ["DnsServer"] = SelectedDnsServer,
                ["ZoneName"] = DnsZoneName.Trim(),
                ["Query"] = DnsQuery.Trim(),
                ["RecordType"] = DnsRecordType,
                ["StaleDays"] = DnsStaleDays
            };

            var results = await _pluginService.InvokeActionAsync(_dnsPlugin, BuildContext(actionName, isDryRun: true), actionName, [item], CombinedConfigEnvelope.Build(_securityConfig, _operationalConfig));
            foreach (var r in results) _console.RecordStepResult(r);

            var first = results.FirstOrDefault();
            if (first is null) return;
            DnsStatusSummary = first.Message;
            if (!first.Success) return;

            if (actionName == "SearchRecords")
            {
                DnsRecords.Clear();
                foreach (var rec in ParseDnsRecords(first.AfterState)) DnsRecords.Add(rec);
            }
            else
            {
                DnsFindings.Clear();
                foreach (var f in ParseDnsFindings(actionName, first.AfterState)) DnsFindings.Add(f);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadScopeDashboardAsync()
    {
        if (_dhcpPlugin is null) { DhcpStatusSummary = "Mod.DHCP plugin is not loaded."; return; }
        IsBusy = true;
        try
        {
            var item = new Dictionary<string, object?> { ["DhcpServer"] = SelectedDhcpServer, ["ScopeId"] = DhcpScopeFilter.Trim() };
            var results = await _pluginService.InvokeActionAsync(_dhcpPlugin, BuildContext("GetScopeDashboard", isDryRun: true), "GetScopeDashboard", [item], CombinedConfigEnvelope.Build(_securityConfig, _operationalConfig));
            foreach (var r in results) _console.RecordStepResult(r);
            var first = results.FirstOrDefault();
            if (first is null) return;
            DhcpStatusSummary = first.Message;
            if (!first.Success) return;

            DhcpScopes.Clear();
            foreach (var sc in ParseDhcpScopes(first.AfterState)) DhcpScopes.Add(sc);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SearchLeasesAsync()
    {
        if (_dhcpPlugin is null) { DhcpStatusSummary = "Mod.DHCP plugin is not loaded."; return; }
        IsBusy = true;
        try
        {
            var item = new Dictionary<string, object?>
            {
                ["DhcpServer"] = SelectedDhcpServer,
                ["ScopeId"] = DhcpScopeFilter.Trim(),
                ["Query"] = DhcpQuery.Trim()
            };
            var results = await _pluginService.InvokeActionAsync(_dhcpPlugin, BuildContext("SearchLeases", isDryRun: true), "SearchLeases", [item], CombinedConfigEnvelope.Build(_securityConfig, _operationalConfig));
            foreach (var r in results) _console.RecordStepResult(r);
            var first = results.FirstOrDefault();
            if (first is null) return;
            DhcpStatusSummary = first.Message;
            if (!first.Success) return;

            DhcpLeases.Clear();
            foreach (var l in ParseDhcpLeases(first.AfterState, "Leases")) DhcpLeases.Add(l);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task FindBadAddressesAsync()
    {
        if (_dhcpPlugin is null) { DhcpStatusSummary = "Mod.DHCP plugin is not loaded."; return; }
        IsBusy = true;
        try
        {
            var item = new Dictionary<string, object?> { ["DhcpServer"] = SelectedDhcpServer, ["ScopeId"] = DhcpScopeFilter.Trim() };
            var results = await _pluginService.InvokeActionAsync(_dhcpPlugin, BuildContext("FindBadAddresses", isDryRun: true), "FindBadAddresses", [item], CombinedConfigEnvelope.Build(_securityConfig, _operationalConfig));
            foreach (var r in results) _console.RecordStepResult(r);
            var first = results.FirstOrDefault();
            if (first is null) return;
            DhcpStatusSummary = first.Message;
            if (!first.Success) return;

            DhcpLeases.Clear();
            foreach (var l in ParseDhcpLeases(first.AfterState, "BadAddresses")) DhcpLeases.Add(l);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RunDhcpWritePreFlightAsync()
    {
        if (!CanDhcpWrite || _dhcpPlugin is null)
        {
            HasPassedDhcpWriteDryRun = false;
            return;
        }

        IsBusy = true;
        try
        {
            var item = BuildDhcpWriteItem();
            var results = await _pluginService.RunPreFlightAsync(_dhcpPlugin, BuildContext(WriteAction, isDryRun: true), [item], CombinedConfigEnvelope.Build(_securityConfig, _operationalConfig));
            foreach (var r in results) _console.RecordStepResult(r);
            HasPassedDhcpWriteDryRun = results.Count > 0 && results.All(r => r.Success);
            DhcpStatusSummary = HasPassedDhcpWriteDryRun
                ? $"Pre-Flight passed for '{WriteAction}'. Execute is unlocked."
                : results.FirstOrDefault()?.Message ?? "Pre-Flight failed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ExecuteDhcpWriteAsync()
    {
        if (!CanDhcpWrite || !HasPassedDhcpWriteDryRun || _dhcpPlugin is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var item = BuildDhcpWriteItem();
            var results = await _pluginService.InvokeActionAsync(_dhcpPlugin, BuildContext(WriteAction, isDryRun: false), WriteAction, [item], CombinedConfigEnvelope.Build(_securityConfig, _operationalConfig));
            foreach (var r in results) _console.RecordStepResult(r);
            DhcpStatusSummary = results.FirstOrDefault()?.Message ?? "DHCP write completed.";
            HasPassedDhcpWriteDryRun = false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task Run360HostLookupAsync()
    {
        var query = HostLookupQuery.Trim();
        if (string.IsNullOrWhiteSpace(query)) return;

        IsBusy = true;
        HostAdSummary = "Querying...";
        HostDnsSummary = "Querying...";
        HostDhcpSummary = "Querying...";
        HostEscrowSummary = "Querying...";
        HostResolvedName = query;

        try
        {
            var env = CombinedConfigEnvelope.Build(_securityConfig, _operationalConfig);
            var adTask = _recoveryPlugin is not null
                ? _pluginService.InvokeActionAsync(_recoveryPlugin, BuildContext("GetHostMetadata", isDryRun: true), "GetHostMetadata", [new Dictionary<string, object?> { ["ComputerName"] = query }], env)
                : Task.FromResult<IReadOnlyList<PluginStepResult>>([]);
            var dnsTask = _dnsPlugin is not null
                ? _pluginService.InvokeActionAsync(_dnsPlugin, BuildContext("SearchRecords", isDryRun: true), "SearchRecords", [new Dictionary<string, object?> { ["DnsServer"] = SelectedDnsServer, ["ZoneName"] = DnsZoneName, ["Query"] = query, ["RecordType"] = "ALL" }], env)
                : Task.FromResult<IReadOnlyList<PluginStepResult>>([]);
            var dhcpTask = _dhcpPlugin is not null
                ? _pluginService.InvokeActionAsync(_dhcpPlugin, BuildContext("SearchLeases", isDryRun: true), "SearchLeases", [new Dictionary<string, object?> { ["DhcpServer"] = SelectedDhcpServer, ["Query"] = query }], env)
                : Task.FromResult<IReadOnlyList<PluginStepResult>>([]);

            await Task.WhenAll(adTask, dnsTask, dhcpTask);

            var adRes = adTask.Result.FirstOrDefault();
            if (adRes is not null)
            {
                _console.RecordStepResult(adRes);
                if (adRes.Success && adRes.AfterState is not null)
                {
                    var os = GetStateStr(adRes.AfterState, "OperatingSystem");
                    var dn = GetStateStr(adRes.AfterState, "DistinguishedName");
                    var laps = GetStateStr(adRes.AfterState, "LapsSchemaType");
                    var blCount = GetStateStr(adRes.AfterState, "BitLockerKeyCount");
                    var resolved = GetStateStr(adRes.AfterState, "ComputerName");
                    if (!string.IsNullOrWhiteSpace(resolved)) HostResolvedName = resolved;
                    HostAdSummary = $"{resolved} | {os}\n{dn}";
                    HostEscrowSummary = $"LAPS: {laps} | BitLocker: {blCount} key(s) (metadata-only; no secrets exposed)";
                }
                else
                {
                    HostAdSummary = adRes.Message;
                    HostEscrowSummary = "Unavailable";
                }
            }
            else
            {
                HostAdSummary = "Mod.ADRecovery unavailable.";
                HostEscrowSummary = "Mod.ADRecovery unavailable.";
            }

            var dnsRes = dnsTask.Result.FirstOrDefault();
            if (dnsRes is not null)
            {
                _console.RecordStepResult(dnsRes);
                var recs = ParseDnsRecords(dnsRes.AfterState);
                HostDnsSummary = dnsRes.Success
                    ? (recs.Count > 0 ? $"{recs.Count} record(s): {recs[0].HostName} ({recs[0].RecordType}) -> {recs[0].RecordData}" : "No matching DNS records.")
                    : dnsRes.Message;
            }
            else
            {
                HostDnsSummary = "Mod.DNS unavailable.";
            }

            var dhcpRes = dhcpTask.Result.FirstOrDefault();
            if (dhcpRes is not null)
            {
                _console.RecordStepResult(dhcpRes);
                var leases = ParseDhcpLeases(dhcpRes.AfterState, "Leases");
                HostDhcpSummary = dhcpRes.Success
                    ? (leases.Count > 0 ? $"{leases.Count} lease(s): {leases[0].IpAddress} | MAC {leases[0].ClientId} | Scope {leases[0].ScopeId}" : "No matching DHCP lease.")
                    : dhcpRes.Message;
            }
            else
            {
                HostDhcpSummary = "Mod.DHCP unavailable.";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private Dictionary<string, object?> BuildDhcpWriteItem() => new()
    {
        ["DhcpServer"] = SelectedDhcpServer,
        ["ScopeId"] = WriteScopeId.Trim(),
        ["IpAddress"] = WriteIpAddress.Trim(),
        ["ClientId"] = WriteClientId.Trim(),
        ["Name"] = WriteName.Trim()
    };

    private JobContext BuildContext(string actionName, bool isDryRun) => new()
    {
        CorrelationId = _console.CorrelationId,
        OperatorSam = _sessionContext.OperatorSam,
        InitiatorUpn = _sessionContext.OperatorUpn,
        RdpSessionId = _sessionContext.RdpSessionId,
        MachineName = _sessionContext.MachineName,
        PinnedDcFqdn = _securityConfig.Environment.DomainControllers.FirstOrDefault() ?? string.Empty,
        WhatIf = isDryRun,
        ActionName = actionName
    };

    private static IReadOnlyList<DnsRecordRow> ParseDnsRecords(IReadOnlyDictionary<string, object?>? state)
    {
        var list = new List<DnsRecordRow>();
        if (state is null || !state.TryGetValue("Records", out var raw) || raw is null) return list;
        if (raw is JsonElement el && el.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in el.EnumerateArray())
            {
                list.Add(new DnsRecordRow(
                    GetJsonStr(r, "ZoneName"), GetJsonStr(r, "HostName"), GetJsonStr(r, "RecordType"),
                    GetJsonStr(r, "RecordData"), r.TryGetProperty("IsStatic", out var st) && st.ValueKind == JsonValueKind.True,
                    GetJsonStr(r, "TimestampUtc"), GetJsonStr(r, "TimeToLive")));
            }
        }
        else if (raw is IEnumerable<object> objs)
        {
            foreach (var o in objs)
            {
                if (o is IDictionary<string, object?> d)
                {
                    list.Add(new DnsRecordRow(
                        GetDictStr(d, "ZoneName"), GetDictStr(d, "HostName"), GetDictStr(d, "RecordType"),
                        GetDictStr(d, "RecordData"), d.TryGetValue("IsStatic", out var st) && Convert.ToBoolean(st),
                        GetDictStr(d, "TimestampUtc"), GetDictStr(d, "TimeToLive")));
                }
            }
        }
        return list;
    }

    private static IReadOnlyList<DnsFindingRow> ParseDnsFindings(string actionName, IReadOnlyDictionary<string, object?>? state)
    {
        var list = new List<DnsFindingRow>();
        if (state is null) return list;
        var key = actionName switch
        {
            "DetectPtrMismatch" => "Mismatches",
            "ScanDuplicateIps" => "Duplicates",
            "FindStaleRecords" => "Records",
            "CrossCheckAdOrphans" => "Orphans",
            _ => "Records"
        };
        if (!state.TryGetValue(key, out var raw) || raw is null) return list;
        if (raw is JsonElement el && el.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in el.EnumerateArray())
            {
                list.Add(new DnsFindingRow(actionName, GetJsonStr(r, "HostName") is { Length: > 0 } h ? h : GetJsonStr(r, "IpAddress"), GetJsonStr(r, "IpAddress"), r.ToString()));
            }
        }
        else if (raw is IEnumerable<object> objs)
        {
            foreach (var o in objs)
            {
                if (o is IDictionary<string, object?> d)
                {
                    var subj = GetDictStr(d, "HostName");
                    var ip = GetDictStr(d, "IpAddress");
                    var detail = GetDictStr(d, "Issue") is { Length: > 0 } i ? i : GetDictStr(d, "Reason") is { Length: > 0 } rs ? rs : $"Age/Count: {GetDictStr(d, "AgeDays")}{GetDictStr(d, "Count")}";
                    list.Add(new DnsFindingRow(actionName, string.IsNullOrEmpty(subj) ? ip : subj, ip, detail));
                }
            }
        }
        return list;
    }

    private static IReadOnlyList<DhcpScopeRow> ParseDhcpScopes(IReadOnlyDictionary<string, object?>? state)
    {
        var list = new List<DhcpScopeRow>();
        if (state is null || !state.TryGetValue("Scopes", out var raw) || raw is null) return list;
        if (raw is JsonElement el && el.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in el.EnumerateArray())
            {
                list.Add(new DhcpScopeRow(
                    GetJsonStr(s, "ScopeId"), GetJsonStr(s, "Name"), GetJsonStr(s, "State"),
                    s.TryGetProperty("InUse", out var iu) ? iu.GetInt32() : 0,
                    s.TryGetProperty("Free", out var fr) ? fr.GetInt32() : 0,
                    s.TryGetProperty("PercentageInUse", out var pct) ? pct.GetDouble() : 0.0,
                    GetJsonStr(s, "Option003Router"), GetJsonStr(s, "Option006Dns"), GetJsonStr(s, "Option015Domain"),
                    GetJsonStr(s, "Option066Boot"), GetJsonStr(s, "Option067File"), GetJsonStr(s, "Option150Tftp")));
            }
        }
        else if (raw is IEnumerable<object> objs)
        {
            foreach (var o in objs)
            {
                if (o is IDictionary<string, object?> d)
                {
                    list.Add(new DhcpScopeRow(
                        GetDictStr(d, "ScopeId"), GetDictStr(d, "Name"), GetDictStr(d, "State"),
                        d.TryGetValue("InUse", out var iu) ? Convert.ToInt32(iu) : 0,
                        d.TryGetValue("Free", out var fr) ? Convert.ToInt32(fr) : 0,
                        d.TryGetValue("PercentageInUse", out var pct) ? Convert.ToDouble(pct) : 0.0,
                        GetDictStr(d, "Option003Router"), GetDictStr(d, "Option006Dns"), GetDictStr(d, "Option015Domain"),
                        GetDictStr(d, "Option066Boot"), GetDictStr(d, "Option067File"), GetDictStr(d, "Option150Tftp")));
                }
            }
        }
        return list;
    }

    private static IReadOnlyList<DhcpLeaseRow> ParseDhcpLeases(IReadOnlyDictionary<string, object?>? state, string key)
    {
        var list = new List<DhcpLeaseRow>();
        if (state is null || !state.TryGetValue(key, out var raw) || raw is null) return list;
        if (raw is JsonElement el && el.ValueKind == JsonValueKind.Array)
        {
            foreach (var l in el.EnumerateArray())
            {
                list.Add(new DhcpLeaseRow(
                    GetJsonStr(l, "ScopeId"), GetJsonStr(l, "IpAddress"), GetJsonStr(l, "ClientId"),
                    GetJsonStr(l, "HostName"), GetJsonStr(l, "AddressState"), GetJsonStr(l, "LeaseExpiryTime"),
                    GetJsonStr(l, "Description")));
            }
        }
        else if (raw is IEnumerable<object> objs)
        {
            foreach (var o in objs)
            {
                if (o is IDictionary<string, object?> d)
                {
                    list.Add(new DhcpLeaseRow(
                        GetDictStr(d, "ScopeId"), GetDictStr(d, "IpAddress"), GetDictStr(d, "ClientId"),
                        GetDictStr(d, "HostName"), GetDictStr(d, "AddressState"), GetDictStr(d, "LeaseExpiryTime"),
                        GetDictStr(d, "Description")));
                }
            }
        }
        return list;
    }

    private static string GetJsonStr(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : v.ToString()) : string.Empty;

    private static string GetDictStr(IDictionary<string, object?> dict, string key)
        => dict.TryGetValue(key, out var v) && v is not null ? v.ToString() ?? string.Empty : string.Empty;

    private static string GetStateStr(IReadOnlyDictionary<string, object?> state, string key)
        => state.TryGetValue(key, out var v) && v is not null ? (v is JsonElement je && je.ValueKind == JsonValueKind.String ? je.GetString() ?? string.Empty : v.ToString() ?? string.Empty) : string.Empty;
}
