using System.Reflection;
using System.Text.Json;
using Colony.Core.Industry;

namespace Colony.Core.Agents;

/// <summary>A skill (<c>data/skills.json</c>): its saved index, id, names per race, group and what it does.</summary>
public sealed class SkillDef
{
    public required int Index { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>Its name per race (null: <see cref="Name"/>).</summary>
    public required string?[] Names { get; init; }
    public required string Group { get; init; }
    public required string Trains { get; init; }
    public required string Does { get; init; }
    public string NameIn(int race) => (uint)race < (uint)Names.Length && Names[race] is { } n ? n : Name;
}

/// <summary>
/// The skills colonists learn by doing (<c>docs/design/skills.md</c>): the list from <c>data/skills.json</c>, the ones the
/// code reaches by id, which skill a recipe trains, and the experience curve (levels 0..<see cref="MaxLevel"/>).
/// </summary>
public static class SkillBook
{
    public const int MaxLevel = 20;

    private sealed class Data
    {
        public required SkillDef[] Skills;
        public required (string Id, string Name)[] Groups;
        public required Dictionary<string, (int Skill, int Cap)> Stations;
        public required Dictionary<string, int> Items;
        public required Dictionary<string, int> Categories;
        public required int[] Coded;
    }

    private static readonly Lazy<Data> D = new(Load);

    public static IReadOnlyList<SkillDef> All => D.Value.Skills;
    public static int Count => D.Value.Skills.Length;
    public static IReadOnlyList<(string Id, string Name)> Groups => D.Value.Groups;
    public static SkillDef Def(int skill) => D.Value.Skills[skill];

    /// <summary>The skills the code reaches by id (in this order in <see cref="CodedIds"/>).</summary>
    private static readonly string[] CodedIds = ["mining", "woodcutting", "farming", "foraging", "construction", "medicine", "melee", "archery", "speech", "leadership", "scholarship", "artistry",
        "music", "singing", "poetry", "dancing", "storytelling", "hospitality", "interviewing", "bartering", "diplomacy", "dowsing", "engineering"];
    public static int Mining => D.Value.Coded[0];
    public static int Woodcutting => D.Value.Coded[1];
    public static int Farming => D.Value.Coded[2];
    public static int Foraging => D.Value.Coded[3];
    public static int Construction => D.Value.Coded[4];
    public static int Medicine => D.Value.Coded[5];
    public static int Melee => D.Value.Coded[6];
    public static int Archery => D.Value.Coded[7];
    public static int Speech => D.Value.Coded[8];
    public static int Leadership => D.Value.Coded[9];
    public static int Scholarship => D.Value.Coded[10];
    public static int Artistry => D.Value.Coded[11];
    public static int Music => D.Value.Coded[12];
    public static int Singing => D.Value.Coded[13];
    public static int Poetry => D.Value.Coded[14];
    public static int Dancing => D.Value.Coded[15];
    public static int Storytelling => D.Value.Coded[16];
    public static int Hospitality => D.Value.Coded[17];
    public static int Interviewing => D.Value.Coded[18];
    public static int Bartering => D.Value.Coded[19];
    public static int Diplomacy => D.Value.Coded[20];
    public static int Dowsing => D.Value.Coded[21];
    public static int Engineering => D.Value.Coded[22];
    /// <summary>Alchemy (mending rites; recipes train it through their stations).</summary>
    public static int Alchemy => _alchemy >= 0 ? _alchemy : _alchemy = Array.FindIndex(D.Value.Skills, s => s.Id == "alchemy");
    private static int _alchemy = -1;

    /// <summary>The skill a recipe trains (its station's, else its output's, else its output's category's), and the level
    /// practice there teaches up to (<see cref="MaxLevel"/>: no cap).</summary>
    public static (int Skill, int Cap) ForRecipe(Recipe r)
    {
        var d = D.Value;
        if (d.Stations.TryGetValue(r.Station.Id, out var st)) return st;
        if (d.Items.TryGetValue(r.Output.Id, out int s)) return (s, MaxLevel);
        return d.Categories.TryGetValue(r.Output.Def.Category, out s) ? (s, MaxLevel) : (-1, MaxLevel);
    }

    /// <summary>Experience to reach a level: <see cref="Balance.SkillXpScale"/> × L × (L + 1).</summary>
    public static float XpFor(int level) => Balance.SkillXpScale * level * (level + 1f);

    public static int LevelOf(float xp)
    {
        int l = 0;
        while (l < MaxLevel && xp >= XpFor(l + 1)) l++;
        return l;
    }

    /// <summary>The word for a level.</summary>
    public static string LevelWord(int level) => level switch
    {
        0 => "untried",
        <= 2 => "novice",
        <= 4 => "apprentice",
        <= 6 => "competent",
        <= 8 => "skilled",
        <= 10 => "proficient",
        <= 12 => "expert",
        <= 14 => "accomplished",
        <= 16 => "master",
        <= 18 => "grand master",
        _ => "legendary",
    };

    /// <summary>Work speed at a level (<see cref="Balance.SkillSpeedBase"/> + a step a level; level 5 is the old pace).</summary>
    public static float Speed(int level) => Balance.SkillSpeedBase + Balance.SkillSpeedPerLevel * level;

    // ---- Data ---------------------------------------------------------------------------------------------------------

    private static InvalidDataException Bad(string message) => new($"skills.json: {message}");

    private static Data Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("skills.json")
                           ?? throw new InvalidDataException("skills.json is not embedded in Colony.Core");
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;
        var races = Catalog.Races;
        var groups = root.GetProperty("groups").EnumerateArray().Select(g => (g.GetProperty("id").GetString()!, g.GetProperty("name").GetString()!)).ToArray();
        var skills = new List<SkillDef>();
        foreach (var e in root.GetProperty("skills").EnumerateArray())
        {
            string id = e.GetProperty("id").GetString()!;
            if (skills.Exists(s => s.Id == id)) throw Bad($"skill '{id}' twice");
            string group = e.GetProperty("group").GetString()!;
            if (!Array.Exists(groups, g => g.Item1 == group)) throw Bad($"skill '{id}': unknown group '{group}'");
            var names = new string?[races.Count];
            for (int r = 0; r < races.Count; r++) names[r] = e.TryGetProperty(races[r].Id, out var v) ? v.GetString() : null;
            skills.Add(new SkillDef
            {
                Index = skills.Count, Id = id, Name = e.GetProperty("name").GetString()!, Names = names, Group = group,
                Trains = e.GetProperty("trains").GetString()!, Does = e.GetProperty("does").GetString()!,
            });
        }
        if (skills.Count > 250) throw Bad("too many skills (a skill's index is saved in a byte)");
        int SkillRef(string? id, string where) => skills.FindIndex(s => s.Id == id) is var i and >= 0 ? i : throw Bad($"{where}: unknown skill '{id}'");
        var coded = CodedIds.Select(id => SkillRef(id, "the code's skills")).ToArray();
        var crafts = root.GetProperty("crafts");
        var stations = new Dictionary<string, (int, int)>();
        foreach (var kv in crafts.GetProperty("stations").EnumerateObject())
        {
            if (!Catalog.Parts.Any(p => p.Id == kv.Name)) throw Bad($"crafts.stations: unknown station '{kv.Name}'");
            int cap = kv.Value.TryGetProperty("cap", out var c) ? c.GetInt32() : MaxLevel;
            stations[kv.Name] = (SkillRef(kv.Value.GetProperty("skill").GetString(), $"crafts.stations.{kv.Name}"), Math.Clamp(cap, 0, MaxLevel));
        }
        var items = new Dictionary<string, int>();
        foreach (var kv in crafts.GetProperty("items").EnumerateObject())
        {
            if (!Catalog.Items.Any(i => i.Id == kv.Name)) throw Bad($"crafts.items: unknown item '{kv.Name}'");
            items[kv.Name] = SkillRef(kv.Value.GetString(), $"crafts.items.{kv.Name}");
        }
        var categories = new Dictionary<string, int>();
        foreach (var kv in crafts.GetProperty("categories").EnumerateObject())
            categories[kv.Name] = SkillRef(kv.Value.GetString(), $"crafts.categories.{kv.Name}");
        foreach (var cat in Catalog.Items.Select(i => i.Category).Distinct())
            if (!categories.ContainsKey(cat)) throw Bad($"crafts.categories: no skill for the tech tree's category '{cat}' (every category needs one)");
        return new Data { Skills = skills.ToArray(), Groups = groups, Stations = stations, Items = items, Categories = categories, Coded = coded };
    }
}
