using Colony.Core.World;

namespace Colony.Core.Navigation;

/// <summary>
/// Tracks which standable tiles are mutually reachable, so "can I get there?" is an O(1) lookup instead of
/// a flood fill. Two layers:
/// <list type="number">
/// <item>Each chunk labels its standable tiles into local regions (flood fill restricted to the chunk) and
/// records every move that leaves the chunk.</item>
/// <item>Those cross-chunk moves become links between regions, and union-find over the links gives global
/// components.</item>
/// </list>
/// <see cref="Update"/> relabels only chunks whose <see cref="Chunk.Version"/> changed, then redoes the cheap
/// union step. Correct for splits as well as merges, because nothing is maintained incrementally.
/// Relies on the move graph being undirected (see <see cref="Movement"/>).
/// </summary>
public sealed class Connectivity
{
    private const int Pad = 2; // moves read up to two tiles below and one around a cell

    /// <summary>A move from local region <see cref="From"/> into region <see cref="Region"/> of chunk <see cref="Other"/>.</summary>
    internal readonly record struct Link(ushort From, ushort Region, int Other);

    /// <summary>
    /// A chunk with walkable regions (chunks without have none: most of a deep world's are rock or sky). Labels are stored as
    /// small as the region count allows: a bit per cell for one region (most chunks; 512 bytes), a byte per cell up to 255,
    /// 16 bits beyond. At 8192 the 16-bit labels of every walkable chunk were 3 GB.
    /// </summary>
    internal sealed class ChunkNav
    {
        public ulong[]? Bits;      // one region: the standable cells
        public byte[]? Labels8;    // 0 = not standable, else local region id (1-based)
        public ushort[]? Labels16;
        public int RegionCount;
        public long[] CellLinks = []; // moves out of the chunk: (from region << 48) | target cell key
        public Link[] RegionLinks = [];
        public int DenseBase;
        /// <summary>Packed (see <see cref="Connectivity.PackFar"/>): the labels and cell links, compressed; they are empty meanwhile.</summary>
        public volatile byte[]? Packed;

        public int Label(int i)
        {
            if (Packed != null) Unpack();
            return Bits != null ? (int)(Bits[i >> 6] >> (i & 63)) & 1 : Labels8 != null ? Labels8[i] : Labels16 != null ? Labels16[i] : 0;
        }

        public long[] Links
        {
            get
            {
                if (Packed != null) Unpack();
                return CellLinks;
            }
        }

        /// <summary>Compresses the labels and cell links (lossless; main thread, between updates, or any thread for labels nobody
        /// else holds yet: generation's).</summary>
        public void Pack()
        {
            if (Packed != null) return;
            byte kind = Bits != null ? (byte)1 : Labels8 != null ? (byte)2 : Labels16 != null ? (byte)3 : (byte)0;
            ReadOnlySpan<byte> labels = kind switch
            {
                1 => System.Runtime.InteropServices.MemoryMarshal.AsBytes(Bits.AsSpan()),
                2 => Labels8,
                3 => System.Runtime.InteropServices.MemoryMarshal.AsBytes(Labels16.AsSpan()),
                _ => default,
            };
            var links = System.Runtime.InteropServices.MemoryMarshal.AsBytes(CellLinks.AsSpan());
            var raw = new byte[5 + labels.Length + links.Length];
            raw[0] = kind;
            BitConverter.TryWriteBytes(raw.AsSpan(1), CellLinks.Length);
            labels.CopyTo(raw.AsSpan(5));
            links.CopyTo(raw.AsSpan(5 + labels.Length));
            var into = new byte[System.IO.Compression.BrotliEncoder.GetMaxCompressedLength(raw.Length)];
            if (!System.IO.Compression.BrotliEncoder.TryCompress(raw, into, out int n, 2, 18) || n >= raw.Length) return; // (no smaller: kept as is)
            Packed = into.AsSpan(0, n).ToArray();
            Bits = null;
            Labels8 = null;
            Labels16 = null;
            CellLinks = [];
        }

        /// <summary>Back as it was (any thread: Update reads neighbours' labels in parallel).</summary>
        private void Unpack()
        {
            lock (this)
            {
                if (Packed is not { } p) return;
                int size = 5 + Chunk.Volume * 2 + 8 * 4096;
                var raw = new byte[size];
                int n;
                while (!System.IO.Compression.BrotliDecoder.TryDecompress(p, raw, out n)) raw = new byte[raw.Length * 2];
                byte kind = raw[0];
                int links = BitConverter.ToInt32(raw, 1), at = 5;
                switch (kind)
                {
                    case 1:
                        Bits = new ulong[Chunk.Volume / 64];
                        raw.AsSpan(at, Chunk.Volume / 8).CopyTo(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Bits.AsSpan()));
                        at += Chunk.Volume / 8;
                        break;
                    case 2:
                        Labels8 = raw.AsSpan(at, Chunk.Volume).ToArray();
                        at += Chunk.Volume;
                        break;
                    case 3:
                        Labels16 = new ushort[Chunk.Volume];
                        raw.AsSpan(at, Chunk.Volume * 2).CopyTo(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Labels16.AsSpan()));
                        at += Chunk.Volume * 2;
                        break;
                }
                var cell = new long[links];
                raw.AsSpan(at, links * 8).CopyTo(System.Runtime.InteropServices.MemoryMarshal.AsBytes(cell.AsSpan()));
                CellLinks = cell;
                Packed = null; // (published last: a reader that sees it null finds the arrays)
            }
        }
    }

    private readonly VoxelWorld _world;
    private readonly ChunkNav?[] _nav;
    private int[] _componentOfRegion = [];
    private bool _built;
    private readonly List<int> _active = new();
    private bool _activeDirty = true;

    /// <summary>Increments each time components are recomputed.</summary>
    public int Version { get; private set; }
    public int RegionCount { get; private set; }
    public int ComponentCount { get; private set; }

    /// <summary>Chunks relabelled by the most recent <see cref="Update"/> that did any work.</summary>
    public int LastRelabelCount { get; private set; }

    /// <summary>Phase timings of the most recent <see cref="Update"/> that did any work (diagnostics).</summary>
    public string LastTimings { get; private set; } = "";

    public Connectivity(VoxelWorld world)
    {
        _world = world;
        _nav = new ChunkNav?[world.Chunks.Count];
        _baseOf = new int[_nav.Length];
        _countOf = new int[_nav.Length];
        world.ChunkChanged += i => _changed.Add(i);
        world.ChunkRevealed += i => _changed.Add(i); // a breached cavern's floors become standable
    }

    // Chunks changed since the last update (fed by VoxelWorld.ChunkChanged), so updates never scan the world.
    private readonly HashSet<int> _changed = new();

    /// <summary>
    /// Component id of a standable tile, or -1 if it is not standable (or out of bounds). Two tiles are
    /// mutually reachable exactly when they have the same non-negative id. Reflects the world as of the last
    /// <see cref="Update"/>.
    /// </summary>
    public int ComponentOf(TilePos p)
    {
        if (!_world.InBounds(p)) return -1;
        var nav = _nav[_world.ChunkIndex(p.X >> Chunk.Shift, p.Y >> Chunk.Shift, p.Z >> Chunk.Shift)];
        if (nav is null) return -1;
        int label = nav.Label(Chunk.Index(p.X & Chunk.Mask, p.Y & Chunk.Mask, p.Z & Chunk.Mask));
        return label == 0 ? -1 : _componentOfRegion[nav.DenseBase + label - 1];
    }

    public bool Connected(TilePos a, TilePos b)
    {
        int ca = ComponentOf(a);
        return ca >= 0 && ca == ComponentOf(b);
    }

    /// <summary>Brings components up to date with the world. Cheap when nothing changed.</summary>
    public void Update()
    {
        if (_built && _changed.Count == 0) return; // O(1) when the world is unchanged

        var chunks = _world.Chunks;
        List<int> dirty;
        if (_built)
        {
            dirty = new List<int>(_changed);
            dirty.Sort(); // deterministic order (results don't depend on it, but keep runs identical)
        }
        else
        {
            dirty = new List<int>(chunks.Count);
            for (int i = 0; i < chunks.Count; i++) dirty.Add(i);
            if (_pre is { } pre) foreach (int i in _changed) pre[i] = false; // changed since the world was made: labelled again
        }
        _changed.Clear();

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var hadRegions = new bool[dirty.Count];
        for (int i = 0; i < dirty.Count; i++) hadRegions[i] = _countOf[dirty[i]] > 0;
        if (dirty.Count > 8) Parallel.ForEach(dirty, Relabel);
        else foreach (int i in dirty) Relabel(i);
        // Labels made with the world had their links resolved then too (see Prelabel): only those of chunks labelled again
        // here, and of their neighbours, are resolved again, as an update after a change does.
        var relabelled = _pre is { } made ? dirty.FindAll(i => !made[i]) : dirty;
        _pre = null;
        LastRelabelCount = dirty.Count;
        for (int i = 0; i < dirty.Count && !_activeDirty; i++)
            _activeDirty = hadRegions[i] != _countOf[dirty[i]] > 0;
        if (_activeDirty)
        {
            // Chunks with walkable regions, in index order (keeps dense region ids deterministic). Only a
            // small share of a deep world's chunks: the rest are solid rock or open sky.
            _active.Clear();
            for (int i = 0; i < _nav.Length; i++)
                if (_countOf[i] > 0) _active.Add(i);
            _activeDirty = false;
        }

        // Links into a relabelled chunk must be re-resolved, since its region numbering changed.
        var resolve = new HashSet<int>();
        foreach (int i in relabelled)
        {
            var c = chunks[i].Coord;
            for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (_world.GetChunk(c.X + dx, c.Y + dy, c.Z + dz) is { } n)
                    resolve.Add(_world.ChunkIndex(n.Coord.X, n.Coord.Y, n.Coord.Z));
        }
        if (resolve.Count > 32) Parallel.ForEach(resolve, ResolveLinks); // each writes only its own chunk
        else foreach (int i in resolve) ResolveLinks(i);
        double relabelMs = clock.Elapsed.TotalMilliseconds;
        clock.Restart();

        RebuildComponents();
        LastTimings = $"relabel+resolve {relabelMs:0.00} ms, components {clock.Elapsed.TotalMilliseconds:0.00} ms ({_componentPhases}), {_edgeCount} region edges";
        _built = true;
        Version++;
    }

    // Per-thread scratch for Relabel (it runs in parallel over chunks): labels and links are built here, then stored packed.
    [ThreadStatic] private static ushort[]? t_labels;
    [ThreadStatic] private static List<long>? t_links;
    [ThreadStatic] private static HashSet<long>? t_linkSeen;
    [ThreadStatic] private static Stack<int>? t_stack;
    [ThreadStatic] private static List<(TilePos To, float Cost)>? t_moves;

    private void Relabel(int chunkIndex)
    {
        if (_pre is { } pre && pre[chunkIndex])
        {
            // Labelled as the world was generated, and nothing that could change its labels has happened since (see Adopt).
            _countOf[chunkIndex] = _nav[chunkIndex]?.RegionCount ?? 0;
            return;
        }
        _nav[chunkIndex] = Label(_world, chunkIndex);
        _countOf[chunkIndex] = _nav[chunkIndex]?.RegionCount ?? 0;
    }

    // ---- Labels made with the world ------------------------------------------------------------------------------
    // World generation labels each band of chunk rows as soon as it and the rows beside it are made (Prelabel), so it can
    // let go of their tiles straight away instead of reading them all again here. A chunk's labels are a function of the
    // tiles, unseen cells, edges and roofs within Pad of it, and every change to those raises ChunkChanged or ChunkRevealed
    // for each chunk whose labels it can touch (the same promise incremental updates keep): so a chunk labelled then and
    // not named by either event since has exactly the labels labelling it now would give.

    /// <summary>Labels made as the world was generated (see <see cref="Prelabel"/>), and which of them still hold.</summary>
    internal sealed class Prelabels
    {
        internal readonly ChunkNav?[] Nav;
        internal readonly bool[] Done;
        internal int ResolvedRows, PackedRows; // chunk rows whose region links are resolved; whose labels are packed (see Prelabel)
        private readonly VoxelWorld _world;
        private bool _attached;

        internal Prelabels(VoxelWorld world)
        {
            _world = world;
            Nav = new ChunkNav?[world.Chunks.Count];
            Done = new bool[Nav.Length];
            world.ChunkChanged += Forget;
            world.ChunkRevealed += Forget;
            _attached = true;
        }

        private void Forget(int chunkIndex) => Done[chunkIndex] = false;

        internal void Detach()
        {
            if (!_attached) return;
            _world.ChunkChanged -= Forget;
            _world.ChunkRevealed -= Forget;
            _attached = false;
        }
    }

    /// <summary>
    /// World generation: labels every chunk in chunk rows <paramref name="cy0"/>..<paramref name="cy1"/> (exclusive) into
    /// <paramref name="into"/>. The rows beside them must be generated already (labels read Pad tiles round a chunk). Then
    /// resolves the region links of every row whose neighbours are labelled now, and packs the rows no link left to resolve
    /// reads (lossless: they read back as they were): a new world's labels were a gigabyte at 12288 while its water settled,
    /// and the first <see cref="Update"/> unpacked every one of them to resolve links it can now leave alone.
    /// </summary>
    internal static void Prelabel(VoxelWorld world, Prelabels into, int cy0, int cy1)
    {
        int cw = world.ChunksX, cz = world.ChunksZ, ch = world.ChunksY;
        if (cy1 > cy0)
            Parallel.For(0, (cy1 - cy0) * cw, k =>
            {
                int cy = cy0 + k / cw, cx = k % cw;
                for (int z = 0; z < cz; z++)
                {
                    int i = world.ChunkIndex(cx, cy, z);
                    into.Nav[i] = Label(world, i);
                    into.Done[i] = true;
                }
            });
        bool last = cy1 >= ch;
        // Links of a row read the labels of the rows beside it; packing must wait until nothing will read them unpacked
        // (Pack isn't safe beside a reader of the same chunk): each step is a parallel pass with nothing else running.
        int resolveTo = last ? ch : cy1 - 1, packTo = last ? ch : resolveTo - 1;
        void Rows(int from, int to, Action<int> each)
        {
            if (to > from) Parallel.For(from * cw, to * cw, k => { for (int z = 0; z < cz; z++) each(world.ChunkIndex(k % cw, k / cw, z)); });
        }
        Rows(into.ResolvedRows, resolveTo, i => Resolve(world, into.Nav, i));
        into.ResolvedRows = Math.Max(into.ResolvedRows, resolveTo);
        Rows(into.PackedRows, packTo, i => into.Nav[i]?.Pack());
        into.PackedRows = Math.Max(into.PackedRows, packTo);
    }

    // While the first Update hasn't run: which chunks' labels (in _nav, adopted) were made with the world and still hold.
    private bool[]? _pre;

    /// <summary>Takes the labels made as the world was generated; the first <see cref="Update"/> labels only the rest.</summary>
    internal void Adopt(Prelabels pre)
    {
        pre.Detach();
        if (_built) return;
        Array.Copy(pre.Nav, _nav, _nav.Length);
        _pre = pre.Done;
    }

    private static ChunkNav? Label(VoxelWorld world, int chunkIndex)
    {
        var chunk = world.Chunks[chunkIndex];

        // Fully solid chunks have no open cells (stairs are open, so they don't count as solid); empty chunks
        // (no stairs either) above chunks with nothing solid have no floors.
        if (chunk.SolidCount + chunk.UnseenCells == Chunk.Size * Chunk.Size * Chunk.Size) return null; // unseen cavern air is rock until found
        var c = chunk.Coord;
        if (chunk.NonAirCount == 0 && (world.GetChunk(c.X, c.Y, c.Z - 1)?.SolidCount ?? 0) == 0) return null;

        var o = chunk.Origin;
        // As known: unseen cavern floors are not standable (no one can reach them, and labelling every cavern chunk cost
        // ~100 MB on a big map); a breach reveals and relabels them.
        var box = TileBox.CaptureSeen(world, o.X - Pad, o.Y - Pad, o.Z - Pad,
            Chunk.Size + 2 * Pad, Chunk.Size + 2 * Pad, Chunk.Size + 2 * Pad);

        var labels = t_labels ??= new ushort[Chunk.Volume];
        Array.Clear(labels);
        var links = t_links ??= new List<long>();
        links.Clear();
        var seen = t_linkSeen ??= new HashSet<long>();
        seen.Clear();
        var stack = t_stack ??= new Stack<int>();
        var moves = t_moves ??= new List<(TilePos To, float Cost)>(12);
        int regions = 0;

        for (int lz = 0; lz < Chunk.Size; lz++)
        for (int ly = 0; ly < Chunk.Size; ly++)
        for (int lx = 0; lx < Chunk.Size; lx++)
        {
            int seed = Chunk.Index(lx, ly, lz);
            if (labels[seed] != 0) continue;
            if (!Movement.IsStandable(box, new TilePos(o.X + lx, o.Y + ly, o.Z + lz))) continue;

            ushort region = (ushort)++regions;
            labels[seed] = region;
            stack.Push(seed);
            while (stack.TryPop(out int cell))
            {
                var p = new TilePos(o.X + (cell & Chunk.Mask), o.Y + ((cell >> Chunk.Shift) & Chunk.Mask), o.Z + (cell >> (2 * Chunk.Shift)));
                Movement.GetMoves(box, p, moves);
                foreach (var (q, _) in moves)
                {
                    int qx = q.X - o.X, qy = q.Y - o.Y, qz = q.Z - o.Z;
                    if ((uint)qx < Chunk.Size && (uint)qy < Chunk.Size && (uint)qz < Chunk.Size)
                    {
                        int qi = Chunk.Index(qx, qy, qz);
                        if (labels[qi] != 0) continue;
                        labels[qi] = region;
                        stack.Push(qi);
                    }
                    else
                    {
                        // Once per (region, cell): several cells of a region step into the same cell outside (a third
                        // to a half of these were repeats). The first time is kept, so the links resolve in the same order.
                        long link = (long)region << 48 | (((long)q.Z * world.Depth + q.Y) * world.Width + q.X);
                        if (seen.Add(link)) links.Add(link);
                    }
                }
            }
        }

        if (regions == 0) return null;
        var nav = new ChunkNav { RegionCount = regions, CellLinks = links.ToArray() };
        if (regions == 1)
        {
            nav.Bits = new ulong[Chunk.Volume / 64];
            for (int i = 0; i < labels.Length; i++)
                if (labels[i] != 0) nav.Bits[i >> 6] |= 1UL << (i & 63);
        }
        else if (regions <= byte.MaxValue)
        {
            nav.Labels8 = new byte[Chunk.Volume];
            for (int i = 0; i < labels.Length; i++) nav.Labels8[i] = (byte)labels[i];
        }
        else nav.Labels16 = (ushort[])labels.Clone();
        return nav;
    }

    private void ResolveLinks(int chunkIndex) => Resolve(_world, _nav, chunkIndex);

    /// <summary>A chunk's region links from its cell links and the labels of the chunks they lead into (writes only its own).</summary>
    private static void Resolve(VoxelWorld world, ChunkNav?[] navs, int chunkIndex)
    {
        var nav = navs[chunkIndex];
        if (nav is null) return;
        if (nav.Links.Length == 0)
        {
            nav.RegionLinks = [];
            return;
        }
        var seen = new HashSet<long>();
        var resolved = new List<Link>();
        foreach (long packed in nav.Links)
        {
            ushort from = (ushort)(packed >> 48);
            long cell = packed & ((1L << 48) - 1);
            long x = cell % world.Width, rest = cell / world.Width;
            long y = rest % world.Depth, z = rest / world.Depth;
            int other = world.ChunkIndex((int)x >> Chunk.Shift, (int)y >> Chunk.Shift, (int)z >> Chunk.Shift);
            if (navs[other] is not { } target) continue;
            ushort region = (ushort)target.Label(Chunk.Index((int)x & Chunk.Mask, (int)y & Chunk.Mask, (int)z & Chunk.Mask));
            if (region == 0) continue; // the target stopped being standable; this link is stale
            if (seen.Add(((long)other << 32) | ((long)region << 16) | from)) resolved.Add(new Link(from, region, other));
        }
        nav.RegionLinks = resolved.ToArray();
    }


    // ---- Packing far chunks' labels -----------------------------------------------------------------------------
    // Labels and cell links of chunks far from everyone are read rarely (a path or a reach test that far, a neighbour
    // relabelled), so they are kept compressed (ChunkNav.Pack, Brotli) and come back as they were when read: lossless,
    // nothing to redo, whatever the world does meanwhile. Region links (every rebuild reads them) stay as they are.

    private int _packCursor;

    /// <summary>Chunks whose labels are packed (diagnostics).</summary>
    public int PackedChunks
    {
        get
        {
            int n = 0;
            foreach (var nav in _nav) if (nav?.Packed != null) n++;
            return n;
        }
    }

    /// <summary>
    /// Packs the labels of the chunks in up to <paramref name="columns"/> chunk columns (a slice of the map, from where the last
    /// call stopped) that <paramref name="keep"/> doesn't keep. Main thread, between updates.
    /// </summary>
    public void PackFar(Func<int, int, bool> keep, int columns)
    {
        int cw = _world.ChunksX, n = cw * _world.ChunksY;
        for (int k = 0; k < Math.Min(columns, n); k++)
        {
            int col = _packCursor;
            _packCursor = col + 1 == n ? 0 : col + 1;
            if (keep(col % cw, col / cw)) continue;
            for (int cz = 0; cz < _world.ChunksZ; cz++)
                _nav[_world.ChunkIndex(col % cw, col / cw, cz)]?.Pack();
        }
    }

    // Reused across updates: these get large on big maps, and reallocating them every update would put
    // multi-megabyte arrays on the large object heap and trigger full GCs.
    private int[] _queue = [];
    private int[] _edgeA = [], _edgeB = [];
    private int[] _regionChunk = [];
    private readonly int[] _baseOf, _countOf; // per chunk index: dense id of its first region; region count (kept by Relabel)

    private string _componentPhases = "";

    private void RebuildComponents()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int total = 0;
        int edgeCount = 0;
        foreach (int c in _active)
        {
            var nav = _nav[c]!;
            nav.DenseBase = total;
            _baseOf[c] = total;
            total += nav.RegionCount;
            edgeCount += nav.RegionLinks.Length;
        }
        RegionCount = total;

        Grow(ref _queue, total);
        Grow(ref _componentOfRegion, total);
        Grow(ref _regionChunk, total);
        foreach (int c in _active)
            for (int r = 0; r < _nav[c]!.RegionCount; r++) _regionChunk[_nav[c]!.DenseBase + r] = c;
        Grow(ref _edgeA, edgeCount);
        Grow(ref _edgeB, edgeCount);
        double tPrep = sw.Elapsed.TotalMilliseconds;

        int edges = 0;
        var baseOf = _baseOf;
        var countOf = _countOf;
        foreach (int c in _active)
        {
            int baseA = baseOf[c] - 1;
            foreach (var link in _nav[c]!.RegionLinks)
            {
                if (link.Region > countOf[link.Other]) continue; // defensive: stale link to a relabelled chunk
                _edgeA[edges] = baseA + link.From;
                _edgeB[edges] = baseOf[link.Other] + link.Region - 1;
                edges++;
            }
        }
        double tEdges = sw.Elapsed.TotalMilliseconds;
        BuildRegionGraph(total, edges);
        double tGraph = sw.Elapsed.TotalMilliseconds;

        // Components: breadth-first over the region graph, numbered in order of their lowest region id.
        // Linear in regions + edges (union-find with naive linking built long chains and was ~5x slower).
        var comp = _componentOfRegion;
        Array.Fill(comp, -1, 0, total);
        var queue = _queue;
        int components = 0;
        for (int i = 0; i < total; i++)
        {
            if (comp[i] >= 0) continue;
            int id = components++, head = 0, tail = 0;
            comp[i] = id;
            queue[tail++] = i;
            while (head < tail)
            {
                int r = queue[head++];
                for (int k = _adjStart[r]; k < _adjStart[r + 1]; k++)
                {
                    int n = _adj[k];
                    if (comp[n] >= 0) continue;
                    comp[n] = id;
                    queue[tail++] = n;
                }
            }
        }
        ComponentCount = components;
        _componentPhases = $"prep {tPrep:0.00}, edges {tEdges - tPrep:0.00}, graph {tGraph - tEdges:0.00}, bfs {sw.Elapsed.TotalMilliseconds - tGraph:0.00}";
    }

    private static void Grow(ref int[] array, int size)
    {
        if (array.Length < size) array = new int[Math.Max(size, array.Length * 3 / 2)];
    }

    private long CellKey(TilePos p) => ((long)p.Z * _world.Depth + p.Y) * _world.Width + p.X;

    // ---- Region graph (for hierarchical pathfinding) ---------------------------------------------------

    private int[] _adjStart = [0];
    private int[] _adj = [];

    /// <summary>
    /// Region id (dense, valid until the next <see cref="Update"/>) of a standable tile, or -1. Regions are
    /// connected pieces of walkable space within one chunk; adjacent regions share at least one legal move.
    /// </summary>
    public int RegionOf(TilePos p)
    {
        if (!_world.InBounds(p)) return -1;
        var nav = _nav[_world.ChunkIndex(p.X >> Chunk.Shift, p.Y >> Chunk.Shift, p.Z >> Chunk.Shift)];
        if (nav is null) return -1;
        int label = nav.Label(Chunk.Index(p.X & Chunk.Mask, p.Y & Chunk.Mask, p.Z & Chunk.Mask));
        return label == 0 ? -1 : nav.DenseBase + label - 1;
    }

    /// <summary>
    /// Regions a path from <paramref name="start"/> to any of <paramref name="goals"/> can stay within: the
    /// fewest-hops chain of regions between them (breadth-first over the region graph), widened by one ring
    /// of neighbouring regions so the tile-level path isn't forced through awkward squeezes. Every region on
    /// the chain links to the next with a real move, so a path inside the corridor always exists.
    /// Returns null if no goal region is reachable.
    /// </summary>
    public HashSet<int>? Corridor(TilePos start, IEnumerable<TilePos> goals)
    {
        var chain = RegionChain(start, goals);
        if (chain is null) return null;
        return Widen(chain, 0, chain.Count);
    }

    /// <summary>Regions <paramref name="from"/>..<paramref name="to"/> (exclusive) of a chain plus their neighbours.</summary>
    public HashSet<int> Widen(List<int> chain, int from, int to)
    {
        var corridor = new HashSet<int>();
        for (int k = from; k < to; k++)
        {
            int r = chain[k];
            corridor.Add(r);
            for (int i = _adjStart[r]; i < _adjStart[r + 1]; i++) corridor.Add(_adj[i]);
        }
        return corridor;
    }

    /// <summary>
    /// The fewest-hops chain of regions from <paramref name="start"/>'s region to the nearest region holding one
    /// of <paramref name="goals"/> (breadth-first over the region graph), start first. Null if none is reachable.
    /// </summary>
    public List<int>? RegionChain(TilePos start, IEnumerable<TilePos> goals)
    {
        int from = RegionOf(start);
        if (from < 0) return null;
        var goalRegions = new HashSet<int>();
        foreach (var g in goals)
        {
            int r = RegionOf(g);
            if (r >= 0) goalRegions.Add(r);
        }
        if (goalRegions.Count == 0) return null;

        var parent = new Dictionary<int, int> { [from] = -1 };
        var queue = new Queue<int>([from]);
        int end = -1;
        while (queue.TryDequeue(out int r))
        {
            if (goalRegions.Contains(r)) { end = r; break; }
            for (int i = _adjStart[r]; i < _adjStart[r + 1]; i++)
                if (parent.TryAdd(_adj[i], r)) queue.Enqueue(_adj[i]);
        }
        if (end < 0) return null;

        var chain = new List<int>();
        for (int r = end; r >= 0; r = parent[r]) chain.Add(r);
        chain.Reverse();
        return chain;
    }

    private int[] _fill = [];

    /// <summary>Tile-space bounding box (inclusive min, exclusive max) of the chunks containing these regions.</summary>
    public (TilePos Min, TilePos Max) RegionBounds(IEnumerable<int> regions)
    {
        int x0 = int.MaxValue, y0 = int.MaxValue, z0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue, z1 = int.MinValue;
        foreach (int r in regions)
        {
            var c = _world.Chunks[_regionChunk[r]].Coord;
            x0 = Math.Min(x0, c.X); y0 = Math.Min(y0, c.Y); z0 = Math.Min(z0, c.Z);
            x1 = Math.Max(x1, c.X); y1 = Math.Max(y1, c.Y); z1 = Math.Max(z1, c.Z);
        }
        return (new TilePos(x0 << Chunk.Shift, y0 << Chunk.Shift, z0 << Chunk.Shift),
                new TilePos((x1 + 1) << Chunk.Shift, (y1 + 1) << Chunk.Shift, (z1 + 1) << Chunk.Shift));
    }

    /// <summary>Compressed adjacency lists (CSR) over dense region ids, both directions, from the edge buffers.
    /// Duplicate edges are harmless for BFS.</summary>
    private void BuildRegionGraph(int regions, int edgeCount)
    {
        Grow(ref _adjStart, regions + 1);
        Grow(ref _fill, regions + 1);
        Grow(ref _adj, edgeCount * 2);
        var start = _adjStart;
        Array.Clear(start, 0, regions + 1);
        for (int e = 0; e < edgeCount; e++)
        {
            start[_edgeA[e] + 1]++;
            start[_edgeB[e] + 1]++;
        }
        for (int i = 0; i < regions; i++) start[i + 1] += start[i];
        Array.Copy(start, _fill, regions + 1);
        for (int e = 0; e < edgeCount; e++)
        {
            _adj[_fill[_edgeA[e]]++] = _edgeB[e];
            _adj[_fill[_edgeB[e]]++] = _edgeA[e];
        }
        _edgeCount = edgeCount;
    }

    private int _edgeCount;

    /// <summary>
    /// Everything the labelling holds, as one number (the generation bench: an optimization must leave it alone). Reads
    /// labels and links as they are logically, packed or not.
    /// </summary>
    internal ulong Fingerprint()
    {
        ulong h = 1469598103934665603UL;
        void Add(long v) => h = (h ^ (ulong)v) * 1099511628211UL ^ (h >> 29);
        Add(RegionCount);
        Add(ComponentCount);
        for (int c = 0; c < _nav.Length; c++)
        {
            if (_nav[c] is not { } nav) continue;
            Add(c);
            Add(nav.RegionCount);
            Add(nav.DenseBase);
            for (int i = 0; i < Chunk.Volume; i++)
                if (nav.Label(i) is var l and not 0) Add(((long)i << 16) | (uint)l);
            foreach (long link in nav.Links) Add(link);
            foreach (var link in nav.RegionLinks) Add(((long)link.Other << 32) | ((long)link.Region << 16) | link.From);
        }
        for (int r = 0; r < RegionCount; r++) Add(_componentOfRegion[r]);
        return h;
    }

    /// <summary>Forgets the labelling: the next <see cref="Update"/> labels the whole world from scratch (a loaded snapshot does; a settling game only updates: kept up to date, the labelling is already what this gives).</summary>
    internal void Reset()
    {
        _built = false;
        _pre = null;
        _changed.Clear();
        _activeDirty = true;
    }
}
