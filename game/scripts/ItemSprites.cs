using System.Collections.Generic;
using ColonyGame.UI;
using Godot;

namespace ColonyGame;

/// <summary>
/// Items on the ground as crisp 2D sprites over the 3D picture: each good's simple ASCII sprite (<see cref="TexArt.Simple"/>)
/// standing upright on its spot, blending into its detailed icon as the view zooms into ASCII (the same amount the world
/// turns to glyphs). The 3D picture is drawn small and scaled up; these are drawn at screen resolution from two mipmapped
/// atlases (<see cref="ItemAtlas"/>) in one MultiMesh, sorted far to near, and depth-tested per pixel against the
/// renderer's ids image (linear depth per art texel), so walls, roofs and hills in front still hide them. Hidden above
/// the view level, in the all-symbols far view, and once smaller than a few pixels.
/// </summary>
public partial class ItemSprites : CanvasLayer
{
    /// <summary>One sprite: its foot in Godot space, the good, its height in tiles, its level (the cut).</summary>
    public readonly record struct Slot(Vector3 Foot, ushort Type, float Size, int Z);

    public readonly List<Slot> Slots = new();
    public WorldView? World;
    /// <summary>The water, to tint sprites lying under it as the post pass tints the 3D picture (clear water only).</summary>
    public Colony.Core.Fluids.Water? Water;

    private const string Code = @"
shader_type canvas_item;
uniform sampler2D simple_tex : filter_linear_mipmap, repeat_disable;
uniform sampler2D detail_tex : filter_linear_mipmap, repeat_disable;
uniform sampler2D ids_tex : filter_nearest, repeat_disable;
uniform vec2 grid = vec2(16.0, 10.0);
uniform float detail = 0.0;
uniform float use_depth = 0.0;
uniform vec2 low_res = vec2(320.0, 180.0);
uniform vec2 screen_size = vec2(1280.0, 720.0);
uniform float pps = 4.0;
uniform vec2 sub = vec2(0.0);
// Under clear water (custom data w: > 0 the depth under a surface seen from above, < 0 the depth under the cut seen
// through the slice, 0 dry), tinted as post_color.gdshader tints the picture: these sprites draw over the finished
// image, so the post pass never sees them. water_col: the water as lit now (sRGB); water_on false without clear water.
uniform bool water_on = false;
uniform vec3 water_col = vec3(0.3, 0.6, 0.72);
uniform vec3 water_deep = vec3(0.25, 0.39, 0.51);
uniform float water_see = 20.0;
uniform float water_clear = 10.0;
varying flat vec4 data;
void vertex() { data = INSTANCE_CUSTOM; }
// Shrunk, a glyph's thin strokes average out with the clear round them and fade: give them back their weight by how
// many texels fall in a pixel, and their colour (mips mix in the clear's black). Under the glyphs, a body: the same art
// blurred (a coarser mip), darkened and tinted by its colour, filling the gaps between characters so the sprite is
// solid instead of the ground showing through it (like a character's cell background in a terminal).
vec4 Weighted(sampler2D tex, vec2 uv) {
	vec2 tsz = vec2(textureSize(tex, 0));
	float tpp = max(length(dFdx(uv * tsz)), length(dFdy(uv * tsz)));
	vec4 s = texture(tex, uv);
	s.rgb = min(s.rgb / max(s.a, 0.004), vec3(1.0));
	s.a = min(1.0, s.a * clamp(tpp * 0.8, 1.0, 3.5));
	vec4 b = textureLod(tex, uv, max(log2(max(tpp, 1.0)), 0.0) + 2.5);
	vec3 body = min(b.rgb / max(b.a, 0.004), vec3(1.0)) * 0.38;
	float ba = smoothstep(0.03, 0.16, b.a) * 0.94;
	return vec4(mix(body, s.rgb, s.a), max(s.a, ba));
}
// The sprite at a point of its cell: simple, detailed or between (the zoom's ASCII amount).
vec4 At(vec2 cell, vec2 local) {
	vec2 uv = (cell + clamp(local, 0.002, 0.998)) / grid;
	if (detail <= 0.0) return Weighted(simple_tex, uv);
	if (detail >= 1.0) return Weighted(detail_tex, uv);
	return mix(Weighted(simple_tex, uv), Weighted(detail_tex, uv), detail);
}
void fragment() {
	vec2 cell = vec2(mod(data.x, grid.x), floor(data.x / grid.x));
	vec4 c = At(cell, UV);
	// a dark rim a screen pixel round the glyphs, so they read on grass, stone and stockpile plates alike
	vec2 o = fwidth(UV) * 1.1;
	float rim = 0.0;
	for (int i = 0; i < 8; i++) {
		float a = float(i) * 0.7853982;
		rim = max(rim, At(cell, UV + vec2(cos(a), sin(a)) * o).a);
	}
	c = vec4(mix(vec3(0.04, 0.035, 0.05), c.rgb, c.a), max(c.a, rim * 0.6));
	if (water_on && data.w != 0.0) {
		float lum = dot(c.rgb, vec3(0.299, 0.587, 0.114));
		vec3 body = water_col * (0.8 + 0.5 * lum);
		if (data.w > 0.0) {
			// Under a surface: mostly the water's blue, the sprite's shape kept as brightness.
			float k = clamp(data.w / water_see, 0.0, 1.0);
			c.rgb = mix(c.rgb, water_col * (0.86 + 0.42 * lum), 0.72 + 0.24 * k);
		} else {
			// Through the slice: its own colours near the cut, blue shades deeper, then the deepest blue and the dark.
			float d = -data.w;
			float blue = pow(clamp((d - 1.0) / (water_clear * 2.2), 0.0, 1.0), 1.3);
			c.rgb = mix(c.rgb, body, blue);
			c.rgb = mix(c.rgb, mix(water_deep, body, 0.2), smoothstep(water_clear * 1.4, water_clear * 2.8, d));
			c.rgb = mix(c.rgb, water_deep * 0.45, smoothstep(water_clear * 2.6, water_clear * 4.0, d));
		}
	}
	if (use_depth > 0.5) {
		// the art texel under this pixel (the present pass's mapping); its scene depth hides what stands behind it
		vec2 t = low_res * 0.5 + (SCREEN_UV * screen_size - screen_size * 0.5) / pps + sub;
		float d = texelFetch(ids_tex, clamp(ivec2(floor(t)), ivec2(0), ivec2(low_res) - 1), 0).g;
		if (d > 0.0 && data.y - data.z > d) discard;
	}
	COLOR = c * COLOR;
}";

    private MultiMeshInstance2D _mmi = null!;
    private ShaderMaterial _mat = null!;
    private float[] _buf = [];
    private (float Depth, float X, float Y, float Size, float Type, float Wet)[] _vis = [];
    private bool _texturesSet;

    public ItemSprites() => Layer = -99; // just over the 3D picture (-100), under name tags (1) and the UI

    public override void _Ready()
    {
        _mat = new ShaderMaterial { Shader = new Shader { Code = Code } };
        var mesh = new ArrayMesh();
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new Vector2[] { new(-0.5f, -0.5f), new(0.5f, -0.5f), new(0.5f, 0.5f), new(-0.5f, 0.5f) };
        arrays[(int)Mesh.ArrayType.TexUV] = new Vector2[] { new(0, 0), new(1, 0), new(1, 1), new(0, 1) };
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        _mmi = new MultiMeshInstance2D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform2D, UseCustomData = true, UseColors = false, Mesh = mesh },
            Material = _mat,
        };
        AddChild(_mmi);
    }

    /// <summary>The slots changed (ItemView rebuilt them).</summary>
    public void Changed() { }

    public override void _ExitTree()
    {
        if (DwarfRender.DwarfRenderer.Instance is { } r) r.KeepIds = false;
    }

    public override void _Process(double delta)
    {
        var mm = _mmi.Multimesh;
        var r = DwarfRender.DwarfRenderer.Instance;
        if (r != null) r.KeepIds = Slots.Count > 0;
        var cam = GetViewport().GetCamera3D();
        if (Slots.Count == 0 || cam == null || r?.FarViewIsText == true || !Visible)
        {
            mm.VisibleInstanceCount = 0;
            return;
        }
        if (!ItemAtlas.Ready)
        {
            ItemAtlas.Build(this);
            mm.VisibleInstanceCount = 0;
            return;
        }
        if (!_texturesSet)
        {
            _mat.SetShaderParameter("simple_tex", ItemAtlas.Simple);
            _mat.SetShaderParameter("detail_tex", ItemAtlas.Detail);
            _mat.SetShaderParameter("grid", new Vector2(ItemAtlas.Cols, ItemAtlas.Rows));
            _texturesSet = true;
        }

        var screen = GetViewport().GetVisibleRect().Size;
        float W = screen.X, H = screen.Y;
        var view = cam.GlobalTransform.AffineInverse();
        var proj = cam.GetCameraProjection();
        int level = World?.ViewLevel ?? int.MaxValue;
        bool clear = Water != null && r != null && r.WaterLit.X >= 0f;
        if (_vis.Length < Slots.Count) _vis = new (float, float, float, float, float, float)[Slots.Count];
        int n = 0;
        foreach (var s in Slots)
        {
            if (s.Z > level) continue;
            // the sprite stands on its foot: centred between the foot and its top as the camera sees them (in the map view,
            // looking straight down, both land on the foot)
            var v0 = view * s.Foot;
            var v1 = view * (s.Foot + new Vector3(0, s.Size * 0.62f, 0));
            var c0 = proj * new Vector4(v0.X, v0.Y, v0.Z, 1);
            var c1 = proj * new Vector4(v1.X, v1.Y, v1.Z, 1);
            if (c0.W <= 0.01f || c1.W <= 0.01f) continue;
            float x0 = c0.X / c0.W, y0 = c0.Y / c0.W, x1 = c1.X / c1.W, y1 = c1.Y / c1.W;
            float px = ((x0 + x1) * 0.25f + 0.5f) * W, py = (0.5f - (y0 + y1) * 0.25f) * H;
            float size = s.Size * proj.Y.Y * 0.5f * H / c0.W;
            if (size < 3f || px < -size || px > W + size || py < -size || py > H + size) continue;
            _vis[n++] = (-(v0.Z + v1.Z) * 0.5f, px, py, size, s.Type, clear ? UnderWater(s.Foot, level + 1) : 0f);
        }
        System.Array.Sort(_vis, 0, n, FarFirst.Instance);

        if (mm.InstanceCount < n)
        {
            mm.InstanceCount = System.Math.Max(64, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)n));
            _buf = new float[mm.InstanceCount * 12];
        }
        // 2D transform rows (x.x, y.x, 0, origin.x, x.y, y.y, 0, origin.y), then custom data: atlas cell, depth, depth bias
        for (int i = 0; i < n; i++)
        {
            var (depth, x, y, size, type, wet) = _vis[i];
            int o = i * 12;
            _buf[o] = size; _buf[o + 1] = 0; _buf[o + 2] = 0; _buf[o + 3] = x;
            _buf[o + 4] = 0; _buf[o + 5] = size; _buf[o + 6] = 0; _buf[o + 7] = y;
            _buf[o + 8] = type; _buf[o + 9] = depth; _buf[o + 10] = 0.75f; _buf[o + 11] = wet;
        }
        mm.Buffer = _buf;
        mm.VisibleInstanceCount = n;

        _mat.SetShaderParameter("detail", r != null && r.Zoom > 1f ? r.AsciiAmount : 0f);
        _mat.SetShaderParameter("use_depth", r != null ? 1f : 0f);
        if (r != null)
        {
            _mat.SetShaderParameter("ids_tex", r.IdsTexture);
            _mat.SetShaderParameter("low_res", (Vector2)r.ArtSize);
            _mat.SetShaderParameter("screen_size", screen);
            _mat.SetShaderParameter("pps", r.PixelScreen);
            _mat.SetShaderParameter("sub", r.SubTexel);
            _mat.SetShaderParameter("water_on", clear);
            if (clear) _mat.SetShaderParameter("water_col", new Color(r.WaterLit.X, r.WaterLit.Y, r.WaterLit.Z).LinearToSrgb());
        }
    }

    /// <summary>
    /// How deep a sprite's foot lies under water, as the post pass reads it (WaterView's column map): the top of the
    /// stack of flooded spaces it is in. &gt; 0: under a surface seen from above; &lt; 0: under the cut, seen through
    /// the slice (the water reaches the cut); 0: dry. A few span reads per visible sprite.
    /// </summary>
    private float UnderWater(Vector3 foot, int cut)
    {
        var w = Water!;
        int x = (int)System.MathF.Floor(foot.X), y = (int)System.MathF.Floor(foot.Z);
        float fy = foot.Y + 0.05f;
        int n = w.SpanCount(x, y);
        for (int k = 0; k < n; k++)
        {
            var (floor, ceil, surface) = w.Span(x, y, k);
            if (fy < floor || fy >= ceil) continue;
            if (surface is not { } top || top <= fy) return 0f;
            // Flooded spaces stacked above (a drowned hall under the sea) carry the water on up, as far as the cut.
            for (int j = k + 1; j < n; j++)
            {
                var (f2, _, s2) = w.Span(x, y, j);
                if (f2 > cut || s2 is not { } t2 || t2 <= f2 + 0.02f) break;
                top = t2;
            }
            if (top >= cut - 0.3f) return fy < cut ? -System.MathF.Max(cut - fy, 0.01f) : 0f;
            return top - fy > 0.03f ? top - fy : 0f;
        }
        return 0f;
    }

    private sealed class FarFirst : IComparer<(float Depth, float X, float Y, float Size, float Type, float Wet)>
    {
        public static readonly FarFirst Instance = new();
        public int Compare((float Depth, float X, float Y, float Size, float Type, float Wet) a, (float Depth, float X, float Y, float Size, float Type, float Wet) b) => b.Depth.CompareTo(a.Depth);
    }
}
