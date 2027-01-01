using System;
using System.Collections.Generic;
using Colony.Core;
using Colony.Core.World;
using Godot;
using ColonyGame.Stations;
using static ColonyGame.MeshKit;

namespace ColonyGame;

/// <summary>
/// Draws floors and roofs (<see cref="CoverInfo"/>), and built stairs, each in the look of the race that built them
/// (<see cref="BuilderLook"/>, <see cref="BuildingModels"/>). Floors are patterned plates on the ground (plank boards,
/// flagstones in grout, tiles), instanced per (material, look) in the station materials. Roofs are a height field over
/// each level's roofed cells: every vertex rises with its distance (in cells) from the roof's edge, so any outline gets
/// sloping sides and a ridge (hip roofs) on its own; one surface per (material, look), patterned in the race's style
/// (roof.gdshader), with the race's trims instanced round it: a board along every eave, an ornament at every outer
/// corner, finials at the ends of each roof's ridge. Rebuilt when coverings change. Roofs sit above their cell (from its
/// top), so looking into a home at its own level slices them away. Blueprints show as translucent plates.
/// </summary>
public partial class CoverView : Node3D
{
    private const float Pitch = 0.45f; // rise per cell in from the eaves

    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private Shader _shader = null!;
    // Floor plates and stair flights: sliced like everything else standing on the cut (people, stations, walls, room
    // markouts: cells up to the view level + 1), so the floor under what is shown shows with it and the storey above's floor
    // (a level higher) is cut away. They were cut a level lower, which hid the floor under people and markouts shown on it.
    // Roofs: at the level above (they sit over their cell).
    private readonly List<ShaderMaterial> _materials = new();
    private readonly List<ShaderMaterial> _roofMaterials = new();
    private readonly Dictionary<(int Floor, int Look), MultiMeshInstance3D> _floors = new();
    // Floors and stairs (cut at the view level) and roof trims (cut with the roofs) in the station materials.
    private StationBuilder.MaterialSet _floorSet = null!, _trimSet = null!;
    private readonly Dictionary<(int Piece, int Look), MultiMeshInstance3D> _trims = new();
    private long _drawnLooks = long.MinValue;
    private MeshInstance3D _roofs = null!;
    private MultiMeshInstance3D _ghosts = null!;
    private long _drawnCovers = -1;
    private int _drawnSites = -1, _drawnLevel = int.MinValue, _drawnFound = -1;

    public void Initialize(ColonySim sim, WorldView world)
    {
        _sim = sim;
        _world = world;
        sim.World.ChunkChanged += OnChunkChanged; // stairs and vines rescan only the chunks that change
        AddToGroup(GameLooks.SweepSkip); // vines, floors, roofs and stairs all built with their final materials (2.6k nodes on a big sky world: ~10 ms a sweep)
        _shader = GameLooks.Shader("res://shaders/flora.gdshader");
        _floorSet = StationBuilder.Set("floors", GameLooks.Construction);
        _trimSet = StationBuilder.Set("roof trims", GameLooks.Construction);
        _roofs = new MeshInstance3D();
        AddChild(_roofs);
        _ghosts = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = new BoxMesh { Size = new Vector3(0.94f, 0.06f, 0.94f), Material = Overlay.Material(new Color(0.75f, 0.85f, 1f, 0.35f)) },
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_ghosts);
        var ghostMat = Overlay.Material(new Color(0.75f, 0.85f, 1f, 0.35f));
        _stairGhosts = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = Flight(ghostMat, ghostMat) },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_stairGhosts);
    }

    // ---- Stairs: a flight of steps in every stair cell that leads up (a down stair is the top of the flight below) ----

    private MultiMeshInstance3D _stairGhosts = null!;
    private readonly Dictionary<int, MultiMeshInstance3D> _stairs = new();
    private long _drawnStairs = -1;
    private double _stairsCheckedAt = -1e9, _now;

    /// <summary>Four treads rising across the cell from its floor to the next level, on two stringers.</summary>
    private static Mesh Flight(Material tread, Material side)
    {
        var p = new Parts();
        for (int i = 0; i < 4; i++)
            p.Add(Box(0.8f, 0.1f, 0.25f), 0, 0.2f + i * 0.25f, -0.375f + i * 0.25f, tread);
        var slope = new Basis(Vector3.Right, -Mathf.Pi / 4); // rising to the far side (+z)
        p.Add(Box(0.08f, 0.1f, 1.38f), new Transform3D(slope, new Vector3(-0.42f, 0.5f, 0)), side);
        p.Add(Box(0.08f, 0.1f, 1.38f), new Transform3D(slope, new Vector3(0.42f, 0.5f, 0)), side);
        return Compose(p);
    }

    // Vines: one mesh per chunk they hang through, so a view draws only those in sight, none over the view level.
    private readonly Dictionary<int, (MeshInstance3D Node, int Z0)> _vineChunks = new();
    private Material _vineStem = null!, _vineLeaf = null!;

    // Stair (and vine) cells of each chunk that has any, rescanned only when the chunk changes (World.ChunkChanged): a vine
    // a hundred levels long runs through half a dozen chunks, and a scan of every chunk in the world (6.3 million on 8192)
    // took tens of ms twice a second whenever anything was dug or built.
    private readonly Dictionary<int, List<(TilePos Cell, TileType Type)>> _stairCells = new();
    private readonly HashSet<int> _stairDirty = new();
    private bool _stairsScanned;

    private void OnChunkChanged(int chunkIndex) { if (_stairsScanned) _stairDirty.Add(chunkIndex); }

    public override void _ExitTree()
    {
        if (_sim != null) _sim.World.ChunkChanged -= OnChunkChanged;
    }

    private int _stairVeil = int.MinValue;

    private void RedrawStairs()
    {
        _drawnStairs = _sim.World.Revision;
        if (_vineStem == null)
        {
            _vineStem = Mat(new Color(0.22f, 0.32f, 0.13f), instanced: false);
            _vineLeaf = Mat(new Color(0.36f, 0.6f, 0.25f), instanced: false);
        }
        var chunks = _sim.World.Chunks;
        var changedChunks = new HashSet<int>(_stairDirty);
        _stairDirty.Clear();
        if (!_stairsScanned)
        {
            // Once per world: every chunk holding stairs or vines (built flights, the islands' vines).
            _stairsScanned = true;
            for (int i = 0; i < chunks.Count; i++)
                if (chunks[i].StairCount > 0) changedChunks.Add(i);
        }
        foreach (int i in changedChunks)
        {
            var ch = chunks[i];
            if (ch.StairCount == 0) { _stairCells.Remove(i); continue; }
            if (!_stairCells.TryGetValue(i, out var cells)) _stairCells[i] = cells = new List<(TilePos, TileType)>();
            cells.Clear();
            var o = ch.Origin;
            for (int lz = 0; lz < Chunk.Size; lz++)
            for (int ly = 0; ly < Chunk.Size; ly++)
            for (int lx = 0; lx < Chunk.Size; lx++)
            {
                var t = ch.Get(lx, ly, lz);
                if (TileInfo.IsStair(t)) cells.Add((new TilePos(o.X + lx, o.Y + ly, o.Z + lz), t));
            }
        }
        var flights = new Dictionary<int, List<Transform3D>>();
        var vines = new List<TilePos>();
        var vineChunks = new HashSet<int>();
        int veil = Veil.Revision(_sim.World);
        bool unveiled = veil != _stairVeil; // land explored: its stairs and vines show
        _stairVeil = veil;
        foreach (var (i, stairCells) in _stairCells)
        {
            var ch = chunks[i];
            bool changed = unveiled || changedChunks.Contains(i);
            vines.Clear();
            foreach (var (cell, type) in stairCells)
                if (_sim.World.Fogged(cell.X, cell.Y) || (type != TileType.Vine && Veil.Hides(_sim.World, cell))) continue; // under the fog of war (or stairs on an unvisited island)
                else if (type == TileType.Vine) vines.Add(cell);
                else if (TileInfo.GoesUp(type))
                {
                    int look = BuilderLook.At(_sim, cell.X, cell.Y);
                    if (!flights.TryGetValue(look, out var list)) flights[look] = list = new List<Transform3D>();
                    var (fx, fy) = Colony.Core.Meshing.SectionMesher.StairFacing(_sim.World, cell.X, cell.Y, cell.Z); // the model rises to +Z (sim +y)
                    list.Add(new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(fx, fy)), new Vector3(cell.X + 0.5f, cell.Z, cell.Y + 0.5f)));
                }
            if (vines.Count == 0) continue;
            vineChunks.Add(i);
            if (!changed && _vineChunks.ContainsKey(i)) continue;
            if (!_vineChunks.TryGetValue(i, out var vc))
            {
                var node = new MeshInstance3D { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                AddChild(node);
                _vineChunks[i] = vc = (node, ch.Origin.Z);
                node.Visible = vc.Z0 <= _drawnLevel;
            }
            vc.Node.Mesh = VineMesh(vines, ch.Origin.Z);
        }
        foreach (var mmi in _stairs.Values) mmi.Multimesh.InstanceCount = 0;
        foreach (var (look, list) in flights)
        {
            if (!_stairs.TryGetValue(look, out var mmi))
            {
                mmi = new MultiMeshInstance3D
                {
                    Multimesh = new MultiMesh
                    {
                        TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                        UseCustomData = true,
                        Mesh = StationBuilder.StillMesh(BuildingModels.Stair(RaceLooks.Ids[look]), RaceLooks.Ids[look], _floorSet),
                    },
                };
                AddChild(mmi);
                _stairs[look] = mmi;
            }
            Fill(mmi.Multimesh, list);
        }
        // Chunks whose vines are gone (cut down) let their batch go.
        _vineGone.Clear();
        foreach (var k in _vineChunks.Keys) if (!vineChunks.Contains(k)) _vineGone.Add(k);
        foreach (var k in _vineGone) { _vineChunks[k].Node.QueueFree(); _vineChunks.Remove(k); }
    }

    private readonly List<int> _vineGone = new();

    // ---- Vines: a single wandering strand, or two or three twisted round each other, leafy all the way up ----

    private const int VineSteps = 3; // points per level along a strand

    /// <summary>
    /// The vines hanging through one chunk: each column of vine cells drawn as one long plant, not a ladder of pieces. Its
    /// look is the column's own (a hash of x, y): one strand, or a tangle of two or three twisting round each other, swaying
    /// gently as it falls, with leaves off it on every side. The curves follow the level itself (not the chunk), so a vine
    /// runs on unbroken through the chunks it hangs in; where it ends it stops just over the island's floor.
    /// </summary>
    private ArrayMesh VineMesh(List<TilePos> cells, int chunkZ0)
    {
        var columns = new Dictionary<(int X, int Y), (int Lo, int Hi)>();
        foreach (var c in cells)
            columns[(c.X, c.Y)] = columns.TryGetValue((c.X, c.Y), out var r) ? (Math.Min(r.Lo, c.Z), Math.Max(r.Hi, c.Z)) : (c.Z, c.Z);
        var sv = new List<Vector3>(); var sn = new List<Vector3>(); var si = new List<int>();
        var lv = new List<Vector3>(); var ln = new List<Vector3>(); var li = new List<int>();
        foreach (var ((x, y), (lo, hi)) in columns)
        {
            bool goesOn = _sim.World.Get(x, y, hi + 1) == TileType.Vine; // carried on in the chunk above
            float z0 = lo, z1 = goesOn ? hi + 1 : hi + 0.3f;
            uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663);
            float Roll(uint salt) => ((h ^ (salt * 2654435761u)) * 2246822519u >> 8) / 16777216f;
            int strands = Roll(1) < 0.35f ? 1 : Roll(2) < 0.55f ? 2 : 3;
            float phase = Roll(3) * Mathf.Tau, twist = (0.8f + 0.7f * Roll(4)) * (Roll(5) < 0.5f ? 1 : -1), sway = Roll(6) * Mathf.Tau;
            float radius = strands == 1 ? 0.08f : 0.2f + 0.1f * Roll(7), thick = strands == 1 ? 0.1f : 0.075f;
            Vector3 At(int s, float z)
            {
                // Each strand winds round the others loosely, now close, now apart (not a tidy rope), and the whole vine
                // meanders in long slow curves as it falls.
                float a = phase + s * Mathf.Tau / strands + z * twist + 0.8f * Mathf.Sin(z * 0.23f + s * 2.1f);
                float rr = radius * (0.55f + 0.6f * (0.5f + 0.5f * Mathf.Sin(z * 0.37f + s * 1.7f + sway)));
                float wx = 0.32f * Mathf.Sin(z * 0.09f + sway) + 0.09f * Mathf.Sin(z * 0.41f + sway * 2f);
                float wy = 0.32f * Mathf.Cos(z * 0.07f + sway * 1.3f) + 0.09f * Mathf.Cos(z * 0.37f + sway * 3f);
                return new Vector3(x + 0.5f + rr * Mathf.Cos(a) + wx, z, y + 0.5f + rr * Mathf.Sin(a) + wy);
            }
            int steps = Math.Max(1, (int)MathF.Ceiling((z1 - z0) * VineSteps));
            for (int s = 0; s < strands; s++)
            {
                int ring0 = sv.Count;
                for (int k = 0; k <= steps; k++)
                {
                    float z = z0 + (z1 - z0) * k / steps;
                    var p = At(s, z);
                    var along = (At(s, z + 0.05f) - At(s, z - 0.05f)).Normalized();
                    var u = along.Cross(Vector3.Forward).Normalized();
                    var v = along.Cross(u);
                    for (int e = 0; e < 4; e++)
                    {
                        var n = e switch { 0 => u, 1 => v, 2 => -u, _ => -v };
                        sv.Add(p + n * thick);
                        sn.Add(n);
                    }
                    if (k == 0) continue;
                    int b = ring0 + (k - 1) * 4, t = ring0 + k * 4;
                    for (int e = 0; e < 4; e++)
                    {
                        int e2 = (e + 1) % 4;
                        si.Add(b + e); si.Add(t + e); si.Add(t + e2);
                        si.Add(b + e); si.Add(t + e2); si.Add(b + e2);
                    }
                }
                // Leaves: off the strand every few tenths of a level, each its own way, drooping a little.
                for (float z = MathF.Ceiling(z0 * 3) / 3f + 0.1f * s; z < z1 - 0.1f; z += strands == 1 ? 0.22f : 0.34f)
                {
                    int lz = (int)(z * 9);
                    float turn = Roll((uint)(100 + s * 31 + lz)) * Mathf.Tau, size = 0.28f + 0.2f * Roll((uint)(200 + s * 31 + lz));
                    var p = At(s, z);
                    var outward = new Vector3(Mathf.Cos(turn), -0.35f, Mathf.Sin(turn)).Normalized();
                    var side = new Vector3(-Mathf.Sin(turn), 0, Mathf.Cos(turn));
                    var tip = p + outward * size * 1.6f;
                    var mid = p + outward * size * 0.7f;
                    var normal = side.Cross(outward).Normalized();
                    var quad = new[] { p, mid + side * size * 0.45f, tip, mid - side * size * 0.45f };
                    foreach (var face in new[] { normal, -normal }) // both faces (the material culls back faces)
                    {
                        int b = lv.Count;
                        foreach (var q in quad) { lv.Add(q + face * 0.004f); ln.Add(face); }
                        if (face == normal) { li.Add(b); li.Add(b + 1); li.Add(b + 2); li.Add(b); li.Add(b + 2); li.Add(b + 3); }
                        else { li.Add(b); li.Add(b + 2); li.Add(b + 1); li.Add(b); li.Add(b + 3); li.Add(b + 2); }
                    }
                }
            }
        }
        var mesh = new ArrayMesh();
        void Surface(List<Vector3> v, List<Vector3> n, List<int> idx, Material m)
        {
            if (idx.Count == 0) return;
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = v.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = n.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, m);
        }
        Surface(sv, sn, si, _vineStem);
        Surface(lv, ln, li, _vineLeaf);
        return mesh;
    }

    private static void Fill(MultiMesh mm, List<Transform3D> list)
    {
        mm.InstanceCount = list.Count;
        for (int i = 0; i < list.Count; i++)
        {
            mm.SetInstanceTransform(i, list[i]);
            mm.SetInstanceCustomData(i, new Color(1, 1, 1));
        }
    }

    private ShaderMaterial Mat(Color albedo, bool instanced = true)
    {
        var m = new ShaderMaterial { Shader = _shader };
        m.SetShaderParameter("albedo", albedo);
        m.SetShaderParameter("tint_mix", 0.0f);
        m.SetShaderParameter("instanced", instanced);
        m.SetShaderParameter("object_id", (float)GameLooks.Construction);
        GameLooks.Styled(m);
        m.SetShaderParameter("cut_height", (float)(_drawnLevel + 1));
        _materials.Add(m);
        return m;
    }

    public override void _Process(double delta)
    {
        using var _viewTime = FrameTimes.Time(FrameTimes.Cover);
        if (_sim == null) return;
        int level = _world.ViewLevel;
        if (level != _drawnLevel)
        {
            _drawnLevel = level;
            foreach (var m in _materials) m.SetShaderParameter("cut_height", (float)(level + 1));
            foreach (var m in _floorSet.All) m.SetShaderParameter("cut_height", (float)(level + 1));
            foreach (var m in _roofMaterials) m.SetShaderParameter("cut_height", (float)(level + 1));
            // The station shader slices 0.95 over its cut; trims go with their roof, sliced just over level + 1.
            foreach (var m in _trimSet.All) m.SetShaderParameter("cut_height", level + 1.002f - 0.95f);
            foreach (var m in _dormerMats) m.SetShaderParameter("cut_height", level + 1.002f - 0.95f); // dormers go with their roof
            foreach (var (node, z0) in _vineChunks.Values) node.Visible = z0 <= level;
        }
        if (_sim.World.CoverRevision != _drawnCovers || Veil.Revision(_sim.World) != _drawnFound || BuilderLook.Signature(_sim) != _drawnLooks ||
            _sim.Constructions.DormerVersion != _drawnDormers || _sim.World.EdgeRevision != _drawnEdges)
        {
            Redraw();
            _drawnStairs = -1; // stairs follow the looks too
        }
        if (_sim.Constructions.Version != _drawnSites) RedrawGhosts();
        // Stairs follow tile changes, checked twice a second (only chunks with stairs are read).
        _now += delta;
        if (_sim.World.Revision != _drawnStairs && _now - _stairsCheckedAt > 0.5)
        {
            _stairsCheckedAt = _now;
            RedrawStairs();
        }
    }

    private void Redraw()
    {
        _drawnCovers = _sim.World.CoverRevision;
        _drawnFound = Veil.Revision(_sim.World);
        _drawnLooks = BuilderLook.Signature(_sim);
        _drawnDormers = _sim.Constructions.DormerVersion;
        _drawnEdges = _sim.World.EdgeRevision;
        var jetties = new List<(TilePos Cell, int Out)>();
        var floors = new Dictionary<(int, int), List<Transform3D>>();
        var roofs = new Dictionary<TilePos, int>();
        foreach (var (cell, cover) in _sim.World.AllCovers())
        {
            if (Veil.Hides(_sim.World, cell)) continue; // on an unvisited sky island
            int f = CoverInfo.Floor(cover), r = CoverInfo.Roof(cover);
            if (f > 0)
            {
                var key = (f, BuilderLook.At(_sim, cell.X, cell.Y));
                if (!floors.TryGetValue(key, out var list)) floors[key] = list = new List<Transform3D>();
                float turn = f == 1 ? 0 : (cell.X * 7 + cell.Y * 13) % 4 * Mathf.Pi / 2; // boards run one way; stones vary
                list.Add(new Transform3D(new Basis(Vector3.Up, turn), new Vector3(cell.X + 0.5f, cell.Z, cell.Y + 0.5f)));
            }
            if (r > 0) roofs[cell] = r;
            if (f > 0 && _sim.World.Get(cell) == TileType.Deck && Colony.Core.Orders.DeckSupport.JutsOut(_sim.World, cell) is var juts and >= 0) jetties.Add((cell, juts));
        }
        foreach (var mmi in _floors.Values) mmi.Multimesh.InstanceCount = 0;
        foreach (var (f, list) in floors)
        {
            if (!_floors.TryGetValue(f, out var mmi))
            {
                mmi = new MultiMeshInstance3D
                {
                    Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = FloorMesh(f.Item1, f.Item2) },
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                AddChild(mmi);
                _floors[f] = mmi;
            }
            var mm = mmi.Multimesh;
            mm.InstanceCount = list.Count;
            for (int i = 0; i < list.Count; i++)
            {
                mm.SetInstanceTransform(i, list[i]);
                mm.SetInstanceCustomData(i, new Color(1, 1, 1));
            }
        }
        _roofs.Mesh = RoofMesh(roofs);
        RoofTrims(roofs);
        DrawDormers(roofs);
        DrawJetties(jetties);
    }

    private void RedrawGhosts()
    {
        _drawnSites = _sim.Constructions.Version;
        var list = new List<Transform3D>();
        var stairs = new List<Transform3D>();
        foreach (var bp in _sim.Constructions.All)
        {
            if (bp.IsCover || bp.Kind == Colony.Core.Orders.StructureKind.Deck) // a deck: a plate at its own level
                list.Add(new Transform3D(Basis.Identity, new Vector3(bp.Target.X + 0.5f, bp.Target.Z + (bp.Kind == Colony.Core.Orders.StructureKind.Roof ? 1.03f : 0.03f), bp.Target.Y + 0.5f)));
            else if (bp.Kind == Colony.Core.Orders.StructureKind.Stair && TileInfo.GoesUp((TileType)bp.Material))
                stairs.Add(new Transform3D(Basis.Identity, new Vector3(bp.Target.X + 0.5f, bp.Target.Z, bp.Target.Y + 0.5f)));
        }
        var mm = _ghosts.Multimesh;
        mm.InstanceCount = list.Count;
        for (int i = 0; i < list.Count; i++) mm.SetInstanceTransform(i, list[i]);
        var sm = _stairGhosts.Multimesh;
        sm.InstanceCount = stairs.Count;
        for (int i = 0; i < stairs.Count; i++) sm.SetInstanceTransform(i, stairs[i]);
    }

    // ---- Floors ---------------------------------------------------------------------------------------------

    private readonly Dictionary<(int, int), Mesh> _floorMeshes = new();

    private Mesh FloorMesh(int floor, int look)
    {
        if (_floorMeshes.TryGetValue((floor, look), out var cached)) return cached;
        var mesh = StationBuilder.StillMesh(BuildingModels.Floor(floor, RaceLooks.Ids[look]), RaceLooks.Ids[look], _floorSet)!;
        _floorMeshes[(floor, look)] = mesh;
        return mesh;
    }
    // ---- Roofs ----------------------------------------------------------------------------------------------

    /// <summary>
    /// The roofed cells of each level as one height field per material: a vertex's height is the pitch times its
    /// distance in from the roof's edge (the smallest edge distance of the four cells round it, 0 beside an unroofed
    /// cell), on top of the cell's top. Each cell is two triangles over its four corners; flat-shaded.
    /// </summary>
    private ArrayMesh? RoofMesh(Dictionary<TilePos, int> roofs)
    {
        if (roofs.Count == 0) return null;
        var dist = RoofDistances(roofs, Abuts);
        int D(int x, int y, int z)
        {
            var c = new TilePos(x, y, z);
            return dist.TryGetValue(c, out int d) ? d : Abuts(roofs, c) ? AbutDistance : 0;
        }
        float H(int vx, int vy, int z)
        {
            int a = D(vx - 1, vy - 1, z), b = D(vx, vy - 1, z), c = D(vx - 1, vy, z), d = D(vx, vy, z);
            float h = Pitch * Math.Min(Math.Min(a, b), Math.Min(c, d));
            // Against an upper storey's wall a lean-to stops low, under the storey's windows.
            bool wall = a == AbutDistance || b == AbutDistance || c == AbutDistance || d == AbutDistance;
            return wall ? Math.Min(h, LeanToTop) : h;
        }
        return RoofSurfaces(roofs, H);
    }

    // A roof beside an upper storey (a smaller storey added on top) leans against its wall rather than sloping down to it.
    private const int AbutDistance = 99;
    private const float LeanToTop = Pitch * 1.25f;

    /// <summary>An unroofed cell beside a roof whose level above is an upper storey's floor (a deck or stair): the roof leans
    /// against that storey's wall, with no eave there.</summary>
    private bool Abuts(Dictionary<TilePos, int> roofs, TilePos c)
    {
        if (roofs.ContainsKey(c)) return false;
        var w = _sim.World;
        var up = c.Offset(0, 0, 1);
        return w.InBounds(up) && (w.Get(up) == TileType.Deck || TileInfo.IsStair(w.Get(up)));
    }

    /// <summary>Distance of each roofed cell from the roof's edge (1 = on the edge), by flood from the outside; a side
    /// against an upper storey (<paramref name="abuts"/>) is no edge.</summary>
    private static Dictionary<TilePos, int> RoofDistances(Dictionary<TilePos, int> roofs, Func<Dictionary<TilePos, int>, TilePos, bool> abuts)
    {
        var dist = new Dictionary<TilePos, int>();
        var queue = new Queue<TilePos>();
        bool Open(TilePos n) => !roofs.ContainsKey(n) && !abuts(roofs, n);
        foreach (var c in roofs.Keys)
        {
            bool edge = Open(c.Offset(1, 0, 0)) || Open(c.Offset(-1, 0, 0)) || Open(c.Offset(0, 1, 0)) || Open(c.Offset(0, -1, 0));
            if (!edge) continue;
            dist[c] = 1;
            queue.Enqueue(c);
        }
        while (queue.TryDequeue(out var c))
            foreach (var n in new[] { c.Offset(1, 0, 0), c.Offset(-1, 0, 0), c.Offset(0, 1, 0), c.Offset(0, -1, 0) })
                if (roofs.ContainsKey(n) && !dist.ContainsKey(n))
                {
                    dist[n] = dist[c] + 1;
                    queue.Enqueue(n);
                }
        return dist;
    }

    private ArrayMesh RoofSurfaces(Dictionary<TilePos, int> roofs, Func<int, int, int, float> H)
    {
        var byMat = new Dictionary<(int, int), (List<Vector3> V, List<Vector3> N)>();
        // Per vertex, the cell it roofs: its level (UV.x) and centre (UV2), so the building reveal lifts whole cells.
        var uvs = new Dictionary<(int, int), (List<Vector2> Level, List<Vector2> Centre)>();
        foreach (var (c, roof) in roofs)
        {
            var m = (roof, BuilderLook.At(_sim, c.X, c.Y));
            if (!byMat.TryGetValue(m, out var lists))
            {
                byMat[m] = lists = (new List<Vector3>(), new List<Vector3>());
                uvs[m] = (new List<Vector2>(), new List<Vector2>());
            }
            var (level, centre) = uvs[m];
            for (int i = 0; i < 6; i++)
            {
                level.Add(new Vector2(c.Z, 0));
                centre.Add(new Vector2(c.X + 0.5f, c.Y + 0.5f));
            }
            float top = c.Z + 1.02f;
            var v00 = new Vector3(c.X, top + H(c.X, c.Y, c.Z), c.Y);
            var v10 = new Vector3(c.X + 1, top + H(c.X + 1, c.Y, c.Z), c.Y);
            var v11 = new Vector3(c.X + 1, top + H(c.X + 1, c.Y + 1, c.Z), c.Y + 1);
            var v01 = new Vector3(c.X, top + H(c.X, c.Y + 1, c.Z), c.Y + 1);
            // Split along the diagonal that keeps the ridge sharp.
            bool flip = Math.Abs(v00.Y - v11.Y) > Math.Abs(v10.Y - v01.Y);
            if (flip)
            {
                Tri(lists, v00, v10, v01);
                Tri(lists, v10, v11, v01);
            }
            else
            {
                Tri(lists, v00, v10, v11);
                Tri(lists, v00, v11, v01);
            }
        }
        var mesh = new ArrayMesh();
        foreach (var (m, (v, n)) in byMat)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = v.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = n.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = uvs[m].Level.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV2] = uvs[m].Centre.ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, RoofMaterial(m.Item1, m.Item2));
        }
        return mesh;
    }

    private static void Tri((List<Vector3> V, List<Vector3> N) lists, Vector3 a, Vector3 b, Vector3 c)
    {
        var n = (c - a).Cross(b - a).Normalized();
        if (n.Y < 0)
        {
            (b, c) = (c, b);
            n = -n;
        }
        lists.V.Add(a);
        lists.V.Add(b);
        lists.V.Add(c);
        for (int i = 0; i < 3; i++) lists.N.Add(n);
    }


    private readonly Dictionary<(int, int), Material> _roofMats = new();
    private Shader? _roofShader;

    /// <summary>
    /// Thatch in fine close courses, shingle and slate in rows, clay tiles in fewer, rounder ones; laid in the race's way
    /// (roof.gdshader's style): dwarves in heavy courses banded every fourth, aliens in smooth panels with lit seams,
    /// kaijin in straight columns of round tiles.
    /// </summary>
    private Material RoofMaterial(int roof, int look)
    {
        if (_roofMats.TryGetValue((roof, look), out var m)) return m;
        _roofShader ??= GameLooks.Shader("res://shaders/roof.gdshader");
        var mat = new ShaderMaterial { Shader = _roofShader };
        mat.SetShaderParameter("albedo", Rgb(RoofMaterials.All[roof].Color));
        mat.SetShaderParameter("course", roof switch { 1 => 11f, 4 => 5f, _ => 7f });
        mat.SetShaderParameter("joints", roof switch { 1 => 9f, 3 => 2.5f, 4 => 3.5f, _ => 3f });
        mat.SetShaderParameter("style", look);
        mat.SetShaderParameter("seam", StationData.Slot(RaceLooks.Ids[look], "rune").Color);
        mat.SetShaderParameter("band", StationData.Slot(RaceLooks.Ids[look], "darkwood").Color);
        mat.SetShaderParameter("cut_height", (float)(_drawnLevel + 1));
        GameLooks.Styled(mat);
        _roofMaterials.Add(mat);
        _roofMats[(roof, look)] = mat;
        return mat;
    }

    // ---- Roof trims: the race's eave boards, corner ornaments and ridge finials ----------------------------

    private const int EavePiece = 0, CornerPiece = 1, FinialPiece = 2;

    /// <summary>
    /// The trims round every roof: a board along each side of a roofed cell with no roof beyond it, an ornament at each
    /// outer corner, and a finial at each end of a roof's ridge (its highest corners: the first and last of them, per
    /// roof, a roof being the roofed cells joined side to side on a level).
    /// </summary>
    private void RoofTrims(Dictionary<TilePos, int> roofs)
    {
        var lists = new Dictionary<(int, int), List<Transform3D>>();
        void Put(int piece, int look, Transform3D t)
        {
            if (!lists.TryGetValue((piece, look), out var list)) lists[(piece, look)] = list = new List<Transform3D>();
            list.Add(t);
        }
        // Distance in from the edge, as the roof's height field has it.
        var dist = RoofDistances(roofs, Abuts);
        int D(TilePos p) => dist.TryGetValue(p, out int d) ? d : 0;
        var seen = new HashSet<TilePos>();
        foreach (var c in roofs.Keys)
        {
            int look = BuilderLook.At(_sim, c.X, c.Y);
            float top = c.Z + 1.02f;
            // Sides: (neighbour offset, rotation turning +Z outward, the side's middle).
            // Eaves where the roof ends, not where it leans against an upper storey.
            bool Open(TilePos q) => !roofs.ContainsKey(q) && !Abuts(roofs, q);
            bool w = Open(c.Offset(-1, 0, 0)), e = Open(c.Offset(1, 0, 0));
            bool s = Open(c.Offset(0, -1, 0)), n = Open(c.Offset(0, 1, 0));
            if (s) Put(EavePiece, look, new Transform3D(new Basis(Vector3.Up, Mathf.Pi), new Vector3(c.X + 0.5f, top, c.Y)));
            if (n) Put(EavePiece, look, new Transform3D(Basis.Identity, new Vector3(c.X + 0.5f, top, c.Y + 1)));
            if (w) Put(EavePiece, look, new Transform3D(new Basis(Vector3.Up, -Mathf.Pi / 2), new Vector3(c.X, top, c.Y + 0.5f)));
            if (e) Put(EavePiece, look, new Transform3D(new Basis(Vector3.Up, Mathf.Pi / 2), new Vector3(c.X + 1, top, c.Y + 0.5f)));
            // Outer corners: the ornament's +X +Z turned to face out along the corner's diagonal.
            if (n && e) Put(CornerPiece, look, new Transform3D(Basis.Identity, new Vector3(c.X + 1, top, c.Y + 1)));
            if (n && w) Put(CornerPiece, look, new Transform3D(new Basis(Vector3.Up, -Mathf.Pi / 2), new Vector3(c.X, top, c.Y + 1)));
            if (s && w) Put(CornerPiece, look, new Transform3D(new Basis(Vector3.Up, Mathf.Pi), new Vector3(c.X, top, c.Y)));
            if (s && e) Put(CornerPiece, look, new Transform3D(new Basis(Vector3.Up, Mathf.Pi / 2), new Vector3(c.X + 1, top, c.Y)));

            // Each roof once: its ridge's two ends.
            if (!seen.Add(c)) continue;
            var cells = new List<TilePos> { c };
            for (int i = 0; i < cells.Count; i++)
                foreach (var nb in new[] { cells[i].Offset(1, 0, 0), cells[i].Offset(-1, 0, 0), cells[i].Offset(0, 1, 0), cells[i].Offset(0, -1, 0) })
                    if (roofs.ContainsKey(nb) && seen.Add(nb)) cells.Add(nb);
            // A lean-to against an upper storey has no ridge of its own.
            if (cells.Exists(q => Abuts(roofs, q.Offset(1, 0, 0)) || Abuts(roofs, q.Offset(-1, 0, 0)) || Abuts(roofs, q.Offset(0, 1, 0)) || Abuts(roofs, q.Offset(0, -1, 0)))) continue;
            // A corner's height is the pitch times the least distance of the four cells round it.
            float best = 0;
            var peaks = new List<(int X, int Y)>();
            foreach (var cell in cells)
                for (int dy = 0; dy <= 1; dy++)
                for (int dx = 0; dx <= 1; dx++)
                {
                    int vx = cell.X + dx, vy = cell.Y + dy, z = cell.Z;
                    int h = Math.Min(Math.Min(D(new TilePos(vx - 1, vy - 1, z)), D(new TilePos(vx, vy - 1, z))), Math.Min(D(new TilePos(vx - 1, vy, z)), D(new TilePos(vx, vy, z))));
                    if (h <= 0 || h < best) continue;
                    if (h > best) { best = h; peaks.Clear(); }
                    if (!peaks.Contains((vx, vy))) peaks.Add((vx, vy));
                }
            if (peaks.Count == 0) continue;
            peaks.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
            float y = c.Z + 1.02f + Pitch * best;
            Put(FinialPiece, look, new Transform3D(Basis.Identity, new Vector3(peaks[0].X, y, peaks[0].Y)));
            if (peaks.Count > 1) Put(FinialPiece, look, new Transform3D(Basis.Identity, new Vector3(peaks[^1].X, y, peaks[^1].Y)));
        }
        foreach (var mmi in _trims.Values) mmi.Multimesh.InstanceCount = 0;
        foreach (var ((piece, look), list) in lists)
        {
            if (!_trims.TryGetValue((piece, look), out var mmi))
            {
                string id = RaceLooks.Ids[look];
                var tree = piece == EavePiece ? BuildingModels.Eave(id) : piece == CornerPiece ? BuildingModels.Corner(id) : BuildingModels.Finial(id);
                mmi = new MultiMeshInstance3D
                {
                    Multimesh = new MultiMesh
                    {
                        TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                        Mesh = StationBuilder.StillMesh(tree, id, _trimSet),
                    },
                };
                AddChild(mmi);
                _trims[(piece, look)] = mmi;
            }
            var mm = mmi.Multimesh;
            mm.InstanceCount = list.Count;
            for (int i = 0; i < list.Count; i++) mm.SetInstanceTransform(i, list[i]);
        }
    }

    // ---- Dormers and jetties ----------------------------------------------------------------------------------

    private long _drawnDormers = -1, _drawnEdges = -1;
    // Dormers are sliced with their roof (like the trims); the jetty's timbers with the floor they carry.
    private readonly List<ShaderMaterial> _dormerMats = new();
    private readonly Dictionary<int, MultiMeshInstance3D> _dormers = new();
    private MultiMeshInstance3D? _joists, _rims, _braces;

    /// <summary>Godot's turn about Up that points a piece's +Z along a sim direction (0..3: +x, +y, -x, -y).</summary>
    private static float Turn(int dir) => dir switch { 0 => Mathf.Pi / 2, 1 => 0, 2 => -Mathf.Pi / 2, _ => Mathf.Pi };

    private ShaderMaterial DormerMat(Color c)
    {
        var m = Mat(c);
        m.SetShaderParameter("cut_height", _drawnLevel + 1.002f - 0.95f);
        _dormerMats.Add(m);
        return m;
    }

    /// <summary>A dormer: a little timber-framed box with a glazed window, standing out of the slope, under a gabled cap of
    /// the roof's own material; +Z faces out over the eave, origin on the cell's centre at the height of its lower edge.</summary>
    private Mesh DormerMesh(int roof)
    {
        var body = DormerMat(new Color(0.80f, 0.74f, 0.62f));
        var frame = DormerMat(new Color(0.33f, 0.22f, 0.13f));
        var glass = DormerMat(new Color(0.22f, 0.34f, 0.48f));
        var cap = DormerMat(Rgb(RoofMaterials.All[roof].Color).Darkened(0.12f));
        var p = new Parts();
        p.Add(Box(0.5f, 0.62f, 0.62f), 0, 0.25f, 0.08f, body);                              // the body, its back sunk in the slope
        p.Add(Box(0.25f, 0.25f, 0.6f), At(0, 0.56f, 0.08f, 0, 0, Mathf.Pi / 4), body);        // the gable's triangle
        p.Add(Box(0.36f, 0.34f, 0.03f), 0, 0.3f, 0.395f, frame);                             // window frame
        p.Add(Box(0.28f, 0.26f, 0.04f), 0, 0.3f, 0.40f, glass);                              // glazing
        p.Add(Box(0.03f, 0.26f, 0.045f), 0, 0.3f, 0.402f, frame);                            // mullion
        p.Add(Box(0.4f, 0.05f, 0.78f), At(-0.15f, 0.64f, 0.1f, 0, 0, 0.6f), cap);            // the cap's two slopes
        p.Add(Box(0.4f, 0.05f, 0.78f), At(0.15f, 0.64f, 0.1f, 0, 0, -0.6f), cap);
        return Compose(p);
    }

    /// <summary>
    /// A dormer on each roofed cell that has one, facing its nearest eave (the side whose neighbour is least far in from
    /// the roof's edge), set into the slope at the cell's outer half.
    /// </summary>
    private void DrawDormers(Dictionary<TilePos, int> roofs)
    {
        var lists = new Dictionary<int, List<Transform3D>>();
        if (_sim.Constructions.Dormers.Count > 0 && roofs.Count > 0)
        {
            var dist = RoofDistances(roofs, Abuts);
            int D(TilePos c) => dist.TryGetValue(c, out int d) ? d : Abuts(roofs, c) ? AbutDistance : 0;
            foreach (var c in _sim.Constructions.Dormers)
            {
                if (!roofs.TryGetValue(c, out int roof) || Veil.Hides(_sim.World, c)) continue;
                int best = -1, bestD = int.MaxValue;
                for (int dir = 0; dir < 4; dir++)
                {
                    var (dx, dy) = Colony.Core.Orders.DeckSupport.Dir(dir);
                    int d = D(c.Offset(dx, dy, 0));
                    if (d < bestD) { bestD = d; best = dir; }
                }
                if (best < 0 || bestD >= D(c)) continue; // on the ridge: no slope to stand out of
                float baseY = c.Z + 1.02f + Pitch * (D(c) - 1);
                if (!lists.TryGetValue(roof, out var list)) lists[roof] = list = new List<Transform3D>();
                list.Add(new Transform3D(new Basis(Vector3.Up, Turn(best)), new Vector3(c.X + 0.5f, baseY, c.Y + 0.5f)));
            }
        }
        foreach (var mmi in _dormers.Values) mmi.Multimesh.InstanceCount = 0;
        foreach (var (roof, list) in lists)
        {
            if (!_dormers.TryGetValue(roof, out var mmi))
            {
                mmi = new MultiMeshInstance3D
                {
                    Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = DormerMesh(roof) },
                };
                AddChild(mmi);
                _dormers[roof] = mmi;
            }
            Fill(mmi.Multimesh, list);
        }
    }

    /// <summary>
    /// The timbers under a storey jutting out past the one below (<see cref="Colony.Core.Orders.DeckSupport.JutsOut"/>):
    /// two joists under each jutting cell running out, their ends showing; a beam along the jetty's outer edge; and over
    /// the wall below, a corbel and a brace up under each joist.
    /// </summary>
    private void DrawJetties(List<(TilePos Cell, int Out)> jetties)
    {
        var w = _sim.World;
        var joists = new List<Transform3D>();
        var rims = new List<Transform3D>();
        var braces = new List<Transform3D>();
        foreach (var (c, dir) in jetties)
        {
            if (Veil.Hides(w, c)) continue;
            var t = new Transform3D(new Basis(Vector3.Up, Turn(dir)), new Vector3(c.X + 0.5f, c.Z, c.Y + 0.5f));
            joists.Add(t);
            var (dx, dy) = Colony.Core.Orders.DeckSupport.Dir(dir);
            if (w.InBounds(c.Offset(dx, dy, 0)) && w.Get(c.Offset(dx, dy, 0)) != TileType.Deck) rims.Add(t);
            // The wall of the storey below on the cell's inner side: the jetty's first cell rests on it.
            var b = c.Offset(0, 0, -1);
            var (owner, side) = dx > 0 ? (b.Offset(-1, 0, 0), EdgeInfo.East) : dx < 0 ? (b, EdgeInfo.East) : dy > 0 ? (b.Offset(0, -1, 0), EdgeInfo.North) : (b, EdgeInfo.North);
            if (w.InBounds(owner) && EdgeInfo.Kind(w.Edge(owner, side)) != EdgeKind.None) braces.Add(t);
        }
        if (_joists == null)
        {
            var wood = Mat(new Color(0.34f, 0.22f, 0.13f));
            var dark = Mat(new Color(0.26f, 0.17f, 0.10f));
            MultiMeshInstance3D Make(Mesh mesh)
            {
                var mmi = new MultiMeshInstance3D { Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh } };
                AddChild(mmi);
                return mmi;
            }
            var j = new Parts();
            j.Add(Box(0.1f, 0.14f, 1.06f), -0.28f, -0.07f, 0.03f, wood);
            j.Add(Box(0.1f, 0.14f, 1.06f), 0.28f, -0.07f, 0.03f, wood);
            _joists = Make(Compose(j));
            var r = new Parts();
            r.Add(Box(1.0f, 0.17f, 0.08f), 0, -0.085f, 0.5f, dark);                            // the bressummer along the jetty's edge
            _rims = Make(Compose(r));
            var br = new Parts();
            foreach (float x in new[] { -0.28f, 0.28f })
            {
                br.Add(Box(0.08f, 0.08f, 0.82f), At(x, -0.45f, -0.22f, -0.84f), wood);          // the brace, from low on the wall up under the joist
                br.Add(Box(0.16f, 0.22f, 0.16f), x, -0.25f, -0.42f, dark);                        // the corbel at the wall's head
            }
            _braces = Make(Compose(br));
        }
        Fill(_joists.Multimesh, joists);
        Fill(_rims!.Multimesh, rims);
        Fill(_braces!.Multimesh, braces);
    }
}
