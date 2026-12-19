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
    private struct Shown { public Vector3 Pos; public float Face; public float Lift; public bool Seen; }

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
    public Vector3 FeetOf(Animal a) => _shown.TryGetValue(a.Id, out var s) && s.Seen ? s.Pos + Vector3.Up * s.Lift : Target(a);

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
        if (mm.InstanceCount < all.Count)
        {
            mm.InstanceCount = System.Math.Max(256, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)all.Count));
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

    private Colony.Core.Agents.Colonist? ById(int id)
    {
        foreach (var c in _sim.Colonists) if (c.Id == id) return c;
        return null;
    }
}
