using Colony.Core.Meshing;

namespace Colony.Core.World;

/// <summary>
/// The fog of war as one colony's player sees it (views only; the sim never reads it): land the colony has not explored
/// (<see cref="Exploration"/>) is drawn as a board of <see cref="TileInfo.Fog"/>, one flat step per cell of 16x16
/// columns at about the height of the land under it, with nothing on it. The views draw giant symbols on the board, as if
/// the ASCII of the furthest zoom stayed where it was as the camera came in: next to explored land each symbol says what
/// the ground there is (grass, sea, woods, mountain: <see cref="Paint"/>), further out only a plain pattern.
/// </summary>
public sealed class FogOfWar
{
    public const int Shift = Exploration.Shift, Cell = Exploration.Cell;
    /// <summary>Columns per painted block (the giant symbols are a power of two of at least this many tiles).</summary>
    public const int BlockShift = 3, Block = 1 << BlockShift;
    /// <summary>Cells past the explored edge (counted as king's moves) whose blocks still name their ground; one more ring
    /// names about half of them, so the edge of what is known is ragged.</summary>
    public const int Band = 2;
    /// <summary><see cref="Paint"/>'s codes: explored, fog with no hint; a hint is <see cref="Hint"/> + the tile shown.</summary>
    public const byte Clear = 0, Unknown = 1, Hint = 64;

    private readonly ColonySim _sim;
    private readonly Exploration _ex;
    private readonly int _cx, _cy;
    private readonly short[] _top;
    private readonly byte[] _rep;   // per block: 0 not read yet, else the tile shown + 1
    private readonly byte[]? _trees; // per block: trees standing (filled a flora region at a time)
    private readonly bool[]? _treesDone;
    private int[] _dist = [];

    public int Faction { get; }
    public int BlocksX { get; }
    public int BlocksY { get; }

    public FogOfWar(ColonySim sim, int faction)
    {
        _sim = sim;
        _ex = sim.Exploration;
        Faction = faction;
        var world = sim.World;
        _cx = (world.Width + Cell - 1) >> Shift;
        _cy = (world.Depth + Cell - 1) >> Shift;
        BlocksX = (world.Width + Block - 1) >> BlockShift;
        BlocksY = (world.Depth + Block - 1) >> BlockShift;
        _rep = new byte[BlocksX * BlocksY];
        if (sim.Flora is { } flora)
        {
            _trees = new byte[_rep.Length];
            _treesDone = new bool[flora.RegionsX * flora.RegionsY];
        }
        _top = new short[_cx * _cy];
        world.EnsureColumnTops();
        int sea = sim.Terrain?.SeaLevel ?? 0;
        var terrain = sim.Terrain is { } tr && tr.Width == world.Width ? tr : null;
        System.Threading.Tasks.Parallel.For(0, _cy, cy =>
        {
            for (int cx = 0; cx < _cx; cx++) _top[cy * _cx + cx] = (short)ReadTop(world, terrain, cx, cy, sea);
        });
    }

    /// <summary>Levels between the board's steps over land: its edges read as a map's contour lines.</summary>
    public const int Contour = 4;

    /// <summary>The board's top in a cell: the highest of 3x3 read columns' ground (the land under sky islands, the sea's
    /// surface where the sea is higher), raised over land to the next <see cref="Contour"/> above the sea. The ground as
    /// generated (<see cref="Procedural.Terrain.Surface"/>) where the world has its terrain: the board is only drawn, at
    /// about the land's height, and reading the tiles of every column brought back every chunk eviction had let go of (a
    /// million at 12288, as the world opened). Hand-built worlds read their tiles.</summary>
    private static int ReadTop(VoxelWorld world, Procedural.Terrain? terrain, int cx, int cy, int sea)
    {
        int top = sea > 0 ? sea - 1 : 0;
        var sky = world.Sky;
        for (int s = 0; s < 9; s++)
        {
            int x = (cx << Shift) + 2 + s % 3 * 6, y = (cy << Shift) + 2 + s / 3 * 6;
            if (x >= world.Width || y >= world.Depth) continue;
            if (terrain != null)
            {
                int g = terrain.Surface[y * world.Width + x];
                if (g > top) top = g;
                continue;
            }
            int z = FarMesher.ColumnTop(world, x, y, out _);
            if (sky != null && z >= 0)
            {
                int bottom = sky.BottomAt(x, y);
                if (bottom != int.MaxValue && z >= bottom) z = FarMesher.ColumnTopBelow(world, x, y, bottom - 1, out _);
            }
            if (z > top) top = z;
        }
        int floor = sea > 0 ? sea - 1 : 0;
        if (top > floor) top = floor + (top - floor + Contour - 1) / Contour * Contour;
        return Math.Min(top, world.Height - 1);
    }

    /// <summary>Changes as the colony explores, at most once a <see cref="Paint"/> (views that skip what the fog hides redraw on
    /// it, a few times a second at most).</summary>
    public int Revision { get; private set; }

    /// <summary>Whether a column lies in the fog (its cell unexplored by the colony).</summary>
    public bool Hides(int x, int y) => !_ex.Seen(Faction, x >> Shift, y >> Shift);

    /// <summary>The highest level the board fills in a column's cell (it is solid fog up to there, open air above).</summary>
    public int BoardTop(int x, int y)
    {
        int cx = Math.Clamp(x >> Shift, 0, _cx - 1), cy = Math.Clamp(y >> Shift, 0, _cy - 1);
        return _top[cy * _cx + cx];
    }

    /// <summary>
    /// One code per block of <see cref="Block"/> x <see cref="Block"/> columns into <paramref name="dest"/>
    /// (<see cref="BlocksX"/> to a row): <see cref="Clear"/> where explored, <see cref="Hint"/> + the tile its ground shows
    /// in the band just past the explored edge, <see cref="Unknown"/> beyond. Reads the live world and water (main thread).
    /// </summary>
    public void Paint(byte[] dest)
    {
        Revision = _ex.Count(Faction) * 17 + Faction;
        int n = _cx * _cy;
        if (_dist.Length != n) _dist = new int[n];
        var d = _dist;
        const int Far = 1 << 20;
        for (int cy = 0; cy < _cy; cy++)
        for (int cx = 0; cx < _cx; cx++)
            d[cy * _cx + cx] = _ex.Seen(Faction, cx, cy) ? 0 : Far;
        // King's-move distance to the nearest explored cell: a pass each way.
        for (int cy = 0; cy < _cy; cy++)
        for (int cx = 0; cx < _cx; cx++)
        {
            int i = cy * _cx + cx, v = d[i];
            if (cx > 0) v = Math.Min(v, d[i - 1] + 1);
            if (cy > 0)
            {
                v = Math.Min(v, d[i - _cx] + 1);
                if (cx > 0) v = Math.Min(v, d[i - _cx - 1] + 1);
                if (cx < _cx - 1) v = Math.Min(v, d[i - _cx + 1] + 1);
            }
            d[i] = v;
        }
        for (int cy = _cy - 1; cy >= 0; cy--)
        for (int cx = _cx - 1; cx >= 0; cx--)
        {
            int i = cy * _cx + cx, v = d[i];
            if (cx < _cx - 1) v = Math.Min(v, d[i + 1] + 1);
            if (cy < _cy - 1)
            {
                v = Math.Min(v, d[i + _cx] + 1);
                if (cx < _cx - 1) v = Math.Min(v, d[i + _cx + 1] + 1);
                if (cx > 0) v = Math.Min(v, d[i + _cx - 1] + 1);
            }
            d[i] = v;
        }
        const int per = Cell / Block;
        for (int by = 0; by < BlocksY; by++)
        for (int bx = 0; bx < BlocksX; bx++)
        {
            int dist = d[(by / per) * _cx + bx / per];
            int i = by * BlocksX + bx;
            if (dist == 0) { dest[i] = Clear; continue; }
            bool hint = dist <= Band || (dist == Band + 1 && (Hash(bx, by) & 1) == 0);
            dest[i] = hint ? (byte)(Hint + Rep(bx, by)) : Unknown;
        }
    }

    /// <summary>Most texels a side of <see cref="Chart"/> has (its tiles per texel grow on big maps to keep under it).</summary>
    public const int ChartMax = 2048;

    /// <summary>
    /// The land's shape as the loading screen's chart showed it, for the fog's map everywhere (not only past the explored
    /// edge): coasts, the sea, rivers and lakes, and nothing of what grows or stands there. Two bytes per texel of
    /// <paramref name="step"/> x <paramref name="step"/> columns, <c>width</c> to a row: how much of it is sea, and how much
    /// fresh water (a river bed counts four times over: a river is a thin thing). From the generated terrain; null for a
    /// hand-built world.
    /// </summary>
    public static (byte[] Data, int Width, int Height, int Step)? Chart(Procedural.Terrain? terrain)
    {
        if (terrain == null) return null;
        int w = terrain.Width, d = terrain.Depth, span = Math.Max(w, d), step = 4;
        while ((span + step - 1) / step > ChartMax) step <<= 1;
        int cw = (w + step - 1) / step, ch = (d + step - 1) / step;
        var data = new byte[cw * ch * 2];
        var kind = terrain.Kind;
        System.Threading.Tasks.Parallel.For(0, ch, ty =>
        {
            for (int tx = 0; tx < cw; tx++)
            {
                int sea = 0, fresh = 0, n = 0;
                for (int y = ty * step; y < Math.Min(d, ty * step + step); y++)
                for (int x = tx * step; x < Math.Min(w, tx * step + step); x++)
                {
                    int i = y * w + x;
                    n++;
                    if (terrain.IsSea(i)) sea++;
                    else if (kind[i] == Procedural.SurfaceKind.RiverBed) fresh += 4;
                    else if (kind[i] == Procedural.SurfaceKind.LakeBed) fresh++;
                }
                int o = (ty * cw + tx) * 2;
                data[o] = (byte)(sea * 255 / Math.Max(1, n));
                data[o + 1] = (byte)Math.Min(255, fresh * 255 / Math.Max(1, n));
            }
        });
        return (data, cw, ch, step);
    }

    private static uint Hash(int x, int y)
    {
        uint h = (uint)x * 73856093u ^ (uint)y * 19349663u;
        h ^= h >> 13; h *= 1274126177u; h ^= h >> 16;
        return h;
    }

    /// <summary>The tile a block's ground shows from afar: standing water, woodland, or the commonest top of four columns.</summary>
    public int Rep(int bx, int by)
    {
        int i = by * BlocksX + bx;
        if (_rep[i] != 0) return _rep[i] - 1;
        var world = _sim.World;
        var sky = world.Sky;
        Span<TileType> kinds = stackalloc TileType[4];
        Span<int> counts = stackalloc int[4];
        int distinct = 0, wet = 0;
        for (int s = 0; s < 4; s++)
        {
            int x = (bx << BlockShift) + 2 + (s & 1) * 4, y = (by << BlockShift) + 2 + (s >> 1) * 4;
            if (x >= world.Width || y >= world.Depth) continue;
            int z = FarMesher.ColumnTop(world, x, y, out var t);
            if (sky != null && z >= 0)
            {
                int bottom = sky.BottomAt(x, y);
                if (bottom != int.MaxValue && z >= bottom) z = FarMesher.ColumnTopBelow(world, x, y, bottom - 1, out t);
            }
            if (z < 0) continue;
            if (z + 1 < world.Height && _sim.Water.SurfaceAt(x, y, z + 1) is { } sf && sf > z + 1.1f) wet++;
            var look = world.LookAt(x, y, z, t);
            int k = 0;
            while (k < distinct && kinds[k] != look) k++;
            if (k == distinct) { kinds[k] = look; counts[k] = 0; distinct++; }
            counts[k]++;
        }
        TileType rep = TileType.Air;
        if (wet >= 2) rep = FarMesher.Water;
        else if (Trees(bx, by) >= 3) rep = FarMesher.Forest;
        else if (distinct > 0)
        {
            int best = 0;
            for (int k = 1; k < distinct; k++) if (counts[k] > counts[best]) best = k;
            rep = kinds[best];
        }
        if (rep == TileType.Air) rep = TileType.Stone;
        _rep[i] = (byte)((int)rep + 1);
        return (int)rep;
    }

    private int Trees(int bx, int by)
    {
        if (_trees == null || _sim.Flora is not { } flora) return 0;
        int rx = (bx << BlockShift) >> Nature.Flora.RegionShift, ry = (by << BlockShift) >> Nature.Flora.RegionShift;
        int ri = ry * flora.RegionsX + rx;
        if (!_treesDone![ri])
        {
            _treesDone[ri] = true;
            var sky = _sim.World.Sky;
            foreach (var p in flora.InRegion(rx, ry))
            {
                if (!Nature.PlantInfo.IsTree(p.Kind)) continue;
                int x = p.Position.X, y = p.Position.Y;
                if (sky != null && p.Position.Z > sky.BottomAt(x, y)) continue; // on an island: not the land's woods
                int b = (y >> BlockShift) * BlocksX + (x >> BlockShift);
                if (_trees[b] < 255) _trees[b]++;
            }
        }
        return _trees[by * BlocksX + bx];
    }
}
