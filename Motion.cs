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

    /// <summary>
    /// A pause from the tray: it overrides everything without touching the level the user
    /// saved, so pausing for a moment cannot silently become the new setting.
    /// </summary>
    private static bool _paused;
    public static bool Paused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Raised when pausing or the motion level changes, so anything that animates for a
    /// long time (the ambient second accent) can start or stop with it instead of running
    /// through a pause.
    /// </summary>
    public static event Action? Changed;

    public static bool Enabled => !Paused && Decision.Animate;

    /// <summary>True when movement is allowed but translation and scale are not.</summary>
    public static bool Reduced => Decision.Reduced;

    private static TimeSpan Scaled(TimeSpan d) => MotionGate.Scale(d, Prefs.EffectiveSpeed);

    /// <summary>
    /// A duration of the caller's choosing with the user's speed multiplier applied, for
    /// animations that are not part of the token set (the ambient second accent).
    /// </summary>
    public static TimeSpan Stretch(TimeSpan d) => Scaled(d);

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

    // ---------------- the catalogue (plan 11.3) ----------------
    // Every entry animates Opacity and/or RenderTransform, finishes, and releases the
    // animation, so the compositor goes idle. The numbers a caller can read without
    // starting anything are properties, which is what makes them testable and what keeps
    // a reduced-motion or animations-off system from moving anything at all.

    /// <summary>How far a new card rises into place: 10 px (spec 6.2), or nowhere.</summary>
    public static double EnterOffset => Enabled && !Reduced ? 10 : 0;

    /// <summary>How far a hover lifts a card: 2 px, and never a shadow.</summary>
    public static double HoverLiftPx => Enabled && !Reduced ? -2 : 0;

    /// <summary>How far a press sinks: 0.98 scale, or 1 (no change) when motion is off.</summary>
    public static double PressScale => Enabled && !Reduced ? 0.98 : 1.0;

    /// <summary>How long a number takes to tween to its new value: 167 ms.</summary>
    public static TimeSpan TweenDuration =>
        Enabled && !Reduced ? Scaled(TimeSpan.FromMilliseconds(167)) : TimeSpan.Zero;

    /// <summary>New-card entrance: opacity 0 to 1 and translateY 10 to 0, 250 ms.</summary>
    public static void EnterFromBelow(UIElement element)
    {
        var offset = EnterOffset;
        if (!Enabled || offset == 0)
        {
            element.Opacity = 1;
            return;
        }

        var d = Scaled(TimeSpan.FromMilliseconds(250));
        var move = new TranslateTransform(0, offset);
        element.RenderTransform = move;
        element.Opacity = 0;

        var fade = new DoubleAnimation(0, 1, d) { EasingFunction = Decelerate };
        var slide = new DoubleAnimation(offset, 0, d) { EasingFunction = Decelerate };
        fade.Completed += (_, _) =>
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            slide.BeginAnimation(TranslateTransform.YProperty, null);
            element.Opacity = 1;
            element.RenderTransform = null;
        };
        element.BeginAnimation(UIElement.OpacityProperty, fade);
        move.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    /// <summary>
    /// The transforms this helper owns, one per element. Kept in a weak table so a hover
    /// never has to guess which transform is whose, and so nothing is remembered for an
    /// element that has gone away.
    /// </summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, TranslateTransform> Lifts = new();

    /// <summary>
    /// The translate to animate for an element, or null when its transform belongs to
    /// somebody else.
    ///
    /// The panel's layout engine leaves an identity matrix on every card. An identity
    /// matrix draws nothing, so taking it over loses nothing - and refusing to touch it
    /// (the first version of this) meant no card lifted at all, which is how this was
    /// found. A *real* transform is a different matter and is left alone: fighting the
    /// layout over a hover effect is not worth the jitter.
    /// </summary>
    private static TranslateTransform? LiftTarget(UIElement element)
    {
        if (Lifts.TryGetValue(element, out var mine) &&
            (ReferenceEquals(element.RenderTransform, mine) ||
             element.RenderTransform is TransformGroup g && g.Children.Contains(mine)))
            return mine;

        var current = element.RenderTransform;
        if (current is not null && current is not MatrixTransform { Matrix.IsIdentity: true })
            return null;

        var lift = new TranslateTransform();
        element.RenderTransform = lift;
        Lifts.AddOrUpdate(element, lift);
        return lift;
    }

    /// <summary>
    /// Hover lift: 2 px up while the pointer is on the card, back down when it leaves.
    /// </summary>
    public static void HoverLift(UIElement element, bool hovering)
    {
        if (element is null) return;
        var dy = hovering ? HoverLiftPx : 0;
        var move = LiftTarget(element);
        if (move is null) return;

        if (!Enabled)
        {
            move.BeginAnimation(TranslateTransform.YProperty, null);
            move.Y = dy;
            return;
        }

        var anim = new DoubleAnimation(dy, Scaled(Durations.Fast)) { EasingFunction = Standard };
        anim.Completed += (_, _) =>
        {
            // Removing an animation hands the property back to its *local* value, which is
            // still 0 - so without this line the card lifts and instantly drops back, and
            // the lift is invisible to anyone who is not looking at the right millisecond.
            move.BeginAnimation(TranslateTransform.YProperty, null);
            move.Y = dy;
        };
        move.BeginAnimation(TranslateTransform.YProperty, anim);
    }

    /// <summary>
    /// Press feedback: 0.98 for 83 ms, then released. The release is started from the
    /// first animation's completion - two animations queued on the same property would
    /// cancel each other, and the card would never come back up.
    /// </summary>
    public static void Press(UIElement element)
    {
        var target = PressScale;
        if (target == 1.0)
        {
            element.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            element.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            return;
        }

        // Same rule as the hover lift: an identity matrix (the layout engine leaves one on
        // every control) is taken over, a real transform is left alone.
        var current = element.RenderTransform;
        if (current is not null && current is not MatrixTransform { Matrix.IsIdentity: true } &&
            current is not ScaleTransform)
            return;

        var scale = current as ScaleTransform ?? new ScaleTransform(1, 1);
        element.RenderTransform = scale;

        var down = new DoubleAnimation(1, target, Scaled(TimeSpan.FromMilliseconds(83)))
        {
            EasingFunction = Standard,
        };
        down.Completed += (_, _) =>
        {
            var up = new DoubleAnimation(target, 1, Scaled(Durations.Fast)) { EasingFunction = Decelerate };
            up.Completed += (_, _) =>
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                scale.ScaleX = 1;
                scale.ScaleY = 1;
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, up);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, up);
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, down);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, down);
    }

    /// <summary>
    /// A number changing: the old value is left alone and only a new value moves, so a
    /// card that redraws every second does not tween every second.
    /// </summary>
    public static bool ShouldTween(string? previous, string? current) =>
        previous is not null && current is not null &&
        !string.Equals(previous, current, StringComparison.Ordinal) &&
        TweenDuration > TimeSpan.Zero;

    /// <summary>
    /// Ring progress on a circle: animates StrokeDashOffset, never the geometry, so the
    /// layout never runs during the animation.
    /// </summary>
    public static void RingSweep(System.Windows.Shapes.Shape ring, double from, double to)
    {
        if (ring is null) return;
        if (!Enabled || from == to)
        {
            ring.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, null);
            ring.StrokeDashOffset = to;
            return;
        }

        var anim = new DoubleAnimation(from, to, Scaled(Durations.Slow)) { EasingFunction = Decelerate };
        anim.Completed += (_, _) =>
        {
            // Same trap as HoverLift: clearing the animation reverts to the local value,
            // so the sweep has to be written back or the ring snaps to where it started.
            ring.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, null);
            ring.StrokeDashOffset = to;
        };
        ring.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, anim);
    }

    /// <summary>
    /// Loading shimmer, and only for loading: the animation carries its own time limit, so
    /// a hung request cannot leave a clock running behind it.
    /// </summary>
    public static void SkeletonShimmer(UIElement element, TimeSpan? cap = null)
    {
        if (element is null) return;
        if (!Enabled)
        {
            element.Opacity = 1;
            return;
        }

        var limit = cap ?? TimeSpan.FromSeconds(8);
        if (limit <= TimeSpan.Zero) { element.Opacity = 1; return; }

        var fade = new DoubleAnimation(0.4, 1.0, Scaled(TimeSpan.FromMilliseconds(900)))
        {
            AutoReverse = true,
            RepeatBehavior = new RepeatBehavior(limit),
            EasingFunction = Standard,
        };
        fade.Completed += (_, _) =>
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1;
        };
        element.Opacity = 0.4;
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>Page or preset change: the old view out, the new one in and slightly up.</summary>
    public static void CrossFadeSlide(UIElement leaving, UIElement arriving)
    {
        if (leaving is not null) FadeOut(leaving, Durations.Fast);
        if (arriving is not null)
        {
            arriving.Visibility = Visibility.Visible;
            EnterFromBelow(arriving);
        }
    }

    /// <summary>
    /// Settle after a layout change: a small rise into place with a back ease. Used once
    /// per change, never per frame - a window that resizes does it with a single
    /// SetWindowPos before this runs.
    /// </summary>
    public static void LayoutSettle(UIElement element)
    {
        if (!Enabled || Reduced) { element.Opacity = 1; return; }

        var ease = new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        var d = Scaled(Durations.Settle);
        var move = new TranslateTransform(0, 4);
        element.RenderTransform = move;
        element.Opacity = 0.65;

        var fade = new DoubleAnimation(0.65, 1, d) { EasingFunction = ease };
        var slide = new DoubleAnimation(4, 0, d) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            slide.BeginAnimation(TranslateTransform.YProperty, null);
            element.Opacity = 1;
            element.RenderTransform = null;
        };
        element.BeginAnimation(UIElement.OpacityProperty, fade);
        move.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    /// <summary>Toggle thumb: a quick pop so the switch reads as having been thrown.</summary>
    public static void ToggleThumb(UIElement thumb)
    {
        if (thumb is null) return;
        if (!Enabled || Reduced)
        {
            thumb.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            thumb.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            return;
        }

        var scale = thumb.RenderTransform as ScaleTransform ?? new ScaleTransform(1, 1);
        thumb.RenderTransform = scale;

        var pop = new DoubleAnimation(1, 1.15, Scaled(Durations.Fast)) { EasingFunction = Decelerate };
        pop.Completed += (_, _) =>
        {
            var back = new DoubleAnimation(1.15, 1, Scaled(Durations.Normal)) { EasingFunction = Standard };
            back.Completed += (_, _) =>
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                scale.ScaleX = 1;
                scale.ScaleY = 1;
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, back);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, back);
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }

}
