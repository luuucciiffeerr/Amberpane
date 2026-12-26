using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Amberpane.Tests;

public class PinDropTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("amberpane-pins-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private string Touch(string name)
    {
        string p = Path.Combine(_dir, name);
        File.WriteAllText(p, "x");
        return p;
    }

    [Fact]
    public void Shortcuts_programs_links_and_batches_are_accepted()
    {
        foreach (var name in new[] { "App.lnk", "tool.EXE", "site.url", "run.bat", "go.cmd" })
            Assert.True(PinDrop.IsSupported(Touch(name)), name);

        Assert.False(PinDrop.IsSupported(Touch("notes.txt")));
        Assert.False(PinDrop.IsSupported(Path.Combine(_dir, "missing.lnk")));
        Assert.False(PinDrop.IsSupported(""));
    }

    [Fact]
    public void Dropped_paths_become_pins_named_after_the_file()
    {
        string lnk = Touch("Notepad.lnk");
        string exe = Touch("tool.exe");
        var added = PinDrop.Resolve(new[] { lnk, exe, Touch("readme.txt") }, Array.Empty<PinnedApp>());

        Assert.Equal(2, added.Count);
        Assert.Equal("Notepad", added[0].Name);
        Assert.Equal(lnk, added[0].Path);
        Assert.Equal("tool", added[1].Name);
    }

    [Fact]
    public void A_pin_already_present_is_not_added_twice_and_case_does_not_matter()
    {
        string exe = Touch("tool.exe");
        var existing = new List<PinnedApp> { new() { Name = "tool", Path = exe.ToUpperInvariant() } };
        Assert.Empty(PinDrop.Resolve(new[] { exe }, existing));

        // dropping two identical paths in one gesture gives one pin
        var added = PinDrop.Resolve(new[] { exe, exe }, Array.Empty<PinnedApp>());
        Assert.Single(added);
    }

    [Fact]
    public void Nothing_supported_yields_no_pins()
    {
        Assert.Empty(PinDrop.Resolve(new[] { Touch("a.txt") }, Array.Empty<PinnedApp>()));
        Assert.Empty(PinDrop.Resolve(null, Array.Empty<PinnedApp>()));
    }
}
