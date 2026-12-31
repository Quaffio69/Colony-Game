using Colony.Core.Agents;
using Colony.Core.World;
using Colony.Core.Net;

namespace Colony.Core.Tests;

/// <summary>
/// Callings (docs/design/people.md, Callings): a champion's calling is the field of skills it has earned the most experience
/// in, past a floor; no calling takes more than its share of the colony; the calling held leans against a change; its work is
/// what the champion likes; it is saved.
/// </summary>
public class CallingTests
{
    private static ColonySim Colony(int colonists)
    {
        var w = new VoxelWorld(32, 32, 8);
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < 32; x++)
            w.Set(x, y, 0, TileType.Stone);
        var sim = new ColonySim(w) { NeedsEnabled = false };
        for (int i = 0; i < colonists; i++)
        {
            var c = sim.AddColonist($"Champion {i}", new TilePos(2 + i, 2, 1));
            c.StartSkillsBlank();
        }
        return sim;
    }

    private static int Of(string id) => Callings.All.First(k => k.Id == id).Index;

    [Fact]
    public void TheData_Loads_EveryCallingNamedPerRace_TheFirstTheLabourer()
    {
        Assert.Equal("labourer", Callings.Def(Callings.Labourer).Id);
        Assert.Empty(Callings.Def(Callings.Labourer).Skills);
        Assert.True(Callings.All.Count >= 10);
        foreach (var k in Callings.All.Skip(1)) Assert.NotEmpty(k.Skills);
        Assert.Equal("Excavator", Callings.Def(Of("miner")).NameIn(1));
        Assert.Equal(Callings.All.Count, Callings.All.Select(k => k.Colour).Distinct().Count()); // a colour each
    }

    [Fact]
    public void ACalling_IsTheFieldMostWorked_PastTheFloor()
    {
        var sim = Colony(3);
        var (a, b, c) = (sim.Colonists[0], sim.Colonists[1], sim.Colonists[2]);
        a.SetSkillXp(SkillBook.Mining, 900);
        a.SetSkillXp(SkillBook.Farming, 400);
        b.SetSkillXp(SkillBook.Medicine, 600);
        c.SetSkillXp(SkillBook.Mining, Balance.CallingFloorXp - 1); // not yet
        Callings.Assign(sim, 0);
        Assert.Equal(Of("miner"), a.Calling);
        Assert.Equal(Of("healer"), b.Calling);
        Assert.Equal(Callings.Labourer, c.Calling);
        Assert.Equal(Labor.Designations, a.PreferredWork); // a miner likes digging
        Assert.Equal(Labor.Industry, b.PreferredWork); // a healer, tending (industry)
    }

    [Fact]
    public void ACalling_SumsItsField()
    {
        var sim = Colony(1);
        var a = sim.Colonists[0];
        a.SetSkillXp(SkillBook.Mining, 500);
        a.SetSkillXp(SkillBook.Construction, 300);
        a.SetSkillXp(SkillBook.Def(0).Id == "carpentry" ? 0 : SkillBook.All.ToList().FindIndex(s => s.Id == "carpentry"), 300);
        Callings.Assign(sim, 0);
        Assert.Equal(Of("builder"), a.Calling); // construction and carpentry together outweigh mining
    }

    [Fact]
    public void NoCalling_TakesMoreThanItsShare_TheRestTakeTheirNextBest()
    {
        var sim = Colony(10);
        for (int i = 0; i < 10; i++)
        {
            sim.Colonists[i].SetSkillXp(SkillBook.Mining, 1000 + i * 10);
            if (i % 2 == 0) sim.Colonists[i].SetSkillXp(SkillBook.Farming, 300);
        }
        Callings.Assign(sim, 0);
        int cap = Callings.Cap(10);
        Assert.Equal(4, cap);
        var miners = sim.Colonists.Where(c => c.Calling == Of("miner")).ToList();
        Assert.Equal(cap, miners.Count);
        Assert.All(miners, m => Assert.True(m.Id >= sim.Colonists[6].Id)); // the four best miners
        // The rest: farmers where they can be (also capped), else labourers.
        var farmers = sim.Colonists.Where(c => c.Calling == Of("farmer")).ToList();
        Assert.True(farmers.Count is > 0 and <= 4);
        Assert.All(farmers, f => Assert.Equal(300, f.SkillXp(SkillBook.Farming)));
        Assert.All(sim.Colonists.Where(c => c.Calling == Callings.Labourer), c => Assert.Equal(0, c.SkillXp(SkillBook.Farming)));
        Assert.Equal(2, Callings.Cap(1)); // a small colony may still have two of a calling
    }

    [Fact]
    public void TheCallingHeld_LeansAgainstAChange()
    {
        var sim = Colony(1);
        var a = sim.Colonists[0];
        a.SetSkillXp(SkillBook.Mining, 1000);
        Callings.Assign(sim, 0);
        Assert.Equal(Of("miner"), a.Calling);
        a.SetSkillXp(SkillBook.Farming, 1100); // a little more, not enough
        Callings.Assign(sim, 0);
        Assert.Equal(Of("miner"), a.Calling);
        a.SetSkillXp(SkillBook.Farming, 1300); // now well past it
        Callings.Assign(sim, 0);
        Assert.Equal(Of("farmer"), a.Calling);
    }

    [Fact]
    public void Callings_AreSaved_AndInTheStateHash()
    {
        var settings = new GameSettings(Seed: 8, Width: 64, Depth: 64, Height: 48, Colonists: 4, Colonies: 1);
        var sim = settings.Create();
        sim.Colonists[0].SetSkillXp(SkillBook.Medicine, 5000);
        Callings.Assign(sim, 0);
        Assert.Equal(Of("healer"), sim.Colonists[0].Calling);
        ulong hash = StateHash.Compute(sim);
        var copy = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(Of("healer"), copy.Colonists[0].Calling);
        Assert.Equal(hash, StateHash.Compute(copy));
        sim.Colonists[1].Calling = (byte)Of("trader");
        Assert.NotEqual(hash, StateHash.Compute(sim));
    }
}
