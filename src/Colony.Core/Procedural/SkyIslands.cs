using Colony.Core.World;

namespace Colony.Core.Procedural;

/// <summary>A vine hanging from a sky island's rim to the ground: climbed like a stair from <see cref="Bottom"/> (the cell
/// over the ground) to <see cref="Top"/> (level with the island's walking floor).</summary>
public readonly record struct SkyVine(int X, int Y, int Bottom, int Top);

/// <summary>
/// The sky layer (generator 11): islands of cloud floating high over the land, the sky people's home. They cover most of the
/// map, one island (a frayed oval) to each cell of a grid (<see cref="Spacing"/> tiles: always far bigger than a site), split
/// from their neighbours by open channels and joined to some of them by narrow isthmuses (a spanning tree, so every island
/// can be walked to, and a few more: cloud bridges). Each is grass over soil over cloud, its rim cloud to the top (puffed up
/// here and there, so it reads as cloud from above), domed a little on top and hanging in a lumpy cone
/// below, with lumps of ore in it (copper, tin and iron mostly: a start for whoever climbs up) and woods on it
/// (FloraGenerator). Vines (<see cref="SkyVine"/>, <see cref="TileType.Vine"/>) hang from their rims down to the land.
/// Where a mountain rises too close under an island, the island is pierced: the peak stands up through a hole in it.
/// <para>A pure function of the recipe (seed, size, the terrain's heights): rebuilt with the world, never saved. Cloud holds
/// itself up (CaveIns), so digging into an island never drops it.</para>
/// </summary>
public sealed class SkyIslands
{
    /// <summary>Worlds lower than this have no room for a sky layer (nor narrower than <see cref="MinWidth"/>).</summary>
    public const int MinHeight = 192, MinWidth = 256;
    /// <summary>Levels of open air kept at least between the land and an island's underside.</summary>
    public const int Clearance = 12;
    /// <summary>Open channel between neighbouring islands (tiles, at its narrowest).</summary>
    public const int Channel = 8;

    private readonly WorldGenSettings _s;
    private readonly Terrain _t;
    private readonly int _gw, _gd, _seed;
    private readonly float[] _cx, _cy, _r, _ux, _uy, _aspect; // centre, radius, long axis and how stretched along it
    private readonly bool[] _east, _north;
    private readonly float[] _bulgeE, _bulgeN;
    private readonly List<SkyVine> _vines = new();
    // Each column's island top and bottom, worked out the first time asked (Unknown until then; -1: no island).
    private readonly short[] _tops, _bottoms;
    private const short Unknown = short.MinValue;

    /// <summary>Grid cell size: one island to a cell.</summary>
    public int Spacing { get; }
    private readonly float _cellX, _cellY; // the cells, fitted to the map (Spacing or a little over or under)
    /// <summary>The level island tops float at, on average (their walking floor is one above).</summary>
    public int Level { get; }
    /// <summary>Islands across and down the grid.</summary>
    public int Count => _gw * _gd;
    /// <summary>The vines hanging from the islands' rims to the land.</summary>
    public IReadOnlyList<SkyVine> Vines => _vines;

    /// <summary>The sky layer of a world, or null where it has none (an older generator, or too small a world).</summary>
    public static SkyIslands? For(WorldGenSettings s, Terrain t)
    {
        if (s.Shape.Generator < 11 || t.Landform == null || s.Height < MinHeight || Math.Min(s.Width, s.Depth) < MinWidth) return null;
        return new SkyIslands(s, t);
    }

    private SkyIslands(WorldGenSettings s, Terrain t)
    {
        _s = s;
        _t = t;
        _seed = s.Seed + 0x5c1;
        _tops = new short[s.Width * s.Depth];
        _bottoms = new short[s.Width * s.Depth];
        Array.Fill(_tops, Unknown);
        Spacing = Math.Clamp(Math.Min(s.Width, s.Depth) / 10, 96, 192);
        Level = (int)(s.Height * 0.76f);
        _gw = Math.Max(1, (int)MathF.Round((float)s.Width / Spacing));
        _gd = Math.Max(1, (int)MathF.Round((float)s.Depth / Spacing));
        _cellX = (float)s.Width / _gw;
        _cellY = (float)s.Depth / _gd;
        int n = _gw * _gd;
        _cx = new float[n];
        _cy = new float[n];
        _r = new float[n];
        _ux = new float[n];
        _uy = new float[n];
        _aspect = new float[n];
        for (int j = 0; j < _gd; j++)
        for (int i = 0; i < _gw; i++)
        {
            int k = j * _gw + i;
            _cx[k] = (i + 0.22f + 0.56f * Noise.Hash(i, j, 1, _seed)) * _cellX;
            _cy[k] = (j + 0.22f + 0.56f * Noise.Hash(i, j, 2, _seed)) * _cellY;
            _r[k] = (0.46f + 0.12f * Noise.Hash(i, j, 3, _seed)) * Math.Min(_cellX, _cellY);
            // Each its own shape: stretched up to half again along an axis of its own (and squeezed across it).
            float turn = Noise.Hash(i, j, 11, _seed) * MathF.PI;
            _ux[k] = MathF.Cos(turn);
            _uy[k] = MathF.Sin(turn);
            _aspect[k] = 1f + 0.5f * Noise.Hash(i, j, 12, _seed);
        }
        // Isthmuses: a spanning tree over the grid's neighbours (Kruskal, edges in a rolled order), then a quarter of the rest.
        _east = new bool[n];
        _north = new bool[n];
        _bulgeE = new float[n];
        _bulgeN = new float[n];
        var edges = new List<(float Roll, int K, bool East)>();
        for (int j = 0; j < _gd; j++)
        for (int i = 0; i < _gw; i++)
        {
            int k = j * _gw + i;
            if (i + 1 < _gw) edges.Add((Noise.Hash(i, j, 4, _seed), k, true));
            if (j + 1 < _gd) edges.Add((Noise.Hash(i, j, 5, _seed), k, false));
            _bulgeE[k] = (Noise.Hash(i, j, 6, _seed) - 0.5f) * 0.36f;
            _bulgeN[k] = (Noise.Hash(i, j, 7, _seed) - 0.5f) * 0.36f;
        }
        edges.Sort((a, b) => a.Roll != b.Roll ? a.Roll.CompareTo(b.Roll) : a.K != b.K ? a.K.CompareTo(b.K) : a.East.CompareTo(b.East));
        var parent = new int[n];
        for (int k = 0; k < n; k++) parent[k] = k;
        int Find(int k)
        {
            while (parent[k] != k) k = parent[k] = parent[parent[k]];
            return k;
        }
        foreach (var (roll, k, east) in edges)
        {
            int other = east ? k + 1 : k + _gw;
            int a = Find(k), b = Find(other);
            bool tree = a != b;
            if (tree) parent[a] = b;
            if (tree || Noise.Hash(k, east ? 1 : 2, 8, _seed) < 0.25f)
            {
                if (east) _east[k] = true;
                else _north[k] = true;
            }
        }
        PlaceVines();
    }

    /// <summary>The island in a column, if any: its tiles run from <paramref name="bottom"/> up to <paramref name="top"/>
    /// (grass), and <paramref name="island"/> is the grid cell it belongs to (an isthmus: the nearer of the two it joins).</summary>
    public bool Column(int x, int y, out int top, out int bottom, out int island) => Column(x, y, out top, out bottom, out island, out _);

    /// <summary>As <see cref="Column(int, int, out int, out int, out int)"/>, and whether the column is cloud to the top: the
    /// fluffy rim round every island (a few tiles wide, puffed up a level here and there) and the isthmuses, cloud bridges.</summary>
    public bool Column(int x, int y, out int top, out int bottom, out int island, out bool cloud)
    {
        top = bottom = island = -1;
        cloud = false;
        if (x < 4 || y < 4 || x >= _s.Width - 4 || y >= _s.Depth - 4) return false;
        int gx = Math.Min(_gw - 1, (int)(x / _cellX)), gy = Math.Min(_gd - 1, (int)(y / _cellY));
        // The channels between islands follow a warped split, not straight lines: each column is weighed from a point pushed
        // up to a couple of dozen tiles off it by broad noise.
        float wx = x + 0.5f + 48f * (Noise.Fbm2D(x / 70f, y / 70f, _seed + 31, 2) - 0.5f);
        float wy = y + 0.5f + 48f * (Noise.Fbm2D(x / 70f, y / 70f, _seed + 37, 2) - 0.5f);
        float d1 = float.MaxValue, d2 = float.MaxValue;
        int best = -1;
        for (int j = gy - 1; j <= gy + 1; j++)
        for (int i = gx - 1; i <= gx + 1; i++)
        {
            if (i < 0 || j < 0 || i >= _gw || j >= _gd) continue;
            int k = j * _gw + i;
            float dx = wx - _cx[k], dy = wy - _cy[k];
            float d = MathF.Sqrt(dx * dx + dy * dy);
            if (d < d1) { d2 = d1; d1 = d; best = k; }
            else if (d < d2) d2 = d;
        }
        if (best < 0) return false;
        float rough = Noise.Fbm2D(x / 90f, y / 90f, _seed + 11, 3);
        int lift = (int)MathF.Round(5f * (rough - 0.5f));
        // Its coast: a stretched oval, frayed by broad bays and capes and finer ragged noise.
        float edge = _r[best] * (1f + 0.6f * (Noise.Fbm2D(x / 55f, y / 55f, _seed + 13, 3) - 0.5f)
            + 0.25f * (Noise.Fbm2D(x / 16f, y / 16f, _seed + 15, 2) - 0.5f));
        float ox = x + 0.5f - _cx[best], oy = y + 0.5f - _cy[best];
        float along = (ox * _ux[best] + oy * _uy[best]) / _aspect[best], across = (oy * _ux[best] - ox * _uy[best]) * _aspect[best];
        float de = MathF.Sqrt(along * along + across * across);
        if (de < edge && d2 - d1 > Channel + 10f * Noise.Fbm2D(x / 30f, y / 30f, _seed + 41, 2))
        {
            float f = 1f - de / edge;
            top = Level + lift + (int)MathF.Round(2f * f);
            float lumpy = 0.7f + 0.6f * Noise.Fbm2D(x / 14f, y / 14f, _seed + 17, 2);
            bottom = top - 2 - (int)(24f * MathF.Pow(f, 0.6f) * lumpy);
            island = best;
            float rim = 2f + 4f * Noise.Fbm2D(x / 9f, y / 9f, _seed + 23, 2);
            if ((edge - de) * _r[best] / MathF.Max(1f, edge) < rim)
            {
                cloud = true;
                if (Noise.Value2D(x / 3.5f, y / 3.5f, _seed + 29) > 0.62f) top++; // a puff
            }
        }
        else if (Isthmus(x, y, gx, gy, out island))
        {
            top = Level + lift;
            bottom = top - 2;
            cloud = true;
        }
        else return false;
        // Pierced where the land rises too close under it.
        int ground = _t.SurfaceAt(x, y) + _t.Water[y * _s.Width + x];
        if (bottom <= ground + Clearance) { top = bottom = island = -1; cloud = false; return false; }
        return true;
    }

    /// <summary>The top of the island over a column, or -1 where there is none (as generated: digging doesn't change it).</summary>
    public int TopAt(int x, int y)
    {
        if ((uint)x >= (uint)_s.Width || (uint)y >= (uint)_s.Depth) return -1;
        return Cached(y * _s.Width + x, x, y) ? _tops[y * _s.Width + x] : -1;
    }

    /// <summary>The lowest island tile in a column, or <see cref="int.MaxValue"/> where there is no island.</summary>
    public int BottomAt(int x, int y)
    {
        if ((uint)x >= (uint)_s.Width || (uint)y >= (uint)_s.Depth) return int.MaxValue;
        return Cached(y * _s.Width + x, x, y) ? _bottoms[y * _s.Width + x] : int.MaxValue;
    }

    /// <summary>Whether a column carries an island, working its top and bottom out once (a race between threads only ever
    /// writes the same values).</summary>
    private bool Cached(int i, int x, int y)
    {
        short top = Volatile.Read(ref _tops[i]);
        if (top == Unknown)
        {
            bool has = Column(x, y, out int t, out int b, out _);
            _bottoms[i] = (short)(has ? b : -1);
            top = (short)(has ? t : -1);
            Volatile.Write(ref _tops[i], top);
        }
        return top >= 0;
    }

    /// <summary>An isthmus over a column: a narrow strip on a gentle arc between two joined islands' centres.</summary>
    private bool Isthmus(int x, int y, int gx, int gy, out int island)
    {
        island = -1;
        float px = x + 0.5f, py = y + 0.5f;
        float width = 1.6f + 1.4f * Noise.Fbm2D(x / 20f, y / 20f, _seed + 19, 2);
        for (int j = gy - 1; j <= gy + 1; j++)
        for (int i = gx - 1; i <= gx + 1; i++)
        {
            if (i < 0 || j < 0 || i >= _gw || j >= _gd) continue;
            int k = j * _gw + i;
            for (int e = 0; e < 2; e++)
            {
                bool east = e == 0;
                if (east ? !_east[k] : !_north[k]) continue;
                int o = east ? k + 1 : k + _gw;
                float ax = _cx[k], ay = _cy[k], bx = _cx[o], by = _cy[o];
                float ux = bx - ax, uy = by - ay, len = MathF.Sqrt(ux * ux + uy * uy);
                ux /= len;
                uy /= len;
                float along = (px - ax) * ux + (py - ay) * uy;
                if (along < 0 || along > len) continue;
                float t = along / len;
                float bulge = (east ? _bulgeE[k] : _bulgeN[k]) * len * MathF.Sin(MathF.PI * t);
                float qx = ax + ux * along - uy * bulge, qy = ay + uy * along + ux * bulge;
                float dx = px - qx, dy = py - qy;
                if (dx * dx + dy * dy < width * width)
                {
                    island = t < 0.5f ? k : o;
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// Vines from every island's rim: five to eight round it, each hanging from the first open column past the rim (walking
    /// out from the centre) down to dry land at least eight levels below.
    /// </summary>
    private void PlaceVines()
    {
        for (int k = 0; k < Count; k++)
        {
            int n = 5 + (int)(Noise.Hash(k, 0, 9, _seed) * 4);
            float turn = Noise.Hash(k, 1, 9, _seed) * MathF.Tau;
            for (int v = 0; v < n; v++)
            {
                float a = turn + v * MathF.Tau / n + (Noise.Hash(k, v, 10, _seed) - 0.5f) * 0.5f;
                float dx = MathF.Cos(a), dy = MathF.Sin(a);
                int rimTop = -1;
                for (float d = 0; d < Spacing; d += 0.7f)
                {
                    int x = (int)(_cx[k] + dx * d), y = (int)(_cy[k] + dy * d);
                    if (x < 6 || y < 6 || x >= _s.Width - 6 || y >= _s.Depth - 6) break;
                    if (Column(x, y, out int top, out _, out int owner) && owner == k) { rimTop = top; continue; }
                    if (rimTop < 0) break; // the centre itself is open (pierced): no rim this way
                    int i = y * _s.Width + x;
                    int ground = _t.SurfaceAt(x, y);
                    // An open column beside the rim (no island over it at all) over dry land well below.
                    int beside = Beside(x, y, k);
                    if (beside >= 0 && TopAt(x, y) < 0 && _t.Kind[i] == SurfaceKind.Land && _t.Water[i] == 0 && beside - ground >= 8)
                        _vines.Add(new SkyVine(x, y, ground + 1, beside + 1));
                    break;
                }
            }
        }
    }

    /// <summary>The top of a column of <paramref name="island"/> orthogonally beside one (the highest, if several), or -1:
    /// a vine there tops out level with that island's floor.</summary>
    private int Beside(int x, int y, int island)
    {
        int best = -1;
        ReadOnlySpan<(int, int)> sides = [(1, 0), (-1, 0), (0, 1), (0, -1)];
        foreach (var (sx, sy) in sides)
            if (Column(x + sx, y + sy, out int t, out _, out int owner) && owner == island) best = Math.Max(best, t);
        return best;
    }

    // ---- Writing the voxels -------------------------------------------------------------------------------------------

    /// <summary>Cell size of the grid ore lumps are scattered over (at most one lump per cell).</summary>
    private const int LumpCell = 11;

    /// <summary>
    /// Writes the islands, their ore and the vines into one chunk column (world generation: columns run in parallel, each
    /// writes only its own tiles). Grass on top, two levels of soil under it, cloud below.
    /// </summary>
    internal void Fill(VoxelWorld world, int cx, int cy)
    {
        int x0 = cx * Chunk.Size, y0 = cy * Chunk.Size;
        int x1 = Math.Min(x0 + Chunk.Size, world.Width), y1 = Math.Min(y0 + Chunk.Size, world.Depth);
        const int n = Chunk.Size * Chunk.Size;
        Span<short> tops = stackalloc short[n], bottoms = stackalloc short[n];
        Span<bool> clouds = stackalloc bool[n];
        int lo = int.MaxValue, hi = -1;
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
        {
            int c = (y - y0) * Chunk.Size + (x - x0);
            bool has = Column(x, y, out int top, out int bottom, out _, out clouds[c]);
            int i = y * _s.Width + x;
            _bottoms[i] = (short)(has ? bottom : -1);
            Volatile.Write(ref _tops[i], (short)(has ? top : -1));
            if (has)
            {
                tops[c] = (short)Math.Min(top, world.Height - 2);
                bottoms[c] = (short)Math.Max(bottom, 1);
                lo = Math.Min(lo, bottoms[c]);
                hi = Math.Max(hi, tops[c]);
            }
            else tops[c] = bottoms[c] = -1;
        }
        // Vines hanging in this chunk column.
        var vines = new List<SkyVine>();
        foreach (var v in _vines)
            if (v.X >= x0 && v.X < x1 && v.Y >= y0 && v.Y < y1)
            {
                vines.Add(v);
                lo = Math.Min(lo, v.Bottom);
                hi = Math.Max(hi, v.Top);
            }
        if (hi < 0) return;

        var tiles = new TileType[Chunk.Volume];
        for (int cz = lo >> Chunk.Shift; cz <= hi >> Chunk.Shift; cz++)
        {
            var chunk = world.GetChunk(cx, cy, cz);
            if (chunk == null) continue;
            int zLo = cz << Chunk.Shift, zHi = zLo + Chunk.Size - 1;
            bool any = false;
            if (chunk.IsUniform) Array.Fill(tiles, chunk.UniformType);
            else
                for (int lz = 0; lz < Chunk.Size; lz++)
                for (int ly = 0; ly < Chunk.Size; ly++)
                for (int lx = 0; lx < Chunk.Size; lx++)
                    tiles[Chunk.Index(lx, ly, lz)] = chunk.Get(lx, ly, lz);
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int c = (y - y0) * Chunk.Size + (x - x0);
                int top = tops[c];
                if (top < 0 || top < zLo || bottoms[c] > zHi) continue;
                for (int z = Math.Max(zLo, bottoms[c]); z <= Math.Min(zHi, top); z++)
                {
                    tiles[Chunk.Index(x - x0, y - y0, z - zLo)] = clouds[c] ? TileType.Cloud
                        : z == top ? TileType.Grass : z >= top - 2 && z > bottoms[c] ? TileType.Soil : TileType.Cloud; // cloud underneath, always
                    any = true;
                }
            }
            foreach (var v in vines)
                for (int z = Math.Max(zLo, v.Bottom); z <= Math.Min(zHi, v.Top); z++)
                {
                    tiles[Chunk.Index(v.X - x0, v.Y - y0, z - zLo)] = TileType.Vine;
                    any = true;
                }
            if (any) PlaceLumps(world, cx, cy, cz, tiles, tops, bottoms);
            if (any) chunk.InitTiles(tiles);
        }
    }

    /// <summary>
    /// Ore lumps in the islands of one chunk: lumpy balls of copper, tin or iron (now and then quartz, silver or gold) a few
    /// levels under the grass, some breaking out of the underside. Only island tiles under the top are turned to ore.
    /// </summary>
    private void PlaceLumps(VoxelWorld world, int cx, int cy, int cz, TileType[] tiles, Span<short> tops, Span<short> bottoms)
    {
        int x0 = cx * Chunk.Size, y0 = cy * Chunk.Size, zLo = cz << Chunk.Shift;
        const int r = 4;
        for (int gy = (y0 - r) / LumpCell; gy <= (y0 + Chunk.Size + r) / LumpCell; gy++)
        for (int gx = (x0 - r) / LumpCell; gx <= (x0 + Chunk.Size + r) / LumpCell; gx++)
        {
            if (gx < 0 || gy < 0 || Noise.Hash(gx, gy, 20, _seed) > 0.42f) continue;
            int px = gx * LumpCell + (int)(Noise.Hash(gx, gy, 21, _seed) * LumpCell);
            int py = gy * LumpCell + (int)(Noise.Hash(gx, gy, 22, _seed) * LumpCell);
            int top = TopAt(px, py), bottom = BottomAt(px, py);
            if (top < 0 || top - bottom < 6) continue;
            int pz = top - 3 - (int)(Noise.Hash(gx, gy, 23, _seed) * Math.Min(8, top - bottom - 5));
            float rad = 1.4f + 1.4f * Noise.Hash(gx, gy, 24, _seed);
            float pick = Noise.Hash(gx, gy, 25, _seed) * 9.3f;
            var ore = pick < 3f ? TileType.CopperOre : pick < 5f ? TileType.TinOre : pick < 8f ? TileType.IronOre
                : pick < 8.6f ? TileType.Quartz : pick < 9f ? TileType.SilverOre : TileType.GoldOre;
            int rr = (int)MathF.Ceiling(rad);
            for (int z = Math.Max(zLo, pz - rr); z <= Math.Min(zLo + Chunk.Size - 1, pz + rr); z++)
            for (int y = Math.Max(y0, py - rr); y <= Math.Min(y0 + Chunk.Size - 1, py + rr); y++)
            for (int x = Math.Max(x0, px - rr); x <= Math.Min(x0 + Chunk.Size - 1, px + rr); x++)
            {
                if (x >= world.Width || y >= world.Depth) continue;
                int c = (y - y0) * Chunk.Size + (x - x0);
                if (tops[c] < 0 || z >= tops[c] || z < bottoms[c]) continue;
                float dx = (x - px) / rad, dy = (y - py) / rad, dz = (z - pz) / rad;
                if (dx * dx + dy * dy + dz * dz > 0.75f + 0.5f * Noise.Hash(x, y, z, _seed + 26)) continue;
                tiles[Chunk.Index(x - x0, y - y0, z - zLo)] = ore;
            }
        }
    }
}
