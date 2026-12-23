using Colony.Core.Nature;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Tests;

public class GeneratorVersionTests
{
    /// <summary>FNV-1a over everything generation decides: terrain, every tile, rock kinds, flora.</summary>
    internal static ulong Fingerprint(WorldGenSettings s)
    {
        var (w, t) = WorldGenerator.GenerateWithTerrain(s);
        var flora = FloraGenerator.Generate(s, t, w);
        ulong h = 14695981039346656037UL;
        void Mix(long v) { unchecked { h = (h ^ (ulong)v) * 1099511628211UL; } }
        for (int i = 0; i < t.Surface.Length; i++) { Mix(t.Surface[i]); Mix(t.Water[i]); Mix((long)t.Kind[i]); Mix(t.FlowDirection[i]); }
        Mix(t.SpawnX); Mix(t.SpawnY);
        foreach (var (x, y, share) in t.RiverSources) { Mix(x); Mix(y); Mix(BitConverter.SingleToInt32Bits(share)); }
        for (int z = 0; z < w.Height; z++)
        for (int y = 0; y < w.Depth; y++)
        for (int x = 0; x < w.Width; x++)
        {
            Mix((long)w.Get(x, y, z));
            if ((x + y + z) % 7 == 0) Mix((long)w.Geology!.RockAt(x, y, z));
        }
        foreach (var p in flora.All.OrderBy(p => p.Position.Z).ThenBy(p => p.Position.Y).ThenBy(p => p.Position.X))
        {
            Mix(p.Position.X); Mix(p.Position.Y); Mix(p.Position.Z); Mix((long)p.Kind); Mix(p.Growth); Mix(p.Variant);
        }
        return h;
    }

    [Fact]
    public void TheFirstGenerator_StillMakesTheSameWorld()
    {
        // Saves rebuild their world from its recipe: worlds made before the tectonic generator must come out exactly as
        // they did, or their saved changes land on different ground.
        var s = new WorldGenSettings(Seed: 4242, Width: 256, Depth: 256, Height: 96) { Shape = WorldShape.Legacy };
        Assert.Equal(6748849766862576698UL, Fingerprint(s));
        Assert.Equal(13647918698330532034UL, Fingerprint(new WorldGenSettings(Seed: 12345, Width: 512, Depth: 512, Height: 160) { Shape = WorldShape.Legacy }));
    }

    [Fact]
    public void TheFirstTectonicGenerator_StillMakesTheSameWorld()
    {
        // Generator 2 (its banks reshaped the land; lakes stopped LakeShoreReach tiles out) is kept for its saves.
        var s = new WorldGenSettings(Seed: 777, Width: 512, Depth: 512, Height: 256) { Shape = new WorldShape(Generator: 2) };
        Assert.Equal(2518458387926943134UL, Fingerprint(s));
        // Generator 3 (relative banks, drowned valleys) likewise.
        Assert.Equal(3411044153156783462UL, Fingerprint(s with { Shape = new WorldShape(Generator: 3) }));
        // Generator 4 (water from the fine heights, rivers flush with their banks) likewise.
        Assert.Equal(2895459564483535909UL, Fingerprint(s with { Shape = new WorldShape(Generator: 4) }));
        // Generator 5 (river banks, marshes, temperate trees everywhere) likewise.
        Assert.Equal(4295023136585913410UL, Fingerprint(s with { Shape = new WorldShape(Generator: 5) }));
        // Generator 6 (every biome its own trees; caverns without lodes or lakes) likewise.
        Assert.Equal(4582653882606847472UL, Fingerprint(s with { Shape = new WorldShape(Generator: 6) }));
        // Generator 7 (cavern lodes and lakes; peaks clipped at the ceiling whatever the Peaks setting) likewise.
        Assert.Equal(12739398787999661124UL, Fingerprint(s with { Shape = new WorldShape(Generator: 7) }));
        // Generator 8 (peaks sized by the setting; steep swells, gorges, beaches on every bank) likewise.
        Assert.Equal(9984460982509924923UL, Fingerprint(s with { Shape = new WorldShape(Generator: 8) }));
        // Generator 9 (broader swells, regional biomes; no life on the beds) likewise.
        Assert.Equal(10836933636738120692UL, Fingerprint(s with { Shape = new WorldShape(Generator: 9) }));
        // Generator 11 (life on the beds, sky islands; clay only in patches, river beds sand over clay) likewise.
        Assert.Equal(627522124349742749UL, Fingerprint(s with { Shape = new WorldShape(Generator: 11) }));
        // Generator 12 (clay and sand banks; no ruined keeps on the islands) likewise.
        Assert.Equal(14457189803671124342UL, Fingerprint(s with { Shape = new WorldShape(Generator: 12) }));
    }
}

public class ReliefTests
{
    /// <summary>The land's heights (sea left out), sorted.</summary>
    private static List<int> Land(Terrain t)
    {
        var land = new List<int>();
        for (int i = 0; i < t.Surface.Length; i++) if (!t.IsSea(i)) land.Add(t.Surface[i]);
        land.Sort();
        return land;
    }

    [Fact]
    public void ThePeaksSetting_RaisesTheMountains_InSteps_AndOnlyAlpineNearsTheCeiling()
    {
        // Generator 7 and before drove every setting but Gentle far past the room under the sky: all clipped flat at
        // the ceiling alike. Now each setting's highest peaks and its high ground stand clearly above the last's.
        const int h = 256;
        int ceiling = (int)(0.94f * h);
        int lastTop = 0, lastHigh = 0;
        foreach (var r in Enum.GetValues<Relief>())
        {
            var land = Land(Terrain.Generate(new WorldGenSettings(777, 512, 512, h) { Shape = new WorldShape(Relief: r) }));
            int top = land[^1], high = land[(int)(0.99f * (land.Count - 1))];
            Assert.True(top > lastTop + 8 && high > lastHigh + 8, $"{r}: top {top}, 99th percentile {high} (the setting before: {lastTop}, {lastHigh})");
            if (r != Relief.Alpine) Assert.True(top < ceiling - 20, $"{r} reaches {top}, the ceiling is {ceiling}");
            (lastTop, lastHigh) = (top, high);
        }
    }
}

public class LandShapeTests
{
    /// <summary>Mean levels a tile the land climbs (along x, 4 tiles apart), and how many separate biome patches its land makes.</summary>
    private static (double Grade, int Patches) Shape(int generator, Relief relief)
    {
        const int size = 512;
        var t = Terrain.Generate(new WorldGenSettings(31, size, size, 384) { Shape = new WorldShape(Generator: generator, Relief: relief) });
        double sum = 0;
        int n = 0;
        for (int y = 0; y < size; y += 2)
        for (int x = 0; x + 4 < size; x += 2)
        {
            int i = y * size + x;
            if (t.Kind[i] != SurfaceKind.Land || t.Kind[i + 4] != SurfaceKind.Land) continue;
            sum += Math.Abs(t.Surface[i + 4] - t.Surface[i]) / 4.0;
            n++;
        }
        var biome = new Biome[size * size];
        for (int i = 0; i < biome.Length; i++) biome[i] = Biomes.At(t, i % size, i / size).Biome;
        var seen = new bool[biome.Length];
        int patches = 0;
        var queue = new Queue<int>();
        for (int i = 0; i < biome.Length; i++)
        {
            if (seen[i] || t.Kind[i] != SurfaceKind.Land) continue;
            patches++;
            seen[i] = true;
            queue.Enqueue(i);
            while (queue.TryDequeue(out int k))
            {
                int kx = k % size, ky = k / size;
                foreach (int m in new[] { kx + 1 < size ? k + 1 : -1, kx > 0 ? k - 1 : -1, ky + 1 < size ? k + size : -1, ky > 0 ? k - size : -1 })
                    if (m >= 0 && !seen[m] && t.Kind[m] == SurfaceKind.Land && biome[m] == biome[k]) { seen[m] = true; queue.Enqueue(m); }
            }
        }
        return (sum / n, patches);
    }

    [Fact]
    public void Generator9_IsGentlerAndBroader_AndTheSettingOrdersTheGrade()
    {
        // Generator 8 rolled steeply at every setting (a level every six tiles on Gentle) and speckled its biomes (beach
        // strips on every bank, holes where a tile stepped). Generator 9 shapes the land at the scale it is walked.
        var (oldGentle, oldPatches) = Shape(8, Relief.Gentle);
        var (gentle, patches) = Shape(9, Relief.Gentle);
        var (rolling, _) = Shape(9, Relief.Rolling);
        var (mountains, _) = Shape(9, Relief.Mountainous);
        Assert.True(gentle < 0.7 * oldGentle && gentle < 0.11, $"Gentle climbs {gentle:0.000} a tile (generator 8: {oldGentle:0.000})");
        Assert.True(gentle < rolling && rolling < mountains, $"grades {gentle:0.000} / {rolling:0.000} / {mountains:0.000}");
        Assert.True(patches * 2 < oldPatches, $"{patches} biome patches (generator 8: {oldPatches})");
    }
}
