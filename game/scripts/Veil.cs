using Colony.Core.World;


/// <summary>
/// Unvisited sky islands are drawn as plain cloud, like undiscovered rock (see <see cref="Colony.Core.Procedural.SkyIslands.Hides"/>):
/// views skip what stands on them (plants, buildings, folk, champions, goods, names) until a colonist sets foot there.
/// </summary>
namespace ColonyGame;

public static class Veil
{
    /// <summary>Whether a cell is hidden in an unvisited island's cloud.</summary>
    public static bool Hides(VoxelWorld world, int x, int y, int z) => world.Sky is { VeiledCount: > 0 } s && s.Hides(x, y, z);

    public static bool Hides(VoxelWorld world, TilePos p) => Hides(world, p.X, p.Y, p.Z);

    /// <summary>Whether a room (a hall, a civilization's building) stands on an unvisited island.</summary>
    public static bool Hides(VoxelWorld world, Colony.Core.Industry.Room room)
    {
        if (world.Sky is not { VeiledCount: > 0 }) return false;
        foreach (var c in room.Cells) return Hides(world, c);
        return false;
    }

    /// <summary>Changes whenever an island is found (views that skip hidden things redraw on it).</summary>
    public static int Revision(VoxelWorld world) => (world.Sky?.FoundRevision ?? 0) + (world.ShowAll ? 1 << 24 : 0);
}
