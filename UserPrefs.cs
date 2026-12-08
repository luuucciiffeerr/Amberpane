using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Amberpane;

public class PinnedApp
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Args { get; set; } = "";
}

public class LauncherSite
{
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string Glyph { get; set; } = "";   // short letter shown on the tile
    public bool Ai { get; set; }              // show account usage in the menu
}

/// <summary>
/// User-editable preferences that do not affect window placement. Kept in the
/// user's profile (never next to the exe and never in source control) because
/// account names and app paths are personal.
/// </summary>
public class UserPrefs
{
    public List<LauncherSite> Sites { get; set; } = DefaultSites();
    public List<PinnedApp> Pins { get; set; } = new();

    // Timeline ids the user removed from the "received from this phone" strip.
    public List<long> HiddenReceived { get; set; } = new();

    // claude-monitor (vahidseyyedi/claude-monitor): server URL first, then a status.json fallback.
    // The URL may be local (http://127.0.0.1:8765/export/all) or a hosted
    // deployment; a hosted one needs its shared token (CM_TOKEN).
    public string ClaudeMonitorUrl { get; set; } = "http://localhost:8765/export/all";
    public string ClaudeMonitorToken { get; set; } = "";
    public string ClaudeStatusPath { get; set; } = "";

    public static List<LauncherSite> DefaultSites() => new()
    {
        new LauncherSite { Name = "Gmail", Url = "https://mail.google.com/", Glyph = "G", Ai = false },
        new LauncherSite { Name = "ChatGPT", Url = "https://chatgpt.com/", Glyph = "G", Ai = true },
        new LauncherSite { Name = "Claude", Url = "https://claude.ai/", Glyph = "C", Ai = true },
    };

    public static string Dir => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Amberpane");
    public static string FilePath => System.IO.Path.Combine(Dir, "prefs.json");

    public static UserPrefs Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
                var p = JsonSerializer.Deserialize<UserPrefs>(File.ReadAllText(FilePath), opts);
                if (p != null)
                {
                    if (p.Sites.Count == 0) p.Sites = DefaultSites();
                    return p;
                }
            }
        }
        catch (Exception ex) { Log.Write("prefs load failed: " + ex.Message); }
        return new UserPrefs();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FilePath, json);
        }
        catch (Exception ex) { Log.Write("prefs save failed: " + ex.Message); }
    }
}