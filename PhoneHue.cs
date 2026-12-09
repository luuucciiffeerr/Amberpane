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
    /// <summary>
    /// The hue the panel ships with: what it wears when no phone has reported and nobody has
    /// chosen an accent either.
    /// </summary>
    public const double ShippedHue = 108;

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

    /// <summary>
    /// The hue to wear when there is no phone to ask about at all - the first seconds after a
    /// launch. The accent if one was chosen, otherwise 
    /// <see cref="ShippedHue"/>.
    ///
    /// Deliberately not <see cref="Resolve"/> with an empty device: that falls through to
    /// <see cref="Derive"/>, and hashing nothing gives an arbitrary colour, so a stranger's
    /// first launch would open on something the panel has never looked like.
    /// </summary>
    public static double Idle(int accentHue) =>
        accentHue < 0 ? ShippedHue : ((accentHue % 360) + 360) % 360;
}
