using System.Text.Json;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// Export and import are the two settings actions that can lose data, so they are tested
/// against the same serialisation the window uses: what goes out comes back, and a token
/// never goes out at all.
/// </summary>
public class SettingsRoundTripTests
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions Lenient = new() { PropertyNameCaseInsensitive = true };

    [Fact]
    public void Preferences_survive_an_export_and_import()
    {
        var source = new UserPrefs
        {
            Layout = { Preset = LayoutPresets.Strip },
        };
        source.Earbuds.DeviceName = "Liberty 4 NC";
        source.Earbuds.PollSeconds = 45;
        source.Earbuds.ShowCase = false;
        source.ClaudeMonitorUrl = "http://localhost:9999/export/all";

        var json = JsonSerializer.Serialize(source, Indented);
        var back = JsonSerializer.Deserialize<UserPrefs>(json, Lenient)!;

        var target = new UserPrefs();
        SettingsWindow.CopyInto(target, back);

        Assert.Equal(LayoutPresets.Strip, target.Layout.Preset);
        Assert.Equal("Liberty 4 NC", target.Earbuds.DeviceName);
        Assert.Equal(45, target.Earbuds.PollSeconds);
        Assert.False(target.Earbuds.ShowCase);
        Assert.Equal("http://localhost:9999/export/all", target.ClaudeMonitorUrl);
    }

    [Fact]
    public void Placement_survives_an_export_and_import()
    {
        var source = new WidgetConfig
        {
            Mode = WindowPlacement.Island,
            Anchor = "bottomright",
            SizeType = "percent",
            Percent = 65,
            Edge = "bottom",
            BarThickness = 240,
            Margin = 9,
        };
        source.KeepClear.Add(new KeepClearZone { X = 0, Y = 700, W = 1600, H = 128 });
        source.FloatingRects["DISPLAY2"] = new SavedRect { X = -100, Y = 50, W = 800, H = 600 };

        var json = JsonSerializer.Serialize(source, Indented);
        var back = JsonSerializer.Deserialize<WidgetConfig>(json, Lenient)!;

        var target = new WidgetConfig();
        SettingsWindow.CopyInto(target, back);

        Assert.Equal(WindowPlacement.Island, target.Mode);
        Assert.Equal("bottomright", target.Anchor);
        Assert.Equal("percent", target.SizeType);
        Assert.Equal(65, target.Percent);
        Assert.Equal(240, target.BarThickness);
        Assert.Single(target.KeepClear);
        Assert.Equal(700, target.KeepClear[0].Y);
        Assert.Equal(800, target.FloatingRects["DISPLAY2"].W);
    }

    [Fact]
    public void An_export_never_contains_a_token()
    {
        var prefs = new UserPrefs { ClaudeMonitorUrl = "http://localhost:1/export/all" };
        prefs.ClaudeMonitorToken = "super-secret-token";

        var json = JsonSerializer.Serialize(prefs, Indented);

        // The token lives in the DPAPI store; the export must not become a way around it.
        Assert.DoesNotContain("super-secret-token", json);
        Assert.DoesNotContain("ClaudeMonitorToken", json);
    }

    [Fact]
    public void An_import_of_someone_elses_file_cannot_break_the_panel()
    {
        // Partial documents are normal (an export from an older build): only the keys that
        // are present may change, and nothing may throw.
        var target = new WidgetConfig { Width = 1520, Margin = 12 };
        var back = JsonSerializer.Deserialize<WidgetConfig>("{\"mode\":\"floating\"}", Lenient)!;

        SettingsWindow.CopyInto(target, back);

        Assert.Equal(WindowPlacement.Floating, target.Mode);
        Assert.Equal(1520, target.Width);      // untouched
        Assert.Equal(12, target.Margin);       // untouched
    }
}
