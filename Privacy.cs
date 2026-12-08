using System;

namespace Amberpane;

/// <summary>
/// On-screen privacy for text that came from the phone: notification bodies, chat notes,
/// file names.
///
/// Two treatments, both decided here rather than at each call site so the panel cannot
/// draw one surface private and another one open by accident:
///
///   - <b>mask</b> puts a bullet where every visible character was and keeps the
///     whitespace, so the line still occupies the space it would occupy - the shape of a
///     message without its content. Nothing reads it back; turning the setting off is
///     what brings the text back.
///   - <b>blur</b> leaves the text alone and lets the renderer blur it (see
///     <see cref="IsBlur"/>): the shape stays, a glance cannot read it, and a determined
///     screenshot still could. It is the softer of the two and says so.
///
/// Everything else - the chip that says CHAT, the time, the panel's own words - carries
/// no phone content and is drawn normally in every mode.
/// </summary>
public static class Privacy
{
    public const string Off = "off";
    public const string Blur = "blur";
    public const string Mask = "mask";

    /// <summary>The modes, in the order the settings show them: least to most private.</summary>
    public static readonly string[] Modes = { Off, Blur, Mask };

    /// <summary>Anything the settings file may contain maps to one of the three modes.</summary>
    public static string Normalise(string? mode) =>
        string.Equals(mode, Blur, StringComparison.OrdinalIgnoreCase) ? Blur :
        string.Equals(mode, Mask, StringComparison.OrdinalIgnoreCase) ? Mask : Off;

    public static bool IsBlur(string? mode) => Normalise(mode) == Blur;

    public static bool IsMask(string? mode) => Normalise(mode) == Mask;

    /// <summary>
    /// A bullet in place of every non-whitespace character. Whitespace is kept so a
    /// message and its mask occupy the same line and the list does not jump when the
    /// setting changes.
    /// </summary>
    public static string Masked(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (!char.IsWhiteSpace(chars[i])) chars[i] = '\u2022';
        return new string(chars);
    }

    /// <summary>The text to draw for a given mode. Blur is a render effect, not a rewrite.</summary>
    public static string Apply(string text, string? mode) => IsMask(mode) ? Masked(text) : text;

    /// <summary>The label the settings page shows, and the one it hands back.</summary>
    public static string Label(string? mode) => Normalise(mode) switch
    {
        Blur => "Blur",
        Mask => "Mask",
        _ => "Off",
    };

    /// <summary>How the settings page describes the current mode.</summary>
    public static string Describe(string? mode) => Normalise(mode) switch
    {
        Blur => "Blurred - the shape of the line stays, a glance cannot read it.",
        Mask => "Masked - a bullet in place of every character.",
        _ => "Off - phone text is drawn exactly as it arrives.",
    };
}
