using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Colony.Core;
using Colony.Core.Fluids;
using Colony.Core.Orders;
using Colony.Core.World;
using Godot;
using static ColonyGame.MeshKit;

namespace ColonyGame;

/// <summary>
/// Draws water, water wheels, pumps and structure blueprints.
/// <para>
/// Water is meshed per section of 2x2 water blocks (32x32 columns, every level): for each wet open space in a
/// column, a surface at its water height, its corners smoothed towards the neighbouring columns' surfaces nearby
/// (rivers slope instead of stepping), and side faces where the water beside is lower (falls, a pour's edge).
/// Darker where deeper, foamy on falls; the flow goes to the shader as UV. A section rebuilds only when its water
/// visibly changes (<see cref="Water.BlockVersion"/>), within a per-frame budget. Sliced at the view level by the shader.
/// </para>
/// Wheels turn at a speed set by the power they make; blueprints are translucent ghosts.
/// </summary>
public partial class WaterView : Node3D
{
    // Meshing runs on worker threads from main-thread snapshots (Capture); finished meshes upload within a budget.
    private const double UploadBudgetMs = 1.5, CaptureBudgetMs = 1.0;
    /// <summary>Wet water (a sheet thinning towards a draining edge can be a few thousandths of a level) is drawn at least
    /// this deep, so it shows instead of vanishing into the ground's top face.</summary>
    private const float MinDrawnDepth = 0.04f;
    private const float FarTiles = 256f;              // beyond this from the camera, changed sections wait...
    private const double FarRefreshSeconds = 3.0;     // ...this long between rebuilds
    private static readonly int MaxInFlight = Math.Max(2, System.Environment.ProcessorCount - 2);

    private ColonySim _sim = null!;
    private WorldView _worldView = null!;
    private ShaderMaterial _water = null!;
    private Shader _flora = null!;
    private readonly List<ShaderMaterial> _sliced = new();
    private readonly Dictionary<(int X, int Y, int Z), (MeshInstance3D Node, long Signature, double BuiltAt)> _sections = new();
    private readonly Dictionary<(int X, int Y, int Z), long> _wanted = new();
    private readonly Dictionary<(int X, int Y, int Z), long> _border = new();
    private readonly List<((int X, int Y, int Z) Key, float Priority)> _todo = new();
    private readonly HashSet<(int X, int Y, int Z)> _inFlight = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<((int X, int Y, int Z) Key, long Signature, Faces? Mesh)> _done = new();
    private readonly List<((int X, int Y, int Z) Key, long Signature, Faces? Mesh)> _ready = new();
    private double _now;
    private Node3D _structures = null!, _surfaces = null!;
    private readonly List<(WaterWheel Wheel, Node3D Rotor)> _wheels = new();
    private int _drawnWorks = -1, _drawnSites = -1, _drawnBridges = -1, _drawnGates = -1, _drawnMachines = -1, _cutLevel = int.MinValue;
    private Material _wood = null!, _darkWood = null!, _metal = null!, _stone = null!, _brass = null!;
    private readonly Material _ghost = Overlay.Material(new Color(0.45f, 0.75f, 1f, 0.35f));
    private readonly Material _wallGhost = Overlay.Material(new Color(0.75f, 0.72f, 0.68f, 0.45f));

    public void Initialize(ColonySim sim, WorldView worldView)
    {
        _sim = sim;
        _worldView = worldView;
        _water = new ShaderMaterial { Shader = GameLooks.Shader("res://shaders/water.gdshader") };
        GameLooks.Styled(_water);
        _flora = GameLooks.Shader("res://shaders/flora.gdshader");
        _wood = Mat(new Color(0.6f, 0.43f, 0.27f));
        _darkWood = Mat(new Color(0.4f, 0.29f, 0.18f));
        _metal = Mat(new Color(0.6f, 0.62f, 0.66f));
        _stone = Mat(new Color(0.6f, 0.6f, 0.62f));
        _brass = Mat(new Color(0.78f, 0.6f, 0.3f));
        _structures = new Node3D { Name = "Waterworks" };
        AddChild(_structures);
        _surfaces = new Node3D { Name = "Surfaces" };
        AddChild(_surfaces);
        _surfaces.AddToGroup(GameLooks.SweepSkip); // water material from the start

        var world = sim.World;
        _clear = Main.StyledRender && Main.Arg("--opaque-water") == null;
        _tiles = new WaterTiles(world.Width, world.Depth, cols: _clear);
        var capMaterial = _capMaterial = new ShaderMaterial { Shader = GameLooks.Shader("res://shaders/water_cap.gdshader") };
        capMaterial.SetShaderParameter("pages", _tiles.Pages);
        capMaterial.SetShaderParameter("page_count", _tiles.PageCount);
        GameLooks.Styled(capMaterial);
        _cap = new MeshInstance3D
        {
            Name = "WaterCap",
            Mesh = new PlaneMesh { Size = new Vector2(world.Width, world.Depth) },
            MaterialOverride = capMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        AddChild(_cap);
        _water.SetShaderParameter("clear_water", _clear);
        if (_clear && Main.Arg("--no-water-shadows") == null)
        {
            // Shadows on the clear surface: a transparent next pass over the same sections, drawn after the post quad.
            _shadow = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/water_shadow_dr.gdshader"), RenderPriority = 0 };
            _water.NextPass = _shadow;
            if (DwarfRender.DwarfRenderer.Instance is { } dr) { dr.WaterShadow = _shadow; dr.WaterBody = _water; }
        }
        capMaterial.SetShaderParameter("clear_water", _clear);
    }

    // ---- Clear water (the styled look) -------------------------------------------------------------------
    // The kit's post pass sees only opaque surfaces, so water can't blend: instead its surface is left out (but for
    // glints, foam and falls) and the post pass tints whatever lies under it by how deep it lies there, clear in the
    // shallows, darker with depth (post_color.gdshader, water_*); seen through the slice it is clear water, as if
    // swimming in it. It reads that from a per-column map kept with the cap's (WaterTiles): per column, the top of its water and
    // the bottom of the stack of flooded spaces under it (a drowned hall under the sea is under water too; a dry tunnel
    // under a lake is not). Only near blocks (those the sections draw); the far blocks draw their water opaque.

    private bool _clear;
    private ShaderMaterial? _shadow;
    private bool _colBound;

    // ---- Water cut by the view level ---------------------------------------------------------------------
    // The slice hides every water surface above the cut, so a lake or flooded tunnel seen from a level below its
    // surface would vanish. A quad at the cut (like the terrain's cap) draws the water's cross-section there from an
    // R8 map: per column, how far its water stands above the cut (1/16 levels). Both maps are kept in 256x256 tiles
    // (WaterTiles), only where near wet blocks are: rebuilt over the wet blocks when the level changes, patched per block
    // when a block's water visibly changes, the touched tiles uploaded at most a few times a second.

    private const double CapUploadSeconds = 0.2;
    private WaterTiles _tiles = null!;
    private ShaderMaterial _capMaterial = null!;
    private MeshInstance3D _cap = null!;
    private int _capLevel = int.MinValue;
    private readonly Dictionary<int, int> _capVersions = new(); // wet block -> the version drawn into the cap
    private readonly HashSet<int> _capBlocks = new();           // blocks with water above the cut
    private readonly HashSet<int> _wetNow = new();
    private readonly List<int> _capGone = new();
    private bool _capChanged;
    private double _capWait;

    private void UpdateCap(double delta)
    {
        var water = _sim.Water;
        var world = _sim.World;
        int level = _worldView.ViewLevel;
        if (level != _capLevel)
        {
            _capLevel = level;
            _tiles.Clear();
            _capBlocks.Clear();
            _capVersions.Clear();
            _capChanged = true;
            _capWait = 0; // show the new level at once
            _cap.Position = new Vector3(world.Width / 2f, level + 1.02f, world.Depth / 2f); // just over a floor at the cut
        }
        _wetNow.Clear();
        foreach (int bi in _nearWet) // the cut shows water where the sections draw; far blocks are sliced like the ground
        {
            _wetNow.Add(bi);
            int v = water.BlockVersion(bi) * 4 + (world.ShowAll ? 1 : 0) + (world.Fogged(bi % world.ChunksX * Chunk.Size, bi / world.ChunksX * Chunk.Size) ? 2 : 0); // (dev "Reveal everything": cavern lakes show; the fog of war hides a block's water)
            bool drawn = _capVersions.TryGetValue(bi, out int had);
            if (drawn && had == v) continue;
            if (!drawn) _tiles.AddBlock(bi % world.ChunksX * Chunk.Size, bi / world.ChunksX * Chunk.Size);
            _capVersions[bi] = v;
            _capChanged |= CapBlock(bi, dry: false);
        }
        if (_capVersions.Count > _wetNow.Count) // some blocks dried out (or left the near blocks)
        {
            _capGone.Clear();
            foreach (int bi in _capVersions.Keys)
                if (!_wetNow.Contains(bi)) _capGone.Add(bi);
            foreach (int bi in _capGone)
            {
                _capVersions.Remove(bi);
                _capChanged |= CapBlock(bi, dry: true);
                _tiles.RemoveBlock(bi % world.ChunksX * Chunk.Size, bi / world.ChunksX * Chunk.Size);
            }
        }
        _capWait -= delta;
        if (!_capChanged || _capWait > 0) return;
        _capChanged = false;
        _capWait = CapUploadSeconds;
        bool made = _tiles.Upload();
        _cap.Visible = _capBlocks.Count > 0 && _tiles.Cap != null;
        if (made) _capMaterial.SetShaderParameter("cells", _tiles.Cap);
        if (!_clear || _tiles.Col == null) return;
        if ((made || !_colBound) && DwarfRender.DwarfRenderer.Instance?.Post is { } post)
        {
            post.SetShaderParameter("water_cols", _tiles.Col);
            post.SetShaderParameter("water_pages", _tiles.Pages);
            post.SetShaderParameter("water_map", new Vector2(world.Width, world.Depth));
            post.SetShaderParameter("water_on", true);
            post.SetShaderParameter("water_cut", (float)(_capLevel + 1));
            // Tinted the far blocks' water colour, lit as they are, so near and far water are one blue.
            DwarfRender.DwarfRenderer.Instance!.WaterAlbedo = WorldView.TileColor(Colony.Core.Meshing.FarMesher.Water);
            _colBound = true;
        }
    }

    /// <summary>Redraws one block's 16x16 columns into the cap; true if a texel changed.</summary>
    private bool CapBlock(int bi, bool dry)
    {
        var world = _sim.World;
        var water = _sim.Water;
        int x0 = bi % world.ChunksX * Chunk.Size, y0 = bi / world.ChunksX * Chunk.Size;
        float cut = _capLevel + 1;
        bool changed = false, any = false;
        for (int y = y0; y < Math.Min(y0 + Chunk.Size, world.Depth); y++)
        for (int x = x0; x < Math.Min(x0 + Chunk.Size, world.Width); x++)
        {
            byte value = 0;
            float top = 0, bottom = 0;
            bool stack = false;
            int spans = dry ? 0 : water.SpanCount(x, y);
            for (int k = 0; k < spans; k++)
            {
                var (floor, _, surface) = water.Span(x, y, k);
                if (floor > cut) break; // spans come lowest first: the rest are above the cut (sliced away)
                // Clear water: the flooded spaces stacked under the top one, up to its surface (a dry space breaks the stack).
                // A dry space above keeps the water under it: the open sky over a sea, between its surface and a sky island's
                // underside, is a span of its own (and the air over the island another), and clearing the column there
                // left the sea untinted in the island's shape.
                // The top is kept as is, above the cut too: the post pass clamps it to the cut, and how far the real
                // surface stands over the cut darkens the water seen through the slice (less light that far down).
                if (surface is { } w && w > floor + 0.02f) { if (!stack) bottom = floor; stack = true; top = w; }
                else stack = false;
                // The open space the cut passes through (or that rests on the cut level's floor), wet above the cut.
                if (surface is { } s && s > cut + 0.03f) value = (byte)Math.Clamp((int)MathF.Round((s - cut) * 16f), 1, 255);
            }
            if (_clear) changed |= _tiles.SetCol(x, y, top, bottom);
            changed |= _tiles.SetCap(x, y, value);
            any |= value != 0;
        }
        if (any) _capBlocks.Add(bi);
        else _capBlocks.Remove(bi);
        return changed;
    }

    private ShaderMaterial Mat(Color c)
    {
        var m = new ShaderMaterial { Shader = _flora };
        m.SetShaderParameter("albedo", c);
        m.SetShaderParameter("tint_mix", 0f);
        m.SetShaderParameter("object_id", (float)DwarfRender.GlyphAtlas.Prop);
        GameLooks.Styled(m);
        m.SetShaderParameter("instanced", false);
        _sliced.Add(m);
        return m;
    }

    /// <summary>Water sections still waiting to be meshed (for loading progress).</summary>
    public int PendingSections { get; private set; }

    /// <summary>Main-thread time spent on water (meshing, cap) since the last reset, and frames counted (bench).</summary>
    public double MeshMs, CapMs;
    public int Frames, SectionsBuilt, Backlog;

    public override void _ExitTree()
    {
        if (DwarfRender.DwarfRenderer.Instance is { } r && r.WaterShadow == _shadow) { r.WaterShadow = null!; r.WaterBody = null!; }
        // The renderer can outlive this view (worlds swap by scene reload): let go of the column texture.
        if (_colBound && DwarfRender.DwarfRenderer.Instance?.Post is { } post)
        {
            post.SetShaderParameter("water_on", false);
            DwarfRender.DwarfRenderer.Instance!.WaterAlbedo = null;
            post.SetShaderParameter("water_cols", default);
            post.SetShaderParameter("water_pages", default);
        }
        _colBound = false;
    }

    public override void _Process(double delta)
    {
        using var _viewTime = FrameTimes.Time(FrameTimes.Water);
        if (_sim == null) return;
        _now += delta;
        int level = _worldView.ViewLevel;
        if (level != _cutLevel)
        {
            _cutLevel = level;
            _water.SetShaderParameter("cut_height", (float)(level + 1));
            _shadow?.SetShaderParameter("cut_height", (float)(level + 1));
            foreach (var m in _sliced) m.SetShaderParameter("cut_height", (float)(level + 1));
            if (_colBound && DwarfRender.DwarfRenderer.Instance?.Post is { } post) post.SetShaderParameter("water_cut", (float)(level + 1));
        }
        if (_sim.WaterReady) // nothing to mesh until the generated water has settled
        {
            var watch = Stopwatch.StartNew();
            RefreshNearWet();
            UpdateWater(); // far out no near block shows: the far blocks draw the water, and the sections go
            MeshMs += watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            UpdateCap(delta);
            CapMs += watch.Elapsed.TotalMilliseconds;
            Frames++;
        }
        if (_sim.Waterworks.Version != _drawnWorks || _sim.Constructions.Version != _drawnSites || _sim.Drawbridges.Version != _drawnBridges || _sim.Gates.Version != _drawnGates || _sim.Machinery.Version != _drawnMachines) RebuildStructures();
        foreach (var (wheel, rotor) in _wheels)
            rotor.RotateObjectLocal(Vector3.Forward, (float)delta * (0.2f + wheel.Power * 0.25f));
    }

    // ---- Water round the camera ---------------------------------------------------------------------------
    // Water is drawn as sections only where the world view draws its sections (the near blocks it shows); everywhere else
    // its far blocks draw the water coarsely. Which water blocks there are wet is cached, refreshed when the shown blocks
    // or the wet set change, so nothing here walks the map's water.

    private readonly List<int> _nearWet = new();
    private int _nearWetShown = -1, _nearWetSet = -1;

    private void RefreshNearWet()
    {
        var water = _sim.Water;
        if (_worldView.ShownVersion == _nearWetShown && water.WetSetVersion == _nearWetSet) return;
        _nearWetShown = _worldView.ShownVersion;
        _nearWetSet = water.WetSetVersion;
        _nearWet.Clear();
        var world = _sim.World;
        foreach (var (x0, y0) in _worldView.ShownBlocks())
            for (int by = y0 >> Chunk.Shift; by < Math.Min(y0 + WorldView.FarBlock, world.Depth + Chunk.Mask) >> Chunk.Shift; by++)
            for (int bx = x0 >> Chunk.Shift; bx < Math.Min(x0 + WorldView.FarBlock, world.Width + Chunk.Mask) >> Chunk.Shift; bx++)
            {
                int bi = by * world.ChunksX + bx;
                if (water.IsWetBlock(bi)) _nearWet.Add(bi);
            }
    }

    // ---- Water -------------------------------------------------------------------------------------------

    private void UpdateWater()
    {
        var water = _sim.Water;
        var world = _sim.World;
        // What each wet section (2x2 blocks of 16x16 columns) should look like now: its blocks' versions, and its
        // neighbouring blocks' (surfaces are smoothed across section borders, and falls drawn against them).
        _wanted.Clear();
        foreach (int bi in _nearWet)
        {
            int bx = bi % world.ChunksX, by = bi / world.ChunksX;
            var key = (bx >> 1, by >> 1, 0);
            _wanted[key] = _wanted.GetValueOrDefault(key, 17) * 31 + water.BlockVersion(bi) * 7919L + bi + (world.ShowAll ? 1_000_003L : 0) + (world.Fogged(bx * Chunk.Size, by * Chunk.Size) ? 2_000_029L : 0);
        }
        _border.Clear();
        foreach (var (key, _) in _wanted)
        {
            long sig = 0;
            for (int by = key.Y * 2 - 1; by <= key.Y * 2 + 2; by++)
            for (int bx = key.X * 2 - 1; bx <= key.X * 2 + 2; bx++)
            {
                if (bx < 0 || by < 0 || bx >= world.ChunksX || by >= world.ChunksY) continue;
                if (bx >> 1 == key.X && by >> 1 == key.Y) continue;
                sig = sig * 37 + water.BlockVersion(by * world.ChunksX + bx);
            }
            _border[key] = sig;
        }
        foreach (var (key, extra) in _border) _wanted[key] = _wanted[key] * 41 + extra;
        // Dried-out sections go.
        var gone = new List<(int, int, int)>();
        foreach (var (key, (node, _, _)) in _sections)
            if (!_wanted.ContainsKey(key))
            {
                node.QueueFree();
                gone.Add(key);
            }
        foreach (var key in gone) _sections.Remove(key);

        // Finished meshes from the workers go up within a budget (a mesh made for an older state still beats none).
        while (_done.TryDequeue(out var job)) _ready.Add(job);
        var clock = Stopwatch.StartNew();
        int applied = 0;
        for (; applied < _ready.Count && (applied == 0 || clock.Elapsed.TotalMilliseconds < UploadBudgetMs); applied++)
        {
            var job = _ready[applied];
            _inFlight.Remove(job.Key);
            if (!_wanted.ContainsKey(job.Key)) continue; // dried out meanwhile
            _sections.TryGetValue(job.Key, out var have);
            if (have.Node is null)
            {
                have.Node = new MeshInstance3D { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                _surfaces.AddChild(have.Node);
            }
            have.Node.Mesh = job.Mesh?.ToMesh(_water);
            _sections[job.Key] = (have.Node, job.Signature, _now);
            SectionsBuilt++;
        }
        _ready.RemoveRange(0, applied);

        // What to (re)build: sections never drawn first, then changed ones, nearest the camera first; changes far
        // from it wait a while (at that distance a sixteenth of a level can't be seen), and waiting raises a
        // section's turn so none starves.
        var eye = GetViewport().GetCamera3D()?.GlobalPosition ?? Vector3.Zero;
        _todo.Clear();
        int unbuilt = 0;
        foreach (var (key, sig) in _wanted)
        {
            if (_inFlight.Contains(key)) continue;
            float dist = new Vector2(key.X * 32 + 16 - eye.X, key.Y * 32 + 16 - eye.Z).Length();
            if (!_sections.TryGetValue(key, out var have))
            {
                unbuilt++;
                _todo.Add((key, dist - 1e6f));
                continue;
            }
            if (have.Signature == sig) continue;
            double age = _now - have.BuiltAt;
            if (dist > FarTiles && age < FarRefreshSeconds) continue;
            _todo.Add((key, dist - (float)age * 100f));
        }
        _todo.Sort((a, b) => a.Priority.CompareTo(b.Priority));
        Backlog = _todo.Count;
        PendingSections = unbuilt + _inFlight.Count(k => !_sections.ContainsKey(k));
        clock.Restart();
        foreach (var (key, _) in _todo)
        {
            if (_inFlight.Count >= MaxInFlight || clock.Elapsed.TotalMilliseconds > CaptureBudgetMs) break;
            var snap = Capture(key.X, key.Y);
            long sig = _wanted[key];
            _inFlight.Add(key);
            Task.Run(() => _done.Enqueue((key, sig, BuildSection(snap))));
        }
    }

    // ---- Section meshing (worker threads) ------------------------------------------------------------------

    /// <summary>
    /// The spans of a section's columns plus a one-column border, copied on the main thread so a worker can mesh
    /// them while the water steps on. Every open cell lies in some span, so "is this cell solid" is "is it in no
    /// span". Columns whose block has no spans yet are read from the world over the section's wet height range.
    /// </summary>
    private sealed class WaterSnap
    {
        public const int N = 34;
        public int X0, Y0, Width, Depth;
        public readonly int[] Start = new int[N * N + 1];
        public readonly List<int> Floor = new(), Ceil = new();
        public readonly List<float> Surface = new(), FlowX = new(), FlowY = new(); // surface NaN: dry

        public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Depth;

        public int Find(int x, int y, int z)
        {
            int c = (y - Y0) * N + (x - X0);
            for (int s = Start[c]; s < Start[c + 1]; s++)
                if (Floor[s] <= z && z < Ceil[s]) return s;
            return -1;
        }

        public bool IsSolid(int x, int y, int z) => Find(x, y, z) < 0;

        public float? SurfaceAt(int x, int y, int z) => Find(x, y, z) is var s and >= 0 && !float.IsNaN(Surface[s]) ? Surface[s] : null;
    }

    private WaterSnap Capture(int sx, int sy)
    {
        var world = _sim.World;
        var water = _sim.Water;
        var snap = new WaterSnap { X0 = sx * 32 - 1, Y0 = sy * 32 - 1, Width = world.Width, Depth = world.Depth };
        // The section's wet height range (for columns read from the world).
        int zLo = int.MaxValue, zHi = int.MinValue;
        for (int y = sy * 32; y < Math.Min(sy * 32 + 32, world.Depth); y++)
        for (int x = sx * 32; x < Math.Min(sx * 32 + 32, world.Width); x++)
            for (int k = 0, n = water.SpanCount(x, y); k < n; k++)
                if (water.Span(x, y, k) is (var f, _, { } h))
                {
                    zLo = Math.Min(zLo, f);
                    zHi = Math.Max(zHi, (int)MathF.Ceiling(h));
                }
        for (int j = 0; j < WaterSnap.N; j++)
        for (int i = 0; i < WaterSnap.N; i++)
        {
            int x = snap.X0 + i, y = snap.Y0 + j;
            snap.Start[j * WaterSnap.N + i] = snap.Floor.Count;
            if (!snap.InBounds(x, y)) continue;
            int spans = water.SpanCount(x, y);
            bool inner = i > 0 && j > 0 && i < WaterSnap.N - 1 && j < WaterSnap.N - 1;
            for (int k = 0; k < spans; k++)
            {
                var (floor, ceil, surface) = water.Span(x, y, k);
                snap.Floor.Add(floor);
                snap.Ceil.Add(ceil);
                // The thinnest film the sim counts as wet is drawn at least MinDrawnDepth deep (clear of the ground's face).
                snap.Surface.Add(surface is { } sf ? MathF.Max(sf, floor + MinDrawnDepth) : float.NaN);
                var (fx, fy) = inner && surface != null ? water.FlowAt(x, y, floor) : (0f, 0f);
                snap.FlowX.Add(fx);
                snap.FlowY.Add(fy);
            }
            if (spans > 0 || zLo > zHi) continue;
            // No spans here (a dry block never built, or just dug): open runs straight from the world.
            int top = Math.Min(zHi + 1, world.Height - 1);
            for (int z = Math.Max(0, zLo - 2); z <= top; z++)
            {
                if (world.IsSolid(x, y, z)) continue;
                int start = z;
                while (z + 1 <= top && !world.IsSolid(x, y, z + 1)) z++;
                snap.Floor.Add(start);
                snap.Ceil.Add(z + 1);
                snap.Surface.Add(float.NaN);
                snap.FlowX.Add(0);
                snap.FlowY.Add(0);
            }
        }
        snap.Start[WaterSnap.N * WaterSnap.N] = snap.Floor.Count;
        return snap;
    }

    /// <summary>
    /// The water surface a neighbouring column shows at about height <paramref name="h"/>: the surface of its open
    /// space around that height, if it's wet and within half a level (closer is the same sheet of water; further
    /// is a fall or a pool below, which shouldn't be smoothed into this one).
    /// </summary>
    private static float? NearSurface(WaterSnap w, int x, int y, float h)
    {
        if (!w.InBounds(x, y)) return null;
        int z = Math.Max(0, (int)MathF.Floor(h - 0.01f));
        var s = w.SurfaceAt(x, y, z) ?? (z > 0 ? w.SurfaceAt(x, y, z - 1) : null);
        return s is { } v && MathF.Abs(v - h) < 0.5f ? v : null;
    }

    /// <summary>
    /// A section's water (worker thread): for every wet open space in each column, a surface at its water height
    /// whose corners are averaged with the neighbouring columns' surfaces nearby (so a river's surface slopes
    /// smoothly instead of in steps), and side faces where the water beside it is lower or there is none (falls, the
    /// edge of a pour). Darker where deeper; foamy on falls and where water pours over them; UV carries the flow.
    /// </summary>
    private static Faces? BuildSection(WaterSnap w)
    {
        var faces = new Faces();
        int x0 = w.X0 + 1, y0 = w.Y0 + 1;
        for (int y = y0; y < Math.Min(y0 + 32, w.Depth); y++)
        for (int x = x0; x < Math.Min(x0 + 32, w.Width); x++)
        {
            int c = (y - w.Y0) * WaterSnap.N + (x - w.X0);
            for (int s = w.Start[c]; s < w.Start[c + 1]; s++)
            {
                int floor = w.Floor[s], ceil = w.Ceil[s];
                float h = w.Surface[s];
                if (float.IsNaN(h)) continue;
                float depth = h - floor;
                var flow = new Vector2(w.FlowX[s], w.FlowY[s]);
                // Sides first: where the water beside is lower (or absent), and whether it pours over the edge.
                bool pours = false;
                for (int d = 0; d < 4; d++)
                {
                    int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), ny = y + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (!w.InBounds(nx, ny))
                    {
                        // The edge of the world: the water's cross-section, floor to surface, like the ground's cut face
                        // there (else the sea stands open to the side). Green flags it; UV.x carries the surface height,
                        // so the shader darkens it with depth.
                        Side(faces, x, y, d, floor, h, new Color(0, 1, 0, 0), new Vector2(h, 0));
                        continue;
                    }
                    int zTop = Math.Max(floor, (int)MathF.Floor(h - 0.01f));
                    if (w.IsSolid(nx, ny, zTop)) continue; // a bank: the ground shows through
                    // The neighbour's water (or its floor) at the top of ours.
                    float lo;
                    if (w.SurfaceAt(nx, ny, zTop) is { } hn) lo = hn;
                    else
                    {
                        int fz = zTop;
                        while (fz > floor && !w.IsSolid(nx, ny, fz - 1) && w.SurfaceAt(nx, ny, fz - 1) is null) fz--;
                        lo = w.SurfaceAt(nx, ny, fz - 1) is { } below && fz > floor ? below : fz;
                    }
                    lo = MathF.Max(lo, floor);
                    if (lo >= h - 0.03f) continue;
                    bool fall = h - lo > 0.35f;
                    pours |= fall;
                    var col = new Color(Shallow(h - lo), 0, 0, fall ? 0.7f : 0.15f);
                    Side(faces, x, y, d, lo, h, col, new Vector2(0, -1.2f)); // falling water streams down
                }
                // Surface, smoothed at the corners towards neighbours on the same sheet of water.
                if (h >= ceil - 0.01f) continue; // a flooded tunnel: no open surface
                float Corner(int cx, int cy)
                {
                    float sum = h;
                    int n = 1;
                    for (int dy = -1; dy <= 0; dy++)
                    for (int dx = -1; dx <= 0; dx++)
                    {
                        int nx = cx + dx, ny = cy + dy;
                        if (nx == x && ny == y) continue;
                        if (NearSurface(w, nx, ny, h) is { } v)
                        {
                            sum += v;
                            n++;
                        }
                    }
                    return sum / n;
                }
                float h00 = Corner(x, y), h10 = Corner(x + 1, y), h11 = Corner(x + 1, y + 1), h01 = Corner(x, y + 1);
                var color = new Color(Shallow(depth), 0, 0, pours ? 0.35f : 0f);
                faces.Add(new Vector3(x, h00, y), new Vector3(x + 1, h10, y), new Vector3(x + 1, h11, y + 1), new Vector3(x, h01, y + 1),
                    Vector3.Up, color, flow);
            }
        }
        return faces.Count == 0 ? null : faces;
    }

    /// <summary>Vertex colour red: 1 for shallow water, falling towards 0 (deep blue) by about four levels down.</summary>
    private static float Shallow(float depth) => Mathf.Clamp(1f - depth / 4f, 0f, 1f);

    private static void Side(Faces faces, int x, int y, int d, float lo, float hi, Color c, Vector2 uv)
    {
        switch (d)
        {
            case 0: faces.Add(new(x + 1, lo, y), new(x + 1, lo, y + 1), new(x + 1, hi, y + 1), new(x + 1, hi, y), Vector3.Right, c, uv); break;
            case 1: faces.Add(new(x, lo, y + 1), new(x, lo, y), new(x, hi, y), new(x, hi, y + 1), Vector3.Left, c, uv); break;
            case 2: faces.Add(new(x + 1, lo, y + 1), new(x, lo, y + 1), new(x, hi, y + 1), new(x + 1, hi, y + 1), Vector3.Back, c, uv); break;
            default: faces.Add(new(x, lo, y), new(x + 1, lo, y), new(x + 1, hi, y), new(x, hi, y), Vector3.Forward, c, uv); break;
        }
    }

    /// <summary>Quads collected for one mesh surface.</summary>
    private sealed class Faces
    {
        private readonly List<Vector3> _verts = new(), _normals = new();
        private readonly List<Color> _colors = new();
        private readonly List<Vector2> _uvs = new();
        public int Count => _verts.Count;

        public void Add(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, Color color, Vector2 uv)
        {
            _verts.Add(a); _verts.Add(b); _verts.Add(c); _verts.Add(d);
            for (int k = 0; k < 4; k++)
            {
                _normals.Add(normal);
                _colors.Add(color);
                _uvs.Add(uv);
            }
        }

        public void AddTo(ArrayMesh mesh)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = _verts.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = _normals.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = _colors.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = _uvs.ToArray();
            var indices = new int[_verts.Count / 4 * 6];
            for (int q = 0, v = 0; v < _verts.Count; q += 6, v += 4)
            {
                indices[q] = v; indices[q + 1] = v + 1; indices[q + 2] = v + 2;
                indices[q + 3] = v; indices[q + 4] = v + 2; indices[q + 5] = v + 3;
            }
            arrays[(int)Mesh.ArrayType.Index] = indices;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        }

        /// <summary>The quads as a one-surface mesh (main thread).</summary>
        public ArrayMesh ToMesh(Material material)
        {
            var mesh = new ArrayMesh();
            AddTo(mesh);
            mesh.SurfaceSetMaterial(0, material);
            return mesh;
        }
    }

    // ---- Wheels, pumps, blueprints ------------------------------------------------------------------------

    private void RebuildStructures()
    {
        _drawnWorks = _sim.Waterworks.Version;
        _drawnSites = _sim.Constructions.Version;
        _drawnBridges = _sim.Drawbridges.Version;
        _drawnGates = _sim.Gates.Version;
        _drawnMachines = _sim.Machinery.Version;
        foreach (var child in _structures.GetChildren()) child.QueueFree();
        _wheels.Clear();
        foreach (var wheel in _sim.Waterworks.Wheels)
        {
            var (node, rotor) = WheelNode(wheel.Cell, wheel.Facing, null);
            _structures.AddChild(node);
            _wheels.Add((wheel, rotor));
        }
        foreach (var pump in _sim.Waterworks.Heads()) // (a stack is drawn whole from its head)
            _structures.AddChild(pump.Stack
                ? PumpStackNode(pump.Cell, pump.Facing, pump.Bodies, true, _sim.Constructions.At(pump.Cell.Offset(0, 0, pump.Bodies)) is not { Kind: StructureKind.Pump }, null)
                : PumpNode(pump.Cell, pump.Facing, null));
        foreach (var boiler in _sim.Waterworks.Boilers) _structures.AddChild(BoilerNode(boiler.Cell, boiler.Facing, boiler.Magma, null));
        foreach (var pipe in _sim.Waterworks.Pipes) _structures.AddChild(PipeNode(pipe, null));
        foreach (var bridge in _sim.Drawbridges.All)
            if (bridge.Lanes.Count > 0)
                _structures.AddChild(DrawbridgeNode(bridge.Facing, bridge.Lanes.Select(l => (l.Hinge, l.Length, l.Built)).ToList(), bridge.Raised, bridge.Material, null, bridge.Retracts));
        foreach (var gate in _sim.Gates.All) _structures.AddChild(GateNode(gate));
        foreach (var c in _sim.Machinery.Consoles) _structures.AddChild(ConsoleNode(c.Cell, null));
        foreach (var t in _sim.Machinery.Traps) _structures.AddChild(TrapNode(t.Cell, t.Stage, t.Caught >= 0, null));
        foreach (var bp in _sim.Constructions.All)
        {
            switch (bp.Kind)
            {
                case StructureKind.Console:
                    _structures.AddChild(ConsoleNode(bp.Cell, _ghost));
                    break;
                case StructureKind.Trap when _sim.Machinery.TrapAt(bp.Cell) is null:
                    _structures.AddChild(TrapNode(bp.Cell, TrapStage.Set, false, _ghost));
                    break;
                case StructureKind.Wall:
                    _structures.AddChild(new MeshInstance3D
                    {
                        Mesh = new BoxMesh { Size = Vector3.One * 0.96f },
                        MaterialOverride = _wallGhost,
                        Position = SimSpace.TileCenter(bp.Cell),
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    });
                    break;
                case StructureKind.WaterWheel:
                    _structures.AddChild(WheelNode(bp.Cell, bp.Facing, _ghost).Node);
                    break;
                case StructureKind.Pump when bp.Material == Constructions.PumpStackCode:
                {
                    // A body of a stack still to build: the bottom one with its intake, the top one with its outlet.
                    var at = bp.Target;
                    bool bottom = !bp.Remote; // (the bodies above are built from the bottom's cell)
                    bool top = _sim.Constructions.At(at.Offset(0, 0, 1)) is not { Kind: StructureKind.Pump } && _sim.Waterworks.At(at.Offset(0, 0, 1)) is not Pump;
                    _structures.AddChild(PumpStackNode(at, bp.Facing, 1, bottom, top, _ghost));
                    break;
                }
                case StructureKind.Pump:
                    _structures.AddChild(PumpNode(bp.Cell, bp.Facing, _ghost));
                    break;
                case StructureKind.Boiler or StructureKind.MagmaBoiler:
                    _structures.AddChild(BoilerNode(bp.Cell, bp.Facing, bp.Kind == StructureKind.MagmaBoiler, _ghost));
                    break;
                case StructureKind.Pipe:
                    _structures.AddChild(PipeNode(bp.Target, _ghost)); // (a length over a gap is built from its anchor: drawn where it goes)
                    break;
                case StructureKind.Drawbridge when !Drawbridges.IsCode(bp.Material): // (a lane of one planned now is drawn with its drawbridge)
                    _structures.AddChild(DrawbridgeNode(bp.Cell, bp.Facing, Math.Max(1, Colony.Core.Orders.Drawbridges.SpanAt(_sim.World, bp.Cell, bp.Facing).Length), false, _ghost));
                    break;
            }
        }
    }

    private Node3D? _preview;
    private (StructureKind Kind, TilePos Cell, int Facing, bool Ok)? _previewed;
    private (int Width, int Material) _previewedLook = (1, 0);
    private readonly Material _previewOk = Overlay.Material(new Color(0.3f, 1f, 0.4f, 0.45f));
    private readonly Material _previewBad = Overlay.Material(new Color(1f, 0.3f, 0.25f, 0.45f));

    /// <summary>
    /// The wheel or pump the player is about to place, drawn as its model turned the way it will face (green where it
    /// can go, red where it cannot), so the orientation shows before the click; null hides it.
    /// </summary>
    public void ShowPreview((StructureKind Kind, TilePos Cell, int Facing, bool Ok)? what) => ShowPreview(what, 1, DoorMaterials.Wood);

    /// <summary>As above, a drawbridge of <paramref name="width"/> lanes of a stuff.</summary>
    public void ShowPreview((StructureKind Kind, TilePos Cell, int Facing, bool Ok)? what, int width, int material)
    {
        if (what is { Kind: not (StructureKind.WaterWheel or StructureKind.Pump or StructureKind.Boiler or StructureKind.MagmaBoiler or StructureKind.Pipe or StructureKind.Drawbridge) }) what = null;
        if (what is not { Kind: StructureKind.Drawbridge }) (width, material) = (1, 0);
        if (Nullable.Equals(what, _previewed) && (width, material) == _previewedLook) return;
        _previewed = what;
        _previewedLook = (width, material);
        if (_preview != null)
        {
            RemoveChild(_preview);
            _preview.QueueFree();
            _preview = null;
        }
        if (what is not { } w) return;
        var ghost = w.Ok ? _previewOk : _previewBad;
        _preview = w.Kind switch
        {
            StructureKind.WaterWheel => WheelNode(w.Cell, w.Facing, ghost).Node,
            StructureKind.Boiler or StructureKind.MagmaBoiler => BoilerNode(w.Cell, w.Facing, w.Kind == StructureKind.MagmaBoiler, ghost),
            StructureKind.Pipe => PipeNode(w.Cell, ghost),
            StructureKind.Drawbridge => DrawbridgeNode(w.Facing, Drawbridges.LaneHinges(w.Cell, w.Facing, width)
                .Select(h => (h, Math.Max(1, Drawbridges.SpanAt(_sim.World, h, w.Facing).Length), false)).ToList(), false, material, ghost),
            _ => PumpNode(w.Cell, w.Facing, ghost),
        };
        _preview.Name = "PlacementPreview";
        AddChild(_preview);
    }

    /// <summary>Godot yaw for a facing (0..3: +x, +y, -x, -y in sim space).</summary>
    private static float Yaw(int facing) => -facing * Mathf.Pi / 2;

    /// <summary>A paddle wheel whose axle runs across the facing direction, on a timber frame.</summary>
    private (Node3D Node, Node3D Rotor) WheelNode(TilePos cell, int facing, Material? ghost)
    {
        var node = new Node3D { Position = new Vector3(cell.X + 0.5f, cell.Z, cell.Y + 0.5f), Rotation = new Vector3(0, Yaw(facing), 0) };
        var frame = new Parts();
        foreach (float z in new[] { -0.45f, 0.45f })
        {
            frame.Add(Box(0.1f, 1.0f, 0.1f), At(0, 0.5f, z), _darkWood);
            frame.Add(Box(0.14f, 0.14f, 0.14f), At(0, 0.95f, z), _metal);
        }
        node.AddChild(new MeshInstance3D { Mesh = Compose(frame), MaterialOverride = ghost });
        var rotorParts = new Parts();
        rotorParts.Add(Cyl(0.06f, 0.95f, 8), AlongZ(0, 0, 0), _metal);
        rotorParts.Add(Ring(0.7f, 0.78f, 18), At(0, 0, -0.3f, Mathf.Pi / 2), _wood);
        rotorParts.Add(Ring(0.7f, 0.78f, 18), At(0, 0, 0.3f, Mathf.Pi / 2), _wood);
        for (int k = 0; k < 8; k++)
        {
            float a = k * Mathf.Tau / 8;
            rotorParts.Add(Box(0.05f, 0.72f, 0.05f), At(Mathf.Cos(a) * 0.36f, Mathf.Sin(a) * 0.36f, 0, 0, 0, a - Mathf.Pi / 2), _darkWood);
            rotorParts.Add(Box(0.08f, 0.22f, 0.66f), At(Mathf.Cos(a) * 0.78f, Mathf.Sin(a) * 0.78f, 0, 0, 0, a), _wood); // paddle
        }
        var rotor = new MeshInstance3D { Mesh = Compose(rotorParts), Position = new Vector3(0, 0.95f, 0), MaterialOverride = ghost };
        node.AddChild(rotor);
        return (node, rotor);
    }

    /// <summary>An Archimedes screw in a trough, rising from the cell towards the outlet ahead and one level up.</summary>
    private Node3D PumpNode(TilePos cell, int facing, Material? ghost)
    {
        var node = new Node3D { Position = new Vector3(cell.X + 0.5f, cell.Z, cell.Y + 0.5f), Rotation = new Vector3(0, Yaw(facing), 0) };
        var p = new Parts();
        float tilt = Mathf.Atan2(1f, 1f); // one up per one ahead
        var along = Basis.FromEuler(new Vector3(0, 0, -Mathf.Pi / 2 + tilt));
        p.Add(Cyl(0.16f, 1.5f, 10), new Transform3D(along, new Vector3(0.5f, 0.6f, 0)), _wood); // the tube
        for (int k = 0; k < 6; k++) // helix bands
            p.Add(Ring(0.15f, 0.2f, 12), new Transform3D(along, new Vector3(0.5f, 0.6f, 0) + along.Y * (-0.6f + k * 0.24f)), _brass);
        p.Add(Box(0.5f, 0.3f, 0.5f), At(-0.05f, 0.15f, 0), _stone); // intake housing
        p.Add(Box(0.4f, 0.12f, 0.5f), At(1.0f, 1.12f, 0), _darkWood); // outlet spout
        p.Add(Cyl(0.12f, 0.2f, 10), AlongZ(1.0f, 1.25f, 0.28f), _metal); // gear box
        node.AddChild(new MeshInstance3D { Mesh = Compose(p), MaterialOverride = ghost });
        return node;
    }

    /// <summary>
    /// A pump stack (local +x toward the water): an upright screw casing a level, banded in brass on timber posts; the bottom
    /// body on a stone foot with its gearbox and an intake elbow reaching ahead and down into the water a level below; the top
    /// body with an outlet elbow out behind it, turned down as a spout.
    /// </summary>
    private Node3D PumpStackNode(TilePos bottom, int facing, int bodies, bool intake, bool outlet, Material? ghost)
    {
        var node = new Node3D { Position = new Vector3(bottom.X + 0.5f, bottom.Z, bottom.Y + 0.5f), Rotation = new Vector3(0, Yaw(facing), 0) };
        var p = new Parts();
        int dx = Waterworks.Dx(facing), dy = Waterworks.Dy(facing);
        bool pipeOut = outlet && PipeAt(bottom.Offset(-dx, -dy, bodies - 1));
        // Where it draws from (Waterworks.FeedCell, the sim's own rule): a pipe ahead and a level down, straight ahead, or under it.
        var feed = intake ? Waterworks.FeedCell(bottom, facing, PipeAt, c => !_sim.World.InBounds(c) || TileInfo.IsSolid(_sim.World.Get(c))) : null;
        bool pipeIn = feed == bottom.Offset(dx, dy, -1), pipeAhead = feed == bottom.Offset(dx, dy, 0), pipeUnder = feed == bottom.Offset(0, 0, -1);
        for (int k = 0; k < bodies; k++)
        {
            float y = k;
            p.Add(Cyl(0.22f, 1.0f, 8), At(0, y + 0.5f, 0), _wood);                          // the casing
            foreach (float band in new[] { 0.12f, 0.5f, 0.88f }) p.Add(Ring(0.21f, 0.25f, 12), At(0, y + band, 0), _brass);
            foreach (var (x, z) in new[] { (-0.24f, -0.24f), (0.24f, -0.24f), (-0.24f, 0.24f), (0.24f, 0.24f) })
                p.Add(Box(0.06f, 1.0f, 0.06f), At(x, y + 0.5f, z), _darkWood);               // its frame
            p.Add(Cyl(0.03f, 1.0f, 6), At(0, y + 0.5f, 0.27f), _metal);                       // the drive shaft up its side
        }
        if (intake)
        {
            p.Add(Box(0.62f, 0.1f, 0.62f), At(0, 0.05f, 0), _stone);                         // a stone foot
            p.Add(Cyl(0.13f, 0.14f, 10), AlongZ(0, 0.32f, 0.34f), _brass);                    // the gearbox
            if (pipeUnder)
            {
                // Standing on a pipe's end: the intake drops straight through the foot into its joint, a collar where they meet.
                p.Add(Cyl(0.075f, 0.62f, 8), At(0, -0.2f, 0), _metal);
                p.Add(Cyl(0.1f, 0.07f, 10), At(0, -0.5f, 0), _brass);
            }
            else if (pipeAhead)
            {
                // A pipe ahead on its own level: the intake runs out level into that pipe's joint, a collar at the joint.
                p.Add(Cyl(0.075f, 0.62f, 8), AlongX(0.52f, 0.22f, 0), _metal);
                p.Add(Cyl(0.1f, 0.07f, 10), new Transform3D(new Basis(Vector3.Back, Mathf.Pi / 2), new Vector3(0.84f, 0.22f, 0)), _brass);
            }
            else
            {
            p.Add(Cyl(0.075f, 0.78f, 8), AlongX(0.6f, 0.22f, 0), _metal);                     // intake pipe out ahead...
            p.Add(Ball(0.095f), At(1.0f, 0.22f, 0), _brass);                                  // ...its elbow...
            if (pipeIn)
            {
                // Set on a pipe's end: down into its joint, a brass collar where they meet.
                p.Add(Cyl(0.075f, 0.88f, 8), At(1.0f, -0.22f, 0), _metal);
                p.Add(Cyl(0.1f, 0.07f, 10), At(1.0f, -0.62f, 0), _brass);
            }
            else
            {
                p.Add(Cyl(0.075f, 0.8f, 8), At(1.0f, -0.18f, 0), _metal);                         // ...and down into the water
                p.Add(Cyl(0.11f, 0.08f, 10), At(1.0f, -0.6f, 0), _brass);                         // a strainer on its end
            }
            }
        }
        if (outlet)
        {
            float top = bodies - 1;
            p.Add(Cyl(0.24f, 0.05f, 10), At(0, top + 0.97f, 0), _darkWood);                   // a cap
            if (pipeOut)
            {
                // A pipe behind it: the outlet runs on over the pipe's middle and drops straight into its joint.
                p.Add(Cyl(0.07f, 0.8f, 8), AlongX(-0.61f, top + 0.74f, 0), _metal);
                p.Add(Ball(0.09f), At(-1.0f, top + 0.74f, 0), _brass);
                p.Add(Cyl(0.07f, 0.42f, 8), At(-1.0f, top + 0.53f, 0), _metal);
                p.Add(Cyl(0.1f, 0.07f, 10), At(-1.0f, top + 0.36f, 0), _brass);
            }
            else
            {
                p.Add(Cyl(0.07f, 0.55f, 8), AlongX(-0.45f, top + 0.74f, 0), _metal);              // outlet pipe out behind...
                p.Add(Ball(0.09f), At(-0.74f, top + 0.74f, 0), _brass);                           // ...its elbow...
                p.Add(Cyl(0.07f, 0.18f, 8), At(-0.74f, top + 0.6f, 0), _metal);                   // ...turned down...
                p.Add(Cone(0.07f, 0.11f, 0.08f, 10), At(-0.74f, top + 0.48f, 0), _brass);          // ...as a spout
            }
        }
        node.AddChild(new MeshInstance3D { Mesh = Compose(p), MaterialOverride = ghost });
        return node;
    }

    private Node3D? _pumpPreview;
    private (TilePos Cell, int Facing, int Levels, bool Ok)? _pumpPreviewed;

    /// <summary>The pump stack the player is placing, as it will stand (green where it can, red where not); null hides it.</summary>
    public void ShowPumpPreview((TilePos Cell, int Facing, int Levels, bool Ok)? what)
    {
        if (Nullable.Equals(what, _pumpPreviewed)) return;
        _pumpPreviewed = what;
        if (_pumpPreview != null)
        {
            RemoveChild(_pumpPreview);
            _pumpPreview.QueueFree();
            _pumpPreview = null;
        }
        if (what is not { } w) return;
        _pumpPreview = PumpStackNode(w.Cell, w.Facing, w.Levels, true, true, w.Ok ? _previewOk : _previewBad);
        _pumpPreview.Name = "PumpPreview";
        AddChild(_pumpPreview);
    }

    private Material? _rope, _meat;

    /// <summary>A console of gears: a waist-high timber desk with a row of levers, two big brass gears meshed on its side and a
    /// crank on the other.</summary>
    private Node3D ConsoleNode(TilePos cell, Material? ghost)
    {
        var node = new Node3D { Position = new Vector3(cell.X + 0.5f, cell.Z, cell.Y + 0.5f) };
        var p = new Parts();
        p.Add(Box(0.8f, 0.62f, 0.5f), At(0, 0.31f, 0.05f), _darkWood); // the desk
        p.Add(Box(0.86f, 0.06f, 0.6f), new Transform3D(Basis.FromEuler(new Vector3(-0.35f, 0, 0)), new Vector3(0, 0.66f, 0.02f)), _wood); // its sloped top
        for (int k = 0; k < 5; k++)
        {
            float x = -0.3f + k * 0.15f;
            var lean = Basis.FromEuler(new Vector3(k % 2 == 0 ? 0.35f : -0.25f, 0, 0));
            p.Add(Cyl(0.018f, 0.32f, 6), new Transform3D(lean, new Vector3(x, 0.82f, 0.02f)), _metal);
            p.Add(Ball(0.04f), new Transform3D(lean, new Vector3(x, 0.82f, 0.02f) + lean.Y * 0.16f), k == 2 ? _brass : _darkWood);
        }
        p.Add(Cyl(0.24f, 0.05f, 14), new Transform3D(Basis.FromEuler(new Vector3(0, 0, Mathf.Pi / 2)), new Vector3(0.43f, 0.38f, 0.08f)), _brass); // gears on its side
        p.Add(Cyl(0.15f, 0.05f, 10), new Transform3D(Basis.FromEuler(new Vector3(0, 0, Mathf.Pi / 2)), new Vector3(0.43f, 0.5f, -0.24f)), _brass);
        for (int k = 0; k < 8; k++) // the big gear's teeth
        {
            float a = k * Mathf.Pi / 4;
            p.Add(Box(0.05f, 0.07f, 0.07f), At(0.43f, 0.38f + Mathf.Sin(a) * 0.26f, 0.08f + Mathf.Cos(a) * 0.26f), _brass);
        }
        p.Add(Cyl(0.03f, 0.16f, 6), new Transform3D(Basis.FromEuler(new Vector3(0, 0, Mathf.Pi / 2)), new Vector3(-0.47f, 0.4f, 0.05f)), _metal); // the crank
        p.Add(Box(0.04f, 0.2f, 0.04f), At(-0.55f, 0.32f, 0.05f), _metal);
        node.AddChild(new MeshInstance3D { Mesh = Compose(p), MaterialOverride = ghost });
        return node;
    }

    /// <summary>A net trap: a low frame of gears with a spring arm, its rope net folded on it (or, holding a catch, thrown over
    /// the cell as a dome of rope), a lump of meat for bait when set.</summary>
    private Node3D TrapNode(TilePos cell, TrapStage stage, bool caught, Material? ghost)
    {
        _rope ??= Mat(new Color(0.72f, 0.6f, 0.4f));
        _meat ??= Mat(new Color(0.7f, 0.22f, 0.2f));
        var node = new Node3D { Position = new Vector3(cell.X + 0.5f, cell.Z, cell.Y + 0.5f) };
        var p = new Parts();
        foreach (var (x, z) in new[] { (-0.38f, -0.38f), (0.38f, -0.38f), (-0.38f, 0.38f), (0.38f, 0.38f) })
            p.Add(Box(0.08f, 0.12f, 0.08f), At(x, 0.06f, z), _darkWood); // corner stakes
        p.Add(Box(0.84f, 0.04f, 0.06f), At(0, 0.1f, -0.38f), _darkWood);
        p.Add(Box(0.84f, 0.04f, 0.06f), At(0, 0.1f, 0.38f), _darkWood);
        p.Add(Cyl(0.11f, 0.04f, 10), new Transform3D(Basis.FromEuler(new Vector3(Mathf.Pi / 2, 0, 0)), new Vector3(-0.3f, 0.16f, -0.4f)), _brass); // its gears
        p.Add(Cyl(0.07f, 0.04f, 8), new Transform3D(Basis.FromEuler(new Vector3(Mathf.Pi / 2, 0, 0)), new Vector3(-0.14f, 0.12f, -0.4f)), _brass);
        if (stage >= TrapStage.Bait || caught)
        {
            if (caught)
            {
                // The net thrown over its catch: hoops of rope over the cell, staked down.
                for (int k = 0; k < 4; k++)
                    p.Add(Ring(0.4f - k * 0.02f, 0.43f - k * 0.02f, 16), new Transform3D(Basis.FromEuler(new Vector3(Mathf.Pi / 2, k * Mathf.Pi / 4, 0)), new Vector3(0, 0.05f, 0)), _rope);
                p.Add(Ring(0.38f, 0.42f, 16), At(0, 0.3f, 0), _rope);
            }
            else
            {
                p.Add(Box(0.7f, 0.05f, 0.12f), At(0, 0.14f, 0.3f), _rope); // the net folded along the far side
                p.Add(Cyl(0.02f, 0.5f, 6), new Transform3D(Basis.FromEuler(new Vector3(0, 0, -0.9f)), new Vector3(-0.18f, 0.3f, -0.36f)), _metal); // spring arm, cocked
            }
        }
        if (stage == TrapStage.Set && !caught) p.Add(Ball(0.09f, 0.12f), At(0, 0.06f, 0), _meat); // the bait
        node.AddChild(new MeshInstance3D { Mesh = Compose(p), MaterialOverride = ghost });
        return node;
    }

    private Material? _ember, _magmaGlow, _brick, _basalt;

    /// <summary>
    /// A boiler: a squat brick firebox with a riveted iron drum on top and a stack (coal), or an iron drum on a black
    /// basalt plinth over a glowing seam (magma). Its fire door looks out along its facing.
    /// </summary>
    private Node3D BoilerNode(TilePos cell, int facing, bool magma, Material? ghost)
    {
        _ember ??= Glow(new Color(1f, 0.55f, 0.15f));
        _magmaGlow ??= Glow(new Color(1f, 0.3f, 0.05f));
        _brick ??= Mat(new Color(0.62f, 0.33f, 0.24f));
        var node = new Node3D { Position = new Vector3(cell.X + 0.5f, cell.Z, cell.Y + 0.5f), Rotation = new Vector3(0, Yaw(facing), 0) };
        var p = new Parts();
        if (magma)
        {
            p.Add(Box(0.9f, 0.22f, 0.9f), At(0, 0.11f, 0), _basalt ??= Mat(new Color(0.18f, 0.17f, 0.19f)));
            p.Add(Box(0.7f, 0.05f, 0.7f), At(0, 0.23f, 0), _magmaGlow); // the seam showing through the grate
        }
        else
        {
            p.Add(Box(0.86f, 0.42f, 0.86f), At(0, 0.21f, 0), _brick); // firebox
            p.Add(Box(0.06f, 0.18f, 0.3f), At(0.43f, 0.16f, 0), _ember); // fire door, glowing
            p.Add(Cyl(0.09f, 0.6f, 8), At(-0.28f, 1.05f, 0.28f), _brick); // stack
        }
        p.Add(Cyl(0.34f, 0.62f, 14), At(0, magma ? 0.6f : 0.74f, 0, 0, 0, Mathf.Pi / 2), _metal); // the drum, lying along the facing
        foreach (float x in new[] { -0.22f, 0f, 0.22f }) p.Add(Ring(0.34f, 0.37f, 14), At(x, magma ? 0.6f : 0.74f, 0, 0, 0, Mathf.Pi / 2), _brass); // bands
        p.Add(Cyl(0.05f, 0.25f, 8), At(0.1f, magma ? 1.0f : 1.14f, -0.1f), _brass); // steam pipe and gauge
        p.Add(Cyl(0.08f, 0.04f, 10), At(0.1f, magma ? 1.13f : 1.27f, -0.1f), _brass);
        node.AddChild(new MeshInstance3D { Mesh = Compose(p), MaterialOverride = ghost });
        return node;
    }

    /// <summary>
    /// A pipe: a wooden conduit with iron bands, joining the pipes, pumps and risers beside it (planned ones too), so a
    /// run reads as one line from the pump to where it pours out.
    /// </summary>
    private bool PipeAt(TilePos c) => _sim.Waterworks.IsPipe(c) || _sim.Constructions.At(c) is { Kind: StructureKind.Pipe };

    private Node3D PipeNode(TilePos cell, Material? ghost)
    {
        var node = new Node3D { Position = new Vector3(cell.X + 0.5f, cell.Z, cell.Y + 0.5f) };
        var p = new Parts();
        const float h = 0.22f, r = 0.11f;
        bool Joins(TilePos c) => _sim.Waterworks.IsPipe(c) || _sim.Constructions.At(c) is { Kind: StructureKind.Pipe }
            || _sim.Waterworks.At(c) is Pump || _sim.Constructions.At(c) is { Kind: StructureKind.Pump };
        p.Add(Cyl(r * 1.25f, r * 2.2f, 10), At(0, h, 0), _metal); // the joint
        int links = 0;
        for (int f = 0; f < 4; f++)
        {
            var n = cell.Offset(Waterworks.Dx(f), Waterworks.Dy(f), 0);
            if (!Joins(n)) continue;
            links++;
            var pump = _sim.Waterworks.HeadOf(n);
            if (pump is { Stack: true } && pump.Outlet == cell) continue; // the pump's outlet drops into this joint from above
            if (pump is { Stack: true } && _sim.Waterworks.FeedOf(pump) == cell) continue; // the pump's intake reaches into this joint
            bool body = _sim.Waterworks.At(n) is Pump || _sim.Constructions.At(n) is { Kind: StructureKind.Pump };
            float len = body ? 0.78f : 0.5f; // a pump's casing: reach right to it
            float dx = Waterworks.Dx(f) * len / 2, dz = Waterworks.Dy(f) * len / 2;
            var turn = f % 2 == 0 ? new Basis(Vector3.Back, Mathf.Pi / 2) : new Basis(Vector3.Right, Mathf.Pi / 2);
            p.Add(Cyl(r, len, 10), new Transform3D(turn, new Vector3(dx, h, dz)), _wood);
            if (body) p.Add(Cyl(r * 1.35f, 0.06f, 10), new Transform3D(turn, new Vector3(Waterworks.Dx(f) * 0.72f, h, Waterworks.Dy(f) * 0.72f)), _brass); // a collar at the casing
        }
        bool up = Joins(cell.Offset(0, 0, 1)), down = Joins(cell.Offset(0, 0, -1));
        if (up) p.Add(Cyl(r, 1f - h, 10), At(0, h + (1f - h) / 2, 0), _wood);
        if (down) p.Add(Cyl(r, h, 10), At(0, h / 2, 0), _wood);
        if (links == 0 && !up && !down) p.Add(Cyl(r, 0.7f, 10), new Transform3D(new Basis(Vector3.Back, Mathf.Pi / 2), new Vector3(0, h, 0)), _wood); // a lone length
        node.AddChild(new MeshInstance3D { Mesh = Compose(p), MaterialOverride = ghost });
        return node;
    }

    /// <summary>
    /// A drawbridge's own works at its hinge: two posts with a windlass and chains to the span's far end. Lowered, the span
    /// itself is the plank deck the world draws (or, planned, a ghost of it); raised, the leaf of planks stands up at the hinge.
    /// </summary>
    private Node3D DrawbridgeNode(TilePos hinge, int facing, int length, bool raised, Material? ghost) =>
        DrawbridgeNode(facing, [(hinge, length, ghost == null)], raised, DoorMaterials.Wood, ghost);

    /// <summary>A drawbridge of its lanes side by side (each its own length, in the order <see cref="Drawbridges.LaneHinges"/>
    /// gives), its posts and windlass across them all, in its stuff; lanes still to build drawn as ghosts of their span.</summary>
    private Node3D DrawbridgeNode(int facing, IReadOnlyList<(TilePos Hinge, int Length, bool Built)> lanes, bool raised, int material, Material? ghost, bool retracts = false)
    {
        var h0 = lanes[0].Hinge;
        var node = new Node3D { Position = new Vector3(h0.X + 0.5f, h0.Z, h0.Y + 0.5f), Rotation = new Vector3(0, Yaw(facing), 0) };
        var p = new Parts();
        var planned = new Parts();
        var (body, trim, bands) = LeafLook(material);
        int longest = lanes.Max(l => l.Length), last = lanes.Count - 1;
        float postH = Math.Min(longest, 4) + 0.6f, zl = -0.46f, zr = last + 0.46f;
        if (retracts)
        {
            // Slides back into its bank: rails along the hinge cell and a toothed gear either side that drives the deck, no
            // posts, no chains; drawn back, the deck's end lies on the rails (the rest of it is under the bank).
            foreach (float z in new[] { zl + 0.06f, zr - 0.06f })
            {
                p.Add(Box(0.95f, 0.06f, 0.08f), At(0.02f, 0.03f, z), _metal);
                p.Add(Cyl(0.2f, 0.07f, 12), AlongZ(0.32f, 0.22f, z + (z < 0 ? -0.08f : 0.08f)), _brass);
                for (int k = 0; k < 8; k++)
                {
                    float a = k * Mathf.Pi / 4;
                    p.Add(Box(0.07f, 0.07f, 0.07f), At(0.32f + Mathf.Cos(a) * 0.22f, 0.22f + Mathf.Sin(a) * 0.22f, z + (z < 0 ? -0.08f : 0.08f)), _brass);
                }
            }
            if (raised)
                for (int i = 0; i <= last; i++)
                {
                    p.Add(Box(0.9f, 0.14f, 0.94f), At(0.02f, 0.13f, i), body);
                    p.Add(Box(0.06f, 0.16f, 0.96f), At(0.47f, 0.13f, i), _metal); // its iron-shod end
                    for (int k = 0; k < 3; k++) p.Add(Box(0.04f, 0.15f, 0.96f), At(-0.3f + k * 0.25f, 0.135f, i), trim);
                }
        }
        else
        {
            foreach (float z in new[] { zl, zr })
            {
                p.Add(Box(0.16f, postH, 0.16f), At(0.3f, postH / 2, z), _darkWood);
                p.Add(Box(0.22f, 0.12f, 0.22f), At(0.3f, postH, z), _metal);
            }
            p.Add(Cyl(0.07f, zr - zl - 0.04f, 8), AlongZ(0.3f, postH - 0.25f, (zl + zr) / 2), _metal); // the windlass, across every lane
        }
        for (int i = 0; i <= last; i++)
        {
            var (_, length, built) = lanes[i];
            if (!built || ghost != null)
            {
                // Planned: the span it will lay.
                planned.Add(Box(length, 0.12f, 0.9f), At(0.5f + length / 2f, -0.06f, i), _wood);
                continue;
            }
            if (raised && retracts) continue; // drawn back into the bank
            if (raised)
            {
                // The leaf stands up against the posts, its stuff across, straps (banded wood: bands too) up it.
                p.Add(Box(0.12f, length, 0.98f), At(0.5f, length / 2f, i), body);
                for (int k = 0; k < length; k++) p.Add(Box(0.14f, 0.05f, 1f), At(0.5f, k + 0.5f, i), trim);
                foreach (float z in new[] { -0.32f, 0.32f }) p.Add(Box(0.15f, length, 0.06f), At(0.5f, length / 2f, i + z), _metal);
                if (bands)
                    for (int k = 0; k < length; k++) p.Add(Box(0.16f, 0.07f, 1f), At(0.5f, k + 0.25f, i), _metal);
            }
            else if (!retracts && (i == 0 || i == last))
                foreach (float z in i == 0 && i == last ? new[] { -0.42f, 0.42f } : i == 0 ? new[] { -0.42f } : new[] { 0.42f }) // chains from the windlass to the far end, at the sides
                {
                    var from = new Vector3(0.3f, postH - 0.25f, i + z);
                    var to = new Vector3(0.5f + length - 0.2f, 0.05f, i + z);
                    var mid = (from + to) / 2;
                    float len = from.DistanceTo(to);
                    var dir = (to - from).Normalized();
                    var basis = new Basis(Quaternion.FromEuler(Vector3.Zero)).Rotated(Vector3.Back, Mathf.Atan2(dir.Y, dir.X) - Mathf.Pi / 2);
                    p.Add(Cyl(0.025f, len, 5), new Transform3D(basis, mid), _metal);
                }
        }
        node.AddChild(new MeshInstance3D { Mesh = Compose(p), MaterialOverride = ghost });
        if (planned.Count > 0) node.AddChild(new MeshInstance3D { Mesh = Compose(planned), MaterialOverride = ghost ?? _ghost });
        return node;
    }

    private Material? _iron, _stoneDark;

    /// <summary>A door's or drawbridge leaf's stuff: its body, the trim across it (boards' seams, courses, plates), and whether
    /// iron bands cross it (banded wood).</summary>
    private (Material Body, Material Trim, bool Bands) LeafLook(int material) => DoorMaterials.Clamp(material) switch
    {
        DoorMaterials.Banded => (_wood, _darkWood, true),
        DoorMaterials.Stone => (_stone, _stoneDark ??= Mat(new Color(0.45f, 0.45f, 0.48f)), false),
        DoorMaterials.Iron => (_iron ??= Mat(new Color(0.36f, 0.37f, 0.4f)), _metal, false),
        _ => (_wood, _darkWood, false),
    };

    /// <summary>
    /// A door of the door tool (<see cref="Gate"/>): a frame of two jambs and a lintel round its whole opening, and in it the
    /// leaves of its stuff, row by row as built. Shut, the two leaves meet across the opening; open, they stand swung back
    /// square to the wall (into the side its builders worked from). Rows still to build show as a ghost.
    /// </summary>
    private Node3D GateNode(Gate g)
    {
        var world = _sim.World;
        // Local frame: x along the gate (0 at its first cell's start), y up from its bottom, z across (toward +x or +y in the sim).
        var c0 = g.Cell;
        bool east = g.Side == EdgeInfo.East;
        var node = new Node3D
        {
            Position = east ? new Vector3(c0.X + 1, c0.Z, c0.Y) : new Vector3(c0.X, c0.Z, c0.Y + 1),
            Rotation = new Vector3(0, east ? -Mathf.Pi / 2 : 0, 0),
        };
        var p = new Parts();
        var planned = new Parts();
        var (body, trim, bands) = LeafLook(g.Material);
        int w = g.Width, h = g.Height;
        // How high each column stands (rows built from the bottom), and the whole of it built.
        var built = new int[w];
        for (int i = 0; i < w; i++)
            while (built[i] < h && EdgeInfo.Kind(world.Edge(g.EdgeCell(i, built[i]), g.Side)) == EdgeKind.Door) built[i]++;
        int rows = built.Min();
        // The swing: toward the side the column's foot is built from (the floor the builders stood on).
        float swing = (_sim.Constructions.SiteOf(g.EdgeCell(0, 0), g.Side) == g.EdgeCell(0, 0) ? -1 : 1) * (east ? -1 : 1); // (an east edge's local z points back into its cell)
        float frame = 0.14f;
        foreach (float x in new[] { frame / 2, w - frame / 2 }) p.Add(Box(frame, Math.Max(rows, 0.05f), 0.24f), At(x, rows / 2f, 0), _darkWood);
        if (rows == h) p.Add(Box(w + 0.1f, frame, 0.26f), At(w / 2f, h - frame / 2, 0), _darkWood); // the lintel, once it stands
        float leafW = (w - 2 * frame) / 2f;
        for (int k = 0; k < h; k++)
        {
            bool rowBuilt = k < rows;
            for (int s = 0; s < 2; s++)
            {
                // Each leaf hangs from its jamb: shut it spans half the opening; open it stands square to the wall.
                float hingeX = s == 0 ? frame : w - frame;
                var at = g.Shut || !rowBuilt
                    ? At(hingeX + (s == 0 ? leafW / 2 : -leafW / 2), k + 0.5f, 0)
                    : At(hingeX + (s == 0 ? 0.04f : -0.04f), k + 0.5f, swing * leafW / 2, 0, Mathf.Pi / 2, 0);
                if (!rowBuilt)
                {
                    planned.Add(Box(leafW, 1f, 0.08f), at, _wood);
                    continue;
                }
                p.Add(Box(leafW, 0.98f, 0.08f), at, body);
                p.Add(Box(leafW, 0.05f, 0.1f), at * At(0, 0.47f, 0), trim); // a seam or course at each row's top
                if (bands)
                    foreach (float y in new[] { -0.25f, 0.2f }) p.Add(Box(leafW, 0.07f, 0.11f), at * At(0, y, 0), _metal);
                if (g.Material == DoorMaterials.Iron)
                    foreach (float x in new[] { -leafW / 2 + 0.12f, leafW / 2 - 0.12f }) p.Add(Box(0.06f, 0.06f, 0.11f), at * At(x, 0.3f, 0), _brass); // rivets
            }
        }
        // Its bar, shut: an iron beam across the leaves at a man's height.
        if (g.Shut && rows > 0) p.Add(Box(w - 0.2f, 0.12f, 0.06f), At(w / 2f, Math.Min(rows, 1) * 0.55f, -0.09f), _metal);
        if (p.Count > 0) node.AddChild(new MeshInstance3D { Mesh = Compose(p) });
        if (planned.Count > 0) node.AddChild(new MeshInstance3D { Mesh = Compose(planned), MaterialOverride = _ghost });
        return node;
    }

    private static StandardMaterial3D Glow(Color c) => new() { AlbedoColor = c, EmissionEnabled = true, Emission = c, EmissionEnergyMultiplier = 2f };
}
