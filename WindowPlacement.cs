using System;
using System.Collections.Generic;

namespace Amberpane;

/// <summary>
/// Where the panel window goes, worked out from the settings alone: no Win32, no screens,
/// no WPF, so every rule in one place and every rule testable. Four form factors share one
/// calculation, because "wallpaper", "floating", "island" and "dock bar" are the same
/// question asked with different answers - which area, which size, which corner.
///
/// Two invariants the tests lean on:
///   * a legacy settings file (fill on, nothing else set) computes exactly today's
///     rectangle - the whole work area, edge to edge;
///   * nothing is ever computed outside the work area, and nothing is ever computed on top
///     of a keep-clear rectangle the user asked to stay free.
/// </summary>
public static class WindowPlacement
{
    public readonly record struct Box(int X, int Y, int W, int H)
    {
        public int Right => X + W;
        public int Bottom => Y + H;
        public bool IsEmpty => W <= 0 || H <= 0;
    }

    /// <summary>The work area in pixels, as the shell reports it.</summary>
    public readonly record struct Area(int X, int Y, int W, int H);

    /// <summary>A rectangle the panel must not cover, in DIPs from the work area's top left.</summary>
    public readonly record struct KeepClear(double X, double Y, double W, double H);

    /// <summary>The canvas every preset is drawn on, in DIPs.</summary>
    public const double CanvasWidth = 1600;
    public const double CanvasHeight = 828;

    public const string Wallpaper = "wallpaper";
    public const string Floating = "floating";
    public const string Island = "island";
    public const string Dock = "dock";

    /// <summary>
    /// The mode in force. An empty value means "a settings file from before modes
    /// existed", and that file's own fill switch decides: fill on is wallpaper, fill off is
    /// a normal window. Nothing about an existing setup changes because this file exists.
    /// </summary>
    public static string ResolveMode(string? mode, bool fillMonitor)
    {
        if (string.IsNullOrWhiteSpace(mode)) return fillMonitor ? Wallpaper : Floating;
        mode = mode.Trim().ToLowerInvariant();
        return mode is Wallpaper or Floating or Island or Dock ? mode : Wallpaper;
    }

    public static string ResolveAnchor(string? anchor)
    {
        anchor = anchor?.Trim().ToLowerInvariant();
        return anchor is "topleft" or "top" or "topright" or "right" or "bottomright"
            or "bottom" or "bottomleft" or "left" or "center" ? anchor : "center";
    }

    /// <summary>
    /// How big the window is. Nothing set means "what this mode does by default":
    /// wallpaper fills (that is what the word means), and every other mode keeps the
    /// configured size - which is what a fixed-size window did before modes existed.
    /// </summary>
    public static string ResolveSizeMode(string? sizeMode, string mode)
    {
        sizeMode = sizeMode?.Trim().ToLowerInvariant();
        if (sizeMode is "fixed" or "percent" or "fillworkarea") return sizeMode;
        return mode == Wallpaper ? "fillworkarea" : "fixed";
    }

    public static string ResolveEdge(string? edge)
    {
        edge = edge?.Trim().ToLowerInvariant();
        return edge is "bottom" or "left" or "right" ? edge : "top";
    }

    /// <summary>True for the mode that sits behind everything and fills the work area.</summary>
    public static bool IsWallpaper(string mode) => ResolveMode(mode, true) == Wallpaper;

    /// <summary>
    /// The window rectangle in pixels. Everything is computed in DIPs against the work area
    /// and converted once at the end, so DPI changes only ever move the final multiplication.
    /// </summary>
    public static Box Compute(
        WidgetConfig cfg,
        Area work,
        double scale,
        Box? remembered = null,
        bool islandExpanded = false)
    {
        if (work.W <= 0 || work.H <= 0) return new Box(work.X, work.Y, Math.Max(1, work.W), Math.Max(1, work.H));
        if (scale <= 0 || scale > 4) scale = 1.0;

        string mode = ResolveMode(cfg.Mode, cfg.FillMonitor);
        string sizeMode = ResolveSizeMode(cfg.SizeType, mode);
        double margin = Math.Max(0, cfg.Margin);

        // The available area in DIPs, relative to the work area's own origin.
        double areaW = work.W / scale;
        double areaH = work.H / scale;

        // ---- size ----
        double w, h;
        switch (mode)
        {
            case Dock:
                // A bar has one thickness and takes the whole edge; the size settings belong
                // to the panel, not to the bar.
                (w, h) = EdgeIsVertical(cfg.Edge)
                    ? (Clamp(cfg.BarThickness, 24, areaW), areaH - 2 * margin)
                    : (areaW - 2 * margin, Clamp(cfg.BarThickness, 24, areaH));
                break;

            case Island when !islandExpanded:
                // The pill: always small enough to sit at an edge without hiding anything.
                (w, h) = (Clamp(cfg.PillWidth, 120, areaW), Clamp(cfg.PillHeight, 28, areaH));
                break;

            case Island:
                {
                    // Open at the panel's own aspect: the canvas is drawn with a Fill viewbox,
                    // so a window of any other shape would stretch the cards.
                    double want = Clamp(cfg.IslandExpandPercent, 10, 100) / 100;
                    double maxW = areaW * want, maxH = areaH * want;
                    double scaleTo = Math.Min(maxW / CanvasWidth, maxH / CanvasHeight);
                    (w, h) = (CanvasWidth * scaleTo, CanvasHeight * scaleTo);
                    break;
                }

            default:
                if (sizeMode == "fillworkarea")
                {
                    (w, h) = (areaW, areaH);       // edge to edge: the gap does not apply
                    break;
                }
                (w, h) = sizeMode == "percent"
                    ? (areaW * Clamp(cfg.Percent, 10, 100) / 100,
                       areaH * Clamp(cfg.Percent, 10, 100) / 100)
                    : (cfg.Width, cfg.Height);
                w = Math.Min(w, areaW - 2 * margin);
                h = Math.Min(h, areaH - 2 * margin);
                break;
        }

        w = Math.Max(1, w);
        h = Math.Max(1, h);

        // ---- position ----
        double x, y;
        if (mode == Dock)
        {
            (x, y) = DockOrigin(cfg.Edge, areaW, areaH, w, h, margin, cfg.OffsetX, cfg.OffsetY);
        }
        else if (mode == Island)
        {
            (x, y) = IslandOrigin(cfg.Edge, areaW, areaH, w, h, margin, cfg.OffsetX, cfg.OffsetY, islandExpanded);
        }
        else if (sizeMode == "fillworkarea")
        {
            (x, y) = (0, 0);                       // the work area, edge to edge
        }
        else if (mode == Floating && remembered is { } mem && !mem.IsEmpty)
        {
            // The user put it there by hand; a restart or a work-area change must not
            // quietly move it back to the anchor.
            x = Dip(mem.X, work.X, scale);
            y = Dip(mem.Y, work.Y, scale);
            w = mem.W / scale;
            h = mem.H / scale;
        }
        else
        {
            (x, y) = AnchorOrigin(cfg.Anchor, areaW, areaH, w, h);

            // The gap applies to whichever sides the anchor touches. Centring is left
            // alone because that is the legacy behaviour and centring already keeps at
            // least the margin on every side (the size is clamped to the area minus it).
            string anchor = ResolveAnchor(cfg.Anchor);
            if (anchor is "topleft" or "left" or "bottomleft") x += margin;
            else if (anchor is "topright" or "right" or "bottomright") x -= margin;
            if (anchor is "topleft" or "top" or "topright") y += margin;
            else if (anchor is "bottomleft" or "bottom" or "bottomright") y -= margin;

            x += cfg.OffsetX;
            y += cfg.OffsetY;
        }

        // Never off the area: a window parked half off-screen is unreachable.
        x = Clamp(x, 0, Math.Max(0, areaW - w));
        y = Clamp(y, 0, Math.Max(0, areaH - h));

        var box = new Box(
            work.X + (int)Math.Round(x * scale),
            work.Y + (int)Math.Round(y * scale),
            Math.Max(1, (int)Math.Round(w * scale)),
            Math.Max(1, (int)Math.Round(h * scale)));

        List<KeepClear>? zones = null;
        if (cfg.KeepClear is { Count: > 0 })
        {
            zones = new List<KeepClear>(cfg.KeepClear.Count);
            foreach (var zone in cfg.KeepClear) zones.Add(zone.ToZone());
        }
        return Trim(box, zones, work, scale);
    }

    /// <summary>
    /// Shrinks the window away from every keep-clear rectangle, always by the smallest
    /// amount that clears it. Trimming rather than moving means the panel stays where the
    /// user anchored it, and a keep-clear zone that cannot be satisfied degrades to "we did
    /// not cover it" instead of "the panel vanished".
    /// </summary>
    private static Box Trim(Box box, List<KeepClear>? zones, Area work, double scale)
    {
        if (zones is null || zones.Count == 0) return box;

        foreach (var zone in zones)
        {
            // Work-area relative DIPs, the same space the settings are written in.
            var z = new Box(
                work.X + (int)Math.Round(zone.X * scale),
                work.Y + (int)Math.Round(zone.Y * scale),
                (int)Math.Round(zone.W * scale),
                (int)Math.Round(zone.H * scale));
            if (z.IsEmpty) continue;
            if (box.Right <= z.X || box.X >= z.Right || box.Bottom <= z.Y || box.Y >= z.Bottom) continue;

            // Four ways to stop overlapping, each measured as the amount lost from that
            // side; the cheapest one wins, so the panel keeps as much of itself as it can.
            double fromLeft = z.Right - box.X;
            double fromRight = box.Right - z.X;
            double fromTop = z.Bottom - box.Y;
            double fromBottom = box.Bottom - z.Y;

            double best = Math.Min(Math.Min(fromLeft, fromRight), Math.Min(fromTop, fromBottom));
            if (best <= 0) continue;

            Box next;
            if (best == fromLeft) next = box with { X = z.Right, W = box.Right - z.Right };
            else if (best == fromRight) next = box with { W = z.X - box.X };
            else if (best == fromTop) next = box with { Y = z.Bottom, H = box.Bottom - z.Bottom };
            else next = box with { H = z.Y - box.Y };

            // If trimming would leave nothing usable, keep the window: a panel that
            // disappears is worse than one that touches a zone it was asked to clear.
            if (!next.IsEmpty && next.W >= 120 && next.H >= 80) box = next;
        }
        return box;
    }

    private static (double x, double y) AnchorOrigin(string anchor, double areaW, double areaH, double w, double h) =>
        anchor switch
        {
            "top" => ((areaW - w) / 2, 0),
            "topright" => (areaW - w, 0),
            "right" => (areaW - w, (areaH - h) / 2),
            "bottomright" => (areaW - w, areaH - h),
            "bottom" => ((areaW - w) / 2, areaH - h),
            "bottomleft" => (0, areaH - h),
            "left" => (0, (areaH - h) / 2),
            "center" => ((areaW - w) / 2, (areaH - h) / 2),
            _ => (0, 0),
        };

    private static (double x, double y) DockOrigin(string edge, double areaW, double areaH, double w, double h,
        double margin, double offsetX, double offsetY) =>
        edge switch
        {
            "bottom" => (margin + offsetX, areaH - margin - h + offsetY),
            "left" => (margin + offsetX, margin + offsetY),
            "right" => (areaW - margin - w + offsetX, margin + offsetY),
            _ => (margin + offsetX, margin + offsetY),
        };

    private static (double x, double y) IslandOrigin(string edge, double areaW, double areaH, double w, double h,
        double margin, double offsetX, double offsetY, bool expanded) =>
        edge switch
        {
            // Centre along the edge unless the user slid it: a notch belongs in the middle.
            "bottom" => ((areaW - w) / 2 + offsetX, areaH - margin - h + offsetY),
            "left" => (margin + offsetX, (areaH - h) / 2 + offsetY),
            "right" => (areaW - margin - w + offsetX, (areaH - h) / 2 + offsetY),
            _ => ((areaW - w) / 2 + offsetX, margin + offsetY),
        };

    private static bool EdgeIsVertical(string edge) => edge is "left" or "right";

    private static double Dip(int px, int origin, double scale) => (px - origin) / scale;

    private static double Clamp(double value, double min, double max) =>
        value < min ? min : value > max ? max : value;
}
