using System;
using System.Collections.Generic;

namespace Amberpane;

/// <summary>
/// Which hue a phone gets. Three sources, in this order: the phone's own entry in
/// <see cref="UserPrefs.PhoneHues"/>, the panel accent (<see cref="UserPrefs.AccentHue"/>),
/// and a stable hash of the device so a phone with no settings at all still gets a colour
/// of its own.
/// </summary>
/// <remarks>
/// The order matters to the owner's desk: A55 is the accent (blue) and the A21s carries
/// its own green, so tapping the A21s recolours the whole panel and tapping back returns
/// to blue. Entries are looked up by device id first and name second, because a build or a
/// hand-edited file may know only one of them.
/// </remarks>
internal static class PhoneHue
{
    /// <summary>The phone's own hue, or null when it has no entry (or the entry is -1).</summary>
    public static double? Override(IDictionary<string, int>? hues, string? id, string? name)
    {
        if (hues is null) return null;
        if (!string.IsNullOrWhiteSpace(id) && hues.TryGetValue(id, out int byId) && byId >= 0)
            return byId % 360;
        if (!string.IsNullOrWhiteSpace(name) && hues.TryGetValue(name, out int byName) && byName >= 0)
            return byName % 360;
        return null;
    }

    /// <summary>
    /// A colour from the device alone, so the same phone is the same colour on every
    /// launch and two phones almost never collide. Deliberately not a table of model
    /// names: "this model is green" is one person's desk.
    /// </summary>
    public static double Derive(string? id, string? name)
    {
        uint hash = 2166136261;
        foreach (var c in (id ?? "") + (name ?? "")) hash = (hash ^ c) * 16777619;
        return hash % 360;
    }

    /// <summary>The hue this phone's accent should use, from the three sources above.</summary>
    public static double Resolve(IDictionary<string, int>? hues, string? id, string? name, int accentHue)
    {
        if (Override(hues, id, name) is double own) return own;
        if (accentHue >= 0) return ((accentHue % 360) + 360) % 360;
        return Derive(id, name);
    }
}
