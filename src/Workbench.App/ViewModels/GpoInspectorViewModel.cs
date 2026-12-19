using System.Collections.ObjectModel;
using System.Text.Json;
using Workbench.App.Mvvm;
using Workbench.App.Services;
using Workbench.Contracts;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;

namespace Workbench.App.ViewModels;

public enum GpoInspectorMode
{
    ObjectLookup = 0,
    KeywordSearch = 1,
    SimulatedRsop = 2
}

public sealed record GpoLinkRow(
    int Precedence,
    string GpoName,
    string GpoId,
    string LinkedAt,
    string Status,
    string WmiFilter,
    bool Enforced,
    bool Disabled);

public sealed record GpoKeywordMatchRow(
    string GpoName,
    string GpoId,
    string Links,
    string MatchField);

/// <summary>
/// Strictly Read-Only Tab 5 ViewModel backed by Mod.ADGPO (Event IDs 5001–5099).
/// </summary>
public sealed class GpoInspectorViewModel : ObservableObject
{
    private readonly IPluginExecutionService _pluginService;
    private readonly IFileDialogService _fileDialogService;
    private readonly IUserSessionContext _sessionContext;
    private readonly ActionConsoleViewModel _console;
    private readonly PluginManifest? _gpoPlugin;

    private CoreSecurityConfig _securityConfig;
    private OperationalMappingsConfig _operationalConfig;
    private GpoInspectorMode _selectedMode = GpoInspectorMode.ObjectLookup;
    private string _objectTarget = string.Empty;
    private string _objectKind = "Auto";
    private string _searchKeyword = string.Empty;
    private int _maxGposToScan = 150;
    private string _rsopComputerTarget = string.Empty;
    private string _rsopUserTarget = string.Empty;
    private string _statusSummary = "Read-Only GPO Inspector ready. Zero AD or GPO write operations exist in Mod.ADGPO.";
    private bool _isBusy;

    public GpoInspectorViewModel(
        OperationalMappingsConfig operationalConfig,
        CoreSecurityConfig securityConfig,
        IPluginExecutionService pluginService,
        IFileDialogService fileDialogService,
        IUserSessionContext sessionContext,
        ActionConsoleViewModel console,
        PluginManifest? gpoPlugin)
    {
        _operationalConfig = operationalConfig ?? throw new ArgumentNullException(nameof(operationalConfig));
        _securityConfig = securityConfig ?? throw new ArgumentNullException(nameof(securityConfig));
        _pluginService = pluginService ?? throw new ArgumentNullException(nameof(pluginService));
        _fileDialogService = fileDialogService ?? throw new ArgumentNullException(nameof(fileDialogService));
        _sessionContext = sessionContext ?? throw new ArgumentNullException(nameof(sessionContext));
        _console = console ?? throw new ArgumentNullException(nameof(console));
        _gpoPlugin = gpoPlugin;

        ObjectKinds = ["Auto", "User", "Computer", "OU"];

        RunCommand = new AsyncRelayCommand(RunInspectionAsync, () => !IsBusy);
        ExportHtmlCommand = new AsyncRelayCommand(() => ExportReportAsync("HTML"), () => !IsBusy && HasExportableRows);
        ExportCsvCommand = new AsyncRelayCommand(() => ExportReportAsync("CSV"), () => !IsBusy && HasExportableRows);
    }

    public bool IsReadOnly => true;
    public string ReadOnlyBadgeText => "READ-ONLY";
    public IReadOnlyList<string> ObjectKinds { get; }

    public ObservableCollection<GpoLinkRow> LinkRows { get; } = [];
    public ObservableCollection<GpoKeywordMatchRow> KeywordMatches { get; } = [];
    public ObservableCollection<GpoLinkRow> RsopComputerLinks { get; } = [];
    public ObservableCollection<GpoLinkRow> RsopUserLinks { get; } = [];

    public GpoInspectorMode SelectedMode
    {
        get => _selectedMode;
        set
        {
            if (SetProperty(ref _selectedMode, value))
            {
                OnPropertyChanged(nameof(IsObjectLookupMode));
                OnPropertyChanged(nameof(IsKeywordSearchMode));
                OnPropertyChanged(nameof(IsSimulatedRsopMode));
                NotifyExportState();
            }
        }
    }

    public bool IsObjectLookupMode
    {
        get => SelectedMode == GpoInspectorMode.ObjectLookup;
        set { if (value) SelectedMode = GpoInspectorMode.ObjectLookup; }
    }

    public bool IsKeywordSearchMode
    {
        get => SelectedMode == GpoInspectorMode.KeywordSearch;
        set { if (value) SelectedMode = GpoInspectorMode.KeywordSearch; }
    }

    public bool IsSimulatedRsopMode
    {
        get => SelectedMode == GpoInspectorMode.SimulatedRsop;
        set { if (value) SelectedMode = GpoInspectorMode.SimulatedRsop; }
    }

    public string ObjectTarget
    {
        get => _objectTarget;
        set => SetProperty(ref _objectTarget, value);
    }

    public string ObjectKind
    {
        get => _objectKind;
        set => SetProperty(ref _objectKind, value);
    }

    public string SearchKeyword
    {
        get => _searchKeyword;
        set => SetProperty(ref _searchKeyword, value);
    }

    public int MaxGposToScan
    {
        get => _maxGposToScan;
        set => SetProperty(ref _maxGposToScan, Math.Clamp(value, 1, 500));
    }

    public string RsopComputerTarget
    {
        get => _rsopComputerTarget;
        set => SetProperty(ref _rsopComputerTarget, value);
    }

    public string RsopUserTarget
    {
        get => _rsopUserTarget;
        set => SetProperty(ref _rsopUserTarget, value);
    }

    public string StatusSummary
    {
        get => _statusSummary;
        private set => SetProperty(ref _statusSummary, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RunCommand.NotifyCanExecuteChanged();
                NotifyExportState();
            }
        }
    }

    public bool HasExportableRows =>
        SelectedMode switch
        {
            GpoInspectorMode.ObjectLookup => LinkRows.Count > 0,
            GpoInspectorMode.KeywordSearch => KeywordMatches.Count > 0,
            GpoInspectorMode.SimulatedRsop => RsopComputerLinks.Count > 0 || RsopUserLinks.Count > 0,
            _ => false
        };

    public AsyncRelayCommand RunCommand { get; }
    public AsyncRelayCommand ExportHtmlCommand { get; }
    public AsyncRelayCommand ExportCsvCommand { get; }

    public void UpdateConfigs(OperationalMappingsConfig operationalConfig, CoreSecurityConfig securityConfig)
    {
        _operationalConfig = operationalConfig ?? throw new ArgumentNullException(nameof(operationalConfig));
        _securityConfig = securityConfig ?? throw new ArgumentNullException(nameof(securityConfig));
    }

    private void NotifyExportState()
    {
        OnPropertyChanged(nameof(HasExportableRows));
        ExportHtmlCommand.NotifyCanExecuteChanged();
        ExportCsvCommand.NotifyCanExecuteChanged();
    }

    private async Task RunInspectionAsync()
    {
        if (_gpoPlugin is null)
        {
            StatusSummary = "Mod.ADGPO plugin is not loaded or failed Authenticode verification.";
            _console.AppendEntry("FAIL", WorkbenchEventIds.PluginSignatureBlocked, "GPOInspector", "Mod.ADGPO", StatusSummary);
            return;
        }

        IsBusy = true;
        try
        {
            var actionName = SelectedMode switch
            {
                GpoInspectorMode.ObjectLookup => "InspectObject",
                GpoInspectorMode.KeywordSearch => "KeywordSearch",
                GpoInspectorMode.SimulatedRsop => "SimulatedRsop",
                _ => "InspectObject"
            };

            object item = SelectedMode switch
            {
                GpoInspectorMode.ObjectLookup => new Dictionary<string, object?>
                {
                    ["Target"] = ObjectTarget.Trim(),
                    ["ObjectKind"] = ObjectKind
                },
                GpoInspectorMode.KeywordSearch => new Dictionary<string, object?>
                {
                    ["Keyword"] = SearchKeyword.Trim(),
                    ["MaxGposToScan"] = MaxGposToScan
                },
                GpoInspectorMode.SimulatedRsop => new Dictionary<string, object?>
                {
                    ["ComputerName"] = RsopComputerTarget.Trim(),
                    ["UserName"] = RsopUserTarget.Trim()
                },
                _ => new Dictionary<string, object?>()
            };

            var ctx = BuildContext(actionName);
            var env = CombinedConfigEnvelope.Build(_securityConfig, _operationalConfig);
            var results = await _pluginService.InvokeActionAsync(_gpoPlugin, ctx, actionName, [item], env);
            foreach (var r in results)
            {
                _console.RecordStepResult(r);
            }

            var first = results.FirstOrDefault();
            if (first is null)
            {
                StatusSummary = "No result returned from Mod.ADGPO.";
                return;
            }

            StatusSummary = first.Message;
            if (!first.Success)
            {
                return;
            }

            PopulateFromResult(first);
            NotifyExportState();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void PopulateFromResult(PluginStepResult result)
    {
        if (SelectedMode == GpoInspectorMode.ObjectLookup)
        {
            LinkRows.Clear();
            foreach (var row in ParseLinkRows(result.AfterState, "Links"))
            {
                LinkRows.Add(row);
            }
        }
        else if (SelectedMode == GpoInspectorMode.KeywordSearch)
        {
            KeywordMatches.Clear();
            if (result.AfterState?.TryGetValue("Matches", out var raw) == true && raw is JsonElement el && el.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in el.EnumerateArray())
                {
                    KeywordMatches.Add(new GpoKeywordMatchRow(
                        GetString(m, "GpoName"),
                        GetString(m, "GpoId"),
                        GetString(m, "Links"),
                        GetString(m, "MatchField")));
                }
            }
            else if (result.AfterState?.TryGetValue("Matches", out var listRaw) == true && listRaw is IEnumerable<object> objs)
            {
                foreach (var o in objs)
                {
                    if (o is IDictionary<string, object?> d)
                    {
                        KeywordMatches.Add(new GpoKeywordMatchRow(
                            GetDictStr(d, "GpoName"),
                            GetDictStr(d, "GpoId"),
                            GetDictStr(d, "Links"),
                            GetDictStr(d, "MatchField")));
                    }
                }
            }
        }
        else if (SelectedMode == GpoInspectorMode.SimulatedRsop)
        {
            RsopComputerLinks.Clear();
            RsopUserLinks.Clear();
            foreach (var row in ParseLinkRows(result.AfterState, "ComputerLinks"))
            {
                RsopComputerLinks.Add(row);
            }
            foreach (var row in ParseLinkRows(result.AfterState, "UserLinks"))
            {
                RsopUserLinks.Add(row);
            }
        }
    }

    private async Task ExportReportAsync(string format)
    {
        if (_gpoPlugin is null)
        {
            return;
        }

        var path = _fileDialogService.OpenRosterFile();
        // Use a deterministic save path in user Documents if dialog cancelled/unavailable in headless testing
        if (string.IsNullOrWhiteSpace(path))
        {
            var ext = format.Equals("HTML", StringComparison.OrdinalIgnoreCase) ? "html" : "csv";
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            path = System.IO.Path.Combine(docs, $"MCCES-GPO-Report-{DateTime.UtcNow:yyyyMMdd-HHmmss}.{ext}");
        }
        else
        {
            var ext = format.Equals("HTML", StringComparison.OrdinalIgnoreCase) ? ".html" : ".csv";
            path = System.IO.Path.ChangeExtension(path, ext);
        }

        var rows = SelectedMode switch
        {
            GpoInspectorMode.ObjectLookup => LinkRows.Select(r => (object)new Dictionary<string, object?>
            {
                ["GpoName"] = r.GpoName,
                ["LinkedAt"] = r.LinkedAt,
                ["Status"] = r.Status,
                ["Precedence"] = r.Precedence
            }).ToArray(),
            GpoInspectorMode.KeywordSearch => KeywordMatches.Select(m => (object)new Dictionary<string, object?>
            {
                ["GpoName"] = m.GpoName,
                ["LinkedAt"] = m.Links,
                ["Status"] = "Matched",
                ["Precedence"] = 0
            }).ToArray(),
            _ => RsopComputerLinks.Concat(RsopUserLinks).Select(r => (object)new Dictionary<string, object?>
            {
                ["GpoName"] = r.GpoName,
                ["LinkedAt"] = r.LinkedAt,
                ["Status"] = r.Status,
                ["Precedence"] = r.Precedence
            }).ToArray()
        };

        var ctx = BuildContext("ExportReport");
        var results = await _pluginService.InvokeActionAsync(
            _gpoPlugin,
            ctx,
            "ExportReport",
            [new Dictionary<string, object?> { ["OutputPath"] = path, ["Format"] = format, ["Rows"] = rows }],
            CombinedConfigEnvelope.Build(_securityConfig, _operationalConfig));

        foreach (var r in results)
        {
            _console.RecordStepResult(r);
            StatusSummary = r.Message;
        }
    }

    private JobContext BuildContext(string actionName) => new()
    {
        CorrelationId = _console.CorrelationId,
        OperatorSam = _sessionContext.OperatorSam,
        InitiatorUpn = _sessionContext.OperatorUpn,
        RdpSessionId = _sessionContext.RdpSessionId,
        MachineName = _sessionContext.MachineName,
        PinnedDcFqdn = _securityConfig.Environment.DomainControllers.FirstOrDefault() ?? string.Empty,
        WhatIf = true,
        ActionName = actionName
    };

    private static IReadOnlyList<GpoLinkRow> ParseLinkRows(IReadOnlyDictionary<string, object?>? state, string key)
    {
        var list = new List<GpoLinkRow>();
        if (state is null || !state.TryGetValue(key, out var raw) || raw is null)
        {
            return list;
        }

        if (raw is JsonElement el && el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
            {
                list.Add(new GpoLinkRow(
                    item.TryGetProperty("Precedence", out var p) && p.TryGetInt32(out var pi) ? pi : 0,
                    GetString(item, "GpoName"),
                    GetString(item, "GpoId"),
                    GetString(item, "LinkedAt"),
                    GetString(item, "Status"),
                    GetString(item, "WmiFilter"),
                    item.TryGetProperty("Enforced", out var e) && e.ValueKind == JsonValueKind.True,
                    item.TryGetProperty("Disabled", out var d) && d.ValueKind == JsonValueKind.True));
            }
        }
        else if (raw is IEnumerable<object> objs)
        {
            foreach (var obj in objs)
            {
                if (obj is IDictionary<string, object?> dict)
                {
                    list.Add(new GpoLinkRow(
                        dict.TryGetValue("Precedence", out var p) ? Convert.ToInt32(p) : 0,
                        GetDictStr(dict, "GpoName"),
                        GetDictStr(dict, "GpoId"),
                        GetDictStr(dict, "LinkedAt"),
                        GetDictStr(dict, "Status"),
                        GetDictStr(dict, "WmiFilter"),
                        dict.TryGetValue("Enforced", out var e) && Convert.ToBoolean(e),
                        dict.TryGetValue("Disabled", out var d) && Convert.ToBoolean(d)));
                }
            }
        }

        return list;
    }

    private static string GetString(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : v.ToString()) : string.Empty;

    private static string GetDictStr(IDictionary<string, object?> dict, string key)
        => dict.TryGetValue(key, out var v) && v is not null ? v.ToString() ?? string.Empty : string.Empty;
}
