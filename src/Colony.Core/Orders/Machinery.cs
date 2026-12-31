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
/// machinery linked to it (gates and doors, drawbridges, pumps, net traps), from afar. Asked for a switch, it waits for
/// someone to come and work it (Construction work, trains Artifice); then every switch asked is thrown at once.
/// </summary>
public sealed class ControlConsole
{
    public int Id { get; internal init; }
    public int Faction { get; internal init; }
    public TilePos Cell { get; internal init; }
    internal readonly List<MachineLink> LinkList = new();
    internal readonly List<ConsoleOrder> PendingList = new();
    public IReadOnlyList<MachineLink> Links => LinkList;
    /// <summary>Switches asked for, waiting for someone to work the console.</summary>
    public IReadOnlyList<ConsoleOrder> Pending => PendingList;
    /// <summary>Who is on their way to work it, or working it (-1: nobody; not saved: claims start afresh on a load).</summary>
    public int Worker { get; internal set; } = -1;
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

    /// <summary>A builder finished a console: it stands, linked to nothing yet.</summary>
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
            var cost = ConsoleCost();
            sim.Items.Drop(cell, cost.Material, cost.Count);
        }
        else if (thing is Trap t)
        {
            if (sim.Wildlife.ById(t.Caught) is { } a) a.Caged = -1; // out of the net, wild as it was
            _traps.Remove(t);
            if (t.Stage >= TrapStage.Rope) Drop(TrapCost(TrapGears));
            if (t.Stage >= TrapStage.Bait) Drop(TrapCost(TrapRope));
            foreach (var con in _consoles) con.LinkList.RemoveAll(l => l.Kind == LinkKind.Trap && l.Id == t.Id);
            void Drop(BuildCost k) => sim.Items.Drop(cell, k.Material, k.Count);
        }
        _byCell.Remove(cell);
        Version++;
        return true;
    }

    // ---- Links ------------------------------------------------------------------------------------------------------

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

    /// <summary>What a kind of machine is called.</summary>
    public static string Noun(LinkKind k) => k switch
    {
        LinkKind.Gate => "a door built with the door tool",
        LinkKind.Door => "a plain door",
        LinkKind.Drawbridge => "a drawbridge",
        LinkKind.Pump => "a pump",
        _ => "a net trap",
    };

    internal string Link(ControlConsole c, MachineLink link)
    {
        if (!InReach(c, link.Cell)) return $"too far from the console (it reaches {Balance.ConsoleReach} cells across, {Balance.ConsoleReachUp} levels up or down)";
        if (c.LinkList.Contains(link)) return "already linked to this console";
        if (c.LinkList.Count >= Balance.ConsoleLinks) return $"a console works at most {Balance.ConsoleLinks} machines";
        c.LinkList.Add(link);
        Version++;
        return "";
    }

    internal void Unlink(ControlConsole c, int index)
    {
        if ((uint)index >= (uint)c.LinkList.Count) return;
        var l = c.LinkList[index];
        c.LinkList.RemoveAt(index);
        c.PendingList.RemoveAll(o => o.Link == l);
        Version++;
    }

    /// <summary>Whether a linked machine still stands (a gate, drawbridge or trap by id; a door or pump at its cell).</summary>
    public static bool Stands(ColonySim sim, MachineLink l) => l.Kind switch
    {
        LinkKind.Gate => sim.Gates.All.Any(g => g.Id == l.Id),
        LinkKind.Door => Gates.PlainDoor(sim.World, l.Cell, l.Side) is not null,
        LinkKind.Drawbridge => sim.Drawbridges.All.Any(b => b.Id == l.Id),
        LinkKind.Pump => sim.Waterworks.At(l.Cell) is Fluids.Pump,
        _ => sim.Machinery.TrapById(l.Id) is not null,
    };

    /// <summary>What a linked machine is doing now (1: shut, barred, raised, running, holding an animal; 0: the other way).</summary>
    public static int StateOf(ColonySim sim, MachineLink l) => l.Kind switch
    {
        LinkKind.Gate => sim.Gates.All.FirstOrDefault(g => g.Id == l.Id) is { } g && g.WantShut ? 1 : 0,
        LinkKind.Door => sim.Gates.Barred(l.Cell, l.Side) ? 1 : 0,
        LinkKind.Drawbridge => sim.Drawbridges.All.FirstOrDefault(b => b.Id == l.Id) is { } b && b.WantRaised ? 1 : 0,
        LinkKind.Pump => sim.Waterworks.At(l.Cell) is Fluids.Pump { Off: false } ? 1 : 0,
        _ => sim.Machinery.TrapById(l.Id) is { Caught: >= 0 } ? 1 : 0,
    };

    /// <summary>Asks a switch of a console (replacing one asked of the same machine before).</summary>
    internal void Ask(ControlConsole c, int index, int action)
    {
        var l = c.LinkList[index];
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

    // ---- Traps ------------------------------------------------------------------------------------------------------

    /// <summary>Whether a net trap can catch an animal: not a ravager (it tears through), not one of the water, free and wild.</summary>
    public static bool Catchable(Animal a) => !a.Dead && a.Caged < 0 && a.Kept < 0 && !a.Kind.IsRavager && !a.Kind.IsAquatic;

    /// <summary>Each tick: set traps draw animals round about to their bait and catch the first to come up to one.</summary>
    internal void Tick(ColonySim sim)
    {
        if (_traps.Count == 0) return;
        long t = sim.Tick;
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
        sim.Announce($"{Cap(a.Kind.A)} is caught in your net trap: link the trap to a console to let it out where it stands", trap.Faction, EventKind.Good, at: trap.Cell);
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
            foreach (var l in c.LinkList) h = h * 17 + (int)l.Kind * 3 + l.Id * 7 + l.Cell.X * 11 + l.Cell.Y * 13 + l.Cell.Z + l.Side * 5;
            foreach (var o in c.PendingList) h = h * 19 + (int)o.Link.Kind + o.Link.Id * 3 + o.Action * 7 + o.Link.Cell.X;
        }
        foreach (var t in _traps) h = h * 1000003 + t.Id * 31L + t.Cell.X * 7 + t.Cell.Y * 13 + t.Cell.Z * 3 + (int)t.Stage * 5 + t.Caught * 11L + t.Faction;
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
            w.Write(c.LinkList.Count);
            foreach (var l in c.LinkList) Write(w, l);
            w.Write(c.PendingList.Count);
            foreach (var o in c.PendingList) { Write(w, o.Link); w.Write((byte)o.Action); }
        }
        w.Write(_traps.Count);
        foreach (var t in _traps) { w.Write(t.Id); w.Write(t.Faction); Net.SnapIO.Write(w, t.Cell); w.Write((byte)t.Stage); w.Write(t.Caught); w.Write(t.CaughtAt); }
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
            for (int k = r.ReadInt32(); k > 0; k--) c.LinkList.Add(ReadLink(r));
            for (int k = r.ReadInt32(); k > 0; k--) c.PendingList.Add(new ConsoleOrder(ReadLink(r), r.ReadByte()));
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
        Version++;
    }
}
