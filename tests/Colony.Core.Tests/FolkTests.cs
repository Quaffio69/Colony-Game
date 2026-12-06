using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

public class FolkTests
{
    /// <summary>A flat 64x64 field (ground at level 4), the road at its west edge, no colonists.</summary>
    private static ColonySim Field(bool needs = false)
    {
        var w = new VoxelWorld(64, 64, 16);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w) { NeedsEnabled = needs };
        sim.Factions[0].Landing = new TilePos(2, 32, 0);
        sim.Rooms.InstantBuild = true;
        return sim;
    }

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    /// <summary>A 10x10 hall (300 folk) at the east side.</summary>
    private static FolkDistrict Hall(ColonySim sim, int x0 = 50, int y0 = 27)
    {
        sim.Rooms.Paint(Catalog.Hall, new TilePos(x0, y0, 4), new TilePos(x0 + 9, y0 + 9, 4));
        sim.Step();
        return sim.Factions[0].Folk.DistrictOf(sim.Rooms.RoomAt(new TilePos(x0, y0, 4))!)!;
    }

    /// <summary>A two-high rock wall across the field at x = 30, open over rows [gapFrom, gapTo].</summary>
    private static void WallWithGap(ColonySim sim, int gapFrom, int gapTo)
    {
        for (int y = 0; y < 64; y++)
        {
            if (y >= gapFrom && y <= gapTo) continue;
            sim.World.Set(30, y, 4, TileType.Stone);
            sim.World.Set(30, y, 5, TileType.Stone);
        }
    }

    private static Folk FolkOf(ColonySim sim) => sim.Factions[0].Folk;

    [Fact]
    public void AHall_TakesMarketCratesOnly()
    {
        Assert.True(RoomInfo.Allows(Catalog.Hall, PartType.InputCrate));
        Assert.False(RoomInfo.Allows(Catalog.Hall, PartType.OutputCrate));
        Assert.False(RoomInfo.Allows(Catalog.Hall, PartType.Lantern));
        Assert.Same(Catalog.Hall, Catalog.RoomType("hall"));
        Assert.Equal(4, Catalog.FolkTiers.Count);
        Assert.All(Folk.Needs, n => Assert.NotEmpty(n.Items));
    }

    [Fact]
    public void Newcomers_WalkFromTheRoad_IntoTheHall()
    {
        var sim = Field();
        var hall = Hall(sim);
        Assert.Equal(300, hall.Capacity);
        FolkOf(sim).Welcome(20);
        Run(sim, 200); // 20 steps: on their way, not there yet
        Assert.True(FolkOf(sim).OnTheMove > 0, "folk are walking");
        Assert.Equal(0, hall.Count);
        Assert.True(FolkOf(sim).RoadOpen);
        Run(sim, 1200);
        Assert.Equal(20, hall.Count);
        Assert.Equal(0, FolkOf(sim).OnTheMove);
        Assert.Equal(20, FolkOf(sim).Total);
        Assert.Equal(0, FolkOf(sim).RouteTiles); // nobody moving: the route map is dropped
    }

    [Fact]
    public void ANarrowTunnel_JamsWhereAWideGapLetsThemThrough()
    {
        int Housed(int gap)
        {
            var sim = Field();
            WallWithGap(sim, 32, 32 + gap - 1);
            var hall = Hall(sim);
            FolkOf(sim).Welcome(120);
            Run(sim, 1300);
            return hall.Count;
        }
        int narrow = Housed(1), wide = Housed(5);
        Assert.True(wide >= 110, $"wide {wide}");
        Assert.True(narrow < wide - 20, $"narrow {narrow} vs wide {wide}");
    }

    [Fact]
    public void AWalledOffHall_LeavesNewcomersOnTheRoad()
    {
        var sim = Field();
        WallWithGap(sim, 99, 99); // no gap
        var hall = Hall(sim);
        FolkOf(sim).Welcome(10);
        Run(sim, 600);
        Assert.Equal(0, hall.Count);
        Assert.False(FolkOf(sim).RoadOpen);
        Assert.Equal(10, FolkOf(sim).Waiting);
        // Cutting a way through lets them in.
        for (int y = 30; y <= 34; y++) { sim.World.Set(30, y, 4, TileType.Air); sim.World.Set(30, y, 5, TileType.Air); }
        Run(sim, 1500);
        Assert.Equal(10, hall.Count);
    }

    [Fact]
    public void AFullHall_SendsTheRestOnToTheNext()
    {
        var sim = Field();
        sim.Rooms.Paint(Catalog.Hall, new TilePos(20, 30, 4), new TilePos(21, 31, 4)); // 4 cells: 12 folk
        var big = Hall(sim);
        var small = FolkOf(sim).DistrictOf(sim.Rooms.RoomAt(new TilePos(20, 30, 4))!)!;
        FolkOf(sim).Welcome(30);
        Run(sim, 2000);
        Assert.Equal(12, small.Count);
        Assert.Equal(18, big.Count);
    }

    /// <summary>A hall of <paramref name="folk"/> with one crate per good, filled.</summary>
    private static FolkDistrict Stocked(ColonySim sim, int folk, params (string Item, int Count)[] goods)
    {
        FolkOf(sim).ArrivalsCome = false; // a hall of a fixed size, to count what it uses
        var hall = Hall(sim);
        hall.Units = folk * Folk.Unit;
        for (int i = 0; i < goods.Length; i++)
        {
            var cell = new TilePos(50 + i, 27, 4);
            Assert.NotNull(sim.Rooms.Place(PartType.InputCrate, cell, false));
            sim.Items.Drop(cell, Catalog.Item(goods[i].Item), goods[i].Count);
        }
        return hall;
    }

    private static readonly (string, int)[] ArtisanGoods =
        [("bread", 40), ("clothing", 10), ("rushlights", 20), ("wooden_ware", 10), ("tinctures", 10)];

    [Fact]
    public void AWellSuppliedHall_RisesATier_AndUsesItsGoods()
    {
        var sim = Field(needs: true);
        var hall = Stocked(sim, 100, ArtisanGoods);
        Run(sim, Needs.Day * 6 - (int)sim.Tick + 1);
        Assert.Equal(1, hall.Tier); // Artisans
        Assert.Equal("Artisans", hall.TierInfo.Name);
        Assert.True(sim.Items.UnitsOf(Catalog.Item("bread")) < 40, "they ate");
        Assert.True(sim.Items.UnitsOf(Catalog.Item("rushlights")) < 20, "they burned lights");
        // Now they reach for the Burghers' goods: the hall's crates ask for wine.
        Assert.Contains(hall.Room.HallWants, w => w.Item == Catalog.Item("berry_wine"));
        Assert.True(FolkOf(sim).Prosperity >= 2 * 90, $"prosperity {FolkOf(sim).Prosperity}");
    }

    [Fact]
    public void AHallAsksForTheFoodTheColonyHas_NotAHandfulOfThePreferred()
    {
        // A playtest's 240-folk hall asked for bread while the colony held 5 loaves and 2700 glowcaps, and went hungry.
        var sim = Field(needs: true); // the daily round sets what the crates ask for
        FolkOf(sim).ArrivalsCome = false;
        var hall = Hall(sim);
        hall.Units = 100 * Folk.Unit;
        sim.Items.Drop(new TilePos(20, 20, 4), Catalog.Item("bread"), 5);
        sim.Items.Drop(new TilePos(21, 20, 4), Catalog.Item("glowcaps"), 40);
        sim.Items.Drop(new TilePos(22, 20, 4), Catalog.Item("glowcaps"), 40);
        sim.Items.Drop(new TilePos(23, 20, 4), Catalog.Item("glowcaps"), 40);
        Run(sim, Needs.Day + 1);
        Assert.Contains(hall.Room.HallWants, w => w.Item == Catalog.Item("glowcaps"));
        Assert.DoesNotContain(hall.Room.HallWants, w => w.Item == Catalog.Item("bread"));
        // With bread enough for the hall's stock, the preferred good wins again.
        sim.Items.Drop(new TilePos(24, 20, 4), Catalog.Item("bread"), 40);
        sim.Items.Drop(new TilePos(25, 20, 4), Catalog.Item("bread"), 40);
        Run(sim, Needs.Day);
        Assert.Contains(hall.Room.HallWants, w => w.Item == Catalog.Item("bread"));
    }

    [Fact]
    public void TheWorstMetNeed_HoldsAHallBack()
    {
        var sim = Field(needs: true);
        var hall = Stocked(sim, 100, ("bread", 40), ("clothing", 10), ("wooden_ware", 10), ("tinctures", 10)); // no light
        Run(sim, Needs.Day * 6 - (int)sim.Tick + 1);
        Assert.Equal(0, hall.Tier);
        Assert.Equal("Light", Folk.Needs[hall.HeldBy].Name);
    }

    [Fact]
    public void AHungryHall_LosesFolk_AndDrawsNoMore()
    {
        var sim = Field(needs: true);
        var hall = Stocked(sim, 100, ("clothing", 10));
        FolkOf(sim).ArrivalsCome = true; // waves would come, but not to a hungry colony
        Run(sim, Needs.Day * 3 - (int)sim.Tick + 1);
        Assert.True(hall.Count < 100, $"left: {100 - hall.Count}");
        Assert.True(FolkOf(sim).Departed > 0);
        Assert.Equal(0, FolkOf(sim).Waiting); // no wave comes to a hungry colony
        Run(sim, 1500);
        Assert.Equal(0, FolkOf(sim).OnTheMove); // the leavers walked off down the road
    }

    [Fact]
    public void AHall_SendsColonists_TrainedAsItsTier_WhileHomesHaveBeds()
    {
        var sim = Field(needs: true);
        sim.Rooms.Paint(Catalog.Home, new TilePos(10, 10, 4), new TilePos(13, 12, 4));
        sim.Step();
        var home = sim.Housing.HomeOf(sim.Rooms.RoomAt(new TilePos(10, 10, 4))!)!;
        Assert.Equal(1, sim.Housing.Install(sim, home, Catalog.Item("straw_pallet"), 1));
        var hall = Stocked(sim, 60, ArtisanGoods);
        hall.Tier = 1; // Artisans: they send Literates
        Run(sim, Needs.Day * 2 - (int)sim.Tick + 1);
        var recruit = Assert.Single(sim.Colonists, c => !c.IsPorter);
        Assert.Equal(1, recruit.Education);
        Assert.Equal(1, FolkOf(sim).Recruited);
        Run(sim, Needs.Day * 2);
        Assert.Single(sim.Colonists, c => !c.IsPorter); // the one bed is taken: no more
    }

    [Fact]
    public void FolkOnTheMove_SurviveASnapshot_AndPlayOnIdentically()
    {
        var settings = new GameSettings(Seed: 8, Width: 96, Depth: 96, Height: 48, Colonists: 4, Colonies: 1);
        var sim = settings.Create();
        var a = sim.Colonists[0].Position;
        int g = a.Z - 1;
        var q = sim.Commands;
        q.Execute(new PaintRoom(Catalog.Hall.Id, new TilePos(a.X + 6, a.Y - 4, g - 3), new TilePos(a.X + 13, a.Y + 3, g + 3)));
        for (int i = 0; i < 20; i++) sim.Step();
        var hall = sim.Factions[0].Folk.Districts.Single();
        foreach (var c in hall.Room.Cells.OrderBy(c => c.Y).ThenBy(c => c.X).Take(3))
            q.Execute(new PlacePart("input_crate", c, false, 1));
        while (sim.Tick < Needs.Day - 300) sim.Step();
        sim.Factions[0].Folk.Welcome(30);
        for (int i = 0; i < 120; i++) sim.Step();
        Assert.True(sim.Factions[0].Folk.OnTheMove > 0, "folk walking when the snapshot is taken");

        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        for (int i = 1; i <= 2000; i++) // across a day: arrivals, needs, wants
        {
            sim.Step();
            loaded.Step();
            if (i % 200 == 0) Assert.True(StateHash.Compute(sim) == StateHash.Compute(loaded), $"diverged by tick {sim.Tick}");
        }
        Assert.True(sim.Factions[0].Folk.Housed > 0);
    }

    // ---- Porters ------------------------------------------------------------------------------------------

    private static List<Colonist> Porters(ColonySim sim) => sim.Colonists.Where(c => c.IsPorter).ToList();

    [Fact]
    public void AHall_SendsPorters_WhoCarryLooseGoodsToTheStockpile_AndGoBackInWhenThereIsNothingToCarry()
    {
        var sim = Field();
        var hall = Hall(sim);
        FolkOf(sim).Welcome(60);
        Run(sim, 1500); // they walk in
        Assert.True(Porters(sim).Count <= Balance.PortersPerRound, "nothing to carry yet: a few out to look at most");
        for (int i = 0; i < 12; i++) sim.Items.Drop(new TilePos(20 + i * 2, 10, 4), ItemType.Log, 10);
        sim.Commands.Execute(new AddStockpile(new TilePos(40, 40, 3), new TilePos(45, 45, 3)));
        int most = 0;
        for (int t = 0; t < 600; t++) { sim.Step(); most = Math.Max(most, Porters(sim).Count); }
        Assert.Equal(60, hall.Count);
        Assert.Equal(60 / Balance.FolkPerPorter, most); // out while there are loads
        var porters = Porters(sim);
        Assert.All(porters, p =>
        {
            Assert.True(p.NoNeeds);
            Assert.Equal(hall.Room.Id, p.PorterOf);
            Assert.Equal("Porter", p.EducationName);
            Assert.Equal(1, p.Priority(Work.Hauling));
            Assert.Equal(0, p.Priority(Work.Mining));
        });
        Assert.Equal(sim.Colonists.Count, porters.Count); // nobody else: the folk do all the carrying
        Run(sim, 3000);
        int stored = 0;
        foreach (var (p, pile) in sim.Items.All)
            if (pile.Type == ItemType.Log && sim.Stockpiles.Contains(p)) stored += pile.Count;
        Assert.Equal(120, stored);
        // Nothing left to carry: they go back in, and the hall only now and then sends a few out to look.
        int most2 = 0, rounds = 0, none = 0;
        for (int t = 0; t < 1400; t++)
        {
            sim.Step();
            most2 = Math.Max(most2, Porters(sim).Count);
            if (t % 50 == 49) { rounds++; if (Porters(sim).Count == 0) none++; }
        }
        Assert.True(most2 <= Balance.PortersPerRound, $"{most2} out with nothing to carry");
        Assert.True(none > rounds / 2, $"out in {rounds - none} of {rounds} rounds with nothing to carry");
    }

    [Fact]
    public void PortersSetToNone_GoBackToTheHall_AndGuildsCrewOnlyFromWhoStaysIn()
    {
        var sim = Field();
        var hall = Hall(sim);
        FolkOf(sim).Welcome(48);
        Run(sim, 1500); // they walk in
        for (int i = 0; i < 20; i++) sim.Items.Drop(new TilePos(10 + i * 2, 50, 4), ItemType.Log, 10); // plenty to carry
        sim.Commands.Execute(new AddStockpile(new TilePos(40, 10, 3), new TilePos(45, 15, 3)));
        Run(sim, 400);
        Assert.Equal(4, hall.Porters);
        Assert.Equal(4, Porters(sim).Count);
        Assert.StartsWith("Hall", sim.Commands.Execute(new SetPorters(hall.Room.Cells.First(), 0)));
        Run(sim, 200);
        Assert.Empty(Porters(sim));
        Assert.Equal(48, hall.Count); // they are folk of the hall again
        Assert.Contains("sends 10 porters", sim.Commands.Execute(new SetPorters(hall.Room.Cells.First(), 10)));
        Run(sim, 300);
        Assert.Equal(10, Porters(sim).Count);
        Assert.Contains("one porter per", sim.Commands.Execute(new SetPorters(hall.Room.Cells.First(), -1)));
        Assert.Equal("No hall there", sim.Commands.Execute(new SetPorters(new TilePos(5, 5, 4), 3)));
        // Porters never take up arms.
        sim.Commands.Execute(new SetDrafted(-1, true));
        Assert.All(Porters(sim), p => Assert.False(p.Drafted));
    }

    [Fact]
    public void Porters_SurviveASnapshot_AndPlayOnIdentically()
    {
        var settings = new GameSettings(Seed: 8, Width: 96, Depth: 96, Height: 48, Colonists: 4, Colonies: 1);
        var sim = settings.Create();
        var a = sim.Colonists[0].Position;
        int g = a.Z - 1;
        sim.Commands.Execute(new PaintRoom(Catalog.Hall.Id, new TilePos(a.X + 6, a.Y - 4, g - 3), new TilePos(a.X + 13, a.Y + 3, g + 3)));
        for (int i = 0; i < 20; i++) sim.Step();
        var hall = sim.Factions[0].Folk.Districts.Single();
        sim.Factions[0].Folk.Welcome(40);
        for (int i = 0; i < 1500; i++) sim.Step();
        sim.Commands.Execute(new SetPorters(hall.Room.Cells.First(), 2));
        for (int i = 0; i < 120; i++) sim.Step();
        Assert.Equal(2, sim.Colonists.Count(c => c.IsPorter && !c.Dismissed));

        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        var back = loaded.Factions[0].Folk.Districts.Single();
        Assert.Equal(2, back.PorterSetting);
        Assert.Equal(2, loaded.Colonists.Count(c => c.IsPorter && c.PorterOf == back.Room.Id && !c.Dismissed));
        for (int i = 1; i <= 600; i++)
        {
            sim.Step();
            loaded.Step();
            if (i % 100 == 0) Assert.True(StateHash.Compute(sim) == StateHash.Compute(loaded), $"diverged by tick {sim.Tick}");
        }
    }
}
