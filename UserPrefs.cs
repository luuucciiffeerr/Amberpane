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
/// Weather is off until a location is chosen. Nothing is assumed: no city, no
/// coordinates, no time zone. The first run wizard (or Settings > Widgets) fills
/// this in through Open-Meteo's geocoding search.
/// </summary>
public class WeatherPrefs
{
    public bool Enabled { get; set; }
    public string Name { get; set; } = "";          // what the card shows, e.g. "Home" or a city
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string TimeZone { get; set; } = "";      // "" = let Open-Meteo resolve it

    public bool IsConfigured =>
        Enabled && !string.IsNullOrWhiteSpace(Name) &&
        !(Math.Abs(Latitude) < 0.0001 && Math.Abs(Longitude) < 0.0001);
}

/// <summary>
/// The rates card is a provider choice, off by default. "tgju" is an Iranian
/// market feed quoting rial (shown in toman); "ecb" is the European Central Bank
/// reference series through frankfurter.dev. Both are third-party and may break.
/// </summary>
public class RatePrefs
{
    public string Provider { get; set; } = "off";   // off | tgju | ecb

    // tgju: https://call1.tgju.org/ajax.json - keys as published by the feed.
    public string TgjuKey1 { get; set; } = "price_dollar_rl";
    public string TgjuKey2 { get; set; } = "price_eur";

    // ECB reference rates: base currency plus two quote currencies.
    public string EcbBase { get; set; } = "EUR";
    public string EcbTarget1 { get; set; } = "USD";
    public string EcbTarget2 { get; set; } = "GBP";

    public bool Configured =>
        string.Equals(Provider, "tgju", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Provider, "ecb", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The gentle pulse when a notification arrives. One pulse per event, never a strobe,
/// and it stays quiet when the moment is wrong (fullscreen app, Do Not Disturb, Windows
/// animations switched off).
/// </summary>
public class FlashPrefs
{
    public bool Enabled { get; set; } = true;
    public double Peak { get; set; } = 0.28;      // opacity at the top of the pulse
    public int DurationMs { get; set; } = 900;    // start to fully faded
    public int CooldownMs { get; set; } = 1500;   // a burst of arrivals becomes one pulse
}

/// <summary>
/// Gregorian plus ISO week are always shown. A secondary calendar is optional:
/// "none" (default) or "persian". Other calendars (Hijri, Um al-Qura, ...) need
/// month names per locale and land with the Settings window; an unknown value
/// falls back to Gregorian rather than guessing.
/// </summary>
public class CalendarPrefs
{
    public string Secondary { get; set; } = "none";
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

    // Optional data sources. All off until configured (see WeatherPrefs/RatePrefs).
    public WeatherPrefs Weather { get; set; } = new();
    public RatePrefs Rates { get; set; } = new();
    public CalendarPrefs Calendar { get; set; } = new();
    public FlashPrefs Flash { get; set; } = new();

    // Optional AI-usage integration: any claude-monitor compatible endpoint, local or
    // hosted. Off by default - an empty URL means the card stays idle. A hosted
    // deployment needs its shared token; it is stored through the secret store, not
    // in this file, when the settings UI writes it (plain text is migrated on load).
    public string ClaudeMonitorUrl { get; set; } = "";
    public string ClaudeMonitorToken { get; set; } = "";
    public string ClaudeStatusPath { get; set; } = "";

    public static List<LauncherSite> DefaultSites() => new()
    {
        new LauncherSite { Name = "Gmail", Url = "https://mail.google.com/", Glyph = "G", Ai = false },
        new LauncherSite { Name = "ChatGPT", Url = "https://chatgpt.com/", Glyph = "G", Ai = true },
        new LauncherSite { Name = "Claude", Url = "https://claude.ai/", Glyph = "C", Ai = true },
    };

    public static string Dir => AppData.Dir;
    public static string FilePath => AppData.PathOf("prefs.json");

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