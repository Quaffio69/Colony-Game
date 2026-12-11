using System;
using System.Collections.Generic;
using Colony.Core.Items;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Item portraits in ASCII: an 8x4 cell picture of each item's 3D model (by its pile model, a few items by id), lit from
/// the top left (tops light, fronts in the item's colour, right sides and bases dark), and a few ASCII particles where the
/// item calls for them: steam off bread, sparkles on gems and the arcane, a flame in a lamp, bubbles in a flask, a sheen
/// across metal, a gear ticking round, notes off an instrument, planets round an orrery. Blocks (█▀▄▌▐■) and shades
/// (░▒▓) are drawn as rects, CP437 symbols from the Glyph bitmaps, plain ASCII from the font, so every UI font draws it
/// the same. Used by the workshop output cards (Inspect) and the production tree.
/// </summary>
public static class ItemArt
{
    public const int Cols = 8, Rows = 4;
    /// <summary>The art with room round it for particles: a column each side, a row above.</summary>
    public const int CanvasCols = 10, CanvasRows = 5;

    [Flags]
    public enum Fx
    {
        None = 0, Steam = 1, Smoke = 2, Sparkle = 4, Flame = 8, Glow = 16, Bubbles = 32, Sheen = 64, Spin = 128, Notes = 256,
        Orbit = 512, Dust = 1024,
    }

    /// <summary>Rows of characters, a shade code per character (see <see cref="Shade"/>), an optional second frame (gears
    /// turning) and where particles start (art cells).</summary>
    private sealed record Art(string[] Chars, string[] Shades, Fx Fx = Fx.None, float Ax = 3.5f, float Ay = 0f, string[]? Frame2 = null);

    private static Art A(string[] chars, string[] shades, Fx fx = Fx.None, float ax = 3.5f, float ay = 0f, string[]? frame2 = null) =>
        new(Pad(chars), Pad(shades), fx, ax, ay, frame2 is null ? null : Pad(frame2));

    private static string[] Pad(string[] rows)
    {
        var o = new string[Rows];
        for (int i = 0; i < Rows; i++) o[i] = (i < rows.Length ? rows[i] : "").PadRight(Cols)[..Cols];
        return o;
    }

    // Shade codes: 1 dark, 2 the item's colour, 3 lit, 4 bright; fixed materials: w/W wood, m/M metal, g/G gold,
    // r/R/q rock, b/B/n burlap, p paper, k ink, f flame (flickers).
    private static readonly Dictionary<string, Art> Models = new()
    {
        ["heap"] = A(["   ▄▄   ", " ▄████▄ ", "▐██████▌", " ▀▀▀▀▀▀ "],
                     ["   33   ", " 332221 ", "32222211", " 111111 "]),
        ["lumps"] = A(["  ▄▄    ", " ████ ▄▄", "▄▄██▌███", "▀▀▀▀▀▀▀▀"],
                      ["  33    ", " 3221 33", "33221221", "11111111"]),
        ["ore"] = A(["   ▄▄▄  ", " ▄█•██▄ ", "▐██▀█•█▌", " ▀▀▀▀▀▀ "],
                    ["   RRR  ", " RR4rrq ", "RrrRr4rq", " qqqqqq "], Fx.Sheen),
        ["crystals"] = A(["   ▲    ", "  ▐█▌ ▲ ", " ▄██▌▐█▌", "▀▀▀▀▀▀▀▀"],
                         ["   4    ", "  342 4 ", " 3321321", "qqqqqqqq"], Fx.Sheen),
        ["sacks"] = A(["   ▄▄   ", "  ▄██▄  ", " ██████ ", " ▀▀▀▀▀▀ "],
                      ["   33   ", "  BBbn  ", " BBbbbn ", " nnnnnn "]),
        ["basket"] = A(["  ••••  ", " ▄▄▄▄▄▄ ", " ▐≈≈≈≈▌ ", "  ▀▀▀▀  "],
                       ["  3424  ", " WWWWWW ", " WwwwwW ", "  wwww  "]),
        ["sheaves"] = A([" ▄ ▄ ▄  ", " █▄█▄█  ", "  ▐≡▌   ", " ▐▌ ▐▌  "],
                        [" 4 4 4  ", " 33333  ", "  2w1   ", " 21 21  "], ax: 3f),
        ["bundle"] = A(["     ▄▄█", "   ▄██▀ ", " ▄█≡▀   ", "▀▀▀     "],
                       ["     334", "   3321 ", " 32w1   ", "111     "], ax: 7f),
        ["logs"] = A(["  ▄▄▄▄▄ ", " (@)███▌", "(@)(@)█▌", " ▀▀▀▀▀▀ "],
                     ["  33333 ", " WwW221 ", "WwWWwW21", " 111111 "]),
        ["planks"] = A(["   ▄▄▄▄▄", " ▄▄█████", "████████", "▀▀▀▀▀▀▀ "],
                       ["   44444", " 3333333", "22222221", "1111111 "]),
        ["blocks"] = A(["   ▄▄▄  ", "  ▐███▌ ", "▐██▌███▌", "▀▀▀▀▀▀▀▀"],
                       ["   333  ", "  32221 ", "32213221", "11111111"]),
        ["coils"] = A(["  ▄▄▄▄  ", " █▀▄▄▀█ ", " █▄▀▀▄█ ", "  ▀▀▀▀  "],
                      ["  3333  ", " 321232 ", " 213321 ", "  1111  "]),
        ["panes"] = A([" ▄▄▄▄   ", "▐░░░▌▄▄ ", "▐░░░▐░░▌", "▀▀▀▀▀▀▀▀"],
                      [" 4444   ", "4333444 ", "43334332", "11111111"], Fx.Sheen),
        ["paper"] = A([" ▄▄▄▄▄▄ ", "▐██████▌", "▐██████▌", " ▀▀▀▀▀▀▀"],
                      [" 444444 ", "34444441", "33333331", " 1111111"], Fx.Sheen),
        ["jars"] = A(["   ▄▄   ", "  ▐██▌  ", " ▐████▌ ", "  ▀▀▀▀  "],
                     ["   ww   ", "  3442  ", " 334221 ", "  1111  "]),
        ["spools"] = A([" ▄▄▄    ", " ≈≈≈ ▄▄▄", " ≈≈≈ ≈≈≈", " ▀▀▀ ▀▀▀"],
                       [" WWW    ", " 343 WWW", " 232 343", " www 232"]),
        ["bolts"] = A(["  ▄▄▄▄▄ ", " (@)███▌", " ▄████▀ ", "▀▀▀▀▀   "],
                      ["  33333 ", " 3133221", " 332221 ", "11111   "]),
        ["folded"] = A([" ▄▄  ▄▄ ", "▐██▄▄██▌", "  ████  ", "  ▀▀▀▀  "],
                       [" 33  33 ", "32233221", "  2221  ", "  1111  "]),
        ["loaves"] = A(["        ", "  ▄▄▄▄▄ ", " ▐█'█'█▌", " ▀▀▀▀▀▀ "],
                       ["        ", "  44333 ", " 33k3k21", " 111111 "], Fx.Steam, 4f, 1f),
        ["barrels"] = A(["  ▄▄▄▄  ", " ▐████▌ ", " ▐████▌ ", "  ▀▀▀▀  "],
                        ["  3333  ", " mMMmmm ", " wWWww1 ", "  mmmm  "]),
        ["ingots"] = A(["  ▄▄▄▄  ", " ▐████▌ ", "▄▄▄▄▄▄▄▄", "███▌▐███"],
                       ["  4444  ", " 322221 ", "44443444", "22213221"], Fx.Sheen),
        ["plates"] = A(["   ▄▄▄▄▄", " ▄█████▀", "▐█████▀ ", " ▀▀▀▀▀  "],
                       ["   44444", " 3333331", "2222221 ", " 11111  "], Fx.Sheen),
        ["crates"] = A([" ▄▄▄▄▄▄ ", "▐█×██×█▌", "▐█×██×█▌", " ▀▀▀▀▀▀ "],
                       [" WWWWWW ", "Ww2ww2w1", "Ww2ww2w1", " 111111 "]),
        ["gears"] = A([" ▄ ▄▄ ▄ ", "▐█▀  ▀█▌", "▐█▄  ▄█▌", " ▀ ▀▀ ▀ "],
                      [" 3 33 3 ", "3221 221", "3221 221", " 1 11 1 "], Fx.Spin,
                      frame2: ["  ▄▄▄▄  ", "▄█▀  ▀█▄", "▀█▄  ▄█▀", "  ▀▀▀▀  "]),
        ["springs"] = A(["  ▄▀▀▄  ", "  ▄▀▀▄  ", "  ▄▀▀▄  ", "  ▀▀▀▀  "],
                        ["  3443  ", "  2332  ", "  1221  ", "  1111  "], Fx.Sheen),
        ["lenses"] = A(["  ▄▄▄▄  ", " ▐░░░░▌ ", " ▐░░░░▌ ", "  ▀▀▀▀  "],
                       ["  MMMM  ", " M4433m ", " M3322m ", "  mmmm  "], Fx.Sheen),
        ["chairs"] = A(["  ▐▌    ", "  ▐▌    ", "  ▐████▌", "  ▐▌  ▐▌"],
                       ["  32    ", "  32    ", "  333321", "  21  21"]),
        ["bed"] = A(["▐▌      ", "▐▌▄▄▄▄▄ ", "▐██████▌", "▐▌    ▐▌"],
                    ["wW      ", "wWpp333 ", "wW222221", "w1    w1"]),
        ["tableware"] = A(["     ▄▄▄", "     ▐█▌", " ▄▄▄▄ █ ", "▀▀▀▀▀▀▀▀"],
                          ["     444", "     321", " 3333 2 ", "11111111"], Fx.Sheen),
        ["pots"] = A(["   ▄▄   ", "  ▐██▌  ", " ▐████▌ ", "  ▀██▀  "],
                     ["   33   ", "  3221  ", " 334221 ", "  1111  "]),
        ["lamp"] = A(["   ▄▄   ", "  ▐██▌  ", "  ▐██▌  ", "  ▀▀▀▀  "],
                     ["   mm   ", "  2ff1  ", "  2ff1  ", "  1111  "], Fx.Flame | Fx.Glow, 3.5f, 1f),
        ["rug"] = A(["        ", "   ▄▄▄▄▄", " ▄≈♦≈♦≈▀", "▀▀▀▀▀▀  "],
                    ["        ", "   33333", " 3242421", "111111  "]),
        ["books"] = A(["   ▄▄▄▄ ", "  ▐████▌", " ▄▄▄▄▄▄▄", "▐██████▌"],
                      ["   3333 ", "  2ppp1 ", " 3333333", "2pppppp1"]),
        ["bottles"] = A(["   ▄▄   ", "   ▐▌   ", "  ▄██▄  ", " ▀████▀ "],
                        ["   ww   ", "   44   ", "  3432  ", " 133221 "], Fx.Bubbles, 3.5f, 2f),
        ["orb"] = A(["  ▄██▄  ", " ██████ ", " ▀████▀ ", "  ▄▀▀▄  "],
                    ["  3442  ", " 343221 ", " 122211 ", "  gggg  "], Fx.Glow | Fx.Sparkle, 3.5f, 1f),
        ["runes"] = A(["   ▄▄   ", "  ▐☼█▌  ", "  ▐██▌  ", " ▀▀▀▀▀▀ "],
                      ["   RR   ", "  R4rq  ", "  Rrrq  ", " qqqqqq "], Fx.Glow | Fx.Sparkle, 3f, 1f),
        ["instruments"] = A(["     ▄▀ ", "    ▄▀  ", " ▄██▀   ", " ▀██▀   "],
                            ["     wW ", "    wW  ", " 3321   ", " 1221   "], Fx.Notes, 6f, 0f),
        ["cells"] = A(["   ▄▄   ", "  ▐▀▀▌  ", "  ▐██▌  ", "  ▀▀▀▀  "],
                      ["   MM   ", "  m44m  ", "  m33m  ", "  mmmm  "], Fx.Glow | Fx.Sparkle, 3.5f, 1f),
        ["frames"] = A(["▄▄▄▄▄▄▄▄", "▐████☼█▌", "▐▲▄▲▄▄▄▌", "▀▀▀▀▀▀▀▀"],
                       ["gGGGGGGg", "g4444f4g", "g121222g", "gggggggg"]),
        ["statue"] = A(["   ▄▄   ", "  ▐██▌  ", "   ██   ", " ▄████▄ "],
                       ["   44   ", "  3321  ", "   21   ", " 333221 "]),
        ["orrery"] = A(["        ", "   ▄▄   ", "   ▀▀   ", "  ▄██▄  "],
                       ["        ", "   ff   ", "   ff   ", "  gGgg  "], Fx.Orbit | Fx.Glow, 3.5f, 1f),
        ["armor"] = A([" ▄▄  ▄▄ ", "▐██▄▄██▌", " ▐████▌ ", "  ▀▀▀▀  "],
                      [" 44  44 ", "34433221", " 32221  ", "  1111  "], Fx.Sheen),
        ["scaffold"] = A(["▄▄▄▄▄▄▄▄", "█  █  █ ", "█▄▄█▄▄█ ", "█  █  █ "],
                         ["WWWWWWWW", "w  w  w ", "wWWwWWw ", "w  w  w "]),
        ["writing_desk"] = A(["      ▄ ", "▄▄▄▄▄▄█▄", "▐██████▌", "▐▌    ▐▌"],
                             ["      p ", "33333p33", "w22222w1", "w1    w1"]),
    };

    // Items whose pile model is shared with unlike things get a picture of their own (views may decide by id).
    private static readonly Dictionary<string, Art> ById = new()
    {
        ["cut_gem"] = A([" ▄▄▄▄▄▄ ", "▐█▀██▀█▌", " ▀█▄▄█▀ ", "   ▀▀   "],
                        [" 344443 ", "34243221", " 132231 ", "   11   "], Fx.Sparkle, 3.5f, 1f),
        ["jewellery"] = A(["  ▄▀▀▄  ", " █    █ ", "  ▀▄▄▀  ", "   ♦♦   "],
                          ["  gGGg  ", " g    g ", "  gggg  ", "   43   "], Fx.Sparkle, 3.5f, 2f),
        ["regalia"] = A(["  ▲ ▲ ▲ ", "  █▄█▄█ ", "  ▐♦♦♦▌ ", "  ▀▀▀▀▀ "],
                        ["  G G G ", "  gGgGg ", "  g434g ", "  ggggg "], Fx.Sparkle, 4.5f, 1f),
        ["tools"] = A([" ▄▄▄  ▄ ", "  █  ▐█▌", "  █   █ ", "  ▀   ▀ "],
                      [" MMm  M ", "  w  MMm", "  w   w ", "  w   w "], Fx.Sheen),
        ["machine"] = A(["  ▄▄▄▄  ", "▐██████▌", "▐██████▌", " o▀▀▀▀o "],
                        ["  3333  ", "32222221", "mmmmmmmm", " k1111k "]),
        ["steam_engine"] = A(["     ▐▌ ", " ▄▄▄▄█▌ ", "▐████▀█▌", " o▀▀▀o▀ "],
                             ["     mm ", " 3333mm ", "32222m21", " k111k1 "], Fx.Steam, 5.5f, -0.2f),
        ["excavator_bucket"] = A([" ▄▄▄▄▄  ", "▐█████▌ ", " ▀▄▄▄▀  ", "  ▀ ▀ ▀ "],
                                 [" MMMMM  ", "M22221  ", " 1mmm1  ", "  m m m "], Fx.Sheen),
        ["canopy_bed"] = A(["▄▄▄▄▄▄▄▄", "▐▌▄▄▄▄▐▌", "▐██████▌", "▐▌    ▐▌"],
                           ["33333333", "wWpp33w1", "wW22222w", "w1    w1"]),
        ["straw_pallet"] = A(["        ", "        ", " ▄▄▄▄▄▄ ", "▐≈≈≈≈≈≈▌"],
                             ["        ", "        ", " 444444 ", "33333331"]),
        ["tapestry"] = A(["▄▄▄▄▄▄▄▄", "▐≈♦≈≈♦≈▌", "▐≈≈♦♦≈≈▌", " ▀ ▀ ▀ ▀"],
                         ["WWWWWWWW", "2343343 ", "23344331", " 1 1 1 1"]),
        ["stained_glass"] = A([" ▄▀▀▀▀▄ ", "▐♦░♦░♦░▌", "▐░♦░♦░♦▌", "▀▀▀▀▀▀▀▀"],
                              [" qqqqqq ", "q4f4342q", "q343f4fq", "qqqqqqqq"], Fx.Sparkle | Fx.Sheen, 3.5f, 1f),
        ["shield"] = A([" ▄▄▄▄▄▄ ", "▐██■███▌", " ▀████▀ ", "   ▀▀   "],
                       [" mMMMMm ", "m33M221", " 12221  ", "   11   "], Fx.Sheen),
        ["sword"] = A(["   ▐▌   ", "   ▐▌   ", " ▄▄██▄▄ ", "   ▐▌   "],
                      ["   M4   ", "   Mm   ", " gGggg1 ", "   ww   "], Fx.Sheen),
        ["spear"] = A(["   ▐▌   ", "  ▀▐▌▀  ", "   ▐▌   ", "   ▐▌   "],
                      ["   M4   ", "  m  m  ", "   wW   ", "   wW   "], Fx.Sheen),
        ["war_axe"] = A([" ▄▄▐▌   ", "▐██▐▌   ", " ▀▀▐▌   ", "   ▐▌   "],
                        [" MMwW   ", "M43wW   ", " mmwW   ", "   wW   "], Fx.Sheen),
        ["bow"] = A(["  ▄▀|   ", " ▐▌ |   ", " ▐▌ |   ", "  ▀▄|   "],
                    ["  wW p  ", " wW p   ", " wW p   ", "  wWp   "]),
        ["rushlights"] = A(["     ▄▄█", "   ▄██▀ ", " ▄█≡▀   ", "▀▀▀     "],
                           ["     33f", "   3321 ", " 32w1   ", "111     "], Fx.Flame, 7f, -0.2f),
        ["charcoal"] = A(["  ▄▄    ", " ████ ▄▄", "▄▄██▌███", "▀▀▀▀▀▀▀▀"],
                         ["  33    ", " 3221 33", "33221221", "11111111"], Fx.Smoke, 3f, 0f),
    };

    private static Art ArtOf(ItemDef d)
    {
        if (d.Id.StartsWith("cut_", StringComparison.Ordinal)) return ById["cut_gem"];
        if (d.Id.EndsWith("_shield", StringComparison.Ordinal)) return ById["shield"];
        if (d.Kind == ItemKind.Machine) return ById["machine"];
        if (ById.TryGetValue(d.Id, out var own)) return own;
        return Models.TryGetValue(d.Model, out var a) ? a : Models["heap"];
    }

    /// <summary>The model's particles, and what the item itself adds: the arcane and wonders glimmer, cooked food steams,
    /// fine dust drifts off a sack.</summary>
    private static Fx FxOf(ItemDef d, Art a)
    {
        var fx = a.Fx;
        if (d.Category is "arcane" or "wonder" || d.Kind == ItemKind.Education) fx |= Fx.Sparkle;
        if (d.Category == "wonder") fx |= Fx.Glow;
        if (d.Model == "sacks" && d.Id != "sand") fx |= Fx.Dust;
        if (d.Id is "feasts" or "berry_wine") fx |= Fx.Steam;
        if (d.Id is "aetherite" or "glimmer_dust" or "resonant_crystal" or "aether_ingot") fx |= Fx.Glow;
        return fx;
    }

    /// <summary>The colour the art is tinted with: the item's, lifted when it is too dark to read on glass.</summary>
    public static Color BaseColor(ItemType t)
    {
        var c = ItemLook.Color(t);
        return c.Luminance < 0.2f ? c.Lerp(new Color(0.62f, 0.62f, 0.68f), 0.4f) : c;
    }

    private static Color Hex(uint rgb) => new(((rgb >> 16) & 0xff) / 255f, ((rgb >> 8) & 0xff) / 255f, (rgb & 0xff) / 255f);
    private static readonly Color Wood = Hex(0x7a4e2a), WoodLit = Hex(0xb07a44), Steel = Hex(0x7d8790), SteelLit = Hex(0xc8d0d8),
        Gold = Hex(0xd2a53c), GoldLit = Hex(0xf4d77a), Rock = Hex(0x6e6862), RockLit = Hex(0x9a938a), RockDark = Hex(0x47423e),
        Burlap = Hex(0xa08455), BurlapLit = Hex(0xc4a676), BurlapDark = Hex(0x6e5a3a), Paper = Hex(0xe9dfc6), Ink = Hex(0x2e2926),
        FlameHot = Hex(0xffe08a), FlameLow = Hex(0xff7a2e);

    private static Color Shade(char code, Color c, double time, bool animate, int col, int row) => code switch
    {
        '1' => c.Darkened(0.42f),
        '3' => c.Lightened(0.22f),
        '4' => c.Lightened(0.5f),
        'w' => Wood, 'W' => WoodLit, 'm' => Steel, 'M' => SteelLit, 'g' => Gold, 'G' => GoldLit,
        'r' => Rock, 'R' => RockLit, 'q' => RockDark, 'b' => Burlap, 'B' => BurlapLit, 'n' => BurlapDark, 'p' => Paper, 'k' => Ink,
        'f' => animate ? FlameLow.Lerp(FlameHot, 0.5f + 0.5f * MathF.Sin((float)time * 11f + col * 1.7f + row * 2.3f) * MathF.Sin((float)time * 4.3f + col))
                       : FlameHot.Lerp(FlameLow, 0.35f),
        _ => c,
    };

    /// <summary>
    /// Draws an item's portrait fitted (cells keep the UI's aspect) and centred in <paramref name="box"/>. With
    /// <paramref name="margin"/> the box holds the canvas (art plus room for particles), else the art alone. Unanimated it
    /// is still: the first frame, no particles, the glow at rest.
    /// </summary>
    public static void Draw(CanvasItem ci, ItemType item, Rect2 box, double time, bool animate, bool margin = true, float alpha = 1f)
    {
        var d = item.Def;
        var art = ArtOf(d);
        var fx = FxOf(d, art);
        int cols = margin ? CanvasCols : Cols, rows = margin ? CanvasRows : Rows;
        float aspect = GlyphTheme.Ch / GlyphTheme.Cw;
        float cw = MathF.Min(box.Size.X / cols, box.Size.Y / rows / aspect);
        float ch = cw * aspect;
        var origin = box.Position + (box.Size - new Vector2(cols * cw, rows * ch)) / 2;
        if (margin) origin += new Vector2(cw, ch);
        var baseColor = BaseColor(item);
        float t = (float)time;

        if ((fx & Fx.Glow) != 0)
        {
            var centre = origin + new Vector2(Cols * cw / 2, Rows * ch / 2);
            float pulse = animate ? 0.75f + 0.25f * MathF.Sin(t * 2.2f) : 0.8f;
            var glow = baseColor.Lightened(0.3f);
            for (int i = 4; i >= 1; i--)
                ci.DrawCircle(centre, cw * (1.2f + i * 0.85f) * pulse, glow with { A = 0.045f * alpha });
        }
        if (animate && (fx & Fx.Orbit) != 0) Orbit(ci, origin, cw, ch, t, baseColor, alpha, behind: true);

        var chars = animate && art.Frame2 != null && ((int)(t / 0.4f) & 1) == 1 ? art.Frame2 : art.Chars;
        float sheen = animate && (fx & Fx.Sheen) != 0 ? (t % 3f) / 2f * (Cols + 8) - 4 : -99;
        for (int r = 0; r < Rows; r++)
        for (int c = 0; c < Cols; c++)
        {
            char g = chars[r][c];
            if (g == ' ') continue;
            var color = Shade(art.Shades[r][c], baseColor, time, animate, c, r);
            if (sheen > -99)
            {
                float dist = MathF.Abs(c + r * 0.9f - sheen);
                if (dist < 1.6f) color = color.Lerp(Colors.White, 0.55f * (1 - dist / 1.6f));
            }
            Cell(ci, g, new Rect2(origin.X + c * cw, origin.Y + r * ch, cw, ch), color with { A = color.A * alpha });
        }

        if (!animate) return;
        if ((fx & Fx.Orbit) != 0) Orbit(ci, origin, cw, ch, t, baseColor, alpha, behind: false);
        var at = origin + new Vector2(art.Ax * cw, art.Ay * ch);
        var white = GlyphTheme.Light ? new Color(0.35f, 0.33f, 0.3f) : new Color(0.92f, 0.92f, 0.95f);
        if ((fx & Fx.Steam) != 0) Rise(ci, at, cw, ch, t, 4, 0.42f, 2.1f, white, alpha * 0.8f, ".°~", 0.5f, grow: true);
        if ((fx & Fx.Smoke) != 0)
        {
            Rise(ci, at, cw, ch, t, 4, 0.3f, 2.2f, new Color(0.6f, 0.6f, 0.64f), alpha * 0.75f, ".o~", 0.7f, grow: true);
            Rise(ci, at + new Vector2(cw, ch * 0.6f), cw, ch, t * 1.3f, 3, 0.6f, 1.2f, FlameLow, alpha, "'.'", 0.3f);
        }
        if ((fx & Fx.Flame) != 0) Rise(ci, at, cw, ch, t, 3, 0.8f, 1.4f, FlameHot, alpha * 0.95f, "'*.", 0.25f);
        if ((fx & Fx.Bubbles) != 0) Rise(ci, at, cw, ch, t, 4, 0.6f, 2.6f, baseColor.Lightened(0.55f), alpha * 0.9f, ".oO", 0.35f, grow: true);
        if ((fx & Fx.Notes) != 0) Rise(ci, at, cw, ch, t, 2, 0.35f, 1.6f, baseColor.Lightened(0.45f), alpha, "♫♫", 1.2f, drift: 0.9f);
        if ((fx & Fx.Dust) != 0) Rise(ci, origin + new Vector2(3.5f * cw, 0.2f * ch), cw, ch, t, 4, 0.4f, 1.6f, baseColor.Lightened(0.4f), alpha * 0.65f, ".·.", 1.6f);
        if ((fx & Fx.Sparkle) != 0) Sparkles(ci, origin, cw, ch, t, baseColor, alpha);
    }

    /// <summary>Particles rising from a point and fading: <paramref name="n"/> of them, a cycle every 1/speed seconds,
    /// <paramref name="height"/> rows up, swaying by <paramref name="sway"/> cells; the glyphs young then old (growing, with <paramref name="grow"/>, as steam spreads).</summary>
    private static void Rise(CanvasItem ci, Vector2 at, float cw, float ch, float t, int n, float speed, float height, Color color,
        float alpha, string glyphs, float sway, float drift = 0f, bool grow = false)
    {
        for (int i = 0; i < n; i++)
        {
            float phase = Frac(t * speed + i / (float)n);
            int cycle = (int)MathF.Floor(t * speed + i / (float)n);
            float jitter = (Hash(i, cycle) - 0.5f) * 0.8f;
            float x = at.X + (MathF.Sin(phase * 5f + i * 2.1f) * sway + jitter + drift * phase) * cw;
            float y = at.Y - phase * height * ch;
            float a = MathF.Sin(phase * MathF.PI) * alpha;
            char g = glyphs[Math.Min(glyphs.Length - 1, (int)(phase * glyphs.Length))];
            float s = grow ? 0.85f + 0.45f * phase : 1f;
            Cell(ci, g, new Rect2(x - cw * s / 2, y - ch * s / 2, cw * s, ch * s), color with { A = a });
        }
    }

    /// <summary>Four twinkles at places that change each cycle, inside the art's bounds and a little round it.</summary>
    private static void Sparkles(CanvasItem ci, Vector2 origin, float cw, float ch, float t, Color baseColor, float alpha)
    {
        var tint = baseColor.Lerp(Colors.White, 0.7f);
        for (int i = 0; i < 4; i++)
        {
            float k = t * 0.7f + i * 0.27f;
            int cycle = (int)MathF.Floor(k);
            float phase = k - cycle;
            float x = -0.6f + Hash(i, cycle) * (Cols + 0.2f), y = -0.7f + Hash(i + 17, cycle) * (Rows + 0.2f);
            float a = MathF.Pow(MathF.Max(0, MathF.Sin(phase * MathF.PI)), 3) * alpha;
            char g = phase is > 0.42f and < 0.58f ? '*' : phase is > 0.3f and < 0.7f ? '+' : '.';
            Cell(ci, g, new Rect2(origin.X + x * cw, origin.Y + y * ch, cw, ch), tint with { A = a });
        }
    }

    /// <summary>Two planets on a tilted ellipse round the art's middle, drawn behind it on the far side.</summary>
    private static void Orbit(CanvasItem ci, Vector2 origin, float cw, float ch, float t, Color baseColor, float alpha, bool behind)
    {
        var centre = origin + new Vector2(Cols * cw / 2, 1.5f * ch);
        for (int i = 0; i < 2; i++)
        {
            float ang = t * (i == 0 ? 1.3f : 0.75f) + i * 2.4f;
            bool far = MathF.Sin(ang) < 0;
            if (far != behind) continue;
            float rx = (i == 0 ? 2.6f : 3.8f) * cw, ry = (i == 0 ? 0.75f : 1.15f) * ch;
            var p = centre + new Vector2(MathF.Cos(ang) * rx, MathF.Sin(ang) * ry);
            var color = (i == 0 ? baseColor.Lightened(0.4f) : Hex(0x7fb2e0)) with { A = alpha * (far ? 0.5f : 1f) };
            Cell(ci, i == 0 ? 'o' : 'O', new Rect2(p.X - cw / 2, p.Y - ch / 2, cw, ch), color);
        }
    }

    private static float Frac(float x) => x - MathF.Floor(x);

    private static float Hash(int a, int b)
    {
        uint x = (uint)(a * 374761393 + b * 668265263);
        x = (x ^ (x >> 13)) * 1274126177u;
        return ((x ^ (x >> 16)) & 0xffffff) / 16777216f;
    }

    /// <summary>One art cell: blocks and shades as rects (snapped to whole pixels, so neighbours meet without seams),
    /// CP437 symbols from the Glyph bitmaps, anything else from the font at the cell's size.</summary>
    private static void Cell(CanvasItem ci, char g, Rect2 cell, Color color)
    {
        if (color.A <= 0.01f) return;
        switch (g)
        {
            case '█': Rect(ci, cell, 0, 0, 1, 1, color); return;
            case '▀': Rect(ci, cell, 0, 0, 1, 0.5f, color); return;
            case '▄': Rect(ci, cell, 0, 0.5f, 1, 0.5f, color); return;
            case '▌': Rect(ci, cell, 0, 0, 0.5f, 1, color); return;
            case '▐': Rect(ci, cell, 0.5f, 0, 0.5f, 1, color); return;
            case '■': Rect(ci, cell, 0.2f, 0.25f, 0.6f, 0.5f, color); return;
            case '░': Rect(ci, cell, 0, 0, 1, 1, color with { A = color.A * 0.3f }); return;
            case '▒': Rect(ci, cell, 0, 0, 1, 1, color with { A = color.A * 0.52f }); return;
            case '▓': Rect(ci, cell, 0, 0, 1, 1, color with { A = color.A * 0.75f }); return;
        }
        var s = g.ToString();
        if (GlyphDraw.HasBitmap(s))
        {
            GlyphDraw.Glyph(ci, s, cell, color);
            return;
        }
        var font = GlyphTheme.Bold;
        int size = Math.Max(6, (int)MathF.Round(GlyphTheme.FontSize * cell.Size.X / GlyphTheme.Cw));
        float baseline = cell.Position.Y + (cell.Size.Y - font.GetHeight(size)) / 2f + font.GetAscent(size);
        ci.DrawString(font, new Vector2(cell.Position.X, MathF.Round(baseline)), s, HorizontalAlignment.Center, cell.Size.X, size, color);
    }

    private static void Rect(CanvasItem ci, Rect2 cell, float x, float y, float w, float h, Color color)
    {
        float x0 = MathF.Round(cell.Position.X + x * cell.Size.X), x1 = MathF.Round(cell.Position.X + (x + w) * cell.Size.X);
        float y0 = MathF.Round(cell.Position.Y + y * cell.Size.Y), y1 = MathF.Round(cell.Position.Y + (y + h) * cell.Size.Y);
        ci.DrawRect(new Rect2(x0, y0, MathF.Max(1, x1 - x0), MathF.Max(1, y1 - y0)), color);
    }
}

/// <summary>An item's ASCII portrait as a control (<see cref="ItemArt"/>), animated while shown when asked.</summary>
public partial class ItemPortrait : GlyphControl
{
    private ItemType _item;
    private double _next;
    public float Zoom { get; init; } = 1f;
    public bool Animate { get; set; } = true;
    /// <summary>Room round the art for particles (else the art fills the control; particles may spill over its edges).</summary>
    public bool Margin { get; init; } = true;

    public ItemPortrait(ItemType item)
    {
        _item = item;
        MouseFilter = MouseFilterEnum.Ignore;
    }
    public ItemPortrait() : this(default) { }

    public ItemType Item
    {
        get => _item;
        set { _item = value; QueueRedraw(); }
    }

    public override Vector2 _GetMinimumSize() =>
        Margin ? new(ItemArt.CanvasCols * Cw * Zoom, ItemArt.CanvasRows * Ch * Zoom) : new(ItemArt.Cols * Cw * Zoom, ItemArt.Rows * Ch * Zoom);

    public override void _Process(double delta)
    {
        if (!Animate || !IsVisibleInTree()) return;
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _next) return;
        _next = now + 1 / 30.0;
        QueueRedraw();
    }

    public override void _Draw() => ItemArt.Draw(this, _item, new Rect2(Vector2.Zero, Size), Time.GetTicksMsec() / 1000.0, Animate, Margin);
}
