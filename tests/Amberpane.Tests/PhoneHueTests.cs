using System.Collections.Generic;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// Which hue a phone gets: its own entry, else the panel accent, else a stable hash. The
/// order is what lets the owner run blue on the A55 and green on the A21s and switch
/// between them by tapping a card.
/// </summary>
public class PhoneHueTests
{
    private static Dictionary<string, int> Hues(params (string key, int hue)[] entries)
    {
        var map = new Dictionary<string, int>();
        foreach (var (key, hue) in entries) map[key] = hue;
        return map;
    }

    [Fact]
    public void A_phones_own_hue_wins_over_the_accent()
    {
        var hues = Hues(("a21", 108));
        Assert.Equal(108, PhoneHue.Resolve(hues, "a21", "SM-A217F", accentHue: 228));
    }

    [Fact]
    public void A_phone_without_an_entry_follows_the_accent()
    {
        var hues = Hues(("a21", 108));
        Assert.Equal(228, PhoneHue.Resolve(hues, "a55", "Ali's A55", accentHue: 228));
    }

    [Fact]
    public void A_name_is_enough_when_the_id_is_not_what_the_file_knew()
    {
        // A hand-edited prefs file (or another build) may only know the device name.
        var hues = Hues(("SM-A217F", 108));
        Assert.Equal(108, PhoneHue.Resolve(hues, "some-uuid-1234", "SM-A217F", accentHue: 228));
    }

    [Fact]
    public void The_id_wins_when_both_are_present()
    {
        var hues = Hues(("a21", 108), ("SM-A217F", 10));
        Assert.Equal(108, PhoneHue.Resolve(hues, "a21", "SM-A217F", accentHue: 228));
    }

    [Fact]
    public void Minus_one_means_it_has_no_hue_of_its_own()
    {
        var hues = Hues(("a21", -1));
        Assert.Null(PhoneHue.Override(hues, "a21", "A21s"));
        Assert.Equal(228, PhoneHue.Resolve(hues, "a21", "A21s", accentHue: 228));
    }

    [Fact]
    public void With_no_entry_and_no_accent_the_device_still_gets_a_colour()
    {
        double first = PhoneHue.Resolve(null, "a55", "Ali's A55", accentHue: -1);
        double again = PhoneHue.Resolve(null, "a55", "Ali's A55", accentHue: -1);
        Assert.InRange(first, 0, 360);
        Assert.Equal(first, again);                        // stable across launches
        Assert.NotEqual(first, PhoneHue.Resolve(null, "a21", "SM-A217F", accentHue: -1));
    }

    [Fact]
    public void An_accent_outside_the_range_is_wrapped_rather_than_trusted()
    {
        Assert.Equal(228, PhoneHue.Resolve(null, "x", "x", accentHue: 588), 6);
    }
}
