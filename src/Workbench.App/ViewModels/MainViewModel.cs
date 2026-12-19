using Workbench.App.Mvvm;
using Workbench.App.Services;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Workbench.Core.Config;
using Workbench.Core.Logging;
using Workbench.Core.Orchestration;
using Workbench.Core.Topology;

namespace Workbench.App.ViewModels;

/// <summary>
/// Root shell ViewModel coordinating header telemetry, live <see cref="ConfigManager"/> reload banner,
/// theme switching, persistent Live Action Console, and all five operational tabs.
/// </summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly ConfigManager _configManager;
    private readonly IUserSessionContext _sessionContext;
    private readonly Action<bool>? _applyThemeCallback;
    private readonly SynchronizationContext? _uiSyncContext;

    private CoreSecurityConfig _securityConfig;
    private OperationalMappingsConfig _operationalConfig;
    private bool _isDarkTheme = true;
    private bool _isConfigReloadBannerVisible;
    private bool _isOutOfBandWarning;
    private string _configReloadMessage = string.Empty;

    public MainViewModel(
        ConfigManager configManager,
        CoreSecurityConfig initialSecurity,
        OperationalMappingsConfig initialOperational,
        ConfigDocument<CoreSecurityConfig>? securityDoc,
        ConfigDocument<OperationalMappingsConfig>? operationalDoc,
        IReadOnlyList<PluginManifest> discoveredPlugins,
        IPluginExecutionService pluginService,
        IFileDialogService fileDialogService,
        IClipboardService clipboardService,
        ICountdownTimer countdownTimer,
        IAdBrowserService adBrowserService,
        IUserSessionContext sessionContext,
        Action<bool>? applyThemeCallback = null,
        IAuditLogger? auditLogger = null,
        IAdTopologyService? topologyService = null)
    {
        _configManager = configManager ?? throw new ArgumentNullException(nameof(configManager));
        _securityConfig = initialSecurity ?? throw new ArgumentNullException(nameof(initialSecurity));
        _operationalConfig = initialOperational ?? throw new ArgumentNullException(nameof(initialOperational));
        _sessionContext = sessionContext ?? throw new ArgumentNullException(nameof(sessionContext));
        _applyThemeCallback = applyThemeCallback;
        _uiSyncContext = SynchronizationContext.Current;
        var resolvedTopology = topologyService ?? new AdTopologyService();

        ActionConsole = new ActionConsoleViewModel(clipboardService);

        var adUsersPlugin = FindPlugin(discoveredPlugins, "Mod.ADUsers");
        var adComputersPlugin = FindPlugin(discoveredPlugins, "Mod.ADComputers");
        var adRecoveryPlugin = FindPlugin(discoveredPlugins, "Mod.ADRecovery");
        var exchangePlugin = FindPlugin(discoveredPlugins, "Mod.Exchange");
        var cucmPlugin = FindPlugin(discoveredPlugins, "Mod.CiscoCUCM");
        var adGpoPlugin = FindPlugin(discoveredPlugins, "Mod.ADGPO");
        var dnsPlugin = FindPlugin(discoveredPlugins, "Mod.DNS");
        var dhcpPlugin = FindPlugin(discoveredPlugins, "Mod.DHCP");

        var teardownOrchestrator = new ClassTeardownOrchestrator(new PluginInvokerAdapter(pluginService), auditLogger);
        var teardownPlugins = new ClassTeardownPlugins(
            CiscoCucmPlugin: cucmPlugin,
            ExchangePlugin: exchangePlugin,
            AdUsersPlugin: adUsersPlugin,
            AdComputersPlugin: adComputersPlugin);

        BulkUsers = new BulkUsersViewModel(
            _operationalConfig,
            _securityConfig,
            pluginService,
            fileDialogService,
            sessionContext,
            ActionConsole,
            adUsersPlugin,
            teardownOrchestrator,
            teardownPlugins,
            resolvedTopology);

        ComputerLifecycle = new ComputerLifecycleViewModel(
            _operationalConfig,
            _securityConfig,
            pluginService,
            fileDialogService,
            sessionContext,
            ActionConsole,
            adComputersPlugin,
            dnsPlugin,
            dhcpPlugin,
            adRecoveryPlugin);

        RecoveryVault = new RecoveryVaultViewModel(
            _operationalConfig,
            _securityConfig,
            pluginService,
            clipboardService,
            countdownTimer,
            sessionContext,
            ActionConsole,
            adRecoveryPlugin);

        RoomSwap = new RoomSwapViewModel(
            _operationalConfig,
            _securityConfig,
            pluginService,
            sessionContext,
            ActionConsole,
            cucmPlugin,
            dhcpPlugin);

        GpoInspector = new GpoInspectorViewModel(
            _operationalConfig,
            _securityConfig,
            pluginService,
            fileDialogService,
            sessionContext,
            ActionConsole,
            adGpoPlugin);

        NetworkDiagnostics = new NetworkDiagnosticsViewModel(
            _operationalConfig,
            _securityConfig,
            pluginService,
            sessionContext,
            ActionConsole,
            dnsPlugin,
            dhcpPlugin,
            adRecoveryPlugin,
            NavigateToRecoveryVault);

        Settings = new SettingsViewModel(
            _configManager,
            sessionContext,
            adBrowserService,
            ActionConsole,
            OnConfigsSavedFromSettings,
            resolvedTopology);

        if (securityDoc is not null && operationalDoc is not null)
        {
            Settings.ApplyLoadedDocuments(securityDoc, operationalDoc);
        }

        ToggleThemeCommand = new RelayCommand(() => IsDarkTheme = !IsDarkTheme);
        ReloadConfigCommand = new AsyncRelayCommand(ReloadConfigurationsAsync);
        DismissReloadBannerCommand = new RelayCommand(() => IsConfigReloadBannerVisible = false);

        _configManager.ConfigChanged += OnConfigFileChanged;
    }

    private int _selectedTabIndex;

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set => SetProperty(ref _selectedTabIndex, value);
    }

    public ActionConsoleViewModel ActionConsole { get; }
    public BulkUsersViewModel BulkUsers { get; }
    public ComputerLifecycleViewModel ComputerLifecycle { get; }
    public RecoveryVaultViewModel RecoveryVault { get; }
    public RoomSwapViewModel RoomSwap { get; }
    public GpoInspectorViewModel GpoInspector { get; }
    public NetworkDiagnosticsViewModel NetworkDiagnostics { get; }
    public SettingsViewModel Settings { get; }

    public void NavigateToRecoveryVault(string hostName)
    {
        if (!string.IsNullOrWhiteSpace(hostName))
        {
            RecoveryVault.SearchMode = RecoverySearchMode.ComputerName;
            RecoveryVault.SearchQuery = hostName.Trim();
        }
        // Always switch to Tab 3 (index 2) without bypassing ReasonTicket gate
        SelectedTabIndex = 2;
    }

    public string OperatorUpn => _sessionContext.OperatorUpn;
    public int RdpSessionId => _sessionContext.RdpSessionId;
    public string ActiveDcFqdn => _securityConfig.Environment.DomainControllers.FirstOrDefault() ?? "(Unconfigured)";

    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        set
        {
            if (SetProperty(ref _isDarkTheme, value))
            {
                OnPropertyChanged(nameof(ThemeButtonLabel));
                _applyThemeCallback?.Invoke(value);
            }
        }
    }

    public string ThemeButtonLabel => IsDarkTheme ? "Light Theme" : "Dark Theme";

    public bool IsConfigReloadBannerVisible
    {
        get => _isConfigReloadBannerVisible;
        private set => SetProperty(ref _isConfigReloadBannerVisible, value);
    }

    public bool IsOutOfBandWarning
    {
        get => _isOutOfBandWarning;
        private set => SetProperty(ref _isOutOfBandWarning, value);
    }

    public string ConfigReloadMessage
    {
        get => _configReloadMessage;
        private set => SetProperty(ref _configReloadMessage, value);
    }

    public RelayCommand ToggleThemeCommand { get; }
    public AsyncRelayCommand ReloadConfigCommand { get; }
    public RelayCommand DismissReloadBannerCommand { get; }

    public async Task ReloadConfigurationsAsync()
    {
        var secDoc = await _configManager.LoadCoreSecurityAsync();
        var opDoc = await _configManager.LoadOperationalMappingsAsync();

        _securityConfig = secDoc.Value;
        _operationalConfig = opDoc.Value;

        Settings.ApplyLoadedDocuments(secDoc, opDoc);
        PropagateUpdatedConfigs();

        IsConfigReloadBannerVisible = false;
        IsOutOfBandWarning = false;
        ActionConsole.AppendEntry("OK", 1001, "ReloadConfig", "ConfigManager", "Reloaded latest configuration files.");
    }

    public void OnWindowClosing()
    {
        RecoveryVault.ClearClipboardImmediately();
        Dispose();
    }

    private void OnConfigsSavedFromSettings(CoreSecurityConfig sec, OperationalMappingsConfig op)
    {
        _securityConfig = sec;
        _operationalConfig = op;
        PropagateUpdatedConfigs();
    }

    private void PropagateUpdatedConfigs()
    {
        BulkUsers.RefreshMappings(_operationalConfig, _securityConfig);
        ComputerLifecycle.RefreshMappings(_operationalConfig, _securityConfig);
        RecoveryVault.RefreshMappings(_operationalConfig, _securityConfig);
        RoomSwap.RefreshMappings(_operationalConfig, _securityConfig);
        GpoInspector.UpdateConfigs(_operationalConfig, _securityConfig);
        NetworkDiagnostics.UpdateConfigs(_operationalConfig, _securityConfig);
        OnPropertyChanged(nameof(ActiveDcFqdn));
    }

    private void OnConfigFileChanged(object? sender, ConfigChangedEventArgs e)
    {
        void ApplyBanner()
        {
            IsOutOfBandWarning = e.OutOfBandEditDetected;
            ConfigReloadMessage = e.OutOfBandEditDetected
                ? $"WARNING (Event 1036): '{System.IO.Path.GetFileName(e.FilePath)}' was modified out-of-band. Review and reload."
                : $"Configuration '{System.IO.Path.GetFileName(e.FilePath)}' was updated by another admin. Click Reload to apply.";
            IsConfigReloadBannerVisible = true;
        }

        if (_uiSyncContext is not null)
        {
            _uiSyncContext.Post(_ => ApplyBanner(), null);
        }
        else
        {
            ApplyBanner();
        }
    }

    private static PluginManifest? FindPlugin(IReadOnlyList<PluginManifest> plugins, string pluginId)
        => plugins.FirstOrDefault(p => string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));

    public void Dispose()
    {
        _configManager.ConfigChanged -= OnConfigFileChanged;
        RecoveryVault.Dispose();
        _configManager.Dispose();
    }
}
