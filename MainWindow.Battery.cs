using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Amberpane;

/// <summary>
/// The battery card: how much charge this PC has left and whether it is on mains.
/// Everything here is display only - the reading comes from <see cref="BatteryService"/>,
/// which the panels loop drives on its own schedule, so a widget that is off does no work
/// at all: no call, no log line.
/// </summary>
public partial class MainWindow
{
    private readonly BatteryService _battery = new();
    private DateTime _lastBattery = DateTime.MinValue;

    /// <summary>Wires the card to the service; the first reading arrives on the loop's next pass.</summary>
    private void StartBattery()
    {
        _battery.Updated += reading => Ui(() => ApplyBattery(reading));
        ApplyBattery(_battery.Snapshot);
    }

    /// <summary>
    /// One pass of the battery schedule. The panel's loop is the only scheduler: the card
    /// never creates a timer, and a widget that is off returns before any work is done.
    /// </summary>
    private async Task BatteryStageAsync(CancellationToken ct)
    {
        if (!IsWidgetEnabled("pc-battery") || App.DemoMode || App.NetworkOff) return;

        var interval = Prefs.Battery.EffectivePollSeconds;
        if ((DateTime.UtcNow - _lastBattery).TotalSeconds < interval) return;
        _lastBattery = DateTime.UtcNow;

        await _battery.PollAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Draws one reading. Colour is never the only signal: a low level says "low" in words
    /// as well as turning yellow, and an unread battery shows a dash rather than a number.
    /// </summary>
    private void ApplyBattery(BatteryReading reading)
    {
        var warn = Prefs.Battery.EffectiveWarnBelow;
        var low = BatteryPresentation.IsLow(reading, warn);
        var level = (Brush)FindResource(low ? "YellowBrush" : "AccentBrush");

        vBatteryPercent.Text = BatteryPresentation.PercentText(reading);
        vBatteryState.Text = BatteryPresentation.StateText(reading, warn);
        vBatteryPercent.Foreground = level;
        batteryFill.Background = level;

        // The bar is a share of the card rather than a pixel width, so it keeps its
        // meaning at any size a preset gives the card.
        double fill = reading.Available ? Math.Clamp(reading.Percent, 0, 100) : 0;
        batteryFillColumn.Width = new GridLength(fill, GridUnitType.Star);
        batteryEmptyColumn.Width = new GridLength(100 - fill, GridUnitType.Star);
    }

    /// <summary>Sample battery for demo mode: unmistakably synthetic, like every other card.</summary>
    private void ApplyDemoBattery() =>
        ApplyBattery(new BatteryReading(
            Available: true, Percent: 84, Charging: true, AcPower: true,
            Reason: "", Detail: "sample reading"));
}
