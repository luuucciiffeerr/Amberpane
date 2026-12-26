using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Amberpane;

/// <summary>
/// Settings for the read-only reminder mailbox the Telegram bot exposes. Off until a URL
/// is entered: with an empty URL the panel never calls anything.
/// </summary>
public class RemindersPrefs
{
    public string Url { get; set; } = "";
    public int PollSeconds { get; set; } = 15;

    public int EffectivePollSeconds => Math.Clamp(PollSeconds, 10, 300);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Url);
}

/// <summary>One fired reminder as it arrives from the bot's mailbox.</summary>
public sealed class ReminderItem
{
    public string Id { get; set; } = "";
    public string ReminderId { get; set; } = "";
    public string Title { get; set; } = "";
    public string DueAt { get; set; } = "";
    public string DueLocal { get; set; } = "";
    public string FiredAt { get; set; } = "";
    public string Recurrence { get; set; } = "none";
}

/// <summary>The answer from one mailbox request. Errors never contain a reminder title.</summary>
public sealed class MailboxResult
{
    public bool Ok { get; init; }
    public string Error { get; init; } = "";
    public List<ReminderItem> Items { get; init; } = new();
}

/// <summary>The mailbox wire format and the URL the panel asks for.</summary>
public static class ReminderMailbox
{
    public static string BuildUrl(string baseUrl, string token)
    {
        string url = (baseUrl ?? "").Trim();
        string join = url.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        return url + join + "action=mailbox&token=" + Uri.EscapeDataString((token ?? "").Trim());
    }

    /// <summary>Parses { ok: true, items: [...] } from the bot. A missing or malformed
    /// payload is an error, never an empty success, so a squatting endpoint cannot clear
    /// anything or pass for the bot.</summary>
    public static MailboxResult Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json ?? "");
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new MailboxResult { Error = "mailbox answered with an unexpected shape" };

            if (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False)
            {
                string err = root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String
                    ? (e.GetString() ?? "").Trim() : "";
                return new MailboxResult
                {
                    Error = err == "unauthorized" ? "mailbox rejected the token" : "mailbox error: " + err,
                };
            }

            var items = new List<ReminderItem>();
            if (root.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in arr.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.Object) continue;
                    var item = new ReminderItem
                    {
                        Id = Str(el, "id"),
                        ReminderId = Str(el, "reminderId"),
                        Title = Str(el, "title"),
                        DueAt = Str(el, "dueAt"),
                        DueLocal = Str(el, "dueLocal"),
                        FiredAt = Str(el, "firedAt"),
                        Recurrence = Str(el, "recurrence"),
                    };
                    if (item.Id.Length == 0 || item.Title.Length == 0) continue;
                    if (item.Recurrence.Length == 0) item.Recurrence = "none";
                    items.Add(item);
                }
            }
            return new MailboxResult { Ok = true, Items = items };
        }
        catch (JsonException)
        {
            return new MailboxResult { Error = "mailbox did not answer with JSON" };
        }
    }

    private static string Str(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? (v.GetString() ?? "").Trim()
            : "";
}

/// <summary>Fetches the mailbox over HTTPS. Every failure is a short message, never an
/// exception (except the caller's own cancellation), so a dormant Apps Script cannot
/// disturb the panels loop.</summary>
public static class RemindersClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task<MailboxResult> FetchAsync(string url, string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url))
            return new MailboxResult { Error = "no mailbox URL configured" };
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return new MailboxResult { Error = "mailbox URL is not an http(s) address" };

        string request = ReminderMailbox.BuildUrl(uri.ToString(), token);
        try
        {
            using var resp = await Http.GetAsync(request, ct).ConfigureAwait(false);
            string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return new MailboxResult { Error = "mailbox answered HTTP " + (int)resp.StatusCode };
            return ReminderMailbox.Parse(body);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return new MailboxResult { Error = "mailbox did not answer within 10s" }; }
        catch (HttpRequestException) { return new MailboxResult { Error = "mailbox not reachable" }; }
        catch (Exception) { return new MailboxResult { Error = "mailbox request failed" }; }
    }
}

/// <summary>
/// What the panel remembers between runs: the cards still waiting to be ticked and the
/// delivery IDs already ticked. Ticking only erases the on-screen card - the bot's sheet
/// and Telegram are never edited from here. A dismissed ID stays dismissed; a snooze or
/// the next occurrence of a recurring reminder has a new delivery ID, so it shows again.
/// </summary>
public sealed class ReminderStore
{
    public List<string> Dismissed { get; set; } = new();
    public List<ReminderItem> Active { get; set; } = new();

    private const int MaxDismissed = 500;

    public static string DefaultPath => AppData.PathOf("reminders.json");

    private static string PathOf(string? path) => string.IsNullOrWhiteSpace(path) ? DefaultPath : path!;

    public static ReminderStore Load(string? path = null)
    {
        try
        {
            string file = PathOf(path);
            if (File.Exists(file))
            {
                var opts = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                };
                var store = JsonSerializer.Deserialize<ReminderStore>(File.ReadAllText(file), opts);
                if (store != null)
                {
                    store.Dismissed ??= new();
                    store.Active ??= new();
                    return store;
                }
            }
        }
        catch (Exception ex) { Log.Write("reminders store load failed: " + ex.GetType().Name); }
        return new ReminderStore();
    }

    public void Save(string? path = null)
    {
        try
        {
            AppData.WriteAtomic(PathOf(path),
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { Log.Write("reminders store save failed: " + ex.GetType().Name); }
    }

    /// <summary>
    /// Adds every mailbox item that is neither dismissed nor already on screen. The
    /// mailbox arrives newest first; items are added oldest first so the newest card ends
    /// up at the bottom of the stack. Returns the new cards in display order.
    /// </summary>
    public List<ReminderItem> Apply(IEnumerable<ReminderItem>? mailbox)
    {
        var added = new List<ReminderItem>();
        if (mailbox is null) return added;
        var known = new HashSet<string>(Dismissed, StringComparer.Ordinal);
        foreach (var active in Active) known.Add(active.Id);
        foreach (var item in mailbox.Reverse())
        {
            if (string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Title)) continue;
            if (!known.Add(item.Id)) continue;
            Active.Add(item);
            added.Add(item);
        }
        return added;
    }

    /// <summary>Erases a card locally and remembers its ID as ticked. Returns false when
    /// the card was not on screen.</summary>
    public bool Dismiss(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        bool removed = Active.RemoveAll(x => x.Id == id) > 0;
        if (!Dismissed.Contains(id))
        {
            Dismissed.Add(id);
            if (Dismissed.Count > MaxDismissed)
                Dismissed.RemoveRange(0, Dismissed.Count - MaxDismissed);
        }
        return removed;
    }
}

/// <summary>How a reminder card's time is drawn: local 24-hour time, Jalali-free English
/// short date. Falls back to the bot's own local text, then the raw value.</summary>
public static class ReminderFormat
{
    public static string When(ReminderItem item, TimeZoneInfo? zone = null)
    {
        if (TryDue(item.DueAt, out var due))
        {
            var local = TimeZoneInfo.ConvertTime(due, zone ?? TimeZoneInfo.Local);
            return local.ToString("ddd, d MMM", CultureInfo.InvariantCulture) + " \u00B7 " +
                   local.ToString("HH:mm", CultureInfo.InvariantCulture);
        }
        if (!string.IsNullOrWhiteSpace(item.DueLocal)) return item.DueLocal;
        return item.DueAt ?? "";
    }

    public static bool TryDue(string? iso, out DateTimeOffset due)
    {
        due = default;
        if (string.IsNullOrWhiteSpace(iso)) return false;
        return DateTimeOffset.TryParse(iso.Trim(), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out due);
    }
}
