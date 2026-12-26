using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The layout engine moves live controls between the Classic grid and a canvas preset.
/// Going back to Classic must put every control where it was, in the same order, or a
/// preset switch would silently reorder the panel.
/// </summary>
public class LayoutEngineTests
{
    private static void OnSta(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "STA thread did not finish");
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }

    /// <summary>An engine bound to two live cards inside a two-cell grid.</summary>
    private static (LayoutEngine Engine, Grid Grid, Border Cpu, Border Ram, Canvas Canvas, Viewbox View)
        MakeTwoCardPanel()
    {
        var grid = new Grid();
        var cpu = new Border { Name = "cardCpu" };
        var ram = new Border { Name = "cardRam" };
        grid.Children.Add(cpu);
        grid.Children.Add(ram);

        var canvas = new Canvas { Width = 1600, Height = 828 };
        var view = new Viewbox { Child = canvas };

        var engine = new LayoutEngine();
        engine.Initialize(name => name switch
        {
            "cardCpu" => cpu,
            "cardRam" => ram,
            _ => null,
        }, canvas, view);

        return (engine, grid, cpu, ram, canvas, view);
    }

    [Fact]
    public void Switching_back_to_classic_restores_parent_and_order()
    {
        OnSta(() =>
        {
            var (engine, grid, cpu, ram, canvas, view) = MakeTwoCardPanel();

            var prefs = new LayoutPrefs { Preset = LayoutPresets.Compact };
            engine.Apply(prefs);

            Assert.Same(canvas, cpu.Parent);
            Assert.Same(canvas, ram.Parent);
            Assert.Equal(Visibility.Visible, view.Visibility);
            // The engine is reading the preset table, not guessing: the card lands on
            // Compact's own rectangle for pc-cpu.
            var expected = LayoutPresets.Find(LayoutPresets.Compact)!.Rects["pc-cpu"];
            Assert.Equal(expected.X, Canvas.GetLeft(cpu));
            Assert.Equal(expected.Y, Canvas.GetTop(cpu));
            Assert.Equal(expected.W, cpu.Width);

            prefs.Preset = LayoutPresets.Classic;
            engine.Apply(prefs);

            Assert.Same(grid, cpu.Parent);
            Assert.Same(grid, ram.Parent);
            Assert.Equal(0, grid.Children.IndexOf(cpu));
            Assert.Equal(1, grid.Children.IndexOf(ram));
            Assert.Equal(Visibility.Collapsed, view.Visibility);
        });
    }

    [Fact]
    public void A_widget_turned_off_is_hidden_in_every_preset()
    {
        OnSta(() =>
        {
            var grid = new Grid();
            var cpu = new Border { Name = "cardCpu" };
            grid.Children.Add(cpu);
            var canvas = new Canvas();
            var view = new Viewbox { Child = canvas };

            var engine = new LayoutEngine();
            engine.Initialize(name => name == "cardCpu" ? cpu : null, canvas, view);

            foreach (var preset in new[] { LayoutPresets.Classic, LayoutPresets.Compact, LayoutPresets.Strip })
            {
                var prefs = new LayoutPrefs { Preset = preset };
                prefs.SetEdit(preset, "pc-cpu", new WidgetPlacement { W = 129, H = 122, Enabled = false });
                engine.Apply(prefs);
                Assert.Equal(Visibility.Collapsed, cpu.Visibility);

                prefs.SetEdit(preset, "pc-cpu", new WidgetPlacement { W = 129, H = 122, Enabled = true });
                engine.Apply(prefs);
                Assert.Equal(Visibility.Visible, cpu.Visibility);
            }
        });
    }

    [Fact]
    public void The_strip_preset_ships_the_bar_row_only()
    {
        var strip = LayoutPresets.Find(LayoutPresets.Strip);
        Assert.NotNull(strip);

        var inBar = WidgetCatalog.All
            .Where(w => strip!.Rects[w.Descriptor.Id].Y <= 40 && strip.Rects[w.Descriptor.Id].H >= 140)
            .Select(w => w.Descriptor.Id)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(new[] { "clock-calendar", "pc-cpu", "pc-disk", "pc-gpu", "pc-net", "pc-ram", "pc-temps", "phone-primary" },
            inBar);
        Assert.False(strip!.IsShownByDefault("notifications"));
        Assert.False(strip.IsShownByDefault("pinned-apps"));
        Assert.True(strip.IsShownByDefault("pc-cpu"));
    }

    [Fact]
    public void Every_preset_places_every_catalog_widget()
    {
        foreach (var preset in LayoutPresets.All)
            foreach (var widget in WidgetCatalog.All)
                Assert.True(preset.Rects.ContainsKey(widget.Descriptor.Id),
                    preset.Id + " is missing " + widget.Descriptor.Id);
    }

    [Fact]
    public void No_preset_shrinks_a_widget_below_its_minimum()
    {
        foreach (var preset in LayoutPresets.All)
            foreach (var widget in WidgetCatalog.All)
            {
                var rect = preset.Rects[widget.Descriptor.Id];
                Assert.True(rect.W >= widget.Descriptor.MinSize.Width - 0.01,
                    $"{preset.Id}/{widget.Descriptor.Id} width {rect.W} < min {widget.Descriptor.MinSize.Width}");
                Assert.True(rect.H >= widget.Descriptor.MinSize.Height - 0.01,
                    $"{preset.Id}/{widget.Descriptor.Id} height {rect.H} < min {widget.Descriptor.MinSize.Height}");
            }
    }

    // Classic is exempt only from this one: it is the original grid, and the engine never
    // assigns a rectangle to it. The canvas presets must keep every card on the surface.
    [Fact]
    public void No_canvas_preset_card_reaches_past_the_canvas()
    {
        foreach (var preset in LayoutPresets.All.Where(p => p.UsesCanvas))
            foreach (var widget in WidgetCatalog.All)
            {
                var rect = preset.Rects[widget.Descriptor.Id];
                Assert.True(rect.X >= 0 && rect.Y >= 0,
                    $"{preset.Id}/{widget.Descriptor.Id} starts off-canvas at {rect.X},{rect.Y}");
                Assert.True(rect.X + rect.W <= 1600.01,
                    $"{preset.Id}/{widget.Descriptor.Id} ends at x {rect.X + rect.W} past 1600");
                Assert.True(rect.Y + rect.H <= 828.01,
                    $"{preset.Id}/{widget.Descriptor.Id} ends at y {rect.Y + rect.H} past 828");
            }
    }

    [Fact]
    public void Compact_starts_below_the_header_and_leaves_air_at_the_bottom()
    {
        // 42 is the header line plus its 2 px guard (see CanvasClearance); 816 leaves 12 px
        // of clear air above the 828 canvas edge. Starting higher (or ending lower) is what
        // made the runtime clearance shift push the bottom cards flush to the window edge.
        var rects = LayoutPresets.Find(LayoutPresets.Compact)!.Rects;
        foreach (var widget in WidgetCatalog.All)
        {
            var r = rects[widget.Descriptor.Id];
            Assert.True(r.Y >= 42, $"compact/{widget.Descriptor.Id} starts at y {r.Y}, under the header line");
            Assert.True(r.Y + r.H <= 816.01,
                $"compact/{widget.Descriptor.Id} ends at {r.Y + r.H}; needs 12 px of bottom air");
        }
    }

    [Fact]
    public void Compact_cards_do_not_overlap()
    {
        var rects = LayoutPresets.Find(LayoutPresets.Compact)!.Rects.ToList();
        for (int i = 0; i < rects.Count; i++)
            for (int j = i + 1; j < rects.Count; j++)
            {
                var a = rects[i].Value;
                var b = rects[j].Value;
                bool overlap = a.X < b.X + b.W - 0.01 && b.X < a.X + a.W - 0.01 &&
                               a.Y < b.Y + b.H - 0.01 && b.Y < a.Y + a.H - 0.01;
                Assert.False(overlap, $"compact cards overlap: {rects[i].Key} and {rects[j].Key}");
            }
    }

    [Fact]
    public void Edits_are_kept_per_preset_so_switching_does_not_lose_them()
    {
        var prefs = new LayoutPrefs { Preset = LayoutPresets.Compact };
        var cpu = WidgetCatalog.All.First(w => w.Descriptor.Id == "pc-cpu");
        var shipped = prefs.PlacementFor(cpu);

        prefs.SetEdit(LayoutPresets.Compact, "pc-cpu",
            new WidgetPlacement { X = 1, Y = 2, W = shipped.W, H = shipped.H });

        // Compact is edited.
        Assert.Equal(1, prefs.PlacementFor(cpu).X);

        // Classic still ships its own rectangle: the edit did not leak.
        prefs.Preset = LayoutPresets.Classic;
        Assert.Equal(454, prefs.PlacementFor(cpu).X);

        // And coming back finds the edit again.
        prefs.Preset = LayoutPresets.Compact;
        Assert.Equal(1, prefs.PlacementFor(cpu).X);

        // Reset clears only that preset.
        prefs.ClearEdits(LayoutPresets.Compact);
        Assert.Equal(shipped.X, prefs.PlacementFor(cpu).X);
    }

    [Fact]
    public void A_grid_margin_is_dropped_on_the_canvas_and_restored_after()
    {
        OnSta(() =>
        {
            // notifCard, cardInfo and cardPins carry Margin="0,12,0,12" in the grid. A canvas
            // adds that margin to the position, so leaving it in place lands the card 12 low.
            var grid = new Grid();
            var notif = new Border { Name = "notifCard", Margin = new Thickness(0, 12, 0, 12) };
            grid.Children.Add(notif);

            var canvas = new Canvas();
            var view = new Viewbox { Child = canvas };
            var engine = new LayoutEngine();
            engine.Initialize(name => name == "notifCard" ? notif : null, canvas, view);

            var prefs = new LayoutPrefs { Preset = LayoutPresets.Compact };
            engine.Apply(prefs);

            Assert.Equal(new Thickness(0), notif.Margin);
            Assert.Equal(LayoutPresets.Find(LayoutPresets.Compact)!.Rects["notifications"].Y,
                Canvas.GetTop(notif));

            prefs.Preset = LayoutPresets.Classic;
            engine.Apply(prefs);

            Assert.Equal(new Thickness(0, 12, 0, 12), notif.Margin);
            Assert.Same(grid, notif.Parent);
        });
    }

    [Fact]
    public void Classic_never_touches_the_canvas()
    {
        OnSta(() =>
        {
            var (engine, _, cpu, ram, canvas, view) = MakeTwoCardPanel();
            engine.Apply(new LayoutPrefs { Preset = LayoutPresets.Classic });

            Assert.False(engine.IsCanvasMode);
            Assert.Empty(canvas.Children);
            // Never placed on the canvas: the grid keeps its own cells.
            Assert.True(double.IsNaN(Canvas.GetLeft(cpu)));
            Assert.True(double.IsNaN(Canvas.GetLeft(ram)));
            Assert.Equal(Visibility.Collapsed, view.Visibility);
        });
    }
}
