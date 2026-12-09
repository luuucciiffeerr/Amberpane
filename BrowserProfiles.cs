using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Amberpane;

/// <summary>One discovered Chrome or Firefox profile that a site can be opened in.</summary>
public sealed class BrowserProfile
{
    public string Browser { get; set; } = "";        // "Chrome" / "Firefox"
    public string Key { get; set; } = "";            // Chrome profile dir or Firefox profile name
    public string DisplayName { get; set; } = "";
    public string Email { get; set; } = "";
    public string? AvatarPath { get; set; }
    public string Executable { get; set; } = "";

    public string Label => string.IsNullOrWhiteSpace(DisplayName) ? Browser : DisplayName;
    public string SubLabel => string.IsNullOrWhiteSpace(Email) ? Browser + " profile" : Email;

    /// <summary>Opens <paramref name="url"/> in exactly this browser profile. Throws on failure.</summary>
    public void Launch(string url)
    {
        if (!File.Exists(Executable))
            throw new FileNotFoundException(Browser + " was not found at " + Executable);

        var psi = new ProcessStartInfo(Executable) { UseShellExecute = false };
        if (Browser == "Chrome")
        {
            psi.ArgumentList.Add("--profile-directory=" + Key);
            psi.ArgumentList.Add(url);
        }
        else
        {
            // -P selects the profile; -no-remote keeps it out of another running
            // profile's instance so the URL really lands in this profile.
            psi.ArgumentList.Add("-P");
            psi.ArgumentList.Add(Key);
            psi.ArgumentList.Add("-no-remote");
            psi.ArgumentList.Add(url);
        }
        Process.Start(psi);
    }
}

public static class BrowserProfiles
{
    public static List<BrowserProfile> Discover()
    {
        var list = new List<BrowserProfile>();
        try { list.AddRange(DiscoverChrome()); } catch (Exception ex) { Log.Write("chrome profiles: " + ex.Message); }
        try { list.AddRange(DiscoverFirefox()); } catch (Exception ex) { Log.Write("firefox profiles: " + ex.Message); }
        return list;
    }

    private static string? FindChrome()
    {
        string[] candidates =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? FindFirefox()
    {
        string[] candidates =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Mozilla Firefox", "firefox.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Mozilla Firefox", "firefox.exe"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static IEnumerable<BrowserProfile> DiscoverChrome()
    {
        var exe = FindChrome();
        if (exe == null) yield break;
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "User Data");
        var statePath = Path.Combine(root, "Local State");
        if (!File.Exists(statePath)) yield break;

        using var doc = JsonDocument.Parse(File.ReadAllText(statePath));
        if (!doc.RootElement.TryGetProperty("profile", out var profile)
            || !profile.TryGetProperty("info_cache", out var cache)
            || cache.ValueKind != JsonValueKind.Object) yield break;

        foreach (var entry in cache.EnumerateObject())
        {
            var dir = entry.Name;
            var full = Path.Combine(root, dir);
            if (!Directory.Exists(full)) continue;

            string name = "", email = "", pic = "Google Profile Picture.png";
            var v = entry.Value;
            if (v.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) name = n.GetString() ?? "";
            if (v.TryGetProperty("gaia_name", out var gn) && gn.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(name))
                name = gn.GetString() ?? "";
            if (v.TryGetProperty("user_name", out var un) && un.ValueKind == JsonValueKind.String) email = un.GetString() ?? "";
            if (v.TryGetProperty("account_info", out var ai) && ai.ValueKind == JsonValueKind.Array)
                foreach (var a in ai.EnumerateArray())
                    if (a.TryGetProperty("email", out var em) && em.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(em.GetString()))
                    { email = em.GetString()!; break; }
            if (v.TryGetProperty("gaia_picture_file_name", out var gf) && gf.ValueKind == JsonValueKind.String)
                pic = string.IsNullOrWhiteSpace(gf.GetString()) ? pic : gf.GetString()!;

            var avatar = Path.Combine(full, pic);
            yield return new BrowserProfile
            {
                Browser = "Chrome",
                Key = dir,
                DisplayName = string.IsNullOrWhiteSpace(name) ? dir : name,
                Email = email,
                AvatarPath = File.Exists(avatar) && new FileInfo(avatar).Length > 2048 ? avatar : null,
                Executable = exe,
            };
        }
    }

    private static IEnumerable<BrowserProfile> DiscoverFirefox()
    {
        var exe = FindFirefox();
        if (exe == null) yield break;
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Mozilla", "Firefox");
        var ini = Path.Combine(root, "profiles.ini");
        if (!File.Exists(ini)) yield break;

        string? name = null, path = null, isRelative = null;
        var sections = new List<(string? name, string? path, string? rel)>();
        foreach (var raw in File.ReadAllLines(ini))
        {
            var line = raw.Trim();
            if (line.StartsWith("[", StringComparison.Ordinal))
            {
                if (name != null && path != null) sections.Add((name, path, isRelative));
                name = null; path = null; isRelative = null;
                continue;
            }
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var k = line[..eq].Trim();
            var val = line[(eq + 1)..].Trim();
            if (k.Equals("Name", StringComparison.OrdinalIgnoreCase)) name = val;
            else if (k.Equals("Path", StringComparison.OrdinalIgnoreCase)) path = val;
            else if (k.Equals("IsRelative", StringComparison.OrdinalIgnoreCase)) isRelative = val;
        }
        if (name != null && path != null) sections.Add((name, path, isRelative));

        foreach (var s in sections)
        {
            if (string.IsNullOrWhiteSpace(s.path)) continue;
            if (s.path!.Contains("BackgroundTask", StringComparison.OrdinalIgnoreCase)) continue;
            var full = s.rel == "1" || s.rel == null
                ? Path.Combine(root, s.path.Replace('/', '\\'))
                : s.path.Replace('/', '\\');
            if (!Directory.Exists(full)) continue;

            var email = "";
            var prefs = Path.Combine(full, "prefs.js");
            if (File.Exists(prefs))
            {
                foreach (var l in File.ReadLines(prefs))
                {
                    if (l.Contains("services.sync.username", StringComparison.Ordinal))
                    {
                        var m = Regex.Match(l, "\"([^\"@]+@[^\"]+)\"");
                        if (m.Success) { email = m.Groups[1].Value; break; }
                    }
                }
            }

            var label = string.IsNullOrWhiteSpace(s.name) ? Path.GetFileName(full) : s.name!;
            if (label is "default" or "default-release") label = Path.GetFileName(full);
            yield return new BrowserProfile
            {
                Browser = "Firefox",
                Key = label,
                DisplayName = label,
                Email = email,
                AvatarPath = null,
                Executable = exe,
            };
        }
    }
}
