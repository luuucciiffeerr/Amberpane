using System;
using Xunit;

namespace Amberpane.Tests;

public class UntilTimerTests
{
    private static readonly DateTime Start = new(2026, 12, 26);
    private static readonly DateTime Target = new(2027, 5, 6);

    [Fact]
    public void The_next_sixth_of_may_is_sixteen_ordibehesht()
    {
        // 16 Ordibehesht 1406 is 6 May 2027; the Jalali helper must agree.
        var (jy, jm, jd) = MainWindow.ToJalali(Target);
        Assert.Equal(1406, jy);
        Assert.Equal(2, jm);
        Assert.Equal(16, jd);
        Assert.Equal(Target, UntilTimer.NextTarget(Start));
    }

    [Fact]
    public void A_target_today_or_past_moves_to_next_year()
    {
        Assert.Equal(new DateTime(2027, 5, 6), UntilTimer.NextTarget(new DateTime(2027, 5, 6)));
        Assert.Equal(new DateTime(2027, 5, 6), UntilTimer.NextTarget(new DateTime(2027, 5, 5)));
    }

    [Fact]
    public void First_day_shows_zero_percent_and_all_days_left()
    {
        var p = UntilTimer.Compute(Start, Target, Start);
        Assert.True(p.Valid);
        Assert.Equal("active", p.State);
        Assert.Equal(0, p.ElapsedDays);
        Assert.Equal(131, p.TotalDays);
        Assert.Equal(131, p.DaysLeft);
        Assert.Equal(0, p.Percent);
        Assert.Equal(0, p.Fraction);
    }

    [Fact]
    public void Halfway_shows_half_the_ring()
    {
        var mid = Start.AddDays(65);
        var p = UntilTimer.Compute(Start, Target, mid);
        Assert.Equal(65, p.ElapsedDays);
        Assert.Equal(66, p.DaysLeft);
        Assert.InRange(p.Percent, 49, 50);
        Assert.InRange(p.Fraction, 0.49, 0.51);
    }

    [Fact]
    public void Target_day_and_later_are_done_and_full()
    {
        var p = UntilTimer.Compute(Start, Target, Target);
        Assert.Equal("done", p.State);
        Assert.Equal(0, p.DaysLeft);
        Assert.Equal(100, p.Percent);
        Assert.Equal(1.0, p.Fraction);

        var late = UntilTimer.Compute(Start, Target, Target.AddDays(9));
        Assert.Equal("done", late.State);
        Assert.Equal(100, late.Percent);
        Assert.Equal(0, late.DaysLeft);
    }

    [Fact]
    public void Before_the_start_shows_upcoming_with_the_full_count()
    {
        var p = UntilTimer.Compute(Start, Target, Start.AddDays(-3));
        Assert.Equal("upcoming", p.State);
        Assert.Equal(0, p.Percent);
        Assert.Equal(134, p.DaysLeft);
    }

    [Fact]
    public void Bad_or_reversed_dates_are_invalid_not_a_crash()
    {
        Assert.False(UntilTimer.Compute(Target, Start, Start).Valid);
        Assert.False(UntilTimer.Compute(Start, Start, Start).Valid);
        Assert.False(UntilTimer.Compute(Start, new UntilTimerPrefs { StartDate = "nope", TargetDate = "2027-05-06" }).Valid);
        Assert.False(UntilTimer.Compute(Start, new UntilTimerPrefs { Enabled = false, StartDate = "2026-12-26", TargetDate = "2027-05-06" }).Valid);
    }

    [Fact]
    public void First_use_seeds_today_and_next_sixth_of_may_once()
    {
        var prefs = new UntilTimerPrefs();
        Assert.True(prefs.EnsureSeeded(Start));
        Assert.Equal("2026-12-26", prefs.StartDate);
        Assert.Equal("2027-05-06", prefs.TargetDate);

        var copy = prefs.StartDate;
        Assert.False(prefs.EnsureSeeded(Start.AddDays(10)));
        Assert.Equal(copy, prefs.StartDate);
    }
}
