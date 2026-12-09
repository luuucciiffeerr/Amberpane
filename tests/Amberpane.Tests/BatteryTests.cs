using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The words on the battery card. They are a pure function of one reading plus the two
/// settings, so they are tested here without a battery, a window or a laptop - the same
/// reason the earbuds wording lives in <c>EarbudsTests</c>.
/// </summary>
public class BatteryTests
{
    private static BatteryReading Reading(int percent, bool charging, bool? ac, string detail = "") =>
        new(Available: true, Percent: percent, Charging: charging, AcPower: ac, Reason: "", Detail: detail);

    // ---------------- what is shown ----------------

    [Fact]
    public void A_reading_that_never_came_is_a_dash_not_a_zero()
    {
        // Never "0 %": that would be a claim about a battery nobody read.
        Assert.Equal("--", BatteryPresentation.PercentText(BatteryReading.Unread));
        Assert.NotEqual("0%", BatteryPresentation.PercentText(BatteryReading.Unread));
        Assert.Equal("84%", BatteryPresentation.PercentText(Reading(84, charging: false, ac: false)));
    }

    [Fact]
    public void Charging_plugged_and_on_battery_each_get_their_own_word()
    {
        Assert.Equal("Charging", BatteryPresentation.StateText(Reading(40, charging: true, ac: true), 20));
        Assert.Equal("Plugged in", BatteryPresentation.StateText(Reading(80, charging: false, ac: true), 20));
        Assert.Equal("Fully charged", BatteryPresentation.StateText(Reading(100, charging: false, ac: true), 20));
        Assert.Equal("On battery", BatteryPresentation.StateText(Reading(50, charging: false, ac: false), 20));
    }

    [Fact]
    public void An_unknown_power_source_is_said_to_be_unknown_rather_than_guessed()
    {
        // ACLineStatus 255 means Windows does not know; claiming "on battery" would be a guess.
        var reading = Reading(50, charging: false, ac: null);
        Assert.Equal("Power source unknown", BatteryPresentation.StateText(reading, 20));
    }

    [Fact]
    public void An_unavailable_reading_explains_itself()
    {
        var reading = new BatteryReading(false, 0, false, null, "No battery in this PC");
        Assert.Equal("No battery in this PC", BatteryPresentation.StateText(reading, 20));
        Assert.Equal("--", BatteryPresentation.PercentText(reading));
        Assert.Equal("unavailable (No battery in this PC)", BatteryPresentation.Describe(reading));
    }

    [Fact]
    public void A_blank_reason_still_says_something()
    {
        var reading = new BatteryReading(false, 0, false, null, "");
        Assert.Equal("Battery unavailable", BatteryPresentation.StateText(reading, 20));
    }

    [Fact]
    public void A_demo_reading_marks_itself_as_a_sample()
    {
        var demo = new BatteryReading(true, 84, true, true, "", "sample reading");
        Assert.Equal("Charging - sample reading", BatteryPresentation.StateText(demo, 20));
        Assert.DoesNotContain("0%", BatteryPresentation.PercentText(demo));
    }

    // ---------------- the warning ----------------

    [Fact]
    public void A_low_level_is_spelled_out_in_words_as_well_as_in_colour()
    {
        var low = Reading(15, charging: false, ac: false);
        Assert.True(BatteryPresentation.IsLow(low, warnBelow: 20));
        Assert.Equal("On battery - low", BatteryPresentation.StateText(low, 20));
        Assert.Contains("low", BatteryPresentation.StateText(low, 20));
    }

    [Fact]
    public void Zero_never_warns_and_a_level_above_the_line_does_not_warn()
    {
        var low = Reading(5, charging: false, ac: false);
        Assert.False(BatteryPresentation.IsLow(low, warnBelow: 0));
        Assert.Equal("On battery", BatteryPresentation.StateText(low, 0));

        var fine = Reading(25, charging: false, ac: false);
        Assert.False(BatteryPresentation.IsLow(fine, warnBelow: 20));
        Assert.Equal("On battery", BatteryPresentation.StateText(fine, 20));
    }

    [Fact]
    public void An_unavailable_reading_is_never_low()
    {
        Assert.False(BatteryPresentation.IsLow(BatteryReading.Unread, warnBelow: 100));
    }

    [Fact]
    public void The_log_line_says_what_the_stage_saw()
    {
        Assert.Equal("84% charging", BatteryPresentation.Describe(Reading(84, charging: true, ac: true)));
        Assert.Equal("60% on battery", BatteryPresentation.Describe(Reading(60, charging: false, ac: false)));
        Assert.Equal("99% power source unknown",
            BatteryPresentation.Describe(Reading(99, charging: false, ac: null)));
    }

    // ---------------- the settings ----------------

    [Fact]
    public void The_poll_interval_is_clamped_so_a_hand_edited_file_cannot_spin_the_cpu()
    {
        var prefs = new BatteryPrefs();
        Assert.Equal(30, prefs.EffectivePollSeconds);

        prefs.PollSeconds = 1;
        Assert.Equal(5, prefs.EffectivePollSeconds);
        prefs.PollSeconds = 9999;
        Assert.Equal(600, prefs.EffectivePollSeconds);
    }

    [Fact]
    public void The_warning_line_is_clamped_between_never_and_always()
    {
        var prefs = new BatteryPrefs();
        Assert.Equal(20, prefs.EffectiveWarnBelow);

        prefs.WarnBelow = -5;
        Assert.Equal(0, prefs.EffectiveWarnBelow);
        prefs.WarnBelow = 500;
        Assert.Equal(100, prefs.EffectiveWarnBelow);
    }

    // ---------------- the contract ----------------

    [Fact]
    public void The_widget_is_registered_under_a_stable_id()
    {
        // The id goes into prefs.json and must never be re-spelled (docs/ADDING-A-WIDGET.md).
        var widget = WidgetCatalog.Find("pc-battery");
        Assert.NotNull(widget);
        Assert.Equal("cardBattery", widget!.ElementName);
        Assert.Equal("Battery of this PC", widget.Descriptor.Title);
        Assert.Equal("PC", widget.Descriptor.Category);
        Assert.True(widget.Descriptor.EnabledByDefault);

        // Minima are what the card needs, and never more than the size it ships at. The
        // card is deliberately minimal - one line and a hairline bar - so its floor is
        // small; a floor that assumed a big number would force empty space back into it.
        Assert.True(widget.Descriptor.MinSize.Width <= widget.Descriptor.DefaultSize.Width);
        Assert.True(widget.Descriptor.MinSize.Height <= widget.Descriptor.DefaultSize.Height);
        Assert.True(widget.Descriptor.MinSize.Width >= 100);
        Assert.True(widget.Descriptor.MinSize.Height >= 40);
    }
}
