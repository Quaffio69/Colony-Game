using System;
using System.Collections.Generic;
using Godot;

namespace ColonyGame.Stations;

/// <summary>
/// Authors station models in code, in the redesign's own terms (the <c>Kit</c> of
/// docs/design/station-redesign/reference/station_models.js): primitives placed by their foot (y is the bottom),
/// extruded slabs in the race shape language, painted props and glows, and the race helpers (a dwarven stepped plinth,
/// an alien hover pad, a kaijin dais, benches, lamp posts). The lanterns, crates and tool racks
/// (<see cref="AuxModels"/>) are built with it, so they come out as the same <see cref="SNode"/> trees as the stations.
/// </summary>
public sealed class StationKit
{
    public readonly string Race;
    public readonly SNode Root = new();
    private SNode _cur;

    public StationKit(string race)
    {
        Race = race;
        _cur = Root;
    }

    public bool Dwarves => Race is not ("aliens" or "kaijin");
    public bool Aliens => Race == "aliens";
    public bool Kaijin => Race == "kaijin";

    /// <summary>The race's pick: dwarves, aliens, kaijin.</summary>
    public T RW<T>(T dwarves, T aliens, T kaijin) => Aliens ? aliens : Kaijin ? kaijin : dwarves;

    /// <summary>A slot's colour as a sprite key's suffix ("#ff8a2a").</summary>
    public string Col(string slot) => "#" + StationData.Slot(Race, slot).Color.ToHtml(false).ToLowerInvariant();

    private SNode Put(SNode n, float x, float y, float z)
    {
        n.Pos = new Vector3(x, y, z);
        _cur.Add(n);
        return n;
    }

    private SNode Mesh(MeshDesc m, string slot, float x, float y, float z) => Put(new SNode { Mesh = m, Mats = [slot] }, x, y, z);

    public static SNode Turn(SNode n, float rx, float ry = 0, float rz = 0)
    {
        n.Rot = new Quaternion(Basis.FromEuler(new Vector3(rx, ry, rz), EulerOrder.Xyz));
        return n;
    }

    public static SNode Scaled(SNode n, float x, float y, float z)
    {
        n.Scale = new Vector3(x, y, z);
        return n;
    }

    public SNode Box(float w, float h, float d, string s, float x = 0, float y = 0, float z = 0) =>
        Mesh(new MeshDesc { Type = "box", Size = new Vector3(w, h, d) }, s, x, y + h / 2, z);

    public SNode Cyl(float rt, float rb, float h, string s, float x = 0, float y = 0, float z = 0, int seg = 14, bool open = false, float ts = 0) =>
        Mesh(new MeshDesc { Type = "cyl", Rt = rt, Rb = rb, H = h, Seg = seg, Open = open, Ts = ts }, s, x, y + h / 2, z);

    /// <summary>A rod of length <paramref name="len"/> centred on (x, y, z), along <paramref name="axis"/>.</summary>
    public SNode Rod(float r, float len, string s, float x, float y, float z, char axis = 'x', int seg = 12)
    {
        var n = Cyl(r, r, len, s, x, y - len / 2, z, seg);
        if (axis == 'x') Turn(n, 0, 0, Mathf.Pi / 2);
        if (axis == 'z') Turn(n, Mathf.Pi / 2);
        return n;
    }

    public SNode Sph(float r, string s, float x, float y, float z, int ws = 14, int hs = 9, float ts = 0, float tl = Mathf.Pi) =>
        Mesh(new MeshDesc { Type = "sphere", R = r, Ws = ws, Hs = hs, Ts = ts, Tl = tl }, s, x, y, z);

    /// <summary>A ring in the XY plane (turn it to lie flat).</summary>
    public SNode Tor(float R, float r, string s, float x, float y, float z, float arc = Mathf.Tau, int seg = 24) =>
        Mesh(new MeshDesc { Type = "torus", R = R, Rt = r, Rs = 6, TSeg = seg, Arc = arc }, s, x, y, z);

    public SNode Lump(float r, string s, float x, float y, float z) =>
        Turn(Mesh(new MeshDesc { Type = "dodeca", R = r }, s, x, y, z), x * 7, z * 5, x + z);

    public SNode Octa(float r, string s, float x, float y, float z) => Mesh(new MeshDesc { Type = "octa", R = r }, s, x, y, z);

    public SNode Lathe(Vector2[] pts, string s, float x, float y, float z, int seg = 16) =>
        Mesh(new MeshDesc { Type = "lathe", Pts = pts, Seg = seg }, s, x, y, z);

    /// <summary>
    /// An extruded floor shape <paramref name="w"/> by <paramref name="d"/>, <paramref name="h"/> tall from y: oct, circle,
    /// stadium, round, pent, hex, trap or rect. A bevel rounds its edge; <paramref name="hole"/> cuts a same-shaped hole.
    /// </summary>
    public SNode Slab(string t, float w, float d, float h, string s, float x = 0, float y = 0, float z = 0, float bevel = 0, Vector2? hole = null)
    {
        float b = Mathf.Min(bevel, Mathf.Min(h / 2.2f, Mathf.Min(w, d) / 4));
        var m = new MeshDesc { Type = "slab", H = h, Bevel = b, Outline = Shape(t, w - 2 * b, d - 2 * b), Hole = hole is { } hl ? Shape(t, hl.X, hl.Y, 48) : null };
        return Mesh(m, s, x, y, z);
    }

    /// <summary>A rim: a slab with a hole leaving walls <paramref name="th"/> thick.</summary>
    public SNode Band(string t, float w, float d, float h, string s, float x, float y, float z, float th = 0.02f) =>
        Slab(t, w, d, h, s, x, y, z, 0, new Vector2(w - 2 * th, d - 2 * th));

    public SNode Grp(float x = 0, float y = 0, float z = 0, float rotY = 0)
    {
        var g = Put(new SNode(), x, y, z);
        if (rotY != 0) Turn(g, 0, rotY);
        return g;
    }

    public SNode Into(SNode g, Action f)
    {
        var prev = _cur;
        _cur = g;
        f();
        _cur = prev;
        return g;
    }

    public static SNode Act(SNode n)
    {
        n.Active = true;
        return n;
    }

    public static SNode Spin(SNode n, int axis, float speed)
    {
        n.SpinAxis = axis;
        n.SpinSpeed = speed;
        return n;
    }

    /// <summary>An fx billboard ("glow", "flame"...) in a colour; additive unless <paramref name="add"/> is false; shown only while worked unless <paramref name="always"/>.</summary>
    public void Sprite(string type, string color, float x, float y, float z, float w, float h, float opacity = 1, float flicker = 0, bool add = true, bool always = true)
    {
        string key = type + color;
        if (!StationBuilder.HasSprite(key)) return;
        var n = Put(new SNode { Sprite = new SpriteDesc { Tex = key, W = w, H = h, Opacity = opacity, Flicker = flicker, Add = add } }, x, y, z);
        n.Active = !always;
    }

    /// <summary>
    /// A painted prop <paramref name="h"/> tall standing at (x, y, z), or hanging from it; <paramref name="c"/> picks a
    /// tinted variant ("#a8322a"), <paramref name="glow"/> adds a lit halo (lamps).
    /// </summary>
    public void Prop(string t, float x, float y, float z, float h, bool hang = false, string? c = null, string? glow = null)
    {
        string key = "P" + t + (c ?? "");
        if (!StationBuilder.HasSprite(key)) key = "P" + t;
        if (!StationBuilder.HasSprite(key)) return;
        float w = h * StationBuilder.Aspect(key);
        bool soft = t == "cloud"; // clouds blend; every other prop is cut out
        Put(new SNode { Sprite = new SpriteDesc { Tex = key, W = w, H = h, Anchor = new Vector2(0.5f, hang ? 1 : 0), Cutout = !soft } }, x, y, z);
        if (glow != null) Sprite("glow", glow, x, y + (hang ? -h * 0.5f : h * 0.5f), z, h * 1.5f, h * 1.5f, 0.55f);
    }

    public void Light(float x, float y, float z, string color, float energy = 1, float range = 2.5f, bool always = true) =>
        Put(new SNode { Light = new LightDesc { Color = Color.FromHtml(color), Energy = energy, Range = range, Always = always } }, x, y, z);

    // ---- The race shape language (shapeOf in the reference) ----------------------------------------------

    /// <summary>A shape's outline in XZ (closed: the first point repeats), as the reference extrudes it (its y is −z).</summary>
    public static Vector2[] Shape(string t, float w, float d, int arcSegs = 24)
    {
        float hw = w / 2, hd = d / 2;
        var pts = new List<Vector2>();
        switch (t)
        {
            case "circle":
                for (int i = 0; i < arcSegs; i++)
                {
                    float a = Mathf.Tau * i / arcSegs;
                    pts.Add(new Vector2(hw * Mathf.Cos(a), hd * Mathf.Sin(a)));
                }
                break;
            case "stadium" or "round":
            {
                float r = Mathf.Max(0.001f, t == "stadium" ? Mathf.Min(hw, hd) - 0.0005f : Mathf.Min(hw, hd) * 0.4f);
                int seg = Math.Max(3, arcSegs / 6);
                void Arc(float cx, float cy, float a0)
                {
                    for (int i = 0; i <= seg; i++)
                    {
                        float a = a0 + Mathf.Pi / 2 * i / seg;
                        pts.Add(new Vector2(cx + r * Mathf.Cos(a), cy + r * Mathf.Sin(a)));
                    }
                }
                Arc(hw - r, -hd + r, -Mathf.Pi / 2);
                Arc(hw - r, hd - r, 0);
                Arc(-hw + r, hd - r, Mathf.Pi / 2);
                Arc(-hw + r, -hd + r, Mathf.Pi);
                break;
            }
            case "oct":
            {
                float c = Mathf.Min(hw, hd) * 0.38f;
                pts.AddRange([new(-hw + c, -hd), new(hw - c, -hd), new(hw, -hd + c), new(hw, hd - c), new(hw - c, hd), new(-hw + c, hd), new(-hw, hd - c), new(-hw, -hd + c)]);
                break;
            }
            default:
            {
                Vector2[] raw = t switch
                {
                    "pent" => [new(0, 1), new(Mathf.Sin(Mathf.Tau / 5), Mathf.Cos(Mathf.Tau / 5)), new(Mathf.Sin(2 * Mathf.Tau / 5), Mathf.Cos(2 * Mathf.Tau / 5)),
                        new(Mathf.Sin(3 * Mathf.Tau / 5), Mathf.Cos(3 * Mathf.Tau / 5)), new(Mathf.Sin(4 * Mathf.Tau / 5), Mathf.Cos(4 * Mathf.Tau / 5))],
                    "hex" => [new(1, 0), new(0.5f, 0.866f), new(-0.5f, 0.866f), new(-1, 0), new(-0.5f, -0.866f), new(0.5f, -0.866f)],
                    "trap" => [new(-1, -1), new(1, -1), new(0.62f, 1), new(-0.62f, 1)],
                    _ => [new(-1, -1), new(1, -1), new(1, 1), new(-1, 1)],
                };
                float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
                foreach (var p in raw) (x0, x1, y0, y1) = (Mathf.Min(x0, p.X), Mathf.Max(x1, p.X), Mathf.Min(y0, p.Y), Mathf.Max(y1, p.Y));
                foreach (var p in raw) pts.Add(new Vector2(((p.X - x0) / (x1 - x0) - 0.5f) * w, ((p.Y - y0) / (y1 - y0) - 0.5f) * d));
                break;
            }
        }
        // The reference draws the shape in XY and turns it to lie flat, so its y becomes −z.
        for (int i = 0; i < pts.Count; i++) pts[i] = new Vector2(pts[i].X, -pts[i].Y);
        pts.Add(pts[0]);
        return pts.ToArray();
    }

    // ---- Race helpers (as in the reference) --------------------------------------------------------------

    public string Shape() => RW("oct", "circle", "pent");

    /// <summary>A dwarven stepped octagonal plinth of <paramref name="lv"/> tiers with a rune band (always lit here: no machine to work). Returns its top.</summary>
    public float Plinth(float w, float d, float x, float z, int lv = 2)
    {
        float[] hs = [0.08f, 0.07f, 0.06f];
        float y = 0;
        for (int i = 0; i < lv; i++)
        {
            Slab("oct", w - i * 0.16f, d - i * 0.16f, hs[i], i % 2 == 1 ? "stone" : "darkstone", x, y, z, 0.012f);
            y += hs[i];
        }
        float ww = w - (lv - 1) * 0.16f, dd = d - (lv - 1) * 0.16f;
        Band("oct", ww + 0.012f, dd + 0.012f, 0.014f, "rune", x, y - 0.035f, z, 0.012f);
        return y;
    }

    /// <summary>An alien hover pad with a glowing rim (<paramref name="rim"/> slot). Returns its top.</summary>
    public float Hover(string t, float w, float d, float x, float z, string rim = "rune")
    {
        Slab(t, w * 0.86f, d * 0.86f, 0.04f, "darkmetal", x, 0, z);
        Slab(t, w * 0.93f, d * 0.93f, 0.012f, rim, x, 0.038f, z);
        Slab(t, w, d, 0.05f, "wood", x, 0.05f, z, 0.018f);
        return 0.1f;
    }

    /// <summary>A kaijin dais: stone and coral tiers, each with a black-lacquer lip. Returns its top.</summary>
    public float Dais(float w, float d, float x, float z, int lv = 2, string t = "pent")
    {
        float y = 0;
        float[] hs = [0.07f, 0.06f, 0.05f];
        for (int i = 0; i < lv; i++)
        {
            float ww = w - i * 0.24f, dd = d - i * 0.2f;
            Slab(t, ww, dd, hs[i], i % 2 == 1 ? "brick" : "stone", x, y, z, 0.01f);
            Slab(t, ww + 0.05f, dd + 0.05f, 0.026f, "darkwood", x, y + hs[i] - 0.018f, z);
            y += hs[i] + 0.008f;
        }
        return y;
    }

    /// <summary>The race's base under a whole build: plinth, hover pad or dais. Returns its top.</summary>
    public float Base(float w, float d, float x, float z, int lv = 2) =>
        Aliens ? Hover(w / d > 1.5f ? "stadium" : "circle", w, d, x, z) : Kaijin ? Dais(w, d, x, z, lv, w / d > 1.4f ? "trap" : "pent") : Plinth(w, d, x, z, lv);

    /// <summary>A work bench <paramref name="w"/> by <paramref name="d"/>, its top at <paramref name="h"/> (kaijin benches sit lower). Returns its top.</summary>
    public float Bench(float w, float d, float x, float z, float h = 0.45f, float y0 = 0)
    {
        if (Dwarves)
        {
            float lw = Mathf.Min(0.3f, w * 0.2f);
            Slab("oct", w, d, 0.08f, "wood", x, y0 + h - 0.08f, z, 0.015f);
            foreach (int s in new[] { -1, 1 }) Slab("oct", lw, d * 0.8f, h - 0.08f, "stone", x + s * (w / 2 - lw / 2 - 0.05f), y0, z, 0.012f);
            return y0 + h;
        }
        if (Aliens)
        {
            string t = w / d > 1.5f ? "stadium" : "circle";
            Slab(t, w * 0.6f, d * 0.6f, 0.04f, "darkmetal", x, y0, z);
            Slab(t, w * 0.42f, Mathf.Min(0.24f, d * 0.4f), h - 0.1f, "darkwood", x, y0 + 0.04f, z, 0.04f);
            Slab(t, w, d, 0.07f, "wood", x, y0 + h - 0.07f, z, 0.025f);
            Band(t, w + 0.02f, d + 0.02f, 0.012f, "rune", x, y0 + h - 0.045f, z, 0.012f);
            return y0 + h;
        }
        h *= 0.78f;
        Slab("trap", w, d, 0.05f, "darkwood", x, y0 + h - 0.05f, z, 0.01f);
        Slab("trap", w + 0.05f, d + 0.05f, 0.014f, "brass", x, y0 + h - 0.064f, z);
        var legs = Shape("trap", w - 0.12f, d - 0.1f);
        for (int i = 0; i < legs.Length - 1; i++) Box(0.05f, h - 0.064f, 0.05f, "wood", x + legs[i].X, y0, z + legs[i].Y);
        return y0 + h;
    }

    /// <summary>A kaijin hip roof over <paramref name="w"/> by <paramref name="d"/> at y: a black-lacquer eave, a low pyramid, a gold ridge.</summary>
    public void Roof(float w, float d, float x, float y, float z)
    {
        Slab("rect", w + 0.08f, d + 0.08f, 0.025f, "darkwood", x, y, z);
        var p = Cyl(0.02f, 0.72f, 0.13f, "darkwood", x, y + 0.025f, z, 4, false, Mathf.Pi / 4);
        Scaled(p, (w + 0.06f) / 1.02f, 1, (d + 0.06f) / 1.02f);
        Box(w * 0.45f, 0.03f, 0.04f, "brass", x, y + 0.14f, z);
        Sph(0.025f, "brass", x, y + 0.18f, z, 8, 6);
    }
}
