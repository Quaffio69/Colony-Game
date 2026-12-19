using System.Threading.Tasks;
using Colony.Core.Nature;
using Godot;

namespace ColonyGame;

/// <summary>
/// The animals as billboarded sprites, baked from their models (<see cref="AnimalModels"/>) the first time the game runs
/// and cached in <c>user://cache</c> (keyed by a hash of every look, the model code's version and the layout), as the folk's
/// (<see cref="FolkSprites"/>).
/// <para>
/// A band of cells per kind, <see cref="KindsAcross"/> bands to a row of the atlas: in a band a column per turn and a row
/// per view height. Animals are mirror images side to side, so only half the turns are baked (<see cref="Baked"/>: from
/// the front round one side to the back); the other half are the same cells flipped. Each kind is baked to fill its
/// cells (scaled by its reach from the feet, <see cref="Reach"/>), and drawn back at that size: a hare gets as many pixels
/// as a mammoth. A cell is two units square with the feet at its middle (a long beast seen from above reaches as far
/// below its feet as above).
/// </para>
/// </summary>
public static class AnimalSprites
{
    public const int Turns = 16, Baked = Turns / 2 + 1, Heights = 4, Cell = 64, KindsAcross = 5;
    /// <summary>The view heights baked (degrees over the horizon): the nearest is drawn.</summary>
    public const float FirstHeight = 15f, HeightStep = 22f;
    /// <summary>Bump when <see cref="AnimalModels"/> changes how it builds (the looks themselves are hashed).</summary>
    private const int ModelVersion = 5;
    private const string CacheDir = "user://cache";

    public static int Kinds => Animals.All.Count;
    public static int BandRows => (Kinds + KindsAcross - 1) / KindsAcross;
    public static int Cols => KindsAcross * Baked;
    public static int Rows => BandRows * Heights;

    public static Texture2D? Colour { get; private set; }
    public static Texture2D? Data { get; private set; }
    public static bool Ready => Colour != null && Data != null;
    /// <summary>Each kind's reach from its feet (model units: tiles), its sprite's half size.</summary>
    public static float[] Reach { get; private set; } = [];
    private static bool _building;
    private static ulong _key;

    /// <summary>Loads the cached atlases (and each kind's reach), or bakes them (a few frames later) when there are none for
    /// these looks.</summary>
    public static void Build(Node host)
    {
        if (_building || Ready || DisplayServer.GetName() == "headless") return;
        _key = Key();
        string colourPath = $"{CacheDir}/animal_sprites_{_key:x16}.png", dataPath = $"{CacheDir}/animal_sprites_{_key:x16}_n.png";
        string reachPath = $"{CacheDir}/animal_sprites_{_key:x16}.txt";
        if (FileAccess.FileExists(colourPath) && FileAccess.FileExists(dataPath) && FileAccess.FileExists(reachPath)
            && FileAccess.GetFileAsString(reachPath).Split(' ', System.StringSplitOptions.RemoveEmptyEntries) is { } reach && reach.Length == Kinds
            && Image.LoadFromFile(colourPath) is { } c && Image.LoadFromFile(dataPath) is { } d
            && c.GetWidth() == Cols * Cell && c.GetHeight() == Rows * Cell && d.GetWidth() == Cols * Cell)
        {
            Reach = System.Array.ConvertAll(reach, s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
            Colour = Upload(c);
            Data = Upload(d);
            return;
        }
        var paint = new AnimalModels.Paint(new Shader { Code = BakeCode });
        var meshes = new ArrayMesh[Kinds];
        var reaches = new float[Kinds];
        foreach (var k in Animals.All)
        {
            meshes[k.Index] = AnimalModels.Build(k, paint);
            reaches[k.Index] = ReachOf(meshes[k.Index]);
        }
        Reach = reaches;
        _building = true;
        _ = Bake(host, meshes, colourPath, dataPath, reachPath);
    }

    /// <summary>How far the model reaches from its feet (whichever way it is turned or tilted), with a little room.</summary>
    private static float ReachOf(Mesh mesh)
    {
        float r = 0.05f;
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
            foreach (var v in mesh.SurfaceGetArrays(s)[(int)Mesh.ArrayType.Vertex].AsVector3Array())
                r = Mathf.Max(r, v.Length());
        return r * 1.04f;
    }

    private static async Task Bake(Node host, ArrayMesh[] meshes, string colourPath, string dataPath, string reachPath)
    {
        var colour = Stage(host, meshes, 0);
        var data = Stage(host, meshes, 1);
        for (int i = 0; i < 3; i++) await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var c = colour.GetTexture().GetImage();
        var d = data.GetTexture().GetImage();
        colour.QueueFree();
        data.QueueFree();
        _building = false;
        if (c == null || d == null || c.IsEmpty() || d.IsEmpty()) return; // no renderer: no animals drawn
        c.Convert(Image.Format.Rgba8);
        d.Convert(Image.Format.Rgba8);
        DirAccess.MakeDirRecursiveAbsolute(CacheDir);
        foreach (var f in DirAccess.GetFilesAt(CacheDir))
            if (f.StartsWith("animal_sprites_") && !f.Contains($"{_key:x16}")) DirAccess.RemoveAbsolute($"{CacheDir}/{f}");
        c.SavePng(colourPath);
        d.SavePng(dataPath);
        using (var r = FileAccess.Open(reachPath, FileAccess.ModeFlags.Write))
            r?.StoreString(string.Join(" ", System.Array.ConvertAll(Reach, v => v.ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture))));
        Colour = Upload(c);
        Data = Upload(d);
    }

    private static Texture2D Upload(Image img)
    {
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>One atlas's render: its own world, an orthographic camera over the grid, each kind's model in its cells.</summary>
    private static SubViewport Stage(Node host, ArrayMesh[] meshes, int mode)
    {
        var vp = new SubViewport
        {
            Size = new Vector2I(Cols * Cell, Rows * Cell), TransparentBg = true, OwnWorld3D = true, Disable3D = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once, RenderTargetClearMode = SubViewport.ClearMode.Always,
            Msaa3D = Viewport.Msaa.Disabled, ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled, GuiDisableInput = true,
        };
        const float ext = 2f;
        float w = Cols * ext, h = Rows * ext;
        vp.AddChild(new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal, Size = h, Near = 0.05f, Far = 20f, Current = true,
            Position = new Vector3(w / 2, -h / 2, 8f),
        });
        foreach (var k in Animals.All)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = meshes[k.Index],
                InstanceCount = Baked * Heights,
            };
            int bandCol = k.Index % KindsAcross, bandRow = k.Index / KindsAcross;
            float fit = 1f / Reach[k.Index];
            for (int hr = 0; hr < Heights; hr++)
                for (int t = 0; t < Baked; t++)
                {
                    float height = Mathf.DegToRad(FirstHeight + HeightStep * hr);
                    float turn = t * Mathf.Tau / Turns;   // the camera's bearing round the animal, from its front
                    var basis = new Basis(Vector3.Right, height) * new Basis(Vector3.Up, -turn - Mathf.Pi / 2);
                    int col = bandCol * Baked + t, row = bandRow * Heights + hr;
                    var feet = new Vector3((col + 0.5f) * ext, -(row + 0.5f) * ext, 0);
                    int i = hr * Baked + t;
                    mm.SetInstanceTransform(i, new Transform3D(basis.Scaled(Vector3.One * fit), feet));
                    mm.SetInstanceCustomData(i, new Color(mode, 0, 0, 0));
                }
            vp.AddChild(new MultiMeshInstance3D { Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        host.AddChild(vp);
        return vp;
    }

    /// <summary>A hash of every look, the model code's version and the layout: the cache's name.</summary>
    private static ulong Key()
    {
        ulong h = 14695981039346656037UL;
        void Mix(uint v) { h ^= v; h *= 1099511628211UL; }
        Mix(ModelVersion); Mix(Turns); Mix(Heights); Mix(Cell); Mix(KindsAcross); Mix((uint)Kinds);
        Mix(System.BitConverter.SingleToUInt32Bits(FirstHeight)); Mix(System.BitConverter.SingleToUInt32Bits(HeightStep));
        foreach (char ch in BakeCode) Mix(ch);
        foreach (var k in Animals.All)
        {
            foreach (char ch in k.Look) Mix(ch);
            ulong stamp = AnimalModels.ModelStamp(k); // a model file added or changed bakes afresh
            Mix((uint)stamp); Mix((uint)(stamp >> 32));
        }
        return h;
    }

    /// <summary>
    /// Bakes a cell (unshaded). Mode 0: the albedo. Mode 1: data written through sRGB-to-linear so it lands as is: R, G the
    /// view normal's x, y at half scale; B 0.1, or 0.4 where it glows (eyes in the dark, a lanternhorn's antlers).
    /// </summary>
    internal const string BakeCode = @"
shader_type spatial;
render_mode unshaded, cull_back;
uniform vec3 tint : source_color = vec3(1.0);
uniform int glow = 0;
uniform sampler2D albedo_tex : source_color, hint_default_white, filter_linear_mipmap;
uniform sampler2D emission_tex : source_color, hint_default_white, filter_linear_mipmap;
uniform vec3 emission_col = vec3(0.0);
uniform bool use_vcolor = false;
uniform float alpha_cut = 0.0;
varying flat float v_mode;
vec3 to_linear(vec3 c) { return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c)); }
void vertex() { v_mode = INSTANCE_CUSTOM.x; }
void fragment() {
    vec4 tex = texture(albedo_tex, UV);
    if (tex.a < alpha_cut) discard;
    vec3 e = emission_col * texture(emission_tex, UV).rgb;
    float em = max(e.r, max(e.g, e.b));
    bool lit = glow == 1 || em > 0.4;
    if (v_mode < 0.5) {
        vec3 c = tint * tex.rgb;
        if (use_vcolor) c *= COLOR.rgb;
        ALBEDO = lit && glow == 0 ? max(c, e / em * 0.85) : c; // a glow's hue, not its blown-out white
    } else {
        vec3 n = normalize(NORMAL);
        ALBEDO = to_linear(vec3(n.x * 0.5 + 0.5, n.y * 0.5 + 0.5, lit ? 0.4 : 0.1));
    }
}";

    // ---- Drawing ----------------------------------------------------------------------------------------

    /// <summary>The runtime quad: the cell's box round the feet (one unit each way, scaled by the kind's reach in the
    /// shader), split at the feet so the part above can stand and the part below lie on the ground (as the folk's).</summary>
    public static ArrayMesh Quad(Material material)
    {
        var verts = new Vector3[] { new(-1, -1, 0), new(1, -1, 0), new(-1, 0, 0), new(1, 0, 0), new(-1, 1, 0), new(1, 1, 0) };
        var uvs = new Vector2[6];
        for (int i = 0; i < 6; i++) uvs[i] = new Vector2((verts[i].X + 1) / 2, (1 - verts[i].Y) / 2);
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
        mesh.CustomAabb = new Aabb(new Vector3(-4, -4, -4), new Vector3(8, 8, 8)); // turns to the camera, up to a mammoth's reach
        return mesh;
    }

    /// <summary>
    /// The sprite shader. Per animal: COLOR.rgb a tint (white; reddened as it is struck), COLOR.a its reach (the sprite's
    /// half size); INSTANCE_CUSTOM x its phase, y how fast it goes (0 still .. 1 running), z lying still, w its kind plus
    /// half the way it faces (atan2(x, y) as a share of a turn). As the folk's shader otherwise: the quad faces the camera,
    /// its cell is the turn and the nearest baked height (the far half of the turns mirrored), each vertex slid along the
    /// line of sight to where the upright animal would be, lit by the baked normal.
    /// </summary>
    public static string ShaderCode(bool styled) => $@"
shader_type spatial;
render_mode cull_disabled;
{(styled ? "#include \"res://addons/dwarf_render/shaders/dr_toon.gdshaderinc\"" : "")}
uniform sampler2D colour_tex : source_color, filter_nearest_mipmap, repeat_disable;
uniform sampler2D data_tex : filter_nearest_mipmap, repeat_disable;
uniform float object_id = {DwarfRender.GlyphAtlas.Creature}.0;
const float TURNS = {Turns}.0;
const float BAKED = {Baked}.0;
const float HEIGHTS = {Heights}.0;
const float ACROSS = {KindsAcross}.0;
const vec2 GRID = vec2({Cols}.0, {Rows}.0);
const float FIRST = {FirstHeight:0.0###}, STEP = {HeightStep:0.0###};
varying flat vec2 v_cell;
varying flat float v_flip;
varying vec3 v_tint;

void vertex() {{
    vec2 corner = vec2(UV.x * 2.0 - 1.0, 1.0 - UV.y * 2.0);
    vec3 feet = (MODEL_MATRIX * vec4(VERTEX - vec3(corner, 0.0), 1.0)).xyz;
    float size = COLOR.a;
    float kind = floor(INSTANCE_CUSTOM.w);
    float face = (INSTANCE_CUSTOM.w - kind) * 2.0 * 6.2831853;
    bool ortho = PROJECTION_MATRIX[3][3] == 1.0;
    vec3 to_cam = ortho ? normalize(INV_VIEW_MATRIX[2].xyz) : normalize(CAMERA_POSITION_WORLD - feet);
    // A trot's bob (a gallop's when running), a breath when still.
    float phase = INSTANCE_CUSTOM.x * 6.2832, pace = INSTANCE_CUSTOM.y, still = INSTANCE_CUSTOM.z;
    float t = TIME * mix(1.2, 11.0, pace) + phase;
    feet.y += abs(sin(t)) * mix(0.0, 0.07, pace) * size * (1.0 - still);

    float rise = asin(clamp(to_cam.y, -1.0, 1.0));
    float bearing = atan(to_cam.x, to_cam.z) - face;
    float turn = mod(floor(bearing / 6.2831853 * TURNS + 0.5), TURNS);
    v_flip = turn > BAKED - 1.0 ? 1.0 : 0.0;
    turn = turn > BAKED - 1.0 ? TURNS - turn : turn;
    float height = clamp(floor((degrees(rise) - FIRST) / STEP + 0.5), 0.0, HEIGHTS - 1.0);
    v_cell = vec2(mod(kind, ACROSS) * BAKED + turn, floor(kind / ACROSS) * HEIGHTS + height);
    v_tint = COLOR.rgb;

    vec3 right = normalize(INV_VIEW_MATRIX[0].xyz);
    vec3 up = normalize(cross(to_cam, right));
    float r = max(rise, 0.02);
    float y = corner.y * size;
    float slide = y > 0.0 ? y * tan(r) : -y / tan(r);
    vec3 world = feet + right * corner.x * size + up * y + to_cam * (min(slide, 0.6 * max(size, 1.0)) + 0.06 * size);
    VERTEX = (inverse(MODEL_MATRIX) * vec4(world, 1.0)).xyz;
}}

void fragment() {{
    vec2 local = clamp(UV, vec2(0.002), vec2(0.998));
    if (v_flip > 0.5) local.x = 1.0 - local.x;
    vec2 uv = (v_cell + local) / GRID;
    vec4 c = texture(colour_tex, uv);
    if (c.a < 0.5) discard;
    vec4 d = texture(data_tex, uv);
    bool glow = d.b > 0.25;
    vec3 col = c.rgb * v_tint;
    ALBEDO = col;
    vec2 nxy = d.rg * 2.0 - 1.0;
    if (v_flip > 0.5) nxy.x = -nxy.x;
    NORMAL = normalize(vec3(nxy, sqrt(max(0.0, 1.0 - dot(nxy, nxy)))));
    if (glow) {{ EMISSION = c.rgb * 1.8; }}
    METALLIC = 0.0;
    {(styled ? "SPECULAR = 0.0;\n    ROUGHNESS = object_id / 127.0;\n    v_sky = 1.0;\n    v_transl = 0.0;" : "ROUGHNESS = 0.85;")}
}}";
}
