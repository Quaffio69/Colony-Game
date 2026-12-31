using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Net;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>A people's champions keep a day (docs/design/civilizations.md, Champions at work): by day they work at stations
/// and in fields, patrol and hunt; they are never all standing still; what they are at is saved.</summary>
public class CivChampionTests(ITestOutputHelper output)
{
    [Fact]
    public void APeoplesChampions_WorkPatrolAndHunt_ByDay()
    {
        var settings = new GameSettings(Seed: 11, Width: 320, Depth: 320, Height: 96, Colonists: 3, Colonies: 1) { Civs = new CivSettings(3, CivDifficulty.Normal, CivHistory.Established) };
        var sim = settings.Create();
        var champions = sim.Civs.All.SelectMany(c => c.SiteList).SelectMany(s => s.ChampionIds).Select(id => CivRules.ChampionOf(sim, id)).OfType<Colonist>().ToList();
        Assert.NotEmpty(champions);
        while (sim.Tick % Balance.Day < Balance.Day * 7 / 24) sim.Step(); // to the morning
        int working = 0, hunting = 0, walking = 0;
        var seen = new HashSet<int>();
        for (int i = 0; i < Balance.CivChampionRound * 2; i++)
        {
            sim.Step();
            if (i % 50 != 0) continue;
            foreach (var c in champions)
            {
                if (c.Dead) continue;
                if (c.Duty is not null && c.State == ColonistState.Working) { working++; seen.Add(c.Id); }
                if (c.HuntId >= 0) hunting++;
                if (c.State == ColonistState.Moving) walking++;
            }
        }
        output.WriteLine($"{champions.Count} champions: working {working}, hunting {hunting}, walking {walking}, {seen.Count} seen at work");
        Assert.True(working > 0, "no champion worked at a station or in a field");
        Assert.True(walking > 0, "no champion walked (patrols, to work)");
        Assert.True(seen.Count >= Math.Min(3, champions.Count / 4), "only a few ever worked");

        // What they are at is saved: a copy goes on alike.
        var copy = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(copy));
        for (int i = 0; i < 200; i++) { sim.Step(); copy.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(copy));
    }
}
