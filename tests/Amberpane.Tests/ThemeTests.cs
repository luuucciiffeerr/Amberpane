using System;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The theme choice, and the palette it produces. The contrast assertions are the point of
/// this file: a light theme that looks different but leaves grey-on-white text is a theme
/// that reads as broken, so both ramps are held to the same accessibility bar.
/// </summary>
public class ThemeTests
{
    private static double ContrastOf(double hue, Theme.Ramp ramp, bool text)
    {
        var card = Hsl.FromHsl(hue, ramp.CardS, ramp.CardL);
        var ink = text
            ? Hsl.FromHsl(hue, ramp.TextS, ramp.TextL)
            : Hsl.FromHsl(hue, ramp.DimS, ramp.DimL);
        return Hsl.Contrast(ink, card);
    }

    [Theory]
    [InlineData("light", true)]
    [InlineData("LIGHT", true)]
    [InlineData(" light ", true)]
    [InlineData("dark", false)]
    public void A_choice_is_spelled_the_way_the_settings_file_expects(string choice, bool light)
    {
        Assert.Equal(light, Theme.IsLight(choice));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("auto")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_unrecognised_follows_the_desktop(string? choice)
    {
        // Not "false": a machine with a light Windows theme is a light panel for an
        // unrecognised value, which is the whole point of "system". Asserting a fixed
        // false here made the suite pass on a dark desktop and fail on a light one -
        // which is exactly what a hosted CI runner is.
        Assert.Equal(Theme.System, Theme.Normalise(choice));
        Assert.Equal(Theme.SystemPrefersLight(), Theme.IsLight(choice));
    }

    [Fact]
    public void System_follows_windows()
    {
        // Whatever this machine is set to, "system" must agree with the registry read.
        Assert.Equal(Theme.SystemPrefersLight(), Theme.IsLight("system"));
        Assert.Equal(Theme.System, Theme.Normalise("system"));
    }

    [Theory]
    [InlineData("dark", "dark")]
    [InlineData("light", "light")]
    [InlineData(null, "system")]
    [InlineData("", "system")]
    [InlineData("auto", "system")]
    public void Anything_else_means_follow_the_desktop(string? stored, string expected) =>
        Assert.Equal(expected, Theme.Normalise(stored));

    [Theory]
    [InlineData(0)]      // red
    [InlineData(108)]    // the owner's green
    [InlineData(228)]    // the owner's blue
    [InlineData(300)]    // violet
    public void Body_text_is_readable_on_a_card_in_both_themes(double hue)
    {
        // WCAG AA for normal text is 4.5; the panel's own text aims higher because it is
        // small and sitting on a translucent card.
        Assert.True(ContrastOf(hue, Theme.DarkRamp, text: true) >= 7,
            $"dark body text at hue {hue}: {ContrastOf(hue, Theme.DarkRamp, true):0.0}");
        Assert.True(ContrastOf(hue, Theme.LightRamp, text: true) >= 7,
            $"light body text at hue {hue}: {ContrastOf(hue, Theme.LightRamp, true):0.0}");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(108)]
    [InlineData(228)]
    [InlineData(300)]
    public void Secondary_text_clears_AAA_in_both_themes(double hue)
    {
        // Secondary ink (labels, units, captions) used to sit just over AA; it now has to
        // read as easily as body text over the pale aurora backdrop, so it clears 7:1 too.
        Assert.True(ContrastOf(hue, Theme.DarkRamp, text: false) >= 7,
            $"dark secondary text at hue {hue}: {ContrastOf(hue, Theme.DarkRamp, false):0.0}");
        Assert.True(ContrastOf(hue, Theme.LightRamp, text: false) >= 7,
            $"light secondary text at hue {hue}: {ContrastOf(hue, Theme.LightRamp, false):0.0}");
    }

    [Fact]
    public void A_light_surface_is_actually_light_and_a_dark_one_actually_dark()
    {
        var lightCard = Hsl.FromHsl(108, Theme.LightRamp.CardS, Theme.LightRamp.CardL);
        var darkCard = Hsl.FromHsl(108, Theme.DarkRamp.CardS, Theme.DarkRamp.CardL);
        Assert.True(Hsl.Luminance(lightCard) > 0.8);
        Assert.True(Hsl.Luminance(darkCard) < 0.05);
    }
}
