using Colony.Core.World;

namespace Colony.Core.Relics;

/// <summary>Where a relic is: lying on the ground, borne by a colonist, laid in a room (a monument's, a home's), kept in a
/// civilization site's treasury, or gone for good.</summary>
public enum RelicPlace : byte { Lost, Ground, Bearer, Room, Site }

/// <summary>
/// One named item, made once (docs/design/relics.md): a kind, a rarity and a quality, rolled traits at strengths 1..5,
/// a name in its maker's tongue, a story of who has held it, and where it is now. Not an item pile: there is only one.
/// </summary>
public sealed class Relic
{
    public required int Id { get; init; }
    public required RelicKind Kind { get; init; }
    public required Rarity Rarity { get; init; }
    /// <summary>1..5: fine, superior, exquisite, masterful, peerless (its maker's skill and its monument's rank).</summary>
    public required int Quality { get; init; }
    /// <summary>In its maker's race's words (never the viewer's).</summary>
    public required string Name { get; init; }
    public required string Maker { get; init; }
    /// <summary>The faction whose monument made it, and the civilization (by id) if a people's (-1: a colony's).</summary>
    public required int OriginFaction { get; init; }
    public required int OriginCiv { get; init; }
    public required long MadeTick { get; init; }

    internal readonly List<(Trait Trait, byte Strength)> TraitList = new();
    /// <summary>Its traits in the order they reveal themselves (a mythic's strange one last).</summary>
    public IReadOnlyList<(Trait Trait, byte Strength)> Traits => TraitList;

    public RelicPlace Place { get; internal set; }
    /// <summary>Its bearer's colonist id, its room's id or its site's id (by <see cref="Place"/>).</summary>
    public int Holder { get; internal set; } = -1;
    /// <summary>On the ground, where it lies; otherwise where it was last seen.</summary>
    public TilePos Cell { get; internal set; }
    /// <summary>Whose it is (-1: nobody's, lying loose).</summary>
    public int Faction { get; internal set; } = -1;
    /// <summary>Foes struck down by its blows.</summary>
    public int Felled { get; internal set; }
    /// <summary>How many of its traits the world knows (the rest show only their omens).</summary>
    public int Revealed { get; internal set; }
    /// <summary>Days it has been in its holder colony's hands (its traits reveal themselves over time).</summary>
    public int HeldDays { get; internal set; }
    /// <summary>The next tick its active power (sunfire, hollow step) may work.</summary>
    internal long Ready;
    /// <summary>The day its undying ward last held, and the day a star last fell for it.</summary>
    internal int UndyingDay = int.MinValue / 2, StarDay = int.MinValue / 2;
    internal readonly List<string> StoryList = new();
    /// <summary>What has happened to it, oldest first (made, passed hands, lost, found).</summary>
    public IReadOnlyList<string> Story => StoryList;

    public RelicKindDef Def => RelicData.Kind(Kind);

    /// <summary>Its strength at a trait (0: it has none).</summary>
    public int Strength(Trait t)
    {
        foreach (var (trait, s) in TraitList)
            if (trait == t) return s;
        return 0;
    }

    /// <summary>What it is worth (marks): its kind's worth, raised by its quality and four-fold per rarity.</summary>
    public int Worth => (int)(Def.Worth * (1 + 0.5f * (Quality - 1)) * (1 << (2 * (int)Rarity)));

    /// <summary>"a peerless mythic sword".</summary>
    public string Describe(int race) => $"{RelicData.QualityName(Quality)} {RelicData.RarityName(Rarity).ToLowerInvariant()} {Def.NameIn(race).ToLowerInvariant()}";

    internal void Tell(long tick, string line)
    {
        StoryList.Add($"Day {tick / Balance.Day + 1}: {line}");
        if (StoryList.Count > Balance.RelicStoryMax) StoryList.RemoveAt(1); // the making stays
    }

    public override string ToString() => Name;
}

/// <summary>What the relics a colonist bears (or a room holds) give it, by trait: summed strengths, and the relic arms
/// and armour it fights in. Derived (rebuilt by <see cref="Relics"/> when anything changes hands), never saved.</summary>
public sealed class RelicPowers
{
    internal readonly int[] S = new int[RelicData.TraitCount];
    public Relic? Weapon { get; internal set; }
    public Relic? Body { get; internal set; }
    public Relic? Shield { get; internal set; }
    public int this[Trait t] => S[(int)t];
    public bool Has(Trait t) => S[(int)t] > 0;

    internal void Add(Relic r)
    {
        foreach (var (t, s) in r.TraitList) S[(int)t] += s;
    }
}
