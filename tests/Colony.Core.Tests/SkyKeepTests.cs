using Colony.Core.Civs;
using Colony.Core.Navigation;
using Colony.Core.Net;
using Colony.Core.Procedural;
using Colony.Core.Relics;
using Colony.Core.World;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>The ruined keeps on the sky islands (<see cref="SkyKeep"/>, generator 13): castles of the vanished lords of the
/// air on a small share of the islands, made from the seed alone, crumbling (breached walls, fallen towers, holed floors),
/// overgrown, reachable from the land by the islands' vines, hidden with their islands until found, and holding now and
/// then a few low relics lying loose for whoever climbs up.</summary>
public class SkyKeepTests(ITestOutputHelper output)
{
    /// <summary>A world with keeps whose keeps hold relics (the first seed that has both).</summary>
    private static readonly Lazy<ColonySim> World = new(() =>
    {
        for (int seed = 1; ; seed++)
        {
            var w = new WorldGenSettings(seed, 512, 512, 256);
            if (SkyIslands.For(w, Terrain.Generate(w)) is not { Keeps.Count: > 0 }) continue;
            var s = new GameSettings(Seed: seed, Width: 512, Depth: 512, Height: 256, Colonists: 3, Colonies: 1)
                { Civs = new CivSettings(4, CivDifficulty.Normal, CivHistory.Established) };
            var sim = s.Create();
            if (sim.Relics.All.Any(r => sim.World.Sky!.KeepOver(r.Cell.X, r.Cell.Y) != null)) { _seed = seed; return sim; }
        }
    });

    private static SkyIslands Sky => World.Value.World.Sky!;

    [Fact]
    public void Keeps_StandOnASmallShareOfTheIslands()
    {
        int islands = 0, keeps = 0, worlds = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            var s = new WorldGenSettings(seed, 512, 512, 256);
            var sky = SkyIslands.For(s, Terrain.Generate(s))!;
            int n = Enumerable.Range(0, sky.Count).Count(sky.Exists);
            islands += n;
            keeps += sky.Keeps.Count;
            if (sky.Keeps.Count > 0) worlds++;
            Assert.All(sky.Keeps, k => Assert.True(sky.Exists(k.Island)));
            Assert.Equal(sky.Keeps.Count, sky.Keeps.Select(k => k.Island).Distinct().Count()); // one to an island at most
        }
        output.WriteLine($"{keeps} keeps on {islands} islands over 8 worlds ({(float)keeps / islands:P0}); {worlds} worlds with one or more");
        Assert.True(keeps >= 2, "some worlds have keeps");
        Assert.InRange((float)keeps / islands, 0.02f, 0.2f);
    }

    [Fact]
    public void Keeps_AreMadeFromTheSeed_AndOnlyByGenerator13()
    {
        _ = World.Value;
        var s = new WorldGenSettings(_seed, 512, 512, 256);
        var t = Terrain.Generate(s);
        var a = SkyIslands.For(s, t)!;
        var b = SkyIslands.For(s, Terrain.Generate(s))!;
        Assert.NotEmpty(a.Keeps);
        Assert.Equal(a.Keeps.Select(k => (k.Island, k.X0, k.Y0, k.X1, k.Y1, k.Floor, k.Side, k.Name)), b.Keeps.Select(k => (k.Island, k.X0, k.Y0, k.X1, k.Y1, k.Floor, k.Side, k.Name)));
        foreach (var k in a.Keeps)
            for (int y = k.BY0; y <= k.BY1; y++)
            for (int x = k.BX0; x <= k.BX1; x++)
            for (int h = 0; h <= SkyKeep.Tallest; h++)
                Assert.Equal(a.Keeps[k.Id].Tile(x, y, h), b.Keeps[k.Id].Tile(x, y, h));
        // The same world from the generator before has none (old saves rebuild as they were).
        var old = SkyIslands.For(s with { Shape = s.Shape with { Generator = 12 } }, t)!;
        Assert.Empty(old.Keeps);
        // And the sim's world is the same one.
        Assert.Equal(a.Keeps.Select(k => k.Name), Sky.Keeps.Select(k => k.Name));
    }

    private static int _seed;

    [Fact]
    public void AKeep_IsARuin_OnLevelledGrass_Overgrown()
    {
        var sim = World.Value;
        var w = sim.World;
        foreach (var k in Sky.Keeps)
        {
            int walls = 0, breaches = 0, decks = 0, stairs = 0;
            for (int y = k.BY0; y <= k.BY1; y++)
            for (int x = k.BX0; x <= k.BX1; x++)
            {
                Assert.Equal(k.Floor, Sky.TopAt(x, y)); // levelled
                Assert.Equal(k.Island, Sky.IslandAt(x, y)); // all on its own island
                var ground = w.Get(x, y, k.Floor);
                Assert.True(ground is TileType.Grass or TileType.Stone, $"{ground} under a keep");
                for (int h = 1; h <= SkyKeep.Tallest; h++)
                {
                    var tile = w.Get(x, y, k.Floor + h);
                    if (tile == TileType.Wall) walls++;
                    else if (tile == TileType.Deck) decks++;
                    else if (TileInfo.IsStair(tile)) stairs++;
                }
            }
            // A breach: a stretch of the curtain down to its footing.
            for (int x = k.X0 + 3; x <= k.X1 - 3; x++)
                foreach (int y in new[] { k.Y0, k.Y1 })
                    if (w.Get(x, y, k.Floor + 2) == TileType.Air) breaches++;
            for (int y = k.Y0 + 3; y <= k.Y1 - 3; y++)
                foreach (int x in new[] { k.X0, k.X1 })
                    if (w.Get(x, y, k.Floor + 2) == TileType.Air) breaches++;
            int plants = sim.Flora.All.Count(p => k.Covers(p.Position.X, p.Position.Y) && p.Position.Z == k.Floor + 1);
            output.WriteLine($"{k.Describe(0)} ({k.W}x{k.D}, gate {k.Side}) on island {k.Island} at {k.Center}: {walls} wall cells, {breaches} open curtain cells (gate and breaches), {decks} deck, {stairs} stair, {plants} plants");
            Assert.True(walls > 400, "walls and towers");
            Assert.True(breaches >= 3, "a gate at least");
            Assert.Equal(5, stairs); // the keep's stair, up to its upper floor
            Assert.True(decks > 10);
            Assert.True(plants > 10, "overgrown");
            Assert.True(w.FloorAt(k.Center) == 0); // the courtyard is grass, not paved
        }
    }

    [Fact]
    public void Keeps_AreReachedFromTheLand_AndTheirRelicsLieWhereColonistsCanTakeThem()
    {
        var sim = World.Value;
        var vines = Sky.Vines.Select(v => new TilePos(v.X, v.Y, v.Bottom)).ToList();
        int relics = 0;
        foreach (var k in Sky.Keeps)
        {
            var gate = k.GateCell;
            Assert.True(Movement.IsStandable(sim.World, gate));
            Assert.Contains(vines, v => sim.Connectivity.Connected(v, gate)); // a vine of its clump comes up from the land
            foreach (var spot in k.RelicSpots())
                Assert.True(sim.Connectivity.Connected(gate, spot), $"{spot} in {k.Name} reached from its gate");
            var mine = sim.Relics.All.Where(r => k.Covers(r.Cell.X, r.Cell.Y)).ToList();
            output.WriteLine($"{k.Name}: {string.Join(", ", mine.Select(r => $"«{r.Name}» ({r.Rarity}, {r.Describe(0)}) at {r.Cell}"))}");
            Assert.InRange(mine.Count, 0, Balance.KeepRelicOdds.Length - 1);
            foreach (var r in mine)
            {
                relics++;
                Assert.Equal(RelicPlace.Ground, r.Place);
                Assert.True(r.Rarity <= Rarity.Fabled, "only the low rarities");
                Assert.InRange(r.Quality, 1, 2);
                Assert.Equal(-1, r.OriginCiv); // no people covets them
                Assert.NotEmpty(r.Traits);
                Assert.Contains(r.Cell, k.RelicSpots());
                Assert.True(sim.Connectivity.Connected(gate, r.Cell));
            }
        }
        Assert.True(relics > 0);
    }

    [Fact]
    public void KeepRelics_AreTheSameOnEveryPeer()
    {
        var sim = World.Value;
        var again = new GameSettings(Seed: _seed, Width: 512, Depth: 512, Height: 256, Colonists: 3, Colonies: 1)
            { Civs = new CivSettings(4, CivDifficulty.Normal, CivHistory.Established) }.Create();
        static string Of(ColonySim s) => string.Join("|", s.Relics.All.Where(r => s.World.Sky!.KeepOver(r.Cell.X, r.Cell.Y) != null)
            .Select(r => $"{r.Id} {r.Name} {r.Kind} {r.Rarity} {r.Quality} {r.Cell} {string.Join(",", r.Traits)}"));
        Assert.Equal(Of(sim), Of(again));
    }

    [Fact]
    public void AKeep_IsHiddenWithItsIsland_UntilFound_AndTheSkyPeopleShunIt()
    {
        var sim = World.Value;
        var k = Sky.Keeps[0];
        if (!Sky.Found(k.Island)) Assert.True(Sky.Hides(k.Center.X, k.Center.Y, k.Floor + SkyKeep.Tallest), "veiled with its island");
        foreach (var r in sim.Relics.All.Where(r => r.Place == RelicPlace.Ground && k.Covers(r.Cell.X, r.Cell.Y)))
            Assert.True(Sky.Found(k.Island) || Sky.Hides(r.Cell.X, r.Cell.Y, r.Cell.Z));
        foreach (var civ in sim.Civs.All)
            foreach (var site in civ.Sites)
            {
                Assert.All(Sky.Keeps, keep => Assert.False(keep.Covers(site.Center.X, site.Center.Y), $"{site.Name} on {keep.Name}"));
                foreach (var p in site.Plots)
                    Assert.All(Sky.Keeps, keep => Assert.False(p.X0 <= keep.BX1 && p.X1 >= keep.BX0 && p.Y0 <= keep.BY1 && p.Y1 >= keep.BY0
                        && sim.World.SurfaceLevel(p.X0, p.Y0) > sim.World.GroundLevel(p.X0, p.Y0), $"{site.Name}'s plot over {keep.Name}"));
            }
    }
}
