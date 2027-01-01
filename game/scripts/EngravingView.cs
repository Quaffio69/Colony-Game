using System;
using Colony.Core;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// Engravings (docs/design/culture.md, Engravings) drawn on the open faces of the stone they were cut into: a quad a face,
/// its design grown in the shader from the engraving's seed, folded eight ways (mirrored across both axes and the diagonals)
/// so every design is symmetric. A design is a frame and a centre boss with motifs between (rings, petals, a lattice,
/// spokes, waves), more of them and finer lines the better the engraver; a master's grooves are inlaid with gold. Each
/// race cuts its own way (by the cutting colony's look): homunculi-makers square and runic, the sky people round and
/// petalled, the Kaijin in waves and scallops. Grooves are dark with a lit lip, so the stone's own colour and light show
/// through. Faces above the view's cut are hidden; redrawn only when the engravings or the cut change.
/// </summary>
public partial class EngravingView : Node3D
{
    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private MultiMeshInstance3D _mesh = null!;
    private int _drawnVersion = -1, _drawnLevel = int.MinValue;

    private const string ShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_back;
varying vec4 cd;
float h(float i) { return fract(sin(dot(cd.rg * 97.0 + vec2(i, i * 1.7), vec2(12.9898, 78.233))) * 43758.5453); }
// Distance to the nearest groove of the design, in the folded eighth of the square (p.x >= p.y >= 0, 0..0.5).
float pat(vec2 uv, float q, float style) {
    vec2 p = abs(uv);
    if (p.y > p.x) p = p.yx;
    float r = length(p), th = atan(p.y, p.x); // th 0..pi/4
    float d = abs(p.x - 0.43);                 // the frame
    if (q >= 1.0) d = min(d, abs(p.x - 0.37));  // a double frame from a journeyman
    float boss = 0.05 + 0.05 * h(1.0);
    d = min(d, style < 0.5 ? abs(p.x + p.y - boss * 1.4) : abs(r - boss)); // the centre boss: a diamond or a ring
    float n = 1.0 + min(q, 3.0);               // motifs: one, and one more a quality step (four at most)
    for (int k = 0; k < 5; k++) {
        if (float(k) >= n) break;
        float pick = floor(h(float(k) * 3.1 + 2.0) * 5.0);
        // each race leans to its own motifs
        if (style < 0.5 && pick == 1.0) pick = 2.0; else if (style > 0.5 && style < 1.5 && pick == 2.0) pick = 1.0; else if (style > 1.5 && pick == 3.0) pick = 4.0;
        float a = 0.12 + 0.22 * h(float(k) + 7.0), m = 2.0 + floor(h(float(k) + 11.0) * (2.0 + q));
        float e;
        if (pick < 0.5) { float s = 4.0 + q * 2.0; e = abs(fract(r * s + h(float(k))) - 0.5) / s + step(0.36, r) + step(r, boss + 0.03); } // rings between boss and frame
        else if (pick < 1.5) e = abs(r - (a + 0.07 * cos(th * 8.0 * m))) ;                 // petals round the boss
        else if (pick < 2.5) { float s = 3.0 + floor(q + h(float(k) + 5.0) * 3.0); e = abs(fract((p.x + p.y) * s) - 0.5) / s + step(a + 0.12, p.x) + step(p.x, a - 0.04); } // a lattice band
        else if (pick < 3.5) e = abs(sin(th * 4.0 * m)) * r + step(0.36, r) + step(r, boss + 0.03); // spokes from the boss
        else { float wv = a + 0.025 * sin(th * 8.0 * m + 1.0); e = min(abs(r - wv), abs(r - wv - 0.045)); } // a band of waves
        d = min(d, e);
    }
    return d;
}
void vertex() { cd = INSTANCE_CUSTOM; }
void fragment() {
    float q = cd.b * 4.0, style = cd.a * 4.0;
    float w = 0.05 - q * 0.0055;                // a finer hand cuts finer lines (bold enough to read once the frame is pixelled)
    vec2 uv = UV - 0.5;
    float g = 1.0 - smoothstep(w * 0.45, w, pat(uv, q, style));
    float lit = (1.0 - smoothstep(w * 0.45, w, pat(uv + vec2(0.011, -0.011), q, style))) * (1.0 - g);
    ALBEDO = mix(vec3(0.92, 0.9, 0.84), COLOR.rgb, g);
    METALLIC = q > 3.5 ? g * 0.8 : 0.0;
    ROUGHNESS = q > 3.5 ? 0.35 : 0.9;
    ALPHA = g * COLOR.a + lit * 0.28;
}";

    private static readonly Color Groove = new(0.1f, 0.09f, 0.08f, 0.62f), Gold = new(0.95f, 0.74f, 0.25f, 0.95f);

    public void Initialize(ColonySim sim, WorldView world)
    {
        _sim = sim;
        _world = world;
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
        int level = _world.ViewLevel;
        if (_sim.Engravings.Version == _drawnVersion && level == _drawnLevel) return;
        _drawnVersion = _sim.Engravings.Version;
        _drawnLevel = level;
        Rebuild(level);
    }

    // The five faces a cut can show: east, west, north (+y), south, top; each the offset to its neighbour and the quad's turn.
    private static readonly (int Dx, int Dy, int Dz)[] Faces = [(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1)];
    private const float Lift = 0.004f; // off the face, against z-fighting

    private void Rebuild(int level)
    {
        var world = _sim.World;
        var cells = _sim.Engravings.Cells;
        int count = 0;
        var mm = _mesh.Multimesh;
        mm.InstanceCount = 0;
        // Count first (faces open and under the cut), then fill.
        for (int pass = 0; pass < 2; pass++)
        {
            int i = 0;
            foreach (var p in cells)
            {
                if (p.Z > level || !_sim.Engravings.TryGet(p, out var e)) continue;
                for (int f = 0; f < Faces.Length; f++)
                {
                    var (dx, dy, dz) = Faces[f];
                    var n = p.Offset(dx, dy, dz);
                    if (!world.InBounds(n) || TileInfo.IsSolid(world.Get(n))) continue;
                    if (f == 4 && n.Z > level + 1) continue;
                    if (pass == 1)
                    {
                        var c = SimSpace.TileCenter(p);
                        var normal = SimSpace.ToGodot(dx, dy, dz);
                        Basis b = f == 4 ? Basis.Identity
                            : new Basis(new Quaternion(Vector3.Up, normal)); // the plane's up turned to face out
                        mm.SetInstanceTransform(i, new Transform3D(b, c + normal * (0.5f + Lift)));
                        mm.SetInstanceColor(i, e.Quality >= 4 ? Gold : Groove);
                        int look = RaceLooks.OfFaction(_sim, e.Faction);
                        mm.SetInstanceCustomData(i, new Color((e.Design & 0xFFFF) / 65536f, ((e.Design >> 16) & 0x7FFF) / 32768f, e.Quality / 4f, look / 4f));
                    }
                    i++;
                }
            }
            if (pass == 0)
            {
                count = i;
                mm.InstanceCount = count;
                if (count == 0) return;
            }
        }
    }
}
