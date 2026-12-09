using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
#if SOUNDCOREDESK
using SoundcoreDesk.Core.Protocol;
#endif

namespace Amberpane;

/// <summary>
/// The earbuds card: what the pair is doing and a one-tap way to change the noise mode.
/// Everything here is display only - the radio work lives in <see cref="EarbudsService"/>,
/// which is the single owner of the connection. That service is compiled only when
/// SoundcoreDesk.Core is present (see D13); without it the card says so rather than
/// pretending to work.
/// </summary>
public partial class MainWindow
{
    /// <summary>True when a widget is turned on in the active preset.</summary>
    internal bool IsWidgetEnabled(string id)
    {
        var widget = WidgetCatalog.Find(id);
        return widget is not null && Prefs.Layout.PlacementFor(widget).Enabled;
    }

#if SOUNDCOREDESK
    private readonly EarbudsService _earbuds = new();
    private DateTime _lastEarbuds = DateTime.MinValue;

    private void StartEarbuds()
    {
        _earbuds.Updated += snapshot => Ui(() => ApplyEarbuds(snapshot));
        ApplyEarbuds(_earbuds.Snapshot);
    }

    /// <summary>
    /// One pass of the earbuds schedule. A widget that is off does no work at all: no
    /// discovery, no connection, no radio - which is what "disabling a widget" has to mean.
    /// </summary>
    private async Task EarbudsStageAsync(CancellationToken ct)
    {
        if (!IsWidgetEnabled("earbuds") || App.DemoMode || App.NetworkOff) return;

        var interval = Prefs.Earbuds.EffectivePollSeconds;
        if ((DateTime.UtcNow - _lastEarbuds).TotalSeconds < interval) return;
        _lastEarbuds = DateTime.UtcNow;

        await _earbuds.PollAsync(ct).ConfigureAwait(false);
    }

    private void EarbudsRefresh_Click(object sender, RoutedEventArgs e)
    {
        _lastEarbuds = DateTime.MinValue;
        vEarbudsState.Text = "reading...";
        Log.Event("earbuds", "manual refresh requested");
    }

    private void EarbudsMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag }) return;

        var mode = tag switch
        {
            "anc" => AmbientSoundMode.NoiseCanceling,
            "trans" => AmbientSoundMode.Transparency,
            _ => AmbientSoundMode.Normal,
        };

        _ = SetEarbudsModeAsync(mode);
    }

    private void EarbudsFlag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag }) return;
        if (!_earbuds.Snapshot.IsLive)
        {
            Toast("The earbuds are not connected.");
            return;
        }

        bool on = tag == "gaming" ? !_earbuds.Snapshot.GamingMode : !_earbuds.Snapshot.SurroundSound;
        var which = tag == "gaming" ? EarbudsService.EarbudsSwitch.GamingMode : EarbudsService.EarbudsSwitch.SurroundSound;
        _ = SetEarbudsSwitchAsync(which, on);
    }

    private async Task SetEarbudsSwitchAsync(EarbudsService.EarbudsSwitch which, bool on)
    {
        SetAncButtons(enabled: false);
        try
        {
            var error = await _earbuds.SetSwitchAsync(which, on, Cts.Token).ConfigureAwait(false);
            if (error is not null)
                Ui(() =>
                {
                    Toast(error);
                    Log.Event("earbuds", "switch change refused: " + error);
                });
        }
        catch (OperationCanceledException) when (Cts.Token.IsCancellationRequested)
        {
            // Shutting down.
        }
        finally
        {
            Ui(() => SetAncButtons(enabled: _earbuds.Snapshot.IsLive));
        }
    }

    private async Task SetEarbudsModeAsync(AmbientSoundMode mode)
    {
        SetAncButtons(enabled: false);
        try
        {
            var error = await _earbuds.SetAmbientAsync(mode, Cts.Token).ConfigureAwait(false);
            if (error is not null)
                Ui(() =>
                {
                    Toast(error);
                    Log.Event("earbuds", "mode change refused: " + error);
                });
        }
        catch (OperationCanceledException) when (Cts.Token.IsCancellationRequested)
        {
            // Shutting down.
        }
        finally
        {
            Ui(() => SetAncButtons(enabled: _earbuds.Snapshot.IsLive));
        }
    }

    private void ApplyEarbuds(EarbudsSnapshot snapshot)
    {
        vEarbudsName.Text = string.IsNullOrWhiteSpace(snapshot.DeviceName) ? "Earbuds" : snapshot.DeviceName;

        vEarbudsState.Text = snapshot.State switch
        {
            EarbudsState.Connected => snapshot.Detail,
            EarbudsState.SoundcoreDeskBusy => "Controlled by SoundcoreDesk",
            EarbudsState.Unknown => "Not read yet.",
            _ => snapshot.Detail,
        };
        vEarbudsState.Foreground = (Brush)FindResource(snapshot.IsLive ? "DimBrush" : "YellowBrush");

        // Battery only means something with a live reading; an honest gap beats a stale 0%.
        vEarbudsBattery.Visibility = snapshot.IsLive ? Visibility.Visible : Visibility.Collapsed;
        vEarbudsLeft.Text = "L " + EarbudsPresentation.BatteryText(snapshot.Left);
        vEarbudsRight.Text = "R " + EarbudsPresentation.BatteryText(snapshot.Right);
        vEarbudsCase.Visibility = Prefs.Earbuds.ShowCase && snapshot.Case >= 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        vEarbudsCase.Text = "Case " + EarbudsPresentation.BatteryText(snapshot.Case);
        vEarbudsBattery.ToolTip = EarbudsPresentation.BatterySummary(snapshot);

        // Charging state belongs with the figures, not in a tooltip nobody opens.
        vEarbudsCharging.Text = (snapshot.LeftCharging, snapshot.RightCharging) switch
        {
            (true, true) => "charging",
            (true, false) => "L charging",
            (false, true) => "R charging",
            _ => "",
        };

        SetAncButtons(enabled: snapshot.IsLive);
        if (snapshot.IsLive) HighlightSwitches(snapshot);
        if (snapshot.IsLive)
            HighlightAnc(snapshot.Ambient);

        var detail = "";
        if (snapshot.IsLive && Prefs.Earbuds.ShowDetail)
        {
            detail = snapshot.ModeDetail;
            if (snapshot.WindNoise && snapshot.Ambient == "Noise cancelling")
                detail = string.IsNullOrEmpty(detail) ? "wind noise reduction" : detail + " · wind noise reduction";
        }
        vEarbudsDetail.Text = detail;
        vEarbudsDetail.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SetAncButtons(bool enabled)
    {
        btnAncNoise.IsEnabled = enabled;
        btnAncTrans.IsEnabled = enabled;
        btnAncNormal.IsEnabled = enabled;
        btnGamingMode.IsEnabled = enabled;
        btnSurround.IsEnabled = enabled;
        if (!enabled)
        {
            HighlightAnc("");
            Mark(btnGamingMode, false);
            Mark(btnSurround, false);
        }
    }

    /// <summary>
    /// Shows the two switches as on or off. Same rule as the noise modes: colour is never
    /// the only signal, the weight changes too, and the button keeps working either way.
    /// </summary>
    private void HighlightSwitches(EarbudsSnapshot snapshot)
    {
        Mark(btnGamingMode, snapshot.GamingMode);
        Mark(btnSurround, snapshot.SurroundSound);
    }

    /// <summary>Marks the active mode. Colour is never the only signal: the weight changes too.</summary>
    private void HighlightAnc(string ambient)
    {
        Mark(btnAncNoise, ambient == "Noise cancelling");
        Mark(btnAncTrans, ambient == "Transparency");
        Mark(btnAncNormal, ambient == "Normal");

    }

    private static void Mark(System.Windows.Controls.Button button, bool active)
    {
        button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        button.Opacity = active ? 1.0 : 0.62;
    }

    /// <summary>Sample earbuds for demo mode: unmistakably synthetic, like every other card.</summary>
    private void ApplyDemoEarbuds()
    {
        ApplyEarbuds(new EarbudsSnapshot
        {
            State = EarbudsState.Connected,
            Detail = "Both earbuds connected",
            DeviceName = "Demo Buds",
            Left = 92,
            Right = 88,
            Case = 76,
            TwsConnected = true,
            Ambient = "Noise cancelling",
            ModeDetail = "Adaptive",
            WindNoise = false,
            GamingMode = false,
            SurroundSound = true,
            Firmware = "demo",
        });
    }

    /// <summary>
    /// Closes the RFCOMM channel before the process goes away, with a short bound: leaving
    /// the earbuds holding a dead socket would make them refuse the next client.
    /// </summary>
    private void CloseEarbuds()
    {
        try
        {
            var closing = _earbuds.DisposeAsync().AsTask();
            if (!closing.Wait(TimeSpan.FromSeconds(2)))
                Log.Write("earbuds: close still pending at exit");
        }
        catch (Exception ex) { Log.Write("earbuds: close failed: " + ex.Message); }
    }
#else
    // Built without SoundcoreDesk.Core (a stranger's clone, or CI): the radio code is not
    // compiled at all. The card stays exactly where the layout puts it and says so - a
    // hole in the right rail, or buttons that silently do nothing, would be worse than
    // one honest sentence. Everything below is display only; no Bluetooth work happens.
    private void StartEarbuds()
    {
        vEarbudsName.Text = "Earbuds";
        vEarbudsState.Text = "Not built into this copy.";
        vEarbudsState.Foreground = (Brush)FindResource("DimBrush");
        vEarbudsBattery.Visibility = Visibility.Collapsed;
        vEarbudsCharging.Text = "";
        vEarbudsDetail.Visibility = Visibility.Collapsed;
        SetAncButtons(enabled: false);
    }

    private Task EarbudsStageAsync(CancellationToken ct) => Task.CompletedTask;

    private void ApplyDemoEarbuds() { }

    private void CloseEarbuds() { }

    private void EarbudsRefresh_Click(object sender, RoutedEventArgs e) =>
        Toast("This copy was built without earbuds support.");

    private void EarbudsMode_Click(object sender, RoutedEventArgs e) { }

    private void EarbudsFlag_Click(object sender, RoutedEventArgs e) =>
        Toast("This copy was built without earbuds support.");

    private void SetAncButtons(bool enabled)
    {
        btnAncNoise.IsEnabled = enabled;
        btnAncTrans.IsEnabled = enabled;
        btnAncNormal.IsEnabled = enabled;
        btnGamingMode.IsEnabled = enabled;
        btnSurround.IsEnabled = enabled;
    }
#endif
}
