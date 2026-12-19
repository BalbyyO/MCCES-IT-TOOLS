using System.Collections.ObjectModel;
using System.IO;
using Workbench.App.Mvvm;
using Workbench.App.Services;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Workbench.Core.Import;
using Workbench.Core.Orchestration;
using Workbench.Core.Topology;
using Workbench.Core.Validation;

namespace Workbench.App.ViewModels;

public sealed record UserProvisionPreviewRow(
    int RowNumber,
    string Edipi,
    string FirstName,
    string LastName,
    string Rank,
    PersonnelComponent Component,
    string ResolvedUpn,
    string SamAccountName,
    bool HasSamCollision,
    string DisplayName,
    string TargetOu,
    string RowStatus,
    string ValidationErrors)
{
    public bool HasErrors => !string.IsNullOrWhiteSpace(ValidationErrors);
}

/// <summary>
/// Tab 1 ViewModel: Bulk Class Provisioning (Users) with XLSX/CSV upload, Excel TSV paste,
/// dynamic Course/Room bindings, service checkboxes, and mandatory Dry-Run execution gate.
/// </summary>
public sealed class BulkUsersViewModel : ObservableObject
{
    private readonly IPluginExecutionService _pluginService;
    private readonly IFileDialogService _fileDialogService;
    private readonly IUserSessionContext _sessionContext;
    private readonly ActionConsoleViewModel _console;
    private readonly RosterImporter _rosterImporter = new();
    private readonly List<RosterEntry> _loadedEntries = [];
    private readonly List<UserProvisionPreviewRow> _importErrors = [];

    private OperationalMappingsConfig _mappings;
    private CoreSecurityConfig _securityConfig;
    private PluginManifest? _adUsersPlugin;
    private ClassTeardownOrchestrator? _teardownOrchestrator;
    private ClassTeardownPlugins _teardownPlugins = new();
    private readonly IAdTopologyService? _topologyService;

    private CourseConfig? _selectedCourse;
    private AdChildOuItem? _selectedChildOu;
    private string _newSubOuName = string.Empty;
    private string _subOuStatusMessage = string.Empty;
    private RoomConfig? _selectedRoom;
    private string _classId = string.Empty;
    private string _pastedRosterText = string.Empty;
    private string _sourceSummary = "Drop a .xlsx/.csv roster or paste rows from Excel.";
    private bool _provisionAdUser = true;
    private bool _provisionExchangeMailbox = true;
    private bool _provisionCiscoJabberCsf = true;
    private bool _hasCompletedDryRun;
    private bool _hasCompletedTeardownDryRun;
    private bool _isBusy;
    private int _blockingErrorCount;
    private int _collisionCount;

    public BulkUsersViewModel(
        OperationalMappingsConfig mappings,
        CoreSecurityConfig securityConfig,
        IPluginExecutionService pluginService,
        IFileDialogService fileDialogService,
        IUserSessionContext sessionContext,
        ActionConsoleViewModel console,
        PluginManifest? adUsersPlugin = null,
        ClassTeardownOrchestrator? teardownOrchestrator = null,
        ClassTeardownPlugins? teardownPlugins = null,
        IAdTopologyService? topologyService = null)
    {
        _mappings = mappings ?? throw new ArgumentNullException(nameof(mappings));
        _securityConfig = securityConfig ?? throw new ArgumentNullException(nameof(securityConfig));
        _pluginService = pluginService ?? throw new ArgumentNullException(nameof(pluginService));
        _fileDialogService = fileDialogService ?? throw new ArgumentNullException(nameof(fileDialogService));
        _sessionContext = sessionContext ?? throw new ArgumentNullException(nameof(sessionContext));
        _console = console ?? throw new ArgumentNullException(nameof(console));
        _adUsersPlugin = adUsersPlugin;
        _teardownOrchestrator = teardownOrchestrator;
        _teardownPlugins = teardownPlugins ?? new ClassTeardownPlugins(AdUsersPlugin: adUsersPlugin);
        _topologyService = topologyService;

        BrowseRosterFileCommand = new RelayCommand(BrowseAndImportRoster);
        ParsePastedRosterCommand = new RelayCommand(ParsePastedRoster);
        ClearRosterCommand = new RelayCommand(ClearRoster);
        RefreshChildOusCommand = new AsyncRelayCommand(RefreshChildOusAsync, () => !IsBusy && SelectedCourse is not null);
        CreateSubOuCommand = new AsyncRelayCommand(CreateSubOuAsync, () => !IsBusy && CanCreateSubOu && SelectedCourse is not null && !string.IsNullOrWhiteSpace(NewSubOuName));
        RunDryRunCommand = new AsyncRelayCommand(RunDryRunAsync, () => !IsBusy && (_loadedEntries.Count > 0 || _importErrors.Count > 0));
        ExecuteCommand = new AsyncRelayCommand(ExecuteProvisioningAsync, CanExecuteProvisioning);
        TeardownDryRunCommand = new AsyncRelayCommand(RunTeardownDryRunAsync, () => !IsBusy && _loadedEntries.Count > 0);
        ExecuteTeardownCommand = new AsyncRelayCommand(ExecuteTeardownAsync, CanExecuteTeardown);

        RefreshMappings(_mappings, _securityConfig, _adUsersPlugin);
    }

    public ObservableCollection<CourseConfig> Courses { get; } = [];
    public ObservableCollection<AdChildOuItem> ChildOuOptions { get; } = [];
    public ObservableCollection<string> CourseSecurityGroupChips { get; } = [];
    public ObservableCollection<RoomConfig> Rooms { get; } = [];
    public ObservableCollection<UserProvisionPreviewRow> PreviewRows { get; } = [];

    public bool CanCreateSubOu => _sessionContext.IsMemberOfAnyGroup(
        _securityConfig.Rbac.Matrix.CreateSubOu.Count > 0
            ? _securityConfig.Rbac.Matrix.CreateSubOu
            : _securityConfig.Rbac.LeadAdminGroups);

    public string EffectiveTargetOuDn =>
        !string.IsNullOrWhiteSpace(SelectedChildOu?.DistinguishedName)
            ? SelectedChildOu.DistinguishedName
            : SelectedCourse?.TargetUserOuDn ?? string.Empty;

    public CourseConfig? SelectedCourse
    {
        get => _selectedCourse;
        set
        {
            if (SetProperty(ref _selectedCourse, value))
            {
                RebuildCourseDefaults();
                RefreshChildOusCommand.NotifyCanExecuteChanged();
                CreateSubOuCommand.NotifyCanExecuteChanged();
                InvalidateDryRun();
            }
        }
    }

    public AdChildOuItem? SelectedChildOu
    {
        get => _selectedChildOu;
        set
        {
            if (SetProperty(ref _selectedChildOu, value))
            {
                OnPropertyChanged(nameof(EffectiveTargetOuDn));
                InvalidateDryRun();
            }
        }
    }

    public string NewSubOuName
    {
        get => _newSubOuName;
        set
        {
            if (SetProperty(ref _newSubOuName, value))
            {
                CreateSubOuCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string SubOuStatusMessage
    {
        get => _subOuStatusMessage;
        private set => SetProperty(ref _subOuStatusMessage, value);
    }

    public RoomConfig? SelectedRoom
    {
        get => _selectedRoom;
        set
        {
            if (SetProperty(ref _selectedRoom, value))
            {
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

    public string PastedRosterText
    {
        get => _pastedRosterText;
        set => SetProperty(ref _pastedRosterText, value);
    }

    public string SourceSummary
    {
        get => _sourceSummary;
        private set => SetProperty(ref _sourceSummary, value);
    }

    public bool ProvisionAdUser
    {
        get => _provisionAdUser;
        set
        {
            if (SetProperty(ref _provisionAdUser, value))
            {
                InvalidateDryRun();
            }
        }
    }

    public bool ProvisionExchangeMailbox
    {
        get => _provisionExchangeMailbox;
        set
        {
            if (SetProperty(ref _provisionExchangeMailbox, value))
            {
                InvalidateDryRun();
            }
        }
    }

    public bool ProvisionCiscoJabberCsf
    {
        get => _provisionCiscoJabberCsf;
        set
        {
            if (SetProperty(ref _provisionCiscoJabberCsf, value))
            {
                InvalidateDryRun();
            }
        }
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
                TeardownDryRunCommand.NotifyCanExecuteChanged();
                ExecuteTeardownCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool HasCompletedTeardownDryRun
    {
        get => _hasCompletedTeardownDryRun;
        private set
        {
            if (SetProperty(ref _hasCompletedTeardownDryRun, value))
            {
                ExecuteTeardownCommand.NotifyCanExecuteChanged();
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

    public int CollisionCount
    {
        get => _collisionCount;
        private set => SetProperty(ref _collisionCount, value);
    }

    public RelayCommand BrowseRosterFileCommand { get; }
    public RelayCommand ParsePastedRosterCommand { get; }
    public RelayCommand ClearRosterCommand { get; }
    public AsyncRelayCommand RefreshChildOusCommand { get; }
    public AsyncRelayCommand CreateSubOuCommand { get; }
    public AsyncRelayCommand RunDryRunCommand { get; }
    public AsyncRelayCommand ExecuteCommand { get; }
    public AsyncRelayCommand TeardownDryRunCommand { get; }
    public AsyncRelayCommand ExecuteTeardownCommand { get; }

    public async Task RefreshChildOusAsync()
    {
        if (SelectedCourse is null || string.IsNullOrWhiteSpace(SelectedCourse.TargetUserOuDn))
        {
            return;
        }

        if (_topologyService is null)
        {
            SubOuStatusMessage = "Live AD Topology service unavailable.";
            return;
        }

        try
        {
            var dc = _securityConfig.Environment.DomainControllers.FirstOrDefault();
            var children = await _topologyService.GetChildOusAsync(SelectedCourse.TargetUserOuDn, dc);
            ChildOuOptions.Clear();
            ChildOuOptions.Add(new AdChildOuItem("(Parent OU Root)", "(Parent OU Root)", SelectedCourse.TargetUserOuDn, SelectedCourse.TargetUserOuGuid));
            foreach (var child in children)
            {
                ChildOuOptions.Add(child);
            }

            SelectedChildOu = ChildOuOptions.FirstOrDefault();
            SubOuStatusMessage = $"Discovered {children.Count} nested child OU(s).";
        }
        catch (Exception ex)
        {
            SubOuStatusMessage = $"Child OU discovery failed: {ex.Message}";
            _console.AppendEntry("WARN", 2050, "DiscoverChildOus", SelectedCourse.CourseCode, SubOuStatusMessage);
        }
    }

    public async Task CreateSubOuAsync()
    {
        if (!CanCreateSubOu || SelectedCourse is null || _topologyService is null || string.IsNullOrWhiteSpace(NewSubOuName))
        {
            return;
        }

        try
        {
            var parentDn = EffectiveTargetOuDn;
            var dc = _securityConfig.Environment.DomainControllers.FirstOrDefault();
            var created = await _topologyService.CreateSubOuAsync(parentDn, NewSubOuName.Trim(), dc, CanCreateSubOu, _sessionContext.OperatorSam);
            var item = new AdChildOuItem(created.DisplayName ?? NewSubOuName.Trim(), NewSubOuName.Trim(), created.DistinguishedName, created.ObjectGuid);
            ChildOuOptions.Add(item);
            SelectedChildOu = item;
            SubOuStatusMessage = $"Created sub-OU '{created.DistinguishedName}'.";
            _console.AppendEntry("OK", 2001, "CreateSubOu", item.Name, SubOuStatusMessage);
            NewSubOuName = string.Empty;
        }
        catch (Exception ex)
        {
            SubOuStatusMessage = $"Create Sub-OU failed: {ex.Message}";
            _console.AppendEntry("FAIL", 2050, "CreateSubOu", NewSubOuName, SubOuStatusMessage);
        }
    }

    private void RebuildCourseDefaults()
    {
        ChildOuOptions.Clear();
        CourseSecurityGroupChips.Clear();
        if (SelectedCourse is not null)
        {
            ChildOuOptions.Add(new AdChildOuItem("(Parent OU Root)", "(Parent OU Root)", SelectedCourse.TargetUserOuDn, SelectedCourse.TargetUserOuGuid));
            foreach (var g in SelectedCourse.DefaultSecurityGroups)
            {
                CourseSecurityGroupChips.Add(g);
            }
        }
        SelectedChildOu = ChildOuOptions.FirstOrDefault();
        OnPropertyChanged(nameof(EffectiveTargetOuDn));
        OnPropertyChanged(nameof(CanCreateSubOu));
    }

    public void RefreshMappings(
        OperationalMappingsConfig mappings,
        CoreSecurityConfig securityConfig,
        PluginManifest? adUsersPlugin = null)
    {
        _mappings = mappings ?? throw new ArgumentNullException(nameof(mappings));
        _securityConfig = securityConfig ?? throw new ArgumentNullException(nameof(securityConfig));
        if (adUsersPlugin is not null)
        {
            _adUsersPlugin = adUsersPlugin;
        }

        var prevCourseCode = SelectedCourse?.CourseCode;
        var prevRoomCode = SelectedRoom?.RoomCode;

        Courses.Clear();
        foreach (var course in _mappings.Courses)
        {
            Courses.Add(course);
        }

        Rooms.Clear();
        foreach (var room in _mappings.Rooms)
        {
            Rooms.Add(room);
        }

        SelectedCourse = Courses.FirstOrDefault(c => string.Equals(c.CourseCode, prevCourseCode, StringComparison.OrdinalIgnoreCase))
            ?? Courses.FirstOrDefault();
        SelectedRoom = Rooms.FirstOrDefault(r => string.Equals(r.RoomCode, prevRoomCode, StringComparison.OrdinalIgnoreCase))
            ?? Rooms.FirstOrDefault();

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
            var result = _rosterImporter.ImportFile(filePath);
            ApplyImportResult(result, $"File: {Path.GetFileName(filePath)}");
        }
        catch (Exception ex)
        {
            ClearRoster();
            SourceSummary = $"Failed to import '{Path.GetFileName(filePath)}': {ex.Message}";
            _console.AppendEntry("FAIL", 2050, "ImportRoster", filePath, SourceSummary);
        }
    }

    public void ParsePastedRoster()
    {
        if (string.IsNullOrWhiteSpace(PastedRosterText))
        {
            return;
        }

        var normalizedCsv = NormalizePastedGridToCsv(PastedRosterText);
        var result = _rosterImporter.ImportCsvContent(normalizedCsv);
        ApplyImportResult(result, "Pasted Excel Grid");
    }

    public void ClearRoster()
    {
        _loadedEntries.Clear();
        _importErrors.Clear();
        PreviewRows.Clear();
        BlockingErrorCount = 0;
        CollisionCount = 0;
        SourceSummary = "Drop a .xlsx/.csv roster or paste rows from Excel.";
        InvalidateDryRun();
        RunDryRunCommand.NotifyCanExecuteChanged();
    }

    public async Task RunDryRunAsync()
    {
        IsBusy = true;
        try
        {
            PreviewRows.Clear();
            var reservedSams = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var targetOu = EffectiveTargetOuDn;
            var errors = 0;
            var collisions = 0;

            foreach (var errRow in _importErrors)
            {
                PreviewRows.Add(errRow);
                errors++;
            }

            if (SelectedCourse is null || string.IsNullOrWhiteSpace(targetOu))
            {
                PreviewRows.Add(new UserProvisionPreviewRow(
                    0, string.Empty, string.Empty, string.Empty, string.Empty, PersonnelComponent.Active,
                    string.Empty, string.Empty, false, string.Empty, string.Empty,
                    "FAIL", "Select a valid Course with a configured Target User OU before executing."));
                errors++;
            }

            if (_loadedEntries.Count > 0 && SelectedCourse is not null)
            {
                if (_adUsersPlugin is not null)
                {
                    var context = BuildJobContext(whatIf: true, actionName: "CreateUser");
                    var pluginItems = _loadedEntries.Select(e => (object?)new Dictionary<string, object?>
                    {
                        ["Edipi"] = e.Edipi,
                        ["FirstName"] = e.FirstName,
                        ["LastName"] = e.LastName,
                        ["Rank"] = e.Rank,
                        ["Component"] = e.Component.ToString(),
                        ["CourseCode"] = SelectedCourse.CourseCode,
                        ["OrganizationalUnit"] = targetOu
                    }).ToList();

                    var stepResults = await _pluginService.RunPreFlightAsync(_adUsersPlugin, context, pluginItems, _mappings);
                    for (var i = 0; i < _loadedEntries.Count; i++)
                    {
                        var entry = _loadedEntries[i];
                        var step = i < stepResults.Count ? stepResults[i] : null;

                        if (step is not null)
                        {
                            _console.RecordStepResult(step);
                            var upn = GetStateString(step.AfterState, "UserPrincipalName")
                                      ?? IdentityFormatter.FormatUpn(entry.Edipi, entry.Component, _mappings.NamingRules);
                            var sam = GetStateString(step.AfterState, "SamAccountName")
                                      ?? IdentityFormatter.FormatSamAccountName(entry.FirstName, entry.LastName, reservedSams, _mappings.NamingRules);
                            var display = GetStateString(step.AfterState, "DisplayName")
                                          ?? IdentityFormatter.FormatDisplayName(entry.LastName, entry.Rank, entry.FirstName);
                            var ou = GetStateString(step.AfterState, "OrganizationalUnit") ?? targetOu;
                            var samCollision = GetStateBool(step.AfterState, "SamCollisionIncremented") || step.EventId == 2002;
                            reservedSams.Add(sam);

                            if (!step.Success)
                            {
                                errors++;
                            }

                            if (samCollision)
                            {
                                collisions++;
                            }

                            PreviewRows.Add(new UserProvisionPreviewRow(
                                entry.RowNumber,
                                entry.Edipi,
                                entry.FirstName,
                                entry.LastName,
                                entry.Rank,
                                entry.Component,
                                upn,
                                sam,
                                samCollision,
                                display,
                                ou,
                                step.Success ? (samCollision ? "WARN" : "READY") : "FAIL",
                                step.Success ? string.Empty : step.Message));
                        }
                        else
                        {
                            errors++;
                            PreviewRows.Add(new UserProvisionPreviewRow(
                                entry.RowNumber, entry.Edipi, entry.FirstName, entry.LastName, entry.Rank, entry.Component,
                                string.Empty, string.Empty, false, string.Empty, targetOu,
                                "FAIL", "Plugin pre-flight did not return a result for this row."));
                        }
                    }
                }
                else
                {
                    foreach (var entry in _loadedEntries)
                    {
                        var upn = IdentityFormatter.FormatUpn(entry.Edipi, entry.Component, _mappings.NamingRules);
                        var baseSam = IdentityFormatter.FormatSamAccountName(entry.FirstName, entry.LastName, (Func<string, bool>?)null, _mappings.NamingRules);
                        var sam = IdentityFormatter.FormatSamAccountName(entry.FirstName, entry.LastName, reservedSams, _mappings.NamingRules);
                        var samCollision = !string.Equals(baseSam, sam, StringComparison.OrdinalIgnoreCase);
                        reservedSams.Add(sam);
                        var display = IdentityFormatter.FormatDisplayName(entry.LastName, entry.Rank, entry.FirstName);

                        if (samCollision)
                        {
                            collisions++;
                        }

                        PreviewRows.Add(new UserProvisionPreviewRow(
                            entry.RowNumber,
                            entry.Edipi,
                            entry.FirstName,
                            entry.LastName,
                            entry.Rank,
                            entry.Component,
                            upn,
                            sam,
                            samCollision,
                            display,
                            targetOu,
                            samCollision ? "WARN" : "READY",
                            string.Empty));
                    }
                }
            }

            BlockingErrorCount = errors;
            CollisionCount = collisions;
            HasCompletedDryRun = true;

            _console.AppendEntry(
                errors > 0 ? "FAIL" : (collisions > 0 ? "WARN" : "OK"),
                errors > 0 ? 2050 : 2000,
                "BulkUsersDryRun",
                SelectedCourse?.CourseCode,
                $"Dry-Run completed: {PreviewRows.Count} row(s), {errors} blocking error(s), {collisions} SAM collision increment(s).");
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
            var context = BuildJobContext(whatIf: false, actionName: "CreateUser");

            if (_adUsersPlugin is not null && ProvisionAdUser)
            {
                var pluginItems = _loadedEntries.Select(e => (object?)new Dictionary<string, object?>
                {
                    ["Edipi"] = e.Edipi,
                    ["FirstName"] = e.FirstName,
                    ["LastName"] = e.LastName,
                    ["Rank"] = e.Rank,
                    ["Component"] = e.Component.ToString(),
                    ["CourseCode"] = SelectedCourse?.CourseCode,
                    ["OrganizationalUnit"] = EffectiveTargetOuDn,
                    ["RoomCode"] = SelectedRoom?.RoomCode,
                    ["ProvisionExchangeMailbox"] = ProvisionExchangeMailbox,
                    ["ProvisionCiscoJabberCsf"] = ProvisionCiscoJabberCsf
                }).ToList();

                var results = await _pluginService.InvokeActionAsync(_adUsersPlugin, context, "CreateUser", pluginItems, _mappings);
                foreach (var res in results)
                {
                    _console.RecordStepResult(res);
                }
            }
            else
            {
                _console.AppendEntry(
                    "OK",
                    2001,
                    "CreateUser",
                    SelectedCourse?.CourseCode,
                    $"Provisioning request queued for {_loadedEntries.Count} user(s) (AD={ProvisionAdUser}, Exchange={ProvisionExchangeMailbox}, Jabber={ProvisionCiscoJabberCsf}).");
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanExecuteProvisioning()
        => !IsBusy && HasCompletedDryRun && BlockingErrorCount == 0 && _loadedEntries.Count > 0 && PreviewRows.Count > 0;

    private bool CanExecuteTeardown()
        => !IsBusy && HasCompletedTeardownDryRun && _loadedEntries.Count > 0 && _teardownOrchestrator is not null;

    public async Task RunTeardownDryRunAsync()
    {
        if (_teardownOrchestrator is null || _loadedEntries.Count == 0)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var req = BuildTeardownRequest();
            var result = await _teardownOrchestrator.RunDryRunAsync(req, _securityConfig, _mappings, _teardownPlugins);
            foreach (var step in result.StepResults)
            {
                _console.RecordStepResult(step);
            }

            HasCompletedTeardownDryRun = result.Success;
            _console.AppendEntry(
                result.Success ? "OK" : "FAIL",
                result.Success ? 2000 : 2050,
                "ClassTeardownDryRun",
                SelectedCourse?.CourseCode ?? SelectedRoom?.RoomCode,
                $"Class Teardown Dry-Run across [{string.Join(" -> ", result.ExecutedStages)}]: {(result.Success ? "READY" : "FAILED")}.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ExecuteTeardownAsync()
    {
        if (!CanExecuteTeardown() || _teardownOrchestrator is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            _console.RotateCorrelationId();
            var req = BuildTeardownRequest();
            var result = await _teardownOrchestrator.ExecuteAsync(req, _securityConfig, _mappings, _teardownPlugins);
            foreach (var step in result.StepResults)
            {
                _console.RecordStepResult(step);
            }

            _console.AppendEntry(
                result.Success ? "OK" : "FAIL",
                result.Success ? 2003 : 2050,
                "ClassTeardownExecute",
                SelectedCourse?.CourseCode ?? SelectedRoom?.RoomCode,
                $"Class Teardown executed [{string.Join(" -> ", result.ExecutedStages)}]: {result.StepResults.Count} step(s).");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private ClassTeardownRequest BuildTeardownRequest()
    {
        var reservedSams = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var users = _loadedEntries.Select(e =>
        {
            var upn = IdentityFormatter.FormatUpn(e.Edipi, e.Component, _mappings.NamingRules);
            var sam = IdentityFormatter.FormatSamAccountName(e.FirstName, e.LastName, reservedSams, _mappings.NamingRules);
            reservedSams.Add(sam);
            return new TeardownUserTarget(sam, upn, CourseCode: SelectedCourse?.CourseCode ?? e.CourseCode);
        }).ToList();

        return new ClassTeardownRequest(
            _console.CorrelationId,
            _sessionContext.OperatorSam,
            _sessionContext.OperatorUpn,
            _sessionContext.RdpSessionId,
            _sessionContext.MachineName,
            _securityConfig.Environment.DomainControllers.FirstOrDefault(),
            SelectedCourse?.CourseCode,
            SelectedRoom?.RoomCode,
            string.IsNullOrWhiteSpace(ClassId) ? null : ClassId.Trim(),
            users,
            RebuildRoomComputers: false);
    }

    private void BrowseAndImportRoster()
    {
        var path = _fileDialogService.OpenRosterFile();
        if (!string.IsNullOrWhiteSpace(path))
        {
            ImportFile(path);
        }
    }

    private void ApplyImportResult(RosterImportResult result, string sourceLabel)
    {
        _loadedEntries.Clear();
        _importErrors.Clear();
        PreviewRows.Clear();

        _loadedEntries.AddRange(result.ValidRows);

        var groupedErrors = result.Diagnostics
            .Where(d => d.Severity == RosterDiagnosticSeverity.Error)
            .GroupBy(d => d.RowNumber);

        foreach (var group in groupedErrors)
        {
            var errMsg = string.Join("; ", group.Select(d => $"{d.ColumnName}: {d.Message}"));
            _importErrors.Add(new UserProvisionPreviewRow(
                group.Key,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                PersonnelComponent.Active,
                string.Empty,
                string.Empty,
                false,
                string.Empty,
                SelectedCourse?.TargetUserOuDn ?? string.Empty,
                "FAIL",
                errMsg));
        }

        // Populate immediate unverified preview before Dry-Run
        foreach (var err in _importErrors)
        {
            PreviewRows.Add(err);
        }

        foreach (var entry in _loadedEntries)
        {
            PreviewRows.Add(new UserProvisionPreviewRow(
                entry.RowNumber,
                entry.Edipi,
                entry.FirstName,
                entry.LastName,
                entry.Rank,
                entry.Component,
                IdentityFormatter.FormatUpn(entry.Edipi, entry.Component, _mappings.NamingRules),
                IdentityFormatter.FormatSamAccountName(entry.FirstName, entry.LastName, (Func<string, bool>?)null, _mappings.NamingRules),
                false,
                IdentityFormatter.FormatDisplayName(entry.LastName, entry.Rank, entry.FirstName),
                SelectedCourse?.TargetUserOuDn ?? string.Empty,
                "PENDING DRY-RUN",
                string.Empty));
        }

        BlockingErrorCount = _importErrors.Count;
        CollisionCount = 0;
        SourceSummary = $"{sourceLabel}: {_loadedEntries.Count} valid row(s), {_importErrors.Count} invalid row(s). Run Dry-Run to validate AD collisions.";
        InvalidateDryRun();
        RunDryRunCommand.NotifyCanExecuteChanged();
    }

    private void InvalidateDryRun()
    {
        HasCompletedDryRun = false;
        HasCompletedTeardownDryRun = false;
        ExecuteCommand.NotifyCanExecuteChanged();
        TeardownDryRunCommand.NotifyCanExecuteChanged();
        ExecuteTeardownCommand.NotifyCanExecuteChanged();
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
            CourseCode = SelectedCourse?.CourseCode,
            RoomCode = SelectedRoom?.RoomCode,
            ClassId = string.IsNullOrWhiteSpace(ClassId) ? null : ClassId.Trim(),
            WhatIf = whatIf,
            ActionName = actionName,
            Parameters = new Dictionary<string, object?>
            {
                ["provision_ad_user"] = ProvisionAdUser,
                ["provision_exchange_mailbox"] = ProvisionExchangeMailbox,
                ["provision_cisco_jabber_csf"] = ProvisionCiscoJabberCsf
            }
        };
    }

    private static string NormalizePastedGridToCsv(string rawText)
    {
        var lines = rawText
            .Split(["\r\n", "\n", "\r"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (lines.Length == 0)
        {
            return string.Empty;
        }

        var csvLines = new List<string>(lines.Length + 1);
        var firstHasHeader = lines[0].Contains("EDIPI", StringComparison.OrdinalIgnoreCase)
                             || lines[0].Contains("FirstName", StringComparison.OrdinalIgnoreCase)
                             || lines[0].Contains("First Name", StringComparison.OrdinalIgnoreCase);

        if (!firstHasHeader)
        {
            csvLines.Add("EDIPI,FirstName,LastName,Rank,Component");
        }

        foreach (var line in lines)
        {
            if (line.Contains('\t'))
            {
                var cols = line.Split('\t').Select(EscapeCsvField);
                csvLines.Add(string.Join(",", cols));
            }
            else
            {
                csvLines.Add(line);
            }
        }

        return string.Join(Environment.NewLine, csvLines);
    }

    private static string EscapeCsvField(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Contains(',') || trimmed.Contains('"'))
        {
            return $"\"{trimmed.Replace("\"", "\"\"")}\"";
        }

        return trimmed;
    }

    private static string? GetStateString(IReadOnlyDictionary<string, object?>? dict, string key)
        => dict is not null && dict.TryGetValue(key, out var val) ? val?.ToString() : null;

    private static bool GetStateBool(IReadOnlyDictionary<string, object?>? dict, string key)
        => dict is not null && dict.TryGetValue(key, out var val) && val is bool b && b;
}
