using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.World;

namespace Colony.Core.Tests;

public class FamilyTests
{
    private static ColonySim FlatSim(int size = 40)
    {
        var w = new VoxelWorld(size, size, 16);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w);
        sim.Items.Drop(new TilePos(35, 35, 4), Catalog.Item("bread"), 400); // well fed: food is not what these test
        sim.Items.Drop(new TilePos(35, 30, 4), Catalog.Item("straw_pallet"), 20); // nor beds wearing out over the months
        sim.Society.SettlersCome = false; // only home-grown colonists here (settlers would take the free beds first)
        return sim;
    }

    private static Home Cottage(ColonySim sim, int x0, int y0, int beds)
    {
        sim.Rooms.Paint(Catalog.Home, new TilePos(x0, y0, 3), new TilePos(x0 + 3, y0 + 3, 3)); // 16 cells
        sim.Step();
        var home = sim.Housing.HomeOf(sim.Rooms.RoomAt(new TilePos(x0, y0, 4))!)!;
        sim.Housing.Install(sim, home, Catalog.Item("straw_pallet"), beds);
        return home;
    }

    // Sex is the genes' lowest bit (Faces.Gene.Sex): weddings are mostly a man and a woman, and only they have children.
    private static Colonist Woman(Colonist c) { c.Genes |= 1; return c; }
    private static Colonist Man(Colonist c) { c.Genes &= ~1UL; return c; }

    private static void Days(ColonySim sim, int days)
    {
        for (int i = 0; i < days * Needs.Day; i++) sim.Step();
    }

    private static int RunUntil(ColonySim sim, Func<bool> done, int maxDays)
    {
        for (int d = 1; d <= maxDays; d++)
        {
            Days(sim, 1);
            if (done()) return d;
        }
        return -1;
    }

    [Fact]
    public void TwoSingles_Marry_WhenAHomeOfTheirOwnStandsReady_AndMoveInTogether()
    {
        var sim = FlatSim();
        var home = Cottage(sim, 4, 4, beds: 3);
        var a = Woman(sim.AddColonist("Ann", new TilePos(20, 20, 4)));
        var b = Man(sim.AddColonist("Bo", new TilePos(21, 20, 4)));
        Assert.True(RunUntil(sim, () => a.Spouse != null, 45) > 0, "they marry");
        Assert.Equal(b, a.Spouse);
        Assert.Equal(a, b.Spouse);
        Assert.Equal(a.Household, b.Household);
        Assert.True(a.InFamily && b.InFamily);
        Assert.Equal(a.Household, home.Family);
        Assert.Equal(home, a.Home);
        Assert.Equal(home, b.Home);
        Assert.Contains(sim.Events, e => e.Kind == EventKind.Good && e.Subject == a.Id && e.Text.Contains(b.Name));
    }

    [Fact]
    public void ACoupleWontClaimABigHome_ItsBedsStayForSettlers()
    {
        // The second agent playtest: couples claimed 6- and 7-bed homes, kept the spare beds for children not yet born,
        // and settlers stopped coming. Family homes are now 4 beds at most.
        var sim = FlatSim();
        sim.Rooms.Paint(Catalog.Home, new TilePos(4, 4, 3), new TilePos(11, 9, 3)); // 48 cells
        sim.Step();
        var big = sim.Housing.HomeOf(sim.Rooms.RoomAt(new TilePos(4, 4, 4))!)!;
        sim.Housing.Install(sim, big, Catalog.Item("straw_pallet"), 7);
        Assert.True(big.Beds > Balance.FamilyHomeMaxBeds, $"beds {big.Beds}");
        var a = Woman(sim.AddColonist("Ann", new TilePos(20, 20, 4)));
        Man(sim.AddColonist("Bo", new TilePos(21, 20, 4)));
        Days(sim, 20);
        Assert.Null(a.Spouse);
        Assert.Equal(0, big.Family);
        Cottage(sim, 20, 4, beds: 3); // a family-sized home: now they marry into it
        Assert.True(RunUntil(sim, () => a.Spouse != null, 45) > 0);
        Assert.Equal(0, big.Family);
    }

    [Fact]
    public void NoWedding_WhileSettlersFillEveryHome()
    {
        var sim = FlatSim();
        var home = Cottage(sim, 4, 4, beds: 3);
        for (int i = 0; i < 3; i++) sim.AddColonist($"S{i}", new TilePos(20 + i, 20, 4));
        Days(sim, 8);
        Assert.All(sim.Colonists, c => Assert.Null(c.Spouse));
        Assert.Equal(0, home.Family);
        Assert.Equal(3, home.Residents.Count); // three settlers lodge there; the home is taken
    }

    [Fact]
    public void Settlers_TakeAFreeHomeBeforeACoupleCanMarryIntoIt()
    {
        var sim = FlatSim();
        sim.Society.SettlersCome = true;
        var a = Woman(sim.AddColonist("Ann", new TilePos(20, 20, 4)));
        Man(sim.AddColonist("Bo", new TilePos(21, 20, 4)));
        Days(sim, Balance.FirstSettlerDay - 1); // no home yet: nobody can marry
        var home = Cottage(sim, 4, 4, beds: 3);
        Days(sim, 1);
        Assert.Equal(3, home.Residents.Count); // a settler came with the first wave and took the spare bed
        Days(sim, 6);
        Assert.Null(a.Spouse);
        Assert.Equal(0, home.Family);
        Assert.True(sim.Society.SettlersArrived >= 1);
    }

    [Fact]
    public void ACouple_HasChildrenUntilTheirHomeIsFull_ChildrenDontWork_AndGrowUpAtHome()
    {
        var sim = FlatSim();
        var home = Cottage(sim, 4, 4, beds: 4);
        var a = Woman(sim.AddColonist("Ann", new TilePos(20, 20, 4)));
        var b = Man(sim.AddColonist("Bo", new TilePos(21, 20, 4)));
        Assert.True(RunUntil(sim, () => a.Spouse != null, 45) > 0);
        Assert.True(RunUntil(sim, () => sim.Colonists.Any(c => c.IsChild), 80) > 0, "a child");
        // Children don't work: a dig waits for the grown-ups (who are kept busy elsewhere: there are none).
        var first = sim.Colonists.Single(c => c.IsChild);
        sim.Designations.Designate(new TilePos(30, 30, 3));
        a.Spouse!.Satiety = a.Satiety = Needs.FullSatiety * 3;
        Days(sim, 1);
        if (first.IsChild) Assert.NotEqual(ColonistTask.Designation, first.Task);
        sim.Designations.Cancel(new TilePos(30, 30, 3));

        Assert.True(RunUntil(sim, () => sim.Society.Births == 2, 80) > 0, "two children: four beds");
        var kids = sim.Colonists.Where(c => c.Household == a.Household && c != a && c != b).ToList();
        Assert.Equal(2, kids.Count);
        Assert.All(kids, k => Assert.Equal(home, k.Home));
        Days(sim, 20);
        Assert.Equal(2, sim.Society.Births); // the home is full (grown children still live there): no more
        Assert.True(home.Residents.Count == 4 || RunUntil(sim, () => home.Residents.Count == 4, 2) > 0, "all four at home (a worn pallet is replaced from the spares within a day or two)");

        Assert.True(RunUntil(sim, () => kids.All(k => !k.IsChild), Needs.ChildDays + 2) > 0, "they grow up");
        // (A pallet may have worn out that very day: it is replaced from the spares before anyone has to move out.)
        Assert.True(home.Beds >= 4 || RunUntil(sim, () => home.Beds >= 4, 2) > 0, "worn beds replaced");
        Assert.All(kids, k => Assert.Equal(home, k.Home)); // and still live at home
        Assert.Contains(sim.Events, e => e.Kind == EventKind.Good && kids.Any(k => k.Id == e.Subject));
    }

    [Fact]
    public void GrownSiblings_NeverMarryEachOther_ButMarryOutWhenAHomeIsFree()
    {
        var sim = FlatSim();
        var home = Cottage(sim, 4, 4, beds: 4);
        var a = Woman(sim.AddColonist("Ann", new TilePos(20, 20, 4)));
        Man(sim.AddColonist("Bo", new TilePos(21, 20, 4)));
        Assert.True(RunUntil(sim, () => sim.Society.Births == 2, 120) > 0);
        var kids = sim.Colonists.Where(c => c.Household == a.Household && c != a && c.Spouse != a).ToList();
        Assert.True(RunUntil(sim, () => kids.All(k => !k.IsChild), Needs.ChildDays + 2) > 0);

        var second = Cottage(sim, 20, 4, beds: 2);
        Days(sim, 6);
        Assert.All(kids, k => Assert.NotEqual(kids.First(o => o != k), k.Spouse)); // siblings: never
        Assert.Equal(0, second.Family);

        // An outsider arrives: one of the grown children marries them and they take the new home.
        var outsider = sim.AddColonist("Out", new TilePos(25, 25, 4));
        if (Faces.IsFemale(kids[0].Genes)) Man(outsider); else Woman(outsider);
        Assert.True(RunUntil(sim, () => outsider.Spouse != null, 45) > 0);
        Assert.Contains(outsider.Spouse!, kids);
        Assert.Equal(outsider.Household, second.Family);
        Assert.Equal(second, outsider.Spouse!.Home);
        Assert.NotEqual(a.Household, outsider.Spouse!.Household); // a new family
    }

    [Fact]
    public void Families_StayTogether_OnlySinglesEverLeave()
    {
        var sim = FlatSim();
        Cottage(sim, 4, 4, beds: 2);
        var a = Woman(sim.AddColonist("Ann", new TilePos(20, 20, 4)));
        var b = Man(sim.AddColonist("Bo", new TilePos(21, 20, 4)));
        Assert.True(RunUntil(sim, () => a.Spouse != null, 45) > 0);
        for (int i = 0; i < Needs.NeverBelow + 2; i++) sim.AddColonist($"S{i}", new TilePos(5 + i, 30, 4));
        foreach (var c in sim.Colonists) { c.UnhappyDays = Needs.UnhappyDaysToLeave + 1; c.Happiness = 0; c.Joined = -(long)Balance.MoodGraceDays * Balance.Day; }
        Days(sim, 3);
        Assert.Contains(a, sim.Colonists);
        Assert.Contains(b, sim.Colonists);
        Assert.True(sim.Society.Departed > 0, "unhappy singles did leave");
    }

    [Fact]
    public void TwoWomen_RarelyMarry_AndHaveNoChildren()
    {
        // Over many homes and days, weddings between two women are rare (a man and a woman are always matched).
        int weddings = 0, sameSex = 0;
        for (int trial = 0; trial < 12; trial++)
        {
            var sim = FlatSim();
            Cottage(sim, 4, 4, beds: 3);
            var a = Woman(sim.AddColonist($"Ann{trial}", new TilePos(20, 20, 4)));
            var b = Woman(sim.AddColonist($"Bea{trial}", new TilePos(21, 20, 4)));
            for (int i = 0; i < trial; i++) sim.Step(); // a different day each trial
            if (RunUntil(sim, () => a.Spouse != null, 30) > 0) sameSex++;
            weddings++;
        }
        Assert.True(sameSex <= 4, $"{sameSex} of {weddings} pairs of women married within a month");

        // Married anyway (as old saves may hold): no children, however long they wait.
        var s = FlatSim();
        var home = Cottage(s, 4, 4, beds: 4);
        var x = Woman(s.AddColonist("Xan", new TilePos(20, 20, 4)));
        var y = Woman(s.AddColonist("Yul", new TilePos(21, 20, 4)));
        x.Spouse = y;
        y.Spouse = x;
        x.Household = y.Household = s.NewFamily();
        s.Housing.Claim(home, x.Household);
        Days(s, 60);
        Assert.Equal(0, s.Society.Births);
    }

    [Fact]
    public void AChildIsBornToItsMother_WhoeverHasTheLowerId()
    {
        var sim = FlatSim();
        Cottage(sim, 4, 4, beds: 4);
        var dad = Man(sim.AddColonist("Dag", new TilePos(20, 20, 4)));
        var mum = Woman(sim.AddColonist("Mae", new TilePos(21, 20, 4)));
        Assert.True(RunUntil(sim, () => sim.Society.Births > 0, 120) > 0);
        Assert.Contains(sim.Events, e => e.Kind == EventKind.Good && e.Text.Contains("Mae") && e.Text.Contains("Dag"));
    }

    [Fact]
    public void OneColonistStarvingFarOut_DoesntStopEveryBirth()
    {
        // A big colony nearly always has someone briefly empty somewhere: that alone stopped every birth (a playtest
        // had none in 66 days). A tenth starving does, as it keeps settlers away.
        var sim = FlatSim();
        var home = Cottage(sim, 4, 4, beds: 4);
        var a = Woman(sim.AddColonist("Ann", new TilePos(20, 20, 4)));
        var b = Man(sim.AddColonist("Bo", new TilePos(21, 20, 4)));
        // Married already, with the cottage theirs (the hands would otherwise lodge in it: a wedding needs a free home).
        a.Spouse = b;
        b.Spouse = a;
        a.Household = b.Household = sim.NewFamily();
        sim.Housing.Claim(home, a.Household);
        for (int i = 0; i < 9; i++) sim.AddColonist($"Hand{i}", new TilePos(20 + i, 24, 4));
        sim.Items.Drop(new TilePos(36, 35, 4), Catalog.Item("bread"), 2000); // a dozen mouths
        // A sealed pocket with no food in it: whoever is in there starves.
        var pocket = new TilePos(30, 4, 4);
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        for (int z = 4; z <= 5; z++)
            if (dx != 0 || dy != 0 || z == 5) sim.World.Set(pocket.X + dx, pocket.Y + dy, z, TileType.Stone);
        int n = 0;
        bool born = false;
        for (int d = 0; d < 120 && !born; d++)
        {
            if (!sim.Colonists.Any(c => c.Position == pocket)) sim.AddColonist($"Lost{n++}", pocket).Satiety = 0;
            Days(sim, 1);
            Assert.True(sim.Colonists.Count(c => c.Starving) <= 1, $"day {d}: {string.Join(", ", sim.Colonists.Where(c => c.Starving).Select(c => $"{c.Name} at {c.Position}"))}; bread {sim.Items.UnitsOf(Catalog.Item("bread"))}");
            born = sim.Society.Births > 0;
        }
        Assert.NotNull(a.Spouse);
        Assert.True(born, $"a child is born though one colonist far out is starving (married: {a.Spouse?.Name}, marriages {sim.Society.Marriages}, home {a.Home?.Name})");
    }
}
