using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Monuments: cultural sites as workshops filling a store, perks bought from it, ranks, spheres, festivals, gathering, keepers, keystones.</summary>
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

    private static Part Station(ColonySim sim, string id, int x, int y)
    {
        var part = sim.Rooms.Place(Catalog.Part(id), new TilePos(x, y, 4), false);
        Assert.NotNull(part);
        sim.Step();
        return part!;
    }

    [Fact]
    public void TheCultureKinds_AreLoaded_AsWorkshopsOfTheirOwnStations_WithPerksAndTheirOwnNamesPerSide()
    {
        Assert.Equal(["library", "temple", "meadhall", "garden", "monument", "guildhall", "warhall"], Catalog.Cultures.Select(k => k.Id));
        Assert.Same(Catalog.Monument, Catalog.CultureById("monument").Room); // the gallery keeps the old monument room
        foreach (var k in Catalog.Cultures)
        {
            Assert.True(k.Room.IsCulture && k.Room.IsSite && !k.Room.IsFolk);
            Assert.Same(k, k.Room.Culture);
            Assert.Equal(Items.ItemKind.Culture, k.Good.Def.Kind);
            Assert.True(k.Room.Stations.Count >= 2, $"{k.Id}: stations of its own");
            Assert.All(k.Room.Recipes, r => Assert.Equal(k.Good, r.Output));
            Assert.True(RoomInfo.Allows(k.Room, PartType.InputCrate) && !RoomInfo.Allows(k.Room, PartType.OutputCrate));
            Assert.True(RoomInfo.Allows(k.Room, k.Room.Stations[0]) && !RoomInfo.Allows(k.Room, PartType.Sawbench));
            Assert.NotEmpty(k.Perks);
            Assert.True(k.HasKeystone(3) && k.HasKeystone(5), $"{k.Id}: keystones at III and V");
            foreach (var p in k.Perks)
                for (int r = 1; r < Culture.MaxRank; r++) Assert.True(p.Values[r] > p.Values[r - 1], $"{k.Id}: each level gives more");
            Assert.Same(k.Room, Catalog.RoomType(k.Id));
        }
        // Each kind buys something of its own: no two kinds sell the same set of perks.
        var sets = Catalog.Cultures.Select(k => string.Join(",", k.Perks.Select(p => p.Gift))).ToList();
        Assert.Equal(sets.Count, sets.Distinct().Count());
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
            Assert.Equal("Data Cores", Catalog.CultureById("library").Good.Name);
            Assert.Equal("Data stack", Catalog.Part("library.bookshelf").Name);
        }
        finally { Catalog.Skin = -1; }
        Assert.Equal("Library", Kind("library").Name);
        Assert.Equal("Work speed +15%", GiftInfo.Line(Gift.WorkSpeed, 15));
        Assert.Equal("Folk leaving −30%", GiftInfo.Line(Gift.Leaving, 30));
    }

    [Fact]
    public void ALibrary_IsAMonumentAtOnce_ReachingNothingUntilAStationStands_AndItsColonistsFillItsStore()
    {
        var sim = Field();
        var folk = sim.Factions[0].Folk;
        var hall = Paint(sim, Catalog.Hall, 20, 10, 29, 19);
        var lib = Paint(sim, Kind("library"), 40, 10, 45, 15);
        var site = folk.SiteOf(lib)!;
        Assert.Equal(1, site.Rank);
        Assert.Equal(0, site.Reach); // no station yet: no sphere
        Assert.Empty(site.Serves);
        Station(sim, "library.bookshelf", 41, 12);
        Assert.Equal(Culture.Reach(1) + Culture.GrandeurReach(lib.Grandeur), site.Reach);
        Assert.Equal([folk.DistrictOf(hall)!], site.Serves);
        Crate(sim, 40, 10, "books", 10);
        sim.Step();
        Assert.Contains(lib.InputNeeds(), n => n.Item == Catalog.Item("books")); // haulers fill it like a workshop's
        sim.AddColonist("Scribe", new TilePos(42, 14, 4), noNeeds: true);
        Run(sim, 3000);
        Assert.True(lib.Store > 0 && lib.Store == lib.Made, $"store {lib.Store}, made {lib.Made}");
        Assert.Equal(0, sim.Items.UnitsOf(Catalog.CultureById("library").Good)); // never a pile
        Assert.True(sim.Items.UnitsOf(Catalog.Item("books")) < 10, "it used books");
    }

    [Fact]
    public void AFullStore_StopsTheStations_OnceTheNextRankHasItsMaking_UntilSomeIsSpent_AndARankHoldsMore()
    {
        var sim = Field();
        var lib = Paint(sim, Kind("library"), 40, 10, 45, 15);
        Station(sim, "library.bookshelf", 41, 12);
        Crate(sim, 40, 10, "books", 10);
        Rooms.AddCulture(lib, Balance.MonumentMade[1]); // full, and all its next rank asks made: a batch of 3 has no room
        sim.AddColonist("Scribe", new TilePos(42, 14, 4), noNeeds: true);
        Run(sim, 2000);
        Assert.Equal(Balance.MonumentStore[0], lib.Store);
        Assert.Equal(10, sim.Items.UnitsOf(Catalog.Item("books"))); // nothing used
        Assert.Contains("Tier rise", sim.Commands.Execute(new BuyPerk(new TilePos(42, 13, 4), 0))); // spent: room again
        Run(sim, 2000);
        Assert.True(sim.Items.UnitsOf(Catalog.Item("books")) < 10, "it works again");
        Assert.True(lib.StoreCap < Balance.MonumentStore[1]);
        sim.Rooms.SetRank(lib, 2);
        Assert.Equal(Balance.MonumentStore[1], lib.StoreCap);
    }

    [Fact]
    public void AFullStore_ShortOfWhatItsNextRankAsksMade_WorksOn_TheSurplusLostButCounted()
    {
        var sim = Field();
        var lib = Paint(sim, Kind("library"), 40, 10, 45, 15);
        Station(sim, "library.bookshelf", 41, 12);
        Crate(sim, 40, 10, "books", 10);
        lib.Store = Balance.MonumentStore[0]; // full, with nothing made toward rank II yet
        sim.AddColonist("Scribe", new TilePos(42, 14, 4), noNeeds: true);
        Run(sim, 2000);
        Assert.True(sim.Items.UnitsOf(Catalog.Item("books")) < 10, "a full store stopped it short of its next rank");
        Assert.True(lib.Made > 0);
        Assert.Equal(Balance.MonumentStore[0], lib.Store);
    }

    [Fact]
    public void ThePerks_AreBoughtFromTheStore_NoHigherThanTheRank_AndReachTheSphere()
    {
        var sim = Field();
        var folk = sim.Factions[0].Folk;
        var near = Paint(sim, Catalog.Hall, 20, 10, 29, 19);
        var far = Paint(sim, Catalog.Hall, 84, 50, 91, 57); // ~55 tiles off: beyond rank I's 48, inside rank II's 60
        var lib = Paint(sim, Kind("library"), 40, 10, 45, 15);
        Station(sim, "library.bookshelf", 41, 12);
        var site = folk.SiteOf(lib)!;
        var at = new TilePos(42, 13, 4);
        Assert.StartsWith("Its store holds 0", sim.Commands.Execute(new BuyPerk(at, 0)));
        Rooms.AddCulture(lib, 100);
        Assert.Equal(Balance.MonumentStore[0], lib.Store); // a rank I store holds 60: the rest is lost
        Assert.Equal(100, lib.Made);
        Assert.Contains("Tier rise speed +25%", sim.Commands.Execute(new BuyPerk(at, 0)));
        Assert.Equal(Balance.MonumentStore[0] - CulturePerk.Cost(1), lib.Store);
        Assert.Equal(1, lib.PerkLevel(0));
        Assert.Equal(25, near.Gift(Gift.TierRise));
        Assert.Equal(25, lib.Gift(Gift.TierRise)); // itself too
        Assert.Equal(0, near.Gift(Gift.Schooling)); // not bought
        Assert.Equal(0, far.Gift(Gift.TierRise));
        Assert.StartsWith("Raise", sim.Commands.Execute(new BuyPerk(at, 0))); // level II waits for rank II
        sim.Rooms.SetRank(lib, 2);
        sim.Step();
        Assert.Equal(Culture.Reach(2) + Culture.GrandeurReach(lib.Grandeur), site.Reach);
        Assert.Equal(25, far.Gift(Gift.TierRise)); // the wider sphere takes the far hall in
        Assert.Contains("+50%", sim.Commands.Execute(new BuyPerk(at, 0)));
        Assert.Equal(50, far.Gift(Gift.TierRise));
        Assert.Equal(Balance.MonumentStore[0] - CulturePerk.Cost(1) - CulturePerk.Cost(2), lib.Store);
        // Its stations gone: the sphere goes with them (the perks stay bought).
        sim.Rooms.RemovePart(lib.Parts.First(p => p.Role == PartRole.Machine));
        sim.Step();
        Assert.Equal(0, near.Gift(Gift.TierRise));
        Assert.Equal(2, lib.PerkLevel(0));
    }

    [Fact]
    public void ARoom_TakesTheBestOfEachKind_AndKindsAddUp()
    {
        var sim = Field();
        var shop = Paint(sim, Catalog.Workshop("carpentry"), 30, 30, 35, 35);
        var small = Paint(sim, Kind("guildhall"), 40, 30, 43, 33);
        var big = Paint(sim, Kind("guildhall"), 20, 30, 23, 33);
        var garden = Paint(sim, Kind("garden"), 30, 40, 33, 43);
        Station(sim, "guildhall.master_bench", 40, 30);
        Station(sim, "guildhall.master_bench", 20, 30);
        Station(sim, "garden.planter", 30, 40);
        sim.Commands.Execute(new SetDevMode(true, false)); // perks without the store or the rank
        sim.Commands.Execute(new BuyPerk(new TilePos(41, 32, 4), 0));
        for (int i = 0; i < 3; i++) sim.Commands.Execute(new BuyPerk(new TilePos(21, 32, 4), 0));
        sim.Commands.Execute(new BuyPerk(new TilePos(21, 32, 4), 1));
        sim.Commands.Execute(new BuyPerk(new TilePos(41, 32, 4), 1));
        sim.Commands.Execute(new BuyPerk(new TilePos(41, 32, 4), 1));
        for (int i = 0; i < 2; i++) sim.Commands.Execute(new BuyPerk(new TilePos(31, 42, 4), 1));
        sim.Step();
        Assert.Equal(20, shop.Gift(Gift.WorkSpeed)); // the big one's level III, not I + III
        Assert.Equal(20, shop.Gift(Gift.Porters)); // the small one's level II: the best of each perk
        Assert.Equal(3, shop.Gift(Gift.Mood)); // the garden's, added
        var recipe = shop.Type.Recipes.First(r => r.Kind == Items.ItemKind.Good);
        Assert.Equal(shop.Efficiency * 1.2, shop.WorkRate(recipe), 3);
    }

    [Fact]
    public void RankTwo_AsksForWhatItMade_AndRankThreeForItsKeystone_WhichIsSetInPlace()
    {
        var sim = Field();
        var folk = sim.Factions[0].Folk;
        var hall = Paint(sim, Catalog.Hall, 10, 10, 29, 29); // 400 cells: room for 1200
        Crate(sim, 10, 10, "bread", 40); Crate(sim, 11, 10, "bread", 40); Crate(sim, 12, 10, "bread", 40);
        Crate(sim, 13, 10, "clothing", 20); Crate(sim, 14, 10, "rushlights", 40); Crate(sim, 15, 10, "wooden_ware", 20); Crate(sim, 16, 10, "tinctures", 20);
        var lib = Paint(sim, Kind("library"), 40, 10, 47, 17); // 64 cells
        Station(sim, "library.bookshelf", 42, 14);
        Crate(sim, 41, 10, "", 0);
        sim.Step();
        var d = folk.DistrictOf(hall)!;
        d.Units = 320 * Folk.Unit;
        d.Tier = 1;
        var site = folk.SiteOf(lib)!;
        var at = new TilePos(42, 12, 4);
        Assert.Contains("made in all", sim.Commands.Execute(new RaiseMonument(at)));
        Rooms.AddCulture(lib, Balance.MonumentMade[1]);
        Assert.Contains("rank II", sim.Commands.Execute(new RaiseMonument(at)));
        Assert.Equal(2, site.Rank);
        var grimoires = Catalog.Item("grimoires");
        Assert.DoesNotContain(lib.HallWants, w => w.Item == grimoires); // not until the rest is met
        Rooms.AddCulture(lib, Balance.MonumentMade[2]);
        Days(sim, 2);
        Assert.Equal(1, d.Tier);
        var needs = folk.NextRank(sim, site);
        Assert.All(needs.Where(n => !n.Keystone), n => Assert.True(n.Met, $"{n.What}: {n.Have}"));
        Assert.Contains(needs, n => n.Keystone && !n.Met);
        Assert.Contains(lib.HallWants, w => w.Item == grimoires);
        Assert.Contains(lib.InputNeeds(), w => w.Item == grimoires);
        Assert.Contains("keystone", sim.Commands.Execute(new RaiseMonument(at)));
        sim.Items.Drop(new TilePos(41, 10, 4), grimoires, 1);
        Assert.Contains("rank III", sim.Commands.Execute(new RaiseMonument(at)));
        Assert.Equal(3, site.Rank);
        Assert.Equal(0, sim.Items.UnitsOf(grimoires)); // set in place
    }

    [Fact]
    public void AFestival_CostsTheStore_DrawsTheSphereSFolk_AndCheersItForHalfADay()
    {
        var sim = Field();
        var folk = sim.Factions[0].Folk;
        var hall = Paint(sim, Catalog.Hall, 10, 10, 19, 19);
        var mead = Paint(sim, Kind("meadhall"), 40, 10, 45, 15);
        Station(sim, "meadhall.long_table", 41, 11);
        folk.DistrictOf(hall)!.Units = 200 * Folk.Unit;
        var at = new TilePos(43, 14, 4);
        Assert.StartsWith("A festival costs", sim.Commands.Execute(new HoldFestival(at)));
        Rooms.AddCulture(mead, Balance.FestivalCost + 5);
        Assert.StartsWith("A festival at", sim.Commands.Execute(new HoldFestival(at)));
        Assert.Equal(5, mead.Store);
        Assert.Equal(Balance.FestivalMood, hall.Gift(Gift.Mood));
        Assert.Equal(Balance.FestivalRise, hall.Gift(Gift.TierRise));
        Assert.StartsWith("A festival is on", sim.Commands.Execute(new HoldFestival(at)));
        Run(sim, 900);
        var site = folk.SiteOf(mead)!;
        Assert.True(site.Locals > 0 || folk.Gathering > 0, "the hall's folk walk over");
        Assert.Equal(200 * Folk.Unit, folk.DistrictOf(hall)!.Units); // a visit, not a move
        Run(sim, Balance.FestivalTicks);
        Assert.Equal(0, hall.Gift(Gift.Mood));
        Assert.Contains(sim.Events, e => e.Text.Contains("festival at") && e.Text.Contains("is over"));
    }

    [Fact]
    public void TheHallsFolk_GatherAtEveryMonument_NotOnlyTheNearest()
    {
        var sim = Field();
        var folk = sim.Factions[0].Folk;
        var hall = Paint(sim, Catalog.Hall, 10, 20, 29, 39);
        folk.DistrictOf(hall)!.Units = 1000 * Folk.Unit;
        var near = Paint(sim, Kind("temple"), 34, 28, 36, 30); // small: fills quickly
        var far = Paint(sim, Kind("garden"), 60, 28, 65, 33);
        Station(sim, "temple.altar", 34, 28);
        Station(sim, "garden.planter", 61, 29);
        Run(sim, 4 * Balance.FolkGatherTicks);
        var a = folk.SiteOf(near)!;
        var b = folk.SiteOf(far)!;
        Assert.True(a.Locals > 0, "the nearest has visitors");
        Assert.True(b.Locals > 0, $"and so does the farther one once the nearest is full (near {a.Locals}/{a.VisitCap})");
    }

    [Fact]
    public void AKeeper_RaisesItsGifts_AndAChampionCanCome_AndTheWarHallWardsItsSphere()
    {
        var sim = Field();
        var folk = sim.Factions[0].Folk;
        var hall = Paint(sim, Catalog.Hall, 10, 10, 19, 19);
        var temple = Paint(sim, Kind("temple"), 40, 10, 45, 15);
        Station(sim, "temple.altar", 41, 11);
        sim.Commands.Execute(new SetDevMode(true, false));
        var at = new TilePos(43, 14, 4);
        for (int i = 0; i < 4; i++) sim.Commands.Execute(new BuyPerk(at, 0));
        sim.Step();
        Assert.Equal(50, hall.Gift(Gift.Leaving));
        var keeper = sim.AddColonist("Keeper", new TilePos(44, 14, 4), noNeeds: true);
        Assert.Contains("keeps", sim.Commands.Execute(new AppointKeeper(at, keeper.Id)));
        Assert.Equal(50 * (100 + Balance.KeeperBoost) / 100, hall.Gift(Gift.Leaving));
        sim.Commands.Execute(new AppointKeeper(at, -1));
        Assert.Equal(50, hall.Gift(Gift.Leaving));

        var war = Paint(sim, Kind("warhall"), 60, 40, 65, 45);
        Station(sim, "warhall.weapon_rack", 61, 41);
        var wat = new TilePos(63, 44, 4);
        for (int i = 0; i < 3; i++) sim.Commands.Execute(new BuyPerk(wat, 1)); // ward level III
        sim.Step();
        Assert.Equal(20, folk.GroundGift(new TilePos(70, 40, 4), Gift.Ward)); // on the ground in its sphere
        Assert.Equal(0, folk.GroundGift(new TilePos(70, 40, 4), Gift.Valor)); // not bought
        Assert.Equal(0, hall.Gift(Gift.Ward)); // ground gifts aren't room gifts
        for (int i = 0; i < 5; i++) sim.Commands.Execute(new BuyPerk(wat, 2)); // champions: 20% a day
        sim.Step();
        Assert.Equal(20, folk.ColonyGift(Gift.Champions));
    }

    [Fact]
    public void AMonument_CanBeNamed_AndOnlyMonumentsRise()
    {
        var sim = Field();
        var lib = Paint(sim, Kind("library"), 40, 10, 43, 13);
        var shop = Paint(sim, Catalog.Workshop("carpentry"), 20, 10, 25, 15);
        sim.Commands.Execute(new NameMonument(new TilePos(40, 10, 4), "  The Lorehold of Thrain  "));
        Assert.Equal("The Lorehold of Thrain", lib.Name);
        sim.Commands.Execute(new NameMonument(new TilePos(40, 10, 4), ""));
        Assert.Equal($"Library #{lib.Id}", lib.Name);
        Assert.Equal("No cultural site there", sim.Commands.Execute(new RaiseMonument(new TilePos(20, 10, 4))));
        Assert.Equal(0, shop.MonumentRank);
        sim.Commands.Execute(new SetDevMode(true, false)); // dev mode raises without asking
        sim.Commands.Execute(new RaiseMonument(new TilePos(40, 10, 4)));
        Assert.Equal(2, lib.MonumentRank);
    }

    [Fact]
    public void ASnapshot_KeepsRanksNamesStoresPerksKeepersAndFestivals_AndTheGiftsAtOnce()
    {
        var sim = Field();
        var folk = sim.Factions[0].Folk;
        var hall = Paint(sim, Catalog.Hall, 20, 10, 29, 19);
        folk.DistrictOf(hall)!.Units = 300 * Folk.Unit;
        var guild = Paint(sim, Kind("guildhall"), 40, 10, 45, 15);
        Station(sim, "guildhall.master_bench", 41, 11);
        Crate(sim, 40, 15, "tools", 10);
        sim.Rooms.SetRank(guild, 2);
        var at = new TilePos(43, 14, 4);
        sim.Commands.Execute(new NameMonument(at, "Hall of Hammers"));
        Rooms.AddCulture(guild, 200);
        sim.Commands.Execute(new BuyPerk(at, 0));
        sim.Commands.Execute(new HoldFestival(at));
        var keeper = sim.AddColonist("Keeper", new TilePos(44, 14, 4), noNeeds: true);
        sim.Commands.Execute(new AppointKeeper(at, keeper.Id));
        Run(sim, 700);
        var data = Snapshot.Take(sim, new GameSettings(Seed: 1, Width: 96, Depth: 64, Height: 16, Colonists: 0, Colonies: 1));
        var loaded = Snapshot.Load(data);
        var lroom = loaded.Rooms.RoomAt(at)!;
        Assert.Equal(2, lroom.Rank);
        Assert.Equal("Hall of Hammers", lroom.Name);
        Assert.Equal(guild.Store, lroom.Store);
        Assert.Equal(guild.Made, lroom.Made);
        Assert.Equal(1, lroom.PerkLevel(0));
        Assert.Equal(keeper.Id, lroom.Keeper);
        Assert.Equal(guild.FestivalUntil, lroom.FestivalUntil);
        Assert.Equal(hall.Gift(Gift.WorkSpeed), loaded.Rooms.RoomAt(new TilePos(20, 10, 4))!.Gift(Gift.WorkSpeed)); // before any tick
        Assert.True(hall.Gift(Gift.WorkSpeed) > 10, "the keeper's boost");
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        for (int i = 0; i < Needs.Day + 10; i++) { sim.Step(); loaded.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
    }

    // ---- Phase 3 ---------------------------------------------------------------------------------------------

    [Fact]
    public void ExpansionNeedsAMonument_AndTheFirstOneIsTheColonysHeart_WhereEveryoneArrives()
    {
        var sim = Field();
        var folk = sim.Factions[0].Folk;
        var near = Paint(sim, Catalog.Hall, 20, 10, 29, 19);
        var far = Paint(sim, Catalog.Hall, 84, 50, 91, 57); // ~55 tiles off: beyond rank I's 48
        var hall = folk.DistrictOf(near)!;
        Assert.False(hall.InSphere);
        Assert.Equal(Balance.FolkTierOutsideSphere, hall.TopTier); // no higher than Artisans
        Assert.Null(folk.Heart);
        var lib = Paint(sim, Kind("library"), 40, 10, 45, 15);
        Assert.False(hall.InSphere); // a monument with nothing built reaches nothing
        Station(sim, "library.bookshelf", 41, 12);
        Assert.True(hall.InSphere);
        Assert.Equal(Catalog.FolkTiers.Count - 1, hall.TopTier);
        Assert.False(folk.DistrictOf(far)!.InSphere);
        // The first monument is the heart: newcomers, settlers and champions arrive in it, not at the landing.
        Assert.Same(lib, folk.Heart!.Room);
        Assert.All(sim.ArrivalSpots(3), c => Assert.Contains(c, lib.Cells));
        Paint(sim, Kind("temple"), 60, 10, 65, 15);
        Station(sim, "temple.altar", 61, 12);
        Assert.Same(lib, folk.Heart!.Room); // still the first
    }

    [Fact]
    public void Guilds_SitInAMonumentsSphere_AsManyAsItsRankSeats()
    {
        var sim = Field();
        var folk = sim.Factions[0].Folk;
        Room Shop(int x)
        {
            var room = Paint(sim, RoomType.Carpentry, x, 40, x + 5, 44);
            Assert.NotNull(sim.Rooms.Place(PartType.Sawbench, new TilePos(x + 1, 41, 4), false));
            room.HandBatches = Balance.GuildProofBatches;
            sim.Step();
            return room;
        }
        var a = Shop(20);
        var b = Shop(30);
        Assert.Contains("sphere", sim.Commands.Execute(new CharterGuild(new TilePos(20, 40, 4), true)));
        var lib = Paint(sim, Kind("library"), 40, 10, 45, 15); // a library seats one a rank
        Station(sim, "library.bookshelf", 41, 12);
        Assert.Contains("chartered", sim.Commands.Execute(new CharterGuild(new TilePos(20, 40, 4), true)));
        Assert.StartsWith("No guild seat free", sim.Commands.Execute(new CharterGuild(new TilePos(30, 40, 4), true)));
        Assert.Equal((1, 1), folk.Seats(sim, folk.SiteOf(lib)!));
        sim.Rooms.SetRank(lib, 2);
        sim.Step();
        Assert.Contains("chartered", sim.Commands.Execute(new CharterGuild(new TilePos(30, 40, 4), true)));
        Assert.True(a.Chartered && b.Chartered);
    }

    [Fact]
    public void AGuildhall_SeatsThreeGuildsARank()
    {
        var sim = Field();
        var folk = sim.Factions[0].Folk;
        Assert.Equal(3, Catalog.CultureById("guildhall").Seats);
        Assert.Equal(1, Catalog.CultureById("library").Seats);
        var shops = new List<Room>();
        for (int i = 0; i < 4; i++)
        {
            int x = 10 + i * 8;
            var room = Paint(sim, RoomType.Carpentry, x, 40, x + 5, 44);
            Assert.NotNull(sim.Rooms.Place(PartType.Sawbench, new TilePos(x + 1, 41, 4), false));
            room.HandBatches = Balance.GuildProofBatches;
            shops.Add(room);
        }
        sim.Step();
        var hall = Paint(sim, Kind("guildhall"), 30, 10, 35, 15);
        Station(sim, "guildhall.master_bench", 31, 12);
        for (int i = 0; i < 3; i++) Assert.Contains("chartered", sim.Commands.Execute(new CharterGuild(shops[i].Cells.First(), true)));
        Assert.Equal((3, 3), folk.Seats(sim, folk.SiteOf(hall)!));
        Assert.StartsWith("No guild seat free", sim.Commands.Execute(new CharterGuild(shops[3].Cells.First(), true)));
        sim.Rooms.SetRank(hall, 2);
        sim.Step();
        Assert.Equal((3, 6), folk.Seats(sim, folk.SiteOf(hall)!));
        Assert.Contains("chartered", sim.Commands.Execute(new CharterGuild(shops[3].Cells.First(), true)));
    }

    [Fact]
    public void Commissions_PayTheUpkeepOfCharters_PastTheFreeOnes()
    {
        var sim = Field();
        var guilds = sim.Factions[0].Guilds;
        var shops = new List<Room>();
        for (int i = 0; i < 4; i++)
        {
            int x = 10 + i * 8;
            var room = Paint(sim, RoomType.Carpentry, x, 40, x + 5, 44);
            Assert.NotNull(sim.Rooms.Place(PartType.Sawbench, new TilePos(x + 1, 41, 4), false));
            room.HandBatches = Balance.GuildProofBatches;
            shops.Add(room);
        }
        var hall = Paint(sim, Kind("guildhall"), 30, 10, 35, 15);
        Station(sim, "guildhall.master_bench", 31, 12);
        sim.Rooms.SetRank(hall, 2);
        sim.Step();
        foreach (var s in shops) Assert.Contains("chartered", sim.Commands.Execute(new CharterGuild(s.Cells.First(), true)));
        int due = (shops.Count - Balance.GuildFreeCharters) * Balance.CharterUpkeep;
        Assert.Equal(due, guilds.UpkeepDue(sim));
        // A day's upkeep in the store, and a bit: paid at the turn, everyone works at full pace.
        hall.Store = due + 1;
        Days(sim, 1);
        Assert.Equal(1, hall.Store);
        Assert.All(shops, s => Assert.False(s.GuildUnpaid));
        // Not enough the next day: the free ones keep, the last chartered (by room id) go unpaid.
        Days(sim, 1);
        Assert.Equal(1, hall.Store); // too little for even one: nothing taken
        Assert.False(shops[0].GuildUnpaid || shops[1].GuildUnpaid);
        Assert.True(shops[2].GuildUnpaid && shops[3].GuildUnpaid);
        Assert.Contains(sim.Events, e => e.Text.Contains("unpaid"));
        // Commissions again: paid, and an ended charter forgets it was unpaid.
        hall.Store = due;
        Days(sim, 1);
        Assert.All(shops, s => Assert.False(s.GuildUnpaid));
        Assert.Equal(0, hall.Store);
        Days(sim, 1);
        Assert.True(shops[3].GuildUnpaid);
        sim.Commands.Execute(new CharterGuild(shops[3].Cells.First(), false));
        Assert.False(shops[3].GuildUnpaid);
    }

    [Fact]
    public void Grandeur_IsAssessedAsTheRoomsChangeAndEachDay_AndWidensTheSphere()
    {
        var sim = Field();
        var lib = Paint(sim, Kind("library"), 40, 10, 47, 17);
        Station(sim, "library.bookshelf", 41, 12);
        var site = sim.Factions[0].Folk.SiteOf(lib)!;
        var (size, decor, _, _) = Folk.GrandeurParts(sim, lib);
        Assert.Equal(lib.Cells.Count / 2, size);
        Assert.Equal(3, decor); // a station: three a size
        for (int x = 42; x <= 46; x++) Assert.NotNull(sim.Rooms.Place(PartType.Lantern, new TilePos(x, 16, 4), false));
        Assert.True(Folk.GrandeurParts(sim, lib).Decor > decor + 10, "lanterns are decor");
        sim.Step(); // the rooms changed: assessed again (and at each day's turn, as the mist moves)
        Days(sim, 1);
        Assert.Equal(Folk.Grandeur(sim, lib), lib.Grandeur);
        Assert.Equal(Culture.Reach(1) + Culture.GrandeurReach(lib.Grandeur), site.Reach);
        Assert.True(site.Reach > Culture.Reach(1));
    }

    [Fact]
    public void AGreatWork_IsOneInTheWorld_AndItsGiftsReachTheWholeColony()
    {
        var sim = Field();
        var rival = sim.AddFaction("Rivals", new TilePos(90, 60, 0));
        var folk = sim.Factions[0].Folk;
        var far = Paint(sim, Catalog.Hall, 84, 50, 91, 57);
        var lib = Paint(sim, Kind("library"), 10, 10, 15, 15);
        Station(sim, "library.bookshelf", 11, 12);
        var at = new TilePos(12, 13, 4);
        var great = Catalog.CultureById("library").Great!;
        Assert.StartsWith("Raise", sim.Commands.Execute(new MakeGreatWork(at)));
        sim.Rooms.SetRank(lib, Culture.MaxRank);
        sim.Step();
        Assert.Contains("crates need", sim.Commands.Execute(new MakeGreatWork(at)));
        int x = 10;
        foreach (var (item, count) in great.Items) Crate(sim, x++, 15, item.Id, count);
        Rooms.AddCulture(lib, great.Store + 50);
        sim.Rooms.BuyPerk(lib, 0, 0);
        sim.Step();
        int renown = folk.Renown;
        Assert.Contains("whole colony", sim.Commands.Execute(new MakeGreatWork(at)));
        Assert.True(lib.Great);
        Assert.Equal(50, lib.Store);
        foreach (var (item, _) in great.Items) Assert.Equal(0, sim.Items.UnitsOf(item)); // set in place
        Assert.Equal(renown + great.Renown, folk.Renown);
        sim.Rooms.SetRank(lib, 1); // (a rank I sphere reaches nowhere near the far hall)
        sim.Step();
        Assert.False(Culture.InReach((new TilePos(10, 10, 4), new TilePos(15, 15, 4)), (new TilePos(84, 50, 4), new TilePos(91, 57, 4)), sim.Factions[0].Folk.SiteOf(lib)!.Reach));
        Assert.Equal(25, far.Gift(Gift.TierRise)); // now everywhere in the colony
        // Nobody else can raise one now.
        var theirs = sim.Rooms.Paint(Kind("library"), new TilePos(70, 40, 4), new TilePos(75, 45, 4), rival.Id);
        sim.Step();
        var room = sim.Rooms.RoomAt(new TilePos(70, 40, 4))!;
        sim.Rooms.Place(Catalog.Part("library.bookshelf"), new TilePos(71, 42, 4), false);
        sim.Rooms.SetRank(room, Culture.MaxRank);
        sim.Step();
        Assert.Contains("one in the world", sim.Commands.Execute(new MakeGreatWork(new TilePos(71, 43, 4)) { Player = rival.Id }));
    }

    [Fact]
    public void CultureBorders_KeepRivalsFromMarkingOutRooms_AndBadlyKeptRivalHallsDefect()
    {
        var sim = Field();
        var rival = sim.AddFaction("Rivals", new TilePos(90, 60, 0));
        var lib = Paint(sim, Kind("library"), 10, 10, 15, 15);
        Station(sim, "library.bookshelf", 11, 12);
        Assert.Equal(0, Folk.CultureOwner(sim, new TilePos(30, 20, 4)));
        Assert.Equal(rival.Id, Folk.LandingClaimOf(sim, new TilePos(90, 60, 4))); // its landing claim (Balance.LandingClaim)
        Assert.Equal(-1, Folk.CultureOwner(sim, new TilePos(90, 60, 4)));
        Assert.Contains("culture", sim.Commands.Execute(new PaintRoom("carpentry", new TilePos(30, 20, 4), new TilePos(34, 24, 4)) { Player = rival.Id }));
        Assert.Contains("marked out", sim.Commands.Execute(new PaintRoom("carpentry", new TilePos(30, 20, 4), new TilePos(34, 24, 4)))); // ours: fine
        // A stronger rival monument nearer pushes the line back.
        sim.Rooms.Paint(Kind("temple"), new TilePos(80, 40, 4), new TilePos(85, 45, 4), rival.Id);
        sim.Step();
        sim.Rooms.Place(Catalog.Part("temple.altar"), new TilePos(81, 42, 4), false);
        sim.Rooms.SetRank(sim.Rooms.RoomAt(new TilePos(80, 40, 4))!, 3);
        sim.Step();
        Assert.Equal(rival.Id, Folk.CultureOwner(sim, new TilePos(60, 40, 4)));
        Assert.Equal(0, Folk.CultureOwner(sim, new TilePos(12, 20, 4)));
        // A rival hall in our culture, badly kept, loses folk to us each day.
        sim.Rooms.Paint(Catalog.Hall, new TilePos(10, 25, 4), new TilePos(17, 30, 4), rival.Id);
        sim.Step();
        var theirs = rival.Folk.DistrictOf(sim.Rooms.RoomAt(new TilePos(10, 25, 4))!)!;
        theirs.Units = 100 * Folk.Unit;
        Assert.Equal(0, Folk.CultureOwner(sim, theirs.Anchor));
        Paint(sim, Catalog.Hall, 20, 30, 29, 39); // ours, to take them in
        int arrived = sim.Factions[0].Folk.Arrived;
        Days(sim, 3); // unfed, their satisfaction sinks
        Assert.True(theirs.Count < 100, $"{theirs.Count} left of 100");
        Assert.True(sim.Factions[0].Folk.Arrived > arrived);
    }

    [Fact]
    public void AColonyLandedInARivalsCulture_StillBuildsAtHome_AndMayRaiseAMonumentToContestIt()
    {
        var sim = Field();
        var rival = sim.AddFaction("Rivals", new TilePos(110, 80, 0));
        sim.Rooms.Paint(Kind("temple"), new TilePos(80, 40, 4), new TilePos(85, 45, 4), rival.Id);
        sim.Step();
        sim.Rooms.Place(Catalog.Part("temple.altar"), new TilePos(81, 42, 4), false);
        sim.Rooms.SetRank(sim.Rooms.RoomAt(new TilePos(80, 40, 4))!, 3);
        sim.Step();
        sim.Factions[0].Landing = new TilePos(40, 30, 0);
        Assert.Equal(rival.Id, Folk.CultureOwner(sim, new TilePos(40, 30, 4))); // the rival's culture covers our landing
        Assert.Contains("marked out", sim.Commands.Execute(new PaintRoom("carpentry", new TilePos(38, 28, 4), new TilePos(42, 32, 4))));
        Assert.Contains("culture", sim.Commands.Execute(new PaintRoom("carpentry", new TilePos(75, 62, 4), new TilePos(79, 66, 4)))); // beyond our claim
        Assert.Contains("marked out", sim.Commands.Execute(new PaintRoom("library", new TilePos(75, 62, 4), new TilePos(80, 67, 4)))); // a monument contests it
    }
}
