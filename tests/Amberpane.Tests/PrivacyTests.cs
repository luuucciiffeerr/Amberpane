using System.Linq;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// On-screen privacy has to be decided in one place and behave the same everywhere, so
/// these cover the rules the panel relies on: mask hides content but keeps the line, blur
/// never rewrites the text, and a settings file that says anything at all resolves to one
/// of the three modes instead of to nothing.
/// </summary>
public class PrivacyTests
{
    [Fact]
    public void Off_draws_the_text_exactly_as_it_arrived()
    {
        const string text = "Meet me at the usual place";
        Assert.Equal(text, Privacy.Apply(text, Privacy.Off));
        Assert.Equal(text, Privacy.Apply(text, null));
    }

    [Fact]
    public void Mask_hides_every_visible_character()
    {
        const string text = "password123";
        var masked = Privacy.Apply(text, Privacy.Mask);

        Assert.DoesNotContain("password", masked);
        Assert.DoesNotContain("123", masked);
        Assert.All(masked, c => Assert.True(c == '\u2022' || char.IsWhiteSpace(c)));
    }

    [Fact]
    public void Mask_keeps_the_line_the_same_length()
    {
        // The list must not jump when the setting changes, so the shape survives.
        const string text = "a b\tc";
        var masked = Privacy.Masked(text);

        Assert.Equal(text.Length, masked.Length);
        Assert.Equal(' ', masked[1]);
        Assert.Equal('\t', masked[3]);
    }

    [Fact]
    public void Mask_leaves_empty_and_whitespace_alone()
    {
        Assert.Equal("", Privacy.Masked(""));
        Assert.Equal("   ", Privacy.Masked("   "));
    }

    [Fact]
    public void Mask_reads_the_same_back_for_a_persian_line()
    {
        // RTL text is still text: nothing about the mode depends on the script.
        const string text = "\u0633\u0644\u0627\u0645";
        Assert.Equal("\u2022\u2022\u2022\u2022", Privacy.Masked(text));
    }

    [Theory]
    [InlineData(null, Privacy.Off)]
    [InlineData("", Privacy.Off)]
    [InlineData("secret", Privacy.Off)]
    [InlineData("OFF", Privacy.Off)]
    [InlineData("blur", Privacy.Blur)]
    [InlineData("Blur", Privacy.Blur)]
    [InlineData("MASK", Privacy.Mask)]
    public void Anything_in_the_settings_file_resolves_to_one_of_the_three(string? raw, string expected)
    {
        Assert.Equal(expected, Privacy.Normalise(raw));
    }

    [Fact]
    public void Blur_never_rewrites_the_text()
    {
        // Blur is a render effect; the string handed to the TextBlock stays whole.
        const string text = "Meet me at the usual place";
        Assert.Equal(text, Privacy.Apply(text, Privacy.Blur));
        Assert.True(Privacy.IsBlur(Privacy.Blur));
        Assert.False(Privacy.IsBlur(Privacy.Mask));
        Assert.False(Privacy.IsBlur(Privacy.Off));
    }

    [Fact]
    public void Only_mask_hides_content()
    {
        Assert.True(Privacy.IsMask(Privacy.Mask));
        Assert.False(Privacy.IsMask(Privacy.Blur));
        Assert.False(Privacy.IsMask(Privacy.Off));
        Assert.False(Privacy.IsMask(null));
    }

    [Fact]
    public void The_settings_labels_are_distinct_and_round_trip()
    {
        Assert.Equal(Privacy.Modes.Length, Privacy.Modes.Select(Privacy.Label).Distinct().Count());
        foreach (var mode in Privacy.Modes)
            Assert.Equal(mode, Privacy.Normalise(Privacy.Label(mode)));
    }

    [Fact]
    public void Describe_says_what_the_mode_does()
    {
        Assert.Contains("bullet", Privacy.Describe(Privacy.Mask));
        Assert.Contains("glance", Privacy.Describe(Privacy.Blur));
        Assert.Contains("exactly as it arrives", Privacy.Describe(Privacy.Off));
    }
}
