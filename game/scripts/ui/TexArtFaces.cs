using System;
using System.Collections.Generic;
using Colony.Core.Agents;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Colonists' faces (docs/design/people.md, Faces) as an ASCII shader with free strokes over it. Most of the picture
/// (skin, clothes, the mass of hair, the night behind) is a texture: one fine grid of upright glyphs for the whole
/// portrait, each cell the ramp's glyph for the light there (denser where lit), dithered, in the part's colour lit or
/// shaded. A face is lit as a surface (<see cref="LitFace"/>): a height map of its features shaded by its slope to a
/// soft light from the top left; sleek and wet skin catches a passing sheen. Over it, placed freely, sized and turned:
/// eyes (almonds under their lids, iris, glint; an alien's glossy dark almonds), brows of fine hairs, mouths, hair and beard strands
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
        // framed close: head and shoulders fill the portrait (what spills past its edge is dropped)
        float z = f.Alien ? 1.25f : 1.3f, pivotY = f.Alien ? 0.32f : f.Kaijin ? 0.45f : 0.42f;
        s.Marks = Zoom(s.Marks, z, 0.5f, pivotY);
        for (int i = 0; i < s.Glows.Length; i++)
        {
            var g = s.Glows[i];
            s.Glows[i] = ((g.X - 0.5f) * z + 0.5f, (g.Y - pivotY) * z + pivotY, g.R * z, g.C, g.Pulse);
        }
        s.Plate = f.Alien ? new Color(0.035f, 0.04f, 0.085f) : f.Kaijin ? new Color(0.02f, 0.06f, 0.075f) : new Color(0.075f, 0.052f, 0.04f);
        return FaceCache[key] = s;
    }

    /// <summary>Marks scaled by <paramref name="z"/> about a point (their motion with them), those left outside the unit square dropped.</summary>
    private static Mark[] Zoom(Mark[] marks, float z, float px, float py)
    {
        var kept = new List<Mark>(marks.Length);
        foreach (var m0 in marks)
        {
            var m = m0;
            m.X = (m.X - px) * z + px;
            m.Y = (m.Y - py) * z + py;
            if (m.X < -0.01f || m.X > 1.01f || m.Y < -0.01f || m.Y > 1.01f) continue;
            m.S *= z;
            if ((m.A & Anim.Sway) != 0) m.V *= z;
            if ((m.A & (Anim.Drift | Anim.Bob)) != 0) { m.U *= z; m.V *= z; }
            kept.Add(m);
        }
        return kept.ToArray();
    }

    // ---- Shapes and textures for faces -------------------------------------------------------------------------------

    /// <summary>A head: a superellipse (<c>p</c> 2 round, higher squarer), narrowing toward the chin by <c>taper</c>, with
    /// a notch at the crown (a heart-shaped head); <c>grow</c> swells it all round (hair over it).</summary>
    private sealed class HeadShape : Shape
    {
        public readonly float Cx, Cy, Rx, Ry, P, Taper, Notch;
        /// <summary>If set, the head's outline: its half-width (a share of <see cref="Rx"/>) by height (-1 the crown, 1 the
        /// chin), in place of the superellipse: temples, cheekbones, a jaw's angle, a chin.</summary>
        public readonly Func<float, float>? Profile;
        /// <summary>How far each side wanders from the other (no face is symmetrical), and where.</summary>
        public readonly float Asym, PhaseL, PhaseR;
        public HeadShape(float cx, float cy, float rx, float ry, float p = 2, float taper = 0, float notch = 0, float grow = 0,
            Func<float, float>? profile = null, float asym = 0, float phaseL = 0, float phaseR = 0)
        {
            Cx = cx; Cy = cy; Rx = rx + grow; Ry = ry + grow; P = p; Taper = taper; Notch = notch;
            Profile = profile; Asym = asym; PhaseL = phaseL; PhaseR = phaseR;
            float span = Rx * (1 + taper) * (1 + asym) * (profile != null ? 1.08f : 1);
            X0 = cx - span - 0.01f; X1 = cx + span + 0.01f; Y0 = cy - Ry; Y1 = cy + Ry;
        }
        /// <summary>Half its width at a height (the two sides' mean).</summary>
        public float HalfW(float y) => (HalfW(y, -1) + HalfW(y, 1)) * 0.5f;
        /// <summary>Half its width at a height on one side (-1 left, 1 right).</summary>
        public float HalfW(float y, int side)
        {
            float ny = (y - Cy) / Ry;
            if (ny <= -1 || ny >= 1) return 0;
            float w = Profile != null ? Rx * MathF.Max(0, Profile(ny))
                : Rx * (1 - Taper * ny) * MathF.Pow(1 - MathF.Pow(MathF.Abs(ny), P), 1 / P);
            if (Asym > 0) w *= 1 + Asym * MathF.Sin(ny * 4.3f + (side < 0 ? PhaseL : PhaseR));
            return w;
        }
        public override bool In(float x, float y)
        {
            float dx = x - Cx;
            if (MathF.Abs(dx) > HalfW(y, dx < 0 ? -1 : 1)) return false;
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

    /// <summary>A smooth curve through points (x, y pairs, x rising), Catmull-Rom between them, flat past the ends.</summary>
    private static Func<float, float> Spline(params float[] p)
    {
        int n = p.Length / 2;
        return x =>
        {
            if (x <= p[0]) return p[1];
            if (x >= p[(n - 1) * 2]) return p[(n - 1) * 2 + 1];
            int i = 0;
            while (i < n - 2 && x > p[(i + 1) * 2]) i++;
            float x1 = p[i * 2], x2 = p[i * 2 + 2];
            float y0 = p[Math.Max(0, i - 1) * 2 + 1], y1 = p[i * 2 + 1], y2 = p[i * 2 + 3], y3 = p[Math.Min(n - 1, i + 2) * 2 + 1];
            float t = (x - x1) / (x2 - x1), t2 = t * t, t3 = t2 * t;
            return 0.5f * (2 * y1 + (-y0 + y2) * t + (2 * y0 - 5 * y1 + 4 * y2 - y3) * t2 + (-y0 + 3 * y1 - 3 * y2 + y3) * t3);
        };
    }

    /// <summary>
    /// A head's outline (half-width by height, for <see cref="HeadShape.Profile"/>) through its landmarks: the crown, the
    /// temples, the cheekbones (the widest, at <paramref name="cheekY"/>), the jaw's angle at <paramref name="jawY"/> and the
    /// chin, each nudged a little by <paramref name="b"/> so no two heads share one.
    /// </summary>
    private static Func<float, float> Skull(B b, float crown, float temple, float cheek, float cheekY, float jaw, float jawY, float chin)
    {
        crown += b.R(-0.04f, 0.04f); temple += b.R(-0.03f, 0.03f); cheekY += b.R(-0.05f, 0.05f);
        jaw += b.R(-0.05f, 0.05f); jawY += b.R(-0.04f, 0.04f); chin += b.R(-0.06f, 0.06f);
        cheekY = Math.Clamp(cheekY, -0.15f, 0.3f); jawY = Math.Clamp(jawY, cheekY + 0.3f, 0.86f);
        return Spline(-1f, 0f, -0.94f, crown * 0.5f, -0.8f, crown * 0.8f, -0.5f, temple, -0.2f, (temple + cheek) * 0.5f + 0.01f,
            cheekY, cheek, (cheekY + jawY) * 0.5f, (cheek + jaw) * 0.5f + 0.02f, jawY, jaw, 0.9f, (jaw + chin) * 0.5f, 0.965f, chin, 1f, 0f);
    }

    /// <summary>A soft unevenness over a picture (skin's blotches, cloth's wear): a few waves at odd angles, about -1..1.</summary>
    private static Func<float, float, float> Mottle(B b, float scale = 1)
    {
        float p1 = b.R(0, 6.28f), p2 = b.R(0, 6.28f), p3 = b.R(0, 6.28f), a = b.R(0, 3.14f);
        float ca = MathF.Cos(a), sa = MathF.Sin(a);
        return (x, y) =>
        {
            float u = (x * ca + y * sa) * scale, v = (-x * sa + y * ca) * scale;
            return 0.5f * MathF.Sin(u * 31f + p1) * MathF.Sin(v * 27f + p2) + 0.35f * MathF.Sin(u * 67f + v * 19f + p3) + 0.15f * MathF.Sin(v * 113f + p1 * 2);
        };
    }

    /// <summary>A skin as the portrait shows it: the darkest lifted a little, as a lamp would, so a face never sinks into the night.</summary>
    private static Color Lit(Color skin) => (skin.Luminance < 0.4f ? skin.Lightened((0.4f - skin.Luminance) * 0.9f) : skin).Lightened(0.1f);

    /// <summary>Hair: strands along a flow (radians at a point), varied in shade, swaying by how far they hang
    /// (<paramref name="weight"/> 0 at the root, 1 at the tips). Not oriented: curls, turned at random.</summary>
    private static Tex HairTex(B b, Color c, Func<float, float, float> flow, Func<float, float, float> weight, string glyphs = "|/\\|!",
        float size = 0.062f, float vary = 0.24f, float sway = 0.004f, bool orient = true, float alpha = 1f) =>
        (x, y, l) =>
        {
            char g = b.Pick(glyphs);
            float rot = orient ? Orient(g, flow(x, y)) + b.R(-0.08f, 0.08f) : b.R(-0.7f, 0.7f);
            b.G(g, x, y, size * 0.56f * b.R(0.85f, 1.15f), Sh(c, l * 1.05f + b.R(-vary * 0.5f, vary * 0.5f)) with { A = alpha }, rot, Anim.Sway, b.R(0, 6.28f),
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
    private const float CellW = 0.0062f, CellH = 0.0108f;

    /// <summary>Ramps from shadow to light (denser glyphs brighter on the dark).</summary>
    private const string SkinRamp = " .,:-=+*#%@", ClothRamp = ".,:;=≡#", HairRamp = ".:;!|", BackRamp = "    ..·";

    /// <summary>A soft bump (0..1) round a point: the unit of a face's relief.</summary>
    private static float Bump(float x, float y, float cx, float cy, float sx, float sy)
    {
        float u = (x - cx) / sx, v = (y - cy) / sy;
        return MathF.Exp(-(u * u + v * v));
    }

    /// <summary>Skin lit and shaded as skin is: shadows warm and deep (blood under it), lights toward a warm white.</summary>
    private static Color SkinTone(Color c, float l) =>
        l < 0 ? c.Lerp(c.Darkened(0.55f).Lerp(new Color(0.32f, 0.08f, 0.1f), 0.2f), MathF.Min(1, -l) * 0.85f)
              : c.Lerp(c.Lightened(0.32f).Lerp(new Color(1f, 0.95f, 0.86f), 0.15f), MathF.Min(1, l) * 0.6f);

    /// <summary>
    /// A face lit as a surface is: its height is the round of the head plus <paramref name="features"/> (brow, sockets,
    /// nose, cheekbones, lips, chin, in the portrait's units), and its light the slope of that surface turned to a light
    /// from the top left and in front, with the hollows darkened (the light never reaches into them).
    /// </summary>
    /// <remarks>What makes it stand out of the page: the shadows the features cast on it (the nose's across the cheek, the
    /// brow's into the sockets: the light is marched over the height field), <paramref name="cast"/> shadows from things
    /// off it (a fringe of hair), a core shadow where the round turns away, and a glint where the surface faces the light
    /// (<paramref name="gloss"/>: wet skins more).</remarks>
    private static Fn LitFace(HeadShape head, Func<float, float, float> features, float ambient = 0f, Func<float, float, float>? cast = null, float gloss = 0.25f)
    {
        var L = new Vector3(-0.52f, -0.5f, 0.69f).Normalized(); // three-quarter light: the far side of the face turns into shadow
        var Ls = new Vector3(-0.58f, -0.6f, 0.55f).Normalized(); // the shadows from a lower light: longer, so they read
        var Hv = (L + new Vector3(0, 0, 1)).Normalized();
        float H(float x, float y)
        {
            float hw = head.HalfW(y, x < head.Cx ? -1 : 1);
            float ny = (y - head.Cy) / head.Ry, u = hw > 0.0001f ? (x - head.Cx) / hw : 1;
            float round = head.Rx * 0.8f * MathF.Sqrt(MathF.Max(0, 1 - u * u)) * MathF.Sqrt(MathF.Max(0, 1 - ny * ny * ny * ny));
            return round + features(x, y);
        }
        return new Fn(head.X0, head.Y0, head.X1, head.Y1, head.In, (x, y) =>
        {
            const float e = 0.004f;
            float h0 = H(x, y);
            float hx = (H(x + e, y) - H(x - e, y)) / (2 * e), hy = (H(x, y + e) - H(x, y - e)) / (2 * e);
            var n = new Vector3(-hx, -hy, 1).Normalized();
            float lam = MathF.Max(0, (n.Dot(L) + 0.35f) / 1.35f); // wrapped: soft light, as skin scatters it
            float hollow = MathF.Min(0, features(x, y)) * 14f;
            float shadow = 0;
            for (int i = 1; i <= 7; i++)
            {
                float s = i * 0.0065f;
                float over = H(x + Ls.X * s, y + Ls.Y * s) - (h0 + Ls.Z * s);
                if (over > 0) shadow = MathF.Max(shadow, MathF.Min(1, over / 0.003f) * (1 - i * 0.06f));
            }
            float v = lam * 1.9f - 1.05f + ambient + hollow - shadow * 1.1f - (cast?.Invoke(x, y) ?? 0);
            // cel-shaded: a lit tone, a mid tone, a shadow and the core of the shadow, narrow soft edges between them
            float Step(float e0, float w) => Math.Clamp((v - e0) / w + 0.5f, 0, 1);
            float tone = -0.62f + 0.3f * Step(-0.85f, 0.1f) + 0.47f * Step(-0.35f, 0.1f) + 0.42f * Step(0.3f, 0.1f);
            float spec = MathF.Pow(MathF.Max(0, n.Dot(Hv)), 50f) * gloss * 3.2f * (1 - shadow);
            return spec > 0.5f ? MathF.Max(tone, 0.95f) : tone;
        });
    }

    /// <summary>Fine flecks over a head's skin (pores, a glisten), scattered where nothing covers it.</summary>
    private static void Flecks(B b, HeadShape head, Color c, int n, float alpha)
    {
        for (int i = 0; i < n; i++)
        {
            float x = head.Cx + b.R(-head.Rx, head.Rx), y = head.Cy + b.R(-head.Ry, head.Ry);
            if (!head.In(x, y) || b.Hidden(x, y)) continue;
            b.G(b.Pick(".·"), x, y, 0.016f, c with { A = alpha * b.R(0.6f, 1f) }, 0);
        }
    }

    /// <summary>Cloth that has been lived in: faded unevenly, with a stain or two (ragged at the edge) where something spilled.</summary>
    private static Func<float, float, Color> Worn(B b, Color cloth, float cx, float top, int stains, float fade = 0.07f)
    {
        var mottle = Mottle(b, 0.6f);
        var spots = new Vector4[stains];
        for (int i = 0; i < stains; i++) spots[i] = new Vector4(cx + b.R(-0.3f, 0.3f), b.R(top + 0.07f, 0.95f), b.R(0.02f, 0.045f), b.R(0, 6.28f));
        var dirt = cloth.Darkened(0.4f).Lerp(new Color(0.3f, 0.24f, 0.16f), 0.35f);
        return (x, y) =>
        {
            float m = mottle(x, y);
            var c = m > 0 ? cloth.Darkened(m * fade) : cloth.Lightened(-m * fade * 0.8f);
            foreach (var s in spots)
            {
                float dx = x - s.X, dy = y - s.Y, ang = MathF.Atan2(dy, dx);
                float d = MathF.Sqrt(dx * dx + dy * dy) / (s.Z * (1 + 0.28f * MathF.Sin(ang * 3 + s.W) + 0.12f * MathF.Sin(ang * 7 - s.W)));
                if (d < 1) c = c.Lerp(dirt, (1 - d * d) * 0.45f + (d > 0.8f ? 0.15f : 0)); // a tide line at its edge
            }
            return c;
        };
    }

    /// <summary>A patch sewn over a worn place: a square of other cloth, a little askew, stitched round with big stitches.</summary>
    private static void Patch(B b, Shape over, Color cloth, float x, float y, float w, float h)
    {
        float rot = b.R(-0.35f, 0.35f), ca = MathF.Cos(rot), sa = MathF.Sin(rot), r = MathF.Max(w, h) * 1.5f;
        var pc = cloth.Lerp(b.R() < 0.5f ? Leather : new Color(0.6f, 0.55f, 0.42f), b.R(0.5f, 0.75f));
        var thread = cloth.Lightened(0.35f).Lerp(new Color(0.85f, 0.8f, 0.65f), 0.4f);
        Vector2 At(float u, float v) => V(x + u * ca - v * sa, y + u * sa + v * ca);
        bool In(float px, float py)
        {
            float dx = px - x, dy = py - y, u = dx * ca + dy * sa, v = -dx * sa + dy * ca;
            return MathF.Abs(u) < w && MathF.Abs(v) < h && over.In(px, py);
        }
        for (int e = 0; e < 4; e++)
            for (float t = -0.85f; t <= 0.86f; t += 0.85f / MathF.Max(2, (e < 2 ? w : h) / 0.012f))
            {
                var p = e switch { 0 => At(t * w, -h), 1 => At(t * w, h), 2 => At(-w, t * h), _ => At(w, t * h) };
                if (over.In(p.X, p.Y) && b.R() > 0.08f) b.G(b.Pick("++x"), p.X, p.Y, 0.02f, thread with { A = 0.8f }, rot + b.R(-0.2f, 0.2f));
            }
        Shade(b, new Fn(x - r, y - r, x + r, y + r, In, (_, _) => 0), (_, _) => pc, ClothRamp, 0.08f, 0.6f);
    }

    /// <summary>A hard suit's knocks: pale scratches in little clusters, a scorch or two.</summary>
    private static void Scuffs(B b, Shape over, Color cloth, int n)
    {
        for (int i = 0, tries = 0; i < n && tries < 30; tries++)
        {
            float x = b.R(over.X0, over.X1), y = b.R(over.Y0 + 0.04f, MathF.Min(over.Y1, 0.85f));
            if (!over.In(x, y)) continue;
            i++;
            if (b.R() < 0.2f) { b.G('*', x, y, 0.03f, cloth.Darkened(0.6f) with { A = 0.5f }, b.R(0, 3f)); continue; }
            float a = b.R(-0.9f, 0.9f);
            for (int j = 0, m = (int)b.R(1, 4); j < m; j++)
                b.G('-', x + j * 0.004f, y + j * 0.005f, b.R(0.018f, 0.03f), cloth.Lightened(0.45f) with { A = b.R(0.4f, 0.7f) }, a + b.R(-0.15f, 0.15f));
        }
    }

    /// <summary>Loose threads hanging from an edge.</summary>
    private static void Threads(B b, float x, float y, Color c, int n)
    {
        for (int i = 0; i < n; i++)
        {
            float a = MathF.PI / 2 + b.R(-0.5f, 0.5f), len = b.R(0.012f, 0.03f);
            b.Stroke(Bez(V(x, y), V(x + MathF.Cos(a) * len * 0.5f + b.R(-0.006f, 0.006f), y + MathF.Sin(a) * len * 0.5f), V(x + MathF.Cos(a) * len, y + MathF.Sin(a) * len)),
                0.004f, "-", 0.014f, _ => c with { A = 0.7f });
            x += b.R(-0.01f, 0.01f);
        }
    }

    /// <summary>A face's small flaws, where <paramref name="ok"/> allows: moles (some raised, with a glint), a red spot,
    /// a pale healed nick.</summary>
    private static void Blemishes(B b, HeadShape head, Color skin, int n, Func<float, float, bool> ok)
    {
        for (int i = 0, tries = 0; i < n && tries < 40; tries++)
        {
            float x = head.Cx + b.R(-head.Rx, head.Rx), y = head.Cy + b.R(-head.Ry, head.Ry);
            if (!head.In(x, y) || !ok(x, y)) continue;
            i++;
            float kind = b.R();
            if (kind < 0.55f)
            {
                float r = b.R(0.014f, 0.026f);
                b.G('●', x, y, r, skin.Darkened(b.R(0.4f, 0.6f)).Lerp(new Color(0.35f, 0.2f, 0.12f), 0.3f) with { A = b.R(0.7f, 0.95f) });
                if (r > 0.02f) b.G('·', x - r * 0.15f, y - r * 0.2f, 0.012f, skin.Lightened(0.3f) with { A = 0.5f });
            }
            else if (kind < 0.8f)
                b.G('•', x, y, b.R(0.014f, 0.02f), skin.Lerp(new Color(0.85f, 0.3f, 0.3f), 0.55f) with { A = 0.7f });
            else
                b.G('/', x, y, b.R(0.02f, 0.03f), skin.Lightened(0.22f) with { A = 0.6f }, b.R(-0.6f, 0.6f));
        }
    }

    /// <summary>A cartoon's ink line round a head, broken where hair already covers it: drawn by hand, so it wavers,
    /// thickens and thins, and lifts off the page here and there.</summary>
    /// <remarks>The line is heavier on the shadow side (the lower right) and fine where the light falls; inside it on
    /// that side runs a thin rim of <paramref name="rim"/>, the night's own light catching the edge from behind, which
    /// lifts the head off the dark.</remarks>
    private static void Outline(B b, HeadShape head, Color ink, float size = 0.03f, Color? rim = null)
    {
        var rimDir = new Vector2(0.8f, 0.6f);
        for (int s = -1; s <= 1; s += 2)
        {
            int side = s, gap = 0;
            float ph = b.R(0, 6.28f), ph2 = b.R(0, 6.28f);
            Vector2 At(float t, float inset)
            {
                float y = head.Cy - head.Ry * 0.985f * MathF.Cos(t * MathF.PI);
                float wob = 0.0018f * MathF.Sin(t * 23f + ph) + 0.001f * MathF.Sin(t * 57f + ph2);
                return V(head.Cx + side * (head.HalfW(y, side) + wob - inset), y + (inset > 0 && t > 0.97f ? -inset : 0));
            }
            // how squarely the edge here faces the lower right
            float Facing(float t) { float th = t * MathF.PI; return MathF.Max(0, side * MathF.Sin(th) * rimDir.X - MathF.Cos(th) * rimDir.Y); }
            b.Along(t => At(t, 0), 0.0045f, (x, y, a, t) =>
            {
                if (gap > 0) { gap--; return; }
                if (b.R(0, 1) < 0.025f) { gap = (int)b.R(1, 4); return; }
                float weight = 0.7f + 0.75f * Facing(t);
                b.G('-', x, y, size * weight * b.R(0.85f, 1.1f), ink with { A = ink.A * b.R(0.8f, 1f) }, a);
            }, hidden: true);
            if (rim is { } rc)
                b.Along(t => At(t, 0.0065f), 0.004f, (x, y, a, t) =>
                {
                    float f = Facing(t);
                    if (f < 0.35f) return;
                    b.G('-', x, y, 0.024f, rc with { A = MathF.Min(1, (f - 0.35f) * 2.2f) * 0.85f }, a);
                }, hidden: true);
        }
    }

    /// <summary>Cloth's folds: soft vertical creases falling from the shoulders, a shadow under the neckline.</summary>
    private static Func<float, float, float> Folds(float cx, float top, int seed) => (x, y) =>
    {
        float d = y - top;
        float fold = 0.22f * MathF.Sin((x - cx) * 46f + seed % 7 + MathF.Sin(y * 8f + seed % 5) * 1.6f) * Math.Clamp(d * 6f, 0, 1);
        return fold - 0.4f * Bump(x, y, cx, top + 0.02f, 0.11f, 0.025f);
    };

    /// <summary>
    /// Shades a shape as an ASCII shader does: every cell of the portrait's grid inside it (and not already taken by a
    /// shape before it) gets the ramp's glyph for the light there, upright, in the colour lit or shaded. One grid for the
    /// whole portrait, so neighbouring parts meet cell to cell. <paramref name="sheen"/> of the cells catch a passing
    /// sheen (wet or sleek skin).
    /// </summary>
    private static void Shade(B b, Shape sh, Func<float, float, Color> col, string ramp, float lift = 0, float contrast = 1, float sheen = 0,
        float alpha = 1, bool hide = true, float dither = 0.08f, Func<float, float, float> relief = null, bool skin = false)
    {
        int i0 = (int)MathF.Floor(sh.X0 / CellW), i1 = (int)MathF.Ceiling(sh.X1 / CellW);
        int j0 = (int)MathF.Floor(sh.Y0 / CellH), j1 = (int)MathF.Ceiling(sh.Y1 / CellH);
        for (int j = Math.Max(0, j0); j <= j1; j++)
        for (int i = Math.Max(0, i0); i <= i1; i++)
        {
            float x = (i + 0.5f) * CellW, y = (j + 0.5f) * CellH;
            if (x > 1 || y > 1 || !sh.In(x, y) || b.Hidden(x, y)) continue;
            float lit = sh.Light(x, y) * contrast + lift + (relief?.Invoke(x, y) ?? 0);
            float l = Math.Clamp(lit + b.R(-dither, dither), -1f, 1f); // dithered: no bands of one glyph
            char g = Ramp(ramp, l);
            if (g == ' ') continue;
            var c = skin ? SkinTone(col(x, y), Math.Clamp(lit, -1f, 1f)) : Sh(col(x, y), l * 0.6f);
            b.G(g, x, y, CellH * 0.92f, c with { A = alpha }, 0, sheen > 0 && b.R() < sheen ? Anim.Sheen : Anim.None);
        }
        if (hide) b.Mask(sh);
    }

    /// <summary>A mass of hair: free strands over a shaded base of the same hair, darker.</summary>
    /// <remarks>Shaded as a volume: darker toward its lower-right edge, where it turns from the light, and lit along its
    /// upper-left edge.</remarks>
    private static void HairMass(B b, Shape sh, Color hair, Tex strands, float step = 0.03f)
    {
        float Edge(float x, float y) => (sh.In(x + 0.026f, y + 0.022f) ? 0 : -0.55f) + (sh.In(x - 0.026f, y - 0.022f) ? 0 : 0.25f);
        b.Fill(sh, step * 0.58f, (x, y, l) => strands(x, y, l + Edge(x, y)), 0.6f, hide: false);
        Shade(b, sh, (_, _) => hair.Darkened(0.2f), HairRamp, -0.05f, 1.25f, relief: Edge);
    }

    /// <summary>The night behind a face: a faint glow of the shader round the head, fading to the corners, with the
    /// figure's shadow thrown on it down and to the right (<paramref name="caster"/>: what stands in front).</summary>
    private static void Backdrop(B b, Color tint, float cx, float cy, Func<float, float, bool>? caster = null)
    {
        Shade(b, new Fn(0, 0, 1, 1, (_, _) => true, (x, y) =>
            {
                float l = 0.9f - 2.6f * new Vector2(x - cx, (y - cy) * 0.8f).Length();
                if (caster != null && caster(x - 0.045f, y - 0.035f)) l -= 0.9f;
                return l;
            }), (_, _) => tint, BackRamp, alpha: 0.16f, hide: false, dither: 0.3f);
    }

    /// <summary>A neck, shaded, darker under the chin.</summary>
    private static void Neck(B b, float cx, float top, float bottom, float r, Color skin, float chin)
    {
        Shade(b, new Cyl(top, bottom, cx, r, upright: true), (_, _) => skin, SkinRamp, 0.05f, 0.6f,
            relief: (x, y) => -0.9f * Math.Clamp(1 - (y - chin) / 0.05f, 0, 1) - 0.25f * MathF.Abs(x - cx) / r, skin: true);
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
        var skin = Lit(Rgb(f.Skin));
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
        rx *= k * 1.08f;
        ry *= k * 1.08f;
        // the skull: flat-crowned, with cheekbones, a jaw's angle and a chin; women's jaws softer, children's rounder
        var (temple, cheekY, jaw, jawY, chinW) = f.Head.Id switch
        {
            "square" => (0.95f, 0.1f, 0.93f, 0.74f, 0.46f),
            "long" => (0.9f, 0.02f, 0.76f, 0.66f, 0.3f),
            "broad" => (0.88f, 0.16f, 0.88f, 0.72f, 0.4f),
            _ => (0.93f, 0.08f, 0.82f, 0.7f, 0.34f),
        };
        if (f.Female) { jaw *= 0.9f; chinW *= 0.82f; }
        if (child) { jaw = (jaw + 0.9f) * 0.5f; chinW = (chinW + 0.42f) * 0.5f; cheekY = 0.22f; }
        var skull = Skull(b, 0.9f, temple, 1f, cheekY, jaw, jawY, chinW);
        float asym = b.R(0.018f, 0.038f), phL = b.R(0, 6.28f), phR = b.R(0, 6.28f);
        var head = new HeadShape(cx, cy, rx, ry, pw, taper, profile: skull, asym: asym, phaseL: phL, phaseR: phR);
        float ey = cy - ry * 0.05f, ex = rx * 0.43f;
        float noseY = cy + ry * 0.3f, my = cy + ry * 0.6f, chin = cy + ry;
        var line = skin.Darkened(0.62f);
        string hairId = f.Hair.Id, mark = f.Mark.Id;
        var cheekL = new Vector2(cx - ex * 1.05f, noseY + 0.005f);
        var cheekR = new Vector2(cx + ex * 1.05f, noseY + 0.005f);
        var soot1 = new Vector2(cx + rx * 0.45f, ey + 0.07f);
        var soot2 = new Vector2(cx - rx * 0.25f, cy - ry * 0.6f);
        // skin is never one colour: blotchy, the nose's tip ruddy (more so on the old and the drinkers), the hollows under
        // the eyes darker, a flush of veins on some cheeks
        var mottle = Mottle(b);
        float ruddy = b.R(0.15f, 0.55f) + ((f.Genes >> 47) & 3) * 0.08f, tired = child ? 0.05f : b.R(0.1f, 0.3f);
        var red = new Color(0.82f, 0.36f, 0.32f);
        Color SkinAt(float x, float y)
        {
            var c = skin;
            var p = new Vector2(x, y);
            float m = mottle(x, y);
            c = m > 0 ? c.Lerp(red, m * 0.09f) : c.Darkened(-m * 0.06f);
            float nt = Bump(x, y, cx, noseY + 0.012f * k, 0.03f * k, 0.022f * k);
            if (nt > 0.02f) c = c.Lerp(red, nt * ruddy * 0.5f);
            for (int s = -1; s <= 1; s += 2)
            {
                float ue = Bump(x, y, cx + s * ex * 1.02f, ey + 0.038f * k, 0.04f * k, 0.014f * k);
                if (ue > 0.02f) c = c.Lerp(c.Darkened(0.3f).Lerp(new Color(0.45f, 0.3f, 0.4f), 0.3f), ue * tired);
            }
            float d = MathF.Min((p - cheekL).Length(), (p - cheekR).Length());
            float rosy = mark == "rosy" ? 0.65f : child ? 0.5f : 0.34f;
            if (d < 0.065f) c = c.Lerp(new Color(0.9f, 0.38f, 0.36f), rosy * (1 - d / 0.065f));
            float lipT = Bump(x, y, cx, my + 0.011f * k, 0.046f * k, 0.009f * k); // the lower lip, rosier
            if (lipT > 0.05f) c = c.Lerp(c.Darkened(0.15f).Lerp(new Color(0.72f, 0.32f, 0.3f), 0.4f), lipT * 0.6f);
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

        // Small flaws: a mole or two, a spot, a nick healed pale, broken veins on a cheek; never on children's faces but
        // a spot.
        Blemishes(b, head, skin, child ? 1 : 2 + (int)b.R(0, 3), (x, y) =>
            MathF.Abs(x - cx) < rx * 0.75f && y > ey - 0.06f * k && y < (f.Bearded && f.Beard.Id != "clean" ? noseY + 0.02f : my + 0.04f)
            && !(MathF.Abs(MathF.Abs(x - cx) - ex) < 0.055f && MathF.Abs(y - ey) < 0.03f) && !(MathF.Abs(x - cx) < 0.07f && MathF.Abs(y - my) < 0.025f)
            && !(MathF.Abs(x - cx) < 0.035f && y > ey && y < noseY + 0.03f));
        if (!child && b.R() < 0.35f)
            for (int s = b.R() < 0.5f ? -1 : 1, i = 0; i < 5; i++) // broken veins
            {
                float x0 = cx + s * (ex * 1.15f + b.R(-0.01f, 0.01f)), y0 = noseY - 0.01f + b.R(-0.01f, 0.01f);
                b.G(b.Pick("~-'"), x0 + b.R(-0.015f, 0.015f), y0 + b.R(-0.01f, 0.01f), 0.018f, new Color(0.75f, 0.25f, 0.28f, 0.45f), b.R(0, 3.14f));
            }

        // The moustache, then the mouth under it.
        bool bearded = f.Bearded;
        string beard = bearded ? f.Beard.Id : "none";
        float mTop = noseY + 0.034f * k;
        Func<float, float, float> down = (x, y) => MathF.PI / 2 - (x - cx) / rx * 0.55f;
        switch (f.Moustache.Id)
        {
            case "walrus" or "droop":
            {
                // a mass of hair over the lip, combed down: a walrus's a heavy curtain over the mouth, a droop's thinner
                // with its ends hanging past the corners of the mouth
                bool walrus = f.Moustache.Id == "walrus";
                float half = (walrus ? 0.088f : 0.062f) * k, low = walrus ? my + 0.014f * k : mTop + 0.026f * k;
                float tailX = 0.058f * k, tailLow = my + 0.07f * k;
                var shape = new Fn(cx - half - 0.02f, mTop, cx + half + 0.02f, walrus ? low : tailLow, (x, y) =>
                {
                    float dx = MathF.Abs(x - cx), u = dx / half;
                    float top = mTop + 0.006f * k + u * u * 0.012f * k - (dx < 0.012f ? 0.003f : 0);
                    if (u < 1 && y > top && y < low - u * u * (walrus ? 0.01f : 0.008f) * k) return true;
                    return !walrus && dx > tailX - 0.012f * k && dx < tailX + 0.008f * k && y > top && y < tailLow - (dx - tailX + 0.012f * k) * 0.6f;
                }, (x, y) => Sphere(Math.Clamp((x - cx) / (half * 1.1f), -1f, 1f) * 0.8f, Math.Clamp((y - mTop) / (tailLow - mTop) * 2 - 0.8f, -1f, 1f) * 0.6f));
                HairMass(b, shape, hair, HairTex(b, hair, (x, y) => MathF.PI / 2 - (x - cx) / half * 0.5f, (x, y) => (y - mTop) / 0.06f, "|/\\|", 0.05f, 0.22f, 0.002f), 0.02f);
                break;
            }
            case "handlebar":
                for (int s = -1; s <= 1; s += 2)
                    for (int r = 0; r < 2; r++)
                    {
                        float o = r * 0.008f;
                        b.Stroke(Bez(V(cx + s * 0.008f, mTop + 0.012f + o), V(cx + s * 0.07f * k, mTop + 0.034f + o), V(cx + s * 0.112f * k, mTop - 0.006f + o * 0.5f)),
                            0.009f, "~-", 0.04f, _ => Sh(hair, r == 0 ? 0.25f : -0.15f));
                        b.Arc(cx + s * 0.112f * k, mTop - 0.02f, 0.013f, 0.014f, s > 0 ? MathF.PI * 0.5f : MathF.PI * 0.5f, s > 0 ? -MathF.PI * 0.9f : MathF.PI * 1.9f, 0.012f,
                            (x, y, a, _) => b.G('-', x, y, 0.045f, Sh(hair, 0.1f), a));
                    }
                break;
            case "thin":
                b.Line(cx - 0.042f * k, mTop + 0.014f, cx + 0.042f * k, mTop + 0.014f, 0.008f, (x, y, a, _) => b.G('-', x, y, 0.032f, Sh(hair, -0.1f), a));
                break;
        }
        string mouth = f.Mouth.Id;
        float mw = (mouth is "grin" or "gap" ? 0.064f : 0.056f) * k;
        float bow = mouth switch { "smile" => 0.022f, "grin" or "gap" => 0.026f, "frown" => -0.018f, _ => 0.004f } * k;
        float crook = b.R(-0.0055f, 0.0055f) * k; // every mouth a little crooked: one corner higher
        var lip = skin.Darkened(0.4f).Lerp(new Color(0.6f, 0.22f, 0.22f), 0.35f);
        Func<float, Vector2> mouthLine = t => { float u = t * 2 - 1; return V(cx + u * mw, my + bow * (1 - u * u) - bow * 0.5f + u * crook); };
        b.Along(mouthLine, 0.005f, (x, y, a, t) => b.G('-', x, y, 0.054f, lip.Darkened(0.4f).Lerp(skin.Darkened(0.3f), MathF.Abs(t - 0.5f) * 1.2f) with { A = 1 - MathF.Abs(t - 0.5f) * 0.9f }, a), hidden: true);
        for (int s = -1; s <= 1; s += 2) // the corners tucked in
            b.G('\'', cx + s * mw * 1.02f, my + bow * 0.5f - 0.003f + s * crook, 0.026f, line with { A = 0.6f }, s * 0.5f);
        bool coveredLip = f.Moustache.Id is "walrus" or "droop";
        if (!coveredLip)
        {
            // the upper lip's edge with its bow (two peaks and the dip between), the groove up to the nose
            float lipTop = (f.Female ? 0.011f : 0.008f) * k;
            b.Along(t =>
            {
                float u = t * 1.7f - 0.85f;
                float peaks = 0.0035f * k * (MathF.Exp(-Sq((MathF.Abs(u) - 0.22f) / 0.14f)) - 0.6f * MathF.Exp(-Sq(u / 0.08f)));
                return V(cx + u * mw, my + bow * (1 - u * u) - bow * 0.5f + u * crook - lipTop * (1 - u * u * 0.8f) - peaks);
            }, 0.005f, (x, y, a, t) => b.G('-', x, y, 0.022f, lip.Darkened(0.15f) with { A = 0.35f + 0.35f * MathF.Sin(t * MathF.PI) }, a), hidden: true);
            for (int s = -1; s <= 1; s += 2)
                b.G('|', cx + s * 0.007f * k, (my - lipTop + 0.002f + (noseY + 0.03f * k)) * 0.5f, 0.022f, skin.Darkened(0.35f) with { A = 0.35f }, s * 0.12f);
        }
        // the lower lip: its full curve lit along the middle
        b.Along(t => { float u = t * 1.2f - 0.6f; return V(cx + u * mw, my + bow * (1 - u * u) - bow * 0.5f + u * crook + (f.Female ? 0.012f : 0.009f) * k * (1 - u * u)); }, 0.005f,
            (x, y, a, t) => b.G('-', x, y, 0.022f, Sh(lip.Lerp(skin, 0.4f), 0.45f) with { A = 0.3f + 0.4f * MathF.Sin(t * MathF.PI) }, a), hidden: true);

        // Lines a life leaves, on some: laughter's from the nose to the mouth, crow's feet, a furrowed brow; stubble
        // on some clean-shaven men.
        var crease = skin.Darkened(0.45f) with { A = 0.45f };
        int lines = child ? 0 : (int)((f.Genes >> 47) & 3);
        if (lines == 1 || lines == 3)
            for (int s = -1; s <= 1; s += 2)
                b.Stroke(Bez(V(cx + s * 0.04f * k, noseY + 0.01f * k), V(cx + s * 0.06f * k, my - 0.01f), V(cx + s * (mw + 0.01f), my + 0.012f * k)), 0.006f, "|", 0.022f, _ => crease);
        if (lines >= 2)
            for (int s = -1; s <= 1; s += 2)
                for (int i = -1; i <= 1; i++)
                {
                    float a = i * 0.35f;
                    float ox = cx + s * (ex + 0.052f * k), oy = ey + 0.004f;
                    b.Line(ox, oy + i * 0.005f, ox + s * MathF.Cos(a) * 0.022f, oy + i * 0.005f + MathF.Sin(a) * 0.016f, 0.006f,
                        (x, y, aa, _) => b.G('-', x, y, 0.02f, crease, aa));
                }
        if (lines == 3)
            for (int i = 0; i < 2; i++)
                b.Stroke(Bez(V(cx - 0.05f * k, ey - 0.08f * k - i * 0.016f), V(cx, ey - 0.086f * k - i * 0.016f), V(cx + 0.05f * k, ey - 0.08f * k - i * 0.016f)), 0.006f, "~", 0.022f, _ => crease);
        if (!f.Female && !child && (!f.Bearded || f.Beard.Id == "clean") && ((f.Genes >> 49) & 1) == 1)
            for (int i = 0; i < 140; i++)
            {
                float x = cx + b.R(-rx, rx), y = b.R(my - 0.03f, chin);
                if (!head.In(x, y) || MathF.Abs(x - cx) < mw * 1.1f && MathF.Abs(y - my) < 0.016f) continue;
                b.G(b.Pick(".·'"), x, y, 0.016f, hair.Darkened(0.3f) with { A = 0.4f }, b.R(0, 6.28f));
            }
        if (mouth is "grin" or "gap")
        {
            var tooth = new Color(0.82f, 0.78f, 0.68f);
            b.Along(t => { float u = t * 1.4f - 0.7f; return V(cx + u * mw, my + bow * (1 - u * u) - bow * 0.5f + u * crook - 0.006f); }, 0.009f, (x, y, a, t) =>
            {
                if (mouth == "gap" && MathF.Abs(x - cx - 0.006f) < 0.005f) b.G('|', x, y, 0.026f, line, 0);
                else b.G('=', x, y, 0.026f, Sh(tooth, -0.1f - MathF.Abs(t - 0.5f) * 0.8f), a);
            }, hidden: true);
        }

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
            bool covered = f.Moustache.Id is "walrus" or "droop";
            float w0 = rx * (beard == "bushy" ? 1.16f : 1.03f);
            bool Region(float x, float y)
            {
                float dx = x - cx, u = MathF.Abs(dx) / rx;
                float top = cy + ry * (0.22f + 0.4f * MathF.Pow(MathF.Max(0, 1 - u), 1.6f)); // the cheekbones at the sides, under the lip in the middle
                if (y < top || y > bottom) return false;
                if (beard == "chops") return u > 0.5f && u < 1.06f && y < cy + ry * 0.8f && MathF.Abs(dx) < head.HalfW(y) * 1.04f;
                if (beard == "goatee") return y > my + 0.016f && MathF.Abs(dx) < 0.044f * k * (1.15f - 0.55f * (y - my) / (bottom - my));
                if (!covered && Sq(dx / (mw * 1.15f)) + Sq((y - my) / (0.018f * k)) < 1) return false; // the mouth shows (unless a moustache hangs over it)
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
                "bushy" => HairTex(b, hair, down, weight, "~~≈∽", 0.06f, 0.26f, 0.003f, orient: false),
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
        nrx *= k * 1.4f;
        nry *= k * 1.4f;
        float ntx = cx + (f.Nose.Id == "crooked" ? 0.012f : 0), nty = noseY + ndy * k;
        // Only the nostrils are drawn; the rest of the nose is the face's own light (its relief, below).
        for (int s = -1; s <= 1; s += 2)
            b.G(',', ntx + s * nrx * 0.5f, nty + nry * 0.6f, 0.04f, line with { A = 0.9f }, -s * 0.3f);
        b.Arc(ntx, nty + nry * 0.1f, nrx * 1.05f, nry * 1.05f, 0.3f, MathF.PI - 0.3f, 0.004f, (x, y, a, _) => b.G('-', x, y, 0.038f, line.Darkened(0.2f), a)); // the cartoon nose's round underside

        // Brows.
        var brow = Sh(hair, -0.15f);
        float by = ey - 0.05f * k;
        string br = f.Brows.Id;
        float browOff = b.R(-0.006f, 0.006f), browArch = b.R(-0.004f, 0.004f);
        // Brows: fine hairs along the brow's curve, slanting outward, thick at the inner end and thinning out.
        void BrowHairs(Func<float, Vector2> curve, float thick, int s)
        {
            b.Along(curve, 0.0045f, (x, y, a, t) =>
            {
                float w = thick * (1.1f - 0.55f * t);
                for (int n = 0; n < 2; n++)
                {
                    float o = b.R(-w, w);
                    float slant = a + (s > 0 ? -0.35f : 0.35f) * (t < 0.15f ? -1.6f : 1f); // inner hairs stand up, the rest lie outward
                    b.G('-', x, y + o, 0.032f * b.R(0.85f, 1.2f), Sh(brow, b.R(-0.15f, 0.25f) - MathF.Abs(o) / w * 0.2f), slant);
                }
            });
        }
        if (br == "unibrow")
            BrowHairs(Bez(V(cx - ex - 0.045f, by + 0.006f), V(cx, by + 0.012f), V(cx + ex + 0.045f, by + 0.006f)), 0.007f, 1);
        else
            for (int s = -1; s <= 1; s += 2)
            {
                float bS = by + s * browOff; // the brows never level: one higher, one more arched
                float lift = br == "arched" ? 0.02f : 0.008f, inner = br == "knit" ? 0.014f : 0.004f, outer = br == "knit" ? -0.008f : 0.003f;
                float thickB = br switch { "bushy" => 0.017f, "thin" => 0.006f, "knit" => 0.013f, _ => 0.011f };
                BrowHairs(Bez(V(cx + s * 0.024f, bS + inner), V(cx + s * ex * 0.85f, bS - lift - s * browArch), V(cx + s * (ex + 0.046f * k), bS + outer)), thickB, s);
            }

        // Eyes: almond-shaped, the upper lid over the top of the iris; the iris a fill, ringed darker; a small glint;
        // the white shaded (it is never paper-white: the lid shadows it). They all look a little one way.
        var (erx, ery) = f.Eyes.Id switch { "wide" => (0.05f, 0.03f), "narrow" => (0.045f, 0.017f), "heavy" => (0.045f, 0.021f), _ => (0.044f, 0.026f) };
        erx *= k * es;
        ery *= k * es;
        var white = new Color(0.86f, 0.82f, 0.76f);
        float gaze = (((f.Genes >> 41) & 7) - 3.5f) / 3.5f * 0.35f, gazeY = (((f.Genes >> 44) & 3) - 1.5f) / 1.5f * 0.15f;
        bool heavy = f.Eyes.Id == "heavy";
        float eyeOff = child ? 0 : b.R(-0.0055f, 0.0055f), eyeSz = b.R(-0.07f, 0.07f);
        for (int s = -1; s <= 1; s += 2)
        {
            float ix = cx + s * ex;
            float eyS = ey + s * eyeOff, erxS = erx * (1 + s * eyeSz), eryS = ery * (1 + s * eyeSz * 1.4f); // one eye a touch higher, bigger, opener
            float tilt = s * 0.06f; // the outer corner a touch higher
            float Top(float u) => -eryS * (heavy ? 0.75f : 1.15f) * MathF.Pow(MathF.Max(0, 1 - u * u), 0.7f) * (1 + 0.15f * u * s);
            float Bot(float u) => eryS * 0.8f * MathF.Pow(MathF.Max(0, 1 - u * u), 0.9f);
            float Rel(float x) => (x - ix) / erxS;
            bool InEye(float x, float y)
            {
                float u = Rel(x);
                if (MathF.Abs(u) >= 1) return false;
                float v = y - eyS - u * tilt * erxS;
                return v > Top(u) && v < Bot(u);
            }
            float ir = MathF.Min(erxS * 0.6f, eryS * 1.05f);
            float icx = ix + gaze * erxS * 0.45f, icy = eyS + eryS * (0.15f + gazeY);
            Func<float, Vector2> lidCurve = t => { float u = t * 2 - 1; return V(ix + u * erxS * 1.04f, eyS + u * tilt * erxS + Top(u) - 0.002f); };
            // the upper lid's edge (with lashes darkening it), the crease above, the lower lid faint
            b.Along(lidCurve, 0.004f, (x, y, a, t) => b.G('-', x, y, 0.042f, line.Darkened(0.3f).Lerp(skin.Darkened(0.4f), MathF.Abs(t - 0.6f)), a));
            b.Along(t => { float u = t * 2 - 1; return V(ix + u * erxS * 1.1f, eyS - eryS * (heavy ? 1.2f : 1.9f) * MathF.Pow(1 - u * u, 0.5f) - 0.006f); }, 0.007f,
                (x, y, a, t) => b.G('-', x, y, 0.026f, Sh(skin, -0.45f) with { A = 0.35f + 0.3f * MathF.Sin(t * MathF.PI) }, a));
            b.Along(t => { float u = t * 1.6f - 0.8f; return V(ix + u * erxS, eyS + u * tilt * erxS + Bot(u) + 0.004f); }, 0.007f,
                (x, y, a, _) => b.G('-', x, y, 0.024f, Sh(skin, -0.3f) with { A = 0.45f }, a));
            b.G('●', icx - ir * 0.38f, icy - ir * 0.42f, ir * 0.9f, Colors.White with { A = 0.95f }); // big cartoon glints
            b.G('·', icx + ir * 0.4f, icy + ir * 0.35f, 0.022f, Colors.White with { A = 0.8f });
            b.G('•', icx, icy, ir * 1.5f, new Color(0.04f, 0.03f, 0.03f));
            // the iris: a dark rim, then fibres running out from the pupil, lighter toward it, shaded under the lid
            for (int n = 0; n < 40; n++)
            {
                float a = n / 40f * MathF.Tau;
                var p = V(icx + MathF.Cos(a) * ir * 0.95f, icy + MathF.Sin(a) * ir * 0.95f);
                if (InEye(p.X, p.Y)) b.G('-', p.X, p.Y, 0.016f, eyeC.Darkened(0.6f), a + MathF.PI / 2);
            }
            b.Fill(new Fn(icx - ir, icy - ir, icx + ir, icy + ir, (x, y) => InEye(x, y) && new Vector2(x - icx, y - icy).Length() < ir * 0.92f,
                    (x, y) => 0.45f - new Vector2(x - icx, y - icy).Length() / ir * 0.8f - MathF.Max(0, (icy - y) / ir) * 0.6f), 0.0042f,
                (x, y, l) => b.G('-', x, y, 0.017f, Sh(eyeC, l * 0.9f + b.R(-0.12f, 0.12f)), MathF.Atan2(y - icy, x - icx)), 0.3f);
            // lashes: a few fine ones under the eye, at the outer corner above; the pink of the inner corner
            for (int i = 0; i < 4; i++)
            {
                float u = s * (0.25f + i * 0.2f);
                b.G('\'', ix + u * erxS, eyS + u * tilt * erxS + Bot(u) + 0.006f, 0.016f, line with { A = 0.55f }, s * 0.2f + MathF.PI);
            }
            if (!child)
                for (int i = 0; i < (f.Female ? 5 : 2); i++)
                {
                    var p = lidCurve(s > 0 ? 0.92f - i * 0.07f : 0.08f + i * 0.07f);
                    b.G('\'', p.X + s * 0.002f, p.Y - 0.005f, f.Female ? 0.024f : 0.018f, line.Darkened(0.3f), s * (0.7f - i * 0.12f));
                }
            b.G('•', ix - s * erxS * 0.88f, eyS + eryS * 0.1f, 0.016f, new Color(0.85f, 0.45f, 0.45f, 0.8f));
            b.Fill(new Fn(ix - erxS, eyS - eryS * 1.3f, ix + erxS, eyS + eryS, InEye,
                    (x, y) => 0.2f - MathF.Abs(Rel(x)) * 0.7f - MathF.Max(0, eyS - y) / eryS * 0.6f), 0.0065f,
                (x, y, l) => b.G(b.Pick("-=~"), x, y, 0.022f, Sh(white, l * 0.8f + b.R(-0.06f, 0.06f)), 0), 0.4f);
        }

        // Hair over the brow: the cap, with braids or a knot first.
        float px = f.Female ? cx : cx - rx * 0.22f, py = cy - ry * 1.15f;
        Func<float, float, float> flow = (x, y) => MathF.Atan2(y - py, x - px);
        float thick = hairId switch { "mane" => 0.075f, "shaggy" => 0.032f, "long" => 0.026f, "crown" or "bun" or "braids" or "side" => 0.018f, _ => 0.014f } * k;
        var cap = new HeadShape(cx, cy, rx, ry, pw, taper, grow: thick, profile: skull, asym: asym, phaseL: phL, phaseR: phR);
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
                    for (int i = 0; i < 9; i++)
                    {
                        float o = i * 0.0068f;
                        Strand(b, Bez(V(cx + s * (rx * 0.9f + o), cy), V(cx + s * (rx * 1.05f + o), cy + ry * 0.9f), V(cx + s * (rx * 0.85f + o * 1.5f), 0.95f)), Sh(hair, (i % 3 - 1) * 0.12f), "|", 0.036f, 0.006f, 0.01f);
                    }
        }
        if (hairId == "topknot")
        {
            b.Line(cx - 0.035f, cy - ry * 1.02f, cx + 0.035f, cy - ry * 1.02f, 0.014f, (x, y, a, _) => b.G('=', x, y, 0.05f, Sh(leather, 0.2f), a, Anim.Sheen));
            HairMass(b, new Ell(cx, cy - ry * 1.14f, 0.05f * k, 0.042f * k), hair, HairTex(b, hair, flow, (_, _) => 0.2f, "@%&S", 0.055f, 0.25f, 0.002f, orient: false), 0.024f);
        }
        bool bald = hairId is "bald" or "topknot";
        if (!bald)
        {
            // a band of sheen where the light catches the crown, and a few stray hairs standing out of it
            for (int i = 0; i < 70; i++)
            {
                float x = cx + b.R(-rx, rx * 0.6f), y = cy - ry * 0.8f + (x - cx) * 0.35f + b.R(-0.018f, 0.018f);
                if (!cap.In(x, y) || y > Hairline(x)) continue;
                b.G('-', x, y, 0.026f * b.R(0.8f, 1.2f), hair.Lightened(0.45f) with { A = b.R(0.5f, 0.9f) }, Orient('-', flow(x, y)) + b.R(-0.1f, 0.1f),
                    Anim.Sway, b.R(0, 6.28f), 1.2f, 0.2f, 0.002f);
            }
            for (int i = 0; i < 6; i++)
            {
                float a = b.R(MathF.PI * 1.1f, MathF.PI * 1.9f);
                var root = V(cx + MathF.Cos(a) * (rx + thick) * 0.95f, cy + MathF.Sin(a) * (ry + thick) * 0.95f);
                var dir = V(MathF.Cos(a + b.R(-0.5f, 0.5f)), MathF.Sin(a + b.R(-0.5f, 0.5f)));
                Strand(b, Bez(root, root + dir * 0.02f + V(b.R(-0.01f, 0.01f), 0), root + dir * 0.04f + V(b.R(-0.015f, 0.015f), b.R(0, 0.012f))),
                    hair.Lightened(0.15f) with { A = 0.7f }, "|", 0.022f, 0.006f, 0.006f);
            }
        }
        if (!bald)
            HairMass(b, new Fn(cap.X0, cap.Y0, cap.X1, cy + ry * 0.6f, (x, y) => cap.In(x, y) && y < Hairline(x), cap.Light), hair,
                HairTex(b, hair, flow, (x, y) => (y - py) / (ry * 1.4f) * 0.6f, hairId == "mane" ? "|/\\S~" : "|/\\|!", 0.06f, 0.25f, 0.004f), 0.027f);
        else // a fringe round the sides and back
            HairMass(b, new Fn(cap.X0, cy - ry * 0.6f, cap.X1, cy + ry * 0.2f,
                    (x, y) => cap.In(x, y) && MathF.Abs(x - cx) > rx * 0.76f && y > cy - ry * 0.48f && y < cy + ry * 0.14f, cap.Light), hair,
                HairTex(b, hair, (x, y) => MathF.PI / 2 + (x - cx) * 2f, (_, _) => 0.3f, "|/\\", 0.055f, 0.25f, 0.003f), 0.026f);

        // The face, then what is behind it.
        // The face as a surface (LitFace): the brow ridge over sockets, cheekbones, a nose rising to its tip with its wings,
        // the folds by the mouth, lips either side of their line, the groove under them, the chin; lit from the top left.
        float socket = f.Eyes.Id == "deep" ? 0.01f : 0.005f;
        float bulb = f.Nose.Id is "bulbous" or "broad" ? 1.25f : 1f;
        float noseH = f.Nose.Id switch { "button" => 0.026f, "long" or "hooked" => 0.05f, "bulbous" => 0.046f, _ => 0.038f } * k;
        float Features(float x, float y)
        {
            float h = 0;
            for (int s = -1; s <= 1; s += 2)
            {
                h -= socket * Bump(x, y, cx + s * ex * 0.96f, ey - 0.002f, erx * 1.6f, ery * 2.1f + 0.008f);
                h += 0.011f * Bump(x, y, cx + s * ex * 0.85f, by + 0.006f, ex * 0.9f, 0.013f); // the brow ridge
                h += 0.01f * Bump(x, y, cx + s * ex * 1.25f, noseY - 0.014f, 0.036f, 0.024f); // cheekbones
                h -= 0.004f * Bump(x, y, cx + s * (nrx + 0.028f), noseY + 0.034f * k, 0.008f, 0.03f); // the folds by the mouth
            }
            // the nose: a ridge from between the eyes, rising to the tip, its wings either side
            float t = Math.Clamp((y - ey + 0.01f) / (nty - ey + 0.01f), 0, 1.15f);
            float w = 0.009f + (nrx * 0.55f * bulb - 0.009f) * t * t;
            float ncx = cx + bend * MathF.Sin(MathF.Min(t, 1) * MathF.PI) + (ntx - cx) * t;
            if (y < nty + nry) h += noseH * (0.25f + 0.75f * t) * MathF.Exp(-Sq((x - ncx) / w)) * (t > 1 ? MathF.Max(0, 1 - (t - 1) * 7f) : 1);
            h += noseH * 0.4f * Bump(x, y, ntx, nty, nrx * bulb, nry);
            for (int s = -1; s <= 1; s += 2) h += noseH * 0.3f * Bump(x, y, ntx + s * nrx * 0.85f, nty + nry * 0.3f, nrx * 0.45f, nry * 0.6f);
            h -= 0.006f * Bump(x, y, ntx, nty + nry * 1.35f, nrx * 0.9f, 0.006f); // under the nose
            // the mouth: lips either side of their line, the groove under the lower one, the chin
            h += 0.005f * Bump(x, y, cx, my - 0.008f * k, mw * 0.75f, 0.006f);
            h += 0.007f * Bump(x, y, cx, my + 0.01f * k, mw * 0.65f, 0.007f);
            h -= 0.004f * Bump(x, y, cx, my + 0.001f, mw * 0.95f, 0.003f);
            h -= 0.005f * Bump(x, y, cx, my + 0.026f * k, mw * 0.6f, 0.007f);
            h += 0.012f * Bump(x, y, cx, chin - 0.032f * k, 0.038f, 0.024f);
            return h;
        }
        float dark = Math.Clamp(0.55f - skin.Luminance, 0, 0.4f); // dark skin shaded as deep, but never into the night
        Outline(b, head, skin.Darkened(0.7f), rim: new Color(1f, 0.62f, 0.32f));
        // the fringe throws its shadow on the brow
        Func<float, float, float> fringe = (x, y) => { if (bald) return 0; float d = y - Hairline(x + 0.008f); return d > 0 && d < 0.024f ? 0.9f * (1 - d / 0.024f) : 0; };
        Shade(b, LitFace(head, Features, cast: fringe, gloss: 0.22f), SkinAt, SkinRamp, 0.16f + dark * 1.2f, 0.8f, skin: true, dither: 0.04f);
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
                (x, y, a, _) => b.G('-', x, y, 0.026f, Sh(skin, -0.5f) with { A = 0.7f }, a));
            // the fold inside it, the hollow by the canal, the lobe lit
            b.Arc(ecx + s * ew * 0.05f, earY + eh * 0.1f, ew * 0.28f, eh * 0.32f, s > 0 ? -1.6f : MathF.PI - 1.6f, s > 0 ? 0.9f : MathF.PI + 0.9f, 0.006f,
                (x, y, a, _) => b.G('-', x, y, 0.018f, Sh(skin, -0.55f) with { A = 0.6f }, a));
            b.G('•', ecx - s * ew * 0.15f, earY + eh * 0.05f, 0.016f, Sh(skin, -0.65f) with { A = 0.7f });
            if (f.Ears.Id != "pointed") b.G('-', ecx, earY + eh * 0.72f, 0.018f, Sh(skin, 0.4f) with { A = 0.6f }, 0);
            Shade(b, ear, SkinAt, SkinRamp, -0.05f, 0.6f, skin: true);
        }
        if (f.Female && hairId == "bun")
            HairMass(b, new Ell(cx, cy - ry * 0.98f, 0.075f * k, 0.055f * k), hair, HairTex(b, hair, flow, (_, _) => 0.1f, "@%&S", 0.058f, 0.25f, 0.002f, orient: false), 0.024f);
        float nb = cy + ry * 1.05f + 0.04f;
        Neck(b, cx, cy + ry * 0.55f, nb + 0.025f, 0.092f * k, skin, chin);
        if (hairId is "long" or "mane" || f.Female && hairId == "long")
        {
            float bw = rx * (hairId == "mane" ? 1.45f : 1.12f), bot = hairId == "mane" ? cy + ry * 1.7f : f.Female ? 0.99f : cy + ry * 1.8f;
            HairMass(b, new Fn(cx - bw * 1.25f, cy - ry * 0.5f, cx + bw * 1.25f, bot, (x, y) =>
                {
                    float t = Math.Clamp((y - cy) / (bot - cy), 0, 1);
                    if (y > chin - 0.02f && MathF.Abs(x - cx) < rx * 0.62f) return false; // falls behind the shoulders, not over the chest
                    return y > cy - ry * 0.45f && MathF.Abs(x - cx) < bw * (1 + 0.14f * t) * MathF.Sqrt(MathF.Max(0, 1 - MathF.Pow(t, 6)));
                }, (x, y) => -0.1f - MathF.Abs(x - cx) * 1.5f), hair,
                HairTex(b, hair, (x, y) => MathF.PI / 2 - (x - cx) * 1.3f, (x, y) => (y - cy) / (bot - cy), "|/\\|", 0.06f, 0.25f, 0.006f), 0.028f);
        }
        // The tunic: a stitched neckline, seams over the shoulders, and by the dwarf's taste buttons, lacing or a
        // leather baldric with its buckle.
        var seam = cloth.Darkened(0.45f);
        var brass = Gold.Darkened(0.1f);
        int cut = (int)((f.Genes >> 50) & 3);
        // a tunic worn for years: a patch on some, a stain, a loose thread or two at the neck, one button that doesn't match
        var bust = Bust(cx, nb, 0.4f * k);
        if (!child && b.R() < 0.45f)
        {
            float px0 = cx + (cut == 2 || b.R() < 0.5f ? -1 : 1) * b.R(0.17f, 0.28f) * k; // clear of a baldric
            Patch(b, bust, cloth, px0, b.R(nb + 0.1f, 0.8f), b.R(0.026f, 0.042f), b.R(0.022f, 0.036f));
        }
        Threads(b, cx + b.R(-0.08f, 0.08f) * k, nb + 0.03f, cloth.Lightened(0.2f), (int)b.R(1, 3.5f));
        if (cut == 0)
        {
            int odd = (int)b.R(0, 6);
            int bi = 0;
            for (float y = nb + 0.05f; y < 0.98f; y += 0.055f, bi++)
            {
                float bx = cx + b.R(-0.003f, 0.003f);
                if (bi == odd) { b.G('○', bx, y, 0.026f, Sh(Leather, 0.35f)); b.G('·', bx, y, 0.012f, seam); continue; } // lost one, sewn on another
                b.G('●', bx, y, 0.026f, Sh(brass, 0.1f), 0, Anim.Sheen);
                b.G('·', bx - 0.003f, y - 0.003f, 0.016f, brass.Lightened(0.5f));
            }
        }
        else if (cut == 1)
            for (float y = nb + 0.035f; y < nb + 0.2f; y += 0.022f)
            {
                b.G('x', cx, y, 0.03f, Sh(Leather, 0.25f), 0);
                b.G('o', cx - 0.014f, y, 0.014f, seam);
                b.G('o', cx + 0.014f, y, 0.014f, seam);
            }
        else if (cut == 2)
        {
            Func<float, Vector2> strap = t => V(cx - 0.2f * k + t * 0.36f * k, nb + 0.02f + t * 0.3f);
            b.G('□', cx - 0.06f * k, nb + 0.12f, 0.04f, Sh(brass, 0.2f), -0.7f, Anim.Sheen);
            b.Along(strap, 0.006f, (x, y, a, t) =>
            {
                var n = V(-MathF.Sin(a), MathF.Cos(a));
                for (int r = -2; r <= 2; r++)
                    b.G('-', x + n.X * r * 0.006f, y + n.Y * r * 0.006f, 0.022f, Sh(Leather, (MathF.Abs(r) == 2 ? -0.4f : 0.1f) + b.R(-0.05f, 0.05f)), a);
            });
        }
        for (int s = -1; s <= 1; s += 2)
            b.Stroke(Bez(V(cx + s * 0.1f * k, nb + 0.01f), V(cx + s * 0.2f * k, nb + 0.035f), V(cx + s * 0.33f * k, nb + 0.1f)), 0.007f, "-", 0.022f,
                _ => seam with { A = 0.6f });
        b.Arc(cx, nb + 0.012f, 0.098f * k, 0.034f, 0.25f, MathF.PI - 0.25f, 0.009f, (x, y, a, _) => b.G('·', x, y, 0.018f, Sh(Leather, 0.4f)));
        b.Arc(cx, nb - 0.006f, 0.1f * k, 0.034f, 0.15f, MathF.PI - 0.15f, 0.014f, (x, y, a, _) => b.G(b.Pick("=≡"), x, y, 0.058f, Sh(cloth.Darkened(0.35f).Lerp(Leather, 0.45f), 0.2f), a));
        var folds = Folds(cx, nb, (int)(f.Genes >> 8));
        Shade(b, bust, Worn(b, cloth, cx, nb, (int)b.R(0, 2.6f)), ClothRamp, 0.05f, 0.9f, relief: (x, y) => folds(x, y) - (head.In(x - 0.03f, y - 0.06f) ? 0.5f : 0));
        Embers(b);
        Backdrop(b, new Color(1f, 0.6f, 0.3f), cx, cy, (x, y) => head.In(x, y) || bust.In(x, y));
    }

    // ---- Aliens --------------------------------------------------------------------------------------------------------

    private static void AlienFace(B b, Face f, Color cloth)
    {
        var skin = Lit(Rgb(f.Skin));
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
        // a pear: the great vault of the skull over narrow cheeks and a small pointed chin
        float vault = 1 + (taper - 0.38f) * 1.5f;
        var skull = Skull(b, 0.8f * vault, 1.02f * vault, 0.95f, 0.08f, f.Head.Id == "heart" ? 0.46f : 0.52f, 0.68f, f.Head.Id == "tall" ? 0.26f : 0.2f);
        var head = new HeadShape(cx, cy, rx, ry, 2.1f, taper, notch, profile: skull, asym: b.R(0.012f, 0.03f), phaseL: b.R(0, 6.28f), phaseR: b.R(0, 6.28f));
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
        var mottleA = Mottle(b, 0.8f);
        Color SkinAt(float x, float y)
        {
            float m = mottleA(x, y);
            var c = m > 0 ? skin.Lightened(m * 0.05f) : skin.Darkened(-m * 0.08f);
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
            "huge" => (0.12f, 0.076f, 0.42f), "round" => (0.066f, 0.062f, 0f), "slit" => (0.092f, 0.022f, 0.35f), "small" => (0.054f, 0.04f, 0.2f),
            _ => (0.1f, 0.056f, 0.45f),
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
            b.Fill(new Fn(ix - erx - 0.01f, iy - erx, ix + erx + 0.01f, iy + erx, In, Lit), 0.0095f,
                (x, y, l) => b.G(b.Pick("@%#8"), x, y, 0.03f, Sh(eyeC, -0.35f + l * 0.55f + b.R(-0.04f, 0.04f)), b.R(-0.2f, 0.2f)));
        }
        if (f.Eyes.Id == "three") Eye(cx, cy - ry * 0.28f, 0.035f * k * es, 0.03f * k * es, 0, 1);
        float eyeOffA = child ? 0 : b.R(-0.006f, 0.006f), eyeSzA = b.R(-0.06f, 0.06f); // not quite a pair
        for (int s = -1; s <= 1; s += 2) Eye(cx + s * ex, ey + s * eyeOffA, erx * (1 + s * eyeSzA), ery * (1 + s * eyeSzA), -s * tilt, s);
        if (f.Brows.Id == "ridge")
            for (int s = -1; s <= 1; s += 2)
                b.Stroke(Bez(V(cx + s * 0.02f, ey - ery - 0.03f), V(cx + s * ex, ey - ery - 0.05f), V(cx + s * (ex + erx), ey - ery - 0.025f - erx * tilt * 0.5f)), 0.014f, "~=", 0.054f,
                    _ => Sh(skin, 0.45f));

        // The head: sleek, catching a sheen.
        // The head as a surface: the great sockets the eyes sit in, cheekbones under them, a domed brow, a small
        // muzzle with the mouth's line in it and a narrow chin.
        float Features(float x, float y)
        {
            float h = 0.014f * Bump(x, y, cx - rx * 0.1f, cy - ry * 0.5f, rx * 0.55f, ry * 0.3f);
            for (int s = -1; s <= 1; s += 2)
            {
                h -= 0.014f * Bump(x, y, cx + s * ex, ey - ery * 0.15f, erx * 1.25f, ery * 1.5f + 0.01f);
                h += 0.008f * Bump(x, y, cx + s * ex * 1.05f, ey + ery * 1.6f + 0.012f, erx * 0.8f, 0.016f);
                if (f.Brows.Id == "ridge") h += 0.01f * Bump(x, y, cx + s * ex, ey - ery - 0.03f, erx, 0.012f);
            }
            h += 0.009f * Bump(x, y, cx, (cy + ry * 0.44f + my) * 0.5f, 0.05f * k, 0.04f * k);
            h -= 0.004f * Bump(x, y, cx, my + 0.002f, mw * k, 0.003f);
            h += 0.008f * Bump(x, y, cx, cy + ry * 0.88f, 0.03f * k, 0.022f * k);
            return h;
        }
        float dark = Math.Clamp(0.55f - skin.Luminance, 0, 0.4f);
        Flecks(b, head, skin.Darkened(0.35f), 50, 0.45f);
        Outline(b, head, skin.Darkened(0.7f), rim: new Color(0.6f, 0.72f, 1f));
        Shade(b, LitFace(head, Features, gloss: 0.4f), SkinAt, SkinRamp, 0.2f + dark * 0.9f, 0.8f, sheen: 0.2f, skin: true, dither: 0.04f);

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
        Neck(b, cx, cy + ry * 0.75f, nb + 0.02f, 0.058f * k, skin, cy + ry);
        b.Arc(cx, nb - 0.006f, 0.07f * k, 0.026f, 0.1f, MathF.PI - 0.1f, 0.013f, (x, y, a, _) => b.G('=', x, y, 0.052f, Sh(cloth.Lightened(0.3f), 0.3f), a, Anim.Sheen));
        b.G('♦', cx + 0.15f * k, nb + 0.07f, 0.045f, glow, 0, Anim.Twinkle, 1, 1.2f);
        // The flight suit: studs round the collar, panel seams from the shoulders, glowing piping down the front, a
        // rank bar on the breast.
        var panel = cloth.Darkened(0.5f);
        for (int i = 0; i < 9; i++)
        {
            float a = 0.25f + i / 8f * (MathF.PI - 0.5f);
            b.G('•', cx + MathF.Cos(a) * 0.072f * k, nb + 0.004f + MathF.Sin(a) * 0.028f, 0.016f, Sh(cloth.Lightened(0.4f), 0.4f), 0, Anim.Sheen);
        }
        for (int s = -1; s <= 1; s += 2)
        {
            b.Stroke(Bez(V(cx + s * 0.075f * k, nb + 0.02f), V(cx + s * 0.13f * k, nb + 0.1f), V(cx + s * 0.11f * k, 1f)), 0.006f, "|", 0.022f, _ => panel with { A = 0.7f });
            b.Stroke(Bez(V(cx + s * 0.08f * k, nb + 0.012f), V(cx + s * 0.22f * k, nb + 0.03f), V(cx + s * 0.32f * k, nb + 0.09f)), 0.006f, "-", 0.022f, _ => panel with { A = 0.6f });
        }
        b.Line(cx, nb + 0.035f, cx, 1f, 0.006f, (x, y, a, t) => b.G('|', x, y, 0.02f, glow with { A = 0.7f }, 0, Anim.Pulse, t * 3, 2f));
        for (int i = 0; i < 3; i++) b.G('▬', cx - 0.15f * k + i * 0.022f, nb + 0.11f, 0.024f, i == 0 ? glow : Sh(cloth.Lightened(0.3f), 0.2f));
        var suit = Bust(cx, nb, 0.36f * k);
        Scuffs(b, suit, cloth, (int)b.R(2, 7));
        var folds = Folds(cx, nb, (int)(f.Genes >> 8));
        Shade(b, suit, Worn(b, cloth, cx, nb, (int)b.R(0, 2f), 0.05f), ClothRamp, 0.05f, 0.9f, sheen: 0.3f, relief: (x, y) => folds(x, y) - (head.In(x - 0.03f, y - 0.06f) ? 0.5f : 0));
        Stars(b);
        Backdrop(b, new Color(0.55f, 0.65f, 1f), cx, cy, (x, y) => head.In(x, y) || suit.In(x, y));
    }

    // ---- Kaijin --------------------------------------------------------------------------------------------------------

    private static void KaijinFace(B b, Face f, Color cloth)
    {
        var skin = Lit(Rgb(f.Skin));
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
        // wide and blunt, an axolotl's: a broad flat crown, full cheeks, a deep soft jaw
        var (kTemple, kJaw, kChin) = f.Head.Id switch
        {
            "round" => (0.92f, 0.8f, 0.4f),
            "flat" => (0.96f, 0.9f, 0.5f),
            "snout" => (0.94f, 0.74f, 0.32f),
            _ => (0.94f, 0.85f, 0.42f),
        };
        var skull = Skull(b, f.Head.Id == "flat" ? 0.74f : 0.62f, kTemple - 0.05f, 1f, 0.1f, kJaw, 0.68f, kChin);
        var head = new HeadShape(cx, cy, rx, ry, pw, taper, profile: skull, asym: b.R(0.015f, 0.032f), phaseL: b.R(0, 6.28f), phaseR: b.R(0, 6.28f));
        float ex = rx * 0.64f, ey = cy - ry * 0.18f, my = cy + ry * 0.42f;
        var line = skin.Darkened(0.6f);
        string mark = f.Mark.Id, wear = f.Hair.Id;
        var blots = new List<Vector3>();
        if (mark is "spots" or "mosaic")
            for (int i = 0; i < (mark == "spots" ? 12 : 9); i++)
                blots.Add(new Vector3(cx + b.R(-rx, rx), cy + b.R(-ry, ry), b.R(0.02f, mark == "spots" ? 0.03f : 0.06f)));
        var alt = skin.Luminance > 0.5f ? skin.Darkened(0.45f) : skin.Lightened(0.5f);
        var mottleK = Mottle(b, 1.3f);
        Color SkinAt(float x, float y)
        {
            float m = mottleK(x, y);
            var c = m > 0 ? skin.Lightened(m * 0.07f) : skin.Darkened(-m * 0.09f); // patchy, as an axolotl's skin is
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
        float bow = mouth switch { "grin" => 0.06f, "smile" => 0.045f, "flat" => 0.01f, _ => 0.028f } * k;
        if (mouth == "open")
            b.Fill(new Ell(cx, my + 0.012f, 0.03f * k, 0.022f * k, -0.5f), 0.012f, (x, y, l) => b.G(b.Pick("o@"), x, y, 0.036f, skin.Darkened(0.7f).Lerp(new Color(0.5f, 0.15f, 0.2f), 0.3f)));
        else
        {
            b.Along(t => { float u = t * 2 - 1; return V(cx + u * mw, my + bow * (1 - u * u)); }, 0.006f, (x, y, a, _) => b.G('-', x, y, 0.05f, line.Darkened(0.3f), a));
            for (int s = -1; s <= 1; s += 2) b.G(',', cx + s * (mw + 0.008f), my - 0.006f, 0.04f, Sh(skin, -0.45f), s * 0.6f);
            if (mouth == "grin") b.Along(t => { float u = t * 1.6f - 0.8f; return V(cx + u * mw, my + bow * (1 - u * u) + 0.012f); }, 0.013f, (x, y, a, _) => b.G('-', x, y, 0.04f, Sh(skin, -0.25f), a));
        }
        for (int s = -1; s <= 1; s += 2) b.G('.', cx + s * 0.024f * k, cy + ry * 0.08f, 0.04f, line);
        // Eyes: small, wide-set, beady.
        float er = (f.Eyes.Id == "big" ? 0.05f : 0.04f) * k * es;
        bool ringed = f.EyeColour.Id == "gold";
        float eyeOffK = child ? 0 : b.R(-0.005f, 0.005f), eyeSzK = b.R(-0.07f, 0.07f);
        for (int s = -1; s <= 1; s += 2)
        {
            float eyK = ey + s * eyeOffK, erK = er * (1 + s * eyeSzK); // not quite a pair
            float ix = cx + s * ex;
            if (f.Eyes.Id == "sleepy")
                b.Arc(ix, eyK + erK * 0.2f, erK * 1.25f, erK * 1.05f, MathF.PI + 0.15f, MathF.Tau - 0.15f, 0.011f, (x, y, a, _) => b.G('-', x, y, 0.046f, Sh(skin, -0.45f), a));
            b.G('●', ix - erK * 0.32f, eyK - erK * 0.36f, erK * 0.75f, Colors.White, 0, f.Eyes.Id == "bright" ? Anim.Twinkle : Anim.None, 0, 1.3f);
            if (f.Eyes.Id == "bright") b.G('·', ix + erK * 0.3f, eyK + erK * 0.2f, 0.03f, Colors.White with { A = 0.7f });
            b.G('•', ix, eyK, erK * 2.0f, ringed ? new Color(0.04f, 0.04f, 0.05f) : eyeC.Luminance < 0.2f ? new Color(0.04f, 0.04f, 0.05f) : eyeC.Darkened(0.5f));
            if (ringed)
            {
                b.G('●', ix, eyK, erK * 1.7f, new Color(0.05f, 0.04f, 0.04f));
                b.Arc(ix, eyK, erK * 0.78f, erK * 0.78f, 0, MathF.Tau, 0.0045f, (x, y, a, _) => b.G('-', x, y, 0.016f, Sh(eyeC, b.R(-0.1f, 0.3f)), a));
            }
            else b.G('●', ix, eyK, erK * 2.3f, eyeC.Luminance < 0.2f ? new Color(0.1f, 0.1f, 0.12f) : eyeC.Darkened(0.2f));
            b.Arc(ix, eyK, erK * 1.3f, erK * 1.25f, MathF.PI * 0.9f, MathF.PI * 2.1f, 0.008f, (x, y, a, _) => b.G('-', x, y, 0.026f, Sh(skin, -0.45f) with { A = 0.5f }, a));
            b.Mask(new Ell(ix, eyK, erK * 1.2f, erK * 1.2f));
        }

        // The head: wet skin catching the light.
        // The head as a surface: broad and soft, the eyes on low mounds, plump cheeks, the wide mouth's crease and the
        // round of the snout above it.
        float Features(float x, float y)
        {
            float h = 0;
            for (int s = -1; s <= 1; s += 2)
            {
                h += 0.01f * Bump(x, y, cx + s * ex, ey, er * 2.6f, er * 2.4f);
                h += 0.012f * Bump(x, y, cx + s * rx * 0.55f, my - 0.01f, rx * 0.3f, ry * 0.3f);
            }
            h += 0.012f * Bump(x, y, cx, cy + ry * 0.12f, rx * 0.35f, ry * 0.3f);
            float u = (x - cx) / MathF.Max(0.001f, mw);
            if (MathF.Abs(u) < 1.15f) h -= 0.006f * MathF.Exp(-Sq((y - my - bow * (1 - u * u)) / 0.005f)) * (1 - MathF.Abs(u) * 0.4f);
            h += 0.006f * Bump(x, y, cx, my + bow + 0.02f, mw * 0.6f, 0.012f);
            return h;
        }
        float dark = Math.Clamp(0.55f - skin.Luminance, 0, 0.4f);
        Flecks(b, head, skin.Lightened(0.55f), 60, 0.5f); // wet skin glistening
        for (int s = -1; s <= 1; s += 2) b.Glow(cx + s * ex * 1.05f, my - 0.03f, 0.035f, new Color(1f, 0.45f, 0.55f));
        Outline(b, head, skin.Darkened(0.7f), rim: new Color(0.45f, 0.88f, 0.9f));
        Shade(b, LitFace(head, Features, gloss: 0.55f), SkinAt, SkinRamp, 0.22f + dark * 0.9f, 0.8f, sheen: 0.3f, skin: true, dither: 0.04f);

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
        int nickS = b.R() < 0.5f ? -1 : 1, nickI = child || b.R() < 0.5f ? -1 : (int)b.R(0, 3);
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
                bool nicked = s == nickS && i == nickI; // one frond bitten short in some old scrap, a gap torn in its barbs
                var path = Path(root, len * (i == 1 ? 1.08f : 1f) * (nicked ? 0.74f : 1f), heading);
                float phase = b.R(0, 6.28f);
                b.Along(path, barbStep, (x, y, a, t) =>
                {
                    if (t < 0.12f || nicked && t > 0.5f && t < 0.62f) return;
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
        Neck(b, cx, cy + ry * 0.6f, nb + 0.02f, 0.13f * k, skin, cy + ry);
        // A lacquered robe crossed at the throat.
        var trim = cloth.Lerp(Gold, 0.55f);
        // the trims patterned with little diamonds, a pale under-collar showing at the throat, a sash tied at the waist
        var pale = new Color(0.92f, 0.9f, 0.85f);
        b.Line(cx - 0.11f * k, nb + 0.005f, cx + 0.06f * k, 1.0f, 0.016f, (x, y, a, _) => b.G('◊', x, y, 0.022f, cloth.Darkened(0.3f), a));
        b.Line(cx + 0.11f * k, nb + 0.005f, cx + 0.005f, nb + 0.08f, 0.016f, (x, y, a, _) => b.G('◊', x, y, 0.022f, cloth.Darkened(0.3f), a));
        b.Line(cx - 0.11f * k, nb + 0.005f, cx + 0.06f * k, 1.0f, 0.015f, (x, y, a, _) => b.G('=', x, y, 0.056f, Sh(trim, 0.3f), a, Anim.Sheen));
        b.Line(cx + 0.11f * k, nb + 0.005f, cx + 0.005f, nb + 0.08f, 0.015f, (x, y, a, _) => b.G('=', x, y, 0.056f, Sh(trim, -0.05f), a));
        b.Line(cx - 0.125f * k, nb - 0.004f, cx + 0.07f * k, 1.0f, 0.008f, (x, y, a, _) => b.G('|', x, y, 0.024f, Sh(pale, 0.1f), Orient('|', a)));
        b.Line(cx + 0.125f * k, nb - 0.004f, cx + 0.01f, nb + 0.075f, 0.008f, (x, y, a, _) => b.G('|', x, y, 0.024f, Sh(pale, -0.1f), Orient('|', a)));
        var sash = Hex(((f.Genes >> 52) & 1) == 0 ? 0xd9a441u : 0xc8504bu);
        var robe = Bust(cx, nb, 0.42f * k);
        for (float y = 0.8f; y < 0.875f; y += 0.012f)
            b.Line(cx - 0.45f, y, cx + 0.45f, y, 0.008f, (x, yy, a, _) => { if (robe.In(x, yy)) b.G('=', x, yy, 0.022f, Sh(sash, 0.25f - (y - 0.8f) * 6f), 0); });
        b.G('8', cx + 0.12f * k, 0.835f, 0.045f, Sh(sash, 0.35f), MathF.PI / 2); // the bow
        b.G('●', cx + 0.12f * k, 0.835f, 0.018f, Sh(sash, -0.1f));
        Threads(b, cx + b.R(-0.1f, 0.1f) * k, nb + 0.03f, trim, (int)b.R(0, 2.5f));
        var folds = Folds(cx, nb, (int)(f.Genes >> 8));
        Shade(b, robe, Worn(b, cloth, cx, nb, (int)b.R(0, 2.4f), 0.09f), ClothRamp, 0.05f, 0.9f, relief: (x, y) => folds(x, y) - (head.In(x - 0.03f, y - 0.06f) ? 0.5f : 0));
        Bubbles(b);
        Backdrop(b, new Color(0.4f, 0.8f, 0.85f), cx, cy, (x, y) => head.In(x, y) || robe.In(x, y));
    }
}
