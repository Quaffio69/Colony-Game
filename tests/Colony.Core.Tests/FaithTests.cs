using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Lore;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Faith (<see cref="Faith"/>; docs/design/culture.md, Faith): the pantheon, believers, temples dedicated to known
/// gods, their pull, sacrifices, favour and the hidden boons.</summary>
public class FaithTests
{
    private static (GameSettings Settings, ColonySim Sim) Colony(int seed = 8, int colonists = 7)
    {
        var settings = new GameSettings(Seed: seed, Width: 96, Depth: 96, Height: 48, Colonists: colonists, Colonies: 1);
        var sim = settings.Create();
        for (int i = 0; i < 3; i++) sim.Step();
        return (settings, sim);
    }

    /// <summary>A flat field (ground at level 4), no colonists, a temple with an altar and a crate, and the pantheon of seed 0.</summary>
    private static (ColonySim Sim, Room Temple, TilePos At) Field()
    {
        var w = new VoxelWorld(96, 64, 16);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 96; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w);
        sim.Factions[0].Landing = new TilePos(2, 32, 0);
        sim.Rooms.InstantBuild = true;
        sim.Factions[0].Folk.ArrivalsCome = false;
        sim.Faith.Roll(0);
        sim.Rooms.Paint(Catalog.CultureById("temple").Room, new TilePos(40, 10, 4), new TilePos(45, 15, 4), 0);
        sim.Step();
        var temple = sim.Rooms.RoomAt(new TilePos(40, 10, 4))!;
        Assert.NotNull(sim.Rooms.Place(Catalog.Part("temple.altar"), new TilePos(41, 11, 4), false));
        Assert.NotNull(sim.Rooms.Place(PartType.InputCrate, new TilePos(44, 14, 4), false));
        sim.Step();
        return (sim, temple, new TilePos(43, 13, 4));
    }

    private static Colonist Add(ColonySim sim, string name, int x, int y) => sim.AddColonist(name, new TilePos(x, y, 4), noNeeds: true);

    /// <summary>Moves the clock on without stepping the world (the faith's day is called by hand in these tests).</summary>
    private static void Run(ColonySim sim, int ticks) => sim.SkipTicks(ticks);

    [Fact]
    public void TheData_HasEightGods_NamedForTheirRealms_PerRace()
    {
        Assert.Equal(Faith.DomainCount, Faith.Gods.Count);
        foreach (var g in Faith.Gods)
        {
            Assert.NotEmpty(g.Sacrifices);
            Assert.NotEqual("", g.Realm);
            Assert.NotEqual("", g.Omen);
        }
        var forge = Faith.Def(Domain.Forge);
        Assert.Equal("the Forge-Father", forge.NameIn(0));
        Assert.Equal("the Prime Engine", forge.NameIn(1));
        Assert.Equal("the Ember Under the Wave", forge.NameIn(2));
        Assert.Equal("the Grey Ferryman", Faith.Def(Domain.Death).Name);
        Assert.True(forge.FavourOf(Catalog.Item("steel")) > 0);
        Assert.Equal(0, forge.FavourOf(Catalog.Item("bread")));
    }

    [Fact]
    public void ThePantheon_IsSixToEightDistinctGods_RolledFromTheSeed()
    {
        var a = new Faith();
        var b = new Faith();
        var counts = new HashSet<int>();
        for (int seed = 0; seed < 40; seed++)
        {
            a.Roll(seed);
            b.Roll(seed);
            Assert.Equal(a.Pantheon, b.Pantheon);
            Assert.InRange(a.Pantheon.Count, Balance.PantheonMin, Balance.PantheonMax);
            Assert.Equal(a.Pantheon.Count, a.Pantheon.Distinct().Count());
            for (int g = 0; g < a.Pantheon.Count; g++) Assert.Equal(g, a.GodOf(a.Pantheon[g]));
            counts.Add(a.Pantheon.Count);
        }
        Assert.True(counts.Count > 1, "pantheons differ in size between worlds");
    }

    [Fact]
    public void Founders_EachHoldAGod_AndTheColonyKnowsOnlyTheGodsItsPeopleBrought()
    {
        var (_, sim) = Colony();
        var people = sim.Colonists.Where(c => c.Faction == 0 && Faith.Believes(c)).ToList();
        Assert.NotEmpty(people);
        var held = new HashSet<int>();
        foreach (var c in people)
        {
            var b = sim.Faith.BeliefOf(c.Id);
            Assert.NotNull(b);
            Assert.True(sim.Faith.IsGod(b!.Value.God));
            held.Add(b.Value.God);
        }
        Assert.Equal(held.OrderBy(g => g), sim.Faith.KnownGods(0));
        Assert.True(held.Count < sim.Faith.Pantheon.Count, "a colony of a few founders lacks worshippers of some gods");
    }

    [Fact]
    public void ATemple_IsDedicatedOnlyToAKnownGod_TakesItsName_AndTurningItCastsOutItsOfferings()
    {
        var (sim, temple, at) = Field();
        var a = Add(sim, "Ada", 50, 50);
        sim.Faith.SetBelief(a.Id, 0, 50);
        sim.Faith.Day(sim, 0); // learns the god Ada holds
        Assert.True(sim.Faith.Known(0, 0));
        int unknown = Enumerable.Range(0, sim.Faith.Pantheon.Count).First(g => !sim.Faith.Known(0, g));
        Assert.Contains("never heard", sim.Commands.Execute(new Dedicate(at, unknown)));
        Assert.Equal(-1, sim.Faith.DedicationOf(temple.Id));

        Assert.StartsWith("Dedicated to", sim.Commands.Execute(new Dedicate(at, 0)));
        Assert.Equal(0, sim.Faith.DedicationOf(temple.Id));
        Assert.EndsWith(sim.Faith.NameOf(0, 0), temple.Name);
        Assert.Contains(sim.Chronicle.All, e => e.Kind == ChronicleKind.Faith && e.Title.Contains(temple.Name));
        Assert.Contains("already", sim.Commands.Execute(new Dedicate(at, 0)));
        Assert.Equal("No temple there", sim.Commands.Execute(new Dedicate(new TilePos(5, 5, 4), 0)));

        // Its crates now ask for its god's offerings.
        sim.Step();
        Assert.Contains(temple.HallWants, w => sim.Faith.God(0).FavourOf(w.Item) > 0);

        // Turned to another known god: the store is emptied.
        var b = Add(sim, "Bryn", 52, 50);
        sim.Faith.SetBelief(b.Id, 1, 50);
        sim.Faith.Day(sim, 0);
        Rooms.AddCulture(temple, 20);
        Assert.StartsWith("Dedicated to", sim.Commands.Execute(new Dedicate(at, 1)));
        Assert.Equal(0, temple.Store);
        Assert.EndsWith(sim.Faith.NameOf(1, 0), temple.Name);
        sim.Commands.Execute(new Dedicate(at, -1));
        Assert.Equal(-1, sim.Faith.DedicationOf(temple.Id));
        Assert.Null(temple.Title);
    }

    [Fact]
    public void ATemple_DrawsItsSphereToItsGod_ItsBelieversGrowDevout_OthersConvert()
    {
        var (sim, temple, at) = Field();
        var near = Add(sim, "Near", 47, 12); // homeless: their own spot counts
        var faithful = Add(sim, "Faithful", 46, 13);
        var far = Add(sim, "Far", 90, 60);
        sim.Faith.SetBelief(near.Id, 1, 30);
        sim.Faith.SetBelief(faithful.Id, 0, 30);
        sim.Faith.SetBelief(far.Id, 1, 30);
        sim.Faith.Day(sim, 0);
        sim.Commands.Execute(new Dedicate(at, 0));
        var site = sim.Factions[0].Folk.Sites.FirstOrDefault(s => s.Room == temple);
        Assert.True(site is { Reach: > 0 }, "the temple's altar gives it a sphere");
        for (int d = 0; d < 40; d++) sim.Faith.Day(sim, 0); // (long enough even for one who holds out)
        Assert.Equal(0, sim.Faith.BeliefOf(near.Id)!.Value.God);
        Assert.True(sim.Faith.BeliefOf(faithful.Id)!.Value.Devotion > 60);
        Assert.Equal(new Belief(1, Balance.DevotionRest), sim.Faith.BeliefOf(far.Id)); // out of reach: unmoved, settled to habit
        Assert.Equal(0, sim.Faith.Favoured(0));
    }

    [Fact]
    public void Sacrifices_BurnTheGodsOfferings_ForFavourAndOfferings_AndFavourFades()
    {
        var (sim, temple, at) = Field();
        var a = Add(sim, "Ada", 80, 50);
        sim.Faith.SetBelief(a.Id, 0, 30);
        sim.Faith.Day(sim, 0);
        sim.Commands.Execute(new Dedicate(at, 0));
        var offering = sim.Faith.God(0).Sacrifices.MaxBy(s => s.Favour);
        sim.Items.Drop(new TilePos(44, 14, 4), offering.Item, 10);
        sim.Faith.Day(sim, 0);
        Assert.True(sim.Items.TryGet(new TilePos(44, 14, 4), out var pile));
        Assert.Equal(10 - Balance.SacrificePerDay, pile.Count);
        Assert.Equal(Balance.SacrificePerDay * Balance.SacrificeOfferings, temple.Store);
        var d = sim.Faith.Pantheon[0];
        float boon = sim.Faith.Boon(0, d);
        Assert.True(boon > 0, "sacrifices buy favour, and favour a boon");
        // With no more offerings the favour fades day by day.
        sim.Items.Consume(new TilePos(44, 14, 4), 100);
        for (int i = 0; i < 30; i++) sim.Faith.Day(sim, 0);
        Assert.True(sim.Faith.Boon(0, d) < boon);
    }

    [Fact]
    public void WidespreadWorshipAndFavour_GiveTheGodsDomainAHiddenBoon_WithAnOmen()
    {
        var (sim, _, _) = Field();
        var people = new List<Colonist>();
        for (int i = 0; i < 6; i++) people.Add(Add(sim, $"P{i}", 60 + i, 50));
        int war = sim.Faith.GodOf(Domain.War);
        if (war < 0) { sim.Faith.Roll(Enumerable.Range(1, 99).First(s => { var f = new Faith(); f.Roll(s); return f.GodOf(Domain.War) >= 0; })); war = sim.Faith.GodOf(Domain.War); }
        Assert.Equal(1f, sim.Faith.StrikeRate(0));
        foreach (var c in people) sim.Faith.SetBelief(c.Id, war, 90);
        sim.Faith.ReckonNow(sim, 0);
        float worshipOnly = sim.Faith.Boon(0, Domain.War);
        Assert.InRange(worshipOnly, 0.4f, Balance.BoonWorship + 0.001f);
        sim.Faith.SetFavour(0, war, Balance.FavourMax);
        sim.Faith.ReckonNow(sim, 0);
        Assert.Equal(1f, sim.Faith.Boon(0, Domain.War));
        Assert.Equal(1 + Balance.WarBoon, sim.Faith.StrikeRate(0), 0.0001f);
        Assert.Equal(1f, sim.Faith.WorkRate(0)); // only its own domain
        Assert.Contains(sim.Events, e => e.Text.Contains("An omen"));
        Assert.Equal("generous", sim.Faith.Regard(0, war));

        // A divided colony (no god past a third, lukewarm) gets nothing from worship alone.
        sim.Faith.SetFavour(0, war, 0);
        for (int i = 0; i < people.Count; i++) sim.Faith.SetBelief(people[i].Id, i % sim.Faith.Pantheon.Count, 30);
        sim.Faith.ReckonNow(sim, 0);
        for (int g = 0; g < sim.Faith.Pantheon.Count; g++) Assert.Equal(0f, sim.Faith.Boon(0, sim.Faith.Pantheon[g]));
        Assert.Contains(sim.Events, e => e.Text.Contains("turned away"));
    }

    /// <summary>A field whose pantheon has a god of death, its temple dedicated to it, a hall of 100 folk, one champion
    /// holding that god and one holding another.</summary>
    private static (ColonySim Sim, Room Temple, TilePos At, int Death, Colonist Holder, Colonist Other) DeathTemple()
    {
        var (sim, temple, at) = Field();
        sim.Faith.Roll(Enumerable.Range(0, 99).First(s => { var f = new Faith(); f.Roll(s); return f.GodOf(Domain.Death) >= 0 && f.Pantheon.Count > 1; }));
        int death = sim.Faith.GodOf(Domain.Death);
        sim.Rooms.Paint(Catalog.Hall, new TilePos(10, 10, 4), new TilePos(19, 19, 4), 0);
        sim.Step();
        sim.Factions[0].Folk.DistrictOf(sim.Rooms.RoomAt(new TilePos(10, 10, 4))!)!.Units = 100 * Folk.Unit;
        var holder = Add(sim, "Holder", 80, 50);
        var other = Add(sim, "Other", 82, 50);
        sim.Faith.SetBelief(holder.Id, death, 50);
        sim.Faith.SetBelief(other.Id, (death + 1) % sim.Faith.Pantheon.Count, 50);
        sim.Faith.Day(sim, 0);
        Assert.StartsWith("Dedicated to", sim.Commands.Execute(new Dedicate(at, death)));
        return (sim, temple, at, death, holder, other);
    }

    [Fact]
    public void TheGodOfDeath_AsksForFolk_AndGivenThem_IsSated_AsksForMore_AndFrightensTheOthers()
    {
        Assert.True(Faith.Def(Domain.Death).WantsFolk);
        Assert.Equal(1, Faith.Gods.Count(g => g.WantsFolk));
        var (sim, temple, at, death, holder, other) = DeathTemple();
        Assert.Equal("no god asks anything at this temple", sim.Faith.Answer(sim, 0, temple, true));
        sim.Faith.Day(sim, 0);
        var ask = sim.Faith.DemandOf(0);
        Assert.NotNull(ask);
        Assert.Equal((death, temple.Id, Balance.FolkDemand[0]), (ask!.Value.God, ask.Value.Temple, ask.Value.Count));
        Assert.Contains(sim.Events, e => e.Text.Contains("asks for 3"));

        int before = sim.Factions[0].Folk.Housed;
        Assert.Equal("The folk are given", sim.Commands.Execute(new AnswerGod(at, true)));
        Assert.Equal(before - 3, sim.Factions[0].Folk.Housed);
        Assert.Null(sim.Faith.DemandOf(0));
        Assert.Equal((1, 0), sim.Faith.FolkAnswers(0));
        Assert.Contains(sim.Chronicle.All, e => e.Kind == ChronicleKind.Faith && e.Weight == 2 && e.Title.StartsWith("The First Offering"));
        Assert.Equal(0f, sim.Faith.Dread(sim, holder));
        Assert.Equal(-Balance.FolkDread, sim.Faith.Dread(sim, other));

        // Sated: its favour holds while the dread passes.
        for (int d = 0; d < Balance.FolkDreadDays + 1; d++) { sim.Faith.Day(sim, 0); Run(sim, Balance.Day); }
        Assert.Equal(0f, sim.Faith.Dread(sim, other));
        Assert.True(sim.Faith.Boon(0, Domain.Death) >= Balance.BoonFavour - 0.01f, "a god given folk keeps its favour while sated");

        // It asks again, for more.
        for (int d = 0; d < Balance.FolkDemandEveryDays && sim.Faith.DemandOf(0) == null; d++) { Run(sim, Balance.Day); sim.Faith.Day(sim, 0); }
        Assert.Equal(Balance.FolkDemand[1], sim.Faith.DemandOf(0)!.Value.Count);
    }

    [Fact]
    public void Refused_OrUnanswered_TheGodOfDeathIsAngered_AndItsFavourLost()
    {
        var (sim, temple, at, death, _, _) = DeathTemple();
        sim.Faith.SetFavour(0, death, 90);
        sim.Faith.Day(sim, 0);
        Assert.Equal("The god is refused", sim.Commands.Execute(new AnswerGod(at, false)));
        Assert.Equal((0, 1), sim.Faith.FolkAnswers(0));
        sim.Faith.ReckonNow(sim, 0);
        Assert.True(sim.Faith.Boon(0, Domain.Death) < 0.3f, "its favour is gone (only a little worship is left)");
        Assert.Contains(sim.Chronicle.All, e => e.Title.StartsWith("The Refusal"));

        // Unanswered past its day: refused all the same.
        for (int d = 0; d < 20 && sim.Faith.DemandOf(0) == null; d++) { Run(sim, Balance.Day); sim.Faith.Day(sim, 0); }
        Assert.NotNull(sim.Faith.DemandOf(0));
        Assert.Equal(Balance.FolkDemand[0], sim.Faith.DemandOf(0)!.Value.Count); // refusals don't raise the asking
        for (int d = 0; d <= Balance.FolkDemandWaitDays; d++) { Run(sim, Balance.Day); sim.Faith.Day(sim, 0); }
        Assert.Null(sim.Faith.DemandOf(0));
        Assert.Equal((0, 2), sim.Faith.FolkAnswers(0));
        // Turned to another god, a temple's asking lapses.
        for (int d = 0; d < 20 && sim.Faith.DemandOf(0) == null; d++) { Run(sim, Balance.Day); sim.Faith.Day(sim, 0); }
        int other = sim.Faith.KnownGods(0).First(g => g != death);
        sim.Commands.Execute(new Dedicate(at, other));
        Assert.Null(sim.Faith.DemandOf(0));
    }

    [Fact]
    public void ANewcomer_IsGivenAFaith_AtTheDaysTurn_AndADeathTakesItAway()
    {
        var (_, sim) = Colony();
        var c = sim.AddColonist("Newcomer", sim.Colonists[0].Position, faction: 0);
        sim.Step();
        Assert.Null(sim.Faith.BeliefOf(c.Id));
        sim.Faith.Day(sim, 0);
        Assert.NotNull(sim.Faith.BeliefOf(c.Id));
        Assert.True(sim.Faith.Known(0, sim.Faith.BeliefOf(c.Id)!.Value.God));
        sim.Faith.Died(c);
        Assert.Null(sim.Faith.BeliefOf(c.Id));
    }

    [Fact]
    public void Faith_SurvivesASnapshot()
    {
        var (settings, sim) = Colony();
        var c = sim.Colonists.First(x => Faith.Believes(x));
        sim.Faith.SetBelief(c.Id, sim.Faith.Pantheon.Count - 1, 77);
        sim.Faith.SetFavour(0, 0, 33);
        sim.Faith.Day(sim, 0);
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(sim.Faith.Hash(), loaded.Faith.Hash());
        Assert.Equal(sim.Faith.Pantheon, loaded.Faith.Pantheon);
        Assert.Equal(sim.Faith.BeliefOf(c.Id), loaded.Faith.BeliefOf(c.Id));
        Assert.Equal(sim.Faith.KnownGods(0), loaded.Faith.KnownGods(0));
    }
}
