using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Amberpane;

/// <summary>
/// Finds and opens NectarLink. Nothing is hard-coded to one machine: the running process
/// is asked first, then the uninstall registry entries, then Start Menu shortcuts, then the
/// usual install folders. When it is not installed, callers say so instead of guessing.
/// </summary>
internal static class NectarLocator
{
    private static string? _cached;

    private const string ProcessName = "nectarlink-desktop";

    /// <summary>The installed exe, or null when it cannot be found.</summary>
    public static string? FindExecutable()
    {
        if (_cached is { Length: > 0 } && File.Exists(_cached)) return _cached;

        // 1. A running instance knows exactly where it lives.
        foreach (var process in Process.GetProcessesByName(ProcessName))
        {
            try
            {
                var path = process.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    _cached = path;
                    return path;
                }
            }
            catch { /* access denied on someone else's process is fine */ }
            finally { process.Dispose(); }
        }

        // 2. Uninstall entries: DisplayName contains the product name.
        foreach (var root in new[]
                 {
                     @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                     @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
                 })
        {
            foreach (var hive in new[] { Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryHive.CurrentUser })
            {
                try
                {
                    using var key = Microsoft.Win32.RegistryKey.OpenBaseKey(hive, Microsoft.Win32.RegistryView.Default).OpenSubKey(root);
                    if (key is null) continue;
                    foreach (var name in key.GetSubKeyNames())
                    {
                        using var entry = key.OpenSubKey(name);
                        if (entry is null) continue;
                        var display = entry.GetValue("DisplayName") as string ?? "";
                        if (!display.Contains("nectarlink", StringComparison.OrdinalIgnoreCase)) continue;

                        foreach (var candidate in Candidates(entry.GetValue("InstallLocation") as string,
                                                            entry.GetValue("DisplayIcon") as string))
                        {
                            _cached = candidate;
                            return candidate;
                        }
                    }
                }
                catch { }
            }
        }

        // 3. Start Menu shortcuts, resolved through the shell.
        foreach (var folder in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                     Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                 })
        {
            try
            {
                if (!Directory.Exists(folder)) continue;
                foreach (var shortcut in Directory.GetFiles(folder, "*.lnk", SearchOption.AllDirectories))
                {
                    if (!Path.GetFileName(shortcut).Contains("nectar", StringComparison.OrdinalIgnoreCase)) continue;
                    var target = ResolveShortcut(shortcut);
                    if (target is { Length: > 0 } && File.Exists(target) &&
                        Path.GetFileName(target).Contains("nectar", StringComparison.OrdinalIgnoreCase))
                    {
                        _cached = target;
                        return target;
                    }
                }
            }
            catch { }
        }

        // 4. The folders this kind of app installs into.
        foreach (var candidate in Candidates(null, null))
        {
            _cached = candidate;
            return candidate;
        }

        return null;
    }

    private static IEnumerable<string> Candidates(string? installLocation, string? displayIcon)
    {
        if (!string.IsNullOrWhiteSpace(installLocation))
        {
            var folder = installLocation.Trim().Trim('"');
            foreach (var name in new[] { "nectarlink-desktop.exe", "Nectarlink.exe", "NectarLink.exe" })
            {
                var path = Path.Combine(folder, name);
                if (File.Exists(path)) yield return path;
            }
        }

        if (!string.IsNullOrWhiteSpace(displayIcon))
        {
            var icon = displayIcon.Trim().Trim('"');
            var comma = icon.LastIndexOf(',');
            if (comma > 0) icon = icon[..comma];
            if (icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(icon)) yield return icon;
        }

        foreach (var folder in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Nectarlink"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NectarLink"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Nectarlink"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "NectarLink"),
                 })
        {
            foreach (var name in new[] { "nectarlink-desktop.exe", "Nectarlink.exe", "NectarLink.exe" })
            {
                var path = Path.Combine(folder, name);
                if (File.Exists(path)) yield return path;
            }
        }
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

    /// <summary>Opens NectarLink, or brings the running window to the front.</summary>
    public static bool Open(out string message)
    {
        // Demo and safe mode promise no external side effects. Opening (or focusing) another
        // application is exactly that, so report instead of doing it - which also keeps the
        // automated UI test from launching the owner's real NectarLink.
        if (App.NetworkOff)
        {
            message = "Demo/safe mode: not opening NectarLink.";
            return false;
        }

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
                    message = "NectarLink is in front.";
                    running.Dispose();
                    return true;
                }
                message = "NectarLink is running, but it has no window to show (it may be in the tray).";
                running.Dispose();
                return false;
            }
            catch (Exception ex)
            {
                running.Dispose();
                message = "Could not focus NectarLink: " + ex.Message;
                return false;
            }
        }

        var exe = FindExecutable();
        if (exe is null)
        {
            message = "NectarLink is not installed on this PC.";
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            message = "Starting NectarLink...";
            return true;
        }
        catch (Exception ex)
        {
            message = "Could not start NectarLink: " + ex.Message;
            return false;
        }
    }

    private const int SW_RESTORE = 9;

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
}
