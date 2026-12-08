using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Amberpane;

public class PhoneState
{
    public string Id = "";
    public string Name = "";
    public string Kind = "";
    public string Os = "";
    public bool Online;
    public string Link = "offline";

    public int? Battery;
    public bool? Charging;

    public bool HasToggles;
    public bool Wifi, Bluetooth, Dnd, Flashlight;
    public string Ringer = "";
    public int? Volume, Brightness;

    public int NotificationCount;

    /// <summary>Per-phone signature accent, derived from the device id.</summary>
    public System.Windows.Media.Color Accent = System.Windows.Media.Color.FromRgb(0x83, 0xDB, 0x72);
}

public class NotifAction
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public bool TakesText { get; set; }
}

public class NotificationItem : INotifyPropertyChanged
{
    public string DeviceId { get; set; } = "";
    public string Key { get; set; } = "";
    public string App { get; set; } = "";
    public string AppName { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Posted { get; set; } = "";
    public bool Ongoing { get; set; }
    public List<NotifAction> Actions { get; set; } = new();

    public NotifAction? ReplyAction => Actions.FirstOrDefault(a => a.TakesText);
    public IEnumerable<NotifAction> PlainActions => Actions.Where(a => !a.TakesText);
    public bool HasReply => ReplyAction != null;

    public string AppLabel => string.IsNullOrWhiteSpace(AppName) ? (string.IsNullOrWhiteSpace(App) ? "App" : App) : AppName;
    public string TitleLabel => string.IsNullOrWhiteSpace(Title) ? AppLabel : Title;
    public string TimeLabel
    {
        get
        {
            if (long.TryParse(Posted, out var ms) && ms > 1_000_000_000_000)
                return DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("HH:mm");
            if (DateTimeOffset.TryParse(Posted, out var dto)) return dto.ToLocalTime().ToString("HH:mm");
            return "";
        }
    }

    private bool _isReplying;
    public bool IsReplying { get => _isReplying; set => Set(ref _isReplying, value); }

    private string _replyText = "";
    public string ReplyText { get => _replyText; set => Set(ref _replyText, value); }

    private string _busyText = "";
    public string BusyText { get => _busyText; set => Set(ref _busyText, value); }

    private bool _isExpanded;
    public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }

    /// <summary>Long enough that a truncated preview is worth expanding.</summary>
    public bool HasLongBody => Body.Length > 120 || Body.Contains('\n');

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public class ApiResult
{
    public bool Ok;
    public string? Code;
    public string? Message;
    public bool Retryable;
    public string? UserAction;

    /// <summary>
    /// True when the endpoint answered 404: this NectarLink build does not have the
    /// route yet. Callers use it to fall back to an older path instead of reporting
    /// a failure the user cannot fix.
    /// </summary>
    public bool RouteMissing;
    public JsonElement? Result;
    public string? ConfirmationId;

    public string Explain => Code switch
    {
        "NO_AGENT" => Message ?? "NectarLink agent access is off.",
        "CONFIRMATION_PENDING" => "Approve it in the NectarLink window.",
        "CONFIRM_DENIED" => "You denied it in NectarLink.",
        "CONFIRM_TIMEOUT" => "The NectarLink confirmation timed out.",
        "DEVICE_OFFLINE" => "The phone is offline.",
        "UNSUPPORTED" => Message ?? "The phone does not support that.",
        "SCOPE_DENIED" => Message ?? "This agent lacks that permission.",
        "READ_ONLY" => "The agent is read-only (Settings > AI agents).",
        _ => Message ?? Code ?? "Unknown error",
    };
}

public class EventsResult
{
    public List<JsonElement> Events = new();
    public ulong NextSince;
    public bool MissedSome;
}

/// <summary>A rectangle the panel must never cover, in DIPs from the work area's top left.</summary>
public class KeepClearZone
{
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; }
    public double H { get; set; }

    public WindowPlacement.KeepClear ToZone() => new(X, Y, W, H);
}

/// <summary>A window rectangle remembered per monitor, in pixels.</summary>
public class SavedRect
{
    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; }
    public int H { get; set; }

    public WindowPlacement.Box ToBox() => new(X, Y, W, H);
}

/// <summary>Optional overrides, read from settings.json next to the exe.</summary>
public class WidgetConfig
{
    public int MonitorIndex { get; set; } = -1;   // -1 = first non-primary monitor
    public double Width { get; set; } = 1520;
    public double Height { get; set; } = 900;
    public double Margin { get; set; } = 12;
    // true = edge to edge on the target monitor's work area (wallpaper style).
    public bool FillMonitor { get; set; } = true;
    // false = a normal window that sits behind whatever you open on its monitor.
    // The tray menu can still turn "Always on top" on.
    public bool Topmost { get; set; } = false;

    // ---- form factor (phase 4) ----
    // "" = a settings file from before modes existed: FillMonitor decides, so an existing
    // setup keeps behaving exactly as it did. See WindowPlacement.ResolveMode.
    public string Mode { get; set; } = "";
    // Centred by default because that is what a fixed-size window did before modes
    // existed; wallpaper ignores it (it fills) and dock/island use the edge instead.
    public string Anchor { get; set; } = "center";
    // "" = the mode's own default (wallpaper fills, anything else keeps Width/Height).
    public string SizeType { get; set; } = "";               // fillworkarea | fixed | percent
    public double Percent { get; set; } = 100;
    public double OffsetX { get; set; }
    public double OffsetY { get; set; }
    // Dock bar and island edge: top | bottom | left | right.
    public string Edge { get; set; } = "top";
    // The strip row is 209 DIP tall, so that is what a bar ships as: the row fits at its
    // own height and the window aspect matches the canvas, which keeps the viewbox from
    // stretching the cards.
    public double BarThickness { get; set; } = 209;
    // The collapsed island pill, and how much of the area it opens into.
    public double PillWidth { get; set; } = 260;
    public double PillHeight { get; set; } = 44;
    public double IslandExpandPercent { get; set; } = 70;
    // Global hotkey that shows or hides the panel, e.g. "Ctrl+Alt+A". Empty = none.
    // Ctrl+Alt+Space is deliberately not offered: that is NectarLink's own palette.
    public string ShowHotkey { get; set; } = "";

    // Global hotkey that opens NectarLink (or focuses it when it is already running).
    // Empty = none, which is the default: two global combinations is two chances to
    // collide with something else, so the second one has to be asked for.
    public string OpenNectarHotkey { get; set; } = "";

    // Zones the panel shrinks away from instead of covering (drag-free for now: written
    // in settings.json, listed in Settings > Layout).
    public List<KeepClearZone> KeepClear { get; set; } = new();
    // Where the user last left a floating window, per monitor device name.
    public Dictionary<string, SavedRect> FloatingRects { get; set; } = new();

    // A key this build does not know (written by a newer one) is carried through a save
    // instead of being dropped, so upgrading and then downgrading loses nothing - the
    // same promise prefs.json makes.
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement> Extra { get; set; } = new();

    /// <summary>
    /// Placement overrides. Read from the data folder first (the install folder may be
    /// read-only, as it is under Program Files), then from next to the exe so an older
    /// portable layout keeps working.
    /// </summary>
    public static WidgetConfig Load()
    {
        foreach (var path in new[] { AppData.PathOf("settings.json"), Path.Combine(AppContext.BaseDirectory, "settings.json") })
        {
            try
            {
                if (!File.Exists(path)) continue;
                var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
                var config = JsonSerializer.Deserialize<WidgetConfig>(File.ReadAllText(path), opts);
                if (config != null) return config;
            }
            catch (Exception ex) { Log.Write("settings load failed (" + path + "): " + ex.Message); }
        }
        return new WidgetConfig();
    }
}
