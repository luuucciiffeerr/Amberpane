using Xunit;

namespace Amberpane.Tests;

/// <summary>What "move" means under each level, without a window to watch.</summary>
public class MotionGateTests
{
    [Fact]
    public void Follow_windows_does_what_windows_says()
    {
        Assert.True(MotionGate.Resolve(MotionGate.FollowWindows, windowsAnimations: true).Animate);
        Assert.False(MotionGate.Resolve(MotionGate.FollowWindows, windowsAnimations: false).Animate);
    }

    [Fact]
    public void Off_is_off_even_when_windows_allows_animation()
    {
        var decision = MotionGate.Resolve(MotionGate.Off, windowsAnimations: true);
        Assert.False(decision.Animate);
    }

    [Fact]
    public void Full_animates_even_when_windows_does_not()
    {
        // The user asked for it explicitly; the system default only applies to "follow".
        var decision = MotionGate.Resolve(MotionGate.Full, windowsAnimations: false);
        Assert.True(decision.Animate);
        Assert.False(decision.Reduced);
    }

    [Fact]
    public void Reduced_keeps_the_fade_and_drops_the_movement()
    {
        var decision = MotionGate.Resolve(MotionGate.Reduced, windowsAnimations: true);
        Assert.True(decision.Animate);
        Assert.True(decision.Reduced);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nonsense")]
    public void An_unreadable_level_falls_back_to_following_windows(string? level)
    {
        Assert.Equal(
            MotionGate.Resolve(MotionGate.FollowWindows, true),
            MotionGate.Resolve(level, true));
    }

    [Theory]
    [InlineData(0.1, 0.5)]
    [InlineData(1, 1)]
    [InlineData(9, 2)]
    public void Speed_is_clamped_to_a_sane_band(double configured, double expected) =>
        Assert.Equal(expected, MotionGate.Speed(configured));

    [Fact]
    public void Speed_scales_a_duration()
    {
        // Double speed means half the time.
        Assert.Equal(90, MotionGate.Scale(TimeSpan.FromMilliseconds(180), 2).TotalMilliseconds, 3);
        Assert.Equal(360, MotionGate.Scale(TimeSpan.FromMilliseconds(180), 0.5).TotalMilliseconds, 3);
    }
}
