using Colony.Core.World;


/// <summary>
/// Unvisited sky islands are drawn as plain cloud, like undiscovered rock (see <see cref="Colony.Core.Procedural.SkyIslands.Hides"/>),
/// and land the viewing colony has not explored lies under the fog of war (<see cref="VoxelWorld.Fog"/>): views skip what
/// stands there (plants, buildings, folk, champions, animals, goods, names) until a colonist comes.
/// </summary>
namespace ColonyGame;

public static class Veil
{
    /// <summary>Whether a cell is hidden in an unvisited island's cloud or under the fog of war.</summary>
    public static bool Hides(VoxelWorld world, int x, int y, int z) =>
        world.Fogged(x, y) || (world.Sky is { VeiledCount: > 0 } s && s.Hides(x, y, z));

    public static bool Hides(VoxelWorld world, TilePos p) => Hides(world, p.X, p.Y, p.Z);

    /// <summary>Whether a room (a hall, a civilization's building) stands on an unvisited island or under the fog.</summary>
    public static bool Hides(VoxelWorld world, Colony.Core.Industry.Room room)
    {
        if (world.Sky is not { VeiledCount: > 0 } && world.FogShown == null) return false;
        foreach (var c in room.Cells) return Hides(world, c);
        return false;
    }

    /// <summary>Changes whenever an island is found or land explored (views that skip hidden things redraw on it).</summary>
    public static int Revision(VoxelWorld world) =>
        (world.Sky?.FoundRevision ?? 0) + (world.ShowAll ? 1 << 24 : 0) + (world.FogShown is { } f ? (f.Revision << 8) + (1 << 25) : 0);
}
