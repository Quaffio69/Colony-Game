using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Orders;

/// <summary>
/// What doors, gates and drawbridges are built of (docs/design/world.md, Doors and gates): wood (planks), banded wood (planks,
/// then iron bands over them), stone (stone blocks) and iron (ingots). The stuff sets what a cell costs and how hard it is to
/// break (<see cref="Balance.DoorCellHp"/>): raiders shut out batter at it.
/// </summary>
public static class DoorMaterials
{
    public const int Wood = 0, Banded = 1, Stone = 2, Iron = 3;

    public static readonly (string Name, string Item, uint Color)[] All =
    [
        ("Wood", "planks", 0xc49a62),
        ("Banded wood", "planks", 0x8a6a44),
        ("Stone", "stone_blocks", 0xb8b8c0),
        ("Iron", "iron_ingot", 0x6b6b73),
    ];

    public static int Count => All.Length;
    public static int Clamp(int material) => Math.Clamp(material, 0, All.Length - 1);
    public static string Name(int material) => All[Clamp(material)].Name;
    /// <summary>What one cell costs (banded wood: its planks; its bands are a second piece of work, <see cref="BandCost"/>).</summary>
    public static BuildCost CellCost(int material, int cells = 1) => new(Catalog.Item(All[Clamp(material)].Item), Balance.DoorCellCost * cells);
    public static BuildCost BandCost(int cells = 1) => new(Catalog.Item("iron_ingot"), Balance.DoorBandIron * cells);
    /// <summary>Pieces of work a cell takes: banded wood two (the planks, then the bands), the rest one.</summary>
    public static int Stages(int material) => Clamp(material) == Banded ? 2 : 1;
    /// <summary>Hit points of a whole door or drawbridge of <paramref name="cells"/> cells, all built.</summary>
    public static int MaxHp(int material, int cells) => (int)(Balance.DoorCellHp[Clamp(material)] * Math.Sqrt(Math.Max(1, cells)));
}

/// <summary>
/// A door built with the door tool: one entity of <see cref="Width"/> x <see cref="Height"/> cells of door on a straight run of
/// cell edges (a postern, a hall's double doors, a great gate up to <see cref="Balance.GateMaxSide"/> each way), built row by row
/// from the bottom. Open, everyone walks through; shut, nobody does, and raiders shut out batter it down.
/// </summary>
public sealed class Gate
{
    public int Id { get; internal init; }
    public int Faction { get; internal init; }
    /// <summary>The cell owning its first bottom edge; it runs <see cref="Width"/> cells along its <see cref="Side"/>'s line (+y for
    /// an east edge, +x for a north edge) and <see cref="Height"/> levels up.</summary>
    public TilePos Cell { get; internal init; }
    public int Side { get; internal init; }
    public int Width { get; internal init; }
    public int Height { get; internal init; }
    /// <summary>Its stuff (<see cref="DoorMaterials"/>).</summary>
    public int Material { get; internal init; }
    public bool Shut { get; internal set; }
    /// <summary>What the colony asked for (the gate swings to it at the next tick).</summary>
    public bool WantShut { get; internal set; }
    /// <summary>Hit points battered off it.</summary>
    public int Damage { get; internal set; }
    /// <summary>When raiders last struck it (a notice once a raid, not every blow).</summary>
    public long LastStruck { get; internal set; } = long.MinValue / 2;
    public int Cells => Width * Height;

    /// <summary>The edge of column <paramref name="i"/> (along), row <paramref name="k"/> (up from the bottom).</summary>
    public TilePos EdgeCell(int i, int k) => Gates.Along(Cell, Side, i).Offset(0, 0, k);

    /// <summary>Its edges, the bottom row first.</summary>
    public IEnumerable<TilePos> EdgeCells()
    {
        for (int k = 0; k < Height; k++)
        for (int i = 0; i < Width; i++) yield return EdgeCell(i, k);
    }
}

/// <summary>The colony's doors built with the door tool (<see cref="Gate"/>): planned as one blueprint a cell, each built from
/// the foot of its column once the cell under it stands; shut and opened as one; battered by raiders.</summary>
public sealed class Gates
{
    private readonly List<Gate> _all = new();
    private readonly Dictionary<(TilePos, int), Gate> _byEdge = new(); // (a lookup: never enumerated)
    private int _next = 1;

    public IReadOnlyList<Gate> All => _all;
    public int Version { get; private set; }

    public static TilePos Along(TilePos cell, int side, int i) => side == EdgeInfo.East ? cell.Offset(0, i, 0) : cell.Offset(i, 0, 0);
    private static TilePos Beyond(TilePos cell, int side) => side == EdgeInfo.East ? cell.Offset(1, 0, 0) : cell.Offset(0, 1, 0);

    /// <summary>A gate cell's blueprint material and its built edge's material bits: <see cref="EdgeInfo.DoorGate"/>, the stuff,
    /// and for banded wood <see cref="EdgeInfo.DoorBands"/> (on a blueprint: it is the bands' work; on a built cell: they are still to come).</summary>
    public static int Code(int material, bool bands = false) => EdgeInfo.DoorGate | (bands ? EdgeInfo.DoorBands : 0) | DoorMaterials.Clamp(material);
    public static bool IsCode(int code) => (code & EdgeInfo.DoorGate) != 0;
    public static int MaterialOf(int code) => code & 7;
    /// <summary>What one piece of a gate's work costs (a cell of its stuff, or banded wood's bands).</summary>
    public static BuildCost EdgeCost(int code) => (code & EdgeInfo.DoorBands) != 0 ? DoorMaterials.BandCost() : DoorMaterials.CellCost(MaterialOf(code));

    public Gate? At(TilePos cell, int side) => _byEdge.GetValueOrDefault((cell, side));

    /// <summary>A gate on any of a cell's four sides (or the cell over it, where a click on the ground lands).</summary>
    public Gate? Near(TilePos p)
    {
        if (_all.Count == 0) return null;
        foreach (var q in new[] { p, p.Offset(0, 0, 1) })
            if ((At(q, EdgeInfo.East) ?? At(q, EdgeInfo.North) ?? At(q.Offset(-1, 0, 0), EdgeInfo.East) ?? At(q.Offset(0, -1, 0), EdgeInfo.North)) is { } g) return g;
        return null;
    }

    /// <summary>Why a door <paramref name="width"/> x <paramref name="height"/> can't stand with its first bottom edge on this
    /// one, or null if it can: each bottom cell needs floor on one side (where its column is built from), and every cell above a
    /// clear edge (a built wall is cut through; rock on both sides or another piece is in the way).</summary>
    public static string? CanPlace(ColonySim sim, TilePos cell, int side, int width, int height)
    {
        if (side is not (EdgeInfo.East or EdgeInfo.North)) return "not an edge";
        if (width < 1 || height < 1 || width > Balance.GateMaxSide || height > Balance.GateMaxSide) return $"a door is 1 to {Balance.GateMaxSide} cells wide and tall";
        var w = sim.World;
        var bps = sim.Constructions;
        for (int i = 0; i < width; i++)
        {
            var foot = Along(cell, side, i);
            string where = width > 1 ? $" ({i + 1} along)" : "";
            if (bps.CanPlaceEdge(StructureKind.Door, foot, side) is { } why) return why + where;
            for (int k = 1; k < height; k++)
            {
                var c = foot.Offset(0, 0, k);
                if (!w.InBounds(c) || !w.InBounds(Beyond(c, side))) return "too tall: it runs out of the world";
                if (TileInfo.IsSolid(w.Get(c)) && TileInfo.IsSolid(w.Get(Beyond(c, side)))) return $"rock in the way {k + 1} up{where}";
                if (bps.EdgeAt(c, side) is not null) return $"something is planned in the way {k + 1} up{where}";
                if (EdgeInfo.Kind(w.Edge(c, side)) is EdgeKind.Door or EdgeKind.Window) return $"a door or window is in the way {k + 1} up{where}";
            }
        }
        return null;
    }

    /// <summary>Plans a door: a blueprint a cell, each column's built from the floor at its foot (its materials brought there).</summary>
    internal Gate? Place(ColonySim sim, TilePos cell, int side, int width, int height, int material, int faction)
    {
        if (CanPlace(sim, cell, side, width, height) is not null) return null;
        var g = new Gate { Id = _next++, Faction = faction, Cell = cell, Side = side, Width = width, Height = height, Material = DoorMaterials.Clamp(material) };
        _all.Add(g);
        for (int i = 0; i < width; i++)
        {
            var site = sim.Constructions.SiteOf(Along(cell, side, i), side)!.Value;
            for (int k = 0; k < height; k++)
            {
                var c = g.EdgeCell(i, k);
                _byEdge[(c, side)] = g;
                sim.Constructions.PlaceGateEdge(c, side, site, Code(g.Material), faction);
            }
        }
        Version++;
        return g;
    }

    /// <summary>Whether a gate's cell must wait: it goes up once the cell under it stands (built from the bottom).</summary>
    internal bool Waits(VoxelWorld world, Blueprint bp)
    {
        if (_all.Count == 0 || !bp.IsEdge || bp.Kind != StructureKind.Door || !IsCode(bp.Material) || (bp.Material & EdgeInfo.DoorBands) != 0) return false;
        if (At(bp.EdgeCell, bp.Side) is not { } g || bp.EdgeCell.Z <= g.Cell.Z) return false;
        return EdgeInfo.Kind(world.Edge(bp.EdgeCell.Offset(0, 0, -1), bp.Side)) != EdgeKind.Door;
    }

    /// <summary>A builder finished a cell of a gate: it stands (shut if the gate is); banded wood's planks are followed by its bands.</summary>
    internal void Built(ColonySim sim, Blueprint bp)
    {
        var g = At(bp.EdgeCell, bp.Side);
        int code = bp.Material;
        bool planksOfBanded = MaterialOf(code) == DoorMaterials.Banded && (code & EdgeInfo.DoorBands) == 0;
        int bits = planksOfBanded ? code | EdgeInfo.DoorBands : code & ~EdgeInfo.DoorBands;
        if (g is { Shut: true }) bits |= EdgeInfo.DoorShut;
        sim.World.SetEdge(bp.EdgeCell, bp.Side, EdgeInfo.Make(EdgeKind.Door, bits));
        if (planksOfBanded && g is not null) sim.Constructions.PlaceGateEdge(bp.EdgeCell, bp.Side, bp.Cell, code | EdgeInfo.DoorBands, bp.Faction);
        Version++;
    }

    /// <summary>Pieces of its work done and in all (banded wood: two a cell).</summary>
    public (int Done, int Total) Progress(VoxelWorld world, Gate g)
    {
        int per = DoorMaterials.Stages(g.Material), done = 0;
        foreach (var c in g.EdgeCells())
        {
            byte e = world.Edge(c, g.Side);
            if (EdgeInfo.Kind(e) != EdgeKind.Door) continue;
            done += per == 2 && (EdgeInfo.Material(e) & EdgeInfo.DoorBands) != 0 ? 1 : per;
        }
        return (done, per * g.Cells);
    }

    public bool Complete(VoxelWorld world, Gate g) => Progress(world, g) is var (done, total) && done == total;

    /// <summary>Hit points it has at most as built so far (in proportion to the work done) and has left.</summary>
    public (int Hp, int Max) Health(VoxelWorld world, Gate g)
    {
        var (done, total) = Progress(world, g);
        int max = (int)((long)DoorMaterials.MaxHp(g.Material, g.Cells) * done / Math.Max(1, total));
        return (Math.Max(0, max - g.Damage), max);
    }

    /// <summary>Asks for a gate shut or opened (it swings at the next tick).</summary>
    internal void Want(Gate g, bool shut)
    {
        if (g.WantShut == shut) return;
        g.WantShut = shut;
        Version++;
    }

    /// <summary>Each tick: gates asked the other way swing; now and then one whose cells are all gone (cancelled, fallen with the
    /// floor they stood on) is struck off.</summary>
    internal void Tick(ColonySim sim)
    {
        if (_bars.Count > 0 && sim.Tick % 97 == 0) PruneBars(sim);
        for (int i = 0; i < _all.Count; i++)
        {
            var g = _all[i];
            if (g.WantShut != g.Shut) Swing(sim.World, g, g.WantShut);
            if ((sim.Tick + g.Id) % 97 == 0 && Gone(sim, g))
            {
                Forget(g);
                i--;
            }
        }
    }

    private void Swing(VoxelWorld world, Gate g, bool shut)
    {
        foreach (var c in g.EdgeCells())
        {
            byte e = world.Edge(c, g.Side);
            if (EdgeInfo.Kind(e) != EdgeKind.Door) continue;
            int bits = shut ? EdgeInfo.Material(e) | EdgeInfo.DoorShut : EdgeInfo.Material(e) & ~EdgeInfo.DoorShut;
            world.SetEdge(c, g.Side, EdgeInfo.Make(EdgeKind.Door, bits));
        }
        g.Shut = shut;
        Version++;
    }

    private static bool Gone(ColonySim sim, Gate g)
    {
        foreach (var c in g.EdgeCells())
            if (EdgeInfo.Kind(sim.World.Edge(c, g.Side)) == EdgeKind.Door || sim.Constructions.EdgeAt(c, g.Side) is not null) return false;
        return true;
    }

    private void Forget(Gate g)
    {
        foreach (var c in g.EdgeCells())
            if (_byEdge.GetValueOrDefault((c, g.Side)) == g) _byEdge.Remove((c, g.Side));
        _all.Remove(g);
        Version++;
    }

    /// <summary>Calls off what is still to build of a gate (delivered materials stay as loose piles); what stands, stands.</summary>
    internal void Cancel(ColonySim sim, Gate g)
    {
        foreach (var c in g.EdgeCells())
            if (sim.Constructions.EdgeAt(c, g.Side) is { } bp) sim.Constructions.Remove(bp);
        if (Gone(sim, g)) Forget(g);
        else Version++;
    }

    /// <summary>Takes a gate down whole: its plans called off, its cells' materials left at the foot of each column
    /// (<paramref name="share"/> of them: all when taken down, a quarter of a broken one's as wreckage).</summary>
    internal void Remove(ColonySim sim, Gate g, float share = 1f)
    {
        foreach (var c in g.EdgeCells())
            if (sim.Constructions.EdgeAt(c, g.Side) is { } bp) sim.Constructions.Remove(bp);
        var stuff = DoorMaterials.CellCost(g.Material).Material;
        for (int i = 0; i < g.Width; i++)
        {
            int cells = 0, bands = 0;
            for (int k = 0; k < g.Height; k++)
            {
                var c = g.EdgeCell(i, k);
                byte e = sim.World.Edge(c, g.Side);
                if (EdgeInfo.Kind(e) != EdgeKind.Door) continue;
                cells++;
                if (g.Material == DoorMaterials.Banded && (EdgeInfo.Material(e) & EdgeInfo.DoorBands) == 0) bands++;
                sim.World.SetEdge(c, g.Side, 0);
            }
            var foot = g.EdgeCell(i, 0);
            var site = sim.Constructions.SiteOf(foot, g.Side) ?? foot;
            int n = (int)(DoorMaterials.CellCost(g.Material, cells).Count * share), iron = (int)(DoorMaterials.BandCost(bands).Count * share);
            if (n > 0) sim.Items.Drop(site, stuff, n);
            if (iron > 0) sim.Items.Drop(site, DoorMaterials.BandCost().Material, iron);
        }
        Forget(g);
    }

    /// <summary>A blow from a raider shut out: true if it broke the gate down (it falls in, a quarter of its stuff lying as wreckage).</summary>
    internal bool Strike(ColonySim sim, Gate g, int blow)
    {
        bool first = sim.Tick - g.LastStruck > Balance.RaidTicks / 4;
        g.LastStruck = sim.Tick;
        g.Damage += blow;
        Version++;
        var at = g.EdgeCell(g.Width / 2, 0);
        if (Health(sim.World, g).Hp > 0)
        {
            if (first) sim.Announce($"Raiders are battering at your {Noun(g)} of {DoorMaterials.Name(g.Material).ToLowerInvariant()}", g.Faction, EventKind.Raid, at: at);
            return false;
        }
        sim.Announce($"Raiders have broken down your {Noun(g)} of {DoorMaterials.Name(g.Material).ToLowerInvariant()}!", g.Faction, EventKind.Loss, at: at);
        Remove(sim, g, 0.25f);
        return true;
    }

    // ---- Barred plain doors ------------------------------------------------------------------------------------

    /// <summary>A plain door (a house's, one of planks on a wall's edge) barred: nobody opens it, the colony's own people neither,
    /// until it is unbarred; raiders shut out batter it as they would a gate.</summary>
    public sealed class Bar
    {
        public TilePos Cell { get; internal init; }
        public int Side { get; internal init; }
        public int Faction { get; internal init; }
        public int Damage { get; internal set; }
        public long LastStruck { get; internal set; } = long.MinValue / 2;
    }

    private readonly List<Bar> _bars = new();
    public IReadOnlyList<Bar> Bars => _bars;

    /// <summary>The plain door (not one built with the door tool) on an edge: <paramref name="side"/> of the cell, or with side
    /// -1 any of its four sides (or the cell over it, where a click on the ground lands). Its owning cell and side, or null.</summary>
    public static (TilePos Cell, int Side)? PlainDoor(VoxelWorld w, TilePos p, int side = -1)
    {
        bool Plain(TilePos c, int s) => w.InBounds(c) && EdgeInfo.Kind(w.Edge(c, s)) == EdgeKind.Door && !EdgeInfo.IsGateDoor(w.Edge(c, s));
        if (side is EdgeInfo.East or EdgeInfo.North) return Plain(p, side) ? (p, side) : null;
        foreach (var q in new[] { p, p.Offset(0, 0, 1) })
        {
            if (Plain(q, EdgeInfo.East)) return (q, EdgeInfo.East);
            if (Plain(q, EdgeInfo.North)) return (q, EdgeInfo.North);
            if (Plain(q.Offset(-1, 0, 0), EdgeInfo.East)) return (q.Offset(-1, 0, 0), EdgeInfo.East);
            if (Plain(q.Offset(0, -1, 0), EdgeInfo.North)) return (q.Offset(0, -1, 0), EdgeInfo.North);
        }
        return null;
    }

    public bool Barred(TilePos cell, int side) => _bars.Exists(b => b.Cell == cell && b.Side == side);

    /// <summary>Bars or unbars a plain door (true if it is one). Barred, it blocks like a wall.</summary>
    internal bool SetBar(ColonySim sim, TilePos cell, int side, int faction, bool barred)
    {
        if (PlainDoor(sim.World, cell, side) is not { } d) return false;
        byte e = sim.World.Edge(d.Cell, d.Side);
        int bits = barred ? EdgeInfo.Material(e) | EdgeInfo.DoorShut : EdgeInfo.Material(e) & ~EdgeInfo.DoorShut;
        if (bits != EdgeInfo.Material(e)) sim.World.SetEdge(d.Cell, d.Side, EdgeInfo.Make(EdgeKind.Door, bits));
        int at = _bars.FindIndex(b => b.Cell == d.Cell && b.Side == d.Side);
        if (barred && at < 0) _bars.Add(new Bar { Cell = d.Cell, Side = d.Side, Faction = faction });
        else if (!barred && at >= 0) _bars.RemoveAt(at);
        Version++;
        return true;
    }

    /// <summary>A raider's blow on a barred door: broken, it falls (a plank left of it) and the way is open.</summary>
    internal void Strike(ColonySim sim, Bar b, int blow)
    {
        bool first = sim.Tick - b.LastStruck > Balance.RaidTicks / 4;
        b.LastStruck = sim.Tick;
        b.Damage += blow;
        Version++;
        if (b.Damage < DoorMaterials.MaxHp(DoorMaterials.Wood, 1))
        {
            if (first) sim.Announce("Raiders are battering at a barred door", b.Faction, EventKind.Raid, at: b.Cell);
            return;
        }
        sim.Announce("Raiders have broken down a barred door!", b.Faction, EventKind.Loss, at: b.Cell);
        sim.World.SetEdge(b.Cell, b.Side, 0);
        sim.Items.Drop(sim.Constructions.SiteOf(b.Cell, b.Side) ?? b.Cell, ItemType.Plank, 1);
        _bars.Remove(b);
    }

    /// <summary>Now and then: bars on doors no longer there (taken down, fallen) are struck off.</summary>
    private void PruneBars(ColonySim sim)
    {
        for (int i = _bars.Count - 1; i >= 0; i--)
            if (PlainDoor(sim.World, _bars[i].Cell, _bars[i].Side) is null) { _bars.RemoveAt(i); Version++; }
    }

    /// <summary>"door", "double door" or "gate", by its size.</summary>
    public static string Noun(Gate g) => g.Width * g.Height >= 6 || g.Height >= 3 ? "gate" : g.Width == 2 ? "double door" : "door";

    // ---- Raiders at the door -----------------------------------------------------------------------------------

    /// <summary>
    /// What a raider shut out of a colony can batter: the nearest shut gate of the colony (or raised drawbridge whose foot it
    /// can reach in a ditch) with a cell beside its bottom row it can stand in, from its component. Null: none.
    /// </summary>
    internal static (object Thing, TilePos Stand)? BarrierFor(ColonySim sim, int colony, TilePos from, int component)
    {
        (object Thing, TilePos Stand)? best = null;
        long bestD = long.MaxValue;
        void Offer(object thing, TilePos s)
        {
            if (!sim.World.InBounds(s) || !Movement.IsStandable(sim.World, s) || sim.Connectivity.ComponentOf(s) != component) return;
            long d = Math.Max(Math.Abs(s.X - from.X), Math.Abs(s.Y - from.Y)) + 2L * Math.Abs(s.Z - from.Z);
            if (d < bestD) (best, bestD) = ((thing, s), d);
        }
        foreach (var g in sim.Gates._all)
        {
            if (!g.Shut || g.Faction != colony) continue;
            for (int i = 0; i < g.Width; i++)
            {
                var c = g.EdgeCell(i, 0);
                if (EdgeInfo.Kind(sim.World.Edge(c, g.Side)) != EdgeKind.Door) continue;
                Offer(g, c);
                Offer(g, Beyond(c, g.Side));
            }
        }
        foreach (var b in sim.Gates._bars)
        {
            if (b.Faction != colony) continue;
            Offer(b, b.Cell);
            Offer(b, Beyond(b.Cell, b.Side));
        }
        foreach (var b in sim.Drawbridges.All)
        {
            if (!b.Raised || b.Retracts || b.Faction != colony) continue; // (a retracted one is tucked into the bank: nothing to batter)
            foreach (var lane in b.Lanes)
            {
                if (!lane.Built) continue;
                // The leaf stands at the hinge over the gap's near edge: struck from the floor of a ditch under it.
                var under = Drawbridges.Step(lane.Hinge, b.Facing, 1);
                for (int dz = 1; dz <= 3; dz++) Offer(b, under.Offset(0, 0, -dz));
            }
        }
        return best;
    }

    /// <summary>The components on the far side of a colony's shut gates and raised drawbridges from <paramref name="inside"/>:
    /// where a band shut out of it can come onto the map and make for one to batter.</summary>
    internal static IEnumerable<int> Outside(ColonySim sim, int colony, int inside)
    {
        foreach (var g in sim.Gates._all)
        {
            if (!g.Shut || g.Faction != colony) continue;
            var c = g.EdgeCell(g.Width / 2, 0);
            foreach (var s in new[] { c, Beyond(c, g.Side) })
                if (sim.World.InBounds(s) && sim.Connectivity.ComponentOf(s) is var k and >= 0 && k != inside) yield return k;
        }
        foreach (var b in sim.Gates._bars)
        {
            if (b.Faction != colony) continue;
            foreach (var s in new[] { b.Cell, Beyond(b.Cell, b.Side) })
                if (sim.World.InBounds(s) && sim.Connectivity.ComponentOf(s) is var k and >= 0 && k != inside) yield return k;
        }
        foreach (var b in sim.Drawbridges.All)
        {
            if (!b.Raised || b.Faction != colony || b.Lanes.Count == 0) continue;
            var far = Drawbridges.Step(b.Lanes[0].Hinge, b.Facing, b.Lanes[0].Length + 1);
            if (sim.World.InBounds(far) && sim.Connectivity.ComponentOf(far) is var k and >= 0 && k != inside) yield return k;
        }
    }

    /// <summary>A raider's blow on what <see cref="BarrierFor"/> found.</summary>
    internal static void Strike(ColonySim sim, object thing, int blow)
    {
        if (thing is Gate g) sim.Gates.Strike(sim, g, blow);
        else if (thing is Drawbridge b) sim.Drawbridges.Strike(sim, b, blow);
        else if (thing is Bar bar) sim.Gates.Strike(sim, bar, blow);
    }

    // ---- Saves -------------------------------------------------------------------------------------------------

    internal long Hash()
    {
        long h = _all.Count;
        foreach (var g in _all)
            h = h * 1000003 + g.Id * 31L + g.Cell.X * 7 + g.Cell.Y * 13 + g.Cell.Z * 3 + g.Side * 5 + g.Width * 17 + g.Height * 19 + g.Material * 23
                + (g.Shut ? 1 : 0) + (g.WantShut ? 2 : 0) + g.Damage * 29L;
        foreach (var b in _bars) h = h * 31 + b.Cell.X * 7 + b.Cell.Y * 13 + b.Cell.Z * 3 + b.Side + b.Faction * 5 + b.Damage * 11L;
        return h;
    }

    internal void Settle()
    {
        _byEdge.Clear();
        foreach (var g in _all)
            foreach (var c in g.EdgeCells()) _byEdge[(c, g.Side)] = g;
    }

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_next);
        w.Write(_all.Count);
        foreach (var g in _all)
        {
            w.Write(g.Id); w.Write(g.Faction); Net.SnapIO.Write(w, g.Cell); w.Write((byte)g.Side); w.Write((byte)g.Width); w.Write((byte)g.Height);
            w.Write((byte)g.Material); w.Write(g.Shut); w.Write(g.WantShut); w.Write(g.Damage); w.Write(g.LastStruck);
        }
        w.Write(_bars.Count); // 85: barred plain doors
        foreach (var b in _bars) { Net.SnapIO.Write(w, b.Cell); w.Write((byte)b.Side); w.Write(b.Faction); w.Write(b.Damage); w.Write(b.LastStruck); }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _all.Clear();
        _next = r.ReadInt32();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var g = new Gate
            {
                Id = r.ReadInt32(), Faction = r.ReadInt32(), Cell = Net.SnapIO.ReadPos(r), Side = r.ReadByte(), Width = r.ReadByte(), Height = r.ReadByte(),
                Material = r.ReadByte(),
            };
            g.Shut = r.ReadBoolean(); g.WantShut = r.ReadBoolean(); g.Damage = r.ReadInt32(); g.LastStruck = r.ReadInt64();
            _all.Add(g);
        }
        _bars.Clear();
        if (!Net.SnapIO.Before(85))
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                var b = new Bar { Cell = Net.SnapIO.ReadPos(r), Side = r.ReadByte(), Faction = r.ReadInt32() };
                b.Damage = r.ReadInt32(); b.LastStruck = r.ReadInt64();
                _bars.Add(b);
            }
        Settle();
        Version++;
    }
}
