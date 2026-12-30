namespace Colony.Core.Industry;

/// <summary>
/// A playable race (the tech tree's <c>races</c> section): who a colony's colonists and folk are. The game has two:
/// magic-working dwarves whose folk are homunculi, and a stranded alien crew whose folk are pips, small native creatures. A race is a
/// skin over one shared simulation: its names (<see cref="Catalog.Skin"/>), the game's models and colours, and the
/// colonists' names differ; recipes, numbers and rules never do, so either side can trade with, fight or out-build the
/// other on equal terms. See <c>docs/design/bible.md</c>.
/// </summary>
public sealed class RaceDef
{
    public required int Index { get; init; }
    public required string Id { get; init; }
    /// <summary>The side's name ("Dwarves", "Aliens").</summary>
    public required string Name { get; init; }
    /// <summary>One of its colonists, and several ("Dwarf"/"Dwarves", "Alien"/"Aliens").</summary>
    public required string Colonist { get; init; }
    public required string Colonists { get; init; }
    /// <summary>One of its folk, and several ("Homunculus"/"Homunculi", "Pip"/"Pips").</summary>
    public required string Folk { get; init; }
    public required string FolkPlural { get; init; }
    public required string About { get; init; }
    /// <summary>sRGB 0xRRGGBB: the side's banner colour.</summary>
    public uint Color { get; init; }
    /// <summary>How its colonists are named (<see cref="Agents.NameGenerator"/>): "dwarves" or "aliens".</summary>
    public string NameStyle { get; init; } = "dwarves";
    /// <summary>What it calls a raised cultural site: "Monument" (dwarves), "Beacon" (aliens).</summary>
    public string Monument { get; init; } = "Monument";
    /// <summary>The body the race is born with (the tech tree's <c>body</c>): how it swims and walks.</summary>
    public RaceBody Body { get; init; } = new();
    /// <summary>Whether a player can found or join a colony of it (a people of the computer's only, otherwise; dev mode
    /// can still pick it).</summary>
    public bool Playable { get; init; } = true;
    /// <summary>How the game draws it (the tech tree's <c>look</c>, its id if left out): the style its colonists, folk,
    /// buildings, homes, crops and relics are drawn in ("dwarves", "aliens", "kaijin"). Views only, never rules: a new race
    /// may borrow a look (data alone) until it has its own; a look the game doesn't know draws as dwarves'.</summary>
    public string Look { get; init; } = "dwarves";
    /// <summary>What its calendar calls the four seasons, spring first (the tech tree's <c>seasons</c>; <see
    /// cref="Lore.Calendar"/>): dwarves name them for gems, aliens for constellations, the kaijin for the tides.</summary>
    public string[] Seasons { get; init; } = Lore.Calendar.PlainSeasons;
    public override string ToString() => Id;
}

/// <summary>
/// What a race's people can do in their bodies, the one place races differ in rules (the bible: a race is a skin, but
/// some swim like fish and some sink). Swimming skill runs 0..100 (<see cref="Agents.Colonist.Swimming"/>): each colonist
/// is born somewhere in <see cref="SwimLow"/>..<see cref="SwimHigh"/>, gets better with time in the water, but never past
/// <see cref="SwimCap"/>. Below <see cref="Balance.SwimFloat"/> it can't keep afloat: it bobs, then sinks and walks the
/// bottom holding its breath. See <c>docs/design/people.md</c>, Swimming.
/// </summary>
public sealed class RaceBody
{
    /// <summary>Swimming skill a colonist of the race is born with, rolled in this range (0..100).</summary>
    public int SwimLow { get; init; } = 25;
    public int SwimHigh { get; init; } = 45;
    /// <summary>The best it can ever swim, however much it practises.</summary>
    public int SwimCap { get; init; } = 70;
    /// <summary>Ticks it can hold its breath under water.</summary>
    public int Breath { get; init; } = 300;
    /// <summary>Breathes under water as well as in the air: never drowns.</summary>
    public bool Gills { get; init; }
    /// <summary>Its step time on dry ground (1: as everyone; above 1: slower, a people of the water on land).</summary>
    public float LandStep { get; init; } = 1f;
    /// <summary>Its step time swimming, on top of what its skill gives (below 1: faster).</summary>
    public float SwimStep { get; init; } = 1f;

    // ---- Injuries (docs/design/injuries.md): how the body takes harm, by its biology ----

    /// <summary>Harm taken from each <see cref="Agents.DamageType"/> (cut, stab, blunt, bite, burn, frost), 1 = as anyone:
    /// dwarves' dense bones shrug off blunt blows, the kaijin's soft wet skin parts at a blade and boils in fire.</summary>
    public float[] Harm { get; init; } = [1f, 1f, 1f, 1f, 1f, 1f];
    /// <summary>How fast its wounds heal (1 = as anyone).</summary>
    public float Healing { get; init; } = 1f;
    /// <summary>How much pain it bears before shock (1 = as anyone).</summary>
    public float Pain { get; init; } = 1f;
    /// <summary>How well it fights off festering wounds (1 = as anyone).</summary>
    public float Immunity { get; init; } = 1f;
    /// <summary>Its blood: more bleeds away slower (1 = as anyone).</summary>
    public float Blood { get; init; } = 1f;
    /// <summary>Grows back lost limbs, eyes and ears (the kaijin, as axolotls do), slowly.</summary>
    public bool Regrows { get; init; }
    /// <summary>A line on why it is built so (shown with its toughness).</summary>
    public string Hardiness { get; init; } = "";
}
