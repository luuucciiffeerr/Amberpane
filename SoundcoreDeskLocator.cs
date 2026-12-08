using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Amberpane;

/// <summary>
/// Finds and opens SoundcoreDesk, the companion app that also controls the earbuds. The
/// earbuds accept one control client, so the panel needs a way to hand over cleanly instead
/// of leaving the user to hunt for the other program. Both names are searched: the app was
/// published as SoundcoreDesk and existed locally as LibertyDesk, and either one may be
/// what is installed on this machine.
/// </summary>
internal static class SoundcoreDeskLocator
{
    private static string? _cached;

    /// <summary>Process names, newest first.</summary>
    private static readonly string[] AppNames = { "SoundcoreDesk", "LibertyDesk" };

    public static bool IsRunning
    {
        get
        {
            try { return AppNames.Any(name => Process.GetProcessesByName(name).Length > 0); }
            catch { return false; }
        }
    }

    /// <summary>The exe, or null when it cannot be found. Never a guessed path.</summary>
    public static string? FindExecutable()
    {
        if (_cached is { Length: > 0 } && File.Exists(_cached)) return _cached;

        foreach (var name in AppNames)
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                try
                {
                    var path = process.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) return _cached = path;
                }
                catch { /* not our process to inspect */ }
                finally { process.Dispose(); }
            }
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
                    .FirstOrDefault(f => AppNames.Any(name =>
                        Path.GetFileName(f).Contains(name, StringComparison.OrdinalIgnoreCase)));
                var target = shortcut is null ? null : ResolveShortcut(shortcut);
                if (target is { Length: > 0 } && File.Exists(target)) return _cached = target;
            }
            catch { }
        }

        foreach (var candidate in Candidates()) return _cached = candidate;

        return null;
    }

    /// <summary>
    /// Where a checkout or an installer puts it: the release folders the public build
    /// produces, the old local layout, and the usual install locations.
    /// </summary>
    private static System.Collections.Generic.IEnumerable<string> Candidates()
    {
        var found = new System.Collections.Generic.List<string>();

        foreach (var name in AppNames)
        {
            foreach (var folder in new[]
                     {
                         Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), name),
                         Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", name),
                     })
            {
                var path = Path.Combine(folder, name + ".exe");
                if (File.Exists(path)) found.Add(path);
            }
        }
        if (found.Count > 0) return found;

        // Development runs: walk up from the exe looking for a sibling checkout, one
        // directory deep (C:\github\anker\SoundcoreDesk\build\portable\SoundcoreDesk.exe).
        // Collected first because a directory we may not read has to be skipped, not thrown past.
        var release = new[] { Path.Combine("build", "portable"), Path.Combine("build", "selfcontained"),
                              Path.Combine("build", "stage"), "dist" };
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int depth = 0; dir is not null && depth < 8 && found.Count == 0; depth++, dir = dir.Parent)
        {
            try
            {
                foreach (var name in AppNames)
                {
                    foreach (var sub in release)
                    {
                        var path = Path.Combine(dir.FullName, name, sub, name + ".exe");
                        if (File.Exists(path)) { found.Add(path); break; }
                    }
                    if (found.Count > 0) break;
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

    /// <summary>Opens SoundcoreDesk, or brings its window to the front.</summary>
    public static bool Open(out string message)
    {
        var running = AppNames
            .SelectMany(name => Process.GetProcessesByName(name))
            .FirstOrDefault();
        if (running is not null)
        {
            try
            {
                var handle = running.MainWindowHandle;
                if (handle != IntPtr.Zero)
                {
                    if (IsIconic(handle)) ShowWindow(handle, SW_RESTORE);
                    SetForegroundWindow(handle);
                    message = "SoundcoreDesk is in front.";
                    running.Dispose();
                    return true;
                }
                message = "SoundcoreDesk is running in the notification area.";
                running.Dispose();
                return false;
            }
            catch (Exception ex)
            {
                running.Dispose();
                message = "Could not focus SoundcoreDesk: " + ex.Message;
                return false;
            }
        }

        var exe = FindExecutable();
        if (exe is null)
        {
            message = "SoundcoreDesk was not found on this PC.";
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            message = "Starting SoundcoreDesk...";
            return true;
        }
        catch (Exception ex)
        {
            message = "Could not start SoundcoreDesk: " + ex.Message;
            return false;
        }
    }

    private const int SW_RESTORE = 9;

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
}
