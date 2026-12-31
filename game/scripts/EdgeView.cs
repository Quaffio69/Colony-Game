using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Orders;
using Colony.Core.World;
using Godot;
using ColonyGame.Stations;

namespace ColonyGame;

/// <summary>
/// Draws thin walls, doors and windows on cell edges (<see cref="EdgeInfo"/>), each wall material with its own build
/// (stacked logs, rough rubble, plank panels, coursed stone blocks, brick) dressed in the look of the race that built
/// it (<see cref="BuilderLook"/>, <see cref="BuildingModels"/>): its footing, coping, doors, windows and the posts where
/// walls meet. Edge blueprints show as translucent panels. Instanced per (kind, material, look) in the station
/// materials, rebuilt when the world's edges, the blueprints or who holds the land change; sliced by the view level.
/// Models run along local X (one cell long, centred on the edge), floor at y = 0, one level tall.
/// </summary>
public partial class EdgeView : Node3D
{
    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private StationBuilder.MaterialSet _set = null!;
    private readonly Dictionary<(EdgeKind Kind, int Material, int Look, int Joins), MultiMeshInstance3D> _pieces = new();
    private readonly Dictionary<(int Material, int Look, bool Corner), MultiMeshInstance3D> _posts = new();
    private MultiMeshInstance3D _ghosts = null!;
    private long _drawnEdges = -1, _drawnLooks = long.MinValue;
    private int _drawnSites = -1, _drawnLevel = int.MinValue;
    private int _drawnVeil = int.MinValue; // land explored or an island found: walls there show
    private double _sinceVeil = 1;

    public void Initialize(ColonySim sim, WorldView world)
    {
        _sim = sim;
        _world = world;
        _set = StationBuilder.Set("walls", GameLooks.Construction);
        _ghosts = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = new BoxMesh { Size = new Vector3(1f, 1f, 0.12f), Material = Overlay.Material(new Color(0.75f, 0.85f, 1f, 0.35f)) },
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_ghosts);
    }


    public override void _Process(double delta)
    {
        if (_sim == null) return;
        int level = _world.ViewLevel;
        if (level != _drawnLevel)
        {
            _drawnLevel = level;
            foreach (var m in _set.All) m.SetShaderParameter("cut_height", (float)(level + 1));
        }
        _sinceVeil += delta;
        bool unveiled = Veil.Revision(_sim.World) != _drawnVeil && _sinceVeil >= 1; // (once a second at most while exploring)
        if (_sim.World.EdgeRevision != _drawnEdges || BuilderLook.Signature(_sim) != _drawnLooks || unveiled) RedrawEdges();
        if (_sim.Constructions.Version != _drawnSites) RedrawGhosts();
    }

    /// <summary>Where an edge's piece stands: the middle of the cell side, turned to run along it.</summary>
    public static Transform3D EdgeTransform(TilePos cell, int side) => side == EdgeInfo.East
        ? new Transform3D(new Basis(Vector3.Up, -Mathf.Pi / 2), new Vector3(cell.X + 1, cell.Z, cell.Y + 0.5f))
        : new Transform3D(Basis.Identity, new Vector3(cell.X + 0.5f, cell.Z, cell.Y + 1));

    private void RedrawEdges()
    {
        _drawnEdges = _sim.World.EdgeRevision;
        _drawnLooks = BuilderLook.Signature(_sim);
        (_drawnVeil, _sinceVeil) = (Veil.Revision(_sim.World), 0);
        var pieces = new Dictionary<(EdgeKind, int, int, int), List<Transform3D>>();
        // Grid corners touched by an edge: a material and look for the post, and which ways walls leave it (1 east, 2 west,
        // 4 north, 8 south): a wall running straight through gets a plain post, a corner or an end the race's full one.
        var posts = new Dictionary<(int X, int Y, int Z), (int, int)>();
        var ways = new Dictionary<(int X, int Y, int Z), int>();
        void Way((int, int, int) at, int bit) => ways[at] = ways.GetValueOrDefault(at) | bit;
        foreach (var (cell, side, info) in _sim.World.AllEdges())
        {
            if (Veil.Hides(_sim.World, cell)) continue; // under the fog of war or on an unvisited island
            if (EdgeInfo.IsGateDoor(info)) continue; // a door of the door tool: drawn whole, as one (WaterView.GateNode)
            int look = BuilderLook.At(_sim, cell.X, cell.Y);
            var kind = EdgeInfo.Kind(info);
            // Doors side by side along a wall join into one wide gate: which of its ends meet another door (1 the near end, 2 the far).
            int joins = 0;
            if (kind == EdgeKind.Door)
            {
                var (lx, ly, rx, ry) = side == EdgeInfo.East ? (0, -1, 0, 1) : (-1, 0, 1, 0);
                static bool Plain(byte e) => EdgeInfo.Kind(e) == EdgeKind.Door && !EdgeInfo.IsGateDoor(e);
                if (Plain(_sim.World.Edge(cell.Offset(lx, ly, 0), side))) joins |= 1;
                if (Plain(_sim.World.Edge(cell.Offset(rx, ry, 0), side))) joins |= 2;
            }
            var key = (kind, WallMaterials.Clamp(EdgeInfo.Material(info)), look, joins);
            if (!pieces.TryGetValue(key, out var list)) pieces[key] = list = new List<Transform3D>();
            list.Add(EdgeTransform(cell, side));
            var m = (key.Item2, look);
            // (no post where two doors of a gate meet: the gate runs through)
            if (side == EdgeInfo.East)
            {
                if ((joins & 1) == 0) { posts[(cell.X + 1, cell.Y, cell.Z)] = m; Way((cell.X + 1, cell.Y, cell.Z), 4); }
                if ((joins & 2) == 0) { posts[(cell.X + 1, cell.Y + 1, cell.Z)] = m; Way((cell.X + 1, cell.Y + 1, cell.Z), 8); }
            }
            else
            {
                if ((joins & 1) == 0) { posts[(cell.X, cell.Y + 1, cell.Z)] = m; Way((cell.X, cell.Y + 1, cell.Z), 1); }
                if ((joins & 2) == 0) { posts[(cell.X + 1, cell.Y + 1, cell.Z)] = m; Way((cell.X + 1, cell.Y + 1, cell.Z), 2); }
            }
        }
        foreach (var mmi in _pieces.Values) mmi.Multimesh.InstanceCount = 0;
        foreach (var (key, list) in pieces)
        {
            if (!_pieces.TryGetValue(key, out var mmi)) _pieces[key] = mmi = Instances(PieceMesh(key.Item1, key.Item2, key.Item3, key.Item4));
            Fill(mmi, list);
        }
        var byMat = new Dictionary<(int, int, bool), List<Transform3D>>();
        foreach (var ((x, y, z), (mat, look)) in posts)
        {
            int w = ways.GetValueOrDefault((x, y, z));
            var m = (mat, look, w is not (3 or 12));
            if (!byMat.TryGetValue(m, out var list)) byMat[m] = list = new List<Transform3D>();
            list.Add(new Transform3D(Basis.Identity, new Vector3(x, z, y)));
        }
        foreach (var mmi in _posts.Values) mmi.Multimesh.InstanceCount = 0;
        foreach (var (m, list) in byMat)
        {
            if (!_posts.TryGetValue(m, out var mmi)) _posts[m] = mmi = Instances(PostMesh(m.Item1, m.Item2, m.Item3));
            Fill(mmi, list);
        }
    }

    private void RedrawGhosts()
    {
        _drawnSites = _sim.Constructions.Version;
        var list = new List<Transform3D>();
        foreach (var bp in _sim.Constructions.All)
            if (bp.IsEdge && !(bp.Kind == StructureKind.Door && Gates.IsCode(bp.Material))) list.Add(EdgeTransform(bp.EdgeCell, bp.Side).Translated(new Vector3(0, 0.5f, 0))); // (a gate's: drawn with it)
        Fill(_ghosts, list, customData: false);
    }

    private MultiMeshInstance3D Instances(Mesh mesh)
    {
        var mmi = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh },
        };
        AddChild(mmi);
        return mmi;
    }

    private static void Fill(MultiMeshInstance3D mmi, List<Transform3D> list, bool customData = true)
    {
        var mm = mmi.Multimesh;
        mm.InstanceCount = list.Count;
        for (int i = 0; i < list.Count; i++)
        {
            mm.SetInstanceTransform(i, list[i]);
            if (customData) mm.SetInstanceCustomData(i, new Color(1, 1, 1));
        }
    }

    // ---- Models (Stations/BuildingModels.cs: the material as itself, dressed in the builder's race) ----------

    private Mesh PieceMesh(EdgeKind kind, int material, int look, int joins) =>
        StationBuilder.StillMesh(BuildingModels.Edge(kind, material, RaceLooks.Ids[look], joins), RaceLooks.Ids[look], _set)!;

    private Mesh PostMesh(int material, int look, bool corner) =>
        StationBuilder.StillMesh(BuildingModels.Post(material, RaceLooks.Ids[look], corner), RaceLooks.Ids[look], _set)!;
}
