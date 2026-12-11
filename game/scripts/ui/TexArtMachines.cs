using System;
using Godot;

namespace ColonyGame.UI;

// Designs redrawn after the first pass: the machines, the bow, springs and paper. What read best in the first pass
// (gems, the tapestry, lamps, cogs, the sword) had crisp edges, orderly fills and one lit accent; what read worst was
// a jittered hatch over a whole body. So these edge every part with strokes, fill it in rows (little jitter), and keep
// texture for the material (plates, treads, wire, paper grain).
public static partial class TexArt
{
    // ---- Kit -----------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Crisp edges along a polyline (clockwise on screen): each side a line of glyphs turned to follow it, lit by the way
    /// it faces (sides facing up and left catch the light).
    /// </summary>
    private static void Edges(B b, float[] xy, Color c, bool closed = true, float size = 0.05f, float step = 0.02f, float lit = 0.3f, Anim a = Anim.None)
    {
        int n = xy.Length / 2;
        for (int i = 0; i < (closed ? n : n - 1); i++)
        {
            int j = (i + 1) % n;
            float x0 = xy[i * 2], y0 = xy[i * 2 + 1], x1 = xy[j * 2], y1 = xy[j * 2 + 1];
            float dx = x1 - x0, dy = y1 - y0, len = MathF.Max(1e-5f, MathF.Sqrt(dx * dx + dy * dy));
            float l = lit + (-0.6f * dy / len + 0.8f * dx / len) * 0.7f;
            char g = MathF.Abs(dx) >= MathF.Abs(dy) ? '-' : '|';
            b.Line(x0, y0, x1, y1, step, (x, y, ang, _) => b.G(g, x, y, size, Sh(c, l), Orient(g, ang), a));
        }
    }

    /// <summary>Worked plate: glyphs in neat rows (no turn, barely varied) that catch the sheen. Fill with low jitter.</summary>
    private static Tex Plate(B b, Color c, string g = "=", float size = 0.06f, float ang = 0, float vary = 0.05f, Anim a = Anim.Sheen) =>
        (x, y, l) => b.G(b.Pick(g), x, y, size, Sh(c, l + b.R(-vary, vary)), ang, a);

    /// <summary>An upright rounded plate (a limb, a can): edged, lit round its curve, banded across.</summary>
    private static void Capsule(B b, float cx, float y0, float y1, float r, Color c)
    {
        float ry = r * 0.5f;
        b.Arc(cx, y0 + ry, r, ry, MathF.PI, MathF.Tau, 0.018f, (x, y, a, _) => b.G('-', x, y, 0.045f, Sh(c, 0.7f), a));
        b.Arc(cx, y1 - ry, r, ry, 0, MathF.PI, 0.018f, (x, y, a, _) => b.G('-', x, y, 0.045f, Sh(c, -0.6f), a));
        b.Line(cx - r, y0 + ry, cx - r, y1 - ry, 0.018f, (x, y, a, _) => b.G('|', x, y, 0.045f, Sh(c, 0.45f), Orient('|', a)));
        b.Line(cx + r, y0 + ry, cx + r, y1 - ry, 0.018f, (x, y, a, _) => b.G('|', x, y, 0.045f, Sh(c, -0.5f), Orient('|', a)));
        float mid = (y0 + y1) / 2;
        b.Fill(new Fn(cx - r, y0, cx + r, y1,
                (x, y) => MathF.Abs(x - cx) <= r && (y >= y0 + ry && y <= y1 - ry || Sq((x - cx) / r) + Sq((y - (y < mid ? y0 + ry : y1 - ry)) / ry) <= 1),
                (x, y) => Sphere((x - cx) / r * 0.9f, ((y - y0) / (y1 - y0) - 0.5f) * 0.9f)),
            0.022f, Plate(b, c, "=", 0.055f), 0.05f);
    }

    /// <summary>A stadium (a track loop) round (cx, cy): straight runs of half-length <paramref name="half"/>, ends of radius <paramref name="r"/>.</summary>
    private static Func<float, Vector2> Stadium(float cx, float cy, float half, float r) => t =>
    {
        float per = 4 * half + MathF.Tau * r, s = t * per;
        if (s < 2 * half) return V(cx - half + s, cy - r);
        s -= 2 * half;
        if (s < MathF.PI * r) { float a = -MathF.PI / 2 + s / r; return V(cx + half + MathF.Cos(a) * r, cy + MathF.Sin(a) * r); }
        s -= MathF.PI * r;
        if (s < 2 * half) return V(cx + half - s, cy + r);
        s -= 2 * half;
        float b2 = MathF.PI / 2 + s / r;
        return V(cx - half + MathF.Cos(b2) * r, cy + MathF.Sin(b2) * r);
    };

    /// <summary>A wheel face on: hub, spokes, a wooden felloe and an iron tyre, all turning.</summary>
    private static void Wheel(B b, float cx, float cy, float r, float speed)
    {
        const Anim sp = Anim.Spin;
        b.G('o', cx, cy, r * 0.5f, Brass, 0, sp | Anim.Sheen, 0, speed, cx, cy);
        for (int k = 0; k < 6; k++)
        {
            float a = k * MathF.Tau / 6;
            b.Line(cx + MathF.Cos(a) * r * 0.2f, cy + MathF.Sin(a) * r * 0.2f, cx + MathF.Cos(a) * r * 0.72f, cy + MathF.Sin(a) * r * 0.72f, 0.022f,
                (x, y, ang, _) => b.G('-', x, y, 0.05f, Sh(WoodLit, -0.1f), ang, sp, 0, speed, cx, cy));
        }
        b.Arc(cx, cy, r * 0.8f, r * 0.8f, 0, MathF.Tau, 0.02f, (x, y, a, _) =>
            b.G('-', x, y, 0.05f, Sh(Wood, Sphere((x - cx) / r, (y - cy) / r) * 0.6f), a + MathF.PI / 2, sp, 0, speed, cx, cy));
        b.Arc(cx, cy, r, r, 0, MathF.Tau, 0.022f, (x, y, a, _) =>
            b.G('=', x, y, 0.065f, Sh(IronDark.Lightened(0.15f), Sphere((x - cx) / r, (y - cy) / r) * 0.9f), a + MathF.PI / 2, sp, 0, speed, cx, cy));
    }

    /// <summary>A plank crate seen front, top and side, braced with an X across its front.</summary>
    private static void Crate(B b, float x, float y, float w, float h, float d)
    {
        b.Line(x + 0.01f, y + 0.01f, x + w - 0.01f, y + h - 0.01f, 0.02f, (px, py, a, _) => b.G('=', px, py, 0.05f, Sh(WoodLit, -0.1f), a));
        b.Line(x + w - 0.01f, y + 0.01f, x + 0.01f, y + h - 0.01f, 0.02f, (px, py, a, _) => b.G('=', px, py, 0.05f, Sh(WoodLit, -0.2f), a));
        Box3(b, x, y, w, h, d, Grain(b, Wood, 0, "=-", 0.055f), Grain(b, Wood, 0, "=-", 0.055f), Grain(b, WoodDark, 0, "=", 0.05f), 0.022f, WoodLit);
    }

    // ---- Redesigns -------------------------------------------------------------------------------------------------------

    private static void Bow(B b)
    {
        // drawn and nocked: the head past the stave, the fletching at the string where it is pulled back to the nock
        const float ny = 0.5f, nock = 0.17f;
        float[] head = [0.97f, ny, 0.87f, ny + 0.05f, 0.895f, ny, 0.87f, ny - 0.05f];
        Edges(b, head, Iron, true, 0.04f, 0.014f, 0.4f, Anim.Sheen);
        b.Fill(new Poly(0.2f, head, -0.6f, -0.8f), 0.014f, (x, y, l) => b.G('#', x, y, 0.04f, Sh(Iron, l), 0, Anim.Sheen), 0.1f);
        for (int i = 0; i < 3; i++) b.G('>', nock + 0.05f + i * 0.045f, ny, 0.1f, i == 1 ? Cream : Red);
        b.Line(nock + 0.02f, ny, 0.88f, ny, 0.022f, (x, y, a, _) => b.G('-', x, y, 0.06f, Sh(WoodLit, 0.15f - (x - 0.5f) * 0.4f), a));
        var top = V(0.46f, 0.08f);
        var bottom = V(0.46f, 0.92f);
        foreach (var end in new[] { top, bottom })
            b.Line(end.X, end.Y, nock, ny, 0.022f, (x, y, a, _) => b.G('|', x, y, 0.045f, Cream with { A = 0.9f }, Orient('|', a)));
        // the stave: thick at the grip (bound in leather), tapering to recurved tips; a lit inner edge
        var stave = Bez(top, V(0.88f, 0.18f), V(0.88f, 0.82f), bottom);
        b.Along(stave, 0.02f, (x, y, a, t) =>
        {
            float mid = MathF.Abs(t - 0.5f);
            if (mid < 0.07f) return;
            b.G('|', x - 0.014f, y, 0.04f, Sh(WoodLit, 0.5f), Orient('|', a));
        });
        b.Along(stave, 0.02f, (x, y, a, t) =>
        {
            float mid = MathF.Abs(t - 0.5f);
            if (mid < 0.07f) b.G('x', x, y, 0.075f, Sh(Leather, 0.25f));
            else b.G('|', x, y, 0.05f + 0.05f * (1 - 2 * mid), Sh(b.C, 0.2f - mid * 0.9f), Orient('|', a));
        });
        foreach (var (end, c1, tip) in new[] { (top, V(0.44f, 0.04f), V(0.52f, 0.025f)), (bottom, V(0.44f, 0.96f), V(0.52f, 0.975f)) })
            b.Along(Bez(end, c1, tip), 0.018f, (x, y, a, _) => b.G('|', x, y, 0.045f, Sh(b.C, -0.1f), Orient('|', a)));
        b.Shadow(0.55f, 0.96f, 0.3f);
    }

    private static void Springs(B b)
    {
        // steel wire wound as a tube: the near half of each turn lit along its top and shaded under, the far half thin and
        // dark; a flat mainspring lies in front. The coils breathe (their tops bounce most).
        Mainspring(b, 0.25f, 0.81f, 0.13f);
        Coil(b, 0.48f, 0.08f, 0.8f, 0.17f, 7, 0f);
        Coil(b, 0.81f, 0.42f, 0.84f, 0.1f, 5, 1.3f);
        b.Shadow(0.52f, 0.92f, 0.42f);
    }

    private static void Coil(B b, float cx, float top, float bottom, float r, float turns, float phase)
    {
        float h = bottom - top - 0.06f;
        Vector2 P(float t)
        {
            float a = t * turns * MathF.Tau;
            return V(cx + MathF.Cos(a) * r, top + 0.03f + t * h + MathF.Sin(a) * r * 0.3f);
        }
        const Anim an = Anim.Bob | Anim.Sheen;
        for (int pass = 0; pass < 2; pass++)
            b.Along(P, 0.015f, (x, y, ang, t) =>
            {
                float a = t * turns * MathF.Tau;
                bool near = MathF.Sin(a) > 0;
                if (near != (pass == 0)) return;
                float bob = 0.03f * (1 - t);
                if (near)
                {
                    float l = 0.3f - MathF.Cos(a) * 0.45f;
                    b.G('-', x, y - 0.013f, 0.04f, Sh(b.C, l + 0.55f), ang, an, phase, 5f, bob);
                    b.G('=', x, y, 0.07f, Sh(b.C, l), ang, an, phase, 5f, bob);
                    b.G('-', x, y + 0.014f, 0.045f, Sh(b.C, l - 0.9f), ang, an, phase, 5f, bob);
                }
                else b.G('-', x, y, 0.05f, Sh(b.C, -0.65f) with { A = 0.8f }, ang, an, phase, 5f, bob);
            });
    }

    private static void Mainspring(B b, float cx, float cy, float r)
    {
        b.Along(t =>
        {
            float a = t * MathF.Tau * 3.5f, rr = r * (0.15f + 0.85f * t);
            return V(cx + MathF.Cos(a) * rr, cy + MathF.Sin(a) * rr * 0.45f);
        }, 0.015f, (x, y, ang, _) =>
        {
            float l = Sphere((x - cx) / r * 0.8f, (y - cy) / (r * 0.45f) * 0.8f);
            b.G('-', x, y - 0.008f, 0.035f, Sh(b.C, l + 0.6f), ang, Anim.Sheen);
            b.G('=', x, y, 0.055f, Sh(b.C, l), ang, Anim.Sheen);
        });
        b.Along(Bez(V(cx + r, cy), V(cx + r * 1.3f, cy - 0.02f), V(cx + r * 1.25f, cy - 0.06f)), 0.015f,
            (x, y, ang, _) => b.G('=', x, y, 0.055f, Sh(b.C, 0.2f), ang, Anim.Sheen));
    }

    private static void PaperStack(B b)
    {
        // a ream fanned like a hand of cards: each sheet crisp at its edges with a smooth ruled grain, the top one written,
        // its corner folded back
        Sheet(b, 0.55f, 0.47f, 0.46f, 0.6f, 0.16f, true, true);
        Sheet(b, 0.5f, 0.5f, 0.46f, 0.6f, -0.02f, false, false);
        Sheet(b, 0.45f, 0.53f, 0.46f, 0.6f, -0.2f, false, false);
        Sheet(b, 0.41f, 0.56f, 0.46f, 0.6f, -0.38f, false, false);
        b.Shadow(0.5f, 0.93f, 0.4f);
    }

    private static void Sheet(B b, float cx, float cy, float w, float h, float ang, bool text, bool fold)
    {
        float cs = MathF.Cos(ang), sn = MathF.Sin(ang);
        Vector2 W(float u, float v) => V(cx + u * cs - v * sn, cy + u * sn + v * cs);
        float hw = w / 2, hh = h / 2, f = fold ? 0.12f : 0;
        if (fold)
        {
            // the folded corner: the back of the sheet, shaded, lying over the face
            var f0 = W(hw, hh - f);
            var f1 = W(hw - f, hh);
            var f2 = W(hw - f * 1.05f, hh - f * 1.05f);
            float[] tri = [f0.X, f0.Y, f1.X, f1.Y, f2.X, f2.Y];
            Edges(b, tri, Paper, true, 0.04f, 0.016f, -0.1f);
            b.Fill(new Poly(-0.3f, tri), 0.018f, (x, y, l) => b.G('=', x, y, 0.04f, Sh(Paper, -0.3f + b.R(-0.04f, 0.04f)), ang + 0.79f), 0.1f);
        }
        var c0 = W(-hw, -hh);
        var c1 = W(hw, -hh);
        var c3 = W(-hw, hh);
        float[] outline;
        if (fold)
        {
            var c2a = W(hw, hh - f);
            var c2b = W(hw - f, hh);
            outline = [c0.X, c0.Y, c1.X, c1.Y, c2a.X, c2a.Y, c2b.X, c2b.Y, c3.X, c3.Y];
        }
        else
        {
            var c2 = W(hw, hh);
            outline = [c0.X, c0.Y, c1.X, c1.Y, c2.X, c2.Y, c3.X, c3.Y];
        }
        Edges(b, outline, Paper, true, 0.045f, 0.018f, 0.25f);
        const float step = 0.022f, row = 0.046f;
        for (float v = -hh + step * 0.8f; v < hh - step * 0.4f; v += step * 0.9f)
        for (float u = -hw + step * 0.8f; u < hw - step * 0.4f; u += step)
        {
            if (fold && u + v > hw + hh - f - 0.012f) continue;
            var p = W(u, v);
            if (b.Hidden(p.X, p.Y)) continue;
            float l = 0.3f - u / w * 0.35f - v / h * 0.45f;
            float r = (v + hh - 0.07f) / row;
            int line = (int)MathF.Floor(r);
            float k = r - line;
            uint hsh = (uint)(line * 2654435761u);
            float end = hw - 0.06f - hsh % 100 / 100f * w * 0.35f;
            bool ink = text && line >= 0 && v < hh - 0.07f && k > 0.35f && k < 0.75f && u > -hw + 0.06f && u < end;
            if (ink) b.G(b.Pick("~mnw"), p.X, p.Y, 0.045f, Ink.Lerp(Paper, 0.2f), ang);
            else b.G('=', p.X, p.Y, 0.045f, Sh(Paper, l + b.R(-0.04f, 0.04f)), ang);
        }
        b.Mask(new Poly(0, outline));
    }

    private static void Excavator(B b)
    {
        // a crawler with a cutter wheel on a boom: teeth turning into the rock, chips flying, smoke from the stack, the
        // cab's window lit, plated body edged crisp, hazard stripes at its foot, treads round their road wheels
        var body = b.C;
        b.Particles(6, 0.86f, 0.94f, 0.36f, 0.1f, 0.4f, ".,'*", Sh(Rock, 0.4f), 0.06f, 1.2f, 0.5f);
        b.Particles(4, 0.42f, 0.46f, 0.2f, -0.04f, -0.18f, "o°~", Smoke with { A = 0.6f }, 0.08f, 0.45f);
        Gear(b, 0.8f, 0.3f, 0.14f, 10, Iron, 3.2f);
        float[] boom = [0.5f, 0.45f, 0.76f, 0.25f, 0.82f, 0.34f, 0.56f, 0.55f];
        Edges(b, boom, body, true, 0.05f, 0.02f, 0.3f);
        b.Fill(new Poly(0, boom, -0.4f, 0.4f), 0.024f, Plate(b, body, "=", 0.06f, -0.65f), 0.05f);
        b.Line(0.5f, 0.62f, 0.7f, 0.41f, 0.02f, (x, y, a, t) => b.G(t < 0.55f ? '=' : '-', x, y, t < 0.55f ? 0.07f : 0.05f, Sh(t < 0.55f ? IronDark.Lightened(0.2f) : Glass, 0.3f), a, Anim.Sheen));
        // the cab, its window lit
        var lamp = Hex(0xffd070);
        b.Glow(0.25f, 0.37f, 0.1f, lamp);
        b.Fill(new Poly(0.4f, [0.17f, 0.32f, 0.31f, 0.32f, 0.31f, 0.41f, 0.17f, 0.41f]), 0.02f, (x, y, l) => b.G(b.Pick(":·"), x, y, 0.05f, lamp.Lerp(Colors.White, 0.25f)), 0.1f);
        Box3(b, 0.14f, 0.29f, 0.2f, 0.17f, 0.08f, Plate(b, body), Plate(b, body, "=#"), Plate(b, body.Darkened(0.35f), "#"), 0.024f, body, 0.08f);
        b.Fill(new Cyl(0.22f, 0.46f, 0.44f, 0.022f, true), 0.018f, Plate(b, IronDark.Lightened(0.15f), "|="), 0.05f);
        // the body: hazard stripes along its foot, rivets, plates
        b.Line(0.09f, 0.69f, 0.57f, 0.69f, 0.024f, (x, y, _, t) => b.G('/', x, y, 0.06f, ((int)(t * 14) & 1) == 0 ? Hex(0xf0c030) : IronDark));
        foreach (float x in new[] { 0.12f, 0.33f, 0.54f }) b.G('o', x, 0.5f, 0.04f, Sh(body, 0.55f));
        Box3(b, 0.08f, 0.46f, 0.5f, 0.26f, 0.12f, Plate(b, body), Plate(b, body, "=#"), Plate(b, body.Darkened(0.35f), "#"), 0.024f, body, 0.08f);
        // the tracks: road wheels inside a loop of treads
        foreach (float x in new[] { 0.14f, 0.27f, 0.4f, 0.53f })
        {
            b.G('+', x, 0.82f, 0.06f, Sh(Iron, 0.3f), 0, Anim.Spin | Anim.Sheen, 0, 3f, x, 0.82f);
            b.G('O', x, 0.82f, 0.11f, Sh(Iron, 0.1f), 0, Anim.Sheen);
        }
        b.Along(Stadium(0.335f, 0.82f, 0.2f, 0.075f), 0.022f, (x, y, a, _) => b.G('=', x, y, 0.06f, Sh(IronDark.Lightened(0.15f), 0.6f - (y - 0.745f) * 6), a));
        b.Fill(new Fn(0.06f, 0.74f, 0.61f, 0.9f, (x, y) =>
        {
            float dx = MathF.Abs(x - 0.335f) - 0.2f, dy = y - 0.82f;
            return MathF.Abs(dy) <= 0.075f && (dx <= 0 || dx * dx + dy * dy <= 0.075f * 0.075f);
        }), 0.024f, Plate(b, IronDark.Darkened(0.2f), "-", 0.05f, 0, 0.05f, Anim.None), 0.05f);
        b.Fill(new Ell(0.88f, 0.87f, 0.1f, 0.05f), 0.024f, Rocky(b, Rock, 0.06f));
        b.Shadow(0.47f, 0.94f, 0.46f);
    }

    private static void SteamEngine(B b)
    {
        // a boiler on its bed: steam from the stack, the flywheel turning, the rod from the piston, the firebox's grate aglow
        b.Particles(6, 0.17f, 0.23f, 0.08f, 0.06f, -0.3f, "oO°", Steam with { A = 0.75f }, 0.1f, 0.5f, 0.5f);
        Gear(b, 0.76f, 0.48f, 0.19f, 0, Iron, 1.6f);
        b.Line(0.55f, 0.46f, 0.76f, 0.48f, 0.02f, (x, y, a, _) => b.G('=', x, y, 0.06f, Sh(Iron, 0.5f), a, Anim.Sheen));
        Box3(b, 0.47f, 0.4f, 0.09f, 0.12f, 0.06f, Plate(b, Brass), Plate(b, Brass, "=#"), Plate(b, Brass.Darkened(0.4f), "#"), 0.02f, Brass, 0.08f);
        // the firebox door under the boiler, its grate bars aglow
        b.Glow(0.3f, 0.66f, 0.1f, Fire, true);
        for (int i = 0; i < 4; i++) b.G('|', 0.24f + i * 0.04f, 0.66f, 0.07f, IronDark.Lightened(0.3f));
        b.Fill(new Poly(0.6f, [0.22f, 0.62f, 0.38f, 0.62f, 0.38f, 0.7f, 0.22f, 0.7f]), 0.018f,
            (x, y, l) => b.G(b.Pick("*'."), x, y, 0.05f, Ember, 0, Anim.Flicker, x * 30, 8f), 0.1f);
        Edges(b, [0.21f, 0.61f, 0.39f, 0.61f, 0.39f, 0.71f, 0.21f, 0.71f], IronDark.Lightened(0.35f), true, 0.045f, 0.018f, 0f);
        // the stack and its cap
        b.Fill(new Ell(0.2f, 0.13f, 0.05f, 0.018f, 0.4f), 0.014f, Plate(b, IronDark.Lightened(0.35f)), 0.05f);
        b.Fill(new Cyl(0.13f, 0.32f, 0.2f, 0.034f, true), 0.018f, Plate(b, IronDark.Lightened(0.15f), "|="), 0.05f);
        // the boiler: a riveted drum lying on the bed, bands round it, its end cap lit
        foreach (float x in new[] { 0.2f, 0.32f, 0.44f })
            b.Line(x, 0.32f, x, 0.59f, 0.022f, (px, py, _, _) => b.G('o', px, py, 0.038f, Sh(Brass, 0.5f - (py - 0.32f) * 3)));
        b.Line(0.1f, 0.3f, 0.52f, 0.3f, 0.02f, (x, y, a, _) => b.G('-', x, y, 0.05f, Sh(b.C, 0.8f), a));
        b.Line(0.1f, 0.6f, 0.52f, 0.6f, 0.02f, (x, y, a, _) => b.G('-', x, y, 0.05f, Sh(b.C, -0.7f), a));
        b.Arc(0.1f, 0.45f, 0.05f, 0.15f, 0, MathF.Tau, 0.02f, (x, y, a, _) => b.G('|', x, y, 0.045f, Sh(b.C, 0.6f), Orient('|', a)));
        b.Fill(new Ell(0.1f, 0.45f, 0.05f, 0.15f, 0.3f), 0.02f, Plate(b, b.C, "o", 0.04f), 0.05f);
        b.Fill(new Cyl(0.1f, 0.52f, 0.45f, 0.15f), 0.024f, Plate(b, b.C, "=", 0.065f), 0.06f);
        // the bed: stone under an iron frame
        Box3(b, 0.06f, 0.72f, 0.8f, 0.08f, 0.12f, Plate(b, Rock, "#="), Plate(b, Rock.Darkened(0.1f), "#"), Plate(b, Rock.Darkened(0.4f), "#"), 0.022f, Rock, 0.08f);
        b.Shadow(0.47f, 0.9f, 0.46f);
    }

    private static void Wagon(B b)
    {
        // a steam wagon hauling crates: its lamp lit, the stack puffing, two crates braced on a bed of boards, wheels turning
        b.Particles(5, 0.72f, 0.76f, 0.2f, -0.1f, -0.2f, "oO°", Steam with { A = 0.7f }, 0.09f, 0.5f);
        b.Glow(0.93f, 0.55f, 0.1f, GoldLit, true);
        b.G('*', 0.93f, 0.55f, 0.08f, GoldLit, 0, Anim.Pulse, 0, 3f);
        foreach (float cx in new[] { 0.26f, 0.74f }) Wheel(b, cx, 0.77f, 0.13f, 2.6f);
        // the cab at the front, its window, the stack
        b.Fill(new Poly(0.4f, [0.7f, 0.43f, 0.84f, 0.43f, 0.84f, 0.51f, 0.7f, 0.51f]), 0.02f, (x, y, l) => b.G(b.Pick(":·"), x, y, 0.05f, Glass), 0.1f);
        b.Fill(new Cyl(0.22f, 0.4f, 0.74f, 0.028f, true), 0.018f, Plate(b, IronDark.Lightened(0.15f), "|="), 0.05f);
        Box3(b, 0.66f, 0.4f, 0.24f, 0.26f, 0.1f, Plate(b, b.C), Plate(b, b.C, "=#"), Plate(b, b.C.Darkened(0.35f), "#"), 0.022f, b.C, 0.08f);
        Crate(b, 0.12f, 0.36f, 0.22f, 0.2f, 0.1f);
        Crate(b, 0.38f, 0.42f, 0.2f, 0.14f, 0.1f);
        Box3(b, 0.08f, 0.56f, 0.58f, 0.1f, 0.16f, Grain(b, Wood, 0, "=-", 0.055f), Grain(b, Wood, 0, "=-", 0.055f), Plate(b, WoodDark, "#"), 0.022f, WoodLit);
        b.Line(0.08f, 0.69f, 0.9f, 0.69f, 0.022f, (x, y, a, _) => b.G('=', x, y, 0.06f, Sh(IronDark, 0.2f), a));
        b.Shadow(0.5f, 0.93f, 0.46f);
    }

    private static void PowerArmour(B b)
    {
        // a suit in plates: each piece edged and banded, joints dark between them, the visor and the chest core lit
        var cyan = Hex(0x60e0ff);
        var c = b.C;
        var joint = IronDark.Lightened(0.2f);
        b.Glow(0.5f, 0.35f, 0.22f, cyan, true);
        b.Particles(3, 0.27f, 0.31f, 0.2f, -0.05f, -0.16f, "~°", Steam with { A = 0.6f }, 0.07f, 0.6f);
        b.Particles(3, 0.69f, 0.73f, 0.2f, 0.05f, -0.16f, "~°", Steam with { A = 0.6f }, 0.07f, 0.6f);
        b.Line(0.445f, 0.155f, 0.555f, 0.155f, 0.018f, (x, y, _, _) => b.G('=', x, y, 0.055f, cyan, 0, Anim.Pulse, 0, 2.5f));
        b.G('☼', 0.5f, 0.35f, 0.1f, cyan, 0, Anim.Pulse, 0, 2.5f);
        b.Arc(0.5f, 0.35f, 0.06f, 0.06f, 0, MathF.Tau, 0.02f, (x, y, _, _) => b.G('o', x, y, 0.035f, Sh(Iron, 0.4f)));
        // the helmet
        b.Arc(0.5f, 0.15f, 0.08f, 0.085f, 0, MathF.Tau, 0.018f, (x, y, a, _) =>
            b.G('-', x, y, 0.045f, Sh(c, Sphere((x - 0.5f) / 0.08f, (y - 0.15f) / 0.085f) * 0.8f + 0.2f), a));
        b.Fill(new Ell(0.5f, 0.15f, 0.08f, 0.085f), 0.02f, Plate(b, c, "=", 0.05f), 0.05f);
        // forearms (gauntlets) and upper arms, elbows between
        foreach (int s in new[] { -1, 1 })
        {
            float ax = 0.5f + s * 0.25f;
            Capsule(b, ax + s * 0.01f, 0.53f, 0.71f, 0.058f, c);
            b.G('o', ax, 0.505f, 0.07f, joint);
            Capsule(b, ax, 0.33f, 0.49f, 0.045f, c.Darkened(0.1f));
        }
        // the pauldrons: domes over the shoulders, a dark rim under each
        foreach (int s in new[] { -1, 1 })
        {
            float px = 0.5f + s * 0.2f;
            b.Arc(px, 0.29f, 0.1f, 0.07f, MathF.PI, MathF.Tau, 0.018f, (x, y, a, _) => b.G('-', x, y, 0.045f, Sh(c, 0.75f), a));
            b.Line(px - 0.1f, 0.295f, px + 0.1f, 0.295f, 0.018f, (x, y, a, _) => b.G('=', x, y, 0.05f, Sh(c, -0.55f), a));
            b.Fill(new Fn(px - 0.1f, 0.22f, px + 0.1f, 0.3f, (x, y) => y < 0.29f && Sq((x - px) / 0.1f) + Sq((y - 0.29f) / 0.07f) <= 1,
                (x, y) => Sphere((x - px) / 0.1f, (y - 0.29f) / 0.07f)), 0.02f, Plate(b, c, "=", 0.055f), 0.05f);
        }
        // the chest, the bands of the belly, the hips in mail
        float[] chest = [0.34f, 0.24f, 0.66f, 0.24f, 0.62f, 0.48f, 0.38f, 0.48f];
        Edges(b, chest, c, true, 0.045f, 0.018f, 0.2f);
        b.Fill(new Poly(0.1f, chest, -0.9f, -0.5f), 0.022f, Plate(b, c, "=", 0.055f), 0.05f);
        for (int i = 0; i < 2; i++)
        {
            float y = 0.51f + i * 0.042f;
            b.Line(0.4f, y, 0.6f, y, 0.02f, (x, yy, _, _) => b.G('=', x, yy, 0.06f, Sh(c, 0.15f - i * 0.25f - (x - 0.4f) * 1.5f), 0, Anim.Sheen));
        }
        // the legs: shins in front of the knees, thighs behind; boots
        foreach (int s in new[] { -1, 1 })
        {
            float lx = 0.5f + s * 0.09f;
            b.Line(lx - 0.065f, 0.935f, lx + 0.065f + s * 0.02f, 0.935f, 0.018f, (x, y, a, _) => b.G('=', x, y, 0.06f, Sh(joint, 0.3f), a));
            Capsule(b, lx, 0.78f, 0.92f, 0.06f, c);
            b.G('O', lx, 0.755f, 0.08f, joint);
            Capsule(b, lx, 0.6f, 0.735f, 0.055f, c.Darkened(0.1f));
        }
        b.Fill(new Poly(-0.2f, [0.37f, 0.58f, 0.63f, 0.58f, 0.6f, 0.64f, 0.4f, 0.64f]), 0.022f, Glyphs(b, "8", joint, 0.05f, 0.05f));
        b.Shadow(0.5f, 0.96f, 0.3f);
    }
}
