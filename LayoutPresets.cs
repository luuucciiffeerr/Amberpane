using System;
using System.Collections.Generic;
using System.Linq;

namespace Amberpane;

/// <summary>A rectangle on the logical canvas, in logical units.</summary>
public readonly record struct RectD(double X, double Y, double W, double H);

/// <summary>
/// One shipped layout. <see cref="UsesCanvas"/> is false only for Classic, where the
/// original fixed grid is the layout and nothing is moved. Rects are expressed in window
/// coordinates, so a canvas preset matches Classic exactly at the window's native size.
/// </summary>
public sealed record PresetDefinition(
    string Id,
    string Title,
    string Help,
    bool UsesCanvas,
    IReadOnlyDictionary<string, RectD> Rects,
    IReadOnlySet<string>? HiddenByDefault = null)
{
    public bool IsShownByDefault(string widgetId) =>
        HiddenByDefault is null || !HiddenByDefault.Contains(widgetId);
}

/// <summary>
/// The shipped presets. Explicit tables rather than a formula: a layout is a design choice,
/// and a reviewer should be able to read it in one pass.
/// </summary>
public static class LayoutPresets
{
    public const string Classic = "classic";
    public const string Compact = "compact";
    public const string Strip = "strip";
    public const string Custom = "custom";

    private static IReadOnlyDictionary<string, RectD> Table(params (string Id, double X, double Y, double W, double H)[] rows)
    {
        var map = new Dictionary<string, RectD>(StringComparer.Ordinal);
        foreach (var row in rows) map[row.Id] = new RectD(row.X, row.Y, row.W, row.H);
        return map;
    }

    // Transcribed from "Amberpane.exe --dump-layout layout.json" (Classic preset), so the
    // canvas presets and the grid agree to the pixel. Re-generate after any Classic change.
    private static readonly IReadOnlyDictionary<string, RectD> ClassicRects = Table(
        ("phone-primary",      18,  52, 420, 209),
        ("notifications",      18, 273, 420, 472),
        ("phone-secondary",    18, 757, 420,  55),
        ("clock-calendar",    454,  52, 812, 208),
        ("calendar-strip",    454, 272, 812,  82),
        ("pc-cpu",            454, 366, 129, 122),
        ("pc-ram",            591, 366, 129, 122),
        ("pc-gpu",            728, 366, 129, 122),
        ("pc-temps",          865, 366, 128, 122),
        ("pc-disk",          1001, 366, 129, 122),
        ("pc-net",           1138, 366, 128, 122),
        ("process-ram",       454, 500, 400, 312),
        ("process-cpu",       866, 500, 400, 312),
        // The right rail, top to bottom: a one-line battery card, the launcher, pinned apps,
        // Claude usage taking whatever height is left, and the earbuds at the bottom. No card
        // sits below a blank gap any more - battery and earbuds gave up the space they were
        // not using, pinned apps sizes itself to what is pinned, and Claude usage absorbs the
        // remainder. Pinned apps and Claude split one flexible row between them, so these two
        // rectangles are what they measure with nothing pinned and no accounts reported; they
        // are the only seeds that cannot match the grid exactly, and that is deliberate.
        ("pc-battery",        1282,  52, 300,  62),
        ("launcher-profiles",1282, 126, 300, 238),
        ("pinned-apps",       1282, 364, 300,  63),
        ("ai-usage",          1282, 439, 300, 241),
        ("earbuds",           1282, 692, 300, 120));

    // Tighter chrome, not smaller cards: the outer margin drops from 18/52 to 10/34 and the
    // column gap from 16 to 8, which widens the main column from 812 to 844. Cards keep the
    // sizes their content needs, so nothing clips - the first attempt shrank them and the
    // quick toggles, the calendar strip and the process rows all overflowed.
    private static readonly IReadOnlyDictionary<string, RectD> CompactRects = Table(
        ("phone-primary",      10,  34, 420, 209),
        ("notifications",      10, 253, 420, 477),
        ("phone-secondary",    10, 740, 420,  80),
        ("clock-calendar",    438,  34, 844, 208),
        ("calendar-strip",    438, 253, 844,  82),
        ("pc-cpu",            438, 345, 134, 122),
        ("pc-ram",            580, 345, 134, 122),
        ("pc-gpu",            722, 345, 134, 122),
        ("pc-temps",          864, 345, 134, 122),
        ("pc-disk",          1006, 345, 134, 122),
        ("pc-net",           1148, 345, 134, 122),
        ("process-ram",       438, 477, 418, 331),
        ("process-cpu",       864, 477, 418, 331),
        ("pc-battery",        1290,  34, 300, 104),
        ("launcher-profiles",1290, 150, 300, 164),
        ("pinned-apps",      1290, 326, 300, 145),
        ("earbuds",          1290, 483, 300, 150),
        ("ai-usage",         1290, 645, 300, 160));

    // One row, for a bar along the top or bottom edge. The row is as tall as the phone card
    // needs (209), so the quick toggles sit inside their card instead of spilling past it.
    // Everything outside the row is off by default, with a sane rectangle ready for the day
    // someone turns it back on.
    private static readonly IReadOnlyDictionary<string, RectD> StripRects = Table(
        ("phone-primary",      10,  40, 420, 209),
        ("clock-calendar",    438,  40, 500, 209),
        ("pc-cpu",            946,  40, 102, 209),
        ("pc-ram",           1054,  40, 102, 209),
        ("pc-gpu",           1162,  40, 102, 209),
        ("pc-temps",         1270,  40, 102, 209),
        ("pc-disk",          1378,  40, 102, 209),
        ("pc-net",           1486,  40, 102, 209),
        ("notifications",      10, 259, 420, 300),
        ("phone-secondary",    10, 569, 420,  80),
        ("calendar-strip",    438, 259, 500,  80),
        ("process-ram",       438, 349, 500, 290),
        ("process-cpu",       946, 259, 500, 290),
        ("earbuds",           946, 561, 500, 120),
        ("ai-usage",          946, 693, 500, 116),
        // The only space Strip leaves is the 154-wide column down the right edge: a sane
        // rectangle for the day someone turns the battery on here, off by default.
        ("pc-battery",       1446, 259, 154, 150),
        ("launcher-profiles",  10, 659, 420, 150),
        ("pinned-apps",       438, 649, 500, 160));

    private static readonly IReadOnlySet<string> StripHidden = new HashSet<string>(StringComparer.Ordinal)
    {
        "notifications", "phone-secondary", "calendar-strip", "process-ram", "process-cpu",
        "launcher-profiles", "pinned-apps", "ai-usage", "earbuds", "pc-battery",
    };

    public static PresetDefinition ClassicDefinition { get; } = new(
        Classic, "Classic",
        "The original fixed grid. Nothing is moved, so this is the layout to compare a new version against.",
        false, ClassicRects);

    /// <summary>Custom starts as a copy of Classic: switching to it rearranges nothing.</summary>
    public static PresetDefinition CustomDefinition { get; } = new(
        Custom, "Custom",
        "Your own placement. Starts identical to Classic; change a widget's position, size or order and only that widget moves.",
        true, ClassicRects);

    public static IReadOnlyList<PresetDefinition> All { get; } = new[]
    {
        ClassicDefinition,
        new PresetDefinition(Compact, "Compact",
            "The same cards with tighter margins and the right-hand rail folded in.",
            true, CompactRects),
        new PresetDefinition(Strip, "Strip",
            "One row for a thin bar along an edge. Everything outside the row is off until you turn it on.",
            true, StripRects, StripHidden),
        CustomDefinition,
    };

    public static PresetDefinition? Find(string id)
    {
        foreach (var preset in All)
            if (string.Equals(preset.Id, id, StringComparison.OrdinalIgnoreCase))
                return preset;
        return null;
    }

    /// <summary>The presets a user may pick, in order.</summary>
    public static IEnumerable<string> Ids => All.Select(p => p.Id);
}
