using System.Collections.Generic;
using System.Threading.Tasks;
using Colony.Core;
using Colony.Core.Meshing;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// The weather: clouds forming, drifting on the prevailing wind and thinning away again through the sky layer, among the sky
/// islands. They are built just as an unvisited island is drawn (the same cloud tiles, terrain material and puffy rim, a
/// lumpy underside), so from below nothing tells a passing cloud from an island but that one moves and the other doesn't.
/// Each lives a few minutes of game time: it gathers from a small puff (in steps, each a bigger cloud of the same shape),
/// drifts downwind, shrinks back and is gone, then forms again somewhere else over the map (never over the void off its
/// sides). They keep the game's own time (still while paused, faster at speed), cast no shadow, and are sliced away with
/// the islands when the view is cut below the sky. Only drawn (never in the sim): a world with a sky layer has them.
/// </summary>
public partial class WeatherView : Node3D
{
    /// <summary>Tiles a cloud drifts per tick (twenty ticks a second: a tile a second).</summary>
    private const float Speed = 0.05f;
    /// <summary>The steps a cloud gathers (and thins) through: shares of its full size.</summary>
    private static readonly float[] Stages = [0.4f, 0.6f, 0.8f, 1f];

    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private readonly List<Cloud> _clouds = new();
    private float _windX, _windY;
    private long _lastTick = -1;
    private float _since;
    private int _seed;

    private sealed class Cloud
    {
        public MeshInstance3D Node = null!;
        public readonly Mesh?[] Meshes = new Mesh?[Stages.Length];
        public int Index;        // which cloud (its rolls)
        public int Life;         // ticks it lives, forming to gone
        public int Phase;        // where in its life it was at tick 0
        public float Drift;      // its own pace (a share of Speed)
        public int Size;         // its mesh's span (tiles)
        public int Shown = -1;   // the stage drawn
    }

    public void Initialize(ColonySim sim, WorldView world)
    {
        AddToGroup(GameLooks.SweepSkip); // drawn with the terrain material from the start
        _sim = sim;
        _world = world;
        var w = sim.World;
        if (w.Sky is not { } sky) return;
        var landform = sim.Terrain?.Landform;
        _windX = landform?.WindX ?? 1f;
        _windY = landform?.WindY ?? 0f;
        // About one cloud to every couple of islands' worth of sky.
        int count = Mathf.Clamp(w.Width * w.Depth / (150 * 150), 6, 90);
        _seed = 0x77e4 ^ w.Width * 31 ^ w.Depth;
        for (int i = 0; i < count; i++)
        {
            int index = i;
            float Roll(int salt) => Colony.Core.Procedural.Noise.Hash(index, salt, 3, _seed);
            int size = Mathf.Min(28 + (int)(Roll(1) * Roll(2) * 110), Mathf.Min(w.Width, w.Depth) / 3); // mostly small, now and then a great bank
            var c = new Cloud
            {
                Index = i,
                Life = 4000 + (int)(Roll(7) * 5000),
                Drift = 0.7f + 0.6f * Roll(6),
                Size = size,
                Node = new MeshInstance3D { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, MaterialOverride = world.TerrainMaterial, Visible = false },
            };
            c.Phase = (int)(Roll(8) * c.Life);
            AddChild(c.Node);
            _clouds.Add(c);
            int salt = _seed + i * 977, level = sky.Level - 8 + (int)(Roll(5) * 20);
            var cloud = c;
            for (int s = 0; s < Stages.Length; s++)
            {
                int stage = s;
                Task.Run(() => Build(size, Stages[stage], level, salt)).ContinueWith(t =>
                {
                    var arrays = t.Result;
                    Callable.From(() => { if (IsInstanceValid(cloud.Node)) { cloud.Meshes[stage] = arrays?.ToMesh(); cloud.Shown = -1; } }).CallDeferred();
                });
            }
        }
    }

    /// <summary>A cloud's shape, as the far mesher draws an island: tops of cloud a level or two high in the middle (puffed up
    /// here and there), over a lumpy underside hanging deepest under its middle; a frayed oval, stretched its own way. At a
    /// smaller <paramref name="share"/> the same cloud, gathering or thinning (its coast drawn in, its underside shallower).</summary>
    private static WorldView.MeshArrays? Build(int size, float share, int level, int seed)
    {
        int n = size, stride = n + 2;
        var heights = new float[stride * stride];
        var floors = new float[stride * stride];
        var types = new TileType[stride * stride];
        float turn = Colony.Core.Procedural.Noise.Hash(seed, 1, 7, 0) * Mathf.Pi;
        float aspect = 1f + 0.8f * Colony.Core.Procedural.Noise.Hash(seed, 2, 7, 0);
        float ux = Mathf.Cos(turn), uy = Mathf.Sin(turn), r = n * 0.42f * share;
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float ox = x + 0.5f - n / 2f, oy = y + 0.5f - n / 2f;
            float along = (ox * ux + oy * uy) / aspect, across = (oy * ux - ox * uy) * aspect;
            float de = Mathf.Sqrt(along * along + across * across);
            float edge = r * (1f + 0.6f * (Colony.Core.Procedural.Noise.Fbm2D(x / 22f, y / 22f, seed + 3, 3) - 0.5f)
                + 0.25f * (Colony.Core.Procedural.Noise.Fbm2D(x / 9f, y / 9f, seed + 5, 2) - 0.5f));
            if (de >= edge) continue;
            float f = 1f - de / edge;
            int top = level + (int)Mathf.Round(2f * f);
            if (Colony.Core.Procedural.Noise.Value2D(x / 3.5f, y / 3.5f, seed + 9) > 0.62f) top++; // a puff
            float lumpy = 0.7f + 0.6f * Colony.Core.Procedural.Noise.Fbm2D(x / 14f, y / 14f, seed + 7, 2);
            int i = (y + 1) * stride + x + 1;
            heights[i] = top + 1;
            floors[i] = top - 1 - (int)(n * share * 0.16f * Mathf.Pow(f, 0.6f) * lumpy);
            types[i] = TileType.Cloud;
        }
        var quads = new List<Quad>();
        FarMesher.Build(heights, types, n, n, 0, 0, 1, quads, 0f, floors, TileType.Cloud);
        return quads.Count > 0 ? WorldView.ToArrays(quads) : null;
    }

    public override void _Process(double delta)
    {
        if (_clouds.Count == 0) return;
        var w = _sim.World;
        // Between ticks, carried on smoothly (at most a tick's worth: paused, it stops).
        if (_sim.Tick != _lastTick) { _lastTick = _sim.Tick; _since = 0; }
        else _since += (float)delta;
        double ticks = _sim.Tick + Mathf.Min(1f, _since * ColonySim.TicksPerSecond);
        foreach (var c in _clouds)
        {
            // Which life it is in, and how far through it.
            double age = ticks + c.Phase;
            long life = (long)(age / c.Life);
            float u = (float)(age / c.Life - life);
            // Gathering through the stages, full for most of its life, thinning back the same way.
            float edge = Mathf.Min(u, 1f - u);
            int stage = edge < 0.05f ? 0 : edge < 0.09f ? 1 : edge < 0.13f ? 2 : 3;
            if (edge < 0.012f) stage = -1; // not yet formed / gone
            if (stage != c.Shown)
            {
                c.Shown = stage;
                c.Node.Mesh = stage >= 0 ? c.Meshes[stage] : null;
                c.Node.Visible = c.Node.Mesh != null;
            }
            if (stage < 0) continue;
            // Each life starts somewhere new over the map, placed so its whole drift stays over it.
            float travel = Mathf.Min(Speed * c.Drift * c.Life, 0.45f * Mathf.Min(w.Width, w.Depth));
            float half = c.Size / 2f;
            float rx = Colony.Core.Procedural.Noise.Hash(c.Index, (int)life, 11, _seed), ry = Colony.Core.Procedural.Noise.Hash(c.Index, (int)life, 12, _seed);
            float x0 = Span(rx, half + Mathf.Max(0, -_windX * travel), w.Width - half - Mathf.Max(0, _windX * travel));
            float y0 = Span(ry, half + Mathf.Max(0, -_windY * travel), w.Depth - half - Mathf.Max(0, _windY * travel));
            float x = x0 + _windX * travel * u - half, y = y0 + _windY * travel * u - half;
            c.Node.Position = SimSpace.ToGodot(x, y, 0);
        }
    }

    /// <summary>A point a share <paramref name="t"/> of the way from <paramref name="lo"/> to <paramref name="hi"/> (their middle
    /// when there is no room between them).</summary>
    private static float Span(float t, float lo, float hi) => hi > lo ? lo + t * (hi - lo) : (lo + hi) / 2f;
}
