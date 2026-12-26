using Colony.Core.Civs;
using Colony.Core.Commands;
using Colony.Core.Lore;
using Colony.Core.Net;

namespace Colony.Core.Tests;

/// <summary>Ways: the customs a colony keeps (<see cref="Ways"/>; docs/design/culture.md, section 3).</summary>
public class WaysTests
{
    private static (GameSettings Settings, ColonySim Sim) Colony(int seed = 8)
    {
        var settings = new GameSettings(Seed: seed, Width: 96, Depth: 96, Height: 48, Colonists: 4, Colonies: 1);
        var sim = settings.Create();
        for (int i = 0; i < 3; i++) sim.Step(); // founded: one voice
        return (settings, sim);
    }

    [Fact]
    public void TheData_HasSixPairs_NamedPerRace_WithHolidaysOnTheCalendar()
    {
        Assert.Equal(Ways.AxisCount, Ways.Axes.Count);
        foreach (var axis in Ways.Axes)
            foreach (var side in new[] { axis.A, axis.B })
            {
                Assert.Equal(axis.Index, Ways.AxisOf(side.Way));
                Assert.Equal(side.Way, Ways.SideOf(axis.Index, side.Way == axis.A.Way ? 1 : 2));
                Assert.Equal(side.Way == axis.A.Way ? axis.B.Way : axis.A.Way, Ways.Opposite(side.Way));
                Assert.InRange(side.Season, 0, 3);
                Assert.InRange(side.Day, 1, Balance.SeasonDays);
                Assert.NotEqual("", Ways.Effects(side.Way));
                Assert.NotEqual("", Ways.Leans(side.Way));
            }
        Assert.Equal("Burn the dead", Ways.Def(Way.Burn).NameIn(0));
        Assert.Equal("Scatter the dead on the wind", Ways.Def(Way.Burn).NameIn(1));
        Assert.Equal("the Night of Lanterns", Ways.Def(Way.Burn).HolidayIn(2));
        Assert.Equal("Feast days", Ways.Def(Way.Feast).NameIn(2)); // no kaijin word: the plain one
    }

    [Fact]
    public void AVoice_TakesUpAWay_ForsakingGivesItBack_AndLeavesThePeopleSore()
    {
        var (_, sim) = Colony();
        Assert.Equal(1, sim.Ways.Voices(sim, 0));
        string took = sim.Commands.Execute(new AdoptWay(2, 1));
        Assert.Contains("takes up feast days", took);
        Assert.True(sim.Ways.Keeps(0, Way.Feast));
        Assert.True(sim.Ways.ChosenOf(0, 2));
        Assert.Equal(1, sim.Ways.Spent(0));
        var entry = sim.Chronicle.All.Last();
        Assert.Equal((ChronicleKind.Way, "The First Feast", 2), (entry.Kind, entry.Title, entry.Weight));
        Assert.Equal(1, sim.Ways.Voices(sim, 0)); // taking up a way gives no voice of its own
        Assert.Contains("no voice to spare", sim.Commands.Execute(new AdoptWay(3, 2)));
        // Changing sides on the same custom reuses its voice.
        Assert.Contains("takes up fast days", sim.Commands.Execute(new AdoptWay(2, 2)));
        Assert.True(sim.Ways.Keeps(0, Way.Fast) && !sim.Ways.Keeps(0, Way.Feast));
        Assert.True(sim.Ways.Sore(0, sim.Tick));
        // Forsaking: the voice comes back, and the colony is sore for days.
        Assert.Contains("forsakes", sim.Commands.Execute(new AdoptWay(2, 0)));
        Assert.Equal(Way.None, sim.Ways.Side(0, 2));
        Assert.Equal(0, sim.Ways.Spent(0));
        Assert.Equal(-Balance.WaySoreMood, sim.Ways.Mood(sim, 0), 0.001f);
        Assert.False(sim.Ways.Sore(0, sim.Tick + Balance.WaySoreDays * Balance.Day));
        Assert.Contains("takes up oaths of war", sim.Commands.Execute(new AdoptWay(3, 2)));
        Assert.Equal("No such custom", sim.Commands.Execute(new AdoptWay(9, 1)));
    }

    [Fact]
    public void AGreatMoment_GivesAnotherVoice_AndFourNotableOnesDo()
    {
        var (_, sim) = Colony();
        int before = sim.Ways.Voices(sim, 0);
        sim.Chronicle.Record(sim, 0, ChronicleKind.GreatWork, "The Raising of a Test", "a test", 3);
        Assert.Equal(before + 1, sim.Ways.Voices(sim, 0));
        for (int i = 0; i < Balance.WayNotablePerVoice; i++) sim.Chronicle.Record(sim, 0, ChronicleKind.Keep, $"The Finding of Keep {i}", "a test", 2);
        Assert.Equal(before + 2, sim.Ways.Voices(sim, 0));
    }

    [Fact]
    public void WhatAColonyKeepsDoing_ItTakesUp_ByItself_WithoutAVoice()
    {
        var (_, sim) = Colony();
        for (int i = 0; i < Balance.WayDrift - 1; i++) sim.Ways.Drift(sim, 0, Way.Open);
        Assert.Equal(Way.None, sim.Ways.Side(0, 1));
        Assert.Equal(Balance.WayDrift - 1, sim.Ways.LeanOf(0, 1));
        sim.Ways.Drift(sim, 0, Way.Closed); // one stranger turned away
        sim.Ways.Drift(sim, 0, Way.Open);
        sim.Ways.Drift(sim, 0, Way.Open);
        Assert.True(sim.Ways.Keeps(0, Way.Open));
        Assert.False(sim.Ways.ChosenOf(0, 1));
        Assert.Equal(0, sim.Ways.Spent(0));
        var entry = sim.Chronicle.All.Last();
        Assert.Equal((ChronicleKind.Way, "The Opening of the Gates", 1), (entry.Kind, entry.Title, entry.Weight));
        // Leaning the other way doesn't overturn a way kept: only forsaking does.
        for (int i = 0; i < 2 * Balance.WayDrift; i++) sim.Ways.Drift(sim, 0, Way.Closed);
        Assert.True(sim.Ways.Keeps(0, Way.Open));
        // A great work raised leans a colony toward oaths of craft.
        sim.Chronicle.Record(sim, 0, ChronicleKind.GreatWork, "The Raising of a Test", "a test", 3);
        Assert.Equal(4, sim.Ways.LeanOf(0, 3));
    }

    [Fact]
    public void AHoliday_FallsOnItsDate_AndCheersTheColony()
    {
        var (_, sim) = Colony();
        sim.Commands.Execute(new AdoptWay(0, 2)); // burn the dead
        var def = Ways.Def(Way.Burn);
        long day = (long)(def.Season * Balance.SeasonDays + def.Day - 1) * Balance.Day;
        Assert.Equal(Way.Burn, sim.Ways.HolidayOn(0, day));
        Assert.Equal(Way.None, sim.Ways.HolidayOn(0, day + Balance.Day));
        Assert.Equal(Way.Burn, sim.Ways.HolidayOn(0, day + (long)Calendar.YearDays * Balance.Day)); // every year
        Assert.Equal(Way.None, sim.Ways.HolidayOn(1, day));
    }

    [Fact]
    public void FeastDays_MakeColonistsHungrier_AndFastDaysLessSo()
    {
        int Eaten(Way? way)
        {
            var (_, sim) = Colony();
            if (way is { } w) sim.Commands.Execute(new AdoptWay((byte)Ways.AxisOf(w), (byte)(w == Way.Feast ? 1 : 2)));
            var c = sim.Colonists.First(x => !x.IsFolk);
            c.Satiety = Agents.Needs.FullSatiety * 4;
            int before = c.Satiety;
            for (int i = 0; i < 400; i++) sim.Step();
            return before - c.Satiety;
        }
        int plain = Eaten(null), feast = Eaten(Way.Feast), fast = Eaten(Way.Fast);
        Assert.InRange(feast, plain * 1.2, plain * 1.3);
        Assert.InRange(fast, plain * 0.75, plain * 0.85);
    }

    [Fact]
    public void ADeath_IsGrieved_LongerByThoseWhoEntomb_AndNotAtAllByThoseWhoBurn()
    {
        foreach (var (way, days) in new[] { (Way.None, Balance.GriefDays), (Way.Entomb, Balance.GriefDaysEntomb), (Way.Burn, Balance.GriefDaysBurn) })
        {
            var (_, sim) = Colony();
            if (way != Way.None) sim.Commands.Execute(new AdoptWay(0, (byte)(way == Way.Entomb ? 1 : 2)));
            var c = sim.Colonists.First(x => !x.IsFolk);
            sim.QueueDeath(c, "a test");
            sim.Step();
            long died = sim.Tick;
            Assert.Equal(days > 0, sim.Ways.Grieving(0, died));
            Assert.False(sim.Ways.Grieving(0, died + (long)days * Balance.Day));
        }
    }

    [Fact]
    public void ThePeoples_WarmToSharedWays_AndSourAtOpposedOnes()
    {
        var settings = new GameSettings(Seed: 31, Width: 256, Depth: 256, Height: 96, Colonists: 3, Colonies: 1)
            { Civs = new CivSettings(2, CivDifficulty.Normal, CivHistory.Young, Wild: 2) };
        var sim = settings.Create();
        for (int i = 0; i < 3; i++) sim.Step();
        var civ = sim.Civs.All.First(c => !c.Wild);
        civ.Ensure(sim.Factions.Count);
        int axis = Enumerable.Range(0, Ways.AxisCount).First(a => Ways.CivSide(civ, a) != Way.None);
        var theirs = Ways.CivSide(civ, axis);
        Assert.Equal(theirs, Ways.CivSide(civ, axis)); // a function of the civilization alone
        int baseline = civ.Opinion(sim, 0);
        sim.Commands.Execute(new AdoptWay((byte)axis, (byte)(theirs == Ways.Axes[axis].A.Way ? 1 : 2)));
        Assert.Equal((1, 0), sim.Ways.Accord(civ, 0));
        Assert.Equal(baseline + Balance.WayShared, civ.Opinion(sim, 0));
        sim.Commands.Execute(new AdoptWay((byte)axis, (byte)(theirs == Ways.Axes[axis].A.Way ? 2 : 1)));
        Assert.Equal((0, 1), sim.Ways.Accord(civ, 0));
        Assert.Equal(baseline - Balance.WayOpposed, civ.Opinion(sim, 0));
    }

    [Fact]
    public void Ways_TheirLeanings_AndGrief_SurviveASnapshot()
    {
        var (settings, sim) = Colony();
        sim.Commands.Execute(new AdoptWay(5, 1));
        for (int i = 0; i < Balance.WayDrift; i++) sim.Ways.Drift(sim, 0, Way.Hoard);
        sim.Ways.Drift(sim, 0, Way.Fast, 3);
        sim.QueueDeath(sim.Colonists.First(x => !x.IsFolk), "a test");
        sim.Step();
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        for (int a = 0; a < Ways.AxisCount; a++)
        {
            Assert.Equal(sim.Ways.Side(0, a), loaded.Ways.Side(0, a));
            Assert.Equal(sim.Ways.ChosenOf(0, a), loaded.Ways.ChosenOf(0, a));
            Assert.Equal(sim.Ways.LeanOf(0, a), loaded.Ways.LeanOf(0, a));
        }
        Assert.True(loaded.Ways.Keeps(0, Way.Written) && loaded.Ways.Keeps(0, Way.Hoard));
        Assert.True(loaded.Ways.Grieving(0, loaded.Tick));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
    }
}
