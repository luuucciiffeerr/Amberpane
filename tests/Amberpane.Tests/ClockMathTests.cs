using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The clock hands. These exist because the first version looked right and, once a minute,
/// swept the second hand a full turn backwards - the owner saw it before any test did.
/// </summary>
public class ClockMathTests
{
    [Fact]
    public void A_hand_advances_by_its_normal_step()
    {
        Assert.Equal(6, ClockMath.Advance(0, 6), 6);
        Assert.Equal(354, ClockMath.Advance(348, 354), 6);
    }

    [Fact]
    public void Crossing_the_turn_is_a_six_degree_step_forward_and_not_a_full_turn_back()
    {
        // The reported bug, exactly: the hand at 59 s (354 degrees) and the next tick at
        // 0 s (0.4 degrees) must move forward 6.4 degrees, not backward 353.6.
        double next = ClockMath.Advance(354, 0.4);
        Assert.Equal(360.4, next, 6);
        Assert.True(next > 354, "a clock hand never runs backwards");
    }

    [Fact]
    public void Running_over_a_minute_never_leaves_the_drawn_angle_behind()
    {
        // One simulated minute of one-second ticks: the same shape the old code got wrong.
        double angle = 0;
        for (int second = 1; second <= 59; second++)
        {
            double raw = second * 6;
            double next = ClockMath.Advance(angle, raw);
            Assert.True(next - angle is > 0 and <= 6.0001,
                $"second {second}: stepped {next - angle} degrees");
            angle = next;
        }

        // And the wrap at the end of that minute is the same small step (6 degrees plus
        // whatever fraction of a second the tick landed on).
        double afterWrap = ClockMath.Advance(angle, 0.4);
        Assert.True(afterWrap - angle is > 6 and < 7, $"wrap stepped {afterWrap - angle}");
    }

    [Fact]
    public void A_long_stall_goes_forward_the_short_way()
    {
        // The timer can miss ticks while the machine sleeps or the panel is hidden. 35 s of
        // missed time is 210 degrees of true travel; the shortest way forward is that, not
        // 150 degrees backwards.
        double next = ClockMath.Advance(0, 210);
        Assert.Equal(210, next, 6);
    }

    [Fact]
    public void A_rebuilt_hand_starts_from_zero_and_still_goes_forward()
    {
        // BuildClock hands out a fresh RotateTransform at 0 while the accumulated angle is
        // kept; the first tick after a rebuild must not animate backwards.
        Assert.Equal(300, ClockMath.Advance(0, 300), 6);
    }

    [Fact]
    public void The_hands_stay_in_step_with_the_wall_clock_angle()
    {
        // Whatever the accumulated value is, the drawn angle is the true one modulo a
        // whole number of turns.
        double angle = 0;
        foreach (double raw in new double[] { 0, 6, 12, 354, 0.4, 6.4, 200, 359, 1 })
        {
            angle = ClockMath.Advance(angle, raw);
            Assert.Equal(raw % 360, angle % 360, 6);
        }
    }
}
