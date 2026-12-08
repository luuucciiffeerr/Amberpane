using System;

namespace Amberpane;

/// <summary>
/// Whether a notification arrival deserves a pulse. Split out of the window so the rules
/// can be tested without a phone, a screen or a game running: the first poll is a baseline
/// rather than an event, Do Not Disturb and a fullscreen app stay quiet, Windows' animation
/// switch is obeyed, and a burst inside the cooldown is coalesced into one pulse so the
/// rate stays far below the WCAG 2.3.1 threshold of three per second.
/// </summary>
public static class FlashTrigger
{
    public readonly record struct Input(
        bool Primed,
        int Arrivals,
        bool Enabled,
        bool PhoneDnd,
        bool WindowsAnimations,
        bool FullscreenApp,
        bool NetworkOff,
        TimeSpan SinceLastFlash,
        double CooldownMs);

    public readonly record struct Decision(bool Flash, bool Prime, string Reason)
    {
        public static readonly Decision No = new(false, false, "no arrivals");
    }

    public static Decision Evaluate(in Input i)
    {
        // The first observation is a baseline: everything already on the phone is not news.
        if (!i.Primed) return new Decision(Flash: false, Prime: true, Reason: "first poll is a baseline");
        if (i.NetworkOff) return new Decision(false, false, "network off");
        if (i.Arrivals <= 0) return Decision.No;
        if (!i.Enabled) return new Decision(false, false, "flash is off");
        if (i.PhoneDnd) return new Decision(false, false, "phone in do not disturb");
        if (!i.WindowsAnimations) return new Decision(false, false, "windows animations are off");
        if (i.FullscreenApp) return new Decision(false, false, "a fullscreen app owns the screen");

        // Clamped the same way the panel clamps it: a hand-edited file cannot make the
        // cooldown zero and turn this into a strobe.
        double cooldown = Math.Clamp(i.CooldownMs, 300, 10_000);
        if (i.SinceLastFlash.TotalMilliseconds < cooldown)
            return new Decision(false, false, "inside the cooldown");

        return new Decision(true, false, "new notification");
    }
}
