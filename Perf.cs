using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Amberpane;

/// <summary>Cheap per-stage timing, summarised into the log every 30 s.</summary>
public static class Perf
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, (double ms, int n)> Acc = new();
    private static DateTime _last = DateTime.UtcNow;

    public static void Add(string key, double ms)
    {
        lock (Gate) Acc[key] = Acc.TryGetValue(key, out var v) ? (v.ms + ms, v.n + 1) : (ms, 1);
    }

    public static void FlushIfDue()
    {
        lock (Gate)
        {
            if ((DateTime.UtcNow - _last).TotalSeconds < 30 || Acc.Count == 0) return;
            _last = DateTime.UtcNow;
            var parts = Acc.Select(kv => kv.Key + "=" + (kv.Value.ms / kv.Value.n).ToString("0.0") + "ms x" + kv.Value.n).ToArray();
            Acc.Clear();
            Log.Write("perf " + string.Join("  ", parts));
        }
    }
}
