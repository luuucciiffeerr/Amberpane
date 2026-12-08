using System;

namespace Amberpane;

/// <summary>
/// Decides whether the panel may animate, and how much. Pure on purpose: "does Reduced
/// mean no movement here?" is the kind of question that must be answerable by a test
/// rather than by watching a screen.
/// </summary>
public static class MotionGate
{
    public const string Full = "full";
    public const string Reduced = "reduced";
    public const string Off = "off";
    public const string FollowWindows = "followWindows";

    public readonly record struct Decision(bool Animate, bool Reduced);

    /// <summary>
    /// <paramref name="windowsAnimations"/> is Windows' own "animation effects" switch
    /// (<c>SystemParameters.ClientAreaAnimation</c>), which the Follow level defers to.
    /// </summary>
    public static Decision Resolve(string? level, bool windowsAnimations)
    {
        level = level?.Trim().ToLowerInvariant();
        return level switch
        {
            Off => new Decision(Animate: false, Reduced: false),
            Full => new Decision(Animate: true, Reduced: false),
            Reduced => new Decision(Animate: true, Reduced: true),
            _ => new Decision(Animate: windowsAnimations, Reduced: false),
        };
    }

    /// <summary>The half-speed-to-double-speed multiplier applied to every duration.</summary>
    public static double Speed(double configured) => Math.Clamp(configured, 0.5, 2.0);

    /// <summary>A duration after the speed multiplier: faster settings make it shorter.</summary>
    public static TimeSpan Scale(TimeSpan duration, double speed) =>
        TimeSpan.FromMilliseconds(duration.TotalMilliseconds / Speed(speed));
}
