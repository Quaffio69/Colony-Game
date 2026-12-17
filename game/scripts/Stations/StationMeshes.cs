using System;
using System.Collections.Generic;
using Godot;

namespace ColonyGame.Stations;

/// <summary>
/// Local geometry of one primitive, built to the three.js conventions the station data uses (HANDOFF §4): positions,
/// normals, UVs, a surface group per vertex (a log's side and two end caps) and triangles. Winding is left loose:
/// <see cref="StationBufs"/> turns every triangle to face its normals as Godot wants (clockwise fronts).
/// </summary>
public sealed class Geo
{
    public readonly List<Vector3> P = new();
    public readonly List<Vector3> N = new();
    public readonly List<Vector2> Uv = new();
    public readonly List<byte> G = new();
    public readonly List<int> I = new();
    /// <summary>Emit every triangle twice, once per side (open profiles: bowls, vases, partial domes, falling water).</summary>
    public bool TwoSided;
    public int Groups = 1;

    public int V(Vector3 p, Vector3 n, Vector2 uv = default, byte group = 0)
    {
        P.Add(p);
        N.Add(n);
        Uv.Add(uv);
        G.Add(group);
        return P.Count - 1;
    }

    public void T(int a, int b, int c)
    {
        I.Add(a);
        I.Add(b);
        I.Add(c);
    }

    public void Q(int a, int b, int c, int d)
    {
        T(a, b, c);
        T(a, c, d);
    }

    private static readonly Dictionary<string, Geo> s_cache = new();

    /// <summary>The geometry for a descriptor, cached by its JSON text (many parts repeat).</summary>
    public static Geo For(MeshDesc d)
    {
        string key = d.Key.Length > 0 ? d.Key : Describe(d);
        if (s_cache.TryGetValue(key, out var g)) return g;
        g = d.Type switch
        {
            "box" => Box(d.Size),
            "cyl" => Cyl(d.Rt, d.Rb, d.H, Math.Max(3, d.Seg), d.Open, d.Ts, d.Tl),
            "sphere" => Sphere(d.R, Math.Max(3, d.Ws), Math.Max(2, d.Hs), d.Ts, d.Tl),
            "torus" => Torus(d.R, d.Rt, Math.Max(3, d.Rs), Math.Max(3, d.TSeg), d.Arc),
            "lathe" => Lathe(d.Pts ?? [], Math.Max(3, d.Seg)),
            "tube" => Tube(d.Path ?? [], d.Rt, Math.Max(3, d.Rs)),
            "slab" => Slab(d.Outline ?? [], d.Hole, d.H, d.Bevel),
            "dodeca" => Dodeca(d.R),
            "octa" => Octa(d.R),
            "plane" => Plane(d.W, d.H),
            _ => Box(new Vector3(0.1f, 0.1f, 0.1f)),
        };
        s_cache[key] = g;
        return g;
    }

    /// <summary>A cache key for a descriptor authored in code (no JSON text).</summary>
    private static string Describe(MeshDesc d)
    {
        var s = new System.Text.StringBuilder(d.Type);
        void F(float f) => s.Append(',').Append(f.ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture));
        F(d.Size.X); F(d.Size.Y); F(d.Size.Z); F(d.Rt); F(d.Rb); F(d.H); F(d.Ts); F(d.Tl); F(d.R); F(d.Arc); F(d.W); F(d.Bevel);
        F(d.Seg); F(d.Ws); F(d.Hs); F(d.Rs); F(d.TSeg); F(d.Open ? 1 : 0);
        foreach (var p in d.Pts ?? []) { F(p.X); F(p.Y); }
        foreach (var p in d.Path ?? []) { F(p.X); F(p.Y); F(p.Z); }
        s.Append('|');
        foreach (var p in d.Outline ?? []) { F(p.X); F(p.Y); }
        s.Append('|');
        foreach (var p in d.Hole ?? []) { F(p.X); F(p.Y); }
        return s.ToString();
    }

    // ---- Primitives ---------------------------------------------------------------------------------------

    public static Geo Box(Vector3 size)
    {
        var g = new Geo();
        var h = size / 2;
        void Face(Vector3 n, Vector3 u, Vector3 v)
        {
            var c = n * h;
            var du = u * h;
            var dv = v * h;
            int a = g.V(c - du - dv, n, new Vector2(0, 1)), b = g.V(c + du - dv, n, new Vector2(1, 1));
            int cc = g.V(c + du + dv, n, new Vector2(1, 0)), d = g.V(c - du + dv, n, new Vector2(0, 0));
            g.Q(a, b, cc, d);
        }
        Face(Vector3.Right, Vector3.Back, Vector3.Up);
        Face(Vector3.Left, Vector3.Back, Vector3.Up);
        Face(Vector3.Up, Vector3.Right, Vector3.Back);
        Face(Vector3.Down, Vector3.Right, Vector3.Back);
        Face(Vector3.Back, Vector3.Right, Vector3.Up);
        Face(Vector3.Forward, Vector3.Right, Vector3.Up);
        return g;
    }

    /// <summary>Axis Y, centred; θ from <paramref name="ts"/> over <paramref name="tl"/>, x = r·sinθ, z = r·cosθ. Groups: 0 side, 1 top, 2 bottom.</summary>
    public static Geo Cyl(float rt, float rb, float h, int seg, bool open, float ts, float tl)
    {
        var g = new Geo { Groups = 3, TwoSided = open || tl < Mathf.Tau - 0.01f };
        float slope = h > 0 ? (rb - rt) / h : 0;
        int start = g.P.Count;
        for (int i = 0; i <= seg; i++)
        {
            float th = ts + tl * i / seg, s = Mathf.Sin(th), c = Mathf.Cos(th);
            var n = new Vector3(s, slope, c).Normalized();
            g.V(new Vector3(rt * s, h / 2, rt * c), n, new Vector2((float)i / seg, 0));
            g.V(new Vector3(rb * s, -h / 2, rb * c), n, new Vector2((float)i / seg, 1));
        }
        for (int i = 0; i < seg; i++)
        {
            int a = start + i * 2;
            g.Q(a, a + 1, a + 3, a + 2);
        }
        if (!open)
        {
            void Cap(float r, float y, Vector3 n, byte group)
            {
                if (r <= 0) return;
                int centre = g.V(new Vector3(0, y, 0), n, new Vector2(0.5f, 0.5f), group);
                int first = g.P.Count;
                for (int i = 0; i <= seg; i++)
                {
                    float th = ts + tl * i / seg, s = Mathf.Sin(th), c = Mathf.Cos(th);
                    g.V(new Vector3(r * s, y, r * c), n, new Vector2(0.5f + 0.5f * s, 0.5f + 0.5f * c), group);
                }
                for (int i = 0; i < seg; i++) g.T(centre, first + i, first + i + 1);
            }
            Cap(rt, h / 2, Vector3.Up, 1);
            Cap(rb, -h / 2, Vector3.Down, 2);
        }
        return g;
    }

    /// <summary>Polar θ from +Y (<paramref name="ts"/> over <paramref name="tl"/>), azimuth φ: x = −r·cosφ·sinθ, y = r·cosθ, z = r·sinφ·sinθ.</summary>
    public static Geo Sphere(float r, int ws, int hs, float ts, float tl)
    {
        var g = new Geo { TwoSided = tl < Mathf.Pi - 0.01f };
        for (int j = 0; j <= hs; j++)
        {
            float th = ts + tl * j / hs;
            for (int i = 0; i <= ws; i++)
            {
                float ph = Mathf.Tau * i / ws;
                var n = new Vector3(-Mathf.Cos(ph) * Mathf.Sin(th), Mathf.Cos(th), Mathf.Sin(ph) * Mathf.Sin(th));
                g.V(n * r, n, new Vector2((float)i / ws, (float)j / hs));
            }
        }
        for (int j = 0; j < hs; j++)
        for (int i = 0; i < ws; i++)
        {
            int a = j * (ws + 1) + i, b = a + ws + 1;
            g.Q(a, b, b + 1, a + 1);
        }
        return g;
    }

    /// <summary>In the XY plane (axis Z); ring angle u from +X towards +Y over <paramref name="arc"/>.</summary>
    public static Geo Torus(float R, float r, int rs, int ts, float arc)
    {
        var g = new Geo();
        for (int j = 0; j <= ts; j++)
        {
            float u = arc * j / ts;
            var centre = new Vector3(R * Mathf.Cos(u), R * Mathf.Sin(u), 0);
            for (int i = 0; i <= rs; i++)
            {
                float v = Mathf.Tau * i / rs;
                var p = new Vector3((R + r * Mathf.Cos(v)) * Mathf.Cos(u), (R + r * Mathf.Cos(v)) * Mathf.Sin(u), r * Mathf.Sin(v));
                g.V(p, (p - centre).Normalized());
            }
        }
        for (int j = 0; j < ts; j++)
        for (int i = 0; i < rs; i++)
        {
            int a = j * (rs + 1) + i, b = a + rs + 1;
            g.Q(a, b, b + 1, a + 1);
        }
        return g;
    }

    /// <summary>The profile (radius, y) turned about Y: x = px·sinφ, z = px·cosφ. Open, so drawn on both sides.</summary>
    public static Geo Lathe(Vector2[] pts, int seg)
    {
        var g = new Geo { TwoSided = true };
        int n = pts.Length;
        if (n < 2) return g;
        // Profile normals (outward from the axis where the profile rises), averaged at the joints.
        var pn = new Vector2[n];
        for (int k = 0; k < n; k++)
        {
            var a = pts[Math.Max(0, k - 1)];
            var b = pts[Math.Min(n - 1, k + 1)];
            var t = (b - a).Normalized();
            pn[k] = new Vector2(t.Y, -t.X);
        }
        for (int i = 0; i <= seg; i++)
        {
            float ph = Mathf.Tau * i / seg, s = Mathf.Sin(ph), c = Mathf.Cos(ph);
            for (int k = 0; k < n; k++)
                g.V(new Vector3(pts[k].X * s, pts[k].Y, pts[k].X * c), new Vector3(pn[k].X * s, pn[k].Y, pn[k].X * c).Normalized());
        }
        for (int i = 0; i < seg; i++)
        for (int k = 0; k < n - 1; k++)
        {
            int a = i * n + k, b = a + n;
            g.Q(a, a + 1, b + 1, b);
        }
        return g;
    }

    /// <summary>A circle of radius <paramref name="r"/> swept along a sampled polyline, with parallel-transport frames; open ends.</summary>
    public static Geo Tube(Vector3[] path, float r, int rs)
    {
        var g = new Geo();
        int n = path.Length;
        if (n < 2) return g;
        var tangent = new Vector3[n];
        for (int k = 0; k < n; k++) tangent[k] = (path[Math.Min(n - 1, k + 1)] - path[Math.Max(0, k - 1)]).Normalized();
        var normal = Mathf.Abs(tangent[0].Y) < 0.9f ? tangent[0].Cross(Vector3.Up).Normalized() : tangent[0].Cross(Vector3.Right).Normalized();
        for (int k = 0; k < n; k++)
        {
            if (k > 0)
            {
                // Parallel transport: turn the last normal by the rotation from the last tangent to this one.
                var axis = tangent[k - 1].Cross(tangent[k]);
                float len = axis.Length();
                if (len > 1e-5f) normal = normal.Rotated(axis / len, Mathf.Atan2(len, tangent[k - 1].Dot(tangent[k])));
                normal = (normal - tangent[k] * normal.Dot(tangent[k])).Normalized();
            }
            var binormal = tangent[k].Cross(normal);
            for (int i = 0; i <= rs; i++)
            {
                float v = Mathf.Tau * i / rs;
                var dir = normal * Mathf.Cos(v) + binormal * Mathf.Sin(v);
                g.V(path[k] + dir * r, dir);
            }
        }
        for (int k = 0; k < n - 1; k++)
        for (int i = 0; i < rs; i++)
        {
            int a = k * (rs + 1) + i, b = a + rs + 1;
            g.Q(a, b, b + 1, a + 1);
        }
        return g;
    }

    /// <summary>
    /// An extruded floor shape (the race's shape language): <paramref name="outline"/> in XZ (last point repeats the
    /// first) from y = 0 to <paramref name="h"/>. A bevel pushes the wall out by that much between y = bevel and
    /// h − bevel, chamfered to the outline at the caps. A hole makes the caps rings and adds inward walls.
    /// </summary>
    public static Geo Slab(Vector2[] outlineIn, Vector2[]? holeIn, float h, float bevel)
    {
        var g = new Geo();
        var outline = Closed(outlineIn);
        if (outline.Length < 3) return g;
        var hole = holeIn is { Length: >= 4 } ? Closed(holeIn) : null;
        var centre = Centroid(outline);
        var edgeN = EdgeNormals(outline, centre);
        int n = outline.Length;
        float b = Mathf.Max(0, bevel);

        Vector2[] wall = outline;
        if (b > 0)
        {
            wall = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                var na = edgeN[(i + n - 1) % n];
                var nb = edgeN[i];
                var m = (na + nb).Normalized();
                float d = Mathf.Max(0.3f, m.Dot(nb));
                wall[i] = outline[i] + m * (b / d);
            }
        }
        // Walls: from ring lo at y0 to ring hi at y1, each edge a quad with smooth or hard normals by its corners.
        void Walls(Vector2[] lo, float y0, Vector2[] hi, float y1, float up, bool inward)
        {
            int count = lo.Length;
            var en = EdgeNormals(lo, Centroid(lo));
            for (int i = 0; i < count; i++)
            {
                int j = (i + 1) % count;
                Vector2 Corner(int k, int edge)
                {
                    var prev = en[(k + count - 1) % count];
                    var next = en[k];
                    var own = en[edge];
                    return prev.Dot(next) > 0.77f ? (prev + next).Normalized() : own;
                }
                var ni = Corner(i, i) * (inward ? -1 : 1);
                var nj = Corner(j, i) * (inward ? -1 : 1);
                var n3i = new Vector3(ni.X, up, ni.Y).Normalized();
                var n3j = new Vector3(nj.X, up, nj.Y).Normalized();
                int a = g.V(new Vector3(lo[i].X, y0, lo[i].Y), n3i);
                int c = g.V(new Vector3(lo[j].X, y0, lo[j].Y), n3j);
                int d = g.V(new Vector3(hi[j].X, y1, hi[j].Y), n3j);
                int e = g.V(new Vector3(hi[i].X, y1, hi[i].Y), n3i);
                g.Q(a, c, d, e);
            }
        }
        if (b > 0 && h > 2 * b)
        {
            Walls(outline, 0, wall, b, -1, false);
            Walls(wall, b, wall, h - b, 0, false);
            Walls(wall, h - b, outline, h, 1, false);
        }
        else Walls(outline, 0, outline, h, 0, false);

        if (hole != null)
        {
            Walls(hole, 0, hole, h, 0, true);
            Ring(g, outline, hole, h, Vector3.Up);
            Ring(g, outline, hole, 0, Vector3.Down);
        }
        else
        {
            foreach (var (y, nrm) in new[] { (h, Vector3.Up), (0f, Vector3.Down) })
            {
                int c0 = g.V(new Vector3(centre.X, y, centre.Y), nrm);
                int first = g.P.Count;
                foreach (var p in outline) g.V(new Vector3(p.X, y, p.Y), nrm);
                for (int i = 0; i < n; i++) g.T(c0, first + i, first + (i + 1) % n);
            }
        }
        return g;
    }

    /// <summary>A flat ring between two convex contours round a common centre, stitched by angle.</summary>
    private static void Ring(Geo g, Vector2[] outer, Vector2[] inner, float y, Vector3 nrm)
    {
        var centre = Centroid(outer);
        float sign = SignedArea(outer) >= 0 ? 1 : -1;
        if (SignedArea(inner) >= 0 != sign > 0)
        {
            inner = (Vector2[])inner.Clone();
            Array.Reverse(inner);
        }
        (Vector2[] P, float[] A) Sorted(Vector2[] pts)
        {
            int n = pts.Length;
            var ang = new float[n];
            for (int i = 0; i < n; i++)
            {
                var d = pts[i] - centre;
                ang[i] = Mathf.PosMod(sign * Mathf.Atan2(d.Y, d.X), Mathf.Tau);
            }
            int start = 0;
            for (int i = 1; i < n; i++)
                if (ang[i] < ang[start]) start = i;
            var p = new Vector2[n + 1];
            var a = new float[n + 1];
            float last = -1;
            for (int i = 0; i <= n; i++)
            {
                int k = (start + i) % n;
                float v = ang[k];
                while (v < last - 1e-4f) v += Mathf.Tau;
                if (i == n) v = ang[start] + Mathf.Tau;
                p[i] = pts[k];
                a[i] = last = v;
            }
            return (p, a);
        }
        var (op, oa) = Sorted(outer);
        var (ip, ia) = Sorted(inner);
        int baseO = g.P.Count;
        foreach (var p in op) g.V(new Vector3(p.X, y, p.Y), nrm);
        int baseI = g.P.Count;
        foreach (var p in ip) g.V(new Vector3(p.X, y, p.Y), nrm);
        int io = 0, ii = 0, no = op.Length - 1, ni = ip.Length - 1;
        while (io < no || ii < ni)
        {
            bool advanceOuter = ii >= ni || (io < no && oa[io + 1] <= ia[ii + 1]);
            if (advanceOuter)
            {
                g.T(baseO + io, baseO + io + 1, baseI + ii);
                io++;
            }
            else
            {
                g.T(baseO + io, baseI + ii + 1, baseI + ii);
                ii++;
            }
        }
    }

    private static Vector2[] Closed(Vector2[] pts)
    {
        int n = pts.Length;
        if (n > 1 && pts[0].DistanceSquaredTo(pts[n - 1]) < 1e-10f) n--;
        var list = new List<Vector2>(n);
        for (int i = 0; i < n; i++)
            if (list.Count == 0 || list[^1].DistanceSquaredTo(pts[i]) > 1e-12f) list.Add(pts[i]);
        return list.ToArray();
    }

    private static Vector2 Centroid(Vector2[] pts)
    {
        var c = Vector2.Zero;
        foreach (var p in pts) c += p;
        return pts.Length > 0 ? c / pts.Length : c;
    }

    private static float SignedArea(Vector2[] pts)
    {
        float a = 0;
        for (int i = 0; i < pts.Length; i++)
        {
            var p = pts[i];
            var q = pts[(i + 1) % pts.Length];
            a += p.X * q.Y - q.X * p.Y;
        }
        return a / 2;
    }

    /// <summary>Per edge i (point i to i+1), its normal pointing away from the centre.</summary>
    private static Vector2[] EdgeNormals(Vector2[] pts, Vector2 centre)
    {
        int n = pts.Length;
        var en = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % n];
            var t = b - a;
            var nn = new Vector2(t.Y, -t.X).Normalized();
            if (nn.Dot((a + b) / 2 - centre) < 0) nn = -nn;
            en[i] = nn;
        }
        return en;
    }

    /// <summary>A dodecahedron (coal, ore and rubble lumps), flat shaded.</summary>
    public static Geo Dodeca(float r)
    {
        var g = new Geo();
        float phi = (1 + Mathf.Sqrt(5)) / 2, ip = 1 / phi;
        var verts = new List<Vector3>();
        foreach (int x in new[] { -1, 1 }) foreach (int y in new[] { -1, 1 }) foreach (int z in new[] { -1, 1 }) verts.Add(new Vector3(x, y, z));
        foreach (int a in new[] { -1, 1 })
        foreach (int b in new[] { -1, 1 })
        {
            verts.Add(new Vector3(0, a * ip, b * phi));
            verts.Add(new Vector3(a * ip, b * phi, 0));
            verts.Add(new Vector3(a * phi, 0, b * ip));
        }
        float scale = r / Mathf.Sqrt(3);
        // Face normals: the icosahedron's vertices.
        var normals = new List<Vector3>();
        foreach (int a in new[] { -1, 1 })
        foreach (int b in new[] { -1, 1 })
        {
            normals.Add(new Vector3(0, a, b * phi).Normalized());
            normals.Add(new Vector3(a, b * phi, 0).Normalized());
            normals.Add(new Vector3(b * phi, 0, a).Normalized());
        }
        foreach (var fn in normals)
        {
            var face = new List<Vector3>();
            float best = float.MinValue;
            foreach (var v in verts) best = Mathf.Max(best, v.Dot(fn));
            foreach (var v in verts)
                if (v.Dot(fn) > best - 1e-3f) face.Add(v);
            var c = Vector3.Zero;
            foreach (var v in face) c += v;
            c /= face.Count;
            var u = (face[0] - c).Normalized();
            var w = fn.Cross(u);
            face.Sort((p, q) => Mathf.Atan2((p - c).Dot(w), (p - c).Dot(u)).CompareTo(Mathf.Atan2((q - c).Dot(w), (q - c).Dot(u))));
            int first = g.P.Count;
            foreach (var v in face) g.V(v * scale, fn);
            for (int i = 1; i < face.Count - 1; i++) g.T(first, first + i, first + i + 1);
        }
        return g;
    }

    public static Geo Octa(float r)
    {
        var g = new Geo();
        var axes = new[] { Vector3.Right * r, Vector3.Left * r, Vector3.Up * r, Vector3.Down * r, Vector3.Back * r, Vector3.Forward * r };
        foreach (int sx in new[] { 0, 1 })
        foreach (int sy in new[] { 2, 3 })
        foreach (int sz in new[] { 4, 5 })
        {
            var a = axes[sx];
            var b = axes[sy];
            var c = axes[sz];
            var n = (a + b + c).Normalized();
            g.T(g.V(a, n), g.V(b, n), g.V(c, n));
        }
        return g;
    }

    /// <summary>A quad in the XY plane facing +Z, centred (falling water: both sides).</summary>
    public static Geo Plane(float w, float h)
    {
        var g = new Geo { TwoSided = true };
        var n = Vector3.Back;
        int a = g.V(new Vector3(-w / 2, -h / 2, 0), n, new Vector2(0, 1));
        int b = g.V(new Vector3(w / 2, -h / 2, 0), n, new Vector2(1, 1));
        int c = g.V(new Vector3(w / 2, h / 2, 0), n, new Vector2(1, 0));
        int d = g.V(new Vector3(-w / 2, h / 2, 0), n, new Vector2(0, 0));
        g.Q(a, b, c, d);
        return g;
    }
}
