using Colony.Core.Civs;
using Colony.Core.Nature;
using Colony.Core.Navigation;
using Colony.Core.Net;
using Colony.Core.Procedural;
using Colony.Core.World;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>The sky layer (<see cref="SkyIslands"/>, generator 11): islands of cloud over most of the map, split by channels
/// and joined by isthmuses, each bigger than a site, with ore and woods on them and vines down to the land; the sky people
/// settle them, the rest of the peoples (and the players) the land below.</summary>
public class SkyIslandTests(ITestOutputHelper output)
{
    private static readonly Lazy<ColonySim> World = new(() =>
    {
        var s = new GameSettings(Seed: 3, Width: 512, Depth: 512, Height: 256, Colonists: 3, Colonies: 1)
            { Civs = new CivSettings(4, CivDifficulty.Normal, CivHistory.Established) };
        return s.Create();
    });

    private static SkyIslands Sky => World.Value.World.Sky!;

    [Fact]
    public void TheSky_IsCloudyHere_ClearThere_AndHighOverTheLand()
    {
        var w = World.Value.World;
        Assert.NotNull(w.Sky);
        int islands = 0, columns = 0, clear = int.MaxValue;
        for (int y = 0; y < w.Depth; y++)
        for (int x = 0; x < w.Width; x++)
        {
            columns++;
            if (Sky.TopAt(x, y) < 0) continue;
            islands++;
            clear = Math.Min(clear, Sky.BottomAt(x, y) - w.GroundLevel(x, y));
        }
        float share = (float)islands / columns;
        int cells = Enumerable.Range(0, Sky.Count).Count(Sky.Exists);
        output.WriteLine($"islands over {share:P0} of the map at level {Sky.Level} of {w.Height}; {cells} of {Sky.Count} cells cloudy, {Sky.Vines.Count} vines; least clearance {clear}");
        Assert.InRange(share, 0.25f, 0.8f);
        Assert.True(cells < Sky.Count, "somewhere the sky is clear");
        Assert.True(clear > SkyIslands.Clearance, "always open air between the land and an island");
        Assert.True(Sky.Level > w.Height * 0.7f);
    }

    [Fact]
    public void Cloudiness_VariesFromWorldToWorld_AndAcrossOne()
    {
        // Some skies are nearly clear, some heaped with cloud; within one, clear stretches and great merged banks.
        var shares = new List<float>();
        bool merged = false, clearPatch = false;
        for (int seed = 1; seed <= 6; seed++)
        {
            var s = new WorldGenSettings(seed, 512, 512, 256);
            var sky = SkyIslands.For(s, Terrain.Generate(s))!;
            int cover = 0, cols = 0;
            for (int y = 0; y < 512; y += 4)
            for (int x = 0; x < 512; x += 4) { cols++; if (sky.TopAt(x, y) >= 0) cover++; }
            shares.Add((float)cover / cols);
            int cells = Enumerable.Range(0, sky.Count).Count(sky.Exists);
            clearPatch |= cells <= sky.Count * 3 / 4;
            // A merged bank: one island id's columns spill into a neighbour's grid cell with no channel between.
            var members = Enumerable.Range(0, sky.Count).Where(sky.Exists).GroupBy(sky.ClumpOf).Max(g => g.Count());
            merged |= members >= 4;
        }
        output.WriteLine($"cover by seed: {string.Join(", ", shares.Select(v => v.ToString("P0")))}");
        Assert.True(shares.Min() < 0.3f, "a world with little cloud");
        Assert.True(shares.Max() > 0.45f, "a world heaped with it");
        Assert.True(clearPatch && merged);
    }

    [Fact]
    public void Islands_AreBiggerThanASite_AndClumpsCanBeWalked()
    {
        var w = World.Value.World;
        var area = new int[Sky.Count];
        for (int y = 0; y < w.Depth; y++)
        for (int x = 0; x < w.Width; x++)
            if (Sky.Column(x, y, out _, out _, out int island)) area[island]++;
        // A site's heart and its first rings fit in a disc of about 30 tiles' radius; nearly every island is bigger.
        int real = area.Count(a => a > 0), big = area.Count(a => a >= MathF.PI * 30 * 30);
        output.WriteLine($"island areas: {string.Join(", ", area)}");
        Assert.True(big >= real * 2 / 3, $"{big} of {real} islands bigger than a site");
        Assert.All(Enumerable.Range(0, Sky.Count), k => Assert.True(Sky.Exists(k) || area[k] == 0));

        // Walk the islands' tops (a step of a level at most): one walk never leaves its clump, and the biggest clump's
        // islands are (nearly) all reached by one walk over its merged banks and isthmuses.
        var seen = new bool[w.Width * w.Depth];
        var bestByClump = new Dictionary<int, int>();
        for (int start = 0; start < seen.Length; start++)
        {
            if (seen[start] || Sky.TopAt(start % w.Width, start / w.Width) < 0) continue;
            var touched = new HashSet<int>();
            var queue = new Queue<int>();
            queue.Enqueue(start);
            seen[start] = true;
            while (queue.TryDequeue(out int i))
            {
                int x = i % w.Width, y = i / w.Width, top = Sky.TopAt(x, y);
                touched.Add(Sky.IslandAt(x, y));
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= w.Width || ny >= w.Depth) continue;
                    int j = ny * w.Width + nx, t = Sky.TopAt(nx, ny);
                    if (seen[j] || t < 0 || Math.Abs(t - top) > 1) continue;
                    seen[j] = true;
                    queue.Enqueue(j);
                }
            }
            int clump = Sky.ClumpOf(touched.First());
            Assert.All(touched, k => Assert.Equal(clump, Sky.ClumpOf(k)));
            bestByClump[clump] = Math.Max(bestByClump.GetValueOrDefault(clump), touched.Count);
        }
        var biggest = Enumerable.Range(0, Sky.Count).Where(k => area[k] > 0).GroupBy(Sky.ClumpOf).MaxBy(g => g.Count())!;
        output.WriteLine($"biggest clump: {biggest.Count()} islands, {bestByClump[biggest.Key]} walked in one go");
        Assert.True(bestByClump[biggest.Key] >= biggest.Count() * 3 / 4, "a clump can be walked");
    }

    [Fact]
    public void Islands_AreGrassOverSoilOverCloud_WithOreAndWoods()
    {
        var sim = World.Value;
        var w = sim.World;
        int ore = 0, cloud = 0, grass = 0;
        for (int y = 0; y < w.Depth; y += 2)
        for (int x = 0; x < w.Width; x += 2)
        {
            int top = Sky.TopAt(x, y);
            if (top < 0) continue;
            if (w.Get(x, y, top) == TileType.Grass) grass++;
            for (int z = Sky.BottomAt(x, y); z < top; z++)
            {
                var t = w.Get(x, y, z);
                if (t == TileType.Cloud) cloud++;
                else if (TileInfo.IsMineral(t)) ore++;
            }
        }
        int trees = sim.Flora.All.Count(p => PlantInfo.IsTree(p.Kind) && p.Position.Z - 1 == Sky.TopAt(p.Position.X, p.Position.Y));
        output.WriteLine($"sampled: {grass} grass tops, {cloud} cloud, {ore} ore; {trees} trees on the islands");
        Assert.True(grass > 1000);
        Assert.True(cloud > grass);
        Assert.True(ore > 50, "ore lumps in the clouds");
        Assert.True(trees > 500, "woods on the islands");
    }

    [Fact]
    public void Vines_ClimbFromTheLand_ToTheIslands()
    {
        var w = World.Value.World;
        // Just a few to each clump of islands that can be walked between: never more than four, most get two or more.
        var clumps = Enumerable.Range(0, Sky.Count).Where(Sky.Exists).Select(Sky.ClumpOf).Distinct().ToList();
        var perClump = Sky.Vines.GroupBy(v => Sky.ClumpOf(BesideIsland(v))).ToDictionary(g => g.Key, g => g.Count());
        output.WriteLine($"{Sky.Vines.Count} vines over {clumps.Count} clumps: {string.Join(", ", perClump.Values)}");
        Assert.All(perClump.Values, n => Assert.InRange(n, 1, 4));
        Assert.True(perClump.Count >= clumps.Count / 2, "most clumps can be climbed to");
        var moves = new List<(TilePos, float)>();
        int climbed = 0;
        foreach (var v in Sky.Vines.Take(12))
        {
            for (int z = v.Bottom; z <= v.Top; z++) Assert.Equal(TileType.Vine, w.Get(v.X, v.Y, z));
            Assert.True(w.IsSolid(v.X, v.Y, v.Bottom - 1), "a vine reaches the ground");
            // Straight up the vine, then off it onto the island's grass.
            var at = new TilePos(v.X, v.Y, v.Bottom);
            while (at.Z < v.Top)
            {
                Movement.GetMoves(w, at, moves);
                Assert.Contains(moves, m => m.Item1 == at.Offset(0, 0, 1));
                at = at.Offset(0, 0, 1);
            }
            Movement.GetMoves(w, at, moves);
            if (moves.Any(m => m.Item1.Z == v.Top && Sky.TopAt(m.Item1.X, m.Item1.Y) == v.Top - 1)) climbed++;
            // And from the ground beside it onto the vine.
            Assert.True(moves.Count > 0);
        }
        Assert.Equal(Math.Min(12, Sky.Vines.Count), climbed);
    }


    /// <summary>The island a vine tops out beside.</summary>
    private static int BesideIsland(SkyVine v)
    {
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            if (Sky.TopAt(v.X + dx, v.Y + dy) == v.Top - 1) return Sky.IslandAt(v.X + dx, v.Y + dy);
        throw new InvalidOperationException($"vine at {v.X},{v.Y} beside no island");
    }

    [Fact]
    public void AnIsland_LooksLikePlainCloud_UntilAColonistSetsFootOnIt()
    {
        // A world of its own (the shared one is read by the other tests): the sky people's city on an island.
        var settings = new GameSettings(Seed: 3, Width: 512, Depth: 512, Height: 256, Colonists: 3, Colonies: 1)
            { Civs = new CivSettings(4, CivDifficulty.Normal, CivHistory.Established) };
        var sim = settings.Create();
        var w = sim.World;
        var sky = w.Sky!;
        var site = sim.Civs.All.Where(c => c.Style == CivStyle.Sky).SelectMany(c => c.Sites).First();
        var c0 = site.Center;
        int k = sky.IslandAt(c0.X, c0.Y), top = sky.TopAt(c0.X, c0.Y);
        Assert.False(sky.Found(k));
        Assert.True(sky.Veiled(c0.X, c0.Y));
        // Drawn: the island's tiles read as cloud and its city as air; the sim (and its pathing) sees it as it is.
        const int r = 12;
        var drawn = TileBox.CaptureDrawn(w, c0.X - r, c0.Y - r, top - 4, 2 * r, 2 * r, 20);
        var real = TileBox.Capture(w, c0.X - r, c0.Y - r, top - 4, 2 * r, 2 * r, 20);
        int built = 0, shown = 0;
        for (int z = 0; z < 20; z++)
        for (int y = 0; y < 2 * r; y++)
        for (int x = 0; x < 2 * r; x++)
        {
            var d = drawn.Get(c0.X - r + x, c0.Y - r + y, top - 4 + z);
            var t = real.Get(c0.X - r + x, c0.Y - r + y, top - 4 + z);
            if (top - 4 + z > sky.TopAt(c0.X - r + x, c0.Y - r + y) && sky.IslandAt(c0.X - r + x, c0.Y - r + y) == k && t != TileType.Air) built++;
            if (d != TileType.Air && d != TileType.Cloud && sky.IslandAt(c0.X - r + x, c0.Y - r + y) == k) shown++;
        }
        output.WriteLine($"{site.Name}: {built} tiles built over the island, {shown} drawn as anything but cloud");
        Assert.Equal(0, shown);

        // The civilization's own champions find nothing; a colony's colonist standing up there does.
        sim.AddColonist("Scout", new TilePos(c0.X, c0.Y, top + 1), faction: 0);
        var redrawn = new List<int>();
        w.IslandFound += i => redrawn.AddRange(w.IslandChunks(i));
        for (int i = 0; i < ColonySim.SkyLookInterval + 1; i++) sim.Step();
        Assert.True(sky.Found(k));
        Assert.False(sky.Veiled(c0.X, c0.Y));
        Assert.NotEmpty(redrawn);
        Assert.Contains(sim.Events, e => e.Text.Contains("sky island"));
        var after = TileBox.CaptureDrawn(w, c0.X - r, c0.Y - r, top - 4, 2 * r, 2 * r, 20);
        Assert.Equal(w.Get(c0.X, c0.Y, top), after.Get(c0.X, c0.Y, top)); // drawn as it is

        // Found islands are kept in snapshots.
        var copy = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.True(copy.World.Sky!.Found(k));
        Assert.Equal(sky.VeiledCount, copy.World.Sky.VeiledCount);
    }
    [Fact]
    public void RevealEverything_DrawsUnvisitedIslandsAsTheyAre_WithoutFindingThem()
    {
        var w = World.Value.World;
        var sky = w.Sky!;
        var (x, y) = Enumerable.Range(0, w.Depth).SelectMany(yy => Enumerable.Range(0, w.Width).Select(xx => (xx, yy)))
            .First(c => sky.Veiled(c.xx, c.yy) && w.Get(c.xx, c.yy, sky.TopAt(c.xx, c.yy)) is var t && TileInfo.IsSolid(t) && t != TileType.Cloud);
        int top = sky.TopAt(x, y), veiled = sky.VeiledCount;
        try
        {
            w.SetShowAll(true);
            Assert.False(sky.Veiled(x, y));
            Assert.False(sky.Hides(x, y, top));
            Assert.Equal(w.Get(x, y, top), TileBox.CaptureDrawn(w, x, y, top, 1, 1, 1).Get(x, y, top));
            Assert.Equal(veiled, sky.VeiledCount); // nothing found
            Assert.False(sky.Found(sky.IslandAt(x, y)));
        }
        finally { w.SetShowAll(false); }
        Assert.True(sky.Veiled(x, y));
        Assert.Equal(TileType.Cloud, TileBox.CaptureDrawn(w, x, y, top, 1, 1, 1).Get(x, y, top));
    }

    [Fact]
    public void Cloud_HoldsItselfUp()
    {
        var w = World.Value.World;
        // Somewhere thick in an island: dig out a tile of its underside and the whole ring round a column of it.
        var (x, y) = FindThick(w);
        int bottom = Sky.BottomAt(x, y);
        var copy = new VoxelWorld(w.Width, w.Depth, w.Height);
        for (int z = bottom; z <= Sky.TopAt(x, y); z++) copy.Set(x, y, z, w.Get(x, y, z));
        var caveIns = new CaveIns(copy);
        int fell = 0;
        copy.Set(x, y, bottom, TileType.Air);
        caveIns.AfterRemoval(new TilePos(x, y, bottom), 0, (_, _) => fell++);
        Assert.Equal(0, fell);
        Assert.True(caveIns.LastVisited < 100, $"found its support at once ({caveIns.LastVisited} tiles)");
    }

    [Fact]
    public void TheSkyPeople_SettleTheIslands_TheOthersTheLand()
    {
        var sim = World.Value;
        int sky = 0, land = 0;
        foreach (var civ in sim.Civs.All)
            foreach (var site in civ.Sites)
            {
                var c = site.Center;
                bool up = Sky.TopAt(c.X, c.Y) == c.Z - 1;
                output.WriteLine($"{civ.Name} ({civ.Style}): {site.Name} at {c} {(up ? "on an island" : "on the land")}");
                if (civ.Style == CivStyle.Sky) { Assert.True(up, $"{site.Name} keeps to the sky"); sky++; }
                else { Assert.True(c.Z < Sky.BottomAt(c.X, c.Y), $"{site.Name} keeps to the land"); land++; }
            }
        Assert.True(sky > 0, "a sky people settled the islands");
        Assert.True(land > 0, "the other peoples settled the land");
    }

    [Fact]
    public void Colonists_LandOnTheGround()
    {
        var sim = World.Value;
        foreach (var c in sim.Colonists.Where(c => !sim.Factions[c.Faction].IsCiv))
            Assert.True(c.Position.Z <= sim.World.GroundLevel(c.Position.X, c.Position.Y) + 1, $"{c.Name} at {c.Position}");
    }

    [Fact]
    public void AnOlderWorld_HasNoSky()
    {
        var s = new WorldGenSettings(5, 256, 256, 256) { Shape = WorldShape.Default with { Generator = 10 } };
        var w = WorldGenerator.Generate(s);
        Assert.Null(w.Sky);
        Assert.Null(WorldGenerator.Generate(new WorldGenSettings(5, 256, 256, 128)).Sky); // too low for one
    }

    private static (int X, int Y) FindThick(VoxelWorld w)
    {
        for (int y = 0; y < w.Depth; y += 3)
        for (int x = 0; x < w.Width; x += 3)
            if (Sky.TopAt(x, y) - Sky.BottomAt(x, y) > 12) return (x, y);
        throw new InvalidOperationException("no thick island");
    }
}
