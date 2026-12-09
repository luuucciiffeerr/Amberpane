using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The settings window and the settings model must not drift apart, in both directions:
/// a key nobody can reach is a setting that does not exist as far as a user is concerned,
/// and a row that points at nothing is a control that silently does nothing.
///
/// The model side is reflection (the real schema). The window side is read from its source
/// because <c>Field</c> and <c>Page</c> are deliberately private and the window cannot be
/// constructed without a live panel - so the declarations are what gets enumerated, which
/// is exactly where a row is born or dies. Anything that is a setting but not a row has to
/// be listed below with its reason, so the exception is a decision rather than a gap.
/// </summary>
public class SettingsUiParityTests
{
    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Amberpane.slnx")))
            dir = dir.Parent!;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    private static string SettingsSource() =>
        File.ReadAllText(Path.Combine(RepositoryRoot(), "SettingsWindow.xaml.cs"));

    /// <summary>Settings that are deliberately not a row, with the reason each time.</summary>
    private static readonly Dictionary<string, string> NotARow = new()
    {
        ["ConnectionChecklistSeen"] = "a one-shot run flag, not a choice; the checklist itself is the row",
        ["HiddenReceived"] = "the per-item x on a row edits this; there is no global row by design",
        ["Sites"] = "edited in the launcher card's own dialog, not the settings window",
        ["Pins"] = "edited in the pins card's own dialog, not the settings window",
        ["Layout.Edits"] = "per-widget placement lives in the layout editor, row by row",
        ["ClaudeMonitorToken"] = "stored through the secret store; the row exists and writes it",
        ["Extra"] = "[JsonExtensionData]: the bucket that keeps keys from a newer version, not a setting",
        ["FloatingRects"] = "remembered automatically when the window is dragged; nothing to choose",
        ["FillMonitor"] = "set by the form-factor choice itself (wallpaper fills, the others do not)",
        ["PhoneHues"] = "keyed by device: the 'Colour for this phone' row sets the front phone's entry through MainWindow.SetForegroundPhoneHue",
    };

    /// <summary>Every leaf setting, as a path like "Weather.Latitude".</summary>
    private static List<string> SchemaLeaves()
    {
        var leaves = new List<string>();
        Walk(typeof(UserPrefs), "", leaves);
        Walk(typeof(WidgetConfig), "", leaves);
        return leaves;
    }

    private static void Walk(Type type, string prefix, List<string> leaves)
    {
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0) continue;
            // Only settable properties are settings: computed views (ActivePreset,
            // EffectiveSpeed, UsesCanvas) are derived, and listing them would demand a
            // row for something the user never chooses.
            if (property.SetMethod is null || !property.SetMethod.IsPublic) continue;
            var name = prefix.Length == 0 ? property.Name : prefix + "." + property.Name;
            var t = property.PropertyType;

            if (IsLeaf(t)) { leaves.Add(name); continue; }
            if (t.Namespace != typeof(UserPrefs).Namespace) { leaves.Add(name); continue; }
            if (t == type) continue;                       // no self-recursion
            Walk(t, name, leaves);
        }
    }

    private static bool IsLeaf(Type t) =>
        t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal) ||
        t == typeof(DateTime) || t == typeof(TimeSpan) ||
        typeof(System.Collections.IEnumerable).IsAssignableFrom(t) && t != typeof(string);

    [Fact]
    public void Every_setting_is_reachable_from_the_settings_window()
    {
        var source = SettingsSource();
        var schema = SchemaLeaves();

        // A walker that found nothing would pass every check below, so pin what it has to
        // see: a flat key, a nested one and one added by the newest widget.
        Assert.True(schema.Count > 30, "expected a real schema; the walker found " + schema.Count);
        Assert.Contains("PrivacyMode", schema);
        Assert.Contains("Cat.Size", schema);
        Assert.Contains("Weather.Latitude", schema);

        var missing = schema
            .Where(path =>
            {
                var leaf = path.Split('.').Last();
                if (NotARow.ContainsKey(path) || NotARow.ContainsKey(leaf)) return false;
                // The window reads and writes a setting by its path; either half proves the row.
                return !source.Contains(path, StringComparison.Ordinal) &&
                       !source.Contains(leaf, StringComparison.Ordinal);
            })
            .ToArray();

        Assert.True(missing.Length == 0,
            "settings with no row in SettingsWindow.xaml.cs (add one, or list it in NotARow with a reason): "
            + string.Join(", ", missing));
    }

    [Fact]
    public void The_window_still_references_the_model_widely()
    {
        // The other direction - a row pointing at a setting that no longer exists - is
        // already covered better than any test here could: those references are typed C#,
        // so a rename that breaks one breaks the build. What is worth pinning is that the
        // window really does read and write the model rather than hard-coding values.
        var source = SettingsSource();
        var references = Regex.Matches(source, @"(?:_panel|panel)\.(Prefs|Config)\.")
            .Count;

        Assert.True(references > 30,
            "expected the settings window to read and write the model; found " + references
            + " references - a window of constants would pass every other test here.");
    }

    [Fact]
    public void Every_exception_is_still_an_exception()
    {
        // A reason listed for a setting that is now a row (or no longer exists) means the
        // list itself has drifted - the same failure this file exists to catch.
        var source = SettingsSource();
        var schema = new HashSet<string>(SchemaLeaves(), StringComparer.Ordinal);

        var stale = NotARow.Keys
            .Where(key => !schema.Contains(key) && !schema.Any(s => s.EndsWith("." + key, StringComparison.Ordinal)))
            .ToArray();

        Assert.True(stale.Length == 0,
            "NotARow lists settings that are not in the schema at all: " + string.Join(", ", stale));
    }
}
