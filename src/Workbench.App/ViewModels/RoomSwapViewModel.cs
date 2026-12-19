using System.Collections.ObjectModel;
using Workbench.App.Mvvm;
using Workbench.App.Services;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;

namespace Workbench.App.ViewModels;

/// <summary>
/// Tab 4 ViewModel: Instructor 8811 Room Swap supporting single instructor moves and two-room A &lt;-&gt; B swaps,
/// auto-resolving <c>SEP&lt;MAC&gt;</c> from <c>operational-mappings.json</c> with Dry-Run preview.
/// </summary>
public sealed class RoomSwapViewModel : ObservableObject
{
    private readonly IPluginExecutionService _pluginService;
    private readonly IUserSessionContext _sessionContext;
    private readonly ActionConsoleViewModel _console;

    private OperationalMappingsConfig _mappings;
    private CoreSecurityConfig _securityConfig;
    private PluginManifest? _cucmPlugin;
    private readonly PluginManifest? _dhcpPlugin;
    private string _dhcpQuickCheckSummary = string.Empty;

    private bool _isTwoRoomSwapMode;
    private InstructorProfileConfig? _selectedInstructor;
    private RoomConfig? _destinationRoom;
    private RoomConfig? _roomA;
    private RoomConfig? _roomB;
    private string _previewSummary = "Select instructor/destination room and run Dry-Run preview.";
    private bool _hasCompletedDryRun;
    private bool _isBusy;

    public RoomSwapViewModel(
        OperationalMappingsConfig mappings,
        CoreSecurityConfig securityConfig,
        IPluginExecutionService pluginService,
        IUserSessionContext sessionContext,
        ActionConsoleViewModel console,
        PluginManifest? cucmPlugin = null,
        PluginManifest? dhcpPlugin = null)
    {
        _mappings = mappings ?? throw new ArgumentNullException(nameof(mappings));
        _securityConfig = securityConfig ?? throw new ArgumentNullException(nameof(securityConfig));
        _pluginService = pluginService ?? throw new ArgumentNullException(nameof(pluginService));
        _sessionContext = sessionContext ?? throw new ArgumentNullException(nameof(sessionContext));
        _console = console ?? throw new ArgumentNullException(nameof(console));
        _cucmPlugin = cucmPlugin;
        _dhcpPlugin = dhcpPlugin;

        RunDryRunCommand = new AsyncRelayCommand(RunDryRunAsync, () => !IsBusy);
        ExecuteCommand = new AsyncRelayCommand(ExecuteSwapAsync, () => !IsBusy && HasCompletedDryRun);
        CheckDhcpOption150Command = new AsyncRelayCommand(CheckDhcpOption150Async, () => !IsBusy);

        RefreshMappings(_mappings, _securityConfig, _cucmPlugin);
    }

    public ObservableCollection<InstructorProfileConfig> Instructors { get; } = [];
    public ObservableCollection<RoomConfig> Rooms { get; } = [];

    public bool IsTwoRoomSwapMode
    {
        get => _isTwoRoomSwapMode;
        set
        {
            if (SetProperty(ref _isTwoRoomSwapMode, value))
            {
                OnPropertyChanged(nameof(IsSingleMoveMode));
                InvalidateDryRun();
            }
        }
    }

    public bool IsSingleMoveMode
    {
        get => !IsTwoRoomSwapMode;
        set => IsTwoRoomSwapMode = !value;
    }

    public InstructorProfileConfig? SelectedInstructor
    {
        get => _selectedInstructor;
        set
        {
            if (SetProperty(ref _selectedInstructor, value))
            {
                InvalidateDryRun();
            }
        }
    }

    public RoomConfig? DestinationRoom
    {
        get => _destinationRoom;
        set
        {
            if (SetProperty(ref _destinationRoom, value))
            {
                OnPropertyChanged(nameof(DestinationPhoneMac));
                InvalidateDryRun();
            }
        }
    }

    public RoomConfig? RoomA
    {
        get => _roomA;
        set
        {
            if (SetProperty(ref _roomA, value))
            {
                OnPropertyChanged(nameof(RoomAPhoneMac));
                InvalidateDryRun();
            }
        }
    }

    public RoomConfig? RoomB
    {
        get => _roomB;
        set
        {
            if (SetProperty(ref _roomB, value))
            {
                OnPropertyChanged(nameof(RoomBPhoneMac));
                InvalidateDryRun();
            }
        }
    }

    public string ConfiguredSwapMode => string.IsNullOrWhiteSpace(_mappings.Cucm.RoomSwapMode)
        ? "DirectAxlSwap"
        : _mappings.Cucm.RoomSwapMode;

    public string DestinationPhoneMac => DestinationRoom?.InstructorPhoneMac ?? "(Unassigned)";
    public string RoomAPhoneMac => RoomA?.InstructorPhoneMac ?? "(Unassigned)";
    public string RoomBPhoneMac => RoomB?.InstructorPhoneMac ?? "(Unassigned)";

    public string PreviewSummary
    {
        get => _previewSummary;
        private set => SetProperty(ref _previewSummary, value);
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

    public AsyncRelayCommand RunDryRunCommand { get; }
    public AsyncRelayCommand ExecuteCommand { get; }

    public void RefreshMappings(
        OperationalMappingsConfig mappings,
        CoreSecurityConfig securityConfig,
        PluginManifest? cucmPlugin = null)
    {
        _mappings = mappings ?? throw new ArgumentNullException(nameof(mappings));
        _securityConfig = securityConfig ?? throw new ArgumentNullException(nameof(securityConfig));
        if (cucmPlugin is not null)
        {
            _cucmPlugin = cucmPlugin;
        }

        Instructors.Clear();
        foreach (var inst in _mappings.Cucm.Instructors)
        {
            Instructors.Add(inst);
        }

        Rooms.Clear();
        foreach (var room in _mappings.Rooms)
        {
            Rooms.Add(room);
        }

        SelectedInstructor = Instructors.FirstOrDefault();
        DestinationRoom = Rooms.FirstOrDefault();
        RoomA = Rooms.FirstOrDefault();
        RoomB = Rooms.Skip(1).FirstOrDefault() ?? Rooms.FirstOrDefault();

        OnPropertyChanged(nameof(ConfiguredSwapMode));
        OnPropertyChanged(nameof(DestinationPhoneMac));
        OnPropertyChanged(nameof(RoomAPhoneMac));
        OnPropertyChanged(nameof(RoomBPhoneMac));
        InvalidateDryRun();
    }

    public async Task RunDryRunAsync()
    {
        IsBusy = true;
        try
        {
            if (IsTwoRoomSwapMode)
            {
                if (RoomA is null || RoomB is null || string.Equals(RoomA.RoomCode, RoomB.RoomCode, StringComparison.OrdinalIgnoreCase))
                {
                    PreviewSummary = "FAIL: Select two distinct rooms for Swap A <-> B.";
                    HasCompletedDryRun = false;
                    _console.AppendEntry("FAIL", 2050, "RoomSwapDryRun", null, PreviewSummary);
                    return;
                }

                if (string.IsNullOrWhiteSpace(RoomA.InstructorPhoneMac) || string.IsNullOrWhiteSpace(RoomB.InstructorPhoneMac))
                {
                    PreviewSummary = "FAIL: Both rooms must have valid SEP<MAC> hardware assigned.";
                    HasCompletedDryRun = false;
                    _console.AppendEntry("FAIL", 2050, "RoomSwapDryRun", null, PreviewSummary);
                    return;
                }

                PreviewSummary = $"READY ({ConfiguredSwapMode}): Swap {RoomA.RoomCode} ({RoomA.InstructorPhoneMac}) <-> {RoomB.RoomCode} ({RoomB.InstructorPhoneMac}).";
            }
            else
            {
                if (SelectedInstructor is null || DestinationRoom is null)
                {
                    PreviewSummary = "FAIL: Select an Instructor and a Destination Room.";
                    HasCompletedDryRun = false;
                    _console.AppendEntry("FAIL", 2050, "RoomSwapDryRun", null, PreviewSummary);
                    return;
                }

                if (string.IsNullOrWhiteSpace(DestinationRoom.InstructorPhoneMac))
                {
                    PreviewSummary = $"FAIL: Room '{DestinationRoom.RoomCode}' has no Instructor 8811 SEP<MAC> mapped.";
                    HasCompletedDryRun = false;
                    _console.AppendEntry("FAIL", 2050, "RoomSwapDryRun", DestinationRoom.RoomCode, PreviewSummary);
                    return;
                }

                PreviewSummary = $"READY ({ConfiguredSwapMode}): Assign {SelectedInstructor.DisplayName} (Ext {SelectedInstructor.Extension}) -> {DestinationRoom.RoomCode} ({DestinationRoom.InstructorPhoneMac}).";
            }

            if (_cucmPlugin is not null)
            {
                var ctx = BuildJobContext(whatIf: true);
                var results = await _pluginService.RunPreFlightAsync(_cucmPlugin, ctx, [BuildSwapPayload()], _mappings);
                foreach (var res in results)
                {
                    _console.RecordStepResult(res);
                }
            }
            else
            {
                _console.AppendEntry("OK", 2000, "RoomSwapDryRun", DestinationRoom?.RoomCode ?? RoomA?.RoomCode, PreviewSummary);
            }

            HasCompletedDryRun = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ExecuteSwapAsync()
    {
        if (!HasCompletedDryRun || IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            _console.RotateCorrelationId();
            if (_cucmPlugin is not null)
            {
                var ctx = BuildJobContext(whatIf: false);
                var results = await _pluginService.InvokeActionAsync(_cucmPlugin, ctx, "SwapRoom8811", [BuildSwapPayload()], _mappings);
                foreach (var res in results)
                {
                    _console.RecordStepResult(res);
                }
            }
            else
            {
                _console.AppendEntry("OK", 2020, "SwapRoom8811", DestinationRoom?.RoomCode ?? RoomA?.RoomCode, $"Executed {PreviewSummary}");
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public string DhcpQuickCheckSummary
    {
        get => _dhcpQuickCheckSummary;
        private set => SetProperty(ref _dhcpQuickCheckSummary, value);
    }

    public AsyncRelayCommand CheckDhcpOption150Command { get; }

    public async Task CheckDhcpOption150Async()
    {
        var mac = DestinationRoom?.InstructorPhoneMac ?? RoomA?.InstructorPhoneMac;
        if (string.IsNullOrWhiteSpace(mac))
        {
            DhcpQuickCheckSummary = "No SEP<MAC> assigned for selected room.";
            return;
        }
        if (_dhcpPlugin is null)
        {
            DhcpQuickCheckSummary = "Mod.DHCP plugin is not loaded.";
            return;
        }

        IsBusy = true;
        try
        {
            var env = CombinedConfigEnvelope.Build(_securityConfig, _mappings);
            var ctx = BuildJobContext(whatIf: true) with { ActionName = "SearchLeases" };
            var leaseRes = await _pluginService.InvokeActionAsync(_dhcpPlugin, ctx, "SearchLeases", [new Dictionary<string, object?> { ["Query"] = mac }], env);
            var dashRes = await _pluginService.InvokeActionAsync(_dhcpPlugin, ctx with { ActionName = "GetScopeDashboard" }, "GetScopeDashboard", [new Dictionary<string, object?>()], env);
            foreach (var r in leaseRes.Concat(dashRes)) _console.RecordStepResult(r);

            var leaseMsg = leaseRes.FirstOrDefault()?.Message ?? "No lease data.";
            var optMsg = dashRes.FirstOrDefault()?.Message ?? "No scope Option 150 data.";
            DhcpQuickCheckSummary = $"{mac} | {leaseMsg} | {optMsg}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private Dictionary<string, object?> BuildSwapPayload()
    {
        return new Dictionary<string, object?>
        {
            ["Mode"] = ConfiguredSwapMode,
            ["IsTwoRoomSwap"] = IsTwoRoomSwapMode,
            ["InstructorId"] = SelectedInstructor?.InstructorId,
            ["Extension"] = SelectedInstructor?.Extension,
            ["DestinationRoomCode"] = DestinationRoom?.RoomCode,
            ["DestinationPhoneMac"] = DestinationRoom?.InstructorPhoneMac,
            ["RoomACode"] = RoomA?.RoomCode,
            ["RoomAPhoneMac"] = RoomA?.InstructorPhoneMac,
            ["RoomBCode"] = RoomB?.RoomCode,
            ["RoomBPhoneMac"] = RoomB?.InstructorPhoneMac
        };
    }

    private JobContext BuildJobContext(bool whatIf)
    {
        return new JobContext
        {
            CorrelationId = _console.CorrelationId,
            OperatorSam = _sessionContext.OperatorSam,
            InitiatorUpn = _sessionContext.OperatorUpn,
            RdpSessionId = _sessionContext.RdpSessionId,
            MachineName = _sessionContext.MachineName,
            RoomCode = DestinationRoom?.RoomCode ?? RoomA?.RoomCode,
            WhatIf = whatIf,
            ActionName = "SwapRoom8811"
        };
    }

    private void InvalidateDryRun()
    {
        HasCompletedDryRun = false;
        ExecuteCommand.NotifyCanExecuteChanged();
    }
}
