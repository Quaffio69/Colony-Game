using System.Reflection;
using System.Text.Json;
using Colony.Core.Industry;

namespace Colony.Core.Agents;

/// <summary>A kind of favourite thing (colour, season, beast...): every colonist has one of each.</summary>
public sealed record FavoriteCategory(string Id, string Label);

/// <summary>
/// What colonists like and say, from <c>data/talk.json</c> (embedded in Colony.Core): the categories of favourite things
/// and their choices, the phrases for leisure, and the pools of lines conversations draw from. Every list is an "any" list
/// plus entries per race (by race id) that join it for that race's colonists, so a pick depends only on the speaker's race
/// and a hashed roll, never on the viewer. To add a favourite, a line or a whole category, edit the file.
/// </summary>
public static class TalkBook
{
    private sealed class Data
    {
        public required FavoriteCategory[] Categories;
        public required string[][][] Favorites; // [category][race] -> choices
        public required Dictionary<string, string[][]> Leisure, Lines; // pool -> [race] -> phrases
    }

    private static readonly Lazy<Data> D = new(Load);

    public static IReadOnlyList<FavoriteCategory> Categories => D.Value.Categories;

    /// <summary>A colonist's favourite in a category: fixed by its id and race.</summary>
    public static string Favorite(int colonistId, int race, int category)
    {
        var choices = D.Value.Favorites[category][RaceSlot(race)];
        return choices[Pick(Procedural.Noise.Hash(colonistId, category, 53, 9241), choices.Length)];
    }

    /// <summary>A leisure phrase for a race (pool as in talk.json's "leisure"), picked by <paramref name="roll"/> (0..1).</summary>
    public static string Leisure(string pool, int race, float roll) => From(D.Value.Leisure, pool, race, roll);

    /// <summary>A line for a race (pool as in talk.json's "lines"), picked by <paramref name="roll"/> (0..1).</summary>
    public static string Line(string pool, int race, float roll) => From(D.Value.Lines, pool, race, roll);

    /// <summary>Whether a pool of lines exists (tests).</summary>
    public static bool HasLines(string pool) => D.Value.Lines.ContainsKey(pool);

    /// <summary>Every pool of lines, sorted (tests).</summary>
    public static IReadOnlyList<string> LinePools => D.Value.Lines.Keys.Order(StringComparer.Ordinal).ToList();

    private static string From(Dictionary<string, string[][]> pools, string pool, int race, float roll)
    {
        if (!pools.TryGetValue(pool, out var byRace)) throw new KeyNotFoundException($"talk.json: no pool '{pool}'");
        var list = byRace[RaceSlot(race)];
        return list[Pick(roll, list.Length)];
    }

    private static int Pick(float roll, int count) => Math.Clamp((int)(roll * count), 0, count - 1);

    private static int RaceSlot(int race) => Math.Clamp(race, 0, Catalog.Races.Count - 1);

    private static InvalidDataException Bad(string message) => new($"talk.json: {message}");

    private static Data Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("talk.json")
                           ?? throw new InvalidDataException("talk.json is not embedded in Colony.Core");
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;
        var races = Catalog.Races;

        string[][] PerRace(JsonElement e, string where)
        {
            foreach (var p in e.EnumerateObject())
                if (p.Name is not ("any" or "id" or "label") && !races.Any(r => r.Id == p.Name)) throw Bad($"{where}: unknown race '{p.Name}'");
            var any = e.TryGetProperty("any", out var a) ? a.EnumerateArray().Select(x => x.GetString()!).ToArray() : [];
            var result = new string[races.Count][];
            for (int i = 0; i < races.Count; i++)
            {
                var own = e.TryGetProperty(races[i].Id, out var r) ? r.EnumerateArray().Select(x => x.GetString()!) : [];
                result[i] = any.Concat(own).ToArray();
                if (result[i].Length == 0) throw Bad($"{where}: nothing for race '{races[i].Id}'");
            }
            return result;
        }

        var cats = new List<FavoriteCategory>();
        var favs = new List<string[][]>();
        foreach (var e in root.GetProperty("favorites").EnumerateArray())
        {
            string id = e.GetProperty("id").GetString()!;
            if (cats.Any(c => c.Id == id)) throw Bad($"favourite category '{id}' twice");
            cats.Add(new FavoriteCategory(id, e.TryGetProperty("label", out var l) ? l.GetString()! : id));
            favs.Add(PerRace(e, $"favorites.{id}"));
        }
        // Pools are looked up by name (never enumerated in sim logic); a sorted dictionary keeps any listing stable anyway.
        Dictionary<string, string[][]> Pools(string section)
        {
            var d = new Dictionary<string, string[][]>(StringComparer.Ordinal);
            foreach (var p in root.GetProperty(section).EnumerateObject()) d[p.Name] = PerRace(p.Value, $"{section}.{p.Name}");
            return d;
        }
        return new Data { Categories = cats.ToArray(), Favorites = favs.ToArray(), Leisure = Pools("leisure"), Lines = Pools("lines") };
    }
}
