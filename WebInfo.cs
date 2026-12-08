using System;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Amberpane;

public sealed class WeatherInfo
{
    public bool Ok;
    public string Error = "";
    public string Condition = "";
    public string Glyph = "";
    public double? TempC;
    public double? MinC;
    public double? MaxC;
    public DateTime Updated;
}

public sealed class RateInfo
{
    public bool Ok;
    public string Error = "";
    public double? Toman;        // displayed unit is toman
    public double? ChangeToman;  // vs previous close (same source)
    public double? ChangePct;
    public DateTime Updated;
}

/// <summary>
/// Location weather (Open-Meteo, no key) and free-market USD/EUR to toman (tgju,
/// same source for price and change). Both are honest about failure and staleness.
/// </summary>
public static class WebInfo
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(18) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Amberpane/1.0 (desktop widget)");
        return c;
    }

    // Location, Khorasan Razavi, Iran (fixed, never geolocated)
    private const double LocationLat = 36.297;
    private const double LocationLon = 59.606;

    public static async Task<WeatherInfo> WeatherAsync(CancellationToken ct)
    {
        var w = new WeatherInfo { Updated = DateTime.Now };
        try
        {
            var url = "https://api.open-meteo.com/v1/forecast?latitude=" + LocationLat.ToString(CultureInfo.InvariantCulture) +
                      "&longitude=" + LocationLon.ToString(CultureInfo.InvariantCulture) +
                      "&current=temperature_2m,weather_code&daily=temperature_2m_min,temperature_2m_max,weather_code" +
                      "&timezone=Asia%2FTehran&forecast_days=1";
            var json = await Http.GetStringAsync(url, ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("current", out var cur))
            {
                if (cur.TryGetProperty("temperature_2m", out var t) && t.ValueKind == JsonValueKind.Number) w.TempC = t.GetDouble();
                if (cur.TryGetProperty("weather_code", out var wc) && wc.ValueKind == JsonValueKind.Number) SetCode(w, wc.GetInt32());
            }
            if (root.TryGetProperty("daily", out var daily))
            {
                if (daily.TryGetProperty("temperature_2m_min", out var mn) && mn.ValueKind == JsonValueKind.Array && mn.GetArrayLength() > 0)
                    w.MinC = mn[0].GetDouble();
                if (daily.TryGetProperty("temperature_2m_max", out var mx) && mx.ValueKind == JsonValueKind.Array && mx.GetArrayLength() > 0)
                    w.MaxC = mx[0].GetDouble();
            }
            w.Ok = w.TempC.HasValue;
            if (!w.Ok) w.Error = "no current temperature";
        }
        catch (Exception ex) { w.Ok = false; w.Error = ex.Message; }
        return w;
    }

    private static void SetCode(WeatherInfo w, int code)
    {
        (w.Condition, w.Glyph) = code switch
        {
            0 => ("Clear", "\u2600"),
            1 => ("Mostly clear", "\u26C5"),
            2 => ("Partly cloudy", "\u26C5"),
            3 => ("Overcast", "\u2601"),
            45 or 48 => ("Fog", "\u2248"),
            51 or 53 or 55 or 56 or 57 => ("Drizzle", "\u2602"),
            61 or 63 or 65 or 66 or 67 => ("Rain", "\u2614"),
            71 or 73 or 75 or 77 => ("Snow", "\u2744"),
            80 or 81 or 82 => ("Showers", "\u2614"),
            85 or 86 => ("Snow showers", "\u2744"),
            95 or 96 or 99 => ("Thunderstorm", "\u26A1"),
            _ => ("Weather", "\u2601"),
        };
    }

    public static async Task<RateInfo> RateAsync(string tgjuKey, CancellationToken ct)
    {
        var r = new RateInfo { Updated = DateTime.Now };
        try
        {
            var json = await Http.GetStringAsync("https://call1.tgju.org/ajax.json?rev=true", ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("current", out var cur) || !cur.TryGetProperty(tgjuKey, out var item))
            {
                r.Ok = false; r.Error = "rate not found"; return r;
            }
            double priceRial = ParseNum(item, "p");
            double changeRial = ParseNum(item, "d");
            double pct = ParseNum(item, "dp");
            if (priceRial <= 0) { r.Ok = false; r.Error = "empty price"; return r; }

            // tgju quotes rial; the widget shows toman.
            r.Toman = priceRial / 10.0;
            r.ChangeToman = changeRial / 10.0;
            r.ChangePct = pct;
            r.Updated = ParseTs(item);
            r.Ok = true;
        }
        catch (Exception ex) { r.Ok = false; r.Error = ex.Message; }
        return r;
    }

    private static double ParseNum(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
        if (v.ValueKind == JsonValueKind.String)
        {
            var s = (v.GetString() ?? "").Replace(",", "").Trim();
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
        }
        return 0;
    }

    private static DateTime ParseTs(JsonElement e)
    {
        if (e.TryGetProperty("ts", out var ts) && ts.ValueKind == JsonValueKind.String &&
            DateTime.TryParse(ts.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return dt;
        return DateTime.Now;
    }
}