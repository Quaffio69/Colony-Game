using System;
using System.Collections.Generic;
using Colony.Core;
using Colony.Core.World;
using Godot;
using static ColonyGame.MeshKit;

namespace ColonyGame;

/// <summary>
/// Draws floors and roofs (<see cref="CoverInfo"/>). Floors are patterned plates on the ground (plank boards, flagstones
/// in grout, two-tone tiles), instanced per material. Roofs are a height field over each level's roofed cells: every
/// vertex rises with its distance (in cells) from the roof's edge, so any outline gets sloping sides and a ridge (hip
/// roofs) on its own; one mesh per material, rebuilt when coverings change. Roofs sit above their cell (from its top),
/// so looking into a home at its own level slices them away. Blueprints show as translucent plates.
/// </summary>
public partial class CoverView : Node3D
{
    private const float Pitch = 0.45f; // rise per cell in from the eaves

    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private Shader _shader = null!;
    // Floor plates and stair flights: sliced at the view level itself, so an upper storey's floor (at the top of the viewed
    // level) doesn't lid the storey being looked into. Roofs: at the level above (they sit over their cell).
    private readonly List<ShaderMaterial> _materials = new();
    private readonly List<ShaderMaterial> _roofMaterials = new();
    private readonly Dictionary<int, MultiMeshInstance3D> _floors = new();
    private MeshInstance3D _roofs = null!;
    private MultiMeshInstance3D _ghosts = null!;
    private long _drawnCovers = -1;
    private int _drawnSites = -1, _drawnLevel = int.MinValue, _drawnFound = -1;

    public void Initialize(ColonySim sim, WorldView world)
    {
        _sim = sim;
        _world = world;
        _shader = GameLooks.Shader("res://shaders/flora.gdshader");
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
        _stairs = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true },
        };
        AddChild(_stairs);
    }

    // ---- Stairs: a flight of steps in every stair cell that leads up (a down stair is the top of the flight below) ----

    private MultiMeshInstance3D _stairs = null!, _stairGhosts = null!;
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

    // Stair (and vine) cells per chunk, rescanned only when the chunk changes: a vine a hundred levels long runs through
    // half a dozen chunks, and rereading every one each time anything in the world changed cost a frame.
    private int[] _stairVersions = Array.Empty<int>();
    private List<(TilePos Cell, TileType Type)>[] _stairCells = Array.Empty<List<(TilePos, TileType)>>();

    private void RedrawStairs()
    {
        _drawnStairs = _sim.World.Revision;
        var mm = _stairs.Multimesh;
        if (mm.Mesh == null)
        {
            var wood = new Color(0.62f, 0.46f, 0.3f);
            mm.Mesh = Flight(Mat(wood), Mat(wood.Darkened(0.25f)));
            var green = new Color(0.30f, 0.52f, 0.22f);
            _vineStem = Mat(new Color(0.22f, 0.32f, 0.13f), instanced: false);
            _vineLeaf = Mat(new Color(0.36f, 0.6f, 0.25f), instanced: false);
        }
        var chunks = _sim.World.Chunks;
        if (_stairVersions.Length != chunks.Count)
        {
            _stairVersions = new int[chunks.Count];
            Array.Fill(_stairVersions, -1);
            _stairCells = new List<(TilePos, TileType)>[chunks.Count];
        }
        var list = new List<Transform3D>();
        var vines = new List<TilePos>();
        var vineChunks = new HashSet<int>();
        for (int i = 0; i < chunks.Count; i++)
        {
            var ch = chunks[i];
            if (ch.StairCount == 0) { _stairCells[i] = null!; _stairVersions[i] = -1; continue; }
            bool changed = _stairVersions[i] != ch.Version || _stairCells[i] == null;
            if (changed)
            {
                var cells = _stairCells[i] ??= new List<(TilePos, TileType)>();
                cells.Clear();
                var o = ch.Origin;
                for (int lz = 0; lz < Chunk.Size; lz++)
                for (int ly = 0; ly < Chunk.Size; ly++)
                for (int lx = 0; lx < Chunk.Size; lx++)
                {
                    var t = ch.Get(lx, ly, lz);
                    if (TileInfo.IsStair(t)) cells.Add((new TilePos(o.X + lx, o.Y + ly, o.Z + lz), t));
                }
                _stairVersions[i] = ch.Version;
            }
            vines.Clear();
            foreach (var (cell, type) in _stairCells[i])
                if (type == TileType.Vine) vines.Add(cell);
                else if (TileInfo.GoesUp(type))
                    list.Add(new Transform3D(Basis.Identity, new Vector3(cell.X + 0.5f, cell.Z, cell.Y + 0.5f)));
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
        Fill(mm, list);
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
        m.SetShaderParameter("cut_height", (float)_drawnLevel);
        _materials.Add(m);
        return m;
    }

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        int level = _world.ViewLevel;
        if (level != _drawnLevel)
        {
            _drawnLevel = level;
            foreach (var m in _materials) m.SetShaderParameter("cut_height", (float)level);
            foreach (var m in _roofMaterials) m.SetShaderParameter("cut_height", (float)(level + 1));
            foreach (var (node, z0) in _vineChunks.Values) node.Visible = z0 <= level;
        }
        if (_sim.World.CoverRevision != _drawnCovers || Veil.Revision(_sim.World) != _drawnFound) Redraw();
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
        var floors = new Dictionary<int, List<Transform3D>>();
        var roofs = new Dictionary<TilePos, int>();
        foreach (var (cell, cover) in _sim.World.AllCovers())
        {
            if (Veil.Hides(_sim.World, cell)) continue; // on an unvisited sky island
            int f = CoverInfo.Floor(cover), r = CoverInfo.Roof(cover);
            if (f > 0)
            {
                if (!floors.TryGetValue(f, out var list)) floors[f] = list = new List<Transform3D>();
                float turn = f == 1 ? 0 : (cell.X * 7 + cell.Y * 13) % 4 * Mathf.Pi / 2; // boards run one way; stones vary
                list.Add(new Transform3D(new Basis(Vector3.Up, turn), new Vector3(cell.X + 0.5f, cell.Z, cell.Y + 0.5f)));
            }
            if (r > 0) roofs[cell] = r;
        }
        foreach (var mmi in _floors.Values) mmi.Multimesh.InstanceCount = 0;
        foreach (var (f, list) in floors)
        {
            if (!_floors.TryGetValue(f, out var mmi))
            {
                mmi = new MultiMeshInstance3D
                {
                    Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = FloorMesh(f) },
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

    private readonly Dictionary<int, Mesh> _floorMeshes = new();

    private Mesh FloorMesh(int floor)
    {
        if (_floorMeshes.TryGetValue(floor, out var cached)) return cached;
        var c = Rgb(FloorMaterials.All[floor].Color);
        var main = Mat(c);
        var p = new Parts();
        switch (floor)
        {
            case 1: // boards with seams
                p.Add(Box(1f, 0.02f, 1f), 0, 0.01f, 0, Mat(c.Darkened(0.45f)));
                for (int i = 0; i < 5; i++)
                {
                    float shade = (i * 37 % 5) * 0.04f;
                    p.Add(Box(0.185f, 0.035f, 1f), -0.4f + i * 0.2f, 0.018f, 0, i % 2 == 0 ? main : Mat(c.Darkened(0.08f + shade)));
                }
                break;
            case 2: // flagstones in grout
                p.Add(Box(1f, 0.02f, 1f), 0, 0.01f, 0, Mat(c.Darkened(0.4f)));
                foreach (var (x, z, w, d) in new[] { (-0.24f, -0.27f, 0.47f, 0.42f), (0.26f, -0.2f, 0.44f, 0.56f), (-0.27f, 0.24f, 0.42f, 0.48f), (0.24f, 0.31f, 0.48f, 0.34f) })
                    p.Add(Box(w, 0.035f, d), x, 0.018f, z, (int)(x * 10 + z * 7) % 2 == 0 ? main : Mat(c.Lightened(0.08f)));
                break;
            default: // two-tone tiles
                p.Add(Box(1f, 0.02f, 1f), 0, 0.01f, 0, Mat(new Color(0.85f, 0.82f, 0.75f)));
                var light = Mat(c.Lightened(0.35f));
                for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                    p.Add(Box(0.23f, 0.035f, 0.23f), -0.375f + i * 0.25f, 0.018f, -0.375f + j * 0.25f, (i + j) % 2 == 0 ? main : light);
                break;
        }
        var mesh = Compose(p);
        _floorMeshes[floor] = mesh;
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
        // Distance of each roofed cell from the roof's edge (1 = on the edge), by flood from the outside.
        var dist = new Dictionary<TilePos, int>();
        var queue = new Queue<TilePos>();
        foreach (var c in roofs.Keys)
        {
            bool edge = !roofs.ContainsKey(c.Offset(1, 0, 0)) || !roofs.ContainsKey(c.Offset(-1, 0, 0)) ||
                        !roofs.ContainsKey(c.Offset(0, 1, 0)) || !roofs.ContainsKey(c.Offset(0, -1, 0));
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
        int D(int x, int y, int z) => dist.TryGetValue(new TilePos(x, y, z), out int d) ? d : 0;
        float H(int vx, int vy, int z) => Pitch * Math.Min(Math.Min(D(vx - 1, vy - 1, z), D(vx, vy - 1, z)), Math.Min(D(vx - 1, vy, z), D(vx, vy, z)));

        var byMat = new Dictionary<int, (List<Vector3> V, List<Vector3> N)>();
        // Per vertex, the cell it roofs: its level (UV.x) and centre (UV2), so the building reveal lifts whole cells.
        var uvs = new Dictionary<int, (List<Vector2> Level, List<Vector2> Centre)>();
        foreach (var (c, m) in roofs)
        {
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
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, RoofMaterial(m));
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


    private readonly Dictionary<int, Material> _roofMats = new();
    private Shader? _roofShader;

    /// <summary>Thatch in fine close courses, shingle and slate in rows, clay tiles in fewer, rounder ones.</summary>
    private Material RoofMaterial(int roof)
    {
        if (_roofMats.TryGetValue(roof, out var m)) return m;
        _roofShader ??= GameLooks.Shader("res://shaders/roof.gdshader");
        var mat = new ShaderMaterial { Shader = _roofShader };
        mat.SetShaderParameter("albedo", Rgb(RoofMaterials.All[roof].Color));
        mat.SetShaderParameter("course", roof switch { 1 => 11f, 4 => 5f, _ => 7f });
        mat.SetShaderParameter("joints", roof switch { 1 => 9f, 3 => 2.5f, 4 => 3.5f, _ => 3f });
        mat.SetShaderParameter("cut_height", (float)(_drawnLevel + 1));
        GameLooks.Styled(mat);
        _roofMaterials.Add(mat);
        _roofMats[roof] = mat;
        return mat;
    }
}
