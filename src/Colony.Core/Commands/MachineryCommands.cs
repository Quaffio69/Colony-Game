using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Commands;

// ---- Barred doors, pumps, consoles and net traps (docs/design/world.md, Consoles; wildlife.md, Net traps) -------------

/// <summary>Bars or unbars the plain door on an edge of this cell (<see cref="Side"/>, or -1: whichever side it is on, or the
/// cell over it): barred, nobody opens it, your own people neither.</summary>
public sealed record BarDoor(TilePos Cell, int Side, bool Barred) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (Gates.PlainDoor(sim.World, Cell, Side) is not { } d) return "No plain door there (a door built with the door tool is shut from its own Inspect)";
        if (!Barred && sim.Gates.Bars.FirstOrDefault(b => b.Cell == d.Cell && b.Side == d.Side) is { } bar && bar.Faction != Player && sim.Factions.Count > 1)
            return "Another colony barred that door";
        sim.Gates.SetBar(sim, d.Cell, d.Side, Player, Barred);
        return Barred ? "The door is barred: nobody opens it until it is unbarred" : "The door is unbarred: everyone may pass";
    }
}

/// <summary>Starts or stops the pump in a cell.</summary>
public sealed record SetPump(TilePos Cell, bool On) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Waterworks.HeadOf(Cell) is not { } p) return "No pump there";
        if (p.Faction != Player && sim.Factions.Count > 1) return "That pump is another colony's";
        sim.Waterworks.SetOn(Cell, On);
        return On ? "The pump runs" : "The pump is stopped: it draws no power";
    }
}

/// <summary>Asks the console in <see cref="Console"/> to throw a switch on a machine within its reach (of <see cref="Kind"/>, at
/// <see cref="Cell"/>; a plain door by its <see cref="Side"/>; <see cref="Action"/> 1: shut, bar, raise, start, let out; 0: open,
/// unbar, lower, stop): done once someone comes and works the console. No linking: a console works everything of its colony
/// in reach.</summary>
public sealed record WorkConsole(TilePos Console, LinkKind Kind, TilePos Cell, int Side, int Action) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Machinery.ConsoleAt(Console) is not { } c) return "No console there";
        if (c.Faction != Player && sim.Factions.Count > 1) return "That console is another colony's";
        var (link, why) = Machinery.Find(sim, Kind, Cell, Side, Player);
        if (link is not { } l) return $"Can't: {why}";
        if (!Machinery.Worked(sim, l)) return "Consoles work only gates (doors built with the door tool bigger than one cell), drawbridges, pumps and traps: bar this one from its own Inspect";
        if (!Machinery.InReach(c, l.Cell)) return $"Too far from that console (it reaches {Balance.ConsoleReach} cells across, {Balance.ConsoleReachUp} levels up or down)";
        if (l.Kind == LinkKind.Trap && Machinery.StateOf(sim, l) == 0) return "The trap holds nothing to let out";
        sim.Machinery.Ask(c, l, Action == 0 ? 0 : 1);
        return "Asked of the console: someone on construction work will come and throw the switch";
    }
}

/// <summary>Posts a folk at the console in <see cref="Console"/> to mind it (<see cref="On"/>), or sends its operator home. The
/// operator throws what is asked at once, shuts the gates and raises the drawbridges when foes come near, and now and then
/// pulls the wrong lever; one who dies is replaced only by posting another.</summary>
public sealed record SetOperator(TilePos Console, bool On) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Machinery.ConsoleAt(Console) is not { } c) return "No console there";
        if (c.Faction != Player && sim.Factions.Count > 1) return "That console is another colony's";
        if (!On)
        {
            if (c.Operator < 0) return "It has no operator";
            sim.Machinery.SendHome(sim, c);
            return "The operator goes home to its hall";
        }
        var (op, why) = sim.Machinery.Post(sim, c);
        return op is null ? $"Can't: {why}" : $"{op.Name} steps out of the hall to mind the console";
    }
}

/// <summary>Names a machine (a gate, drawbridge, pump or net trap; a plain door too) so it is told apart on consoles and in
/// its Inspect; an empty <see cref="Text"/> takes the name off.</summary>
public sealed record LabelMachine(LinkKind Kind, TilePos Cell, int Side, string Text) : Command
{
    public const int MaxLength = 32;

    public override string Apply(ColonySim sim)
    {
        var (link, why) = Machinery.Find(sim, Kind, Cell, Side, Player);
        if (link is not { } l) return $"Can't: {why}";
        string text = (Text ?? "").Trim();
        if (text.Length > MaxLength) text = text[..MaxLength];
        sim.Machinery.SetLabel(sim, l, text);
        return text.Length > 0 ? $"Named \"{text}\"" : "Its name taken off";
    }
}

/// <summary>Plans a pump stack <see cref="Levels"/> tall: its bottom body at <see cref="Cell"/> on the bank a level above the
/// water ahead (<see cref="Facing"/>), a body over it for each further level, the water poured out behind the top body.</summary>
public sealed record PlacePump(TilePos Cell, int Facing, int Levels) : Command
{
    public override string Apply(ColonySim sim)
    {
        var bps = sim.Constructions.PlacePump(Cell, Facing, Levels, Player);
        if (bps is null) return $"Can't place a pump: {sim.Constructions.CanPlacePump(Cell, Facing, Levels)}";
        int planks = bps.Sum(b => b.Cost.Count);
        return $"Planned a pump {(Levels == 1 ? "lifting one level" : $"stack lifting {Levels} levels")}: needs {planks} planks and builders";
    }
}
