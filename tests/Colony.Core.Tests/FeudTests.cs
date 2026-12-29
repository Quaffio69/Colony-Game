using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Net;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>Wars between peoples: declared, fought by war bands against each other's sites, sites changing hands, peace.</summary>
public class FeudTests(ITestOutputHelper output)
{
    private static (GameSettings Settings, ColonySim Sim, Civilization A, Civilization B) Make(int seed)
    {
        var settings = new GameSettings(Seed: seed, Width: 256, Depth: 256, Height: 96, Colonists: 3, Colonies: 1)
            { Civs = new CivSettings(2, CivDifficulty.Hard, CivHistory.Young, Wild: 0) };
        var sim = settings.Create();
        sim.NeedsEnabled = false;
        var civs = sim.Civs.All.Where(c => !c.Wild).ToList();
        Assert.True(civs.Count >= 2, "two peoples");
        foreach (var c in civs) c.Ensure(sim.Factions.Count);
        return (settings, sim, civs[0], civs[1]);
    }

    [Fact]
    public void AWarBetweenPeoples_EndsTheirPacts_AndTheirChampionsAreFoes()
    {
        var (_, sim, a, b) = Make(51);
        a.PactList[b.Faction] = b.PactList[a.Faction] = CivPact.Trade;
        sim.Civs.Wars.DeclareFeud(sim, a, b);
        var feud = sim.Civs.Wars.FeudBetween(b.Id, a.Id);
        Assert.NotNull(feud);
        Assert.Equal(CivPact.None, a.Pacts(b.Faction));
        Assert.True(sim.Civs.Wars.AtWar(sim, a.Faction, b.Faction));
        Assert.False(sim.Civs.Wars.AtWar(sim, a.Faction, 0)); // the colony stays out of it
        Assert.Contains(sim.Events, e => e.Text.Contains(a.Name) && e.Text.Contains(b.Name));
        // A champion fallen counts against its people.
        var champion = CivRules.ChampionOf(sim, b.Sites.First(s => s.Champions.Count > 0).Champions[0])!;
        sim.QueueDeath(champion, "test");
        sim.Civs.Wars.Fallen(sim, b.Faction, a.Faction);
        Assert.Equal(1, feud!.Fallen[feud.Side(b.Id)]);
    }

    [Fact]
    public void AWarBand_HoldsAnotherPeoplesSite_AndItJoinsTheVictor()
    {
        var (settings, sim, a, b) = Make(52);
        var second = b.Rules.Found(sim, sim.Civs, b, b.Rules.PlaceDaughter(sim, sim.Civs, b)!.Value); // a second site: a people's last only yields
        for (int i = 0; i < 3; i++) sim.Civs.RunDay(sim, live: false);
        var band = sim.Civs.Wars.DevFeud(sim, a.Id, b.Id);
        Assert.NotNull(band);
        var site = sim.Civs.SiteById(band!.TargetSite)!.Value.Site;
        var halls = site.Halls(sim);
        int folk = site.Folk(sim), aSites = a.Sites.Count;
        output.WriteLine($"{a.Name} sends {band.Members.Count} from {a.Sites.First(s => s.Id == band.Site).Name} against {site.Name} of {b.Name} ({folk} folk)");
        long limit = sim.Tick + 4L * Balance.TakeHoldTicks;
        while (site.Civ == b.Id && sim.Civs.All[b.Id].Sites.Contains(site) && sim.Tick < limit)
        {
            if (sim.Tick % 100 == 0) // its defenders are put down as they come (the band alone may not win)
                foreach (int id in b.Sites.SelectMany(s => s.Champions.Concat(s.Levies)).ToList()) // all of the people's, near and far
                    if (CivRules.ChampionOf(sim, id) is { Dead: false } d) sim.QueueDeath(d, "test");
            if (band.Leg == BandLeg.Raiding && band.Members.All(m => m.Id < 0 || CivRules.ChampionOf(sim, m.Id) is not { Downed: false }))
                Assert.Fail("the band was beaten");
            sim.Step();
        }
        output.WriteLine($"tick {sim.Tick}: {site.Name} is {sim.Civs.All[site.Civ].Name}'s; hold {site.SiegeHold}");
        Assert.Equal(a.Id, site.Civ);
        Assert.Contains(site, a.Sites);
        Assert.DoesNotContain(site, b.Sites);
        Assert.Equal(aSites + 1, a.Sites.Count);
        Assert.All(halls, h => Assert.Equal(a.Faction, h.Faction));
        Assert.True(site.Folk(sim) > 0 && site.Folk(sim) <= folk);
        Assert.NotEmpty(site.Champions); // the band's champions hold it
        Assert.All(site.Champions, id => Assert.Equal(a.Faction, CivRules.ChampionOf(sim, id)!.Faction));
        Assert.False(b.Gone);
        Assert.Equal(1, sim.Civs.Wars.FeudBetween(a.Id, b.Id) is { } feud ? feud.Taken[feud.Side(a.Id)] : -1);
        Assert.Contains(sim.Events, e => e.Text.Contains($"have taken {site.Name}"));
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        for (int i = 0; i < 200; i++) { sim.Step(); loaded.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.Contains(loaded.Civs.All[a.Id].Sites, s => s.Id == site.Id);
    }

    [Fact]
    public void APeopleWornDown_SuesForPeace_AndATruceFollows()
    {
        var (_, sim, a, b) = Make(51);
        sim.Civs.Wars.DeclareFeud(sim, a, b);
        var feud = sim.Civs.Wars.FeudBetween(a.Id, b.Id)!;
        feud.Fallen[0] = feud.Fallen[1] = 40; // both bled white
        for (int d = 0; d < Balance.WarMinDays + 1 && sim.Civs.Wars.FeudBetween(a.Id, b.Id) is not null; d++) sim.Civs.RunDay(sim, live: true);
        Assert.Null(sim.Civs.Wars.FeudBetween(a.Id, b.Id));
        Assert.Contains(sim.Events, e => e.Text.Contains("for peace"));
        // Not again in the truce, however they feel.
        a.Warmth = -200;
        for (int d = 0; d < 10; d++) sim.Civs.RunDay(sim, live: true);
        Assert.Null(sim.Civs.Wars.FeudBetween(a.Id, b.Id));
    }

    [Fact]
    public void APeoplesLastSite_HeldByAnother_Yields_AndTheWarEnds()
    {
        var (_, sim, a, b) = Make(52);
        Assert.Single(b.Sites); // (a young world: one site each)
        var band = sim.Civs.Wars.DevFeud(sim, a.Id, b.Id)!;
        var site = b.Sites[0];
        long limit = sim.Tick + 4L * Balance.TakeHoldTicks;
        while (sim.Civs.Wars.FeudBetween(a.Id, b.Id) is not null && sim.Tick < limit)
        {
            if (sim.Tick % 100 == 0)
                foreach (int id in site.Champions.Concat(site.Levies).ToList())
                    if (CivRules.ChampionOf(sim, id) is { Dead: false } d) sim.QueueDeath(d, "test");
            sim.Step();
        }
        Assert.Null(sim.Civs.Wars.FeudBetween(a.Id, b.Id));
        Assert.Contains(site, b.Sites); // still theirs
        Assert.False(b.Gone);
        Assert.Contains(sim.Events, e => e.Text.Contains($"{b.Name} yield to {a.Name}"));
        Assert.NotEqual(BandLeg.Raiding, band.Leg); // and the band goes home
    }
}
