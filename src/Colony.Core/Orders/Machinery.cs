using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Nature;
using Colony.Core.World;

namespace Colony.Core.Orders;

/// <summary>What a console can work (docs/design/world.md, Consoles).</summary>
public enum LinkKind : byte { Gate, Door, Drawbridge, Pump, Trap }

/// <summary>
/// One machine a console works, named as commands name it: a gate, drawbridge or trap by id (and the cell it was linked at),
/// a plain door by its edge (cell and side), a pump by its cell.
/// </summary>
public readonly record struct MachineLink(LinkKind Kind, int Id, TilePos Cell, int Side);

/// <summary>A switch asked of a console (1: shut, bar, raise, start, let out; 0: open, unbar, lower, stop), done when someone works it.</summary>
public readonly record struct ConsoleOrder(MachineLink Link, int Action);

/// <summary>
/// A console of gears (docs/design/world.md, Consoles): a bank of levers and cranks in one cell from which a colony works its
/// machinery within its reach (gates and doors, drawbridges, pumps, net traps), from afar: no linking, every machine of the
/// colony in reach is worked from it as soon as it stands. Asked for a switch, it waits for
/// someone to come and work it (Construction work, trains Artifice); then every switch asked is thrown at once.
/// </summary>
public sealed class ControlConsole
{
    public int Id { get; internal init; }
    public int Faction { get; internal init; }
    public TilePos Cell { get; internal init; }
    internal readonly List<ConsoleOrder> PendingList = new();
    /// <summary>Switches asked for, waiting for someone to work the console.</summary>
    public IReadOnlyList<ConsoleOrder> Pending => PendingList;
    /// <summary>Who is on their way to work it, or working it (-1: nobody; not saved: claims start afresh on a load).</summary>
    public int Worker { get; internal set; } = -1;
    /// <summary>The folk posted at it (<see cref="Colonist.IsOperator"/>; -1: none): it throws what is asked as soon as it stands at
    /// the levers, shuts the gates and raises the drawbridges when foes come near, and now and then pulls the wrong lever.</summary>
    public int Operator { get; internal set; } = -1;
    /// <summary>What its operator shut or raised against a threat, to open or lower again once all is quiet.</summary>
    internal readonly List<MachineLink> AutoShut = new();
    /// <summary>How many machines its operator holds shut against foes now.</summary>
    public int HeldShut => AutoShut.Count;
    /// <summary>When its operator last saw a threat near.</summary>
    internal long ThreatAt;
}

/// <summary>How far a net trap is built: its gears, its rope net, its bait; then set (or holding what it caught).</summary>
public enum TrapStage : byte { Gears, Rope, Bait, Set }

/// <summary>
/// A net trap (docs/design/wildlife.md, Net traps): gears and a rope net in one cell, baited with meat. Set, it draws animals
/// from round about to the bait; the first to come up to it is caught in the net and held there, caged, until a console
/// linked to it lets it out, kept by the colony where it stands (a pen round the trap makes a zoo). Let out, it wants
/// baiting again.
/// </summary>
public sealed class Trap
{
    public int Id { get; internal init; }
    public int Faction { get; internal init; }
    public TilePos Cell { get; internal init; }
    public TrapStage Stage { get; internal set; }
    /// <summary>The animal in its net (-1: none).</summary>
    public int Caught { get; internal set; } = -1;
    public long CaughtAt { get; internal set; }
    /// <summary>Set and empty: baited, waiting.</summary>
    public bool Armed => Stage == TrapStage.Set && Caught < 0;
}

/// <summary>Consoles and net traps (see each): built as a blueprint in a cell (a trap in three stages: gears, rope, bait),
/// saved and hashed, the consoles' switches thrown when a colonist works one.</summary>
public sealed class Machinery
{
    private readonly List<ControlConsole> _consoles = new();
    private readonly List<Trap> _traps = new();
    private readonly Dictionary<TilePos, object> _byCell = new(); // (a lookup: never enumerated)
    private int _next = 1;

    public IReadOnlyList<ControlConsole> Consoles => _consoles;
    public IReadOnlyList<Trap> Traps => _traps;
    public int Version { get; private set; }

    public bool Occupied(TilePos p) => _byCell.ContainsKey(p);
    public ControlConsole? ConsoleAt(TilePos p) => _byCell.GetValueOrDefault(p) as ControlConsole;
    public Trap? TrapAt(TilePos p) => _byCell.GetValueOrDefault(p) as Trap;
    public ControlConsole? ConsoleById(int id) => _consoles.FirstOrDefault(c => c.Id == id);
    public Trap? TrapById(int id) => _traps.FirstOrDefault(t => t.Id == id);

    // ---- Costs ------------------------------------------------------------------------------------------------------

    /// <summary>A trap stage's blueprint material: 0 its gears, 1 its rope net, 2 its bait.</summary>
    public const int TrapGears = 0, TrapRope = 1, TrapBait = 2;

    public static BuildCost ConsoleCost() => new(Catalog.Item("wooden_gears"), Balance.ConsoleGears);

    public static BuildCost TrapCost(int stage) => stage switch
    {
        TrapRope => new BuildCost(Catalog.Item("rope"), Balance.TrapRope),
        TrapBait => new BuildCost(Catalog.Item("meat"), Balance.TrapBait),
        _ => new BuildCost(Catalog.Item("wooden_gears"), Balance.TrapGears),
    };

    public static int TrapTicks(int stage) => stage == TrapBait ? 30 : 90;

    // ---- Built and taken down ---------------------------------------------------------------------------------------

    /// <summary>A builder finished a console: it stands, working everything of its colony in reach.</summary>
    internal void ConsoleBuilt(ColonySim sim, Blueprint bp)
    {
        if (_byCell.ContainsKey(bp.Cell)) { sim.Items.Drop(bp.Cell, bp.Cost.Material, bp.Cost.Count); return; }
        var c = new ControlConsole { Id = _next++, Faction = bp.Faction, Cell = bp.Cell };
        _consoles.Add(c);
        _byCell[c.Cell] = c;
        Version++;
    }

    /// <summary>A builder finished a stage of a trap: its gears stand (the net next), its net is strung (the bait next), or it
    /// is baited and set.</summary>
    internal void TrapBuilt(ColonySim sim, Blueprint bp)
    {
        var t = TrapAt(bp.Cell);
        if (t is null)
        {
            if (_byCell.ContainsKey(bp.Cell)) { sim.Items.Drop(bp.Cell, bp.Cost.Material, bp.Cost.Count); return; }
            t = new Trap { Id = _next++, Faction = bp.Faction, Cell = bp.Cell };
            _traps.Add(t);
            _byCell[t.Cell] = t;
        }
        switch (bp.Material)
        {
            case TrapGears: t.Stage = TrapStage.Rope; sim.Constructions.PlaceStage(StructureKind.Trap, t.Cell, TrapRope, t.Faction); break;
            case TrapRope: t.Stage = TrapStage.Bait; sim.Constructions.PlaceStage(StructureKind.Trap, t.Cell, TrapBait, t.Faction); break;
            default: t.Stage = TrapStage.Set; break;
        }
        Version++;
    }

    /// <summary>Takes down the console or trap in a cell (its gears and rope left there; an animal in the trap goes free,
    /// wild again). False if there is none.</summary>
    internal bool Remove(ColonySim sim, TilePos cell)
    {
        if (!_byCell.TryGetValue(cell, out var thing)) return false;
        if (sim.Constructions.At(cell) is { Kind: StructureKind.Trap or StructureKind.Console } bp) sim.Constructions.Remove(bp);
        if (thing is ControlConsole c)
        {
            _consoles.Remove(c);
            SendHome(sim, c);
            var cost = ConsoleCost();
            sim.Items.Drop(cell, cost.Material, cost.Count);
        }
        else if (thing is Trap t)
        {
            if (sim.Wildlife.ById(t.Caught) is { } a) a.Caged = -1; // out of the net, wild as it was
            _traps.Remove(t);
            if (t.Stage >= TrapStage.Rope) Drop(TrapCost(TrapGears));
            if (t.Stage >= TrapStage.Bait) Drop(TrapCost(TrapRope));
            foreach (var con in _consoles) con.PendingList.RemoveAll(o => o.Link.Kind == LinkKind.Trap && o.Link.Id == t.Id);
            void Drop(BuildCost k) => sim.Items.Drop(cell, k.Material, k.Count);
        }
        _byCell.Remove(cell);
        Version++;
        return true;
    }

    // ---- Reach ------------------------------------------------------------------------------------------------------

    /// <summary>Whether a machine is within a console's reach (<see cref="Balance.ConsoleReach"/> across, <see cref="Balance.ConsoleReachUp"/> up or down).</summary>
    public static bool InReach(ControlConsole c, TilePos p) =>
        Math.Max(Math.Abs(p.X - c.Cell.X), Math.Abs(p.Y - c.Cell.Y)) <= Balance.ConsoleReach && Math.Abs(p.Z - c.Cell.Z) <= Balance.ConsoleReachUp;

    /// <summary>
    /// The machine of a kind at a cell (a gate on any edge of it or the cell over it, a plain door on one of its edges, a
    /// drawbridge whose hinge or span it is, a pump, a trap), as a link a console of <paramref name="faction"/> can hold; or why not.
    /// </summary>
    public static (MachineLink? Link, string? Why) Find(ColonySim sim, LinkKind kind, TilePos cell, int side, int faction)
    {
        bool Mine(int f) => f == faction || sim.Factions.Count <= 1;
        switch (kind)
        {
            case LinkKind.Gate:
                if (sim.Gates.Near(cell) is not { } g) return (null, "no door built with the door tool there");
                return Mine(g.Faction) ? (new MachineLink(kind, g.Id, g.EdgeCell(0, 0), g.Side), null) : (null, "that door is another colony's");
            case LinkKind.Door:
                if (Gates.PlainDoor(sim.World, cell, side) is not { } d) return (null, "no plain door there");
                return (new MachineLink(kind, 0, d.Cell, d.Side), null);
            case LinkKind.Drawbridge:
                if (sim.Drawbridges.At(cell) is not { } b) return (null, "no drawbridge there");
                return Mine(b.Faction) ? (new MachineLink(kind, b.Id, b.Hinge, -1), null) : (null, "that drawbridge is another colony's");
            case LinkKind.Pump:
                if (sim.Waterworks.At(cell) is not Fluids.Pump p) return (null, "no pump there");
                return Mine(p.Faction) ? (new MachineLink(kind, 0, p.Cell, -1), null) : (null, "that pump is another colony's");
            default:
                if (sim.Machinery.TrapAt(cell) is not { } t) return (null, "no net trap there");
                return Mine(t.Faction) ? (new MachineLink(kind, t.Id, t.Cell, -1), null) : (null, "that trap is another colony's");
        }
    }

    /// <summary>Whether consoles work a machine: gates bigger than a cell, drawbridges, pumps and traps (a plain door or a
    /// one-cell gate is barred or shut by hand, from its own Inspect).</summary>
    public static bool Worked(ColonySim sim, MachineLink l) => l.Kind switch
    {
        LinkKind.Door => false,
        LinkKind.Gate => sim.Gates.All.FirstOrDefault(g => g.Id == l.Id) is { Cells: > 1 },
        _ => true,
    };

    /// <summary>What a kind of machine is called.</summary>
    public static string Noun(LinkKind k) => k switch
    {
        LinkKind.Gate => "a door built with the door tool",
        LinkKind.Door => "a plain door",
        LinkKind.Drawbridge => "a drawbridge",
        LinkKind.Pump => "a pump",
        _ => "a net trap",
    };

    /// <summary>The nearest console of <paramref name="faction"/> that reaches a cell (null: none does).</summary>
    public ControlConsole? ConsoleFor(ColonySim sim, TilePos cell, int faction)
    {
        ControlConsole? best = null;
        int bestD = int.MaxValue;
        foreach (var c in _consoles)
        {
            if (!InReach(c, cell) || (c.Faction != faction && sim.Factions.Count > 1)) continue;
            int d = Math.Max(Math.Abs(cell.X - c.Cell.X), Math.Abs(cell.Y - c.Cell.Y)) + Math.Abs(cell.Z - c.Cell.Z);
            if (d < bestD) (best, bestD) = (c, d);
        }
        return best;
    }

    /// <summary>
    /// The machinery a console works: every gate, drawbridge, pump and net trap of its colony within reach, and (with
    /// <paramref name="doors"/>, a scan of the edges round it, at most <paramref name="maxDoors"/>) the plain doors. Named as
    /// <see cref="Find"/> names them, nearest first.
    /// </summary>
    public static List<MachineLink> Within(ColonySim sim, ControlConsole c, bool doors, int maxDoors = 48)
    {
        bool Mine(int f) => f == c.Faction || sim.Factions.Count <= 1;
        var list = new List<MachineLink>();
        foreach (var g in sim.Gates.All) if (Mine(g.Faction) && g.Cells > 1 && InReach(c, g.EdgeCell(0, 0))) list.Add(new MachineLink(LinkKind.Gate, g.Id, g.EdgeCell(0, 0), g.Side));
        foreach (var b in sim.Drawbridges.All) if (Mine(b.Faction) && InReach(c, b.Hinge)) list.Add(new MachineLink(LinkKind.Drawbridge, b.Id, b.Hinge, -1));
        foreach (var p in sim.Waterworks.Pumps) if (Mine(p.Faction) && InReach(c, p.Cell)) list.Add(new MachineLink(LinkKind.Pump, 0, p.Cell, -1));
        foreach (var t in sim.Machinery.Traps) if (Mine(t.Faction) && InReach(c, t.Cell)) list.Add(new MachineLink(LinkKind.Trap, t.Id, t.Cell, -1));
        if (doors)
        {
            var w = sim.World;
            int r = Balance.ConsoleReach, up = Math.Min(Balance.ConsoleReachUp, 4), found = 0;
            for (int z = c.Cell.Z - up; z <= c.Cell.Z + up && found < maxDoors; z++)
            for (int y = c.Cell.Y - r; y <= c.Cell.Y + r && found < maxDoors; y++)
            for (int x = c.Cell.X - r; x <= c.Cell.X + r && found < maxDoors; x++)
            {
                var p = new TilePos(x, y, z);
                if (!w.InBounds(p)) continue;
                foreach (int side in new[] { EdgeInfo.East, EdgeInfo.North })
                {
                    byte e = w.Edge(p, side);
                    if (EdgeInfo.Kind(e) == EdgeKind.Door && !EdgeInfo.IsGateDoor(e)) { list.Add(new MachineLink(LinkKind.Door, 0, p, side)); found++; }
                }
            }
        }
        list.Sort((a, b) => Dist(c, a.Cell).CompareTo(Dist(c, b.Cell)));
        return list;
    }

    private static int Dist(ControlConsole c, TilePos p) => Math.Max(Math.Abs(p.X - c.Cell.X), Math.Abs(p.Y - c.Cell.Y)) + Math.Abs(p.Z - c.Cell.Z);
    /// <summary>Whether a machine still stands (a gate, drawbridge or trap by id; a door or pump at its cell).</summary>
    public static bool Stands(ColonySim sim, MachineLink l) => l.Kind switch
    {
        LinkKind.Gate => sim.Gates.All.Any(g => g.Id == l.Id),
        LinkKind.Door => Gates.PlainDoor(sim.World, l.Cell, l.Side) is not null,
        LinkKind.Drawbridge => sim.Drawbridges.All.Any(b => b.Id == l.Id),
        LinkKind.Pump => sim.Waterworks.At(l.Cell) is Fluids.Pump,
        _ => sim.Machinery.TrapById(l.Id) is not null,
    };

    /// <summary>What a machine is doing now (1: shut, barred, raised, running, holding an animal; 0: the other way).</summary>
    public static int StateOf(ColonySim sim, MachineLink l) => l.Kind switch
    {
        LinkKind.Gate => sim.Gates.All.FirstOrDefault(g => g.Id == l.Id) is { } g && g.WantShut ? 1 : 0,
        LinkKind.Door => sim.Gates.Barred(l.Cell, l.Side) ? 1 : 0,
        LinkKind.Drawbridge => sim.Drawbridges.All.FirstOrDefault(b => b.Id == l.Id) is { } b && b.WantRaised ? 1 : 0,
        LinkKind.Pump => sim.Waterworks.At(l.Cell) is Fluids.Pump { Off: false } ? 1 : 0,
        _ => sim.Machinery.TrapById(l.Id) is { Caught: >= 0 } ? 1 : 0,
    };

    /// <summary>Asks a switch of a console (replacing one asked of the same machine before).</summary>
    internal void Ask(ControlConsole c, MachineLink l, int action)
    {
        c.PendingList.RemoveAll(o => o.Link == l);
        c.PendingList.Add(new ConsoleOrder(l, action));
        Version++;
    }

    internal void Claim(ControlConsole c, int colonist) { c.Worker = colonist; Version++; }
    internal void Release(ControlConsole c, int colonist) { if (c.Worker == colonist) { c.Worker = -1; Version++; } }

    /// <summary>Someone worked the console: every switch asked of it is thrown.</summary>
    internal void Work(ColonySim sim, ControlConsole c, Colonist by)
    {
        foreach (var o in c.PendingList) Throw(sim, c, o, by);
        c.PendingList.Clear();
        c.Worker = -1;
        Version++;
    }

    private void Throw(ColonySim sim, ControlConsole c, ConsoleOrder o, Colonist by)
    {
        var l = o.Link;
        if (!Stands(sim, l)) return; // (gone since it was asked)
        bool on = o.Action != 0;
        switch (l.Kind)
        {
            case LinkKind.Gate:
                if (sim.Gates.All.FirstOrDefault(g => g.Id == l.Id) is { } g) sim.Gates.Want(g, on);
                break;
            case LinkKind.Door:
                sim.Gates.SetBar(sim, l.Cell, l.Side, c.Faction, on);
                break;
            case LinkKind.Drawbridge:
                if (sim.Drawbridges.All.FirstOrDefault(b => b.Id == l.Id) is { } b) sim.Drawbridges.Want(b, on);
                break;
            case LinkKind.Pump:
                sim.Waterworks.SetOn(l.Cell, on);
                break;
            default:
                if (on && TrapById(l.Id) is { } t) LetOut(sim, t, c.Faction, by);
                break;
        }
    }

    // ---- Operators --------------------------------------------------------------------------------------------------

    /// <summary>
    /// Posts a folk at a console: one steps out of the colony's nearest hall with folk in it (still counted there, as a levy
    /// is) and walks to the levers. Returns the operator, or why not.
    /// </summary>
    internal (Colonist? Operator, string? Why) Post(ColonySim sim, ControlConsole c)
    {
        if (c.Operator >= 0 && ColonistOf(sim, c.Operator) is { Dead: false }) return (null, "It has an operator already");
        var spots = new List<TilePos>();
        foreach (var s in new[] { c.Cell.Offset(1, 0, 0), c.Cell.Offset(-1, 0, 0), c.Cell.Offset(0, 1, 0), c.Cell.Offset(0, -1, 0), c.Cell })
            if (sim.World.InBounds(s) && Navigation.Movement.IsStandable(sim.World, s)) spots.Add(s);
        if (spots.Count == 0) return (null, "Nowhere to stand at its levers");
        var folk = sim.Factions[c.Faction].Folk;
        FolkDistrict? hall = null;
        int best = int.MaxValue;
        foreach (var d in folk.Districts)
        {
            if (d.Count < 1) continue;
            var lo = Folk.Box(d.Room).Lo;
            int dist = Math.Abs(lo.X - c.Cell.X) + Math.Abs(lo.Y - c.Cell.Y) + Math.Abs(lo.Z - c.Cell.Z) * 4;
            if (dist < best || dist == best && hall is not null && d.Room.Id < hall.Room.Id) (hall, best) = (d, dist);
        }
        if (hall is null) return (null, "No hall of yours has folk to spare");
        if (folk.Muster(sim, hall.Room.Id, c.Id) is not { } at) return (null, $"{hall.Room.Name} has no floor to step out from");
        var op = sim.AddColonist(sim.NameFor(c.Faction, unchecked((int)sim.Tick * 61 + c.Id), sim.ColonistsEver), at, noNeeds: true, faction: c.Faction);
        op.SetUpOperator(sim, hall.Room.Id, c, spots[0]);
        c.Operator = op.Id;
        c.AutoShut.Clear();
        Version++;
        return (op, null);
    }

    /// <summary>A colonist by id (null: none on the map).</summary>
    public static Colonist? ColonistOf(ColonySim sim, int id)
    {
        if (id < 0) return null;
        foreach (var o in sim.Colonists) if (o.Id == id) return o;
        return null;
    }

    /// <summary>Sends a console's operator home (back to being counted in its hall).</summary>
    internal void SendHome(ColonySim sim, ControlConsole c)
    {
        if (c.Operator >= 0 && ColonistOf(sim, c.Operator) is { Dead: false } op && op.OperatorOf == c.Id) sim.Depart(op);
        c.Operator = -1;
        c.AutoShut.Clear();
        Version++;
    }

    /// <summary>A console's operator died or was taken: the console has none until the player posts another.</summary>
    internal void OperatorLost(ColonySim sim, Colonist op)
    {
        if (ConsoleById(op.OperatorOf) is not { } c || c.Operator != op.Id) return;
        c.Operator = -1;
        c.AutoShut.Clear();
        Version++;
        sim.Announce($"{op.Name}, who minded the console, is lost: post another folk at it from its Inspect", c.Faction, EventKind.Bad, at: c.Cell);
    }

    /// <summary>
    /// An operator's round (every <see cref="Balance.OperatorRoundTicks"/>): at its post it throws every switch asked; it shuts
    /// the gates and raises the drawbridges in reach while foes or beasts of prey are within <see cref="Balance.OperatorWatch"/>
    /// cells, opening what it shut once all has been quiet for <see cref="Balance.OperatorCalmTicks"/>; and about once in
    /// 1/<see cref="Balance.OperatorBlunder"/> days it pulls the wrong lever.
    /// </summary>
    private void OperatorRound(ColonySim sim, ControlConsole c)
    {
        if (ColonistOf(sim, c.Operator) is not { Dead: false } op || op.OperatorOf != c.Id) { c.Operator = -1; c.AutoShut.Clear(); Version++; return; }
        if (!op.AtPost(c)) return;
        long t = sim.Tick;
        if (c.PendingList.Count > 0) Work(sim, c, op);
        if (Threatened(sim, c))
        {
            c.ThreatAt = t;
            var shut = new List<string>();
            foreach (var l in Within(sim, c, doors: false))
            {
                if (l.Kind is not (LinkKind.Gate or LinkKind.Drawbridge) || StateOf(sim, l) != 0 || c.AutoShut.Contains(l)) continue;
                Throw(sim, c, new ConsoleOrder(l, 1), op);
                c.AutoShut.Add(l);
                shut.Add(l.Kind == LinkKind.Gate ? "a door" : "a drawbridge");
            }
            if (shut.Count > 0)
            {
                Version++;
                sim.Announce($"{op.Name} at the console sees foes near: {Count(shut)} {(shut.Count == 1 ? "is" : "are")} shut against them", c.Faction, EventKind.Bad, at: c.Cell);
            }
        }
        else if (c.AutoShut.Count > 0 && t - c.ThreatAt >= Balance.OperatorCalmTicks)
        {
            foreach (var l in c.AutoShut) if (Stands(sim, l) && StateOf(sim, l) == 1) Throw(sim, c, new ConsoleOrder(l, 0), op);
            sim.Announce($"All is quiet: {op.Name} at the console opens what it shut", c.Faction, EventKind.Good, at: c.Cell);
            c.AutoShut.Clear();
            Version++;
        }
        // Now and then the wrong lever (a folk, not a champion): once a day at most, at a time of day of its own.
        if ((t / Balance.OperatorRoundTicks + c.Id * 37L) % (Balance.Day / Balance.OperatorRoundTicks) == 0 && Procedural.Noise.Hash(unchecked((int)(t / Balance.Day)), c.Id, op.Id, 0x0b1) < Balance.OperatorBlunder)
        {
            var all = Within(sim, c, doors: false).Where(l => l.Kind != LinkKind.Trap || StateOf(sim, l) == 1).ToList();
            if (all.Count == 0) return;
            var l = all[(int)(Procedural.Noise.Hash(unchecked((int)t), c.Id, 0x0b2, 0) * all.Count) % all.Count];
            int action = 1 - StateOf(sim, l);
            Throw(sim, c, new ConsoleOrder(l, action), op);
            c.AutoShut.Remove(l);
            Version++;
            string what = l.Kind switch
            {
                LinkKind.Gate => action == 1 ? "a door slams shut" : "a door swings open",
                LinkKind.Drawbridge => action == 1 ? "a drawbridge rises" : "a drawbridge comes down",
                LinkKind.Pump => action == 1 ? "a pump starts up" : "a pump stops",
                _ => "the beast in a net trap is let out",
            };
            sim.Announce($"{op.Name} at the console pulls the wrong lever: {what}", c.Faction, EventKind.Bad, at: l.Cell);
        }
    }

    /// <summary>Whether foes (a people at war with the console's colony) or beasts of prey, ravagers or any beast on the attack are near it.</summary>
    private static bool Threatened(ColonySim sim, ControlConsole c)
    {
        bool Near(TilePos p) => Math.Max(Math.Abs(p.X - c.Cell.X), Math.Abs(p.Y - c.Cell.Y)) <= Balance.OperatorWatch && Math.Abs(p.Z - c.Cell.Z) <= Balance.ConsoleReachUp;
        foreach (var a in sim.Wildlife.All)
            if ((a.Hostile || a.Kind.IsPredator || a.Kind.IsRavager) && !a.Dead && !a.Gone && a.Caged < 0 && a.Kept < 0 && Near(a.Position)) return true;
        if (sim.Civs.Wars.Any)
            foreach (var o in sim.Colonists)
                if (o.Faction != c.Faction && !o.Dead && !o.Downed && !o.IsCaptive && Near(o.Position) && sim.Civs.Wars.AtWar(sim, o.Faction, c.Faction)) return true;
        return false;
    }

    private static string Count(List<string> things)
    {
        int doors = things.Count(s => s == "a door"), bridges = things.Count - doors;
        string D(int n, string one, string many) => n == 1 ? one : $"{n} {many}";
        return doors > 0 && bridges > 0 ? $"{D(doors, "a door", "doors")} and {D(bridges, "a drawbridge", "drawbridges")}"
            : doors > 0 ? D(doors, "a door", "doors") : D(bridges, "a drawbridge", "drawbridges");
    }

    // ---- Traps ------------------------------------------------------------------------------------------------------

    /// <summary>Whether a net trap can catch an animal: not a ravager (it tears through), not one of the water, free and wild.</summary>
    public static bool Catchable(Animal a) => !a.Dead && a.Caged < 0 && a.Kept < 0 && !a.Kind.IsRavager && !a.Kind.IsAquatic;

    /// <summary>Each tick: set traps draw animals round about to their bait and catch the first to come up to one.</summary>
    internal void Tick(ColonySim sim)
    {
        long t = sim.Tick;
        if (_consoles.Count > 0 && t % Balance.OperatorRoundTicks == 0)
            foreach (var c in _consoles.ToList()) if (c.Operator >= 0) OperatorRound(sim, c);
        if (_traps.Count == 0) return;
        foreach (var trap in _traps)
        {
            if (trap.Caught >= 0 && sim.Wildlife.ById(trap.Caught) is not { Caged: >= 0 })
            {
                // Its catch died in the net (or was freed by other means): baited again.
                trap.Caught = -1;
                Rebait(sim, trap);
                continue;
            }
            if (!trap.Armed || (t + trap.Id) % 5 != 0) continue;
            bool lure = (t + trap.Id) % 40 == 0;
            foreach (var a in sim.Wildlife.All)
            {
                if (!Catchable(a) || a.Gone || Math.Abs(a.Position.Z - trap.Cell.Z) > 1) continue;
                int d = Wildlife.Dist(a.Position, trap.Cell);
                if (d <= 1 && a.Position.Z == trap.Cell.Z)
                {
                    Catch(sim, trap, a);
                    break;
                }
                if (lure && d <= Balance.TrapLure && a.Mode is AnimalMode.Graze or AnimalMode.Wander or AnimalMode.Rest)
                {
                    a.Goal = trap.Cell; // the bait draws it
                    a.Mode = AnimalMode.Wander;
                    a.ModeUntil = t + 400;
                }
            }
        }
    }

    private void Catch(ColonySim sim, Trap trap, Animal a)
    {
        a.Caged = trap.Id;
        a.Roamer = -1; // out of its group for good
        a.ClearTarget();
        a.Path = null;
        a.NextStep = null;
        a.Position = trap.Cell;
        a.Mode = AnimalMode.Rest;
        trap.Caught = a.Id;
        trap.CaughtAt = sim.Tick;
        Version++;
        sim.Announce($"{Cap(a.Kind.A)} is caught in your net trap: let it out from a console within {Balance.ConsoleReach} cells, where it stands", trap.Faction, EventKind.Good, at: trap.Cell);
    }

    /// <summary>Lets the animal in a trap out where it stands, kept by the colony (it stays there and minds its own business);
    /// the trap wants baiting again.</summary>
    internal void LetOut(ColonySim sim, Trap t, int faction, Colonist? by)
    {
        if (sim.Wildlife.ById(t.Caught) is { } a)
        {
            a.Caged = -1;
            a.Kept = faction;
            a.Home = t.Cell;
            a.Goal = t.Cell;
            a.Mode = AnimalMode.Graze;
            a.ModeUntil = sim.Tick + 120;
            sim.Announce($"{Cap(a.Kind.A)} is let out of the net trap{(by is null ? "" : $" by {by.Name}")}: kept by the colony, it stays where it was let out", faction, EventKind.Good, at: t.Cell);
        }
        t.Caught = -1;
        Rebait(sim, t);
        Version++;
    }

    private static void Rebait(ColonySim sim, Trap t)
    {
        t.Stage = TrapStage.Bait;
        if (sim.Constructions.At(t.Cell) is null) sim.Constructions.PlaceStage(StructureKind.Trap, t.Cell, TrapBait, t.Faction);
    }

    private static string Cap(string s) => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;

    // ---- Saves ------------------------------------------------------------------------------------------------------

    // ---- Labels ----------------------------------------------------------------------------------------------------

    private readonly List<(MachineLink Key, string Text)> _labels = new();

    /// <summary>A machine as a label is kept for it: a gate, drawbridge or trap by id, a pump (or door) by its cell and side.</summary>
    private static MachineLink KeyOf(MachineLink l) => l.Kind is LinkKind.Pump or LinkKind.Door ? l with { Id = 0 } : new MachineLink(l.Kind, l.Id, default, 0);

    /// <summary>The name the player gave a machine (null: none), shown in its Inspect and on consoles.</summary>
    public string? LabelOf(MachineLink l)
    {
        var key = KeyOf(l);
        foreach (var (k, t) in _labels) if (k == key) return t;
        return null;
    }

    /// <summary>Names a machine (empty: its name taken off); labels of machines gone are dropped.</summary>
    internal void SetLabel(ColonySim sim, MachineLink l, string text)
    {
        var key = KeyOf(l);
        _labels.RemoveAll(x => x.Key == key || !Stands(sim, x.Key));
        if (text.Length > 0) _labels.Add((key, text));
        Version++;
    }

    internal void Settle()
    {
        foreach (var c in _consoles) c.Worker = -1;
    }

    internal long Hash()
    {
        long h = _consoles.Count * 31L + _traps.Count;
        foreach (var c in _consoles)
        {
            h = h * 1000003 + c.Id * 31L + c.Cell.X * 7 + c.Cell.Y * 13 + c.Cell.Z * 3 + c.Faction * 5;
            foreach (var o in c.PendingList) h = h * 19 + (int)o.Link.Kind + o.Link.Id * 3 + o.Action * 7 + o.Link.Cell.X;
            h = h * 23 + c.Operator * 5L + c.ThreatAt % 100003 + c.AutoShut.Count;
        }
        foreach (var t in _traps) h = h * 1000003 + t.Id * 31L + t.Cell.X * 7 + t.Cell.Y * 13 + t.Cell.Z * 3 + (int)t.Stage * 5 + t.Caught * 11L + t.Faction;
        h = h * 29 + _labels.Count;
        return h;
    }

    private static void Write(BinaryWriter w, MachineLink l) { w.Write((byte)l.Kind); w.Write(l.Id); Net.SnapIO.Write(w, l.Cell); w.Write((sbyte)l.Side); }
    private static MachineLink ReadLink(BinaryReader r) => new((LinkKind)r.ReadByte(), r.ReadInt32(), Net.SnapIO.ReadPos(r), r.ReadSByte());

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_next);
        w.Write(_consoles.Count);
        foreach (var c in _consoles)
        {
            w.Write(c.Id); w.Write(c.Faction); Net.SnapIO.Write(w, c.Cell);
            w.Write(c.PendingList.Count);
            foreach (var o in c.PendingList) { Write(w, o.Link); w.Write((byte)o.Action); }
            w.Write(c.Operator); w.Write(c.ThreatAt); // version 87
            w.Write(c.AutoShut.Count);
            foreach (var l in c.AutoShut) Write(w, l);
        }
        w.Write(_traps.Count);
        foreach (var t in _traps) { w.Write(t.Id); w.Write(t.Faction); Net.SnapIO.Write(w, t.Cell); w.Write((byte)t.Stage); w.Write(t.Caught); w.Write(t.CaughtAt); }
        w.Write(_labels.Count); // version 90
        foreach (var (k, text) in _labels) { Write(w, k); w.Write(text); }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _consoles.Clear();
        _traps.Clear();
        _byCell.Clear();
        _next = r.ReadInt32();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var c = new ControlConsole { Id = r.ReadInt32(), Faction = r.ReadInt32(), Cell = Net.SnapIO.ReadPos(r) };
            if (Net.SnapIO.Before(86)) for (int k = r.ReadInt32(); k > 0; k--) ReadLink(r); // (links of old, before consoles worked all in reach)
            for (int k = r.ReadInt32(); k > 0; k--) c.PendingList.Add(new ConsoleOrder(ReadLink(r), r.ReadByte()));
            if (!Net.SnapIO.Before(87))
            {
                c.Operator = r.ReadInt32(); c.ThreatAt = r.ReadInt64();
                for (int k = r.ReadInt32(); k > 0; k--) c.AutoShut.Add(ReadLink(r));
            }
            _consoles.Add(c);
            _byCell[c.Cell] = c;
        }
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var t = new Trap { Id = r.ReadInt32(), Faction = r.ReadInt32(), Cell = Net.SnapIO.ReadPos(r) };
            t.Stage = (TrapStage)r.ReadByte(); t.Caught = r.ReadInt32(); t.CaughtAt = r.ReadInt64();
            _traps.Add(t);
            _byCell[t.Cell] = t;
        }
        _labels.Clear();
        if (!Net.SnapIO.Before(90)) for (int n = r.ReadInt32(); n > 0; n--) _labels.Add((ReadLink(r), r.ReadString()));
        Version++;
    }
}
