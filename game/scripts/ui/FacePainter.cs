using System;
using System.Collections.Generic;
using Colony.Core.Agents;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Paints portraits (docs/design/people.md, Faces) the way <c>.claude/dwarf_face_handoff.md</c> lays out: a face's numbers
/// raymarched into a head (<see cref="FaceShaders.Head"/>), again finer round the eyes, then every cell drawn as one
/// character (<see cref="FaceShaders.LookCode"/>), all as compute on a local RenderingDevice, read back as an image. The
/// look is the one chosen in the handoff (<see cref="Look"/>). Made once per face, turn and clothes and cached; with no
/// RenderingDevice (headless, the Compatibility renderer) there are no portraits. Animals go through the same look
/// (<see cref="PaintSamples"/>): their model's render stands in for the head pass.
/// </summary>
public static class FacePainter
{
    /// <summary>The chosen look's settings, in the look shader's slots (S[0..20]).</summary>
    public sealed class Look
    {
        public int Cols = 40, Font = 1, Wrap = 0, Polar = 0, MapBy = 1, EyeX = 2, Dither = 0, DScale = 1, Levels = 5, Color = 0, Pal = 0;
        public float Fill = 0.15f, Line = 1, EyePop = 0.4f, DAmt = 1.6f, Contrast = 0.92f, Bright = 0, Yaw2 = 38, Yaw3 = 86, Pitch = 6, Zoom = 3.3f;
        public string[] Sets = [" .-:+*%&$#@", " '|:{ILHNM", " -=T7Z8E#@", " .,;+XS8W", " .-:=ooO0@"]; // skin, hair, metal, cloth, eyes
        public uint Bg = 0x183239;
        public uint[] Palette = [0x17130f, 0x17130f, 0x8a8272, 0xefe6d0, 0xefe6d0];
        /// <summary>Rows of characters for its columns (the portrait is 1.14 as tall as wide), unless set.</summary>
        public int Rows = 0;
        public (int W, int H) Cell => Font == 1 ? (6, 8) : (4, 6);
        public int RowCount => Rows > 0 ? Rows : (int)MathF.Round(Cols * 1.14f * Cell.W / Cell.H);
        /// <summary>The finished image's size.</summary>
        public (int W, int H) Out => (Cols * Cell.W * EyeX, RowCount * Cell.H * EyeX);

        public float[] Slots() =>
        [
            Cols, Font, Wrap, Polar, MapBy, Fill, Line, EyeX, EyePop, Dither, DAmt, DScale, Levels, Contrast, Bright, Color, Pal, Yaw2, Yaw3,
            Pitch, Zoom,
        ];
    }

    /// <summary>The look every portrait is made in.</summary>
    public static readonly Look Chosen = new();

    /// <summary>The turns a portrait can be seen from (degrees; 0 the front): the handoff's three each way.</summary>
    public static readonly float[] Turns = [-Chosen.Yaw3, -Chosen.Yaw2, 0, Chosen.Yaw2, Chosen.Yaw3];
    public const int Front = 2;

    private static RenderingDevice? _rd;
    private static bool _tried;
    private static readonly Dictionary<string, (Rid Shader, Rid Pipe)> Pipes = new();
    private static Rid _font;
    private static readonly Dictionary<string, ImageTexture> Cache = new();
    private static readonly LinkedList<string> Order = new();
    private const int Kept = 160;

    /// <summary>Whether portraits can be painted here (a RenderingDevice to paint them on).</summary>
    public static bool Available => Device() != null;

    private static RenderingDevice? Device()
    {
        if (_tried) return _rd;
        _tried = true;
        if (DisplayServer.GetName() == "headless") return null;
        try { _rd = RenderingServer.CreateLocalRenderingDevice(); }
        catch (Exception e) { GD.PushWarning($"Portraits: no RenderingDevice ({e.Message})"); }
        if (_rd != null) _font = Buffer(FontAtlas());
        return _rd;
    }

    /// <summary>A face's portrait from a turn (an index into <see cref="Turns"/>), in clothes of a colour (cached; null
    /// where portraits can't be painted).</summary>
    public static ImageTexture? Portrait(in Face face, Color clothes, int turn = Front)
    {
        turn = Math.Clamp(turn, 0, Turns.Length - 1);
        string key = $"{face.Key}:{clothes.ToRgba32():x8}:{turn}";
        if (Cache.TryGetValue(key, out var tex)) return tex;
        var img = Paint(face, clothes, Turns[turn]);
        if (img == null) return null;
        img.GenerateMipmaps();
        tex = ImageTexture.CreateFromImage(img);
        Keep(key, tex);
        return tex;
    }

    private static void Keep(string key, ImageTexture tex)
    {
        Cache[key] = tex;
        Order.AddLast(key);
        while (Order.Count > Kept) { Cache.Remove(Order.First!.Value); Order.RemoveFirst(); }
    }

    /// <summary>Where a look's camera looks (the middle of the picture, in head space), how much of it the picture holds (a
    /// share of the chosen look's frame: an alien's vault, a pip's antenna and a crab's legs need more) and its eyes, for the
    /// eye pass's box.</summary>
    private static (Vector3 Centre, float Zoom, Vector3[] Eyes, float Pad) Frame(in Face f)
    {
        var g = f.G;
        return f.Look switch
        {
            "aliens" => (new(0, -.04f, 0), 1.20f, [new(.33f * g[FaceLooks.AEyeSpace], .06f, .70f), new(-.33f * g[FaceLooks.AEyeSpace], .06f, .70f)], .55f),
            "kaijin" => (new(0, -.32f, 0), 1.06f, [new(.50f * g[FaceLooks.KEyeSpace], .26f, .66f), new(-.50f * g[FaceLooks.KEyeSpace], .26f, .66f)], .40f),
            "homunculi" => (new(0, -.18f, 0), 1.06f, [new(.30f * g[FaceLooks.HEyeSpace], .14f, .72f), new(-.30f * g[FaceLooks.HEyeSpace], .14f, .72f)], .42f),
            "pips" => (new(0, .10f, 0), 1.32f, [new(.0f, .22f + .18f * g[FaceLooks.PEyeY], .72f)], .62f),
            "kani" => (new(0, -.20f, 0), 1.18f, [new(.34f, .62f + .25f * g[FaceLooks.CStalk], .36f), new(-.34f, .62f + .25f * g[FaceLooks.CStalk], .36f)], .36f),
            _ => (new(0, -.27f, 0), 1f, [new(.30f * g[FaceLooks.DEyeSpace], .09f, .64f), new(-.30f * g[FaceLooks.DEyeSpace], .09f, .64f)], .42f),
        };
    }

    /// <summary>A face painted from a turn (degrees): the finished image, or null.</summary>
    public static Image? Paint(Face face, Color clothes, float yawDeg, Look? look = null)
    {
        var rd = Device();
        if (rd == null) return null;
        look ??= Chosen;
        var head = PipeFor(face.Look, FaceShaders.Head(face.Look));
        var lookPipe = PipeFor("look", FaceShaders.LookCode);
        if (head.Pipe == default || lookPipe.Pipe == default) return null;
        var (cw, ch) = look.Cell;
        int cols = look.Cols, rows = look.RowCount, X = look.EyeX;
        int hw = cols * 2, hh = rows * 2;
        var (ow, oh) = look.Out;
        float yaw = Mathf.DegToRad(yawDeg), pitch = Mathf.DegToRad(look.Pitch);
        var (centre, zoomBy, eyes, pad) = Frame(face);
        float zoom = look.Zoom * zoomBy;

        // The eye pass's box (the handoff's eyeBox), in the eye pass's pixels.
        float cy = MathF.Cos(yaw), sy = MathF.Sin(yaw), cp = MathF.Cos(pitch), sp = MathF.Sin(pitch);
        float asp = (float)cw / ch * hw / hh;
        float x0 = 1e9f, x1 = -1e9f, y0 = 1e9f, y1 = -1e9f;
        foreach (var e in eyes)
        {
            var v = e - centre;
            float px = v.X * cy - v.Z * sy, py = -v.X * sy * sp + v.Y * cp - v.Z * cy * sp;
            x0 = MathF.Min(x0, px); x1 = MathF.Max(x1, px); y0 = MathF.Min(y0, py); y1 = MathF.Max(y1, py);
        }
        float F(float v, float s) => Math.Clamp(v / (zoom * s) + .5f, 0, 1);
        int ew = hw * X, eh = hh * X;
        int bx0 = (int)MathF.Floor(F(x0 - pad, asp) * ew), bx1 = (int)MathF.Ceiling(F(x1 + pad, asp) * ew);
        int by0 = (int)MathF.Floor(F(y0 - pad, 1) * eh), by1 = (int)MathF.Ceiling(F(y1 + pad, 1) * eh);
        int bw = Math.Max(1, bx1 - bx0), bh = Math.Max(1, by1 - by0);

        var col = new uint[6];
        Array.Copy(face.Colours, col, 6);
        col[3] = (uint)clothes.ToRgba32() >> 8; // the colonist's own clothes, as on its figure
        var made = new List<Rid>();
        Rid Tex(int w, int h) { var t = Texture(rd, w, h); made.Add(t); return t; }
        var a = Tex(hw, hh); var b = Tex(hw, hh); var c = Tex(hw, hh);
        var ea = Tex(bw, bh); var eb = Tex(bw, bh); var ec = Tex(bw, bh);
        var d = Tex(1, 1);
        var output = Tex(ow, oh);

        float[] Head(int w, int h, int offX, int offY, int sizeX, int sizeY)
        {
            var p = new float[96];
            Array.Copy(face.G, p, Math.Min(64, face.G.Length));
            p[64] = w; p[65] = h; p[66] = offX; p[67] = offY; p[68] = 0; p[69] = 0; p[70] = cw; p[71] = ch;
            p[72] = yaw; p[73] = pitch; p[74] = (float)cw / ch; p[75] = zoom; p[76] = 0; p[77] = sizeX; p[78] = sizeY;
            p[79] = centre.X; p[80] = centre.Y; p[81] = centre.Z;
            return p;
        }
        var headParams = Buffer(rd, Head(hw, hh, 0, 0, hw, hh)); made.Add(headParams);
        var eyeParams = Buffer(rd, Head(ew, eh, bx0, by0, bw, bh)); made.Add(eyeParams);
        var lookParams = Buffer(rd, LookParams(look, col, hw, hh, bx0, by0, ow, oh, bw, bh)); made.Add(lookParams);

        var cl = rd.ComputeListBegin();
        Dispatch(rd, cl, head, [a, b, c], headParams, hw, hh, made);
        if (X > 1) Dispatch(rd, cl, head, [ea, eb, ec], eyeParams, bw, bh, made);
        rd.ComputeListAddBarrier(cl);
        DispatchLook(rd, cl, lookPipe, [a, b, c, ea, eb, ec, d, output], lookParams, ow, oh, made);
        rd.ComputeListEnd();
        rd.Submit();
        rd.Sync();
        var bytes = rd.TextureGetData(output, 0);
        foreach (var r in made) rd.FreeRid(r);
        return Image.CreateFromData(ow, oh, false, Image.Format.Rgba8, bytes);
    }

    /// <summary>
    /// The head pass alone (no look): a face raymarched from a turn into <paramref name="w"/> by <paramref name="h"/> samples
    /// (normal and material, light strand depth flow, eye zone; row 0 the bottom), framed as its portrait is, for pictures
    /// composed of several things (a statue: docs/design/culture.md, Statues). Null where portraits can't be painted.
    /// </summary>
    public static (byte[] A, byte[] B, byte[] C)? HeadSamples(Face face, float yawDeg, int w, int h)
    {
        var rd = Device();
        if (rd == null || w < 2 || h < 2) return null;
        var look = Chosen;
        var head = PipeFor(face.Look, FaceShaders.Head(face.Look));
        if (head.Pipe == default) return null;
        var (cw, ch) = look.Cell;
        float yaw = Mathf.DegToRad(yawDeg), pitch = Mathf.DegToRad(look.Pitch);
        var (centre, zoomBy, _, _) = Frame(face);
        float zoom = look.Zoom * zoomBy;
        var made = new List<Rid>();
        Rid Tex() { var t = Texture(rd, w, h); made.Add(t); return t; }
        var a = Tex(); var b = Tex(); var c = Tex();
        var p = new float[96];
        Array.Copy(face.G, p, Math.Min(64, face.G.Length));
        p[64] = w; p[65] = h; p[66] = 0; p[67] = 0; p[68] = 0; p[69] = 0; p[70] = cw; p[71] = ch;
        p[72] = yaw; p[73] = pitch; p[74] = (float)cw / ch; p[75] = zoom; p[76] = 0; p[77] = w; p[78] = h;
        p[79] = centre.X; p[80] = centre.Y; p[81] = centre.Z;
        var buffer = Buffer(rd, p); made.Add(buffer);
        var cl = rd.ComputeListBegin();
        Dispatch(rd, cl, head, [a, b, c], buffer, w, h, made);
        rd.ComputeListEnd();
        rd.Submit();
        rd.Sync();
        var result = (rd.TextureGetData(a, 0), rd.TextureGetData(b, 0), rd.TextureGetData(c, 0));
        foreach (var r in made) rd.FreeRid(r);
        return result;
    }

    /// <summary>
    /// The look over samples made elsewhere (an animal's render): <paramref name="a"/>, <paramref name="b"/>, <paramref name="c"/>
    /// as the head pass writes them (normal and material, light strand depth flow, eye zone), <paramref name="albedo"/> the
    /// colour of each sample (for materials 25 and up), all <c>cols*2</c> by <c>rows*2</c>, row 0 the bottom. No eye pass.
    /// </summary>
    public static Image? PaintSamples(Look look, byte[] a, byte[] b, byte[] c, byte[] albedo, uint[] colours)
    {
        var rd = Device();
        if (rd == null) return null;
        var lookPipe = PipeFor("look", FaceShaders.LookCode);
        if (lookPipe.Pipe == default) return null;
        int hw = look.Cols * 2, hh = look.RowCount * 2;
        var (ow, oh) = look.Out;
        var made = new List<Rid>();
        Rid Tex(int w, int h, byte[]? data = null) { var t = Texture(rd, w, h, data); made.Add(t); return t; }
        var ta = Tex(hw, hh, a); var tb = Tex(hw, hh, b); var tc = Tex(hw, hh, c); var td = Tex(hw, hh, albedo);
        var e = Tex(1, 1);
        var output = Tex(ow, oh);
        var p = Buffer(rd, LookParams(look, colours, hw, hh, 0, 0, ow, oh, 1, 1)); made.Add(p);
        var cl = rd.ComputeListBegin();
        DispatchLook(rd, cl, lookPipe, [ta, tb, tc, e, e, e, td, output], p, ow, oh, made);
        rd.ComputeListEnd();
        rd.Submit();
        rd.Sync();
        var bytes = rd.TextureGetData(output, 0);
        foreach (var r in made) rd.FreeRid(r);
        return Image.CreateFromData(ow, oh, false, Image.Format.Rgba8, bytes);
    }

    private static float[] LookParams(Look look, uint[] col, int hw, int hh, int eoffX, int eoffY, int ow, int oh, int bw, int bh)
    {
        var s = new float[128];
        var slots = look.Slots();
        Array.Copy(slots, s, slots.Length);
        void Rgb(int at, uint rgb) { s[at] = (rgb >> 16 & 255) / 255f; s[at + 1] = (rgb >> 8 & 255) / 255f; s[at + 2] = (rgb & 255) / 255f; }
        for (int i = 0; i < 6; i++) Rgb(24 + i * 3, col[i]);
        for (int i = 0; i < 5; i++) Rgb(42 + i * 3, look.Palette[i]);
        Rgb(57, look.Bg);
        s[60] = hw; s[61] = hh; s[62] = eoffX; s[63] = eoffY; s[64] = oh; s[65] = 0; s[66] = ow; s[67] = oh; s[68] = bw; s[69] = bh;
        for (int set = 0; set < 5; set++)
        {
            string chars = look.Sets[set];
            for (int j = 0; j < 10; j++)
            {
                char ch = chars[(int)MathF.Round(j * (chars.Length - 1) / 9f)];
                s[70 + set * 10 + j] = Math.Max(0, FontChars.IndexOf(ch));
            }
        }
        return s;
    }

    private static void Dispatch(RenderingDevice rd, long cl, (Rid Shader, Rid Pipe) pipe, Rid[] images, Rid buffer, int w, int h, List<Rid> made)
    {
        var u = new Godot.Collections.Array<RDUniform>();
        for (int i = 0; i < images.Length; i++) u.Add(Uniform(RenderingDevice.UniformType.Image, i, images[i]));
        u.Add(Uniform(RenderingDevice.UniformType.StorageBuffer, images.Length, buffer));
        var set = rd.UniformSetCreate(u, pipe.Shader, 0);
        rd.ComputeListBindComputePipeline(cl, pipe.Pipe);
        rd.ComputeListBindUniformSet(cl, set, 0);
        rd.ComputeListDispatch(cl, (uint)((w + 7) / 8), (uint)((h + 7) / 8), 1);
        made.Insert(0, set); // (freed before the textures it uses)
    }

    private static void DispatchLook(RenderingDevice rd, long cl, (Rid Shader, Rid Pipe) pipe, Rid[] images, Rid buffer, int w, int h, List<Rid> made)
    {
        var u = new Godot.Collections.Array<RDUniform>();
        for (int i = 0; i < images.Length; i++) u.Add(Uniform(RenderingDevice.UniformType.Image, i, images[i]));
        u.Add(Uniform(RenderingDevice.UniformType.StorageBuffer, 8, buffer));
        u.Add(Uniform(RenderingDevice.UniformType.StorageBuffer, 9, _font));
        var set = rd.UniformSetCreate(u, pipe.Shader, 0);
        rd.ComputeListBindComputePipeline(cl, pipe.Pipe);
        rd.ComputeListBindUniformSet(cl, set, 0);
        rd.ComputeListDispatch(cl, (uint)((w + 7) / 8), (uint)((h + 7) / 8), 1);
        made.Insert(0, set); // (freed before the textures it uses)
    }

    private static RDUniform Uniform(RenderingDevice.UniformType type, int binding, Rid id)
    {
        var u = new RDUniform { UniformType = type, Binding = binding };
        u.AddId(id);
        return u;
    }

    private static Rid Texture(RenderingDevice rd, int w, int h, byte[]? data = null)
    {
        var fmt = new RDTextureFormat
        {
            Width = (uint)w, Height = (uint)h, Depth = 1, ArrayLayers = 1, Mipmaps = 1,
            Format = RenderingDevice.DataFormat.R8G8B8A8Unorm, TextureType = RenderingDevice.TextureType.Type2D,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.CanCopyFromBit | RenderingDevice.TextureUsageBits.CanUpdateBit,
        };
        var init = new Godot.Collections.Array<byte[]>();
        if (data != null) init.Add(data);
        return rd.TextureCreate(fmt, new RDTextureView(), init);
    }

    private static Rid Buffer(RenderingDevice rd, float[] values)
    {
        var bytes = new byte[values.Length * 4];
        System.Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return rd.StorageBufferCreate((uint)bytes.Length, bytes);
    }

    private static Rid Buffer(uint[] values)
    {
        var bytes = new byte[values.Length * 4];
        System.Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return _rd!.StorageBufferCreate((uint)bytes.Length, bytes);
    }

    /// <summary>A shader's pipeline, compiled once (and kept compiled on disk between runs).</summary>
    private static (Rid Shader, Rid Pipe) PipeFor(string name, string code)
    {
        if (Pipes.TryGetValue(name, out var have)) return have;
        var rd = _rd!;
        ulong h = 14695981039346656037UL;
        foreach (char ch in code + Engine.GetVersionInfo()["string"].AsString() + rd.GetDeviceName()) h = (h ^ ch) * 1099511628211UL;
        string path = $"user://face_shaders/{name}_{h:x16}.bin";
        Rid shader = default;
        if (FileAccess.FileExists(path))
        {
            var bytes = FileAccess.GetFileAsBytes(path);
            if (bytes.Length > 0) shader = rd.ShaderCreateFromBytecode(bytes);
        }
        if (!shader.IsValid)
        {
            var spirv = rd.ShaderCompileSpirVFromSource(new RDShaderSource { SourceCompute = code, Language = RenderingDevice.ShaderLanguage.Glsl });
            if (spirv.CompileErrorCompute.Length > 0)
            {
                GD.PushError($"Portrait shader '{name}': {spirv.CompileErrorCompute}");
                Pipes[name] = default;
                return default;
            }
            var binary = rd.ShaderCompileBinaryFromSpirV(spirv, name);
            DirAccess.MakeDirRecursiveAbsolute("user://face_shaders");
            foreach (var f in DirAccess.GetFilesAt("user://face_shaders"))
                if (f.StartsWith(name + "_") && f != path[(path.LastIndexOf('/') + 1)..]) DirAccess.RemoveAbsolute($"user://face_shaders/{f}");
            using (var file = FileAccess.Open(path, FileAccess.ModeFlags.Write)) file?.StoreBuffer(binary);
            shader = rd.ShaderCreateFromBytecode(binary);
        }
        var pipe = rd.ComputePipelineCreate(shader);
        return Pipes[name] = (shader, pipe);
    }

    // ---- The font (the handoff's 5x7 and 3x5 glyphs, in one 1024x16 atlas, 8 px apart) -------------------------------

    public const string FontChars = " .:-=+*#%@|/\\_~(){}XoO^v!$&H<>\"SABCDEFGIJKLMNPQRTUVWYZ0123456789,;'?[]il";

    private const string Font5x7 =
        "0000000 00000cc 0cc0cc0 000v000 00v0v00 044v440 04lel40 aavavaa pq248bj ehnlnge 4444444 11248gg gg84211 000000v 0009m00 2488842 8422248 6448446 c44244c hha4ahh 00ehhhe ehhhhhe 4ah0000 00hhha4 4444404 4fke5u4 cik8lid hhhvhhh 248g842 8421248 aaa0000 fgge11u ehhvhhh uhhuhhu ehggghe uhhhhhu vggvggv vgguggg ehgnhhf e44444e 72222ic hikokih ggggggv hrllhhh hhpljhh uhhuggg ehhhlid uhhukih v444444 hhhhhhe hhhhha4 hhhllla hhha444 v1248gv ehjlphe 4c4444e eh1248v v2421he 26aiv22 vgu11he 68guhhe v124888 ehhehhe ehhf12c 0000c48 0cc0c48 c480000 eh12404 e88888e e22222e 40c444e c44444e";

    private const string Font3x5 =
        "00000 00002 02020 00700 07070 02720 05250 57575 51245 77747 22222 11244 44211 00007 03600 12221 42224 32623 62326 55255 02520 75557 25000 00552 22202 36363 25253 55755 12421 42124 55000 34216 25755 65656 34443 65556 74647 74644 34553 72227 11152 55655 44447 57755 65555 65644 25563 65655 72222 55557 55552 55775 55222 71247 75557 26227 61247 61216 55711 74616 34757 71222 75757 75716 00024 02024 22000 61202 64446 31113 20222 62227";

    private static uint[] FontAtlas()
    {
        var atlas = new uint[1024 * 16];
        string[] big = Font5x7.Split(' '), small = Font3x5.Split(' ');
        if (big.Length != FontChars.Length || small.Length != FontChars.Length)
            GD.PushError($"Portrait font: {FontChars.Length} characters, {big.Length} 5x7 and {small.Length} 3x5 glyphs");
        for (int i = 0; i < FontChars.Length; i++)
        {
            if (i < big.Length)
                for (int y = 0; y < 7 && y < big[i].Length; y++)
                {
                    int v = Base32(big[i][y]);
                    for (int x = 0; x < 5; x++) if ((v >> (4 - x) & 1) == 1) atlas[y * 1024 + i * 8 + x] = 1;
                }
            if (i < small.Length)
                for (int y = 0; y < 5 && y < small[i].Length; y++)
                {
                    int v = small[i][y] - '0';
                    for (int x = 0; x < 3; x++) if ((v >> (2 - x) & 1) == 1) atlas[(8 + y) * 1024 + i * 8 + x] = 1;
                }
        }
        return atlas;
    }

    private static int Base32(char c) => c <= '9' ? c - '0' : c - 'a' + 10;
}
