using System;
using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Industry;
using Colony.Core.World;
using ColonyGame.Stations;
using Godot;
using static ColonyGame.MeshKit;

namespace ColonyGame;

/// <summary>
/// Draws factory rooms: a tinted floor overlay per room cell (each workshop its own colour, each room a slightly
/// different shade so neighbours read apart) and a model per part, in its colony's race (Stations/: the station
/// redesign's models, and lanterns, crates and tool racks of our own in its style, tool racks by workshop too).
/// Wheels, blades and rollers spin, and fires, fx and lights show, while a worker is at the machine. Rebuilds when
/// <see cref="Rooms.Version"/>, the view level or a colony's race changes; parts are sliced at the view level like plants.
/// </summary>
public partial class RoomView : Node3D
{
    public static Color RoomColor(RoomType t) => Rgb(t.Color) with { A = 0.2f };

    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private readonly Dictionary<(PartType, int, int, string), StationBuilder.Proto> _models = new();
    private readonly Material _blueprint = Overlay.Material(new Color(0.45f, 0.75f, 1f, 0.35f));
    private readonly List<Shown> _parts = new();
    private Node3D _root = null!;
    private int _drawnVersion = -1, _drawnLevel = int.MinValue, _cutLevel = int.MinValue;
    private long _drawnRaces = -1;
    private long _drawnCovers = -1; // roofs and upper floors laid: what squashes a station under them
    private double _coverWait;
    private int _drawnVeil = int.MinValue; // land explored or an island found: what stands there shows
    private long _drawnHidden;

    /// <summary>Which rooms the fog of war or an unvisited island hides (a sum over their ids).</summary>
    private long HiddenSignature()
    {
        long sig = 0;
        foreach (var room in _sim.Rooms.All)
            if (Veil.Hides(_sim.World, room)) sig += room.Id * 1_000_003L + 7;
        return sig;
    }

    /// <summary>A part on screen: its model copy, and whether its worked layer is showing.</summary>
    private sealed class Shown(Part part, StationBuilder.Placed placed)
    {
        public readonly Part Part = part;
        public readonly StationBuilder.Placed Placed = placed;
        public bool Working;
    }

    public void Initialize(ColonySim sim, WorldView world)
    {
        _sim = sim;
        _world = world;
        StationBuilder.Refresh(); // this scene's look (plain or Dwarf Render)
        _root = new Node3D { Name = "Rooms" };
        AddChild(_root);
    }

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        int level = _world.ViewLevel;
        if (level != _cutLevel)
        {
            _cutLevel = level;
            foreach (var m in StationBuilder.Materials) m.SetShaderParameter("cut_height", (float)(level + 1));
        }
        long races = RaceLooks.Signature(_sim);
        _coverWait -= delta;
        bool covers = _sim.World.CoverRevision != _drawnCovers && _coverWait <= 0; // at most once a second: builders lay floors often
        int veil = Veil.Revision(_sim.World);
        bool unveiled = false;
        if (veil != _drawnVeil) // land explored: a rebuild only if a room came out of the fog (the revision moves often)
        {
            _drawnVeil = veil;
            long hidden = HiddenSignature();
            unveiled = hidden != _drawnHidden;
            _drawnHidden = hidden;
        }
        if (_sim.Rooms.Version != _drawnVersion || level != _drawnLevel || races != _drawnRaces || covers || unveiled)
        {
            (_drawnRaces, _drawnCovers, _coverWait) = (races, _sim.World.CoverRevision, 1.0);
            _drawnHidden = HiddenSignature();
            Rebuild(level);
        }

        foreach (var shown in _parts)
        {
            bool working = shown.Part.Working && shown.Part.Built;
            if (working != shown.Working)
            {
                shown.Working = working;
                foreach (var w in shown.Placed.Worked) w.Visible = working;
            }
            if (!working) continue;
            foreach (var (node, axis, speed) in shown.Placed.Spinners) node.RotateObjectLocal(axis, (float)delta * speed);
        }
    }

    private void Rebuild(int level)
    {
        _drawnVersion = _sim.Rooms.Version;
        _drawnLevel = level;
        foreach (var child in _root.GetChildren()) child.QueueFree();
        _parts.Clear();

        foreach (var room in _sim.Rooms.All)
        {
            if (Veil.Hides(_sim.World, room)) continue; // under the fog of war or on an unvisited island: nobody knows it is there
            // Floor overlay (cells on or below the cut surface).
            var cells = new List<TilePos>();
            foreach (var c in room.Cells)
                if (c.Z <= level + 1) cells.Add(c);
            var shade = RoomColor(room.Type);
            float jitter = (Colony.Core.Procedural.Noise.Hash(room.Id, 0, 0, 3) - 0.5f) * 0.2f;
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = new PlaneMesh
                {
                    Size = new Vector2(0.98f, 0.98f),
                    Material = Overlay.Material(shade.Lightened(jitter) with { A = shade.A }),
                },
                InstanceCount = cells.Count,
            };
            for (int i = 0; i < cells.Count; i++)
                mm.SetInstanceTransform(i, new Transform3D(Basis.Identity, new Vector3(cells[i].X + 0.5f, cells[i].Z + (_sim.World.FloorAt(cells[i]) > 0 ? 0.052f : 0.015f), cells[i].Y + 0.5f))); // over a laid floor (its boards and flags stand ~0.04 proud)
            _root.AddChild(new MultiMeshInstance3D { Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });

            foreach (var part in room.Parts) AddPart(part);
        }
    }

    private void AddPart(Part part)
    {
        var last = part.Cells[^1];
        var centre = new Vector3((part.Origin.X + last.X + 1) / 2f, part.Origin.Z, (part.Origin.Y + last.Y + 1) / 2f);
        var model = ModelFor(part, RaceLooks.OfFaction(_sim, part.Room.Faction));
        // Blueprints are translucent ghosts until built.
        var placed = StationBuilder.Instantiate(model, part.Built ? null : _blueprint);
        var node = placed.Root;
        node.Position = centre;
        node.Rotation = new Vector3(0, part.Rotated ? Mathf.Pi / 2 : 0, 0);
        // Under a ceiling (a roof, an upper floor, rock), a model taller than the storey is squashed to fit inside it.
        if (model.Height > Headroom && Ceiled(part)) node.Scale = new Vector3(1, Headroom / model.Height, 1);
        _root.AddChild(node);
        _parts.Add(new Shown(part, placed));
    }

    private const float Headroom = 0.95f; // a level is a tile tall

    /// <summary>Whether anything covers the part: a roof over one of its cells, or the cell above not open air.</summary>
    private bool Ceiled(Part part)
    {
        foreach (var c in part.Cells)
        {
            var up = c.Offset(0, 0, 1);
            if (_sim.World.RoofAt(c) > 0 || (_sim.World.InBounds(up) && _sim.World.Get(up) != TileType.Air)) return true;
        }
        return false;
    }

    /// <summary>
    /// A part's model for a look (<see cref="RaceLooks"/>): a station's from the redesign's data, the lantern, crates and
    /// tool racks from <see cref="AuxModels"/> (a tool rack by its room's workshop too), built once and shared.
    /// </summary>
    private StationBuilder.Proto ModelFor(Part part, int lookIndex)
    {
        var type = part.Type;
        int size = PartInfo.ClampSize(type, part.Size);
        string trade = type == PartType.ToolRack ? part.Room.Type.Id : "";
        var key = (type, size, lookIndex, trade);
        if (_models.TryGetValue(key, out var built)) return built;
        string look = RaceLooks.Ids[Math.Clamp(lookIndex, 0, RaceLooks.Count - 1)];
        var tree = type == PartType.ToolRack ? AuxModels.ToolRack(look, trade, size)
            : type == PartType.Lantern ? AuxModels.Lantern(look)
            : type == PartType.InputCrate ? AuxModels.Crate(look, false)
            : type == PartType.OutputCrate ? AuxModels.Crate(look, true)
            : StationData.Model(type.Id, look, size) ?? AuxModels.Placeholder(look, PartInfo.Footprint(type, size));
        built = StationBuilder.Build(tree, look);
        _models[key] = built;
        return built;
    }
}
