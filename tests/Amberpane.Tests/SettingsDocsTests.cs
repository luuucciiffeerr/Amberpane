using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The generated settings tables in <c>docs/CONFIGURATION.md</c> have to match the schema.
/// Run with <c>AMBERPANE_WRITE_DOCS=1</c> to rewrite them; without it, a drift fails here,
/// which is what CI does.
/// </summary>
public class SettingsDocsTests
{
    private const char Tick = (char)96;

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Amberpane.slnx")))
            dir = dir.Parent!;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    private static string ConfigPath() => Path.Combine(RepositoryRoot(), "docs", "CONFIGURATION.md");

    private static void AssertCurrent(string begin, string end, Type root, string label)
    {
        var expected = SettingsDocs.Generate(root);
        var path = ConfigPath();
        var markdown = File.ReadAllText(path);

        if (Environment.GetEnvironmentVariable("AMBERPANE_WRITE_DOCS") == "1")
        {
            File.WriteAllText(path, SettingsDocs.Splice(markdown, begin, end, expected));
            markdown = File.ReadAllText(path);
        }

        var actual = SettingsDocs.Extract(markdown, begin, end);
        Assert.True(actual.Length > 0, "no generated block for " + label + " in CONFIGURATION.md");
        if (actual == expected) return;

        var missing = expected.Split('\n')
            .Where(line => line.StartsWith("| " + Tick) && !actual.Contains(line))
            .Select(line => line.Split(Tick).ElementAtOrDefault(1))
            .Where(name => !string.IsNullOrEmpty(name))
            .ToArray();

        Assert.Fail("the generated " + label + " table is stale. Run:  AMBERPANE_WRITE_DOCS=1 dotnet test"
            + "  (changed keys: " + (missing.Length == 0 ? "renames or removals" : string.Join(", ", missing)) + ")");
    }

    [Fact]
    public void The_prefs_table_matches_the_schema() =>
        AssertCurrent(SettingsDocs.PrefsBegin, SettingsDocs.PrefsEnd, typeof(UserPrefs), "prefs.json");

    [Fact]
    public void The_settings_table_matches_the_schema() =>
        AssertCurrent(SettingsDocs.ConfigBegin, SettingsDocs.ConfigEnd, typeof(WidgetConfig), "settings.json");

    [Fact]
    public void The_generated_table_is_not_empty()
    {
        // A generator that produced nothing would pass both checks above trivially.
        var prefs = SettingsDocs.Generate(typeof(UserPrefs));
        var config = SettingsDocs.Generate(typeof(WidgetConfig));
        Assert.True(prefs.Split('\n').Count(l => l.StartsWith("| " + Tick)) > 30,
            "prefs table is too small: " + prefs.Split('\n').Length + " lines");
        Assert.True(config.Split('\n').Count(l => l.StartsWith("| " + Tick)) > 15,
            "settings table is too small: " + config.Split('\n').Length + " lines");
        Assert.Contains("| " + Tick + "PrivacyMode" + Tick + " |", prefs);
        Assert.Contains("| " + Tick + "Cat.Size" + Tick + " |", prefs);
        Assert.Contains("| " + Tick + "PillWidth" + Tick + " |", config);
    }

    [Fact]
    public void A_secret_never_appears_in_the_generated_table() =>
        Assert.DoesNotContain("ClaudeMonitorToken", SettingsDocs.Generate(typeof(UserPrefs)));
}
