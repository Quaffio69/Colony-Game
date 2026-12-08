using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Combat;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Navigation;
using Colony.Core.Net;
using Colony.Core.World;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>Captives: struck-down foes bound and held in a prison, prison labour and slaves, captives sent home at peace;
/// a people carrying off a colony's colonists, ransom.</summary>
public class CaptiveTests(ITestOutputHelper output)
{
    private static (GameSettings Settings, ColonySim Sim, Civilization Civ) Make(int seed = 31)
    {
        var settings = new GameSettings(Seed: seed, Width: 256, Depth: 256, Height: 96, Colonists: 3, Colonies: 1)
            { Civs = new CivSettings(2, CivDifficulty.Peaceful, CivHistory.Young, Wild: 0) };
        var sim = settings.Create();
        sim.NeedsEnabled = false;
        var civ = sim.Civs.All.First(c => !c.Wild);
        civ.Ensure(sim.Factions.Count);
        return (settings, sim, civ);
    }

    /// <summary>A standing cell some tiles from a cell, joined to it.</summary>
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

    /// <summary>A 4x4 prison on level ground some way from a cell.</summary>
    private static Room Prison(ColonySim sim, TilePos from)
    {
        var w = sim.World;
        int component = sim.Connectivity.ComponentOf(from);
        for (int r = 6; r < 40; r++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
            int x0 = from.X + dx, y0 = from.Y + dy;
            if (x0 < 2 || y0 < 2 || x0 + 4 >= w.Width - 2 || y0 + 4 >= w.Depth - 2) continue;
            int top = w.SurfaceLevel(x0, y0);
            bool flat = true;
            for (int y = y0; y <= y0 + 3 && flat; y++)
            for (int x = x0; x <= x0 + 3 && flat; x++)
                flat = w.SurfaceLevel(x, y) == top && Movement.IsStandable(w, new TilePos(x, y, top + 1)) && sim.Rooms.RoomAt(new TilePos(x, y, top + 1)) is null;
            var a = new TilePos(x0, y0, top + 1);
            if (!flat || sim.Connectivity.ComponentOf(a) != component) continue;
            if (sim.Rooms.Paint(Catalog.Prison, a, new TilePos(x0 + 3, y0 + 3, top + 1)) <= 0) continue;
            return sim.Rooms.RoomAt(a)!;
        }
        throw new Xunit.Sdk.XunitException("no level ground for a prison");
    }

    /// <summary>A champion of a people struck down (by a blow whose roll spares its life) where it stands.</summary>
    private static void StrikeDown(ColonySim sim, Colonist c)
    {
        int attacker = 0;
        while (Gear.Roll(sim.Tick, c.Id, attacker, 71) < (c.IsLevy ? Balance.LevyDeathChance : Colonist.DeathChance)) attacker++;
        c.TakeHit(sim, 500, "a test", attacker);
        Assert.True(c.Downed);
    }

    private static Colonist Champion(ColonySim sim, Civilization civ, TilePos at)
    {
        var foe = sim.AddColonist("Their Champion", at, education: 2, noNeeds: true, faction: civ.Faction);
        foe.Kit(Catalog.Item("spear"), Catalog.Item("padded_jerkin"), null);
        foe.SetDrafted(sim, true);
        civ.SiteList[0].ChampionIds.Add(foe.Id);
        return foe;
    }

    [Fact]
    public void AStruckDownFoe_IsBoundByAWorker_LiesBound_AndIsEscortedToThePrison()
    {
        var (settings, sim, civ) = Make();
        Assert.Contains("declare war", sim.Commands.Execute(new Parley(civ.Id, DiploAct.DeclareWar)));
        var war = sim.Civs.Wars.Between(civ.Id, 0)!;
        var worker = sim.Colonists.Where(c => c.Faction == 0).OrderBy(c => c.Id).First();
        var prison = Prison(sim, worker.Position);
        var foe = Champion(sim, civ, Near(sim, worker.Position, 12, 20));
        StrikeDown(sim, foe);
        sim.Step();
        for (int i = 0; i < 3000 && !foe.IsCaptive; i++) sim.Step();
        output.WriteLine($"bound by tick {sim.Tick}: captive={foe.IsCaptive}, fate {foe.Fate}, faction {foe.Faction}");
        Assert.True(foe.IsCaptive, "nobody bound the struck-down foe");
        Assert.Equal(Fate.Prisoner, foe.Fate);
        Assert.Equal(0, foe.Faction);
        Assert.Equal(civ.Faction, foe.CaptiveFrom);
        Assert.False(foe.NoNeeds);
        Assert.Null(foe.Weapon); // its arms dropped where it lay: spoils
        Assert.DoesNotContain(foe.Id, civ.SiteList[0].ChampionIds);
        Assert.Equal(1, war.TheirFallen);
        Assert.False(sim.Civs.Wars.AtWar(sim, worker.Faction, foe.Faction)); // nobody fights a captive
        Assert.True(foe.Bound); // it lies bound where it fell until someone leads it to the prison
        // On its feet, a worker leads it there and it stays.
        for (int i = 0; i < 4000 && (foe.Bound || !foe.InPrison(sim)); i++) sim.Step();
        output.WriteLine($"in the prison by tick {sim.Tick}: health {foe.Health}, at {foe.Position}");
        Assert.True(foe.InPrison(sim));
        Assert.False(foe.Bound);
        for (int i = 0; i < 600; i++) sim.Step();
        Assert.Same(prison, sim.Rooms.RoomAt(foe.Position));
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        var copy = loaded.Colonists.Single(c => c.Id == foe.Id);
        Assert.Equal(Fate.Prisoner, copy.Fate);
        Assert.Equal(civ.Faction, copy.CaptiveFrom);
    }

    [Fact]
    public void PrisonLabour_AndSlaves_Work_ButNeverBearArms()
    {
        var (_, sim, civ) = Make();
        var c0 = sim.Colonists.First(c => c.Faction == 0);
        var foe = Champion(sim, civ, Near(sim, c0.Position, 6, 12));
        foe.Capture(sim, 0, null);
        Assert.Equal(0, foe.Priority(Work.Mining)); // a prisoner does no work
        sim.Commands.Execute(new SetCaptive(foe.Id, CaptiveOrder.Labor));
        Assert.Equal(Fate.Labor, foe.Fate);
        Assert.True(foe.Priority(Work.Mining) > 0);
        Assert.Equal(0, foe.Priority(Work.Industry));
        foe.SetPriority(Work.Trading, 1);
        Assert.Equal(0, foe.Priority(Work.Trading));
        Assert.Contains("captive", sim.Commands.Execute(new SetDrafted(foe.Id, true)));
        Assert.False(foe.Drafted);
        int regard = civ.RegardOf(0), grudge = civ.GrudgeOf(0);
        sim.Commands.Execute(new SetCaptive(foe.Id, CaptiveOrder.Slave));
        Assert.Equal(Fate.Slave, foe.Fate);
        Assert.True(foe.Priority(Work.Industry) > 0);
        Assert.Equal(regard - Balance.EnslaveRegard, civ.RegardOf(0));
        Assert.Contains("not yet", sim.Commands.Execute(new SetCaptive(foe.Id, CaptiveOrder.Free)));
        Assert.Contains("slave", sim.Commands.Execute(new SetCaptive(foe.Id, CaptiveOrder.Prisoner)));
        sim.Civs.Wars.SlaveGrudge(sim, civ);
        Assert.True(civ.GrudgeOf(0) < grudge, "a people bears a grudge while its folk are slaves");
    }

    [Fact]
    public void Peace_SendsPrisonersHome_ButSlavesStay_AndLetGoAChampionGoesBackToItsSite()
    {
        var (_, sim, civ) = Make();
        sim.Commands.Execute(new Parley(civ.Id, DiploAct.DeclareWar));
        var war = sim.Civs.Wars.Between(civ.Id, 0)!;
        var c0 = sim.Colonists.First(c => c.Faction == 0);
        var held = Champion(sim, civ, Near(sim, c0.Position, 6, 12));
        var slave = Champion(sim, civ, Near(sim, c0.Position, 6, 12));
        held.Capture(sim, 0, null);
        slave.Capture(sim, 0, null);
        sim.Commands.Execute(new SetCaptive(slave.Id, CaptiveOrder.Slave));
        int champions = civ.SiteList.Sum(s => s.ChampionIds.Count);
        sim.Civs.Wars.MakePeace(sim, civ, war, "peace");
        Assert.DoesNotContain(held, sim.Colonists);
        Assert.Contains(slave, sim.Colonists);
        Assert.Equal(Fate.Slave, slave.Fate);
        Assert.Equal(champions + 1, civ.SiteList.Sum(s => s.ChampionIds.Count)); // a champion of theirs again
        Assert.Contains(sim.Colonists, c => c.Faction == civ.Faction && c.Name == held.Name);
        // Let go: home too, and they think better of the colony.
        int regard = civ.RegardOf(0);
        sim.Commands.Execute(new SetCaptive(slave.Id, CaptiveOrder.Release));
        Assert.DoesNotContain(slave, sim.Colonists);
        Assert.True(civ.RegardOf(0) > regard);
    }

    [Fact]
    public void AChampion_CarriesOffAStruckDownColonist_RansomBringsThemHome()
    {
        var (settings, sim, civ) = Make();
        sim.Commands.Execute(new Parley(civ.Id, DiploAct.DeclareWar));
        var war = sim.Civs.Wars.Between(civ.Id, 0)!;
        var mine = sim.Colonists.Where(c => c.Faction == 0).OrderBy(c => c.Id).ToList();
        var victim = mine.Last();
        var foe = Champion(sim, civ, Near(sim, victim.Position, 4, 8));
        StrikeDown(sim, victim);
        for (int i = 0; i < 8000 && sim.Civs.Wars.Captives.Count == 0; i++) sim.Step(); // bound, back on its feet, then led to the site
        Assert.Single(sim.Civs.Wars.Captives);
        var h = sim.Civs.Wars.Captives[0];
        output.WriteLine($"carried off by tick {sim.Tick}: {h.Name} held at site {h.Site}");
        Assert.Equal(victim.Name, h.Name);
        Assert.DoesNotContain(victim, sim.Colonists);
        Assert.Equal(civ.SiteList[0].Id, h.Site);
        Assert.Same(civ, sim.Civs.Wars.HolderOf(sim, h));
        Assert.Equal(1, war.FoeFallen);
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.Single(loaded.Civs.Wars.Captives);
        // Ransom: paid in goods from the stores.
        sim.Items.Drop(mine[0].Position, ItemType.Plank, 2000);
        string paid = sim.Commands.Execute(new Ransom(h.Id));
        output.WriteLine(paid);
        Assert.Contains("ransomed", paid);
        Assert.Empty(sim.Civs.Wars.Captives);
        Assert.Contains(sim.Colonists, c => c.Faction == 0 && c.Name == victim.Name && c.Education == victim.Education);
    }

    [Fact]
    public void ALeftBehindRaider_IsTheColonysCaptive()
    {
        var (_, sim, civ) = Make(43);
        var band = sim.Civs.Wars.DevRaid(sim, civ.Id, 0, march: 1)!;
        for (int i = 0; i < 50 && band.Leg == BandLeg.Marching; i++) sim.Step();
        Assert.Equal(BandLeg.Raiding, band.Leg);
        var raider = sim.Colonists.First(c => c.Id == band.Members.First(m => m.Id >= 0).Id);
        StrikeDown(sim, raider);
        sim.Civs.Wars.MakePeace(sim, civ, sim.Civs.Wars.Between(civ.Id, 0)!, "peace"); // the band falls back
        for (int i = 0; i < Balance.RaidRetreatTicks + 400 && sim.Civs.Wars.Bands.Any(b => b.Leg == BandLeg.Retreating); i++) sim.Step();
        Assert.True(raider.IsCaptive || raider.Dead, "a raider left behind was neither taken nor dead");
        if (raider.IsCaptive) Assert.Equal(0, raider.Faction);
    }

    [Fact]
    public void AColonistStruckDownByAPeople_LiesBoundThere_AndAComradeFreesThemOnceTheirCaptorFalls()
    {
        var (_, sim, civ) = Make();
        sim.Commands.Execute(new Parley(civ.Id, DiploAct.DeclareWar));
        var mine = sim.Colonists.Where(c => c.Faction == 0).OrderBy(c => c.Id).ToList();
        var victim = mine.Last();
        var foe = Champion(sim, civ, Near(sim, victim.Position, 3, 6));
        StrikeDown(sim, victim);
        for (int i = 0; i < 1500 && !victim.Bound; i++) sim.Step();
        Assert.True(victim.Bound, "the champion never bound the struck-down colonist");
        Assert.Equal(civ.Faction, victim.Faction);
        Assert.Empty(sim.Civs.Wars.Captives); // not carried off at once: it lies there until it can be led away
        Assert.Contains(victim, sim.Colonists);
        StrikeDown(sim, foe); // its captor falls: nobody stands guard
        for (int i = 0; i < 6000 && victim.Faction != 0; i++) sim.Step();
        output.WriteLine($"tick {sim.Tick}: victim faction {victim.Faction}, bound {victim.Bound}, {victim.Describe()}");
        Assert.Equal(0, victim.Faction); // a comrade walked over and freed them
        Assert.False(victim.Bound);
        Assert.False(victim.IsCaptive);
    }

    [Fact]
    public void ADrafted_Squad_KeepsTogether_OnTheMarch()
    {
        var (_, sim, civ) = Make();
        var mine = sim.Colonists.Where(c => c.Faction == 0).OrderBy(c => c.Id).ToList();
        var start = mine[0].Position;
        var straggler = sim.AddColonist("Straggler", Near(sim, start, 14, 18));
        var goal = Near(sim, start, 40, 60);
        foreach (var c in mine.Append(straggler)) sim.Commands.Execute(new SetDrafted(c.Id, true));
        sim.Commands.Execute(new SquadMove(goal));
        int spread = -1;
        int d(Colonist c) => Math.Max(Math.Abs(goal.X - c.Position.X), Math.Abs(goal.Y - c.Position.Y));
        var squad = mine.Append(straggler).ToList();
        for (int i = 0; i < 4000 && spread < 0; i++)
        {
            sim.Step();
            if (squad.Min(d) <= 2) spread = squad.Max(d) - squad.Min(d); // the first is there: how far back is the last?
        }
        output.WriteLine($"when the first arrived, the last was {spread} tiles behind");
        Assert.InRange(spread, 0, Balance.SquadSpread + 4);
    }
}
