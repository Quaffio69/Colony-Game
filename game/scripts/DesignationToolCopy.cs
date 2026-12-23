using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Orders;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// The copy tool (<see cref="ToolMode.Copy"/>, Ctrl+C): lift what is built and planned (a selected workshop or home and
/// the building round it, or a box dragged over built things: <see cref="Copies.Capture(ColonySim, int, TilePos, TilePos)"/>)
/// and lay copies of it down. While a copy is in hand a ghost of it follows the mouse (floors, walls, roofs, rooms,
/// stations), green where it fits, red with every cell in the way marked; R turns it (Shift+R back), a click places it
/// (<see cref="PlaceCopy"/>: blueprints, rooms, stations and their orders) and the copy stays in hand for the next,
/// until RMB / Esc. Ctrl+C with nothing selected (and no room under the mouse) starts the box.
/// </summary>
public partial class DesignationTool
{
    /// <summary>The copy being placed (null while the copy tool waits for a box).</summary>
    public BuildCopy? CopyInHand { get; private set; }
    /// <summary>Quarter turns of the copy in hand (R).</summary>
    public int CopyTurns { get; private set; }
    /// <summary>The selected room, if any (set by the game: Ctrl+C copies it).</summary>
    public Func<Room?>? SelectedRoom { get; set; }

    private MultiMeshInstance3D? _copyGhost;
    private (TilePos Origin, int Turns, long World, int Sites, int Rooms, BuildCopy? Copy) _copyKey;
    private List<(TilePos Cell, string Why)> _copyConflicts = new();

    /// <summary>The copy tool, waiting for a box over what to copy.</summary>
    public void SelectCopy()
    {
        Mode = ToolMode.Copy;
        CopyInHand = null;
        EndSelection();
    }

    /// <summary>Takes a copy in hand to place (nothing to copy: says so and keeps what was in hand).</summary>
    public void HoldCopy(BuildCopy copy, string what)
    {
        if (copy.IsEmpty)
        {
            UI.GlyphStatus.Say($"Nothing built there to copy", 3);
            return;
        }
        Mode = ToolMode.Copy;
        CopyInHand = copy;
        CopyTurns = 0;
        _copyKey = default;
        EndSelection();
        UI.GlyphStatus.Say($"Copied {what}: {copy.Describe()}. Click to place, R to turn", 4);
    }

    /// <summary>Ctrl+C: the selected room (else the room under the mouse) and its building in hand, or the copy box.</summary>
    public void CopyKey()
    {
        var room = SelectedRoom?.Invoke() ?? (Mode == ToolMode.None ? RoomUnderCursor : null);
        if (room is not null && (room.Faction == Player || _sim.Factions.Count < 2) && !room.Type.IsSite)
            HoldCopy(Copies.Capture(_sim, Player, room), room.Name);
        else SelectCopy();
    }

    /// <summary>The copy box let go: what it holds goes in hand.</summary>
    private void CaptureBox(TilePos a, TilePos b) => HoldCopy(Copies.Capture(_sim, Player, a, b), "the box");

    /// <summary>Where the copy in hand goes with the mouse on a ground tile: centred on it, its lowest level above it.</summary>
    private TilePos CopyOrigin(TilePos ground)
    {
        var (w, d) = CopyInHand!.Turned(CopyTurns);
        return new TilePos(ground.X - (w - 1) / 2, ground.Y - (d - 1) / 2, ground.Z + 1);
    }

    private void PlaceCopyAt(TilePos ground) => Issue(new PlaceCopy(CopyInHand!, CopyOrigin(ground), CopyTurns));

    /// <summary>R (Shift+R back): turns the copy in hand.</summary>
    private void TurnCopy(bool back) => CopyTurns = (CopyTurns + (back ? 3 : 1)) & 3;

    /// <summary>The ghost of the copy in hand under the mouse, and the cells in its way (resurveyed as the world changes).</summary>
    private void UpdateCopyGhost()
    {
        bool show = Mode == ToolMode.Copy && CopyInHand is not null && _selection == Selection.None && Hovered is not null;
        if (!show)
        {
            if (_copyGhost != null) _copyGhost.Visible = false;
            return;
        }
        var copy = CopyInHand!;
        var origin = CopyOrigin(Hovered!.Value);
        var key = (origin, CopyTurns, _sim.World.Revision, _sim.Constructions.Version, _sim.Rooms.Version, copy);
        _cursor.Visible = false;
        if (key != _copyKey || _copyGhost == null)
        {
            _copyKey = key;
            var laid = Copies.Lay(copy, origin, CopyTurns);
            _copyConflicts = Copies.Survey(_sim, Player, laid);
            DrawCopy(laid, _copyConflicts);
        }
        PlacementProblem = _copyConflicts.Count == 0 ? null
            : _copyConflicts.Count == 1 ? $"{_copyConflicts[0].Why}" : $"{_copyConflicts[0].Why} ({_copyConflicts.Count} cells in the way)";
        _copyGhost!.Visible = true;
    }

    private void DrawCopy(Copies.Laid laid, List<(TilePos Cell, string Why)> conflicts)
    {
        if (_copyGhost == null)
        {
            _copyGhost = new MultiMeshInstance3D
            {
                Multimesh = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    UseColors = true,
                    Mesh = new BoxMesh
                    {
                        Size = Vector3.One,
                        Material = new StandardMaterial3D
                        {
                            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                            VertexColorUseAsAlbedo = true,
                            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                        },
                    },
                },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(_copyGhost);
        }
        bool ok = conflicts.Count == 0;
        var good = new Color(0.3f, 1f, 0.45f, 0.35f);
        var plate = ok ? good : new Color(1f, 0.55f, 0.3f, 0.3f);
        var wall = ok ? new Color(0.85f, 1f, 0.85f, 0.55f) : new Color(1f, 0.7f, 0.5f, 0.5f);
        var items = new List<(Transform3D T, Color C)>();
        void Box(Vector3 centre, Vector3 size, Color c, Basis? basis = null) =>
            items.Add((new Transform3D((basis ?? Basis.Identity).Scaled(size), centre), c));

        foreach (var (c, kind, mat) in laid.Cells)
        {
            var at = new Vector3(c.X + 0.5f, c.Z, c.Y + 0.5f);
            switch (kind)
            {
                case CopyTile.Floor: Box(at + new Vector3(0, 0.04f, 0), new Vector3(0.96f, 0.06f, 0.96f), plate); break;
                case CopyTile.Deck: Box(at + new Vector3(0, 0.05f, 0), new Vector3(1f, 0.1f, 1f), plate); break;
                case CopyTile.Roof: Box(at + new Vector3(0, 0.97f, 0), new Vector3(1f, 0.06f, 1f), plate with { A = plate.A * 0.6f }); break;
                case CopyTile.Stair: Box(at + new Vector3(0, 0.45f, 0), new Vector3(0.7f, 0.9f, 0.7f), wall); break;
            }
        }
        foreach (var (c, side, piece, mat) in laid.Edges)
        {
            var t = EdgeView.EdgeTransform(c, side);
            var tint = piece switch
            {
                StructureKind.Door => new Color(0.85f, 0.55f, 0.25f, 0.7f),
                StructureKind.Window => new Color(0.6f, 0.9f, 1f, 0.7f),
                _ => wall,
            };
            items.Add((new Transform3D(t.Basis.Scaled(new Vector3(1f, 0.9f, 0.12f)), t.Origin + new Vector3(0, 0.45f, 0)), tint));
        }
        foreach (var r in laid.Rooms)
        {
            var tint = Catalog.Workshops.Concat(Catalog.Civic).FirstOrDefault(w => w.Id == r.RoomTypeId) is { } type ? RoomView.RoomColor(type) with { A = 0.3f } : plate;
            foreach (var c in r.Cells) Box(new Vector3(c.X + 0.5f, c.Z + 0.08f, c.Y + 0.5f), new Vector3(0.9f, 0.04f, 0.9f), tint);
            foreach (var (p, o, rotated) in r.Parts)
            {
                if (Catalog.Parts.FirstOrDefault(x => x.Id == p.PartId) is not { } partType) continue;
                var (pw, pd) = PartInfo.Footprint(partType, PartInfo.ClampSize(partType, p.Size));
                if (rotated) (pw, pd) = (pd, pw);
                Box(new Vector3(o.X + pw / 2f, o.Z + 0.35f, o.Y + pd / 2f), new Vector3(pw - 0.12f, 0.7f, pd - 0.12f),
                    PartInfo.Role(partType) == PartRole.Machine ? new Color(1f, 0.75f, 0.35f, 0.55f) : new Color(0.9f, 0.85f, 0.7f, 0.45f));
            }
        }
        var bad = new Color(1f, 0.2f, 0.15f, 0.6f);
        foreach (var (c, _) in conflicts.Take(4000)) Box(new Vector3(c.X + 0.5f, c.Z + 0.5f, c.Y + 0.5f), Vector3.One * 1.02f, bad);

        var mm = _copyGhost.Multimesh;
        int n = Math.Min(items.Count, 60_000);
        mm.InstanceCount = n;
        for (int i = 0; i < n; i++)
        {
            mm.SetInstanceTransform(i, items[i].T);
            mm.SetInstanceColor(i, items[i].C);
        }
    }
}
