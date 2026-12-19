using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Colony.Core.Nature;
using Colony.Core.Procedural;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Animal portraits for Inspect (docs/design/wildlife.md, Portraits): each kind's model rendered once, close, off screen
/// (its colours and its surface's turn, as the sprites are baked), then drawn over in dense ASCII the way the item icons
/// are: glyphs packed on a jittered grid, denser and brighter where the light falls (from the top left, a cold moonlit
/// rim behind), each coat its own texture (fur in strokes that follow the form, scales in o's and c's, feathers in v's,
/// a whale's hide in long dashes, a shell in hashes, a jelly in rings), an outline drawn along its edge, glowing parts
/// twinkling. Set in a night scene of the same stuff: grass and stars for the land, drifting water, bubbles and weed for
/// the sea. It breathes, the grass sways, the water moves. The model stays simple; the portrait gives the eye more.
/// </summary>
public static partial class TexArt
{
    /// <summary>A portrait is this wide for its height (the unit of its marks).</summary>
    public const float PortraitAspect = 1.6f;
    private const int PortraitH = 240, PortraitW = (int)(PortraitH * PortraitAspect);

    /// <summary>Turns a portrait can be seen from (Inspect lets the player turn it): one step is 15°.</summary>
    public const int PortraitTurns = 24;
    // Made portraits by kind and turn (kind × PortraitTurns + step); kinds with one under way; each kind's mesh and frame.
    private static readonly Dictionary<int, Sketch> Portraits = new();
    private static readonly HashSet<int> PortraitsPainting = new();
    private static readonly Dictionary<int, ArrayMesh> PortraitMeshes = new();
    private static readonly Dictionary<int, float> PortraitFrames = new();

    /// <summary>A kind's portrait from a turn (<paramref name="step"/> of <see cref="PortraitTurns"/> round from its pose). While
    /// that one is being made (a few frames), the nearest turn already made; null before any is.</summary>
    public static Sketch? Portrait(AnimalKind kind, Node host, int step = 0)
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
        _ => (MathF.Tau * 0.17f, 13f),
    };

    private static async Task Paint(AnimalKind kind, Node host, int step)
    {
        using var doc = JsonDocument.Parse(kind.Look);
        var look = doc.RootElement;
        string plan = look.TryGetProperty("plan", out var p) ? p.GetString() ?? "quadruped" : "quadruped";
        if (!PortraitMeshes.TryGetValue(kind.Index, out var mesh))
            PortraitMeshes[kind.Index] = mesh = AnimalModels.Build(kind, new AnimalModels.Paint(new Shader { Code = AnimalSprites.BakeCode }));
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
        // Framed to fill most of the picture: as big as it is from its pose, never cut off as it turns (the same size from
        // every turn, so turning it doesn't zoom).
        if (!PortraitFrames.TryGetValue(kind.Index, out float size))
        {
            var (px0, px1, py0, py1) = Extent(At(0));
            size = MathF.Max((py1 - py0) * 1.32f, (px1 - px0) * 1.22f / PortraitAspect);
            for (int k = 1; k < PortraitTurns; k += 2)
            {
                var (a0, a1, b0, b1) = Extent(At(k));
                size = MathF.Max(size, MathF.Max((b1 - b0) * 1.12f, (a1 - a0) * 1.04f / PortraitAspect));
            }
            PortraitFrames[kind.Index] = size;
        }
        var basis = At(step);
        var (x0, x1, y0, y1) = Extent(basis);
        var centre = new Vector2((x0 + x1) / 2, (y0 + y1) / 2 - size * 0.06f); // (a little room under it for the ground)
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
        float groundRow = 0.5f + centre.Y / size; // where its feet stand (y = 0 under the model) in the picture
        Portraits[kind.Index * PortraitTurns + step] = PortraitSketch(kind, plan, look, c, d, groundRow);
        PortraitsPainting.Remove(kind.Index);
    }

    private static SubViewport Stage(Node host, ArrayMesh mesh, Basis basis, Vector2 centre, float size, int mode)
    {
        var vp = new SubViewport
        {
            Size = new Vector2I(PortraitW, PortraitH), TransparentBg = true, OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once, RenderTargetClearMode = SubViewport.ClearMode.Always,
            Msaa3D = Viewport.Msaa.Disabled, GuiDisableInput = true,
        };
        vp.AddChild(new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal, Size = size, Near = 0.05f, Far = 40f, Current = true,
            Position = new Vector3(centre.X, centre.Y, 16f),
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

    /// <summary>Glyphs a coat uses, from the darkest band to the brightest (each band picked from at random).</summary>
    private static string[] Ramp(Coat c) => c switch
    {
        Coat.Feather => [".'", ":,v", "v^<", "vVw*", "WM#&"],
        Coat.Scale => [".,", ":oc", "oce", "o0@O", "@0#%"],
        Coat.Slick => [".", "-_.", "-=~", "=~-", "=#%"],
        Coat.Shell => [".", ":=", "=#H", "#H%", "%@#"],
        Coat.Chitin => [".", ":[", "[]=", "#=8", "8#%"],
        Coat.Jelly => [".", ".o", "o0", "oO*", "O@*"],
        _ => [".`'", ":;,", "~-/", "=+*", "#%@"],
    };

    /// <summary>Glyphs that are lines and turn to follow the form.</summary>
    private const string Lines = "-~/\\|_=";

    /// <summary>The marks of a portrait from its renders (c: colours, d: the surface's turn and glows; as the sprites bake).</summary>
    private static Sketch PortraitSketch(AnimalKind kind, string plan, JsonElement look, Image c, Image d, float groundRow)
    {
        int seed = 31;
        foreach (char ch in kind.Id) seed = seed * 37 + ch;
        var b = new B(seed, Colors.White);
        var coat = CoatOf(plan, look);
        string[] ramp = Ramp(coat);
        int w = c.GetWidth(), h = c.GetHeight();
        float A = w / (float)h;
        bool swims = kind.IsAquatic;
        bool breathes = !swims;
        // The light: from the top left and in front; a cold rim from behind to the right (moonlight).
        var key = new Vector3(-0.55f, 0.62f, 0.56f).Normalized();
        var moon = new Color(0.62f, 0.74f, 1f);

        float Alpha(float x, float y)
        {
            int px = (int)(x * h), py = (int)(y * h);
            return px < 0 || py < 0 || px >= w || py >= h ? 0f : c.GetPixel(px, py).A;
        }

        // ---- The animal ----
        const float sp = 1f / 56f;
        var glows = new List<(float, float, float, Color, bool)>();
        var eye = look.TryGetProperty("eye", out var ev) && ev.GetString() is { } eh ? Color.FromHtml(eh) : new Color(0.08f, 0.06f, 0.05f);
        for (float gy = sp * 0.5f; gy < 1f; gy += sp)
        for (float gx = sp * 0.5f; gx < A; gx += sp * 0.62f) // glyphs are taller than wide: closer across
        {
            float x = gx + b.R(-0.3f, 0.3f) * sp * 0.62f, y = gy + b.R(-0.3f, 0.3f) * sp;
            int px = Math.Clamp((int)(x * h), 0, w - 1), py = Math.Clamp((int)(y * h), 0, h - 1);
            var alb = c.GetPixel(px, py);
            bool thin = false;
            if (alb.A < 0.5f)
            {
                // A thin part (an antler, a whisker, a leg seen edge on) between the grid's points: look round the cell.
                bool hit = false;
                for (int k = 0; k < 8 && !hit; k++)
                {
                    float a = k * MathF.PI / 4;
                    int qx = Math.Clamp((int)((x + MathF.Cos(a) * sp * 0.34f) * h), 0, w - 1), qy = Math.Clamp((int)((y + MathF.Sin(a) * sp * 0.45f) * h), 0, h - 1);
                    var q = c.GetPixel(qx, qy);
                    if (q.A < 0.5f) continue;
                    (px, py, alb, hit) = (qx, qy, q, true);
                    x = qx / (float)h;
                    y = qy / (float)h;
                }
                if (!hit) continue;
                thin = true;
            }
            // An eye catches a glint (a glowing one is drawn as a glow below).
            if (MathF.Abs(alb.R - eye.R) + MathF.Abs(alb.G - eye.G) + MathF.Abs(alb.B - eye.B) < 0.06f && d.GetPixel(px, py).B < 0.25f)
            {
                b.G(b.Pick("o@0"), x, y, sp * 1.7f, eye.Luminance < 0.3f ? new Color(0.92f, 0.9f, 0.8f) : eye.Lightened(0.3f), 0, breathes ? Anim.Bob : Anim.Bob, 0, breathes ? 1.8f : 1.1f, breathes ? 0.0035f : 0.012f);
                continue;
            }
            var dat = d.GetPixel(px, py);
            float nx = dat.R * 2 - 1, ny = dat.G * 2 - 1, nz = MathF.Sqrt(MathF.Max(0, 1 - nx * nx - ny * ny));
            bool glow = dat.B > 0.25f;
            float lit = MathF.Max(0, nx * key.X + ny * key.Y + nz * key.Z);
            float rim = MathF.Max(0, nx * 0.75f + ny * 0.35f) * MathF.Pow(1 - nz, 1.6f);
            float l = Math.Clamp(0.08f + 0.92f * lit, 0f, 1f);
            // The edge: where the shape ends within a glyph's reach, an outline along it.
            float e = sp * 0.75f;
            float ax = Alpha(x + e, y) - Alpha(x - e, y), ay = Alpha(x, y + e) - Alpha(x, y - e);
            bool edge = thin || Alpha(x + e, y) < 0.5f || Alpha(x - e, y) < 0.5f || Alpha(x, y + e) < 0.5f || Alpha(x, y - e) < 0.5f;
            var body = alb.Luminance < 0.22f ? alb.Lerp(new Color(0.42f, 0.45f, 0.55f), 0.38f) : alb; // the darkest coats still read
            body = Color.FromHsv(body.H, Math.Min(1f, body.S * 1.3f), body.V); // (richer: glyphs on the dark wash colour out)
            body.A = 1;
            float flow = MathF.Atan2(-ny, nx) + MathF.PI / 2; // along the surface, round its curve
            char g;
            float size = sp * (1.45f + 0.65f * l), rot = b.R(-0.12f, 0.12f);
            Color col;
            if (glow)
            {
                g = b.Pick("*+o@*");
                col = alb.Lightened(0.25f);
                size *= 1.15f;
                b.G(g, x, y, size, col, rot, Anim.Twinkle | (breathes ? Anim.Bob : Anim.None), b.R(0, 6.28f), b.R(1.5f, 3.5f), 0.0035f);
                if (glows.Count < 40 && b.R() < 0.18f) glows.Add((x, y, sp * 2.5f, alb, true));
                continue;
            }
            if (edge)
            {
                float ang = MathF.Atan2(ay, ax) + MathF.PI / 2;
                float facing = Math.Clamp(-(ax * key.X - ay * key.Y), -1f, 1f); // an edge toward the light catches it
                g = MathF.Abs(MathF.Sin(ang)) < 0.38f ? '-' : MathF.Abs(MathF.Cos(ang)) < 0.38f ? '|' : MathF.Sin(ang) * MathF.Cos(ang) > 0 ? '\\' : '/';
                rot = Orient(g, ang);
                col = Sh(body, -0.35f + 0.9f * MathF.Max(l, facing * 0.8f)).Lerp(moon, Math.Clamp(rim * 1.4f, 0, 0.55f));
                col.A = 0.85f;
                b.G(g, x, y, sp * 1.75f, col, rot, breathes ? Anim.Bob : swims ? Anim.Bob : Anim.None, 0, breathes ? 1.8f : 1.1f, breathes ? 0.0035f : 0.012f);
                continue;
            }
            int band = Math.Clamp((int)(l * ramp.Length * 0.999f), 0, ramp.Length - 1);
            g = b.Pick(ramp[band]);
            if (Lines.IndexOf(g) >= 0) rot = Orient(g, flow);
            col = Sh(body, -0.7f + 1.25f * l).Lerp(moon, Math.Clamp(rim * 1.2f, 0, 0.5f));
            col.A = 0.42f + 0.58f * l;
            col = col.Lightened(b.R(-0.06f, 0.06f));
            b.G(g, x, y, size, col, rot, Anim.Bob, 0, breathes ? 1.8f : 1.1f, breathes ? 0.0035f : 0.012f);
        }

        // ---- The scene, behind it ----
        bool Free(float x, float y) => Alpha(x, y) < 0.5f && Alpha(x + sp * 0.6f, y) < 0.5f && Alpha(x - sp * 0.6f, y) < 0.5f;
        if (swims) Water(b, A, groundRow, Free, kind);
        else Land(b, A, groundRow, Free, kind, Alpha);
        foreach (var gl in glows) b.Glow(gl.Item1, gl.Item2, gl.Item3, gl.Item4, gl.Item5);
        return b.Build();
    }

    /// <summary>The colour of a kind's ground (its first land's).</summary>
    private static Color GroundOf(AnimalKind k) => k.Biomes.Length == 0 ? new Color(0.4f, 0.55f, 0.3f) : k.Biomes[0] switch
    {
        Biome.Desert or Biome.Beach => new Color(0.78f, 0.68f, 0.45f),
        Biome.Badlands => new Color(0.72f, 0.45f, 0.3f),
        Biome.Snow or Biome.Tundra => new Color(0.75f, 0.82f, 0.9f),
        Biome.Alpine or Biome.Volcanic => new Color(0.55f, 0.52f, 0.5f),
        Biome.Savanna or Biome.Steppe => new Color(0.72f, 0.66f, 0.38f),
        Biome.Swamp => new Color(0.38f, 0.48f, 0.3f),
        Biome.Jungle => new Color(0.3f, 0.6f, 0.32f),
        Biome.Taiga => new Color(0.35f, 0.5f, 0.38f),
        _ => new Color(0.42f, 0.6f, 0.32f),
    };

    /// <summary>A night on its land: ground in grass strokes (lit round the animal, dark to the edges), its shadow, a line of
    /// far hills and a few stars. A semiaquatic kind stands at the water's edge.</summary>
    private static void Land(B b, float A, float groundRow, Func<float, float, bool> free, AnimalKind k, Func<float, float, float> alpha)
    {
        var ground = GroundOf(k);
        bool snow = ground.B > 0.85f;
        float horizon = Math.Clamp(groundRow - 0.2f, 0.25f, 0.8f);
        float cx = A / 2;
        bool shore = k.Habitat == AnimalHabitat.Semiaquatic;
        float waterline = Math.Min(0.97f, groundRow + 0.07f);
        // Ground: rows further apart toward the front, as a field seen at a slant.
        for (float y = horizon; y < 1f; y += 0.012f + 0.02f * (y - horizon))
        {
            float near = (y - horizon) / (1 - horizon);
            float step = 0.016f + 0.02f * (1 - near);
            for (float x = b.R(0, step); x < A; x += step * b.R(0.7f, 1.3f))
            {
                float yy = y + b.R(-0.004f, 0.004f);
                if (!free(x, yy)) continue;
                // Lit round the animal, falling to dark at the sides and far off.
                float dx = (x - cx) / (A * 0.55f), dy = (yy - groundRow) * 2.4f;
                float light = Math.Clamp(1.1f - MathF.Sqrt(dx * dx + dy * dy), 0f, 1f);
                // Its shadow just under it.
                bool shade = MathF.Abs(yy - groundRow) < 0.035f && alpha(x, groundRow - 0.06f) > 0.5f;
                if (shade) light *= 0.25f;
                if (light < 0.05f && b.R() < 0.6f) continue;
                if (shore && yy > waterline)
                {
                    char wg = b.Pick("~~-=~");
                    var wc = new Color(0.35f, 0.55f, 0.72f).Lightened(light * 0.3f);
                    wc.A = 0.18f + 0.55f * light;
                    b.G(wg, x, yy, 0.022f + 0.012f * near, wc, 0, Anim.Drift, b.R(0, 1), b.R(0.08f, 0.16f), b.R(-0.05f, 0.05f), 0);
                    continue;
                }
                char g = snow ? b.Pick("..'`:") : b.Pick(",'`\".;,'");
                var gc = ground.Darkened(0.35f).Lerp(ground.Lightened(0.15f), light);
                gc.A = 0.08f + 0.5f * light;
                float sz = 0.02f + 0.018f * near;
                bool sways = !snow && near > 0.35f && b.R() < 0.4f;
                b.G(g, x, yy, sz, gc, b.R(-0.25f, 0.25f), sways ? Anim.Sway : Anim.None, b.R(0, 6.28f), b.R(0.8f, 1.6f), 0.8f, 0.006f);
            }
        }
        // Far hills along the horizon, barely there.
        float phase = b.R(0, 10);
        for (float x = 0; x < A; x += 0.018f)
        {
            float hy = horizon - 0.02f - 0.05f * (0.5f + 0.5f * MathF.Sin(x * 3.1f + phase)) * (0.6f + 0.4f * MathF.Sin(x * 7.3f + phase * 2));
            if (!free(x, hy)) continue;
            b.G(b.Pick("_^-~"), x, hy, 0.022f, new Color(0.45f, 0.5f, 0.62f, 0.22f), 0);
        }
        // A few stars.
        for (int i = 0; i < 26; i++)
        {
            float x = b.R(0, A), y = b.R(0.02f, horizon - 0.1f);
            if (!free(x, y)) continue;
            b.G(b.Pick("..'+*"), x, y, b.R(0.016f, 0.026f), new Color(0.75f, 0.82f, 1f, b.R(0.25f, 0.6f)), 0, Anim.Twinkle, b.R(0, 6.28f), b.R(0.6f, 2f));
        }
    }

    /// <summary>Draws a portrait in a box (on its own night: a dark plate, whatever the theme), animated; while it is still
    /// being made, the plate alone.</summary>
    public static void DrawPortrait(CanvasItem ci, AnimalKind kind, Rect2 box, double time, Node host, int step = 0)
    {
        GlyphDraw.Round(ci, box, new Color(0.035f, 0.04f, 0.06f), 6);
        if (Portrait(kind, host, step) is not { } sk) return;
        float side = MathF.Min(box.Size.Y, box.Size.X / PortraitAspect);
        var o = box.Position + new Vector2((box.Size.X - side * PortraitAspect) / 2, (box.Size.Y - side) / 2);
        DrawSketch(ci, sk, o, side, time, animate: true);
    }

    /// <summary>The water it swims in: drifting ripples paler toward the light above, shafts of it slanting down, bubbles
    /// rising, weed swaying up from a sandy floor.</summary>
    private static void Water(B b, float A, float groundRow, Func<float, float, bool> free, AnimalKind k)
    {
        bool sea = Array.IndexOf(k.Biomes, Biome.Sea) >= 0;
        var deep = sea ? new Color(0.16f, 0.3f, 0.5f) : new Color(0.2f, 0.36f, 0.36f);
        var shallow = sea ? new Color(0.45f, 0.72f, 0.88f) : new Color(0.5f, 0.72f, 0.62f);
        float floor = Math.Clamp(groundRow + 0.04f, 0.82f, 0.97f);
        for (float y = 0.02f; y < floor; y += 0.024f)
        {
            float up = 1 - y; // light from the surface
            for (float x = b.R(0, 0.03f); x < A; x += b.R(0.028f, 0.05f))
            {
                if (!free(x, y)) continue;
                // Shafts of light slanting down from the surface.
                float shaft = MathF.Max(0, MathF.Sin((x - y * 0.45f) * 9f + 1.3f)) * MathF.Max(0, MathF.Sin((x - y * 0.45f) * 3.1f));
                float light = Math.Clamp(0.15f + 0.55f * up * up + 0.35f * shaft * up, 0, 1);
                if (b.R() > 0.35f + 0.6f * light) continue;
                var col = deep.Lerp(shallow, light);
                col.A = 0.1f + 0.5f * light;
                b.G(b.Pick("~-~~=-"), x, y, b.R(0.018f, 0.028f), col, 0, Anim.Drift, b.R(0, 1), b.R(0.05f, 0.12f), b.R(0.03f, 0.08f) * (b.R() < 0.5f ? -1 : 1), 0);
            }
        }
        // Bubbles going up.
        for (int i = 0; i < 18; i++)
        {
            float x = b.R(0, A), y = b.R(0.3f, floor);
            b.G(b.Pick("o°.oO"), x, y, b.R(0.016f, 0.03f), shallow with { A = 0.55f }, 0, Anim.Drift, b.R(0, 1), b.R(0.12f, 0.3f), b.R(-0.02f, 0.02f), -b.R(0.25f, 0.5f));
        }
        // The floor, and weed rising from it.
        for (float x = b.R(0, 0.02f); x < A; x += b.R(0.014f, 0.026f))
        {
            float y = floor + b.R(0, 1 - floor);
            if (!free(x, y)) continue;
            var sand = (sea ? new Color(0.72f, 0.66f, 0.5f) : new Color(0.45f, 0.42f, 0.32f)).Darkened(0.35f);
            sand.A = 0.35f + 0.3f * b.R();
            b.G(b.Pick(".,_:'"), x, y, 0.02f, sand, 0);
        }
        int weeds = 3 + (int)(b.R() * 4);
        for (int i = 0; i < weeds; i++)
        {
            float x = b.R(0.05f, A - 0.05f), tall = b.R(0.15f, 0.4f), phase = b.R(0, 6.28f);
            var weed = sea ? new Color(0.35f, 0.6f, 0.45f) : new Color(0.4f, 0.62f, 0.3f);
            for (float t = 0; t < tall; t += 0.024f)
            {
                float y = floor - t;
                if (!free(x, y)) continue;
                weed.A = 0.35f + 0.35f * (1 - t / tall);
                b.G(b.Pick("()|{}"), x, y, 0.026f, weed, 0, Anim.Sway, phase + t * 3, 1.1f, t / tall, 0.02f);
            }
        }
    }
}

/// <summary>An animal's portrait in Inspect (<see cref="TexArt.Portrait"/>): as wide as the panel, a dozen rows tall, alive.</summary>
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
        MouseEntered += () => _hover = true;
        MouseExited += () => _hover = false;
    }
    public AnimalPortrait() : this(Animals.All[0]) { }

    public override Vector2 _GetMinimumSize() => new(Cw * 24, Ch * 12);

    /// <summary>The turn step it is seen from now.</summary>
    private int Step => (int)MathF.Round(Turned.GetValueOrDefault(_kind.Index) / (MathF.Tau / TexArt.PortraitTurns));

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
        _next = now + 1 / 30.0;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var box = new Rect2(Vector2.Zero, Size);
        TexArt.DrawPortrait(this, _kind, box, Time.GetTicksMsec() / 1000.0, this, Step);
        // A quiet hint that it turns (brighter while the mouse is on it).
        const string hint = "◄ drag to turn ►";
        var col = Tok(_hover || _dragKind == _kind.Index ? "dim" : "faint");
        col.A *= _hover || _dragKind == _kind.Index ? 0.9f : 0.45f;
        GlyphDraw.Text(this, hint, new Vector2(Size.X - (hint.Length + 1) * Cw, Size.Y - Ch * 1.15f), hint.Length * Cw + 2, col);
    }
}

/// <summary>Dev view (<c>--portraits[=FROM-TO | ID,ID...]</c>): animal portraits in a grid, animated and named, for judging the
/// art (all of them by default: they come in over a few frames, as each is rendered).</summary>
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
        _next = now + 1 / 30.0;
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), GlyphTheme.Tok("bg"));
        if (_kinds.Count == 0) return;
        int cols = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(_kinds.Count * Size.X / Size.Y / TexArt.PortraitAspect)));
        int rows = (_kinds.Count + cols - 1) / cols;
        float w = Size.X / cols, h = Size.Y / rows;
        double time = Time.GetTicksMsec() / 1000.0;
        int fs = Math.Max(9, (int)(h * 0.07f));
        for (int i = 0; i < _kinds.Count; i++)
        {
            float x = i % cols * w, y = i / cols * h;
            TexArt.DrawPortrait(this, _kinds[i], new Rect2(x + 3, y + 3, w - 6, h - fs * 1.5f - 4), time, this, Step);
            DrawString(GlyphTheme.Regular, new Vector2(x, y + h - fs * 0.35f), _kinds[i].Name, HorizontalAlignment.Center, w, fs, GlyphTheme.Tok("dim"));
        }
    }
}
