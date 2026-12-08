using System;
using System.Collections.Generic;
using System.Linq;

namespace Amberpane;

/// <summary>
/// Which provider each widget switches off.
///
/// The rule the panel lives by (and the guide tells every contributor): <b>a widget that is
/// off does no work</b>. Not fewer requests - none. No discovery, no poll, no radio, no disk
/// scan for a card nobody can see. This table is what makes that rule checkable instead of
/// a promise: every catalog widget appears exactly once, either here with the provider it
/// gates, or in <see cref="DisplayOnly"/> as a card that has no provider at all.
///
/// A new widget that forgets to declare itself fails <c>WidgetProvidersTests</c>, which is
/// the point - the alternative is a card that looks disabled while its provider keeps
/// running in the background.
/// </summary>
public static class WidgetProviders
{
    /// <summary>
    /// widget id -> the work it switches off. The stages ask for these ids by name (through
    /// <see cref="AnyEnabled"/>), so the table is load-bearing rather than documentation
    /// that drifts away from the code.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> ByWidget =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["phone-primary"] = "NectarClient status, local devices and device details",
            ["phone-secondary"] = "NectarClient agent device list and second-phone notifications",
            ["notifications"] = "NectarClient timeline (the received strip)",
            ["ai-usage"] = "ClaudeUsage.FetchAsync",
            ["earbuds"] = "EarbudsService.PollAsync (the radio)",
            ["launcher-profiles"] = "BrowserProfiles.Discover (disk scan)",
            ["pc-cpu"] = "SystemMetrics sampling",
            ["pc-ram"] = "SystemMetrics sampling",
            ["pc-gpu"] = "SystemMetrics sampling (NVML)",
            ["pc-temps"] = "SystemMetrics sampling",
            ["pc-disk"] = "SystemMetrics sampling",
            ["pc-net"] = "SystemMetrics sampling",
            ["pc-battery"] = "BatteryService.PollAsync",
            ["process-ram"] = "the process table pass",
            ["process-cpu"] = "the process table pass",
        };

    /// <summary>Cards that draw shared state somebody else already fetched.</summary>
    public static readonly string[] DisplayOnly =
    {
        "clock-calendar", "calendar-strip", "pinned-apps",
    };

    /// <summary>
    /// True when at least one of the ids is on in the active preset. Stages take a group
    /// because one provider feeds several cards: six metric cards share one sampler, two
    /// tables share one pass, and the phone half is one poll that three cards read.
    /// </summary>
    public static bool AnyEnabled(Func<string, bool> isEnabled, IReadOnlyList<string> group)
    {
        if (isEnabled is null) throw new ArgumentNullException(nameof(isEnabled));
        if (group is null) throw new ArgumentNullException(nameof(group));
        for (int i = 0; i < group.Count; i++)
            if (isEnabled(group[i])) return true;
        return false;
    }

    /// <summary>The phone half: one poll feeds the phone cards and the received strip.</summary>
    public static readonly string[] PhoneSide = { "phone-primary", "phone-secondary", "notifications" };

    /// <summary>The metric cards, which share a single sampler.</summary>
    public static readonly string[] Metrics = { "pc-cpu", "pc-ram", "pc-gpu", "pc-temps", "pc-disk", "pc-net" };

    /// <summary>The two process tables, which share a single pass.</summary>
    public static readonly string[] ProcessTables = { "process-ram", "process-cpu" };
}
