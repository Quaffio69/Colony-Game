using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Nature;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>A field's crop changed (<see cref="SetFarmCrop"/>), and the report its Inspect reads (<see cref="CropReport"/>).</summary>
public class FarmCropTests
{
    /// <summary>A grass meadow, floor at level 4.</summary>
    private static ColonySim Meadow()
    {
        var w = new VoxelWorld(32, 32, 12);
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < 32; x++)
        {
            for (int z = 0; z <= 2; z++) w.Set(x, y, z, TileType.Stone);
            w.Set(x, y, 3, TileType.Grass);
        }
        var sim = new ColonySim(w);
        sim.NeedsEnabled = false;
        return sim;
    }

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    [Fact]
    public void ChangingAFieldsCrop_ReapsWhatStands_ThenSowsTheNewOne()
    {
        var sim = Meadow();
        Assert.Equal(16, sim.Farms.AddFloorBox(PlantKind.Wheat, new TilePos(4, 4, 3), new TilePos(7, 7, 3)));
        var ripe = new TilePos(4, 4, 4);
        Assert.True(sim.Flora.Add(new Plant(ripe, PlantKind.Wheat, 255, 0)));

        Assert.Contains("16 plots turn to", sim.Commands.Execute(new SetFarmCrop(new TilePos(5, 5, 4), (int)PlantKind.Flax)));
        Assert.All(sim.Farms.Cells, c => Assert.True(sim.Farms.TryGet(c, out var k) && k == PlantKind.Flax));
        Assert.Contains("already grows", sim.Commands.Execute(new SetFarmCrop(new TilePos(5, 5, 4), (int)PlantKind.Flax)));
        Assert.Contains("Not a crop", sim.Commands.Execute(new SetFarmCrop(new TilePos(5, 5, 4), (int)PlantKind.Oak)));

        Run(sim, Farms.GrowInterval);
        Assert.True(sim.Designations.TryGet(ripe, out var kind) && kind == DesignationKind.Gather); // the wheat still reaped
        Assert.True(sim.CompleteDesignation(ripe));
        Run(sim, Farms.GrowInterval);
        Assert.True(sim.Designations.TryGet(ripe, out kind) && kind == DesignationKind.Sow);
        Assert.True(sim.CompleteDesignation(ripe));
        Assert.True(sim.Flora.TryGet(ripe, out var flax) && flax.Kind == PlantKind.Flax);
    }

    [Fact]
    public void ATreeLeftOnAField_IsFelledForItsLogs()
    {
        var sim = Meadow();
        sim.Farms.AddFloorBox(PlantKind.Grove, new TilePos(4, 4, 3), new TilePos(7, 7, 3));
        var tree = new TilePos(4, 4, 4);
        Assert.True(sim.Flora.Add(new Plant(tree, PlantKind.Oak, 200, 0)));
        sim.Commands.Execute(new SetFarmCrop(tree, (int)PlantKind.Wheat));
        Assert.True(sim.Flora.TryGet(tree, out var oak));
        sim.Flora.Update(oak with { Growth = 255 });
        Run(sim, Farms.GrowInterval);
        Assert.True(sim.Designations.TryGet(tree, out var kind) && kind == DesignationKind.Chop);
        Assert.True(sim.CompleteDesignation(tree));
        Assert.True(sim.Items.TryGet(tree, out var logs) && logs.Type == Items.ItemType.Log);
    }

    [Fact]
    public void TheReport_CountsSownRipeAndBarrenPlots_AndSaysWhatHoldsThemBack()
    {
        var sim = Meadow();
        // 4 plots on grass; then the ground under two is stripped to bare stone.
        Assert.Equal(4, sim.Farms.AddFloorBox(PlantKind.Wheat, new TilePos(18, 4, 3), new TilePos(19, 5, 3)));
        sim.World.Set(18, 5, 3, TileType.Stone);
        sim.World.Set(19, 5, 3, TileType.Stone);
        Assert.True(sim.Flora.Add(new Plant(new TilePos(18, 4, 4), PlantKind.Wheat, 255, 0)));
        Assert.True(sim.Flora.Add(new Plant(new TilePos(19, 4, 4), PlantKind.Wheat, 128, 0)));

        var r = Assert.Single(CropReport.Of(sim, sim.Farms.Cells));
        Assert.Equal(PlantKind.Wheat, r.Crop);
        Assert.Equal((4, 4, 2, 1, 2), (r.Plots, r.Spots, r.Sown, r.Ripe, r.Barren));
        Assert.Equal(2, r.Growable);
        Assert.InRange(r.Growth, 0.7f, 0.8f);
        int half = Farms.TicksToRipe(new Plant(default, PlantKind.Wheat, 128, 0), PlantKind.Wheat, false);
        Assert.Equal(half, r.TicksToNext);
        Assert.InRange(half, PlantInfo.GrowTicks(PlantKind.Wheat) * 4 / 10, PlantInfo.GrowTicks(PlantKind.Wheat) * 6 / 10);
        Assert.True(r.PerHarvest > 0 && r.PerDay > 0);

        var lines = r.Lines(sim, 0);
        Assert.Contains(lines, l => l.Tone == RateTone.Bad && l.Name.Contains("(2 of 4)"));
        Assert.Contains(lines, l => l.Name == "Not irrigated" && l.Tone == RateTone.Bad);
    }

    [Fact]
    public void ATreeFarmsReport_CountsItsSpots()
    {
        var sim = Meadow();
        sim.Farms.AddFloorBox(PlantKind.Grove, new TilePos(4, 4, 3), new TilePos(7, 7, 3));
        var r = Assert.Single(CropReport.Of(sim, sim.Farms.Cells));
        Assert.Equal((16, 4, 0, 0), (r.Plots, r.Spots, r.Sown, r.Barren));
        Assert.Contains(r.Lines(sim, 0), l => l.Tone == RateTone.Good && l.Name == "Ground trees root in");
        Assert.Equal(Balance.TreeGrowDays * Balance.Day * (255 - Reforestation.SproutGrowth) / 255, Farms.CycleTicks(PlantKind.Grove, false), 1.0);
    }
}
