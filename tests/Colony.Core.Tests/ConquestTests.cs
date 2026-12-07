using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Navigation;
using Colony.Core.Net;
using Colony.Core.World;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>War, layer 3: sites lost and taken (a held heart changing hands, either way).</summary>
public class ConquestTests(ITestOutputHelper output)
{
    private static (GameSettings Settings, ColonySim Sim, Civilization Civ) Make(int seed)
    {
        var settings = new GameSettings(Seed: seed, Width: 256, Depth: 256, Height: 96, Colonists: 3, Colonies: 1)
            { Civs = new CivSettings(2, CivDifficulty.Hard, CivHistory.Young, Wild: 0) };
        var sim = settings.Create();
        sim.NeedsEnabled = false;
        var civ = sim.Civs.All.First(c => !c.Wild);
        civ.Ensure(sim.Factions.Count);
        return (settings, sim, civ);
    }

    /// <summary>Soldiers of the colony's (plate, war axes) standing in a room, drafted, holding its middle.</summary>
    private static void Garrison(ColonySim sim, Room room, int count)
    {
        var floor = room.Cells.Where(c => Movement.IsStandable(sim.World, c) && sim.Rooms.PartAt(c) == null).OrderBy(c => (c.Z, c.Y, c.X)).ToList();
        for (int k = 0; k < count; k++)
        {
            var c = sim.AddColonist($"Soldier {k}", floor[k * 3 % floor.Count], education: 1);
            c.PutOn(sim, Catalog.Item("war_axe"));
            c.PutOn(sim, Catalog.Item("plate_armor"));
            sim.Commands.Execute(new SetDrafted(c.Id, true));
        }
        sim.Commands.Execute(new SquadMove(floor[floor.Count / 2]));
    }

    /// <summary>Plays until a site of a people is held long enough to change hands, its defenders put down as they come.</summary>
    private static void HoldUntilTaken(ColonySim sim, Civilization civ, CivSite site, long ticks)
    {
        long limit = sim.Tick + ticks;
        while (civ.Sites.Contains(site) && sim.Tick < limit)
        {
            if (sim.Tick % 100 == 0)
                foreach (int id in site.Champions.Concat(site.Levies).ToList())
                    if (CivRules.ChampionOf(sim, id) is { Dead: false } d) sim.QueueDeath(d, "test");
            sim.Step();
        }
    }

    [Fact]
    public void ASiteHeldHalfADay_IsTaken_WithItsHallsAndTheFolkWhoStay()
    {
        var (settings, sim, civ) = Make(42);
        sim.Commands.Execute(new Parley(civ.Id, DiploAct.DeclareWar));
        var war = sim.Civs.Wars.Between(civ.Id, 0)!;
        var site = civ.Sites.OrderByDescending(s => s.Folk(sim)).First();
        var heart = site.Heart(sim)!;
        var halls = site.Halls(sim);
        int folk = site.Folk(sim), sites = civ.Sites.Count, champions = civ.Sites.Where(s => s != site).Sum(s => s.Champions.Count);
        site.Stock![Catalog.Item("bread").Index] = 40;
        output.WriteLine($"{site.Name}: {folk} folk in {halls.Count} halls; {sites} sites");
        Garrison(sim, heart, 4);
        HoldUntilTaken(sim, civ, site, 3L * Balance.TakeHoldTicks);
        Assert.DoesNotContain(site, civ.Sites);
        output.WriteLine($"taken at tick {sim.Tick}: the colony houses {sim.Factions[0].Folk.Housed}");
        Assert.Equal(0, heart.Faction);
        Assert.True(heart.Won);
        Assert.All(halls, h => Assert.Equal(0, h.Faction));
        int housed = sim.Factions[0].Folk.Housed;
        Assert.InRange(housed, 1, folk);
        Assert.True(housed >= folk * (1 - Balance.TakeFolk) - halls.Count - folk * Balance.SackFolk, $"{housed} of {folk} stayed");
        Assert.Equal(1, war.SitesTaken);
        Assert.Equal(1, war.Sacks); // sacked on the way
        Assert.Equal(0, site.Stock[Catalog.Item("bread").Index]); // the rest strewn
        Assert.False(sim.Civs.Claimed(site.Center.X, site.Center.Y, roadsToo: true));
        Assert.Same(heart, sim.Factions[0].Folk.Heart?.Room); // the colony had none of its own
        Assert.DoesNotContain(sim.Colonists, c => c.Faction == civ.Faction && c.IsLevy);
        if (sites == 1) Assert.True(civ.Gone && sim.Civs.Wars.Between(civ.Id, 0) is null, "a people with no site left fights on");
        else Assert.True(civ.Sites.Sum(s => s.Champions.Count) >= champions);
        // The halls are the colony's to run, and a snapshot plays on identically.
        Assert.DoesNotContain("belongs to another", sim.Commands.Execute(new SetLevy(halls[0].Cells.First(), 1)));
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        for (int i = 0; i < 200; i++) { sim.Step(); loaded.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.True(loaded.Rooms.ById(heart.Id)!.Won);
    }

    /// <summary>A built monument for the colony on level ground near its first colonist: its heart.</summary>
    private static Room Heart(ColonySim sim)
    {
        var from = sim.Colonists.First(c => c.Faction == 0).Position;
        int component = sim.Connectivity.ComponentOf(from);
        var w = sim.World;
        sim.Rooms.InstantBuild = true;
        for (int r = 4; r < 40; r++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
            int x0 = from.X + dx, y0 = from.Y + dy;
            if (x0 < 2 || y0 < 2 || x0 + 6 >= w.Width - 2 || y0 + 6 >= w.Depth - 2) continue;
            int top = w.SurfaceLevel(x0, y0);
            bool flat = true;
            for (int y = y0; y <= y0 + 5 && flat; y++)
            for (int x = x0; x <= x0 + 5 && flat; x++)
                flat = w.SurfaceLevel(x, y) == top && Movement.IsStandable(w, new TilePos(x, y, top + 1)) && sim.Rooms.RoomAt(new TilePos(x, y, top + 1)) is null && !sim.Items.TryGet(new TilePos(x, y, top + 1), out _);
            if (!flat || sim.Connectivity.ComponentOf(new TilePos(x0, y0, top + 1)) != component) continue;
            var a = new TilePos(x0, y0, top + 1);
            if (sim.Rooms.Paint(Catalog.CultureById("guildhall").Room, a, new TilePos(x0 + 5, y0 + 5, top + 1)) <= 0) continue;
            var room = sim.Rooms.RoomAt(a)!;
            Assert.NotNull(sim.Rooms.Place(Catalog.Part("guildhall.master_bench"), new TilePos(x0 + 2, y0 + 2, top + 1), false));
            sim.Step();
            return room;
        }
        throw new Xunit.Sdk.XunitException("no level ground for a monument");
    }

    /// <summary>A host sent against the colony's heart, played until it has gone home.</summary>
    private (Room Room, WarBand Band, War War) HostTakes(ColonySim sim, Civilization civ)
    {
        var room = Heart(sim);
        Rooms.AddCulture(room, 100);
        var band = sim.Civs.Wars.DevRaid(sim, civ.Id, 0)!;
        band.Siege = true; // whatever its site's rank
        var war = sim.Civs.Wars.Between(civ.Id, 0)!;
        long limit = sim.Tick + 40000;
        while (sim.Civs.Wars.Bands.Count > 0 && sim.Tick < limit) sim.Step();
        output.WriteLine($"host of {band.Strength}: sacked={band.Sacked}, hold {band.Hold}; heart now {sim.Factions[room.Faction].Name}'s; home by {sim.Tick}");
        return (room, band, war);
    }

    [Fact]
    public void AHost_HoldingTheColonysHeart_TakesIt_AndPeaceGivesItBack()
    {
        var (settings, sim, civ) = Make(43);
        var (room, band, war) = HostTakes(sim, civ);
        Assert.True(band.Sacked);
        Assert.Equal(civ.Faction, room.Faction);
        Assert.Equal(1, war.HeartsTaken);
        var outpost = civ.Sites.Single(s => s.Outpost);
        Assert.Equal(0, outpost.TakenFrom);
        Assert.Same(room, outpost.Heart(sim));
        Assert.Null(sim.Factions[0].Folk.Heart); // the colony has no other
        Assert.False(civ.Gone);
        // It never grows; a snapshot keeps it.
        int rooms = outpost.Rooms(sim).Count;
        for (int i = 0; i < Balance.Day; i++) sim.Step();
        Assert.Equal(rooms, outpost.Rooms(sim).Count);
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.Contains(loaded.Civs.All[civ.Id].Sites, s => s.TakenFrom == 0);
        // Peace: they give it back.
        sim.Civs.Wars.MakePeace(sim, civ, war, "peace");
        Assert.Equal(0, room.Faction);
        Assert.False(room.Won);
        Assert.DoesNotContain(civ.Sites, s => s.Outpost);
        sim.Step(); // (the colony's heart is worked out on its tick)
        Assert.Same(room, sim.Factions[0].Folk.Heart?.Room);
        Assert.DoesNotContain(sim.Colonists, c => c.Faction == civ.Faction && sim.Rooms.RoomAt(c.Position) == room);
    }

    [Fact]
    public void AHeartTaken_IsTakenBack_ByHoldingIt()
    {
        var (_, sim, civ) = Make(43);
        var (room, _, war) = HostTakes(sim, civ);
        var outpost = civ.Sites.Single(s => s.Outpost);
        Garrison(sim, room, 4);
        HoldUntilTaken(sim, civ, outpost, 3L * Balance.TakeHoldTicks);
        Assert.DoesNotContain(outpost, civ.Sites);
        Assert.Equal(0, room.Faction);
        Assert.False(room.Won); // its own again
        Assert.Equal(0, war.SitesTaken); // not one of theirs
        sim.Step(); // (the colony's heart is worked out on its tick)
        Assert.Same(room, sim.Factions[0].Folk.Heart?.Room);
    }
}
