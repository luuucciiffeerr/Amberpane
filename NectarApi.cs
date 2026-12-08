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
