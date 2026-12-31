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
        else if (d.Figures.Length == 1 && d.Figures[0].Kind == FigureKind.Beast) { cols = (int)(cols * 1.4f); rows = (int)(rows * 0.86f); } // (a beast is longer than it is tall)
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
    // A beast's model's points (read once).
    private static readonly Dictionary<int, Vector3[]> StatueBeastVerts = new();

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

    /// <summary>A sample is this wide for its height (a character, two samples each way, is 3 by 4).</summary>
    private const float SampleAspect = 0.75f;
    /// <summary>The view's height over a bust (degrees): the head pass sees a face nearly level, and its base with it.</summary>
    private const float BustElevation = 7f;

    /// <summary>
    /// The picture of a statue seen turned <paramref name="spin"/> radians round (toward the viewer's right). The base and
    /// every figure are seen by one camera: from the beast's own height above (or nearly level over a bust), turning about
    /// the middle of the base's top, so a beast stays planted where it stands as it goes round. The light stays put.
    /// </summary>
    private static async Task<Image?> ComposeStatue(StatueDesign d, float spin, Node host)
    {
        var look = StatueLook(d);
        int W = look.Cols * 2, H = look.RowCount * 2;
        var cv = new Canvas(W, H);
        bool group = d.Figures.Length > 1;
        var main = d.Figures[0];
        bool beast = main.Kind == FigureKind.Beast;
        BeastFrame? frame = beast ? FrameOf(main.Animal) : null;
        float elev = frame?.Elev ?? BustElevation;
        float hp = H * (beast ? 0.14f : d.Size == StatueSize.Grand ? 0.2f : 0.19f);
        // How wide the base's top may be (a square one seen across its corners, or the steps under it, must stay in the picture).
        float widen = d.Base == 1 ? 1f : 1.42f * (d.Base == 2 ? 1.28f : 1f);
        float rMax = W * SampleAspect * 0.47f / widen;
        float r = group ? Math.Min(rMax, W * 0.32f * SampleAspect) : beast ? rMax * 0.7f : Math.Min(rMax, W * 0.3f * SampleAspect);
        float s = 0;
        float Top(float rr) => hp * MathF.Cos(Mathf.DegToRad(elev)) + Lift(rr);
        float Lift(float rr) => (d.Base == 2 ? rr * 1.28f : rr + Math.Max(0.8f, rr * 0.04f)) * (d.Base == 1 ? 1f : 1.42f) * MathF.Sin(Mathf.DegToRad(elev)); // (as Plinth lifts it)
        // A swimmer or a flier is carved leaping or in flight, held up over its base on a post.
        bool mounted = !group && frame is { Mounted: true };
        float post = mounted ? H * 0.13f : 0;
        float ce = MathF.Cos(Mathf.DegToRad(elev));
        if (frame is { } f && !group)
        {
            // A beast alone: as big as the picture lets it be, the base sized to its feet (a mounted one's kept small).
            for (int k = 0; k < 4; k++)
            {
                float top = Top(r) + post * ce;
                s = MathF.Min(W / 2f * SampleAspect * 0.96f / f.HalfX, (H - top) * 0.97f / MathF.Max(0.01f, f.Up));
                if (f.Down < 0) s = MathF.Min(s, top * 0.95f / -f.Down);
                r = mounted ? W * SampleAspect * 0.22f : Math.Clamp(f.Foot * s * 1.12f, W * SampleAspect * 0.2f, rMax);
            }
        }
        float topRow = Top(r) + post * ce;
        bool studs = d.Gem >= 0 && !(d.GemSetting == 0 && Array.Exists(d.Figures, x => x.Kind == FigureKind.Person));
        // A lone beast's base is turned with it (its body along an edge of a square one), as the beast is turned by its pose.
        float baseSpin = frame is { } bf && !group ? spin - bf.Turn : spin;
        Plinth(cv, d, r, hp, elev, baseSpin, studs, post);

        if (group)
        {
            var second = d.Figures[1];
            int sw = (int)(W * 0.44f), sh = (int)((H - topRow) * (second.Kind == FigureKind.Beast ? 0.6f : 0.68f));
            int mw = (int)(W * 0.56f), mh = (int)((H - topRow) * 0.97f);
            // As it stands the first is on the left and the second on the right, a little behind; turned, the pair goes
            // round the middle of the base, whichever is nearer the viewer drawn in front.
            float dm = W / 2f - (W * 0.03f + mw / 2f), ds = W - sw / 2f - W * 0.03f - W / 2f;
            float cos = MathF.Cos(spin), sin = MathF.Sin(spin);
            int ml = (int)MathF.Round(W / 2f - dm * cos - mw / 2f), sl = (int)MathF.Round(W / 2f + ds * cos - sw / 2f);
            // Each stands on the top where the turn has brought it (further back is higher up the picture).
            float sink = MathF.Sin(Mathf.DegToRad(elev));
            float mFloor = topRow + dm * sin * sink * 0.5f, sFloor = topRow - ds * sin * sink * 0.5f + 0.05f * W * sink;
            bool secondInFront = -ds * sin - 0.05f * W > dm * sin; // (at rest the second stands a little behind)
            if (secondInFront) await Figure(cv, main, d.Turn, spin, mw, mh, ml, mFloor, 0.12f, host);
            await Figure(cv, second, -d.Turn, spin, sw, sh, sl, sFloor, secondInFront ? 0f : 0.12f, host); // (a second person turned toward the first)
            if (!secondInFront) await Figure(cv, main, d.Turn, spin, mw, mh, ml, mFloor, 0f, host);
        }
        else if (frame is not null)
        {
            if (await BeastSamples(main.Animal, spin, host, W, H, W / 2f, topRow, s) is { } got) Paste(cv, got, 0, 0, W, H, 0f);
        }
        else
        {
            int mw = (int)(W * 0.86f), mh = (int)((H - topRow) * 0.97f);
            await Figure(cv, main, d.Turn, spin, mw, mh, (W - mw) / 2, topRow - r * MathF.Sin(Mathf.DegToRad(elev)) * 0.3f, 0f, host);
        }
        Stuff(cv, d);
        return FacePainter.PaintSamples(look, cv.A, cv.B, cv.C, cv.Alb, [0x808080, 0x808080, 0x808080, 0x808080, 0x808080, 0x808080]);
    }

    /// <summary>One solid of a base: a box (half <see cref="R"/> across each way) or a drum (radius <see cref="R"/>), from
    /// <see cref="Y0"/> up to <see cref="Y1"/> (in samples' heights).</summary>
    private readonly record struct Block(bool Round, float R, float Y0, float Y1, int Tier);

    /// <summary>
    /// Draws the base as a solid seen by the statue's camera (looking down <paramref name="elev"/> degrees, the base turned
    /// <paramref name="spin"/> round): a square plinth with a foot and a cornice, a round drum with its rings, or three
    /// steps, each sample a ray cast at it. Its top's middle (where the figure stands) falls on <see cref="ComposeStatue"/>'s
    /// top row. Where it is inscribed a sunk band of marks runs across its front (round a drum, with it as it turns); a gem
    /// garnish not set as eyes is a row of studs under the cornice.
    /// </summary>
    private static void Plinth(Canvas cv, StatueDesign d, float r, float hp, float elev, float spin, bool studs, float post = 0)
    {
        float e = Mathf.DegToRad(elev), ce = MathF.Cos(e), se = MathF.Sin(e);
        var blocks = new List<Block>();
        float lip = Math.Max(0.8f, r * 0.04f);
        switch (d.Base)
        {
            case 1: // a round drum with a ring at its foot and its top
                blocks.Add(new Block(true, r, 0, hp, 0));
                blocks.Add(new Block(true, r + lip, 0, 1.2f, 0));
                blocks.Add(new Block(true, r + lip, hp - 1.4f, hp, 0));
                break;
            case 2: // three steps, the figure on the top one
                for (int t = 0; t < 3; t++) blocks.Add(new Block(false, r * (1 + 0.14f * (2 - t)), hp * t / 3f, hp * (t + 1) / 3f, t));
                break;
            default: // a square plinth with a foot and a cornice standing out a little
                blocks.Add(new Block(false, r, 0, hp, 0));
                blocks.Add(new Block(false, r + lip, 0, 1.4f, 0));
                blocks.Add(new Block(false, r + lip, hp - 1.6f, hp, 0));
                break;
        }
        float bottom = (d.Base == 2 ? r * 1.28f : r) + (d.Base == 2 ? 0 : lip);
        float lift = bottom * (d.Base == 1 ? 1f : 1.42f) * se; // (the nearest corner of the foot, at any turn, stays in the picture)
        var right = new Vector3(1, 0, 0);
        if (post > 0) blocks.Add(new Block(true, Math.Max(1.4f, r * 0.09f), hp, hp + post, 1)); // the post a leaping or flying beast is held up on
        var up = new Vector3(0, ce, -se);
        var back = new Vector3(0, se, ce);
        float cs = MathF.Cos(spin), sn = MathF.Sin(spin);
        Vector3 ToLocal(Vector3 v) => new(v.X * cs - v.Z * sn, v.Y, v.X * sn + v.Z * cs);   // turned back by the spin
        Vector3 ToWorld(Vector3 v) => new(v.X * cs + v.Z * sn, v.Y, -v.X * sn + v.Z * cs);  // and round again
        var dir = ToLocal(-back);
        var main = blocks[0];
        float bandY = d.Base == 2 ? hp / 6f - 1 : hp * 0.45f - 1;
        float studY = hp - (d.Base == 2 ? hp / 6f + 1 : 3.6f);
        float half = main.Round ? main.R * 1.15f : main.R - 2.5f;
        float cx = cv.W / 2f;
        for (int y = 0; y < cv.H; y++)
        for (int x = 0; x < cv.W; x++)
        {
            float sx = (x + 0.5f - cx) * SampleAspect, sy = y + 0.5f - lift;
            var o = ToLocal(right * sx + up * sy + back * 1000f);
            float best = float.MaxValue;
            Vector3 n = default;
            int tier = 0;
            Block hit = default;
            foreach (var b in blocks)
                if (Cast(b, o, dir) is var (t, nl) && t < best) { best = t; n = nl; tier = b.Tier; hit = b; }
            if (best == float.MaxValue) continue;
            var p = o + dir * best;
            int id = 25;
            float? fixedLight = null;
            bool front = n.Y < 0.5f;
            // The inscription and the studs, on the main body's face toward the front.
            if (front && hit == main || front && d.Base == 2 && tier == 0)
            {
                float along = main.Round ? MathF.Atan2(p.X, p.Z) * main.R : n.Z > 0.7f ? p.X : float.NaN;
                bool facing = main.Round ? MathF.Abs(MathF.Atan2(p.X, p.Z)) < 1.25f : n.Z > 0.7f;
                if (facing && !float.IsNaN(along))
                {
                    if (d.Inscribed && MathF.Abs(along) < half)
                    {
                        if (p.Y >= bandY - 0.6f && p.Y < bandY) { n = (n * 0.8f + new Vector3(0, -0.6f, 0)).Normalized(); fixedLight = 0.22f; }
                        else if (p.Y >= bandY + 2 && p.Y < bandY + 2.6f) { n = (n * 0.8f + new Vector3(0, 0.6f, 0)).Normalized(); fixedLight = 0.62f; }
                        else if (p.Y >= bandY && p.Y < bandY + 2)
                        {
                            int ch = (int)MathF.Floor((along + half) / 1.5f); // a character is two samples wide
                            bool space = Colony.Core.Procedural.Noise.Hash(ch, d.Seed, 5, 0x51A8) < 0.2f || ch == 0 || along >= half - 1.5f;
                            var wn = ToWorld(n);
                            float shade = 0.4f + 0.6f * MathF.Max(0, wn.Dot(back));
                            fixedLight = space ? 0.18f : (0.82f + 0.1f * Colony.Core.Procedural.Noise.Hash(ch, (int)p.Y, d.Seed, 0x51A7)) * shade;
                            id = space ? 25 : 27;
                        }
                    }
                    if (studs && p.Y >= studY && p.Y < studY + 2 && MathF.Abs(along) < half - 1)
                    {
                        float m = ((along + 100 * 3.75f) % 3.75f);
                        if (m < 1.5f)
                        {
                            n = (n + new Vector3(m < 0.75f ? -0.4f : 0.4f, p.Y - studY < 1 ? -0.3f : 0.4f, 0)).Normalized();
                            fixedLight = 0.7f;
                            id = GemId;
                        }
                    }
                }
            }
            var w = ToWorld(n);
            var vn = new Vector3(w.Dot(right), w.Dot(up), w.Dot(back)).Normalized();
            // The top a flat bright plane and the sides falling off with the light, each block's edges chiselled in, so the
            // base reads as a solid from every turn (top and front lit alike melt into one lopsided shape).
            bool top = n.Y > 0.5f;
            float l = fixedLight ?? (top ? 0.84f + 0.06f * MathF.Max(0, vn.Dot(StatueLight)) : 0.14f + 0.6f * MathF.Max(0, vn.Dot(StatueLight)));
            float rim;
            if (hit.Round) rim = top ? hit.R - MathF.Sqrt(p.X * p.X + p.Z * p.Z) : MathF.Min(hit.Y1 - p.Y, p.Y - hit.Y0);
            else
            {
                float ex = hit.R - MathF.Abs(p.X), ez = hit.R - MathF.Abs(p.Z), ey = MathF.Min(hit.Y1 - p.Y, p.Y - hit.Y0);
                rim = top ? MathF.Min(ex, ez) : MathF.Min(MathF.Abs(n.X) > 0.5f ? ez : ex, ey);
            }
            if (fixedLight == null && rim < 0.8f) l *= top ? 0.62f : 0.7f;
            cv.Set(x, y, vn, l, 0.78f - 0.02f * tier, id);
        }
    }

    /// <summary>Where a ray (in the base's own frame) first meets a block, and its outward normal there; null if it misses.</summary>
    private static (float T, Vector3 N)? Cast(Block b, Vector3 o, Vector3 d)
    {
        if (!b.Round)
        {
            float t0 = float.MinValue, t1 = float.MaxValue;
            Vector3 nn = default;
            for (int a = 0; a < 3; a++)
            {
                float oa = a == 0 ? o.X : a == 1 ? o.Y : o.Z, da = a == 0 ? d.X : a == 1 ? d.Y : d.Z;
                float lo = a == 1 ? b.Y0 : -b.R, hi = a == 1 ? b.Y1 : b.R;
                if (MathF.Abs(da) < 1e-7f) { if (oa < lo || oa > hi) return null; continue; }
                float ta = (lo - oa) / da, tb = (hi - oa) / da;
                float sign = -1;
                if (ta > tb) { (ta, tb) = (tb, ta); sign = 1; }
                if (ta > t0)
                {
                    t0 = ta;
                    nn = a == 0 ? new Vector3(sign, 0, 0) : a == 1 ? new Vector3(0, sign, 0) : new Vector3(0, 0, sign);
                }
                t1 = MathF.Min(t1, tb);
                if (t0 > t1) return null;
            }
            return t0 > 0 ? (t0, nn) : null;
        }
        float best = float.MaxValue;
        Vector3 n = default;
        // Its top.
        if (d.Y < 0)
        {
            float t = (b.Y1 - o.Y) / d.Y;
            var p = o + d * t;
            if (t > 0 && p.X * p.X + p.Z * p.Z <= b.R * b.R) { best = t; n = Vector3.Up; }
        }
        // Its side.
        float A = d.X * d.X + d.Z * d.Z, B = 2 * (o.X * d.X + o.Z * d.Z), C = o.X * o.X + o.Z * o.Z - b.R * b.R;
        float disc = B * B - 4 * A * C;
        if (A > 1e-9f && disc >= 0)
        {
            float t = (-B - MathF.Sqrt(disc)) / (2 * A);
            var p = o + d * t;
            if (t > 0 && t < best && p.Y >= b.Y0 && p.Y <= b.Y1) { best = t; n = new Vector3(p.X, 0, p.Z) / b.R; }
        }
        return best == float.MaxValue ? null : (best, n);
    }

    /// <summary>One figure drawn into a box of the picture (its left edge; its middle standing at row <paramref name="floor"/>
    /// of the picture): a bust its lowest row there, a beast its feet's middle.</summary>
    private static async Task Figure(Canvas cv, StatueFigure f, int turn, float spin, int w, int h, int left, float floor, float back, Node host)
    {
        if (f.Kind == FigureKind.Beast)
        {
            var fr = FrameOf(f.Animal);
            float s = MathF.Min(w / 2f * SampleAspect * 0.96f / fr.HalfX, h * 0.97f / MathF.Max(0.01f, fr.Up));
            if (await BeastSamples(f.Animal, spin, host, cv.W, cv.H, left + w / 2f, floor, s) is { } beast) Paste(cv, beast, 0, 0, cv.W, cv.H, back);
            return;
        }
        if (FacePainter.HeadSamples(f.Face, HeadYaw(turn) - Mathf.RadToDeg(spin), w, h) is not { } got) return;
        // Its lowest row with anything in it sits on the floor (a bust's cut shoulders on the plinth).
        int low = 0;
        for (int y = 0; y < h && low == 0; y++)
            for (int x = 0; x < w; x++)
                if (got.A[(y * w + x) * 4 + 3] != 0) { low = Math.Max(1, y); break; }
        low = Math.Max(0, low - 1);
        Paste(cv, (got.A, got.B), left, (int)MathF.Round(floor) - low, w, h, back);
    }

    /// <summary>Copies a figure's samples (<paramref name="w"/> by <paramref name="h"/>) into the picture at
    /// (<paramref name="left"/>, <paramref name="bottom"/>), wherever it has something, set back by <paramref name="back"/>.</summary>
    private static void Paste(Canvas cv, (byte[] A, byte[] B) got, int left, int bottom, int w, int h, float back)
    {
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int at = (y * w + x) * 4;
            if (got.A[at + 3] == 0) continue;
            int tx = left + x, ty = bottom + y;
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
        // A gem garnish: set as the eyes (where the face has any), else as a row of studs round the base (cut by Plinth).
        Color? gem = d.Gem >= 0 ? MeshKit.Rgb(Statues.Material(d.Gem).Colour) : null;
        bool gemEyes = gem != null && d.GemSetting == 0 && Array.Exists(d.Figures, x => x.Kind == FigureKind.Person);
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

    /// <summary>
    /// How a beast stands for its statue, from every turn (in its model's units): the middle of its feet (the point it turns
    /// about, set on the middle of the base's top), how far it reaches either side of that and above and below it as the
    /// camera sees it, how far its feet spread from it (the base's size), the view's height (its portrait's pose), and the
    /// distance that holds the whole of it in front of the camera; whether it is carved held up on a post (a swimmer, a flier).
    /// </summary>
    private readonly record struct BeastFrame(Vector3 Pivot, float HalfX, float Up, float Down, float Foot, float Elev, float Reach, float Turn, string Plan, bool Mounted);
    private static readonly Dictionary<int, BeastFrame> BeastFrames = new();

    private static ArrayMesh BeastMesh(AnimalKind kind)
    {
        if (!PortraitMeshes.TryGetValue(kind.Index, out var mesh))
            PortraitMeshes[kind.Index] = mesh = AnimalModels.Build(kind, new AnimalModels.Paint(new Shader { Code = AnimalSprites.BakeCode }));
        return mesh;
    }

    private static Basis BeastBasis(BeastFrame f, float spin) =>
        new Basis(Vector3.Right, Mathf.DegToRad(f.Elev)) * new Basis(Vector3.Up, -f.Turn - Mathf.Pi / 2 + spin);

    private static BeastFrame FrameOf(AnimalKind kind)
    {
        if (BeastFrames.TryGetValue(kind.Index, out var got)) return got;
        using var doc = JsonDocument.Parse(kind.Look);
        string plan = doc.RootElement.TryGetProperty("plan", out var p) ? p.GetString() ?? "quadruped" : "quadruped";
        var mesh = BeastMesh(kind);
        if (!StatueBeastVerts.TryGetValue(kind.Index, out var verts))
        {
            var all = new List<Vector3>();
            for (int s = 0; s < mesh.GetSurfaceCount(); s++) all.AddRange(mesh.SurfaceGetArrays(s)[(int)Mesh.ArrayType.Vertex].AsVector3Array());
            StatueBeastVerts[kind.Index] = verts = all.ToArray();
        }
        var (turn, height) = Pose(plan, kind);
        var lo = new Vector3(1e9f, 1e9f, 1e9f);
        var hi = -lo;
        foreach (var v in verts) { lo = lo.Min(v); hi = hi.Max(v); }
        var pivot = new Vector3((lo.X + hi.X) / 2, lo.Y, (lo.Z + hi.Z) / 2);
        // Its feet's spread: the parts of it in the lowest third (legs, a belly on the ground, a tail's tip), else all of it.
        float foot = 0, reach = 0;
        float footLine = lo.Y + (hi.Y - lo.Y) * 0.33f;
        foreach (var v in verts)
        {
            float dx = v.X - pivot.X, dz = v.Z - pivot.Z, flat = MathF.Sqrt(dx * dx + dz * dz);
            if (v.Y <= footLine) foot = MathF.Max(foot, flat);
            reach = MathF.Max(reach, (v - pivot).Length());
        }
        if (foot <= 0) foot = reach;
        foot = MathF.Min(foot, reach * 0.5f); // (a long tail, neck or fish lying on it needn't size the base)
        bool mounted = plan is "fish" or "whale" or "squid" or "ray" or "jelly" || plan == "bird" && System.Text.RegularExpressions.Regex.IsMatch(kind.Look, "\"spread\"\\s*:\\s*true");
        var f = new BeastFrame(pivot, 0, 0, 0, foot, Math.Clamp(height, 8f, 16f), reach, turn, plan, mounted); // (a bird with its wings spread seen no higher than a beast: its base with it)
        float halfX = 0, up = 0, down = 0;
        for (int k = 0; k < StatueTurns; k++)
        {
            var b = BeastBasis(f, k * StatueStep);
            foreach (var v in verts)
            {
                var q = b * (v - pivot);
                halfX = MathF.Max(halfX, MathF.Abs(q.X)); up = MathF.Max(up, q.Y); down = MathF.Min(down, q.Y);
            }
        }
        f = f with { HalfX = MathF.Max(halfX, 1e-3f), Up = up, Down = down };
        BeastFrames[kind.Index] = f;
        return f;
    }

    /// <summary>
    /// A beast's samples for the whole picture (<paramref name="w"/> by <paramref name="h"/>): its model rendered from its
    /// portrait's pose turned <paramref name="spin"/> more (toward the viewer's right) about the middle of its feet, which
    /// falls on sample (<paramref name="px"/>, <paramref name="py"/>), at <paramref name="scale"/> samples a model unit.
    /// A sample whose middle misses the model takes any covered pixel of its own block, so thin parts (a trunk, a leg, a
    /// wing edge-on) never fall between samples and break off.
    /// </summary>
    private static async Task<(byte[], byte[])?> BeastSamples(AnimalKind kind, float spin, Node host, int w, int h, float px, float py, float scale)
    {
        var f = FrameOf(kind);
        var mesh = BeastMesh(kind);
        using var doc = JsonDocument.Parse(kind.Look);
        var basis = BeastBasis(f, spin);
        var pv = basis * f.Pivot;
        float size = h / scale; // world units the picture's height spans
        var centre = new Vector2(pv.X + (w / 2f - px) * SampleAspect / scale, pv.Y + (h / 2f - py) / scale);
        var pix = new Vector2I(w * 3, h * 4);
        var colour = StageSized(host, mesh, basis, centre, size, 0, pix, f.Reach);
        var data = StageSized(host, mesh, basis, centre, size, 1, pix, f.Reach);
        for (int i = 0; i < 3; i++) await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var c = colour.GetTexture().GetImage();
        var dd = data.GetTexture().GetImage();
        colour.QueueFree();
        data.QueueFree();
        if (c == null || dd == null || c.IsEmpty() || dd.IsEmpty()) return null;
        c.Convert(Image.Format.Rgba8);
        dd.Convert(Image.Format.Rgba8);
        byte[] cb = c.GetData(), db = dd.GetData();
        int iw = c.GetWidth(), ih = c.GetHeight();
        var coat = CoatOf(f.Plan, doc.RootElement);
        int mat = coat switch { Coat.Fur or Coat.Feather => 26, Coat.Shell or Coat.Chitin => 27, Coat.Scale => 28, _ => 25 };
        byte[] a = new byte[w * h * 4], b = new byte[w * h * 4];
        for (int j = 0; j < h; j++)
        for (int i = 0; i < w; i++)
        {
            int at = (j * w + i) * 4;
            a[at] = 128; a[at + 1] = 128; a[at + 2] = 255; b[at + 2] = 255;
            // The block of pixels this sample covers (image rows run down; sample rows up), its middle first.
            int bx0 = i * iw / w, bx1 = Math.Max(bx0 + 1, (i + 1) * iw / w), by0 = (h - 1 - j) * ih / h, by1 = Math.Max(by0 + 1, (h - j) * ih / h);
            int sx = Math.Min((bx0 + bx1) / 2, iw - 1), sy = Math.Min((by0 + by1) / 2, ih - 1);
            if (cb[(sy * iw + sx) * 4 + 3] < 128)
            {
                bool found = false;
                for (int yy = by0; yy < by1 && !found; yy++)
                for (int xx = bx0; xx < bx1 && !found; xx++)
                {
                    int ox = Math.Min(xx, iw - 1), oy = Math.Min(yy, ih - 1);
                    if (cb[(oy * iw + ox) * 4 + 3] >= 128) { sx = ox; sy = oy; found = true; }
                }
                if (!found) continue;
            }
            int q = (sy * iw + sx) * 4;
            float nx = db[q] / 255f * 2 - 1, ny = db[q + 1] / 255f * 2 - 1, nz = MathF.Sqrt(MathF.Max(0, 1 - nx * nx - ny * ny));
            float dif = MathF.Max(0, nx * StatueLight.X + ny * StatueLight.Y + nz * StatueLight.Z);
            float rim = MathF.Pow(Math.Clamp(1 - nz, 0, 1), 3) * Math.Clamp(nx * 0.8f + 0.35f, 0, 1);
            float l = MathF.Max(0.26f, 0.20f + 0.80f * dif + 0.30f * rim + 0.08f * ny); // (the side away from the light stays carved, not lost)
            a[at] = U8(nx * 0.5f + 0.5f); a[at + 1] = U8(ny * 0.5f + 0.5f); a[at + 2] = U8(nz * 0.5f + 0.5f); a[at + 3] = (byte)mat;
            b[at] = U8(l); b[at + 1] = 128; b[at + 2] = 100; b[at + 3] = 0;
        }
        return (a, b);
    }

    private static SubViewport StageSized(Node host, ArrayMesh mesh, Basis basis, Vector2 centre, float size, int mode, Vector2I px, float reach)
    {
        var vp = new SubViewport
        {
            Size = px, TransparentBg = true, OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once, RenderTargetClearMode = SubViewport.ClearMode.Always,
            Msaa3D = Viewport.Msaa.Disabled, GuiDisableInput = true,
        };
        float depth = MathF.Max(16f, reach * 3 + 4); // (a big model's near side never cut by the camera)
        vp.AddChild(new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal, Size = size, Near = 0.05f, Far = depth * 2.5f, Current = true,
            Position = new Vector3(centre.X, centre.Y, depth),
        });
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh, InstanceCount = 1 };
        mm.SetInstanceTransform(0, new Transform3D(basis, Vector3.Zero));
        mm.SetInstanceCustomData(0, new Color(mode, 0, 0, 0));
        vp.AddChild(new MultiMeshInstance3D { Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        host.AddChild(vp);
        return vp;
    }

    /// <summary>
    /// The dev check of beasts' statues from every side (<c>--statue-sheet=PATH</c>, <c>--sheet-animals=I,J,...</c> or a spread of
    /// the kinds, <c>--sheet-turns=N</c>, <c>--sheet-stuff=N</c>): each beast a row, each turn a column, saved as one PNG; then quits.
    /// </summary>
    public static async Task StatueSheet(Node host, string path)
    {
        var all = Animals.All;
        int[] kinds = Main.Arg("--sheet-animals") is { Length: > 0 } list
            ? Array.ConvertAll(list.Split(','), int.Parse)
            : System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(System.Linq.Enumerable.Range(0, 10), i => i * all.Count / 10));
        int turns = Main.Arg("--sheet-turns") is { } nt ? int.Parse(nt) : 8;
        int stuff = Main.Arg("--sheet-stuff") is { } ns ? int.Parse(ns) : 0;
        var rows = new List<List<Image>>();
        foreach (int k in kinds)
        {
            var kind = Animals.ByIndex(k % all.Count);
            var d = new StatueDesign { Material = stuff, Size = StatueSize.Grand, Subject = StatueSubject.Animal, Figures = [StatueFigure.Of(kind)], Base = k % 3, Seed = k };
            var row = new List<Image>();
            for (int t = 0; t < turns; t++)
            {
                var img = await ComposeStatue(d, t * MathF.Tau / turns, host);
                if (img == null) continue;
                img.Resize(img.GetWidth() / 2, img.GetHeight() / 2, Image.Interpolation.Bilinear);
                row.Add(img);
            }
            GD.Print($"statue-sheet: row {rows.Count} = {k} {kind.Id} ({FrameOf(kind).Plan})");
            rows.Add(row);
        }
        int cw = 0, ch = 0;
        foreach (var r in rows) foreach (var i in r) { cw = Math.Max(cw, i.GetWidth()); ch = Math.Max(ch, i.GetHeight()); }
        var sheet = Image.CreateEmpty(Math.Max(1, cw * turns), Math.Max(1, ch * rows.Count), false, Image.Format.Rgba8);
        for (int y = 0; y < rows.Count; y++)
            for (int x = 0; x < rows[y].Count; x++)
            {
                var i = rows[y][x];
                i.Convert(Image.Format.Rgba8);
                sheet.BlitRect(i, new Rect2I(0, 0, i.GetWidth(), i.GetHeight()), new Vector2I(x * cw, y * ch));
            }
        sheet.SavePng(path);
        GD.Print($"statue-sheet: saved {path}");
        host.GetTree().Quit();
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
