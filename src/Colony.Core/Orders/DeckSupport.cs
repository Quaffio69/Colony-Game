using Colony.Core.Items;
using Colony.Core.World;

namespace Colony.Core.Orders;

/// <summary>
/// What holds an upper floor up. A deck's boards lie on joists running along rows and columns of the storey's floor (its
/// decks and stairs, and the cells over the roof of a smaller storey below, the attic's ceiling joists). A floor cell
/// <b>bears</b> when the cell under it is rock or stairs, has a wall, door or window on one of its edges (the storey below's
/// walls), or the cell beside it is rock. A deck is <b>held</b> when it bears, when its row or column of floor bears on
/// both sides of it (a span between walls), or when it lies within <see cref="MaxOverhang"/> cells of a bearing cell of its
/// row or column (a jetty on beams and corbels: since the cell just past a wall line rests on the wall's top, an upper storey
/// can jut out <see cref="MaxOverhang"/> + 1 cells past the walls below). Planned walls, stairs, decks and roofs count, so
/// a building going up never falls down half-built. Checked when a storey is planned (<see cref="Houses.SurveyStorey"/>) and
/// after something is taken away (<see cref="AfterRemoval"/>): decks no longer held give way (boards and anything left
/// standing on nothing fall), and so on up.
/// </summary>
public static class DeckSupport
{
    /// <summary>Cells of floor a deck may reach past the last cell that bears (the jetty's beams).</summary>
    public const int MaxOverhang = 1;
    /// <summary>The longest run of floor read each way (a span longer than this has no bearing for it).</summary>
    public const int MaxRun = 48;

    private static readonly (int X, int Y)[] Axes = { (1, 0), (0, 1) };

    /// <summary>Whether the deck (built or planned) in <paramref name="p"/> is held up; <paramref name="extra"/> names more
    /// cells to treat as planned floor (a storey being surveyed).</summary>
    public static bool Held(ColonySim sim, TilePos p, Func<TilePos, bool>? extra = null)
    {
        if (Bears(sim, p)) return true;
        foreach (var (ax, ay) in Axes)
            if (Reach(sim, p, -ax, -ay, extra) <= MaxRun && Reach(sim, p, ax, ay, extra) <= MaxRun) return true; // spanned
        // Cantilevered: a bearing cell of the floor within MaxOverhang each way (a jetty's corner rides a dragon beam).
        for (int dy = -MaxOverhang; dy <= MaxOverhang; dy++)
        for (int dx = -MaxOverhang; dx <= MaxOverhang; dx++)
        {
            var q = p.Offset(dx, dy, 0);
            if ((dx != 0 || dy != 0) && IsFloor(sim, q, extra) && Bears(sim, q)) return true;
        }
        return false;
    }

    /// <summary>Cells along the floor from <paramref name="p"/> to the nearest bearing cell that way (int.MaxValue: none).</summary>
    private static int Reach(ColonySim sim, TilePos p, int dx, int dy, Func<TilePos, bool>? extra)
    {
        for (int k = 1; k <= MaxRun; k++)
        {
            var q = p.Offset(dx * k, dy * k, 0);
            if (!IsFloor(sim, q, extra)) return int.MaxValue;
            if (Bears(sim, q)) return k;
        }
        return int.MaxValue;
    }

    /// <summary>A cell of a storey's floor: a deck or stair (built or planned), or over a roof (built or planned).</summary>
    public static bool IsFloor(ColonySim sim, TilePos q, Func<TilePos, bool>? extra = null)
    {
        var w = sim.World;
        if (!w.InBounds(q) || q.Z < 1) return false;
        var t = w.Get(q);
        if (t == TileType.Deck || TileInfo.IsStair(t)) return true;
        if (TileInfo.IsSolid(t)) return false;
        if (extra?.Invoke(q) == true) return true;
        if (sim.Constructions.At(q) is { Kind: StructureKind.Deck or StructureKind.Stair }) return true;
        var below = q.Offset(0, 0, -1);
        return w.RoofAt(below) != 0 || sim.Constructions.CoverAt(below, true) != null;
    }

    /// <summary>Whether a floor cell rests on something: rock or stairs under it, a wall (built or planned) on an edge of
    /// the cell under it, or rock beside it.</summary>
    public static bool Bears(ColonySim sim, TilePos q)
    {
        var w = sim.World;
        var b = q.Offset(0, 0, -1);
        if (!w.InBounds(b)) return false;
        var tb = w.Get(b);
        if (TileInfo.IsSolid(tb) || TileInfo.IsStair(tb)) return true;
        if (sim.Constructions.At(b) is { Kind: StructureKind.Stair or StructureKind.Wall }) return true;
        if (EdgeAround(sim, b)) return true;
        if (Solid(w, q.Offset(1, 0, 0)) || Solid(w, q.Offset(-1, 0, 0)) || Solid(w, q.Offset(0, 1, 0)) || Solid(w, q.Offset(0, -1, 0))) return true;
        // Its joists on the lip of a drop: rock beside the cell under it (a floor built out over a cliff edge, a bridge's ends).
        return Solid(w, b.Offset(1, 0, 0)) || Solid(w, b.Offset(-1, 0, 0)) || Solid(w, b.Offset(0, 1, 0)) || Solid(w, b.Offset(0, -1, 0));
    }

    private static bool Solid(VoxelWorld w, TilePos p) => w.InBounds(p) && TileInfo.IsSolid(w.Get(p));

    /// <summary>A wall, door or window, built or planned, touching the cell: on one of its edges, or meeting one of its
    /// corners (the cell past a building's corner rests on the corner post).</summary>
    public static bool EdgeAround(ColonySim sim, TilePos b)
    {
        var w = sim.World;
        var bps = sim.Constructions;
        bool At(int x, int y, int side)
        {
            var cell = new TilePos(x, y, b.Z);
            return w.InBounds(cell) && (EdgeInfo.Kind(w.Edge(cell, side)) != EdgeKind.None || bps.EdgeAt(cell, side) != null);
        }
        // The edges meeting each corner (vx, vy) of the cell: the north edges of the cells below-left and below-right of it
        // (along y = vy), the east edges of the cells below-left and above-left (along x = vx).
        for (int vy = b.Y; vy <= b.Y + 1; vy++)
        for (int vx = b.X; vx <= b.X + 1; vx++)
            if (At(vx - 1, vy - 1, EdgeInfo.North) || At(vx, vy - 1, EdgeInfo.North) || At(vx - 1, vy - 1, EdgeInfo.East) || At(vx - 1, vy, EdgeInfo.East))
                return true;
        return false;
    }

    /// <summary>
    /// Whether a built deck juts out past the storey below it, for the view's beams and corbels: the direction (0..3: +x,
    /// +y, -x, -y) out of the building, or -1. The cell under it is outside when, going some way along its level under
    /// the floor above (decks and stairs, or roofs), one comes out from under it without crossing a wall.
    /// </summary>
    public static int JutsOut(VoxelWorld w, TilePos p)
    {
        if (!w.InBounds(p) || w.Get(p) != TileType.Deck) return -1;
        var b = p.Offset(0, 0, -1);
        if (!w.InBounds(b) || TileInfo.IsSolid(w.Get(b)) || TileInfo.IsStair(w.Get(b))) return -1;
        bool Covered(TilePos c)
        {
            if (w.RoofAt(c) != 0) return true;
            var up = c.Offset(0, 0, 1);
            return w.InBounds(up) && (w.Get(up) == TileType.Deck || TileInfo.IsStair(w.Get(up)));
        }
        for (int dir = 0; dir < 4; dir++)
        {
            var (dx, dy) = Dir(dir);
            var c = b;
            for (int k = 0; k <= Houses.MaxSide; k++)
            {
                // Crossing the edge from c to the next cell.
                var (owner, side) = dx > 0 ? (c, EdgeInfo.East) : dx < 0 ? (c.Offset(-1, 0, 0), EdgeInfo.East) : dy > 0 ? (c, EdgeInfo.North) : (c.Offset(0, -1, 0), EdgeInfo.North);
                if (!w.InBounds(owner) || EdgeInfo.Kind(w.Edge(owner, side)) != EdgeKind.None) break; // a wall that way: inside
                c = c.Offset(dx, dy, 0);
                if (!w.InBounds(c) || TileInfo.IsSolid(w.Get(c))) break;
                if (!Covered(c)) return dir; // out from under the building
            }
        }
        return -1;
    }

    public static (int X, int Y) Dir(int dir) => dir switch { 0 => (1, 0), 1 => (0, 1), 2 => (-1, 0), _ => (0, -1) };

    // ---- Giving way ----------------------------------------------------------------------------------------

    /// <summary>
    /// Something at <paramref name="cell"/> was taken away (dug out, demolished): every built deck that may have rested on
    /// it (along its rows and columns, at its level and the one above) is checked, and those no longer held give way.
    /// Returns how many cells of floor fell.
    /// </summary>
    public static int AfterRemoval(ColonySim sim, TilePos cell) => AfterRemoval(sim, cell, cell);

    /// <summary>As <see cref="AfterRemoval(ColonySim, TilePos)"/>, for everything in a box of cells.</summary>
    public static int AfterRemoval(ColonySim sim, TilePos a, TilePos b)
    {
        int x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y);
        int z0 = Math.Min(a.Z, b.Z), z1 = Math.Max(a.Z, b.Z) + 1;
        var queue = new Queue<TilePos>();
        var queued = new HashSet<TilePos>();
        void Consider(TilePos p)
        {
            if (sim.World.InBounds(p) && sim.World.Get(p) == TileType.Deck && queued.Add(p)) queue.Enqueue(p);
        }
        void Around(int cx0, int cy0, int cx1, int cy1, int lo, int hi)
        {
            // The rows and columns through the changed cells (and those beside them), MaxRun + 1 each way.
            int r = MaxRun + 1;
            for (int z = lo; z <= hi; z++)
            {
                if (z < 1 || z >= sim.World.Height) continue;
                if ((long)(cx1 - cx0 + 3) * (cy1 - cy0 + 3) <= 9)
                {
                    for (int y = cy0 - 1; y <= cy1 + 1; y++)
                    for (int x = cx0 - r; x <= cx1 + r; x++) Consider(new TilePos(x, y, z));
                    for (int x = cx0 - 1; x <= cx1 + 1; x++)
                    for (int y = cy0 - r; y <= cy1 + r; y++) Consider(new TilePos(x, y, z));
                }
                else
                {
                    for (int y = cy0 - r; y <= cy1 + r; y++)
                    for (int x = cx0 - r; x <= cx1 + r; x++)
                    {
                        // Only the band within reach of the box's rows or columns.
                        bool row = y >= cy0 - 1 && y <= cy1 + 1, col = x >= cx0 - 1 && x <= cx1 + 1;
                        if (row || col) Consider(new TilePos(x, y, z));
                    }
                }
            }
        }
        Around(x0, y0, x1, y1, z0, z1);
        int fell = 0;
        TilePos? first = null;
        while (queue.TryDequeue(out var p) && fell < 4096)
        {
            queued.Remove(p);
            if (sim.World.Get(p) != TileType.Deck || Held(sim, p)) continue;
            GiveWay(sim, p);
            first ??= p;
            fell++;
            Around(p.X, p.Y, p.X, p.Y, p.Z, p.Z + 1);
        }
        if (fell > 0 && first is { } at)
        {
            sim.Announce(fell == 1 ? Lore.Voice.Say(sim, "floor_gave_way", -1, at.X * 7 + at.Y)
                : Lore.Voice.Say(sim, "floors_gave_way", -1, at.X * 7 + at.Y, ("n", $"{fell}")), at: at);
        }
        return fell;
    }

    /// <summary>A deck falls: its boards and roof drop to the floor below, and the walls on its edges with nothing left to
    /// stand on come down with it.</summary>
    private static void GiveWay(ColonySim sim, TilePos p)
    {
        var w = sim.World;
        var bps = sim.Constructions;
        var (mat, n) = Constructions.Cost(StructureKind.Deck, w.FloorAt(p));
        int roof = w.RoofAt(p);
        w.Set(p, TileType.Air);
        sim.Items.Drop(p, mat, n);
        if (roof != 0)
        {
            w.SetRoof(p, 0);
            var (rm, rn) = Constructions.Cost(StructureKind.Roof, roof);
            sim.Items.Drop(p, rm, rn);
        }
        bps.RoofGone(p);
        // (the edge's owning cell and side, the cell on its far side from the deck)
        foreach (var (cell, side, beside) in new[]
                 {
                     (p, EdgeInfo.East, p.Offset(1, 0, 0)), (p, EdgeInfo.North, p.Offset(0, 1, 0)),
                     (p.Offset(-1, 0, 0), EdgeInfo.East, p.Offset(-1, 0, 0)), (p.Offset(0, -1, 0), EdgeInfo.North, p.Offset(0, -1, 0)),
                 })
        {
            if (!w.InBounds(cell) || w.Edge(cell, side) == 0) continue;
            if (w.InBounds(beside) && bps.WillStand(beside)) continue; // the cell beside still holds it
            byte info = w.Edge(cell, side);
            var kind = EdgeInfo.Kind(info) switch { EdgeKind.Door => StructureKind.Door, EdgeKind.Window => StructureKind.Window, _ => StructureKind.EdgeWall };
            w.SetEdge(cell, side, 0);
            var (em, en) = Constructions.Cost(kind, EdgeInfo.Material(info));
            sim.Items.Drop(p, em, en);
        }
        sim.Rooms.ValidateCell(p);
        sim.Items.Resettle(p);
    }
}
