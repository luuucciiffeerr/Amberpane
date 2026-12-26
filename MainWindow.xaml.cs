using Button = System.Windows.Controls.Button;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Amberpane;

public partial class MainWindow : Window
{
    public static bool AllowClose;

    internal readonly WidgetConfig Config = WidgetConfig.Load();
    internal readonly UserPrefs Prefs = UserPrefs.Load();
    internal readonly NectarClient Nectar = new();
    internal readonly LayoutEngine Layout = new();
    internal readonly SystemMetrics MetricsSys = new();
    internal readonly TopProcesses Processes = new();
    internal readonly CancellationTokenSource Cts = new();
    internal readonly ObservableCollection<NotificationItem> Notifications = new();
    internal readonly List<PhoneState> Phones = new();
    internal readonly object PhoneLock = new();
    internal PhoneState? ForegroundPhone;

    internal readonly Dictionary<string, RingBuffer> Series = new()
    {
        ["cpu"] = new RingBuffer(90),
        ["ram"] = new RingBuffer(90),
        ["gpu"] = new RingBuffer(90),
        ["disk"] = new RingBuffer(90),
        ["net"] = new RingBuffer(90),
        ["cputemp"] = new RingBuffer(90),
        ["gputemp"] = new RingBuffer(90),
    };

    private TaskCompletionSource<bool>? _wakeTcs;
    private DispatcherTimer? _clockTimer, _metricTimer, _procTimer;
    private bool _topmostLogged;
    internal readonly SolidColorBrush AccentLive = new(Color.FromRgb(0x83, 0xDB, 0x72));
    private string _accentPhoneId = "";

    private Line _hourHand = new(), _minHand = new(), _secHand = new();
    private readonly RotateTransform _hourRot = new(0, Cx, Cy);
    private readonly RotateTransform _minRot = new(0, Cx, Cy);
    private readonly RotateTransform _secRot = new(0, Cx, Cy);
    private double _secAngle, _minAngle, _hourAngle;
    private const double Cx = 82, Cy = 82;
    private const double RingCx = 42, RingCy = 42, RingR = 38;

    public MainWindow()
    {
        InitializeComponent();
        Motion.Bind(() => Prefs.Motion);
        notifList.ItemsSource = Notifications;
        BuildClock();
        _ = Task.Run(NectarLoopAsync);
    }

    // ---------------- desktop pinning ----------------

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        var h = new WindowInteropHelper(this).Handle;
        long ex = Win32.GetExStyle(h);
        ex |= Win32.WS_EX_TOOLWINDOW;
        ex &= ~Win32.WS_EX_APPWINDOW;
        Win32.SetExStyle(h, ex);
        Win32.RoundCorners(h);
        ApplyActivationPolicy(h);

    }

    private System.Drawing.Rectangle _lastWorkArea;
    private System.Drawing.Rectangle _pendingWorkArea;
    private int _pendingAreaTicks;
    private bool _placing;
    private bool _areaCheckQueued;
    private int _areaChanges;
    private readonly Queue<DateTime> _areaChangeTimes = new();

    /// <summary>
    /// The taskbar (or any other appbar, e.g. a dock) reserves part of the monitor
    /// and changes the work area. Re-fit whenever that happens, but never from inside
    /// the shell's own message: WM_SETTINGCHANGE is broadcast to every top-level window
    /// whenever an appbar is added or removed, and blocking that broadcast for a whole
    /// WPF layout + MoveWindow is what makes explorer and the taskbars hang. So the
    /// hook only marks the area dirty and the real work happens on the dispatcher,
    /// after the shell has finished its round of messages.
    /// </summary>
    private void WatchWorkArea(IntPtr hwnd)
    {
        HwndSource.FromHwnd(hwnd)?.AddHook(WorkAreaHook);

        // Hide on lock (decision: on by default). Registration failing is not fatal - the
        // panel simply stays where it is, exactly as it did before this existed.
        if (!Win32.WatchSession(hwnd))
            Log.Event("app", "session lock notifications unavailable; hide-on-lock is inert");

        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        t.Tick += (_, _) => QueueAreaCheck(hwnd);
        t.Start();
    }

    private const int ShowHotkeyId = 0x4111;
    private const int OpenNectarHotkeyId = 0x4112;
    private bool _showHotkeyRegistered;
    private bool _openNectarHotkeyRegistered;

    /// <summary>
    /// Registers the global combinations the settings chose. A combination some other
    /// program already owns simply fails to register and says so - never a crash, never a
    /// steal. Both are re-read in one pass so the two can never disagree about what is
    /// currently held.
    /// </summary>
    internal void ApplyHotkeys()
    {
        ApplyOneHotkey(ref _showHotkeyRegistered, ShowHotkeyId, Config.ShowHotkey, "show/hide");
        ApplyOneHotkey(ref _openNectarHotkeyRegistered, OpenNectarHotkeyId,
            Config.OpenNectarHotkey, "open NectarLink");
    }

    private void ApplyOneHotkey(ref bool registered, int id, string combination, string what)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        if (registered)
        {
            Win32.UnregisterHotkey(hwnd, id);
            registered = false;
        }

        if (!Hotkey.TryParse(combination, out uint modifiers, out uint key))
        {
            if (!string.IsNullOrWhiteSpace(combination))
            {
                Log.Event("settings", what + " hotkey not understood: " + combination);
                SetStatusFromPanel("That hotkey could not be read; pick another.");
            }
            return;
        }

        if (!Win32.RegisterHotkey(hwnd, id, modifiers, key))
        {
            Log.Event("settings", what + " hotkey in use elsewhere: " + combination);
            SetStatusFromPanel(combination + " is already used by another program.");
            return;
        }

        registered = true;
        Log.Event("settings", what + " hotkey registered: " + Hotkey.Describe(modifiers, key));
    }

    /// <summary>A status line from code that lives outside the settings window.</summary>
    private void SetStatusFromPanel(string message) => Toast(message);

    private bool _hiddenByLock;

    /// <summary>
    /// Steps the panel aside while the session is locked (setting: hide on lock, on by
    /// default). It records only that the lock is what hid it - not the state it was in -
    /// because there is exactly one thing to restore: the window the user was looking at.
    /// A panel the user had already hidden with the hotkey is left alone and stays hidden.
    /// </summary>
    internal void HideForLock()
    {
        if (!Prefs.HideOnLock || !IsVisible || _hiddenByLock) return;
        _hiddenByLock = true;
        Hide();
        Log.Event("app", "hidden for the lock screen");
    }

    /// <summary>
    /// Puts back what the lock took away, and only that: no topmost change, no layout
    /// work, no re-assert of anything the user had turned off.
    /// </summary>
    internal void ShowAfterLock()
    {
        if (!_hiddenByLock) return;
        _hiddenByLock = false;
        Show();
        SetTopmost(Topmost);
        Log.Event("app", "restored after unlock");
    }

    private IntPtr WorkAreaHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // WM_HOTKEY: the global combinations - show/hide, and open NectarLink.
        if (msg == 0x0312)
        {
            int id = wParam.ToInt32();
            if (id == ShowHotkeyId || id == OpenNectarHotkeyId)
            {
                handled = true;
                Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    if (id == ShowHotkeyId)
                        (System.Windows.Application.Current as App)?.ToggleFromHotkey();
                    else
                        OpenNectar();
                }));
                return IntPtr.Zero;
            }
        }

        // Note: Windows does not send WM_MOUSEACTIVATE to a WS_EX_NOACTIVATE window, so
        // the parked panel cannot be handled here - Panel_PreviewMouseDown is what answers
        // that click, in WPF's own input instead of the message.

        // WM_WTSSESSION_CHANGE: the session locked or unlocked. Nothing here decides
        // whether to hide - that is the setting - but the message is answered either way
        // so Windows never has to wonder whether anyone is listening.
        if (msg == Win32.WM_WTSSESSION_CHANGE)
        {
            handled = true;
            int reason = wParam.ToInt32();
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
            {
                if (reason == Win32.WTS_SESSION_LOCK) HideForLock();
                else if (reason == Win32.WTS_SESSION_UNLOCK) ShowAfterLock();
            }));
            return IntPtr.Zero;
        }

        // WM_DISPLAYCHANGE, WM_SETTINGCHANGE, WM_DPICHANGED, WM_THEMECHANGED
        if (msg is 0x007E or 0x001A or 0x02E0 or 0x031A)
        {
            QueueAreaCheck(hwnd);
            // The same two messages are how Windows says the light/dark preference changed,
            // which is what makes "follow system" live rather than read once at startup.
            if (msg is 0x001A or 0x031A)
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(ApplyThemeSetting));
        }

        // A borderless window has no built-in drag or resize, so floating mode answers
        // the hit test itself: a thin band on each edge resizes, the header drags.
        // Wallpaper and dock never do - they are placed by the settings, not by hand.
        if (msg == 0x0084) return HitTest(hwnd, lParam, ref handled);          // WM_NCHITTEST
        if (msg == 0x0232) RememberFloatingRect(hwnd);                          // WM_EXITSIZEMOVE
        return IntPtr.Zero;
    }

    private const int HTCAPTION = 2, HTLEFT = 10, HTRIGHT = 11, HTTOP = 12,
                      HTTOPLEFT = 13, HTTOPRIGHT = 14, HTBOTTOM = 15,
                      HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

    /// <summary>How much of the top of a floating window drags it, in DIPs.</summary>
    private const double DragBand = 48;

    private IntPtr HitTest(IntPtr hwnd, IntPtr lParam, ref bool handled)
    {
        string mode = Mode;
        bool resizable = mode == WindowPlacement.Floating;
        bool draggable = mode is WindowPlacement.Floating or WindowPlacement.Island;
        if (!resizable && !draggable) return IntPtr.Zero;
        if (Win32.IsMaximized(hwnd)) return IntPtr.Zero;

        long packed = lParam.ToInt64();
        int sx = (short)(packed & 0xFFFF);
        int sy = (short)((packed >> 16) & 0xFFFF);
        Point p;
        try { p = PointFromScreen(new Point(sx, sy)); }
        catch { return IntPtr.Zero; }

        if (resizable)
        {
            const double b = 6;
            bool left = p.X <= b, right = p.X >= ActualWidth - b;
            bool top = p.Y <= b, bottom = p.Y >= ActualHeight - b;
            int code = (top, left, right, bottom) switch
            {
                (true, true, _, _) => HTTOPLEFT,
                (true, _, true, _) => HTTOPRIGHT,
                (true, _, _, true) => HTTOP,
                (_, true, _, true) => HTBOTTOMLEFT,
                (_, _, true, true) => HTBOTTOMRIGHT,
                (_, _, _, true) => HTBOTTOM,
                (_, true, _, _) => HTLEFT,
                (_, _, true, _) => HTRIGHT,
                _ => 0,
            };
            if (code != 0) { handled = true; return new IntPtr(code); }
        }

        // Dragging only where there is nothing to click: a title bar made of buttons has
        // to keep its buttons.
        double band = mode == WindowPlacement.Island ? double.MaxValue : DragBand;
        if (p.Y <= band && p.X >= 0 && p.Y >= 0 && p.X <= ActualWidth && !OverInteractiveControl(p))
        {
            handled = true;
            return new IntPtr(HTCAPTION);
        }
        return IntPtr.Zero;
    }

    /// <summary>True when the pointer is over something that wants the click itself.</summary>
    private bool OverInteractiveControl(Point p)
    {
        DependencyObject? v = VisualTreeHelper.HitTest(this, p)?.VisualHit;
        while (v is not null)
        {
            if (v is System.Windows.Controls.Primitives.ButtonBase or
                System.Windows.Controls.TextBox or System.Windows.Controls.PasswordBox or
                System.Windows.Controls.ComboBox or System.Windows.Controls.ListBox or
                System.Windows.Controls.ListView or System.Windows.Controls.Slider or
                System.Windows.Controls.ScrollViewer or System.Windows.Controls.Primitives.ScrollBar)
                return true;
            v = VisualTreeHelper.GetParent(v);
        }
        return false;
    }

    /// <summary>Coalesces a burst of shell messages into a single deferred check.</summary>
    private void QueueAreaCheck(IntPtr hwnd)
    {
        if (_areaCheckQueued || hwnd == IntPtr.Zero) return;
        _areaCheckQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _areaCheckQueued = false;
            EnsureWorkArea(hwnd);
        }));
    }

    /// <summary>
    /// Applies a work-area change with hysteresis. Shrinking (an appbar appeared) is
    /// applied at once, so the panel can never sit on a taskbar that just came back.
    /// Growing (an appbar hid) has to be stable for a few checks first, and much longer
    /// when nothing is reserved at all. This is the fix for the frozen explorer/taskbar
    /// report: a full-work-area window makes an auto-hiding taskbar disappear, and
    /// growing into that strip instantly keeps it away, so the shell keeps re-applying
    /// appbars - with a burst of WM_SETTINGCHANGE broadcasts - and the loop never ends.
    /// </summary>
    private void EnsureWorkArea(IntPtr hwnd)
    {
        if (_placing || hwnd == IntPtr.Zero) return;
        var screen = TargetScreen();
        if (screen == null) return;

        var work = screen.WorkingArea;
        if (work == _lastWorkArea) { _pendingAreaTicks = 0; return; }

        bool shrinking = work.Width < _lastWorkArea.Width || work.Height < _lastWorkArea.Height;
        if (!shrinking)
        {
            if (work != _pendingWorkArea) { _pendingWorkArea = work; _pendingAreaTicks = 1; return; }
            _pendingAreaTicks++;
            int needed = work.Height >= screen.Bounds.Height ? 6 : 3;   // nothing reserved: be extra careful
            if (_pendingAreaTicks < needed) return;
        }
        _pendingAreaTicks = 0;

        var before = _lastWorkArea;
        _placing = true;
        try { PlaceOnMonitor(hwnd); }
        finally { _placing = false; }

        _areaChanges++;
        _areaChangeTimes.Enqueue(DateTime.UtcNow);
        while (_areaChangeTimes.Count > 0 && (DateTime.UtcNow - _areaChangeTimes.Peek()).TotalSeconds > 60)
            _areaChangeTimes.Dequeue();
        Log.Event("layout", "work area " + before.Width + "x" + before.Height + " -> " +
                            work.Width + "x" + work.Height + (shrinking ? " (shrink, immediate)" : " (grow, confirmed)"));
        if (_areaChangeTimes.Count == 5)
            Log.Event("layout", "flapping: 5+ work-area changes in the last 60s - a taskbar or dock is fighting the panel");
    }

    private string WorkAreaLabel() =>
        _lastWorkArea.Width > 0 ? _lastWorkArea.Width + "x" + _lastWorkArea.Height : "unknown";

    private int _lastExplorerPid;
    private DateTime _lastHeartbeat = DateTime.MinValue;

    /// <summary>
    /// Watches the shell and writes a heartbeat. An explorer restart is the signature
    /// of the freezes the user reported, and the pulse gives a future report real
    /// numbers (handles, threads, memory, work area, appbar churn) to check against.
    /// </summary>
    private void WatchShell()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        t.Tick += (_, _) => ShellPulse();
        t.Start();
        ShellPulse();
    }

    private void ShellPulse()
    {
        int pid = 0;
        try
        {
            var ex = System.Diagnostics.Process.GetProcessesByName("explorer");
            if (ex.Length > 0) pid = ex[0].Id;
            foreach (var p in ex) p.Dispose();
        }
        catch { }

        if (pid != 0 && _lastExplorerPid != 0 && pid != _lastExplorerPid)
            Log.Event("shell", "explorer restarted: pid " + _lastExplorerPid + " -> " + pid +
                                "  work=" + WorkAreaLabel());
        if (pid != 0) _lastExplorerPid = pid;
        if (pid == 0) return;

        if ((DateTime.UtcNow - _lastHeartbeat).TotalMinutes < 5) return;
        _lastHeartbeat = DateTime.UtcNow;

        bool displayFusion = false;
        try
        {
            var df = System.Diagnostics.Process.GetProcessesByName("DisplayFusion");
            displayFusion = df.Length > 0;
            foreach (var p in df) p.Dispose();
        }
        catch { }

        long mb = 0;
        int handles = 0, threads = 0;
        try
        {
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            mb = me.WorkingSet64 / (1024 * 1024);
            handles = me.HandleCount;
            threads = me.Threads.Count;
        }
        catch { }

        Log.Event("pulse", "explorer=" + pid + " displayfusion=" + (displayFusion ? "up" : "down") +
                            " work=" + WorkAreaLabel() + " areaChanges=" + _areaChanges +
                            " handles=" + handles + " threads=" + threads + " mb=" + mb);
        _areaChanges = 0;
    }

    private System.Windows.Forms.Screen? TargetScreen()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        return (Config.MonitorIndex >= 0 && Config.MonitorIndex < screens.Length)
            ? screens[Config.MonitorIndex]
            : (screens.FirstOrDefault(s => !s.Primary) ?? screens[0]);
    }

    /// <summary>The form factor in force, resolved once per placement.</summary>
    private string Mode => WindowPlacement.ResolveMode(Config.Mode, Config.FillMonitor);

    /// <summary>
    /// Whether the window belongs above normal windows. Wallpaper and floating stay behind
    /// them unless the user asks otherwise; the island has to be visible to be hoverable,
    /// so it is topmost on its own.
    /// </summary>
    private bool WantTopmost => Config.Topmost || Mode == WindowPlacement.Island;

    /// <summary>
    /// The panel is a desktop widget on this monitor: the most background window there is,
    /// and never in front of another app that lives on top of it (the owner runs Smart
    /// Notch above it deliberately). Two things together make that true rather than
    /// best-effort. First, the window carries WS_EX_NOACTIVATE, so a click on it is
    /// delivered but does not activate - and an inactive window is never raised above the
    /// one in front. Second, the watchdog pins it to the bottom of the z-order on a short
    /// interval, so anything that does manage to raise it is undone within a second.
    /// A click into a text box is the one case that needs the keyboard, and
    /// <see cref="ClickNeedsKeyboard"/> lets exactly that click activate normally.
    /// </summary>
    private bool AlwaysBehind => !Config.Topmost && Mode != WindowPlacement.Island;

    /// <summary>
    /// Applies (or removes) WS_EX_NOACTIVATE for the current mode and settings. Called
    /// wherever the form factor or the topmost preference changes, and from the watchdog,
    /// which only writes when the style actually differs.
    /// </summary>
    internal void ApplyActivationPolicy(IntPtr h)
    {
        if (h == IntPtr.Zero) return;
        long ex = Win32.GetExStyle(h);
        bool has = (ex & Win32.WS_EX_NOACTIVATE) != 0;
        if (AlwaysBehind == has) return;
        ex = AlwaysBehind ? ex | Win32.WS_EX_NOACTIVATE : ex & ~Win32.WS_EX_NOACTIVATE;
        Win32.SetExStyle(h, ex);
        Log.Event("app", AlwaysBehind
            ? "panel is non-activating: clicks never raise it above other windows"
            : "panel may activate and rise (topmost or island)");
    }

    /// <summary>
    /// True when the clicked element is something that takes typed keys, which is the only
    /// case where the panel may come forward: without activation Windows will not route
    /// keyboard input to the box. Everything else - toggles, buttons, cards, the cat -
    /// answers the mouse without ever being raised.
    /// </summary>
    private static bool WantsKeyboard(DependencyObject? source)
    {
        for (var d = source; d is not null; d = VisualTreeHelper.GetParent(d))
        {
            if (d is System.Windows.Controls.Primitives.TextBoxBase
                or System.Windows.Controls.PasswordBox
                or System.Windows.Controls.ComboBox) return true;
        }
        return false;
    }

    /// <summary>
    /// True while the panel is up only because a text box was clicked. The watchdog
    /// leaves it where it is until the box is left, then the window parks itself again.
    /// </summary>
    private bool _keyboardHold;

    /// <summary>
    /// The one mouse handler the panel needs when it is parked. A window carrying
    /// WS_EX_NOACTIVATE is never activated by a click, which is what keeps it behind
    /// every other window - but Windows also will not route typed keys to a window that
    /// is not active. So this handler is the whole exception: a click that lands on a
    /// text box asks for the foreground, and a click that does not (while the panel is
    /// up for that reason) gives it back and drops the panel to the bottom again.
    /// </summary>
    private void Panel_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !AlwaysBehind) return;

        // Whether the panel currently has the foreground is asked of Windows, not of
        // WPF: a WS_EX_NOACTIVATE window can still report IsActive while it is parked.
        bool isForeground = Win32.ForegroundWindow() == hwnd;

        if (WantsKeyboard(e.OriginalSource as DependencyObject))
        {
            if (isForeground) { _keyboardHold = true; return; }
            long ex = Win32.GetExStyle(hwnd);
            if ((ex & Win32.WS_EX_NOACTIVATE) != 0) Win32.SetExStyle(hwnd, ex & ~Win32.WS_EX_NOACTIVATE);
            _keyboardHold = true;
            bool got = Win32.GiveForeground(hwnd);
            Log.Event("app", got
                ? "panel raised for a text box: typing needs an active window"
                : "panel could not take the foreground for a text box");
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (Keyboard.FocusedElement is null && e.OriginalSource is UIElement u) u.Focus();
            }));
            return;
        }

        if (!isForeground) return;
        // Up for a text box, and the owner has clicked somewhere else in the panel:
        // that is over. Park it and hand the foreground back.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Park(true)));
    }

    /// <summary>
    /// Puts the panel back where it belongs: non-activating, at the bottom of the z-order,
    /// and - when it holds the foreground only because a text box was clicked - no longer
    /// in front of whatever the owner keeps above it.
    /// </summary>
    private void Park(bool endKeyboardHold)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !AlwaysBehind) return;
        if (endKeyboardHold) _keyboardHold = false;
        if (_keyboardHold) return;
        ApplyActivationPolicy(hwnd);
        if (Win32.ForegroundWindow() != hwnd) return;
        Win32.PinToBottom(hwnd);
        Win32.GiveForeground(Win32.WindowBelow(hwnd));
    }

    /// <summary>The island is a pill until the pointer opens it.</summary>
    private bool _islandExpanded;

    private void PlaceOnMonitor(IntPtr h)
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        var target = (Config.MonitorIndex >= 0 && Config.MonitorIndex < screens.Length)
            ? screens[Config.MonitorIndex]
            : (screens.FirstOrDefault(s => !s.Primary) ?? screens[0]);
        var work = target.WorkingArea;
        _lastWorkArea = work;

        // Park the window on the target monitor first so GetDpiForWindow reports
        // that monitor's scale (a 150% primary would otherwise oversize it).
        Win32.MoveWindow(h, work.Left + 40, work.Top + 40);
        double scale = Win32.ScaleForWindow(h);
        if (scale <= 0 || scale > 4) scale = 1.0;

        string mode = Mode;

        // A floating window stays where the user left it on this monitor; every other mode
        // is derived from the settings every time.
        WindowPlacement.Box? remembered = null;
        if (mode == WindowPlacement.Floating &&
            !string.IsNullOrWhiteSpace(target.DeviceName) &&
            Config.FloatingRects.TryGetValue(target.DeviceName, out var saved) && saved is not null)
        {
            remembered = saved.ToBox();
        }

        var area = new WindowPlacement.Area(work.Left, work.Top, work.Width, work.Height);
        var box = WindowPlacement.Compute(Config, area, scale, remembered, _islandExpanded);

        ApplyContentShape(mode);
        ApplyActivationPolicy(h);
        if (mode == WindowPlacement.Island) SetIslandBodyVisible(_islandExpanded);

        Width = box.W / scale;
        Height = box.H / scale;
        UpdateLayout();
        Win32.MoveWindow(h, box.X, box.Y, box.W, box.H);

        // Edge to edge has no edge to round, and a 1 px frame would show; anything
        // smaller than the area is a window and gets both.
        bool edgeToEdge = box.W >= work.Width && box.H >= work.Height;
        rootBorder.BorderThickness = edgeToEdge ? new Thickness(0) : new Thickness(1);
        Win32.SetCorners(h, !edgeToEdge);

        // Shape: only the island is clipped. A pill while it is parked, a rounded card
        // while it is open, and no region at all anywhere else (the region also clips
        // hit testing, so a collapsed pill has no invisible clickable area around it).
        if (mode == WindowPlacement.Island)
        {
            if (_islandExpanded) Win32.SetRoundRegion(h, box.W, box.H, 14);
            else Win32.SetPillRegion(h, box.W, box.H);
        }
        else
        {
            Win32.ClearRegion(h);
        }

        _deviceName = target.DeviceName ?? "";

        Log.Write("placed: mode=" + mode + " scale=" + scale +
                  " work=" + work.Left + "," + work.Top + " " + work.Width + "x" + work.Height +
                  " rect=" + box.X + "," + box.Y + " " + box.W + "x" + box.H +
                  (remembered is null ? "" : " (remembered)"));
    }

    private string _deviceName = "";

    /// <summary>
    /// How much of the canvas is on screen. Normally the whole canvas; a dock bar shows
    /// only the row the bar is for, so the row keeps its own height and the window's aspect
    /// matches the canvas - which is what stops the viewbox from squashing every card into
    /// a strip. In Classic the grid is the layout and the canvas is hidden, so this is a
    /// no-op there.
    /// </summary>
    private void ApplyContentShape(string mode)
    {
        // A bar shows its row and nothing else: the header and the cards of the full panel
        // would otherwise be squeezed into a 200 px strip behind it.
        panelBody.Visibility = mode == WindowPlacement.Dock ? Visibility.Collapsed : Visibility.Visible;
        UpdateRemindersVisibility();

        if (layoutView.Visibility != Visibility.Visible) return;

        if (mode != WindowPlacement.Dock)
        {
            layoutHost.Width = WindowPlacement.CanvasWidth;
            layoutHost.Height = WindowPlacement.CanvasHeight;
            layoutCanvas.Margin = new Thickness(0, CanvasClearance(), 0, 0);
            return;
        }

        double top = double.MaxValue, bottom = double.MinValue;
        foreach (var (id, rect) in Prefs.Layout.ActivePreset.Rects)
        {
            if (!Prefs.Layout.ActivePreset.IsShownByDefault(id)) continue;
            top = Math.Min(top, rect.Y);
            bottom = Math.Max(bottom, rect.Y + rect.H);
        }
        if (top == double.MaxValue || bottom <= top) { top = 0; bottom = WindowPlacement.CanvasHeight; }

        layoutHost.Width = WindowPlacement.CanvasWidth;
        layoutHost.Height = Math.Max(40, Config.BarThickness);
        layoutCanvas.Margin = new Thickness(0, -top, 0, 0);
    }

    /// <summary>
    /// How far the canvas has to move down so its cards start below the header.
    ///
    /// A canvas preset's rectangles are measured from the top of the panel, but the header is
    /// drawn in front of the canvas rather than inside it - so a preset whose first row starts
    /// inside the header has its top pixels hidden under the app name and the header buttons.
    /// Compact did exactly that (its first row is at y=34, the header ends at 40). The canvas
    /// is pushed down by the difference plus two clear pixels, and never further than the slack
    /// at the bottom: clipping the last card to fix the first one is not a fix.
    /// </summary>
    private double CanvasClearance()
    {
        if (panelBody.Visibility != Visibility.Visible) return 0;

        // The header is measured by now in every path that matters (ApplyPlacement runs after
        // the first layout); the fallback keeps the very first pass from overlapping.
        double headerHeight = panelHeader.ActualHeight > 0 ? panelHeader.ActualHeight : 26;
        double headerBottom = panelBody.Margin.Top + panelHeader.Margin.Top + headerHeight;
        if (headerBottom <= 0) return 0;

        double top = double.MaxValue, bottom = double.MinValue;
        foreach (var widget in WidgetCatalog.All)
        {
            var placement = Prefs.Layout.PlacementFor(widget);
            if (!placement.Enabled) continue;
            top = Math.Min(top, placement.Y);
            bottom = Math.Max(bottom, placement.Y + placement.H);
        }
        if (top == double.MaxValue || bottom <= top) return 0;

        double want = headerBottom + 2 - top;
        double slack = WindowPlacement.CanvasHeight - bottom;
        return Math.Clamp(want, 0, Math.Max(0, slack));
    }

    /// <summary>
    /// A bar or an island only works drawn on the canvas: the Classic grid is fixed at its
    /// own size, so it cannot be a strip or a pill. Entering one of those modes therefore
    /// moves off Classic - and only off Classic, never off a preset the user chose.
    /// </summary>
    private void EnsureCanvasForFormFactor()
    {
        string mode = Mode;
        if (mode is not (WindowPlacement.Dock or WindowPlacement.Island)) return;
        if (!string.Equals(Prefs.Layout.Preset, LayoutPresets.Classic, StringComparison.Ordinal)) return;

        Prefs.Layout.Preset = mode == WindowPlacement.Dock ? LayoutPresets.Strip : LayoutPresets.Compact;
        Log.Write("form factor " + mode + " needs the canvas: preset -> " + Prefs.Layout.Preset);
        Prefs.Save();
    }

    /// <summary>
    /// Saves where a floating window was left, on the monitor it was left on, so the next
    /// start puts it back. Written once per drag, never per frame.
    /// </summary>
    private void RememberFloatingRect(IntPtr h)
    {
        if (Mode != WindowPlacement.Floating || !Win32.GetWindowRect(h, out var r)) return;
        try
        {
            var center = new System.Drawing.Point((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
            var screen = System.Windows.Forms.Screen.AllScreens
                .FirstOrDefault(s => s.Bounds.Contains(center)) ?? TargetScreen();
            if (screen is null || string.IsNullOrWhiteSpace(screen.DeviceName)) return;

            Config.FloatingRects[screen.DeviceName] = new SavedRect
            {
                X = r.Left,
                Y = r.Top,
                W = r.Right - r.Left,
                H = r.Bottom - r.Top,
            };
            var error = SaveConfig();
            if (error is not null) Log.Write("remember rect failed: " + error);
            else Log.Write("remembered rect on " + screen.DeviceName + ": " +
                           r.Left + "," + r.Top + " " + (r.Right - r.Left) + "x" + (r.Bottom - r.Top));
        }
        catch (Exception ex) { Log.Write("remember rect failed: " + ex.Message); }
    }

    // ---------------- capture ----------------

    /// <summary>
    /// Renders the window to a PNG without depending on what is on screen, so a docs or
    /// CI capture cannot pick up another window. Used by `--screenshot <png>`.
    /// </summary>
    public void CaptureTo(string path)
    {
        // One line of evidence: what the capture is actually showing.
        Log.Write("capture: " + ActualWidth + "x" + ActualHeight + " mode=" + Mode +
                  " pill=" + (islandPill.IsVisible ? islandPill.ActualWidth + "x" + islandPill.ActualHeight : "hidden") +
                  " body=" + panelBody.Visibility + " view=" + layoutView.Visibility);
        Capture.ToPng(this, path);
    }

    // ---------------- lifecycle ----------------

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        PlaceOnMonitor(hwnd);
        UpdateIslandMode();
        ApplyHotkeys();
        WatchWorkArea(hwnd);
        WatchShell();
        ApplyTopmost(hwnd, WantTopmost);

        // The window is created topmost because Windows refuses to add that band
        // later; if the user has not opted in, drop it to the bottom right away.
        if (!WantTopmost) Win32.PinToBottom(hwnd);

        var reassert = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        int ticks = 0;
        reassert.Tick += (_, _) =>
        {
            if (++ticks > 5) { reassert.Stop(); return; }
            ApplyTopmost(hwnd, WantTopmost);
            if (!WantTopmost) Win32.PinToBottom(hwnd);
        };
        reassert.Start();

        // Desktop-widget behaviour: the panel is the most background window on its
        // monitor. Anything that raises it is undone within a second, and the activation
        // policy is re-checked in the same pass so a form-factor or topmost change cannot
        // leave the two out of step. While the panel is genuinely active - the owner
        // clicked into a text box - it is left alone, because fighting the keyboard for
        // the z-order is what would take focus away mid-typing.
        var watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        watchdog.Tick += (_, _) =>
        {
            ApplyActivationPolicy(hwnd);
            if (WantTopmost)
            {
                if (!Win32.IsTopmost(hwnd)) ApplyTopmost(hwnd, true);
            }
            else
            {
                Park(endKeyboardHold: false);
            }
        };
        watchdog.Start();
        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Tick += (_, _) => UpdateClock();
        _clockTimer.Start();

        _metricTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _metricTimer.Tick += (_, _) => UpdateMetrics();
        _metricTimer.Start();

        _procTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _procTimer.Tick += (_, _) => UpdateTables();
        _procTimer.Start();

        var perfTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        perfTimer.Tick += (_, _) => Perf.FlushIfDue();
        perfTimer.Start();

        Motion.FadeSlideIn(rootBorder, Motion.Durations.Slow, 0);

        // After the first layout, so every card that exists is findable by the walk.
        AttachMotionToControls();

        // The parked panel still has to answer a click into a text box (see the handler).
        PreviewMouseLeftButtonDown += Panel_PreviewMouseDown;

        // Services that cannot see the settings get the one value they need, here and in
        // the row that changes it.
        Processes.ShowIcons = Prefs.Tables.ShowIcons;

        Log.Write("Loaded: size=" + Width + "x" + Height + " topmost=" + Topmost + " monitor=" + Config.MonitorIndex);

        // The flash glow follows the accent, but the accent is only derived once a phone
        // is known. Give the overlay the palette default now so it is never transparent
        // when a notification arrives before the first phone poll.
        if (FindResource("AccentBrush") is SolidColorBrush accent) ApplyFlashBrush(accent.Color);

        // First run (or first run since the flag was added): if the phone half cannot
        // work yet, say what is missing once instead of leaving an offline card with no
        // explanation. It never reopens on its own after that.
        if (!Prefs.ConnectionChecklistSeen)
        {
            var firstRun = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            firstRun.Tick += async (_, _) =>
            {
                firstRun.Stop();
                if (Nectar.AgentReady && ForegroundPhone?.Online == true) return;
                ShowConnectionChecklist();
            };
            firstRun.Start();
        }

        EnsureCanvasForFormFactor();
        Layout.Initialize(name => FindName(name) as FrameworkElement, layoutCanvas, layoutView);
        Layout.Apply(Prefs.Layout);
        ApplyContentShape(Mode);
        if (Mode == WindowPlacement.Island) SetIslandBodyVisible(_island.Expanded);

        StartEarbuds();
        StartBattery();

        if (App.DemoMode) ApplyDemo();

        LayoutDump.ScheduleIfRequested(this);
        UpdateClock();
        UpdateMetrics();
        UpdateTables();
        InitPanels();
        InitProfileSwitch();
    }

    /// <summary>The header's Settings button: the same window the tray opens.</summary>
    private void Todo_Click(object sender, RoutedEventArgs e)
    {
        if (System.Windows.Application.Current is App app) app.OpenTodo();
        Log.Event("app", "to-do opened from the panel header");
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (System.Windows.Application.Current is App app) app.OpenSettings();
        Log.Event("app", "settings opened from the panel header");
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (WantTopmost) return;
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        // Back to parked: the click that activated a text box is over, so the window can
        // be non-activating again and dropped under everything else.
        _keyboardHold = false;
        Win32.PinToBottom(h);
        ApplyActivationPolicy(h);
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!AllowClose) { e.Cancel = true; return; }
        try
        {
            Cts.Cancel();
            Wake();
            ShutdownPanels();
            StopProfileSwitch();
            _clockTimer?.Stop(); _metricTimer?.Stop(); _procTimer?.Stop();
            MetricsSys.Dispose();
            Nectar.Dispose();
            CloseEarbuds();
            try
            {
                var h = new WindowInteropHelper(this).Handle;
                if (h != IntPtr.Zero && _showHotkeyRegistered) Win32.UnregisterHotkey(h, ShowHotkeyId);
                if (h != IntPtr.Zero && _openNectarHotkeyRegistered)
                    Win32.UnregisterHotkey(h, OpenNectarHotkeyId);
                if (h != IntPtr.Zero) Win32.UnwatchSession(h);
            }
            catch { /* the handle may already be gone */ }
        }
        catch { }
    }

    // ---------------- jalali calendar ----------------

    private static readonly string[] JalaliMonths =
    {
        "Farvardin", "Ordibehesht", "Khordad", "Tir", "Mordad", "Shahrivar",
        "Mehr", "Aban", "Azar", "Dey", "Bahman", "Esfand",
    };

    /// <summary>Gregorian to Solar Hijri (Jalali), the standard 33-year cycle arithmetic.</summary>
    internal static (int year, int month, int day) ToJalali(DateTime g)
    {
        int[] monthDays = { 0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334 };
        int gy = g.Year, gm = g.Month, gd = g.Day;
        int gy2 = gm > 2 ? gy + 1 : gy;

        int days = 355666 + 365 * gy + (gy2 + 3) / 4 - (gy2 + 99) / 100 + (gy2 + 399) / 400
                   + gd + monthDays[gm - 1];

        int jy = -1595 + 33 * (days / 12053);
        days %= 12053;
        jy += 4 * (days / 1461);
        days %= 1461;
        if (days > 365)
        {
            jy += (days - 1) / 365;
            days = (days - 1) % 365;
        }

        int jm, jd;
        if (days < 186) { jm = 1 + days / 31; jd = 1 + days % 31; }
        else { jm = 7 + (days - 186) / 30; jd = 1 + (days - 186) % 30; }
        return (jy, jm, jd);
    }

    // ---------------- toast ----------------

    private DispatcherTimer? _toastTimer;

    internal void Toast(string message)
    {
        txtToast.Text = message;
        txtToast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));

        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer?.Stop();
            txtToast.BeginAnimation(OpacityProperty,
                new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(450)) { BeginTime = TimeSpan.FromSeconds(0.4) });
        };
        _toastTimer.Start();
    }

    // ---------------- clock ----------------

    private void BuildClock()
    {
        clockCanvas.Children.Clear();
        var lineBrush = (Brush)FindResource("LineBrush");
        var dimBrush = (Brush)FindResource("DimBrush");
        for (int i = 0; i < 60; i++)
        {
            bool major = i % 5 == 0;
            double ang = i * 6 * Math.PI / 180.0;
            double r1 = major ? 68 : 73;
            const double r2 = 78;
            clockCanvas.Children.Add(new Line
            {
                X1 = Cx + Math.Sin(ang) * r1,
                Y1 = Cy - Math.Cos(ang) * r1,
                X2 = Cx + Math.Sin(ang) * r2,
                Y2 = Cy - Math.Cos(ang) * r2,
                Stroke = major ? dimBrush : lineBrush,
                StrokeThickness = major ? 2 : 1,
            });
        }
        _hourHand = new Line { X1 = Cx, Y1 = Cy, X2 = Cx, Y2 = Cy - 38, Stroke = (Brush)FindResource("TextBrush"), StrokeThickness = 5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        _minHand = new Line { X1 = Cx, Y1 = Cy, X2 = Cx, Y2 = Cy - 55, Stroke = (Brush)FindResource("TextBrush"), StrokeThickness = 3.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        _secHand = new Line { X1 = Cx, Y1 = Cy, X2 = Cx, Y2 = Cy - 64, Stroke = (Brush)FindResource("YellowBrush"), StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        _hourHand.RenderTransform = _hourRot;
        _minHand.RenderTransform = _minRot;
        _secHand.RenderTransform = _secRot;
        clockCanvas.Children.Add(_hourHand);
        clockCanvas.Children.Add(_minHand);
        clockCanvas.Children.Add(_secHand);
        var dot = new Ellipse { Width = 7, Height = 7, Fill = (Brush)FindResource("AccentBrush") };
        clockCanvas.Children.Add(dot);
        Canvas.SetLeft(dot, Cx - 3.5);
        Canvas.SetTop(dot, Cy - 3.5);
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        timeText.Text = now.ToString("HH:mm:ss");
        dateText.Text = now.ToString("dddd, d MMMM yyyy");
        if (UsesPersianCalendar)
        {
            var (jy, jm, jd) = ToJalali(now);
            jalaliText.Text = jd + " " + JalaliMonths[jm - 1] + " " + jy;
            jalaliText.Visibility = Visibility.Visible;
        }
        else
        {
            jalaliText.Text = "";
            jalaliText.Visibility = Visibility.Collapsed;
        }
        if (_calendarDay != now.Date) { _calendarDay = now.Date; BuildCalendar(); }
        UpdateHost(now);
        UpdateUntil();
        dayText.Text = now.ToString("yyyy") + "  -  week " + System.Globalization.ISOWeek.GetWeekOfYear(now);
        double secDeg = now.Second * 6 + now.Millisecond * 0.006;
        double minDeg = now.Minute * 6 + now.Second * 0.1;
        double hourDeg = (now.Hour % 12) * 30 + now.Minute * 0.5;

        // A hand only ever moves forward, by the shortest way round: ClockMath.Advance
        // explains why a "wrap correction" here is what used to send the second hand a
        // full turn backwards every minute.
        secDeg = ClockMath.Advance(_secAngle, secDeg);
        minDeg = ClockMath.Advance(_minAngle, minDeg);
        hourDeg = ClockMath.Advance(_hourAngle, hourDeg);

        AnimateAngle(_secRot, secDeg, 220);
        AnimateAngle(_minRot, minDeg, 220);
        AnimateAngle(_hourRot, hourDeg, 220);
        _secAngle = secDeg; _minAngle = minDeg; _hourAngle = hourDeg;
    }

    private void UpdateHost(DateTime now)
    {
        // The PC-name/uptime block was replaced by the music panel (GOAL 6).
    }

    private static string LocalIPv4()
    {
        try
        {
            var candidates = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
                .Where(n => n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
                .Where(n => n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Tunnel)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                .Select(a => a.Address.ToString())
                .Where(a => !a.StartsWith("169.254."))
                .ToList();
            return candidates.FirstOrDefault() ?? "";
        }
        catch { return ""; }
    }

    private static void AnimateAngle(RotateTransform rot, double to, int ms)
    {
        rot.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    private const double RingThickness = 6;

    /// <summary>The ring's length in stroke-thickness units, which is what a dash array uses.</summary>
    private static double RingDash => 2 * Math.PI * RingR / RingThickness;

    private double _ringOffset = -1;

    /// <summary>
    /// The ring is one fixed circle whose visible length is a dash, so a level change moves
    /// StrokeDashOffset instead of rebuilding an arc - the plan's rule for a sweep (11.3),
    /// and it stops the geometry being rebuilt on every poll too. Built once, lazily.
    /// </summary>
    private void InitBatteryRing()
    {
        batteryArc.Data = new EllipseGeometry(new Point(RingCx, RingCy), RingR, RingR);
        batteryArc.StrokeThickness = RingThickness;
        batteryArc.StrokeDashArray = new DoubleCollection { RingDash, RingDash };
        batteryArc.StrokeDashCap = PenLineCap.Round;
        // An ellipse starts at three o'clock; the ring has always started at twelve.
        batteryArc.RenderTransform = new RotateTransform(-90, RingCx, RingCy);
        _ringOffset = RingDash;                       // nothing visible until a level arrives
        batteryArc.StrokeDashOffset = _ringOffset;
    }

    /// <summary>Battery arc for the ring: starts at 12 o'clock and sweeps clockwise.</summary>
    internal void SetBatteryRing(int? level)
    {
        if (batteryArc.Data is null) InitBatteryRing();

        if (level is not int v || v < 0)
        {
            SweepRingTo(RingDash);                    // a full gap: nothing drawn, no arc
            txtBattery.Text = "--%";
            return;
        }

        v = Math.Clamp(v, 0, 100);
        txtBattery.Text = v + "%";
        batteryArc.Stroke = v <= 15 ? (Brush)FindResource("RedBrush")
                          : v <= 35 ? (Brush)FindResource("YellowBrush")
                          : AccentLive;

        // 100 % would leave no gap, so the dash's end would meet its own start; a hair short
        // keeps the round caps from overlapping.
        double pct = Math.Min(v / 100.0, 0.998);
        SweepRingTo(RingDash * (1 - pct));
    }

    /// <summary>Moves the ring's dash. The first move snaps; later ones sweep.</summary>
    private void SweepRingTo(double offset)
    {
        double from = _ringOffset < 0 ? offset : _ringOffset;
        _ringOffset = offset;
        Motion.RingSweep(batteryArc, from, offset);
    }

    // ---------------- metrics ----------------

    private double _netScale = 1;
    private DateTime _lastMetrics = DateTime.MinValue;
    private DateTime _lastTables = DateTime.MinValue;

    private void UpdateMetrics()
    {
        // Six cards share one sampler, so the group is what decides: with every metric
        // card off there is nothing on screen to sample for, and the loop does nothing.
        if (!WidgetProviders.AnyEnabled(IsWidgetEnabled, WidgetProviders.Metrics)) return;

        // The timer is a heartbeat, not the schedule: the sampling period is a setting.
        var now = DateTime.UtcNow;
        if ((now - _lastMetrics).TotalSeconds < Prefs.Metrics.EffectiveSampleSeconds) return;
        _lastMetrics = now;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            MetricsSys.Sample();
            MetricsSys.SampleIo();

            double cpu = MetricsSys.Cpu, ram = MetricsSys.Ram, gpu = MetricsSys.Gpu, disk = MetricsSys.Disk, net = MetricsSys.NetMBps;
            Series["cpu"].Push(cpu); Series["ram"].Push(ram); Series["gpu"].Push(gpu); Series["disk"].Push(disk); Series["net"].Push(net);
            Series["cputemp"].Push(MetricsSys.CpuTempC ?? 0);
            Series["gputemp"].Push(MetricsSys.GpuTempC ?? 0);

            vCpu.Text = cpu.ToString("0") + "%";
            vRam.Text = ram.ToString("0") + "%";
            vRamAmt.Text = Gb(MetricsSys.RamUsedBytes) + " / " + Gb(MetricsSys.TotalRamBytes) + " GB";

            vGpu.Text = MetricsSys.GpuAvailable ? gpu.ToString("0") + "%" : "n/a";
            if (MetricsSys.VramAvailable)
            {
                vGpuAmt.Text = (MetricsSys.GpuVramUsedMB!.Value / 1024.0).ToString("0.0") + " / " +
                               (MetricsSys.GpuVramTotalMB!.Value / 1024.0).ToString("0.0") + " GB";
            }
            else if (!string.IsNullOrWhiteSpace(MetricsSys.GpuName)) vGpuAmt.Text = MetricsSys.GpuName;
            else vGpuAmt.Text = "VRAM n/a";

            vDisk.Text = MetricsSys.DiskAvailable ? disk.ToString("0") + "%" : "n/a";
            vNet.Text = MetricsSys.NetAvailable ? net.ToString("0.0") : "n/a";
            netIface.Text = MetricsSys.NetAvailable ? (MetricsSys.NetInterfaceWired ? "ETH" : "WiFi") : "";

            tempCpuText.Text = MetricsSys.CpuTempAvailable ? "CPU " + MetricsSys.CpuTempC!.Value.ToString("0") + "°" : "CPU --";
            tempGpuText.Text = MetricsSys.GpuTempAvailable ? "GPU " + MetricsSys.GpuTempC!.Value.ToString("0") + "°" : "GPU --";

            RenderSpark(spCpu, hostCpu, Series["cpu"], 100, 170);
            RenderSpark(spRam, hostRam, Series["ram"], 100, 170);
            RenderSpark(spGpu, hostGpu, Series["gpu"], 100, 170);
            RenderSpark(spDisk, hostDisk, Series["disk"], 100, 170);
            RenderSpark(spCpuTemp, hostTemp, Series["cputemp"], 100, 170);
            RenderSpark(spGpuTemp, hostTemp, Series["gputemp"], 100, 170);

            double peak = Math.Max(1.0, Series["net"].Max());
            // hold the scale with a slow decay so the network line does not jump
            _netScale = Math.Max(peak, _netScale * 0.97);
            RenderSpark(spNet, hostNet, Series["net"], _netScale, 170);
        }
        catch { }
        Perf.Add("metrics", sw.Elapsed.TotalMilliseconds);
    }

    private static string Gb(ulong bytes) => (bytes / 1073741824.0).ToString("0.0");

    private static void RenderSpark(Polyline pl, Canvas host, RingBuffer buf, double max, int slideMs)
    {
        double w = Math.Max(10, host.ActualWidth);
        double h = Math.Max(10, host.ActualHeight);
        var data = buf.Snapshot();
        int n = Math.Clamp(buf.Count, 1, data.Length);
        int start = data.Length - n;
        var pts = new PointCollection();
        if (n == 1)
        {
            double y0 = h - 2 - (h - 4) * Math.Clamp(data[start] / max, 0, 1);
            pts.Add(new Point(0, y0));
            pts.Add(new Point(w, y0));
        }
        else
        {
            for (int i = 0; i < n; i++)
            {
                double x = (double)i / (n - 1) * w;
                double y = h - 2 - (h - 4) * Math.Clamp(data[start + i] / max, 0, 1);
                pts.Add(new Point(x, y));
            }
        }
        pl.Points = pts;
        if (pl.RenderTransform is not TranslateTransform shift)
        {
            shift = new TranslateTransform();
            pl.RenderTransform = shift;
        }
        // Slide the freshly drawn line in from one step so it scrolls smoothly
        // instead of snapping a pixel row each tick. Motion Off or Reduced skips the
        // slide entirely: the line simply appears in its new place, and seven sparklines
        // stop keeping the compositor awake for 170 ms of every second.
        if (!Motion.Enabled || Motion.Reduced)
        {
            shift.BeginAnimation(TranslateTransform.XProperty, null);
            shift.X = 0;
            return;
        }
        double step = n > 1 ? w / (n - 1) : 0;
        shift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(step, 0, TimeSpan.FromMilliseconds(slideMs))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            });
    }

    private bool _tableThrottled;

    private void UpdateTables()
    {
        // Both tables share one pass; with neither on, no process is enumerated at all.
        if (!WidgetProviders.AnyEnabled(IsWidgetEnabled, WidgetProviders.ProcessTables))
        {
            Perf.Add("tables", 0);
            return;
        }

        // Same as the metrics: the timer's cadence is not the refresh rate.
        var now = DateTime.UtcNow;
        if ((now - _lastTables).TotalSeconds < Prefs.Tables.EffectiveRefreshSeconds)
        {
            Perf.Add("tables", 0);
            return;
        }
        _lastTables = now;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        // A fullscreen game or presentation hides the panel anyway; enumerating every
        // process (and pulling icons off disk) while it runs is pure interference.
        bool fullscreen = Win32.IsFullscreenAppActive();
        if (fullscreen != _tableThrottled)
        {
            _tableThrottled = fullscreen;
            Log.Event("perf", fullscreen ? "fullscreen app detected: process tables paused"
                                          : "fullscreen app gone: process tables resumed");
        }
        if (fullscreen) { Perf.Add("tables", 0); return; }
        if (App.DemoMode) { Perf.Add("tables", 0); return; }   // the demo list is fixed

        try
        {
            FitTableRows();
            Processes.SampleOnce();
            lvRam.ItemsSource = Processes.ByRam;
            lvCpu.ItemsSource = Processes.ByCpu;
        }
        catch { }
        Perf.Add("tables", sw.Elapsed.TotalMilliseconds);
    }

    // ---------------- shared helpers ----------------

    internal void Ui(Action a) => Dispatcher.BeginInvoke(new Action(() => { try { a(); } catch { } }));

    private void ApplyTopmost(IntPtr h, bool on)
    {
        Topmost = on;
        if (h == IntPtr.Zero) return;
        Win32.SetTopmost(h, on);
        bool actual = Win32.IsTopmost(h);
        if (actual != _topmostLogged)
        {
            _topmostLogged = actual;
            Log.Write("topmost requested=" + on + " actual=" + actual);
        }
    }

    internal void SetTopmost(bool on)
    {
        Config.Topmost = on;
        var hwndTop = new WindowInteropHelper(this).Handle;
        ApplyTopmost(hwndTop, on);
        ApplyActivationPolicy(hwndTop);
    }

    internal void SetActStatus(string? s) => txtActStatus.Text = s ?? "";

    internal void SetNectarStatus(bool ok, string msg)
    {
        dotNectar.Fill = (Brush)FindResource(ok ? "GreenBrush" : "RedBrush");
        nectarStatus.Text = "NectarLink: " + msg;
    }

    private Color FindColor(string key) => ((SolidColorBrush)FindResource(key)).Color;

    private void SetPill(Button b, bool on, string label)
    {
        b.Content = label;
        // A pill is a fill with the panel's dark ink on it, so it takes the fill accent
        // (light enough for that ink) rather than the accent used for text and edges.
        TintPill(b, FindColor(on ? "AccentFillBrush" : "CardAltBrush"),
                    on ? Color.FromRgb(0x0B, 0x12, 0x0A) : FindColor("TextBrush"));
        b.ToolTip = null;
    }

    /// <summary>Cross-fades a pill between its off and on colours.</summary>
    private static void TintPill(Button b, Color bg, Color fg)
    {
        if (b.Background is not SolidColorBrush bgBrush || bgBrush.IsFrozen)
        {
            bgBrush = new SolidColorBrush(bg);
            b.Background = bgBrush;
        }
        if (b.Foreground is not SolidColorBrush fgBrush || fgBrush.IsFrozen)
        {
            fgBrush = new SolidColorBrush(fg);
            b.Foreground = fgBrush;
        }
        Fade(bgBrush, bg, 240);
        Fade(fgBrush, fg, 240);
    }

    private static void Fade(SolidColorBrush brush, Color to, int ms)
    {
        if (brush.IsFrozen) return;
        brush.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(to, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    // ---------------- process tables ----------------

    private void Table_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListView lv) return;
        DependencyObject? dep = e.OriginalSource as DependencyObject;
        while (dep != null && dep is not ListViewItem) dep = VisualTreeHelper.GetParent(dep);
        if (dep is ListViewItem item)
        {
            item.IsSelected = true;
            lv.SelectedItem = item.DataContext;
        }
    }

    private double _rowMinHeight;

    /// <summary>
    /// Pick how many rows fit and stretch them so the last one lands on the card's
    /// bottom padding instead of leaving a strip of empty card.
    /// </summary>
    private void FitTableRows()
    {
        double listH = lvRam.ActualHeight;
        if (listH < 60) return;

        int fit = Math.Clamp((int)Math.Floor((listH + 2) / 27.0), 6, 40);
        Processes.Limit = fit;

        double target = Math.Floor(listH / fit * 2) / 2;
        if (Math.Abs(target - _rowMinHeight) > 0.6)
        {
            _rowMinHeight = target;
            var style = new Style(typeof(ListViewItem), (Style)FindResource("RowStyle"));
            style.Setters.Add(new Setter(MinHeightProperty, target));
            lvRam.ItemContainerStyle = style;
            lvCpu.ItemContainerStyle = style;
        }
    }

    private void Table_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not ListView lv || lv.ContextMenu == null) return;
        foreach (var item in lv.ContextMenu.Items.OfType<MenuItem>()) item.Tag = lv.SelectedItem;
        if (lv.SelectedItem == null) e.Handled = true;
    }

    private void EndTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi || mi.Tag is not TopProcesses.Proc p) return;
        EndTask(p);
    }

    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso",
        "svchost", "fontdrvhost", "dwm", "audiodg", "sihost", "explorer", "ctfmon", "wininit",
    };

    private void EndTask(TopProcesses.Proc p)
    {
        if (p.Pid <= 4 || p.Pid == Environment.ProcessId)
        {
            Toast("That process is protected.");
            return;
        }
        if (Protected.Contains(p.Name))
        {
            Toast(p.Name + " is a Windows process - not ending it.");
            return;
        }

        var answer = MessageBox.Show(
            "End " + p.Name + " (PID " + p.Pid + ")?\n\nUnsaved work in that app will be lost.",
            "Amberpane", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            using var proc = System.Diagnostics.Process.GetProcessById(p.Pid);
            proc.Kill();
            Toast("Ended " + p.Name + " (" + p.Pid + ")");
        }
        catch (Exception ex)
        {
            Toast("Could not end " + p.Name + ": " + ex.Message);
        }
        UpdateTables();
    }

    // ---------------- click handlers ----------------

    private async void ToggleSetting_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || ForegroundPhone is not PhoneState p || !p.Online) return;
        string setting = (b.Tag as string) ?? "";
        var args = new Dictionary<string, object?> { ["device"] = p.Id, ["setting"] = setting };
        if (setting == "ringer")
        {
            args["mode"] = p.Ringer switch { "ring" => "vibrate", "vibrate" => "silent", _ => "ring" };
        }
        else
        {
            bool on = setting switch
            {
                "wifi" => p.Wifi,
                "bluetooth" => p.Bluetooth,
                "dnd" => p.Dnd,
                "flashlight" => p.Flashlight,
                _ => false,
            };
            args["on"] = !on;
        }

        SetActStatus("Sending " + setting + "...");
        var r = await Nectar.AgentWithConfirmationAsync("phone.settings_set", args, s => Ui(() => SetActStatus(s)), Cts.Token);
        SetActStatus(r.Ok ? "Done - " + setting : r.Explain);
        // One log line per tap: the status line is transient, the log is how a "the button
        // did nothing" report can be answered later.
        Log.Event("phone", setting + " -> " + (r.Ok ? "ok" : r.Code + " (" + r.Explain + ")"));
        if (r.Ok) Wake();
    }

    /// <summary>The phone the second card is showing, so its colour can follow it.</summary>
    private PhoneState? _lastBgPhone;

    /// <summary>
    /// Tints the second phone's card with that phone's own hue, so two phones are two
    /// colours at a glance: A55 blue in front means the A21s card is green, and swapping
    /// them swaps the colours. A phone with no hue of its own leaves the card neutral.
    /// </summary>
    internal void PaintSecondPhoneAccent()
    {
        if (bgCard is null || bgBattery is null) return;

        var hue = _lastBgPhone is null
            ? null
            : PhoneHue.Override(Prefs.PhoneHues, _lastBgPhone.Id, _lastBgPhone.Name);
        if (hue is null)
        {
            bgBattery.Foreground = (Brush)FindResource("TextBrush");
            bgCard.SetResourceReference(Border.BorderBrushProperty, "LineSoftBrush");
            bgCard.BorderThickness = new Thickness(1);
            return;
        }

        var c = FromHsl(((hue.Value % 360) + 360) % 360, 0.62, 0.63);
        var accent = new SolidColorBrush(c);
        accent.Freeze();
        bgBattery.Foreground = accent;
        var edge = new SolidColorBrush(Color.FromArgb(150, c.R, c.G, c.B));
        edge.Freeze();
        bgCard.BorderBrush = edge;
        bgCard.BorderThickness = new Thickness(1, 1, 1, 2);
    }

    private void BgCard_Click(object sender, MouseButtonEventArgs e)
    {
        List<PhoneState> copy;
        lock (PhoneLock) copy = Phones.ToList();
        var other = copy.FirstOrDefault(x => x.Id != ForegroundPhone?.Id);
        if (other != null)
        {
            ForegroundPhone = other;
            SetActStatus("Showing " + other.Name);
            Wake();
        }
    }

    private void Reply_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is NotificationItem n) { n.IsReplying = true; n.BusyText = ""; }
    }

    private void ReplyCancel_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is NotificationItem n) { n.IsReplying = false; n.BusyText = ""; }
    }

    private async void ReplySend_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not NotificationItem n) return;
        var reply = n.ReplyAction;
        if (reply == null) { n.BusyText = "No reply action on this notification."; return; }
        var text = (n.ReplyText ?? "").Trim();
        if (text.Length == 0) { n.BusyText = "Type a reply first."; return; }
        var args = new Dictionary<string, object?>
        {
            ["device"] = n.DeviceId,
            ["key"] = n.Key,
            ["action"] = reply.Id,
            ["text"] = text,
        };
        await RunActionAsync("notification.reply", args, n);
    }

    private async void Dismiss_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not NotificationItem n) return;
        var args = new Dictionary<string, object?> { ["device"] = n.DeviceId, ["key"] = n.Key };
        await RunActionAsync("notification.dismiss", args, n);
    }

    private async void NotifAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not NotificationItem n || b.CommandParameter is not NotifAction act) return;
        var args = new Dictionary<string, object?> { ["device"] = n.DeviceId, ["key"] = n.Key, ["action"] = act.Id };
        await RunActionAsync("notification.action", args, n);
    }
}
