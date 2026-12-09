namespace Amberpane;

/// <summary>
/// The angle arithmetic behind the analog clock's three hands.
/// </summary>
/// <remarks>
/// A hand is animated towards the angle the current time implies, and the angle it is
/// animated towards has to keep increasing even though the raw angle wraps from 360 to 0
/// every turn. The first version of this added 360 whenever the raw angle was more than
/// 180 smaller than the last one, which looks right and is not: the accumulated angle
/// drifted a whole turn ahead of the raw angle over each minute, so at :00 the "wrap" it
/// was correcting for was a full turn *backwards* - the second hand swept a complete turn
/// counterclockwise and snapped onto zero, once a minute. Reported by the owner watching
/// it, and reproducible: with 1-second ticks at 60 s/min the accumulator reaches ~714
/// degrees while the hand is drawn at ~360.
///
/// <see cref="Advance"/> is the whole fix: always move forward by the shortest distance
/// between the two angles. That is what a clock does - it never runs backwards - and it
/// leaves the accumulated value within a few hundred degrees of the drawn one, so the
/// per-turn wrap is a normal 6-degree step instead of a correction.
/// </remarks>
internal static class ClockMath
{
    /// <summary>
    /// The next angle for a hand that is currently at <paramref name="current"/> degrees
    /// and whose true position is <paramref name="raw"/> degrees (0-360).
    /// </summary>
    public static double Advance(double current, double raw)
    {
        double step = (raw - current) % 360;
        if (step < 0) step += 360;
        return current + step;
    }
}
