using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The window rectangle rules. These decide where the panel sits on the screen, so they are
/// pure functions of the settings: no screens, no Win32, nothing that depends on the machine
/// the test happens to run on.
/// </summary>
public class WindowPlacementTests
{
    private static readonly WindowPlacement.Area Work = new(0, 0, 1600, 828);

    [Fact]
    public void A_settings_file_from_before_modes_fills_the_work_area_exactly()
    {
        // The owner's setup, and every existing install: no Mode key at all.
        var cfg = new WidgetConfig();

        var box = WindowPlacement.Compute(cfg, Work, scale: 1.0);

        Assert.Equal(new WindowPlacement.Box(0, 0, 1600, 828), box);
        Assert.Equal(WindowPlacement.Wallpaper, WindowPlacement.ResolveMode(cfg.Mode, cfg.FillMonitor));
    }

    [Fact]
    public void Fill_off_without_a_mode_is_a_normal_window_like_before()
    {
        var cfg = new WidgetConfig { FillMonitor = false, Width = 1520, Height = 900, Margin = 12 };

        var box = WindowPlacement.Compute(cfg, Work, scale: 1.0);

        // Centred, clamped to the work area minus the margin: exactly the old arithmetic.
        Assert.Equal(new WindowPlacement.Box(40, 12, 1520, 804), box);
        Assert.Equal(WindowPlacement.Floating, WindowPlacement.ResolveMode(cfg.Mode, cfg.FillMonitor));
    }

    [Theory]
    [InlineData("", true, "wallpaper")]
    [InlineData("", false, "floating")]
    [InlineData("Wallpaper", false, "wallpaper")]
    [InlineData("island", true, "island")]
    [InlineData("nonsense", true, "wallpaper")]
    public void The_mode_comes_from_the_setting_or_the_legacy_switch(string mode, bool fill, string expected) =>
        Assert.Equal(expected, WindowPlacement.ResolveMode(mode, fill));

    [Fact]
    public void A_percentage_size_is_centred()
    {
        var cfg = new WidgetConfig { Mode = "floating", SizeType = "percent", Percent = 50, Margin = 10 };

        var box = WindowPlacement.Compute(cfg, Work, scale: 1.0);

        Assert.Equal(new WindowPlacement.Box(400, 207, 800, 414), box);
    }

    [Fact]
    public void An_anchor_places_a_fixed_size_window()
    {
        var cfg = new WidgetConfig
        {
            Mode = "floating",
            SizeType = "fixed",
            Anchor = "bottomright",
            Width = 400,
            Height = 300,
            Margin = 0,
        };

        var box = WindowPlacement.Compute(cfg, Work, scale: 1.0);

        Assert.Equal(new WindowPlacement.Box(1200, 528, 400, 300), box);
    }

    [Fact]
    public void Offsets_slide_the_window_and_the_edges_catch_it()
    {
        var cfg = new WidgetConfig
        {
            Mode = "floating",
            SizeType = "fixed",
            Anchor = "topleft",
            Width = 400,
            Height = 300,
            Margin = 0,
            OffsetX = -80,
            OffsetY = -50,
        };

        var box = WindowPlacement.Compute(cfg, Work, scale: 1.0);

        // Asked to go off the top left, it stops at the edge instead of becoming unreachable.
        Assert.Equal(0, box.X);
        Assert.Equal(0, box.Y);
    }

    [Fact]
    public void An_edge_anchor_keeps_the_configured_gap_from_the_edge()
    {
        var cfg = new WidgetConfig
        {
            Mode = "floating",
            SizeType = "fixed",
            Anchor = "topleft",
            Width = 400,
            Height = 300,
            Margin = 10,
        };

        var box = WindowPlacement.Compute(cfg, Work, scale: 1.0);

        Assert.Equal(new WindowPlacement.Box(10, 10, 400, 300), box);
    }

    [Fact]
    public void A_centred_window_is_not_pushed_away_by_the_margin()
    {
        // Legacy: centring already keeps at least the margin, so adding it would move the
        // window the owner has today.
        var cfg = new WidgetConfig
        {
            Mode = "floating",
            SizeType = "fixed",
            Anchor = "center",
            Width = 400,
            Height = 300,
            Margin = 10,
        };

        var box = WindowPlacement.Compute(cfg, Work, scale: 1.0);

        Assert.Equal(new WindowPlacement.Box(600, 264, 400, 300), box);
    }

    [Fact]
    public void A_keep_clear_zone_is_trimmed_not_covered()
    {
        var cfg = new WidgetConfig { Mode = "wallpaper", Margin = 0 };
        cfg.KeepClear.Add(new KeepClearZone { X = 0, Y = 700, W = 1600, H = 128 });

        var box = WindowPlacement.Compute(cfg, Work, scale: 1.0);

        Assert.Equal(700, box.Bottom);
        Assert.Equal(1600, box.W);
        Assert.True(box.Y < 700);
    }

    [Fact]
    public void A_keep_clear_zone_trims_the_cheapest_side()
    {
        var cfg = new WidgetConfig { Mode = "floating", SizeType = "fixed", Width = 800, Height = 600, Margin = 0, Anchor = "topleft" };
        cfg.KeepClear.Add(new KeepClearZone { X = 700, Y = 0, W = 900, H = 828 });   // right-hand strip

        var box = WindowPlacement.Compute(cfg, Work, scale: 1.0);

        // Losing 100 px off the right beats losing the whole window.
        Assert.Equal(700, box.Right);
        Assert.Equal(600, box.H);
    }

    [Fact]
    public void A_zone_that_cannot_be_satisfied_leaves_the_window_alone()
    {
        var cfg = new WidgetConfig { Mode = "floating", SizeType = "fixed", Width = 400, Height = 300, Margin = 0 };
        cfg.KeepClear.Add(new KeepClearZone { X = 0, Y = 0, W = 1600, H = 828 });

        var box = WindowPlacement.Compute(cfg, Work, scale: 1.0);

        // A panel that disappears is worse than one that touches a zone.
        Assert.Equal(400, box.W);
        Assert.Equal(300, box.H);
    }

    [Fact]
    public void A_dock_bar_takes_the_edge_it_is_asked_for()
    {
        var cfg = new WidgetConfig { Mode = "dock", Edge = "bottom", BarThickness = 72, Margin = 8 };

        var box = WindowPlacement.Compute(cfg, Work, scale: 1.0);

        Assert.Equal(72, box.H);
        Assert.Equal(748, box.Y);          // 828 - 8 - 72, inside the work area
        Assert.Equal(1584, box.W);         // 1600 - 2 * 8
        Assert.Equal(8, box.X);
    }

    [Fact]
    public void A_vertical_dock_bar_runs_down_the_side()
    {
        var cfg = new WidgetConfig { Mode = "dock", Edge = "left", BarThickness = 90, Margin = 0 };

        var box = WindowPlacement.Compute(cfg, Work, scale: 1.0);

        Assert.Equal(90, box.W);
        Assert.Equal(828, box.H);          // full height of the area, minus the gap
        Assert.Equal(0, box.X);
    }

    [Fact]
    public void The_island_is_a_small_pill_that_opens_into_a_percentage_of_the_area()
    {
        var cfg = new WidgetConfig { Mode = "island", Edge = "top", Margin = 8, PillWidth = 260, PillHeight = 44, IslandExpandPercent = 70 };

        var pill = WindowPlacement.Compute(cfg, Work, scale: 1.0, islandExpanded: false);
        Assert.Equal(260, pill.W);
        Assert.Equal(44, pill.H);
        Assert.Equal(8, pill.Y);
        Assert.Equal((1600 - 260) / 2, pill.X);   // centred along the edge

        var open = WindowPlacement.Compute(cfg, Work, scale: 1.0, islandExpanded: true);
        Assert.Equal(1120, open.W);               // 70% of 1600
        Assert.True(open.H > pill.H);
        Assert.True(open.Right <= 1600);
    }

    [Fact]
    public void A_remembered_window_rect_wins_over_the_anchor()
    {
        var cfg = new WidgetConfig { Mode = "floating", SizeType = "fixed", Width = 400, Height = 300, Anchor = "center" };
        cfg.FloatingRects["monitor-1"] = new SavedRect { X = 100, Y = 120, W = 500, H = 360 };

        var box = WindowPlacement.Compute(cfg, Work, scale: 1.0, remembered: cfg.FloatingRects["monitor-1"].ToBox());

        Assert.Equal(new WindowPlacement.Box(100, 120, 500, 360), box);
    }

    [Fact]
    public void Sizes_are_converted_from_dips_to_pixels_at_the_monitor_scale()
    {
        var cfg = new WidgetConfig { Mode = "floating", SizeType = "fixed", Width = 800, Height = 600, Margin = 0, Anchor = "topleft" };

        var box = WindowPlacement.Compute(cfg, new WindowPlacement.Area(0, 0, 2400, 1242), scale: 1.5);

        Assert.Equal(1200, box.W);
        Assert.Equal(900, box.H);
    }

    [Fact]
    public void An_impossible_scale_falls_back_to_one_rather_than_dividing_by_zero()
    {
        var cfg = new WidgetConfig { Mode = "floating", SizeType = "fixed", Width = 800, Height = 600, Margin = 0, Anchor = "topleft" };

        var box = WindowPlacement.Compute(cfg, Work, scale: 0);

        Assert.Equal(800, box.W);
        Assert.Equal(600, box.H);
    }
}
