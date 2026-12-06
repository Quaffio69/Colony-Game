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
        Assert.NotNull(sim.Rooms.Place(PartType.InputCrate, cell, false));
        if (count > 0) sim.Items.Drop(cell, Catalog.Item(item), count);
    }

    [Fact]
    public void AHall_IsAHamlet_ThatFillsInAndGrowsWithItsFolk_KeepingItsWayInAndStreetsClear()
    {
        var sim = Field();
        var room = Paint(sim, Catalog.Hall, 40, 20, 55, 35);
        Crate(sim, 41, 21, "bread", 10);
        var few = HallLayout.Arrange(room, sim.World, 0, 30);
        var many = HallLayout.Arrange(room, sim.World, 0, room.Cells.Count * Balance.FolkPerCell);
        int Houses(List<HamletPiece> l) => l.Count(p => p.Kind == HamletKind.House);
        int Stories(List<HamletPiece> l) => l.Where(p => p.Kind == HamletKind.House).Sum(p => p.Stories);
        // A few folk: a few one-story houses; a full hall: a house in every bay, taller (two stories under a roof).
        Assert.Equal(HallLayout.Stories(30), Houses(few));
        Assert.All(few.Where(p => p.Kind == HamletKind.House), p => Assert.Equal(1, p.Stories));
        Assert.True(Houses(many) > Houses(few));
        Assert.True(Stories(many) > Houses(many));
        Assert.Empty(HallLayout.Arrange(room, sim.World, 0, 0).Where(p => p.Kind == HamletKind.House));
        foreach (var layout in new[] { few, many })
        {
            var covered = layout.SelectMany(HallLayout.CellsOf).ToList();
            Assert.Equal(covered.Count, covered.Distinct().Count()); // nothing on top of anything
            Assert.All(covered, c => Assert.Contains(c, room.Cells));
            Assert.DoesNotContain(new TilePos(41, 21, 4), covered); // the crate
            Assert.DoesNotContain(new TilePos(40, 28, 4), covered); // the open edge: the way in
            // The free floor is one piece, and every house's door opens onto it.
            var free = room.Cells.Except(covered).ToHashSet();
            var seen = new HashSet<TilePos> { free.First() };
            var q = new Queue<TilePos>(seen);
            while (q.TryDequeue(out var c))
                foreach (var n in new[] { new TilePos(c.X + 1, c.Y, 4), new TilePos(c.X - 1, c.Y, 4), new TilePos(c.X, c.Y + 1, 4), new TilePos(c.X, c.Y - 1, 4) })
                    if (free.Contains(n) && seen.Add(n)) q.Enqueue(n);
            Assert.Equal(free.Count, seen.Count);
            Assert.All(layout.Where(p => p.Kind == HamletKind.House), p => Assert.Contains(HallLayout.DoorStep(p)!.Value, free));
        }
        // The same floor arranges the same way; a richer tier gets lamps and trees, Luminaries now and then a manor.
        Assert.Equal(many, HallLayout.Arrange(room, sim.World, 0, room.Cells.Count * Balance.FolkPerCell));
        var rich = HallLayout.Arrange(room, sim.World, 3, room.Cells.Count * Balance.FolkPerCell);
        Assert.Contains(rich, p => p.Kind == HamletKind.Lamp);
        Assert.DoesNotContain(many, p => p.Kind == HamletKind.Lamp);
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
        Assert.Contains(sim.Events, e => e.Text.Contains("come down the road, drawn by your halls"));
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
