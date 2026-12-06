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
