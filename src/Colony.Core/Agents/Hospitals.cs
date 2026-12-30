using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>A bed set up in a hospital: a patient's place. Its head lies against the room's edge where it can, its foot one
/// cell towards <see cref="Facing"/> (0 +x, 1 -x, 2 +y, 3 -y, as home beds).</summary>
public sealed class HospitalBed
{
    public int Id { get; internal init; }
    public TilePos Head { get; internal init; }
    public TilePos Foot { get; internal init; }
    public int Facing { get; internal init; }
    /// <summary>The bed it was made from (consumed when set up; dropped again if its hospital goes).</summary>
    public ItemType Item { get; internal init; }
    /// <summary>The hospital room it stands in (derived from its cells as rooms change).</summary>
    public int Room { get; internal set; }
    /// <summary>The colonist lying in it or on the way (-1: none; a claim, cleared by Settle).</summary>
    internal int Patient = -1;
    public int Tier => Item.Def.FixtureTier;
}

/// <summary>A hospital room's settings and staff: beds wanted (and of what tier), the medicine its crates keep, its doctors.</summary>
public sealed class Hospital
{
    public int Room { get; internal init; }
    public int Faction { get; internal set; }
    public int BedsWanted { get; internal set; } = Balance.HospitalBeds;
    public int BedTier { get; internal set; } = 1;
    public int MedicineWanted { get; internal set; } = Balance.HospitalMedicine;
    /// <summary>Colonists assigned to it (by id, in the order assigned).</summary>
    public List<int> Doctors { get; } = new();
}

/// <summary>
/// Hospitals (<c>docs/design/injuries.md</c>, Hospitals): a room zoned as one keeps input crates the haulers fill with beds
/// (as many as its setting asks, of its tier) and medicine (tinctures, named per race). A bed delivered is taken from its crate
/// and set up on the floor (consumed: it is part of the hospital now), and each bed is a place for one patient. Colonists hurt
/// enough go and lie in a free bed until mended, healing faster there (<see cref="Balance.HealHospital"/>, better beds more).
/// Its assigned doctors tend them better than in the field (<see cref="Balance.HospitalTend"/>), a dose of its medicine each
/// time, and come back on rounds to better a wound tended poorly. Works only on what changed: rooms followed when their
/// version moves, every <see cref="Interval"/> ticks.
/// </summary>
public sealed class Hospitals
{
    public const int Interval = 20;
    private readonly List<Hospital> _all = new(); // by room id
    private readonly List<HospitalBed> _beds = new();
    private int _nextBed = 1, _roomsSeen = -1;
    /// <summary>Bumps when beds, settings or doctors change (for views).</summary>
    public int Version { get; private set; }

    public IReadOnlyList<Hospital> All => _all;
    public IReadOnlyList<HospitalBed> Beds => _beds;
    public Hospital? Of(int room) => _all.Find(h => h.Room == room);
    public IEnumerable<HospitalBed> BedsIn(int room) => _beds.Where(b => b.Room == room);
    public HospitalBed? Bed(int id) => _beds.Find(b => b.Id == id);
    /// <summary>A bed (head or foot) on this cell, or null.</summary>
    public HospitalBed? BedAt(TilePos cell)
    {
        foreach (var b in _beds) if (b.Head == cell || b.Foot == cell) return b;
        return null;
    }
    public bool AnyIn(int faction) => _all.Exists(h => h.Faction == faction);

    /// <summary>The hospital a colonist is assigned to as a doctor, or null.</summary>
    public Hospital? DoctorAt(int colonist) => _all.Find(h => h.Doctors.Contains(colonist));

    /// <summary>The medicine a hospital keeps in its crates and its doctors use (tinctures; each race names them).</summary>
    public static ItemType Medicine => _medicine ??= Catalog.Item("tinctures");
    private static ItemType? _medicine;
    /// <summary>The bed of a tier a hospital asks for (tier 1: the plainest).</summary>
    public static ItemType BedItem(int tier) => Catalog.Fixtures["bed"][Math.Clamp(tier, 1, Catalog.Fixtures["bed"].Count) - 1];

    /// <summary>The colonist lying in a bed (or walking to it), or null.</summary>
    public Colonist? Occupant(ColonySim sim, HospitalBed bed)
    {
        if (bed.Patient < 0) return null;
        foreach (var c in sim.Colonists)
            if (c.Id == bed.Patient) return !c.Dead && c.HospitalBed == bed.Id ? c : null;
        return null;
    }

    /// <summary>Medicine in a hospital's crates.</summary>
    public int MedicineIn(ColonySim sim, Room room)
    {
        int n = 0;
        foreach (var crate in room.PartsWithRole(PartRole.Input))
            if (sim.Items.TryGet(crate.Cells[0], out var pile) && pile.Type == Medicine) n += pile.Available;
        return n;
    }

    /// <summary>Takes a dose of medicine from a hospital's crates. False: none.</summary>
    internal bool TakeMedicine(ColonySim sim, Room room)
    {
        foreach (var crate in room.PartsWithRole(PartRole.Input))
            if (sim.Items.TryGet(crate.Cells[0], out var pile) && pile.Type == Medicine && sim.Items.Consume(crate.Cells[0], 1) == 1) return true;
        return false;
    }

    // ---- Settings and staff -------------------------------------------------------------------------------------------

    internal void Set(Hospital h, int beds, int tier, int medicine)
    {
        h.BedsWanted = Math.Clamp(beds, 0, Balance.HospitalMaxBeds);
        h.BedTier = Math.Clamp(tier, 1, Catalog.Fixtures["bed"].Count);
        h.MedicineWanted = Math.Clamp(medicine, 0, Balance.HospitalMaxMedicine);
        _roomsSeen = -1; // wants worked out again on the next look
        Version++;
    }

    /// <summary>Null if the colonist may be assigned (or let go), else why not.</summary>
    public static string? AssignBlock(ColonySim sim, Hospital h, int colonist, bool on)
    {
        var c = sim.Colonists.FirstOrDefault(x => x.Id == colonist);
        if (c is null || c.Dead) return "No such colonist";
        if (!on) return h.Doctors.Contains(colonist) ? null : $"{c.Name} is not a doctor here";
        if (c.Faction != h.Faction) return $"{c.Name} belongs to another colony";
        if (c.IsFolk || c.IsMachine || c.IsCaptive || c.IsChild) return $"{c.Name} can't doctor";
        if (h.Doctors.Contains(colonist)) return $"{c.Name} already doctors here";
        return null;
    }

    /// <summary>Assigns a colonist as one of a hospital's doctors (from any other), its Medicine work turned on; or lets it go.</summary>
    internal string Assign(ColonySim sim, Hospital h, int colonist, bool on)
    {
        var c = sim.Colonists.First(x => x.Id == colonist);
        string where = sim.Rooms.ById(h.Room)?.Name ?? "the hospital";
        if (!on)
        {
            h.Doctors.Remove(colonist);
            Version++;
            return $"{c.Name} no longer doctors at {where}";
        }
        foreach (var other in _all) other.Doctors.Remove(colonist);
        h.Doctors.Add(colonist);
        if (c.Priority(Work.Medicine) == 0) c.SetPriority(Work.Medicine, 1);
        sim.DownedVersion++; // (it looks for patients at once)
        Version++;
        return $"{c.Name} doctors at {where} (medicine {c.SkillLevel(SkillBook.Medicine)})";
    }

    // ---- The tick -----------------------------------------------------------------------------------------------------

    internal void Tick(ColonySim sim)
    {
        if (sim.Tick % Interval != 0) return;
        if (_roomsSeen != sim.Rooms.Version) Follow(sim);
        if (_all.Count == 0) return;
        foreach (var h in _all)
            if (sim.Rooms.ById(h.Room) is { } room && BedsIn(h.Room).Count() < h.BedsWanted) SetUpBeds(sim, h, room);
    }

    /// <summary>Follows the rooms: a hospital for each hospital room of a colony, beds kept to the room their cells are in (a
    /// bed whose floor is no longer a hospital is dropped where it stood), doctors gone or dead let go, and each hospital's
    /// crates told what to hold.</summary>
    private void Follow(ColonySim sim)
    {
        var live = new List<Hospital>();
        foreach (var room in sim.Rooms.All)
        {
            if (!room.Type.IsHospital || (uint)room.Faction < (uint)sim.Factions.Count && sim.Factions[room.Faction].IsCiv) continue;
            var h = Of(room.Id) ?? new Hospital { Room = room.Id };
            h.Faction = room.Faction;
            live.Add(h);
        }
        if (live.Count != _all.Count || live.Exists(h => !_all.Contains(h))) Version++;
        _all.Clear();
        _all.AddRange(live);
        for (int i = _beds.Count - 1; i >= 0; i--)
        {
            var b = _beds[i];
            if (sim.Rooms.RoomAt(b.Head) is { Type.IsHospital: true } room && sim.Rooms.RoomAt(b.Foot) == room && Of(room.Id) is not null)
            {
                if (b.Room != room.Id) { b.Room = room.Id; Version++; }
                continue;
            }
            sim.Items.Drop(b.Head, b.Item, 1);
            _beds.RemoveAt(i);
            Version++;
        }
        foreach (var h in _all)
        {
            if (h.Doctors.RemoveAll(id => !sim.Colonists.Any(c => c.Id == id && !c.Dead && c.Faction == h.Faction)) > 0) Version++;
            if (sim.Rooms.ById(h.Room) is { } room) Want(sim, h, room);
        }
        _roomsSeen = sim.Rooms.Version;
    }

    /// <summary>What a hospital's crates should hold: the beds still to set up, and its medicine.</summary>
    private void Want(ColonySim sim, Hospital h, Room room, bool touch = true)
    {
        var wants = new List<(ItemType, int)>();
        int beds = h.BedsWanted - BedsIn(h.Room).Count();
        if (beds > 0) wants.Add((BedItem(h.BedTier), beds));
        if (h.MedicineWanted > 0) wants.Add((Medicine, h.MedicineWanted));
        if (wants.SequenceEqual(room.HallWants)) return;
        room.HallWants = wants;
        if (touch) sim.Rooms.Touch(); // crates kept for them, haulers look again
    }

    /// <summary>Sets up the beds delivered to a hospital's crates (any bed will do), each on free floor: its head against the
    /// room's edge where it can.</summary>
    private void SetUpBeds(ColonySim sim, Hospital h, Room room)
    {
        bool changed = false;
        foreach (var crate in room.PartsWithRole(PartRole.Input).ToList())
        {
            while (BedsIn(h.Room).Count() < h.BedsWanted && sim.Items.TryGet(crate.Cells[0], out var pile) && pile.Type.Def.Fixture == "bed" && pile.Available > 0)
            {
                if (Spot(sim, room) is not { } spot) return;
                if (sim.Items.Consume(crate.Cells[0], 1) != 1) break;
                _beds.Add(new HospitalBed { Id = _nextBed++, Head = spot.Head, Foot = spot.Foot, Facing = spot.Facing, Item = pile.Type, Room = room.Id });
                Version++;
                changed = true;
            }
        }
        if (changed) Want(sim, h, room);
    }

    private static readonly (int Dx, int Dy)[] Ahead = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>A place for a bed: two free floor cells of the room in a row (no part, belt, construction or bed; open and
    /// standable), the head with the room's edge behind it first, then in cell order. Null: no room left.</summary>
    private (TilePos Head, TilePos Foot, int Facing)? Spot(ColonySim sim, Room room)
    {
        bool Free(TilePos c) => room.CellSet.Contains(c) && sim.Rooms.PartAt(c) is null && sim.Rooms.IsPartBlocked?.Invoke(c) != true
            && sim.Constructions.At(c) is null && BedAt(c) is null && sim.World.Get(c) == TileType.Air && Movement.IsStandable(sim.World, c);
        (TilePos, TilePos, int)? fallback = null;
        foreach (var c in room.CellSet.OrderBy(c => c.Z).ThenBy(c => c.Y).ThenBy(c => c.X))
        {
            if (!Free(c)) continue;
            for (int f = 0; f < 4; f++)
            {
                var foot = c.Offset(Ahead[f].Dx, Ahead[f].Dy, 0);
                if (!Free(foot)) continue;
                if (!room.CellSet.Contains(c.Offset(-Ahead[f].Dx, -Ahead[f].Dy, 0))) return (c, foot, f);
                fallback ??= (c, foot, f);
            }
        }
        return fallback;
    }

    // ---- Patients -----------------------------------------------------------------------------------------------------

    /// <summary>The nearest free bed of a colony's hospitals reachable from a component (by Manhattan distance, levels doubled), or null.</summary>
    internal HospitalBed? FreeBed(ColonySim sim, int faction, int component, TilePos from)
    {
        HospitalBed? best = null;
        int bestD = int.MaxValue;
        foreach (var b in _beds)
        {
            if (Of(b.Room) is not { } h || h.Faction != faction || Occupant(sim, b) is not null) continue;
            if (sim.Connectivity.ComponentOf(b.Head) != component) continue;
            int d = Math.Abs(b.Head.X - from.X) + Math.Abs(b.Head.Y - from.Y) + 2 * Math.Abs(b.Head.Z - from.Z);
            if (d < bestD) (best, bestD) = (b, d);
        }
        return best;
    }

    // ---- Snapshot -----------------------------------------------------------------------------------------------------

    internal void Settle()
    {
        foreach (var b in _beds) b.Patient = -1;
        _roomsSeen = -1;
    }

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_nextBed);
        w.Write(_all.Count);
        foreach (var h in _all)
        {
            w.Write(h.Room); w.Write(h.Faction); w.Write(h.BedsWanted); w.Write(h.BedTier); w.Write(h.MedicineWanted);
            w.Write(h.Doctors.Count);
            foreach (int d in h.Doctors) w.Write(d);
        }
        w.Write(_beds.Count);
        foreach (var b in _beds)
        {
            w.Write(b.Id); Net.SnapIO.Write(w, b.Head); Net.SnapIO.Write(w, b.Foot); w.Write((byte)b.Facing); w.Write(b.Item.Index); w.Write(b.Room);
        }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _all.Clear();
        _beds.Clear();
        _nextBed = r.ReadInt32();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var h = new Hospital { Room = r.ReadInt32() };
            h.Faction = r.ReadInt32(); h.BedsWanted = r.ReadInt32(); h.BedTier = r.ReadInt32(); h.MedicineWanted = r.ReadInt32();
            for (int d = r.ReadInt32(); d > 0; d--) h.Doctors.Add(r.ReadInt32());
            _all.Add(h);
        }
        for (int n = r.ReadInt32(); n > 0; n--)
            _beds.Add(new HospitalBed { Id = r.ReadInt32(), Head = Net.SnapIO.ReadPos(r), Foot = Net.SnapIO.ReadPos(r), Facing = r.ReadByte(), Item = new ItemType(r.ReadUInt16()), Room = r.ReadInt32() });
        _roomsSeen = -1;
    }

    /// <summary>After loading: each hospital's crates told again what to hold (not saved: worked out from the settings and beds).</summary>
    internal void Loaded(ColonySim sim)
    {
        foreach (var h in _all)
            if (sim.Rooms.ById(h.Room) is { } room) Want(sim, h, room, touch: false);
    }

    internal long Hash()
    {
        long h = _nextBed;
        foreach (var x in _all) h = h * 1000003 + x.Room * 31 + x.BedsWanted * 7 + x.BedTier * 3 + x.MedicineWanted + x.Doctors.Sum(d => (long)d * 13);
        foreach (var b in _beds) h = h * 1000003 + b.Id * 17 + b.Head.X * 5 + b.Head.Y * 3 + b.Head.Z + b.Room * 11;
        return h;
    }
}
