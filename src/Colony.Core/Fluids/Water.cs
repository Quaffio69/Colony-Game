using Colony.Core.World;

namespace Colony.Core.Fluids;

/// <summary>
/// Water as shallow-water flow over the terrain, column by column (the approach of city builders' water), extended
/// to stacked open spaces so caves and tunnels hold water too.
/// <para>
/// Every map column is a list of <em>spans</em>: vertical runs of open cells resting on solid ground (the open
/// sky above the surface, a tunnel, a cave). A span holds a continuous depth of water sitting on its floor, so a
/// water surface is a smooth height, not whole cells. Water moves sideways between spans of neighbouring columns
/// whose open ranges overlap, through "virtual pipes" driven by the difference in water surface height
/// (clipped to the shared window, so water pours over a lip and down into a lower neighbour: waterfalls, filling
/// a pit, flooding a tunnel). Each pipe's flow keeps most of last step's (momentum, so rivers carry real volume)
/// and is scaled down if a span would give more than it holds. A pipe's pull grows with the depth of water at
/// the window, so deep channels carry more than thin films. Water in flooded regions (spans full to their ceilings)
/// is under pressure and moves as one pipe between its open ends (see <see cref="Pressurize"/>).
/// </para>
/// <para>
/// Steps are two passes over 16x16-column blocks (chunk columns): every span's outflows from the previous state,
/// then every span's new volume from its outflows and its neighbours' outflows towards it. Each pass writes only
/// its own block, so blocks run in parallel and the result is deterministic. Only awake blocks step: a block
/// sleeps once its water has been still for a while (still lakes cost nothing) and wakes when water flows in, its
/// terrain changes, or something adds water. Water reaching a map-border column leaves the world; springs keep
/// adding until their span's surface reaches their level.
/// </para>
/// Public amounts are in thousandths of a cell (<see cref="Full"/> = one full cell), as callers think in cells.
/// </summary>
public sealed class Water
{
    /// <summary>One full cell, in the units of every public amount.</summary>
    public const int Full = 1000;
    /// <summary>A cell holding less than this counts as dry.</summary>
    public const int MinMass = 4;
    /// <summary>A placed spring keeps its span's surface up to this many levels above its cell's floor...</summary>
    public const int SpringHead = 1;
    /// <summary>...adding at most this much per step.</summary>
    public const int SpringRate = 100;
    /// <summary>How deep generated rivers start (fraction of their channel); the settle finds their flowing depth.</summary>
    public const float RiverFill = 0.8f;

    /// <summary>One level of water in one column, internally (fixed point, so steps are exact and deterministic).</summary>
    internal const int U = 1 << 16;
    /// <summary>Less than this in a span that nothing flows into dries up.</summary>
    private const int Dry = U / 256;
    // A pipe's flow keeps FrictionKeep/FrictionDiv of last step's and gains 1/Accel of the head difference (times
    // the depth at the window, up to a level). Accel must stay above 4 (sides): at 4 a span can give its whole
    // excess away in one step and alternate columns ping-pong.
    private const int FrictionKeep = 31, FrictionDiv = 32, Accel = 5;
    /// <summary>Flows smaller than this stop (still water settles exactly and sleeps).</summary>
    private const int MinFlow = U / 4096;
    /// <summary>A block whose spans change by less than this per step, with nothing flowing, is still...</summary>
    private const int StillDelta = U / 2048;
    /// <summary>...and no span sends more than this a step (a lake a river crosses barely moves; it sleeps and wakes as water arrives).</summary>
    private const int SleepFlow = U / 256;
    /// <summary>...and sleeps after this many still steps.</summary>
    private const int QuietSteps = 20;
    /// <summary>Neighbouring spans a span keeps a pipe to per side (a cliff face beside a tunnel and the sky).</summary>
    private const int Links = 2;
    private const int Slots = 4 * Links;

    /// <summary>A block's outflows as the old layout had them, eight slots a span (side * Links + k): what saves and packs hold.</summary>
    private static int[] OutEight(int[] o, int[]? o2, int[]? into = null)
    {
        var e = into ?? new int[o.Length * Links];
        for (int i = 0; i < o.Length; i++)
        {
            e[i * Links] = o[i];
            e[i * Links + 1] = o2 == null ? 0 : o2[i];
        }
        return e;
    }


    /// <summary>A block's outflows from the old layout (a pack's or a save's; null: none): all none as <see cref="Block.OutZero"/>.</summary>
    private static void SetOut(Block b, int[]? eight)
    {
        b.OutZero = eight != null && eight.Length == Math.Max(b.Spans, 1) * Slots && !eight.AsSpan().ContainsAnyExcept(0);
        (b.Out, b.Out2) = eight == null || b.OutZero ? (null, null) : OutFromEight(eight);
    }

    /// <summary>The other way (see <see cref="OutEight"/>): the second pipes' outflows only if one isn't none.</summary>
    private static (int[] Out, int[]? Out2) OutFromEight(int[] e)
    {
        var o = new int[e.Length / Links];
        int[]? o2 = null;
        for (int i = 0; i < o.Length; i++)
        {
            o[i] = e[i * Links];
            if (e[i * Links + 1] != 0) (o2 ??= new int[o.Length])[i] = e[i * Links + 1];
        }
        return (o, o2);
    }

    private sealed class Block
    {
        public readonly int Index, X0, Y0;
        public readonly bool Border;
        public ushort[] Start = new ushort[Chunk.Size * Chunk.Size + 1]; // spans of local column c: Start[c]..Start[c+1] (a block holds at most 256 * Height / 2 spans)
        public short[] Floor = [], Ceil = [];
        public int[] Vol = [];
        // Pipes, per span and side (s * 4 + side): each span's first pipe on each side in Link and Out, the second (k = 1: a cliff
        // face beside a tunnel and the sky) in Link2 and Out2, which a block holds only once one of its spans has one (a sixth of
        // the spans of a new world's water; they were all eight slots of every span, half the memory of its settling).
        public int[]? Out;              // outflow this step through each first pipe
        public int[]? Out2;             // ...and each second pipe (null: all none); the same length as Out
        public bool OutZero;            // stepping with nothing flowing yet: Out reads as all none (made when something first flows)
        public int[] Link = [];         // the span each first pipe leads to (see BuildLinks), or -1
        public int[] Link2 = [];        // ...each second pipe (empty: none)
        public ushort[] Sill = [];      // per span and slot: the level water must reach to pass (thin walls on the edge; see SillOf)
        public bool LinksValid;
        public bool[] Confined = [];    // per span: part of a flooded region this step (see Pressurize); empty until one reaches the block
        public int[] Press = [];        // per span: that region's head (units), while Confined
        public bool HasFull;            // some span is full to its ceiling (a flooded region may start here)
        public int[] FlowX = [], FlowY = []; // per span: net flow last step (for drawing, wheels)
        public int[] NewVol = [];
        public int[] Shown = [];        // per span: the volume views last drew (see Apply)
        public bool Awake, Prepared, NeedsSpans = true, Changed, Received, Held;
        public int Quiet, Version, Wet;
        public long Drained, Evaporated;
        public long FromFrozen, ToFrozen; // this step, across the edge of the live water (transient: folded into the books in Finish)
        public long SeaIn; // this step, water the sea at the map edge gave back (transient, like FromFrozen)
        public int Visited;
        /// <summary>Packed (see <see cref="Water.Pack"/>): everything but the spans holding nothing; the arrays above are empty meanwhile.</summary>
        public byte[]? Pack;
        public long PackVol; // its water while packed (Total)

        public Block(int index, int x0, int y0, bool border)
        {
            Index = index;
            (X0, Y0) = (x0, y0);
            Border = border;
        }

        public int Spans => Floor.Length;
    }

    private readonly VoxelWorld _world;
    private readonly Block?[] _blocks;
    private readonly int _bw, _bd;
    private readonly int[] _sideStep; // block index step towards each side (+x, -x, +y, -y)
    private readonly SortedSet<int> _wet = new();
    private readonly HashSet<int> _dirty = new();
    private readonly SortedSet<int> _fullBlocks = new(); // blocks with a span full to its ceiling (see Pressurize)
    // Who is in _wet and _fullBlocks, by block: the steps ask of every block they touch whether it stays (an add or remove on a
    // sorted set costs a search even when it changes nothing: seconds of a big world's settling). Kept with the sets.
    private readonly bool[] _inWet, _inFull;
    private bool WetAdd(int bi) { if (_inWet[bi]) return false; _inWet[bi] = true; _wet.Add(bi); return true; }
    private bool WetRemove(int bi) { if (!_inWet[bi]) return false; _inWet[bi] = false; _wet.Remove(bi); return true; }
    private void FullAdd(int bi) { if (!_inFull[bi]) { _inFull[bi] = true; _fullBlocks.Add(bi); } }
    private void FullRemove(int bi) { if (_inFull[bi]) { _inFull[bi] = false; _fullBlocks.Remove(bi); } }
    private readonly List<(Block B, int S)> _confined = new();
    private List<Block> _awake = new();
    private readonly List<Block> _prepared = new();
    private readonly Dictionary<TilePos, (int Rate, int Limit)> _springs = new();
    private long _drained, _sourced, _evaporated;
    /// <summary>Water that seeped away so far (thousandths of a cell), see <see cref="Seepage"/>.</summary>
    public long Evaporated => _evaporated * Full / U;
    /// <summary>
    /// Water standing above its column's natural level (<see cref="FillFromTerrain"/>: just under a lake's shore or a
    /// river's bank, or the ground on land) loses this much a step, about a level per six minutes of game time.
    /// Rivers feed lakes faster than some outlets can pass; without this a lake would rise forever and flood the land
    /// around it. It's nothing to a fed reservoir behind a dam, and water in a dug-out pit (below the old ground) is
    /// never touched.
    /// </summary>
    private const int Seepage = U / 2048;
    private Procedural.Terrain? _terrain; // the natural water surface per column comes from it (NaturalAt), see FillFromTerrain
    private long _seaTop;     // the sea's surface (units over z = 0), or 0 without a sea: map-edge sea columns hold it
    private int _seaNatural;  // the natural surface (NaturalAt) of a sea column (how an edge column is known to be sea)
    /// <summary>Water springs have added so far (thousandths of a cell): with <see cref="Total"/> and <see cref="Drained"/>, the books balance.</summary>
    public long Sourced => _sourced * Full / U;

    public Water(VoxelWorld world)
    {
        _world = world;
        _bw = world.ChunksX;
        _bd = world.ChunksY;
        _sideStep = [1, -1, _bw, -_bw];
        _blocks = new Block?[_bw * _bd];
        _inWet = new bool[_blocks.Length];
        _inFull = new bool[_blocks.Length];
        world.ChunkChanged += ci =>
        {
            Join(); // a step in flight finishes on the old shape (as if the change came just after it)
            int col = ci % (_bw * _bd);
            if (_blocks[col] is not null) _dirty.Add(col);
            if (_ahead != null) _ahead[col] = null; // (read ahead from the ground as it was)
        };
        // Ground about to change under a packed block: unpack it from the spans the world still has (see Pack).
        world.ColumnChanging += bi =>
        {
            if (_blocks[bi] is { Pack: not null } b)
            {
                Join();
                Open(b);
            }
        };
        // A cavern breached: its lake (drawn dry while unseen, see Span) shows. Only views read the versions.
        world.ChunkRevealed += ci =>
        {
            if (_blocks[ci % (_bw * _bd)] is { } b)
            {
                Join();
                b.Version++;
                Version++;
            }
        };
    }

    /// <summary>Increments whenever any water surface visibly changes (for views).</summary>
    public int Version { get; private set; }
    public long Steps { get; private set; }
    public string Timings { get; private set; } = "";
    /// <summary>Main-thread ms spent so far in each part of a step (diagnostics: the profile bench): rebuild, pressure,
    /// packing, the live/frozen split, preparing, links, finish.</summary>
    public readonly double[] StepMs = new double[7];
    public static readonly string[] StepParts = ["rebuild", "pressure", "pack", "split", "prepare", "links", "finish"];

    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    private static double Sw() => Clock.Elapsed.TotalMilliseconds;
    /// <summary>Spans stepped by the last step (diagnostics).</summary>
    public int LastStepCells { get; private set; }
    public int AwakeChunks => _awake.Count + _frozenAwake.Count;
    public int WetChunks => _wet.Count;
    /// <summary>Water that left the world over its border so far (thousandths of a cell).</summary>
    public long Drained => _drained * Full / U;
    public IReadOnlyCollection<TilePos> Springs => _springs.Keys;

    // ---- Queries --------------------------------------------------------------------------------------

    /// <summary>How full a cell is (0..<see cref="Full"/>): the part of it below its span's water surface.</summary>
    public int MassAt(int x, int y, int z)
    {
        if (!Locate(x, y, z, out var c)) return 0;
        long surface = (long)c.Floor * U + c.Vol;
        return (int)(Math.Clamp(surface - (long)z * U, 0, U) * Full / U);
    }

    public int MassAt(TilePos p) => MassAt(p.X, p.Y, p.Z);
    public bool IsWet(TilePos p) => MassAt(p) >= MinMass;
    /// <summary>A cell's water in sevenths (DF-style 1..7, 0 = dry): any wet cell (<see cref="MinMass"/>+) reads at least 1, so a
    /// thin film (a sheet spreading over flat ground towards the map's draining border) doesn't read as "0/7".</summary>
    public int Level(TilePos p) => MassAt(p) is var m and >= MinMass ? Math.Clamp((m * 7 + Full / 2) / Full, 1, 7) : 0;

    /// <summary>Height of the water surface (in levels) in the open space containing the cell, or null if it's dry.</summary>
    public float? SurfaceAt(int x, int y, int z)
    {
        if (!Locate(x, y, z, out var c) || c.Vol < Dry) return null;
        return c.Floor + Math.Min(c.Vol, (c.Ceil - c.Floor) * U) / (float)U;
    }

    /// <summary>
    /// For swimmers (<see cref="Agents.Colonist"/>, Swimming): how deep the water stands over the floor of a cell, in levels
    /// (0 when dry; above 1 when it goes on over the cell), and whether its space is full to the ceiling (no air to come up
    /// to: a drowned tunnel, a flooded room).
    /// </summary>
    public (float Depth, bool Airless) DepthAt(TilePos p)
    {
        if (!Locate(p.X, p.Y, p.Z, out var c) || c.Vol < Dry) return (0f, false);
        long room = (long)(c.Ceil - c.Floor) * U;
        long surface = (long)c.Floor * U + Math.Min(c.Vol, room);
        float depth = (surface - (long)p.Z * U) / (float)U;
        return depth <= 0 ? (0f, false) : (depth, c.Vol >= room - U / 16);
    }

    /// <summary>Whether any water lies in the chunk columns over the box (x, y inclusive): a quick test before a path search
    /// weighs every cell's water.</summary>
    public bool AnyWetIn(int x0, int y0, int x1, int y1)
    {
        int bx0 = Math.Max(0, x0 >> Chunk.Shift), by0 = Math.Max(0, y0 >> Chunk.Shift);
        int bx1 = Math.Min(_bw - 1, x1 >> Chunk.Shift), by1 = Math.Min(_bd - 1, y1 >> Chunk.Shift);
        for (int by = by0; by <= by1; by++)
        for (int bx = bx0; bx <= bx1; bx++)
            if (_inWet[by * _bw + bx]) return true;
        return false;
    }

    /// <summary>
    /// How hard the water in a cell's space is pressed, in levels of head above its ceiling: 0 for open water or a
    /// space not yet full; a flooded tunnel under a lake ten levels above its roof is pressed by about ten.
    /// </summary>
    public float Pressure(TilePos p)
    {
        if (!Locate(p.X, p.Y, p.Z, out var c) || !c.Confined) return 0;
        long over = c.Press - (long)c.Ceil * U;
        return over > 0 ? over / (float)U : 0f;
    }

    /// <summary>Open spans of a column (floor, ceiling, water surface or null), lowest first, for drawing.</summary>
    public int SpanCount(int x, int y)
    {
        if (_blocks[(y >> Chunk.Shift) * _bw + (x >> Chunk.Shift)] is not { NeedsSpans: false } b) return 0;
        if (b.Pack != null) return PackedColumn(b, x, y).N;
        return b.Start[Col(x, y) + 1] - b.Start[Col(x, y)];
    }

    /// <remarks>Water in a cavern nobody has found yet (a cavern lake) draws as dry: unseen cells look like rock.</remarks>
    public (int Floor, int Ceil, float? Surface) Span(int x, int y, int k)
    {
        var b = _blocks[(y >> Chunk.Shift) * _bw + (x >> Chunk.Shift)]!;
        int floor, ceil, vol;
        if (b.Pack != null)
        {
            var pc = PackedColumn(b, x, y);
            (floor, ceil, vol) = (pc.F[k], pc.C[k], pc.V[k]);
        }
        else
        {
            int s = b.Start[Col(x, y)] + k;
            (floor, ceil, vol) = (b.Floor[s], b.Ceil[s], b.Vol[s]);
        }
        return (floor, ceil, vol < Dry || _world.LooksUnseen(x, y, floor) ? null : floor + Math.Min(vol, (ceil - floor) * U) / (float)U);
    }

    /// <summary>
    /// Water pouring over a drop, for drawing: every pipe in the box (columns x0..x1, y0..y1) sending water last step to a
    /// neighbouring span whose surface (or floor, if dry) lies at least <paramref name="minDrop"/> levels below the
    /// sender's surface. The simulation moves that water between the two columns directly, so without this nothing shows
    /// in the air between the lip and where it lands. Read-only; may be read while an async step runs (a frame's tear).
    /// </summary>
    public void Falls(int x0, int y0, int x1, int y1, List<Fall> into, float minDrop = 0.75f, int max = 2000)
    {
        x0 = Math.Max(0, x0); y0 = Math.Max(0, y0);
        x1 = Math.Min(_world.Width - 1, x1); y1 = Math.Min(_world.Depth - 1, y1);
        int minFlow = SleepFlow; // less trickles (and a sleeping block's last flows) show nothing
        for (int by = y0 >> Chunk.Shift; by <= y1 >> Chunk.Shift; by++)
        for (int bx = x0 >> Chunk.Shift; bx <= x1 >> Chunk.Shift; bx++)
        {
            var b = _blocks[by * _bw + bx];
            if (b is null || !b.Awake || b.NeedsSpans || !b.LinksValid || b.Out is not { } o || b.Wet == 0) continue;
            for (int c = 0; c < Chunk.Size * Chunk.Size; c++)
            {
                int x = b.X0 + (c & Chunk.Mask), y = b.Y0 + (c >> Chunk.Shift);
                if (x < x0 || x > x1 || y < y0 || y > y1) continue;
                for (int s = b.Start[c]; s < b.Start[c + 1]; s++)
                {
                    if (b.Vol[s] < Dry) continue;
                    float top = b.Floor[s] + Math.Min(b.Vol[s], (b.Ceil[s] - b.Floor[s]) * U) / (float)U;
                    for (int slot = 0; slot < Slots; slot++)
                    {
                        int pi = s * 4 + slot / Links;
                        int f, l;
                        if ((slot & 1) == 0) (f, l) = (o[pi], b.Link[pi]);
                        else if (b.Link2.Length == 0 || b.Out2 is not { } o2) continue;
                        else (f, l) = (o2[pi], b.Link2[pi]);
                        if (f < minFlow || l < 0) continue;
                        var nb = Across(b, slot, l);
                        int t = l & SpanMask;
                        if (t >= nb.Floor.Length) continue;
                        float bottom = nb.Vol[t] < Dry ? nb.Floor[t] : nb.Floor[t] + Math.Min(nb.Vol[t], (nb.Ceil[t] - nb.Floor[t]) * U) / (float)U;
                        if (top - bottom < minDrop) continue;
                        into.Add(new Fall(x, y, slot / Links, top, bottom, f / (float)U));
                        if (into.Count >= max) return;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Which way and how fast the water in a cell's span moves, for drawing (scaled to about 0..1.5). (0, 0) for still
    /// or no water. Wheels use <see cref="ThroughFlow"/>.
    /// </summary>
    public (float X, float Y) FlowAt(int x, int y, int z)
    {
        if (!Locate(x, y, z, out var c) || c.Vol < Dry) return (0, 0); // (no flows kept: still)
        float depth = Math.Max(c.Vol, U / 4) / (float)U;
        // Exaggerated for the eye: a real current moves a few hundredths of a tile a step.
        const float visual = 10f;
        return (Math.Clamp(c.FlowX * visual / U / depth, -1.5f, 1.5f), Math.Clamp(c.FlowY * visual / U / depth, -1.5f, 1.5f));
    }

    /// <summary>Water passing through a cell's span per step (thousandths of a cell), whichever way: what turns a wheel.</summary>
    public int ThroughFlow(TilePos p)
    {
        if (!Locate(p.X, p.Y, p.Z, out var c)) return 0;
        return (int)(Math.Sqrt((double)c.FlowX * c.FlowX + (double)c.FlowY * c.FlowY) * Full / U);
    }

    /// <summary>All water in the world (thousandths of a cell).</summary>
    public long Total()
    {
        long sum = 0;
        foreach (var b in _blocks)
            if (b is not null)
            {
                sum += b.PackVol;
                foreach (int v in b.Vol) sum += v;
            }
        return sum * Full / U;
    }

    /// <summary>Blocks (chunk columns, <c>cy * ChunksX + cx</c>) holding water, for views.</summary>
    public IEnumerable<int> WetBlockIndices() => _wet;

    /// <summary>Whether a block (a 16x16 chunk column, index by * ChunksX + bx) holds any water (views ask about the blocks near the camera only).</summary>
    public bool IsWetBlock(int block) => (uint)block < (uint)_inWet.Length && _inWet[block];

    /// <summary>Increments whenever a block joins or leaves the wet set (views cache which nearby blocks are wet). Not sim state.</summary>
    public int WetSetVersion { get; private set; }
    /// <summary>Bumped when a block's water surfaces visibly change (or its spans were rebuilt).</summary>
    public int BlockVersion(int block) => _blocks[block]?.Version ?? 0;

    // ---- Changes --------------------------------------------------------------------------------------

    /// <summary>Adds water to the open space containing a cell (negative removes). Returns the amount actually changed.</summary>
    public int Add(TilePos p, int amount)
    {
        Join();
        if (!_world.InBounds(p)) return 0;
        var b = Ensure(p.X >> Chunk.Shift, p.Y >> Chunk.Shift);
        if (!FindIn(b, p.X, p.Y, p.Z, out int s)) return 0;
        long cap = (long)(b.Ceil[s] - b.Floor[s]) * U;
        long now = b.Vol[s];
        long next = Math.Clamp(now + (long)amount * U / Full, 0, cap);
        b.Vol[s] = (int)next;
        Touch(b, visible: true);
        return (int)((next - now) * Full / U);
    }

    /// <summary>
    /// A pump: moves up to <paramref name="amount"/> from the water in <paramref name="from"/>'s space to
    /// <paramref name="to"/>'s, filling that only up to the top of the <paramref name="to"/> cell (less <paramref name="gap"/>, in mass). Returns what moved.
    /// </summary>
    public int Move(TilePos from, TilePos to, int amount, int gap = 0)
    {
        Join();
        if (amount <= 0 || !_world.InBounds(from) || !_world.InBounds(to)) return 0;
        var fb = Ensure(from.X >> Chunk.Shift, from.Y >> Chunk.Shift);
        var tb = Ensure(to.X >> Chunk.Shift, to.Y >> Chunk.Shift);
        if (!FindIn(fb, from.X, from.Y, from.Z, out int fs) || !FindIn(tb, to.X, to.Y, to.Z, out int ts)) return 0;
        long room = (long)(to.Z + 1) * U - (long)gap * U / Full - ((long)tb.Floor[ts] * U + tb.Vol[ts]);
        long n = Math.Min(Math.Min((long)amount * U / Full, fb.Vol[fs]), room);
        if (n <= 0) return 0;
        fb.Vol[fs] -= (int)n;
        tb.Vol[ts] += (int)n;
        Touch(fb, visible: true);
        Touch(tb, visible: true);
        return (int)(n * Full / U);
    }

    /// <summary>
    /// A spring in a cell: adds up to <paramref name="rate"/> a step while its space's water surface is below
    /// <paramref name="head"/> levels above the cell's top (or, given <paramref name="mass"/>, below that much of
    /// the cell itself).
    /// </summary>
    public void AddSpring(TilePos p, int rate = SpringRate, int head = SpringHead, int mass = 0)
    {
        Join();
        if (!_world.InBounds(p) || _springs.ContainsKey(p)) return;
        long limit = mass > 0 ? (long)p.Z * U + (long)mass * U / Full : (long)(p.Z + 1 + head) * U;
        _springs[p] = ((int)((long)Math.Max(1, rate) * U / Full), (int)Math.Min(int.MaxValue, limit));
        Touch(Ensure(p.X >> Chunk.Shift, p.Y >> Chunk.Shift));
    }

    public void RemoveSpring(TilePos p)
    {
        Join();
        _springs.Remove(p);
    }

    /// <summary>
    /// Fills generated rivers and lakes (<see cref="Procedural.Terrain.Water"/>: rivers <see cref="RiverFill"/> of
    /// their channel, lakes to the brim) and puts a spring at each place the terrain says a river gains water
    /// (<see cref="Procedural.Terrain.RiverSources"/>), discharging in proportion to that gain and never raising
    /// its river above the bank. Then <see cref="Settle"/> lets the rivers find their flowing depth.
    /// </summary>
    /// <summary>Natural water surfaces per column (see <see cref="Seepage"/>), from the terrain.</summary>
    private void SetNatural(Procedural.Terrain t)
    {
        _terrain = t;
        _seaTop = t.SeaLevel > 0 ? (long)t.SeaLevel * U + U / 10 : 0;
        _seaNatural = (t.SeaLevel + 1) * U - U / 10;
    }

    /// <summary>Column <paramref name="i"/>'s natural water surface (units): read from the terrain, which the sim keeps anyway,
    /// instead of a map-sized copy (256 MB on 8192).</summary>
    private static int NaturalAt(Procedural.Terrain t, int i) => t.Kind[i] switch
    {
        Procedural.SurfaceKind.LakeBed => (t.Surface[i] + t.Water[i] + 1) * U - U / 10,
        Procedural.SurfaceKind.RiverBed => (t.Surface[i] + t.Water[i] + 2) * U - U / 10,
        _ => (t.Surface[i] + 1) * U + U / 32,
    };

    public void FillFromTerrain(Procedural.Terrain t, int headRadius = 12, int sourceRate = 30)
    {
        int w = t.Width, d = t.Depth;
        // Natural water surfaces: just under a lake's shore or a river's bank (lakes sit at their sill, rivers a
        // level below the bank; see Terrain), or the ground on land. Water above them seeps away (Seepage).
        SetNatural(t);
        if (_ahead == null) // (a new game's world read them as it was made)
        {
            var ahead = new SpansAhead(_world);
            ahead.Read(BlocksPoured(t, _world.Geology, _bw, _bd), 0, _bd);
            Adopt(ahead);
        }
        for (int y = 0; y < d; y++)
        for (int x = 0; x < w; x++)
        {
            int i = y * w + x, depth = t.Water[i];
            if (depth == 0) continue;
            var b = Ensure(x >> Chunk.Shift, y >> Chunk.Shift);
            if (!FindIn(b, x, y, t.Surface[i] + 1, out int s)) continue;
            // Rivers part of their channel; lakes up to their sill (a level below the shore, see Terrain).
            float fill = t.Kind[i] == Procedural.SurfaceKind.RiverBed ? depth * RiverFill : depth - 0.9f;
            b.Vol[s] = Math.Min((int)(fill * U), (b.Ceil[s] - b.Floor[s]) * U);
            Touch(b, visible: true);
        }
        // Lakes in cavern hollows (generator 7 on): still water up to their level, held in by the hollow's rim.
        if (_world.Geology is { } g)
            foreach (var c in g.CavernLakes)
            {
                var b = Ensure(c.X >> Chunk.Shift, c.Y >> Chunk.Shift);
                if (!FindIn(b, c.X, c.Y, c.Floor, out int s) || b.Floor[s] != c.Floor) continue;
                b.Vol[s] = Math.Min((c.Level - c.Floor) * U, (b.Ceil[s] - b.Floor[s]) * U);
                Touch(b, visible: true);
            }
        foreach (var (hx, hy, share) in t.RiverSources)
        {
            int best = -1, bestDist = int.MaxValue;
            for (int dy = -headRadius; dy <= headRadius; dy++)
            for (int dx = -headRadius; dx <= headRadius; dx++)
            {
                int x = hx + dx, y = hy + dy;
                if (x < 0 || y < 0 || x >= w || y >= d) continue;
                int i = y * w + x;
                if (t.Kind[i] != Procedural.SurfaceKind.RiverBed) continue;
                int dist = dx * dx + dy * dy;
                if (dist < bestDist) (best, bestDist) = (i, dist);
            }
            if (best < 0) continue;
            var cell = new TilePos(best % w, best / w, t.Surface[best] + 1);
            int rate = (int)Math.Clamp(sourceRate * share, 2, 4 * SpringRate);
            int brim = t.Water[best] * Full * 9 / 10; // never quite up to the bank
            if (_springs.TryGetValue(cell, out var have)) _springs[cell] = have with { Rate = have.Rate + (int)((long)rate * U / Full) };
            else AddSpring(cell, rate, mass: brim);
        }
    }

    /// <summary>Steps the water <paramref name="steps"/> times (generation: let rivers and lakes find their rest).</summary>
    public void Settle(int steps)
    {
        for (int i = 0; i < steps; i++) Step();
    }

    // ---- Stepping -------------------------------------------------------------------------------------

    /// <summary>Advances the water one step. Cost follows the awake blocks.</summary>
    public void Step() => BeginStep(async: false);

    /// <summary>A step started by <see cref="BeginStep"/> with async is still computing (see <see cref="Join"/>).</summary>
    public bool StepInFlight => _stepping != null;

    private Task? _stepping;
    private readonly List<Block> _unlinked = new();
    private double _tr, _tp, _tq, _t0, _t1, _t2, _t3;
    private int _rebuilt;
    private bool _inPlace; // this step writes next volumes in place (see Apply): it runs on the caller's thread

    /// <summary>
    /// Starts a step. With <paramref name="async"/>, its heavy part (the pipes and volumes of every awake block)
    /// runs on worker threads while the caller goes on: until <see cref="Join"/>, readers see the water as it was
    /// before the step (consistent: the step writes only next volumes and flows), and anything that changes water
    /// (<see cref="Add"/>, <see cref="Move"/>, springs, the world) joins first. The result is exactly the same as
    /// a synchronous step.
    /// </summary>
    public void BeginStep(bool async)
    {
        Join();
        _inPlace = !async;
        DevHooks.Stepping?.Invoke();
        Steps++;
        _tr = Sw();
        _rebuilt = _dirty.Count;
        if (_dirty.Count > 0)
        {
            foreach (int bi in _dirty)
            {
                var b = _blocks[bi]!;
                Rebuild(b);
                Touch(b, visible: true);
                for (int k = 0; k < 4; k++) if (Neighbour(b, k) is { } n) Touch(n);
            }
            _dirty.Clear();
        }
        _tp = Sw();
        if (_fullBlocks.Count > 0 || _confined.Count > 0) Pressurize();
        double tPacked = Sw();
        PackFar();
        _tq = Sw();
        StepMs[0] += _tp - _tr; StepMs[1] += tPacked - _tp; StepMs[2] += _tq - tPacked;
        if (_awake.Count == 0 && _frozenAwake.Count == 0)
        {
            LastStepCells = 0;
            AddSprings();
            return;
        }

        _t0 = Sw();
        // Awake blocks out of everyone's interest wait, frozen (see SetInterest), in _frozenAwake, kept between steps: most
        // of a big map's awake blocks (97k at 12288), so only a change of the live set splits them all again; otherwise
        // only blocks that woke since the last step can join them. Both lists in block order.
        SplitFrozen();
        double tSplit = Sw(); StepMs[3] += tSplit - _t0;
        _released.Clear();
        _released.AddRange(_prepared);
        _prepared.Clear();
        foreach (var b in _awake) Prepare(b);
        CreateFresh();
        _ahead = null; // (read ahead for the pouring and this first step: whatever is left was never needed)
        // Live neighbours of awake blocks (live or frozen: a frozen river keeps feeding the live water it flows into). Of
        // the frozen, only those beside live water have any (_frozenEdge: in the frozen list's order, so the same walk).
        foreach (var list in new[] { _awake, _frozenEdge })
        foreach (var b in list)
        {
            int bx = b.Index % _bw, by = b.Index / _bw;
            if (bx + 1 < _bw && Live(by * _bw + bx + 1)) Prepare(Ensure(bx + 1, by));
            if (bx > 0 && Live(by * _bw + bx - 1)) Prepare(Ensure(bx - 1, by));
            if (by + 1 < _bd && Live((by + 1) * _bw + bx)) Prepare(Ensure(bx, by + 1));
            if (by > 0 && Live((by - 1) * _bw + bx)) Prepare(Ensure(bx, by - 1));
        }
        foreach (var b in _released)
            if (!b.Prepared)
            {
                ReleasePipes(b, keepPipes: HoldPipes);
                if (HoldPipes && !b.Held) { b.Held = true; _held.Add(b); }
            }
        if (_prepared.Count == 0)
        {
            LastStepCells = 0;
            AddSprings();
            return;
        }
        foreach (var b in _awake)
            if (b.Out is null ? !b.OutZero : b.Out.Length < b.Spans * 4) { b.Out = null; b.Out2 = null; b.OutZero = true; } // (all none: made when something flows, see Outflows)
        // Pipes: each block writes only its own (reading its neighbours' spans), so they build in parallel, the same as
        // one by one. Most steps rebuild a handful; the first after generation builds every wet block's (0.5 s at 2048).
        double tPrep = Sw(); StepMs[4] += tPrep - tSplit;
        foreach (var b in _prepared)
            if (!b.LinksValid) _unlinked.Add(b);
        BuildUnlinked();
        _t1 = Sw();
        StepMs[5] += _t1 - tPrep;
        if (async) _stepping = Task.Run(Compute);
        else
        {
            Compute();
            Finish();
        }
    }

    /// <summary>Waits for a step started with async (if any) and applies it. Cheap when none is running.</summary>
    public void Join()
    {
        if (_stepping is not { } running) return;
        _stepping = null;
        running.GetAwaiter().GetResult();
        Finish();
    }

    /// <summary>The parallel part of a step: writes only each block's next volumes, outflows, flows and flags.</summary>
    private void Compute()
    {
        const int parallelThreshold = 8;
        if (_awake.Count < parallelThreshold) foreach (var b in _awake) Outflows(b);
        else Parallel.For(0, _awake.Count, k => Outflows(_awake[k]));
        _t2 = Sw();
        if (_prepared.Count < parallelThreshold) foreach (var b in _prepared) Apply(b);
        else Parallel.For(0, _prepared.Count, k => Apply(_prepared[k]));
        _t3 = Sw();
    }

    /// <summary>The new volumes take over; wet/awake/full sets and versions update; springs add their water.</summary>
    private void Finish()
    {
        double tf = Sw();
        int visited = 0;
        var next = new List<Block>(_awake.Count);
        foreach (var b in _prepared)
        {
            b.Prepared = false;
            visited += b.Visited;
            _drained += b.Drained;
            _evaporated += b.Evaporated;
            _sourced += b.FromFrozen;   // across the edge of the live water (see SetInterest)
            _sourced += b.SeaIn;        // the sea holding its level at the map edge
            b.SeaIn = 0;
            _drained += b.ToFrozen;
            b.FromFrozen = b.ToFrozen = 0;
            b.Drained = 0;
            if (!_inPlace) (b.Vol, b.NewVol) = (b.NewVol, b.Vol);
            if (b.Wet > 0 ? WetAdd(b.Index) : WetRemove(b.Index)) WetSetVersion++;
            if (b.HasFull) FullAdd(b.Index); else FullRemove(b.Index);
            if (b.Changed)
            {
                b.Version++;
                Version++;
            }
            bool moving = b.Received || b.Quiet < QuietSteps;
            if (moving && !b.Awake && b.Wet > 0) { b.Awake = true; b.Quiet = 0; }
            if (b.Awake && (!moving || b.Wet == 0))
            {
                b.Awake = false;
                b.Out = null; // still water has no momentum
                b.Out2 = null;
                b.OutZero = false;
                Array.Clear(b.FlowX);
                Array.Clear(b.FlowY);
            }
            if (b.Awake) next.Add(b);
        }
        FrozenAwake = _frozenAwake.Count; // (kept for the next step: they step again once someone comes near)
        _awake = next;
        StepMs[6] += Sw() - tf;
        LastStepCells = visited;
        Timings = $"rebuild {_tp - _tr:0.00} ({_rebuilt}) pressure {_tq - _tp:0.00} ({_fullBlocks.Count} full blocks, {_confined.Count} confined) " +
                  $"prep {_t1 - _t0:0.00} out {_t2 - _t1:0.00} apply {_t3 - _t2:0.00} finish {Sw() - tf:0.00} ms ({_prepared.Count} prepared)";
        AddSprings();
    }

    private readonly List<Block> _released = new();

    // ---- Interest: water steps only near people ----------------------------------------------------------------
    // Rivers never sleep, so on a big map they were nearly every awake block (12.5k of 27k at 4096: 40 ms a step). Water
    // nobody is near freezes instead: it keeps its volumes, flows and outflows and doesn't step. Where live water meets a
    // frozen block, the frozen block's last outflows keep feeding it and what flows into it leaves (a steady river runs on
    // through the live stretch); that flux counts as sourced and drained. The live set comes from colonists' positions
    // (sim state), so every peer computes the same one, and nothing new is saved.

    private bool[]? _live;
    private List<int> _liveMarked = new();
    private readonly List<Block> _frozenAwake = new();

    /// <summary>
    /// Water steps only in blocks within <paramref name="radius"/> tiles (a square) of one of <paramref name="points"/>; the
    /// rest freezes until someone comes near. Null or empty: every block steps (tools, tests, worlds without people). Set
    /// before each step.
    /// </summary>
    public void SetInterest(IReadOnlyList<TilePos>? points, int radius)
    {
        Join();
        if (points is null || points.Count == 0)
        {
            if (_live != null) _liveVersion++;
            _live = null;
            return;
        }
        int n = _bw * _bd;
        if (_live == null) _liveVersion++;
        _live ??= new bool[n];
        foreach (int i in _liveMarked) _live[i] = false;
        (_liveMarked, _liveMarkedBefore) = (_liveMarkedBefore, _liveMarked);
        _liveMarked.Clear();
        try { MarkInterest(points, radius, n); }
        finally
        {
            // The same blocks marked in the same order (colonists mostly stay in their blocks): the live set is unchanged.
            if (!System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_liveMarked).SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_liveMarkedBefore))) _liveVersion++;
        }
    }

    // Bumped whenever the live set changes (BeginStep splits the frozen blocks off again then).
    private int _liveVersion, _frozenFor = -1;
    private List<int> _liveMarkedBefore = new();
    // Of the frozen awake blocks, those with a live neighbour (in _frozenAwake's order).
    private readonly List<Block> _frozenEdge = new();
    private readonly List<Block> _joining = new();

    /// <summary>
    /// Splits awake blocks out of everyone's interest off into <see cref="_frozenAwake"/> (both lists in block order) and
    /// lists the frozen ones beside live water in <see cref="_frozenEdge"/>. With the live set as at the last split, the
    /// frozen stay frozen (nothing steps them, so nothing puts them to sleep), and only blocks that woke since can join them.
    /// </summary>
    private void SplitFrozen()
    {
        if (_live == null) // everything steps
        {
            if (_frozenAwake.Count > 0) { _awake.AddRange(_frozenAwake); _frozenAwake.Clear(); }
            _frozenEdge.Clear();
            _frozenFor = _liveVersion;
            if (!InOrder(_awake)) _awake.Sort(ByIndex);
            return;
        }
        var live = _live;
        bool again = _frozenFor != _liveVersion;
        if (again)
        {
            _awake.AddRange(_frozenAwake);
            _frozenAwake.Clear();
        }
        _joining.Clear();
        _awake.RemoveAll(b =>
        {
            if (live[b.Index]) return false;
            _joining.Add(b);
            return true;
        });
        if (_joining.Count > 0)
        {
            _frozenAwake.AddRange(_joining);
            if (!InOrder(_frozenAwake)) _frozenAwake.Sort(ByIndex);
        }
        if (!InOrder(_awake)) _awake.Sort(ByIndex);
        if (again || _joining.Count > 0)
        {
            _frozenEdge.Clear();
            foreach (var b in _frozenAwake)
            {
                int bi = b.Index, bx = bi % _bw, by = bi / _bw;
                if (bx + 1 < _bw && live[bi + 1] || bx > 0 && live[bi - 1] || by + 1 < _bd && live[bi + _bw] || by > 0 && live[bi - _bw])
                    _frozenEdge.Add(b);
            }
        }
        _frozenFor = _liveVersion;
    }

    /// <summary>Marks the live blocks round the points (see <see cref="SetInterest"/>).</summary>
    private void MarkInterest(IReadOnlyList<TilePos> points, int radius, int n)
    {
        int r = (radius + Chunk.Mask) >> Chunk.Shift;
        // A square of blocks round each point's block, as a separable dilation over the points' bounding box: a box filter
        // along the rows, then along the columns. Cost follows the area, not the head count (stamping a 49x49 square per
        // colonist was a quarter of a 2500-colonist tick).
        if (_centre is null || _centre.Length != n) { _centre = new bool[n]; _rowHit = new bool[n]; }
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        foreach (var p in points)
        {
            int cx = Math.Clamp(p.X >> Chunk.Shift, 0, _bw - 1), cy = Math.Clamp(p.Y >> Chunk.Shift, 0, _bd - 1);
            _centre[cy * _bw + cx] = true;
            x0 = Math.Min(x0, cx); x1 = Math.Max(x1, cx); y0 = Math.Min(y0, cy); y1 = Math.Max(y1, cy);
        }
        int ax = Math.Max(0, x0 - r), bx1 = Math.Min(_bw - 1, x1 + r), ay = Math.Max(0, y0 - r), by1 = Math.Min(_bd - 1, y1 + r);
        var rowHit = _rowHit!;
        for (int y = y0; y <= y1; y++) // rows holding centres: each block within r of one along the row
        {
            int row = y * _bw, last = int.MinValue / 2;
            for (int x = x0; x <= bx1; x++) // forward: distance to the nearest centre at or left of x
            {
                if (x <= x1 && _centre[row + x]) last = x;
                rowHit[row + x] = x - last <= r;
            }
            last = int.MaxValue / 2;
            for (int x = x1; x >= ax; x--) // backward: or right of x
            {
                if (x >= x0 && _centre[row + x]) last = x;
                if (last - x <= r) rowHit[row + x] = true;
            }
        }
        for (int x = ax; x <= bx1; x++) // columns: each block within r of a row hit
        {
            int last = int.MinValue / 2;
            for (int y = y0; y <= by1; y++)
            {
                if (y <= y1 && rowHit[y * _bw + x]) last = y;
                if (y - last <= r) Mark(y * _bw + x);
            }
            last = int.MaxValue / 2;
            for (int y = y1; y >= ay; y--)
            {
                if (y >= y0 && rowHit[y * _bw + x]) last = y;
                if (last - y <= r) Mark(y * _bw + x);
            }
        }
        for (int y = y0; y <= y1; y++) // scratch back to clear
        {
            int row = y * _bw;
            for (int x = ax; x <= bx1; x++) { _centre[row + x] = false; rowHit[row + x] = false; }
        }
    }

    private void Mark(int i)
    {
        if (_live![i]) return;
        _live[i] = true;
        _liveMarked.Add(i);
    }

    private bool[]? _centre, _rowHit;

    /// <summary>Whether a block steps (see <see cref="SetInterest"/>).</summary>
    private bool Live(int block) => _live is null || _live[block];

    /// <summary>Whether the block (chunk column) holding column (x, y) steps (tests).</summary>
    internal bool LiveAt(int x, int y) => Live((y >> Chunk.Shift) * _bw + (x >> Chunk.Shift));

    /// <summary>Pipes of the blocks in play, counted and weighed (diagnostics: genprint's COLONY_PROBE).</summary>
    public string PipeStats()
    {
        long spans = 0, wetSpans = 0, slots = 0, second = 0, b2 = 0, linkBytes = 0, outBytes = 0, zeroOut = 0, zeroOutSpans = 0, outSpans = 0;
        foreach (var b in _prepared)
        {
            spans += b.Spans;
            for (int s = 0; s < b.Spans; s++) if (b.Vol[s] > 0) wetSpans++;
            foreach (int l in b.Link) if (l >= 0) slots++;
            foreach (int l in b.Link2) if (l >= 0) second++;
            if (b.Link2.Length > 0) b2++;
            linkBytes += (b.Link.Length + b.Link2.Length) * 4L;
            outBytes += ((b.Out?.Length ?? 0) + (b.Out2?.Length ?? 0)) * 4L;
            if (b.Out != null) { outSpans += b.Spans; if (!b.Out.AsSpan().ContainsAnyExcept(0) && (b.Out2 == null || !b.Out2.AsSpan().ContainsAnyExcept(0))) { zeroOut++; zeroOutSpans += b.Spans; } }
        }
        return $"prepared {_prepared.Count} blocks, {spans} spans, {wetSpans} wet; links {slots} first, {second} second (in {b2} blocks); links {linkBytes >> 20} MB, outflows {outBytes >> 20} MB; still: {zeroOut} blocks of {zeroOutSpans} spans of {outSpans} with outflows";
    }

    public string MemoryByState()
    {
        var sum = new Dictionary<string, (int N, long Spans, long Bytes)>();
        foreach (var b in _blocks)
        {
            if (b is null) continue;
            string k = b.Pack != null ? (b.Awake ? "packed awake" : b.Wet > 0 ? "packed wet" : "packed dry") : b.Awake ? (Live(b.Index) ? "awake live" : NearLive(b.Index) ? "awake frozen edge" : "awake frozen far")
                : b.Wet > 0 ? (NearLive(b.Index) ? "asleep wet near" : "asleep wet far") : "dry";
            long bytes = b.Start.Length * 2L + b.Floor.Length * 4L + b.Vol.Length * 4L + (b.Out?.Length ?? 0) * 4L + (b.Out2?.Length ?? 0) * 4L + b.Link.Length * 4L + b.Link2.Length * 4L +
                         b.Sill.Length * 2L + b.FlowX.Length * 8L + b.NewVol.Length * 4L + b.Shown.Length * 4L + b.Confined.Length * 5L + (b.Pack?.Length ?? 0);
            var v = sum.GetValueOrDefault(k);
            sum[k] = (v.N + 1, v.Spans + b.Spans, v.Bytes + bytes);
        }
        return string.Join("; ", sum.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}: {p.Value.N} blocks, {p.Value.Spans} spans, {p.Value.Bytes / 1048576.0:0.0} MB"));
    }

    /// <summary>Awake blocks frozen out of everyone's interest at the last step (diagnostics).</summary>
    public int FrozenAwake { get; private set; }

    /// <summary>
    /// A block that is neither awake nor beside an awake one lets go of its pipes and next volumes (derived and scratch:
    /// rebuilt the next time it is prepared, the same as before). Still lakes and dry ground are most blocks, and their
    /// pipes were two thirds of the water's memory (614 of 920 MB at 4096).
    /// </summary>
    private static void ReleasePipes(Block b, bool keepPipes = false)
    {
        if (!keepPipes) DropPipes(b);
        // Its flows too while they are all still (a sleeping block's are cleared when it falls asleep), and what views last
        // drew while that is just its volumes: Prepare makes both again exactly so. A frozen river keeps its own.
        if (b.FlowX.Length > 0 && AllZero(b.FlowX) && AllZero(b.FlowY)) { b.FlowX = []; b.FlowY = []; }
        if (b.Shown.Length > 0 && b.Shown.AsSpan().SequenceEqual(b.Vol)) b.Shown = [];
    }

    private static void DropPipes(Block b)
    {
        b.Link = [];
        b.Link2 = [];
        b.Sill = [];
        b.NewVol = [];
        b.LinksValid = false;
    }

    /// <summary>
    /// While set (a new world's settling), blocks leaving play keep their pipes and next volumes instead of dropping them to
    /// make them again when they come back: on a big map that churn was gigabytes of garbage the collector let pile up (the
    /// most memory making a world ever took). Lossless: pipes follow from the spans, and every change of spans (a block's own
    /// or a neighbour's) invalidates them as ever; next volumes are written whole every step a block takes. Flows and what
    /// views drew are let go of as ever. <see cref="ReleaseHeld"/> lets go of the pipes held, as it would have been.
    /// </summary>
    internal bool HoldPipes;
    private readonly List<Block> _held = new();

    /// <summary>Ends <see cref="HoldPipes"/>: the blocks held out of play drop their pipes now (those the last step prepared keep
    /// theirs: the next step decides, as ever).</summary>
    internal void ReleaseHeld()
    {
        Join();
        HoldPipes = false;
        foreach (var b in _prepared) b.Held = false; // (still in play)
        foreach (var b in _held)
            if (b.Held)
            {
                DropPipes(b);
                b.Held = false;
            }
        _held.Clear();
        _held.TrimExcess();
    }

    private static bool AllZero(int[] a) => !a.AsSpan().ContainsAnyExcept(0);

    private void Prepare(Block b)
    {
        if (b.Prepared) return;
        Open(b);
        b.Prepared = true;
        int spans = b.Vol.Length;
        // Next volumes: a step on this thread writes them in place (see Apply); one running beside the game needs them apart.
        if (_inPlace) b.NewVol = [];
        else if (b.NewVol.Length != spans) b.NewVol = new int[spans];
        // Flows all still and drawn volumes equal to the volumes stay none (as ReleasePipes drops them) until Apply first
        // needs them: most blocks of a settling world stand still, and three arrays a span of zeros and copies add up.
        if (b.FlowX.Length != 0 && b.FlowX.Length != spans) { b.FlowX = []; b.FlowY = []; }
        if (b.Shown.Length != 0 && b.Shown.Length != spans) b.Shown = [];
        _prepared.Add(b);
    }

    private void AddSprings()
    {
        foreach (var (p, (rate, limit)) in _springs)
        {
            if (!Live((p.Y >> Chunk.Shift) * _bw + (p.X >> Chunk.Shift))) continue; // frozen: what it fed keeps flowing from the block's last outflows
            var b = Ensure(p.X >> Chunk.Shift, p.Y >> Chunk.Shift);
            if (!FindIn(b, p.X, p.Y, p.Z, out int s)) continue; // buried: dormant
            long surface = (long)b.Floor[s] * U + b.Vol[s];
            long add = Math.Min(rate, limit - surface);
            add = Math.Min(add, (long)(b.Ceil[s] - b.Floor[s]) * U - b.Vol[s]);
            if (add <= 0) continue;
            b.Vol[s] += (int)add;
            _sourced += add;
            Touch(b);
        }
    }

    /// <summary>Pass 1: each span's outflow through each pipe, from the previous state. Writes only this block.</summary>
    private void Outflows(Block b)
    {
        var o = b.Out; // (null while nothing has flowed since it woke: made the first time anything does; none reads as 0)
        var o2 = b.Out2; // (made here the first time a second pipe carries anything: none reads as 0)
        var link = b.Link;
        var link2 = b.Link2;
        for (int s = 0; s < b.Spans; s++)
        {
            int ob = s * 4;
            int vol = b.Vol[s];
            if (vol <= 0 || s < b.Confined.Length && b.Confined[s]) // dry, or flooded: its region moves its water (see Pressurize)
            {
                if (o != null) Array.Clear(o, ob, 4);
                if (o2 != null) Array.Clear(o2, ob, 4);
                continue;
            }
            long floor = (long)b.Floor[s] * U, ceil = (long)b.Ceil[s] * U;
            long head = floor + vol;
            long sum = 0;
            // Slot by slot as ever (side * Links + k): each side's first pipe, then its second.
            for (int slot = 0; slot < Slots; slot++)
            {
                int pi = ob + slot / Links;
                bool first = (slot & 1) == 0;
                int l = first ? link[pi] : link2.Length == 0 ? -1 : link2[pi];
                long f = 0;
                if (l >= 0)
                {
                    var nb = Across(b, slot, l);
                    int t = l & SpanMask;
                    long nf = (long)nb.Floor[t] * U, nc = (long)nb.Ceil[t] * U;
                    long lo = Math.Max(Math.Max(floor, nf), (long)SillAt(b, s * Slots + slot) * U), hi = Math.Min(ceil, nc);
                    // (walled off, or into a flooded region: nothing)
                    if (lo < hi && !(t < nb.Confined.Length && nb.Confined[t]))
                    {
                        long other = nf + nb.Vol[t];
                        long ha = Math.Max(head, lo), hb = Math.Max(other, lo);
                        long window = Math.Clamp(Math.Min(Math.Max(ha, hb), hi) - lo, U / 8, U);
                        long was = o == null ? 0 : first ? o[pi] : o2 == null ? 0 : o2[pi];
                        f = was * FrictionKeep / FrictionDiv + (ha - hb) * window / ((long)U * Accel);
                        if (f < MinFlow) f = 0;
                        f = Math.Min(f, Math.Max(0, head - lo)); // only water above the window passes
                    }
                }
                if (f != 0 && o == null) { o = b.Out = new int[Math.Max(b.Spans, 1) * 4]; b.OutZero = false; }
                if (first) { if (o != null) o[pi] = (int)f; }
                else if (o2 != null) o2[pi] = (int)f;
                else if (f != 0) (o2 = b.Out2 = new int[o!.Length])[pi] = (int)f;
                sum += f;
            }
            if (sum > vol)
                for (int i = 0; i < 4; i++)
                {
                    o![ob + i] = (int)((long)o[ob + i] * vol / sum);
                    if (o2 != null) o2[ob + i] = (int)((long)o2[ob + i] * vol / sum);
                }
        }
    }

    /// <summary>Pass 2: each span's new volume (its outflows out, its neighbours' outflows towards it in). Writes only this block.</summary>
    private void Apply(Block b)
    {
        // The next volumes: in place when the step runs on the caller's thread (each span reads only its own volume before
        // writing it, and no block reads another's here), apart while one runs beside the game (readers see the last step's).
        var next = _inPlace ? b.Vol : b.NewVol;
        var o = b.Out;
        var o2 = b.Out2;
        var link = b.Link;
        var link2 = b.Link2;
        int wet = 0, visited = 0;
        bool changed = false, received = false, still = true, full = false;
        long drained = 0, evaporated = 0, toFrozen = 0, fromFrozen = 0, seaIn = 0;
        var live = _live;
        for (int c = 0; c < Chunk.Size * Chunk.Size; c++)
        {
            int x = b.X0 + (c & Chunk.Mask), y = b.Y0 + (c >> Chunk.Shift);
            bool edge = x == 0 || y == 0 || x == _world.Width - 1 || y == _world.Depth - 1;
            // A sleeping block has no flows of its own: only spans on its rim can receive anything.
            bool rim = (c & Chunk.Mask) == 0 || (c & Chunk.Mask) == Chunk.Mask || c < Chunk.Size || c >= Chunk.Size * Chunk.Mask;
            if (o is null && !b.OutZero && !rim) // (a block stepping with nothing flowing yet has outflows: all none)
            {
                for (int s = b.Start[c]; s < b.Start[c + 1]; s++)
                {
                    next[s] = b.Vol[s];
                    full |= b.Vol[s] >= (long)(b.Ceil[s] - b.Floor[s]) * U;
                    if (b.Vol[s] > 0) wet++;
                }
                continue;
            }
            for (int s = b.Start[c]; s < b.Start[c + 1]; s++)
            {
                long vol = b.Vol[s], fx = 0, fy = 0, inflow = 0, outflow = 0;
                int ob = s * 4;
                for (int slot = 0; slot < Slots; slot++)
                {
                    int side = slot / Links, pi = ob + side;
                    bool first = (slot & 1) == 0;
                    int l = first ? link[pi] : link2.Length == 0 ? -1 : link2[pi];
                    if (l < 0) continue;
                    long f = o is null ? 0 : first ? o[pi] : o2 == null ? 0 : o2[pi];
                    var nb = Across(b, slot, l);
                    int back = (l & SpanMask) * 4 + (side ^ 1); // the far span's pipe back to this one: its first or its second
                    long g = nb.Out is not { } no ? 0 : (l >> BackShift & 1) == 0 ? no[back] : nb.Out2 is { } no2 ? no2[back] : 0;
                    outflow += f;
                    inflow += g;
                    if (live != null && !live[nb.Index]) { toFrozen += f; fromFrozen += g; } // the frozen side neither loses nor gains
                    // Out through the +x side moves water towards +x; in through it, towards -x; and so on.
                    long net = f - g;
                    if (side == 0) fx += net; else if (side == 1) fx -= net; else if (side == 2) fy += net; else fy -= net;
                }
                long n = vol - outflow + inflow;
                // Water standing above its column's natural level seeps away (see Seepage): an overfilled lake or a
                // flood over land drains back down, slowly; natural water and dug-out water below the ground stay.
                if (n > 0 && _terrain is { } nat)
                {
                    long over = (long)b.Floor[s] * U + n - NaturalAt(nat, (b.Y0 + (c >> Chunk.Shift)) * _world.Width + b.X0 + (c & Chunk.Mask));
                    if (over > 0) { long e = Math.Min(over, Seepage); n -= e; evaporated += e; }
                }
                if (n < Dry && inflow == 0) { evaporated += n; n = 0; }
                if (edge)
                {
                    // The map edge drains, except where the sea meets it: a sea column's open span holds the sea's
                    // level there (the ocean beyond the map), taking what's above it and giving back what's below.
                    long hold = 0;
                    if (_seaTop > 0 && b.Ceil[s] > _seaTop / U && NaturalAt(_terrain!, (b.Y0 + (c >> Chunk.Shift)) * _world.Width + b.X0 + (c & Chunk.Mask)) == _seaNatural)
                        hold = Math.Clamp(_seaTop - (long)b.Floor[s] * U, 0, (long)(b.Ceil[s] - b.Floor[s]) * U);
                    if (n > hold) { drained += n - hold; n = hold; }
                    else if (n < hold) { seaIn += hold - n; n = hold; }
                }
                // No drawn volumes means they equal the volumes: copied before the first that changes is overwritten (a
                // step in place writes next into Vol, and every span before this one came out as it went in).
                if (n != vol && b.Shown.Length == 0) b.Shown = (int[])b.Vol.Clone();
                next[s] = (int)n;
                full |= n >= (long)(b.Ceil[s] - b.Floor[s]) * U;
                int fxs = (int)(fx / 2), fys = (int)(fy / 2);
                if (b.FlowX.Length == 0 && (fxs | fys) != 0) { b.FlowY = new int[b.Vol.Length]; b.FlowX = new int[b.Vol.Length]; } // Y first: Locate reads by X
                if (b.FlowX.Length != 0) { b.FlowX[s] = fxs; b.FlowY[s] = fys; }
                if (n > 0) wet++;
                if (vol > 0 || n > 0) visited++;
                long delta = Math.Abs(n - vol);
                if (delta > StillDelta || outflow > SleepFlow) still = false;
                if (inflow > StillDelta && !b.Awake) received = true;
                // Visible change, with hysteresis: a sixteenth of a level from what views last drew (or wet/dry).
                if (b.Shown.Length != 0 && (Math.Abs(n - b.Shown[s]) > U / 16 || (b.Shown[s] > 0) != (n > 0)))
                {
                    b.Shown[s] = (int)n;
                    changed = true;
                }
            }
        }
        b.Wet = wet;
        b.Visited = visited;
        b.Drained = drained;
        b.Evaporated = evaporated;
        b.ToFrozen = toFrozen;
        b.FromFrozen = fromFrozen;
        b.SeaIn = seaIn;
        b.HasFull = full;
        b.Changed = changed;
        b.Received = received;
        b.Quiet = still ? b.Quiet + 1 : 0;
    }

    /// <summary>
    /// Pressure. Water in a flooded region (connected spans full to their ceilings: a drowned tunnel, a flooded
    /// mine) can't rise or fall, so it acts as one pipe between the free water at its ends (the lake above a shaft,
    /// an open shaft at the far end, a cave half full). All its ends share one pressure: their water heads averaged,
    /// weighted by the size of their openings. Ends standing higher than that push water in, lower ones receive
    /// it, the same amount both ways, so the region stays exactly full and hides nothing: a shaft dug down from a
    /// lake, along a tunnel and up again fills to the lake's level, and a U-bend levels out. Each opening passes
    /// up to about a level of water a step (a real flooded tunnel fills a shaft in seconds). If the ends stand lower
    /// than the region's roof, it isn't under pressure: ordinary pipes drain it. Regions are found each step from
    /// the blocks that have full spans; inside them pipes carry nothing (they're marked Confined). Only regions reaching a
    /// block that steps or borders one (<see cref="SetInterest"/>) are pressed: the rest are frozen like the water round
    /// them (on a big map, every drowned cave under the sea was ~10 ms a step). Serial and in block/span order:
    /// deterministic.
    /// </summary>
    private void Pressurize()
    {
        foreach (var (cb, cs) in _confined)
            if (cs < cb.Confined.Length) cb.Confined[cs] = false;
        _confined.Clear();
        if (_fullBlocks.Count == 0) return;

        var seen = _pressSeen;
        seen.Clear();
        var members = _pressMembers; // (kept between steps: a big map's flooded regions made these large objects every step)
        var ends = _pressEnds;
        var queue = _pressQueue;
        queue.Clear();
        var full = _pressFull;
        full.Clear();
        full.AddRange(_fullBlocks);
        // The flooded blocks' pipes first, in parallel (the walk below builds any others it reaches; links depend only
        // on the spans, which pressing doesn't change, so building them early changes nothing).
        foreach (int bi in full)
            if (NearLive(bi) && _blocks[bi] is { NeedsSpans: false, LinksValid: false } fb) _unlinked.Add(fb);
        BuildUnlinked();
        foreach (int bi in full)
        {
            if (!NearLive(bi)) continue; // no one near: frozen (a region reaching one that is near is pressed from there)
            var b0 = _blocks[bi]!;
            if (b0.NeedsSpans) continue;
            Open(b0);
            if (!b0.LinksValid) { OpenAround(b0); BuildLinks(b0); }
            for (int s0 = 0; s0 < b0.Spans; s0++)
            {
                if (!IsFull(b0, s0) || !seen.Add((long)b0.Index << 32 | (uint)s0)) continue;
                members.Clear();
                ends.Clear();
                queue.Enqueue((b0, s0));
                long top = 0;
                while (queue.TryDequeue(out var m))
                {
                    members.Add(m);
                    var (b, s) = m;
                    top = Math.Max(top, (long)b.Ceil[s] * U);
                    if (!b.LinksValid) { OpenAround(b); BuildLinks(b); }
                    for (int slot = 0; slot < Slots; slot++)
                    {
                        int l = (slot & 1) == 0 ? b.Link[s * 4 + slot / Links] : b.Link2.Length == 0 ? -1 : b.Link2[s * 4 + slot / Links];
                        if (l < 0) continue;
                        var nb = Across(b, slot, l);
                        int t = l & SpanMask;
                        if (SillAt(b, s * Slots + slot) >= Math.Min(b.Ceil[s], nb.Ceil[t])) continue; // a wall between: not one region
                        if (IsFull(nb, t))
                        {
                            if (seen.Add((long)nb.Index << 32 | (uint)t)) queue.Enqueue((nb, t));
                            continue;
                        }
                        long lo = Math.Max((long)Math.Max(b.Floor[s], nb.Floor[t]), SillAt(b, s * Slots + slot)) * U, hi = (long)Math.Min(b.Ceil[s], nb.Ceil[t]) * U;
                        if (lo >= hi) continue; // walled off
                        long head = Math.Max((long)nb.Floor[t] * U + nb.Vol[t], lo); // dry below the opening: water pours in
                        ends.Add((nb, t, lo, Math.Min(hi - lo, U), head));
                    }
                }
                // The region's pressure: its ends' heads, averaged by opening.
                long weight = 0;
                double sum = 0;
                foreach (var e in ends)
                {
                    weight += e.Window;
                    sum += (double)e.Window * e.Head;
                }
                long press = weight > 0 ? (long)(sum / weight) : top;
                if (press < top - U / 16) continue; // not pressed: ordinary pipes drain or fill it
                long extra = 0;
                foreach (var (b, s) in members)
                {
                    long cap = (long)(b.Ceil[s] - b.Floor[s]) * U;
                    extra += Math.Max(0, b.Vol[s] - cap); // water squeezed in earlier: let it out
                    b.Vol[s] = (int)Math.Min(b.Vol[s], cap);
                    if (b.Confined.Length == 0) { b.Confined = new bool[b.Spans]; b.Press = new int[b.Spans]; } // only blocks in flooded regions hold these
                    b.Confined[s] = true;
                    b.Press[s] = (int)Math.Min(int.MaxValue, press);
                    _confined.Add((b, s));
                }
                if (ends.Count == 0)
                {
                    members[0].B.Vol[members[0].S] += (int)extra; // sealed: nowhere to go
                    continue;
                }
                // Ends above the pressure give, ends below it take, half the difference a step, at most a level per
                // opening; scaled so that what goes in comes out (plus any extra that was squeezed in).
                long give = 0, take = 0;
                if (_pressFlow.Length < ends.Count) _pressFlow = new long[Math.Max(ends.Count, _pressFlow.Length * 2)];
                var flow = _pressFlow;
                for (int k = 0; k < ends.Count; k++)
                {
                    var e = ends[k];
                    long q = (e.Head - press) * e.Window / (2L * U);
                    q = Math.Clamp(q, -e.Window, e.Window);
                    if (q > 0) q = Math.Min(q, Math.Max(0, (long)e.B.Floor[e.S] * U + e.B.Vol[e.S] - e.Lo)); // only water above the opening
                    flow[k] = q;
                    if (q > 0) give += q; else take -= q;
                }
                long moved = Math.Min(give + extra, take);
                if (moved <= 0)
                {
                    members[0].B.Vol[members[0].S] += (int)extra;
                    continue;
                }
                long fromExtra = Math.Min(extra, moved), fromEnds = moved - fromExtra;
                long given = fromExtra, received = 0;
                int lastTaker = -1;
                for (int k = 0; k < ends.Count; k++)
                {
                    var e = ends[k];
                    if (flow[k] > 0)
                    {
                        long q = give > 0 ? flow[k] * fromEnds / give : 0;
                        e.B.Vol[e.S] -= (int)q;
                        given += q;
                    }
                }
                for (int k = 0; k < ends.Count; k++)
                {
                    if (flow[k] >= 0) continue;
                    var e = ends[k];
                    long q = -flow[k] * given / take;
                    e.B.Vol[e.S] += (int)q;
                    received += q;
                    lastTaker = k;
                }
                if (lastTaker >= 0) ends[lastTaker].B.Vol[ends[lastTaker].S] += (int)(given - received); // rounding
                if (extra > fromExtra) members[0].B.Vol[members[0].S] += (int)(extra - fromExtra);
                foreach (var e in ends) Touch(e.B, visible: true);
            }
        }
    }

    private static bool IsFull(Block b, int s) => b.Vol[s] >= (long)(b.Ceil[s] - b.Floor[s]) * U;

    private readonly HashSet<long> _pressSeen = new();
    private readonly List<(Block B, int S)> _pressMembers = new();
    private readonly List<(Block B, int S, long Lo, long Window, long Head)> _pressEnds = new();
    private readonly Queue<(Block B, int S)> _pressQueue = new();
    private readonly List<int> _pressFull = new();
    private long[] _pressFlow = [];

    private static readonly Comparison<Block> ByIndex = (a, b) => a.Index.CompareTo(b.Index);

    private static bool InOrder(List<Block> list)
    {
        for (int i = 1; i < list.Count; i++)
            if (list[i - 1].Index > list[i].Index) return false;
        return true;
    }

    /// <summary>Whether a block steps or borders one that does (a frozen neighbour of live water still has its pipes
    /// prepared, so its flooded regions must be pressed too).</summary>
    private bool NearLive(int bi)
    {
        if (_live is null) return true;
        int bx = bi % _bw, by = bi / _bw;
        return _live[bi] || (bx + 1 < _bw && _live[bi + 1]) || (bx > 0 && _live[bi - 1]) ||
               (by + 1 < _bd && _live[bi + _bw]) || (by > 0 && _live[bi - _bw]);
    }

    /// <summary>
    /// A pipe's far end, packed in an int: the span index, and <see cref="OtherBlock"/> when the neighbouring column lies in
    /// the next block on the pipe's side rather than this one. It used to pack the block's index too, which capped maps at
    /// 8192 (512² blocks of 8192 spans filled an int exactly); this way the map's size doesn't enter into it. Bit
    /// <see cref="BackShift"/> says which of the far span's pipes leads back (one bit holds it while <see cref="Links"/> is 2;
    /// it was a byte array of its own).
    /// </summary>
    private const int OtherBlock = 1 << 30, BackShift = 29, SpanMask = (1 << BackShift) - 1;

    /// <summary>The block a pipe of <paramref name="b"/> in <paramref name="slot"/> leads into (see <see cref="OtherBlock"/>).</summary>
    private Block Across(Block b, int slot, int link) => (link & OtherBlock) == 0 ? b : _blocks[b.Index + _sideStep[slot / Links]]!;

    /// <summary>
    /// Each span's pipes: for each side, up to <see cref="Links"/> spans of the neighbouring column whose open
    /// range overlaps it (lowest first), as (block, span) packed in an int, and which of that span's pipes leads
    /// back. A pipe exists only if it exists both ways, so every flow out of one span flows into another.
    /// </summary>
    /// <summary>
    /// The lowest level water can cross from column (x, y) to (nx, ny) within the shared window [lo, hi): above the
    /// run of watertight thin walls standing on that edge from the window's bottom (a wall line is a dam; water spills
    /// over its top). <paramref name="hi"/> or more means the window is walled shut. Walls higher up are ignored.
    /// </summary>
    private int SillOf(int x, int y, int nx, int ny, int lo, int hi)
    {
        if (!_world.HasEdges) return lo;
        int z = lo;
        while (z < hi && EdgeInfo.HoldsWater(_world.EdgeBetween(new TilePos(x, y, z), new TilePos(nx, ny, z)))) z++;
        return z;
    }

    /// <summary>
    /// Creates, ahead of the walk over awake blocks' live neighbours in <see cref="BeginStep"/>, the blocks that walk would
    /// create (<see cref="Ensure"/>): their spans read from the world in parallel, then installed one by one in the order the
    /// walk meets them, so the result (flooded-block order, versions) is the same as creating them as it goes. Few steps
    /// meet a new block; the first after generation meets every dry chunk beside water (most of its 1.4 s at 4096).
    /// </summary>
    private void CreateFresh()
    {
        foreach (var list in new[] { _awake, _frozenEdge })
        foreach (var b in list)
        {
            int bx = b.Index % _bw, by = b.Index / _bw;
            if (bx + 1 < _bw) Fresh(by * _bw + bx + 1);
            if (bx > 0) Fresh(by * _bw + bx - 1);
            if (by + 1 < _bd) Fresh((by + 1) * _bw + bx);
            if (by > 0) Fresh((by - 1) * _bw + bx);
        }
        if (_fresh.Count >= 8)
        {
            var spans = new (ushort[] Start, short[] Floor, short[] Ceil)[_fresh.Count];
            Parallel.For(0, _fresh.Count, k => spans[k] = FreshSpans(_fresh[k]));
            for (int k = 0; k < _fresh.Count; k++)
            {
                int bi = _fresh[k];
                if (_blocks[bi] is not { } b)
                {
                    int x0 = (bi % _bw) << Chunk.Shift, y0 = (bi / _bw) << Chunk.Shift;
                    b = new Block(bi, x0, y0, x0 == 0 || y0 == 0 || x0 + Chunk.Size >= _world.Width || y0 + Chunk.Size >= _world.Depth);
                    _blocks[bi] = b;
                }
                Install(b, spans[k].Start, spans[k].Floor, spans[k].Ceil, null);
            }
        }
        _fresh.Clear();
        _freshSeen.Clear();
    }

    private void Fresh(int bi)
    {
        if (Live(bi) && _blocks[bi] is null or { NeedsSpans: true } && _freshSeen.Add(bi)) _fresh.Add(bi);
    }

    private readonly List<int> _fresh = new();
    private readonly HashSet<int> _freshSeen = new();

    /// <summary>
    /// Builds the pipes of the blocks gathered in <see cref="_unlinked"/>, in parallel when there are many: each block
    /// writes only its own links (reading its neighbours' spans and the world), so the result is the same as one by one.
    /// Most steps have a handful; the first after generation has every wet block (half a second at 2048 when serial).
    /// </summary>
    private void BuildUnlinked()
    {
        foreach (var b in _unlinked) OpenAround(b); // (serially: unpacking writes the block)
        if (_unlinked.Count < 8) foreach (var b in _unlinked) BuildLinks(b);
        else Parallel.For(0, _unlinked.Count, k => BuildLinks(_unlinked[k]));
        _unlinked.Clear();
    }

    private void BuildLinks(Block b)
    {
        b.LinksValid = true;
        int n = b.Spans * Slots;
        if (b.Link.Length != b.Spans * 4) b.Link = new int[b.Spans * 4];
        Array.Fill(b.Link, -1);
        if (b.Link2.Length > 0)
        {
            if (b.Link2.Length != b.Spans * 4) b.Link2 = new int[b.Spans * 4];
            Array.Fill(b.Link2, -1);
        }
        bool second = false;
        // Sills only where the world has thin walls; kept only if one of them is walled (see SillAt).
        bool edges = _world.HasEdges, walled = false;
        if (edges)
        {
            if (b.Sill.Length != n) b.Sill = new ushort[n];
            else Array.Clear(b.Sill);
        }
        for (int c = 0; c < Chunk.Size * Chunk.Size; c++)
        {
            int x = b.X0 + (c & Chunk.Mask), y = b.Y0 + (c >> Chunk.Shift);
            if (x >= _world.Width || y >= _world.Depth) continue;
            for (int side = 0; side < 4; side++)
            {
                int nx = x + (side == 0 ? 1 : side == 1 ? -1 : 0), ny = y + (side == 2 ? 1 : side == 3 ? -1 : 0);
                if ((uint)nx >= (uint)_world.Width || (uint)ny >= (uint)_world.Depth) continue;
                var nb = _blocks[(ny >> Chunk.Shift) * _bw + (nx >> Chunk.Shift)];
                if (nb is null || nb.NeedsSpans) continue;
                int nc = Col(nx, ny);
                for (int s = b.Start[c]; s < b.Start[c + 1]; s++)
                {
                    int k = 0;
                    for (int t = nb.Start[nc]; t < nb.Start[nc + 1] && k < Links; t++)
                    {
                        if (Math.Max(b.Floor[s], nb.Floor[t]) >= Math.Min(b.Ceil[s], nb.Ceil[t])) continue;
                        // Which of t's pipes towards us is s (t's overlaps with our column, lowest first)?
                        int kb = 0;
                        for (int u = b.Start[c]; u < s; u++)
                            if (Math.Max(b.Floor[u], nb.Floor[t]) < Math.Min(b.Ceil[u], nb.Ceil[t])) kb++;
                        if (kb < Links)
                        {
                            int l = (nb == b ? t : OtherBlock | t) | kb << BackShift;
                            if (k == 0) b.Link[s * 4 + side] = l;
                            else
                            {
                                if (b.Link2.Length == 0) Array.Fill(b.Link2 = new int[b.Spans * 4], -1);
                                b.Link2[s * 4 + side] = l;
                                second = true;
                            }
                            if (edges)
                            {
                                int lo = Math.Max(b.Floor[s], nb.Floor[t]), sill = SillOf(x, y, nx, ny, lo, Math.Min(b.Ceil[s], nb.Ceil[t]));
                                b.Sill[s * Slots + side * Links + k] = (ushort)sill;
                                walled |= sill > lo;
                            }
                        }
                        k++;
                    }
                }
            }
        }
        if (!walled) b.Sill = [];
        if (!second) b.Link2 = [];
    }

    /// <summary>
    /// The level water must reach to pass pipe <paramref name="i"/> (see <see cref="SillOf"/>). A block with no walled pipe
    /// keeps no sills (0 here): every reader takes the higher of this and the window's floor, which an open pipe's sill is.
    /// Fresh worlds have no thin walls, so their sills cost nothing (they were a sixth of the pipes' memory).
    /// </summary>
    private static int SillAt(Block b, int i) => b.Sill.Length == 0 ? 0 : b.Sill[i];


    // ---- Spans ----------------------------------------------------------------------------------------

    private static int Col(int x, int y) => (y & Chunk.Mask) * Chunk.Size + (x & Chunk.Mask);

    private Block? Neighbour(Block b, int side)
    {
        int bx = b.Index % _bw + (side == 0 ? 1 : side == 1 ? -1 : 0), by = b.Index / _bw + (side == 2 ? 1 : side == 3 ? -1 : 0);
        return bx < 0 || by < 0 || bx >= _bw || by >= _bd ? null : Ensure(bx, by);
    }

    private bool Find(int x, int y, int z, out Block b, out int s)
    {
        s = -1;
        b = null!;
        if (!_world.InBounds(x, y, z) || _blocks[(y >> Chunk.Shift) * _bw + (x >> Chunk.Shift)] is not { NeedsSpans: false } found) return false;
        b = found;
        return FindIn(b, x, y, z, out s);
    }

    private static bool FindIn(Block b, int x, int y, int z, out int s)
    {
        int c = Col(x, y);
        for (s = b.Start[c]; s < b.Start[c + 1]; s++)
            if (z >= b.Floor[s] && z < b.Ceil[s]) return true;
        s = -1;
        return false;
    }

    /// <summary>The block for a chunk column, created (spans read from the world) if needed.</summary>
    private Block Ensure(int bx, int by)
    {
        int bi = by * _bw + bx;
        if (_blocks[bi] is not { } b)
        {
            int x0 = bx << Chunk.Shift, y0 = by << Chunk.Shift;
            b = new Block(bi, x0, y0, x0 == 0 || y0 == 0 || x0 + Chunk.Size >= _world.Width || y0 + Chunk.Size >= _world.Depth);
            _blocks[bi] = b;
        }
        if (b.NeedsSpans) Rebuild(b);
        else Open(b);
        return b;
    }

    /// <summary>Wakes a block (water was added, moved or its ground changed); <paramref name="visible"/> also bumps its version.</summary>
    private void Touch(Block b, bool visible = false)
    {
        b.Quiet = 0;
        if (visible)
        {
            b.Version++;
            Version++;
            if (WetAdd(b.Index)) WetSetVersion++;
        }
        if (b.Awake) return;
        b.Awake = true;
        _awake.Add(b);
    }

    /// <summary>
    /// Reads a block's spans from the world (open runs of cells per column, each resting on solid ground or the
    /// world's floor), keeping its water: every span's water is laid back into the column cell by cell, and what
    /// now lies in solid cells (a wall built in a river, a cave-in) goes to the space above it, or else below.
    /// </summary>
    private void Rebuild(Block b)
    {
        Open(b); // (packed blocks unpack before their ground changes: see ColumnChanging)
        if (b.NeedsSpans)
        {
            var (s0, f0, c0) = FreshSpans(b.Index);
            Install(b, s0, f0, c0, null);
            return;
        }
        bool hadSpans = true;
        int h = _world.Height;
        var floors = new List<short>();
        var ceils = new List<short>();
        var start = new ushort[Chunk.Size * Chunk.Size + 1];
        var open = new bool[h];
        var oldWater = new List<(long Bottom, long Top, long Pressed)>();
        var newVol = new List<int>();
        for (int c = 0; c < Chunk.Size * Chunk.Size; c++)
        {
            int x = b.X0 + (c & Chunk.Mask), y = b.Y0 + (c >> Chunk.Shift);
            start[c] = checked((ushort)floors.Count);
            if (x >= _world.Width || y >= _world.Depth) continue;
            ReadColumn(x, y, open);
            int first = floors.Count;
            for (int z = 0; z < h; z++)
            {
                if (!open[z] || z > 0 && open[z - 1]) continue;
                int top = z;
                while (top < h && open[top]) top++;
                floors.Add((short)z);
                ceils.Add((short)top);
                newVol.Add(0);
            }
            if (!hadSpans) continue;
            // Lay the old water back in; a pressed span's extra (past its ceiling) stays with the space its floor is in.
            oldWater.Clear();
            for (int s = b.Start[c]; s < b.Start[c + 1]; s++)
                if (b.Vol[s] > 0)
                {
                    long bottom = (long)b.Floor[s] * U, cap = (long)(b.Ceil[s] - b.Floor[s]) * U;
                    oldWater.Add((bottom, bottom + Math.Min(b.Vol[s], cap), Math.Max(0, b.Vol[s] - cap)));
                }
            foreach (var (bottom, topW, pressed) in oldWater)
            {
                long left = topW - bottom + pressed;
                int home = -1;
                for (int s = first; s < floors.Count; s++)
                {
                    if (bottom >= (long)floors[s] * U && bottom < (long)ceils[s] * U) home = s;
                    long lo = Math.Max(bottom, (long)floors[s] * U), hi = Math.Min(topW, (long)ceils[s] * U);
                    if (hi <= lo) continue;
                    newVol[s] += (int)(hi - lo);
                    left -= hi - lo;
                }
                if (left <= 0) continue;
                // Displaced (and pressure): to the space the water stood in, else the lowest space above it, else
                // the highest one below. Past its ceiling it presses, and flows on.
                int to = home;
                for (int s = first; s < floors.Count && to < 0; s++)
                    if ((long)floors[s] * U >= bottom) to = s;
                if (to < 0) to = floors.Count - 1;
                if (to >= first) newVol[to] += (int)left;
            }
        }
        start[Chunk.Size * Chunk.Size] = checked((ushort)floors.Count);
        Install(b, start, floors.ToArray(), ceils.ToArray(), newVol.ToArray());
    }

    /// <summary>
    /// The spans of a block never read before (open runs of cells per column, each resting on solid ground or the
    /// world's floor). Reads only the world, so blocks can be read in parallel (see <see cref="CreateFresh"/>).
    /// </summary>
    private (ushort[] Start, short[] Floor, short[] Ceil) ReadFresh(int x0, int y0) => ReadFresh(_world, x0, y0);

    private static (ushort[] Start, short[] Floor, short[] Ceil) ReadFresh(VoxelWorld world, int x0, int y0)
    {
        int h = world.Height;
        var floors = new List<short>();
        var ceils = new List<short>();
        var start = new ushort[Chunk.Size * Chunk.Size + 1];
        var open = new bool[h];
        // A block is one chunk column: its chunks far land let go of are made once here and read, not brought back to stay
        // (the first step after generation reads every wet block's and their neighbours': most of a big map's rivers and coasts).
        var peeked = new Chunk?[world.ChunksZ];
        for (int c = 0; c < Chunk.Size * Chunk.Size; c++)
        {
            int x = x0 + (c & Chunk.Mask), y = y0 + (c >> Chunk.Shift);
            start[c] = checked((ushort)floors.Count);
            if (x >= world.Width || y >= world.Depth) continue;
            ReadColumn(world, x, y, open, peeked);
            for (int z = 0; z < h; z++)
            {
                if (!open[z] || z > 0 && open[z - 1]) continue;
                int top = z;
                while (top < h && open[top]) top++;
                floors.Add((short)z);
                ceils.Add((short)top);
            }
        }
        start[Chunk.Size * Chunk.Size] = checked((ushort)floors.Count);
        return (start, floors.ToArray(), ceils.ToArray());
    }

    /// <summary>A block takes its new spans (dry if <paramref name="vol"/> is null): resets its derived state, invalidates its and
    /// its neighbours' pipes and marks it for the next search for flooded regions.</summary>
    private void Install(Block b, ushort[] start, short[] floor, short[] ceil, int[]? vol)
    {
        b.NeedsSpans = false;
        int spans = floor.Length;
        b.Start = start;
        b.Floor = floor;
        b.Ceil = ceil;
        b.Vol = vol ?? new int[spans];
        b.NewVol = []; // scratch and still flows: Prepare makes them when the block first steps
        b.Shown = (int[])b.Vol.Clone();
        b.FlowX = [];
        b.FlowY = [];
        b.Out = null;
        b.Out2 = null;
        b.OutZero = false;
        b.Confined = []; // made when a flooded region first reaches the block (Pressurize)
        b.Press = [];
        b.HasFull = true; // let the next step look for flooded regions here
        FullAdd(b.Index);
        b.LinksValid = false;
        for (int side = 0; side < 4; side++)
        {
            int nbx = b.Index % _bw + (side == 0 ? 1 : side == 1 ? -1 : 0), nby = b.Index / _bw + (side == 2 ? 1 : side == 3 ? -1 : 0);
            if (nbx >= 0 && nby >= 0 && nbx < _bw && nby < _bd && _blocks[nby * _bw + nbx] is { } nb) nb.LinksValid = false;
        }
        b.Version++;
        Version++;
    }

    /// <summary>Which cells of a column are open (not solid), reading whole chunks at once where they're uniform.
    /// With <paramref name="peeked"/> (by chunk level, for one chunk column), evicted chunks are read as generated without being
    /// brought back (see <see cref="VoxelWorld.Peek(Chunk)"/>).</summary>
    private void ReadColumn(int x, int y, bool[] open) => ReadColumn(_world, x, y, open, null);

    private static void ReadColumn(VoxelWorld world, int x, int y, bool[] open, Chunk?[]? peeked)
    {
        int cx = x >> Chunk.Shift, cy = y >> Chunk.Shift, lx = x & Chunk.Mask, ly = y & Chunk.Mask;
        for (int cz = 0; cz < world.ChunksZ; cz++)
        {
            var chunk = world.Chunks[world.ChunkIndex(cx, cy, cz)];
            if (peeked != null && chunk.IsEvicted) chunk = peeked[cz] ??= world.Peek(chunk);
            int z0 = cz << Chunk.Shift;
            if (chunk.IsUniform)
            {
                bool o = !TileInfo.IsSolid(chunk.UniformType);
                for (int lz = 0; lz < Chunk.Size && z0 + lz < open.Length; lz++) open[z0 + lz] = o;
                continue;
            }

            for (int lz = 0; lz < Chunk.Size && z0 + lz < open.Length; lz++) open[z0 + lz] = !TileInfo.IsSolid(chunk.Get(lx, ly, lz));
        }
    }

    // ---- Spans read ahead ------------------------------------------------------------------------------------------
    // Pouring the water from the terrain (FillFromTerrain) and its first step read the spans of every block with water and
    // of their neighbours: a hundred thousand blocks on a big map, read one by one as the pouring found them (most of its
    // 14 s on 8192). They are read ahead instead, in parallel: as the world is generated, while each band's tiles are still
    // there (a new game's world lets go of its tiles band by band: see WorldGenerator), or else when the pouring starts. A
    // block's spans are a function of its column's tiles, and an entry goes as soon as the column changes, so a block takes
    // the very spans reading it then would give.

    /// <summary>Spans of blocks read ahead (see above), by block index, until the water takes them.</summary>
    internal sealed class SpansAhead
    {
        internal readonly (ushort[] Start, short[] Floor, short[] Ceil)?[] ByBlock;
        private readonly VoxelWorld _world;
        private readonly Action<int> _forget;
        private bool _attached;

        internal SpansAhead(VoxelWorld world)
        {
            _world = world;
            int columns = world.ChunksX * world.ChunksY;
            ByBlock = new (ushort[], short[], short[])?[columns];
            _forget = ci => ByBlock[ci % columns] = null;
            world.ChunkChanged += _forget;
            _attached = true;
        }

        internal void Detach()
        {
            if (!_attached) return;
            _world.ChunkChanged -= _forget;
            _attached = false;
        }

        /// <summary>Reads the spans of the blocks <paramref name="wanted"/> in block rows <paramref name="by0"/>..<paramref name="by1"/>
        /// (exclusive), in parallel.</summary>
        internal void Read(bool[] wanted, int by0, int by1)
        {
            int bw = _world.ChunksX;
            Parallel.For(by0 * bw, by1 * bw, bi =>
            {
                if (wanted[bi] && ByBlock[bi] == null) ByBlock[bi] = ReadFresh(_world, (bi % bw) << Chunk.Shift, (bi / bw) << Chunk.Shift);
            });
        }
    }

    /// <summary>
    /// The blocks whose spans pouring the water from <paramref name="t"/> and its first step read: every block holding a
    /// column with water or a cavern lake (the pouring fills them; springs sit on river beds), and their four neighbours
    /// (the first step reads the neighbours of every awake block). More or fewer only changes what is read ahead.
    /// </summary>
    internal static bool[] BlocksPoured(Procedural.Terrain t, Procedural.Geology? g, int bw, int bd)
    {
        var wet = new bool[bw * bd];
        int w = t.Width, d = t.Depth;
        Parallel.For(0, bd, by =>
        {
            for (int bx = 0; bx < bw; bx++)
            {
                bool any = false;
                for (int y = by << Chunk.Shift; y < Math.Min(d, (by + 1) << Chunk.Shift) && !any; y++)
                for (int x = bx << Chunk.Shift; x < Math.Min(w, (bx + 1) << Chunk.Shift) && !any; x++)
                    any = t.Water[y * w + x] > 0;
                wet[by * bw + bx] = any;
            }
        });
        if (g != null) foreach (var c in g.CavernLakes) wet[(c.Y >> Chunk.Shift) * bw + (c.X >> Chunk.Shift)] = true;
        var wanted = new bool[bw * bd];
        Parallel.For(0, bd, by =>
        {
            for (int bx = 0; bx < bw; bx++)
            {
                int bi = by * bw + bx;
                wanted[bi] = wet[bi] || bx > 0 && wet[bi - 1] || bx + 1 < bw && wet[bi + 1] || by > 0 && wet[bi - bw] || by + 1 < bd && wet[bi + bw];
            }
        });
        return wanted;
    }

    // Spans read ahead and not yet taken (null once the first step is done: whatever is left was never needed).
    private (ushort[] Start, short[] Floor, short[] Ceil)?[]? _ahead;

    /// <summary>Takes spans read ahead while the world was generated (see <see cref="SpansAhead"/>).</summary>
    internal void Adopt(SpansAhead ahead)
    {
        ahead.Detach();
        _ahead = ahead.ByBlock;
    }

    /// <summary>A block's spans as read ahead (taken: the entry goes), or read now.</summary>
    private (ushort[] Start, short[] Floor, short[] Ceil) FreshSpans(int bi)
    {
        if (_ahead?[bi] is { } ahead)
        {
            _ahead[bi] = null;
            return ahead;
        }
        return ReadFresh((bi % _bw) << Chunk.Shift, (bi / _bw) << Chunk.Shift);
    }

    // ---- Packing: water nobody is near lets go of its arrays -----------------------------------------------------
    // A block out of everyone's reach (not live and beside nothing live: see SetInterest) is packed: of its spans only those
    // holding anything (water, outflows, flows, what views drew, pressure) are kept, varint-coded in one byte array; the rest of
    // its layout is the world's (its spans are read from the world, so they are read again on unpacking). Still lakes, frozen
    // rivers and dry ground beside water were nine tenths of the water's memory (300 of 321 MB at 4096). Lossless: unpacked, a
    // block is exactly as it was, so when a block packs changes nothing (peers, saves and replays agree whatever packs when).
    // The world under a packed block never changes: it unpacks first (VoxelWorld.ColumnChanging). Queries read a packed block
    // without unpacking it (Locate, PackedColumn), so views never change the sim; stepping, adding water and pressing unpack.

    private const int PackHeader = 9 + 32; // flags, span count, outflow length, then a bit a column holding stored spans
    private const byte PackOut = 1, PackFlows = 2, PackShown = 4, PackConfined = 8;
    private const byte SpanVol = 1, SpanShown = 2, SpanOut = 4, SpanFx = 8, SpanFy = 16, SpanConfined = 32, SpanPress = 64;


    private int _packCursor;
    private bool _packAll = true;
    /// <summary>Tests: check every pack against the world's spans as it is made.</summary>
    internal static bool VerifyPacks;
    /// <summary>Tests: whether far blocks pack at all (a world that never packs must match one that does).</summary>
    internal bool Packing = true;

    /// <summary>Blocks packed (diagnostics).</summary>
    public int PackedBlocks { get; private set; }

    /// <summary>Packs every block nobody is near now, as the first step with interest would (behind a loading screen, so a
    /// new or loaded world doesn't hold all its water's arrays until it is played). Lossless; nothing if all steps.</summary>
    public void PackFarNow()
    {
        Join();
        if (_live == null) return;
        _packAll = true;
        PackFar();
    }

    /// <summary>
    /// Packs some blocks nobody is near (a slice of the map a step, all of it the first time there is interest or after a load).
    /// Blocks stepping, in a flooded region being pressed, or waiting to be rebuilt stay as they are.
    /// </summary>
    private void PackFar()
    {
        if (_live == null || !Packing) return; // everything steps: nothing to pack
        int n = _blocks.Length, count = _packAll ? n : Math.Min(n, Math.Max(256, n / 32));
        _packAll = false;
        for (int i = 0; i < count; i++)
        {
            int bi = _packCursor;
            _packCursor = _packCursor + 1 == n ? 0 : _packCursor + 1;
            if (_blocks[bi] is not { Pack: null, NeedsSpans: false, Prepared: false } b || NearLive(bi) || _dirty.Contains(bi)) continue;
            if (b.Confined.AsSpan().Contains(true)) continue;
            Pack(b);
        }
    }

    private static void Var(List<byte> o, uint v)
    {
        while (v >= 0x80) { o.Add((byte)(v | 0x80)); v >>= 7; }
        o.Add((byte)v);
    }

    private static void Zig(List<byte> o, int v) => Var(o, (uint)((v << 1) ^ (v >> 31)));

    private static uint Var(byte[] p, ref int i)
    {
        uint v = 0;
        for (int shift = 0; ; shift += 7)
        {
            byte x = p[i++];
            v |= (uint)(x & 0x7F) << shift;
            if (x < 0x80) return v;
        }
    }

    private static int Zig(byte[] p, ref int i)
    {
        uint v = Var(p, ref i);
        return (int)(v >> 1) ^ -(int)(v & 1);
    }

    /// <summary>Scratch for <see cref="Encode"/> (one per thread that packs: play's, a save's).</summary>
    private sealed class PackScratch
    {
        public readonly List<byte> Data = new();
        public readonly List<int> Cols = new();
        public int[] Eight = [];
    }

    private readonly PackScratch _scratch = new();

    /// <summary>
    /// A block's water packed (see above), or null for shapes this doesn't expect (nothing is lost by not packing). A function
    /// of the block's arrays alone: the same arrays pack to the same bytes (packs keep the outflows as eight slots a span).
    /// </summary>
    private static byte[]? Encode(Block b, PackScratch sc, out long vol)
    {
        vol = 0;
        int[]? out8 = null;
        if (b.Out is { } bo) { if (sc.Eight.Length < bo.Length * Links) sc.Eight = new int[bo.Length * Links]; OutEight(bo, b.Out2, out8 = sc.Eight); }
        else if (b.OutZero) { int len = Math.Max(b.Spans, 1) * Slots; if (sc.Eight.Length < len) sc.Eight = new int[len]; Array.Clear(sc.Eight, 0, len); out8 = sc.Eight; }
        int spans = b.Spans, outLen = b.Out != null ? b.Out.Length * Links : b.OutZero ? Math.Max(b.Spans, 1) * Slots : 0;
        // (by the arrays it holds: an empty array and one of zeros, or of the volumes, play differently once unpacked)
        bool hasOut = out8 != null, flows = b.FlowX.Length > 0, shown = b.Shown.Length > 0, conf = b.Confined.Length > 0;
        // Shapes this doesn't expect stay unpacked (nothing is lost by not packing).
        if (b.Vol.Length != spans || flows && (b.FlowX.Length != spans || b.FlowY.Length != spans) || shown && b.Shown.Length != spans ||
            conf && (b.Confined.Length != spans || b.Press.Length != spans) || hasOut && outLen < spans * Slots) return null;
        if (hasOut && out8.AsSpan(spans * Slots, outLen - spans * Slots).ContainsAnyExcept(0)) return null;
        var data = sc.Data;
        var cols = sc.Cols;
        data.Clear();
        cols.Clear();
        Span<ulong> mask = stackalloc ulong[4];
        mask.Clear();
        vol = 0;
        for (int c = 0; c < Chunk.Size * Chunk.Size; c++)
        {
            int first = b.Start[c], end = b.Start[c + 1], k = 0;
            for (int s = first; s < end; s++)
                if (Kept(b, out8, s, hasOut, flows, shown, conf)) k++;
            if (k == 0) continue;
            mask[c >> 6] |= 1UL << (c & 63);
            cols.Add(data.Count);
            Var(data, (uint)k);
            for (int s = first; s < end; s++)
            {
                if (!Kept(b, out8, s, hasOut, flows, shown, conf)) continue;
                int v = b.Vol[s];
                vol += v;
                byte f = 0;
                if (v != 0) f |= SpanVol;
                if (shown && b.Shown[s] != v) f |= SpanShown;
                if (hasOut && out8.AsSpan(s * Slots, Slots).ContainsAnyExcept(0)) f |= SpanOut;
                if (flows && b.FlowX[s] != 0) f |= SpanFx;
                if (flows && b.FlowY[s] != 0) f |= SpanFy;
                if (conf && b.Confined[s]) f |= SpanConfined;
                if (conf && b.Press[s] != 0) f |= SpanPress;
                Var(data, (uint)(s - first));
                Var(data, (uint)b.Floor[s]);
                Var(data, (uint)(b.Ceil[s] - b.Floor[s]));
                data.Add(f);
                if ((f & SpanVol) != 0) Var(data, (uint)v);
                if ((f & SpanShown) != 0) Zig(data, b.Shown[s] - v);
                if ((f & SpanOut) != 0)
                {
                    byte which = 0;
                    for (int slot = 0; slot < Slots; slot++) if (out8![s * Slots + slot] != 0) which |= (byte)(1 << slot);
                    data.Add(which);
                    for (int slot = 0; slot < Slots; slot++) if (out8![s * Slots + slot] is var o && o != 0) Zig(data, o);
                }
                if ((f & SpanFx) != 0) Zig(data, b.FlowX[s]);
                if ((f & SpanFy) != 0) Zig(data, b.FlowY[s]);
                if ((f & SpanPress) != 0) Zig(data, b.Press[s]);
            }
        }
        if (data.Count > ushort.MaxValue) return null; // (offsets are ushorts; no block comes near)
        var p = new byte[PackHeader + cols.Count * 2 + data.Count];
        p[0] = (byte)((hasOut ? PackOut : 0) | (flows ? PackFlows : 0) | (shown ? PackShown : 0) | (conf ? PackConfined : 0));
        BitConverter.TryWriteBytes(p.AsSpan(1), spans);
        BitConverter.TryWriteBytes(p.AsSpan(5), outLen);
        for (int w = 0; w < 4; w++) BitConverter.TryWriteBytes(p.AsSpan(9 + w * 8), mask[w]);
        for (int k = 0; k < cols.Count; k++) BitConverter.TryWriteBytes(p.AsSpan(PackHeader + k * 2), (ushort)cols[k]);
        int at = PackHeader + cols.Count * 2;
        for (int k = 0; k < data.Count; k++) p[at + k] = data[k];
        return p;
    }

    private bool Pack(Block b)
    {
        if (Encode(b, _scratch, out long vol) is not { } p) return false;
        if (VerifyPacks)
        {
            var (s0, f0, c0) = FreshSpans(b.Index);
            if (!s0.AsSpan().SequenceEqual(b.Start) || !f0.AsSpan().SequenceEqual(b.Floor) || !c0.AsSpan().SequenceEqual(b.Ceil))
                throw new InvalidOperationException($"water block {b.Index}: its spans aren't the world's");
        }
        b.Pack = p;
        b.PackVol = vol;
        b.Start = [];
        b.Floor = [];
        b.Ceil = [];
        b.Vol = [];
        b.Out = null;
        b.Out2 = null;
        b.OutZero = false;
        b.FlowX = [];
        b.FlowY = [];
        b.Shown = [];
        b.Confined = [];
        b.Press = [];
        b.Link = [];
        b.Link2 = [];
        b.Sill = [];
        b.NewVol = [];
        b.LinksValid = false;
        // Pipes into it would read its arrays: its neighbours make theirs again (the same) when they next need them.
        for (int side = 0; side < 4; side++)
        {
            int nbx = b.Index % _bw + (side == 0 ? 1 : side == 1 ? -1 : 0), nby = b.Index / _bw + (side == 2 ? 1 : side == 3 ? -1 : 0);
            if (nbx >= 0 && nby >= 0 && nbx < _bw && nby < _bd && _blocks[nby * _bw + nbx] is { } nb) nb.LinksValid = false;
        }
        PackedBlocks++;
        return true;
    }

    private static bool Kept(Block b, int[]? out8, int s, bool hasOut, bool flows, bool shown, bool conf) =>
        b.Vol[s] != 0 || shown && b.Shown[s] != b.Vol[s] || hasOut && out8.AsSpan(s * Slots, Slots).ContainsAnyExcept(0) ||
        flows && (b.FlowX[s] != 0 || b.FlowY[s] != 0) || conf && (b.Confined[s] || b.Press[s] != 0);

    /// <summary>A packed block's arrays, as they were (its layout read from the world, which hasn't changed under it).</summary>
    private (ushort[] Start, short[] Floor, short[] Ceil, int[] Vol, int[]? Out, int[] FlowX, int[] FlowY, int[] Shown, bool[] Confined, int[] Press)
        Unpacked(Block b, (ushort[] Start, short[] Floor, short[] Ceil)? read = null)
    {
        var p = b.Pack!;
        byte flags = p[0];
        int spans = BitConverter.ToInt32(p, 1), outLen = BitConverter.ToInt32(p, 5);
        var (start, floor, ceil) = read ?? ReadFresh(b.X0, b.Y0);
        if (floor.Length != spans) throw new InvalidOperationException($"water block {b.Index}: {floor.Length} spans in the world, {spans} packed");
        var vol = new int[spans];
        int[]? o = (flags & PackOut) != 0 ? new int[outLen] : null;
        bool flows = (flags & PackFlows) != 0, shown = (flags & PackShown) != 0, conf = (flags & PackConfined) != 0;
        int[] fx = flows ? new int[spans] : [], fy = flows ? new int[spans] : [], press = conf ? new int[spans] : [];
        bool[] confined = conf ? new bool[spans] : [];
        var shownDelta = shown ? new List<(int S, int D)>() : null;
        int rank = 0, dataAt = PackHeader + PopCount(p) * 2;
        for (int c = 0; c < Chunk.Size * Chunk.Size; c++)
        {
            if ((BitConverter.ToUInt64(p, 9 + (c >> 6) * 8) >> (c & 63) & 1) == 0) continue;
            int i = dataAt + BitConverter.ToUInt16(p, PackHeader + rank++ * 2);
            int k = (int)Var(p, ref i);
            for (int j = 0; j < k; j++)
            {
                int s = start[c] + (int)Var(p, ref i), f0 = (int)Var(p, ref i), c0 = f0 + (int)Var(p, ref i);
                if (s >= start[c + 1] || floor[s] != f0 || ceil[s] != c0)
                    throw new InvalidOperationException($"water block {b.Index}: column {c}'s spans aren't the ones packed");
                byte f = p[i++];
                if ((f & SpanVol) != 0) vol[s] = (int)Var(p, ref i);
                if ((f & SpanShown) != 0) shownDelta!.Add((s, Zig(p, ref i)));
                if ((f & SpanOut) != 0)
                {
                    byte which = p[i++];
                    for (int slot = 0; slot < Slots; slot++) if ((which >> slot & 1) != 0) o![s * Slots + slot] = Zig(p, ref i);
                }
                if ((f & SpanFx) != 0) fx[s] = Zig(p, ref i);
                if ((f & SpanFy) != 0) fy[s] = Zig(p, ref i);
                if ((f & SpanConfined) != 0) confined[s] = true;
                if ((f & SpanPress) != 0) press[s] = Zig(p, ref i);
            }
        }
        int[] sh = shown ? (int[])vol.Clone() : [];
        if (shownDelta != null) foreach (var (s, d) in shownDelta) sh[s] = vol[s] + d;
        return (start, floor, ceil, vol, o, fx, fy, sh, confined, press);
    }

    /// <summary>A pack's water, summed from the pack alone (a loaded packed block's <see cref="Block.PackVol"/>).</summary>
    private static long PackVolume(byte[] p) => ScanPack(p, out _, out _);

    /// <summary>
    /// A pack as a save holds it: flows all still and drawn volumes equal to the volumes as none (an array of zeros, or a copy
    /// of the volumes, as no array), as a save always had them (a block out of play drops them: ReleasePipes). The pack
    /// itself if it already is.
    /// </summary>
    private static byte[] SaveForm(byte[] p)
    {
        ScanPack(p, out bool anyShown, out bool anyFlow);
        byte flags = p[0];
        if ((flags & PackShown) != 0 && !anyShown) flags = (byte)(flags & ~PackShown);
        if ((flags & PackFlows) != 0 && !anyFlow) flags = (byte)(flags & ~PackFlows);
        if (flags == p[0]) return p;
        var q = (byte[])p.Clone();
        q[0] = flags;
        return q;
    }

    /// <summary>Reads through a pack: its water, and whether any span holds a drawn volume apart from its volume, or a flow.</summary>
    private static long ScanPack(byte[] p, out bool anyShown, out bool anyFlow)
    {
        anyShown = anyFlow = false;
        long total = 0;
        int i = PackHeader + PopCount(p) * 2;
        while (i < p.Length)
        {
            int k = (int)Var(p, ref i);
            for (int j = 0; j < k; j++)
            {
                Var(p, ref i); Var(p, ref i); Var(p, ref i); // the span, its floor, its height
                byte f = p[i++];
                if ((f & SpanVol) != 0) total += Var(p, ref i);
                anyShown |= (f & SpanShown) != 0;
                anyFlow |= (f & (SpanFx | SpanFy)) != 0;
                if ((f & SpanShown) != 0) Zig(p, ref i);
                if ((f & SpanOut) != 0)
                {
                    byte which = p[i++];
                    for (int slot = 0; slot < Slots; slot++) if ((which >> slot & 1) != 0) Zig(p, ref i);
                }
                if ((f & SpanFx) != 0) Zig(p, ref i);
                if ((f & SpanFy) != 0) Zig(p, ref i);
                if ((f & SpanPress) != 0) Zig(p, ref i);
            }
        }
        return total;
    }

    private static int PopCount(byte[] p)
    {
        int n = 0;
        for (int w = 0; w < 4; w++) n += System.Numerics.BitOperations.PopCount(BitConverter.ToUInt64(p, 9 + w * 8));
        return n;
    }

    /// <summary>Unpacks a block (see above): it is exactly as it was before it packed.</summary>
    private void Open(Block b)
    {
        if (b.Pack == null) return;
        var u = Unpacked(b);
        int[]? o8;
        (b.Start, b.Floor, b.Ceil, b.Vol, o8, b.FlowX, b.FlowY, b.Shown, b.Confined, b.Press) = u;
        SetOut(b, o8);
        b.Pack = null;
        b.PackVol = 0;
        PackedBlocks--;
    }

    /// <summary>Unpacks a block and its neighbours (before its pipes are made: they read the neighbours' spans).</summary>
    private void OpenAround(Block b)
    {
        Open(b);
        int bx = b.Index % _bw, by = b.Index / _bw;
        if (bx + 1 < _bw && _blocks[b.Index + 1] is { } e) Open(e);
        if (bx > 0 && _blocks[b.Index - 1] is { } wb) Open(wb);
        if (by + 1 < _bd && _blocks[b.Index + _bw] is { } nb) Open(nb);
        if (by > 0 && _blocks[b.Index - _bw] is { } sb) Open(sb);
    }

    /// <summary>What a query reads of a cell's span.</summary>
    private struct SpanRead
    {
        public int Floor, Ceil, Vol, FlowX, FlowY, Press;
        public bool Confined;
    }

    /// <summary>
    /// The span holding a cell, for queries: false where no span holds it (solid, or an unbuilt block). A packed block's spans
    /// that hold nothing read as dry and still, which they are. Reads only (never unpacks), so views may call it freely.
    /// </summary>
    private bool Locate(int x, int y, int z, out SpanRead r)
    {
        r = default;
        if (!_world.InBounds(x, y, z) || _blocks[(y >> Chunk.Shift) * _bw + (x >> Chunk.Shift)] is not { NeedsSpans: false } b) return false;
        if (b.Pack is { } p) return LocatePacked(p, Col(x, y), z, ref r);
        if (!FindIn(b, x, y, z, out int s)) return false;
        r.Floor = b.Floor[s];
        r.Ceil = b.Ceil[s];
        r.Vol = b.Vol[s];
        // Flows may be made by a step running beside the game (see Apply): read each once, and only where both are there.
        if (b.FlowX is var fxa && b.FlowY is var fya && s < fxa.Length && s < fya.Length) { r.FlowX = fxa[s]; r.FlowY = fya[s]; }
        if (s < b.Confined.Length) { r.Confined = b.Confined[s]; r.Press = b.Press[s]; }
        return true;
    }

    private static bool LocatePacked(byte[] p, int c, int z, ref SpanRead r)
    {
        ulong word = BitConverter.ToUInt64(p, 9 + (c >> 6) * 8);
        if ((word >> (c & 63) & 1) == 0) return false;
        int rank = System.Numerics.BitOperations.PopCount(word & ((1UL << (c & 63)) - 1));
        for (int w = 0; w < c >> 6; w++) rank += System.Numerics.BitOperations.PopCount(BitConverter.ToUInt64(p, 9 + w * 8));
        int i = PackHeader + PopCount(p) * 2 + BitConverter.ToUInt16(p, PackHeader + rank * 2);
        int k = (int)Var(p, ref i);
        for (int j = 0; j < k; j++)
        {
            Var(p, ref i);
            int f0 = (int)Var(p, ref i), c0 = f0 + (int)Var(p, ref i);
            byte f = p[i++];
            int vol = (f & SpanVol) != 0 ? (int)Var(p, ref i) : 0;
            if ((f & SpanShown) != 0) Zig(p, ref i);
            if ((f & SpanOut) != 0)
            {
                byte which = p[i++];
                for (int slot = 0; slot < Slots; slot++) if ((which >> slot & 1) != 0) Zig(p, ref i);
            }
            int fx = (f & SpanFx) != 0 ? Zig(p, ref i) : 0, fy = (f & SpanFy) != 0 ? Zig(p, ref i) : 0;
            int press = (f & SpanPress) != 0 ? Zig(p, ref i) : 0;
            if (z < f0 || z >= c0) continue;
            r = new SpanRead { Floor = f0, Ceil = c0, Vol = vol, FlowX = fx, FlowY = fy, Press = press, Confined = (f & SpanConfined) != 0 };
            return true;
        }
        return false;
    }

    /// <summary>A packed block's column, every span of it (from the world) with its water (for drawing), read once per column.</summary>
    private sealed class ColumnRead
    {
        public byte[]? Pack;
        public int X = -1, Y = -1, N;
        public short[] F = [], C = [];
        public int[] V = [];
        public bool[] Open = [];
    }

    [ThreadStatic] private static ColumnRead? t_column;

    private ColumnRead PackedColumn(Block b, int x, int y)
    {
        var cr = t_column ??= new ColumnRead();
        if (ReferenceEquals(cr.Pack, b.Pack) && cr.X == x && cr.Y == y) return cr;
        int h = _world.Height;
        if (cr.Open.Length != h) { cr.Open = new bool[h]; cr.F = new short[h]; cr.C = new short[h]; cr.V = new int[h]; }
        ReadColumn(x, y, cr.Open);
        int n = 0;
        for (int z = 0; z < h; z++)
        {
            if (!cr.Open[z] || z > 0 && cr.Open[z - 1]) continue;
            int top = z;
            while (top < h && cr.Open[top]) top++;
            cr.F[n] = (short)z;
            cr.C[n] = (short)top;
            var r = new SpanRead();
            cr.V[n] = LocatePacked(b.Pack!, Col(x, y), z, ref r) ? r.Vol : 0;
            n++;
        }
        (cr.Pack, cr.X, cr.Y, cr.N) = (b.Pack, x, y, n);
        return cr;
    }

    // ---- Snapshot (see Net.Snapshot) ----------------------------------------------------------------------

    /// <summary>Finishes any step in flight and drops the pipes (rebuilt from the spans; a loaded copy does the same).</summary>
    internal void Settle()
    {
        Join();
        foreach (var b in _blocks) if (b != null) b.LinksValid = false;
        Net.SnapIO.Compact(_springs);
        Net.SnapIO.Compact(_dirty);
    }

    /// <summary>Writes the water (see <see cref="ColonySim.SnapSave"/>); <paramref name="progress"/> hears how much is done (0 to 1,
    /// a packed block counted as ten others: reading its spans is most of the cost).</summary>
    internal void SnapSave(BinaryWriter w, Action<float>? progress = null)
    {
        Join();
        var list = new List<Block>();
        foreach (var b in _blocks) if (b != null) list.Add(b);
        w.Write(list.Count);
        // A block whose water could pack (see PackFar: not stepping, its spans the world's, not pressed) is saved packed
        // (version 69): a packed block as it is, any other packed now, a batch at a time in parallel. Saved as arrays every
        // block took 1.2 GB before compression on 8192, and packed ones read their spans back from evicted chunks made
        // again. Packing is a function of the water, so whether a block happened to be packed doesn't show in the save;
        // a loaded block stays packed until play needs it (Open).
        const int Batch = 1024;
        var forms = new byte[]?[Batch];
        using var scratch = new System.Threading.ThreadLocal<PackScratch>(() => new PackScratch());
        for (int from = 0; from < list.Count; from += Batch)
        {
            progress?.Invoke((float)from / Math.Max(1, list.Count));
            int n = Math.Min(Batch, list.Count - from);
            Parallel.For(0, n, j =>
            {
                var b = list[from + j];
                forms[j] = !Packable(b) ? null : (b.Pack ?? Encode(b, scratch.Value!, out _)) is { } p ? SaveForm(p) : null;
            });
            for (int j = 0; j < n; j++)
            {
                var b = list[from + j];
                w.Write(b.Index);
                var form = forms[j];
                forms[j] = null;
                w.Write(form != null);
                if (form != null)
                {
                    w.Write(form.Length);
                    w.Write(form);
                }
                else WriteArrays(w, b);
                w.Write(b.HasFull); w.Write(b.Awake); w.Write(b.Prepared); w.Write(b.NeedsSpans); w.Write(b.Changed); w.Write(b.Received);
                w.Write(b.Quiet); w.Write(b.Version); w.Write(b.Wet); w.Write(b.Drained); w.Write(b.Evaporated); w.Write(b.Visited);
            }
        }
        void Set(IReadOnlyCollection<int> s) { w.Write(s.Count); foreach (int i in s) w.Write(i); }
        Set(_wet);
        Set(_dirty);
        Set(_fullBlocks);
        w.Write(_confined.Count);
        foreach (var (b, s) in _confined) { w.Write(b.Index); w.Write(s); }
        w.Write(_awake.Count + _frozenAwake.Count);
        foreach (var b in _awake) w.Write(b.Index);
        foreach (var b in _frozenAwake) w.Write(b.Index); // (as one list, the way it was saved before they were kept apart)
        w.Write(_prepared.Count);
        foreach (var b in _prepared) w.Write(b.Index);
        w.Write(_springs.Count);
        foreach (var (p, (rate, limit)) in _springs) { Net.SnapIO.Write(w, p); w.Write(rate); w.Write(limit); }
        w.Write(_drained); w.Write(_sourced); w.Write(_evaporated);
        w.Write(Version); w.Write(Steps); w.Write(LastStepCells);
    }


    /// <summary>Whether a block's water is saved packed: what PackFar would pack but for being near someone (the save's
    /// form is the same whether it packed or not).</summary>
    private bool Packable(Block b) =>
        !b.NeedsSpans && !b.Prepared && !_dirty.Contains(b.Index) && !b.Confined.AsSpan().Contains(true);

    /// <summary>A block saved as its arrays (stepping, waiting for its spans, or a shape packing doesn't take). A packed one
    /// is unpacked from the world's spans for it (rare: packed blocks are packable). Flows all still and drawn volumes equal
    /// to the volumes are saved as none, as a block out of play drops them (ReleasePipes).</summary>
    private void WriteArrays(BinaryWriter w, Block b)
    {
        var (start, floor, ceil, vol, o, fx, fy, shown, confined, press) =
            b.Pack != null ? Unpacked(b) : (b.Start, b.Floor, b.Ceil, b.Vol, b.Out is { } bo ? OutEight(bo, b.Out2) : b.OutZero ? new int[Math.Max(b.Spans, 1) * Slots] : null, b.FlowX, b.FlowY, b.Shown, b.Confined, b.Press);
        if (fx.Length > 0 && AllZero(fx) && AllZero(fy)) { fx = []; fy = []; }
        if (shown.Length > 0 && shown.AsSpan().SequenceEqual(vol)) shown = [];
        Net.SnapIO.WriteInts(w, Array.ConvertAll(start, v => (int)v)); // saved as ints, as before
        Net.SnapIO.WriteShorts(w, floor);
        Net.SnapIO.WriteShorts(w, ceil);
        Net.SnapIO.WriteInts(w, vol);
        w.Write(o != null);
        if (o != null) Net.SnapIO.WriteInts(w, o);
        Net.SnapIO.WriteInts(w, fx);
        Net.SnapIO.WriteInts(w, fy);
        Net.SnapIO.WriteInts(w, shown);
        Net.SnapIO.WriteBools(w, confined);
        Net.SnapIO.WriteInts(w, press);
    }

    internal void SnapLoad(BinaryReader r, Procedural.Terrain? terrain)
    {
        if (terrain != null) SetNatural(terrain);
        int count = r.ReadInt32();
        for (int k = 0; k < count; k++)
        {
            int bi = r.ReadInt32();
            int x0 = (bi % _bw) << Chunk.Shift, y0 = (bi / _bw) << Chunk.Shift;
            var b = new Block(bi, x0, y0, x0 == 0 || y0 == 0 || x0 + Chunk.Size >= _world.Width || y0 + Chunk.Size >= _world.Depth);
            _blocks[bi] = b;
            if (!Net.SnapIO.Before(69) && r.ReadBoolean())
            {
                // Packed (see SnapSave): it stays so until play needs it; its spans are read from the world then.
                b.Pack = r.ReadBytes(r.ReadInt32());
                b.PackVol = PackVolume(b.Pack);
                b.Start = [];
                PackedBlocks++;
            }
            else
            {
                b.Start = Array.ConvertAll(Net.SnapIO.ReadInts(r), v => checked((ushort)v));
                b.Floor = Net.SnapIO.ReadShorts(r);
                b.Ceil = Net.SnapIO.ReadShorts(r);
                b.Vol = Net.SnapIO.ReadInts(r);
                SetOut(b, r.ReadBoolean() ? Net.SnapIO.ReadInts(r) : null); // (saved as eight slots a span, as ever)
                b.FlowX = Net.SnapIO.ReadInts(r);
                b.FlowY = Net.SnapIO.ReadInts(r);
                b.Shown = Net.SnapIO.ReadInts(r);
                b.Confined = Net.SnapIO.ReadBools(r);
                b.Press = Net.SnapIO.ReadInts(r);
            }
            b.HasFull = r.ReadBoolean(); b.Awake = r.ReadBoolean(); b.Prepared = r.ReadBoolean(); b.NeedsSpans = r.ReadBoolean();
            b.Changed = r.ReadBoolean(); b.Received = r.ReadBoolean();
            b.Quiet = r.ReadInt32(); b.Version = r.ReadInt32(); b.Wet = r.ReadInt32();
            b.Drained = r.ReadInt64(); b.Evaporated = r.ReadInt64(); b.Visited = r.ReadInt32();
            b.NewVol = []; // made when it steps (Prepare)
            b.LinksValid = false;
        }
        void Set(ICollection<int> s) { s.Clear(); int n = r.ReadInt32(); for (int i = 0; i < n; i++) s.Add(r.ReadInt32()); }
        Set(_wet);
        WetSetVersion++;
        Set(_dirty);
        Set(_fullBlocks);
        Array.Clear(_inWet);
        foreach (int i in _wet) _inWet[i] = true;
        Array.Clear(_inFull);
        foreach (int i in _fullBlocks) _inFull[i] = true;
        _confined.Clear();
        int nc = r.ReadInt32();
        for (int i = 0; i < nc; i++) _confined.Add((_blocks[r.ReadInt32()]!, r.ReadInt32()));
        _awake = new List<Block>();
        int na = r.ReadInt32();
        for (int i = 0; i < na; i++) _awake.Add(_blocks[r.ReadInt32()]!);
        _frozenAwake.Clear();
        _frozenEdge.Clear();
        _frozenFor = -1; // split again at the next step
        _prepared.Clear();
        int np = r.ReadInt32();
        for (int i = 0; i < np; i++) _prepared.Add(_blocks[r.ReadInt32()]!);
        _springs.Clear();
        int ns = r.ReadInt32();
        for (int i = 0; i < ns; i++) _springs[Net.SnapIO.ReadPos(r)] = (r.ReadInt32(), r.ReadInt32());
        _drained = r.ReadInt64(); _sourced = r.ReadInt64(); _evaporated = r.ReadInt64();
        Version = r.ReadInt32(); Steps = r.ReadInt64(); LastStepCells = r.ReadInt32();
        _packAll = true; // (packing is lossless: what was packed when it saved packs again as soon as it steps)
    }
}

/// <summary>
/// Water pouring from column (X, Y) over its <see cref="Side"/> edge (0..3: +x, -x, +y, -y) from the surface at
/// <see cref="Top"/> down to <see cref="Bottom"/> (levels), <see cref="Rate"/> levels of water a step.
/// </summary>
public readonly record struct Fall(int X, int Y, int Side, float Top, float Bottom, float Rate);
