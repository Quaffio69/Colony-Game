namespace Colony.Core.World;

/// <summary>
/// The open cells shut in together on one level: what thin walls, doors and windows (and solid tiles) close off round
/// a cell. A storey of a building whether or not it is zoned as a room; the view opens the building round it.
/// </summary>
public static class Enclosure
{
    /// <summary>
    /// Fills <paramref name="into"/> with the cells walled in with <paramref name="start"/> (4-way on its level, never
    /// across an edge with anything on it), and says whether they are shut in: false when it is solid, or the fill runs
    /// past <paramref name="max"/> cells or off the map (outdoors). <paramref name="into"/> holds what was reached either way.
    /// </summary>
    public static bool Fill(VoxelWorld world, TilePos start, int max, HashSet<TilePos> into)
    {
        if (!world.InBounds(start) || TileInfo.IsSolid(world.Get(start))) return false;
        var queue = new Queue<TilePos>();
        into.Add(start);
        queue.Enqueue(start);
        while (queue.TryDequeue(out var c))
            for (int i = 0; i < 4; i++)
            {
                var n = i switch { 0 => c.Offset(1, 0, 0), 1 => c.Offset(-1, 0, 0), 2 => c.Offset(0, 1, 0), _ => c.Offset(0, -1, 0) };
                if (world.EdgeBetween(c, n) != 0) continue;
                if (!world.InBounds(n)) return false;
                if (TileInfo.IsSolid(world.Get(n)) || !into.Add(n)) continue;
                if (into.Count > max) return false;
                queue.Enqueue(n);
            }
        return true;
    }
}
