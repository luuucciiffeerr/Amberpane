using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using WinForms = System.Windows.Forms;

namespace Amberpane;

public partial class App : System.Windows.Application
{
    private WinForms.NotifyIcon? _tray;
    private MainWindow? _main;
    private SettingsWindow? _settings;
    private TodoWindow? _todo;
    private Mutex? _single;

    /// <summary>No integrations, no animation, factory defaults: a diagnostic start.</summary>
    public static bool SafeMode { get; private set; }

    /// <summary>Sample data instead of the phone and the PC: for screenshots and docs.</summary>
    public static bool DemoMode { get; private set; }

    /// <summary>True when nothing may be fetched: safe mode and demo mode both isolate.</summary>
    public static bool NetworkOff => SafeMode || DemoMode;

    /// <summary>
    /// Demo mode has one owner: the flag is set at startup from --demo and from the tray,
    /// and every stage reads it through <see cref="NetworkOff"/> on each pass.
    /// </summary>
    internal static void SetDemoMode(bool on) => DemoMode = on;

    /// <summary>When set, capture the window to this path once it has painted, then exit.</summary>
    public static string? ScreenshotPath { get; private set; }

    /// <summary>`--todo-shot`: the same capture for the to-do window, which is its own surface.</summary>
    public static string? TodoShotPath { get; private set; }

    /// <summary>`--settings-shot`: the same capture for the settings window.</summary>
    public static string? SettingsShotPath { get; private set; }

    /// <summary>`--page &lt;title&gt;`: which settings page to open, for a shot or a shortcut.</summary>
    public static string? SettingsPage { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var args = e.Args;

        // --version: print the version and leave, before a mutex or a window exists.
        if (Array.Exists(args, s => string.Equals(s, "--version", StringComparison.OrdinalIgnoreCase)))
        {
            WriteVersion();
            Shutdown();
            return;
        }

        // --fresh-profile <dir>: keep a test run away from the real preferences.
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

        // --todo-file <path>: read and write a to-do file other than the tool's own, so a
        // test or a screenshot never edits the list a person actually uses.
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--todo-file", StringComparison.OrdinalIgnoreCase))
            {
                Todo.OverridePath = args[i + 1];
                break;
            }
        }

        // --safe-mode: no integrations, no animation, defaults. For diagnosing a crash
        // or a bad interaction without touching the user's preferences.
        SafeMode = Array.Exists(args, s => string.Equals(s, "--safe-mode", StringComparison.OrdinalIgnoreCase));
        DemoMode = Array.Exists(args, s => string.Equals(s, "--demo", StringComparison.OrdinalIgnoreCase));

        // --screenshot <png>: paint the window once, save it, exit. Used for docs and CI.
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--screenshot", StringComparison.OrdinalIgnoreCase))
            {
                ScreenshotPath = args[i + 1];
                break;
            }
        }

        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--todo-shot", StringComparison.OrdinalIgnoreCase))
            {
                TodoShotPath = args[i + 1];
                break;
            }
        }

        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--settings-shot", StringComparison.OrdinalIgnoreCase))
            {
                SettingsShotPath = args[i + 1];
                break;
            }
        }

        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--page", StringComparison.OrdinalIgnoreCase))
            {
                SettingsPage = args[i + 1];
                break;
            }
        }

        // --reset-settings: move the preference files aside and start from defaults.
        // The old files are kept, not deleted, so the change is reversible.
        if (Array.Exists(args, s => string.Equals(s, "--reset-settings", StringComparison.OrdinalIgnoreCase)))
            ResetSettings();

        // First run only: adopt the data of the app this one replaced, by copying.
        // This runs before the first log line so the copied data folder already exists.
        if (AppData.MigrateLegacy())
            Log.Write("migrated data from " + AppData.LegacyDir + " (source left untouched)");

        Log.Write("=== Amberpane starting ===");
        Log.Event("app", "start pid=" + Environment.ProcessId + "  " +
                          (Environment.OSVersion.VersionString ?? "") + "  monitors=" +
                          System.Windows.Forms.Screen.AllScreens.Length);

        _single = new Mutex(true, @"Local\Amberpane.Singleton", out bool firstInstance);
        if (!firstInstance && ScreenshotPath == null && !SafeMode)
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

            // --soak-animations: fire the preview animations every five seconds so a
            // long run can watch for handles, GDI objects or memory that never come back
            // down (plan 11.4). Measurement only - it changes nothing about how the panel
            // behaves otherwise, and it stops by itself after twelve bursts.
            if (Array.Exists(args, a => string.Equals(a, "--soak-animations", StringComparison.OrdinalIgnoreCase)))
            {
                int bursts = 0;
                var soak = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                soak.Tick += (_, _) =>
                {
                    if (++bursts > 12)
                    {
                        soak.Stop();
                        Log.Event("app", "soak: " + (bursts - 1) + " animation bursts fired");
                        return;
                    }
                    _main.PreviewMotion();
                    _main.PreviewFlash();
                };
                soak.Start();
                Log.Event("app", "soak: an animation burst every 5 s for 60 s");
            }

            if (TodoShotPath is { Length: > 0 } todoShot)
            {
                // The to-do window paints itself before this fires; two and a half seconds
                // is enough for the first layout and the fonts.
                var snap = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
                snap.Tick += (_, _) =>
                {
                    snap.Stop();
                    try
                    {
                        _todo?.CaptureTo(todoShot);
                        Log.Event("app", "to-do screenshot written to " + todoShot);
                    }
                    catch (Exception ex) { Log.Write("to-do screenshot failed: " + ex.Message); }
                    Shutdown();
                };
                OpenTodo();
                snap.Start();
            }

            if (ScreenshotPath is { Length: > 0 } shot)
            {
                // Four seconds lets the first layout, the clock and the card sizes settle.
                var capture = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                capture.Tick += (_, _) =>
                {
                    capture.Stop();
                    try
                    {
                        _main.CaptureTo(shot);
                        Log.Event("app", "screenshot written to " + shot);
                    }
                    catch (Exception ex) { Log.Write("screenshot failed: " + ex.Message); }
                    Shutdown();
                };
                capture.Start();
            }

            _tray = new WinForms.NotifyIcon
            {
                // The executable's own icon, so the tray can never show a different mark
                // from the window and the shortcut. ExtractAssociatedIcon reads it from the
                // file that is running, which also works for the single-file package.
                Icon = TrayIcon(),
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
            menu.Items.Add("To-do...", null, (_, _) => OpenTodo());
            menu.Items.Add("Settings...", null, (_, _) => OpenSettings());
            menu.Items.Add("Edit layout...", null, (_, _) =>
            {
                OpenSettings();
                _settings?.OpenPage("Widgets");
            });

            // Pause is a runtime override, not a saved setting: pausing for a moment must
            // not become the level the panel comes back to.
            var pause = new WinForms.ToolStripMenuItem("Pause animations")
            {
                Checked = Motion.Paused,
                CheckOnClick = true,
            };
            pause.CheckedChanged += (_, _) =>
            {
                Motion.Paused = pause.Checked;
                Log.Event("app", "animations " + (pause.Checked ? "paused" : "resumed"));
            };
            menu.Items.Add(pause);

            var demo = new WinForms.ToolStripMenuItem("Demo mode")
            {
                Checked = App.DemoMode,
                CheckOnClick = true,
            };
            demo.CheckedChanged += (_, _) => _main?.SetDemo(demo.Checked);
            menu.Items.Add(demo);

            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Exit", null, (_, _) => ExitApp());
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (_, _) => ToggleMain();

            if (SettingsShotPath is { Length: > 0 } settingsShot)
            {
                var snap = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
                snap.Tick += (_, _) =>
                {
                    snap.Stop();
                    try
                    {
                        _settings?.CaptureTo(settingsShot);
                        Log.Event("app", "settings screenshot written to " + settingsShot);
                    }
                    catch (Exception ex) { Log.Write("settings screenshot failed: " + ex.Message); }
                    Shutdown();
                };
                OpenSettings(SettingsPage);
                snap.Start();
            }

            if (Array.Exists(args, a => string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase)))
                OpenSettings(SettingsPage);
            if (Array.Exists(args, a => string.Equals(a, "--todo", StringComparison.OrdinalIgnoreCase)))
                OpenTodo();
        }
        catch (Exception ex)
        {
            Log.Write("Startup failed: " + ex);
            Log.Event("app", "startup failed: " + ex.GetType().Name + ": " + ex.Message);
            MessageBox.Show(ex.ToString(), "Amberpane failed to start", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    /// <summary>
    /// Opens the settings window. Internal because the panel's own header button asks for
    /// it, and there must be exactly one settings window however it was opened.
    /// </summary>
    internal void OpenSettings(string? page = null)
    {
        if (_main is null) return;
        if (_settings is { IsLoaded: true })
        {
            if (page is { Length: > 0 }) _settings.OpenPage(page);
            _settings.Activate();
            return;
        }
        _settings = new SettingsWindow(_main);
        _settings.Closed += (_, _) => _settings = null;
        _settings.Show();
        if (page is { Length: > 0 }) _settings.OpenPage(page);
    }

    /// <summary>
    /// The tray icon: the running executable's own icon, so the tray, the windows and the
    /// Start Menu shortcut can never disagree about what this app looks like. Falls back to
    /// the packaged icon and then to the stock one rather than throwing - a tray that
    /// disappears because of an icon would be a worse bug than a generic tray.
    /// </summary>
    private static System.Drawing.Icon TrayIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                var fromExe = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (fromExe is not null) return fromExe;
            }
        }
        catch (Exception ex) { Log.Write("tray icon from exe: " + ex.Message); }

        try
        {
            var stream = GetResourceStream(new Uri("pack://application:,,,/assets/icon/amberpane.ico"))?.Stream;
            if (stream is not null) return new System.Drawing.Icon(stream);
        }
        catch (Exception ex) { Log.Write("tray icon from resource: " + ex.Message); }

        return System.Drawing.SystemIcons.Application;
    }

    /// <summary>
    /// Opens the to-do panel. One window however it was asked for: the header button, the
    /// tray, or the settings page. It edits the tool's own file, so there is no service to
    /// start and closing it loses nothing.
    /// </summary>
    internal void OpenTodo()
    {
        if (_todo is { IsLoaded: true })
        {
            _todo.Activate();
            return;
        }
        _todo = new TodoWindow { DarkChrome = !Theme.IsLight(_main?.Prefs?.Theme ?? Theme.Dark) };
        _todo.Closed += (_, _) => _todo = null;
        _todo.Show();
    }

    /// <summary>The global hotkey does exactly what the tray's double-click does.</summary>
    internal void ToggleFromHotkey() => ToggleMain();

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

    /// <summary>
    /// Moves the preference files to timestamped backups so the next load starts from
    /// factory defaults. Nothing is deleted: the backed-up files can be renamed back.
    /// </summary>
    /// <summary>Settings > Advanced's "reset everything"; same reversible move as --reset-settings.</summary>
    internal static void ResetAllSettings() => ResetSettings();

    private static void ResetSettings()
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        foreach (var name in new[] { "prefs.json", "settings.json", "secrets.dat" })
        {
            var path = AppData.PathOf(name);
            try
            {
                if (File.Exists(path)) File.Move(path, path + "." + stamp + ".bak");
            }
            catch (Exception ex) { Log.Write("reset-settings " + name + ": " + ex.Message); }
        }
        Log.Event("settings", "reset to defaults; previous files kept as *.bak");
    }

    private const int AttachParentProcess = -1;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int processId);

    /// <summary>
    /// Prints the version to the terminal that launched the exe, if there is one.
    /// A windowless exe has no console of its own, so it borrows the parent's.
    /// </summary>
    private static void WriteVersion()
    {
        try
        {
            AttachConsole(AttachParentProcess);
            var assembly = typeof(App).Assembly;
            var informational = assembly
                .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            var version = informational ?? assembly.GetName().Version?.ToString() ?? "unknown";
            Console.WriteLine("Amberpane " + version);
            Console.Out.Flush();
        }
        catch { /* no console: nothing to print to */ }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Event("app", "exit code=" + e.ApplicationExitCode);
        base.OnExit(e);
    }
}
