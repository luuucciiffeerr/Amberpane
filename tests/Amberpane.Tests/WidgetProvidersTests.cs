using System;
using System.Linq;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// "A widget that is off does no work" is only true if every widget says which work it
/// switches off. These tests keep that declaration complete: a new card that forgets to
/// declare a provider (or declares one for an id that does not exist) fails here instead of
/// quietly running in the background while it looks disabled.
/// </summary>
public class WidgetProvidersTests
{
    private static string[] CatalogIds() =>
        WidgetCatalog.All.Select(w => w.Descriptor.Id).ToArray();

    [Fact]
    public void Every_catalog_widget_declares_its_provider_or_says_it_is_display_only()
    {
        var missing = CatalogIds()
            .Where(id => !WidgetProviders.ByWidget.ContainsKey(id) &&
                         !WidgetProviders.DisplayOnly.Contains(id))
            .ToArray();

        Assert.True(missing.Length == 0,
            "widgets with no provider declaration (add one to WidgetProviders.ByWidget, or to " +
            "DisplayOnly if the card only draws what someone else fetched): " + string.Join(", ", missing));
    }

    [Fact]
    public void No_widget_is_declared_twice()
    {
        var both = WidgetProviders.ByWidget.Keys
            .Where(id => WidgetProviders.DisplayOnly.Contains(id))
            .ToArray();

        Assert.True(both.Length == 0,
            "widgets listed as both a provider and display-only: " + string.Join(", ", both));
    }

    [Fact]
    public void Every_declared_provider_belongs_to_a_widget_that_exists()
    {
        var ids = CatalogIds();
        var unknown = WidgetProviders.ByWidget.Keys.Where(id => !ids.Contains(id)).ToArray();
        var unknownDisplay = WidgetProviders.DisplayOnly.Where(id => !ids.Contains(id)).ToArray();

        Assert.True(unknown.Length == 0, "provider rows with no widget: " + string.Join(", ", unknown));
        Assert.True(unknownDisplay.Length == 0, "display-only rows with no widget: " + string.Join(", ", unknownDisplay));
    }

    [Fact]
    public void The_battery_card_declares_its_own_provider()
    {
        // The newest widget is the proof that the rule survives a contributor who has
        // never seen this file: it gates its own poll and says so here.
        Assert.True(WidgetProviders.ByWidget.ContainsKey("pc-battery"),
            "pc-battery was added without declaring the poll it switches off");
    }

    [Fact]
    public void Every_group_only_names_widgets_that_exist()
    {
        var ids = CatalogIds();
        foreach (var group in new[] { WidgetProviders.PhoneSide, WidgetProviders.Metrics, WidgetProviders.ProcessTables })
            Assert.All(group, id => Assert.Contains(id, ids));
    }

    [Fact]
    public void Every_declared_provider_has_a_name_someone_can_act_on()
    {
        Assert.All(WidgetProviders.ByWidget, kv =>
            Assert.False(string.IsNullOrWhiteSpace(kv.Value), "empty provider description for " + kv.Key));
    }

    [Fact]
    public void A_group_is_enabled_only_when_one_of_its_widgets_is_on()
    {
        Assert.True(WidgetProviders.AnyEnabled(id => id == "notifications", WidgetProviders.PhoneSide));
        Assert.True(WidgetProviders.AnyEnabled(id => id == "pc-gpu", WidgetProviders.Metrics));
        Assert.False(WidgetProviders.AnyEnabled(_ => false, WidgetProviders.Metrics));
        Assert.True(WidgetProviders.AnyEnabled(_ => true, WidgetProviders.ProcessTables));
    }

    [Fact]
    public void An_empty_group_is_never_enabled()
    {
        // A provider with no widgets behind it must not run: nothing can be showing it.
        Assert.False(WidgetProviders.AnyEnabled(_ => true, Array.Empty<string>()));
    }

    [Fact]
    public void The_phone_half_is_one_poll_shared_by_three_cards()
    {
        // The received strip reads ForegroundPhone, which the phone cards own; if any of the
        // three is on the poll has to keep running for all of them.
        Assert.Equal(new[] { "phone-primary", "phone-secondary", "notifications" }, WidgetProviders.PhoneSide);
        Assert.Contains("notifications", WidgetProviders.ByWidget.Keys);
    }
}
