using Colony.Core.Navigation;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

public class DesignationTests
{
    private static (VoxelWorld, Designations) Setup()
    {
        var w = new VoxelWorld(8, 8, 4);
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
            w.Set(x, y, 0, TileType.Stone);
        return (w, new Designations(w));
    }

    /// <summary>Solid block of stone up to <paramref name="surface"/>.</summary>
    private static VoxelWorld Block(int size, int height, int surface)
    {
        var w = new VoxelWorld(size, size, height);
        for (int z = 0; z <= surface; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            w.Set(x, y, z, TileType.Stone);
        return w;
    }

    [Fact]
    public void OnlySolidInBoundsTiles_CanBeDesignated()
    {
        var (_, d) = Setup();
        Assert.True(d.Designate(new TilePos(1, 1, 0)));
        Assert.False(d.Designate(new TilePos(1, 1, 0)));  // duplicate
        Assert.False(d.Designate(new TilePos(1, 1, 1)));  // air
        Assert.False(d.Designate(new TilePos(-1, 1, 0))); // out of bounds
        Assert.Equal(1, d.Count);
    }

    [Fact]
    public void Box_DesignatesAndCancels_InAnyCornerOrder()
    {
        var (_, d) = Setup();
        Assert.Equal(12, d.DesignateBox(new TilePos(5, 4, 1), new TilePos(2, 2, 0))); // 4x3 solid at z=0
        Assert.Equal(4, d.CancelBox(new TilePos(2, 2, 0), new TilePos(5, 2, 0)));
        Assert.Equal(8, d.Count);
    }

    [Fact]
    public void AHugeBox_StopsAtTheOrderLimit_TopLevelsFirst_PerColony()
    {
        var w = Block(256, 6, 2); // 196,608 solid tiles, more than the cap
        var d = new Designations(w);
        int n = d.DesignateBox(new TilePos(-50, -50, -10), new TilePos(999, 999, 99)); // corners far outside the world
        Assert.Equal(Balance.MaxOrders, n);
        Assert.True(d.LimitReached);
        Assert.Contains("order limit", d.LimitNote);
        for (int y = 0; y < 256; y += 37)
        for (int x = 0; x < 256; x += 41)
            Assert.True(d.Contains(new TilePos(x, y, 2)), "the top level is designated first");
        Assert.False(d.Contains(new TilePos(255, 255, 0)));

        Assert.False(d.Designate(new TilePos(255, 255, 0))); // full
        Assert.True(d.Complete(new TilePos(0, 0, 2)));
        Assert.True(d.Designate(new TilePos(255, 255, 0))); // room again
        Assert.True(d.Designate(new TilePos(254, 255, 0), DesignationKind.Dig, faction: 1)); // another colony has its own limit
        Assert.Equal(Balance.MaxOrders, d.OrdersOf(0));
        Assert.Equal(1, d.OrdersOf(1));

        Assert.Equal(1, d.DesignateBox(new TilePos(0, 0, 0), new TilePos(0, 0, 0), DesignationKind.Dig, 1)); // a fresh box resets the flag
        Assert.False(d.LimitReached);
    }

    [Fact]
    public void Complete_DigsOrCarves_AndRemovesDesignation()
    {
        var (w, d) = Setup();
        var dig = new TilePos(3, 3, 0);
        var carve = new TilePos(4, 4, 0);
        d.Designate(dig);
        d.Designate(carve, DesignationKind.UpDownStair);

        Assert.True(d.Complete(dig));
        Assert.True(d.Complete(carve));
        Assert.Equal(TileType.Air, w.Get(dig));
        Assert.Equal(TileType.UpDownStair, w.Get(carve));
        Assert.Equal(0, d.Count);
        Assert.False(d.Complete(new TilePos(5, 5, 0))); // never designated
    }

    [Fact]
    public void Claims_AreExclusive_AndClearedOnCancel()
    {
        var (_, d) = Setup();
        var p = new TilePos(2, 2, 0);
        d.Designate(p);
        Assert.True(d.Claim(p, 1));
        Assert.False(d.Claim(p, 2));
        Assert.Equal(0, d.UnclaimedCount);
        d.Release(p, 2); // not the owner: ignored
        Assert.True(d.IsClaimedBy(p, 1));
        d.Cancel(p);
        Assert.False(d.IsClaimed(p));
    }

    [Fact]
    public void StairDesignations_CombineDirections_LikeDF()
    {
        Assert.Equal(TileType.UpDownStair, Designations.Result(DesignationKind.UpStair, TileType.DownStair));
        Assert.Equal(TileType.UpDownStair, Designations.Result(DesignationKind.DownStair, TileType.UpStair));
        Assert.Equal(TileType.UpStair, Designations.Result(DesignationKind.UpStair, TileType.Stone));
        Assert.Equal(TileType.Air, Designations.Result(DesignationKind.Dig, TileType.UpDownStair));

        var w = Block(8, 8, 4);
        var d = new Designations(w);
        w.Set(2, 2, 4, TileType.DownStair);
        Assert.False(d.Designate(new TilePos(2, 2, 4), DesignationKind.DownStair)); // already that
        Assert.True(d.Designate(new TilePos(2, 2, 4), DesignationKind.UpStair));
        Assert.True(d.Designate(new TilePos(3, 3, 4), DesignationKind.Dig));
    }

    [Fact]
    public void StairsBox_PutsDownOnTop_UpDownBetween_UpAtTheBottom()
    {
        var w = Block(8, 12, 9);
        var d = new Designations(w);
        // Corners in any order, spanning levels 9..5.
        Assert.Equal(2 * 5, d.DesignateStairs(new TilePos(2, 2, 5), new TilePos(3, 2, 9)));
        Assert.True(d.TryGet(new TilePos(2, 2, 9), out var top) && top == DesignationKind.DownStair);
        Assert.True(d.TryGet(new TilePos(3, 2, 7), out var mid) && mid == DesignationKind.UpDownStair);
        Assert.True(d.TryGet(new TilePos(3, 2, 5), out var bottom) && bottom == DesignationKind.UpStair);

        // A single level gets up/down stairs; the world's bottom layer is never designated.
        Assert.Equal(1, d.DesignateStairs(new TilePos(5, 5, 3), new TilePos(5, 5, 3)));
        Assert.True(d.TryGet(new TilePos(5, 5, 3), out var single) && single == DesignationKind.UpDownStair);
        d.DesignateStairs(new TilePos(6, 6, 0), new TilePos(6, 6, 2));
        Assert.False(d.Contains(new TilePos(6, 6, 0)));
    }

    [Theory]
    [InlineData(1, 1, 6)]
    [InlineData(2, 2, 8)]
    [InlineData(1, 3, 2)]
    public void CompletedStaircase_ConnectsSurfaceToBottom(int sizeX, int sizeY, int depth)
    {
        const int surface = 10;
        var w = Block(12, 16, surface);
        var d = new Designations(w);
        int bottomLevel = surface - depth + 1;
        var a = new TilePos(4, 4, surface);
        var b = new TilePos(4 + sizeX - 1, 4 + sizeY - 1, bottomLevel);

        Assert.Equal(sizeX * sizeY * depth, d.DesignateStairs(a, b));
        foreach (var p in d.All.Keys.ToList()) d.Complete(p);
        Assert.Equal(TileType.UpStair, w.Get(4, 4, bottomLevel));

        var top = new TilePos(1, 1, surface + 1);
        Assert.True(Movement.IsStandable(w, top));
        var down = Pathfinder.FindNearest(w, top, p => p.Z == bottomLevel, out var reached);
        Assert.NotNull(down);
        Assert.Equal(bottomLevel, reached.Z);
        Assert.NotNull(Pathfinder.FindPath(w, reached, top)); // and back up

        // Every level change on the way is a cheap stair move.
        var cost = Pathfinder.PathCost(w, top, down)!.Value;
        Assert.True(cost <= depth * Movement.StairCost + 6, $"cost {cost}");
    }
}

public class StairCommandTests
{
    [Fact]
    public void AShaftDugDownToAHall_GetsABuiltStairOnTheHallFloor()
    {
        // Stone up to level 8, a hall dug at level 4: a shaft from 8 down to 4 must end on an up stair in the hall, which
        // can't be carved (the cell is open), so it is built. (A playtest's shaft ended in a dead end above its hall.)
        var w = new VoxelWorld(8, 8, 12);
        for (int z = 0; z <= 8; z++)
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
            w.Set(x, y, z, TileType.Stone);
        for (int y = 2; y <= 5; y++)
        for (int x = 2; x <= 5; x++)
            w.Set(x, y, 4, TileType.Air);
        var sim = new ColonySim(w);
        var reply = new Colony.Core.Commands.DesignateStairs(new TilePos(3, 3, 4), new TilePos(3, 3, 8)).Apply(sim);
        Assert.Contains("1 built from planks", reply);
        Assert.True(sim.Designations.TryGet(new TilePos(3, 3, 5), out var k5) && k5 == DesignationKind.UpDownStair);
        Assert.True(sim.Designations.TryGet(new TilePos(3, 3, 8), out var k8) && k8 == DesignationKind.DownStair);
        var stair = Assert.Single(sim.Constructions.All);
        Assert.Equal(StructureKind.Stair, stair.Kind);
        Assert.Equal(new TilePos(3, 3, 4), stair.Target);
        Assert.Equal((int)TileType.UpStair, stair.Material);
    }

    private static ColonySim Rock()
    {
        var w = new VoxelWorld(12, 12, 12);
        for (int z = 0; z <= 8; z++)
        for (int y = 0; y < 12; y++)
        for (int x = 0; x < 12; x++)
            w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w);
    }

    [Fact]
    public void ADigBoxOverAShaft_KeepsItsStairOrders()
    {
        // A playtest's dig box at the shaft's bottom level turned the stair order there into a plain dig: a dead end.
        var sim = Rock();
        new Colony.Core.Commands.DesignateStairs(new TilePos(3, 3, 4), new TilePos(3, 3, 8)).Apply(sim);
        var reply = new Colony.Core.Commands.DesignateBox(new TilePos(2, 2, 4), new TilePos(6, 6, 4), DesignationKind.Dig).Apply(sim);
        Assert.Contains("1 stair orders in it kept", reply);
        Assert.True(sim.Designations.TryGet(new TilePos(3, 3, 4), out var k) && k == DesignationKind.UpStair);
        Assert.True(sim.Designations.TryGet(new TilePos(2, 2, 4), out var d) && d == DesignationKind.Dig);
        // A stair box still turns digs into stairs.
        new Colony.Core.Commands.DesignateBox(new TilePos(5, 5, 4), new TilePos(5, 5, 4), DesignationKind.UpDownStair).Apply(sim);
        Assert.True(sim.Designations.TryGet(new TilePos(5, 5, 4), out var s) && s == DesignationKind.UpDownStair);
    }

    [Fact]
    public void DiggingBesideWater_Warns()
    {
        var sim = Rock();
        sim.World.Set(7, 3, 8, TileType.Air);
        sim.Water.AddSpring(new TilePos(7, 3, 8), Colony.Core.Fluids.Water.Full, head: 0, mass: Colony.Core.Fluids.Water.Full);
        for (int i = 0; i < 6; i++) sim.Water.Step();
        Assert.True(sim.Water.IsWet(new TilePos(7, 3, 8)));
        var wet = new Colony.Core.Commands.DesignateBox(new TilePos(4, 3, 8), new TilePos(6, 3, 8), DesignationKind.Dig).Apply(sim);
        Assert.Contains("1 of them lie beside water", wet);
        var dry = new Colony.Core.Commands.DesignateBox(new TilePos(2, 8, 8), new TilePos(4, 8, 8), DesignationKind.Dig).Apply(sim);
        Assert.DoesNotContain("water", dry);
    }
}

public class ZoneCommandTests
{
    private static ColonySim Flat()
    {
        var w = new VoxelWorld(24, 24, 12);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 24; y++)
        for (int x = 0; x < 24; x++)
            w.Set(x, y, z, TileType.Grass);
        return new ColonySim(w);
    }

    [Fact]
    public void TheCancelBox_LeavesFarmsAndStockpiles_RemoveZonesTakesThem()
    {
        // A playtest's cancel box, drawn to call off gather orders, deleted 194 farm plots with them: six colonists starved.
        var sim = Flat();
        var q = sim.Commands;
        q.Execute(new Colony.Core.Commands.AddFarm(Colony.Core.Nature.PlantKind.Wheat, new TilePos(2, 2, 3), new TilePos(5, 5, 3)));
        q.Execute(new Colony.Core.Commands.AddStockpile(new TilePos(10, 2, 3), new TilePos(12, 4, 3)));
        q.Execute(new Colony.Core.Commands.DesignateBox(new TilePos(8, 8, 3), new TilePos(8, 8, 3), DesignationKind.Dig));
        Assert.Equal("Cancelled 1 designations and 0 plans", q.Execute(new Colony.Core.Commands.CancelOrders(new TilePos(0, 0, 3), new TilePos(20, 20, 3))));
        Assert.Equal(16, sim.Farms.Count);
        Assert.Equal(9, sim.Stockpiles.Count);
        Assert.Equal("Removed 16 farm plots", q.Execute(new Colony.Core.Commands.RemoveZones(new TilePos(0, 0, 3), new TilePos(20, 20, 3), false, true)));
        Assert.Equal(9, sim.Stockpiles.Count);
        Assert.Equal("Removed 9 stockpile cells", q.Execute(new Colony.Core.Commands.RemoveZones(new TilePos(0, 0, 3), new TilePos(20, 20, 3), true, false)));
        Assert.Equal(0, sim.Stockpiles.Count);
    }
}
