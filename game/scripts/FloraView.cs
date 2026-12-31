using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colony.Core;
using Colony.Core.Nature;
using Godot;

namespace ColonyGame;

/// <summary>
/// Draws trees and surface plants as instanced low-poly stand-ins. Per <see cref="Flora"/> region:
/// <list type="bullet">
/// <item>one MultiMesh per plant kind with a detailed mesh, shown only near the camera;</item>
/// <item>one MultiMesh per tree kind of its far silhouette (a few dozen triangles, shaped like the tree), shown at a distance;</item>
/// <item>the same silhouettes again, shadows only, casting for every tree once zoomed out (<see cref="ShadowProxies"/>).</item>
/// </list>
/// Regions rebuild only when their flora version changes, within a per-frame time budget. The view-level
/// slice is a shader cut (no rebuild on level change).
/// </summary>
public partial class FloraView : Node3D
{
    private const float NearTreeRange = 320f, StyledTreeRange = 200f;
    /// <summary>Full-detail trees within this distance of the camera, markers beyond (the styled look's trees are heavier).</summary>
    private float _treeRange = NearTreeRange;
    private bool _detail = true, _shadowProxies;
    private enum Part { Plant, Tree, Marker, Shadow }
    private readonly List<(MultiMeshInstance3D Node, Part Part, int Kind)> _ranged = new();
    private const float NearPlantRange = 180f;
    private const double BuildBudgetMs = 4;

    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private Flora _flora = null!;
    private readonly Mesh[] _meshes = new Mesh[PlantInfo.KindCount];
    /// <summary>The aliens' own crops (quillgrass, spiceleaf, lumen moss, silkreed, sugarpods), drawn on their colonies' farm plots.</summary>
    private readonly Mesh?[] _alienMeshes = new Mesh?[PlantInfo.KindCount];
    private long _raceSignature = -1;
    /// <summary>The far LOD per tree kind (<see cref="FarTrees"/>).</summary>
    private readonly Mesh?[] _farMeshes = new Mesh?[PlantInfo.KindCount];
    private Shader _shader = null!;
    private readonly List<ShaderMaterial> _materials = new();
    private Node3D?[] _regionNodes = [];
    private int[] _builtVersions = [];
    private int _appliedLevel = int.MinValue;

    public void Initialize(ColonySim sim, WorldView world)
    {
        _sim = sim;
        _world = world;
        AddToGroup(GameLooks.SweepSkip); // thousands of plant nodes, materials set as they are built
        _flora = sim.Flora;
        _shader = GameLooks.Shader("res://shaders/flora.gdshader");
        BuildMeshes();
        int regions = _flora.RegionsX * _flora.RegionsY;
        _regionNodes = new Node3D?[regions];
        _builtVersions = new int[regions];
        Array.Fill(_builtVersions, -1);
        sim.World.ChunkRevealed += OnRevealed;
        sim.World.IslandFound += OnIslandFound;
        sim.World.ShowAllChanged += OnShowAll;
        sim.World.FogChanged += OnFogChanged;
        sim.Exploration.Explored += OnExplored;
    }

    /// <summary>Land explored under the viewer's fog of war: the region over it rebuilds, so its woods appear.</summary>
    private void OnExplored(int faction, int cx, int cy)
    {
        if (_sim!.World.Fog?.Faction != faction) return;
        int rx = (cx << Colony.Core.Exploration.Shift) >> Flora.RegionShift, ry = (cy << Colony.Core.Exploration.Shift) >> Flora.RegionShift;
        if (rx < _flora.RegionsX && ry < _flora.RegionsY) _builtVersions[ry * _flora.RegionsX + rx] = -1;
    }

    /// <summary>The fog of war came, went or changed hands (and "Reveal everything" with it): every region rebuilds.</summary>
    private void OnFogChanged() => Array.Fill(_builtVersions, -1);

    /// <summary>A cavern breached: rebuild the regions over the revealed chunk, so its plants appear.</summary>
    private void OnRevealed(int chunkIndex)
    {
        var o = _sim!.World.Chunks[chunkIndex].Origin;
        int rx = o.X >> Flora.RegionShift, ry = o.Y >> Flora.RegionShift;
        if (rx < _flora.RegionsX && ry < _flora.RegionsY) _builtVersions[ry * _flora.RegionsX + rx] = -1;
    }

    /// <summary>A sky island visited: rebuild the regions over it, so its woods appear.</summary>
    private void OnIslandFound(int island)
    {
        foreach (int ci in _sim!.World.IslandChunks(island)) OnRevealed(ci);
    }

    /// <summary>Dev "Reveal everything" turned on or off: the regions over caverns and unvisited islands rebuild.</summary>
    private void OnShowAll()
    {
        if (_sim!.World.Fog != null) { OnFogChanged(); return; }
        foreach (int ci in _sim!.World.ShowAllChunks()) OnRevealed(ci);
    }

    public override void _ExitTree()
    {
        if (_sim != null) { _sim.World.ChunkRevealed -= OnRevealed; _sim.World.IslandFound -= OnIslandFound; _sim.World.ShowAllChanged -= OnShowAll; _sim.World.FogChanged -= OnFogChanged; _sim.Exploration.Explored -= OnExplored; }
    }

    public override void _Process(double delta)
    {
        using var _viewTime = FrameTimes.Time(FrameTimes.Flora);
        if (_sim == null) return;

        if (_world.ViewLevel != _appliedLevel)
        {
            _appliedLevel = _world.ViewLevel;
            foreach (var m in _materials) m.SetShaderParameter("cut_height", (float)(_appliedLevel + 1));
            _skyNodes.RemoveAll(n => !IsInstanceValid(n) || n.IsQueuedForDeletion());
            bool sky = SkyShown;
            foreach (var n in _skyNodes) n.Visible = sky;
        }

        // A colony changed side (dev mode): its farm plots redraw in the other people's crops.
        long races = RaceLooks.Signature(_sim);
        if (races != _raceSignature)
        {
            if (_raceSignature != -1) Array.Fill(_builtVersions, -1);
            _raceSignature = races;
        }

        // Regions out of reach go (beyond a margin, so panning back and forth doesn't rebuild them).
        var (center, reach) = Reach();
        float keep = reach > 0 ? reach + 2 * Flora.RegionSize : -1f; // no reach (zoomed out): none kept
        _drop.Clear();
        foreach (int r in _built)
        {
            int rx = r % _flora.RegionsX, ry = r / _flora.RegionsX;
            if (RegionDistance(center, rx, ry) > keep) _drop.Add(r);
        }
        foreach (int r in _drop)
        {
            _regionNodes[r]?.QueueFree();
            _regionNodes[r] = null;
            _builtVersions[r] = -1;
            _built.Remove(r);
        }

        // Regions in reach whose plants changed, nearest first (rings outwards by the box round the centre).
        var clock = Stopwatch.StartNew();
        ForRegionsInReach(center, reach, (rx, ry) =>
        {
            int r = ry * _flora.RegionsX + rx;
            int v = _flora.RegionVersion(rx, ry);
            if (v == _builtVersions[r]) return true;
            if (clock.Elapsed.TotalMilliseconds > BuildBudgetMs) return false;
            BuildRegion(rx, ry);
            _builtVersions[r] = v;
            _built.Add(r);
            return true;
        });
    }

    // ---- Reach: plants exist only round the camera ------------------------------------------------------
    // Trees and plants are drawn within the view's reach (capped, so a huge map costs no more than this), every region
    // beyond it freed: an art pixel covers several tiles out there and the far blocks draw the ground.

    /// <summary>Plants are drawn at most this far from the view's centre (tiles).</summary>
    private const float MaxReach = 4096f;
    private readonly HashSet<int> _built = new();
    private readonly List<int> _drop = new();

    private (Vector2 Center, float Reach) Reach()
    {
        var (center, _) = _world.View;
        return (center, Math.Min(_world.FloraReach, MaxReach));
    }

    private static float RegionDistance(Vector2 p, int rx, int ry)
    {
        float x0 = rx * Flora.RegionSize, y0 = ry * Flora.RegionSize, x1 = x0 + Flora.RegionSize, y1 = y0 + Flora.RegionSize;
        float dx = Math.Max(0, Math.Max(x0 - p.X, p.X - x1)), dy = Math.Max(0, Math.Max(y0 - p.Y, p.Y - y1));
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Calls <paramref name="visit"/> for every region within reach, in rings outwards from the centre, until it returns false.</summary>
    private void ForRegionsInReach(Vector2 center, float reach, Func<int, int, bool> visit)
    {
        if (reach <= 0) return; // zoomed out past the trees: none drawn
        int cx = Math.Clamp((int)(center.X / Flora.RegionSize), 0, _flora.RegionsX - 1), cy = Math.Clamp((int)(center.Y / Flora.RegionSize), 0, _flora.RegionsY - 1);
        int rings = (int)(reach / Flora.RegionSize) + 1;
        for (int ring = 0; ring <= rings; ring++)
        for (int ry = cy - ring; ry <= cy + ring; ry++)
        {
            if (ry < 0 || ry >= _flora.RegionsY) continue;
            bool edgeRow = ry == cy - ring || ry == cy + ring;
            for (int rx = cx - ring; rx <= cx + ring; rx += edgeRow ? 1 : 2 * ring)
            {
                if (rx >= 0 && rx < _flora.RegionsX && RegionDistance(center, rx, ry) <= reach && !visit(rx, ry)) return;
                if (ring == 0) break;
            }
        }
    }

    private float TreeEnd => _detail && !s_farTrees ? _treeRange + _rangeOffset : 0.01f;   // 0 would mean "no limit"
    private static readonly bool s_farTrees = Main.Arg("--far-trees") != null; // dev: every tree as its far silhouette
    private float PlantEnd => _detail ? NearPlantRange + _rangeOffset : 0.01f;
    private float _rangeOffset;

    /// <summary>
    /// Added to every detail range: how much further the camera sits than the rig distance (the iso camera stands far back
    /// so hills between it and the pivot aren't clipped; Godot measures ranges from the camera, so without this every tree
    /// was a marker in iso).
    /// </summary>
    public float RangeOffset
    {
        get => _rangeOffset;
        set
        {
            if (Mathf.Abs(_rangeOffset - value) < 8f) return; // the camera eases: don't touch every node each frame
            _rangeOffset = value;
            ApplyRanges();
        }
    }

    /// <summary>
    /// Full-detail plants (false: trees only as their light distant markers, plants hidden). The styled look turns detail
    /// off once its far view is mostly symbols, where the 3D detail can't be seen but still costs millions of triangles.
    /// </summary>
    public bool Detail
    {
        get => _detail;
        set
        {
            if (_detail == value) return;
            _detail = value;
            ApplyRanges();
        }
    }

    /// <summary>
    /// Tree shadows come from the far silhouettes (a shadows-only copy, over the full trees' range) instead of the trees.
    /// Each shadow cascade draws the casters again, and the foliage shader's dithered cut-outs make that dear per pixel, so
    /// zoomed out the trees' shadows were most of the frame, for shadows a few pixels across that the markers' look the same as.
    /// </summary>
    public bool ShadowProxies
    {
        get => _shadowProxies;
        set
        {
            if (_shadowProxies == value) return;
            _shadowProxies = value;
            ApplyRanges();
        }
    }

    /// <summary>Trees cast shadows at all (off when a tree's shadow would be about a pixel).</summary>
    public bool TreeShadows
    {
        get => _treeShadows;
        set
        {
            if (_treeShadows == value) return;
            _treeShadows = value;
            ApplyRanges();
        }
    }
    private bool _treeShadows = true;

    /// <summary>Diagnostics: tree instances in the full-detail range of a camera position, and their LOD 0 triangles.</summary>
    public (int Trees, long Lod0) FullTreesNear(Vector3 camera)
    {
        int trees = 0; long tris = 0;
        foreach (var (node, part, _) in _ranged)
        {
            if (part != Part.Tree || !IsInstanceValid(node) || node.Multimesh?.Mesh is not ArrayMesh mesh) continue;
            if (node.GlobalPosition.DistanceTo(camera) > node.VisibilityRangeEnd) continue;
            int n = node.Multimesh.InstanceCount;
            trees += n;
            for (int i = 0; i < mesh.GetSurfaceCount(); i++) tris += (long)n * mesh.SurfaceGetArrayIndexLen(i) / 3;
        }
        return (trees, tris);
    }

    private void ApplyRanges()
    {
        _ranged.RemoveAll(r => !IsInstanceValid(r.Node));
        foreach (var (node, part, _) in _ranged) Apply(node, part);
    }

    private void Apply(MultiMeshInstance3D node, Part part)
    {
        switch (part)
        {
            case Part.Plant: node.VisibilityRangeEnd = PlantEnd; break;
            case Part.Tree:
                node.VisibilityRangeEnd = TreeEnd;
                node.CastShadow = _treeShadows && !_shadowProxies ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
                break;
            case Part.Marker: node.VisibilityRangeBegin = TreeEnd; break;
            case Part.Shadow: // for the trees drawn in full only (the markers beyond cast none)
                node.Visible = _treeShadows && _shadowProxies;
                node.VisibilityRangeEnd = TreeEnd;
                break;
        }
    }

    /// <summary>Plants still waiting to be drawn (for loading progress).</summary>
    public int PendingRegions
    {
        get
        {
            int n = 0;
            var (center, reach) = Reach();
            ForRegionsInReach(center, reach, (rx, ry) =>
            {
                if (_flora.RegionVersion(rx, ry) != _builtVersions[ry * _flora.RegionsX + rx]) n++;
                return true;
            });
            return n;
        }
    }

    // ---- Regions --------------------------------------------------------------------------------------

    private void BuildRegion(int rx, int ry)
    {
        int r = ry * _flora.RegionsX + rx;
        _regionNodes[r]?.QueueFree();
        _regionNodes[r] = null;
        var plants = _flora.InRegion(rx, ry);
        if (plants.Count == 0) return;

        // Instances are positioned relative to the region centre, so visibility ranges measure from there.
        var origin = new Vector3((rx + 0.5f) * Flora.RegionSize, 0, (ry + 0.5f) * Flora.RegionSize);
        float avgY = 0;
        foreach (var p in plants) avgY += p.Position.Z;
        origin.Y = avgY / plants.Count;

        var node = new Node3D { Name = $"Flora_{rx}_{ry}", Position = origin };
        // Plants up on the sky islands go in a node of their own, hidden while the view is cut below them (the shader cut
        // alone left every island tree drawn, and casting shadows, over the land a hundred levels below).
        var world = _sim.World;
        int skyFloor = world.Sky != null ? world.Sky.Level - SkyMargin : int.MaxValue;
        Node3D skyNode = null;
        foreach (var p in plants)
            if (p.Position.Z >= skyFloor) { skyNode = new Node3D { Name = "Sky" }; node.AddChild(skyNode); _skyNodes.Add(skyNode); break; }
        if (skyNode != null) skyNode.Visible = SkyShown;
        FillRegion(node, skyNode, plants, origin, skyFloor);
        AddChild(node);
        _regionNodes[r] = node;
    }

    /// <summary>Levels under the sky islands' mean top that still count as up on them (their undersides hang lower, their
    /// tops rise a few levels over it).</summary>
    private const int SkyMargin = 8;
    private readonly List<Node3D> _skyNodes = new();
    private bool SkyShown => _sim.World.Sky is not { } sky || _world.ViewLevel + 1 >= sky.Level - SkyMargin;

    private void FillRegion(Node3D node, Node3D skyNode, IReadOnlyList<Plant> plants, Vector3 origin, int skyFloor)
    {
        // Slots 0..KindCount-1: the shared plants; look * KindCount + k: kind k on the farm plot of a colony of that look
        // (its people's own crop, where the look has one: RaceLooks).
        int slots = PlantInfo.KindCount * RaceLooks.Count;
        var byKind = new List<Plant>[slots * 2]; // the land's slots, then the sky's
        for (int k = 0; k < byKind.Length; k++) byKind[k] = new List<Plant>();
        var world = _sim.World;
        foreach (var p in plants)
        {
            if (world.LooksUnseen(p.Position)) continue; // in a cavern no one has found yet
            if (Veil.Hides(world, p.Position)) continue; // on a sky island no one has visited
            byKind[(int)p.Kind + CropLook(p) * PlantInfo.KindCount + (p.Position.Z >= skyFloor ? slots : 0)].Add(p);
        }

        for (int at = 0; at < byKind.Length; at++)
        {
            var list = byKind[at];
            if (list.Count == 0) continue;
            var parent = at >= slots ? skyNode : node;
            int slot = at % slots;
            int k = slot % PlantInfo.KindCount;
            int look = slot / PlantInfo.KindCount;
            bool alien = look != RaceLooks.Dwarves; // (a people's own crop)
            bool tree = PlantInfo.IsTree((PlantKind)k);
            var mm = NewMultiMesh(alien ? LookMeshes(look)![k]! : tree ? TreeMesh(k) : _meshes[k], list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                mm.SetInstanceTransform(i, InstanceTransform(list[i], origin));
                mm.SetInstanceCustomData(i, look == RaceLooks.Aliens ? AlienTint(list[i]) : Tint(list[i]));
            }
            var near = new MultiMeshInstance3D
            {
                Multimesh = mm,
                VisibilityRangeEndMargin = 16,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            parent.AddChild(near);
            Track(near, tree ? Part.Tree : Part.Plant, k);
            if (!tree || alien || _farMeshes[k] is not { } farMesh) continue;

            // The tree kind's far silhouette: drawn beyond the full trees' range, and as their shadows when zoomed out.
            var far = NewMultiMesh(farMesh, list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                far.SetInstanceTransform(i, InstanceTransform(list[i], origin));
                far.SetInstanceCustomData(i, Tint(list[i]));
            }
            var markers = new MultiMeshInstance3D
            {
                Multimesh = far,
                VisibilityRangeBeginMargin = 16,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            parent.AddChild(markers);
            Track(markers, Part.Marker, k);
            var shadows = new MultiMeshInstance3D { Multimesh = far, CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly, VisibilityRangeEndMargin = 16 };
            parent.AddChild(shadows);
            Track(shadows, Part.Shadow, k);
        }
    }

    private static readonly string s_hide = Main.Arg("--flora-hide") ?? ""; // dev: Plant,Tree,Marker,Shadow (what each costs)

    private void Track(MultiMeshInstance3D node, Part part, int kind = -1)
    {
        if (s_hide.Contains(part.ToString())) node.Layers = 0;
        Apply(node, part);
        _ranged.Add((node, part, kind));
    }

    private static MultiMesh NewMultiMesh(Mesh mesh, int count) => new()
    {
        TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
        UseCustomData = true,
        Mesh = mesh,
        InstanceCount = count,
    };

    private static Transform3D InstanceTransform(Plant p, Vector3 origin)
    {
        float j1 = Jitter(p.Variant, 1), j2 = Jitter(p.Variant, 2), j3 = Jitter(p.Variant, 3);
        float growth = 0.35f + 0.65f * (p.Growth / 255f);
        float scale = growth * (0.85f + 0.3f * j1);
        var basis = new Basis(Vector3.Up, j2 * Mathf.Tau).Scaled(Vector3.One * scale);
        var pos = new Vector3(p.Position.X + 0.5f + (j3 - 0.5f) * 0.4f, p.Position.Z, p.Position.Y + 0.5f + (j1 - 0.5f) * 0.4f);
        return new Transform3D(basis, pos - origin);
    }


    /// <summary>A look's own crops (by kind), or null where it farms the shared ones (the dwarves', and any look without its own yet).</summary>
    private Mesh?[]? LookMeshes(int look) => look == RaceLooks.Aliens ? _alienMeshes : null;

    /// <summary>The look a plant is drawn in: a crop on a farm plot of a colony whose look has its own (the aliens'), else the shared one.</summary>
    private int CropLook(Plant p)
    {
        if (!PlantInfo.IsFarmable(p.Kind) || !_sim.Farms.Contains(p.Position)) return RaceLooks.Dwarves;
        int look = RaceLooks.OfFaction(_sim, _sim.Farms.OwnerOf(p.Position));
        return LookMeshes(look)?[(int)p.Kind] != null ? look : RaceLooks.Dwarves;
    }

    private static Color AlienTint(Plant p)
    {
        if (p.Kind == PlantKind.Wheat) // quillgrass: teal shoots ripening to violet
            return new Color(0.3f, 0.78f, 0.72f).Lerp(new Color(0.78f, 0.5f, 1f), p.Growth / 255f).SrgbToLinear();
        float b = Brightness(p);
        return new Color(b, b, b);
    }
    private static float Jitter(byte variant, int salt) => Colony.Core.Procedural.Noise.Hash(variant, salt, 0, 77);

    private static float Brightness(Plant p) => 0.85f + 0.27f * Jitter(p.Variant, 4);

    private static Color Tint(Plant p)
    {
        if (p.Kind == PlantKind.Wheat) // green shoots ripening to gold
            return new Color(0.45f, 0.75f, 0.3f).Lerp(new Color(1f, 0.85f, 0.45f), p.Growth / 255f).SrgbToLinear();
        if (p.Kind == PlantKind.Flowers)
        {
            Color[] petals = [new(1f, 0.82f, 0.2f), new(0.62f, 0.38f, 0.92f), new(1f, 1f, 1f), new(0.95f, 0.3f, 0.3f)];
            return petals[p.Variant % petals.Length].SrgbToLinear();
        }
        float b = Brightness(p);
        float warm = (Jitter(p.Variant, 5) - 0.5f) * 0.12f; // slight autumn/yellow-green drift
        return new Color(b * (1 + warm), b, b * (1 - warm));
    }

    // ---- Meshes ---------------------------------------------------------------------------------------

    private static readonly Color Bark = new(0.40f, 0.29f, 0.20f);
    private static readonly Color BirchBark = new(0.88f, 0.86f, 0.80f);

    /// <summary>Main foliage colour per kind (also the far-LOD marker colour).</summary>
    private static Color CanopyColor(PlantKind k) => k switch
    {
        PlantKind.Oak => new Color(0.30f, 0.52f, 0.22f),
        PlantKind.Birch => new Color(0.52f, 0.70f, 0.30f),
        PlantKind.Pine => new Color(0.20f, 0.42f, 0.26f),
        PlantKind.Spruce => new Color(0.16f, 0.34f, 0.25f),
        PlantKind.Willow => new Color(0.50f, 0.66f, 0.34f),
        PlantKind.Shrub => new Color(0.32f, 0.50f, 0.22f),
        PlantKind.BerryBush => new Color(0.24f, 0.42f, 0.20f),
        PlantKind.Fern => new Color(0.36f, 0.62f, 0.24f),
        PlantKind.Flowers => new Color(1f, 1f, 1f),
        PlantKind.Reeds => new Color(0.62f, 0.64f, 0.38f),
        PlantKind.Wheat => new Color(0.86f, 0.72f, 0.3f),
        PlantKind.Herbs => new Color(0.35f, 0.6f, 0.3f),
        PlantKind.Glowcap => new Color(0.36f, 0.86f, 0.8f),
        PlantKind.Flax => new Color(0.46f, 0.62f, 0.32f),
        PlantKind.Larch => new Color(0.55f, 0.70f, 0.31f),
        PlantKind.Kapok => new Color(0.25f, 0.48f, 0.19f),
        PlantKind.Palm => new Color(0.44f, 0.61f, 0.24f),
        PlantKind.Acacia => new Color(0.53f, 0.57f, 0.24f),
        PlantKind.Cypress => new Color(0.30f, 0.43f, 0.24f),
        PlantKind.Cactus => new Color(0.37f, 0.54f, 0.24f),
        PlantKind.Kelp => new Color(0.36f, 0.5f, 0.22f),
        PlantKind.Oysters => new Color(0.62f, 0.6f, 0.56f),
        PlantKind.Shoal => new Color(0.66f, 0.76f, 0.82f),
        PlantKind.Stonewheat => new Color(0.66f, 0.64f, 0.56f),
        PlantKind.Threadcap => new Color(0.58f, 0.44f, 0.3f),
        PlantKind.Eelgrass => new Color(0.32f, 0.56f, 0.3f),
        PlantKind.SeaFlax => new Color(0.42f, 0.38f, 0.2f),
        _ => Colors.Magenta,
    };

    private ShaderMaterial Material(Color albedo, float tintMix = 0.35f, float emission = 0f, int glyph = DwarfRender.GlyphAtlas.Bush)
    {
        var m = new ShaderMaterial { Shader = _shader };
        m.SetShaderParameter("object_id", (float)glyph); // styled look: what ASCII draws (trees outline as foliage)
        GameLooks.Styled(m);
        m.SetShaderParameter("albedo", albedo);
        m.SetShaderParameter("tint_mix", tintMix);
        m.SetShaderParameter("emission", emission);
        _materials.Add(m);
        return m;
    }

    private static SphereMesh Ball(float radius, float height) =>
        new() { Radius = radius, Height = height, RadialSegments = 8, Rings = 4 };

    private static CylinderMesh Rod(float bottom, float top, float height, int segments = 6) =>
        new() { BottomRadius = bottom, TopRadius = top, Height = height, RadialSegments = segments, Rings = 1 };

    private static Transform3D At(float x, float y, float z, float tiltZ = 0, float tiltX = 0) =>
        new(Basis.FromEuler(new Vector3(tiltX, 0, tiltZ)), new Vector3(x, y, z));

    /// <summary>Combines primitive parts into one mesh, one surface per material.</summary>
    private static ArrayMesh Compose(params (PrimitiveMesh Mesh, Transform3D At, Material Mat)[] parts)
    {
        var mesh = new ArrayMesh();
        var byMaterial = new Dictionary<Material, List<(PrimitiveMesh, Transform3D)>>();
        var order = new List<Material>();
        foreach (var (m, at, mat) in parts)
        {
            if (!byMaterial.TryGetValue(mat, out var list))
            {
                byMaterial[mat] = list = new List<(PrimitiveMesh, Transform3D)>();
                order.Add(mat);
            }
            list.Add((m, at));
        }
        foreach (var mat in order)
        {
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            foreach (var (m, at) in byMaterial[mat]) st.AppendFrom(m, 0, at);
            st.Commit(mesh);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, mat);
        }
        return mesh;
    }

    private void BuildMeshes()
    {
        var bark = Material(Bark, 0.1f, glyph: DwarfRender.GlyphAtlas.Trunk);
        var birchBark = Material(BirchBark, 0.1f, glyph: DwarfRender.GlyphAtlas.Trunk);
        static int LeafGlyph(PlantKind k) => k switch
        {
            PlantKind.Pine or PlantKind.Spruce or PlantKind.Larch or PlantKind.Cypress => DwarfRender.GlyphAtlas.Pine,
            PlantKind.Cactus => DwarfRender.GlyphAtlas.Bush,
            PlantKind.Birch => DwarfRender.GlyphAtlas.Birch,
            _ => DwarfRender.GlyphAtlas.Oak,
        };
        ShaderMaterial Leaves(PlantKind k) => Material(CanopyColor(k), glyph: LeafGlyph(k));

        _meshes[(int)PlantKind.Oak] = Compose(
            (Rod(0.2f, 0.15f, 2.6f), At(0, 1.3f, 0), bark),
            (Ball(1.6f, 2.6f), At(0, 3.6f, 0), Leaves(PlantKind.Oak)),
            (Ball(1.1f, 1.8f), At(0.7f, 4.3f, 0.3f), Leaves(PlantKind.Oak)));
        _meshes[(int)PlantKind.Birch] = Compose(
            (Rod(0.12f, 0.09f, 3.6f), At(0, 1.8f, 0), birchBark),
            (Ball(0.95f, 3.2f), At(0, 4.4f, 0), Leaves(PlantKind.Birch)));
        _meshes[(int)PlantKind.Pine] = Compose(
            (Rod(0.16f, 0.12f, 3.2f), At(0, 1.6f, 0), bark),
            (Rod(1.15f, 0f, 4.6f, 7), At(0, 5.0f, 0), Leaves(PlantKind.Pine)));
        var spruce = Leaves(PlantKind.Spruce);
        _meshes[(int)PlantKind.Spruce] = Compose(
            (Rod(0.15f, 0.12f, 1.4f), At(0, 0.7f, 0), bark),
            (Rod(1.45f, 0f, 3.2f, 7), At(0, 2.7f, 0), spruce),
            (Rod(1.05f, 0f, 2.6f, 7), At(0, 4.3f, 0), spruce),
            (Rod(0.65f, 0f, 1.8f, 7), At(0, 5.6f, 0), spruce));
        var willow = Leaves(PlantKind.Willow);
        _meshes[(int)PlantKind.Willow] = Compose(
            (Rod(0.24f, 0.18f, 2.4f), At(0, 1.2f, 0), bark),
            (Ball(2.0f, 2.0f), At(0, 3.3f, 0), willow),
            (Rod(2.15f, 1.85f, 1.8f, 9), At(0, 2.2f, 0), willow)); // drooping curtain
        var larch = Leaves(PlantKind.Larch);
        _meshes[(int)PlantKind.Larch] = Compose(
            (Rod(0.15f, 0.08f, 5.0f), At(0, 2.5f, 0), bark),
            (Rod(1.0f, 0f, 2.2f, 7), At(0, 2.6f, 0), larch),
            (Rod(0.75f, 0f, 1.8f, 7), At(0, 4.0f, 0), larch),
            (Rod(0.45f, 0f, 1.4f, 7), At(0, 5.3f, 0), larch));
        var kapok = Leaves(PlantKind.Kapok);
        _meshes[(int)PlantKind.Kapok] = Compose(
            (Rod(0.4f, 0.28f, 6.5f), At(0, 3.25f, 0), Material(new Color(0.60f, 0.54f, 0.44f), 0.1f, glyph: DwarfRender.GlyphAtlas.Trunk)),
            (Rod(0.9f, 0.3f, 1.4f, 4), At(0, 0.7f, 0), bark), // buttresses
            (Ball(2.4f, 1.6f), At(0, 7.2f, 0), kapok),
            (Ball(1.5f, 1.1f), At(1.6f, 7.0f, 0.6f), kapok),
            (Ball(1.4f, 1.0f), At(-1.4f, 7.1f, -0.8f), kapok));
        var palm = Leaves(PlantKind.Palm);
        var palmBark = Material(new Color(0.55f, 0.42f, 0.28f), 0.1f, glyph: DwarfRender.GlyphAtlas.Trunk);
        var fronds = new List<(PrimitiveMesh, Transform3D, Material)>
        {
            (Rod(0.18f, 0.12f, 2.6f), At(0, 1.3f, 0, 0.06f), palmBark),
            (Rod(0.12f, 0.1f, 2.6f), At(0.3f, 3.8f, 0, 0.18f), palmBark),
            (Ball(0.35f, 0.4f), At(0.55f, 5.15f, 0), palm),
        };
        for (int i = 0; i < 7; i++)
        {
            float a = i * Mathf.Tau / 7;
            fronds.Add((Ball(0.95f, 0.22f), At(0.55f + Mathf.Cos(a) * 0.9f, 4.95f - 0.15f * (i % 2), Mathf.Sin(a) * 0.9f, Mathf.Sin(a) * 0.35f, -Mathf.Cos(a) * 0.35f), palm));
        }
        _meshes[(int)PlantKind.Palm] = Compose(fronds.ToArray());
        var acacia = Leaves(PlantKind.Acacia);
        _meshes[(int)PlantKind.Acacia] = Compose(
            (Rod(0.18f, 0.13f, 2.4f), At(0, 1.2f, 0), bark),
            (Rod(0.1f, 0.06f, 1.6f), At(0.5f, 2.9f, 0, -0.6f), bark),
            (Rod(0.1f, 0.06f, 1.6f), At(-0.45f, 2.9f, 0.2f, 0.6f), bark),
            (Ball(2.4f, 0.9f), At(0, 3.9f, 0), acacia),
            (Ball(1.2f, 0.6f), At(1.2f, 3.6f, 0.5f), acacia));
        var cypress = Leaves(PlantKind.Cypress);
        _meshes[(int)PlantKind.Cypress] = Compose(
            (Rod(0.55f, 0.25f, 0.9f), At(0, 0.45f, 0), bark),
            (Rod(0.22f, 0.12f, 4.6f), At(0, 3.2f, 0), bark),
            (Ball(0.95f, 3.2f), At(0, 3.0f, 0), cypress),
            (Ball(0.7f, 2.6f), At(0, 5.2f, 0), cypress));
        var cactus = Leaves(PlantKind.Cactus);
        _meshes[(int)PlantKind.Cactus] = Compose(
            (Rod(0.3f, 0.27f, 3.2f, 8), At(0, 1.6f, 0), cactus),
            (Ball(0.27f, 0.3f), At(0, 3.2f, 0), cactus),
            (Rod(0.18f, 0.18f, 0.7f, 8), At(0.4f, 1.55f, 0, Mathf.Pi / 2), cactus),
            (Rod(0.18f, 0.16f, 1.2f, 8), At(0.75f, 2.1f, 0), cactus),
            (Ball(0.16f, 0.18f), At(0.75f, 2.7f, 0), cactus));

        _meshes[(int)PlantKind.Shrub] = Compose((Ball(0.45f, 0.75f), At(0, 0.33f, 0), Leaves(PlantKind.Shrub)));
        var berries = Material(new Color(0.75f, 0.12f, 0.18f), 0.1f);
        _meshes[(int)PlantKind.BerryBush] = Compose(
            (Ball(0.45f, 0.8f), At(0, 0.38f, 0), Leaves(PlantKind.BerryBush)),
            (Ball(0.08f, 0.16f), At(0.38f, 0.45f, 0.1f), berries),
            (Ball(0.08f, 0.16f), At(-0.2f, 0.62f, 0.3f), berries),
            (Ball(0.08f, 0.16f), At(0.05f, 0.5f, -0.4f), berries),
            (Ball(0.08f, 0.16f), At(-0.35f, 0.3f, -0.15f), berries));
        _meshes[(int)PlantKind.Fern] = Compose(
            (Ball(0.42f, 0.32f), At(0, 0.14f, 0), Leaves(PlantKind.Fern)),
            (Ball(0.25f, 0.3f), At(0.1f, 0.3f, 0.05f), Leaves(PlantKind.Fern)));
        var stem = Material(new Color(0.30f, 0.52f, 0.22f), 0.1f);
        var petals = Material(new Color(1f, 1f, 1f), 1f);
        _meshes[(int)PlantKind.Flowers] = Compose(
            (Ball(0.22f, 0.18f), At(0, 0.07f, 0), stem),
            (Ball(0.08f, 0.1f), At(0.12f, 0.24f, 0.05f), petals),
            (Ball(0.08f, 0.1f), At(-0.1f, 0.3f, 0.1f), petals),
            (Ball(0.08f, 0.1f), At(0.02f, 0.2f, -0.14f), petals));
        var reed = Leaves(PlantKind.Reeds);
        _meshes[(int)PlantKind.Reeds] = Compose(
            (Rod(0.03f, 0.02f, 1.1f, 4), At(0, 0.55f, 0, 0.08f), reed),
            (Rod(0.03f, 0.02f, 1.0f, 4), At(0.15f, 0.5f, 0.1f, -0.12f, 0.1f), reed),
            (Rod(0.03f, 0.02f, 0.9f, 4), At(-0.12f, 0.45f, -0.08f, 0.15f, -0.1f), reed),
            (Rod(0.03f, 0.02f, 1.2f, 4), At(0.05f, 0.6f, -0.18f, -0.05f, 0.12f), reed));

        // Crops. Wheat: a clump of stalks with ears, coloured per instance (green, ripening to gold).
        var stalk = Material(new Color(1f, 1f, 1f), 1f);
        var wheat = new List<(PrimitiveMesh, Transform3D, Material)>();
        for (int i = 0; i < 7; i++)
        {
            float a = i * 2.4f, r = 0.08f + 0.22f * (i % 3) / 2f, tz = Mathf.Cos(a) * 0.12f, tx = Mathf.Sin(a) * 0.12f;
            wheat.Add((Rod(0.015f, 0.012f, 0.8f, 4), At(Mathf.Cos(a) * r, 0.4f, Mathf.Sin(a) * r, tz, tx), stalk));
            wheat.Add((Rod(0.035f, 0.01f, 0.2f, 5), At(Mathf.Cos(a) * r + tz * 0.4f, 0.88f, Mathf.Sin(a) * r - tx * 0.4f, tz, tx), stalk));
        }
        _meshes[(int)PlantKind.Wheat] = Compose(wheat.ToArray());
        // Herb garden: a leafy mound with sprigs and small violet flowers.
        var herb = Leaves(PlantKind.Herbs);
        var bloom = Material(new Color(0.62f, 0.45f, 0.9f), 0.1f);
        _meshes[(int)PlantKind.Herbs] = Compose(
            (Ball(0.35f, 0.3f), At(0, 0.13f, 0), herb),
            (Rod(0.02f, 0.01f, 0.4f, 4), At(0.1f, 0.35f, 0.05f, 0.2f), herb),
            (Rod(0.02f, 0.01f, 0.35f, 4), At(-0.12f, 0.32f, -0.06f, -0.25f, 0.1f), herb),
            (Ball(0.05f, 0.06f), At(0.14f, 0.55f, 0.05f), bloom),
            (Ball(0.05f, 0.06f), At(-0.16f, 0.5f, -0.06f), bloom),
            (Ball(0.05f, 0.06f), At(0.02f, 0.3f, 0.25f), bloom));
        // Glowcaps: a cluster of pale stems under softly glowing caps.
        var stem2 = Material(new Color(0.85f, 0.85f, 0.78f), 0.1f);
        var cap = Material(CanopyColor(PlantKind.Glowcap), 0.2f, emission: 0.9f);
        var caps = new List<(PrimitiveMesh, Transform3D, Material)>();
        foreach (var (x, z, h) in new[] { (0f, 0f, 0.4f), (0.18f, 0.1f, 0.28f), (-0.15f, 0.12f, 0.24f), (0.05f, -0.18f, 0.32f), (-0.12f, -0.12f, 0.18f) })
        {
            caps.Add((Rod(0.035f, 0.03f, h, 5), At(x, h / 2, z), stem2));
            caps.Add((Ball(0.1f + h * 0.2f, 0.09f), At(x, h, z), cap));
        }
        _meshes[(int)PlantKind.Glowcap] = Compose(caps.ToArray());
        // Flax: slender upright stems topped with small sky-blue flowers.
        var flaxStem = Leaves(PlantKind.Flax);
        var flaxBloom = Material(new Color(0.45f, 0.62f, 0.95f), 0.1f);
        var flax = new List<(PrimitiveMesh, Transform3D, Material)>();
        for (int i = 0; i < 6; i++)
        {
            float a = i * 2.1f, r = 0.06f + 0.16f * (i % 3) / 2f, tz = Mathf.Cos(a) * 0.08f, tx = Mathf.Sin(a) * 0.08f;
            float x = Mathf.Cos(a) * r, z = Mathf.Sin(a) * r, h = 0.75f + 0.1f * (i % 2);
            flax.Add((Rod(0.012f, 0.01f, h, 4), At(x, h / 2, z, tz, tx), flaxStem));
            flax.Add((Ball(0.05f, 0.04f), At(x + tz * 0.5f, h + 0.02f, z - tx * 0.5f), flaxBloom));
        }
        _meshes[(int)PlantKind.Flax] = Compose(flax.ToArray());

        // Under the water. Kelp: tall ribbon fronds swaying up from a holdfast, bladders along them.
        var frond = Leaves(PlantKind.Kelp);
        var bladder = Material(new Color(0.6f, 0.55f, 0.24f), 0.2f);
        var kelp = new List<(PrimitiveMesh, Transform3D, Material)>();
        for (int i = 0; i < 5; i++)
        {
            float a = i * 1.3f, r = 0.05f + 0.1f * (i % 3), lean = 0.12f * Mathf.Sin(a * 2f), h = 1.1f + 0.25f * (i % 2);
            float x = Mathf.Cos(a) * r, z = Mathf.Sin(a) * r;
            kelp.Add((new BoxMesh { Size = new Vector3(0.09f, h, 0.015f) }, new Transform3D(Basis.FromEuler(new Vector3(lean, a, lean * 0.6f)), new Vector3(x, h / 2, z)), frond));
            kelp.Add((Ball(0.04f, 0.05f), At(x + lean * 0.5f, h * 0.6f, z), bladder));
        }
        _meshes[(int)PlantKind.Kelp] = Compose(kelp.ToArray());

        // The deep crops. Stonewheat: short pale stalks under heavy grey-gold ears, faintly lit (grown in the dark).
        var paleStalk = Leaves(PlantKind.Stonewheat);
        var stoneEar = Material(new Color(0.78f, 0.72f, 0.5f), 0.15f, emission: 0.25f);
        var stonewheat = new List<(PrimitiveMesh, Transform3D, Material)>();
        for (int i = 0; i < 6; i++)
        {
            float a = i * 2.4f, r = 0.07f + 0.2f * (i % 3) / 2f, tz = Mathf.Cos(a) * 0.1f, tx = Mathf.Sin(a) * 0.1f;
            stonewheat.Add((Rod(0.016f, 0.013f, 0.6f, 4), At(Mathf.Cos(a) * r, 0.3f, Mathf.Sin(a) * r, tz, tx), paleStalk));
            stonewheat.Add((Rod(0.045f, 0.015f, 0.18f, 5), At(Mathf.Cos(a) * r + tz * 0.35f, 0.66f, Mathf.Sin(a) * r - tx * 0.35f, tz * 1.6f, tx * 1.6f), stoneEar));
        }
        _meshes[(int)PlantKind.Stonewheat] = Compose(stonewheat.ToArray());
        // Threadcaps: tall stringy stalks (the fibre) under small dun caps, a few bent over.
        var thread = Material(new Color(0.82f, 0.78f, 0.66f), 0.15f);
        var dun = Material(CanopyColor(PlantKind.Threadcap), 0.2f, emission: 0.15f);
        var threadcaps = new List<(PrimitiveMesh, Transform3D, Material)>();
        foreach (var (x, z, h, lean) in new[] { (0f, 0f, 0.55f, 0.05f), (0.16f, 0.08f, 0.42f, -0.25f), (-0.14f, 0.12f, 0.48f, 0.2f), (0.04f, -0.17f, 0.36f, 0.3f), (-0.12f, -0.12f, 0.3f, -0.1f), (0.2f, -0.1f, 0.26f, 0.15f) })
        {
            threadcaps.Add((Rod(0.022f, 0.016f, h, 4), At(x, h / 2, z, lean, lean * 0.5f), thread));
            threadcaps.Add((Ball(0.07f, 0.045f), At(x + Mathf.Sin(lean) * h * 0.5f, h, z - Mathf.Sin(lean * 0.5f) * h * 0.5f), dun));
        }
        _meshes[(int)PlantKind.Threadcap] = Compose(threadcaps.ToArray());
        // Eelgrass: a meadow tuft of narrow ribbons, seed heads along the taller blades.
        var blade = Leaves(PlantKind.Eelgrass);
        var seed = Material(new Color(0.8f, 0.74f, 0.42f), 0.15f);
        var eelgrass = new List<(PrimitiveMesh, Transform3D, Material)>();
        for (int i = 0; i < 9; i++)
        {
            float a = i * 0.7f, r = 0.04f + 0.08f * (i % 4), lean = 0.18f * Mathf.Sin(a * 3f), h = 0.6f + 0.3f * ((i * 7) % 3) / 2f;
            float x = Mathf.Cos(a) * r, z = Mathf.Sin(a) * r;
            eelgrass.Add((new BoxMesh { Size = new Vector3(0.035f, h, 0.008f) }, new Transform3D(Basis.FromEuler(new Vector3(lean, a, lean * 0.5f)), new Vector3(x, h / 2, z)), blade));
            if (i % 3 == 0) eelgrass.Add((Rod(0.02f, 0.012f, 0.14f, 4), At(x + lean * 0.4f, h * 0.8f, z, lean), seed));
        }
        _meshes[(int)PlantKind.Eelgrass] = Compose(eelgrass.ToArray());
        // Sea flax: tall brown strap fronds frayed into long strands at their tips.
        var strap = Leaves(PlantKind.SeaFlax);
        var strand = Material(new Color(0.62f, 0.52f, 0.3f), 0.2f);
        var seaflax = new List<(PrimitiveMesh, Transform3D, Material)>();
        for (int i = 0; i < 5; i++)
        {
            float a = i * 1.25f, r = 0.05f + 0.09f * (i % 3), lean = 0.1f * Mathf.Sin(a * 2f), h = 0.9f + 0.3f * (i % 2);
            float x = Mathf.Cos(a) * r, z = Mathf.Sin(a) * r;
            seaflax.Add((new BoxMesh { Size = new Vector3(0.07f, h, 0.012f) }, new Transform3D(Basis.FromEuler(new Vector3(lean, a, lean * 0.6f)), new Vector3(x, h / 2, z)), strap));
            for (int s = -1; s <= 1; s++)
                seaflax.Add((Rod(0.008f, 0.004f, 0.35f, 3), At(x + s * 0.025f, h + 0.12f, z, lean + s * 0.25f, s * 0.15f), strand));
        }
        _meshes[(int)PlantKind.SeaFlax] = Compose(seaflax.ToArray());
        // An oyster bed: a heap of rough grey shells, one agape on a pearl.
        var shell = Leaves(PlantKind.Oysters);
        var pearl = Material(new Color(0.98f, 0.95f, 0.9f), 0.05f, emission: 0.25f);
        var bed = new List<(PrimitiveMesh, Transform3D, Material)>();
        foreach (var (x, z, s) in new[] { (0f, 0f, 1f), (0.2f, 0.1f, 0.8f), (-0.18f, 0.12f, 0.85f), (0.06f, -0.2f, 0.9f), (-0.12f, -0.15f, 0.7f) })
            bed.Add((Ball(0.13f * s, 0.07f * s), At(x, 0.035f * s, z, 0.2f * x, 0.2f * z), shell));
        bed.Add((Ball(0.13f, 0.06f), At(0.02f, 0.11f, 0.02f, 0.9f), shell));
        bed.Add((Ball(0.045f, 0.045f), At(0.04f, 0.08f, 0.02f), pearl));
        _meshes[(int)PlantKind.Oysters] = Compose(bed.ToArray());
        // A shoal: a ring of little silver fish, nose to tail, hanging in the water over the bed.
        var fish = Leaves(PlantKind.Shoal);
        var fin = Material(new Color(0.85f, 0.45f, 0.3f), 0.2f);
        var school = new List<(PrimitiveMesh, Transform3D, Material)>();
        for (int i = 0; i < 7; i++)
        {
            float a = i * Mathf.Tau / 7f, r = 0.22f + 0.06f * (i % 2), y = 0.35f + 0.12f * Mathf.Sin(i * 1.7f);
            var body = new Transform3D(new Basis(Vector3.Up, -a).Scaled(new Vector3(1f, 0.5f, 0.35f)), new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r));
            school.Add((Ball(0.07f, 0.14f), body, fish));
            school.Add((Ball(0.03f, 0.06f), body * new Transform3D(Basis.Identity, new Vector3(0, 0, -0.09f)), fin));
        }
        _meshes[(int)PlantKind.Shoal] = Compose(school.ToArray());

        // The styled look's kit trees read darker (shaded, dithered shells): its far silhouettes are dimmed to meet them.
        float farShade = Main.StyledRender ? 0.8f : 1f;
        FarTrees(k => Material(CanopyColor(k).Darkened(1f - farShade), glyph: LeafGlyph(k)), bark, birchBark);
        AlienCrops();
        if (Main.StyledRender)
        {
            _treeRange = StyledTreeRange;
            KitTrees();
        }
    }


    /// <summary>
    /// The far LOD: one silhouette per tree kind (a few dozen triangles, shaped like the kit tree it stands for, at its size):
    /// the oak's broad round crown, the birch's tall oval on a white stem, stacked cones for pine, spruce and the gappy larch,
    /// the willow's dome and hanging curtain, the kapok's high flat crown on buttresses, a leaning palm's fronds, the acacia's
    /// flat umbrella, the cypress column, the saguaro's arm. Uncapped cones and low-ring blobs keep them about as light as the
    /// old one-for-all spindle; they also cast the zoomed-out tree shadows (<see cref="ShadowProxies"/>).
    /// </summary>
    private void FarTrees(Func<PlantKind, ShaderMaterial> leaves, ShaderMaterial bark, ShaderMaterial birchBark)
    {
        static SphereMesh Blob(float radius, float height, int segments = 6) =>
            new() { Radius = radius, Height = height, RadialSegments = segments, Rings = 2 };
        static CylinderMesh Cone(float bottom, float top, float height, int segments = 6, bool capBottom = false) =>
            new() { BottomRadius = bottom, TopRadius = top, Height = height, RadialSegments = segments, Rings = 0, CapTop = top > 0.05f, CapBottom = capBottom };
        static CylinderMesh Stem(float bottom, float top, float height) =>
            new() { BottomRadius = bottom, TopRadius = top, Height = height, RadialSegments = 3, Rings = 0, CapTop = false, CapBottom = false };
        void Far(PlantKind k, params (PrimitiveMesh, Transform3D, Material)[] parts) => _farMeshes[(int)k] = Compose(parts);

        var oak = leaves(PlantKind.Oak);
        Far(PlantKind.Oak,
            (Stem(0.3f, 0.2f, 2.8f), At(0, 1.4f, 0), bark),
            (Blob(2.0f, 2.5f, 7), At(0, 3.7f, 0), oak),
            (Blob(1.2f, 1.6f, 5), At(1.3f, 3.5f, 0.5f), oak));
        Far(PlantKind.Birch,
            (Stem(0.16f, 0.1f, 3.4f), At(0, 1.7f, 0), birchBark),
            (Blob(1.15f, 3.2f), At(0, 3.9f, 0), leaves(PlantKind.Birch)));
        var pine = leaves(PlantKind.Pine);
        Far(PlantKind.Pine,
            (Stem(0.22f, 0.1f, 1.6f), At(0, 0.8f, 0), bark),
            (Cone(1.5f, 0f, 2.4f, 7, capBottom: true), At(0, 2.4f, 0), pine),
            (Cone(1.05f, 0f, 2.4f, 7), At(0, 4.1f, 0), pine));
        var spruce = leaves(PlantKind.Spruce);
        Far(PlantKind.Spruce,
            (Stem(0.18f, 0.1f, 1.0f), At(0, 0.5f, 0), bark),
            (Cone(1.05f, 0f, 2.0f, 6, capBottom: true), At(0, 1.8f, 0), spruce),
            (Cone(0.8f, 0f, 1.8f), At(0, 3.0f, 0), spruce),
            (Cone(0.5f, 0f, 1.6f), At(0, 4.3f, 0), spruce));
        var larch = leaves(PlantKind.Larch);
        Far(PlantKind.Larch,
            (Stem(0.17f, 0.06f, 5.6f), At(0, 2.8f, 0), bark),
            (Cone(0.95f, 0f, 1.3f, 6, capBottom: true), At(0, 2.2f, 0), larch),
            (Cone(0.72f, 0f, 1.2f, 6, capBottom: true), At(0, 3.4f, 0), larch),
            (Cone(0.45f, 0f, 1.1f, 5, capBottom: true), At(0, 4.6f, 0), larch));
        var willow = leaves(PlantKind.Willow);
        Far(PlantKind.Willow,
            (Stem(0.4f, 0.28f, 2.2f), At(0, 1.1f, 0), bark),
            (Blob(2.0f, 1.6f, 8), At(0, 2.9f, 0), willow),
            (Cone(2.05f, 1.85f, 1.5f, 8), At(0, 2.0f, 0), willow)); // the hanging curtain, open below
        var kapok = leaves(PlantKind.Kapok);
        Far(PlantKind.Kapok,
            (Stem(0.42f, 0.28f, 6.4f), At(0, 3.2f, 0), Material(new Color(0.60f, 0.54f, 0.44f), 0.1f, glyph: DwarfRender.GlyphAtlas.Trunk)),
            (Cone(1.1f, 0.3f, 1.8f, 4), At(0, 0.9f, 0), bark), // buttresses
            (Blob(3.2f, 1.8f, 8), At(0, 7.0f, 0), kapok));
        var palm = leaves(PlantKind.Palm);
        var palmBark = Material(new Color(0.55f, 0.42f, 0.28f), 0.1f, glyph: DwarfRender.GlyphAtlas.Trunk);
        var palmParts = new List<(PrimitiveMesh, Transform3D, Material)>
        {
            (Stem(0.2f, 0.16f, 2.3f), At(0.1f, 1.1f, 0, -0.12f), palmBark),
            (Stem(0.16f, 0.12f, 2.2f), At(0.55f, 3.2f, 0, -0.32f), palmBark),
        };
        var crown = new Vector3(0.95f, 4.25f, 0);
        for (int i = 0; i < 5; i++) // drooping fronds radiating from the crown
        {
            float a = i * Mathf.Tau / 5 + 0.3f;
            var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
            var axis = (d + new Vector3(0, -0.45f, 0)).Normalized();
            var basis = new Basis(new Quaternion(Vector3.Up, axis)); // the frond's length (the cone's up) along its droop
            palmParts.Add((Stem(0.32f, 0.02f, 1.7f), new Transform3D(basis, crown + axis * 0.85f), palm));
        }
        palmParts.Add((Blob(0.5f, 0.5f, 5), new Transform3D(Basis.Identity, crown + new Vector3(0, 0.1f, 0)), palm));
        Far(PlantKind.Palm, palmParts.ToArray());
        var acacia = leaves(PlantKind.Acacia);
        Far(PlantKind.Acacia,
            (Stem(0.2f, 0.14f, 2.2f), At(0, 1.1f, 0), bark),
            (Stem(0.12f, 0.07f, 1.5f), At(0.45f, 2.7f, 0, -0.6f), bark),
            (Stem(0.12f, 0.07f, 1.5f), At(-0.4f, 2.7f, 0.2f, 0.6f), bark),
            (Blob(2.5f, 0.9f, 8), At(0, 3.7f, 0), acacia));
        var cypress = leaves(PlantKind.Cypress);
        Far(PlantKind.Cypress,
            (Cone(0.55f, 0.25f, 0.8f, 5), At(0, 0.4f, 0), bark), // the flared base
            (Blob(0.85f, 5.2f), At(0, 3.5f, 0), cypress));
        var cactus = leaves(PlantKind.Cactus);
        Far(PlantKind.Cactus,
            (Cone(0.25f, 0.21f, 2.7f, 5), At(0, 1.35f, 0), cactus),
            (Cone(0.15f, 0.15f, 0.6f, 4), At(0.32f, 1.3f, 0, Mathf.Pi / 2), cactus),
            (Cone(0.15f, 0.13f, 1.0f, 4), At(0.6f, 1.75f, 0), cactus));
    }

    /// <summary>
    /// The aliens' crops, grown from their ship's seed vaults (same plots, same yields, their own look): quillgrass (grain)
    /// curling stalks with bead tips, teal ripening to violet; spiceleaf (herbs) a rosette of broad ember-red leaves round a
    /// golden bud; lumen moss (glowcaps) a mound of softly glowing violet beads; silkreed (fiber) twisting pale stalks with
    /// white tufts; sugarpod vines (berries) a squat bulb trailing tendrils hung with glowing amber pods.
    /// </summary>
    private void AlienCrops()
    {
        var bead = Material(new Color(1f, 1f, 1f), 1f, emission: 0.25f);
        var quill = new List<(PrimitiveMesh, Transform3D, Material)>();
        for (int i = 0; i < 6; i++)
        {
            float a = i * 2.3f, r = 0.07f + 0.2f * (i % 3) / 2f, tz = Mathf.Cos(a) * 0.22f, tx = Mathf.Sin(a) * 0.22f;
            float x = Mathf.Cos(a) * r, z = Mathf.Sin(a) * r;
            quill.Add((Rod(0.02f, 0.014f, 0.5f, 4), At(x, 0.25f, z, tz * 0.4f, tx * 0.4f), bead));
            quill.Add((Rod(0.014f, 0.008f, 0.4f, 4), At(x + tz * 0.3f, 0.62f, z - tx * 0.3f, tz * 1.6f, tx * 1.6f), bead)); // curling over
            quill.Add((Ball(0.04f, 0.08f), At(x + tz * 0.75f, 0.8f, z - tx * 0.75f), bead));
        }
        _alienMeshes[(int)PlantKind.Wheat] = Compose(quill.ToArray());

        var leaf = Material(new Color(0.86f, 0.36f, 0.2f), 0.35f);
        var bud = Material(new Color(1f, 0.82f, 0.3f), 0.1f, emission: 0.3f);
        var spice = new List<(PrimitiveMesh, Transform3D, Material)> { (Ball(0.07f, 0.14f), At(0, 0.12f, 0), bud) };
        for (int i = 0; i < 5; i++)
        {
            float a = i * Mathf.Tau / 5;
            spice.Add((Ball(0.16f, 0.05f), At(Mathf.Cos(a) * 0.16f, 0.1f, Mathf.Sin(a) * 0.16f, -Mathf.Cos(a) * 0.5f, Mathf.Sin(a) * 0.5f), leaf));
        }
        _alienMeshes[(int)PlantKind.Herbs] = Compose(spice.ToArray());

        var moss = Material(new Color(0.22f, 0.2f, 0.32f), 0.2f);
        var lumen = Material(new Color(0.62f, 0.52f, 1f), 0.2f, emission: 0.9f);
        var beads = new List<(PrimitiveMesh, Transform3D, Material)> { (Ball(0.32f, 0.16f), At(0, 0.04f, 0), moss) };
        foreach (var (x, z, s) in new[] { (0f, 0f, 0.09f), (0.17f, 0.06f, 0.07f), (-0.15f, 0.1f, 0.065f), (0.06f, -0.17f, 0.075f), (-0.1f, -0.13f, 0.06f), (0.2f, -0.12f, 0.05f), (-0.22f, -0.02f, 0.05f) })
            beads.Add((Ball(s, s * 1.6f), At(x, 0.1f + s * 0.4f, z), lumen));
        _alienMeshes[(int)PlantKind.Glowcap] = Compose(beads.ToArray());

        var reed = Material(new Color(0.78f, 0.86f, 0.74f), 0.35f);
        var tuft = Material(new Color(0.98f, 0.97f, 0.94f), 0.1f);
        var silk = new List<(PrimitiveMesh, Transform3D, Material)>();
        for (int i = 0; i < 5; i++)
        {
            float a = i * 2.5f, r = 0.05f + 0.15f * (i % 3) / 2f, x = Mathf.Cos(a) * r, z = Mathf.Sin(a) * r, h = 0.85f + 0.12f * (i % 2);
            silk.Add((Rod(0.018f, 0.012f, h * 0.55f, 4), At(x, h * 0.27f, z, -0.1f, 0.12f), reed));
            silk.Add((Rod(0.012f, 0.01f, h * 0.5f, 4), At(x + 0.02f, h * 0.75f, z - 0.02f, 0.14f, -0.15f), reed)); // a twist
            silk.Add((Ball(0.06f, 0.09f), At(x + 0.03f, h + 0.02f, z - 0.03f), tuft));
        }
        _alienMeshes[(int)PlantKind.Flax] = Compose(silk.ToArray());

        var vine = Material(new Color(0.42f, 0.62f, 0.58f), 0.35f, glyph: DwarfRender.GlyphAtlas.Bush);
        var pod = Material(new Color(1f, 0.66f, 0.25f), 0.1f, emission: 0.7f);
        var sugar = new List<(PrimitiveMesh, Transform3D, Material)> { (Ball(0.3f, 0.42f), At(0, 0.21f, 0), vine) };
        for (int i = 0; i < 5; i++)
        {
            float a = i * Mathf.Tau / 5 + 0.3f, cx = Mathf.Cos(a), sz = Mathf.Sin(a);
            sugar.Add((Rod(0.025f, 0.015f, 0.4f, 4), At(cx * 0.3f, 0.5f, sz * 0.3f, -cx * 0.9f, sz * 0.9f), vine)); // tendril arching out
            sugar.Add((Ball(0.1f, 0.16f), At(cx * 0.46f, 0.4f, sz * 0.46f), pod));
        }
        _alienMeshes[(int)PlantKind.BerryBush] = Compose(sugar.ToArray());
    }
    /// <summary>
    /// The Dwarf Render look: trees and bushes from the kit's TreeBuilder (dithered canopy shells, bark with branches),
    /// canopy and bark as two surfaces of one mesh so the MultiMesh instancing stays as it is. Sliced like the rest.
    /// </summary>
    /// <summary>
    /// The kit trees' coarse LOD (a quarter to a sixth of the triangles): Godot picks it per MultiMesh, in view and shadows. In
    /// practice it is drawn at every zoom, and with the dithered shell and spherical normals it looks the same even zoomed right
    /// in (compared at 7 and 20 tiles); iso at 7 tiles: 23.8M -> 0.58M prims, 70 -> 98 fps. --tree-lod=0 turns it off.
    /// </summary>
    private static float TreeLodEdge => float.TryParse(Main.Arg("--tree-lod"), System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out float e) ? e : 0.2f;

    private void KitTrees()
    {
        var canopy = DwarfRender.DwarfMaterials.Foliage;
        var bark = DwarfRender.DwarfMaterials.CreateObject(Colors.White, DwarfRender.GlyphAtlas.Trunk, null, useVertexColor: true);
        // The inner core opaque, in a surface of its own (--no-core-split: the old one-material canopy, to compare).
        var core = Main.Arg("--no-core-split") == null ? DwarfRender.DwarfMaterials.FoliageCore : null;
        _materials.Add(canopy);
        _materials.Add(bark);
        if (core != null) _materials.Add(core);
        bool cards = _sim.World != null && DwarfRender.DwarfRenderer.Instance?.Settings.FoliageTechnique == DwarfRender.FoliageMode.LeafCards;
        void Tree(PlantKind kind, DwarfRender.TreeSpecies species, float scale, int seed)
        {
            _meshes[(int)kind] = DwarfRender.TreeBuilder.Build(species, scale, seed, into: new ArrayMesh(), canopyMaterial: canopy, barkMaterial: bark,
                leafCards: cards, lodEdge: TreeLodEdge, coreMaterial: core).canopy;
            _coarsest[(int)kind] = DwarfRender.TreeBuilder.Build(species, scale, seed, into: new ArrayMesh(), canopyMaterial: canopy, barkMaterial: bark,
                leafCards: false, coreMaterial: core, level: DwarfRender.TreeBuilder.Coarsest).canopy;
        }
        Tree(PlantKind.Oak, DwarfRender.TreeSpecies.Oak, 0.9f, 1);
        Tree(PlantKind.Willow, DwarfRender.TreeSpecies.Willow, 1.0f, 7);
        Tree(PlantKind.Birch, DwarfRender.TreeSpecies.Birch, 0.85f, 2);
        Tree(PlantKind.Pine, DwarfRender.TreeSpecies.Pine, 0.85f, 3);
        Tree(PlantKind.Spruce, DwarfRender.TreeSpecies.Spruce, 0.8f, 5);
        Tree(PlantKind.Larch, DwarfRender.TreeSpecies.Larch, 0.85f, 8);
        Tree(PlantKind.Kapok, DwarfRender.TreeSpecies.Kapok, 0.95f, 9);
        Tree(PlantKind.Palm, DwarfRender.TreeSpecies.Palm, 0.85f, 10);
        Tree(PlantKind.Acacia, DwarfRender.TreeSpecies.Acacia, 0.9f, 11);
        Tree(PlantKind.Cypress, DwarfRender.TreeSpecies.Cypress, 0.85f, 12);
        Tree(PlantKind.Cactus, DwarfRender.TreeSpecies.Cactus, 0.75f, 13);
        Tree(PlantKind.Shrub, DwarfRender.TreeSpecies.Bush, 0.55f, 4);
        Tree(PlantKind.BerryBush, DwarfRender.TreeSpecies.Bush, 0.6f, 6);
    }

    // ---- The coarsest trees (8-face blobs) once a tile is a few pixels: swapped into the tree MultiMeshes by zoom, not by
    // Godot's LOD (which in iso picks the coarsest level it has at any zoom).
    private readonly Mesh?[] _coarsest = new Mesh?[PlantInfo.KindCount];
    private bool _useCoarsest;

    /// <summary>Trees drawn with their coarsest meshes (set each frame by Main from the pixel size).</summary>
    public bool Coarsest
    {
        get => _useCoarsest;
        set
        {
            if (_useCoarsest == value) return;
            _useCoarsest = value;
            _ranged.RemoveAll(r => !IsInstanceValid(r.Node));
            foreach (var (node, part, kind) in _ranged)
                if (part == Part.Tree) node.Multimesh.Mesh = TreeMesh(kind);
        }
    }

    private Mesh TreeMesh(int kind) => _useCoarsest && _coarsest[kind] is { } m ? m : _meshes[kind];
}
