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
    public override string ToString() => Id;
}
