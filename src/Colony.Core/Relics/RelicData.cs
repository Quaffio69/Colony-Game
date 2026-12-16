using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Procedural;

namespace Colony.Core.Relics;

/// <summary>The kinds of relic (docs/design/relics.md). Each comes from one kind of monument.</summary>
public enum RelicKind : byte { Sword, Axe, Spear, Bow, Armour, Shield, Tome, Crown, Bed, Horn, Chalice, Idol, Lantern, Hammer, Staff }

/// <summary>How a relic is used: wielded, worn, carried, or laid in a room (a bed in a home, an idol in a monument).</summary>
public enum RelicSlot : byte { Weapon, Body, Shield, Carried, Installed }

/// <summary>Four tiers, each four times rarer and four times dearer than the last.</summary>
public enum Rarity : byte { Storied, Fabled, Legendary, Mythic }

/// <summary>
/// What a relic can do, each at a strength of 1..5 (or not at all). Many kinds share some (a sword and a bow may both burn);
/// the last ones only a mythic relic has, one each.
/// </summary>
public enum Trait : byte
{
    // Arms
    Flame, Frost, Storm, Thirst, Keen, Swift, Far, Doom, Mercy, Hunger, Echo, Stagger,
    // Armour and shields
    Ward, Fleet, Thorns, Mending, Undying, Phantom,
    // Carried
    Insight, MendingWord, Sunfire, Farsight, Tongues, Clarity, Wakeful, Sated, Joy, Command,
    // Laid in a room
    Restful, Dreams, Sanctuary, Pilgrimage, Hallowed,
    // Mythic only
    SecondDawn, HollowStep, Unmaking, Wither, Starfall, Beckoning, Gilding, ThousandCuts,
}

/// <summary>A kind of relic: what it is called (per race), how it is used, what it is made at, what it is worth and the
/// traits it may roll (a mythic one also one of <see cref="Mythic"/>).</summary>
public sealed record RelicKindDef(
    RelicKind Kind, string Dwarf, string Alien, string Glyph, RelicSlot Slot, string? Base, string Monument, int Worth, int Weight,
    Trait[] Pool, Trait[] Mythic, string[] DwarfNouns, string[] AlienNouns)
{
    /// <summary>The gear piece it fights as (a relic sword is a sword, and more), or null.</summary>
    public ItemType? Gear => Base is { } b ? Catalog.Item(b) : null;
    /// <summary>In a race's words: the aliens' (and any race drawn as them), else the dwarves' (the kaijin's own are to come).</summary>
    public string NameIn(int race) => (uint)race < (uint)Catalog.Races.Count && Catalog.Race(race).Look == "aliens" ? Alien : Dwarf;
    /// <summary>In the viewer's words (<see cref="Catalog.Skin"/>).</summary>
    public string Name => NameIn(Catalog.Skin);
}

/// <summary>A trait's name, what it does at a strength (once known) and the omen it shows before (mysterious).</summary>
public sealed record TraitDef(Trait Trait, string Name, string Omen, Func<int, string> Does, bool Binary = false);

/// <summary>The tables: kinds, traits, rarities and qualities (numbers that pace them are in <see cref="Balance"/>).</summary>
public static class RelicData
{
    public const int TraitCount = (int)Trait.ThousandCuts + 1;
    public const int KindCount = (int)RelicKind.Staff + 1;

    private static readonly Trait[] Blades = [Trait.Flame, Trait.Frost, Trait.Storm, Trait.Thirst, Trait.Keen, Trait.Swift, Trait.Doom, Trait.Mercy, Trait.Hunger, Trait.Echo, Trait.Stagger];
    private static readonly Trait[] Smiting = [Trait.ThousandCuts, Trait.Unmaking, Trait.HollowStep, Trait.Starfall];

    public static readonly RelicKindDef[] Kinds =
    [
        new(RelicKind.Sword, "Sword", "Sword", "†", RelicSlot.Weapon, "sword", "warhall", 160, 3, Blades, Smiting,
            ["fang", "brand", "edge", "bite", "reaver", "tongue"], ["Edge", "Vector", "Lance of Light", "Severance"]),
        new(RelicKind.Axe, "War Axe", "War Axe", "¶", RelicSlot.Weapon, "war_axe", "warhall", 170, 2,
            [Trait.Flame, Trait.Frost, Trait.Storm, Trait.Thirst, Trait.Keen, Trait.Doom, Trait.Hunger, Trait.Echo, Trait.Stagger], Smiting,
            ["cleaver", "hew", "splitter", "maw", "sunder"], ["Cleaver", "Divider", "Shear", "Fracture"]),
        new(RelicKind.Spear, "Spear", "Spear", "↑", RelicSlot.Weapon, "spear", "warhall", 140, 2,
            [Trait.Flame, Trait.Frost, Trait.Storm, Trait.Keen, Trait.Swift, Trait.Doom, Trait.Mercy, Trait.Echo, Trait.Stagger, Trait.Thirst], Smiting,
            ["thorn", "tooth", "sting", "lance", "spire"], ["Needle", "Spire", "Piercer", "Axis"]),
        new(RelicKind.Bow, "Bow", "Bow", "}", RelicSlot.Weapon, "bow", "warhall", 150, 2,
            [Trait.Flame, Trait.Frost, Trait.Storm, Trait.Keen, Trait.Swift, Trait.Far, Trait.Doom, Trait.Mercy, Trait.Echo, Trait.Hunger],
            [Trait.Starfall, Trait.Unmaking, Trait.Wither],
            ["song", "string", "wing", "reach", "whisper"], ["Arc", "Long Reach", "Quiet Line", "Trajectory"]),
        new(RelicKind.Armour, "Armour", "Armour", "[", RelicSlot.Body, "plate_armor", "warhall", 180, 2,
            [Trait.Ward, Trait.Fleet, Trait.Thorns, Trait.Mending, Trait.Undying, Trait.Phantom], [Trait.SecondDawn, Trait.Wither, Trait.HollowStep],
            ["mail", "ward", "shell", "hauberk", "skin"], ["Shell", "Carapace", "Second Skin", "Hull"]),
        new(RelicKind.Shield, "Shield", "Shield", "0", RelicSlot.Shield, "iron_shield", "warhall", 140, 1,
            [Trait.Ward, Trait.Thorns, Trait.Phantom, Trait.Undying, Trait.Mending], [Trait.SecondDawn, Trait.Wither],
            ["wall", "guard", "bulwark", "door", "moon"], ["Aegis", "Barrier", "Bulwark", "Null Field"]),
        new(RelicKind.Tome, "Grimoire", "Star Codex", "§", RelicSlot.Carried, null, "library", 200, 1,
            [Trait.Insight, Trait.MendingWord, Trait.Sunfire, Trait.Farsight, Trait.Tongues, Trait.Clarity, Trait.Wakeful],
            [Trait.Beckoning, Trait.Starfall, Trait.SecondDawn, Trait.Gilding],
            ["Book", "Grimoire", "Testament", "Canticle", "Ledger"], ["Codex", "Archive", "Recording", "Index"]),
        new(RelicKind.Crown, "Crown", "Circlet", "Φ", RelicSlot.Carried, null, "monument", 220, 2,
            [Trait.Tongues, Trait.Joy, Trait.Command, Trait.Clarity, Trait.Farsight], [Trait.Beckoning, Trait.Gilding],
            ["Crown", "Diadem", "Circlet", "Coronet"], ["Circlet", "Halo", "Crest", "Ring"]),
        new(RelicKind.Bed, "Canopy Bed", "Dream Pod", "Θ", RelicSlot.Installed, null, "monument", 190, 2,
            [Trait.Restful, Trait.Dreams, Trait.Sanctuary, Trait.Mending], [Trait.SecondDawn, Trait.Beckoning],
            ["Bed", "Couch", "Bower", "Rest"], ["Pod", "Cradle", "Stasis", "Cocoon"]),
        new(RelicKind.Horn, "Horn", "Resonator", "♪", RelicSlot.Carried, null, "meadhall", 150, 1,
            [Trait.Command, Trait.Joy, Trait.Sated, Trait.Wakeful, Trait.Stagger], [Trait.Beckoning, Trait.Wither, Trait.Starfall],
            ["Horn", "Hornblast", "Call", "Bellow"], ["Resonator", "Tone", "Chord", "Pulse"]),
        new(RelicKind.Chalice, "Chalice", "Vessel", "Ü", RelicSlot.Carried, null, "temple", 170, 2,
            [Trait.Sated, Trait.Mending, Trait.MendingWord, Trait.Joy, Trait.Insight], [Trait.SecondDawn, Trait.Gilding],
            ["Chalice", "Grail", "Cup", "Bowl"], ["Vessel", "Ampoule", "Phial", "Font"]),
        new(RelicKind.Idol, "Idol", "Effigy", "Ω", RelicSlot.Installed, null, "temple", 210, 1,
            [Trait.Hallowed, Trait.Pilgrimage, Trait.Sanctuary], [Trait.Beckoning, Trait.Wither],
            ["Idol", "Graven One", "Image", "Watcher"], ["Effigy", "Monolith", "Totem", "Watcher"]),
        new(RelicKind.Lantern, "Lantern", "Lumen", "¤", RelicSlot.Carried, null, "guildhall", 140, 1,
            [Trait.Farsight, Trait.Clarity, Trait.Wakeful, Trait.Sunfire], [Trait.HollowStep, Trait.Gilding, Trait.Starfall],
            ["Lantern", "Lamp", "Beacon", "Candle"], ["Lumen", "Glowglobe", "Beacon", "Lightwell"]),
        new(RelicKind.Hammer, "Forge-Hammer", "Fabricator", "¥", RelicSlot.Carried, null, "guildhall", 150, 1,
            [Trait.Clarity, Trait.Insight, Trait.Wakeful, Trait.Sated], [Trait.Gilding, Trait.Unmaking],
            ["Hammer", "Maul", "Anvil-Song", "Mallet"], ["Fabricator", "Assembler", "Press", "Lathe"]),
        new(RelicKind.Staff, "Staff", "Seed-Rod", "⌠", RelicSlot.Carried, null, "garden", 150, 1,
            [Trait.MendingWord, Trait.Mending, Trait.Joy, Trait.Sated, Trait.Fleet], [Trait.Wither, Trait.Beckoning, Trait.SecondDawn],
            ["Staff", "Rod", "Branch", "Root"], ["Seed-Rod", "Stem", "Tendril", "Graft"]),
    ];

    public static RelicKindDef Kind(RelicKind k) => Kinds[(int)k];


    public static readonly TraitDef[] Traits =
    [
        new(Trait.Flame, "Flame", "It is warm to the touch, always.", s => $"its blows burn for +{2 * s}, through any armour"),
        new(Trait.Frost, "Frost", "Rime gathers on it in high summer.", s => $"+{s} a blow, and the struck move {10 * s}% slower for a while"),
        new(Trait.Storm, "Storm", "Hair stands up on the arms of those who hold it.", s => $"{8 * s}% of blows leap to another foe within four tiles"),
        new(Trait.Thirst, "Thirst", "It drinks.", s => $"heals its bearer {8 * s}% of the harm it does"),
        new(Trait.Keen, "Keen", "It parts silk that falls across it.", s => $"pierces {s} more armour"),
        new(Trait.Swift, "Swift", "It is lighter than it looks, and quicker than its bearer.", s => $"strikes {7 * s}% sooner"),
        new(Trait.Far, "Far-reaching", "Its arrows are never found.", s => $"reaches {s} tiles further"),
        new(Trait.Doom, "Doom", "Those it marks do not rise again.", s => $"those it strikes down die {15 * s}% more often"),
        new(Trait.Mercy, "Mercy", "It will not kill.", _ => "those it strikes down never die of it", Binary: true),
        new(Trait.Hunger, "Hunger", "It remembers every one.", s => $"+1 a blow for every two it has felled, up to +{2 * s}"),
        new(Trait.Echo, "Echo", "Every stroke is heard twice.", s => $"{6 * s}% of blows land twice"),
        new(Trait.Stagger, "Stagger", "Those it touches forget what they were about.", s => $"the struck strike {8 * s} ticks later"),
        new(Trait.Ward, "Ward", "Blows turn aside before they land.", s => $"armour: {s} more off every blow; a shield: {5 * s}% more blocked"),
        new(Trait.Fleet, "Fleet", "It weighs nothing at all.", s => $"its bearer moves {10 * s}% faster"),
        new(Trait.Thorns, "Thorns", "Those who strike its bearer bleed for it.", s => $"whoever lands a blow on its bearer takes {s}"),
        new(Trait.Mending, "Mending", "Wounds under it close in the night.", s => $"its bearer (or who sleeps in it) heals {s} more each minute"),
        new(Trait.Undying, "Undying", "Death has passed over its bearer before.", s => $"a felling blow leaves its bearer standing, once every {6 - s} days"),
        new(Trait.Phantom, "Phantom", "Its bearer is never quite where they seem.", s => $"{4 * s}% of blows pass through its bearer"),
        new(Trait.Insight, "Insight", "Its pages are never the same twice.", s => $"a {2 * s}% chance a day that its bearer learns a level more"),
        new(Trait.MendingWord, "Mending Word", "Read aloud, it soothes.", s => $"heals its bearer's people within {3 + s} tiles by {s} each minute"),
        new(Trait.Sunfire, "Sunfire", "Light leaks from it after dark.", s => $"at war, sears the nearest foe within eight tiles for {4 + 3 * s}, every {(200 - 20 * s) / 60} s"),
        new(Trait.Farsight, "Farsight", "Its bearer sees what has not yet come over the hill.", s => $"its bearer spots foes {2 * s} tiles further"),
        new(Trait.Tongues, "Tongues", "Every tongue reads the same in it.", s => $"every people warms to its bearer's colony, a little every {6 - s} days"),
        new(Trait.Clarity, "Clarity", "Its bearer's hands know the work before the head does.", s => $"its bearer works {6 * s}% faster"),
        new(Trait.Wakeful, "Wakeful", "Its bearer dreams with open eyes.", s => $"its bearer tires {15 * s}% slower"),
        new(Trait.Sated, "Sated", "It is never empty.", s => $"its bearer hungers {15 * s}% slower"),
        new(Trait.Joy, "Joy", "Laughter follows it from room to room.", s => $"its bearer's mood +{3 * s}"),
        new(Trait.Command, "Command", "Those near it stand straighter.", s => $"drafted allies within six tiles strike {5 * s}% harder"),
        new(Trait.Restful, "Restful", "No one who sleeps in it wakes tired.", s => $"those who sleep in it heal and rest {25 * s}% faster"),
        new(Trait.Dreams, "Dreams", "It shares its dreams.", s => $"those who live with it: mood +{3 * s}"),
        new(Trait.Sanctuary, "Sanctuary", "Here the wounded are kept.", _ => "those who live with it (an idol: who fall in its room) never die of their wounds", Binary: true),
        new(Trait.Pilgrimage, "Pilgrimage", "Strangers dream of it, and walk.", s => $"its monument's grandeur +{10 * s}"),
        new(Trait.Hallowed, "Hallowed", "Foes feel watched in its presence.", s => $"foes in its room strike {10 * s}% softer"),
        new(Trait.SecondDawn, "Second Dawn", "It has been buried before. It came back.", s => $"its bearer (or who sleeps in it) never dies, and rises whole {(400 - 60 * s) / 60} s after falling"),
        new(Trait.HollowStep, "Hollow Step", "Stone is a door to it.", s => $"its bearer steps through stone to the foe it chases, every {(180 - 20 * s) / 60} s"),
        new(Trait.Unmaking, "Unmaking", "What it touches comes apart.", s => $"{4 * s}% of blows shatter a piece of the foe's arms or armour"),
        new(Trait.Wither, "Wither", "Flowers die in the room where it is kept.", s => $"at war, foes within {2 + s / 2} tiles wither, 1 every {40 - 5 * s} ticks"),
        new(Trait.Starfall, "Starfall", "It points at the sky when no one is looking.", s => $"once a day at war, a star falls on its foe: {15 + 5 * s} to all within two tiles"),
        new(Trait.Beckoning, "Beckoning", "It calls to wanderers in their sleep.", s => $"a {s}% chance a day that a wandering champion comes to join its colony"),
        new(Trait.Gilding, "Gilding", "Every dawn it is heavier.", s => $"each dawn {s} gold ingots lie at its feet"),
        new(Trait.ThousandCuts, "Thousand Cuts", "It is in more places than one.", _ => "each blow strikes every foe within its reach", Binary: true),
    ];

    public static TraitDef TraitOf(Trait t) => Traits[(int)t];
    public static bool MythicOnly(Trait t) => t >= Trait.SecondDawn;

    public static string RarityName(Rarity r) => r switch
    {
        Rarity.Storied => "Storied",
        Rarity.Fabled => "Fabled",
        Rarity.Legendary => "Legendary",
        _ => "Mythic",
    };

    /// <summary>A rarity's colour (hex): green, blue, violet, gold.</summary>
    public static string RarityColor(Rarity r) => r switch
    {
        Rarity.Storied => "#7fd08a",
        Rarity.Fabled => "#5fa8ff",
        Rarity.Legendary => "#c07cff",
        _ => "#ffb02e",
    };

    public static string QualityName(int q) => q switch
    {
        <= 1 => "fine",
        2 => "superior",
        3 => "exquisite",
        4 => "masterful",
        _ => "peerless",
    };

    public static string Numeral(int s) => s switch { 1 => "I", 2 => "II", 3 => "III", 4 => "IV", _ => "V" };

    /// <summary>The kinds a monument kind makes, by its id (empty: none).</summary>
    public static IEnumerable<RelicKindDef> MadeAt(string monument) => Kinds.Where(k => k.Monument == monument);

    // ---- Names ------------------------------------------------------------------------------------------------------

    private static readonly string[] DwarfStarts =
        ["Grim", "Ember", "Iron", "Rune", "Deep", "Ash", "Storm", "Gold", "Stone", "Hearth", "Frost", "Night", "Thane", "Gloam", "Cinder", "Hollow", "Oath", "Wyrm", "Bale", "Dusk"];
    private static readonly string[] DwarfPlaces =
        ["Hollow Stars", "the Ninth Deep", "Ashen Hours", "the Last Forge", "Unlit Halls", "the Drowned King", "Seven Silences", "the Underroot", "Cold Fire", "the Long Dark", "Broken Oaths", "the First Vein"];
    private static readonly string[] DwarfEpithets =
        ["the Unquiet", "Who Drinks the Dark", "the Oathbreaker", "Mountain's Grief", "the Last Word", "That Was Buried", "the Patient", "Kingmaker", "the Sleepless", "Older Than Stone"];
    private static readonly string[] AlienStarts =
        ["Vel", "Zhaan", "Ixa", "Qor", "Thuu", "Nyr", "Oro", "Kesh", "Saq", "Vrel", "Ae", "Mox"];
    private static readonly string[] AlienEnds = ["'quora", "-ixis", "lith", "'vel", "oon", "-ra", "eth", "'tal", "uun", "'ix"];
    private static readonly string[] AlienPlaces =
        ["the Seventh Drift", "a Dead Star", "the Long Fall", "Quiet Orbits", "the First Signal", "the Cold Between", "the Wreck", "Lost Coordinates", "the Silent Choir", "Event Horizon"];
    private static readonly string[] AlienEpithets =
        ["the Unanswered", "Still Transmitting", "That Fell Burning", "the Unlisted", "Out of Phase", "Older Than the Ship", "the Recursion", "Who Remembers Home", "the Null", "Last Light"];

    private static string Pick(string[] list, int a, int b, int salt) => list[(int)(Noise.Hash(a, b, salt, 0x5e11c) * (list.Length - 1e-3f))];

    /// <summary>A relic's name in its maker's race's words: a compound ("Emberfang"), "The Grimoire of Hollow Stars" or the
    /// maker's ("Thrain's Folly"); a legendary or mythic one adds an epithet ("..., the Unquiet").</summary>
    public static string MakeName(RelicKind kind, Rarity rarity, int race, string maker, int a, int b)
    {
        var def = Kind(kind);
        bool alien = Catalog.Race(race).NameStyle == "aliens";
        float form = Noise.Hash(a, b, 1, 0x7a3e);
        string name;
        if (alien)
        {
            string coined = Pick(AlienStarts, a, b, 2) + Pick(AlienEnds, a, b, 3);
            name = form < 0.4f ? coined
                : form < 0.75f ? $"The {Pick(def.AlienNouns, a, b, 4)} of {Pick(AlienPlaces, a, b, 5)}"
                : $"{maker}'s {Pick(def.AlienNouns, a, b, 4)}";
        }
        else
        {
            string compound = Pick(DwarfStarts, a, b, 2) + (def.Slot is RelicSlot.Weapon or RelicSlot.Body or RelicSlot.Shield
                ? Pick(def.DwarfNouns, a, b, 3) : Pick(["bane", "song", "heart", "mourn", "wake", "gift"], a, b, 3));
            name = form < 0.4f ? compound
                : form < 0.75f ? $"The {(Pick(def.DwarfNouns, a, b, 4) is var n && char.IsUpper(n[0]) ? n : def.Dwarf)} of {Pick(DwarfPlaces, a, b, 5)}"
                : $"{maker}'s {Pick(["Folly", "Promise", "Grief", "Answer", "Wager", "Pride", "Burden"], a, b, 6)}";
        }
        if (rarity >= Rarity.Legendary) name += ", " + Pick(alien ? AlienEpithets : DwarfEpithets, a, b, 7);
        return name;
    }
}
