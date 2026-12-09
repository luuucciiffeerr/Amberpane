using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The to-do tool's data: the shape it is read into, the input rules it shares with the CLI,
/// and the edits that go back to the same file the CLI reads. The last group is the point -
/// a panel and a CLI that disagree about the file's shape would corrupt each other's work.
/// </summary>
public class TodoTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "amberpane-todo-" + Guid.NewGuid().ToString("N"));
    private readonly string? _previous;

    public TodoTests()
    {
        Directory.CreateDirectory(_folder);
        _previous = Todo.OverridePath;
        Todo.OverridePath = Path.Combine(_folder, "tasks.json");
    }

    public void Dispose()
    {
        Todo.OverridePath = _previous;
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    private const string Sample = """
        {
          "tasks": [
            {"type":"task","text":"buy milk","done":false,"priority":"1","due":"2026-07-01","created":"2026-06-01"},
            {"type":"task","text":"fix bug","done":true,"priority":null,"due":null,"created":"2026-06-02"}
          ],
          "tags": [
            {"type":"tag","name":"work","tasks":[
                {"type":"task","text":"review PR","done":false,"priority":null,"due":null,"created":"2026-06-03"}
              ],
              "tags":[
                {"type":"tag","name":"dev","tasks":[
                    {"type":"task","text":"deep work","done":false,"priority":"2","due":null,"created":"2026-06-04"}
                  ],"tags":[]}
              ]}
          ],
          "_version": "1.0.0"
        }
        """;

    [Fact]
    public void The_root_list_comes_first_and_keeps_the_files_order()
    {
        var doc = Todo.Parse(Sample);
        Assert.True(doc.Usable);
        Assert.Equal("Inbox", doc.Groups[0].Label);
        Assert.Equal(new[] { "buy milk", "fix bug" }, doc.Groups[0].Tasks.Select(t => t.Text));
        Assert.Equal(new[] { 0, 1 }, doc.Groups[0].Tasks.Select(t => t.Index));
        Assert.True(doc.Groups[0].Tasks[1].Done);
        Assert.Equal("1", doc.Groups[0].Tasks[0].Priority);
    }

    [Fact]
    public void Tags_are_groups_and_a_tag_inside_a_tag_is_read_only()
    {
        var doc = Todo.Parse(Sample);
        var work = doc.Groups.Single(g => g.Label == "work");
        var dev = doc.Groups.Single(g => g.Label == "work / dev");

        Assert.False(work.Nested);
        Assert.Equal(new[] { "work" }, work.Path);
        Assert.Equal("review PR", work.Tasks[0].Text);

        // The tool's own API cannot address a task inside a nested tag; the panel says so
        // rather than offering a button that would fail.
        Assert.True(dev.Nested);
        Assert.Equal(new[] { "work", "dev" }, dev.Path);
    }

    [Fact]
    public void Counts_and_the_empty_case()
    {
        var doc = Todo.Parse(Sample);
        Assert.Equal(4, doc.Total);
        Assert.Equal(3, doc.Open);
        Assert.Equal(1, doc.Done);
        Assert.Equal("3 open \u00b7 4 total", doc.Summary);

        var empty = Todo.Parse("{\"tasks\":[],\"tags\":[]}");
        Assert.True(empty.Empty);
        Assert.Equal("nothing yet", empty.Summary);
    }

    [Fact]
    public void An_absent_file_is_not_an_error_and_an_encrypted_one_explains_itself()
    {
        Assert.True(Todo.Load().Missing);

        File.WriteAllBytes(Todo.FilePath, new byte[] { 0x67, 0x41, 0x41, 0x41, 0x00, 0xFF, 0xFE, 0x01 });
        var doc = Todo.Load();
        Assert.False(doc.Usable);
        Assert.Contains("encrypted", doc.Error);
    }

    [Fact]
    public void The_cli_s_inline_syntax_is_kept_identical()
    {
        var parsed = Todo.ParseInput("buy milk !1 @2026-01-31 #Work #home");
        Assert.Equal("buy milk", parsed.Text);
        Assert.Equal("1", parsed.Priority);
        Assert.Equal("2026-01-31", parsed.Due);
        Assert.Equal(new[] { "work", "home" }, parsed.Tags);

        var plain = Todo.ParseInput("just   some    words");
        Assert.Equal("just some words", plain.Text);
        Assert.Equal("", plain.Priority);
        Assert.Equal("", plain.Due);
        Assert.Empty(plain.Tags);

        // !4 and a malformed date are text, not a priority and a due date.
        var notSpecial = Todo.ParseInput("call !4 @31-01-2026");
        Assert.Equal("call !4 @31-01-2026", notSpecial.Text);
        Assert.Equal("", notSpecial.Priority);
        Assert.Equal("", notSpecial.Due);
    }

    [Fact]
    public void Due_dates_read_the_way_the_cli_prints_them()
    {
        var today = new DateTime(2026, 6, 15);
        Assert.Equal(("overdue 2026-06-10", TodoUrgency.Overdue), Todo.DueLabel("2026-06-10", today));
        Assert.Equal(("today", TodoUrgency.Soon), Todo.DueLabel("2026-06-15", today));
        Assert.Equal(("2026-06-18", TodoUrgency.Soon), Todo.DueLabel("2026-06-18", today));
        Assert.Equal(("2026-06-30", TodoUrgency.Later), Todo.DueLabel("2026-06-30", today));
        Assert.Equal(("next week", TodoUrgency.None), Todo.DueLabel("next week", today));
        Assert.Equal(("", TodoUrgency.None), Todo.DueLabel("", today));
    }

    [Fact]
    public void The_cli_renderer_paints_the_same_line_the_panel_does()
    {
        var doc = Todo.Parse(Sample);
        var today = new DateTime(2026, 7, 1);
        Assert.Equal("[ ] ! buy milk  (today)", Todo.Line(doc.Groups[0].Tasks[0], today));
        Assert.Equal("[x] fix bug", Todo.Line(doc.Groups[0].Tasks[1], today));
    }

    [Fact]
    public void An_add_lands_in_the_same_shape_the_cli_writes()
    {
        var today = new DateTime(2026, 6, 15);
        Assert.True(Todo.Add("write notes", "2", "2026-06-20", Array.Empty<string>(), today));

        var json = File.ReadAllText(Todo.FilePath);
        Assert.Contains("\"type\": \"task\"", json);
        Assert.Contains("\"created\": \"2026-06-15\"", json);

        var doc = Todo.Load();
        var item = doc.Groups[0].Tasks.Single();
        Assert.Equal("write notes", item.Text);
        Assert.Equal("2", item.Priority);
        Assert.Equal("2026-06-20", item.Due);
        Assert.False(item.Done);
    }

    [Fact]
    public void Adding_into_a_tag_creates_the_tag_structure_the_cli_expects()
    {
        Assert.True(Todo.Add("review PR", "", "", new[] { "work" }, new DateTime(2026, 6, 15)));

        var doc = Todo.Load();
        var work = doc.Groups.Single(g => g.Label == "work");
        Assert.Equal("review PR", work.Tasks.Single().Text);
        Assert.Empty(doc.Groups[0].Tasks);          // the Inbox stayed empty

        // The CLI's own reader has to agree: name, type and an empty children list.
        var json = File.ReadAllText(Todo.FilePath);
        Assert.Contains("\"type\": \"tag\"", json);
        Assert.Contains("\"name\": \"work\"", json);
    }

    [Fact]
    public void Done_update_and_delete_address_the_task_in_the_file()
    {
        Assert.True(Todo.Add("one", "", "", Array.Empty<string>(), new DateTime(2026, 6, 15)));
        Assert.True(Todo.Add("two", "", "", Array.Empty<string>(), new DateTime(2026, 6, 15)));

        Assert.True(Todo.SetDone(Array.Empty<string>(), 0, true, "one"));
        Assert.True(Todo.Update(Array.Empty<string>(), 1, "two renamed", "3", "2026-07-01", "two"));

        var doc = Todo.Load();
        Assert.True(doc.Groups[0].Tasks[0].Done);
        Assert.Equal("two renamed", doc.Groups[0].Tasks[1].Text);
        Assert.Equal("3", doc.Groups[0].Tasks[1].Priority);

        Assert.True(Todo.Delete(Array.Empty<string>(), 0, "one"));
        doc = Todo.Load();
        Assert.Equal("two renamed", doc.Groups[0].Tasks.Single().Text);
    }

    [Fact]
    public void A_task_that_changed_underneath_is_not_overwritten()
    {
        Assert.True(Todo.Add("original", "", "", Array.Empty<string>(), new DateTime(2026, 6, 15)));

        // Someone else edited it in the CLI between the panel drawing and the click.
        Assert.False(Todo.SetDone(Array.Empty<string>(), 0, true, "something else"));
        Assert.Contains("changed", Todo.LastError);
        Assert.False(Todo.Load().Groups[0].Tasks[0].Done);
    }

    [Fact]
    public void Clear_completed_walks_every_list_including_nested_tags()
    {
        File.WriteAllText(Todo.FilePath, Sample);
        Assert.Equal(1, Todo.ClearCompleted());

        var doc = Todo.Load();
        Assert.Equal(3, doc.Total);
        Assert.DoesNotContain(doc.Groups[0].Tasks, t => t.Done);
    }

    [Fact]
    public void A_write_on_an_encrypted_file_fails_with_an_explanation_rather_than_corrupting_it()
    {
        var original = new byte[] { 0x67, 0x41, 0x41, 0x41, 0x00, 0xFF, 0xFE, 0x01 };
        File.WriteAllBytes(Todo.FilePath, original);

        Assert.False(Todo.Add("safe?", "", "", Array.Empty<string>(), new DateTime(2026, 6, 15)));
        Assert.Contains("encrypted", Todo.LastError);
        Assert.Equal(original, File.ReadAllBytes(Todo.FilePath));
    }
}
