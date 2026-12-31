using System.Collections.Generic;
using System.Text.Json;
using Colony.Core.Nature;
using Godot;

namespace ColonyGame;

/// <summary>
/// The animals' 3D models, built from primitive shapes by each kind's <c>look</c> in <c>data/animals.json</c>: a body plan
/// (quadruped, bird, hopper, lizard, shell, scorpion) and its proportions, colours and parts (ears, horns, tail, mane,
/// hump, pattern...). A new animal is a new look: no code. The models are only ever baked into sprites
/// (<see cref="AnimalSprites"/>). Model space: facing +x, y up, the feet on y = 0; a look's <c>scale</c> 1 is a red deer.
/// </summary>
public static partial class AnimalModels
{
    /// <summary>A material per colour (and glow) for the bake: its shader is the sprite baker's.</summary>
    public sealed class Paint
    {
        private readonly Shader _shader;
        private readonly Dictionary<(Color, bool), ShaderMaterial> _made = new();
        public Paint(Shader shader) => _shader = shader;

        /// <summary>A material of its own (a model file's surface sets its texture and the rest).</summary>
        public ShaderMaterial Blank() => new() { Shader = _shader };

        public ShaderMaterial this[Color c, bool glow = false]
        {
            get
            {
                if (_made.TryGetValue((c, glow), out var m)) return m;
                m = new ShaderMaterial { Shader = _shader };
                m.SetShaderParameter("tint", c);
                m.SetShaderParameter("glow", glow ? 1 : 0);
                return _made[(c, glow)] = m;
            }
        }
    }

    /// <summary>A kind's look, read from its JSON with defaults.</summary>
    private sealed class Look
    {
        private readonly JsonElement _e;
        public Look(string json) => _e = JsonDocument.Parse(json).RootElement;
        public float F(string key, float d) => _e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : d;
        public string S(string key, string d = "") => _e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : d;
        public bool B(string key) => _e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
        public bool B(string key, bool d) => _e.TryGetProperty(key, out var v) ? v.ValueKind == JsonValueKind.True : d;
        public bool Has(string key) => _e.TryGetProperty(key, out _);
        public Color C(string key, Color d) => _e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? Color.FromHtml(v.GetString()!) : d;
    }

    /// <summary>The model of one kind, at its size (scale applied).</summary>
    public static ArrayMesh Build(AnimalKind kind, Paint paint, bool fromFile = true)
    {
        var look = new Look(kind.Look);
        var b = new Builder(look, paint);
        switch (look.S("plan", "quadruped"))
        {
            case "bird": b.Bird(); break;
            case "hopper": b.Hopper(); break;
            case "lizard": b.Lizard(); break;
            case "shell": b.Shell(); break;
            case "scorpion": b.Scorpion(); break;
            case "fish": b.Fish(); break;
            case "whale": b.Whale(); break;
            case "squid": b.Squid(); break;
            case "ray": b.Ray(); break;
            case "jelly": b.Jelly(); break;
            case "serpent": b.Serpent(); break;
            case "pinniped": b.Pinniped(); break;
            case "crab": b.Crab(); break;
            default: b.Quadruped(); break;
        }
        float s = look.F("scale", 1f);
        var scaled = new MeshKit.Parts();
        foreach (var (m, at, mat) in b.Parts) scaled.Add(m, new Transform3D(Basis.Identity.Scaled(Vector3.One * s), Vector3.Zero) * at, mat);
        var built = MeshKit.Compose(scaled);
        return (fromFile ? FromFile(kind, paint, built, look) : null) ?? built;
    }

    private sealed partial class Builder
    {
        public readonly MeshKit.Parts Parts = new();
        private readonly Look L;
        private readonly Paint P;
        private readonly Color _body, _belly, _eye;
        private readonly bool _eyeGlow;

        public Builder(Look look, Paint paint)
        {
            L = look;
            P = paint;
            _body = L.C("body", new Color(0.5f, 0.4f, 0.3f));
            _belly = L.C("belly", _body);
            _eye = L.C("eye", new Color(0.08f, 0.06f, 0.05f));
            _eyeGlow = L.B("eyeGlow");
        }

        // ---- Primitives placed by points ------------------------------------------------------------------

        private void Ball(Vector3 at, Vector3 size, Color c, bool glow = false, float rz = 0, float ry = 0, float rx = 0) =>
            Parts.Add(MeshKit.Ball(0.5f, -1, 10), MeshKit.Shaped(at.X, at.Y, at.Z, size, rx, ry, rz), P[c, glow]);

        /// <summary>A tapering rod from one point to another.</summary>
        private void Rod(Vector3 from, Vector3 to, float r0, float r1, Color c, bool glow = false, int seg = 8)
        {
            var d = to - from;
            float len = d.Length();
            if (len < 1e-4f) return;
            var dir = d / len;
            var basis = Mathf.Abs(dir.Dot(Vector3.Up)) > 0.9999f
                ? (dir.Y > 0 ? Basis.Identity : new Basis(Vector3.Right, Mathf.Pi))
                : new Basis(new Quaternion(Vector3.Up, dir));
            // A cylinder's bottom radius is at -y: from (r0) at the bottom, to (r1) at the top.
            Parts.Add(MeshKit.Cone(r0, r1, len, seg), new Transform3D(basis, (from + to) / 2), P[c, glow]);
        }

        private void Box(Vector3 at, Vector3 size, Color c, float rz = 0, float ry = 0, float rx = 0, bool glow = false) =>
            Parts.Add(MeshKit.Box(1, 1, 1), MeshKit.Shaped(at.X, at.Y, at.Z, size, rx, ry, rz), P[c, glow]);

        private static Vector3 V(float x, float y, float z = 0) => new(x, y, z);
        private static Color Dark(Color c, float by = 0.35f) => c.Darkened(by);

        // ---- Heads, shared by every plan ------------------------------------------------------------------

        /// <summary>A head round <paramref name="at"/> (radius <paramref name="r"/>): snout, eyes, ears, horns, beard.</summary>
        private void Head(Vector3 at, float r, bool mammal = true)
        {
            var headColor = L.C("headColor", _body);
            Ball(at, V(r * 2.1f, r * 1.8f, r * 1.7f), headColor);
            float sn = L.F("snout", 1f);
            Vector3 tip = at + V(r * 0.6f + 0.1f * sn, -r * 0.3f);
            if (mammal && sn > 0.05f)
            {
                Rod(at + V(r * 0.3f, -r * 0.15f), tip, r * 0.62f, r * 0.42f, headColor);
                Ball(tip + V(r * 0.05f, r * 0.05f), V(r * 0.5f, r * 0.45f, r * 0.6f), Dark(headColor, 0.6f)); // the nose
            }
            // Eyes (a glow shows from afar).
            float eyeR = r * (_eyeGlow ? 0.3f : 0.22f);
            for (int s = -1; s <= 1; s += 2)
                Ball(at + V(r * 0.55f, r * 0.3f, s * r * 0.62f), V(eyeR, eyeR, eyeR), _eye, _eyeGlow);
            if (mammal) Ears(at, r);
            Horns(at, r, tip);
            if (L.Has("trunk"))
            {
                var c = L.C("trunk", _body);
                var a = at + V(r * 0.8f, -r * 0.2f);
                var m = a + V(r * 0.5f, -r * 1.3f);
                var e = m + V(r * 0.15f, -r * 1.2f);
                Rod(a, m, r * 0.42f, r * 0.32f, c);
                Rod(m, e, r * 0.32f, r * 0.22f, c);
            }
            if (L.Has("beard")) Rod(at + V(r * 0.5f, -r * 0.7f), at + V(r * 0.35f, -r * 1.9f), r * 0.32f, r * 0.05f, L.C("beard", _body));
        }

        private void Ears(Vector3 head, float r)
        {
            string kind = L.S("ears", "point");
            float es = L.F("earSize", 1f);
            var c = _body;
            for (int s = -1; s <= 1; s += 2)
            {
                var root = head + V(-r * 0.25f, r * 0.7f, s * r * 0.5f);
                switch (kind)
                {
                    case "point":
                        Rod(root, root + V(-r * 0.15f, r * 0.75f * es, s * r * 0.25f), r * 0.28f * es, r * 0.03f, c, seg: 6);
                        break;
                    case "long":
                        Ball(root + V(-r * 0.25f, r * 1.0f * es, s * r * 0.15f), V(r * 0.45f, r * 2.1f * es, r * 0.22f), c, rz: 0.25f, rx: -s * 0.15f);
                        break;
                    case "round":
                        Ball(root + V(0, r * 0.2f * es), V(r * 0.15f, r * 0.55f * es, r * 0.55f * es), c);
                        break;
                    case "droop":
                        Ball(root + V(0, -r * 0.2f, s * r * 0.45f), V(r * 0.35f, r * 0.9f * es, r * 0.18f), c, rx: s * 0.5f);
                        break;
                }
            }
        }

        private void Horns(Vector3 head, float r, Vector3 snoutTip)
        {
            string kind = L.S("horns");
            if (kind == "") return;
            float hs = L.F("hornSize", 1f);
            var c = L.C("horn", new Color(0.85f, 0.8f, 0.7f));
            bool glow = L.B("hornGlow");
            for (int s = -1; s <= 1; s += 2)
            {
                var root = head + V(-r * 0.05f, r * 0.75f, s * r * 0.35f);
                switch (kind)
                {
                    case "antlers":
                    {
                        var mid = root + V(-r * 0.6f * hs, r * 1.4f * hs, s * r * 0.7f * hs);
                        var top = mid + V(r * 0.2f * hs, r * 1.2f * hs, s * r * 0.5f * hs);
                        Rod(root, mid, r * 0.12f, r * 0.09f, c, glow, 5);
                        Rod(mid, top, r * 0.09f, r * 0.04f, c, glow, 5);
                        Rod(mid, mid + V(r * 0.8f * hs, r * 0.5f * hs, s * r * 0.1f), r * 0.07f, r * 0.03f, c, glow, 5);
                        Rod(root + (mid - root) * 0.45f, root + (mid - root) * 0.45f + V(r * 0.7f * hs, r * 0.3f * hs), r * 0.07f, r * 0.03f, c, glow, 5);
                        break;
                    }
                    case "straight":
                        Rod(root, root + V(-r * 0.9f * hs, r * 1.3f * hs, s * r * 0.2f * hs), r * 0.17f, r * 0.02f, c, glow, 6);
                        break;
                    case "curl":
                    {
                        // A ram's horn: a ring stood on its side at the head's flank.
                        var at = head + V(-r * 0.25f, r * 0.25f, s * r * 0.95f);
                        Parts.Add(MeshKit.Ring(r * 0.3f * hs, r * 0.68f * hs, 12), new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2), at), P[c, glow]);
                        break;
                    }
                    case "great":
                    {
                        var side = root + V(0, r * 0.1f, s * r * 1.3f * hs);
                        Rod(root, side, r * 0.24f, r * 0.17f, c, glow, 6);
                        Rod(side, side + V(r * 1.0f * hs, r * 0.8f * hs, s * r * 0.15f), r * 0.17f, r * 0.02f, c, glow, 6);
                        break;
                    }
                    case "palmate":
                    {
                        var side = root + V(-r * 0.1f, r * 0.3f, s * r * 0.9f * hs);
                        Rod(root, side, r * 0.12f, r * 0.12f, c, glow, 5);
                        Box(side + V(-r * 0.1f, r * 0.35f * hs, s * r * 0.6f * hs), V(r * 1.3f * hs, r * 0.1f, r * 1.2f * hs), c, rx: -s * 0.5f, glow: glow);
                        break;
                    }
                    case "ossicones":
                        Rod(root, root + V(-r * 0.1f, r * 0.7f * hs, s * r * 0.05f), r * 0.1f, r * 0.09f, c, glow, 5);
                        Ball(root + V(-r * 0.1f, r * 0.75f * hs, s * r * 0.05f), V(r * 0.24f, r * 0.24f, r * 0.24f), Dark(c, 0.3f));
                        break;
                    case "sabres":
                    {
                        var jaw = snoutTip + V(-r * 0.35f, -r * 0.1f, s * r * 0.22f);
                        Rod(jaw, jaw + V(r * 0.1f, -r * 1.2f * hs, 0), r * 0.09f, r * 0.02f, c, glow, 5);
                        break;
                    }
                    case "tusks":
                    {
                        var jaw = snoutTip + V(-r * 0.2f, -r * 0.2f, s * r * 0.3f);
                        var bend = jaw + V(r * 0.6f * hs, -r * 0.5f * hs, s * r * 0.15f * hs);
                        Rod(jaw, bend, r * 0.14f * Mathf.Min(hs, 1.4f), r * 0.1f, c, glow, 6);
                        if (hs > 1.2f) Rod(bend, bend + V(r * 0.7f * hs, r * 0.6f * hs, -s * r * 0.2f * hs), r * 0.1f, r * 0.02f, c, glow, 6);
                        else Rod(bend, bend + V(r * 0.15f, r * 0.4f * hs), r * 0.1f, r * 0.02f, c, glow, 5);
                        break;
                    }
                }
            }
            if (kind == "nose") // a rhino's: on the snout, then a small one behind it
            {
                Rod(snoutTip + V(-r * 0.15f, r * 0.2f), snoutTip + V(r * 0.05f, r * 1.4f * hs), r * 0.3f, r * 0.02f, c, glow, 7);
                Rod(snoutTip + V(-r * 0.6f, r * 0.35f), snoutTip + V(-r * 0.6f, r * 0.85f * hs), r * 0.2f, r * 0.02f, c, glow, 6);
            }
            if (kind == "single")
                Rod(head + V(r * 0.45f, r * 0.7f), head + V(r * 1.2f * hs, r * 1.9f * hs), r * 0.14f, r * 0.01f, c, glow, 6);
        }

        // ---- Tails ----------------------------------------------------------------------------------------

        private void Tail(Vector3 root, float r, float lowDir = -1f)
        {
            string kind = L.S("tail", "stub");
            float tl = L.F("tailLength", 1f);
            var c = L.C("tailColor", _body);
            var tipColor = L.C("tailTip", c);
            bool tipGlow = L.B("tipGlow");
            Vector3 end;
            switch (kind)
            {
                case "stub":
                    Ball(root + V(r * 0.25f, r * 0.05f), V(r * 0.8f, r * 0.55f, r * 0.5f), c); // set into the rump (out at its tip it hung loose)
                    return;
                case "thin":
                    end = root + V(-r * 0.7f * tl, -r * 1.6f * tl);
                    Rod(root, end, r * 0.09f, r * 0.04f, c, seg: 5);
                    break;
                case "tuft":
                    end = root + V(-r * 0.7f * tl, -r * 1.7f * tl);
                    Rod(root, end, r * 0.09f, r * 0.05f, _body, seg: 5);
                    Ball(end, V(r * 0.35f, r * 0.55f, r * 0.35f), c, tipGlow);
                    return;
                case "bushy":
                    end = root + V(-r * 2.0f * tl, -r * 0.9f * tl);
                    Ball((root + end) / 2, V(r * 2.4f * tl, r * 0.8f, r * 0.8f), c, rz: Mathf.Atan2(0.9f, 2.0f));
                    break;
                case "long":
                    end = root + V(-r * 2.6f * tl, -r * 1.4f * tl);
                    var mid = root + V(-r * 1.5f * tl, -r * 0.5f * tl);
                    Rod(root, mid, r * 0.22f, r * 0.15f, c, seg: 6);
                    Rod(mid, end, r * 0.15f, r * 0.05f, c, seg: 6);
                    break;
                case "club":
                    end = root + V(-r * 2.2f * tl, -r * 0.6f * tl);
                    Rod(root, end, r * 0.3f, r * 0.15f, c, seg: 6);
                    Ball(end, V(r * 0.8f, r * 0.6f, r * 0.8f), Dark(c, 0.15f));
                    return;
                case "paddle":
                    end = root + V(-r * 1.4f * tl, -r * 0.3f);
                    Box((root + end) / 2, V(r * 1.4f * tl, r * 0.15f, r * 0.8f), c, rz: 0.15f);
                    return;
                case "fan":
                    Ball(root + V(-r * 0.4f, r * 0.8f), V(r * 0.5f, r * 2.0f, r * 1.4f), c, rz: 0.5f);
                    return;
                default:
                    return;
            }
            if (L.Has("tailTip") || tipGlow) Ball(end, V(r * 0.45f, r * 0.45f, r * 0.45f), tipColor, tipGlow);
        }

        // ---- Coats ----------------------------------------------------------------------------------------

        /// <summary>A pattern over an egg-shaped body (centre <paramref name="at"/>, half sizes <paramref name="half"/>).</summary>
        private void Pattern(Vector3 at, Vector3 half, float tilt, float legTop, float legX, float legZ)
        {
            string kind = L.S("pattern");
            if (kind == "") return;
            var c = L.C("patternColor", Dark(_body));
            // A point on the body's surface at (u along, v round from the top): u in -1..1, v in radians.
            Vector3 On(float u, float v, float lift = 1.02f)
            {
                float ring = Mathf.Sqrt(Mathf.Max(0.05f, 1 - u * u));
                var p = V(u * half.X, Mathf.Cos(v) * half.Y * ring * lift, Mathf.Sin(v) * half.Z * ring * lift);
                return at + new Basis(Vector3.Back, tilt) * p;
            }
            switch (kind)
            {
                case "stripes":
                    for (float u = -0.75f; u <= 0.8f; u += 0.22f)
                        Ball(at + new Basis(Vector3.Back, tilt) * V(u * half.X, 0, 0), V(half.X * 0.08f, half.Y * 2.06f * Mathf.Sqrt(1 - u * u), half.Z * 2.06f * Mathf.Sqrt(1 - u * u)), c, rz: tilt + 0.25f);
                    break;
                case "spots":
                case "patches":
                {
                    bool big = kind == "patches";
                    int i = 0;
                    for (float u = -0.7f; u <= 0.75f; u += big ? 0.32f : 0.24f)
                        for (float v = -1.3f; v <= 1.31f; v += big ? 0.65f : 0.52f)
                        {
                            float jitter = ((i++ * 37) % 7 - 3) * 0.03f;
                            float sz = (big ? 0.42f : 0.2f) * half.Y;
                            Ball(On(u + jitter, v + jitter), V(sz, sz * 0.6f, sz), c);
                        }
                    break;
                }
                case "legstripes":
                    for (int s = -1; s <= 1; s += 2)
                        for (float y = legTop * 0.35f; y <= legTop * 0.9f; y += legTop * 0.14f)
                            Rod(V(-legX, y, s * legZ), V(-legX, y + legTop * 0.06f, s * legZ), half.Y * 0.32f, half.Y * 0.32f, c, seg: 6);
                    break;
                case "quills":
                    for (float u = -0.8f; u <= 0.6f; u += 0.2f)
                        for (float v = -1.0f; v <= 1.01f; v += 0.5f)
                        {
                            var root = On(u, v, 0.95f);
                            Rod(root, root + V(-half.Y * 0.7f, half.Y * 0.5f * Mathf.Cos(v), half.Y * 0.5f * Mathf.Sin(v)), half.Y * 0.08f, 0.002f, c, seg: 4);
                        }
                    break;
                case "plates":
                    for (float u = -0.7f; u <= 0.71f; u += 0.28f)
                        Box(On(u, 0, 1.0f), V(half.X * 0.18f, half.Y * 0.35f, half.Z * 0.9f), c, rz: tilt);
                    break;
                case "spines":
                    for (float u = -0.8f; u <= 0.81f; u += 0.2f)
                    {
                        var root = On(u, 0, 0.95f);
                        Rod(root, root + V(-half.Y * 0.2f, half.Y * 0.7f), half.Y * 0.14f, 0.002f, c, seg: 4);
                    }
                    break;
            }
        }

        // ---- Plans ----------------------------------------------------------------------------------------

        public void Quadruped()
        {
            float lenK = L.F("length", 1f), girth = L.F("girth", 1f), legsK = L.F("legs", 1f), neckK = L.F("neck", 0.6f);
            float headK = L.F("head", 1f), thick = L.F("legThick", 1f), rear = L.F("rear", 0f);
            float bodyLen = 0.62f * lenK, bodyR = 0.13f * girth, legLen = 0.34f * legsK, legR = 0.032f * thick;
            float tilt = -rear * 0.35f;                     // a sloping back: hyenas and boars stand higher in front
            float bodyY = legLen + bodyR * 0.75f;
            var bodyAt = V(0, bodyY);
            var basis = new Basis(Vector3.Back, tilt);
            Vector3 Along(float x, float y, float z = 0) => bodyAt + basis * V(x, y, z);
            var half = V(bodyLen * 0.55f, bodyR, bodyR * 0.9f);
            Ball(bodyAt, half * 2, _body, rz: tilt);
            if (_belly != _body) Ball(Along(0, -bodyR * 0.35f), V(bodyLen * 0.85f, bodyR * 1.3f, bodyR * 1.6f), _belly, rz: tilt);
            // Legs, from under the body to the ground.
            var legColor = L.C("legColor", _body);
            float lx = bodyLen * 0.36f, lz = bodyR * 0.55f;
            for (int fx = -1; fx <= 1; fx += 2)
                for (int s = -1; s <= 1; s += 2)
                {
                    if (fx < 0 && L.Has("merTail")) continue; // (a hippocampus is a fish behind)
                    var top = Along(fx * lx, -bodyR * 0.3f, s * lz);
                    Rod(top, V(top.X, 0, top.Z), legR * 1.25f, legR * 0.85f, legColor, seg: 6);
                    Ball(V(top.X + legR * 0.4f, legR * 0.6f, top.Z), V(legR * 2.4f, legR * 1.3f, legR * 2.1f), Dark(legColor, 0.45f)); // hoof or paw
                }
            if (L.Has("skirt"))
            {
                var sk = L.C("skirt", _belly);
                Rod(Along(0, -bodyR * 0.2f), V(0, legLen * 0.62f), bodyR * 0.95f, bodyR * 1.0f, sk, seg: 10);
                Parts[^1] = (Parts[^1].Mesh, new Transform3D(Parts[^1].At.Basis.Scaled(V(lenK * 1.7f, 1, 1)), Parts[^1].At.Origin), Parts[^1].Mat);
            }
            Pattern(bodyAt, half, tilt, legLen, lx, lz);
            // Hump over the shoulders.
            if (L.Has("hump"))
            {
                float hz = L.F("humpSize", 1f);
                Ball(Along(bodyLen * 0.22f, bodyR * 0.75f), V(bodyLen * 0.45f * hz, bodyR * 1.2f * hz, bodyR * 1.3f), L.C("hump", _body), rz: tilt);
            }
            // Neck, then head.
            float neckLen = 0.06f + 0.17f * neckK;
            float neckTilt = Mathf.DegToRad(L.F("neckTilt", 35f + 15f * Mathf.Min(neckK, 1.5f)));
            var shoulder = Along(bodyLen * 0.42f, bodyR * 0.25f);
            var neckEnd = shoulder + V(Mathf.Cos(neckTilt), Mathf.Sin(neckTilt)) * neckLen;
            float neckR = Mathf.Min(bodyR * 0.55f, 0.05f + 0.04f / Mathf.Max(neckK, 0.5f)) * Mathf.Max(girth * 0.8f, 0.8f);
            Rod(shoulder, neckEnd, neckR * 1.15f, neckR * 0.85f, L.C("neckColor", _body));
            if (L.Has("mane"))
            {
                var mc = L.C("mane", _body);
                bool mg = L.B("maneGlow");
                Rod(shoulder + V(-neckR * 0.3f, neckR * 0.6f), neckEnd + V(-neckR * 0.4f, neckR * 0.7f), neckR * 0.75f, neckR * 0.5f, mc, mg);
                if (neckK < 0.8f) Ball(shoulder + V(0, neckR * 0.3f), V(neckR * 3.2f, neckR * 3.2f, neckR * 3.4f), mc, mg); // a ruff
            }
            float headR = 0.065f * headK;
            var headAt = neckEnd + V(headR * 0.6f, headR * 0.2f);
            Head(headAt, headR);
            if (L.Has("merTail")) MerTail(Along(-bodyLen * 0.4f, 0), bodyR, bodyLen);
            else Tail(Along(-bodyLen * 0.52f, bodyR * 0.35f), bodyR * 0.6f);
        }

        public void Bird()
        {
            if (L.B("upright")) { UprightBird(); return; }
            float girth = L.F("girth", 1f), legsK = L.F("legs", 1f), neckK = L.F("neck", 1f), headK = L.F("head", 1f);
            float bodyR = 0.12f * girth, legLen = 0.22f * legsK;
            float bodyY = legLen + bodyR * 0.85f;
            var bodyAt = V(0, bodyY);
            var wing = L.C("wing", _body);
            var legC = L.C("leg", new Color(0.8f, 0.6f, 0.3f));
            Ball(bodyAt, V(bodyR * 2.6f, bodyR * 2.0f, bodyR * 1.9f), _body, rz: 0.15f);
            if (_belly != _body) Ball(bodyAt + V(bodyR * 0.2f, -bodyR * 0.35f), V(bodyR * 2.0f, bodyR * 1.4f, bodyR * 1.7f), _belly);
            for (int s = -1; s <= 1; s += 2)
            {
                if (L.B("spread"))
                {
                    // Wings held out, gliding (fliers): a long flat blade out each side, its tip swept back.
                    float span = bodyR * 3.2f * L.F("span", 1f);
                    Egg(bodyAt + V(-bodyR * 0.1f, bodyR * 0.45f, s * (bodyR * 0.6f + span * 0.5f)), V(bodyR * 1.7f, bodyR * 0.22f, span), wing, ry: s * 0.25f);
                    Egg(bodyAt + V(-bodyR * 0.6f, bodyR * 0.5f, s * (bodyR * 0.6f + span * 0.95f)), V(bodyR * 1.1f, bodyR * 0.16f, span * 0.4f), L.C("wingTips", wing), ry: s * 0.5f);
                }
                else
                { Ball(bodyAt + V(-bodyR * 0.15f, bodyR * 0.1f, s * bodyR * 0.85f), V(bodyR * 2.2f, bodyR * 1.1f, bodyR * 0.35f), wing, rz: 0.2f);
                if (L.Has("wingTips")) Ball(bodyAt + V(-bodyR * 1.1f, bodyR * 0.3f, s * bodyR * 0.85f), V(bodyR * 0.8f, bodyR * 0.6f, bodyR * 0.3f), L.C("wingTips", wing)); }
                var hip = bodyAt + V(0, -bodyR * 0.7f, s * bodyR * 0.35f);
                var knee = V(hip.X + legLen * 0.1f, legLen * 0.5f, hip.Z);
                Rod(hip, knee, bodyR * 0.2f * Mathf.Max(legsK * 0.6f, 0.5f), bodyR * 0.1f, legC, seg: 5);
                Rod(knee, V(knee.X - legLen * 0.05f, 0.01f, hip.Z), bodyR * 0.1f, bodyR * 0.08f, legC, seg: 5);
                Box(V(knee.X + bodyR * 0.1f, 0.01f, hip.Z), V(bodyR * 0.6f, 0.02f, bodyR * 0.35f), legC);
            }
            // Neck up and forward, the head on it.
            float neckLen = 0.05f + 0.13f * neckK;
            var root = bodyAt + V(bodyR * 0.9f, bodyR * 0.5f);
            var top = root + V(neckLen * 0.25f, neckLen);
            var neckC = L.C("neckColor", _body);
            Rod(root, top, bodyR * 0.42f, bodyR * 0.28f, neckC);
            float headR = 0.045f * headK;
            var headAt = top + V(headR * 0.3f, headR * 0.4f);
            Ball(headAt, V(headR * 2.1f, headR * 1.9f, headR * 1.8f), L.C("headColor", neckC));
            float bk = L.F("beakSize", 1f);
            Rod(headAt + V(headR * 0.6f, -headR * 0.1f), headAt + V(headR * (0.9f + 1.0f * bk), -headR * 0.45f), headR * 0.45f * Mathf.Min(bk, 1.4f), headR * 0.08f, L.C("beak", new Color(0.85f, 0.65f, 0.3f)), seg: 6);
            for (int s = -1; s <= 1; s += 2) Ball(headAt + V(headR * 0.4f, headR * 0.3f, s * headR * 0.65f), V(headR * 0.3f, headR * 0.3f, headR * 0.3f), _eye, _eyeGlow);
            if (L.Has("crest"))
            {
                float h = L.B("crestTall") ? 2.4f : 1.2f;
                Box(headAt + V(-headR * 0.1f, headR * (0.6f + 0.45f * h)), V(headR * 1.2f, headR * h, headR * 0.25f), L.C("crest", Colors.Red), rz: 0.2f);
            }
            if (L.Has("wattle")) Ball(headAt + V(headR * 0.3f, -headR * 1.4f), V(headR * 0.5f, headR * 1.1f, headR * 0.4f), L.C("wattle", Colors.Red));
            Tail(bodyAt + V(-bodyR * 1.2f, bodyR * 0.25f), bodyR * 0.6f);
        }

        public void Hopper()
        {
            float headK = L.F("head", 1f);
            var hip = V(-0.08f, 0.24f);
            // The body leans forward and up; big haunches and feet; small arms; a thick tail on the ground.
            Ball(V(0.0f, 0.42f), V(0.3f, 0.44f, 0.25f), _body, rz: -0.55f);
            if (_belly != _body) Ball(V(0.05f, 0.4f), V(0.2f, 0.34f, 0.2f), _belly, rz: -0.55f);
            for (int s = -1; s <= 1; s += 2)
            {
                Ball(hip + V(0, 0, s * 0.09f), V(0.28f, 0.22f, 0.12f), _body);
                Box(V(0.04f, 0.025f, s * 0.08f), V(0.26f, 0.05f, 0.07f), Dark(_body, 0.2f));
                Rod(V(0.1f, 0.5f, s * 0.07f), V(0.17f, 0.36f, s * 0.08f), 0.025f, 0.018f, _body, seg: 5);
            }
            Rod(V(-0.15f, 0.2f), V(-0.55f, 0.03f), 0.07f, 0.025f, L.C("tailColor", _body));
            float headR = 0.07f * headK;
            var neckTop = V(0.12f, 0.72f);
            Rod(V(0.05f, 0.6f), neckTop, 0.06f, 0.045f, _body);
            Head(neckTop + V(headR * 0.5f, headR * 0.3f), headR);
        }

        public void Lizard()
        {
            float lenK = L.F("length", 1f), girth = L.F("girth", 1f), legsK = L.F("legs", 1f), headK = L.F("head", 1f);
            float bodyLen = 0.55f * lenK, bodyR = 0.12f * girth, legLen = 0.12f * legsK;
            float bodyY = legLen + bodyR * 0.6f;
            var bodyAt = V(0, bodyY);
            var half = V(bodyLen * 0.55f, bodyR, bodyR * 1.15f);
            Ball(bodyAt, half * 2, _body);
            if (_belly != _body) Ball(bodyAt + V(0, -bodyR * 0.4f), V(bodyLen * 0.95f, bodyR * 1.2f, bodyR * 2.1f), _belly);
            bool hind = !L.Has("hindLegs") || L.B("hindLegs");
            for (int fx = -1; fx <= 1; fx += 2)
            {
                if (fx < 0 && !hind) continue;
                for (int s = -1; s <= 1; s += 2)
                {
                    var top = bodyAt + V(fx * bodyLen * 0.34f, -bodyR * 0.2f, s * bodyR * 0.8f);
                    var knee = top + V(0, legLen * 0.2f, s * legLen * 1.1f);
                    Rod(top, knee, bodyR * 0.32f, bodyR * 0.26f, _body, seg: 5);
                    Rod(knee, V(knee.X + legLen * 0.2f, 0.01f, knee.Z), bodyR * 0.26f, bodyR * 0.2f, _body, seg: 5);
                }
            }
            Pattern(bodyAt, half, 0, legLen, 0, 0);
            // The head straight ahead on a short neck; a bill for a platypus.
            float headR = 0.055f * headK;
            var headAt = bodyAt + V(bodyLen * 0.55f + headR * 1.1f, bodyR * 0.15f);
            Rod(bodyAt + V(bodyLen * 0.4f, 0), headAt, bodyR * 0.8f, headR * 0.9f, _body);
            Ball(headAt, V(headR * 2.4f, headR * 1.6f, headR * 1.8f), L.C("headColor", _body));
            if (L.Has("bill")) Box(headAt + V(headR * 1.6f, -headR * 0.15f), V(headR * 2.0f, headR * 0.35f, headR * 1.5f), L.C("bill", Colors.Black));
            else
            {
                // A long toothed snout for a crocodile (jaws), a short one for the rest.
                float jaws = L.F("jaws", 1f);
                var tip = headAt + V(headR * (0.6f + 1.3f * jaws), -headR * 0.3f);
                Rod(headAt + V(headR * 0.6f, -headR * 0.1f), tip, headR * 0.7f, headR * (jaws > 1.2f ? 0.3f : 0.4f), _body);
                if (jaws > 1.2f)
                    for (int i = 1; i <= 4; i++)
                        for (int s = -1; s <= 1; s += 2)
                        {
                            var root = headAt + V(headR * (0.8f + 1.1f * jaws * i / 5f), -headR * 0.38f, s * headR * 0.32f);
                            Rod(root, root + V(0, -headR * 0.25f), headR * 0.07f, 0.002f, new Color(0.94f, 0.92f, 0.85f), seg: 4);
                        }
            }
            for (int s = -1; s <= 1; s += 2) Ball(headAt + V(headR * 0.5f, headR * 0.45f, s * headR * 0.7f), V(headR * 0.4f, headR * 0.4f, headR * 0.4f), _eye, _eyeGlow);
            if (L.Has("gills")) // an axolotl's: three feathery stalks a side
                for (int s = -1; s <= 1; s += 2)
                    for (int i = 0; i < 3; i++)
                    {
                        var root = headAt + V(-headR * 0.6f, headR * (0.4f - i * 0.35f), s * headR * 0.8f);
                        Rod(root, root + V(-headR * 1.0f, headR * (0.9f - i * 0.45f), s * headR * 1.3f), headR * 0.24f, headR * 0.08f, L.C("gills", Colors.Red), seg: 4);
                    }
            if (L.Has("crest"))
            {
                var c = L.C("crest", Colors.Yellow);
                if (L.B("crown"))
                    for (int i = 0; i < 5; i++)
                    {
                        float a = Mathf.Pi * (i / 4f - 0.5f);
                        var root = headAt + V(-headR * 0.3f + Mathf.Sin(a) * 0.0f, headR * 0.65f, Mathf.Sin(a) * headR * 0.6f);
                        Rod(root, root + V(-headR * 0.25f, headR * 0.9f, Mathf.Sin(a) * headR * 0.5f), headR * 0.2f, 0.003f, c, seg: 4);
                    }
                else Box(headAt + V(-headR * 0.5f, headR * 0.85f), V(headR * 1.6f, headR * 0.7f, headR * 0.15f), c, rz: -0.2f);
            }
            Horns(headAt, headR, headAt + V(headR * 1.9f, -headR * 0.3f));
            // The tail along the ground.
            string tail = L.S("tail", "long");
            float tl = L.F("tailLength", 1f);
            var root0 = bodyAt + V(-bodyLen * 0.5f, 0);
            if (tail == "paddle") Box(root0 + V(-bodyLen * 0.3f * tl, -bodyR * 0.3f), V(bodyLen * 0.6f * tl, bodyR * 0.35f, bodyR * 1.6f), L.C("tailColor", _body));
            else
            {
                var mid = root0 + V(-bodyLen * 0.38f * tl, -bodyY * 0.5f, bodyR * 0.3f);
                var end = mid + V(-bodyLen * 0.38f * tl, -bodyY * 0.35f, -bodyR * 0.6f);
                Rod(root0, mid, bodyR * 0.85f, bodyR * 0.5f, _body, seg: 7);
                Rod(mid, end, bodyR * 0.5f, bodyR * 0.08f, _body, seg: 6);
            }
        }

        public void Shell()
        {
            float dome = L.F("dome", 0.8f), legsK = L.F("legs", 1f), neckK = L.F("neck", 0.5f), headK = L.F("head", 1f);
            var shell = L.C("shell", Dark(_body, 0.2f));
            float r = 0.2f, legLen = 0.07f * legsK;
            var at = V(0, legLen + r * 0.35f * dome);
            Ball(at, V(r * 2.3f, r * 1.4f * dome, r * 1.9f), shell);
            Ball(at + V(0, -r * 0.3f), V(r * 2.2f, r * 0.45f, r * 1.8f), Dark(shell, 0.25f)); // the rim
            if (L.B("bands"))
                for (float u = -0.5f; u <= 0.51f; u += 0.25f)
                    Ball(at + V(u * r * 1.15f, 0, 0), V(r * 0.12f, r * 1.44f * dome * Mathf.Sqrt(1 - u * u), r * 1.94f * Mathf.Sqrt(1 - u * u)), Dark(shell, 0.4f));
            for (int fx = -1; fx <= 1; fx += 2)
                for (int s = -1; s <= 1; s += 2)
                {
                    var top = at + V(fx * r * 0.6f, -r * 0.3f, s * r * 0.65f);
                    if (L.B("flippers")) // a sea turtle's: long paddles in front, short behind
                        Egg(top + V(fx * r * 0.2f, -r * 0.05f, s * r * (fx > 0 ? 0.75f : 0.35f)), V(r * (fx > 0 ? 0.6f : 0.45f), r * 0.1f, r * (fx > 0 ? 1.5f : 0.7f)), _body, ry: s * (fx > 0 ? 0.5f : -0.4f));
                    else Rod(top, V(top.X, 0, top.Z + s * r * 0.08f), r * 0.17f * legsK, r * 0.15f, _body, seg: 6);
                }
            if (L.B("ridge")) // a snapping turtle's: rows of knobs along its shell
                for (int row = -1; row <= 1; row++)
                    for (float u = -0.7f; u <= 0.71f; u += 0.28f)
                        Rod(at + V(u * r * 1.1f, r * 0.62f * dome * (row == 0 ? 1f : 0.85f), row * r * 0.4f), at + V(u * r * 1.1f - r * 0.06f, r * 0.62f * dome * (row == 0 ? 1f : 0.85f) + r * 0.18f, row * r * 0.4f), r * 0.07f, 0.004f, Dark(shell, 0.3f), seg: 4);
            float headR = 0.045f * headK;
            var neckRoot = at + V(r * 1.0f, -r * 0.1f);
            var neckEnd = neckRoot + V(0.07f + 0.08f * neckK, 0.03f + 0.07f * neckK);
            Rod(neckRoot, neckEnd, headR * 0.85f, headR * 0.7f, _body);
            var headAt = neckEnd + V(headR * 0.5f, headR * 0.2f);
            Head(headAt, headR, mammal: L.S("ears") != "");
            Tail(at + V(-r * 1.1f, -r * 0.2f), r * 0.3f);
        }

        /// <summary>
        /// Many-legged beasts: a scorpion by default; options make spiders, centipedes, beetles, crickets and mantises:
        /// segments (body plates), legPairs, legLength, claws (false: none), tail ("sting", "none"), shell (a domed back),
        /// feelers, mantis (raised blade arms), eyes (a cluster).
        /// </summary>
        public void Scorpion()
        {
            var claw = L.C("claw", _body);
            var sting = L.C("sting", Colors.Orange);
            int segs = Mathf.Clamp((int)L.F("segments", 3), 1, 14), pairs = Mathf.Clamp((int)L.F("legPairs", 4), 2, 14);
            float legK = L.F("legLength", 1f), seg = 0.12f * L.F("segmentLength", 1f);
            float y = 0.08f * Mathf.Max(0.6f, legK);
            float front = seg * (segs - 1) * 0.5f;
            for (int i = 0; i < segs; i++) // the body: plates nose to tail
                Ball(V(front - i * seg, y, 0), V(Mathf.Max(seg * 1.35f, 0.08f), 0.07f, 0.17f - Mathf.Min(i, 4) * 0.02f), i == 0 ? L.C("head", _body) : _body);
            if (L.Has("shell")) // a beetle's domed wing-case over the back
                Ball(V(-seg * 0.3f, y + 0.05f, 0), V(seg * segs * 1.25f, 0.13f, 0.24f), L.C("shell", _body), L.B("shellGlow"));
            if (L.Has("abdomen")) // a spider's great hind body
                Ball(V(-front - seg * 1.2f, y + 0.04f, 0), V(0.26f, 0.2f, 0.22f), L.C("abdomen", _body), L.B("abdomenGlow"));
            for (int s = -1; s <= 1; s += 2)
            {
                for (int l = 0; l < pairs; l++)
                {
                    float lx = pairs == 1 ? 0 : front + 0.02f - l * (front * 2 + 0.04f) / (pairs - 1);
                    var top = V(lx, y, s * 0.07f);
                    var knee = top + V(0.02f, 0.06f * legK, s * 0.12f * legK);
                    Rod(top, knee, 0.014f, 0.012f, L.C("legs", _body), seg: 4);
                    Rod(knee, V(knee.X - 0.03f, 0.0f, knee.Z + s * 0.06f * legK), 0.012f, 0.006f, L.C("legs", _body), seg: 4);
                }
                var shoulder = V(front + seg * 0.5f, y, s * 0.06f);
                if (L.B("mantis"))
                {
                    // Raised blades folded before the face.
                    var elbow = shoulder + V(0.05f, 0.16f, s * 0.03f);
                    Rod(shoulder, elbow, 0.018f, 0.016f, claw, seg: 5);
                    Rod(elbow, elbow + V(0.06f, -0.12f, 0), 0.016f, 0.004f, claw, seg: 5);
                }
                else if (L.B("claws", true))
                {
                    // Claws forward on their arms.
                    var elbow = shoulder + V(0.08f, 0.02f, s * 0.08f);
                    var hand = elbow + V(0.1f, 0.01f, -s * 0.02f);
                    Rod(shoulder, elbow, 0.02f, 0.018f, claw, seg: 5);
                    Rod(elbow, hand, 0.018f, 0.025f, claw, seg: 5);
                    Ball(hand + V(0.04f, 0, 0), V(0.1f, 0.05f, 0.06f), claw);
                    Rod(hand + V(0.06f, 0, s * 0.02f), hand + V(0.13f, 0, s * 0.01f), 0.016f, 0.004f, claw, seg: 4);
                    Rod(hand + V(0.06f, 0, -s * 0.02f), hand + V(0.12f, 0, -s * 0.025f), 0.014f, 0.004f, claw, seg: 4);
                }
                if (L.B("feelers"))
                {
                    var root = V(front + seg * 0.6f, y + 0.03f, s * 0.03f);
                    var mid = root + V(0.12f, 0.12f, s * 0.06f);
                    Rod(root, mid, 0.008f, 0.006f, _body, seg: 4);
                    Rod(mid, mid + V(0.14f, 0.02f, s * 0.05f), 0.006f, 0.003f, _body, seg: 4);
                }
                if (L.B("eyes")) // a cluster of small eyes
                    for (int i = 0; i < 3; i++)
                        Ball(V(front + seg * 0.62f, y + 0.02f + i * 0.015f, s * (0.015f + i * 0.012f)), V(0.018f, 0.018f, 0.018f), _eye, _eyeGlow);
            }
            if (!L.B("eyes"))
                for (int s = -1; s <= 1; s += 2)
                    Ball(V(front + seg * 0.62f, y + 0.03f, s * 0.04f), V(0.02f, 0.02f, 0.02f), _eye, _eyeGlow);
            if (L.S("tail", "sting") != "sting") return;
            // The tail arches up and over the back to the sting.
            var p = V(-front - seg * 0.5f - 0.02f, y);
            float a = 0.4f;
            for (int i = 0; i < 5; i++)
            {
                a += 0.42f;
                var n = p + V(-Mathf.Cos(a) * 0.07f, Mathf.Sin(a) * 0.07f);
                Rod(p, n, 0.032f - i * 0.003f, 0.029f - i * 0.003f, _body, seg: 6);
                Ball(n, V(0.05f - i * 0.005f, 0.05f - i * 0.005f, 0.05f - i * 0.005f), _body);
                p = n;
            }
            Ball(p + V(0.03f, 0.01f), V(0.06f, 0.05f, 0.05f), sting);
            Rod(p + V(0.05f, 0), p + V(0.09f, -0.04f), 0.012f, 0.002f, Dark(sting, 0.4f), seg: 4);
        }
    }
}
