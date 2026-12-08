using System;

namespace Amberpane;

/// <summary>
/// Reads a hotkey string ("Ctrl+Alt+A") into the pair RegisterHotKey wants. Pure: which
/// keys are legal and what they mean is a rule, not a window, so it is tested like one.
/// </summary>
public static class Hotkey
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;

    /// <summary>False for anything that cannot be registered: empty, no key, unknown modifier.</summary>
    public static bool TryParse(string? text, out uint modifiers, out uint key)
    {
        modifiers = 0;
        key = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2) return false;            // a bare letter is not a hotkey

        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl": case "control": modifiers |= ModControl; break;
                case "alt": modifiers |= ModAlt; break;
                case "shift": modifiers |= ModShift; break;
                case "win": case "windows": modifiers |= ModWin; break;
                default: return false;                 // an unknown modifier is a typo, not a key
            }
        }

        var last = parts[^1];
        if (last.Length == 1 && char.IsLetterOrDigit(last[0]))
        {
            // Letters and digits are their own virtual-key codes in ASCII.
            key = char.ToUpperInvariant(last[0]);
            return true;
        }

        if (last.Length >= 2 && (last[0] is 'F' or 'f') &&
            int.TryParse(last.AsSpan(1), out int function) && function is >= 1 and <= 24)
        {
            key = (uint)(0x70 + function - 1);         // F1..F24
            return true;
        }

        return false;
    }

    /// <summary>What Windows shows for a registered combination, for logs and status lines.</summary>
    public static string Describe(uint modifiers, uint key)
    {
        var text = "";
        if ((modifiers & ModControl) != 0) text += "Ctrl+";
        if ((modifiers & ModAlt) != 0) text += "Alt+";
        if ((modifiers & ModShift) != 0) text += "Shift+";
        if ((modifiers & ModWin) != 0) text += "Win+";
        return text + (key is >= 0x70 and <= 0x87 ? "F" + (key - 0x70 + 1) : ((char)key).ToString());
    }
}
