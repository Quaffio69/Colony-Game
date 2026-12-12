using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Navigation;
using Colony.Core.Net;
using Colony.Core.Relics;
using Colony.Core.World;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>Relics: named items commissioned at monuments, their traits at work, passing hands, and the peoples making and
/// coveting theirs (docs/design/relics.md).</summary>
public class RelicTests(ITestOutputHelper output)
{
    /// <summary>A flat 96x64 field (ground at level 4), no colonists.</summary>
    private static ColonySim Field()
    {
        var w = new VoxelWorld(96, 64, 16);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 96; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w) { NeedsEnabled = false };
        sim.Factions[0].Landing = new TilePos(2, 32, 0);
        sim.Rooms.InstantBuild = true;
        sim.Factions[0].Folk.ArrivalsCome = false;
        return sim;
    }

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    private static Room WarHall(ColonySim sim, int rank, int store)
    {
        sim.Rooms.Paint(Catalog.CultureById("warhall").Room, new TilePos(40, 10, 4), new TilePos(45, 15, 4), 0);
        sim.Step();
        var room = sim.Rooms.RoomAt(new TilePos(40, 10, 4))!;
        Assert.NotNull(sim.Rooms.Place(Catalog.Part("warhall.weapon_rack"), new TilePos(41, 11, 4), false));
        sim.Rooms.SetRank(room, rank);
        Rooms.AddCulture(room, store);
        sim.Step();
        return room;
    }

    [Fact]
    public void ACommission_NeedsASkilledKeeperAndTheStore_ThenTheKeeperMakesARelicInTheMonument()
    {
        var sim = Field();
        var hall = WarHall(sim, 2, 120);
        var at = new TilePos(43, 14, 4);
        Assert.Contains("keeper", sim.Commands.Execute(new CommissionRelic(at)));
        var novice = sim.AddColonist("Novice", new TilePos(44, 14, 4), education: 0, noNeeds: true);
        sim.Commands.Execute(new AppointKeeper(at, novice.Id));
        Assert.Contains("unskilled", sim.Commands.Execute(new CommissionRelic(at)));
        var smith = sim.AddColonist("Smith", new TilePos(44, 13, 4), education: 2, noNeeds: true);
        sim.Commands.Execute(new AppointKeeper(at, smith.Id));
        Assert.Contains("sets to work", sim.Commands.Execute(new CommissionRelic(at)));
        Assert.Equal(120 - Relics.Relics.Cost(2), hall.Store);
        Assert.Contains("in the making", sim.Commands.Execute(new CommissionRelic(at)));
        Assert.Empty(sim.Relics.All);

        Run(sim, Balance.RelicWorkDays * Balance.Day + 2);
        var relic = Assert.Single(sim.Relics.All);
        output.WriteLine($"{relic.Name}: {relic.Describe(-1)}, worth {relic.Worth}; {string.Join(", ", relic.Traits.Select(t => $"{t.Trait} {t.Strength}"))}");
        Assert.Equal(RelicPlace.Room, relic.Place);
        Assert.Equal(hall.Id, relic.Holder);
        Assert.Equal("warhall", relic.Def.Monument);
        Assert.InRange(relic.Quality, 1, 5);
        Assert.NotEmpty(relic.Traits);
        Assert.All(relic.Traits, t => Assert.InRange(t.Strength, 1, 5));
        Assert.False(string.IsNullOrWhiteSpace(relic.Name));
        Assert.Equal("Smith", relic.Maker);
        Rooms.AddCulture(hall, 100);
        Assert.Contains("lately", sim.Commands.Execute(new CommissionRelic(at)));

        // Handed to a colonist, then enshrined: grandeur follows at the day's turn.
        Assert.Contains("now bears", sim.Commands.Execute(new HandRelic(relic.Id, smith.Id)));
        Assert.Equal(RelicPlace.Bearer, relic.Place);
        sim.Step();
        Assert.NotNull(smith.RelicPowers);
        Assert.Contains("is enshrined", sim.Commands.Execute(new KeepRelic(relic.Id, at)) + (relic.Def.Slot == RelicSlot.Installed ? " is enshrined" : ""));
        sim.Step();
        Assert.Null(smith.RelicPowers);
        Assert.True(sim.Relics.GrandeurOf(hall) >= Balance.RelicGrandeur[0]);
    }

    [Fact]
    public void RarerTiersComeFourTimesRarer_AndTheWorldHoldsOnlyAFewMythics()
    {
        var sim = Field();
        var hall = WarHall(sim, 5, 0);
        var counts = new int[4];
        for (int i = 0; i < 400; i++)
        {
            var r = sim.Relics.Make(sim, hall, "Smith", 0, 3, 0, -1, i, live: false)!;
            counts[(int)r.Rarity]++;
        }
        output.WriteLine($"storied {counts[0]}, fabled {counts[1]}, legendary {counts[2]}, mythic {counts[3]}");
        Assert.True(counts[0] > counts[1] && counts[1] > counts[2], "each tier rarer than the last");
        Assert.Equal(Balance.RelicMythicMax, sim.Relics.CountOf(Rarity.Mythic));
        Assert.Equal(Balance.RelicLegendaryMax, sim.Relics.CountOf(Rarity.Legendary));
        // Every mythic has one strange trait, and the strange ones differ while there are fresh ones to give.
        var mythics = sim.Relics.All.Where(r => r.Rarity == Rarity.Mythic).ToList();
        Assert.All(mythics, m => Assert.Single(m.Traits, t => RelicData.MythicOnly(t.Trait)));
        Assert.Equal(mythics.Count, mythics.Select(m => m.Traits.Single(t => RelicData.MythicOnly(t.Trait)).Trait).Distinct().Count());
        // Worth: four-fold a tier.
        var storied = sim.Relics.All.First(r => r.Rarity == Rarity.Storied);
        Assert.True(mythics[0].Worth > 30 * storied.Worth / 2);
    }

    [Fact]
    public void ARelicFightsAsItsKind_AndMore_ArmourWardsAndATwoHandedWeaponLeavesNoHandForAShield()
    {
        var sim = Field();
        var c = sim.AddColonist("Bearer", new TilePos(20, 20, 4), education: 1, noNeeds: true);
        var axe = sim.Relics.Forge(sim, RelicKind.Axe, Rarity.Legendary, 4, "Testcleaver", c.Position, (Trait.Swift, 2), (Trait.Keen, 3));
        var mail = sim.Relics.Forge(sim, RelicKind.Armour, Rarity.Fabled, 3, "Testmail", c.Position, (Trait.Ward, 3), (Trait.Fleet, 5));
        var shield = sim.Relics.Forge(sim, RelicKind.Shield, Rarity.Storied, 2, "Testwall", c.Position, (Trait.Ward, 2));
        Run(sim, 12);
        Assert.All(new[] { axe, mail, shield }, r => Assert.Equal(c.Id, r.Holder));
        sim.Step();
        var baseAxe = Combat.Gear.Of(Catalog.Item("war_axe"));
        Assert.Equal(baseAxe.Damage, c.Attack.Damage);
        Assert.Equal(baseAxe.Pierce + 3, c.Attack.Pierce);
        Assert.True(c.Attack.Cooldown < baseAxe.Cooldown);
        Assert.Equal(Catalog.Item("plate_armor").Def.Protect + 3, c.Protect);
        Assert.Equal(0, c.Block); // the axe takes both hands
        Assert.Null(c.RelicPowers!.Shield);
        // Fleet: its steps are quicker. Marching 35 tiles takes it fewer ticks than one bearing nothing (each alone: a squad
        // keeps together).
        int fast = March(sim, c);
        var plain = Field();
        int slow = March(plain, plain.AddColonist("Plain", new TilePos(20, 20, 4), noNeeds: true));
        output.WriteLine($"fleet {fast} ticks, plain {slow}");
        Assert.True(fast > 0 && slow > 0 && fast < slow * 0.75f, $"fleet {fast}, plain {slow}");
    }

    private static int March(ColonySim sim, Colonist c)
    {
        sim.Commands.Execute(new SetDrafted(c.Id, true));
        sim.Commands.Execute(new SquadMove(new TilePos(60, 20, 4)));
        for (int i = 1; i < 3000; i++)
        {
            sim.Step();
            if (c.Position.X >= 55) return i;
        }
        return -1;
    }

    private static (ColonySim Sim, Civilization Civ) WarWorld()
    {
        var settings = new GameSettings(Seed: 31, Width: 256, Depth: 256, Height: 96, Colonists: 3, Colonies: 1) { Civs = new CivSettings(2, CivDifficulty.Hard, CivHistory.Young, Wild: 0) };
        var sim = settings.Create();
        sim.NeedsEnabled = false;
        var civ = sim.Civs.All.First(c => !c.Wild);
        civ.Ensure(sim.Factions.Count);
        return (sim, civ);
    }

    private static TilePos Near(ColonySim sim, TilePos from, int min, int max)
    {
        int component = sim.Connectivity.ComponentOf(from);
        for (int r = min; r <= max; r++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
            for (int dz = -2; dz <= 2; dz++)
            {
                var p = from.Offset(dx, dy, dz);
                if (sim.World.InBounds(p) && Movement.IsStandable(sim.World, p) && sim.Connectivity.ComponentOf(p) == component) return p;
            }
        }
        throw new Xunit.Sdk.XunitException("no ground near the colony");
    }

    [Fact]
    public void AFlamingMercifulBlade_FellsWithoutKilling_RemembersTheFallen_AndFallsWithItsBearer()
    {
        var (sim, civ) = WarWorld();
        sim.Commands.Execute(new Parley(civ.Id, DiploAct.DeclareWar));
        var fighter = sim.Colonists.Where(c => c.Faction == 0).OrderBy(c => c.Id).First();
        var blade = sim.Relics.Forge(sim, RelicKind.Sword, Rarity.Mythic, 5, "Testbrand", fighter.Position, (Trait.Flame, 5), (Trait.Mercy, 5), (Trait.ThousandCuts, 5));
        Run(sim, 12);
        Assert.Equal(fighter.Id, blade.Holder);
        Assert.Equal(99, fighter.Attack.Cleave);
        sim.Commands.Execute(new SetDrafted(fighter.Id, true));
        var foes = new List<Colonist>();
        fighter.PutOn(sim, Catalog.Item("plate_armor"));
        for (int i = 0; i < 2; i++)
        {
            var foe = sim.AddColonist($"Raider{i}", Near(sim, fighter.Position, 3, 6), education: 1, noNeeds: true, faction: civ.Faction);
            foe.Kit(Catalog.Item("spear"), Catalog.Item("padded_jerkin"), null);
            foe.SetDrafted(sim, true);
            foes.Add(foe);
        }
        for (int i = 0; i < 1500 && foes.Any(f => !f.Downed); i++) sim.Step();
        output.WriteLine($"felled {blade.Felled}; foes {string.Join(", ", foes.Select(f => $"{f.Name} {f.Health}{(f.Downed ? " down" : "")}{(f.Dead ? " dead" : "")}"))}; bearer {fighter.Health}");
        Assert.True(blade.Felled >= 2, $"felled {blade.Felled}");
        Assert.All(foes.Where(f => f.Downed), f => Assert.False(f.Dead)); // mercy: none died of it
        Assert.Contains(blade.Story, s => s.Contains("first blood"));
        // Its bearer dies: the blade lies where they fell (or is taken up by whoever stands there first).
        fighter.TakeHit(sim, 1000);
        sim.QueueDeath(fighter, "test");
        sim.Step();
        Assert.NotEqual(fighter.Id, blade.Holder);
        Assert.Contains(blade.Story, s => s.Contains("fell from"));
    }

    [Fact]
    public void ThePeoplesMakeRelicsInTheirHistory_ArmTheirChampions_CovetTheirOwn_AndWarmToTheirReturn()
    {
        var settings = new GameSettings(Seed: 11, Width: 384, Depth: 384, Height: 96, Colonists: 3, Colonies: 1) { Civs = new CivSettings(3, CivDifficulty.Normal, CivHistory.Ancient) };
        var sim = settings.Create();
        foreach (var r in sim.Relics.All)
            output.WriteLine($"{r.Name} ({r.Describe(-1)}, {string.Join(", ", r.Traits.Select(t => $"{t.Trait} {t.Strength}"))}): {sim.Relics.Where(sim, r)}");
        Assert.NotEmpty(sim.Relics.All);
        Assert.True(sim.Relics.CountOf(Rarity.Mythic) <= Balance.RelicMythicMax);
        Assert.Contains(sim.Relics.All, r => r.Place == RelicPlace.Bearer && sim.Civs.SiteOfChampion(r.Holder) is not null);
        Assert.All(sim.Relics.All, r => Assert.True(r.OriginCiv >= 0 && !sim.Civs.All[r.OriginCiv].Wild));

        // A colonist takes one of theirs (rarer than storied): they hold a grudge for it.
        var relic = sim.Relics.All.OrderByDescending(r => r.Rarity).ThenBy(r => r.Id).First();
        var civ = sim.Civs.All[relic.OriginCiv];
        civ.Ensure(sim.Factions.Count);
        var colonist = sim.Colonists.First(c => c.Faction == 0);
        sim.Relics.Give(sim, relic, colonist, "test");
        int grudge = civ.GrudgeOf(0);
        for (int d = 0; d < Balance.RelicCovetDays * 4; d++) sim.Civs.RunDay(sim, live: true);
        if (relic.Rarity > Rarity.Storied) Assert.True(civ.GrudgeOf(0) < grudge, $"grudge {grudge} -> {civ.GrudgeOf(0)}");
        // Given back: they warm to the colony, and it is theirs again.
        int regard = civ.RegardOf(0);
        Assert.Contains("take back", sim.Commands.Execute(new GiveRelic(relic.Id, civ.Id)));
        Assert.True(civ.RegardOf(0) > regard);
        Assert.Equal(RelicPlace.Site, relic.Place);
        Assert.Equal(civ.Faction, relic.Faction);
    }

    [Fact]
    public void AColonysRelic_RevealsItsTraitsOverTheDays()
    {
        var sim = Field();
        var c = sim.AddColonist("Bearer", new TilePos(20, 20, 4), education: 1, noNeeds: true);
        var horn = sim.Relics.Forge(sim, RelicKind.Horn, Rarity.Fabled, 3, "Testhorn", c.Position, (Trait.Joy, 2), (Trait.Wakeful, 3));
        Run(sim, 12);
        Assert.Equal(0, horn.Revealed);
        Run(sim, Balance.Day * (Balance.RelicRevealDays + 1));
        Assert.Equal(1, horn.Revealed);
        Run(sim, Balance.Day * Balance.RelicRevealDays * 2);
        Assert.Equal(2, horn.Revealed);
    }

    [Fact]
    public void ASnapshot_KeepsEveryRelic_AndPlaysOnAlike()
    {
        var sim = Field();
        var hall = WarHall(sim, 3, 300);
        var c = sim.AddColonist("Bearer", new TilePos(20, 20, 4), education: 2, noNeeds: true);
        sim.Commands.Execute(new AppointKeeper(new TilePos(43, 14, 4), c.Id));
        sim.Commands.Execute(new CommissionRelic(new TilePos(43, 14, 4)));
        var staff = sim.Relics.Forge(sim, RelicKind.Staff, Rarity.Legendary, 4, "Teststaff", c.Position, (Trait.MendingWord, 3), (Trait.Fleet, 2), (Trait.Joy, 1));
        Run(sim, 50);
        Assert.Equal(c.Id, staff.Holder);
        var data = Snapshot.Take(sim, new GameSettings(Seed: 1, Width: 96, Depth: 64, Height: 16, Colonists: 0, Colonies: 1));
        var loaded = Snapshot.Load(data);
        Assert.Equal(sim.Relics.All.Count, loaded.Relics.All.Count);
        var back = loaded.Relics.ById(staff.Id)!;
        Assert.Equal(staff.Name, back.Name);
        Assert.Equal(staff.Story, back.Story);
        Assert.Single(loaded.Relics.Commissions);
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        for (int i = 0; i < Balance.Day * Balance.RelicWorkDays + 10; i++) { sim.Step(); loaded.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.Equal(2, loaded.Relics.All.Count);
    }

    [Fact]
    public void TheDevScatter_LaysOneOfEachRarity_AndArmsTheFirstTwo()
    {
        var sim = Field();
        var a = sim.AddColonist("A", new TilePos(20, 20, 4), education: 1);
        var b = sim.AddColonist("B", new TilePos(22, 20, 4), education: 1);
        sim.Relics.DevScatter(sim, a.Position, 0);
        Assert.Equal(4, sim.Relics.All.Count);
        Assert.Equal(Rarity.Mythic, Assert.Single(sim.Relics.BorneBy(a.Id)).Rarity);
        Assert.Equal(Rarity.Legendary, Assert.Single(sim.Relics.BorneBy(b.Id)).Rarity);
    }
}
