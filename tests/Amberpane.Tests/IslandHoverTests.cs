using Xunit;

namespace Amberpane.Tests;

/// <summary>The island's open/close rule, without a window to open or close.</summary>
public class IslandHoverTests
{
    [Fact]
    public void A_passing_pointer_does_not_open_the_island()
    {
        var hover = new IslandHover();

        // Two observations totalling less than the enter delay: nothing happens.
        Assert.Equal(IslandHover.Action.None, hover.Tick(inside: true, 120));
        Assert.Equal(IslandHover.Action.None, hover.Tick(inside: true, 120));
        Assert.False(hover.Expanded);
    }

    [Fact]
    public void A_deliberate_hover_opens_it()
    {
        var hover = new IslandHover();

        Assert.Equal(IslandHover.Action.None, hover.Tick(inside: true, 200));
        Assert.Equal(IslandHover.Action.Expand, hover.Tick(inside: true, 100));
        Assert.True(hover.Expanded);
    }

    [Fact]
    public void Leaving_before_the_delay_forgets_the_hover()
    {
        var hover = new IslandHover();

        hover.Tick(inside: true, 200);
        hover.Tick(inside: false, 50);          // pointer gone before 250 ms
        Assert.Equal(IslandHover.Action.None, hover.Tick(inside: true, 200));
        Assert.False(hover.Expanded);           // the clock restarted, it did not remember
    }

    [Fact]
    public void A_pointer_that_returns_within_the_band_does_not_close_it()
    {
        var hover = new IslandHover();
        hover.Tick(inside: true, 300);
        Assert.True(hover.Expanded);

        // Flicker at the boundary: out, back, out, back - all inside the leave delay.
        hover.Tick(inside: false, 200);
        hover.Tick(inside: true, 200);
        hover.Tick(inside: false, 200);
        Assert.True(hover.Expanded);
        Assert.Equal(IslandHover.Action.None, hover.Tick(inside: true, 200));
    }

    [Fact]
    public void A_real_departure_closes_it_after_the_leave_delay()
    {
        var hover = new IslandHover();
        hover.Tick(inside: true, 300);
        Assert.True(hover.Expanded);

        Assert.Equal(IslandHover.Action.None, hover.Tick(inside: false, 300));
        Assert.Equal(IslandHover.Action.Collapse, hover.Tick(inside: false, 400));
        Assert.False(hover.Expanded);
    }

    [Fact]
    public void A_pin_survives_the_pointer_leaving()
    {
        var hover = new IslandHover();

        Assert.Equal(IslandHover.Action.Expand, hover.TogglePin());
        Assert.True(hover.Pinned);

        // Long after any leave delay: still open, because the user asked for it.
        for (int i = 0; i < 10; i++) Assert.Equal(IslandHover.Action.None, hover.Tick(inside: false, 500));
        Assert.True(hover.Expanded);
    }

    [Fact]
    public void Unpinning_closes_it_at_once()
    {
        var hover = new IslandHover();
        hover.TogglePin();

        Assert.Equal(IslandHover.Action.Collapse, hover.TogglePin());
        Assert.False(hover.Expanded);
        Assert.False(hover.Pinned);
    }

    [Fact]
    public void Escape_closes_a_pinned_island()
    {
        var hover = new IslandHover();
        hover.TogglePin();

        Assert.Equal(IslandHover.Action.Collapse, hover.Collapse());
        Assert.False(hover.Expanded);
        Assert.False(hover.Pinned);
    }

    [Fact]
    public void Reset_forgets_everything_when_the_mode_changes()
    {
        var hover = new IslandHover();
        hover.TogglePin();
        hover.Reset();

        Assert.False(hover.Expanded);
        Assert.False(hover.Pinned);
        Assert.Equal(IslandHover.Action.None, hover.Tick(inside: false, 1000));
    }
}
