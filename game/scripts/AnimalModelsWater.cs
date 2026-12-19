using Godot;

namespace ColonyGame;

/// <summary>
/// The water's body plans (docs/design/wildlife.md, Drawing): fish, whale, squid (and octopus), ray, jelly, serpent (and
/// eel), pinniped and crab. Swimmers face +x lying along it with the belly at y = 0, as if resting on the floor; the view
/// draws them up in the water.
/// </summary>
public static partial class AnimalModels
{
    private sealed partial class Builder
    {
        // ---- Parts shaped in their own frame (stretched, then turned) ---------------------------------------------

        private static Transform3D Local(Vector3 at, Vector3 size, float rx = 0, float ry = 0, float rz = 0) =>
            new(Basis.FromEuler(new Vector3(rx, ry, rz)) * Basis.FromScale(size), at);

        private void Egg(Vector3 at, Vector3 size, Color c, bool glow = false, float rx = 0, float ry = 0, float rz = 0) =>
            Parts.Add(MeshKit.Ball(0.5f, -1, 12), Local(at, size, rx, ry, rz), P[c, glow]);

        private void Slab(Vector3 at, Vector3 size, Color c, bool glow = false, float rx = 0, float ry = 0, float rz = 0) =>
            Parts.Add(MeshKit.Box(1, 1, 1), Local(at, size, rx, ry, rz), P[c, glow]);

        /// <summary>A fin: a thin flattened egg, turned.</summary>
        private void Fin(Vector3 at, float length, float height, float thick, Color c, bool glow, float rz = 0, float rx = 0, float ry = 0) =>
            Egg(at, V(length, height, thick), c, glow, rx, ry, rz);

        private (Color Fin, bool Glow) FinColour() => (L.C("fin", Dark(_body, 0.15f)), L.B("finGlow"));

        // ---- Fish ---------------------------------------------------------------------------------------------------

        public void Fish()
        {
            float lenK = L.F("length", 1f), girth = L.F("girth", 1f), flat = L.F("flat", 0.5f);
            float len = 0.6f * lenK, h = 0.12f * girth, w = h * 2.2f * flat;
            var at = V(0, h * 1.05f);
            var back = L.C("back", _body);
            var (fin, glow) = FinColour();
            Egg(at, V(len, h * 2, w), _body);
            if (back != _body) Egg(at + V(0, h * 0.42f), V(len * 0.94f, h * 1.3f, w * 0.96f), back);
            if (_belly != _body) Egg(at + V(len * 0.02f, -h * 0.42f), V(len * 0.86f, h * 1.15f, w * 0.97f), _belly);
            if (L.Has("stripe")) Egg(at + V(0, 0.0f), V(len * 0.8f, h * 0.35f, w * 1.03f), L.C("stripe", _body));
            Pattern(at, V(len * 0.5f, h, w * 0.5f), 0, 0, 0, 0);
            // The head: a pointed snout for a pike or a shark, a blunt one for the rest.
            var nose = at + V(len * 0.5f, -h * 0.05f);
            if (L.S("snout") == "pointed")
            {
                Rod(at + V(len * 0.3f, 0), at + V(len * 0.62f, -h * 0.05f), h * 0.75f, h * 0.12f, back);
                nose = at + V(len * 0.62f, -h * 0.1f);
            }
            float eye = h * 0.3f * L.F("eyeSize", 1f);
            for (int s = -1; s <= 1; s += 2)
                Ball(at + V(len * 0.34f, h * 0.22f, s * w * 0.4f), V(eye, eye, eye), _eye, _eyeGlow);
            if (L.Has("sword")) Rod(nose, nose + V(len * 0.75f * L.F("sword", 1f), h * 0.05f), h * 0.18f, h * 0.02f, Dark(back, 0.1f), seg: 6);
            if (L.B("teeth"))
                for (int i = 0; i < 4; i++)
                    for (int s = -1; s <= 1; s += 2)
                    {
                        var root = nose + V(-len * 0.06f * i - len * 0.02f, -h * 0.2f, s * w * (0.12f + 0.06f * i));
                        Rod(root, root + V(0, -h * 0.22f), h * 0.06f, 0.002f, new Color(0.95f, 0.93f, 0.88f), seg: 4);
                    }
            if (L.B("barbels"))
                for (int s = -1; s <= 1; s += 2)
                    Rod(nose + V(-len * 0.03f, -h * 0.25f, s * w * 0.2f), nose + V(-len * 0.1f, -h * 0.75f, s * w * 0.4f), h * 0.05f, h * 0.02f, Dark(_body, 0.3f), seg: 4);
            // The tail: a wrist, then the fin.
            var root0 = at + V(-len * 0.38f, 0);
            var wrist = at + V(-len * 0.56f, 0);
            Rod(root0, wrist, h * 0.55f, h * 0.22f, back);
            switch (L.S("tailFin", "fork"))
            {
                case "round":
                    Fin(wrist + V(-len * 0.1f, 0), len * 0.24f, h * 1.3f, w * 0.12f, fin, glow);
                    break;
                case "fan":
                    Fin(wrist + V(-len * 0.16f, 0), len * 0.36f, h * 2.2f, w * 0.1f, fin, glow);
                    break;
                case "lunate":
                    Fin(wrist + V(-len * 0.06f, h * 0.55f), len * 0.12f, h * 1.6f, w * 0.12f, fin, glow, rz: 0.55f);
                    Fin(wrist + V(-len * 0.06f, -h * 0.55f), len * 0.12f, h * 1.6f, w * 0.12f, fin, glow, rz: -0.55f);
                    break;
                case "shark": // the top lobe the longer
                    Fin(wrist + V(-len * 0.1f, h * 0.65f), len * 0.12f, h * 1.9f, w * 0.12f, fin, glow, rz: 0.7f);
                    Fin(wrist + V(-len * 0.04f, -h * 0.4f), len * 0.1f, h * 0.9f, w * 0.12f, fin, glow, rz: -0.5f);
                    break;
                default: // fork
                    Fin(wrist + V(-len * 0.08f, h * 0.4f), len * 0.1f, h * 1.15f, w * 0.12f, fin, glow, rz: 0.75f);
                    Fin(wrist + V(-len * 0.08f, -h * 0.4f), len * 0.1f, h * 1.15f, w * 0.12f, fin, glow, rz: -0.75f);
                    break;
            }
            // Fins on the back and sides.
            var top = at + V(0, h * 0.9f);
            switch (L.S("dorsal", "small"))
            {
                case "small": Fin(top + V(-len * 0.02f, h * 0.25f), len * 0.22f, h * 0.7f, w * 0.12f, fin, glow, rz: 0.35f); break;
                case "tall": Fin(top + V(len * 0.05f, h * 0.55f), len * 0.2f, h * 1.4f, w * 0.12f, fin, glow, rz: 0.3f); break;
                case "shark": Fin(top + V(len * 0.02f, h * 0.55f), len * 0.2f, h * 1.3f, w * 0.14f, fin, glow, rz: 0.55f); break;
                case "sail": Fin(top + V(-len * 0.05f, h * 0.5f), len * 0.7f, h * 1.6f, w * 0.1f, fin, glow, rz: 0.1f); break;
                case "long": Fin(top + V(-len * 0.08f, h * 0.15f), len * 0.7f, h * 0.55f, w * 0.12f, fin, glow); break;
                case "rear": Fin(top + V(-len * 0.32f, h * 0.05f), len * 0.2f, h * 0.7f, w * 0.12f, fin, glow, rz: 0.35f); break;
            }
            for (int s = -1; s <= 1; s += 2)
                Fin(at + V(len * 0.2f, -h * 0.45f, s * w * 0.55f), len * 0.16f, h * 0.12f, h * 0.55f, fin, glow, rx: s * 0.5f, rz: -0.3f);
        }

        // ---- Whales, dolphins, narwhals ----------------------------------------------------------------------------

        public void Whale()
        {
            float lenK = L.F("length", 1f), girth = L.F("girth", 1f);
            float len = 0.7f * lenK, r = 0.11f * girth;
            var at = V(len * 0.08f, r * 1.0f);
            var (fin, glow) = FinColour();
            fin = L.C("fin", _body);
            // A long rounded body, the tail stock tapering behind it.
            Egg(at, V(len * 0.72f, r * 2, r * 2.05f), _body);
            if (_belly != _body) Egg(at + V(len * 0.02f, -r * 0.42f), V(len * 0.66f, r * 1.2f, r * 1.8f), _belly);
            var tailStart = at + V(-len * 0.25f, 0.0f);
            var tailEnd = at + V(-len * 0.68f, r * 0.15f);
            Rod(tailStart, tailEnd, r * 0.9f, r * 0.22f, _body, seg: 10);
            Pattern(at, V(len * 0.36f, r, r), 0, 0, 0, 0);
            // The flukes lie flat (a whale's tail beats up and down).
            for (int s = -1; s <= 1; s += 2)
                Egg(tailEnd + V(-r * 0.5f, 0, s * r * 0.75f), V(r * 1.1f, r * 0.12f, r * 1.6f), fin, glow, ry: s * 0.45f);
            // Head: a melon in front, a beak for a dolphin.
            var head = at + V(len * 0.34f, r * 0.05f);
            float beak = L.F("beak", 0f);
            if (beak > 0.05f) Rod(head + V(-r * 0.1f, -r * 0.35f), head + V(r * (0.6f + 0.9f * beak), -r * 0.45f), r * 0.42f, r * 0.2f, _body);
            for (int s = -1; s <= 1; s += 2)
            {
                var eyeAt = head + V(-r * 0.35f, -r * 0.2f, s * r * 0.82f);
                if (L.Has("eyePatch")) Egg(eyeAt + V(-r * 0.4f, r * 0.25f, s * r * 0.08f), V(r * 0.9f, r * 0.45f, r * 0.25f), L.C("eyePatch", _belly));
                Ball(eyeAt, V(r * 0.18f, r * 0.18f, r * 0.18f), _eye, _eyeGlow);
                // Flippers, low behind the head.
                float fl = L.F("flippers", 1f);
                Egg(at + V(len * 0.16f, -r * 0.55f, s * r * (0.95f + 0.4f * fl)), V(r * 0.9f * Mathf.Min(fl, 1.3f), r * 0.12f, r * 1.0f * fl), fin, glow, ry: s * 0.5f, rx: s * -0.35f);
            }
            if (L.Has("tusk")) // a narwhal's: one long spiral tooth, straight ahead
            {
                var c = L.C("tuskColor", new Color(0.95f, 0.92f, 0.84f));
                float tl = L.F("tusk", 2f) * len * 0.45f;
                var from = head + V(r * 0.7f, -r * 0.1f);
                var to = from + V(tl, tl * 0.05f);
                Rod(from, to, r * 0.12f, r * 0.02f, c, seg: 6);
                for (int i = 1; i < 6; i++) // the spiral's ridges
                {
                    var p = from + (to - from) * (i / 6f);
                    Ball(p, V(r * 0.06f, r * 0.17f * (1 - i / 7f), r * 0.17f * (1 - i / 7f)), Dark(c, 0.12f));
                }
            }
            switch (L.S("dorsal", "small"))
            {
                case "small": Fin(at + V(-len * 0.12f, r * 1.0f), r * 0.8f, r * 0.55f, r * 0.15f, fin, glow, rz: 0.5f); break;
                case "tall": Fin(at + V(-len * 0.02f, r * 1.25f), r * 0.85f, r * 1.1f, r * 0.15f, fin, glow, rz: 0.5f); break;
                case "orca": Fin(at + V(-len * 0.02f, r * 1.7f), r * 0.6f, r * 2.0f, r * 0.15f, fin, glow, rz: 0.12f); break;
            }
        }

        // ---- Squid and octopus -------------------------------------------------------------------------------------

        public void Squid()
        {
            float lenK = L.F("length", 1f), eyeK = L.F("eyeSize", 1f);
            bool octopus = L.B("octopus");
            var c = _body;
            var belly = _belly;
            if (octopus)
            {
                // A soft bag of a body over its head, eight arms curling out over the floor.
                var head = V(0, 0.1f);
                Egg(head, V(0.2f, 0.16f, 0.2f), c);
                Egg(head + V(-0.1f, 0.12f), V(0.26f, 0.24f, 0.24f), c, rz: 0.5f);
                Pattern(head + V(-0.1f, 0.12f), V(0.13f, 0.12f, 0.12f), 0, 0, 0, 0);
                for (int s = -1; s <= 1; s += 2) Ball(head + V(0.06f, 0.06f, s * 0.08f), V(0.05f * eyeK, 0.06f * eyeK, 0.05f * eyeK), _eye, _eyeGlow);
                for (int i = 0; i < 8; i++)
                {
                    float a = Mathf.Tau * (i + 0.5f) / 8f;
                    var dir = V(Mathf.Cos(a), 0, Mathf.Sin(a));
                    var p0 = head + V(0, -0.05f) + dir * 0.06f;
                    var p1 = V(0, 0.025f) + dir * 0.22f;
                    var p2 = V(0, 0.02f) + dir * 0.36f + V(-dir.Z, 0, dir.X) * 0.06f;
                    var p3 = p2 + V(0, 0.06f) + V(-dir.Z, 0, dir.X) * 0.05f;
                    Rod(p0, p1, 0.035f, 0.025f, i % 2 == 0 ? c : belly, seg: 5);
                    Rod(p1, p2, 0.025f, 0.012f, c, seg: 5);
                    Rod(p2, p3, 0.012f, 0.004f, belly, seg: 4);
                }
                return;
            }
            // A squid swims tail first: the mantle behind, fins at its tip; arms trailing ahead of the eyes.
            float len = 0.55f * lenK, r = 0.08f;
            var headAt = V(len * 0.1f, r * 1.1f);
            Rod(headAt + V(-r * 0.4f, 0), headAt + V(-len, r * 0.2f), r * 1.15f, r * 0.15f, c, seg: 10);
            for (int s = -1; s <= 1; s += 2)
                Egg(headAt + V(-len * 0.9f, r * 0.15f, s * r * 0.6f), V(r * 1.4f, r * 0.12f, r * 1.3f), belly, ry: s * 0.6f);
            Egg(headAt, V(r * 2.0f, r * 1.7f, r * 1.8f), c);
            for (int s = -1; s <= 1; s += 2)
                Ball(headAt + V(r * 0.2f, r * 0.15f, s * r * 0.75f), V(r * 0.55f * eyeK, r * 0.55f * eyeK, r * 0.4f * eyeK), _eye, _eyeGlow);
            for (int i = 0; i < 8; i++)
            {
                float a = Mathf.Tau * i / 8f;
                var off = V(0, Mathf.Sin(a) * r * 0.5f, Mathf.Cos(a) * r * 0.5f);
                var p0 = headAt + V(r * 0.8f, 0) + off;
                var p1 = p0 + V(len * 0.35f, -r * 0.1f) + off * 0.6f;
                Rod(p0, p1, r * 0.22f, r * 0.05f, i % 2 == 0 ? c : belly, seg: 5);
            }
            if (L.B("tentacles"))
                for (int s = -1; s <= 1; s += 2)
                {
                    var p0 = headAt + V(r * 0.8f, -r * 0.2f, s * r * 0.2f);
                    var p1 = p0 + V(len * 0.7f, -r * 0.5f, s * r * 0.8f);
                    Rod(p0, p1, r * 0.12f, r * 0.08f, belly, seg: 5);
                    Egg(p1 + V(r * 0.3f, 0), V(r * 0.9f, r * 0.35f, r * 0.4f), c);
                }
        }

        // ---- Rays ---------------------------------------------------------------------------------------------------

        public void Ray()
        {
            float span = L.F("span", 1f), tl = L.F("tailLength", 1f);
            float r = 0.25f;
            var at = V(0, 0.06f);
            // A flat diamond: the body down the middle, the wings swept back on either side.
            Egg(at, V(r * 1.3f, r * 0.28f, r * 0.9f), _body);
            for (int s = -1; s <= 1; s += 2)
            {
                // Each wing tapers to a point swept back: overlapping flat eggs shrinking toward the tip.
                for (int i = 0; i < 5; i++)
                {
                    float t = i / 4f, chord = r * (1.05f - 0.85f * t), thick = r * (0.16f - 0.1f * t);
                    var c = at + V(-r * (0.1f + 0.55f * t * t), r * 0.04f * t, s * r * (0.45f + 1.35f * t) * span);
                    Egg(c, V(chord, thick, r * 0.42f * span), _body, ry: s * (0.35f + 0.4f * t));
                    if (_belly != _body) Egg(c + V(0, -thick * 0.35f), V(chord * 0.92f, thick * 0.8f, r * 0.38f * span), _belly, ry: s * (0.35f + 0.4f * t));
                }
                Ball(at + V(r * 0.55f, r * 0.08f, s * r * 0.3f), V(r * 0.1f, r * 0.1f, r * 0.1f), _eye, _eyeGlow);
                if (L.B("lobes")) Egg(at + V(r * 0.72f, 0, s * r * 0.22f), V(r * 0.45f, r * 0.08f, r * 0.12f), Dark(_body, 0.1f), ry: s * 0.3f);
            }
            Rod(at + V(-r * 0.6f, 0), at + V(-r * (0.6f + 2.2f * tl), 0.0f), r * 0.07f, r * 0.01f, Dark(_body, 0.2f), seg: 5);
        }

        // ---- Jellies ------------------------------------------------------------------------------------------------

        public void Jelly()
        {
            bool glow = L.B("glow");
            float strands = L.F("strands", 1f);
            float bell = 0.16f;
            var at = V(0, 0.4f * strands + 0.06f);
            Egg(at, V(bell * 2, bell * 1.3f, bell * 2), _body, glow);
            Egg(at + V(0, -bell * 0.25f), V(bell * 1.3f, bell * 0.7f, bell * 1.3f), _belly, glow);
            Parts.Add(MeshKit.Ring(bell * 0.85f, bell * 1.05f, 14), new Transform3D(Basis.Identity, at + V(0, -bell * 0.45f)), P[_body, glow]);
            // Strands from the rim, swaying as they hang; frilled arms in the middle.
            for (int i = 0; i < 10; i++)
            {
                float a = Mathf.Tau * i / 10f;
                var rim = at + V(Mathf.Cos(a) * bell * 0.9f, -bell * 0.45f, Mathf.Sin(a) * bell * 0.9f);
                var mid = rim + V(Mathf.Cos(a * 3) * 0.03f, -0.2f * strands, Mathf.Sin(a * 3) * 0.03f);
                var end = mid + V(-Mathf.Cos(a * 2) * 0.03f, -0.18f * strands, Mathf.Sin(a * 2) * 0.03f);
                Rod(rim, mid, 0.008f, 0.006f, _body, glow, seg: 4);
                Rod(mid, end, 0.006f, 0.002f, _belly, glow, seg: 4);
            }
            for (int i = 0; i < 4; i++)
            {
                float a = Mathf.Tau * (i + 0.5f) / 4f;
                var root = at + V(Mathf.Cos(a) * 0.02f, -bell * 0.5f, Mathf.Sin(a) * 0.02f);
                Rod(root, root + V(Mathf.Cos(a) * 0.05f, -0.28f * strands, Mathf.Sin(a) * 0.05f), 0.03f, 0.01f, _belly, glow, seg: 5);
            }
        }

        // ---- Serpents and eels -------------------------------------------------------------------------------------

        public void Serpent()
        {
            float lenK = L.F("length", 1f), girth = L.F("girth", 1f), headK = L.F("head", 1f);
            int coils = Mathf.Max(1, (int)L.F("coils", 2));
            bool flatWave = L.B("flatWave");
            float len = 0.72f * lenK, r = 0.075f * girth;
            var (fin, glow) = FinColour();
            // A wave along the body: humps rising out of the water for a serpent, side to side for an eel.
            const int n = 14;
            var pts = new Vector3[n + 1];
            for (int i = 0; i <= n; i++)
            {
                float u = i / (float)n;                         // 0 at the head, 1 at the tail tip
                float x = len * 0.5f - u * len;
                float wave = Mathf.Sin(u * coils * Mathf.Pi);
                float taper = 1f - 0.75f * u;
                pts[i] = flatWave
                    ? V(x, r * 1.1f, wave * r * 2.2f)
                    : V(x, r * taper + Mathf.Max(0, wave) * r * 3.5f * (1 - u * 0.5f), 0);
            }
            for (int i = 0; i < n; i++)
            {
                float u0 = i / (float)n, u1 = (i + 1) / (float)n;
                float r0 = r * (1.05f - 0.85f * u0), r1 = r * (1.05f - 0.85f * u1);
                Rod(pts[i], pts[i + 1], r0, r1, i % 2 == 0 ? _body : _body.Darkened(0.05f), seg: 8);
                Ball(pts[i + 1], V(r1 * 2, r1 * 2, r1 * 2), _body);
                if (_belly != _body) Ball(pts[i] + V(0, -r0 * 0.35f), V(r0 * 1.9f, r0 * 1.4f, r0 * 1.9f), _belly);
                if (i % 2 == 0 && i < n - 2) Fin(pts[i] + V(0, r0 * 1.05f), r0 * 1.8f, r0 * 1.0f, r0 * 0.25f, fin, glow, rz: 0.4f);
            }
            // The head, raised over the first hump.
            float headR = 0.075f * headK;
            var neck = pts[0];
            var headAt = neck + V(headR * 1.1f, flatWave ? 0 : headR * 1.6f);
            Rod(neck, headAt, r * 1.0f, headR * 0.8f, _body);
            Egg(headAt, V(headR * 2.6f, headR * 1.5f, headR * 1.7f), L.C("headColor", _body));
            Egg(headAt + V(headR * 1.2f, -headR * 0.35f), V(headR * 1.8f, headR * 0.6f, headR * 1.3f), _belly); // the jaw
            for (int s = -1; s <= 1; s += 2) Ball(headAt + V(headR * 0.5f, headR * 0.45f, s * headR * 0.65f), V(headR * 0.45f, headR * 0.4f, headR * 0.35f), _eye, _eyeGlow);
            Horns(headAt, headR, headAt + V(headR * 1.9f, -headR * 0.3f));
            if (!flatWave) Fin(headAt + V(-headR * 0.6f, headR * 0.9f), headR * 1.6f, headR * 1.3f, headR * 0.2f, fin, glow, rz: 0.5f); // a crest
        }

        // ---- Seals and walruses ------------------------------------------------------------------------------------

        public void Pinniped()
        {
            float lenK = L.F("length", 1f), girth = L.F("girth", 1f), headK = L.F("head", 1f);
            float len = 0.7f * lenK, r = 0.11f * girth;
            var at = V(-len * 0.05f, r);
            Egg(at, V(len * 0.75f, r * 2, r * 2), _body, rz: 0.08f);
            if (_belly != _body) Egg(at + V(len * 0.05f, -r * 0.45f), V(len * 0.65f, r * 1.1f, r * 1.8f), _belly);
            Pattern(at, V(len * 0.37f, r, r), 0, 0, 0, 0);
            // Tapering to the rear flippers, spread flat behind.
            var hips = at + V(-len * 0.34f, -r * 0.3f);
            Rod(at + V(-len * 0.15f, 0), hips, r * 0.85f, r * 0.45f, _body);
            for (int s = -1; s <= 1; s += 2)
                Egg(hips + V(-r * 0.7f, -r * 0.35f, s * r * 0.35f), V(r * 1.2f, r * 0.12f, r * 0.7f), Dark(_body, 0.2f), ry: s * 0.4f);
            // Fore flippers propping it up; the head held up on a short thick neck.
            for (int s = -1; s <= 1; s += 2)
                Egg(at + V(len * 0.18f, -r * 0.8f, s * r * 0.95f), V(r * 0.9f, r * 0.12f, r * 0.55f), Dark(_body, 0.2f), ry: s * 0.6f);
            float headR = 0.075f * headK * Mathf.Max(1f, girth * 0.85f);
            var neck = at + V(len * 0.3f, r * 0.4f);
            var headAt = neck + V(headR * 1.0f, headR * 1.0f);
            Rod(neck, headAt, r * 0.75f, headR * 0.9f, _body);
            Egg(headAt, V(headR * 2.0f, headR * 1.8f, headR * 1.8f), L.C("headColor", _body));
            var muzzle = headAt + V(headR * 0.85f, -headR * 0.25f);
            Egg(muzzle, V(headR * 1.0f, headR * 0.8f, headR * 1.2f), _belly);
            for (int s = -1; s <= 1; s += 2)
            {
                Ball(headAt + V(headR * 0.45f, headR * 0.35f, s * headR * 0.6f), V(headR * 0.32f, headR * 0.32f, headR * 0.3f), _eye, _eyeGlow);
                if (L.B("whiskers"))
                    for (int k = -1; k <= 1; k++)
                        Rod(muzzle + V(headR * 0.2f, k * headR * 0.08f, s * headR * 0.45f), muzzle + V(headR * 0.6f, k * headR * 0.25f, s * headR * 1.3f), 0.004f, 0.002f, new Color(0.9f, 0.88f, 0.82f), seg: 3);
                if (L.Has("tusks"))
                {
                    float tk = L.F("tusks", 1f);
                    var root = muzzle + V(headR * 0.15f, -headR * 0.35f, s * headR * 0.25f);
                    Rod(root, root + V(headR * 0.15f, -headR * 1.8f * tk, s * headR * 0.1f), headR * 0.14f, headR * 0.05f, new Color(0.95f, 0.92f, 0.84f), seg: 5);
                }
            }
        }

        // ---- Crabs --------------------------------------------------------------------------------------------------

        public void Crab()
        {
            var claw = L.C("claw", _body);
            float y = 0.12f;
            var at = V(0, y);
            Egg(at, V(0.3f, 0.12f, 0.42f), _body);
            if (_belly != _body) Egg(at + V(0, -0.035f), V(0.27f, 0.06f, 0.38f), _belly);
            for (int s = -1; s <= 1; s += 2)
            {
                for (int l = 0; l < 4; l++)
                {
                    var top = at + V(0.05f - l * 0.055f, -0.01f, s * 0.17f);
                    var knee = top + V(-0.02f * l, 0.07f, s * 0.13f);
                    Rod(top, knee, 0.018f, 0.015f, _body, seg: 4);
                    Rod(knee, V(knee.X - 0.03f, 0.0f, knee.Z + s * 0.08f), 0.015f, 0.005f, _body, seg: 4);
                }
                // A big claw on each arm, held up in front.
                var shoulder = at + V(0.12f, 0.0f, s * 0.15f);
                var elbow = shoulder + V(0.1f, 0.03f, s * 0.08f);
                var hand = elbow + V(0.08f, 0.04f, -s * 0.06f);
                Rod(shoulder, elbow, 0.025f, 0.022f, claw, seg: 5);
                Rod(elbow, hand, 0.022f, 0.03f, claw, seg: 5);
                Egg(hand + V(0.05f, 0, 0), V(0.12f, 0.08f, 0.07f), claw);
                Rod(hand + V(0.09f, 0.015f, 0), hand + V(0.17f, 0.03f, -s * 0.01f), 0.02f, 0.004f, Dark(claw, 0.25f), seg: 4);
                Rod(hand + V(0.09f, -0.015f, 0), hand + V(0.15f, -0.02f, -s * 0.01f), 0.016f, 0.004f, claw, seg: 4);
                // Eyes on stalks.
                var stalk = at + V(0.13f, 0.04f, s * 0.04f);
                Rod(stalk, stalk + V(0.01f, 0.07f, s * 0.01f), 0.008f, 0.007f, _body, seg: 4);
                Ball(stalk + V(0.01f, 0.08f, s * 0.01f), V(0.025f, 0.025f, 0.025f), _eye, _eyeGlow);
            }
        }

        // ---- Water parts on the land plans ------------------------------------------------------------------------

        /// <summary>A bird that stands up straight (a penguin): an upright egg of a body, flippers for wings, short legs.</summary>
        private void UprightBird()
        {
            float girth = L.F("girth", 1f), headK = L.F("head", 1f);
            float r = 0.12f * girth;
            var at = V(0, r * 1.45f);
            var wing = L.C("wing", _body);
            var legC = L.C("leg", new Color(0.3f, 0.25f, 0.2f));
            Egg(at, V(r * 1.9f, r * 2.9f, r * 1.8f), _body, rz: -0.12f);
            if (_belly != _body) Egg(at + V(r * 0.35f, -r * 0.1f), V(r * 1.3f, r * 2.5f, r * 1.5f), _belly, rz: -0.12f);
            for (int s = -1; s <= 1; s += 2)
            {
                Egg(at + V(-r * 0.05f, r * 0.1f, s * r * 0.92f), V(r * 0.6f, r * 1.8f, r * 0.22f), wing, rz: -0.2f, rx: s * 0.25f);
                Egg(V(r * 0.25f, r * 0.05f, s * r * 0.4f), V(r * 0.7f, r * 0.1f, r * 0.45f), legC);
            }
            float headR = 0.05f * headK;
            var headAt = at + V(r * 0.15f, r * 1.45f + headR * 0.5f);
            Egg(headAt, V(headR * 2.1f, headR * 1.9f, headR * 1.8f), L.C("headColor", _body));
            float bk = L.F("beakSize", 1f);
            Rod(headAt + V(headR * 0.6f, -headR * 0.1f), headAt + V(headR * (0.9f + 1.0f * bk), -headR * 0.3f), headR * 0.35f, headR * 0.06f, L.C("beak", new Color(0.2f, 0.2f, 0.2f)), seg: 6);
            for (int s = -1; s <= 1; s += 2) Ball(headAt + V(headR * 0.4f, headR * 0.3f, s * headR * 0.65f), V(headR * 0.28f, headR * 0.28f, headR * 0.28f), _eye, _eyeGlow);
            Egg(at + V(-r * 0.85f, -r * 1.2f), V(r * 0.6f, r * 0.2f, r * 0.5f), _body); // a stub of a tail
        }

        /// <summary>A hippocampus's hind end: a fish's tail where the hind legs would be, curling down behind.</summary>
        private void MerTail(Vector3 rump, float r, float len)
        {
            var c = L.C("merTail", _body);
            var (fin, glow) = FinColour();
            var p1 = rump + V(-len * 0.35f, -r * 0.4f);
            var p2 = p1 + V(-len * 0.3f, -r * 0.9f);
            var p3 = p2 + V(-len * 0.15f, -r * 0.3f);
            Rod(rump, p1, r * 0.9f, r * 0.6f, c);
            Rod(p1, p2, r * 0.6f, r * 0.35f, c);
            Rod(p2, p3, r * 0.35f, r * 0.15f, c);
            Fin(p3 + V(-r * 0.5f, r * 0.3f), r * 1.4f, r * 0.2f, r * 1.8f, fin, glow, rz: -0.6f);
            for (int i = 0; i < 3; i++) // fins down the tail
                Fin(rump + (p2 - rump) * (0.2f + i * 0.3f) + V(0, r * 0.55f), r * 0.7f, r * 0.5f, r * 0.12f, fin, glow, rz: 0.4f);
        }
    }
}
