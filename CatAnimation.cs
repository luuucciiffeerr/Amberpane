using System;

namespace Amberpane;

/// <summary>What the cat is doing; each state has its own frames in the sheet.</summary>
public enum CatState { Walk, Sit, Sleep }

/// <summary>
/// The cat's schedule, kept pure so it can be tested without a window: how long it sits,
/// when it decides to sleep, and which frame of a state is showing.
///
/// Every duration is expressed in ticks of the existing 300 ms stepper - the panel has one
/// scheduler and the cat does not get its own timer (rule from the guide: never create a
/// timer in a widget). Frame counts come from the art itself, so a state and its sheet can
/// never disagree.
/// </summary>
public static class CatAnimation
{
    /// <summary>The stepper's period. One frame per tick while walking.</summary>
    public const int TickMs = 300;

    public static int Frames(CatState state) => state switch
    {
        CatState.Walk => 4,
        _ => 2,                       // sit blinks, sleep breathes: two frames each
    };

    /// <summary>
    /// The frame to draw. Walking advances every tick; sitting and sleeping advance every
    /// other tick, because a blink that flashes at walk speed is a strobe, not a blink.
    /// </summary>
    public static int FrameFor(CatState state, int tick)
    {
        int n = Frames(state);
        if (n <= 1) return 0;
        int step = state == CatState.Walk ? tick : tick / 2;
        return ((step % n) + n) % n;
    }

    public const string BehaviourFull = "full";
    public const string BehaviourPatrol = "patrol";
    public const string BehaviourQuiet = "quiet";

    /// <summary>The behaviours the settings offer, in the order it shows them.</summary>
    public static readonly string[] Behaviours = { BehaviourFull, BehaviourPatrol, BehaviourQuiet };

    public static string NormaliseBehaviour(string? behaviour) =>
        behaviour == BehaviourPatrol || behaviour == BehaviourQuiet ? behaviour : BehaviourFull;

    /// <summary>
    /// Chance that a walking tick turns into a sit. Patrol never stops (0), quiet sits most
    /// of the time, and full is the shipped rhythm: a cat that sits more than it walks is
    /// furniture.
    /// </summary>
    public static double SitChance(string? behaviour) => NormaliseBehaviour(behaviour) switch
    {
        BehaviourPatrol => 0,
        BehaviourQuiet => 0.25,
        _ => 0.012,
    };

    /// <summary>Chance that a pause becomes a nap. Patrol never gets that far.</summary>
    public static double NapChance(string? behaviour) => NormaliseBehaviour(behaviour) == BehaviourPatrol
        ? 0
        : 0.05;

    /// <summary>An idle pause: 4 to 12 seconds, in ticks (14 ticks is 4.2 s, 40 is 12 s).</summary>
    public static int SitTicks(Random random) => random.Next(14, 41);

    /// <summary>A nap: 18 to 60 seconds, in ticks.</summary>
    public static int SleepTicks(Random random) => random.Next(60, 201);

    /// <summary>
    /// Whether a pause turns into a nap. Low on purpose: a cat that sleeps on screen more
    /// often than it walks is a sleeping icon, not a pet.
    /// </summary>
    public static bool ShouldNap(Random random) => random.NextDouble() < 0.05;

    /// <summary>What happens when a pause runs out: back to walking, or a nap instead.</summary>
    public static CatState AfterPause(Random random) =>
        ShouldNap(random) ? CatState.Sleep : CatState.Walk;

    /// <summary>What happens when a nap runs out.</summary>
    public static CatState AfterSleep() => CatState.Walk;
}
