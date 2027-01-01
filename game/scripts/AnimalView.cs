using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Nature;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// Draws the land animals (<see cref="Wildlife"/>) as sprites (<see cref="AnimalSprites"/>) in one MultiMesh: each eased
/// towards where the sim has it (between cells mid-step), turned the way it goes (or at what it fights), trotting or
/// galloping as it moves, a lunge as it strikes, a red flash as it is struck. Hidden above the view level and on
/// unvisited sky islands, as the folk. Nothing is drawn until the sprites are baked (a few frames on the first run).
/// </summary>
public partial class AnimalView : Node3D
{
    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private MultiMeshInstance3D _herds = null!;
    private bool _sprites;
    private float[] _buffer = [];

    /// <summary>Where each animal is drawn, the way it faces, and how far up the water it swims.</summary>
    private struct Shown { public Vector3 Pos; public float Face; public float Lift; public bool Seen; public Vector3 Nudge; }

    /// <summary>Where a kind swims in the water (its look's <c>swim</c>): at the surface, in the middle, on the bottom, deep.</summary>
    private enum Layer : byte { Surface, Middle, Bottom, Deep }
    private static Layer[]? _layers;

    private static Layer LayerOf(AnimalKind k)
    {
        if (_layers == null)
        {
            _layers = new Layer[Animals.All.Count];
            foreach (var kind in Animals.All)
            {
                using var doc = System.Text.Json.JsonDocument.Parse(kind.Look);
                string s = doc.RootElement.TryGetProperty("swim", out var v) ? v.GetString() ?? "" : "";
                _layers[kind.Index] = s switch { "middle" => Layer.Middle, "bottom" => Layer.Bottom, "deep" => Layer.Deep, _ => Layer.Surface };
            }
        }
        return _layers[k.Index];
    }

    /// <summary>
    /// How far over the floor an animal swims, in levels: a fish at its kind's depth in the water (each a little apart, never
    /// out of it), a whale or a seal at the surface with its back out, anything else that swims (a deer crossing a river)
    /// with its head above the water. Nothing on dry ground or wading.
    /// </summary>
    private float SwimLift(Animal a, float reach)
    {
        float depth = _sim.Water.DepthAt(a.Position).Depth;
        if (a.NextStep is { } next) depth = Mathf.Lerp(depth, _sim.Water.DepthAt(next).Depth, a.StepProgress);
        if (a.Kind.IsAquatic)
        {
            if (depth < 0.3f) return 0f;
            float room = Mathf.Max(0f, depth - 0.15f - 0.35f * reach);
            float spread = ((a.Id * 0.618034f) % 1f - 0.5f) * 0.5f;
            return LayerOf(a.Kind) switch
            {
                Layer.Surface => Mathf.Max(0f, depth - 0.45f * reach),
                Layer.Bottom => Mathf.Min(0.05f, room),
                Layer.Deep => Mathf.Clamp(depth * (0.25f + spread * 0.3f), 0f, room),
                _ => Mathf.Clamp(depth * (0.5f + spread), 0f, room),
            };
        }
        // A flier on the wing (going somewhere in a hurry, or off the ground): a little over where it is, flapping.
        if (a.Kind.Flies && (a.NextStep != null && a.Mode is AnimalMode.Flee or AnimalMode.Hunt or AnimalMode.Raid or AnimalMode.Leave or AnimalMode.Wander
            || !Colony.Core.Navigation.Movement.IsStandable(_sim.World, a.Position))) return 0.6f + 0.4f * reach;
        // Afloat (deeper than it stands): its back at the surface.
        return depth > 0.8f ? Mathf.Max(0f, depth - 0.55f * reach - 0.2f) : 0f;
    }
    private readonly Dictionary<int, Shown> _shown = new();
    private readonly List<int> _gone = new();

    /// <summary>The view (for the selection ring).</summary>
    public static AnimalView? Current { get; private set; }

    /// <summary>Where the camera looks and how far back it is (for the roaming groups drawn round where it looks).</summary>
    public System.Func<(Vector3 Focus, float Distance)>? Camera { get; set; }

    /// <summary>Roaming groups (<see cref="Roamer"/>s not out as animals) are drawn round where the camera looks when it is this
    /// near: a few figures wandering about the group's place, moving with it between its moves. Only a picture: the sim
    /// doesn't know them as animals until someone is near.</summary>
    private const float RoamersFrom = 220f;

    public void Initialize(ColonySim sim, WorldView world)
    {
        _sim = sim;
        _world = world;
        Current = this;
        _herds = new MultiMeshInstance3D { CastShadow = GeometryInstance3D.ShadowCastingSetting.On };
        _herds.CustomAabb = new Aabb(new Vector3(-8, -8, -8), new Vector3(sim.World.Width + 16, sim.World.Height + 16, sim.World.Depth + 16));
        AddChild(_herds);
        AnimalSprites.Build(this);
    }

    public override void _ExitTree()
    {
        if (Current == this) Current = null;
    }

    /// <summary>Where an animal's feet are drawn.</summary>
    public Vector3 FeetOf(Animal a) => _shown.TryGetValue(a.Id, out var s) && s.Seen ? s.Pos + s.Nudge + Vector3.Up * s.Lift : Target(a);

    private static Vector3 Center(TilePos p) => new(p.X + 0.5f, p.Z, p.Y + 0.5f);

    private static Vector3 Target(Animal a) =>
        a.NextStep is { } next ? Center(a.Position).Lerp(Center(next), a.StepProgress) : Center(a.Position);

    private void UseSprites()
    {
        if (_sprites || !AnimalSprites.Ready) return;
        var mat = new ShaderMaterial { Shader = new Shader { Code = AnimalSprites.ShaderCode(Main.StyledRender) } };
        mat.SetShaderParameter("colour_tex", AnimalSprites.Colour);
        mat.SetShaderParameter("data_tex", AnimalSprites.Data);
        GameLooks.Styled(mat);
        _herds.Multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true,
            Mesh = AnimalSprites.Quad(mat), InstanceCount = 0,
        };
        _sprites = true;
    }

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        if (!_sprites) UseSprites();
        if (!_sprites) return;
        float dt = (float)delta;
        var all = _sim.Wildlife.All;
        var mm = _herds.Multimesh;
        int roaming = RoamersShown();
        if (mm.InstanceCount < all.Count + roaming)
        {
            mm.InstanceCount = System.Math.Max(256, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)(all.Count + roaming)));
            _buffer = new float[mm.InstanceCount * 20];
        }
        long tick = _sim.Tick;
        int top = _world.ViewLevel + 1, n = 0;
        float ease = 1f - Mathf.Exp(-dt * 14f), turn = 1f - Mathf.Exp(-dt * 10f);
        foreach (var a in all)
        {
            if (a.Dead) continue;
            var target = Target(a);
            _shown.TryGetValue(a.Id, out var s);
            if (!s.Seen || s.Pos.DistanceSquaredTo(target) > 9f) s = new Shown { Pos = target, Face = s.Seen ? s.Face : a.Id * 0.7f, Seen = true };
            var step = target - s.Pos;
            s.Pos += step * ease;
            // It faces the way it goes, or what it fights or hunts when near.
            Vector3? look = null;
            if (a.Hostile && a.TargetId >= 0)
            {
                var at = a.TargetIsAnimal ? _sim.Wildlife.ById(a.TargetId)?.Position : ById(a.TargetId)?.Position;
                if (at is { } t && Mathf.Abs(t.X - a.Position.X) + Mathf.Abs(t.Y - a.Position.Y) <= 3) look = Center(t) - s.Pos;
            }
            if (look is null && a.NextStep is { } next) look = Center(next) - Center(a.Position);
            if (look is { } l && l.X * l.X + l.Z * l.Z > 1e-4f)
            {
                float want = Mathf.Atan2(l.X, l.Z);
                s.Face += Mathf.Wrap(want - s.Face, -Mathf.Pi, Mathf.Pi) * turn;
            }
            _shown[a.Id] = s;
            if (a.Position.Z > top || Veil.Hides(_sim.World, a.Position)) continue;

            var pos = s.Pos;
            float reach = AnimalSprites.Reach.Length > a.Kind.Index ? AnimalSprites.Reach[a.Kind.Index] : 0.5f;
            // Personal space (Crowd): animals step aside from people and each other; fliers and swimmers keep to their own.
            if (!a.Kind.Flies && a.Mode != AnimalMode.Stranded)
            {
                float radius = Mathf.Clamp(reach * 0.35f, 0.12f, 0.55f);
                long key = (1L << 40) + a.Id;
                Crowd.Add(key, pos, radius);
                var aside = Crowd.Keep(_sim.World, a.Position.Z, pos, Crowd.Push(key, pos, radius));
                s.Nudge = s.Nudge.Lerp(aside, 1f - Mathf.Exp(-dt * 5f));
                pos += Crowd.Keep(_sim.World, a.Position.Z, pos, s.Nudge);
                _shown[a.Id] = s;
            }
            // Up in the water (eased, so it rises and sinks smoothly), bobbing a little.
            float lift = SwimLift(a, reach);
            s.Lift += (lift - s.Lift) * (1f - Mathf.Exp(-dt * 3f));
            _shown[a.Id] = s;
            pos.Y += s.Lift;
            float now = Time.GetTicksMsec() / 1000f;
            if (s.Lift > 0.05f) pos.Y += a.Kind.Flies ? Mathf.Sin(now * 7f + a.Id) * 0.06f : Mathf.Sin(now * 1.7f + a.Id) * 0.04f; // wingbeats; afloat
            // Stranded: it flops, a hop now and then.
            if (a.Mode == AnimalMode.Stranded)
                pos.Y += Mathf.Max(0f, Mathf.Sin(now * 9f + a.Id)) * Mathf.Max(0f, Mathf.Sin(now * 1.3f + a.Id * 2f)) * 0.22f * reach;
            long since = tick - a.LastStrike;
            if (since is >= 0 and < 6) // the lunge
                pos += new Vector3(Mathf.Sin(s.Face), 0, Mathf.Cos(s.Face)) * (0.3f * reach * (1f - since / 6f));
            bool hurt = tick - a.LastHurt is >= 0 and < 5;
            float pace = a.NextStep is null ? 0f : a.Mode is AnimalMode.Flee or AnimalMode.Hunt or AnimalMode.Fight or AnimalMode.Raid ? 1f : 0.45f;

            int o = n * 20;
            var b = _buffer;
            b[o] = 1; b[o + 1] = 0; b[o + 2] = 0; b[o + 3] = pos.X;
            b[o + 4] = 0; b[o + 5] = 1; b[o + 6] = 0; b[o + 7] = pos.Y;
            b[o + 8] = 0; b[o + 9] = 0; b[o + 10] = 1; b[o + 11] = pos.Z;
            b[o + 12] = 1; b[o + 13] = hurt ? 0.45f : 1; b[o + 14] = hurt ? 0.45f : 1;
            b[o + 15] = reach;
            b[o + 16] = (a.Id * 0.618034f) % 1f;
            b[o + 17] = pace;
            b[o + 18] = a.Still ? 1 : 0;
            b[o + 19] = a.Kind.Index + Mathf.PosMod(s.Face / Mathf.Tau, 1f) * 0.499f;
            n++;
        }
        _figures.Clear();
        if (roaming > 0) n = DrawRoamers(n, top);
        mm.Buffer = _buffer;
        mm.VisibleInstanceCount = n;
        // Forget those gone (now and then: the table only holds what lives near the colonies).
        if (_shown.Count > all.Count + 64)
        {
            _gone.Clear();
            foreach (var id in _shown.Keys) if (_sim.Wildlife.ById(id) is null) _gone.Add(id);
            foreach (var id in _gone) _shown.Remove(id);
        }
    }

    // ---- Roaming groups round where the camera looks ----------------------------------------------------------------------

    private readonly List<Roamer> _near = new();
    /// <summary>Where each roaming group's figures were drawn this frame (for picking them with the mouse).</summary>
    private readonly List<(Vector3 Feet, Roamer Roamer, float Reach)> _figures = new();
    private Vector3 _focus;
    private float _reach;

    /// <summary>Picks the roaming groups to draw this frame (within reach of where the camera looks, near enough); how many figures.</summary>
    private int RoamersShown()
    {
        _near.Clear();
        if (Camera is null) return 0;
        var (focus, distance) = Camera();
        if (distance > RoamersFrom) return 0;
        _focus = focus;
        _reach = Mathf.Clamp(distance * 1.4f, 48f, 200f);
        int n = 0;
        foreach (var r in _sim.Wildlife.Roamers)
        {
            if (r.Out || r.Count <= 0) continue;
            var p = RoamerAt(r);
            if (Mathf.Abs(p.X - focus.X) > _reach || Mathf.Abs(p.Y - focus.Z) > _reach) continue;
            _near.Add(r);
            n += r.Count;
        }
        return n;
    }

    /// <summary>The middle of a roaming group's figures on the ground (for the selection ring), or null off the map.</summary>
    public Vector3? RoamerFeet(Roamer r)
    {
        var at = RoamerAt(r);
        int x = (int)at.X, y = (int)at.Y;
        if (!_sim.World.InBounds(x, y, 0)) return null;
        int ground = _sim.World.GroundLevel(x, y);
        return ground < 0 ? null : new Vector3(at.X, ground + 1, at.Y);
    }

    /// <summary>Where a group is drawn: eased from where it was to where it is over the time between its moves.</summary>
    private Vector2 RoamerAt(Roamer r)
    {
        float k = Mathf.Clamp((_sim.Tick - r.MovedAt) / (float)Balance.RoamEvery, 0f, 1f);
        return new Vector2(Mathf.Lerp(r.FromX, r.X, k) + 0.5f, Mathf.Lerp(r.FromY, r.Y, k) + 0.5f);
    }

    /// <summary>Each near group's figures: spread round its place, each wandering a little, walking the way the group goes.</summary>
    private int DrawRoamers(int n, int top)
    {
        var w = _sim.World;
        var b = _buffer;
        float now = Time.GetTicksMsec() / 1000f;
        foreach (var r in _near)
        {
            var at = RoamerAt(r);
            bool moving = (r.FromX != r.X || r.FromY != r.Y) && _sim.Tick - r.MovedAt < Balance.RoamEvery;
            float heading = Mathf.Atan2(r.X - r.FromX, r.Y - r.FromY);
            float reach = AnimalSprites.Reach.Length > r.Kind.Index ? AnimalSprites.Reach[r.Kind.Index] : 0.5f;
            float spread = 1.2f + Mathf.Sqrt(r.Count) * 1.3f;
            for (int i = 0; i < r.Count && n * 20 + 20 <= b.Length; i++)
            {
                float seed = (r.Id * 7 + i) * 0.618034f % 1f;
                float ang = seed * Mathf.Tau + now * 0.05f * (i % 2 == 0 ? 1 : -1);
                float rad = i == 0 ? 0f : spread * (0.45f + 0.55f * ((seed * 13.7f) % 1f));
                float x = at.X + Mathf.Cos(ang) * rad + Mathf.Sin(now * 0.3f + seed * 9f) * 0.6f;
                float y = at.Y + Mathf.Sin(ang) * rad + Mathf.Cos(now * 0.27f + seed * 7f) * 0.6f;
                int cx = (int)x, cy = (int)y;
                if (!w.InBounds(cx, cy, 0)) continue;
                int ground = w.GroundLevel(cx, cy);
                if (ground < 0) continue;
                var cell = new TilePos(cx, cy, ground + 1);
                if (cell.Z > top || Veil.Hides(w, cell) || _sim.Water.Level(cell) >= 3) continue;
                float face = moving ? heading : seed * Mathf.Tau + Mathf.Sin(now * 0.2f + seed * 5f);
                int o = n * 20;
                b[o] = 1; b[o + 1] = 0; b[o + 2] = 0; b[o + 3] = x;
                b[o + 4] = 0; b[o + 5] = 1; b[o + 6] = 0; b[o + 7] = cell.Z;
                b[o + 8] = 0; b[o + 9] = 0; b[o + 10] = 1; b[o + 11] = y;
                b[o + 12] = 1; b[o + 13] = 1; b[o + 14] = 1;
                b[o + 15] = reach;
                b[o + 16] = seed;
                b[o + 17] = moving ? 0.45f : 0f;
                b[o + 18] = !moving && ((seed * 31f) % 1f) < 0.35f ? 1 : 0;
                b[o + 19] = r.Kind.Index + Mathf.PosMod(face / Mathf.Tau, 1f) * 0.499f;
                _figures.Add((new Vector3(x, cell.Z, y), r, reach));
                n++;
            }
        }
        return n;
    }

    // ---- Picking: what is drawn under the mouse ------------------------------------------------------------------------

    /// <summary>
    /// The animal drawn under a point on the screen (its sprite: round where it is drawn, not the cell the sim has it in, so
    /// one mid-step, swimming, flying or bigger than a tile is picked where it is seen), the nearest to the point's middle;
    /// else a roaming group whose figure is under it (<paramref name="roamer"/>). Null and null: none.
    /// </summary>
    public Animal? AnimalUnder(Camera3D cam, Vector2 mouse, out Roamer? roamer)
    {
        roamer = null;
        if (_sim == null || cam == null) return null;
        int top = _world.ViewLevel + 1;
        Animal? best = null;
        float bestScore = 1f;
        foreach (var a in _sim.Wildlife.All)
        {
            if (a.Dead || a.Position.Z > top || Veil.Hides(_sim.World, a.Position)) continue;
            float reach = AnimalSprites.Reach.Length > a.Kind.Index ? AnimalSprites.Reach[a.Kind.Index] : 0.5f;
            if (Score(cam, mouse, FeetOf(a), reach) is { } s && s < bestScore) (best, bestScore) = (a, s);
        }
        if (best != null) return best;
        foreach (var (feet, r, reach) in _figures)
            if (!r.Out && Score(cam, mouse, feet, reach) is { } s && s < bestScore) (roamer, bestScore) = (r, s);
        return null;
    }

    /// <summary>How near a point on the screen is to the middle of a sprite drawn at <paramref name="feet"/> (0 its middle, 1 its
    /// edge), or null if it is off the sprite. The sprite is a square of half size <paramref name="reach"/> round the feet; the
    /// beast's body is mostly its upper half, so the target sits a little over the feet (a few pixels at least, far out).</summary>
    private static float? Score(Camera3D cam, Vector2 mouse, Vector3 feet, float reach)
    {
        var mid = feet + Vector3.Up * (reach * 0.3f);
        if (cam.IsPositionBehind(mid)) return null;
        var at = cam.UnprojectPosition(mid);
        float r = (cam.UnprojectPosition(mid + cam.GlobalBasis.X * Mathf.Max(0.45f, reach * 0.7f)) - at).Length();
        r = Mathf.Max(r, 10f);
        float d = (mouse - at).Length() / r;
        return d <= 1f ? d : null;
    }

    private Colony.Core.Agents.Colonist? ById(int id)
    {
        foreach (var c in _sim.Colonists) if (c.Id == id) return c;
        return null;
    }
}
