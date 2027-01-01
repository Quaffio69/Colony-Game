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
float pick(float s, float slot, float n) { return floor(hs(s, slot) * n); }
float sdBox(vec2 p, vec2 b) { vec2 d = abs(p) - b; return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0); }
float ring(vec2 p, float r) { return abs(length(p) - r); }
// One of six by index, from the pool of the cutting people (dwarves d, the sky people a, the Kaijin k).
float sel6(vec3 a, vec3 b, float i) { return i < 0.5 ? a.x : i < 1.5 ? a.y : i < 2.5 ? a.z : i < 3.5 ? b.x : i < 4.5 ? b.y : b.z; }
float pool(float style, float i, vec3 d1, vec3 d2, vec3 a1, vec3 a2, vec3 k1, vec3 k2) {
    return style < 0.5 ? sel6(d1, d2, i) : style < 1.5 ? sel6(a1, a2, i) : sel6(k1, k2, i);
}
// A star's outline: n points of radius r, its waist k of that.
float star(vec2 p, float n, float r, float k) {
    float a = TAU / n, th = atan(p.y, p.x);
    float t = abs(mod(th + a * 0.5, a) - a * 0.5) / (a * 0.5);
    return abs(length(p) - mix(r, r * k, t)) * 0.8;
}

// A design of its own folded eight ways (p in -0.5..0.5): a frame (square or round), a centre boss, motifs between:
// 0 rings, 1 petals, 2 a lattice band, 3 spokes, 4 waves, 5 an eight-point star, 6 a chain of interlaced rings, 7 lobes.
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
        float pk = pool(style, pick(s, float(k) * 3.1 + 2.0, 6.0), vec3(0, 2, 3), vec3(5, 7, 4), vec3(1, 0, 4), vec3(6, 5, 7), vec3(4, 1, 6), vec3(0, 7, 2));
        float a = 0.12 + 0.2 * hs(s, float(k) + 7.0), m = 2.0 + floor(hs(s, float(k) + 11.0) * (2.0 + q));
        float e;
        if (pk < 0.5) { float sc = 4.0 + q * 1.5; e = abs(fract(r * sc + hs(s, float(k))) - 0.5) / sc + step(0.36, r) + step(r, boss + 0.03); }
        else if (pk < 1.5) e = abs(r - (a + 0.06 * cos(th * 8.0 * m)));
        else if (pk < 2.5) { float sc = 3.0 + floor(q + hs(s, float(k) + 5.0) * 2.0); e = abs(fract((p.x + p.y) * sc) - 0.5) / sc + step(a + 0.12, p.x) + step(p.x, a - 0.04); }
        else if (pk < 3.5) e = abs(sin(th * 4.0 * m)) * r + step(0.36, r) + step(r, boss + 0.03);
        else if (pk < 4.5) { float wv = a + 0.025 * sin(th * 8.0 * m + 1.0); e = min(abs(r - wv), abs(r - wv - 0.045)); }
        else if (pk < 5.5) e = star(uv, 8.0, a + 0.07, 0.62);
        else if (pk < 6.5) { float rr = a * 0.36; e = min(ring(p - a * vec2(1.0, 0.0), rr), ring(p - a * vec2(0.7071, 0.7071), rr)); }
        else e = abs(r - (a + 0.055 * abs(cos(th * 4.0 * m))));
        d = min(d, e);
    }
    return d;
}

// A running band of height hgt from y = 0 (x along it, mirrored by the caller): its edges, and from a journeyman its motif:
// 0 dentils, 1 egg and dart, 2 a key, 3 scallops, 4 bead and reel, 5 a running scroll, 6 a zigzag, 7 a guilloche (two
// strands plaited), 8 a rope, 9 battlements, 10 lotus leaves, 11 rosettes.
float band(float x, float y, float hgt, float kind, float q) {
    float d = min(abs(y), abs(y - hgt));
    if (q < 0.5 || y < -0.05 || y > hgt + 0.05) return d;
    float m = hgt * 0.5, per = hgt * 1.5;
    float cx = (floor(x / per) + 0.5) * per;
    vec2 lp = vec2(x - cx, y - m);
    float e;
    if (kind < 0.5) e = abs(sdBox(lp, vec2(per * 0.24, hgt * 0.2)));
    else if (kind < 1.5) {
        e = abs(length(vec2(lp.x / (per * 0.3), lp.y / (hgt * 0.27))) - 1.0) * hgt * 0.27;
        e = min(e, max(abs(abs(lp.x) - per * 0.5), abs(lp.y) - hgt * 0.2));
    } else if (kind < 2.5) {
        float t = fract(x / per) * per, hi = m - hgt * 0.2, lo = m + hgt * 0.2;
        e = abs(y - (t < per * 0.5 ? hi : lo));
        float vx = min(abs(t - per * 0.5), min(t, per - t));
        e = min(e, y > hi && y < lo ? vx : length(vec2(vx, min(abs(y - hi), abs(y - lo)))));
    } else if (kind < 3.5) {
        e = abs(length(vec2(lp.x, y)) - per * 0.42);
        if (q >= 3.0) e = min(e, length(vec2(lp.x, y - hgt * 0.22)) - 0.012);
    } else if (kind < 4.5) {
        e = abs(length(vec2(lp.x / (per * 0.3), lp.y / (hgt * 0.26))) - 1.0) * hgt * 0.26;
        e = min(e, abs(sdBox(vec2(abs(lp.x) - per * 0.5, lp.y), vec2(per * 0.06, hgt * 0.14))));
    } else if (kind < 5.5) {
        float amp = hgt * 0.24, wy = m + amp * sin(x / per * TAU);
        e = abs(y - wy) * 0.75;
        if (q >= 2.0) {
            float mx = mod(x, per);
            e = min(e, min(ring(vec2(mx - per * 0.25, y - m + amp * 0.4), amp * 0.5), ring(vec2(mx - per * 0.75, y - m - amp * 0.4), amp * 0.5)));
        }
    } else if (kind < 6.5) {
        float t = abs(fract(x / per) - 0.5) * 2.0, amp = hgt * 0.28;
        float zy = m - amp + 2.0 * amp * t;
        e = abs(y - zy) * 0.6;
        if (q >= 2.0) e = min(e, abs(y - zy - hgt * 0.2) * 0.6);
    } else if (kind < 7.5) {
        float amp = hgt * 0.3, sn = sin(x / per * TAU);
        e = min(abs(y - m - amp * sn), abs(y - m + amp * sn)) * 0.7;
        if (q >= 2.0) e = min(e, length(vec2(mod(x, per * 0.5) - per * 0.25, y - m)) - 0.012);
    } else if (kind < 8.5) {
        e = abs(fract((x + (y - m) * 0.9) / (per * 0.45)) - 0.5) * per * 0.45;
    } else if (kind < 9.5) {
        e = abs(sdBox(vec2(fract(x / per) * per - per * 0.5, y - m + hgt * 0.12), vec2(per * 0.25, hgt * 0.24)));
    } else if (kind < 10.5) {
        float w = per * 0.2, h = hgt * 0.38, R = (w * w + h * h) / (2.0 * w);
        e = abs(length(vec2(abs(lp.x) + R - w, lp.y)) - R) + step(h, abs(lp.y)) * 9.0;
        if (q >= 2.0) e = min(e, abs(lp.x) + step(h * 0.7, abs(lp.y)) * 9.0);
    } else {
        float rr = hgt * 0.3;
        e = ring(lp, rr);
        if (q >= 2.0) { float th = atan(lp.y, lp.x); e = min(e, abs(length(lp) - rr * 0.55 * (1.0 + 0.35 * cos(th * 6.0)))); }
        if (q >= 3.0) e = min(e, length(lp) - 0.012);
    }
    return min(d, e);
}

// The band a scheme runs along the tops of its walls and round its floors (slot 1), and along the feet of its walls (21).
float cornice(float style, float s, float slot) {
    return pool(style, pick(s, slot, 6.0), vec3(0, 2, 9), vec3(8, 6, 4), vec3(1, 3, 5), vec3(11, 7, 4), vec3(3, 2, 5), vec3(10, 7, 6));
}

// A niche's shape (signed: inside negative) across a bay, of the cutting people and the scheme's choice of three: dwarves a
// chamfered panel, a stepped head or a lintel with ears; the sky people a round arch, a horseshoe or a trefoil; the Kaijin a
// flame (an ogee curling up to a point, as a temple's bell window), a gable or a many-lobed arch.
float niche(float xc, float y, float a, float barch, float sp, float nb, float style, float nv) {
    float rect = sdBox(vec2(xc, y - (sp + nb) * 0.5), vec2(a, (nb - sp) * 0.5));
    float hd, clip = sp;
    if (style < 0.5) {
        if (nv < 0.5) hd = max(sdBox(vec2(xc, y - sp), vec2(a, barch)), (abs(xc) / a + abs(y - sp) / barch - 1.45) * min(a, barch) * 0.6);
        else if (nv < 1.5) {
            hd = 9.0;
            for (int k = 0; k < 3; k++) {
                float fk = float(k), top = sp - barch * (fk + 1.0) / 3.0;
                hd = min(hd, sdBox(vec2(xc, y - (top + sp) * 0.5), vec2(a * (1.0 - fk * 0.28), (sp - top) * 0.5)));
            }
        } else hd = min(sdBox(vec2(xc, y - (sp - barch * 0.5)), vec2(a, barch * 0.5)), sdBox(vec2(xc, y - (sp - barch + 0.04)), vec2(a + 0.06, 0.04)));
    } else if (style < 1.5) {
        if (nv < 0.5) hd = (length(vec2(xc / a, (y - sp) / barch)) - 1.0) * min(a, barch);
        else if (nv < 1.5) { hd = (length(vec2(xc / (a * 1.12), (y - sp + barch * 0.1) / (barch * 1.1))) - 1.0) * min(a, barch); clip = sp + barch * 0.3; }
        else {
            float rr = min(a * 0.52, barch * 0.55);
            hd = min(length(vec2(xc, y - (sp - barch + rr))) - rr, min(length(vec2(abs(xc) - a + rr, y - sp + rr * 0.6)) - rr, sdBox(vec2(xc, y - sp + rr * 0.3), vec2(a, rr * 0.3))));
        }
    } else {
        if (nv < 0.5) {
            float t = clamp(abs(xc) / a, 0.0, 1.0);
            float h = barch * 1.15 * (1.0 - t) * (1.0 - t) * (1.0 + 0.6 * t);
            float slope = barch * 1.15 * (1.0 - t) * (1.4 + 1.8 * t) / a;
            hd = max((sp - h - y) / sqrt(1.0 + slope * slope), abs(xc) - a);
        } else if (nv < 1.5) hd = max((sp - barch * (1.0 - abs(xc) / a) - y) / sqrt(1.0 + barch * barch / (a * a)), abs(xc) - a);
        else {
            vec2 e = vec2(xc / a, (y - sp) / barch);
            float th = atan(-e.y, e.x);
            hd = (length(e) - 1.0 + 0.09 * abs(sin(th * 3.0))) * min(a, barch);
        }
    }
    hd = max(hd, y - clip);
    return min(rect, hd);
}

// A frieze through a niche (y from its middle line, band half-height A): 0 scrolls, 1 a vine, 2 runes, 3 chevrons, 4 a key,
// 5 rosettes, 6 a guilloche, 7 lozenges, 8 stars, 9 waves (seigaiha).
float frieze(float x, float y, float A, float fid, float q, float s) {
    float e;
    if (fid < 0.5) {
        e = abs(y - A * sin(x * TAU / 0.5)) * 0.8;
        if (q >= 3.0) e = min(e, ring(vec2(mod(x, 0.5) - 0.125, y - A * 1.7), A * 0.55));
    } else if (fid < 1.5) {
        e = abs(y - A * 0.8 * sin(x * TAU / 0.4)) * 0.8;
        float k = floor(x / 0.2), side = mod(k, 2.0) < 0.5 ? 1.0 : -1.0;
        e = min(e, abs(length(vec2(x - (k + 0.5) * 0.2, y - side * A * 1.4) / vec2(0.06, 0.028)) - 1.0) * 0.028);
    } else if (fid < 2.5) {
        float cw = 0.15, k = floor(x / cw), lxr = x - k * cw - cw * 0.5;
        float gl = hs(s, k * 1.7 + 9.0), off = step(A * 1.2, abs(y)) * 9.0;
        e = abs(lxr) + off;
        if (gl > 0.33) e = min(e, abs(lxr - y * (gl > 0.66 ? 0.6 : -0.6)) + off);
        if (gl < 0.5) e = min(e, abs(y - A * 0.5) + step(cw * 0.35, abs(lxr)) * 9.0);
    } else if (fid < 3.5) e = abs(fract(x * 5.0 + abs(y) * 5.0) - 0.5) / 5.0 + step(A, abs(y)) * 9.0;
    else if (fid < 4.5) e = band(x, y + A, 2.0 * A, 2.0, q);
    else if (fid < 5.5) e = band(x, y + A, 2.0 * A, 11.0, max(q, 1.0));
    else if (fid < 6.5) e = band(x, y + A, 2.0 * A, 7.0, q);
    else if (fid < 7.5) {
        float per = 2.4 * A;
        vec2 lp = vec2(fract(x / per) * per - per * 0.5, y);
        e = abs(abs(lp.x) / (per * 0.5) + abs(lp.y) / A - 1.0) * A * 0.5;
        if (q >= 3.0) e = min(e, length(lp) - 0.012);
    } else if (fid < 8.5) {
        float per = 2.6 * A;
        e = star(vec2(fract(x / per) * per - per * 0.5, y), 5.0, A * 0.95, 0.45);
    } else {
        float per = 2.0 * A;
        vec2 lp = vec2(fract(x / per) * per - per * 0.5, y - A);
        e = min(ring(lp, A * 0.95), ring(lp, A * 0.55)) + step(A * 0.05, y - A) * 9.0;
        if (q >= 3.0) e = min(e, ring(lp, A * 0.25) + step(A * 0.05, y - A) * 9.0);
    }
    return e;
}

// The centrepiece of a wall's middle bay, at mp from its centre, radius R: 0 a medallion, 1 a sunburst, 2 a tree of life,
// 3 the people's emblem (dwarves twin peaks under a sun, the sky people a crescent and stars, the Kaijin a whorl of water).
float centrepiece(vec2 mp, float R, float q, float style, float s) {
    float ct = pick(s, 23.0, 4.0);
    float r = length(mp), th = atan(mp.y, mp.x);
    if (ct < 0.5) return pat(mp * (0.45 / R), q, style, s, 1.0) * (R / 0.45);
    float d = ring(mp, R * 0.97);
    if (ct < 1.5) {
        d = min(d, ring(mp, R * 0.28));
        float nr = 12.0 + 4.0 * min(q, 3.0);
        if (r > R * 0.34 && r < R * 0.88) d = min(d, abs(sin(th * nr * 0.5)) * r * 0.9 + (q >= 2.0 ? 0.0 : step(0.5, fract(th * nr / TAU)) * 9.0));
        if (q >= 3.0) d = min(d, ring(mp, R * 0.15));
        return d;
    }
    if (ct < 2.5) {
        float ax = abs(mp.x), y = mp.y;
        d = min(d, ax + step(R * 0.7, abs(y + R * 0.05)) * 9.0); // the trunk
        d = min(d, ring(vec2(ax - R * 0.34, y + R * 0.25), R * 0.28));
        d = min(d, ring(vec2(ax, y + R * 0.5), R * 0.3));
        if (q >= 2.0) d = min(d, ring(vec2(ax - R * 0.32, y - R * 0.55), R * 0.22) + step(y, R * 0.55) * 9.0); // roots
        if (q >= 3.0) { vec2 lf = vec2(ax - R * 0.6, y + R * 0.1); d = min(d, length(lf) - R * 0.05); d = min(d, length(vec2(ax - R * 0.15, y + R * 0.78)) - R * 0.05); }
        return d;
    }
    if (style < 0.5) {
        float hy = R * 0.45 - R * 0.85 * max(0.0, 1.0 - abs(abs(mp.x) - R * 0.3) / (R * 0.45));
        d = min(d, abs(mp.y - hy) * 0.7 + step(R * 0.8, abs(mp.x)) * 9.0);
        d = min(d, abs(mp.y - R * 0.45) + step(R * 0.8, abs(mp.x)) * 9.0);
        if (q >= 2.0) d = min(d, ring(mp - vec2(0.0, -R * 0.5), R * 0.15));
    } else if (style < 1.5) {
        d = min(d, abs(max(r - R * 0.68, -(length(mp - vec2(R * 0.28, -R * 0.12)) - R * 0.58))));
        if (q >= 2.0) d = min(d, star(mp - vec2(R * 0.38, -R * 0.3), 5.0, R * 0.16, 0.45));
    } else {
        float rr = r / (R * 0.2);
        d = min(d, abs(fract(rr - th / TAU) - 0.5) * R * 0.2 + step(R * 0.85, r) * 9.0);
    }
    return d;
}

// A wall's tile. Wx along the wall (tiles), Hy down from its top (tiles), lx across this tile (0..1 along Wx).
float wall(float Wx, float Hy, float lx, float N, float H, float role, float bay, float B, float q, float style, float s) {
    float ax = abs(Wx - N * 0.5);
    float ctop = 0.27, bbot = H - 0.15;
    float d = band(ax, Hy - 0.03, ctop - 0.04, cornice(style, s, 1.0), q);
    d = min(d, band(ax, Hy - bbot, 0.11, cornice(style, s, 21.0), q >= 2.0 ? q : 0.0));
    float tp = ctop + 0.01, bt = bbot - 0.01;
    if (role < 1.5) { // a pillar
        float cx = lx - 0.5, capH = 0.09, bh = 0.08;
        float capT = pick(s, 22.0, 4.0);
        if (capT < 2.5) d = min(d, abs(sdBox(vec2(cx, Hy - (tp + capH * 0.5)), vec2(0.34, capH * 0.5))));
        else { // stepped
            d = min(d, abs(sdBox(vec2(cx, Hy - (tp + capH * 0.25)), vec2(0.36, capH * 0.25))));
            d = min(d, abs(sdBox(vec2(cx, Hy - (tp + capH * 0.75)), vec2(0.28, capH * 0.25))));
        }
        if (capT > 1.5 && capT < 2.5 && Hy > tp + capH) // leaves under the capital
            for (int j = -1; j <= 1; j++) d = min(d, ring(vec2(cx - float(j) * 0.16, Hy - (tp + capH)), 0.075));
        d = min(d, abs(sdBox(vec2(cx, Hy - (bt - bh * 0.5)), vec2(0.32, bh * 0.5))));
        if (style < 0.5 && q >= 2.0) d = min(d, abs(sdBox(vec2(cx, Hy - (bt - bh * 1.3)), vec2(0.27, bh * 0.3))));
        float s0 = tp + capH, s1 = bt - bh;
        if (Hy > s0 && Hy < s1) {
            d = min(d, abs(abs(cx) - 0.23));
            if (q >= 1.0 && abs(cx) < 0.23) {
                float pt = pool(style, pick(s, 2.0, 6.0), vec3(0, 2, 3), vec3(7, 1, 4), vec3(0, 1, 6), vec3(4, 5, 2), vec3(2, 5, 6), vec3(4, 3, 0)), e;
                float hy = Hy - s0;
                if (pt < 0.5) { float fl = q >= 3.0 ? 0.075 : 0.115; e = abs(fract(cx / fl + 0.5) - 0.5) * fl; }
                else if (pt < 1.5) e = abs(fract((cx * 1.4 + Hy) * 3.0) - 0.5) / 3.0;
                else if (pt < 2.5) { e = abs(fract(hy * 4.0) - 0.5) / 4.0; if (q >= 3.0) e = min(e, abs(abs(cx) + abs(fract(hy * 4.0 + 0.5) - 0.5) / 4.0 - 0.1)); }
                else if (pt < 3.5) e = abs(abs(cx) + abs(fract(hy * 2.5) - 0.5) / 2.5 - 0.16);
                else if (pt < 4.5) e = min(abs(fract((cx * 1.4 + Hy) * 3.0) - 0.5), abs(fract((-cx * 1.4 + Hy) * 3.0) - 0.5)) / 3.0;
                else if (pt < 5.5) {
                    float sw = 0.115, sh = 0.11, row = floor(hy / sh), off = mod(row, 2.0) * 0.5;
                    e = ring(vec2((fract(cx / sw + off) - 0.5) * sw, fract(hy / sh) * sh), sw * 0.56);
                } else if (pt < 6.5) {
                    float wx = 0.12 * sin(hy * TAU * 2.0);
                    e = abs(cx - wx) * 0.6;
                    float k = floor(hy * 4.0), side = mod(k, 2.0) < 0.5 ? 1.0 : -1.0;
                    e = min(e, abs(length(vec2(cx - side * 0.11, hy - (k + 0.5) / 4.0) / vec2(0.05, 0.028)) - 1.0) * 0.028);
                } else {
                    e = abs(fract(hy * 5.0) - 0.5) / 5.0;
                    if (q >= 2.0) e = min(e, length(vec2(cx, (fract(hy * 5.0) - 0.5) / 5.0)) - 0.02);
                }
                d = min(d, e);
            }
            if (q >= 2.0 && abs(cx) < 0.23) d = min(d, abs(Hy - (s0 + 0.05)));
        }
        if (q >= 3.0 || capT > 0.5 && capT < 1.5) d = min(d, ring(vec2(abs(cx) - 0.3, Hy - (tp + capH)), 0.045));
        return d;
    }
    // a bay: a niche across it
    float bx = bay + lx, a = B * 0.5 - 0.13, xc = bx - B * 0.5;
    float height = bt - tp;
    float barch = min(a * 0.85, height * 0.42);
    float sp = tp + 0.05 + barch, nb = bt - 0.04;
    float sh = niche(xc, Hy, a, barch, sp, nb, style, pick(s, 5.0, 3.0));
    d = min(d, abs(sh));
    if (q >= 3.0) d = min(d, abs(sh + 0.055));
    if (q >= 4.0) d = min(d, abs(abs(xc) + abs(Hy - (sp - barch)) - 0.06));
    float y0 = ((sp - barch * 0.4) + nb) * 0.5;
    if (role > 2.5) { // the centrepiece in the middle bay
        float cy = ((sp - barch) + nb) * 0.5;
        float R = min(a - 0.05, (nb - (sp - barch)) * 0.5 - 0.05);
        vec2 mp = vec2(xc, Hy - cy);
        if (R > 0.06 && length(mp) < R * 1.15) d = min(d, centrepiece(mp, R, q, style, s));
    } else if (q >= 2.0 && sh < -0.06) { // a frieze through the niche
        float A = min(0.07, (nb - sp + barch) * 0.2);
        float fid = pool(style, pick(s, 3.0, 6.0), vec3(2, 4, 7), vec3(0, 3, 5), vec3(1, 5, 6), vec3(8, 0, 3), vec3(9, 1, 4), vec3(6, 7, 0));
        d = min(d, frieze(ax, Hy - y0, A, fid, q, s));
    }
    return d;
}

// A floor's field (g the point from the floor's middle, mirrored, in tiles x density): by the people and the scheme's
// choice: dwarves lozenges, basketweave, herringbone or keyed squares; the sky people interlaced rings, a flower of
// life, stars; the Kaijin scales, waves, hemp leaves or tortoiseshell.
float field(vec2 g, vec2 G, float q, float style, float s) {
    float fv = pick(s, 6.0, 4.0), e;
    if (style < 0.5) {
        if (fv < 0.5) {
            e = min(abs(fract(g.x + g.y + 0.5) - 0.5), abs(fract(g.x - g.y + 0.5) - 0.5)) * 0.7071;
            if (q >= 1.0) e = min(e, abs(sdBox(fract(g) - 0.5, vec2(0.08))));
            if (q >= 3.0) e = min(e, abs(abs(fract(g.x + 0.5) - 0.5) + abs(fract(g.y + 0.5) - 0.5) - 0.2));
        } else if (fv < 1.5) {
            vec2 c = floor(G * 2.0), f = fract(G * 2.0);
            bool flat_ = mod(c.x + c.y, 2.0) < 0.5;
            e = min(min(f.x, 1.0 - f.x), min(f.y, 1.0 - f.y)) * 0.5; // the squares
            if (q >= 1.0) e = min(e, (flat_ ? abs(fract(f.y * 3.0) - 0.5) : abs(fract(f.x * 3.0) - 0.5)) / 6.0); // their weave, turning square by square
        } else if (fv < 2.5) {
            vec2 r = vec2(G.x + G.y, G.x - G.y) * 1.4142;
            float strip = floor(r.x), off = mod(strip, 2.0) * 0.5;
            float fy = fract(r.y * 0.5 + off);
            e = min(min(fract(r.x), 1.0 - fract(r.x)), min(fy, 1.0 - fy) * 2.0) / 1.4142; // bricks laid slantwise, each course staggered
        } else {
            vec2 f = fract(g) - 0.5;
            e = abs(sdBox(f, vec2(0.36)));
            if (q >= 1.0) e = min(e, band(f.x + 0.5, f.y + 0.16, 0.32, 2.0, q));
        }
    } else if (style < 1.5) {
        if (fv < 1.5) {
            e = min(ring(fract(g) - 0.5, 0.5), ring(fract(g + 0.5) - 0.5, 0.5));
            if (q >= 2.0) e = min(e, length(fract(g) - 0.5) - 0.05);
        } else if (fv < 2.5) {
            vec2 r = vec2(1.0, 1.732), h = r * 0.5;
            vec2 a = mod(g, r) - h, b = mod(g - h, r) - h;
            e = min(ring(a, 0.5), ring(b, 0.5));
            if (q >= 2.0) e = min(e, min(ring(a, 0.18), ring(b, 0.18)));
        } else {
            vec2 f = fract(g) - 0.5;
            e = star(f, 8.0, 0.36, 0.62);
            if (q >= 1.0) e = min(e, abs(sdBox(fract(g + 0.5) - 0.5, vec2(0.06))));
            if (q >= 3.0) e = min(e, ring(f, 0.12));
        }
    } else {
        if (fv < 0.5 || fv > 2.5 && q < 1.0) {
            float row = floor(g.y * 2.0), off = mod(row, 2.0) * 0.5;
            vec2 cell = vec2(fract(g.x + off) - 0.5, fract(g.y * 2.0));
            e = ring(vec2(cell.x, cell.y * 0.5), 0.5);
            if (q >= 2.0) e = min(e, ring(vec2(cell.x, cell.y * 0.5 - 0.1), 0.25));
        } else if (fv < 1.5) {
            float row = floor(g.y * 2.0), off = mod(row, 2.0) * 0.5;
            vec2 lp = vec2(fract(g.x + off) - 0.5, fract(g.y * 2.0) * 0.5);
            float rr = length(lp);
            e = rr < 0.5 ? abs(fract(rr / (q >= 2.0 ? 0.125 : 0.166)) - 0.5) * (q >= 2.0 ? 0.125 : 0.166) : 9.0;
            e = min(e, ring(lp, 0.5));
        } else if (fv < 2.5) {
            vec2 d1 = vec2(1.0, 0.0), d2 = vec2(0.5, 0.866), d3 = vec2(-0.5, 0.866);
            float k = 1.15;
            e = min(abs(fract(dot(g, d1) * k) - 0.5), min(abs(fract(dot(g, d2) * k) - 0.5), abs(fract(dot(g, d3) * k) - 0.5))) / k;
            if (q >= 2.0) e = min(e, min(abs(fract(dot(g, vec2(0.0, 1.0)) * k * 1.732 + 0.5) - 0.5), min(abs(fract(dot(g, vec2(0.866, 0.5)) * k * 1.732 + 0.5) - 0.5), abs(fract(dot(g, vec2(-0.866, 0.5)) * k * 1.732 + 0.5) - 0.5))) / (k * 1.732));
        } else {
            vec2 r = vec2(1.0, 1.732), h = r * 0.5;
            vec2 a = mod(g, r) - h, b = mod(g - h, r) - h;
            vec2 gv = dot(a, a) < dot(b, b) ? a : b;
            vec2 p = abs(gv);
            float hd = max(dot(p, normalize(vec2(1.0, 1.732))), p.x);
            e = abs(hd - 0.5);
            if (q >= 2.0) e = min(e, abs(hd - 0.3));
        }
    }
    return e;
}

// A floor's tile: P the point on the floor (tiles), S its size, l this tile's own 0..1.
float floorp(vec2 P, vec2 S, vec2 l, float k, float q, float style, float s, float mask) {
    vec2 Q = P - S * 0.5, aq = abs(Q);
    float ck = cornice(style, s, 1.0);
    float d = 9.0, bw = 0.36;
    bool lo_x = mod(mask, 2.0) > 0.5, hi_x = mod(floor(mask / 2.0), 2.0) > 0.5, lo_y = mod(floor(mask / 4.0), 2.0) > 0.5, hi_y = mod(floor(mask / 8.0), 2.0) > 0.5;
    bool band_x = (lo_x && l.x < bw) || (hi_x && l.x > 1.0 - bw), band_y = (lo_y && l.y < bw) || (hi_y && l.y > 1.0 - bw);
    if (band_x && band_y) { // at the corner: a rosette, a knot of four loops or a whorl
        vec2 c = vec2(lo_x ? 0.2 : 0.8, lo_y ? 0.2 : 0.8);
        vec2 rp = l - c;
        float cv = pick(s, 24.0, 3.0), th = atan(rp.y, rp.x), rr = length(rp);
        d = min(d, ring(rp, 0.13));
        if (cv < 0.5) {
            if (q >= 1.0) d = min(d, ring(rp, 0.05));
            if (q >= 2.0) d = min(d, abs(rr - (0.09 + 0.025 * cos(th * (style < 1.5 ? 8.0 : 6.0)))));
        } else if (cv < 1.5) {
            if (q >= 1.0) { vec2 ap = abs(rp); d = min(d, min(ring(ap - vec2(0.05, 0.0), 0.04), ring(ap - vec2(0.0, 0.05), 0.04))); }
        } else if (q >= 1.0 && rr < 0.12) d = min(d, abs(fract(rr / 0.04 - th / TAU * 2.0) - 0.5) * 0.04);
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
    if (k > 0.5 && R > 0.2 && length(Q) < R + 0.04) return min(d, centrepiece(Q, R, q, style, s + 17.0));
    float dense = hs(s, 4.0) < 0.5 ? 1.0 : 2.0;
    return min(d, field(aq * dense, Q * dense, q, style, s) / dense);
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
        return band(abs(u + uv.x - N * 0.5), uv.y - 0.2, 0.6, cornice(style, seed, 1.0), q);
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
