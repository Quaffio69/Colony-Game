using Colony.Core.Items;
using Colony.Core.World;

namespace Colony.Core.Industry;

/// <summary>
/// What a monument gives the rooms in its sphere (<see cref="Agents.Folk"/> sums them per room, <see cref="Room.Gift"/>).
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
    /// <summary>More pilgrims come to see the colony's wonders (percent; the best gallery's, colony-wide).</summary>
    Pilgrims,
    /// <summary>Colonists whose home is in the sphere are happier (percentage points of mood).</summary>
    Mood,
    /// <summary>Renown, colony-wide (points; the best gallery's): more newcomers, pilgrims and draw.</summary>
    Renown,
}

/// <summary>Names, the way a gift reads ("Work speed +15%") and what it does, for views and messages.</summary>
public static class GiftInfo
{
    public const int Count = 10;

    /// <summary>Whether a gift counts for the whole colony (the best monument's), not only for the rooms in its sphere.</summary>
    public static bool ColonyWide(Gift g) => g is Gift.Pilgrims or Gift.Renown;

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
        _ => g.ToString(),
    };

    /// <summary>The gift as it reads on a rank: "Work speed +15%", "Folk leaving −30%", "Renown +3".</summary>
    public static string Line(Gift g, int value) => $"{Name(g)} {Amount(g, value)}";

    /// <summary>The amount alone, signed the way it helps: "+15%", "−30%", "+3".</summary>
    public static string Amount(Gift g, int value) => g switch
    {
        Gift.Leaving or Gift.FoodUse => $"−{value}%",
        Gift.Renown => $"+{value}",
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
        Gift.Pilgrims => "More pilgrims come to see your wonders each day (the best gallery's, for the whole colony).",
        Gift.Mood => "Colonists whose home lies in the sphere are happier, so they work faster and stay.",
        Gift.Renown => "Adds to the colony's renown (the best gallery's): more pilgrims, more newcomers, more draw.",
        _ => "",
    };
}

/// <summary>One line of a monument's daily upkeep: goods that meet it (any of them, preferred first) and how many a day per rank.</summary>
public sealed class CultureUpkeep
{
    public required IReadOnlyList<ItemType> Items { get; init; }
    /// <summary>Thousandths of a unit a day at rank 1..5 (index 0..4). A site not yet raised keeps rank 1's.</summary>
    public required int[] PerDayMilli { get; init; }
    public int Milli(int rank) => PerDayMilli[Math.Clamp(rank, 1, Culture.MaxRank) - 1];
}

/// <summary>
/// A kind of cultural site (library, temple, mead hall, garden, gallery, guildhall), from the tech tree's <c>culture</c>
/// section. Each is a folk room (input crates only) that, big enough, kept supplied and serving enough folk, can be raised
/// into a monument and then up through five ranks; its gifts reach the rooms in its sphere (<see cref="Culture.Reach"/>).
/// </summary>
public sealed class CultureKind
{
    public required int Index { get; init; }
    public required string Id { get; init; }
    public required RoomType Room { get; init; }
    public string Glyph { get; init; } = "♦";
    public required IReadOnlyList<CultureUpkeep> Upkeep { get; init; }
    /// <summary>Per rank 1..5 (index 0..4): the one-time delivery raising to that rank takes (none: default).</summary>
    public required (ItemType Item, int Count)[] Keystones { get; init; }
    /// <summary>Its gifts, each with its value at rank 1..5.</summary>
    public required IReadOnlyList<(Gift Gift, int[] Values)> Gifts { get; init; }

    public bool HasKeystone(int rank) => rank is >= 1 and <= Culture.MaxRank && Keystones[rank - 1].Count > 0;
    public int GiftAt(Gift g, int rank)
    {
        if (rank < 1) return 0;
        foreach (var (gift, values) in Gifts)
            if (gift == g) return values[Math.Min(rank, Culture.MaxRank) - 1];
        return 0;
    }
    public override string ToString() => Id;
}

/// <summary>Ranks, reach and what each rank asks (the numbers live in <see cref="Balance"/>).</summary>
public static class Culture
{
    public const int MaxRank = 5;

    /// <summary>Roman numerals for ranks 1..5 (0: a site not yet raised).</summary>
    public static string Numeral(int rank) => rank switch { 1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", _ => "—" };

    /// <summary>
    /// How far a site reaches, in tiles from its outline (a level counting two; round, not square): its sphere. A site
    /// not yet raised reaches as far as rank I (for counting the folk it serves); rank V reaches twice as far.
    /// </summary>
    public static int Reach(int rank) => Balance.MonumentReach[Math.Clamp(rank, 1, MaxRank) - 1];

    /// <summary>Whether a room lies in the sphere of a site of a given reach: the gap between their outlines (a level
    /// counting two) within it, measured round (Euclidean), so a sphere is the site's outline grown by its reach.</summary>
    public static bool InReach((TilePos Lo, TilePos Hi) site, (TilePos Lo, TilePos Hi) room, int reach)
    {
        long gx = Gap(site.Lo.X, site.Hi.X, room.Lo.X, room.Hi.X);
        long gy = Gap(site.Lo.Y, site.Hi.Y, room.Lo.Y, room.Hi.Y);
        long gz = 2L * Gap(site.Lo.Z, site.Hi.Z, room.Lo.Z, room.Hi.Z);
        return gx * gx + gy * gy + gz * gz <= (long)reach * reach;
    }

    private static int Gap(int lo, int hi, int lo2, int hi2) => Math.Max(0, Math.Max(lo2 - hi, lo - hi2));
}
