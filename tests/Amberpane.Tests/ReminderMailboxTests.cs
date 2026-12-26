using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Amberpane.Tests;

public class ReminderMailboxTests
{
    [Fact]
    public void Parse_reads_items_from_the_bot_mailbox_payload()
    {
        string json = """
        {
          "ok": true,
          "items": [
            { "id": "7|2026-12-26T15:30:00+01:00", "reminderId": "7", "title": "Call the bank",
              "dueAt": "2026-12-26T15:30:00+01:00", "dueLocal": "Sat, 26 Dec 2026 15:30",
              "firedAt": "2026-12-26T14:30:00.000Z", "recurrence": "none" },
            { "id": "8|2026-12-26T16:00:00+01:00", "reminderId": "8", "title": "Stretch",
              "dueAt": "2026-12-26T16:00:00+01:00", "dueLocal": "", "firedAt": "", "recurrence": "daily" }
          ]
        }
        """;
        var res = ReminderMailbox.Parse(json);
        Assert.True(res.Ok);
        Assert.Equal(2, res.Items.Count);
        Assert.Equal("Call the bank", res.Items[0].Title);
        Assert.Equal("7", res.Items[0].ReminderId);
        Assert.Equal("daily", res.Items[1].Recurrence);
    }

    [Fact]
    public void Parse_skips_items_without_an_id_or_title()
    {
        var res = ReminderMailbox.Parse("""
        { "ok": true, "items": [ { "id": "", "title": "x" }, { "id": "1", "title": "" }, { "id": "2", "title": "ok" } ] }
        """);
        Assert.True(res.Ok);
        Assert.Single(res.Items);
        Assert.Equal("ok", res.Items[0].Title);
    }

    [Fact]
    public void Unauthorized_and_malformed_answers_are_errors_without_titles()
    {
        var bad = ReminderMailbox.Parse("""{ "ok": false, "error": "unauthorized" }""");
        Assert.False(bad.Ok);
        Assert.Equal("mailbox rejected the token", bad.Error);

        var html = ReminderMailbox.Parse("<html>login</html>");
        Assert.False(html.Ok);
        Assert.Contains("JSON", html.Error);
    }

    [Fact]
    public void BuildUrl_adds_the_mailbox_action_and_escapes_the_token()
    {
        Assert.Equal("https://script.google.com/macros/s/abc/exec?action=mailbox&token=a%2Bb%2Fc",
            ReminderMailbox.BuildUrl(" https://script.google.com/macros/s/abc/exec ", "a+b/c"));
        Assert.Equal("https://example.test/x?key=1&action=mailbox&token=t",
            ReminderMailbox.BuildUrl("https://example.test/x?key=1", "t"));
    }

    [Fact]
    public void When_formats_local_24h_time_and_falls_back_cleanly()
    {
        var item = new ReminderItem { DueAt = "2026-12-26T15:30:00+00:00" };
        var utc = TimeZoneInfo.Utc;
        Assert.Equal("Sat, 26 Dec \u00B7 15:30", ReminderFormat.When(item, utc));

        var noIso = new ReminderItem { DueAt = "not a date", DueLocal = "Sat, 26 Dec 2026 15:30" };
        Assert.Equal("Sat, 26 Dec 2026 15:30", ReminderFormat.When(noIso, utc));
    }
}

public class ReminderStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "amberpane-reminders-" + Guid.NewGuid().ToString("N") + ".json");

    public void Dispose()
    {
        try { File.Delete(_path); } catch { }
    }

    private static ReminderItem Item(string id, string title = "Reminder") =>
        new() { Id = id, ReminderId = id, Title = title };

    [Fact]
    public void Mailbox_items_show_oldest_first_so_the_newest_is_at_the_bottom()
    {
        var store = new ReminderStore();
        // The bot returns newest first.
        var added = store.Apply(new[] { Item("b"), Item("a") });
        Assert.Equal(new[] { "a", "b" }, added.Select(x => x.Id).ToArray());
        Assert.Equal(new[] { "a", "b" }, store.Active.Select(x => x.Id).ToArray());
    }

    [Fact]
    public void Same_delivery_is_not_added_twice_across_polls()
    {
        var store = new ReminderStore();
        Assert.Single(store.Apply(new[] { Item("a") }));
        Assert.Empty(store.Apply(new[] { Item("a") }));
        Assert.Single(store.Active);
    }

    [Fact]
    public void Ticking_erases_locally_and_stays_dismissed_even_if_the_mailbox_still_lists_it()
    {
        var store = new ReminderStore();
        store.Apply(new[] { Item("a") });
        Assert.True(store.Dismiss("a"));
        Assert.Empty(store.Active);
        Assert.Contains("a", store.Dismissed);

        // The bot never deletes its rows on our behalf, so the next poll sees it again.
        Assert.Empty(store.Apply(new[] { Item("a") }));
        Assert.Empty(store.Active);

        // A snooze or the next occurrence is a new delivery ID, so it pops up again.
        Assert.Single(store.Apply(new[] { Item("a|next") }));
    }

    [Fact]
    public void Active_cards_and_dismissed_ids_survive_a_restart()
    {
        var store = new ReminderStore();
        store.Apply(new[] { Item("a", "First"), Item("b", "Second") });
        store.Dismiss("a");
        store.Save(_path);

        var loaded = ReminderStore.Load(_path);
        Assert.Equal(new[] { "b" }, loaded.Active.Select(x => x.Id).ToArray());
        Assert.Equal("Second", loaded.Active[0].Title);
        Assert.Contains("a", loaded.Dismissed);
        Assert.Empty(loaded.Apply(new[] { Item("a"), Item("b") }));
    }

    [Fact]
    public void A_missing_or_broken_store_file_starts_empty_instead_of_crashing()
    {
        Assert.Empty(ReminderStore.Load(_path).Active);
        File.WriteAllText(_path, "{ not json");
        Assert.Empty(ReminderStore.Load(_path).Active);
    }

    [Fact]
    public void The_dismissed_list_is_capped_so_the_file_cannot_grow_forever()
    {
        var store = new ReminderStore();
        for (int i = 0; i < 620; i++) store.Dismiss("id-" + i);
        Assert.True(store.Dismissed.Count <= 500);
        Assert.DoesNotContain("id-0", store.Dismissed);
        Assert.Contains("id-619", store.Dismissed);
    }
}
