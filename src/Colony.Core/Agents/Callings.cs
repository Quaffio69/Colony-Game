using System.Reflection;
using System.Text.Json;
using Colony.Core.Industry;

namespace Colony.Core.Agents;

/// <summary>A calling: a field of skills a champion may become known for, the work they try first, the colour they wear.</summary>
public sealed class CallingDef
{
    public required int Index { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>The name per race (by race index; null: <see cref="Name"/>).</summary>
    public required string?[] Names { get; init; }
    /// <summary>The skills that make the field (indices into <see cref="SkillBook"/>); none for the labourer.</summary>
    public required int[] Skills { get; init; }
    /// <summary>The work its holder tries first among work of the same priority (null: their own liking).</summary>
    public required Work? Work { get; init; }
    /// <summary>The colour its holder wears, 0xRRGGBB.</summary>
    public required uint Colour { get; init; }

    public string NameIn(int race) => (uint)race < (uint)Names.Length && Names[race] is { } n ? n : Name;
}

/// <summary>
/// Callings (docs/design/people.md, Callings): what a champion has become by the work they have done, Dwarf Fortress style.
/// A champion's calling is the field (<c>data/callings.json</c>) they have earned the most experience in, summed over its
/// skills, once past <see cref="Balance.CallingFloorXp"/>; the one they hold counts <see cref="Balance.CallingStick"/> more,
/// so callings do not flicker. No calling may take more than <see cref="Balance.CallingShare"/> of a colony's champions (at
/// least <see cref="Balance.CallingMin"/>): the strongest claims are met first, and a champion crowded out takes their next
/// best field. Worked out again every quarter day; the calling only orders work of the same priority (the player's
/// priorities still rule) and colours what the champion wears.
/// </summary>
public static class Callings
{
    private static readonly Lazy<CallingDef[]> D = new(Load);
    public static IReadOnlyList<CallingDef> All => D.Value;
    public static CallingDef Def(int calling) => D.Value[(uint)calling < (uint)D.Value.Length ? calling : 0];
    /// <summary>The calling everyone has until they earn another.</summary>
    public const int Labourer = 0;

    /// <summary>How often callings are worked out again (ticks).</summary>
    public const long Interval = Needs.Day / 4;

    /// <summary>How much experience a colonist has earned in a calling's field.</summary>
    public static float Score(Colonist c, int calling)
    {
        float s = 0;
        foreach (int k in Def(calling).Skills) s += c.SkillXp(k);
        return s;
    }

    /// <summary>The most champions one calling may hold in a colony of <paramref name="champions"/>.</summary>
    public static int Cap(int champions) => Math.Max(Balance.CallingMin, (int)MathF.Ceiling(champions * Balance.CallingShare));

    /// <summary>Works out every champion's calling in a colony. Deterministic: champions by id, ties by id and calling.</summary>
    internal static void Assign(ColonySim sim, int faction)
    {
        var champions = sim.Colonists.Where(c => Lore.Council.CanSit(c, faction)).OrderBy(c => c.Id).ToList();
        if (champions.Count == 0) return;
        int cap = Cap(champions.Count);
        var claims = new List<(float Score, int Colonist, int Calling)>();
        for (int i = 0; i < champions.Count; i++)
        {
            var c = champions[i];
            for (int k = 1; k < D.Value.Length; k++)
            {
                float s = Score(c, k);
                if (s < Balance.CallingFloorXp) continue;
                if (k == c.Calling) s *= 1 + Balance.CallingStick;
                claims.Add((s, i, k));
            }
        }
        claims.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score) : a.Colonist != b.Colonist ? a.Colonist.CompareTo(b.Colonist) : a.Calling.CompareTo(b.Calling));
        var given = new int[champions.Count];
        Array.Fill(given, -1);
        var counts = new int[D.Value.Length];
        foreach (var (_, i, k) in claims)
        {
            if (given[i] >= 0 || counts[k] >= cap) continue;
            given[i] = k;
            counts[k]++;
        }
        for (int i = 0; i < champions.Count; i++) champions[i].Calling = (byte)Math.Max(Labourer, given[i]);
    }

    private static CallingDef[] Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("callings.json")
                           ?? throw new InvalidDataException("callings.json is not embedded in Colony.Core");
        using var doc = JsonDocument.Parse(stream);
        var races = Catalog.Races;
        var list = new List<CallingDef>();
        foreach (var e in doc.RootElement.GetProperty("callings").EnumerateArray())
        {
            var names = new string?[races.Count];
            for (int r = 0; r < races.Count; r++) names[r] = e.TryGetProperty(races[r].Id, out var v) ? v.GetString() : null;
            var skills = e.GetProperty("skills").EnumerateArray().Select(s =>
            {
                string id = s.GetString()!;
                int at = SkillBook.All.ToList().FindIndex(d => d.Id == id);
                return at >= 0 ? at : throw new InvalidDataException($"callings.json: no skill '{id}'");
            }).ToArray();
            Work? work = e.GetProperty("work").ValueKind == JsonValueKind.Null ? null : Enum.Parse<Work>(e.GetProperty("work").GetString()!);
            list.Add(new CallingDef
            {
                Index = list.Count,
                Id = e.GetProperty("id").GetString()!,
                Name = e.GetProperty("name").GetString()!,
                Names = names,
                Skills = skills,
                Work = work,
                Colour = Convert.ToUInt32(e.GetProperty("colour").GetString()!.TrimStart('#'), 16),
            });
        }
        if (list.Count == 0 || list[0].Skills.Length != 0) throw new InvalidDataException("callings.json: the first calling must have no skills (the labourer)");
        return list.ToArray();
    }
}
