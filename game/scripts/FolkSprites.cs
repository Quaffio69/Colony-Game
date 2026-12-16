using System.Threading.Tasks;
using Godot;

namespace ColonyGame;

/// <summary>
/// The folk as billboarded sprites, baked from their 3D model (<see cref="FolkView.FolkMesh"/>) the first time the game
/// runs and cached in <c>user://cache</c> (keyed by a hash of the model and the layout, so changing the model re-bakes).
/// <para>
/// Two atlases of <see cref="Cols"/> x <see cref="Rows"/> cells: a column per turn (<see cref="Turns"/> ways round, the
/// camera's bearing less the figure's), a row per race and view height (<see cref="Heights"/>). The colour atlas holds the
/// albedo, the tier-coloured parts in white, alpha the figure's coverage; the data atlas holds the view-space normal (RG)
/// and a mask (B: tier-coloured, glowing; <see cref="ShaderCode"/> decodes it). Both are rendered at once from one
/// orthographic camera: for an orthographic view, turning and tilting the model is the same as moving the camera round it,
/// so every cell is the same model posed differently and the camera's space is the view space each cell is seen in.
/// </para>
/// Each cell spans <see cref="Extent"/> world units square, the figure's feet at (centre, <see cref="Below"/> up from the
/// bottom): the runtime quad (<see cref="Quad"/>) uses the same box.
/// </summary>
public static class FolkSprites
{
    public const int Turns = 16, Heights = 5, Cols = Turns, Cell = 64;
    /// <summary>A row band per look (<see cref="RaceLooks"/>): the folk shapes the views can draw.</summary>
    public static int Races => RaceLooks.Count;
    public static int Rows => Races * Heights;
    /// <summary>The view heights baked (degrees over the horizon): the nearest is drawn.</summary>
    public const float FirstHeight = 12f, HeightStep = 18f;
    /// <summary>The world size of a cell, and how far its feet sit above its bottom edge (room for the figure's foot seen
    /// from above).</summary>
    public const float Extent = 0.64f, Below = 0.12f;
    private const string CacheDir = "user://cache";
    private const int LayoutVersion = 2;

    public static Texture2D? Colour { get; private set; }
    public static Texture2D? Data { get; private set; }
    public static bool Ready => Colour != null && Data != null;
    private static bool _building;
    private static ulong _key;

    /// <summary>Loads the cached atlases, or bakes them (a few frames later) when there are none for this model.</summary>
    public static void Build(Node host)
    {
        if (_building || Ready || DisplayServer.GetName() == "headless") return;
        var bakeMesh = FolkView.FolkMesh(new Shader { Code = BakeCode });
        _key = Key(bakeMesh);
        string colourPath = $"{CacheDir}/folk_sprites_{_key:x16}.png", dataPath = $"{CacheDir}/folk_sprites_{_key:x16}_n.png";
        if (FileAccess.FileExists(colourPath) && FileAccess.FileExists(dataPath)
            && Image.LoadFromFile(colourPath) is { } c && Image.LoadFromFile(dataPath) is { } d
            && c.GetWidth() == Cols * Cell && d.GetWidth() == Cols * Cell)
        {
            Colour = Upload(c);
            Data = Upload(d);
            return;
        }
        _building = true;
        _ = Bake(host, bakeMesh, colourPath, dataPath);
    }

    private static async Task Bake(Node host, Mesh mesh, string colourPath, string dataPath)
    {
        var colour = Stage(host, mesh, 0);
        var data = Stage(host, mesh, 1);
        for (int i = 0; i < 3; i++) await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var c = colour.GetTexture().GetImage();
        var d = data.GetTexture().GetImage();
        colour.QueueFree();
        data.QueueFree();
        _building = false;
        if (c == null || d == null || c.IsEmpty() || d.IsEmpty()) return; // no renderer: the 3D models stay
        c.Convert(Image.Format.Rgba8);
        d.Convert(Image.Format.Rgba8);
        DirAccess.MakeDirRecursiveAbsolute(CacheDir);
        // Old bakes (an earlier model) go.
        foreach (var f in DirAccess.GetFilesAt(CacheDir))
            if (f.StartsWith("folk_sprites_") && !f.Contains($"{_key:x16}")) DirAccess.RemoveAbsolute($"{CacheDir}/{f}");
        c.SavePng(colourPath);
        d.SavePng(dataPath);
        Colour = Upload(c);
        Data = Upload(d);
    }

    private static Texture2D Upload(Image img)
    {
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>One atlas's render: its own world, an orthographic camera over the grid of cells, one figure per cell.</summary>
    private static SubViewport Stage(Node host, Mesh mesh, int mode)
    {
        var vp = new SubViewport
        {
            Size = new Vector2I(Cols * Cell, Rows * Cell), TransparentBg = true, OwnWorld3D = true, Disable3D = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once, RenderTargetClearMode = SubViewport.ClearMode.Always,
            Msaa3D = Viewport.Msaa.Disabled, ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled, GuiDisableInput = true,
        };
        float w = Cols * Extent, h = Rows * Extent;
        vp.AddChild(new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal, Size = h, Near = 0.05f, Far = 20f, Current = true,
            Position = new Vector3(w / 2, -h / 2, 8f),
        });
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh,
            InstanceCount = Cols * Rows,
        };
        for (int row = 0; row < Rows; row++)
            for (int col = 0; col < Cols; col++)
            {
                int race = row / Heights;
                float height = Mathf.DegToRad(FirstHeight + HeightStep * (row % Heights));
                float turn = col * Mathf.Tau / Turns;         // the camera's bearing round the figure, from its front
                float face = -turn;                            // the camera looks along -z: the figure turned the other way
                var basis = new Basis(Vector3.Right, height) * new Basis(Vector3.Up, face - Mathf.Pi / 2);
                var feet = new Vector3((col + 0.5f) * Extent, -(row + 1) * Extent + Below, 0);
                int i = row * Cols + col;
                mm.SetInstanceTransform(i, new Transform3D(basis, feet));
                mm.SetInstanceCustomData(i, new Color(mode, 0, 0, race));
            }
        vp.AddChild(new MultiMeshInstance3D { Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        host.AddChild(vp);
        return vp;
    }

    /// <summary>A hash of the model (every surface's vertices, normals and look) and the layout: the cache's name.</summary>
    private static ulong Key(Mesh mesh)
    {
        ulong h = 14695981039346656037UL;
        void Mix(uint v) { h ^= v; h *= 1099511628211UL; }
        void MixF(float f) => Mix(System.BitConverter.SingleToUInt32Bits(f));
        Mix(LayoutVersion); Mix(Turns); Mix(Heights); Mix((uint)Races); Mix(Cell);
        MixF(FirstHeight); MixF(HeightStep); MixF(Extent); MixF(Below);
        foreach (char ch in BakeCode) Mix(ch);
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            var arrays = mesh.SurfaceGetArrays(s);
            foreach (var v in arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array()) { MixF(v.X); MixF(v.Y); MixF(v.Z); }
            foreach (var n in arrays[(int)Mesh.ArrayType.Normal].AsVector3Array()) { MixF(n.X); MixF(n.Y); MixF(n.Z); }
            if (mesh.SurfaceGetMaterial(s) is ShaderMaterial m)
            {
                MixF((float)m.GetShaderParameter("shape"));
                Mix((uint)(int)m.GetShaderParameter("part"));
                var t = (Color)m.GetShaderParameter("tint");
                MixF(t.R); MixF(t.G); MixF(t.B);
            }
        }
        return h;
    }

    /// <summary>
    /// Bakes a cell (unshaded). Mode 0: the albedo (tier parts white; the viewport's output turns linear into sRGB, so the
    /// stored colour is the tint as written). Mode 1: data written through sRGB-to-linear so it lands in the image as is:
    /// R, G the view normal's x, y at half scale; B 0.1 a fixed tint, 0.6 the tier's colour, plus 0.3 when it glows.
    /// </summary>
    private const string BakeCode = @"
shader_type spatial;
render_mode unshaded, cull_back;
uniform float shape = 0.0;
uniform int part = 0;
uniform vec3 tint : source_color = vec3(1.0);
varying flat float v_mode;
vec3 to_linear(vec3 c) { return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c)); }
void vertex() {
    if (abs(INSTANCE_CUSTOM.w - shape) > 0.5) { VERTEX = vec3(0.0); }
    v_mode = INSTANCE_CUSTOM.x;
}
void fragment() {
    bool tier = part == 0 || part == 3;
    if (v_mode < 0.5) {
        ALBEDO = tier ? vec3(1.0) : tint;
    } else {
        vec3 n = normalize(NORMAL);
        float mask = (tier ? 0.6 : 0.1) + (part >= 2 ? 0.3 : 0.0);
        ALBEDO = to_linear(vec3(n.x * 0.5 + 0.5, n.y * 0.5 + 0.5, mask));
    }
}";

    // ---- Drawing ----------------------------------------------------------------------------------------

    /// <summary>
    /// The runtime quad: two columns, three rows (the bottom of the cell, the feet, the top), so the vertex shader can
    /// stand the part over the feet upright and lay the part under them on the ground. Vertex x, y are the cell's box in
    /// world units round the feet; UV its place in the cell.
    /// </summary>
    public static ArrayMesh Quad(Material material)
    {
        float l = -Extent / 2, r = Extent / 2, b = -Below, t = Extent - Below;
        var verts = new Vector3[] { new(l, b, 0), new(r, b, 0), new(l, 0, 0), new(r, 0, 0), new(l, t, 0), new(r, t, 0) };
        var uvs = new Vector2[6];
        for (int i = 0; i < 6; i++) uvs[i] = new Vector2((verts[i].X - l) / Extent, (t - verts[i].Y) / Extent);
        var normals = new Vector3[6];
        System.Array.Fill(normals, Vector3.Back);
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Index] = new int[] { 0, 2, 1, 1, 2, 3, 2, 4, 3, 3, 4, 5 };
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, material);
        // The quad swings round its feet to face the camera: its bounds must hold it whichever way.
        mesh.CustomAabb = new Aabb(new Vector3(-0.7f, -0.7f, -0.7f), new Vector3(1.4f, 1.4f, 1.4f));
        return mesh;
    }

    /// <summary>
    /// The sprite shader. Per figure: COLOR.rgb its tier's colour, COLOR.a half its size; INSTANCE_CUSTOM as the 3D
    /// figures' (phase, pace, still) and in w its race plus half the way it faces (atan2(x, y) as a share of a turn);
    /// the transform is its feet alone (MODEL_MATRIX includes it; the feet are found back from the world-space vertex:
    /// its corner of the box is known from its UV).
    /// The quad faces the camera. Its cell: the turn from the camera's bearing round the figure less its facing, the row
    /// from its race and the nearest baked view height. Its depth: each vertex is slid along the line of sight (which
    /// leaves it where it is on screen) to where the upright figure would be: the part over the feet stands straight up
    /// over them, the part under them lies on the ground before them; so it neither sinks into the floor nor leans into
    /// a wall behind it. The baked view normal lights it; the glyph group goes in ROUGHNESS like every kit material.
    /// </summary>
    public static string ShaderCode(bool styled) => $@"
shader_type spatial;
render_mode cull_disabled;
{(styled ? "#include \"res://addons/dwarf_render/shaders/dr_toon.gdshaderinc\"" : "")}
uniform sampler2D colour_tex : source_color, filter_nearest_mipmap, repeat_disable;
uniform sampler2D data_tex : filter_nearest_mipmap, repeat_disable;
uniform float object_id = {DwarfRender.GlyphAtlas.Creature}.0;
const float TURNS = {Turns}.0;
const float HEIGHTS = {Heights}.0;
const vec2 GRID = vec2({Cols}.0, {Rows}.0);
const float FIRST = {FirstHeight:0.0###}, STEP = {HeightStep:0.0###};
const float EXTENT = {Extent:0.0###}, BELOW = {Below:0.0###};
varying flat vec2 v_cell;
varying vec3 v_tier;

void vertex() {{
    vec2 corner = vec2((UV.x - 0.5) * EXTENT, EXTENT - BELOW - UV.y * EXTENT);
    vec3 feet = (MODEL_MATRIX * vec4(VERTEX - vec3(corner, 0.0), 1.0)).xyz;
    float size = COLOR.a * 2.0;
    float race = floor(INSTANCE_CUSTOM.w);
    float face = (INSTANCE_CUSTOM.w - race) * 2.0 * 6.2831853;
    bool ortho = PROJECTION_MATRIX[3][3] == 1.0;
    vec3 to_cam = ortho ? normalize(INV_VIEW_MATRIX[2].xyz) : normalize(CAMERA_POSITION_WORLD - feet); // the camera's back axis
    // The 3D figures' bob (and idle sway along the way it faces).
    float phase = INSTANCE_CUSTOM.x * 6.2832, pace = INSTANCE_CUSTOM.y, still = INSTANCE_CUSTOM.z;
    float t = TIME * mix(1.6, 9.0, pace) + phase;
    feet.y += abs(sin(t)) * mix(0.012, 0.05, pace) * (1.0 - still) * size;
    feet += vec3(sin(face), 0.0, cos(face)) * sin(t * 0.37) * 0.03 * (1.0 - pace) * (1.0 - still) * size;

    float rise = asin(clamp(to_cam.y, -1.0, 1.0));
    float bearing = atan(to_cam.x, to_cam.z) - face;
    float turn = mod(floor(bearing / 6.2831853 * TURNS + 0.5), TURNS);
    float row = clamp(floor((degrees(rise) - FIRST) / STEP + 0.5), 0.0, HEIGHTS - 1.0) + race * HEIGHTS;
    v_cell = vec2(turn, row);
    v_tier = COLOR.rgb;

    vec3 right = normalize(INV_VIEW_MATRIX[0].xyz);
    vec3 up = normalize(cross(to_cam, right));
    float r = max(rise, 0.02);
    float y = corner.y * size;
    float slide = y > 0.0 ? y * tan(r) : -y / tan(r);
    vec3 world = feet + right * corner.x * size + up * y + to_cam * (min(slide, 0.6) + 0.08 * size);
    VERTEX = (inverse(MODEL_MATRIX) * vec4(world, 1.0)).xyz;
}}

void fragment() {{
    vec2 uv = (v_cell + clamp(UV, vec2(0.002), vec2(0.998))) / GRID;
    vec4 c = texture(colour_tex, uv);
    if (c.a < 0.5) discard;
    vec4 d = texture(data_tex, uv);
    bool tier = d.b > 0.5;
    bool glow = (d.b > 0.25 && d.b < 0.5) || d.b > 0.75;
    vec3 col = tier ? v_tier : c.rgb;
    ALBEDO = col;
    vec2 nxy = d.rg * 2.0 - 1.0;
    NORMAL = normalize(vec3(nxy, sqrt(max(0.0, 1.0 - dot(nxy, nxy)))));
    if (glow) {{ EMISSION = col * 1.8; }}
    METALLIC = 0.0;
    {(styled ? "SPECULAR = 0.0;\n    ROUGHNESS = object_id / 127.0;\n    v_sky = 1.0;\n    v_transl = 0.0;" : "ROUGHNESS = 0.85;")}
}}";
}
