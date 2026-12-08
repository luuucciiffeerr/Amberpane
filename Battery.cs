using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Amberpane;

/// <summary>
/// One reading of this PC's battery. <see cref="Available"/> is false when Windows has no
/// level to give - a desktop with no battery, or a driver that answers "unknown" - and
/// <see cref="Reason"/> then says why in plain language. A gap is never filled with 0 %:
/// a percentage nobody read is worse than no percentage at all.
/// <see cref="Detail"/> carries a suffix the card prints as-is (demo mode uses it to mark
/// the reading as a sample).
/// </summary>
public sealed record BatteryReading(
    bool Available,
    int Percent,
    bool Charging,
    bool? AcPower,
    string Reason,
    string Detail = "")
{
    /// <summary>The first paint, before the loop's first pass: honest, and not a number.</summary>
    public static BatteryReading Unread { get; } = new(false, 0, false, null, "No reading yet.");
}

/// <summary>
/// The words on the battery card. Pure functions of one reading, so the wording, the
/// clamping and the state choices are testable without a battery, a window or a laptop.
/// </summary>
public static class BatteryPresentation
{
    /// <summary>The percentage, or an honest gap: an unread battery is "--", never "0 %".</summary>
    public static string PercentText(BatteryReading reading) =>
        reading.Available ? reading.Percent + "%" : "--";

    /// <summary>True when the level is at or below the warn line; 0 (or less) never warns.</summary>
    public static bool IsLow(BatteryReading reading, int warnBelow) =>
        reading.Available && warnBelow > 0 && reading.Percent <= warnBelow;

    /// <summary>
    /// The line under the percentage. Every branch says what happened - charging, mains,
    /// battery, unknown - and "low" is spelled out rather than left to colour alone.
    /// </summary>
    public static string StateText(BatteryReading reading, int warnBelow)
    {
        var parts = new List<string>();

        if (!reading.Available)
        {
            parts.Add(string.IsNullOrWhiteSpace(reading.Reason) ? "Battery unavailable" : reading.Reason);
        }
        else
        {
            parts.Add(reading.Charging ? "Charging"
                : reading.AcPower == true ? (reading.Percent >= 100 ? "Fully charged" : "Plugged in")
                : reading.AcPower == false ? "On battery"
                : "Power source unknown");
            if (IsLow(reading, warnBelow)) parts.Add("low");
        }

        if (!string.IsNullOrWhiteSpace(reading.Detail)) parts.Add(reading.Detail);
        return string.Join(" - ", parts);
    }

    /// <summary>One line for widget.log, written only when the reading changes.</summary>
    public static string Describe(BatteryReading reading) =>
        reading.Available
            ? reading.Percent + "% " + (reading.Charging ? "charging"
                : reading.AcPower == true ? "on mains"
                : reading.AcPower == false ? "on battery"
                : "power source unknown")
            : "unavailable (" +
              (string.IsNullOrWhiteSpace(reading.Reason) ? "no reason given" : reading.Reason) + ")";
}

/// <summary>
/// The battery card's data source: one kernel call per reading, no socket, no disk and no
/// timer of its own - the panels loop is the only scheduler, so a widget that is off never
/// reaches this class. <see cref="Read"/> is a pure function of what Windows reports, which
/// is what makes the wording above testable.
/// </summary>
public sealed class BatteryService
{
    // SYSTEM_POWER_STATUS, as documented for GetSystemPowerStatus.
    private const byte FlagCharging = 8;
    private const byte FlagNoBattery = 128;
    private const byte FlagUnknown = 255;

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;        // 0 offline, 1 online, 255 unknown
        public byte BatteryFlag;         // 8 charging, 128 no battery, 255 unknown
        public byte BatteryLifePercent;  // 0-100, or 255 when Windows does not know
        public byte SystemStatusFlag;
        public int BatteryLifeTime;      // seconds left, or -1 when unknown
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    public BatteryReading Snapshot { get; private set; } = BatteryReading.Unread;

    /// <summary>Raised on the polling thread; the window marshals back with <c>Ui(...)</c>.</summary>
    public event Action<BatteryReading>? Updated;

    private BatteryReading _lastLogged = BatteryReading.Unread;

    /// <summary>
    /// One pass. Cheap by design: a single call that returns immediately, so the loop's
    /// stage budget is never spent here and no other panel can be held up by it.
    /// </summary>
    public async Task PollAsync(CancellationToken ct)
    {
        // One kernel call, run off the caller's thread so the loop's stage budget is
        // never spent waiting on it. A cancelled token ends the pass, not the loop.
        var reading = await Task.Run(Read, ct).ConfigureAwait(false);
        Snapshot = reading;
        Updated?.Invoke(reading);

        // One line per change, not per poll: widget.log has no size cap, and the first
        // line is what proves the stage ran when someone checks why it did not.
        if (!reading.Equals(_lastLogged))
        {
            _lastLogged = reading;
            Log.Write("battery: " + BatteryPresentation.Describe(reading));
        }
    }

    /// <summary>What Windows reports right now. Every unknown stays unknown.</summary>
    private static BatteryReading Read()
    {
        if (!GetSystemPowerStatus(out var status))
            return new BatteryReading(false, 0, false, null, "Windows would not report the battery");

        if ((status.BatteryFlag & FlagNoBattery) != 0)
            return new BatteryReading(false, 0, false, null, "No battery in this PC");

        if (status.BatteryFlag == FlagUnknown || status.BatteryLifePercent == FlagUnknown)
            return new BatteryReading(false, 0, false, null, "Windows does not report a battery level");

        // ACLineStatus 255 means "unknown", not "unplugged": it stays null so the card
        // can say the power source is unknown instead of claiming the PC is on battery.
        bool? ac = status.ACLineStatus switch { 0 => false, 1 => true, _ => null };

        return new BatteryReading(
            Available: true,
            Percent: Math.Clamp((int)status.BatteryLifePercent, 0, 100),
            Charging: (status.BatteryFlag & FlagCharging) != 0,
            AcPower: ac,
            Reason: "");
    }
}
