using Colony.Core.Procedural;

namespace Colony.Core.Agents;

/// <summary>
/// Deterministic colonist names, stable for a given seed and index, in a race's style: dwarves get two-syllable
/// dwarvish names ("Thrain", "Bofrik"), aliens names in their own tongue ("Zhal'kiri", "Quorvex").
/// </summary>
public static class NameGenerator
{
    private static readonly string[] Starts =
        ["Bal", "Bof", "Bor", "Dor", "Dur", "Fal", "Gim", "Grim", "Hal", "Hrod", "Kil", "Kor", "Mor", "Nal", "Ori", "Rag", "Thor", "Thra", "Ulf", "Ves", "Yng", "Brun"];
    private static readonly string[] Ends =
        ["a", "ak", "dis", "dur", "grim", "i", "in", "ir", "li", "na", "ok", "rik", "run", "ud", "ur", "wyn"];

    private static readonly string[] AlienStarts =
        ["Zhal", "Quor", "Xi", "Vael", "Ixa", "Thuun", "Oro", "Kesh", "Yzz", "Nyra", "Saq", "Ulu", "Phae", "Zor", "Qeth", "Ilva", "Mox", "Tzi", "Aeo", "Vrel"];
    private static readonly string[] AlienEnds =
        ["vex", "'kiri", "lith", "ra", "on", "'ta", "quel", "ix", "uun", "esh", "'ool", "ari", "zz", "eth", "amo", "'vi"];

    /// <summary>A name in the dwarven style (the default).</summary>
    public static string Generate(int seed, int index) => Generate(0, seed, index);

    /// <summary>A name in a race's style (<see cref="Industry.RaceDef.NameStyle"/>).</summary>
    public static string Generate(int race, int seed, int index)
    {
        bool alien = Industry.Catalog.Race(race).NameStyle == "aliens";
        var starts = alien ? AlienStarts : Starts;
        var ends = alien ? AlienEnds : Ends;
        string s = starts[(int)(Noise.Hash(index, 0, 17, seed) * (starts.Length - 1e-3f))];
        string e = ends[(int)(Noise.Hash(index, 1, 17, seed) * (ends.Length - 1e-3f))];
        return s + e;
    }
}
