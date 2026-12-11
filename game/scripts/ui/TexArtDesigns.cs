using System;
using Colony.Core.Items;
using Godot;

namespace ColonyGame.UI;

// The designs: one per good, in a unit square (y down), written front to back (see TexArt.B). Each picks a texture for
// its material and keeps, loosely, to the good's own glyph (≡ ends on planks, £ stamped in ingots, ≈ in cloth, Θ on a
// book, ☼ on a grimoire, ♦ on jewels, % on a roast).
public static partial class TexArt
{
    private static Color Hex(uint rgb) => new(((rgb >> 16) & 0xff) / 255f, ((rgb >> 8) & 0xff) / 255f, (rgb & 0xff) / 255f);

    private static readonly Color Wood = Hex(0x8a5a32), WoodLit = Hex(0xd09a60), WoodDark = Hex(0x4a2f1a), Iron = Hex(0x858f9a),
        IronDark = Hex(0x454c54), Gold = Hex(0xd8aa3e), GoldLit = Hex(0xffe48c), Brass = Hex(0xc49a48), Rock = Hex(0x7c766e),
        Burlap = Hex(0xa8895a), Paper = Hex(0xeee4cc), Ink = Hex(0x2a2c40), Leaf = Hex(0x4f9a3a), LeafLit = Hex(0x96d870),
        Hot = Hex(0xfff2b8), Fire = Hex(0xffa030), Ember = Hex(0xff5a1e), Smoke = Hex(0xa4a4ac), Glass = Hex(0xc8ecf4),
        White = Hex(0xf4f4f8), Red = Hex(0xc8283c), Skin = Hex(0xe0b08c), Leather = Hex(0x6a4228), Straw = Hex(0xe0c070),
        Cream = Hex(0xf0e2c0), Steam = Hex(0xe8ecf2);

    private static Vector2 V(float x, float y) => new(x, y);
    private static float Bell(float x) => MathF.Exp(-x * x);

    /// <summary>Turns the marks added since <paramref name="from"/> about a point (draw upright, then tilt).</summary>
    private static void Turn(B b, int from, float cx, float cy, float ang)
    {
        float cs = MathF.Cos(ang), sn = MathF.Sin(ang);
        for (int i = from; i < b.M.Count; i++)
        {
            var m = b.M[i];
            float dx = m.X - cx, dy = m.Y - cy;
            m.X = cx + dx * cs - dy * sn;
            m.Y = cy + dx * sn + dy * cs;
            m.R += ang;
            if ((m.A & Anim.Spin) != 0)
            {
                float ux = m.U - cx, uy = m.V - cy;
                m.U = cx + ux * cs - uy * sn;
                m.V = cy + ux * sn + uy * cs;
            }
            b.M[i] = m;
        }
    }

    // ---- Textures ----------------------------------------------------------------------------------------------------

    /// <summary>Wood or bark grain: strokes along an angle.</summary>
    private static Tex Grain(B b, Color c, float ang = 0, string g = "=-~-", float size = 0.08f, Anim a = Anim.None) =>
        (x, y, l) => b.G(b.Pick(g), x, y, size * b.R(0.85f, 1.15f), Sh(c, l + b.R(-0.14f, 0.14f)), ang + b.R(-0.07f, 0.07f), a);

    /// <summary>Stone: crowded heavy glyphs where lit, crumbs in shadow.</summary>
    private static Tex Rocky(B b, Color c, float size = 0.085f, Anim a = Anim.None) =>
        (x, y, l) => b.G(Ramp(".,:;=+*%#&@", l * 0.75f + b.R(-0.3f, 0.3f)), x, y, size * b.R(0.85f, 1.15f), Sh(c, l * 0.9f + b.R(-0.13f, 0.13f)), b.R(-0.35f, 0.35f), a);

    /// <summary>Powder and grains: tiny dots, ticks and commas.</summary>
    private static Tex Powder(B b, Color c, float size = 0.06f, string g = ".:,'`·") =>
        (x, y, l) => b.G(b.Pick(g), x, y, size * b.R(0.8f, 1.2f), Sh(c, l * 0.8f + b.R(-0.2f, 0.2f)), b.R(-0.5f, 0.5f));

    /// <summary>Worked metal: brushed lines that catch the sheen.</summary>
    private static Tex Brushed(B b, Color c, float ang = 0, string g = "==-_", float size = 0.08f) =>
        (x, y, l) => b.G(b.Pick(g), x, y, size * b.R(0.9f, 1.1f), Sh(c, l + b.R(-0.08f, 0.08f)), ang, Anim.Sheen);

    /// <summary>Any set of glyphs, a little turned.</summary>
    private static Tex Glyphs(B b, string g, Color c, float size = 0.08f, float rot = 0.25f, float vary = 0.15f, Anim a = Anim.None) =>
        (x, y, l) => b.G(b.Pick(g), x, y, size * b.R(0.85f, 1.15f), Sh(c, l + b.R(-vary, vary)), b.R(-rot, rot), a);

    /// <summary>Glyphs only here and there (glass, gauze).</summary>
    private static Tex Sparse(B b, string g, Color c, float chance, float size = 0.065f, float alpha = 1f) =>
        (x, y, l) => { if (b.R() < chance) b.G(b.Pick(g), x, y, size, Sh(c, l) with { A = alpha }); };

    /// <summary>A woven grid: crossings and passes alternating cell by cell.</summary>
    private static Tex Weave(B b, Color c, float cell = 0.045f, string g = "x+", float size = 0.075f) =>
        (x, y, l) =>
        {
            int k = ((int)MathF.Floor(x / cell) + (int)MathF.Floor(y / cell)) & 1;
            b.G(g[k], x, y, size, Sh(c, l + (k == 0 ? 0.12f : -0.12f)));
        };

    // ---- Pieces --------------------------------------------------------------------------------------------------------

    /// <summary>A box seen from the front, above and right: front (x, y, w, h), its top and right side receding by d.</summary>
    private static void Box3(B b, float x, float y, float w, float h, float d, Tex top, Tex front, Tex side, float step = 0.04f, Color? edge = null)
    {
        float dx = d * 0.62f, dy = d * 0.5f;
        if (edge is { } e)
        {
            // crisp edges: the lit rim along the front top, the shaded corner down the right
            void Edge(float x0, float y0, float x1, float y1, char g, float l) =>
                b.Line(x0, y0, x1, y1, 0.02f, (px, py, a, _) => b.G(g, px, py, 0.055f, Sh(e, l), Orient(g, a)));
            Edge(x, y, x + w, y, '-', 0.8f);
            Edge(x, y, x + dx, y - dy, '-', 0.6f);
            Edge(x + w, y, x + w + dx, y - dy, '-', 0.35f);
            Edge(x + dx, y - dy, x + w + dx, y - dy, '-', 0.3f);
            Edge(x + w, y, x + w, y + h, '|', -0.15f);
            Edge(x, y + h, x + w, y + h, '-', -0.7f);
        }
        b.Fill(new Poly(-0.05f, [x, y, x + w, y, x + w, y + h, x, y + h], 0, -0.3f), step, front, 0.35f);
        b.Fill(new Poly(0.55f, [x, y, x + dx, y - dy, x + w + dx, y - dy, x + w, y]), step, top, 0.35f);
        b.Fill(new Poly(-0.55f, [x + w, y, x + w + dx, y - dy, x + w + dx, y + h - dy, x + w, y + h]), step, side, 0.35f);
    }

    /// <summary>
    /// A written page: paper as close fine lines, the writing woven into the same lattice (rows of ink where a line of text
    /// runs), so text reads dark on light instead of piling on top of it. <paramref name="text"/> false: blank paper.
    /// </summary>
    private static Tex Page(B b, Color paper, float y0, float row, float x0, float x1, bool text = true) =>
        (x, y, l) =>
        {
            float r = (y - y0) / row;
            int line = (int)MathF.Floor(r);
            float f = r - line;
            uint hsh = (uint)(line * 2654435761u);
            float end = x1 - (hsh % 100) / 100f * (x1 - x0) * 0.35f;
            bool ink = text && line >= 0 && f > 0.3f && f < 0.78f && x > x0 && x < end;
            if (ink) b.G(b.Pick("~mn~w"), x, y, 0.05f, Ink.Lerp(paper, 0.15f));
            else b.G(b.Pick("=-="), x, y, 0.05f, Sh(paper, l * 0.5f + b.R(-0.06f, 0.06f)));
        };

    /// <summary>A log lying along x: ringed end grain at the left, bark with knots along it.</summary>
    private static void Log(B b, float x0, float x1, float cy, float r, Color bark)
    {
        float rx = r * 0.42f;
        b.G('•', x0, cy, 0.055f, WoodDark);
        for (int k = 1; k <= 3; k++)
        {
            float f = k / 3.8f;
            b.Arc(x0, cy, rx * f, r * f, 0, MathF.Tau, 0.026f, (x, y, a, _) => b.G('-', x, y, 0.05f, Sh(Wood, 0.1f), a));
        }
        b.Arc(x0, cy, rx, r, 0, MathF.Tau, 0.028f, (x, y, a, _) => b.G('=', x, y, 0.065f, Sh(bark, -0.6f), a));
        b.Fill(new Ell(x0, cy, rx, r, 0.4f), 0.03f, (x, y, l) => b.G(b.Pick("·.:"), x, y, 0.05f, Sh(WoodLit, l - 0.15f + b.R(-0.1f, 0.1f))));
        b.Fill(new Cyl(x0, x1, cy, r), 0.034f, (x, y, l) =>
        {
            if (b.R() < 0.035f) b.G('o', x, y, 0.065f, Sh(bark, -0.65f));
            else b.G(b.Pick(l > 0.1f ? "=~-" : "-~_"), x, y, 0.075f * b.R(0.85f, 1.15f), Sh(bark, l + b.R(-0.18f, 0.18f)), b.R(-0.07f, 0.07f));
        });
    }

    /// <summary>A crystal: a six-sided prism from a base point along an angle, lit facet, dark facet, a bright ridge.</summary>
    private static void Crystal(B b, float bx, float by, float len, float w, float ang, Color c, bool glint = true)
    {
        var u = V(MathF.Cos(ang), MathF.Sin(ang));
        var n = V(-u.Y, u.X);
        if (n.X > 0) n = -n; // n points to the lit (left) side
        var bp = V(bx, by);
        var tip = bp + u * len;
        var sl = bp + u * (len - w * 1.6f) + n * w;
        var sr = bp + u * (len - w * 1.6f) - n * w;
        var ridgeTop = bp + u * (len - w * 1.6f);
        float axis = ang;
        if (glint) b.G('*', Lerp(bp, tip, 0.55f).X, Lerp(bp, tip, 0.55f).Y, 0.09f, Colors.White, 0, Anim.Twinkle, b.R(0, 6), b.R(1.5f, 2.5f));
        b.Stroke(t => Lerp(bp, tip, t * 0.97f), 0.028f, "|", 0.07f, t => Sh(c, 0.75f) with { A = 0.9f });
        b.Fill(new Poly(0.55f, [bp.X, bp.Y, ridgeTop.X, ridgeTop.Y, tip.X, tip.Y, sl.X, sl.Y, (bp + n * w).X, (bp + n * w).Y]), 0.03f,
            (x, y, l) => b.G(b.Pick("|!|:"), x, y, 0.07f, Sh(c, l + b.R(-0.15f, 0.15f)), Orient('|', axis), Anim.Sheen));
        b.Fill(new Poly(-0.35f, [bp.X, bp.Y, (bp - n * w).X, (bp - n * w).Y, sr.X, sr.Y, tip.X, tip.Y, ridgeTop.X, ridgeTop.Y]), 0.03f,
            (x, y, l) => b.G(b.Pick("|:/"), x, y, 0.07f, Sh(c, l + b.R(-0.15f, 0.15f)), Orient('|', axis)));
    }

    private static Vector2 Lerp(Vector2 a, Vector2 b, float t) => a + (b - a) * t;

    /// <summary>A gear seen face on: teeth turned outward, a rim, spokes and a hub, all turning about its centre.</summary>
    private static void Gear(B b, float cx, float cy, float r, int teeth, Color c, float speed, bool wooden = false)
    {
        var sp = Anim.Spin | (wooden ? Anim.None : Anim.Sheen);
        b.G('@', cx, cy, r * 0.55f, Sh(c, -0.3f), 0, sp, 0, speed, cx, cy);
        b.Arc(cx, cy, r * 0.3f, r * 0.3f, 0, MathF.Tau, 0.03f, (x, y, a, _) => b.G('o', x, y, 0.05f, Sh(c, 0.3f), a, sp, 0, speed, cx, cy));
        int spokes = teeth >= 10 ? 5 : 4;
        for (int i = 0; i < spokes; i++)
        {
            float a = i * MathF.Tau / spokes + 0.3f;
            b.Line(cx + MathF.Cos(a) * r * 0.3f, cy + MathF.Sin(a) * r * 0.3f, cx + MathF.Cos(a) * r * 0.72f, cy + MathF.Sin(a) * r * 0.72f, 0.03f,
                (x, y, ang, _) => b.G('=', x, y, 0.07f, Sh(c, Sphere((x - cx) / r, (y - cy) / r) * 0.6f), ang, sp, 0, speed, cx, cy));
        }
        b.Arc(cx, cy, r * 0.8f, r * 0.8f, 0, MathF.Tau, 0.03f, (x, y, a, _) =>
            b.G(wooden ? '=' : '#', x, y, 0.075f, Sh(c, Sphere((x - cx) / r, (y - cy) / r) * 0.8f), a, sp, 0, speed, cx, cy));
        for (int i = 0; i < teeth; i++)
        {
            float a = i * MathF.Tau / teeth;
            float x = cx + MathF.Cos(a) * r * 0.97f, y = cy + MathF.Sin(a) * r * 0.97f;
            b.G('n', x, y, 0.085f, Sh(c, Sphere(MathF.Cos(a) * 0.8f, MathF.Sin(a) * 0.8f) * 0.8f), a + MathF.PI / 2, sp, 0, speed, cx, cy);
        }
        if (wooden)
            b.Fill(new Ell(cx, cy, r * 0.76f, r * 0.76f, 0), 0.036f, (x, y, l) =>
                b.G(b.Pick("-~"), x, y, 0.06f, Sh(c, Sphere((x - cx) / r, (y - cy) / r) * 0.6f - 0.15f), 0.2f, Anim.Spin, 0, speed, cx, cy), hide: false);
    }

    /// <summary>A glass flask: cork, highlight, liquid with bubbles rising to its surface, the glass round it.</summary>
    private static void Flask(B b, float cx, float cy, float rx, float ry, float neck, Color liquid, float level, int bubbles, string bubble = "o°·",
        bool beads = false)
    {
        float top = cy - ry - neck;
        float surface = cy - ry + ry * 2 * level;
        // cork and neck
        b.Fill(new Poly(0.2f, [cx - rx * 0.3f, top - 0.05f, cx + rx * 0.3f, top - 0.05f, cx + rx * 0.27f, top + 0.02f, cx - rx * 0.27f, top + 0.02f]), 0.025f,
            Glyphs(b, "#%", Hex(0xb08050), 0.06f));
        // bubbles rising from the bottom to the surface
        for (int i = 0; i < bubbles; i++)
        {
            float bx = cx + b.R(-rx * 0.55f, rx * 0.55f), by = cy + ry * 0.75f;
            b.G(b.Pick(bubble), bx, by, b.R(0.05f, 0.085f), Sh(liquid, 0.7f), 0, Anim.Drift, i / (float)bubbles + b.R(0, 0.2f), b.R(0.45f, 0.8f), b.R(-0.03f, 0.03f), surface - by + 0.01f);
        }
        // highlight on the glass
        b.Arc(cx, cy, rx * 0.72f, ry * 0.72f, 3.5f, 4.4f, 0.03f, (x, y, a, _) => b.G('|', x, y, 0.07f, Colors.White with { A = 0.85f }, Orient('|', a)));
        // the surface and the liquid
        b.Along(t => V(cx - rx + rx * 2 * t, surface), 0.03f, (x, y, _, _) =>
        {
            if (Sq((x - cx) / rx) + Sq((y - cy) / ry) < 0.92f) b.G('~', x, y, 0.07f, Sh(liquid, 0.55f), 0, Anim.Bob, b.R(0, 6), 2.2f, 0.004f);
        });
        b.Fill(new Fn(cx - rx, surface, cx + rx, cy + ry, (x, y) => y > surface + 0.01f && Sq((x - cx) / rx) + Sq((y - cy) / ry) <= 0.9f,
            (x, y) => Sphere((x - cx) / rx, (y - cy) / ry)), 0.032f, beads
            ? (x, y, l) => b.G(b.Pick("O0o"), x, y, 0.075f, Sh(liquid, l), 0, Anim.Sheen)
            : (x, y, l) => b.G(b.Pick("≈~≈o"), x, y, 0.07f, Sh(liquid, l * 0.8f + b.R(-0.1f, 0.1f))), hide: false);
        // the glass: an outline and a faint body, the neck
        b.Arc(cx, cy, rx, ry, 0, MathF.Tau, 0.028f, (x, y, a, _) =>
        {
            if (y < top + neck + 0.01f && MathF.Abs(x - cx) < rx * 0.3f) return;
            b.G('|', x, y, 0.065f, Sh(Glass, Sphere((x - cx) / rx, (y - cy) / ry) * 0.6f) with { A = 0.8f }, Orient('|', a));
        });
        b.Line(cx - rx * 0.28f, top + 0.02f, cx - rx * 0.28f, cy - ry * 0.95f, 0.028f, (x, y, a, _) => b.G('|', x, y, 0.06f, Glass with { A = 0.8f }, Orient('|', a)));
        b.Line(cx + rx * 0.28f, top + 0.02f, cx + rx * 0.28f, cy - ry * 0.95f, 0.028f, (x, y, a, _) => b.G('|', x, y, 0.06f, Sh(Glass, -0.3f) with { A = 0.8f }, Orient('|', a)));
        b.Fill(new Ell(cx, cy, rx, ry), 0.05f, Sparse(b, "·.", Glass, 0.5f, 0.05f, 0.35f));
        b.Mask(new Poly(0, [cx - rx * 0.3f, top, cx + rx * 0.3f, top, cx + rx * 0.3f, cy - ry, cx - rx * 0.3f, cy - ry]));
    }

    /// <summary>A closed book lying flat: spine to the front with gilt bands, cover on top, page edges at the side.</summary>
    private static void Book(B b, float x, float y, float w, float h, float d, Color c, bool emblem = false)
    {
        float dx = d * 0.62f, dy = d * 0.5f;
        if (emblem) b.G('Θ', x + w / 2 + dx / 2, y - dy / 2, 0.09f, GoldLit, 0, Anim.Sheen);
        b.Line(x + 0.05f, y + 0.01f, x + 0.05f, y + h - 0.01f, 0.025f, (px, py, a, _) => b.G('|', px, py, 0.06f, Gold, Orient('|', a)));
        b.Line(x + w - 0.05f, y + 0.01f, x + w - 0.05f, y + h - 0.01f, 0.025f, (px, py, a, _) => b.G('|', px, py, 0.06f, Gold, Orient('|', a)));
        b.Line(x + w * 0.35f, y + h / 2, x + w * 0.65f, y + h / 2, 0.035f, (px, py, a, _) => b.G('~', px, py, 0.06f, GoldLit, a));
        Box3(b, x, y, w, h, d,
            Glyphs(b, "#=·", c, 0.07f, 0.1f),
            (px, py, l) => b.G(b.Pick("#=%"), px, py, 0.07f, Sh(c, l - 0.1f + b.R(-0.1f, 0.1f))),
            (px, py, l) => b.G('≡', px, py, 0.06f, Sh(Paper, -0.15f + b.R(-0.1f, 0.1f))), 0.032f);
    }

    /// <summary>An open book: two pages of lines (or what <paramref name="page"/> writes), the cover's edge under them.</summary>
    private static void OpenBook(B b, float cx, float cy, float w, float h, Color cover, Action<float, float, float, float>? page = null, bool text = true)
    {
        float x0 = cx - w / 2, x1 = cx + w / 2, half = w / 2;
        float Top(float x) => cy - h / 2 + 0.05f * (1 - MathF.Abs(x - cx) / half);
        float Bottom(float x) => cy + h / 2 - 0.02f + 0.03f * (1 - MathF.Abs(x - cx) / half);
        for (int side = 0; side < 2; side++)
        {
            float px0 = side == 0 ? x0 + 0.04f : cx + 0.035f, px1 = side == 0 ? cx - 0.035f : x1 - 0.04f;
            page?.Invoke(px0, cy - h / 2 + 0.06f, px1, cy + h / 2 - 0.04f);
        }
        b.Line(cx, cy - h / 2 + 0.05f, cx, cy + h / 2 + 0.01f, 0.022f, (x, y, a, _) => b.G('|', x, y, 0.055f, Sh(Paper, -0.6f), Orient('|', a)));
        for (int side = 0; side < 2; side++)
        {
            float sx0 = side == 0 ? x0 : cx, sx1 = side == 0 ? cx : x1, lit = side == 0 ? 0.3f : 0.05f;
            float tx0 = side == 0 ? x0 + 0.04f : cx + 0.035f, tx1 = side == 0 ? cx - 0.035f : x1 - 0.04f;
            var tex = Page(b, Paper, cy - h / 2 + 0.07f, 0.048f, tx0, tx1, text);
            b.Fill(new Fn(sx0, cy - h / 2, sx1, cy + h / 2 + 0.03f, (x, y) => x >= sx0 && x <= sx1 && y >= Top(x) && y <= Bottom(x),
                (x, y) => lit - MathF.Pow(1 - MathF.Abs(x - cx) / half, 4) * 0.7f), 0.022f, tex, 0.25f);
        }
        b.Fill(new Fn(x0 - 0.03f, cy + h / 2 - 0.04f, x1 + 0.03f, cy + h / 2 + 0.08f, (x, y) =>
            MathF.Abs(x - cx) <= half + 0.025f && y > Bottom(MathF.Min(half, MathF.Abs(x - cx)) + cx) - 0.005f && y < Bottom(MathF.Min(half, MathF.Abs(x - cx)) + cx) + 0.045f,
            (x, y) => -0.25f), 0.024f, Glyphs(b, "=#", cover, 0.06f, 0.05f));
    }

    /// <summary>A flame: a hot core and licking tongues that flicker, sparks rising.</summary>
    private static void Flame(B b, float cx, float by, float h, int sparks = 2)
    {
        // a teardrop: white-hot core low, orange tongues licking up to a red tip, sparks leaving it
        b.Particles(sparks, cx - 0.02f, cx + 0.02f, by - h, 0, -0.14f, "·'.", Fire, 0.06f, 0.9f);
        b.G('^', cx, by - h * 1.05f, h * 0.55f, Ember, 0, Anim.Flicker | Anim.Sway, b.R(0, 6), 6f, 1f, 0.015f);
        b.G('|', cx, by - h * 0.7f, h * 0.5f, Fire, 0, Anim.Flicker | Anim.Sway, b.R(0, 6), 7f, 0.7f, 0.012f);
        b.G('(', cx - h * 0.2f, by - h * 0.42f, h * 0.55f, Fire, -0.25f, Anim.Flicker | Anim.Sway, b.R(0, 6), 7f, 0.5f, 0.01f);
        b.G(')', cx + h * 0.2f, by - h * 0.42f, h * 0.55f, Fire, 0.25f, Anim.Flicker | Anim.Sway, b.R(0, 6), 8f, 0.5f, 0.01f);
        b.G('o', cx, by - h * 0.3f, h * 0.5f, Hot, 0, Anim.Flicker, b.R(0, 6), 9f);
    }

    /// <summary>A sack of burlap: woven body, a tied or rolled neck.</summary>
    private static void Sack(B b, float cx, float cy, float rx, float ry, bool open)
    {
        if (!open)
        {
            b.G('%', cx, cy - ry - 0.01f, 0.08f, Sh(Burlap, -0.3f));
            b.Fill(new Ell(cx, cy - ry - 0.06f, rx * 0.28f, 0.05f), 0.03f, Weave(b, Burlap, 0.03f, "x+", 0.06f));
        }
        else b.Arc(cx, cy - ry * 0.72f, rx * 0.78f, ry * 0.2f, 0, MathF.Tau, 0.028f, (x, y, a, _) => b.G('~', x, y, 0.07f, Sh(Burlap, -0.25f), a));
        b.Fill(new Fn(cx - rx, cy - ry, cx + rx, cy + ry * 0.92f, (x, y) => Sq((x - cx) / rx) + Sq((y - cy) / ry) <= 1 && y < cy + ry * 0.92f,
            (x, y) => Sphere((x - cx) / rx, (y - cy) / ry)), 0.036f, Weave(b, Burlap, 0.036f));
    }

    /// <summary>Hairs: a strand of glyphs along a curve from root to tip, swaying more toward the tip.</summary>
    private static void Strand(B b, Func<float, Vector2> f, Color c, string g = "|", float size = 0.07f, float sway = 0.02f, float step = 0.028f)
    {
        b.Along(f, step, (x, y, a, t) =>
        {
            char ch = b.Pick(g);
            b.G(ch, x, y, size, Sh(c, b.R(-0.2f, 0.2f) + 0.1f - t * 0.1f), Orient(ch, a), Anim.Sway, 0.7f + x * 3, 1.5f, t * t, sway);
        });
    }

    private static Func<float, Vector2> Bez(Vector2 a, Vector2 c, Vector2 e) => t => (1 - t) * (1 - t) * a + 2 * (1 - t) * t * c + t * t * e;
    private static Func<float, Vector2> Bez(Vector2 a, Vector2 c1, Vector2 c2, Vector2 e) =>
        t => (1 - t) * (1 - t) * (1 - t) * a + 3 * (1 - t) * (1 - t) * t * c1 + 3 * (1 - t) * t * t * c2 + t * t * t * e;

    // ---- The designs ---------------------------------------------------------------------------------------------------

    private static void Design(B b, ItemDef d)
    {
        var c = b.C;
        switch (d.Id)
        {
            case "logs": Logs(b); return;
            case "planks": Planks(b); return;
            case "stone": Stone(b); return;
            case "clay": Clay(b); return;
            case "sand": Sand(b); return;
            case "copper_ore" or "tin_ore" or "iron_ore" or "silver_ore" or "gold_ore": Ore(b, d.Id == "gold_ore"); return;
            case "quartz" or "aetherite": Cluster(b, d.Id == "aetherite"); return;
            case "rough_garnet" or "rough_sapphire" or "rough_ruby" or "rough_emerald" or "rough_diamond": RoughGem(b); return;
            case "sulfur": Sulfur(b); return;
            case "fiber": Fiber(b); return;
            case "berries": Berries(b); return;
            case "grain": Grain(b); return;
            case "herbs": Herbs(b); return;
            case "glowcaps": Glowcaps(b); return;
            case "charcoal": Charcoal(b); return;
            case "stone_blocks": Blocks(b); return;
            case "bricks": Bricks(b); return;
            case "rope": Rope(b); return;
            case "glass": GlassPanes(b); return;
            case "paper": PaperStack(b); return;
            case "pigments": Pigments(b); return;
            case "thread": Thread(b); return;
            case "cloth": Cloth(b); return;
            case "clothing": Tunic(b, false); return;
            case "fine_clothing": Tunic(b, true); return;
            case "flour": Flour(b); return;
            case "bread": Bread(b); return;
            case "berry_wine": Wine(b); return;
            case "copper_ingot" or "tin_ingot" or "iron_ingot" or "silver_ingot" or "gold_ingot" or "bronze" or "steel": Ingots(b, false); return;
            case "aether_ingot": Ingots(b, true); return;
            case "steel_plate": Plates(b); return;
            case "gold_leaf": GoldLeaf(b); return;
            case "tools": Tools(b); return;
            case "scaffold": Scaffold(b); return;
            case "wooden_gears": Gear(b, 0.38f, 0.58f, 0.27f, 12, c, 0.7f, true); Gear(b, 0.74f, 0.3f, 0.18f, 8, c.Darkened(0.1f), -0.7f * 27 / 18f, true); return;
            case "cogs": Cogs(b); return;
            case "clockwork": Clockwork(b); return;
            case "springs": Springs(b); return;
            case "wire": Wire(b); return;
            case "lenses": Lenses(b); return;
            case "rough_furniture": Chair(b, 0); return;
            case "furniture": Chair(b, 1); return;
            case "fine_furniture": Chair(b, 2); return;
            case "straw_pallet": Pallet(b); return;
            case "wooden_bed": Bed(b, false); return;
            case "canopy_bed": Bed(b, true); return;
            case "wooden_ware": WoodenWare(b); return;
            case "silverware": Silverware(b); return;
            case "ceramics": Vase(b); return;
            case "rushlights": Rushlights(b); return;
            case "bronze_lantern": Lantern(b); return;
            case "glimmer_lamp": GlimmerLamp(b); return;
            case "woven_rug": Rug(b); return;
            case "tapestry": Tapestry(b); return;
            case "ink": InkAndQuill(b); return;
            case "books": Books(b); return;
            case "treatises": Treatise(b); return;
            case "grimoires": Grimoire(b); return;
            case "tomes": Tomes(b); return;
            case "literate" or "scholar" or "magister": Learning(b, d.Id); return;
            case "tinctures": Tinctures(b); return;
            case "elixirs": Elixir(b); return;
            case "quicksilver": Quicksilver(b); return;
            case "glimmer_dust": GlimmerDust(b); return;
            case "resonant_crystal": Resonant(b); return;
            case "runestones": Runestones(b); return;
            case "instruments": Astrolabe(b); return;
            case "aether_cell": AetherCell(b); return;
            case "paintings": Painting(b); return;
            case "sculptures": Bust(b); return;
            case "cut_garnet" or "cut_sapphire" or "cut_ruby" or "cut_emerald" or "cut_diamond": CutGem(b, d.Id == "cut_diamond"); return;
            case "jewellery": Necklace(b); return;
            case "regalia": Crown(b); return;
            case "stained_glass": StainedGlass(b); return;
            case "spear": Spear(b); return;
            case "bow": Bow(b); return;
            case "war_axe": Axe(b); return;
            case "sword": Sword(b); return;
            case "padded_jerkin": Jerkin(b); return;
            case "plate_armor": Cuirass(b); return;
            case "wooden_shield": RoundShield(b); return;
            case "iron_shield": KiteShield(b); return;
            case "steam_engine": SteamEngine(b); return;
            case "excavator_bucket": Bucket(b); return;
            case "excavator": Excavator(b); return;
            case "power_wagon": Wagon(b); return;
            case "power_armor": PowerArmour(b); return;
            case "farseer_orb": Farseer(b); return;
            case "orrery": Orrery(b); return;
            case "philosophers_stone": PhilosophersStone(b); return;
            case "offerings": Offerings(b); return;
            case "feasts": Feast(b); return;
            case "blooms": Blooms(b); return;
            case "masterworks": Masterwork(b); return;
            case "commissions": Scroll(b); return;
            case "glory": Laurels(b); return;
        }
        Heap(b, ItemLook.Glyph(d.Type)[0]);
    }

    /// <summary>Anything without a design of its own: a heap of its glyph, lit.</summary>
    private static void Heap(B b, char glyph)
    {
        b.Fill(new Fn(0.1f, 0.3f, 0.9f, 0.84f, (x, y) => y > 0.84f - 0.5f * Bell((x - 0.5f) / 0.24f) && y < 0.84f,
            (x, y) => (0.5f - x) * 1.4f + (0.6f - y) * 1.2f), 0.04f, (x, y, l) =>
            b.G(b.R() < 0.5f ? glyph : Ramp(".:+*#", l), x, y, 0.08f, Sh(b.C, l), b.R(-0.4f, 0.4f)));
        b.Shadow(0.5f, 0.86f, 0.38f);
    }

    private static void Logs(B b)
    {
        // A sprig still on the top log.
        Strand(b, Bez(V(0.6f, 0.34f), V(0.64f, 0.24f), V(0.7f, 0.18f)), Wood, "|", 0.055f, 0.01f, 0.022f);
        foreach (var (x, y) in new[] { (0.7f, 0.17f), (0.66f, 0.22f), (0.74f, 0.22f) })
            b.G('♣', x, y, 0.08f, Sh(Leaf, b.R(-0.1f, 0.3f)), b.R(-0.3f, 0.3f), Anim.Sway, b.R(0, 6), 1.4f, 1f, 0.012f);
        Log(b, 0.14f, 0.72f, 0.7f, 0.13f, b.C);
        Log(b, 0.3f, 0.88f, 0.45f, 0.12f, b.C);
        Log(b, 0.32f, 0.92f, 0.6f, 0.12f, b.C.Darkened(0.1f));
        b.Shadow(0.52f, 0.86f, 0.42f);
    }

    private static void Planks(B b)
    {
        Color[] tones = [b.C, b.C.Darkened(0.08f), b.C.Lightened(0.06f), b.C.Darkened(0.14f)];
        for (int i = 3; i >= 0; i--) // the top board first: it hides the tops below
        {
            float y = 0.74f - i * 0.11f, x = 0.08f + (i % 2) * 0.06f;
            var c = tones[i];
            Box3(b, x, y, 0.62f, 0.085f, 0.34f,
                (px, py, l) => b.G(b.R() < 0.025f ? 'o' : b.Pick("=-~="), px, py, 0.065f, Sh(c, l * 0.7f + b.R(-0.12f, 0.12f)), -0.14f),
                (px, py, l) => b.G(b.Pick("=-"), px, py, 0.06f, Sh(c, l - 0.05f + b.R(-0.1f, 0.1f))),
                (px, py, l) => b.G('≡', px, py, 0.055f, Sh(c, l + b.R(-0.1f, 0.1f))), 0.024f, c);
        }
        b.Shadow(0.5f, 0.88f, 0.42f);
    }

    private static void Stone(B b)
    {
        foreach (var (x, y) in new[] { (0.16f, 0.84f), (0.82f, 0.85f), (0.88f, 0.82f), (0.12f, 0.8f), (0.5f, 0.88f) })
            b.G(b.Pick(".,:"), x, y, 0.06f, Sh(b.C, -0.2f));
        foreach (var (x, y, rx, ry) in new[] { (0.36f, 0.7f, 0.18f, 0.14f), (0.67f, 0.72f, 0.16f, 0.12f), (0.52f, 0.5f, 0.18f, 0.16f), (0.25f, 0.5f, 0.12f, 0.11f), (0.78f, 0.52f, 0.11f, 0.1f) })
            b.Fill(new Ell(x, y, rx, ry), 0.034f, Rocky(b, b.C.Darkened(b.R(0, 0.12f)), 0.075f));
        b.Shadow(0.5f, 0.86f, 0.4f);
    }

    private static void Clay(B b)
    {
        foreach (var (x, y, rx, ry) in new[] { (0.68f, 0.7f, 0.17f, 0.13f), (0.4f, 0.6f, 0.25f, 0.19f), (0.26f, 0.76f, 0.1f, 0.08f) })
        {
            b.G('°', x - rx * 0.45f, y - ry * 0.5f, 0.07f, Colors.White with { A = 0.75f });
            b.G('`', x - rx * 0.3f, y - ry * 0.6f, 0.06f, Colors.White with { A = 0.6f });
            b.Arc(x + rx * 0.2f, y + ry * 0.05f, rx * 0.25f, ry * 0.3f, -1.2f, 1.6f, 0.025f, (px, py, a, _) => b.G(')', px, py, 0.06f, Sh(b.C, -0.55f), a - MathF.PI / 2));
            b.Fill(new Ell(x, y, rx, ry), 0.032f, (px, py, l) => b.G(Ramp("-~scoaO", l + b.R(-0.2f, 0.2f)), px, py, 0.075f, Sh(b.C, l * 0.85f + b.R(-0.08f, 0.08f))));
        }
        b.Shadow(0.48f, 0.84f, 0.38f);
    }

    private static void Sand(B b)
    {
        // A stream pouring onto the heap, grains skittering down its sides.
        for (int i = 0; i < 16; i++)
            b.G(b.Pick(".·:"), 0.5f + b.R(-0.012f, 0.012f), 0.04f, 0.06f, Sh(b.C, b.R(-0.1f, 0.3f)), 0, Anim.Drift, i / 16f, 1.3f, 0, 0.4f);
        for (int i = 0; i < 6; i++)
        {
            float dir = i % 2 == 0 ? -1 : 1;
            b.G('.', 0.5f, 0.46f, 0.055f, Sh(b.C, 0.2f), 0, Anim.Drift, i / 6f, 0.6f, dir * b.R(0.18f, 0.3f), b.R(0.24f, 0.34f));
        }
        b.Fill(new Fn(0.08f, 0.4f, 0.92f, 0.85f, (x, y) => y > 0.85f - 0.42f * Bell((x - 0.5f) / 0.23f) && y < 0.85f,
            (x, y) => (0.5f - x) * 2.2f + 0.15f - (y - 0.6f) * 0.8f), 0.026f, Powder(b, b.C, 0.055f));
        b.Shadow(0.5f, 0.87f, 0.42f);
    }

    private static void Ore(B b, bool gold)
    {
        var rock = new Poly(0, [0.14f, 0.76f, 0.12f, 0.5f, 0.28f, 0.28f, 0.58f, 0.2f, 0.84f, 0.36f, 0.9f, 0.66f, 0.66f, 0.84f, 0.3f, 0.86f], -1.2f, -0.9f);
        var lump = new Ell(0.78f, 0.78f, 0.12f, 0.09f);
        // veins of the metal winding through the rock, nuggets, glints
        for (int v = 0; v < 3; v++)
        {
            float y0 = 0.36f + v * 0.16f, ph = b.R(0, 6);
            b.Along(t => V(0.12f + 0.78f * t, y0 + 0.07f * MathF.Sin(t * 7 + ph) + 0.12f * t), 0.026f, (x, y, a, _) =>
            {
                if (!rock.In(x, y)) return;
                b.G(b.Pick("$~*≈"), x, y, 0.07f, Sh(b.C, 0.3f + b.R(-0.2f, 0.3f)), a, Anim.Sheen);
            });
        }
        for (int i = 0; i < (gold ? 9 : 5); i++)
        {
            float x = b.R(0.2f, 0.82f), y = b.R(0.3f, 0.78f);
            if (rock.In(x, y)) b.G(b.Pick("•o"), x, y, 0.08f, Sh(b.C, 0.5f), 0, Anim.Sheen);
        }
        b.Sparkles(gold ? 5 : 3, 0.5f, 0.52f, 0.32f, 0.24f, Sh(b.C, 0.8f), 0.09f);
        b.Fill(lump, 0.032f, Rocky(b, Rock));
        b.Fill(rock, 0.033f, Rocky(b, Rock.Darkened(0.1f)));
        b.Shadow(0.5f, 0.88f, 0.42f);
    }

    private static void Cluster(B b, bool aether)
    {
        if (aether)
        {
            b.Glow(0.5f, 0.5f, 0.42f, b.C, true);
            b.Particles(6, 0.3f, 0.7f, 0.42f, 0, -0.36f, "·+.", Sh(b.C, 0.6f), 0.07f, 0.5f);
        }
        Crystal(b, 0.22f, 0.82f, 0.26f, 0.06f, -MathF.PI / 2 - 0.85f, b.C);
        Crystal(b, 0.8f, 0.82f, 0.28f, 0.06f, -MathF.PI / 2 + 0.8f, b.C);
        Crystal(b, 0.36f, 0.8f, 0.44f, 0.08f, -MathF.PI / 2 - 0.42f, b.C);
        Crystal(b, 0.66f, 0.8f, 0.46f, 0.085f, -MathF.PI / 2 + 0.38f, b.C);
        Crystal(b, 0.5f, 0.8f, 0.66f, 0.1f, -MathF.PI / 2 - 0.05f, b.C);
        b.Fill(new Ell(0.5f, 0.84f, 0.38f, 0.08f), 0.03f, Rocky(b, Rock, 0.07f));
        b.Shadow(0.5f, 0.9f, 0.4f);
    }

    private static void RoughGem(B b)
    {
        Crystal(b, 0.42f, 0.56f, 0.24f, 0.075f, -MathF.PI / 2 - 0.3f, b.C);
        Crystal(b, 0.58f, 0.58f, 0.3f, 0.085f, -MathF.PI / 2 + 0.25f, b.C);
        Crystal(b, 0.3f, 0.62f, 0.16f, 0.05f, -MathF.PI / 2 - 0.9f, b.C, false);
        b.Fill(new Poly(0, [0.12f, 0.8f, 0.16f, 0.58f, 0.36f, 0.5f, 0.66f, 0.5f, 0.86f, 0.6f, 0.9f, 0.8f, 0.6f, 0.88f, 0.3f, 0.88f], -1f, -1f), 0.033f,
            (x, y, l) =>
            {
                if (b.R() < 0.05f) b.G('•', x, y, 0.06f, Sh(b.C, 0.2f), 0, Anim.Twinkle, b.R(0, 6), 2f);
                else Rocky(b, Rock)(x, y, l);
            });
        b.Shadow(0.5f, 0.9f, 0.4f);
    }

    private static void Sulfur(B b)
    {
        b.Particles(6, 0.3f, 0.7f, 0.38f, 0.05f, -0.34f, "~s~", Hex(0xd8e0a0) with { A = 0.7f }, 0.08f, 0.35f);
        foreach (var (x, y) in new[] { (0.4f, 0.4f), (0.55f, 0.36f), (0.66f, 0.44f) })
            b.G('^', x, y, 0.08f, Sh(b.C, 0.6f), b.R(-0.3f, 0.3f), Anim.Sheen);
        foreach (var (x, y, rx, ry) in new[] { (0.66f, 0.72f, 0.18f, 0.12f), (0.4f, 0.62f, 0.24f, 0.2f), (0.22f, 0.78f, 0.1f, 0.07f) })
            b.Fill(new Ell(x, y, rx, ry), 0.032f, (px, py, l) => b.G(Ramp(".:*%&@", l + b.R(-0.3f, 0.3f)), px, py, 0.075f, Sh(b.C, l * 0.8f + b.R(-0.1f, 0.1f)), b.R(-0.4f, 0.4f)));
        b.Shadow(0.48f, 0.86f, 0.38f);
    }

    private static void Fiber(B b)
    {
        for (int i = -1; i <= 1; i++)
            b.G('≡', 0.5f + i * 0.045f, 0.53f, 0.08f, Sh(Leather, 0.2f));
        for (int i = 0; i < 22; i++)
        {
            float f = i / 21f;
            var bottom = V(0.3f + 0.4f * f + b.R(-0.02f, 0.02f), 0.88f);
            var top = V(0.14f + 0.72f * f + b.R(-0.04f, 0.04f), 0.08f + 0.1f * Sq(f - 0.5f) * 4 + b.R(0, 0.05f));
            var waist = V(0.47f + 0.06f * f, 0.53f);
            var col = Sh(b.C, b.R(-0.3f, 0.3f));
            b.Along(Bez(bottom, waist, top), 0.026f, (x, y, a, t) =>
            {
                char g = t > 0.85f ? '/' : '|';
                b.G(g, x, y, 0.065f, col, Orient(g, a), Anim.Sway, f * 4, 1.4f, MathF.Max(0, 0.55f - y) * 2, 0.02f);
            });
        }
        b.Shadow(0.5f, 0.9f, 0.24f);
    }

    private static void Berries(B b)
    {
        foreach (var (x, y) in new[] { (0.3f, 0.3f), (0.72f, 0.32f) })
            b.G('♣', x, y, 0.1f, Sh(Leaf, 0.2f), b.R(-0.5f, 0.5f), Anim.Sway, b.R(0, 6), 1.2f, 1f, 0.01f);
        var pile = new System.Collections.Generic.List<(float X, float Y)>();
        for (int i = 0; i < 16; i++)
        {
            float a = b.R(0, MathF.Tau), r = MathF.Sqrt(b.R());
            pile.Add((0.5f + MathF.Cos(a) * 0.27f * r, 0.4f + MathF.Sin(a) * 0.1f * r - (1 - r) * 0.06f));
        }
        pile.Sort((p, q) => q.Y.CompareTo(p.Y));
        foreach (var (x, y) in pile)
        {
            float l = (0.5f - x) * 0.8f + (0.4f - y) * 2f;
            b.G('°', x - 0.018f, y - 0.022f, 0.05f, Colors.White with { A = 0.8f });
            b.G(b.Pick("O@0"), x, y, 0.12f, Sh(b.C, l * 0.5f + b.R(-0.15f, 0.15f)));
        }
        b.Arc(0.5f, 0.46f, 0.31f, 0.06f, 0, MathF.PI, 0.03f, (x, y, a, _) => b.G('~', x, y, 0.075f, Sh(Wood, 0.45f), a));
        b.Fill(new Poly(0, [0.19f, 0.46f, 0.81f, 0.46f, 0.72f, 0.84f, 0.28f, 0.84f], -0.9f, -0.4f), 0.036f, (x, y, l) =>
        {
            int row = (int)((y - 0.46f) / 0.045f);
            b.G(row % 2 == 0 ? 'x' : '=', x, y, 0.075f, Sh(Wood, l + (row % 2 == 0 ? 0.15f : -0.1f) + b.R(-0.08f, 0.08f)));
        }, 0.2f);
        b.Shadow(0.5f, 0.87f, 0.32f);
    }

    private static void Grain(B b)
    {
        b.G('≡', 0.5f, 0.64f, 0.09f, Sh(Leather, 0.25f));
        b.G('≡', 0.44f, 0.64f, 0.08f, Sh(Leather, 0f));
        b.G('≡', 0.56f, 0.64f, 0.08f, Sh(Leather, -0.2f));
        for (int i = 0; i < 13; i++)
        {
            float f = i / 12f;
            var root = V(0.36f + 0.28f * f, 0.9f);
            var head = V(0.18f + 0.64f * f + b.R(-0.03f, 0.03f), 0.3f - 0.12f * (1 - Sq(f - 0.5f) * 4) + b.R(-0.03f, 0.03f));
            var tie = V(0.48f + 0.04f * f, 0.64f);
            var path = Bez(root, tie, head);
            b.Along(path, 0.03f, (x, y, a, t) => b.G('|', x, y, 0.065f, Sh(Straw, -0.25f + b.R(-0.1f, 0.1f)), Orient('|', a), Anim.Sway, f * 5, 1.3f, MathF.Max(0, 0.64f - y) * 1.8f, 0.02f));
            // the ear: kernels in a herringbone up the last stretch, awns at its tip
            var dir = Vector2.Up.Rotated((head.X - 0.5f) * 1.4f);
            var side = V(-dir.Y, dir.X);
            for (int k = 0; k < 5; k++)
            {
                var p = head + dir * (k * 0.028f);
                float w = 1 - (head.Y - 0.1f) * 0;
                foreach (int s in new[] { -1, 1 })
                {
                    var q = p + side * (s * 0.013f);
                    b.G(s < 0 ? '/' : '\\', q.X, q.Y, 0.06f, Sh(Straw, 0.35f - k * 0.05f + b.R(-0.1f, 0.1f)), MathF.Atan2(dir.Y, dir.X) + MathF.PI / 2, Anim.Sway, f * 5, 1.3f, 0.6f + k * 0.08f, 0.02f * w);
                }
            }
            var tip = head + dir * 0.16f;
            b.G('\'', tip.X, tip.Y, 0.06f, Sh(Straw, 0.5f), MathF.Atan2(dir.Y, dir.X) + MathF.PI / 2, Anim.Sway, f * 5, 1.3f, 1f, 0.02f);
        }
        b.Shadow(0.5f, 0.92f, 0.22f);
    }

    private static void Herbs(B b)
    {
        b.G('=', 0.48f, 0.74f, 0.08f, Sh(Straw, -0.1f), 0.2f);
        b.G('=', 0.53f, 0.74f, 0.08f, Sh(Straw, -0.3f), 0.2f);
        for (int i = 0; i < 7; i++)
        {
            float f = i / 6f;
            var root = V(0.46f + 0.08f * f, 0.92f);
            var tip = V(0.16f + 0.68f * f, 0.12f + Sq(f - 0.5f) * 0.6f);
            var path = Bez(root, V(0.5f, 0.7f), tip);
            b.Along(path, 0.03f, (x, y, a, t) => b.G('|', x, y, 0.06f, Sh(Hex(0x6a7a3a), b.R(-0.1f, 0.1f)), Orient('|', a), Anim.Sway, f * 4, 1.2f, t, 0.02f));
            for (int k = 0; k < 6; k++)
            {
                float t = 0.38f + k * 0.11f;
                var p = path(t);
                var p2 = path(t + 0.01f);
                float a = MathF.Atan2(p2.Y - p.Y, p2.X - p.X);
                int s = k % 2 == 0 ? -1 : 1;
                var off = p + V(-MathF.Sin(a), MathF.Cos(a)) * (s * 0.022f);
                char g = b.Pick("♠v♠");
                b.G(g, off.X, off.Y, 0.075f, Sh(b.C, b.R(-0.2f, 0.35f)), a + MathF.PI / 2 + s * 0.6f, Anim.Sway, f * 4, 1.2f, t, 0.02f);
            }
            if (i % 2 == 0) b.G('*', tip.X, tip.Y - 0.02f, 0.07f, Hex(0xd8c8f0), 0, Anim.Sway, f * 4, 1.2f, 1, 0.02f);
        }
        b.Shadow(0.5f, 0.93f, 0.16f);
    }

    private static void Glowcaps(B b)
    {
        b.Glow(0.48f, 0.46f, 0.42f, b.C, true);
        b.Particles(7, 0.2f, 0.8f, 0.36f, 0, -0.3f, "·.", Sh(b.C, 0.6f), 0.06f, 0.35f, 0.6f);
        foreach (var (cx, cy, rx, ry, stem) in new[] { (0.28f, 0.66f, 0.12f, 0.08f, 0.16f), (0.7f, 0.6f, 0.15f, 0.1f, 0.22f), (0.48f, 0.4f, 0.22f, 0.15f, 0.42f) })
        {
            b.Arc(cx, cy + ry * 0.12f, rx * 0.92f, ry * 0.25f, 0, MathF.PI, 0.025f, (x, y, a, _) => b.G('\'', x, y, 0.05f, Sh(b.C, -0.4f)));
            b.Fill(new Fn(cx - rx, cy - ry, cx + rx, cy + ry * 0.2f, (x, y) => Sq((x - cx) / rx) + Sq((y - cy) / ry) <= 1 && y < cy + ry * 0.15f,
                (x, y) => Sphere((x - cx) / rx, (y - cy) / ry)), 0.03f, (x, y, l) =>
            {
                if (b.R() < 0.12f) b.G('o', x, y, 0.06f, Sh(b.C, 0.8f), 0, Anim.Pulse, b.R(0, 6), 2f);
                else b.G(b.Pick("nm^n"), x, y, 0.07f, Sh(b.C, l * 0.8f + b.R(-0.1f, 0.1f)));
            });
            b.Fill(new Cyl(cy, cy + stem, cx, rx * 0.22f, true), 0.026f, (x, y, l) => b.G(b.Pick("|l"), x, y, 0.065f, Sh(Cream, l * 0.6f - 0.1f)));
        }
        b.Shadow(0.5f, 0.86f, 0.36f);
    }

    private static void Charcoal(B b)
    {
        b.Glow(0.46f, 0.68f, 0.3f, Ember);
        b.Particles(6, 0.34f, 0.66f, 0.38f, 0.04f, -0.36f, "~s°", Smoke with { A = 0.6f }, 0.085f, 0.3f, 0.5f);
        b.Particles(5, 0.36f, 0.64f, 0.56f, 0, -0.34f, "·.'", Fire, 0.055f, 0.9f);
        foreach (var (x, y, rx, ry) in new[] { (0.66f, 0.72f, 0.17f, 0.12f), (0.38f, 0.66f, 0.22f, 0.17f), (0.56f, 0.5f, 0.17f, 0.13f), (0.22f, 0.78f, 0.1f, 0.07f) })
            b.Fill(new Ell(x, y, rx, ry), 0.028f, (px, py, l) =>
            {
                // glowing cracks low down, glassy black facets catching the light up top
                if (l < -0.15f && b.R() < 0.3f) b.G(b.Pick("*~,"), px, py, 0.065f, Ember, b.R(-1, 1), Anim.Flicker, b.R(0, 6), b.R(3, 6));
                else if (l > 0.45f && b.R() < 0.4f) b.G(b.Pick("/="), px, py, 0.06f, Sh(Hex(0x6a6870), l), -0.6f);
                else b.G(b.Pick("#%8&"), px, py, 0.062f, Sh(Hex(0x2e2c30), l * 0.8f + 0.1f), b.R(-0.4f, 0.4f));
            }, 0.3f);
        b.Shadow(0.48f, 0.86f, 0.38f);
    }

    private static void Blocks(B b)
    {
        Tex top = (x, y, l) => b.G(b.R() < 0.12f ? '/' : b.Pick("#=+"), x, y, 0.07f, Sh(b.C, 0.45f + b.R(-0.1f, 0.1f)), b.R(-0.2f, 0.2f));
        Tex front = (x, y, l) => b.G(b.Pick("#%#="), x, y, 0.072f, Sh(b.C, l + b.R(-0.12f, 0.12f)));
        Tex side = (x, y, l) => b.G(b.Pick("#%:"), x, y, 0.07f, Sh(b.C, -0.5f + b.R(-0.1f, 0.1f)));
        Box3(b, 0.26f, 0.34f, 0.34f, 0.23f, 0.24f, top, front, side, 0.032f);
        Box3(b, 0.49f, 0.6f, 0.34f, 0.25f, 0.24f, top, front, side, 0.032f);
        Box3(b, 0.1f, 0.6f, 0.36f, 0.25f, 0.24f, top, front, side, 0.032f);
        b.Shadow(0.5f, 0.88f, 0.42f);
    }

    private static void Bricks(B b)
    {
        float w = 0.25f, h = 0.1f, d = 0.16f;
        var rows = new[] { (0.3f, 0.48f, 1), (0.165f, 0.61f, 2), (0.03f, 0.74f, 3) };
        foreach (var (x0, y, n) in rows)
            for (int i = n - 1; i >= 0; i--)
            {
                var c = b.C.Darkened(b.R(-0.08f, 0.14f));
                Box3(b, x0 + i * (w + 0.02f), y, w, h, d,
                    (x, yy, l) => b.G(b.Pick("#=:"), x, yy, 0.05f, Sh(c, 0.45f + b.R(-0.1f, 0.1f))),
                    (x, yy, l) => b.G(b.Pick("#%#&"), x, yy, 0.055f, Sh(c, l + b.R(-0.15f, 0.15f))),
                    (x, yy, l) => b.G(b.Pick("#:"), x, yy, 0.05f, Sh(c, -0.5f)), 0.022f, c);
            }
        b.Shadow(0.5f, 0.88f, 0.44f);
    }

    private static void Rope(B b)
    {
        // the free end, then the coil from the outside in
        b.Stroke(Bez(V(0.84f, 0.6f), V(0.94f, 0.72f), V(0.82f, 0.86f), V(0.66f, 0.88f)), 0.026f, "S", 0.075f, t => Sh(b.C, 0.1f));
        b.Along(t => { float a = (1 - t) * MathF.Tau * 4.2f, r = 0.07f + 0.29f * (1 - t); return V(0.5f + MathF.Cos(a) * r, 0.6f + MathF.Sin(a) * r * 0.55f); }, 0.024f,
            (x, y, a, t) =>
            {
                float front = MathF.Sin((1 - t) * MathF.Tau * 4.2f);
                b.G(b.Pick("Ss"), x, y, 0.075f, Sh(b.C, front * 0.4f + (0.6f - y) * 0.8f + b.R(-0.1f, 0.1f)), a);
            });
        b.G('•', 0.5f, 0.6f, 0.07f, Sh(b.C, -0.8f));
        b.Shadow(0.5f, 0.82f, 0.4f);
    }

    private static void GlassPanes(B b)
    {
        foreach (var (x, y, w, h, lean) in new[] { (0.16f, 0.32f, 0.36f, 0.52f, -0.06f), (0.44f, 0.24f, 0.4f, 0.6f, 0.08f) })
        {
            float x0 = x, x1 = x + w, yt = y, yb = y + h;
            b.Line(x0 + 0.06f, yt + 0.12f, x0 + 0.2f, yt + 0.02f, 0.03f, (px, py, a, _) => b.G('/', px, py, 0.07f, Colors.White with { A = 0.9f }, Orient('/', a), Anim.Sheen));
            b.Line(x0 + 0.08f, yt + 0.24f, x0 + 0.28f, yt + 0.08f, 0.03f, (px, py, a, _) => b.G('/', px, py, 0.06f, Colors.White with { A = 0.6f }, Orient('/', a), Anim.Sheen));
            b.Along(t =>
            {
                float s = t * 4;
                return s < 1 ? V(x0 + lean + (x1 - x0) * s, yt) : s < 2 ? V(x1 + lean * (2 - s), yt + (yb - yt) * (s - 1)) : s < 3 ? V(x1 - (x1 - x0) * (s - 2), yb) : V(x0 + lean * (s - 3), yb - (yb - yt) * (s - 3));
            }, 0.026f, (px, py, a, _) => b.G('|', px, py, 0.065f, Sh(b.C, 0.3f), Orient('|', a), Anim.Sheen));
            b.Fill(new Poly(0.2f, [x0 + lean, yt, x1 + lean, yt, x1, yb, x0, yb], -0.4f, 0.3f), 0.04f, Sparse(b, "·.:", b.C, 0.55f, 0.06f, 0.6f), hide: false);
        }
        b.Shadow(0.5f, 0.86f, 0.38f);
    }

    private static void PaperStack(B b)
    {
        // a loose written sheet on top, a corner curling; the stack under it, its edges in fine lines
        b.Fill(new Poly(0.3f, [0.74f, 0.42f, 0.84f, 0.45f, 0.78f, 0.49f]), 0.02f, (x, y, l) => b.G('/', x, y, 0.05f, Sh(Paper, -0.4f)));
        var sheet = new Poly(0.5f, [0.2f, 0.47f, 0.58f, 0.35f, 0.84f, 0.45f, 0.46f, 0.58f], -0.3f, 0);
        b.Fill(sheet, 0.022f, (x, y, l) =>
        {
            // rows run along the sheet's tilt
            float u = y + (x - 0.2f) * 0.32f;
            Page(b, Paper, 0.47f, 0.045f, 0.24f, 0.8f)(x, u, l);
            var m = b.M[^1];
            m.Y = y;
            m.R = -0.3f;
            b.M[^1] = m;
        }, 0.2f);
        Box3(b, 0.16f, 0.56f, 0.56f, 0.18f, 0.36f,
            (x, y, l) => b.G(b.Pick("=-"), x, y, 0.05f, Sh(Paper, 0.35f + b.R(-0.05f, 0.05f)), -0.3f),
            (x, y, l) => b.G('≡', x, y, 0.055f, Sh(Paper, -0.1f + b.R(-0.12f, 0.12f))),
            (x, y, l) => b.G('≡', x, y, 0.055f, Sh(Paper, -0.45f + b.R(-0.1f, 0.1f))), 0.022f, Paper);
        b.Shadow(0.5f, 0.86f, 0.4f);
    }

    private static void Pigments(B b)
    {
        b.C.ToHsv(out float h0, out float s0, out float v0);
        var bowls = new[] { (0.28f, 0.72f, 0f), (0.72f, 0.72f, 0.58f), (0.5f, 0.5f, 0.3f) };
        foreach (var (cx, cy, dh) in bowls)
        {
            var col = Color.FromHsv((h0 + dh) % 1f, MathF.Max(0.6f, s0), MathF.Max(0.75f, v0));
            b.Particles(3, cx - 0.06f, cx + 0.06f, cy - 0.06f, 0, -0.16f, "·.", col, 0.05f, 0.4f, 0.8f);
            b.Fill(new Ell(cx, cy - 0.04f, 0.13f, 0.06f), 0.024f, (x, y, l) => b.G(b.Pick(".:*·"), x, y, 0.06f, Sh(col, l * 0.7f + b.R(-0.2f, 0.2f))));
            b.Fill(new Fn(cx - 0.17f, cy - 0.02f, cx + 0.17f, cy + 0.13f, (x, y) => y > cy - 0.02f && Sq((x - cx) / 0.17f) + Sq((y - cy + 0.02f) / 0.15f) <= 1,
                (x, y) => Sphere((x - cx) / 0.17f, (y - cy) / 0.13f)), 0.03f, Glyphs(b, "=~", Hex(0xc89870), 0.065f, 0.05f));
        }
        b.Shadow(0.5f, 0.86f, 0.4f);
    }

    private static void Thread(B b)
    {
        Strand(b, Bez(V(0.48f, 0.52f), V(0.7f, 0.66f), V(0.9f, 0.8f), V(0.62f, 0.86f)), b.C, "~", 0.06f, 0.012f, 0.026f);
        foreach (var (cx, top, h, r) in new[] { (0.34f, 0.3f, 0.48f, 0.15f), (0.68f, 0.24f, 0.36f, 0.11f) })
        {
            b.Fill(new Ell(cx, top, r * 1.25f, r * 0.42f, 0.5f), 0.028f, (x, y, l) => b.G(b.Pick("=~"), x, y, 0.06f, Sh(Wood, l * 0.6f + b.R(-0.1f, 0.1f))));
            b.Fill(new Cyl(top, top + h, cx, r, true), 0.03f, (x, y, l) => b.G(b.Pick("≈=≈"), x, y, 0.07f, Sh(b.C, l * 0.8f + b.R(-0.08f, 0.08f))));
            b.Fill(new Ell(cx, top + h, r * 1.25f, r * 0.42f), 0.028f, (x, y, l) => b.G('=', x, y, 0.06f, Sh(Wood, -0.3f)));
        }
        b.Shadow(0.5f, 0.88f, 0.4f);
    }

    private static void Cloth(B b)
    {
        // the unrolled drape, its weave and folds; the roll's spiral end; the roll
        b.Fill(new Poly(0, [0.22f, 0.52f, 0.8f, 0.52f, 0.88f, 0.88f, 0.12f, 0.88f]), 0.034f, (x, y, l) =>
        {
            float fold = MathF.Sin(x * 26) * 0.35f;
            int k = ((int)MathF.Floor(x / 0.034f) + (int)MathF.Floor(y / 0.034f)) & 1;
            b.G(k == 0 ? 'x' : '+', x, y, 0.065f, Sh(b.C, fold + (k == 0 ? 0.08f : -0.08f) - (y - 0.52f) * 0.6f));
        }, 0f);
        b.Along(t => { float a = t * MathF.Tau * 3.2f, r = 0.015f + 0.13f * t; return V(0.2f + MathF.Cos(a) * r * 0.4f, 0.38f + MathF.Sin(a) * r); }, 0.024f,
            (x, y, a, _) => b.G('-', x, y, 0.055f, Sh(b.C, -0.35f), a));
        b.Fill(new Ell(0.2f, 0.38f, 0.06f, 0.15f, 0.3f), 0.028f, Glyphs(b, "≈", b.C, 0.06f, 0.1f));
        b.Fill(new Cyl(0.2f, 0.82f, 0.38f, 0.15f), 0.032f, (x, y, l) => b.G(b.Pick("≈≈="), x, y, 0.07f, Sh(b.C, l * 0.85f + b.R(-0.07f, 0.07f))));
        b.Shadow(0.5f, 0.9f, 0.42f);
    }

    private static void Tunic(B b, bool fine)
    {
        var shape = new Poly(0, [0.2f, 0.3f, 0.38f, 0.22f, 0.62f, 0.22f, 0.8f, 0.3f, 0.84f, 0.84f, 0.16f, 0.84f], -0.6f, -0.5f);
        if (fine)
        {
            b.Sparkles(3, 0.5f, 0.5f, 0.3f, 0.3f, GoldLit, 0.08f);
            foreach (float y in new[] { 0.42f, 0.54f, 0.66f }) b.G('o', 0.5f, y, 0.06f, GoldLit, 0, Anim.Sheen);
            b.Line(0.17f, 0.8f, 0.83f, 0.8f, 0.03f, (x, y, a, _) => b.G(b.Pick("§*"), x, y, 0.065f, Gold, 0, Anim.Sheen));
        }
        else b.Line(0.5f, 0.38f, 0.5f, 0.82f, 0.03f, (x, y, a, _) => b.G(':', x, y, 0.06f, Sh(b.C, -0.5f), Orient(':', a)));
        // collar: a V, darker
        b.Line(0.38f, 0.23f, 0.5f, 0.38f, 0.024f, (x, y, a, _) => b.G('\\', x, y, 0.065f, fine ? Gold : Sh(b.C, -0.55f), Orient('\\', a)));
        b.Line(0.62f, 0.23f, 0.5f, 0.38f, 0.024f, (x, y, a, _) => b.G('/', x, y, 0.065f, fine ? Gold : Sh(b.C, -0.55f), Orient('/', a)));
        b.Fill(new Poly(0, [0.39f, 0.23f, 0.61f, 0.23f, 0.5f, 0.36f]), 0.03f, Glyphs(b, "≈", b.C.Darkened(0.5f), 0.06f, 0));
        // the fold across, the sleeves folded in
        b.Line(0.17f, 0.56f, 0.83f, 0.56f, 0.03f, (x, y, a, _) => b.G('-', x, y, 0.065f, Sh(b.C, -0.6f), a));
        b.Fill(shape, 0.034f, (x, y, l) => b.G('≈', x, y, 0.07f, Sh(b.C, l + (y > 0.56f ? -0.15f : 0.05f) + b.R(-0.06f, 0.06f))), 0.25f);
        b.Shadow(0.5f, 0.88f, 0.38f);
    }

    private static void Flour(B b)
    {
        b.Particles(6, 0.36f, 0.64f, 0.3f, 0, -0.24f, "·.", White with { A = 0.8f }, 0.05f, 0.35f, 0.8f);
        b.Fill(new Ell(0.5f, 0.33f, 0.2f, 0.08f), 0.024f, Powder(b, b.C, 0.06f, ".:°·"));
        Sack(b, 0.5f, 0.6f, 0.3f, 0.28f, true);
        b.Shadow(0.5f, 0.88f, 0.36f);
    }

    private static void Bread(B b)
    {
        b.Particles(4, 0.36f, 0.6f, 0.36f, 0.02f, -0.3f, "~S", Steam with { A = 0.7f }, 0.08f, 0.35f, 0.4f);
        // a slice in front: crumb and crust
        b.Arc(0.76f, 0.72f, 0.11f, 0.12f, 0, MathF.Tau, 0.026f, (x, y, a, _) => b.G('=', x, y, 0.06f, Sh(b.C, -0.35f), a));
        b.Fill(new Ell(0.76f, 0.72f, 0.1f, 0.11f, 0.3f), 0.026f, (x, y, l) => b.G(b.Pick("o°c.%"), x, y, 0.055f, Sh(Cream, l - 0.1f + b.R(-0.15f, 0.1f))));
        // scores across the top, flour dusting
        for (int i = 0; i < 3; i++)
            b.Line(0.26f + i * 0.13f, 0.6f, 0.36f + i * 0.13f, 0.42f, 0.026f, (x, y, a, _) => b.G('/', x, y, 0.07f, Sh(b.C, -0.55f), Orient('/', a)));
        for (int i = 0; i < 10; i++) b.G('.', b.R(0.2f, 0.72f), b.R(0.42f, 0.52f), 0.05f, Cream with { A = 0.8f });
        b.Fill(new Fn(0.1f, 0.34f, 0.86f, 0.76f, (x, y) => Sq((x - 0.47f) / 0.37f) + Sq((y - 0.6f) / 0.25f) <= 1 && y < 0.76f,
            (x, y) => Sphere((x - 0.47f) / 0.37f, (y - 0.62f) / 0.25f)), 0.031f, (x, y, l) => b.G(Ramp("~nmw", l + b.R(-0.2f, 0.2f)), x, y, 0.075f, Sh(b.C, l * 0.9f)));
        b.Shadow(0.5f, 0.8f, 0.42f);
    }

    private static void Wine(B b)
    {
        // a goblet catching drips from the tap
        for (int i = 0; i < 3; i++) b.G('.', 0.54f, 0.6f, 0.07f, Sh(b.C, 0.2f), 0, Anim.Drift, i / 3f, 0.8f, 0.1f, 0.12f);
        b.Fill(new Fn(0.62f, 0.62f, 0.86f, 0.74f, (x, y) => y > 0.64f && Sq((x - 0.74f) / 0.1f) + Sq((y - 0.64f) / 0.1f) <= 1, (x, y) => Sphere((x - 0.74f) / 0.1f, -0.2f)), 0.024f,
            Glyphs(b, "≈~", b.C, 0.06f, 0));
        b.Arc(0.74f, 0.64f, 0.11f, 0.11f, 0, MathF.PI, 0.026f, (x, y, a, _) => b.G('|', x, y, 0.06f, Glass with { A = 0.8f }, Orient('|', a)));
        b.Line(0.74f, 0.75f, 0.74f, 0.84f, 0.025f, (x, y, a, _) => b.G('|', x, y, 0.06f, Glass, Orient('|', a)));
        b.Line(0.68f, 0.86f, 0.8f, 0.86f, 0.025f, (x, y, a, _) => b.G('=', x, y, 0.06f, Glass, a));
        // the barrel: hoops, tap, staves
        b.G('=', 0.5f, 0.58f, 0.08f, Iron);
        b.G('o', 0.46f, 0.58f, 0.06f, Sh(Iron, 0.3f));
        foreach (float hy in new[] { 0.28f, 0.48f, 0.7f })
            b.Arc(0.38f, hy, 0.215f, 0.05f, 0.1f, MathF.PI - 0.1f, 0.026f, (x, y, a, _) => b.G('=', x, y, 0.065f, Sh(Iron, (0.38f - x) * 2.5f), a, Anim.Sheen));
        b.Fill(new Fn(0.14f, 0.18f, 0.62f, 0.82f, (x, y) =>
        {
            float t = (y - 0.5f) / 0.32f;
            return MathF.Abs(t) <= 1 && MathF.Abs(x - 0.38f) < 0.22f * (1 - 0.3f * t * t);
        }, (x, y) => Sphere((x - 0.38f) / 0.24f, (y - 0.5f) / 0.6f)), 0.03f, (x, y, l) =>
        {
            bool seam = MathF.Abs(((x - 0.38f) / 0.05f) % 1f) < 0.18f;
            b.G(seam ? '|' : b.Pick("|!"), x, y, 0.07f, Sh(Wood, l + (seam ? -0.3f : 0) + b.R(-0.1f, 0.1f)));
        });
        b.Fill(new Ell(0.38f, 0.18f, 0.15f, 0.04f, -0.3f), 0.025f, Glyphs(b, "=", WoodDark, 0.06f, 0.05f));
        b.Shadow(0.48f, 0.86f, 0.4f);
    }

    private static void Ingot(B b, float x, float y, float w, float h, float d, Color c, bool aether)
    {
        float s = h * 0.55f, dx = d * 0.62f, dy = d * 0.5f;
        // the stamp pressed into the top, sharp rims, then the faces: brushed top, front, a dark end
        b.G('£', x + w / 2 + dx / 2, y - dy / 2, 0.1f, Sh(c, -0.45f), -0.15f);
        if (aether)
            b.Line(x + s, y + h * 0.55f, x + w - s, y + h * 0.55f, 0.03f, (px, py, a, _) => b.G('≈', px, py, 0.06f, Sh(c, 0.8f), 0, Anim.Pulse, px * 9, 4f));
        void Edge(float x0, float y0, float x1, float y1, float l) =>
            b.Line(x0, y0, x1, y1, 0.018f, (px, py, a, _) => b.G('-', px, py, 0.05f, Sh(c, l), a, Anim.Sheen));
        Edge(x + s, y, x + w - s, y, 0.85f);
        Edge(x, y + h, x + s, y, 0.6f);
        Edge(x + w - s, y, x + w - s + dx, y - dy, 0.6f);
        Edge(x + s, y, x + s + dx, y - dy, 0.7f);
        Edge(x + w, y + h, x + w - s, y, 0.1f);
        b.Fill(new Poly(0.6f, [x + s, y, x + s + dx, y - dy, x + w - s + dx, y - dy, x + w - s, y]), 0.022f, Brushed(b, c, -0.2f, "=-=", 0.055f), 0.25f);
        b.Fill(new Poly(-0.05f, [x, y + h, x + s, y, x + w - s, y, x + w, y + h], 0, -0.5f), 0.022f, Brushed(b, c, 0, "==-", 0.06f), 0.25f);
        b.Fill(new Poly(-0.6f, [x + w, y + h, x + w - s, y, x + w - s + dx, y - dy, x + w + dx, y + h - dy]), 0.022f, Brushed(b, c, 0, "#:", 0.05f), 0.25f);
    }

    private static void Ingots(B b, bool aether)
    {
        if (aether)
        {
            b.Glow(0.5f, 0.55f, 0.42f, b.C, true);
            b.Particles(5, 0.3f, 0.7f, 0.4f, 0, -0.3f, "·+", Sh(b.C, 0.6f), 0.06f, 0.45f);
        }
        Ingot(b, 0.28f, 0.47f, 0.42f, 0.13f, 0.22f, b.C, aether);
        Ingot(b, 0.5f, 0.64f, 0.42f, 0.14f, 0.22f, b.C.Darkened(0.06f), aether);
        Ingot(b, 0.08f, 0.64f, 0.42f, 0.14f, 0.22f, b.C, aether);
        b.Shadow(0.5f, 0.84f, 0.44f);
    }

    private static void Plates(B b)
    {
        foreach (var (x, y) in new[] { (0.3f, 0.5f), (0.36f, 0.44f) }) b.G('o', x, y, 0.06f, Sh(b.C, -0.4f));
        for (int i = 2; i >= 0; i--)
        {
            float x = 0.12f + i * 0.03f, y = 0.58f + (2 - i) * 0.07f - 0.07f * 2 + i * 0f;
            y = 0.5f + (2 - i) * 0.08f;
            Box3(b, x, y, 0.56f, 0.04f, 0.42f, Brushed(b, b.C, -0.45f, "-=-", 0.07f), Brushed(b, b.C, 0, "=", 0.06f), Brushed(b, b.C.Darkened(0.4f), 0, "/", 0.055f), 0.028f);
        }
        b.Shadow(0.5f, 0.82f, 0.44f);
    }

    private static void GoldLeaf(B b)
    {
        b.Sparkles(5, 0.5f, 0.45f, 0.38f, 0.3f, GoldLit, 0.09f);
        int from = b.M.Count;
        b.Fill(new Poly(0.3f, [0.5f, 0.18f, 0.8f, 0.22f, 0.74f, 0.42f, 0.44f, 0.38f]), 0.028f, (x, y, l) =>
            b.G('~', x, y, 0.065f, Sh(b.C, l + MathF.Sin(x * 40) * 0.3f), 0.1f, Anim.Bob | Anim.Sheen, 0, 1.6f, 0.03f));
        for (int i = from; i < b.M.Count; i++) { var m = b.M[i]; m.P = 0; b.M[i] = m; }
        foreach (var (x, y, w, h, l) in new[] { (0.14f, 0.62f, 0.52f, 0.2f, 0.3f), (0.3f, 0.52f, 0.52f, 0.18f, 0.1f) })
            b.Fill(new Poly(l, [x, y, x + w, y - 0.04f, x + w + 0.06f, y + h - 0.02f, x + 0.04f, y + h]), 0.028f, (px, py, ll) =>
                b.G(b.Pick("~≈"), px, py, 0.065f, Sh(b.C, ll + MathF.Sin(px * 36 + py * 10) * 0.3f), 0, Anim.Sheen));
        b.Shadow(0.5f, 0.86f, 0.4f);
    }

    private static void Tools(B b)
    {
        int from = b.M.Count;
        // hammer, upright then leaned right
        b.Fill(new Poly(0, [0.34f, 0.12f, 0.66f, 0.12f, 0.66f, 0.26f, 0.34f, 0.26f], -0.8f, -0.6f), 0.028f, Brushed(b, Iron, 0, "#=#", 0.07f));
        b.Line(0.5f, 0.27f, 0.5f, 0.9f, 0.028f, (x, y, a, t) => b.G(t > 0.7f ? 'x' : '|', x, y, 0.07f, t > 0.7f ? Leather : Sh(Wood, 0.2f - b.R(0, 0.2f)), t > 0.7f ? 0 : Orient('|', a)));
        Turn(b, from, 0.5f, 0.5f, 0.55f);
        from = b.M.Count;
        // pick behind, leaned left
        b.Along(Bez(V(0.18f, 0.28f), V(0.5f, 0.04f), V(0.82f, 0.28f)), 0.026f, (x, y, a, t) =>
            b.G(t < 0.08f || t > 0.92f ? '^' : '#', x, y, 0.075f, Sh(Iron, 0.4f - t * 0.6f), a + (t < 0.08f ? -1.2f : t > 0.92f ? 1.2f : 0), Anim.Sheen));
        b.Line(0.5f, 0.18f, 0.5f, 0.9f, 0.028f, (x, y, a, _) => b.G('|', x, y, 0.07f, Sh(Wood, -0.1f), Orient('|', a)));
        Turn(b, from, 0.5f, 0.5f, -0.55f);
        b.Shadow(0.5f, 0.9f, 0.36f);
    }

    private static void Scaffold(B b)
    {
        foreach (var (x, y) in new[] { (0.18f, 0.5f), (0.5f, 0.5f), (0.82f, 0.5f), (0.18f, 0.14f), (0.5f, 0.14f), (0.82f, 0.14f) })
            b.G('X', x, y, 0.07f, Hex(0xc8b080));
        b.Line(0.18f, 0.48f, 0.82f, 0.48f, 0.03f, (x, y, a, _) => b.G('=', x, y, 0.075f, Sh(b.C, 0.3f), a));
        foreach (float y in new[] { 0.14f, 0.5f, 0.86f })
            b.Line(0.14f, y, 0.86f, y, 0.032f, (x, yy, a, _) => b.G('-', x, yy, 0.075f, Sh(b.C, 0.1f), a));
        foreach (float x in new[] { 0.18f, 0.5f, 0.82f })
            b.Line(x, 0.08f, x, 0.9f, 0.03f, (xx, y, a, _) => b.G('|', xx, y, 0.075f, Sh(b.C, -0.05f + b.R(-0.1f, 0.1f)), Orient('|', a)));
        b.Line(0.18f, 0.86f, 0.5f, 0.5f, 0.034f, (x, y, a, _) => b.G('/', x, y, 0.07f, Sh(b.C, -0.3f), Orient('/', a)));
        b.Line(0.5f, 0.5f, 0.82f, 0.14f, 0.034f, (x, y, a, _) => b.G('/', x, y, 0.07f, Sh(b.C, -0.3f), Orient('/', a)));
        b.Line(0.5f, 0.86f, 0.82f, 0.5f, 0.034f, (x, y, a, _) => b.G('/', x, y, 0.07f, Sh(b.C, -0.4f), Orient('/', a)));
        b.Line(0.18f, 0.14f, 0.5f, 0.5f, 0.034f, (x, y, a, _) => b.G('\\', x, y, 0.07f, Sh(b.C, -0.4f), Orient('\\', a)));
        b.Shadow(0.5f, 0.92f, 0.42f);
    }

    private static void Cogs(B b)
    {
        Gear(b, 0.36f, 0.58f, 0.25f, 12, b.C, 0.8f);
        Gear(b, 0.72f, 0.36f, 0.17f, 8, Sh(b.C, -0.1f), -0.8f * 25 / 17f);
        Gear(b, 0.76f, 0.76f, 0.11f, 6, Sh(b.C, 0.1f), -0.8f * 25 / 11f);
    }

    private static void Clockwork(B b)
    {
        b.G('o', 0.68f, 0.68f, 0.07f, Red, 0, Anim.Twinkle, 0, 1.5f);
        // the balance spring
        b.Along(t => { float a = t * MathF.Tau * 3, r = 0.01f + 0.09f * t; return V(0.68f + MathF.Cos(a) * r, 0.68f + MathF.Sin(a) * r); }, 0.02f,
            (x, y, a, _) => b.G('-', x, y, 0.05f, Sh(Iron, 0.4f), a, Anim.Spin, 0, 2.4f, 0.68f, 0.68f));
        Gear(b, 0.36f, 0.42f, 0.26f, 14, b.C, 0.6f);
        Gear(b, 0.74f, 0.32f, 0.15f, 8, Sh(b.C, -0.15f), -0.6f * 26 / 15f);
        b.Fill(new Ell(0.5f, 0.55f, 0.42f, 0.38f, -0.6f), 0.05f, Sparse(b, "·", Brass, 0.4f, 0.05f, 0.5f));
    }

    private static void Springs(B b)
    {
        for (int s = 0; s < 2; s++)
        {
            float cx = s == 0 ? 0.36f : 0.68f, top = s == 0 ? 0.14f : 0.34f, h = s == 0 ? 0.7f : 0.5f, r = s == 0 ? 0.15f : 0.11f;
            b.Along(t => { float a = t * MathF.Tau * (s == 0 ? 6.5f : 4.5f); return V(cx + MathF.Cos(a) * r, top + t * h + MathF.Sin(a) * r * 0.3f); }, 0.02f,
                (x, y, a, t) =>
                {
                    float ang = t * MathF.Tau * (s == 0 ? 6.5f : 4.5f);
                    bool front = MathF.Sin(ang) > 0;
                    b.G('-', x, y, 0.07f, Sh(b.C, front ? 0.25f - MathF.Cos(ang) * 0.4f : -0.6f), a, Anim.Bob | Anim.Sheen, s * 1.3f, 5f, 0.025f * (1 - t));
                });
        }
        b.Shadow(0.5f, 0.88f, 0.36f);
    }

    private static void Wire(B b)
    {
        b.Stroke(Bez(V(0.8f, 0.6f), V(0.92f, 0.76f), V(0.72f, 0.9f), V(0.58f, 0.84f)), 0.024f, "~", 0.065f, _ => Sh(b.C, 0.2f), a: Anim.Sheen);
        for (int i = 0; i < 11; i++)
        {
            float cx = 0.24f + i * 0.052f;
            b.Arc(cx, 0.56f, 0.1f, 0.24f, 0, MathF.Tau, 0.024f, (x, y, a, _) =>
            {
                bool front = x < cx;
                b.G('-', x, y, 0.06f, Sh(b.C, front ? 0.3f - (y - 0.56f) * 1.2f : -0.55f) with { A = front ? 1 : 0.8f }, a, Anim.Sheen);
            });
        }
        b.Shadow(0.5f, 0.86f, 0.38f);
    }

    private static void Lenses(B b)
    {
        foreach (var (cx, cy, rx, ry) in new[] { (0.42f, 0.48f, 0.27f, 0.32f), (0.74f, 0.62f, 0.15f, 0.19f) })
        {
            b.Arc(cx, cy, rx * 0.72f, ry * 0.72f, 3.4f, 4.6f, 0.028f, (x, y, a, _) => b.G('(', x, y, 0.09f, Colors.White with { A = 0.9f }, a + MathF.PI / 2, Anim.Sheen));
            b.Arc(cx, cy, rx, ry, 0, MathF.Tau, 0.028f, (x, y, a, _) => b.G('0', x, y, 0.07f, Sh(Brass, Sphere((x - cx) / rx, (y - cy) / ry) * 0.8f), a + MathF.PI / 2, Anim.Sheen));
            for (int k = 1; k <= 2; k++)
                b.Arc(cx, cy, rx * (0.35f + k * 0.2f), ry * (0.35f + k * 0.2f), 0.2f, 2.6f, 0.04f, (x, y, a, _) => b.G(')', x, y, 0.06f, b.C with { A = 0.45f }, a - MathF.PI / 2));
            b.Fill(new Ell(cx, cy, rx * 0.95f, ry * 0.95f, 0.2f), 0.04f, Sparse(b, "·.", b.C, 0.6f, 0.05f, 0.55f));
        }
        b.Shadow(0.5f, 0.88f, 0.38f);
    }

    private static void Chair(B b, int grade)
    {
        var c = b.C;
        float x = 0.26f, y = 0.54f, w = 0.4f, d = 0.26f, dx = d * 0.62f, dy = d * 0.5f;
        Tex grain = Grain(b, c, 0, grade == 0 ? "=-#" : "=-~");
        if (grade == 2)
        {
            b.Fill(new Ell(x + w / 2 + dx / 2, y - dy / 2 - 0.02f, 0.2f, 0.07f), 0.026f, (px, py, l) => b.G('≈', px, py, 0.065f, Sh(Red, l)));
            foreach (float px in new[] { x + dx, x + w + dx }) b.G('o', px, y - dy - 0.35f, 0.08f, GoldLit, 0, Anim.Sheen);
            b.G('§', x + dx + w / 2, y - dy - 0.3f, 0.1f, Gold, 0, Anim.Sheen);
        }
        // front legs, seat, back legs, the back
        foreach (float lx in new[] { x + 0.02f, x + w - 0.02f })
            b.Line(lx, y + 0.05f, lx, 0.88f, 0.028f, (px, py, a, _) => b.G(grade == 2 ? '(' : '|', px, py, 0.075f, Sh(c, -0.1f), Orient('|', a)));
        Box3(b, x, y, w, 0.05f, d, grain, Grain(b, c, 0, "="), Grain(b, c.Darkened(0.3f), 0, "|"), 0.03f);
        foreach (float lx in new[] { x + w + dx - 0.02f })
            b.Line(lx, y - dy + 0.05f, lx, 0.8f, 0.028f, (px, py, a, _) => b.G('|', px, py, 0.07f, Sh(c, -0.5f), Orient('|', a)));
        int slats = grade == 0 ? 2 : 3;
        for (int i = 0; i < slats; i++)
        {
            float sy = y - dy - 0.3f + i * 0.08f;
            b.Line(x + dx, sy, x + w + dx, sy, 0.03f, (px, py, a, _) => b.G(grade == 0 ? '-' : '=', px, py, 0.075f, Sh(c, 0.2f - i * 0.1f), a));
        }
        foreach (float px in new[] { x + dx, x + w + dx })
            b.Line(px, y - dy - 0.34f, px, y - dy, 0.028f, (qx, qy, a, _) => b.G('|', qx, qy, 0.075f, Sh(c, 0.1f), Orient('|', a)));
        b.Shadow(0.5f, 0.88f, 0.36f);
    }

    private static void Pallet(B b)
    {
        for (int i = 0; i < 10; i++)
        {
            float x = b.R(0.12f, 0.86f), y = b.R(0.46f, 0.58f);
            float a = b.R(-0.9f, 0.9f) - MathF.PI / 2;
            Strand(b, t => V(x + MathF.Cos(a) * 0.08f * t, y + MathF.Sin(a) * 0.08f * t), Straw, "|", 0.06f, 0.012f, 0.025f);
        }
        Box3(b, 0.12f, 0.58f, 0.66f, 0.12f, 0.3f,
            (x, y, l) => { char g = b.Pick("/\\|-,`"); b.G(g, x, y, 0.065f, Sh(b.C, 0.35f + b.R(-0.25f, 0.25f)), b.R(-1.5f, 1.5f)); },
            (x, y, l) => { char g = b.Pick("/\\|-"); b.G(g, x, y, 0.065f, Sh(b.C, b.R(-0.35f, 0.15f)), b.R(-1.2f, 1.2f)); },
            (x, y, l) => b.G(b.Pick("/\\"), x, y, 0.06f, Sh(b.C, -0.5f), b.R(-1f, 1f)), 0.024f);
        b.Shadow(0.5f, 0.84f, 0.42f);
    }

    private static void Bed(B b, bool canopy)
    {
        float x = 0.14f, y = 0.6f, w = 0.62f, h = 0.12f, d = 0.34f, dx = d * 0.62f, dy = d * 0.5f;
        var blanket = canopy ? Red : b.C.Lerp(Hex(0x5a78b0), 0.6f);
        if (canopy)
        {
            // curtains drawn back to the front posts, in folds that sway at the hem; the rail; the posts
            foreach (var (cx, dir) in new[] { (x + 0.03f, 1f), (x + w - 0.03f, -1f) })
                b.Fill(new Poly(0, [cx - 0.05f, 0.16f, cx + 0.05f, 0.16f, cx + 0.03f * dir + 0.025f, 0.62f, cx + 0.03f * dir - 0.025f, 0.62f]), 0.02f, (px, py, l) =>
                {
                    float fold = MathF.Sin((px - cx) * 90);
                    b.G(fold > 0 ? '(' : '|', px, py, 0.055f, Sh(Red, fold * 0.35f - (py - 0.16f) * 0.4f), 0, Anim.Sway, cx * 9, 1.1f, (py - 0.16f) / 0.46f, 0.012f);
                }, 0.2f);
            b.Line(x - 0.02f, 0.14f, x + w + 0.02f, 0.14f, 0.024f, (px, py, a, _) => b.G('=', px, py, 0.07f, Sh(Red, 0.25f), a));
            b.Line(x + w + 0.02f, 0.14f, x + w + dx, 0.14f - dy, 0.024f, (px, py, a, _) => b.G('=', px, py, 0.07f, Sh(Red, -0.1f), a));
            b.Line(x + dx, 0.14f - dy, x + w + dx, 0.14f - dy, 0.024f, (px, py, a, _) => b.G('=', px, py, 0.06f, Sh(Red, -0.3f), a));
            foreach (float px in new[] { x, x + w })
                b.Line(px, 0.12f, px, y + h, 0.026f, (qx, qy, a, _) => b.G('|', qx, qy, 0.065f, Sh(b.C, 0.1f), Orient('|', a)));
            b.Line(x + w + dx, 0.14f - dy, x + w + dx, y + h - dy, 0.026f, (qx, qy, a, _) => b.G('|', qx, qy, 0.06f, Sh(b.C, -0.4f), Orient('|', a)));
        }
        // pillow, blanket fold, the blanket, the frame, the headboard
        b.Fill(new Ell(x + 0.12f + dx * 0.5f, y - dy * 0.5f - 0.02f, 0.08f, 0.04f), 0.02f, Glyphs(b, "oc°", White, 0.055f, 0.2f, 0.1f));
        b.Line(x + 0.3f, y - 0.005f, x + 0.3f + dx, y - dy - 0.005f, 0.024f, (px, py, a, _) => b.G('=', px, py, 0.055f, Sh(blanket, 0.5f), a));
        b.Fill(new Poly(0.45f, [x + 0.28f, y, x + 0.28f + dx, y - dy, x + w + dx, y - dy, x + w, y]), 0.026f, Glyphs(b, "≈~", blanket, 0.06f, 0.05f), 0.3f);
        Box3(b, x, y, w, h, d, Glyphs(b, "≈", Cream, 0.055f, 0.05f), Grain(b, b.C, 0, "=-", 0.065f), Grain(b, b.C.Darkened(0.35f), 0, "|", 0.06f), 0.026f, b.C);
        b.Fill(new Poly(0, [x - 0.02f, y - 0.2f, x + 0.02f, y - 0.22f, x + dx + 0.02f, y - dy - 0.22f, x + dx - 0.02f, y - dy + h, x - 0.02f, y + h]), 0.026f,
            (px, py, l) => b.G('|', px, py, 0.065f, Sh(b.C, -0.2f + b.R(-0.1f, 0.1f))), 0.3f);
        b.Shadow(0.5f, 0.86f, 0.44f);
    }

    private static void WoodenWare(B b)
    {
        // spoon, bowl with its grain in rings, cup behind
        b.Line(0.62f, 0.7f, 0.9f, 0.5f, 0.028f, (x, y, a, _) => b.G('-', x, y, 0.065f, Sh(b.C, 0.2f), a));
        b.G('o', 0.6f, 0.72f, 0.09f, Sh(b.C, 0f));
        b.Fill(new Ell(0.4f, 0.56f, 0.26f, 0.06f, -0.5f), 0.026f, (x, y, l) => b.G('~', x, y, 0.06f, Sh(b.C, -0.5f + (x - 0.4f) * 1.2f), 0));
        b.Arc(0.4f, 0.56f, 0.27f, 0.07f, 0, MathF.Tau, 0.026f, (x, y, a, _) => b.G('=', x, y, 0.065f, Sh(b.C, 0.45f), a));
        b.Fill(new Fn(0.12f, 0.56f, 0.68f, 0.8f, (x, y) => y > 0.56f && Sq((x - 0.4f) / 0.27f) + Sq((y - 0.56f) / 0.24f) <= 1, (x, y) => Sphere((x - 0.4f) / 0.27f, (y - 0.6f) / 0.24f)), 0.03f,
            (x, y, l) => b.G(b.Pick("~-~"), x, y, 0.07f, Sh(b.C, l * 0.9f), MathF.Atan2(y - 0.56f, (x - 0.4f) * 0.4f) * 0.3f));
        b.Fill(new Cyl(0.22f, 0.46f, 0.72f, 0.09f, true), 0.028f, Grain(b, b.C.Darkened(0.1f), MathF.PI / 2, "|"));
        b.Fill(new Ell(0.72f, 0.22f, 0.09f, 0.03f, -0.5f), 0.022f, Glyphs(b, "=", WoodDark, 0.05f, 0));
        b.Shadow(0.48f, 0.84f, 0.38f);
    }

    private static void Silverware(B b)
    {
        // a knife and fork laid on a plate, a goblet behind
        int from = b.M.Count;
        for (int k = -1; k <= 1; k++)
            b.Line(0.5f + k * 0.022f, 0.06f, 0.5f + k * 0.022f, 0.18f, 0.02f, (x, y, a, _) => b.G('|', x, y, 0.05f, Sh(b.C, 0.5f), Orient('|', a), Anim.Sheen));
        b.Line(0.48f, 0.18f, 0.52f, 0.18f, 0.02f, (x, y, a, _) => b.G('=', x, y, 0.05f, Sh(b.C, 0.4f), a));
        b.Line(0.5f, 0.2f, 0.5f, 0.6f, 0.024f, (x, y, a, _) => b.G('|', x, y, 0.06f, Sh(b.C, 0.2f), Orient('|', a), Anim.Sheen));
        Turn(b, from, 0.5f, 0.4f, -0.35f);
        from = b.M.Count;
        b.Fill(new Poly(0, [0.5f, 0.04f, 0.535f, 0.08f, 0.53f, 0.34f, 0.47f, 0.34f], -1, 0), 0.018f, (x, y, l) => b.G('|', x, y, 0.05f, Sh(b.C, l + 0.2f), 0, Anim.Sheen));
        b.Line(0.5f, 0.34f, 0.5f, 0.6f, 0.024f, (x, y, a, _) => b.G('|', x, y, 0.06f, Sh(b.C, -0.1f), Orient('|', a), Anim.Sheen));
        Turn(b, from, 0.5f, 0.4f, 0.4f);
        b.Arc(0.5f, 0.68f, 0.24f, 0.075f, 0, MathF.Tau, 0.024f, (x, y, a, _) => b.G('-', x, y, 0.055f, Sh(b.C, (0.68f - y) * 6), a, Anim.Sheen));
        b.Fill(new Ell(0.5f, 0.68f, 0.38f, 0.13f, 0.1f), 0.026f, (x, y, l) =>
        {
            float rim = Sq((x - 0.5f) / 0.38f) + Sq((y - 0.68f) / 0.13f);
            b.G(rim > 0.55f ? '=' : '·', x, y, 0.055f, Sh(b.C, rim > 0.55f ? (0.68f - y) * 5 + 0.1f : -0.2f), 0, Anim.Sheen);
        }, 0.2f);
        b.Fill(new Fn(0.66f, 0.1f, 0.9f, 0.28f, (x, y) => y > 0.12f && Sq((x - 0.78f) / 0.1f) + Sq((y - 0.12f) / 0.14f) <= 1, (x, y) => Sphere((x - 0.78f) / 0.1f, -0.1f)), 0.022f,
            Brushed(b, b.C, 0, "=#", 0.055f));
        b.Line(0.78f, 0.27f, 0.78f, 0.44f, 0.022f, (x, y, a, _) => b.G('|', x, y, 0.06f, Sh(b.C, 0f), Orient('|', a), Anim.Sheen));
        b.Fill(new Ell(0.78f, 0.45f, 0.07f, 0.02f), 0.018f, Brushed(b, b.C, 0, "=", 0.05f));
        b.Shadow(0.5f, 0.86f, 0.4f);
    }

    private static void Vase(B b)
    {
        float W(float y)
        {
            float t = (y - 0.1f) / 0.72f;
            if (t < 0 || t > 1) return -1;
            if (t < 0.07f) return 0.13f;
            if (t < 0.22f) return 0.07f + (t - 0.07f) * 0.25f;
            return 0.1f + 0.2f * MathF.Sin(MathF.PI * MathF.Min(1, (t - 0.12f) / 0.92f));
        }
        b.C.ToHsv(out float h0, out _, out _);
        var band2 = Color.FromHsv((h0 + 0.55f) % 1, 0.55f, 0.55f);
        b.Fill(new Fn(0.1f, 0.1f, 0.82f, 0.82f, (x, y) => W(y) > 0 && MathF.Abs(x - 0.46f) < W(y), (x, y) => Sphere((x - 0.46f) / MathF.Max(0.01f, W(y)), (y - 0.45f) * 0.8f)), 0.028f,
            (x, y, l) =>
            {
                int band = (int)((y - 0.1f) / 0.72f * 9);
                float nx = (x - 0.46f) / MathF.Max(0.01f, W(y));
                switch (band)
                {
                    case 3: b.G(((int)(x / 0.03f) & 1) == 0 ? '^' : 'v', x, y, 0.065f, Sh(band2, l)); break;
                    case 5: b.G(b.Pick("o·"), x, y, 0.06f, Sh(Cream, l)); break;
                    case 7: b.G('~', x, y, 0.065f, Sh(band2, l), nx * 0.4f); break;
                    default: b.G(b.Pick("=-="), x, y, 0.065f, Sh(b.C, l * 0.9f), nx * 0.35f); break;
                }
            });
        b.Shadow(0.46f, 0.84f, 0.3f);
    }

    private static void Rushlights(B b)
    {
        b.Glow(0.56f, 0.2f, 0.3f, Fire, true);
        b.Particles(4, 0.4f, 0.74f, 0.1f, 0.03f, -0.18f, "~°", Smoke with { A = 0.5f }, 0.07f, 0.3f);
        for (int i = 0; i < 5; i++)
        {
            float f = i / 4f;
            var root = V(0.36f + f * 0.12f, 0.8f);
            var tip = V(0.38f + f * 0.36f, 0.24f + Sq(f - 0.5f) * 0.2f);
            Flame(b, tip.X, tip.Y, 0.09f, 1);
            b.Line(root.X, root.Y, tip.X, tip.Y, 0.028f, (x, y, a, t) => b.G('|', x, y, 0.065f, Sh(t > 0.9f ? Hex(0x4a3a2a) : b.C, b.R(-0.2f, 0.2f)), Orient('|', a)));
        }
        Box3(b, 0.3f, 0.72f, 0.26f, 0.14f, 0.16f, Glyphs(b, "o:", Hex(0x7a5a40), 0.06f), Glyphs(b, "=#", Hex(0xa86a48), 0.065f, 0.05f), Glyphs(b, "#", Hex(0x6a4630), 0.06f, 0.05f), 0.028f);
        b.Shadow(0.46f, 0.9f, 0.3f);
    }

    private static void Lantern(B b)
    {
        b.Glow(0.5f, 0.54f, 0.4f, Fire, true);
        // the frame in front, the flame, the glass, the cap and ring
        foreach (float x in new[] { 0.32f, 0.68f, 0.5f })
            b.Line(x, 0.32f, x, 0.76f, 0.028f, (px, py, a, _) => b.G('|', px, py, 0.07f, Sh(b.C, x < 0.4f ? 0.3f : x > 0.6f ? -0.4f : 0f), Orient('|', a), Anim.Sheen));
        Flame(b, 0.5f, 0.7f, 0.22f, 3);
        b.Fill(new Poly(0, [0.32f, 0.32f, 0.68f, 0.32f, 0.68f, 0.76f, 0.32f, 0.76f]), 0.045f, Sparse(b, "·.", Hex(0xffd090), 0.5f, 0.05f, 0.6f), hide: false);
        b.Fill(new Poly(0.2f, [0.28f, 0.32f, 0.5f, 0.16f, 0.72f, 0.32f], -0.9f, 0), 0.028f, Brushed(b, b.C, 0, "^#=", 0.07f));
        b.G('o', 0.5f, 0.11f, 0.1f, Sh(b.C, 0.2f), 0, Anim.Sheen);
        Box3(b, 0.3f, 0.76f, 0.4f, 0.07f, 0.1f, Brushed(b, b.C, 0, "="), Brushed(b, b.C, 0, "#="), Brushed(b, b.C.Darkened(0.4f), 0, "#"), 0.026f);
        b.Shadow(0.52f, 0.88f, 0.3f);
    }

    private static void GlimmerLamp(B b)
    {
        b.Glow(0.5f, 0.32f, 0.45f, b.C, true);
        for (int i = 0; i < 4; i++)
            b.G(b.Pick("*+·"), 0.17f + i * 0.02f, 0.06f + i * 0.015f, 0.08f, Sh(b.C, 0.7f), 0, Anim.Orbit | Anim.Twinkle, i * 1.6f, 1.4f - i * 0.15f, 0.5f, 0.32f);
        b.Sparkles(3, 0.5f, 0.32f, 0.1f, 0.1f, Colors.White, 0.08f);
        b.Fill(new Ell(0.5f, 0.32f, 0.15f, 0.15f), 0.026f, (x, y, l) => b.G(b.Pick("*·+:"), x, y, 0.06f, Sh(b.C, l * 0.6f + 0.2f), 0, Anim.Pulse, x * 20, 3f));
        b.Arc(0.5f, 0.5f, 0.1f, 0.03f, 0, MathF.PI, 0.026f, (x, y, a, _) => b.G('=', x, y, 0.065f, Brass, a));
        b.Line(0.5f, 0.52f, 0.5f, 0.8f, 0.028f, (x, y, a, _) => b.G('|', x, y, 0.075f, Sh(Brass, 0.1f), Orient('|', a), Anim.Sheen));
        b.Fill(new Ell(0.5f, 0.82f, 0.16f, 0.05f), 0.026f, Brushed(b, Brass, 0, "=", 0.065f));
        b.Shadow(0.5f, 0.88f, 0.24f);
    }

    private static void Rug(B b)
    {
        // a rug in perspective: origin, along (A), across (B); a diamond lattice inside a border, fringes at the ends
        var o = V(0.06f, 0.6f);
        var ax = V(0.66f, -0.18f);
        var bx = V(0.24f, 0.26f);
        float det = ax.X * bx.Y - ax.Y * bx.X;
        foreach (int end in new[] { 0, 1 })
            for (int k = 0; k <= 8; k++)
            {
                var p = o + ax * end + bx * (k / 8f);
                var dir = end == 0 ? -ax.Normalized() : ax.Normalized();
                Strand(b, t => p + dir * (0.045f * t), Cream, "|", 0.05f, 0.006f, 0.02f);
            }
        b.C.ToHsv(out float h0, out _, out _);
        var gold = Color.FromHsv((h0 + 0.12f) % 1, 0.6f, 0.9f);
        b.Fill(new Poly(0, [o.X, o.Y, (o + ax).X, (o + ax).Y, (o + ax + bx).X, (o + ax + bx).Y, (o + bx).X, (o + bx).Y]), 0.026f, (x, y, l) =>
        {
            float px = x - o.X, py = y - o.Y;
            float u = (px * bx.Y - py * bx.X) / det, v = (ax.X * py - ax.Y * px) / det;
            float light = 0.15f - v * 0.3f;
            if (u < 0.08f || u > 0.92f || v < 0.14f || v > 0.86f) { b.G('=', x, y, 0.055f, Sh(b.C, light - 0.35f), MathF.Atan2(ax.Y, ax.X)); return; }
            float dd = MathF.Abs(Frac(u * 4) - 0.5f) + MathF.Abs(Frac(v * 2) - 0.5f) * 0.9f;
            if (dd < 0.16f) b.G('♦', x, y, 0.06f, Sh(gold, light));
            else if (dd < 0.3f) b.G('x', x, y, 0.055f, Sh(Cream, light - 0.1f));
            else b.G(b.Pick("+·"), x, y, 0.055f, Sh(b.C, light));
        }, 0.15f);
        b.Shadow(0.5f, 0.9f, 0.4f);
    }

    private static void Tapestry(B b)
    {
        b.C.ToHsv(out float h0, out _, out _);
        var gold = GoldLit;
        b.Line(0.08f, 0.12f, 0.92f, 0.12f, 0.03f, (x, y, a, _) => b.G('=', x, y, 0.08f, Sh(Wood, 0.2f), a));
        b.G('o', 0.07f, 0.12f, 0.09f, Gold);
        b.G('o', 0.93f, 0.12f, 0.09f, Gold);
        for (int i = 0; i < 8; i++)
        {
            float x = 0.19f + i * 0.088f;
            Strand(b, t => V(x, 0.8f + t * 0.08f), gold, "|", 0.05f, 0.008f, 0.02f);
        }
        var medal = new Ell(0.5f, 0.44f, 0.14f, 0.16f);
        b.Fill(new Fn(0.16f, 0.14f, 0.84f, 0.82f, (x, y) => x > 0.16f && x < 0.84f && y > 0.14f && y < 0.8f + 0.02f * MathF.Sin(x * 40), (x, y) => 0.1f - (y - 0.14f) * 0.4f), 0.03f, (x, y, l) =>
        {
            float sway = (y - 0.14f) / 0.66f;
            char g; Color col;
            if (x < 0.21f || x > 0.79f || y < 0.19f || y > 0.75f) { g = ((int)(y / 0.03f) & 1) == 0 ? '♦' : '·'; col = gold; }
            else if (medal.In(x, y)) { float dd = MathF.Abs(x - 0.5f) / 0.14f + MathF.Abs(y - 0.44f) / 0.16f; g = dd < 0.5f ? '*' : dd < 0.9f ? '♦' : '·'; col = dd < 0.5f ? gold : Cream; }
            else { g = '≈'; col = b.C; }
            b.G(g, x, y, 0.06f, Sh(col, l + b.R(-0.06f, 0.06f)), 0, Anim.Sway, 0.4f, 1.1f, sway, 0.01f);
        }, 0.1f);
        b.Shadow(0.5f, 0.94f, 0.38f);
    }

    private static void InkAndQuill(B b)
    {
        // the quill: a shaft, barbs that sway like hair
        var shaft = Bez(V(0.46f, 0.5f), V(0.56f, 0.28f), V(0.84f, 0.06f));
        b.Along(shaft, 0.024f, (x, y, a, t) =>
        {
            if (t > 0.2f)
            {
                float len = 0.05f * MathF.Sin(MathF.PI * MathF.Min(1, (t - 0.2f) / 0.8f * 0.95f + 0.05f));
                foreach (int s in new[] { -1, 1 })
                {
                    var side = V(-MathF.Sin(a), MathF.Cos(a)) * s;
                    var back = V(-MathF.Cos(a), -MathF.Sin(a));
                    var p = V(x, y) + side * len * 0.6f + back * len * 0.3f;
                    float ang = MathF.Atan2((side * 0.8f + back * 0.6f).Y, (side * 0.8f + back * 0.6f).X);
                    b.G('/', p.X, p.Y, 0.055f + len * 0.5f, Sh(White, s < 0 ? 0f : -0.35f), Orient('/', ang), Anim.Sway, t * 3, 1.6f, t, 0.012f);
                }
            }
            b.G('|', x, y, 0.055f, Sh(Cream, 0.2f), Orient('|', a), Anim.Sway, t * 3, 1.6f, t * 0.6f, 0.012f);
        });
        // the well: ink at its mouth, dark glass
        b.Fill(new Ell(0.4f, 0.5f, 0.08f, 0.025f, 0.2f), 0.02f, Glyphs(b, "≈", b.C.Lightened(0.2f), 0.05f, 0));
        b.Arc(0.4f, 0.68f, 0.2f, 0.15f, 3.6f, 4.3f, 0.028f, (x, y, a, _) => b.G('(', x, y, 0.07f, Colors.White with { A = 0.55f }, a + MathF.PI / 2));
        b.Fill(new Cyl(0.5f, 0.58f, 0.4f, 0.08f, true), 0.026f, Glyphs(b, "|#", Ink, 0.06f, 0.05f));
        b.Fill(new Fn(0.18f, 0.56f, 0.62f, 0.84f, (x, y) => y > 0.56f && Sq((x - 0.4f) / 0.22f) + Sq((y - 0.7f) / 0.15f) <= 1, (x, y) => Sphere((x - 0.4f) / 0.22f, (y - 0.7f) / 0.15f)), 0.03f,
            (x, y, l) => b.G(b.Pick("#%@"), x, y, 0.07f, Sh(Ink.Lerp(b.C, 0.5f), l * 0.7f)));
        foreach (var (x, y) in new[] { (0.72f, 0.84f), (0.78f, 0.86f), (0.68f, 0.88f) }) b.G('.', x, y, 0.07f, Ink);
        b.Shadow(0.42f, 0.86f, 0.3f);
    }

    private static void Books(B b)
    {
        b.C.ToHsv(out float h0, out float s0, out float v0);
        Book(b, 0.24f, 0.36f, 0.46f, 0.1f, 0.24f, Color.FromHsv((h0 + 0.55f) % 1, s0, v0), true);
        Book(b, 0.14f, 0.5f, 0.56f, 0.12f, 0.3f, b.C);
        Book(b, 0.1f, 0.66f, 0.62f, 0.13f, 0.32f, Color.FromHsv((h0 + 0.3f) % 1, s0 * 0.8f, v0 * 0.85f));
        b.Shadow(0.5f, 0.84f, 0.44f);
    }

    private static void Tomes(B b)
    {
        b.C.ToHsv(out float h0, out float s0, out float v0);
        for (int i = 0; i < 3; i++)
            Strand(b, t => V(0.3f + i * 0.14f, 0.24f + i * 0.0f + t * 0.14f), Red, "|", 0.05f, 0.008f, 0.02f);
        Book(b, 0.2f, 0.26f, 0.5f, 0.1f, 0.24f, Color.FromHsv((h0 + 0.08f) % 1, s0, v0 * 0.8f), true);
        Book(b, 0.14f, 0.38f, 0.58f, 0.13f, 0.28f, b.C);
        Book(b, 0.1f, 0.53f, 0.64f, 0.14f, 0.3f, Color.FromHsv((h0 + 0.5f) % 1, s0 * 0.7f, v0 * 0.7f));
        Book(b, 0.06f, 0.69f, 0.7f, 0.14f, 0.32f, Color.FromHsv(h0, s0, v0 * 0.55f));
        b.Shadow(0.5f, 0.86f, 0.46f);
    }

    private static void Treatise(B b)
    {
        Strand(b, t => V(0.52f, 0.76f + t * 0.14f), Red, "|", 0.05f, 0.01f, 0.02f);
        b.G('Θ', 0.32f, 0.36f, 0.09f, Sh(b.C, 0.2f));
        b.Arc(0.68f, 0.4f, 0.07f, 0.05f, 0, MathF.Tau, 0.022f, (x, y, a, _) => b.G('-', x, y, 0.045f, Ink, a));
        b.Line(0.6f, 0.4f, 0.76f, 0.4f, 0.022f, (x, y, a, _) => b.G('-', x, y, 0.045f, Ink, a));
        OpenBook(b, 0.5f, 0.54f, 0.8f, 0.42f, b.C);
        b.Shadow(0.5f, 0.84f, 0.42f);
    }

    private static void Grimoire(B b)
    {
        b.Glow(0.5f, 0.48f, 0.42f, Hex(0xa060ff), true);
        for (int i = 0; i < 6; i++)
            b.G(b.Pick("ΨΩλΣΔξ"), b.R(0.2f, 0.8f), 0.3f, 0.09f, Hex(0xc8a0ff), 0, Anim.Drift | Anim.Twinkle, i / 6f, 0.25f, b.R(-0.06f, 0.06f), -0.26f);
        // chain strap of 8s, the sigil, the cover
        b.Line(0.2f, 0.42f, 0.86f, 0.66f, 0.034f, (x, y, a, t) =>
        {
            bool side = ((int)(t * 22) & 1) == 0;
            b.G(side ? '8' : 'o', x, y, side ? 0.08f : 0.06f, Sh(Iron, 0.3f), a + (side ? MathF.PI / 2 : 0), Anim.Sheen);
        });
        b.G('☼', 0.5f, 0.52f, 0.2f, GoldLit, 0, Anim.Pulse, 0, 2.2f);
        foreach (var (x, y) in new[] { (0.16f, 0.3f), (0.84f, 0.3f), (0.16f, 0.78f), (0.84f, 0.78f) }) b.G('Δ', x, y, 0.07f, Gold, x > 0.5f ? 0.5f : -0.5f);
        b.Fill(new Poly(0.05f, [0.14f, 0.26f, 0.86f, 0.26f, 0.88f, 0.8f, 0.12f, 0.8f], -0.6f, -0.5f), 0.032f, (x, y, l) => b.G(b.Pick("#%&"), x, y, 0.07f, Sh(b.C, l + b.R(-0.15f, 0.1f)), b.R(-0.2f, 0.2f)));
        b.Fill(new Poly(-0.2f, [0.86f, 0.26f, 0.94f, 0.22f, 0.96f, 0.76f, 0.88f, 0.8f]), 0.026f, (x, y, l) => b.G('≡', x, y, 0.06f, Sh(Paper, -0.4f)));
        b.Shadow(0.52f, 0.88f, 0.42f);
    }

    private static void Learning(B b, string id)
    {
        if (id == "magister")
        {
            b.Glow(0.5f, 0.3f, 0.36f, GoldLit, true);
            for (int i = 0; i < 5; i++)
                b.G("ΣΔΘΩπ"[i], 0.3f, 0.1f, 0.1f, Sh(GoldLit, 0.2f), 0, Anim.Orbit, i * MathF.Tau / 5, 0.7f, 0.5f, 0.24f);
            b.Sparkles(4, 0.5f, 0.24f, 0.3f, 0.12f, GoldLit);
        }
        if (id == "scholar")
        {
            // spectacles resting on the page, a quill beside the book
            b.Arc(0.37f, 0.46f, 0.06f, 0.05f, 0, MathF.Tau, 0.02f, (x, y, a, _) => b.G('-', x, y, 0.045f, Brass, a, Anim.Sheen));
            b.Arc(0.53f, 0.46f, 0.06f, 0.05f, 0, MathF.Tau, 0.02f, (x, y, a, _) => b.G('-', x, y, 0.045f, Brass, a, Anim.Sheen));
            b.G('-', 0.45f, 0.45f, 0.06f, Brass);
            Strand(b, Bez(V(0.8f, 0.7f), V(0.84f, 0.4f), V(0.92f, 0.2f)), White, "/", 0.06f, 0.01f, 0.025f);
        }
        if (id == "literate")
        {
            string[] rows = ["Aa", "Bb", "Cc"];
            for (int r = 0; r < 3; r++)
            for (int k = 0; k < 2; k++)
            {
                b.G(rows[r][k], 0.22f + k * 0.08f, 0.47f + r * 0.1f, 0.1f, Color.FromHsv((r * 0.3f + k * 0.1f) % 1, 0.7f, 0.55f));
                b.G(rows[r][k], 0.6f + k * 0.08f, 0.47f + r * 0.1f, 0.1f, Color.FromHsv((r * 0.3f + k * 0.1f + 0.5f) % 1, 0.7f, 0.55f));
            }
        }
        OpenBook(b, 0.5f, 0.6f, 0.78f, 0.38f, b.C, text: id != "literate");
        b.Shadow(0.5f, 0.9f, 0.42f);
    }

    private static void Tinctures(B b)
    {
        Flask(b, 0.3f, 0.66f, 0.11f, 0.14f, 0.12f, b.C, 0.35f, 4);
        Flask(b, 0.7f, 0.68f, 0.1f, 0.12f, 0.1f, b.C.Lerp(Hex(0xc0e070), 0.3f), 0.5f, 3);
        Flask(b, 0.5f, 0.5f, 0.12f, 0.16f, 0.16f, b.C.Darkened(0.15f), 0.3f, 5);
        b.Shadow(0.5f, 0.86f, 0.4f);
    }

    private static void Elixir(B b)
    {
        b.Sparkles(4, 0.46f, 0.5f, 0.3f, 0.3f, Sh(b.C, 0.8f));
        Flask(b, 0.76f, 0.74f, 0.08f, 0.09f, 0.08f, b.C.Lerp(Hex(0xa060ff), 0.4f), 0.4f, 2);
        Flask(b, 0.44f, 0.6f, 0.26f, 0.24f, 0.14f, b.C, 0.38f, 9);
        b.Glow(0.44f, 0.64f, 0.34f, b.C, true);
        b.Shadow(0.48f, 0.88f, 0.38f);
    }

    private static void Quicksilver(B b)
    {
        foreach (var (x, y) in new[] { (0.78f, 0.84f), (0.84f, 0.82f), (0.72f, 0.86f) })
        {
            b.G('°', x - 0.01f, y - 0.012f, 0.04f, Colors.White);
            b.G('o', x, y, 0.07f, Sh(b.C, 0.1f), 0, Anim.Sheen);
        }
        Flask(b, 0.46f, 0.58f, 0.24f, 0.24f, 0.16f, b.C, 0.42f, 3, "O0", beads: true);
        b.Shadow(0.48f, 0.86f, 0.38f);
    }

    private static void GlimmerDust(B b)
    {
        b.Glow(0.52f, 0.68f, 0.34f, b.C, true);
        b.Particles(7, 0.3f, 0.74f, 0.6f, 0, -0.42f, "·*+", Sh(b.C, 0.6f), 0.06f, 0.4f);
        b.Fill(new Fn(0.3f, 0.56f, 0.9f, 0.86f, (x, y) => y > 0.86f - 0.24f * Bell((x - 0.6f) / 0.17f) && y < 0.86f, (x, y) => (0.6f - x) * 2 + 0.1f), 0.026f, (x, y, l) =>
        {
            if (b.R() < 0.25f) b.G(b.Pick("*+"), x, y, 0.07f, Sh(b.C, 0.7f), 0, Anim.Twinkle, b.R(0, 6), b.R(2, 4));
            else b.G(b.Pick("·.:"), x, y, 0.055f, Sh(b.C, l * 0.7f));
        });
        // the pouch, tipped over
        int from = b.M.Count;
        b.G('%', 0.24f, 0.34f, 0.08f, Sh(Leather, 0.2f));
        b.Fill(new Ell(0.28f, 0.58f, 0.16f, 0.2f), 0.032f, Weave(b, Hex(0x8a6a9a), 0.032f, "x+", 0.065f));
        Turn(b, from, 0.28f, 0.6f, -0.7f);
        b.Shadow(0.5f, 0.88f, 0.4f);
    }

    private static void Resonant(B b)
    {
        b.Glow(0.5f, 0.46f, 0.4f, b.C, true);
        // rings of sound leaving it on both sides
        for (int i = 0; i < 3; i++)
        {
            b.G(')', 0.62f, 0.44f, 0.12f, Sh(b.C, 0.5f), 0, Anim.Drift, i / 3f, 0.6f, 0.28f, 0);
            b.G('(', 0.38f, 0.44f, 0.12f, Sh(b.C, 0.5f), 0, Anim.Drift, i / 3f, 0.6f, -0.28f, 0);
        }
        Crystal(b, 0.5f, 0.76f, 0.62f, 0.12f, -MathF.PI / 2, b.C);
        Crystal(b, 0.36f, 0.76f, 0.28f, 0.06f, -MathF.PI / 2 - 0.5f, b.C, false);
        Crystal(b, 0.64f, 0.76f, 0.3f, 0.06f, -MathF.PI / 2 + 0.5f, b.C, false);
        Box3(b, 0.28f, 0.76f, 0.38f, 0.08f, 0.14f, Brushed(b, Brass, 0, "="), Brushed(b, Brass, 0, "#="), Brushed(b, Brass.Darkened(0.4f), 0, "#"), 0.026f);
        b.Shadow(0.5f, 0.88f, 0.34f);
    }

    private static void Runestones(B b)
    {
        var glow = Hex(0x70e0ff);
        foreach (var (cx, cy, rx, ry) in new[] { (0.3f, 0.7f, 0.17f, 0.12f), (0.68f, 0.68f, 0.16f, 0.13f), (0.5f, 0.42f, 0.18f, 0.16f) })
        {
            // a rune of strokes cut in the face, glowing
            var strokes = new[] { (0f, -0.6f, 0f, 0.6f), (0f, -0.1f, -0.45f, -0.5f), (0f, -0.1f, 0.45f, -0.5f), (0f, 0.25f, 0.4f, 0.55f) };
            int n = 3 + (int)(b.R() * 2);
            for (int k = 0; k < n; k++)
            {
                var (x0, y0, x1, y1) = strokes[k % strokes.Length];
                b.Line(cx + x0 * rx * 0.7f, cy + y0 * ry * 0.7f, cx + x1 * rx * 0.7f, cy + y1 * ry * 0.7f, 0.022f, (x, y, a, _) => b.G('|', x, y, 0.06f, glow, Orient('|', a), Anim.Pulse, cx * 7, 2.4f));
            }
            b.Glow(cx, cy, rx * 0.9f, glow, true);
            b.Fill(new Ell(cx, cy, rx, ry), 0.03f, Rocky(b, b.C, 0.07f));
        }
        b.Shadow(0.5f, 0.86f, 0.38f);
    }

    private static void Astrolabe(B b)
    {
        // a telescope behind, the astrolabe's rings in front, its pointer turning
        b.Line(0.2f, 0.36f, 0.5f, 0.5f, 0.028f, (x, y, a, _) => b.G('-', x, y, 0.06f, GoldLit, a, Anim.Spin, 0, 0.5f, 0.5f, 0.5f));
        b.G('o', 0.5f, 0.5f, 0.08f, GoldLit);
        b.Arc(0.5f, 0.5f, 0.3f, 0.3f, 0, MathF.Tau, 0.03f, (x, y, a, _) => b.G('\'', x, y, 0.06f, Sh(b.C, 0.4f), a + MathF.PI / 2));
        b.Arc(0.5f, 0.5f, 0.36f, 0.36f, 0, MathF.Tau, 0.028f, (x, y, a, _) => b.G('0', x, y, 0.075f, Sh(b.C, Sphere((x - 0.5f) / 0.36f, (y - 0.5f) / 0.36f) * 0.8f), a + MathF.PI / 2, Anim.Sheen));
        b.Arc(0.5f, 0.5f, 0.2f, 0.08f, 0, MathF.Tau, 0.028f, (x, y, a, _) => b.G('-', x, y, 0.06f, Sh(b.C, 0f), a));
        b.Arc(0.5f, 0.5f, 0.08f, 0.2f, 0, MathF.Tau, 0.028f, (x, y, a, _) => b.G('-', x, y, 0.06f, Sh(b.C, -0.2f), a));
        b.Fill(new Ell(0.5f, 0.5f, 0.34f, 0.34f, -0.4f), 0.05f, Sparse(b, "·", b.C, 0.3f, 0.05f, 0.5f));
        b.Fill(new Cyl(0.56f, 0.94f, 0.22f, 0.05f), 0.03f, Brushed(b, Brass, 0, "=-"));
        b.Shadow(0.5f, 0.92f, 0.34f);
    }

    private static void AetherCell(B b)
    {
        b.Glow(0.5f, 0.5f, 0.38f, b.C, true);
        b.Along(t =>
        {
            float[] xs = [0.5f, 0.42f, 0.57f, 0.44f, 0.56f, 0.5f];
            float s = t * (xs.Length - 1);
            int i = Math.Min(xs.Length - 2, (int)s);
            float k = s - i;
            return V(xs[i] + (xs[i + 1] - xs[i]) * k, 0.26f + t * 0.5f);
        }, 0.026f, (x, y, a, _) => b.G(b.Pick("/\\z"), x, y, 0.075f, Sh(b.C, 0.6f), Orient('/', a) * 0 + a + 1.07f, Anim.Flicker, b.R(0, 6), 14f));
        b.Particles(4, 0.4f, 0.6f, 0.7f, 0, -0.4f, "·+", Sh(b.C, 0.6f), 0.06f, 0.7f, 0.3f);
        b.G('o', 0.42f, 0.09f, 0.08f, Iron);
        b.G('o', 0.58f, 0.09f, 0.08f, Red);
        foreach (var (y0, y1) in new[] { (0.12f, 0.22f), (0.78f, 0.88f) })
            b.Fill(new Cyl(y0, y1, 0.5f, 0.17f, true), 0.026f, Brushed(b, Iron, 0, "=", 0.065f));
        b.Arc(0.5f, 0.5f, 0.15f, 0.28f, 3.5f, 4.2f, 0.026f, (x, y, a, _) => b.G('|', x, y, 0.07f, Colors.White with { A = 0.7f }, Orient('|', a)));
        b.Fill(new Cyl(0.22f, 0.78f, 0.5f, 0.15f, true), 0.04f, Sparse(b, "·.", Glass, 0.5f, 0.05f, 0.5f));
        foreach (float x in new[] { 0.35f, 0.65f })
            b.Line(x, 0.22f, x, 0.78f, 0.028f, (px, py, a, _) => b.G('|', px, py, 0.065f, Glass with { A = 0.7f }, Orient('|', a)));
        b.Shadow(0.5f, 0.92f, 0.26f);
    }

    private static void Painting(B b)
    {
        // the frame's corners, the frame, then the landscape inside
        foreach (var (x, y) in new[] { (0.14f, 0.16f), (0.86f, 0.16f), (0.14f, 0.8f), (0.86f, 0.8f) }) b.G('§', x, y, 0.09f, GoldLit, 0, Anim.Sheen);
        b.Fill(new Fn(0.1f, 0.12f, 0.9f, 0.84f, (x, y) => !(x > 0.19f && x < 0.81f && y > 0.21f && y < 0.75f), (x, y) => (0.5f - x) * 0.6f + (0.48f - y) * 0.8f), 0.028f,
            Brushed(b, b.C, 0, "#=", 0.065f));
        // sun, snowy peaks, hills, a tree, a lake, the sky
        b.G('O', 0.68f, 0.3f, 0.09f, GoldLit, 0, Anim.Pulse, 0, 1.5f);
        b.G('♣', 0.3f, 0.6f, 0.09f, Hex(0x2f6a2a));
        float Ridge(float x) => 0.5f - 0.14f * MathF.Abs(MathF.Sin(x * 9f + 1f)) - 0.04f * MathF.Sin(x * 23f);
        b.Fill(new Fn(0.19f, 0.21f, 0.81f, 0.75f, (x, y) => true, (x, y) => 0), 0.026f, (x, y, l) =>
        {
            float ridge = Ridge(x);
            if (y > 0.66f) b.G('≈', x, y, 0.055f, Sh(Hex(0x4a80c0), 0.1f + MathF.Sin(x * 50) * 0.2f));
            else if (y > 0.58f + 0.03f * MathF.Sin(x * 12)) b.G(b.Pick("~n\""), x, y, 0.055f, Sh(Hex(0x5a9a40), b.R(-0.2f, 0.2f)));
            else if (y > ridge) b.G(y < ridge + 0.04f ? '^' : 'A', x, y, 0.055f, y < ridge + 0.04f ? White : Sh(Hex(0x8a84a8), (x % 0.1f) * 4 - 0.2f));
            else b.G(b.Pick("-~ "), x, y, 0.05f, Sh(Hex(0x8ac0f0), (y - 0.4f) * 1.4f));
        }, 0.3f);
        b.Shadow(0.5f, 0.88f, 0.4f);
    }

    private static void Bust(B b)
    {
        for (int i = 0; i < 6; i++) b.G('.', b.R(0.14f, 0.86f), b.R(0.86f, 0.9f), 0.05f, Sh(b.C, -0.2f));
        var marble = b.C;
        Tex stone = (x, y, l) => b.G(Ramp(".:o%&8@", l + b.R(-0.25f, 0.25f)), x, y, 0.065f, Sh(marble, l * 0.8f + b.R(-0.05f, 0.05f)), b.R(-0.4f, 0.4f));
        b.Fill(new Ell(0.5f, 0.17f, 0.11f, 0.06f), 0.024f, Glyphs(b, "@S", marble, 0.06f, 1f, 0.2f));
        b.Fill(new Ell(0.5f, 0.28f, 0.12f, 0.15f), 0.026f, stone);
        b.Fill(new Cyl(0.38f, 0.48f, 0.5f, 0.06f, true), 0.026f, stone);
        b.Fill(new Fn(0.22f, 0.44f, 0.78f, 0.64f, (x, y) => y < 0.64f && Sq((x - 0.5f) / 0.28f) + Sq((y - 0.62f) / 0.18f) <= 1, (x, y) => Sphere((x - 0.5f) / 0.28f, (y - 0.6f) / 0.18f)), 0.028f, stone);
        Box3(b, 0.3f, 0.66f, 0.36f, 0.2f, 0.14f, Glyphs(b, "=#", Rock.Lightened(0.3f), 0.06f, 0.05f), Glyphs(b, "#=|", Rock.Lightened(0.1f), 0.065f, 0.05f), Glyphs(b, "#", Rock.Darkened(0.2f), 0.06f, 0.05f), 0.028f);
        b.Shadow(0.52f, 0.9f, 0.3f);
    }

    private static void CutGem(B b, bool diamond)
    {
        float cx = 0.5f, gy = 0.44f, rx = 0.38f, ry = 0.12f, ty = gy - 0.1f, trx = 0.19f, tryy = 0.06f, culet = 0.86f;
        var c = b.C;
        b.Glow(cx, 0.5f, 0.36f, c, true);
        for (int i = 0; i < 6; i++)
        {
            var sc = diamond ? Color.FromHsv(i / 6f, 0.5f, 1f) : Colors.White;
            float a = b.R(0, MathF.Tau);
            b.G(b.Pick("*+"), cx + MathF.Cos(a) * b.R(0.1f, 0.36f), 0.5f + MathF.Sin(a) * b.R(0.05f, 0.3f), 0.1f, sc, 0, Anim.Twinkle, b.R(0, 6), b.R(1.8f, 3.2f));
        }
        const int n = 8;
        Vector2 G(int i) { float a = i * MathF.Tau / n + MathF.PI / n; return V(cx + MathF.Cos(a) * rx, gy + MathF.Sin(a) * ry); }
        Vector2 T(int i) { float a = i * MathF.Tau / n + MathF.PI / n; return V(cx + MathF.Cos(a) * trx, ty + MathF.Sin(a) * tryy); }
        // table
        var table = new float[n * 2];
        for (int i = 0; i < n; i++) { table[i * 2] = T(i).X; table[i * 2 + 1] = T(i).Y; }
        b.Fill(new Poly(0.65f, table, -0.5f, -0.3f), 0.026f, (x, y, l) => b.G(b.Pick("#=:"), x, y, 0.06f, Sh(c, l), 0, Anim.Sheen));
        // crown facets, front first
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < n; i++)
            {
                float mid = (i + 0.5f) * MathF.Tau / n + MathF.PI / n;
                bool front = MathF.Sin(mid) > 0;
                if (front != (pass == 0)) continue;
                var (a0, a1, b0, b1) = (G(i), G(i + 1), T(i + 1), T(i));
                float light = MathF.Cos(mid - 3.9f) * 0.7f + (i % 2 == 0 ? 0.15f : -0.15f);
                char g = MathF.Cos(mid) > 0 ? '\\' : '/';
                b.Fill(new Poly(light, [a0.X, a0.Y, a1.X, a1.Y, b0.X, b0.Y, b1.X, b1.Y]), 0.024f, (x, y, l) => b.G(g, x, y, 0.06f, Sh(c, l + b.R(-0.08f, 0.08f)), 0, Anim.Sheen));
            }
        // pavilion: the front half, down to the culet
        for (int i = 0; i < n; i++)
        {
            float mid = (i + 0.5f) * MathF.Tau / n + MathF.PI / n;
            if (MathF.Sin(mid) < -0.2f) continue;
            var (a0, a1) = (G(i), G(i + 1));
            float light = -0.2f + MathF.Cos(mid) * -0.45f + (i % 2 == 0 ? 0.2f : -0.1f);
            b.Fill(new Poly(light, [a0.X, a0.Y, a1.X, a1.Y, cx, culet]), 0.024f, (x, y, l) => b.G(b.Pick("|/\\"), x, y, 0.06f, Sh(c, l + b.R(-0.1f, 0.1f)), MathF.Atan2(culet - y, cx - x) + MathF.PI / 2, Anim.Sheen));
        }
        b.Shadow(0.5f, 0.92f, 0.24f);
    }

    private static void Necklace(B b)
    {
        b.Sparkles(4, 0.5f, 0.5f, 0.34f, 0.3f, Colors.White);
        // the pendant: a jewel in a gold setting
        b.G('♦', 0.5f, 0.76f, 0.16f, Red, 0, Anim.Sheen);
        b.Arc(0.5f, 0.76f, 0.07f, 0.08f, 0, MathF.Tau, 0.024f, (x, y, a, _) => b.G('o', x, y, 0.045f, Gold));
        // the chain: 8s strung together, each link turned across the last
        b.Along(t => V(0.14f + 0.72f * t, 0.16f + 0.5f * MathF.Sin(MathF.PI * t)), 0.032f, (x, y, a, t) =>
        {
            bool flat = ((int)(t * 40) & 1) == 0;
            b.G(flat ? '8' : '0', x, y, flat ? 0.075f : 0.06f, Sh(b.C, 0.4f - y * 0.6f), a + (flat ? MathF.PI / 2 : 0), Anim.Sheen);
        });
        // a ring beside it
        b.G('♦', 0.82f, 0.74f, 0.07f, Hex(0x4080ff), 0, Anim.Twinkle, 1, 2f);
        b.Arc(0.82f, 0.82f, 0.08f, 0.05f, 0, MathF.Tau, 0.024f, (x, y, a, _) => b.G('=', x, y, 0.055f, Sh(Gold, (0.82f - y) * 6), a, Anim.Sheen));
        b.Shadow(0.5f, 0.9f, 0.36f);
    }

    private static void Crown(B b)
    {
        b.Sparkles(5, 0.5f, 0.45f, 0.36f, 0.26f, Colors.White);
        // jewels on the band, the band, the points with pearls, the velvet cap
        for (int i = 0; i < 5; i++)
        {
            float a = MathF.PI * (0.15f + i * 0.175f);
            b.G(i % 2 == 0 ? '♦' : 'o', 0.5f - MathF.Cos(a) * 0.29f, 0.66f + MathF.Sin(a) * 0.07f, 0.075f, i % 2 == 0 ? Hex(0x4060e0) : Red, 0, Anim.Sheen);
        }
        b.Fill(new Fn(0.18f, 0.5f, 0.82f, 0.84f, (x, y) =>
        {
            float e = Sq((x - 0.5f) / 0.32f);
            if (e > 1) return false;
            float yc = 0.58f + MathF.Sqrt(1 - e) * 0.08f;
            return y > yc - 0.04f && y < yc + 0.1f;
        }, (x, y) => (0.5f - x) * 1.6f + 0.1f), 0.026f, Brushed(b, b.C, 0, "=", 0.065f));
        for (int i = 0; i < 5; i++)
        {
            float x = 0.22f + i * 0.14f, top = 0.24f + MathF.Abs(i - 2) * 0.05f, baseY = 0.58f + MathF.Abs(i - 2) * 0.02f;
            b.G('o', x, top - 0.03f, 0.08f, White, 0, Anim.Sheen);
            b.Fill(new Poly(0.3f - i * 0.15f, [x - 0.055f, baseY, x, top, x + 0.055f, baseY]), 0.024f, Brushed(b, b.C, 0, "^|", 0.06f));
        }
        b.Fill(new Ell(0.5f, 0.5f, 0.27f, 0.17f), 0.03f, Glyphs(b, "≈", Hex(0xa01830), 0.065f, 0.05f));
        b.Shadow(0.5f, 0.88f, 0.38f);
    }

    private static void StainedGlass(B b)
    {
        bool In(float x, float y) => (y > 0.34f && y < 0.86f && MathF.Abs(x - 0.5f) < 0.3f) || (y <= 0.34f && Sq((x - 0.5f) / 0.3f) + Sq((y - 0.34f) / 0.26f) <= 1);
        b.Glow(0.5f, 0.5f, 0.45f, Hex(0x80a0ff), true);
        // light falling from it
        for (int i = 0; i < 3; i++)
            b.Line(0.36f + i * 0.14f, 0.88f, 0.48f + i * 0.14f, 0.98f, 0.03f, (x, y, a, _) => b.G('\\', x, y, 0.06f, GoldLit with { A = 0.35f }, Orient('\\', a), Anim.Pulse, i, 1.5f));
        // lead: the mullion, transoms, a rose at the top, the stone frame
        b.Line(0.5f, 0.2f, 0.5f, 0.86f, 0.026f, (x, y, a, _) => b.G('|', x, y, 0.06f, Hex(0x303038), Orient('|', a)));
        foreach (float y in new[] { 0.46f, 0.66f })
            b.Line(0.2f, y, 0.8f, y, 0.026f, (x, yy, a, _) => b.G('-', x, yy, 0.06f, Hex(0x303038), a));
        b.Arc(0.5f, 0.28f, 0.08f, 0.08f, 0, MathF.Tau, 0.024f, (x, y, a, _) => b.G('o', x, y, 0.05f, Hex(0x303038)));
        b.Fill(new Fn(0.14f, 0.04f, 0.86f, 0.92f, (x, y) => !In(x, y) && (In(x - 0.05f, y) || In(x + 0.05f, y) || In(x, y + 0.05f) || In(x, y - 0.05f)), (x, y) => (0.5f - x) * 1.2f), 0.026f,
            Rocky(b, Rock.Lightened(0.2f), 0.06f));
        Color[] panes = [Hex(0x3060d0), Hex(0xd03040), Hex(0xe8b030), Hex(0x30a060), Hex(0x8040c0)];
        b.Fill(new Fn(0.2f, 0.08f, 0.8f, 0.86f, In, (x, y) => 0.2f), 0.024f, (x, y, l) =>
        {
            int cell = (int)((x - 0.2f) / 0.1f) * 7 + (int)((y - 0.08f) / 0.1f);
            if (Sq(x - 0.5f) + Sq(y - 0.28f) < 0.005f) cell = 99;
            var col = cell == 99 ? GoldLit : panes[(cell * 7 + 3) % panes.Length];
            b.G(b.Pick(":·*"), x, y, 0.06f, Sh(col, 0.2f + b.R(-0.2f, 0.2f)), 0, b.R() < 0.06f ? Anim.Twinkle : Anim.None, b.R(0, 6), 2f);
        }, 0.2f);
    }

    private static void Spear(B b)
    {
        int from = b.M.Count;
        // tassel of hairs under the head
        for (int i = 0; i < 5; i++)
        {
            float x = 0.49f + i * 0.005f;
            Strand(b, t => V(x - 0.02f + i * 0.01f + t * (i - 2) * 0.03f, 0.3f + t * 0.14f), Red, "|", 0.05f, 0.012f, 0.02f);
        }
        b.G('=', 0.5f, 0.29f, 0.07f, Leather);
        b.Fill(new Poly(0, [0.5f, 0.02f, 0.545f, 0.14f, 0.52f, 0.27f, 0.48f, 0.27f, 0.455f, 0.14f], -1.2f, 0), 0.022f, (x, y, l) => b.G('|', x, y, 0.06f, Sh(Iron, l), 0, Anim.Sheen));
        b.Line(0.5f, 0.3f, 0.5f, 0.96f, 0.028f, (x, y, a, _) => b.G('|', x, y, 0.07f, Sh(b.C, b.R(-0.15f, 0.15f)), Orient('|', a)));
        Turn(b, from, 0.5f, 0.5f, 0.62f);
        b.Shadow(0.5f, 0.92f, 0.32f);
    }

    private static void Bow(B b)
    {
        // the arrow nocked across it, the string, the stave
        b.G('>', 0.88f, 0.5f, 0.1f, Iron, 0, Anim.Sheen);
        b.Line(0.16f, 0.5f, 0.84f, 0.5f, 0.03f, (x, y, a, t) => b.G(t < 0.12f ? '<' : '-', x, y, t < 0.12f ? 0.08f : 0.065f, t < 0.12f ? Red : Sh(Wood, 0.3f), a));
        b.Line(0.34f, 0.08f, 0.34f, 0.92f, 0.028f, (x, y, a, _) => b.G('|', x, y, 0.05f, Cream with { A = 0.85f }, Orient('|', a)));
        b.Along(Bez(V(0.34f, 0.06f), V(0.02f, 0.3f), V(0.02f, 0.7f), V(0.34f, 0.94f)), 0.026f, (x, y, a, t) =>
            b.G(MathF.Abs(t - 0.5f) < 0.06f ? 'x' : '|', x, y, 0.08f, MathF.Abs(t - 0.5f) < 0.06f ? Leather : Sh(b.C, 0.3f - MathF.Abs(t - 0.5f)), Orient('|', a)));
        b.Shadow(0.5f, 0.94f, 0.3f);
    }

    private static void Axe(B b)
    {
        int from = b.M.Count;
        b.G('^', 0.5f, 0.06f, 0.08f, Iron, 0, Anim.Sheen);
        foreach (int s in new[] { -1, 1 })
        {
            b.Arc(0.5f + s * 0.08f, 0.24f, 0.24f, 0.2f, s < 0 ? 2.2f : -0.95f, s < 0 ? 4.1f : 0.95f, 0.024f,
                (x, y, a, _) => b.G('|', x, y, 0.065f, Sh(Iron, 0.7f), Orient('|', a), Anim.Sheen));
            b.Fill(new Poly(0, [0.5f, 0.14f, 0.5f + s * 0.22f, 0.04f, 0.5f + s * 0.31f, 0.24f, 0.5f + s * 0.22f, 0.44f, 0.5f, 0.32f], -s * 0.8f, -0.4f), 0.025f,
                (x, y, l) => b.G(b.Pick("#%#"), x, y, 0.065f, Sh(b.C, l), 0, Anim.Sheen));
        }
        b.Line(0.5f, 0.1f, 0.5f, 0.96f, 0.028f, (x, y, a, t) => b.G(t > 0.75f ? 'x' : '|', x, y, 0.07f, t > 0.75f ? Leather : Sh(Wood, b.R(-0.1f, 0.15f)), t > 0.75f ? 0 : Orient('|', a)));
        Turn(b, from, 0.5f, 0.5f, 0.5f);
        b.Shadow(0.5f, 0.92f, 0.32f);
    }

    private static void Sword(B b)
    {
        int from = b.M.Count;
        b.G('@', 0.5f, 0.9f, 0.09f, Gold, 0, Anim.Sheen);
        b.Line(0.5f, 0.7f, 0.5f, 0.86f, 0.026f, (x, y, a, _) => b.G('x', x, y, 0.07f, Leather));
        b.G('o', 0.3f, 0.665f, 0.07f, GoldLit);
        b.G('o', 0.7f, 0.665f, 0.07f, GoldLit);
        b.Line(0.32f, 0.665f, 0.68f, 0.665f, 0.026f, (x, y, a, _) => b.G('=', x, y, 0.075f, Sh(Gold, (0.5f - x) * 1.5f), a, Anim.Sheen));
        b.Line(0.5f, 0.1f, 0.5f, 0.62f, 0.026f, (x, y, a, _) => b.G('|', x, y, 0.06f, Sh(b.C, -0.35f), Orient('|', a), Anim.Sheen));
        b.Fill(new Poly(0, [0.5f, 0.02f, 0.545f, 0.1f, 0.545f, 0.64f, 0.455f, 0.64f, 0.455f, 0.1f], -1.1f, -0.2f), 0.022f, (x, y, l) => b.G('|', x, y, 0.06f, Sh(b.C, l + 0.2f), 0, Anim.Sheen));
        Turn(b, from, 0.5f, 0.5f, 0.7f);
        b.Shadow(0.5f, 0.92f, 0.3f);
    }

    private static void Jerkin(B b)
    {
        var shape = new Poly(0, [0.24f, 0.18f, 0.4f, 0.14f, 0.5f, 0.26f, 0.6f, 0.14f, 0.76f, 0.18f, 0.84f, 0.36f, 0.78f, 0.86f, 0.22f, 0.86f, 0.16f, 0.36f], -0.5f, -0.3f);
        b.Line(0.5f, 0.28f, 0.5f, 0.86f, 0.03f, (x, y, a, _) => b.G('|', x, y, 0.065f, Sh(Leather, 0.1f), Orient('|', a)));
        for (int i = 0; i < 5; i++) b.G('-', 0.5f, 0.34f + i * 0.1f, 0.08f, Sh(Leather, 0.3f));
        b.Fill(shape, 0.028f, (x, y, l) =>
        {
            float u = (x + y) / 0.11f, v = (x - y) / 0.11f;
            float fu = Frac(u), fv = Frac(v);
            if (fu < 0.14f || fv < 0.14f) { b.G('·', x, y, 0.05f, Sh(b.C, -0.6f)); return; }
            float puff = (0.5f - MathF.Abs(fu - 0.5f)) + (0.5f - MathF.Abs(fv - 0.5f)) - 0.5f - (fu - 0.5f) * 0.4f;
            b.G(Ramp("~oO@", puff * 2), x, y, 0.065f, Sh(b.C, l * 0.5f + puff * 0.8f - 0.1f));
        }, 0.15f);
        b.Shadow(0.5f, 0.9f, 0.36f);
    }

    private static void Cuirass(B b)
    {
        // rivets, the plates in bands, pauldrons, a mail skirt of 8s
        foreach (var (x, y) in new[] { (0.3f, 0.26f), (0.7f, 0.26f), (0.3f, 0.6f), (0.7f, 0.6f) }) b.G('o', x, y, 0.06f, GoldLit);
        b.Arc(0.5f, 0.2f, 0.1f, 0.06f, 0, MathF.PI, 0.024f, (x, y, a, _) => b.G('=', x, y, 0.06f, Sh(b.C, -0.5f), a));
        foreach (int s in new[] { -1, 1 })
            for (int k = 0; k < 3; k++)
                b.Arc(0.5f + s * 0.27f, 0.24f + k * 0.045f, 0.13f, 0.08f, MathF.PI + 0.2f, MathF.Tau - 0.2f, 0.024f,
                    (x, y, a, _) => b.G('=', x, y, 0.065f, Sh(b.C, 0.4f - k * 0.25f - s * 0.2f), a, Anim.Sheen));
        b.Fill(new Poly(0, [0.28f, 0.2f, 0.72f, 0.2f, 0.78f, 0.32f, 0.72f, 0.66f, 0.28f, 0.66f, 0.22f, 0.32f]), 0.026f, (x, y, l) =>
        {
            float nx = (x - 0.5f) / 0.28f;
            bool seam = Frac((y - 0.2f) / 0.09f) < 0.16f && y > 0.38f;
            b.G(seam ? '-' : b.Pick("=)="), x, y, 0.065f, Sh(b.C, Sphere(nx, (y - 0.38f) * 1.6f) + (seam ? -0.5f : 0)), seam ? 0 : nx * 0.25f, Anim.Sheen);
        });
        for (int r = 0; r < 5; r++)
            for (int k = 0; k < 9; k++)
            {
                float x = 0.27f + k * 0.058f + (r % 2) * 0.029f, y = 0.69f + r * 0.042f;
                if (x > 0.75f) continue;
                b.G('8', x, y, 0.065f, Sh(Iron, 0.25f - r * 0.12f - (x - 0.5f) * 0.6f), MathF.PI / 2 + (k % 2 == 0 ? 0.25f : -0.25f), Anim.Sheen);
            }
        b.Shadow(0.5f, 0.92f, 0.34f);
    }

    private static void RoundShield(B b)
    {
        b.Fill(new Ell(0.5f, 0.5f, 0.09f, 0.09f), 0.022f, (x, y, l) => b.G(b.Pick("@0"), x, y, 0.065f, Sh(Iron, l), 0, Anim.Sheen));
        for (int i = 0; i < 10; i++)
        {
            float a = i * MathF.Tau / 10;
            b.G('o', 0.5f + MathF.Cos(a) * 0.34f, 0.5f + MathF.Sin(a) * 0.36f, 0.05f, IronDark.Lightened(0.4f));
        }
        b.Arc(0.5f, 0.5f, 0.38f, 0.4f, 0, MathF.Tau, 0.026f, (x, y, a, _) => b.G('=', x, y, 0.07f, Sh(Iron, Sphere((x - 0.5f) / 0.38f, (y - 0.5f) / 0.4f) * 0.8f), a, Anim.Sheen));
        b.Fill(new Ell(0.5f, 0.5f, 0.36f, 0.38f), 0.028f, (x, y, l) =>
        {
            bool seam = Frac((x - 0.14f) / 0.12f) < 0.14f;
            b.G('|', x, y, 0.07f, Sh(b.C, l * 0.7f + (seam ? -0.45f : b.R(-0.1f, 0.1f))));
        });
        b.Shadow(0.5f, 0.92f, 0.34f);
    }

    private static void KiteShield(B b)
    {
        float[] pts = [0.18f, 0.12f, 0.82f, 0.12f, 0.82f, 0.42f, 0.5f, 0.9f, 0.18f, 0.42f];
        b.G('▲', 0.5f, 0.4f, 0.22f, GoldLit, 0, Anim.Sheen);
        foreach (var (x, y) in new[] { (0.24f, 0.18f), (0.76f, 0.18f), (0.24f, 0.4f), (0.76f, 0.4f), (0.5f, 0.8f) }) b.G('o', x, y, 0.05f, Sh(Iron, 0.4f));
        b.Along(t =>
        {
            float s = t * 5;
            int i = Math.Min(4, (int)s);
            float k = s - i;
            int j = (i + 1) % 5;
            return V(pts[i * 2] + (pts[j * 2] - pts[i * 2]) * k, pts[i * 2 + 1] + (pts[j * 2 + 1] - pts[i * 2 + 1]) * k);
        }, 0.026f, (x, y, a, _) => b.G('=', x, y, 0.07f, Sh(Iron, (0.5f - x) * 1.2f + (0.4f - y)), a, Anim.Sheen));
        b.Fill(new Poly(0, pts, -1f, -0.8f), 0.028f, (x, y, l) => b.G(b.Pick("#=#"), x, y, 0.065f, Sh(b.C, l + b.R(-0.08f, 0.08f)), 0, Anim.Sheen));
        b.Shadow(0.5f, 0.94f, 0.3f);
    }

    private static void SteamEngine(B b)
    {
        // steam from the stack, the flywheel turning, the rod, fire in the box, the boiler
        b.Particles(6, 0.24f, 0.3f, 0.12f, 0.08f, -0.3f, "oO°", Steam with { A = 0.75f }, 0.1f, 0.5f, 0.5f);
        Gear(b, 0.74f, 0.52f, 0.18f, 0, Iron, 1.6f);
        b.Line(0.62f, 0.56f, 0.74f, 0.52f, 0.026f, (x, y, a, _) => b.G('=', x, y, 0.06f, Sh(Iron, 0.4f), a));
        b.G('*', 0.12f, 0.6f, 0.08f, Fire, 0, Anim.Flicker, 0, 9f);
        b.G('O', 0.12f, 0.6f, 0.12f, IronDark);
        b.Fill(new Cyl(0.08f, 0.42f, 0.27f, 0.045f, true), 0.024f, Brushed(b, IronDark.Lightened(0.15f), 0, "|=", 0.06f));
        foreach (float x in new[] { 0.24f, 0.4f, 0.56f })
            b.Line(x, 0.42f, x, 0.7f, 0.026f, (px, py, a, _) => b.G('o', px, py, 0.045f, Sh(b.C, 0.4f)));
        b.Fill(new Ell(0.12f, 0.56f, 0.06f, 0.15f, 0.2f), 0.024f, Brushed(b, b.C, 0, "#"));
        b.Fill(new Cyl(0.12f, 0.62f, 0.56f, 0.15f), 0.028f, Brushed(b, b.C, 0, "=-="));
        Box3(b, 0.06f, 0.72f, 0.66f, 0.08f, 0.14f, Glyphs(b, "#=", Rock, 0.06f), Glyphs(b, "#", Rock.Darkened(0.1f), 0.06f), Glyphs(b, "#", Rock.Darkened(0.4f), 0.06f), 0.026f);
        b.Shadow(0.46f, 0.88f, 0.44f);
    }

    private static void Bucket(B b)
    {
        // a scoop seen from the side: teeth along its lip, earth heaped in it, the back plate with its hinge
        for (int i = 0; i < 5; i++)
        {
            float t = i / 4f;
            var p = V(0.2f + t * 0.5f, 0.84f - t * 0.04f);
            b.G('V', p.X, p.Y + 0.03f, 0.08f, Sh(Iron, 0.5f - t * 0.3f), 0.1f, Anim.Sheen);
        }
        b.Fill(new Fn(0.2f, 0.18f, 0.82f, 0.42f, (x, y) => y > 0.42f - 0.22f * Bell((x - 0.5f) / 0.2f) && y < 0.42f, (x, y) => (0.5f - x) * 2), 0.022f,
            Powder(b, Hex(0x7a5a3a), 0.06f, ".:o,%"));
        b.G('O', 0.84f, 0.3f, 0.1f, IronDark.Lightened(0.2f));
        b.G('O', 0.84f, 0.48f, 0.1f, IronDark.Lightened(0.2f));
        b.Fill(new Poly(-0.5f, [0.8f, 0.2f, 0.9f, 0.24f, 0.9f, 0.56f, 0.8f, 0.6f]), 0.024f, Brushed(b, Iron, 0, "#|", 0.06f));
        // the scoop: a curved belly from the lip round to the back
        b.Fill(new Fn(0.12f, 0.36f, 0.82f, 0.86f, (x, y) =>
        {
            float u = (x - 0.12f) / 0.7f;
            if (u < 0 || u > 1) return false;
            float top = 0.42f + 0.02f * u, bottom = 0.86f - 0.3f * u * u;
            return y > top && y < bottom;
        }, (x, y) => Sphere((x - 0.5f) / 0.4f, (y - 0.5f) / 0.4f)), 0.026f, (x, y, l) =>
        {
            bool rib = Frac((x - 0.12f) / 0.14f) < 0.12f;
            b.G(rib ? '|' : b.Pick("#%="), x, y, 0.065f, Sh(b.C, l + (rib ? 0.35f : 0)), 0, Anim.Sheen);
        }, 0.3f);
        b.Shadow(0.5f, 0.92f, 0.38f);
    }

    private static void Excavator(B b)
    {
        b.Particles(4, 0.42f, 0.46f, 0.24f, 0.04f, -0.2f, "o°~", Smoke with { A = 0.6f }, 0.08f, 0.45f);
        // the arm and bucket, the cab and its window, the tracks
        b.Line(0.84f, 0.56f, 0.88f, 0.66f, 0.04f, (x, y, a, _) => b.G('v', x, y, 0.07f, Iron));
        b.Fill(new Poly(0, [0.76f, 0.46f, 0.92f, 0.5f, 0.9f, 0.64f, 0.78f, 0.6f], -0.8f, 0), 0.024f, Brushed(b, Iron, 0, "#"));
        b.Along(Bez(V(0.48f, 0.44f), V(0.66f, 0.12f), V(0.82f, 0.46f)), 0.028f, (x, y, a, _) => b.G('=', x, y, 0.085f, Sh(b.C, 0.2f), a));
        b.G('|', 0.44f, 0.32f, 0.08f, IronDark);
        b.Fill(new Poly(0.4f, [0.22f, 0.46f, 0.36f, 0.46f, 0.36f, 0.56f, 0.22f, 0.56f]), 0.03f, Sparse(b, ":·", Glass, 0.8f, 0.06f));
        Box3(b, 0.16f, 0.4f, 0.34f, 0.3f, 0.14f, Brushed(b, b.C, 0, "=#"), Glyphs(b, "#=", b.C, 0.07f, 0), Glyphs(b, "#", b.C.Darkened(0.35f), 0.065f, 0), 0.028f);
        foreach (float x in new[] { 0.18f, 0.32f, 0.46f, 0.6f })
            b.G('O', x, 0.79f, 0.1f, Sh(Iron, 0.2f), 0, Anim.Spin, 0, 3f, x, 0.79f);
        b.Along(t =>
        {
            float a = t * MathF.Tau;
            float x = MathF.Cos(a), y = MathF.Sin(a);
            return V(0.39f + MathF.Sign(x) * MathF.Min(1, MathF.Abs(x) * 3) * 0.29f, 0.79f + y * 0.08f);
        }, 0.03f, (x, y, a, _) => b.G(b.Pick("=o"), x, y, 0.065f, Sh(IronDark, 0.3f - (y - 0.74f) * 3), a));
        b.Shadow(0.5f, 0.92f, 0.44f);
    }

    private static void Wagon(B b)
    {
        b.Particles(5, 0.36f, 0.4f, 0.12f, -0.06f, -0.2f, "oO°", Steam with { A = 0.7f }, 0.09f, 0.5f);
        b.G('*', 0.86f, 0.52f, 0.09f, GoldLit, 0, Anim.Pulse, 0, 3f);
        b.Glow(0.88f, 0.52f, 0.1f, GoldLit);
        foreach (float cx in new[] { 0.3f, 0.68f })
        {
            b.G('o', cx, 0.74f, 0.07f, Brass);
            for (int k = 0; k < 4; k++)
                b.Line(cx, 0.74f, cx + MathF.Cos(k * MathF.PI / 4) * 0.12f, 0.74f + MathF.Sin(k * MathF.PI / 4) * 0.12f, 0.03f,
                    (x, y, a, _) => b.G('-', x, y, 0.06f, Sh(Wood, 0.2f), a, Anim.Spin, 0, 2.6f, cx, 0.74f));
            b.Arc(cx, 0.74f, 0.13f, 0.13f, 0, MathF.Tau, 0.028f, (x, y, a, _) => b.G('o', x, y, 0.06f, Sh(IronDark, 0.4f), a, Anim.Spin, 0, 2.6f, cx, 0.74f));
        }
        b.Fill(new Cyl(0.16f, 0.36f, 0.38f, 0.035f, true), 0.022f, Brushed(b, IronDark.Lightened(0.15f), 0, "|="));
        b.Fill(new Cyl(0.42f, 0.66f, 0.36f, 0.08f), 0.026f, Brushed(b, Brass, 0, "=-"));
        Box3(b, 0.16f, 0.46f, 0.6f, 0.2f, 0.16f, Grain(b, b.C), Brushed(b, b.C, 0, "=#"), Glyphs(b, "#", b.C.Darkened(0.4f), 0.065f, 0), 0.028f);
        b.Shadow(0.5f, 0.9f, 0.44f);
    }

    private static void PowerArmour(B b)
    {
        var cyan = Hex(0x60e0ff);
        b.Glow(0.5f, 0.44f, 0.26f, cyan, true);
        b.Particles(4, 0.24f, 0.3f, 0.26f, -0.05f, -0.18f, "~°", Steam with { A = 0.6f }, 0.07f, 0.6f);
        b.Particles(4, 0.7f, 0.76f, 0.26f, 0.05f, -0.18f, "~°", Steam with { A = 0.6f }, 0.07f, 0.6f);
        b.G('☼', 0.5f, 0.44f, 0.12f, cyan, 0, Anim.Pulse, 0, 2.5f);
        b.Line(0.43f, 0.15f, 0.57f, 0.15f, 0.022f, (x, y, a, _) => b.G('=', x, y, 0.06f, cyan, a, Anim.Pulse, 0, 2.5f));
        Tex plate = (x, y, l) => b.G(b.Pick("#=)"), x, y, 0.065f, Sh(b.C, l + b.R(-0.06f, 0.06f)), 0, Anim.Sheen);
        b.Fill(new Ell(0.5f, 0.15f, 0.1f, 0.09f), 0.024f, plate);
        foreach (int s in new[] { -1, 1 })
        {
            b.Fill(new Ell(0.5f + s * 0.22f, 0.3f, 0.1f, 0.08f), 0.026f, plate);
            b.Fill(new Cyl(0.32f, 0.62f, 0.5f + s * 0.27f, 0.06f, true), 0.026f, plate);
            b.Fill(new Cyl(0.66f, 0.92f, 0.5f + s * 0.1f, 0.07f, true), 0.026f, plate);
        }
        b.Fill(new Poly(0, [0.3f, 0.24f, 0.7f, 0.24f, 0.66f, 0.6f, 0.34f, 0.6f], -1f, -0.6f), 0.026f, plate);
        b.Fill(new Poly(-0.2f, [0.36f, 0.6f, 0.64f, 0.6f, 0.62f, 0.68f, 0.38f, 0.68f]), 0.026f, Glyphs(b, "8", IronDark.Lightened(0.3f), 0.06f, 0.1f));
        b.Shadow(0.5f, 0.95f, 0.3f);
    }

    private static void Farseer(B b)
    {
        b.Glow(0.5f, 0.42f, 0.42f, b.C, true);
        b.Sparkles(4, 0.5f, 0.42f, 0.22f, 0.22f, Colors.White, 0.08f);
        // the highlight, clouds swirling inside, the glass
        b.Arc(0.5f, 0.42f, 0.2f, 0.2f, 3.6f, 4.5f, 0.026f, (x, y, a, _) => b.G('(', x, y, 0.1f, Colors.White with { A = 0.9f }, a + MathF.PI / 2));
        b.Along(t => { float a = t * MathF.Tau * 2.2f, r = 0.02f + 0.2f * t; return V(0.5f + MathF.Cos(a) * r, 0.42f + MathF.Sin(a) * r * 0.8f); }, 0.026f,
            (x, y, a, t) => b.G(b.Pick("~@o~"), x, y, 0.065f, Sh(b.C, 0.5f - t * 0.6f) with { A = 0.85f }, a, Anim.Spin, 0, 0.9f, 0.5f, 0.42f));
        b.Arc(0.5f, 0.42f, 0.28f, 0.28f, 0, MathF.Tau, 0.028f, (x, y, a, _) => b.G('|', x, y, 0.06f, Sh(b.C, Sphere((x - 0.5f) / 0.28f, (y - 0.42f) / 0.28f) * 0.6f) with { A = 0.7f }, Orient('|', a)));
        b.Fill(new Ell(0.5f, 0.42f, 0.27f, 0.27f), 0.04f, Sparse(b, "·", b.C, 0.6f, 0.05f, 0.45f));
        // the stand: three claws, a foot
        foreach (float s in new[] { -1f, 0f, 1f })
            b.Along(Bez(V(0.5f + s * 0.18f, 0.88f), V(0.5f + s * 0.24f, 0.74f), V(0.5f + s * 0.16f, 0.66f)), 0.026f, (x, y, a, _) => b.G('|', x, y, 0.07f, Sh(Brass, -s * 0.4f), Orient('|', a), Anim.Sheen));
        b.Fill(new Ell(0.5f, 0.88f, 0.24f, 0.05f), 0.024f, Brushed(b, Brass, 0, "="));
        b.Shadow(0.5f, 0.93f, 0.3f);
    }

    private static void Orrery(B b)
    {
        b.Glow(0.5f, 0.4f, 0.3f, GoldLit, true);
        var planets = new[] { ('o', 0.14f, 0.05f, 1.6f, Hex(0x80b0e0)), ('O', 0.25f, 0.085f, 1.0f, Hex(0xd06040)), ('@', 0.37f, 0.12f, 0.6f, Hex(0xe0c080)) };
        int i = 0;
        foreach (var (g, rx, ry, sp, col) in planets)
        {
            b.G(g, rx, ry, 0.13f, col.Lightened(0.25f), 0, Anim.Orbit, i * 2.1f, sp, 0.5f, 0.4f);
            b.Arc(0.5f, 0.4f, rx, ry, 0, MathF.Tau, 0.035f, (x, y, a, _) => b.G('·', x, y, 0.05f, Brass with { A = 0.6f }));
            i++;
        }
        b.G('@', 0.5f, 0.4f, 0.13f, GoldLit, 0, Anim.Flicker, 0, 3f);
        b.Line(0.5f, 0.46f, 0.5f, 0.78f, 0.028f, (x, y, a, _) => b.G('|', x, y, 0.07f, Sh(Brass, 0.1f), Orient('|', a), Anim.Sheen));
        Box3(b, 0.36f, 0.78f, 0.26f, 0.08f, 0.12f, Brushed(b, Brass, 0, "="), Brushed(b, Brass, 0, "#="), Brushed(b, Brass.Darkened(0.4f), 0, "#"), 0.026f);
        b.Shadow(0.5f, 0.9f, 0.3f);
    }

    private static void PhilosophersStone(B b)
    {
        b.Glow(0.5f, 0.52f, 0.42f, b.C, true);
        string sigils = "ΔΘ☼Ψ";
        for (int i = 0; i < 4; i++)
            b.G(sigils[i], 0.4f, 0.14f, 0.09f, GoldLit, 0, Anim.Orbit | Anim.Twinkle, i * MathF.PI / 2, 0.8f, 0.5f, 0.52f);
        b.Sparkles(3, 0.5f, 0.5f, 0.2f, 0.2f, Colors.White, 0.08f);
        var seeds = new Vector2[8];
        for (int k = 0; k < seeds.Length; k++) seeds[k] = V(0.5f + b.R(-0.22f, 0.22f), 0.52f + b.R(-0.26f, 0.26f));
        b.Fill(new Ell(0.5f, 0.52f, 0.25f, 0.29f), 0.024f, (x, y, l) =>
        {
            int best = 0;
            float bd = 9, second = 9;
            for (int k = 0; k < seeds.Length; k++)
            {
                float dd = (V(x, y) - seeds[k]).LengthSquared();
                if (dd < bd) { second = bd; bd = dd; best = k; } else if (dd < second) second = dd;
            }
            bool edge = MathF.Sqrt(second) - MathF.Sqrt(bd) < 0.012f;
            float facet = (best % 3 - 1) * 0.3f;
            b.G(edge ? '·' : (best & 1) == 0 ? '/' : '\\', x, y, 0.06f, Sh(b.C, l * 0.7f + facet + (edge ? 0.6f : 0)), 0, Anim.Sheen);
        });
        b.Shadow(0.5f, 0.88f, 0.3f);
    }

    private static void Offerings(B b)
    {
        // incense smoke, two candles, a bowl of fruit, the altar
        b.Particles(5, 0.48f, 0.52f, 0.24f, 0.04f, -0.22f, "~S~", Smoke with { A = 0.55f }, 0.08f, 0.3f, 0.7f);
        foreach (float x in new[] { 0.22f, 0.78f })
        {
            Flame(b, x, 0.36f, 0.09f, 1);
            b.Fill(new Cyl(0.36f, 0.62f, x, 0.035f, true), 0.022f, (px, py, l) => b.G('|', px, py, 0.06f, Sh(Cream, l * 0.6f)));
        }
        foreach (var (x, y, col) in new[] { (0.44f, 0.46f, Red), (0.54f, 0.45f, Hex(0xe0a030)), (0.49f, 0.41f, Hex(0x70b040)), (0.59f, 0.48f, Hex(0x8040a0)) })
            b.G('O', x, y, 0.11f, col);
        b.Fill(new Fn(0.34f, 0.48f, 0.68f, 0.6f, (x, y) => y > 0.48f && Sq((x - 0.51f) / 0.16f) + Sq((y - 0.48f) / 0.11f) <= 1, (x, y) => Sphere((x - 0.51f) / 0.16f, -0.1f)), 0.024f,
            Brushed(b, b.C, 0, "=~", 0.065f));
        Box3(b, 0.14f, 0.62f, 0.62f, 0.22f, 0.16f, Glyphs(b, "#=", Rock.Lightened(0.25f), 0.065f, 0.05f), Glyphs(b, "#%", Rock.Lightened(0.05f), 0.065f, 0.05f), Glyphs(b, "#", Rock.Darkened(0.3f), 0.065f, 0.05f), 0.028f);
        b.Shadow(0.5f, 0.9f, 0.42f);
    }

    private static void Feast(B b)
    {
        b.Particles(5, 0.32f, 0.56f, 0.4f, 0.02f, -0.28f, "~S", Steam with { A = 0.7f }, 0.08f, 0.35f, 0.4f);
        // grapes, fruit, the roast and its bone, the platter, a goblet
        for (int k = 0; k < 7; k++) b.G('o', 0.74f + (k % 3) * 0.03f - (k / 3) * 0.01f, 0.58f + (k / 3) * 0.04f, 0.075f, Sh(Hex(0x7a3a9a), 0.2f - k * 0.05f));
        b.G('O', 0.22f, 0.66f, 0.12f, Red);
        b.G('O', 0.3f, 0.7f, 0.1f, Hex(0x80b040));
        b.G('°', 0.66f, 0.46f, 0.07f, White);
        b.Line(0.6f, 0.5f, 0.66f, 0.46f, 0.02f, (x, y, a, _) => b.G('=', x, y, 0.06f, White, a));
        b.Fill(new Ell(0.46f, 0.56f, 0.2f, 0.13f), 0.026f, (x, y, l) => b.G(Ramp(".:%&@", l + b.R(-0.3f, 0.3f)), x, y, 0.07f, Sh(b.C.Darkened(0.15f), l * 0.9f), b.R(-0.4f, 0.4f)));
        b.Arc(0.48f, 0.7f, 0.38f, 0.1f, 0, MathF.Tau, 0.028f, (x, y, a, _) => b.G('=', x, y, 0.065f, Sh(Iron, (0.7f - y) * 4), a, Anim.Sheen));
        b.Fill(new Ell(0.48f, 0.7f, 0.36f, 0.09f, 0.1f), 0.03f, Brushed(b, Iron, 0, "-", 0.06f));
        b.Fill(new Fn(0.76f, 0.2f, 0.96f, 0.34f, (x, y) => y > 0.22f && Sq((x - 0.86f) / 0.08f) + Sq((y - 0.22f) / 0.1f) <= 1, (x, y) => Sphere((x - 0.86f) / 0.08f, -0.2f)), 0.022f, Brushed(b, Gold, 0, "=#", 0.06f));
        b.Line(0.86f, 0.32f, 0.86f, 0.46f, 0.024f, (x, y, a, _) => b.G('|', x, y, 0.06f, Gold, Orient('|', a)));
        b.Shadow(0.5f, 0.84f, 0.42f);
    }

    private static void Blooms(B b)
    {
        // heads (petals round a heart), leaves on the stems, the stems, a ribbon
        Color[] petals = [Hex(0xf080b0), Hex(0xf8f0f0), Hex(0xf0d040), Hex(0xd04050), Hex(0xa070e0), Hex(0xf0a040)];
        for (int i = 0; i < 6; i++)
        {
            float f = i / 5f;
            var head = V(0.2f + f * 0.6f + b.R(-0.03f, 0.03f), 0.22f + Sq(f - 0.5f) * 0.5f + b.R(-0.04f, 0.04f));
            var col = petals[i];
            float ph = f * 4;
            b.G(i % 2 == 0 ? 'o' : '@', head.X, head.Y, 0.07f, i % 2 == 0 ? Hex(0xe0b030) : Sh(col, -0.3f), 0, Anim.Sway, ph, 1.2f, 1, 0.015f);
            for (int k = 0; k < 6; k++)
            {
                float a = k * MathF.Tau / 6 + i;
                b.G('O', head.X + MathF.Cos(a) * 0.04f, head.Y + MathF.Sin(a) * 0.035f, 0.065f, Sh(col, MathF.Sin(-a) * 0.3f), a, Anim.Sway, ph, 1.2f, 1, 0.015f);
            }
            var path = Bez(V(0.5f, 0.84f), V(0.5f, 0.6f), head);
            for (int k = 0; k < 2; k++)
            {
                float t = 0.45f + k * 0.2f;
                var p = path(t);
                b.G('v', p.X + (k == 0 ? -0.025f : 0.025f), p.Y, 0.07f, Sh(Leaf, 0.2f), (k == 0 ? -0.8f : 0.8f), Anim.Sway, ph, 1.2f, t, 0.015f);
            }
            b.Along(path, 0.03f, (x, y, a, t) => b.G('|', x, y, 0.06f, Sh(Leaf, -0.1f), Orient('|', a), Anim.Sway, ph, 1.2f, t, 0.015f));
        }
        b.G('8', 0.5f, 0.8f, 0.09f, Red, MathF.PI / 2);
        b.G('\\', 0.53f, 0.86f, 0.07f, Red, 0, Anim.Sway, 0, 1.5f, 1, 0.01f);
        b.G('/', 0.47f, 0.86f, 0.07f, Red, 0, Anim.Sway, 1, 1.5f, 1, 0.01f);
        b.Shadow(0.5f, 0.92f, 0.24f);
    }

    private static void Masterwork(B b)
    {
        b.Sparkles(3, 0.5f, 0.48f, 0.4f, 0.4f, GoldLit, 0.08f);
        foreach (var (x, y) in new[] { (0.13f, 0.12f), (0.87f, 0.12f), (0.13f, 0.86f), (0.87f, 0.86f), (0.5f, 0.08f) })
            b.G(b.Pick("§&"), x, y, 0.1f, GoldLit, 0, Anim.Sheen);
        b.Fill(new Fn(0.09f, 0.08f, 0.91f, 0.9f, (x, y) => !(x > 0.2f && x < 0.8f && y > 0.19f && y < 0.79f), (x, y) => (0.5f - x) * 0.6f + (0.48f - y) * 0.8f), 0.026f,
            Brushed(b, Gold, 0, "#%=", 0.065f));
        // the sitter: hair, face, shoulders, a dark ground
        b.Fill(new Ell(0.5f, 0.36f, 0.1f, 0.08f), 0.022f, Glyphs(b, "≈~", Hex(0x5a3a22), 0.055f, 0.3f));
        b.Fill(new Ell(0.5f, 0.44f, 0.08f, 0.1f), 0.022f, (x, y, l) => b.G(Ramp(".:o@", l), x, y, 0.055f, Sh(Skin, l * 0.7f)));
        b.Fill(new Fn(0.26f, 0.54f, 0.74f, 0.79f, (x, y) => y < 0.79f && Sq((x - 0.5f) / 0.22f) + Sq((y - 0.76f) / 0.2f) <= 1, (x, y) => (0.5f - x) * 1.4f), 0.024f, Glyphs(b, "#%", b.C.Darkened(0.3f), 0.06f, 0.1f));
        b.Fill(new Poly(-0.6f, [0.2f, 0.19f, 0.8f, 0.19f, 0.8f, 0.79f, 0.2f, 0.79f]), 0.03f, Sparse(b, "·:", b.C.Darkened(0.5f), 0.8f, 0.055f));
        b.Shadow(0.5f, 0.94f, 0.4f);
    }

    private static void Scroll(B b)
    {
        // the seal and its ribbon, the sheet (writing woven in), the rolls
        Strand(b, t => V(0.64f + t * 0.03f, 0.66f + t * 0.16f), Red, "|", 0.05f, 0.01f, 0.02f);
        Strand(b, t => V(0.69f + t * 0.06f, 0.66f + t * 0.14f), Red, "|", 0.05f, 0.01f, 0.02f);
        b.G('@', 0.66f, 0.64f, 0.12f, Hex(0xb02030));
        b.G('*', 0.66f, 0.64f, 0.05f, Hex(0xe06070));
        foreach (float y in new[] { 0.19f, 0.79f })
        {
            b.G('o', 0.13f, y, 0.08f, WoodDark);
            b.G('o', 0.87f, y, 0.08f, WoodDark);
            b.Fill(new Cyl(0.15f, 0.85f, y, 0.045f), 0.022f, (x, yy, l) => b.G('=', x, yy, 0.055f, Sh(Paper.Lerp(b.C, 0.3f), l)), 0.2f);
        }
        b.Fill(new Poly(0.3f, [0.2f, 0.2f, 0.8f, 0.2f, 0.8f, 0.78f, 0.2f, 0.78f], -0.4f, -0.3f), 0.022f, Page(b, Paper.Lerp(b.C, 0.2f), 0.26f, 0.06f, 0.26f, 0.74f), 0.2f);
        b.Shadow(0.5f, 0.88f, 0.38f);
    }

    private static void Laurels(B b)
    {
        b.Glow(0.5f, 0.48f, 0.3f, GoldLit, true);
        b.G('*', 0.5f, 0.46f, 0.18f, GoldLit, 0, Anim.Twinkle, 0, 1.6f);
        b.G('*', 0.5f, 0.46f, 0.12f, Gold);
        // the ribbon tying the stems, then two arcs of leaves in pairs
        b.G('8', 0.5f, 0.84f, 0.1f, b.C, MathF.PI / 2);
        b.G('\\', 0.54f, 0.92f, 0.08f, b.C, 0, Anim.Sway, 0, 1.5f, 1, 0.012f);
        b.G('/', 0.46f, 0.92f, 0.08f, b.C, 0, Anim.Sway, 1, 1.5f, 1, 0.012f);
        var leaf = Gold.Lerp(Leaf, 0.35f);
        foreach (int s in new[] { -1, 1 })
            b.Along(t => { float a = MathF.PI / 2 + s * (0.35f + t * 2.4f); return V(0.5f + MathF.Cos(a) * 0.34f, 0.5f + MathF.Sin(a) * 0.36f); }, 0.05f, (x, y, a, t) =>
            {
                var n = V(x - 0.5f, y - 0.5f).Normalized();
                foreach (int side in new[] { -1, 1 })
                {
                    var p = V(x, y) + n * (side * 0.04f);
                    b.G('0', p.X, p.Y, 0.075f, Sh(leaf, side < 0 ? 0.35f : -0.1f), a + side * 0.6f * s, Anim.Sheen);
                }
                b.G('|', x, y, 0.055f, Sh(leaf, -0.3f), Orient('|', a));
            });
        b.Shadow(0.5f, 0.95f, 0.24f);
    }
}
