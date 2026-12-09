using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Amberpane;

/// <summary>Win32 interop: window styling, desktop (WorkerW) pinning, DPI, CPU and memory.</summary>
internal static class Win32
{
    // ---- Window styles ----
    public const long WS_EX_TOOLWINDOW = 0x00000080L;
    public const long WS_EX_NOACTIVATE = 0x08000000L;
    public const long WS_EX_APPWINDOW = 0x00040000L;
    public const long WS_EX_NOACTIVATE_TOOL = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
    private const int GWL_EXSTYLE = -20;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
    private const uint _WM_SPAWN_WORKERW = 0x052C;
    private const uint _SMTO_NORMAL = 0;

    // ---- DPI ----
    private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);
    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    public static void SetPerMonitorV2() { try { SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2); } catch { /* manifest already sets it */ } }

    // ---- Long pointer style accessors ----
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    public static long GetExStyle(IntPtr h) => GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
    public static void SetExStyle(IntPtr h, long style) => SetWindowLongPtr(h, GWL_EXSTYLE, new IntPtr(style));

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtrPtr(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    /// <summary>Moves the window without resizing or reordering it.</summary>
    public static void MoveWindow(IntPtr h, int x, int y)
        => SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

    /// <summary>Moves and resizes in one call, without touching the z-order.</summary>
    public static void MoveWindow(IntPtr h, int x, int y, int w, int ht)
        => SetWindowPos(h, IntPtr.Zero, x, y, w, ht, SWP_NOZORDER | SWP_NOACTIVATE);

    /// <summary>
    /// The stock title bar is light on a dark window; ask DWM for the dark one. Attribute 20
    /// is Windows 11 and 10 20H1+, 19 is 1809-1909; a failure on either is silent because a
    /// plain title bar is a cosmetic miss, not a reason to crash a window.
    /// </summary>
    public static void SetDarkTitleBar(System.Windows.Window window, bool dark)
    {
        try
        {
            var h = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            if (h == IntPtr.Zero) return;
            int on = dark ? 1 : 0;
            if (DwmSetWindowAttribute(h, 20, ref on, sizeof(int)) != 0)
                DwmSetWindowAttribute(h, 19, ref on, sizeof(int));
        }
        catch { }
    }

    /// <summary>Round (2) or square (1) DWM corners.</summary>
    public static void SetCorners(IntPtr h, bool round)
    {
        try
        {
            int pref = round ? 2 : 1;
            DwmSetWindowAttribute(h, 33, ref pref, sizeof(int));
        }
        catch { }
    }
    /// <summary>Effective DPI scale (1.0 = 100%) of the monitor the window is currently on.</summary>
    public static double ScaleForWindow(IntPtr h)
    {
        try { var dpi = GetDpiForWindow(h); return dpi > 0 ? dpi / 96.0 : 1.0; }
        catch { return 1.0; }
    }

    public static void SetTopmost(IntPtr h, bool topmost)
        => SetWindowPos(h, topmost ? new IntPtr(-1) : new IntPtr(-2), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

    /// <summary>Windows 11 rounded corners for a borderless window.</summary>
    public static void RoundCorners(IntPtr h)
    {
        try
        {
            int pref = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(h, 33, ref pref, sizeof(int));
        }
        catch { }
    }

    public static long ExStyleOf(IntPtr h) => GetWindowLongPtrPtr(h, GWL_EXSTYLE).ToInt64();

    public static bool IsTopmost(IntPtr h) => (ExStyleOf(h) & 0x00000008L) != 0;

    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hWnd);

    // ---- global hotkeys ----
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    /// <summary>False when another program already owns the combination.</summary>
    public static bool RegisterHotkey(IntPtr h, int id, uint modifiers, uint key)
    {
        try { return RegisterHotKey(h, id, modifiers, key); }
        catch { return false; }
    }

    public static void UnregisterHotkey(IntPtr h, int id)
    {
        try { UnregisterHotKey(h, id); } catch { /* already gone */ }
    }

    // ---- session lock / unlock ----
    // The panel must not sit on the lock screen showing the phone's messages. Windows
    // only sends WM_WTSSESSION_CHANGE to a window that asked for it, so registration is
    // per window and released on close - the same lifetime as the hotkey above.
    public const int WM_WTSSESSION_CHANGE = 0x02B1;
    public const int WTS_SESSION_LOCK = 0x7;
    public const int WTS_SESSION_UNLOCK = 0x8;
    private const uint NOTIFY_FOR_THIS_SESSION = 0;

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSRegisterSessionNotification(IntPtr hWnd, uint dwFlags);
    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSUnRegisterSessionNotification(IntPtr hWnd);

    /// <summary>False when the shell refused; the caller logs and carries on without it.</summary>
    public static bool WatchSession(IntPtr h)
    {
        try { return WTSRegisterSessionNotification(h, NOTIFY_FOR_THIS_SESSION); }
        catch { return false; }
    }

    public static void UnwatchSession(IntPtr h)
    {
        try { WTSUnRegisterSessionNotification(h); } catch { /* already gone */ }
    }

    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    public const uint GW_HWNDNEXT = 2;
    public static IntPtr ForegroundWindow() => GetForegroundWindow();
    /// <summary>The window directly below h in the z-order, or IntPtr.Zero.</summary>
    public static IntPtr WindowBelow(IntPtr h) => GetWindow(h, GW_HWNDNEXT);
    /// <summary>Hands the foreground to another window; refuses quietly when Windows will not.</summary>
    public static bool GiveForeground(IntPtr h) { try { return h != IntPtr.Zero && SetForegroundWindow(h); } catch { return false; } }

    /// <summary>The cursor in physical screen pixels, wherever it is right now.</summary>
    public static (int x, int y) CursorPos()
    {
        try { return GetCursorPos(out var p) ? (p.X, p.Y) : (0, 0); }
        catch { return (0, 0); }
    }

    // ---- window regions: a shaped window without WS_EX_LAYERED ----
    // SetWindowRgn clips the window (and its hit testing) to the region, which is how the
    // island becomes a pill. AllowsTransparency would need a layered window, and layering
    // is what broke clicks before (decision D6), so the region is used instead.
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int widthEllipse, int heightEllipse);

    /// <summary>Clips the window to a pill: fully rounded ends, height across.</summary>
    public static void SetPillRegion(IntPtr h, int w, int ht)
    {
        if (w <= 0 || ht <= 0) return;
        try
        {
            // The region takes ownership of the handle on success.
            SetWindowRgn(h, CreateRoundRectRgn(0, 0, w + 1, ht + 1, ht, ht), true);
        }
        catch { }
    }

    /// <summary>Clips the window to a rounded rectangle, for the island's open state.</summary>
    public static void SetRoundRegion(IntPtr h, int w, int ht, int radius)
    {
        if (w <= 0 || ht <= 0) return;
        try { SetWindowRgn(h, CreateRoundRectRgn(0, 0, w + 1, ht + 1, radius * 2, radius * 2), true); }
        catch { }
    }

    /// <summary>Back to a plain rectangle: every mode except the island.</summary>
    public static void ClearRegion(IntPtr h)
    {
        try { SetWindowRgn(h, IntPtr.Zero, true); } catch { }
    }

    /// <summary>True while the window is maximised: custom drag and resize must stand down.</summary>
    public static bool IsMaximized(IntPtr h)
    {
        try { return IsZoomed(h); } catch { return false; }
    }

    public static void PinToBottom(IntPtr h) => SetWindowPos(h, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

    // ---- fullscreen detection (game / presentation) ----
    // SHQueryUserNotificationState is the documented way to ask the shell whether a
    // fullscreen app owns the screen. While it does, the panel is invisible anyway, so
    // the process tables and the media query are throttled: that keeps the widget off
    // the disk/GPU the game needs and removes a source of hitches during play.
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    private const int QUNS_BUSY = 2, QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4;

    public static bool IsFullscreenAppActive()
    {
        try
        {
            if (SHQueryUserNotificationState(out int state) != 0) return false;
            return state is QUNS_BUSY or QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE;
        }
        catch { return false; }
    }

    // ---- Desktop WorkerW discovery ----
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetParent(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, UIntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

    private static bool IsClass(IntPtr h, string wanted)
    {
        var sb = new StringBuilder(256);
        GetClassName(h, sb, sb.Capacity);
        return sb.ToString() == wanted;
    }

    /// <summary>Finds the hidden WorkerW window that hosts the desktop wallpaper (Rainmeter-style pinning).</summary>
    public static IntPtr FindDesktopWorkerW()
    {
        IntPtr progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return IntPtr.Zero;
        // Ask Progman to spawn the desktop WorkerW.
        SendMessageTimeout(progman, _WM_SPAWN_WORKERW, new UIntPtr(0), IntPtr.Zero, _SMTO_NORMAL, 1000, out _);
        IntPtr target = IntPtr.Zero;
        EnumWindows((h, l) =>
        {
            if (!IsClass(h, "WorkerW")) return true;
            bool hasDefView = false;
            EnumChildWindows(h, (c, ll) => { if (IsClass(c, "SHELLDLL_DefView")) { hasDefView = true; return false; } return true; }, IntPtr.Zero);
            // The first WorkerW without the DefView child is the wallpaper host.
            if (!hasDefView && target == IntPtr.Zero) target = h;
            return true;
        }, IntPtr.Zero);
        return target;
    }

    // ---- CPU via GetSystemTimes (no PDH dependency) ----
    [StructLayout(LayoutKind.Sequential)] private struct FILETIME { public uint dwLowDateTime; public uint dwHighDateTime; }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);
    private static ulong _prevIdle, _prevKernel, _prevUser;
    private static bool _hasPrev;
    private static ulong ToU64(FILETIME f) => ((ulong)f.dwHighDateTime << 32) | f.dwLowDateTime;

    /// <summary>Overall CPU busy %, 0..100, computed from GetSystemTimes deltas.</summary>
    public static double CpuBusyPercent()
    {
        if (!GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user)) return 0;
        ulong i = ToU64(idle), k = ToU64(kernel), u = ToU64(user);
        if (!_hasPrev) { _prevIdle = i; _prevKernel = k; _prevUser = u; _hasPrev = true; return 0; }
        ulong di = i - _prevIdle, dk = k - _prevKernel, du = u - _prevUser;
        _prevIdle = i; _prevKernel = k; _prevUser = u;
        ulong total = dk + du;
        if (total == 0) return 0;
        double busy = (double)(total - di) / total * 100.0;
        return Math.Clamp(busy, 0, 100);
    }

    // ---- RAM via GlobalMemoryStatusEx ----
    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    // ---- process paths (for table icons) ----
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr h);

    /// <summary>Full exe path for a pid, or null when Windows won't tell us.</summary>
    public static string? ProcessImagePath(int pid)
    {
        const uint QueryLimitedInformation = 0x1000;
        IntPtr h = OpenProcess(QueryLimitedInformation, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int len = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref len) ? sb.ToString(0, len) : null;
        }
        catch { return null; }
        finally { CloseHandle(h); }
    }

    /// <summary>Returns (totalBytes, usedPercent).</summary>
    public static (ulong total, double usedPercent) MemoryStatus()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref m) || m.ullTotalPhys == 0) return (0, 0);
        return (m.ullTotalPhys, (double)(m.ullTotalPhys - m.ullAvailPhys) / m.ullTotalPhys * 100.0);
    }
}
