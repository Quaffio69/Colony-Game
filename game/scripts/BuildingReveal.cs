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
/// Alt+wheel steps the open building a storey down or up (its ground floor and the halls dug under it, the tower rooms
/// over its roof): a storey stepped to stays open while the cursor stays over that building.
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
    private (int X0, int Y0, int X1, int Y1)? _pin; // stepped to with Alt+wheel: kept while the cursor is over this footprint
    private int _step;                               // wheel notches waiting for the next frame (+1 up, -1 down)
    private Cells? _storeysOf;                       // what Storeys was counted for
    private const int MaxStack = 24;                 // storeys walked through, either way

    /// <summary>Of the open building, which storey is open and how many there are (from the lowest), for the hover
    /// card's hint; null when nothing is open or it has one storey.</summary>
    public (int At, int Of)? Storeys { get; private set; }
    /// <summary>Dev (--reveal-step=N): storeys to step once a building first opens.</summary>
    public int DevSteps { get; set; }

    public override void _UnhandledInput(InputEvent e)
    {
        // Alt+wheel: a storey down or up (CameraRig leaves the wheel with Alt to this).
        if (e is InputEventMouseButton { Pressed: true, AltPressed: true } mb && _a.Live
            && mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
        {
            _step += mb.ButtonIndex == MouseButton.WheelUp ? 1 : -1;
            GetViewport().SetInputAsHandled();
        }
    }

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
        var hovered = _hovered();
        if (_pin is { } pin && !(hovered is { } h && h.X >= pin.X0 && h.X <= pin.X1 && h.Y >= pin.Y0 && h.Y <= pin.Y1)
            && !(hovered == null && _selected() != null))
            _pin = null; // the cursor left the building stepped into
        if (_pin != null && _a.Live) want = _a.Storey;
        else if (hovered is { } cell)
        {
            if (!changed && _a.Storey.Contains(cell)) want = _a.Storey;
            else if (!changed && _b.Storey.Contains(cell)) want = _b.Storey;
            else
            {
                if (_lastCell != cell) (_lastCell, _lastStorey) = (cell, StoreyAt(cell));
                want = _lastStorey;
            }
        }
        if (want == null && _selected() is { Cells.Count: > 0 } room && Opens(room))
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

        if (_a.Live && DevSteps != 0) (_step, DevSteps) = (DevSteps, 0);
        for (int i = 0; i < System.Math.Abs(_step) && _a.Live; i++) Step(System.Math.Sign(_step));
        _step = 0;
        if (!_a.Live) (_storeysOf, Storeys) = (null, null);
        else if (_storeysOf != _a.Storey || changed) (_storeysOf, Storeys) = (_a.Storey, CountStoreys(_a.Storey));

        float step = (float)delta / Seconds;
        _a.Open = Mathf.MoveToward(_a.Open, _a.Live ? 1f : 0f, step);
        _b.Open = Mathf.MoveToward(_b.Open, 0f, step);
        if (_b.Open <= 0 && _b.Live) _b = new Slot();
        Send(ref _sentA, _a, "reveal_lo_a", "reveal_hi_a", "reveal_a");
        Send(ref _sentB, _b, "reveal_lo_b", "reveal_hi_b", "reveal_b");
    }

    /// <summary>Opens the storey under (-1) or over (+1) the open one, if the building has one there; it stays open while
    /// the cursor is over the building (<see cref="_pin"/>).</summary>
    private void Step(int dir)
    {
        if (Neighbour(_a.Storey, dir) is not { } next) return;
        var was = _a;
        if (was.Open > 0) _b = was;
        _a = Fit(next, 0);
        // The pin spans the whole building: the box of its lowest storey (which takes in every storey stacked on it).
        var low = next;
        for (int i = 0; i < MaxStack && Neighbour(low, -1) is { } under; i++) low = under;
        var box = low == next ? _a : Fit(low, 0);
        _pin = (System.Math.Min(System.Math.Min(was.X0, _a.X0), box.X0), System.Math.Min(System.Math.Min(was.Y0, _a.Y0), box.Y0),
                System.Math.Max(System.Math.Max(was.X1, _a.X1), box.X1), System.Math.Max(System.Math.Max(was.Y1, _a.Y1), box.Y1));
    }

    /// <summary>The storey a level under (-1) or over (+1) one: the same room's cells there (a building's floors and the
    /// halls dug under it are one room), and everything walled in over or under its cells, all of it together (over a
    /// cloister's ranges its corner towers are four rooms apart, but one storey of the building).</summary>
    private Cells? Neighbour(Cells storey, int dir)
    {
        Cells? next = null;
        var rooms = new System.Collections.Generic.HashSet<Room>();
        foreach (var c in storey)
        {
            if (_sim.Rooms.RoomAt(c) is not { } room || !rooms.Add(room)) continue;
            // The room on the next level (anywhere in it: a hall under the floor need not lie straight below).
            foreach (var r in room.Cells)
                if (r.Z == c.Z + dir && next?.Contains(r) != true) (next ??= new Cells()).UnionWith(StoreyOf(room, r));
        }
        Cells? seen = null; // what fills that came out outdoors got to: one fill per patch of open air, not one per cell
        foreach (var c in storey)
        {
            var n = c.Offset(0, 0, dir);
            if (!_sim.World.InBounds(n) || storey.Contains(n) || TileInfo.IsSolid(_sim.World.Get(n)) || seen?.Contains(n) == true || next?.Contains(n) == true) continue;
            if (StoreyAt(n, out var reached) is { } found) (next ??= new Cells()).UnionWith(found);
            else (seen ??= new Cells()).UnionWith(reached);
        }
        return next;
    }

    /// <summary>Which of its building's storeys one is and how many there are (null: just the one).</summary>
    private (int, int)? CountStoreys(Cells storey)
    {
        int below = 0, above = 0;
        for (var s = storey; below < MaxStack && Neighbour(s, -1) is { } n; s = n) below++;
        for (var s = storey; above < MaxStack && Neighbour(s, 1) is { } n; s = n) above++;
        return below + above == 0 ? null : (below + 1, below + above + 1);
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
        if (_sim.Rooms.RoomAt(cell) is { } room)
        {
            reached = StoreyOf(room, cell);
            return Opens(room) ? reached : null;
        }
        reached = new Cells();
        return Enclosure.Fill(_sim.World, cell, MaxStorey, reached) ? reached : null;
    }

    private readonly System.Collections.Generic.Dictionary<Room, bool> _opens = new();
    private int _opensVersion = -1;

    /// <summary>
    /// Whether a room opens up at all. A folk hall is little houses side by side, never built on one another: one spread
    /// over terraces is still one storey, so it opens only where a floor really stands over another of its floors (or
    /// another room's, or a built upper floor). Before, hovering a terraced hall's lowest terrace lifted the terraces above
    /// it off (a player).
    /// </summary>
    private bool Opens(Room room)
    {
        if (!room.Type.IsFolk) return true;
        if (_opensVersion != _sim.Rooms.Version)
        {
            _opens.Clear();
            _opensVersion = _sim.Rooms.Version;
        }
        if (_opens.TryGetValue(room, out bool known)) return known;
        bool stacked = false;
        foreach (var c in room.Cells)
        {
            var up = c.Offset(0, 0, 1);
            if (!_sim.World.InBounds(up)) continue;
            if (_sim.Rooms.RoomAt(up) != null || TileInfo.IsFooting(_sim.World.Get(up))) { stacked = true; break; }
        }
        return _opens[room] = stacked;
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
