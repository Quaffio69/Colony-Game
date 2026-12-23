using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Combat;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Navigation;
using Colony.Core.Nature;
using Colony.Core.Net;
using Colony.Core.World;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>Fighters spread round a foe in close combat (Combat.Melee): a cell each, flanking, waiting behind with no room.</summary>
public class MeleeTests(ITestOutputHelper output)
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

    private static Colonist Person(ColonySim sim, TilePos at, string name = "Urist")
    {
        var c = sim.AddColonist(name, at, noNeeds: true);
        foreach (Work w in Enum.GetValues<Work>()) c.SetPriority(w, 0);
        return c;
    }

    /// <summary>Fighters standing still within reach of a spot (striking from there), by cell.</summary>
    private static List<TilePos> Striking(IEnumerable<Colonist> fighters, TilePos foe) =>
        fighters.Where(c => c.Task == ColonistTask.Fight && !c.Downed && c.NextStep is null && (c.MeleeSpot is null || c.MeleeSpot == c.Position) && Gear.InReach(c.Position, foe, c.Attack.Reach)).Select(c => c.Position).ToList();

    [Fact]
    public void ASquadOnOneBeast_SpreadsRoundIt_OneToATile_AndTheRestWaitBehind()
    {
        var sim = Flat();
        var beast = sim.Wildlife.Spawn(sim, Animals.ById("brown_bear"), At(50, 50));
        beast.Health = beast.Kind.MaxHealth * 100; // (it outlasts the test)
        var squad = new List<Colonist>();
        for (int i = 0; i < 12; i++)
        {
            var c = Person(sim, At(30 + i % 4, 40 + i / 4), $"Dwarf {i}");
            c.PutOn(sim, Catalog.Item("sword"));
            c.PutOn(sim, Catalog.Item("plate_armor"));
            c.Health = 100_000; // (they outlast it too)
            squad.Add(c);
        }
        sim.Commands.Execute(new SetDrafted(-1, true));
        sim.Commands.Execute(new HuntAnimal(beast.Id));
        int most = 0, shared = 0, waited = 0;
        for (int i = 0; i < 1500; i++)
        {
            sim.Step();
            var at = Striking(squad, beast.Position);
            if (beast.NextStep is not null) continue; // (the bear on the move: they follow it round)
            most = Math.Max(most, at.Distinct().Count());
            if (at.Count != at.Distinct().Count()) shared++;
            if (squad.Any(c => c.WaitingForRoom)) waited++;
        }
        output.WriteLine($"most round it at once {most}, ticks two struck from one tile {shared}, ticks some waited {waited}");
        Assert.True(most >= 6, $"at most {most} struck at once: they didn't spread round it");
        Assert.True(most <= 8); // a sword reaches the eight cells round it
        Assert.True(shared == 0, $"two struck from one tile on {shared} ticks");
        Assert.True(waited > 0, "with twelve on one bear nobody waited behind");
    }

    [Fact]
    public void Spears_StrikeOverTheFrontRank()
    {
        var sim = Flat();
        var beast = sim.Wildlife.Spawn(sim, Animals.ById("brown_bear"), At(50, 50));
        beast.Health = beast.Kind.MaxHealth * 100;
        var squad = new List<Colonist>();
        for (int i = 0; i < 4; i++)
        {
            var c = Person(sim, At(30 + i, 40), $"Spear {i}");
            c.PutOn(sim, Catalog.Item("spear"));
            c.Health = 100_000;
            squad.Add(c);
        }
        sim.Commands.Execute(new SetDrafted(-1, true));
        sim.Commands.Execute(new HuntAnimal(beast.Id));
        int far = 0;
        for (int i = 0; i < 800; i++)
        {
            sim.Step();
            far = Math.Max(far, squad.Count(c => c.Task == ColonistTask.Fight && c.NextStep is null && Math.Max(Math.Abs(c.Position.X - beast.Position.X), Math.Abs(c.Position.Y - beast.Position.Y)) == 2));
        }
        Assert.True(far >= 2, $"only {far} spears struck from two tiles off");
    }

    [Fact]
    public void APack_SpreadsRoundWhatItAttacks()
    {
        var sim = Flat(128);
        var victim = Person(sim, At(64, 64), "Bait");
        victim.Health = 1_000_000;
        var pack = sim.Wildlife.SpawnGroup(sim, Animals.ById("dire_wolf"), At(64, 72), 5);
        Assert.True(pack.Count >= 4);
        foreach (var w in pack)
        {
            w.Health = w.Kind.MaxHealth * 100;
            (w.Mode, w.RaidFaction, w.Home, w.Goal, w.ModeUntil) = (AnimalMode.Raid, 0, victim.Position, victim.Position, Balance.RavagerTicks); // (on the colony's scent)
        }
        int most = 0, shared = 0;
        for (int i = 0; i < 2000; i++)
        {
            sim.Step();
            var at = pack.Where(w => !w.Dead && w.Mode == AnimalMode.Fight && w.NextStep is null && (w.Slot is null || w.Slot == w.Position) && Gear.InReach(w.Position, victim.Position, w.Kind.Attack.Reach)).Select(w => w.Position).ToList();
            if (victim.NextStep is not null) continue;
            most = Math.Max(most, at.Distinct().Count());
            if (at.Count != at.Distinct().Count()) shared++;
        }
        output.WriteLine($"most wolves round it {most}, ticks two on one tile {shared}");
        Assert.True(most >= 3, $"at most {most} wolves at once");
        Assert.True(shared == 0, $"two wolves on one tile {shared} ticks");
    }

    /// <summary>A generated world at war: the colony's drafted fall on a champion and stand round it, one to a tile.</summary>
    [Fact]
    public void AtWar_ASquadOnAChampion_SpreadsRoundIt()
    {
        var settings = new GameSettings(Seed: 31, Width: 256, Depth: 256, Height: 96, Colonists: 6, Colonies: 1) { Civs = new CivSettings(2, CivDifficulty.Hard, CivHistory.Young, Wild: 0) };
        var sim = settings.Create();
        sim.NeedsEnabled = false;
        var civ = sim.Civs.All.First(c => !c.Wild);
        civ.Ensure(sim.Factions.Count);
        sim.Commands.Execute(new Parley(civ.Id, DiploAct.DeclareWar));
        var mine = sim.Colonists.Where(c => c.Faction == 0 && !c.IsChild).OrderBy(c => c.Id).ToList();
        foreach (var c in mine) { c.PutOn(sim, Catalog.Item("sword")); c.Health = 100_000; }
        sim.Commands.Execute(new SetDrafted(-1, true));
        int component = sim.Connectivity.ComponentOf(mine[0].Position);
        TilePos? spot = null;
        for (int r = 6; r < 14 && spot is null; r++)
        for (int dz = -2; dz <= 2 && spot is null; dz++)
        {
            var p = mine[0].Position.Offset(r, 0, dz);
            if (sim.World.InBounds(p) && Movement.IsStandable(sim.World, p) && sim.Connectivity.ComponentOf(p) == component) spot = p;
        }
        Assert.NotNull(spot);
        var foe = sim.AddColonist("Champion", spot!.Value, education: 1, noNeeds: true, faction: civ.Faction);
        foe.Kit(null, Catalog.Item("plate_armor"), Catalog.Item("iron_shield"));
        foe.SetDrafted(sim, true);
        foe.Health = 1_000_000;
        int most = 0, shared = 0;
        for (int i = 0; i < 1200; i++)
        {
            sim.Step();
            if (foe.NextStep is not null) continue;
            var at = Striking(mine, foe.Position);
            most = Math.Max(most, at.Distinct().Count());
            if (at.Count != at.Distinct().Count()) shared++;
        }
        output.WriteLine($"{mine.Count} on the champion: most round it {most}, ticks two on one tile {shared}");
        Assert.True(most >= Math.Min(4, mine.Count), $"at most {most} round the champion");
        Assert.True(shared == 0, $"two struck from one tile on {shared} ticks");
    }

    [Fact]
    public void ASnapshotMidMelee_PlaysOnIdentically()
    {
        var sim = Flat(64);
        sim.Factions[0].Landing = At(4, 4);
        var beast = sim.Wildlife.Spawn(sim, Animals.ById("brown_bear"), At(40, 40));
        beast.Health = beast.Kind.MaxHealth * 100;
        for (int i = 0; i < 8; i++)
        {
            var c = Person(sim, At(30 + i % 4, 34 + i / 4), $"Dwarf {i}");
            c.PutOn(sim, Catalog.Item(i % 2 == 0 ? "sword" : "spear"));
            c.Health = 100_000;
        }
        sim.Commands.Execute(new SetDrafted(-1, true));
        sim.Commands.Execute(new HuntAnimal(beast.Id));
        for (int i = 0; i < 200; i++) sim.Step();
        var settings = new GameSettings(Seed: 1, Width: 64, Depth: 64, Height: 12, Colonists: 0, Colonies: 1);
        var copy = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(copy));
        for (int i = 1; i <= 400; i++)
        {
            sim.Step();
            copy.Step();
            if (i % 50 == 0) Assert.True(StateHash.Compute(sim) == StateHash.Compute(copy), $"apart at tick {sim.Tick}");
        }
    }
}
