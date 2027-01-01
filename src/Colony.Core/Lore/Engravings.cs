using Colony.Core.World;

namespace Colony.Core.Lore;

/// <summary>What part of a composition an engraved tile is: a design alone, or one place in a wall (pillars between bays,
/// a centrepiece in the middle bay, cornice above and base below) or a floor (a border round it, rosettes at its corners,
/// a carpet of lattice across it, a medallion at its heart).</summary>
public enum EngraveRole : byte { Lone, Pillar, Bay, Centre, Border, Corner, Field, Medallion }

/// <summary>
/// An engraved tile's place in the composition its order laid out (<see cref="Engravings.Plan"/>): the scheme it shares with
/// the rest (a seed picking its pillars, cornice, frieze and lattice), its role, the face it is cut on (0..3 the sides east,
/// west, north, south as <see cref="Engravings.SideFaces"/>, 4 the top), where it sits in its surface (U along a wall or x of a
/// floor, V up a wall or y of a floor, from 0, and the surface's extents), where in its bay between pillars (a floor: the
/// medallion's size), and which of its four neighbours in the surface are outside it (bit 0 -U, 1 +U, 2 -V, 3 +V).
/// </summary>
public readonly record struct EngravePlan(int Scheme, EngraveRole Role, byte Face, short U, short ULen, short V, short VLen,
    byte Bay, byte BayLen, byte Mask)
{
    public bool IsWall => Role is EngraveRole.Pillar or EngraveRole.Bay or EngraveRole.Centre;
}

/// <summary>An engraved stone: its design (a seed the view grows the pattern from: the scheme's, for a composed tile), how well
/// it was cut (0..4, by the engraver's Artistry), the colony that cut it, when, and its place in its composition.</summary>
public readonly record struct Engraving(int Design, int Quality, int Faction, long Tick, EngravePlan Plan = default);

/// <summary>
/// Engravings (docs/design/culture.md, Engravings): designs cut into stone blocks and the faces of rock, by colonists on an
/// engrave order (<see cref="Orders.DesignationKind.Engrave"/>), training Artistry. One order over many tiles is laid out as
/// a whole (<see cref="Plan"/>): each wall face it covers gets pillars at its ends and between even bays, a centrepiece in the
/// middle bay, a cornice along its top and a base along its foot, mirrored about its middle; each floor gets a border, corner
/// rosettes, a lattice field and a medallion at its heart. A tile alone is a symmetric design of its own. The view grows each
/// from the seed (finer and richer the better the engraver). An engraving raises the grandeur of the rooms it faces, and is
/// lost with its stone. Saved and hashed in the order cut; plans waiting for their engraver are saved too.
/// </summary>
public sealed class Engravings
{
    private readonly VoxelWorld _world;
    private readonly Dictionary<TilePos, Engraving> _at = new();
    private readonly List<TilePos> _order = new(); // the order cut (saves and hashes never read the dictionary's order)
    private readonly Dictionary<TilePos, EngravePlan> _plans = new(); // laid out, not cut yet (saved sorted, hashed order-free)

    public Engravings(VoxelWorld world)
    {
        _world = world;
        world.GroundLost += Lost;
    }

    /// <summary>Bumps on every change (views redraw).</summary>
    public int Version { get; private set; }
    public int Count => _order.Count;
    public IReadOnlyList<TilePos> Cells => _order;

    public bool TryGet(TilePos p, out Engraving e) => _at.TryGetValue(p, out e);
    public bool Has(TilePos p) => _at.ContainsKey(p);
    public bool TryGetPlan(TilePos p, out EngravePlan plan) => _plans.TryGetValue(p, out plan);

    /// <summary>The four side faces as offsets (the order <see cref="EngravePlan.Face"/> counts them in).</summary>
    public static readonly (int Dx, int Dy)[] SideFaces = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>Whether a tile can be engraved: a stone block or bare rock (not soil, ore or gems), with a face open to the air
    /// beside or above it, not engraved already.</summary>
    public bool CanEngrave(TilePos p)
    {
        if (!_world.InBounds(p) || _at.ContainsKey(p)) return false;
        if (_world.Get(p) is not (TileType.Wall or TileType.Stone) || _world.IsBedrock(p)) return false;
        return Exposed(_world, p);
    }

    /// <summary>A face of the tile open to the air (beside it or above it).</summary>
    public static bool Exposed(VoxelWorld world, TilePos p)
    {
        foreach (var n in (ReadOnlySpan<TilePos>)[p.Offset(1, 0, 0), p.Offset(-1, 0, 0), p.Offset(0, 1, 0), p.Offset(0, -1, 0), p.Offset(0, 0, 1)])
            if (world.InBounds(n) && !TileInfo.IsSolid(world.Get(n))) return true;
        return false;
    }

    private bool Open(TilePos n) => _world.InBounds(n) && !TileInfo.IsSolid(_world.Get(n));

    /// <summary>Cuts a design into the stone: its place in the composition its order laid out, or a design of its own (its seed
    /// from the tick and the cell: deterministic).</summary>
    internal void Carve(TilePos p, int quality, int faction, long tick)
    {
        if (!_world.InBounds(p) || !TileInfo.IsSolid(_world.Get(p))) return;
        int design;
        EngravePlan plan = default;
        if (_plans.Remove(p, out var planned) && planned.Role != EngraveRole.Lone) { plan = planned; design = planned.Scheme; }
        else design = (int)(((uint)(p.X * 73856093) ^ (uint)(p.Y * 19349663) ^ (uint)(p.Z * 83492791) ^ (uint)(tick * 2654435761L)) & 0x7fffffff);
        if (!_at.ContainsKey(p)) _order.Add(p);
        _at[p] = new Engraving(design, Math.Clamp(quality, 0, 4), faction, tick, plan);
        Version++;
    }

    /// <summary>The stone went (dug, caved in, taken down): its engraving with it.</summary>
    private void Lost(TilePos p)
    {
        if (TileInfo.IsSolid(_world.Get(p))) return;
        _plans.Remove(p);
        if (!_at.ContainsKey(p)) return;
        _at.Remove(p);
        _order.Remove(p);
        Version++;
    }

    /// <summary>What an engraving adds to the grandeur of a room it faces (by quality).</summary>
    public static float Grandeur(Engraving e) => Balance.EngraveGrandeur + e.Quality * Balance.EngraveGrandeurPerQuality;

    // ---- Composition ---------------------------------------------------------------------------------------------

    /// <summary>The most tiles one order lays out as a whole (a bigger box is cut tile by tile, each a design of its own).</summary>
    public const int MaxPlan = 20000;

    /// <summary>
    /// Lays out the engrave orders of one colony in a box as one composition; returns the tiles laid out. Each tile is a wall
    /// (a side open to the air: it joins the face whose run along it is longest) or a floor (open only above). Wall faces join
    /// by the tiles beside and above them in their plane (a doorway splits a wall in two); each gets pillars at its ends and
    /// between bays of the scheme's width, mirrored about the middle, an odd count of bays so one is the middle, the middle
    /// tiles of it the centrepiece. Floors join by the tiles beside them on their level: the rim is border, its corners
    /// rosettes, the heart a medallion, the rest field. A surface of one tile stays a design of its own.
    /// </summary>
    public int Plan(TilePos a, TilePos b, int faction, long tick, Orders.Designations orders)
    {
        int x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y);
        int z0 = Math.Min(a.Z, b.Z), z1 = Math.Max(a.Z, b.Z);
        if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) * (z1 - z0 + 1) > 4_000_000) return 0;
        var cells = new List<TilePos>();
        var set = new HashSet<TilePos>();
        for (int z = z0; z <= z1; z++)
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            var p = new TilePos(x, y, z);
            if (!orders.TryGet(p, out var k) || k != Orders.DesignationKind.Engrave || orders.OwnerOf(p) != faction) continue;
            cells.Add(p);
            set.Add(p);
        }
        if (cells.Count == 0) return 0;
        Version++;
        if (cells.Count > MaxPlan)
        {
            foreach (var p in cells) _plans.Remove(p);
            return 0;
        }
        int scheme = (int)(((uint)(x0 * 73856093) ^ (uint)(y0 * 19349663) ^ (uint)(z1 * 83492791) ^ (uint)(tick * 2654435761L) ^ (uint)(faction * 40503)) & 0x7fffffff);

        // Which face each tile shows: the side whose run of open faces along the wall is longest, else the top.
        var face = new Dictionary<TilePos, byte>(cells.Count);
        foreach (var p in cells)
        {
            int best = -1, bestRun = 0;
            for (int f = 0; f < 4; f++)
            {
                var (dx, dy) = SideFaces[f];
                if (!Open(p.Offset(dx, dy, 0))) continue;
                int run = Run(p, dx, dy, set);
                if (run > bestRun) { best = f; bestRun = run; }
            }
            if (best < 0 && Open(p.Offset(0, 0, 1))) best = 4;
            if (best >= 0) face[p] = (byte)best;
        }

        var seen = new HashSet<TilePos>();
        var comp = new List<TilePos>();
        var queue = new Queue<TilePos>();
        int laid = 0;
        foreach (var start in cells)
        {
            if (!face.TryGetValue(start, out byte f) || !seen.Add(start)) continue;
            comp.Clear();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var p = queue.Dequeue();
                comp.Add(p);
                foreach (var n in Neighbours(p, f))
                    if (face.TryGetValue(n, out byte nf) && nf == f && seen.Add(n)) queue.Enqueue(n);
            }
            laid += f == 4 ? LayFloor(comp, scheme) : LayWall(comp, f, scheme);
        }
        return laid;
    }

    /// <summary>The length of the run of tiles in the order with the same side open, through this one along its wall.</summary>
    private int Run(TilePos p, int dx, int dy, HashSet<TilePos> set)
    {
        int ax = dx == 0 ? 1 : 0, ay = dy == 0 ? 1 : 0; // along the wall
        int n = 1;
        for (int s = -1; s <= 1; s += 2)
            for (var q = p.Offset(ax * s, ay * s, 0); set.Contains(q) && Open(q.Offset(dx, dy, 0)); q = q.Offset(ax * s, ay * s, 0)) n++;
        return n;
    }

    /// <summary>The tiles beside this one in its surface: along the wall and up and down it, or beside it on a floor.</summary>
    private static TilePos[] Neighbours(TilePos p, byte f)
    {
        if (f == 4) return [p.Offset(1, 0, 0), p.Offset(-1, 0, 0), p.Offset(0, 1, 0), p.Offset(0, -1, 0)];
        var (dx, _) = SideFaces[f];
        return dx != 0 ? [p.Offset(0, 1, 0), p.Offset(0, -1, 0), p.Offset(0, 0, 1), p.Offset(0, 0, -1)]
                       : [p.Offset(1, 0, 0), p.Offset(-1, 0, 0), p.Offset(0, 0, 1), p.Offset(0, 0, -1)];
    }

    /// <summary>A bay's width between pillars, by the scheme: 2 to 4 tiles.</summary>
    public static int BayWidth(int scheme) => 2 + (int)(((uint)scheme * 2654435761u) >> 7) % 3;

    /// <summary>The columns of a wall N tiles long that stand pillars: both ends and between bays of about the scheme's width,
    /// an odd count of bays (one is the middle), mirrored about the middle. None under 3 tiles.</summary>
    public static bool[] PillarColumns(int n, int scheme)
    {
        var pillar = new bool[Math.Max(0, n)];
        if (n < 3) return pillar;
        int b = BayWidth(scheme);
        int m = Math.Max(1, ((n - 1) * 2 + b + 1) / (2 * (b + 1))); // bays
        if (m % 2 == 0) m = n - 1 >= 2 * (m + 1) ? m + 1 : m - 1;
        m = Math.Max(1, m);
        for (int k = 0; k <= m / 2; k++)
        {
            int at = (k * (n - 1) * 2 + m) / (2 * m);
            pillar[at] = true;
            pillar[n - 1 - at] = true; // mirrored
        }
        return pillar;
    }

    private int LayWall(List<TilePos> comp, byte f, int scheme)
    {
        var (dx, _) = SideFaces[f];
        int ax = dx != 0 ? 0 : 1, ay = dx != 0 ? 1 : 0; // along the wall
        int U(TilePos p) => dx != 0 ? p.Y : p.X;
        int u0 = int.MaxValue, u1 = int.MinValue, v0 = int.MaxValue, v1 = int.MinValue;
        foreach (var p in comp) { u0 = Math.Min(u0, U(p)); u1 = Math.Max(u1, U(p)); v0 = Math.Min(v0, p.Z); v1 = Math.Max(v1, p.Z); }
        int n = u1 - u0 + 1, h = v1 - v0 + 1;
        if (comp.Count == 1) { _plans[comp[0]] = new EngravePlan(scheme, EngraveRole.Lone, f, 0, 1, 0, 1, 0, 1, 15); return 1; }
        var pillar = PillarColumns(n, scheme);
        var inComp = new HashSet<TilePos>(comp);
        foreach (var p in comp)
        {
            int u = U(p) - u0;
            int left = u, right = u; // the pillars either side of this column (past the wall's ends if none)
            if (!pillar[u])
            {
                while (left >= 0 && !pillar[left]) left--;
                while (right < n && !pillar[right]) right++;
            }
            int bay = u - left - 1, bayLen = right - left - 1;
            bool centre = !pillar[u] && left + right == n - 1 && Math.Abs(2 * bay - (bayLen - 1)) <= (bayLen % 2 == 1 ? 0 : 1);
            var role = pillar[u] ? EngraveRole.Pillar : centre ? EngraveRole.Centre : EngraveRole.Bay;
            byte mask = 0;
            if (!inComp.Contains(p.Offset(-ax, -ay, 0))) mask |= 1;
            if (!inComp.Contains(p.Offset(ax, ay, 0))) mask |= 2;
            if (!inComp.Contains(p.Offset(0, 0, -1))) mask |= 4;
            if (!inComp.Contains(p.Offset(0, 0, 1))) mask |= 8;
            _plans[p] = new EngravePlan(scheme, role, f, (short)Math.Min(u, 4095), (short)Math.Min(n, 4095), (short)(p.Z - v0), (short)h,
                (byte)Math.Clamp(bay, 0, 63), (byte)Math.Clamp(bayLen, 1, 63), mask);
        }
        return comp.Count;
    }

    private int LayFloor(List<TilePos> comp, int scheme)
    {
        int u0 = int.MaxValue, u1 = int.MinValue, v0 = int.MaxValue, v1 = int.MinValue;
        foreach (var p in comp) { u0 = Math.Min(u0, p.X); u1 = Math.Max(u1, p.X); v0 = Math.Min(v0, p.Y); v1 = Math.Max(v1, p.Y); }
        int w = u1 - u0 + 1, h = v1 - v0 + 1;
        if (comp.Count == 1) { _plans[comp[0]] = new EngravePlan(scheme, EngraveRole.Lone, 4, 0, 1, 0, 1, 0, 1, 15); return 1; }
        int least = Math.Min(w, h);
        int k = least >= 9 ? 5 : least >= 5 ? 3 : least >= 3 ? 1 : 0; // the medallion's size
        var inComp = new HashSet<TilePos>(comp);
        foreach (var p in comp)
        {
            int u = p.X - u0, v = p.Y - v0;
            byte mask = 0;
            if (!inComp.Contains(p.Offset(-1, 0, 0))) mask |= 1;
            if (!inComp.Contains(p.Offset(1, 0, 0))) mask |= 2;
            if (!inComp.Contains(p.Offset(0, -1, 0))) mask |= 4;
            if (!inComp.Contains(p.Offset(0, 1, 0))) mask |= 8;
            var role = (mask & 3) != 0 && (mask & 12) != 0 ? EngraveRole.Corner
                : mask != 0 ? EngraveRole.Border
                : k > 0 && Math.Abs(2 * u - (w - 1)) < k && Math.Abs(2 * v - (h - 1)) < k ? EngraveRole.Medallion
                : EngraveRole.Field;
            _plans[p] = new EngravePlan(scheme, role, 4, (short)Math.Min(u, 4095), (short)Math.Min(w, 4095), (short)Math.Min(v, 4095), (short)Math.Min(h, 4095),
                (byte)k, 1, mask);
        }
        return comp.Count;
    }

    // ---- Saves and hashes ------------------------------------------------------------------------------------------

    private static long HashPlan(EngravePlan q) =>
        q.Scheme * 17L + (int)q.Role * 101 + q.Face * 7 + q.U * 31 + q.ULen * 37 + q.V * 41 + q.VLen * 43 + q.Bay * 47 + q.BayLen * 53 + q.Mask * 59;

    internal long Hash()
    {
        long h = _order.Count;
        foreach (var p in _order)
        {
            var e = _at[p];
            h = h * 1000003 + p.X * 7 + p.Y * 13 + p.Z * 3 + e.Design * 31L + e.Quality * 5 + e.Faction + HashPlan(e.Plan);
        }
        long plans = _plans.Count;
        foreach (var (p, q) in _plans) plans += ((p.X * 73856093L) ^ (p.Y * 19349663L) ^ (p.Z * 83492791L)) * 3 + HashPlan(q); // a sum: order-free
        return h * 31 + plans;
    }

    private static void Write(BinaryWriter w, EngravePlan q)
    {
        w.Write(q.Scheme); w.Write((byte)q.Role); w.Write(q.Face); w.Write(q.U); w.Write(q.ULen); w.Write(q.V); w.Write(q.VLen);
        w.Write(q.Bay); w.Write(q.BayLen); w.Write(q.Mask);
    }

    private static EngravePlan ReadPlan(BinaryReader r) =>
        new(r.ReadInt32(), (EngraveRole)r.ReadByte(), r.ReadByte(), r.ReadInt16(), r.ReadInt16(), r.ReadInt16(), r.ReadInt16(),
            r.ReadByte(), r.ReadByte(), r.ReadByte());

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_order.Count);
        foreach (var p in _order)
        {
            var e = _at[p];
            Net.SnapIO.Write(w, p); w.Write(e.Design); w.Write((byte)e.Quality); w.Write(e.Faction); w.Write(e.Tick);
            Write(w, e.Plan); // version 93
        }
        var waiting = new List<TilePos>(_plans.Keys);
        waiting.Sort((p, q) => p.Z != q.Z ? p.Z.CompareTo(q.Z) : p.Y != q.Y ? p.Y.CompareTo(q.Y) : p.X.CompareTo(q.X));
        w.Write(waiting.Count);
        foreach (var p in waiting) { Net.SnapIO.Write(w, p); Write(w, _plans[p]); }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _at.Clear();
        _order.Clear();
        _plans.Clear();
        bool plans = !Net.SnapIO.Before(93);
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var p = Net.SnapIO.ReadPos(r);
            var e = new Engraving(r.ReadInt32(), r.ReadByte(), r.ReadInt32(), r.ReadInt64(), plans ? ReadPlan(r) : default);
            _at[p] = e;
            _order.Add(p);
        }
        if (plans)
            for (int n = r.ReadInt32(); n > 0; n--) { var p = Net.SnapIO.ReadPos(r); _plans[p] = ReadPlan(r); }
        Version++;
    }
}
