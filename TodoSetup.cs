using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Amberpane;

/// <summary>How one dependency looks right now: found or not, and the line to show for it.</summary>
internal sealed record ToolCheck(bool Ok, string Detail);

/// <summary>Which Python answered, and how to run it again.</summary>
internal sealed class PythonInfo
{
    public bool Found;
    public string Version = "";
    public string File = "";
    public string Prefix = "";

    public ToolCheck Check => Found
        ? new ToolCheck(true, "Python " + Version + "  (" + File + ")")
        : new ToolCheck(false, "not found");

    /// <summary>Runs an argument list with this interpreter (`-3` included when it is `py`).</summary>
    public (int Code, string Output) Run(string arguments) =>
        TodoSetup.Execute(File, Prefix.Length == 0 ? arguments : Prefix + " " + arguments, 300000);
}

/// <summary>
/// The to-do tool's optional extras. The panel itself needs none of them - it edits the
/// tool's data file directly - so every one of these is for the terminal workflow, the
/// phone web UI or encrypted data, and each can be installed from Settings with one click.
///
/// Nothing is installed silently: the button says what it will download and from where,
/// and the download is the tool's own public repository.
/// </summary>
internal static class TodoSetup
{
    /// <summary>Where the tool is downloaded to when Settings installs it.</summary>
    public static string DefaultFolder => Path.Combine(AppData.Dir, "todo");

    public const string RepoZip = "https://codeload.github.com/luuucciiffeerr/TODO/zip/refs/heads/main";
    public const string RepoUrl = "https://github.com/luuucciiffeerr/TODO";

    private static PythonInfo? _python;

    /// <summary>
    /// Where the tool's files might live, in the order to look: what the user chose, where
    /// this app installs it, and a couple of conventional places a clone ends up.
    /// </summary>
    public static IEnumerable<string> CandidateFolders(string? configured = null)
    {
        if (configured is { Length: > 0 }) yield return configured;
        yield return DefaultFolder;
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "tools", "TO-DO");
        yield return @"C:\tools\TO-DO";
    }

    /// <summary>The folder holding todo.py and todo-server.py, or null when it is not installed.</summary>
    public static string? FindTool(string? configured = null) =>
        CandidateFolders(configured).FirstOrDefault(folder => File.Exists(Path.Combine(folder, "todo.py")));

    public static ToolCheck Tool(string? configured = null)
    {
        var folder = FindTool(configured);
        return folder is null
            ? new ToolCheck(false, "not installed")
            : new ToolCheck(true, "installed: " + folder);
    }

    public static PythonInfo Python()
    {
        if (_python is not null) return _python;

        foreach (var (file, prefix) in new[] { ("python", ""), ("py", "-3") })
        {
            var (code, output) = Execute(file, Join(prefix, "--version"), 15000);
            if (code != 0 || output.IndexOf("Python", StringComparison.OrdinalIgnoreCase) < 0) continue;

            var version = output.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
            if (version is not null && Version.TryParse(version, out var parsed) && parsed >= new Version(3, 8))
            {
                _python = new PythonInfo { Found = true, Version = version, File = file, Prefix = prefix };
                return _python;
            }
        }

        _python = new PythonInfo();
        return _python;
    }

    public static ToolCheck Cryptography()
    {
        var python = Python();
        if (!python.Found) return new ToolCheck(false, "needs Python first");

        var (code, output) = python.Run("-c \"import cryptography, sys; sys.stdout.write(cryptography.__version__)\"");
        return code == 0 && output.Length > 0
            ? new ToolCheck(true, "cryptography " + output.Trim())
            : new ToolCheck(false, "not installed");
    }

    public static ToolCheck Cloudflared()
    {
        var path = FindOnPath("cloudflared.exe");
        return path is null ? new ToolCheck(false, "not installed") : new ToolCheck(true, path);
    }

    /// <summary>Whether the tool's own local server answers - it is what serves the phone.</summary>
    public static async Task<ToolCheck> ServerAsync(CancellationToken ct)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            NetAgent.Apply(http);
            var text = await http.GetStringAsync("http://127.0.0.1:8420/api/tasks", ct);
            return new ToolCheck(true, "answering on port 8420" + (text.Length > 2 ? "" : " (empty list)"));
        }
        catch (Exception ex)
        {
            return new ToolCheck(false, "not running (" + Short(ex.Message) + ")");
        }
    }

    // ---------------- installs ----------------

    public static async Task<ToolCheck> InstallToolAsync(string folder, Action<string> report, CancellationToken ct)
    {
        report("Downloading " + RepoZip);
        var staging = Path.Combine(Path.GetTempPath(), "amberpane-todo-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            NetAgent.Apply(http);
            var bytes = await http.GetByteArrayAsync(RepoZip, ct);

            Directory.CreateDirectory(staging);
            var zip = Path.Combine(staging, "todo.zip");
            await File.WriteAllBytesAsync(zip, bytes, ct);

            report("Unpacking into " + folder);
            var unpacked = Path.Combine(staging, "unpacked");
            ZipFile.ExtractToDirectory(zip, unpacked);

            // The archive has one top-level folder ("TODO-main"); its contents are the tool.
            var root = Directory.GetDirectories(unpacked).FirstOrDefault() ?? unpacked;
            Directory.CreateDirectory(folder);
            foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(folder, Path.GetRelativePath(root, file));
                var parent = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                File.Copy(file, destination, overwrite: true);
            }

            return File.Exists(Path.Combine(folder, "todo.py"))
                ? new ToolCheck(true, "installed to " + folder)
                : new ToolCheck(false, "the download did not contain todo.py");
        }
        catch (Exception ex)
        {
            return new ToolCheck(false, ex.Message);
        }
        finally
        {
            try { Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    public static async Task<ToolCheck> InstallPythonAsync(Action<string> report, CancellationToken ct)
    {
        var winget = FindOnPath("winget.exe");
        if (winget is null)
            return new ToolCheck(false, "winget is not on this PC - get Python from https://www.python.org/downloads/windows/");

        report("winget: Python.Python.3.12. A permission prompt may appear - accept it.");
        var (code, output) = await Task.Run(() => Execute(winget,
            "install --id Python.Python.3.12 --source winget --accept-package-agreements --accept-source-agreements",
            1800000), ct);

        _python = null;                       // ask the new install, not the answer from before
        var python = Python();
        if (python.Found) return new ToolCheck(true, "Python " + python.Version);

        return code == 0
            ? new ToolCheck(false, "installed, but not visible yet - close and reopen Amberpane")
            : new ToolCheck(false, FirstLine(output));
    }

    public static async Task<ToolCheck> InstallCryptographyAsync(Action<string> report, CancellationToken ct)
    {
        var python = Python();
        if (!python.Found) return new ToolCheck(false, "install Python first");

        report("pip install --user cryptography");
        var (code, output) = await Task.Run(() => python.Run("-m pip install --user --upgrade cryptography"), ct);
        if (code != 0) return new ToolCheck(false, FirstLine(output));

        var check = Cryptography();
        return check.Ok ? check : new ToolCheck(false, "pip finished but the import still fails: " + FirstLine(output));
    }

    public static async Task<ToolCheck> InstallCloudflaredAsync(Action<string> report, CancellationToken ct)
    {
        var winget = FindOnPath("winget.exe");
        if (winget is null)
            return new ToolCheck(false, "winget is not on this PC - get cloudflared from https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/downloads/");

        report("winget: Cloudflare.cloudflared. A permission prompt may appear - accept it.");
        var (code, output) = await Task.Run(() => Execute(winget,
            "install --id Cloudflare.cloudflared --source winget --accept-package-agreements --accept-source-agreements",
            1800000), ct);

        var check = Cloudflared();
        if (check.Ok) return check;
        return code == 0
            ? new ToolCheck(false, "installed, but not visible yet - close and reopen Amberpane")
            : new ToolCheck(false, FirstLine(output));
    }

    /// <summary>Starts the tool's local server (the phone web UI and the REST API).</summary>
    public static ToolCheck StartServer(string? folder)
    {
        var python = Python();
        if (!python.Found) return new ToolCheck(false, "install Python first");

        var tool = FindTool(folder);
        if (tool is null) return new ToolCheck(false, "install the tool first");

        try
        {
            var script = Path.Combine(tool, "todo-server.py");
            var info = new ProcessStartInfo(python.File, Join(python.Prefix, "\"" + script + "\" --port 8420"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = tool,
            };
            Process.Start(info);
            return new ToolCheck(true, "started from " + tool);
        }
        catch (Exception ex)
        {
            return new ToolCheck(false, ex.Message);
        }
    }

    // ---------------- process helpers ----------------

    /// <summary>Runs something and returns its exit code and combined output. Never throws.</summary>
    public static (int Code, string Output) Execute(string file, string arguments, int timeoutMs)
    {
        try
        {
            var info = new ProcessStartInfo(file, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var process = Process.Start(info);
            if (process is null) return (-1, "could not start " + file);

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return (-1, "timed out after " + (timeoutMs / 1000) + " s");
            }
            return (process.ExitCode, (stdout.Result + " " + stderr.Result).Trim());
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }

    public static string? FindOnPath(string exe)
    {
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var trimmed = folder.Trim().Trim('"');
            if (trimmed.Length == 0) continue;
            try
            {
                var full = Path.Combine(trimmed, exe);
                if (File.Exists(full)) return full;
            }
            catch { /* a malformed PATH entry is not a reason to fail the check */ }
        }
        return null;
    }

    private static string Join(string prefix, string rest) =>
        prefix.Length == 0 ? rest : prefix + " " + rest;

    private static string FirstLine(string text)
    {
        var line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return line.Length > 220 ? line[..220] + "..." : line;
    }

    private static string Short(string message) =>
        message.Length > 80 ? message[..80] + "..." : message;
}
