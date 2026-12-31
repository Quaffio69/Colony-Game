using Colony.Core.Industry;
using Colony.Core.Commands;
using Colony.Core.Navigation;
using Colony.Core.Net;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Doors and gates (docs/design/world.md, Doors and gates): one entity up to 20x20 of a stuff, built from the bottom,
/// shut and opened as one, battered down by raiders shut out; drawbridges of many lanes.</summary>
public class GateTests
{
    /// <summary>Stone to level 3 on a 32x32x24 map: walkers stand on level 4.</summary>
    private static ColonySim Flat()
    {
        var w = new VoxelWorld(32, 32, 24);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < 32; x++)
            w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w) { NeedsEnabled = false };
    }

    /// <summary>A wall of thin walls across the map along y = 15 (north edges of row 14), from x 0 to 31, levels 4..9.</summary>
    private static void WallAcross(ColonySim sim)
    {
        for (int z = 4; z < 10; z++)
        for (int x = 0; x < 32; x++)
            sim.World.SetEdge(new TilePos(x, 14, z), EdgeInfo.North, EdgeInfo.Make(EdgeKind.Wall, 0)); // log palisade (cut through, its logs come back: not the gate's stuff)
    }

    [Fact]
    public void AGate_IsOneEntity_OfAStuff_BuiltRowByRowFromTheBottom()
    {
        var sim = Flat();
        WallAcross(sim);
        var at = new TilePos(10, 14, 4);
        Assert.NotNull(Gates.CanPlace(sim, at, EdgeInfo.North, 21, 1)); // past the largest
        Assert.NotNull(Gates.CanPlace(sim, at, EdgeInfo.North, 2, 30)); // out of the world
        Assert.Contains("Can't", sim.Commands.Execute(new PlaceGate(at, EdgeInfo.North, 2, 30, DoorMaterials.Stone)));
        Assert.Contains("Planned a gate", sim.Commands.Execute(new PlaceGate(at, EdgeInfo.North, 3, 4, DoorMaterials.Stone)));
        var g = Assert.Single(sim.Gates.All);
        Assert.Equal((3, 4, DoorMaterials.Stone), (g.Width, g.Height, g.Material));
        Assert.Equal(12, sim.Constructions.Count);
        // Every cell's stuff is brought to the foot of its column: two stone blocks a cell.
        var cost = Constructions.Cost(StructureKind.Door, Gates.Code(DoorMaterials.Stone));
        Assert.Equal((Catalog.Item("stone_blocks"), 2), (cost.Material, cost.Count));
        var feet = sim.Constructions.All.Select(bp => bp.Cell).Distinct().ToList();
        Assert.Equal(3, feet.Count);
        Assert.All(feet, f => Assert.Equal(4, f.Z));
        // Only the bottom row may be built yet.
        Assert.All(sim.Constructions.All, bp => Assert.Equal(bp.EdgeCell.Z != 4, sim.Constructions.Waits!(bp)));

        // Builders put it up, never a row before the one under it.
        sim.Items.Drop(new TilePos(20, 5, 4), Catalog.Item("stone_blocks"), 40);
        for (int i = 0; i < 3; i++) sim.AddColonist($"B{i}", new TilePos(15 + i, 5, 4));
        for (int i = 0; i < 30000 && sim.Constructions.Count > 0; i++)
        {
            sim.Step();
            foreach (var c in g.EdgeCells())
                if (c.Z > 4 && EdgeInfo.Kind(sim.World.Edge(c, g.Side)) == EdgeKind.Door)
                    Assert.Equal(EdgeKind.Door, EdgeInfo.Kind(sim.World.Edge(c.Offset(0, 0, -1), g.Side)));
        }
        Assert.Equal(0, sim.Constructions.Count);
        Assert.True(sim.Gates.Complete(sim.World, g));
        Assert.Equal(40 - 24, sim.Items.Totals()[Catalog.Item("stone_blocks").Index]);
        var (hp, max) = sim.Gates.Health(sim.World, g);
        Assert.Equal(DoorMaterials.MaxHp(DoorMaterials.Stone, 12), max);
        Assert.Equal(max, hp);
        Assert.True(DoorMaterials.MaxHp(DoorMaterials.Iron, 1) > DoorMaterials.MaxHp(DoorMaterials.Stone, 1));
        Assert.True(DoorMaterials.MaxHp(DoorMaterials.Stone, 1) > DoorMaterials.MaxHp(DoorMaterials.Banded, 1));
        Assert.True(DoorMaterials.MaxHp(DoorMaterials.Banded, 1) > DoorMaterials.MaxHp(DoorMaterials.Wood, 1));

        // Taken down whole from any of its cells: its stuff is left at the feet.
        Assert.Contains("Took", sim.Commands.Execute(new RemoveEdge(g.EdgeCell(1, 2), g.Side)));
        Assert.Empty(sim.Gates.All);
        Assert.All(g.EdgeCells(), c => Assert.Equal(0, sim.World.Edge(c, g.Side)));
        Assert.Equal(40, sim.Items.Totals()[Catalog.Item("stone_blocks").Index]);
    }

    [Fact]
    public void BandedWood_TakesItsPlanks_ThenItsIronBands_AndGrowsStronger()
    {
        var sim = Flat();
        var g = sim.Gates.Place(sim, new TilePos(10, 14, 4), EdgeInfo.North, 2, 1, DoorMaterials.Banded, 0)!;
        Assert.All(sim.Constructions.All, bp => Assert.Equal(Items.ItemType.Plank, bp.Cost.Material));
        foreach (var bp in sim.Constructions.All.ToList()) sim.CompleteConstruction(bp);
        Assert.Equal(EdgeKind.Door, EdgeInfo.Kind(sim.World.Edge(g.EdgeCell(0, 0), g.Side)));
        var half = sim.Gates.Health(sim.World, g).Max;
        Assert.Equal(2, sim.Constructions.Count); // the bands to go on
        Assert.All(sim.Constructions.All, bp => Assert.Equal(Catalog.Item("iron_ingot"), bp.Cost.Material));
        Assert.False(sim.Gates.Complete(sim.World, g));
        foreach (var bp in sim.Constructions.All.ToList()) sim.CompleteConstruction(bp);
        Assert.True(sim.Gates.Complete(sim.World, g));
        Assert.Equal(DoorMaterials.MaxHp(DoorMaterials.Banded, 2), sim.Gates.Health(sim.World, g).Max);
        Assert.True(sim.Gates.Health(sim.World, g).Max > half);
    }

    [Fact]
    public void AShutGate_StopsWalkers_AndRaidersShutOut_BatterItDown()
    {
        var sim = Flat();
        WallAcross(sim);
        var g = sim.Gates.Place(sim, new TilePos(10, 14, 4), EdgeInfo.North, 2, 2, DoorMaterials.Wood, 0)!;
        foreach (var bp in sim.Constructions.All.ToList()) sim.CompleteConstruction(bp);
        var south = new TilePos(5, 5, 4);
        var north = new TilePos(5, 25, 4);
        sim.Connectivity.Update();
        Assert.Equal(sim.Connectivity.ComponentOf(south), sim.Connectivity.ComponentOf(north)); // open: through the gate

        Assert.Contains("shut", sim.Commands.Execute(new SetGate(new TilePos(10, 14, 3), true)));
        sim.Step();
        Assert.True(g.Shut);
        Assert.True(Movement.EdgeBlocks(sim.World, new TilePos(10, 14, 4), new TilePos(10, 15, 4)));
        sim.Connectivity.Update();
        int outside = sim.Connectivity.ComponentOf(north);
        Assert.NotEqual(sim.Connectivity.ComponentOf(south), outside);

        // A band coming for the colony inside finds the way in outside the gate, and strikes at it from beside it.
        Assert.Contains(outside, Gates.Outside(sim, 0, sim.Connectivity.ComponentOf(south)));
        var found = Gates.BarrierFor(sim, 0, north, outside);
        Assert.NotNull(found);
        Assert.Same(g, found!.Value.Thing);
        Assert.Equal(15, found.Value.Stand.Y);

        // Snapshots keep it shut and battered.
        Gates.Strike(sim, g, 50);
        var loaded = Snapshot.Load(Snapshot.Take(sim, new GameSettings(1, 32, 32, 24, 0, 1)));
        var lg = Assert.Single(loaded.Gates.All);
        Assert.True(lg.Shut);
        Assert.Equal(50, lg.Damage);
        Assert.Same(lg, loaded.Gates.At(g.EdgeCell(1, 1), g.Side));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));

        // Battered down: it falls in (a quarter of its planks lie as wreckage) and the way is open.
        int blows = 0;
        while (sim.Gates.All.Count > 0 && blows++ < 10000) Gates.Strike(sim, g, Balance.GateBlow);
        Assert.Empty(sim.Gates.All);
        Assert.InRange(blows, 2, 10000);
        Assert.Equal(0, sim.World.Edge(g.EdgeCell(0, 0), g.Side));
        Assert.Equal(2, sim.Items.Totals()[Items.ItemType.Plank.Index]); // 8 planks in it, a quarter left
        sim.Connectivity.Update();
        Assert.Equal(sim.Connectivity.ComponentOf(south), sim.Connectivity.ComponentOf(north));
    }

    [Fact]
    public void ARaiderShutAwayFromTheColony_BattersItsWayOutThroughTheDoor()
    {
        var settings = new GameSettings(Seed: 31, Width: 256, Depth: 256, Height: 96, Colonists: 3, Colonies: 1)
            { Civs = new Civs.CivSettings(2, Civs.CivDifficulty.Peaceful, Civs.CivHistory.Young, Wild: 0) };
        var sim = settings.Create();
        sim.NeedsEnabled = false;
        var civ = sim.Civs.All.First(c => !c.Wild);
        civ.Ensure(sim.Factions.Count);
        var band = sim.Civs.Wars.DevRaid(sim, civ.Id, 0, march: 1)!;
        for (int i = 0; i < 50 && band.Leg == Civs.BandLeg.Marching; i++) sim.Step();
        Assert.Equal(Civs.BandLeg.Raiding, band.Leg);
        var raider = sim.Colonists.First(c => c.Id == band.Members.First(m => m.Id >= 0).Id);
        var cell = raider.Position;
        raider.PlaceAt(sim, cell);
        // Walled in where it stands, three levels high (no climbing out over the top), a door of wood on its east side, shut.
        for (int z = cell.Z; z <= cell.Z + 2; z++)
        {
            var c = cell with { Z = z };
            var wall = EdgeInfo.Make(EdgeKind.Wall, 1);
            sim.World.SetEdge(c, EdgeInfo.North, wall);
            sim.World.SetEdge(c.Offset(-1, 0, 0), EdgeInfo.East, wall);
            sim.World.SetEdge(c.Offset(0, -1, 0), EdgeInfo.North, wall);
            if (z > cell.Z) sim.World.SetEdge(c, EdgeInfo.East, wall);
        }
        var g = sim.Gates.Place(sim, cell, EdgeInfo.East, 1, 1, DoorMaterials.Wood, 0);
        Assert.NotNull(g);
        foreach (var bp in sim.Constructions.All.Where(b => b.IsEdge && sim.Gates.At(b.EdgeCell, b.Side) == g).ToList()) sim.CompleteConstruction(bp);
        sim.Commands.Execute(new SetGate(cell, true));
        sim.Step();
        Assert.True(g!.Shut);
        raider.PlaceAt(sim, cell); // (it may have stepped out while the door swung)
        for (int i = 0; i < Balance.RaidTicks && sim.Gates.All.Contains(g) && band.Leg == Civs.BandLeg.Raiding; i++) sim.Step();
        sim.Connectivity.Update();
        Assert.True(!sim.Gates.All.Contains(g), $"damage {g.Damage}, leg {band.Leg}, tick {sim.Tick}, raider at {raider.Position} (cage {cell}) foe {raider.FoeId} downed {raider.Downed} drafted {raider.Drafted}, comp {sim.Connectivity.ComponentOf(raider.Position)} vs goal {sim.Connectivity.ComponentOf(band.Goal)} goal {band.Goal}");
        Assert.Contains(sim.Events, e => e.Text.Contains("broken down your door"));
    }

    [Fact]
    public void AWideDrawbridge_IsLanesSideBySide_EachToItsFarBank_OfAStuff()
    {
        // A trench across the map (x 12..15), three levels deep; the far bank is two cells nearer on rows y >= 9 (until evened).
        var w = new VoxelWorld(32, 16, 10);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 32; x++)
            w.Set(x, y, z, x >= 12 && x <= (y >= 9 ? 13 : 15) && z >= 1 ? TileType.Air : TileType.Stone);
        var sim = new ColonySim(w) { NeedsEnabled = false };
        var hinge = new TilePos(11, 8, 4);
        Assert.NotNull(sim.Drawbridges.Survey(sim, hinge, 0, 21).Why);
        // Uneven lanes are refused: a drawbridge is rectangular.
        Assert.Contains("rectangular", sim.Drawbridges.Survey(sim, hinge, 0, 3).Why);
        for (int z = 1; z <= 3; z++) for (int y = 9; y < 16; y++) for (int x = 14; x <= 15; x++) sim.World.Set(x, y, z, TileType.Air);
        Assert.Contains("drawbridge of iron, 3 wide", sim.Commands.Execute(new PlaceDrawbridge(hinge, 0, 3, DoorMaterials.Iron)));
        var b = Assert.Single(sim.Drawbridges.All);
        Assert.Equal(new[] { 7, 8, 9 }, b.Lanes.Select(l => l.Hinge.Y));
        Assert.Equal(new[] { 4, 4, 4 }, b.Lanes.Select(l => l.Length));
        Assert.Equal(3, sim.Constructions.Count); // a blueprint a lane, at its hinge
        Assert.Equal((Catalog.Item("iron_ingot"), 8), (sim.Constructions.At(new TilePos(11, 7, 4))!.Cost.Material, sim.Constructions.At(new TilePos(11, 7, 4))!.Cost.Count));
        Assert.NotNull(sim.Drawbridges.Survey(sim, new TilePos(11, 9, 4), 0, 1).Why); // its lanes are taken

        foreach (var bp in sim.Constructions.All.ToList()) sim.CompleteConstruction(bp);
        Assert.Equal(12, b.Span().Count());
        Assert.All(b.Span(), c => Assert.True(Movement.IsStandable(sim.World, c)));
        Assert.Equal(DoorMaterials.MaxHp(DoorMaterials.Iron, 12), b.Health().Max);

        sim.Commands.Execute(new SetDrawbridge(new TilePos(13, 9, 4), true));
        sim.Step();
        Assert.True(b.Raised);
        Assert.All(b.Span(), c => Assert.False(Movement.IsStandable(sim.World, c)));
        var loaded = Snapshot.Load(Snapshot.Take(sim, new GameSettings(1, 32, 16, 10, 0, 1)));
        Assert.Equal(new[] { 4, 4, 4 }, Assert.Single(loaded.Drawbridges.All).Lanes.Select(l => l.Length));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));

        // Battered down it crashes across the gap and can't be drawn up again.
        sim.Drawbridges.Strike(sim, b, 1_000_000);
        Assert.True(b.Broken);
        Assert.False(b.Raised);
        Assert.All(b.Span(), c => Assert.True(Movement.IsStandable(sim.World, c)));
        Assert.Contains("broken", sim.Commands.Execute(new SetDrawbridge(hinge, true)));

        // Taken down: each lane's iron is left at its hinge.
        Assert.True(sim.RemoveStructure(hinge));
        Assert.Equal(24, sim.Items.Totals()[Catalog.Item("iron_ingot").Index]);
    }
}
