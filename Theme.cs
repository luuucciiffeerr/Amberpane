using System;
using Microsoft.Win32;

namespace Amberpane;

/// <summary>
/// Dark, light, or whatever Windows is set to.
/// </summary>
/// <remarks>
/// The default is <see cref="Dark"/>, which is what the panel has always looked like: a
/// stranger who never opens Settings gets the same panel they would have got before this
/// existed, and nobody's panel changes colour on upgrade because Microsoft shipped a light
/// taskbar. "system" is there for people who want the panel to follow the desktop's own
/// setting, and it is read live: the panel re-applies when Windows tells it the theme
/// changed.
/// </remarks>
internal static class Theme
{
    public const string Dark = "dark";
    public const string Light = "light";
    public const string System = "system";

    /// <summary>What Windows is set to, for the "system" choice and for defaults.</summary>
    public static bool SystemPrefersLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v != 0;
        }
        catch
        {
            // No registry, no answer: dark is the panel's own default.
            return false;
        }
    }

    /// <summary>True when the panel should draw itself light.</summary>
    public static bool IsLight(string? choice) => Normalise(choice) switch
    {
        Light => true,
        Dark => false,
        _ => SystemPrefersLight(),
    };

    /// <summary>
    /// One theme's surface ramp: saturation and lightness for each palette step, all tinted
    /// from the accent hue. Kept as data rather than constants inside the paint method so
    /// ThemeTests can measure the contrast the ramps actually produce.
    /// </summary>
    public readonly record struct Ramp(
        double BgS, double BgL, double SurfaceS, double SurfaceL,
        double CardS, double CardL, double CardAltS, double CardAltL,
        double ChipS, double ChipL, double LineS, double LineL,
        double LineSoftS, double LineSoftL, double AccentS, double AccentL,
        double AccentFillS, double AccentFillL,
        double TextS, double TextL, double DimS, double DimL);

    /// <summary>The panel as it has always looked: near-black surfaces, light text.</summary>
    /// <remarks>
    /// Text and dim ink were lifted (and accent text brightened) so numbers and labels stay
    /// clearly readable over the per-launch aurora glows; dim now clears 7:1 against a card
    /// instead of hovering just over AA once any opacity multiplier was applied.
    /// </remarks>
    public static readonly Ramp DarkRamp = new(
        0.42, 0.050, 0.42, 0.090, 0.40, 0.120, 0.42, 0.175,
        0.44, 0.215, 0.46, 0.270, 0.40, 0.165, 0.62, 0.700,
        0.62, 0.630,
        0.12, 0.970, 0.14, 0.700);

    /// <summary>Near-white surfaces tinted by the hue, with a darker accent and text.</summary>
    public static readonly Ramp LightRamp = new(
        0.22, 0.958, 0.20, 0.984, 0.18, 1.000, 0.24, 0.955,
        0.28, 0.915, 0.26, 0.830, 0.22, 0.890, 0.58, 0.440,
        // The fill stays light enough to carry the panel's dark ink; only text uses the
        // darker accent above. Same hue, two jobs.
        0.62, 0.600,
        // 0.29 rather than 0.42: on a green hue a dim at 0.42 measured 4.34:1 against the
        // card, under AA, and the test in ThemeTests is what caught it; 0.29 clears 10:1.
        0.30, 0.135, 0.22, 0.290);

    /// <summary>The stored value, spelled the way the settings file expects.</summary>
    public static string Normalise(string? choice) => choice?.Trim().ToLowerInvariant() switch
    {
        Light => Light,
        Dark => Dark,
        _ => System,
    };
}
