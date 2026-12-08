using System;
using System.IO;
using Xunit;

// The settings, prefs and secret code all resolve paths through AppData.OverrideDir,
// which is process-wide. Running test classes in parallel would let one test point the
// app at another test's folder, so this assembly runs them one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Amberpane.Tests;

/// <summary>A throwaway data folder that the app under test treats as its own.</summary>
internal sealed class TempProfile : IDisposable
{
    public string Dir { get; }

    public TempProfile()
    {
        Dir = Path.Combine(Path.GetTempPath(), "amberpane-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Dir);
        AppData.OverrideDir = Dir;
    }

    public string FilePath(string name) => Path.Combine(Dir, name);

    public void Dispose()
    {
        AppData.OverrideDir = null;
        try { Directory.Delete(Dir, recursive: true); } catch { }
    }
}
