using Colony.Core.Agents;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Folk bodies (docs/design/injuries.md, Folk): a plain pool of health, no limbs, healing whole by itself.</summary>
public class FolkBodyTests
{
    private static ColonySim Flat(int size = 32)
    {
        var w = new VoxelWorld(size, size, 12);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w) { NeedsEnabled = false };
    }

    private static Colonist Porter(ColonySim sim, string name, int x)
    {
        var c = sim.AddColonist(name, new TilePos(x, 10, 4), noNeeds: true);
        c.SetUpPorter(999);
        return c;
    }

    [Fact]
    public void Folk_KeepNoBody_AndTakeBlowsOffAPlainPool()
    {
        var sim = Flat();
        var folk = Porter(sim, "Clay", 10);
        sim.Step();
        Assert.True(folk.PlainBody);
        folk.TakeHit(sim, 30, "a test", doom: -1, type: DamageType.Cut);
        Assert.Same(Injuries.Whole, folk.Injuries); // no wounds kept, no parts to lose
        Assert.Empty(Injuries.Whole.Wounds);
        Assert.Equal(Colonist.MaxHealth - 30, folk.Health);
        Assert.Equal("hurt", folk.FolkHurt);
        folk.TakeHit(sim, 45, "a test", doom: -1, type: DamageType.Cut, at: BodyPart.LeftArm);
        Assert.Equal("badly hurt", folk.FolkHurt);
        Assert.True(folk.BothArms);
        Assert.Equal(1f, folk.BodyWork);
        folk.TakeHit(sim, 60, "a test", doom: -1);
        Assert.True(folk.Downed);
        Assert.Equal(0, folk.Health);
    }

    [Fact]
    public void Folk_HealByThemselves()
    {
        var sim = Flat();
        var folk = sim.AddColonist("Crab", new TilePos(10, 10, 4), noNeeds: true);
        sim.Step();
        folk.SetUpLevy(sim, 999); // (a levy lying hurt stays out; on its feet with no hall it goes home)
        folk.TakeHit(sim, 200, "a test", doom: -1);
        Assert.True(folk.Downed);
        int i = 0;
        for (; i < Balance.Day && folk.Downed; i++) sim.Step();
        Assert.False(folk.Downed, "it never got up");
        Assert.True(i <= Colonist.StandUpHealth * Balance.FolkHealTicks * 2 + 60, $"it took {i} ticks to get up");
        Assert.Same(Injuries.Whole, folk.Injuries);
        // Whole again given time (on its feet a point every FolkHealTicks), never past its cap.
        folk.HealBy(1000);
        Assert.Equal(folk.HealthCap, folk.Health);
        Assert.Null(folk.FolkHurt);
    }

    [Fact]
    public void Doctors_LeaveFolkBe()
    {
        var sim = Flat();
        var doctor = sim.AddColonist("Doctor", new TilePos(14, 10, 4));
        var folk = Porter(sim, "Pip", 10);
        sim.Step();
        folk.TakeHit(sim, 200, "a test", doom: -1, type: DamageType.Cut);
        float xp = doctor.SkillXp(SkillBook.Medicine);
        for (int i = 0; i < 300; i++) sim.Step();
        Assert.Equal(xp, doctor.SkillXp(SkillBook.Medicine));
        Assert.NotEqual(ColonistTask.Tend, doctor.Task);
    }

    [Fact]
    public void ASnapshot_SavesNoFolkBody_AndContinuesTheSame()
    {
        var sim = Flat();
        var folk = Porter(sim, "Clay", 10);
        var champion = sim.AddColonist("Champion", new TilePos(16, 10, 4));
        sim.Step();
        folk.TakeHit(sim, 40, "a test", doom: -1);
        champion.TakeHit(sim, 20, "a test", doom: -1, type: DamageType.Bite);
        var settings = new GameSettings(Seed: 1, Width: 32, Depth: 32, Height: 12, Colonists: 0, Colonies: 1);
        var copy = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(copy));
        var f2 = copy.Colonists.Single(c => c.Id == folk.Id);
        Assert.Equal(folk.Health, f2.Health);
        Assert.Same(Injuries.Whole, f2.Injuries);
        Assert.Equal(champion.Injuries.Wounds.Count, copy.Colonists.Single(c => c.Id == champion.Id).Injuries.Wounds.Count);
        for (int i = 0; i < 400; i++) { sim.Step(); copy.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(copy));
    }
}
