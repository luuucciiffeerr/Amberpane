using System.IO;
using Amberpane;
using Xunit;

namespace Amberpane.Tests;

public class AtomicWriteTests
{
    [Fact]
    public void WritesContent()
    {
        using var profile = new TempProfile();
        var path = profile.FilePath("a.json");

        AppData.WriteAtomic(path, "{\"v\":1}");

        Assert.Equal("{\"v\":1}", File.ReadAllText(path));
    }

    [Fact]
    public void OverwritesWithoutLeavingTheOldContent()
    {
        using var profile = new TempProfile();
        var path = profile.FilePath("a.json");

        AppData.WriteAtomic(path, "one");
        AppData.WriteAtomic(path, "two");

        Assert.Equal("two", File.ReadAllText(path));
    }

    [Fact]
    public void LeavesNoTemporaryFileBehind()
    {
        using var profile = new TempProfile();
        var path = profile.FilePath("a.json");

        AppData.WriteAtomic(path, "content");

        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void CreatesMissingFolders()
    {
        using var profile = new TempProfile();
        var path = Path.Combine(profile.Dir, "nested", "deeper", "a.json");

        AppData.WriteAtomic(path, "x");

        Assert.True(File.Exists(path));
    }
}
