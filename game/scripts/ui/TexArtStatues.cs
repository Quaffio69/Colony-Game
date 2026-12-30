using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Colony.Core.Lore;
using Colony.Core.Nature;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Statue portraits (docs/design/culture.md, Statues): made the way colonists' and animals' portraits are, then set on a
/// base and turned to stone (or bronze, or garnet). A person is the face's own head pass (<see cref="FacePainter.HeadSamples"/>,
/// a bust: the shoulders the portrait cuts off rest on the plinth), a beast its model rendered as for its portrait; a
/// moment's second figure goes beside the first, smaller and behind. Every sample is recoloured in the stuff's colour and
/// read with the stuff's characters (stone keeps the face's own split of skin, hair and cloth; wood reads as grain, metal and
/// gem as polish with a glint), the eyes left blank as a carver leaves them, and the base drawn under it: square, a round
/// drum or stepped, with a band of marks where it is inscribed. All of it goes through the faces' look
/// (<see cref="FacePainter.PaintSamples"/>). A small statue is set in coarse characters, a grand one in fine.
/// </summary>
public static partial class TexArt
{
    /// <summary>The looks statues are set in: a small one as coarse as a face, a grand one finer (more of them to the picture).</summary>
    private static FacePainter.Look StatueLook(StatueDesign d)
    {
        bool grand = d.Size == StatueSize.Grand, group = d.Figures.Length > 1;
        int cols = grand ? 60 : 40, rows = grand ? 66 : 44;
        if (group) cols = (int)(cols * 1.4f);
        return new FacePainter.Look { Cols = cols, Rows = rows, EyeX = 2 }; // (each character drawn twice the size: no eye pass here)
    }

    /// <summary>The look's backdrop colour (the faces' own).</summary>
    public static Color StatueBackdrop => MeshKit.Rgb(new FacePainter.Look().Bg);

    /// <summary>Turns a statue's portrait can be seen from (Inspect lets the player drag it round): one step is 15°.</summary>
    public const int StatueTurns = 24;
    private const float StatueStep = MathF.Tau / StatueTurns;

    // Made portraits by look and turn step; designs with one under way (one turn at a time each); in the order made.
    private static readonly Dictionary<string, ImageTexture> StatuePortraits = new();
    private static readonly HashSet<string> StatuesPainting = new();
    private static readonly LinkedList<string> StatueCacheOrder = new();
    private const int StatuesKept = 64; // (a grand one is a few MB with its mipmaps: two whole turns of one and more)

    /// <summary>
    /// A statue's portrait seen from a turn (<paramref name="step"/> of <see cref="StatueTurns"/> round, 0 as it stands,
    /// counting toward the viewer's right). While that one is being made (a frame, or a few for a beast), the nearest turn
    /// already made; null before any is.
    /// </summary>
    public static ImageTexture? StatuePortrait(StatueDesign d, Node host, int step = 0)
    {
        step = (step % StatueTurns + StatueTurns) % StatueTurns;
        string key = d.Key;
        if (StatuePortraits.TryGetValue(StatueKey(key, step), out var t)) return t;
        if (DisplayServer.GetName() != "headless" && FacePainter.Available && StatuesPainting.Add(key))
            _ = PaintStatue(d, key, step, host.IsInsideTree() ? host.GetTree().Root : host); // (staged on the root: Inspect may free the control mid-paint)
        for (int k = 1; k <= StatueTurns / 2; k++)
        {
            if (StatuePortraits.TryGetValue(StatueKey(key, (step + k) % StatueTurns), out t)) return t;
            if (StatuePortraits.TryGetValue(StatueKey(key, (step - k + StatueTurns) % StatueTurns), out t)) return t;
        }
        return null;
    }

    private static string StatueKey(string key, int step) => step == 0 ? key : $"{key}@{step}";
    // A beast's model's points (read once) and the size it is framed at for a box, from every turn.
    private static readonly Dictionary<int, Vector3[]> StatueBeastVerts = new();
    private static readonly Dictionary<long, float> StatueBeastFrames = new();

    /// <summary>The figure turn of the main head (degrees) for a design's turn: -1 the viewer's left, 1 the right.</summary>
    private static float HeadYaw(int turn) => -turn * FacePainter.Chosen.Yaw2; // (the head pass turns the other way round)

    private static async Task PaintStatue(StatueDesign d, string key, int step, Node host)
    {
        try
        {
            ulong began = Time.GetTicksUsec();
            var img = await ComposeStatue(d, step * StatueStep, host);
            ulong took = (Time.GetTicksUsec() - began) / 1000;
            if (img == null) return;
            if (Main.Arg("--statue-out") is { Length: > 0 } outPath) // the dev check: the portrait as made, and its facts
            {
                img.SavePng(outPath);
                GD.Print($"statue: {d.Title} | turn {d.Turn} step {step} base {d.Base} inscribed {d.Inscribed} figures {d.Figures.Length} {d.Stuff.Id} {d.Size} ({took} ms)\n{d.Description}");
            }
            img.GenerateMipmaps();
            string at = StatueKey(key, step);
            StatuePortraits[at] = ImageTexture.CreateFromImage(img);
            StatueCacheOrder.AddLast(at);
            while (StatueCacheOrder.Count > StatuesKept) { StatuePortraits.Remove(StatueCacheOrder.First!.Value); StatueCacheOrder.RemoveFirst(); }
        }
        finally { StatuesPainting.Remove(key); }
    }

    /// <summary>One sample grid being composed (row 0 the bottom): normal+material, light/depth, eye zone, colour.</summary>
    private sealed class Canvas
    {
        public readonly int W, H;
        public readonly byte[] A, B, C, Alb;
        public Canvas(int w, int h)
        {
            W = w; H = h;
            A = new byte[w * h * 4]; B = new byte[w * h * 4]; C = new byte[w * h * 4]; Alb = new byte[w * h * 4];
            for (int i = 0; i < w * h; i++)
            {
                A[i * 4] = 128; A[i * 4 + 1] = 128; A[i * 4 + 2] = 255; A[i * 4 + 3] = 0;
                B[i * 4 + 2] = 255;
            }
        }
        public void Set(int x, int y, Vector3 n, float light, float depth, int id)
        {
            if ((uint)x >= (uint)W || (uint)y >= (uint)H) return;
            int at = (y * W + x) * 4;
            A[at] = U8(n.X * 0.5f + 0.5f); A[at + 1] = U8(n.Y * 0.5f + 0.5f); A[at + 2] = U8(n.Z * 0.5f + 0.5f); A[at + 3] = (byte)id;
            B[at] = U8(light); B[at + 1] = 128; B[at + 2] = U8(depth); B[at + 3] = 0;
            C[at] = 0;
        }
        public bool Empty(int x, int y) => A[(y * W + x) * 4 + 3] == 0;
    }

    private static byte U8(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255), 0, 255);
    private static readonly Vector3 StatueLight = new Vector3(-0.62f, 0.62f, 0.62f).Normalized();

    /// <summary>The picture of a statue seen turned <paramref name="spin"/> radians round (toward the viewer's right): the
    /// base and every figure turn on the spot, the light stays where it is.</summary>
    private static async Task<Image?> ComposeStatue(StatueDesign d, float spin, Node host)
    {
        var look = StatueLook(d);
        int W = look.Cols * 2, H = look.RowCount * 2;
        var cv = new Canvas(W, H);
        bool group = d.Figures.Length > 1;
        int plinthH = (int)(H * (d.Size == StatueSize.Grand ? 0.27f : 0.25f));
        int plinthW = (int)(W * (group ? 0.84f : 0.6f));
        int top = Plinth(cv, d, plinthW, plinthH, spin);

        // The figures, the second (smaller, behind) first.
        int roomH = H - top;
        if (group)
        {
            var second = d.Figures[1];
            int sw = (int)(W * 0.44f), sh = (int)(roomH * (second.Kind == FigureKind.Beast ? 0.6f : 0.68f));
            int mw = (int)(W * 0.56f), mh = (int)(roomH * 0.97f);
            // As it stands the first is on the left and the second on the right, a little behind; turned, the pair goes
            // round the middle of the base, whichever is nearer the viewer drawn in front.
            float dm = W / 2f - (W * 0.03f + mw / 2f), ds = W - sw / 2f - W * 0.03f - W / 2f;
            float cos = MathF.Cos(spin), sin = MathF.Sin(spin);
            int ml = (int)MathF.Round(W / 2f - dm * cos - mw / 2f), sl = (int)MathF.Round(W / 2f + ds * cos - sw / 2f);
            bool secondInFront = -ds * sin - 0.05f * W > dm * sin; // (at rest the second stands a little behind)
            if (secondInFront) await Figure(cv, d.Figures[0], d.Turn, spin, mw, mh, ml, top, 0.12f, host);
            await Figure(cv, second, -d.Turn, spin, sw, sh, sl, top, secondInFront ? 0f : 0.12f, host); // (a second person turned toward the first)
            if (!secondInFront) await Figure(cv, d.Figures[0], d.Turn, spin, mw, mh, ml, top, 0f, host);
        }
        else
        {
            int mw = (int)(W * (d.Figures[0].Kind == FigureKind.Beast ? 0.94f : 0.86f)), mh = (int)(roomH * 0.97f);
            await Figure(cv, d.Figures[0], d.Turn, spin, mw, mh, (W - mw) / 2, top, 0f, host);
        }
        Stuff(cv, d);
        return FacePainter.PaintSamples(look, cv.A, cv.B, cv.C, cv.Alb, [0x808080, 0x808080, 0x808080, 0x808080, 0x808080, 0x808080]);
    }

    /// <summary>
    /// Draws the base (square, a round drum or stepped; its cornice lit from above; a band of marks where it is inscribed)
    /// from the bottom of the picture, centred, turned <paramref name="spin"/> round (a square one shows two sides as it
    /// turns, a drum stays a drum and its writing goes round with it); returns the row its top stands at.
    /// </summary>
    private static int Plinth(Canvas cv, StatueDesign d, int pw, int ph, float spin)
    {
        int cx = cv.W / 2;
        float depth = 0.78f;
        int tiers = d.Base == 2 ? 3 : 1;
        bool round = d.Base == 1;
        // (a wide square base turned across its corners is narrowed to stay in the picture)
        float across = round ? 1 : MathF.Abs(MathF.Cos(spin)) + MathF.Abs(MathF.Sin(spin));
        if (pw * across > cv.W * 0.96f) pw = (int)(cv.W * 0.96f / across);
        int y0 = 0;
        for (int t = 0; t < tiers; t++)
        {
            int th = tiers == 1 ? ph : t == tiers - 1 ? ph - y0 : ph / 3;
            int tw = (int)(pw * (1 - 0.16f * t));
            for (int y = y0; y < y0 + th; y++)
            {
                bool cap = y >= y0 + th - 2;            // the top face, seen from a little above
                bool foot = !round && y < y0 + 2 && tiers == 1; // a plinth's foot stands out a little
                int half = tw / 2 + (foot ? 1 : 0) + (cap && !round ? 1 : 0);
                // A square turned shows wider (across its corners at an eighth of a turn).
                int reach = round ? half : (int)MathF.Ceiling(half * (MathF.Abs(MathF.Cos(spin)) + MathF.Abs(MathF.Sin(spin))));
                for (int x = cx - reach; x < cx + reach; x++)
                {
                    float dx = x - cx + 0.5f, u = dx / half;
                    Vector3 n;
                    if (round)
                    {
                        float nz = MathF.Sqrt(MathF.Max(0.05f, 1 - u * u));
                        n = cap ? new Vector3(u * 0.3f, 0.82f, 0.48f).Normalized() : new Vector3(u, 0.02f, nz).Normalized();
                    }
                    else
                    {
                        if (SquareSide(dx, half, spin) is not { } side) continue;
                        if (cap) n = new Vector3(0, 0.85f, 0.52f).Normalized();
                        else
                        {
                            // The corners catch the light a little (the side's edge turned toward its neighbour).
                            float s = side.Along / half;
                            var edge = MathF.Abs(s) > 0.93f ? side.Across * MathF.Sign(s) * 0.55f : Vector3.Zero;
                            n = (side.Normal + edge + new Vector3(0, foot ? -0.15f : 0, 0)).Normalized();
                        }
                    }
                    float l = 0.16f + 0.78f * MathF.Max(0, n.Dot(StatueLight)) + 0.06f * n.Y;
                    cv.Set(x, y, n, l, depth - 0.02f * t, 25);
                }
            }
            y0 += th;
        }
        if (d.Inscribed)
        {
            // A sunk band across the front, a line of marks in it: words too small to read, in clusters like words. It
            // goes round as the base turns (on a square one, on its front side alone).
            int band = Math.Max(2, ((tiers == 3 ? ph / 3 : ph) / 2) & ~1);
            int r = pw / 2, half = r - 4;
            for (int x = cx - r; x < cx + r; x++)
            {
                if (cv.Empty(x, band)) continue;
                float dx = x - cx + 0.5f;
                float along; // the band's own position (samples from its middle), as carved
                Vector3 face;
                if (round)
                {
                    float u = Math.Clamp(dx / r, -1, 1), a = MathF.Asin(u) - spin;
                    a = MathF.IEEERemainder(a, MathF.Tau);
                    if (MathF.Abs(u) > 0.94f) continue;
                    along = a * r;
                    face = new Vector3(u, 0, MathF.Sqrt(1 - u * u));
                }
                else
                {
                    if (SquareSide(dx, r, spin) is not { Side: 0 } side || side.Normal.Z < 0.2f) continue;
                    along = side.Along;
                    face = side.Normal;
                }
                if (MathF.Abs(along) >= half) continue;
                int ch = (int)MathF.Floor((along + half) / 2); // a character is two samples wide
                bool space = Colony.Core.Procedural.Noise.Hash(ch, d.Seed, 5, 0x51A8) < 0.2f || ch == 0 || along >= half - 2;
                cv.Set(x, band - 1, (face * 0.8f + new Vector3(0, -0.6f, 0)).Normalized(), 0.22f, depth, 25);   // the band's shadowed lip
                cv.Set(x, band + 2, (face * 0.8f + new Vector3(0, 0.6f, 0)).Normalized(), 0.62f, depth, 25);    // its lit sill
                float shade = 0.4f + 0.6f * face.Z; // (dimmer as it turns away)
                for (int y = band; y < band + 2; y++)
                    cv.Set(x, y, face, space ? 0.18f : (0.82f + 0.1f * Colony.Core.Procedural.Noise.Hash(ch, y, d.Seed, 0x51A7)) * shade, depth + 0.05f, space ? 25 : 27);
            }
        }
        return y0 - 1;
    }

    /// <summary>
    /// Which side of a square base, half <paramref name="r"/> across and turned <paramref name="spin"/> round (toward the
    /// viewer's right), is seen at <paramref name="dx"/> samples from its middle: 0 the front, 1 its right, 2 the back, 3
    /// its left; its outward normal, the way along it (to its right, as seen square on) and how far along it the column
    /// falls. Null outside it.
    /// </summary>
    private static (int Side, Vector3 Normal, Vector3 Across, float Along)? SquareSide(float dx, float r, float spin)
    {
        (int, Vector3, Vector3, float)? best = null;
        float bestZ = 0;
        for (int k = 0; k < 4; k++)
        {
            float psi = spin + k * MathF.PI / 2, c = MathF.Cos(psi), s = MathF.Sin(psi);
            if (c <= 1e-3f || c <= bestZ) continue;
            float lo = r * (s - c), hi = r * (s + c); // its corners (x' = along·cos + r·sin)
            if (dx < lo - 0.5f || dx > hi + 0.5f) continue;
            best = (k, new Vector3(s, 0, c), new Vector3(c, 0, -s), Math.Clamp((dx - r * s) / c, -r, r));
            bestZ = c;
        }
        return best;
    }

    /// <summary>One figure drawn into a box of the picture (its left edge, standing on row <paramref name="floor"/>):
    /// its samples made, then copied where it has something, resting its lowest row on the floor.</summary>
    private static async Task Figure(Canvas cv, StatueFigure f, int turn, float spin, int w, int h, int left, int floor, float back, Node host)
    {
        (byte[] A, byte[] B, byte[] C)? s;
        if (f.Kind == FigureKind.Person) s = FacePainter.HeadSamples(f.Face, HeadYaw(turn) - Mathf.RadToDeg(spin), w, h);
        else s = await BeastSamples(f.Animal, spin, host, w, h);
        if (s is not { } got) return;
        // Its lowest row with anything in it sits on the floor (a bust's cut shoulders on the plinth, a beast's feet).
        int low = 0;
        for (int y = 0; y < h && low == 0; y++)
            for (int x = 0; x < w; x++)
                if (got.A[(y * w + x) * 4 + 3] != 0) { low = Math.Max(1, y); break; }
        low = Math.Max(0, low - 1);
        for (int y = low; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int at = (y * w + x) * 4;
            if (got.A[at + 3] == 0) continue;
            int tx = left + x, ty = floor + (y - low);
            if ((uint)tx >= (uint)cv.W || (uint)ty >= (uint)cv.H) continue;
            int to = (ty * cv.W + tx) * 4;
            for (int k = 0; k < 4; k++) { cv.A[to + k] = got.A[at + k]; cv.B[to + k] = got.B[at + k]; }
            cv.B[to + 2] = U8(Math.Clamp(got.B[at + 2] / 255f * 0.7f + back, 0, 1)); // the second figure behind
            cv.C[to] = 0;
        }
    }

    /// <summary>
    /// Every figure sample turned to the statue's stuff: the material read by its class (stone keeps the face's skin, hair
    /// and cloth apart; wood is all grain; clay all skin; metal, glass and gem polished, with a glint where the light meets
    /// it square), the colour the stuff's, a shade darker in the hollows of hair and cloth, the eyes blank.
    /// </summary>
    private static void Stuff(Canvas cv, StatueDesign d)
    {
        var stuff = d.Stuff;
        var colour = MeshKit.Rgb(stuff.Colour);
        var cls = stuff.Class;
        // A gem garnish: set as the eyes (where the face has any), else as a row of studs round the base.
        Color? gem = d.Gem >= 0 ? MeshKit.Rgb(Statues.Material(d.Gem).Colour) : null;
        bool gemEyes = false;
        if (gem != null && d.GemSetting == 0)
            for (int i = 0; i < cv.W * cv.H && !gemEyes; i++) gemEyes = IsEye(cv.A[i * 4 + 3]);
        if (gem != null && !gemEyes) GemStuds(cv, d);
        for (int i = 0; i < cv.W * cv.H; i++)
        {
            int at = i * 4;
            int id = cv.A[at + 3];
            if (id == 0) continue;
            if (gem is { } g && (id == GemId || gemEyes && IsEye(id)))
            {
                // A cut gem: its own colour, faceted, a glint where the light meets it.
                var gn = new Vector3(cv.A[at] / 255f * 2 - 1, cv.A[at + 1] / 255f * 2 - 1, cv.A[at + 2] / 255f * 2 - 1);
                bool glint = id == 17 || Colony.Core.Procedural.Noise.Hash(i, d.Seed, 3, 0x6E3) < 0.25f || MathF.Max(0, gn.Dot(StatueLight)) > 0.8f;
                cv.A[at + 3] = (byte)(glint ? 29 : 27);
                cv.B[at] = U8(glint ? 0.95f : 0.62f);
                cv.C[at] = 0;
                var gc = glint ? g.Lightened(0.4f) : g;
                cv.Alb[at] = U8(gc.R); cv.Alb[at + 1] = U8(gc.G); cv.Alb[at + 2] = U8(gc.B); cv.Alb[at + 3] = 255;
                continue;
            }
            var n = new Vector3(cv.A[at] / 255f * 2 - 1, cv.A[at + 1] / 255f * 2 - 1, cv.A[at + 2] / 255f * 2 - 1);
            float l = cv.B[at] / 255f;
            // The face's own parts: hair, cloth, metal; eyes and everything else as the carved surface.
            int part = id is (>= 2 and <= 5) or 19 or 26 ? 1 : id is 9 or 10 or 11 or 21 or 28 ? 3 : id is 8 or 12 or 20 or 23 or 27 ? 2 : 0;
            float dif = MathF.Max(0, n.Dot(StatueLight));
            float spec = MathF.Pow(dif, 14);
            int mat;
            var c = colour;
            switch (cls)
            {
                case StatueClass.Wood: mat = 26; c = c.Darkened(part == 1 ? 0.12f : part == 3 ? 0.06f : 0); break;
                case StatueClass.Clay: mat = 25; c = c.Darkened(part == 1 ? 0.1f : 0); break;
                case StatueClass.Metal:
                    mat = 27;
                    l = Math.Clamp(l * 0.8f + spec * 0.55f + 0.04f, 0, 1);
                    break;
                case StatueClass.Glass:
                    mat = 28;
                    l = Math.Clamp(0.35f + l * 0.5f + spec * 0.5f, 0, 1);
                    c = c.Lightened(0.15f);
                    break;
                case StatueClass.Gem:
                    mat = spec > 0.55f ? 29 : 27;              // a glint where a facet meets the light
                    l = Math.Clamp(MathF.Floor(l * 4 + 0.5f) / 4 * 0.85f + spec * 0.4f + 0.06f, 0, 1); // faceted
                    if (mat == 29) c = c.Lightened(0.45f);
                    break;
                default: // stone
                    mat = part switch { 1 => 26, 2 => 27, 3 => 28, _ => 25 };
                    c = c.Darkened(part == 1 ? 0.12f : part == 3 ? 0.05f : 0);
                    break;
            }
            cv.A[at + 3] = (byte)mat;
            cv.B[at] = U8(l);
            cv.C[at] = 0;
            cv.Alb[at] = U8(c.R); cv.Alb[at + 1] = U8(c.G); cv.Alb[at + 2] = U8(c.B); cv.Alb[at + 3] = 255;
        }
    }

    /// <summary>A sample of the face's eyes (the white, iris, pupil, glint), where a garnish of gems goes.</summary>
    private static bool IsEye(int id) => id is 6 or 13 or 14 or 17;

    /// <summary>The mark a gem stud is given while composing (recoloured in the gem's colour by <see cref="Stuff"/>).</summary>
    private const int GemId = 31;

    /// <summary>A row of gem studs across the front of the base, two samples each, spaced along it below its cornice.</summary>
    private static void GemStuds(Canvas cv, StatueDesign d)
    {
        // The plinth's top row: the highest row whose middle sample is the plinth's.
        int cx = cv.W / 2, top = 0;
        for (int y = 0; y < cv.H; y++) if (cv.A[(y * cv.W + cx) * 4 + 3] is 25 or 27) top = y; else if (top > 0) break;
        int row = Math.Max(2, top - 4);
        int left = cx, right = cx;
        while (left > 0 && !cv.Empty(left - 1, row)) left--;
        while (right < cv.W - 1 && !cv.Empty(right + 1, row)) right++;
        for (int x = left + 3; x <= right - 4; x += 5)
            for (int dx = 0; dx < 2; dx++)
            for (int dy = 0; dy < 2; dy++)
                cv.Set(x + dx, row + dy, new Vector3(dx == 0 ? -0.4f : 0.4f, dy == 0 ? -0.3f : 0.4f, 0.85f).Normalized(), 0.7f, 0.74f, GemId);
    }

    /// <summary>A beast's samples for a box of <paramref name="w"/> by <paramref name="h"/>: its model rendered from its
    /// portrait's pose turned <paramref name="spin"/> more (toward the viewer's right), as its portrait is, framed to fill
    /// the box (feet down) at the same size from every turn (turning it doesn't zoom).</summary>
    private static async Task<(byte[], byte[], byte[])?> BeastSamples(AnimalKind kind, float spin, Node host, int w, int h)
    {
        using var doc = JsonDocument.Parse(kind.Look);
        var lookJson = doc.RootElement;
        string plan = lookJson.TryGetProperty("plan", out var p) ? p.GetString() ?? "quadruped" : "quadruped";
        if (!PortraitMeshes.TryGetValue(kind.Index, out var mesh))
            PortraitMeshes[kind.Index] = mesh = AnimalModels.Build(kind, new AnimalModels.Paint(new Shader { Code = AnimalSprites.BakeCode }));
        var (turn, height) = Pose(plan, kind);
        Basis At(float by) => new Basis(Vector3.Right, Mathf.DegToRad(height)) * new Basis(Vector3.Up, -turn - Mathf.Pi / 2 + by);
        var basis = At(spin);
        // The box's shape on screen: a sample is half a character (3 by 4 pixels).
        float aspect = w * 3f / (h * 4f);
        if (!StatueBeastVerts.TryGetValue(kind.Index, out var verts))
        {
            var all = new List<Vector3>();
            for (int s = 0; s < mesh.GetSurfaceCount(); s++) all.AddRange(mesh.SurfaceGetArrays(s)[(int)Mesh.ArrayType.Vertex].AsVector3Array());
            StatueBeastVerts[kind.Index] = verts = all.ToArray();
        }
        (float X0, float X1, float Y0, float Y1) Extent(Basis b)
        {
            float x0 = 1e9f, x1 = -1e9f, y0 = 1e9f, y1 = -1e9f;
            foreach (var v in verts)
            {
                var q = b * v;
                x0 = MathF.Min(x0, q.X); x1 = MathF.Max(x1, q.X); y0 = MathF.Min(y0, q.Y); y1 = MathF.Max(y1, q.Y);
            }
            return (x0, x1, y0, y1);
        }
        long frameKey = kind.Index * 100_000L + w * 300L + h;
        if (!StatueBeastFrames.TryGetValue(frameKey, out float size))
        {
            size = 0;
            for (int k = 0; k < StatueTurns; k += 2) // (the widest it gets as it goes round)
            {
                var (a0, a1, b0, b1) = Extent(At(k * StatueStep));
                size = MathF.Max(size, MathF.Max((b1 - b0) * 1.04f, (a1 - a0) * 1.04f / aspect));
            }
            StatueBeastFrames[frameKey] = size;
        }
        var (x0, x1, y0, y1) = Extent(basis);
        var centre = new Vector2((x0 + x1) / 2, (y0 + y1) / 2);
        var px = new Vector2I(Math.Max(8, w * 3), Math.Max(8, h * 4));
        var colour = StageSized(host, mesh, basis, centre, size, 0, px);
        var data = StageSized(host, mesh, basis, centre, size, 1, px);
        for (int i = 0; i < 3; i++) await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var c = colour.GetTexture().GetImage();
        var dd = data.GetTexture().GetImage();
        colour.QueueFree();
        data.QueueFree();
        if (c == null || dd == null || c.IsEmpty() || dd.IsEmpty()) return null;
        c.Convert(Image.Format.Rgba8);
        dd.Convert(Image.Format.Rgba8);
        var coat = CoatOf(plan, lookJson);
        int mat = coat switch { Coat.Fur or Coat.Feather => 26, Coat.Shell or Coat.Chitin => 27, Coat.Scale => 28, _ => 25 };
        byte[] a = new byte[w * h * 4], b = new byte[w * h * 4], z = new byte[w * h * 4];
        int iw = c.GetWidth(), ih = c.GetHeight();
        for (int j = 0; j < h; j++)
        for (int i = 0; i < w; i++)
        {
            int at = (j * w + i) * 4;
            int sx = Math.Clamp((int)((i + 0.5f) * iw / w), 0, iw - 1), sy = Math.Clamp((int)((h - 1 - j + 0.5f) * ih / h), 0, ih - 1);
            var col = c.GetPixel(sx, sy);
            if (col.A < 0.5f) { a[at] = 128; a[at + 1] = 128; a[at + 2] = 255; b[at + 2] = 255; continue; }
            var dat = dd.GetPixel(sx, sy);
            float nx = dat.R * 2 - 1, ny = dat.G * 2 - 1, nz = MathF.Sqrt(MathF.Max(0, 1 - nx * nx - ny * ny));
            float dif = MathF.Max(0, nx * StatueLight.X + ny * StatueLight.Y + nz * StatueLight.Z);
            float rim = MathF.Pow(Math.Clamp(1 - nz, 0, 1), 3) * Math.Clamp(nx * 0.8f + 0.35f, 0, 1);
            float l = 0.20f + 0.80f * dif + 0.30f * rim + 0.08f * ny;
            a[at] = U8(nx * 0.5f + 0.5f); a[at + 1] = U8(ny * 0.5f + 0.5f); a[at + 2] = U8(nz * 0.5f + 0.5f); a[at + 3] = (byte)mat;
            b[at] = U8(l); b[at + 1] = 128; b[at + 2] = 100; b[at + 3] = 0;
        }
        return (a, b, z);
    }

    private static SubViewport StageSized(Node host, ArrayMesh mesh, Basis basis, Vector2 centre, float size, int mode, Vector2I px)
    {
        var vp = new SubViewport
        {
            Size = px, TransparentBg = true, OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once, RenderTargetClearMode = SubViewport.ClearMode.Always,
            Msaa3D = Viewport.Msaa.Disabled, GuiDisableInput = true,
        };
        vp.AddChild(new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal, Size = size, Near = 0.05f, Far = 40f, Current = true,
            Position = new Vector3(centre.X, centre.Y, 16f),
        });
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh, InstanceCount = 1 };
        mm.SetInstanceTransform(0, new Transform3D(basis, Vector3.Zero));
        mm.SetInstanceCustomData(0, new Color(mode, 0, 0, 0));
        vp.AddChild(new MultiMeshInstance3D { Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        host.AddChild(vp);
        return vp;
    }

    /// <summary>Draws a statue's portrait in a box, on the look's ground (the ground alone while it is being made).</summary>
    public static void DrawStatue(CanvasItem ci, StatueDesign d, Rect2 box, Node host, int step = 0)
    {
        GlyphDraw.Round(ci, box, StatueBackdrop, 6);
        FaceArt.Draw(ci, StatuePortrait(d, host, step), box);
    }
}

/// <summary>
/// A statue's portrait (<see cref="TexArt.StatuePortrait"/>), as wide as its panel and <paramref name="rows"/> rows tall.
/// Press and drag across it to walk round the statue (it turns with the pointer, a step of 15° at a time, and stays where
/// it is let go); a double click sets it back as it stands. Only the picture turns: the statue in the world turns with
/// Inspect's Turn buttons (or R).
/// </summary>
public partial class StatuePortrait : GlyphControl
{
    private readonly StatueDesign _design;
    private readonly int _rows;
    private double _next;
    private bool _hover;

    // The turn each statue's picture is seen from (radians, toward the viewer's right) and the drag under way: kept apart
    // from the control, which Inspect rebuilds every tick (a drag carries on in the new one).
    private static readonly Dictionary<string, float> Turned = new();
    private static string? _dragKey;
    private static float _dragX;
    private static ulong _dragOwner;
    /// <summary>Radians a pixel of drag turns it (a step of 15° is about 22 pixels).</summary>
    private const float TurnPerPixel = 0.012f;
    /// <summary>The turn a picture starts from (<c>--statue-yaw=DEG</c>: the check of turning them).</summary>
    private static readonly float StartTurn = Main.Arg("--statue-yaw") is { } yaw && float.TryParse(yaw, System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out float deg) ? Mathf.DegToRad(deg) : 0;

    public StatuePortrait(StatueDesign design, int rows = 22)
    {
        _design = design;
        _rows = rows;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Pass; // (the wheel still scrolls the panel)
        MouseDefaultCursorShape = CursorShape.Drag;
        SetMeta(GlyphWindow.HoldsTip, true); // Inspect holds its rebuild while the mouse is on it
        MouseEntered += () => _hover = true;
        MouseExited += () => _hover = false;
    }
    public StatuePortrait() : this(new StatueDesign()) { }

    public override Vector2 _GetMinimumSize() => new(Cw * 20, Ch * _rows);

    private float Turn => TurnOf(_design);

    /// <summary>The turn a statue's picture is seen from (radians, toward the viewer's right).</summary>
    public static float TurnOf(StatueDesign d) => Turned.TryGetValue(d.Key, out float t) ? t : StartTurn;
    /// <summary>The design this shows.</summary>
    public StatueDesign Design => _design;

    /// <summary>The turn step it is seen from now.</summary>
    private int Step => (int)MathF.Round(Turn / (MathF.Tau / TexArt.StatueTurns));

    public override void _GuiInput(InputEvent e)
    {
        if (_design.Figures.Length == 0) return;
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
        {
            if (mb.Pressed && mb.DoubleClick) { Turned.Remove(_design.Key); _dragKey = null; QueueRedraw(); }
            else if (mb.Pressed)
            {
                _dragKey = _design.Key;
                _dragOwner = GetInstanceId();
                _dragX = float.NaN; // (taken from the first movement, in the screen's own pixels: see _Input)
            }
            else _dragKey = null;
            AcceptEvent(); // (never a click on the world under the window)
        }
        else if (e is InputEventMouseMotion && _dragKey != null) AcceptEvent();
    }

    /// <summary>
    /// The drag follows every movement of the mouse, wherever it is (off the picture too), until the button is let go.
    /// Listened for here rather than in <see cref="_GuiInput"/>: Inspect may rebuild under a drag (a new portrait carries
    /// it on, taking it over from the one freed) and the new one would not hear of moves begun on the old.
    /// </summary>
    public override void _Input(InputEvent e)
    {
        if (_dragKey != _design.Key || !IsVisibleInTree()) return;
        if (_dragOwner != GetInstanceId())
        {
            if (InstanceFromId(_dragOwner) is StatuePortrait { } owner && IsInstanceValid(owner) && owner.IsVisibleInTree()) return; // (another shows it)
            _dragOwner = GetInstanceId();
        }
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }) { _dragKey = null; QueueRedraw(); return; }
        if (e is not InputEventMouseMotion mm) return;
        float x = mm.Position.X;
        if (!float.IsNaN(_dragX) && x != _dragX)
        {
            int was = Step;
            // Grabbed and pulled: drag right and its front goes right.
            Turned[_design.Key] = Turn + (x - _dragX) * TurnPerPixel;
            if (Step != was) QueueRedraw();
        }
        _dragX = x;
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        bool mine = _dragKey == _design.Key;
        if (mine && !Input.IsMouseButtonPressed(MouseButton.Left)) _dragKey = null; // let go (wherever the release went)
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _next) return;
        _next = now + (mine ? 1 / 30.0 : 0.1); // (a turn under way, or the picture itself, comes in over a few frames)
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_design.Figures.Length == 0) return;
        int step = Step;
        var tex = TexArt.StatuePortrait(_design, this, step);
        TextureFilter = FaceArt.Filter(tex, Size);
        TexArt.DrawStatue(this, _design, new Rect2(Vector2.Zero, Size), this, step);
        if (tex == null) return;
        // A quiet hint that it turns (brighter while the mouse is on it), and how far round it is seen from.
        bool lit = _hover || _dragKey == _design.Key;
        int deg = ((step % TexArt.StatueTurns + TexArt.StatueTurns) % TexArt.StatueTurns) * 360 / TexArt.StatueTurns;
        string hint = deg == 0 ? "◄ drag to turn ►" : $"◄ {(deg > 180 ? deg - 360 : deg)}° ►";
        var col = Tok(lit ? "dim" : "faint");
        col.A *= lit ? 0.9f : 0.45f;
        GlyphDraw.Text(this, hint, new Vector2(Size.X - (hint.Length + 1) * Cw, Size.Y - Ch * 1.15f), hint.Length * Cw + 2, col);
    }
}
