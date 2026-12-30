using System.Linq;
using Colony.Core;
using Colony.Core.Industry;
using Colony.Core.Orders;
using Colony.Core.World;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Moving furniture in Inspect (docs/design/people.md, Moving furniture): a Move button on a statue and in a workshop (the
/// move tool, the piece in hand), what a move under way is doing with a button to call it off, and a piece lying loose
/// half-way through a move.
/// </summary>
public partial class InspectorWindow
{
    private bool MayMove(int faction) => faction == _ui.Me || _ui.Sim.Factions.Count <= 1;

    /// <summary>A statue's (or station's) move: where it is going and who has it, or a Move button.</summary>
    private void MoveRow(TilePos cell, TilePos from)
    {
        var sim = _ui.Sim;
        var r = sim.Relocations.StandingAt(from);
        var row = new HBoxContainer();
        row.AddChild(G.Text("Place", "Dim", cols: 12));
        if (r?.To is { } to)
        {
            string who = r.Worker >= 0 && sim.Colonists.FirstOrDefault(c => c.Id == r.Worker) is { } w ? $", {w.Name} on it" : ", waiting for a hauler";
            row.AddChild(G.Text($"to be moved to {to.X}, {to.Y}{who}", "Warn", expand: true));
            row.AddChild(G.Button(" Call off ", () => _ui.Tool.Issue(new Colony.Core.Commands.CancelMove(from)), "It stays where it stands"));
        }
        else
        {
            row.AddChild(G.Text("", expand: true));
            row.AddChild(G.Button(" ↔ Move ", () => _ui.Tool.SelectMove(cell),
                "Pick where it goes: a hauler takes it down, carries it whole and sets it up there (half the work of building it, none of its stuff). R turns it"));
        }
        Content.AddChild(row);
    }

    /// <summary>A workshop's stations: being moved (each with its call-off), and the move tool for picking one.</summary>
    private void RoomMoveRows(Room room)
    {
        var sim = _ui.Sim;
        if (!MayMove(room.Faction)) return;
        var moving = sim.Relocations.All.Where(r => r.Kind == MoveKind.Part && (Relocations.StandingPart(sim, r)?.Room == room
                                                     || r.To is { } t && sim.Rooms.RoomAt(t) == room)).ToList();
        bool stations = room.Parts.Any(p => p.Built && !PartInfo.IsCrate(p.Type));
        if (!stations && moving.Count == 0) return;
        Section("Moving stations");
        foreach (var r in moving)
        {
            var row = new HBoxContainer();
            string where = r.To is { } to ? $"to {to.X}, {to.Y}" : "nowhere";
            string state = r.Carried ? "carried " : r.Loose ? "lying loose, " : "";
            row.AddChild(G.Text($"{sim.Relocations.Name(sim, r)}: {state}{where}", r.To is null ? "Faint" : "Warn", expand: true));
            var at = r.Where;
            row.AddChild(G.Button(" Call off ", () => _ui.Tool.Issue(new Colony.Core.Commands.CancelMove(at)), r.Loose ? "It is left lying where it was put down" : "It stays where it stands"));
            Content.AddChild(row);
        }
        if (stations)
        {
            var pick = new HBoxContainer();
            pick.AddChild(G.Text("Click a station with the move tool, then where it goes", "Faint", expand: true));
            pick.AddChild(G.Button(" ↔ Move a station ", () => _ui.Tool.SelectMove(), "The move tool: a hauler takes the station down, carries it and sets it up with its orders"));
            Content.AddChild(pick);
        }
    }

    /// <summary>A statue or station lying loose, half-way through a move (put down, or its move called off).</summary>
    private void LoosePanel(Relocation r)
    {
        var sim = _ui.Sim;
        string name = sim.Relocations.Name(sim, r);
        Title("↔", GlyphTheme.Tok("furn"), char.ToUpperInvariant(name[0]) + name[1..], r.Kind == MoveKind.Statue ? "a statue, taken down" : "a station, taken down",
            "Taken down to be moved. A hauler carries it to where it goes and sets it up; with nowhere to go it lies here (demolish it to break it up).");
        if (r.Statue is { } s) Content.AddChild(new StatuePortrait(s.Design, s.Design.Size == Colony.Core.Lore.StatueSize.Grand ? 22 : 16));
        KV("Bound for", r.To is { } to ? $"{to.X}, {to.Y} (level {to.Z})" : "nowhere: move it again", r.To is null ? "warn" : "dim");
        if (!MayMove(r.Faction)) return;
        var row = new HBoxContainer();
        row.AddChild(G.Text("", expand: true));
        var at = r.At;
        if (r.To is not null) row.AddChild(G.Button(" Call off ", () => _ui.Tool.Issue(new Colony.Core.Commands.CancelMove(at)), "It is left lying here"));
        row.AddChild(G.Button(" ↔ Move ", () => _ui.Tool.SelectMove(at), "Pick where it goes (R turns it)"));
        Content.AddChild(row);
    }
}
