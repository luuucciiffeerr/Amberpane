using System;
using System.IO;
using System.Text.Json;

namespace Amberpane;

/// <summary>
/// Glue between the settings window and the running panel. Changing a value in the
/// window must be visible in the panel immediately, not after a restart: these helpers
/// reset the poll bookkeeping and redraw the affected cards.
/// </summary>
public partial class MainWindow
{
    /// <summary>
    /// Plays one fade of the panel itself, so the level and speed just chosen can be
    /// judged on the thing that actually moves instead of described in words.
    /// </summary>
    internal void PreviewMotion() => Motion.FadeSlideIn(rootBorder, Motion.Durations.Slow, 14);

    /// <summary>The form factor as the settings window says it.</summary>
    internal string ModeTitle() => Mode switch
    {
        WindowPlacement.Island => "Island",
        WindowPlacement.Dock => "Dock bar",
        WindowPlacement.Floating => "Floating window",
        _ => "Wallpaper",
    };

    /// <summary>
    /// Switches form factor. A bar or an island only makes sense drawn on the canvas,
    /// because the Classic grid is fixed at its own size and cannot scale down to a pill;
    /// so entering one moves off Classic - and only off Classic, never off a preset the
    /// user chose themselves.
    /// </summary>
    internal void SetMode(string title)
    {
        string mode = title switch
        {
            "Island" => WindowPlacement.Island,
            "Dock bar" => WindowPlacement.Dock,
            "Floating window" => WindowPlacement.Floating,
            _ => WindowPlacement.Wallpaper,
        };

        Config.Mode = mode;
        Config.FillMonitor = mode == WindowPlacement.Wallpaper;

        if ((mode is WindowPlacement.Dock or WindowPlacement.Island) &&
            string.Equals(Prefs.Layout.Preset, LayoutPresets.Classic, StringComparison.Ordinal))
        {
            Prefs.Layout.Preset = mode == WindowPlacement.Dock ? LayoutPresets.Strip : LayoutPresets.Compact;
            Prefs.Save();
            ApplyLayout();
        }

        if (mode != WindowPlacement.Island)
        {
            _island.Reset();
            _islandExpanded = false;
            islandPill.Visibility = System.Windows.Visibility.Collapsed;
        }

        ApplyPlacement();
    }

    /// <summary>Writes the placement overrides to the data folder. Returns an error, or null.</summary>
    internal string? SaveConfig()
    {
        try
        {
            AppData.WriteAtomic(AppData.PathOf("settings.json"),
                JsonSerializer.Serialize(Config, new JsonSerializerOptions { WriteIndented = true }));
            return null;
        }
        catch (Exception ex)
        {
            Log.Write("settings save failed: " + ex.Message);
            return ex.Message;
        }
    }

    /// <summary>
    /// Makes the next poll pass pick up the current preferences: a newly configured
    /// integration fetches at once, and one that was turned off says so at once.
    /// </summary>
    internal void RefreshIntegrationState()
    {
        _weatherIdleShown = false;
        _ratesIdleShown = false;
        _claudeIdleShown = false;
        _lastWeather = DateTime.MinValue;
        _lastRates = DateTime.MinValue;
        _lastClaude = DateTime.MinValue;
        _lastReminderPoll = DateTime.MinValue;
        _reminderFailures = 0;
        _reminderOkLogged = false;

        UpdateUntil(true);
        if (!Prefs.Weather.IsConfigured) ApplyWeatherNotConfigured();
        if (!Prefs.Rates.Configured) ApplyRatesNotConfigured();
        if (string.IsNullOrWhiteSpace(Prefs.ClaudeMonitorUrl) && string.IsNullOrWhiteSpace(Prefs.ClaudeStatusPath))
            ApplyClaudeNotConfigured();
    }

    /// <summary>Applies the Classic grid or the custom canvas after a layout change.</summary>
    internal void ApplyLayout() => Layout.Apply(Prefs.Layout);

    /// <summary>Redraws the date line and the five-day strip after a calendar change.</summary>
    internal void RefreshCalendar()
    {
        BuildCalendar();
        UpdateClock();
    }
}
