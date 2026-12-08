using System.IO;
using Amberpane;
using Xunit;

namespace Amberpane.Tests;

public class MigrationTests
{
    [Fact]
    public void CopiesEveryFileAndLeavesTheSourceAlone()
    {
        using var profile = new TempProfile();
        var source = Path.Combine(profile.Dir, "legacy");
        var target = Path.Combine(profile.Dir, "new");
        Directory.CreateDirectory(Path.Combine(source, "outbox"));
        File.WriteAllText(Path.Combine(source, "prefs.json"), "{}");
        File.WriteAllText(Path.Combine(source, "outbox", "note.txt"), "hi");

        var copied = AppData.Migrate(source, target);

        Assert.True(copied);
        Assert.Equal("{}", File.ReadAllText(Path.Combine(target, "prefs.json")));
        Assert.Equal("hi", File.ReadAllText(Path.Combine(target, "outbox", "note.txt")));
        // The source is never moved or deleted: going back must stay possible.
        Assert.True(File.Exists(Path.Combine(source, "prefs.json")));
        Assert.Contains("Copied from", File.ReadAllText(Path.Combine(target, "migrated-from.txt")));
    }

    [Fact]
    public void DoesNotOverwriteFilesThatAlreadyExist()
    {
        using var profile = new TempProfile();
        var source = Path.Combine(profile.Dir, "legacy");
        var target = Path.Combine(profile.Dir, "new");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(source, "prefs.json"), "old");
        File.WriteAllText(Path.Combine(target, "prefs.json"), "current");

        AppData.Migrate(source, target);

        Assert.Equal("current", File.ReadAllText(Path.Combine(target, "prefs.json")));
    }
}
