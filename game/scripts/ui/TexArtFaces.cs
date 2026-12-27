using System;
using System.Collections.Generic;
using Colony.Core.Agents;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Colonists' faces (docs/design/people.md, Faces) as an ASCII shader with free strokes over it. Most of the picture
/// (skin, clothes, the mass of hair, the night behind) is a texture: one fine grid of upright glyphs for the whole
/// portrait, each cell the ramp's glyph for the light there (denser where lit, from the top left), dithered, in the
/// part's colour lit or shaded; sleek and wet skin catches a passing sheen. Over it, placed freely, sized and turned:
/// eyes (lashes, iris, glint; an alien's glossy dark almonds), brows, nose shadows, mouths, hair and beard strands
/// that follow their fall and sway, braids plaited, moustaches, scars and runes, antennae and gills that wave. Each race
/// sits on its own night (embers, stars, bubbles). One sketch per face and clothes colour (cached), drawn by
/// <see cref="DrawSketch"/>.
/// </summary>
public static partial class TexArt
{
    private static readonly Dictionary<(ulong, string, bool, uint), Sketch> FaceCache = new();

    /// <summary>A face's portrait in clothes of a colour: a unit square, the bust filling it.</summary>
    public static Sketch FaceSketch(in Face face, Color clothes)
    {
        uint rgb = (uint)(clothes.R8 << 16 | clothes.G8 << 8 | clothes.B8);
        var key = (face.Genes, face.Look, face.Child, rgb);
        if (FaceCache.TryGetValue(key, out var s)) return s;
        if (FaceCache.Count > 512) FaceCache.Clear();
        var f = face;
        var b = new B(unchecked((int)(f.Genes ^ (f.Genes >> 29))) ^ f.Look.Length * 7919, Colors.White);
        var cloth = clothes.Luminance < 0.16f ? clothes.Lerp(new Color(0.5f, 0.52f, 0.58f), 0.3f) : clothes;
        if (f.Alien) AlienFace(b, f, cloth);
        else if (f.Kaijin) KaijinFace(b, f, cloth);
        else DwarfFace(b, f, cloth);
        s = b.Build();
        s.Plate = f.Alien ? new Color(0.035f, 0.04f, 0.085f) : f.Kaijin ? new Color(0.02f, 0.06f, 0.075f) : new Color(0.075f, 0.052f, 0.04f);
        return FaceCache[key] = s;
    }

    // ---- Shapes and textures for faces -------------------------------------------------------------------------------

    /// <summary>A head: a superellipse (<c>p</c> 2 round, higher squarer), narrowing toward the chin by <c>taper</c>, with
    /// a notch at the crown (a heart-shaped head); <c>grow</c> swells it all round (hair over it).</summary>
    private sealed class HeadShape : Shape
    {
        public readonly float Cx, Cy, Rx, Ry, P, Taper, Notch;
        public HeadShape(float cx, float cy, float rx, float ry, float p = 2, float taper = 0, float notch = 0, float grow = 0)
        {
            Cx = cx; Cy = cy; Rx = rx + grow; Ry = ry + grow; P = p; Taper = taper; Notch = notch;
            X0 = cx - Rx * (1 + taper) - 0.01f; X1 = cx + Rx * (1 + taper) + 0.01f; Y0 = cy - Ry; Y1 = cy + Ry;
        }
        /// <summary>Half its width at a height.</summary>
        public float HalfW(float y)
        {
            float ny = (y - Cy) / Ry;
            if (ny <= -1 || ny >= 1) return 0;
            return Rx * (1 - Taper * ny) * MathF.Pow(1 - MathF.Pow(MathF.Abs(ny), P), 1 / P);
        }
        public override bool In(float x, float y)
        {
            float dx = x - Cx;
            if (MathF.Abs(dx) > HalfW(y)) return false;
            return Notch <= 0 || y > Cy - Ry + Notch - MathF.Abs(dx) * 1.3f;
        }
        public override float Light(float x, float y)
        {
            float ny = Math.Clamp((y - Cy) / Ry, -1f, 1f);
            float hw = MathF.Max(0.001f, Rx * (1 - Taper * ny));
            return Sphere(Math.Clamp((x - Cx) / hw, -1f, 1f) * 0.94f, ny * 0.94f);
        }
    }

    private static Color Rgb(FaceTrait t) => Hex(t.Rgb);

    /// <summary>Hair: strands along a flow (radians at a point), varied in shade, swaying by how far they hang
    /// (<paramref name="weight"/> 0 at the root, 1 at the tips). Not oriented: curls, turned at random.</summary>
    private static Tex HairTex(B b, Color c, Func<float, float, float> flow, Func<float, float, float> weight, string glyphs = "|/\\|!",
        float size = 0.062f, float vary = 0.24f, float sway = 0.004f, bool orient = true, float alpha = 1f) =>
        (x, y, l) =>
        {
            char g = b.Pick(glyphs);
            float rot = orient ? Orient(g, flow(x, y)) + b.R(-0.14f, 0.14f) : b.R(-0.7f, 0.7f);
            b.G(g, x, y, size * b.R(0.85f, 1.2f), Sh(c, l * 0.75f + b.R(-vary, vary)) with { A = alpha }, rot, Anim.Sway, b.R(0, 6.28f),
                1.1f + b.R(0, 0.5f), Math.Clamp(weight(x, y), 0, 1), sway);
        };

    /// <summary>Shoulders and chest under a neck at (cx, top): wide as <paramref name="half"/> each way, the shoulders falling away.</summary>
    private static Fn Bust(float cx, float top, float half) =>
        new(cx - half - 0.02f, top, cx + half + 0.02f, 1.0f,
            (x, y) =>
            {
                float u = (x - cx) / half, au = MathF.Abs(u);
                return au < 1 && y > top + u * u * 0.1f + (au > 0.78f ? (au - 0.78f) * 0.7f : 0);
            },
            (x, y) => Sphere(Math.Clamp((x - cx) / half, -1f, 1f) * 0.85f, Math.Clamp((y - top - 0.14f) / 0.18f, -1f, 1f) * 0.7f));

    // ---- The shader: most of a face is a texture of upright glyphs on one grid, chosen by the light ----------------------

    /// <summary>The portrait's grid: a cell's width and height (in the unit square), a monospace glyph's proportions.</summary>
    private const float CellW = 0.0182f, CellH = 0.0315f;

    /// <summary>Ramps from shadow to light (denser glyphs brighter on the dark).</summary>
    private const string SkinRamp = ".:-=+*#%", ClothRamp = ".,:;=≡#", HairRamp = ".:;!|", BackRamp = "   ..·";

    /// <summary>
    /// Shades a shape as an ASCII shader does: every cell of the portrait's grid inside it (and not already taken by a
    /// shape before it) gets the ramp's glyph for the light there, upright, in the colour lit or shaded. One grid for the
    /// whole portrait, so neighbouring parts meet cell to cell. <paramref name="sheen"/> of the cells catch a passing
    /// sheen (wet or sleek skin).
    /// </summary>
    private static void Shade(B b, Shape sh, Func<float, float, Color> col, string ramp, float lift = 0, float contrast = 1, float sheen = 0,
        float alpha = 1, bool hide = true, float dither = 0.12f)
    {
        int i0 = (int)MathF.Floor(sh.X0 / CellW), i1 = (int)MathF.Ceiling(sh.X1 / CellW);
        int j0 = (int)MathF.Floor(sh.Y0 / CellH), j1 = (int)MathF.Ceiling(sh.Y1 / CellH);
        for (int j = Math.Max(0, j0); j <= j1; j++)
        for (int i = Math.Max(0, i0); i <= i1; i++)
        {
            float x = (i + 0.5f) * CellW, y = (j + 0.5f) * CellH;
            if (x > 1 || y > 1 || !sh.In(x, y) || b.Hidden(x, y)) continue;
            float l = Math.Clamp(sh.Light(x, y) * contrast + lift + b.R(-dither, dither), -1f, 1f); // dithered: no bands of one glyph
            char g = Ramp(ramp, l);
            if (g == ' ') continue;
            b.G(g, x, y, CellH * 0.9f, Sh(col(x, y), l * 0.6f) with { A = alpha }, 0, sheen > 0 && b.R() < sheen ? Anim.Sheen : Anim.None);
        }
        if (hide) b.Mask(sh);
    }

    /// <summary>A mass of hair: free strands over a shaded base of the same hair, darker.</summary>
    private static void HairMass(B b, Shape sh, Color hair, Tex strands, float step = 0.03f)
    {
        b.Fill(sh, step, strands, 0.6f, hide: false);
        Shade(b, sh, (_, _) => hair.Darkened(0.2f), HairRamp, -0.05f, 0.9f);
    }

    /// <summary>The night behind a face: a faint glow of the shader round the head, fading to the corners.</summary>
    private static void Backdrop(B b, Color tint, float cx, float cy)
    {
        Shade(b, new Fn(0, 0, 1, 1, (_, _) => true, (x, y) => 0.9f - 2.6f * new Vector2(x - cx, (y - cy) * 0.8f).Length()), (_, _) => tint, BackRamp,
            alpha: 0.2f, hide: false, dither: 0.3f);
    }

    /// <summary>A neck, shaded, darker under the chin.</summary>
    private static void Neck(B b, float cx, float top, float bottom, float r, Color skin)
    {
        Shade(b, new Cyl(top, bottom, cx, r, upright: true), (x, y) => skin.Darkened(MathF.Max(0, 0.06f - (y - top)) * 6f), SkinRamp, -0.05f, 0.6f);
    }

    /// <summary>A path of a given length from a start, turning as <paramref name="heading"/> (radians, by how far along) says.</summary>
    private static Func<float, Vector2> Path(Vector2 start, float len, Func<float, float> heading)
    {
        const int n = 28;
        var pts = new Vector2[n + 1];
        pts[0] = start;
        for (int i = 1; i <= n; i++)
        {
            float a = heading((i - 0.5f) / n);
            pts[i] = pts[i - 1] + new Vector2(MathF.Cos(a), MathF.Sin(a)) * len / n;
        }
        return t =>
        {
            float f = Math.Clamp(t, 0, 1) * n;
            int i = Math.Min(n - 1, (int)f);
            return pts[i].Lerp(pts[i + 1], f - i);
        };
    }

    /// <summary>A braid along a curve: chevrons pointing down it, strands crossing left and right, lit and shaded in turn;
    /// a band tying its end and a tuft below.</summary>
    private static void Braid(B b, Func<float, Vector2> f, Color c, float size, Color band, bool tuft = true)
    {
        int i = 0;
        b.Along(f, size * 0.36f, (x, y, a, t) =>
        {
            bool odd = (i++ & 1) == 1;
            var n = new Vector2(-MathF.Sin(a), MathF.Cos(a)) * size * 0.14f * (odd ? 1 : -1);
            b.G('v', x + n.X, y + n.Y, size * b.R(0.95f, 1.1f), Sh(c, (odd ? 0.25f : -0.2f) + b.R(-0.1f, 0.1f)), a - MathF.PI / 2 + (odd ? 0.3f : -0.3f),
                Anim.Sway, 1.3f, 1.2f, t, 0.004f);
        });
        var end = f(1f);
        var before = f(0.97f);
        float ang = MathF.Atan2(end.Y - before.Y, end.X - before.X);
        b.G('=', end.X, end.Y, size * 0.9f, Sh(band, 0.3f), ang + MathF.PI / 2, Anim.Sway | Anim.Sheen, 1.3f, 1.2f, 1f, 0.004f);
        if (!tuft) return;
        for (int k = -1; k <= 1; k++)
        {
            var d = new Vector2(MathF.Cos(ang + k * 0.3f), MathF.Sin(ang + k * 0.3f));
            Strand(b, t => end + d * (0.012f + t * size * 0.7f), c, "|", size * 0.75f, 0.006f, 0.014f);
        }
    }

    /// <summary>A healed scar: a pale line with stitches across.</summary>
    private static void Scar(B b, float x0, float y0, float x1, float y1, Color skin)
    {
        var pale = skin.Lerp(new Color(0.95f, 0.75f, 0.75f), 0.55f);
        b.Line(x0, y0, x1, y1, 0.014f, (x, y, a, _) => b.G('|', x, y, 0.05f, Sh(pale, 0.3f), Orient('|', a)));
        float ang = MathF.Atan2(y1 - y0, x1 - x0);
        for (int k = 1; k <= 3; k++)
        {
            float t = k / 4f;
            b.G('-', x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, 0.04f, Sh(pale, -0.2f), ang + MathF.PI / 2);
        }
    }

    /// <summary>Embers drifting up out of the dark at the sides (a forge somewhere behind).</summary>
    private static void Embers(B b)
    {
        b.Particles(4, 0.04f, 0.2f, 0.98f, 0.02f, -0.7f, "·.'", Fire, 0.035f, 0.16f);
        b.Particles(4, 0.8f, 0.96f, 0.98f, -0.02f, -0.7f, "·.'", Fire, 0.035f, 0.14f);
        for (int i = 0; i < 40; i++)
        {
            float x = b.R(0.02f, 0.98f), y = b.R(0.02f, 0.98f);
            if (b.Hidden(x, y)) continue;
            b.G(b.Pick(".·'"), x, y, b.R(0.025f, 0.04f), Fire.Darkened(0.4f) with { A = b.R(0.08f, 0.22f) }, 0);
        }
    }

    /// <summary>A night sky: stars twinkling, a wisp of cloud drifting.</summary>
    private static void Stars(B b)
    {
        for (int i = 0; i < 46; i++)
        {
            float x = b.R(0.02f, 0.98f), y = b.R(0.02f, 0.95f);
            if (b.Hidden(x, y)) continue;
            b.G(b.Pick("..·'+*"), x, y, b.R(0.022f, 0.042f), new Color(0.75f, 0.82f, 1f, b.R(0.25f, 0.7f)), 0, Anim.Twinkle, b.R(0, 6.28f), b.R(0.6f, 2f));
        }
        float cyw = b.R(0.6f, 0.8f);
        for (float x = 0.02f; x < 0.98f; x += b.R(0.025f, 0.04f))
        {
            float y = cyw + 0.03f * MathF.Sin(x * 7f) + b.R(-0.02f, 0.02f);
            if (b.Hidden(x, y)) continue;
            b.G(b.Pick("~-~"), x, y, b.R(0.035f, 0.05f), new Color(0.55f, 0.6f, 0.8f, 0.14f), 0, Anim.Drift, b.R(0, 1), 0.04f, 0.06f, 0);
        }
    }

    /// <summary>Under the sea: bubbles rising, light rippling.</summary>
    private static void Bubbles(B b)
    {
        var water = new Color(0.45f, 0.75f, 0.85f);
        for (int i = 0; i < 9; i++)
        {
            float x = b.R() < 0.5f ? b.R(0.04f, 0.22f) : b.R(0.78f, 0.96f);
            b.G(b.Pick("o°.oO"), x, b.R(0.3f, 1f), b.R(0.025f, 0.045f), water with { A = 0.5f }, 0, Anim.Drift, b.R(0, 1), b.R(0.1f, 0.22f), b.R(-0.02f, 0.02f), -b.R(0.5f, 0.9f));
        }
        for (float y = 0.03f; y < 0.97f; y += 0.035f)
        for (float x = b.R(0, 0.04f); x < 0.98f; x += b.R(0.035f, 0.06f))
        {
            if (b.Hidden(x, y) || b.R() > 0.55f - y * 0.3f) continue;
            b.G(b.Pick("~-~"), x, y, b.R(0.03f, 0.045f), water with { A = 0.04f + 0.09f * (1 - y) }, 0, Anim.Drift, b.R(0, 1), b.R(0.05f, 0.1f), b.R(-0.05f, 0.05f), 0);
        }
    }

    // ---- Dwarves -------------------------------------------------------------------------------------------------------

    private static void DwarfFace(B b, Face f, Color cloth)
    {
        var skin = Rgb(f.Skin);
        var hair = Rgb(f.HairColour);
        if (hair.Luminance < 0.13f) hair = hair.Lerp(new Color(0.36f, 0.34f, 0.38f), 0.28f); // jet black still reads on the night
        var eyeC = Rgb(f.EyeColour);
        bool child = f.Child;
        float k = child ? 0.88f : 1f, es = child ? 1.2f : 1f;
        float cx = 0.5f, cy = child ? 0.46f : 0.41f;
        var (rx, ry, pw, taper) = f.Head.Id switch
        {
            "square" => (0.19f, 0.212f, 2.9f, 0.07f),
            "long" => (0.166f, 0.245f, 2.2f, 0.12f),
            "broad" => (0.215f, 0.2f, 2.4f, 0.04f),
            _ => (0.188f, 0.212f, 2f, 0.08f),
        };
        rx *= k;
        ry *= k;
        var head = new HeadShape(cx, cy, rx, ry, pw, taper);
        float ey = cy - ry * 0.05f, ex = rx * 0.43f;
        float noseY = cy + ry * 0.3f, my = cy + ry * 0.6f, chin = cy + ry;
        var line = skin.Darkened(0.62f);
        string hairId = f.Hair.Id, mark = f.Mark.Id;
        var cheekL = new Vector2(cx - ex * 1.05f, noseY + 0.005f);
        var cheekR = new Vector2(cx + ex * 1.05f, noseY + 0.005f);
        var soot1 = new Vector2(cx + rx * 0.45f, ey + 0.07f);
        var soot2 = new Vector2(cx - rx * 0.25f, cy - ry * 0.6f);
        Color SkinAt(float x, float y)
        {
            var c = skin;
            var p = new Vector2(x, y);
            float d = MathF.Min((p - cheekL).Length(), (p - cheekR).Length());
            float rosy = mark == "rosy" ? 0.5f : child ? 0.28f : 0.14f;
            if (d < 0.065f) c = c.Lerp(new Color(0.9f, 0.38f, 0.36f), rosy * (1 - d / 0.065f));
            if (mark == "soot")
            {
                float n = MathF.Max(1 - (p - soot1).Length() / 0.055f, 1 - (p - soot2).Length() / 0.045f);
                if (n > 0) c = c.Lerp(new Color(0.16f, 0.14f, 0.14f), MathF.Min(1, n * 1.4f) * 0.65f * (0.6f + 0.4f * MathF.Sin(x * 140 + y * 90)));
            }
            return c;
        }

        // Marks over everything.
        switch (mark)
        {
            case "rune":
            {
                var rc = new Color(0.45f, 0.85f, 1f);
                b.G('Ψ', cx, cy - ry * 0.56f, 0.07f * k, rc, 0, Anim.Pulse, 0, 2.2f);
                b.Glow(cx, cy - ry * 0.56f, 0.055f, rc, true);
                break;
            }
            case "scar-eye": Scar(b, cx - ex - 0.03f, ey - 0.08f, cx - ex + 0.03f, ey + 0.085f, skin); break;
            case "scar-cheek": Scar(b, cx + ex - 0.005f, noseY - 0.035f, cx + ex + 0.05f, noseY + 0.04f, skin); break;
            case "mole": b.G('•', cx + ex * 0.95f, my - 0.014f, 0.034f, skin.Darkened(0.6f)); break;
            case "freckles":
                for (int i = 0; i < 24; i++)
                {
                    float side = i % 2 == 0 ? -1 : 1;
                    b.G(b.Pick(".·"), cx + side * b.R(0.012f, ex * 1.55f), noseY + b.R(-0.05f, 0.03f), 0.04f,
                        skin.Darkened(0.35f).Lerp(new Color(0.6f, 0.33f, 0.14f), 0.45f));
                }
                break;
        }

        // The moustache, then the mouth under it.
        bool bearded = f.Bearded;
        string beard = bearded ? f.Beard.Id : "none";
        float mTop = noseY + 0.034f * k;
        Func<float, float, float> down = (x, y) => MathF.PI / 2 - (x - cx) / rx * 0.55f;
        switch (f.Moustache.Id)
        {
            case "walrus":
                b.Fill(new Ell(cx, mTop + 0.02f, 0.082f * k, 0.03f * k, 0.1f), 0.015f,
                    HairTex(b, hair, down, (x, y) => (y - mTop) / 0.06f, "|/\\|", 0.056f));
                for (int i = -4; i <= 4; i++)
                {
                    float x0 = cx + i * 0.017f * k;
                    Strand(b, Bez(V(x0, mTop + 0.03f), V(x0 + i * 0.002f, mTop + 0.05f), V(x0 + i * 0.004f, my + 0.016f)), hair, "|", 0.052f, 0.004f, 0.014f);
                }
                break;
            case "handlebar":
                for (int s = -1; s <= 1; s += 2)
                    for (int r = 0; r < 2; r++)
                    {
                        float o = r * 0.008f;
                        b.Stroke(Bez(V(cx + s * 0.008f, mTop + 0.012f + o), V(cx + s * 0.07f * k, mTop + 0.034f + o), V(cx + s * 0.112f * k, mTop - 0.006f + o * 0.5f)),
                            0.013f, "~-", 0.056f, _ => Sh(hair, r == 0 ? 0.25f : -0.15f));
                        b.Arc(cx + s * 0.112f * k, mTop - 0.02f, 0.013f, 0.014f, s > 0 ? MathF.PI * 0.5f : MathF.PI * 0.5f, s > 0 ? -MathF.PI * 0.9f : MathF.PI * 1.9f, 0.012f,
                            (x, y, a, _) => b.G('-', x, y, 0.045f, Sh(hair, 0.1f), a));
                    }
                break;
            case "droop":
                for (int s = -1; s <= 1; s += 2)
                    for (int r = 0; r < 3; r++)
                    {
                        float o = r * 0.006f;
                        b.Stroke(Bez(V(cx + s * (0.01f + o), mTop + 0.01f), V(cx + s * (0.058f + o) * k, mTop + 0.014f), V(cx + s * (0.062f + o) * k, my + 0.08f * k)),
                            0.013f, "|", 0.054f, _ => Sh(hair, 0.15f - r * 0.18f), a: Anim.Sway, sway: 0.004f);
                    }
                break;
            case "thin":
                b.Line(cx - 0.042f * k, mTop + 0.014f, cx + 0.042f * k, mTop + 0.014f, 0.013f, (x, y, a, _) => b.G('-', x, y, 0.045f, Sh(hair, -0.1f), a));
                break;
        }
        string mouth = f.Mouth.Id;
        float mw = (mouth is "grin" or "gap" ? 0.05f : 0.04f) * k;
        float bow = mouth switch { "smile" => 0.012f, "grin" or "gap" => 0.015f, "frown" => -0.012f, _ => 0.002f };
        var lip = skin.Darkened(0.4f).Lerp(new Color(0.6f, 0.22f, 0.22f), 0.35f);
        Func<float, Vector2> mouthLine = t => { float u = t * 2 - 1; return V(cx + u * mw, my + bow * (1 - u * u) - bow * 0.5f); };
        if (mouth is "grin" or "gap")
        {
            var tooth = new Color(0.95f, 0.92f, 0.82f);
            b.Along(t => { float u = t * 1.6f - 0.8f; return V(cx + u * mw, my + bow * (1 - u * u) - bow * 0.5f - 0.009f); }, 0.012f, (x, y, a, t) =>
            {
                if (mouth == "gap" && MathF.Abs(x - cx - 0.006f) < 0.006f) b.G('|', x, y, 0.035f, line, 0);
                else b.G('m', x, y, 0.034f, Sh(tooth, 0.1f - MathF.Abs(t - 0.5f)), a);
            }, hidden: true);
        }
        b.Along(mouthLine, 0.012f, (x, y, a, _) => b.G('-', x, y, 0.048f, lip, a), hidden: true);
        b.Along(t => V(cx + (t * 1.2f - 0.6f) * mw, my + bow * 0.5f + 0.014f), 0.014f, (x, y, a, _) => b.G('-', x, y, 0.04f, Sh(skin, 0.4f) with { A = 0.6f }, a), hidden: true);

        // The beard (braids first: they hang over it).
        if (bearded && beard != "clean")
        {
            var band = Gold;
            if (beard == "braids")
                for (int s = -1; s <= 1; s += 2)
                    Braid(b, Bez(V(cx + s * 0.04f * k, chin - 0.01f), V(cx + s * 0.055f * k, chin + 0.14f * k), V(cx + s * 0.045f * k, chin + 0.3f * k)), hair, 0.06f * k, band);
            if (beard == "braid") Braid(b, Bez(V(cx, chin), V(cx + 0.01f, chin + 0.16f * k), V(cx - 0.005f, chin + 0.33f * k)), hair, 0.066f * k, band);
            float bottom = chin + beard switch
            {
                "long" => 0.32f, "forked" => 0.24f, "spade" => 0.19f, "bushy" => 0.15f, "full" => 0.12f, "braids" or "braid" => 0.05f, "short" => 0.012f,
                "goatee" => 0.07f, _ => 0.02f,
            } * k;
            float y0 = cy + ry * 0.25f;
            float w0 = rx * (beard == "bushy" ? 1.16f : 1.03f);
            bool Region(float x, float y)
            {
                float dx = x - cx, u = MathF.Abs(dx) / rx;
                float top = cy + ry * (0.22f + 0.4f * MathF.Pow(MathF.Max(0, 1 - u), 1.6f)); // the cheekbones at the sides, under the lip in the middle
                if (y < top || y > bottom) return false;
                if (beard == "chops") return u > 0.5f && u < 1.06f && y < cy + ry * 0.8f && MathF.Abs(dx) < head.HalfW(y) * 1.04f;
                if (beard == "goatee") return y > my + 0.016f && MathF.Abs(dx) < 0.044f * k * (1.15f - 0.55f * (y - my) / (bottom - my));
                if (Sq(dx / (mw * 1.25f)) + Sq((y - my) / (0.02f * k)) < 1) return false; // the mouth shows
                float t = Math.Clamp((y - y0) / (bottom - y0), 0, 1);
                float prof = beard switch
                {
                    "long" => (1 - 0.72f * t) * MathF.Sqrt(MathF.Max(0, 1 - MathF.Pow(t, 4))),
                    "forked" => (1 - 0.35f * t) * MathF.Sqrt(MathF.Max(0, 1 - MathF.Pow(t, 6))),
                    "spade" => (1 + 0.06f * t) * MathF.Sqrt(MathF.Max(0, 1 - MathF.Pow(t, 10))),
                    "bushy" => MathF.Sqrt(MathF.Max(0, 1 - MathF.Pow(t, 2.4f))) * (1 + 0.07f * MathF.Sin(MathF.Atan2(y - cy, dx) * 11f)),
                    _ => (1 - 0.4f * t) * MathF.Sqrt(MathF.Max(0, 1 - MathF.Pow(t, 3))),
                };
                float hw = MathF.Max(head.HalfW(y) * 1.03f, y > y0 ? w0 * prof : 0);
                if (MathF.Abs(dx) > hw) return false;
                return beard != "forked" || t < 0.6f || MathF.Abs(dx) > (t - 0.6f) * 0.3f;
            }
            var shape = new Fn(cx - rx * 1.3f, cy, cx + rx * 1.3f, bottom, Region,
                (x, y) => Sphere(Math.Clamp((x - cx) / (rx * 1.15f), -1f, 1f), Math.Clamp((y - (cy + ry * 0.75f)) / (bottom - cy), -1f, 1f)) * 0.9f);
            Func<float, float, float> weight = (x, y) => (y - (cy + ry * 0.2f)) / (bottom - cy);
            var tex = beard switch
            {
                "bushy" => HairTex(b, hair, down, weight, "S§&%@", 0.06f, 0.26f, 0.003f, orient: false),
                "short" => HairTex(b, hair, down, weight, ".:,'", 0.045f, 0.2f, 0, alpha: 0.75f),
                _ => HairTex(b, hair, down, weight, "|/\\|!", 0.062f, 0.26f, 0.005f),
            };
            if (beard == "short") Shade(b, shape, (_, _) => hair.Darkened(0.15f), ".:;", -0.2f, 0.8f, alpha: 0.9f);
            else HairMass(b, shape, hair, tex, beard == "bushy" ? 0.026f : 0.028f);
        }

        // The nose: its tip lit, nostrils, the shadow down its side and under it.
        var (nrx, nry, ndy, bend) = f.Nose.Id switch
        {
            "bulbous" => (0.041f, 0.035f, 0f, 0f),
            "hooked" => (0.03f, 0.03f, 0.006f, 0.02f),
            "broad" => (0.047f, 0.028f, 0f, 0f),
            "button" => (0.025f, 0.022f, -0.006f, 0f),
            "long" => (0.029f, 0.03f, 0.026f, 0.006f),
            "crooked" => (0.032f, 0.03f, 0.006f, -0.018f),
            _ => (0.034f, 0.03f, 0f, 0f),
        };
        nrx *= k;
        nry *= k;
        float ntx = cx + (f.Nose.Id == "crooked" ? 0.012f : 0), nty = noseY + ndy * k;
        b.G(',', ntx - nrx * 0.55f, nty + nry * 0.55f, 0.045f, line);
        b.G(',', ntx + nrx * 0.55f, nty + nry * 0.55f, 0.045f, line);
        b.G('·', ntx - nrx * 0.35f, nty - nry * 0.4f, 0.04f, Sh(skin, 0.95f));
        b.Stroke(Bez(V(cx + 0.013f, ey + 0.014f), V(cx + 0.013f + bend, (ey + nty) / 2), V(ntx + nrx * 0.75f, nty - nry * 0.35f)), 0.014f, "|", 0.048f,
            _ => Sh(skin, -0.55f) with { A = 0.85f });
        b.Line(ntx - nrx * 0.75f, nty + nry * 1.1f, ntx + nrx * 0.85f, nty + nry * 1.1f, 0.014f, (x, y, a, _) => b.G('-', x, y, 0.044f, Sh(skin, -0.6f) with { A = 0.75f }, a), hidden: true);
        Shade(b, new Ell(ntx, nty, nrx, nry), (x, y) => SkinAt(x, y).Lerp(new Color(0.85f, 0.42f, 0.38f), 0.12f), SkinRamp, 0.15f);

        // Brows.
        var brow = Sh(hair, -0.15f);
        float by = ey - 0.05f * k;
        string br = f.Brows.Id;
        if (br == "unibrow")
            for (int r = 0; r < 3; r++)
                b.Stroke(Bez(V(cx - ex - 0.045f, by + 0.004f + r * 0.005f), V(cx, by + 0.012f + r * 0.005f), V(cx + ex + 0.045f, by + 0.004f + r * 0.005f)), 0.013f, "~-", 0.056f,
                    _ => Sh(brow, b.R(-0.15f, 0.2f)));
        else
            for (int s = -1; s <= 1; s += 2)
            {
                int rows = br switch { "bushy" => 3, "knit" => 2, _ => 1 };
                float lift = br == "arched" ? 0.02f : 0.008f, inner = br == "knit" ? 0.014f : 0.004f, outer = br == "knit" ? -0.008f : 0.003f;
                float size = br switch { "bushy" => 0.058f, "thin" => 0.04f, _ => 0.05f };
                for (int r = 0; r < rows; r++)
                {
                    float o = (r - (rows - 1) / 2f) * 0.0055f;
                    b.Stroke(Bez(V(cx + s * 0.026f, by + inner + o), V(cx + s * ex * 0.85f, by - lift + o), V(cx + s * (ex + 0.046f * k), by + outer + o)), 0.012f,
                        br == "bushy" ? "~≈-" : "-", size, _ => Sh(brow, b.R(-0.1f, 0.2f)));
                }
            }

        // Eyes: a glint, the pupil, the iris ringed, lashes above, a fold below, the white.
        var (erx, ery) = f.Eyes.Id switch { "wide" => (0.036f, 0.021f), "narrow" => (0.032f, 0.011f), "heavy" => (0.031f, 0.015f), _ => (0.031f, 0.018f) };
        erx *= k * es;
        ery *= k * es;
        var white = new Color(0.93f, 0.9f, 0.84f);
        for (int s = -1; s <= 1; s += 2)
        {
            float ix = cx + s * ex;
            float lid = f.Eyes.Id == "heavy" ? ery * 0.6f : 0;
            b.Arc(ix, ey + lid, erx * 1.15f, ery * 1.35f, MathF.PI + 0.2f, MathF.Tau - 0.2f, 0.012f, (x, y, a, _) => b.G('-', x, y, 0.046f, line, a));
            if (lid > 0) b.Arc(ix, ey + lid * 0.4f, erx * 1.2f, ery * 1.5f, MathF.PI + 0.3f, MathF.Tau - 0.3f, 0.013f, (x, y, a, _) => b.G('-', x, y, 0.046f, Sh(skin, -0.25f), a));
            float small = ery < 0.013f ? 0.75f : 1f;
            b.G('·', ix - erx * 0.3f, ey - ery * 0.3f, 0.034f * es, Colors.White);
            b.G('•', ix, ey + lid * 0.3f, 0.04f * es * small, new Color(0.05f, 0.04f, 0.04f));
            b.G('O', ix, ey + lid * 0.3f, 0.056f * es * small, eyeC.Lightened(0.1f));
            b.Arc(ix, ey, erx, ery * 1.3f, 0.45f, MathF.PI - 0.45f, 0.015f, (x, y, a, _) => b.G('-', x, y, 0.034f, Sh(skin, -0.35f) with { A = 0.6f }, a));
            b.Fill(new Ell(ix, ey, erx, ery), 0.011f, (x, y, l) => b.G(b.Pick("-="), x, y, 0.034f, Sh(white, -0.25f + 0.3f * l + b.R(-0.08f, 0.08f)), 0), 0.3f);
            if (f.Eyes.Id == "deep")
                Shade(b, new Ell(ix, ey - 0.004f, erx * 1.7f, ery * 2.4f, -0.3f), (x, y) => SkinAt(x, y).Darkened(0.28f), SkinRamp);
        }

        // Hair over the brow: the cap, with braids or a knot first.
        float px = f.Female ? cx : cx - rx * 0.22f, py = cy - ry * 1.15f;
        Func<float, float, float> flow = (x, y) => MathF.Atan2(y - py, x - px);
        float thick = hairId switch { "mane" => 0.075f, "shaggy" => 0.032f, "long" => 0.026f, "crown" or "bun" or "braids" or "side" => 0.018f, _ => 0.014f } * k;
        var cap = new HeadShape(cx, cy, rx, ry, pw, taper, grow: thick);
        float Hairline(float x)
        {
            float u = MathF.Min(1, MathF.Abs(x - cx) / rx);
            if (f.Female) return hairId == "crop" ? cy - ry * 0.45f + u * u * ry * 0.5f : u > 0.86f ? cy + ry * 0.14f : cy - ry * 0.58f + u * u * ry * 0.7f;
            return hairId switch
            {
                "receding" => u > 0.86f ? cy - ry * 0.1f : cy - ry * 0.86f + u * u * u * ry * 0.95f,
                "shaggy" => u > 0.86f ? cy + ry * 0.05f : cy - ry * 0.42f + u * u * ry * 0.4f + 0.012f * MathF.Sin(x * 95f),
                "mane" => u > 0.78f ? cy + ry * 0.55f : cy - ry * 0.44f + u * u * ry * 0.5f,
                "long" => u > 0.82f ? cy + ry * 0.3f : cy - ry * 0.5f + u * u * ry * 0.5f,
                _ => u > 0.88f ? cy - ry * 0.05f : cy - ry * 0.5f + u * u * ry * 0.5f,
            };
        }
        var leather = Leather.Lerp(Gold, 0.3f);
        if (f.Female)
        {
            if (hairId == "braids")
                for (int s = -1; s <= 1; s += 2)
                    Braid(b, Bez(V(cx + s * rx * 0.95f, cy + ry * 0.1f), V(cx + s * rx * 1.12f, cy + ry * 0.95f), V(cx + s * rx * 0.92f, 0.96f)), hair, 0.064f * k, leather);
            if (hairId == "side")
                Braid(b, Bez(V(cx - rx * 0.92f, cy + ry * 0.1f), V(cx - rx * 1.1f, cy + ry * 0.95f), V(cx - rx * 0.5f, 0.97f)), hair, 0.07f * k, leather);
            if (hairId == "crown")
                Braid(b, t => { float a = MathF.PI + 0.35f + t * (MathF.PI - 0.7f); return V(cx + MathF.Cos(a) * rx * 0.97f, cy - ry * 0.1f + MathF.Sin(a) * ry * 0.86f); },
                    hair, 0.062f * k, leather, tuft: false);
            if (hairId == "long")
                for (int s = -1; s <= 1; s += 2)
                    for (int i = 0; i < 5; i++)
                    {
                        float o = i * 0.012f;
                        Strand(b, Bez(V(cx + s * (rx * 0.9f + o), cy), V(cx + s * (rx * 1.05f + o), cy + ry * 0.9f), V(cx + s * (rx * 0.85f + o * 1.5f), 0.95f)), hair, "|", 0.058f, 0.006f, 0.016f);
                    }
        }
        if (hairId == "topknot")
        {
            b.Line(cx - 0.035f, cy - ry * 1.02f, cx + 0.035f, cy - ry * 1.02f, 0.014f, (x, y, a, _) => b.G('=', x, y, 0.05f, Sh(leather, 0.2f), a, Anim.Sheen));
            HairMass(b, new Ell(cx, cy - ry * 1.14f, 0.05f * k, 0.042f * k), hair, HairTex(b, hair, flow, (_, _) => 0.2f, "@%&S", 0.055f, 0.25f, 0.002f, orient: false), 0.024f);
        }
        bool bald = hairId is "bald" or "topknot";
        if (!bald)
            HairMass(b, new Fn(cap.X0, cap.Y0, cap.X1, cy + ry * 0.6f, (x, y) => cap.In(x, y) && y < Hairline(x), cap.Light), hair,
                HairTex(b, hair, flow, (x, y) => (y - py) / (ry * 1.4f) * 0.6f, hairId == "mane" ? "|/\\S~" : "|/\\|!", 0.06f, 0.25f, 0.004f), 0.027f);
        else // a fringe round the sides and back
            HairMass(b, new Fn(cap.X0, cy - ry * 0.6f, cap.X1, cy + ry * 0.2f,
                    (x, y) => cap.In(x, y) && MathF.Abs(x - cx) > rx * 0.76f && y > cy - ry * 0.48f && y < cy + ry * 0.14f, cap.Light), hair,
                HairTex(b, hair, (x, y) => MathF.PI / 2 + (x - cx) * 2f, (_, _) => 0.3f, "|/\\", 0.055f, 0.25f, 0.003f), 0.026f);

        // The face, then what is behind it.
        Shade(b, head, SkinAt, SkinRamp, 0.18f, 0.62f);
        float earY = ey + 0.016f, earX = head.HalfW(earY);
        var (ew, eh) = f.Ears.Id switch { "big" => (0.036f, 0.056f), "small" => (0.022f, 0.035f), _ => (0.027f, 0.044f) };
        ew *= k;
        eh *= k;
        for (int s = -1; s <= 1; s += 2)
        {
            float ecx = cx + s * (earX + ew * 0.2f);
            Shape ear = f.Ears.Id == "pointed"
                ? new Poly(0, [ecx - s * ew * 0.7f, earY + eh, ecx + s * ew * 0.9f, earY + eh * 0.2f, ecx + s * ew * 1.6f, earY - eh * 1.5f, ecx - s * ew * 0.5f, earY - eh * 0.7f], -s * 0.4f, 0.3f)
                : new Ell(ecx, earY, ew, eh);
            b.Arc(ecx + s * ew * 0.1f, earY, ew * 0.5f, eh * 0.6f, s > 0 ? -1.2f : MathF.PI - 1.2f, s > 0 ? 1.2f : MathF.PI + 1.2f, 0.012f,
                (x, y, a, _) => b.G('-', x, y, 0.04f, Sh(skin, -0.5f), a));
            Shade(b, ear, SkinAt, SkinRamp, 0.05f, 0.6f);
        }
        if (f.Female && hairId == "bun")
            HairMass(b, new Ell(cx, cy - ry * 0.98f, 0.075f * k, 0.055f * k), hair, HairTex(b, hair, flow, (_, _) => 0.1f, "@%&S", 0.058f, 0.25f, 0.002f, orient: false), 0.024f);
        float nb = cy + ry * 1.05f + 0.06f;
        Neck(b, cx, cy + ry * 0.55f, nb + 0.025f, 0.08f * k, skin);
        if (hairId is "long" or "mane" || f.Female && hairId == "long")
        {
            float bw = rx * (hairId == "mane" ? 1.45f : 1.12f), bot = hairId == "mane" ? cy + ry * 1.7f : f.Female ? 0.99f : cy + ry * 1.8f;
            HairMass(b, new Fn(cx - bw * 1.25f, cy - ry * 0.5f, cx + bw * 1.25f, bot, (x, y) =>
                {
                    float t = Math.Clamp((y - cy) / (bot - cy), 0, 1);
                    return y > cy - ry * 0.45f && MathF.Abs(x - cx) < bw * (1 + 0.14f * t) * MathF.Sqrt(MathF.Max(0, 1 - MathF.Pow(t, 6)));
                }, (x, y) => -0.1f - MathF.Abs(x - cx) * 1.5f), hair,
                HairTex(b, hair, (x, y) => MathF.PI / 2 - (x - cx) * 1.3f, (x, y) => (y - cy) / (bot - cy), "|/\\|", 0.06f, 0.25f, 0.006f), 0.028f);
        }
        b.Arc(cx, nb - 0.006f, 0.1f * k, 0.034f, 0.15f, MathF.PI - 0.15f, 0.014f, (x, y, a, _) => b.G(b.Pick("=≡"), x, y, 0.058f, Sh(cloth.Darkened(0.35f).Lerp(Leather, 0.45f), 0.2f), a));
        Shade(b, Bust(cx, nb, 0.4f * k), (_, _) => cloth, ClothRamp, 0.1f, 0.6f);
        Embers(b);
        Backdrop(b, new Color(1f, 0.6f, 0.3f), cx, cy);
    }

    // ---- Aliens --------------------------------------------------------------------------------------------------------

    private static void AlienFace(B b, Face f, Color cloth)
    {
        var skin = Rgb(f.Skin);
        var glow = Rgb(f.HairColour);
        var eyeC = Rgb(f.EyeColour);
        bool child = f.Child;
        float k = child ? 0.88f : 1f, es = child ? 1.15f : 1f;
        float cx = 0.5f, cy = child ? 0.47f : 0.44f;
        var (rx, ry, taper, notch) = f.Head.Id switch
        {
            "tall" => (0.21f, 0.28f, 0.4f, 0f),
            "bulb" => (0.255f, 0.255f, 0.46f, 0f),
            "heart" => (0.24f, 0.25f, 0.45f, 0.06f),
            "lobed" => (0.245f, 0.25f, 0.42f, 0f),
            _ => (0.232f, 0.25f, 0.38f, 0f),
        };
        rx *= k;
        ry *= k;
        var head = new HeadShape(cx, cy, rx, ry, 2.1f, taper, notch);
        float ey = cy + ry * 0.12f, ex = rx * 0.44f, my = cy + ry * 0.64f;
        var line = skin.Darkened(0.6f);
        string mark = f.Mark.Id;
        var spots = new List<Vector3>();
        if (mark is "spots" or "mottled")
            for (int i = 0; i < (mark == "spots" ? 9 : 16); i++)
            {
                float a = b.R(MathF.PI * 1.05f, MathF.PI * 1.95f), d = b.R(0.35f, 0.92f);
                spots.Add(new Vector3(cx + MathF.Cos(a) * rx * d, cy + MathF.Sin(a) * ry * d * 0.95f, b.R(0.018f, mark == "spots" ? 0.03f : 0.045f)));
            }
        Color SkinAt(float x, float y)
        {
            var c = skin;
            foreach (var sp in spots)
            {
                float d = new Vector2(x - sp.X, y - sp.Y).Length();
                if (d < sp.Z) c = c.Lerp(skin.Darkened(mark == "spots" ? 0.35f : 0.18f), mark == "spots" ? 0.9f : 0.7f * (1 - d / sp.Z));
            }
            if (mark == "stripes" && y > ey + 0.03f && y < my && MathF.Abs(x - cx) > ex * 0.9f)
            {
                float v = (y - ey) * 2.2f + MathF.Abs(x - cx) * 0.8f;
                if (MathF.Sin(v * 70f) > 0.55f) c = c.Darkened(0.28f);
            }
            return c;
        }

        // The crown's ornaments in front.
        if (f.Extra2.Id == "gem")
        {
            float gy = f.Eyes.Id == "three" ? cy - ry * 0.6f : cy - ry * 0.4f;
            b.G('♦', cx, gy, 0.062f * k, glow.Lightened(0.2f), 0, Anim.Pulse, 0, 2f);
            b.G('◊', cx, gy, 0.085f * k, Sh(skin, -0.3f), 0);
            b.Glow(cx, gy, 0.05f, glow, true);
        }
        if (f.Extra.Id == "crest" || f.Hair.Id == "frill")
        {
            bool frill = f.Hair.Id == "frill";
            var cc = frill ? glow.Lerp(skin, 0.4f) : Sh(skin, -0.2f).Lerp(glow, 0.2f);
            b.Line(cx, cy - ry * 0.3f, cx, cy - ry - 0.03f, 0.016f, (x, y, a, t) => b.G('^', x, y, (0.05f + 0.02f * t) * k, Sh(cc, 0.3f - t * 0.2f), 0, frill ? Anim.Sway : Anim.None, t * 4, 1.4f, t, 0.003f));
        }
        if (f.Extra.Id == "bumps")
            for (int i = -2; i <= 2; i++)
            {
                float a = -MathF.PI / 2 + i * 0.32f;
                b.G('o', cx + MathF.Cos(a) * rx * 0.72f, cy + MathF.Sin(a) * ry * 0.82f, 0.05f * k, Sh(skin, 0.35f));
            }
        if (f.Head.Id == "lobed")
            for (int s = -1; s <= 1; s += 2)
                b.Stroke(Bez(V(cx + s * 0.03f, cy - ry * 0.25f), V(cx + s * 0.06f, cy - ry * 0.75f), V(cx + s * 0.05f, cy - ry * 1.02f)), 0.015f, "|", 0.05f, _ => Sh(skin, -0.45f) with { A = 0.8f });
        if (mark == "veins")
            for (int i = 0; i < 5; i++)
            {
                float a0 = b.R(MathF.PI * 1.15f, MathF.PI * 1.85f);
                var p0 = V(cx + MathF.Cos(a0) * rx * 0.25f, cy + MathF.Sin(a0) * ry * 0.3f);
                var p1 = V(cx + MathF.Cos(a0) * rx * 0.85f, cy + MathF.Sin(a0) * ry * 0.9f);
                b.Stroke(Bez(p0, (p0 + p1) / 2 + V(b.R(-0.03f, 0.03f), b.R(-0.03f, 0.03f)), p1), 0.014f, "~", 0.04f, _ => glow with { A = 0.35f }, a: Anim.Pulse);
            }
        if (mark == "freckles")
            for (int i = 0; i < 20; i++)
                b.G(b.Pick(".·"), cx + b.R(-ex * 1.6f, ex * 1.6f), ey + b.R(0.04f, 0.09f) * k, 0.036f, Sh(skin, 0.75f));

        // Nose and mouth, small.
        if (f.Nose.Id == "slits")
            for (int s = -1; s <= 1; s += 2) b.G('\'', cx + s * 0.012f, cy + ry * 0.44f, 0.05f, line, s * 0.3f);
        else if (f.Nose.Id == "bump")
        {
            b.Arc(cx, cy + ry * 0.44f, 0.016f, 0.01f, 0.2f, MathF.PI - 0.2f, 0.01f, (x, y, a, _) => b.G('-', x, y, 0.036f, Sh(skin, -0.5f), a));
            b.G('·', cx - 0.004f, cy + ry * 0.41f, 0.034f, Sh(skin, 0.8f));
        }
        float mw = f.Mouth.Id == "small" ? 0.016f : 0.038f;
        if (f.Mouth.Id != "none")
        {
            float bow = f.Mouth.Id == "smile" ? 0.008f : 0;
            b.Along(t => { float u = t * 2 - 1; return V(cx + u * mw * k, my + bow * (1 - u * u)); }, 0.011f, (x, y, a, _) => b.G('-', x, y, 0.05f, line, a));
        }

        // Eyes: great and dark and glossy, lit by a highlight and a glint.
        var (erx, ery, tilt) = f.Eyes.Id switch
        {
            "huge" => (0.11f, 0.068f, 0.42f), "round" => (0.054f, 0.05f, 0f), "slit" => (0.082f, 0.017f, 0.35f), "small" => (0.04f, 0.028f, 0.2f),
            _ => (0.088f, 0.046f, 0.45f),
        };
        erx *= k * es;
        ery *= k * es;
        void Eye(float ix, float iy, float erx, float ery, float tilt, int s)
        {
            float cs = MathF.Cos(tilt), sn = MathF.Sin(tilt);
            bool In(float x, float y)
            {
                float dx = x - ix, dy = y - iy, u = dx * cs + dy * sn, v = -dx * sn + dy * cs;
                return MathF.Pow(MathF.Abs(u) / erx, 1.7f) + Sq(v / ery) < 1;
            }
            float Lit(float x, float y)
            {
                float dx = x - ix, dy = y - iy, u = dx * cs + dy * sn, v = -dx * sn + dy * cs;
                return Sphere(Math.Clamp(u / erx, -1f, 1f) * 0.8f, Math.Clamp(v / ery, -1f, 1f) * 0.8f);
            }
            var hl = V(ix - s * erx * 0.3f, iy - ery * 0.32f);
            b.G('*', hl.X, hl.Y, 0.044f * es, Colors.White, 0, Anim.Twinkle, b.R(0, 6), 0.7f);
            b.Arc(ix - s * erx * 0.1f, iy - ery * 0.1f, erx * 0.55f, ery * 0.5f, MathF.PI + 0.5f + (s > 0 ? -tilt : tilt), MathF.Tau - 0.7f + (s > 0 ? -tilt : tilt), 0.013f,
                (x, y, a, _) => { if (In(x, y)) b.G('-', x, y, 0.036f, Colors.White with { A = 0.5f }, a); });
            b.Along(t => { float a = t * MathF.Tau; float u = MathF.Cos(a) * erx * 1.06f, v = MathF.Sin(a) * ery * 1.12f; return V(ix + u * cs - v * sn, iy + u * sn + v * cs); }, 0.013f,
                (x, y, a, _) => b.G('-', x, y, 0.04f, line with { A = 0.9f }, a));
            b.Fill(new Fn(ix - erx - 0.01f, iy - erx, ix + erx + 0.01f, iy + erx, In, Lit), 0.015f,
                (x, y, l) => b.G(b.Pick("@%#8"), x, y, 0.05f, Sh(eyeC, -0.3f + l * 0.5f + b.R(-0.06f, 0.06f)), b.R(-0.2f, 0.2f)));
        }
        if (f.Eyes.Id == "three") Eye(cx, cy - ry * 0.28f, 0.035f * k * es, 0.03f * k * es, 0, 1);
        for (int s = -1; s <= 1; s += 2) Eye(cx + s * ex, ey, erx, ery, -s * tilt, s);
        if (f.Brows.Id == "ridge")
            for (int s = -1; s <= 1; s += 2)
                b.Stroke(Bez(V(cx + s * 0.02f, ey - ery - 0.03f), V(cx + s * ex, ey - ery - 0.05f), V(cx + s * (ex + erx), ey - ery - 0.025f - erx * tilt * 0.5f)), 0.014f, "~=", 0.054f,
                    _ => Sh(skin, 0.45f));

        // The head: sleek, catching a sheen.
        Shade(b, head, SkinAt, SkinRamp, 0.18f, 0.62f, sheen: 0.2f);

        // Behind it: antennae, ears, filaments, the neck, a suit.
        if (f.Extra.Id is "antennae" or "antenna")
            for (int s = -1; s <= 1; s += 2)
            {
                if (f.Extra.Id == "antenna" && s < 0) continue;
                float rootX = f.Extra.Id == "antenna" ? cx + 0.03f : cx + s * rx * 0.35f;
                var root = V(rootX, cy - ry * 0.85f);
                var tip = V(rootX + s * rx * 0.42f, cy - ry - 0.12f * k);
                var ctrl = V(rootX + s * rx * 0.05f, cy - ry - 0.08f * k);
                b.Along(Bez(root, ctrl, tip), 0.013f, (x, y, a, t) => b.G('|', x, y, 0.046f, Sh(skin, 0.1f - t * 0.2f), Orient('|', a), Anim.Sway, 0.9f, 1.4f, t, 0.008f), hidden: true);
                b.G('o', tip.X, tip.Y, 0.07f * k, glow, 0, Anim.Sway | Anim.Pulse, 0.9f, 1.4f, 1f, 0.008f);
                b.G('·', tip.X - 0.006f, tip.Y - 0.008f, 0.04f, Colors.White, 0, Anim.Sway, 0.9f, 1.4f, 1f, 0.008f);
                b.Glow(tip.X, tip.Y, 0.04f, glow, true);
            }
        for (int s = -1; s <= 1; s += 2)
        {
            float eary = ey + 0.01f, earx = head.HalfW(eary);
            if (f.Ears.Id == "holes") b.G('o', cx + s * earx * 0.9f, eary, 0.038f * k, line);
            if (f.Ears.Id == "fins")
            {
                float fx = cx + s * earx;
                Shade(b, new Poly(0.1f, [fx - s * 0.01f, eary - 0.05f, fx + s * 0.07f * k, eary - 0.075f, fx + s * 0.055f * k, eary + 0.03f, fx - s * 0.01f, eary + 0.04f], -s * 0.4f, 0.4f),
                    (_, _) => skin.Lerp(glow, 0.15f), "::||!");
            }
        }
        if (f.Hair.Id == "filaments")
            for (int i = 0; i < 6; i++)
            {
                int s = i % 2 == 0 ? -1 : 1;
                float o = i / 2 * 0.025f;
                Strand(b, Bez(V(cx + s * (rx * 0.5f + o), cy - ry * 0.7f), V(cx + s * (rx * 1.15f + o), cy - ry * 0.2f), V(cx + s * (rx * 0.9f + o), cy + ry * 1.25f)),
                    glow.Lerp(skin, 0.3f), "|", 0.05f, 0.012f, 0.016f);
            }
        float nb = cy + ry + 0.07f;
        Neck(b, cx, cy + ry * 0.75f, nb + 0.02f, 0.045f * k, skin);
        b.Arc(cx, nb - 0.006f, 0.07f * k, 0.026f, 0.1f, MathF.PI - 0.1f, 0.013f, (x, y, a, _) => b.G('=', x, y, 0.052f, Sh(cloth.Lightened(0.3f), 0.3f), a, Anim.Sheen));
        b.G('♦', cx + 0.15f * k, nb + 0.07f, 0.045f, glow, 0, Anim.Twinkle, 1, 1.2f);
        Shade(b, Bust(cx, nb, 0.36f * k), (_, _) => cloth, ClothRamp, 0.1f, 0.6f, sheen: 0.3f);
        Stars(b);
        Backdrop(b, new Color(0.55f, 0.65f, 1f), cx, cy);
    }

    // ---- Kaijin --------------------------------------------------------------------------------------------------------

    private static void KaijinFace(B b, Face f, Color cloth)
    {
        var skin = Rgb(f.Skin);
        var gill = Rgb(f.Extra2);
        var eyeC = Rgb(f.EyeColour);
        bool child = f.Child;
        float k = child ? 0.88f : 1f, es = child ? 1.2f : 1f;
        float cx = 0.5f, cy = child ? 0.52f : 0.48f;
        var (rx, ry, pw, taper) = f.Head.Id switch
        {
            "round" => (0.23f, 0.21f, 2f, 0.04f),
            "flat" => (0.29f, 0.165f, 2.5f, 0f),
            "snout" => (0.24f, 0.2f, 2.1f, 0.16f),
            _ => (0.27f, 0.19f, 2.3f, 0.05f),
        };
        rx *= k;
        ry *= k;
        var head = new HeadShape(cx, cy, rx, ry, pw, taper);
        float ex = rx * 0.64f, ey = cy - ry * 0.18f, my = cy + ry * 0.42f;
        var line = skin.Darkened(0.6f);
        string mark = f.Mark.Id, wear = f.Hair.Id;
        var blots = new List<Vector3>();
        if (mark is "spots" or "mosaic")
            for (int i = 0; i < (mark == "spots" ? 12 : 9); i++)
                blots.Add(new Vector3(cx + b.R(-rx, rx), cy + b.R(-ry, ry), b.R(0.02f, mark == "spots" ? 0.03f : 0.06f)));
        var alt = skin.Luminance > 0.5f ? skin.Darkened(0.45f) : skin.Lightened(0.5f);
        Color SkinAt(float x, float y)
        {
            var c = skin;
            foreach (var bl in blots)
                if (new Vector2(x - bl.X, y - bl.Y).Length() < bl.Z) c = mark == "spots" ? skin.Darkened(0.4f) : alt;
            if (mark == "chin" && y > my - 0.01f) c = c.Lerp(new Color(0.96f, 0.92f, 0.88f), 0.45f);
            return c;
        }

        // Ornaments, marks and features in front.
        if (wear == "pearl")
        {
            b.G('o', cx, cy - ry * 0.62f, 0.07f * k, new Color(0.97f, 0.95f, 0.92f), 0, Anim.Sheen);
            b.G('·', cx - 0.008f, cy - ry * 0.62f - 0.008f, 0.04f, Colors.White);
            b.Glow(cx, cy - ry * 0.62f, 0.045f, new Color(0.85f, 0.9f, 1f));
        }
        if (wear == "circlet")
        {
            var jade = Hex(0x52b888);
            b.G('♦', cx, cy - ry * 0.58f, 0.06f * k, jade.Lightened(0.35f), 0, Anim.Twinkle, 0, 1f);
            b.Arc(cx, cy + ry * 0.1f, rx * 0.86f, ry * 0.72f, MathF.PI + 0.45f, MathF.Tau - 0.45f, 0.015f, (x, y, a, _) => b.G('=', x, y, 0.05f, Sh(jade, 0.2f), a, Anim.Sheen));
        }
        if (mark == "speckled")
            for (int i = 0; i < 26; i++)
            {
                float x = cx + b.R(-rx, rx), y = cy + b.R(-ry, ry);
                if (head.In(x, y)) b.G(b.Pick(".·"), x, y, 0.036f, skin.Darkened(0.5f));
            }
        if (mark == "flecks")
            for (int i = 0; i < 16; i++)
            {
                float x = cx + b.R(-rx, rx), y = cy + b.R(-ry, ry);
                if (head.In(x, y)) b.G('·', x, y, 0.04f, Gold.Lightened(0.3f), 0, Anim.Twinkle, b.R(0, 6), b.R(1f, 2.5f));
            }
        // The smile across the whole face.
        string mouth = f.Mouth.Id;
        float mw = rx * mouth switch { "small" => 0.3f, "grin" => 0.7f, "open" => 0.2f, _ => 0.6f };
        float bow = mouth switch { "grin" => 0.045f, "smile" => 0.032f, "flat" => 0.008f, _ => 0.02f } * k;
        if (mouth == "open")
            b.Fill(new Ell(cx, my + 0.012f, 0.03f * k, 0.022f * k, -0.5f), 0.012f, (x, y, l) => b.G(b.Pick("o@"), x, y, 0.036f, skin.Darkened(0.7f).Lerp(new Color(0.5f, 0.15f, 0.2f), 0.3f)));
        else
        {
            b.Along(t => { float u = t * 2 - 1; return V(cx + u * mw, my + bow * (1 - u * u)); }, 0.012f, (x, y, a, _) => b.G('-', x, y, 0.05f, line, a));
            for (int s = -1; s <= 1; s += 2) b.G(',', cx + s * (mw + 0.008f), my - 0.006f, 0.04f, Sh(skin, -0.45f), s * 0.6f);
            if (mouth == "grin") b.Along(t => { float u = t * 1.6f - 0.8f; return V(cx + u * mw, my + bow * (1 - u * u) + 0.012f); }, 0.013f, (x, y, a, _) => b.G('-', x, y, 0.04f, Sh(skin, -0.25f), a));
        }
        for (int s = -1; s <= 1; s += 2) b.G('.', cx + s * 0.024f * k, cy + ry * 0.08f, 0.04f, line);
        // Eyes: small, wide-set, beady.
        float er = (f.Eyes.Id == "big" ? 0.034f : 0.026f) * k * es;
        bool ringed = f.EyeColour.Id == "gold";
        for (int s = -1; s <= 1; s += 2)
        {
            float ix = cx + s * ex;
            if (f.Eyes.Id == "sleepy")
                b.Arc(ix, ey + er * 0.2f, er * 1.25f, er * 1.05f, MathF.PI + 0.15f, MathF.Tau - 0.15f, 0.011f, (x, y, a, _) => b.G('-', x, y, 0.046f, Sh(skin, -0.45f), a));
            b.G('·', ix - er * 0.35f, ey - er * 0.4f, 0.04f * es, Colors.White, 0, f.Eyes.Id == "bright" ? Anim.Twinkle : Anim.None, 0, 1.3f);
            if (f.Eyes.Id == "bright") b.G('·', ix + er * 0.3f, ey + er * 0.2f, 0.03f, Colors.White with { A = 0.7f });
            b.G('•', ix, ey, er * 2.0f, ringed ? new Color(0.04f, 0.04f, 0.05f) : eyeC.Luminance < 0.2f ? new Color(0.04f, 0.04f, 0.05f) : eyeC.Darkened(0.5f));
            b.G('O', ix, ey, er * 2.6f, ringed ? eyeC : eyeC.Luminance < 0.2f ? new Color(0.12f, 0.12f, 0.14f) : eyeC);
            b.Arc(ix, ey, er * 1.35f, er * 1.3f, 0, MathF.Tau, 0.012f, (x, y, a, _) => b.G('-', x, y, 0.038f, Sh(skin, -0.35f) with { A = 0.7f }, a));
            b.Mask(new Ell(ix, ey, er * 1.2f, er * 1.2f));
        }

        // The head: wet skin catching the light.
        Shade(b, head, SkinAt, SkinRamp, 0.18f, 0.62f, sheen: 0.3f);

        // The gills behind it: three fronds a side, feathered with barbs, swaying.
        var (angles, len, curl, barb, waves) = f.Extra.Id switch
        {
            "short" => (new[] { -0.75f, -0.3f, 0.12f }, 0.075f, 0.1f, 0.018f, 0f),
            "fanned" => (new[] { -1.0f, -0.35f, 0.32f }, 0.13f, 0.1f, 0.024f, 0f),
            "swept" => (new[] { -1.2f, -0.85f, -0.5f }, 0.15f, -0.35f, 0.024f, 0f),
            "curled" => (new[] { -0.8f, -0.3f, 0.15f }, 0.13f, 2.6f, 0.02f, 0f),
            "drooping" => (new[] { -0.15f, 0.3f, 0.7f }, 0.14f, 0.5f, 0.024f, 0f),
            "frilly" => (new[] { -0.75f, -0.28f, 0.18f }, 0.13f, 0.15f, 0.03f, 1f),
            _ => (new[] { -0.78f, -0.3f, 0.14f }, 0.155f, 0.2f, 0.026f, 0f),
        };
        len *= k;
        float barbStep = waves > 0 ? 0.013f : 0.016f;
        for (int s = -1; s <= 1; s += 2)
            for (int i = 0; i < 3; i++)
            {
                var root = V(cx + s * rx * 0.86f, cy - ry * 0.42f + i * ry * 0.34f);
                float a0 = angles[i];
                float c = curl, w = waves;
                // heading along the frond (right side; mirrored left), curling up (or round, curled ones) toward its tip
                Func<float, float> heading = t =>
                {
                    float a = a0 - c * t * t * (c > 1 ? 1.4f : 1f) + w * 0.35f * MathF.Sin(t * 14f);
                    return s > 0 ? a : MathF.PI - a;
                };
                var path = Path(root, len * (i == 1 ? 1.08f : 1f), heading);
                float phase = b.R(0, 6.28f);
                b.Along(path, barbStep, (x, y, a, t) =>
                {
                    if (t < 0.12f) return;
                    float bl = barb * k * (1 - 0.45f * t);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float ba = a + side * 0.95f; // barbs lean toward the tip
                        float bx = x + MathF.Cos(ba) * bl * 0.55f, by = y + MathF.Sin(ba) * bl * 0.55f;
                        b.G('-', bx, by, 0.044f + bl * 0.6f, Sh(gill, 0.15f + t * 0.4f + b.R(-0.1f, 0.1f)), ba, Anim.Sway, phase + t * 2, 1.3f, t, 0.012f);
                    }
                }, hidden: true);
                b.Along(path, 0.014f, (x, y, a, t) => b.G('-', x, y, 0.052f, Sh(gill, -0.2f + t * 0.25f), a, Anim.Sway, phase + t * 2, 1.3f, t, 0.012f), hidden: true);
                if (wear == "rings" && i == 1)
                {
                    var p = path(0.38f);
                    b.G('o', p.X, p.Y, 0.05f, Gold.Lightened(0.15f), 0, Anim.Sway | Anim.Sheen, phase + 0.8f, 1.3f, 0.38f, 0.012f);
                }
                if (wear == "beads" && i == 2)
                {
                    var p = path(0.5f);
                    for (int j = 1; j <= 4; j++)
                        b.G('o', p.X, p.Y + j * 0.022f, 0.042f, Hex(0xf2835e).Lightened(j % 2 * 0.2f), 0, Anim.Sway, phase + 1, 1.3f, 0.5f + j * 0.12f, 0.012f);
                }
            }
        float nb = cy + ry + 0.03f;
        Neck(b, cx, cy + ry * 0.6f, nb + 0.02f, 0.13f * k, skin);
        // A lacquered robe crossed at the throat.
        var trim = cloth.Lerp(Gold, 0.55f);
        b.Line(cx - 0.11f * k, nb + 0.005f, cx + 0.06f * k, 1.0f, 0.015f, (x, y, a, _) => b.G('=', x, y, 0.056f, Sh(trim, 0.3f), a, Anim.Sheen));
        b.Line(cx + 0.11f * k, nb + 0.005f, cx + 0.005f, nb + 0.08f, 0.015f, (x, y, a, _) => b.G('=', x, y, 0.056f, Sh(trim, -0.05f), a));
        Shade(b, Bust(cx, nb, 0.42f * k), (_, _) => cloth, ClothRamp, 0.1f, 0.6f);
        Bubbles(b);
        Backdrop(b, new Color(0.4f, 0.8f, 0.85f), cx, cy);
    }
}
