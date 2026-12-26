using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>
/// A colony: one player's people (or an NPC's) in the shared world. It owns its designations, stockpiles, farm plots,
/// rooms and blueprints (see <see cref="Owners"/>, <see cref="Industry.Room.Faction"/>,
/// <see cref="Orders.Blueprint.Faction"/>); its colonists only work, eat, sleep and store goods within it (loose piles
/// are anyone's). Each has its own <see cref="Society"/> (settlers, mood, families) and <see cref="Housing"/>.
/// Multiplayer is nothing more than several of these in one world.
/// </summary>
public sealed class Faction
{
    /// <summary>The most colonies a world holds (players and civilizations; per-colony bit masks fit in a long).</summary>
    public const int Max = 16;

    public int Id { get; }
    public string Name { get; set; }
    /// <summary>Where its founders landed and newcomers arrive.</summary>
    public TilePos? Landing { get; set; }
    public Society Society { get; }
    public Housing Housing { get; }
    /// <summary>Its folk: the population of its halls.</summary>
    public Folk Folk { get; }
    /// <summary>Its chartered workshops, worked by folk.</summary>
    public Guilds Guilds { get; }
    internal bool MagisterArrived;
    /// <summary>
    /// Which race it is (index into <see cref="Industry.Catalog.Races"/>: 0 dwarves, 1 aliens). A skin: it picks the
    /// colonists' names and how the game draws its people, folk and machines, never a rule. Chosen by its player
    /// (<see cref="Commands.ChooseRace"/>) once, saved, and in the state hash.
    /// </summary>
    public int Race { get; internal set; }
    /// <summary>Whether its side has been chosen (at founding, or when a player first takes it): from then on it is
    /// fixed, except in dev mode. Old saves come in unchosen, so their colonies pick once.</summary>
    public bool RaceChosen { get; internal set; }

    /// <summary>
    /// Who plays it online ("" while nobody has: a free colony). Set by the host (<see cref="Commands.ClaimColony"/>)
    /// when a player takes it, and kept in saves, so a saved game hosted again gives each player back their own colony.
    /// </summary>
    public string Player { get; internal set; } = "";
    /// <summary>A hash of that player's key (<see cref="Net.NetPlayer.KeyHash"/>): who they are, whatever name they use.</summary>
    public string PlayerKey { get; internal set; } = "";
    public bool Claimed => Player.Length > 0;

    /// <summary>
    /// The computer-run civilization this faction is (<see cref="Civs.Civilization.Id"/>), or -1 for a colony a player
    /// can play. A civilization owns its sites' monuments and halls like any colony (so spheres, ranks and borders work
    /// alike), has no colonists, and is never offered to a player.
    /// </summary>
    public int Civ { get; internal set; } = -1;
    public bool IsCiv => Civ >= 0;
    /// <summary>
    /// Its banner (<see cref="Lore.Heraldry"/>): rolled when it is founded, redesigned by its player (<see cref="Commands.SetBanner"/>).
    /// Saved and in the state hash.
    /// </summary>
    public Lore.Banner Banner { get; internal set; }

    public Faction(int id, string name)
    {
        Id = id;
        Name = name;
        Society = new Society { Faction = id };
        Housing = new Housing { Faction = id };
        Folk = new Folk { Faction = id };
        Guilds = new Guilds { Faction = id };
        Banner = Lore.Heraldry.Roll(0, id);
    }
}
