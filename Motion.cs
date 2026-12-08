using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Amberpane;

/// <summary>
/// The one place durations and curves are defined. A screen that animates must use these
/// tokens (never a literal), animate only `Opacity` and `RenderTransform`, and stop
/// cleanly: every helper below clears the animation and resets the property when it ends,
/// so the compositor goes idle instead of holding a clock.
///
/// `Enabled` follows the Windows "animation effects" setting, so reduced motion turns
/// every helper into an instant state change.
/// </summary>
public static class Motion
{
    public static class Durations
    {
        public static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(120);
        public static readonly TimeSpan Normal = TimeSpan.FromMilliseconds(180);
        public static readonly TimeSpan Slow = TimeSpan.FromMilliseconds(260);
        public static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(320);
    }

    private static Func<MotionPrefs>? _source;
    private static readonly MotionPrefs _fallback = new();

    /// <summary>Points the token layer at the live preferences; called once at startup.</summary>
    public static void Bind(Func<MotionPrefs> source) => _source = source;

    /// <summary>Read fresh every time: a settings change applies to the very next frame.</summary>
    private static MotionPrefs Prefs
    {
        get
        {
            if (_source is null) return _fallback;
            try { return _source() ?? _fallback; }
            catch { return _fallback; }
        }
    }

    private static MotionGate.Decision Decision =>
        MotionGate.Resolve(Prefs.Level, SystemParameters.ClientAreaAnimation);

    public static bool Enabled => Decision.Animate;

    /// <summary>True when movement is allowed but translation and scale are not.</summary>
    public static bool Reduced => Decision.Reduced;

    private static TimeSpan Scaled(TimeSpan d) => MotionGate.Scale(d, Prefs.EffectiveSpeed);

    public static IEasingFunction Decelerate { get; } =
        Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });

    public static IEasingFunction Accelerate { get; } =
        Freeze(new CubicEase { EasingMode = EasingMode.EaseIn });

    public static IEasingFunction Standard { get; } =
        Freeze(new CubicEase { EasingMode = EasingMode.EaseInOut });

    private static IEasingFunction Freeze(CubicEase ease) { ease.Freeze(); return ease; }

    /// <summary>Fades an element in and lifts it a few pixels into place.</summary>
    public static void FadeSlideIn(UIElement element, TimeSpan? duration = null, double offset = 8)
    {
        var d = Scaled(duration ?? Durations.Normal);
        if (!Enabled)
        {
            element.Opacity = 1;
            element.RenderTransform = null;
            return;
        }
        if (Reduced)
        {
            // Reduced: opacity only, and brief enough that nothing travels.
            d = Scaled(TimeSpan.FromMilliseconds(83));
            offset = 0;
        }

        var slide = new TranslateTransform(offset, 0);
        element.RenderTransform = slide;
        element.Opacity = 0;

        var fade = new DoubleAnimation(0, 1, d) { EasingFunction = Decelerate };
        var move = new DoubleAnimation(offset, 0, d) { EasingFunction = Decelerate };
        fade.Completed += (_, _) =>
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            slide.BeginAnimation(TranslateTransform.XProperty, null);
            element.Opacity = 1;
            element.RenderTransform = null;
        };
        element.BeginAnimation(UIElement.OpacityProperty, fade);
        slide.BeginAnimation(TranslateTransform.XProperty, move);
    }

    /// <summary>Fades an element out. The caller may remove or hide it in `done`.</summary>
    public static void FadeOut(UIElement element, TimeSpan? duration = null, Action? done = null)
    {
        var d = Scaled(duration ?? Durations.Fast);
        if (!Enabled)
        {
            element.Opacity = 0;
            done?.Invoke();
            return;
        }

        var fade = new DoubleAnimation(element.Opacity, 0, d) { EasingFunction = Accelerate };
        fade.Completed += (_, _) =>
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 0;
            done?.Invoke();
        };
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }
}
