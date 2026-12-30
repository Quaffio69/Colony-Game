using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Net;
using Colony.Core.Relics;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Regrowing lost parts (docs/design/injuries.md): the kaijin by nature, anyone by a mending rite (a relic spent
/// at an alchemy circle).</summary>
public class RiteTests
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

    /// <summary>An alchemy room with a built circle, a skilled alchemist, a maimed colonist and a relic the colony holds.</summary>
    private static (Colonist Alchemist, Colonist Maimed, Relic Relic) Stage(ColonySim sim, int alchemy = 5000)
    {
        sim.Rooms.InstantBuild = true;
        sim.Commands.Execute(new PaintRoom("alchemy", At(4, 4), At(9, 9)));
        sim.Commands.Execute(new PlacePart("alchemy.attunement_circle", At(6, 6), false, 1));
        var alchemist = sim.AddColonist("Alchemist", At(14, 6));
        var maimed = sim.AddColonist("Maimed", At(20, 14));
        sim.Step();
        alchemist.Learn(sim, SkillBook.Alchemy, alchemy);
        maimed.TakeHit(sim, 60, "a test", doom: -1, type: DamageType.Cut, at: BodyPart.LeftArm);
        Assert.True(maimed.Injuries.IsLost(BodyPart.LeftArm), "the arm should be lost");
        var relic = sim.Relics.Forge(sim, RelicKind.Horn, Rarity.Storied, 2, "Testhorn", alchemist.Position);
        sim.Relics.Give(sim, relic, alchemist, null);
        return (alchemist, maimed, relic);
    }

    [Fact]
    public void AMendingRite_SpendsTheRelic_AndMakesTheColonistWhole()
    {
        var sim = Flat();
        var (alchemist, maimed, relic) = Stage(sim);
        Assert.True(alchemist.SkillLevel(SkillBook.Alchemy) >= Balance.RiteAlchemy);
        float xp = alchemist.SkillXp(SkillBook.Alchemy);
        string said = sim.Commands.Execute(new AskRite(relic.Id, maimed.Id, At(5, 5)));
        Assert.Single(sim.Rites.All);
        Assert.Contains("whole", said);
        bool carried = false, laid = false;
        var circle = Rites.Circle(sim.Rooms.RoomAt(At(5, 5))!)!;
        for (int i = 0; i < 6000 && sim.Rites.All.Count > 0; i++)
        {
            sim.Step();
            carried |= maimed.CarriedBy >= 0;
            if (sim.Rites.All.Count > 0 && sim.Rites.All[0].Placed)
            {
                laid = true;
                Assert.Equal(circle.Origin, maimed.Position); // it lies in the circle while the rite is worked
            }
        }
        Assert.True(carried, "nobody carried the patient to the circle");
        Assert.True(laid, "the patient was never laid in the circle");
        Assert.Empty(sim.Rites.All);
        Assert.Equal(RelicPlace.Lost, relic.Place);
        Assert.False(maimed.Injuries.IsLost(BodyPart.LeftArm));
        Assert.Empty(maimed.Injuries.Wounds);
        Assert.Equal(1f, maimed.Injuries.Blood);
        Assert.True(alchemist.SkillXp(SkillBook.Alchemy) > xp, "the alchemist learned nothing");
    }

    [Fact]
    public void ARite_AsksASkilledAlchemist_ACircle_AndSomethingToMend()
    {
        var sim = Flat();
        var (alchemist, maimed, relic) = Stage(sim, alchemy: 1);
        Assert.Contains("whole already", sim.Commands.Execute(new AskRite(relic.Id, alchemist.Id, At(5, 5))));
        Assert.Contains("of yours there", sim.Commands.Execute(new AskRite(relic.Id, maimed.Id, At(20, 20))));
        Assert.Contains("hold", sim.Commands.Execute(new AskRite(relic.Id + 99, maimed.Id, At(5, 5))));
        sim.Commands.Execute(new AskRite(relic.Id, maimed.Id, At(5, 5)));
        Assert.Single(sim.Rites.All);
        Assert.Contains("already promised", sim.Commands.Execute(new AskRite(relic.Id, maimed.Id, At(5, 5))));
        for (int i = 0; i < 1500; i++) sim.Step();
        Assert.Single(sim.Rites.All); // nobody skilled enough: it waits
        Assert.NotEqual(RelicPlace.Lost, relic.Place);
        sim.Commands.Execute(new CancelRite(relic.Id));
        Assert.Empty(sim.Rites.All);
    }

    [Fact]
    public void ARite_IsSaved()
    {
        var sim = Flat();
        var (_, maimed, relic) = Stage(sim, alchemy: 1);
        sim.Commands.Execute(new AskRite(relic.Id, maimed.Id, At(5, 5)));
        var settings = new GameSettings(Seed: 1, Width: 32, Depth: 32, Height: 12, Colonists: 0, Colonies: 1);
        var copy = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(copy));
        Assert.Single(copy.Rites.All);
        for (int i = 0; i < 200; i++) { sim.Step(); copy.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(copy));
    }
}
