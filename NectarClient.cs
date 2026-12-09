using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Amberpane;

/// <summary>Reads the two NectarLink APIs: agent HTTP (:53321) and the local API (:53320).</summary>
/// <summary>One entry of GET /v1/timeline (kind: message, clip, file, photo, link, recording, session).</summary>
public sealed class ReceivedItem
{
    public long Id;
    public string Kind = "";
    public string Direction = "";   // "incoming" = phone -> PC
    public string DeviceId = "";
    public string Title = "";
    public string Detail = "";
    public string Target = "";
    public long SizeBytes;
    public DateTime Timestamp = DateTime.Now;
}

public sealed class NectarClient : IDisposable
{
    public string AgentToken { get; private set; } = "";
    public string LocalToken { get; private set; } = "";
    public int AgentPort { get; private set; } = 53321;
    public int LocalPort { get; private set; } = 53320;
    public string Note { get; private set; } = "";

    public bool AgentReady => AgentToken.Length > 0 && AgentPort > 0;
    public bool LocalReady => LocalToken.Length > 0 && LocalPort > 0;

    public string? AgentVersion { get; private set; }
    public bool ReadOnlyMode { get; private set; }
    public List<string> Permissions { get; } = new();

    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly string _dataDir;

    /// <summary>
    /// Where NectarLink keeps its local-API token and port. Overridable for a test run
    /// (`--nectar-dir`), so a fake NectarLink can be exercised without reading or touching
    /// the real install's files. Null means the normal per-user location.
    /// </summary>
    public static string? OverrideDataDir;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public NectarClient(string? dataDir = null)
    {
        _dataDir = dataDir
            ?? OverrideDataDir
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nectarlink");
        _http.DefaultRequestHeaders.Clear();
    }

    // ---------------- discovery ----------------

    public void RefreshDiscovery()
    {
        AgentToken = ""; LocalToken = ""; Note = "";
        var agentsDir = Path.Combine(_dataDir, "agents");
        try
        {
            if (Directory.Exists(agentsDir))
            {
                var serverJson = Path.Combine(agentsDir, "server.json");
                var tokens = Directory.GetFiles(agentsDir, "*.token");
                if (tokens.Length == 0)
                {
                    Note = "No NectarLink agent yet: Settings > AI agents > add \"Desktop Widget\".";
                }
                else
                {
                    if (File.Exists(serverJson))
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(serverJson));
                        if (doc.RootElement.TryGetProperty("port", out var p) && p.ValueKind == JsonValueKind.Number)
                            AgentPort = p.GetInt32();
                    }
                    var chosen = tokens.FirstOrDefault(t => Path.GetFileNameWithoutExtension(t).Contains("widget", StringComparison.OrdinalIgnoreCase)) ?? tokens[0];
                    AgentToken = File.ReadAllText(chosen).Trim();
                }
            }
            // Two different absences, two different answers: no install at all, versus
            // an install that has never had an agent added. Telling the second group to
            // reinstall sends them in a circle.
            else if (Directory.Exists(_dataDir))
                Note = "No NectarLink agent yet: Settings > AI agents > add \"Desktop Widget\".";
            else Note = "NectarLink data folder missing. Is NectarLink installed?";
        }
        catch (Exception ex) { Note = "Agent discovery: " + ex.Message; }

        try
        {
            var settingsJson = Path.Combine(_dataDir, "desktop-settings.json");
            if (File.Exists(settingsJson))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(settingsJson));
                if (doc.RootElement.TryGetProperty("localApiPort", out var lp) && lp.ValueKind == JsonValueKind.Number)
                    LocalPort = lp.GetInt32();
            }
            var tokenFile = Path.Combine(_dataDir, "api-token.json");
            if (File.Exists(tokenFile)) LocalToken = ReadLooseToken(tokenFile);
        }
        catch (Exception ex) { Note += " Local API: " + ex.Message; }
    }

    private static string ReadLooseToken(string path)
    {
        var raw = File.ReadAllText(path).Trim();
        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind == JsonValueKind.String) return doc.RootElement.GetString() ?? "";
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Name.Contains("token", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String)
                    return p.Value.GetString() ?? "";
        }
        catch { }
        return raw.Length >= 8 ? raw.Trim('"') : "";
    }

    // ---------------- HTTP ----------------

    private async Task<(int status, string body)> SendAsync(int port, string token, string method, string path, object? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(new HttpMethod(method), "http://127.0.0.1:" + port + path);
        if (token.Length > 0) req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body, JsonOpts), Encoding.UTF8, "application/json");
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ((int)resp.StatusCode, text);
    }

    private static ApiResult Parse(string body)
    {
        var r = new ApiResult();
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            r.Ok = root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True;
            if (root.TryGetProperty("result", out var res)) r.Result = res.Clone();
            // Some endpoints (notably the local API's /v1/devices) put their payload
            // at the root instead of under "result". Fall back to the root so callers
            // like MergePhones can still read the list.
            else if (r.Ok) r.Result = root.Clone();
            if (!r.Ok && root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object)
            {
                r.Code = Str(err, "code");
                r.Message = Str(err, "message");
                r.Retryable = Bool(err, "retryable");
                r.UserAction = Str(err, "user_action");
                if (err.TryGetProperty("details", out var d) && d.ValueKind == JsonValueKind.Object)
                    r.ConfirmationId = Str(d, "confirmation_id");
            }
        }
        catch (Exception ex) { r.Ok = false; r.Code = "BAD_JSON"; r.Message = ex.Message; }
        return r;
    }

    public async Task<ApiResult> GetStatusAsync(CancellationToken ct = default)
    {
        if (!AgentReady) return new ApiResult { Code = "NO_AGENT", Message = Note };
        var (status, body) = await SendAsync(AgentPort, AgentToken, "GET", "/v2/status", null, ct).ConfigureAwait(false);
        var r = Parse(body);
        if (status == 200 && r.Ok && r.Result is JsonElement res && res.ValueKind == JsonValueKind.Object)
        {
            AgentVersion = Str(res, "version");
            ReadOnlyMode = Bool(res, "read_only");
            if (res.TryGetProperty("permissions", out var perms) && perms.ValueKind == JsonValueKind.Array)
            {
                Permissions.Clear();
                foreach (var p in perms.EnumerateArray())
                    if (p.ValueKind == JsonValueKind.String) Permissions.Add(p.GetString()!);
            }
        }
        return r;
    }

    public async Task<ApiResult> AgentAsync(string action, Dictionary<string, object?>? args, CancellationToken ct = default)
    {
        if (!AgentReady) return new ApiResult { Code = "NO_AGENT", Message = Note };
        var (status, body) = await SendAsync(AgentPort, AgentToken, "POST", "/v2/actions/" + action, args ?? new(), ct).ConfigureAwait(false);
        var r = Parse(body);
        if (status != 200 && r.Ok) { r.Ok = false; r.Code = "HTTP" + status; }
        return r;
    }

    public async Task<ApiResult> LocalDevicesAsync(CancellationToken ct = default)
    {
        if (!LocalReady) return new ApiResult { Code = "NO_LOCAL", Message = "Local automation API is off in Settings." };
        var (status, body) = await SendAsync(LocalPort, LocalToken, "GET", "/v1/devices", null, ct).ConfigureAwait(false);
        return Parse(body);
    }

    /// <summary>Posts text to the selected phone's clipboard through the local API (verified endpoint).</summary>
    public async Task<ApiResult> LocalClipboardSendAsync(string device, string text, CancellationToken ct = default)
    {
        if (!LocalReady) return new ApiResult { Code = "NO_LOCAL", Message = "Local automation API is off in Settings." };
        var args = new Dictionary<string, object?> { ["device"] = device, ["text"] = text };
        var (status, body) = await SendAsync(LocalPort, LocalToken, "POST", "/v1/clipboard", args, ct).ConfigureAwait(false);
        var r = Parse(body);
        if (status != 200 && r.Ok) { r.Ok = false; r.Code = "HTTP" + status; }
        return r;
    }

    /// <summary>
    /// Recent cross-device timeline items (files, clips, links, notes, photos).
    /// The local API exposes notes from the phone chat as kind "message".
    /// Returns null when the API is off or the request fails.
    /// </summary>
    public async Task<List<ReceivedItem>?> TimelineAsync(int limit, CancellationToken ct = default)
    {
        if (!LocalReady) return null;
        var (status, body) = await SendAsync(LocalPort, LocalToken, "GET",
            "/v1/timeline?limit=" + Math.Clamp(limit, 1, 100), null, ct).ConfigureAwait(false);
        if (status != 200) return null;
        var list = new List<ReceivedItem>();
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("items", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
            foreach (var it in arr.EnumerateArray())
            {
                list.Add(new ReceivedItem
                {
                    Id = it.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number ? id.GetInt64() : 0,
                    Kind = Str(it, "kind"),
                    Direction = Str(it, "direction"),
                    DeviceId = Str(it, "deviceId"),
                    Title = Str(it, "title"),
                    Detail = Str(it, "detail"),
                    Target = Str(it, "target"),
                    SizeBytes = it.TryGetProperty("sizeBytes", out var sb) && sb.ValueKind == JsonValueKind.Number ? sb.GetInt64() : 0,
                    Timestamp = it.TryGetProperty("timestamp", out var ts) && ts.ValueKind == JsonValueKind.Number
                        ? DateTimeOffset.FromUnixTimeSeconds(ts.GetInt64()).LocalDateTime
                        : DateTime.Now,
                });
            }
        }
        catch (Exception ex) { Log.Write("timeline parse: " + ex.Message); return null; }
        return list;
    }

    /// <summary>
    /// Sends a chat note through the local API's POST /v1/chat. That route is newer
    /// than the first local API (its `api` level is 3): when a build answers 404 the
    /// result carries <see cref="ApiResult.RouteMissing"/> so the caller can fall back
    /// to the file route instead of failing.
    /// </summary>
    public async Task<ApiResult> LocalChatAsync(string device, string text, CancellationToken ct = default)
    {
        if (!LocalReady) return new ApiResult { Code = "NO_LOCAL", Message = "Local automation API is off in Settings." };
        var args = new Dictionary<string, object?> { ["device"] = device, ["text"] = text };
        var (status, body) = await SendAsync(LocalPort, LocalToken, "POST", "/v1/chat", args, ct).ConfigureAwait(false);
        if (status == 404)
            return new ApiResult
            {
                Ok = false,
                RouteMissing = true,
                Code = "NO_CHAT_ROUTE",
                Message = "This NectarLink build has no /v1/chat route.",
            };
        var r = Parse(body);
        if (status != 200 && r.Ok) { r.Ok = false; r.Code = "HTTP" + status; }
        return r;
    }

    /// <summary>
    /// Sends text and/or file paths to the paired phone's device-to-device Chat
    /// through the local API's POST /v1/send. NectarLink triages the payload:
    /// paths become chat file bubbles, "url" becomes a link, and plain "text"
    /// is pushed to the phone's clipboard (there is no chat-note field), which
    /// is why the widget sends typed notes as a .txt file through this same call.
    /// </summary>
    public async Task<ApiResult> LocalSendAsync(string device, string? text, IEnumerable<string>? paths, CancellationToken ct = default)
    {
        if (!LocalReady) return new ApiResult { Code = "NO_LOCAL", Message = "Local automation API is off in Settings." };
        var args = new Dictionary<string, object?> { ["device"] = device };
        if (!string.IsNullOrWhiteSpace(text)) args["text"] = text;
        if (paths != null)
        {
            var list = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
            if (list.Length > 0) args["paths"] = list;
        }
        var (status, body) = await SendAsync(LocalPort, LocalToken, "POST", "/v1/send", args, ct).ConfigureAwait(false);
        var r = Parse(body);
        if (status != 200 && r.Ok) { r.Ok = false; r.Code = "HTTP" + status; }
        return r;
    }

    public async Task<EventsResult> EventsAsync(ulong since, int waitSec, IEnumerable<string>? kinds, CancellationToken ct = default)
    {
        var er = new EventsResult { NextSince = since };
        if (!AgentReady) return er;
        var q = "/v2/events?since=" + since + "&wait=" + Math.Clamp(waitSec, 0, 50);
        if (kinds != null)
        {
            var k = kinds.ToArray();
            if (k.Length > 0) q += "&kinds=" + Uri.EscapeDataString(string.Join(",", k));
        }
        int status; string body;
        try { (status, body) = await SendAsync(AgentPort, AgentToken, "GET", q, null, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return er; }
        catch { return er; }
        if (status != 200) return er;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("result", out var res) && res.ValueKind == JsonValueKind.Object)
            {
                if (res.TryGetProperty("events", out var evs) && evs.ValueKind == JsonValueKind.Array)
                    foreach (var e in evs.EnumerateArray()) er.Events.Add(e.Clone());
                if (res.TryGetProperty("next_since", out var ns) && ns.ValueKind == JsonValueKind.Number) er.NextSince = ns.GetUInt64();
                er.MissedSome = Bool(res, "missed_some");
            }
        }
        catch { }
        return er;
    }

    /// <summary>Sends an action and, if NectarLink asks for confirmation, waits it out through the confirmation_id handshake.</summary>
    public async Task<ApiResult> AgentWithConfirmationAsync(string action, Dictionary<string, object?> args, Action<string>? progress, CancellationToken ct)
    {
        var r = await AgentAsync(action, args, ct).ConfigureAwait(false);
        if (r.Ok) return r;
        if (r.Code != "CONFIRMATION_PENDING" || string.IsNullOrEmpty(r.ConfirmationId)) return r;

        progress?.Invoke("Waiting for approval in NectarLink...");
        var started = DateTime.UtcNow;
        while (DateTime.UtcNow - started < TimeSpan.FromSeconds(40) && !ct.IsCancellationRequested)
        {
            await Task.Delay(1200, ct).ConfigureAwait(false);
            var retry = new Dictionary<string, object?>(args) { ["confirmation_id"] = r.ConfirmationId };
            var again = await AgentAsync(action, retry, ct).ConfigureAwait(false);
            if (again.Ok) return again;
            if (again.Code is "CONFIRM_DENIED" or "CONFIRM_TIMEOUT" or "CONFIRMATION_PENDING" or "RATE_LIMITED")
            {
                if (again.Code == "CONFIRMATION_PENDING") continue;
                return again;
            }
            return again;
        }
        return new ApiResult { Code = "CONFIRM_TIMEOUT", Message = "No approval in NectarLink." };
    }

    // ---------------- parsing helpers ----------------

    public static string Str(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";

    public static bool Bool(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    public static int? Int(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    public static List<PhoneState> MergePhones(ApiResult local, ApiResult agent)
    {
        var byId = new Dictionary<string, PhoneState>(StringComparer.OrdinalIgnoreCase);

        static IEnumerable<JsonElement> Items(ApiResult r, string key)
        {
            if (!r.Ok || r.Result is not JsonElement res || res.ValueKind != JsonValueKind.Object) yield break;
            if (!res.TryGetProperty(key, out var arr) || arr.ValueKind != JsonValueKind.Array) yield break;
            foreach (var d in arr.EnumerateArray()) yield return d;
        }

        foreach (var d in Items(agent, "devices"))
        {
            var p = new PhoneState
            {
                Id = Str(d, "id"),
                Name = Str(d, "name"),
                Kind = Str(d, "kind"),
                Os = Str(d, "os"),
                Online = Bool(d, "online"),
                Link = Str(d, "link")
            };
            if (p.Id.Length > 0) byId[p.Id] = p;
        }
        foreach (var d in Items(local, "devices"))
        {
            var id = Str(d, "id");
            if (!byId.TryGetValue(id, out var p)) { p = new PhoneState { Id = id }; byId[id] = p; }
            p.Name = string.IsNullOrEmpty(p.Name) ? Str(d, "name") : p.Name;
            p.Os = string.IsNullOrEmpty(p.Os) ? Str(d, "platform") : p.Os;
            p.Link = string.IsNullOrEmpty(Str(d, "link")) ? p.Link : Str(d, "link");
            p.Online = p.Online || Bool(d, "online");
            p.Battery = Int(d, "battery");
            if (p.Battery == null && d.TryGetProperty("battery", out var b) && b.ValueKind == JsonValueKind.Object) p.Battery = Int(b, "level");
            if (d.TryGetProperty("battery", out var b2) && b2.ValueKind == JsonValueKind.Object) p.Charging = Bool(b2, "charging");
        }
        return byId.Values.ToList();
    }

    public static List<NotificationItem> ParseNotifications(ApiResult r, string deviceId)
    {
        var list = new List<NotificationItem>();
        if (!r.Ok || r.Result is not JsonElement res || res.ValueKind != JsonValueKind.Object) return list;
        if (!res.TryGetProperty("notifications", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var n in arr.EnumerateArray())
        {
            var it = new NotificationItem
            {
                DeviceId = deviceId,
                Key = Str(n, "key"),
                App = Str(n, "app"),
                AppName = Str(n, "app_name"),
                Title = Str(n, "title"),
                Body = Str(n, "body"),
                Posted = Str(n, "posted"),
                Ongoing = Bool(n, "ongoing"),
            };
            if (n.TryGetProperty("actions", out var acts) && acts.ValueKind == JsonValueKind.Array)
                foreach (var a in acts.EnumerateArray())
                    it.Actions.Add(new NotifAction { Id = Str(a, "id"), Label = Str(a, "label"), TakesText = Bool(a, "takes_text") });
            list.Add(it);
        }
        return list;
    }

    public static int CountNotifications(ApiResult r)
    {
        if (!r.Ok || r.Result is not JsonElement res || res.ValueKind != JsonValueKind.Object) return 0;
        return res.TryGetProperty("notifications", out var arr) && arr.ValueKind == JsonValueKind.Array ? arr.GetArrayLength() : 0;
    }

    public void Dispose() => _http.Dispose();
}
