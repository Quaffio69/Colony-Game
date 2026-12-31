using System;
using Colony.Core;
using Colony.Core.Orders;
using Godot;

namespace ColonyGame;

/// <summary>
/// The hazes the colony's dowsing readings left (docs/design/world.md, Dowsing): soft glowing clouds seen through the rock,
/// yellow for lodes, blue for hollows nobody has seen, each the size of the block it stands for (a hazy reading's are big
/// and loose). Those far above the view level are left out. A spot a dowser is going to (or standing
/// at) glows brass.
/// </summary>
public partial class HazeView : Node3D
{
    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private Func<int> _player = () => 0;
    private MultiMeshInstance3D _mesh = null!;
    private int _drawnVersion = -1, _drawnLevel = int.MinValue, _drawnPlayer = -1;

    /// <summary>Hazes this far over the view level still show (a reading feels up as well as down); higher ones would hang
    /// in front of everything when the view is cut far below them.</summary>
    private const int AboveCut = 20;

    private static readonly Color Ore = new(1f, 0.78f, 0.22f), Hollow = new(0.3f, 0.62f, 1f), Spot = new(1f, 0.9f, 0.55f);

    private const string ShaderCode = @"
shader_type spatial;
render_mode unshaded, blend_add, depth_test_disabled, cull_back, shadows_disabled, depth_draw_never;
varying float phase;
void vertex() {
    phase = MODEL_MATRIX[3].x * 0.37 + MODEL_MATRIX[3].z * 0.53;
}
void fragment() {
    float facing = clamp(abs(dot(NORMAL, VIEW)), 0.0, 1.0);
    float soft = facing * facing * facing;
    float breathe = 0.82 + 0.18 * sin(TIME * 1.6 + phase);
    ALBEDO = COLOR.rgb;
    ALPHA = soft * COLOR.a * breathe;
}";

    public void Initialize(ColonySim sim, WorldView world, Func<int> player)
    {
        _sim = sim;
        _world = world;
        _player = player;
        var mat = new ShaderMaterial { Shader = new Shader { Code = ShaderCode } };
        var sphere = new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 16, Rings = 8, Material = mat };
        _mesh = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = sphere },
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

    private void Rebuild(int level, int player)
    {
        int count = 0;
        foreach (var d in _sim.Dowsings.All)
        {
            if (d.Faction != player) continue;
            if (d.Stage != DowseStage.Read) { count++; continue; }
            foreach (var h in d.Hazes)
                if (h.Cell.Z <= level + AboveCut) count++;
        }
        var mm = _mesh.Multimesh;
        mm.InstanceCount = count;
        int i = 0;
        foreach (var d in _sim.Dowsings.All)
        {
            if (d.Faction != player) continue;
            if (d.Stage != DowseStage.Read)
            {
                // Where the rods are going (or held out): a small brass glow on the spot.
                mm.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(new Vector3(0.7f, 1.4f, 0.7f)), SimSpace.TileCenter(d.Cell)));
                mm.SetInstanceColor(i++, Spot with { A = d.Stage == DowseStage.Waiting ? 0.9f : 0.5f });
                continue;
            }
            foreach (var h in d.Hazes)
            {
                if (h.Cell.Z > level + AboveCut) continue;
                // A haze stands for a block of its size: a cloud a little larger than it, so neighbours run together.
                float s = h.Size * 1.25f;
                var at = SimSpace.TileCenter(h.Cell); // (the block's middle)
                mm.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(new Vector3(s, s, s)), at));
                float a = (0.18f + 0.5f * h.Strength / 255f) / MathF.Sqrt(h.Size); // big hazes fainter, so a loose reading doesn't blaze
                mm.SetInstanceColor(i++, (h.Hollow ? Hollow : Ore) with { A = a });
            }
        }
    }
}
