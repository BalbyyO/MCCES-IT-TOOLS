using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using Workbench.App.Mvvm;
using Workbench.App.Services;
using Workbench.Contracts.Config;
using Workbench.Core.Config;
using Workbench.Core.Topology;
using Workbench.Core.Validation;

namespace Workbench.App.ViewModels;

public sealed class EditableCourseItem : ObservableObject
{
    private string _courseCode = string.Empty;
    private string _displayName = string.Empty;
    private string _targetUserOuDn = string.Empty;
    private Guid? _targetUserOuGuid;
    private string _targetUserOuHealth = "UNKNOWN";
    private string _targetUserOuDriftedDn = string.Empty;
    private bool _enableDynamicChildOus = true;
    private string _offboardingTargetOuDn = string.Empty;
    private Guid? _offboardingTargetOuGuid;
    private string _offboardingTargetOuHealth = "UNKNOWN";
    private string _defaultSecurityGroupsCsv = string.Empty;
    private string _homeDriveBaseUnc = string.Empty;
    private int _defaultAccountExpirationDays = 90;

    public string CourseCode { get => _courseCode; set => SetProperty(ref _courseCode, value); }
    public string DisplayName { get => _displayName; set => SetProperty(ref _displayName, value); }
    public string TargetUserOuDn { get => _targetUserOuDn; set => SetProperty(ref _targetUserOuDn, value); }
    public Guid? TargetUserOuGuid { get => _targetUserOuGuid; set => SetProperty(ref _targetUserOuGuid, value); }
    public string TargetUserOuHealth { get => _targetUserOuHealth; set => SetProperty(ref _targetUserOuHealth, value); }
    public string TargetUserOuDriftedDn { get => _targetUserOuDriftedDn; set { if (SetProperty(ref _targetUserOuDriftedDn, value)) OnPropertyChanged(nameof(HasOuPathDrift)); } }
    public bool HasOuPathDrift => !string.IsNullOrWhiteSpace(TargetUserOuDriftedDn);
    public bool EnableDynamicChildOus { get => _enableDynamicChildOus; set => SetProperty(ref _enableDynamicChildOus, value); }
    public string OffboardingTargetOuDn { get => _offboardingTargetOuDn; set => SetProperty(ref _offboardingTargetOuDn, value); }
    public Guid? OffboardingTargetOuGuid { get => _offboardingTargetOuGuid; set => SetProperty(ref _offboardingTargetOuGuid, value); }
    public string OffboardingTargetOuHealth { get => _offboardingTargetOuHealth; set => SetProperty(ref _offboardingTargetOuHealth, value); }
    public string DefaultSecurityGroupsCsv
    {
        get => _defaultSecurityGroupsCsv;
        set
        {
            if (SetProperty(ref _defaultSecurityGroupsCsv, value))
            {
                OnPropertyChanged(nameof(SecurityGroupChips));
            }
        }
    }
    public IReadOnlyList<string> SecurityGroupChips =>
        DefaultSecurityGroupsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    public string HomeDriveBaseUnc { get => _homeDriveBaseUnc; set => SetProperty(ref _homeDriveBaseUnc, value); }
    public int DefaultAccountExpirationDays { get => _defaultAccountExpirationDays; set => SetProperty(ref _defaultAccountExpirationDays, value); }

    public CourseConfig ToConfig() => new()
    {
        CourseCode = CourseCode.Trim(),
        DisplayName = DisplayName.Trim(),
        TargetUserOuDn = TargetUserOuDn.Trim(),
        TargetUserOuGuid = TargetUserOuGuid,
        EnableDynamicChildOus = EnableDynamicChildOus,
        OffboardingTargetOuDn = string.IsNullOrWhiteSpace(OffboardingTargetOuDn) ? null : OffboardingTargetOuDn.Trim(),
        OffboardingTargetOuGuid = OffboardingTargetOuGuid,
        DefaultSecurityGroups = DefaultSecurityGroupsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        HomeDriveBaseUnc = string.IsNullOrWhiteSpace(HomeDriveBaseUnc) ? null : HomeDriveBaseUnc.Trim(),
        DefaultAccountExpirationDays = DefaultAccountExpirationDays
    };

    public static EditableCourseItem FromConfig(CourseConfig c) => new()
    {
        CourseCode = c.CourseCode,
        DisplayName = c.DisplayName,
        TargetUserOuDn = c.TargetUserOuDn,
        TargetUserOuGuid = c.TargetUserOuGuid,
        TargetUserOuHealth = c.TargetUserOuGuid.HasValue ? "SYNCED" : "UNKNOWN",
        EnableDynamicChildOus = c.EnableDynamicChildOus,
        OffboardingTargetOuDn = c.OffboardingTargetOuDn ?? string.Empty,
        OffboardingTargetOuGuid = c.OffboardingTargetOuGuid,
        OffboardingTargetOuHealth = c.OffboardingTargetOuGuid.HasValue ? "SYNCED" : "UNKNOWN",
        DefaultSecurityGroupsCsv = string.Join(", ", c.DefaultSecurityGroups),
        HomeDriveBaseUnc = c.HomeDriveBaseUnc ?? string.Empty,
        DefaultAccountExpirationDays = c.DefaultAccountExpirationDays
    };
}

public sealed class EditableRoomItem : ObservableObject
{
    private string _roomCode = string.Empty;
    private string _building = string.Empty;
    private string _sectionPrefix = string.Empty;
    private string _targetComputerOuDn = string.Empty;
    private Guid? _targetComputerOuGuid;
    private string _targetComputerOuHealth = "UNKNOWN";
    private string _targetComputerOuDriftedDn = string.Empty;
    private string _vlanName = string.Empty;
    private int _seatCapacity;
    private string _instructorPhoneMac = string.Empty;
    private string _currentInstructorName = string.Empty;

    public string RoomCode { get => _roomCode; set => SetProperty(ref _roomCode, value); }
    public string Building { get => _building; set => SetProperty(ref _building, value); }
    public string SectionPrefix { get => _sectionPrefix; set => SetProperty(ref _sectionPrefix, value); }
    public string TargetComputerOuDn { get => _targetComputerOuDn; set => SetProperty(ref _targetComputerOuDn, value); }
    public Guid? TargetComputerOuGuid { get => _targetComputerOuGuid; set => SetProperty(ref _targetComputerOuGuid, value); }
    public string TargetComputerOuHealth { get => _targetComputerOuHealth; set => SetProperty(ref _targetComputerOuHealth, value); }
    public string TargetComputerOuDriftedDn { get => _targetComputerOuDriftedDn; set { if (SetProperty(ref _targetComputerOuDriftedDn, value)) OnPropertyChanged(nameof(HasOuPathDrift)); } }
    public bool HasOuPathDrift => !string.IsNullOrWhiteSpace(TargetComputerOuDriftedDn);
    public string VlanName { get => _vlanName; set => SetProperty(ref _vlanName, value); }
    public int SeatCapacity { get => _seatCapacity; set => SetProperty(ref _seatCapacity, value); }
    public string InstructorPhoneMac { get => _instructorPhoneMac; set => SetProperty(ref _instructorPhoneMac, value); }
    public string CurrentInstructorName { get => _currentInstructorName; set => SetProperty(ref _currentInstructorName, value); }

    public RoomConfig ToConfig() => new()
    {
        RoomCode = RoomCode.Trim(),
        Building = Building.Trim(),
        SectionPrefix = SectionPrefix.Trim(),
        TargetComputerOuDn = TargetComputerOuDn.Trim(),
        TargetComputerOuGuid = TargetComputerOuGuid,
        VlanName = string.IsNullOrWhiteSpace(VlanName) ? null : VlanName.Trim(),
        SeatCapacity = SeatCapacity,
        InstructorPhoneMac = string.IsNullOrWhiteSpace(InstructorPhoneMac) ? null : InstructorPhoneMac.Trim(),
        CurrentInstructorName = string.IsNullOrWhiteSpace(CurrentInstructorName) ? null : CurrentInstructorName.Trim()
    };

    public static EditableRoomItem FromConfig(RoomConfig r) => new()
    {
        RoomCode = r.RoomCode,
        Building = r.Building,
        SectionPrefix = r.SectionPrefix,
        TargetComputerOuDn = r.TargetComputerOuDn,
        TargetComputerOuGuid = r.TargetComputerOuGuid,
        TargetComputerOuHealth = r.TargetComputerOuGuid.HasValue ? "SYNCED" : "UNKNOWN",
        VlanName = r.VlanName ?? string.Empty,
        SeatCapacity = r.SeatCapacity,
        InstructorPhoneMac = r.InstructorPhoneMac ?? string.Empty,
        CurrentInstructorName = r.CurrentInstructorName ?? string.Empty
    };
}

public sealed class EditableDnPoolItem : ObservableObject
{
    private string _poolName = string.Empty;
    private int _startDn;
    private int _endDn;
    private string _routePartition = string.Empty;

    public string PoolName { get => _poolName; set => SetProperty(ref _poolName, value); }
    public int StartDn { get => _startDn; set => SetProperty(ref _startDn, value); }
    public int EndDn { get => _endDn; set => SetProperty(ref _endDn, value); }
    public string RoutePartition { get => _routePartition; set => SetProperty(ref _routePartition, value); }

    public DnPoolConfig ToConfig() => new()
    {
        PoolName = PoolName.Trim(),
        StartDn = StartDn,
        EndDn = EndDn,
        RoutePartition = RoutePartition.Trim()
    };

    public static EditableDnPoolItem FromConfig(DnPoolConfig p) => new()
    {
        PoolName = p.PoolName,
        StartDn = p.StartDn,
        EndDn = p.EndDn,
        RoutePartition = p.RoutePartition
    };
}

public sealed class EditableInstructorItem : ObservableObject
{
    private string _instructorId = string.Empty;
    private string _displayName = string.Empty;
    private string _upn = string.Empty;
    private string _extension = string.Empty;
    private string _assignedRoomCode = string.Empty;

    public string InstructorId { get => _instructorId; set => SetProperty(ref _instructorId, value); }
    public string DisplayName { get => _displayName; set => SetProperty(ref _displayName, value); }
    public string Upn { get => _upn; set => SetProperty(ref _upn, value); }
    public string Extension { get => _extension; set => SetProperty(ref _extension, value); }
    public string AssignedRoomCode { get => _assignedRoomCode; set => SetProperty(ref _assignedRoomCode, value); }

    public InstructorProfileConfig ToConfig() => new()
    {
        InstructorId = InstructorId.Trim(),
        DisplayName = DisplayName.Trim(),
        Upn = Upn.Trim(),
        Extension = Extension.Trim(),
        AssignedRoomCode = string.IsNullOrWhiteSpace(AssignedRoomCode) ? null : AssignedRoomCode.Trim()
    };

    public static EditableInstructorItem FromConfig(InstructorProfileConfig i) => new()
    {
        InstructorId = i.InstructorId,
        DisplayName = i.DisplayName,
        Upn = i.Upn,
        Extension = i.Extension,
        AssignedRoomCode = i.AssignedRoomCode ?? string.Empty
    };
}

/// <summary>
/// Tab 5 ViewModel: Two-tier Settings & Mappings GUI with AD OU/Group picker integration,
/// live naming preview card, pre-save validation gate, <see cref="ConfigConcurrencyException"/>
/// reload prompt, Lead Admin lock on <c>core-security.json</c>, and History/1-Click Rollback drawer.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ConfigManager _configManager;
    private readonly IUserSessionContext _sessionContext;
    private readonly IAdBrowserService _adBrowserService;
    private readonly ActionConsoleViewModel _console;
    private readonly Action<CoreSecurityConfig, OperationalMappingsConfig>? _onConfigsApplied;
    private readonly IAdTopologyService? _topologyService;

    private string? _coreSecurityHash;
    private string? _operationalMappingsHash;
    private CoreSecurityConfig _loadedSecurityConfig = new();
    private OperationalMappingsConfig _loadedOperationalConfig = new();

    private EditableCourseItem? _selectedCourse;
    private EditableRoomItem? _selectedRoom;
    private EditableDnPoolItem? _selectedDnPool;
    private EditableInstructorItem? _selectedInstructor;

    // Naming & Vault Rules
    private string _upnFormatMode = "DodAffiliationCode";
    private string _upnDomain = "mil";
    private string _activeReserveAffiliationCode = "117274";
    private string _civilianAffiliationCode = "117272";
    private int _maxSamAccountNameLength = 20;
    private int _maxComputerNameLength = 15;
    private string _workstationInfix = "-WKS-";
    private int _serialSuffixLength = 4;
    private int _vaultClipboardClearSeconds = 30;
    private bool _vaultRequireReasonTicket = true;
    private string _cucmRoomSwapMode = "DirectAxlSwap";

    // Core Security fields
    private string _domainFqdn = string.Empty;
    private string _domainNetBios = string.Empty;
    private string _siteCode = string.Empty;
    private string _domainControllersCsv = string.Empty;
    private string _dnsServersCsv = string.Empty;
    private string _dhcpServersCsv = string.Empty;
    private bool _endpointManagerEnabled;
    private string _endpointManagerProviderName = "None";
    private string _endpointManagerUrl = string.Empty;
    private string _rbacLapsDecryptCsv = string.Empty;
    private string _rbacDhcpWriteCsv = string.Empty;
    private string _rbacCreateSubOuCsv = string.Empty;
    private string _rbacBitLockerPinResetCsv = string.Empty;
    private string _driftSummary = "AD topology health not yet checked.";
    private string _allowedThumbprintsCsv = string.Empty;
    private bool _requireAuthenticodeForPlugins = true;
    private bool _requireTimestampOnSignature;
    private string _cucmEndpointFqdn = string.Empty;
    private string _cucmSecretFilePath = string.Empty;
    private string _cucmProtectionDescriptor = "LOCAL=machine";
    private string _leadAdminGroupName = string.Empty;
    private string _itAdminGroupsCsv = string.Empty;
    private int _maxBackupRevisions = 30;

    // UI State
    private bool _isLeadAdmin;
    private bool _hasConcurrencyConflict;
    private string _concurrencyConflictMessage = string.Empty;
    private bool _isHistoryDrawerOpen;
    private ConfigBackupInfo? _selectedBackup;
    private string _connectionTestStatus = string.Empty;
    private string _saveStatusMessage = string.Empty;
    private bool _isBusy;

    public SettingsViewModel(
        ConfigManager configManager,
        IUserSessionContext sessionContext,
        IAdBrowserService adBrowserService,
        ActionConsoleViewModel console,
        Action<CoreSecurityConfig, OperationalMappingsConfig>? onConfigsApplied = null,
        IAdTopologyService? topologyService = null)
    {
        _configManager = configManager ?? throw new ArgumentNullException(nameof(configManager));
        _sessionContext = sessionContext ?? throw new ArgumentNullException(nameof(sessionContext));
        _adBrowserService = adBrowserService ?? throw new ArgumentNullException(nameof(adBrowserService));
        _console = console ?? throw new ArgumentNullException(nameof(console));
        _onConfigsApplied = onConfigsApplied;
        _topologyService = topologyService;
        SyncAdHealthCommand = new AsyncRelayCommand(SyncAdHealthAsync, () => !IsBusy);
        AcceptUpdatedPathCommand = new RelayCommand(AcceptDriftedPaths, () => Courses.Any(c => c.HasOuPathDrift) || Rooms.Any(r => r.HasOuPathDrift));

        AddCourseCommand = new RelayCommand(() =>
        {
            var item = new EditableCourseItem { CourseCode = "NEWCRS", DisplayName = "New Course", TargetUserOuDn = "OU=Students,DC=corp,DC=example,DC=mil" };
            Courses.Add(item);
            SelectedCourse = item;
        });
        RemoveCourseCommand = new RelayCommand(() => { if (SelectedCourse is not null) Courses.Remove(SelectedCourse); }, () => SelectedCourse is not null);
        AddRoomCommand = new RelayCommand(() =>
        {
            var item = new EditableRoomItem { RoomCode = "LABNEW", SectionPrefix = "LABNEW", TargetComputerOuDn = "OU=Workstations,DC=corp,DC=example,DC=mil", InstructorPhoneMac = "SEP000000000000" };
            Rooms.Add(item);
            SelectedRoom = item;
        });
        RemoveRoomCommand = new RelayCommand(() => { if (SelectedRoom is not null) Rooms.Remove(SelectedRoom); }, () => SelectedRoom is not null);
        AddDnPoolCommand = new RelayCommand(() =>
        {
            var item = new EditableDnPoolItem { PoolName = "Pool-New", StartDn = 6000, EndDn = 6099, RoutePartition = "PT_INTERNAL" };
            DnPools.Add(item);
            SelectedDnPool = item;
        });
        RemoveDnPoolCommand = new RelayCommand(() => { if (SelectedDnPool is not null) DnPools.Remove(SelectedDnPool); }, () => SelectedDnPool is not null);
        AddInstructorCommand = new RelayCommand(() =>
        {
            var item = new EditableInstructorItem { InstructorId = $"INST-{Instructors.Count + 1:D2}", DisplayName = "New Instructor", Extension = "4199" };
            Instructors.Add(item);
            SelectedInstructor = item;
        });
        RemoveInstructorCommand = new RelayCommand(() => { if (SelectedInstructor is not null) Instructors.Remove(SelectedInstructor); }, () => SelectedInstructor is not null);

        BrowseCourseOuCommand = new AsyncRelayCommand(BrowseCourseOuAsync, () => SelectedCourse is not null);
        BrowseCourseGroupCommand = new AsyncRelayCommand(BrowseCourseGroupAsync, () => SelectedCourse is not null);
        BrowseRoomOuCommand = new AsyncRelayCommand(BrowseRoomOuAsync, () => SelectedRoom is not null);

        SaveOperationalMappingsCommand = new AsyncRelayCommand(SaveOperationalMappingsAsync, () => !IsBusy);
        SaveCoreSecurityCommand = new AsyncRelayCommand(SaveCoreSecurityAsync, () => !IsBusy && IsLeadAdmin);
        ReloadFromDiskCommand = new AsyncRelayCommand(LoadFromDiskAsync, () => !IsBusy);

        TestDcConnectionCommand = new AsyncRelayCommand(TestDcConnectionAsync, () => !IsBusy);
        TestCucmConnectionCommand = new AsyncRelayCommand(TestCucmConnectionAsync, () => !IsBusy);

        ToggleHistoryDrawerCommand = new RelayCommand(() =>
        {
            IsHistoryDrawerOpen = !IsHistoryDrawerOpen;
            if (IsHistoryDrawerOpen)
            {
                RefreshBackups();
            }
        });
        RefreshBackupsCommand = new RelayCommand(RefreshBackups);
        RollbackSelectedBackupCommand = new AsyncRelayCommand(RollbackSelectedBackupAsync, CanRollbackSelectedBackup);
    }

    public ObservableCollection<EditableCourseItem> Courses { get; } = [];
    public ObservableCollection<EditableRoomItem> Rooms { get; } = [];
    public ObservableCollection<EditableDnPoolItem> DnPools { get; } = [];
    public ObservableCollection<EditableInstructorItem> Instructors { get; } = [];
    public ObservableCollection<string> ValidationErrors { get; } = [];
    public ObservableCollection<ConfigBackupInfo> Backups { get; } = [];

    public IReadOnlyList<string> AvailableSwapModes { get; } = ["DirectAxlSwap", "ExtensionMobility"];

    public EditableCourseItem? SelectedCourse
    {
        get => _selectedCourse;
        set
        {
            if (SetProperty(ref _selectedCourse, value))
            {
                RemoveCourseCommand.NotifyCanExecuteChanged();
                BrowseCourseOuCommand.NotifyCanExecuteChanged();
                BrowseCourseGroupCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public EditableRoomItem? SelectedRoom
    {
        get => _selectedRoom;
        set
        {
            if (SetProperty(ref _selectedRoom, value))
            {
                RemoveRoomCommand.NotifyCanExecuteChanged();
                BrowseRoomOuCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public EditableDnPoolItem? SelectedDnPool
    {
        get => _selectedDnPool;
        set
        {
            if (SetProperty(ref _selectedDnPool, value))
            {
                RemoveDnPoolCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public EditableInstructorItem? SelectedInstructor
    {
        get => _selectedInstructor;
        set
        {
            if (SetProperty(ref _selectedInstructor, value))
            {
                RemoveInstructorCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public IReadOnlyList<string> AvailableUpnFormatModes { get; } = ["EnterpriseEmployeeId", "DodAffiliationCode"];

    public string UpnFormatMode
    {
        get => _upnFormatMode;
        set { if (SetProperty(ref _upnFormatMode, value)) NotifyNamingPreviewChanged(); }
    }

    // Naming & Vault Rules
    public string UpnDomain
    {
        get => _upnDomain;
        set { if (SetProperty(ref _upnDomain, value)) NotifyNamingPreviewChanged(); }
    }

    public string ActiveReserveAffiliationCode
    {
        get => _activeReserveAffiliationCode;
        set { if (SetProperty(ref _activeReserveAffiliationCode, value)) NotifyNamingPreviewChanged(); }
    }

    public string CivilianAffiliationCode
    {
        get => _civilianAffiliationCode;
        set { if (SetProperty(ref _civilianAffiliationCode, value)) NotifyNamingPreviewChanged(); }
    }

    public int MaxSamAccountNameLength
    {
        get => _maxSamAccountNameLength;
        set { if (SetProperty(ref _maxSamAccountNameLength, value)) NotifyNamingPreviewChanged(); }
    }

    public int MaxComputerNameLength
    {
        get => _maxComputerNameLength;
        set { if (SetProperty(ref _maxComputerNameLength, value)) NotifyNamingPreviewChanged(); }
    }

    public string WorkstationInfix
    {
        get => _workstationInfix;
        set { if (SetProperty(ref _workstationInfix, value)) NotifyNamingPreviewChanged(); }
    }

    public int SerialSuffixLength
    {
        get => _serialSuffixLength;
        set { if (SetProperty(ref _serialSuffixLength, value)) NotifyNamingPreviewChanged(); }
    }

    public int VaultClipboardClearSeconds
    {
        get => _vaultClipboardClearSeconds;
        set => SetProperty(ref _vaultClipboardClearSeconds, value);
    }

    public bool VaultRequireReasonTicket
    {
        get => _vaultRequireReasonTicket;
        set => SetProperty(ref _vaultRequireReasonTicket, value);
    }

    public string CucmRoomSwapMode
    {
        get => _cucmRoomSwapMode;
        set => SetProperty(ref _cucmRoomSwapMode, value);
    }

    // Live Naming Preview Card
    public string SampleActiveUpn => SafePreview(() =>
        string.Equals(UpnFormatMode, "EnterpriseEmployeeId", StringComparison.OrdinalIgnoreCase)
            ? IdentityFormatter.FormatUpn("EMP1042", PersonnelComponent.Active, BuildNamingRules())
            : IdentityFormatter.FormatUpn("1234567890", PersonnelComponent.Active, BuildNamingRules()));
    public string SampleCivilianUpn => SafePreview(() =>
        string.Equals(UpnFormatMode, "EnterpriseEmployeeId", StringComparison.OrdinalIgnoreCase)
            ? IdentityFormatter.FormatUpn("EMP2048", PersonnelComponent.Civilian, BuildNamingRules())
            : IdentityFormatter.FormatUpn("1234567890", PersonnelComponent.Civilian, BuildNamingRules()));
    public string SampleSamAccountName => SafePreview(() => IdentityFormatter.FormatSamAccountName("Christopher", "O'Connor-Anderson", (Func<string, bool>?)null, BuildNamingRules()));
    public string SampleDisplayName => SafePreview(() => IdentityFormatter.FormatDisplayName("O'CONNOR", "SSgt", "CHRISTOPHER"));
    public string SampleComputerName => SafePreview(() => IdentityFormatter.FormatComputerName("LAB101", "PF-001928-8F9A", BuildNamingRules()));

    // Core Security
    public string DomainFqdn { get => _domainFqdn; set => SetProperty(ref _domainFqdn, value); }
    public string DomainNetBios { get => _domainNetBios; set => SetProperty(ref _domainNetBios, value); }
    public string SiteCode { get => _siteCode; set => SetProperty(ref _siteCode, value); }
    public string DomainControllersCsv { get => _domainControllersCsv; set => SetProperty(ref _domainControllersCsv, value); }
    public string DnsServersCsv { get => _dnsServersCsv; set => SetProperty(ref _dnsServersCsv, value); }
    public string DhcpServersCsv { get => _dhcpServersCsv; set => SetProperty(ref _dhcpServersCsv, value); }
    public bool EndpointManagerEnabled { get => _endpointManagerEnabled; set => SetProperty(ref _endpointManagerEnabled, value); }
    public string EndpointManagerProviderName { get => _endpointManagerProviderName; set => SetProperty(ref _endpointManagerProviderName, value); }
    public string EndpointManagerUrl { get => _endpointManagerUrl; set => SetProperty(ref _endpointManagerUrl, value); }
    public string RbacLapsDecryptCsv { get => _rbacLapsDecryptCsv; set => SetProperty(ref _rbacLapsDecryptCsv, value); }
    public string RbacDhcpWriteCsv { get => _rbacDhcpWriteCsv; set => SetProperty(ref _rbacDhcpWriteCsv, value); }
    public string RbacCreateSubOuCsv { get => _rbacCreateSubOuCsv; set => SetProperty(ref _rbacCreateSubOuCsv, value); }
    public string RbacBitLockerPinResetCsv { get => _rbacBitLockerPinResetCsv; set => SetProperty(ref _rbacBitLockerPinResetCsv, value); }
    public string DriftSummary { get => _driftSummary; private set => SetProperty(ref _driftSummary, value); }
    public AsyncRelayCommand SyncAdHealthCommand { get; }
    public RelayCommand AcceptUpdatedPathCommand { get; }
    public string AllowedThumbprintsCsv { get => _allowedThumbprintsCsv; set => SetProperty(ref _allowedThumbprintsCsv, value); }
    public bool RequireAuthenticodeForPlugins { get => _requireAuthenticodeForPlugins; set => SetProperty(ref _requireAuthenticodeForPlugins, value); }
    public bool RequireTimestampOnSignature { get => _requireTimestampOnSignature; set => SetProperty(ref _requireTimestampOnSignature, value); }
    public string CucmEndpointFqdn { get => _cucmEndpointFqdn; set => SetProperty(ref _cucmEndpointFqdn, value); }
    public string CucmSecretFilePath { get => _cucmSecretFilePath; set => SetProperty(ref _cucmSecretFilePath, value); }
    public string CucmProtectionDescriptor { get => _cucmProtectionDescriptor; set => SetProperty(ref _cucmProtectionDescriptor, value); }
    public string LeadAdminGroupName { get => _leadAdminGroupName; set => SetProperty(ref _leadAdminGroupName, value); }
    public string ItAdminGroupsCsv { get => _itAdminGroupsCsv; set => SetProperty(ref _itAdminGroupsCsv, value); }
    public int MaxBackupRevisions { get => _maxBackupRevisions; set => SetProperty(ref _maxBackupRevisions, value); }

    public bool IsLeadAdmin
    {
        get => _isLeadAdmin;
        private set
        {
            if (SetProperty(ref _isLeadAdmin, value))
            {
                OnPropertyChanged(nameof(IsCoreSecurityReadOnly));
                SaveCoreSecurityCommand.NotifyCanExecuteChanged();
                RollbackSelectedBackupCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsCoreSecurityReadOnly => !IsLeadAdmin;

    public bool HasValidationErrors => ValidationErrors.Count > 0;

    public bool HasConcurrencyConflict
    {
        get => _hasConcurrencyConflict;
        private set => SetProperty(ref _hasConcurrencyConflict, value);
    }

    public string ConcurrencyConflictMessage
    {
        get => _concurrencyConflictMessage;
        private set => SetProperty(ref _concurrencyConflictMessage, value);
    }

    public bool IsHistoryDrawerOpen
    {
        get => _isHistoryDrawerOpen;
        set => SetProperty(ref _isHistoryDrawerOpen, value);
    }

    public ConfigBackupInfo? SelectedBackup
    {
        get => _selectedBackup;
        set
        {
            if (SetProperty(ref _selectedBackup, value))
            {
                RollbackSelectedBackupCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string ConnectionTestStatus
    {
        get => _connectionTestStatus;
        private set => SetProperty(ref _connectionTestStatus, value);
    }

    public string SaveStatusMessage
    {
        get => _saveStatusMessage;
        private set => SetProperty(ref _saveStatusMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                SaveOperationalMappingsCommand.NotifyCanExecuteChanged();
                SaveCoreSecurityCommand.NotifyCanExecuteChanged();
                ReloadFromDiskCommand.NotifyCanExecuteChanged();
                TestDcConnectionCommand.NotifyCanExecuteChanged();
                TestCucmConnectionCommand.NotifyCanExecuteChanged();
                RollbackSelectedBackupCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public RelayCommand AddCourseCommand { get; }
    public RelayCommand RemoveCourseCommand { get; }
    public RelayCommand AddRoomCommand { get; }
    public RelayCommand RemoveRoomCommand { get; }
    public RelayCommand AddDnPoolCommand { get; }
    public RelayCommand RemoveDnPoolCommand { get; }
    public RelayCommand AddInstructorCommand { get; }
    public RelayCommand RemoveInstructorCommand { get; }

    public AsyncRelayCommand BrowseCourseOuCommand { get; }
    public AsyncRelayCommand BrowseCourseGroupCommand { get; }
    public AsyncRelayCommand BrowseRoomOuCommand { get; }
    public AsyncRelayCommand SaveOperationalMappingsCommand { get; }
    public AsyncRelayCommand SaveCoreSecurityCommand { get; }
    public AsyncRelayCommand ReloadFromDiskCommand { get; }
    public AsyncRelayCommand TestDcConnectionCommand { get; }
    public AsyncRelayCommand TestCucmConnectionCommand { get; }
    public RelayCommand ToggleHistoryDrawerCommand { get; }
    public RelayCommand RefreshBackupsCommand { get; }
    public AsyncRelayCommand RollbackSelectedBackupCommand { get; }

    public async Task LoadFromDiskAsync()
    {
        IsBusy = true;
        try
        {
            var secDoc = await _configManager.LoadCoreSecurityAsync();
            var opDoc = await _configManager.LoadOperationalMappingsAsync();

            ApplyLoadedDocuments(secDoc, opDoc);
            HasConcurrencyConflict = false;
            ConcurrencyConflictMessage = string.Empty;
            SaveStatusMessage = "Loaded configuration from disk.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void ApplyLoadedDocuments(
        ConfigDocument<CoreSecurityConfig> securityDoc,
        ConfigDocument<OperationalMappingsConfig> operationalDoc)
    {
        _loadedSecurityConfig = securityDoc.Value;
        _coreSecurityHash = securityDoc.ContentHash;

        _loadedOperationalConfig = operationalDoc.Value;
        _operationalMappingsHash = operationalDoc.ContentHash;

        LoadCoreSecurityIntoFields(_loadedSecurityConfig);
        LoadOperationalIntoFields(_loadedOperationalConfig);
        EvaluateLeadAdminLock();
        RefreshBackups();
    }

    public IReadOnlyList<string> ValidateOperationalMappings()
    {
        var errors = new List<string>();

        foreach (var course in Courses)
        {
            if (string.IsNullOrWhiteSpace(course.CourseCode))
            {
                errors.Add("CourseCode cannot be empty.");
            }
            if (string.IsNullOrWhiteSpace(course.TargetUserOuDn))
            {
                errors.Add($"Course '{course.CourseCode}' must specify a Target User OU Distinguished Name.");
            }
        }

        foreach (var room in Rooms)
        {
            if (string.IsNullOrWhiteSpace(room.RoomCode))
            {
                errors.Add("RoomCode cannot be empty.");
            }
            if (string.IsNullOrWhiteSpace(room.SectionPrefix))
            {
                errors.Add($"Room '{room.RoomCode}' must specify a SectionPrefix.");
            }
            if (string.IsNullOrWhiteSpace(room.TargetComputerOuDn))
            {
                errors.Add($"Room '{room.RoomCode}' must specify a Target Computer OU Distinguished Name.");
            }
            if (!string.IsNullOrWhiteSpace(room.InstructorPhoneMac) &&
                !SepMacRegex().IsMatch(room.InstructorPhoneMac.Trim()))
            {
                errors.Add($"Room '{room.RoomCode}' has invalid 8811 MAC '{room.InstructorPhoneMac}'. Expected format SEP followed by 12 uppercase hex digits (e.g. SEP001122334455).");
            }
        }

        for (var i = 0; i < DnPools.Count; i++)
        {
            var a = DnPools[i];
            if (string.IsNullOrWhiteSpace(a.PoolName))
            {
                errors.Add("DN Pool Name cannot be empty.");
            }
            if (a.StartDn <= 0 || a.EndDn < a.StartDn)
            {
                errors.Add($"DN Pool '{a.PoolName}' has an invalid range ({a.StartDn}..{a.EndDn}).");
                continue;
            }

            for (var j = i + 1; j < DnPools.Count; j++)
            {
                var b = DnPools[j];
                if (b.StartDn <= 0 || b.EndDn < b.StartDn)
                {
                    continue;
                }

                var samePartition = string.IsNullOrWhiteSpace(a.RoutePartition)
                                    || string.IsNullOrWhiteSpace(b.RoutePartition)
                                    || string.Equals(a.RoutePartition.Trim(), b.RoutePartition.Trim(), StringComparison.OrdinalIgnoreCase);

                if (samePartition && a.StartDn <= b.EndDn && b.StartDn <= a.EndDn)
                {
                    errors.Add($"DN Pools '{a.PoolName}' ({a.StartDn}-{a.EndDn}) and '{b.PoolName}' ({b.StartDn}-{b.EndDn}) overlap.");
                }
            }
        }

        ValidationErrors.Clear();
        foreach (var err in errors)
        {
            ValidationErrors.Add(err);
        }
        OnPropertyChanged(nameof(HasValidationErrors));
        return errors;
    }

    public async Task SaveOperationalMappingsAsync()
    {
        var errors = ValidateOperationalMappings();
        if (errors.Count > 0)
        {
            SaveStatusMessage = $"Save blocked: {errors.Count} validation error(s).";
            _console.AppendEntry("FAIL", 2050, "SaveOperationalMappings", "operational-mappings.json", SaveStatusMessage);
            return;
        }

        IsBusy = true;
        try
        {
            var newConfig = BuildOperationalMappingsConfig();
            var saved = await _configManager.SaveOperationalMappingsAsync(
                newConfig,
                _operationalMappingsHash,
                _sessionContext.OperatorSam);

            _loadedOperationalConfig = saved.Value;
            _operationalMappingsHash = saved.ContentHash;
            HasConcurrencyConflict = false;
            ConcurrencyConflictMessage = string.Empty;
            SaveStatusMessage = $"Saved operational-mappings.json (SHA-256: {saved.ContentHash[..12]}...).";
            RefreshBackups();
            _onConfigsApplied?.Invoke(_loadedSecurityConfig, _loadedOperationalConfig);
            _console.AppendEntry("OK", 1030, "SaveOperationalMappings", saved.FilePath, SaveStatusMessage);
        }
        catch (ConfigConcurrencyException ex)
        {
            HasConcurrencyConflict = true;
            ConcurrencyConflictMessage = $"Another admin updated operational-mappings.json on disk (expected {ex.ExpectedHash?[..8]}, actual {ex.ActualHash?[..8]}). Click 'Reload From Disk' to reconcile.";
            SaveStatusMessage = "Concurrency conflict detected.";
            _console.AppendEntry("WARN", 1036, "SaveOperationalMappings", ex.FilePath, ConcurrencyConflictMessage);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task SaveCoreSecurityAsync()
    {
        if (!IsLeadAdmin)
        {
            SaveStatusMessage = "Blocked: Core Security requires Lead Admin membership.";
            _console.AppendEntry("FAIL", 1035, "SaveCoreSecurity", "core-security.json", SaveStatusMessage);
            return;
        }

        var coreErrors = ValidateCoreSecurityEndpoints();
        if (coreErrors.Count > 0)
        {
            ValidationErrors.Clear();
            foreach (var err in coreErrors)
            {
                ValidationErrors.Add(err);
            }
            OnPropertyChanged(nameof(HasValidationErrors));
            SaveStatusMessage = $"Save blocked: {coreErrors.Count} endpoint validation error(s).";
            _console.AppendEntry("FAIL", 1035, "SaveCoreSecurity", "core-security.json", SaveStatusMessage);
            return;
        }

        ValidationErrors.Clear();
        OnPropertyChanged(nameof(HasValidationErrors));

        IsBusy = true;
        try
        {
            var newConfig = BuildCoreSecurityConfig();
            var saved = await _configManager.SaveCoreSecurityAsync(
                newConfig,
                _coreSecurityHash,
                isLeadAdmin: IsLeadAdmin,
                operatorSam: _sessionContext.OperatorSam);

            _loadedSecurityConfig = saved.Value;
            _coreSecurityHash = saved.ContentHash;
            HasConcurrencyConflict = false;
            ConcurrencyConflictMessage = string.Empty;
            EvaluateLeadAdminLock();
            SaveStatusMessage = $"Saved core-security.json (SHA-256: {saved.ContentHash[..12]}...).";
            RefreshBackups();
            _onConfigsApplied?.Invoke(_loadedSecurityConfig, _loadedOperationalConfig);
            _console.AppendEntry("OK", 1035, "SaveCoreSecurity", saved.FilePath, SaveStatusMessage);
        }
        catch (ConfigConcurrencyException ex)
        {
            HasConcurrencyConflict = true;
            ConcurrencyConflictMessage = $"Another Lead Admin updated core-security.json on disk (expected {ex.ExpectedHash?[..8]}, actual {ex.ActualHash?[..8]}). Click 'Reload From Disk' to reconcile.";
            SaveStatusMessage = "Concurrency conflict detected.";
            _console.AppendEntry("WARN", 1036, "SaveCoreSecurity", ex.FilePath, ConcurrencyConflictMessage);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void RefreshBackups()
    {
        Backups.Clear();
        foreach (var b in _configManager.ListBackups(ConfigTier.OperationalMappings))
        {
            Backups.Add(b);
        }

        foreach (var b in _configManager.ListBackups(ConfigTier.CoreSecurity))
        {
            Backups.Add(b);
        }
    }

    public async Task RollbackSelectedBackupAsync()
    {
        if (!CanRollbackSelectedBackup() || SelectedBackup is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            if (SelectedBackup.Tier == ConfigTier.CoreSecurity)
            {
                var doc = await _configManager.RollbackAsync<CoreSecurityConfig>(
                    ConfigTier.CoreSecurity,
                    SelectedBackup.FilePath,
                    _coreSecurityHash,
                    isLeadAdmin: IsLeadAdmin,
                    operatorSam: _sessionContext.OperatorSam);

                _loadedSecurityConfig = doc.Value;
                _coreSecurityHash = doc.ContentHash;
                LoadCoreSecurityIntoFields(_loadedSecurityConfig);
            }
            else
            {
                var doc = await _configManager.RollbackAsync<OperationalMappingsConfig>(
                    ConfigTier.OperationalMappings,
                    SelectedBackup.FilePath,
                    _operationalMappingsHash,
                    isLeadAdmin: IsLeadAdmin,
                    operatorSam: _sessionContext.OperatorSam);

                _loadedOperationalConfig = doc.Value;
                _operationalMappingsHash = doc.ContentHash;
                LoadOperationalIntoFields(_loadedOperationalConfig);
            }

            RefreshBackups();
            SaveStatusMessage = $"Rolled back from backup '{SelectedBackup.FileName}'.";
            _onConfigsApplied?.Invoke(_loadedSecurityConfig, _loadedOperationalConfig);
            _console.AppendEntry("OK", 2055, "ConfigRollback", SelectedBackup.FileName, SaveStatusMessage);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanRollbackSelectedBackup()
    {
        if (IsBusy || SelectedBackup is null)
        {
            return false;
        }

        return SelectedBackup.Tier != ConfigTier.CoreSecurity || IsLeadAdmin;
    }

    private async Task BrowseCourseOuAsync()
    {
        if (SelectedCourse is null)
        {
            return;
        }

        var dc = DomainControllersCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        var picked = await _adBrowserService.BrowseDistinguishedNameAsync(AdObjectBrowseKind.OrganizationalUnit, DomainFqdn, dc);
        if (!string.IsNullOrWhiteSpace(picked))
        {
            SelectedCourse.TargetUserOuDn = picked;
        }
    }

    private async Task BrowseCourseGroupAsync()
    {
        if (SelectedCourse is null)
        {
            return;
        }

        var dc = DomainControllersCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        var picked = await _adBrowserService.BrowseDistinguishedNameAsync(AdObjectBrowseKind.SecurityGroup, DomainFqdn, dc);
        if (!string.IsNullOrWhiteSpace(picked))
        {
            SelectedCourse.DefaultSecurityGroupsCsv = string.IsNullOrWhiteSpace(SelectedCourse.DefaultSecurityGroupsCsv)
                ? picked
                : $"{SelectedCourse.DefaultSecurityGroupsCsv}, {picked}";
        }
    }

    private async Task BrowseRoomOuAsync()
    {
        if (SelectedRoom is null)
        {
            return;
        }

        var dc = DomainControllersCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        var picked = await _adBrowserService.BrowseDistinguishedNameAsync(AdObjectBrowseKind.OrganizationalUnit, DomainFqdn, dc);
        if (!string.IsNullOrWhiteSpace(picked))
        {
            SelectedRoom.TargetComputerOuDn = picked;
        }
    }

    private List<string> ValidateCoreSecurityEndpoints()
    {
        var errors = new List<string>();
        if (!string.IsNullOrWhiteSpace(DomainFqdn) && !EndpointValidator.TryValidateFqdn(DomainFqdn, out var domErr))
        {
            errors.Add($"Domain FQDN: {domErr}");
        }

        foreach (var dc in DomainControllersCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!EndpointValidator.TryValidateFqdn(dc, out var dcErr))
            {
                errors.Add($"Domain Controller '{dc}': {dcErr}");
            }
        }

        if (!string.IsNullOrWhiteSpace(CucmEndpointFqdn) && !EndpointValidator.TryValidateFqdn(CucmEndpointFqdn, out var cucmErr))
        {
            errors.Add($"CUCM Endpoint FQDN: {cucmErr}");
        }

        foreach (var dns in DnsServersCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!EndpointValidator.TryValidateFqdn(dns, out var dnsErr))
            {
                errors.Add($"DNS Server '{dns}': {dnsErr}");
            }
        }

        foreach (var dhcp in DhcpServersCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!EndpointValidator.TryValidateFqdn(dhcp, out var dhcpErr))
            {
                errors.Add($"DHCP Server '{dhcp}': {dhcpErr}");
            }
        }

        if (EndpointManagerEnabled || !string.IsNullOrWhiteSpace(EndpointManagerUrl))
        {
            if (!Uri.TryCreate(EndpointManagerUrl.Trim(), UriKind.Absolute, out var emUri) ||
                !string.Equals(emUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("Endpoint Manager URL must be an absolute https:// URL.");
            }
            else if (!string.IsNullOrEmpty(emUri.UserInfo))
            {
                errors.Add("Endpoint Manager URL must not contain embedded user credentials.");
            }
            else if (!EndpointValidator.TryValidateFqdn(emUri.DnsSafeHost, out var emHostErr))
            {
                errors.Add($"Endpoint Manager URL host: {emHostErr}");
            }
        }

        return errors;
    }

    private async Task TestDcConnectionAsync()
    {
        var dc = DomainControllersCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (!EndpointValidator.TryValidateFqdn(dc, out var dcErr))
        {
            ConnectionTestStatus = dcErr;
            _console.AppendEntry("FAIL", 2050, "TestDcConnection", dc ?? string.Empty, dcErr);
            return;
        }

        var res = await _adBrowserService.TestDomainControllerConnectionAsync(dc);
        ConnectionTestStatus = res.Summary;
        _console.AppendEntry(res.Success ? "OK" : "FAIL", res.Success ? 1001 : 2050, "TestDcConnection", dc, res.Summary);
    }

    private async Task TestCucmConnectionAsync()
    {
        if (!EndpointValidator.TryValidateFqdn(CucmEndpointFqdn, out var cucmErr))
        {
            ConnectionTestStatus = cucmErr;
            _console.AppendEntry("FAIL", 4099, "TestCucmConnection", CucmEndpointFqdn, cucmErr);
            return;
        }

        var res = await _adBrowserService.TestCucmConnectionAsync(CucmEndpointFqdn, CucmSecretFilePath);
        ConnectionTestStatus = res.Summary;
        _console.AppendEntry(res.Success ? "OK" : "FAIL", res.Success ? 1001 : 2050, "TestCucmConnection", CucmEndpointFqdn, res.Summary);
    }

    public async Task SyncAdHealthAsync()
    {
        if (_topologyService is null)
        {
            DriftSummary = "AD Topology service unavailable in this session.";
            return;
        }

        IsBusy = true;
        try
        {
            var dc = DomainControllersCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
            var results = await _topologyService.SyncAdHealthAsync(BuildOperationalMappingsConfig(), dc);
            var driftCount = 0;
            var missingCount = 0;

            foreach (var r in results)
            {
                var statusLabel = r.Reference.HealthStatus switch
                {
                    AdReferenceHealthStatus.Synced => "SYNCED",
                    AdReferenceHealthStatus.PathDrift => "PATH DRIFT",
                    AdReferenceHealthStatus.Missing => "MISSING",
                    _ => "UNKNOWN"
                };

                if (r.Reference.HealthStatus == AdReferenceHealthStatus.PathDrift)
                {
                    driftCount++;
                    _console.AppendEntry("WARN", 1040, "SyncAdHealth", r.EntityLabel, r.Message);
                }
                else if (r.Reference.HealthStatus == AdReferenceHealthStatus.Missing)
                {
                    missingCount++;
                    _console.AppendEntry("FAIL", 1040, "SyncAdHealth", r.EntityLabel, r.Message);
                }

                var course = Courses.FirstOrDefault(c => string.Equals(c.CourseCode, r.EntityLabel, StringComparison.OrdinalIgnoreCase));
                if (course is not null && r.EntityKind == "CourseUserOu")
                {
                    course.TargetUserOuHealth = statusLabel;
                    course.TargetUserOuDriftedDn = r.Reference.HealthStatus == AdReferenceHealthStatus.PathDrift
                        ? r.Reference.DistinguishedName
                        : string.Empty;
                    course.TargetUserOuGuid ??= r.Reference.ObjectGuid;
                }

                var room = Rooms.FirstOrDefault(rm => string.Equals(rm.RoomCode, r.EntityLabel, StringComparison.OrdinalIgnoreCase));
                if (room is not null && r.EntityKind == "RoomComputerOu")
                {
                    room.TargetComputerOuHealth = statusLabel;
                    room.TargetComputerOuDriftedDn = r.Reference.HealthStatus == AdReferenceHealthStatus.PathDrift
                        ? r.Reference.DistinguishedName
                        : string.Empty;
                    room.TargetComputerOuGuid ??= r.Reference.ObjectGuid;
                }
            }

            DriftSummary = $"AD Health Sync complete: {results.Count} reference(s) checked, {driftCount} path drift, {missingCount} missing.";
            AcceptUpdatedPathCommand.NotifyCanExecuteChanged();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void AcceptDriftedPaths()
    {
        var accepted = 0;
        foreach (var c in Courses.Where(c => c.HasOuPathDrift))
        {
            c.TargetUserOuDn = c.TargetUserOuDriftedDn;
            c.TargetUserOuDriftedDn = string.Empty;
            c.TargetUserOuHealth = "SYNCED";
            accepted++;
        }
        foreach (var r in Rooms.Where(r => r.HasOuPathDrift))
        {
            r.TargetComputerOuDn = r.TargetComputerOuDriftedDn;
            r.TargetComputerOuDriftedDn = string.Empty;
            r.TargetComputerOuHealth = "SYNCED";
            accepted++;
        }
        DriftSummary = accepted > 0
            ? $"Accepted {accepted} updated AD path(s). Click 'Save Operational Mappings' to persist."
            : "No drifted AD paths to accept.";
        if (accepted > 0)
        {
            _console.AppendEntry("OK", 1041, "AcceptUpdatedPath", "ADTopology", DriftSummary);
        }
        AcceptUpdatedPathCommand.NotifyCanExecuteChanged();
    }

    private void LoadCoreSecurityIntoFields(CoreSecurityConfig cfg)
    {
        DomainFqdn = cfg.Environment.DomainFqdn;
        DomainNetBios = cfg.Environment.DomainNetBios;
        SiteCode = cfg.Environment.SiteCode;
        DomainControllersCsv = string.Join(", ", cfg.Environment.DomainControllers);
        DnsServersCsv = string.Join(", ", cfg.Environment.DnsServers);
        DhcpServersCsv = string.Join(", ", cfg.Environment.DhcpServers);
        EndpointManagerEnabled = cfg.Environment.EndpointManagerBitLockerSource?.Enabled ?? false;
        EndpointManagerProviderName = cfg.Environment.EndpointManagerBitLockerSource?.ProviderName ?? "None";
        EndpointManagerUrl = cfg.Environment.EndpointManagerBitLockerSource?.EndpointUrl ?? string.Empty;
        RbacLapsDecryptCsv = string.Join(", ", cfg.Rbac.Matrix.LapsDecrypt);
        RbacDhcpWriteCsv = string.Join(", ", cfg.Rbac.Matrix.DhcpWrite);
        RbacCreateSubOuCsv = string.Join(", ", cfg.Rbac.Matrix.CreateSubOu);
        RbacBitLockerPinResetCsv = string.Join(", ", cfg.Rbac.Matrix.BitLockerPinReset);
        AllowedThumbprintsCsv = string.Join(", ", cfg.Environment.AllowedCodeSigningThumbprints);
        RequireAuthenticodeForPlugins = cfg.Environment.RequireAuthenticodeForPlugins;
        RequireTimestampOnSignature = cfg.Environment.RequireTimestampOnSignature;
        CucmEndpointFqdn = cfg.Environment.CucmEndpointFqdn;
        CucmSecretFilePath = cfg.Environment.CucmSecretFilePath;
        CucmProtectionDescriptor = cfg.Environment.CucmProtectionDescriptor;

        LeadAdminGroupName = !string.IsNullOrWhiteSpace(cfg.Rbac.LeadAdminGroupName)
            ? cfg.Rbac.LeadAdminGroupName
            : cfg.Rbac.LeadAdminGroups.FirstOrDefault() ?? string.Empty;
        ItAdminGroupsCsv = string.Join(", ", cfg.Rbac.ItAdminGroups);
        MaxBackupRevisions = cfg.ConfigRetention.MaxBackupRevisions;
    }

    private void LoadOperationalIntoFields(OperationalMappingsConfig cfg)
    {
        Courses.Clear();
        foreach (var c in cfg.Courses)
        {
            Courses.Add(EditableCourseItem.FromConfig(c));
        }
        SelectedCourse = Courses.FirstOrDefault();

        Rooms.Clear();
        foreach (var r in cfg.Rooms)
        {
            Rooms.Add(EditableRoomItem.FromConfig(r));
        }
        SelectedRoom = Rooms.FirstOrDefault();

        DnPools.Clear();
        foreach (var p in cfg.Cucm.DnPools)
        {
            DnPools.Add(EditableDnPoolItem.FromConfig(p));
        }
        SelectedDnPool = DnPools.FirstOrDefault();

        Instructors.Clear();
        foreach (var i in cfg.Cucm.Instructors)
        {
            Instructors.Add(EditableInstructorItem.FromConfig(i));
        }
        SelectedInstructor = Instructors.FirstOrDefault();

        UpnFormatMode = string.IsNullOrWhiteSpace(cfg.NamingRules.UpnFormatMode) ? "DodAffiliationCode" : cfg.NamingRules.UpnFormatMode;
        UpnDomain = cfg.NamingRules.UpnDomain;
        ActiveReserveAffiliationCode = cfg.NamingRules.ActiveReserveAffiliationCode;
        CivilianAffiliationCode = cfg.NamingRules.CivilianAffiliationCode;
        MaxSamAccountNameLength = cfg.NamingRules.MaxSamAccountNameLength;
        MaxComputerNameLength = cfg.NamingRules.MaxComputerNameLength;
        WorkstationInfix = cfg.NamingRules.WorkstationInfix;
        SerialSuffixLength = cfg.NamingRules.SerialSuffixLength;

        CucmRoomSwapMode = string.IsNullOrWhiteSpace(cfg.Cucm.RoomSwapMode) ? "DirectAxlSwap" : cfg.Cucm.RoomSwapMode;
        VaultClipboardClearSeconds = cfg.VaultRules.ClipboardClearSeconds > 0 ? cfg.VaultRules.ClipboardClearSeconds : 30;
        VaultRequireReasonTicket = cfg.VaultRules.RequireReasonTicket;

        ValidationErrors.Clear();
        OnPropertyChanged(nameof(HasValidationErrors));
        NotifyNamingPreviewChanged();
    }

    private void EvaluateLeadAdminLock()
    {
        var groups = new List<string>();
        if (!string.IsNullOrWhiteSpace(_loadedSecurityConfig.Rbac.LeadAdminGroupName))
        {
            groups.Add(_loadedSecurityConfig.Rbac.LeadAdminGroupName);
        }
        groups.AddRange(_loadedSecurityConfig.Rbac.LeadAdminGroups);

        IsLeadAdmin = _sessionContext.IsMemberOfAnyGroup(groups);
    }

    private NamingRulesConfig BuildNamingRules() => new()
    {
        UpnFormatMode = string.IsNullOrWhiteSpace(UpnFormatMode) ? "DodAffiliationCode" : UpnFormatMode.Trim(),
        UpnDomain = string.IsNullOrWhiteSpace(UpnDomain) ? "mil" : UpnDomain.Trim(),
        ActiveReserveAffiliationCode = string.IsNullOrWhiteSpace(ActiveReserveAffiliationCode) ? "117274" : ActiveReserveAffiliationCode.Trim(),
        CivilianAffiliationCode = string.IsNullOrWhiteSpace(CivilianAffiliationCode) ? "117272" : CivilianAffiliationCode.Trim(),
        MaxSamAccountNameLength = MaxSamAccountNameLength > 0 ? MaxSamAccountNameLength : 20,
        MaxComputerNameLength = MaxComputerNameLength > 0 ? MaxComputerNameLength : 15,
        WorkstationInfix = string.IsNullOrWhiteSpace(WorkstationInfix) ? "-WKS-" : WorkstationInfix.Trim(),
        SerialSuffixLength = SerialSuffixLength > 0 ? SerialSuffixLength : 4
    };

    private OperationalMappingsConfig BuildOperationalMappingsConfig() => _loadedOperationalConfig with
    {
        NamingRules = BuildNamingRules(),
        Cucm = new CucmMappingsConfig
        {
            RoomSwapMode = string.IsNullOrWhiteSpace(CucmRoomSwapMode) ? "DirectAxlSwap" : CucmRoomSwapMode,
            DnPools = DnPools.Select(p => p.ToConfig()).ToList(),
            Instructors = Instructors.Select(i => i.ToConfig()).ToList()
        },
        VaultRules = new VaultRulesConfig
        {
            ClipboardClearSeconds = VaultClipboardClearSeconds > 0 ? VaultClipboardClearSeconds : 30,
            RequireReasonTicket = VaultRequireReasonTicket
        },
        Courses = Courses.Select(c => c.ToConfig()).ToList(),
        Rooms = Rooms.Select(r => r.ToConfig()).ToList()
    };

    private CoreSecurityConfig BuildCoreSecurityConfig()
    {
        var leadGroups = new List<string>();
        if (!string.IsNullOrWhiteSpace(LeadAdminGroupName))
        {
            leadGroups.Add(LeadAdminGroupName.Trim());
        }

        return _loadedSecurityConfig with
        {
            Environment = _loadedSecurityConfig.Environment with
            {
                DomainFqdn = DomainFqdn.Trim(),
                DomainNetBios = DomainNetBios.Trim(),
                SiteCode = SiteCode.Trim(),
                DomainControllers = DomainControllersCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                DnsServers = DnsServersCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                DhcpServers = DhcpServersCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                EndpointManagerBitLockerSource = new EndpointManagerBitLockerSourceConfig
                {
                    Enabled = EndpointManagerEnabled,
                    ProviderName = string.IsNullOrWhiteSpace(EndpointManagerProviderName) ? "None" : EndpointManagerProviderName.Trim(),
                    EndpointUrl = EndpointManagerUrl.Trim()
                },
                AllowedCodeSigningThumbprints = AllowedThumbprintsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                RequireAuthenticodeForPlugins = RequireAuthenticodeForPlugins,
                RequireTimestampOnSignature = RequireTimestampOnSignature,
                CucmEndpointFqdn = CucmEndpointFqdn.Trim(),
                CucmSecretFilePath = CucmSecretFilePath.Trim(),
                CucmProtectionDescriptor = CucmProtectionDescriptor.Trim()
            },
            Rbac = _loadedSecurityConfig.Rbac with
            {
                LeadAdminGroupName = LeadAdminGroupName.Trim(),
                LeadAdminGroups = leadGroups,
                ItAdminGroups = ItAdminGroupsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                Matrix = _loadedSecurityConfig.Rbac.Matrix with
                {
                    LapsDecrypt = RbacLapsDecryptCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                    DhcpWrite = RbacDhcpWriteCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                    CreateSubOu = RbacCreateSubOuCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                    BitLockerPinReset = RbacBitLockerPinResetCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                }
            },
            ConfigRetention = _loadedSecurityConfig.ConfigRetention with
            {
                MaxBackupRevisions = MaxBackupRevisions > 0 ? MaxBackupRevisions : 30
            }
        };
    }

    private void NotifyNamingPreviewChanged()
    {
        OnPropertyChanged(nameof(SampleActiveUpn));
        OnPropertyChanged(nameof(SampleCivilianUpn));
        OnPropertyChanged(nameof(SampleSamAccountName));
        OnPropertyChanged(nameof(SampleDisplayName));
        OnPropertyChanged(nameof(SampleComputerName));
    }

    private static string SafePreview(Func<string> generator)
    {
        try
        {
            return generator();
        }
        catch (Exception ex)
        {
            return $"(Invalid rule: {ex.Message})";
        }
    }

    [GeneratedRegex(@"^SEP[0-9A-F]{12}$", RegexOptions.CultureInvariant)]
    private static partial Regex SepMacRegex();
}
