using System;
using System.Windows;
using System.Windows.Media;

namespace Amberpane;

/// <summary>One soft glow in the per-launch background pattern, in canvas coordinates.</summary>
public readonly record struct AuroraOrbSpec(double X, double Y, double Size, double Alpha, double HueOffset);

/// <summary>
/// The per-launch background pattern: a handful of large, soft colour glows scattered at
/// random positions, sizes and hue offsets. Pure maths on a caller's <see cref="Random"/> so
/// every launch paints a new backdrop and tests can pin the bounds instead of a picture.
/// Static by design - no timer and no per-frame work drives it.
/// </summary>
public static class AuroraPattern
{
    public const int OrbCount = 4;
    public const double MinSize = 360, MaxSize = 680;
    public const double MinAlpha = 22, MaxAlpha = 42;
    public const int HueSpread = 34;

    public static AuroraOrbSpec[] Generate(Random rng, double width, double height)
    {
        var orbs = new AuroraOrbSpec[OrbCount];
        for (int i = 0; i < OrbCount; i++)
        {
            double size = MinSize + rng.NextDouble() * (MaxSize - MinSize);
            orbs[i] = new AuroraOrbSpec(
                rng.NextDouble() * width - size * 0.35,
                rng.NextDouble() * height - size * 0.35,
                size,
                MinAlpha + rng.NextDouble() * (MaxAlpha - MinAlpha),
                rng.Next(-HueSpread, HueSpread + 1));
        }
        return orbs;
    }
}

/// <summary>
/// The two look knobs that are about the panel's own surface rather than its palette: how
/// the background behind the cards is painted, and how round the cards are.
///
/// Both are pure functions of (mode, colours) so the picture can be asserted in a test
/// instead of being eyeballed on one monitor. Neither touches the window: real transparency
/// or blur would need a layered window, which is the one thing D20 will not allow (the
/// panel has to stay the most background window and still be capturable off-screen).
/// </summary>
public static class PanelBackground
{
    /// <summary>The shipped look: a diagonal wash tinted by the accent.</summary>
    public const string Wash = "wash";

    /// <summary>One flat colour. For anyone who finds the wash busy.</summary>
    public const string Flat = "flat";

    /// <summary>The wash with the corners pulled down, so the cards sit in a soft pool of light.</summary>
    public const string Deep = "deep";

    public const double DefaultCardRadius = 14;
    public const double MinCardRadius = 6;
    public const double MaxCardRadius = 20;

    /// <summary>"" and anything unrecognised mean the shipped look, never a crash or a blank panel.</summary>
    public static string Normalise(string? mode) => (mode ?? "").Trim().ToLowerInvariant() switch
    {
        Flat => Flat,
        Deep => Deep,
        _ => Wash,
    };

    /// <summary>
    /// The brush the root border is painted with. <paramref name="light"/> only changes how
    /// hard "deep" pulls the corners down: the same factor on a near-white background turns
    /// the panel grey and dirty rather than shaded.
    /// </summary>
    public static Brush Build(string? mode, Color bg, Color accent, bool light)
    {
        switch (Normalise(mode))
        {
            case Flat:
                {
                    var solid = new SolidColorBrush(bg);
                    solid.Freeze();
                    return solid;
                }

            case Deep:
                {
                    double depth = light ? 0.06 : 0.42;
                    var brush = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
                    brush.GradientStops.Add(new GradientStop(Mix(bg, Colors.Black, depth), 0));
                    brush.GradientStops.Add(new GradientStop(bg, 0.45));
                    brush.GradientStops.Add(new GradientStop(Mix(bg, accent, 0.10), 1));
                    brush.Freeze();
                    return brush;
                }

            default:
                {
                    var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                    brush.GradientStops.Add(new GradientStop(bg, 0));
                    brush.GradientStops.Add(new GradientStop(Mix(bg, accent, 0.12), 0.55));
                    brush.GradientStops.Add(new GradientStop(bg, 1));
                    brush.Freeze();
                    return brush;
                }
        }
    }

    /// <summary>Linear blend from <paramref name="a"/> to <paramref name="b"/>; t is clamped to 0..1.</summary>
    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(
            (byte)Math.Round(a.A + (b.A - a.A) * t),
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }
}
