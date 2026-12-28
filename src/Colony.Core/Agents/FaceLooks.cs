using System;
using System.Collections.Generic;

namespace Colony.Core.Agents;

/// <summary>
/// The looks a face is made in (docs/design/people.md, Faces): for each, which numbers its genes draw (the head shader's
/// slots, in the game's <c>UI/FaceShaders*.cs</c>) and from what ranges, its colour swatches, and the words for it. The
/// dwarves follow the portrait handoff (<c>.claude/dwarf_face_handoff.md</c>: its genes, ranges and odds, with no
/// headgear or plate: nothing a colonist could be wearing from the stores) plus a few of our own (a handlebar moustache, a
/// bushy beard, a wild mane, soot, a glowing rune, freckles, a burn); the other races and the folk are made in the same way.
/// Men and women differ only in ranges and odds. Each part of the face draws from its own group of genes
/// (<see cref="Faces.Gene"/>), so a child takes after its parents part by part.
/// </summary>
public static class FaceLooks
{
    /// <summary>The folk of a race's look (homunculi for dwarves, pips for aliens, kani for kaijin).</summary>
    public static string FolkOf(string look) => look switch { "aliens" => "pips", "kaijin" => "kani", _ => "homunculi" };

    internal static Face Make(ulong genes, string look, bool child)
    {
        var b = new Build { Genes = genes, Female = Faces.IsFemale(genes), Child = child, Look = look };
        switch (look)
        {
            case "aliens": Aliens(b); break;
            case "kaijin": Kaijin(b); break;
            case "homunculi": Homunculi(b); break;
            case "pips": Pips(b); break;
            case "kani": Kani(b); break;
            default: b.Look = "dwarves"; Dwarves(b); break;
        }
        for (int i = 0; i < b.G.Length; i++) b.G[i] = MathF.Round(b.G[i] * 1000) / 1000; // (as the handoff keeps them)
        return new Face(b);
    }

    /// <summary>A face being made: its numbers, colours, traits and words.</summary>
    internal sealed class Build
    {
        public ulong Genes;
        public bool Female, Child;
        public string Look = "dwarves";
        public readonly float[] G = new float[64];
        public readonly uint[] Col = new uint[6];
        public FaceTrait Skin = None, HairColour = None, EyeColour = None, Hair = None, Beard = None, Moustache = None, Extra = None, Extra2 = None;
        public readonly List<string> With = new(), Marks = new();
        public Rng R(Faces.Gene g) => new(Faces.Seed(Genes, g));
    }

    /// <summary>The handoff's generator (mulberry32) and its draws.</summary>
    internal sealed class Rng(uint seed)
    {
        private uint _a = seed;

        public float Next()
        {
            unchecked
            {
                _a += 0x6D2B79F5;
                uint t = (_a ^ (_a >> 15)) * (1 | _a);
                t = (t + (t ^ (t >> 7)) * (61 | t)) ^ t;
                return (float)((t ^ (t >> 14)) / 4294967296.0);
            }
        }

        /// <summary>Even between a and b.</summary>
        public float U(float a, float b) => a + (b - a) * Next();
        /// <summary>Between a and b, most often the middle.</summary>
        public float N(float a, float b) => a + (b - a) * (Next() + Next()) / 2;
        public float Yes(float p) => Next() < p ? 1 : 0;
        /// <summary>An index by weight.</summary>
        public int Pick(params float[] w)
        {
            float sum = 0;
            foreach (float x in w) sum += x;
            float s = Next() * sum;
            int i = 0;
            while (i < w.Length && (s -= w[i]) > 0) i++;
            return Math.Min(i, w.Length - 1);
        }
        public T Of<T>(T[] a) => a[Math.Min(a.Length - 1, (int)(Next() * a.Length))];
    }

    private static readonly FaceTrait None = new("none", "");

    private static FaceTrait T(uint rgb, string name) => new(name, name, rgb);

    // =================================================================================================================
    // Dwarves: mage-smiths of the mountain halls. Slots as the handoff's table (G[0..38]).
    // =================================================================================================================

    public const int DSoft = 0, DHeadW = 1, DHeadH = 2, DJaw = 3, DChin = 4, DCheek = 5, DAge = 6, DLip = 7, DSmile = 8, DEyeSize = 9,
        DEyeSpace = 10, DLid = 11, DEyeTilt = 12, DEarSize = 13, DEarPoint = 14, DNoseLen = 15, DNoseBulb = 16, DNoseWide = 17,
        DNoseHook = 18, DNoseBend = 19, DBrowThick = 20, DBrowFlare = 21, DBrowAngry = 22, DBrowCock = 23, DTash = 24,
        DTashSize = 25, DBeard = 26, DBeardLen = 27, DBeardWide = 28, DHair = 29, DHairLen = 30, DHairline = 31, DGear = 32,
        DCollar = 33, DScar = 34, DPaint = 35, DNoseRing = 36, DEarRing = 37, DPatch = 38;

    internal static readonly FaceTrait[] DwarfSkin =
    [
        T(0xe8b38c, "fair"), T(0xd99a73, "rosy"), T(0xc98262, "ruddy"), T(0xb56f50, "tanned"), T(0x96593f, "bronze"),
        T(0x6f4330, "umber"), T(0x4f3026, "dark"), T(0xa9a08f, "stone-grey"), T(0xc9a59a, "ash-pale"),
    ];
    internal static readonly FaceTrait[] DwarfHair =
    [
        T(0xd9b13b, "golden"), T(0xb8622a, "ginger"), T(0x8f3a1e, "auburn"), T(0x5a3a26, "dark brown"), T(0x2f2723, "jet-black"),
        T(0xa59b8c, "ash-grey"), T(0xe6ddcb, "snow-white"), T(0x7a5a34, "brown"), T(0xc9803a, "copper"), T(0x4a4652, "slate-dark"),
    ];
    internal static readonly FaceTrait[] DwarfIris = [T(0x5aa0c8, "blue"), T(0x7fb05a, "green"), T(0xc08a35, "amber"), T(0x8a5a3a, "brown"), T(0x9aa7ad, "grey"), T(0xb0503f, "red")];
    internal static readonly FaceTrait[] DwarfMetal = [T(0xb9b7ad, "silver"), T(0xd2a53c, "gold"), T(0xb8743f, "copper"), T(0x6d7c86, "iron"), T(0x8fa08a, "bronze")];
    internal static readonly FaceTrait[] DwarfCloth = [T(0x4c6240, "moss"), T(0x7a3230, "red"), T(0x34506b, "blue"), T(0x5f4a37, "brown"), T(0x4d3f5e, "plum"), T(0x8a6a2c, "ochre"), T(0x3b3f42, "grey")];
    internal static readonly FaceTrait[] DwarfMark = [T(0x2f5f9e, "woad-blue"), T(0xb8352a, "red"), T(0xe6ddc8, "chalk-white"), T(0x26262c, "black"), T(0x2f8f7c, "teal"), T(0xd9b13b, "gold")];

    private static readonly string[] BeardIds = ["none", "short", "spade", "long", "forked", "braid", "braids", "chops", "bushy"];
    private static readonly string[] BeardWords =
    [
        "", "a trimmed {0} beard", "a {0} spade beard", "a {0} beard that falls like a river", "a forked {0} beard",
        "a {0} beard in one braid", "a {0} beard in three braids", "{0} braided chops", "a great bushy {0} beard",
    ];
    private static readonly string[] TashIds = ["none", "walrus", "droop", "tusks", "braided", "handlebar"];
    private static readonly string[] TashWords = ["", "a walrus moustache", "a drooping moustache", "a moustache waxed out like tusks", "a braided moustache", "a handlebar moustache"];
    private static readonly string[] HairIds = ["bald", "crop", "long", "mohawk", "topknot", "side", "buns", "crown", "mane"];
    private static readonly string[] HairWords =
    [
        "a bald head", "cropped {0} hair", "long {0} hair", "a {0} crest of hair", "{0} hair in a topknot", "{0} hair in side braids",
        "{0} hair in twin buns", "{0} hair in a crown braid", "a wild {0} mane",
    ];

    private static void Dwarves(Build b)
    {
        var g = b.G;
        bool w = b.Female;
        var r = b.R(Faces.Gene.Skull);
        g[DSoft] = w ? r.U(.6f, 1) : r.U(0, .25f); g[DHeadW] = r.N(.9f, 1.14f); g[DHeadH] = r.N(.92f, 1.08f);
        g[DJaw] = w ? r.N(.80f, 1.02f) : r.N(.92f, 1.22f); g[DChin] = w ? r.U(.7f, 1.1f) : r.U(.8f, 1.4f); g[DCheek] = r.U(.1f, 1);
        g[DAge] = w ? r.U(0, .7f) : r.U(.15f, 1);
        g[DEarSize] = r.U(.9f, 1.4f); g[DEarPoint] = r.Next() < .7f ? r.U(0, .3f) : r.U(.4f, .9f);
        r = b.R(Faces.Gene.Eyes);
        g[DEyeSize] = w ? r.U(1.02f, 1.28f) : r.U(.86f, 1.12f); g[DEyeSpace] = r.N(.92f, 1.12f); g[DLid] = r.N(0, .8f); g[DEyeTilt] = r.N(-.8f, .9f);
        g[DLip] = w ? r.U(.45f, 1) : r.U(0, .45f); g[DSmile] = r.N(-1, 1);
        r = b.R(Faces.Gene.Nose);
        g[DNoseLen] = r.U(.2f, 1.3f); g[DNoseBulb] = w ? r.U(.85f, 1.3f) : r.U(.95f, 1.55f); g[DNoseWide] = w ? r.U(.8f, 1.2f) : r.U(.92f, 1.4f);
        g[DNoseHook] = r.N(-.6f, 1.3f); g[DNoseBend] = r.Next() < .7f ? r.U(-.12f, .12f) : r.U(-.9f, .9f);
        r = b.R(Faces.Gene.Brows);
        g[DBrowThick] = w ? r.U(.45f, 1.0f) : r.U(.8f, 1.6f); g[DBrowFlare] = w ? r.U(0, .5f) : r.U(.1f, 1.1f);
        g[DBrowAngry] = w ? r.U(-.5f, .8f) : r.U(-.1f, 1.2f); g[DBrowCock] = r.Next() < .6f ? 0 : r.U(-1, 1);
        r = b.R(Faces.Gene.Beard);
        g[DTash] = w ? 0 : r.Pick(.8f, 3, 3, 2, 2, 1.4f); g[DTashSize] = r.U(.75f, 1.2f);
        g[DBeard] = w ? r.Pick(6, 0, 0, 0, 0, .7f, 0, 3.3f, 0) : r.Pick(.3f, 1, 3, 3, 2.2f, 2.4f, 2.4f, 1, 1.6f);
        if (!w && g[DBeard] == 0 && g[DTash] == 0) g[DTash] = 3;
        g[DBeardLen] = r.U(.1f, .95f); g[DBeardWide] = r.N(.8f, 1.2f);
        r = b.R(Faces.Gene.Hair);
        g[DHair] = w ? r.Pick(0, .5f, 2.2f, .8f, .8f, 3, 2, 2.2f, .6f) : r.Pick(2.6f, 1.5f, 2.4f, 1.6f, 1.8f, 1, 0, 0, 1.0f);
        g[DHairLen] = r.U(.1f, 1); g[DHairline] = w ? r.U(-.4f, .1f) : r.U(-.2f, .9f);
        g[DGear] = 0; // nothing worn from the stores: no circlet, helm or hood
        r = b.R(Faces.Gene.Marks);
        g[DCollar] = r.Pick(3, 2); // a cloak or a fur (plate is armour)
        g[DScar] = r.Pick(5, 1, 1, 1, .6f); g[DPaint] = r.Pick(7, .7f, 1, .8f, .4f, .9f, .5f, 1.0f);
        g[DNoseRing] = r.Yes(.2f); g[DEarRing] = r.Yes(w ? .55f : .25f); g[DPatch] = r.Yes(.05f);
        if (b.Child)
        {
            g[DBeard] = 0; g[DTash] = 0; g[DAge] = 0; g[DScar] = 0; g[DNoseRing] = 0; g[DEarRing] = 0; g[DPatch] = 0;
            if (g[DPaint] != 7) g[DPaint] = 0;
            g[DSoft] = MathF.Max(g[DSoft], .75f); g[DEyeSize] = MathF.Min(g[DEyeSize] * 1.12f, 1.3f); g[DNoseLen] *= .5f;
            g[DNoseBulb] = 1 + (g[DNoseBulb] - 1) * .4f; g[DNoseWide] = 1 + (g[DNoseWide] - 1) * .4f; g[DBrowThick] *= .55f;
            g[DChin] *= .85f; g[DJaw] = MathF.Min(g[DJaw], 1); g[DHairline] = MathF.Min(g[DHairline], 0); g[DBrowAngry] *= .4f;
        }
        r = b.R(Faces.Gene.Tint);
        b.Skin = r.Of(DwarfSkin);
        if (r.Next() < .55f) b.Skin = DwarfSkin[(int)(r.Next() * 4)];
        b.HairColour = r.Of(DwarfHair);
        if (g[DAge] > .75f && r.Next() < .6f) b.HairColour = DwarfHair[5 + (int)(r.Next() * 2)];
        r = b.R(Faces.Gene.Hue);
        var metal = r.Of(DwarfMetal);
        var cloth = r.Of(DwarfCloth);
        b.EyeColour = r.Of(DwarfIris);
        var mark = r.Of(DwarfMark);
        b.Col[0] = b.Skin.Rgb; b.Col[1] = b.HairColour.Rgb; b.Col[2] = metal.Rgb; b.Col[3] = cloth.Rgb; b.Col[4] = b.EyeColour.Rgb; b.Col[5] = mark.Rgb;
        Dwarf(b, g);
    }

    /// <summary>A dwarf's traits and words from its numbers (also for numbers set by hand: the handoff's reference dwarf).</summary>
    internal static void Dwarf(Build b, float[] g)
    {
        string hc = b.HairColour.Name;
        int beard = (int)g[DBeard], tash = (int)g[DTash], hair = (int)g[DHair];
        b.Beard = new(BeardIds[beard], string.Format(BeardWords[beard], hc));
        b.Moustache = new(TashIds[tash], TashWords[tash]);
        b.Hair = new(HairIds[hair], string.Format(HairWords[hair], hc));
        b.With.Add(b.Beard.Name);
        b.With.Add(b.Moustache.Name);
        b.With.Add((hair is 1 or 2 && g[DHairline] > .6f && !b.Female ? "receding " : "") + b.Hair.Name);
        b.With.Add(MathF.Abs(g[DNoseBend]) > .4f ? "a broken nose" : g[DNoseHook] > .85f ? "a hooked nose" : g[DNoseBulb] > 1.38f ? "a bulbous nose"
            : g[DNoseWide] > 1.3f ? "a broad nose" : g[DNoseLen] < .35f ? "a button nose" : "");
        b.With.Add($"{(g[DLid] > .62f ? "heavy-lidded " : g[DEyeSize] > 1.2f ? "big " : "")}{b.EyeColour.Name} eyes");
        b.With.Add(g[DBrowThick] > 1.42f ? "bushy brows" : g[DBrowAngry] > .95f ? "a scowl" : "");
        b.With.Add(g[DEarPoint] > .5f ? "pointed ears" : g[DEarSize] > 1.32f ? "big ears" : "");
        b.Marks.Add((int)g[DScar] switch { 1 => "a scar over the eye", 2 => "a scarred cheek", 3 => "a stitched brow", 4 => "a burn on the cheek", _ => "" });
        b.Marks.Add((int)g[DPaint] switch
        {
            1 => "war paint across the eyes", 2 => "tear lines painted down the cheeks", 3 => "runes painted on the brow", 4 => "half the face painted",
            5 => "soot-smudged from the forge", 6 => "a rune on the brow, faintly glowing", 7 => "freckled", _ => "",
        });
        if (g[DPatch] > .5f) b.Marks.Add("an eye patch");
        if (g[DNoseRing] > .5f) b.Marks.Add("a nose ring");
        if (g[DEarRing] > .5f) b.Marks.Add("earrings");
        if (g[DAge] > .82f) b.Marks.Add("deeply lined");
    }

    /// <summary>The handoff's reference dwarf, Ulfin Slatekeg, from his numbers as chosen (a check of the port).</summary>
    public static Face Reference()
    {
        float[] v =
        [
            .087f, 1.011f, .982f, 1.073f, 1.134f, .341f, .414f, .225f, -.046f, .907f, 1.083f, .079f, -.595f, 1.301f, .196f, .934f, 1.002f,
            1.362f, .016f, -.451f, 1.023f, .682f, .381f, 0, 1, 1.107f, 4, .591f, 1.035f, 1, .737f, .779f, 0 /* his hood: no gear */, 1, 1, 0, 0, 0, 0,
        ];
        var b = new Build { Genes = 703857000, Look = "dwarves" };
        Array.Copy(v, b.G, v.Length);
        b.Skin = DwarfSkin[3]; b.HairColour = DwarfHair[7]; b.EyeColour = DwarfIris[5];
        b.Col[0] = 0xb56f50; b.Col[1] = 0x7a5a34; b.Col[2] = 0xb8743f; b.Col[3] = 0x5f4a37; b.Col[4] = 0xb0503f; b.Col[5] = 0x26262c;
        Dwarf(b, b.G);
        return new Face(b);
    }

    // =================================================================================================================
    // Aliens: the sky people, stranded from the stars. A great vault of a skull over a small chin, huge glossy eyes.
    // =================================================================================================================

    public const int ASoft = 0, AHeadW = 1, AHeadH = 2, AJaw = 3, AChin = 4, ADome = 5, AType = 6, ACheek = 7, AEyeSize = 8, AEyeSpace = 9,
        AEyeTilt = 10, AEyes = 11, ALid = 12, ANose = 13, AMouth = 14, ASmile = 15, AExtra = 16, AAntLen = 17, AAntCurl = 18, AGem = 19,
        AHair = 20, AHairLen = 21, AEars = 22, AEarSize = 23, AMark = 24, ACollar = 25, ARidge = 26, AAge = 27;

    private static readonly FaceTrait[] AlienSkin =
    [
        T(0x8fbe7a, "sage-green"), T(0x9fd46b, "lime-green"), T(0x5f9659, "moss-green"), T(0x52aa8c, "jade"), T(0xa3a7ab, "ash-grey"),
        T(0x7c838a, "storm-grey"), T(0xc8ccd0, "pale grey"), T(0xf1a9c0, "rose-pink"), T(0xe98aa6, "coral-pink"), T(0xf2b29c, "peach"),
        T(0x9b8ce6, "lavender"), T(0x84afe4, "sky-blue"),
    ];
    private static readonly FaceTrait[] AlienGlow = [T(0x6fe8ff, "cyan"), T(0xff6fd8, "magenta"), T(0xffd25a, "gold"), T(0x7dff8f, "green"), T(0xb68cff, "violet"), T(0xf0f4ff, "white")];
    private static readonly FaceTrait[] AlienEyes =
    [
        T(0x0d1119, "black"), T(0x0d1119, "black"), T(0x0d1119, "black"), T(0x1b2747, "midnight-blue"), T(0x95162a, "red"),
        T(0xc88a1e, "amber"), T(0x2fb8cc, "cyan"), T(0x6a3aa8, "violet"), T(0x1f9055, "emerald"),
    ];
    private static readonly FaceTrait[] AlienMetal = [T(0xc8d0d8, "chrome"), T(0xe0b050, "gold"), T(0x7fd0d0, "teal"), T(0x9a8cc0, "violet")];
    private static readonly FaceTrait[] AlienCloth = [T(0x3a4a6a, "navy"), T(0x5a6a7a, "slate"), T(0xd8dce0, "white"), T(0x6a4a7a, "plum"), T(0x2f5a5a, "teal")];
    private static readonly FaceTrait[] AlienMark = [T(0x3d5a3a, "deep green"), T(0x5a4a6a, "plum"), T(0x2a3a5a, "navy"), T(0xf0f0e8, "pale"), T(0x7a2a3a, "wine")];

    private static void Aliens(Build b)
    {
        var g = b.G;
        bool w = b.Female;
        var r = b.R(Faces.Gene.Skull);
        g[ASoft] = w ? r.U(.5f, 1) : r.U(0, .5f); g[AHeadW] = r.N(.9f, 1.12f); g[AHeadH] = r.N(.92f, 1.1f); g[AJaw] = r.N(.8f, 1.15f);
        g[AChin] = r.U(.6f, 1.4f); g[ADome] = r.N(.92f, 1.12f); g[AType] = r.Pick(4, 2, 2, 2, 1); g[ACheek] = r.U(0, 1); g[AAge] = r.U(0, 1);
        r = b.R(Faces.Gene.Eyes);
        g[AEyeSize] = w ? r.U(1.0f, 1.25f) : r.U(.88f, 1.15f); g[AEyeSpace] = r.N(.92f, 1.1f); g[AEyeTilt] = r.N(-.3f, 1); g[AEyes] = r.Pick(5, 2, 2, 1, 1, 1);
        g[ALid] = r.N(0, .7f);
        r = b.R(Faces.Gene.Nose);
        g[ANose] = r.Pick(4, 2, 1); g[AMouth] = r.Pick(4, 2, 2, 1); g[ASmile] = r.N(-.6f, 1); g[ARidge] = r.Next() < .8f ? r.U(0, .3f) : r.U(.5f, 1);
        r = b.R(Faces.Gene.Brows);
        g[AExtra] = r.Pick(4, 3, 1, 2, 1); g[AAntLen] = r.U(.45f, .85f); g[AAntCurl] = r.N(-1, 1); g[AGem] = r.Yes(.5f);
        r = b.R(Faces.Gene.Hair);
        g[AHair] = r.Pick(8, 1.2f, 1.2f); g[AHairLen] = r.U(.2f, 1);
        r = b.R(Faces.Gene.Beard);
        g[AEars] = r.Pick(2, 2, 1); g[AEarSize] = r.U(.8f, 1.3f);
        r = b.R(Faces.Gene.Marks);
        g[AMark] = r.Pick(5, 2, 1, 1, 1, 1); g[ACollar] = r.Pick(3, 2, 2);
        if (b.Child) { g[ADome] *= 1.05f; g[AEyeSize] = MathF.Min(g[AEyeSize] * 1.12f, 1.3f); g[AChin] *= .8f; g[AAge] = 0; g[AAntLen] *= .7f; }
        r = b.R(Faces.Gene.Tint);
        b.Skin = r.Of(AlienSkin);
        b.HairColour = r.Of(AlienGlow);
        r = b.R(Faces.Gene.Hue);
        var metal = r.Of(AlienMetal);
        var cloth = r.Of(AlienCloth);
        b.EyeColour = r.Of(AlienEyes);
        var mark = r.Of(AlienMark);
        b.Col[0] = b.Skin.Rgb; b.Col[1] = b.HairColour.Rgb; b.Col[2] = metal.Rgb; b.Col[3] = cloth.Rgb; b.Col[4] = b.EyeColour.Rgb; b.Col[5] = mark.Rgb;
        string glow = b.HairColour.Name;
        int extra = (int)g[AExtra];
        b.Extra = new(extra switch { 1 => "antennae", 2 => "antenna", 3 => "crest", 4 => "bumps", _ => "none" }, "");
        b.Extra2 = new(g[AGem] > .5f ? "gem" : "none", "", b.HairColour.Rgb);
        b.Hair = new((int)g[AHair] switch { 1 => "filaments", 2 => "frill", _ => "bald" }, "");
        b.With.Add((int)g[AType] switch { 1 => "a tall domed head", 2 => "a bulbous head", 3 => "a heart-shaped head", 4 => "a lobed head", _ => "a domed head" });
        b.With.Add($"{(int)g[AEyes] switch { 1 => "huge wraparound", 2 => "round", 3 => "narrow", 4 => "small", 5 => "three", _ => "great almond" }} {b.EyeColour.Name} eyes");
        b.With.Add(extra switch { 1 => $"two antennae glowing {glow}", 2 => $"an antenna glowing {glow}", 3 => "a crest ridge", 4 => "a crown of bumps", _ => "" });
        b.With.Add(g[AGem] > .5f ? $"a {glow} crest stone" : "");
        b.With.Add((int)g[AHair] switch { 1 => "trailing filaments", 2 => "a frill down the crown", _ => "" });
        b.With.Add(g[ARidge] > .5f ? "a heavy brow ridge" : "");
        b.With.Add((int)g[AEars] == 2 ? "ear fins" : "");
        b.Marks.Add((int)g[AMark] switch { 1 => "spotted", 2 => "cheek stripes", 3 => "pale-freckled", 4 => "mottled", 5 => "faint veins on the crown", _ => "" });
    }

    // =================================================================================================================
    // Kaijin: axolotl-folk of the drowned courts. A broad flat head, beady eyes set wide, the wide smile, three gills a side.
    // =================================================================================================================

    public const int KSoft = 0, KHeadW = 1, KHeadH = 2, KSnout = 3, KType = 4, KCheek = 5, KAge = 6, KEyeSize = 7, KEyeSpace = 8, KEyes = 9,
        KLid = 10, KMouthW = 11, KSmile = 12, KMouth = 13, KGills = 14, KGillLen = 15, KFluff = 16, KBitten = 17, KWear = 18, KMark = 19, KRobe = 20, KRing = 21;

    private static readonly FaceTrait[] KaijinSkin =
    [
        T(0xf6d9dd, "pale pink"), T(0xf0abba, "pink"), T(0x737e4b, "wild olive"), T(0x5d4c35, "mud-brown"), T(0x34343c, "inky black"),
        T(0xf0cf6c, "golden"), T(0xc78a5c, "copper"), T(0xb3aacb, "silver-lavender"), T(0xa8e6c2, "glowing mint"), T(0x6d8bbb, "deep blue"),
    ];
    private static readonly FaceTrait[] KaijinGill =
    [
        T(0xd8404c, "crimson"), T(0xd8404c, "crimson"), T(0xf27c94, "pink"), T(0xc8449a, "magenta"), T(0x83429a, "purple"), T(0xf2835e, "coral"),
        T(0x5a3440, "dusky"), T(0xe4b444, "gold"),
    ];
    private static readonly FaceTrait[] KaijinEyes = [T(0x101014, "beady black"), T(0x101014, "beady black"), T(0xe8b840, "gold-ringed"), T(0xc8303c, "ruby"), T(0xc8ccd4, "silver")];
    private static readonly FaceTrait[] KaijinCloth = [T(0x2a4a6a, "indigo"), T(0x7a2a30, "crimson"), T(0x2f5a4a, "sea-green"), T(0xd8c8a0, "pale gold"), T(0x4a3a5a, "dusk")];
    private static readonly FaceTrait[] KaijinMark = [T(0x2a2226, "dark"), T(0x5a4a30, "brown"), T(0xf0e6d8, "pale"), T(0xe0b040, "gold")];

    private static void Kaijin(Build b)
    {
        var g = b.G;
        bool w = b.Female;
        var r = b.R(Faces.Gene.Skull);
        g[KSoft] = w ? r.U(.5f, 1) : r.U(0, .5f); g[KHeadW] = r.N(.92f, 1.12f); g[KHeadH] = r.N(.9f, 1.1f); g[KSnout] = r.U(.7f, 1.3f);
        g[KType] = r.Pick(3, 2, 2, 1); g[KCheek] = r.U(0, 1); g[KAge] = r.U(0, 1);
        r = b.R(Faces.Gene.Eyes);
        g[KEyeSize] = w ? r.U(1, 1.3f) : r.U(.85f, 1.2f); g[KEyeSpace] = r.N(.92f, 1.1f); g[KEyes] = r.Pick(4, 2, 1, 1); g[KLid] = r.N(0, .7f);
        r = b.R(Faces.Gene.Nose);
        g[KMouthW] = r.N(.85f, 1.15f); g[KSmile] = r.N(-.2f, 1); g[KMouth] = r.Pick(4, 2, 1, 1, 1);
        r = b.R(Faces.Gene.Hair);
        g[KGills] = r.Pick(3, 2, 2, 2, 1, 1, 1); g[KGillLen] = r.U(.75f, 1.25f); g[KFluff] = r.U(.4f, 1.2f); g[KBitten] = r.Yes(.15f);
        r = b.R(Faces.Gene.Brows);
        g[KWear] = r.Pick(6, 2, 1, 1, 1);
        r = b.R(Faces.Gene.Marks);
        g[KMark] = r.Pick(4, 2, 2, 1, 1, 1); g[KRobe] = r.Pick(3, 2, 2);
        if (b.Child) { g[KEyeSize] = MathF.Min(g[KEyeSize] * 1.12f, 1.35f); g[KGillLen] *= .75f; g[KAge] = 0; g[KBitten] = 0; g[KSnout] *= .85f; }
        r = b.R(Faces.Gene.Tint);
        b.Skin = r.Of(KaijinSkin);
        var gill = r.Of(KaijinGill);
        r = b.R(Faces.Gene.Hue);
        var cloth = r.Of(KaijinCloth);
        b.EyeColour = r.Of(KaijinEyes);
        var mark = (int)g[KMark] switch { 4 => KaijinMark[2], 5 => KaijinMark[3], _ => r.Of(KaijinMark[..2]) };
        g[KRing] = b.EyeColour.Name == "beady black" ? 0 : 1;
        int wear = (int)g[KWear];
        uint metal = wear switch { 3 => 0x5fae8a, 4 => 0xf07860, _ => 0xe0b040 }; // jade, coral, gold
        b.Col[0] = b.Skin.Rgb; b.Col[1] = gill.Rgb; b.Col[2] = metal; b.Col[3] = cloth.Rgb; b.Col[4] = b.EyeColour.Rgb; b.Col[5] = mark.Rgb;
        int gills = (int)g[KGills];
        string shape = gills switch { 1 => "short", 2 => "fanned", 3 => "swept", 4 => "curled", 5 => "drooping", 6 => "frilly", _ => "feathery" };
        b.Extra = new(shape, shape);
        b.Extra2 = new(gill.Name, gill.Name, gill.Rgb);
        b.Hair = new(wear switch { 1 => "pearl", 2 => "rings", 3 => "studs", 4 => "beads", _ => "none" }, "");
        b.With.Add($"{(shape == "feathery" ? "long feathery" : shape)} {gill.Name} gills");
        b.With.Add($"{(int)g[KEyes] switch { 1 => "big ", 2 => "sleepy ", 3 => "bright ", _ => "" }}{b.EyeColour.Name} eyes");
        b.With.Add((int)g[KType] switch { 2 => "a flat head", 3 => "a long snout", _ => "" });
        b.With.Add((int)g[KMouth] == 1 ? "a wide grin" : "");
        b.With.Add(wear switch { 1 => "a pearl on the brow", 2 => "gold rings in the gills", 3 => "jade studs along the brow", 4 => "coral beads", _ => "" });
        b.Marks.Add((int)g[KMark] switch { 1 => "speckled", 2 => "dappled with spots", 3 => "patched like a mosaic", 4 => "pale-chinned", 5 => "flecked with gold", _ => "" });
        if (g[KBitten] > .5f) b.Marks.Add("a gill frond bitten short");
    }

    // =================================================================================================================
    // The folk: homunculi (vat-born clay), pips (bright beans with one big eye), kani (little crabs).
    // =================================================================================================================

    public const int HHeadW = 0, HHeadH = 1, HLump = 2, HBrow = 3, HNoseLen = 4, HNose = 5, HMouth = 6, HEyeSize = 7, HEyeSpace = 8, HEars = 9,
        HCracks = 10, HPrints = 11, HTuft = 12, HRune = 13, HDrape = 14, HJaw = 15, HEyeTilt = 16;

    private static readonly FaceTrait[] Clay =
        [T(0xb07a55, "terracotta"), T(0x8a6a50, "mud-brown"), T(0xc9a27a, "ochre"), T(0x6e5a4a, "dark loam"), T(0xa89080, "grey clay"), T(0x9a5a40, "red clay")];
    private static readonly FaceTrait[] Ember = [T(0xff8a30, "ember"), T(0xffb040, "amber"), T(0xff5a2a, "red-hot"), T(0xffd070, "gold"), T(0x7fe0ff, "blue-fire")];

    private static void Homunculi(Build b)
    {
        var g = b.G;
        var r = b.R(Faces.Gene.Skull);
        g[HHeadW] = r.N(.9f, 1.15f); g[HHeadH] = r.N(.9f, 1.1f); g[HLump] = r.U(.2f, 1); g[HJaw] = r.N(.85f, 1.2f);
        r = b.R(Faces.Gene.Eyes);
        g[HEyeSize] = r.U(.8f, 1.25f); g[HEyeSpace] = r.N(.9f, 1.12f); g[HEyeTilt] = r.N(-.8f, .8f);
        r = b.R(Faces.Gene.Nose);
        g[HBrow] = r.U(0, 1); g[HNoseLen] = r.U(.3f, 1.3f); g[HNose] = r.Pick(3, 2, 1);
        r = b.R(Faces.Gene.Beard);
        g[HMouth] = r.Pick(3, 2, 1, 1);
        r = b.R(Faces.Gene.Brows);
        g[HEars] = r.Pick(2, 2, 1);
        r = b.R(Faces.Gene.Hair);
        g[HTuft] = r.Pick(4, 1, 1);
        r = b.R(Faces.Gene.Marks);
        g[HCracks] = r.Next() < .5f ? 0 : r.U(.3f, 1); g[HPrints] = r.U(0, 1); g[HRune] = r.Yes(.3f); g[HDrape] = r.Pick(2, 1);
        r = b.R(Faces.Gene.Tint);
        b.Skin = r.Of(Clay);
        b.HairColour = r.Of(Ember);
        b.EyeColour = b.HairColour;
        b.Col[0] = b.Skin.Rgb; b.Col[1] = b.HairColour.Rgb; b.Col[2] = 0x8a7a5a; b.Col[3] = 0x7a6a4a; b.Col[4] = b.HairColour.Rgb; b.Col[5] = 0x5a7a3a; // (moss and sprouts)
        b.With.Add($"{b.HairColour.Name} eyes");
        b.With.Add((int)g[HMouth] == 0 ? "a stitched mouth" : (int)g[HMouth] == 2 ? "a gaping mouth" : "");
        b.With.Add((int)g[HTuft] switch { 1 => "a sprout on its crown", 2 => "moss on its head", _ => "" });
        b.With.Add((int)g[HEars] == 2 ? "handle ears" : "");
        b.Marks.Add(g[HCracks] > .5f ? "cracked from the kiln" : "");
        b.Marks.Add(g[HPrints] > .7f ? "its maker's thumbprints on it" : "");
        b.Marks.Add(g[HRune] > .5f ? "a rune of quickening on the brow" : "");
    }

    public const int PWidth = 0, PHeight = 1, PLean = 2, PEyeSize = 3, PEyeY = 4, PLid = 5, PSmile = 6, PMouth = 7, PAntLen = 8, PAntBend = 9,
        PBulb = 10, PSpots = 11, PBlush = 12, PSprout = 13;

    private static readonly FaceTrait[] PipSkin =
    [
        T(0xf2c84a, "sun-yellow"), T(0x7fd07a, "leaf-green"), T(0xf08a5a, "orange"), T(0x6ab0e8, "sky-blue"), T(0xe87ab0, "pink"),
        T(0xb08ae8, "violet"), T(0xf0e6c8, "cream"),
    ];
    private static readonly FaceTrait[] PipIris = [T(0x3a8ad8, "blue"), T(0x5ab04a, "green"), T(0xc07a2a, "amber"), T(0x8a4ab0, "violet"), T(0x2a2a30, "black")];

    private static void Pips(Build b)
    {
        var g = b.G;
        var r = b.R(Faces.Gene.Skull);
        g[PWidth] = r.N(.88f, 1.15f); g[PHeight] = r.N(.9f, 1.12f); g[PLean] = r.N(-1, 1);
        r = b.R(Faces.Gene.Eyes);
        g[PEyeSize] = r.U(.85f, 1.25f); g[PEyeY] = r.N(-.5f, .5f); g[PLid] = r.N(0, .7f);
        r = b.R(Faces.Gene.Nose);
        g[PSmile] = r.N(-.3f, 1); g[PMouth] = r.Pick(4, 2, 1, 1);
        r = b.R(Faces.Gene.Brows);
        g[PAntLen] = r.U(.6f, 1.3f); g[PAntBend] = r.N(-1, 1); g[PBulb] = r.U(.8f, 1.3f);
        r = b.R(Faces.Gene.Marks);
        g[PSpots] = r.Pick(3, 2, 2, 1); g[PBlush] = r.U(0, 1);
        r = b.R(Faces.Gene.Hair);
        g[PSprout] = r.Pick(5, 1, 1);
        r = b.R(Faces.Gene.Tint);
        b.Skin = r.Of(PipSkin);
        b.HairColour = r.Of(AlienGlow);
        r = b.R(Faces.Gene.Hue);
        b.EyeColour = r.Of(PipIris);
        b.Col[0] = b.Skin.Rgb; b.Col[1] = b.HairColour.Rgb; b.Col[2] = 0xc8d0d8; b.Col[3] = 0x5a6a7a; b.Col[4] = b.EyeColour.Rgb; b.Col[5] = 0xf0f0e8;
        b.With.Add($"one big {b.EyeColour.Name} eye");
        b.With.Add($"an antenna glowing {b.HairColour.Name}");
        b.With.Add((int)g[PSprout] switch { 1 => "a leaf sprouting on top", 2 => "a second antenna", _ => "" });
        b.Marks.Add((int)g[PSpots] switch { 1 => "spotted", 2 => "pale-bellied", 3 => "striped", _ => "" });
    }

    public const int CShellW = 0, CShellH = 1, CSpikes = 2, CStalk = 3, CEyeSize = 4, CClaw = 5, CRaise = 6, CFiddler = 7, CPattern = 8,
        CBarnacles = 9, CFringe = 10, CBristles = 11;

    private static readonly FaceTrait[] Shell =
    [
        T(0xd8503a, "red"), T(0xe0803a, "orange"), T(0x4a7ab0, "blue"), T(0x6a8a4a, "green"), T(0x8a5a8a, "purple"), T(0xc8a070, "sand"),
        T(0x3a3a44, "black"),
    ];

    private static void Kani(Build b)
    {
        var g = b.G;
        var r = b.R(Faces.Gene.Skull);
        g[CShellW] = r.N(.88f, 1.15f); g[CShellH] = r.N(.85f, 1.15f); g[CSpikes] = r.U(0, 1);
        r = b.R(Faces.Gene.Eyes);
        g[CStalk] = r.U(.6f, 1.3f); g[CEyeSize] = r.U(.85f, 1.25f);
        r = b.R(Faces.Gene.Beard);
        g[CClaw] = r.U(.85f, 1.25f); g[CRaise] = r.U(0, 1); g[CFiddler] = r.Next() < .25f ? r.U(-1, 1) : 0;
        r = b.R(Faces.Gene.Marks);
        g[CPattern] = r.Pick(3, 2, 1, 1); g[CBarnacles] = r.Yes(.25f);
        r = b.R(Faces.Gene.Nose);
        g[CFringe] = r.U(0, 1); g[CBristles] = r.U(0, 1);
        r = b.R(Faces.Gene.Tint);
        b.Skin = r.Of(Shell);
        b.Col[0] = b.Skin.Rgb; b.Col[1] = 0x3a2a24; b.Col[2] = 0xe8e0d0; b.Col[3] = 0x5a4a3a; b.Col[4] = 0x101014; b.Col[5] = 0x2a2026;
        b.With.Add(MathF.Abs(g[CFiddler]) > .5f ? "one great claw" : g[CClaw] > 1.15f ? "big claws" : "");
        b.With.Add(g[CStalk] > 1.15f ? "tall eye stalks" : "");
        b.Marks.Add((int)g[CPattern] switch { 1 => "spotted", 2 => "banded", 3 => "mottled", _ => "" });
        if (g[CBarnacles] > .5f) b.Marks.Add("a barnacle or two on its shell");
    }
}
