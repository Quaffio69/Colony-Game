using Colony.Core.Industry;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>A mending rite asked for: a relic to spend at an alchemy room's circle to make a colonist whole.</summary>
public sealed class MendingRite
{
    public int Id { get; internal init; }
    public int Faction { get; internal init; }
    public int Relic { get; internal init; }
    public int Patient { get; internal init; }
    /// <summary>The alchemy room whose circle it is done at.</summary>
    public int Room { get; internal init; }
    /// <summary>The alchemist doing it (-1: none yet; a claim, cleared by Settle).</summary>
    public int Alchemist { get; internal set; } = -1;
    /// <summary>The hauler carrying the patient to the circle (-1: none yet; a claim, cleared by Settle).</summary>
    public int Carrier { get; internal set; } = -1;
    /// <summary>The patient has been carried to the circle and lies in it: the alchemist may begin.</summary>
    public bool Placed { get; internal set; }
}

/// <summary>
/// Mending rites (<c>docs/design/injuries.md</c>, Mending rites): the one way for any race to grow back what a body has lost.
/// The player names a relic the colony holds, a colonist and an alchemy room with a built circle (rune circle, quantum
/// resonator, tide circle); an alchemist of <see cref="Balance.RiteAlchemy"/> or better (Industry work) goes to the circle
/// and works the rite (<see cref="Balance.RiteTicks"/>). Done, the relic is spent and gone for good, and the colonist is made
/// whole wherever it is: every wound closed, every lost or crushed part back, its blood full. A rite whose relic, colonist or
/// circle is gone is called off.
/// </summary>
public sealed class Rites
{
    private readonly List<MendingRite> _all = new();
    private int _next = 1;
    public int Version { get; private set; }
    public IReadOnlyList<MendingRite> All => _all;
    public MendingRite? OfRelic(int relic) => _all.Find(r => r.Relic == relic);
    public MendingRite? ById(int id) => _all.Find(r => r.Id == id);
    /// <summary>The rite asked for a colonist, if any.</summary>
    public MendingRite? OfPatient(int colonist) => _all.Find(r => r.Patient == colonist);
    internal void Touch() => Version++;

    /// <summary>The station a rite is worked at.</summary>
    public static PartType CircleType => _circle ??= Catalog.Part("alchemy.attunement_circle");
    private static PartType? _circle;

    /// <summary>The built circle of an alchemy room, or null.</summary>
    public static Part? Circle(Room room) => room.Type.Id == "alchemy" ? room.PartList.Find(p => p.Built && !p.Removed && p.Type == CircleType) : null;

    /// <summary>Whether a colonist has something a rite would mend: a lost or crushed part, or a wound.</summary>
    public static bool HasToMend(Colonist c) => c.Injuries.Lost != 0 || c.Injuries.Shattered != 0 || c.Injuries.Wounds.Count > 0 || c.Injuries.Blood < 1f;

    /// <summary>Null if the rite can be asked for, else why not.</summary>
    public string? Block(ColonySim sim, int faction, int relic, int patient, TilePos cell)
    {
        if (sim.Relics.ById(relic) is not { } r || !Relics.Relics.HeldBy(r, faction)) return "Your colony doesn't hold that relic";
        if (OfRelic(relic) is not null) return $"«{r.Name}» is already promised to a rite";
        if (sim.Colonists.FirstOrDefault(c => c.Id == patient) is not { } p || p.Dead || p.Faction != faction) return "No such colonist of yours";
        if (p.IsFolk || p.IsMachine || p.IsCaptive) return $"{p.Name} can't be mended so (folk heal whole by themselves)";
        if (!HasToMend(p)) return $"{p.Name} is whole already";
        if (_all.Exists(x => x.Patient == patient)) return $"A rite for {p.Name} is already asked for";
        if (sim.Rooms.RoomAt(cell) is not { } room || room.Faction != faction || room.Type.Id != "alchemy") return $"No {Catalog.Workshop("alchemy").NameIn(sim.Factions[faction].Race)} of yours there";
        if (Circle(room) is null) return $"{room.Name} needs a built {CircleType.NameIn(sim.Factions[faction].Race)}";
        return null;
    }

    internal string Ask(ColonySim sim, int faction, int relic, int patient, TilePos cell)
    {
        var room = sim.Rooms.RoomAt(cell)!;
        _all.Add(new MendingRite { Id = _next++, Faction = faction, Relic = relic, Patient = patient, Room = room.Id });
        Version++;
        sim.DownedVersion++; // (alchemists look for the work)
        var p = sim.Colonists.First(c => c.Id == patient);
        return $"«{sim.Relics.ById(relic)!.Name}» will be spent at {room.Name} to make {p.Name} whole: a hauler will carry {p.Name} to its circle, then an alchemist of {Balance.RiteAlchemy}+ " +
               $"({SkillBook.Def(SkillBook.Alchemy).NameIn(sim.Factions[faction].Race).ToLowerInvariant()}) will work the rite";
    }

    internal string Cancel(ColonySim sim, MendingRite rite)
    {
        _all.Remove(rite);
        Version++;
        return $"The rite for «{sim.Relics.ById(rite.Relic)?.Name}» is called off";
    }

    /// <summary>Whether a rite can still go ahead (its relic held, its colonist alive and with something to mend, its circle standing).</summary>
    internal static bool Valid(ColonySim sim, MendingRite rite) =>
        sim.Relics.ById(rite.Relic) is { } r && Relics.Relics.HeldBy(r, rite.Faction)
        && sim.Colonists.FirstOrDefault(c => c.Id == rite.Patient) is { Dead: false } p && p.Faction == rite.Faction && HasToMend(p)
        && sim.Rooms.ById(rite.Room) is { } room && room.Faction == rite.Faction && Circle(room) is not null;

    internal void Tick(ColonySim sim)
    {
        if (_all.Count == 0 || sim.Tick % 50 != 0) return;
        for (int i = _all.Count - 1; i >= 0; i--)
            if (!Valid(sim, _all[i])) { _all.RemoveAt(i); Version++; }
    }

    /// <summary>The rite worked: the relic spent, the colonist made whole, the news told in the colony's voice.</summary>
    internal void Complete(ColonySim sim, MendingRite rite, Colonist alchemist)
    {
        var relic = sim.Relics.ById(rite.Relic)!;
        var patient = sim.Colonists.First(c => c.Id == rite.Patient);
        var room = sim.Rooms.ById(rite.Room)!;
        string station = CircleType.NameIn(sim.Factions[rite.Faction].Race).ToLowerInvariant();
        sim.Relics.Spend(sim, relic, $"spent by {alchemist.Name} at {room.Name} to make {patient.Name} whole");
        patient.MendWhole(sim);
        _all.Remove(rite);
        Version++;
        sim.Announce(Lore.Voice.Say(sim, "rite_mended", rite.Faction, patient.Id, ("name", patient.Name), ("healer", alchemist.Name), ("relic", relic.Name), ("station", station)), patient, EventKind.Good);
    }

    internal void Settle()
    {
        foreach (var r in _all) { r.Alchemist = -1; r.Carrier = -1; }
    }

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_next);
        w.Write(_all.Count);
        foreach (var r in _all) { w.Write(r.Id); w.Write(r.Faction); w.Write(r.Relic); w.Write(r.Patient); w.Write(r.Room); w.Write(r.Placed); }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _all.Clear();
        _next = r.ReadInt32();
        for (int n = r.ReadInt32(); n > 0; n--)
            _all.Add(new MendingRite { Id = r.ReadInt32(), Faction = r.ReadInt32(), Relic = r.ReadInt32(), Patient = r.ReadInt32(), Room = r.ReadInt32(), Placed = !Net.SnapIO.Before(75) && r.ReadBoolean() });
    }

    internal long Hash()
    {
        long h = _next;
        foreach (var r in _all) h = h * 1000003 + r.Id * 31 + r.Relic * 7 + r.Patient * 13 + r.Room + (r.Placed ? 5 : 0);
        return h;
    }
}
