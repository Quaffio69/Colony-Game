using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Nature;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

public class CopyTests
{
    // Ground: stone up to z=3, so floors stand at z=4.
    private static ColonySim Flat(int size = 64)
    {
        var w = new VoxelWorld(size, size, 14);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++) w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w);
    }

    [Fact]
    public void Turning_FourTimes_IsNoTurn_AndAnEdgeStaysBetweenTheSameTwoCells()
    {
        const int w = 5, d = 3;
        for (int turns = 0; turns < 4; turns++)
        {
            var (tw, td) = (turns & 1) == 0 ? (w, d) : (d, w);
            for (int y = -1; y < d; y++)
            for (int x = -1; x < w; x++)
            foreach (int side in new[] { EdgeInfo.East, EdgeInfo.North })
            {
                // The two cells either side of the edge, turned, are the two cells either side of the turned edge.
                var a = (x, y);
                var b = side == EdgeInfo.East ? (x + 1, y) : (x, y + 1);
                var ta = Copies.Turn(a.Item1, a.Item2, turns, w, d);
                var tb = Copies.Turn(b.Item1, b.Item2, turns, w, d);
                var (ex, ey, es) = Copies.TurnEdge(x, y, side, turns, w, d);
                var other = es == EdgeInfo.East ? (ex + 1, ey) : (ex, ey + 1);
                Assert.True(((ex, ey) == ta && other == tb) || ((ex, ey) == tb && other == ta), $"turns {turns}, edge ({x},{y}) side {side}");
            }
            // Cells stay inside the turned footprint.
            for (int y = 0; y < d; y++)
            for (int x = 0; x < w; x++)
            {
                var (tx, ty) = Copies.Turn(x, y, turns, w, d);
                Assert.InRange(tx, 0, tw - 1);
                Assert.InRange(ty, 0, td - 1);
            }
        }
        Assert.Equal(1, Copies.TurnFacing(0, 1)); // east turns south, as the waterworks' R does
        Assert.Equal(0, Copies.TurnFacing(3, 1));
    }

    /// <summary>A two-storey carpentry: a planned house with a workshop marked out on its ground floor and a joinery bench making two things.</summary>
    private static (Part Bench, Recipe First, Recipe Second) Workshop(ColonySim sim)
    {
        var plan = Houses.Survey(sim, new TilePos(10, 10, 3), new TilePos(15, 13, 3), 2, windows: 1);
        Assert.Empty(plan.Conflicts);
        Houses.Place(sim, plan, wall: 2, floor: 1, roof: 1, faction: 0);
        Assert.StartsWith("Carpentry", sim.Commands.Execute(new PaintRoom("carpentry", new TilePos(10, 10, 3), new TilePos(15, 13, 3))));
        var bench = Catalog.Part("carpentry.joinery_bench");
        var origin = new TilePos(12, 11, 4);
        Assert.Null(sim.Rooms.CanPlace(bench, origin, true, 1));
        var part = sim.Rooms.Place(bench, origin, true, 1)!;
        var first = bench.Recipes.First(r => r.Output.Id == "rough_furniture");
        var second = bench.Recipes.First(r => r.Output.Id == "spear");
        sim.Rooms.SetRecipe(part, first);
        sim.Rooms.SetOrder(part, second, true);
        sim.Rooms.SetPriority(part, second, 9);
        sim.Rooms.SetLimit(part, first, 12);
        return (part, first, second);
    }

    [Fact]
    public void ACopiedWorkshop_IsPlannedElsewhere_Turned_WithItsStationsAndOrders()
    {
        var sim = Flat();
        var (bench, first, second) = Workshop(sim);
        var copy = Copies.Capture(sim, 0, bench.Room);
        Assert.Single(copy.Rooms);
        Assert.Single(copy.Rooms[0].Parts);
        Assert.Equal(2, copy.Rooms[0].Parts[0].Orders.Count);
        Assert.Equal(6, copy.Width);
        Assert.Equal(4, copy.Depth);
        Assert.True(copy.Height >= 2); // the upper storey and roof came along
        int stairs = copy.Cells.Count(c => c.Kind == CopyTile.Stair), decks = copy.Cells.Count(c => c.Kind == CopyTile.Deck);
        Assert.Equal(2, stairs);
        Assert.Equal(23, decks);

        int before = sim.Constructions.Count;
        var origin = new TilePos(30, 30, 4);
        string msg = sim.Commands.Execute(new PlaceCopy(copy, origin, 1));
        Assert.StartsWith("Copy planned", msg);
        // Every planned piece of the original was planned again.
        Assert.Equal(before * 2, sim.Constructions.Count);
        // Turned once: 6 x 4 becomes 4 x 6.
        var rooms = sim.Rooms.All.Where(r => r != bench.Room && r.Type.Id == "carpentry").ToList();
        var room = Assert.Single(rooms);
        Assert.Equal(bench.Room.Cells.Count, room.Cells.Count);
        Assert.All(room.Cells, c => Assert.True(c.X >= 30 && c.X < 34 && c.Y >= 30 && c.Y < 36 && c.Z == 4, $"{c}"));
        var copied = Assert.Single(room.Parts);
        Assert.Equal(!bench.Rotated, copied.Rotated);
        Assert.False(copied.Built);
        Assert.Equal(2, copied.Orders.Count);
        Assert.Equal(first, copied.Orders[0].Recipe);
        Assert.Equal(12, copied.Orders[0].Limit);
        Assert.Equal(second, copied.Orders[1].Recipe);
        Assert.Equal(9, copied.Orders[1].Priority);
        // Upper floors and stairs over the copy too.
        Assert.Contains(sim.Constructions.All, b => b.Kind == StructureKind.Deck && b.Target.X >= 30 && b.Target.Z == 5);
        Assert.Equal(4, sim.Constructions.All.Count(b => b.Kind == StructureKind.Stair));
    }

    [Fact]
    public void ACopy_IsAllOrNothing_AndNamesWhatIsInTheWay()
    {
        var sim = Flat();
        var (bench, _, _) = Workshop(sim);
        var copy = Copies.Capture(sim, 0, new TilePos(9, 9, 3), new TilePos(16, 14, 3));
        Assert.Single(copy.Rooms);
        // A rock in the way.
        sim.World.Set(31, 31, 4, TileType.Stone);
        int before = sim.Constructions.Count, rooms = sim.Rooms.All.Count;
        var laid = Copies.Lay(copy, new TilePos(30, 30, 4), 0);
        Assert.Contains(Copies.Survey(sim, 0, laid), c => c.Cell == new TilePos(31, 31, 4));
        string msg = sim.Commands.Execute(new PlaceCopy(copy, new TilePos(30, 30, 4), 0));
        Assert.StartsWith("Can't place the copy", msg);
        Assert.Equal(before, sim.Constructions.Count);
        Assert.Equal(rooms, sim.Rooms.All.Count);
        // Onto itself: everything is in its own way (the station, the stairs).
        Assert.NotEmpty(Copies.Survey(sim, 0, Copies.Lay(copy, new TilePos(10, 10, 4), 0)));
    }

    [Fact]
    public void ACapture_TrimsToWhatIsBuilt_AndBuiltWallsCountToo()
    {
        var sim = Flat();
        // A built wall and floor (no plans): a fence line along the north edge of (20..22, 20) and a floor under it.
        for (int x = 20; x <= 22; x++)
        {
            sim.World.SetEdge(new TilePos(x, 20, 4), EdgeInfo.North, EdgeInfo.Make(EdgeKind.Wall, 1));
            sim.World.SetFloor(new TilePos(x, 20, 4), 2);
        }
        var copy = Copies.Capture(sim, 0, new TilePos(15, 15, 3), new TilePos(28, 28, 3));
        Assert.Equal(3, copy.Width);
        Assert.Equal(1, copy.Depth);
        Assert.Equal(3, copy.Edges.Count);
        Assert.All(copy.Edges, e => Assert.Equal(StructureKind.EdgeWall, e.Piece));
        Assert.Equal(3, copy.Cells.Count(c => c.Kind == CopyTile.Floor));
        Assert.Empty(copy.Rooms);
        Assert.Equal("3 wall pieces, 3 floor cells", copy.Describe());
        string msg = sim.Commands.Execute(new PlaceCopy(copy, new TilePos(40, 40, 4), 2));
        Assert.StartsWith("Copy planned", msg);
        // Turned twice: the walls run along the south edge of the new row.
        for (int x = 40; x <= 42; x++)
        {
            Assert.Equal(StructureKind.EdgeWall, sim.Constructions.EdgeAt(new TilePos(x, 39, 4), EdgeInfo.North)?.Kind);
            Assert.Equal(StructureKind.Floor, sim.Constructions.CoverAt(new TilePos(x, 40, 4), false)?.Kind);
        }
    }

    [Fact]
    public void ACopyBesideATree_IsRefused_UntilItIsChopped()
    {
        var sim = Flat();
        sim.World.SetFloor(new TilePos(20, 20, 4), 1);
        var copy = Copies.Capture(sim, 0, new TilePos(20, 20, 3), new TilePos(20, 20, 3));
        Assert.Single(copy.Cells);
        sim.World.Set(41, 41, 3, TileType.Grass);
        Assert.True(sim.Flora.Add(new Plant(new TilePos(41, 41, 4), PlantKind.Oak, 255, 0)));
        var conflicts = Copies.Survey(sim, 0, Copies.Lay(copy, new TilePos(41, 41, 4), 0));
        Assert.Contains("tree", Assert.Single(conflicts).Why);
    }
}
