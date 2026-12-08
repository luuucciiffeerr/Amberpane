using System;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// When the panel is allowed to flash. Each rule that keeps it quiet has a test, because
/// "quiet when the moment is wrong" is the whole difference between a cue and a nuisance.
/// </summary>
public class FlashTriggerTests
{
    private static FlashTrigger.Input Base(
        bool primed = true, int arrivals = 1, bool enabled = true, bool dnd = false,
        bool animations = true, bool fullscreen = false, bool networkOff = false,
        TimeSpan? sinceLast = null, double cooldownMs = 1500) =>
        new(primed, arrivals, enabled, dnd, animations, fullscreen, networkOff,
            sinceLast ?? TimeSpan.FromSeconds(30), cooldownMs);

    [Fact]
    public void The_first_poll_is_a_baseline_not_an_event()
    {
        var decision = FlashTrigger.Evaluate(Base(primed: false, arrivals: 12));

        Assert.False(decision.Flash);
        Assert.True(decision.Prime);              // and it arms the next one
    }

    [Fact]
    public void The_second_poll_can_flash()
    {
        var decision = FlashTrigger.Evaluate(Base(primed: true, arrivals: 3));
        Assert.True(decision.Flash);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-4)]
    public void Nothing_arrived_means_no_pulse(int arrivals) =>
        Assert.False(FlashTrigger.Evaluate(Base(arrivals: arrivals)).Flash);

    [Fact]
    public void The_switch_can_turn_it_off() =>
        Assert.False(FlashTrigger.Evaluate(Base(enabled: false)).Flash);

    [Fact]
    public void The_phone_in_do_not_disturb_stays_quiet() =>
        Assert.False(FlashTrigger.Evaluate(Base(dnd: true)).Flash);

    [Fact]
    public void Windows_saying_no_animations_is_obeyed() =>
        Assert.False(FlashTrigger.Evaluate(Base(animations: false)).Flash);

    [Fact]
    public void A_fullscreen_app_is_never_interrupted() =>
        Assert.False(FlashTrigger.Evaluate(Base(fullscreen: true)).Flash);

    [Fact]
    public void No_network_means_nothing_arrived_here() =>
        Assert.False(FlashTrigger.Evaluate(Base(networkOff: true)).Flash);

    [Fact]
    public void A_burst_inside_the_cooldown_is_one_pulse_not_many()
    {
        // Four notifications inside the 1.5 s window: the first flashes, the rest coalesce.
        var first = FlashTrigger.Evaluate(Base(sinceLast: TimeSpan.FromSeconds(30)));
        var next = FlashTrigger.Evaluate(Base(sinceLast: TimeSpan.FromMilliseconds(400)));

        Assert.True(first.Flash);
        Assert.False(next.Flash);
        Assert.Equal("inside the cooldown", next.Reason);
    }

    [Fact]
    public void The_cooldown_ends_and_the_next_one_flashes() =>
        Assert.True(FlashTrigger.Evaluate(Base(sinceLast: TimeSpan.FromMilliseconds(1600))).Flash);

    [Fact]
    public void A_hand_edited_zero_cooldown_cannot_make_it_a_strobe()
    {
        // Clamped to 300 ms: at three per second this is still under the WCAG threshold.
        var inside = FlashTrigger.Evaluate(Base(sinceLast: TimeSpan.FromMilliseconds(200), cooldownMs: 0));
        Assert.False(inside.Flash);

        var outside = FlashTrigger.Evaluate(Base(sinceLast: TimeSpan.FromMilliseconds(350), cooldownMs: 0));
        Assert.True(outside.Flash);
    }
}
