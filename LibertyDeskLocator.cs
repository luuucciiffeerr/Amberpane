using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Amberpane;

/// <summary>
/// Finds and opens LibertyDesk, the companion app that also controls the earbuds. The
/// earbuds accept one control client, so the panel needs a way to hand over cleanly instead
/// of leaving the user to hunt for the other program.
/// </summary>
internal static class LibertyDeskLocator
{
    private static string? _cached;
    private const string ProcessName = "LibertyDesk";

    public static bool IsRunning
    {
        get
        {
            try { return Process.GetProcessesByName(ProcessName).Length > 0; }
            catch { return false; }
        }
    }

    /// <summary>The exe, or null when it cannot be found. Never a guessed path.</summary>
    public static string? FindExecutable()
    {
        if (_cached is { Length: > 0 } && File.Exists(_cached)) return _cached;

        foreach (var process in Process.GetProcessesByName(ProcessName))
        {
            try
            {
                var path = process.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) return _cached = path;
            }
            catch { /* not our process to inspect */ }
            finally { process.Dispose(); }
        }

        foreach (var folder in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
                     Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                 })
        {
            try
            {
                if (!Directory.Exists(folder)) continue;
                var shortcut = Directory.GetFiles(folder, "*.lnk", SearchOption.AllDirectories)
                    .FirstOrDefault(f => Path.GetFileName(f).Contains("libertydesk", StringComparison.OrdinalIgnoreCase));
                var target = shortcut is null ? null : ResolveShortcut(shortcut);
                if (target is { Length: > 0 } && File.Exists(target)) return _cached = target;
            }
            catch { }
        }

        foreach (var candidate in Candidates()) return _cached = candidate;

        return null;
    }

    private static System.Collections.Generic.IEnumerable<string> Candidates()
    {
        var found = new System.Collections.Generic.List<string>();

        foreach (var folder in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LibertyDesk"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "LibertyDesk"),
                 })
        {
            var path = Path.Combine(folder, "LibertyDesk.exe");
            if (File.Exists(path)) found.Add(path);
        }

        // Development runs: walk up from the exe looking for a sibling LibertyDesk checkout,
        // one directory deep (C:\github\anker\LibertyDesk\dist\LibertyDesk.exe). Collected
        // first because a directory we may not read has to be skipped, not thrown past.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int depth = 0; dir is not null && depth < 8 && found.Count == 0; depth++, dir = dir.Parent)
        {
            try
            {
                var direct = Path.Combine(dir.FullName, "LibertyDesk", "dist", "LibertyDesk.exe");
                if (File.Exists(direct)) { found.Add(direct); break; }

                if (!dir.Exists) continue;
                foreach (var child in dir.EnumerateDirectories())
                {
                    var nested = Path.Combine(child.FullName, "dist", "LibertyDesk.exe");
                    if (!File.Exists(nested)) continue;
                    found.Add(nested);
                    break;
                }
            }
            catch { /* a directory we may not read: keep walking */ }
        }

        return found;
    }

    private static string? ResolveShortcut(string shortcut)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return null;
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic link = shell.CreateShortcut(shortcut);
            string target = link.TargetPath;
            Marshal.ReleaseComObject(link);
            Marshal.ReleaseComObject(shell);
            return target;
        }
        catch { return null; }
    }

    /// <summary>Opens LibertyDesk, or brings its window to the front.</summary>
    public static bool Open(out string message)
    {
        var running = Process.GetProcessesByName(ProcessName).FirstOrDefault();
        if (running is not null)
        {
            try
            {
                var handle = running.MainWindowHandle;
                if (handle != IntPtr.Zero)
                {
                    if (IsIconic(handle)) ShowWindow(handle, SW_RESTORE);
                    SetForegroundWindow(handle);
                    message = "LibertyDesk is in front.";
                    running.Dispose();
                    return true;
                }
                message = "LibertyDesk is running in the notification area.";
                running.Dispose();
                return false;
            }
            catch (Exception ex)
            {
                running.Dispose();
                message = "Could not focus LibertyDesk: " + ex.Message;
                return false;
            }
        }

        var exe = FindExecutable();
        if (exe is null)
        {
            message = "LibertyDesk was not found on this PC.";
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            message = "Starting LibertyDesk...";
            return true;
        }
        catch (Exception ex)
        {
            message = "Could not start LibertyDesk: " + ex.Message;
            return false;
        }
    }

    private const int SW_RESTORE = 9;

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
}
