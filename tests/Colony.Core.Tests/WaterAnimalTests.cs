using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Nature;
using Colony.Core.Net;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>The water's animals (docs/design/wildlife.md, Water animals): aquatic kinds keep to the water and flop for it
/// when stranded, semiaquatic ones run for it, and hunters only take what they can reach.</summary>
public class WaterAnimalTests
{
    private static ColonySim Flat(int size = 96)
    {
        var w = new VoxelWorld(size, size, 12);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w) { NeedsEnabled = false };
    }

    private static TilePos At(int x, int y) => new(x, y, 4);
    private static AnimalKind K(string id) => Animals.ById(id);

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    private static bool RunUntil(ColonySim sim, int ticks, Func<bool> done)
    {
        for (int i = 0; i < ticks; i++)
        {
            sim.Step();
            if (done()) return true;
        }
        return false;
    }

    private static Colonist Person(ColonySim sim, TilePos at, string name = "Urist")
    {
        var c = sim.AddColonist(name, at, noNeeds: true);
        foreach (Work w in Enum.GetValues<Work>()) c.SetPriority(w, 0);
        return c;
    }

    /// <summary>Digs a pond <paramref name="deep"/> levels deep (x, y inclusive; its floor at z 4 - deep) and fills it.</summary>
    private static void Pond(ColonySim sim, int x0, int x1, int y0, int y1, int deep = 2)
    {
        for (int z = 4 - deep; z <= 3; z++)
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
            sim.World.Set(x, y, z, TileType.Air);
        sim.Step();
        for (int z = 4 - deep; z <= 3; z++)
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
            sim.Water.Add(new TilePos(x, y, z), Fluids.Water.Full);
        sim.Step();
        Assert.True(Depth(sim, Floor((x0 + x1) / 2, (y0 + y1) / 2, deep)) >= deep - 0.05f);
    }

    /// <summary>A pond's floor cell.</summary>
    private static TilePos Floor(int x, int y, int deep = 2) => new(x, y, 4 - deep);
    private static float Depth(ColonySim sim, TilePos p) => sim.Water.DepthAt(p).Depth;

    // ---- The catalogue -------------------------------------------------------------------------------------------------

    [Fact]
    public void Catalogue_HasWaterAnimals_AquaticAndSemiaquatic_AndANarwhal()
    {
        var aquatic = Animals.All.Where(k => k.IsAquatic).ToList();
        var semi = Animals.All.Where(k => k.Habitat == AnimalHabitat.Semiaquatic).ToList();
        Assert.True(aquatic.Count >= 20, $"{aquatic.Count} aquatic kinds");
        Assert.True(semi.Count >= 12, $"{semi.Count} semiaquatic kinds");
        foreach (var id in new[] { "narwhal", "orca", "great_shark", "trout", "piranha", "sea_serpent" }) Assert.True(K(id).IsAquatic, id);
        foreach (var id in new[] { "otter", "crocodile", "hippopotamus", "platypus", "capybara", "polar_bear" }) Assert.Equal(AnimalHabitat.Semiaquatic, K(id).Habitat);
        foreach (var k in aquatic)
        {
            Assert.All(k.Biomes, b => Assert.True(b is Biome.Sea or Biome.Lake or Biome.River, $"{k.Id} in {b}"));
            Assert.True(k.Depth >= Balance.SwimDepthSmall, k.Id);
            Assert.False(k.IsRavager, k.Id);
        }
        foreach (var k in semi) Assert.True(k.Water, k.Id); // they live by the water
        // Every behaviour lives in the water too, and the sea's mythic beasts are there.
        foreach (var b in Enum.GetValues<AnimalBehaviour>().Where(b => b != AnimalBehaviour.Ravager))
            Assert.Contains(aquatic.Concat(semi), k => k.Behaviour == b);
        Assert.Contains(aquatic, k => k.Rarity == AnimalRarity.Mythic);
        Assert.True(K("humpback_whale").Depth > K("trout").Depth);
    }

    // ---- Aquatic animals keep to the water ----------------------------------------------------------------------------

    [Fact]
    public void Fish_SwimAboutTheirWater_AndNeverLeaveIt()
    {
        var sim = Flat();
        Pond(sim, 30, 50, 30, 50);
        var trout = sim.Wildlife.SpawnGroup(sim, K("trout"), Floor(40, 40), 4);
        Assert.Equal(4, trout.Count);
        var seen = new HashSet<TilePos>();
        for (int i = 0; i < 3000; i++)
        {
            sim.Step();
            foreach (var t in trout)
            {
                Assert.True(Depth(sim, t.Position) >= t.Kind.Depth, $"a trout at {t.Position} in {Depth(sim, t.Position):0.##}");
                seen.Add(t.Position);
            }
        }
        Assert.All(trout, t => Assert.False(t.Dead));
        Assert.True(seen.Count > 20, $"the shoal kept to {seen.Count} cells"); // they swim about
    }

    [Fact]
    public void AStrandedFish_FlopsSlowlyBackToTheWater_AndLives()
    {
        var sim = Flat();
        Pond(sim, 40, 60, 30, 60);
        var fish = sim.Wildlife.Spawn(sim, K("trout"), At(33, 45)); // seven tiles up the bank
        Run(sim, 16);
        Assert.Equal(AnimalMode.Stranded, fish.Mode);
        // Slowly: a trout swims a tile in 4 ticks; on land it takes many times that.
        Run(sim, 80);
        Assert.InRange(Math.Abs(fish.Position.X - 33), 0, 2);
        Assert.True(RunUntil(sim, Balance.StrandTicks, () => fish.Mode != AnimalMode.Stranded), $"still stranded at {fish.Position}");
        Assert.False(fish.Dead);
        Assert.True(Depth(sim, fish.Position) >= fish.Kind.Depth);
        Assert.True(fish.Health < fish.Kind.MaxHealth, "the dry ground cost it nothing");
    }

    [Fact]
    public void AFishFarFromWater_DiesOfIt_InTime_AndLeavesItsMeat()
    {
        var sim = Flat();
        var fish = sim.Wildlife.Spawn(sim, K("pike"), At(48, 48));
        Run(sim, Balance.StrandTicks / 2);
        Assert.False(fish.Dead, "it died too soon");
        Assert.Equal(AnimalMode.Stranded, fish.Mode);
        Assert.True(RunUntil(sim, Balance.StrandTicks, () => fish.Dead));
        Assert.True(sim.Items.UnitsOf(Catalog.Item("meat")) > 0);
    }

    [Fact]
    public void Wolves_CannotTakeFishInTheWater_ButTakeAStrandedOne()
    {
        var sim = Flat();
        Pond(sim, 30, 50, 30, 50);
        var trout = sim.Wildlife.SpawnGroup(sim, K("trout"), Floor(32, 40), 3);
        var wolf = sim.Wildlife.Spawn(sim, K("grey_wolf"), At(26, 40));
        wolf.LastMeal = -Balance.Day;
        Run(sim, 800);
        Assert.NotEqual(AnimalMode.Hunt, wolf.Mode);
        Assert.All(trout, t => Assert.False(t.Dead));
        // A fish flopping on the bank is fair game.
        var stranded = sim.Wildlife.Spawn(sim, K("trout"), At(wolf.Position.X - 3, wolf.Position.Y));
        Assert.True(RunUntil(sim, 600, () => stranded.Dead), $"the wolf is {wolf.Mode}");
    }

    [Fact]
    public void Pike_HuntSmallFish_InTheWater_AndStayInIt()
    {
        var sim = Flat();
        Pond(sim, 20, 70, 20, 70);
        var pike = sim.Wildlife.Spawn(sim, K("pike"), Floor(30, 45));
        pike.LastMeal = -Balance.Day;
        var trout = sim.Wildlife.Spawn(sim, K("trout"), Floor(42, 45));
        bool hunted = false;
        for (int i = 0; i < 2000 && !trout.Dead; i++)
        {
            sim.Step();
            hunted |= pike.Mode == AnimalMode.Hunt;
            Assert.True(Depth(sim, pike.Position) >= pike.Kind.Depth, $"the pike left the water at {pike.Position}");
        }
        Assert.True(hunted);
        Assert.True(trout.Dead || pike.Mode is AnimalMode.Rest or AnimalMode.Graze, "the hunt never ended");
    }

    [Fact]
    public void Piranhas_BiteAWader_ButNotSomeoneOnTheBank()
    {
        var sim = Flat();
        Pond(sim, 30, 50, 30, 50, deep: 1);
        var shoal = sim.Wildlife.SpawnGroup(sim, K("piranha"), Floor(32, 40, 1), 6);
        var onBank = Person(sim, At(29, 40), "Dry");
        Run(sim, 400);
        Assert.Equal(Colonist.MaxHealth, onBank.Health);
        // Someone wading in is another matter.
        var wader = Person(sim, Floor(33, 40, 1), "Wet");
        int before = wader.Health;
        Assert.True(RunUntil(sim, 600, () => wader.Health < before), "the shoal never bit the wader");
        Assert.All(shoal, p => Assert.True(Depth(sim, p.Position) >= p.Kind.Depth, $"a piranha left the water at {p.Position}"));
    }

    // ---- Semiaquatic: the water is their refuge -----------------------------------------------------------------------

    [Fact]
    public void Otters_RunForTheWater_WhenFrightened()
    {
        var sim = Flat();
        Pond(sim, 30, 50, 20, 70);
        var otter = sim.Wildlife.Spawn(sim, K("otter"), At(55, 45)); // on the bank, the water between it and nothing
        Run(sim, 20);
        Person(sim, At(64, 45));
        Assert.True(RunUntil(sim, 400, () => Depth(sim, otter.Position) >= 1f), $"the otter is at {otter.Position} ({otter.Mode})");
    }

    [Fact]
    public void Crocodiles_TakeGrazersFromTheWatersEdge()
    {
        var sim = Flat();
        Pond(sim, 20, 40, 20, 70, deep: 1); // (banks it can climb out over)
        var croc = sim.Wildlife.Spawn(sim, K("crocodile"), Floor(38, 45, 1));
        croc.LastMeal = -Balance.Day;
        var deer = sim.Wildlife.Spawn(sim, K("antelope"), At(44, 45));
        Assert.True(RunUntil(sim, 2400, () => deer.Dead), $"the crocodile is {croc.Mode} at {croc.Position}, the antelope {deer.Mode} at {deer.Position}");
        Assert.True(croc.Mode == AnimalMode.Feed);
    }

    // ---- Spawning ------------------------------------------------------------------------------------------------------

    [Fact]
    public void AGeneratedWorld_WithWater_HasFishInIt_OfItsWaters()
    {
        // A world whose colony lands near water (the seed is picked for it: a lake or a sea within the round).
        ColonySim? sim = null;
        GameSettings? settings = null;
        foreach (int seed in new[] { 3, 5, 7, 9, 11, 13, 17, 19 })
        {
            settings = new GameSettings(Seed: seed, Width: 256, Depth: 256, Height: 96, Colonists: 5, Colonies: 1);
            var s = settings.Create();
            Run(s, 2);
            if (s.Wildlife.All.Any(a => a.Kind.IsAquatic)) { sim = s; break; }
        }
        Assert.NotNull(sim);
        Run(sim!, Balance.Day / 2);
        var fish = sim!.Wildlife.All.Where(a => a.Kind.IsAquatic).ToList();
        Assert.NotEmpty(fish);
        foreach (var a in fish)
        {
            Assert.True(a.Mode == AnimalMode.Stranded || Depth(sim, a.Position) >= a.Kind.Depth, $"{a.Kind.Id} at {a.Position}");
            Assert.Contains(Wildlife.BiomeAt(sim, a.Home.X, a.Home.Y), a.Kind.Biomes);
        }
        Assert.True(fish.Count(a => a.Leads) <= Balance.AquaGroupsNear * 2);
        // A snapshot of a world with fish in it plays on identically.
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings!));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        for (int i = 1; i <= 1200; i++)
        {
            sim.Step();
            loaded.Step();
            if (i % 300 == 0) Assert.True(StateHash.Compute(sim) == StateHash.Compute(loaded), $"diverged by tick {sim.Tick}");
        }
    }
}
