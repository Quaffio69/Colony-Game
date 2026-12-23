using Colony.Core.Fluids;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>
/// Water nobody is near packs (Water.Pack): lossless, so a world whose far water packs and unpacks as people wander, dig and
/// pour must read, step and save exactly like one whose water never packs.
/// </summary>
public class WaterPackingTests
{
    private static readonly WorldGenSettings Settings = new(4242, 320, 320, 128);

    [Fact]
    public void PackedWater_StepsReadsAndSaves_ExactlyLikeWaterThatNeverPacks()
    {
        var a = ColonySim.Generate(Settings, colonists: 1);
        var b = ColonySim.Generate(Settings, colonists: 1);
        b.Water.Packing = false;
        var t = a.Terrain!;
        int size = Settings.Width, maxPacked = 0, digs = 0;
        // Wet columns to dig beside and pour into (rivers and lakes), spread over the map.
        var wet = new List<(int X, int Y)>();
        for (int y = 8; y < size - 8; y += 7)
        for (int x = 8; x < size - 8; x += 7)
            if (t.Kind[y * size + x] != SurfaceKind.Land && (wet.Count == 0 || Math.Abs(wet[^1].X - x) + Math.Abs(wet[^1].Y - y) > 40)) wet.Add((x, y));
        Assert.True(wet.Count > 4, $"{wet.Count} wet columns");

        for (int step = 0; step < 1200; step++)
        {
            // Someone wanders over the map (a 3-block square round them steps, the rest freezes and packs).
            var at = new TilePos(20 + step * 280 / 1200, 20 + (step * 13 % 280), 60);
            foreach (var sim in new[] { a, b }) sim.Water.SetInterest([at], 40);
            if (step % 150 == 75)
            {
                // Dig a pit beside water far from them and pour into another wet place: packed blocks unpack first.
                var (x, y) = wet[digs++ % wet.Count];
                int z = t.Surface[y * size + x];
                foreach (var sim in new[] { a, b })
                {
                    for (int dx = 1; dx <= 3; dx++)
                        if (x + dx < size && sim.World.Get(x + dx, y, z) != TileType.Air) sim.World.Set(x + dx, y, z, TileType.Air);
                    var (px, py) = wet[(digs * 7) % wet.Count];
                    sim.Water.Add(new TilePos(px, py, t.Surface[py * size + px] + 1), 2 * Water.Full);
                }
            }
            a.Water.Step();
            b.Water.Step();
            maxPacked = Math.Max(maxPacked, a.Water.PackedBlocks);
            if (step % 200 == 199) SameReadings(a, b, step);
        }
        Assert.True(maxPacked > 100, $"far water packed ({maxPacked} blocks at most)");
        Assert.Equal(0, b.Water.PackedBlocks);
        Assert.Equal(b.Water.Total(), a.Water.Total());
        Assert.Equal(Save(b.Water), Save(a.Water));
    }

    private static void SameReadings(ColonySim a, ColonySim b, int step)
    {
        int size = Settings.Width;
        for (int y = 1; y < size; y += 5)
        for (int x = 2; x < size; x += 5)
        {
            Assert.Equal(b.Water.SpanCount(x, y), a.Water.SpanCount(x, y));
            for (int k = 0; k < a.Water.SpanCount(x, y); k++) Assert.Equal(b.Water.Span(x, y, k), a.Water.Span(x, y, k));
            for (int z = 0; z < Settings.Height; z += 3)
            {
                var p = new TilePos(x, y, z);
                Assert.True(b.Water.MassAt(p) == a.Water.MassAt(p), $"step {step}: mass at {p}: {a.Water.MassAt(p)}, unpacked {b.Water.MassAt(p)}");
                Assert.Equal(b.Water.FlowAt(x, y, z), a.Water.FlowAt(x, y, z));
                Assert.Equal(b.Water.DepthAt(p), a.Water.DepthAt(p));
                Assert.Equal(b.Water.Pressure(p), a.Water.Pressure(p));
                Assert.Equal(b.Water.ThroughFlow(p), a.Water.ThroughFlow(p));
            }
        }
    }

    private static byte[] Save(Water w)
    {
        var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms)) w.SnapSave(bw);
        return ms.ToArray();
    }
}
