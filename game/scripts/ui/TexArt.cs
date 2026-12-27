using System;
using System.Collections.Generic;
using Colony.Core.Industry;
using Colony.Core.Items;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Item icons drawn as densely packed ASCII: not a grid of cells but glyphs placed freely, sized and turned to follow
/// the form, each material with its own texture (bark is long dashes with knots and ringed end grain, stone is crowded
/// #%&amp;, sand a drift of dots pouring onto its heap, rope a spiral of twisted S's, chainmail rows of 8's linked on
/// their sides, a quill's barbs short slashes that sway, a potion's bubbles o's rising). Every good has a design of its
/// own (<c>TexArtDesigns.cs</c>); each is built once into a list of marks (cached) and drawn with a signed-distance font
/// so any size and angle stays crisp from one glyph atlas. Lit from the top left like the rest of the art.
/// Still, an icon is one frame of its motion (bubbles hang mid-rise); animated, hairs sway, gears turn, flames flicker,
/// sparks twinkle and metal catches a passing sheen. Used by every menu that shows a good large (the production tree,
/// workshop cards, Inspect); boiled down to simple sprites (<see cref="Simple"/>) for items on the ground.
/// </summary>
public static partial class TexArt
{
    [Flags]
    public enum Anim : ushort
    {
        None = 0,
        /// <summary>Sways about its root: U the weight (0 root, 1 tip), V the reach, Q the speed.</summary>
        Sway = 1,
        /// <summary>A particle: travels (U, V) over a life, Q lives a second, P where in its life it starts; fades in and out.</summary>
        Drift = 2,
        /// <summary>Twinkles: brief bright peaks, Q the speed, P the phase.</summary>
        Twinkle = 4,
        /// <summary>Flickers between its colour and white heat.</summary>
        Flicker = 8,
        /// <summary>Turns about (U, V) at Q radians a second.</summary>
        Spin = 16,
        /// <summary>Circles (U, V) on an ellipse of radii (X, Y): P the start angle, Q radians a second; dims on the far side.</summary>
        Orbit = 32,
        /// <summary>Catches a sheen of light passing across the icon.</summary>
        Sheen = 64,
        /// <summary>Breathes in and out (alpha).</summary>
        Pulse = 128,
        /// <summary>Bobs up and down by U.</summary>
        Bob = 256,
    }

    /// <summary>One glyph of an icon, in units of the icon's side (0..1, y down).</summary>
    public struct Mark
    {
        public float X, Y, S, R;
        public Color C;
        public char G;
        public Anim A;
        public float P, Q, U, V;
    }

    public sealed class Sketch
    {
        public Mark[] Marks = [];
        public (float X, float Y, float R, Color C, bool Pulse)[] Glows = [];
        public bool Moves;
        /// <summary>The backdrop drawn under it (a face's night), if any.</summary>
        public Color? Plate;
    }

    private static readonly Dictionary<int, Sketch> Cache = new();
    private static Font? _font, _alt;
    private static readonly Dictionary<char, (Font? Font, float Advance)> GlyphFonts = new();
    private static float _ascent, _descent;
    private const int BaseSize = 64;

    /// <summary>
    /// IBM Plex Mono semi-bold as a multichannel signed-distance font: one atlas serves every size and angle. A static font:
    /// the variable JetBrains Mono has overlapping contours, which MSDF draws as boxes (its 8 came out solid), so it only
    /// fills in the symbols Plex lacks (Greek capitals, ≡, ♦, ▲); what neither has comes from the Glyph bitmaps.
    /// </summary>
    private static Font Font
    {
        get
        {
            if (_font != null) return _font;
            _font = Msdf("res://fonts/IBMPlexMono-SemiBold.ttf") ?? GlyphTheme.Bold;
            _alt = Msdf("res://fonts/JetBrainsMono.ttf");
            _ascent = _font.GetAscent(BaseSize) / BaseSize;
            _descent = _font.GetDescent(BaseSize) / BaseSize;
            return _font;
        }
    }

    private static FontFile? Msdf(string path)
    {
        if (GD.Load<FontFile>(path)?.Duplicate() is not FontFile file) return null;
        file.MultichannelSignedDistanceField = true;
        file.MsdfPixelRange = 10;
        file.MsdfSize = 48;
        return file;
    }

    /// <summary>The font that draws a glyph (null: the bitmaps) and its advance at size 1.</summary>
    private static (Font? Font, float Advance) GlyphOf(char g)
    {
        if (GlyphFonts.TryGetValue(g, out var e)) return e;
        var main = Font;
        Font? f = main.HasChar(g) ? main : _alt != null && _alt.HasChar(g) ? _alt : null;
        e = (f, f != null ? f.GetCharSize(g, BaseSize).X / BaseSize : 0.6f);
        GlyphFonts[g] = e;
        return e;
    }

    /// <summary>The glyphs the icons use that neither font has (drawn from the Glyph bitmaps instead): for the gallery.</summary>
    public static string Missing(IEnumerable<ItemType> items)
    {
        var missing = new SortedSet<char>();
        foreach (var t in items)
            foreach (var m in Of(t).Marks)
                if (GlyphOf(m.G).Font == null) missing.Add(m.G);
        return string.Concat(missing);
    }

    public static Sketch Of(ItemType item)
    {
        if (Cache.TryGetValue(item.Index, out var s)) return s;
        var d = item.Def;
        int seed = 17;
        foreach (char ch in d.Id) seed = seed * 31 + ch;
        var b = new B(seed, BaseColor(item));
        Design(b, d);
        s = b.Build();
        Cache[item.Index] = s;
        return s;
    }

    /// <summary>The item's colour, lifted when too dark to read on glass.</summary>
    public static Color BaseColor(ItemType t)
    {
        var c = ItemLook.Color(t);
        return c.Luminance < 0.18f ? c.Lerp(new Color(0.6f, 0.6f, 0.68f), 0.35f) : c;
    }

    /// <summary>Draws an item's icon fitted square and centred in <paramref name="box"/>. Unanimated it is a still frame.</summary>
    public static void Draw(CanvasItem ci, ItemType item, Rect2 box, double time, bool animate, float alpha = 1f)
    {
        float side = MathF.Min(box.Size.X, box.Size.Y);
        DrawSketch(ci, Of(item), box.Position + (box.Size - new Vector2(side, side)) / 2, side, time, animate, alpha);
    }

    /// <summary>Draws any sketch (an item's icon, an animal's portrait) with its unit at <paramref name="side"/> pixels from
    /// <paramref name="o"/> (marks may run past 1 across: a wide portrait).</summary>
    public static void DrawSketch(CanvasItem ci, Sketch sk, Vector2 o, float side, double time, bool animate, float alpha = 1f)
    {
        _ = Font;
        float t = animate ? (float)time : 0f;
        bool light = GlyphTheme.Light;

        foreach (var (gx, gy, gr, gc, pulse) in sk.Glows)
        {
            float k = pulse && animate ? 0.8f + 0.2f * MathF.Sin(t * 2.1f) : 0.9f;
            for (int i = 4; i >= 1; i--)
                ci.DrawCircle(o + new Vector2(gx, gy) * side, side * gr * (0.35f + i * 0.2f) * k, gc with { A = (light ? 0.05f : 0.065f) * alpha });
        }

        var rid = ci.GetCanvasItem();
        bool turned = false;
        float sheenAt = animate ? Frac(t * 0.3f) * 2.6f - 0.8f : -9f;
        var marks = sk.Marks;
        for (int i = marks.Length - 1; i >= 0; i--) // added front to back; drawn back to front
        {
            ref readonly var m = ref marks[i];
            float x = m.X, y = m.Y, r = m.R, s = m.S, a = alpha * m.C.A;
            var c = m.C;
            var an = m.A;
            if (an != Anim.None)
            {
                if ((an & Anim.Orbit) != 0)
                {
                    float ang = m.P + t * m.Q;
                    x = m.U + MathF.Cos(ang) * m.X;
                    y = m.V + MathF.Sin(ang) * m.Y;
                    if (MathF.Sin(ang) < 0) { a *= 0.4f; s *= 0.8f; }
                }
                if ((an & Anim.Spin) != 0 && animate)
                {
                    float ang = t * m.Q, cs = MathF.Cos(ang), sn = MathF.Sin(ang);
                    float dx = x - m.U, dy = y - m.V;
                    x = m.U + dx * cs - dy * sn;
                    y = m.V + dx * sn + dy * cs;
                    r += ang;
                }
                if ((an & Anim.Sway) != 0 && animate)
                {
                    float w = m.U * m.V * (MathF.Sin(t * m.Q + m.P) + 0.35f * MathF.Sin(t * m.Q * 2.3f + m.P * 1.7f));
                    x += w;
                    r += w * 2.2f;
                }
                if ((an & Anim.Drift) != 0)
                {
                    float f = Frac(t * m.Q + m.P);
                    x += m.U * f + MathF.Sin(f * 6.2f + m.P * 9f) * 0.012f;
                    y += m.V * f;
                    a *= MathF.Sin(f * MathF.PI);
                    s *= 0.85f + 0.3f * f;
                }
                if ((an & Anim.Bob) != 0 && animate) y += m.U * MathF.Sin(t * m.Q + m.P);
                if ((an & Anim.Twinkle) != 0)
                {
                    float k = animate ? MathF.Pow(MathF.Max(0, MathF.Sin(t * m.Q + m.P)), 5) : 0.45f;
                    a *= 0.12f + 0.88f * k;
                    s *= 0.65f + 0.55f * k;
                }
                if ((an & Anim.Flicker) != 0)
                {
                    float k = animate ? 0.5f + 0.5f * MathF.Sin(t * m.Q + m.P) * MathF.Sin(t * m.Q * 0.43f + m.P * 2.1f) : 0.55f;
                    c = c.Lerp(Hot, k * 0.65f);
                    a *= 0.6f + 0.4f * k;
                }
                if ((an & Anim.Pulse) != 0 && animate) a *= 0.6f + 0.4f * MathF.Sin(t * m.Q + m.P);
                if ((an & Anim.Sheen) != 0 && animate)
                {
                    float dd = MathF.Abs(x + y * 0.7f - sheenAt);
                    if (dd < 0.12f) c = c.Lerp(Colors.White, 0.7f * (1 - dd / 0.12f));
                }
            }
            if (a <= 0.015f) continue;
            c.A = a;
            float px = o.X + x * side, py = o.Y + y * side, size = s * side;
            int fs = Math.Max(3, (int)MathF.Round(size));

            char g = m.G;
            var (gf, adv) = GlyphOf(g);
            if (gf == null)
            {
                // A CP437 symbol neither font has: the Glyph bitmap, centred on the point.
                var cell = new Rect2(-size * 0.3f, -size * 0.42f, size * 0.6f, size * 0.84f);
                ci.DrawSetTransform(new Vector2(px, py), r, Vector2.One);
                GlyphDraw.Glyph(ci, g.ToString(), cell, c);
                turned = true;
                continue;
            }
            var at = new Vector2(-adv * fs * 0.5f, (_ascent - _descent) * 0.5f * fs);
            if (MathF.Abs(r) > 0.03f || turned)
            {
                ci.DrawSetTransform(new Vector2(px, py), r, Vector2.One);
                turned = true;
                gf.DrawChar(rid, at, g, fs, c);
            }
            else gf.DrawChar(rid, new Vector2(px, py) + at, g, fs, c);
        }
        if (turned) ci.DrawSetTransform(Vector2.Zero, 0, Vector2.One);
    }

    private static float Frac(float x) => x - MathF.Floor(x);

    // ---- Building icons ---------------------------------------------------------------------------------------------

    /// <summary>Where a texture puts a glyph: a point in a shape and how lit it is there (-1 shadow .. 1 highlight).</summary>
    private delegate void Tex(float x, float y, float l);

    /// <summary>A region of the icon: whether a point is in it and how lit it is (from the top left).</summary>
    private abstract class Shape
    {
        public float X0, Y0, X1, Y1;
        public abstract bool In(float x, float y);
        public abstract float Light(float x, float y);
    }

    /// <summary>An ellipse lit as a sphere (or as a flat disc, with <c>flat</c> set to its light).</summary>
    private sealed class Ell : Shape
    {
        private readonly float _cx, _cy, _rx, _ry;
        private readonly float? _flat;
        public Ell(float cx, float cy, float rx, float ry, float? flat = null)
        {
            _cx = cx; _cy = cy; _rx = rx; _ry = ry; _flat = flat;
            X0 = cx - rx; X1 = cx + rx; Y0 = cy - ry; Y1 = cy + ry;
        }
        public override bool In(float x, float y) => Sq((x - _cx) / _rx) + Sq((y - _cy) / _ry) <= 1;
        public override float Light(float x, float y) => _flat ?? Sphere((x - _cx) / _rx, (y - _cy) / _ry);
    }

    /// <summary>A cylinder lying along x (or standing, <c>upright</c>), lit round its curve.</summary>
    private sealed class Cyl : Shape
    {
        private readonly float _c, _r;
        private readonly bool _up;
        public Cyl(float a0, float a1, float c, float r, bool upright = false)
        {
            _c = c; _r = r; _up = upright;
            if (upright) { X0 = c - r; X1 = c + r; Y0 = a0; Y1 = a1; }
            else { X0 = a0; X1 = a1; Y0 = c - r; Y1 = c + r; }
        }
        public override bool In(float x, float y) =>
            _up ? MathF.Abs(x - _c) <= _r && y >= Y0 && y <= Y1 : MathF.Abs(y - _c) <= _r && x >= X0 && x <= X1;
        public override float Light(float x, float y) => _up ? Sphere((x - _c) / _r, -0.15f) : Sphere(-0.1f, (y - _c) / _r);
    }

    /// <summary>A polygon with a base light and a gradient across it.</summary>
    private sealed class Poly : Shape
    {
        private readonly Vector2[] _p;
        private readonly float _l, _gx, _gy;
        public Poly(float light, float[] xy, float gx = 0, float gy = 0)
        {
            _p = new Vector2[xy.Length / 2];
            for (int i = 0; i < _p.Length; i++) _p[i] = new Vector2(xy[i * 2], xy[i * 2 + 1]);
            _l = light; _gx = gx; _gy = gy;
            X0 = Y0 = 9; X1 = Y1 = -9;
            foreach (var v in _p) { X0 = MathF.Min(X0, v.X); X1 = MathF.Max(X1, v.X); Y0 = MathF.Min(Y0, v.Y); Y1 = MathF.Max(Y1, v.Y); }
        }
        public override bool In(float x, float y)
        {
            bool inside = false;
            for (int i = 0, j = _p.Length - 1; i < _p.Length; j = i++)
                if ((_p[i].Y > y) != (_p[j].Y > y) && x < (_p[j].X - _p[i].X) * (y - _p[i].Y) / (_p[j].Y - _p[i].Y) + _p[i].X) inside = !inside;
            return inside;
        }
        public override float Light(float x, float y) => _l + _gx * ((x - X0) / MathF.Max(0.01f, X1 - X0) - 0.5f) + _gy * ((y - Y0) / MathF.Max(0.01f, Y1 - Y0) - 0.5f);
    }

    /// <summary>Any region: a test, a light and bounds.</summary>
    private sealed class Fn : Shape
    {
        private readonly Func<float, float, bool> _in;
        private readonly Func<float, float, float> _l;
        public Fn(float x0, float y0, float x1, float y1, Func<float, float, bool> inside, Func<float, float, float>? light = null)
        {
            X0 = x0; Y0 = y0; X1 = x1; Y1 = y1; _in = inside; _l = light ?? ((_, _) => 0f);
        }
        public override bool In(float x, float y) => _in(x, y);
        public override float Light(float x, float y) => _l(x, y);
    }

    private static float Sq(float v) => v * v;

    /// <summary>Light on a sphere's surface at a point of its disc (-1..1 each way): the top left lit, the bottom right dark.</summary>
    private static float Sphere(float nx, float ny)
    {
        float nz = MathF.Sqrt(MathF.Max(0, 1 - nx * nx - ny * ny));
        float l = -0.45f * nx - 0.6f * ny + 0.66f * nz;
        return Math.Clamp(l * 1.35f - 0.45f, -1f, 1f);
    }

    /// <summary>A colour lit (+) or shaded (-).</summary>
    private static Color Sh(Color c, float l) => l >= 0 ? c.Lightened(MathF.Min(1, l) * 0.55f) : c.Darkened(MathF.Min(1, -l) * 0.6f);

    /// <summary>The glyph of a ramp (sparse to dense) for a light (-1..1).</summary>
    private static char Ramp(string ramp, float l) => ramp[Math.Clamp((int)((l + 1) * 0.5f * ramp.Length), 0, ramp.Length - 1)];

    /// <summary>Turns a line glyph to run along a direction (radians, y down), never upside down.</summary>
    private static float Orient(char g, float a)
    {
        float r = g switch
        {
            '|' or '!' or 'I' or 'l' or '‖' or '¦' or ':' => a + MathF.PI / 2,
            '/' => a + 1.07f,
            '\\' => a - 1.07f,
            _ => a,
        };
        while (r > MathF.PI / 2) r -= MathF.PI;
        while (r < -MathF.PI / 2) r += MathF.PI;
        return r;
    }

    /// <summary>
    /// Builds an icon's marks. Written front to back: a shape filled first hides the shapes filled after it where they
    /// overlap (its own glyphs still drawn over theirs), so pieces stay clean instead of piling glyph on glyph.
    /// </summary>
    private sealed class B
    {
        public readonly List<Mark> M = new();
        private readonly List<(float, float, float, Color, bool)> _glows = new();
        private readonly List<Shape> _hide = new();
        public readonly Color C;
        private uint _s;

        public B(int seed, Color c)
        {
            C = c;
            _s = (uint)seed * 2654435761u + 0x9E3779B9u;
        }

        public float R()
        {
            _s ^= _s << 13; _s ^= _s >> 17; _s ^= _s << 5;
            return (_s & 0xffffff) / 16777216f;
        }
        public float R(float a, float b) => a + (b - a) * R();
        public char Pick(string s) => s[Math.Min(s.Length - 1, (int)(R() * s.Length))];

        public Sketch Build()
        {
            var marks = M.ToArray();
            bool moves = false;
            foreach (var m in marks) if (m.A != Anim.None) { moves = true; break; }
            return new Sketch { Marks = marks, Glows = _glows.ToArray(), Moves = moves || _glows.Exists(g => g.Item5) };
        }

        public void G(char g, float x, float y, float s, Color c, float r = 0, Anim a = Anim.None, float p = 0, float q = 0, float u = 0, float v = 0) =>
            M.Add(new Mark { G = g, X = x, Y = y, S = s, C = c, R = r, A = a, P = p, Q = q, U = u, V = v });

        public bool Hidden(float x, float y)
        {
            foreach (var h in _hide) if (x >= h.X0 && x <= h.X1 && y >= h.Y0 && y <= h.Y1 && h.In(x, y)) return true;
            return false;
        }

        /// <summary>Hides what comes after behind a shape without drawing it (a gap, a hole, a glass front drawn sparsely).</summary>
        public void Mask(Shape sh) => _hide.Add(sh);

        /// <summary>Fills a shape with a texture: points on a staggered lattice <paramref name="step"/> apart, jittered.</summary>
        public void Fill(Shape sh, float step, Tex tex, float jitter = 0.55f, bool hide = true)
        {
            int row = 0;
            for (float y = sh.Y0 + step * 0.4f; y <= sh.Y1; y += step * 0.87f, row++)
            for (float x = sh.X0 + step * ((row & 1) == 0 ? 0.3f : 0.8f); x <= sh.X1; x += step)
            {
                float px = x + (R() - 0.5f) * step * jitter, py = y + (R() - 0.5f) * step * jitter;
                if (!sh.In(px, py) || Hidden(px, py)) continue;
                tex(px, py, sh.Light(px, py));
            }
            if (hide) _hide.Add(sh);
        }

        /// <summary>Calls <paramref name="put"/> every <paramref name="step"/> along a curve: the point, its heading, how far along (0..1).</summary>
        public void Along(Func<float, Vector2> f, float step, Action<float, float, float, float> put, bool hidden = false)
        {
            const int n = 96;
            Span<Vector2> pts = stackalloc Vector2[n + 1];
            Span<float> acc = stackalloc float[n + 1];
            for (int i = 0; i <= n; i++)
            {
                pts[i] = f(i / (float)n);
                acc[i] = i == 0 ? 0 : acc[i - 1] + (pts[i] - pts[i - 1]).Length();
            }
            float total = acc[n];
            int seg = 0;
            for (float s = step * 0.5f; s < total; s += step)
            {
                while (seg < n - 1 && acc[seg + 1] < s) seg++;
                float k = (s - acc[seg]) / MathF.Max(1e-6f, acc[seg + 1] - acc[seg]);
                var p = pts[seg].Lerp(pts[seg + 1], k);
                var d = pts[seg + 1] - pts[seg];
                if (hidden && Hidden(p.X, p.Y)) continue;
                put(p.X, p.Y, MathF.Atan2(d.Y, d.X), s / total);
            }
        }

        public void Line(float x0, float y0, float x1, float y1, float step, Action<float, float, float, float> put, bool hidden = false) =>
            Along(t => new Vector2(x0 + (x1 - x0) * t, y0 + (y1 - y0) * t), step, put, hidden);

        public void Arc(float cx, float cy, float rx, float ry, float a0, float a1, float step, Action<float, float, float, float> put, bool hidden = false) =>
            Along(t => new Vector2(cx + MathF.Cos(a0 + (a1 - a0) * t) * rx, cy + MathF.Sin(a0 + (a1 - a0) * t) * ry), step, put, hidden);

        /// <summary>A stroke of one glyph set along a curve, each turned to follow it.</summary>
        public void Stroke(Func<float, Vector2> f, float step, string glyphs, float size, Func<float, Color> color, bool hidden = false, Anim a = Anim.None, float sway = 0)
        {
            Along(f, step, (x, y, ang, t) =>
            {
                char g = Pick(glyphs);
                G(g, x, y, size, color(t), Orient(g, ang), a, R() * 6, 1.6f + R() * 0.4f, t, sway);
            }, hidden);
        }

        public void Glow(float x, float y, float r, Color c, bool pulse = false) => _glows.Add((x, y, r, c, pulse));

        /// <summary>A soft shadow on the ground under something.</summary>
        public void Shadow(float cx, float cy, float rx)
        {
            var dark = new Color(0, 0, 0, GlyphTheme.Light ? 0.16f : 0.28f);
            var sh = new Ell(cx, cy, rx, rx * 0.16f, 0);
            Fill(sh, 0.035f, (x, y, _) => G(Pick("_.-"), x, y, 0.06f, dark), hide: false);
        }

        /// <summary>Particles leaving a band: n of them, each travelling (dx, dy) over its life, staggered.</summary>
        public void Particles(int n, float x0, float x1, float y, float dx, float dy, string glyphs, Color c, float size, float speed, float spread = 0.35f)
        {
            for (int i = 0; i < n; i++)
                G(Pick(glyphs), R(x0, x1), y + R(-0.01f, 0.01f), size * R(0.8f, 1.15f), c, R(-0.3f, 0.3f), Anim.Drift,
                    i / (float)n + R(0, 0.15f), speed * R(0.75f, 1.25f), dx + R(-spread, spread) * MathF.Abs(dy), dy * R(0.75f, 1.1f));
        }

        /// <summary>Twinkles scattered over an ellipse.</summary>
        public void Sparkles(int n, float cx, float cy, float rx, float ry, Color c, float size = 0.1f, string glyphs = "*+·")
        {
            for (int i = 0; i < n; i++)
            {
                float a = R(0, MathF.Tau), d = MathF.Sqrt(R());
                G(Pick(glyphs), cx + MathF.Cos(a) * rx * d, cy + MathF.Sin(a) * ry * d, size * R(0.8f, 1.2f), c, 0, Anim.Twinkle, R(0, 6.28f), R(1.6f, 3.2f));
            }
        }
    }
}

/// <summary>An item's dense-ASCII icon (<see cref="TexArt"/>) as a control; plays while shown when <see cref="Animate"/>.</summary>
public partial class TexIcon : Control
{
    private ItemType _item;
    private bool _animate;
    private double _next;

    public TexIcon(ItemType item, bool animate = false)
    {
        _item = item;
        _animate = animate;
        MouseFilter = MouseFilterEnum.Ignore;
    }
    public TexIcon() : this(default) { }

    public ItemType Item
    {
        get => _item;
        set { if (value == _item) return; _item = value; QueueRedraw(); }
    }

    public bool Animate
    {
        get => _animate;
        set { if (value == _animate) return; _animate = value; QueueRedraw(); }
    }

    public override void _Process(double delta)
    {
        if (!_animate || !IsVisibleInTree()) return;
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _next) return;
        _next = now + 1 / 30.0;
        QueueRedraw();
    }

    public override void _Draw() => TexArt.Draw(this, _item, new Rect2(Vector2.Zero, Size), Time.GetTicksMsec() / 1000.0, _animate);
}

/// <summary>Dev view (<c>--art-gallery[=simple][:ID,ID...]</c>): every good's icon (or those named) at once, animated, named,
/// for judging the art; <c>simple</c> shows the simple sprites (items on the ground) instead.</summary>
public partial class ArtGallery : Control
{
    private readonly bool _cards;
    private readonly List<ItemDef> _items = new();
    private double _next;
    public ArtGallery(string spec)
    {
        _cards = spec.StartsWith("simple", StringComparison.Ordinal);
        string ids = spec.Contains(':') ? spec[(spec.IndexOf(':') + 1)..] : spec == "simple" ? "" : spec;
        foreach (var d in Catalog.Items)
            if ((d.IsRaw || Catalog.RecipeFor(d.Type) != null) && (ids.Length == 0 || Array.IndexOf(ids.Split(','), d.Id) >= 0)) _items.Add(d);
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    public override void _Ready()
    {
        if (!_cards) GD.Print($"[art] glyphs drawn from bitmaps (not in the font): {TexArt.Missing(_items.ConvertAll(d => d.Type))}");
        MouseFilter = MouseFilterEnum.Ignore;
    }
    public ArtGallery() : this("") { }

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
        var items = _items;
        if (items.Count == 0) return;
        int cols = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(items.Count * Size.X / Size.Y)));
        int rows = (items.Count + cols - 1) / cols;
        float w = Size.X / cols, h = Size.Y / rows;
        double time = Time.GetTicksMsec() / 1000.0;
        var font = GlyphTheme.Regular;
        int fs = Math.Max(8, (int)(h * 0.11f));
        for (int i = 0; i < items.Count; i++)
        {
            float x = i % cols * w, y = i / cols * h;
            var box = new Rect2(x + 4, y + 2, w - 8, h - fs * 1.6f);
            if (_cards) TexArt.DrawSimple(this, items[i].Type, box);
            else TexArt.Draw(this, items[i].Type, box, time, true);
            DrawString(font, new Vector2(x, y + h - fs * 0.4f), items[i].Type.Name, HorizontalAlignment.Center, w, fs, GlyphTheme.Tok("dim"));
        }
    }
}
