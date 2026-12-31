using Colony.Core.Agents;
using Colony.Core.World;

namespace Colony.Core.Nature;

/// <summary>What an animal is up to.</summary>
public enum AnimalMode : byte
{
    /// <summary>Standing, cropping the grass (or just standing).</summary>
    Graze,
    /// <summary>Ambling to a spot nearby (a herd's followers keep near their leader).</summary>
    Wander,
    /// <summary>Lying down a while.</summary>
    Rest,
    /// <summary>Running from something (<see cref="Animal.Threat"/>).</summary>
    Flee,
    /// <summary>Fighting its target (a colonist or another animal).</summary>
    Fight,
    /// <summary>A predator chasing its prey.</summary>
    Hunt,
    /// <summary>A predator eating its kill.</summary>
    Feed,
    /// <summary>A brute standing its ground, staring down someone who came too near.</summary>
    Warn,
    /// <summary>A ravager making for a colony.</summary>
    Raid,
    /// <summary>Going away for good (a ravager that gave up, a predator that has had its fill of trouble).</summary>
    Leave,
    /// <summary>An aquatic animal out of the water: it flops for the nearest water, slowly, and dies if it cannot reach it.</summary>
    Stranded,
}

/// <summary>
/// One animal in the world. Its state is plain data (ids, cells, ticks) so it saves and hashes; the object it targets is
/// looked up from the id each tick (a cache cleared by <see cref="Settle"/>).
/// </summary>
public sealed class Animal
{
    public int Id { get; }
    public AnimalKind Kind { get; }
    public TilePos Position { get; internal set; }
    public TilePos? NextStep { get; internal set; }
    internal int StepTotal, StepDone;
    /// <summary>How far through its step (for drawing between cells).</summary>
    public float StepProgress => NextStep is null || StepTotal <= 0 ? 0f : StepDone / (float)StepTotal;
    public int Health { get; internal set; }
    public AnimalMode Mode { get; internal set; }
    internal long ModeUntil;
    /// <summary>Its herd: the leader's id (its own when it leads or goes alone).</summary>
    public int Herd { get; internal set; }
    /// <summary>The middle of its range (where it came to).</summary>
    public TilePos Home { get; internal set; }
    /// <summary>Where it is ambling to (wander) or the spot it makes for (a ravager's colony).</summary>
    internal TilePos Goal;
    /// <summary>What it fights or hunts: a colonist's id, or an animal's (<see cref="TargetIsAnimal"/>); -1: nothing.</summary>
    public int TargetId { get; internal set; } = -1;
    public bool TargetIsAnimal { get; internal set; }
    /// <summary>Where the thing it runs from (or stares down) was last seen.</summary>
    public TilePos Threat { get; internal set; }
    internal long StrikeAt;
    /// <summary>When it last struck and was last struck (for drawing the lunge and the flinch).</summary>
    public long LastStrike { get; internal set; } = long.MinValue / 2;
    public long LastHurt { get; internal set; } = long.MinValue / 2;
    internal long LastMeal;
    internal long ChargedAt = long.MinValue / 2;
    /// <summary>A ravager's: the colony it came for.</summary>
    public int RaidFaction { get; internal set; } = -1;
    public long Born { get; }
    /// <summary>The roaming group it came out of (-1: none; it is simply gone when it wanders off).</summary>
    public int Roamer { get; internal set; } = -1;
    /// <summary>A raiding pack's (kept by its leader): how many it set out with, and how many people it has struck down.</summary>
    internal int Strength, Mauled;
    /// <summary>An exotic one has been seen by a colony (and announced).</summary>
    internal bool Sighted;
    /// <summary>A semiaquatic animal running for the water (to <see cref="Goal"/>) before it runs on.</summary>
    internal bool ToWater;
    public bool Dead { get; internal set; }
    /// <summary>The net trap holding it (-1: free): it stays put, caged, until a console lets it out (<see cref="Orders.Machinery"/>).</summary>
    public int Caged { get; internal set; } = -1;
    /// <summary>The colony keeping it (-1: wild): let out of a trap, it stays where it was let out (a zoo), never wanders off the
    /// map, and minds its own business (it neither hunts, flees nor charges).</summary>
    public int Kept { get; internal set; } = -1;
    /// <summary>Wandered off the map's living part (taken off at the end of the tick).</summary>
    internal bool Gone;
    internal int Stuck;
    // Caches (cleared by Settle).
    /// <summary>The cell it has claimed round its foe or prey (<see cref="Combat.Melee"/>), whose key, and whether it waits there.</summary>
    internal TilePos? Slot;
    internal int SlotFoe;
    internal bool SlotQueued;
    internal Colonist? TargetColonist;
    internal Animal? TargetAnimal;
    internal List<TilePos>? Path;
    internal int PathAt;

    public Animal(int id, AnimalKind kind, TilePos position, long born)
    {
        Id = id;
        Kind = kind;
        Position = position;
        Home = position;
        Goal = position;
        Herd = id;
        Health = kind.MaxHealth;
        Born = born;
        LastMeal = born;
    }

    public bool Leads => Herd == Id;
    /// <summary>Fighting, hunting or raiding (moving fast, a threat to whatever it is after).</summary>
    public bool Hostile => Mode is AnimalMode.Fight or AnimalMode.Hunt or AnimalMode.Raid;
    /// <summary>Lying or standing still (for drawing).</summary>
    public bool Still => Mode is AnimalMode.Rest or AnimalMode.Feed;

    /// <summary>What it is doing, for the inspect panel.</summary>
    public string Doing => Caged >= 0 ? "caught in a net trap" : Mode switch
    {
        AnimalMode.Graze => Kind.IsPredator ? "on the prowl" : Kind.IsAquatic ? "swimming about" : "grazing",
        AnimalMode.Wander => Kind.IsPredator ? "on the prowl" : !Leads ? (Kind.IsAquatic ? "keeping with its shoal" : "keeping with its herd") : Kind.IsAquatic ? "swimming about" : "wandering",
        AnimalMode.Rest => "resting",
        AnimalMode.Flee => "running away",
        AnimalMode.Fight => TargetIsAnimal ? "fighting" : "attacking",
        AnimalMode.Hunt => "hunting",
        AnimalMode.Feed => "feeding on its kill",
        AnimalMode.Warn => "standing its ground",
        AnimalMode.Raid => "on the rampage",
        AnimalMode.Stranded => Kind.IsAquatic ? "stranded, flopping for the water" : "stranded",
        _ => "leaving",
    };

    internal void ClearTarget()
    {
        TargetId = -1;
        TargetIsAnimal = false;
        TargetColonist = null;
        TargetAnimal = null;
    }

    internal void Settle()
    {
        NextStep = null;
        StepTotal = StepDone = 0;
        TargetColonist = null;
        TargetAnimal = null;
        Path = null;
        PathAt = 0;
        Stuck = 0;
        Slot = null;
        SlotQueued = false;
    }

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(Id); w.Write((ushort)Kind.Index); Net.SnapIO.Write(w, Position); w.Write(Health); w.Write((byte)Mode); w.Write(ModeUntil);
        w.Write(Herd); Net.SnapIO.Write(w, Home); Net.SnapIO.Write(w, Goal); w.Write(TargetId); w.Write(TargetIsAnimal); Net.SnapIO.Write(w, Threat);
        w.Write(StrikeAt); w.Write(LastStrike); w.Write(LastHurt); w.Write(LastMeal); w.Write(ChargedAt); w.Write(RaidFaction); w.Write(Born);
        w.Write(Sighted); w.Write(ToWater);
        w.Write(Roamer); w.Write(Strength); w.Write(Mauled);
        w.Write(Caged); w.Write(Kept); // 85: net traps and kept animals
    }

    internal static Animal SnapLoad(BinaryReader r)
    {
        int id = r.ReadInt32();
        var kind = Animals.ByIndex(r.ReadUInt16());
        var pos = Net.SnapIO.ReadPos(r);
        int health = r.ReadInt32();
        var mode = (AnimalMode)r.ReadByte();
        long until = r.ReadInt64();
        int herd = r.ReadInt32();
        var home = Net.SnapIO.ReadPos(r);
        var goal = Net.SnapIO.ReadPos(r);
        int target = r.ReadInt32();
        bool isAnimal = r.ReadBoolean();
        var threat = Net.SnapIO.ReadPos(r);
        long strikeAt = r.ReadInt64(), lastStrike = r.ReadInt64(), lastHurt = r.ReadInt64(), lastMeal = r.ReadInt64(), charged = r.ReadInt64();
        int raid = r.ReadInt32();
        long born = r.ReadInt64();
        return new Animal(id, kind, pos, born)
        {
            Health = health, Mode = mode, ModeUntil = until, Herd = herd, Home = home, Goal = goal, TargetId = target, TargetIsAnimal = isAnimal,
            Threat = threat, StrikeAt = strikeAt, LastStrike = lastStrike, LastHurt = lastHurt, LastMeal = lastMeal, ChargedAt = charged,
            RaidFaction = raid, Sighted = r.ReadBoolean(), ToWater = !Net.SnapIO.Before(50) && r.ReadBoolean(),
            Roamer = Net.SnapIO.Before(51) ? -1 : r.ReadInt32(), Strength = Net.SnapIO.Before(51) ? 0 : r.ReadInt32(), Mauled = Net.SnapIO.Before(51) ? 0 : r.ReadInt32(),
            Caged = Net.SnapIO.Before(85) ? -1 : r.ReadInt32(), Kept = Net.SnapIO.Before(85) ? -1 : r.ReadInt32(),
        };
    }
}
