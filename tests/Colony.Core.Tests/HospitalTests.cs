using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Hospitals (docs/design/injuries.md, Hospitals): beds set up from its crates, patients, doctors, medicine.</summary>
public class HospitalTests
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

    /// <summary>A hospital room with its crates stocked by hand: beds and medicine as haulers would bring them.</summary>
    private static (Room Room, Hospital Hospital) Open(ColonySim sim, int beds, int medicine = 10)
    {
        sim.Commands.Execute(new PaintRoom("hospital", At(4, 4), At(11, 9)));
        for (int i = 0; i < Hospitals.Interval * 2 + 1; i++) sim.Step();
        var room = sim.Rooms.All.Single(r => r.Type.IsHospital);
        var h = sim.Hospitals.Of(room.Id)!;
        sim.Commands.Execute(new SetHospital(At(5, 5), beds, 1, medicine));
        for (int i = 0; i < Hospitals.Interval + 1; i++) sim.Step();
        var crates = room.PartsWithRole(PartRole.Input).Select(p => p.Cells[0]).ToList();
        Assert.True(crates.Count >= (medicine > 0 ? 2 : 1), $"the hospital kept {crates.Count} crates");
        Assert.Contains(room.InputNeeds(), n => n.Item == Hospitals.BedItem(1) && n.Wanted == beds);
        if (medicine > 0) Assert.Contains(room.InputNeeds(), n => n.Item == Hospitals.Medicine && n.Wanted == medicine);
        sim.Items.Deliver(crates[0], Hospitals.BedItem(1), beds);
        if (medicine > 0) sim.Items.Deliver(crates[1], Hospitals.Medicine, medicine);
        for (int i = 0; i < Hospitals.Interval + 1; i++) sim.Step();
        return (room, h);
    }

    [Fact]
    public void BedsDelivered_AreSetUp_AndConsumed()
    {
        var sim = Flat();
        var (room, h) = Open(sim, beds: 3);
        var beds = sim.Hospitals.BedsIn(room.Id).ToList();
        Assert.Equal(3, beds.Count);
        Assert.Equal(0, sim.Items.UnitsOf(Hospitals.BedItem(1))); // taken from the crate: part of the hospital now
        foreach (var b in beds)
        {
            Assert.Contains(b.Head, room.Cells);
            Assert.Contains(b.Foot, room.Cells);
            Assert.Null(sim.Rooms.PartAt(b.Head));
        }
        Assert.Equal(beds.Count * 2, beds.SelectMany(b => new[] { b.Head, b.Foot }).Distinct().Count());
        Assert.DoesNotContain(room.InputNeeds(), n => n.Item == Hospitals.BedItem(1)); // no more wanted
        // The floor erased: the beds come back as goods where they stood.
        sim.Commands.Execute(new EraseRoom(At(4, 4), At(11, 9)));
        for (int i = 0; i < Hospitals.Interval + 1; i++) sim.Step();
        Assert.Empty(sim.Hospitals.Beds);
        Assert.Empty(sim.Hospitals.All);
        Assert.Equal(3, sim.Items.UnitsOf(Hospitals.BedItem(1)));
    }

    [Fact]
    public void TheHurt_LieInItsBeds_AndItsDoctorTreatsThemWithMedicine()
    {
        var sim = Flat();
        var (room, h) = Open(sim, beds: 2);
        var doctor = sim.AddColonist("Doctor", At(16, 6));
        var hurt = sim.AddColonist("Hurt", At(20, 12));
        sim.Step();
        Assert.Contains("Doctor", sim.Commands.Execute(new AssignDoctor(At(5, 5), doctor.Id, true)));
        Assert.Equal(h, sim.Hospitals.DoctorAt(doctor.Id));
        hurt.TakeHit(sim, 18, "a test", doom: -1, type: DamageType.Cut, at: BodyPart.LeftArm);
        Assert.False(hurt.Downed);
        Assert.True(hurt.Injuries.WantsHospital);
        float xp = doctor.SkillXp(SkillBook.Medicine);
        int medicine = sim.Hospitals.MedicineIn(sim, room);
        int i = 0;
        for (; i < 2000 && !hurt.InHospital; i++) sim.Step();
        Assert.True(hurt.InHospital, $"the hurt colonist never lay down in the hospital ({hurt.Describe()})");
        Assert.Contains(sim.Hospitals.BedsIn(room.Id), b => b.Head == hurt.Position);
        for (; i < 4000 && sim.Hospitals.MedicineIn(sim, room) == medicine; i++) sim.Step();
        Assert.True(sim.Hospitals.MedicineIn(sim, room) < medicine, $"no medicine was used: doctor {doctor.Describe()} med {doctor.Priority(Work.Medicine)}, patient {hurt.Describe()} wounds {string.Join(";", hurt.Injuries.Wounds.Select(w => $"{w.Severity:0.0}/{w.Tended:0.00}@{w.TendedAt}"))} tick {sim.Tick}");
        Assert.True(doctor.SkillXp(SkillBook.Medicine) > xp, "the doctor learned nothing");
        Assert.All(hurt.Injuries.Wounds.Where(w => !w.Regrow), w => Assert.True(w.Tended >= 0.5f, $"tended only {w.Tended:0.00}"));
        for (; i < 30000 && hurt.InHospital; i++) sim.Step();
        Assert.False(hurt.InHospital, "the patient never left its bed");
        Assert.True(hurt.Injuries.Mended);
    }

    [Fact]
    public void AHospitalBed_HealsFasterThanSleepingOnTheFloor()
    {
        float Left(bool hospital)
        {
            var sim = Flat();
            if (hospital) Open(sim, beds: 1, medicine: 0);
            var c = sim.AddColonist("Hurt", At(20, 12));
            sim.Step();
            c.TakeHit(sim, 18, "a test", doom: -1, type: DamageType.Blunt, at: BodyPart.LeftLeg);
            c.Injuries.Wounds[0].Infection = -1; // (never festers: a festering wound heals slower, by chance)
            c.Constitution = Constitution.Average; // (the same body in both)
            int i = 0;
            if (hospital)
            {
                for (; i < 2000 && !c.InHospital; i++) sim.Step();
                Assert.True(c.InHospital);
            }
            else { c.Rest = 0; c.SleepNow(); }
            float before = c.Injuries.Wounds.Sum(w => w.Severity);
            for (int k = 0; k < 600; k++) { sim.Step(); if (hospital) Assert.True(c.InHospital, $"up at {k}: {c.Describe()}"); }
            return before - c.Injuries.Wounds.Sum(w => w.Severity);
        }
        float bed = Left(true), floor = Left(false);
        Assert.True(bed > floor * 1.2f, $"healed {bed:0.0} in a hospital bed against {floor:0.0} asleep");
    }

    [Fact]
    public void ASnapshot_KeepsHospitals()
    {
        var sim = Flat();
        var (room, h) = Open(sim, beds: 2);
        var doctor = sim.AddColonist("Doctor", At(16, 6));
        sim.Step();
        sim.Commands.Execute(new AssignDoctor(At(5, 5), doctor.Id, true));
        var settings = new GameSettings(Seed: 1, Width: 32, Depth: 32, Height: 12, Colonists: 0, Colonies: 1);
        var copy = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(copy));
        Assert.Equal(2, copy.Hospitals.Beds.Count);
        Assert.Equal([doctor.Id], copy.Hospitals.All.Single().Doctors);
        for (int i = 0; i < 300; i++) { sim.Step(); copy.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(copy));
    }
}
