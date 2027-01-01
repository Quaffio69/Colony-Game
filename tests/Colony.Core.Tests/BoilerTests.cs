using Colony.Core.Commands;
using Colony.Core.Fluids;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>
/// Boilers and pipes (docs/design/world.md, Waterworks): a coal boiler burns charcoal for power only while a pump needs it,
/// haulers keep it fed, a magma boiler needs the deep heat, and a pump beside a pipe pours at the pipe's far end.
/// </summary>
public class BoilerTests
{
    private static ColonySim Flat(int colonists = 0, int size = 32)
    {
        var w = new VoxelWorld(size, size, 14);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        for (int z = 0; z <= 2; z++) w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w) { NeedsEnabled = false };
        for (int i = 0; i < colonists; i++) sim.AddColonist($"Hauler {i}", new TilePos(20 + i, 20, 3));
        return sim;
    }

    private static void Wall(ColonySim sim, int x, int y) => sim.World.Set(x, y, 3, TileType.Wall);

    [Fact]
    public void ACoalBoiler_PowersAPump_OnlyWhileItBurns_AndAPipeCarriesTheWater()
    {
        var sim = Flat();
        // A one-cell well walled at z=3 with a spring; the pump faces -y, so its outlet is (5,4,4) over the wall.
        for (int x = 4; x <= 6; x++) { Wall(sim, x, 4); Wall(sim, x, 6); }
        Wall(sim, 4, 5); Wall(sim, 6, 5);
        var pump = sim.Waterworks.AddPump(new TilePos(5, 5, 3), 3);
        sim.Water.AddSpring(new TilePos(5, 5, 3));
        var boiler = sim.Waterworks.AddBoiler(new TilePos(12, 12, 3), 0, magma: false);
        // A pipe from beside the outlet off to (10,3,4).
        for (int x = 5; x <= 10; x++) sim.Waterworks.AddPipe(new TilePos(x, 3, 4));
        Assert.Equal(new TilePos(10, 3, 4), sim.Waterworks.PipeEnd(pump));

        for (int i = 0; i < 400; i++) sim.Step();
        Assert.Equal(0, sim.Waterworks.Supply); // a cold boiler makes nothing
        Assert.Equal(Balance.BoilerFuelMax, boiler.Wants);

        sim.Waterworks.Fuel(boiler.Cell, 3);
        int fuel = boiler.Fuel;
        for (int i = 0; i < 2000; i++) sim.Step();
        Assert.True(boiler.Fuel < fuel, "it burns while the pump runs");
        Assert.True(pump.Pumped > 0 || sim.Water.MassAt(10, 3, 3) > 0, "the pump runs on steam");
        float far = sim.Water.MassAt(10, 3, 3) + sim.Water.MassAt(10, 3, 4);
        Assert.True(far > 0, "the water comes out at the far end of the pipe");

        // No demand, no burning: the pump taken away, the fire banks.
        sim.Waterworks.Remove(pump.Cell);
        int banked = boiler.Fuel;
        for (int i = 0; i < 400; i++) sim.Step();
        Assert.Equal(banked, boiler.Fuel);
    }

    [Fact]
    public void APumpStack_LiftsWaterStraightUp_ABodyALevel_AndPoursItBehindItsTop()
    {
        var sim = Flat();
        // A pit a level down with a spring in it; the stack stands on the bank beside it, facing it (+x).
        sim.World.Set(10, 10, 2, TileType.Air);
        sim.Water.AddSpring(new TilePos(10, 10, 2));
        Wall(sim, 8, 10); sim.World.Set(8, 10, 4, TileType.Wall); // a ledge behind it, two levels up, for the outlet
        var bottom = new TilePos(9, 10, 3);
        Assert.Contains("intake", sim.Constructions.CanPlacePump(bottom, 2, 3)); // facing the ledge: no water there
        sim.World.Set(9, 10, 6, TileType.Stone);
        Assert.Contains("blocked 3 levels up", sim.Constructions.CanPlacePump(bottom, 0, 4));
        sim.World.Set(9, 10, 6, TileType.Air);
        Assert.Contains("lifting 3 levels", sim.Commands.Execute(new Commands.PlacePump(bottom, 0, 3)));
        Assert.Equal(3, sim.Constructions.Count);
        foreach (var bp in sim.Constructions.All.ToList()) sim.CompleteConstruction(bp);
        var head = sim.Waterworks.HeadOf(bottom.Offset(0, 0, 2))!;
        Assert.Equal(bottom, head.Cell);
        Assert.Equal(3, head.Bodies);
        Assert.Equal(new TilePos(10, 10, 2), head.Intake);
        Assert.Equal(new TilePos(8, 10, 5), head.Outlet);
        Assert.Single(sim.Waterworks.Heads());

        var boiler = sim.Waterworks.AddBoiler(new TilePos(20, 20, 3), 0, magma: false);
        sim.Waterworks.Fuel(boiler.Cell, 10);
        for (int i = 0; i < 1500; i++) sim.Step();
        Assert.Equal(3 * Waterworks.PumpPower, sim.Waterworks.Demand, 0.01f); // a pump's power a body
        Assert.True(head.Pumped > 0, "it draws from the pit");
        float up = sim.Water.MassAt(8, 10, 5) + sim.Water.MassAt(7, 10, 5) + sim.Water.MassAt(7, 10, 4) + sim.Water.MassAt(7, 10, 3);
        Assert.True(up > 0, "the water comes out behind its top, three levels up");

        // A stack is saved as one.
        var loaded = Net.Snapshot.Load(Net.Snapshot.Take(sim, new Net.GameSettings(1, 32, 32, 14, 0, 1)));
        Assert.Equal(3, loaded.Waterworks.HeadOf(bottom)!.Bodies);
        Assert.Equal(Net.StateHash.Compute(sim), Net.StateHash.Compute(loaded));
    }

    [Fact]
    public void APumpSetOnAPipesEnd_LiftsWhatThePipeBrings_HigherStill()
    {
        var sim = Flat();
        // A one-body stack at a pit with a spring; a pipe from its outlet west to (5,10,3); a two-body stack standing a level
        // up with its intake elbow dipped into that end.
        sim.World.Set(10, 10, 2, TileType.Air);
        sim.Water.AddSpring(new TilePos(10, 10, 2));
        var a = sim.Waterworks.AddPump(new TilePos(9, 10, 3), 0, stack: true);
        for (int x = 5; x <= 8; x++) sim.Waterworks.AddPipe(new TilePos(x, 10, 3));
        var b = sim.Waterworks.AddPump(new TilePos(4, 10, 4), 0, stack: true);
        sim.Waterworks.AddPump(new TilePos(4, 10, 5), 0, stack: true);
        Assert.True(sim.Waterworks.Fed(b));
        Assert.False(sim.Waterworks.Fed(a));
        Assert.Same(b, sim.Waterworks.Feeds(a));
        Assert.Null(sim.Waterworks.PipeEnd(a)); // its water goes on up the next pump, not out of the pipe
        Assert.Equal(new TilePos(3, 10, 5), b.Outlet);
        for (int x = 0; x <= 3; x++) for (int y = 9; y <= 11; y++) sim.World.Set(x, y, 4, TileType.Stone); // a ledge two levels up to catch it
        for (int i = 0; i < 2; i++) sim.Waterworks.Fuel(sim.Waterworks.AddBoiler(new TilePos(20 + i * 2, 20, 3), 0, magma: false).Cell, 10);
        for (int i = 0; i < 1500; i++) sim.Step();
        Assert.True(a.Pumped > 0 && b.Pumped > 0, "both lift");
        float ledge = 0;
        for (int x = 0; x <= 3; x++) for (int y = 9; y <= 11; y++) ledge += sim.Water.MassAt(x, y, 5);
        Assert.True(ledge > 0, "the water comes out behind the second pump's top, on the ledge two levels up");
    }

    [Fact]
    public void APipesEnd_PoursALevelDown_WhereTheCellBelowIsOpen()
    {
        var sim = Flat();
        sim.World.Set(10, 10, 2, TileType.Air);
        sim.Water.AddSpring(new TilePos(10, 10, 2));
        var a = sim.Waterworks.AddPump(new TilePos(9, 10, 3), 0, stack: true);
        for (int y = 10; y <= 14; y++) sim.Waterworks.AddPipe(new TilePos(8, y, 3));
        sim.World.Set(8, 14, 2, TileType.Air); // a cistern under the far end
        Assert.Equal(new TilePos(8, 14, 3), sim.Waterworks.PipeEnd(a));
        Assert.Equal(new TilePos(8, 14, 2), Waterworks.Pour(sim.World, new TilePos(8, 14, 3)));
        Assert.Equal(new TilePos(8, 13, 3), Waterworks.Pour(sim.World, new TilePos(8, 13, 3))); // over rock: at the end itself
        sim.Waterworks.Fuel(sim.Waterworks.AddBoiler(new TilePos(20, 20, 3), 0, magma: false).Cell, 10);
        for (int i = 0; i < 1500; i++) sim.Step();
        Assert.True(sim.Water.MassAt(8, 14, 2) > 0, "it fills the cistern below the end");
    }
    [Fact]
    public void APipeOverAPit_FillsItToTheTopOfTheLevelUnderThePipe_AndNoHigher()
    {
        var sim = Flat();
        sim.World.Set(10, 10, 2, TileType.Air);
        sim.Water.AddSpring(new TilePos(10, 10, 2), head: 0); // (never floods the ground itself)
        var a = sim.Waterworks.AddPump(new TilePos(9, 10, 3), 0, stack: true);
        for (int y = 10; y <= 16; y++) sim.Waterworks.AddPipe(new TilePos(8, y, 3));
        // A pit two levels deep (z 1 and 2) under the pipe's far end, which lies on the ground's level (z 3).
        for (int x = 7; x <= 9; x++) for (int y = 14; y <= 16; y++) { sim.World.Set(x, y, 2, TileType.Air); sim.World.Set(x, y, 1, TileType.Air); }
        sim.Waterworks.Fuel(sim.Waterworks.AddBoiler(new TilePos(20, 20, 3), 0, magma: false).Cell, 40);
        for (int i = 0; i < 8000; i++) sim.Step();
        Assert.True(a.Pumped > 0 || sim.Water.MassAt(8, 15, 1) > 0);
        Assert.True(sim.Water.MassAt(8, 15, 1) >= Water.Full * 0.95f, "the pit's bottom fills");
        Assert.True(sim.Water.MassAt(8, 15, 2) >= Water.Full * 0.95f, "the level under the pipe fills to the top");
        for (int x = 6; x <= 10; x++) for (int y = 13; y <= 17; y++) Assert.False(sim.Water.IsWet(new TilePos(x, y, 3)), $"none on the pipe's own level ({x},{y})");
        Assert.Equal(7, sim.Water.Level(new TilePos(8, 15, 2)));
    }


    [Fact]
    public void Haulers_FeedACoalBoiler_WithCharcoal()
    {
        var sim = Flat(colonists: 2);
        var boiler = sim.Waterworks.AddBoiler(new TilePos(10, 10, 3), 0, magma: false);
        var charcoal = Catalog.Item("charcoal");
        sim.Items.Drop(new TilePos(24, 24, 3), charcoal, 30);
        for (int i = 0; i < 6000 && boiler.Fuel < (Balance.BoilerFuelMax - 1) * Balance.BoilerStepsPerCharcoal; i++) sim.Step();
        Assert.True(boiler.Fuel >= (Balance.BoilerFuelMax - 1) * Balance.BoilerStepsPerCharcoal, $"fed ({boiler.Fuel})");
        Assert.True(sim.Items.UnitsOf(charcoal) <= 30 - (Balance.BoilerFuelMax - 1));
    }

    [Fact]
    public void AMagmaBoiler_NeedsTheDeepHeat_PipesRiseFromBelow()
    {
        var sim = Flat();
        Assert.NotNull(sim.Constructions.CanPlace(StructureKind.Pipe, new TilePos(8, 8, 5))); // hanging in the air
        Assert.Null(sim.Constructions.CanPlace(StructureKind.Pipe, new TilePos(8, 8, 3)));
        sim.Waterworks.AddPipe(new TilePos(8, 8, 3));
        Assert.Null(sim.Constructions.CanPlace(StructureKind.Pipe, new TilePos(8, 8, 4))); // a riser on a pipe
        if (sim.World.Geology is { } g)
        {
            int deep = g.BedrockTop(8, 8) + Balance.MagmaReach;
            Assert.Equal(deep >= 3, Waterworks.DeepHeat(sim.World, new TilePos(8, 8, 3)));
        }
        else Assert.NotNull(sim.Constructions.CanPlace(StructureKind.MagmaBoiler, new TilePos(12, 12, 3))); // no geology, no magma
    }

    [Fact]
    public void ARunOfPipe_IsLaidInOneGo_SpanningAGapOfFive_ButNotWider()
    {
        var sim = Flat();
        for (int x = 10; x <= 14; x++) for (int z = 1; z <= 2; z++) sim.World.Set(x, 5, z, TileType.Air);  // a channel five wide
        for (int x = 20; x <= 25; x++) for (int z = 1; z <= 2; z++) sim.World.Set(x, 9, z, TileType.Air);  // six wide
        Assert.NotNull(sim.Constructions.CanPlace(StructureKind.Pipe, new TilePos(12, 5, 3))); // alone it has nothing under it

        sim.Commands.Execute(new PlacePipeRun(new TilePos(6, 5, 3), new TilePos(18, 5, 3)));
        for (int x = 6; x <= 18; x++) Assert.True(sim.Constructions.At(new TilePos(x, 5, 3)) is { Kind: StructureKind.Pipe }, $"x {x}");
        var mid = sim.Constructions.At(new TilePos(12, 5, 3))!;
        Assert.True(mid.Remote && TileInfo.IsSolid(sim.World.Get(mid.Cell.Offset(0, 0, -1))), "a span is built from a held end");

        sim.Commands.Execute(new PlacePipeRun(new TilePos(16, 9, 3), new TilePos(28, 9, 3)));
        Assert.Null(sim.Constructions.At(new TilePos(22, 9, 3))); // too wide: the gap is left
        Assert.NotNull(sim.Constructions.At(new TilePos(18, 9, 3)));
        Assert.NotNull(sim.Constructions.At(new TilePos(27, 9, 3)));

        sim.Commands.Execute(new SetDevMode(true, true)); // dev mode builds at once
        for (int i = 0; i < 3; i++) sim.Step();
        Assert.True(sim.Waterworks.IsPipe(new TilePos(12, 5, 3)), "the span built");
    }

    [Fact]
    public void ARunsEnd_JutsOutOverAPit_UpToTwo()
    {
        var sim = Flat();
        for (int x = 10; x <= 13; x++) for (int y = 11; y <= 14; y++) for (int z = 1; z <= 2; z++) sim.World.Set(x, y, z, TileType.Air); // a pit
        var lay = sim.Constructions.PlacePipeRun(new TilePos(6, 12, 3), new TilePos(11, 12, 3), 0, out var why, dryRun: true);
        Assert.Null(why);
        Assert.Equal(6, lay.Count); // four on the ground, two out over the pit
        sim.Constructions.PlacePipeRun(new TilePos(6, 13, 3), new TilePos(12, 13, 3), 0, out why, dryRun: true);
        Assert.Contains("juts out at most 2", why);
        sim.Commands.Execute(new PlacePipeRun(new TilePos(6, 12, 3), new TilePos(11, 12, 3)));
        Assert.True(sim.Constructions.At(new TilePos(11, 12, 3)) is { Remote: true, Kind: StructureKind.Pipe });
        sim.Commands.Execute(new SetDevMode(true, true));
        for (int i = 0; i < 3; i++) sim.Step();
        Assert.True(sim.Waterworks.IsPipe(new TilePos(11, 12, 3)), "the spout built");
        Assert.Equal(new TilePos(11, 12, 2), Waterworks.Pour(sim.World, new TilePos(11, 12, 3))); // it pours into the pit
    }
}
