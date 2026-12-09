using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Amberpane;

public sealed class LyricLine
{
    public TimeSpan At;
    public string Text = "";
}

/// <summary>
/// Live lyrics from LRCLIB (free, open, no key). Only real synced lyrics are
/// returned; when nothing is found the caller keeps the queue/unavailable view.
/// </summary>
public static class Lyrics
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly Dictionary<string, (DateTime at, List<LyricLine>? lines)> Cache = new();

    public static async Task<List<LyricLine>?> FetchAsync(string artist, string title, string album, TimeSpan duration, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(artist) || string.IsNullOrWhiteSpace(title)) return null;
        var key = artist + "\u0001" + title + "\u0001" + album;
        lock (Cache) if (Cache.TryGetValue(key, out var hit) && (DateTime.UtcNow - hit.at).TotalMinutes < 30) return hit.lines;

        List<LyricLine>? lines = null;
        try
        {
            var url = "https://lrclib.net/api/get?artist_name=" + WebUtility.UrlEncode(artist) +
                      "&track_name=" + WebUtility.UrlEncode(title);
            if (!string.IsNullOrWhiteSpace(album)) url += "&album_name=" + WebUtility.UrlEncode(album);
            if (duration > TimeSpan.Zero) url += "&duration=" + ((int)duration.TotalSeconds).ToString(CultureInfo.InvariantCulture);

            var json = await Http.GetStringAsync(url, ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("syncedLyrics", out var synced) && synced.ValueKind == JsonValueKind.String)
            {
                lines = ParseSynced(synced.GetString() ?? "");
                if (lines.Count == 0) lines = null;
            }
        }
        catch (OperationCanceledException) { }
        catch { }

        lock (Cache) Cache[key] = (DateTime.UtcNow, lines);
        return lines;
    }

    private static readonly Regex Stamp = new(@"^\[(\d{1,2}):(\d{2})(?:\.(\d{1,3}))?\]\s*(.*)$", RegexOptions.Compiled);

    private static List<LyricLine> ParseSynced(string synced)
    {
        var list = new List<LyricLine>();
        foreach (var raw in synced.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var m = Stamp.Match(line);
            if (!m.Success) continue;
            int mm = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int ss = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            int ms = m.Groups[3].Success ? int.Parse(m.Groups[3].Value.PadRight(3, '0')[..3], CultureInfo.InvariantCulture) : 0;
            var text = m.Groups[4].Value.Trim();
            if (text.Length == 0) continue;
            list.Add(new LyricLine { At = new TimeSpan(0, 0, mm, ss, ms), Text = text });
        }
        list.Sort((a, b) => a.At.CompareTo(b.At));
        return list;
    }
}
