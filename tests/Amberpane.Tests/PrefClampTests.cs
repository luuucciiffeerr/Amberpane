using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The clamps that make a hand-edited settings file safe. Each of these settings drives a
/// timer or a request, so a stray 0 (or a 500) has to resolve to something sane rather
/// than spin the panel or mute it.
/// </summary>
public class PrefClampTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 2)]
    [InlineData(12, 8)]
    public void Received_items_stay_between_one_and_eight(int raw, int expected)
    {
        var prefs = new NotificationPrefs { StripItems = raw };
        Assert.Equal(expected, prefs.EffectiveStripItems);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(5, 5)]
    [InlineData(600, 120)]
    public void The_strip_cannot_be_polled_faster_than_every_two_seconds(int raw, int expected)
    {
        var prefs = new NotificationPrefs { PollSeconds = raw };
        Assert.Equal(expected, prefs.EffectivePollSeconds);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 2)]
    [InlineData(120, 30)]
    public void The_process_tables_refresh_between_once_a_second_and_once_a_minute(int raw, int expected)
    {
        var prefs = new TablePrefs { RefreshSeconds = raw };
        Assert.Equal(expected, prefs.EffectiveRefreshSeconds);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(60, 10)]
    public void Metrics_sample_between_once_and_every_ten_seconds(int raw, int expected)
    {
        var prefs = new MetricPrefs { SampleSeconds = raw };
        Assert.Equal(expected, prefs.EffectiveSampleSeconds);
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(15, 15)]
    [InlineData(1000, 180)]
    public void Weather_refresh_never_goes_below_five_minutes(int raw, int expected)
    {
        var prefs = new WeatherPrefs { RefreshMinutes = raw };
        Assert.Equal(expected, prefs.EffectiveRefreshMinutes);
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(10, 10)]
    [InlineData(1000, 180)]
    public void Rates_refresh_never_goes_below_five_minutes(int raw, int expected)
    {
        var prefs = new RatePrefs { RefreshMinutes = raw };
        Assert.Equal(expected, prefs.EffectiveRefreshMinutes);
    }

    [Fact]
    public void The_defaults_are_the_ones_the_panel_shipped_with()
    {
        var prefs = new UserPrefs();
        Assert.Equal(2, prefs.Notifications.EffectiveStripItems);
        Assert.Equal(5, prefs.Notifications.EffectivePollSeconds);
        Assert.Equal(2, prefs.Tables.EffectiveRefreshSeconds);
        Assert.True(prefs.Tables.ShowIcons);
        Assert.Equal(1, prefs.Metrics.EffectiveSampleSeconds);
        Assert.Equal(15, prefs.Weather.EffectiveRefreshMinutes);
        Assert.Equal(10, prefs.Rates.EffectiveRefreshMinutes);
    }
}
