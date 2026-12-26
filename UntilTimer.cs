using System;
using System.Globalization;

namespace Amberpane;

/// <summary>
/// What the round "until" countdown shows on one day: how far the time between the start
/// date and the target date has run, as elapsed days, days left, a 0-1 fraction for the
/// ring and a rounded percent. A pure function of three dates, so every boundary
/// (before start, first day, day before target, target day, after target) is unit-tested
/// without a clock or a window.
/// </summary>
public readonly record struct UntilProgress(
    bool Valid,
    string State,
    int ElapsedDays,
    int TotalDays,
    int DaysLeft,
    double Fraction,
    int Percent)
{
    public static readonly UntilProgress Invalid = new(false, "invalid", 0, 0, 0, 0, 0);
}

/// <summary>
/// The until-date timer. Defaults: start = the day it is first seen, target = the next
/// 6 May (16 Ordibehesht). Dates are stored as yyyy-MM-dd in prefs.json and editable in
/// Settings > General.
/// </summary>
public static class UntilTimer
{
    public const string DateFormat = "yyyy-MM-dd";

    public static bool TryParse(string? text, out DateTime date) =>
        DateTime.TryParseExact((text ?? "").Trim(), DateFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out date);

    public static string Format(DateTime date) =>
        date.ToString(DateFormat, CultureInfo.InvariantCulture);

    /// <summary>This year's 6 May if it is today or still ahead, otherwise next year's (16 Ordibehesht).</summary>
    public static DateTime NextTarget(DateTime today)
    {
        var day = today.Date;
        var target = new DateTime(day.Year, 5, 6);
        if (target < day) target = target.AddYears(1);
        return target;
    }

    public static UntilProgress Compute(DateTime today, UntilTimerPrefs prefs)
    {
        if (!prefs.Enabled) return UntilProgress.Invalid;
        if (!TryParse(prefs.StartDate, out var start) || !TryParse(prefs.TargetDate, out var target))
            return UntilProgress.Invalid;
        return Compute(start, target, today);
    }

    public static UntilProgress Compute(DateTime start, DateTime target, DateTime today)
    {
        start = start.Date;
        target = target.Date;
        today = today.Date;

        int total = (target - start).Days;
        if (total <= 0) return UntilProgress.Invalid;

        int elapsed = Math.Clamp((today - start).Days, 0, total);
        double fraction = (double)elapsed / total;
        int percent = (int)Math.Round(fraction * 100.0, MidpointRounding.AwayFromZero);
        int daysLeft = Math.Max(0, (target - today).Days);
        string state = today < start ? "upcoming" : today >= target ? "done" : "active";

        return new UntilProgress(true, state, elapsed, total, daysLeft, fraction, percent);
    }
}
