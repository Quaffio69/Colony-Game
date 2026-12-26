using System.Reflection;
using System.Text.Json;
using Colony.Core.Industry;

namespace Colony.Core.Lore;

/// <summary>
/// A colony's banner: a field tincture, a division, a second tincture and a charge drawn in an ink (indices into
/// <see cref="Heraldry"/>'s lists). The charge is an index into its race's set, so a banner reads the same in any skin:
/// an anvil for dwarves is a star for aliens.
/// </summary>
public readonly record struct Banner(byte Field, byte Division, byte Second, byte Charge, byte Ink)
{
    internal void Write(BinaryWriter w) { w.Write(Field); w.Write(Division); w.Write(Second); w.Write(Charge); w.Write(Ink); }
    internal static Banner Read(BinaryReader r) => new(r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte());
    /// <summary>The banner as one number (the state hash, views that rebuild when it changes).</summary>
    public long Hash() => Field | (long)Division << 8 | (long)Second << 16 | (long)Charge << 24 | (long)Ink << 32;
}

/// <summary>A tincture: a named colour (<see cref="Metal"/>: gold or silver).</summary>
public sealed record Tincture(string Id, string Name, uint Rgb, bool Metal);

/// <summary>A charge in one race's set: its name in a blazon ("an anvil") and its 11 by 11 bitmap.</summary>
public sealed record Charge(string Name, bool[,] Art);

/// <summary>
/// The heraldry every colony and civilization flies, from <c>data/heraldry.json</c> (embedded in Colony.Core): tinctures,
/// divisions (drawn here, by id) and a set of charges per race. A banner is rolled at founding (<see cref="Roll"/>, metal on
/// colour) and a player may redesign theirs (<see cref="Commands.SetBanner"/>). <see cref="Paint"/> says which tincture a
/// point of the shield is; <see cref="Blazon"/> says it in words.
/// </summary>
public static class Heraldry
{
    /// <summary>A charge's bitmap is this many cells a side.</summary>
    public const int ArtSize = 11;

    private sealed class Data
    {
        public required Tincture[] Tinctures;
        public required string[] Divisions, Blazons;
        public required Charge[][] Charges; // [race][charge]
    }

    private static readonly Lazy<Data> D = new(Load);

    public static IReadOnlyList<Tincture> Tinctures => D.Value.Tinctures;
    public static int DivisionCount => D.Value.Divisions.Length;
    public static string DivisionId(int i) => D.Value.Divisions[Math.Clamp(i, 0, D.Value.Divisions.Length - 1)];
    /// <summary>A division as said on its own ("per pale", "a chief", "plain").</summary>
    public static string DivisionName(int i) =>
        D.Value.Blazons[Math.Clamp(i, 0, D.Value.Blazons.Length - 1)].Replace("{field} and {second}", "", StringComparison.Ordinal)
            .Replace("{field}, ", "", StringComparison.Ordinal).Replace(" {second}", "", StringComparison.Ordinal).Replace("{field}", "plain", StringComparison.Ordinal).Trim();
    /// <summary>How many charges each race has (the same for all).</summary>
    public static int ChargeCount => D.Value.Charges[0].Length;
    public static Charge ChargeOf(int race, int charge)
    {
        var set = D.Value.Charges[Math.Clamp(race, 0, D.Value.Charges.Length - 1)];
        return set[Math.Clamp(charge, 0, set.Length - 1)];
    }

    /// <summary>Whether every index of a banner names something (commands check what players send).</summary>
    public static bool Valid(Banner b) =>
        b.Field < Tinctures.Count && b.Second < Tinctures.Count && b.Ink < Tinctures.Count && b.Division < DivisionCount && b.Charge < ChargeCount;

    /// <summary>
    /// A banner rolled from a seed and a faction id: a field, a second tincture of the other kind (metal on colour), a
    /// division (plain a third of the time), a charge and an ink that stands out from the field.
    /// </summary>
    public static Banner Roll(int seed, int faction)
    {
        var t = Tinctures;
        float R(int k) => Procedural.Noise.Hash(faction, k, 4243, seed);
        int[] metals = Enumerable.Range(0, t.Count).Where(i => t[i].Metal).ToArray();
        int[] colours = Enumerable.Range(0, t.Count).Where(i => !t[i].Metal).ToArray();
        static int Pick(int[] from, float roll) => from[Math.Clamp((int)(roll * from.Length), 0, from.Length - 1)];
        bool metalField = R(1) < 0.35f;
        int field = Pick(metalField ? metals : colours, R(2));
        int second = Pick(metalField ? colours : metals, R(3));
        int division = R(4) < 0.34f ? 0 : 1 + Math.Clamp((int)(R(5) * (DivisionCount - 1)), 0, DivisionCount - 2);
        int charge = Math.Clamp((int)(R(6) * ChargeCount), 0, ChargeCount - 1);
        // The ink is of the other kind from the field; on a divided field, not the second tincture either.
        int[] inks = (metalField ? colours : metals).Where(i => division == 0 || i != second).ToArray();
        if (inks.Length == 0) inks = (metalField ? metals : colours).Where(i => i != field).ToArray();
        int ink = Pick(inks, R(7));
        return new Banner((byte)field, (byte)division, (byte)second, (byte)charge, (byte)ink);
    }

    /// <summary>
    /// Whether a point of the shield's box (u across, v down, both 0..1) is on the shield: square at the top, curving to a
    /// point at the foot (a heater shield).
    /// </summary>
    public static bool Inside(float u, float v)
    {
        if (u < 0 || u > 1 || v < 0 || v > 1) return false;
        if (v <= 0.5f) return true;
        float t = (v - 0.5f) / 0.5f;
        float half = 0.5f * MathF.Sqrt(Math.Max(0, 1 - t * t)) * (1 - 0.25f * t);
        return MathF.Abs(u - 0.5f) <= half;
    }

    /// <summary>Whether a point of the field (u, v in 0..1) is of the second tincture under a division.</summary>
    public static bool Second(int division, float u, float v) => DivisionId(division) switch
    {
        "pale" => u >= 0.5f,
        "fess" => v >= 0.5f,
        "bend" => v > u,
        "bend_sinister" => v > 1 - u,
        "quarterly" => (u >= 0.5f) != (v >= 0.5f),
        "chevron" => v > 0.38f + MathF.Abs(u - 0.5f) * 0.9f,
        "saltire" => MathF.Abs(u - 0.5f) > MathF.Abs(v - 0.5f),
        "chief" => v < 0.27f,
        "a_pale" => MathF.Abs(u - 0.5f) < 0.17f,
        "a_fess" => MathF.Abs(v - 0.48f) < 0.13f,
        "paly" => (int)(u * 6) % 2 == 1,
        "barry" => (int)(v * 7) % 2 == 1,
        "checky" => ((int)(u * 5) + (int)(v * 6)) % 2 == 1,
        _ => false,
    };

    /// <summary>
    /// Which tincture a point of the shield's box is (u across, v down, 0..1), or -1 off the shield. The charge sits in the
    /// middle, <paramref name="chargeScale"/> of the box wide.
    /// </summary>
    public static int Paint(Banner b, int race, float u, float v, float chargeScale = 0.62f)
    {
        if (!Inside(u, v)) return -1;
        float cu = (u - (0.5f - chargeScale / 2)) / chargeScale, cv = (v - (0.45f - chargeScale / 2)) / chargeScale;
        if (cu >= 0 && cu < 1 && cv >= 0 && cv < 1)
        {
            var art = ChargeOf(race, b.Charge).Art;
            if (art[(int)(cv * ArtSize), (int)(cu * ArtSize)]) return b.Ink;
        }
        return Second(b.Division, u, v) ? b.Second : b.Field;
    }

    /// <summary>The banner in words, in a race's charges: "Per pale red and gold, an anvil black".</summary>
    public static string Blazon(Banner b, int race)
    {
        var t = Tinctures;
        string Name(int i) => t[Math.Clamp(i, 0, t.Count - 1)].Name;
        string s = D.Value.Blazons[Math.Clamp(b.Division, (byte)0, (byte)(DivisionCount - 1))]
            .Replace("{field}", Name(b.Field), StringComparison.Ordinal).Replace("{second}", Name(b.Second), StringComparison.Ordinal);
        s = $"{s}, {ChargeOf(race, b.Charge).Name} {Name(b.Ink)}";
        return char.ToUpperInvariant(s[0]) + s[1..];
    }

    private static InvalidDataException Bad(string message) => new($"heraldry.json: {message}");

    private static readonly string[] Drawn =
        ["plain", "pale", "fess", "bend", "bend_sinister", "quarterly", "chevron", "saltire", "chief", "a_pale", "a_fess", "paly", "barry", "checky"];

    private static Data Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("heraldry.json")
                           ?? throw new InvalidDataException("heraldry.json is not embedded in Colony.Core");
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;
        var tinctures = root.GetProperty("tinctures").EnumerateArray().Select(e =>
        {
            string hex = e.GetProperty("color").GetString()!.TrimStart('#');
            if (hex.Length != 6) throw Bad($"tincture '{e.GetProperty("id").GetString()}': colour must be #rrggbb");
            return new Tincture(e.GetProperty("id").GetString()!, e.GetProperty("name").GetString()!, Convert.ToUInt32(hex, 16),
                e.TryGetProperty("metal", out var m) && m.GetBoolean());
        }).ToArray();
        if (tinctures.Length is 0 or > 255 || !tinctures.Any(x => x.Metal) || tinctures.All(x => x.Metal)) throw Bad("tinctures need metals and colours");
        var divisions = root.GetProperty("divisions").EnumerateArray().ToArray();
        var ids = divisions.Select(e => e.GetProperty("id").GetString()!).ToArray();
        foreach (var id in ids)
            if (Array.IndexOf(Drawn, id) < 0) throw Bad($"division '{id}' is not one the game can draw");
        if (ids.Length == 0 || ids[0] != "plain") throw Bad("the first division must be 'plain'");
        var blazons = divisions.Select(e => e.GetProperty("blazon").GetString()!).ToArray();
        var races = Catalog.Races;
        var charges = new Charge[races.Count][];
        var byRace = root.GetProperty("charges");
        for (int r = 0; r < races.Count; r++)
        {
            if (!byRace.TryGetProperty(races[r].Id, out var set)) throw Bad($"no charges for race '{races[r].Id}'");
            charges[r] = set.EnumerateArray().Select(e =>
            {
                string name = e.GetProperty("name").GetString()!;
                var rows = e.GetProperty("art").EnumerateArray().Select(x => x.GetString()!).ToArray();
                if (rows.Length != ArtSize || rows.Any(x => x.Length != ArtSize)) throw Bad($"charge '{name}' ({races[r].Id}): art must be {ArtSize} rows of {ArtSize}");
                var art = new bool[ArtSize, ArtSize];
                for (int y = 0; y < ArtSize; y++)
                    for (int x = 0; x < ArtSize; x++) art[y, x] = rows[y][x] == '#';
                return new Charge(name, art);
            }).ToArray();
            if (charges[r].Length == 0 || charges[r].Length != charges[0].Length) throw Bad("every race needs the same number of charges");
        }
        return new Data { Tinctures = tinctures, Divisions = ids, Blazons = blazons, Charges = charges };
    }
}
