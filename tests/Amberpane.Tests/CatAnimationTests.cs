using System;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The cat's schedule without a window: frame counts have to match the sheet, a blink must
/// not run at walk speed, and the durations the settings promise have to be the durations
/// the code uses.
/// </summary>
public class CatAnimationTests
{
    [Theory]
    [InlineData(CatState.Walk, 4)]
    [InlineData(CatState.Sit, 2)]
    [InlineData(CatState.Sleep, 2)]
    public void Every_state_has_the_frames_the_sheet_has(CatState state, int expected) =>
        Assert.Equal(expected, CatAnimation.Frames(state));

    [Fact]
    public void Walking_advances_every_tick()
    {
        var seen = new System.Collections.Generic.HashSet<int>();
        for (int t = 0; t < 8; t++) seen.Add(CatAnimation.FrameFor(CatState.Walk, t));
        Assert.Equal(4, seen.Count);
    }

    [Fact]
    public void Blinking_and_breathing_take_two_ticks_per_frame()
    {
        // A blink at walk speed would flash four times a second.
        Assert.Equal(CatAnimation.FrameFor(CatState.Sit, 0), CatAnimation.FrameFor(CatState.Sit, 1));
        Assert.NotEqual(CatAnimation.FrameFor(CatState.Sit, 0), CatAnimation.FrameFor(CatState.Sit, 2));
        Assert.Equal(CatAnimation.FrameFor(CatState.Sleep, 2), CatAnimation.FrameFor(CatState.Sleep, 3));
    }

    [Fact]
    public void The_frame_index_never_leaves_the_sheet()
    {
        foreach (var state in new[] { CatState.Walk, CatState.Sit, CatState.Sleep })
            for (int t = -4; t < 64; t++)
                Assert.InRange(CatAnimation.FrameFor(state, t), 0, CatAnimation.Frames(state) - 1);
    }

    [Fact]
    public void An_idle_pause_lasts_between_four_and_twelve_seconds()
    {
        var random = new Random(7);
        for (int i = 0; i < 200; i++)
        {
            int ticks = CatAnimation.SitTicks(random);
            double seconds = ticks * CatAnimation.TickMs / 1000.0;
            Assert.InRange(seconds, 4.0, 12.0);
        }
    }

    [Fact]
    public void A_nap_lasts_longer_than_a_pause()
    {
        var random = new Random(11);
        for (int i = 0; i < 100; i++)
        {
            double nap = CatAnimation.SleepTicks(random) * CatAnimation.TickMs / 1000.0;
            Assert.InRange(nap, 18.0, 60.0);
        }
    }

    [Fact]
    public void A_pause_ends_in_a_walk_unless_it_becomes_a_nap()
    {
        var random = new Random(3);
        int naps = 0;
        for (int i = 0; i < 2000; i++)
            if (CatAnimation.AfterPause(random) == CatState.Sleep) naps++;

        // Rare, but not impossible: the cat should nap sometimes and walk most times.
        Assert.InRange(naps, 20, 300);
        Assert.Equal(CatState.Walk, CatAnimation.AfterSleep());
    }

    [Fact]
    public void A_nap_ends_with_the_cat_walking_again()
    {
        Assert.Equal(CatState.Walk, CatAnimation.AfterSleep());
    }
}
