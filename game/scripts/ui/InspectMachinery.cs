using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core;
using Colony.Core.Commands;
using Colony.Core.Orders;
using Colony.Core.World;
using Godot;

namespace ColonyGame.UI;

/// <summary>The tile panel's machinery (docs/design/world.md, Consoles): a plain door's bar, a pump's switch, a console's links
/// and switches, a net trap's stage and catch.</summary>
public partial class InspectorWindow
{
    private void MachineryPanel(TilePos tile)
    {
        var sim = _ui.Sim;
        bool Mine(int f) => f == _ui.Me || sim.Factions.Count <= 1;
        if (sim.Machinery.ConsoleAt(tile) is { } console && Mine(console.Faction)) ConsolePanel(console);
        else if (sim.Machinery.TrapAt(tile) is { } trap && Mine(trap.Faction)) TrapPanel(trap);
        else if (sim.Waterworks.HeadOf(tile) is { } pump && Mine(pump.Faction))
        {
            var row = new HBoxContainer();
            row.AddChild(G.Text($"{(pump.Stack && pump.Bodies > 1 ? $"Pump stack, lifting {pump.Bodies} levels" : "Pump")} · {(pump.Off ? "stopped: it draws no power" : pump.Pumped > 0 ? "running" : "idle: no water at its intake, or no power")}  ", "Dim"));
            var cell = pump.Cell;
            bool on = pump.Off;
            row.AddChild(G.Button(on ? " Start " : " Stop ", () => _ui.Tool.Issue(new SetPump(cell, on)),
                on ? "Start it lifting water again" : "Stop it: it lifts no water and draws no power", "Primary"));
            Into.AddChild(row);
            LabelRow(LinkKind.Pump, cell, -1, "pump");
        }
        else if (sim.Gates.Near(tile) is null && Gates.PlainDoor(sim.World, tile) is { } door)
        {
            var row = new HBoxContainer();
            bool barred = sim.Gates.Barred(door.Cell, door.Side);
            row.AddChild(G.Text($"Door · {(barred ? "barred: nobody opens it, your people neither" : "unbarred")}  ", "Dim"));
            row.AddChild(G.Button(barred ? " Unbar " : " Bar ", () => _ui.Tool.Issue(new BarDoor(door.Cell, door.Side, !barred)),
                barred ? "Take the bar off: everyone may pass" : "Bar it: nobody opens it until it is unbarred; raiders shut out batter it down", "Primary"));
            Into.AddChild(row);
        }
    }

    private void ConsolePanel(ControlConsole c)
    {
        var sim = _ui.Sim;
        var machines = WithinCached(c);
        Section($"Console · works {machines.Count} machine{(machines.Count == 1 ? "" : "s")} in reach");
        // Its operator: a folk posted by hand throws what is asked at once and shuts up against foes; lost, it wants another.
        var op = c.Operator >= 0 ? Machinery.ColonistOf(sim, c.Operator) : null;
        var opRow = new HBoxContainer();
        var cell = c.Cell;
        if (op is null)
        {
            opRow.AddChild(G.Text("No operator  ", "Dim"));
            opRow.AddChild(G.Button(" Post an operator ", () => _ui.Tool.Issue(new SetOperator(cell, true)),
                "A folk of the nearest hall comes to mind it: it throws what you ask at once, shuts the gates and raises the drawbridges when foes or beasts of prey come near (and opens them once all is quiet), and now and then pulls the wrong lever. One who dies is replaced only by posting another.", "Primary"));
        }
        else
        {
            opRow.AddChild(G.Text($"Operator · {op.Name}, {(op.AtPost(c) ? (c.HeldShut > 0 ? $"holding {c.HeldShut} shut against foes" : "at the levers") : "on the way")}  ", "Dim"));
            opRow.AddChild(G.Button(" Send home ", () => _ui.Tool.Issue(new SetOperator(cell, false)), "It goes back to its hall: switches wait for someone on construction work again"));
        }
        Into.AddChild(opRow);
        Into.AddChild(G.Para(op is not null && c.Pending.Count == 0 ? "Whatever you ask of it, the operator throws as soon as it stands at the levers."
            : c.Pending.Count == 0 ? $"It works every gate (a door built with the door tool bigger than one cell), drawbridge, pump and net trap of the colony within {Balance.ConsoleReach} cells ({Balance.ConsoleReachUp} levels up or down); plain doors are barred by hand. A switch is thrown when someone on construction work comes and works it. Name machines from their own Inspect to tell them apart here; Show finds one."
            : op is not null ? $"{c.Pending.Count} asked: {op.Name} throws {(c.Pending.Count > 1 ? "them" : "it")} at the levers."
            : c.Worker >= 0 ? $"{sim.Colonists.FirstOrDefault(x => x.Id == c.Worker)?.Name ?? "Someone"} is coming to work it ({c.Pending.Count} asked)."
            : $"{c.Pending.Count} switch{(c.Pending.Count > 1 ? "es" : "")} asked: waiting for someone on construction work.", c.Pending.Count > 0 ? "Warn" : "Faint"));
        if (machines.Count == 0)
        {
            Into.AddChild(G.Para("No machinery within reach yet: build gates (doors of the door tool bigger than one cell), drawbridges, pumps or net traps nearby and they show here.", "Faint"));
            return;
        }
        var at = c.Cell;
        int shown = 0;
        foreach (var l in machines)
        {
            if (!Machinery.Stands(sim, l)) continue;
            if (++shown > 16) break;
            var row = new HBoxContainer();
            int state = Machinery.StateOf(sim, l);
            bool isAsked = c.Pending.Any(o => o.Link == l);
            var asked = c.Pending.FirstOrDefault(o => o.Link == l);
            string label = sim.Machinery.LabelOf(l) is { } named ? $"“{named}” · {Name(l).ToLowerInvariant()}" : Name(l);
            string what = $"{label} at {l.Cell.X}, {l.Cell.Y}, level {WorldInfo.Level(sim, l.Cell.Z)} · {StateWord(l.Kind, state)}" + (isAsked ? $" (to {ActionWord(l.Kind, asked.Action)})" : "");
            row.AddChild(G.Text(what + "  ", "Dim"));
            var shownLink = l;
            row.AddChild(G.Button(" Show ", () => ShowMachine(shownLink), "Take the camera to it and light it up for a moment", "Ghost"));
            if (!(l.Kind == LinkKind.Trap && state == 0))
            {
                int action = l.Kind == LinkKind.Trap ? 1 : 1 - state;
                var k = l;
                row.AddChild(G.Button($" {Cap(ActionWord(l.Kind, action))} ", () => _ui.Tool.Issue(new WorkConsole(at, k.Kind, k.Cell, k.Side, action)), op is not null ? "Ask it of the console: its operator throws it" : "Ask it of the console: done when someone works it", "Primary"));
            }
            Into.AddChild(row);
        }
        if (shown > 16) Into.AddChild(G.Para($"… and more further off ({machines.Count} in all).", "Faint"));
    }

    // What a console reaches (its gates, drawbridges, pumps and traps): kept a while, as the panel is rebuilt every tick.
    private TilePos _withinFor = new(-1, -1, -1);
    private long _withinAt = long.MinValue;
    private List<MachineLink> _within = new();

    private List<MachineLink> WithinCached(ControlConsole c)
    {
        var sim = _ui.Sim;
        if (_withinFor == c.Cell && sim.Tick - _withinAt < 60 && sim.Tick >= _withinAt) return _within;
        _withinFor = c.Cell;
        _withinAt = sim.Tick;
        _within = Machinery.Within(sim, c, doors: false);
        return _within;
    }

    private void TrapPanel(Trap t)
    {
        var sim = _ui.Sim;
        Section("Net trap");
        string stage = t.Stage switch
        {
            TrapStage.Gears => "its gears going up",
            TrapStage.Rope => "waiting for its rope net",
            TrapStage.Bait => t.Caught >= 0 ? "holding its catch" : "waiting for meat for bait",
            _ => t.Caught >= 0 ? "holding its catch" : $"set and baited: it draws animals within {Balance.TrapLure} cells",
        };
        Into.AddChild(new GlyphKV("#", GlyphTheme.Tok(t.Armed ? "good" : "dim"), "State", stage, "dim"));
        LabelRow(LinkKind.Trap, t.Cell, -1, "trap");
        if (sim.Wildlife.ById(t.Caught) is { } a)
        {
            Into.AddChild(new GlyphKV(WorldInfo.AnimalGlyph(a.Kind), WorldInfo.KindColor(a.Kind), "Caught", $"{a.Kind.Name} (for {Math.Max(0, (sim.Tick - t.CaughtAt) / Balance.Day)} days)", "hi"));
            if (sim.Machinery.ConsoleFor(sim, t.Cell, _ui.Me) is { } console)
            {
                var row = new HBoxContainer();
                bool asked = console.Pending.Any(o => o.Link.Kind == LinkKind.Trap && o.Link.Id == t.Id);
                row.AddChild(G.Text(asked ? "Asked of the console: someone on construction work will let it out  " : $"Worked from the console at {console.Cell.X}, {console.Cell.Y}  ", "Dim"));
                var (cc, tc) = (console.Cell, t.Cell);
                if (!asked) row.AddChild(G.Button(" Let out ", () => _ui.Tool.Issue(new WorkConsole(cc, LinkKind.Trap, tc, -1, 1)),
                    "Ask the console to let it out: kept by the colony, it stays where it is let out (wall a pen round the trap for a zoo)", "Primary"));
                Into.AddChild(row);
            }
            else Into.AddChild(G.Para($"Build a console within {Balance.ConsoleReach} cells to let it out: kept by the colony, it stays where it is let out.", "Faint"));
        }
    }

    /// <summary>Takes the camera to a machine (the view level brought to it if it is out of sight) and lights it up a moment.</summary>
    private void ShowMachine(MachineLink l)
    {
        var sim = _ui.Sim;
        var cells = MachineCells(sim, l).ToList();
        if (cells.Count == 0) return;
        var p = cells[0];
        _ui.Main.FocusOn(p);
        var view = _ui.Main.View;
        if (p.Z > view.ViewLevel + 1 || p.Z < view.ViewLevel - 1) view.ViewLevel = p.Z;
        _ui.Main.Selection.Flash(cells);
    }

    private static IEnumerable<TilePos> MachineCells(ColonySim sim, MachineLink l)
    {
        switch (l.Kind)
        {
            case LinkKind.Gate:
                if (sim.Gates.All.FirstOrDefault(g => g.Id == l.Id) is { } gate) return gate.EdgeCells();
                break;
            case LinkKind.Drawbridge:
                if (sim.Drawbridges.All.FirstOrDefault(b => b.Id == l.Id) is { } bridge) return bridge.Span().Append(bridge.Hinge);
                break;
        }
        return new[] { l.Cell };
    }

    /// <summary>A field to name a machine (<see cref="LabelMachine"/>), so it is told apart on consoles.</summary>
    private void LabelRow(LinkKind kind, TilePos cell, int side, string noun)
    {
        var sim = _ui.Sim;
        var (link, _) = Machinery.Find(sim, kind, cell, side, _ui.Me);
        if (link is not { } l) return;
        var row = new HBoxContainer();
        var name = new LineEdit { Text = sim.Machinery.LabelOf(l) ?? "", PlaceholderText = $"Name this {noun} (to tell it apart on consoles)", MaxLength = LabelMachine.MaxLength, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CaretBlink = true };
        void Rename() { _ui.Tool.Issue(new LabelMachine(kind, cell, side, name.Text)); name.ReleaseFocus(); }
        name.TextSubmitted += _ => Rename();
        row.AddChild(name);
        row.AddChild(G.Button(" Name ", Rename, "Give it a name of your own, shown on consoles and here (empty: no name)", "Ghost"));
        Into.AddChild(row);
    }

    private static string Name(MachineLink l) => l.Kind switch
    {
        LinkKind.Gate => "Gate", LinkKind.Door => "Door", LinkKind.Drawbridge => "Drawbridge", LinkKind.Pump => "Pump", _ => "Net trap",
    };

    private static string StateWord(LinkKind k, int state) => k switch
    {
        LinkKind.Gate => state == 1 ? "shut" : "open",
        LinkKind.Door => state == 1 ? "barred" : "unbarred",
        LinkKind.Drawbridge => state == 1 ? "up" : "down",
        LinkKind.Pump => state == 1 ? "running" : "stopped",
        _ => state == 1 ? "holding an animal" : "empty",
    };

    private static string ActionWord(LinkKind k, int action) => k switch
    {
        LinkKind.Gate => action == 1 ? "shut" : "open",
        LinkKind.Door => action == 1 ? "bar" : "unbar",
        LinkKind.Drawbridge => action == 1 ? "raise" : "lower",
        LinkKind.Pump => action == 1 ? "start" : "stop",
        _ => "let out",
    };

}
