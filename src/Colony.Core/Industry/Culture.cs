using Colony.Core.Items;
using Colony.Core.World;

namespace Colony.Core.Industry;

/// <summary>
/// What a monument gives the rooms (and ground) in its sphere (<see cref="Agents.Folk"/> sums them per room, <see cref="Room.Gift"/>).
/// Each is a whole number: a percentage, except <see cref="Mood"/> (percentage points of happiness) and
/// <see cref="Renown"/> (points of renown, colony-wide).
/// </summary>
public enum Gift : byte
{
    /// <summary>Workshops in the sphere work faster: colonists and guild crews (percent).</summary>
    WorkSpeed,
    /// <summary>Education recipes in the sphere's academies run faster (percent, on top of work speed).</summary>
    Schooling,
    /// <summary>Halls in the sphere rise a tier sooner: each day that counts toward a rise counts this much more (percent).</summary>
    TierRise,
    /// <summary>Fewer folk leave halls in the sphere when hungry or badly kept (percent fewer).</summary>
    Leaving,
    /// <summary>More newcomers come for the halls in the sphere (percent).</summary>
    Arrivals,
    /// <summary>Folk in the sphere's halls eat less (percent less food).</summary>
    FoodUse,
    /// <summary>Halls in the sphere send more porters on automatic (percent).</summary>
    Porters,
    /// <summary>More pilgrims come to see the colony's monuments (percent; the best one's, colony-wide).</summary>
    Pilgrims,
    /// <summary>Colonists whose home is in the sphere are happier (percentage points of mood).</summary>
    Mood,
    /// <summary>Renown, colony-wide (points; the best one's): more newcomers, pilgrims and draw.</summary>
    Renown,
    /// <summary>The chance (percent) that a colonist a hall in the sphere sends has learned one level more than its tier teaches.</summary>
    Learning,
    /// <summary>Raiders in the sphere strike softer (percent less damage).</summary>
    Ward,
    /// <summary>The colony's fighters in the sphere strike harder (percent more damage).</summary>
    Valor,
    /// <summary>The chance (percent, each day) that a wandering champion comes to join the colony (colony-wide, the best one's).</summary>
    Champions,
}

/// <summary>Names, the way a gift reads ("Work speed +15%") and what it does, for views and messages.</summary>
public static class GiftInfo
{
    public const int Count = 14;

    /// <summary>Whether a gift counts for the whole colony (the best monument's), not only for the rooms in its sphere.</summary>
    public static bool ColonyWide(Gift g) => g is Gift.Pilgrims or Gift.Renown or Gift.Champions;

    /// <summary>Whether a gift works on the ground in a sphere (wherever a fight is), not on the rooms in it.</summary>
    public static bool OnGround(Gift g) => g is Gift.Ward or Gift.Valor;

    public static string Name(Gift g) => g switch
    {
        Gift.WorkSpeed => "Work speed",
        Gift.Schooling => "Schooling speed",
        Gift.TierRise => "Tier rise speed",
        Gift.Leaving => "Folk leaving",
        Gift.Arrivals => "Newcomers",
        Gift.FoodUse => "Food eaten",
        Gift.Porters => "Porters",
        Gift.Pilgrims => "Pilgrims",
        Gift.Mood => "Colonist mood",
        Gift.Renown => "Renown",
        Gift.Learning => "Learned recruits",
        Gift.Ward => "Raiders' blows",
        Gift.Valor => "Fighters' blows",
        Gift.Champions => "Champions",
        _ => g.ToString(),
    };

    /// <summary>The gift as it reads: "Work speed +15%", "Folk leaving −30%", "Renown +3".</summary>
    public static string Line(Gift g, int value) => $"{Name(g)} {Amount(g, value)}";

    /// <summary>The amount alone, signed the way it helps: "+15%", "−30%", "+3".</summary>
    public static string Amount(Gift g, int value) => g switch
    {
        Gift.Leaving or Gift.FoodUse or Gift.Ward => $"−{value}%",
        Gift.Renown => $"+{value}",
        Gift.Champions => $"{value}% a day",
        _ => $"+{value}%",
    };

    /// <summary>What it does, for a tooltip.</summary>
    public static string About(Gift g) => g switch
    {
        Gift.WorkSpeed => "Workshops in the sphere finish batches faster, whether colonists or a guild's crews work them.",
        Gift.Schooling => "Academies in the sphere teach faster (added to work speed for education).",
        Gift.TierRise => "Halls in the sphere rise a tier sooner: each day all their needs are met counts for more.",
        Gift.Leaving => "Fewer folk walk out of the sphere's halls when they go hungry or short of what their tier needs.",
        Gift.Arrivals => "More newcomers come down the road each day, in proportion to the hall room the sphere covers.",
        Gift.FoodUse => "Folk in the sphere's halls eat less, so the same bread feeds more of them.",
        Gift.Porters => "Halls in the sphere send more porters to haul for the colony (when set to automatic).",
        Gift.Pilgrims => "More pilgrims come to see your monuments each day (the best one's, for the whole colony).",
        Gift.Mood => "Colonists whose home lies in the sphere are happier, so they work faster and stay.",
        Gift.Renown => "Adds to the colony's renown (the best one's): more pilgrims, more newcomers, more draw.",
        Gift.Learning => "A colonist sent by a hall in the sphere may have learned one level more than its tier teaches: this is the chance.",
        Gift.Ward => "Raiders fighting inside the sphere strike this much softer: the monument's ward dulls their blows.",
        Gift.Valor => "Your colonists fighting inside the sphere strike this much harder.",
        Gift.Champions => "Each day, the chance that a wandering champion (tough, learned, armed) comes to join you while a bed is free.",
        _ => "",
    };
}

/// <summary>One perk a cultural site's store can buy: a gift, its value at each level (1..5), bought a level at a time.</summary>
public sealed class CulturePerk
{
    public required int Index { get; init; }
    public required Gift Gift { get; init; }
    /// <summary>Its value at level 1..5 (index 0..4).</summary>
    public required int[] Values { get; init; }
    public int At(int level) => level < 1 ? 0 : Values[Math.Min(level, Culture.MaxRank) - 1];
    /// <summary>What buying level <paramref name="toLevel"/> costs from the site's store (<see cref="Balance.PerkCost"/>).</summary>
    public static int Cost(int toLevel) => Balance.PerkCost[Math.Clamp(toLevel, 1, Culture.MaxRank) - 1];
}

/// <summary>
/// A kind of cultural site (library, temple, mead hall, garden, gallery, guildhall, war hall), from the tech tree's
/// <c>culture</c> section. It is a monument from the start (rank I): a workshop whose own stations (shelves and desks,
/// altars, long tables...) turn delivered goods into its <see cref="Good"/>, which fills its store rather than a crate.
/// The store buys <see cref="Perks"/> (no perk above the site's rank); what it has made in all counts toward the next
/// rank; its sphere (<see cref="Culture.Reach"/>) reaches nothing until a station stands in it.
/// </summary>
public sealed class CultureKind
{
    public required int Index { get; init; }
    public required string Id { get; init; }
    public required RoomType Room { get; init; }
    public string Glyph { get; init; } = "♦";
    /// <summary>What its stations make (tomes, offerings...): kept in its store, never a pile.</summary>
    public required ItemType Good { get; init; }
    /// <summary>Per rank 1..5 (index 0..4): the one-time delivery raising to that rank takes (none: default).</summary>
    public required (ItemType Item, int Count)[] Keystones { get; init; }
    /// <summary>What its store buys, each a gift with a value per level.</summary>
    public required IReadOnlyList<CulturePerk> Perks { get; init; }
    /// <summary>Guild seats it gives a rank (data "seats", default 1; the guildhall 3).</summary>
    public int Seats { get; init; } = 1;
    /// <summary>Whether its store pays the colony's charters' upkeep (data "paysCharters": the guildhall's commissions;
    /// see <see cref="Agents.Guilds"/>).</summary>
    public bool PaysCharters { get; init; }
    /// <summary>The works of the chronicle it keeps (data "works": a library's tomes, a gallery's paintings, a mead hall's songs), or null.</summary>
    public Lore.WorksDef? Works { get; internal set; }
    /// <summary>Its great work: what a rank V site of this kind can be raised into, once in the whole world.</summary>
    public GreatWork? Great { get; init; }

    public bool HasKeystone(int rank) => rank is >= 1 and <= Culture.MaxRank && Keystones[rank - 1].Count > 0;
    public override string ToString() => Id;
}

/// <summary>
/// A kind's great work (the tech tree's <c>great</c> on a culture kind): a rank V monument of the kind becomes it for
/// <see cref="Items"/> delivered to its crates and <see cref="Store"/> of its good, and only one colony in the world can
/// have it (the first to finish; lost if the site is torn down). Its gifts then reach every room of its colony, and it
/// adds <see cref="Renown"/>. Named per race.
/// </summary>
public sealed class GreatWork
{
    private readonly string _name = "";
    public required string Name { get => Catalog.Skinned(_name, Skins); init => _name = value; }
    internal string[]? Skins { get; init; }
    /// <summary>The name in a given race's words (-1: the shared one).</summary>
    public string NameIn(int race) => Skins != null && (uint)race < (uint)Skins.Length && Skins[race] is { } s ? s : _name;
    public required string About { get; init; }
    public required IReadOnlyList<(ItemType Item, int Count)> Items { get; init; }
    public required int Store { get; init; }
    public required int Renown { get; init; }
}

/// <summary>Ranks, reach and what each rank asks (the numbers live in <see cref="Balance"/>).</summary>
public static class Culture
{
    public const int MaxRank = 5;

    /// <summary>Roman numerals for ranks 1..5.</summary>
    public static string Numeral(int rank) => rank switch { 1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", _ => "—" };

    /// <summary>
    /// How far a monument of a rank reaches, in tiles from its outline (a level counting two; round, not square): its
    /// sphere. Rank V reaches twice as far as rank I. (A site with no station built reaches nothing: <see cref="Agents.FolkSite.Reach"/>.)
    /// </summary>
    public static int Reach(int rank) => Balance.MonumentReach[Math.Clamp(rank, 1, MaxRank) - 1];

    /// <summary>Tiles of reach a site's grandeur adds.</summary>
    public static int GrandeurReach(int grandeur) => Math.Clamp(grandeur / Balance.GrandeurPerTile, 0, Balance.GrandeurReachMax);

    /// <summary>Whether a room lies in the sphere of a site of a given reach: the gap between their outlines (a level
    /// counting two) within it, measured round (Euclidean), so a sphere is the site's outline grown by its reach.</summary>
    public static bool InReach((TilePos Lo, TilePos Hi) site, (TilePos Lo, TilePos Hi) room, int reach)
    {
        if (reach <= 0) return false;
        long gx = Gap(site.Lo.X, site.Hi.X, room.Lo.X, room.Hi.X);
        long gy = Gap(site.Lo.Y, site.Hi.Y, room.Lo.Y, room.Hi.Y);
        long gz = 2L * Gap(site.Lo.Z, site.Hi.Z, room.Lo.Z, room.Hi.Z);
        return gx * gx + gy * gy + gz * gz <= (long)reach * reach;
    }

    private static int Gap(int lo, int hi, int lo2, int hi2) => Math.Max(0, Math.Max(lo2 - hi, lo - hi2));
}
