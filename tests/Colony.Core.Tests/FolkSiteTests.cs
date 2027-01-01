using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Hall furniture, markets, monuments and pilgrims, migration between colonies.</summary>
public class FolkSiteTests
{
    /// <summary>A flat 96x64 field (ground at level 4), the road at its west edge, no colonists.</summary>
    private static ColonySim Field(bool needs = false)
    {
        var w = new VoxelWorld(96, 64, 16);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 96; x++)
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

    private static Room Paint(ColonySim sim, RoomType type, int x0, int y0, int x1, int y1, int faction = 0)
    {
        sim.Rooms.Paint(type, new TilePos(x0, y0, 4), new TilePos(x1, y1, 4), faction);
        sim.Step();
        return sim.Rooms.RoomAt(new TilePos(x0, y0, 4))!;
    }

    private static void Crate(ColonySim sim, int x, int y, string item, int count)
    {
        var cell = new TilePos(x, y, 4);
        if (sim.Rooms.PartAt(cell) is not { Role: PartRole.Input }) Assert.NotNull(sim.Rooms.Place(PartType.InputCrate, cell, false)); // (a market may have set a stall there itself)
        if (count > 0) sim.Items.Drop(cell, Catalog.Item(item), count);
    }

    [Fact]
    public void AHall_IsAHamletOnWindingRoads_ThatFillsInAndGrowsWithItsFolk_KeepingItsWayInClear()
    {
        var sim = Field();
        var room = Paint(sim, Catalog.Hall, 40, 20, 55, 35);
        Crate(sim, 41, 21, "bread", 10);
        int full = room.Cells.Count * Balance.FolkPerCell;
        var none = HallLayout.Arrange(room, sim.World, 0, 0);
        var few = HallLayout.Arrange(room, sim.World, 0, 20);
        var many = HallLayout.Arrange(room, sim.World, 0, full);
        static bool IsHouse(HamletPiece p) => p.Kind is HamletKind.House or HamletKind.LongHouse;
        int Houses(List<HamletPiece> l) => l.Count(IsHouse);
        int Roads(List<HamletPiece> l) => l.Count(p => p.Kind == HamletKind.Road);
        // Nobody: just the streets in. A few folk: a few low houses on a road or two. Full: a packed, taller sprawl.
        Assert.Equal(0, Houses(none));
        Assert.True(Roads(none) > 0);
        Assert.InRange(Houses(few), 1, HallLayout.Stories(20));
        Assert.All(few.Where(IsHouse), p => Assert.Equal(1, p.Stories));
        Assert.True(Houses(many) > 3 * Houses(few), $"{Houses(many)} houses full, {Houses(few)} for a few");
        Assert.True(Roads(many) > Roads(few));
        Assert.True(many.Where(IsHouse).Sum(p => p.Stories) > Houses(many));
        Assert.Contains(many, p => p.Kind is HamletKind.Barrels or HamletKind.Crates or HamletKind.Cart);
        Assert.True(many.Where(IsHouse).Select(p => (p.Facing, p.Yaw)).Distinct().Count() > 4, "turned every which way");
        foreach (var layout in new[] { none, few, many })
        {
            var covered = layout.SelectMany(HallLayout.CellsOf).ToList();
            Assert.Equal(covered.Count, covered.Distinct().Count()); // nothing on top of anything
            Assert.All(covered, c => Assert.Contains(c, room.Cells));
            Assert.DoesNotContain(new TilePos(41, 21, 4), covered); // the crate
            Assert.DoesNotContain(new TilePos(40, 28, 4), covered); // the open edge: the way in
            // The free floor is one piece, and every house's door opens onto it.
            var free = room.Cells.Except(covered).Where(c => c != new TilePos(41, 21, 4)).ToHashSet();
            var seen = new HashSet<TilePos> { free.First() };
            var q = new Queue<TilePos>(seen);
            while (q.TryDequeue(out var c))
                foreach (var n in new[] { new TilePos(c.X + 1, c.Y, 4), new TilePos(c.X - 1, c.Y, 4), new TilePos(c.X, c.Y + 1, 4), new TilePos(c.X, c.Y - 1, 4) })
                    if (free.Contains(n) && seen.Add(n)) q.Enqueue(n);
            Assert.Equal(free.Count, seen.Count);
            Assert.All(layout.Where(IsHouse), p => Assert.True(free.Contains(HallLayout.DoorStep(p)!.Value), $"{p} door {HallLayout.DoorStep(p)} blocked by {string.Join(",", layout.Where(o => HallLayout.CellsOf(o).Contains(HallLayout.DoorStep(p)!.Value)))}"));
        }
        // It grows in place: the houses of a few folk still stand when more move in. The same floor lays out the same way.
        var more = HallLayout.Arrange(room, sim.World, 0, 60);
        Assert.All(few.Where(IsHouse), p => Assert.Contains(more, m => IsHouse(m) && m.Cell == p.Cell && m.Facing == p.Facing));
        Assert.Equal(many, HallLayout.Arrange(room, sim.World, 0, full));
    }

    [Fact]
    public void AMarket_FeedsTheHallsInReach_NotThoseBeyond()
    {
        var sim = Field(needs: true);
        var folk = sim.Factions[0].Folk;
        folk.ArrivalsCome = false;
        var near = Paint(sim, Catalog.Hall, 20, 10, 27, 17); // no crates of its own
        var far = Paint(sim, Catalog.Hall, 84, 50, 91, 57);
        var market = Paint(sim, Catalog.Market, 30, 10, 34, 14);
        Crate(sim, 30, 10, "bread", 40);
        Crate(sim, 31, 10, "clothing", 10);
        sim.Step();
        var dNear = folk.DistrictOf(near)!;
        var dFar = folk.DistrictOf(far)!;
        dNear.Units = 100 * Folk.Unit;
        dFar.Units = 100 * Folk.Unit;
        var site = folk.SiteOf(market)!;
        Assert.Equal([dNear], site.Serves);
        Assert.Equal([site], dNear.Markets);
        Assert.Empty(dFar.Markets);
        // Its crates ask for the hall's food and clothing (a market takes no part of halls out of reach).
        Assert.Contains(market.HallWants, w => w.Item == Catalog.Item("bread"));
        Assert.Contains(market.HallWants, w => w.Item == Catalog.Item("clothing"));
        Run(sim, Needs.Day * 2 - (int)sim.Tick + 1);
        int food = Folk.Needs.First(n => n.Food).Index;
        Assert.True(dNear.Met[food] > 0.9f, $"near hall fed {dNear.Met[food]}");
        Assert.True(dFar.Met[food] < 0.5f, $"far hall fed {dFar.Met[food]}");
        Assert.True(sim.Items.UnitsOf(Catalog.Item("bread")) < 40, "they shopped");
    }

    [Fact]
    public void AMarket_KeepsAStallForEveryGoodItStocks()
    {
        var sim = Field(needs: true);
        var folk = sim.Factions[0].Folk;
        folk.ArrivalsCome = false;
        var market = Paint(sim, Catalog.Market, 30, 10, 36, 16);
        var hand = new TilePos(33, 13, 4);
        Assert.NotNull(sim.Rooms.Place(PartType.InputCrate, hand, false)); // one stall set by hand, before any hall is near
        var hall = Paint(sim, Catalog.Hall, 20, 10, 27, 17);
        folk.DistrictOf(hall)!.Units = 100 * Folk.Unit;
        Run(sim, Needs.Day - (int)sim.Tick + 2); // the day's turn sets its wants
        Assert.True(market.HallWants.Count >= 3, $"{market.HallWants.Count} goods wanted");
        // A stall for each good it stocks (short one, a good its halls need was never stocked): the hand-set one kept.
        Assert.Equal(market.CratesWanted, market.Count(PartRole.Input));
        Assert.True(sim.Rooms.PartAt(hand) is { Auto: false });
        // The market's own stalls stand in its rows of stalls (never in an aisle), and the look builds a stall round each.
        var spots = MarketLayout.StallSpots(market, sim.World).Select(s => s.Cell).ToHashSet();
        var auto = market.PartList.Where(p => p.Role == PartRole.Input && p.Auto && !p.Removed).ToList();
        Assert.NotEmpty(auto);
        Assert.All(auto, p => Assert.Contains(p.Cells[0], spots));
        var look = MarketLayout.Arrange(market, sim.World, market.PartList.Where(p => p.Role == PartRole.Input && !p.Removed).Select(p => p.Cells[0]).ToList());
        Assert.Equal(market.Count(PartRole.Input), look.Count(p => p.Kind == HamletKind.Stall));
        Assert.Contains(look, p => p.Kind == HamletKind.Road);
        Assert.DoesNotContain(look, p => p.Kind == HamletKind.Road && look.Any(s => s.Kind == HamletKind.Stall && s.Cell == p.Cell)); // no paving under a stall
    }

    [Fact]
    public void AWonderOnShow_DrawsPilgrims_WhoLookRound_AndSomeStay()
    {
        var sim = Field(needs: true);
        var folk = sim.Factions[0].Folk;
        var hall = Paint(sim, Catalog.Hall, 70, 20, 79, 29);
        Crate(sim, 70, 20, "bread", 40);
        var monument = Paint(sim, Catalog.Monument, 40, 28, 45, 33);
        Crate(sim, 40, 28, "orrery", 1);
        Crate(sim, 41, 28, "", 0);
        Crate(sim, 42, 28, "", 0); Crate(sim, 43, 28, "", 0); // two go to its easel's pigments and cloth
        Assert.NotNull(sim.Rooms.Place(Catalog.Part("monument.easel"), new TilePos(43, 31, 4), false)); // a station: until one stands, nobody walks to it
        sim.Items.Drop(new TilePos(10, 10, 4), Catalog.Item("paintings"), 2); // in the colony, not on show yet
        sim.Step();
        Assert.Equal(16, folk.Renown); // the orrery's 15, and 1 for a monument of rank I
        Assert.True(folk.Draw > 0);
        Run(sim, Needs.Day - (int)sim.Tick + 1);
        // The monument's free crate asks for the paintings; renown counts each kind once.
        Assert.Contains(monument.HallWants, w => w.Item == Catalog.Item("paintings"));
        Assert.True(folk.Visiting > 0, "pilgrims come");
        bool looked = false;
        for (int i = 0; i < 3000 && !looked; i++)
        {
            sim.Step();
            looked = folk.SiteOf(monument)!.VisitorCount > 0;
        }
        Assert.True(looked, "pilgrims look round the monument");
        Run(sim, 4000);
        Assert.True(folk.Pilgrims >= 30, $"pilgrims {folk.Pilgrims}");
        Assert.True(folk.Settled > 0, "some stay on");
        Assert.True(folk.DistrictOf(hall)!.Count > 0, "and walk to the hall");
    }

    [Fact]
    public void Folk_MoveToTheBetterKeptColony()
    {
        var sim = Field(needs: true);
        var b = sim.AddFaction("Rivals", new TilePos(93, 32, 0));
        var poor = Paint(sim, Catalog.Hall, 20, 20, 29, 29);
        var rich = Paint(sim, Catalog.Hall, 66, 20, 75, 29, faction: 1);
        Crate(sim, 66, 20, "bread", 40);
        Crate(sim, 67, 20, "clothing", 10);
        var a = sim.Factions[0].Folk;
        a.ArrivalsCome = false;
        b.Folk.ArrivalsCome = false;
        sim.Step();
        a.DistrictOf(poor)!.Units = 200 * Folk.Unit;
        b.Folk.DistrictOf(rich)!.Units = 50 * Folk.Unit;
        Run(sim, Needs.Day * 2 - (int)sim.Tick + 1);
        Assert.True(b.Folk.Draw > a.Draw, $"draw {b.Folk.Draw} vs {a.Draw}");
        Assert.True(a.Emigrated > 0, "folk leave the hungry colony");
        Assert.Equal(a.Emigrated, b.Folk.Immigrated);
        Assert.Contains(sim.Events, e => e.Kind == EventKind.Good && e.Faction == b.Id);
        Run(sim, 2000);
        Assert.True(b.Folk.DistrictOf(rich)!.Count > 50, "they walk into the rivals' hall");
    }

    [Fact]
    public void Pilgrims_SurviveASnapshot_AndPlayOnIdentically()
    {
        var settings = new GameSettings(Seed: 8, Width: 96, Depth: 96, Height: 48, Colonists: 4, Colonies: 1);
        var sim = settings.Create();
        var at = sim.Colonists[0].Position;
        int g = at.Z - 1;
        var q = sim.Commands;
        q.Execute(new Commands.PaintRoom(Catalog.Monument.Id, new TilePos(at.X + 6, at.Y - 3, g - 3), new TilePos(at.X + 10, at.Y + 1, g + 3)));
        q.Execute(new Commands.PaintRoom(Catalog.Market.Id, new TilePos(at.X - 8, at.Y - 3, g - 3), new TilePos(at.X - 5, at.Y, g + 3)));
        for (int i = 0; i < 20; i++) sim.Step();
        var site = sim.Factions[0].Folk.Sites.First(s => !s.IsMarket);
        var cell = site.Room.Cells.OrderBy(c => c.Y).ThenBy(c => c.X).First();
        sim.Rooms.InstantBuild = true;
        sim.Rooms.Place(PartType.InputCrate, cell, false);
        sim.Items.Drop(cell, Catalog.Item("farseer_orb"), 1);
        foreach (var c in site.Room.Cells.OrderBy(c => c.Z).ThenBy(c => c.Y).ThenBy(c => c.X))
            if (sim.Rooms.Place(Catalog.Part("monument.easel"), c, false) is not null) break; // a station: until one stands, nobody walks to it
        while (sim.Tick < Needs.Day + 200) sim.Step();
        Assert.True(sim.Factions[0].Folk.Visiting > 0, "pilgrims about when the snapshot is taken");

        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        for (int i = 1; i <= 2000; i++)
        {
            sim.Step();
            loaded.Step();
            if (i % 200 == 0) Assert.True(StateHash.Compute(sim) == StateHash.Compute(loaded), $"diverged by tick {sim.Tick}");
        }
        Assert.True(sim.Factions[0].Folk.Pilgrims > 0);
    }
}
