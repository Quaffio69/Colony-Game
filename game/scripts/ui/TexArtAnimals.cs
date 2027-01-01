using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Colony.Core.Nature;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Animal portraits for Inspect (docs/design/wildlife.md, Portraits): each kind's model rendered once, close, off screen
/// (its colours and its surface's turn, as the sprites are baked), then drawn in characters by the same look as the faces
/// (<see cref="FacePainter.PaintSamples"/>, the portrait handoff's look): the render stands in for the head pass, each
/// coat read with its own set of characters (fur and feathers as hair, shells and chitin as metal, scales as cloth, hides
/// as skin), glowing parts bright, the eyes as eyes.
/// </summary>
public static partial class TexArt
{
    /// <summary>A portrait is this wide for its height.</summary>
    public const float PortraitAspect = 1.6f;
    private const int PortraitH = 240, PortraitW = (int)(PortraitH * PortraitAspect);
    /// <summary>Renders are this many times finer than the portrait's own size, so a thin part (a wing or a leg seen edge-on,
    /// a narrow neck) still covers pixels in every sample's block instead of falling between them.</summary>
    private const int RenderScale = 4;

    /// <summary>The look animals are drawn in: the faces' own, framed wide and with no eye pass.</summary>
    private static readonly FacePainter.Look AnimalLook = new() { Cols = 64, Rows = 30, EyeX = 1 };

    /// <summary>Turns a portrait can be seen from (Inspect lets the player turn it): one step is 15°.</summary>
    public const int PortraitTurns = 24;
    // Made portraits by kind and turn (kind × PortraitTurns + step); kinds with one under way; each kind's mesh and frame.
    private static readonly Dictionary<int, ImageTexture> Portraits = new();
    private static readonly HashSet<int> PortraitsPainting = new();
    private static readonly Dictionary<int, ArrayMesh> PortraitMeshes = new();
    private static readonly Dictionary<int, float> PortraitFrames = new();

    /// <summary>A kind's portrait from a turn (<paramref name="step"/> of <see cref="PortraitTurns"/> round from its pose). While
    /// that one is being made (a few frames), the nearest turn already made; null before any is.</summary>
    public static ImageTexture? Portrait(AnimalKind kind, Node host, int step = 0)
    {
        step = (step % PortraitTurns + PortraitTurns) % PortraitTurns;
        int key = kind.Index * PortraitTurns;
        if (Portraits.TryGetValue(key + step, out var s)) return s;
        if (DisplayServer.GetName() != "headless" && PortraitsPainting.Add(kind.Index)) _ = Paint(kind, host, step);
        for (int d = 1; d <= PortraitTurns / 2; d++)
        {
            if (Portraits.TryGetValue(key + (step + d) % PortraitTurns, out s)) return s;
            if (Portraits.TryGetValue(key + (step - d + PortraitTurns) % PortraitTurns, out s)) return s;
        }
        return null;
    }

    private enum Coat : byte { Fur, Feather, Scale, Slick, Shell, Chitin, Jelly }

    /// <summary>How a kind is posed for its portrait: the turn round it (radians from its front) and the view's height.</summary>
    private static (float Turn, float Height) Pose(string plan, AnimalKind k) => plan switch
    {
        "jelly" or "squid" when k.Look.Contains("\"octopus\"") || plan == "jelly" => (MathF.Tau * 0.14f, 18f),
        "fish" or "whale" or "serpent" or "squid" or "ray" => (MathF.Tau * 0.21f, plan == "ray" ? 32f : 9f),
        "bird" when System.Text.RegularExpressions.Regex.IsMatch(k.Look, "\"spread\"\\s*:\\s*true") => (MathF.Tau * 0.08f, 52f), // wings spread: seen from well above, so from every turn they read as wings, never a streak seen edge-on
        _ when k.Flies => (MathF.Tau * 0.12f, 34f), // other fliers (a griffin, a drake, a bat): from high enough that the wings read
        _ => (MathF.Tau * 0.17f, 13f),
    };

    private static async Task Paint(AnimalKind kind, Node host, int step)
    {
        using var doc = JsonDocument.Parse(kind.Look);
        var look = doc.RootElement;
        string plan = look.TryGetProperty("plan", out var p) ? p.GetString() ?? "quadruped" : "quadruped";
        if (!PortraitMeshes.TryGetValue(kind.Index, out var mesh))
            PortraitMeshes[kind.Index] = mesh = AnimalModels.Build(kind, new AnimalModels.Paint(new Shader { Code = AnimalSprites.BakeCode.Replace("cull_back", "cull_disabled") }));
        var (turn, height) = Pose(plan, kind);
        Basis At(int k) => new Basis(Vector3.Right, Mathf.DegToRad(height)) * new Basis(Vector3.Up, -(turn + k * MathF.Tau / PortraitTurns) - Mathf.Pi / 2);
        // Its extent as the camera sees it from a turn.
        (float X0, float X1, float Y0, float Y1) Extent(Basis basis)
        {
            float x0 = 1e9f, x1 = -1e9f, y0 = 1e9f, y1 = -1e9f;
            for (int s = 0; s < mesh.GetSurfaceCount(); s++)
                foreach (var v in mesh.SurfaceGetArrays(s)[(int)Mesh.ArrayType.Vertex].AsVector3Array())
                {
                    var q = basis * v;
                    x0 = MathF.Min(x0, q.X); x1 = MathF.Max(x1, q.X); y0 = MathF.Min(y0, q.Y); y1 = MathF.Max(y1, q.Y);
                }
            return (x0, x1, y0, y1);
        }
        // Framed to fill most of the picture: as big as it is from its pose, never cut off as it turns. A turn that shows it
        // narrower (a long beast seen end-on) closes in on it, down to 0.6 of the widest frame, so it never shrinks to a speck.
        if (!PortraitFrames.TryGetValue(kind.Index, out float size))
        {
            var (px0, px1, py0, py1) = Extent(At(0));
            size = MathF.Max((py1 - py0) * 1.22f, (px1 - px0) * 1.14f / PortraitAspect);
            for (int k = 1; k < PortraitTurns; k += 2)
            {
                var (a0, a1, b0, b1) = Extent(At(k));
                size = MathF.Max(size, MathF.Max((b1 - b0) * 1.08f, (a1 - a0) * 1.02f / PortraitAspect));
            }
            PortraitFrames[kind.Index] = size;
        }
        var basis = At(step);
        var (x0, x1, y0, y1) = Extent(basis);
        var centre = new Vector2((x0 + x1) / 2, (y0 + y1) / 2);
        size = Math.Clamp(MathF.Max((y1 - y0) * 1.14f, (x1 - x0) * 1.08f / PortraitAspect), size * 0.6f, size);
        var colour = Stage(host, mesh, basis, centre, size, 0);
        var data = Stage(host, mesh, basis, centre, size, 1);
        for (int i = 0; i < 3; i++) await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var c = colour.GetTexture().GetImage();
        var d = data.GetTexture().GetImage();
        colour.QueueFree();
        data.QueueFree();
        if (c == null || d == null || c.IsEmpty() || d.IsEmpty()) { PortraitsPainting.Remove(kind.Index); return; }
        c.Convert(Image.Format.Rgba8);
        d.Convert(Image.Format.Rgba8);
        var img = Drawn(plan, look, c, d);
        if (img != null)
        {
            img.GenerateMipmaps();
            Portraits[kind.Index * PortraitTurns + step] = ImageTexture.CreateFromImage(img);
        }
        PortraitsPainting.Remove(kind.Index);
    }

    private static SubViewport Stage(Node host, ArrayMesh mesh, Basis basis, Vector2 centre, float size, int mode)
    {
        var vp = new SubViewport
        {
            Size = new Vector2I(PortraitW * RenderScale, PortraitH * RenderScale), TransparentBg = true, OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once, RenderTargetClearMode = SubViewport.ClearMode.Always,
            Msaa3D = Viewport.Msaa.Disabled, GuiDisableInput = true,
        };
        vp.AddChild(new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal, Size = size, Near = 0.05f, Far = 400f, Current = true,
            Position = new Vector3(centre.X, centre.Y, 200f), // (far back: the greatest beasts are never cut by the near plane)
        });
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh, InstanceCount = 1 };
        mm.SetInstanceTransform(0, new Transform3D(basis, Vector3.Zero));
        mm.SetInstanceCustomData(0, new Color(mode, 0, 0, 0));
        vp.AddChild(new MultiMeshInstance3D { Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        host.AddChild(vp);
        return vp;
    }

    private static Coat CoatOf(string plan, JsonElement look)
    {
        if (look.TryGetProperty("coat", out var c) && Enum.TryParse<Coat>(c.GetString(), true, out var coat)) return coat;
        return plan switch
        {
            "bird" => Coat.Feather,
            "lizard" or "fish" or "serpent" => Coat.Scale,
            "whale" or "pinniped" or "squid" or "ray" => Coat.Slick,
            "shell" => Coat.Shell,
            "scorpion" or "crab" => Coat.Chitin,
            "jelly" => Coat.Jelly,
            _ => Coat.Fur,
        };
    }

    /// <summary>
    /// The portrait drawn from its renders (c: colours, d: the surface's turn and glows): sampled two to a character each
    /// way into what the head pass would write (normal and material, light, the eye zone), the material by its coat, lit
    /// by the faces' own light from the top left, then handed to the look.
    /// </summary>
    private static Image? Drawn(string plan, JsonElement look, Image c, Image d)
    {
        var lk = AnimalLook;
        int hw = lk.Cols * 2, hh = lk.RowCount * 2;
        int w = c.GetWidth(), h = c.GetHeight();
        byte[] cb = c.GetData(), db = d.GetData(); // (read as bytes: the render is large, and pixel calls are slow)
        var coat = CoatOf(plan, look);
        float mat = coat switch { Coat.Fur or Coat.Feather => 26, Coat.Shell or Coat.Chitin => 27, Coat.Scale => 28, _ => 25 };
        var eye = look.TryGetProperty("eye", out var ev) && ev.GetString() is { } eh ? Color.FromHtml(eh) : new Color(0.08f, 0.06f, 0.05f);
        var key = new Vector3(-0.62f, 0.62f, 0.62f).Normalized();
        byte[] a = new byte[hw * hh * 4], b = new byte[hw * hh * 4], z = new byte[hw * hh * 4], alb = new byte[hw * hh * 4];
        static byte U8(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255), 0, 255);
        for (int j = 0; j < hh; j++)
        for (int i = 0; i < hw; i++)
        {
            int at = (j * hw + i) * 4;
            int px = Math.Clamp((int)((i + 0.5f) * w / hw), 0, w - 1), py = Math.Clamp((int)((hh - 1 - j + 0.5f) * h / hh), 0, h - 1); // row 0 the bottom
            z[at + 3] = 255;
            // The sample's block of the (finer) render: drawn where enough of it is covered, from its centre's pixel or, where the
            // centre misses, the covered pixel nearest it. So thin parts (a tail's root, a leg, a wing seen edge-on) never fall
            // between samples and break off as scattered fragments as the portrait turns, and a stray corner of a pixel doesn't
            // bloat the outline.
            int bx0 = i * w / hw, bx1 = Math.Max(bx0 + 1, (i + 1) * w / hw), by0 = (hh - 1 - j) * h / hh, by1 = Math.Max(by0 + 1, (hh - j) * h / hh);
            int covered = 0, best = int.MaxValue, bpx = px, bpy = py;
            for (int yy = by0; yy < by1; yy++)
            for (int xx = bx0; xx < bx1; xx++)
            {
                if (cb[((yy < h ? yy : h - 1) * w + (xx < w ? xx : w - 1)) * 4 + 3] < 128) continue;
                covered++;
                int dd = (xx - px) * (xx - px) + (yy - py) * (yy - py);
                if (dd < best) { best = dd; bpx = Math.Min(xx, w - 1); bpy = Math.Min(yy, h - 1); }
            }
            int need = Math.Max(1, (bx1 - bx0) * (by1 - by0) / 24);
            px = bpx; py = bpy;
            int ci = (py * w + px) * 4;
            var col = new Color(cb[ci] / 255f, cb[ci + 1] / 255f, cb[ci + 2] / 255f, cb[ci + 3] / 255f);
            if (covered < need)
            {
                a[at] = 128; a[at + 1] = 128; a[at + 2] = 255; a[at + 3] = 0;
                b[at + 2] = 255;
                continue;
            }
            var dat = new Color(db[ci] / 255f, db[ci + 1] / 255f, db[ci + 2] / 255f, db[ci + 3] / 255f);
            float nx = dat.R * 2 - 1, ny = dat.G * 2 - 1, nz = MathF.Sqrt(MathF.Max(0, 1 - nx * nx - ny * ny));
            bool glow = dat.B > 0.25f;
            bool isEye = !glow && MathF.Abs(col.R - eye.R) + MathF.Abs(col.G - eye.G) + MathF.Abs(col.B - eye.B) < 0.06f;
            float dif = MathF.Max(0, nx * key.X + ny * key.Y + nz * key.Z);
            float rim = MathF.Pow(Math.Clamp(1 - nz, 0, 1), 3) * Math.Clamp(nx * 0.8f + 0.35f, 0, 1);
            float l = glow ? 0.95f : MathF.Max(0.34f, 0.20f + 0.80f * dif + 0.30f * rim + 0.08f * ny); // (a floor: the side away from the light stays drawn, not lost in the ground)
            float id = glow ? 29 : isEye ? 13 : mat;
            a[at] = U8(nx * 0.5f + 0.5f); a[at + 1] = U8(ny * 0.5f + 0.5f); a[at + 2] = U8(nz * 0.5f + 0.5f); a[at + 3] = (byte)id;
            b[at] = U8(l); b[at + 1] = 128; b[at + 2] = 128; b[at + 3] = 0;
            var body = col.Luminance < 0.22f ? col.Lerp(new Color(0.42f, 0.45f, 0.55f), 0.38f + 1.4f * (0.22f - col.Luminance)) : col; // the darkest coats still read (the darker, the more lifted)
            if (glow) body = col.Lightened(0.25f);
            alb[at] = U8(body.R); alb[at + 1] = U8(body.G); alb[at + 2] = U8(body.B); alb[at + 3] = 255;
        }
        return FacePainter.PaintSamples(lk, a, b, z, alb, [0x808080, 0x808080, 0x808080, 0x808080, 0x808080, 0x808080]);
    }


    /// <summary>
    /// Dev check (<c>--portrait-sheet=PATH</c>, with <c>--sheet-animals=FROM-TO</c> and <c>--sheet-turns=N</c>): living animals'
    /// portraits from every side, one row a kind, saved as one PNG, then the game quits.
    /// </summary>
    public static async Task PortraitSheet(Node host, string path)
    {
        var all = Animals.All;
        int from = 0, to = all.Count - 1;
        if (Main.Arg("--sheet-animals") is { } r && r.Split('-') is { Length: 2 } ft) { from = int.Parse(ft[0]); to = Math.Min(to, int.Parse(ft[1])); }
        int turns = Main.Arg("--sheet-turns") is { } nt ? int.Parse(nt) : 8;
        const int tw = 192, th = 120;
        var sheet = Image.CreateEmpty(tw * turns, th * (to - from + 1), false, Image.Format.Rgba8);
        for (int k = from; k <= to; k++)
        {
            var kind = all[k];
            for (int t = 0; t < turns; t++)
            {
                int step = t * PortraitTurns / turns;
                PortraitsPainting.Add(kind.Index);
                await Paint(kind, host, step);
                if (!Portraits.TryGetValue(kind.Index * PortraitTurns + step, out var tex)) continue;
                var img = tex.GetImage();
                img.Convert(Image.Format.Rgba8);
                img.Resize(tw, th, Image.Interpolation.Bilinear);
                sheet.BlitRect(img, new Rect2I(0, 0, tw, th), new Vector2I(t * tw, (k - from) * th));
            }
            GD.Print($"portrait-sheet: row {k - from} = {k} {kind.Id}");
        }
        sheet.SavePng(path);
        GD.Print($"portrait-sheet: saved {path}");
        host.GetTree().Quit();
    }

    /// <summary>Draws a portrait in a box, fitted and held to the box's left (where the panel's text starts: a wide panel
    /// running off the screen never carries it out of sight), on the look's ground; while it is still being made, the ground
    /// alone. Returns where it went.</summary>
    public static Rect2 DrawPortrait(CanvasItem ci, AnimalKind kind, Rect2 box, Node host, int step = 0)
    {
        var bg = AnimalLook.Bg;
        float s = MathF.Min(box.Size.X / PortraitW, box.Size.Y / PortraitH);
        if (s >= 1) s = MathF.Floor(s);
        var size = (new Vector2(PortraitW, PortraitH) * s).Round();
        var at = new Rect2((box.Position + new Vector2(0, (box.Size.Y - size.Y) / 2)).Round(), size);
        GlyphDraw.Round(ci, at, new Color((bg >> 16 & 255) / 255f, (bg >> 8 & 255) / 255f, (bg & 255) / 255f), 6);
        if (Portrait(kind, host, step) is { } tex) ci.DrawTextureRect(tex, at, false);
        return at;
    }
}

/// <summary>An animal's portrait in Inspect (<see cref="TexArt.Portrait"/>): as wide as the panel, a dozen rows tall.</summary>
public partial class AnimalPortrait : GlyphControl
{
    private readonly AnimalKind _kind;
    private double _next;
    private bool _hover;

    // The turn of each kind's portrait (radians), and the drag under way: kept apart from the control, which Inspect
    // rebuilds every tick (a drag carries on in the new one).
    private static readonly Dictionary<int, float> Turned = new();
    private static int _dragKind = -1;
    private static float _dragX;
    /// <summary>Radians a pixel of drag turns it.</summary>
    private const float TurnPerPixel = 0.012f;

    public AnimalPortrait(AnimalKind kind)
    {
        _kind = kind;
        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = CursorShape.Drag;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SetMeta(GlyphWindow.HoldsTip, true); // Inspect holds its rebuild while the mouse is on it
        MouseEntered += () => _hover = true;
        MouseExited += () => _hover = false;
    }
    public AnimalPortrait() : this(Animals.All[0]) { }

    public override Vector2 _GetMinimumSize() => new(Cw * 24, Ch * 12);

    /// <summary>The turn step it is seen from now.</summary>
    private int Step => (int)MathF.Round(Turned.GetValueOrDefault(_kind.Index) / (MathF.Tau / TexArt.PortraitTurns)) + PortraitGallery.Step; // (--portrait-turn: a dev check starts turned)

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } mb) return;
        if (mb.DoubleClick) Turned.Remove(_kind.Index); // back to its pose
        else
        {
            _dragKind = _kind.Index;
            _dragX = mb.GlobalPosition.X;
        }
        AcceptEvent();
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        if (_dragKind == _kind.Index)
        {
            if (!Input.IsMouseButtonPressed(MouseButton.Left)) _dragKind = -1;
            else
            {
                float x = GetGlobalMousePosition().X;
                // Grabbed and pulled: drag right and the side toward you goes right.
                Turned[_kind.Index] = Turned.GetValueOrDefault(_kind.Index) - (x - _dragX) * TurnPerPixel;
                _dragX = x;
            }
        }
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _next) return;
        _next = now + 1 / 15.0; // (a turn under way comes in over a few frames)
        QueueRedraw();
    }

    public override void _Draw()
    {
        var box = new Rect2(Vector2.Zero, Size);
        TextureFilter = FaceArt.Filter(TexArt.Portrait(_kind, this, Step), Size);
        var at = TexArt.DrawPortrait(this, _kind, box, this, Step);
        // A quiet hint that it turns (brighter while the mouse is on it).
        const string hint = "◄ drag to turn ►";
        var col = Tok(_hover || _dragKind == _kind.Index ? "dim" : "faint");
        col.A *= _hover || _dragKind == _kind.Index ? 0.9f : 0.45f;
        GlyphDraw.Text(this, hint, new Vector2(at.End.X - (hint.Length + 1) * Cw, at.End.Y - Ch * 1.15f), hint.Length * Cw + 2, col);
    }
}

/// <summary>Dev view (<c>--portraits[=FROM-TO | ID,ID...]</c>): animal portraits in a grid, named, for judging the art (all of
/// them by default: they come in over a few frames, as each is rendered).</summary>
public partial class PortraitGallery : Control
{
    private readonly List<AnimalKind> _kinds = new();
    private double _next;

    /// <summary>The turn step every portrait is shown from (<c>--portrait-turn=N</c>, a check of turning them).</summary>
    public static int Step;
    public PortraitGallery(string spec)
    {
        var all = Animals.All;
        if (spec.Contains('-') && spec.Split('-') is { Length: 2 } r && int.TryParse(r[0], out int a) && int.TryParse(r[1], out int b))
        {
            for (int i = Math.Max(0, a); i <= Math.Min(all.Count - 1, b); i++) _kinds.Add(all[i]);
        }
        else
            foreach (var k in all)
                if (spec.Length == 0 || Array.IndexOf(spec.Split(','), k.Id) >= 0) _kinds.Add(k);
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
    }
    public PortraitGallery() : this("") { }

    public override void _Process(double delta)
    {
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _next) return;
        _next = now + 1 / 10.0;
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), GlyphTheme.Tok("bg"));
        if (_kinds.Count == 0) return;
        int cols = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(_kinds.Count * Size.X / Size.Y / TexArt.PortraitAspect)));
        int rows = (_kinds.Count + cols - 1) / cols;
        float w = Size.X / cols, h = Size.Y / rows;
        int fs = Math.Max(9, (int)(h * 0.07f));
        var box = new Vector2(w - 6, h - fs * 1.5f - 4);
        TextureFilter = TexArt.Portrait(_kinds[0], this, Step) is { } t ? FaceArt.Filter(t, box) : TextureFilterEnum.Nearest;
        for (int i = 0; i < _kinds.Count; i++)
        {
            float x = i % cols * w, y = i / cols * h;
            TexArt.DrawPortrait(this, _kinds[i], new Rect2(x + 3, y + 3, box.X, box.Y), this, Step);
            DrawString(GlyphTheme.Regular, new Vector2(x, y + h - fs * 0.35f), _kinds[i].Name, HorizontalAlignment.Center, w, fs, GlyphTheme.Tok("dim"));
        }
    }
}
