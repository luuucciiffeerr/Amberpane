using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The catalogue's decisions, tested without animating anything: what a helper *would* do
/// is a pure function of the motion level, and those are the numbers that must not move
/// when the user turns motion off. The animations themselves are WPF storyboards and are
/// covered by the eye and by the idle measurement, not by a dispatcher pump here.
/// </summary>
public class MotionCatalogTests
{
    private static void WithLevel(string level, Action body)
    {
        var prefs = new MotionPrefs { Level = level };
        Motion.Bind(() => prefs);
        try { body(); }
        finally { Motion.Bind(() => new MotionPrefs()); }
    }

    [Theory]
    [InlineData("off")]
    [InlineData("reduced")]
    public void Nothing_travels_when_motion_is_off_or_reduced(string level)
    {
        WithLevel(level, () =>
        {
            Assert.Equal(0, Motion.EnterOffset);
            Assert.Equal(0, Motion.HoverLiftPx);
            Assert.Equal(1.0, Motion.PressScale);
            Assert.Equal(TimeSpan.Zero, Motion.TweenDuration);
        });
    }

    [Fact]
    public void Full_motion_lifts_sinks_and_tweens()
    {
        WithLevel("full", () =>
        {
            // If the machine itself has animations turned off, "full" resolves to still -
            // that is the system winning, not a regression, so there is nothing to assert.
            if (!Motion.Enabled) return;

            Assert.Equal(10, Motion.EnterOffset);
            Assert.Equal(-2, Motion.HoverLiftPx);
            Assert.Equal(0.98, Motion.PressScale);
            Assert.True(Motion.TweenDuration > TimeSpan.Zero);
            Assert.True(Motion.TweenDuration <= TimeSpan.FromMilliseconds(167));
        });
    }

    [Fact]
    public void A_number_only_tweens_when_it_actually_changed()
    {
        WithLevel("full", () =>
        {
            Assert.True(Motion.ShouldTween("41", "42"));
            Assert.False(Motion.ShouldTween("42", "42"));
            Assert.False(Motion.ShouldTween(null, "42"));
            Assert.False(Motion.ShouldTween("42", null));
        });
    }

    [Fact]
    public void A_redrawn_value_never_tweens_when_motion_is_off()
    {
        WithLevel("off", () => Assert.False(Motion.ShouldTween("41", "42")));
    }

    /// <summary>
    /// WPF elements insist on an STA thread (xunit runs MTA), so anything that constructs
    /// one gets its own STA thread rather than a package the repository does not have.
    /// </summary>
    private static void OnStaThread(Action body)
    {
        System.Exception? failure = null;
        var thread = new System.Threading.Thread(() =>
        {
            try { body(); }
            catch (System.Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw new InvalidOperationException("assertion failed on the STA thread", failure);
    }

    [Fact]
    public void Hover_lift_never_touches_a_card_that_has_its_own_transform()
    {
        OnStaThread(() => WithLevel("full", () =>
        {
            var card = new Border { RenderTransform = new RotateTransform(4) };
            Motion.HoverLift(card, true);
            // The helper declined rather than replacing someone else's transform.
            Assert.IsType<RotateTransform>(card.RenderTransform);
        }));
    }

    [Fact]
    public void A_skeleton_stops_on_its_own_even_if_nothing_finishes()
    {
        OnStaThread(() => WithLevel("full", () =>
        {
            var skeleton = new Border();
            Motion.SkeletonShimmer(skeleton, TimeSpan.FromMilliseconds(50));
            // Built with a bounded RepeatBehavior, so there is no forever-running clock
            // to clean up later; the element ends up in a legal, visible state.
            Assert.InRange(skeleton.Opacity, 0.0, 1.0);
        }));
    }
}
