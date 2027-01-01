using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Orders;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>What the player clicked in the world (with no tool in hand): shown in the Inspect window and highlighted.</summary>
public abstract record Pick;
public sealed record PickColonist(Colonist Colonist) : Pick;
public sealed record PickRoom(Room Room) : Pick;
/// <summary>A stockpile zone (or farm field): every zoned cell joined to this one.</summary>
public sealed record PickZone(TilePos Cell, bool Farm) : Pick;
public sealed record PickPile(TilePos Cell) : Pick;
public sealed record PickSite(Blueprint Blueprint) : Pick;
public sealed record PickTile(TilePos Tile) : Pick;
/// <summary>A machine: a console, net trap, pump, door or gate, drawbridge (by the tile its panel reads: <see cref="SelectionView.MachineTile"/>).</summary>
public sealed record PickMachine(TilePos Tile) : Pick;
/// <summary>A carved statue (docs/design/culture.md, Statues).</summary>
public sealed record PickStatue(Colony.Core.Lore.Statue Statue) : Pick;
/// <summary>A statue or station lying loose, half-way through a move.</summary>
public sealed record PickLoose(Colony.Core.Orders.Relocation Move) : Pick;
/// <summary>A conveyor belt (by the tile clicked).</summary>
public sealed record PickBelt(Colony.Core.Transport.Belt Belt, TilePos Cell) : Pick;
/// <summary>A land animal (docs/design/wildlife.md).</summary>
public sealed record PickAnimal(Colony.Core.Nature.Animal Animal) : Pick;
/// <summary>A roaming group drawn as a few figures far from anyone (not yet animals the sim knows one by one).</summary>
public sealed record PickRoamer(Colony.Core.Nature.Roamer Roamer) : Pick;

/// <summary>
/// The selection: a click with no tool picks the most interesting thing under the cursor (a colonist, a nest, a
/// workshop or home, a stockpile or farm field, a blueprint, a pile, else the tile) and the Inspect window shows it.
/// Highlighted in the world: accent plates over a room or zone, a ring under a colonist, a box round anything else.
/// Esc or a right click (once no tool is in hand) clears it. <see cref="Follow"/> keeps the camera on a colonist.
/// </summary>
public partial class SelectionView : Node3D
{
    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private CameraRig _rig = null!;
    private DesignationTool _tool = null!;
    private MultiMeshInstance3D _hoverPlates = null!;
    private Pick? _hoverDrawn;
    private readonly HashSet<TilePos> _hoverCells = new();
    private int _hoverVersion = -1;
    private MultiMeshInstance3D _plates = null!;
    private MeshInstance3D _ring = null!, _box = null!;
    private Pick? _drawn;
    private int _drawnVersion = -1, _drawnLevel = int.MinValue;
    private readonly List<TilePos> _zone = new();
    private const int MaxZone = 20_000;

    public Pick? Current { get; private set; }
    /// <summary>The room under the pointer (no tool in hand), or null: its roof lifts so you can see inside (CoverView).</summary>
    public Colony.Core.Industry.Room? HoveredRoom => _hoverDrawn is PickRoom r ? r.Room : null;
    /// <summary>The camera follows the selected colonist (WASD or a right-drag stops it).</summary>
    public bool Follow { get; set; }
    /// <summary>Bumps when the selection changes (the Inspect window redraws).</summary>
    public int Serial { get; private set; }

    public void Initialize(ColonySim sim, WorldView world, CameraRig rig, DesignationTool tool)
    {
        _sim = sim;
        _world = world;
        _rig = rig;
        _tool = tool;
        _hoverPlates = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = new PlaneMesh { Size = new Vector2(1f, 1f), Material = Overlay.Material(new Color(1f, 1f, 1f, 0.12f)) },
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        AddChild(_hoverPlates);
        var accent = new Color(1f, 0.82f, 0.35f);
        _plates = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = new PlaneMesh { Size = new Vector2(1f, 1f), Material = Overlay.Material(accent with { A = 0.28f }) },
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        AddChild(_plates);
        _ring = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.36f, OuterRadius = 0.46f, Rings = 24, RingSegments = 6 },
            MaterialOverride = Overlay.Material(accent with { A = 0.85f }),
            Scale = new Vector3(1, 0.3f, 1),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        AddChild(_ring);
        _box = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = Vector3.One * 1.08f },
            MaterialOverride = Overlay.Material(accent with { A = 0.22f }),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        AddChild(_box);
        _flash = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = Vector3.One },
            MaterialOverride = Overlay.Material(new Color(0.55f, 0.95f, 1f, 0.3f)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        AddChild(_flash);
    }

    private MeshInstance3D _flash = null!;
    private double _flashLeft;

    /// <summary>Lights a box round some cells for a few seconds, pulsing (a console's Show: which machine is which), without
    /// changing the selection.</summary>
    public void Flash(IEnumerable<TilePos> cells)
    {
        int x0 = int.MaxValue, y0 = int.MaxValue, z0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue, z1 = int.MinValue;
        foreach (var c in cells)
        {
            x0 = Math.Min(x0, c.X); y0 = Math.Min(y0, c.Y); z0 = Math.Min(z0, c.Z);
            x1 = Math.Max(x1, c.X); y1 = Math.Max(y1, c.Y); z1 = Math.Max(z1, c.Z);
        }
        if (x0 > x1) return;
        _flash.Position = new Vector3((x0 + x1 + 1) * 0.5f, (z0 + z1 + 1) * 0.5f, (y0 + y1 + 1) * 0.5f);
        _flash.Scale = new Vector3(x1 - x0 + 1.12f, z1 - z0 + 1.12f, y1 - y0 + 1.12f);
        _flashLeft = 4.0;
    }

    /// <summary>
    /// Selects what is at (or standing on) the clicked tile, if it is something of interest (a colonist or machine, a nest,
    /// a room, a zone, a blueprint); a bare tile or a pile of goods clears the selection instead (the hover card names those).
    /// </summary>
    public void PickAt(TilePos? tile, int player)
    {
        // (an animal against the sky, a bird aloft over a void: what is drawn under the mouse, with no tile behind it)
        var pick = tile is { } t ? Find(t, player) : _tool.HoveredAnimal is { } ha ? new PickAnimal(ha) : _tool.HoveredRoamer is { } hr ? new PickRoamer(hr) : null;
        Set(Selectable(pick) ? pick : null);
    }

    /// <summary>Whether a click selects this (and opens Inspect): not a bare tile or a pile.</summary>
    public static bool Selectable(Pick? pick) => pick is not (null or PickTile or PickPile);

    public void Select(Pick? pick) => Set(pick);

    /// <summary>Clears the selection. False if there was none.</summary>
    public bool Clear()
    {
        if (Current == null) return false;
        Set(null);
        return true;
    }

    private void Set(Pick? pick)
    {
        Current = pick;
        if (pick is not PickColonist) Follow = false;
        Serial++;
    }

    /// <summary>What a click on this tile would select.</summary>
    public Pick PickFor(TilePos tile, int player) => Find(tile, player);

    private Pick Find(TilePos tile, int player)
    {
        var cell = tile.Offset(0, 0, 1);
        if (Veil.Hides(_sim.World, cell)) return new PickTile(tile); // on an unvisited sky island: only cloud, as far as anyone knows
        // A colonist in the cell (yours first); one beside it only when the cell holds nothing else (they are small targets).
        var c = _sim.Colonists.Where(k => k.Position == cell).OrderBy(k => k.Faction == player ? 0 : 1).FirstOrDefault();
        if (c != null) return new PickColonist(c);
        // The animal drawn under the mouse (by its sprite, where it is seen), else one whose body covers the cell.
        if (tile == _tool.Hovered && _tool.HoveredAnimal is { } shown) return new PickAnimal(shown);
        if (AnimalAt(cell) is { } beast) return new PickAnimal(beast);
        if (tile == _tool.Hovered && _tool.HoveredRoamer is { } roaming) return new PickRoamer(roaming);
        // A belt under the mouse (a raised one is picked in mid-air), or on the floor here.
        if (_tool.HoveredBelt is { } hb && _sim.Conveyors.At(hb) is { } over) return new PickBelt(over.Belt, hb);
        if (_sim.Conveyors.At(cell) is { } on) return new PickBelt(on.Belt, cell);
        if (_sim.Statues.At(cell) is { } statue) return new PickStatue(statue);
        if (MachineTile(_sim, tile) is { } machine) return new PickMachine(machine);
        if (_sim.Relocations.All.Count > 0 && _sim.Relocations.LooseAt(cell) is { } loose) return new PickLoose(loose);
        // The room the hover ray found (walls, roofs and upper floors pick their storey), else the one standing here.
        if ((tile == _tool.Hovered && _tool.IndoorUnderCursor != null ? _tool.RoomUnderCursor : _sim.Rooms.RoomAt(cell)) is { } room) return new PickRoom(room);
        if (_sim.Stockpiles.Contains(cell)) return new PickZone(cell, false);
        if (_sim.Farms.Contains(cell)) return new PickZone(cell, true);
        if ((_sim.Constructions.At(cell) ?? _sim.Constructions.CoverAt(cell, false) ?? _sim.Constructions.CoverAt(cell, true)) is { } bp) return new PickSite(bp);
        if (_sim.Items.TryGet(cell, out var pile) && pile.Count > 0) return new PickPile(cell);
        var near = _sim.Colonists.Where(k => k.Position.Z == cell.Z && Math.Abs(k.Position.X - cell.X) <= 1 && Math.Abs(k.Position.Y - cell.Y) <= 1)
            .OrderBy(k => k.Faction == player ? 0 : 1).FirstOrDefault();
        return near != null ? new PickColonist(near) : new PickTile(tile);
    }

    /// <summary>
    /// The machine on or over a clicked tile (a console, net trap or pump standing in the cell over it; a drawbridge, a door
    /// or gate on its edges or the cell over), as the tile the Inspect panel reads it by; null if none.
    /// </summary>
    public static TilePos? MachineTile(Colony.Core.ColonySim sim, TilePos tile)
    {
        var cell = tile.Offset(0, 0, 1);
        if (sim.Machinery.Occupied(cell)) return cell;
        if (sim.Waterworks.At(cell) is Colony.Core.Fluids.Pump) return cell;
        if (sim.Waterworks.At(tile) is Colony.Core.Fluids.Pump) return tile;
        if (sim.Drawbridges.All.Count > 0 && sim.Drawbridges.At(tile) is not null) return tile;
        if (sim.Gates.Near(tile) is not null) return tile;
        if (Colony.Core.Orders.Gates.PlainDoor(sim.World, tile) is not null) return tile;
        return null;
    }

    /// <summary>The animal at (or, a big one, about) a cell: the nearest whose body covers it, on its level or one either side.</summary>
    public Colony.Core.Nature.Animal? AnimalAt(TilePos cell) => AnimalAt(_sim, cell);

    public static Colony.Core.Nature.Animal? AnimalAt(ColonySim sim, TilePos cell)
    {
        Colony.Core.Nature.Animal? best = null;
        int bestD = int.MaxValue;
        foreach (var a in sim.Wildlife.All)
        {
            if (a.Dead || Math.Abs(a.Position.Z - cell.Z) > 1) continue;
            int reach = Math.Max(0, (int)MathF.Round(AnimalSprites.Reach.Length > a.Kind.Index ? AnimalSprites.Reach[a.Kind.Index] * 0.6f : 0f));
            int d = Math.Max(Math.Abs(a.Position.X - cell.X), Math.Abs(a.Position.Y - cell.Y));
            if (d > reach || d >= bestD) continue;
            (best, bestD) = (a, d);
        }
        return best;
    }

    /// <summary>The zone's cells (stockpile or farm) joined to <paramref name="start"/>: same level 8-way, or a level up or down.</summary>
    public List<TilePos> ZoneCells(TilePos start, bool farm)
    {
        // A stockpile is its own cells (two touching stockpiles stay apart); farms and depots are what joins up.
        if (!farm && _sim.Stockpiles.ZoneAt(start) is { } store) return _sim.Stockpiles.CellsOf(store).Take(MaxZone).ToList();
        bool In(TilePos p) => farm ? _sim.Farms.Contains(p) : _sim.Stockpiles.Contains(p) && _sim.Stockpiles.ZoneAt(p) == null;
        var seen = new HashSet<TilePos> { start };
        var queue = new Queue<TilePos>();
        queue.Enqueue(start);
        var result = new List<TilePos>();
        while (queue.Count > 0 && result.Count < MaxZone)
        {
            var p = queue.Dequeue();
            result.Add(p);
            for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0 && dz == 0) continue;
                var n = p.Offset(dx, dy, dz);
                if (In(n) && seen.Add(n)) queue.Enqueue(n);
            }
        }
        return result;
    }

    /// <summary>Where the selection is in the world (for "Go to").</summary>
    public TilePos? Where => Current switch
    {
        PickColonist p => p.Colonist.Position,
        PickRoom p => p.Room.Cells.First(),
        PickZone p => p.Cell,
        PickPile p => p.Cell,
        PickSite p => p.Blueprint.Cell,
        PickStatue p => p.Statue.Cell,
        PickLoose p => p.Move.At,
        PickTile p => p.Tile,
        PickMachine p => p.Tile,
        PickBelt p => p.Cell,
        PickAnimal p => p.Animal.Position,
        PickRoamer p => new TilePos(p.Roamer.X, p.Roamer.Y, _sim.World.GroundLevel(p.Roamer.X, p.Roamer.Y) + 1),
        _ => null,
    };

    /// <summary>Still there? (a colonist who left, a removed room, a built blueprint ... clear the selection).</summary>
    private bool Valid(Pick p) => p switch
    {
        PickColonist c => _sim.Colonists.Contains(c.Colonist),
        PickRoom r => _sim.Rooms.All.Contains(r.Room),
        PickZone z => z.Farm ? _sim.Farms.Contains(z.Cell) : _sim.Stockpiles.Contains(z.Cell),
        PickPile pl => _sim.Items.TryGet(pl.Cell, out var pile) && pile.Count > 0,
        PickSite s => !s.Blueprint.Removed,
        PickStatue s => _sim.Statues.At(s.Statue.Cell) == s.Statue,
        PickLoose l => l.Move.Loose && !l.Move.Carried && _sim.Relocations.ById(l.Move.Id) == l.Move,
        PickBelt b => _sim.Conveyors.All.Contains(b.Belt),
        PickAnimal a => _sim.Wildlife.ById(a.Animal.Id) != null,
        PickRoamer r => _sim.Wildlife.RoamerById(r.Roamer.Id) is { Count: > 0 },
        _ => true,
    };

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        if (Current is { } cur && !Valid(cur)) Set(null);
        // A roaming group that came out as animals: its leader is selected instead.
        if (Current is PickRoamer { Roamer.Out: true } pr)
        {
            Colony.Core.Nature.Animal? lead = null;
            foreach (var a in _sim.Wildlife.All)
                if (a.Roamer == pr.Roamer.Id && !a.Dead && (lead == null || a.Leads)) { lead = a; if (a.Leads) break; }
            Set(lead != null ? new PickAnimal(lead) : null);
        }
        int level = _world.ViewLevel;
        var pick = Current;

        // Follow: the camera keeps the colonist in the middle until the player pans.
        if (Follow && pick is PickColonist fc)
        {
            if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.D) || Input.IsMouseButtonPressed(MouseButton.Right))
                Follow = false;
            else
            {
                var target = ColonistView.Current?.FeetOf(fc.Colonist) ?? SimSpace.TileCenter(fc.Colonist.Position);
                _rig.Position = _rig.Position.Lerp(new Vector3(target.X, _rig.Position.Y, target.Z), 1f - Mathf.Exp(-(float)delta * 6f));
            }
        }

        _ring.Visible = pick is PickColonist or PickAnimal;
        _ring.Scale = new Vector3(1, 0.3f, 1);
        if (pick is PickRoamer prm && AnimalView.Current is { } beasts && beasts.RoamerFeet(prm.Roamer) is { } feet)
        {
            // Round the whole group, where it is drawn.
            float size = Mathf.Clamp((2.2f + Mathf.Sqrt(prm.Roamer.Count) * 1.3f) / 0.46f, 3f, 16f);
            _ring.Scale = new Vector3(size, 0.3f, size);
            _ring.Position = feet + new Vector3(0, 0.03f, 0);
            _ring.Visible = true;
        }
        if (pick is PickAnimal pa)
        {
            var a = pa.Animal;
            float reach = AnimalSprites.Reach.Length > a.Kind.Index ? AnimalSprites.Reach[a.Kind.Index] : 0.5f;
            float size = Mathf.Clamp(reach * 1.3f, 0.7f, 3f);
            _ring.Scale = new Vector3(size, 0.3f, size);
            _ring.Position = (AnimalView.Current?.FeetOf(a) ?? SimSpace.TileCenter(a.Position)) + new Vector3(0, 0.03f, 0);
            _ring.Visible = a.Position.Z <= level + 1;
        }
        if (pick is PickColonist pc)
        {
            var p = pc.Colonist.Position;
            var at = new Vector3(p.X + 0.5f, p.Z, p.Y + 0.5f);
            if (ColonistView.Current is { } people) at = people.FeetOf(pc.Colonist); // where it is drawn: between ticks, mid-hop
            else if (pc.Colonist.NextStep is { } next) at = at.Lerp(new Vector3(next.X + 0.5f, next.Z, next.Y + 0.5f), pc.Colonist.StepProgress);
            _ring.Position = at + new Vector3(0, 0.03f, 0);
            _ring.Visible = p.Z <= level + 1;
        }

        var boxAt = pick switch
        {
            PickPile p => (TilePos?)p.Cell,
            PickSite p => p.Blueprint.Cell,
            PickTile p => p.Tile,
            PickMachine p => p.Tile,
            _ => null,
        };
        _box.Visible = boxAt is { } b && b.Z <= level + 1;
        if (boxAt is { } bc) _box.Position = SimSpace.TileCenter(bc);

        // Plates over a room's or zone's cells: redrawn when the selection, its cells or the view level change.
        int version = pick switch
        {
            PickRoom => _sim.Rooms.Version,
            PickZone z => z.Farm ? _sim.Farms.Version : _sim.Stockpiles.Version,
            PickBelt => _sim.Conveyors.Version,
            _ => 0,
        };
        if (!ReferenceEquals(pick, _drawn) || version != _drawnVersion || level != _drawnLevel)
        {
            _drawn = pick;
            _drawnVersion = version;
            _drawnLevel = level;
            _zone.Clear();
            if (pick is PickRoom r) _zone.AddRange(r.Room.Cells);
            else if (pick is PickBelt pb) _zone.AddRange(pb.Belt.Cells);
            else if (pick is PickZone z) _zone.AddRange(ZoneCells(z.Cell, z.Farm));
            var visible = _zone.Where(c => c.Z <= level + 1).Take(MaxZone).ToList();
            var mm = _plates.Multimesh;
            mm.InstanceCount = visible.Count;
            for (int i = 0; i < visible.Count; i++)
                mm.SetInstanceTransform(i, new Transform3D(Basis.Identity, new Vector3(visible[i].X + 0.5f, visible[i].Z + 0.05f, visible[i].Y + 0.5f)));
            _plates.Visible = visible.Count > 0;
        }
        if (_flashLeft > 0)
        {
            _flashLeft -= delta;
            _flash.Transparency = 0.6f * Mathf.Abs(Mathf.Sin((float)_flashLeft * 4f));
        }
        _flash.Visible = _flashLeft > 0;
        UpdateHover(level);
    }

    /// <summary>
    /// With no tool in hand, the room or zone under the cursor gets faint plates: what a click would select. Redrawn only
    /// when the cursor leaves the drawn cells (or they change), so sliding over a big stockpile costs nothing.
    /// </summary>
    private void UpdateHover(int level)
    {
        Pick? hover = null;
        if (_tool.Mode == DesignationTool.ToolMode.None && !_tool.SquadOrders && _tool.Hovered is { } h)
        {
            var cell = h.Offset(0, 0, 1);
            if ((_tool.IndoorUnderCursor != null ? _tool.RoomUnderCursor : _sim.Rooms.RoomAt(cell)) is { } room) hover = new PickRoom(room);
            else if (_sim.Stockpiles.Contains(cell)) hover = new PickZone(cell, false);
            else if (_sim.Farms.Contains(cell)) hover = new PickZone(cell, true);
        }
        // Not when it is what is selected already (its own plates show it).
        if (hover is PickRoom hr && Current is PickRoom sr && hr.Room == sr.Room) hover = null;
        if (hover is PickZone hz && Current is PickZone sz && _zone.Contains(hz.Cell) && hz.Farm == sz.Farm) hover = null;

        int version = hover switch { PickRoom => _sim.Rooms.Version, PickZone z => z.Farm ? _sim.Farms.Version : _sim.Stockpiles.Version, _ => 0 };
        bool same = version == _hoverVersion && level == _drawnLevelHover && hover switch
        {
            null => _hoverDrawn == null,
            PickRoom r => _hoverDrawn is PickRoom d && d.Room == r.Room,
            PickZone z => _hoverDrawn is PickZone d && d.Farm == z.Farm && _hoverCells.Contains(z.Cell),
            _ => false,
        };
        if (same) return;
        _hoverDrawn = hover;
        _hoverVersion = version;
        _drawnLevelHover = level;
        _hoverCells.Clear();
        if (hover is PickRoom pr) _hoverCells.UnionWith(pr.Room.Cells);
        else if (hover is PickZone pz) _hoverCells.UnionWith(ZoneCells(pz.Cell, pz.Farm));
        var visible = _hoverCells.Where(c => c.Z <= level + 1).Take(MaxZone).ToList();
        var mm = _hoverPlates.Multimesh;
        mm.InstanceCount = visible.Count;
        for (int i = 0; i < visible.Count; i++)
            mm.SetInstanceTransform(i, new Transform3D(Basis.Identity, new Vector3(visible[i].X + 0.5f, visible[i].Z + 0.045f, visible[i].Y + 0.5f)));
        _hoverPlates.Visible = visible.Count > 0;
    }

    private int _drawnLevelHover = int.MinValue;

    /// <summary>The selected zone's cells as last drawn (the Inspect window sums its contents).</summary>
    public IReadOnlyList<TilePos> Zone => _zone;
}
