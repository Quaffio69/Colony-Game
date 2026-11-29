namespace Colony.Core.Procedural;

/// <summary>
/// Generator 4's water: derived from the final fine heightmap, never painted onto it.
/// <para>The earlier generators worked drainage out on a coarse grid, then stamped lake levels and river lines onto the
/// fine ground and patched every mismatch (dug banks, levees, lakes spread a fixed reach): the patches were the dams and
/// dykes round valleys. Here, as in hydrology DEM practice (Barnes et al. 2014, Priority-Flood; Lindsay 2016, hybrid
/// breach/fill) and terrain generation from drainage (Génevaux et al. 2013):</para>
/// <list type="number">
/// <item>One Priority-Flood over the fine heights (sixteenths of a level, a bucket queue, FIFO within a bucket so flats
/// drain towards their outlet) from the map edge, the sea's level its floor there. It gives every tile the level water
/// would fill it to (its spill, <c>F</c>), the neighbour it drains to (the one that reached it first), and an order
/// from the outlets upstream.</item>
/// <item>Where the spill stands above the ground there is a depression. Connected to the edge at sea level it is sea;
/// big and deep enough (and not in a desert) it is a lake at its spill level; otherwise it is filled to that level
/// (dry flats). A lake's rim is by construction at or above its surface: nothing holds it but the ground.</item>
/// <item>Rain-weighted flow accumulation down that order. Rivers are where it passes <see cref="RiverAt"/>; a river
/// tile's water stands at the level of the tile it drains to, so it never rises downstream and every land tile beside
/// it is at least that high (each of them drains no lower than the river's own way out). Big rivers widen where the
/// same holds.</item>
/// </list>
/// No bank shaping follows: there is nothing to patch.
/// </summary>
public sealed partial class Terrain
{
    /// <summary>Smallest depression (tiles) that holds a lake; smaller ones are filled to flats.</summary>
    public const int LakeMinArea = 64;
    /// <summary>Shallowest depression (levels) that holds a lake.</summary>
    public const int LakeMinLevels = 2;
    /// <summary>Rain index below which depressions dry out to flats (playas) instead of holding lakes.</summary>
    public const float LakeMinRain = 0.22f;
    /// <summary>Most a gorge cut through a lake's rim may rise per tile out from its floor (levels).</summary>
    public const float BreachSlope = 1.5f;
    /// <summary>Hollows no deeper than this (levels) that hold no lake are breached to their floor, not filled flat.</summary>
    public const int ShallowHollow = 3;
    /// <summary>Most tiles one breach search may visit.</summary>
    public const int BreachBudget = 400_000;
    /// <summary>Sub-level steps of the flood (heights in sixteenths of a level: flow follows the fine relief).</summary>
    private const int Sub = 16;

    private static Terrain GenerateFromFineHydrology(Terrain t, WorldGenSettings s, Landform lf, WorldGenProgress? progress)
    {
        int w = t.Width, d = t.Depth, n = w * d, top = s.Height - 2;
        var lap = System.Diagnostics.Stopwatch.StartNew();
        var times = new System.Text.StringBuilder();
        void Lap(string what) { times.Append($"{what} {lap.ElapsedMilliseconds}, "); lap.Restart(); }

        // 1. Fine heights, in sixteenths of a level.
        var q = new ushort[n];
        int rowsDone = 0;
        Parallel.For(0, d, y =>
        {
            for (int x = 0; x < w; x++)
            {
                float h = Math.Clamp(lf.FineHeight(x, y), 1f, top);
                q[y * w + x] = (ushort)(h * Sub);
            }
            int done = Interlocked.Increment(ref rowsDone);
            if ((done & 63) == 0) progress?.Within((float)done / d);
        });
        Lap("heights");

        // 2. Priority-Flood from the map edge; then outlets breached (most of each lake's depth cut from its outlet, the
        // cut widened into a valley, lowering only) and flooded again.
        progress?.Step("Filling oceans", "Water finds the lowest way out of every hollow", 0.38f, 0.44f);
        int seaQ = t.SeaLevel * Sub;
        var f = new ushort[n];
        var rcv = new byte[n];
        var order = new int[n];
        var seen = new bool[n];
        var buckets = new List<int>?[(s.Height + 2) * Sub];
        void Flood()
        {
            Array.Fill(rcv, NoFlow);
            Array.Clear(seen);
            void Seed(int i)
            {
                if (seen[i]) return;
                seen[i] = true;
                f[i] = (ushort)Math.Max(q[i], seaQ);
                (buckets[f[i]] ??= new List<int>()).Add(i);
            }
            for (int x = 0; x < w; x++) { Seed(x); Seed((d - 1) * w + x); }
            for (int y = 0; y < d; y++) { Seed(y * w); Seed(y * w + w - 1); }
            int write = 0, read = 0;
            for (int b = 0; b < buckets.Length; b++)
            {
                if (buckets[b] is { } list)
                {
                    foreach (int c in list) order[write++] = c;
                    buckets[b] = null;
                }
                while (read < write)
                {
                    int c = order[read++];
                    int x = c % w, y = c / w;
                    ushort fc = f[c];
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = x + (k == 0 ? 1 : k == 2 ? -1 : 0), ny = y + (k == 1 ? 1 : k == 3 ? -1 : 0);
                        if ((uint)nx >= (uint)w || (uint)ny >= (uint)d) continue;
                        int m = ny * w + nx;
                        if (seen[m]) continue;
                        seen[m] = true;
                        ushort fm = Math.Max(q[m], fc);
                        f[m] = fm;
                        rcv[m] = (byte)((k + 2) & 3); // m drains back towards c
                        if (fm == fc) order[write++] = m;
                        else (buckets[fm] ??= new List<int>()).Add(m);
                    }
                }
            }
        }
        // Depressions: 4-connected groups whose spill stands a whole level or more above their ground.
        var group = new List<int>();
        var stack = new Stack<int>();
        void Depressions(Action<int, bool> each) // (deepest tile, touches the edge); the tiles are in `group`
        {
            Array.Clear(seen);
            for (int start = 0; start < n; start++)
            {
                if (seen[start] || f[start] / Sub <= q[start] / Sub) continue;
                group.Clear();
                seen[start] = true;
                stack.Push(start);
                int deepest = start;
                bool edge = false;
                while (stack.TryPop(out int c))
                {
                    group.Add(c);
                    if (q[c] < q[deepest]) deepest = c;
                    int x = c % w, y = c / w;
                    edge |= x == 0 || y == 0 || x == w - 1 || y == d - 1;
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = x + (k == 0 ? 1 : k == 2 ? -1 : 0), ny = y + (k == 1 ? 1 : k == 3 ? -1 : 0);
                        if ((uint)nx >= (uint)w || (uint)ny >= (uint)d) continue;
                        int m = ny * w + nx;
                        if (seen[m] || f[m] / Sub <= q[m] / Sub) continue;
                        seen[m] = true;
                        stack.Push(m);
                    }
                }
                each(deepest, edge);
            }
        }
        bool IsSeaBasin(int deepest, bool edge) => t.SeaLevel > 0 && f[deepest] == seaQ && (edge || q[deepest] < seaQ);
        bool HoldsLake(int deepest) => group.Count >= LakeMinArea && (f[deepest] - q[deepest]) / Sub >= LakeMinLevels;

        Flood();
        Lap("flood");
        progress?.Step("Cutting gorges", "Brimming basins wear their outlets down", 0.44f, 0.47f);
        // Breach (Lindsay's least-cost breaching): a lake's outlet is cut down by most of its depth, a shallow hollow's
        // all the way to its floor, along the cheapest way out over the ground (a tile, plus 8 for every level above
        // the cut: it follows the valley), sloping a sixteenth of a level a tile downstream so water follows it. Deep
        // small hollows are left to be filled. Then the cuts widen: land may stand at most BreachSlope a tile above a cut.
        var cut = new ushort[n];
        Array.Fill(cut, ushort.MaxValue);
        var seeds = new List<int>();
        var gid = new int[n];
        int gidNext = 0;
        int maxCut = (int)(s.Height * BreachDepth * Sub);
        var cost = new Dictionary<int, float>();
        var parent = new Dictionary<int, int>();
        var open = new PriorityQueue<int, float>();
        Depressions((deepest, edge) =>
        {
            if (IsSeaBasin(deepest, edge)) return;
            int depth = f[deepest] - q[deepest], target;
            if (HoldsLake(deepest)) target = f[deepest] - Math.Min(maxCut, (int)(depth * BreachFraction));
            else if (depth <= ShallowHollow * Sub) target = q[deepest];
            else return;
            if (f[deepest] - target < Sub / 2) return;
            int id = ++gidNext;
            foreach (int c in group) gid[c] = id;
            cost.Clear(); parent.Clear(); open.Clear();
            foreach (int c in group)
                if (q[c] <= target) { cost[c] = 0; parent[c] = -1; open.Enqueue(c, 0); }
            int exit = -1, budget = BreachBudget;
            while (open.TryDequeue(out int c, out float pri) && budget-- > 0)
            {
                if (pri > cost[c]) continue;
                if (gid[c] != id && q[c] < target) { exit = c; break; }
                int x = c % w, y = c / w;
                if (gid[c] != id && (x == 0 || y == 0 || x == w - 1 || y == d - 1)) { exit = c; break; }
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + (k == 0 ? 1 : k == 2 ? -1 : 0), ny = y + (k == 1 ? 1 : k == 3 ? -1 : 0);
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)d) continue;
                    int m = ny * w + nx;
                    float g = pri + 1f + 8f * Math.Max(0, q[m] - target) / Sub;
                    if (cost.TryGetValue(m, out float had) && had <= g) continue;
                    cost[m] = g;
                    parent[m] = c;
                    open.Enqueue(m, g);
                }
            }
            var path = new List<int>();
            if (exit >= 0) for (int c = exit; c >= 0; c = parent[c]) path.Add(c);
            else
            {
                // A big lake outran the search: cut along the flood's own way out from its deepest tile instead.
                for (int c = deepest, guard = 0; guard < n; guard++)
                {
                    path.Add(c);
                    if (q[c] < target && gid[c] != id || rcv[c] == NoFlow) break;
                    c = Toward(c, rcv[c], w);
                }
                path.Reverse();
            }
            // path runs exit .. start: cut it from the start (the hollow) down towards the exit.
            for (int k = path.Count - 1, step = 0; k >= 0; k--, step++)
            {
                int c = path[k], level = Math.Max(1, target - step);
                if (q[c] > level && cut[c] > level) { cut[c] = (ushort)level; seeds.Add(c); }
            }
        });
        gid = null!;
        // Widen (bucket queue by the cut level, which rises a slope's worth a tile outwards).
        const int slope = (int)(BreachSlope * Sub);
        foreach (int c in seeds) (buckets[cut[c]] ??= new List<int>()).Add(c);
        for (int b = 0; b < buckets.Length; b++)
        {
            if (buckets[b] is not { } list) continue;
            for (int k = 0; k < list.Count; k++)
            {
                int c = list[k];
                if (cut[c] != b) continue;
                int next = b + slope;
                if (next >= buckets.Length) continue;
                int x = c % w, y = c / w;
                for (int j = 0; j < 4; j++)
                {
                    int nx = x + (j == 0 ? 1 : j == 2 ? -1 : 0), ny = y + (j == 1 ? 1 : j == 3 ? -1 : 0);
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)d) continue;
                    int m = ny * w + nx;
                    if (cut[m] <= next || q[m] <= next) continue; // already lower: the valley side ends here
                    cut[m] = (ushort)next;
                    (buckets[next] ??= new List<int>()).Add(m);
                }
            }
            buckets[b] = null;
        }
        int breached = 0;
        for (int i = 0; i < n; i++)
            if (cut[i] < q[i]) { q[i] = cut[i]; breached++; }
        cut = null!;
        if (breached > 0) Flood();
        Lap("breach");

        // 3. Sea, lakes, or filled flats.
        progress?.Step("Filling lakes", "Hollows brim to their spill; small and dry ones silt up", 0.47f, 0.50f);
        for (int i = 0; i < n; i++) t.Surface[i] = q[i] / Sub;
        int seaFloor = t.SeaLevel - SeaDepth(s.Height);
        Depressions((deepest, edge) =>
        {
            bool sea = IsSeaBasin(deepest, edge);
            bool lake = sea || HoldsLake(deepest) && lf.RainAt(deepest % w, deepest / w) >= LakeMinRain;
            foreach (int c in group)
            {
                int lv = f[c] / Sub;
                if (!lake) { t.Surface[c] = lv; continue; } // filled: a flat at the spill
                if (sea) t.Surface[c] = Math.Max(Math.Max(1, seaFloor), t.Surface[c]);
                t.Kind[c] = SurfaceKind.LakeBed;
                t.Water[c] = (byte)Math.Min(255, lv - t.Surface[c]);
                if (!sea) t.LakeCells++;
            }
        });
        Lap("depressions");

        // 4. Flow accumulation (rain-weighted tiles) from the top of the order down, then rivers.
        progress?.Step("Carving rivers", "Rain gathers down the slopes into streams and rivers", 0.50f, 0.56f);
        var acc = new float[n];
        float riverAt = t.RiverAt * Coarse * Coarse; // RiverAt is in coarse cells of the first generators
        Parallel.For(0, d, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (t.Kind[i] != SurfaceKind.LakeBed) acc[i] = MathF.Max(0.05f, lf.RainAt(x, y));
                else if (!t.IsSea(i)) acc[i] = riverAt / LakeMinArea; // every lake spills into a river (no sealed lakes)
            }
        });
        for (int k = n - 1; k >= 0; k--)
        {
            int c = order[k];
            if (rcv[c] != NoFlow) acc[Toward(c, rcv[c], w)] += acc[c];
        }
        var waterTop = new Dictionary<int, int>();
        // Downstream first (the order from the outlets up), so a widening claims a tile for the lowest river near it.
        for (int k = 0; k < n; k++)
        {
            int c = order[k];
            if (acc[c] < riverAt || t.Kind[c] != SurfaceKind.Land) continue;
            int x = c % w, y = c / w;
            int lvl;
            if (rcv[c] != NoFlow) lvl = f[Toward(c, rcv[c], w)] / Sub;
            else
            {
                lvl = t.Surface[c]; // an outlet on the map edge: no higher than the land beside it
                for (int j = 0; j < 4; j++)
                {
                    int nx = x + (j == 0 ? 1 : j == 2 ? -1 : 0), ny = y + (j == 1 ? 1 : j == 3 ? -1 : 0);
                    if ((uint)nx < (uint)w && (uint)ny < (uint)d && t.Kind[ny * w + nx] == SurfaceKind.Land) lvl = Math.Min(lvl, t.Surface[ny * w + nx]);
                }
            }
            lvl = Math.Min(lvl, t.Surface[c]);
            float flow = acc[c] / riverAt;
            int depth = flow >= 8f ? 2 : 1;
            int radius = flow < 3f ? 0 : flow < 12f ? 1 : flow < 50f ? 2 : 3;
            MakeRiver(t, c, lvl, depth, rcv[c]);
            waterTop[c] = lvl;
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                if (dx == 0 && dy == 0 || dx * dx + dy * dy > radius * radius + radius) continue;
                int nx = x + dx, ny = y + dy;
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)d) continue;
                int m = ny * w + nx;
                if (t.Kind[m] != SurfaceKind.Land || t.Surface[m] < lvl) continue;
                // Only where the land round it holds this level (water never stands beside lower land).
                bool holds = true;
                for (int j = 0; j < 4 && holds; j++)
                {
                    int ax = nx + (j == 0 ? 1 : j == 2 ? -1 : 0), ay = ny + (j == 1 ? 1 : j == 3 ? -1 : 0);
                    if ((uint)ax >= (uint)w || (uint)ay >= (uint)d) { holds = false; continue; }
                    int a = ay * w + ax;
                    if (t.Kind[a] == SurfaceKind.Land && t.Surface[a] < lvl) holds = false;
                }
                if (!holds) continue;
                MakeRiver(t, m, lvl, depth, rcv[c]);
                waterTop[m] = lvl;
            }
        }
        // Side by side, river water is level unless one flows into the other: a widened tile beside a lower reach drains
        // into it (if it isn't already draining somewhere lower), else takes its level. Water only ever goes down, so
        // nothing spills; scan order, repeated until settled.
        var rivers = new List<int>(waterTop.Keys);
        rivers.Sort();
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (int i in rivers)
            {
                int x = i % w, y = i / w, lvl = t.Surface[i] + t.Water[i];
                for (int j = 0; j < 4; j++)
                {
                    int nx = x + (j == 0 ? 1 : j == 2 ? -1 : 0), ny = y + (j == 1 ? 1 : j == 3 ? -1 : 0);
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)d) continue;
                    int m = ny * w + nx;
                    if (t.Kind[m] != SurfaceKind.RiverBed) continue;
                    int other = t.Surface[m] + t.Water[m];
                    if (other >= lvl || t.FlowDirection[i] == j || t.FlowDirection[m] == (byte)((j + 2) & 3)) continue;
                    byte fi = t.FlowDirection[i];
                    int down = fi == NoFlow ? -1 : Toward(i, fi, w);
                    bool drainsLower = down >= 0 && (uint)(down % w - x + 1) <= 2 && (uint)down < (uint)n &&
                                       t.Kind[down] != SurfaceKind.Land && t.Surface[down] + t.Water[down] < lvl;
                    if (!drainsLower) { t.FlowDirection[i] = (byte)j; changed = true; break; }
                    int depth = t.Water[i];
                    t.Surface[i] = Math.Max(1, other - depth);
                    t.Water[i] = (byte)(other - t.Surface[i]);
                    lvl = other;
                    changed = true;
                }
            }
        }
        Lap("rivers");

        // Springs: every river head, then along each river what the land beside it drained in (emitted a river's
        // worth at a time), upstream first.
        var pending = new Dictionary<int, float>();
        for (int k = n - 1; k >= 0; k--)
        {
            int c = order[k];
            if (!waterTop.ContainsKey(c) || acc[c] < riverAt) continue;
            float inflow = 0, carried = 0;
            int x = c % w, y = c / w;
            for (int j = 0; j < 4; j++)
            {
                int nx = x + (j == 0 ? 1 : j == 2 ? -1 : 0), ny = y + (j == 1 ? 1 : j == 3 ? -1 : 0);
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)d) continue;
                int m = ny * w + nx;
                if (rcv[m] != (byte)((j + 2) & 3) || acc[m] < riverAt || !waterTop.ContainsKey(m)) continue;
                inflow += acc[m];
                if (pending.TryGetValue(m, out float p)) carried += p;
            }
            if (inflow == 0) { t.RiverSources.Add((x, y, acc[c] / riverAt)); continue; }
            carried += (acc[c] - inflow) / riverAt;
            if (carried >= 1f) { t.RiverSources.Add((x, y, carried)); carried = 0; }
            pending[c] = carried;
        }

        BuildLakeSills(t);
        ComputeWaterDistance(t);
        Lap("springs, sills");
        t.Timings = times.ToString();
        (t.SpawnX, t.SpawnY) = ChooseHome(t);
        return t;
    }

    /// <summary>The neighbour of tile <paramref name="c"/> in direction <paramref name="dir"/> (0..3: +x, +y, -x, -y).</summary>
    private static int Toward(int c, byte dir, int w) => dir switch { 0 => c + 1, 1 => c + w, 2 => c - 1, _ => c - w };

    private static void MakeRiver(Terrain t, int i, int level, int depth, byte flow)
    {
        t.Kind[i] = SurfaceKind.RiverBed;
        t.Surface[i] = Math.Max(1, level - depth);
        t.Water[i] = (byte)(level - t.Surface[i]);
        t.FlowDirection[i] = flow;
        t.RiverCells++;
    }
}
