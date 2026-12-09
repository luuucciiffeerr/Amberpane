using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Amberpane;

/// <summary>How close a due date is. Drives colour only; the wording is <see cref="Todo.DueLabel"/>'s.</summary>
internal enum TodoUrgency { None, Later, Soon, Overdue }

/// <summary>One task as the panel shows it, plus where it lives in the file.</summary>
internal sealed class TodoItem
{
    public string Text = "";
    public bool Done;
    public string Priority = "";     // "" | "1" | "2" | "3"
    public string Due = "";          // yyyy-MM-dd, or whatever the file held
    public string Created = "";

    /// <summary>The tag path that owns this task; empty for the root list.</summary>
    public string[] Path = Array.Empty<string>();

    /// <summary>Position inside the owning list, which is how the file addresses it.</summary>
    public int Index;

    public string Tag => Path.Length == 0 ? "" : string.Join(" / ", Path);
}

/// <summary>One task list: the root, or one tag.</summary>
internal sealed class TodoGroup
{
    public string Label = "";
    public string[] Path = Array.Empty<string>();
    public List<TodoItem> Tasks = new();

    /// <summary>
    /// A tag under another tag. It is shown, but the tool's own API cannot address a task
    /// inside one, so the panel leaves it read-only rather than pretending it can.
    /// </summary>
    public bool Nested;

    public int Open => Tasks.Count(t => !t.Done);
    public int Done => Tasks.Count(t => t.Done);
}

/// <summary>A reading of the tool's data file: what to draw, or why it cannot be drawn.</summary>
internal sealed class TodoDocument
{
    public List<TodoGroup> Groups = new();

    /// <summary>Empty when the file was readable.</summary>
    public string Error = "";

    /// <summary>True when there is no data file yet: the tool has never run.</summary>
    public bool Missing;

    public bool Usable => Error.Length == 0;
    public int Total => Groups.Sum(g => g.Tasks.Count);
    public int Open => Groups.Sum(g => g.Open);
    public int Done => Groups.Sum(g => g.Done);
    public bool Empty => Total == 0;

    public string Summary => Total == 0 ? "nothing yet" : Open + " open \u00b7 " + Total + " total";
}

/// <summary>
/// The to-do tool's data, read and written where the tool keeps it. The CLI (`todo.py`) and
/// its local server both work on <c>%APPDATA%\todo\tasks.json</c>, so the panel edits the
/// same file: a task added here is a task the CLI shows, with no sync step and no service to
/// start. The rules the tool invented - inline <c>!1</c>, <c>@date</c> and <c>#tag</c>, nested
/// tags, the due wording - are kept here so the two can never disagree about a line's meaning.
/// </summary>
internal static class Todo
{
    private static readonly object Gate = new();

    private static readonly Regex PriorityWord = new("^![123]$", RegexOptions.Compiled);
    private static readonly Regex DueWord = new("^@\\d{4}-\\d{2}-\\d{2}$", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        // The tool writes UTF-8 with real characters (Python's ensure_ascii=False); match it
        // so a task in any language stays readable in both programs.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Set by `--todo-file` so a test never edits the real list.</summary>
    public static string? OverridePath { get; set; }

    /// <summary>Why the last change did not happen. Empty after one that did.</summary>
    public static string LastError { get; private set; } = "";

    /// <summary>
    /// The tool's own data file. A fresh profile (`--fresh-profile`) redirects it into that
    /// profile, so a test run cannot touch the list a person actually uses.
    /// </summary>
    public static string FilePath
    {
        get
        {
            if (OverridePath is { Length: > 0 } custom) return Path.GetFullPath(custom);
            if (AppData.OverrideDir is { Length: > 0 } profile)
                return Path.Combine(AppData.Dir, "todo", "tasks.json");
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "todo", "tasks.json");
        }
    }

    public static string Folder => Path.GetDirectoryName(FilePath) ?? AppData.Dir;

    // ---------------- reading ----------------

    public static TodoDocument Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new TodoDocument { Missing = true };
            return Parse(File.ReadAllText(FilePath));
        }
        catch (Exception ex)
        {
            return new TodoDocument { Error = ex.Message };
        }
    }

    /// <summary>
    /// Turns the file's text into the groups the window draws. Pure: no disk, no window, so
    /// the shape rules (a tag's tasks, a nested tag, a task with no priority at all) can be
    /// asserted in a test.
    /// </summary>
    public static TodoDocument Parse(string? json)
    {
        var doc = new TodoDocument();
        if (string.IsNullOrWhiteSpace(json)) return doc;

        JsonNode? node;
        try { node = JsonNode.Parse(json); }
        catch (JsonException)
        {
            doc.Error = "The to-do file is encrypted, or is not valid JSON. " +
                        "Unlock it with the tool (todo --decrypt) to edit it here.";
            return doc;
        }

        if (node is not JsonObject root)
        {
            doc.Error = "The to-do file is not a JSON object.";
            return doc;
        }

        var inbox = new TodoGroup { Label = "Inbox" };
        if (root["tasks"] as JsonArray is { } rootTasks)
        {
            for (int i = 0; i < rootTasks.Count; i++)
                if (ReadTask(rootTasks[i], Array.Empty<string>(), i) is { } item) inbox.Tasks.Add(item);
        }
        doc.Groups.Add(inbox);

        if (root["tags"] as JsonArray is { } tags) ReadTags(tags, Array.Empty<string>(), doc);
        return doc;
    }

    private static void ReadTags(JsonArray tags, string[] parent, TodoDocument doc)
    {
        foreach (var child in tags)
        {
            if (child is not JsonObject tag) continue;
            var name = Str(tag["name"]);
            if (name.Length == 0) continue;

            var path = parent.Append(name).ToArray();
            var group = new TodoGroup { Label = string.Join(" / ", path), Path = path, Nested = path.Length > 1 };
            if (tag["tasks"] as JsonArray is { } tasks)
            {
                for (int i = 0; i < tasks.Count; i++)
                    if (ReadTask(tasks[i], path, i) is { } item) group.Tasks.Add(item);
            }
            doc.Groups.Add(group);

            if (tag["tags"] as JsonArray is { } children) ReadTags(children, path, doc);
        }
    }

    private static TodoItem? ReadTask(JsonNode? node, string[] path, int index)
    {
        if (node is not JsonObject task) return null;
        return new TodoItem
        {
            Text = Str(task["text"]),
            Done = Bool(task["done"]),
            Priority = Str(task["priority"]),
            Due = Str(task["due"]),
            Created = Str(task["created"]),
            Path = path,
            Index = index,
        };
    }

    private static string Str(JsonNode? node)
    {
        if (node is null) return "";
        try { return node.GetValue<string>(); }
        catch { return node.ToString(); }
    }

    private static bool Bool(JsonNode? node)
    {
        try { return node?.GetValue<bool>() ?? false; }
        catch { return false; }
    }

    // ---------------- the tool's own input rules ----------------

    /// <summary>
    /// The CLI's inline syntax, kept identical: <c>buy milk !1 @2026-01-31 #work</c> becomes a
    /// task with priority 1, that due date and that tag. Words that are none of those are the
    /// task's text, in order.
    /// </summary>
    public static (string Text, string Priority, string Due, string[] Tags) ParseInput(string? input)
    {
        var words = new List<string>();
        var tags = new List<string>();
        string priority = "", due = "";

        foreach (var word in (input ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (PriorityWord.IsMatch(word)) { priority = word[1..]; continue; }
            if (DueWord.IsMatch(word)) { due = word[1..]; continue; }
            if (word.Length > 1 && word[0] == '#') { tags.Add(word[1..].ToLowerInvariant()); continue; }
            words.Add(word);
        }

        return (string.Join(' ', words).Trim(), priority, due, tags.ToArray());
    }

    /// <summary>The CLI's due wording, so both programs describe a deadline the same way.</summary>
    public static (string Text, TodoUrgency Urgency) DueLabel(string due, DateTime today)
    {
        if (string.IsNullOrWhiteSpace(due)) return ("", TodoUrgency.None);
        if (!DateTime.TryParseExact(due, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date))
            return (due, TodoUrgency.None);

        int days = (date.Date - today.Date).Days;
        if (days < 0) return ("overdue " + due, TodoUrgency.Overdue);
        if (days == 0) return ("today", TodoUrgency.Soon);
        if (days <= 3) return (due, TodoUrgency.Soon);
        return (due, TodoUrgency.Later);
    }

    /// <summary>A task line the way the CLI would print it, for the panel's own summary.</summary>
    public static string Line(TodoItem item, DateTime today)
    {
        var (label, _) = DueLabel(item.Due, today);
        string mark = item.Done ? "[x]" : "[ ]";
        string pri = item.Priority switch { "1" => "! ", "2" => "~ ", _ => "" };
        string due = label.Length == 0 ? "" : "  (" + label + ")";
        return mark + " " + pri + item.Text + due;
    }

    // ---------------- writing ----------------

    public static bool Add(string text, string priority, string due, string[] tagPath, DateTime today)
    {
        lock (Gate)
        {
            var root = ReadRoot();
            if (root is null) return false;

            var list = ListFor(root, tagPath, create: true);
            list.Add(new JsonObject
            {
                ["type"] = "task",
                ["text"] = text,
                ["done"] = false,
                ["priority"] = priority.Length == 0 ? null : priority,
                ["due"] = due.Length == 0 ? null : due,
                ["created"] = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            });
            return Save(root);
        }
    }

    public static bool SetDone(string[] path, int index, bool done, string expect)
        => Mutate(path, index, expect, task => task["done"] = done);

    public static bool Update(string[] path, int index, string text, string priority, string due, string expect)
        => Mutate(path, index, expect, task =>
        {
            task["text"] = text;
            task["priority"] = priority.Length == 0 ? null : priority;
            task["due"] = due.Length == 0 ? null : due;
        });

    public static bool Delete(string[] path, int index, string expect)
    {
        lock (Gate)
        {
            var root = ReadRoot();
            if (root is null) return false;
            if (!Locate(root, path, index, expect, out _, out var list)) return false;
            list.RemoveAt(index);
            return Save(root);
        }
    }

    /// <summary>Removes every finished task, in every list. Returns how many went.</summary>
    public static int ClearCompleted()
    {
        lock (Gate)
        {
            var root = ReadRoot();
            if (root is null) return 0;
            int removed = Prune(root);
            if (removed > 0) Save(root);
            return removed;
        }
    }

    private static int Prune(JsonObject node)
    {
        int removed = 0;
        if (node["tasks"] is JsonArray tasks)
        {
            for (int i = tasks.Count - 1; i >= 0; i--)
            {
                if (tasks[i] is JsonObject task && Bool(task["done"]))
                {
                    tasks.RemoveAt(i);
                    removed++;
                }
            }
        }
        if (node["tags"] is JsonArray tags)
            foreach (var child in tags)
                if (child is JsonObject tag) removed += Prune(tag);
        return removed;
    }

    private static bool Mutate(string[] path, int index, string expect, Action<JsonObject> change)
    {
        lock (Gate)
        {
            var root = ReadRoot();
            if (root is null) return false;
            if (!Locate(root, path, index, expect, out var task, out _)) return false;
            change(task);
            return Save(root);
        }
    }

    private static bool Locate(JsonObject root, string[] path, int index, string expect,
        out JsonObject task, out JsonArray list)
    {
        task = new JsonObject();
        list = new JsonArray();
        if (!root.HasJsonArray(path, out var owner)) return Fail("That list is no longer in the file.");
        if (index < 0 || index >= owner.Count) return Fail("That task is no longer there.");
        if (owner[index] is not JsonObject found) return Fail("That entry is not a task.");
        if (expect.Length > 0 && !string.Equals(Str(found["text"]), expect, StringComparison.Ordinal))
            return Fail("The list changed since it was drawn.");
        task = found;
        list = owner;
        return true;
    }

    private static bool Fail(string message)
    {
        LastError = message;
        return false;
    }

    /// <summary>The <c>tasks</c> array of a tag path, created on the way down when asked.</summary>
    private static JsonArray ListFor(JsonObject root, string[] path, bool create)
    {
        JsonObject node = root;
        foreach (var name in path)
        {
            if (node["tags"] is not JsonArray tags)
            {
                if (!create) return new JsonArray();
                tags = new JsonArray();
                node["tags"] = tags;
            }

            JsonObject? found = null;
            foreach (var child in tags)
            {
                if (child is JsonObject tag && string.Equals(Str(tag["name"]), name, StringComparison.OrdinalIgnoreCase))
                {
                    found = tag;
                    break;
                }
            }

            if (found is null)
            {
                if (!create) return new JsonArray();
                found = new JsonObject
                {
                    ["type"] = "tag",
                    ["name"] = name,
                    ["tasks"] = new JsonArray(),
                    ["tags"] = new JsonArray(),
                };
                tags.Add(found);
            }
            node = found;
        }

        if (node["tasks"] is JsonArray list) return list;
        var fresh = new JsonArray();
        node["tasks"] = fresh;
        return fresh;
    }

    private static JsonObject? ReadRoot()
    {
        LastError = "";
        try
        {
            if (!File.Exists(FilePath)) return new JsonObject { ["tasks"] = new JsonArray(), ["tags"] = new JsonArray() };
            var text = File.ReadAllText(FilePath);
            if (JsonNode.Parse(text) is JsonObject root) return root;
            Fail("The to-do file is not a JSON object.");
            return null;
        }
        catch (JsonException)
        {
            Fail("The to-do file is encrypted. Unlock it with the tool (todo --decrypt) to edit it here.");
            return null;
        }
        catch (Exception ex)
        {
            Fail(ex.Message);
            return null;
        }
    }

    private static bool Save(JsonObject root)
    {
        try
        {
            AppData.WriteAtomic(FilePath, root.ToJsonString(WriteOptions));
            return true;
        }
        catch (Exception ex)
        {
            Fail(ex.Message);
            return false;
        }
    }
}

/// <summary>Two small readings of a JSON node that neither <see cref="Todo"/> nor a test should repeat.</summary>
internal static class TodoJsonExtensions
{
    /// <summary>The <c>tasks</c> array under <paramref name="path"/>, without creating one.</summary>
    public static bool HasJsonArray(this JsonObject root, string[] path, out JsonArray found)
    {
        found = new JsonArray();
        JsonNode? node = root;
        foreach (var name in path)
        {
            if (node is not JsonObject tag || tag["tags"] is not JsonArray tags) return false;
            JsonNode? next = null;
            foreach (var child in tags)
            {
                if (child is JsonObject candidate)
                {
                    string candidateName;
                    try { candidateName = candidate["name"]?.GetValue<string>() ?? ""; }
                    catch { candidateName = ""; }
                    if (string.Equals(candidateName, name, StringComparison.OrdinalIgnoreCase)) { next = candidate; break; }
                }
            }
            if (next is null) return false;
            node = next;
        }

        if (node is JsonObject owner && owner["tasks"] is JsonArray tasks)
        {
            found = tasks;
            return true;
        }
        return false;
    }
}
