using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Colony.Core.Agents;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// A colonist's whole figure drawn in characters, as the portraits are (<see cref="FacePainter.PaintSamples"/>): its own
/// models (<see cref="ColonistView.Figure"/>: body, head and features, limbs, cape and armour, in its colours and skin)
/// rendered off screen from above or from the side, each surface read as skin, hair, metal or cloth, lit from the top left,
/// then handed to the look. Where nothing was drawn the picture is clear, so the figure stands on whatever is under it. The
/// dowsing game's dowser (docs/design/world.md, Dowsing). Painted a few frames after it is first asked for, then kept.
/// </summary>
public static class FigureArt
{
    public enum View { Above, Side }

    /// <summary>How far forward the arms are raised (radians): out in front, holding the rods.</summary>
    public const float Arms = 1.3f;

    /// <summary>The looks: from above a square of the figure turned about its middle, from the side the figure facing right.</summary>
    private static readonly FacePainter.Look AboveLook = new() { Cols = 30, Rows = 22, EyeX = 1, Fill = 0, Contrast = 1.15f, Bg = ClearBg };
    private static readonly FacePainter.Look SideLook = new() { Cols = 24, Rows = 26, EyeX = 1, Fill = 0, Contrast = 1.15f, Bg = ClearBg };
    /// <summary>World units each look's picture is tall, and where its middle is (from above: on the figure's middle; from
    /// the side: x ahead of the feet, y up).</summary>
    private const float AboveSize = 1.05f, SideSize = 1.2f;
    /// <summary>From above: how steeply the view looks down (radians over the ground), and the height it centres on.</summary>
    private const float AboveTilt = 1.05f, AboveMid = 0.36f;
    private static readonly Vector2 SideCentre = new(0.1f, 0.58f);
    private const int RenderScale = 6;
    /// <summary>The ground the look paints on: no cell is filled (Fill 0), so every pixel of this colour is background, made clear.</summary>
    private const uint ClearBg = 0x101014;
    private static readonly Dictionary<int, float> Lifts = new();

    /// <summary>How far a colonist's figure is raised so its lowest point stands on the ground (0 until first painted).</summary>
    public static float Lift(Colonist c) => Lifts.TryGetValue(c.Id, out float l) ? l : 0;

    private static readonly Dictionary<string, ImageTexture> Made = new();
    private static readonly HashSet<string> Painting = new();

    /// <summary>World units to picture pixels for a view (the picture drawn at its own size).</summary>
    public static float PixelsPerUnit(View view) => view == View.Above ? AboveLook.Out.H / AboveSize : SideLook.Out.H / SideSize;

    /// <summary>The picture's size in pixels.</summary>
    public static Vector2 Size(View view) { var (w, h) = (view == View.Above ? AboveLook : SideLook).Out; return new Vector2(w, h); }

    /// <summary>Where a point of the figure's frame (<see cref="ColonistView.Figure"/>) lands in the picture, in pixels from its
    /// top left, for a turn (radians, screen: 0 facing right, +π/2 facing down) from above.</summary>
    public static Vector2 Project(View view, Vector3 p, float turn = 0, float lift = 0)
    {
        var size = Size(view);
        float k = PixelsPerUnit(view);
        if (view == View.Above)
        {
            // Turned about its feet, seen from high in front of the screen (AboveTilt over the ground): screen right is +x,
            // screen down +z foreshortened, less the height.
            float c = MathF.Cos(turn), s = MathF.Sin(turn), e = AboveTilt;
            float x = p.X * c - p.Z * s, z = p.X * s + p.Z * c;
            return size / 2 + new Vector2(x, z * MathF.Sin(e) - (p.Y + lift - AboveMid) * MathF.Cos(e)) * k;
        }
        return size / 2 + new Vector2(p.X - SideCentre.X, -(p.Y + lift - SideCentre.Y)) * k;
    }

    /// <summary>A colonist's figure from a view (from above: turned to <paramref name="step"/> of <paramref name="steps"/> round,
    /// 0 facing right, going clockwise on screen). Painted on first asking; meanwhile the nearest turn already made, or null.</summary>
    public static ImageTexture? Of(Colonist c, View view, Node host, int step = 0, int steps = 1)
    {
        if (ColonistView.Current is not { } cv || !FacePainter.Available) return null;
        steps = Math.Max(1, steps);
        step = (step % steps + steps) % steps;
        string Key(int s) => $"{c.Id}:{c.Genes:x}:{c.DressStage}:{ColonistView.Clothes(cv.Sim, c).ToRgba32():x8}:{(int)view}:{s}/{steps}";
        if (Made.TryGetValue(Key(step), out var tex)) return tex;
        string key = Key(step);
        if (Painting.Count == 0 && Painting.Add(key)) _ = Paint(cv, c, view, step * MathF.Tau / steps, key, host);
        for (int d = 1; d <= steps / 2; d++)
        {
            if (Made.TryGetValue(Key(step + d), out tex)) return tex;
            if (Made.TryGetValue(Key(step - d), out tex)) return tex;
        }
        return null;
    }

    private static async Task Paint(ColonistView cv, Colonist c, View view, float turn, string key, Node host)
    {
        try
        {
            var pieces = cv.Figure(c, Arms);
            if (pieces.Count == 0) return;
            float low = 0;
            foreach (var p in pieces)
            {
                var box = p.Mesh.GetAabb();
                for (int k = 0; k < 8; k++) low = MathF.Min(low, (p.At * box.GetEndpoint(k)).Y);
            }
            Lifts[c.Id] = -low;
            var look = view == View.Above ? AboveLook : SideLook;
            var (ow, oh) = look.Out; // (rendered in the picture's own proportions: its cells are taller than wide)
            var colour = Stage(host, pieces, view, turn, -low, ow * RenderScale / 2, oh * RenderScale / 2, 0);
            var data = Stage(host, pieces, view, turn, -low, ow * RenderScale / 2, oh * RenderScale / 2, 1);
            for (int i = 0; i < 3; i++) await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var ci = colour.GetTexture().GetImage();
            var di = data.GetTexture().GetImage();
            colour.QueueFree();
            data.QueueFree();
            if (ci == null || di == null || ci.IsEmpty() || di.IsEmpty()) return;
            ci.Convert(Image.Format.Rgba8);
            di.Convert(Image.Format.Rgba8);
            if (Drawn(look, ci, di) is { } img) Made[key] = ImageTexture.CreateFromImage(img);
            if (Made.Count > 400) Made.Clear();
        }
        finally { Painting.Remove(key); }
    }

    private static SubViewport Stage(Node host, List<ColonistView.Piece> pieces, View view, float turn, float lift, int w, int h, int mode)
    {
        var vp = new SubViewport
        {
            Size = new Vector2I(w, h), TransparentBg = true, OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once, RenderTargetClearMode = SubViewport.ClearMode.Always,
            Msaa3D = Viewport.Msaa.Disabled, ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled, GuiDisableInput = true,
        };
        var cam = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Near = 0.05f, Far = 40f, Current = true };
        if (view == View.Above)
        {
            cam.Size = AboveSize;
            // Looking down at AboveTilt from the front of the screen: screen right is +x, screen down toward +z.
            var back = new Vector3(0, MathF.Sin(AboveTilt), MathF.Cos(AboveTilt));
            cam.Transform = new Transform3D(new Basis(new Vector3(1, 0, 0), new Vector3(0, MathF.Cos(AboveTilt), -MathF.Sin(AboveTilt)), back), new Vector3(0, AboveMid, 0) + back * 20);
        }
        else
        {
            cam.Size = SideSize;
            cam.Transform = new Transform3D(Basis.Identity, new Vector3(SideCentre.X, SideCentre.Y, 20));
        }
        vp.AddChild(cam);
        // From above the figure turns under the camera (facing +x is screen right; a turn of θ faces screen (cos θ, sin θ)).
        var root = view == View.Above ? new Transform3D(new Basis(Vector3.Up, -turn), new Vector3(0, lift, 0)) : new Transform3D(Basis.Identity, new Vector3(0, lift, 0));
        foreach (var p in pieces)
        {
            var mesh = p.Mesh;
            var mi = new MeshInstance3D { Mesh = mesh, Transform = root * p.At, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            for (int s = 0; s < mesh.GetSurfaceCount(); s++)
                mi.SetSurfaceOverrideMaterial(s, Bake(GameLooks.Source(p.Over ?? mesh.SurfaceGetMaterial(s)), p.Tint, p.Skin, mode));
            vp.AddChild(mi);
        }
        host.AddChild(vp);
        return vp;
    }

    // The look's materials: 25 skin, 26 hair, 27 metal, 28 cloth, 29 glowing.
    private static ShaderMaterial Bake(Material? mat, Color tint, Color skin, int mode)
    {
        bool isSkin = mat != null && mat.HasMeta("skin");
        var b = mat as BaseMaterial3D;
        bool tinted = !isSkin && (b == null || b.VertexColorUseAsAlbedo);
        bool glow = b is { EmissionEnabled: true };
        var albedo = isSkin ? (skin.A > 0 ? skin : b!.AlbedoColor) : tinted ? tint : b!.AlbedoColor;
        if (tinted && b != null) albedo *= b.AlbedoColor;
        int id = glow ? 29 : isSkin ? 25 : b is { Metallic: >= 0.5f } ? 27 : tinted && b is { Roughness: >= 0.9f } ? 26 : 28;
        var m = new ShaderMaterial { Shader = BakeShader };
        m.SetShaderParameter("albedo", new Color(albedo.R, albedo.G, albedo.B));
        m.SetShaderParameter("mode", mode);
        m.SetShaderParameter("id", id / 63f);
        return m;
    }

    private static Shader? _bake;
    private static Shader BakeShader => _bake ??= new Shader { Code = @"
shader_type spatial;
render_mode unshaded, cull_disabled;
uniform vec3 albedo : source_color = vec3(1.0);
uniform int mode = 0;
uniform float id = 0.0;
vec3 to_linear(vec3 c) { return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c)); }
void fragment() {
    if (mode == 0) { ALBEDO = albedo; }
    else {
        vec3 n = normalize(NORMAL);
        if (!FRONT_FACING) n = -n;
        ALBEDO = to_linear(vec3(n.x * 0.5 + 0.5, n.y * 0.5 + 0.5, id));
    }
}" };

    /// <summary>The picture from its renders: each sample from its block of the (finer) render, as the animals are
    /// (<c>TexArt.Drawn</c>), then painted, and every character cell with nothing in it made clear.</summary>
    private static Image? Drawn(FacePainter.Look lk, Image c, Image d)
    {
        int hw = lk.Cols * 2, hh = lk.RowCount * 2;
        int w = c.GetWidth(), h = c.GetHeight();
        byte[] cb = c.GetData(), db = d.GetData();
        var key = new Vector3(-0.62f, 0.62f, 0.62f).Normalized();
        byte[] a = new byte[hw * hh * 4], b = new byte[hw * hh * 4], z = new byte[hw * hh * 4], alb = new byte[hw * hh * 4];
        var empty = new bool[hw * hh];
        static byte U8(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255), 0, 255);
        for (int j = 0; j < hh; j++)
        for (int i = 0; i < hw; i++)
        {
            int at = (j * hw + i) * 4;
            z[at + 3] = 255;
            int px = Math.Clamp((int)((i + 0.5f) * w / hw), 0, w - 1), py = Math.Clamp((int)((hh - 1 - j + 0.5f) * h / hh), 0, h - 1); // row 0 the bottom
            int bx0 = i * w / hw, bx1 = Math.Max(bx0 + 1, (i + 1) * w / hw), by0 = (hh - 1 - j) * h / hh, by1 = Math.Max(by0 + 1, (hh - j) * h / hh);
            int covered = 0, best = int.MaxValue, bpx = px, bpy = py;
            for (int yy = by0; yy < by1 && yy < h; yy++)
            for (int xx = bx0; xx < bx1 && xx < w; xx++)
            {
                if (cb[(yy * w + xx) * 4 + 3] < 128) continue;
                covered++;
                int dd = (xx - px) * (xx - px) + (yy - py) * (yy - py);
                if (dd < best) { best = dd; bpx = xx; bpy = yy; }
            }
            if (covered < Math.Max(1, (bx1 - bx0) * (by1 - by0) / 20))
            {
                a[at] = 128; a[at + 1] = 128; a[at + 2] = 255; a[at + 3] = 0;
                b[at + 2] = 255;
                empty[j * hw + i] = true;
                continue;
            }
            int q = (bpy * w + bpx) * 4;
            float nx = db[q] / 255f * 2 - 1, ny = db[q + 1] / 255f * 2 - 1, nz = MathF.Sqrt(MathF.Max(0, 1 - nx * nx - ny * ny));
            int id = (int)MathF.Round(db[q + 2] / 255f * 63);
            if (id < 25 || id > 29) id = 28;
            bool glow = id == 29;
            float dif = MathF.Max(0, nx * key.X + ny * key.Y + nz * key.Z);
            float rim = MathF.Pow(Math.Clamp(1 - nz, 0, 1), 3) * Math.Clamp(nx * 0.8f + 0.35f, 0, 1);
            float l = glow ? 0.95f : MathF.Max(0.3f, 0.22f + 0.5f * dif + 0.18f * rim + 0.06f * ny); // (kept below the look's washing toward white: the colonist's own colours read)
            a[at] = U8(nx * 0.5f + 0.5f); a[at + 1] = U8(ny * 0.5f + 0.5f); a[at + 2] = U8(nz * 0.5f + 0.5f); a[at + 3] = (byte)id;
            b[at] = U8(l); b[at + 1] = 128; b[at + 2] = 128; b[at + 3] = 0;
            var col = new Color(cb[q] / 255f, cb[q + 1] / 255f, cb[q + 2] / 255f);
            var body = col.Luminance < 0.22f ? col.Lerp(new Color(0.42f, 0.45f, 0.55f), 0.38f + 1.4f * (0.22f - col.Luminance)) : col; // dark cloth and hair still read
            if (glow) body = col.Lightened(0.25f);
            alb[at] = U8(body.R); alb[at + 1] = U8(body.G); alb[at + 2] = U8(body.B); alb[at + 3] = 255;
        }
        var img = FacePainter.PaintSamples(lk, a, b, z, alb, [0x808080, 0x808080, 0x808080, 0x808080, 0x808080, 0x808080]);
        if (img == null) return null;
        // Clear the cells with nothing in them (each character is two samples each way).
        var (cw, ch) = lk.Cell;
        cw *= lk.EyeX; ch *= lk.EyeX;
        int ow = img.GetWidth(), oh = img.GetHeight();
        var px2 = img.GetData();
        for (int r = 0; r < lk.RowCount; r++)
        for (int k = 0; k < lk.Cols; k++)
        {
            int j0 = hh - 1 - 2 * r, j1 = hh - 2 - 2 * r, i0 = 2 * k, i1 = 2 * k + 1;
            if (!(empty[j0 * hw + i0] && empty[j0 * hw + i1] && empty[j1 * hw + i0] && empty[j1 * hw + i1])) continue;
            for (int y = r * ch; y < (r + 1) * ch && y < oh; y++)
            for (int x = k * cw; x < (k + 1) * cw && x < ow; x++) px2[(y * ow + x) * 4 + 3] = 0;
        }
        // Clear the ground: a pixel as far from it as a glyph's stroke is solid, the antialiased edges between partly clear.
        float br = (ClearBg >> 16 & 255), bgc = (ClearBg >> 8 & 255), bb = (ClearBg & 255);
        for (int q = 0; q < px2.Length; q += 4)
        {
            if (px2[q + 3] == 0) continue;
            float dist = MathF.Max(MathF.Abs(px2[q] - br), MathF.Max(MathF.Abs(px2[q + 1] - bgc), MathF.Abs(px2[q + 2] - bb)));
            px2[q + 3] = (byte)Math.Clamp((int)(dist * 255 / 36), 0, 255);
        }
        return Image.CreateFromData(ow, oh, false, Image.Format.Rgba8, px2);
    }
}
