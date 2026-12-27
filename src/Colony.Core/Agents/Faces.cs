using System;
using System.Text;

namespace Colony.Core.Agents;

/// <summary>
/// Every colonist's face (docs/design/people.md, Faces): skin, hair, eyes, the shape of the head and nose, a dwarf's
/// beard, an alien's antennae, a kaijin's gills. A colonist carries <see cref="Colonist.Genes"/>, 64 bits rolled when it
/// joins (or taken trait by trait from its parents when born) and kept in saves; its look (the race's <c>look</c>: dwarves,
/// aliens, kaijin) reads those bits through that look's tables, so the same genes are a face in any race (a colony
/// switched in dev mode keeps its people, drawn anew). Presentation only: the simulation decides nothing by a face.
/// <para>Views read the big things (skin, hair and beard, gills) for the 3D figures; Inspect draws the whole face as a
/// brushstroke-ASCII portrait (the game's TexArt.FaceSketch); <see cref="Face.Describe"/> says it in words.</para>
/// </summary>
public static class Faces
{
    /// <summary>The traits the genes hold, each a field of bits.</summary>
    internal enum Gene { Sex, Skin, HairColour, EyeColour, Head, Eyes, Brows, Nose, Mouth, Hair, Beard, Moustache, Mark, Ears, Extra, Extra2 }

    private static readonly (int At, int Bits)[] Fields =
        [(0, 1), (1, 5), (6, 5), (11, 5), (16, 4), (20, 4), (24, 4), (28, 4), (32, 4), (36, 5), (41, 5), (46, 4), (50, 4), (54, 2), (56, 4), (60, 4)];

    internal static int Get(ulong genes, Gene g)
    {
        var (at, bits) = Fields[(int)g];
        return (int)((genes >> at) & ((1UL << bits) - 1));
    }

    /// <summary>A trait's share of its field (0..1): how far through the field's values it falls.</summary>
    /// <summary>Whether these genes make a woman (or a girl): weddings and births go by it.</summary>
    public static bool IsFemale(ulong genes) => Get(genes, Gene.Sex) == 1;

    internal static float Share(ulong genes, Gene g) => (Get(genes, g) + 0.5f) / (1 << Fields[(int)g].Bits);

    /// <summary>A well-mixed 64-bit value from three numbers (splitmix64): deterministic on every machine.</summary>
    public static ulong Mix(long a, long b, long c)
    {
        unchecked
        {
            ulong z = (ulong)a * 0x9E3779B97F4A7C15UL ^ (ulong)b * 0xBF58476D1CE4E5B9UL ^ (ulong)c * 0x94D049BB133111EBUL;
            z += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    /// <summary>Fresh genes for someone who joins (a founder, a settler, a captive): a hash of who and when.</summary>
    public static ulong Roll(long salt, int id, long tick) => Mix(salt, id + 0x51ED, tick);

    /// <summary>A child's genes: each trait from its mother or its father (an even chance), now and then one of its own.</summary>
    public static ulong Inherit(ulong mother, ulong father, ulong salt)
    {
        ulong pick = Mix((long)salt, 7, 11), fresh = Mix((long)salt, 13, 17), chance = Mix((long)salt, 19, 23);
        ulong child = 0;
        for (int f = 0; f < Fields.Length; f++)
        {
            var (at, bits) = Fields[f];
            ulong mask = ((1UL << bits) - 1) << at;
            ulong from = (pick >> f & 1) == 0 ? mother : father;
            if ((chance >> (f * 4) & 15) == 0) from = fresh; // 1 in 16: its own
            if (f == (int)Gene.Sex) from = fresh; // a child is a son or a daughter at even odds, whoever its parents
            child |= from & mask;
        }
        return child;
    }

    /// <summary>The face genes make in a look ("dwarves", "aliens", "kaijin"; any other draws as dwarves).</summary>
    public static Face Of(ulong genes, string look, bool child = false) => new(genes, Kit.For(look), child);

    /// <summary>A colonist's face, in the look of the race it is drawn as: its colony's, a captive its own people's.</summary>
    public static Face Of(ColonySim sim, Colonist c) => Of(c.Genes, Industry.Catalog.Race(RaceOf(sim, c)).Look, c.IsChild);

    /// <summary>The race a colonist is drawn as: its colony's, a captive its own people's.</summary>
    public static int RaceOf(ColonySim sim, Colonist c)
    {
        int faction = c.IsCaptive && (uint)c.CaptiveFrom < (uint)sim.Factions.Count ? c.CaptiveFrom : c.Faction;
        return (uint)faction < (uint)sim.Factions.Count ? sim.Factions[faction].Race : 0;
    }
}

/// <summary>One choice of a trait: its id (what the portrait and the 3D figures draw by), its name in words, a colour
/// where it has one (0xRRGGBB), and how common it is.</summary>
public sealed record FaceTrait(string Id, string Name, uint Rgb = 0, int Weight = 1);

/// <summary>A look's tables: the traits its genes choose from.</summary>
internal sealed class Kit
{
    public required string Look;
    public required FaceTrait[] Skin, HairColour, EyeColour, Head, Eyes, Brows, Nose, Mouth, Hair, HairFemale, Beard, Moustache, Mark, Ears, Extra, Extra2;

    public static Kit For(string look) => look switch
    {
        "aliens" => Aliens,
        "kaijin" => Kaijin,
        _ => Dwarves,
    };

    /// <summary>The trait a share (0..1) falls on, by weight.</summary>
    public static FaceTrait Pick(FaceTrait[] options, float share)
    {
        int total = 0;
        foreach (var t in options) total += t.Weight;
        float at = share * total;
        foreach (var t in options)
        {
            if (at < t.Weight) return t;
            at -= t.Weight;
        }
        return options[^1];
    }

    private static readonly FaceTrait None = new("none", "");

    // ---- Dwarves: mage-smiths of the mountain halls ------------------------------------------------------------

    public static readonly Kit Dwarves = new()
    {
        Look = "dwarves",
        Skin =
        [
            new("porcelain", "pale", 0xf3d9c6, 2), new("rosy", "rosy", 0xefbfa4, 3), new("ruddy", "ruddy", 0xd9937a, 3),
            new("tan", "tanned", 0xc88f63, 3), new("olive", "olive", 0xae8a5f, 2), new("bronze", "bronze", 0x9c6842, 2),
            new("umber", "umber", 0x77492e, 2), new("deep", "dark", 0x573422, 2), new("ashen", "stone-grey", 0xa89d95, 1),
            new("slate", "slate-blue", 0x8d96a3, 1),
        ],
        HairColour =
        [
            new("jet", "jet-black", 0x1f1a18, 3), new("dark", "dark brown", 0x45301f, 3), new("chestnut", "chestnut", 0x6e3f21, 3),
            new("auburn", "auburn", 0x8e381f, 2), new("ginger", "ginger", 0xc6612a, 3), new("copper", "copper", 0xb04f25, 2),
            new("strawberry", "strawberry-blond", 0xd68f5e, 1), new("golden", "golden", 0xd9b062, 2), new("flaxen", "flaxen", 0xe6d29b, 1),
            new("ash", "ash-blond", 0xaea186, 1), new("iron", "iron-grey", 0x8d8b87, 2), new("snow", "snow-white", 0xece8e0, 1),
        ],
        EyeColour =
        [
            new("brown", "brown", 0x7a4a26, 4), new("dark", "dark", 0x3d2818, 3), new("hazel", "hazel", 0x9a8038, 2),
            new("green", "green", 0x4f9a4c, 2), new("blue", "blue", 0x4a7cc4, 2), new("grey", "grey", 0x8c96a0, 2),
            new("amber", "amber", 0xd09228, 1), new("violet", "violet", 0xa05ad8, 1), new("ice", "ice-blue", 0x9fd4ee, 1),
        ],
        Head = [new("round", "round"), new("square", "square"), new("long", "long"), new("broad", "broad")],
        Eyes = [new("round", "", 0, 3), new("deep", "deep-set", 0, 2), new("wide", "wide", 0, 1), new("narrow", "narrow", 0, 2), new("heavy", "heavy-lidded", 0, 1)],
        Brows = [new("bushy", "bushy brows", 0, 4), new("thin", "", 0, 2), new("arched", "", 0, 1), new("knit", "a scowl", 0, 1), new("unibrow", "one great brow", 0, 1)],
        Nose =
        [
            new("bulbous", "a bulbous nose", 0, 3), new("hooked", "a hooked nose", 0, 2), new("broad", "a broad nose", 0, 2),
            new("button", "a button nose", 0, 1), new("long", "a long nose", 0, 1), new("crooked", "a crooked nose", 0, 1),
        ],
        Mouth = [new("set", "", 0, 3), new("smile", "", 0, 3), new("frown", "", 0, 2), new("grin", "", 0, 1), new("gap", "a gap-toothed grin", 0, 1)],
        Hair =
        [
            new("bald", "bald", 0, 3), new("receding", "receding", 0, 2), new("crop", "cropped", 0, 2), new("shaggy", "shaggy", 0, 3),
            new("long", "long", 0, 2), new("topknot", "in a topknot", 0, 1), new("mane", "a wild mane", 0, 1),
        ],
        HairFemale =
        [
            new("braids", "in twin braids", 0, 4), new("crown", "in a crown braid", 0, 2), new("bun", "in a bun", 0, 2),
            new("long", "long and loose", 0, 2), new("side", "in a side braid", 0, 1), new("crop", "cropped short", 0, 1),
        ],
        // Beards say themselves with {0} for the hair's colour.
        Beard =
        [
            new("full", "a full {0} beard", 0, 4), new("long", "a belt-long {0} beard", 0, 2), new("forked", "a forked {0} beard", 0, 3),
            new("braids", "a {0} beard in twin braids", 0, 3), new("braid", "a braided {0} beard", 0, 2), new("bushy", "a bushy {0} beard", 0, 3),
            new("spade", "a {0} spade beard", 0, 2), new("chops", "{0} mutton chops", 0, 1), new("goatee", "a {0} goatee", 0, 1),
            new("short", "a short {0} beard", 0, 2), new("clean", "", 0, 1),
        ],
        Moustache =
        [
            new("none", "", 0, 3), new("walrus", "a walrus moustache", 0, 3), new("handlebar", "a handlebar moustache", 0, 2),
            new("thin", "", 0, 1), new("droop", "a drooping moustache", 0, 2),
        ],
        Mark =
        [
            new("none", "", 0, 9), new("freckles", "freckled"), new("scar-eye", "a scar across one eye"), new("scar-cheek", "a scarred cheek"),
            new("rosy", "rosy-cheeked", 0, 2), new("mole", "a mole on the cheek"), new("soot", "soot-smudged from the forge"),
            new("rune", "a rune inked on the brow, faintly glowing"),
        ],
        Ears = [new("small", ""), new("round", ""), new("big", "jug ears"), new("pointed", "pointed ears")],
        Extra = [None],
        Extra2 = [None],
    };

    // ---- Aliens: the sky people, stranded from the stars --------------------------------------------------------

    public static readonly Kit Aliens = new()
    {
        Look = "aliens",
        Skin =
        [
            new("sage", "sage-green", 0x8fbe7a, 3), new("lime", "lime-green", 0x9fd46b, 2), new("moss", "moss-green", 0x5f9659, 2),
            new("jade", "jade", 0x52aa8c, 1), new("ash", "ash-grey", 0xa3a7ab, 3), new("storm", "storm-grey", 0x7c838a, 2),
            new("pale", "pale grey", 0xc8ccd0, 2), new("rose", "rose-pink", 0xf1a9c0, 3), new("coral", "coral-pink", 0xe98aa6, 2),
            new("peach", "peach", 0xf2b29c, 1), new("lavender", "lavender", 0x9b8ce6, 2), new("sky", "sky-blue", 0x84afe4, 1),
        ],
        // An alien's "hair colour" is the glow of its crest stone and antennae.
        HairColour =
        [
            new("cyan", "cyan", 0x6fe8ff, 4), new("magenta", "magenta", 0xff6fd8, 2), new("gold", "gold", 0xffd25a, 2),
            new("green", "green", 0x7dff8f, 2), new("violet", "violet", 0xb68cff, 2), new("white", "white", 0xf0f4ff, 1),
        ],
        EyeColour =
        [
            new("black", "black", 0x0d1119, 7), new("night", "midnight-blue", 0x1b2747, 2), new("red", "red", 0x95162a, 1),
            new("amber", "amber", 0xc88a1e, 1), new("cyan", "cyan", 0x2fb8cc, 1), new("violet", "violet", 0x6a3aa8, 1),
            new("emerald", "emerald", 0x1f9055, 1), new("milk", "milk-white", 0xd8dde2, 1),
        ],
        Head =
        [
            new("dome", "a domed head", 0, 4), new("tall", "a tall domed head", 0, 2), new("bulb", "a bulbous head", 0, 2),
            new("heart", "a heart-shaped head", 0, 2), new("lobed", "a lobed head", 0, 1),
        ],
        Eyes =
        [
            new("almond", "great almond", 0, 5), new("huge", "huge wraparound", 0, 2), new("round", "round", 0, 2),
            new("slit", "narrow", 0, 1), new("small", "small", 0, 1), new("three", "three", 0, 1),
        ],
        Brows = [new("none", "", 0, 4), new("ridge", "a heavy brow ridge", 0, 1)],
        Nose = [new("slits", "", 0, 4), new("bump", "", 0, 2), new("none", "", 0, 1)],
        Mouth = [new("line", "", 0, 4), new("small", "", 0, 2), new("smile", "", 0, 2), new("none", "", 0, 1)],
        Hair = [new("bald", "", 0, 10), new("filaments", "trailing filaments", 0, 1), new("frill", "a frill down the crown", 0, 1)],
        HairFemale = [new("bald", "", 0, 10), new("filaments", "trailing filaments", 0, 1), new("frill", "a frill down the crown", 0, 1)],
        Beard = [None],
        Moustache = [None],
        Mark =
        [
            new("none", "", 0, 5), new("spots", "spotted", 0, 2), new("stripes", "cheek stripes", 0, 1), new("freckles", "pale-freckled", 0, 1),
            new("mottled", "mottled", 0, 1), new("veins", "faint veins on the crown", 0, 1),
        ],
        Ears = [new("none", ""), new("holes", ""), new("none", ""), new("fins", "ear fins")],
        Extra =
        [
            new("none", "", 0, 4), new("antennae", "two antennae", 0, 3), new("antenna", "an antenna", 0, 1),
            new("crest", "a crest ridge", 0, 2), new("bumps", "a crown of bumps", 0, 1),
        ],
        Extra2 = [new("none", "", 0, 3), new("gem", "a glowing crest stone", 0, 3)],
    };

    // ---- Kaijin: axolotl-folk of the drowned courts --------------------------------------------------------------

    public static readonly Kit Kaijin = new()
    {
        Look = "kaijin",
        Skin =
        [
            new("leucistic", "pale pink", 0xf6d9dd, 3), new("pink", "pink", 0xf0abba, 3), new("wild", "wild olive", 0x737e4b, 2),
            new("brown", "mud-brown", 0x5d4c35, 2), new("melanoid", "inky black", 0x34343c, 2), new("golden", "golden", 0xf0cf6c, 2),
            new("copper", "copper", 0xc78a5c, 1), new("lavender", "silver-lavender", 0xb3aacb, 1), new("mint", "glowing mint", 0xa8e6c2, 1),
            new("blue", "deep blue", 0x6d8bbb, 1),
        ],
        HairColour = [None], // (no hair: see the gills)
        EyeColour =
        [
            new("black", "beady black", 0x101014, 5), new("gold", "gold-ringed", 0xe8b840, 3), new("ruby", "ruby", 0xc8303c, 2),
            new("silver", "silver", 0xc8ccd4, 1),
        ],
        Head =
        [
            new("broad", "a broad head", 0, 3), new("round", "a round head", 0, 2), new("flat", "a flat head", 0, 2), new("snout", "a long snout", 0, 1),
        ],
        Eyes = [new("beady", "", 0, 4), new("big", "", 0, 2), new("sleepy", "sleepy", 0, 1), new("bright", "bright", 0, 1)],
        Brows = [None],
        Nose = [new("dots", "", 0, 1)],
        Mouth = [new("smile", "", 0, 4), new("grin", "a wide grin", 0, 2), new("small", "", 0, 1), new("open", "", 0, 1), new("flat", "", 0, 1)],
        // A kaijin's "hair" is what it wears on its head.
        Hair =
        [
            new("none", "", 0, 6), new("pearl", "a pearl on the brow", 0, 2), new("rings", "gold rings in the gills", 0, 1),
            new("circlet", "a jade circlet", 0, 1), new("beads", "coral beads", 0, 1),
        ],
        HairFemale =
        [
            new("none", "", 0, 6), new("pearl", "a pearl on the brow", 0, 2), new("rings", "gold rings in the gills", 0, 1),
            new("circlet", "a jade circlet", 0, 1), new("beads", "coral beads", 0, 1),
        ],
        Beard = [None],
        Moustache = [None],
        Mark =
        [
            new("none", "", 0, 4), new("speckled", "speckled", 0, 2), new("spots", "dappled with spots", 0, 2), new("mosaic", "patched like a mosaic", 0, 1),
            new("chin", "pale-chinned", 0, 1), new("flecks", "flecked with gold", 0, 1),
        ],
        Ears = [None],
        // Gills: three fronds each side, their shape and their colour.
        Extra =
        [
            new("feathery", "long feathery", 0, 3), new("short", "short", 0, 2), new("fanned", "fanned", 0, 2), new("swept", "swept-back", 0, 2),
            new("curled", "curled", 0, 1), new("drooping", "drooping", 0, 1), new("frilly", "frilly", 0, 1),
        ],
        Extra2 =
        [
            new("crimson", "crimson", 0xd8404c, 4), new("pink", "pink", 0xf27c94, 3), new("magenta", "magenta", 0xc8449a, 2),
            new("purple", "purple", 0x83429a, 1), new("coral", "coral", 0xf2835e, 2), new("dusk", "dusky", 0x5a3440, 1), new("gold", "gold", 0xe4b444, 1),
        ],
    };
}

/// <summary>
/// A face: the traits a colonist's genes choose in its look (<see cref="Faces.Of(ulong, string, bool)"/>). A child has no
/// beard yet. Traits a look has no use for are "none".
/// </summary>
public readonly struct Face
{
    internal readonly Kit Kit;
    public readonly ulong Genes;
    public readonly bool Female, Child;
    public readonly FaceTrait Skin, HairColour, EyeColour, Head, Eyes, Brows, Nose, Mouth, Hair, Beard, Moustache, Mark, Ears, Extra, Extra2;

    internal Face(ulong genes, Kit kit, bool child)
    {
        Kit = kit;
        Genes = genes;
        Child = child;
        Female = Faces.Get(genes, Faces.Gene.Sex) == 1;
        FaceTrait P(FaceTrait[] options, Faces.Gene g) => Kit.Pick(options, Faces.Share(genes, g));
        Skin = P(kit.Skin, Faces.Gene.Skin);
        HairColour = P(kit.HairColour, Faces.Gene.HairColour);
        EyeColour = P(kit.EyeColour, Faces.Gene.EyeColour);
        Head = P(kit.Head, Faces.Gene.Head);
        Eyes = P(kit.Eyes, Faces.Gene.Eyes);
        Brows = P(kit.Brows, Faces.Gene.Brows);
        Nose = P(kit.Nose, Faces.Gene.Nose);
        Mouth = P(kit.Mouth, Faces.Gene.Mouth);
        Hair = P(Female ? kit.HairFemale : kit.Hair, Faces.Gene.Hair);
        bool beardless = Female || child;
        Beard = !beardless ? P(kit.Beard, Faces.Gene.Beard) : Array.Find(kit.Beard, t => t.Id == "clean") ?? kit.Beard[0];
        Moustache = beardless ? kit.Moustache[0] : P(kit.Moustache, Faces.Gene.Moustache);
        Mark = P(kit.Mark, Faces.Gene.Mark);
        Ears = P(kit.Ears, Faces.Gene.Ears);
        Extra = P(kit.Extra, Faces.Gene.Extra);
        Extra2 = P(kit.Extra2, Faces.Gene.Extra2);
    }

    public string Look => Kit.Look;
    public bool Dwarf => Kit.Look == "dwarves";
    public bool Alien => Kit.Look == "aliens";
    public bool Kaijin => Kit.Look == "kaijin";

    /// <summary>A dwarf's beard worth drawing (a man grown; not clean-shaven).</summary>
    public bool Bearded => Dwarf && Beard.Id is not ("clean" or "none");

    /// <summary>The face in a sentence: "A ruddy dwarf with a forked ginger beard, a hooked nose and grey eyes; freckled."
    /// <paramref name="noun"/> is one of the race's colonists ("dwarf", "alien", "kaijin").</summary>
    public string Describe(string noun)
    {
        var sb = new StringBuilder();
        var with = new System.Collections.Generic.List<string>();
        string sex = Child ? (Female ? "girl" : "boy") : Female ? "woman" : "man";
        if (Dwarf)
        {
            sb.Append($"A {Skin.Name} {noun.ToLowerInvariant()} {sex}");
            if (Bearded) with.Add(string.Format(Beard.Name, HairColour.Name));
            if (Moustache.Name.Length > 0) with.Add(Moustache.Name);
            if (Hair.Id == "bald") with.Add("a bald head");
            else if (Hair.Id == "mane") with.Add($"a wild {HairColour.Name} mane");
            else if (Female || Hair.Name.StartsWith("in ")) with.Add($"{HairColour.Name} hair{(Hair.Name.Contains(" and ") ? ", " : " ")}{Hair.Name}");
            else with.Add($"{Hair.Name} {HairColour.Name} hair");
            with.Add(Nose.Name);
            with.Add($"{(Eyes.Name.Length > 0 ? Eyes.Name + " " : "")}{EyeColour.Name} eyes");
            if (Brows.Name.Length > 0) with.Add(Brows.Name);
            if (Ears.Name.Length > 0) with.Add(Ears.Name);
            if (Mouth.Name.Length > 0) with.Add(Mouth.Name);
        }
        else if (Alien)
        {
            sb.Append($"A {Skin.Name} {noun.ToLowerInvariant()}");
            with.Add(Head.Name);
            with.Add($"{(Eyes.Id == "three" ? "three" : Eyes.Name)} {EyeColour.Name} eyes");
            if (Extra.Name.Length > 0) with.Add(Extra.Name + (Extra.Id.StartsWith("antenna") ? $" glowing {HairColour.Name}" : ""));
            if (Extra2.Id == "gem") with.Add($"a {HairColour.Name} crest stone");
            if (Hair.Name.Length > 0) with.Add(Hair.Name);
            if (Brows.Name.Length > 0) with.Add(Brows.Name);
            if (Ears.Name.Length > 0) with.Add(Ears.Name);
        }
        else
        {
            sb.Append($"A {Skin.Name} {noun.ToLowerInvariant()}");
            with.Add($"{Extra.Name} {Extra2.Name} gills");
            with.Add($"{(Eyes.Name.Length > 0 ? Eyes.Name + " " : "")}{EyeColour.Name} eyes");
            if (Head.Id is "snout" or "flat") with.Add(Head.Name);
            if (Mouth.Name.Length > 0) with.Add(Mouth.Name);
            if (Hair.Name.Length > 0) with.Add(Hair.Name);
        }
        with.RemoveAll(s => s.Length == 0);
        if (with.Count > 0)
        {
            sb.Append(" with ");
            for (int i = 0; i < with.Count; i++)
                sb.Append(i == 0 ? "" : i == with.Count - 1 ? " and " : ", ").Append(with[i]);
        }
        if (Mark.Name.Length > 0) sb.Append("; ").Append(Mark.Name);
        string s = sb.Append('.').ToString();
        return System.Text.RegularExpressions.Regex.Replace(s, @"\b([Aa]) ([aeiou])", "$1n $2"); // a/an
    }
}
