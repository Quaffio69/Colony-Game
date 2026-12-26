using System;

namespace Colony.Core.Agents;

/// <summary>One character of a portrait: the glyph, its colour and the cell's fill (0xAARRGGBB; alpha 0: no fill).</summary>
public readonly record struct FaceCell(char G, uint Fg, uint Bg);

/// <summary>
/// A face drawn as coloured ASCII, the way Inspect shows a colonist (docs/design/people.md, Faces): a grid of
/// <see cref="W"/> x <see cref="H"/> cells, each a glyph on a filled cell, built in layers: shoulders in the clothes'
/// colour, hair that falls behind, the head (its skin shaded from the top left, its edge drawn in ( / \ ) strokes), ears,
/// marks, the hair on top, brows, eyes, nose, beard and moustache, mouth, then the race's own things (an alien's antennae
/// and crest stone, a kaijin's gills and pearl). Drawn symmetric about the middle (a mirrored glyph on the other side),
/// with small differences hashed from the genes so two faces of the same traits still differ in their strands and spots.
/// Cells are about 0.55 as wide as tall (a monospace glyph): shapes are laid out in rows, widths scaled by that.
/// </summary>
public sealed class FacePortrait
{
    public const int W = 26, H = 18;
    /// <summary>A cell's width over its height, which the shapes are laid out for.</summary>
    public const float Aspect = 0.55f;
    private const float Cx = W / 2f; // the middle runs between columns 12 and 13
    private const uint Opaque = 0xFF000000;

    public readonly FaceCell[] Cells = new FaceCell[W * H];
    public FaceCell this[int x, int y] => Cells[y * W + x];

    private readonly Face _f;
    private readonly float[] _head = new float[W * H]; // the head's normalized distance (inside below 1)
    private readonly bool[] _done = new bool[W * H];   // cells a feature took, that later ones leave alone (hair over marks)
    private float _hcy, _hb; // the head's middle row and half height

    private FacePortrait(in Face f) => _f = f;

    /// <summary>The portrait of a face, in clothes of <paramref name="clothes"/> (0xRRGGBB).</summary>
    public static FacePortrait Of(in Face face, uint clothes)
    {
        var p = new FacePortrait(face);
        if (face.Alien) p.DrawAlien(clothes);
        else if (face.Kaijin) p.DrawKaijin(clothes);
        else p.DrawDwarf(clothes);
        return p;
    }

    /// <summary>The portrait as plain text (rows of glyphs), for tools and tests.</summary>
    public string Text()
    {
        var sb = new System.Text.StringBuilder();
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++) sb.Append(this[x, y].G);
            sb.Append('\n');
        }
        return sb.ToString();
    }

    // ---- Colour -------------------------------------------------------------------------------------------------

    private static uint Mul(uint c, float k) =>
        (uint)Math.Clamp((int)(((c >> 16) & 255) * k), 0, 255) << 16 | (uint)Math.Clamp((int)(((c >> 8) & 255) * k), 0, 255) << 8 | (uint)Math.Clamp((int)((c & 255) * k), 0, 255);

    private static uint Lerp(uint a, uint b, float t)
    {
        int L(int s) => (int)(((a >> s) & 255) + ((((b >> s) & 255) - (float)((a >> s) & 255)) * t));
        return (uint)Math.Clamp(L(16), 0, 255) << 16 | (uint)Math.Clamp(L(8), 0, 255) << 8 | (uint)Math.Clamp(L(0), 0, 255);
    }

    private static float Lum(uint c) => (0.299f * ((c >> 16) & 255) + 0.587f * ((c >> 8) & 255) + 0.114f * (c & 255)) / 255f;

    /// <summary>Lines drawn on a colour: darker on light, lighter on dark.</summary>
    private static uint Ink(uint on, float k = 0.55f) => Lum(on) < 0.3f ? Lerp(on, 0xf0e8e0, 0.42f) : Mul(on, k);

    // ---- The grid -----------------------------------------------------------------------------------------------

    private static bool In(int x, int y) => (uint)x < W && (uint)y < H;
    private static int Mirror(int x) => W - 1 - x;
    private static char MirrorGlyph(char g) => g switch
    {
        '/' => '\\', '\\' => '/', '(' => ')', ')' => '(', '<' => '>', '>' => '<', '{' => '}', '}' => '{', '[' => ']', ']' => '[',
        'd' => 'b', 'b' => 'd', 'p' => 'q', 'q' => 'p', '`' => '\'', _ => g,
    };

    /// <summary>Glyph and fill (fill 0: keep the cell's).</summary>
    private void Put(int x, int y, char g, uint fg, uint bg = 0, bool take = false)
    {
        if (!In(x, y)) return;
        int i = y * W + x;
        var old = Cells[i];
        Cells[i] = new FaceCell(g, fg, bg != 0 ? bg | Opaque : old.Bg);
        if (take) _done[i] = true;
    }

    /// <summary><see cref="Put"/> here and mirrored across the middle.</summary>
    private void Sym(int x, int y, char g, uint fg, uint bg = 0, bool take = false)
    {
        Put(x, y, g, fg, bg, take);
        Put(Mirror(x), y, MirrorGlyph(g), fg, bg, take);
    }

    /// <summary>A row of glyphs from a column (spaces leave the glyph blank but keep the fill).</summary>
    private void Row(int x, int y, string s, uint fg, uint bg = 0, bool take = false)
    {
        for (int k = 0; k < s.Length; k++)
            if (s[k] != '·') Put(x + k, y, s[k], fg, bg, take);
    }

    private bool Free(int x, int y) => In(x, y) && !_done[y * W + x];
    private bool Head(int x, int y) => In(x, y) && _head[y * W + x] < 1f;
    private uint BgAt(int x, int y) => In(x, y) ? Cells[y * W + x].Bg & 0xFFFFFF : 0;

    /// <summary>A hash of the genes and a cell (0..1): the small differences.</summary>
    private float Hash(int x, int y, int salt = 0) => Procedural.Noise.Hash(x, y, salt, unchecked((int)_f.Genes ^ (int)(_f.Genes >> 32)));

    /// <summary>A column's distance from the middle, in rows (the shapes' unit).</summary>
    private static float Dx(int x) => MathF.Abs(x + 0.5f - Cx) * Aspect;

    // ---- The head -----------------------------------------------------------------------------------------------

    /// <summary>Lays out the head: middle row <paramref name="cy"/>, half height <paramref name="b"/>, half width
    /// <paramref name="a"/> (rows), narrowing below the middle by <paramref name="taper"/>; <paramref name="square"/> flattens
    /// it toward a box. Fills it with the skin, lit from the top left, its edge in strokes.</summary>
    private void DrawHead(float cy, float b, float a, float taper, float square, uint skin, Func<int, int, bool>? notch = null)
    {
        Layout(cy, b, a, taper, square, notch);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float d = _head[y * W + x];
                if (d >= 1) continue;
                float u = (x + 0.5f - Cx) * Aspect / a, v = (y + 0.5f - cy) / b;
                float lit = 1.04f - 0.09f * u - 0.1f * v - 0.2f * MathF.Max(0, d - 0.72f) / 0.28f;
                uint bg = Mul(skin, lit);
                bool edge = !Head(x - 1, y) || !Head(x + 1, y) || !Head(x, y - 1) || !Head(x, y + 1);
                char g = ' ';
                if (edge)
                {
                    float n = MathF.Sqrt(u * u + v * v) + 1e-4f, nx = u / n, ny = v / n;
                    g = MathF.Abs(ny) < 0.42f ? (nx < 0 ? '(' : ')')
                        : ny < 0 ? (MathF.Abs(nx) < 0.38f ? '-' : nx < 0 ? '/' : '\\')
                        : MathF.Abs(nx) < 0.38f ? '_' : nx < 0 ? '\\' : '/';
                }
                Put(x, y, g, Ink(skin, 0.5f), bg);
            }
    }

    /// <summary>The head's distances without drawing it (hair that falls behind it and the ears need them first).</summary>
    private void Layout(float cy, float b, float a, float taper, float square, Func<int, int, bool>? notch = null)
    {
        _hcy = cy;
        _hb = b;
        float p = 2 + square * 2.5f;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float v = (y + 0.5f - cy) / b;
                float wa = a * (v > 0 ? 1 - taper * MathF.Pow(v, 1.3f) : 1);
                float u = (x + 0.5f - Cx) * Aspect / wa;
                float d = MathF.Pow(MathF.Pow(MathF.Abs(u), p) + MathF.Pow(MathF.Abs(v), p), 1 / p);
                if (notch != null && notch(x, y)) d = 2;
                _head[y * W + x] = d;
            }
    }

    /// <summary>The first and last columns of the head in a row (-1 if none).</summary>
    private (int L, int R) HeadSpan(int y)
    {
        int l = -1, r = -1;
        for (int x = 0; x < W; x++)
            if (Head(x, y)) { if (l < 0) l = x; r = x; }
        return (l, r);
    }

    /// <summary>The top row of the head in a column (H if none).</summary>
    private int HeadTop(int x)
    {
        for (int y = 0; y < H; y++) if (Head(x, y)) return y;
        return H;
    }

    /// <summary>Shoulders in the clothes' colour from row <paramref name="top"/>, half <paramref name="half"/> rows wide
    /// there, widening down; a neck of skin above them from <paramref name="neckTop"/>.</summary>
    private void DrawShoulders(int top, float half, uint clothes, uint skin, int neckTop, float neckHalf)
    {
        for (int y = neckTop; y < top; y++)
            for (int x = 0; x < W; x++)
                if (Dx(x) <= neckHalf) Put(x, y, ' ', 0, Mul(skin, 0.8f));
        for (int y = top; y < H; y++)
        {
            float w = half + (y - top) * 1.3f;
            for (int x = 0; x < W; x++)
            {
                float dx = Dx(x);
                if (dx > w) continue;
                float lit = 1.0f - 0.08f * (x + 0.5f - Cx) / W * 4 - 0.25f * MathF.Max(0, dx - w + 0.6f);
                char g = dx > w - 0.55f ? (x < Cx ? '/' : '\\') : ' ';
                Put(x, y, g, Mul(clothes, 0.6f), Mul(clothes, lit));
            }
        }
    }

    // ---- Dwarves ------------------------------------------------------------------------------------------------

    private void DrawDwarf(uint clothes)
    {
        var f = _f;
        uint skin = f.Skin.Rgb, hair = f.HairColour.Rgb, strand = Ink(hair, 0.62f);
        // Shoulders: a mage's robe with a collar in a darker cut; neck under the chin.
        DrawShoulders(15, 3.4f, clothes, skin, 12, 1.4f);
        Sym(11, 15, '\\', Mul(clothes, 0.45f));
        Sym(12, 16, '\\', Mul(clothes, 0.45f));
        // The head's shape.
        var (a, b, taper, square) = f.Head.Id switch
        {
            "square" => (4.2f, 5.4f, 0.12f, 0.8f),
            "long" => (3.7f, 5.8f, 0.2f, 0.1f),
            "broad" => (4.6f, 5.1f, 0.15f, 0.3f),
            _ => (4.2f, 5.4f, 0.18f, 0.0f),
        };
        float cy = 7.2f;
        // Ears, then hair that falls behind, then the head over both.
        bool earsHidden = f.Hair.Id is "long" or "mane" && !f.Female || f.Female && f.Hair.Id is "long";
        Layout(cy, b, a, taper, square);
        if (!earsHidden) DwarfEars(skin);
        DwarfBackHair(hair, strand);
        DrawHead(cy, b, a, taper, square, skin);
        DwarfMarks(skin);
        DwarfHairCap(hair, strand, skin);
        DwarfBrows(hair, strand, skin);
        DwarfEyes(skin);
        DwarfNose(skin);
        DwarfBeard(hair, strand, skin);
        DwarfMouth(skin);
        if (f.Mark.Id == "rune")
        {
            Put(12, 4, '<', 0x9fe8ff);
            Put(13, 4, '>', 0x9fe8ff);
        }
    }

    private void DwarfEars(uint skin)
    {
        var f = _f;
        int top = f.Ears.Id is "big" ? 5 : f.Ears.Id is "small" ? 7 : 6, bottom = f.Ears.Id is "big" ? 9 : 8;
        for (int y = top; y <= bottom; y++)
        {
            var (l, _) = HeadSpan(y);
            if (l <= 0) continue;
            char g = y == top ? (f.Ears.Id == "pointed" ? '/' : '(') : y == bottom ? '(' : '(';
            Sym(l - 1, y, g, Ink(skin, 0.5f), Mul(skin, 0.88f));
            if (f.Ears.Id == "big") Sym(l - 2, y, y == top || y == bottom ? ' ' : '(', Ink(skin, 0.5f), Mul(skin, 0.84f));
        }
        if (f.Ears.Id == "pointed")
        {
            var (l, _) = HeadSpan(top);
            if (l > 1) Sym(l - 2, top - 1, '/', Ink(skin, 0.5f), Mul(skin, 0.88f));
        }
    }

    /// <summary>Hair outside the head: long hair down the sides, a mane all round, braids hanging.</summary>
    private void DwarfBackHair(uint hair, uint strand)
    {
        var f = _f;
        string s = f.Hair.Id;
        void Fall(int fromRow, int toRow, float width, float spread)
        {
            for (int y = fromRow; y <= toRow; y++)
            {
                var (l, _) = HeadSpan(y);
                if (l < 0) l = HeadSpan(Math.Min(y, (int)(_hcy + _hb) - 1)).L;
                if (l < 0) continue;
                int w = (int)MathF.Round(width + spread * (y - fromRow) / Math.Max(1, toRow - fromRow));
                for (int k = 1; k <= w; k++)
                {
                    int x = l - k + (y > _hcy + 2 ? 2 : 0);
                    char g = Hash(x, y, 3) < 0.5f ? '(' : '|';
                    Sym(x, y, g, strand, Mul(hair, 0.92f - 0.05f * k));
                }
            }
        }
        if (f.Female)
        {
            if (s == "long") Fall(3, 15, 2, 1);
            else if (s is "braids" or "side")
                for (int y = 6; y <= 15; y++)
                {
                    char g = (y & 1) == 0 ? '\\' : '/';
                    int x = 4;
                    Put(x, y, y == 15 ? 'o' : g, y == 15 ? 0xe8c060 : strand, y == 15 ? Mul(hair, 0.8f) : hair);
                    Put(x + 1, y, y == 15 ? ' ' : MirrorGlyph(g), strand, Mul(hair, 0.85f));
                    if (s == "braids")
                    {
                        Put(Mirror(x), y, y == 15 ? 'o' : MirrorGlyph(g), y == 15 ? 0xe8c060 : strand, y == 15 ? Mul(hair, 0.8f) : hair);
                        Put(Mirror(x + 1), y, y == 15 ? ' ' : g, strand, Mul(hair, 0.85f));
                    }
                }
            else if (s == "bun")
            {
                Row(10, 0, "·.--.·", strand, 0);
                Row(10, 1, "(~~~~)", strand, hair);
                Row(11, 0, "    ", strand, Mul(hair, 1.05f));
            }
        }
        else
        {
            if (s == "long") Fall(4, 13, 1, 1);
            else if (s == "mane")
            {
                for (int y = 1; y <= 12; y++)
                {
                    var (l, _) = HeadSpan(Math.Clamp(y, 2, 11));
                    int w = y < 3 ? 1 : 2;
                    for (int k = 1; k <= w; k++)
                        Sym(l - k, y, Hash(l - k, y, 4) < 0.5f ? '~' : '(', strand, Mul(hair, 0.9f));
                }
                for (int x = 6; x < 13; x++)
                    if (HeadTop(x) - 1 >= 0) Sym(x, HeadTop(x) - 1, Hash(x, 0, 5) < 0.5f ? '~' : '^', strand, Mul(hair, 0.95f));
            }
            else if (s == "topknot")
            {
                Row(11, 0, "·()·", strand);
                Row(11, 0, "    ", strand, hair);
                Put(12, 0, '(', strand); Put(13, 0, ')', strand);
            }
        }
    }

    /// <summary>The hair over the top of the head, from its hairline.</summary>
    private void DwarfHairCap(uint hair, uint strand, uint skin)
    {
        var f = _f;
        string s = f.Hair.Id;
        Func<float, float, bool> cap = f.Female
            ? s switch
            {
                "crop" => (dx, y) => y < 4.3f || dx > 3.3f && y < 6.6f,
                _ => (dx, y) => y < 3.9f || dx > 3.4f && y < 6.2f,
            }
            : s switch
            {
                "bald" => (_, _) => false,
                "receding" => (dx, y) => dx > 3.0f && y < 6.4f && y > 2.6f,
                "crop" or "topknot" => (dx, y) => y < 3.6f || dx > 3.5f && y < 5.4f,
                "long" => (dx, y) => y < 3.7f || dx > 3.4f && y < 6.4f,
                _ => (dx, y) => y < 3.9f + (Hash((int)(dx * 3), 0, 6) < 0.5f ? 0.6f : 0) || dx > 3.2f && y < 7.6f, // shaggy, mane
            };
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                if (!Head(x, y)) continue;
                float dx = Dx(x), yc = y + 0.5f;
                if (!cap(dx, yc)) continue;
                bool left = x < Cx;
                char g = y <= 2 ? (Hash(x, y, 7) < 0.5f ? '~' : '"') : dx > 3.0f ? (left ? '(' : ')') : left ? '/' : '\\';
                if (f.Female && s == "crown" && y == 3) g = (x & 1) == 0 ? 'X' : 'x';
                if (f.Female && dx < 0.3f && y <= 3 && s is "braids" or "long" or "side") g = '|'; // the parting
                uint bg = Mul(hair, 1.06f - 0.05f * y + (left ? 0.04f : -0.04f));
                Put(x, y, g, f.Female && s == "crown" && y == 3 ? Lerp(hair, 0xffffff, 0.35f) : strand, bg, take: true);
            }
        if (!f.Female && s is "bald" or "receding")
        {
            Put(10, HeadTop(10), '`', Lerp(skin, 0xffffff, 0.6f));
            Put(9, HeadTop(9) + 1, '\'', Lerp(skin, 0xffffff, 0.4f));
        }
    }

    private void DwarfBrows(uint hair, uint strand, uint skin)
    {
        const int y = 5;
        uint ink = Lum(hair) > 0.75f ? Mul(hair, 0.7f) : hair;
        switch (_f.Brows.Id)
        {
            case "bushy":
                for (int x = 7; x <= 10; x++) Sym(x, y, x == 7 ? '/' : '~', strand, hair, true);
                break;
            case "thin":
                for (int x = 8; x <= 10; x++) Sym(x, y, '-', ink, 0, true);
                break;
            case "arched":
                Sym(7, y, '/', ink, 0, true); Sym(8, y, '~', ink, 0, true); Sym(9, y, '~', ink, 0, true); Sym(10, y, '\\', ink, 0, true);
                break;
            case "knit":
                Sym(7, y, '-', ink, 0, true); Sym(8, y, '=', ink, 0, true); Sym(9, y, '\\', ink, 0, true); Sym(10, y, '\\', ink, 0, true);
                break;
            default: // one great brow
                for (int x = 7; x <= 12; x++) Sym(x, y, x == 7 ? '/' : '~', strand, hair, true);
                break;
        }
    }

    private void DwarfEyes(uint skin)
    {
        var f = _f;
        const int y = 6;
        uint iris = f.EyeColour.Rgb, white = 0xf2ece0, pupil = 0x141010;
        switch (f.Eyes.Id)
        {
            case "deep":
                Sym(8, y, ' ', 0, Mul(skin, 0.68f), true);
                Sym(9, y, '.', pupil, Mul(iris, 0.85f), true);
                break;
            case "wide":
                Sym(8, y, ' ', 0, white, true);
                Sym(9, y, 'o', pupil, iris, true);
                Sym(10, y, ' ', 0, white, true);
                break;
            case "narrow":
                Sym(8, y, '-', Mul(skin, 0.4f), 0, true);
                Sym(9, y, '=', iris, Mul(skin, 0.8f), true);
                break;
            case "heavy":
                Sym(8, y, '_', Mul(skin, 0.45f), white, true);
                Sym(9, y, '~', Mul(skin, 0.45f), iris, true);
                break;
            default:
                Sym(8, y, ' ', 0, white, true);
                Sym(9, y, 'o', pupil, iris, true);
                break;
        }
    }

    private void DwarfNose(uint skin)
    {
        uint ink = Ink(skin, 0.5f), bulb = Mul(skin, 1.06f);
        switch (_f.Nose.Id)
        {
            case "bulbous": Row(10, 7, "··||··", ink); Row(11, 8, "(__)", ink, bulb); break;
            case "hooked": Row(10, 7, "··/\\··", ink); Row(10, 8, "·/__\\·", ink); break;
            case "broad": Row(10, 7, "··||··", ink); Row(10, 8, "(____)", ink, bulb); break;
            case "button": Row(11, 8, "·oo·", ink, bulb); break;
            case "long": Row(12, 7, "||", ink); Row(12, 8, "||", ink); Row(11, 9, "(__)", ink, bulb); break;
            default: Row(11, 7, "·\\\\·", ink); Row(11, 8, "(__/", ink, bulb); break; // crooked
        }
    }

    private void DwarfBeard(uint hair, uint strand, uint skin)
    {
        var f = _f;
        if (f.Bearded)
        {
            float chin = _hcy + _hb; // the head's bottom
            Func<float, float, bool> inBeard = f.Beard.Id switch
            {
                "full" => (dx, y) => Jaw(dx, y, 9) || y >= chin - 0.6f && y <= chin + 2.2f && dx <= 3.4f - (y - chin) * 0.9f,
                "long" => (dx, y) => Jaw(dx, y, 9) || y >= chin - 0.6f && dx <= 3.2f - MathF.Max(0, y - chin) * 0.55f,
                "forked" => (dx, y) => Jaw(dx, y, 9) || y >= chin - 0.6f && y < chin + 3.6f && dx <= 3.2f - MathF.Max(0, y - chin) * 0.3f && dx >= (y - chin - 0.5f) * 0.45f,
                "braids" => (dx, y) => Jaw(dx, y, 9.5f) || y >= chin - 0.6f && y <= chin + 0.8f && dx <= 3.0f,
                "braid" => (dx, y) => Jaw(dx, y, 9.5f) || y >= chin - 0.6f && y <= chin + 0.8f && dx <= 2.8f,
                "bushy" => (dx, y) => Jaw(dx, y, 8.5f) || y >= 8 && y <= chin + 1.6f && dx <= 5.6f - MathF.Max(0, y - chin + 1.6f) * 1.2f,
                "spade" => (dx, y) => Jaw(dx, y, 9) || y >= chin - 0.6f && y <= chin + 2.0f && dx <= 3.3f,
                "chops" => (dx, y) => InHead(dx, y) && y >= 6 && y <= chin - 1.6f && dx >= 2.9f,
                "goatee" => (dx, y) => y >= chin - 2.0f && y <= chin + 1.0f && dx <= 1.35f - MathF.Max(0, y - chin) * 0.4f,
                _ => (dx, y) => InHead(dx, y) && y >= 10 && (dx > 1.7f || y >= 11), // short
            };
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float dx = Dx(x), yc = y + 0.5f;
                    if (!inBeard(dx, yc)) continue;
                    bool left = x < Cx;
                    char g = dx < 0.35f ? '|' : Hash(x, y, 8) < 0.2f ? (left ? '(' : ')') : left ? '\\' : '/';
                    if (y >= chin + 1.2f && f.Beard.Id is "long" or "forked" && !inBeard(dx, yc + 1)) g = 'v';
                    Put(x, y, g, strand, Mul(hair, 1.02f - 0.03f * (y - 9) + (left ? 0.03f : -0.03f)), true);
                }
            // Braids hang from the chin, ringed in gold at their ends.
            if (f.Beard.Id is "braids" or "braid")
            {
                int top = (int)(chin + 0.8f), end = Math.Min(H - 1, top + 3);
                int[] cols = f.Beard.Id == "braids" ? [10, 11] : [12];
                for (int y = top; y <= end; y++)
                    foreach (int x in cols)
                    {
                        bool ring = y == end;
                        char g = ring ? 'o' : ((y + x) & 1) == 0 ? '\\' : '/';
                        uint fg = ring ? 0xf0c860 : strand, bg = ring ? Mul(hair, 0.8f) : hair;
                        if (f.Beard.Id == "braid") { Put(12, y, g, fg, bg, true); Put(13, y, ring ? 'o' : MirrorGlyph(g), fg, bg, true); }
                        else Sym(x, y, g, fg, bg, true);
                    }
            }
        }
        // The moustache, over the upper lip.
        const int m = 9;
        switch (f.Moustache.Id)
        {
            case "walrus":
                for (int x = 9; x <= 12; x++) Sym(x, m, Hash(x, m, 9) < 0.5f ? '"' : '\\', strand, hair, true);
                Sym(9, m + 1, '\\', strand, hair, true);
                break;
            case "handlebar":
                for (int x = 9; x <= 12; x++) Sym(x, m, '~', strand, hair, true);
                Sym(8, m, '(', hair, 0, true);
                Sym(8, m - 1, '\'', hair, 0, true);
                break;
            case "thin":
                for (int x = 10; x <= 12; x++) Sym(x, m, '-', Lum(hair) > 0.7f ? Mul(hair, 0.7f) : hair, 0, true);
                break;
            case "droop":
                for (int x = 10; x <= 12; x++) Sym(x, m, '~', strand, hair, true);
                Sym(10, m + 1, '|', strand, hair, true);
                Sym(10, m + 2, '|', strand, hair, true);
                break;
        }
    }

    /// <summary>Inside the head, below the cheekbones (the jaw a beard grows on), clear of the mouth's middle.</summary>
    private bool Jaw(float dx, float y, float from) => InHead(dx, y) && y >= from && (dx > 1.6f || y >= 11.2f);

    private bool InHead(float dx, float y)
    {
        int x = (int)MathF.Floor(Cx + dx / Aspect - 0.5f + 0.01f), yy = (int)MathF.Floor(y);
        return Head(x, yy);
    }

    private void DwarfMouth(uint skin)
    {
        var f = _f;
        const int y = 10;
        uint lips = Lerp(Ink(skin, 0.45f), 0x8a2a2a, 0.35f), teeth = 0xf0ead8;
        uint under = f.Bearded ? Mul(f.HairColour.Rgb, 0.55f) : 0;
        switch (f.Mouth.Id)
        {
            case "smile": Row(10, y, "·\\__/·", lips, under); break;
            case "frown": Row(10, y, "·/--\\·", lips, under); break;
            case "grin": Row(10, y, "·\\", lips, under); Row(12, y, "==", Mul(teeth, 0.6f), teeth); Row(14, y, "/·", lips, under); break;
            case "gap": Row(10, y, "·\\", lips, under); Put(12, y, '=', Mul(teeth, 0.6f), teeth); Put(13, y, ' ', 0, 0x301818); Row(14, y, "/·", lips, under); break;
            default: Row(10, y, "··--··", lips, under); break;
        }
    }

    private void DwarfMarks(uint skin)
    {
        var f = _f;
        switch (f.Mark.Id)
        {
            case "freckles":
                for (int y = 7; y <= 8; y++)
                    for (int x = 7; x <= 12; x++)
                        if (Hash(x, y, 10) < 0.45f) Sym(x, y, '.', Mul(skin, 0.62f));
                break;
            case "scar-eye":
                for (int y = 4; y <= 8; y++) Put(7 + (y - 4) / 2 + (y - 4) % 2, y, '\\', 0xd88880);
                break;
            case "scar-cheek":
                Put(17, 8, '/', 0xd88880); Put(16, 9, '/', 0xd88880);
                break;
            case "rosy":
                Sym(7, 8, ' ', 0, Lerp(skin, 0xe06070, 0.3f)); Sym(8, 8, ' ', 0, Lerp(skin, 0xe06070, 0.3f));
                break;
            case "mole":
                Put(16, 8, '.', 0x3a2418);
                break;
            case "soot":
                Put(15, 7, ',', 0x404040, Mul(skin, 0.72f)); Put(16, 8, ' ', 0, Mul(skin, 0.7f)); Put(8, 4, ' ', 0, Mul(skin, 0.75f));
                break;
        }
    }

    // ---- Aliens -------------------------------------------------------------------------------------------------

    private void DrawAlien(uint clothes)
    {
        var f = _f;
        uint skin = f.Skin.Rgb, glow = f.HairColour.Rgb, eye = f.EyeColour.Rgb;
        // Shoulders: a flight suit, its collar ring in the under-suit's dark; a slender neck.
        DrawShoulders(15, 3.0f, clothes, skin, 12, 0.8f);
        Row(11, 15, "    ", 0, 0x323a48);
        var (a, b, cy, taper) = f.Head.Id switch
        {
            "tall" => (4.3f, 6.0f, 7.6f, 0.62f),
            "bulb" => (5.2f, 5.6f, 7.3f, 0.7f),
            "heart" => (5.0f, 5.6f, 7.4f, 0.8f),
            _ => (4.8f, 5.6f, 7.4f, 0.6f), // dome, lobed
        };
        Func<int, int, bool>? notch = f.Head.Id == "lobed" ? (x, y) => Dx(x) < 0.4f && y < cy - b + 1.2f : null;
        // Filaments trail behind the head.
        Layout(cy, b, a, taper, 0);
        if (f.Hair.Id == "filaments")
            for (int y = 4; y <= 13; y++)
            {
                var (l, _) = HeadSpan(Math.Min(y, 9));
                Sym(l - 1, y, y % 3 == 0 ? '(' : '|', Lerp(skin, glow, 0.45f));
            }
        if (f.Ears.Id == "fins")
            for (int y = 6; y <= 8; y++)
            {
                var (l, _) = HeadSpan(y);
                Sym(l - 1, y, y == 7 ? '<' : y == 6 ? '\\' : '/', Ink(skin, 0.55f), Mul(skin, 0.86f));
            }
        DrawHead(cy, b, a, taper, 0, skin, notch);
        int top = HeadTop(12);
        // Markings.
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                if (!Head(x, y) || Cells[y * W + x].G != ' ') continue;
                float h = Hash(x, y, 11);
                switch (f.Mark.Id)
                {
                    case "spots" when y < 6 && h < 0.16f: Put(x, y, h < 0.08f ? 'o' : '.', Mul(skin, 0.72f)); break;
                    case "freckles" when y >= 7 && y <= 9 && h < 0.35f: Put(x, y, '.', Lerp(skin, 0xffffff, 0.4f)); break;
                    case "mottled" when h < 0.3f: Put(x, y, ' ', 0, Mul(skin, 0.9f)); break;
                    case "veins" when y < 5 && h < 0.14f: Put(x, y, '~', Lerp(skin, 0x405090, 0.35f)); break;
                }
            }
        if (f.Mark.Id == "stripes")
            for (int x = 6; x <= 8; x++) Sym(x, 9, '=', Mul(skin, 0.68f));
        if (f.Ears.Id == "holes") { var (l, _) = HeadSpan(8); Sym(l + 1, 8, '.', Mul(skin, 0.4f)); }
        // The crown: a crest ridge, bumps, a frill.
        if (f.Extra.Id == "crest")
            for (int y = top; y <= 4; y++) { Put(12, y, '^', Mul(skin, 0.55f), Mul(skin, 0.82f)); Put(13, y, '^', Mul(skin, 0.55f), Mul(skin, 0.86f)); }
        if (f.Extra.Id == "bumps")
            foreach (int x in new[] { 9, 11 })
                Sym(x, HeadTop(x) + 1, 'o', Mul(skin, 0.68f), Mul(skin, 1.08f));
        if (f.Hair.Id == "frill")
            for (int y = Math.Max(0, top - 1); y <= 4; y++) { Put(12, y, y < top ? '/' : '^', glow, Mul(glow, 0.45f)); Put(13, y, y < top ? '\\' : '^', glow, Mul(glow, 0.4f)); }
        // Brow ridge, eyes, nose, mouth.
        if (f.Brows.Id == "ridge") for (int x = 6; x <= 10; x++) Sym(x, 5, '_', Mul(skin, 0.55f));
        void Eye(int x, int y, bool glint = false) => Sym(x, y, glint ? '\'' : ' ', Lerp(eye, 0xffffff, 0.8f), eye, true);
        switch (f.Eyes.Id)
        {
            case "huge":
                for (int x = 6; x <= 8; x++) Eye(x, 5);
                for (int x = 5; x <= 10; x++) Eye(x, 6, x == 6);
                for (int x = 6; x <= 10; x++) Eye(x, 7);
                for (int x = 8; x <= 10; x++) Eye(x, 8);
                break;
            case "round":
                for (int x = 7; x <= 9; x++) { Eye(x, 6, x == 7); Eye(x, 7); }
                Sym(8, 7, Lum(eye) < 0.2f ? ' ' : 'o', 0x101010, eye, true);
                break;
            case "slit":
                for (int x = 6; x <= 10; x++) Sym(x, 7, '=', Mul(eye, 0.4f) | (Lum(eye) < 0.15f ? 0x303846u : 0), eye, true);
                break;
            case "small":
                Eye(8, 7, true); Eye(9, 7);
                break;
            default: // almond, three
                for (int x = 6; x <= 9; x++) Eye(x, 6, x == 7);
                for (int x = 7; x <= 10; x++) Eye(x, 7);
                break;
        }
        if (f.Eyes.Id == "three") { Put(12, 4, '\'', Lerp(eye, 0xffffff, 0.8f), eye, true); Put(13, 4, ' ', 0, eye, true); }
        uint ink = Ink(skin, 0.45f);
        switch (f.Nose.Id) { case "slits": Row(12, 9, "..", ink); break; case "bump": Row(12, 9, "/\\", ink); break; }
        switch (f.Mouth.Id)
        {
            case "line": Row(11, 11, "·--·", ink); break;
            case "small": Row(12, 11, "()", ink, Mul(skin, 0.7f)); break;
            case "smile": Row(11, 11, "\\__/", ink); break;
        }
        // The crest stone, and antennae with glowing bulbs.
        if (f.Extra2.Id == "gem" && f.Eyes.Id != "three" && f.Extra.Id != "crest") { Put(12, 4, '(', 0xffffff, glow, true); Put(13, 4, ')', 0xffffff, glow, true); }
        if (f.Extra.Id == "antennae")
        {
            int t = HeadTop(10);
            Sym(10, t - 1, '\\', Mul(skin, 0.7f));
            Sym(9, t - 2, 'O', 0xffffff, glow);
        }
        else if (f.Extra.Id == "antenna")
        {
            int t = HeadTop(13);
            Put(13, t - 1, '/', Mul(skin, 0.7f));
            Put(14, t - 2, 'O', 0xffffff, glow);
        }
    }

    // ---- Kaijin: axolotl-folk ------------------------------------------------------------------------------------

    private void DrawKaijin(uint clothes)
    {
        var f = _f;
        uint skin = f.Skin.Rgb, gill = f.Extra2.Rgb, eye = f.EyeColour.Rgb;
        // Shoulders: a robe with a lacquered high collar; no neck to speak of.
        DrawShoulders(13, 3.0f, clothes, skin, 13, 0);
        uint lacquer = 0xb8322a;
        Sym(11, 13, '\\', Mul(lacquer, 0.6f), lacquer);
        Sym(12, 14, '\\', Mul(lacquer, 0.6f), lacquer);
        Sym(10, 13, ' ', 0, lacquer);
        var (a, b, cy, taper) = f.Head.Id switch
        {
            "round" => (4.3f, 4.5f, 8.7f, 0.15f),
            "flat" => (5.0f, 3.8f, 9.0f, 0.1f),
            "snout" => (4.5f, 4.3f, 8.8f, 0.3f),
            _ => (4.7f, 4.2f, 8.9f, 0.12f), // broad
        };
        Layout(cy, b, a, taper, 0);
        KaijinGills(gill, f.Hair.Id);
        DrawHead(cy, b, a, taper, 0, skin);
        // Markings.
        uint dark = Lum(skin) < 0.3f ? Lerp(skin, 0xffffff, 0.35f) : Mul(skin, 0.6f);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                if (!Head(x, y) || Cells[y * W + x].G != ' ') continue;
                float h = Hash(x, y, 12);
                switch (f.Mark.Id)
                {
                    case "speckled" when h < 0.2f: Put(x, y, '.', dark); break;
                    case "spots" when h < 0.12f: Put(x, y, ' ', 0, dark); break;
                    case "mosaic" when x + y * 0.8f + h * 2 > 20: Put(x, y, ' ', 0, Lerp(skin, Lum(skin) < 0.5f ? 0xe8d0c0u : 0x3a3040u, 0.5f)); break;
                    case "chin" when y >= cy + 2.2f: Put(x, y, ' ', 0, Lerp(skin, 0xffffff, 0.35f)); break;
                    case "flecks" when h < 0.1f: Put(x, y, '*', 0xf2c84a); break;
                }
            }
        // Eyes wide on the head; two nostrils; the wide smile.
        int ey = (int)(cy - b * 0.4f);
        uint glint = Lum(eye) < 0.4f ? 0xffffffu : 0x101010u;
        char look = Lum(eye) < 0.4f ? '\'' : 'o';
        switch (f.Eyes.Id)
        {
            case "big": Sym(7, ey, look, glint, eye, true); Sym(8, ey, ' ', 0, Mul(eye, 0.9f), true); break;
            case "sleepy": Sym(7, ey, '=', Ink(skin, 0.45f), eye, true); break;
            case "bright": Sym(7, ey, '*', 0xffffff, Lerp(eye, 0xffffff, 0.15f), true); break;
            default: Sym(7, ey, look, glint, eye, true); break;
        }
        uint ink = Ink(skin, 0.42f);
        Sym(11, ey + 1, '.', ink);
        int my = ey + 3;
        switch (f.Mouth.Id)
        {
            case "grin": Sym(6, my - 1, '\\', ink); Sym(7, my, '\\', ink); for (int x = 8; x <= 12; x++) Sym(x, my, '_', ink); break;
            case "small": Sym(10, my, '\\', ink); for (int x = 11; x <= 12; x++) Sym(x, my, '_', ink); break;
            case "open": Sym(10, my, '\\', ink); Sym(11, my, '_', ink); Row(12, my, "  ", 0, 0x401820); break;
            case "flat": for (int x = 8; x <= 12; x++) Sym(x, my, '-', ink); break;
            default: Sym(7, my, '\\', ink); for (int x = 8; x <= 12; x++) Sym(x, my, '_', ink); break; // smile
        }
        // What it wears on its head.
        int top = HeadTop(12);
        switch (f.Hair.Id)
        {
            case "pearl": Put(12, top + 1, '(', 0x9fb8c8, 0xf4eee0); Put(13, top + 1, ')', 0x9fb8c8, 0xf4eee0); break;
            case "circlet":
                for (int x = 8; x <= 12; x++) Sym(x, HeadTop(x), '=', 0x58c890);
                Put(12, top, 'o', 0x204030, 0x58c890); Put(13, top, 'o', 0x204030, 0x58c890);
                break;
        }
    }

    /// <summary>Three fronds of gills each side of the head, rooted at its upper edge and fanning up and out.</summary>
    private void KaijinGills(uint gill, string adornment)
    {
        var f = _f;
        // Each frond: its root row, its angle (degrees from straight out, upward positive) and its length (rows).
        (float Row, float Angle, float Len)[] fronds = f.Extra.Id switch
        {
            "short" => [(5.5f, 45, 1.6f), (6.8f, 18, 1.8f), (8.1f, -6, 1.6f)],
            "fanned" => [(5.2f, 62, 3.6f), (6.7f, 26, 4.0f), (8.2f, -12, 3.6f)],
            "swept" => [(5.6f, 32, 4.0f), (6.9f, 16, 4.2f), (8.2f, 2, 3.6f)],
            "curled" => [(5.5f, 46, 2.6f), (6.8f, 20, 2.8f), (8.1f, -4, 2.6f)],
            "drooping" => [(5.8f, 18, 3.0f), (7.0f, -8, 3.2f), (8.3f, -30, 2.8f)],
            "frilly" => [(5.5f, 48, 3.0f), (6.8f, 20, 3.2f), (8.1f, -6, 3.0f)],
            _ => [(5.4f, 48, 3.4f), (6.7f, 20, 3.6f), (8.0f, -6, 3.2f)], // feathery
        };
        uint stalk = Mul(gill, 0.62f), bright = Lerp(gill, 0xffffff, 0.25f);
        int n = 0;
        float lift = _hcy - _hb - 4.1f; // the rows below are for a head whose top is at 4.1
        foreach (var (row0, angle, len) in fronds)
        {
            float row = row0 + lift;
            var (l, _) = HeadSpan((int)row);
            if (l < 0) l = 3;
            float rx = l + 1.2f, ry = row + 0.5f;
            float c = MathF.Cos(angle * MathF.PI / 180), s = MathF.Sin(angle * MathF.PI / 180);
            char g = angle > 62 ? '|' : angle > 20 ? '\\' : angle > -15 ? '-' : '/';
            int lastX = -1, lastY = -1;
            bool ringed = false;
            for (float t = 0; t <= len; t += 0.35f)
            {
                int x = (int)MathF.Floor(rx - c * t / Aspect), y = (int)MathF.Floor(ry - s * t);
                if (!In(x, y) || x == lastX && y == lastY) continue;
                lastX = x; lastY = y;
                bool tip = t + 0.35f > len;
                char cg = tip && f.Extra.Id == "curled" ? '@' : g;
                Sym(x, y, cg, tip ? bright : stalk, tip ? bright : gill);
                // Feathery barbs either side of the stalk.
                if (f.Extra.Id is "feathery" or "fanned" or "frilly" && t > 0.6f && Hash(x, y, 13 + n) < (f.Extra.Id == "frilly" ? 0.9f : 0.6f))
                {
                    int bx = x + (s > 0.5f ? -1 : 0), by = y + (s > 0.5f ? 0 : -1);
                    if (In(bx, by) && BgAt(bx, by) == 0) Sym(bx, by, s > 0.5f ? '\'' : ',', gill, f.Extra.Id == "frilly" ? Mul(gill, 0.85f) : 0);
                }
                if (tip && adornment == "beads" && n == 2) Sym(x, y + 1, 'o', 0xff7f60);
                if (!ringed && adornment == "rings" && n == 1 && !Head(x, y)) { Sym(x, y, 'o', 0xf0c040, gill); ringed = true; } // a ring on the first stretch clear of the head
            }
            n++;
        }
    }
}
