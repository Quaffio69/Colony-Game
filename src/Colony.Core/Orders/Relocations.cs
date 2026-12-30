using Colony.Core.Industry;
using Colony.Core.Lore;
using Colony.Core.World;

namespace Colony.Core.Orders;

/// <summary>What is being moved: a carved statue, or a built workshop station (a room part that is no crate).</summary>
public enum MoveKind : byte { Statue, Part }

/// <summary>A station taken down to be moved: what it is and the orders it was given, kept while it is carried.</summary>
public sealed record LoosePart(PartType Type, int Size, (Recipe Recipe, int Priority, int Limit)[] Orders);

/// <summary>
/// One piece being moved (<see cref="Relocations"/>): standing where it was until a mover takes it down, then loose (lying
/// on the floor, or in its mover's arms) until it is set up where it is to go.
/// </summary>
public sealed class Relocation
{
    public int Id { get; internal init; }
    public int Faction { get; internal init; }
    public MoveKind Kind { get; internal init; }
    /// <summary>Where it stands while still set up: a statue's cell, a station's origin.</summary>
    public TilePos From { get; internal set; }
    /// <summary>Taken down: it lies at <see cref="At"/> (or is in its mover's arms there).</summary>
    public bool Loose { get; internal set; }
    /// <summary>Where it lies once taken down (while carried, where its mover is).</summary>
    public TilePos At { get; internal set; }
    /// <summary>Where it is to be set up (a statue's cell, a station's origin); null: nowhere (called off: it lies where it is,
    /// to be moved again, or broken up with the demolish tool).</summary>
    public TilePos? To { get; internal set; }
    /// <summary>How it will stand there: a statue's facing 0..3; a station is turned (its footprint's sides swapped) when odd.</summary>
    public int Facing { get; internal set; }
    /// <summary>The statue, once lifted (its id, design, carver and all).</summary>
    public Statue? Statue { get; internal set; }
    /// <summary>The station, once taken down.</summary>
    public LoosePart? Part { get; internal set; }
    /// <summary>The colonist moving it (-1: nobody). A claim: not saved, cleared by Settle.</summary>
    public int Worker { get; internal set; } = -1;
    /// <summary>In its mover's arms (a claim, as <see cref="Worker"/>).</summary>
    public bool Carried { get; internal set; }

    public bool Rotated => (Facing & 1) != 0;
    /// <summary>Where the mover goes for it: where it stands, or where it lies.</summary>
    public TilePos Where => Loose ? At : From;
}

/// <summary>
/// Moving statues and workshop stations (docs/design/people.md, Moving furniture): the player picks a piece and where it is to
/// stand (<see cref="Commands.MoveFurniture"/>), checked by the rules that build it there. A mover (Hauling work: a champion or
/// a folk porter) walks to it and takes it down (<see cref="Balance.MoveUninstallShare"/> of its build time), carries it whole
/// and sets it up again (<see cref="Balance.MoveInstallShare"/>): half the labour of building it and none of its stuff, and it
/// stays itself (a statue its design, subject, carver and quality; a station its orders). Both steps are construction work and
/// train Construction. Called off before it is taken down, it stays; after, it lies where it was put down until moved again
/// (or broken up by the demolish tool). A mover struck down drops it where it falls; a destination gone bad sends it nowhere.
/// The cells it is going to are kept free of other plans meanwhile (<see cref="Reserved"/>).
/// </summary>
public sealed class Relocations
{
    private readonly List<Relocation> _all = new();
    private int _next = 1;

    public IReadOnlyList<Relocation> All => _all;
    /// <summary>Bumped whenever a move is ordered, called off, taken up or finished (movers look for work, views redraw).</summary>
    public int Version { get; private set; }
    public Relocation? ById(int id) => _all.Find(r => r.Id == id);
    /// <summary>The move ordered for a statue or station still standing here (its cell, a station's origin), if any.</summary>
    public Relocation? StandingAt(TilePos from) => _all.Find(r => !r.Loose && r.From == from);
    /// <summary>A piece lying loose in this cell (not in anyone's arms), if any.</summary>
    public Relocation? LooseAt(TilePos cell) => _all.Find(r => r.Loose && !r.Carried && r.At == cell);

    /// <summary>While set, <see cref="Reserved"/> ignores this move's own destination (its checks).</summary>
    private Relocation? _ignore;

    /// <summary>Whether some move is bound for this cell (no other plan may take it meanwhile).</summary>
    public bool Reserved(TilePos cell)
    {
        if (_all.Count == 0) return false;
        foreach (var r in _all)
        {
            if (r == _ignore || r.To is not { } to) continue;
            if (r.Kind == MoveKind.Statue) { if (to == cell) return true; continue; }
            if (cell.Z != to.Z || Math.Abs(cell.X - to.X) > 8 || Math.Abs(cell.Y - to.Y) > 8) continue;
            if (TypeOf(r, null) is { } t && Array.IndexOf(Rooms.Footprint(t.Type, to, r.Rotated, t.Size), cell) >= 0) return true;
        }
        return false;
    }

    /// <summary>The cells it will cover once set up at its destination.</summary>
    public TilePos[] Footprint(ColonySim sim, Relocation r) =>
        r.To is not { } to ? [] : r.Kind == MoveKind.Statue ? [to] : TypeOf(r, sim) is { } t ? Rooms.Footprint(t.Type, to, r.Rotated, t.Size) : [];

    /// <summary>A station's type and size: the loose one's, or the standing one's.</summary>
    private (PartType Type, int Size)? TypeOf(Relocation r, ColonySim? sim)
    {
        if (r.Part is { } p) return (p.Type, p.Size);
        if (sim != null && sim.Rooms.PartAt(r.From) is { } part) return (part.Type, part.Size);
        return _standing.TryGetValue(r.Id, out var s) ? s : null;
    }

    // A standing station's type and size, kept for Reserved (which has no sim): set when ordered, refreshed by Tick and on load.
    private readonly Dictionary<int, (PartType, int)> _standing = new();

    /// <summary>The standing station a move is for (null once taken down, or if it is gone).</summary>
    public static Part? StandingPart(ColonySim sim, Relocation r) =>
        r.Kind == MoveKind.Part && !r.Loose && sim.Rooms.PartAt(r.From) is { Built: true, Removed: false } p && p.Origin == r.From ? p : null;

    public static Statue? StandingStatue(ColonySim sim, Relocation r) =>
        r.Kind == MoveKind.Statue && !r.Loose ? sim.Statues.At(r.From) : null;

    /// <summary>Its name: the statue's title, the station's.</summary>
    public string Name(ColonySim sim, Relocation r) => r.Kind == MoveKind.Statue
        ? (r.Statue ?? StandingStatue(sim, r))?.Design.Title ?? "a statue"
        : TypeOf(r, sim) is { } t ? PartInfo.Name(t.Type, t.Size) : "a station";

    /// <summary>Ticks of building the piece takes (what its moving is measured against).</summary>
    public int BuildTicks(ColonySim sim, Relocation r)
    {
        if (r.Kind == MoveKind.Statue)
        {
            var size = (r.Statue ?? StandingStatue(sim, r))?.Design.Size ?? StatueSize.Small;
            return (int)(Balance.StructureBuildScale * (size == StatueSize.Grand ? Balance.StatueGrandTicks : Balance.StatueTicks));
        }
        return TypeOf(r, sim) is { } t ? PartInfo.BuildTicks(t.Type, t.Size) : Balance.PartBuildTicks;
    }

    public int UninstallTicks(ColonySim sim, Relocation r) => Math.Max(Balance.MoveMinTicks, (int)MathF.Round(BuildTicks(sim, r) * Balance.MoveUninstallShare));
    public int InstallTicks(ColonySim sim, Relocation r) => Math.Max(Balance.MoveMinTicks, (int)MathF.Round(BuildTicks(sim, r) * Balance.MoveInstallShare));

    /// <summary>Why the piece can't be set up at its destination now (null: it can).</summary>
    public string? Problem(ColonySim sim, Relocation r) => r.To is { } to ? Problem(sim, r, to, r.Facing) : "it has nowhere to go";

    private string? Problem(ColonySim sim, Relocation r, TilePos to, int facing)
    {
        var was = _ignore;
        _ignore = r;
        try
        {
            if (r.Kind == MoveKind.Statue)
            {
                if (!r.Loose && to == r.From) return "it stands there already (turn it instead)";
                if (sim.Statues.Occupied(to)) return "a statue stands there";
                return sim.Constructions.CanPlace(StructureKind.Statue, to);
            }
            if (TypeOf(r, sim) is not { } t) return "the station is gone";
            if (sim.Rooms.RoomAt(to) is { } room && sim.Factions.Count > 1 && room.Faction != r.Faction) return "that workshop isn't yours";
            var standing = StandingPart(sim, r);
            if (standing != null && to == r.From && standing.Rotated == ((facing & 1) != 0)) return "it stands there already";
            return sim.Rooms.CanPlace(t.Type, to, (facing & 1) != 0, t.Size, ignore: standing);
        }
        finally { _ignore = was; }
    }

    /// <summary>Why this piece can't be moved to <paramref name="to"/> (for the tool's ghost), or null; the piece is the one
    /// <see cref="Order"/> would find from <paramref name="from"/>.</summary>
    public string? Check(ColonySim sim, int faction, TilePos from, TilePos to, int facing)
    {
        var (r, problem) = Find(sim, faction, from);
        if (r is null) return problem;
        return Problem(sim, r, to, facing);
    }

    /// <summary>
    /// The piece at a cell: a move already ordered for it (standing or lying loose), or a new one (not added) for a statue or
    /// built station standing there. Null with why not.
    /// </summary>
    private (Relocation? Move, string Problem) Find(ColonySim sim, int faction, TilePos cell)
    {
        bool Mine(int owner) => sim.Factions.Count <= 1 || owner == faction;
        if (_all.Find(r => r.Loose && r.At == cell) is { } loose)
            return Mine(loose.Faction) ? (loose, "") : (null, "That isn't yours");
        if (sim.Statues.At(cell) is { } s)
        {
            if (!Mine(s.Faction)) return (null, "That statue isn't yours");
            if (sim.Constructions.At(cell) is { } bp && Constructions.IsGarnish(bp)) return (null, "Its gem is still to be set: move it once that is done");
            return (StandingAt(cell) ?? new Relocation { Id = 0, Faction = s.Faction, Kind = MoveKind.Statue, From = cell, Facing = s.Facing }, "");
        }
        if (sim.Rooms.PartAt(cell) is { } p)
        {
            if (!Mine(p.Room.Faction)) return (null, "That station isn't yours");
            if (!p.Built) return (null, $"The {p.Name.ToLowerInvariant()} isn't built yet: cancel it and place it again");
            if (PartInfo.IsCrate(p.Type)) return (null, "Crates are placed afresh, not moved (they cost nothing)");
            return (StandingAt(p.Origin) ?? new Relocation { Id = 0, Faction = p.Room.Faction, Kind = MoveKind.Part, From = p.Origin, Facing = p.Rotated ? 1 : 0 }, "");
        }
        return (null, "Nothing to move there: pick a statue or a workshop station");
    }

    /// <summary>Orders the piece at <paramref name="from"/> moved to <paramref name="to"/>, facing 0..3 (a move already ordered for
    /// it goes there instead). The message says what happened, or why not.</summary>
    internal string Order(ColonySim sim, int faction, TilePos from, TilePos to, int facing)
    {
        var (r, why) = Find(sim, faction, from);
        if (r is null) return why;
        if (Problem(sim, r, to, facing) is { } problem) return $"Can't move it there: {problem}";
        if (r.Id == 0)
        {
            r = new Relocation { Id = _next++, Faction = r.Faction, Kind = r.Kind, From = r.From, Facing = r.Facing };
            _all.Add(r);
            if (StandingPart(sim, r) is { } p) _standing[r.Id] = (p.Type, p.Size);
        }
        else Release(sim, r); // a new destination: whoever had it puts it down and it is fetched afresh
        r.To = to;
        r.Facing = facing & 3;
        Version++;
        int ticks = (r.Loose ? 0 : UninstallTicks(sim, r)) + InstallTicks(sim, r);
        return $"{Cap(Name(sim, r))} will be moved: a hauler {(r.Loose ? "carries it there" : "takes it down, carries it there")} and sets it up (about {ticks} ticks of work, no stuff)";
    }

    /// <summary>Calls off the move of the piece standing or lying here, or bound here. Standing, it stays; loose, it lies where it
    /// is (to be moved again). The message says what happened (empty: no move here).</summary>
    internal string Cancel(ColonySim sim, int faction, TilePos cell)
    {
        var r = _all.Find(x => x.Where == cell) ?? (sim.Rooms.PartAt(cell) is { } p ? StandingAt(p.Origin) : null)
                ?? _all.Find(x => Array.IndexOf(Footprint(sim, x), cell) >= 0);
        if (r is null) return "No move ordered there";
        if (sim.Factions.Count > 1 && r.Faction != faction) return "That move isn't yours";
        return CancelMove(sim, r);
    }

    private string CancelMove(ColonySim sim, Relocation r)
    {
        string name = Cap(Name(sim, r));
        Release(sim, r);
        if (!r.Loose)
        {
            Drop(r);
            return $"{name} stays where it stands";
        }
        r.To = null;
        Version++;
        return $"{name} is left lying where it was put down (move it again, or demolish it to break it up)";
    }

    /// <summary>Calls off every move in a box (the cancel tool): of pieces standing or lying in it, or bound into it. Returns how many.</summary>
    internal int CancelIn(ColonySim sim, TilePos a, TilePos b, int faction)
    {
        if (_all.Count == 0) return 0;
        bool In(TilePos c) => c.X >= Math.Min(a.X, b.X) && c.X <= Math.Max(a.X, b.X) && c.Y >= Math.Min(a.Y, b.Y) && c.Y <= Math.Max(a.Y, b.Y) &&
            c.Z >= Math.Min(a.Z, b.Z) && c.Z <= Math.Max(a.Z, b.Z) + 1;
        int n = 0;
        foreach (var r in _all.ToList())
        {
            if (sim.Factions.Count > 1 && r.Faction != faction) continue;
            if (r.To is null) continue;
            if (In(r.Where) || r.To is { } to && In(to)) { CancelMove(sim, r); n++; }
        }
        return n;
    }

    /// <summary>Breaks up pieces lying loose in a box (the demolish tool): a statue gives back half its stuff, a station its
    /// materials, where it lay. Returns how many.</summary>
    internal int ScrapIn(ColonySim sim, TilePos a, TilePos b, int faction)
    {
        if (_all.Count == 0) return 0;
        int n = 0;
        foreach (var r in _all.ToList())
        {
            if (!r.Loose || r.Carried || sim.Factions.Count > 1 && r.Faction != faction) continue;
            var c = r.At;
            if (c.X < Math.Min(a.X, b.X) || c.X > Math.Max(a.X, b.X) || c.Y < Math.Min(a.Y, b.Y) || c.Y > Math.Max(a.Y, b.Y) ||
                c.Z < Math.Min(a.Z, b.Z) || c.Z > Math.Max(a.Z, b.Z) + 1) continue;
            Release(sim, r);
            if (r.Statue is { } s) Statues.DropRemains(sim, s, c);
            if (r.Part is { } p) { var cost = PartInfo.Cost(p.Type, p.Size); sim.Items.Drop(c, cost.Material, cost.Count); }
            Drop(r);
            n++;
        }
        return n;
    }

    /// <summary>Lets go of its mover (the mover notices and puts it down where it stands).</summary>
    private void Release(ColonySim sim, Relocation r)
    {
        if (r.Worker < 0) return;
        if (r.Carried && sim.Colonists.FirstOrDefault(c => c.Id == r.Worker) is { } w) r.At = w.Position;
        r.Worker = -1;
        r.Carried = false;
        Version++;
    }

    private void Drop(Relocation r)
    {
        _all.Remove(r);
        _standing.Remove(r.Id);
        Version++;
    }

    // ---- The mover's steps (Agents.Colonist, ColonistMove) ----------------------------------------------------------------

    internal void Claim(Relocation r, int colonist)
    {
        r.Worker = colonist;
        Version++;
    }

    /// <summary>The mover put it down (gave up, was struck down, or the game settled): it lies where the mover stands.</summary>
    internal void PutDown(Relocation r, int colonist, TilePos at)
    {
        if (r.Worker != colonist) return;
        if (r.Carried) r.At = at;
        r.Worker = -1;
        r.Carried = false;
        Version++;
    }

    /// <summary>Taken down by its mover (or, loose, picked up): now in its arms. False if it is gone.</summary>
    internal bool TakeUp(ColonySim sim, Relocation r, TilePos at)
    {
        if (!r.Loose)
        {
            if (r.Kind == MoveKind.Statue)
            {
                if (sim.Statues.Lift(r.From) is not { } s) return false;
                r.Statue = s;
            }
            else
            {
                if (StandingPart(sim, r) is not { } p) return false;
                r.Part = new LoosePart(p.Type, p.Size, p.Orders.Select(o => (o.Recipe, o.Priority, o.Limit)).ToArray());
                sim.Rooms.RemovePart(p);
                _standing.Remove(r.Id);
            }
            r.Loose = true;
        }
        r.At = at;
        r.Carried = true;
        Version++;
        return true;
    }

    /// <summary>Set up at its destination by its mover: the move is done. False (it stays in the mover's arms) if it can't stand there.</summary>
    internal bool SetUp(ColonySim sim, Relocation r)
    {
        if (r.To is not { } to || Problem(sim, r) is not null) return false;
        var was = _ignore;
        _ignore = r; // (its own destination is no obstacle)
        try
        {
            if (r.Statue is { } s)
            {
                if (!sim.Statues.Put(s, to, r.Facing)) return false;
            }
            else if (r.Part is { } p)
            {
                if (sim.Rooms.PlaceMoved(p.Type, to, r.Rotated, p.Size, p.Orders) is null) return false;
            }
            else return false;
        }
        finally { _ignore = was; }
        Drop(r);
        return true;
    }

    /// <summary>Its destination went bad on the way (built over, the room gone): it is put down where its mover stands, to go nowhere.</summary>
    internal void Stranded(ColonySim sim, Relocation r, TilePos at, string why)
    {
        string name = Cap(Name(sim, r));
        PutDown(r, r.Worker, at);
        r.To = null;
        Version++;
        sim.Announce($"{name} can't be set up where it was to go ({why}): it lies where it was put down.", r.Faction, EventKind.Bad, -1, at);
    }

    // ---- Each tick ----------------------------------------------------------------------------------------------------

    internal void Tick(ColonySim sim)
    {
        if (_all.Count == 0) return;
        // A carried piece goes where its mover goes; a mover gone (dead, taken, off on something else) has put it down.
        foreach (var r in _all)
        {
            if (r.Worker < 0) continue;
            var w = sim.Colonists.FirstOrDefault(c => c.Id == r.Worker);
            if (w is null || w.Dead || w.MoveId != r.Id)
            {
                r.Worker = -1;
                r.Carried = false;
                Version++;
                continue;
            }
            if (r.Carried) r.At = w.Position;
        }
        if (sim.Tick % 50 != 0) return;
        for (int i = _all.Count - 1; i >= 0; i--)
        {
            var r = _all[i];
            if (!r.Loose && (r.Kind == MoveKind.Statue ? StandingStatue(sim, r) is null : StandingPart(sim, r) is null))
            {
                Drop(r); // taken down some other way (demolished, its floor lost)
                continue;
            }
            if (r.Kind == MoveKind.Part && !r.Loose && StandingPart(sim, r) is { } p) _standing[r.Id] = (p.Type, p.Size);
            if (r.To is null || r.Carried || Problem(sim, r) is not { } problem) continue;
            string name = Cap(Name(sim, r));
            if (!r.Loose)
            {
                Release(sim, r);
                Drop(r);
                sim.Announce($"{name} can't be moved where it was to go ({problem}): it stays where it stands.", r.Faction, EventKind.Bad, -1, r.From);
                continue;
            }
            Release(sim, r);
            r.To = null;
            Version++;
            sim.Announce($"{name} can't be set up where it was to go ({problem}): it lies where it was put down.", r.Faction, EventKind.Bad, -1, r.At);
        }
    }

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    // ---- Snapshot -----------------------------------------------------------------------------------------------------

    internal void Settle()
    {
        foreach (var r in _all) { r.Worker = -1; r.Carried = false; }
    }

    /// <summary>After loading: the standing stations' types (for <see cref="Reserved"/>).</summary>
    internal void Loaded(ColonySim sim)
    {
        _standing.Clear();
        foreach (var r in _all)
            if (StandingPart(sim, r) is { } p) _standing[r.Id] = (p.Type, p.Size);
    }

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_next);
        w.Write(_all.Count);
        foreach (var r in _all)
        {
            w.Write(r.Id); w.Write(r.Faction); w.Write((byte)r.Kind); Net.SnapIO.Write(w, r.From); w.Write(r.Loose); Net.SnapIO.Write(w, r.At);
            w.Write(r.To.HasValue); if (r.To is { } to) Net.SnapIO.Write(w, to);
            w.Write((byte)r.Facing);
            w.Write(r.Statue != null); if (r.Statue is { } s) Statues.WriteStatue(w, s);
            w.Write(r.Part != null);
            if (r.Part is { } p)
            {
                w.Write(p.Type.Id); w.Write(p.Size); w.Write(p.Orders.Length);
                foreach (var (recipe, priority, limit) in p.Orders) { w.Write(p.Type.Recipes.IndexOf(recipe)); w.Write(priority); w.Write(limit); }
            }
        }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _all.Clear();
        _next = r.ReadInt32();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var m = new Relocation { Id = r.ReadInt32(), Faction = r.ReadInt32(), Kind = (MoveKind)r.ReadByte(), From = Net.SnapIO.ReadPos(r) };
            m.Loose = r.ReadBoolean();
            m.At = Net.SnapIO.ReadPos(r);
            if (r.ReadBoolean()) m.To = Net.SnapIO.ReadPos(r);
            m.Facing = r.ReadByte();
            if (r.ReadBoolean()) m.Statue = Statues.ReadStatue(r);
            if (r.ReadBoolean())
            {
                var type = Catalog.Part(r.ReadString());
                int size = r.ReadInt32();
                var orders = new (Recipe, int, int)[r.ReadInt32()];
                for (int i = 0; i < orders.Length; i++)
                {
                    int recipe = r.ReadInt32();
                    orders[i] = (type.Recipes[Math.Clamp(recipe, 0, type.Recipes.Count - 1)], r.ReadInt32(), r.ReadInt32());
                }
                m.Part = new LoosePart(type, size, orders);
            }
            _all.Add(m);
        }
        Version++;
    }

    internal long Hash()
    {
        long h = _next * 31L + _all.Count;
        foreach (var r in _all)
        {
            h = h * 1_000_003 + r.Id * 7 + r.Faction + (int)r.Kind * 3 + r.From.X * 131L + r.From.Y * 8191L + r.From.Z + (r.Loose ? 17 : 0) + r.Facing * 37;
            if (r.Loose) h = h * 31 + r.At.X * 131L + r.At.Y * 8191L + r.At.Z;
            if (r.To is { } to) h = h * 31 + to.X * 131L + to.Y * 8191L + to.Z + 1;
            if (r.Statue is { } s) h = h * 31 + s.Id + s.Design.Hash();
            if (r.Part is { } p) h = h * 31 + p.Type.Index * 7 + p.Size + p.Orders.Length;
        }
        return h;
    }
}
