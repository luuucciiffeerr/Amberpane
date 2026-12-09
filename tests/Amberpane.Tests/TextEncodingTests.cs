using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// Text that reaches a screen has to be text the font can draw. The temperature card once
/// read "TEMP A C" because a degree sign had been double-encoded somewhere in the file's
/// history - the classic Latin-1-read-as-UTF-8 damage - and damage like that is invisible
/// at one size and looks like a typo at another. This catches the whole family.
///
/// The sequences are built from code points rather than written literally, so this file
/// cannot trip its own check.
/// </summary>
public class TextEncodingTests
{
    /// <summary>What a UTF-8 sequence turns into when it is read as Latin-1 and re-encoded.</summary>
    private static readonly string[] Damage =
    {
        Head(0x00C2, 0x00B0),   // degree
        Head(0x00C2, 0x00B7),   // middle dot
        Head(0x00C2, 0x00A0),   // non-breaking space
        Head(0x00E2, 0x20AC, 0x201C),   // en dash
        Head(0x00E2, 0x20AC, 0x201D),   // em dash
        Head(0x00E2, 0x20AC, 0x2122),   // right single quote
        Head(0x00E2, 0x20AC, 0x0153),   // left double quote
        Head(0x00E2, 0x20AC, 0x00A6),   // ellipsis
        Head(0x00C3, 0x00A9),           // e-acute
    };

    private static string Head(params int[] points) =>
        new string(points.Select(p => (char)p).ToArray());

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Amberpane.slnx")))
            dir = dir.Parent!;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    private static bool IsSource(string path) =>
        path.EndsWith(".cs") || path.EndsWith(".xaml") || path.EndsWith(".md") ||
        path.EndsWith(".json") || path.EndsWith(".txt") || path.EndsWith(".ps1") ||
        path.EndsWith(".yml") || path.EndsWith(".csproj") || path.EndsWith(".props");

    [Fact]
    public void No_tracked_file_carries_double_encoded_text()
    {
        var root = RepositoryRoot();
        var hits = new List<string>();

        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            if (!IsSource(file)) continue;
            // Only what ships: the owner's private folder and build output are not published.
            if (file.Contains(".git") || file.Contains($"{Path.DirectorySeparatorChar}private{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}dist{Path.DirectorySeparatorChar}")) continue;

            var text = File.ReadAllText(file, Encoding.UTF8);
            foreach (var damage in Damage)
            {
                if (text.Contains(damage, StringComparison.Ordinal))
                    hits.Add(Path.GetFileName(file));
            }
        }

        Assert.True(hits.Count == 0,
            "double-encoded text (a UTF-8 sequence read as Latin-1 and re-encoded) in: " +
            string.Join(", ", hits.Distinct()));
    }

    [Fact]
    public void The_check_would_notice_the_real_thing()
    {
        // Prove the detector works rather than trusting it: the sequence that shipped is
        // the first entry, and it must match what a broken degree sign looks like.
        var broken = Head(0x00C2, 0x00B0);
        var correct = Head(0x00B0);
        Assert.NotEqual(broken, correct);
        Assert.Contains(broken, Damage);
    }
}
