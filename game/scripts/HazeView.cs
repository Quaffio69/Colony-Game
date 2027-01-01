using System;
using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Orders;
using Godot;

namespace ColonyGame;

/// <summary>
/// What the colony's dowsing readings found (docs/design/world.md, Dowsing), drawn as a prospector's map on the cut: each
/// block a reading marked is a flat tile the size of its block, gold for lodes and blue for hollows nobody has seen, with a
/// bright rim and a hatched fill (a hazy reading's tiles are big and loose). A block cut through by the view shows brightest;
/// those under the cut show fainter the deeper they lie, down to <see cref="BelowCut"/> levels; none hang above the cut, so
/// slicing down through the rock walks the map down with it. The spot a dowser is going to (or standing at) is ringed brass.
/// Before, soft 3D clouds seen through the rock ran together into a fog over the whole screen.
/// </summary>
public partial class HazeView : Node3D
{
    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private Func<int> _player = () => 0;
    private MultiMeshInstance3D _mesh = null!;
    private int _drawnVersion = -1, _drawnLevel = int.MinValue, _drawnPlayer = -1;

    /// <summary>How many levels under the cut a reading's blocks still show (fading).</summary>
    public const int BelowCut = 8;

    private static readonly Color Ore = new(1f, 0.76f, 0.2f), Hollow = new(0.32f, 0.66f, 1f), Spot = new(1f, 0.86f, 0.5f);

    // A flat tile: a rounded square, a bright rim and a fill hatched on the diagonal (custom.r: 1 for the dowser's spot, a ring).
    private const string ShaderCode = @"
shader_type spatial;
render_mode unshaded, blend_mix, cull_disabled, shadows_disabled, depth_draw_never;
varying float ring;
varying float size;
void vertex() {
    ring = INSTANCE_CUSTOM.r;
    size = max(INSTANCE_CUSTOM.g, 1.0);
}
void fragment() {
    vec2 q = abs(UV - 0.5) * 2.0;           // 0 at the middle, 1 at the edge
    float r = ring > 0.5 ? length(UV - 0.5) * 2.0 : pow(pow(q.x, 6.0) + pow(q.y, 6.0), 1.0 / 6.0);
    if (r > 1.0) discard;
    float band = 0.34 / size;              // the rim a fixed width on the ground, whatever the tile's size
    float rim = smoothstep(1.0 - band * 1.6, 1.0 - band, r) * (1.0 - smoothstep(1.0 - band * 0.25, 1.0, r));
    vec2 w = (UV - 0.5) * size * 3.0;     // hatching a fixed pitch too
    float hatch = step(0.5, fract(w.x + w.y)) * 0.35 + 0.25;
    float a = ring > 0.5 ? rim * (0.75 + 0.25 * sin(TIME * 3.0)) : max(rim, hatch * (1.0 - rim));
    ALBEDO = COLOR.rgb * (0.85 + 0.35 * rim);
    ALPHA = a * COLOR.a;
}";

    public void Initialize(ColonySim sim, WorldView world, Func<int> player)
    {
        _sim = sim;
        _world = world;
        _player = player;
        var mat = new ShaderMaterial { Shader = new Shader { Code = ShaderCode } };
        var quad = new PlaneMesh { Size = Vector2.One, Material = mat };
        _mesh = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true, Mesh = quad },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_mesh);
    }

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        int level = _world.ViewLevel, player = _player();
        if (_sim.Dowsings.Version == _drawnVersion && level == _drawnLevel && player == _drawnPlayer) return;
        _drawnVersion = _sim.Dowsings.Version;
        _drawnLevel = level;
        _drawnPlayer = player;
        Rebuild(level, player);
    }

    private readonly Dictionary<(int X, int Y, int Size, bool Hollow), (float Show, int Strength)> _tiles = new();
    private readonly List<(Transform3D At, Color Colour, bool Ring, float Size)> _out = new();

    private void Rebuild(int level, int player)
    {
        _tiles.Clear();
        _out.Clear();
        float top = level + 1; // the cut surface, where people stand
        foreach (var d in _sim.Dowsings.All)
        {
            if (d.Faction != player) continue;
            if (d.Stage != DowseStage.Read)
            {
                // Where the rods are going (or held out): a brass ring on the spot.
                var spot = SimSpace.TileCenter(d.Cell);
                _out.Add((new Transform3D(Basis.Identity.Scaled(new Vector3(1.6f, 1, 1.6f)), new Vector3(spot.X, d.Cell.Z + 0.06f, spot.Z)),
                    Spot with { A = d.Stage == DowseStage.Waiting ? 0.95f : 0.6f }, true, 1.6f));
                continue;
            }
            foreach (var h in d.Hazes)
            {
                // The block runs half its size either way of its middle; none above the cut, fading below it.
                int half = h.Size / 2, lo = h.Cell.Z - half, hi = h.Cell.Z + h.Size - 1 - half;
                if (lo > level + 1) continue;
                int below = level + 1 - hi;
                if (below > BelowCut) continue;
                float show = below <= 0 ? 1f : 1f - 0.8f * below / BelowCut;
                var key = (h.Cell.X, h.Cell.Y, (int)h.Size, h.Hollow);
                if (!_tiles.TryGetValue(key, out var had) || had.Show < show || had.Show == show && had.Strength < h.Strength)
                    _tiles[key] = (show, h.Strength);
            }
        }
        foreach (var (k, v) in _tiles)
        {
            float s = k.Size * 0.96f;
            float a = (0.35f + 0.5f * v.Strength / 255f) * v.Show / MathF.Sqrt(MathF.Max(1, k.Size / 3f)); // far, coarse tiles quieter
            // Lodes a hair over hollows, so where both lie the gold reads on top.
            var at = new Vector3(k.X + 0.5f, top + (k.Hollow ? 0.03f : 0.045f), k.Y + 0.5f);
            _out.Add((new Transform3D(Basis.Identity.Scaled(new Vector3(s, 1, s)), at), (k.Hollow ? Hollow : Ore) with { A = a }, false, s));
        }
        var mm = _mesh.Multimesh;
        mm.InstanceCount = _out.Count;
        for (int i = 0; i < _out.Count; i++)
        {
            mm.SetInstanceTransform(i, _out[i].At);
            mm.SetInstanceColor(i, _out[i].Colour);
            mm.SetInstanceCustomData(i, new Color(_out[i].Ring ? 1 : 0, _out[i].Size, 0));
        }
    }
}
