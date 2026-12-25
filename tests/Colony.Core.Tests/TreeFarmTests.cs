using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Items;
using Colony.Core.Nature;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Tree farms: farm plots of <see cref="PlantKind.Grove"/> that grow saplings and fell them by themselves.</summary>
public class TreeFarmTests
{
    /// <summary>A grass meadow, floor at level 4.</summary>
    private static ColonySim Meadow()
    {
        var w = new VoxelWorld(48, 48, 16);
        for (int y = 0; y < 48; y++)
        for (int x = 0; x < 48; x++)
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

    private static List<TilePos> OrdersOf(ColonySim sim, DesignationKind kind) =>
        sim.Designations.All.Where(o => o.Value == kind).Select(o => o.Key).OrderBy(p => p.Y).ThenBy(p => p.X).ToList();

    [Fact]
    public void ATreeFarm_SowsEveryOtherTile_GrowsThem_AndOrdersThemFelledForLogs()
    {
        var sim = Meadow();
        Assert.Equal(36, sim.Farms.AddFloorBox(PlantKind.Grove, new TilePos(10, 10, 3), new TilePos(15, 15, 3)));
        Run(sim, Farms.GrowInterval);
        var sow = OrdersOf(sim, DesignationKind.Sow);
        Assert.Equal(9, sow.Count); // one cell in four: every other tile of every other row
        Assert.All(sow, c => Assert.True(Farms.IsGroveSpot(c)));
        foreach (var c in sow) Assert.True(sim.CompleteDesignation(c));
        Assert.All(sow, c => Assert.True(sim.Flora.TryGet(c, out var p) && PlantInfo.IsTree(p.Kind) && p.Growth < 255));

        // Saplings grow as wild trees do: about a tenth of the way in a day.
        Run(sim, Balance.Day);
        Assert.True(sim.Flora.TryGet(sow[0], out var young));
        Assert.InRange(young.Growth, Reforestation.SproutGrowth + 15, Reforestation.SproutGrowth + 40);

        // Grown, each is ordered felled; felled, it leaves logs, and its spot is sown again.
        foreach (var c in sow) { sim.Flora.TryGet(c, out var p); sim.Flora.Update(p with { Growth = 255 }); }
        Run(sim, Farms.GrowInterval);
        Assert.Equal(sow, OrdersOf(sim, DesignationKind.Chop));
        Assert.True(sim.CompleteDesignation(sow[0]));
        Assert.True(sim.Items.TryGet(sow[0], out var logs) && logs.Type == ItemType.Log && logs.Count >= 10);
        Run(sim, Farms.GrowInterval);
        Assert.True(sim.Designations.TryGet(sow[0], out var again) && again == DesignationKind.Sow);
    }

    [Fact]
    public void ATreeFarm_FellsAnyGrownTreeOnIt_AndStopsAtItsHarvestLimit()
    {
        var sim = Meadow();
        var wild = new TilePos(11, 10, 4); // not a spot it sows: felled all the same
        Assert.True(sim.Flora.Add(new Plant(wild, PlantKind.Pine, 255, 7)));
        sim.Farms.AddFloorBox(PlantKind.Grove, new TilePos(10, 10, 3), new TilePos(13, 13, 3));
        Run(sim, Farms.GrowInterval);
        Assert.True(sim.Designations.TryGet(wild, out var kind) && kind == DesignationKind.Chop);
        Assert.True(sim.CompleteDesignation(wild));
        Run(sim, Farms.GrowInterval);
        Assert.False(sim.Designations.Contains(wild)); // a ride between the trees: never sown

        // A harvest limit on logs leaves grown trees standing.
        Assert.Contains("until 10 logs", sim.Commands.Execute(new SetHarvestLimit((int)PlantKind.Grove, 10)));
        foreach (var c in OrdersOf(sim, DesignationKind.Sow)) sim.CompleteDesignation(c);
        foreach (var c in sim.Farms.Cells) if (sim.Flora.TryGet(c, out var p)) sim.Flora.Update(p with { Growth = 255 });
        Run(sim, Farms.GrowInterval);
        Assert.Empty(OrdersOf(sim, DesignationKind.Chop)); // the pine's logs are in store already
    }

    [Fact]
    public void AColonist_FellsATreeFarm_WithNoOrdersPainted()
    {
        var sim = Meadow();
        sim.Farms.AddFloorBox(PlantKind.Grove, new TilePos(10, 10, 3), new TilePos(11, 11, 3));
        var spot = new TilePos(10, 10, 4);
        var woodcutter = sim.AddColonist("Woodcutter", new TilePos(14, 14, 4));
        for (int i = 0; i < 2000 && !sim.Flora.TryGet(spot, out _); i++) sim.Step();
        Assert.True(sim.Flora.TryGet(spot, out var sapling));
        sim.Flora.Update(sapling with { Growth = 255 });
        for (int i = 0; i < 3000 && !sim.Items.All.Any(p => p.Value.Type == ItemType.Log); i++) sim.Step();
        Assert.True(sim.Items.All.Values.Where(p => p.Type == ItemType.Log).Sum(p => p.Count) >= 10, $"no logs; {woodcutter.Name} was {woodcutter.Task}"); // (no stockpile: they lie where it fell)
    }
}
