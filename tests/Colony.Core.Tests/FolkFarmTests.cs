using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Nature;
using Colony.Core.Net;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Folk fields: farm plots handed to the folk, kept by farm hands from the halls (Farms + Guilds).</summary>
public class FolkFarmTests
{
    private static readonly TilePos Plot = new(20, 20, 4);

    /// <summary>A grass meadow (floor at level 4) with a 3x3 wheat field at (20..22, 20..22).</summary>
    private static ColonySim Meadow()
    {
        var w = new VoxelWorld(64, 64, 16);
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
        {
            for (int z = 0; z <= 2; z++) w.Set(x, y, z, TileType.Stone);
            w.Set(x, y, 3, TileType.Grass);
        }
        var sim = new ColonySim(w);
        sim.Factions[0].Landing = new TilePos(2, 32, 0);
        sim.Factions[0].Folk.ArrivalsCome = false;
        sim.Rooms.InstantBuild = true;
        Assert.Equal(9, sim.Farms.AddFloorBox(PlantKind.Wheat, new TilePos(20, 20, 3), new TilePos(22, 22, 3)));
        return sim;
    }

    /// <summary>A 10x10 hall with <paramref name="folk"/> living in it, sending <paramref name="porters"/> porters.</summary>
    private static FolkDistrict Hall(ColonySim sim, int folk, int porters = 0)
    {
        sim.Rooms.Paint(Catalog.Hall, new TilePos(40, 27, 4), new TilePos(49, 36, 4));
        sim.Step();
        var d = sim.Factions[0].Folk.DistrictOf(sim.Rooms.RoomAt(new TilePos(40, 27, 4))!)!;
        d.Units = folk * Folk.Unit;
        d.PorterSetting = porters;
        return d;
    }

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    private static void Ripen(ColonySim sim)
    {
        foreach (var c in sim.Farms.Cells)
            if (sim.Flora.TryGet(c, out var p)) sim.Flora.Update(p with { Growth = 255 });
    }

    [Fact]
    public void AFolkField_IsSownAndReaped_WithNoColonistAtAll()
    {
        var sim = Meadow();
        var hall = Hall(sim, 20);
        Assert.Contains("The folk farm the field (9 plots)", sim.Commands.Execute(new FolkField(Plot, true)));
        Assert.All(sim.Farms.Cells, c => Assert.True(sim.Farms.IsFolk(c)));
        Run(sim, Farms.GrowInterval + 1);
        Assert.All(sim.Farms.Cells, c => Assert.True(sim.Flora.TryGet(c, out var p) && p.Kind == PlantKind.Wheat, $"{c} not sown"));
        Assert.Equal(0, sim.Designations.Count); // no orders: the folk sow it themselves
        Assert.Equal(2, hall.Farmers); // 9 plots, five a hand
        Assert.Equal(2, sim.Factions[0].Guilds.FarmHands);

        Ripen(sim);
        Run(sim, Farms.GrowInterval);
        Assert.Equal(9 * Balance.CropYield, sim.Items.UnitsOf(ItemType.Grain)); // reaped where it stood
        Run(sim, Farms.GrowInterval);
        Assert.All(sim.Farms.Cells, c => Assert.True(sim.Flora.TryGet(c, out var p) && p.Growth < 255, $"{c} not resown"));
        Assert.Empty(sim.Colonists);
        Assert.Equal(0, sim.Designations.Count);
    }

    [Fact]
    public void PortersCarryTheFolksCrop_ToTheStockpiles()
    {
        var sim = Meadow();
        sim.Stockpiles.AddFloorBox(new TilePos(30, 20, 3), new TilePos(33, 23, 3));
        Hall(sim, 24, porters: 2);
        sim.Commands.Execute(new FolkField(Plot, true));
        Run(sim, Farms.GrowInterval + 1);
        Ripen(sim);
        Run(sim, Farms.GrowInterval);
        int stored = 0;
        for (int t = 0; t < 4000 && stored < 9 * Balance.CropYield; t++)
        {
            sim.Step();
            stored = sim.Items.Totals(sim.Stockpiles.Contains)[ItemType.Grain.Index];
        }
        Assert.Equal(9 * Balance.CropYield, stored);
        Assert.DoesNotContain(sim.Colonists, c => c.PorterOf < 0); // folk alone: hands in the field, porters on the road
    }

    [Fact]
    public void PlotsBeyondTheHands_FallToColonistsOrders()
    {
        var sim = Meadow();
        var hall = Hall(sim, 1); // one hand keeps five plots
        sim.Commands.Execute(new FolkField(Plot, true));
        Run(sim, Farms.GrowInterval + 1);
        Assert.Equal(1, hall.Farmers);
        int sown = sim.Farms.Cells.Count(c => sim.Flora.TryGet(c, out _));
        Assert.Equal(Balance.FolkFarmPlots, sown);
        Assert.Equal(9 - Balance.FolkFarmPlots, sim.Farms.Cells.Count(c => sim.Designations.TryGet(c, out var k) && k == DesignationKind.Sow));

        // Folk enough: the hands take the rest, and the orders nobody took are withdrawn.
        hall.Units = 20 * Folk.Unit;
        Run(sim, Farms.GrowInterval);
        Assert.Equal(9, sim.Farms.Cells.Count(c => sim.Flora.TryGet(c, out _)));
        Assert.Equal(0, sim.Designations.Count);

        // Given back: colonists' orders again.
        Assert.StartsWith("Colonists farm the field again", sim.Commands.Execute(new FolkField(Plot, false)));
        Ripen(sim);
        Run(sim, Farms.GrowInterval);
        Assert.Equal(9, sim.Farms.Cells.Count(c => sim.Designations.TryGet(c, out var k) && k == DesignationKind.Gather));
        Assert.Equal(0, sim.Factions[0].Guilds.FarmHands);
        Assert.Equal(0, hall.Farmers);
    }

    [Fact]
    public void FarmHands_ComeFromTheFolkWhoStayIn()
    {
        var sim = Meadow();
        var hall = Hall(sim, 8, porters: 2); // 6 stay in
        sim.Commands.Execute(new FolkField(Plot, true));
        Run(sim, 2);
        Assert.Equal(2, hall.Farmers);
        hall.Units = 3 * Folk.Unit; // 1 left after the porters
        Run(sim, 2);
        Assert.Equal(1, hall.Farmers);
    }

    [Fact]
    public void PlotsZonedOntoAFolkField_JoinIt_AndTheCommandChecksItsCell()
    {
        var sim = Meadow();
        Assert.Equal("No farm field there", sim.Commands.Execute(new FolkField(new TilePos(5, 5, 4), true)));
        Assert.Contains("you have no folk yet", sim.Commands.Execute(new FolkField(Plot, true)));
        Assert.Equal(3, sim.Farms.AddFloorBox(PlantKind.Flax, new TilePos(23, 20, 3), new TilePos(23, 22, 3))); // beside it
        Assert.Equal(2, sim.Farms.AddFloorBox(PlantKind.Herbs, new TilePos(30, 30, 3), new TilePos(31, 30, 3))); // apart
        Assert.True(sim.Farms.IsFolk(new TilePos(23, 21, 4)));
        Assert.False(sim.Farms.IsFolk(new TilePos(30, 30, 4)));
        Assert.Equal(12, sim.Farms.FolkPlotsOf(0));
        Assert.Equal(3, sim.Farms.FolkHandsWanted(0));
        sim.Farms.RemoveBox(new TilePos(20, 20, 3), new TilePos(20, 22, 3));
        Assert.Equal(9, sim.Farms.FolkPlotsOf(0));
        // No folk: colonists keep the field meanwhile.
        Run(sim, Farms.GrowInterval + 1);
        Assert.Equal(9, sim.Farms.Cells.Count(c => sim.Farms.IsFolk(c) && sim.Designations.TryGet(c, out var k) && k == DesignationKind.Sow));
    }

    [Fact]
    public void AFolkField_SurvivesASnapshot_AndPlaysOnIdentically()
    {
        // A generated world (a snapshot rebuilds the terrain from its settings): a field, a stockpile and a hall by the colonist.
        var settings = new GameSettings(Seed: 8, Width: 96, Depth: 96, Height: 48, Colonists: 1, Colonies: 1);
        var sim = settings.Create();
        sim.Rooms.InstantBuild = true;
        sim.Factions[0].Folk.ArrivalsCome = false;
        var a = sim.Colonists[0].Position;
        int g = a.Z - 1;
        var q = sim.Commands;
        Assert.StartsWith("Farm plot", q.Execute(new AddFarm(PlantKind.Wheat, new TilePos(a.X + 2, a.Y - 2, g - 3), new TilePos(a.X + 5, a.Y + 1, g + 3))));
        var plot = sim.Farms.Cells[0];
        q.Execute(new AddStockpile(new TilePos(a.X - 6, a.Y - 6, g - 3), new TilePos(a.X - 3, a.Y - 3, g + 3)));
        q.Execute(new PaintRoom(Catalog.Hall.Id, new TilePos(a.X - 6, a.Y + 3, g - 3), new TilePos(a.X - 1, a.Y + 8, g + 3)));
        sim.Step();
        var hall = sim.Factions[0].Folk.Districts.Single();
        hall.Units = 10 * Folk.Unit;
        hall.PorterSetting = 1;
        Assert.StartsWith("The folk farm the field", q.Execute(new FolkField(plot, true)));
        Run(sim, Farms.GrowInterval + 1);
        Ripen(sim);
        Run(sim, 150);
        Assert.True(sim.Items.UnitsOf(ItemType.Grain) > 0);

        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.True(loaded.Farms.IsFolk(plot));
        for (int i = 1; i <= 1500; i++)
        {
            sim.Step();
            loaded.Step();
            if (i % 100 == 0) Assert.True(StateHash.Compute(sim) == StateHash.Compute(loaded), $"diverged by tick {sim.Tick}");
        }
        Assert.Equal(sim.Items.UnitsOf(ItemType.Grain), loaded.Items.UnitsOf(ItemType.Grain));
        Assert.True(sim.Items.UnitsOf(ItemType.Grain) > 0);
    }
}
