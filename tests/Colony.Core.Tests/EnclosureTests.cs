using Colony.Core.World;

namespace Colony.Core.Tests;

public class EnclosureTests
{
    private static readonly byte Wall = EdgeInfo.Make(EdgeKind.Wall, 0);

    /// <summary>Thin walls round the cells x0..x1, y0..y1 on level z (a door on the west side when asked).</summary>
    private static void WallRound(VoxelWorld w, int x0, int y0, int x1, int y1, int z, bool door = false)
    {
        for (int x = x0; x <= x1; x++)
        {
            w.SetEdge(new TilePos(x, y1, z), EdgeInfo.North, Wall);
            w.SetEdge(new TilePos(x, y0 - 1, z), EdgeInfo.North, Wall);
        }
        for (int y = y0; y <= y1; y++)
        {
            w.SetEdge(new TilePos(x1, y, z), EdgeInfo.East, Wall);
            w.SetEdge(new TilePos(x0 - 1, y, z), EdgeInfo.East, door && y == y0 ? EdgeInfo.Make(EdgeKind.Door, 0) : Wall);
        }
    }

    [Fact]
    public void WalledHouse_IsShutIn_AndDoorsCloseIt()
    {
        var w = new VoxelWorld(32, 32, 8);
        WallRound(w, 5, 5, 8, 7, 2, door: true);
        var cells = new HashSet<TilePos>();
        Assert.True(Enclosure.Fill(w, new TilePos(6, 6, 2), 500, cells));
        Assert.Equal(12, cells.Count);
        Assert.DoesNotContain(new TilePos(4, 5, 2), cells);
    }

    [Fact]
    public void OpenGround_AndAGap_AreOutdoors()
    {
        var w = new VoxelWorld(32, 32, 8);
        Assert.False(Enclosure.Fill(w, new TilePos(6, 6, 2), 100, new HashSet<TilePos>()));
        WallRound(w, 5, 5, 8, 7, 2);
        w.SetEdge(new TilePos(8, 6, 2), EdgeInfo.East, 0); // a missing piece of wall
        Assert.False(Enclosure.Fill(w, new TilePos(6, 6, 2), 100, new HashSet<TilePos>()));
        w.Set(6, 6, 2, TileType.Stone);
        Assert.False(Enclosure.Fill(w, new TilePos(6, 6, 2), 100, new HashSet<TilePos>())); // solid: nothing to fill
    }

    [Fact]
    public void ShutInByTheMapEdge_IsNotEnclosed()
    {
        var w = new VoxelWorld(32, 32, 8);
        for (int i = 0; i <= 3; i++) // walls on the north and east sides only: the map's corner on the others
        {
            w.SetEdge(new TilePos(i, 3, 2), EdgeInfo.North, Wall);
            w.SetEdge(new TilePos(3, i, 2), EdgeInfo.East, Wall);
        }
        Assert.False(Enclosure.Fill(w, new TilePos(1, 1, 2), 100, new HashSet<TilePos>()));
    }
}
