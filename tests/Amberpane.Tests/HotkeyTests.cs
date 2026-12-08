using Xunit;

namespace Amberpane.Tests;

/// <summary>Which hotkeys are legal, and what Windows is asked to register.</summary>
public class HotkeyTests
{
    [Fact]
    public void The_usual_combination_parses()
    {
        Assert.True(Hotkey.TryParse("Ctrl+Alt+A", out uint modifiers, out uint key));
        Assert.Equal(Hotkey.ModControl | Hotkey.ModAlt, modifiers);
        Assert.Equal((uint)'A', key);
    }

    [Fact]
    public void Function_keys_parse()
    {
        Assert.True(Hotkey.TryParse("Ctrl+Shift+F7", out uint modifiers, out uint key));
        Assert.Equal(Hotkey.ModControl | Hotkey.ModShift, modifiers);
        Assert.Equal(0x76u, key);                      // F7
    }

    [Fact]
    public void A_bare_letter_is_not_a_hotkey()
    {
        // Something must be held: a single letter would fire while the user is typing.
        Assert.False(Hotkey.TryParse("A", out _, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ctrl+Alt+")]
    [InlineData("Hyper+A")]
    [InlineData("Ctrl+Alt+Escape2")]
    public void Anything_unreadable_is_refused(string text) =>
        Assert.False(Hotkey.TryParse(text, out _, out _));

    [Fact]
    public void Empty_means_none_rather_than_a_guess()
    {
        Assert.False(Hotkey.TryParse(null, out _, out _));
        Assert.False(Hotkey.TryParse("", out _, out _));
    }

    [Fact]
    public void Describe_says_what_was_registered()
    {
        Assert.Equal("Ctrl+Alt+A", Hotkey.Describe(Hotkey.ModControl | Hotkey.ModAlt, (uint)'A'));
        Assert.Equal("F7", Hotkey.Describe(0, 0x76));
    }
}
