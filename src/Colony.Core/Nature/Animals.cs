using System.Reflection;
using System.Text.Json;
using Colony.Core.Combat;
using Colony.Core.Procedural;

namespace Colony.Core.Nature;

/// <summary>
/// How a kind of animal lives, flees and fights (docs/design/wildlife.md). Most animals of the wild behave alike, so a
/// kind is a behaviour at a size with a skin over it (<see cref="AnimalKind"/>): a new animal is a new entry in
/// <c>data/animals.json</c> and a model, never new rules.
/// </summary>
public enum AnimalBehaviour : byte
{
    /// <summary>Small and quick: bolts from people and predators long before they come near.</summary>
    Skittish,
    /// <summary>Herds that graze and run together from predators and from people who come close.</summary>
    Grazer,
    /// <summary>Big and slow: goes its way whatever comes near, and only ambles off when struck. Too big for most hunters.</summary>
    Gentle,
    /// <summary>Placid herds that let people walk among them (the beasts husbandry will tame), running only from predators and blows.</summary>
    Livestock,
    /// <summary>Grazes like a herd, but turns on whoever strikes it or its herd, charges people who come right up and stands up to predators.</summary>
    Defender,
    /// <summary>A big beast that warns those who come near (it stands and stares), charges those who come closer and fights anything that strikes it.</summary>
    Brute,
    /// <summary>Hunts smaller animals when hungry, alone or in packs; keeps away from people unless starved and finding one alone.</summary>
    Predator,
    /// <summary>A savage beast that comes for a colony (an event, never a roamer): it attacks people on sight until slain or driven off.</summary>
    Ravager,
}

public enum AnimalSize : byte { Small, Medium, Large }

/// <summary>Where a kind lives: on land, by the water (on land and in it), or in it (out of it, it flops for the water and dies).</summary>
public enum AnimalHabitat : byte { Land, Semiaquatic, Aquatic }

/// <summary>The climates a kind lives in (by the temperature where it would come: cold under 5 °C, warm from 18).</summary>
[Flags]
public enum AnimalClimate : byte { Cold = 1, Temperate = 2, Warm = 4, Any = 7 }

/// <summary>The layer of the world a kind lives in (docs/design/wildlife.md, realms): the land and its waters, the deep caverns,
/// the abyss at the bottom of the world, or the sky islands. It comes only where colonists are in that layer.</summary>
public enum AnimalRealm : byte { Surface, Caverns, Abyss, Sky }

/// <summary>How often a kind turns up: rare are the exotic, mythic the creatures of legend (announced when first seen).</summary>
public enum AnimalRarity : byte { Common, Uncommon, Rare, Mythic }

/// <summary>
/// A kind of land animal: a <see cref="AnimalBehaviour"/> at an <see cref="AnimalSize"/>, its stats (from the two unless the
/// data overrides them), where it lives and how many come together. <see cref="Look"/> is the model's description, read
/// only by the game.
/// </summary>
public sealed record AnimalKind(
    int Index, string Id, string Name, string Plural, AnimalBehaviour Behaviour, AnimalSize Size, AnimalRarity Rarity,
    Biome[] Biomes, int GroupMin, int GroupMax, bool Water, bool Naive,
    int MaxHealth, Attack Attack, int Pace, int Armour, int Meat, string Look,
    AnimalHabitat Habitat = AnimalHabitat.Land, float Depth = 0f, AnimalClimate Climate = AnimalClimate.Any,
    AnimalRealm Realm = AnimalRealm.Surface, bool Flies = false)
{
    public bool IsPredator => Behaviour == AnimalBehaviour.Predator;
    public bool IsRavager => Behaviour == AnimalBehaviour.Ravager;
    /// <summary>Hunted by predators: everything that neither hunts nor ravages.</summary>
    public bool IsPrey => Behaviour is not (AnimalBehaviour.Predator or AnimalBehaviour.Ravager);
    /// <summary>Fights back when struck (the rest run).</summary>
    public bool FightsBack => Behaviour is AnimalBehaviour.Defender or AnimalBehaviour.Brute or AnimalBehaviour.Predator or AnimalBehaviour.Ravager;
    public bool Exotic => Rarity >= AnimalRarity.Rare;
    /// <summary>Lives in the water (fish, whales, squid): never leaves it but stranded.</summary>
    public bool IsAquatic => Habitat == AnimalHabitat.Aquatic;
    /// <summary>Swims as well as it walks (or better): aquatic and semiaquatic kinds.</summary>
    public bool Swims => Habitat != AnimalHabitat.Land;
    /// <summary>Lives below ground (the caverns or the abyss).</summary>
    public bool Deep => Realm is AnimalRealm.Caverns or AnimalRealm.Abyss;

    /// <summary>The climate a temperature (°C) is.</summary>
    public static AnimalClimate ClimateOf(float temperature) =>
        temperature < 5f ? AnimalClimate.Cold : temperature >= 18f ? AnimalClimate.Warm : AnimalClimate.Temperate;

    /// <summary>"a hare", "an okapi".</summary>
    public string A => ("aeiouAEIOU".Contains(Name[0]) ? "an " : "a ") + Name.ToLowerInvariant();
}

/// <summary>Every kind of animal, loaded once from <c>data/animals.json</c> (embedded in Colony.Core).</summary>
public static class Animals
{
    private static readonly Lazy<AnimalKind[]> Data = new(Load);

    public static IReadOnlyList<AnimalKind> All => Data.Value;

    public static AnimalKind ById(string id) =>
        Data.Value.FirstOrDefault(k => k.Id == id) ?? throw new KeyNotFoundException($"animals.json: no animal '{id}'");

    public static AnimalKind ByIndex(int index) => Data.Value[Math.Clamp(index, 0, Data.Value.Length - 1)];

    /// <summary>Stats a size gives before its behaviour shapes them: health, a blow, ticks a step, meat.</summary>
    private static (int Health, int Damage, int Cooldown, int Pace, int Meat) BySize(AnimalSize s) => s switch
    {
        AnimalSize.Small => (14, 3, 20, 5, 1),
        AnimalSize.Medium => (50, 7, 24, 6, 4),
        _ => (150, 16, 34, 8, 10),
    };

    private static InvalidDataException Bad(string message) => new($"animals.json: {message}");

    private static AnimalKind[] Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("animals.json")
                           ?? throw new InvalidDataException("animals.json is not embedded in Colony.Core");
        using var doc = JsonDocument.Parse(stream);
        var list = new List<AnimalKind>();
        foreach (var e in doc.RootElement.GetProperty("animals").EnumerateArray())
        {
            string id = e.GetProperty("id").GetString()!;
            if (list.Any(k => k.Id == id)) throw Bad($"'{id}' twice");
            T Enum<T>(string field) where T : struct, System.Enum =>
                System.Enum.TryParse<T>(e.GetProperty(field).GetString(), ignoreCase: true, out var v) ? v : throw Bad($"{id}: unknown {field} '{e.GetProperty(field).GetString()}'");
            var behaviour = Enum<AnimalBehaviour>("behaviour");
            var size = Enum<AnimalSize>("size");
            var rarity = Enum<AnimalRarity>("rarity");
            var biomes = (e.TryGetProperty("biomes", out var bl) ? bl.EnumerateArray().ToArray() : []).AsEnumerable().Select(b =>
                System.Enum.TryParse<Biome>(b.GetString(), ignoreCase: true, out var v) ? v : throw Bad($"{id}: unknown biome '{b.GetString()}'")).ToArray();
            var realm = e.TryGetProperty("realm", out _) ? Enum<AnimalRealm>("realm") : AnimalRealm.Surface;
            // The land's kinds live in its biomes; those of the other layers (caverns, abyss, sky) anywhere in theirs.
            if (biomes.Length == 0 && realm == AnimalRealm.Surface) throw Bad($"{id}: lives nowhere");
            if (biomes.Length > 0 && realm != AnimalRealm.Surface) throw Bad($"{id}: the {realm.ToString().ToLowerInvariant()} has no biomes");
            var group = e.GetProperty("group").EnumerateArray().Select(g => g.GetInt32()).ToArray();
            if (group.Length != 2 || group[0] < 1 || group[1] < group[0]) throw Bad($"{id}: group must be [min, max]");

            var (health, damage, cooldown, pace, meat) = BySize(size);
            switch (behaviour)
            {
                case AnimalBehaviour.Skittish: pace -= 1; break;              // quick to bolt
                case AnimalBehaviour.Gentle: pace += 4; damage = 0; break;   // slow, and never strikes
                case AnimalBehaviour.Predator: damage = damage * 6 / 5; break;
                case AnimalBehaviour.Ravager: health = health * 4 / 3; damage = damage * 4 / 3; break;
            }
            int Int(string field, int fallback) => e.TryGetProperty(field, out var v) ? v.GetInt32() : fallback;
            health = Int("health", health);
            pace = Int("pace", pace);
            int armour = Int("armour", 0);
            meat = Int("meat", meat);
            if (e.TryGetProperty("attack", out var atk))
            {
                var a = atk.EnumerateArray().Select(x => x.GetInt32()).ToArray();
                if (a.Length != 2 || a[1] < 1) throw Bad($"{id}: attack must be [damage, cooldown]");
                (damage, cooldown) = (a[0], a[1]);
            }
            if (health < 1 || pace < 1) throw Bad($"{id}: health and pace must be positive");
            bool Flag(string field) => e.TryGetProperty(field, out var v) && v.GetBoolean();
            string look = e.TryGetProperty("look", out var l) ? l.GetRawText() : "{}";
            var habitat = e.TryGetProperty("habitat", out _) ? Enum<AnimalHabitat>("habitat") : AnimalHabitat.Land;
            // Aquatic kinds live in the water's biomes (sea, lake, river), the rest on land's.
            foreach (var b in biomes)
                if ((b is Biome.Sea or Biome.Lake or Biome.River) != (habitat == AnimalHabitat.Aquatic))
                    throw Bad($"{id}: {(habitat == AnimalHabitat.Aquatic ? "an aquatic kind lives in sea, lake or river" : $"a {habitat.ToString().ToLowerInvariant()} kind lives on land, not in '{b}'")}");
            if (habitat == AnimalHabitat.Aquatic && behaviour == AnimalBehaviour.Ravager) throw Bad($"{id}: ravagers come over land");
            if (habitat != AnimalHabitat.Land && realm != AnimalRealm.Surface) throw Bad($"{id}: only the land's waters have water animals");
            bool flies = Flag("flies");
            if (flies && habitat == AnimalHabitat.Aquatic) throw Bad($"{id}: a fish doesn't fly");
            float depth = habitat != AnimalHabitat.Aquatic ? 0f
                : e.TryGetProperty("depth", out var dp) ? dp.GetSingle()
                : size switch { AnimalSize.Small => Balance.SwimDepthSmall, AnimalSize.Medium => Balance.SwimDepthMedium, _ => Balance.SwimDepthLarge };
            var climate = AnimalClimate.Any;
            if (e.TryGetProperty("climate", out var cl))
            {
                climate = 0;
                foreach (var c in cl.EnumerateArray())
                    climate |= System.Enum.TryParse<AnimalClimate>(c.GetString(), ignoreCase: true, out var v) ? v : throw Bad($"{id}: unknown climate '{c.GetString()}'");
                if (climate == 0) throw Bad($"{id}: lives in no climate");
            }
            list.Add(new AnimalKind(list.Count, id, e.GetProperty("name").GetString()!, e.GetProperty("plural").GetString()!,
                behaviour, size, rarity, biomes, group[0], group[1], Flag("water") || habitat == AnimalHabitat.Semiaquatic, Flag("naive"),
                health, new Attack(damage, cooldown, 1, 1, 0), pace, armour, meat, look, habitat, depth, climate, realm, flies));
        }
        if (list.Count == 0) throw Bad("no animals");
        return list.ToArray();
    }
}
