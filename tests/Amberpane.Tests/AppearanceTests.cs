using System;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The surface-level look settings. Both rules here exist to protect the panel from a
/// hand-edited preferences file: an opacity that makes the text unreadable, and a font name
/// that would throw somewhere deep in the first layout pass.
/// </summary>
public class AppearanceTests
{
    [Theory]
    [InlineData(1.0, 1.0)]
    [InlineData(0.8, 0.8)]
    [InlineData(0.4, 0.55)]      // below the readability floor
    [InlineData(-1, 0.55)]
    [InlineData(2, 1.0)]         // above 1 would be a window that is not there
    public void Content_opacity_is_clamped_to_what_can_still_be_read(double stored, double effective)
    {
        var prefs = new AppearancePrefs { ContentOpacity = stored };
        Assert.Equal(effective, prefs.EffectiveContentOpacity, 3);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData("Consolas", "Consolas")]
    [InlineData("  Comic Sans MS  ", "Comic Sans MS")]
    public void A_font_name_is_trimmed_and_blank_means_the_shipped_stack(string? stored, string expected)
    {
        Assert.Equal(expected, AppearancePrefs.NormaliseFont(stored));
    }

    [Fact]
    public void The_shipped_defaults_change_nothing_about_the_panel()
    {
        var prefs = new AppearancePrefs();
        Assert.Equal(1.0, prefs.EffectiveContentOpacity);
        Assert.Equal("", AppearancePrefs.NormaliseFont(prefs.FontFamily));
        Assert.True(prefs.TabularNumbers);
    }

    [Fact]
    public void An_unusable_font_name_does_not_throw_where_it_is_handed_over()
    {
        // MainWindow catches this; the point is that the value itself is carried through
        // rather than rejected here, so the setting survives a typo.
        Assert.Equal("no such font!!", AppearancePrefs.NormaliseFont("no such font!!"));
        _ = new System.Windows.Media.FontFamily("no such font!!");
    }
}
