using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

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

    /// <summary>How often the card asks again. The clamp also protects the forecast API.</summary>
    public int RefreshMinutes { get; set; } = 15;

    public int EffectiveRefreshMinutes => Math.Clamp(RefreshMinutes, 5, 180);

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

    /// <summary>How often the card asks again: daily feeds do not need minute polling.</summary>
    public int RefreshMinutes { get; set; } = 10;

    public int EffectiveRefreshMinutes => Math.Clamp(RefreshMinutes, 5, 180);

    public bool Configured =>
        string.Equals(Provider, "tgju", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Provider, "ecb", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The gentle pulse when a notification arrives. One pulse per event, never a strobe,
/// and it stays quiet when the moment is wrong (fullscreen app, Do Not Disturb, Windows
/// animations switched off).
/// </summary>
/// <summary>
/// The received strip on the notifications card. The clamp is the setting: a hand-edited
/// 500 items or a one-second poll cannot turn the strip into a load generator.
/// </summary>
public class NotificationPrefs
{
    public int StripItems { get; set; } = 2;

    public int PollSeconds { get; set; } = 5;

    public int EffectiveStripItems => Math.Clamp(StripItems, 1, 8);

    public int EffectivePollSeconds => Math.Clamp(PollSeconds, 2, 120);
}

/// <summary>
/// The process tables. Icons are the expensive part - each row pulls an exe's icon off
/// disk - so turning them off is a real saving on a slow drive, not just a look.
/// </summary>
public class TablePrefs
{
    public int RefreshSeconds { get; set; } = 2;

    public bool ShowIcons { get; set; } = true;

    public int EffectiveRefreshSeconds => Math.Clamp(RefreshSeconds, 1, 30);
}

/// <summary>How often the metric cards sample: once a second unless told otherwise.</summary>
public class MetricPrefs
{
    public int SampleSeconds { get; set; } = 1;

    public int EffectiveSampleSeconds => Math.Clamp(SampleSeconds, 1, 10);
}

/// <summary>
/// The pixel cat. Size is a multiplier on top of whatever the DPI asks for: the art is
/// 24x24 and always drawn as whole pixels, so the choices are 1x to 4x rather than a
/// percentage that would blur the edges.
/// </summary>
public class CatPrefs
{
    public bool Enabled { get; set; } = true;
    public int Size { get; set; } = 1;

    /// <summary>0.5 to 2: how fast a tick is. 1 is the art's own rhythm.</summary>
    public double Speed { get; set; } = 1.0;

    /// <summary><c>full</c> (walk, sit, nap), <c>patrol</c> (never stops) or <c>quiet</c>.</summary>
    public string Behaviour { get; set; } = CatAnimation.BehaviourFull;
}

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
/// The Soundcore earbuds card. Whether the card is shown lives in <see cref="LayoutPrefs"/>
/// like every other widget; this is only how to talk to the earbuds and what to display.
/// Nothing here is personal: an empty <see cref="DeviceName"/> means "whatever paired
/// Soundcore device Windows reports".
/// </summary>
public class EarbudsPrefs
{
    /// <summary>"" = take the first connected Soundcore device, then any paired one.</summary>
    public string DeviceName { get; set; } = "";

    /// <summary>How often to ask the earbuds for a fresh reading.</summary>
    public int PollSeconds { get; set; } = 30;

    public bool ShowCase { get; set; } = true;

    /// <summary>Show the second line (Adaptive / Manual 3 / Transport: Plane).</summary>
    public bool ShowDetail { get; set; } = true;

    /// <summary>Clamped on read so a hand-edited prefs file cannot spin the radio.</summary>
    public int EffectivePollSeconds => Math.Clamp(PollSeconds, 10, 600);
}

/// <summary>
/// The battery card. Whether the card is shown lives in <see cref="LayoutPrefs"/> like
/// every other widget; this is only how often to read it and when to say it is low.
/// Nothing here is personal: the reading itself comes from Windows, never from this file.
/// </summary>
public class BatteryPrefs
{
    /// <summary>Seconds between readings.</summary>
    public int PollSeconds { get; set; } = 30;

    /// <summary>Percent at or below which the card warns. 0 never warns.</summary>
    public int WarnBelow { get; set; } = 20;

    /// <summary>Clamped on read so a hand-edited prefs file cannot spin the CPU.</summary>
    public int EffectivePollSeconds => Math.Clamp(PollSeconds, 5, 600);

    /// <summary>Clamped on read: 0 is "never", 100 warns at every level.</summary>
    public int EffectiveWarnBelow => Math.Clamp(WarnBelow, 0, 100);
}

/// <summary>
/// User-editable preferences that do not affect window placement. Kept in the
/// user's profile (never next to the exe and never in source control) because
/// account names and app paths are personal.
/// </summary>
/// <summary>
/// How much the panel moves. The level is a choice between the Windows setting and the
/// user's own intent; the speed scales every duration in <see cref="Motion"/>.
/// </summary>
public class MotionPrefs
{
    /// <summary>full | reduced | off | followWindows (the default: do what Windows says).</summary>
    public string Level { get; set; } = MotionGate.FollowWindows;

    /// <summary>0.5 to 2: half speed to double speed, applied to every duration.</summary>
    public double Speed { get; set; } = 1.0;

    public double EffectiveSpeed => Math.Clamp(Speed, 0.5, 2.0);
}

/// <summary>
/// The look knobs that are about the window rather than the palette. The theme and the accent
/// live on <see cref="UserPrefs"/>; these three move the whole surface at once.
/// </summary>
public class AppearancePrefs
{
    /// <summary>
    /// How strongly the panel's contents sit against its own background. 1 is the shipped
    /// look; 0.55 is a quiet night panel.
    ///
    /// It fades <c>rootBorder</c>, not the window. A WPF window below 1.0 opacity is rendered
    /// as a layered window, which breaks off-screen capture and puts the panel's
    /// "most background window" behaviour (D20) on a different compositing path - too much
    /// to risk for a dimmer. The desktop therefore does not show through, on purpose.
    /// </summary>
    public double ContentOpacity { get; set; } = 1.0;

    public double EffectiveContentOpacity => Math.Clamp(ContentOpacity, 0.55, 1.0);

    /// <summary>Empty keeps the shipped stack: Segoe UI Variable Text, then Segoe UI.</summary>
    public string FontFamily { get; set; } = "";

    /// <summary>
    /// Figures of equal width, so a table's columns do not shimmer as its values change. On by
    /// default: this is a dashboard, and nearly every number in it sits in a column.
    /// </summary>
    public bool TabularNumbers { get; set; } = true;

    /// <summary>"" and anything unrecognised both mean the shipped stack, never a crash.</summary>
    public static string NormaliseFont(string? family) =>
        string.IsNullOrWhiteSpace(family) ? "" : family.Trim();

    /// <summary>
    /// wash | flat | deep: how the panel's own background is painted behind the cards.
    /// It is paint, not transparency - see <see cref="ContentOpacity"/> for why the window
    /// itself is never made see-through.
    /// </summary>
    public string Background { get; set; } = PanelBackground.Wash;

    public string EffectiveBackground => PanelBackground.Normalise(Background);

    /// <summary>6 to 20: the corner radius every card shares. One number, so the panel stays of a piece.</summary>
    public double CardRadius { get; set; } = PanelBackground.DefaultCardRadius;

    public double EffectiveCardRadius =>
        Math.Clamp(CardRadius, PanelBackground.MinCardRadius, PanelBackground.MaxCardRadius);
}

/// <summary>
/// The to-do tool is optional and stays separate. The panel reads and writes the tool's own
/// data file, so the CLI and the panel are never "synced" - they are the same list. What is
/// configured here is only where the tool's files live, for the install and the local server.
/// </summary>
public class TodoPrefs
{
    /// <summary>Where todo.py lives. Empty means: look in the usual places (see <see cref="TodoSetup"/>).</summary>
    public string ToolFolder { get; set; } = "";
}

/// <summary>
/// The until-date countdown drawn as a ring in the clock card. Empty dates are seeded on
/// first use: start = the day it is first seen, target = the next 6 May (16 Ordibehesht).
/// </summary>
public class UntilTimerPrefs
{
    public bool Enabled { get; set; } = true;
    public string StartDate { get; set; } = "";
    public string TargetDate { get; set; } = "";

    /// <summary>Fills missing or malformed dates; returns true when something changed.</summary>
    public bool EnsureSeeded(DateTime today)
    {
        bool changed = false;
        if (!UntilTimer.TryParse(StartDate, out _))
        {
            StartDate = UntilTimer.Format(today.Date);
            changed = true;
        }
        if (!UntilTimer.TryParse(TargetDate, out _))
        {
            TargetDate = UntilTimer.Format(UntilTimer.NextTarget(today));
            changed = true;
        }
        return changed;
    }
}

public class UserPrefs
{
    public MotionPrefs Motion { get; set; } = new();

    /// <summary>
    /// How phone text is drawn on the panel: <see cref="Privacy.Off"/>,
    /// <see cref="Privacy.Blur"/> or <see cref="Privacy.Mask"/>. Off by default - the
    /// owner reads his own panel - and the choice is his to turn on.
    /// </summary>
    public string PrivacyMode { get; set; } = Privacy.Off;

    /// <summary>
    /// Hide the panel when Windows locks the session and bring it back on unlock, exactly
    /// as it was. On by default: nothing of the phone's should sit on a lock screen.
    /// </summary>
    public bool HideOnLock { get; set; } = true;

    /// <summary>The pixel cat that patrols the card borders.</summary>
    public CatPrefs Cat { get; set; } = new();

    /// <summary>What the received strip shows and how often it asks.</summary>
    public NotificationPrefs Notifications { get; set; } = new();

    /// <summary>How often the process tables refresh, and whether they pull icons off disk.</summary>
    public TablePrefs Tables { get; set; } = new();

    /// <summary>How often the metric cards sample.</summary>
    public MetricPrefs Metrics { get; set; } = new();

    /// <summary>
    /// The accent hue, 0-359. -1 (the default) derives one from the foreground phone's id,
    /// which gives each device a stable colour without the code knowing any device.
    /// </summary>
    public int AccentHue { get; set; } = -1;

    /// <summary>
    /// "dark" (the default, and what the panel has always looked like), "light", or
    /// "system" to follow the desktop's own light/dark setting. See <see cref="Theme"/>.
    /// </summary>
    public string Theme { get; set; } = global::Amberpane.Theme.Dark;

    /// <summary>
    /// Per-phone accent hues, keyed by device id (name is accepted too). The panel takes its
    /// colour from whichever phone is in front, so switching phones recolours the page and
    /// switching back restores the other one. A phone with no entry follows
    /// <see cref="AccentHue"/>; a value of -1 means the same.
    /// </summary>
    public Dictionary<string, int> PhoneHues { get; set; } = new();

    /// <summary>The first-run checklist is shown once, and only when something is missing.</summary>
    public bool ConnectionChecklistSeen { get; set; }
    public List<LauncherSite> Sites { get; set; } = DefaultSites();
    public List<PinnedApp> Pins { get; set; } = new();

    // Timeline ids the user removed from the "received from this phone" strip.
    public List<long> HiddenReceived { get; set; } = new();

    // Optional data sources. All off until configured (see WeatherPrefs/RatePrefs).
    public WeatherPrefs Weather { get; set; } = new();
    public RatePrefs Rates { get; set; } = new();
    public CalendarPrefs Calendar { get; set; } = new();
    public FlashPrefs Flash { get; set; } = new();
    public LayoutPrefs Layout { get; set; } = new();
    public EarbudsPrefs Earbuds { get; set; } = new();
    public BatteryPrefs Battery { get; set; } = new();
    public TodoPrefs Todo { get; set; } = new();
    public AppearancePrefs Appearance { get; set; } = new();
    public UntilTimerPrefs Until { get; set; } = new();
    public RemindersPrefs Reminders { get; set; } = new();

    // Off by default: the event log records that a notification arrived and from which
    // app, but not its title, so a log shared for support does not leak message text.
    public bool LogNotificationTitles { get; set; }

    // Optional AI-usage integration: any claude-monitor compatible endpoint, local or
    // hosted. Off by default - an empty URL means the card stays idle. A hosted
    // deployment needs its shared token; it lives in the secret store (DPAPI), never
    // in this file. A plaintext token found in an older file is moved there on load.
    public string ClaudeMonitorUrl { get; set; } = "";
    [JsonIgnore] public string ClaudeMonitorToken { get; set; } = "";
    public string ClaudeStatusPath { get; set; } = "";

    // Optional reminder mailbox (the Telegram bot's read-only /exec endpoint). Off by
    // default. The token lives in the secret store (DPAPI), never in prefs.json.
    [JsonIgnore] public string RemindersToken { get; set; } = "";

    // Unknown keys written by a newer build are carried through a save instead of
    // being silently dropped, so downgrading and upgrading cannot lose settings.
    [JsonExtensionData] public Dictionary<string, JsonElement> Extra { get; set; } = new();

    /// <summary>
    /// No launcher sites out of the box: which sites someone keeps is their business, and a
    /// shipped list would be somebody else's desk. The card says "Add" until they do.
    /// </summary>
    public static List<LauncherSite> DefaultSites() => new();

    public static string Dir => AppData.Dir;
    public static string FilePath => AppData.PathOf("prefs.json");

    public static UserPrefs Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
                var raw = File.ReadAllText(FilePath);
                // Read the legacy plaintext token before deserializing: an ignored property
                // is skipped, not handed to the extension-data bag.
                var legacyToken = FindPlaintextToken(raw);
                var p = JsonSerializer.Deserialize<UserPrefs>(raw, opts);
                if (p != null)
                {
                    if (p.Sites.Count == 0) p.Sites = DefaultSites();
                    p.ClaudeMonitorToken = Secrets.Get(Secrets.Keys.ClaudeMonitorToken) ?? "";
                    p.RemindersToken = Secrets.Get(Secrets.Keys.ReminderMailboxToken) ?? "";
                    // First run of the until timer: seed start = today, target = next 6 May
                    // once, so the counter does not reset every launch.
                    if (p.Until.EnsureSeeded(DateTime.Today)) p.Save();
                    if (!string.IsNullOrEmpty(legacyToken))
                    {
                        Secrets.Set(Secrets.Keys.ClaudeMonitorToken, legacyToken);
                        p.ClaudeMonitorToken = legacyToken;
                        DropExtraToken(p);
                        p.Save();
                    }
                    return p;
                }
            }
        }
        catch (Exception ex) { Log.Write("prefs load failed: " + ex.Message); }
        var fresh = new UserPrefs();
        fresh.ClaudeMonitorToken = Secrets.Get(Secrets.Keys.ClaudeMonitorToken) ?? "";
        fresh.RemindersToken = Secrets.Get(Secrets.Keys.ReminderMailboxToken) ?? "";
        fresh.Until.EnsureSeeded(DateTime.Today);
        return fresh;
    }

    /// <summary>The plaintext AI-usage token in a legacy file, if there is one.</summary>
    private static string FindPlaintextToken(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return "";
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (!string.Equals(property.Name, "ClaudeMonitorToken", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (property.Value.ValueKind == JsonValueKind.String)
                    return property.Value.GetString() ?? "";
            }
        }
        catch { }
        return "";
    }

    /// <summary>
    /// Drops a leftover token key from the extension-data bag, so a later save cannot
    /// write the old plaintext value back.
    /// </summary>
    private static void DropExtraToken(UserPrefs prefs)
    {
        foreach (var key in prefs.Extra.Keys.ToList())
        {
            if (string.Equals(key, "ClaudeMonitorToken", StringComparison.OrdinalIgnoreCase))
                prefs.Extra.Remove(key);
        }
    }

    public void Save()
    {
        try
        {
            // Tokens are never part of the JSON; they go to the secret store.
            Secrets.Set(Secrets.Keys.ClaudeMonitorToken, ClaudeMonitorToken);
            Secrets.Set(Secrets.Keys.ReminderMailboxToken, RemindersToken);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            AppData.WriteAtomic(FilePath, json);
        }
        catch (Exception ex) { Log.Write("prefs save failed: " + ex.Message); }
    }
}
