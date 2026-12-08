using System;
using System.Threading;
using System.Windows;
using WinForms = System.Windows.Forms;

namespace Amberpane;

public partial class App : System.Windows.Application
{
    private WinForms.NotifyIcon? _tray;
    private MainWindow? _main;
    private SettingsWindow? _settings;
    private Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // --fresh-profile <dir>: keep a test run away from the real preferences.
        var args = e.Args;
        for (int i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], "--fresh-profile", StringComparison.OrdinalIgnoreCase) || i + 1 >= args.Length)
                continue;
            AppData.OverrideDir = args[i + 1];
            try { System.IO.Directory.CreateDirectory(AppData.Dir); } catch { }
        }

        // --nectar-dir <dir>: read the local-API token and port from somewhere other than
        // the real NectarLink install, so a test can point at a stand-in without changing
        // the owner's NectarLink files.
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--nectar-dir", StringComparison.OrdinalIgnoreCase))
            {
                NectarClient.OverrideDataDir = args[i + 1];
                break;
            }
        }

        // First run only: adopt the data of the app this one replaced, by copying.
        // This runs before the first log line so the copied data folder already exists.
        if (AppData.MigrateLegacy())
            Log.Write("migrated data from " + AppData.LegacyDir + " (source left untouched)");

        Log.Write("=== Amberpane starting ===");
        Log.Event("app", "start pid=" + Environment.ProcessId + "  " +
                          (Environment.OSVersion.VersionString ?? "") + "  monitors=" +
                          System.Windows.Forms.Screen.AllScreens.Length);

        _single = new Mutex(true, @"Local\Amberpane.Singleton", out bool firstInstance);
        if (!firstInstance)
        {
            Log.Write("another instance is already running; exiting");
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Write("Dispatcher exception: " + args.Exception);
            MessageBox.Show(args.Exception.Message, "Amberpane error", MessageBoxButton.OK, MessageBoxImage.Error);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Write("Fatal: " + args.ExceptionObject);

        try
        {
            Win32.SetPerMonitorV2();
            _main = new MainWindow();
            _main.Show();

            _tray = new WinForms.NotifyIcon
            {
                Icon = System.Drawing.SystemIcons.Application,
                Visible = true,
                Text = "Amberpane - phone + PC desktop monitor",
            };
            var menu = new WinForms.ContextMenuStrip();
            menu.Items.Add("Show / hide", null, (_, _) => ToggleMain());
            var top = new WinForms.ToolStripMenuItem("Always on top") { Checked = _main.Topmost, CheckOnClick = true };
            top.CheckedChanged += (_, _) =>
            {
                if (_main == null) return;
                _main.Topmost = top.Checked;
                _main.SetTopmost(top.Checked);
                Log.Write("Topmost = " + top.Checked);
            };
            menu.Items.Add(top);
            menu.Items.Add("Open NectarLink", null, (_, _) =>
            {
                bool ok = NectarLocator.Open(out var message);
                Log.Event("nectar", "tray: " + message);
                if (!ok && _main != null) _main.Toast(message);
            });
            menu.Items.Add("Settings...", null, (_, _) => OpenSettings());
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Exit", null, (_, _) => ExitApp());
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (_, _) => ToggleMain();

            if (Array.Exists(args, a => string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase)))
                OpenSettings();
        }
        catch (Exception ex)
        {
            Log.Write("Startup failed: " + ex);
            Log.Event("app", "startup failed: " + ex.GetType().Name + ": " + ex.Message);
            MessageBox.Show(ex.ToString(), "Amberpane failed to start", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    /// <summary>One settings window at a time; reopening focuses the existing one.</summary>
    private void OpenSettings()
    {
        if (_main is null) return;
        if (_settings is { IsLoaded: true })
        {
            _settings.Activate();
            return;
        }
        _settings = new SettingsWindow(_main);
        _settings.Closed += (_, _) => _settings = null;
        _settings.Show();
    }

    private void ToggleMain()
    {
        if (_main is null) return;
        if (_main.IsVisible) _main.Hide(); else { _main.Show(); _main.SetTopmost(_main.Topmost); }
    }

    public void ExitApp()
    {
        Log.Event("app", "exit requested from the tray");
        global::Amberpane.MainWindow.AllowClose = true;
        try { _tray?.Dispose(); } catch { }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Event("app", "exit code=" + e.ApplicationExitCode);
        base.OnExit(e);
    }
}
