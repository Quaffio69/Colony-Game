using System;
using System.Collections.Generic;
using System.Text;

namespace Colony.Core.Agents;

/// <summary>
/// Every colonist's face (docs/design/people.md, Faces). A colonist carries <see cref="Colonist.Genes"/>, 64 bits rolled
/// when it joins (or taken group by group from its parents when born) and kept in saves. A face is those bits read through
/// its look (<see cref="FaceLooks"/>: dwarves, aliens, kaijin and their folk, homunculi, pips and kani): each group of bits
/// seeds the draws of one part of the face (the skull, the eyes, the nose, the hair, the beard...), so a child that takes
/// its father's nose group has his nose, made a little finer if she is a daughter. What comes out is the numbers a portrait
/// is raymarched from (<see cref="Face.G"/>, the head shader's slots), its six colours, and a few named traits the 3D
/// figures draw by and <see cref="Face.Describe"/> says. Presentation only: the simulation decides nothing by a face but
/// its sex (weddings, births).
/// </summary>
public static class Faces
{
    /// <summary>The groups of bits: the sex, then nine groups of seven, each seeding one part of the face.</summary>
    internal enum Gene { Sex, Tint, Hue, Skull, Eyes, Nose, Brows, Hair, Beard, Marks }

    private static readonly (int At, int Bits)[] Fields =
        [(0, 1), (1, 7), (8, 7), (15, 7), (22, 7), (29, 7), (36, 7), (43, 7), (50, 7), (57, 7)];

    internal static int Get(ulong genes, Gene g)
    {
        var (at, bits) = Fields[(int)g];
        return (int)((genes >> at) & ((1UL << bits) - 1));
    }

    /// <summary>Whether these genes make a woman (or a girl): weddings and births go by it.</summary>
    public static bool IsFemale(ulong genes) => Get(genes, Gene.Sex) == 1;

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

    /// <summary>A child's genes: each group from its mother or its father (an even chance), now and then one of its own.</summary>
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

    /// <summary>The seed of a group's draws (the same group, the same draws, in any look).</summary>
    internal static uint Seed(ulong genes, Gene g) => (uint)Mix(Get(genes, g), (long)g * 0x9E37 + 0xFACE, 0x5EED);

    /// <summary>The face genes make in a look ("dwarves", "aliens", "kaijin", "homunculi", "pips", "kani"; any other
    /// draws as dwarves).</summary>
    public static Face Of(ulong genes, string look, bool child = false) => FaceLooks.Make(genes, look, child);

    /// <summary>A colonist's face, in the look of the race it is drawn as (its colony's, a captive its own people's);
    /// folk (porters, levies) in their folk's look.</summary>
    public static Face Of(ColonySim sim, Colonist c)
    {
        string look = Industry.Catalog.Race(RaceOf(sim, c)).Look;
        return Of(c.Genes, c.IsFolk ? FaceLooks.FolkOf(look) : look, c.IsChild);
    }

    /// <summary>The race a colonist is drawn as: its colony's, a captive its own people's.</summary>
    public static int RaceOf(ColonySim sim, Colonist c)
    {
        int faction = c.IsCaptive && (uint)c.CaptiveFrom < (uint)sim.Factions.Count ? c.CaptiveFrom : c.Faction;
        return (uint)faction < (uint)sim.Factions.Count ? sim.Factions[faction].Race : 0;
    }
}

/// <summary>One choice of a trait: its id (what the 3D figures draw by), its name in words, a colour where it has one
/// (0xRRGGBB).</summary>
public sealed record FaceTrait(string Id, string Name, uint Rgb = 0);

/// <summary>
/// A face: what a colonist's genes make in its look (<see cref="Faces.Of(ulong, string, bool)"/>). <see cref="G"/> is the
/// numbers its head is raymarched from (each look's own slots: <see cref="FaceLooks"/>), <see cref="Colours"/> its six
/// colours (skin, hair, metal, cloth, iris, mark; a look reads them its own way: an alien's "hair" is its glow, a kaijin's
/// its gills). Traits a look has no use for are "none".
/// </summary>
public readonly struct Face
{
    public readonly ulong Genes;
    public readonly bool Female, Child;
    public readonly string Look;
    /// <summary>The head's numbers, in the look's slots.</summary>
    public readonly float[] G;
    /// <summary>Skin, hair, metal, cloth, iris, mark (0xRRGGBB).</summary>
    public readonly uint[] Colours;
    public readonly FaceTrait Skin, HairColour, EyeColour, Hair, Beard, Moustache, Extra, Extra2;
    private readonly string[] _with, _marks;

    internal Face(FaceLooks.Build b)
    {
        Genes = b.Genes;
        Female = b.Female;
        Child = b.Child;
        Look = b.Look;
        G = b.G;
        Colours = b.Col;
        Skin = b.Skin;
        HairColour = b.HairColour;
        EyeColour = b.EyeColour;
        Hair = b.Hair;
        Beard = b.Beard;
        Moustache = b.Moustache;
        Extra = b.Extra;
        Extra2 = b.Extra2;
        _with = b.With.ToArray();
        _marks = b.Marks.ToArray();
    }

    public bool Dwarf => Look == "dwarves";
    public bool Alien => Look == "aliens";
    public bool Kaijin => Look == "kaijin";
    /// <summary>One of the folk (homunculi, pips, kani).</summary>
    public bool Folk => Look is "homunculi" or "pips" or "kani";

    /// <summary>A dwarf's beard worth drawing (on the 3D figure too).</summary>
    public bool Bearded => Dwarf && Beard.Id != "none";

    /// <summary>A key for caches: the same key, the same portrait.</summary>
    public string Key => $"{Look}:{Genes:x16}:{(Child ? 1 : 0)}";

    /// <summary>The face in a sentence: "A ruddy dwarf man with a forked ginger beard, a walrus moustache, cropped brown
    /// hair, a broad nose and blue eyes; a scar over the eye." <paramref name="noun"/> is one of the race's colonists
    /// ("dwarf", "alien", "kaijin") or folk.</summary>
    public string Describe(string noun)
    {
        var sb = new StringBuilder();
        string sex = Folk ? "" : Child ? (Female ? " girl" : " boy") : Female ? " woman" : " man";
        sb.Append($"A {Skin.Name} {noun.ToLowerInvariant()}{sex}");
        var with = new List<string>(_with);
        with.RemoveAll(s => s.Length == 0);
        if (with.Count > 0)
        {
            sb.Append(" with ");
            for (int i = 0; i < with.Count; i++)
                sb.Append(i == 0 ? "" : i == with.Count - 1 ? " and " : ", ").Append(with[i]);
        }
        var marks = new List<string>(_marks);
        marks.RemoveAll(s => s.Length == 0);
        if (marks.Count > 0) sb.Append("; ").Append(string.Join(", ", marks));
        string s = sb.Append('.').ToString();
        return System.Text.RegularExpressions.Regex.Replace(s, @"\b([Aa]) ([aeiou])", "$1n $2"); // a/an
    }
}
