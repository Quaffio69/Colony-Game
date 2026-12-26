using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace ColonyGame;

/// <summary>
/// One rigid part of a figure (a colonist's body, an arm, a sword) baked as a sprite seen from every side: an
/// octahedral impostor. See <see cref="PartSprites"/>.
/// </summary>
public sealed class PartSprite
{
    public readonly string Key;
    /// <summary>The part's bounding box centre (its own space) and the side of a cell in world units (the box's
    /// diagonal, so the part fits whichever way it is seen).</summary>
    public readonly Vector3 Center;
    public readonly float Extent;
    public readonly int Cell;
    public Texture2D? Colour { get; internal set; }
    public Texture2D? Data { get; internal set; }
    public bool Ready => Colour != null && Data != null;
    private readonly ShaderMaterial?[] _materials = new ShaderMaterial?[2];

    internal PartSprite(string key, Vector3 center, float extent, int cell) => (Key, Center, Extent, Cell) = (key, center, extent, cell);

    /// <summary>The material that draws the part's quads (one per look; null until baked).</summary>
    public ShaderMaterial? Material(bool styled, int glyphGroup)
    {
        if (!Ready) return null;
        int k = styled ? 1 : 0;
        if (_materials[k] is { } m) return m;
        m = new ShaderMaterial { Shader = PartSprites.Shader(styled) };
        m.SetShaderParameter("colour_tex", Colour);
        m.SetShaderParameter("data_tex", Data);
        m.SetShaderParameter("center", Center);
        m.SetShaderParameter("extent", Extent);
        m.SetShaderParameter("object_id", (float)glyphGroup);
        if (styled) GameLooks.Styled(m);
        return _materials[k] = m;
    }
}

/// <summary>
/// Rigid parts as sprites seen from every side (octahedral impostors), so a figure animated part by part (arms that
/// swing, a body that leans and squashes, a sword raised) keeps all its motion as sprites, and any piece of gear is
/// just one more part: a new weapon or armour model bakes the first time it is drawn, whatever else is worn with it.
/// <para>
/// Each part is baked into two atlases of <see cref="N"/> x <see cref="N"/> cells, a cell per direction the part may be
/// seen from (the whole sphere, octahedral layout round the part's +Y): colour (albedo, tinted surfaces white; alpha
/// its coverage) and data (view-space normal in RG, a mask in B as the folk's: 0.1 fixed, 0.6 tinted, +0.3 glowing, 0.2 skin; A
/// the depth toward the camera, 0.5 the box centre, over one <see cref="PartSprite.Extent"/>). Each cell is drawn
/// looking along its direction with the part's +Y up the cell (its +X where +Y points at the camera). Baked from three
/// orthographic renders of one grid of posed copies (for an ortho view, turning the part is moving the camera), cached
/// in <c>user://cache/part_*</c> by a hash of the model and the layout; a queue bakes one part at a time.
/// </para>
/// At runtime a part is one quad per instance (<see cref="Shader"/>): from the camera's direction in the part's own
/// frame it picks the nearest cell, faces the camera, turns on screen to keep the cell's up along the part's own, scales
/// by the instance's stretch, lights by the baked normals and writes each pixel's depth from the baked depth, so the
/// parts of one figure cross in front of and behind each other as the models did.
/// </summary>
public static class PartSprites
{
    public const int N = 12;
    /// <summary>Atlas pixels per world unit (a colonist ~0.9 tall is ~65 px): about the art's density where the view starts
    /// turning to ASCII (more costs video memory fast: every part is N x N cells of its diagonal squared).</summary>
    public const float Density = 72f;
    private const int LayoutVersion = 1;
    private const string CacheDir = "user://cache";
    private const float CamDistance = 8f;

    private static readonly Dictionary<string, PartSprite> Parts = new();
    private static readonly Queue<(PartSprite Part, List<(Godot.Collections.Array Arrays, Material? Mat)> Surfaces, string Colour, string Data)> Queue = new();
    private static bool _baking;
    private static readonly bool Off = DisplayServer.GetName() == "headless" || System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--part-models") >= 0;

    /// <summary>
    /// The sprite of a part built by <paramref name="build"/> (its surfaces and materials; <paramref name="over"/> stands
    /// for surfaces with none, as a layer's material override does). Loaded from the cache or queued to bake; null when
    /// sprites are off (headless, <c>--part-models</c>). Keyed by name and model, so a changed model bakes afresh.
    /// </summary>
    public static PartSprite? Get(string name, System.Func<Mesh> build, Material? over, Node host)
    {
        if (Off) return null;
        var surfaces = new List<(Godot.Collections.Array, Material?)>();
        var mesh = build();
        for (int s = 0; s < mesh.GetSurfaceCount(); s++) surfaces.Add((mesh.SurfaceGetArrays(s), mesh.SurfaceGetMaterial(s) ?? over));
        return Get(name, surfaces, host);
    }

    /// <summary>The sprite of a part made of several meshes in one frame (a body and the fixed parts drawn with it).</summary>
    public static PartSprite? Get(string name, IEnumerable<(Mesh Mesh, Material? Over)> meshes, Node host)
    {
        if (Off) return null;
        var surfaces = new List<(Godot.Collections.Array, Material?)>();
        foreach (var (mesh, over) in meshes)
            for (int s = 0; s < mesh.GetSurfaceCount(); s++) surfaces.Add((mesh.SurfaceGetArrays(s), mesh.SurfaceGetMaterial(s) ?? over));
        return Get(name, surfaces, host);
    }

    private static PartSprite? Get(string name, List<(Godot.Collections.Array Arrays, Material? Mat)> surfaces, Node host)
    {
        ulong hash = Hash(surfaces, out var box);
        string key = $"part_{name}_{hash:x16}";
        if (Parts.TryGetValue(key, out var part)) return part;
        float extent = Mathf.Max(0.05f, box.Size.Length() * 1.02f);
        int cell = System.Math.Clamp((int)Mathf.Ceil(extent * Density), 16, 160);
        part = new PartSprite(key, box.GetCenter(), extent, cell);
        Parts[key] = part;
        string colourPath = $"{CacheDir}/{key}.png", dataPath = $"{CacheDir}/{key}_d.png";
        if (FileAccess.FileExists(colourPath) && FileAccess.FileExists(dataPath)
            && Image.LoadFromFile(colourPath) is { } c && Image.LoadFromFile(dataPath) is { } d && c.GetWidth() == N * cell && d.GetWidth() == N * cell)
        {
            part.Colour = Upload(c);
            part.Data = Upload(d);
            return part;
        }
        Queue.Enqueue((part, surfaces, colourPath, dataPath));
        if (!_baking) _ = BakeQueue(host);
        return part;
    }

    private static Texture2D Upload(Image img)
    {
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    private static async Task BakeQueue(Node host)
    {
        _baking = true;
        try
        {
            while (Queue.Count > 0 && GodotObject.IsInstanceValid(host) && host.IsInsideTree())
            {
                var (part, surfaces, colourPath, dataPath) = Queue.Dequeue();
                var stages = new SubViewport[3];
                for (int mode = 0; mode < 3; mode++) stages[mode] = Stage(host, part, surfaces, mode);
                for (int i = 0; i < 3; i++) await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                var images = new Image?[3];
                for (int mode = 0; mode < 3; mode++)
                {
                    images[mode] = stages[mode].GetTexture().GetImage();
                    stages[mode].QueueFree();
                }
                if (images[0] is not { } colour || images[1] is not { } data || images[2] is not { } depth || colour.IsEmpty()) continue;
                colour.Convert(Image.Format.Rgba8);
                data.Convert(Image.Format.Rgba8);
                depth.Convert(Image.Format.Rgba8);
                // The depth goes in the data's alpha (nothing where the part isn't).
                byte[] c = colour.GetData(), d = data.GetData(), z = depth.GetData();
                for (int i = 0; i < c.Length; i += 4) d[i + 3] = c[i + 3] < 128 ? (byte)0 : z[i];
                data = Image.CreateFromData(colour.GetWidth(), colour.GetHeight(), false, Image.Format.Rgba8, d);
                DirAccess.MakeDirRecursiveAbsolute(CacheDir);
                string prefix = part.Key[..part.Key.LastIndexOf('_')] + "_";
                foreach (var f in DirAccess.GetFilesAt(CacheDir)) // an earlier model of this part goes
                    if (f.StartsWith(prefix) && !f.StartsWith(part.Key)) DirAccess.RemoveAbsolute($"{CacheDir}/{f}");
                colour.SavePng(colourPath);
                data.SavePng(dataPath);
                part.Colour = Upload(colour);
                part.Data = Upload(data);
            }
        }
        finally { _baking = false; }
    }

    // ---- The view directions (octahedral, round +Y) ----------------------------------------------------------------

    /// <summary>The direction a cell's centre stands for: (u, v) in [0, 1] over the atlas.</summary>
    public static Vector3 Decode(Vector2 uv)
    {
        var f = uv * 2 - Vector2.One;
        float y = 1 - Mathf.Abs(f.X) - Mathf.Abs(f.Y);
        if (y < 0) f = new Vector2((1 - Mathf.Abs(f.Y)) * (f.X >= 0 ? 1 : -1), (1 - Mathf.Abs(f.X)) * (f.Y >= 0 ? 1 : -1));
        return new Vector3(f.X, y, f.Y).Normalized();
    }

    /// <summary>The cell's up: the part's +Y square to the line of sight (its +X looking straight down or up it).</summary>
    public static Vector3 CanonUp(Vector3 d)
    {
        var a = Mathf.Abs(d.Y) < 0.999f ? Vector3.Up : Vector3.Right;
        return (a - a.Dot(d) * d).Normalized();
    }

    // ---- Baking ----------------------------------------------------------------------------------------------------

    /// <summary>One render of the grid: mode 0 colour, 1 normals and mask, 2 depth.</summary>
    private static SubViewport Stage(Node host, PartSprite part, List<(Godot.Collections.Array Arrays, Material? Mat)> surfaces, int mode)
    {
        float e = part.Extent, w = N * e;
        var vp = new SubViewport
        {
            Size = new Vector2I(N * part.Cell, N * part.Cell), TransparentBg = true, OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once, RenderTargetClearMode = SubViewport.ClearMode.Always,
            Msaa3D = Viewport.Msaa.Disabled, ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled, GuiDisableInput = true,
        };
        vp.AddChild(new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal, Size = w, Near = 0.05f, Far = CamDistance * 2 + e,
            Position = new Vector3(w / 2, -w / 2, CamDistance), Current = true,
        });
        var mesh = new ArrayMesh();
        foreach (var (arrays, mat) in surfaces)
        {
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, BakeMaterial(mat, e));
        }
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh, InstanceCount = N * N };
        for (int row = 0; row < N; row++)
            for (int col = 0; col < N; col++)
            {
                var d = Decode(new Vector2((col + 0.5f) / N, (row + 0.5f) / N));
                var up = CanonUp(d);
                var right = up.Cross(d);
                var q = new Basis(right, up, d).Transposed(); // part space to the cell's (right, up, toward the camera)
                var at = new Vector3((col + 0.5f) * e, -(row + 0.5f) * e, 0);
                int i = row * N + col;
                mm.SetInstanceTransform(i, new Transform3D(q, at) * new Transform3D(Basis.Identity, -part.Center));
                mm.SetInstanceCustomData(i, new Color(mode, 0, 0, 0));
            }
        vp.AddChild(new MultiMeshInstance3D { Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        host.AddChild(vp);
        return vp;
    }

    /// <summary>A material that stands for skin: drawn in each instance's skin colour (its custom data), so one baked part
    /// serves every face (<see cref="Colony.Core.Agents.Faces"/>).</summary>
    public static StandardMaterial3D Skin(Color fallback, float roughness = 0.8f)
    {
        var m = new StandardMaterial3D { AlbedoColor = fallback, Roughness = roughness };
        m.SetMeta("skin", true);
        return m;
    }

    private static bool IsSkin(Material? mat) => mat != null && mat.HasMeta("skin");

    /// <summary>What a surface bakes as: tinted (the instance's colour: a material that takes vertex colour as albedo),
    /// skin (the instance's skin colour: <see cref="Skin"/>), else its albedo; glowing when it emits.</summary>
    private static ShaderMaterial BakeMaterial(Material? mat, float extent)
    {
        bool skin = IsSkin(mat);
        bool tinted = !skin && (mat is not BaseMaterial3D b || b.VertexColorUseAsAlbedo);
        var albedo = mat is BaseMaterial3D s ? s.AlbedoColor : Colors.White;
        bool glow = mat is BaseMaterial3D g && g.EmissionEnabled;
        var m = new ShaderMaterial { Shader = BakeShader };
        m.SetShaderParameter("tinted", tinted);
        m.SetShaderParameter("skin", skin);
        m.SetShaderParameter("albedo", albedo);
        m.SetShaderParameter("glow", glow);
        m.SetShaderParameter("extent", extent);
        return m;
    }

    private static Shader? _bake;
    private static Shader BakeShader => _bake ??= new Shader { Code = BakeCode };

    private static readonly string BakeCode = @"
shader_type spatial;
render_mode unshaded, cull_back;
uniform bool tinted = true;
uniform bool skin = false;
uniform vec3 albedo : source_color = vec3(1.0);
uniform bool glow = false;
uniform float extent = 1.0;
varying flat float v_mode;
vec3 to_linear(vec3 c) { return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c)); }
void vertex() { v_mode = INSTANCE_CUSTOM.x; }
void fragment() {
    if (v_mode < 0.5) {
        ALBEDO = tinted || skin ? vec3(1.0) : albedo;
    } else if (v_mode < 1.5) {
        vec3 n = normalize(NORMAL);
        float mask = skin ? 0.2 : (tinted ? 0.6 : 0.1) + (glow ? 0.3 : 0.0);
        ALBEDO = to_linear(vec3(n.x * 0.5 + 0.5, n.y * 0.5 + 0.5, mask));
    } else {
        float z = VERTEX.z + " + $"{CamDistance:0.0}" + @"; // toward the camera from the cell's centre plane
        ALBEDO = to_linear(vec3(clamp(0.5 + z / extent, 0.004, 1.0)));
    }
}";

    /// <summary>A hash of the surfaces (vertices, normals, looks) and the layout, and their bounding box.</summary>
    private static ulong Hash(List<(Godot.Collections.Array Arrays, Material? Mat)> surfaces, out Aabb box)
    {
        ulong h = 14695981039346656037UL;
        void Mix(uint v) { h ^= v; h *= 1099511628211UL; }
        void MixF(float f) => Mix(System.BitConverter.SingleToUInt32Bits(f));
        Mix(LayoutVersion); Mix(N); MixF(Density);
        foreach (char ch in BakeCode) Mix(ch);
        box = default;
        bool first = true;
        foreach (var (arrays, mat) in surfaces)
        {
            foreach (var v in arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array())
            {
                MixF(v.X); MixF(v.Y); MixF(v.Z);
                if (first) { box = new Aabb(v, Vector3.Zero); first = false; }
                else box = box.Expand(v);
            }
            foreach (var n in arrays[(int)Mesh.ArrayType.Normal].AsVector3Array()) { MixF(n.X); MixF(n.Y); MixF(n.Z); }
            Mix(mat is BaseMaterial3D { VertexColorUseAsAlbedo: false } ? 1u : 0u);
            if (IsSkin(mat)) Mix(0x5c1au);
            if (mat is BaseMaterial3D b) { MixF(b.AlbedoColor.R); MixF(b.AlbedoColor.G); MixF(b.AlbedoColor.B); Mix(b.EmissionEnabled ? 1u : 0u); }
        }
        return h;
    }

    // ---- Drawing ---------------------------------------------------------------------------------------------------

    private static readonly Shader?[] Shaders = new Shader?[2];
    private static Mesh? _quad;

    /// <summary>The quad every part is drawn with (a unit square; the shader places it).</summary>
    public static Mesh Quad => _quad ??= new QuadMesh { Size = Vector2.One };

    public static Shader Shader(bool styled) => Shaders[styled ? 1 : 0] ??= new Shader { Code = Code(styled) };

    private static string Code(bool styled) => $@"
shader_type spatial;
render_mode cull_disabled;
{(styled ? "#include \"res://addons/dwarf_render/shaders/dr_toon.gdshaderinc\"" : "")}
#include ""res://shaders/reveal.gdshaderinc""
uniform sampler2D colour_tex : source_color, filter_nearest_mipmap, repeat_disable;
uniform sampler2D data_tex : filter_nearest_mipmap, repeat_disable;
uniform vec3 center;
uniform float extent = 1.0;
uniform float object_id = 6.0;
const float N = {N}.0;
varying flat vec2 v_cell;
varying vec3 v_tint;
varying vec4 v_skin;
varying vec3 v_r;
varying vec3 v_u;
varying vec3 v_t;
varying float v_size;
varying float v_reveal;

vec3 oct_decode(vec2 uv) {{
    vec2 f = uv * 2.0 - 1.0;
    float y = 1.0 - abs(f.x) - abs(f.y);
    if (y < 0.0) f = (1.0 - abs(f.yx)) * vec2(f.x >= 0.0 ? 1.0 : -1.0, f.y >= 0.0 ? 1.0 : -1.0);
    return normalize(vec3(f.x, y, f.y));
}}
vec2 oct_encode(vec3 d) {{
    d /= abs(d.x) + abs(d.y) + abs(d.z);
    vec2 p = d.xz;
    if (d.y < 0.0) p = (1.0 - abs(p.yx)) * vec2(p.x >= 0.0 ? 1.0 : -1.0, p.y >= 0.0 ? 1.0 : -1.0);
    return p * 0.5 + 0.5;
}}
vec3 canon_up(vec3 d) {{
    vec3 a = abs(d.y) < 0.999 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
    return normalize(a - dot(a, d) * d);
}}

void vertex() {{
    mat3 b = mat3(MODEL_MATRIX);
    mat3 rot = mat3(normalize(b[0]), normalize(b[1]), normalize(b[2]));
    vec3 o = (MODEL_MATRIX * vec4(center, 1.0)).xyz;
    bool ortho = PROJECTION_MATRIX[3][3] == 1.0;
    vec3 t = ortho ? normalize(INV_VIEW_MATRIX[2].xyz) : normalize(CAMERA_POSITION_WORLD - o);
    // The nearest baked direction in the part's own frame, and that cell's up and right.
    vec2 cell = clamp(floor(oct_encode(normalize(transpose(rot) * t)) * N), 0.0, N - 1.0);
    vec3 dc = oct_decode((cell + 0.5) / N);
    vec3 uc = canon_up(dc), rc = cross(uc, dc);
    vec3 uw = rot * uc;
    vec3 up = normalize(uw - dot(uw, t) * t);
    vec3 right = cross(up, t);
    float su = length(b * uc), sr = length(b * rc);
    vec3 world = o + (right * (UV.x - 0.5) * sr + up * (0.5 - UV.y) * su) * extent;
    float lift;
    v_reveal = reveal_amount(MODEL_MATRIX[3].xyz, lift);
    world.y += lift;
    VERTEX = (inverse(MODEL_MATRIX) * vec4(world, 1.0)).xyz;
    v_cell = cell;
    v_tint = mix(COLOR.rgb / 12.92, pow((COLOR.rgb + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), COLOR.rgb)); // the instance colour is sRGB, as the models read it
    v_skin = vec4(mix(INSTANCE_CUSTOM.rgb / 12.92, pow((INSTANCE_CUSTOM.rgb + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), INSTANCE_CUSTOM.rgb)), INSTANCE_CUSTOM.a); // the skin colour (sRGB), if the layer gives one
    v_r = right; v_u = up; v_t = t;
    v_size = (su + sr) * 0.5;
}}

void fragment() {{
    if (reveal_gone(v_reveal, FRAGCOORD.xy)) discard;
    vec2 uv = (v_cell + clamp(UV, vec2(0.002), vec2(0.998))) / N;
    vec4 c = texture(colour_tex, uv);
    if (c.a < 0.5) discard;
    vec4 d = texture(data_tex, uv);
    bool tinted = d.b > 0.5;
    bool glow = (d.b > 0.25 && d.b < 0.5) || d.b > 0.75;
    bool skin = d.b > 0.15 && d.b < 0.25;
    vec3 col = tinted ? c.rgb * v_tint : skin ? c.rgb * (v_skin.a > 0.5 ? v_skin.rgb : vec3(0.75, 0.45, 0.3)) : c.rgb;
    ALBEDO = col;
    vec2 nxy = d.rg * 2.0 - 1.0;
    vec3 nc = vec3(nxy, sqrt(max(0.0, 1.0 - dot(nxy, nxy))));
    NORMAL = normalize((VIEW_MATRIX * vec4(v_r * nc.x + v_u * nc.y + v_t * nc.z, 0.0)).xyz);
    if (glow) {{ EMISSION = col * 2.0; }}
    // The baked depth: this pixel of the part stands that far toward the camera from the quad.
    bool ortho = PROJECTION_MATRIX[3][3] == 1.0;
    vec3 toward = ortho ? vec3(0.0, 0.0, 1.0) : normalize(-VERTEX);
    vec4 clip = PROJECTION_MATRIX * vec4(VERTEX + toward * (d.a - 0.5) * extent * v_size, 1.0);
    DEPTH = clip.z / clip.w;
    METALLIC = 0.0;
    {(styled ? "SPECULAR = 0.0;\n    ROUGHNESS = object_id / 127.0;\n    v_sky = 1.0;\n    v_transl = 0.0;" : "ROUGHNESS = 0.6;")}
}}";
}
