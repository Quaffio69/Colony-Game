using Colony.Core.Commands;
using Colony.Core.Fluids;
using Colony.Core.Items;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>
/// Pumps and pipes connect by one rule however they were built (docs/design/world.md, Waterworks): a stack draws from a pipe
/// in its intake cell, or (where that cell is solid) from a pipe straight ahead on its level or one under it; demolishing a
/// body takes the whole stack; the same pieces built in any order, or pulled down and put back, connect the same way.
/// </summary>
public class PumpFeedTests
{
    private static ColonySim Flat()
    {
        var w = new VoxelWorld(32, 32, 14);
        for (int y = 0; y < 32; y++) for (int x = 0; x < 32; x++) for (int z = 0; z <= 2; z++) w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w) { NeedsEnabled = false };
        sim.World.Set(10, 10, 2, TileType.Air);
        sim.Water.AddSpring(new TilePos(10, 10, 2), head: 0);
        sim.Waterworks.AddBoiler(new TilePos(20, 20, 3), 0, magma: true);
        sim.Waterworks.AddBoiler(new TilePos(22, 20, 3), 0, magma: true);
        sim.Commands.Execute(new SetDevMode(true, true)); // built at once
        return sim;
    }

    private static readonly TilePos A = new(9, 10, 3), B = new(3, 10, 3);

    private static int Planks(ColonySim sim)
    {
        int n = 0;
        for (int y = B.Y - 3; y <= B.Y + 3; y++) for (int x = B.X - 3; x <= B.X + 3; x++) for (int z = 2; z <= 5; z++)
            if (sim.Items.TryGet(new TilePos(x, y, z), out var p) && p.Type == ItemType.Plank) n += p.Count;
        return n;
    }

    private static void Settle(ColonySim sim) { for (int i = 0; i < 3; i++) sim.Step(); }

    private static void PlaceA(ColonySim sim) => Assert.Contains("lifting", sim.Commands.Execute(new PlacePump(A, 0, 1)));
    private static void PlaceRun(ColonySim sim) => sim.Commands.Execute(new PlacePipeRun(new TilePos(8, 10, 3), new TilePos(4, 10, 3)));
    // B stands on the ground at the run's west end, facing it (+x): its intake cell (4,10,2) is rock, so the pipe ahead feeds it.
    private static void PlaceB(ColonySim sim) => Assert.Contains("lifting", sim.Commands.Execute(new PlacePump(B, 0, 2)));

    private static void AssertChained(ColonySim sim)
    {
        var a = sim.Waterworks.HeadOf(A)!;
        var b = sim.Waterworks.HeadOf(B)!;
        Assert.Equal(new TilePos(4, 10, 3), sim.Waterworks.FeedOf(b));
        Assert.Null(sim.Waterworks.FeedOf(a));
        Assert.Same(b, sim.Waterworks.Feeds(a));
        for (int i = 0; i < 600; i++) sim.Step();
        Assert.True(a.Pumped > 0 && b.Pumped > 0, "the water goes up both");
    }

    [Fact]
    public void AStack_DrawsFromAPipeAheadOnItsOwnLevel_InAnyOrder()
    {
        var first = Flat(); // pipe, then the pumps
        PlaceRun(first); Settle(first); PlaceA(first); PlaceB(first); Settle(first);
        AssertChained(first);

        var second = Flat(); // the pumps' source first, then the pipe planned and the second stack on it before anything is built
        PlaceA(second); PlaceRun(second); PlaceB(second); Settle(second);
        AssertChained(second);

        var third = Flat(); // the second stack refused with no pipe to draw from, placed once the pipe is planned
        Assert.Contains("pipe to draw from", third.Commands.Execute(new PlacePump(B, 0, 2)));
        PlaceRun(third); PlaceB(third); PlaceA(third); Settle(third);
        AssertChained(third);
    }

    [Fact]
    public void AStack_SetOnAPipesEnd_StandsOnItAndDrawsFromIt()
    {
        var sim = Flat();
        PlaceA(sim);
        PlaceRun(sim);
        Settle(sim);
        // A stack standing on the run's last length (4,10,3), facing away over rock.
        var on = new TilePos(4, 10, 4);
        Assert.Null(sim.Constructions.CanPlacePump(on, 2, 1));
        sim.Commands.Execute(new PlacePump(on, 2, 1));
        Settle(sim);
        var top = sim.Waterworks.HeadOf(on)!;
        Assert.Equal(new TilePos(4, 10, 3), sim.Waterworks.FeedOf(top));
        Assert.Same(top, sim.Waterworks.Feeds(sim.Waterworks.HeadOf(A)!));
    }

    [Fact]
    public void Demolishing_AnyBody_TakesTheWholeStack_AndPuttingItBack_ConnectsAsBefore()
    {
        var sim = Flat();
        PlaceA(sim); PlaceRun(sim); PlaceB(sim); Settle(sim);
        AssertChained(sim);
        int planks = Planks(sim);
        sim.Commands.Execute(new Demolish(B, B)); // (a box of ground cells takes down what stands over them: here the top body)
        Assert.Null(sim.Waterworks.At(B));
        Assert.Null(sim.Waterworks.At(B.Offset(0, 0, 1)));
        Assert.Equal(planks + 2 * Constructions.Cost(StructureKind.Pump).Count, Planks(sim));
        Assert.Null(sim.Waterworks.Feeds(sim.Waterworks.HeadOf(A)!)); // the pipe's end pours now
        Assert.Equal(new TilePos(4, 10, 3), sim.Waterworks.PipeEnd(sim.Waterworks.HeadOf(A)!));

        // Back again, then the pipe pulled up and laid again, then the first pump: it connects the same each time.
        PlaceB(sim); Settle(sim);
        AssertChained(sim);
        sim.Commands.Execute(new Demolish(new TilePos(4, 10, 2), new TilePos(8, 10, 2)));
        Assert.Null(sim.Waterworks.Feeds(sim.Waterworks.HeadOf(A)!));
        PlaceRun(sim); Settle(sim);
        AssertChained(sim);
        sim.Commands.Execute(new Demolish(A.Offset(0, 0, -1), A.Offset(0, 0, -1)));
        PlaceA(sim); Settle(sim);
        AssertChained(sim);
    }

    [Fact]
    public void DiggingOutAnIntake_TurnsAStackToTheWaterThere()
    {
        var sim = Flat();
        PlaceA(sim); PlaceRun(sim); PlaceB(sim); Settle(sim);
        var b = sim.Waterworks.HeadOf(B)!;
        Assert.NotNull(sim.Waterworks.FeedOf(b));
        Assert.Same(b, sim.Waterworks.Feeds(sim.Waterworks.HeadOf(A)!));
        sim.World.Set(4, 10, 2, TileType.Air); // the rock under the pipe ahead dug out: its intake reaches open air now
        Assert.Null(sim.Waterworks.FeedOf(b));
        Assert.Null(sim.Waterworks.Feeds(sim.Waterworks.HeadOf(A)!)); // noticed without anything being built
    }
}
