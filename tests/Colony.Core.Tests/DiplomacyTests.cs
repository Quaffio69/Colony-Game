using Colony.Core.Civs;
using Colony.Core.Commands;
using Colony.Core.Items;
using Colony.Core.Net;
using Colony.Core.Trade;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>The world's other peoples, layer 4: regard, pacts, envoys; and their sites' roads, paved only between buildings.</summary>
public class DiplomacyTests(ITestOutputHelper output)
{
    private static GameSettings World(int seed, CivSettings civs, int size = 256) =>
        new(Seed: seed, Width: size, Depth: size, Height: 96, Colonists: 3, Colonies: 1) { Civs = civs };

    private static (GameSettings Settings, ColonySim Sim, Civilization Civ) Make(int seed = 31)
    {
        var settings = World(seed, new CivSettings(2, CivDifficulty.Normal, CivHistory.Young, Wild: 2));
        var sim = settings.Create();
        var civ = sim.Civs.All.First(c => !c.Wild);
        civ.Ensure(sim.Factions.Count);
        return (settings, sim, civ);
    }

    [Fact]
    public void Pacts_AreAgreedByOpinion_LowerPrices_AndEndingOrInsultingCoolsThem()
    {
        var (_, sim, civ) = Make();
        civ.Warmth = 0;
        civ.Regard[0] = 0;
        civ.Grudge[0] = 0;
        int baseline = civ.Opinion(sim, 0);
        // Set them to neutral, short of friendly: a border pact yes, a trade pact not yet.
        civ.Warmth = -baseline;
        output.WriteLine($"{civ.Name}: opinion {civ.Opinion(sim, 0)}");
        Assert.Contains("decline", sim.Commands.Execute(new Parley(civ.Id, DiploAct.ProposeTrade)));
        Assert.Contains("agree", sim.Commands.Execute(new Parley(civ.Id, DiploAct.ProposeBorders)));
        Assert.True(Diplomacy.Has(sim, 0, civ.Faction, CivPact.Borders));
        Assert.True(Diplomacy.Has(sim, civ.Faction, 0, CivPact.Borders));
        // Friendly: a trade pact, and its sites' prices are better for it.
        civ.Warmth = Balance.CivFriendly + 5 - baseline;
        var site = civ.Sites[0];
        var ware = CivTrade.Wares(sim, civ, site).First();
        float ask = CivTrade.Ask(sim, civ, ware, 0), bid = CivTrade.Bid(sim, civ, site, ItemType.Plank, 0);
        Assert.Contains("agree", sim.Commands.Execute(new Parley(civ.Id, DiploAct.ProposeTrade)));
        Assert.True(CivTrade.Ask(sim, civ, ware, 0) < ask);
        Assert.True(CivTrade.Bid(sim, civ, site, ItemType.Plank, 0) > bid);
        // Ending a pact costs regard; an insult more, and pacts lapse once they turn wary.
        int before = civ.Opinion(sim, 0);
        Assert.Contains("take it ill", sim.Commands.Execute(new Parley(civ.Id, DiploAct.EndTrade)));
        Assert.Equal(before - Balance.DiploBreak, civ.Opinion(sim, 0));
        Assert.Equal(CivPact.Borders, civ.Pacts(0));
        while (civ.Opinion(sim, 0) >= Balance.CivWary) sim.Commands.Execute(new Parley(civ.Id, DiploAct.Insult));
        Assert.Equal(CivPact.None, civ.Pacts(0));
        Assert.Contains("too wary", sim.Commands.Execute(new Parley(civ.Id, DiploAct.ProposeBorders)));
    }

    [Fact]
    public void AGift_WarmsAPeople_ByItsWorth_AndRegardFadesBack()
    {
        var (_, sim, civ) = Make(32);
        var landing = sim.Factions[0].Landing!.Value;
        sim.Items.Drop(landing, ItemType.Plank, 80);
        int before = civ.Opinion(sim, 0);
        string said = sim.Commands.Execute(new OfferToSite(civ.Sites[0].Id, new TradeTerms([new TradeTerm(0, "planks", 60)])));
        output.WriteLine(said);
        Assert.Contains("gift", said);
        var caravan = Assert.Single(sim.Civs.Caravans.All);
        while (sim.Tick < caravan.Until + 10) sim.Step();
        int gain = civ.Opinion(sim, 0) - before;
        output.WriteLine($"gift of 60 planks: opinion {before} -> {civ.Opinion(sim, 0)}");
        Assert.InRange(gain, 3, Balance.DiploGiftMax);
        // Unkept, regard fades back toward nothing a point every few days.
        int regard = civ.RegardOf(0);
        for (int d = 0; d < Balance.DiploRegardFade * 3; d++) sim.Civs.RunDay(sim, live: false);
        Assert.True(civ.RegardOf(0) < regard);
    }

    [Fact]
    public void AResentfulPeople_SendsAnEnvoy_DemandingTribute_AndPayingAppeasesThem()
    {
        var (settings, sim, civ) = Make(33);
        var landing = sim.Factions[0].Landing!.Value;
        sim.Items.Drop(landing, ItemType.Plank, 100);
        civ.Warmth = 0;
        civ.Regard[0] = 0;
        civ.Grudge[0] = -30;
        civ.Warmth = Balance.CivWary - 5 - civ.Opinion(sim, 0); // wary
        Assert.Equal(CivStance.Wary, civ.Stance(sim, 0));
        var envoy = WaitForEnvoy(sim, civ);
        output.WriteLine($"{civ.Name}'s envoy {envoy.Purpose}");
        Assert.Equal(EnvoyAim.Tribute, envoy.Aim);
        Assert.Contains("hasn't arrived", sim.Commands.Execute(new AnswerEnvoy(envoy.Id, true)));
        while (envoy.Leg == EnvoyLeg.Coming) sim.Step();
        Assert.Equal(EnvoyLeg.Waiting, envoy.Leg);
        Assert.Contains(sim.Events, e => e.Faction == 0 && e.Text.Contains("demands a tribute"));
        // It saves and plays on alike while it waits.
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.Single(loaded.Civs.Diplomacy.Envoys, e => e.Civ == civ.Id);
        Assert.Equal(civ.Opinion(sim, 0), loaded.Civs.All[civ.Id].Opinion(loaded, 0));
        // Paying it: the goods leave our stores, their grudge halves and their regard rises.
        int stock = sim.Items.Totals()[envoy.Goods[0].Type], opinion = civ.Opinion(sim, 0), grudge = civ.GrudgeOf(0);
        Assert.Contains("appeased", sim.Commands.Execute(new AnswerEnvoy(envoy.Id, true)));
        Assert.Equal(stock - envoy.Goods[0].Count, sim.Items.Totals()[envoy.Goods[0].Type]);
        Assert.True(civ.Opinion(sim, 0) > opinion);
        Assert.Equal(grudge / 2, civ.GrudgeOf(0));
        Assert.Equal(EnvoyLeg.Going, envoy.Leg);
        // The loaded copy refuses instead: it remembers that.
        var other = loaded.Civs.Diplomacy.Envoys.First(e => e.Id == envoy.Id);
        Assert.Contains("remember", loaded.Commands.Execute(new AnswerEnvoy(other.Id, false)));
        Assert.True(loaded.Civs.All[civ.Id].Opinion(loaded, 0) < opinion);
        Assert.Contains("gone", sim.Commands.Execute(new AnswerEnvoy(envoy.Id, true)));
    }

    [Fact]
    public void AFriendlyPeople_OffersATradePact_ThatLapsesUnanswered()
    {
        var (_, sim, civ) = Make(34);
        civ.Grudge[0] = 0;
        civ.Regard[0] = 0;
        civ.Warmth = 0;
        civ.Warmth = Balance.CivFriendly + 10 - civ.Opinion(sim, 0);
        var envoy = WaitForEnvoy(sim, civ);
        Assert.Equal(EnvoyAim.TradePact, envoy.Aim);
        while (envoy.Leg == EnvoyLeg.Coming) sim.Step();
        int opinion = civ.Opinion(sim, 0);
        // Nobody answers: it leaves, a little put out, with no pact made.
        while (envoy.Leg == EnvoyLeg.Waiting) sim.Step();
        Assert.Equal(CivPact.None, civ.Pacts(0));
        Assert.Equal(opinion - Balance.DiploRefusePact, civ.Opinion(sim, 0));
        Assert.Contains(sim.Events, e => e.Faction == 0 && e.Text.Contains("without an answer"));
        // Home again, it is gone from the road.
        while (sim.Civs.Diplomacy.Envoys.Contains(envoy)) sim.Step();
    }

    [Fact]
    public void AnEnvoy_ComesInPerson_WaitsAboutTheColony_SavesAndLoads_AndWalksOut()
    {
        var (settings, sim, civ) = Make(34);
        civ.Grudge[0] = 0;
        civ.Regard[0] = 0;
        civ.Warmth = 0;
        civ.Warmth = Balance.CivFriendly + 10 - civ.Opinion(sim, 0);
        var envoy = WaitForEnvoy(sim, civ);
        Assert.False(envoy.Here); // on the road, off the map
        Assert.False(string.IsNullOrEmpty(envoy.Name));
        Assert.Contains(sim.Events, e => e.Faction == 0 && e.Party == civ.Faction && e.Text.Contains("envoy"));
        while (envoy.Leg == EnvoyLeg.Coming) sim.Step();

        // It has come onto the map as one of its people, a colonist of its faction, named as told, and the news is about them.
        Assert.True(envoy.Here, "the envoy should come onto the map in person");
        var person = sim.Colonists.Single(c => c.Id == envoy.Person);
        Assert.Equal(civ.Faction, person.Faction);
        Assert.Equal(envoy.Name, person.Name);
        Assert.Same(envoy, sim.Civs.Diplomacy.EnvoyOf(person.Id));
        var came = sim.Events.Last(e => e.Kind == EventKind.Envoy);
        Assert.Equal(person.Id, came.Subject);
        Assert.Equal(civ.Faction, came.Party);
        output.WriteLine($"{came.Text} (came in at {envoy.Entry}, makes for {envoy.To})");

        // It walks in and stays about the colony while it waits.
        for (int t = 0; t < Balance.DiploEnvoyWait / 2; t++) sim.Step();
        Assert.Equal(EnvoyLeg.Waiting, envoy.Leg);
        Assert.True(envoy.Here);
        int near = Math.Max(Math.Abs(person.Position.X - envoy.To.X), Math.Abs(person.Position.Y - envoy.To.Y));
        Assert.True(near <= Balance.EnvoyWanderReach + 8, $"the envoy should be about the colony's heart ({near} tiles off)");

        // It saves and plays on alike, in person.
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        var again = loaded.Civs.Diplomacy.Envoys.Single(e => e.Id == envoy.Id);
        Assert.Equal((envoy.Name, envoy.Person, envoy.Entry, envoy.To), (again.Name, again.Person, again.Entry, again.To));
        Assert.Contains(loaded.Colonists, c => c.Id == again.Person && c.Faction == civ.Faction);
        Assert.Equal(came.Party, loaded.Events.Last(e => e.Kind == EventKind.Envoy).Party);
        for (int t = 0; t < 50; t++) { sim.Step(); loaded.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));

        // Answered, it walks back out the way it came and leaves the map; then it is gone from the road.
        Assert.Contains("agree", sim.Commands.Execute(new AnswerEnvoy(envoy.Id, true)));
        Assert.Equal(EnvoyLeg.Going, envoy.Leg);
        Assert.True(envoy.Here);
        int id = envoy.Person;
        for (int t = 0; t <= Balance.EnvoyLeaveTicks + 1 && envoy.Here; t++) sim.Step();
        Assert.False(envoy.Here);
        Assert.DoesNotContain(sim.Colonists, c => c.Id == id);
        while (sim.Civs.Diplomacy.Envoys.Contains(envoy)) sim.Step();
    }

    [Fact]
    public void AnEnvoyKilledHere_IsTakenIll()
    {
        var (_, sim, civ) = Make(34);
        civ.Grudge[0] = 0;
        civ.Regard[0] = 0;
        civ.Warmth = 0;
        civ.Warmth = Balance.CivFriendly + 10 - civ.Opinion(sim, 0);
        var envoy = WaitForEnvoy(sim, civ);
        while (envoy.Leg == EnvoyLeg.Coming) sim.Step();
        Assert.True(envoy.Here);
        int opinion = civ.Opinion(sim, 0);
        sim.Colonists.Single(c => c.Id == envoy.Person).Dead = true;
        for (int t = 0; t < 20; t++) sim.Step(); // (an envoy in person is looked at every 10 ticks)
        Assert.DoesNotContain(envoy, sim.Civs.Diplomacy.Envoys);
        Assert.Equal(opinion - Balance.DiploEnvoyLost, civ.Opinion(sim, 0));
        Assert.Contains(sim.Events, e => e.Faction == 0 && e.Text.Contains("take it ill"));
    }

    [Fact]
    public void Peoples_MakePactsAmongThemselves_WhenBothAreWilling()
    {
        var (_, sim, _) = Make(35);
        var a = sim.Civs.All[0];
        var b = sim.Civs.All[1];
        a.Ensure(sim.Factions.Count);
        b.Ensure(sim.Factions.Count);
        a.Warmth = 80;
        b.Warmth = 80;
        sim.Civs.RunDay(sim, live: true);
        Assert.True((a.Pacts(b.Faction) & CivPact.Trade) != 0);
        Assert.Equal(a.Pacts(b.Faction), b.Pacts(a.Faction));
        Assert.True(Diplomacy.Has(sim, a.Faction, b.Faction, CivPact.Trade));
        b.Warmth = -100;
        sim.Civs.RunDay(sim, live: true);
        Assert.Equal(CivPact.None, a.Pacts(b.Faction));
        Assert.Equal(CivPact.None, b.Pacts(a.Faction));
    }

    [Fact]
    public void ASitesRoads_ArePavedOnlyOnTheWayToItsBuildings()
    {
        var settings = World(36, new CivSettings(2, CivDifficulty.Normal, CivHistory.Established), size: 384);
        var sim = settings.Create();
        foreach (var civ in sim.Civs.All)
            foreach (var site in civ.Sites)
            {
                int planned = site.RoadCells.Count, paved = site.RoadPaved.Count(p => p);
                output.WriteLine($"{site.Name}: {planned} planned, {paved} paved, {site.Roads.Count} paved cells, {site.Plots.Count} plots");
                Assert.NotEmpty(site.Roads);
                foreach (var r in site.Roads) Assert.NotEqual(0, sim.World.FloorAt(r));
                // Planned cells nobody has built along yet stay unpaved.
                for (int i = 0; i < planned; i++)
                {
                    if (site.RoadPaved[i]) continue;
                    var c = site.RoadCells[i];
                    Assert.DoesNotContain(c, site.Roads);
                }
                // Nothing paved far out from the site's buildings.
                foreach (var r in site.Roads)
                {
                    int near = site.Plots.Min(p => Math.Max(Math.Max(p.X0 - r.X, r.X - p.X1), Math.Max(p.Y0 - r.Y, r.Y - p.Y1)));
                    Assert.True(near <= 16, $"{site.Name}: a paved cell at {r} lies {near} tiles from any building");
                }
            }
    }

    private static Envoy WaitForEnvoy(ColonySim sim, Civilization civ)
    {
        for (int d = 0; d < 200; d++)
        {
            civ.EnvoyDay[0] = -100;
            sim.Civs.RunDay(sim, live: true);
            if (sim.Civs.Diplomacy.Envoys.FirstOrDefault(e => e.Civ == civ.Id) is { } e) return e;
        }
        throw new Xunit.Sdk.XunitException("no envoy came");
    }
}
