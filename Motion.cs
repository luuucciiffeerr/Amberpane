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

    public static bool Enabled => SystemParameters.ClientAreaAnimation;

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
        var d = duration ?? Durations.Normal;
        if (!Enabled)
        {
            element.Opacity = 1;
            element.RenderTransform = null;
            return;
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
        var d = duration ?? Durations.Fast;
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
