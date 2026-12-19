using Colony.Core.Agents;
using Colony.Core.Nature;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>The animals of the other layers (docs/design/wildlife.md, Realms): the deep caverns, the abyss and the sky islands.
/// Each keeps to its layer and comes only where people are in it; fliers fly.</summary>
public class RealmAnimalTests
{
    private const int Size = 96, Top = 44; // solid rock from 0 to Top: the land's floor is Top + 1
    private const int CaveFloor = 20, AbyssFloor = 5;

    /// <summary>A world of rock with a wide cavern (three levels high, its floor at <see cref="CaveFloor"/>) and an abyss pocket under
    /// it (its floor at <see cref="AbyssFloor"/>, under <see cref="Balance.AbyssLevels"/>: the abyss of a world without layers).</summary>
    private static ColonySim Deep()
    {
        var w = new VoxelWorld(Size, Size, 64);
        for (int z = 0; z <= Top; z++)
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
            w.Set(x, y, z, TileType.Stone);
        foreach (int floor in new[] { CaveFloor, AbyssFloor })
            for (int z = floor; z < floor + 3; z++)
            for (int y = 4; y < Size - 4; y++)
            for (int x = 4; x < Size - 4; x++)
                w.Set(x, y, z, TileType.Air);
        return new ColonySim(w) { NeedsEnabled = false };
    }

    private static TilePos Cave(int x, int y) => new(x, y, CaveFloor);
    private static TilePos Abyss(int x, int y) => new(x, y, AbyssFloor);
    private static AnimalKind K(string id) => Animals.ById(id);

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    private static Colonist Person(ColonySim sim, TilePos at, string name = "Urist")
    {
        var c = sim.AddColonist(name, at, noNeeds: true);
        foreach (Work w in Enum.GetValues<Work>()) c.SetPriority(w, 0);
        return c;
    }

    // ---- The catalogue -------------------------------------------------------------------------------------------------

    [Fact]
    public void Catalogue_HasCaveAbyssAndSkyAnimals_EachLayerWithItsRaiders()
    {
        var by = Animals.All.GroupBy(k => k.Realm).ToDictionary(g => g.Key, g => g.ToList());
        Assert.True(by[AnimalRealm.Caverns].Count >= 15, $"{by[AnimalRealm.Caverns].Count} cave kinds");
        Assert.True(by[AnimalRealm.Abyss].Count >= 10, $"{by[AnimalRealm.Abyss].Count} abyss kinds");
        Assert.True(by[AnimalRealm.Sky].Count >= 15, $"{by[AnimalRealm.Sky].Count} sky kinds");
        foreach (var realm in new[] { AnimalRealm.Caverns, AnimalRealm.Abyss, AnimalRealm.Sky })
        {
            var kinds = by[realm];
            Assert.Contains(kinds, k => k.IsRavager && k.Rarity != AnimalRarity.Mythic); // a raider before the mythic ones' day
            Assert.Contains(kinds, k => k.IsPredator);
            Assert.Contains(kinds, k => k.IsPrey && !k.IsRavager);
            Assert.All(kinds, k => Assert.Empty(k.Biomes));
            Assert.All(kinds, k => Assert.Equal(AnimalHabitat.Land, k.Habitat));
        }
        Assert.True(by[AnimalRealm.Sky].Count(k => k.Flies) >= 14, "the sky's are fliers");
        foreach (var id in new[] { "cave_bat", "glowmoth", "ash_vulture", "griffin", "phoenix", "roc" }) Assert.True(K(id).Flies, id);
        Assert.All(by[AnimalRealm.Surface], k => Assert.False(k.Flies));
    }

    // ---- The layers ----------------------------------------------------------------------------------------------------

    [Fact]
    public void RealmAt_TellsTheLand_TheCaverns_AndTheAbyss_AndARoofIsNotTheDeep()
    {
        var sim = Deep();
        Assert.Equal(AnimalRealm.Surface, Wildlife.RealmAt(sim, new TilePos(48, 48, Top + 1)));
        Assert.Equal(AnimalRealm.Caverns, Wildlife.RealmAt(sim, Cave(48, 48)));
        Assert.Equal(AnimalRealm.Abyss, Wildlife.RealmAt(sim, Abyss(48, 48)));
        // A shallow scrape under a few levels of rock is still the land.
        sim.World.Set(10, 10, Top, TileType.Air);
        sim.World.Set(10, 10, Top - 1, TileType.Air);
        Assert.Equal(AnimalRealm.Surface, Wildlife.RealmAt(sim, new TilePos(10, 10, Top - 1)));
    }

    [Fact]
    public void CaveAnimals_KeepUnderTheRock_OutOfTheLightOfAShaft()
    {
        var sim = Deep();
        // A shaft open to the sky over part of the cavern: under it is not the deep.
        for (int z = CaveFloor + 3; z <= Top; z++)
        for (int y = 40; y <= 48; y++)
        for (int x = 40; x <= 48; x++)
            sim.World.Set(x, y, z, TileType.Air);
        var grazers = sim.Wildlife.SpawnGroup(sim, K("capgrazer"), Cave(34, 44), 4);
        var bats = sim.Wildlife.SpawnGroup(sim, K("cave_bat"), Cave(52, 44), 5);
        Assert.Equal(4, grazers.Count);
        Assert.Equal(5, bats.Count);
        for (int i = 0; i < 4000; i++)
        {
            sim.Step();
            if (i % 10 != 0) continue;
            foreach (var a in sim.Wildlife.All)
                Assert.True(Wildlife.Underground(sim.World, a.Position), $"{a.Kind.Id} at {a.Position} by tick {sim.Tick}");
        }
    }

    // ---- Flight --------------------------------------------------------------------------------------------------------

    /// <summary>A pit six deep right across the cavern at x 30-34: a walker can't get over it.</summary>
    private static void Chasm(ColonySim sim)
    {
        for (int z = CaveFloor - 6; z < CaveFloor; z++)
        for (int y = 4; y < Size - 4; y++)
        for (int x = 30; x <= 34; x++)
            sim.World.Set(x, y, z, TileType.Air);
    }

    [Fact]
    public void AFlier_FliesOverAChasm_AWalkerCant()
    {
        var sim = Deep();
        Chasm(sim);
        var bat = sim.Wildlife.Spawn(sim, K("cave_bat"), Cave(24, 48));
        var grazer = sim.Wildlife.Spawn(sim, K("capgrazer"), Cave(24, 60));
        foreach (var (a, goal) in new[] { (bat, Cave(42, 48)), (grazer, Cave(42, 60)) })
        {
            a.Mode = AnimalMode.Wander;
            a.Goal = goal;
            a.ModeUntil = sim.Tick + 100_000;
        }
        int lowest = int.MaxValue;
        for (int i = 0; i < 1500 && bat.Position.X < 40; i++)
        {
            sim.Step();
            if (bat.Mode != AnimalMode.Wander) bat.Mode = AnimalMode.Wander;
            if (bat.Position.X is >= 30 and <= 34) lowest = Math.Min(lowest, bat.Position.Z);
        }
        Assert.True(bat.Position.X >= 40, $"the bat got over: at {bat.Position}");
        Assert.True(lowest >= CaveFloor - 1, $"over the chasm, not down it (lowest {lowest})");
        Run(sim, 600);
        Assert.True(grazer.Position.X < 30 || grazer.Position.Z < CaveFloor - 3, $"the grazer stays its side (or falls in): {grazer.Position}");
    }

    [Fact]
    public void AFlierAloft_ComesDownToRest()
    {
        var sim = Deep();
        var moth = sim.Wildlife.Spawn(sim, K("glowmoth"), new TilePos(60, 60, CaveFloor + 2));
        moth.Mode = AnimalMode.Graze;
        moth.ModeUntil = sim.Tick + 2000;
        Run(sim, 200);
        Assert.True(Navigation.Movement.IsStandable(sim.World, moth.Position), $"landed: {moth.Position}");
    }

    [Fact]
    public void AFlierKilledAloft_LeavesItsMeatOnTheGround()
    {
        var sim = Deep();
        var p = Person(sim, Cave(70, 70));
        var bat = sim.Wildlife.Spawn(sim, K("ash_vulture"), new TilePos(70, 71, CaveFloor + 2));
        sim.Wildlife.KillForTest(sim, bat, p);
        Assert.Equal(K("ash_vulture").Meat, sim.Items.UnitsOf(Industry.Catalog.Item("meat")));
        Assert.True(bat.Dead);
    }

    // ---- Coming and going ----------------------------------------------------------------------------------------------

    [Fact]
    public void PeopleInTheCaverns_DrawTheCavernsKinds_AndTheAbyss_Its()
    {
        foreach (var (realm, at) in new[] { (AnimalRealm.Caverns, Cave(48, 48)), (AnimalRealm.Abyss, Abyss(48, 48)) })
        {
            var sim = Deep();
            Person(sim, at);
            sim.Wildlife.Spawning = true;
            Run(sim, Balance.AnimalSpawnInterval * 12 + 2);
            var came = sim.Wildlife.All.Where(a => a.Kind.Realm == realm).ToList();
            Assert.NotEmpty(came);
            Assert.All(came, a => Assert.Equal(realm, Wildlife.RealmAt(sim, a.Position)));
            Assert.DoesNotContain(sim.Wildlife.All, a => a.Kind.Realm != realm && a.Kind.Realm != AnimalRealm.Surface);
            Assert.True(came.Count(a => a.Leads) <= (realm == AnimalRealm.Caverns ? Balance.CaveGroupsNear : Balance.AbyssGroupsNear));
        }
    }

    [Fact]
    public void DiggingIntoTheAbyss_RousesItsRaiders()
    {
        var sim = Deep();
        var miner = Person(sim, Abyss(48, 48));
        Assert.True(sim.Wildlife.SendRavagers(sim, K("behemoth")));
        var raider = Assert.Single(sim.Wildlife.All, a => a.Kind.Id == "behemoth");
        Assert.Equal(AnimalRealm.Abyss, Wildlife.RealmAt(sim, raider.Position));
        Assert.Equal(AnimalMode.Raid, raider.Mode);
        Assert.Contains(sim.Events, e => e.Text.Contains("abyss"));
        // Left to it, a raid of the land's would come instead now and then; with the miner down there most rolls go deep.
        int deep = 0;
        for (int day = 0; day < 20; day++)
        {
            var s = Deep();
            Person(s, Abyss(48, 48));
            Run(s, day * 7 + 1);
            if (s.Wildlife.SendRavagers(s) && s.Wildlife.All.Any(a => a.Kind.IsRavager && a.Kind.Realm == AnimalRealm.Abyss)) deep++;
        }
        Assert.InRange(deep, 6, 19);
        Assert.False(miner.Dead);
    }

    // ---- The sky -------------------------------------------------------------------------------------------------------

    [Fact]
    public void PeopleOnASkyIsland_DrawTheSkysBirds_WhichKeepToTheSky()
    {
        var settings = new GameSettings(Seed: 3, Width: 256, Depth: 256, Height: 192, Colonists: 3, Colonies: 1);
        var sim = settings.Create();
        var sky = sim.World.Sky;
        Assert.NotNull(sky);
        // Someone up on the biggest island's middle.
        TilePos? up = null;
        for (int y = 64; y < 192 && up is null; y += 2)
        for (int x = 64; x < 192 && up is null; x += 2)
        {
            int top = sky!.TopAt(x, y);
            if (top < 0 || sky.TopAt(x + 12, y) < 0 || sky.TopAt(x - 12, y) < 0 || sky.TopAt(x, y + 12) < 0 || sky.TopAt(x, y - 12) < 0) continue;
            var p = new TilePos(x, y, top + 1);
            if (Navigation.Movement.IsStandable(sim.World, p)) up = p;
        }
        Assert.NotNull(up);
        Person(sim, up!.Value, "Skywatch");
        Assert.Equal(AnimalRealm.Sky, Wildlife.RealmAt(sim, up.Value));
        sim.Wildlife.Spawning = true;
        Run(sim, Balance.AnimalSpawnInterval * 24);
        var birds = sim.Wildlife.All.Where(a => a.Kind.Realm == AnimalRealm.Sky).ToList();
        Assert.NotEmpty(birds);
        Run(sim, 1200);
        foreach (var a in sim.Wildlife.All.Where(a => a.Kind.Realm == AnimalRealm.Sky && !a.Kind.IsRavager))
            Assert.True(Wildlife.InSky(sim.World, a.Position), $"{a.Kind.Id} at {a.Position}");
        foreach (var a in sim.Wildlife.All.Where(a => a.Kind.Realm == AnimalRealm.Surface))
            Assert.False(Wildlife.InSky(sim.World, a.Position), $"{a.Kind.Id} at {a.Position}");
        // A snapshot with birds in it plays on identically.
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        for (int i = 1; i <= 600; i++)
        {
            sim.Step();
            loaded.Step();
        }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
    }
}
