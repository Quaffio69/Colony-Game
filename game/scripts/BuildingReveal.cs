using Colony.Core;
using Colony.Core.Industry;
using Colony.Core.World;
using Godot;
using Cells = System.Collections.Generic.HashSet<Colony.Core.World.TilePos>;

namespace ColonyGame;

/// <summary>
/// Opens up the building under the cursor (else round the selected room): everything over the storey looked into, the
/// storeys above with their walls, floors, furniture and folk, and the roofs, rises apart (an exploded view) and
/// dissolves; letting go settles it back. A storey is a room's cells, or the cells walls shut in together
/// (<see cref="Enclosure"/>), so a house opens whether or not it is zoned. Drawn by the shaders
/// (<c>reveal.gdshaderinc</c>) from global shader parameters: a box over the building from the top of that storey up,
/// and how far it is open. Two slots, so the building the cursor left settles back while the next one opens. The hover
/// ray passes through what is lifted (<see cref="Hides"/>), so it reaches the storey shown instead of the one lifted off it.
/// </summary>
public partial class BuildingReveal : Node
{
    private const float Seconds = 0.28f; // to open or settle
    private const float Pad = 0.3f;      // round the footprint: takes in the thin walls on its outer edges
    private const int MaxStorey = 600;   // cells a walled-in storey may have (more: it is outdoors)

    private sealed class Slot
    {
        public Cells Storey = new();  // the cells of the storey looked into
        public Vector3 Lo = new(1e9f, 1e9f, 1e9f), Hi = new(-1e9f, -1e9f, -1e9f); // Godot world space
        public int X0, Y0, X1, Y1, Z; // the box in cells: hidden from level Z + 1 up
        public float Open;            // 0..1, linear (eased for the shaders)
        public bool Live => Storey.Count > 0;
    }

    private ColonySim _sim = null!;
    private System.Func<TilePos?> _hovered = null!;
    private System.Func<Room?> _selected = null!;
    private Slot _a = new(), _b = new();
    private (long, long, int) _revision;
    private TilePos? _lastCell;
    private Cells? _lastStorey; // what _lastCell was found in (null: no building)
    private (float T, Vector3 Lo, Vector3 Hi) _sentA = (-1, default, default), _sentB = (-1, default, default);

    /// <param name="hovered">The open cell the cursor is on (the first indoor cell its ray enters), or null.</param>
    /// <param name="selected">The selected room: opened while the cursor is on no building.</param>
    public void Initialize(ColonySim sim, System.Func<TilePos?> hovered, System.Func<Room?> selected)
    {
        _sim = sim;
        _hovered = hovered;
        _selected = selected;
    }

    /// <summary>A cell lifted off the storey being looked into (the hover ray goes through it).</summary>
    public bool Hides(int x, int y, int z) =>
        _a.Live && z > _a.Z && x >= _a.X0 && x <= _a.X1 && y >= _a.Y0 && y <= _a.Y1;

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        var revision = (_sim.World.Revision, _sim.World.EdgeRevision, _sim.Rooms.Version);
        bool changed = revision != _revision;
        _revision = revision;
        if (changed) _lastCell = null;

        // The storey to open: the cursor's (kept while it stays inside it), else the selected room's.
        Cells? want = null;
        if (_hovered() is { } cell)
        {
            if (!changed && _a.Storey.Contains(cell)) want = _a.Storey;
            else if (!changed && _b.Storey.Contains(cell)) want = _b.Storey;
            else
            {
                if (_lastCell != cell) (_lastCell, _lastStorey) = (cell, StoreyAt(cell));
                want = _lastStorey;
            }
        }
        if (want == null && _selected() is { Cells.Count: > 0 } room)
        {
            var first = System.Linq.Enumerable.First(room.Cells);
            foreach (var c in room.Cells) if ((c.Z, c.Y, c.X).CompareTo((first.Z, first.Y, first.X)) < 0) first = c; // its lowest storey
            want = !changed && _a.Storey.Contains(first) ? _a.Storey : !changed && _b.Storey.Contains(first) ? _b.Storey : StoreyOf(room, first);
        }
        // Found afresh after a change elsewhere but the same cells: the same storey (it stays open).
        if (want != null && want != _a.Storey && _a.Live && want.SetEquals(_a.Storey)) _a.Storey = want;

        if (want != _a.Storey && !(want == null && !_a.Live))
        {
            if (want != null && want == _b.Storey) (_a, _b) = (_b, _a); // back to the one settling: it opens again from where it is
            else
            {
                if (_a.Live && _a.Open > 0) _b = _a; // the one left settles back (a third one still settling just snaps)
                _a = want == null ? new Slot() : Fit(want, 0);
            }
        }
        else if (changed && _a.Live) _a = Fit(_a.Storey, _a.Open); // walls or floors changed: re-fit, keep the progress

        float step = (float)delta / Seconds;
        _a.Open = Mathf.MoveToward(_a.Open, _a.Live ? 1f : 0f, step);
        _b.Open = Mathf.MoveToward(_b.Open, 0f, step);
        if (_b.Open <= 0 && _b.Live) _b = new Slot();
        Send(ref _sentA, _a, "reveal_lo_a", "reveal_hi_a", "reveal_a");
        Send(ref _sentB, _b, "reveal_lo_b", "reveal_hi_b", "reveal_b");
    }

    private static void Send(ref (float T, Vector3 Lo, Vector3 Hi) sent, Slot s, string lo, string hi, string t)
    {
        var now = (Mathf.SmoothStep(0f, 1f, s.Open), s.Lo, s.Hi);
        if (now == sent) return;
        sent = now;
        RenderingServer.GlobalShaderParameterSet(lo, s.Lo);
        RenderingServer.GlobalShaderParameterSet(hi, s.Hi);
        RenderingServer.GlobalShaderParameterSet(t, now.Item1);
    }

    /// <summary>The storey a cell belongs to: its room's cells, or the cells walled in with it; null outdoors.</summary>
    private Cells? StoreyAt(TilePos cell) => StoreyAt(cell, out _);

    /// <param name="reached">The cells looked at (all of the storey; outdoors, those the fill got to before it gave up).</param>
    private Cells? StoreyAt(TilePos cell, out Cells reached)
    {
        if (_sim.Rooms.RoomAt(cell) is { } room) return reached = StoreyOf(room, cell);
        reached = new Cells();
        return Enclosure.Fill(_sim.World, cell, MaxStorey, reached) ? reached : null;
    }

    /// <summary>
    /// The storey of a room a cell is on: the room's cells on its level. A room may span several (a building's upper
    /// floors and the hall dug under it are one room), and on sloping ground one level is the high side's ground floor
    /// and the low side's upper floor at once, so a storey is a level, as a slice of the view is, with what is walled in
    /// with it on that level (the low side's upper floor, unzoned).
    /// </summary>
    private Cells StoreyOf(Room room, TilePos cell)
    {
        var storey = new Cells();
        foreach (var c in room.Cells) if (c.Z == cell.Z) storey.Add(c);
        var walled = new Cells();
        if (Enclosure.Fill(_sim.World, cell, MaxStorey, walled))
            foreach (var c in walled) if (_sim.Rooms.RoomAt(c) is not { } other || other == room) storey.Add(c);
        return storey;
    }

    /// <summary>
    /// The box over a storey: its footprint and that of every storey stacked on it (found up through the floors), from
    /// the top of the storey to well over the highest roof.
    /// </summary>
    private Slot Fit(Cells storey, float open)
    {
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue, z = int.MaxValue, top = int.MinValue;
        foreach (var c in storey) z = System.Math.Min(z, c.Z);
        var seen = new Cells(storey);
        var queue = new System.Collections.Generic.Queue<Cells>();
        queue.Enqueue(storey);
        while (queue.TryDequeue(out var s))
            foreach (var c in s)
            {
                x0 = System.Math.Min(x0, c.X); y0 = System.Math.Min(y0, c.Y);
                x1 = System.Math.Max(x1, c.X); y1 = System.Math.Max(y1, c.Y);
                top = System.Math.Max(top, c.Z);
                var up = c.Offset(0, 0, 1);
                if (seen.Contains(up) || !_sim.World.InBounds(up)) continue;
                var above = StoreyAt(up, out var reached);
                seen.Add(up);
                seen.UnionWith(reached); // outdoors too: one fill per patch of open air over the roof, not one per cell
                if (above != null) queue.Enqueue(above);
            }
        // Sim (x, y, z) -> Godot (x, z, y). Things are anchored on their storey's floor: the box's floor sits just under
        // the top of the storey looked into, so the next storey's walls and floor (standing there) go and this one's stay.
        return new Slot
        {
            Storey = storey,
            Open = open,
            X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, Z = z,
            Lo = new Vector3(x0 - Pad, z + 1 - 0.01f, y0 - Pad),
            Hi = new Vector3(x1 + 1 + Pad, top + 16, y1 + 1 + Pad),
        };
    }
}
