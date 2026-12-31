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
    // Plain doors in a console's reach, found by scanning its edges: kept a while (the panel is rebuilt every tick).
    private TilePos _doorsFor = new(-1, -1, -1);
    private long _doorsAt = long.MinValue;
    private readonly List<(TilePos Cell, int Side)> _doorsNear = new();

    private void MachineryPanel(TilePos tile)
    {
        var sim = _ui.Sim;
        bool Mine(int f) => f == _ui.Me || sim.Factions.Count <= 1;
        if (sim.Machinery.ConsoleAt(tile) is { } console && Mine(console.Faction)) ConsolePanel(console);
        else if (sim.Machinery.TrapAt(tile) is { } trap && Mine(trap.Faction)) TrapPanel(trap);
        else if (sim.Waterworks.At(tile) is Colony.Core.Fluids.Pump pump && Mine(pump.Faction))
        {
            var row = new HBoxContainer();
            row.AddChild(G.Text($"Pump · {(pump.Off ? "stopped: it draws no power" : "running")}  ", "Dim"));
            var cell = pump.Cell;
            bool on = pump.Off;
            row.AddChild(G.Button(on ? " Start " : " Stop ", () => _ui.Tool.Issue(new SetPump(cell, on)),
                on ? "Start it lifting water again" : "Stop it: it lifts no water and draws no power", "Primary"));
            Into.AddChild(row);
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
        Section($"Console · {c.Links.Count} of {Balance.ConsoleLinks}");
        Into.AddChild(G.Para(c.Pending.Count == 0 ? "Its switches are thrown when someone on construction work comes and works it."
            : c.Worker >= 0 ? $"{sim.Colonists.FirstOrDefault(x => x.Id == c.Worker)?.Name ?? "Someone"} is coming to work it ({c.Pending.Count} asked)."
            : $"{c.Pending.Count} switch{(c.Pending.Count > 1 ? "es" : "")} asked: waiting for someone on construction work.", c.Pending.Count > 0 ? "Warn" : "Faint"));
        var at = c.Cell;
        for (int i = 0; i < c.Links.Count; i++)
        {
            var l = c.Links[i];
            int index = i;
            var row = new HBoxContainer();
            bool stands = Machinery.Stands(sim, l);
            int state = stands ? Machinery.StateOf(sim, l) : 0;
            var asked = c.Pending.FirstOrDefault(o => o.Link == l);
            bool isAsked = c.Pending.Any(o => o.Link == l);
            string what = $"{Name(l)} at {l.Cell.X}, {l.Cell.Y} · {(stands ? StateWord(l.Kind, state) : "gone")}" + (isAsked ? $" (to {ActionWord(l.Kind, asked.Action)})" : "");
            row.AddChild(G.Text(what + "  ", stands ? "Dim" : "Faint"));
            if (stands && !(l.Kind == LinkKind.Trap && state == 0))
            {
                int action = l.Kind == LinkKind.Trap ? 1 : 1 - state;
                row.AddChild(G.Button($" {Cap(ActionWord(l.Kind, action))} ", () => _ui.Tool.Issue(new WorkConsole(at, index, action)), "Ask it of the console: done when someone works it", "Primary"));
            }
            row.AddChild(G.Button(" Unlink ", () => _ui.Tool.Issue(new UnlinkMachine(at, index)), "Unlink it from this console"));
            Into.AddChild(row);
        }
        if (c.Links.Count >= Balance.ConsoleLinks) return;

        // What it could be linked to: machinery of the colony within reach, nearest first.
        var near = new List<(LinkKind Kind, TilePos Cell, int Side, string Name)>();
        bool Mine(int f) => f == _ui.Me || sim.Factions.Count <= 1;
        bool Linked(LinkKind k, TilePos cell, int side) => Machinery.Find(sim, k, cell, side, c.Faction).Link is { } m && c.Links.Contains(m);
        foreach (var g in sim.Gates.All) if (Mine(g.Faction) && Machinery.InReach(c, g.EdgeCell(0, 0))) near.Add((LinkKind.Gate, g.EdgeCell(0, 0), -1, Gates.Noun(g)));
        foreach (var b in sim.Drawbridges.All) if (Mine(b.Faction) && Machinery.InReach(c, b.Hinge)) near.Add((LinkKind.Drawbridge, b.Hinge, -1, "drawbridge"));
        foreach (var p in sim.Waterworks.Pumps) if (Mine(p.Faction) && Machinery.InReach(c, p.Cell)) near.Add((LinkKind.Pump, p.Cell, -1, "pump"));
        foreach (var t in sim.Machinery.Traps) if (Mine(t.Faction) && Machinery.InReach(c, t.Cell)) near.Add((LinkKind.Trap, t.Cell, -1, "net trap"));
        foreach (var d in DoorsNear(c)) near.Add((LinkKind.Door, d.Cell, d.Side, "door"));
        near.RemoveAll(n => Linked(n.Kind, n.Cell, n.Side));
        if (near.Count == 0)
        {
            Into.AddChild(G.Para($"No machinery within reach to link ({Balance.ConsoleReach} cells across, {Balance.ConsoleReachUp} levels up or down): doors, gates, drawbridges, pumps, net traps.", "Faint"));
            return;
        }
        Section("Link");
        foreach (var n in near.OrderBy(n => Math.Max(Math.Abs(n.Cell.X - at.X), Math.Abs(n.Cell.Y - at.Y)) + Math.Abs(n.Cell.Z - at.Z)).Take(12))
        {
            var row = new HBoxContainer();
            row.AddChild(G.Text($"{Cap(n.Name)} at {n.Cell.X}, {n.Cell.Y}, level {WorldInfo.Level(sim, n.Cell.Z)}  ", "Dim"));
            var k = n;
            row.AddChild(G.Button(" Link ", () => _ui.Tool.Issue(new LinkMachine(at, k.Kind, k.Cell, k.Side)), "Work it from this console"));
            Into.AddChild(row);
        }
    }

    /// <summary>Plain doors on edges within a console's reach (the nearest few levels; rescanned now and then).</summary>
    private List<(TilePos Cell, int Side)> DoorsNear(ControlConsole c)
    {
        var sim = _ui.Sim;
        if (_doorsFor == c.Cell && sim.Tick - _doorsAt < 60) return _doorsNear;
        _doorsFor = c.Cell;
        _doorsAt = sim.Tick;
        _doorsNear.Clear();
        int r = Balance.ConsoleReach, up = Math.Min(Balance.ConsoleReachUp, 4);
        var w = sim.World;
        for (int z = c.Cell.Z - up; z <= c.Cell.Z + up; z++)
        for (int y = c.Cell.Y - r; y <= c.Cell.Y + r; y++)
        for (int x = c.Cell.X - r; x <= c.Cell.X + r; x++)
        {
            var p = new TilePos(x, y, z);
            if (!w.InBounds(p)) continue;
            foreach (int side in new[] { EdgeInfo.East, EdgeInfo.North })
            {
                byte e = w.Edge(p, side);
                if (EdgeInfo.Kind(e) == EdgeKind.Door && !EdgeInfo.IsGateDoor(e)) _doorsNear.Add((p, side));
            }
            if (_doorsNear.Count >= 48) return _doorsNear;
        }
        return _doorsNear;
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
        if (sim.Wildlife.ById(t.Caught) is { } a)
        {
            Into.AddChild(new GlyphKV(WorldInfo.AnimalGlyph(a.Kind), WorldInfo.KindColor(a.Kind), "Caught", $"{a.Kind.Name} (for {Math.Max(0, (sim.Tick - t.CaughtAt) / Balance.Day)} days)", "hi"));
            bool linked = sim.Machinery.Consoles.Any(c => c.Links.Any(l => l.Kind == LinkKind.Trap && l.Id == t.Id));
            Into.AddChild(G.Para(linked ? "Let it out from the console it is linked to: kept by the colony, it stays where it is let out (wall a pen round the trap for a zoo)."
                : "Link this trap to a console to let the animal out: kept by the colony, it stays where it is let out.", "Faint"));
        }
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
