using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Nature;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Animals and buildings (docs/design/wildlife.md, Keeping clear of buildings): no animal but a raider goes through a
/// door, into a machine or into a room from outside; animals at ease and roaming groups keep their distance.</summary>
public class WildlifeShyTests
{
    private static ColonySim Flat(int size = 96)
    {
        var w = new VoxelWorld(size, size, 12);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w) { NeedsEnabled = false };
    }

    private static TilePos At(int x, int y) => new(x, y, 4);
    private static TilePos Ground(int x, int y) => new(x, y, 3);
    private static AnimalKind K(string id) => Animals.ById(id);

    /// <summary>A house of thin walls over x0..x1, y0..y1 (level 4) with a door in the middle of its west side.</summary>
    private static void House(ColonySim sim, int x0, int y0, int x1, int y1)
    {
        var w = sim.World;
        byte wall = EdgeInfo.Make(EdgeKind.Wall, 0), door = EdgeInfo.Make(EdgeKind.Door, 0);
        int mid = (y0 + y1) / 2;
        for (int y = y0; y <= y1; y++)
        {
            w.SetEdge(At(x0 - 1, y), EdgeInfo.East, y == mid ? door : wall);
            w.SetEdge(At(x1, y), EdgeInfo.East, wall);
        }
        for (int x = x0; x <= x1; x++)
        {
            w.SetEdge(At(x, y0 - 1), EdgeInfo.North, wall);
            w.SetEdge(At(x, y1), EdgeInfo.North, wall);
        }
    }

    private static bool Inside(TilePos p, int x0, int y0, int x1, int y1) => p.X >= x0 && p.X <= x1 && p.Y >= y0 && p.Y <= y1;

    /// <summary>Runs, failing if the animal is ever inside the box.</summary>
    private static void NeverInside(ColonySim sim, Animal a, int ticks, int x0, int y0, int x1, int y1, string what)
    {
        for (int i = 0; i < ticks; i++)
        {
            sim.Step();
            Assert.False(Inside(a.Position, x0, y0, x1, y1), $"{what} got in, at {a.Position} by tick {sim.Tick}");
        }
    }

    [Fact]
    public void AWanderingOrFleeingAnimal_NeverGoesInThroughADoor()
    {
        var sim = Flat();
        House(sim, 40, 40, 46, 46);
        Assert.True(Wildlife.DoorBetween(sim.World, At(39, 43), At(40, 43)));
        Assert.True(Wildlife.DoorBetween(sim.World, At(39, 42), At(40, 43))); // (a diagonal past the door's corner)
        Assert.False(Wildlife.DoorBetween(sim.World, At(30, 43), At(31, 43)));

        var deer = sim.Wildlife.Spawn(sim, K("red_deer"), At(36, 43));
        deer.Mode = AnimalMode.Wander;
        deer.Goal = At(43, 43);
        deer.Home = At(43, 43);
        NeverInside(sim, deer, 1500, 40, 40, 46, 46, "a wandering deer");

        var hare = sim.Wildlife.Spawn(sim, K("hare"), At(37, 43));
        hare.Mode = AnimalMode.Flee;
        hare.Threat = At(25, 43);
        hare.ModeUntil = sim.Tick + 400;
        NeverInside(sim, hare, 400, 40, 40, 46, 46, "a fleeing hare");
    }

    [Fact]
    public void AnAnimalAtEase_NeverWalksIntoAWorkshop_NorOntoItsMachines_ButARaiderComesIn()
    {
        var sim = Flat();
        Assert.True(sim.Rooms.Paint(RoomType.Carpentry, Ground(60, 60), Ground(66, 66)) > 0);
        var crate = sim.Rooms.Place(PartType.OutputCrate, At(60, 63), false);
        Assert.NotNull(crate);
        var deer = sim.Wildlife.Spawn(sim, K("red_deer"), At(55, 63));
        deer.Mode = AnimalMode.Wander;
        deer.Goal = At(63, 63);
        NeverInside(sim, deer, 1500, 60, 60, 66, 66, "a deer");

        // A raider besetting the colony goes where its people are (into the workshop), though not onto the crate.
        var wolf = sim.Wildlife.Spawn(sim, K("dire_wolf"), At(52, 64));
        wolf.Mode = AnimalMode.Raid;
        wolf.RaidFaction = 0;
        wolf.Home = wolf.Goal = At(64, 64);
        wolf.ModeUntil = sim.Tick + 2000;
        bool got = false;
        for (int i = 0; i < 1500 && !got; i++)
        {
            sim.Step();
            got = Inside(wolf.Position, 61, 60, 66, 66);
            Assert.NotEqual(At(60, 63), wolf.Position);
        }
        Assert.True(got, $"the raider stayed out, at {wolf.Position}");
    }

    [Fact]
    public void AnAnimalAtEase_MovesItsRangeAwayFromBuildings()
    {
        var sim = Flat(128);
        Assert.True(sim.Rooms.Paint(RoomType.Carpentry, Ground(60, 60), Ground(64, 64)) > 0);
        var deer = sim.Wildlife.Spawn(sim, K("red_deer"), At(52, 62));
        deer.Home = At(62, 62);
        Assert.True(sim.Wildlife.NearBuilt(sim, 52, 62));
        for (int i = 0; i < Balance.Day; i++) sim.Step();
        Assert.False(sim.Wildlife.NearBuilt(sim, deer.Position.X, deer.Position.Y), $"the deer is still at {deer.Position}");
        Assert.False(sim.Wildlife.NearBuilt(sim, deer.Home.X, deer.Home.Y), $"its range is still round {deer.Home}");
    }

    [Fact]
    public void RoamingGroups_KeepClearOfBuildings_AndTheBuiltMapFollowsTheWorld()
    {
        var sim = Flat(256);
        sim.Wildlife.Spawning = true;
        Assert.False(sim.Wildlife.NearBuilt(sim, 130, 130));
        Assert.True(sim.Rooms.Paint(RoomType.Carpentry, Ground(128, 128), Ground(134, 134)) > 0);
        Assert.True(sim.Wildlife.NearBuilt(sim, 130, 130));
        Assert.True(sim.Wildlife.NearBuilt(sim, 130, 130 - Balance.WildShy));
        Assert.False(sim.Wildlife.NearBuilt(sim, 130, 130 - Balance.WildShy - 16));
        // A roof far off counts too, and taking it down clears it again.
        sim.World.SetRoof(At(20, 220), 1);
        Assert.True(sim.Wildlife.NearBuilt(sim, 20, 220));
        sim.World.SetRoof(At(20, 220), 0);
        Assert.False(sim.Wildlife.NearBuilt(sim, 20, 220));

        // A herd whose way runs straight through the workshop goes round it (or turns off), never in among it.
        var deer = sim.Wildlife.AddRoamer(sim, K("red_deer"), 3, 131, 60);
        (deer.ToX, deer.ToY) = (131, 200);
        int moved = 0;
        for (int i = 0; i < Balance.RoamEvery * 40; i++)
        {
            int x = deer.X, y = deer.Y;
            sim.Step();
            if (deer.X != x || deer.Y != y) moved++;
            Assert.False(sim.Wildlife.NearBuilt(sim, deer.X, deer.Y), $"the herd walked in among the buildings, to {deer.X},{deer.Y}");
        }
        Assert.True(moved > 10, "the herd stood still");
    }
}
