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
        var s = new GameSettings(Seed: 5, Width: 512, Depth: 512, Height: 256, Colonists: 3, Colonies: 1)
            { Civs = new CivSettings(4, CivDifficulty.Normal, CivHistory.Established) };
        return s.Create();
    });

    private static SkyIslands Sky => World.Value.World.Sky!;

    [Fact]
    public void TheSky_IsMostlyIslands_HighOverTheLand()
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
        output.WriteLine($"islands over {share:P0} of the map at level {Sky.Level} of {w.Height}; {Sky.Count} islands, {Sky.Vines.Count} vines; least clearance {clear}");
        Assert.True(share > 0.45f, $"islands cover {share:P0}");
        Assert.True(clear > SkyIslands.Clearance, "always open air between the land and an island");
        Assert.True(Sky.Level > w.Height * 0.7f);
    }

    [Fact]
    public void Islands_AreSplitByChannels_JoinedByIsthmuses_EachBiggerThanASite()
    {
        var w = World.Value.World;
        var area = new int[Sky.Count];
        for (int y = 0; y < w.Depth; y++)
        for (int x = 0; x < w.Width; x++)
            if (Sky.Column(x, y, out _, out _, out int island)) area[island]++;
        // A site's heart and its first rings fit in a disc of about 30 tiles' radius; the islands are far bigger.
        int big = area.Count(a => a >= MathF.PI * 30 * 30);
        output.WriteLine($"island areas: {string.Join(", ", area)}");
        Assert.True(big >= Sky.Count * 3 / 4, $"{big} of {Sky.Count} islands bigger than a site");

        // Walk the islands' tops (a step of a level at most): nearly every island column is reached from any other, over
        // the isthmuses (without them each island would be a world of its own).
        var seen = new bool[w.Width * w.Depth];
        int start = -1, total = 0;
        for (int i = 0; i < seen.Length; i++)
            if (Sky.TopAt(i % w.Width, i / w.Width) >= 0) { total++; if (start < 0) start = i; }
        var queue = new Queue<int>();
        queue.Enqueue(start);
        seen[start] = true;
        int reached = 0;
        var touched = new HashSet<int>();
        while (queue.TryDequeue(out int i))
        {
            reached++;
            int x = i % w.Width, y = i / w.Width, top = Sky.TopAt(x, y);
            if (Sky.Column(x, y, out _, out _, out int id)) touched.Add(id);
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
        output.WriteLine($"walked {reached} of {total} island columns, over {touched.Count} islands");
        Assert.True(touched.Count >= area.Count(a => a > 0) * 3 / 4, "the isthmuses join the islands");
        Assert.True(reached > total * 0.6f);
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
        Assert.True(Sky.Vines.Count >= Sky.Count * 2, $"{Sky.Vines.Count} vines for {Sky.Count} islands");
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
