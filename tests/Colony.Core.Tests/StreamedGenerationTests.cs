using Colony.Core.Civs;
using Colony.Core.Navigation;
using Colony.Core.Net;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>
/// A new game's world streams (WorldGenerator.GenerateWithTerrain with stream): the flora, connectivity's labels and the
/// water's spans are made with the tiles a band of chunk rows at a time, and the tiles are let go of as soon as nothing to
/// come reads them. That must make exactly the world made whole first: every tile and chunk extra, every plant, label and
/// drop of water, and the same play after.
/// </summary>
public class StreamedGenerationTests
{
    [Theory]
    [InlineData(31, 256, 256, 224, 15)]   // sky islands and their ruined keeps (whose roofs are laid after the bands), caverns
    [InlineData(12345, 384, 384, 160, 15)]
    [InlineData(5, 320, 192, 128, 12)]
    [InlineData(9, 256, 192, 96, 6)]      // before cavern lakes (generator 7): no lakes read ahead
    public void AStreamedWorld_IsTheWorldMadeWhole(int seed, int w, int d, int h, int generator)
    {
        var gs = new GameSettings(seed, w, d, h, 7, 1) { Shape = WorldShape.Default with { Generator = generator }, Civs = CivSettings.Default };
        var whole = ColonySim.Generate(gs.World, gs.Colonists, civs: gs.Civs, streamed: false);
        var streamed = ColonySim.Generate(gs.World, gs.Colonists, civs: gs.Civs, streamed: true);
        // (both let go of far land once their civilizations are made: chunks compare by what they read as, evicted or not)
        Assert.True(streamed.World.EvictedChunks > 0, "the streamed world let go of nothing");

        Assert.Equal(whole.Connectivity.Fingerprint(), streamed.Connectivity.Fingerprint());
        Assert.Equal(StateHash.Compute(whole), StateHash.Compute(streamed));
        for (int i = 0; i < whole.World.Chunks.Count; i++)
            Assert.True(ChunkBytes(whole.World.Chunks[i]).AsSpan().SequenceEqual(ChunkBytes(streamed.World.Chunks[i])), $"chunk {i}");
        Assert.Equal(Snapshot.Take(whole, gs), Snapshot.Take(streamed, gs)); // water, flora, civilizations, colonists...

        for (int t = 0; t < 300; t++)
        {
            whole.Step();
            streamed.Step();
        }
        Assert.Equal(StateHash.Compute(whole), StateHash.Compute(streamed));
        Assert.Equal(Snapshot.Take(whole, gs), Snapshot.Take(streamed, gs));
    }

    private static byte[] ChunkBytes(Chunk c)
    {
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) c.SnapSave(bw);
        return ms.ToArray();
    }

    [Fact]
    public void LabelsMadeWithTheWorld_GoWhereItChangedSince()
    {
        var world = WorldGenerator.Generate(new WorldGenSettings(12345, 128, 128, 96));
        var pre = new Connectivity.Prelabels(world);
        Connectivity.Prelabel(world, pre, 0, world.ChunksY);
        // Changes after the labels were made: a pit dug across a chunk corner, a wall where there was air.
        int gx = 63, gy = 63, top = world.GroundLevel(gx, gy);
        for (int y = gy - 2; y <= gy + 2; y++)
        for (int x = gx - 2; x <= gx + 2; x++)
        for (int z = top - 3; z <= top; z++)
            world.Set(x, y, z, TileType.Air);
        world.Set(20, 20, world.GroundLevel(20, 20) + 1, TileType.Stone);
        Assert.Contains(false, pre.Done);

        var adopted = new Connectivity(world);
        adopted.Adopt(pre);
        adopted.Update();
        var fresh = new Connectivity(world);
        fresh.Update();
        Assert.Equal(fresh.Fingerprint(), adopted.Fingerprint());
        Assert.Equal(fresh.RegionCount, adopted.RegionCount);
        Assert.Equal(fresh.ComponentCount, adopted.ComponentCount);
    }

    [Fact]
    public void HoldingPipesWhileSettling_ChangesNothing()
    {
        var (world, terrain) = WorldGenerator.GenerateWithTerrain(new WorldGenSettings(77, 256, 256, 128));
        var held = new Fluids.Water(world) { HoldPipes = true };
        var plain = new Fluids.Water(world);
        held.FillFromTerrain(terrain);
        plain.FillFromTerrain(terrain);
        for (int s = 0; s < 120; s++)
        {
            held.Step();
            plain.Step();
            if (s == 60) // a spring and a dug channel midway (water reaching blocks out of play, spans changing)
            {
                int wet = terrain.Water.AsSpan().IndexOfAnyExcept((byte)0), x = wet % terrain.Width, y = wet / terrain.Width;
                world.Set(x + 1, y, terrain.Surface[wet], TileType.Air);
                held.Step();
                plain.Step();
            }
        }
        held.ReleaseHeld();
        Assert.Equal(Bytes(plain), Bytes(held));
        for (int s = 0; s < 40; s++) { held.Step(); plain.Step(); }
        Assert.Equal(Bytes(plain), Bytes(held));
    }

    private static byte[] Bytes(Fluids.Water water)
    {
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) water.SnapSave(bw);
        return ms.ToArray();
    }

    [Fact]
    public void SpansReadAhead_GoWhereTheGroundChangedSince()
    {
        var (world, terrain) = WorldGenerator.GenerateWithTerrain(new WorldGenSettings(12345, 256, 256, 128));
        var ahead = new Fluids.Water.SpansAhead(world);
        var poured = Fluids.Water.BlocksPoured(terrain, world.Geology, world.ChunksX, world.ChunksY);
        ahead.Read(poured, 0, world.ChunksY);
        // Dig into a wet column after its block's spans were read.
        int wet = terrain.Water.AsSpan().IndexOfAnyExcept((byte)0);
        Assert.True(wet >= 0);
        int x = wet % terrain.Width, y = wet / terrain.Width, bi = (y >> Chunk.Shift) * world.ChunksX + (x >> Chunk.Shift);
        Assert.NotNull(ahead.ByBlock[bi]);
        world.Set(x, y, terrain.Surface[wet] - 2, TileType.Air);
        Assert.Null(ahead.ByBlock[bi]);

        var a = new Fluids.Water(world);
        a.Adopt(ahead);
        a.FillFromTerrain(terrain);
        var b = new Fluids.Water(world);
        b.FillFromTerrain(terrain);
        for (int s = 0; s < 20; s++) { a.Step(); b.Step(); }
        Assert.Equal(Bytes(b), Bytes(a));
    }
}
