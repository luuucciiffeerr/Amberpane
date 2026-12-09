using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Amberpane;

public sealed class ClaudeAccount
{
    public string Label = "";
    public double? SessionPct;
    public double? WeeklyPct;
    public DateTimeOffset? SessionReset;
    public DateTimeOffset? WeeklyReset;
    public bool? LimitReached;
    public string ResetText = "";
    public bool HasRaw;             // the payload carried a raw claude.ai window, even if empty
}

public sealed class ClaudeUsageSnapshot
{
    public bool Ok;
    public string Source = "";      // "live", "file"
    public string Error = "";
    public DateTime Updated = DateTime.Now;
    public List<ClaudeAccount> Accounts = new();
}

/// <summary>
/// Reads usage from a claude-monitor compatible endpoint (see README > Credits).
/// It stores per-account 5-hour and weekly utilization in server/status.json and
/// serves GET /export/all. We try the HTTP endpoint first, then the status file,
/// and report an explicit unavailable state otherwise.
/// </summary>
public static class ClaudeUsage
{
    // Remote hosts (a hosted claude-monitor) can be slow to wake, so the socket
    // timeout is generous; the caller polls, so a slow answer never blocks the UI.
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    public static async Task<ClaudeUsageSnapshot> FetchAsync(string url, string token, string explicitPath, CancellationToken ct)
    {
        // A request that hits HttpClient.Timeout also surfaces as
        // OperationCanceledException, so it must NOT be rethrown as if the app were
        // shutting down: it only means this monitor did not answer in time. Rethrow
        // only for the caller's own cancellation token.
        bool timedOut = false;
        foreach (var candidate in Urls(url))
        {
            try
            {
                var json = await GetAsync(candidate, token, ct).ConfigureAwait(false);
                var snap = Parse(json, "live");
                // Only trust a live payload that actually carries accounts; another
                // service may be squatting the port and answering 200.
                if (snap.Ok && snap.Accounts.Count > 0)
                {
                    snap.Updated = DateTime.Now;
                    return snap;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (OperationCanceledException) { timedOut = true; }
            catch { }

            // A configured remote monitor that times out is not going to turn up on a
            // local port; skipping the fallbacks keeps one bad poll from eating a
            // whole minute of stalls.
            if (timedOut) break;
        }

        foreach (var path in Candidates(explicitPath))
        {
            try
            {
                if (!File.Exists(path)) continue;
                var snap = Parse(File.ReadAllText(path), "file");
                snap.Updated = File.GetLastWriteTime(path);
                return snap;
            }
            catch { }
        }

        return new ClaudeUsageSnapshot
        {
            Ok = false,
            Error = timedOut
                ? "Claude monitor did not answer within " + (int)Http.Timeout.TotalSeconds + "s: " + url
                : "Claude monitor not reachable: " + (string.IsNullOrWhiteSpace(url) ? "no URL configured" : url),
        };
    }

    /// <summary>
    /// GETs the export. A hosted claude-monitor requires the shared secret in
    /// either X-Monitor-Token or Authorization: Bearer (the local one needs none),
    /// so both are sent when a token is configured.
    /// </summary>
    private static async Task<string> GetAsync(string url, string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
            return await Http.GetStringAsync(url, ct).ConfigureAwait(false);

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("X-Monitor-Token", token);
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    private static IEnumerable<string> Urls(string configured)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(configured) && seen.Add(configured)) yield return configured;

        // The widget's default and a couple of nearby ports, in case the monitor
        // is moved off 8765 (which another local app may occupy).
        foreach (var port in new[] { 8765, 8767, 8768 })
        {
            var u = "http://127.0.0.1:" + port + "/export/all";
            if (seen.Add(u)) yield return u;
        }
    }

    private static IEnumerable<string> Candidates(string explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath)) yield return explicitPath;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return Path.Combine(home, "claude-monitor", "server", "status.json");
        yield return Path.Combine(home, "Documents", "claude-monitor", "server", "status.json");
        yield return Path.Combine(home, "Downloads", "claude-monitor", "server", "status.json");
        yield return @"C:\github\claude\claude-monitor\server\status.json";
    }

    private static ClaudeUsageSnapshot Parse(string json, string source)
    {
        var snap = new ClaudeUsageSnapshot { Ok = true, Source = source };
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) { snap.Ok = false; snap.Error = "unexpected status format"; return snap; }

        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            var account = new ClaudeAccount { Label = prop.Name };
            if (prop.Value.ValueKind == JsonValueKind.Object)
            {
                if (prop.Value.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
                {
                    account.SessionPct = Pct(usage, "sessionUtilization");
                    account.WeeklyPct = Pct(usage, "weeklyUtilization");
                    account.SessionReset = Reset(usage, "sessionResetsAt");
                    account.WeeklyReset = Reset(usage, "weeklyResetsAt");
                    if (usage.TryGetProperty("freePlanLimitReached", out var lr) &&
                        (lr.ValueKind == JsonValueKind.True || lr.ValueKind == JsonValueKind.False))
                        account.LimitReached = lr.ValueKind == JsonValueKind.True;
                    if (usage.TryGetProperty("freePlanResetText", out var rt) && rt.ValueKind == JsonValueKind.String)
                        account.ResetText = rt.GetString() ?? "";
                    // Older/leaner builds store only the raw claude.ai answer; read
                    // five_hour/seven_day out of it when the flat keys are absent.
                    if (prop.Value.TryGetProperty("usageDebug", out var dbg) && dbg.ValueKind == JsonValueKind.Object &&
                        dbg.TryGetProperty("raw", out var raw) && raw.ValueKind == JsonValueKind.Object)
                    {
                        account.HasRaw = true;
                        account.SessionPct ??= RawPct(raw, "five_hour");
                        account.WeeklyPct ??= RawPct(raw, "seven_day");
                        account.SessionReset ??= RawReset(raw, "five_hour");
                        account.WeeklyReset ??= RawReset(raw, "seven_day");
                    }
                }
            }
            // Keep an account whenever it has anything to say: percentages, a
            // free-plan limit flag, or a reset notice. Accounts with neither are
            // still listed so the card shows they are connected but idle.
            if (account.SessionPct != null || account.WeeklyPct != null ||
                account.LimitReached != null || account.ResetText.Length > 0 || account.HasRaw)
                snap.Accounts.Add(account);
        }

        snap.Accounts.Sort((a, b) => (b.SessionPct ?? 0).CompareTo(a.SessionPct ?? 0));
        return snap;
    }

    /// <summary>utilization out of claude.ai's raw window object (a 0..1 fraction).</summary>
    private static double? RawPct(JsonElement raw, string window)
        => raw.TryGetProperty(window, out var w) && w.ValueKind == JsonValueKind.Object ? Pct(w, "utilization") : null;

    private static DateTimeOffset? RawReset(JsonElement raw, string window)
        => raw.TryGetProperty(window, out var w) && w.ValueKind == JsonValueKind.Object ? Reset(w, "resets_at") : null;

    private static double? Pct(JsonElement usage, string key)
    {
        if (!usage.TryGetProperty(key, out var v)) return null;
        double d;
        if (v.ValueKind == JsonValueKind.Number) d = v.GetDouble();
        else if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), out var p)) d = p;
        else return null;
        // The extension can send either a fraction (0..1) or a percentage.
        if (d <= 1.0) d *= 100.0;
        return Math.Clamp(d, 0, 100);
    }

    private static DateTimeOffset? Reset(JsonElement usage, string key)
    {
        if (!usage.TryGetProperty(key, out var v) || v.ValueKind != JsonValueKind.String) return null;
        return DateTimeOffset.TryParse(v.GetString(), out var dto) ? dto : null;
    }
}
