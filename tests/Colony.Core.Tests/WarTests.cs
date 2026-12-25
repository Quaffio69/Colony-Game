using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Navigation;
using Colony.Core.Net;
using Colony.Core.World;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>War with the peoples, layer 1: colonists fight colonists, wars declared and ended, war bands that raid.</summary>
public class WarTests(ITestOutputHelper output)
{
    private static GameSettings World(int seed, int size = 256) =>
        new(Seed: seed, Width: size, Depth: size, Height: 96, Colonists: 3, Colonies: 1) { Civs = new CivSettings(2, CivDifficulty.Hard, CivHistory.Young, Wild: 0) };

    private static (GameSettings Settings, ColonySim Sim, Civilization Civ) Make(int seed = 31)
    {
        var settings = World(seed);
        var sim = settings.Create();
        sim.NeedsEnabled = false;
        var civ = sim.Civs.All.First(c => !c.Wild);
        civ.Ensure(sim.Factions.Count);
        return (settings, sim, civ);
    }

    /// <summary>A standing cell of the colony's ground some tiles from a colonist, joined to where it stands.</summary>
    private static TilePos Near(ColonySim sim, TilePos from, int min, int max)
    {
        int component = sim.Connectivity.ComponentOf(from);
        for (int r = min; r <= max; r++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
            for (int dz = -2; dz <= 2; dz++)
            {
                var p = from.Offset(dx, dy, dz);
                if (sim.World.InBounds(p) && Movement.IsStandable(sim.World, p) && sim.Connectivity.ComponentOf(p) == component) return p;
            }
        }
        throw new Xunit.Sdk.XunitException("no ground near the colony");
    }

    [Fact]
    public void AtWar_DraftedColonistsStrikeFoesDown_TheUndraftedRun()
    {
        var (_, sim, civ) = Make();
        Assert.Contains("declare war", sim.Commands.Execute(new Parley(civ.Id, DiploAct.DeclareWar)));
        Assert.True(sim.Civs.Wars.AtWar(sim, 0, civ.Faction));
        var mine = sim.Colonists.Where(c => c.Faction == 0).OrderBy(c => c.Id).ToList();
        var fighter = mine[0];
        var worker = mine[1];
        fighter.PutOn(sim, Catalog.Item("sword"));
        fighter.PutOn(sim, Catalog.Item("plate_armor"));
        sim.Commands.Execute(new SetDrafted(fighter.Id, true));
        // A champion of theirs, lightly armed, turns up a few tiles off.
        var foe = sim.AddColonist("Raider", Near(sim, fighter.Position, 5, 9), education: 1, noNeeds: true, faction: civ.Faction);
        foe.Kit(Catalog.Item("spear"), null, null);
        foe.SetDrafted(sim, true);
        bool fled = false, fought = false;
        for (int i = 0; i < 3000 && !foe.Downed && !foe.Dead; i++)
        {
            sim.Step();
            fled |= worker.Task == ColonistTask.Flee;
            fought |= fighter.FoeId == foe.Id;
        }
        output.WriteLine($"tick {sim.Tick}: fighter {fighter.Health} hp, foe {foe.Health} hp downed={foe.Downed} dead={foe.Dead}; worker fled={fled}");
        Assert.True(fought, "the drafted colonist never took on the foe");
        Assert.True(foe.Downed || foe.Dead, "the foe was never struck down");
        Assert.True(fighter.Health > 0);
        // A colonist who wasn't drafted ran once the foe came near (it starts beside the fighter).
        Assert.True(fled || Math.Max(Math.Abs(worker.Position.X - foe.Position.X), Math.Abs(worker.Position.Y - foe.Position.Y)) > Balance.WarFleeRange,
            "the worker neither ran nor was ever near the foe");
    }

    [Fact]
    public void NotAtWar_NobodyFights()
    {
        var (_, sim, civ) = Make(32);
        var fighter = sim.Colonists.First(c => c.Faction == 0);
        sim.Commands.Execute(new SetDrafted(fighter.Id, true));
        var stranger = sim.AddColonist("Stranger", Near(sim, fighter.Position, 2, 6), noNeeds: true, faction: civ.Faction);
        stranger.SetDrafted(sim, true);
        for (int i = 0; i < 400; i++) sim.Step();
        Assert.Equal(-1, fighter.FoeId);
        Assert.Equal(-1, stranger.FoeId);
        Assert.Equal(Colonist.MaxHealth, stranger.Health);
    }

    [Fact]
    public void War_StopsTrade_AndPeaceComesOnceTheyAreWornDown()
    {
        var (_, sim, civ) = Make(33);
        civ.Warmth = 0; civ.Regard[0] = 0; civ.Grudge[0] = 0;
        civ.Warmth = Balance.CivHostile - 15 - civ.Opinion(sim, 0); // bitter
        sim.Commands.Execute(new Parley(civ.Id, DiploAct.DeclareWar));
        var war = sim.Civs.Wars.Between(civ.Id, 0)!;
        Assert.NotNull(war);
        Assert.NotNull(CivTrade.Refuses(sim, civ, 0));
        Assert.Contains("make peace first", sim.Commands.Execute(new Parley(civ.Id, DiploAct.ProposeBorders)));
        Assert.Contains("not talk of peace yet", sim.Commands.Execute(new Parley(civ.Id, DiploAct.OfferPeace)));
        for (int d = 0; d < Balance.WarMinDays; d++) sim.Civs.RunDay(sim, live: false);
        Assert.Contains("refuse peace", sim.Commands.Execute(new Parley(civ.Id, DiploAct.OfferPeace)));
        // Their champions fall: weariness brings them round.
        while (sim.Civs.Wars.PeaceScore(sim, civ, war) <= Balance.CivHostile) sim.Civs.Wars.Fallen(sim, civ.Faction, 0);
        Assert.Contains("accept", sim.Commands.Execute(new Parley(civ.Id, DiploAct.OfferPeace)));
        Assert.False(sim.Civs.Wars.AtWar(sim, 0, civ.Faction));
        Assert.Null(sim.Civs.Wars.Between(civ.Id, 0));
    }

    [Fact]
    public void AHostilePeople_DeclaresWar_SendsArmedChampions_WhoRaidAndGoHome()
    {
        var (settings, sim, civ) = Make(34);
        civ.Warmth = -100;
        for (int d = 0; d < 60 && sim.Civs.Wars.Between(civ.Id, 0) is null; d++) sim.Civs.RunDay(sim, live: true);
        var war = sim.Civs.Wars.Between(civ.Id, 0);
        Assert.NotNull(war);
        Assert.False(war!.ByColony);
        // Its champions are armed by their site's rank.
        var champs = civ.Sites.SelectMany(s => s.Champions).Select(id => CivRules.ChampionOf(sim, id)).OfType<Colonist>().ToList();
        Assert.NotEmpty(champs);
        Assert.All(champs, c => Assert.NotNull(c.Weapon));
        int before = sim.Colonists.Count(c => c.Faction == civ.Faction);
        WarBand? band = null;
        for (int d = 0; d < 40 && band is null; d++)
        {
            war.LastRaid = -100;
            sim.Civs.RunDay(sim, live: true);
            band = sim.Civs.Wars.Bands.FirstOrDefault();
        }
        Assert.NotNull(band);
        output.WriteLine($"band of {band!.Strength} from site {band.Site}, due at tick {band.Until} (now {sim.Tick})");
        Assert.Equal(before - band.Members.Count(m => !m.Levy), sim.Colonists.Count(c => c.Faction == civ.Faction)); // its champions left their site (levies come out of the halls)
        // The colony's stores: a stockpile of planks near where they will make for.
        var store = Near(sim, band.Goal, 3, 8);
        Assert.True(sim.Stockpiles.AddFloorBox(store.Offset(0, 0, -1), store.Offset(0, 0, -1), 0) > 0); // the floor under the standing cell
        sim.Items.Drop(store, ItemType.Plank, 40);
        while (band.Leg == BandLeg.Marching) sim.Step();
        Assert.Equal(BandLeg.Raiding, band.Leg);
        var raiders = band.Members.Select(m => CivRules.ChampionOf(sim, m.Id)).OfType<Colonist>().ToList();
        Assert.Equal(band.Strength, raiders.Count);
        Assert.All(raiders, r => Assert.True(r.Drafted && r.Weapon is not null));
        output.WriteLine($"came in at {band.Entry}, making for {band.Goal}");
        // Half way through the raid, a snapshot plays on identically.
        for (int i = 0; i < 300; i++) sim.Step();
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        for (int i = 0; i < 300; i++) { sim.Step(); loaded.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        // It falls back and goes home in time.
        long limit = sim.Tick + Balance.RaidTicks + Balance.RaidRetreatTicks + 20000;
        while (sim.Civs.Wars.Bands.Count > 0 && sim.Tick < limit) sim.Step();
        Assert.Empty(sim.Civs.Wars.Bands);
        output.WriteLine($"home by tick {sim.Tick}; carried off {band.LootWorth:0} marks; colony lost {war.FoeFallen}, they lost {war.TheirFallen}");
        // Nobody stood against it: it carried off goods from the stores, and its champions are home again.
        Assert.True(band.LootWorth > 0, "the raiders took nothing");
        Assert.True(sim.Items.Totals()[ItemType.Plank.Index] < 40 + ColonySim.StartingPlanks); // (the founders brought planks too)
        Assert.Equal(before, sim.Colonists.Count(c => c.Faction == civ.Faction));
    }

    [Fact]
    public void ArmedDefenders_BreakAWarBand_ItsFallenLeftBehindDropTheirGear()
    {
        var (_, sim, civ) = Make(35);
        sim.Commands.Execute(new Parley(civ.Id, DiploAct.DeclareWar));
        var war = sim.Civs.Wars.Between(civ.Id, 0)!;
        // Three colonists in plate with swords and iron shields, drafted at home.
        foreach (var c in sim.Colonists.Where(c => c.Faction == 0).ToList())
        {
            c.PutOn(sim, Catalog.Item("sword"));
            c.PutOn(sim, Catalog.Item("plate_armor"));
            c.PutOn(sim, Catalog.Item("iron_shield"));
            sim.Commands.Execute(new SetDrafted(c.Id, true));
        }
        WarBand? band = null;
        for (int d = 0; d < 40 && band is null; d++)
        {
            war.LastRaid = -100;
            sim.Civs.RunDay(sim, live: true);
            band = sim.Civs.Wars.Bands.FirstOrDefault();
        }
        Assert.NotNull(band);
        int gearBefore = sim.Items.All.Values.Count(p => Combat.Gear.IsGear(p.Type));
        long limit = sim.Tick + 40000;
        while (sim.Civs.Wars.Bands.Count > 0 && sim.Tick < limit) sim.Step();
        output.WriteLine($"band of {band!.Strength}: {band.Members.Count} went home with {band.LootWorth:0} marks by tick {sim.Tick}; they lost {war.TheirFallen}, the colony {war.FoeFallen}");
        Assert.Empty(sim.Civs.Wars.Bands);
        Assert.True(band.Members.Count < band.Strength, "nobody of the band fell");
        Assert.Equal(0f, band.LootWorth);
        Assert.True(war.TheirFallen > 0);
        Assert.True(sim.Items.All.Values.Count(p => Combat.Gear.IsGear(p.Type)) > gearBefore, "the fallen left no gear");
    }
}
