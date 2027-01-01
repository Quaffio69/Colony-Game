using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.World;

namespace Colony.Core.Tests;

public class HousingTests
{
    private static ColonySim FlatSim(int size = 32)
    {
        var w = new VoxelWorld(size, size, 16);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w);
    }

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    private static Home PaintHome(ColonySim sim, int x0, int y0, int x1, int y1)
    {
        sim.Rooms.Paint(Catalog.Home, new TilePos(x0, y0, 4), new TilePos(x1, y1, 4));
        sim.Step(); // housing follows the rooms
        return sim.Housing.HomeOf(sim.Rooms.RoomAt(new TilePos(x0, y0, 4))!)!;
    }

    private static HousingPolicy Policy(ColonySim sim, string name) => Policy(sim.Housing, name);
    private static HousingPolicy Policy(Housing h, string name) => h.Policies.First(p => p.Name == name);

    private static int Count(ColonySim sim, ItemType t) => sim.Items.Totals()[t.Index];

    [Fact]
    public void TheSlots_AreTheCatalogsFixtureSlots()
    {
        Assert.Equal(Catalog.Fixtures.Keys.Order(), Housing.Slots.Order());
        Assert.False(RoomInfo.Allows(Catalog.Home, PartType.InputCrate)); // homes take no machines or crates
    }

    [Fact]
    public void ASizedHome_SleepsMoreAsADormitory_FewerAsAManor()
    {
        var h = new Housing();
        // Twelve cells keep three for walking: nine for beds (two cells) and furniture (one cell a piece).
        Assert.Equal(4, Housing.Plan(12, Policy(h, "Dormitory")).Residents); // a quarter piece of furniture each
        Assert.Equal(3, Housing.Plan(12, Policy(h, "Cottage")).Residents);   // a piece each
        Assert.Equal(2, Housing.Plan(12, Policy(h, "Manor")).Residents);     // two and a half each
        Assert.Equal(0, Housing.Plan(Housing.MinCells - 1, Policy(h, "Cottage")).Residents);
        var big = Housing.Plan(120, Policy(h, "Cottage"));
        Assert.Equal(30, big.Residents);
        Assert.Equal(30, big.Count[Housing.Furniture]);
        Assert.Equal(15, big.Count[Housing.Decor]);
        Assert.Equal(0, Housing.Plan(12, Policy(h, "Dormitory")).Count[Housing.Decor]); // a dormitory has no decor
    }

    private static void StockCottage(ColonySim sim, TilePos at, int n)
    {
        sim.Items.Drop(at, Catalog.Item("straw_pallet"), n);
        sim.Items.Drop(at.Offset(2, 0, 0), Catalog.Item("rough_furniture"), n);
        sim.Items.Drop(at.Offset(4, 0, 0), Catalog.Item("wooden_ware"), n);
        sim.Items.Drop(at.Offset(6, 0, 0), Catalog.Item("rushlights"), n);
        sim.Items.Drop(at.Offset(8, 0, 0), Catalog.Item("woven_rug"), n);
    }

    [Fact]
    public void Colonists_FurnishAHomeFromTheStores_ThenMoveIn()
    {
        var sim = FlatSim();
        var home = PaintHome(sim, 4, 4, 7, 6); // 12 cells: a cottage for three
        StockCottage(sim, new TilePos(4, 20, 4), 6);
        for (int i = 0; i < 4; i++) sim.AddColonist($"C{i}", new TilePos(10 + i, 10, 4));
        Run(sim, 3000);

        var plan = Housing.Plan(home);
        for (int s = 0; s < Housing.SlotCount; s++) Assert.Equal(plan.Count[s], home.Count(s));
        Assert.Equal(3, home.Beds);
        Assert.Equal(3, home.Residents.Count);
        Assert.Equal(1, sim.Colonists.Count(c => c.Home == null)); // three beds, four colonists
        Assert.Equal(6 - 3, Count(sim, Catalog.Item("straw_pallet"))); // the rest stay in store
        Assert.All(home.Residents, c => Assert.True(Housing.Score(home, c) > 0.75f, $"score {Housing.Score(home, c)}")); // unwalled: no shell
    }

    [Fact]
    public void HomesAreFurnished_EvenWhileHaulingNeverRunsOut()
    {
        // The first agent playtest: a busy colony always had goods to haul, and furnishing only came after hauling,
        // so homes stayed empty for 20 days with beds in stock and everyone left. Furnishing now comes first.
        var sim = FlatSim(48);
        var home = PaintHome(sim, 4, 4, 7, 6);
        StockCottage(sim, new TilePos(4, 20, 4), 6);
        sim.Stockpiles.AddFloorBox(new TilePos(30, 30, 3), new TilePos(45, 45, 3));
        for (int i = 0; i < 40; i++) sim.Items.Drop(new TilePos(10 + i % 30, 40 + i / 30, 4), ItemType.Stone, 6); // a backlog of loose stone
        for (int i = 0; i < 3; i++)
        {
            var c = sim.AddColonist($"C{i}", new TilePos(10 + i, 10, 4));
            foreach (var w in Enum.GetValues<Work>()) c.SetPriority(w, w == Work.Hauling ? 1 : 0); // haulers only
        }
        Run(sim, 1500);
        Assert.Equal(3, home.Beds);
        Assert.Contains(sim.Items.All, e => e.Value.Type == ItemType.Stone && !sim.Stockpiles.Contains(e.Key)); // the backlog is still there
    }

    [Fact]
    public void RaisingAPolicysTier_UpgradesEveryHomeOnIt_AndBreaksTheOldPiecesDown()
    {
        var sim = FlatSim();
        var a = PaintHome(sim, 2, 2, 5, 4);
        var b = PaintHome(sim, 2, 10, 5, 12);
        var cottage = Policy(sim, "Cottage");
        foreach (var home in new[] { a, b }) sim.Housing.Install(sim, home, Catalog.Item("straw_pallet"), 3);
        sim.AddColonist("Ann", new TilePos(15, 15, 4));
        sim.AddColonist("Ben", new TilePos(16, 15, 4));
        sim.Items.Drop(new TilePos(20, 20, 4), Catalog.Item("wooden_bed"), 6);

        sim.Housing.SetTier(cottage, Housing.Bed, 2);
        Run(sim, 4000);
        foreach (var home in new[] { a, b })
        {
            Assert.Equal(3, home.Beds);
            Assert.All(home.Fixtures.Where(f => f.Slot == Housing.Bed), f => Assert.Equal(2, f.Tier));
        }
        Assert.Equal(0, Count(sim, Catalog.Item("wooden_bed")));
        Assert.Equal(6, sim.Housing.Salvaged);
        Assert.Equal(6, Count(sim, ItemType.Fiber)); // each new pallet's 3 fiber, half back: one apiece
    }

    [Fact]
    public void WornOutFixtures_GoForGood_AndAreReplaced()
    {
        var sim = FlatSim();
        var home = PaintHome(sim, 4, 4, 7, 6);
        sim.Housing.Install(sim, home, Catalog.Item("straw_pallet"), 3);
        home.Fixtures[0].WearLeft = 10;
        Run(sim, Needs.Day);
        Assert.Equal(1, sim.Housing.WornOut);
        Assert.Equal(2, home.Beds);
        Assert.Equal(0, Count(sim, ItemType.Fiber)); // nothing to salvage from a worn-out piece
        Assert.Contains(sim.Housing.Demands(), d => d.Home == home && d.Slot == Housing.Bed && d.Missing == 1);
    }

    [Fact]
    public void ShrinkingAHome_TakesOutWhatNoLongerFits_AndErasingItBreaksEverythingDown()
    {
        var sim = FlatSim();
        var home = PaintHome(sim, 4, 4, 11, 6); // 24 cells: six in a cottage
        sim.Housing.Install(sim, home, Catalog.Item("straw_pallet"), 6);
        Assert.Equal(6, home.Beds);
        sim.Rooms.Erase(new TilePos(8, 4, 4), new TilePos(11, 6, 4)); // half of it
        sim.Step();
        home = sim.Housing.All.Single();
        Assert.Equal(Housing.Plan(home).Count[Housing.Bed], home.Beds);
        Assert.True(home.Beds < 6);
        sim.Rooms.Erase(new TilePos(0, 0, 4), new TilePos(31, 31, 4));
        sim.Step();
        Assert.Empty(sim.Housing.All);
        Assert.Equal(6, sim.Housing.Salvaged);
    }

    /// <summary>A walled 6x5 home with a doorway in its south wall, furnished as a house.</summary>
    private static Home WalledHouse(ColonySim sim, int x0, int y0)
    {
        for (int x = x0 - 1; x <= x0 + 6; x++)
        for (int y = y0 - 1; y <= y0 + 5; y++)
        {
            bool edge = x == x0 - 1 || x == x0 + 6 || y == y0 - 1 || y == y0 + 5;
            if (edge && !(y == y0 - 1 && x == x0 + 2)) sim.World.Set(x, y, 4, TileType.Wall);
        }
        var home = PaintHome(sim, x0, y0, x0 + 5, y0 + 4);
        sim.Housing.SetPolicy(home, Policy(sim, "House"));
        sim.Step();
        var plan = Housing.Plan(home);
        for (int s = 0; s < Housing.SlotCount; s++)
            if (plan.Count[s] > 0)
                sim.Housing.Install(sim, home, Catalog.Fixtures[Housing.Slots[s]].First(i => i.Def.FixtureTier == plan.Tier[s]), plan.Count[s]);
        sim.Step();
        return home;
    }

    [Fact]
    public void AHomesLayout_PutsBedsToWalls_TablesWithChairs_ThingsOnTables_AndKeepsTheDoorClear()
    {
        var sim = FlatSim();
        var home = WalledHouse(sim, 4, 4);
        var layout = home.Layout;
        var door = new TilePos(6, 4, 4); // the cell inside the doorway
        (int X, int Y)[] dir = [(1, 0), (-1, 0), (0, 1), (0, -1)];

        // Every bed: its head against a wall (the side opposite its foot is solid), its foot on the home's floor.
        var beds = layout.Where(p => p.Role == FixtureRole.Bed).ToList();
        Assert.Equal(home.Beds, beds.Count);
        foreach (var b in beds)
        {
            var behind = new TilePos(b.Cell.X - dir[b.Facing].X, b.Cell.Y - dir[b.Facing].Y, 4);
            Assert.True(sim.World.IsSolid(behind.X, behind.Y, behind.Z) || !home.Room.Cells.Contains(behind), $"bed at {b.Cell} has no wall behind it");
            Assert.Contains(new TilePos(b.Cell.X + dir[b.Facing].X, b.Cell.Y + dir[b.Facing].Y, 4), home.Room.Cells);
        }
        // Floor pieces never share a cell (a bed covers its foot cell too), and the way in stays clear.
        var floor = new List<TilePos>();
        foreach (var p in layout.Where(p => p.Role is FixtureRole.Bed or FixtureRole.Table or FixtureRole.Chair or FixtureRole.Chest or FixtureRole.Shelf or FixtureRole.Statue or FixtureRole.FloorLamp))
        {
            floor.Add(p.Cell);
            if (p.Role == FixtureRole.Bed) floor.Add(new TilePos(p.Cell.X + dir[p.Facing].X, p.Cell.Y + dir[p.Facing].Y, 4));
        }
        Assert.Equal(floor.Count, floor.Distinct().Count());
        Assert.DoesNotContain(door, floor);
        // A table with chairs facing it, and the plates are on the table, not on chairs or beds.
        var tables = layout.Where(p => p.Role == FixtureRole.Table).Select(p => p.Cell).ToHashSet();
        Assert.NotEmpty(tables);
        foreach (var chair in layout.Where(p => p.Role == FixtureRole.Chair))
            Assert.Contains(new TilePos(chair.Cell.X + dir[chair.Facing].X, chair.Cell.Y + dir[chair.Facing].Y, 4), tables);
        var surfaces = layout.Where(p => p.Role is FixtureRole.Table or FixtureRole.Shelf or FixtureRole.Chest).Select(p => p.Cell).ToHashSet();
        Assert.All(layout.Where(p => p.Role == FixtureRole.Tableware), p => Assert.Contains(p.Cell, surfaces));
        // Comfortable lanterns hang on walls, apart from each other.
        var lamps = layout.Where(p => p.Role == FixtureRole.WallLamp).ToList();
        Assert.Equal(home.Count(Housing.Lighting), lamps.Count);
        for (int i = 0; i < lamps.Count; i++)
        for (int j = i + 1; j < lamps.Count; j++)
            Assert.True(Math.Abs(lamps[i].Cell.X - lamps[j].Cell.X) + Math.Abs(lamps[i].Cell.Y - lamps[j].Cell.Y) >= 2, "lamps bunched together");
        // The residents sleep in the beds.
        Assert.All(home.Fixtures.Where(f => f.Slot == Housing.Bed), f => Assert.Contains(f.Cell, beds.Select(b => b.Cell)));
    }

    [Fact]
    public void WallsAndWindows_RaiseAHome_FineMaterialsMoreThanLogs()
    {
        var sim = FlatSim();
        var home = PaintHome(sim, 4, 4, 7, 6);
        sim.Housing.Install(sim, home, Catalog.Item("wooden_bed"), 1);
        var lit = new Colonist(50, "Lit", new TilePos(1, 1, 4), education: 1); // expects comfortable
        float bare = Housing.Score(home, lit);
        void Walls(int material, bool window)
        {
            for (int x = 4; x <= 7; x++)
            {
                sim.World.SetEdge(new TilePos(x, 3, 4), EdgeInfo.North, EdgeInfo.Make(x == 5 ? EdgeKind.Door : EdgeKind.Wall, material));
                sim.World.SetEdge(new TilePos(x, 6, 4), EdgeInfo.North, EdgeInfo.Make(window && x == 6 ? EdgeKind.Window : EdgeKind.Wall, material));
            }
            for (int y = 4; y <= 6; y++)
            {
                sim.World.SetEdge(new TilePos(3, y, 4), EdgeInfo.East, EdgeInfo.Make(EdgeKind.Wall, material));
                sim.World.SetEdge(new TilePos(7, y, 4), EdgeInfo.East, EdgeInfo.Make(EdgeKind.Wall, material));
            }
            sim.Step(); // housing re-surveys
        }
        Walls(material: 0, window: false); // logs
        float logs = Housing.Score(home, lit);
        Assert.Equal(1f, home.Shell.Enclosure);
        Walls(material: 3, window: false); // stone blocks
        float stone = Housing.Score(home, lit);
        Walls(material: 3, window: true);
        float lightened = Housing.Score(home, lit);
        Assert.True(bare < logs && logs < stone && stone < lightened, $"{bare} < {logs} < {stone} < {lightened}");
        Assert.Contains("stone", home.Shell.Materials);

        // A laid floor and a roof finish it off.
        for (int y = 4; y <= 6; y++)
        for (int x = 4; x <= 7; x++)
        {
            sim.World.SetFloor(new TilePos(x, y, 4), 1);
            sim.World.SetRoof(new TilePos(x, y, 4), 2);
        }
        sim.Step();
        Assert.Equal(1f, home.Shell.Floored);
        Assert.Equal(1f, home.Shell.Covered);
        Assert.True(Housing.Score(home, lit) > lightened + 0.05f);
    }

    [Fact]
    public void BedsPutInAHomeWithNoWallsYet_StillShow_AgainstItsEdge()
    {
        var sim = FlatSim();
        var home = PaintHome(sim, 4, 4, 9, 8); // marked out on open ground
        sim.Step();
        sim.Housing.Install(sim, home, Catalog.Item("straw_pallet"), 3);
        var beds = home.Layout.Where(p => p.Role == FixtureRole.Bed).ToList();
        Assert.Equal(3, beds.Count);
        Assert.All(beds, b => Assert.Contains(b.Cell, home.Room.CellSet));
    }

    [Fact]
    public void IdenticalHomes_AreArrangedDifferently_ButEachTheSameWayEveryTime()
    {
        var sim = FlatSim();
        var a = WalledHouse(sim, 2, 2);
        var b = WalledHouse(sim, 2, 14);
        static IEnumerable<string> Shape(Home h, int y0) => h.Layout.Select(p => $"{p.Role}@{p.Cell.X},{p.Cell.Y - y0},{p.Facing}").Order();
        Assert.NotEqual(Shape(a, 2), Shape(b, 14));
        Assert.Equal(Shape(a, 2), HomeLayout.Arrange(a, sim.World).Select(p => $"{p.Role}@{p.Cell.X},{p.Cell.Y - 2},{p.Facing}").Order());
    }

    [Fact]
    public void ABetterHome_DrawsTheMostEducatedOutOfTheDormitory()
    {
        var sim = FlatSim();
        var dorm = PaintHome(sim, 2, 2, 8, 5);
        sim.Housing.Install(sim, dorm, Catalog.Item("straw_pallet"), 4);
        var hand = sim.AddColonist("Hand", new TilePos(15, 15, 4));
        var sage = sim.AddColonist("Sage", new TilePos(16, 15, 4), education: 2);
        sim.Step();
        Assert.Equal(dorm, hand.Home);
        Assert.Equal(dorm, sage.Home);

        var manor = PaintHome(sim, 2, 12, 6, 15);
        sim.Housing.SetPolicy(manor, Policy(sim, "Manor"));
        sim.Housing.Install(sim, manor, Catalog.Item("canopy_bed"), 1);
        sim.Step();
        Assert.Equal(manor, sage.Home); // the Scholar moves up
        Assert.Equal(dorm, hand.Home);
    }

    [Fact]
    public void ATiredColonist_SleepsInItsBed_AndRestsFasterThanOnTheFloor()
    {
        var sim = FlatSim();
        var home = PaintHome(sim, 4, 4, 7, 6);
        sim.Housing.Install(sim, home, Catalog.Item("wooden_bed"), 1);
        var housed = sim.AddColonist("Cot", new TilePos(15, 15, 4));
        var homeless = sim.AddColonist("Mat", new TilePos(20, 20, 4));
        sim.LeisureEnabled = false; // up again, it stays by its bed
        sim.Step();
        Assert.Equal(home, housed.Home);
        Assert.Null(homeless.Home);
        housed.Rest = homeless.Rest = Needs.Tired - 1;
        Run(sim, 60);
        Assert.Equal(ColonistTask.Sleep, housed.Task);
        Assert.Equal(ColonistTask.Sleep, homeless.Task);
        Run(sim, 1300);
        Assert.Contains(housed.Position, home.Room.Cells);
        Assert.Equal(ColonistTask.None, housed.Task); // up again: a comfortable bed restores a day in ~1200 ticks
        Assert.Equal(ColonistTask.Sleep, homeless.Task); // the floor takes twice as long
    }

    [Fact]
    public void AGoodHome_MakesColonistsHappierAndQuicker()
    {
        var sim = FlatSim();
        var home = PaintHome(sim, 4, 4, 7, 6);
        foreach (var id in new[] { "straw_pallet", "rough_furniture", "wooden_ware", "rushlights", "woven_rug" })
            sim.Housing.Install(sim, home, Catalog.Item(id), id == "straw_pallet" ? 1 : 3); // one bed: one resident
        var housed = sim.AddColonist("In", new TilePos(15, 15, 4));
        var homeless = sim.AddColonist("Out", new TilePos(16, 15, 4));
        sim.Housing.SetPolicy(home, Policy(sim, "Cottage"));
        sim.Items.Drop(new TilePos(20, 20, 4), ItemType.Berries, 200);
        Run(sim, 2); // housing assigns the free bed
        Run(sim, Needs.Day * 4); // mood moves part way each day
        Assert.Equal(home, housed.Home);
        Assert.True(housed.Happiness > homeless.Happiness + 0.3f, $"{housed.Happiness} vs {homeless.Happiness}");
        Assert.True(housed.WorkSpeed > homeless.WorkSpeed);
        // A Literate expects better than humble pieces: the same home pleases them less.
        var scholar = new Colonist(99, "Lit", new TilePos(1, 1, 4), education: 1);
        Assert.True(Housing.Score(home, scholar) < Housing.Score(home, housed));
    }

    [Fact]
    public void TodaysThoughts_AreWhatTheDaysMoodIsMadeOf()
    {
        var sim = FlatSim();
        var home = PaintHome(sim, 4, 4, 7, 6);
        foreach (var id in new[] { "straw_pallet", "rough_furniture", "wooden_ware" })
            sim.Housing.Install(sim, home, Catalog.Item(id), id == "straw_pallet" ? 1 : 3);
        var housed = sim.AddColonist("In", new TilePos(15, 15, 4));
        var homeless = sim.AddColonist("Out", new TilePos(16, 15, 4));
        sim.Housing.SetPolicy(home, Policy(sim, "Cottage"));
        sim.Items.Drop(new TilePos(20, 20, 4), ItemType.Berries, 200);
        var society = sim.Factions[0].Society;
        int days = 0;
        for (int i = 0; i < Needs.Day * 3; i++)
        {
            var (a, b) = (society.Today(sim, housed), society.Today(sim, homeless));
            float wasA = housed.Happiness, wasB = homeless.Happiness;
            sim.Step();
            if (housed.Happiness == wasA) continue;
            days++; // a day turned: mood moved part of the way toward what the thoughts added up to
            Assert.Equal(wasA + (a.Sum - wasA) * Balance.MoodChange, housed.Happiness, 0.02f);
            Assert.Equal(wasB + (b.Sum - wasB) * Balance.MoodChange, homeless.Happiness, 0.02f);
            Assert.True(a.Home > 0 && b.Home == 0, $"home {a.Home} vs {b.Home}");
        }
        Assert.True(days >= 2);
    }

    [Fact]
    public void NewColonists_SettleIn_UnhappyDaysDontCount_UntilTheGraceIsOver()
    {
        var sim = FlatSim();
        for (int i = 0; i < Needs.NeverBelow + 4; i++) sim.AddColonist($"C{i}", new TilePos(2 + i, 2, 4));
        sim.Items.Drop(new TilePos(20, 20, 4), Catalog.Item("bread"), 400); // fed, but homeless
        foreach (var c in sim.Colonists) c.Happiness = 0;
        Run(sim, Needs.Day * (Needs.UnhappyDaysToLeave + 2));
        Assert.Equal(0, sim.Society.Departed); // nobody gives up before homes could be built
        Assert.All(sim.Colonists, c => Assert.Equal(0, c.UnhappyDays));
        Assert.True(Needs.InGrace(sim, sim.Colonists[0]));
        Run(sim, Needs.Day * Balance.MoodGraceDays);
        Assert.False(Needs.InGrace(sim, sim.Colonists[0]));
        Assert.True(sim.Society.Departed > 0, "past the grace, the homeless and unhappy do drift away");
    }

    [Fact]
    public void Unhappiness_ThinsAColony_OneADay_ButNeverBelowAFoundingParty()
    {
        ColonySim Colony(int n)
        {
            var sim = FlatSim();
            for (int i = 0; i < n; i++) sim.AddColonist($"C{i}", new TilePos(2 + i, 2, 4));
            sim.Items.Drop(new TilePos(20, 20, 4), Catalog.Item("bread"), 40); // fed, but homeless and unclothed
            foreach (var c in sim.Colonists) { c.UnhappyDays = Needs.UnhappyDaysToLeave; c.Happiness = 0; c.Joined = -(long)Balance.MoodGraceDays * Balance.Day; } // (long settled: past the grace)
            return sim;
        }
        var small = Colony(Needs.NeverBelow);
        for (int day = 0; day < 3; day++)
        {
            Run(small, Needs.Day);
            Assert.True(small.Colonists.Count >= Needs.NeverBelow, $"{small.Colonists.Count} left on day {day + 1}");
        }
        // (a settler may join and an unhappy colonist leave again: the colony never drops below a founding party)

        var big = Colony(Needs.NeverBelow + 3);
        for (int day = 1; day <= 5; day++)
        {
            int before = big.Society.Departed;
            Run(big, Needs.Day);
            Assert.InRange(big.Society.Departed - before, 0, 1); // one a day at most
            Assert.True(big.Colonists.Count >= Needs.NeverBelow);
        }
        Assert.True(big.Society.Departed >= 3, $"{big.Society.Departed} left"); // (settlers keep coming to a fed colony)
        Assert.Contains(big.Events, e => e.Kind == EventKind.Loss);
    }

    [Fact]
    public void TwoHomesSideBySide_AWallOrDoorBetween_StayTwoHomes()
    {
        // A playtest's homes painted side by side became one 72-cell home, and the walls built between them later
        // never split it: homes are bounded by walls and doors.
        var sim = FlatSim();
        var left = PaintHome(sim, 4, 4, 7, 7);
        var right = PaintHome(sim, 8, 4, 11, 7);
        Assert.Same(left.Room, right.Room); // painted touching, with nothing between: one home
        for (int y = 4; y <= 7; y++)
            sim.World.SetEdge(new TilePos(7, y, 4), EdgeInfo.East, EdgeInfo.Make(y == 5 ? EdgeKind.Door : EdgeKind.Wall, 0));
        Run(sim, 2);
        var a = sim.Rooms.RoomAt(new TilePos(4, 4, 4))!;
        var b = sim.Rooms.RoomAt(new TilePos(11, 7, 4))!;
        Assert.NotSame(a, b);
        Assert.Equal(16, a.Cells.Count);
        Assert.Equal(16, b.Cells.Count);
        Assert.NotNull(sim.Housing.HomeOf(a));
        Assert.NotNull(sim.Housing.HomeOf(b));
        // Painted with the wall already there: two homes from the start.
        var c = PaintHome(sim, 4, 12, 7, 15);
        for (int y = 12; y <= 15; y++) sim.World.SetEdge(new TilePos(7, y, 4), EdgeInfo.East, EdgeInfo.Make(EdgeKind.Wall, 0));
        sim.Step();
        var d = PaintHome(sim, 8, 12, 11, 15);
        Assert.NotSame(c.Room, d.Room);
        // Workshops still join wherever one can walk (a door between two carpentry rooms makes one workshop).
        sim.Rooms.Paint(RoomType.Carpentry, new TilePos(16, 4, 4), new TilePos(18, 6, 4));
        sim.World.SetEdge(new TilePos(18, 5, 4), EdgeInfo.East, EdgeInfo.Make(EdgeKind.Door, 0));
        sim.Rooms.Paint(RoomType.Carpentry, new TilePos(19, 4, 4), new TilePos(21, 6, 4));
        Assert.Same(sim.Rooms.RoomAt(new TilePos(16, 4, 4)), sim.Rooms.RoomAt(new TilePos(21, 6, 4)));
    }

    [Fact]
    public void AHomeGivenToAColonist_IsTheirsAlone_UntilTakenBack()
    {
        var sim = FlatSim();
        var home = PaintHome(sim, 4, 4, 7, 6); // a cottage for three
        StockCottage(sim, new TilePos(4, 20, 4), 6);
        var people = Enumerable.Range(0, 3).Select(i => sim.AddColonist($"C{i}", new TilePos(10 + i, 10, 4))).ToList();
        Run(sim, 3000);
        Assert.Equal(3, home.Residents.Count);

        var owner = people[2];
        Assert.Contains("C2's", new Commands.AssignHome(new TilePos(5, 5, 4), owner.Id).Apply(sim));
        Assert.Equal([owner], home.Residents);
        Assert.Same(home, owner.Home);
        Assert.Equal(2, people.Count(c => c.Home == null)); // the others lodge elsewhere: here there is nowhere
        Assert.Equal(0, sim.Housing.FreeBeds);

        new Commands.AssignHome(new TilePos(5, 5, 4), -1).Apply(sim);
        Assert.Equal(3, home.Residents.Count);
    }

    [Fact]
    public void ANoble_WantsAFinerHome_OfTheirOwn()
    {
        var sim = FlatSim();
        var home = PaintHome(sim, 4, 4, 7, 6); // 12 cells, humble pieces
        StockCottage(sim, new TilePos(4, 20, 4), 6);
        var people = Enumerable.Range(0, 3).Select(i => sim.AddColonist($"C{i}", new TilePos(10 + i, 10, 4))).ToList();
        Run(sim, 3000);
        var c = home.Residents[0];
        float plain = Housing.Score(home, c, 0), knight = Housing.Score(home, c, 1), baron = Housing.Score(home, c, 2);
        Assert.True(knight < plain, $"a first-tier noble expects comfortable pieces ({knight} vs {plain})");
        Assert.True(baron < knight * 0.6f, $"a second-tier noble wants no lodgers ({baron} vs {knight})");
        Assert.Null(Housing.Beneath(home, c, 0));
        Assert.Contains("lodgers", Housing.Beneath(home, c, 2));
    }
}
