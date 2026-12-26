using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Amberpane;

/// <summary>
/// Turns a file drop onto the pinned-apps card into pins. Only things the shell can launch
/// are accepted - a shortcut, a program, a web link or a batch file - and a path that is
/// already pinned is skipped, so dropping the same shortcut twice is harmless. Pure path
/// logic, so the rules are unit-tested without a drag source.
/// </summary>
public static class PinDrop
{
    private static readonly string[] Extensions = { ".lnk", ".exe", ".url", ".bat", ".cmd" };

    public static bool IsSupported(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string trimmed = path.Trim();
        string ext = Path.GetExtension(trimmed);
        if (!Extensions.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase))) return false;
        try { return File.Exists(trimmed); } catch { return false; }
    }

    public static List<PinnedApp> Resolve(IEnumerable<string>? paths, IEnumerable<PinnedApp> existing)
    {
        var seen = new HashSet<string>(existing.Select(p => Normalise(p.Path)), StringComparer.OrdinalIgnoreCase);
        var added = new List<PinnedApp>();
        if (paths is null) return added;
        foreach (var raw in paths)
        {
            if (!IsSupported(raw)) continue;
            string path = raw.Trim();
            if (!seen.Add(Normalise(path))) continue;
            added.Add(new PinnedApp { Name = Path.GetFileNameWithoutExtension(path), Path = path });
        }
        return added;
    }

    private static string Normalise(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        try { return Path.GetFullPath(path.Trim()); } catch { return path.Trim(); }
    }
}
