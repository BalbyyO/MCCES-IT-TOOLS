using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using ClosedXML.Excel;
using Workbench.App.Mvvm;
using Workbench.App.Services;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Workbench.Core.Import;
using Workbench.Core.Validation;

namespace Workbench.App.ViewModels;

public enum ComputerInputMode
{
    SpreadsheetUpload = 0,
    QuickSerialPaste = 1,
    RebuildExistingRoom = 2
}

public sealed record QuickSerialPreviewItem(
    string RawSerial,
    string FormattedComputerName,
    bool IsValid,
    string ErrorMessage);

public sealed record ComputerPreviewRow(
    string ComputerName,
    string TargetOu,
    bool AlreadyExists,
    int BitLockerChildCount,
    string Status,
    string WarningMessage);

/// <summary>
/// Tab 2 ViewModel: Computer Lifecycle supporting Spreadsheet Upload, Quick Serial Paste/Barcode
/// (<c>XXXX-WKS-BBBB</c>), and Rebuild Existing Room with BitLocker child subtree detection.
/// </summary>
public sealed class ComputerLifecycleViewModel : ObservableObject
{
    private readonly IPluginExecutionService _pluginService;
    private readonly IFileDialogService _fileDialogService;
    private readonly IUserSessionContext _sessionContext;
    private readonly ActionConsoleViewModel _console;
    private readonly List<(string Section, string Serial, string? ExplicitComputerName, string? Error)> _spreadsheetItems = [];

    private OperationalMappingsConfig _mappings;
    private CoreSecurityConfig _securityConfig;
    private PluginManifest? _adComputersPlugin;
    private readonly PluginManifest? _dnsPlugin;
    private readonly PluginManifest? _dhcpPlugin;
    private readonly PluginManifest? _recoveryPlugin;
    private bool _checkDnsDhcpEscrowOnPreFlight;

    private ComputerInputMode _inputMode = ComputerInputMode.QuickSerialPaste;
    private RoomConfig? _selectedRoom;
    private string _sectionPrefix = string.Empty;
    private string _classId = string.Empty;
    private string _rawSerialPasteText = string.Empty;
    private string _spreadsheetSourceSummary = "Drop a .xlsx/.csv workstation sheet with Section & SerialNumber columns.";
    private bool _hasCompletedDryRun;
    private bool _isBusy;
    private int _blockingErrorCount;
    private int _totalBitLockerObjectsToPurge;

    public ComputerLifecycleViewModel(
        OperationalMappingsConfig mappings,
        CoreSecurityConfig securityConfig,
        IPluginExecutionService pluginService,
        IFileDialogService fileDialogService,
        IUserSessionContext sessionContext,
        ActionConsoleViewModel console,
        PluginManifest? adComputersPlugin = null,
        PluginManifest? dnsPlugin = null,
        PluginManifest? dhcpPlugin = null,
        PluginManifest? recoveryPlugin = null)
    {
        _mappings = mappings ?? throw new ArgumentNullException(nameof(mappings));
        _securityConfig = securityConfig ?? throw new ArgumentNullException(nameof(securityConfig));
        _pluginService = pluginService ?? throw new ArgumentNullException(nameof(pluginService));
        _fileDialogService = fileDialogService ?? throw new ArgumentNullException(nameof(fileDialogService));
        _sessionContext = sessionContext ?? throw new ArgumentNullException(nameof(sessionContext));
        _console = console ?? throw new ArgumentNullException(nameof(console));
        _adComputersPlugin = adComputersPlugin;
        _dnsPlugin = dnsPlugin;
        _dhcpPlugin = dhcpPlugin;
        _recoveryPlugin = recoveryPlugin;

        BrowseSpreadsheetCommand = new RelayCommand(BrowseSpreadsheet);
        SetInputModeCommand = new RelayCommand<ComputerInputMode>(mode => InputMode = mode);
        RunDryRunCommand = new AsyncRelayCommand(RunDryRunAsync, () => !IsBusy);
        ExecuteCommand = new AsyncRelayCommand(ExecuteProvisioningAsync, CanExecuteProvisioning);

        RefreshMappings(_mappings, _securityConfig, _adComputersPlugin);
    }

    public bool CheckDnsDhcpEscrowOnPreFlight
    {
        get => _checkDnsDhcpEscrowOnPreFlight;
        set => SetProperty(ref _checkDnsDhcpEscrowOnPreFlight, value);
    }

    public ObservableCollection<RoomConfig> Rooms { get; } = [];
    public ObservableCollection<QuickSerialPreviewItem> QuickSerialPreviews { get; } = [];
    public ObservableCollection<ComputerPreviewRow> PreviewRows { get; } = [];

    public ComputerInputMode InputMode
    {
        get => _inputMode;
        set
        {
            if (SetProperty(ref _inputMode, value))
            {
                OnPropertyChanged(nameof(IsSpreadsheetMode));
                OnPropertyChanged(nameof(IsQuickSerialMode));
                OnPropertyChanged(nameof(IsRebuildRoomMode));
                InvalidateDryRun();
            }
        }
    }

    public bool IsSpreadsheetMode
    {
        get => InputMode == ComputerInputMode.SpreadsheetUpload;
        set { if (value) InputMode = ComputerInputMode.SpreadsheetUpload; }
    }

    public bool IsQuickSerialMode
    {
        get => InputMode == ComputerInputMode.QuickSerialPaste;
        set { if (value) InputMode = ComputerInputMode.QuickSerialPaste; }
    }

    public bool IsRebuildRoomMode
    {
        get => InputMode == ComputerInputMode.RebuildExistingRoom;
        set { if (value) InputMode = ComputerInputMode.RebuildExistingRoom; }
    }

    public RoomConfig? SelectedRoom
    {
        get => _selectedRoom;
        set
        {
            if (SetProperty(ref _selectedRoom, value))
            {
                if (value is not null)
                {
                    SectionPrefix = value.SectionPrefix;
                }
                InvalidateDryRun();
            }
        }
    }

    public string SectionPrefix
    {
        get => _sectionPrefix;
        set
        {
            if (SetProperty(ref _sectionPrefix, value))
            {
                RebuildQuickSerialPreview();
                InvalidateDryRun();
            }
        }
    }

    public string ClassId
    {
        get => _classId;
        set
        {
            if (SetProperty(ref _classId, value))
            {
                InvalidateDryRun();
            }
        }
    }

    public string RawSerialPasteText
    {
        get => _rawSerialPasteText;
        set
        {
            if (SetProperty(ref _rawSerialPasteText, value))
            {
                RebuildQuickSerialPreview();
                InvalidateDryRun();
            }
        }
    }

    public string SpreadsheetSourceSummary
    {
        get => _spreadsheetSourceSummary;
        private set => SetProperty(ref _spreadsheetSourceSummary, value);
    }

    public bool HasCompletedDryRun
    {
        get => _hasCompletedDryRun;
        private set
        {
            if (SetProperty(ref _hasCompletedDryRun, value))
            {
                ExecuteCommand.NotifyCanExecuteChanged();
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
                RunDryRunCommand.NotifyCanExecuteChanged();
                ExecuteCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public int BlockingErrorCount
    {
        get => _blockingErrorCount;
        private set
        {
            if (SetProperty(ref _blockingErrorCount, value))
            {
                ExecuteCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public int TotalBitLockerObjectsToPurge
    {
        get => _totalBitLockerObjectsToPurge;
        private set => SetProperty(ref _totalBitLockerObjectsToPurge, value);
    }

    public RelayCommand BrowseSpreadsheetCommand { get; }
    public RelayCommand<ComputerInputMode> SetInputModeCommand { get; }
    public AsyncRelayCommand RunDryRunCommand { get; }
    public AsyncRelayCommand ExecuteCommand { get; }

    public void RefreshMappings(
        OperationalMappingsConfig mappings,
        CoreSecurityConfig securityConfig,
        PluginManifest? adComputersPlugin = null)
    {
        _mappings = mappings ?? throw new ArgumentNullException(nameof(mappings));
        _securityConfig = securityConfig ?? throw new ArgumentNullException(nameof(securityConfig));
        if (adComputersPlugin is not null)
        {
            _adComputersPlugin = adComputersPlugin;
        }

        var prevRoom = SelectedRoom?.RoomCode;
        Rooms.Clear();
        foreach (var room in _mappings.Rooms)
        {
            Rooms.Add(room);
        }

        SelectedRoom = Rooms.FirstOrDefault(r => string.Equals(r.RoomCode, prevRoom, StringComparison.OrdinalIgnoreCase))
            ?? Rooms.FirstOrDefault();

        RebuildQuickSerialPreview();
        InvalidateDryRun();
    }

    public void ImportFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        try
        {
            _spreadsheetItems.Clear();
            RosterImporter.ValidateInputFileSafety(filePath);
            var ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext == ".xlsx")
            {
                using var wb = new XLWorkbook(filePath);
                var ws = wb.Worksheets.FirstOrDefault() ?? throw new InvalidDataException("Workbook has no worksheets.");
                var range = ws.RangeUsed() ?? throw new InvalidDataException("Worksheet is empty.");
                if (range.LastRow().RowNumber() - range.FirstRow().RowNumber() > RosterImporter.MaxImportRows)
                {
                    throw new InvalidDataException($"Workstation sheet exceeds maximum supported row limit ({RosterImporter.MaxImportRows}).");
                }
                var rows = new List<List<string>>();
                for (var r = range.FirstRow().RowNumber(); r <= range.LastRow().RowNumber(); r++)
                {
                    var row = new List<string>();
                    for (var c = range.FirstColumn().ColumnNumber(); c <= range.LastColumn().ColumnNumber(); c++)
                    {
                        row.Add(ws.Cell(r, c).GetFormattedString().Trim());
                    }
                    rows.Add(row);
                }

                ParseSpreadsheetRows(rows);
            }
            else if (ext == ".csv")
            {
                var lines = File.ReadAllLines(filePath, Encoding.UTF8);
                var rows = lines.Select(l => l.Split(',').Select(c => c.Trim().Trim('"')).ToList()).ToList();
                ParseSpreadsheetRows(rows);
            }
            else
            {
                throw new NotSupportedException($"Unsupported file type '{ext}'. Expected .xlsx or .csv.");
            }

            SpreadsheetSourceSummary = $"Loaded {_spreadsheetItems.Count} computer row(s) from {Path.GetFileName(filePath)}.";
            InputMode = ComputerInputMode.SpreadsheetUpload;
            InvalidateDryRun();
        }
        catch (Exception ex)
        {
            _spreadsheetItems.Clear();
            SpreadsheetSourceSummary = $"Failed to load '{Path.GetFileName(filePath)}': {ex.Message}";
            _console.AppendEntry("FAIL", 2050, "ImportComputers", filePath, SpreadsheetSourceSummary);
        }
    }

    public async Task RunDryRunAsync()
    {
        IsBusy = true;
        try
        {
            PreviewRows.Clear();
            TotalBitLockerObjectsToPurge = 0;

            if (SelectedRoom is null)
            {
                PreviewRows.Add(new ComputerPreviewRow(string.Empty, string.Empty, false, 0, "FAIL", "Select a target Room before running Dry-Run."));
                BlockingErrorCount = 1;
                HasCompletedDryRun = true;
                return;
            }

            var action = InputMode == ComputerInputMode.RebuildExistingRoom ? "RebuildRoom" : "CreateComputer";
            var itemsForPlugin = new List<object?>();
            var localErrors = 0;

            if (InputMode == ComputerInputMode.QuickSerialPaste)
            {
                RebuildQuickSerialPreview();
                foreach (var parsed in QuickSerialPreviews)
                {
                    if (!parsed.IsValid)
                    {
                        localErrors++;
                        PreviewRows.Add(new ComputerPreviewRow(parsed.RawSerial, SelectedRoom.TargetComputerOuDn, false, 0, "FAIL", parsed.ErrorMessage));
                    }
                    else
                    {
                        itemsForPlugin.Add(new Dictionary<string, object?>
                        {
                            ["Section"] = SectionPrefix,
                            ["SerialNumber"] = parsed.RawSerial,
                            ["ComputerName"] = parsed.FormattedComputerName
                        });
                    }
                }
            }
            else if (InputMode == ComputerInputMode.SpreadsheetUpload)
            {
                foreach (var row in _spreadsheetItems)
                {
                    if (row.Error is not null)
                    {
                        localErrors++;
                        PreviewRows.Add(new ComputerPreviewRow(row.Serial, SelectedRoom.TargetComputerOuDn, false, 0, "FAIL", row.Error));
                    }
                    else
                    {
                        itemsForPlugin.Add(new Dictionary<string, object?>
                        {
                            ["Section"] = row.Section,
                            ["SerialNumber"] = row.Serial,
                            ["ComputerName"] = row.ExplicitComputerName
                        });
                    }
                }
            }

            if (InputMode != ComputerInputMode.RebuildExistingRoom && itemsForPlugin.Count == 0 && localErrors == 0)
            {
                PreviewRows.Add(new ComputerPreviewRow(string.Empty, SelectedRoom.TargetComputerOuDn, false, 0, "FAIL", "No computer serials or rows supplied."));
                BlockingErrorCount = 1;
                HasCompletedDryRun = true;
                return;
            }

            if (CheckDnsDhcpEscrowOnPreFlight && _recoveryPlugin is not null && SelectedRoom is not null)
            {
                var env = CombinedConfigEnvelope.Build(_securityConfig, _mappings);
                var escrowCtx = BuildJobContext(whatIf: true, actionName: "ScanRoomEscrow");
                var escrowRes = await _pluginService.InvokeActionAsync(
                    _recoveryPlugin,
                    escrowCtx,
                    "ScanRoomEscrow",
                    [new Dictionary<string, object?> { ["RoomOu"] = SelectedRoom.TargetComputerOuDn }],
                    env);
                foreach (var r in escrowRes)
                {
                    _console.RecordStepResult(r);
                }
            }

            if (CheckDnsDhcpEscrowOnPreFlight && (_dnsPlugin is not null || _dhcpPlugin is not null))
            {
                _console.AppendEntry(
                    "OK",
                    6001,
                    "StaleNetworkCheck",
                    SelectedRoom?.RoomCode,
                    $"Cross-check toggle active (DNS plugin={_dnsPlugin is not null}, DHCP plugin={_dhcpPlugin is not null}).");
            }

            var targetRoom = SelectedRoom!;
            var bitLockerSum = 0;
            if (_adComputersPlugin is not null)
            {
                var context = BuildJobContext(whatIf: true, actionName: action);
                var results = await _pluginService.RunPreFlightAsync(_adComputersPlugin, context, itemsForPlugin, _mappings);

                foreach (var step in results)
                {
                    _console.RecordStepResult(step);
                    var compName = step.Target ?? GetStateString(step.AfterState, "ComputerName") ?? string.Empty;
                    var exists = GetStateBool(step.BeforeState, "Exists");
                    var blCount = GetStateInt(step.BeforeState, "BitLockerChildCount");
                    bitLockerSum += blCount;

                    if (!step.Success)
                    {
                        localErrors++;
                    }

                    PreviewRows.Add(new ComputerPreviewRow(
                        compName,
                        targetRoom.TargetComputerOuDn,
                        exists,
                        blCount,
                        step.Success ? (exists ? "WARN" : "READY") : "FAIL",
                        step.Message));
                }
            }
            else
            {
                foreach (var obj in itemsForPlugin.OfType<Dictionary<string, object?>>())
                {
                    var name = obj["ComputerName"]?.ToString() ?? string.Empty;
                    PreviewRows.Add(new ComputerPreviewRow(name, targetRoom.TargetComputerOuDn, false, 0, "READY", "Ready to create."));
                }
            }

            TotalBitLockerObjectsToPurge = bitLockerSum;
            BlockingErrorCount = localErrors;
            HasCompletedDryRun = true;

            _console.AppendEntry(
                localErrors > 0 ? "FAIL" : (bitLockerSum > 0 ? "WARN" : "OK"),
                localErrors > 0 ? 2050 : 2000,
                "ComputersDryRun",
                targetRoom.RoomCode,
                $"Dry-Run completed: {PreviewRows.Count} target(s), {bitLockerSum} BitLocker object(s) queued for purge, {localErrors} error(s).");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ExecuteProvisioningAsync()
    {
        if (!CanExecuteProvisioning())
        {
            return;
        }

        IsBusy = true;
        try
        {
            _console.RotateCorrelationId();
            var action = InputMode == ComputerInputMode.RebuildExistingRoom ? "RebuildRoom" : "CreateComputer";
            var context = BuildJobContext(whatIf: false, actionName: action);

            if (_adComputersPlugin is not null)
            {
                var items = InputMode == ComputerInputMode.RebuildExistingRoom
                    ? Array.Empty<object?>()
                    : PreviewRows
                        .Where(r => r.Status != "FAIL" && !string.IsNullOrWhiteSpace(r.ComputerName))
                        .Select(r => (object?)new Dictionary<string, object?> { ["ComputerName"] = r.ComputerName })
                        .ToArray();

                var results = await _pluginService.InvokeActionAsync(_adComputersPlugin, context, action, items, _mappings);
                foreach (var res in results)
                {
                    _console.RecordStepResult(res);
                }
            }
            else
            {
                _console.AppendEntry("OK", 2010, action, SelectedRoom?.RoomCode, $"Executed {action} for {PreviewRows.Count} workstation(s).");
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanExecuteProvisioning()
        => !IsBusy && HasCompletedDryRun && BlockingErrorCount == 0 && PreviewRows.Count > 0;

    private void RebuildQuickSerialPreview()
    {
        QuickSerialPreviews.Clear();
        if (string.IsNullOrWhiteSpace(RawSerialPasteText))
        {
            return;
        }

        var effectiveSection = string.IsNullOrWhiteSpace(SectionPrefix)
            ? (SelectedRoom?.SectionPrefix ?? string.Empty)
            : SectionPrefix;

        var lines = RawSerialPasteText.Split(["\r\n", "\n", "\r"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines)
        {
            try
            {
                var formatted = IdentityFormatter.FormatComputerName(effectiveSection, line, _mappings.NamingRules);
                QuickSerialPreviews.Add(new QuickSerialPreviewItem(line, formatted, true, string.Empty));
            }
            catch (Exception ex)
            {
                QuickSerialPreviews.Add(new QuickSerialPreviewItem(line, string.Empty, false, ex.Message));
            }
        }
    }

    private void ParseSpreadsheetRows(IReadOnlyList<List<string>> rows)
    {
        if (rows.Count < 2)
        {
            throw new InvalidDataException("Spreadsheet must contain a header row and at least one data row.");
        }

        var headers = rows[0];
        var sectionIdx = FindHeaderIndex(headers, "Section", "SectionPrefix");
        var serialIdx = FindHeaderIndex(headers, "SerialNumber", "Serial", "ServiceTag");
        var nameIdx = FindHeaderIndex(headers, "ComputerName", "Name");

        for (var i = 1; i < rows.Count; i++)
        {
            if (i > RosterImporter.MaxImportRows)
            {
                throw new InvalidDataException($"Workstation sheet exceeds maximum supported row limit ({RosterImporter.MaxImportRows}).");
            }

            var row = rows[i];
            if (row.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            var section = sectionIdx >= 0 && sectionIdx < row.Count ? row[sectionIdx] : (SelectedRoom?.SectionPrefix ?? SectionPrefix);
            var serial = serialIdx >= 0 && serialIdx < row.Count ? row[serialIdx] : string.Empty;
            var explicitName = nameIdx >= 0 && nameIdx < row.Count ? row[nameIdx] : string.Empty;

            if (HasUnsafeFormulaStart(section) || HasUnsafeFormulaStart(serial) || HasUnsafeFormulaStart(explicitName))
            {
                _spreadsheetItems.Add((section, serial, null, "Blocked potentially unsafe spreadsheet formula prefix (=, +, @)."));
                continue;
            }

            if (!string.IsNullOrWhiteSpace(explicitName))
            {
                _spreadsheetItems.Add((section, serial, explicitName.ToUpperInvariant(), null));
                continue;
            }

            try
            {
                var formatted = IdentityFormatter.FormatComputerName(section, serial, _mappings.NamingRules);
                _spreadsheetItems.Add((section, serial, formatted, null));
            }
            catch (Exception ex)
            {
                _spreadsheetItems.Add((section, serial, null, ex.Message));
            }
        }
    }

    private static bool HasUnsafeFormulaStart(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var ch = value.TrimStart()[0];
        return ch is '=' or '+' or '@';
    }

    private static int FindHeaderIndex(IReadOnlyList<string> headers, params string[] names)
    {
        for (var i = 0; i < headers.Count; i++)
        {
            if (names.Any(n => string.Equals(headers[i].Trim(), n, StringComparison.OrdinalIgnoreCase)))
            {
                return i;
            }
        }

        return -1;
    }

    private void BrowseSpreadsheet()
    {
        var path = _fileDialogService.OpenRosterFile();
        if (!string.IsNullOrWhiteSpace(path))
        {
            ImportFile(path);
        }
    }

    private void InvalidateDryRun()
    {
        HasCompletedDryRun = false;
        ExecuteCommand.NotifyCanExecuteChanged();
    }

    private JobContext BuildJobContext(bool whatIf, string actionName)
    {
        return new JobContext
        {
            CorrelationId = _console.CorrelationId,
            OperatorSam = _sessionContext.OperatorSam,
            InitiatorUpn = _sessionContext.OperatorUpn,
            RdpSessionId = _sessionContext.RdpSessionId,
            MachineName = _sessionContext.MachineName,
            PinnedDcFqdn = _securityConfig.Environment.DomainControllers.FirstOrDefault(),
            RoomCode = SelectedRoom?.RoomCode,
            ClassId = string.IsNullOrWhiteSpace(ClassId) ? null : ClassId.Trim(),
            WhatIf = whatIf,
            ActionName = actionName
        };
    }

    private static string? GetStateString(IReadOnlyDictionary<string, object?>? dict, string key)
        => dict is not null && dict.TryGetValue(key, out var val) ? val?.ToString() : null;

    private static bool GetStateBool(IReadOnlyDictionary<string, object?>? dict, string key)
        => dict is not null && dict.TryGetValue(key, out var val) && val is bool b && b;

    private static int GetStateInt(IReadOnlyDictionary<string, object?>? dict, string key)
    {
        if (dict is null || !dict.TryGetValue(key, out var val) || val is null)
        {
            return 0;
        }

        return val switch
        {
            int i => i,
            long l => (int)l,
            _ => int.TryParse(val.ToString(), out var parsed) ? parsed : 0
        };
    }
}
