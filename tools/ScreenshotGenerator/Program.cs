using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Workbench.App;
using Workbench.App.Mvvm;
using Workbench.App.Services;
using Workbench.App.ViewModels;
using Workbench.App.Views;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Workbench.Core.Config;
using Workbench.Core.Topology;

namespace ScreenshotGenerator;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var outputDir = args.Length > 0
            ? Path.GetFullPath(args[0])
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs-site", "static", "img", "screenshots"));

        Directory.CreateDirectory(outputDir);

        var tempDir = Path.Combine(Path.GetTempPath(), $"WorkbenchScreenshots_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            RunGeneration(outputDir, tempDir);
            Console.WriteLine($"Generated all 15 annotated WPF screenshots in: {outputDir}");
            return 0;
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }

    private static T Await<T>(Task<T> task)
    {
        Await((Task)task);
        return task.GetAwaiter().GetResult();
    }

    private static void Await(Task task)
    {
        if (task.IsCompleted)
        {
            task.GetAwaiter().GetResult();
            return;
        }

        var dispatcher = Dispatcher.CurrentDispatcher;
        var frame = new DispatcherFrame();
        _ = task.ContinueWith(
            _ => dispatcher.BeginInvoke(() => frame.Continue = false),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }

    private static void RunGeneration(string outputDir, string tempDir)
    {
        var app = new Application();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Workbench.App;component/Themes/DarkTheme.xaml", UriKind.Relative)
        });
        // Native DarkTheme.xaml ControlTemplates handle TabItem and ComboBox contrast cleanly.
        app.Resources["BoolToVisibility"] = new BoolToVisibilityConverter();
        app.Resources["InverseBoolToVisibility"] = new InverseBoolToVisibilityConverter();
        app.Resources["InverseBool"] = new InverseBoolConverter();
        app.Resources["StatusToBrush"] = new StatusToBrushConverter();
        app.Resources["NullOrEmptyToVisibility"] = new NullOrEmptyToVisibilityConverter();

        using var configManager = new ConfigManager(tempDir, enableFileWatcher: false);

        var coreSecurity = BuildDemoCoreSecurity();
        var operationalMappings = BuildDemoOperationalMappings();

        // Create two initial backups so History & Rollback shows realistic revisions
        var secDoc = Await(configManager.SaveCoreSecurityAsync(coreSecurity, expectedHash: null, isLeadAdmin: true, operatorSam: @"CORP\jsmith.lead"));
        var opDoc = Await(configManager.SaveOperationalMappingsAsync(operationalMappings, expectedHash: null, operatorSam: @"CORP\jsmith.lead"));
        opDoc = Await(configManager.SaveOperationalMappingsAsync(operationalMappings with
        {
            Cucm = operationalMappings.Cucm with { TriggerLdapSyncOnProvision = false }
        }, expectedHash: opDoc.ContentHash, operatorSam: @"CORP\mgarcia"));
        opDoc = Await(configManager.SaveOperationalMappingsAsync(operationalMappings, expectedHash: opDoc.ContentHash, operatorSam: @"CORP\jsmith.lead"));

        var plugins = BuildDemoPlugins();
        var pluginService = new DemoPluginExecutionService();
        var fileDialogService = new DemoFileDialogService();
        var clipboardService = new DemoClipboardService();
        var countdownTimer = new DemoCountdownTimer();
        var adBrowserService = new DemoAdBrowserService();

        var leadSession = new DemoUserSessionContext(
            operatorUpn: "jane.smith.lead@example.local",
            operatorSam: @"CORP\jsmith.lead",
            rdpSessionId: 4,
            machineName: "JUMPBOX-01",
            groups: [@"CORP\SG-IT-LeadAdmins", @"CORP\SG-IT-Tier2Operators", @"CORP\SG-IT-DhcpAdmins", @"CORP\SG-IT-LapsDecryptors"]);

        var mainVm = new MainViewModel(
            configManager,
            coreSecurity,
            operationalMappings,
            secDoc,
            opDoc,
            plugins,
            pluginService,
            fileDialogService,
            clipboardService,
            countdownTimer,
            adBrowserService,
            leadSession,
            topologyService: new DemoAdTopologyService());

        var window = new MainWindow
        {
            DataContext = mainVm,
            Width = 1360,
            Height = 860,
            Left = -10000,
            Top = -10000,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };

        window.Show();
        FlushDispatcher();

        var mainTabs = FindDescendant<TabControl>(window)!;

        // =========================================================================
        // 01: Main Shell Overview (Tab 1 populated + Config Reload Banner + Console)
        // =========================================================================
        mainTabs.SelectedIndex = 0;
        TriggerReloadBanner(mainVm, configManager.OperationalMappingsPath, outOfBand: false);
        mainVm.BulkUsers.ClassId = "26-04A";
        mainVm.BulkUsers.PastedRosterText = string.Join(Environment.NewLine,
            "1234567890\tAlice\tJohnson\tSgt\tActive",
            "2345678901\tCarlos\tMendez\tCpl\tActive",
            "3456789012\tPriya\tPatel\tCIV\tCivilian");
        mainVm.BulkUsers.ParsePastedRoster();
        Await(mainVm.BulkUsers.RunDryRunAsync());
        mainVm.ActionConsole.IsExpanded = true;
        FlushDispatcher();

        CaptureAnnotated(window, Path.Combine(outputDir, "01-main-shell-overview.png"),
        [
            AnchorByText(window, window, "Admin: jane.smith.lead@example.local", "1", AnchorCorner.BottomLeft, -8, 8),
            AnchorByText(window, window, "Light Theme", "2", AnchorCorner.TopLeft, -10, 4),
            AnchorByText(window, window, "Reload Config", "3", AnchorCorner.BottomLeft, -10, 4),
            AnchorControl(window, mainTabs, "4", AnchorCorner.TopLeft, 8, -4),
            AnchorByText(window, window, "LIVE ACTION CONSOLE", "5", AnchorCorner.TopLeft, -10, -4),
            AnchorByText(window, window, "Copy CorrelationId", "6", AnchorCorner.TopRight, 8, -4),
            AnchorByPredicate<DataGrid>(window, window, g => Math.Abs(g.Height - 165) < 1, "7", AnchorCorner.TopRight, -20, 14)
        ]);

        // Hide banner for clean operational screenshots
        mainVm.DismissReloadBannerCommand.Execute(null);
        FlushDispatcher();

        // =========================================================================
        // 02: Bulk Class Provisioning (Users) — Pre-Flight Dry-Run with SAM+ Badge
        // =========================================================================
        mainTabs.SelectedIndex = 0;
        mainVm.BulkUsers.ClassId = "26-04A";
        mainVm.BulkUsers.PastedRosterText = string.Join(Environment.NewLine,
            "1234567890\tAlice\tJohnson\tSgt\tActive",
            "2345678901\tCarlos\tMendez\tCpl\tActive",
            "3456789012\tDavid\tAnderson-Williams\tSgt\tReserve",
            "4567890123\tPriya\tPatel\tCIV\tCivilian");
        mainVm.BulkUsers.ParsePastedRoster();
        Await(mainVm.BulkUsers.RunDryRunAsync());
        mainVm.ActionConsole.IsExpanded = false;
        FlushDispatcher();

        var bulkView = FindDescendant<BulkUsersView>(window)!;
        CaptureAnnotated(window, Path.Combine(outputDir, "02-bulk-users-dryrun.png"),
        [
            AnchorByText(window, bulkView, "Course", "1", AnchorCorner.TopLeft, -6, -4),
            AnchorByText(window, bulkView, "Target Services", "2", AnchorCorner.TopLeft, -8, -4),
            AnchorByText(window, bulkView, "Drag & Drop .xlsx or .csv Roster Here", "3", AnchorCorner.TopLeft, -10, -6),
            AnchorControl(window, FindDescendant<DataGrid>(bulkView)!, "4", AnchorCorner.TopLeft, -6, 14),
            AnchorByText(window, bulkView, "Pre-Flight Dry-Run", "5", AnchorCorner.TopLeft, -10, -6),
            AnchorByText(window, bulkView, "Blocking Errors: 0", "6", AnchorCorner.TopLeft, -8, -6)
        ]);

        // =========================================================================
        // 03: Computer Lifecycle — Quick Serial Paste / Barcode Mode
        // =========================================================================
        mainTabs.SelectedIndex = 1;
        mainVm.ComputerLifecycle.InputMode = ComputerInputMode.QuickSerialPaste;
        mainVm.ComputerLifecycle.SelectedRoom = operationalMappings.Rooms[0];
        mainVm.ComputerLifecycle.ClassId = "26-04A";
        mainVm.ComputerLifecycle.RawSerialPasteText = string.Join(Environment.NewLine,
            "5CG3421A9B",
            "5CG3421C4D",
            "5CG3421E7F",
            "BAD");
        Await(mainVm.ComputerLifecycle.RunDryRunAsync());
        FlushDispatcher();

        var compView = FindDescendant<ComputerLifecycleView>(window)!;
        var compGrids = FindAllDescendants<DataGrid>(compView);
        CaptureAnnotated(window, Path.Combine(outputDir, "03-computer-lifecycle-serial.png"),
        [
            AnchorByText(window, compView, "Spreadsheet Upload", "1", AnchorCorner.TopLeft, -8, -6),
            AnchorByText(window, compView, "Room #", "2", AnchorCorner.TopLeft, -8, -4),
            AnchorByText(window, compView, "Paste Full Serial Numbers (1 per line)", "3", AnchorCorner.TopLeft, -8, -4),
            AnchorControl(window, compGrids[0], "4", AnchorCorner.TopRight, -18, 12),
            AnchorControl(window, compGrids[1], "5", AnchorCorner.TopLeft, -6, 14),
            AnchorByText(window, compView, "Execute Computer Lifecycle", "6", AnchorCorner.TopLeft, -10, -8)
        ]);

        // =========================================================================
        // 04: Computer Lifecycle — Rebuild Existing Room & BitLocker Purge Warning
        // =========================================================================
        mainVm.ComputerLifecycle.InputMode = ComputerInputMode.RebuildExistingRoom;
        mainVm.ComputerLifecycle.SelectedRoom = operationalMappings.Rooms[0];
        Await(mainVm.ComputerLifecycle.RunDryRunAsync());
        FlushDispatcher();

        compGrids = FindAllDescendants<DataGrid>(compView);
        CaptureAnnotated(window, Path.Combine(outputDir, "04-computer-lifecycle-rebuild.png"),
        [
            AnchorByText(window, compView, "Rebuild Existing Room", "1", AnchorCorner.TopLeft, -8, -6),
            AnchorByTextPrefix(window, compView, "Rebuild Existing Room mode queries", "2", AnchorCorner.TopLeft, -10, -4),
            AnchorControl(window, compGrids[1], "3", AnchorCorner.TopLeft, -6, 14),
            AnchorByTextPrefix(window, compView, "BitLocker Child Objects to Purge:", "4", AnchorCorner.TopLeft, -8, -6),
            AnchorByText(window, compView, "Execute Computer Lifecycle", "5", AnchorCorner.TopLeft, -10, -8)
        ]);

        // =========================================================================
        // 05: Recovery Vault — Masked Secret + Reason/Ticket Gate
        // =========================================================================
        mainTabs.SelectedIndex = 2;
        mainVm.RecoveryVault.SearchMode = RecoverySearchMode.ComputerName;
        mainVm.RecoveryVault.SearchQuery = "CRSA-WKS-1A9B";
        mainVm.RecoveryVault.ReasonTicket = "INC-2026-0418";
        Await(mainVm.RecoveryVault.SearchAsync());
        FlushDispatcher();

        var vaultView = FindDescendant<RecoveryVaultView>(window)!;
        CaptureAnnotated(window, Path.Combine(outputDir, "05-recovery-vault-masked.png"),
        [
            AnchorByText(window, vaultView, "8-Char BitLocker Key ID", "1", AnchorCorner.TopRight, 12, 2),
            AnchorByText(window, vaultView, "Mandatory Reason / Ticket # (Required for Reveal & Copy)", "2", AnchorCorner.TopLeft, -8, -4),
            AnchorByText(window, vaultView, "Search Vault", "3", AnchorCorner.TopLeft, -8, -8),
            AnchorControl(window, FindDescendant<DataGrid>(vaultView)!, "4", AnchorCorner.TopLeft, -6, 14),
            AnchorByText(window, vaultView, "Reveal", "5", AnchorCorner.TopLeft, -10, -6)
        ]);

        // =========================================================================
        // 06: Recovery Vault — Revealed Secret & 30s Auto-Clear Countdown
        // =========================================================================
        mainVm.RecoveryVault.RevealCommand.Execute(null);
        mainVm.RecoveryVault.CopySecretCommand.Execute(null);
        countdownTimer.StepTicks(4);
        mainVm.ActionConsole.IsExpanded = true;
        FlushDispatcher();

        CaptureAnnotated(window, Path.Combine(outputDir, "06-recovery-vault-revealed.png"),
        [
            AnchorByTextPrefix(window, vaultView, "Protected Secret Value", "1", AnchorCorner.TopLeft, -8, -6),
            AnchorByTextPrefix(window, vaultView, "Copied to clipboard", "2", AnchorCorner.BottomRight, 125, -4),
            AnchorByText(window, vaultView, "Clear Now", "3", AnchorCorner.TopLeft, -8, -8),
            AnchorByText(window, window, "LIVE ACTION CONSOLE", "4", AnchorCorner.TopLeft, -10, -4)
        ]);

        mainVm.RecoveryVault.ClearClipboardCommand.Execute(null);
        mainVm.RecoveryVault.RevealCommand.Execute(null); // Toggle back to masked
        mainVm.ActionConsole.IsExpanded = false;
        FlushDispatcher();

        // =========================================================================
        // 07: Instructor 8811 Room Swap — Dry-Run Preview
        // =========================================================================
        mainTabs.SelectedIndex = 3;
        mainVm.RoomSwap.IsSingleMoveMode = true;
        mainVm.RoomSwap.SelectedInstructor = operationalMappings.Cucm.Instructors[0];
        mainVm.RoomSwap.DestinationRoom = operationalMappings.Rooms[1];
        Await(mainVm.RoomSwap.RunDryRunAsync());
        FlushDispatcher();

        var swapView = FindDescendant<RoomSwapView>(window)!;
        CaptureAnnotated(window, Path.Combine(outputDir, "07-room-swap-preview.png"),
        [
            AnchorByText(window, swapView, "Assign Instructor to Room 8811", "1", AnchorCorner.TopLeft, -8, -6),
            AnchorByTextPrefix(window, swapView, "Configured CUCM Swap Mode:", "2", AnchorCorner.TopLeft, -10, -4),
            AnchorByText(window, swapView, "Auto-Resolved 8811 SEP<MAC>", "3", AnchorCorner.TopLeft, -8, -4),
            AnchorByText(window, swapView, "Dry-Run Preview", "4", AnchorCorner.TopLeft, -10, -6),
            AnchorByText(window, swapView, "Execute 8811 Swap", "5", AnchorCorner.TopLeft, -10, -8)
        ]);

        // =========================================================================
        // 08: Settings & Mappings — Rooms & 8811 Hardware
        // =========================================================================
        mainTabs.SelectedIndex = 6;
        FlushDispatcher();
        var settingsView = FindDescendant<SettingsView>(window)!;
        var settingsSubTabs = FindDescendant<TabControl>(settingsView)!;
        settingsSubTabs.SelectedIndex = 1; // Rooms & 8811 Hardware
        mainVm.Settings.IsHistoryDrawerOpen = false;
        FlushDispatcher();

        var activeGrid = FindVisibleDescendant<DataGrid>(settingsSubTabs)!;
        CaptureAnnotated(window, Path.Combine(outputDir, "08-settings-rooms-cucm.png"),
        [
            AnchorByText(window, settingsView, "Rooms & 8811 Hardware", "1", AnchorCorner.TopLeft, -6, -6),
            AnchorControl(window, activeGrid, "2", AnchorCorner.TopLeft, -6, 14),
            AnchorByText(window, settingsView, "Add Room", "3", AnchorCorner.TopLeft, -8, -8),
            AnchorByText(window, settingsView, "Save Operational Mappings", "4", AnchorCorner.TopLeft, -10, -8)
        ]);

        // =========================================================================
        // 09: Settings & Mappings — CUCM DN Pools + History & 1-Click Rollback
        // =========================================================================
        settingsSubTabs.SelectedIndex = 2; // CUCM & DN Pools
        mainVm.Settings.IsHistoryDrawerOpen = true;
        mainVm.Settings.RefreshBackups();
        if (mainVm.Settings.Backups.Count > 0)
        {
            mainVm.Settings.SelectedBackup = mainVm.Settings.Backups[0];
        }
        FlushDispatcher();

        var cucmGrid = FindVisibleDescendant<DataGrid>(settingsSubTabs)!;
        CaptureAnnotated(window, Path.Combine(outputDir, "09-settings-history-rollback.png"),
        [
            AnchorByText(window, settingsView, "CUCM & DN Pools", "1", AnchorCorner.TopLeft, -6, -6),
            AnchorControl(window, cucmGrid, "2", AnchorCorner.TopLeft, -6, 14),
            AnchorByText(window, settingsView, "Config Backups (1-Click Rollback)", "3", AnchorCorner.TopLeft, -10, -6),
            AnchorByText(window, settingsView, "1-Click Rollback Selected", "4", AnchorCorner.TopLeft, -10, -6)
        ]);

        // =========================================================================
        // 10: Settings & Mappings — Core Security Sub-Tab (Standard IT Admin Read-Only Lock)
        // =========================================================================
        mainVm.Settings.IsHistoryDrawerOpen = false;
        var standardItSession = new DemoUserSessionContext(
            operatorUpn: "alex.rivera@example.local",
            operatorSam: @"CORP\arivera",
            rdpSessionId: 7,
            machineName: "JUMPBOX-01",
            groups: [@"CORP\SG-IT-Tier2Operators"]);

        var opMainVm = new MainViewModel(
            configManager,
            coreSecurity,
            operationalMappings,
            secDoc,
            opDoc,
            plugins,
            pluginService,
            fileDialogService,
            clipboardService,
            countdownTimer,
            adBrowserService,
            standardItSession);

        var opWindow = new MainWindow
        {
            DataContext = opMainVm,
            Width = 1360,
            Height = 860,
            Left = -10000,
            Top = -10000,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };

        opWindow.Show();
        FlushDispatcher();

        var opMainTabs = FindDescendant<TabControl>(opWindow)!;
        opMainTabs.SelectedIndex = 6;
        FlushDispatcher();
        var opSettingsView = FindDescendant<SettingsView>(opWindow)!;
        var opSubTabs = FindDescendant<TabControl>(opSettingsView)!;
        opSubTabs.SelectedIndex = 4; // Core Security
        opMainVm.Settings.TestDcConnectionCommand.Execute(null);
        FlushDispatcher();

        CaptureAnnotated(opWindow, Path.Combine(outputDir, "10-settings-core-security-locked.png"),
        [
            AnchorByText(opWindow, opSettingsView, "Core Security", "1", AnchorCorner.TopLeft, -6, -6),
            AnchorByTextPrefix(opWindow, opSettingsView, "READ-ONLY: Core Security settings", "2", AnchorCorner.TopLeft, -10, -6),
            AnchorByText(opWindow, opSettingsView, "Domain FQDN", "3", AnchorCorner.TopLeft, -8, -4),
            AnchorByText(opWindow, opSettingsView, "Test DC Connection", "4", AnchorCorner.TopLeft, -10, -8),
            AnchorByText(opWindow, opSettingsView, "Save Core Security", "5", AnchorCorner.TopLeft, -10, -8)
        ]);

        // =========================================================================
        // 11: Tab 5 — GPO Inspector (Read-Only)
        // =========================================================================
        mainTabs.SelectedIndex = 4;
        FlushDispatcher();
        mainVm.GpoInspector.ObjectTarget = "alex.miller";
        mainVm.GpoInspector.IsObjectLookupMode = true;
        Await(mainVm.GpoInspector.RunCommand.ExecuteAsync());
        FlushDispatcher();
        var gpoView = FindDescendant<GpoInspectorView>(window)!;
        CaptureAnnotated(window, Path.Combine(outputDir, "11-gpo-inspector.png"),
        [
            AnchorByText(window, gpoView, "READ-ONLY", "1", AnchorCorner.TopLeft, -6, -6),
            AnchorByText(window, gpoView, "Inspect GPO Precedence", "2", AnchorCorner.TopLeft, -6, -6)
        ]);

        // =========================================================================
        // 12: Tab 6 Sub-tab 1 — DNS Explorer (Read-Only)
        // =========================================================================
        mainTabs.SelectedIndex = 5;
        mainVm.NetworkDiagnostics.SelectedSubTabIndex = 0;
        FlushDispatcher();
        mainVm.NetworkDiagnostics.DnsQuery = "prga";
        Await(mainVm.NetworkDiagnostics.SearchDnsCommand.ExecuteAsync());
        Await(mainVm.NetworkDiagnostics.CheckPtrMismatchCommand.ExecuteAsync());
        FlushDispatcher();
        var netView = FindDescendant<NetworkDiagnosticsView>(window)!;
        CaptureAnnotated(window, Path.Combine(outputDir, "12-dns-explorer.png"),
        [
            AnchorByText(window, netView, "DNS Records Explorer", "1", AnchorCorner.TopLeft, -6, -6),
            AnchorByText(window, netView, "Search Records", "2", AnchorCorner.TopLeft, -6, -6)
        ]);

        // =========================================================================
        // 13: Tab 6 Sub-tab 2 — DHCP Scopes & Leases
        // =========================================================================
        mainVm.NetworkDiagnostics.SelectedSubTabIndex = 1;
        FlushDispatcher();
        Await(mainVm.NetworkDiagnostics.LoadScopeDashboardCommand.ExecuteAsync());
        Await(mainVm.NetworkDiagnostics.SearchLeasesCommand.ExecuteAsync());
        FlushDispatcher();
        CaptureAnnotated(window, Path.Combine(outputDir, "13-dhcp-dashboard.png"),
        [
            AnchorByText(window, netView, "Load Scopes", "1", AnchorCorner.TopLeft, -6, -6),
            AnchorByText(window, netView, "Execute Write", "2", AnchorCorner.TopLeft, -6, -6)
        ]);

        // =========================================================================
        // 14: Tab 6 Sub-tab 3 — 360° Host Lookup
        // =========================================================================
        mainVm.NetworkDiagnostics.SelectedSubTabIndex = 2;
        FlushDispatcher();
        mainVm.NetworkDiagnostics.HostLookupQuery = "PRGA-WKS-0042";
        Await(mainVm.NetworkDiagnostics.RunHostLookupCommand.ExecuteAsync());
        FlushDispatcher();
        CaptureAnnotated(window, Path.Combine(outputDir, "14-host-lookup-360.png"),
        [
            AnchorByText(window, netView, "Run Parallel Lookup", "1", AnchorCorner.TopLeft, -6, -6),
            AnchorByText(window, netView, "Open in Recovery Vault →", "2", AnchorCorner.TopLeft, -6, -6)
        ]);

        // =========================================================================
        // 15: Tab 7 — Clear-Box Settings (4 Cards + Sync AD Health)
        // =========================================================================
        mainTabs.SelectedIndex = 6;
        FlushDispatcher();
        var clearSettingsView = FindDescendant<SettingsView>(window)!;
        var clearSubTabs = FindDescendant<TabControl>(clearSettingsView)!;
        clearSubTabs.SelectedIndex = 0; // Clear-Box Courses & OUs
        FlushDispatcher();
        Await(mainVm.Settings.SyncAdHealthAsync());
        FlushDispatcher();
        CaptureAnnotated(window, Path.Combine(outputDir, "15-settings-clear-box.png"),
        [
            AnchorByText(window, clearSettingsView, "Box 1 — Target Accounts Parent OU", "1", AnchorCorner.TopLeft, -6, -6),
            AnchorByText(window, clearSettingsView, "Box 3 — Default Security Groups (Any OU Tree)", "2", AnchorCorner.TopLeft, -6, -6),
            AnchorByText(window, clearSettingsView, "Sync AD Health", "3", AnchorCorner.TopLeft, -6, -6)
        ]);

        opWindow.Close();
        window.Close();
        FlushDispatcher();
    }

    private static void TriggerReloadBanner(MainViewModel mainVm, string filePath, bool outOfBand)
    {
        var method = typeof(MainViewModel).GetMethod("OnConfigFileChanged", BindingFlags.Instance | BindingFlags.NonPublic);
        var args = new ConfigChangedEventArgs(
            ConfigTier.OperationalMappings,
            filePath,
            "sha256-demo-hash",
            outOfBand);
        method?.Invoke(mainVm, [null, args]);
    }

    private enum AnchorCorner
    {
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight
    }

    private sealed record CalloutSpec(Point Center, string Label);

    private static CalloutSpec AnchorControl(Visual root, FrameworkElement? element, string label, AnchorCorner corner, double dx, double dy)
    {
        if (element is null || !element.IsVisible)
        {
            return new CalloutSpec(new Point(40, 40), label);
        }

        var origin = element.TransformToAncestor(root).Transform(new Point(0, 0));
        var x = corner is AnchorCorner.TopRight or AnchorCorner.BottomRight
            ? origin.X + element.ActualWidth
            : origin.X;
        var y = corner is AnchorCorner.BottomLeft or AnchorCorner.BottomRight
            ? origin.Y + element.ActualHeight
            : origin.Y;

        return new CalloutSpec(new Point(
            Math.Clamp(x + dx, 18, 1342),
            Math.Clamp(y + dy, 18, 842)), label);
    }

    private static void ApplyScreenshotReadabilityStyles(ResourceDictionary resources)
    {
        var darkText = new SolidColorBrush(Color.FromRgb(17, 24, 39));
        darkText.Freeze();
        var selectedTabBg = new SolidColorBrush(Color.FromRgb(47, 129, 247)); // #2F81F7
        selectedTabBg.Freeze();
        var whiteBrush = new SolidColorBrush(Colors.White);
        whiteBrush.Freeze();
        var selectedRowBg = new SolidColorBrush(Color.FromRgb(30, 58, 95));
        selectedRowBg.Freeze();
        var primaryText = new SolidColorBrush(Color.FromRgb(230, 237, 243));
        primaryText.Freeze();

        // Keep native light ComboBox text sharp and dark so Course / Room / Instructor selections read clearly
        var comboStyle = new Style(typeof(ComboBox), resources[typeof(ComboBox)] as Style);
        comboStyle.Setters.Add(new Setter(Control.ForegroundProperty, darkText));
        var comboTextStyle = new Style(typeof(TextBlock));
        comboTextStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, darkText));
        comboStyle.Resources.Add(typeof(TextBlock), comboTextStyle);
        resources[typeof(ComboBox)] = comboStyle;

        // High-contrast selected DataGrid row (dark navy highlight with crisp light text)
        resources[SystemColors.HighlightBrushKey] = selectedRowBg;
        resources[SystemColors.HighlightTextBrushKey] = whiteBrush;
        resources[SystemColors.InactiveSelectionHighlightBrushKey] = selectedRowBg;
        resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = primaryText;

        // Make selected TabItem crisp dark text against light active tab pill (Aero2 default template)
        var tabStyle = new Style(typeof(TabItem), resources[typeof(TabItem)] as Style);
        var selectedTrigger = new Trigger { Property = TabItem.IsSelectedProperty, Value = true };
        selectedTrigger.Setters.Add(new Setter(Control.ForegroundProperty, darkText));
        selectedTrigger.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.Bold));
        tabStyle.Triggers.Add(selectedTrigger);
        resources[typeof(TabItem)] = tabStyle;
    }

    private static CalloutSpec AnchorByText(Visual root, DependencyObject searchScope, string exactText, string label, AnchorCorner corner, double dx, double dy)
    {
        var el = FindVisibleElementByText(searchScope, t => string.Equals(t, exactText, StringComparison.Ordinal));
        return AnchorControl(root, el, label, corner, dx, dy);
    }

    private static CalloutSpec AnchorByTextPrefix(Visual root, DependencyObject searchScope, string prefix, string label, AnchorCorner corner, double dx, double dy)
    {
        var el = FindVisibleElementByText(searchScope, t => t.StartsWith(prefix, StringComparison.Ordinal));
        return AnchorControl(root, el, label, corner, dx, dy);
    }

    private static CalloutSpec AnchorByPredicate<T>(Visual root, DependencyObject searchScope, Func<T, bool> predicate, string label, AnchorCorner corner, double dx, double dy)
        where T : FrameworkElement
    {
        var el = FindAllDescendants<T>(searchScope).FirstOrDefault(x => x.IsVisible && predicate(x));
        return AnchorControl(root, el, label, corner, dx, dy);
    }

    private static void CaptureAnnotated(Window window, string outputPath, IReadOnlyList<CalloutSpec> callouts)
    {
        FlushDispatcher();
        // Native theme templates render high-contrast text without runtime visual-tree overrides.
        FlushDispatcher();

        var width = (int)Math.Ceiling(window.ActualWidth);
        var height = (int)Math.Ceiling(window.ActualHeight);

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(window);

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(rtb, new Rect(0, 0, width, height));

            var fillBrush = new SolidColorBrush(Color.FromRgb(245, 158, 11)); // Amber #F59E0B
            fillBrush.Freeze();
            var borderPen = new Pen(Brushes.White, 2.5);
            borderPen.Freeze();
            var shadowBrush = new SolidColorBrush(Color.FromArgb(145, 0, 0, 0));
            shadowBrush.Freeze();
            var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var textBrush = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            textBrush.Freeze();

            foreach (var callout in callouts)
            {
                const double radius = 13.0;
                dc.DrawEllipse(shadowBrush, null, new Point(callout.Center.X + 1.5, callout.Center.Y + 2), radius, radius);
                dc.DrawEllipse(fillBrush, borderPen, callout.Center, radius, radius);

                var ft = new FormattedText(
                    callout.Label,
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    typeface,
                    13,
                    textBrush,
                    1.0);

                dc.DrawText(ft, new Point(
                    callout.Center.X - (ft.Width / 2.0),
                    callout.Center.Y - (ft.Height / 2.0) - 0.5));
            }
        }

        var finalBitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        finalBitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(finalBitmap));
        using var fs = File.Create(outputPath);
        encoder.Save(fs);
    }

    private static void FlushDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.ApplicationIdle,
            new DispatcherOperationCallback(_ =>
            {
                frame.Continue = false;
                return null;
            }),
            null);
        Dispatcher.PushFrame(frame);
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
        => FindAllDescendants<T>(root).FirstOrDefault();

    private static T? FindVisibleDescendant<T>(DependencyObject root) where T : UIElement
        => FindAllDescendants<T>(root).FirstOrDefault(x => x.IsVisible);

    private static List<T> FindAllDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        var list = new List<T>();
        Traverse(root, d =>
        {
            if (d is T match)
            {
                list.Add(match);
            }
        });
        return list;
    }

    private static FrameworkElement? FindVisibleElementByText(DependencyObject root, Func<string, bool> matcher)
    {
        FrameworkElement? match = null;
        Traverse(root, d =>
        {
            if (match is not null)
            {
                return;
            }

            if (d is TextBlock tb && tb.IsVisible && matcher(tb.Text ?? string.Empty))
            {
                match = tb;
                return;
            }

            if (d is ContentControl cc && cc.IsVisible && cc.Content is string contentText && matcher(contentText))
            {
                match = cc;
            }
        });
        return match;
    }

    private static void ApplyVisualContrastFix(DependencyObject root)
    {
        var darkText = new SolidColorBrush(Color.FromRgb(17, 24, 39));
        darkText.Freeze();
        var mutedLight = new SolidColorBrush(Color.FromRgb(139, 148, 158));
        mutedLight.Freeze();

        Traverse(root, d =>
        {
            if (d is TabItem tab)
            {
                var targetBrush = tab.IsSelected ? darkText : mutedLight;
                Traverse(tab, child =>
                {
                    if (child is TextBlock tb)
                    {
                        tb.Foreground = targetBrush;
                    }
                });
            }
            else if (d is ComboBox combo && combo.IsVisible)
            {
                Traverse(combo, child =>
                {
                    if (child is TextBlock tb)
                    {
                        tb.Foreground = darkText;
                    }
                });
            }
        });
    }

    private static void Traverse(DependencyObject current, Action<DependencyObject> visitor)
    {
        visitor(current);
        var count = VisualTreeHelper.GetChildrenCount(current);
        for (var i = 0; i < count; i++)
        {
            Traverse(VisualTreeHelper.GetChild(current, i), visitor);
        }
    }

    private static CoreSecurityConfig BuildDemoCoreSecurity() => new()
    {
        SchemaVersion = "2.0",
        Environment = new EnvironmentSecurityConfig
        {
            DomainFqdn = "corp.example.local",
            DomainNetBios = "CORP",
            SiteCode = "SITE01",
            DomainControllers = ["dc01.corp.example.local"],
            DnsServers = ["dns01.corp.example.local"],
            DhcpServers = ["dhcp01.corp.example.local"],
            AllowedCodeSigningThumbprints = ["A1B2C3D4E5F60123456789ABCDEF0123456789AB"],
            RequireAuthenticodeForPlugins = true,
            RequireTimestampOnSignature = true,
            ExchangeEndpointFqdn = "exch01.corp.example.local",
            RequireValidTlsCert = true,
            CucmEndpointFqdn = "cucm01.corp.example.local",
            CucmSecretFilePath = @"C:\ProgramData\MCCES-IT-TOOLS\Secrets\cucm-axl.dpapi",
            CucmProtectionDescriptor = @"LOCAL=machine OR SID=S-1-5-32-544"
        },
        Rbac = new RbacConfig
        {
            LeadAdminGroupName = @"CORP\SG-IT-LeadAdmins",
            LeadAdminGroups = [@"CORP\SG-IT-LeadAdmins"],
            ItAdminGroups = [@"CORP\SG-IT-Tier1Admins", @"CORP\SG-IT-Tier2Operators", @"CORP\SG-IT-LeadAdmins"],
            Matrix = new GranularRbacMatrixConfig
            {
                LapsDecrypt = [@"CORP\SG-IT-LeadAdmins", @"CORP\SG-IT-LapsDecryptors"],
                DhcpWrite = [@"CORP\SG-IT-LeadAdmins", @"CORP\SG-IT-DhcpAdmins"],
                CreateSubOu = [@"CORP\SG-IT-LeadAdmins", @"CORP\SG-IT-AccountAdmins"],
                BitLockerPinReset = [@"CORP\SG-IT-LeadAdmins", @"CORP\SG-IT-ComputerAdmins"]
            }
        },
        Audit = new AuditLoggingConfig
        {
            LogDirectory = @"C:\ProgramData\MCCES-IT-TOOLS\Logs",
            EventLogName = "Application",
            EventLogSource = "MCCES-IT-TOOLS",
            WorkHoursStart = new TimeOnly(6, 30),
            WorkHoursEnd = new TimeOnly(18, 0)
        },
        ConfigRetention = new ConfigRetentionConfig
        {
            MaxBackupRevisions = 30
        }
    };

    private static OperationalMappingsConfig BuildDemoOperationalMappings() => new()
    {
        SchemaVersion = "2.0",
        NamingRules = new NamingRulesConfig
        {
            UpnFormatMode = "EnterpriseEmployeeId",
            UpnDomain = "corp.example.local",
            MaxSamAccountNameLength = 20,
            MaxComputerNameLength = 15,
            WorkstationInfix = "-WKS-",
            SerialSuffixLength = 4
        },
        Courses =
        [
            new CourseConfig
            {
                CourseCode = "PRGA",
                DisplayName = "Program-A (Division-Alpha)",
                TargetUserOuDn = "OU=Program-A,OU=Accounts,OU=Trainees,OU=Division-Alpha,OU=Operations,DC=corp,DC=example,DC=local",
                TargetUserOuGuid = Guid.Parse("11111111-1111-4111-8111-111111111101"),
                EnableDynamicChildOus = true,
                OffboardingTargetOuDn = "OU=PendingDeletion,OU=Admin,DC=corp,DC=example,DC=local",
                OffboardingTargetOuGuid = Guid.Parse("11111111-1111-4111-8111-111111111109"),
                DefaultSecurityGroups = ["SG-ProgramA-Trainees", "SG-LabPlatform-ProgramA-Trainees"],
                ExchangeDistributionGroup = "DL-ProgramA-Trainees@example.local",
                DefaultAccountExpirationDays = 90
            },
            new CourseConfig
            {
                CourseCode = "PRGB",
                DisplayName = "Program-B (Division-Alpha)",
                TargetUserOuDn = "OU=Quarantine-Users,DC=corp,DC=example,DC=local",
                TargetUserOuGuid = Guid.Parse("11111111-1111-4111-8111-111111111102"),
                EnableDynamicChildOus = true,
                OffboardingTargetOuDn = "OU=PendingDeletion,OU=Admin,DC=corp,DC=example,DC=local",
                DefaultSecurityGroups = ["SG-ProgramA-Staff"],
                ExchangeDistributionGroup = "DL-ProgramB-Trainees@example.local",
                DefaultAccountExpirationDays = 60
            }
        ],
        Rooms =
        [
            new RoomConfig
            {
                RoomCode = "LAB101",
                Building = "BLDG-100",
                SectionPrefix = "PRGA",
                TargetComputerOuDn = "OU=Program-A-Workstations,OU=Computers,OU=Trainees,OU=Division-Alpha,OU=Operations,DC=corp,DC=example,DC=local",
                TargetComputerOuGuid = Guid.Parse("33333333-3333-4333-8333-333333333301"),
                VlanName = "VLAN-LAB101",
                SeatCapacity = 30,
                InstructorPhoneMac = "SEP001122334455",
                CurrentInstructorName = "Miller Alex"
            },
            new RoomConfig
            {
                RoomCode = "LAB102",
                Building = "BLDG-100",
                SectionPrefix = "PRGB",
                TargetComputerOuDn = "OU=Quarantine-Computers,DC=corp,DC=example,DC=local",
                TargetComputerOuGuid = Guid.Parse("33333333-3333-4333-8333-333333333302"),
                VlanName = "VLAN-LAB102",
                SeatCapacity = 30,
                InstructorPhoneMac = "SEP001122334466",
                CurrentInstructorName = "Vacant"
            }
        ],
        Cucm = new CucmMappingsConfig
        {
            RoomSwapMode = "DirectAxlSwap",
            TriggerLdapSyncOnProvision = true,
            DnPools =
            [
                new DnPoolConfig
                {
                    PoolName = "Student-Jabber-Pool",
                    StartDn = 41000,
                    EndDn = 41499,
                    RoutePartition = "PT_Internal"
                },
                new DnPoolConfig
                {
                    PoolName = "Instructor-Podium-Pool",
                    StartDn = 42000,
                    EndDn = 42099,
                    RoutePartition = "PT_Internal"
                }
            ],
            Instructors =
            [
                new InstructorProfileConfig
                {
                    InstructorId = "INST01",
                    DisplayName = "Sgt Jordan Rivera",
                    Upn = "jordan.rivera@example.local",
                    Extension = "42012",
                    AssignedRoomCode = "LAB101"
                },
                new InstructorProfileConfig
                {
                    InstructorId = "INST02",
                    DisplayName = "SSgt Taylor Brooks",
                    Upn = "taylor.brooks@example.local",
                    Extension = "42015",
                    AssignedRoomCode = "LAB102"
                }
            ]
        },
        VaultRules = new VaultRulesConfig { ClipboardClearSeconds = 30, RequireReasonTicket = true }
    };

    private static IReadOnlyList<PluginManifest> BuildDemoPlugins() =>
    [
        new PluginManifest { Id = "Mod.ADUsers", Name = "Mod.ADUsers", Version = "2.0.1", ModulePath = @"plugins\Mod.ADUsers\Mod.ADUsers.psm1" },
        new PluginManifest { Id = "Mod.ADComputers", Name = "Mod.ADComputers", Version = "2.0.1", ModulePath = @"plugins\Mod.ADComputers\Mod.ADComputers.psm1" },
        new PluginManifest { Id = "Mod.ADRecovery", Name = "Mod.ADRecovery", Version = "2.0.1", ModulePath = @"plugins\Mod.ADRecovery\Mod.ADRecovery.psm1" },
        new PluginManifest { Id = "Mod.ADGPO", Name = "Mod.ADGPO", Version = "2.0.1", ModulePath = @"plugins\Mod.ADGPO\Mod.ADGPO.psm1", Capabilities = ["ReadOnly"] },
        new PluginManifest { Id = "Mod.DNS", Name = "Mod.DNS", Version = "2.0.1", ModulePath = @"plugins\Mod.DNS\Mod.DNS.psm1", Capabilities = ["ReadOnly"] },
        new PluginManifest { Id = "Mod.DHCP", Name = "Mod.DHCP", Version = "2.0.1", ModulePath = @"plugins\Mod.DHCP\Mod.DHCP.psm1" },
        new PluginManifest { Id = "Mod.Exchange", Name = "Mod.Exchange", Version = "2.0.1", ModulePath = @"plugins\Mod.Exchange\Mod.Exchange.psm1" },
        new PluginManifest { Id = "Mod.CiscoCUCM", Name = "Mod.CiscoCUCM", Version = "2.0.1", ModulePath = @"plugins\Mod.CiscoCUCM\Mod.CiscoCUCM.psm1" }
    ];

    private sealed class DemoAdTopologyService : IAdTopologyService
    {
        public Task<IReadOnlyList<AdObjectReference>> SearchOrganizationalUnitsAsync(string? domainFqdn, string? pinnedDcFqdn, string? searchFilter = null, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<AdObjectReference>>([]);
        public Task<IReadOnlyList<AdObjectReference>> SearchSecurityGroupsAsync(string? domainFqdn, string? pinnedDcFqdn, string? searchFilter = null, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<AdObjectReference>>([]);
        public Task<IReadOnlyList<AdChildOuItem>> GetChildOusAsync(string parentOuDn, string? pinnedDcFqdn, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AdChildOuItem>>([
                new AdChildOuItem("Cohort-01", "Cohort-01", $"OU=Cohort-01,{parentOuDn}", Guid.NewGuid()),
                new AdChildOuItem("Cohort-02", "Cohort-02", $"OU=Cohort-02,{parentOuDn}", Guid.NewGuid()),
                new AdChildOuItem("Cohort-01.5", "Overflow-Cohorts / Cohort-01.5", $"OU=Cohort-01.5,OU=Overflow-Cohorts,{parentOuDn}", Guid.NewGuid())
            ]);
        public Task<AdObjectReference> CreateSubOuAsync(string parentOuDn, string subOuName, string? pinnedDcFqdn, bool isAuthorized, string? operatorSam = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new AdObjectReference { DistinguishedName = $"OU={subOuName},{parentOuDn}", DisplayName = subOuName, ObjectGuid = Guid.NewGuid(), HealthStatus = AdReferenceHealthStatus.Synced });
        public Task<IReadOnlyList<AdHealthCheckResult>> SyncAdHealthAsync(OperationalMappingsConfig mappings, string? pinnedDcFqdn, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AdHealthCheckResult>>([
                new AdHealthCheckResult("CourseUserOu", "PRGA", new AdObjectReference { ObjectGuid = Guid.Parse("11111111-1111-4111-8111-111111111101"), DistinguishedName = "OU=Program-A-v2,OU=Accounts,OU=Trainees,OU=Division-Alpha,OU=Operations,DC=corp,DC=example,DC=local", HealthStatus = AdReferenceHealthStatus.PathDrift }, "OU renamed in AD — click Accept Updated Path."),
                new AdHealthCheckResult("CourseUserOu", "PRGB", new AdObjectReference { ObjectGuid = Guid.Parse("11111111-1111-4111-8111-111111111102"), DistinguishedName = "OU=Quarantine-Users,DC=corp,DC=example,DC=local", HealthStatus = AdReferenceHealthStatus.Synced }, "GUID path synced.")
            ]);
    }

    private sealed class DemoUserSessionContext(string operatorUpn, string operatorSam, int rdpSessionId, string machineName, string[] groups) : IUserSessionContext
    {
        public string OperatorUpn { get; } = operatorUpn;
        public string OperatorSam { get; } = operatorSam;
        public int RdpSessionId { get; } = rdpSessionId;
        public string MachineName { get; } = machineName;
        public bool IsMemberOfAnyGroup(IEnumerable<string> groupNames) =>
            groupNames.Any(req => groups.Contains(req, StringComparer.OrdinalIgnoreCase));
    }

    private sealed class DemoFileDialogService : IFileDialogService
    {
        public string? OpenRosterFile() => null;
    }

    private sealed class DemoClipboardService : IClipboardService
    {
        public void SetSecretText(string secretText, bool excludeFromHistory = true) { }
        public void SetPlainText(string text) { }
        public void Clear() { }
    }

    private sealed class DemoCountdownTimer : ICountdownTimer
    {
        public bool IsRunning { get; private set; }
        public event EventHandler? Tick;
        public void Start(TimeSpan interval) => IsRunning = true;
        public void Stop() => IsRunning = false;
        public void StepTicks(int count)
        {
            for (var i = 0; i < count; i++)
            {
                Tick?.Invoke(this, EventArgs.Empty);
            }
        }
        public void Dispose() => IsRunning = false;
    }

    private sealed class DemoAdBrowserService : IAdBrowserService
    {
        public Task<string?> BrowseDistinguishedNameAsync(AdObjectBrowseKind kind, string? domainFqdn, string? pinnedDcFqdn)
            => Task.FromResult<string?>("OU=Program-A,OU=Accounts,OU=Trainees,OU=Division-Alpha,OU=Operations,DC=corp,DC=example,DC=local");

        public Task<ConnectionTestResult> TestDomainControllerConnectionAsync(string? dcFqdn, CancellationToken cancellationToken = default)
            => Task.FromResult(new ConnectionTestResult(true, $"Connected to {dcFqdn} (LDAPS 636 TLS OK, 4 ms)."));

        public Task<ConnectionTestResult> TestCucmConnectionAsync(string? cucmEndpointFqdn, string? secretFilePath, CancellationToken cancellationToken = default)
            => Task.FromResult(new ConnectionTestResult(true, $"AXL 15.0 handshake verified against {cucmEndpointFqdn}:8443."));
    }

    private sealed class DemoPluginExecutionService : IPluginExecutionService
    {
        public IReadOnlyList<PluginManifest> DiscoverPlugins(string pluginsRootDirectory) => BuildDemoPlugins();

        public Task<IReadOnlyList<PluginStepResult>> RunPreFlightAsync(
            PluginManifest plugin,
            JobContext context,
            IReadOnlyList<object?>? items = null,
            object? config = null,
            CancellationToken cancellationToken = default)
        {
            var results = new List<PluginStepResult>();

            if (plugin.Id == "Mod.ADUsers" && items is not null)
            {
                var idx = 0;
                foreach (var obj in items.OfType<IDictionary<string, object?>>())
                {
                    idx++;
                    var first = obj["FirstName"]?.ToString() ?? "User";
                    var last = obj["LastName"]?.ToString() ?? "Student";
                    var edipi = obj["Edipi"]?.ToString() ?? "0000000000";
                    var rank = obj["Rank"]?.ToString() ?? "Sgt";
                    var comp = obj["Component"]?.ToString() ?? "Active";
                    var suffix = string.Equals(comp, "Civilian", StringComparison.OrdinalIgnoreCase) ? "117272" : "117274";
                    var isCollision = idx == 2;
                    var samBase = $"{first.ToLowerInvariant()}.{last.ToLowerInvariant()}";
                    if (samBase.Length > 20) samBase = samBase[..20];
                    var sam = isCollision ? $"{samBase}2" : samBase;

                    results.Add(new PluginStepResult
                    {
                        PluginId = plugin.Id,
                        StepName = "PreFlightUser",
                        Success = true,
                        Status = "OK",
                        EventId = isCollision ? 2002 : 2000,
                        Severity = isCollision ? AuditSeverity.Warning : AuditSeverity.Info,
                        Target = $"{last} {rank} {first}",
                        Message = isCollision
                            ? $"Collision detected for '{samBase}'; auto-incremented sAMAccountName to '{sam}'."
                            : "Pre-flight verified: OU reachable, Smartcard required, no CN collision.",
                        AfterState = new Dictionary<string, object?>
                        {
                            ["UserPrincipalName"] = $"{edipi}{suffix}@example.local",
                            ["SamAccountName"] = sam,
                            ["DisplayName"] = $"{last} {rank} {first}",
                            ["OrganizationalUnit"] = "OU=Program-A,OU=Accounts,OU=Trainees,OU=Division-Alpha,OU=Operations,DC=corp,DC=example,DC=local",
                            ["SamCollisionIncremented"] = isCollision
                        }
                    });
                }
            }
            else if (plugin.Id == "Mod.ADComputers")
            {
                if (string.Equals(context.ActionName, "RebuildRoom", StringComparison.OrdinalIgnoreCase))
                {
                    var existing = new[]
                    {
                        ("CRSA-WKS-1A9B", 2, "Existing computer + 2 msFVE-RecoveryInformation children will be recursively purged."),
                        ("CRSA-WKS-1C4D", 1, "Existing computer + 1 msFVE-RecoveryInformation child will be recursively purged."),
                        ("CRSA-WKS-1E7F", 2, "Existing computer + 2 msFVE-RecoveryInformation children will be recursively purged."),
                        ("CRSA-WKS-2B08", 0, "Existing computer with 0 BitLocker children will be recreated cleanly.")
                    };

                    foreach (var (name, blCount, msg) in existing)
                    {
                        results.Add(new PluginStepResult
                        {
                            PluginId = plugin.Id,
                            StepName = "PreFlightRebuildRoom",
                            Success = true,
                            Status = "WARN",
                            EventId = 2015,
                            Severity = AuditSeverity.Warning,
                            Target = name,
                            Message = msg,
                            BeforeState = new Dictionary<string, object?>
                            {
                                ["Exists"] = true,
                                ["BitLockerChildCount"] = blCount
                            },
                            AfterState = new Dictionary<string, object?> { ["ComputerName"] = name }
                        });
                    }
                }
                else if (items is not null)
                {
                    var list = items.OfType<IDictionary<string, object?>>().ToList();
                    for (var i = 0; i < list.Count; i++)
                    {
                        var compName = list[i]["ComputerName"]?.ToString() ?? string.Empty;
                        var exists = i == 0;
                        results.Add(new PluginStepResult
                        {
                            PluginId = plugin.Id,
                            StepName = "PreFlightComputer",
                            Success = true,
                            Status = exists ? "WARN" : "OK",
                            EventId = exists ? 2015 : 2000,
                            Severity = exists ? AuditSeverity.Warning : AuditSeverity.Info,
                            Target = compName,
                            Message = exists
                                ? "Existing AD computer detected with 1 BitLocker child object (will recursively purge on Execute)."
                                : "Ready to create new workstation object in OU=LAB101.",
                            BeforeState = new Dictionary<string, object?>
                            {
                                ["Exists"] = exists,
                                ["BitLockerChildCount"] = exists ? 1 : 0
                            },
                            AfterState = new Dictionary<string, object?> { ["ComputerName"] = compName }
                        });
                    }
                }
            }
            else if (plugin.Id == "Mod.CiscoCUCM")
            {
                results.Add(new PluginStepResult
                {
                    PluginId = plugin.Id,
                    StepName = "PreFlightSwapInstructorRoom",
                    Success = true,
                    Status = "OK",
                    EventId = 4010,
                    Severity = AuditSeverity.Info,
                    Target = "SEP001122334466",
                    Message = "[DirectAxlSwap] Verified phone SEP001122334466 reachable via AXL 15.0 on cucm01.corp.example.local:8443. Will update Line 1 DN 42012, ownerUserName='jordan.rivera@example.local', display='Sgt Jordan Rivera', and call applyPhone without device reboot."
                });
            }

            return Task.FromResult<IReadOnlyList<PluginStepResult>>(results);
        }

        public Task<IReadOnlyList<PluginStepResult>> InvokeActionAsync(
            PluginManifest plugin,
            JobContext context,
            string actionName,
            IReadOnlyList<object?>? items = null,
            object? config = null,
            CancellationToken cancellationToken = default)
        {
            var results = new List<PluginStepResult>();

            if (plugin.Id == "Mod.ADRecovery")
            {
                if (actionName == "GetLaps")
                {
                    results.Add(new PluginStepResult
                    {
                        PluginId = plugin.Id,
                        StepName = "GetLaps",
                        Success = true,
                        Status = "OK",
                        EventId = 2050,
                        Severity = AuditSeverity.Info,
                        Target = "CRSA-WKS-1A9B",
                        Message = "Retrieved Windows LAPS password (Audit Event 2050 recorded; secret redacted in logs).",
                        AfterState = new Dictionary<string, object?>
                        {
                            ["ComputerName"] = "CRSA-WKS-1A9B",
                            ["DistinguishedName"] = "CN=CRSA-WKS-1A9B,OU=Program-A-Workstations,OU=Computers,OU=Trainees,OU=Division-Alpha,OU=Operations,DC=corp,DC=example,DC=local",
                            ["SchemaType"] = "Windows LAPS (msLAPS-Password)",
                            ["ExpirationTimeUtc"] = "2026-12-10 18:00 UTC"
                        },
                        TransientSecrets = new Dictionary<string, string>
                        {
                            ["LapsPassword"] = "V9x!mP4#kQ8zL2@r"
                        }
                    });
                }
                else if (actionName == "GetBitLocker")
                {
                    results.Add(new PluginStepResult
                    {
                        PluginId = plugin.Id,
                        StepName = "GetBitLocker",
                        Success = true,
                        Status = "OK",
                        EventId = 2055,
                        Severity = AuditSeverity.Info,
                        Target = "4F8A9C12",
                        Message = "Retrieved BitLocker recovery password for key ID 4F8A9C12 (Audit Event 2055 recorded).",
                        AfterState = new Dictionary<string, object?>
                        {
                            ["ComputerDistinguishedName"] = "CN=CRSA-WKS-1A9B,OU=Program-A-Workstations,OU=Computers,OU=Trainees,OU=Division-Alpha,OU=Operations,DC=corp,DC=example,DC=local",
                            ["RecoveryGuid"] = "{4F8A9C12-3D21-48B9-A11E-908F12C34091}"
                        },
                        TransientSecrets = new Dictionary<string, string>
                        {
                            ["RecoveryPassword"] = "482910-559102-338410-192837-654321-881203-449012-773109"
                        }
                    });
                }
                else if (actionName == "GetHostMetadata")
                {
                    results.Add(new PluginStepResult
                    {
                        PluginId = plugin.Id,
                        StepName = "GetHostMetadata",
                        Success = true,
                        Status = "Completed",
                        EventId = 2056,
                        Severity = AuditSeverity.Info,
                        Target = "PRGA-WKS-0042",
                        Message = "Loaded metadata for 'PRGA-WKS-0042' (LAPS: WindowsLapsEncrypted; BitLocker Keys: 2).",
                        AfterState = new Dictionary<string, object?>
                        {
                            ["ComputerName"] = "PRGA-WKS-0042",
                            ["OperatingSystem"] = "Windows 11 Enterprise 24H2",
                            ["DistinguishedName"] = "CN=PRGA-WKS-0042,OU=Program-A-Workstations,OU=Computers,OU=Trainees,OU=Division-Alpha,OU=Operations,DC=corp,DC=example,DC=local",
                            ["LapsSchemaType"] = "WindowsLapsEncrypted",
                            ["BitLockerKeyCount"] = 2
                        }
                    });
                }
            }
            else if (plugin.Id == "Mod.ADGPO" && actionName == "InspectObject")
            {
                results.Add(new PluginStepResult
                {
                    PluginId = plugin.Id,
                    StepName = "InspectObject",
                    Success = true,
                    Status = "Completed",
                    EventId = 5001,
                    Severity = AuditSeverity.Info,
                    Target = "alex.miller",
                    Message = "Evaluated 4 linked/inherited GPO(s) for 'alex.miller' (user). Strictly read-only.",
                    AfterState = new Dictionary<string, object?>
                    {
                        ["Links"] = new object[]
                        {
                            new Dictionary<string, object?> { ["Precedence"] = 1, ["GpoName"] = "Baseline-Endpoint-Security", ["GpoId"] = "11111111-1111-4111-8111-111111111111", ["LinkedAt"] = "OU=Cohort-01,OU=Program-A,DC=corp,DC=example,DC=local", ["Status"] = "Applied", ["WmiFilter"] = "", ["Enforced"] = false, ["Disabled"] = false },
                            new Dictionary<string, object?> { ["Precedence"] = 2, ["GpoName"] = "Windows-LAPS-Encryption", ["GpoId"] = "22222222-2222-4222-8222-222222222222", ["LinkedAt"] = "OU=Program-A,DC=corp,DC=example,DC=local", ["Status"] = "Enforced", ["WmiFilter"] = "", ["Enforced"] = true, ["Disabled"] = false },
                            new Dictionary<string, object?> { ["Precedence"] = 3, ["GpoName"] = "Legacy-Win10-Compatibility", ["GpoId"] = "33333333-3333-4333-8333-333333333333", ["LinkedAt"] = "OU=Division-Alpha,DC=corp,DC=example,DC=local", ["Status"] = "WMI Filtered", ["WmiFilter"] = "Windows 10 Only", ["Enforced"] = false, ["Disabled"] = false },
                            new Dictionary<string, object?> { ["Precedence"] = 4, ["GpoName"] = "Staff-Drive-Mappings", ["GpoId"] = "44444444-4444-4444-8444-444444444444", ["LinkedAt"] = "DC=corp,DC=example,DC=local", ["Status"] = "Security Filtered Out", ["WmiFilter"] = "", ["Enforced"] = false, ["Disabled"] = false }
                        }
                    }
                });
            }
            else if (plugin.Id == "Mod.DNS")
            {
                if (actionName == "SearchRecords")
                {
                    results.Add(new PluginStepResult
                    {
                        PluginId = plugin.Id,
                        StepName = "SearchRecords",
                        Success = true,
                        Status = "Completed",
                        EventId = 6001,
                        Severity = AuditSeverity.Info,
                        Target = "dns01.corp.example.local",
                        Message = "Found 3 DNS record(s) across 2 zone(s) on 'dns01.corp.example.local'.",
                        AfterState = new Dictionary<string, object?>
                        {
                            ["Records"] = new object[]
                            {
                                new Dictionary<string, object?> { ["ZoneName"] = "corp.example.local", ["HostName"] = "prga-wks-0042", ["RecordType"] = "A", ["RecordData"] = "10.10.20.42", ["IsStatic"] = false, ["TimestampUtc"] = "2026-12-18T14:00:00Z", ["TimeToLive"] = "00:20:00" },
                                new Dictionary<string, object?> { ["ZoneName"] = "20.10.10.in-addr.arpa", ["HostName"] = "42", ["RecordType"] = "PTR", ["RecordData"] = "prga-wks-0042.corp.example.local.", ["IsStatic"] = false, ["TimestampUtc"] = "2026-12-18T14:00:00Z", ["TimeToLive"] = "00:20:00" },
                                new Dictionary<string, object?> { ["ZoneName"] = "corp.example.local", ["HostName"] = "_ldap._tcp.dc._msdcs", ["RecordType"] = "SRV", ["RecordData"] = "dc01.corp.example.local", ["IsStatic"] = true, ["TimestampUtc"] = "", ["TimeToLive"] = "00:10:00" }
                            }
                        }
                    });
                }
                else
                {
                    results.Add(new PluginStepResult
                    {
                        PluginId = plugin.Id,
                        StepName = actionName,
                        Success = true,
                        Status = "Completed",
                        EventId = 6002,
                        Severity = AuditSeverity.Warning,
                        Target = "corp.example.local",
                        Message = "PTR check found 1 mismatch record.",
                        AfterState = new Dictionary<string, object?>
                        {
                            ["Mismatches"] = new object[]
                            {
                                new Dictionary<string, object?> { ["HostName"] = "prga-wks-0099", ["IpAddress"] = "10.10.20.99", ["Issue"] = "PtrMismatch (points to retired-host.corp.example.local)" }
                            }
                        }
                    });
                }
            }
            else if (plugin.Id == "Mod.DHCP")
            {
                if (actionName == "GetScopeDashboard")
                {
                    results.Add(new PluginStepResult
                    {
                        PluginId = plugin.Id,
                        StepName = "GetScopeDashboard",
                        Success = true,
                        Status = "Completed",
                        EventId = 7002,
                        Severity = AuditSeverity.Info,
                        Target = "dhcp01.corp.example.local",
                        Message = "Loaded 2 DHCP scope(s) and key options (003/006/015/066/067/150).",
                        AfterState = new Dictionary<string, object?>
                        {
                            ["Scopes"] = new object[]
                            {
                                new Dictionary<string, object?> { ["ScopeId"] = "10.10.20.0", ["Name"] = "VLAN-LAB101", ["State"] = "Active", ["InUse"] = 200, ["Free"] = 41, ["PercentageInUse"] = 83.0, ["Option003Router"] = "10.10.20.1", ["Option006Dns"] = "10.10.1.10", ["Option015Domain"] = "corp.example.local", ["Option066Boot"] = "pxe01.corp.example.local", ["Option067File"] = "wdsmgfw.efi", ["Option150Tftp"] = "10.10.1.50" },
                                new Dictionary<string, object?> { ["ScopeId"] = "10.10.21.0", ["Name"] = "VLAN-LAB102", ["State"] = "Active", ["InUse"] = 102, ["Free"] = 138, ["PercentageInUse"] = 42.5, ["Option003Router"] = "10.10.21.1", ["Option006Dns"] = "10.10.1.10", ["Option015Domain"] = "corp.example.local", ["Option066Boot"] = "", ["Option067File"] = "", ["Option150Tftp"] = "10.10.1.50" }
                            }
                        }
                    });
                }
                else
                {
                    results.Add(new PluginStepResult
                    {
                        PluginId = plugin.Id,
                        StepName = "SearchLeases",
                        Success = true,
                        Status = "Completed",
                        EventId = 7001,
                        Severity = AuditSeverity.Info,
                        Target = "dhcp01.corp.example.local",
                        Message = "Found 3 DHCP lease(s) on 'dhcp01.corp.example.local'.",
                        AfterState = new Dictionary<string, object?>
                        {
                            ["Leases"] = new object[]
                            {
                                new Dictionary<string, object?> { ["ScopeId"] = "10.10.20.0", ["IpAddress"] = "10.10.20.42", ["ClientId"] = "00-1A-2B-3C-4D-5E", ["HostName"] = "PRGA-WKS-0042", ["AddressState"] = "Active", ["LeaseExpiryTime"] = "2026-12-26T12:00:00Z", ["Description"] = "Lab101 Seat 12" },
                                new Dictionary<string, object?> { ["ScopeId"] = "10.10.20.0", ["IpAddress"] = "10.10.20.55", ["ClientId"] = "00-11-22-33-44-55", ["HostName"] = "SEP001122334455", ["AddressState"] = "ActiveReservation", ["LeaseExpiryTime"] = "", ["Description"] = "Room LAB101 8811 Phone" },
                                new Dictionary<string, object?> { ["ScopeId"] = "10.10.21.0", ["IpAddress"] = "10.10.21.99", ["ClientId"] = "00-00-00-00-00-00", ["HostName"] = "BAD_ADDRESS", ["AddressState"] = "Active", ["LeaseExpiryTime"] = "", ["Description"] = "IP conflict detected" }
                            }
                        }
                    });
                }
            }

            return Task.FromResult<IReadOnlyList<PluginStepResult>>(results);
        }
    }
}
