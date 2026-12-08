using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Amberpane;

/// <summary>
/// The notification flash (R6): one short, soft pulse inside the panel when a genuinely
/// new notification arrives on the phone in front. It is an overlay inside the window,
/// never a window-level effect, never hit-testable, and it stays quiet when the moment is
/// wrong: a fullscreen game, Do Not Disturb on the phone, Windows animations off, or a
/// burst that arrived within the cooldown.
///
/// Safety: a single pulse per event, cooldown 1.5 s by default, so the flash rate is far
/// below the WCAG 2.3.1 threshold of three per second.
/// </summary>
public partial class MainWindow
{
    private DateTime _lastFlash = DateTime.MinValue;
    private bool _flashPrimed;   // the first poll is a baseline, never an event

    /// <summary>Called from the notification sync with what actually arrived.</summary>
    internal void OnNotificationArrivals(int arrivals, PhoneState? phone)
    {
        var decision = FlashTrigger.Evaluate(new FlashTrigger.Input(
            Primed: _flashPrimed,
            Arrivals: arrivals,
            Enabled: Prefs.Flash.Enabled,
            PhoneDnd: phone?.Dnd == true,
            WindowsAnimations: SystemParameters.ClientAreaAnimation,
            FullscreenApp: Win32.IsFullscreenAppActive(),
            NetworkOff: App.NetworkOff,
            SinceLastFlash: DateTime.UtcNow - _lastFlash,
            CooldownMs: Prefs.Flash.CooldownMs));

        if (decision.Prime) _flashPrimed = true;
        if (!decision.Flash) return;

        _lastFlash = DateTime.UtcNow;
        PulseFlash("notification");
    }

    /// <summary>The clearly labelled preview in the settings window: same animation, no data.</summary>
    internal void PreviewFlash() => PulseFlash("preview");

    private void PulseFlash(string reason)
    {
        if (flashOverlay == null) return;

        double peak = Math.Clamp(Prefs.Flash.Peak, 0.05, 0.6);
        int duration = Math.Clamp(Prefs.Flash.DurationMs, 300, 1500);

        flashOverlay.BeginAnimation(UIElement.OpacityProperty, null);
        flashOverlay.Opacity = 0;
        flashOverlay.CacheMode = new BitmapCache();

        var anim = new DoubleAnimationUsingKeyFrames();
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        anim.KeyFrames.Add(new SplineDoubleKeyFrame(peak, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(167)),
                                                   new KeySpline(0, 0, 0, 1)));
        anim.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(duration)),
                                                   new KeySpline(1, 0, 1, 1)));
        anim.Completed += (_, _) =>
        {
            // Release everything so the compositor goes idle again.
            flashOverlay.BeginAnimation(UIElement.OpacityProperty, null);
            flashOverlay.Opacity = 0;
            flashOverlay.CacheMode = null;
        };
        flashOverlay.BeginAnimation(UIElement.OpacityProperty, anim);

        Log.Event("flash", reason + " pulse peak=" + peak.ToString("0.00", CultureInfo.InvariantCulture) +
                           " duration=" + duration + "ms");
    }

    /// <summary>The glow follows the foreground phone's accent, like the rest of the palette.</summary>
    private void ApplyFlashBrush(Color accent)
    {
        if (flashOverlay == null) return;
        var glow = new RadialGradientBrush();
        // Clear in the middle so the cards stay readable, with the light coming from the
        // edges only: that reads as a pulse, not a wash of colour.
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, accent.R, accent.G, accent.B), 0.55));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, accent.R, accent.G, accent.B), 0.78));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(205, accent.R, accent.G, accent.B), 1.0));
        flashOverlay.Background = glow;
    }
}
