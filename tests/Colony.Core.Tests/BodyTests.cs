using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Injuries (docs/design/injuries.md): wounds to parts, bleeding, tending, infection, lost parts, constitution.</summary>
public class BodyTests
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

    private static TilePos At(int x, int y) => new(x, y, 4);
    private static BodyContext Plain(RaceBody? race = null) => new(Constitution.Average, race ?? new RaceBody(), 1f);

    [Fact]
    public void Constitution_TendsToAverage_WithRareOutliers()
    {
        const int n = 20000;
        int near = 0, high = 0, low = 0;
        long sum = 0;
        for (int i = 0; i < n; i++)
        {
            int v = Constitution.Roll(i * 7919 + 13, 0);
            sum += v;
            if (v is >= 80 and <= 120) near++;
            if (v > 130) high++;
            if (v < 70) low++;
            Assert.InRange(v, Constitution.Min, Constitution.Max);
        }
        Assert.InRange(sum / (float)n, 97f, 103f);
        Assert.True(near > n * 0.85f, $"only {near} of {n} near the middle");
        Assert.True(high > 0 && low > 0, "no outliers at all");
        Assert.True(high + low < n * 0.05f, $"{high + low} outliers of {n}");
    }

    [Fact]
    public void ACut_Bleeds_ThenClots_AndHeals()
    {
        var inj = new Injuries();
        var ctx = Plain();
        inj.Hit(BodyPart.LeftArm, DamageType.Cut, 15, 0, ctx);
        inj.Refresh(ctx);
        Assert.True(inj.Bleeding > 0);
        Assert.True(inj.PainShare > 0);
        Assert.True(inj.Manipulation < 1f);
        long t = 0;
        for (; t < 300; t += 10) inj.Tick(10, ctx, 1f, t, 1, true, out _);
        Assert.True(inj.Blood < 1f);
        for (; t < Balance.ClotTicks * 8; t += 10) inj.Tick(10, ctx, 1f, t, 1, true, out _);
        inj.Refresh(ctx); // (the colonist refreshes after each tick)
        Assert.Equal(0f, inj.Bleeding);
        for (; t < 40 * Balance.Day && inj.Wounds.Count > 0; t += 10) inj.Tick(10, ctx, 1f, t, 1, true, out _);
        inj.Refresh(ctx);
        Assert.Empty(inj.Wounds);
        Assert.Equal(1f, inj.Condition);
    }

    [Fact]
    public void Tending_BindsTheBleeding()
    {
        var inj = new Injuries();
        var ctx = Plain();
        inj.Hit(BodyPart.Torso, DamageType.Stab, 20, 0, ctx);
        inj.Refresh(ctx);
        float before = inj.Bleeding;
        Assert.True(inj.BleedingUntended);
        Assert.True(inj.NeedsTending(0));
        inj.Tend(0.8f, 0);
        inj.Refresh(ctx);
        Assert.False(inj.BleedingUntended);
        Assert.True(inj.Bleeding < before);
        Assert.True(inj.Wounds[0].Tended > 0);
    }

    [Fact]
    public void AnArteryUntended_BleedsOut_ButTendedItIsSurvived()
    {
        var ctx = Plain();
        var open = new Injuries();
        open.Hit(BodyPart.LeftLeg, DamageType.Cut, 20, 0, ctx, mortal: true);
        bool died = false;
        for (long t = 0; t < 2 * Balance.Day && !died; t += 10)
            died = (open.Tick(10, ctx, 1f, t, 1, true, out _) & Injuries.TickEvents.BledOut) != 0;
        Assert.True(died, "an open artery did not bleed out");

        var bound = new Injuries();
        bound.Hit(BodyPart.LeftLeg, DamageType.Cut, 20, 0, ctx, mortal: true);
        bound.Tend(0.9f, 0);
        for (long t = 0; t < 2 * Balance.Day; t += 10)
            Assert.Equal(Injuries.TickEvents.None, bound.Tick(10, ctx, 1f, t, 1, true, out _) & Injuries.TickEvents.BledOut);
    }

    [Fact]
    public void ACutThroughALimb_TakesIt_AndTheKaijinGrowItBack()
    {
        var plain = new Injuries();
        plain.Hit(BodyPart.LeftArm, DamageType.Cut, 40, 0, Plain());
        Assert.True(plain.IsLost(BodyPart.LeftArm));
        var crushed = new Injuries();
        crushed.Hit(BodyPart.LeftArm, DamageType.Blunt, 40, 0, Plain());
        Assert.False(crushed.IsLost(BodyPart.LeftArm)); // a club breaks a limb, it does not take it
        Assert.True(crushed.IsShattered(BodyPart.LeftArm));

        var kaijin = Catalog.Race(2).Body;
        Assert.True(kaijin.Regrows);
        var ctx = Plain(kaijin);
        var inj = new Injuries();
        inj.Hit(BodyPart.LeftArm, DamageType.Cut, 40, 0, ctx);
        Assert.True(inj.IsLost(BodyPart.LeftArm));
        bool back = false;
        for (long t = 0; t < 60 * Balance.Day && !back; t += 10)
            back = (inj.Tick(10, ctx, 1f, t, 1, true, out _) & Injuries.TickEvents.Regrown) != 0;
        Assert.True(back, "the arm never grew back");
        Assert.False(inj.IsLost(BodyPart.LeftArm));
    }

    [Fact]
    public void Races_TakeHarmAsTheirBodiesWould()
    {
        var dwarf = Catalog.Race(0).Body;
        var alien = Catalog.Race(1).Body;
        var kaijin = Catalog.Race(2).Body;
        Assert.True(dwarf.Harm[(int)DamageType.Blunt] < alien.Harm[(int)DamageType.Blunt]); // dense bones; hollow ones
        Assert.True(kaijin.Harm[(int)DamageType.Burn] > 1f);                                // soft wet skin
        Assert.True(kaijin.Harm[(int)DamageType.Frost] < 1f);                               // cold deep water
        Assert.True(alien.Immunity > 1f);
        Assert.True(kaijin.Healing > dwarf.Healing);
        foreach (var r in Catalog.Races) Assert.False(string.IsNullOrEmpty(r.Body.Hardiness), $"{r.Id} has no hardiness line");
    }

    [Fact]
    public void ABigBlow_FellsWhereverItLands_ASmallOneDoesNot()
    {
        var sim = Flat();
        var c = sim.AddColonist("Sturdy", At(10, 10));
        sim.Step();
        c.Constitution = Constitution.Average;
        c.TakeHit(sim, 10, "a pebble", doom: -1);
        Assert.False(c.Downed);
        Assert.True(c.Health < Colonist.MaxHealth);
        c.Health = Colonist.MaxHealth;
        Assert.Empty(c.Injuries.Wounds);
        c.TakeHit(sim, 2 * Colonist.MaxHealth, "a boulder", doom: -1);
        Assert.True(c.Downed);
    }

    [Fact]
    public void ADoctor_TendsAFallenColleague()
    {
        var sim = Flat();
        var doctor = sim.AddColonist("Doctor", At(8, 10));
        var hurt = sim.AddColonist("Hurt", At(14, 10));
        sim.Step();
        for (int i = 0; i < 6 && !hurt.Downed; i++) hurt.TakeHit(sim, 45, "a test", doom: -1, type: DamageType.Cut);
        Assert.True(hurt.Downed);
        Assert.True(hurt.Injuries.NeedsTending(sim.Tick));
        float xp = doctor.SkillXp(SkillBook.Medicine);
        for (int i = 0; i < 3000 && hurt.Injuries.NeedsTending(sim.Tick) && !hurt.Dead; i++) sim.Step();
        Assert.False(hurt.Injuries.NeedsTending(sim.Tick), "nobody tended the fallen");
        Assert.True(doctor.SkillXp(SkillBook.Medicine) > xp, "the doctor learned nothing");
    }

    [Fact]
    public void ASnapshot_KeepsWoundsAndSkills()
    {
        var sim = Flat();
        var c = sim.AddColonist("Scarred", At(10, 10));
        sim.Step();
        c.TakeHit(sim, 30, "a test", doom: -1, type: DamageType.Bite);
        c.Learn(sim, SkillBook.Mining, 500);
        var settings = new GameSettings(Seed: 1, Width: 32, Depth: 32, Height: 12, Colonists: 0, Colonies: 1);
        var copy = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(copy));
        var c2 = copy.Colonists.Single(x => x.Id == c.Id);
        Assert.Equal(c.Constitution, c2.Constitution);
        Assert.Equal(c.Injuries.Wounds.Count, c2.Injuries.Wounds.Count);
        Assert.Equal(c.Health, c2.Health);
        Assert.Equal(c.SkillLevel(SkillBook.Mining), c2.SkillLevel(SkillBook.Mining));
        for (int i = 0; i < 600; i++) { sim.Step(); copy.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(copy));
    }
}

/// <summary>Cave-ins and falls hurt through the body (docs/design/injuries.md, Cave-ins and falls).</summary>
public class FallTests
{
    private static ColonySim Flat(int size = 32)
    {
        var w = new VoxelWorld(size, size, 24);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w) { NeedsEnabled = false };
    }

    private static void Fill(VoxelWorld w, int x0, int y0, int z0, int x1, int y1, int z1)
    {
        for (int z = z0; z <= z1; z++)
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
            w.Set(x, y, z, TileType.Stone);
    }

    [Fact]
    public void AStepDown_HurtsNobody_AFallOfSeveralLevels_LandsOnALeg()
    {
        var sim = Flat();
        var stepper = sim.AddColonist("Stepper", new TilePos(6, 6, 5)); // one level over the ground
        var faller = sim.AddColonist("Faller", new TilePos(12, 12, 8)); // four
        sim.Step();
        Assert.Equal(4, stepper.Position.Z);
        Assert.Empty(stepper.Injuries.Wounds);
        Assert.Equal(4, faller.Position.Z);
        Assert.NotEmpty(faller.Injuries.Wounds);
        Assert.Contains(faller.Injuries.Wounds, w => Anatomy.Leg(w.Part)); // it landed on its feet
        Assert.True(faller.Health < Colonist.MaxHealth);
    }

    [Fact]
    public void ALongFall_FellsOrKills()
    {
        var sim = Flat();
        var c = sim.AddColonist("Unlucky", new TilePos(12, 12, 16));
        sim.Step();
        Assert.True(c.Downed || c.Dead || !sim.Colonists.Contains(c));
    }

    [Fact]
    public void ACaveIn_CrushesThoseUnderIt_AndABeastToo()
    {
        var sim = Flat();
        var w = sim.World;
        Fill(w, 10, 10, 4, 10, 10, 8); // a pillar holding up a slab at z=9
        Fill(w, 8, 8, 9, 12, 12, 9);
        Fill(w, 12, 12, 4, 12, 12, 7); // a block under the slab's corner, a gap of one between
        var c = sim.AddColonist("Miner", new TilePos(12, 12, 8));
        sim.Step();
        Assert.Equal(new TilePos(12, 12, 8), c.Position);
        Assert.Empty(c.Injuries.Wounds);
        w.Set(10, 10, 6, TileType.Air); // the pillar is cut
        sim.CheckSupport(new TilePos(10, 10, 6));
        Assert.Equal(1, sim.CaveInCount);
        Assert.NotEmpty(c.Injuries.Wounds);
        Assert.True(c.Health < Colonist.MaxHealth);
        sim.Step();
        Assert.False(w.IsSolid(c.Position.X, c.Position.Y, c.Position.Z)); // pushed up out of the rock
    }

    [Fact]
    public void Crushed_HarderTheFurtherTheRockFell()
    {
        var sim = Flat();
        var a = sim.AddColonist("A", new TilePos(6, 6, 4));
        var b = sim.AddColonist("B", new TilePos(9, 6, 4));
        sim.Step();
        a.Constitution = b.Constitution = Constitution.Average;
        a.Crushed(sim, 1);
        b.Crushed(sim, 8);
        Assert.True(b.Health < a.Health, $"a one-level slump left {a.Health}, eight levels {b.Health}");
    }
}
