using Colony.Core.Items;
using Colony.Core.Nature;
using Colony.Core.Orders;
using Colony.Core.World;
using F = Colony.Core.Fluids.Water;

namespace Colony.Core.Tests;

/// <summary>Life under the water (docs/design/people.md, Swimming; docs/design/civilizations.md, the kaijin): kelp,
/// oyster beds and fish weirs grow only where water stands over their plots; pearls come from oysters; a captive is
/// kept alive under the water.</summary>
public class DeepTests
{
    /// <summary>Stone to level 3 on a 32x16 map, a pool dug at level 3 over x 16..27 (its bed at 2), filled to the brim.</summary>
    private static ColonySim Pool()
    {
        var w = new VoxelWorld(32, 16, 10);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 32; x++)
            w.Set(x, y, z, TileType.Stone);
        for (int y = 2; y <= 13; y++)
        for (int x = 16; x <= 27; x++)
            w.Set(x, y, 3, TileType.Air);
        var sim = new ColonySim(w) { NeedsEnabled = false };
        for (int y = 2; y <= 13; y++)
        for (int x = 16; x <= 27; x++)
            sim.Water.Add(new TilePos(x, y, 3), F.Full);
        return sim;
    }

    /// <summary>Runs the farms' growth rounds directly (no colonists): sows what is ordered, grows, and gathers what ripens.</summary>
    private static void Grow(ColonySim sim, int days)
    {
        int rounds = days * Balance.Day / Farms.GrowInterval;
        for (int r = 1; r <= rounds; r++)
        {
            sim.Farms.Tick((long)r * Farms.GrowInterval, sim.Flora, sim.Designations, sim.Water);
            foreach (var cell in sim.Farms.Cells)
                if (sim.Designations.TryGet(cell, out var kind) && kind is DesignationKind.Sow or DesignationKind.Gather)
                    sim.CompleteDesignation(cell);
        }
    }

    [Fact]
    public void DeepAndDrownedCrops_GiveGrainAndFiber_UnderRockAndUnderWater()
    {
        var sim = Pool();
        // A roof of rock over x 4..7, y 8..11 (a cave), and open sky over the stone at x 10..11.
        for (int y = 8; y <= 11; y++)
        for (int x = 4; x <= 7; x++)
            sim.World.Set(x, y, 6, TileType.Stone);
        foreach (var k in new[] { PlantKind.Stonewheat, PlantKind.Threadcap, PlantKind.Eelgrass, PlantKind.SeaFlax })
            Assert.True(PlantInfo.IsCrop(k) && PlantInfo.IsFarmable(k));
        Assert.True(PlantInfo.IsCave(PlantKind.Stonewheat) && PlantInfo.IsAquatic(PlantKind.SeaFlax));
        Assert.Equal(4, sim.Farms.AddFloorBox(PlantKind.Stonewheat, new TilePos(4, 8, 3), new TilePos(5, 9, 3)));
        Assert.Equal(4, sim.Farms.AddFloorBox(PlantKind.Threadcap, new TilePos(6, 10, 3), new TilePos(7, 11, 3)));
        Assert.Equal(4, sim.Farms.AddFloorBox(PlantKind.Eelgrass, new TilePos(18, 4, 2), new TilePos(19, 5, 2)));
        Assert.Equal(4, sim.Farms.AddFloorBox(PlantKind.SeaFlax, new TilePos(22, 4, 2), new TilePos(23, 5, 2)));
        sim.Farms.AddFloorBox(PlantKind.Stonewheat, new TilePos(10, 4, 3), new TilePos(11, 5, 3)); // under the open sky
        sim.Farms.AddFloorBox(PlantKind.SeaFlax, new TilePos(10, 12, 3), new TilePos(11, 13, 3)); // on dry stone
        Grow(sim, 12);
        var totals = sim.Items.Totals();
        Assert.True(totals[ItemType.Grain.Index] > 0, "no grain from stonewheat or eelgrass");
        Assert.True(totals[ItemType.Fiber.Index] > 0, "no fiber from threadcaps or sea flax");
        Assert.False(sim.Flora.TryGet(new TilePos(10, 4, 4), out _), "stonewheat grew under the open sky");
        Assert.False(sim.Flora.TryGet(new TilePos(10, 12, 4), out _), "sea flax grew on dry stone");
        Assert.True(Balance.DeepGrainGrowTicks > Balance.WheatGrowTicks, "the deep crops are slower than the fields'");
    }

    [Fact]
    public void TheWatersCrops_GrowOnlyUnderWater_AndOystersGivePearls()
    {
        var sim = Pool();
        Assert.True(PlantInfo.IsAquatic(PlantKind.Kelp) && PlantInfo.IsCrop(PlantKind.Kelp));
        Assert.True(PlantInfo.IsFarmable(PlantKind.Oysters) && !PlantInfo.IsCrop(PlantKind.Oysters) && !PlantInfo.IsTree(PlantKind.Shoal));
        // Plots on the pool's bed, and the same crops on dry stone beside it.
        Assert.Equal(4, sim.Farms.AddFloorBox(PlantKind.Oysters, new TilePos(18, 4, 2), new TilePos(19, 5, 2)));
        Assert.Equal(4, sim.Farms.AddFloorBox(PlantKind.Kelp, new TilePos(22, 4, 2), new TilePos(23, 5, 2)));
        Assert.Equal(4, sim.Farms.AddFloorBox(PlantKind.Shoal, new TilePos(18, 9, 2), new TilePos(19, 10, 2)));
        Assert.Equal(4, sim.Farms.AddFloorBox(PlantKind.Kelp, new TilePos(4, 4, 3), new TilePos(5, 5, 3)));
        Grow(sim, 8);
        // Dry plots are never sown; wet ones grew and were picked.
        for (int y = 4; y <= 5; y++)
        for (int x = 4; x <= 5; x++)
            Assert.False(sim.Flora.TryGet(new TilePos(x, y, 4), out _), "kelp on dry stone");
        var totals = sim.Items.Totals();
        Assert.True(totals[ItemType.Pearls.Index] > 0, "no pearls from the oyster beds");
        Assert.True(totals[ItemType.Kelp.Index] > 0, "no kelp harvested");
        Assert.True(totals[ItemType.Fish.Index] > 0, "no fish netted");
        Assert.True(ItemType.Kelp.Def.Nutrition > 0 && ItemType.Fish.Def.Nutrition > ItemType.Kelp.Def.Nutrition);
        // Oyster beds and weirs are perennial: picked and left standing to grow again.
        Assert.True(sim.Flora.TryGet(new TilePos(18, 4, 3), out var bed) && bed.Kind == PlantKind.Oysters);

        // Kelp standing on a dry plot (its water drained away) doesn't grow.
        var dry = new TilePos(4, 4, 4);
        Assert.True(sim.Flora.Add(new Plant(dry, PlantKind.Kelp, 100, 0)));
        Grow(sim, 2);
        Assert.True(sim.Flora.TryGet(dry, out var stood) && stood.Growth == 100);
    }

    [Fact]
    public void ACaptive_IsKeptAliveUnderTheWater()
    {
        var sim = Pool();
        var captors = sim.AddFaction("Captors");
        var dwarf = sim.AddColonist("Bound", new TilePos(20, 8, 3));
        dwarf.Capture(sim, captors.Id, null);
        Assert.True(dwarf.IsCaptive);
        for (int i = 0; i < 2000; i++) sim.Step();
        Assert.False(dwarf.Dead);
        Assert.True(dwarf.Health > 0);
    }
}
