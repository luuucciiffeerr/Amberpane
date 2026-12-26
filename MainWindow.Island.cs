using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Amberpane;

/// <summary>
/// The island form factor: a small pill at a screen edge that opens into the panel when
/// the pointer means it. The rules that decide open and close live in
/// <see cref="IslandHover"/>; this file only carries them out against a real window - one
/// resize to the final size, one fade, never an animated width.
///
/// While collapsed the window carries WS_EX_NOACTIVATE, so hovering it never takes focus
/// away from whatever the user is typing in. It is dropped only when the panel opens,
/// because the composer inside needs a real keystroke focus to be worth anything.
/// </summary>
public partial class MainWindow
{
    private readonly IslandHover _island = new();
    private DispatcherTimer? _islandTimer;
    private DateTime _islandLastTick = DateTime.MinValue;
    private bool _islandKeysHooked;

    /// <summary>Starts or stops the hover watch. Called whenever the mode changes.</summary>
    private void UpdateIslandMode()
    {
        bool island = Mode == WindowPlacement.Island;

        if (island)
        {
            if (_islandTimer is null)
            {
                _islandTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                _islandTimer.Tick += IslandTick;
            }
            _islandLastTick = DateTime.UtcNow;
            _islandTimer.Start();
            if (!_islandKeysHooked)
            {
                _islandKeysHooked = true;
                PreviewKeyDown += IslandPreviewKeyDown;
            }
            islandPill.Visibility = _island.Expanded ? Visibility.Collapsed : Visibility.Visible;
            SetIslandChrome(collapsed: !_island.Expanded);
            Log.Write("island: watch started, pill=" + islandPill.Visibility + " expanded=" + _island.Expanded);
        }
        else
        {
            _islandTimer?.Stop();
            bool wasOpen = _island.Expanded || _island.Pinned;
            _island.Reset();
            if (_islandExpanded || wasOpen)
            {
                _islandExpanded = false;
                islandPill.Visibility = Visibility.Collapsed;
                rootBorder.Opacity = 1;
            }
            SetIslandBodyVisible(true);
            SetIslandChrome(collapsed: false);
        }
    }

    /// <summary>
    /// While the island is parked, only the pill is on screen: the panel behind it would
    /// otherwise be laid out at pill size every frame for nothing. Opening puts the canvas
    /// back exactly as the layout engine had it.
    /// </summary>
    private void SetIslandBodyVisible(bool visible)
    {
        panelBody.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        layoutView.Visibility = visible
            ? (Layout.IsCanvasMode ? Visibility.Visible : Visibility.Collapsed)
            : Visibility.Collapsed;
        UpdateRemindersVisibility();
    }

    /// <summary>Collapsed means "do not take focus"; open means "the user may type here".</summary>
    private void SetIslandChrome(bool collapsed)
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        try
        {
            long ex = Win32.GetExStyle(h);
            long wanted = collapsed ? ex | Win32.WS_EX_NOACTIVATE : ex & ~Win32.WS_EX_NOACTIVATE;
            if (wanted != ex) Win32.SetExStyle(h, wanted);
        }
        catch { /* the window is going away */ }
    }

    private void IslandTick(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        int elapsed = (int)Math.Clamp((now - _islandLastTick).TotalMilliseconds, 0, 5000);
        _islandLastTick = now;

        // The cursor is read from Win32 rather than WPF: WPF's position stops updating
        // once the pointer is outside the window, which is precisely when the answer
        // "has it left?" has to be right.
        var (sx, sy) = Win32.CursorPos();
        Point p;
        try { p = PointFromScreen(new Point(sx, sy)); }
        catch { return; }

        double b = IslandHover.HysteresisDip;
        bool inside = p.X >= -b && p.Y >= -b && p.X <= ActualWidth + b && p.Y <= ActualHeight + b;

        if (!_island.Expanded) UpdateIslandPill();

        ApplyIslandAction(_island.Tick(inside, elapsed));
    }

    /// <summary>
    /// The pill's three values are the panel's own values, read rather than re-derived, so
    /// the parked state can never disagree with the open panel about the same number.
    /// </summary>
    private void UpdateIslandPill()
    {
        try
        {
            txtIslandTime.Text = DateTime.Now.ToString("HH:mm");
            txtIslandPhone.Text = string.IsNullOrWhiteSpace(txtBattery.Text) || txtBattery.Text == "--%"
                ? ""
                : txtBattery.Text;
            dotIslandNectar.Fill = dotNectar.Fill;
        }
        catch
        {
            // A pill that misses one tick is still a pill; the panel keeps running.
        }
    }

    private void IslandPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        ApplyIslandAction(_island.Collapse());
        e.Handled = true;
    }

    /// <summary>The pill is the collapsed state: clicking it opens the panel and pins it.</summary>
    private void IslandPill_Click(object sender, MouseButtonEventArgs e)
    {
        ApplyIslandAction(_island.TogglePin());
        e.Handled = true;
    }

    private void ApplyIslandAction(IslandHover.Action action)
    {
        if (action == IslandHover.Action.None) return;
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;

        if (action == IslandHover.Action.Expand)
        {
            _islandExpanded = true;
            SetIslandChrome(collapsed: false);
            islandPill.Visibility = Visibility.Collapsed;
            SetIslandBodyVisible(true);
            _placing = true;
            try { PlaceOnMonitor(h); }
            finally { _placing = false; }
            Motion.FadeSlideIn(rootBorder, Motion.Durations.Normal, 0);
            Log.Event("layout", "island expanded");
        }
        else
        {
            // One resize to the pill, then the pill fades in over it: the window is never
            // animated frame by frame, which is what keeps this off the layout budget.
            _islandExpanded = false;
            islandPill.Visibility = Visibility.Visible;
            SetIslandBodyVisible(false);
            _placing = true;
            try { PlaceOnMonitor(h); }
            finally { _placing = false; }
            SetIslandChrome(collapsed: true);
            Motion.FadeSlideIn(islandPill, Motion.Durations.Fast, 0);
            rootBorder.Opacity = 1;
            Log.Event("layout", "island collapsed");
        }
    }

    /// <summary>
    /// Re-runs placement with the settings as they are now: called when the settings window
    /// changes anything about where the window goes, so the change is visible at once.
    /// </summary>
    internal void ApplyPlacement()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;

        UpdateIslandMode();

        _placing = true;
        try { PlaceOnMonitor(h); }
        finally { _placing = false; }

        ApplyTopmost(h, WantTopmost);
        if (!WantTopmost) Win32.PinToBottom(h);
    }
}
