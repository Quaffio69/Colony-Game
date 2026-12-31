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
        if (sim.Waterworks.At(Cell) is not Fluids.Pump p) return "No pump there";
        if (p.Faction != Player && sim.Factions.Count > 1) return "That pump is another colony's";
        sim.Waterworks.SetOn(Cell, On);
        return On ? "The pump runs" : "The pump is stopped: it draws no power";
    }
}

/// <summary>Links a machine (of <see cref="Kind"/>, at <see cref="Cell"/>; a plain door by its <see cref="Side"/>) to the console in
/// <see cref="Console"/>, which works it from then on.</summary>
public sealed record LinkMachine(TilePos Console, LinkKind Kind, TilePos Cell, int Side) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Machinery.ConsoleAt(Console) is not { } c) return "No console there";
        if (c.Faction != Player && sim.Factions.Count > 1) return "That console is another colony's";
        var (link, why) = Machinery.Find(sim, Kind, Cell, Side, Player);
        if (link is not { } l) return $"Can't link it: {why}";
        string no = sim.Machinery.Link(c, l);
        return no.Length > 0 ? $"Can't link it: {no}" : $"Linked to the console: {Machinery.Noun(l.Kind)}";
    }
}

/// <summary>Unlinks the console's <see cref="Index"/>th machine.</summary>
public sealed record UnlinkMachine(TilePos Console, int Index) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Machinery.ConsoleAt(Console) is not { } c) return "No console there";
        if (c.Faction != Player && sim.Factions.Count > 1) return "That console is another colony's";
        if ((uint)Index >= (uint)c.Links.Count) return "No such link";
        sim.Machinery.Unlink(c, Index);
        return "Unlinked";
    }
}

/// <summary>Asks the console to throw a switch on its <see cref="Index"/>th machine (<see cref="Action"/> 1: shut, bar, raise,
/// start, let out; 0: open, unbar, lower, stop): done once someone comes and works the console.</summary>
public sealed record WorkConsole(TilePos Console, int Index, int Action) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Machinery.ConsoleAt(Console) is not { } c) return "No console there";
        if (c.Faction != Player && sim.Factions.Count > 1) return "That console is another colony's";
        if ((uint)Index >= (uint)c.Links.Count) return "No such link";
        if (!Machinery.Stands(sim, c.Links[Index])) return "That machine is gone";
        sim.Machinery.Ask(c, Index, Action == 0 ? 0 : 1);
        return "Asked of the console: someone on construction work will come and throw the switch";
    }
}
