using Colony.Core.Net;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>
/// Chunks as generated let go of their tiles away from everyone and are generated again when read (VoxelWorld.Evict,
/// Restore): every chunk must come out of the generator on its own exactly as the world's generation made it, and a colony
/// whose world evicts must play exactly like one whose world never does.
/// </summary>
public class ChunkEvictionTests
{
    [Theory]
    [InlineData(31, 256, 256, 224, 14)] // sky islands, keeps, caverns, ore, lodes
    [InlineData(5, 320, 192, 128, 14)]
    [InlineData(77, 256, 256, 192, 13)]
    [InlineData(9, 128, 128, 64, 6)]
    public void EveryChunk_RegeneratesOnItsOwn_ExactlyAsGenerated(int seed, int w, int d, int h, int generator)
    {
        var s = new WorldGenSettings(seed, w, d, h) { Shape = WorldShape.Default with { Generator = generator } };
        var world = WorldGenerator.Generate(s);
        Assert.NotNull(world.Regenerate);
        int varied = 0;
        for (int cz = 0; cz < world.ChunksZ; cz++)
        for (int cy = 0; cy < world.ChunksY; cy++)
        for (int cx = 0; cx < world.ChunksX; cx++)
        {
            var c = world.GetChunk(cx, cy, cz)!;
            var made = world.Regenerate!(cx, cy, cz);
            Assert.True(c.SameTiles(made), $"chunk ({cx},{cy},{cz})");
            Assert.Equal(c.NonAirCount, made.NonAirCount);
            Assert.Equal(c.SolidCount, made.SolidCount);
            Assert.Equal(c.StairCount, made.StairCount);
            if (!c.IsUniform) varied++;
        }
        Assert.True(varied > 50, $"{varied} varied chunks");
    }

    [Fact]
    public void APeekingRead_SeesTheTilesAsGenerated_AndLeavesTheChunksEvicted()
    {
        var sim = ColonySim.Generate(new WorldGenSettings(31, 128, 128, 96), colonists: 0);
        var w = sim.World;
        int sx = 40, sy = 40, sz = 20, z0 = Math.Max(0, w.GroundLevel(64, 64) - 10);
        var before = new TileType[sx * sy * sz];
        w.CopyBox(44, 44, z0, sx, sy, sz, before);
        sim.EvictFar(all: true);
        Assert.True(w.EvictedChunks > 0);
        int evicted = w.EvictedChunks;
        long restores = w.Restores;
        var peeked = new System.Collections.Concurrent.ConcurrentDictionary<int, Chunk>();
        var after = new TileType[sx * sy * sz];
        w.CopyBox(44, 44, z0, sx, sy, sz, after, peeked);
        Assert.Equal(before, after);
        Assert.NotEmpty(peeked);
        Assert.Equal(evicted, w.EvictedChunks); // nothing brought back
        Assert.Equal(restores, w.Restores);
    }

    [Fact]
    public void AWorldThatLetsGoOfFarLandAndWaterUpFront_PlaysExactlyLikeOneThatDoesNot()
    {
        var settings = new GameSettings(4321, 192, 192, 96, 5, 1);
        var a = ColonySim.Generate(settings.World, colonists: 5);
        var b = ColonySim.Generate(settings.World, colonists: 5);
        a.LetGoOfFar();
        Assert.True(a.World.EvictedChunks > 0);
        for (int t = 0; t < 1200; t++)
        {
            a.Step();
            b.Step();
            if (t % 100 == 0) Assert.Equal(Net.StateHash.Compute(b), Net.StateHash.Compute(a));
        }
        Assert.Equal(Net.StateHash.Compute(b), Net.StateHash.Compute(a));
    }

    /// <summary>A settling game (a save) only brings connectivity up to date, where a loaded one labels it from scratch:
    /// after play that digs, with labels made with the world, packed and evicted, both must hold the very same labelling.</summary>
    [Fact]
    public void ConnectivityKeptUpToDate_IsExactlyWhatLabellingFromScratchGives()
    {
        var settings = new GameSettings(4321, 192, 192, 96, 5, 1);
        var sim = ColonySim.Generate(settings.World, colonists: 5);
        sim.EvictInterval = 4;
        var home = sim.Colonists[0].Position;
        int g = home.Z - 1;
        for (int t = 0; t < 100; t++) sim.Step();
        sim.Commands.Submit(new Commands.DesignateBox(new TilePos(home.X + 3, home.Y - 2, g), new TilePos(home.X + 6, home.Y + 2, g + 1), Orders.DesignationKind.Dig));
        foreach (var c in sim.Colonists) sim.Commands.Submit(new Commands.SetWorkPriority(c.Id, Agents.Work.Mining, 1));
        for (int t = 0; t < 10; t++) sim.Step();
        int ordered = sim.Designations.Count, version = sim.Connectivity.Version;
        for (int t = 0; t < 1500; t++) sim.Step();
        Assert.True(sim.Designations.Count < ordered - 5, $"the colonists dug: {sim.Designations.Count} of {ordered} orders left");
        sim.Settle(); // (connectivity updates lazily: the dug ground may first be labelled here)
        Assert.True(sim.Connectivity.Version > version, "the walkable ground changed");
        ulong kept = sim.Connectivity.Fingerprint();
        sim.Connectivity.Reset();
        sim.Connectivity.Update();
        Assert.Equal(sim.Connectivity.Fingerprint(), kept);
    }

    [Fact]
    public void AColonyWhoseWorldEvicts_PlaysExactlyLikeOneThatNeverDoes()
    {
        var settings = new GameSettings(4321, 192, 192, 96, 5, 1);
        var a = ColonySim.Generate(settings.World, colonists: 5);
        var b = ColonySim.Generate(settings.World, colonists: 5);
        b.World.RestoreAll();           // (a new world is born with far land already let go of)
        b.EvictInterval = int.MaxValue; // never
        a.EvictInterval = 4;            // a slice every few ticks
        int evictedMost = 0, packedMost = 0;
        for (int t = 0; t < 1500; t++)
        {
            a.Step();
            b.Step();
            evictedMost = Math.Max(evictedMost, a.World.EvictedChunks);
            packedMost = Math.Max(packedMost, a.Connectivity.PackedChunks);
            if (t % 100 == 99) Assert.Equal(StateHash.Compute(b), StateHash.Compute(a));
        }
        Assert.True(evictedMost > 20, $"chunks evicted ({evictedMost} at most)");
        Assert.True(packedMost > 20, $"connectivity chunks packed ({packedMost} at most)");
        Assert.Equal(0, b.World.EvictedChunks);
        // Packed connectivity answers as unpacked did: components and regions everywhere on a sample.
        for (int i = 0; i < 4000; i++)
        {
            uint h = (uint)i * 2654435761u;
            var p = new TilePos((int)(h % 192), (int)((h >> 8) % 192), (int)((h >> 16) % 96));
            Assert.Equal(b.Connectivity.ComponentOf(p), a.Connectivity.ComponentOf(p));
            Assert.Equal(b.Connectivity.RegionOf(p), a.Connectivity.RegionOf(p));
        }
        Assert.Equal(Snapshot.Take(b, settings), Snapshot.Take(a, settings));
        // Every chunk still reads as generated or as changed: bring them all back and compare the whole world.
        a.World.RestoreAll();
        foreach (var (ca, cb) in a.World.Chunks.Zip(b.World.Chunks)) Assert.True(ca.SameTiles(cb), $"chunk {ca.Coord}");
    }
}
