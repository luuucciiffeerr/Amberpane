using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;

namespace Amberpane.Tests;

/// <summary>
/// Generates the settings tables that <c>docs/CONFIGURATION.md</c> carries, straight from
/// the schema, so a key that is added, renamed or changed cannot leave the documentation
/// quietly wrong (plan 13.5).
///
/// The prose around the tables stays hand-written - a generator cannot explain why a value
/// exists - but every key, its type and its shipped default come from the model itself.
/// </summary>
public static class SettingsDocs
{
    public const string PrefsBegin = "<!-- BEGIN GENERATED:prefs -->";
    public const string PrefsEnd = "<!-- END GENERATED:prefs -->";
    public const string ConfigBegin = "<!-- BEGIN GENERATED:config -->";
    public const string ConfigEnd = "<!-- END GENERATED:config -->";

    /// <summary>The full table for one root type, as markdown.</summary>
    public static string Generate(Type root)
    {
        var rows = new List<(string Path, string Type, string Default)>();
        object sample = root == typeof(UserPrefs) ? new UserPrefs() : new WidgetConfig();
        Walk(root, "", rows, sample);

        var sb = new StringBuilder();
        sb.AppendLine("| Key | Type | Default |");
        sb.AppendLine("| --- | --- | --- |");
        foreach (var row in rows.OrderBy(r => r.Path, StringComparer.Ordinal))
            sb.AppendLine("| " + Tick + row.Path + Tick + " | " + row.Type + " | " + row.Default + " |");
        return sb.ToString().TrimEnd();
    }

    private const char Tick = (char)96;

    private static void Walk(Type type, string prefix, List<(string, string, string)> rows,
        object sample)
    {
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            if (property.GetIndexParameters().Length > 0) continue;
            if (property.SetMethod is null || !property.SetMethod.IsPublic) continue;
            if (property.Name == nameof(UserPrefs.ClaudeMonitorToken)) continue;   // never a default

            var path = prefix.Length == 0 ? property.Name : prefix + "." + property.Name;
            var t = property.PropertyType;

            if (IsContainer(t)) { rows.Add((path, TypeName(t), "(empty)")); continue; }
            if (t.Namespace == typeof(UserPrefs).Namespace && t != type)
            {
                // Carry the instance down: a nested section's defaults come from that
                // section, not from whichever root happened to be passed in.
                Walk(t, path, rows, property.GetValue(sample) ?? new object());
                continue;
            }

            rows.Add((path, TypeName(t), Value(property.GetValue(sample))));
        }
    }

    private static bool IsContainer(Type t) =>
        typeof(IEnumerable).IsAssignableFrom(t) && t != typeof(string);

    private static string TypeName(Type t)
    {
        if (t == typeof(string)) return "string";
        if (t == typeof(bool)) return "bool";
        if (t == typeof(int)) return "int";
        if (t == typeof(double)) return "double";
        if (t.IsEnum) return t.Name;
        // A generic's CLR name carries an arity suffix (Dictionary + " + tick + "2) that a
        // reader does not want; strip it.
        if (t.IsGenericType) return t.Name.Split('`')[0];
        return t.Name;
    }

    private static string Value(object? value) => value switch
    {
        null => "\"\"",
        bool b => b ? "true" : "false",
        string s => "\"" + s + "\"",
        double d => d.ToString("0.0###", System.Globalization.CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture) ?? "",
        _ => value.ToString() ?? "",
    };

    /// <summary>Replaces the generated block between two markers, leaving everything else alone.</summary>
    public static string Splice(string markdown, string begin, string end, string generated)
    {
        var start = markdown.IndexOf(begin, StringComparison.Ordinal);
        var stop = markdown.IndexOf(end, StringComparison.Ordinal);
        if (start < 0 || stop < 0 || stop < start)
            throw new InvalidOperationException("markers missing or out of order: " + begin);
        return markdown[..(start + begin.Length)] + "\n\n" + generated + "\n\n" + markdown[stop..];
    }

    /// <summary>Reads the block currently between the markers.</summary>
    public static string Extract(string markdown, string begin, string end)
    {
        var start = markdown.IndexOf(begin, StringComparison.Ordinal);
        var stop = markdown.IndexOf(end, StringComparison.Ordinal);
        if (start < 0 || stop < 0 || stop < start) return "";
        return markdown[(start + begin.Length)..stop].Trim();
    }
}
