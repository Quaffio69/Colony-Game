using System.Linq;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// The move tool (docs/design/people.md, Moving furniture): click a statue or a workshop station (or a piece lying loose,
/// half-way through a move), then where it is to stand; R turns it. A ghost shows where it will stand, red where it can't
/// (the same checks as building it there). A hauler takes it down, carries it whole and sets it up.
/// </summary>
public partial class DesignationTool
{
    /// <summary>The piece in hand (a cell of it), or null while the tool waits for one to be picked.</summary>
    public TilePos? MoveFrom { get; private set; }

    /// <summary>Takes up the move tool, with a piece already picked (Inspect's Move button) or none (the Build window).</summary>
    public void SelectMove(TilePos? from = null)
    {
        Mode = ToolMode.Move;
        EndSelection();
        PickMove(from);
    }

    /// <summary>Picks the piece to move: it faces as it stands now until R turns it.</summary>
    private void PickMove(TilePos? from)
    {
        MoveFrom = null;
        if (from is not { } cell) return;
        int facing;
        if (_sim.Statues.At(cell) is { } s) facing = s.Facing;
        else if (_sim.Rooms.PartAt(cell) is { Built: true } p && !PartInfo.IsCrate(p.Type)) facing = p.Rotated ? 1 : 0;
        else if (_sim.Relocations.All.FirstOrDefault(r => r.Loose && r.At == cell) is { } loose) facing = loose.Facing;
        else
        {
            ShowResult("Pick a statue or a workshop station to move");
            return;
        }
        MoveFrom = cell;
        _facing = facing & 3;
        _rotated = (facing & 1) != 0;
    }

    /// <summary>A click with the move tool: picks the piece, then orders it moved to the cell clicked (and waits for the next).</summary>
    private void MoveClick()
    {
        if (Hovered is not { } h) return;
        var cell = h.Offset(0, 0, 1);
        if (MoveFrom is not { } from)
        {
            PickMove(cell);
            return;
        }
        Issue(new MoveFurniture(from, cell, _facing));
        MoveFrom = null;
    }

    /// <summary>The ghost of the piece in hand where the mouse is: its footprint, green where it can stand, red where not.</summary>
    private void UpdateMoveGhost()
    {
        if (MoveFrom is not { } from || Hovered is not { } h)
        {
            _ghost.Visible = false;
            return;
        }
        var to = h.Offset(0, 0, 1);
        PlacementProblem = _sim.Relocations.Check(_sim, Player, from, to, _facing);
        var loose = _sim.Relocations.All.FirstOrDefault(r => r.Loose && r.At == from);
        (PartType Type, int Size)? station = _sim.Rooms.PartAt(from) is { } p ? (p.Type, p.Size) : loose?.Part is { } lp ? (lp.Type, lp.Size) : null;
        bool statue = _sim.Statues.At(from) != null || loose?.Statue != null;
        if (statue || station is null)
        {
            _ghost.Position = new Vector3(to.X + 0.5f, to.Z + 0.5f, to.Y + 0.5f);
            _ghost.Scale = Vector3.One;
            if (statue) ShowStatueFront(to, _facing);
        }
        else
        {
            var cells = Rooms.Footprint(station.Value.Type, to, _rotated, station.Value.Size);
            var last = cells[^1];
            var size = new Vector3(last.X - to.X + 1, 0.7f, last.Y - to.Y + 1);
            _ghost.Position = new Vector3(to.X + size.X / 2f, to.Z + size.Y / 2f, to.Y + size.Z / 2f);
            _ghost.Scale = size;
        }
        _ghost.MaterialOverride = PlacementProblem is null ? _ghostOk : _ghostBad;
        _ghost.Visible = true;
    }
}
