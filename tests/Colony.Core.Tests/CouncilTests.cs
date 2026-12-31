using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Lore;
using Colony.Core.Net;

namespace Colony.Core.Tests;

/// <summary>The council (<see cref="Council"/>; docs/design/culture.md, The Council): seats, gifts, petitions, heirs.</summary>
public class CouncilTests
{
    private static (GameSettings Settings, ColonySim Sim) Colony(int seed = 8, int colonists = 6)
    {
        var settings = new GameSettings(Seed: seed, Width: 96, Depth: 96, Height: 48, Colonists: colonists, Colonies: 1);
        var sim = settings.Create();
        sim.Council.Ungated = true; // (seats open and held fully without a court: CourtTests and NobilityTests try those)
        for (int i = 0; i < 3; i++) sim.Step();
        return (settings, sim);
    }

    private static List<Colonist> Champions(ColonySim sim) => sim.Colonists.Where(c => Council.CanSit(c, 0)).OrderBy(c => c.Id).ToList();

    private static float E(ColonySim sim, Seat seat) => sim.Council.Effect(sim, 0, seat);

    [Fact]
    public void TheData_HasFiveSeats_NamedPerRace_EachWithWaysToAskFor()
    {
        Assert.Equal(Council.SeatCount, Council.Seats.Count);
        for (int i = 0; i < Council.SeatCount; i++)
        {
            var def = Council.Seats[i];
            Assert.Equal((Seat)i, def.Seat);
            Assert.NotEmpty(def.Ways);
            Assert.NotEqual("", def.Field);
            Assert.NotEqual("", Council.Effects(def.Seat, 1));
        }
        Assert.Equal("Warden", Council.Def(Seat.Warden).NameIn(0));
        Assert.Equal("Quartermaster", Council.Def(Seat.Steward).NameIn(1));
        Assert.Equal("Nestkeeper", Council.Def(Seat.Hearthkeeper).NameIn(2));
    }

    [Fact]
    public void Appointing_SeatsAChampion_MovesThemBetweenSeats_AndEmptiesASeat()
    {
        var (_, sim) = Colony();
        var a = Champions(sim)[0];
        var b = Champions(sim)[1];
        Assert.Equal(1f, sim.Council.WorkRate(sim, 0));
        Assert.Equal("Seated on the council", sim.Commands.Execute(new Appoint((byte)Seat.Steward, a.Id)));
        Assert.Equal(a.Id, sim.Council.Holder(0, Seat.Steward));
        Assert.Equal(Seat.Steward, sim.Council.SeatOf(0, a.Id));
        Assert.Equal(1 + Balance.StewardWork * E(sim, Seat.Steward), sim.Council.WorkRate(sim, 0), 0.0001f);
        // Moving to another seat leaves the first; a new holder unseats the old.
        sim.Commands.Execute(new Appoint((byte)Seat.Warden, a.Id));
        Assert.Equal(-1, sim.Council.Holder(0, Seat.Steward));
        Assert.Equal(1 + Balance.WardenStrike * E(sim, Seat.Warden), sim.Council.StrikeRate(sim, 0), 0.0001f);
        sim.Commands.Execute(new Appoint((byte)Seat.Warden, b.Id));
        Assert.Null(sim.Council.SeatOf(0, a.Id));
        Assert.Equal(b.Id, sim.Council.Holder(0, Seat.Warden));
        Assert.Equal("The seat stands empty", sim.Commands.Execute(new Appoint((byte)Seat.Warden, -1)));
        Assert.Equal(1f, sim.Council.StrikeRate(sim, 0));
        Assert.Equal("No such seat", sim.Commands.Execute(new Appoint(9, a.Id)));
        Assert.Contains("no such colonist", sim.Commands.Execute(new Appoint(0, 99_999)));
    }

    [Fact]
    public void EachSeat_GivesItsGift()
    {
        var (_, sim) = Colony();
        var ch = Champions(sim);
        for (int i = 0; i < Math.Min(Council.SeatCount, ch.Count); i++) sim.Commands.Execute(new Appoint((byte)i, ch[i].Id));
        Assert.Equal(1 + Balance.StewardWork * E(sim, Seat.Steward), sim.Council.WorkRate(sim, 0), 0.0001f);
        Assert.Equal(1 + Balance.WardenStrike * E(sim, Seat.Warden), sim.Council.StrikeRate(sim, 0), 0.0001f);
        Assert.Equal(1 / (1 + Balance.LoremasterLore * E(sim, Seat.Loremaster)), sim.Council.LoreTime(sim, 0), 0.0001f);
        Assert.Equal((int)MathF.Round(Balance.EnvoyOpinion * E(sim, Seat.Envoy)), sim.Council.Opinion(sim, 0));
        for (int i = 0; i < Math.Min(Council.SeatCount, ch.Count); i++) // each gift scales with its holder's skill in the seat's two skills
            Assert.Equal(Council.EffectAt(Council.Skill(ch[i], (Seat)i), 1), E(sim, (Seat)i), 0.0001f);
        Assert.Equal(1 + Balance.HearthFolk * E(sim, Seat.Hearthkeeper), sim.Council.FolkRate(sim, 0), 0.0001f);
    }

    [Fact]
    public void AfterSomeDays_AHolderPetitions_OnceInTheirLife()
    {
        var (_, sim) = Colony();
        var a = Champions(sim)[0];
        sim.Commands.Execute(new Appoint((byte)Seat.Loremaster, a.Id));
        sim.Council.Day(sim, 0);
        Assert.Null(sim.Council.PetitionOf(a.Id)); // too soon
        sim.Council.Backdate(0, Seat.Loremaster, Balance.PetitionDelayDays * Balance.Day);
        sim.Council.Day(sim, 0);
        var p = sim.Council.PetitionOf(a.Id);
        Assert.NotNull(p);
        Assert.Equal(Seat.Loremaster, p!.Seat);
        Assert.Contains(p.Kind, new[] { PetitionKind.Tomes, PetitionKind.Song, PetitionKind.Way });
        Assert.True(Council.Progress(sim, p) < p.Target);
        Assert.NotEqual("", Council.Wish(sim, p, 0));
        // Another seat, days later: still the one petition.
        sim.Commands.Execute(new Appoint((byte)Seat.Envoy, a.Id));
        sim.Council.Backdate(0, Seat.Envoy, 3 * Balance.PetitionDelayDays * Balance.Day);
        sim.Council.Day(sim, 0);
        Assert.Single(sim.Council.Petitions(0));
        Assert.Same(p, sim.Council.PetitionOf(a.Id));
    }

    [Fact]
    public void AGrantedPetition_StrengthensTheGift_ForGood_AndIsChronicled()
    {
        var (_, sim) = Colony();
        var a = Champions(sim)[0];
        sim.Commands.Execute(new Appoint((byte)Seat.Warden, a.Id));
        sim.Council.File(new Petition { Colonist = a.Id, Faction = 0, Seat = Seat.Warden, Kind = PetitionKind.Way, Arg = (int)Way.War, Target = 1, Asked = sim.Tick });
        sim.Council.Day(sim, 0);
        Assert.True(sim.Council.PetitionOf(a.Id)!.Open);
        sim.Commands.Execute(new AdoptWay((byte)Ways.AxisOf(Way.War), 2));
        sim.Council.Day(sim, 0);
        Assert.True(sim.Council.Honoured(a.Id));
        Assert.Equal(Balance.PetitionBoost, sim.Council.Strength(0, Seat.Warden));
        Assert.Equal(Balance.PetitionBoost * Council.EffectAt(Council.Skill(a, Seat.Warden), 1), E(sim, Seat.Warden), 0.0001f);
        Assert.Equal(1 + Balance.WardenStrike * E(sim, Seat.Warden), sim.Council.StrikeRate(sim, 0), 0.0001f);
        var entry = sim.Chronicle.All.Last();
        Assert.Equal((ChronicleKind.Council, 2), (entry.Kind, entry.Weight));
        Assert.Contains(a.Name, entry.Title);
        // The boost follows the councillor to another seat, and stays if the way is forsaken.
        sim.Commands.Execute(new AdoptWay((byte)Ways.AxisOf(Way.War), 0));
        sim.Commands.Execute(new Appoint((byte)Seat.Steward, a.Id));
        Assert.Equal(1 + Balance.StewardWork * E(sim, Seat.Steward), sim.Council.WorkRate(sim, 0), 0.0001f);
        Assert.Equal(1f, sim.Council.StrikeRate(sim, 0));
    }

    [Fact]
    public void ACouncillorsDeath_LeavesTheSeatEmpty_ForThePlayerToFill()
    {
        var (_, sim) = Colony();
        var ch = Champions(sim);
        var holder = ch[0];
        sim.Commands.Execute(new Appoint((byte)Seat.Hearthkeeper, holder.Id));
        sim.Commands.Execute(new Appoint((byte)Seat.Steward, ch[1].Id));
        ch[2].Joined = -50; // the longest in the colony, after the dead
        sim.Council.File(new Petition { Colonist = holder.Id, Faction = 0, Seat = Seat.Hearthkeeper, Kind = PetitionKind.Market, Arg = 0, Target = 1, Asked = sim.Tick });
        sim.QueueDeath(holder, "a test");
        sim.Step();
        Assert.Equal(-1, sim.Council.Holder(0, Seat.Hearthkeeper)); // nobody takes it by themselves: seats are filled by hand
        Assert.Equal(ch[1].Id, sim.Council.Holder(0, Seat.Steward));
        Assert.Null(sim.Council.PetitionOf(holder.Id));
        Assert.Contains(sim.Events, e => e.Text.Contains("stands empty") && e.Text.Contains(holder.Name));
    }

    [Fact]
    public void Petitions_AskForWhatTheColonyLacks()
    {
        var (_, sim) = Colony();
        var a = Champions(sim)[0];
        for (int seat = 0; seat < Council.SeatCount; seat++)
        {
            var p = Council.Roll(sim, 0, (Seat)seat, a.Id);
            Assert.NotNull(p);
            Assert.True(Council.Progress(sim, p!) < p.Target, $"{(Seat)seat} asked for {p.Kind}, already met");
            if (p.Kind == PetitionKind.Workshop) Assert.DoesNotContain(sim.Rooms.All, r => r.Faction == 0 && r.Type == Catalog.Workshops[p.Arg]);
        }
        // A way already kept is never asked for: with both the Loremaster's ways' axis kept one way, the other is not asked.
        sim.Commands.Execute(new AdoptWay((byte)Ways.AxisOf(Way.Written), 1));
        for (int id = 0; id < 40; id++)
            if (Council.Roll(sim, 0, Seat.Loremaster, id) is { Kind: PetitionKind.Way } w) Assert.Equal(Way.Spoken, (Way)w.Arg);
        // Foes struck down count toward a Warden's petition.
        int before = sim.Council.Felled(0);
        sim.Council.Fell(0);
        Assert.Equal(before + 1, sim.Council.Felled(0));
    }

    [Fact]
    public void TheCouncil_SurvivesASnapshot()
    {
        var (settings, sim) = Colony();
        sim.Council.StageDemo(sim, 0);
        sim.Council.Fell(0);
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        for (int i = 0; i < Council.SeatCount; i++)
        {
            Assert.Equal(sim.Council.Holder(0, (Seat)i), loaded.Council.Holder(0, (Seat)i));
            Assert.Equal(sim.Council.Since(0, (Seat)i), loaded.Council.Since(0, (Seat)i));
        }
        Assert.Equal(sim.Council.Petitions(0).Count(), loaded.Council.Petitions(0).Count());
        Assert.Equal(sim.Council.Felled(0), loaded.Council.Felled(0));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
    }
}
