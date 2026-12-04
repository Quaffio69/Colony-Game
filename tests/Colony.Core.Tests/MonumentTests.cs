using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Cultural sites raised into monuments: ranks, upkeep, spheres, gifts, keystones.</summary>
public class MonumentTests
{
    /// <summary>A flat 96x64 field (ground at level 4), the road at its west edge, no colonists.</summary>
    private static ColonySim Field()
    {
        var w = new VoxelWorld(96, 64, 16);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 96; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w) { NeedsEnabled = true };
        sim.Factions[0].Landing = new TilePos(2, 32, 0);
        sim.Rooms.InstantBuild = true;
        sim.Factions[0].Folk.ArrivalsCome = false;
        return sim;
    }

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    /// <summary>Steps to just past the next day's turn.</summary>
    private static void Days(ColonySim sim, int days)
    {
        for (int d = 0; d < days; d++) Run(sim, Needs.Day - (int)(sim.Tick % Needs.Day) + 1);
    }

    private static Room Paint(ColonySim sim, RoomType type, int x0, int y0, int x1, int y1)
    {
        sim.Rooms.Paint(type, new TilePos(x0, y0, 4), new TilePos(x1, y1, 4), 0);
        sim.Step();
        return sim.Rooms.RoomAt(new TilePos(x0, y0, 4))!;
    }

    private static void Crate(ColonySim sim, int x, int y, string item, int count)
    {
        var cell = new TilePos(x, y, 4);
        Assert.NotNull(sim.Rooms.Place(PartType.InputCrate, cell, false));
        if (count > 0) sim.Items.Drop(cell, Catalog.Item(item), count);
    }

    private static RoomType Kind(string id) => Catalog.CultureById(id).Room;

    [Fact]
    public void TheCultureKinds_AreLoaded_WithFiveRanks_AndTheirOwnNamesPerSide()
    {
        Assert.Equal(["library", "temple", "meadhall", "garden", "monument", "guildhall"], Catalog.Cultures.Select(k => k.Id));
        Assert.Same(Catalog.Monument, Catalog.CultureById("monument").Room); // the gallery keeps the old monument room
        foreach (var k in Catalog.Cultures)
        {
            Assert.True(k.Room.IsCulture && k.Room.IsFolk && k.Room.IsSite);
            Assert.Same(k, k.Room.Culture);
            Assert.NotEmpty(k.Gifts);
            Assert.NotEmpty(k.Upkeep);
            Assert.True(k.HasKeystone(3) && k.HasKeystone(5), $"{k.Id}: keystones at III and V");
            foreach (var (_, values) in k.Gifts)
                for (int r = 1; r < Culture.MaxRank; r++) Assert.True(values[r] > values[r - 1], $"{k.Id}: each rank gives more");
            Assert.Same(k.Room, Catalog.RoomType(k.Id));
        }
        Assert.Equal(2 * Culture.Reach(1), Culture.Reach(5)); // the sphere doubles from rank I to V
        Assert.True(Culture.Reach(1) > Balance.FolkMarketReach); // and starts wider than a market's
        Assert.Equal("Monument", Catalog.Race(0).Monument);
        Assert.Equal("Beacon", Catalog.Race(1).Monument);
        try
        {
            Catalog.Skin = 0;
            Assert.Equal("Lorehold", Kind("library").Name);
            Catalog.Skin = 1;
            Assert.Equal("Data Vault", Kind("library").Name);
        }
        finally { Catalog.Skin = -1; }
        Assert.Equal("Library", Kind("library").Name);
        Assert.Equal("Work speed +15%", GiftInfo.Line(Gift.WorkSpeed, 15));
        Assert.Equal("Folk leaving −30%", GiftInfo.Line(Gift.Leaving, 30));
    }

    [Fact]
    public void ALibrary_RisesIntoAMonument_OnceKeptAndServingEnoughFolk_AndItsSphereGrowsWithRank()
    {
        var sim = Field();
        var folk = sim.Factions[0].Folk;
        var near = Paint(sim, Catalog.Hall, 20, 10, 29, 19);
        Crate(sim, 20, 10, "bread", 40);
        Crate(sim, 21, 10, "clothing", 10);
        var far = Paint(sim, Catalog.Hall, 84, 50, 91, 57); // ~55 tiles off: beyond rank I's 48, inside rank II's 60
        var lib = Paint(sim, Kind("library"), 40, 10, 43, 13); // 16 cells: rank I's floor
        Crate(sim, 40, 10, "books", 20);
        sim.Step();
        folk.DistrictOf(near)!.Units = 60 * Folk.Unit;
        var site = folk.SiteOf(lib)!;
        Assert.Equal(0, site.Rank);
        Assert.Contains(lib.HallWants, w => w.Item == Catalog.Item("books")); // its crates ask for its upkeep
        // Not yet: its upkeep hasn't been kept for days.
        string no = sim.Commands.Execute(new RaiseMonument(new TilePos(41, 11, 4)));
        Assert.StartsWith("Not yet", no);
        Assert.Equal(0, site.Rank);
        Assert.Equal(0, near.Gift(Gift.TierRise));

        Days(sim, 2);
        Assert.True(site.KeptDays >= 2, $"kept {site.KeptDays}");
        Assert.True(sim.Items.UnitsOf(Catalog.Item("books")) < 20, "it used books");
        Assert.Equal([folk.DistrictOf(near)!], site.Serves);
        string yes = sim.Commands.Execute(new RaiseMonument(new TilePos(41, 11, 4)));
        Assert.Contains("becomes a monument", yes);
        Assert.Equal(1, site.Rank);
        // Its gifts reach the hall in its sphere (and itself), not the one beyond.
        Assert.Equal(25, near.Gift(Gift.TierRise));
        Assert.Equal(10, near.Gift(Gift.Schooling));
        Assert.Equal(25, lib.Gift(Gift.TierRise));
        Assert.Equal(0, far.Gift(Gift.TierRise));
        // Rank II reaches 60 tiles: now the far hall is in.
        sim.Rooms.SetRank(lib, 2);
        sim.Step();
        Assert.Equal(60, site.Reach);
        Assert.Equal(50, far.Gift(Gift.TierRise));
        Assert.Equal(50, near.Gift(Gift.TierRise));
    }

    [Fact]
    public void AMonument_LeftWithoutItsUpkeep_FallsARank_AndItsGiftsGo()
    {
        var sim = Field();
        var folk = sim.Factions[0].Folk;
        var hall = Paint(sim, Catalog.Hall, 20, 10, 29, 19);
        var temple = Paint(sim, Kind("temple"), 40, 10, 43, 13);
        Crate(sim, 40, 10, "", 0);
        sim.Rooms.SetRank(temple, 1);
        sim.Step();
        var site = folk.SiteOf(temple)!;
        Assert.Equal(20, hall.Gift(Gift.Leaving));
        Assert.Equal(2, hall.Gift(Gift.Mood));
        Days(sim, Balance.MonumentFallDays + 1);
        Assert.Equal(0, site.Rank);
        sim.Step();
        Assert.Equal(0, hall.Gift(Gift.Leaving));
        Assert.Contains(sim.Events, e => e.Text.Contains("no longer a monument"));
    }

    [Fact]
    public void ARoom_TakesTheBestMonumentOfEachKind_AndKindsAddUp()
    {
        var sim = Field();
        var shop = Paint(sim, Catalog.Workshop("carpentry"), 30, 30, 35, 35);
        var small = Paint(sim, Kind("guildhall"), 40, 30, 43, 33);
        var big = Paint(sim, Kind("guildhall"), 20, 30, 23, 33);
        var garden = Paint(sim, Kind("garden"), 30, 40, 33, 43);
        sim.Rooms.SetRank(small, 1);
        sim.Rooms.SetRank(big, 3);
        sim.Rooms.SetRank(garden, 2);
        sim.Step();
        Assert.Equal(20, shop.Gift(Gift.WorkSpeed)); // rank III's, not I's + III's
        Assert.Equal(30, shop.Gift(Gift.Porters));
        Assert.Equal(3, shop.Gift(Gift.Mood)); // the garden's, added
        var recipe = shop.Type.Recipes.First(r => r.Kind == Items.ItemKind.Good);
        Assert.Equal(shop.Efficiency * 1.2, shop.WorkRate(recipe), 3);
    }

    [Fact]
    public void RankThree_AsksForItsKeystone_WhichIsSetInPlace()
    {
        var sim = Field();
        var folk = sim.Factions[0].Folk;
        var hall = Paint(sim, Catalog.Hall, 10, 10, 29, 29); // 400 cells: room for 1200
        Crate(sim, 10, 10, "bread", 40); Crate(sim, 11, 10, "bread", 40); Crate(sim, 12, 10, "bread", 40);
        Crate(sim, 13, 10, "clothing", 20); Crate(sim, 14, 10, "rushlights", 40); Crate(sim, 15, 10, "wooden_ware", 20); Crate(sim, 16, 10, "tinctures", 20);
        var lib = Paint(sim, Kind("library"), 40, 10, 47, 17); // 64 cells
        Crate(sim, 40, 10, "books", 20);
        Crate(sim, 41, 10, "", 0);
        sim.Rooms.SetRank(lib, 2);
        sim.Step();
        var d = folk.DistrictOf(hall)!;
        d.Units = 320 * Folk.Unit;
        d.Tier = 1;
        var site = folk.SiteOf(lib)!;
        var grimoires = Catalog.Item("grimoires");
        Assert.DoesNotContain(lib.HallWants, w => w.Item == grimoires); // not until the rest is met
        Days(sim, 2);
        Assert.Equal(1, d.Tier);
        var needs = folk.NextRank(sim, site);
        Assert.All(needs.Where(n => !n.Keystone), n => Assert.True(n.Met, $"{n.What}: {n.Have}"));
        Assert.Contains(needs, n => n.Keystone && !n.Met);
        Assert.Contains(lib.HallWants, w => w.Item == grimoires);
        Assert.Contains("keystone", sim.Commands.Execute(new RaiseMonument(new TilePos(42, 12, 4))));
        sim.Items.Drop(new TilePos(41, 10, 4), grimoires, 1);
        Assert.Contains("rank III", sim.Commands.Execute(new RaiseMonument(new TilePos(42, 12, 4))));
        Assert.Equal(3, site.Rank);
        Assert.Equal(0, sim.Items.UnitsOf(grimoires)); // set in place
    }

    [Fact]
    public void AMonument_CanBeNamed_AndOnlyCulturalSitesRise()
    {
        var sim = Field();
        var lib = Paint(sim, Kind("library"), 40, 10, 43, 13);
        var shop = Paint(sim, Catalog.Workshop("carpentry"), 20, 10, 25, 15);
        sim.Commands.Execute(new NameMonument(new TilePos(40, 10, 4), "  The Lorehold of Thrain  "));
        Assert.Equal("The Lorehold of Thrain", lib.Name);
        sim.Commands.Execute(new NameMonument(new TilePos(40, 10, 4), ""));
        Assert.Equal($"Library #{lib.Id}", lib.Name);
        Assert.Equal("No cultural site there", sim.Commands.Execute(new RaiseMonument(new TilePos(20, 10, 4))));
        Assert.Equal(0, shop.Rank);
        sim.Commands.Execute(new SetDevMode(true, false)); // dev mode raises without asking
        sim.Commands.Execute(new RaiseMonument(new TilePos(40, 10, 4)));
        Assert.Equal(1, lib.Rank);
    }

    [Fact]
    public void ASnapshot_KeepsRanksNamesAndUpkeep_AndTheGiftsAtOnce()
    {
        var sim = Field();
        var folk = sim.Factions[0].Folk;
        var hall = Paint(sim, Catalog.Hall, 20, 10, 29, 19);
        var lib = Paint(sim, Kind("guildhall"), 40, 10, 43, 13);
        Crate(sim, 40, 10, "tools", 10);
        sim.Rooms.SetRank(lib, 2);
        sim.Commands.Execute(new NameMonument(new TilePos(40, 10, 4), "Hall of Hammers"));
        Days(sim, 1);
        var data = Snapshot.Take(sim, new GameSettings(Seed: 1, Width: 96, Depth: 64, Height: 16, Colonists: 0, Colonies: 1));
        var loaded = Snapshot.Load(data);
        var lroom = loaded.Rooms.RoomAt(new TilePos(40, 10, 4))!;
        Assert.Equal(2, lroom.Rank);
        Assert.Equal("Hall of Hammers", lroom.Name);
        Assert.Equal(folk.SiteOf(lib)!.Kept, loaded.Factions[0].Folk.SiteOf(lroom)!.Kept);
        Assert.Equal(hall.Gift(Gift.WorkSpeed), loaded.Rooms.RoomAt(new TilePos(20, 10, 4))!.Gift(Gift.WorkSpeed)); // before any tick
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        for (int i = 0; i < Needs.Day + 10; i++) { sim.Step(); loaded.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
    }
}
