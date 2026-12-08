using System.IO;
using Amberpane;
using Xunit;

namespace Amberpane.Tests;

public class PrefsTests
{
    [Fact]
    public void RoundTripsKnownValues()
    {
        using var _ = new TempProfile();
        var prefs = new UserPrefs();
        prefs.Weather.Enabled = true;
        prefs.Weather.Name = "Somewhere";
        prefs.Flash.Peak = 0.5;

        prefs.Save();
        var loaded = UserPrefs.Load();

        Assert.True(loaded.Weather.Enabled);
        Assert.Equal("Somewhere", loaded.Weather.Name);
        Assert.Equal(0.5, loaded.Flash.Peak);
    }

    [Fact]
    public void KeepsUnknownKeysWrittenByANewerBuild()
    {
        using var profile = new TempProfile();
        File.WriteAllText(profile.FilePath("prefs.json"),
            "{ \"claudeMonitorUrl\": \"http://localhost:8765/\", \"futureSetting\": 42 }");

        var prefs = UserPrefs.Load();
        prefs.Save();

        var raw = File.ReadAllText(profile.FilePath("prefs.json"));
        Assert.Contains("futureSetting", raw);
        Assert.Contains("42", raw);
    }
}

public class SecretTests
{
    [Fact]
    public void APlaintextTokenIsMovedOutOfPrefsJson()
    {
        using var profile = new TempProfile();
        File.WriteAllText(profile.FilePath("prefs.json"), "{ \"ClaudeMonitorToken\": \"plain-secret-123\" }");

        var prefs = UserPrefs.Load();

        // The token is available to the app...
        Assert.Equal("plain-secret-123", prefs.ClaudeMonitorToken);
        Assert.Equal("plain-secret-123", Secrets.Get(Secrets.Keys.ClaudeMonitorToken));
        // ...but it is gone from prefs.json and never appears in the secret file.
        Assert.DoesNotContain("plain-secret-123", File.ReadAllText(profile.FilePath("prefs.json")));
        Assert.DoesNotContain("plain-secret-123", File.ReadAllText(Secrets.FilePath));
    }

    [Fact]
    public void SecretsRoundTripAndCanBeRemoved()
    {
        using var _ = new TempProfile();

        Secrets.Set("k", "value");
        Assert.Equal("value", Secrets.Get("k"));
        Assert.True(Secrets.Contains("k"));

        Secrets.Set("k", "");
        Assert.Null(Secrets.Get("k"));
        Assert.False(Secrets.Contains("k"));
    }
}
