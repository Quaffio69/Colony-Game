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
/// tile's water stands a level below the spill of the tile it drains to (generator 5; 4 stood level with it, flush with
/// its banks, and spilled over the flats beside it), so it never rises downstream and every land tile beside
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
    /// <summary>Generator 9: the walls of a cut outlet rise this much a tile (a valley; 1.5 cut gorges through even gentle land).</summary>
    public const float BroadBreachSlope = 0.6f;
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
        bool natural = s.Shape.Generator >= 15; // generator 15: water wanders (meanders, cuts that bend, uneven valley walls)
        float Rough(int x, int y) => 12f * Smoothstep(0.38f, 0.62f, Noise.Fbm2D(x / 30f, y / 30f, s.Seed + 741, 3)); // patches cheap and dear: cuts wind between
        float FlatStep(int x, int y) => 0.3f + 2.4f * Noise.Fbm2D(x / 21f, y / 21f, s.Seed + 745, 2) + 0.4f * Noise.Hash(x, y, 7, s.Seed + 747);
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
            if (natural)
            {
                // Generator 15: within a level, ground is reached in order of a least cost over a smooth, noisy field,
                // not first in first out. FIFO spread over a flat as a Manhattan diamond from its outlet: a tile on the
                // row or column through the outlet then had one way out only, and the flat's water ran down those
                // lines dead straight. Here a tile usually has more than one neighbour reached before it.
                var flat = new PriorityQueue<int, float>();
                for (int b = 0; b < buckets.Length; b++)
                {
                    if (buckets[b] is not { } list) continue;
                    foreach (int c in list) flat.Enqueue(c, 0f);
                    buckets[b] = null;
                    while (flat.TryDequeue(out int c, out float at))
                    {
                        order[write++] = c;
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
                            rcv[m] = (byte)((k + 2) & 3);
                            if (fm == fc) flat.Enqueue(m, at + FlatStep(nx, ny));
                            else (buckets[fm] ??= new List<int>()).Add(m);
                        }
                    }
                }
                return;
            }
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
        if (natural) Meander(s, q, f, rcv, order, w, d); // (cuts that fall back on the flood's own way out follow it)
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
            else if (depth <= ShallowHollow * Sub && !natural) target = q[deepest]; // (generator 15 fills them: their ditches ran ruler-straight)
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
                    float g = pri + 1f + (natural ? Rough(nx, ny) : 0f) + 8f * Math.Max(0, q[m] - target) / Sub; // generator 15: the cut wanders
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
        int slope = (int)((s.Shape.Generator >= 9 ? BroadBreachSlope : BreachSlope) * Sub); // generator 9: valleys, not gorges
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
                    int at = natural ? b + Math.Max(1, (int)(slope * (0.35f + 1.3f * Noise.Fbm2D(nx / 19f, ny / 19f, s.Seed + 743, 2)))) : next;
                    if (at >= buckets.Length) continue; // generator 15: walls of uneven slope
                    if (cut[m] <= at || q[m] <= at) continue; // already lower: the valley side ends here
                    cut[m] = (ushort)at;
                    (buckets[at] ??= new List<int>()).Add(m);
                }
            }
            buckets[b] = null;
        }
        int breached = 0;
        for (int i = 0; i < n; i++)
            if (cut[i] < q[i]) { q[i] = cut[i]; breached++; }
        cut = null!;
        if (breached > 0) Flood();
        if (natural) Meander(s, q, f, rcv, order, w, d);
        Lap("breach");

        // 3. Sea, lakes, or filled flats.
        progress?.Step("Filling lakes", "Hollows brim to their spill; small and dry ones silt up", 0.47f, 0.50f);
        for (int i = 0; i < n; i++) t.Surface[i] = (short)(q[i] / Sub);
        int seaFloor = t.SeaLevel - SeaDepth(s.Height);
        var lakeFloors = new List<int>(); // each lake's deepest tile (generator 5 gives it one river's worth of water)
        Depressions((deepest, edge) =>
        {
            bool sea = IsSeaBasin(deepest, edge);
            bool lake = sea || HoldsLake(deepest) && lf.RainAt(deepest % w, deepest / w) >= LakeMinRain;
            if (lake && !sea) lakeFloors.Add(deepest);
            foreach (int c in group)
            {
                int lv = f[c] / Sub;
                if (!lake) { t.Surface[c] = (short)(lv); continue; } // filled: a flat at the spill
                if (sea) t.Surface[c] = (short)(Math.Max(Math.Max(1, seaFloor), t.Surface[c]));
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
        bool bank = s.Shape.Generator >= 5; // generator 5: rivers a level below their banks (4 ran flush, kept for its saves)
        Parallel.For(0, d, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (t.Kind[i] != SurfaceKind.LakeBed) acc[i] = MathF.Max(0.05f, lf.RainAt(x, y));
                else if (bank && !t.IsSea(i)) acc[i] = MathF.Max(0.05f, lf.RainAt(x, y)); // rain on the lake
                else if (!t.IsSea(i)) acc[i] = riverAt / LakeMinArea; // generator 4: every lake tile a share of a river (too much water)
            }
        });
        for (int k = n - 1; k >= 0; k--)
        {
            int c = order[k];
            if (rcv[c] != NoFlow) acc[Toward(c, rcv[c], w)] += acc[c];
        }
        // Every lake spills into a river (no sealed lakes): where a lake's outlet carries less than a river's worth, the
        // shortfall is added from the outlet down (generator 5). It only makes the channel: springs leave it out (boost).
        var boost = new Dictionary<int, float>();
        if (bank)
            foreach (int floor in lakeFloors)
            {
                int o = floor;
                for (int guard = 0; guard < n && t.Kind[o] == SurfaceKind.LakeBed && rcv[o] != NoFlow; guard++) o = Toward(o, rcv[o], w);
                float shortfall = riverAt - acc[o];
                if (t.Kind[o] == SurfaceKind.LakeBed || shortfall <= 0) continue;
                for (int c = o, guard = 0; guard < n; guard++)
                {
                    if (t.IsSea(c)) break;
                    acc[c] += shortfall;
                    boost[c] = boost.GetValueOrDefault(c) + shortfall;
                    if (rcv[c] == NoFlow) break;
                    c = Toward(c, rcv[c], w);
                }
            }
        var waterTop = new Dictionary<int, int>();
        bool byWidth = s.Shape.Generator >= 14; // generator 14: width grows with the square root of the flow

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
            // A level of bank above the water (room for its flow: a river flush with its banks spilled over every flat
            // beside it as soon as it ran a little high). Still never rises downstream.
            // A mouth meets its lake or the sea at that water's level (lower, the lake would run back up the river).
            lvl = Math.Min(lvl, t.Surface[c]);
            // Nor ever below the water it runs into (downstream comes first, so that is already set).
            if (bank && rcv[c] != NoFlow) // (an outlet on the map edge drains off it: no bank needed)
            {
                int below = rcv[c] == NoFlow ? -1 : Toward(c, rcv[c], w);
                int floor = t.Kind[below] != SurfaceKind.Land ? t.Surface[below] + t.Water[below] : 0;
                lvl = Math.Max(Math.Max(2, lvl - 1), Math.Min(lvl, floor));
            }
            float flow = acc[c] / riverAt;
            int depth = flow >= 8f ? 2 : 1;
            int radius = flow < 3f ? 0 : flow < 12f ? 1 : flow < 50f ? 2 : 3;
            MakeRiver(t, c, lvl, depth, rcv[c]);
            waterTop[c] = lvl;
            foreach (var (dx, dy) in byWidth ? WidthOffsets(RiverWidth(flow)) : WideningOffsets(radius, bank))
            {
                int nx = x + dx, ny = y + dy;
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)d) continue;
                int m = ny * w + nx;
                if (t.Kind[m] != SurfaceKind.Land || t.Surface[m] < lvl) continue;
                // Only where the land round it holds this level (water never stands beside lower land).
                // (Generator 5 widens outwards from the channel and only onto tiles joined to its water: none left stranded.)
                bool holds = true, joined = !bank;
                for (int j = 0; j < 4 && holds; j++)
                {
                    int ax = nx + (j == 0 ? 1 : j == 2 ? -1 : 0), ay = ny + (j == 1 ? 1 : j == 3 ? -1 : 0);
                    if ((uint)ax >= (uint)w || (uint)ay >= (uint)d) { holds = false; continue; }
                    int a = ay * w + ax;
                    if (t.Kind[a] == SurfaceKind.Land && t.Surface[a] < lvl + (bank ? 1 : 0)) holds = false; // keeps its bank
                    if (t.Kind[a] == SurfaceKind.RiverBed) joined = true;
                }
                if (!holds || !joined) continue;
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
                    t.Surface[i] = (short)(Math.Max(1, other - depth));
                    t.Water[i] = (byte)(other - t.Surface[i]);
                    lvl = other;
                    changed = true;
                }
            }
        }
        Lap("rivers");
        if (s.Shape.Generator >= 8) FillSealedPonds(t);
        if (bank) MarkMarshes(t);

        // Springs: every river head, then along each river what the land beside it drained in (emitted a river's
        // worth at a time), upstream first.
        // Generator 5 reads the flow network itself (every tile carrying a river's worth, lakes and sea included), so
        // the springs together give what the land drains, once; in a lake or the sea nothing springs, its share carries on to
        // the outlet. Generator 4 read its water tiles, widenings too, and with every lake tile worth a share of a river
        // its springs gave hundreds of times the water: rivers ran over their banks.
        bool InRiver(int i) => bank || waterTop.ContainsKey(i);
        float Real(int i) => bank && boost.TryGetValue(i, out float b) ? acc[i] - b : acc[i]; // without the lake top-ups
        var pending = new Dictionary<int, float>();
        for (int k = n - 1; k >= 0; k--)
        {
            int c = order[k];
            if (!InRiver(c) || acc[c] < riverAt) continue;
            float inflow = 0, carried = 0;
            int x = c % w, y = c / w;
            for (int j = 0; j < 4; j++)
            {
                int nx = x + (j == 0 ? 1 : j == 2 ? -1 : 0), ny = y + (j == 1 ? 1 : j == 3 ? -1 : 0);
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)d) continue;
                int m = ny * w + nx;
                if (rcv[m] != (byte)((j + 2) & 3) || acc[m] < riverAt || !InRiver(m)) continue;
                inflow += Real(m);
                if (pending.TryGetValue(m, out float p)) carried += p;
            }
            if (bank && t.Kind[c] == SurfaceKind.LakeBed) // lakes and the sea (flow can cross a sea-level flat and come out again)
            {
                pending[c] = carried + (Real(c) - inflow) / riverAt; // the lake passes it on to its outlet
                continue;
            }
            if (inflow == 0) { if (Real(c) > 0) t.RiverSources.Add((x, y, Real(c) / riverAt)); continue; }
            carried += (Real(c) - inflow) / riverAt;
            if (carried >= 1f) { t.RiverSources.Add((x, y, carried)); carried = 0; }
            pending[c] = carried;
        }

        BuildLakeSills(t);
        if (s.Shape.Generator >= 16) SealShores(t);
        ComputeWaterDistance(t);
        Lap("springs, sills");
        t.Timings = times.ToString();
        t.SuggestedLanding = (t.SpawnX, t.SpawnY) = ChooseHome(t);
        return t;
    }

    /// <summary>Generator 15: how far (tiles) the meander field takes to turn.</summary>
    public const float MeanderScale = 34f;
    /// <summary>Generator 15: how hard the meander field pulls water off the steepest way (against a drop counted as a share of the steepest).</summary>
    public const float MeanderPull = 0.55f;
    /// <summary>Generator 15: a tile's own whim in the choice (on the same scale), so neighbouring streams part and join.</summary>
    public const float MeanderJitter = 0.3f;

    /// <summary>
    /// Generator 15: where each tile drains, chosen again. The flood's own choice (the neighbour that reached a tile first,
    /// first in first out over flats) drew water dead straight down the grid's axes for hundreds of tiles and laid streams
    /// side by side like a comb. Now a tile drains to the neighbour the flood reached before it (so water never climbs
    /// and never loops: the flood order stays a valid order of the network) that scores best on how far it drops, plus a
    /// slowly turning meander field and a little of the tile's own whim. On steep ground the drop wins (straight gullies);
    /// on gentle ground and flats water bends and wanders, and streams meet. Edge outlets still drain off the map.
    /// </summary>
    private static void Meander(WorldGenSettings s, ushort[] q, ushort[] f, byte[] rcv, int[] order, int w, int d)
    {
        int n = w * d, seed = s.Seed;
        var pos = new int[n];
        for (int k = 0; k < n; k++) pos[order[k]] = k;
        Parallel.For(0, d, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int c = y * w + x;
                if (rcv[c] == NoFlow) continue;
                // The field: a direction from two independent noises (an angle from one would lean every stream one way).
                float mx = Noise.Fbm2D(x / MeanderScale, y / MeanderScale, seed + 731, 3) - 0.5f;
                float my = Noise.Fbm2D(x / MeanderScale, y / MeanderScale, seed + 732, 3) - 0.5f;
                float ml = MathF.Sqrt(mx * mx + my * my);
                if (ml > 1e-4f) { mx /= ml; my /= ml; }
                int best = rcv[c];
                int steepest = 0; // the steepest way down: drops count against it, so the field has a say on any slope short of a cliff
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + (k == 0 ? 1 : k == 2 ? -1 : 0), ny = y + (k == 1 ? 1 : k == 3 ? -1 : 0);
                    if ((uint)nx < (uint)w && (uint)ny < (uint)d) steepest = Math.Max(steepest, f[c] - f[ny * w + nx]);
                }
                // Picked in proportion to their scores (a hash of the tile rolls it), not the best always: taking the
                // best snapped every stream to the nearer axis (south-west ran due west), where a share of each makes
                // the staircase its true heading draws on a grid.
                Span<float> weight = stackalloc float[4];
                float bestScore = float.MinValue, total = 0;
                for (int k = 0; k < 4; k++)
                {
                    weight[k] = 0;
                    int dx = k == 0 ? 1 : k == 2 ? -1 : 0, dy = k == 1 ? 1 : k == 3 ? -1 : 0;
                    int nx = x + dx, ny = y + dy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)d) continue;
                    int m = ny * w + nx;
                    if (pos[m] >= pos[c]) continue;
                    float score = 0.5f * (f[c] - f[m]) / (steepest + 1f) + MeanderPull * (dx * mx + dy * my) + MeanderJitter * Noise.Hash(x, y, k, seed + 733);
                    if (score > bestScore) { bestScore = score; best = k; }
                    weight[k] = MathF.Max(0, score);
                    total += weight[k];
                }
                if (total > 0)
                {
                    float roll = Noise.Hash(x, y, 9, seed + 735) * total;
                    for (int k = 0; k < 4; k++)
                    {
                        if (weight[k] <= 0) continue;
                        best = k;
                        if ((roll -= weight[k]) < 0) break;
                    }
                }
                rcv[c] = (byte)best;
            }
        });
    }

    /// <summary>How far (tiles) floodable flats beside a lake or river count as marsh.</summary>
    public const int MarshReach = 10;
    /// <summary>How far (tiles) dead flat ground a level above a river or lake counts as its floodplain (marsh).</summary>
    public const int FloodplainReach = 4;

    /// <summary>
    /// Floodable ground (<see cref="Marsh"/>): from every river and lake tile (not the sea, whose flat shores are beaches),
    /// over land standing no higher than that water's surface, 4-way, up to <see cref="MarshReach"/> tiles out. Where a
    /// river meets its lake, or crosses flats at a lake's level, it can have no bank: its shores are the shore, and they
    /// flood a little whenever it runs high. Breadth-first, deterministic.
    /// </summary>
    private static void MarkMarshes(Terrain t)
    {
        int w = t.Width, d = t.Depth, n = w * d;
        var marsh = new bool[n];
        var level = new int[n];
        var reach = new byte[n];
        var queue = new Queue<int>();
        bool Flat(int m) // no land beside it higher or lower
        {
            int mx = m % w, my = m / w;
            for (int k = 0; k < 4; k++)
            {
                int ax = mx + (k == 0 ? 1 : k == 2 ? -1 : 0), ay = my + (k == 1 ? 1 : k == 3 ? -1 : 0);
                if ((uint)ax >= (uint)w || (uint)ay >= (uint)d) return false;
                int a = ay * w + ax;
                if (t.Kind[a] == SurfaceKind.Land && t.Surface[a] != t.Surface[m]) return false;
            }
            return true;
        }
        for (int i = 0; i < n; i++)
        {
            if (t.Kind[i] == SurfaceKind.Land || t.IsSea(i)) continue;
            level[i] = t.Surface[i] + t.Water[i];
            queue.Enqueue(i);
        }
        while (queue.TryDequeue(out int c))
        {
            if (reach[c] >= MarshReach) continue;
            int x = c % w, y = c / w;
            for (int k = 0; k < 4; k++)
            {
                int nx = x + (k == 0 ? 1 : k == 2 ? -1 : 0), ny = y + (k == 1 ? 1 : k == 3 ? -1 : 0);
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)d) continue;
                int m = ny * w + nx;
                if (marsh[m] || t.Kind[m] != SurfaceKind.Land) continue;
                // At the water's level, or a level above it on dead flat ground close by: a slow river's floodplain.
                bool floodplain = t.Surface[m] == level[c] + 1 && reach[c] < FloodplainReach && Flat(m);
                if (t.Surface[m] > level[c] && !floodplain) continue;
                marsh[m] = true;
                level[m] = level[c];
                reach[m] = (byte)(reach[c] + 1);
                queue.Enqueue(m);
            }
        }
        t.SetMarsh(marsh);
    }

    private static readonly (int, int)[][][] s_widening = new (int, int)[2][][];
    private static readonly (int, int)[]?[] s_widths = new (int, int)[]?[MaxRiverWidth + 1];

    /// <summary>Generator 14: the widest a river grows (tiles).</summary>
    public const int MaxRiverWidth = 15;

    /// <summary>
    /// Generator 14: a river's width (tiles) for its flow (in rivers' worth, <see cref="RiverAt"/>): about the square root
    /// of twice the flow, as real channels widen with the square root of their discharge. Two streams joining run 2 wide,
    /// five 3, eight 4, and the great rivers up to <see cref="MaxRiverWidth"/>. (Generators 5..13 stepped 1, 3, 5, 7 at
    /// 3, 12 and 50 rivers' worth: two or three streams joined still ran a tile wide.)
    /// </summary>
    public static int RiverWidth(float flow) => Math.Clamp((int)MathF.Round(MathF.Sqrt(2f * flow) - 0.4f), 1, MaxRiverWidth);

    /// <summary>
    /// Generator 14: the tiles a river <paramref name="width"/> wide widens onto round its channel tile, nearest first. An
    /// even width centres on the channel tile's +x+y corner, so it runs that many tiles across either way.
    /// </summary>
    private static (int Dx, int Dy)[] WidthOffsets(int width)
    {
        if (s_widths[width] is { } known) return known;
        float c = (width & 1) == 0 ? 0.5f : 0f, limit = (width * width - 1) / 4f + 0.01f;
        int r = width / 2 + 1;
        var list = new List<(int, int, float)>();
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            float d2 = (dx - c) * (dx - c) + (dy - c) * (dy - c);
            if (!(dx == 0 && dy == 0) && d2 <= limit) list.Add((dx, dy, d2));
        }
        return s_widths[width] = list.OrderBy(o => o.Item3).Select(o => (o.Item1, o.Item2)).ToArray(); // stable: ties keep row order
    }

    /// <summary>
    /// The tiles a river of this radius widens onto, round its channel tile: row by row (generator 4), or nearest first
    /// (generator 5, so each ring builds on the one inside it).
    /// </summary>
    private static (int Dx, int Dy)[] WideningOffsets(int radius, bool outwards)
    {
        var table = s_widening[outwards ? 1 : 0] ??= new (int, int)[4][];
        if (table[radius] is { } known) return known;
        var list = new List<(int, int)>();
        for (int dy = -radius; dy <= radius; dy++)
        for (int dx = -radius; dx <= radius; dx++)
            if (!(dx == 0 && dy == 0) && dx * dx + dy * dy <= radius * radius + radius) list.Add((dx, dy));
        if (outwards) list = list.OrderBy(o => o.Item1 * o.Item1 + o.Item2 * o.Item2).ToList(); // stable: ties keep row order
        return table[radius] = list.ToArray();
    }

    /// <summary>The neighbour of tile <paramref name="c"/> in direction <paramref name="dir"/> (0..3: +x, +y, -x, -y).</summary>
    /// <summary>
    /// Generator 8: a lake no water joins to the map's edge (a pond of a few tiles whose outlet never made a river) silts
    /// up into a flat at its brim. Every lake spills into a river; the few that didn't sat sealed beside the land.
    /// </summary>
    /// <summary>
    /// Generator 16: no land tile is left below the water beside it (the flat fields' treads could leave a river's bank a level
    /// low): raised to the water's level, it holds the water in. Raising land makes no new spill. Deterministic.
    /// </summary>
    private static void SealShores(Terrain t)
    {
        int w = t.Width, d = t.Depth;
        for (int y = 0; y < d; y++)
        for (int x = 0; x < w; x++)
        {
            int i = y * w + x;
            if (t.Kind[i] != SurfaceKind.Land) continue;
            int s = t.Surface[i];
            if (x > 0 && t.Kind[i - 1] != SurfaceKind.Land) s = Math.Max(s, t.Surface[i - 1] + t.Water[i - 1]);
            if (x < w - 1 && t.Kind[i + 1] != SurfaceKind.Land) s = Math.Max(s, t.Surface[i + 1] + t.Water[i + 1]);
            if (y > 0 && t.Kind[i - w] != SurfaceKind.Land) s = Math.Max(s, t.Surface[i - w] + t.Water[i - w]);
            if (y < d - 1 && t.Kind[i + w] != SurfaceKind.Land) s = Math.Max(s, t.Surface[i + w] + t.Water[i + w]);
            t.Surface[i] = (short)s;
        }
    }

    private static void FillSealedPonds(Terrain t)
    {
        int w = t.Width, d = t.Depth, n = w * d;
        var reach = new bool[n];
        var queue = new Queue<int>();
        for (int i = 0; i < n; i++)
        {
            int x = i % w, y = i / w;
            if (t.Kind[i] != SurfaceKind.Land && (x == 0 || y == 0 || x == w - 1 || y == d - 1)) { reach[i] = true; queue.Enqueue(i); }
        }
        while (queue.TryDequeue(out int c))
        {
            int x = c % w, y = c / w;
            for (int j = 0; j < 4; j++)
            {
                int nx = x + (j == 0 ? 1 : j == 2 ? -1 : 0), ny = y + (j == 1 ? 1 : j == 3 ? -1 : 0);
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)d) continue;
                int m = ny * w + nx;
                if (!reach[m] && t.Kind[m] != SurfaceKind.Land) { reach[m] = true; queue.Enqueue(m); }
            }
        }
        for (int i = 0; i < n; i++)
            if (!reach[i] && t.Kind[i] == SurfaceKind.LakeBed)
            {
                t.Surface[i] += t.Water[i];
                t.Water[i] = 0;
                t.Kind[i] = SurfaceKind.Land;
                t.LakeCells--;
            }
    }

    private static int Toward(int c, byte dir, int w) => dir switch { 0 => c + 1, 1 => c + w, 2 => c - 1, _ => c - w };

    private static void MakeRiver(Terrain t, int i, int level, int depth, byte flow)
    {
        t.Kind[i] = SurfaceKind.RiverBed;
        t.Surface[i] = (short)(Math.Max(1, level - depth));
        t.Water[i] = (byte)(level - t.Surface[i]);
        t.FlowDirection[i] = flow;
        t.RiverCells++;
    }
}
