using System.Reflection;
using System.Text.Json;
using Colony.Core.Industry;
using Colony.Core.Procedural;

namespace Colony.Core.Civs;

/// <summary>A [lo, hi] range of a leaning, rolled per civilization (and again per site) so no two are alike.</summary>
public readonly record struct Leaning(float Lo, float Hi)
{
    /// <summary>The value a roll of 0..1 gives.</summary>
    public float At(float roll) => Lo + (Hi - Lo) * Math.Clamp(roll, 0f, 1f);
}

/// <summary>
/// How a race behaves as a computer-run civilization (<c>data/peoples.json</c>): where it likes to settle, which
/// cultural sites it raises, what its monuments buy, how it builds and lays out its sites, how it regards each race, its
/// temper and its names. Rules and leanings, never blueprints: <see cref="CivRules"/> reads them and the land decides the
/// rest. Every race has a <see cref="PeopleKind.Civilization"/> people (a race added to the tech tree must add one here: the
/// loader throws otherwise) and may have a <see cref="PeopleKind.Wild"/> one.
/// </summary>
public sealed class PeopleDef
{
    /// <summary>Its place in <see cref="Peoples.All"/> (what a civilization keeps to know its people).</summary>
    public required int Index { get; init; }
    public required int Race { get; init; }
    public PeopleKind Kind { get; init; }
    public bool Wild => Kind == PeopleKind.Wild;
    /// <summary>Champions (colonists of its race) leading each site, one more every two ranks; 0: folk alone.</summary>
    public int Champions { get; init; }
    /// <summary>The highest rank its sites rise to.</summary>
    public int MaxRank { get; init; } = Industry.Culture.MaxRank;
    /// <summary>A line on who they are (the Peoples window).</summary>
    public string About { get; init; } = "";
    /// <summary>Which rule set runs it (<see cref="CivRules.For"/>): "settlers" today.</summary>
    public required string Behaviour { get; init; }
    /// <summary>Liking for each biome (by <see cref="Biome"/>), roughly -3..3.</summary>
    public required float[] Biomes { get; init; }
    /// <summary>Weights for high ground, flat ground and water nearby (negative: shuns it).</summary>
    public float Height { get; init; }
    public float Flat { get; init; }
    public float Water { get; init; }
    /// <summary>A people of the lakes and seas: settles on shores (and, once the world allows it, under the water).</summary>
    public bool Aquatic { get; init; }
    /// <summary>How deep water may stand (in levels) where it builds, paves and sows: 0, dry land only (everyone but a people
    /// of the water); the kaijin raise their halls, workshops and boardwalks out over the shallows, flooded inside.</summary>
    public float Shallows { get; init; }
    /// <summary>A people of the deep (the kaijin): it lives under the water, breathing it, and builds on lake and sea beds as
    /// others on dry land (<see cref="CivRules.DryFor"/>); its fields lie under water and grow the water's crops.</summary>
    public bool Underwater { get; init; }
    /// <summary>How it builds (its architecture: <see cref="CivStyle"/>).</summary>
    public CivStyle Style { get; init; }
    /// <summary>Weight of each cultural site kind (by <see cref="CultureKind.Index"/>): which it raises first and most.</summary>
    public required int[] Culture { get; init; }
    /// <summary>Weight of each gift (by <see cref="Gift"/>): which perks its monuments buy.</summary>
    public required int[] Perks { get; init; }
    /// <summary>Most levels its cultural sites stand (the ground floor counted; every one is walled), and halls it digs
    /// under each (one below another; 0: it builds only up).</summary>
    public int Storeys { get; init; } = 2;
    public int Delve { get; init; }
    /// <summary>Chance (0..1) it paves a plaza before its heart.</summary>
    public float Plaza { get; init; }
    /// <summary>How tightly it packs its halls (0 loose .. 1 dense), how straight its roads run, how far its streets spread.</summary>
    public Leaning Density { get; init; }
    public Leaning Straightness { get; init; }
    public Leaning Spread { get; init; }
    /// <summary>Floor, road and wall materials it uses (indices into <see cref="World.FloorMaterials"/> and <see cref="World.WallMaterials"/>).</summary>
    public required int[] Floors { get; init; }
    public required int[] Roads { get; init; }
    public required int[] WallMaterials { get; init; }
    /// <summary>Roofs it lays over its workshops and roofed monuments (indices into <see cref="World.RoofMaterials"/>).</summary>
    public required int[] RoofMaterials { get; init; }
    /// <summary>How it regards each race (by race index), -100..100.</summary>
    public required int[] Attitudes { get; init; }
    /// <summary>How much of its land it farms (0..1): fields wanted per hall.</summary>
    public float Farming { get; init; }
    /// <summary>Weight of each crop it sows (by index in <see cref="Nature.Farms.Crops"/>; glowcaps want a roof, so never in fields).</summary>
    public required float[] Crops { get; init; }
    /// <summary>Weight of each trade its workshops follow (by index in <see cref="Catalog.Workshops"/>; 0: never).</summary>
    public required float[] Trades { get; init; }
    public Leaning Expansion { get; init; }
    public Leaning Pride { get; init; }
    public Leaning Openness { get; init; }
    public required string[] CivNames { get; init; }
    public required string[] First { get; init; }
    public required string[] Last { get; init; }
    public required string[] SiteNames { get; init; }

    /// <summary>How much its civilizations lean toward each custom (<c>customs</c>: weight by side id; <see cref="Lore.Ways"/>).</summary>
    public IReadOnlyDictionary<string, float> Customs { get; init; } = new Dictionary<string, float>();
    public int Attitude(int race) => (uint)race < (uint)Attitudes.Length ? Attitudes[race] : 0;

    /// <summary>A made-up word of its tongue ("Khazdum", "Zhal'ari"), the same for the same seed.</summary>
    public string Word(int seed, int salt)
    {
        string a = First[(int)(Noise.Hash(seed, salt, 1, 0x5a7e) * (First.Length - 1e-3f))];
        string b = Last[(int)(Noise.Hash(seed, salt, 2, 0x5a7e) * (Last.Length - 1e-3f))];
        return a + b;
    }

    public string CivName(int seed) => string.Format(CivNames[(int)(Noise.Hash(seed, 7, 3, 0x5a7e) * (CivNames.Length - 1e-3f))], Word(seed, 7));
    public string SiteName(int seed, int salt) => string.Format(SiteNames[(int)(Noise.Hash(seed, salt, 4, 0x5a7e) * (SiteNames.Length - 1e-3f))], Word(seed, salt));
}

/// <summary>Every race's <see cref="PeopleDef"/>, loaded once from <c>data/peoples.json</c> (embedded in Colony.Core).</summary>
public static class Peoples
{
    private static readonly Lazy<PeopleDef[]> Data = new(Load);

    /// <summary>Every people: each race's civilization first (its index is its race's), then the wild ones.</summary>
    public static IReadOnlyList<PeopleDef> All => Data.Value;
    /// <summary>A race's civilization people.</summary>
    public static PeopleDef Of(int race) => Data.Value[Math.Clamp(race, 0, Catalog.Races.Count - 1)];
    /// <summary>A race's wild folk, or null if it has none.</summary>
    public static PeopleDef? WildOf(int race) => Data.Value.FirstOrDefault(p => p.Wild && p.Race == race);
    public static PeopleDef ByIndex(int index) => Data.Value[Math.Clamp(index, 0, Data.Value.Length - 1)];

    /// <summary>A people as saves name it, which adding a race never shifts (its index does: the wild come after every
    /// race's civilization): its race times two, plus one if wild.</summary>
    public static int KeyOf(PeopleDef p) => p.Race * 2 + (p.Wild ? 1 : 0);

    /// <summary>The people a save's key names (its race's civilization if that race has no wild people).</summary>
    public static PeopleDef ByKey(int key) => key % 2 == 1 && WildOf(key / 2) is { } wild ? wild : Of(key / 2);

    /// <summary>The people a save from before snapshot 45 named by index, when there were two races: 0, 1 their
    /// civilizations, 2, 3 their wild folk.</summary>
    public static PeopleDef ByOldIndex(int index) => index < 2 ? Of(index) : WildOf(index - 2) ?? Of(index - 2);

    private static InvalidDataException Bad(string message) => new($"peoples.json: {message}");

    private static PeopleDef[] Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("peoples.json")
                           ?? throw new InvalidDataException("peoples.json is not embedded in Colony.Core");
        using var doc = JsonDocument.Parse(stream);
        var races = Catalog.Races;
        var civ = new JsonElement?[races.Count];
        var wild = new JsonElement?[races.Count];
        foreach (var e in doc.RootElement.GetProperty("peoples").EnumerateArray())
        {
            string raceId = e.GetProperty("race").GetString()!;
            int race = Race(raceId, "people");
            string kind = e.TryGetProperty("kind", out var k) ? k.GetString()! : "civilization";
            var slot = kind switch { "civilization" => civ, "wild" => wild, _ => throw Bad($"'{raceId}': unknown kind '{kind}'") };
            if (slot[race] != null) throw Bad($"race '{raceId}' has two {kind} peoples");
            slot[race] = e;
        }
        var list = new List<PeopleDef>();
        for (int i = 0; i < races.Count; i++)
        {
            if (civ[i] is not { } e) throw Bad($"no civilization entry for race '{races[i].Id}': every race needs one");
            list.Add(Parse(e, i, races[i].Id, list.Count, PeopleKind.Civilization));
        }
        for (int i = 0; i < races.Count; i++)
            if (wild[i] is { } e) list.Add(Parse(e, i, races[i].Id + " (wild)", list.Count, PeopleKind.Wild));
        return list.ToArray();
    }

    private static int Race(string id, string where)
    {
        var races = Catalog.Races;
        for (int i = 0; i < races.Count; i++)
            if (races[i].Id == id) return i;
        throw Bad($"{where}: unknown race '{id}'");
    }

    private static PeopleDef Parse(JsonElement e, int race, string id, int index, PeopleKind peopleKind)
    {
        var habitat = e.GetProperty("habitat");
        var biomes = new float[Enum.GetValues<Biome>().Length];
        foreach (var kv in habitat.GetProperty("biomes").EnumerateObject())
        {
            if (!Enum.TryParse<Biome>(kv.Name, ignoreCase: true, out var b) || !Enum.IsDefined(b)) throw Bad($"'{id}': unknown biome '{kv.Name}'");
            biomes[(int)b] = (float)kv.Value.GetDouble();
        }
        var culture = new int[Catalog.Cultures.Count];
        foreach (var kv in e.GetProperty("culture").EnumerateObject())
        {
            var kind = Catalog.Cultures.FirstOrDefault(k => k.Id == kv.Name) ?? throw Bad($"'{id}': unknown culture kind '{kv.Name}'");
            culture[kind.Index] = Math.Max(0, kv.Value.GetInt32());
        }
        if (culture.All(w => w == 0)) throw Bad($"'{id}': no culture it raises");
        var perks = new int[GiftInfo.Count];
        foreach (var kv in e.GetProperty("perks").EnumerateObject())
        {
            if (!Enum.TryParse<Gift>(kv.Name, ignoreCase: true, out var g) || !Enum.IsDefined(g)) throw Bad($"'{id}': unknown perk '{kv.Name}'");
            perks[(int)g] = Math.Max(0, kv.Value.GetInt32());
        }
        var attitudes = new int[Catalog.Races.Count];
        foreach (var kv in e.GetProperty("attitudes").EnumerateObject())
            attitudes[Race(kv.Name, $"'{id}' attitudes")] = Math.Clamp(kv.Value.GetInt32(), -100, 100);
        var build = e.GetProperty("build");
        var ways = e.GetProperty("ways");
        bool underwater = build.TryGetProperty("underwater", out var uw) && uw.GetBoolean();
        var crops = new float[Nature.Farms.Crops.Length];
        foreach (var kv in ways.GetProperty("crops").EnumerateObject())
        {
            int i = Array.FindIndex(Nature.Farms.Crops, c => string.Equals(c.ToString(), kv.Name, StringComparison.OrdinalIgnoreCase));
            if (i < 0 || Nature.Farms.Crops[i] == Nature.PlantKind.Glowcap) throw Bad($"'{id}': unknown field crop '{kv.Name}'");
            if (Nature.PlantInfo.IsAquatic(Nature.Farms.Crops[i]) != underwater)
                throw Bad(underwater ? $"'{id}': a people of the deep sows only the water's crops (kelp, oysters, shoal), not '{kv.Name}'" : $"'{id}': '{kv.Name}' grows under water: only a people of the deep ('underwater') sows it");
            crops[i] = Math.Max(0f, (float)kv.Value.GetDouble());
        }
        if (crops.All(w => w == 0)) throw Bad($"'{id}': no crop it sows");
        var trades = new float[Catalog.Workshops.Count];
        foreach (var kv in ways.GetProperty("trades").EnumerateObject())
        {
            int i = -1;
            for (int k = 0; k < Catalog.Workshops.Count; k++)
                if (Catalog.Workshops[k].Id == kv.Name) i = k;
            if (i < 0 || Catalog.Workshops[i] is { IsCulture: true } or { IsFolk: true } or { IsHome: true } || Catalog.Workshops[i].Stations.Count == 0)
                throw Bad($"'{id}': unknown trade '{kv.Name}' (a workshop id with stations)");
            trades[i] = Math.Max(0f, (float)kv.Value.GetDouble());
        }
        if (trades.All(w => w == 0)) throw Bad($"'{id}': no trade it follows");
        var mats = e.GetProperty("materials");
        var temper = e.GetProperty("temper");
        var names = e.GetProperty("names");
        string behaviour = e.GetProperty("behaviour").GetString()!;
        if (!CivRules.Known(behaviour)) throw Bad($"'{id}': unknown behaviour '{behaviour}'");
        return new PeopleDef
        {
            Index = index,
            Race = race,
            Kind = peopleKind,
            Champions = e.TryGetProperty("champions", out var ch) ? Math.Max(0, ch.GetInt32()) : 0,
            MaxRank = e.TryGetProperty("maxRank", out var mr) ? Math.Clamp(mr.GetInt32(), 1, Industry.Culture.MaxRank) : Industry.Culture.MaxRank,
            About = e.TryGetProperty("about", out var ab) ? ab.GetString() ?? "" : "",
            RoofMaterials = Materials(mats, "roofs", id, World.RoofMaterials.All.Select(m => m.Name).ToArray()),
            Behaviour = behaviour,
            Biomes = biomes,
            Height = (float)habitat.GetProperty("height").GetDouble(),
            Flat = (float)habitat.GetProperty("flat").GetDouble(),
            Water = (float)habitat.GetProperty("water").GetDouble(),
            Aquatic = habitat.TryGetProperty("aquatic", out var aq) && aq.GetBoolean(),
            Culture = culture,
            Perks = perks,
            Storeys = build.TryGetProperty("storeys", out var st) ? Math.Clamp(st.GetInt32(), 1, CivRules.MaxStoreys) : 2,
            Delve = build.TryGetProperty("delve", out var dv) ? Math.Clamp(dv.GetInt32(), 0, 3) : 0,
            Shallows = build.TryGetProperty("shallows", out var sh) ? Math.Clamp((float)sh.GetDouble(), 0f, 3f) : 0f,
            Underwater = underwater,
            Style = build.TryGetProperty("style", out var sy) ? sy.GetString() switch
            {
                "halls" => CivStyle.Halls, "sky" => CivStyle.Sky, "reef" => CivStyle.Reef,
                var bad => throw Bad($"people {id}: unknown build style '{bad}' (halls, sky, reef)"),
            } : CivStyle.Halls,
            Plaza = (float)build.GetProperty("plaza").GetDouble(),
            Density = Range(build, "density", id),
            Straightness = Range(build, "straightness", id),
            Spread = Range(build, "spread", id),
            Floors = Materials(mats, "floors", id, World.FloorMaterials.All.Select(m => m.Name).ToArray()),
            Roads = Materials(mats, "roads", id, World.FloorMaterials.All.Select(m => m.Name).ToArray()),
            WallMaterials = Materials(mats, "walls", id, World.WallMaterials.All.Select(m => m.Name).ToArray()),
            Attitudes = attitudes,
            Customs = e.TryGetProperty("customs", out var cu) ? cu.EnumerateObject().ToDictionary(kv => kv.Name, kv => Math.Max(0f, (float)kv.Value.GetDouble())) : new Dictionary<string, float>(),
            Farming = Math.Clamp((float)ways.GetProperty("farming").GetDouble(), 0f, 1f),
            Crops = crops,
            Trades = trades,
            Expansion = Range(temper, "expansion", id),
            Pride = Range(temper, "pride", id),
            Openness = Range(temper, "openness", id),
            CivNames = Strings(names, "civ", id),
            First = Strings(names, "first", id),
            Last = Strings(names, "last", id),
            SiteNames = Strings(names, "site", id),
        };
    }

    private static Leaning Range(JsonElement e, string key, string id)
    {
        var a = e.GetProperty(key).EnumerateArray().Select(x => (float)x.GetDouble()).ToArray();
        if (a.Length != 2 || a[0] > a[1] || a[0] < 0 || a[1] > 1) throw Bad($"'{id}': '{key}' must be [lo, hi] within 0..1");
        return new Leaning(a[0], a[1]);
    }

    private static int[] Materials(JsonElement e, string key, string id, string[] names)
    {
        var list = new List<int>();
        foreach (var x in e.GetProperty(key).EnumerateArray())
        {
            int i = Array.IndexOf(names, x.GetString());
            if (i <= 0 && !(i == 0 && key == "walls")) throw Bad($"'{id}': unknown {key} material '{x.GetString()}'");
            list.Add(i);
        }
        if (list.Count == 0) throw Bad($"'{id}': no {key}");
        return list.ToArray();
    }

    private static string[] Strings(JsonElement e, string key, string id)
    {
        var a = e.GetProperty(key).EnumerateArray().Select(x => x.GetString()!).ToArray();
        if (a.Length == 0) throw Bad($"'{id}': no '{key}' names");
        return a;
    }
}

/// <summary>What a people is: a civilization led by champions, or wild folk living alone in lone sites.</summary>
public enum PeopleKind : byte { Civilization, Wild }

/// <summary>
/// A people's architecture (<c>build.style</c> in peoples.json; the user's call, December 2026: "each civilization should
/// really have entirely unique architecture that coincides with their societies"). <see cref="Halls"/>: storeyed halls
/// and great buildings of the old world, dug down into the rock where its people delve (the dwarves). <see cref="Sky"/>:
/// round halls and workshops raised as hovering platforms, each with a lift down, round great buildings, and streets laid
/// as rings round the heart joined by spokes, like crop circles (the aliens). <see cref="Reef"/>: stepped pagodas for
/// great buildings and torii gates over the streets (the kaijin).
/// </summary>
public enum CivStyle : byte { Halls, Sky, Reef }
