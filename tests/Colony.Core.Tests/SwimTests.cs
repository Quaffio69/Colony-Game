using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.World;
using F = Colony.Core.Fluids.Water;

namespace Colony.Core.Tests;

/// <summary>Swimming (docs/design/people.md, Swimming): skill by race, practice up to a cap, sinking, breath, drowning,
/// and paths that weigh water by how the walker swims.</summary>
public class SwimTests
{
    /// <summary>
    /// Flat stone to level 3 (people stand at 4) on a 48x24 map, with a pool one level deep (its bed at 3) over
    /// x 18..29; <paramref name="wayRound"/> leaves a dry strip along y = 1 to walk round it. Filled 0.9 deep: over a
    /// sinker's head, under a swimmer's.
    /// </summary>
    private static ColonySim Pool(bool wayRound, int race = 0, int width = 12)
    {
        var w = new VoxelWorld(48, 24, 12);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 24; y++)
        for (int x = 0; x < 48; x++)
            w.Set(x, y, z, TileType.Stone);
        for (int y = wayRound ? 2 : 1; y <= 22; y++)
        for (int x = 18; x < 18 + width; x++)
            w.Set(x, y, 3, TileType.Air);
        // The rim: a dry strip along y = 1 (and 0) to walk round by, or walls along both edges so there is none.
        for (int x = 18; x < 18 + width; x++)
        for (int z = 4; z <= 7; z++)
        {
            if (!wayRound) w.Set(x, 0, z, TileType.Stone);
            w.Set(x, 23, z, TileType.Stone);
        }
        var sim = new ColonySim(w) { NeedsEnabled = false };
        if (race != 0) sim.SetRace(sim.Factions[0], race); // (the kaijin aren't a side to play: set directly)
        for (int y = wayRound ? 2 : 1; y <= 22; y++)
        for (int x = 18; x < 18 + width; x++)
            sim.Water.Add(new TilePos(x, y, 3), F.Full * 9 / 10);
        return sim;
    }

    /// <summary>A pit three levels deep (no climbing out) at x 10..13, y 10..13, filled to 2.9: everyone in it is in
    /// over their head, open to the sky.</summary>
    private static ColonySim Pit(int race)
    {
        var w = new VoxelWorld(24, 24, 12);
        for (int z = 0; z <= 5; z++)
        for (int y = 0; y < 24; y++)
        for (int x = 0; x < 24; x++)
            w.Set(x, y, z, TileType.Stone);
        for (int z = 3; z <= 5; z++)
        for (int y = 10; y <= 13; y++)
        for (int x = 10; x <= 13; x++)
            w.Set(x, y, z, TileType.Air);
        var sim = new ColonySim(w) { NeedsEnabled = false };
        if (race != 0) sim.SetRace(sim.Factions[0], race); // (the kaijin aren't a side to play: set directly)
        for (int y = 10; y <= 13; y++)
        for (int x = 10; x <= 13; x++)
            sim.Water.Add(new TilePos(x, y, 3), F.Full * 29 / 10);
        return sim;
    }

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    [Fact]
    public void Races_AreBornSwimmingAsTheirBodiesAllow()
    {
        var dwarves = Pool(wayRound: true);
        var aliens = Pool(wayRound: true, race: 1);
        var ds = Enumerable.Range(0, 12).Select(i => dwarves.AddColonist($"D{i}", new TilePos(2 + i, 10, 4))).ToList();
        var als = Enumerable.Range(0, 12).Select(i => aliens.AddColonist($"A{i}", new TilePos(2 + i, 10, 4))).ToList();
        Run(dwarves, 1);
        Run(aliens, 1);
        var dwarf = Catalog.Race(0).Body;
        var alien = Catalog.Race(1).Body;
        Assert.All(ds, c => Assert.InRange(c.Swimming, dwarf.SwimLow, dwarf.SwimHigh + 0.1f));
        Assert.All(ds, c => Assert.True(c.Swimming < Balance.SwimFloat, "dwarves are born sinkers"));
        Assert.All(als, c => Assert.InRange(c.Swimming, alien.SwimLow, alien.SwimHigh + 0.1f));
        Assert.All(als, c => Assert.True(c.Swimming >= Balance.SwimFloat, "aliens are born floating"));
        Assert.True(ds.Select(c => c.Swimming).Distinct().Count() > 3, "each is born different");
        Assert.True(dwarf.SwimCap < alien.SwimCap);
    }

    [Fact]
    public void Sinker_InOverItsHead_Drowns_ASwimmerBesideIt_Floats()
    {
        var sim = Pit(race: 0);
        var dwarf = sim.AddColonist("Dwarf", new TilePos(11, 11, 3));
        Run(sim, 5);
        Assert.Equal(WaterState.Sunk, dwarf.InWater);
        Assert.True(dwarf.HeadUnder);
        int breath = Catalog.Race(0).Body.Breath;
        Run(sim, breath - 20);
        Assert.Equal(Colonist.MaxHealth, dwarf.Health); // still holding its breath
        Run(sim, 20 + Colonist.MaxHealth / Balance.DrownDamage * Balance.DrownEvery + 20);
        Assert.True(dwarf.Dead);
        Assert.DoesNotContain(dwarf, sim.Colonists);
        Assert.Contains(sim.Events, e => e.Kind == EventKind.Death && e.Text.Contains("Dwarf"));

        var pit = Pit(race: 1);
        var alien = pit.AddColonist("Alien", new TilePos(11, 11, 3));
        Run(pit, 1200);
        Assert.Equal(WaterState.Swimming, alien.InWater);
        Assert.False(alien.HeadUnder);
        Assert.Equal(Colonist.MaxHealth, alien.Health);
        Assert.Equal(1f, alien.BreathLeft(pit));
    }

    [Fact]
    public void Practice_MakesABetterSwimmer_ButNoBetterThanItsRace()
    {
        var sim = Pit(race: 1);
        var alien = sim.AddColonist("Alien", new TilePos(11, 11, 3));
        Run(sim, 2);
        float born = alien.Swimming;
        Run(sim, 400);
        Assert.True(alien.Swimming > born, "time in the water teaches");
        int cap = Catalog.Race(1).Body.SwimCap;
        Run(sim, (int)((cap - born) * 10 * Balance.SwimPracticeTicks) + 200);
        Assert.Equal(cap, alien.Swimming);
    }

    [Fact]
    public void Sinker_GoesRoundAPool_WhenThereIsAWayRound()
    {
        var sim = Pool(wayRound: true);
        var dwarf = sim.AddColonist("Dwarf", new TilePos(10, 12, 4));
        var target = new TilePos(38, 12, 3);
        sim.Designations.Designate(target);
        bool wet = false;
        for (int i = 0; i < 3000 && sim.Designations.Count > 0; i++)
        {
            sim.Step();
            wet |= dwarf.InWater != WaterState.Dry;
        }
        Assert.Equal(0, sim.Designations.Count); // it got there and dug
        Assert.False(wet, "a dwarf walks round deep water");
        Assert.Equal(Colonist.MaxHealth, dwarf.Health);
    }

    [Fact]
    public void Swimmer_Crosses_WhenThereIsNoWayRound_AndSwimsSlowerThanItWalks()
    {
        var sim = Pool(wayRound: false, race: 1);
        var alien = sim.AddColonist("Alien", new TilePos(10, 12, 4));
        var target = new TilePos(38, 12, 3);
        sim.Designations.Designate(target);
        bool swam = false, under = false;
        int ticks = 0;
        for (; ticks < 4000 && sim.Designations.Count > 0; ticks++)
        {
            sim.Step();
            swam |= alien.InWater == WaterState.Swimming;
            under |= alien.HeadUnder;
        }
        Assert.Equal(0, sim.Designations.Count);
        Assert.True(swam);
        Assert.False(under);
        // 12 tiles of water at its skill take longer than 12 of ground.
        Assert.True(ticks > 28 * Colonist.TicksPerFlatStep + 12 * Colonist.TicksPerFlatStep, $"took {ticks} ticks");
    }

    [Fact]
    public void Sinker_WontTryAFordLongerThanItsBreath_ButHoldsItsBreathAcrossANarrowOne()
    {
        var sim = Pool(wayRound: false);
        var dwarf = sim.AddColonist("Dwarf", new TilePos(10, 12, 4));
        sim.Designations.Designate(new TilePos(38, 12, 3));
        bool under = false;
        for (int i = 0; i < 2500; i++)
        {
            sim.Step();
            under |= dwarf.HeadUnder;
        }
        Assert.False(under, "twelve tiles under water is more than a dwarf's breath: no way for it");
        Assert.Equal(1, sim.Designations.Count);

        var ford = Pool(wayRound: false, width: 3);
        var wader = ford.AddColonist("Dwarf", new TilePos(10, 12, 4));
        ford.Designations.Designate(new TilePos(38, 12, 3));
        under = false;
        for (int i = 0; i < 2500 && ford.Designations.Count > 0; i++)
        {
            ford.Step();
            under |= wader.HeadUnder;
        }
        Assert.True(under, "three tiles it holds its breath across");
        Assert.Equal(0, ford.Designations.Count);
        Assert.Equal(Colonist.MaxHealth, wader.Health);
    }

    [Fact]
    public void Sinker_CaughtUnderWater_MakesForTheAir_AndLives()
    {
        var sim = Pool(wayRound: false);
        var dwarf = sim.AddColonist("Dwarf", new TilePos(21, 12, 3)); // in the pool, four tiles from its edge
        Run(sim, 5);
        Assert.True(dwarf.HeadUnder);
        Run(sim, 600);
        Assert.False(dwarf.Dead);
        Assert.False(dwarf.HeadUnder);
        Assert.True(dwarf.Health > Colonist.MaxHealth / 2, $"health {dwarf.Health}");
    }
    // ---- The kaijin: a people of the water ---------------------------------------------------------------------------

    private const int Kaijin = 2;

    [Fact]
    public void Kaijin_HaveGills_SwimLikeFish_AndAreSlowOnLand()
    {
        var body = Catalog.Race(Kaijin).Body;
        Assert.Equal("kaijin", Catalog.Race(Kaijin).Id);
        Assert.True(body.Gills);
        Assert.True(body.LandStep > 1f);

        var pit = Pit(race: Kaijin);
        var diver = pit.AddColonist("Kaijin", new TilePos(11, 11, 3));
        Run(pit, 3000);
        Assert.Equal(WaterState.Swimming, diver.InWater);
        Assert.Equal(Colonist.MaxHealth, diver.Health); // in over its head for minutes, and never short of breath

        // A walk of 30 tiles: slower than a dwarf's on land, and across the pool quicker than over the ground.
        int Walk(int race, bool water)
        {
            var sim = water ? Pool(wayRound: false, race: race) : Pool(wayRound: true, race: race, width: 0);
            var c = sim.AddColonist("Walker", new TilePos(10, 12, 4));
            sim.Designations.Designate(new TilePos(40, 12, 3));
            int t = 0;
            for (; t < 6000 && sim.Designations.Count > 0; t++) sim.Step();
            Assert.Equal(0, sim.Designations.Count);
            return t;
        }
        int dwarfLand = Walk(0, water: false), kaijinLand = Walk(Kaijin, water: false), kaijinPool = Walk(Kaijin, water: true);
        Assert.True(kaijinLand > dwarfLand * 1.25f, $"kaijin {kaijinLand} vs dwarf {dwarfLand} ticks on land");
        Assert.True(kaijinPool < kaijinLand, $"kaijin {kaijinPool} ticks with the pool vs {kaijinLand} without");
    }

    [Fact]
    public void Kaijin_AreASideToPlay()
    {
        var sim = Pool(wayRound: true);
        Assert.True(Catalog.Race(Kaijin).Playable);
        sim.Commands.Execute(new Commands.ChooseRace(Kaijin));
        Assert.Equal(Kaijin, sim.Factions[0].Race);
        var c = sim.AddColonist("Someone", new TilePos(10, 12, 4));
        Run(sim, 1);
        Assert.True(c.Swimming >= Catalog.Race(Kaijin).Body.SwimLow);
    }

    [Fact]
    public void Kaijin_LiveOnTheSeaFloor_TheirHallsUnderTheWater_TheirFieldsKelpAndWeirs()
    {
        var sim = new Net.GameSettings(Seed: 11, Width: 384, Depth: 384, Height: 96, Colonists: 3, Colonies: 1)
            { Civs = new Civs.CivSettings(3, Civs.CivDifficulty.Normal, Civs.CivHistory.Established) }.Create();
        var kaijin = sim.Civs.All.Where(c => c.Race == Kaijin && !c.Wild).ToList();
        Assert.NotEmpty(kaijin);
        int under = 0, cells = 0, fields = 0, sites = 0;
        foreach (var civ in kaijin)
            foreach (var site in civ.Sites)
            {
                sites++;
                var heart = new TilePos(site.Center.X, site.Center.Y, Civs.CivRules.Surface(sim, site.Center.X, site.Center.Y) + 1);
                var (depth, _) = sim.Water.DepthAt(heart);
                Assert.True(depth >= Balance.TideMinDepth - 1, $"{site.Name}: its heart stands under {depth:0.0} levels of water");
                foreach (var room in site.Rooms(sim))
                    foreach (var c in room.Cells)
                    {
                        cells++;
                        if (sim.Water.DepthAt(c).Depth >= Balance.HeadDepth) under++;
                    }
            }
        foreach (var cell in sim.Farms.Cells)
            if (sim.Farms.TryGet(cell, out var crop) && kaijin.Any(k => k.Faction == sim.Farms.OwnerOf(cell)))
            {
                fields++;
                Assert.True(Nature.PlantInfo.IsAquatic(crop), $"a kaijin field of {crop}");
            }
        Assert.True(sites > 0 && cells > 0);
        Assert.True(under * 10 > cells * 8, $"{under} of {cells} kaijin room cells under the water");
        Assert.True(fields > 0, "the kaijin farm the sea floor");
        var champions = sim.Colonists.Where(c => c.Faction == kaijin[0].Faction).ToList();
        Assert.Matches("^[A-Z]", champions[0].Name);
        Assert.All(champions, c => Assert.True(c.Health > 0, $"{c.Name} drowned")); // they breathe the water
    }
}
