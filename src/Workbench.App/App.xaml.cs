using System.IO;
using System.Text.Json;
using System.Windows;
using Workbench.App.Services;
using Workbench.App.ViewModels;
using Workbench.Contracts.Config;
using Workbench.Contracts.Serialization;
using Workbench.Core.Config;
using Workbench.Core.Logging;
using Workbench.PluginHost;

namespace Workbench.App;

public partial class App : Application
{
    private MainViewModel? _mainViewModel;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var baseDir = AppContext.BaseDirectory;
        var configDir = ResolveConfigDirectory(baseDir);
        var pluginsDir = ResolvePluginsDirectory(baseDir);

        var sessionContext = new WindowsUserSessionContext();
        var (initialSecurity, initialOperational, securityDoc, operationalDoc, configManager) =
            await InitializeConfigurationAsync(configDir, sessionContext);

        var auditLogger = new AuditLogger(
            initialSecurity.Audit with
            {
                LogDirectory = ResolveWritableLogDirectory(initialSecurity.Audit.LogDirectory, baseDir)
            },
            sessionContext.OperatorSam,
            sessionContext.RdpSessionId,
            machineName: sessionContext.MachineName);

        var verifier = new AuthenticodeVerifier(auditLogger);
        var runner = new PowerShellPluginRunner(initialSecurity, auditLogger, verifier);
        var discoveredPlugins = Directory.Exists(pluginsDir)
            ? runner.DiscoverPlugins(pluginsDir)
            : [];

        _mainViewModel = new MainViewModel(
            configManager,
            initialSecurity,
            initialOperational,
            securityDoc,
            operationalDoc,
            discoveredPlugins,
            new PluginExecutionService(runner),
            new WpfFileDialogService(),
            new WpfClipboardService(),
            new WpfCountdownTimer(),
            new WpfAdBrowserService(),
            sessionContext,
            ApplyTheme,
            auditLogger);

        var mainWindow = new MainWindow { DataContext = _mainViewModel };
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    private void ApplyTheme(bool useDark)
    {
        var source = useDark ? "Themes/DarkTheme.xaml" : "Themes/LightTheme.xaml";
        var merged = Resources.MergedDictionaries;
        if (merged.Count > 0)
        {
            merged[0] = new ResourceDictionary { Source = new Uri(source, UriKind.Relative) };
        }
        else
        {
            merged.Add(new ResourceDictionary { Source = new Uri(source, UriKind.Relative) });
        }
    }

    private static async Task<(
        CoreSecurityConfig Security,
        OperationalMappingsConfig Operational,
        ConfigDocument<CoreSecurityConfig>? SecurityDoc,
        ConfigDocument<OperationalMappingsConfig>? OperationalDoc,
        ConfigManager Manager)> InitializeConfigurationAsync(
        string configDir,
        IUserSessionContext sessionContext)
    {
        var manager = new ConfigManager(configDir);
        CoreSecurityConfig secConfig;
        OperationalMappingsConfig opConfig;
        ConfigDocument<CoreSecurityConfig>? secDoc = null;
        ConfigDocument<OperationalMappingsConfig>? opDoc = null;

        if (File.Exists(manager.CoreSecurityPath))
        {
            secDoc = await manager.LoadCoreSecurityAsync();
            secConfig = secDoc.Value;
        }
        else
        {
            secConfig = LoadTemplateOrDefault<CoreSecurityConfig>(configDir, "core-security.template.json") ?? new CoreSecurityConfig();
            secDoc = await manager.SaveCoreSecurityAsync(secConfig, expectedHash: null, isLeadAdmin: true, operatorSam: sessionContext.OperatorSam);
        }

        if (File.Exists(manager.OperationalMappingsPath))
        {
            opDoc = await manager.LoadOperationalMappingsAsync();
            opConfig = opDoc.Value;
        }
        else
        {
            opConfig = LoadTemplateOrDefault<OperationalMappingsConfig>(configDir, "operational-mappings.template.json") ?? new OperationalMappingsConfig();
            opDoc = await manager.SaveOperationalMappingsAsync(opConfig, expectedHash: null, operatorSam: sessionContext.OperatorSam);
        }

        return (secConfig, opConfig, secDoc, opDoc, manager);
    }

    private static T? LoadTemplateOrDefault<T>(string configDir, string templateFileName)
    {
        var candidate = Path.Combine(configDir, templateFileName);
        if (!File.Exists(candidate))
        {
            return default;
        }

        var json = File.ReadAllText(candidate);
        return JsonSerializer.Deserialize<T>(json, WorkbenchJsonOptions.ConfigJsonOptions);
    }

    private static string ResolveConfigDirectory(string baseDir)
    {
        var localConfig = Path.Combine(baseDir, "config");
        if (Directory.Exists(localConfig))
        {
            return localConfig;
        }

        var repoConfig = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "..", "config"));
        return Directory.Exists(repoConfig) ? repoConfig : localConfig;
    }

    private static string ResolvePluginsDirectory(string baseDir)
    {
        var localPlugins = Path.Combine(baseDir, "plugins");
        if (Directory.Exists(localPlugins))
        {
            return localPlugins;
        }

        var repoPlugins = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "..", "plugins"));
        return Directory.Exists(repoPlugins) ? repoPlugins : localPlugins;
    }

    private static string ResolveWritableLogDirectory(string configuredDir, string baseDir)
    {
        try
        {
            Directory.CreateDirectory(configuredDir);
            return configuredDir;
        }
        catch
        {
            var fallback = Path.Combine(baseDir, "logs");
            Directory.CreateDirectory(fallback);
            return fallback;
        }
    }
}
