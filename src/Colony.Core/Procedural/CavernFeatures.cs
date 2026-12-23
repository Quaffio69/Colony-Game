using Colony.Core.World;

namespace Colony.Core.Procedural;

/// <summary>One column of a cavern lake: water fills the cavern's open cells from <see cref="Floor"/> up to (not including) <see cref="Level"/>.</summary>
public readonly record struct CavernLakeColumn(int X, int Y, int Floor, int Level);

/// <summary>
/// What makes a cavern worth finding (generator 7 on, <see cref="WorldShape"/>): ore lodes broken open in its walls and
/// floor, far denser than in the solid rock round it, and still lakes in some of its hollows. Both read only the cavern
/// spans (<see cref="Geology.CavernSpan"/>), so they follow from the seed like the rest of the ground.
/// </summary>
public static class CavernFeatures
{
    /// <summary>Edge of the grid cells cavern lodes are scattered over (at most one a cell and layer).</summary>
    public const int LodeCell = 14;
    /// <summary>Share of lode cells over open cavern that hold a lode.</summary>
    public const float LodeChance = 0.45f;
    private const float MaxLodeRadius = 4.5f;

    /// <summary>Edge of the grid cells cavern lakes are sought in (one try a cell and layer).</summary>
    public const int LakeCell = 64;
    /// <summary>Share of lake cells that try for a lake.</summary>
    public const float LakeChance = 0.35f;
    /// <summary>A hollow that would flood more columns than this at a depth tries a shallower lake (or none).</summary>
    public const int MaxLakeColumns = 2000;
    /// <summary>Points a lake cell tries for open cavern to start from.</summary>
    private const int LakeTries = 12;
    /// <summary>Smaller pools aren't kept.</summary>
    public const int MinLakeColumns = 12;

    /// <summary>
    /// The open span a cavern layer really has in a column, as <see cref="WorldGenerator"/> carves it: cells from
    /// <paramref name="floor"/> up to <paramref name="top"/> - 1 (clear of the bedrock and of the rock kept under the surface).
    /// </summary>
    public static bool OpenSpan(Geology g, Terrain t, int x, int y, int layer, out int floor, out int top)
    {
        floor = top = 0;
        if (!g.CavernSpan(x, y, layer, out int f, out int h)) return false;
        floor = Math.Max(f, g.BedrockTop(x, y) + 2);
        top = Math.Min(f + h, t.SurfaceAt(x, y) - WorldGenerator.CavernRoof);
        return floor < top;
    }

    /// <summary>
    /// Ore lodes in the rock round the caverns of a chunk column: lumpy ellipsoids centred on a cavern's ground, so they
    /// show in its floor and lower walls once found. Richer than the deposits at that depth (picked as if deeper). Like
    /// <see cref="WorldGenerator"/>'s ore, a column writes only its own tiles, so columns run in parallel.
    /// </summary>
    internal static void PlaceLodes(WorldGenSettings s, Terrain t, IGenWorld world, int cx, int cy, int cz0, int cz1)
    {
        var g = world.Geology!;
        if (g.CavernLayers.Length == 0) return;
        int x0 = cx * Chunk.Size, y0 = cy * Chunk.Size;
        int x1 = Math.Min(x0 + Chunk.Size, s.Width) - 1, y1 = Math.Min(y0 + Chunk.Size, s.Depth) - 1;
        int r = (int)MathF.Ceiling(MaxLodeRadius);
        int gx0 = FloorDiv(x0 - r, LodeCell), gx1 = FloorDiv(x1 + r, LodeCell);
        int gy0 = FloorDiv(y0 - r, LodeCell), gy1 = FloorDiv(y1 + r, LodeCell);
        for (int layer = 0; layer < g.CavernLayers.Length; layer++)
        for (int gy = gy0; gy <= gy1; gy++)
        for (int gx = gx0; gx <= gx1; gx++)
        {
            int seed = s.Seed + 950 + layer * 17;
            if (Noise.Hash(gx, gy, layer, seed) > LodeChance) continue;
            float px = (gx + Noise.Hash(gx, gy, layer, seed + 1)) * LodeCell;
            float py = (gy + Noise.Hash(gx, gy, layer, seed + 2)) * LodeCell;
            int ix = (int)px, iy = (int)py;
            if (ix < 0 || iy < 0 || ix >= s.Width || iy >= s.Depth) continue;
            if (!OpenSpan(g, t, ix, iy, layer, out int floor, out _)) continue; // only where the cavern is open
            float pz = floor - 0.5f + Noise.Hash(gx, gy, layer, seed + 3) * 2f;
            float height01 = Math.Clamp(pz / s.Height - 0.1f, 0f, 1f); // a cavern's lodes run as rich as rock deeper down
            var mineral = WorldGenerator.DepositMineral(height01, Noise.Hash(gx, gy, layer, seed + 4));
            float scale = TileInfo.IsGem(mineral) ? 0.6f : 1f;
            float rx = (2f + Noise.Hash(gx, gy, layer, seed + 5) * 2.5f) * scale;
            float ry = (2f + Noise.Hash(gx, gy, layer, seed + 6) * 2.5f) * scale;
            float rz = (1.5f + Noise.Hash(gx, gy, layer, seed + 7) * 1.5f) * scale;

            int bx0 = Math.Max(x0, (int)MathF.Floor(px - rx)), bx1 = Math.Min(x1, (int)MathF.Ceiling(px + rx));
            int by0 = Math.Max(y0, (int)MathF.Floor(py - ry)), by1 = Math.Min(y1, (int)MathF.Ceiling(py + ry));
            int bz0 = Math.Max(Math.Max(1, cz0 << Chunk.Shift), (int)MathF.Floor(pz - rz)), bz1 = Math.Min(Math.Min(s.Height - 1, (cz1 << Chunk.Shift) + Chunk.Mask), (int)MathF.Ceiling(pz + rz));
            for (int z = bz0; z <= bz1; z++)
            for (int y = by0; y <= by1; y++)
            for (int x = bx0; x <= bx1; x++)
            {
                float dx = (x + 0.5f - px) / rx, dy = (y + 0.5f - py) / ry, dz = (z + 0.5f - pz) / rz;
                float lumpy = 0.75f + 0.5f * Noise.Hash(x, y, z, seed + 8);
                if (dx * dx + dy * dy + dz * dz > lumpy) continue;
                if (world.Get(x, y, z) == TileType.Stone && z > g.BedrockTop(x, y)) world.SetForGeneration(x, y, z, mineral);
            }
        }
    }

    /// <summary>
    /// Lakes in cavern hollows. From a point in each lake cell (on open cavern) the search walks downhill to the bottom of
    /// its hollow, then floods it 2-4 levels deep: every column joined to it whose floor lies below that level. A level that
    /// would flood too much (the hollow spills into the wide cavern), or reach the roof anywhere, tries a level lower. The
    /// rim stands at or above the water everywhere, so a lake is at rest from the start. Sites search in parallel and are
    /// kept in site order (a hollow two sites found is kept once).
    /// </summary>
    public static CavernLakeColumn[] FindLakes(WorldGenSettings s, Terrain t, Geology g)
    {
        if (g.CavernLayers.Length == 0) return [];
        int cw = (s.Width + LakeCell - 1) / LakeCell, cd = (s.Depth + LakeCell - 1) / LakeCell;
        int sites = cw * cd * g.CavernLayers.Length;
        var found = new List<CavernLakeColumn>?[sites];
        Parallel.For(0, sites, i =>
        {
            int layer = i / (cw * cd), gx = i % cw, gy = i / cw % cd;
            int seed = s.Seed + 970 + layer * 13;
            if (Noise.Hash(gx, gy, layer, seed) > LakeChance) return;
            // The first of a few points in the cell that lies on open cavern.
            int x = 0, y = 0, floor = 0, top = 0;
            bool open = false;
            for (int k = 0; k < LakeTries && !open; k++)
            {
                x = Math.Min(s.Width - 1, (int)((gx + Noise.Hash(gx, gy, layer * 64 + k, seed + 1)) * LakeCell));
                y = Math.Min(s.Depth - 1, (int)((gy + Noise.Hash(gx, gy, layer * 64 + k, seed + 2)) * LakeCell));
                open = OpenSpan(g, t, x, y, layer, out floor, out top);
            }
            if (!open) return;
            // Downhill to the hollow's bottom.
            for (int step = 0; step < 256; step++)
            {
                int bx = x, by = y, bf = floor, btop = top;
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + Dx[k], ny = y + Dy[k];
                    if (nx < 0 || ny < 0 || nx >= s.Width || ny >= s.Depth) continue;
                    if (OpenSpan(g, t, nx, ny, layer, out int nf, out int nt) && nf < bf && Math.Max(floor, nf) < Math.Min(top, nt))
                        (bx, by, bf, btop) = (nx, ny, nf, nt);
                }
                if (bf == floor) break;
                (x, y, floor, top) = (bx, by, bf, btop);
            }
            for (int depth = 2 + (int)(Noise.Hash(gx, gy, layer, seed + 3) * 2.99f); depth >= 1; depth--)
                if (Flood(s, t, g, layer, x, y, floor + depth) is { } lake)
                {
                    found[i] = lake;
                    return;
                }
        });
        var taken = new HashSet<long>();
        var result = new List<CavernLakeColumn>();
        for (int i = 0; i < sites; i++)
        {
            if (found[i] is not { } lake) continue;
            int layer = i / (cw * cd);
            long Key(CavernLakeColumn c) => ((long)layer * s.Depth + c.Y) * s.Width + c.X;
            if (lake.Exists(c => taken.Contains(Key(c)))) continue;
            foreach (var c in lake)
            {
                taken.Add(Key(c));
                result.Add(c);
            }
        }
        return result.ToArray();
    }

    private static readonly int[] Dx = [1, -1, 0, 0], Dy = [0, 0, 1, -1];

    /// <summary>The columns water at <paramref name="level"/> fills from (x, y), or null if it overflows, reaches the map's border or is mostly roofed over.</summary>
    private static List<CavernLakeColumn>? Flood(WorldGenSettings s, Terrain t, Geology g, int layer, int x, int y, int level)
    {
        var seen = new HashSet<long> { (long)y * s.Width + x };
        var queue = new Queue<(int X, int Y, int Floor, int Top)>();
        OpenSpan(g, t, x, y, layer, out int f0, out int t0);
        if (t0 <= level) return null; // the lake's bottom must have air over the water (lower places by the walls may fill to the roof)
        queue.Enqueue((x, y, f0, t0));
        var lake = new List<CavernLakeColumn>();
        int drowned = 0; // columns filled to the roof (by the walls, where the roof comes down)
        while (queue.Count > 0)
        {
            var (cx, cy, floor, top) = queue.Dequeue();
            if (cx == 0 || cy == 0 || cx == s.Width - 1 || cy == s.Depth - 1) return null; // the map's border drains
            lake.Add(new CavernLakeColumn(cx, cy, floor, level));
            if (top <= level) drowned++;
            if (lake.Count > MaxLakeColumns) return null;
            for (int k = 0; k < 4; k++)
            {
                int nx = cx + Dx[k], ny = cy + Dy[k];
                if (nx < 0 || ny < 0 || nx >= s.Width || ny >= s.Depth) continue;
                if (!OpenSpan(g, t, nx, ny, layer, out int nf, out int nt) || nf >= level) continue; // rock or the dry rim
                if (Math.Max(floor, nf) >= Math.Min(top, nt)) continue; // no opening between them
                if (seen.Add((long)ny * s.Width + nx)) queue.Enqueue((nx, ny, nf, nt));
            }
        }
        // Mostly open water: a hollow whose roof comes down into it all round is a sump, not a lake.
        return lake.Count >= MinLakeColumns && drowned * 4 <= lake.Count ? lake : null;
    }

    private static int FloorDiv(int a, int b) => a >= 0 ? a / b : (a - b + 1) / b;
}
