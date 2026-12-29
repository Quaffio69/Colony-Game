using System.Reflection;
using System.Text.Json;
using Colony.Core.Industry;

namespace Colony.Core.Lore;

/// <summary>
/// How each race tells its colony's news, from <c>data/voice.json</c> (embedded in Colony.Core): dwarves keep a ledger,
/// aliens a mission log, kaijin speak like the tide. Each notice has a key, the placeholders it fills (its "args") and,
/// per race id, a few ways of saying it; "any" serves every race that has none of its own (and news told to everyone).
/// The line is picked by a roll hashed from the tick, a salt (usually the colonist's id) and the key, so every machine
/// picks the same one. Mechanics text (tooltips, menus, letters' advice) stays out of here: it says plainly what to do.
/// </summary>
public static class Voice
{
    private sealed class Entry
    {
        public required string[] Args;
        public required string[]?[] ByRace; // [race] -> lines, null: use Any
        public required string[]? Any;
        public required uint KeyHash;
    }

    private static readonly Lazy<Dictionary<string, Entry>> D = new(Load);

    /// <summary>Every key, sorted (tests).</summary>
    public static IReadOnlyList<string> Keys => D.Value.Keys.Order(StringComparer.Ordinal).ToList();

    /// <summary>The placeholders a key fills (tests).</summary>
    public static IReadOnlyList<string> ArgsOf(string key) => Get(key).Args;

    /// <summary>Every line a key may say for a race (-1: news told to everyone), tests.</summary>
    public static IReadOnlyList<string> LinesOf(string key, int race) => Pick(Get(key), race);

    /// <summary>
    /// The news <paramref name="key"/> as <paramref name="faction"/>'s race tells it (-1 or a computer-run people: the
    /// "any" lines, else the first race's), with each placeholder filled from <paramref name="args"/> (name, value).
    /// </summary>
    public static string Say(ColonySim sim, string key, int faction, int salt, params (string Key, string Value)[] args)
    {
        int race = (uint)faction < (uint)sim.Factions.Count ? sim.Factions[faction].Race : -1;
        return Line(key, race, sim.Tick, salt, args);
    }

    /// <summary>The line itself, for a race (-1: everyone) at a tick: <see cref="Say"/> without a sim.</summary>
    public static string Line(string key, int race, long tick, int salt, params (string Key, string Value)[] args)
    {
        var e = Get(key);
        var lines = Pick(e, race);
        float roll = Procedural.Noise.Hash(unchecked((int)tick), salt, unchecked((int)e.KeyHash), 6151);
        string template = lines[Math.Clamp((int)(roll * lines.Length), 0, lines.Length - 1)];
        return Agents.Talk.Fill(template, k =>
        {
            foreach (var (name, value) in args) if (name == k) return value;
            return null;
        });
    }

    /// <summary>A count of a colony's folk in its own race's word: "1 homunculus", "12 pips".</summary>
    public static string Folk(ColonySim sim, int faction, int n)
    {
        var race = Catalog.Race((uint)faction < (uint)sim.Factions.Count ? sim.Factions[faction].Race : 0);
        return $"{n} {(n == 1 ? race.Folk : race.FolkPlural).ToLowerInvariant()}";
    }

    private static Entry Get(string key) =>
        D.Value.TryGetValue(key, out var e) ? e : throw new KeyNotFoundException($"voice.json: no line '{key}'");

    private static string[] Pick(Entry e, int race) =>
        (uint)race < (uint)e.ByRace.Length && e.ByRace[race] is { } own ? own : e.Any ?? e.ByRace[0]!;

    private static InvalidDataException Bad(string message) => new($"voice.json: {message}");

    // FNV-1a: a key's own fixed number for the roll (never string.GetHashCode, which differs per run).
    private static uint Fnv(string s)
    {
        uint h = 2166136261;
        foreach (char ch in s) { h ^= ch; h *= 16777619; }
        return h;
    }

    private static Dictionary<string, Entry> Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("voice.json")
                           ?? throw new InvalidDataException("voice.json is not embedded in Colony.Core");
        using var doc = JsonDocument.Parse(stream);
        var races = Catalog.Races;
        // Looked up by key, never enumerated in sim logic.
        var result = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var p in doc.RootElement.GetProperty("lines").EnumerateObject())
        {
            var e = p.Value;
            string[] args = e.TryGetProperty("args", out var a) ? a.EnumerateArray().Select(x => x.GetString()!).ToArray() : [];
            string[]? Lines(string id)
            {
                if (!e.TryGetProperty(id, out var l)) return null;
                var lines = l.EnumerateArray().Select(x => x.GetString()!).ToArray();
                if (lines.Length == 0) throw Bad($"{p.Name}.{id}: no lines");
                foreach (var line in lines)
                    for (int i = line.IndexOf('{'); i >= 0; i = line.IndexOf('{', i + 1))
                    {
                        int close = line.IndexOf('}', i + 1);
                        if (close < 0) throw Bad($"{p.Name}: unclosed '{{' in \"{line}\"");
                        string name = line.Substring(i + 1, close - i - 1);
                        if (Array.IndexOf(args, name) < 0) throw Bad($"{p.Name}: \"{line}\" uses {{{name}}}, not in its args");
                    }
                return lines;
            }
            foreach (var q in e.EnumerateObject())
                if (q.Name is not ("args" or "any") && !races.Any(r => r.Id == q.Name)) throw Bad($"{p.Name}: unknown race '{q.Name}'");
            var any = Lines("any");
            var byRace = races.Select(r => Lines(r.Id)).ToArray();
            if (any is null && byRace.Any(l => l is null)) throw Bad($"{p.Name}: needs 'any' or lines for every race");
            result[p.Name] = new Entry { Args = args, ByRace = byRace, Any = any, KeyHash = Fnv(p.Name) };
        }
        return result;
    }
}
