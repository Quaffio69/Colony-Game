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
/// <item><b>In the halls</b> (one per folk in its tier's colour): they walk the hamlet's streets on routes found over the free
/// floor, cell after cell without stopping, stand a while, go in at the doors of the houses (not drawn while in) and sit
/// on the benches; at night most go home to the nearest door till morning.</item>
/// <item><b>On the move</b> (newcomers bright, leavers grey, pilgrims in pale robes): each flow step moves the counts a
/// tile, and every figure is matched to the nearest slot of the new counts, so the crowd walks smoothly (each keeps its own
/// line and its stride between steps): one that reaches a hall joins its residents, leavers come out of the halls.</item>
/// <item><b>Pilgrims</b> look round the monuments the same way; <b>shoppers</b> walk between halls and the markets
/// that serve them, along a path found once; <b>guild crews</b> stand at their machines.</item>
/// </list>
/// One MultiMesh, its buffer written each frame (20 floats a figure); a shader bobs them. Paused, they stand still.
/// Drawn as billboarded sprites (<see cref="FolkSprites"/>, baked from <see cref="FolkMesh"/> on first run) once the
/// atlases are there; the 3D models till then and with <c>--folk-models</c>.
/// </summary>
public partial class FolkView : Node3D
{
    private enum Kind : byte { Resident, Mover, Crew, Shopper, Traveller, Caravan }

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
        public bool Inside;         // residents: gone into a house (not drawn)
        public int Seat;            // residents: the spot (a door, a bench) it heads for or holds (-1: none)
        public int Path, Step;      // shoppers: path index, step along it (negative: walking back); residents: step along Route
        public List<TilePos>? Route; // residents: the cells it walks through, one after another without stopping
        public Vector3 From;        // crew: where its hop began
        public float Hop, Spin;     // crew: how far through a hop (0: standing), the way it faced setting off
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
    /// One mesh holds every race's folk; each surface says which shape it belongs to (0 homunculus, 1 pip, 2 kani) and what colours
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
    /// two ember eyes. Kani (the kaijin's folk): little crabs, their shells and claws in their tier's colour, eyes on stalks,
    /// six legs and a pearl glowing on the back. Pips (the aliens' folk): upright bean-shaped natives in their tier's colour with one big eye, stubby
    /// feet and an antenna whose bulb glows in the tier's colour. About 0.45 tall: half a colonist.
    /// </summary>
    internal static Mesh FolkMesh(Shader shader)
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
        // Kani (crab-folk).
        var carapace = FolkMat(shader, 2, 0);
        var crab = FolkMat(shader, 2, 1, "#d8643a");
        var cEye = FolkMat(shader, 2, 1, "#16181c");
        var pearl = FolkMat(shader, 2, 2, "#cfefff");
        p.Add(MeshKit.Ball(0.12f, 0.12f, 10), MeshKit.Shaped(0, 0.13f, 0, new Vector3(0.85f, 1, 1.3f)), carapace); // the shell, wide side to side
        p.Add(MeshKit.Ball(0.1f, 0.07f, 8), MeshKit.Shaped(0, 0.09f, 0, new Vector3(0.85f, 1, 1.3f)), crab);      // its underside
        p.Add(MeshKit.Ball(0.016f, 0.03f, 6), -0.02f, 0.2f, 0, pearl);                                           // a pearl it wears on its back
        foreach (float z in new[] { -1f, 1f })
        {
            p.Add(MeshKit.Cyl(0.008f, 0.07f, 5), 0.08f, 0.2f, z * 0.035f, crab);                                // eyestalk
            p.Add(MeshKit.Ball(0.018f, 0.036f, 6), 0.08f, 0.24f, z * 0.035f, cEye);                             // eye
            p.Add(MeshKit.Cyl(0.014f, 0.08f, 5), MeshKit.At(0.1f, 0.13f, z * 0.1f, z * 0.6f, 0, -1.1f), crab); // arm
            p.Add(MeshKit.Ball(0.04f, 0.055f, 8), MeshKit.Shaped(0.15f, 0.15f, z * 0.12f, new Vector3(1.4f, 1, 0.8f)), carapace); // claw
            p.Add(MeshKit.Cone(0.018f, 0.0f, 0.05f, 5), MeshKit.At(0.2f, 0.17f, z * 0.12f, 0, 0, -1.3f), crab); // its pincer
            for (int k = -1; k <= 1; k++)                                                                       // three legs a side
                p.Add(MeshKit.Cyl(0.008f, 0.11f, 4), MeshKit.At(k * 0.045f, 0.06f, z * 0.13f, z * 1.0f, 0, 0), crab);
        }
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
        if (!Models) FolkSprites.Build(this);
    }

    /// <summary><c>--folk-models</c>: keep drawing the folk as 3D models (the sprites are baked from them).</summary>
    private static readonly bool Models = OS.GetCmdlineUserArgs().Contains("--folk-models");

    /// <summary>Drawing sprites (once the atlases are loaded or baked; till then, and with --folk-models, the models).</summary>
    private bool _sprites;

    /// <summary>Swaps the crowd's mesh for the sprite quad once the atlases are there.</summary>
    private void UseSprites()
    {
        if (_sprites || Models || !FolkSprites.Ready) return;
        var mat = new ShaderMaterial { Shader = new Shader { Code = FolkSprites.ShaderCode(Main.StyledRender) } };
        mat.SetShaderParameter("colour_tex", FolkSprites.Colour);
        mat.SetShaderParameter("data_tex", FolkSprites.Data);
        GameLooks.Styled(mat);
        // A new MultiMesh with the quad (the instance layout stays the same).
        _figures.Multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true,
            Mesh = FolkSprites.Quad(mat), InstanceCount = 0,
        };
        _buffer = [];
        _sprites = true;
        _changed = true;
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
        public int Version, Tier, Stories;
        public List<TilePos> Walk = new();
        public HashSet<TilePos> WalkSet = new();
        /// <summary>Doors (folk go in: no limit) and benches (one sitter each), each with the walk cell it is reached from.</summary>
        public List<(Vector3 Pos, Vector3 Face, bool Door, TilePos Next)> Spots = new();
        public Dictionary<TilePos, List<int>> SpotsBeside = new();
        public bool[] Taken = [];
        public int Doors;
    }

    private readonly Dictionary<int, Place> _places = new();
    private static readonly (int X, int Y)[] Dir4 = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    private Place PlaceOf(Colony.Core.Industry.Room room, FolkDistrict? hall)
    {
        int tier = hall?.Tier ?? -1, stories = hall != null ? HallLayout.Stories(hall.Count) : 0;
        if (_places.TryGetValue(room.Id, out var p) && p.Version == _sim.Rooms.Version && p.Tier == tier && p.Stories == stories) return p;
        p = new Place { Version = _sim.Rooms.Version, Tier = tier, Stories = stories };
        var covered = new HashSet<TilePos>();
        var layout = hall != null ? HallFurnishing.Of(_sim, hall) : [];
        foreach (var pl in layout)
            foreach (var c in HallLayout.CellsOf(pl)) covered.Add(c);
        foreach (var c in room.Cells.OrderBy(c => (c.Z, c.Y, c.X)))
            if (!covered.Contains(c) && _sim.Rooms.PartAt(c) == null) { p.Walk.Add(c); p.WalkSet.Add(c); }
        if (p.Walk.Count == 0) // a hall all houses (tiny): stand anywhere
            foreach (var c in room.Cells) { p.Walk.Add(c); p.WalkSet.Add(c); }
        foreach (var pl in layout)
        {
            var face = new Vector3(Dir4[pl.Facing].X, Dir4[pl.Facing].Y, 0);
            if (HallLayout.DoorStep(pl) is { } step)
            {
                if (!p.WalkSet.Contains(step)) continue;
                // The door: on the house's face, half a step in from the street cell.
                var at = new Vector3(step.X + 0.5f, step.Y + 0.5f, step.Z) - face * 0.45f;
                AddSpot(p, step, (at, -face, true, step));
                p.Doors++;
            }
            else if (pl.Kind == HamletKind.Bench && p.WalkSet.Contains(pl.Cell))
                AddSpot(p, pl.Cell, (new Vector3(pl.Cell.X + 0.5f, pl.Cell.Y + 0.5f, pl.Cell.Z + 0.14f) - face * 0.02f, face, false, pl.Cell));
        }
        p.Taken = new bool[p.Spots.Count];
        _places[room.Id] = p;
        return p;
    }

    private static void AddSpot(Place p, TilePos from, (Vector3, Vector3, bool, TilePos) spot)
    {
        if (!p.SpotsBeside.TryGetValue(from, out var list)) p.SpotsBeside[from] = list = new List<int>();
        list.Add(p.Spots.Count);
        p.Spots.Add(spot);
    }

    // ---- Frame -------------------------------------------------------------------------------------------

    private static readonly bool Timing = OS.GetCmdlineUserArgs().Contains("--folk-timing");
    private readonly System.Diagnostics.Stopwatch _watch = new();
    private int _timedFrames;
    private double _frameMs;

    public override void _Process(double delta)
    {
        using var _viewTime = FrameTimes.Time(FrameTimes.Folk);
        if (_sim == null) return;
        if (!_sprites) UseSprites();
        if (!Timing) { Frame(delta); return; }
        _watch.Restart();
        Frame(delta);
        _frameMs += _watch.Elapsed.TotalMilliseconds;
        if (++_timedFrames == 240)
        {
            GD.Print($"FolkView: {_frameMs / _timedFrames:0.00} ms a frame for {_figs.Count} figures ({_figs.Count(f => f.Kind == Kind.Traveller)} on the roads of {_siteRoutes.Count} sites, {_siteRoutes.Values.Sum(s => s.Routes.Count)} routes); frame {1000.0 / Engine.GetFramesPerSecond():0.0} ms");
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
        MeasurePace((float)delta);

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
        Roads(delta);
        if (_figs.Count == 0 && !_changed) return; // no folk: nothing to do
        if (dt > 0) AnimatePacks(dt * Pace);
        if (dt > 0 || _changed) WritePacks();
        if (dt > 0) Animate(dt);
        if (dt > 0 || _changed) Write();
        _changed = false;
    }

    // How fast the clock runs (measured from the ticks as they come, so a guest follows the host's pace too).
    private long _paceTick = -1;
    private float _paceSince, _tickSeconds = 1f / ColonySim.TicksPerSecond;

    private void MeasurePace(float delta)
    {
        _paceSince += delta;
        if (_sim.Tick == _paceTick) return;
        long passed = _sim.Tick - _paceTick;
        if (_paceTick >= 0 && passed is > 0 and < 50)
            _tickSeconds = Mathf.Lerp(_tickSeconds, Mathf.Clamp(_paceSince / passed, 0.002f, 0.5f), 0.25f);
        _paceTick = _sim.Tick;
        _paceSince = 0;
    }

    /// <summary>Game time per real second (1 at normal speed): the milling and shopping keep the clock's pace.</summary>
    private float Pace => Mathf.Clamp(1f / ColonySim.TicksPerSecond / _tickSeconds, 0.25f, 16f);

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
                    int n = System.Math.Min(d.Count - d.Employed - d.Farmers, place.Walk.Count + place.Doors * 2 * HallLayout.FolkPerStory);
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
        Packs(want);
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
        f.Lying = f.Sitting = f.Inside = false;
        f.Route = null;
        f.Wait = 0;
        // Its own place in the stream (from the figure, not the slot, so it keeps its line from tile to tile), at a pace
        // that takes the whole step to get there: the crowd flows on instead of stopping at every tile.
        f.Goal = new Vector3(s.Cell.X + 0.5f, s.Cell.Y + 0.5f, s.Cell.Z) + Lateral(f);
        float d = (f.Goal - f.Pos).Length();
        f.Speed = Mathf.Max(0.3f, d / (float)System.Math.Max(0.08, _stepInterval * 1.05));
        f.Walking = true;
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
        f.Inside = false;
        f.Route = null;
        f.Walking = false;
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

    /// <summary>A chartered room's crew posts: the free floor round its crewed machines, each facing its machine.</summary>
    private sealed class CrewRoom
    {
        public readonly List<(Vector3 Pos, float Yaw, bool Busy)> Posts = new();
        public readonly List<(Color Color, int Post)> Crew = new(); // one per figure: its tier's colour, its first post
        public bool Busy;
    }

    private readonly Dictionary<int, CrewRoom> _crewRooms = new();
    private static readonly (int X, int Y)[] Round8 = [(0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (1, -1), (-1, 1), (-1, -1)];

    /// <summary>A colony's farm hands are a crew keyed <c>FieldKey - faction</c> (room ids are positive).</summary>
    private const int FieldKey = -1000;
    /// <summary>Most farm-hand figures a colony shows, and most plots they hop between (a field of thousands needn't).</summary>
    private const int MaxFieldHands = 40, MaxFieldPosts = 200;

    /// <summary>
    /// Farm hands in the folk fields: a figure per hand (up to <see cref="MaxFieldHands"/>), hopping like a guild crew
    /// from plot to plot of the plots the hands keep (the first zoned of the colony's folk plots, as the sim keeps them).
    /// </summary>
    private void FieldCrews()
    {
        foreach (var faction in _sim.Factions)
        {
            int hands = faction.Guilds.FarmHands;
            if (hands == 0) continue;
            int posts = System.Math.Min(hands * Colony.Core.Balance.FolkFarmPlots, MaxFieldPosts);
            var crew = new CrewRoom { Busy = true };
            foreach (var c in _sim.Farms.Cells)
            {
                if (crew.Posts.Count >= posts) break;
                if (!_sim.Farms.IsFolk(c) || _sim.Farms.OwnerOf(c) != faction.Id) continue;
                crew.Posts.Add((new Vector3(c.X + 0.5f, c.Y + 0.5f, c.Z), (c.X * 7 + c.Y * 13) % 8 * Mathf.Tau / 8, true));
            }
            if (crew.Posts.Count == 0) continue;
            var tier = faction.Folk.Districts.Where(d => d.Farmers > 0).Select(d => d.TierInfo).FirstOrDefault() ?? Colony.Core.Industry.Catalog.FolkTiers[0];
            int n = System.Math.Min(System.Math.Min(hands, MaxFieldHands), crew.Posts.Count);
            for (int s = 0; s < n; s++) crew.Crew.Add((Rgb(tier.Color), s * crew.Posts.Count / n));
            _crewRooms[FieldKey - faction.Id] = crew;
        }
    }

    /// <summary>
    /// A figure beside each cell of a crewed machine (on free floor next to it). The figures stay as the crowd re-syncs
    /// (the flow steps every half second), so their dance carries on: while a batch is under way they hop from post to
    /// post round the benches (<see cref="Bustle"/>); between batches they stand at their posts.
    /// </summary>
    private void Crews()
    {
        _crewRooms.Clear();
        foreach (var faction in _sim.Factions)
            foreach (var room in _sim.Rooms.All)
            {
                if (!room.Chartered || room.Faction != faction.Id) continue;
                CrewRoom? crew = null;
                foreach (var m in room.Parts)
                {
                    if (!m.GuildStaffed && m.GuildLeft == 0) continue;
                    crew ??= new CrewRoom();
                    var tier = Colony.Core.Industry.Catalog.FolkTiers.FirstOrDefault(t => t.Education >= (m.Recipe?.Education ?? 0)) ?? Colony.Core.Industry.Catalog.FolkTiers[0];
                    bool busy = m.GuildLeft > 0;
                    crew.Busy |= busy;
                    var taken = new HashSet<TilePos>();
                    foreach (var cell in m.Cells)
                    {
                        int first = -1;
                        foreach (var (dx, dy) in Round8)
                        {
                            var q = new TilePos(cell.X + dx, cell.Y + dy, cell.Z);
                            if (_sim.Rooms.RoomAt(q) != m.Room || _sim.Rooms.PartAt(q) != null || !taken.Add(q)) continue;
                            if (crew.Posts.Exists(p => Mathf.FloorToInt(p.Pos.X) == q.X && Mathf.FloorToInt(p.Pos.Y) == q.Y && Mathf.RoundToInt(p.Pos.Z) == q.Z)) continue;
                            // Diagonal posts stand toward the corner: room to pass between them.
                            float off = dx != 0 && dy != 0 ? 0.12f : 0;
                            crew.Posts.Add((new Vector3(q.X + 0.5f - dx * off, q.Y + 0.5f - dy * off, q.Z), Mathf.Atan2(-dx, -dy), busy)); // facing the machine
                            if (first < 0 && (dx == 0 || dy == 0)) first = crew.Posts.Count - 1;
                        }
                        if (first >= 0) crew.Crew.Add((Rgb(tier.Color), first)); // one figure per machine cell with a free side
                    }
                }
                if (crew is { Crew.Count: > 0 }) _crewRooms[room.Id] = crew;
            }
        FieldCrews();

        // Keep the figures already dancing; drop the ones whose room has gone; add the missing.
        var kept = new Dictionary<int, HashSet<int>>();
        for (int i = 0; i < _figs.Count; i++)
        {
            var f = _figs[i];
            if (f.Kind != Kind.Crew) continue;
            if (!_crewRooms.TryGetValue(f.Room, out var crew) || f.Seat >= crew.Crew.Count || !(kept.TryGetValue(f.Room, out var seats) ? seats : kept[f.Room] = new()).Add(f.Seat))
            { _drop.Add(i); continue; }
            f.Color = crew.Crew[f.Seat].Color;
            if (f.Step >= crew.Posts.Count) { f.Step = crew.Crew[f.Seat].Post; f.Pos = f.Goal = crew.Posts[f.Step].Pos; f.Hop = 0; }
            _figs[i] = f;
        }
        foreach (var (id, crew) in _crewRooms)
            for (int s = 0; s < crew.Crew.Count; s++)
            {
                if (kept.TryGetValue(id, out var seats) && seats.Contains(s)) continue;
                var (color, post) = crew.Crew[s];
                var p = crew.Posts[post];
                var f = NewFig(new TilePos(Mathf.FloorToInt(p.Pos.X), Mathf.FloorToInt(p.Pos.Y), Mathf.RoundToInt(p.Pos.Z)), color);
                f.Yaw = f.Face = p.Yaw;
                f.Kind = Kind.Crew;
                f.Faction = id <= FieldKey ? FieldKey - id : _sim.Rooms.ById(id)?.Faction ?? 0;
                f.Room = id;
                f.Seat = s;
                f.Step = post;
                f.Pos = f.Goal = p.Pos;
                f.Wait = _rng.RandfRange(0.2f, 1.6f); // they don't all leap at once
                _figs.Add(f);
            }
    }

    /// <summary>
    /// A guild hand at a busy bench: it works a moment at its post (the work bob), then hops to another free post round
    /// the room's busy machines, in a little arc (now and then twirling as it goes, or with a skip in place), like helpers
    /// in a fairy tale keeping a workshop going. Between batches it stands at its post facing its machine.
    /// </summary>
    private void Bustle(ref Fig f, float dt)
    {
        if (!_crewRooms.TryGetValue(f.Room, out var crew) || f.Step >= crew.Posts.Count) return;
        if (f.Hop > 0)
        {
            f.Hop = Mathf.Min(1, f.Hop + dt * f.Speed);
            float t = f.Hop, d = new Vector2(f.Goal.X - f.From.X, f.Goal.Y - f.From.Y).Length();
            f.Pos = f.From.Lerp(f.Goal, t);
            f.Pos.Z += Mathf.Sin(Mathf.Pi * t) * (0.14f + 0.12f * Mathf.Min(d, 1.5f));
            if (f.Lane == 1) f.Yaw = f.Spin + Mathf.Tau * t; // a twirl in the air
            if (t >= 1)
            {
                f.Pos = f.Goal;
                f.Hop = 0;
                f.Yaw = crew.Posts[f.Step].Yaw;
                f.Wait = _rng.RandfRange(0.7f, 2.2f);
            }
            f.Walking = false;
            return;
        }
        var post = crew.Posts[f.Step];
        f.Walking = post.Busy; // at work: the quick bob
        if (!crew.Busy) { f.Yaw = post.Yaw; return; }
        if ((f.Wait -= dt) > 0) return;

        // Off to another post: a free one by a busy machine (else a little skip where it stands).
        int pick = -1, seen = 0;
        for (int k = 0; k < crew.Posts.Count; k++)
        {
            if (k == f.Step || !crew.Posts[k].Busy) continue;
            // Nearer posts more often: a skip along the bench, now and then a dash across the room.
            float d = new Vector2(crew.Posts[k].Pos.X - f.Pos.X, crew.Posts[k].Pos.Y - f.Pos.Y).Length();
            if (d > 3.5f && _rng.Randf() < 0.75f) continue;
            if (_rng.RandiRange(0, seen++) == 0) pick = k;
        }
        if (pick >= 0 && Held(f.Room, pick)) pick = -1; // taken: a skip in place instead (one look over the crowd a hop, not one a post)
        f.From = f.Pos;
        if (pick >= 0) { f.Step = pick; f.Goal = crew.Posts[pick].Pos; }
        else f.Goal = f.Pos;
        float dist = new Vector2(f.Goal.X - f.From.X, f.Goal.Y - f.From.Y).Length();
        f.Speed = 2.6f / Mathf.Max(0.6f, dist); // about a third of a second a tile, never slower than a skip
        f.Lane = _rng.Randf() < (pick >= 0 ? 0.2f : 0.5f) ? 1 : 0;
        f.Spin = dist > 0.05f ? Mathf.Atan2(f.Goal.X - f.From.X, f.Goal.Y - f.From.Y) : f.Yaw;
        f.Yaw = f.Spin;
        f.Hop = 0.0001f;
    }

    /// <summary>Whether another of the crew stands at (or is hopping to) a post.</summary>
    private bool Held(int room, int post)
    {
        foreach (var g in _figs)
            if (g.Kind == Kind.Crew && g.Room == room && g.Step == post) return true;
        return false;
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
        float paced = dt * Pace; // the residents and shoppers live by the clock; movers already keep the flow's step
        float turn = 1 - Mathf.Exp(-dt * Mathf.Max(1f, Pace) * 10f);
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
                    // Between flow steps it keeps its stride a moment (the next step is due): no stop-start at every tile.
                    if (!f.Walking) { f.Wait += dt; f.Walking = f.Wait < _stepInterval * 0.75; }
                    break;
                case Kind.Resident:
                    Mill(ref f, paced, night);
                    break;
                case Kind.Crew:
                    Bustle(ref f, dt * Mathf.Clamp(Pace, 0.5f, 2f)); // keeps time with the clock, but no frenzy at top speed
                    break;
                case Kind.Shopper:
                    Shop(ref f, paced);
                    break;
                case Kind.Traveller:
                    Travel(ref f, paced, night);
                    break;
                case Kind.Caravan:
                    CaravanStep(ref f, dt);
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

    /// <summary>A figure's own place across a street or lane (fixed by the figure, so it keeps its line as it walks).</summary>
    private static Vector3 Lateral(in Fig f) => new((f.Phase - 0.5f) * 0.5f, (f.Scale - 1f) * 2.4f, 0);

    /// <summary>
    /// A resident's day: it walks somewhere (a stroll of a few streets, toward the emptier floor; now and then to a door,
    /// going in a while, or to a bench to sit), cell after cell without stopping, then stands a while. At night most go
    /// home: to the nearest door, and in till morning. Its way is found over the hall's free floor (a short search).
    /// </summary>
    private void Mill(ref Fig f, float dt, bool night)
    {
        if (!_places.TryGetValue(f.Room, out var place)) return;
        if (f.Route != null) { Follow(ref f, dt, place); return; }
        if (f.Walking) { Walk(ref f, dt); if (!f.Walking) Arrive(ref f, place, night); return; }
        if (f.Inside)
        {
            if (night) return; // abed till morning
            if (f.Wait > 0) { f.Wait -= dt; return; }
            f.Inside = false; // out of the door, onto the street
            if (f.Seat >= 0 && f.Seat < place.Spots.Count) f.Pos = place.Spots[f.Seat].Pos;
            Release(ref f, place);
            f.Goal = Centre(f.Cell) + Lateral(f) * 0.5f;
            f.Speed = 0.9f;
            f.Walking = true;
            f.Yaw = Mathf.Atan2(f.Goal.X - f.Pos.X, f.Goal.Y - f.Pos.Y);
            f.Wait = 0;
            return;
        }
        if (f.Sitting && f.Wait > 0 && !night) { f.Wait -= dt; return; }
        if (f.Sitting) { Release(ref f, place); f.Goal = Centre(f.Cell) + Lateral(f) * 0.5f; f.Speed = 0.8f; f.Walking = true; return; }
        if (f.Wait > 0 && !(night && f.Wait > 1f)) { f.Wait -= dt; return; }
        if (!place.WalkSet.Contains(f.Cell)) // came in over a house: onto the nearest free floor
        {
            var c = f.Cell;
            f.Cell = place.Walk.OrderBy(w => System.Math.Abs(w.X - c.X) + System.Math.Abs(w.Y - c.Y) + 3 * System.Math.Abs(w.Z - c.Z)).First();
            f.Goal = Centre(f.Cell) + Lateral(f) * 0.5f;
            f.Speed = 1f;
            f.Walking = true;
            return;
        }
        float roll = _rng.Randf();
        if (place.Doors > 0 && (night ? roll < 0.85f : roll < 0.3f))
        {
            if (RouteTo(ref f, place, s => place.Spots[s].Door)) return; // home, or calling on someone
        }
        else if (!night && roll < 0.28f && place.Spots.Count > place.Doors)
        {
            if (RouteTo(ref f, place, s => !place.Spots[s].Door && !place.Taken[s])) return; // a bench
        }
        if (!night && _rng.Randf() < 0.3f) { f.Wait = _rng.RandfRange(1f, 4f); return; } // stand a while
        Stroll(ref f, place);
    }

    private readonly Dictionary<TilePos, TilePos> _from = new();
    private readonly Queue<TilePos> _open = new();
    private readonly List<TilePos> _seen = new();
    private static readonly (int X, int Y)[] Steps8 = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];

    /// <summary>A search over the free floor from where a figure stands: stops at the first cell <paramref name="stop"/>
    /// takes, or after <paramref name="max"/> cells. Diagonals only where both sides are free (no cutting corners).</summary>
    private TilePos? Search(TilePos from, Place place, System.Func<TilePos, bool>? stop, int max)
    {
        _from.Clear();
        _open.Clear();
        _seen.Clear();
        _from[from] = from;
        _open.Enqueue(from);
        while (_open.TryDequeue(out var c))
        {
            _seen.Add(c);
            if (stop != null && stop(c)) return c;
            if (_seen.Count >= max) break;
            foreach (var (dx, dy) in Steps8)
            {
                var n = new TilePos(c.X + dx, c.Y + dy, c.Z);
                if (!place.WalkSet.Contains(n) || _from.ContainsKey(n)) continue;
                if (dx != 0 && dy != 0 && (!place.WalkSet.Contains(new TilePos(c.X + dx, c.Y, c.Z)) || !place.WalkSet.Contains(new TilePos(c.X, c.Y + dy, c.Z)))) continue;
                _from[n] = c;
                _open.Enqueue(n);
            }
        }
        return null;
    }

    private List<TilePos> Trace(TilePos to)
    {
        var route = new List<TilePos>();
        for (var c = to; ; c = _from[c])
        {
            route.Add(c);
            if (_from[c] == c) break;
        }
        route.Reverse();
        return route;
    }

    /// <summary>Walks to the nearest spot (a door, a free bench) that <paramref name="ok"/> takes; false if none is near.</summary>
    private bool RouteTo(ref Fig f, Place place, System.Func<int, bool> ok)
    {
        int found = -1;
        var end = Search(f.Cell, place, c =>
        {
            if (!place.SpotsBeside.TryGetValue(c, out var spots)) return false;
            foreach (int s in spots)
                if (ok(s)) { found = s; return true; }
            return false;
        }, 400);
        if (end is not { } e || found < 0) return false;
        if (!place.Spots[found].Door) place.Taken[found] = true;
        f.Seat = found;
        Start(ref f, Trace(e));
        return true;
    }

    /// <summary>A stroll: to one of the cells a few streets off, the emptier the likelier.</summary>
    private void Stroll(ref Fig f, Place place)
    {
        Search(f.Cell, place, null, 48);
        if (_seen.Count <= 1) { f.Wait = _rng.RandfRange(1f, 3f); return; }
        TilePos best = f.Cell;
        float bestScore = float.MaxValue;
        for (int k = 0; k < 5; k++)
        {
            var c = _seen[_rng.RandiRange(_seen.Count / 3, _seen.Count - 1)];
            float score = _crowd.GetValueOrDefault(c) + _rng.Randf();
            if (score < bestScore) (best, bestScore) = (c, score);
        }
        _crowd[f.Cell] = _crowd.GetValueOrDefault(f.Cell) - 1;
        _crowd[best] = _crowd.GetValueOrDefault(best) + 1;
        Start(ref f, Trace(best));
    }

    private void Start(ref Fig f, List<TilePos> route)
    {
        f.Route = route;
        f.Step = 0;
        f.Goal = Waypoint(f, route, 0);
        f.Speed = _rng.RandfRange(0.75f, 1.15f);
        f.Walking = true;
    }

    /// <summary>Where along its route a figure heads: the cell's centre, set off by its own place across the street (half
    /// as much at the ends), so walkers keep their lines and pass each other.</summary>
    private static Vector3 Waypoint(in Fig f, List<TilePos> route, int step) =>
        Centre(route[step]) + Lateral(f) * (step == route.Count - 1 ? 0.5f : 1f);

    /// <summary>Along its route, waypoint to waypoint without stopping; at the end it arrives.</summary>
    private void Follow(ref Fig f, float dt, Place place)
    {
        float left = f.Speed * dt;
        var route = f.Route!;
        while (left > 0)
        {
            var to = f.Goal - f.Pos;
            float d = to.Length();
            if (d > left)
            {
                f.Pos += to / d * left;
                f.Yaw = Mathf.Atan2(to.X, to.Y);
                break;
            }
            f.Pos = f.Goal;
            left -= d;
            f.Cell = route[f.Step];
            if (++f.Step >= route.Count)
            {
                f.Route = null;
                f.Walking = false;
                Arrive(ref f, place, Night);
                return;
            }
            f.Goal = Waypoint(f, route, f.Step);
        }
        f.Walking = true;
    }

    /// <summary>At the end of a walk: in at the door, down on the bench, or a pause where it stands.</summary>
    private void Arrive(ref Fig f, Place place, bool night)
    {
        if (f.Seat >= 0 && f.Seat < place.Spots.Count && !f.Inside && !f.Sitting)
        {
            var spot = place.Spots[f.Seat];
            if (spot.Next == f.Cell)
            {
                if (spot.Door)
                {
                    f.Inside = true;
                    f.Wait = night ? 0 : _rng.RandfRange(6f, 25f);
                }
                else
                {
                    f.Pos = spot.Pos;
                    f.Sitting = true;
                    f.Yaw = f.Face = Mathf.Atan2(spot.Face.X, spot.Face.Y);
                    f.Wait = _rng.RandfRange(5f, 15f);
                }
                return;
            }
            Release(ref f, place);
        }
        f.Wait = _rng.RandfRange(0.6f, 3.5f);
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
        if (f.Walking) { Walk(ref f, dt); if (f.Walking) return; } // reached the tile: straight on to the next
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
            if (f.Inside) continue; // indoors
            if (Mathf.FloorToInt(f.Pos.Z + 0.01f) > top || Veil.Hides(_sim.World, f.Cell)) continue; // (or on an unvisited sky island)
            Basis basis;
            float lift = 0;
            if (_sprites) basis = Basis.Identity; // the shader turns the quad to the camera and picks the frame by Face
            else if (f.Lying && !f.Walking)
            {
                var along = new Vector3(Mathf.Sin(f.Yaw), 0, Mathf.Cos(f.Yaw));
                basis = new Basis(Vector3.Up.Cross(along).Normalized(), Mathf.Pi / 2) * new Basis(Vector3.Up, f.Phase * 3f);
                lift = f.Seat >= 0 ? 0 : 0.07f;
            }
            else basis = new Basis(Vector3.Up, f.Face - Mathf.Pi / 2); // the figure faces +x; Face is atan2(x, y) of its way
            if (!_sprites) basis = basis.Scaled(Vector3.One * f.Scale); // sprites: the size rides in the colour's alpha
            int o = n * 20;
            var b = _buffer;
            b[o] = basis.X.X; b[o + 1] = basis.Y.X; b[o + 2] = basis.Z.X; b[o + 3] = f.Pos.X;
            b[o + 4] = basis.X.Y; b[o + 5] = basis.Y.Y; b[o + 6] = basis.Z.Y; b[o + 7] = f.Pos.Z + lift;
            b[o + 8] = basis.X.Z; b[o + 9] = basis.Y.Z; b[o + 10] = basis.Z.Z; b[o + 11] = f.Pos.Y;
            b[o + 12] = f.Color.R; b[o + 13] = f.Color.G; b[o + 14] = f.Color.B;
            b[o + 15] = _sprites ? f.Scale * 0.5f : 1;
            b[o + 16] = f.Phase;
            b[o + 17] = f.Walking ? 1 : 0;
            b[o + 18] = (f.Lying || f.Sitting) && !f.Walking ? 1 : 0;
            float race = RaceLooks.OfFaction(_sim, f.Faction); // which shape (its look): homunculus, pip or kani
            b[o + 19] = _sprites ? race + Mathf.PosMod(f.Face / Mathf.Tau, 1f) * 0.499f : race; // sprites: and the way it faces, as half a share of a turn
            n++;
        }
        mm.Buffer = _buffer;
        mm.VisibleInstanceCount = n;
    }
}
