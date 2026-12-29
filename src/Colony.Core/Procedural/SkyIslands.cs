using Colony.Core.World;

namespace Colony.Core.Procedural;

/// <summary>A vine hanging from a sky island's rim to the ground: climbed like a stair from <see cref="Bottom"/> (the cell
/// over the ground) to <see cref="Top"/> (level with the island's walking floor).</summary>
public readonly record struct SkyVine(int X, int Y, int Bottom, int Top);

/// <summary>
/// The sky layer (generator 11): islands of cloud floating high over the land, the sky people's home. Like real clouds they
/// come and go across the sky: a broad, slow "cloudiness" over a grid (<see cref="Spacing"/> tiles a cell) leaves some
/// stretches of sky clear, scatters small islands where it is thin and swells them where it is thick, until neighbours run
/// together into great dense masses with no channel between them. Each island is a frayed oval (always bigger than a site)
/// split from its neighbours by open channels; some neighbours are joined by narrow isthmuses, cloud bridges. Islands that can
/// be walked between (merged or bridged) make a <em>clump</em>, and each clump has just a few vines (<see cref="SkyVine"/>,
/// <see cref="TileType.Vine"/>) hanging from its rim to the land. An island is grass over soil over cloud, its rim cloud to
/// the top (puffed up here and there), domed a little on top and hanging in a lumpy cone below (deeper where the sky is
/// thick), with lumps of ore in it (copper, tin and iron mostly: a start for whoever climbs up) and woods on it
/// (FloraGenerator). Where a mountain rises too close under an island, the island is pierced: the peak stands up through it.
/// <para>A pure function of the recipe (seed, size, the terrain's heights): rebuilt with the world, never saved. Cloud holds
/// itself up (CaveIns), so digging into an island never drops it. Which islands have been visited (<see cref="Found"/>) is
/// the one thing that changes: until a colonist sets foot on one it is drawn as plain cloud (<see cref="Veiled"/>),
/// whatever lives on top of it.</para>
/// </summary>
public sealed partial class SkyIslands
{
    /// <summary>Worlds lower than this have no room for a sky layer (nor narrower than <see cref="MinWidth"/>).</summary>
    public const int MinHeight = 192, MinWidth = 256;
    /// <summary>Levels of open air kept at least between the land and an island's underside.</summary>
    public const int Clearance = 12;
    /// <summary>Open channel between neighbouring islands (tiles, at its narrowest).</summary>
    public const int Channel = 8;
    /// <summary>Cells with less cloudiness than this are clear sky; above <see cref="Dense"/> neighbours merge.</summary>
    private const float Thin = 0.38f, Dense = 0.68f;
    /// <summary>Levels over an unvisited island's top that are hidden with it (whatever was built up there).</summary>
    public const int VeilHeight = 40;

    private readonly WorldGenSettings _s;
    private readonly Terrain _t;
    private readonly int _gw, _gd, _seed;
    private readonly float[] _cx, _cy, _r, _ux, _uy, _aspect, _thick; // centre, radius, long axis, stretch, how deep it hangs
    private readonly float[] _cloudiness;
    private readonly bool[] _exists, _east, _north, _mergeE, _mergeN, _found;
    private readonly float[] _bulgeE, _bulgeN;
    private readonly int[] _clump;
    private readonly List<SkyVine> _vines = new();
    // Each chunk column's islands (16x16 columns): a page of tops, bottoms and ids (-1: no island), worked out the first
    // time asked (null until then; NoIslands where none of its columns has one, most of the map). Map-sized arrays were
    // 96 MB at 4096.
    private readonly short[]?[] _pages;
    private readonly int _pagesX;
    private static readonly short[] NoIslands = [];
    private const int PageCols = Chunk.Size * Chunk.Size;
    // A page: tops, bottoms and ids (PageCols each), then one bit a column for whether it is cloud to the top (the rim).
    private const int PageLength = 3 * PageCols + PageCols / 16;
    private int _veiled;

    /// <summary>Grid cell size: one island at most to a cell.</summary>
    public int Spacing { get; }
    private readonly float _cellX, _cellY; // the cells, fitted to the map (Spacing or a little over or under)
    /// <summary>The level island tops float at, on average (their walking floor is one above).</summary>
    public int Level { get; }
    /// <summary>Cells across and down the grid (island ids run below this; clear cells have no island).</summary>
    public int Count => _gw * _gd;
    /// <summary>The vines hanging from the islands' rims to the land.</summary>
    public IReadOnlyList<SkyVine> Vines => _vines;
    /// <summary>Whether a grid cell holds an island (clear sky otherwise).</summary>
    public bool Exists(int island) => _exists[island];
    /// <summary>The clump an island belongs to (the lowest id of the islands that can be walked to from it).</summary>
    public int ClumpOf(int island) => _clump[island];
    /// <summary>How cloudy a grid cell's sky is (0..1; clear under <see cref="Thin"/>).</summary>
    public float Cloudiness(int island) => _cloudiness[island];
    /// <summary>Whether a colonist has set foot on the island.</summary>
    public bool Found(int island) => _found[island];
    /// <summary>Islands not yet visited (0: nothing is veiled, and the checks cost nothing).</summary>
    public int VeiledCount => _veiled;
    /// <summary>Increments whenever an island is found (for views).</summary>
    public int FoundRevision { get; private set; }
    /// <summary>
    /// Views only (dev mode's "Reveal everything", set through <see cref="VoxelWorld.SetShowAll"/>): every island drawn as it
    /// is, found or not. Changes nothing the sim decides by (<see cref="Found"/>, <see cref="VeiledCount"/>); not saved.
    /// </summary>
    public bool ShowAll { get; internal set; }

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
        _pagesX = (s.Width + Chunk.Size - 1) >> Chunk.Shift;
        _pages = new short[_pagesX * ((s.Depth + Chunk.Size - 1) >> Chunk.Shift)][];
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
        _thick = new float[n];
        _cloudiness = new float[n];
        _exists = new bool[n];
        _found = new bool[n];
        // Cloudiness: broad noise over the grid (a couple of cells across), roughened a little cell by cell.
        float ox = Noise.Hash(0, 0, 50, _seed) * 64f, oy = Noise.Hash(0, 0, 51, _seed) * 64f;
        for (int j = 0; j < _gd; j++)
        for (int i = 0; i < _gw; i++)
        {
            int k = j * _gw + i;
            float broad = Noise.Fbm2D(ox + i * 0.42f, oy + j * 0.42f, _seed + 52, 2);
            float c = Math.Clamp(0.5f + 2.4f * (broad - 0.5f) + 0.4f * (Noise.Hash(i, j, 13, _seed) - 0.5f), 0f, 1f);
            _cloudiness[k] = c;
            _exists[k] = c >= Thin;
            float thick = Math.Clamp((c - Thin) / (1f - Thin), 0f, 1f);
            _cx[k] = (i + 0.22f + 0.56f * Noise.Hash(i, j, 1, _seed)) * _cellX;
            _cy[k] = (j + 0.22f + 0.56f * Noise.Hash(i, j, 2, _seed)) * _cellY;
            // Thin sky: small islands (still bigger than a site); thick: big ones that reach into their neighbours' cells.
            _r[k] = (0.38f + 0.08f * Noise.Hash(i, j, 3, _seed) + 0.36f * thick) * Math.Min(_cellX, _cellY);
            _thick[k] = 0.55f + 0.95f * thick;
            // Each its own shape: stretched up to half again along an axis of its own (and squeezed across it).
            float turn = Noise.Hash(i, j, 11, _seed) * MathF.PI;
            _ux[k] = MathF.Cos(turn);
            _uy[k] = MathF.Sin(turn);
            _aspect[k] = 1f + 0.5f * Noise.Hash(i, j, 12, _seed);
        }
        // Neighbours where the sky is thick run together (no channel); others are bridged by an isthmus now and then.
        _east = new bool[n];
        _north = new bool[n];
        _mergeE = new bool[n];
        _mergeN = new bool[n];
        _bulgeE = new float[n];
        _bulgeN = new float[n];
        _clump = new int[n];
        for (int k = 0; k < n; k++) _clump[k] = k;
        int Find(int k)
        {
            while (_clump[k] != k) k = _clump[k] = _clump[_clump[k]];
            return k;
        }
        void Join(int a, int b)
        {
            a = Find(a);
            b = Find(b);
            if (a != b) _clump[Math.Max(a, b)] = Math.Min(a, b);
        }
        for (int j = 0; j < _gd; j++)
        for (int i = 0; i < _gw; i++)
        {
            int k = j * _gw + i;
            _bulgeE[k] = (Noise.Hash(i, j, 6, _seed) - 0.5f) * 0.36f;
            _bulgeN[k] = (Noise.Hash(i, j, 7, _seed) - 0.5f) * 0.36f;
            if (!_exists[k]) continue;
            for (int e = 0; e < 2; e++)
            {
                bool east = e == 0;
                if (east ? i + 1 >= _gw : j + 1 >= _gd) continue;
                int o = east ? k + 1 : k + _gw;
                if (!_exists[o]) continue;
                float lo = Math.Min(_cloudiness[k], _cloudiness[o]);
                bool merge = lo >= Dense && Noise.Hash(i, j, east ? 14 : 15, _seed) < 0.85f;
                bool bridge = !merge && Noise.Hash(i, j, east ? 4 : 5, _seed) < 0.3f + 0.4f * lo;
                if (merge) { if (east) _mergeE[k] = true; else _mergeN[k] = true; }
                if (bridge) { if (east) _east[k] = true; else _north[k] = true; }
                if (merge || bridge) Join(k, o);
            }
        }
        for (int k = 0; k < n; k++) _clump[k] = Find(k);
        for (int k = 0; k < n; k++) if (_exists[k]) _veiled++;
        PlaceVines();
        if (s.Shape.Generator >= 13) PlaceKeeps(); // generator 13: the ruined keeps of the old lords of the air
    }

    /// <summary>Whether two neighbouring islands run together into one mass.</summary>
    private bool Merged(int a, int b)
    {
        if (a > b) (a, b) = (b, a);
        return b == a + 1 && a % _gw + 1 < _gw ? _mergeE[a] : b == a + _gw && _mergeN[a];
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
        // Clear sky all round (no island in this cell or beside it): nothing to weigh, no noise to work out.
        bool near = false;
        for (int j = Math.Max(0, gy - 1); j <= Math.Min(_gd - 1, gy + 1) && !near; j++)
        for (int i = Math.Max(0, gx - 1); i <= Math.Min(_gw - 1, gx + 1) && !near; i++)
            near = _exists[j * _gw + i];
        if (!near) return false;
        // The channels between islands follow a warped split, not straight lines: each column is weighed from a point pushed
        // up to a couple of dozen tiles off it by broad noise.
        float wx = x + 0.5f + 48f * (Noise.Fbm2D(x / 70f, y / 70f, _seed + 31, 2) - 0.5f);
        float wy = y + 0.5f + 48f * (Noise.Fbm2D(x / 70f, y / 70f, _seed + 37, 2) - 0.5f);
        float d1 = float.MaxValue, d2 = float.MaxValue;
        int best = -1, second = -1;
        for (int j = gy - 1; j <= gy + 1; j++)
        for (int i = gx - 1; i <= gx + 1; i++)
        {
            if (i < 0 || j < 0 || i >= _gw || j >= _gd) continue;
            int k = j * _gw + i;
            if (!_exists[k]) continue;
            float dx = wx - _cx[k], dy = wy - _cy[k];
            float d = MathF.Sqrt(dx * dx + dy * dy);
            if (d < d1) { d2 = d1; second = best; d1 = d; best = k; }
            else if (d < d2) { d2 = d; second = k; }
        }
        if (best < 0) return false;
        float rough = Noise.Fbm2D(x / 90f, y / 90f, _seed + 11, 3);
        int lift = (int)MathF.Round(5f * (rough - 0.5f));
        // Its coast: a stretched oval, frayed by broad bays and capes and finer ragged noise.
        float fray = 1f + 0.6f * (Noise.Fbm2D(x / 55f, y / 55f, _seed + 13, 3) - 0.5f) + 0.25f * (Noise.Fbm2D(x / 16f, y / 16f, _seed + 15, 2) - 0.5f);
        bool merged = second >= 0 && Merged(best, second);
        int owner = -1;
        float de = 0, edge = 0;
        if (Oval(best, x, y, fray, out de, out edge) && (merged || d2 - d1 > Channel + 10f * Noise.Fbm2D(x / 30f, y / 30f, _seed + 41, 2)))
            owner = best;
        else if (merged && Oval(second, x, y, fray, out de, out edge)) owner = second; // one mass with its neighbour
        if (owner >= 0)
        {
            float f = 1f - de / edge;
            top = Level + lift + (int)MathF.Round(2f * f);
            float lumpy = 0.7f + 0.6f * Noise.Fbm2D(x / 14f, y / 14f, _seed + 17, 2);
            bottom = top - 2 - (int)(24f * _thick[owner] * MathF.Pow(f, 0.6f) * lumpy);
            island = owner;
            float rim = 2f + 4f * Noise.Fbm2D(x / 9f, y / 9f, _seed + 23, 2);
            // The rim: near the coast, but not where this island runs into a merged neighbour's.
            bool coast = (edge - de) * _r[owner] / MathF.Max(1f, edge) < rim;
            if (coast && merged)
            {
                int other = owner == best ? second : best;
                if (Oval(other, x, y, fray, out float de2, out float edge2) && (edge2 - de2) * _r[other] / MathF.Max(1f, edge2) >= rim) coast = false;
            }
            if (coast)
            {
                cloud = true;
                if (Noise.Value2D(x / 3.5f, y / 3.5f, _seed + 29) > 0.62f) top++; // a puff
            }
        }
        else if (Isthmus(x, y, gx, gy, out island, out float depth, out bool bank))
        {
            top = Level + lift;
            bottom = top - 2;
            cloud = true;
            if (bank) // a broad bank of the two islands run together: grass on it, cloud at its sides
            {
                float lumpy = 0.7f + 0.6f * Noise.Fbm2D(x / 14f, y / 14f, _seed + 17, 2);
                bottom -= (int)(16f * _thick[island] * MathF.Pow(depth, 0.6f) * lumpy);
                cloud = depth < 0.25f;
            }
        }
        else return false;
        // Pierced where the land rises too close under it.
        int ground = _t.SurfaceAt(x, y) + _t.Water[y * _s.Width + x];
        if (bottom <= ground + Clearance) { top = bottom = island = -1; cloud = false; return false; }
        // A ruined keep's ground: levelled to its floor, all grass (no rim), its cloud deep enough under it; the levelling
        // eases back into the island's own lie over a ragged few tiles round it (a square of steps would give it away
        // through the veil).
        if (_keeps.Count > 0 && KeepNear(x, y, out float ease) is { } keep)
        {
            top = (int)MathF.Round(keep.Floor + (top - keep.Floor) * ease);
            bottom = Math.Min(bottom, top - 3);
            cloud = false;
        }
        return true;
    }

    /// <summary>Whether a column lies inside an island's frayed oval: <paramref name="de"/> its stretched distance from the
    /// centre, <paramref name="edge"/> the coast's that way.</summary>
    private bool Oval(int k, int x, int y, float fray, out float de, out float edge)
    {
        edge = _r[k] * fray;
        float ox = x + 0.5f - _cx[k], oy = y + 0.5f - _cy[k];
        float along = (ox * _ux[k] + oy * _uy[k]) / _aspect[k], across = (oy * _ux[k] - ox * _uy[k]) * _aspect[k];
        de = MathF.Sqrt(along * along + across * across);
        return de < edge;
    }

    /// <summary>The top of the island over a column, or -1 where there is none (as generated: digging doesn't change it).</summary>
    public int TopAt(int x, int y)
    {
        if ((uint)x >= (uint)_s.Width || (uint)y >= (uint)_s.Depth) return -1;
        var p = Page(x, y);
        return p.Length == 0 ? -1 : p[Col(x, y)];
    }

    /// <summary>The lowest island tile in a column, or <see cref="int.MaxValue"/> where there is no island.</summary>
    public int BottomAt(int x, int y)
    {
        if ((uint)x >= (uint)_s.Width || (uint)y >= (uint)_s.Depth) return int.MaxValue;
        var p = Page(x, y);
        return p.Length == 0 || p[Col(x, y)] < 0 ? int.MaxValue : p[PageCols + Col(x, y)];
    }

    /// <summary>The island over a column, or -1.</summary>
    public int IslandAt(int x, int y)
    {
        if ((uint)x >= (uint)_s.Width || (uint)y >= (uint)_s.Depth) return -1;
        var p = Page(x, y);
        return p.Length == 0 ? -1 : p[2 * PageCols + Col(x, y)];
    }

    /// <summary>Whether a column's island has not been visited yet: drawn as plain cloud.</summary>
    public bool Veiled(int x, int y) => _veiled > 0 && !ShowAll && IslandAt(x, y) is var k and >= 0 && !_found[k];

    /// <summary>Whether a cell is hidden in an unvisited island's cloud: the island itself, and whatever stands on it up to
    /// <see cref="VeilHeight"/> levels over its top.</summary>
    public bool Hides(int x, int y, int z)
    {
        if (_veiled == 0 || ShowAll || IslandAt(x, y) is not (var k and >= 0) || _found[k]) return false;
        var p = Page(x, y);
        int c = Col(x, y);
        return z >= p[PageCols + c] && z <= p[c] + VeilHeight;
    }

    /// <summary>
    /// Works out every column's island now (on a few worker threads; call it off the main thread) instead of on first look.
    /// The far view samples fresh columns at every level of detail, and working them out as it went tripled its main-thread
    /// cost where the sky is thick. Pure and idempotent, so readers meanwhile are fine (a column worked out twice comes out
    /// the same); views only, the sim never needs it.
    /// </summary>
    public void Precompute(int threads)
    {
        int pagesY = _pages.Length / _pagesX;
        System.Threading.Tasks.Parallel.For(0, pagesY, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, threads) }, py =>
        {
            for (int px = 0; px < _pagesX; px++) Page(px << Chunk.Shift, py << Chunk.Shift);
        });
    }

    private static int Col(int x, int y) => ((y & Chunk.Mask) << Chunk.Shift) | (x & Chunk.Mask);

    /// <summary>The page of a column's chunk column (see <see cref="_pages"/>), worked out on first look. A race between
    /// threads only ever makes the same page (<see cref="Column(int, int, out int, out int, out int)"/> is pure); the first
    /// one published stays.</summary>
    private short[] Page(int x, int y)
    {
        int pi = (y >> Chunk.Shift) * _pagesX + (x >> Chunk.Shift);
        var page = Volatile.Read(ref _pages[pi]);
        if (page != null) return page;
        int x0 = x & ~Chunk.Mask, y0 = y & ~Chunk.Mask;
        page = new short[PageLength];
        bool any = false;
        for (int c = 0; c < PageCols; c++)
        {
            int cx = x0 + (c & Chunk.Mask), cy = y0 + (c >> Chunk.Shift);
            int t = -1, b = -1, id = -1;
            bool cloud = false;
            bool has = cx < _s.Width && cy < _s.Depth && Column(cx, cy, out t, out b, out id, out cloud);
            page[c] = (short)(has ? t : -1);
            page[PageCols + c] = (short)(has ? b : -1);
            page[2 * PageCols + c] = (short)(has ? id : -1);
            if (has && cloud) page[3 * PageCols + (c >> 4)] |= (short)(1 << (c & 15));
            any |= has;
        }
        return Interlocked.CompareExchange(ref _pages[pi], any ? page : NoIslands, null) ?? (any ? page : NoIslands);
    }

    /// <summary>Lets go of a chunk column's page (far from everyone: see <see cref="VoxelWorld.Evict"/>); worked out again, the
    /// same, when next looked at (<see cref="Page"/>). Pages of columns without islands cost nothing and stay.</summary>
    internal void DropPage(int cx, int cy)
    {
        int pi = cy * _pagesX + cx;
        var page = Volatile.Read(ref _pages[pi]);
        if (page != null && page != NoIslands) Interlocked.CompareExchange(ref _pages[pi], null, page);
    }

    /// <summary>Marks an island visited (see <see cref="VoxelWorld.FindIsland"/>, which tells the views). False if it was.</summary>
    internal bool MarkFound(int island)
    {
        if ((uint)island >= (uint)Count || !_exists[island] || _found[island]) return false;
        _found[island] = true;
        _veiled--;
        FoundRevision++;
        return true;
    }

    /// <summary>The chunk columns an island (and what is drawn over it) can reach: (x0, y0, x1, y1) in chunks, inclusive.</summary>
    public (int X0, int Y0, int X1, int Y1) ChunkBounds(int island)
    {
        float reach = _r[island] * _aspect[island] * 1.5f + 30f;
        int x0 = Math.Max(0, (int)(_cx[island] - reach)) >> Chunk.Shift, x1 = Math.Min(_s.Width - 1, (int)(_cx[island] + reach)) >> Chunk.Shift;
        int y0 = Math.Max(0, (int)(_cy[island] - reach)) >> Chunk.Shift, y1 = Math.Min(_s.Depth - 1, (int)(_cy[island] + reach)) >> Chunk.Shift;
        return (x0, y0, x1, y1);
    }

    /// <summary>The visited islands, for snapshots.</summary>
    internal IEnumerable<int> FoundIslands()
    {
        for (int k = 0; k < Count; k++) if (_found[k]) yield return k;
    }

    /// <summary>An isthmus over a column: a narrow strip on a gentle arc between two joined islands' centres (a broad
    /// <paramref name="bank"/> between merged ones); <paramref name="depth"/> is 1 on its middle line, 0 at its sides.</summary>
    private bool Isthmus(int x, int y, int gx, int gy, out int island, out float depth, out bool bank)
    {
        island = -1;
        depth = 0;
        bank = false;
        float px = x + 0.5f, py = y + 0.5f;
        float noise = Noise.Fbm2D(x / 20f, y / 20f, _seed + 19, 2);
        for (int j = gy - 1; j <= gy + 1; j++)
        for (int i = gx - 1; i <= gx + 1; i++)
        {
            if (i < 0 || j < 0 || i >= _gw || j >= _gd) continue;
            int k = j * _gw + i;
            for (int e = 0; e < 2; e++)
            {
                bool east = e == 0;
                bool merged = east ? _mergeE[k] : _mergeN[k];
                if (!merged && (east ? !_east[k] : !_north[k])) continue;
                int o = east ? k + 1 : k + _gw;
                // A bridge is a few tiles wide; a bank, where two islands run together, half an island across.
                float width = merged ? (0.35f + 0.3f * noise) * Math.Min(_r[k], _r[o]) : 1.6f + 1.4f * noise;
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
                    depth = 1f - MathF.Sqrt(dx * dx + dy * dy) / width;
                    bank = merged;
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// A few vines to each clump: two for a lone island, up to four for a big clump, spread over its islands and round their
    /// rims (no two within a few dozen tiles). Each hangs from the first open column past the rim (walking out from an
    /// island's centre) down to dry land at least eight levels below.
    /// </summary>
    private void PlaceVines()
    {
        for (int root = 0; root < Count; root++)
        {
            if (!_exists[root] || _clump[root] != root) continue;
            var members = new List<int>();
            for (int k = root; k < Count; k++) if (_exists[k] && _clump[k] == root) members.Add(k);
            int want = Math.Clamp(1 + (members.Count + 1) / 2, 2, 4);
            int placed = 0, first = _vines.Count;
            for (int attempt = 0; attempt < want * 6 && placed < want; attempt++)
            {
                int k = members[(int)(Noise.Hash(root, attempt, 9, _seed) * members.Count) % members.Count];
                float a = Noise.Hash(root, attempt, 10, _seed) * MathF.Tau;
                if (Hang(k, MathF.Cos(a), MathF.Sin(a)) is not { } vine) continue;
                bool near = false;
                for (int v = first; v < _vines.Count && !near; v++)
                    near = Math.Abs(_vines[v].X - vine.X) + Math.Abs(_vines[v].Y - vine.Y) < 40;
                if (near) continue;
                _vines.Add(vine);
                _vineClumps.Add(root);
                placed++;
            }
        }
    }

    /// <summary>A vine off island <paramref name="k"/>'s rim, walking out from its centre along (dx, dy), or null where none
    /// can hang that way (the centre pierced, the rim over water or too near the land).</summary>
    private SkyVine? Hang(int k, float dx, float dy)
    {
        int rimTop = -1;
        for (float d = 0; d < Spacing * 1.5f; d += 0.7f)
        {
            int x = (int)(_cx[k] + dx * d), y = (int)(_cy[k] + dy * d);
            if (x < 6 || y < 6 || x >= _s.Width - 6 || y >= _s.Depth - 6) return null;
            if (Column(x, y, out int top, out _, out int owner) && _clump[owner] == _clump[k]) { rimTop = top; continue; }
            if (rimTop < 0) return null; // the centre itself is open (pierced): no rim this way
            int i = y * _s.Width + x;
            int ground = _t.SurfaceAt(x, y);
            // An open column beside the rim (no island over it at all) over dry land well below.
            int beside = Beside(x, y, _clump[k]);
            if (beside >= 0 && TopAt(x, y) < 0 && _t.Kind[i] == SurfaceKind.Land && _t.Water[i] == 0 && beside - ground >= 8)
                return new SkyVine(x, y, ground + 1, beside + 1);
            return null;
        }
        return null;
    }

    /// <summary>The top of a column of the clump orthogonally beside one (the highest, if several), or -1: a vine there tops
    /// out level with that island's floor.</summary>
    private int Beside(int x, int y, int clump)
    {
        int best = -1;
        ReadOnlySpan<(int, int)> sides = [(1, 0), (-1, 0), (0, 1), (0, -1)];
        foreach (var (sx, sy) in sides)
            if (Column(x + sx, y + sy, out int t, out _, out int owner) && _clump[owner] == clump) best = Math.Max(best, t);
        return best;
    }

    // ---- Writing the voxels -------------------------------------------------------------------------------------------

    /// <summary>Cell size of the grid ore lumps are scattered over (at most one lump per cell).</summary>
    private const int LumpCell = 11;

    /// <summary>
    /// Writes the islands, their ore and the vines into one chunk column (world generation: columns run in parallel, each
    /// writes only its own tiles). Grass on top, two levels of soil under it, cloud below.
    /// </summary>
    internal void Fill(IGenWorld world, int cx, int cy, int cz0, int cz1)
    {
        int x0 = cx * Chunk.Size, y0 = cy * Chunk.Size;
        int x1 = Math.Min(x0 + Chunk.Size, world.Width), y1 = Math.Min(y0 + Chunk.Size, world.Depth);
        const int n = Chunk.Size * Chunk.Size;
        Span<short> tops = stackalloc short[n], bottoms = stackalloc short[n];
        Span<bool> clouds = stackalloc bool[n];
        int lo = int.MaxValue, hi = -1;
        // The chunk column's islands, worked out once for all its chunks (its page): an evicted chunk is made again on its
        // own, and working out the whole column's islands for each of its dozen chunks made saving a big map take minutes.
        var page = Page(x0, y0);
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
        {
            int c = (y - y0) * Chunk.Size + (x - x0);
            if (page.Length > 0 && page[c] >= 0)
            {
                tops[c] = (short)Math.Min((int)page[c], world.Height - 2);
                bottoms[c] = (short)Math.Max((int)page[PageCols + c], 1);
                clouds[c] = (page[3 * PageCols + (c >> 4)] >> (c & 15) & 1) != 0;
                lo = Math.Min(lo, bottoms[c]);
                hi = Math.Max(hi, tops[c]);
            }
            else
            {
                tops[c] = bottoms[c] = -1;
                clouds[c] = false;
            }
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
        // Ruined keeps standing in this chunk column.
        List<SkyKeep>? keeps = null;
        foreach (var k in _keeps)
            if (k.BX0 < x1 && k.BX1 >= x0 && k.BY0 < y1 && k.BY1 >= y0)
            {
                (keeps ??= new()).Add(k);
                hi = Math.Max(hi, Math.Min(world.Height - 1, k.Floor + SkyKeep.Tallest));
            }
        if (hi < 0) return;

        var tiles = new TileType[Chunk.Volume];
        for (int cz = Math.Max(cz0, lo >> Chunk.Shift); cz <= Math.Min(cz1, hi >> Chunk.Shift); cz++)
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
            if (keeps != null)
                foreach (var k in keeps)
                    for (int y = Math.Max(y0, k.BY0); y <= Math.Min(y1 - 1, k.BY1); y++)
                    for (int x = Math.Max(x0, k.BX0); x <= Math.Min(x1 - 1, k.BX1); x++)
                    for (int z = Math.Max(zLo, k.Floor); z <= Math.Min(zHi, Math.Min(world.Height - 1, k.Floor + SkyKeep.Tallest)); z++)
                        if (k.Tile(x, y, z - k.Floor) is { } t)
                        {
                            tiles[Chunk.Index(x - x0, y - y0, z - zLo)] = t;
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
    private void PlaceLumps(IGenWorld world, int cx, int cy, int cz, TileType[] tiles, Span<short> tops, Span<short> bottoms)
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
