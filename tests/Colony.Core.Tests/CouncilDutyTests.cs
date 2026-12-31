using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Commands;
using Colony.Core.Items;
using Colony.Core.Lore;
using Colony.Core.Net;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>
/// The council's duties (<see cref="Council"/>; docs/design/culture.md, The Council): each seat names its skills (its gift and
/// duty scale with the holder's), unlocks a feature only while held (the ledger, the muster, commissions, haggling, the folk
/// limit), and teaches only by doing that work.
/// </summary>
public class CouncilDutyTests(ITestOutputHelper output)
{
    private static (GameSettings Settings, ColonySim Sim) Colony(int seed = 8, int colonists = 6)
    {
        var settings = new GameSettings(Seed: seed, Width: 96, Depth: 96, Height: 48, Colonists: colonists, Colonies: 1);
        var sim = settings.Create();
        sim.Council.Ungated = true; // (seats open and held fully without a court: CourtTests and NobilityTests try those)
        for (int i = 0; i < 3; i++) sim.Step();
        return (settings, sim);
    }

    private static (GameSettings Settings, ColonySim Sim, Civilization Civ) WithPeoples(int seed)
    {
        var settings = new GameSettings(Seed: seed, Width: 256, Depth: 256, Height: 96, Colonists: 6, Colonies: 1)
            { Civs = new CivSettings(2, CivDifficulty.Normal, CivHistory.Young, Wild: 2) };
        var sim = settings.Create();
        sim.Council.Ungated = true; // (seats open and held fully without a court: CourtTests and NobilityTests try those)
        var civ = sim.Civs.All.First(c => !c.Wild);
        civ.Ensure(sim.Factions.Count);
        return (settings, sim, civ);
    }

    private static List<Colonist> Champions(ColonySim sim) => sim.Colonists.Where(c => Council.CanSit(c, 0)).OrderBy(c => c.Id).ToList();

    private static void Master(ColonySim sim, Colonist c, Seat seat)
    {
        foreach (int s in Council.Def(seat).Skills) c.Learn(sim, s, 1e9f);
    }

    [Fact]
    public void EachSeat_NamesTwoSkills_AndADuty_NamedPerRace()
    {
        for (int i = 0; i < Council.SeatCount; i++)
        {
            var def = Council.Seats[i];
            Assert.Equal(2, def.Skills.Length);
            Assert.All(def.Skills, s => Assert.InRange(s, 0, SkillBook.Count - 1));
            Assert.NotEqual("", def.Duty);
            Assert.NotEqual("", def.Does);
            Assert.NotEqual("", def.Locked);
            Assert.NotEqual("", def.Learns);
        }
        Assert.Equal("The ledger", Council.Def(Seat.Steward).DutyIn(0));
        Assert.Equal("The manifest", Council.Def(Seat.Steward).DutyIn(1));
        Assert.Equal(SkillBook.Diplomacy, Council.Def(Seat.Envoy).Skills[0]);
    }

    [Fact]
    public void ASeatsEffect_RisesWithItsHoldersSkill_FromTheFloorToTheCeiling()
    {
        Assert.Equal(Balance.SeatFloor, Council.EffectAt(0, 1), 0.0001f);
        Assert.Equal(Balance.SeatCeil, Council.EffectAt(1, 1), 0.0001f);
        Assert.Equal(Balance.SeatCeil * Balance.PetitionBoost, Council.EffectAt(1, Balance.PetitionBoost), 0.0001f);
        var (_, sim) = Colony();
        var a = Champions(sim)[0];
        Assert.Equal(0f, sim.Council.Effect(sim, 0, Seat.Steward));
        sim.Commands.Execute(new Appoint((byte)Seat.Steward, a.Id));
        float before = sim.Council.Effect(sim, 0, Seat.Steward);
        Assert.InRange(before, Balance.SeatFloor, Balance.SeatCeil);
        Master(sim, a, Seat.Steward);
        Assert.Equal(1f, Council.Skill(a, Seat.Steward), 0.0001f);
        Assert.Equal(Balance.SeatCeil, sim.Council.Effect(sim, 0, Seat.Steward), 0.0001f); // read from the holder as they are now
        Assert.Equal(1 + Balance.StewardWork * Balance.SeatCeil, sim.Council.WorkRate(sim, 0), 0.0001f);
    }

    [Fact]
    public void SittingInASeat_TeachesNothing_OnlyItsDutyDoes()
    {
        var (_, sim) = Colony();
        var ch = Champions(sim);
        for (int i = 0; i < Math.Min(Council.SeatCount, ch.Count); i++) sim.Commands.Execute(new Appoint((byte)i, ch[i].Id));
        var xp = Enumerable.Range(0, Math.Min(Council.SeatCount, ch.Count)).Select(i => Council.Def((Seat)i).Skills.Select(s => ch[i].SkillXp(s)).ToArray()).ToArray();
        for (int d = 0; d < 3; d++) sim.Council.Day(sim, 0); // the stores never moved: the Steward's tallies teach nothing either
        for (int i = 0; i < Math.Min(Council.SeatCount, ch.Count); i++)
            Assert.Equal(xp[i], Council.Def((Seat)i).Skills.Select(s => ch[i].SkillXp(s)).ToArray());
    }

    [Fact]
    public void TheLedger_IsKeptOnlyWhileAStewardSits_AndCountingMovedGoodsTeachesThem()
    {
        var (settings, sim) = Colony();
        var a = Champions(sim)[0];
        sim.Council.Day(sim, 0);
        Assert.Empty(sim.Council.LedgerDays(0));
        Assert.Equal(0, sim.Council.LedgerShown(sim, 0));
        Assert.NotNull(sim.Council.Locked(sim, 0, Seat.Steward));
        sim.Commands.Execute(new Appoint((byte)Seat.Steward, a.Id));
        Assert.Null(sim.Council.Locked(sim, 0, Seat.Steward));
        sim.Council.Day(sim, 0);
        Assert.Single(sim.Council.LedgerDays(0));
        int planks = sim.Council.Tally(0, 0)![ItemType.Plank.Index];
        sim.Items.Drop(sim.Factions[0].Landing!.Value, ItemType.Plank, 40);
        float xp = a.SkillXp(Council.Def(Seat.Steward).Skills[0]);
        sim.Council.Day(sim, 0);
        Assert.Equal(2, sim.Council.LedgerDays(0).Count);
        Assert.Equal(planks + 40, sim.Council.Tally(0, 0)![ItemType.Plank.Index]);
        Assert.Equal(planks, sim.Council.Tally(0, 1)![ItemType.Plank.Index]);
        Assert.True(a.SkillXp(Council.Def(Seat.Steward).Skills[0]) > xp);
        // A better Steward shows more days of it; the ledger keeps at most LedgerKeep.
        int shown = sim.Council.LedgerShown(sim, 0);
        Master(sim, a, Seat.Steward);
        Assert.True(sim.Council.LedgerShown(sim, 0) > shown);
        Assert.Equal(Balance.LedgerKeep, sim.Council.LedgerShown(sim, 0));
        for (int d = 0; d < Balance.LedgerKeep + 5; d++) sim.Council.Day(sim, 0);
        Assert.Equal(Balance.LedgerKeep, sim.Council.LedgerDays(0).Count);
        // It saves and loads alike.
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.Equal(sim.Council.Tally(0, 3), loaded.Council.Tally(0, 3));
        // Empty the seat: no more tallies are taken.
        sim.Commands.Execute(new Appoint((byte)Seat.Steward, -1));
        sim.Council.Day(sim, 0);
        Assert.Equal(sim.Council.LedgerDays(0)[^1], loaded.Council.LedgerDays(0)[^1]);
    }

    [Fact]
    public void Commissions_NeedALoremaster_PutTheMomentFirst_AndAreMetByAWork()
    {
        var (settings, sim) = Colony();
        var a = Champions(sim)[0];
        var entry = sim.Chronicle.Of(0).First();
        Assert.Contains("seat a Loremaster", sim.Commands.Execute(new CommissionWork(entry.Id)));
        sim.Commands.Execute(new Appoint((byte)Seat.Loremaster, a.Id));
        Assert.Equal("No such moment in the colony's chronicle", sim.Commands.Execute(new CommissionWork(99_999)));
        Assert.Equal("A work is commissioned", sim.Commands.Execute(new CommissionWork(entry.Id)));
        Assert.Equal(entry.Id, sim.Council.Commissioned(0));
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(entry.Id, loaded.Council.Commissioned(0));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        // Another moment's work leaves it; its own meets it and teaches the Loremaster.
        float xp = a.SkillXp(SkillBook.Scholarship);
        sim.Council.WorkMade(sim, 0, entry.Id + 1000);
        Assert.Equal(entry.Id, sim.Council.Commissioned(0));
        sim.Council.WorkMade(sim, 0, entry.Id);
        Assert.Equal(-1, sim.Council.Commissioned(0));
        Assert.True(a.SkillXp(SkillBook.Scholarship) > xp);
        Assert.Equal("Nothing is commissioned", sim.Commands.Execute(new CommissionWork(-1)));
    }

    [Fact]
    public void TheFolkLimit_HoldsOnlyWhileAHearthkeeperSits()
    {
        var (settings, sim) = Colony();
        var a = Champions(sim)[0];
        Assert.Equal(int.MaxValue, sim.Council.FolkRoom(sim, 0));
        Assert.Contains("seat a Hearthkeeper", sim.Commands.Execute(new SetFolkLimit(5)));
        sim.Commands.Execute(new Appoint((byte)Seat.Hearthkeeper, a.Id));
        Assert.Equal("The halls take in folk up to 5", sim.Commands.Execute(new SetFolkLimit(5)));
        Assert.Equal(5, sim.Council.FolkLimit(0));
        int total = sim.Factions[0].Folk.Total;
        Assert.Equal(Math.Max(0, 5 - total), sim.Council.FolkRoom(sim, 0));
        sim.Factions[0].Folk.Welcome(10);
        Assert.Equal(0, sim.Council.FolkRoom(sim, 0));
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(5, loaded.Council.FolkLimit(0));
        // The seat empty: the limit is kept but nobody holds the gate.
        sim.Commands.Execute(new Appoint((byte)Seat.Hearthkeeper, -1));
        Assert.Equal(5, sim.Council.FolkLimit(0));
        Assert.Equal(int.MaxValue, sim.Council.FolkRoom(sim, 0));
    }

    [Fact]
    public void TheMuster_DraftsTheMilitia_WhenAWarBandNears_AndStandsThemDownAfter()
    {
        var (settings, sim, civ) = WithPeoples(34);
        var ch = Champions(sim);
        Assert.True(ch.Count >= 3);
        Assert.Contains("seat a Warden", sim.Commands.Execute(new SetMilitia(ch[1].Id, true)));
        sim.Commands.Execute(new Appoint((byte)Seat.Warden, ch[0].Id));
        Assert.Equal("Named to the militia", sim.Commands.Execute(new SetMilitia(ch[1].Id, true)));
        Assert.Equal("Named to the militia", sim.Commands.Execute(new SetMilitia(ch[2].Id, true)));
        Assert.Contains("already", sim.Commands.Execute(new SetMilitia(ch[2].Id, true)));
        Assert.Equal(2, sim.Council.Militia(0).Count);
        // A band far off: no muster yet.
        var band = sim.Civs.Wars.DevRaid(sim, civ.Id, 0, march: 20 * Balance.Day);
        Assert.NotNull(band);
        output.WriteLine($"band of {band!.Strength}, due in {band.Until - sim.Tick} ticks; the Warden musters {sim.Council.MusterLead(sim, 0)} ticks ahead");
        float xp = ch[0].SkillXp(SkillBook.Leadership);
        for (int i = 0; i < Balance.MusterCheck; i++) sim.Step();
        Assert.False(sim.Council.Mustering(0));
        Assert.False(ch[1].Drafted);
        // It draws within the Warden's lead: the militia is drafted, the Warden learns from it.
        band.Until = sim.Tick + sim.Council.MusterLead(sim, 0) / 2;
        for (int i = 0; i < Balance.MusterCheck; i++) sim.Step();
        Assert.True(sim.Council.Mustering(0));
        Assert.True(ch[1].Drafted && ch[2].Drafted);
        Assert.True(ch[0].SkillXp(SkillBook.Leadership) > xp);
        Assert.Contains(sim.Events, e => e.Faction == 0 && e.Text.Contains("sounds the muster"));
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.True(loaded.Council.Mustering(0));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        // The band turns for home: the muster stands down.
        band.Leg = BandLeg.Returning;
        for (int i = 0; i < Balance.MusterCheck; i++) sim.Step();
        Assert.False(sim.Council.Mustering(0));
        Assert.False(ch[1].Drafted || ch[2].Drafted);
        Assert.Equal("Taken off the militia", sim.Commands.Execute(new SetMilitia(ch[2].Id, false)));
    }

    [Fact]
    public void Haggling_NeedsAnEnvoy_OnceAnEnvoy_AndCutsTheTributeOrSoursThePeople()
    {
        var (_, sim, civ) = WithPeoples(33);
        var a = Champions(sim)[0];
        sim.Items.Drop(sim.Factions[0].Landing!.Value, ItemType.Plank, 100);
        civ.Warmth = 0;
        civ.Regard[0] = 0;
        civ.Grudge[0] = -30;
        civ.Warmth = Balance.CivWary - 5 - civ.Opinion(sim, 0);
        Envoy? envoy = null;
        for (int d = 0; d < 200 && envoy is null; d++)
        {
            civ.EnvoyDay[0] = -100;
            sim.Civs.RunDay(sim, live: true);
            envoy = sim.Civs.Diplomacy.Envoys.FirstOrDefault(e => e.Civ == civ.Id);
        }
        Assert.NotNull(envoy);
        Assert.Equal(EnvoyAim.Tribute, envoy!.Aim);
        while (envoy.Leg == EnvoyLeg.Coming) sim.Step();
        Assert.Contains("seat an Envoy", sim.Commands.Execute(new HaggleTribute(envoy.Id)));
        sim.Commands.Execute(new Appoint((byte)Seat.Envoy, a.Id));
        int asked = envoy.Goods.Sum(g => g.Count), opinion = civ.Opinion(sim, 0);
        float xp = a.SkillXp(SkillBook.Diplomacy);
        string said = sim.Commands.Execute(new HaggleTribute(envoy.Id));
        output.WriteLine(said);
        Assert.True(a.SkillXp(SkillBook.Diplomacy) > xp);
        if (said.Contains("talked down")) Assert.True(envoy.Goods.Sum(g => g.Count) < asked);
        else
        {
            Assert.Contains("will not bargain", said);
            Assert.Equal(asked, envoy.Goods.Sum(g => g.Count));
            Assert.True(civ.Opinion(sim, 0) < opinion);
        }
        Assert.True(sim.Council.HaggledWith(0, envoy.Id));
        Assert.Contains("already", sim.Commands.Execute(new HaggleTribute(envoy.Id)));
    }
}
