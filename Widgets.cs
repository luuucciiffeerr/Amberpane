using System;
using System.Collections.Generic;
using System.Windows;

namespace Amberpane;

/// <summary>A widget's size on the logical canvas, in logical units.</summary>
public readonly record struct GridSize(double Width, double Height);

/// <summary>
/// What a widget is, for the catalog, the Settings list and the layout engine. `Id` is the
/// public contract: it is stored in preferences and must never change case or spelling.
/// </summary>
public sealed record WidgetDescriptor(
    string Id,
    string Title,
    string Glyph,
    string Category,
    GridSize DefaultSize,
    GridSize MinSize,
    bool EnabledByDefault);

/// <summary>
/// A catalog entry. Existing cards are XAML elements referenced by `ElementName`; a widget
/// implemented in code supplies a view through <see cref="WidgetViewFactory"/> instead.
/// The layout engine only needs one of the two, which keeps the port incremental: a card can
/// join the catalog before its markup is rewritten.
/// </summary>
public sealed record WidgetDefinition(
    WidgetDescriptor Descriptor,
    string ElementName = "",
    Func<IWidgetContext, FrameworkElement>? WidgetViewFactory = null)
{
    public bool IsXamlHosted => WidgetViewFactory is null;
}

/// <summary>
/// The contract a new widget implements. Settings are descriptors, so the Settings window
/// renders them without any per-widget XAML.
/// </summary>
public interface IWidget
{
    WidgetDescriptor Descriptor { get; }
    FrameworkElement CreateView(IWidgetContext context);
    IReadOnlyList<SettingDescriptor> Settings { get; }
    void OnOptionsChanged(IReadOnlyDictionary<string, object?> options);
}

/// <summary>What a widget may ask the host for. Kept small on purpose.</summary>
public interface IWidgetContext
{
    UserPrefs Prefs { get; }
    void RequestLayout();
    void Log(string message);
}

public enum SettingKind { Toggle, Choice, Number, Text, Secret, Color, Path }

/// <summary>One option a widget exposes. The Settings window renders these directly.</summary>
public sealed record SettingDescriptor(
    string Id,
    string Label,
    string Help,
    SettingKind Kind,
    object? Default = null,
    double Min = 0,
    double Max = 0,
    double Step = 0,
    string Unit = "",
    IReadOnlyList<string>? Choices = null,
    string? Requires = null);

/// <summary>
/// The single list of widgets. Explicit registration (no reflection) keeps a trimmed,
/// single-file build working and makes a missing widget a visible omission.
/// </summary>
public static class WidgetCatalog
{
    private static WidgetDefinition Xaml(string id, string title, string glyph, string category,
        string element, double w, double h, double minW = 120, double minH = 80, bool on = true) =>
        new(new WidgetDescriptor(id, title, glyph, category, new GridSize(w, h), new GridSize(minW, minH), on), element);

    public static IReadOnlyList<WidgetDefinition> All { get; } = new[]
    {
        Xaml("phone-primary",   "Foreground phone",  "\uE8EA", "Phone",    "cardPhonePrimary", 420, 190),
        Xaml("notifications",   "Notifications",     "\uEA8F", "Phone",    "notifCard",        420, 430),
        // Minima come from what Classic really renders (a collapsed second phone is 55 tall
        // and the idle AI card is 82), so the engine never fights the shipped layout.
        Xaml("phone-secondary", "Second phone",      "\uE8EA", "Phone",    "bgCard",           420, 188, 120, 40),
        Xaml("clock-calendar",  "Clock and calendar", "\uE823", "Info",     "cardClock",        848, 208),
        Xaml("calendar-strip",  "Calendar strip",    "\uE787", "Info",     "cardInfo",         848, 120),
        Xaml("pc-cpu",          "CPU",               "\uE950", "PC",       "cardCpu",          134, 122, 100, 90),
        Xaml("pc-ram",          "RAM",               "\uE964", "PC",       "cardRam",          134, 122, 100, 90),
        Xaml("pc-gpu",          "GPU",               "\uE7F4", "PC",       "cardGpu",          134, 122, 100, 90),
        Xaml("pc-temps",        "Temperatures",      "\uE9CA", "PC",       "cardTemps",        134, 122, 100, 90),
        Xaml("pc-disk",         "Disk",              "\uEDA2", "PC",       "cardDisk",         134, 122, 100, 90),
        Xaml("pc-net",          "Network",           "\uE968", "PC",       "cardNet",          128, 122, 100, 90),
        // The battery sits in the right rail rather than the metric row, so the six
        // metric cards keep their measured width; the rail's launcher row gives up the
        // height for it. Minima are what the card needs to draw its label, percentage,
        // state line and bar without clipping.
        // The battery card is its reading, a hairline bar and the ARMOURY CRATE strip;
        // the minimum keeps the card from forcing empty space into the rail.
        Xaml("pc-battery",      "Battery of this PC", "\uE83F", "PC",       "cardBattery",      300,  62, 150,  56),
        Xaml("process-ram",     "Processes by RAM",  "\uE9D9", "PC",       "cardProcRam",      420, 342, 280, 160),
        Xaml("process-cpu",     "Processes by CPU",  "\uE9D9", "PC",       "cardProcCpu",      416, 342, 280, 160),
        Xaml("launcher-profiles","Open in profile",  "\uE774", "Launchers","cardLaunchers",    300, 260, 220, 140),
        // Pinned apps sizes itself to what is pinned (it is the one card with no fixed
        // height in the classic rail), so its floor is the empty state.
        Xaml("pinned-apps",     "Pinned apps",       "\uE718", "Launchers","cardPins",         300, 260, 220,  56),
        Xaml("ai-usage",        "AI usage",          "\uE9D9", "Info",     "claudeCard",       300, 284, 220, 80),
        Xaml("earbuds",          "Earbuds",           "\uE702", "Audio",    "cardEarbuds",      300, 150, 240, 120),
    };

    public static WidgetDefinition? Find(string id)
    {
        foreach (var widget in All)
            if (string.Equals(widget.Descriptor.Id, id, StringComparison.Ordinal))
                return widget;
        return null;
    }
}
