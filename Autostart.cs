using System;
using System.IO;

namespace Amberpane;

/// <summary>
/// A per-user Startup shortcut: no admin rights, no service, no registry. Turning it off
/// deletes only the shortcut this class created, and the path is always the running exe,
/// so a moved build rewrites it on the next toggle.
/// </summary>
public static class Autostart
{
    private static string ShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Amberpane.lnk");

    public static bool Enabled => File.Exists(ShortcutPath);

    public static string ExecutablePath =>
        Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Amberpane.exe");

    public static bool Enable(out string message)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell")
                            ?? throw new InvalidOperationException("WScript.Shell is unavailable.");
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic link = shell.CreateShortcut(ShortcutPath);
            link.TargetPath = ExecutablePath;
            link.WorkingDirectory = Path.GetDirectoryName(ExecutablePath) ?? AppContext.BaseDirectory;
            link.IconLocation = ExecutablePath + ",0";
            link.Description = "Amberpane - phone and PC desktop panel";
            link.Save();
            System.Runtime.InteropServices.Marshal.ReleaseComObject(link);
            System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
            message = "Amberpane will start at your next sign-in.";
            return true;
        }
        catch (Exception ex)
        {
            message = "Could not enable start at sign-in: " + ex.Message;
            return false;
        }
    }

    public static bool Disable(out string message)
    {
        try
        {
            if (!File.Exists(ShortcutPath)) { message = "Start at sign-in is already off."; return true; }
            File.Delete(ShortcutPath);
            message = "Amberpane will no longer start at sign-in.";
            return true;
        }
        catch (Exception ex)
        {
            message = "Could not disable start at sign-in: " + ex.Message;
            return false;
        }
    }
}
