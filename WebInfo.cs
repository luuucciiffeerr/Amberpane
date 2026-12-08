using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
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

/// <summary>One place returned by Open-Meteo's geocoding search.</summary>
public sealed class GeoPlace
{
    public string Name = "";
    public string Region = "";
    public string Country = "";
    public double Latitude;
    public double Longitude;
    public string TimeZone = "";

    public string Label
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Name)) parts.Add(Name);
            if (!string.IsNullOrWhiteSpace(Region)) parts.Add(Region);
            if (!string.IsNullOrWhiteSpace(Country)) parts.Add(Country);
            return string.Join(", ", parts);
        }
    }
}

/// <summary>
/// One row of the rates card. Provider-neutral on purpose: a provider decides the
/// label, the unit and whether the value is money (no decimals) or an FX quote.
/// </summary>
public sealed class RateInfo
{
    public bool Ok;
    public string Error = "";
    public string Label = "";    // "USD" for a money price, "EUR/USD" for an FX pair
    public double? Value;
    public string Unit = "";     // "toman", or the quote currency code
    public double? Change;       // same unit as Value
    public double? ChangePct;
    public DateTime Updated;

    /// <summary>Money is shown without decimals; FX quotes keep three or four.</summary>
    public bool IsMoney => string.Equals(Unit, "toman", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Outbound data that is not about the user's own PC: weather, exchange rates and
/// place search. Every response is parsed defensively and every failure is reported
/// as data ("Ok = false" plus a reason), never as an exception into the UI loop.
///
/// Providers are opt-in. The rate card knows exactly two shapes:
///   tgju      - a market feed quoting rial; displayed in toman with the day change.
///   frankfurter (ECB reference rates) - 1 base = n quote, day change from the
///               previous published day.
/// </summary>
public static class WebInfo
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(18) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Amberpane/1.0 (Windows desktop dashboard)");
        return c;
    }

    // ---------------- weather ----------------

    /// <summary>
    /// Open-Meteo forecast for an explicit location. `timeZone` may be empty, in which
    /// case Open-Meteo resolves it from the coordinates ("auto").
    /// </summary>
    public static async Task<WeatherInfo> WeatherAsync(double latitude, double longitude, string timeZone, CancellationToken ct)
    {
        var w = new WeatherInfo { Updated = DateTime.Now };
        try
        {
            var zone = string.IsNullOrWhiteSpace(timeZone) ? "auto" : Uri.EscapeDataString(timeZone.Trim());
            var url = "https://api.open-meteo.com/v1/forecast?latitude=" +
                      latitude.ToString("0.####", CultureInfo.InvariantCulture) +
                      "&longitude=" + longitude.ToString("0.####", CultureInfo.InvariantCulture) +
                      "&current=temperature_2m,weather_code" +
                      "&daily=temperature_2m_min,temperature_2m_max,weather_code" +
                      "&timezone=" + zone + "&forecast_days=1";

            var json = await Http.GetStringAsync(url, ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("current", out var current))
            {
                if (current.TryGetProperty("temperature_2m", out var t) && t.ValueKind == JsonValueKind.Number)
                    w.TempC = t.GetDouble();
                if (current.TryGetProperty("weather_code", out var code) && code.ValueKind == JsonValueKind.Number)
                    SetCode(w, code.GetInt32());
            }
            if (root.TryGetProperty("daily", out var daily))
            {
                if (daily.TryGetProperty("temperature_2m_min", out var min) && min.ValueKind == JsonValueKind.Array && min.GetArrayLength() > 0)
                    w.MinC = min[0].GetDouble();
                if (daily.TryGetProperty("temperature_2m_max", out var max) && max.ValueKind == JsonValueKind.Array && max.GetArrayLength() > 0)
                    w.MaxC = max[0].GetDouble();
            }

            w.Ok = w.TempC.HasValue;
            if (!w.Ok) w.Error = "no current temperature in the response";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            w.Ok = false; w.Error = "cancelled";
            throw;
        }
        catch (Exception ex)
        {
            w.Ok = false;
            w.Error = ex.Message;
        }
        return w;
    }

    /// <summary>Open-Meteo geocoding: what a "search for a city" box needs.</summary>
    public static async Task<List<GeoPlace>> SearchPlacesAsync(string query, CancellationToken ct)
    {
        var places = new List<GeoPlace>();
        if (string.IsNullOrWhiteSpace(query)) return places;
        try
        {
            var url = "https://geocoding-api.open-meteo.com/v1/search?name=" +
                      Uri.EscapeDataString(query.Trim()) + "&count=8&language=en&format=json";
            var json = await Http.GetStringAsync(url, ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
                return places;

            foreach (var item in results.EnumerateArray())
            {
                var place = new GeoPlace();
                if (item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) place.Name = n.GetString() ?? "";
                if (item.TryGetProperty("admin1", out var a) && a.ValueKind == JsonValueKind.String) place.Region = a.GetString() ?? "";
                if (item.TryGetProperty("country", out var c) && c.ValueKind == JsonValueKind.String) place.Country = c.GetString() ?? "";
                if (item.TryGetProperty("timezone", out var tz) && tz.ValueKind == JsonValueKind.String) place.TimeZone = tz.GetString() ?? "";
                if (item.TryGetProperty("latitude", out var lat) && lat.ValueKind == JsonValueKind.Number) place.Latitude = lat.GetDouble();
                if (item.TryGetProperty("longitude", out var lon) && lon.ValueKind == JsonValueKind.Number) place.Longitude = lon.GetDouble();
                if (place.Name.Length > 0) places.Add(place);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { /* an empty list is the honest answer */ }
        return places;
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

    // ---------------- rates ----------------

    public static async Task<List<RateInfo>> RatesAsync(RatePrefs prefs, CancellationToken ct)
    {
        if (prefs == null || !prefs.Configured) return new List<RateInfo>();
        try
        {
            return prefs.Provider.ToLowerInvariant() switch
            {
                "tgju" => await TgjuAsync(prefs, ct).ConfigureAwait(false),
                "ecb" => await FrankfurterAsync(prefs, ct).ConfigureAwait(false),
                _ => new List<RateInfo>(),
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            return new List<RateInfo> { new RateInfo { Ok = false, Error = ex.Message, Label = "rates" } };
        }
    }

    /// <summary>tgju quotes rial; the card shows toman (rial / 10).</summary>
    private static async Task<List<RateInfo>> TgjuAsync(RatePrefs prefs, CancellationToken ct)
    {
        var rows = new List<RateInfo>();
        var keys = new[] { prefs.TgjuKey1, prefs.TgjuKey2 };
        var json = await Http.GetStringAsync("https://call1.tgju.org/ajax.json?rev=true", ct).ConfigureAwait(false);

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("current", out var current))
        {
            rows.Add(new RateInfo { Ok = false, Error = "unexpected feed shape", Label = "rates" });
            return rows;
        }

        foreach (var key in keys)
        {
            if (string.IsNullOrWhiteSpace(key)) continue;
            var r = new RateInfo { Label = TgjuLabel(key), Unit = "toman", Updated = DateTime.Now };
            if (current.TryGetProperty(key.Trim(), out var item))
            {
                double priceRial = ParseNum(item, "p");
                double changeRial = ParseNum(item, "d");
                double pct = ParseNum(item, "dp");
                if (priceRial > 0)
                {
                    r.Value = priceRial / 10.0;
                    r.Change = changeRial / 10.0;
                    r.ChangePct = pct;
                    r.Updated = ParseTs(item);
                    r.Ok = true;
                }
                else r.Error = "empty price";
            }
            else r.Error = "rate not found in the feed";
            rows.Add(r);
        }
        return rows;
    }

    private static string TgjuLabel(string key) => key.Trim() switch
    {
        "price_dollar_rl" => "USD",
        "price_eur" => "EUR",
        "price_gbp" => "GBP",
        "price_aed" => "AED",
        "price_try" => "TRY",
        _ => key.Replace("price_", "", StringComparison.OrdinalIgnoreCase)
                 .Replace("_rl", "", StringComparison.OrdinalIgnoreCase)
                 .ToUpperInvariant(),
    };

    /// <summary>
    /// ECB reference rates through frankfurter.dev (free, no key). One base currency,
    /// up to two quote currencies; the change is against the previous published day.
    /// </summary>
    private static async Task<List<RateInfo>> FrankfurterAsync(RatePrefs prefs, CancellationToken ct)
    {
        var rows = new List<RateInfo>();
        var baseCurrency = string.IsNullOrWhiteSpace(prefs.EcbBase) ? "EUR" : prefs.EcbBase.Trim().ToUpperInvariant();
        var targets = new List<string>();
        foreach (var t in new[] { prefs.EcbTarget1, prefs.EcbTarget2 })
        {
            var code = (t ?? "").Trim().ToUpperInvariant();
            if (code.Length == 3 && !targets.Contains(code) && code != baseCurrency) targets.Add(code);
        }
        if (targets.Count == 0)
        {
            rows.Add(new RateInfo { Ok = false, Error = "no target currency configured", Label = "rates" });
            return rows;
        }

        var start = DateTime.UtcNow.AddDays(-10).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var url = "https://api.frankfurter.app/" + start + "..?from=" + baseCurrency +
                  "&to=" + string.Join(",", targets);
        var json = await Http.GetStringAsync(url, ct).ConfigureAwait(false);

        using var doc = JsonDocument.Parse(json);
        var series = new List<(DateTime Day, JsonElement Values)>();
        if (doc.RootElement.TryGetProperty("rates", out var rates) && rates.ValueKind == JsonValueKind.Object)
        {
            foreach (var entry in rates.EnumerateObject())
            {
                if (DateTime.TryParseExact(entry.Name, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                                           DateTimeStyles.None, out var day))
                    series.Add((day, entry.Value));
            }
        }
        series.Sort((a, b) => a.Day.CompareTo(b.Day));

        foreach (var code in targets)
        {
            double? latest = null, previous = null;
            DateTime latestDay = DateTime.MinValue;
            foreach (var point in series)
            {
                if (point.Values.TryGetProperty(code, out var value) && value.ValueKind == JsonValueKind.Number)
                {
                    previous = latest;
                    latest = value.GetDouble();
                    latestDay = point.Day;
                }
            }

            var r = new RateInfo { Label = baseCurrency + "/" + code, Unit = code, Updated = latestDay };
            if (latest.HasValue)
            {
                r.Value = latest;
                r.Ok = true;
                if (previous.HasValue && previous.Value != 0)
                {
                    r.Change = latest.Value - previous.Value;
                    r.ChangePct = r.Change.Value / previous.Value * 100.0;
                }
            }
            else r.Error = "no published rate for " + code;
            rows.Add(r);
        }
        return rows;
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
