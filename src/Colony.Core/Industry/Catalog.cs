using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Colony.Core.Items;

namespace Colony.Core.Industry;

/// <summary>
/// The production tree: every item, workshop, station and recipe, loaded once from <c>data/tech-tree.json</c>
/// (embedded in this assembly). Indices follow file order, so the catalog is deterministic. Load errors
/// (unknown ids, bad counts, a station without recipes) throw with the offending entry named.
/// </summary>
public static class Catalog
{
    private static readonly Data D = Load();

    public static IReadOnlyList<ItemDef> Items => D.Items;
    public static IReadOnlyList<RoomType> Workshops => D.Workshops;
    /// <summary>The one room type that is not a workshop: where colonists live (see <see cref="Agents.Housing"/>).</summary>
    public static RoomType Home => D.Home!;
    /// <summary>Where folk live (see <see cref="Agents.Folk"/>): a district whose market crates its haulers fill.</summary>
    public static RoomType Hall => D.Hall!;
    /// <summary>A market: its crates serve every hall in reach (<see cref="Balance.FolkMarketReach"/>).</summary>
    public static RoomType Market => D.Market!;
    /// <summary>A monument: wonders and fine works shown in its crates draw pilgrims.</summary>
    public static RoomType Monument => D.Monument!;
    /// <summary>The rooms that aren't workshops, in build-menu order: home, hall, market, then the cultural sites.</summary>
    public static IEnumerable<RoomType> Civic => [D.Home!, D.Hall!, D.Market!, .. D.Cultures.Select(k => k.Room), D.Prison!, D.Hospital!, D.Court!];
    /// <summary>A prison: where captives are held (<see cref="Agents.Colonist.Fate"/>).</summary>
    public static RoomType Prison => D.Prison!;
    public static RoomType Hospital => D.Hospital!;
    /// <summary>A court: where a councillor or noble holds court (<see cref="Lore.Courts"/>), named per race.</summary>
    public static RoomType Court => D.Court!;
    /// <summary>The kinds of cultural site (library, temple ... gallery, guildhall): rooms that rise into monuments (<see cref="Industry.Culture"/>).</summary>
    public static IReadOnlyList<CultureKind> Cultures => D.Cultures;
    public static CultureKind CultureById(string id) => D.Cultures.FirstOrDefault(k => k.Id == id) ?? throw new KeyNotFoundException($"no culture kind '{id}'");
    /// <summary>Folk tiers, lowest first (the <c>folk</c> section of the tech tree).</summary>
    public static IReadOnlyList<Agents.FolkTier> FolkTiers => D.FolkTiers;
    /// <summary>A room type by id: a workshop, the home or the hall.</summary>
    public static RoomType RoomType(string id) => Civic.FirstOrDefault(t => t.Id == id) ?? Workshop(id);
    public static IReadOnlyList<PartType> Parts => D.Parts;
    public static IReadOnlyList<Recipe> Recipes => D.Recipes;
    /// <summary>Education level names, lowest first, in the display race's words (<see cref="Skin"/>).</summary>
    public static IReadOnlyList<string> EducationLevels => (uint)Skin < (uint)D.LevelSkins.Count ? D.LevelSkins[Skin] : D.Levels;

    // ---- Races: two skins over one simulation --------------------------------------------------------------

    /// <summary>The playable races (the tech tree's <c>races</c> section): each colony is one (<see cref="Agents.Faction.Race"/>).
    /// A race is a skin: names and looks differ; every rule, recipe and number is shared.</summary>
    public static IReadOnlyList<RaceDef> Races => D.Races;
    public static RaceDef Race(int index) => D.Races[Math.Clamp(index, 0, D.Races.Count - 1)];

    /// <summary>
    /// The race whose words names are shown in (the local player's colony; the game sets it). Presentation only: item,
    /// workshop, station, folk tier and education <c>Name</c>s read it, so the simulation must never decide anything by a
    /// name (ids do that) nor hash one. -1 (the default: tests, bench, playtests) shows the shared names.
    /// </summary>
    public static int Skin { get; set; } = -1;

    /// <summary>A name in the display race's words: its override, else the shared name.</summary>
    internal static string Skinned(string name, string[]? skins) =>
        skins != null && (uint)Skin < (uint)skins.Length && skins[Skin] is { } s ? s : name;

    /// <summary>A plant's name in the display race's words (aliens farm crops of their own: wheat is quillgrass to them).</summary>
    public static string PlantName(Nature.PlantKind kind, string shared) => PlantName(kind, shared, Skin);

    /// <summary>A plant's name in a given race's words (-1: the shared name).</summary>
    public static string PlantName(Nature.PlantKind kind, string shared, int race) =>
        (uint)kind < (uint)D.PlantSkins.Length && D.PlantSkins[(int)kind] is { } skins && (uint)race < (uint)skins.Length && skins[race] is { } s ? s : shared;

    /// <summary>The education level an education item teaches (by id: "scholar" -> 2), never by its shown name.</summary>
    public static int EducationOf(ItemType item)
    {
        int i = D.Levels.FindIndex(l => string.Equals(l, item.Id, StringComparison.OrdinalIgnoreCase));
        return i >= 0 ? i : throw new KeyNotFoundException($"Item '{item.Id}' teaches no education level");
    }

    public static ItemType Item(string id) =>
        D.ItemById.TryGetValue(id, out var t) ? t : throw new KeyNotFoundException($"No item '{id}' in the catalog");
    public static bool TryItem(string id, out ItemType t) => D.ItemById.TryGetValue(id, out t);
    public static RoomType Workshop(string id) =>
        D.WorkshopById.TryGetValue(id, out var w) ? w : throw new KeyNotFoundException($"No workshop '{id}' in the catalog");
    public static PartType Part(string id) =>
        D.PartById.TryGetValue(id, out var p) ? p : throw new KeyNotFoundException($"No part '{id}' in the catalog");
    /// <summary>The recipe that makes an item, or null for raw resources.</summary>
    public static Recipe? RecipeFor(ItemType t) => D.RecipeByOutput.GetValueOrDefault(t);

    public static int Education(string level)
    {
        int i = D.Levels.IndexOf(level);
        return i >= 0 ? i : throw new KeyNotFoundException($"No education level '{level}'");
    }

    public static string EducationName(int level) => EducationLevels[Math.Clamp(level, 0, D.Levels.Count - 1)];

    /// <summary>Parts every room can take, in build-menu order.</summary>
    public static IEnumerable<PartType> GenericParts => D.Parts.Where(p => p.Workshop is null);

    private sealed class Data
    {
        public readonly List<ItemDef> Items = new();
        public readonly List<RoomType> Workshops = new();
        public readonly List<PartType> Parts = new();
        public readonly List<Recipe> Recipes = new();
        public readonly List<string> Levels = new();
        public readonly Dictionary<string, ItemType> ItemById = new();
        public readonly Dictionary<string, RoomType> WorkshopById = new();
        public readonly Dictionary<string, PartType> PartById = new();
        public readonly Dictionary<ItemType, Recipe> RecipeByOutput = new();
        public readonly Dictionary<string, List<ItemType>> Fixtures = new();
        public RoomType? Home;
        public RoomType? Hall, Market, Monument, Prison, Hospital, Court;
        public readonly List<CultureKind> Cultures = new();
        public readonly List<Agents.FolkTier> FolkTiers = new();
        public readonly List<RaceDef> Races = new();
        public readonly List<string[]> LevelSkins = new();
        public readonly string[]?[] PlantSkins = new string[]?[Nature.PlantInfo.KindCount];
    }

    private static Data Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("tech-tree.json")
                           ?? throw new InvalidDataException("tech-tree.json is not embedded in Colony.Core");
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;
        var d = new Data();

        foreach (var lv in root.GetProperty("educationLevels").EnumerateArray()) d.Levels.Add(lv.GetString()!);

        foreach (var e in root.GetProperty("items").EnumerateArray())
        {
            string id = Str(e, "id");
            if (d.ItemById.ContainsKey(id)) throw Bad($"item '{id}' is defined twice");
            if (d.Items.Count > ushort.MaxValue) throw Bad("too many items");
            var type = new ItemType((ushort)d.Items.Count);
            string category = Str(e, "category");
            bool isRaw = category == "raw";
            d.Items.Add(new ItemDef
            {
                Type = type,
                Id = id,
                Name = Str(e, "name"),
                Category = category,
                Kind = Opt(e, "kind") switch
                {
                    null => ItemKind.Good,
                    "education" => ItemKind.Education,
                    "machine" => ItemKind.Machine,
                    "culture" => ItemKind.Culture,
                    var k => throw Bad($"item '{id}': unknown kind '{k}'"),
                },
                Model = Opt(e, "model") ?? "crates",
                Color = Opt(e, "color") is { } hex ? ParseColor(hex, id) : 0xff00ff,
                StackLimit = Int(e, "stack") ?? (isRaw ? 25 : 40),
                Keep = Int(e, "keep") ?? 0,
                Weight = e.TryGetProperty("weight", out var kg) ? (float)kg.GetDouble() : DefaultWeight(category),
                Source = Opt(e, "source"),
                Uses = e.TryGetProperty("uses", out var uses) ? uses.EnumerateArray().Select(u => u.GetString()!).ToList() : [],
                Need = NeedOf(e),
                Nutrition = Int(e, "food") ?? 0,
                Fixture = Opt(e, "fixture"),
                FixtureTier = Int(e, "tier") ?? 0,
                Wear = Int(e, "wear") ?? 0,
                Place = Opt(e, "place"),
                Renown = Int(e, "renown") ?? 0,
                Worth = e.TryGetProperty("worth", out var worth) ? (float)worth.GetDouble() : 1f,
                Material = Opt(e, "material"),
                Gear = Opt(e, "gear"),
                Damage = Int(e, "damage") ?? 0,
                Cooldown = Int(e, "cooldown") ?? 0,
                Reach = Int(e, "reach") ?? 1,
                Cleave = Int(e, "cleave") ?? 1,
                Pierce = Int(e, "pierce") ?? 0,
                Wound = WoundOf(Opt(e, "wound"), id),
                TwoHanded = (Int(e, "hands") ?? 1) == 2,
                Protect = Int(e, "protect") ?? 0,
                Block = Int(e, "block") ?? 0,
            });
            var def = d.Items[^1];
            switch (def.Gear)
            {
                case null: break;
                case "weapon" when def.Damage > 0 && def.Cooldown > 0 && def.Reach >= 1 && def.Cleave >= 1: break;
                case "body" when def.Protect > 0: break;
                case "shield" when def.Block is > 0 and < 100: break;
                default: throw Bad($"item '{id}': gear '{def.Gear}' needs weapon (damage, cooldown), body (protect) or shield (block 1-99) stats");
            }
            if ((d.Items[^1].Fixture != null) != (d.Items[^1].FixtureTier > 0 && d.Items[^1].Wear > 0))
                throw Bad($"item '{id}': a fixture needs 'fixture', 'tier' and 'wear' together");
            if ((d.Items[^1].Need == "food") != (d.Items[^1].Nutrition > 0))
                throw Bad($"item '{id}': a food needs both a 'need: food' use and a 'food' value");
            d.ItemById[id] = type;
        }

        foreach (var e in root.GetProperty("workshops").EnumerateArray())
        {
            string id = Str(e, "id");
            var w = new RoomType
            {
                Index = d.Workshops.Count,
                Id = id,
                Name = Str(e, "name"),
                About = Opt(e, "about") ?? "",
                Color = Opt(e, "color") is { } hex ? ParseColor(hex, id) : 0xffffff,
                Later = e.TryGetProperty("later", out var later) ? later.EnumerateArray().Select(u => u.GetString()!).ToList() : [],
            };
            d.Workshops.Add(w);
            d.WorkshopById[id] = w;
            foreach (var s in e.GetProperty("stations").EnumerateArray())
            {
                string sid = Str(s, "id");
                var build = s.TryGetProperty("build", out var b)
                    ? b.EnumerateArray().Select(m => ItemRef(d, m.GetString()!, $"station '{id}.{sid}' build")).ToList()
                    : new List<ItemType>();
                var part = new PartType
                {
                    Index = d.Parts.Count,
                    Id = $"{id}.{sid}",
                    Name = Str(s, "name"),
                    Role = PartRole.Machine,
                    Workshop = w,
                    Model = Opt(s, "model") ?? sid,
                    Build = build,
                    SizeNames = s.TryGetProperty("sizeNames", out var sn) ? sn.EnumerateArray().Select(n => n.GetString()!).ToList() : [],
                    Indoors = s.TryGetProperty("indoors", out var indoors) && indoors.GetBoolean(),
                };
                AddPart(d, part);
                w.Stations.Add(part);
            }
        }

        // Parts any room can take.
        AddPart(d, new PartType { Index = d.Parts.Count, Id = "tool_rack", Name = "Tools", Role = PartRole.Auxiliary, Model = "tool_rack" });
        AddPart(d, new PartType { Index = d.Parts.Count, Id = "lantern", Name = "Lantern", Role = PartRole.Auxiliary, Model = "lantern" });
        AddPart(d, new PartType { Index = d.Parts.Count, Id = "input_crate", Name = "Input crate", Role = PartRole.Input, Model = "input_crate" });
        AddPart(d, new PartType { Index = d.Parts.Count, Id = "output_crate", Name = "Output crate", Role = PartRole.Output, Model = "output_crate" });

        // Recipes: parse, then compute tiers (needs every recipe) for default labour.
        var raw = new List<(JsonElement E, ItemType Output, List<Ingredient> Inputs, RoomType W, PartType S, int Edu)>();
        foreach (var e in root.GetProperty("recipes").EnumerateArray())
        {
            string outId = Str(e, "output");
            var output = ItemRef(d, outId, "recipe output");
            var w = d.WorkshopById.GetValueOrDefault(Str(e, "workshop")) ?? throw Bad($"recipe '{outId}': unknown workshop '{Str(e, "workshop")}'");
            string sid = Str(e, "station");
            var station = w.Stations.FirstOrDefault(s => s.Id == $"{w.Id}.{sid}") ?? throw Bad($"recipe '{outId}': workshop '{w.Id}' has no station '{sid}'");
            int edu = d.Levels.IndexOf(Str(e, "education"));
            if (edu < 0) throw Bad($"recipe '{outId}': unknown education '{Str(e, "education")}'");
            var inputs = new List<Ingredient>();
            foreach (var i in e.GetProperty("inputs").EnumerateArray())
            {
                string spec = i.GetString()!;
                int star = spec.IndexOf('*');
                string iid = star < 0 ? spec : spec[..star];
                int count = star < 0 ? 1 : int.Parse(spec[(star + 1)..], CultureInfo.InvariantCulture);
                if (count <= 0) throw Bad($"recipe '{outId}': bad count in '{spec}'");
                inputs.Add(new Ingredient(ItemRef(d, iid, $"recipe '{outId}' input"), count));
            }
            if (inputs.Count == 0) throw Bad($"recipe '{outId}' has no inputs");
            if (d.RecipeByOutput.ContainsKey(output) || raw.Any(r => r.Output == output)) throw Bad($"item '{outId}' has two recipes");
            // A raw resource may also be made (sand crushed from stone: dry sand is scarce on many maps); it stays raw.
            raw.Add((e, output, inputs, w, station, edu));
        }
        var byOutput = raw.ToDictionary(r => r.Output);
        var tiers = new Dictionary<ItemType, int>();
        int Tier(ItemType t, int depth)
        {
            if (tiers.TryGetValue(t, out int known)) return known;
            if (depth > 200) throw Bad($"recipe cycle through '{d.Items[t.Index].Id}'");
            int tier = byOutput.TryGetValue(t, out var r) ? 1 + r.Inputs.Max(i => Tier(i.Item, depth + 1)) : 0;
            tiers[t] = tier;
            return tier;
        }
        foreach (var item in d.Items)
        {
            item.Tier = Tier(item.Type, 0);
            if (!item.IsRaw && item.Kind != ItemKind.Culture && !byOutput.ContainsKey(item.Type)) throw Bad($"item '{item.Id}' is neither raw nor made by any recipe");
        }
        foreach (var (e, output, inputs, w, station, edu) in raw)
        {
            var recipe = new Recipe
            {
                Index = d.Recipes.Count,
                Output = output,
                OutCount = Int(e, "count") ?? 1,
                Inputs = inputs,
                WorkTicks = Int(e, "ticks") ?? Balance.RecipeTicks + Balance.RecipeTicksPerTier * tiers[output],
                Education = edu,
                Workshop = w,
                Station = station,
            };
            d.Recipes.Add(recipe);
            d.RecipeByOutput[output] = recipe;
            w.Recipes.Add(recipe);
            station.Recipes.Add(recipe);
        }
        foreach (var p in d.Parts)
            if (p.Role == PartRole.Machine && p.Recipes.Count == 0) throw Bad($"station '{p.Id}' has no recipes");
        d.Home = new RoomType { Index = d.Workshops.Count, Id = "home", Name = "Home", Color = 0x9ccf6a, About = "Where colonists live: its size sets what fits, its housing policy how it is furnished." };
        d.Hall = new RoomType { Index = d.Workshops.Count + 1, Id = "hall", Name = "Hall", Color = 0xd9a05b, About = "Where folk live, by the hundred: its size sets how many, the market crates you put in it what they get. Fed well, they rise in tier and send you trained colonists." };
        d.Market = new RoomType { Index = d.Workshops.Count + 2, Id = "market", Name = "Market", Color = 0xc9783c, About = "Market stalls for every hall in reach: its crates are stocked for all of them, and their folk walk over to shop. One market can feed a whole quarter of halls." };
        d.Monument = new RoomType { Index = d.Workshops.Count + 3, Id = "monument", Name = "Monument", Color = 0xb59be0, About = "Wonders and fine works shown in its crates bring renown: pilgrims walk in to see them, and some stay. Each kind counts once." };
        LoadFolk(d, root);
        LoadCulture(d, root);
        d.Prison = new RoomType { Index = d.Workshops.Count + 4 + d.Cultures.Count, Id = "prison", Name = "Prison", Color = 0x8c8a9e, About = "Where captives are held: prisoners wait in it, prison labourers sleep in it and come back to it from work, and slaves sleep in it. Captives held in no prison slip away far more often." };
        d.Hospital = new RoomType { Index = d.Workshops.Count + 5 + d.Cultures.Count, Id = "hospital", Name = "Hospital", Color = 0xd8e4ea, About = "Where the hurt are healed: beds brought to it become places for patients, who mend faster in them; its doctors treat them better than in the field, with medicine from its crates." };
        d.Court = new RoomType { Index = d.Workshops.Count + 6 + d.Cultures.Count, Id = "court", Name = "Court", Color = 0x9a4fc4, About = "Where a councillor or noble holds court: give it to a seat or a title in the Council window. Its crates ask for a throne, a table, rugs, hangings and lamps of the tier you set, and treasure for show; statues, relics and fine floors and walls make it grander. A councillor needs one to hold their seat fully, a noble one grand enough for their tier for their sphere to reach." };
        LoadRaces(d, root);
        // Home fixtures: each slot's tiers run 1..n without gaps, and every fixture can be made.
        foreach (var group in d.Items.Where(i => i.Fixture != null).GroupBy(i => i.Fixture!))
        {
            var levels = group.Select(i => i.FixtureTier).Distinct().Order().ToList();
            if (levels[0] != 1 || levels[^1] != levels.Count) throw Bad($"fixture '{group.Key}': tiers must run 1..n, got {string.Join(", ", levels)}");
            foreach (var i in group)
                if (!d.RecipeByOutput.ContainsKey(i.Type)) throw Bad($"fixture '{i.Id}' has no recipe");
            d.Fixtures[group.Key] = group.OrderBy(i => i.FixtureTier).ThenBy(i => i.Type.Index).Select(i => i.Type).ToList();
        }
        return d;
    }

    /// <summary>The folk tiers: each adds needs, each need names the goods that meet it (all known items).</summary>
    private static void LoadFolk(Data d, JsonElement root)
    {
        if (!root.TryGetProperty("folk", out var folk)) throw Bad("missing 'folk'");
        foreach (var t in folk.GetProperty("tiers").EnumerateArray())
        {
            string id = Str(t, "id");
            var needs = new List<Agents.FolkNeed>();
            foreach (var n in t.GetProperty("needs").EnumerateArray())
            {
                var items = n.GetProperty("items").EnumerateArray().Select(i => ItemRef(d, i.GetString()!, $"folk need '{Str(n, "id")}'")).ToList();
                double perDay = n.GetProperty("perDay").GetDouble();
                if (items.Count == 0 || perDay <= 0) throw Bad($"folk need '{Str(n, "id")}' needs items and a positive perDay");
                needs.Add(new Agents.FolkNeed
                {
                    Id = Str(n, "id"), Name = Str(n, "name"), Items = items, Tier = d.FolkTiers.Count,
                    PerDayMilli = (int)Math.Round(perDay * 1000), Food = items.All(i => d.Items[i.Index].Nutrition > 0),
                });
            }
            d.FolkTiers.Add(new Agents.FolkTier
            {
                Index = d.FolkTiers.Count, Id = id, Name = Str(t, "name"), Needs = needs,
                Education = Math.Clamp(Int(t, "education") ?? 0, 0, d.Levels.Count - 1),
                Color = Opt(t, "color") is { } hex ? ParseColor(hex, id) : 0xffffff,
            });
        }
        if (d.FolkTiers.Count == 0) throw Bad("folk: no tiers");
    }

    /// <summary>
    /// The cultural sites (the tech tree's <c>culture</c> section): a room type each (the gallery reuses the monument room,
    /// so old saves keep theirs), with upkeep per rank, keystones and gifts. Every item must exist, every rank listed.
    /// </summary>
    private static void LoadCulture(Data d, JsonElement root)
    {
        if (!root.TryGetProperty("culture", out var culture)) throw Bad("missing 'culture'");
        foreach (var e in culture.GetProperty("kinds").EnumerateArray())
        {
            string id = Str(e, "id");
            var good = ItemRef(d, Str(e, "good"), $"culture '{id}' good");
            var goodDef = d.Items[good.Index];
            if (goodDef.Kind != ItemKind.Culture) throw Bad($"culture '{id}': its good '{goodDef.Id}' needs \"kind\": \"culture\"");
            var keys = new (ItemType, int)[Culture.MaxRank];
            if (e.TryGetProperty("keystones", out var ks))
                foreach (var kv in ks.EnumerateObject())
                {
                    if (!int.TryParse(kv.Name, out int rank) || rank < 2 || rank > Culture.MaxRank) throw Bad($"culture '{id}' keystone rank '{kv.Name}' (2..{Culture.MaxRank})");
                    var parts = kv.Value.GetString()!.Split('*');
                    keys[rank - 1] = (ItemRef(d, parts[0], $"culture '{id}' keystone"), parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 1);
                }
            var perks = new List<CulturePerk>();
            foreach (var kv in e.GetProperty("perks").EnumerateObject())
            {
                if (!Enum.TryParse<Gift>(kv.Name, ignoreCase: true, out var g) || !Enum.IsDefined(g)) throw Bad($"culture '{id}': unknown perk '{kv.Name}'");
                var v = kv.Value.EnumerateArray().Select(x => x.GetInt32()).ToArray();
                if (v.Length != Culture.MaxRank || v.Any(x => x <= 0)) throw Bad($"culture '{id}' perk '{kv.Name}': needs {Culture.MaxRank} positive values");
                if (perks.Any(p => p.Gift == g)) throw Bad($"culture '{id}': perk '{kv.Name}' twice");
                perks.Add(new CulturePerk { Index = perks.Count, Gift = g, Values = v });
            }
            if (perks.Count == 0) throw Bad($"culture '{id}': no perks");
            uint color = Opt(e, "color") is { } hex ? ParseColor(hex, id) : 0xffffff;
            int index = id == "monument" ? d.Monument!.Index : d.Workshops.Count + 4 + d.Cultures.Count;
            var room = new RoomType { Index = index, Id = id, Name = Str(e, "name"), Color = color, About = Str(e, "about") };
            if (id == "monument") d.Monument = room; // the gallery keeps the old monument room's id, so old saves keep theirs

            // Its stations: machines of this room only, each making its good from goods delivered to its crates.
            int tier = 0;
            foreach (var s in e.GetProperty("stations").EnumerateArray())
            {
                string sid = Str(s, "id");
                var build = s.TryGetProperty("build", out var b)
                    ? b.EnumerateArray().Select(m => ItemRef(d, m.GetString()!, $"station '{id}.{sid}' build")).ToList()
                    : new List<ItemType>();
                var part = new PartType
                {
                    Index = d.Parts.Count, Id = $"{id}.{sid}", Name = Str(s, "name"), Role = PartRole.Machine, Workshop = room,
                    Model = Opt(s, "model") ?? sid, Build = build,
                };
                AddPart(d, part);
                room.Stations.Add(part);
                foreach (var r in s.GetProperty("recipes").EnumerateArray())
                {
                    int edu = d.Levels.IndexOf(Str(r, "education"));
                    if (edu < 0) throw Bad($"station '{part.Id}': unknown education '{Str(r, "education")}'");
                    var inputs = new List<Ingredient>();
                    foreach (var i in r.GetProperty("inputs").EnumerateArray())
                    {
                        string spec = i.GetString()!;
                        int star = spec.IndexOf('*');
                        int count = star < 0 ? 1 : int.Parse(spec[(star + 1)..], CultureInfo.InvariantCulture);
                        var item = ItemRef(d, star < 0 ? spec : spec[..star], $"station '{part.Id}' input");
                        if (count <= 0 || d.Items[item.Index].Kind != ItemKind.Good) throw Bad($"station '{part.Id}': bad input '{spec}'");
                        inputs.Add(new Ingredient(item, count));
                    }
                    if (inputs.Count == 0) throw Bad($"station '{part.Id}': a recipe without inputs");
                    int t = 1 + inputs.Max(i => d.Items[i.Item.Index].Tier);
                    tier = Math.Max(tier, t);
                    var recipe = new Recipe
                    {
                        Index = d.Recipes.Count, Output = good, OutCount = Int(r, "count") ?? 1, Inputs = inputs,
                        WorkTicks = Int(r, "ticks") ?? Balance.RecipeTicks + Balance.RecipeTicksPerTier * t,
                        Education = edu, Workshop = room, Station = part,
                    };
                    d.Recipes.Add(recipe);
                    room.Recipes.Add(recipe);
                    part.Recipes.Add(recipe);
                    d.RecipeByOutput.TryAdd(good, recipe); // "what makes it": the first of its stations
                }
                if (part.Recipes.Count == 0) throw Bad($"station '{part.Id}' has no recipes");
            }
            if (room.Stations.Count == 0) throw Bad($"culture '{id}': no stations");
            goodDef.Tier = tier;
            GreatWork? great = null;
            if (e.TryGetProperty("great", out var gw))
            {
                var items = gw.GetProperty("items").EnumerateArray().Select(i =>
                {
                    var parts = i.GetString()!.Split('*');
                    return (ItemRef(d, parts[0], $"culture '{id}' great work"), parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 1);
                }).ToList();
                string[]? skins = null;
                foreach (var (race, key) in new[] { (0, "dwarves"), (1, "aliens") })
                    if (Opt(gw, key) is { } n) { skins ??= new string[2]; skins[race] = n; }
                great = new GreatWork
                {
                    Name = Str(gw, "name"), Skins = skins, About = Str(gw, "about"), Items = items,
                    Store = Int(gw, "store") ?? 500, Renown = Int(gw, "renown") ?? 10,
                };
            }
            int seats = Int(e, "seats") ?? 1;
            if (seats < 1) throw Bad($"culture '{id}': seats must be 1 or more");
            var kind = new CultureKind { Index = d.Cultures.Count, Id = id, Room = room, Glyph = Opt(e, "glyph") ?? "♦", Good = good, Keystones = keys, Perks = perks, Great = great,
                Seats = seats, PaysCharters = e.TryGetProperty("paysCharters", out var pays) && pays.GetBoolean() };
            if (e.TryGetProperty("works", out var wk)) kind.Works = LoadWorks(d, wk, id, room);
            room.Culture = kind;
            d.Cultures.Add(kind);
        }
        if (!d.Cultures.Any(k => k.Id == "monument")) throw Bad("culture: the 'monument' kind (the gallery) is missing");
        foreach (var item in d.Items)
            if (item.Kind == ItemKind.Culture && !d.Cultures.Any(k => k.Good == item.Type)) throw Bad($"item '{item.Id}' is a culture good no site makes");
    }

    /// <summary>A culture kind's works of the chronicle (its "works"): which of its stations makes them, which keeps them and
    /// how many each size holds, who may make them, how long it takes, what they are called per race.</summary>
    private static Lore.WorksDef LoadWorks(Data d, JsonElement e, string id, RoomType room)
    {
        if (!Enum.TryParse<Lore.WorkForm>(Str(e, "form"), ignoreCase: true, out var form) || !Enum.IsDefined(form)) throw Bad($"culture '{id}': unknown works form '{Str(e, "form")}'");
        PartType Station(string key) => room.Stations.FirstOrDefault(p => p.Id == $"{id}.{Str(e, key)}") ?? throw Bad($"culture '{id}' works: no station '{Str(e, key)}'");
        int edu = d.Levels.IndexOf(Opt(e, "education") ?? d.Levels[0]);
        if (edu < 0) throw Bad($"culture '{id}' works: unknown education '{Str(e, "education")}'");
        var races = new[] { "dwarves", "aliens", "kaijin" };
        var names = new string?[races.Length];
        var titles = new string?[races.Length];
        for (int r = 0; r < races.Length; r++)
        {
            names[r] = Opt(e, races[r]);
            titles[r] = Opt(e, races[r] + "Title");
        }
        string title = Str(e, "title");
        if (!title.Contains("{deed}", StringComparison.OrdinalIgnoreCase)) throw Bad($"culture '{id}' works: a title needs {{deed}}");
        return new Lore.WorksDef
        {
            Form = form, Make = Station("make"), Keep = Station("keep"), Slots = Math.Max(1, Int(e, "slots") ?? 4), Education = edu,
            Ticks = Math.Max(1, Int(e, "ticks") ?? 900), MinWeight = Math.Clamp(Int(e, "minWeight") ?? 1, 1, 3), Culture = Int(e, "culture") ?? 0,
            Noun = Str(e, "name"), Nouns = names, Title = title, Titles = titles,
        };
    }

    /// <summary>
    /// The races and their skins: per race, names for items, workshops and civic rooms (and their blurbs), stations,
    /// folk tiers, folk needs and education levels. Whatever a race doesn't name keeps the shared name (charcoal is
    /// charcoal to everyone). Every key must name something that exists, so a renamed id can't leave a skin stale.
    /// </summary>
    private static RaceBody LoadBody(JsonElement e, string id)
    {
        var swim = e.GetProperty("swim").EnumerateArray().Select(x => x.GetInt32()).ToArray();
        int cap = e.GetProperty("swimCap").GetInt32();
        if (swim.Length != 2 || swim[0] < 0 || swim[0] > swim[1] || swim[1] > cap || cap > 100) throw Bad($"race '{id}': body.swim must be [low, high] with low <= high <= swimCap <= 100");
        float Num(string key, float fallback) => e.TryGetProperty(key, out var v) ? v.GetSingle() : fallback;
        var b = new RaceBody
        {
            SwimLow = swim[0], SwimHigh = swim[1], SwimCap = cap,
            Breath = e.TryGetProperty("breath", out var br) ? br.GetInt32() : 300,
            Gills = e.TryGetProperty("gills", out var g) && g.GetBoolean(),
            LandStep = Num("landStep", 1f), SwimStep = Num("swimStep", 1f),
            Harm = LoadHarm(e, id),
            Healing = Num("healing", 1f), Pain = Num("pain", 1f), Immunity = Num("immunity", 1f), Blood = Num("blood", 1f),
            Regrows = e.TryGetProperty("regrows", out var rg) && rg.GetBoolean(),
            Hardiness = e.TryGetProperty("hardiness", out var hd) ? hd.GetString() ?? "" : "",
        };
        if (b.Breath < 20 || b.LandStep is < 0.5f or > 3f || b.SwimStep is < 0.3f or > 3f) throw Bad($"race '{id}': body out of range");
        if (new[] { b.Healing, b.Pain, b.Immunity, b.Blood }.Any(v => v is < 0.3f or > 3f)) throw Bad($"race '{id}': body healing, pain, immunity and blood must be 0.3..3");
        return b;
    }

    /// <summary>A weapon's <c>wound</c> (blunt if left out).</summary>
    private static Agents.DamageType WoundOf(string? wound, string id)
    {
        if (wound is null) return Agents.DamageType.Blunt;
        int t = Array.IndexOf(Agents.Anatomy.DamageIds, wound);
        return t >= 0 ? (Agents.DamageType)t : throw Bad($"item '{id}': wound '{wound}' is not a damage type ({string.Join(", ", Agents.Anatomy.DamageIds)})");
    }

    /// <summary>A race's <c>harm</c>: what it takes from each damage type (cut, stab, blunt, bite, burn, frost; 1 if left out).</summary>
    private static float[] LoadHarm(JsonElement body, string id)
    {
        var harm = new float[Agents.Anatomy.DamageTypes];
        Array.Fill(harm, 1f);
        if (!body.TryGetProperty("harm", out var h)) return harm;
        foreach (var kv in h.EnumerateObject())
        {
            int t = Array.IndexOf(Agents.Anatomy.DamageIds, kv.Name);
            if (t < 0) throw Bad($"race '{id}': body.harm '{kv.Name}' is not a damage type ({string.Join(", ", Agents.Anatomy.DamageIds)})");
            float v = kv.Value.GetSingle();
            if (v is < 0.2f or > 3f) throw Bad($"race '{id}': body.harm.{kv.Name} must be 0.2..3");
            harm[t] = v;
        }
        return harm;
    }

    private static void LoadRaces(Data d, JsonElement root)
    {
        if (!root.TryGetProperty("races", out var races)) throw Bad("missing 'races'");
        var list = races.GetProperty("list").EnumerateArray().ToList();
        if (list.Count == 0) throw Bad("races: none");
        int n = list.Count;
        string[] Put(string[]? skins, int race, string name) { skins ??= new string[n]; skins[race] = name; return skins; }
        for (int r = 0; r < n; r++)
        {
            var e = list[r];
            string id = Str(e, "id");
            var levels = e.TryGetProperty("education", out var lv) ? lv.EnumerateArray().Select(x => x.GetString()!).ToArray() : d.Levels.ToArray();
            if (levels.Length != d.Levels.Count) throw Bad($"race '{id}': education needs {d.Levels.Count} names");
            d.LevelSkins.Add(levels);
            d.Races.Add(new RaceDef
            {
                Index = r, Id = id, Name = Str(e, "name"), Colonist = Str(e, "colonist"), Colonists = Str(e, "colonists"),
                Folk = Str(e, "folk"), FolkPlural = Str(e, "folkPlural"), About = Str(e, "about"),
                Color = Opt(e, "color") is { } hex ? ParseColor(hex, id) : 0xffffff,
                NameStyle = Opt(e, "nameStyle") ?? id,
                Look = Opt(e, "look") ?? id,
                Monument = Opt(e, "monument") ?? "Monument",
                Body = e.TryGetProperty("body", out var body) ? LoadBody(body, id) : new(),
                Playable = !e.TryGetProperty("playable", out var play) || play.GetBoolean(),
                Seasons = e.TryGetProperty("seasons", out var sn) ? sn.EnumerateArray().Select(x => x.GetString() ?? "").ToArray() : Lore.Calendar.PlainSeasons,
            });
            if (d.Races[^1].Seasons.Length != 4 || d.Races[^1].Seasons.Any(string.IsNullOrWhiteSpace)) throw Bad($"race '{id}': seasons needs 4 names, spring first");
            if (e.TryGetProperty("items", out var items))
                foreach (var kv in items.EnumerateObject())
                {
                    var def = d.Items[ItemRef(d, kv.Name, $"race '{id}' items").Index];
                    def.Skins = Put(def.Skins, r, kv.Value.GetString()!);
                }
            if (e.TryGetProperty("workshops", out var ws))
                foreach (var kv in ws.EnumerateObject())
                {
                    var w = kv.Name switch
                    {
                        "home" => d.Home!, "hall" => d.Hall!, "market" => d.Market!, "prison" => d.Prison!, "hospital" => d.Hospital!, "court" => d.Court!,
                        var k when d.Cultures.FirstOrDefault(c => c.Id == k) is { } ck => ck.Room,
                        var k => d.WorkshopById.GetValueOrDefault(k) ?? throw Bad($"race '{id}': unknown workshop '{k}'"),
                    };
                    var v = kv.Value;
                    w.Skins = Put(w.Skins, r, v.ValueKind == JsonValueKind.String ? v.GetString()! : Str(v, "name"));
                    if (v.ValueKind == JsonValueKind.Object && Opt(v, "about") is { } about) w.AboutSkins = Put(w.AboutSkins, r, about);
                }
            if (e.TryGetProperty("stations", out var st))
                foreach (var kv in st.EnumerateObject())
                {
                    var p = d.PartById.GetValueOrDefault(kv.Name) ?? throw Bad($"race '{id}': unknown station '{kv.Name}'");
                    p.Skins = Put(p.Skins, r, kv.Value.GetString()!);
                }
            if (e.TryGetProperty("plants", out var pl))
                foreach (var kv in pl.EnumerateObject())
                {
                    if (!Enum.TryParse<Nature.PlantKind>(kv.Name, ignoreCase: true, out var kind) || !Enum.IsDefined(kind)) throw Bad($"race '{id}': unknown plant '{kv.Name}'");
                    d.PlantSkins[(int)kind] = Put(d.PlantSkins[(int)kind], r, kv.Value.GetString()!);
                }
            if (e.TryGetProperty("folkTiers", out var ft))
                foreach (var kv in ft.EnumerateObject())
                {
                    var t = d.FolkTiers.FirstOrDefault(x => x.Id == kv.Name) ?? throw Bad($"race '{id}': unknown folk tier '{kv.Name}'");
                    t.Skins = Put(t.Skins, r, kv.Value.GetString()!);
                }
            if (e.TryGetProperty("folkNeeds", out var fn))
                foreach (var kv in fn.EnumerateObject())
                {
                    var need = d.FolkTiers.SelectMany(x => x.Needs).FirstOrDefault(x => x.Id == kv.Name) ?? throw Bad($"race '{id}': unknown folk need '{kv.Name}'");
                    need.Skins = Put(need.Skins, r, kv.Value.GetString()!);
                }
        }
        // Education items are named for the level they teach, in each race's words.
        foreach (var item in d.Items.Where(i => i.Kind == ItemKind.Education))
        {
            int level = d.Levels.FindIndex(l => string.Equals(l, item.Id, StringComparison.OrdinalIgnoreCase));
            if (level < 0) throw Bad($"education item '{item.Id}' names no education level");
            item.Skins = d.LevelSkins.Select(l => l[level]).ToArray();
        }
    }

    /// <summary>Home fixture slots ("bed", "furniture", ...) and the items that fill each, lowest tier first.</summary>
    public static IReadOnlyDictionary<string, List<ItemType>> Fixtures => D.Fixtures;

    /// <summary>Tier names for home fixtures (index = tier).</summary>
    public static readonly string[] FixtureTiers = ["none", "humble", "comfortable", "fine"];

    private static void AddPart(Data d, PartType p)
    {
        if (!d.PartById.TryAdd(p.Id, p)) throw Bad($"part '{p.Id}' is defined twice");
        d.Parts.Add(p);
    }

    private static ItemType ItemRef(Data d, string id, string where) =>
        d.ItemById.TryGetValue(id, out var t) ? t : throw Bad($"{where}: unknown item '{id}'");

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.GetString() is { } s ? s : throw Bad($"missing '{name}' in {e}");
    private static string? Opt(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetString() : null;
    private static int? Int(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetInt32() : null;

    /// <summary>Kg a unit for items the catalog gives no weight: by category (furniture heavy, food and cloth light).</summary>
    private static float DefaultWeight(string category) => category switch
    {
        "raw" or "metal" or "military" => 3,
        "material" or "mechanism" => 2,
        "home" => 5,
        "wonder" => 30,
        "arcane" or "provision" or "textile" or "knowledge" => 0.5f,
        _ => 1, // components, culture
    };

    /// <summary>"need: household goods (high society)" -> "household goods".</summary>
    private static string? NeedOf(JsonElement e)
    {
        if (!e.TryGetProperty("uses", out var uses)) return null;
        foreach (var u in uses.EnumerateArray())
            if (u.GetString() is { } s && s.StartsWith("need: "))
            {
                string need = s["need: ".Length..];
                int paren = need.IndexOf(" (", StringComparison.Ordinal);
                return (paren >= 0 ? need[..paren] : need).Trim();
            }
        return null;
    }

    private static uint ParseColor(string hex, string owner)
    {
        var h = hex.TrimStart('#');
        if (h.Length != 6 || !uint.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint c))
            throw Bad($"'{owner}': bad colour '{hex}'");
        return c;
    }

    private static InvalidDataException Bad(string message) => new($"tech-tree.json: {message}");
}
