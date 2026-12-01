using Colony.Core.Procedural;

namespace Colony.Core.Agents;

/// <summary>
/// Deterministic colonist names, stable for a given seed and index, in a race's style: dwarves get two-syllable
/// dwarvish names ("Thrain", "Bofrik"), robots a call-sign and serial ("Vex-41", "Kobalt-07").
/// </summary>
public static class NameGenerator
{
    private static readonly string[] Starts =
        ["Bal", "Bof", "Bor", "Dor", "Dur", "Fal", "Gim", "Grim", "Hal", "Hrod", "Kil", "Kor", "Mor", "Nal", "Ori", "Rag", "Thor", "Thra", "Ulf", "Ves", "Yng", "Brun"];
    private static readonly string[] Ends =
        ["a", "ak", "dis", "dur", "grim", "i", "in", "ir", "li", "na", "ok", "rik", "run", "ud", "ur", "wyn"];

    private static readonly string[] Calls =
        ["Vex", "Ion", "Kobalt", "Nova", "Arc", "Brix", "Cog", "Dyne", "Echo", "Flux", "Gyro", "Hex", "Iso", "Jolt", "Kel", "Lumen",
         "Mag", "Nix", "Ohm", "Pix", "Quark", "Rho", "Servo", "Tesla", "Volt", "Watt", "Xeno", "Zed"];

    /// <summary>A name in the dwarven style (the default).</summary>
    public static string Generate(int seed, int index) => Generate(0, seed, index);

    /// <summary>A name in a race's style (<see cref="Industry.RaceDef.NameStyle"/>).</summary>
    public static string Generate(int race, int seed, int index)
    {
        if (Industry.Catalog.Race(race).NameStyle == "robots")
        {
            string call = Calls[(int)(Noise.Hash(index, 2, 17, seed) * (Calls.Length - 1e-3f))];
            int serial = (int)(Noise.Hash(index, 3, 17, seed) * 99.999f);
            return $"{call}-{serial:00}";
        }
        string s = Starts[(int)(Noise.Hash(index, 0, 17, seed) * (Starts.Length - 1e-3f))];
        string e = Ends[(int)(Noise.Hash(index, 1, 17, seed) * (Ends.Length - 1e-3f))];
        return s + e;
    }
}
