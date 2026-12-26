using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The background is a random pattern per launch. It is pure maths on a Random, so the
/// bounds and the per-launch variation can be pinned without a screenshot.
/// </summary>
public class AuroraPatternTests
{
    [Fact]
    public void Every_launch_gets_a_different_pattern()
    {
        var signatures = new HashSet<string>();
        for (int seed = 1; seed <= 12; seed++)
        {
            var orbs = AuroraPattern.Generate(new Random(seed), 1780, 1008);
            signatures.Add(string.Join(";", orbs.Select(o =>
                $"{o.X:F2},{o.Y:F2},{o.Size:F2},{o.Alpha:F2},{o.HueOffset}")));
        }
        Assert.Equal(12, signatures.Count);
    }

    [Fact]
    public void Same_seed_reproduces_the_same_pattern()
    {
        var a = AuroraPattern.Generate(new Random(42), 1780, 1008);
        var b = AuroraPattern.Generate(new Random(42), 1780, 1008);
        Assert.Equal(a, b);
    }

    [Fact]
    public void Orbs_stay_within_their_bounds_and_lie_on_the_canvas()
    {
        double w = 1780, h = 1008;
        for (int seed = 1; seed <= 30; seed++)
        {
            var orbs = AuroraPattern.Generate(new Random(seed), w, h);
            Assert.Equal(AuroraPattern.OrbCount, orbs.Length);
            foreach (var o in orbs)
            {
                Assert.InRange(o.Size, AuroraPattern.MinSize, AuroraPattern.MaxSize);
                Assert.InRange(o.Alpha, AuroraPattern.MinAlpha, AuroraPattern.MaxAlpha);
                Assert.InRange(o.HueOffset, -AuroraPattern.HueSpread, AuroraPattern.HueSpread);
                // At least a third of the glow sits over the canvas, never dangling off it.
                Assert.True(o.X > -o.Size * 0.35 - 0.01 && o.X < w - o.Size * 0.35 + 0.01);
                Assert.True(o.Y > -o.Size * 0.35 - 0.01 && o.Y < h - o.Size * 0.35 + 0.01);
                Assert.True(o.X + o.Size > 0 && o.Y + o.Size > 0 && o.X < w && o.Y < h);
            }
        }
    }
}
