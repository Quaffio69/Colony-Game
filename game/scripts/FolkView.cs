using System.Collections.Generic;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Navigation;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// Draws the folk as a crowd of little figures that keep their place from frame to frame (the sim only counts folk, so
/// the figures are the view's own, matched to the counts whenever they change).
/// <list type="bullet">
/// <item><b>In the halls</b> (one per folk in its tier's colour, up to a couple a free cell): they mill about the aisles
/// a cell at a time, toward the emptier floor, stop to stand a while, sit on the benches by the tables and the hearths,
/// and at night lie down to sleep (in the beds, or wherever they are: a hall sleeps hundreds).</item>
/// <item><b>On the move</b> (newcomers bright, leavers grey, pilgrims in pale robes): each flow step moves the counts a
/// tile, and every figure is matched to the nearest slot of the new counts, so the crowd walks smoothly (no figure
/// jumps more than a couple of tiles): one that reaches a hall joins its residents, leavers come out of the halls.</item>
/// <item><b>Pilgrims</b> look round the monuments the same way; <b>shoppers</b> walk between halls and the markets
/// that serve them, along a path found once; <b>guild crews</b> stand at their machines.</item>
/// </list>
/// One MultiMesh, its buffer written each frame (20 floats a figure); a shader bobs them. Paused, they stand still.
/// </summary>
public partial class FolkView : Node3D
{
    private enum Kind : byte { Resident, Mover, Crew, Shopper }

    private struct Fig
    {
        public Vector3 Pos, Goal;   // sim space: x, y, level
        public float Wait, Speed, Phase, Scale, Yaw; // Yaw: the way it means to face, as atan2(x, y) of the direction
        public float Face;                           // the way it faces, turning toward Yaw
        public Color Color;
        public Kind Kind;
        public int Room;            // residents: the hall or monument; shoppers: their hall
        public int Faction, Lane;   // movers: 0 coming in, 1 leaving, 2 pilgrim
        public TilePos Cell;        // where it stands (movers: its slot's tile)
        public bool Walking, Lying, Sitting;
        public int Seat;            // residents: the seat or bed taken (-1: none)
        public int Path, Step;      // shoppers: path index, step along it (negative: walking back)
    }

    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private MultiMeshInstance3D _figures = null!;
    private readonly List<Fig> _figs = new();
    private float[] _buffer = [];
    private int _version = -1, _flow = -1, _factions = -1, _guilds = -1;
    private long _lastTick = -1;
    private double _sinceTick, _sinceFlow, _stepInterval = 0.5;
    private readonly RandomNumberGenerator _rng = new();
    private const int MaxFigures = 9000;
    private bool _changed;

    /// <summary>
    /// One mesh holds both races' folk; each surface says which shape it belongs to (0 homunculus, 1 pip) and what colours
    /// it (0 the tier's colour, 1 a fixed tint, 2 a glowing tint, 3 the tier's colour glowing). A figure's race rides in
    /// INSTANCE_CUSTOM.w, and the other shape's surfaces collapse to nothing, so a mixed crowd stays one draw.
    /// </summary>
    private const string ShaderCode = @"
shader_type spatial;
render_mode cull_back;
uniform float shape = 0.0;
uniform int part = 0;
uniform vec3 tint : source_color = vec3(0.86, 0.69, 0.55);
void vertex() {
    if (abs(INSTANCE_CUSTOM.w - shape) > 0.5) { VERTEX = vec3(0.0); }
    float phase = INSTANCE_CUSTOM.x * 6.2832;
    float pace = INSTANCE_CUSTOM.y;            // 0: idling, 1: walking, 0.5: at work
    float still = INSTANCE_CUSTOM.z;           // 1: asleep or seated
    float t = TIME * mix(1.6, 9.0, pace) + phase;
    VERTEX.y += abs(sin(t)) * mix(0.012, 0.05, pace) * (1.0 - still);
    VERTEX.x += sin(t * 0.37) * 0.04 * (1.0 - pace) * (1.0 - still) * step(0.0, VERTEX.y);
}
void fragment() {
    vec3 c = (part == 0 || part == 3) ? COLOR.rgb : tint;
    ALBEDO = c;
    if (part >= 2) { EMISSION = c * 1.8; }
    ROUGHNESS = 0.85;
}";

    private static ShaderMaterial FolkMat(Shader shader, int shape, int part, string tint = "#ffffff")
    {
        var m = new ShaderMaterial { Shader = shader };
        m.SetShaderParameter("shape", (float)shape);
        m.SetShaderParameter("part", part);
        m.SetShaderParameter("tint", new Color(tint));
        return m;
    }

    /// <summary>
    /// Homunculi (the dwarves' folk): little vat-grown people, pot-bellied in their tier's colour, with a big clay head and
    /// two ember eyes. Pips (the aliens' folk): upright bean-shaped natives in their tier's colour with one big eye, stubby
    /// feet and an antenna whose bulb glows in the tier's colour. About 0.45 tall: half a colonist.
    /// </summary>
    private static Mesh FolkMesh(Shader shader)
    {
        var p = new MeshKit.Parts();
        // Homunculus.
        var hBody = FolkMat(shader, 0, 0);
        var clay = FolkMat(shader, 0, 1, "#c9a27e");
        var ember = FolkMat(shader, 0, 2, "#ffc24a");
        p.Add(MeshKit.Ball(0.095f, 0.2f, 8), 0, 0.12f, 0, hBody);
        p.Add(MeshKit.Cyl(0.03f, 0.05f, 6), 0, 0.23f, 0, clay);        // neck
        p.Add(MeshKit.Ball(0.085f, 0.16f, 8), 0, 0.32f, 0, clay);      // head
        p.Add(MeshKit.Ball(0.022f, 0.044f, 6), 0.07f, 0.33f, 0.032f, ember);
        p.Add(MeshKit.Ball(0.022f, 0.044f, 6), 0.07f, 0.33f, -0.032f, ember);
        // Pip.
        var pBody = FolkMat(shader, 1, 0);
        var white = FolkMat(shader, 1, 1, "#f4f6f8");
        var dark = FolkMat(shader, 1, 1, "#20242a");
        var bulb = FolkMat(shader, 1, 3);
        p.Add(MeshKit.Ball(0.09f, 0.28f, 10), 0, 0.17f, 0, pBody);
        p.Add(MeshKit.Ball(0.045f, 0.09f, 8), 0.07f, 0.22f, 0, white); // eye
        p.Add(MeshKit.Ball(0.02f, 0.04f, 6), 0.108f, 0.22f, 0, dark);  // pupil
        p.Add(MeshKit.Ball(0.03f, 0.03f, 6), 0.02f, 0.02f, 0.045f, dark); // feet
        p.Add(MeshKit.Ball(0.03f, 0.03f, 6), 0.02f, 0.02f, -0.045f, dark);
        p.Add(MeshKit.Cyl(0.008f, 0.12f, 5), MeshKit.At(-0.015f, 0.36f, 0, 0, 0, 0.25f), dark); // antenna
        p.Add(MeshKit.Ball(0.03f, 0.06f, 8), -0.045f, 0.43f, 0, bulb);
        return MeshKit.Compose(p);
    }

    public void Initialize(ColonySim sim, WorldView world)
    {
        _sim = sim;
        _world = world;
        _rng.Seed = 0xF01C;
        var shader = new Shader { Code = ShaderCode };
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            UseCustomData = true,
            Mesh = FolkMesh(shader),
            InstanceCount = 0,
        };
        _figures = new MultiMeshInstance3D { Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.On };
        _figures.CustomAabb = new Aabb(new Vector3(-8, -8, -8), new Vector3(sim.World.Width + 16, sim.World.Height + 16, sim.World.Depth + 16));
        AddChild(_figures);
    }

    // ---- Colours ----------------------------------------------------------------------------------------

    private static readonly Color Leaving = new(0.55f, 0.55f, 0.58f);
    private static readonly Color Pilgrim = new(0.93f, 0.9f, 0.8f);
    private static Color Arriving => Rgb(Colony.Core.Industry.Catalog.FolkTiers[0].Color).Lightened(0.15f);
    private static Color LaneColor(int lane) => lane == 0 ? Arriving : lane == 1 ? Leaving : Pilgrim;
    private static Color Rgb(uint rgb) => MeshKit.Rgb(rgb);

    // ---- Per room: where figures walk, sit and sleep ----------------------------------------------------------

    private sealed class Place
    {
        public int Version, Tier;
        public List<TilePos> Walk = new();
        public HashSet<TilePos> WalkSet = new();
        public List<(Vector3 Pos, Vector3 Face, bool Bed, TilePos Next)> Spots = new(); // seats and beds, the walk cell beside each
        public Dictionary<TilePos, List<int>> SpotsBeside = new();
        public bool[] Taken = [];
    }

    private readonly Dictionary<int, Place> _places = new();
    private static readonly (int X, int Y)[] Dir4 = [(1, 0), (-1, 0), (0, 1), (0, -1)];
    private static readonly (int X, int Y)[] Dir8 = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];

    private Place PlaceOf(Colony.Core.Industry.Room room, FolkDistrict? hall)
    {
        int tier = hall?.Tier ?? -1;
        if (_places.TryGetValue(room.Id, out var p) && p.Version == _sim.Rooms.Version && p.Tier == tier) return p;
        p = new Place { Version = _sim.Rooms.Version, Tier = tier };
        var covered = new HashSet<TilePos>();
        var layout = hall != null ? HallFurnishing.Of(_sim, hall) : [];
        foreach (var pl in layout)
            foreach (var c in HallLayout.CellsOf(pl)) covered.Add(c);
        foreach (var c in room.Cells.OrderBy(c => (c.Z, c.Y, c.X)))
            if (!covered.Contains(c) && _sim.Rooms.PartAt(c) == null) { p.Walk.Add(c); p.WalkSet.Add(c); }
        if (p.Walk.Count == 0) // a hall all furniture (tiny): stand anywhere
            foreach (var c in room.Cells) { p.Walk.Add(c); p.WalkSet.Add(c); }
        foreach (var pl in layout)
        {
            if (pl.Role is not (FixtureRole.Chair or FixtureRole.Bed)) continue;
            var along = new Vector3(Dir4[pl.Facing].X, Dir4[pl.Facing].Y, 0);
            var centre = new Vector3(pl.Cell.X + 0.5f, pl.Cell.Y + 0.5f, pl.Cell.Z);
            bool bed = pl.Role == FixtureRole.Bed;
            var at = bed ? centre + along * 0.78f + new Vector3(0, 0, 0.32f) : centre + new Vector3(0, 0, 0.16f); // a sleeper's head on the pillow
            // The walk cell it is reached from: beside it (a bed: beside either cell).
            TilePos? from = null;
            foreach (var cell in HallLayout.CellsOf(pl))
                foreach (var (dx, dy) in Dir4)
                {
                    var n = new TilePos(cell.X + dx, cell.Y + dy, cell.Z);
                    if (from == null && p.WalkSet.Contains(n)) from = n;
                }
            if (from is not { } f) continue;
            if (!p.SpotsBeside.TryGetValue(f, out var list)) p.SpotsBeside[f] = list = new List<int>();
            list.Add(p.Spots.Count);
            p.Spots.Add((at, bed ? -along : along, bed, f));
        }
        p.Taken = new bool[p.Spots.Count];
        _places[room.Id] = p;
        return p;
    }

    // ---- Frame -------------------------------------------------------------------------------------------

    private static readonly bool Timing = OS.GetCmdlineUserArgs().Contains("--folk-timing");
    private readonly System.Diagnostics.Stopwatch _watch = new();
    private int _timedFrames;
    private double _frameMs;

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        if (!Timing) { Frame(delta); return; }
        _watch.Restart();
        Frame(delta);
        _frameMs += _watch.Elapsed.TotalMilliseconds;
        if (++_timedFrames == 240)
        {
            GD.Print($"FolkView: {_frameMs / _timedFrames:0.00} ms a frame for {_figs.Count} figures; frame {1000.0 / Engine.GetFramesPerSecond():0.0} ms");
            (_timedFrames, _frameMs) = (0, 0);
        }
    }

    private void Frame(double delta)
    {
        // Paused (the clock stands): the crowd stands too.
        if (_sim.Tick != _lastTick) { _lastTick = _sim.Tick; _sinceTick = 0; }
        else _sinceTick += delta;
        float dt = _sinceTick > 0.3 ? 0 : (float)delta;
        _sinceFlow += delta;

        int version = 0, flow = 0, guilds = 0;
        foreach (var f in _sim.Factions) { version += f.Folk.Version; flow += f.Folk.FlowVersion; guilds += f.Guilds.Version; }
        if (flow != _flow)
        {
            if (_flow >= 0 && _sinceFlow < 2) _stepInterval = _stepInterval * 0.7 + _sinceFlow * 0.3;
            _sinceFlow = 0;
        }
        if (version != _version || flow != _flow || _sim.Factions.Count != _factions || guilds != _guilds)
        {
            (_version, _flow, _factions, _guilds) = (version, flow, _sim.Factions.Count, guilds);
            Sync();
            _changed = true;
        }
        if (_figs.Count == 0 && !_changed) return; // no folk: nothing to do
        if (dt > 0) Animate(dt);
        if (dt > 0 || _changed) Write();
        _changed = false;
    }

    private bool Night
    {
        get
        {
            long inDay = _sim.Tick % Needs.Day;
            float hour = inDay * 24f / Needs.Day;
            return hour >= 22 || hour < 5.5f;
        }
    }

    // ---- Matching the figures to the counts ---------------------------------------------------------------

    private readonly Dictionary<int, List<int>> _byRoom = new();
    private readonly Dictionary<(int Faction, int Lane, TilePos Cell), List<int>> _moverAt = new();
    private readonly List<int> _drop = new();

    private void Sync()
    {
        // What should be shown: residents per hall/monument, mover slots per tile and lane.
        var want = new Dictionary<int, (int Count, Color Color, int Faction, Colony.Core.Industry.Room Room, FolkDistrict? Hall)>();
        var slots = new List<(int Faction, int Lane, TilePos Cell, int Slot)>();
        int total = 0;
        foreach (var faction in _sim.Factions)
        {
            var folk = faction.Folk;
            foreach (var d in folk.Districts)
                if (d.Count > 0)
                {
                    var place = PlaceOf(d.Room, d);
                    int n = System.Math.Min(d.Count - d.Employed, place.Walk.Count * 2 + place.Spots.Count);
                    want[d.Room.Id] = (System.Math.Max(0, n), Rgb(d.TierInfo.Color), faction.Id, d.Room, d);
                    total += n;
                }
            foreach (var s in folk.Sites)
                if (s.IsMonument && s.VisitorCount > 0)
                {
                    var place = PlaceOf(s.Room, null);
                    int n = System.Math.Min(s.VisitorCount, place.Walk.Count * 2);
                    want[s.Room.Id] = (n, Pilgrim, faction.Id, s.Room, null);
                    total += n;
                }
            foreach (var (cell, travel, leave, pilgrim) in folk.Movers())
            {
                int[] lanes = [travel, leave, pilgrim];
                int slot = 0;
                for (int lane = 0; lane < 3; lane++)
                    for (int k = 0; k < System.Math.Min(3, (lanes[lane] + Folk.Unit / 2) / Folk.Unit); k++)
                        slots.Add((faction.Id, lane, cell, slot++));
            }
        }
        total += slots.Count;
        if (total > MaxFigures) // a city of tens of thousands: show a share of each hall
        {
            float share = System.Math.Max(0, MaxFigures - slots.Count) / (float)System.Math.Max(1, total - slots.Count);
            foreach (var id in want.Keys.ToList()) want[id] = want[id] with { Count = (int)(want[id].Count * share) };
        }

        // Residents of rooms that hold more than they should go into the pool (they may walk out as leavers).
        _byRoom.Clear();
        _moverAt.Clear();
        var pool = new List<int>();
        for (int i = 0; i < _figs.Count; i++)
        {
            var f = _figs[i];
            if (f.Kind == Kind.Resident)
            {
                if (!_byRoom.TryGetValue(f.Room, out var list)) _byRoom[f.Room] = list = new List<int>();
                list.Add(i);
            }
            else if (f.Kind == Kind.Mover)
            {
                var key = (f.Faction, f.Lane, f.Cell);
                if (!_moverAt.TryGetValue(key, out var list)) _moverAt[key] = list = new List<int>();
                list.Add(i);
            }
        }
        foreach (var (room, list) in _byRoom)
        {
            int keep = want.TryGetValue(room, out var w) ? w.Count : 0;
            for (int k = list.Count - 1; k >= keep; k--) { pool.Add(list[k]); list.RemoveAt(k); }
        }

        // Mover slots: the figure already there, else the nearest mover of the lane a tile or two off, else one from the pool.
        var unmatched = new List<(int Faction, int Lane, TilePos Cell, int Slot)>();
        var used = new HashSet<int>();
        foreach (var s in slots)
            if (_moverAt.TryGetValue((s.Faction, s.Lane, s.Cell), out var here) && TakeFrom(here, used) is int i) Assign(i, s);
            else unmatched.Add(s);
        for (int radius = 1; radius <= 2 && unmatched.Count > 0; radius++)
        {
            var still = new List<(int Faction, int Lane, TilePos Cell, int Slot)>();
            foreach (var s in unmatched)
            {
                int best = -1;
                for (int dz = -1; dz <= 1 && best < 0; dz++)
                    for (int dy = -radius; dy <= radius && best < 0; dy++)
                        for (int dx = -radius; dx <= radius && best < 0; dx++)
                        {
                            if (System.Math.Max(System.Math.Abs(dx), System.Math.Abs(dy)) != radius && radius > 1) continue;
                            for (int lane = 0; lane < 3 && best < 0; lane++)
                            {
                                if (radius == 1 && lane != s.Lane) continue; // a step away: same lane; farther, any (turned back, settled)
                                if (_moverAt.TryGetValue((s.Faction, lane, new TilePos(s.Cell.X + dx, s.Cell.Y + dy, s.Cell.Z + dz)), out var near) && TakeFrom(near, used) is int j)
                                    best = j;
                            }
                        }
                if (best >= 0) Assign(best, s);
                else still.Add(s);
            }
            unmatched = still;
        }
        foreach (var s in unmatched)
        {
            int best = -1;
            float bestD = 3.5f;
            foreach (int i in pool)
            {
                if (used.Contains(i) || _figs[i].Faction != s.Faction) continue;
                float d = Dist(_figs[i].Pos, s.Cell);
                if (d < bestD) (best, bestD) = (i, d);
            }
            if (best >= 0) { used.Add(best); Assign(best, s); }
            else
            {
                var f = NewFig(s.Cell, LaneColor(s.Lane));
                f.Faction = s.Faction;
                _figs.Add(f);
                used.Add(_figs.Count - 1);
                Assign(_figs.Count - 1, s);
            }
        }

        // Movers left over walked into a hall (or monument) with room, or are gone; so is the rest of the pool.
        _drop.Clear();
        foreach (var list in _moverAt.Values)
            foreach (int i in list)
            {
                if (used.Contains(i)) continue;
                var f = _figs[i];
                if (_sim.Rooms.RoomAt(f.Cell) is { } room && want.TryGetValue(room.Id, out var w) && CountIn(room.Id) < w.Count)
                {
                    Settle(i, room.Id, w.Color);
                    continue;
                }
                _drop.Add(i);
            }
        foreach (int i in pool)
            if (!used.Contains(i)) _drop.Add(i);

        // Rooms still short of figures: new ones appear about the floor (a hall just loaded, folk welcomed in dev mode).
        foreach (var (id, w) in want)
        {
            int have = CountIn(id);
            if (have >= w.Count) continue;
            var place = PlaceOf(w.Room, w.Hall);
            for (int k = have; k < w.Count; k++)
            {
                var cell = place.Walk[_rng.RandiRange(0, place.Walk.Count - 1)];
                var f = NewFig(cell, w.Color);
                f.Faction = w.Faction;
                f.Goal = f.Pos = Jitter(cell);
                _figs.Add(f);
                Settle(_figs.Count - 1, id, w.Color);
            }
        }
        // Residents take their room's colour (a hall that rose a tier).
        for (int i = 0; i < _figs.Count; i++)
            if (_figs[i].Kind == Kind.Resident && want.TryGetValue(_figs[i].Room, out var w))
            {
                var f = _figs[i];
                f.Color = w.Color;
                _figs[i] = f;
            }

        Crews();
        Shoppers(want);
        RemoveDropped();
    }

    private int CountIn(int room) => _byRoom.TryGetValue(room, out var list) ? list.Count : 0;

    private static int? TakeFrom(List<int> list, HashSet<int> used)
    {
        for (int k = list.Count - 1; k >= 0; k--)
        {
            int i = list[k];
            list.RemoveAt(k);
            if (used.Add(i)) return i;
        }
        return null;
    }

    private static float Dist(Vector3 p, TilePos c) =>
        Mathf.Max(Mathf.Abs(p.X - c.X - 0.5f), Mathf.Abs(p.Y - c.Y - 0.5f)) + Mathf.Abs(p.Z - c.Z) * 2;

    /// <summary>A figure becomes the mover in a slot: it walks there by the next step.</summary>
    private void Assign(int i, (int Faction, int Lane, TilePos Cell, int Slot) s)
    {
        var f = _figs[i];
        if (f.Kind == Kind.Resident && f.Seat >= 0) Release(ref f);
        f.Kind = Kind.Mover;
        f.Lane = s.Lane;
        f.Faction = s.Faction;
        f.Cell = s.Cell;
        f.Color = LaneColor(s.Lane);
        f.Lying = f.Sitting = false;
        f.Wait = 0;
        float a = (s.Slot + f.Phase * 0.5f) * Mathf.Tau / 9f, r = 0.12f + 0.22f * ((s.Slot % 3) / 2f);
        f.Goal = new Vector3(s.Cell.X + 0.5f + Mathf.Cos(a) * r, s.Cell.Y + 0.5f + Mathf.Sin(a) * r, s.Cell.Z);
        float d = (f.Goal - f.Pos).Length();
        f.Speed = Mathf.Max(0.6f, d / (float)System.Math.Max(0.08, _stepInterval * 0.95));
        f.Walking = d > 0.01f;
        _figs[i] = f;
    }

    /// <summary>A figure takes up residence in a hall or monument where it stands.</summary>
    private void Settle(int i, int room, Color color)
    {
        var f = _figs[i];
        f.Kind = Kind.Resident;
        f.Room = room;
        f.Color = color;
        f.Seat = -1;
        f.Wait = _rng.RandfRange(0.2f, 1.5f);
        f.Cell = new TilePos(Mathf.FloorToInt(f.Pos.X), Mathf.FloorToInt(f.Pos.Y), Mathf.RoundToInt(f.Pos.Z));
        _figs[i] = f;
        if (!_byRoom.TryGetValue(room, out var list)) _byRoom[room] = list = new List<int>();
        list.Add(i);
    }

    private Fig NewFig(TilePos cell, Color color)
    {
        var f = new Fig
        {
            Pos = Jitter(cell), Goal = Jitter(cell), Color = color, Phase = _rng.Randf(), Scale = 0.9f + 0.2f * _rng.Randf(),
            Yaw = _rng.Randf() * Mathf.Tau, Seat = -1, Room = -1, Cell = cell, Path = -1,
        };
        f.Face = f.Yaw;
        return f;
    }

    private Vector3 Jitter(TilePos c) => new(c.X + 0.5f + _rng.RandfRange(-0.32f, 0.32f), c.Y + 0.5f + _rng.RandfRange(-0.32f, 0.32f), c.Z);

    private void RemoveDropped()
    {
        if (_drop.Count == 0) return;
        _drop.Sort();
        for (int k = _drop.Count - 1; k >= 0; k--)
        {
            int i = _drop[k];
            if (k + 1 < _drop.Count && _drop[k + 1] == i) continue;
            var f = _figs[i];
            if (f.Kind == Kind.Resident && f.Seat >= 0) Release(ref f);
            _figs[i] = _figs[^1];
            _figs.RemoveAt(_figs.Count - 1);
        }
        _drop.Clear();
    }

    // ---- Guild crews and shoppers -------------------------------------------------------------------------

    private static readonly (int X, int Y)[] Beside = [(0, 1), (0, -1), (1, 0), (-1, 0)];

    /// <summary>A figure beside each cell of a crewed machine (on free floor next to it), at work while a batch is under way.</summary>
    private void Crews()
    {
        for (int i = 0; i < _figs.Count; i++)
            if (_figs[i].Kind == Kind.Crew) _drop.Add(i);
        foreach (var faction in _sim.Factions)
            foreach (var room in _sim.Rooms.All)
            {
                if (!room.Chartered || room.Faction != faction.Id) continue;
                foreach (var m in room.Parts)
                {
                    if (!m.GuildStaffed && m.GuildLeft == 0) continue;
                    var tier = Colony.Core.Industry.Catalog.FolkTiers.FirstOrDefault(t => t.Education >= (m.Recipe?.Education ?? 0)) ?? Colony.Core.Industry.Catalog.FolkTiers[0];
                    var spots = new List<(TilePos Cell, float Yaw)>();
                    foreach (var cell in m.Cells)
                        foreach (var (dx, dy) in Beside)
                        {
                            var q = new TilePos(cell.X + dx, cell.Y + dy, cell.Z);
                            if (_sim.Rooms.RoomAt(q) != m.Room || _sim.Rooms.PartAt(q) != null || spots.Exists(s => s.Cell == q)) continue;
                            spots.Add((q, Mathf.Atan2(-dx, -dy))); // facing the machine
                            break;
                        }
                    foreach (var (cell, yaw) in spots)
                    {
                        var f = NewFig(cell, Rgb(tier.Color));
                        f.Yaw = f.Face = yaw;
                        f.Kind = Kind.Crew;
                        f.Faction = faction.Id;
                        f.Pos = f.Goal = new Vector3(cell.X + 0.5f, cell.Y + 0.5f, cell.Z);
                        f.Walking = m.GuildLeft > 0; // drawn at work
                        _figs.Add(f);
                    }
                }
            }
    }

    private readonly List<(int Hall, int Market, int Version, List<TilePos>? Way)> _paths = new();

    /// <summary>A few of each hall's folk walk to its nearest market and back (one per 25 folk, at most 8).</summary>
    private void Shoppers(Dictionary<int, (int Count, Color Color, int Faction, Colony.Core.Industry.Room Room, FolkDistrict? Hall)> want)
    {
        var wanted = new Dictionary<int, int>();
        foreach (var (id, w) in want)
            if (w.Hall is { } d && d.Markets.Count > 0 && w.Count > 0)
            {
                int n = System.Math.Clamp(w.Count / 25, 1, 8);
                int path = PathIndex(d.Room, d.Markets[0].Room);
                if (path >= 0 && _paths[path].Way != null) wanted[path] = n;
            }
        var have = new Dictionary<int, int>();
        for (int i = 0; i < _figs.Count; i++)
        {
            var f = _figs[i];
            if (f.Kind != Kind.Shopper) continue;
            if (!wanted.TryGetValue(f.Path, out int n) || have.GetValueOrDefault(f.Path) >= n) { _drop.Add(i); continue; }
            have[f.Path] = have.GetValueOrDefault(f.Path) + 1;
        }
        foreach (var (path, n) in wanted)
        {
            var way = _paths[path].Way!;
            var hall = want[_paths[path].Hall];
            for (int k = have.GetValueOrDefault(path); k < n; k++)
            {
                int step = _rng.RandiRange(0, way.Count - 1);
                var f = NewFig(way[step], hall.Color);
                f.Kind = Kind.Shopper;
                f.Faction = hall.Faction;
                f.Room = _paths[path].Hall;
                f.Path = path;
                f.Step = _rng.Randf() < 0.5f ? step : -step - 1;
                f.Wait = _rng.RandfRange(0, 3);
                f.Pos = f.Goal = Centre(way[step]);
                _figs.Add(f);
            }
        }
    }

    /// <summary>The way between a hall and a market (found once per rooms version; null if there is none).</summary>
    private int PathIndex(Colony.Core.Industry.Room hall, Colony.Core.Industry.Room market)
    {
        for (int i = 0; i < _paths.Count; i++)
            if (_paths[i].Hall == hall.Id && _paths[i].Market == market.Id)
            {
                if (_paths[i].Version == _sim.Rooms.Version) return i;
                _paths[i] = (hall.Id, market.Id, _sim.Rooms.Version, Way(hall, market));
                return i;
            }
        _paths.Add((hall.Id, market.Id, _sim.Rooms.Version, Way(hall, market)));
        return _paths.Count - 1;
    }

    private List<TilePos>? Way(Colony.Core.Industry.Room hall, Colony.Core.Industry.Room market)
    {
        var mc = market.Cells.OrderBy(c => (c.Z, c.Y, c.X)).ToList();
        var mid = mc[mc.Count / 2];
        var from = hall.Cells.Where(c => Movement.IsStandable(_sim.World, c)).OrderBy(c => System.Math.Abs(c.X - mid.X) + System.Math.Abs(c.Y - mid.Y) + 2 * System.Math.Abs(c.Z - mid.Z)).ThenBy(c => (c.Z, c.Y, c.X)).FirstOrDefault();
        var to = market.Cells.Where(c => Movement.IsStandable(_sim.World, c) && _sim.Rooms.PartAt(c) == null)
            .OrderBy(c => System.Math.Abs(c.X - from.X) + System.Math.Abs(c.Y - from.Y) + 2 * System.Math.Abs(c.Z - from.Z)).ThenBy(c => (c.Z, c.Y, c.X)).FirstOrDefault();
        if (from == default || to == default) return null;
        var path = Pathfinder.FindPath(_sim.World, from, to, 20_000);
        if (path is null || path.Count == 0) return null;
        if (path[0] != from) path.Insert(0, from);
        // Walk a little way into each: the stalls at one end, the hall's floor at the other.
        return path;
    }

    private static Vector3 Centre(TilePos c) => new(c.X + 0.5f, c.Y + 0.5f, c.Z);

    // ---- Animation ---------------------------------------------------------------------------------------

    private readonly Dictionary<TilePos, int> _crowd = new();

    private void Animate(float dt)
    {
        bool night = Night;
        float turn = 1 - Mathf.Exp(-dt * 10f);
        // How crowded each floor cell is (residents heading there), to steer the milling to the emptier floor.
        _crowd.Clear();
        foreach (var f in _figs)
            if (f.Kind == Kind.Resident) _crowd[f.Cell] = _crowd.GetValueOrDefault(f.Cell) + 1;

        for (int i = 0; i < _figs.Count; i++)
        {
            var f = _figs[i];
            switch (f.Kind)
            {
                case Kind.Mover:
                    Walk(ref f, dt);
                    break;
                case Kind.Resident:
                    Mill(ref f, dt, night);
                    break;
                case Kind.Shopper:
                    Shop(ref f, dt);
                    break;
            }
            f.Face = f.Lying || f.Sitting ? f.Yaw : Mathf.LerpAngle(f.Face, f.Yaw, turn);
            _figs[i] = f;
        }
    }

    private static void Walk(ref Fig f, float dt)
    {
        var to = f.Goal - f.Pos;
        float d = to.Length();
        if (d < 0.005f) { f.Walking = false; return; }
        float step = f.Speed * dt;
        if (step >= d) { f.Pos = f.Goal; f.Walking = false; return; }
        if (Mathf.Abs(to.Z) > 0.01f)
        {
            // A level up or down: hop it at the edge, not glide up through the corner. Up: spring up first, edging over;
            // down: walk to the edge, then drop.
            var flat = new Vector2(to.X, to.Y);
            float across = flat.Length();
            bool hop = to.Z > 0 || across < 0.45f;
            if (hop) f.Pos.Z = Mathf.MoveToward(f.Pos.Z, f.Goal.Z, step * 3f);
            if (across > 0.001f)
            {
                var by = flat / across * Mathf.Min(across, step * (to.Z > 0 ? 0.35f : 1f));
                f.Pos.X += by.X;
                f.Pos.Y += by.Y;
                f.Yaw = Mathf.Atan2(to.X, to.Y);
            }
            f.Walking = true;
            return;
        }
        f.Pos += to / d * step;
        f.Walking = true;
        f.Yaw = Mathf.Atan2(to.X, to.Y);
    }

    /// <summary>A resident's day: a step to a neighbouring cell (toward the emptier floor, keeping on the way it was
    /// going), a pause, now and then a seat; at night it lies down, in a bed beside it if one is free.</summary>
    private void Mill(ref Fig f, float dt, bool night)
    {
        if (!_places.TryGetValue(f.Room, out var place)) return;
        if (f.Walking)
        {
            Walk(ref f, dt);
            return;
        }
        if (f.Lying && night) return; // asleep till morning
        if (f.Wait > 0) { f.Wait -= dt; return; }
        if (f.Seat < 0 && !f.Lying && !place.WalkSet.Contains(f.Cell)) // came in over furniture: onto the nearest free floor
        {
            var c = f.Cell;
            f.Cell = place.Walk.OrderBy(w => System.Math.Abs(w.X - c.X) + System.Math.Abs(w.Y - c.Y) + 3 * System.Math.Abs(w.Z - c.Z)).First();
            f.Goal = Jitter(f.Cell);
            f.Speed = 1f;
            f.Walking = true;
            return;
        }
        if (f.Lying || f.Sitting) // getting up
        {
            Release(ref f, place);
            f.Goal = Jitter(f.Cell);
            f.Speed = 0.8f;
            f.Walking = true;
            f.Wait = _rng.RandfRange(0.2f, 1f);
            return;
        }
        if (night && _rng.Randf() < 0.7f)
        {
            // To bed: one beside this cell if free, else the floor where it stands.
            if (place.SpotsBeside.TryGetValue(f.Cell, out var beds))
                foreach (int s in beds)
                    if (place.Spots[s].Bed && !place.Taken[s]) { TakeSpot(ref f, place, s); return; }
            f.Lying = true;
            f.Yaw = _rng.Randf() * Mathf.Tau;
            return;
        }
        if (!night && _rng.Randf() < 0.12f && place.SpotsBeside.TryGetValue(f.Cell, out var seats))
            foreach (int s in seats)
                if (!place.Spots[s].Bed && !place.Taken[s]) { TakeSpot(ref f, place, s); return; }
        if (_rng.Randf() < 0.35f) { f.Wait = _rng.RandfRange(0.8f, 4f); return; } // stand a while
        // A step: the neighbouring floor with the fewest heading there, keeping on the way it was going.
        float yaw = f.Yaw;
        TilePos best = f.Cell;
        float bestScore = float.MaxValue;
        foreach (var (dx, dy) in Dir8)
        {
            var n = new TilePos(f.Cell.X + dx, f.Cell.Y + dy, f.Cell.Z);
            if (!place.WalkSet.Contains(n)) continue;
            if (dx != 0 && dy != 0 && (!place.WalkSet.Contains(new TilePos(f.Cell.X + dx, f.Cell.Y, f.Cell.Z)) || !place.WalkSet.Contains(new TilePos(f.Cell.X, f.Cell.Y + dy, f.Cell.Z))))
                continue; // no cutting corners round furniture
            float turn = Mathf.Abs(Mathf.AngleDifference(yaw, Mathf.Atan2(dx, dy)));
            float score = _crowd.GetValueOrDefault(n) * 1.5f + turn * 0.6f + _rng.Randf() * 1.6f;
            if (score < bestScore) (best, bestScore) = (n, score);
        }
        if (best == f.Cell) { f.Goal = Jitter(f.Cell); f.Wait = _rng.RandfRange(0.5f, 2f); }
        else
        {
            _crowd[f.Cell] = _crowd.GetValueOrDefault(f.Cell) - 1;
            _crowd[best] = _crowd.GetValueOrDefault(best) + 1;
            f.Cell = best;
            f.Goal = Jitter(best);
        }
        f.Speed = _rng.RandfRange(0.7f, 1.2f);
        f.Walking = true;
        if (_rng.Randf() < 0.4f) f.Wait = _rng.RandfRange(0.3f, 2.5f);
    }

    private void TakeSpot(ref Fig f, Place place, int s)
    {
        var spot = place.Spots[s];
        place.Taken[s] = true;
        f.Seat = s;
        f.Goal = spot.Pos;
        f.Speed = 0.8f;
        f.Walking = true;
        f.Lying = spot.Bed;
        f.Sitting = !spot.Bed;
        f.Yaw = Mathf.Atan2(spot.Face.X, spot.Face.Y);
        f.Wait = spot.Bed ? 2f : _rng.RandfRange(4f, 14f);
    }

    private void Release(ref Fig f, Place? place = null)
    {
        place ??= _places.GetValueOrDefault(f.Room);
        if (f.Seat >= 0 && place != null && f.Seat < place.Taken.Length) place.Taken[f.Seat] = false;
        f.Seat = -1;
        f.Lying = f.Sitting = false;
    }

    /// <summary>A shopper walks the way to the market, stops at the stalls, and walks home again.</summary>
    private void Shop(ref Fig f, float dt)
    {
        if (f.Path < 0 || f.Path >= _paths.Count || _paths[f.Path].Way is not { } way) return;
        if (f.Walking) { Walk(ref f, dt); return; }
        if (f.Wait > 0) { f.Wait -= dt; return; }
        bool outward = f.Step >= 0;
        int at = outward ? f.Step : -f.Step - 1;
        int next = outward ? at + 1 : at - 1;
        if (next >= way.Count) { f.Step = -way.Count; f.Wait = _rng.RandfRange(2f, 6f); return; } // at the stalls
        if (next < 0) { f.Step = 0; f.Wait = _rng.RandfRange(3f, 9f); return; }                // home
        f.Step = outward ? next : -next - 1;
        var c = way[next];
        f.Goal = new Vector3(c.X + 0.5f + (f.Phase - 0.5f) * 0.4f, c.Y + 0.5f + (f.Scale - 1f) * 2f, c.Z);
        f.Speed = 1.4f;
        f.Walking = true;
    }

    // ---- Drawing ----------------------------------------------------------------------------------------

    private void Write()
    {
        var mm = _figures.Multimesh;
        int top = _world.ViewLevel + 1, n = 0;
        if (mm.InstanceCount < _figs.Count)
        {
            mm.InstanceCount = System.Math.Max(1024, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)_figs.Count));
            _buffer = new float[mm.InstanceCount * 20];
        }
        foreach (var f in _figs)
        {
            if (Mathf.FloorToInt(f.Pos.Z + 0.01f) > top) continue;
            Basis basis;
            float lift = 0;
            if (f.Lying && !f.Walking)
            {
                var along = new Vector3(Mathf.Sin(f.Yaw), 0, Mathf.Cos(f.Yaw));
                basis = new Basis(Vector3.Up.Cross(along).Normalized(), Mathf.Pi / 2) * new Basis(Vector3.Up, f.Phase * 3f);
                lift = f.Seat >= 0 ? 0 : 0.07f;
            }
            else basis = new Basis(Vector3.Up, f.Face - Mathf.Pi / 2); // the figure faces +x; Face is atan2(x, y) of its way
            basis = basis.Scaled(Vector3.One * f.Scale);
            int o = n * 20;
            var b = _buffer;
            b[o] = basis.X.X; b[o + 1] = basis.Y.X; b[o + 2] = basis.Z.X; b[o + 3] = f.Pos.X;
            b[o + 4] = basis.X.Y; b[o + 5] = basis.Y.Y; b[o + 6] = basis.Z.Y; b[o + 7] = f.Pos.Z + lift;
            b[o + 8] = basis.X.Z; b[o + 9] = basis.Y.Z; b[o + 10] = basis.Z.Z; b[o + 11] = f.Pos.Y;
            b[o + 12] = f.Color.R; b[o + 13] = f.Color.G; b[o + 14] = f.Color.B; b[o + 15] = 1;
            b[o + 16] = f.Phase;
            b[o + 17] = f.Walking ? 1 : 0;
            b[o + 18] = (f.Lying || f.Sitting) && !f.Walking ? 1 : 0;
            b[o + 19] = f.Faction < _sim.Factions.Count && _sim.Factions[f.Faction].Race == 1 ? 1 : 0; // which shape: homunculus or pip
            n++;
        }
        mm.Buffer = _buffer;
        mm.VisibleInstanceCount = n;
    }
}
