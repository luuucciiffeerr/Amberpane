using System.Windows.Media;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The panel's surface look is a pure function of (mode, colours), so the picture can be
/// asserted instead of eyeballed on one monitor. A bad settings file must still produce a
/// paint, never a blank panel.
/// </summary>
public class AppearanceLookTests
{
    private static readonly Color Bg = Color.FromRgb(0x0B, 0x12, 0x0A);
    private static readonly Color Accent = Color.FromRgb(0x83, 0xDB, 0x72);

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("nonsense")]
    [InlineData("WASH")]
    public void Anything_unrecognised_falls_back_to_the_shipped_wash(string? raw)
    {
        Assert.Equal(PanelBackground.Wash, PanelBackground.Normalise(raw));
    }

    [Theory]
    [InlineData("flat")]
    [InlineData("FLAT")]
    [InlineData(" Flat ")]
    public void Flat_is_recognised_however_it_is_written(string raw)
    {
        Assert.Equal(PanelBackground.Flat, PanelBackground.Normalise(raw));
    }

    [Fact]
    public void Flat_is_one_plain_colour()
    {
        var brush = Assert.IsType<SolidColorBrush>(PanelBackground.Build(PanelBackground.Flat, Bg, Accent, light: false));
        Assert.Equal(Bg, brush.Color);
    }

    [Fact]
    public void Both_gradients_are_real_gradients()
    {
        Assert.IsType<LinearGradientBrush>(PanelBackground.Build(PanelBackground.Wash, Bg, Accent, false));
        Assert.IsType<LinearGradientBrush>(PanelBackground.Build(PanelBackground.Deep, Bg, Accent, false));
    }

    [Fact]
    public void Deep_keeps_the_light_theme_from_turning_grey()
    {
        // The dark theme can afford a deep shade at the top edge; a near-white panel cannot,
        // so the same stop has to be much closer to the background colour.
        var dark = (LinearGradientBrush)PanelBackground.Build(PanelBackground.Deep, Bg, Accent, light: false);
        var light = (LinearGradientBrush)PanelBackground.Build(PanelBackground.Deep, Bg, Accent, light: true);
        Assert.True(ColourDistance(dark.GradientStops[0].Color, Bg) > ColourDistance(light.GradientStops[0].Color, Bg));
    }

    [Fact]
    public void Every_mode_produces_a_brush_and_never_a_null()
    {
        foreach (var mode in new[] { null, "", "wash", "flat", "deep", "anything" })
        {
            var brush = PanelBackground.Build(mode, Bg, Accent, false);
            Assert.NotNull(brush);
        }
    }

    [Theory]
    [InlineData(0, 6)]
    [InlineData(-4, 6)]
    [InlineData(14, 14)]
    [InlineData(19, 19)]
    [InlineData(100, 20)]
    public void The_card_radius_stays_between_six_and_twenty(double raw, double expected)
    {
        var prefs = new AppearancePrefs { CardRadius = raw };
        Assert.Equal(expected, prefs.EffectiveCardRadius);
    }

    [Theory]
    [InlineData("flat", "flat")]
    [InlineData("DEEP", "deep")]
    [InlineData("", "wash")]
    public void The_background_setting_normalises_the_same_way_the_paint_does(string raw, string expected)
    {
        var prefs = new AppearancePrefs { Background = raw };
        Assert.Equal(expected, prefs.EffectiveBackground);
    }

    [Fact]
    public void A_blend_stays_inside_the_two_colours()
    {
        var mid = PanelBackground.Mix(Colors.Black, Colors.White, 0.5);
        Assert.Equal(Color.FromRgb(128, 128, 128), mid);
        Assert.Equal(Colors.Black, PanelBackground.Mix(Colors.Black, Colors.White, -1));
        Assert.Equal(Colors.White, PanelBackground.Mix(Colors.Black, Colors.White, 2));
    }

    private static int ColourDistance(Color a, Color b) =>
        System.Math.Abs(a.R - b.R) + System.Math.Abs(a.G - b.G) + System.Math.Abs(a.B - b.B);
}
