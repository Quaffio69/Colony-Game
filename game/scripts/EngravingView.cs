using System;
using Colony.Core;
using Colony.Core.Lore;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// Engravings (docs/design/culture.md, Engravings) drawn on the open faces of the stone they were cut into: a quad a face, its
/// design grown in the shader from its place in the composition its order laid out (<see cref="Engravings.Plan"/>).
/// <list type="bullet">
/// <item>A wall: a cornice band along its top and a base along its foot running the whole face; pillars (capital, shaft,
/// base; fluted, twisted, banded or a chain of lozenges by the scheme) at its ends and between bays; in each bay a niche of
/// the cutting people's shape (a chamfered panel, a round arch, a pointed arch) with a frieze running through it (scrolls,
/// a vine, runes or chevrons); in the middle bay a medallion. All of it mirrored about the wall's middle.</item>
/// <item>A wall's top: the cornice's band seen from above, a boss over each pillar.</item>
/// <item>A floor: a border band round its rim, rosettes at its corners, a lattice carpet across it, a medallion at its
/// heart.</item>
/// <item>A tile alone: a design of its own, folded eight ways.</item>
/// </list>
/// A better engraver cuts more (motifs in the bands, flutes, friezes, volutes, a second line inside each niche) and finer
/// lines; a master's grooves are inlaid with gold. Each race cuts its own way (by the cutting colony's look): homunculi-makers
/// square, keyed and runic, the sky people round, petalled and scalloped, the Kaijin in pointed arches, waves and scales.
/// Grooves are dark with a lit lip, so the stone's own colour and light show through. Faces above the view's cut are hidden;
/// redrawn only when the engravings or the cut change.
/// </summary>
public partial class EngravingView : Node3D
{
    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private MultiMeshInstance3D _mesh = null!;
    private int _drawnVersion = -1, _drawnLevel = int.MinValue;
    private long _drawnLooks = -1;

    private const string ShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled;
varying flat vec4 cd;

float hs(float s, float i) { return fract(sin(s * 0.6180339 + i * 12.9898) * 43758.5453); }
float sdBox(vec2 p, vec2 b) { vec2 d = abs(p) - b; return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0); }
float ring(vec2 p, float r) { return abs(length(p) - r); }

// A design of its own folded eight ways (p in -0.5..0.5): a frame (square or round), a centre boss, motifs between.
float pat(vec2 uv, float q, float style, float s, float rnd) {
    vec2 p = abs(uv);
    if (p.y > p.x) p = p.yx;
    float r = length(p), th = atan(p.y, p.x);
    float d = rnd > 0.5 ? abs(r - 0.43) : abs(p.x - 0.43);
    if (q >= 1.0) d = min(d, rnd > 0.5 ? abs(r - 0.37) : abs(p.x - 0.37));
    float boss = 0.05 + 0.05 * hs(s, 1.0);
    d = min(d, style < 0.5 ? abs(p.x + p.y - boss * 1.4) : abs(r - boss));
    float n = 1.0 + min(q, 3.0);
    for (int k = 0; k < 4; k++) {
        if (float(k) >= n) break;
        float pick = floor(hs(s, float(k) * 3.1 + 2.0) * 5.0);
        if (style < 0.5 && pick == 1.0) pick = 2.0; else if (style > 0.5 && style < 1.5 && pick == 2.0) pick = 1.0; else if (style > 1.5 && pick == 3.0) pick = 4.0;
        float a = 0.12 + 0.2 * hs(s, float(k) + 7.0), m = 2.0 + floor(hs(s, float(k) + 11.0) * (2.0 + q));
        float e;
        if (pick < 0.5) { float sc = 4.0 + q * 1.5; e = abs(fract(r * sc + hs(s, float(k))) - 0.5) / sc + step(0.36, r) + step(r, boss + 0.03); }
        else if (pick < 1.5) e = abs(r - (a + 0.06 * cos(th * 8.0 * m)));
        else if (pick < 2.5) { float sc = 3.0 + floor(q + hs(s, float(k) + 5.0) * 2.0); e = abs(fract((p.x + p.y) * sc) - 0.5) / sc + step(a + 0.12, p.x) + step(p.x, a - 0.04); }
        else if (pick < 3.5) e = abs(sin(th * 4.0 * m)) * r + step(0.36, r) + step(r, boss + 0.03);
        else { float wv = a + 0.025 * sin(th * 8.0 * m + 1.0); e = min(abs(r - wv), abs(r - wv - 0.045)); }
        d = min(d, e);
    }
    return d;
}

// A running band of height hgt from y = 0 (x along it, mirrored by the caller): its edges, and from a journeyman its motif:
// 0 dentils, 1 egg and dart, 2 a key, 3 scallops.
float band(float x, float y, float hgt, float kind, float q) {
    float d = min(abs(y), abs(y - hgt));
    if (q < 0.5 || y < -0.05 || y > hgt + 0.05) return d;
    float m = hgt * 0.5, per = hgt * 1.5;
    float cx = (floor(x / per) + 0.5) * per;
    float e;
    if (kind < 0.5) e = abs(sdBox(vec2(x - cx, y - m), vec2(per * 0.24, hgt * 0.2)));
    else if (kind < 1.5) {
        e = abs(length(vec2((x - cx) / (per * 0.3), (y - m) / (hgt * 0.27))) - 1.0) * hgt * 0.27;
        float t = abs(x - cx) - per * 0.5;
        e = min(e, max(abs(t), abs(y - m) - hgt * 0.2));
    } else if (kind < 2.5) {
        float t = fract(x / per) * per, hi = m - hgt * 0.2, lo = m + hgt * 0.2;
        e = abs(y - (t < per * 0.5 ? hi : lo));
        float vx = min(abs(t - per * 0.5), min(t, per - t));
        e = min(e, y > hi && y < lo ? vx : length(vec2(vx, min(abs(y - hi), abs(y - lo)))));
    } else {
        e = abs(length(vec2(x - cx, y)) - per * 0.42);
        if (q >= 3.0) e = min(e, length(vec2(x - cx, y - hgt * 0.22)) - 0.012);
    }
    return min(d, e);
}

float cornice(float style, float s) {
    float pick = hs(s, 1.0);
    return style < 0.5 ? (pick < 0.5 ? 0.0 : 2.0) : style < 1.5 ? (pick < 0.5 ? 1.0 : 3.0) : (pick < 0.5 ? 3.0 : 2.0);
}

// A niche's shape (signed: inside negative) across a bay, by the people: a chamfered panel, a round arch, a flame (an ogee
// whose sides curl in to a sharp peak, as a temple's bell window).
float niche(float xc, float y, float a, float barch, float sp, float nb, float style) {
    float rect = sdBox(vec2(xc, y - (sp + nb) * 0.5), vec2(a, (nb - sp) * 0.5));
    float hd;
    if (style < 0.5) hd = max(sdBox(vec2(xc, y - sp), vec2(a, barch)), (abs(xc) / a + abs(y - sp) / barch - 1.45) * min(a, barch) * 0.6);
    else if (style < 1.5) hd = (length(vec2(xc / a, (y - sp) / barch)) - 1.0) * min(a, barch);
    else {
        float t = clamp(abs(xc) / a, 0.0, 1.0);
        float h = barch * 1.15 * (1.0 - t) * (1.0 - t) * (1.0 + 0.6 * t); // concave flanks curling up to the point
        float slope = barch * 1.15 * (1.0 - t) * (1.4 + 1.8 * t) / a; // its steepness, to keep the groove even
        hd = max((sp - h - y) / sqrt(1.0 + slope * slope), abs(xc) - a);
    }
    hd = max(hd, y - sp);
    return min(rect, hd);
}

// A wall's tile. Wx along the wall (tiles), Hy down from its top (tiles), lx across this tile (0..1 along Wx).
float wall(float Wx, float Hy, float lx, float N, float H, float role, float bay, float B, float q, float style, float s) {
    float ax = abs(Wx - N * 0.5);
    float ctop = 0.27, bbot = H - 0.15;
    float ck = cornice(style, s);
    float d = band(ax, Hy - 0.03, ctop - 0.04, ck, q);
    d = min(d, band(ax, Hy - bbot, 0.11, mod(ck + 2.0, 4.0), q >= 2.0 ? q : 0.0));
    float tp = ctop + 0.01, bt = bbot - 0.01;
    if (role < 1.5) { // a pillar
        float cx = lx - 0.5, capH = 0.09, bh = 0.08;
        d = min(d, abs(sdBox(vec2(cx, Hy - (tp + capH * 0.5)), vec2(0.34, capH * 0.5))));
        d = min(d, abs(sdBox(vec2(cx, Hy - (bt - bh * 0.5)), vec2(0.32, bh * 0.5))));
        float s0 = tp + capH, s1 = bt - bh;
        if (Hy > s0 && Hy < s1) {
            d = min(d, abs(abs(cx) - 0.23));
            if (q >= 1.0 && abs(cx) < 0.23) {
                float pt = floor(hs(s, 2.0) * 4.0), e;
                if (pt < 0.5) { float fl = q >= 3.0 ? 0.075 : 0.115; e = abs(fract(cx / fl + 0.5) - 0.5) * fl; }
                else if (pt < 1.5) e = abs(fract((cx * 1.4 + Hy) * 3.0) - 0.5) / 3.0;
                else if (pt < 2.5) { e = abs(fract((Hy - s0) * 4.0) - 0.5) / 4.0; if (q >= 3.0) e = min(e, abs(abs(cx) + abs(fract((Hy - s0) * 4.0 + 0.5) - 0.5) / 4.0 - 0.1)); }
                else e = abs(abs(cx) + abs(fract((Hy - s0) * 2.5) - 0.5) / 2.5 - 0.16);
                d = min(d, e);
            }
            if (q >= 2.0 && abs(cx) < 0.23) d = min(d, abs(Hy - (s0 + 0.05)));
        }
        if (q >= 3.0) d = min(d, ring(vec2(abs(cx) - 0.3, Hy - (tp + capH)), 0.045));
        return d;
    }
    // a bay: a niche across it
    float bx = bay + lx, a = B * 0.5 - 0.13, xc = bx - B * 0.5;
    float height = bt - tp;
    float barch = min(a * 0.85, height * 0.42);
    float sp = tp + 0.05 + barch, nb = bt - 0.04;
    float sh = niche(xc, Hy, a, barch, sp, nb, style);
    d = min(d, abs(sh));
    if (q >= 3.0) d = min(d, abs(sh + 0.055));
    if (q >= 4.0) d = min(d, abs(abs(xc) + abs(Hy - (sp - barch)) - 0.06));
    float y0 = ((sp - barch * 0.4) + nb) * 0.5;
    if (role > 2.5) { // the centrepiece: a medallion in the middle bay
        float cy = ((sp - barch) + nb) * 0.5;
        float R = min(a - 0.05, (nb - (sp - barch)) * 0.5 - 0.05);
        vec2 mp = vec2(xc, Hy - cy);
        if (R > 0.06 && length(mp) < R * 1.15) d = min(d, pat(mp * (0.45 / R), q, style, s, 1.0) * (R / 0.45));
    } else if (q >= 2.0 && sh < -0.06) { // a frieze through the niche
        float A = min(0.07, (nb - sp + barch) * 0.2);
        float ft = floor(hs(s, 3.0) * 3.0), e;
        float x = ax;
        if (ft < 0.5) { // scrolls
            float wy = y0 + A * sin(x * 6.2832 / 0.5);
            e = abs(Hy - wy) * 0.8;
            if (q >= 3.0) e = min(e, ring(vec2(mod(x, 0.5) - 0.125, Hy - y0 - A * 1.7), A * 0.55));
        } else if (ft < 1.5) { // a vine
            float wy = y0 + A * 0.8 * sin(x * 6.2832 / 0.4);
            e = abs(Hy - wy) * 0.8;
            float k = floor(x / 0.2), side = mod(k, 2.0) < 0.5 ? 1.0 : -1.0;
            vec2 lp = vec2(x - (k + 0.5) * 0.2, Hy - y0 - side * A * 1.4);
            e = min(e, abs(length(lp / vec2(0.06, 0.028)) - 1.0) * 0.028);
        } else if (style < 0.5) { // runes
            float cw = 0.15, k = floor(x / cw), lxr = x - k * cw, ly = Hy - y0;
            float gl = hs(s, k * 1.7 + 9.0);
            float off = step(A * 1.2, abs(ly)) * 9.0;
            e = abs(lxr - cw * 0.5) + off;
            if (gl > 0.33) e = min(e, abs((lxr - cw * 0.5) - ly * (gl > 0.66 ? 0.6 : -0.6)) + off);
            if (gl < 0.5) e = min(e, abs(ly - A * 0.5) + step(cw * 0.35, abs(lxr - cw * 0.5)) * 9.0);
        } else e = abs(fract(x * 5.0 + abs(Hy - y0) * 5.0) - 0.5) / 5.0 + step(A, abs(Hy - y0)) * 9.0; // chevrons
        d = min(d, e);
    }
    return d;
}

// A floor's tile: P the point on the floor (tiles), S its size, l this tile's own 0..1.
float floorp(vec2 P, vec2 S, vec2 l, float k, float q, float style, float s, float mask) {
    vec2 Q = P - S * 0.5, aq = abs(Q);
    float ck = cornice(style, s);
    float d = 9.0, bw = 0.36;
    bool lo_x = mod(mask, 2.0) > 0.5, hi_x = mod(floor(mask / 2.0), 2.0) > 0.5, lo_y = mod(floor(mask / 4.0), 2.0) > 0.5, hi_y = mod(floor(mask / 8.0), 2.0) > 0.5;
    bool band_x = (lo_x && l.x < bw) || (hi_x && l.x > 1.0 - bw), band_y = (lo_y && l.y < bw) || (hi_y && l.y > 1.0 - bw);
    if (band_x && band_y) { // a rosette at the corner
        vec2 c = vec2(lo_x ? 0.2 : 0.8, lo_y ? 0.2 : 0.8);
        vec2 rp = l - c;
        d = min(d, ring(rp, 0.13));
        if (q >= 1.0) d = min(d, ring(rp, 0.05));
        if (q >= 2.0) { float th = atan(rp.y, rp.x); d = min(d, abs(length(rp) - (0.09 + 0.025 * cos(th * (style < 1.5 ? 8.0 : 6.0))))); }
        d = min(d, lo_x ? abs(l.x - 0.03) : abs(l.x - 0.97));
        d = min(d, lo_y ? abs(l.y - 0.03) : abs(l.y - 0.97));
    } else {
        if (lo_x && l.x < bw) d = min(d, band(aq.y, l.x - 0.05, 0.27, ck, q));
        if (hi_x && l.x > 1.0 - bw) d = min(d, band(aq.y, 0.95 - l.x, 0.27, ck, q));
        if (lo_y && l.y < bw) d = min(d, band(aq.x, l.y - 0.05, 0.27, ck, q));
        if (hi_y && l.y > 1.0 - bw) d = min(d, band(aq.x, 0.95 - l.y, 0.27, ck, q));
    }
    if (band_x || band_y) return d;
    // the medallion at the heart
    float spanX = k - (mod(S.x, 2.0) < 0.5 ? 1.0 : 0.0), spanY = k - (mod(S.y, 2.0) < 0.5 ? 1.0 : 0.0);
    float R = min(spanX, spanY) * 0.5 - 0.08;
    if (k > 0.5 && R > 0.2 && length(Q) < R + 0.04) return min(d, pat(Q * (0.45 / R), q, style, s, 1.0) * (R / 0.45));
    // the field
    float dense = hs(s, 4.0) < 0.5 ? 1.0 : 2.0, e;
    vec2 g = aq * dense;
    if (style < 0.5) {
        e = min(abs(fract(g.x + g.y + 0.5) - 0.5), abs(fract(g.x - g.y + 0.5) - 0.5)) * 0.7071 / dense;
        if (q >= 1.0) e = min(e, abs(sdBox(fract(g) - 0.5, vec2(0.08))) / dense);
        if (q >= 3.0) e = min(e, abs(abs(fract(g.x + 0.5) - 0.5) + abs(fract(g.y + 0.5) - 0.5) - 0.2) / dense);
    } else if (style < 1.5) {
        e = min(ring(fract(g) - 0.5, 0.5), ring(fract(g + 0.5) - 0.5, 0.5)) / dense;
        if (q >= 2.0) e = min(e, (length(fract(g) - 0.5) - 0.05) / dense);
    } else {
        float row = floor(g.y * 2.0), off = mod(row, 2.0) * 0.5;
        vec2 cell = vec2(fract(g.x + off) - 0.5, fract(g.y * 2.0));
        e = ring(vec2(cell.x, cell.y * 0.5), 0.5) / dense;
        if (q >= 2.0) e = min(e, ring(vec2(cell.x, cell.y * 0.5 - 0.1), 0.25) / dense);
    }
    return min(d, e);
}

float design(vec2 uv, vec4 c) {
    float seed = mod(c.r, 4096.0), role = mod(floor(c.r / 4096.0), 8.0), kind = floor(c.r / 32768.0);
    float q = mod(c.g, 8.0), style = mod(floor(c.g / 8.0), 4.0), flip = mod(floor(c.g / 32.0), 2.0);
    float mask = mod(floor(c.g / 64.0), 16.0), bay = mod(floor(c.g / 1024.0), 64.0), B = floor(c.g / 65536.0);
    float u = mod(c.b, 4096.0), N = floor(c.b / 4096.0), v = mod(c.a, 4096.0), H = floor(c.a / 4096.0);
    if (kind < 0.5) return pat(uv - 0.5, q, style, seed, 0.0);
    if (kind < 1.5) {
        float lx = flip > 0.5 ? 1.0 - uv.x : uv.x;
        return wall(u + lx, (H - 1.0 - v) + uv.y, lx, N, H, role, bay, B, q, style, seed);
    }
    if (kind < 2.5) { // a wall's top
        if (role < 1.5) { float dd = abs(sdBox(uv - 0.5, vec2(0.3))); if (q >= 2.0) dd = min(dd, abs(abs(uv.x - 0.5) + abs(uv.y - 0.5) - 0.18)); return dd; }
        return band(abs(u + uv.x - N * 0.5), uv.y - 0.2, 0.6, cornice(style, seed), q);
    }
    return floorp(vec2(u, v) + uv, vec2(N, H), uv, bay, q, style, seed, mask);
}

void vertex() { cd = INSTANCE_CUSTOM; }
void fragment() {
    float q = mod(cd.g, 8.0);
    float w = 0.048 - q * 0.005;
    float g = 1.0 - smoothstep(w * 0.45, w, design(UV, cd));
    float lit = (1.0 - smoothstep(w * 0.45, w, design(UV + vec2(0.012, -0.012), cd))) * (1.0 - g);
    ALBEDO = mix(vec3(0.92, 0.9, 0.84), COLOR.rgb, g);
    METALLIC = q > 3.5 ? g * 0.8 : 0.0;
    ROUGHNESS = q > 3.5 ? 0.35 : 0.9;
    ALPHA = g * COLOR.a + lit * 0.28;
}";

    private static readonly Color Groove = new(0.1f, 0.09f, 0.08f, 0.62f), Gold = new(0.95f, 0.74f, 0.25f, 0.95f);

    public void Initialize(ColonySim sim, WorldView world)
    {
        _sim = sim;
        _world = world;
        var mat = new ShaderMaterial { Shader = new Shader { Code = ShaderCode } };
        _mesh = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true, Mesh = Quad(mat) },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_mesh);
    }

    /// <summary>A unit quad facing +Y, its UV's x along +X and y along +Z (spelled out: the faces' coordinates hang on it).</summary>
    private static ArrayMesh Quad(Material mat)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        (Vector3 P, Vector2 Uv)[] v = [(new(-0.5f, 0, -0.5f), new(0, 0)), (new(0.5f, 0, -0.5f), new(1, 0)), (new(0.5f, 0, 0.5f), new(1, 1)), (new(-0.5f, 0, 0.5f), new(0, 1))];
        foreach (int i in (ReadOnlySpan<int>)[0, 1, 2, 0, 2, 3])
        {
            st.SetNormal(Vector3.Up);
            st.SetUV(v[i].Uv);
            st.AddVertex(v[i].P);
        }
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, mat);
        return mesh;
    }

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        int level = _world.ViewLevel;
        long looks = RaceLooks.Signature(_sim); // a colony's side switched (dev mode): its engravings in its own way
        if (_sim.Engravings.Version == _drawnVersion && level == _drawnLevel && looks == _drawnLooks) return;
        _drawnVersion = _sim.Engravings.Version;
        _drawnLevel = level;
        _drawnLooks = looks;
        Rebuild(level);
    }

    // The five faces a cut can show: east, west, north (+y), south (as Engravings.SideFaces), top.
    private static readonly (int Dx, int Dy, int Dz)[] Faces = [(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1)];
    private const float Lift = 0.004f; // off the face, against z-fighting
    private const int KindLone = 0, KindWall = 1, KindCap = 2, KindFloor = 3;

    private void Rebuild(int level)
    {
        var world = _sim.World;
        var cells = _sim.Engravings.Cells;
        var mm = _mesh.Multimesh;
        mm.InstanceCount = 0;
        // Count first (faces open, under the cut, the plan's), then fill.
        for (int pass = 0; pass < 2; pass++)
        {
            int i = 0;
            foreach (var p in cells)
            {
                if (p.Z > level || !_sim.Engravings.TryGet(p, out var e)) continue;
                var plan = e.Plan;
                for (int f = 0; f < Faces.Length; f++)
                {
                    var (dx, dy, dz) = Faces[f];
                    var n = p.Offset(dx, dy, dz);
                    if (!world.InBounds(n) || TileInfo.IsSolid(world.Get(n))) continue;
                    if (f == 4 && n.Z > level + 1) continue;
                    int kind = plan.Role == EngraveRole.Lone ? KindLone
                        : plan.IsWall ? (f == 4 ? KindCap : f == plan.Face || f == (plan.Face ^ 1) ? KindWall : -1)
                        : f == 4 ? KindFloor : -1;
                    if (kind < 0) continue; // a floor's sides, a wall's ends: left plain
                    if (pass == 1) Place(mm, i, p, f, kind, e);
                    i++;
                }
            }
            if (pass == 0)
            {
                mm.InstanceCount = i;
                if (i == 0) return;
            }
        }
    }

    private void Place(MultiMesh mm, int i, TilePos p, int f, int kind, Engraving e)
    {
        var (dx, dy, dz) = Faces[f];
        var plan = e.Plan;
        var c = SimSpace.TileCenter(p);
        var normal = SimSpace.ToGodot(dx, dy, dz);
        int flip = 0;
        Basis b;
        if (f == 4)
        {
            // a floor's UV runs along sim x and y; a wall's top along the wall
            bool alongY = kind == KindCap && plan.Face < 2; // an east or west face runs along y
            b = alongY ? new Basis(new Vector3(0, 0, 1), Vector3.Up, new Vector3(-1, 0, 0)) : Basis.Identity;
        }
        else if (kind == KindWall)
        {
            var tangent = plan.Face < 2 ? new Vector3(0, 0, 1) : new Vector3(1, 0, 0); // the Godot way of the wall's +U
            var x = tangent;
            if (x.Cross(normal).Y > 0) { x = -x; flip = 1; } // the UV's y runs down the wall
            b = new Basis(x, normal, x.Cross(normal));
        }
        else b = new Basis(new Quaternion(Vector3.Up, normal));
        mm.SetInstanceTransform(i, new Transform3D(b, c + normal * (0.5f + Lift)));
        mm.SetInstanceColor(i, e.Quality >= 4 ? Gold : Groove);
        int look = RaceLooks.OfFaction(_sim, e.Faction);
        float r = (e.Design & 4095) + 4096 * (int)plan.Role + 32768 * kind;
        float g = e.Quality + 8 * Math.Min(look, 3) + 32 * flip + 64 * (plan.Mask & 15) + 1024 * (plan.Bay & 63) + 65536 * (plan.BayLen & 63);
        float bl = Math.Min((int)plan.U, 4095) + 4096f * Math.Min((int)plan.ULen, 4095);
        float al = Math.Min((int)plan.V, 4095) + 4096f * Math.Min((int)plan.VLen, 4095);
        mm.SetInstanceCustomData(i, new Color(r, g, bl, al));
    }
}
