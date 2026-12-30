using System.Reflection;
using System.Text.Json;
using Colony.Core.Agents;
using Colony.Core.Industry;

namespace Colony.Core.Lore;

/// <summary>
/// A statue's words (data/statues.json): its title and its description, told in its maker's race's voice, made from the
/// same <see cref="StatueDesign"/> facts its portrait draws. The description says what the picture shows in words that
/// can't contradict it (the head's turn, the base's shape, a second figure carved smaller, the carved shape of a beard or
/// fronds, never a colour or a held expression), then what no picture could: who sat for it, the moment it keeps, what
/// people read in it, the inscription's words, the stuff's story, how well it is made, who made it and when. Every pick
/// is a hash of the design's seed and the line's key, so the same statue always reads the same.
/// </summary>
public static class StatueText
{
    /// <summary>The placeholders a line may use.</summary>
    public static readonly string[] Placeholders = ["subject", "material", "sculptor", "when", "beast", "kind", "second", "feature", "realm", "moment", "what", "who", "words", "people", "gem"];

    internal sealed class Entry
    {
        public required string[]?[] ByRace; // [race] -> lines, null: use Any
        public required string[]? Any;
        public required uint KeyHash;
    }

    internal sealed class Loaded
    {
        public required List<StatueMaterial> Materials;
        public required Dictionary<string, string> Features; // looked up by key only
        public required Dictionary<string, Entry> Lines;    // looked up by key only
    }

    private static readonly Lazy<Loaded> D = new(Load);
    internal static Loaded Data => D.Value;

    /// <summary>Every line key, sorted (tests).</summary>
    public static IReadOnlyList<string> Keys => D.Value.Lines.Keys.Order(StringComparer.Ordinal).ToList();

    /// <summary>Every line a key may say for a race (tests).</summary>
    public static IReadOnlyList<string> LinesOf(string key, int race) => Pick(Get(key), race);

    // ---- Title and description ------------------------------------------------------------------------------------

    public static string Title(StatueDesign d)
    {
        string key = d.Subject switch
        {
            StatueSubject.Colonist => "title.colonist",
            StatueSubject.God => "title.god",
            StatueSubject.Animal => "title.beast",
            StatueSubject.Moment => "title.moment",
            _ => "title.imagined",
        };
        string kind = d.Figures.Length > 0 && d.Figures[0].Kind == FigureKind.Beast ? Chronicle.TitleCase(d.Figures[0].Animal.Name) : "";
        return Say(d, key, 0, kind, titleCase: true);
    }

    /// <summary>The description, a paragraph.</summary>
    public static string Describe(StatueDesign d) => string.Join(" ", Pieces(d).Select(p => p.Text));

    /// <summary>
    /// The description's sentences with the key each was picked from (tests check them against the facts): opening (by
    /// form and size), the main figure's turn or a beast's pose, a feature of the face, the second figure, the subject,
    /// what people read in it, the base and its inscription, the stuff, the quality, the maker.
    /// </summary>
    public static List<(string Key, string Text)> Pieces(StatueDesign d)
    {
        var list = new List<(string, string)>();
        void Add(string key, int salt = 0) => list.Add((key, Say(d, key, salt)));
        if (d.Figures.Length == 0) return list;
        var main = d.Figures[0];
        string size = d.Size == StatueSize.Grand ? "grand" : "small";
        string form = d.Figures.Length > 1 ? "group" : main.Kind == FigureKind.Beast ? "beast" : "person";
        Add($"open.{form}.{size}");
        if (main.Kind == FigureKind.Person) Add(d.Turn < 0 ? "turn.left" : d.Turn > 0 ? "turn.right" : "turn.front");
        else
        {
            var a = main.Animal;
            Add(a.IsAquatic ? "pose.swim" : a.Flies ? "pose.fly" : "pose.walk");
        }
        if (main.Kind == FigureKind.Person && Feature(d) != null && Roll(d.Seed, 41, 3) > 0) Add("feature");
        if (d.Figures.Length > 1) Add(d.Figures[1].Kind == FigureKind.Beast ? "second.beast" : "second.person");
        Add(d.Subject switch
        {
            StatueSubject.Colonist => "about.colonist",
            StatueSubject.God => "about.god",
            StatueSubject.Animal => "about.beast",
            StatueSubject.Moment => "about.moment",
            _ => "about.imagined",
        });
        Add("mood");
        Add(d.Base switch { 1 => "base.round", 2 => "base.stepped", _ => "base.square" });
        if (d.Inscribed) Add("inscription");
        if (d.Gem >= 0) Add(d.GemSetting == 0 ? "gem.eyes" : "gem.base");
        if (Roll(d.Seed, 42, 3) > 0) Add("stuff." + d.Class.ToString().ToLowerInvariant());
        Add("quality." + Math.Clamp(d.Quality, 0, 4));
        Add(d.Sculptor.Length > 0 ? "maker" : "maker.none");
        return list;
    }

    /// <summary>A feature of the main face the description may name (its carved shape, never its colour), or null.</summary>
    public static string? Feature(StatueDesign d)
    {
        if (d.Figures.Length == 0 || d.Figures[0].Kind != FigureKind.Person) return null;
        var face = d.Figures[0].Face;
        var found = new List<string>(3);
        void Try(string slot, string id)
        {
            if (D.Value.Features.TryGetValue($"{face.Look}.{slot}.{id}", out var words)) found.Add(words);
        }
        if (face.Bearded) Try("beard", face.Beard.Id);
        Try("hair", face.Hair.Id);
        Try("extra", face.Extra.Id);
        return found.Count == 0 ? null : found[Roll(d.Seed, 43, found.Count)];
    }

    private static int Roll(int seed, int salt, int n) =>
        n <= 1 ? 0 : Math.Clamp((int)(Procedural.Noise.Hash(seed, salt, n, 0x5733) * n), 0, n - 1);

    private static string Say(StatueDesign d, string key, int salt, string? kindOverride = null, bool titleCase = false, bool capital = true)
    {
        var e = Get(key);
        var lines = Pick(e, d.Race);
        string template = lines[Roll(d.Seed, unchecked((int)e.KeyHash) + salt, lines.Length)];
        var race = Catalog.Race(d.Race);
        string material = d.Stuff.Word;
        string Value(string k)
        {
            switch (k)
            {
                case "gem": return d.Gem >= 0 ? Statues.Material(d.Gem).Word : "";
                case "material": return titleCase ? Chronicle.TitleCase(material) : material;
                case "people": return race.Colonists.ToLowerInvariant();
                case "sculptor": return d.Sculptor;
                case "when": return When(d);
                case "subject": return SubjectName(d);
                case "beast": return BeastFigure(d)?.A ?? "a beast";
                case "kind": return kindOverride ?? (BeastFigure(d)?.Name.ToLowerInvariant() ?? "beast");
                case "second": return SecondName(d);
                case "feature": return Feature(d) ?? "the face";
                case "realm": return d.Subject == StatueSubject.God ? d.SubjectText : "";
                case "moment": return d.Subject == StatueSubject.Moment ? Phrase(d.SubjectName) : "";
                case "what": return d.Subject == StatueSubject.Moment ? d.SubjectText.TrimEnd('.') : "";
                case "who": return Say(d, d.Figures.Length > 0 && d.Figures[0].Kind == FigureKind.Beast ? "who.beast" : "who.person", 0, capital: false);
                case "words": return Say(d, "words." + SubjectKey(d), 0, BeastFigure(d)?.Name.ToLowerInvariant());
                default: return "";
            }
        }
        return Talk.Fill(template, Value, capital);
    }

    private static string SubjectKey(StatueDesign d) => d.Subject switch
    {
        StatueSubject.Colonist => "colonist",
        StatueSubject.God => "god",
        StatueSubject.Animal => "beast",
        StatueSubject.Moment => "moment",
        _ => "imagined",
    };

    /// <summary>"the Slaying of the Basilisk" inside a sentence.</summary>
    private static string Phrase(string title) => title.StartsWith("The ", StringComparison.Ordinal) ? "the " + title[4..] : title;

    /// <summary>The beast a sentence names: the main figure's if it is one, else the second's.</summary>
    private static Nature.AnimalKind? BeastFigure(StatueDesign d)
    {
        foreach (var f in d.Figures) if (f.Kind == FigureKind.Beast) return f.Animal;
        return null;
    }

    private static string SubjectName(StatueDesign d)
    {
        switch (d.Subject)
        {
            case StatueSubject.Imagined:
                return Say(d, d.Figures.Length > 0 && d.Figures[0].Kind == FigureKind.Beast ? "who.beast" : "who.person", 0, capital: false);
            case StatueSubject.Animal:
                return BeastFigure(d)?.A ?? "a beast";
            case StatueSubject.Moment:
                // The main figure: who the moment was about, or one of the people.
                return d.SubjectNames.Length > 0 ? d.SubjectNames[0] : "an unnamed " + Catalog.Race(d.Race).Colonist.ToLowerInvariant();
            default:
                return d.SubjectName;
        }
    }

    private static string SecondName(StatueDesign d) =>
        d.Subject == StatueSubject.Moment && d.SubjectNames.Length > 1 ? d.SubjectNames[1] : "another";

    private static string When(StatueDesign d)
    {
        var date = Calendar.Of(d.Tick);
        return $"in {Calendar.Season(date.Season, d.Race)} of year {date.Year}";
    }

    // ---- Data ------------------------------------------------------------------------------------------------------

    private static Entry Get(string key) =>
        D.Value.Lines.TryGetValue(key, out var e) ? e : throw new KeyNotFoundException($"statues.json: no line '{key}'");

    private static string[] Pick(Entry e, int race) =>
        (uint)race < (uint)e.ByRace.Length && e.ByRace[race] is { } own ? own : e.Any ?? e.ByRace[0]!;

    private static InvalidDataException Bad(string message) => new($"statues.json: {message}");

    private static uint Fnv(string s)
    {
        uint h = 2166136261;
        foreach (char ch in s) { h ^= ch; h *= 16777619; }
        return h;
    }

    private static Loaded Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("statues.json")
                           ?? throw new InvalidDataException("statues.json is not embedded in Colony.Core");
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;
        var materials = new List<StatueMaterial>();
        foreach (var m in root.GetProperty("materials").EnumerateArray())
        {
            string id = m.GetProperty("id").GetString()!;
            if (!Enum.TryParse<StatueClass>(m.GetProperty("class").GetString(), true, out var cls)) throw Bad($"{id}: unknown class");
            string hex = m.GetProperty("colour").GetString()!.TrimStart('#');
            materials.Add(new StatueMaterial(materials.Count, id, cls, Catalog.Item(m.GetProperty("item").GetString()!),
                m.GetProperty("word").GetString()!, Convert.ToUInt32(hex, 16), m.GetProperty("small").GetInt32(), m.GetProperty("grand").GetInt32()));
        }
        if (materials.Count == 0 || materials.Count > 255) throw Bad("needs 1..255 materials");
        var features = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in root.GetProperty("features").EnumerateObject()) features[f.Name] = f.Value.GetString()!;
        var races = Catalog.Races;
        var lines = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var p in root.GetProperty("lines").EnumerateObject())
        {
            var e = p.Value;
            string[]? Lines(string id)
            {
                if (!e.TryGetProperty(id, out var l)) return null;
                var result = l.EnumerateArray().Select(x => x.GetString()!).ToArray();
                if (result.Length == 0) throw Bad($"{p.Name}.{id}: no lines");
                foreach (var line in result)
                    for (int i = line.IndexOf('{'); i >= 0; i = line.IndexOf('{', i + 1))
                    {
                        int close = line.IndexOf('}', i + 1);
                        if (close < 0) throw Bad($"{p.Name}: unclosed '{{' in \"{line}\"");
                        string name = line.Substring(i + 1, close - i - 1);
                        if (Array.IndexOf(Placeholders, name) < 0) throw Bad($"{p.Name}: \"{line}\" uses {{{name}}}, not a placeholder");
                    }
                return result;
            }
            foreach (var q in e.EnumerateObject())
                if (q.Name != "any" && !races.Any(r => r.Id == q.Name)) throw Bad($"{p.Name}: unknown race '{q.Name}'");
            var any = Lines("any");
            var byRace = races.Select(r => Lines(r.Id)).ToArray();
            if (any is null && byRace.Any(l => l is null)) throw Bad($"{p.Name}: needs 'any' or lines for every race");
            lines[p.Name] = new Entry { ByRace = byRace, Any = any, KeyHash = Fnv(p.Name) };
        }
        return new Loaded { Materials = materials, Features = features, Lines = lines };
    }
}
