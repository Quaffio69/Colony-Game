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

/// <summary>War, layer 2: folk levies (the colony's and the peoples'), and sieges (sacking a site, a host sacking the colony's heart).</summary>
public class SiegeTests(ITestOutputHelper output)
{
    // ---- The colony's levy (a flat field with a hall) ----------------------------------------------------------------

    private static (ColonySim Sim, FolkDistrict Hall) Field(int folk = 40)
    {
        var w = new VoxelWorld(64, 64, 16);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w);
        sim.Factions[0].Landing = new TilePos(2, 32, 0);
        sim.Factions[0].Folk.ArrivalsCome = false;
        sim.NeedsEnabled = false;
        sim.Rooms.Paint(Catalog.Hall, new TilePos(30, 27, 4), new TilePos(39, 36, 4));
        sim.Step();
        var d = sim.Factions[0].Folk.DistrictOf(sim.Rooms.RoomAt(new TilePos(30, 27, 4))!)!;
        d.Units = folk * Folk.Unit;
        d.PorterSetting = 0;
        return (sim, d);
    }

    private static List<Colonist> Levies(ColonySim sim) => sim.Colonists.Where(c => c.IsLevy && c.Faction == 0).ToList();

    [Fact]
    public void CallingTheLevy_BringsFolkOutUnderArms_TheyFetchGear_AndGoHomeWhenStoodDown()
    {
        var (sim, hall) = Field(40);
        sim.Items.Drop(new TilePos(20, 20, 4), Catalog.Item("spear"), 10); // spears lying about
        Assert.Contains("5 folk take up arms", sim.Commands.Execute(new CallLevy(true)));
        for (int i = 0; i < 400; i++) sim.Step();
        var levies = Levies(sim);
        Assert.Equal(5, levies.Count);
        Assert.Equal(5, hall.LeviesOut);
        Assert.All(levies, l => Assert.True(l.Drafted && l.NoNeeds && l.Health <= Balance.LevyHealth && l.LevyOf == hall.Room.Id));
        Assert.Contains(levies, l => l.Weapon is not null); // they went for the spears
        Assert.Equal(40, hall.Count); // still counted in their hall
        // They muster at ease at their hall (under arms, but out of the squad): a squad move leaves them be.
        Assert.All(levies, l => Assert.True(l.AtEase && !l.InSquad && l.Rally is { } r && sim.Rooms.RoomAt(r) == hall.Room));
        sim.Commands.Execute(new SquadMove(new TilePos(10, 10, 4)));
        Assert.All(Levies(sim), l => Assert.True(l.Rally is { } r && sim.Rooms.RoomAt(r) == hall.Room));
        // Drafted (one by hand, or all with everyone), they join the squad, and a squad move takes them along.
        Assert.Contains("joins the squad", sim.Commands.Execute(new SetDrafted(levies[0].Id, true)));
        Assert.True(levies[0].InSquad);
        sim.Commands.Execute(new SetDrafted(-1, true));
        Assert.All(Levies(sim), l => Assert.True(l.InSquad && l.Drafted));
        sim.Commands.Execute(new SquadMove(new TilePos(10, 10, 4)));
        Assert.All(Levies(sim), l => Assert.True(l.Rally is { } r && Math.Max(Math.Abs(r.X - 10), Math.Abs(r.Y - 10)) <= 4));
        // Stood down, they go back to their hall at ease (still under arms: a levy goes home only when its hall stands it down).
        sim.Commands.Execute(new SetDrafted(-1, false));
        Assert.All(Levies(sim), l => Assert.True(l.AtEase && l.Drafted && l.Rally is { } r && sim.Rooms.RoomAt(r) == hall.Room));
        for (int i = 0; i < 300; i++) sim.Step();
        Assert.Equal(5, Levies(sim).Count);
        // Lowered: the hall stands some down (their gear is left where they stand).
        sim.Commands.Execute(new SetLevy(new TilePos(31, 28, 4), 2));
        for (int i = 0; i < 2 * Balance.PorterRoundTicks; i++) sim.Step();
        Assert.Equal(2, Levies(sim).Count);
        sim.Commands.Execute(new CallLevy(false));
        for (int i = 0; i < 2 * Balance.PorterRoundTicks; i++) sim.Step();
        Assert.Empty(Levies(sim));
        Assert.Equal(40, hall.Count);
        Assert.Equal(10, sim.Items.Totals()[Catalog.Item("spear").Index]); // no spear lost
    }

    [Fact]
    public void ALevyWhoDies_IsAFolkLostToItsHall_AndAnotherStepsOut()
    {
        var (sim, hall) = Field(40);
        sim.Commands.Execute(new SetLevy(new TilePos(31, 28, 4), 3));
        for (int i = 0; i < Balance.PorterRoundTicks; i++) sim.Step();
        var levy = Levies(sim).First();
        sim.QueueDeath(levy, "test");
        sim.Step();
        Assert.Equal(39, hall.Count);
        for (int i = 0; i < Balance.PorterRoundTicks; i++) sim.Step();
        Assert.Equal(3, Levies(sim).Count);
    }

    [Fact]
    public void Snapshot_KeepsTheLevy()
    {
        var (sim, hall) = Field(40);
        var settings = new GameSettings(Seed: 1, Width: 64, Depth: 64, Height: 16, Colonists: 0, Colonies: 1);
        sim.Commands.Execute(new CallLevy(true));
        for (int i = 0; i < 2 * Balance.PorterRoundTicks; i++) sim.Step();
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(5, loaded.Colonists.Count(c => c.IsLevy));
        Assert.Equal(5, loaded.Factions[0].Folk.Districts[0].LevySetting);
    }

    // ---- The peoples' levies and sieges (a generated world with two peoples) ---------------------------------------

    private static GameSettings World(int seed) =>
        new(Seed: seed, Width: 256, Depth: 256, Height: 96, Colonists: 3, Colonies: 1) { Civs = new CivSettings(2, CivDifficulty.Hard, CivHistory.Young, Wild: 0) };

    private static (GameSettings Settings, ColonySim Sim, Civilization Civ) Make(int seed)
    {
        var settings = World(seed);
        var sim = settings.Create();
        sim.NeedsEnabled = false;
        var civ = sim.Civs.All.First(c => !c.Wild);
        civ.Ensure(sim.Factions.Count);
        return (settings, sim, civ);
    }

    [Fact]
    public void AWarBand_TakesLevies_WhoGoBackToTheirHalls_NotAmongTheChampions()
    {
        var (_, sim, civ) = Make(41);
        var site = civ.Sites.OrderByDescending(s => s.Folk(sim)).First();
        output.WriteLine($"{site.Name}: {site.Folk(sim)} folk, rank {site.Rank(sim)}, {site.Champions.Count} champions");
        int champions = civ.Sites.Sum(s => s.Champions.Count);
        var band = sim.Civs.Wars.DevRaid(sim, civ.Id, 0);
        Assert.NotNull(band);
        int levies = band!.Members.Count(m => m.Levy);
        output.WriteLine($"band: {band.Members.Count - levies} champions, {levies} levies from {sim.Civs.All[band.Civ].Sites.First(s => s.Id == band.Site).Name}");
        Assert.True(levies > 0, "no levies went along");
        Assert.Equal(band.Members.Count - levies, sim.Civs.Wars.AwayFrom(civ.Sites.First(s => s.Id == band.Site)));
        while (band.Leg == BandLeg.Marching) sim.Step();
        var raiders = band.Members.Select(m => CivRules.ChampionOf(sim, m.Id)).OfType<Colonist>().ToList();
        Assert.Equal(levies, raiders.Count(r => r.IsLevy));
        Assert.All(raiders.Where(r => r.IsLevy), r => Assert.True(r.Health <= Balance.LevyHealth && r.Weapon is not null));
        long limit = sim.Tick + 40000;
        while (sim.Civs.Wars.Bands.Count > 0 && sim.Tick < limit) sim.Step();
        Assert.Empty(sim.Civs.Wars.Bands);
        Assert.Equal(champions, civ.Sites.Sum(s => s.Champions.Count)); // the champions back, the levies not among them
        Assert.DoesNotContain(sim.Colonists, c => c.Faction == civ.Faction && c.IsLevy);
    }

    [Fact]
    public void ASiteBesieged_CallsItsLevy_AndHeldUnopposed_IsSacked()
    {
        var (settings, sim, civ) = Make(42);
        sim.Commands.Execute(new Parley(civ.Id, DiploAct.DeclareWar));
        var war = sim.Civs.Wars.Between(civ.Id, 0)!;
        var site = civ.Sites.OrderByDescending(s => s.Folk(sim)).First();
        var heart = site.Heart(sim)!;
        heart.Store = heart.StoreCap;
        site.Stock![Catalog.Item("bread").Index] = 40;
        // A squad of the colony's, in plate, comes into its heart.
        var floor = heart.Cells.Where(c => Movement.IsStandable(sim.World, c) && sim.Rooms.PartAt(c) == null).OrderBy(c => (c.Z, c.Y, c.X)).ToList();
        // The squad gathers round the floor cell nearest the hall's middle (its formation spreads past an edge cell, out of the door).
        double mx = heart.Cells.Average(c => c.X), my = heart.Cells.Average(c => c.Y);
        var middle = floor.OrderBy(c => (c.X - mx) * (c.X - mx) + (c.Y - my) * (c.Y - my)).ThenBy(c => (c.Z, c.Y, c.X)).First();
        for (int k = 0; k < 4; k++)
        {
            var c = sim.AddColonist($"Soldier {k}", floor[k * 3 % floor.Count], education: 1);
            c.PutOn(sim, Catalog.Item("war_axe"));
            c.PutOn(sim, Catalog.Item("plate_armor"));
            sim.Commands.Execute(new SetDrafted(c.Id, true));
        }
        sim.Commands.Execute(new SquadMove(middle));
        for (int i = 0; i < 60; i++) sim.Step();
        output.WriteLine($"{site.Name}: {site.Folk(sim)} folk; levy {site.Levies.Count}, champions {site.Champions.Count}");
        Assert.NotEmpty(site.Levies);
        Assert.All(site.Levies.Select(id => CivRules.ChampionOf(sim, id)).OfType<Colonist>(), l => Assert.True(l.IsLevy && l.Drafted && l.Weapon is not null));
        // Its defenders are struck down: the heart is held.
        foreach (int id in site.Champions.Concat(site.Levies).ToList())
            CivRules.ChampionOf(sim, id)?.TakeHit(sim, 999);
        sim.Commands.Execute(new SquadMove(middle)); // back into the heart (they went after its levy)
        int folkBefore = site.Folk(sim), store = heart.Store;
        long limit = sim.Tick + 2 * Balance.SiegeHoldTicks;
        for (int i = 0; i < 300; i++) sim.Step();
        Assert.True(site.SiegeHold > 0, "the heart isn't being held");
        Assert.Equal(0, site.SiegeBy);
        // Half way, a snapshot plays on identically.
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        for (int i = 0; i < 100; i++) { sim.Step(); loaded.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        while (site.SackedDay != sim.Civs.Day && sim.Tick < limit) sim.Step();
        output.WriteLine($"sacked at tick {sim.Tick}: store {store} -> {heart.Store}, folk {folkBefore} -> {site.Folk(sim)}");
        Assert.Equal(sim.Civs.Day, site.SackedDay);
        Assert.Equal(1, war.Sacks);
        Assert.True(heart.Store < store);
        Assert.Equal(20, site.Stock[Catalog.Item("bread").Index]);
        Assert.True(heart.Cells.Sum(c => sim.Items.TryGet(c, out var p) && p.Type == Catalog.Item("bread") ? p.Count : 0) >= 20, "the goods aren't strewn in its heart");
        Assert.True(site.Folk(sim) < folkBefore);
        Assert.True(sim.Civs.Wars.PeaceScore(sim, civ, war) >= civ.Opinion(sim, 0) + Balance.WarSackWeariness);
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

    [Fact]
    public void AHost_HoldsTheColonysHeartUnopposed_AndSacksIt()
    {
        var (_, sim, civ) = Make(43);
        var room = Heart(sim);
        Rooms.AddCulture(room, 100);
        int store = room.Store;
        Assert.True(store > 0);
        Assert.Same(room, sim.Factions[0].Folk.Heart?.Room);
        // The colony's stores.
        var spot = sim.Factions[0].Folk.Heart!.Floor[0];
        var pile = new TilePos(spot.X - 2, spot.Y - 2, spot.Z);
        var band = sim.Civs.Wars.DevRaid(sim, civ.Id, 0)!;
        Assert.NotNull(band);
        band.Siege = true; // whatever its site's rank
        var war = sim.Civs.Wars.Between(civ.Id, 0)!;
        for (int k = 0; k < 8; k++)
        {
            var at = new TilePos(spot.X + 8 + k % 3, spot.Y + k / 3, spot.Z);
            if (sim.World.InBounds(at) && Movement.IsStandable(sim.World, at) && sim.Stockpiles.AddFloorBox(at.Offset(0, 0, -1), at.Offset(0, 0, -1), 0) > 0)
                sim.Items.Drop(at, ItemType.Plank, 30);
        }
        long limit = sim.Tick + 40000;
        while (sim.Civs.Wars.Bands.Count > 0 && sim.Tick < limit) sim.Step();
        output.WriteLine($"band of {band.Strength}: sacked={band.Sacked}, carried off {band.LootWorth:0} marks; store {store} -> {room.Store}; home by {sim.Tick}");
        Assert.True(band.Sacked, "the host never sacked the heart");
        Assert.Equal(1, war.Sacked);
        Assert.True(room.Store < store);
        Assert.True(band.LootWorth > 0);
    }
}
