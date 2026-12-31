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
}
