using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Procedural;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// Who holds the land, drawn on the map: a line along the edge of every colony's and civilization's culture (where
/// <see cref="Folk.CultureOwner"/> changes hands), a band in the holder's colour just inside it, so two neighbours'
/// borders run side by side in their two colours; and each civilization's sites named over their hearts when seen from
/// afar (a capital adds its civilization's name). The border is measured on a grid of <see cref="Step"/> tiles at the
/// ground's height, only round the cultural sites (each site's reach and a little), with the same pressure the sim uses
/// (<see cref="Folk.PressureOf(FolkSite, ValueTuple{TilePos, TilePos}, TilePos)"/>); it is measured again only when a site
/// rises, grows or reaches further (checked once a second), and redrawn when the view level changes.
/// </summary>
public partial class LandView : Node3D
{
    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private MeshInstance3D _mesh = null!;
    private long _signature = long.MinValue;
    private int _level = int.MinValue;
    private double _since = 1;
    private const int Step = 2;
    private readonly List<(Vector3 A, Vector3 B, Vector3 C, Vector3 D, int Z, Color Color)> _strips = new();
    private readonly Dictionary<int, Label3D> _tags = new();

    private System.Func<float> _zoom = null!;
    private bool _far;

    /// <summary>Camera distance from which the site names show (nearer, the streets speak for themselves).</summary>
    public const float TagsFrom = 45f;

    public void Initialize(ColonySim sim, WorldView world, System.Func<float> zoom)
    {
        _sim = sim;
        _world = world;
        _zoom = zoom;
        _mesh = new MeshInstance3D
        {
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                VertexColorUseAsAlbedo = true,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                RenderPriority = 1,
            },
        };
        AddChild(_mesh);
    }

    public override void _Process(double delta)
    {
        using var _viewTime = FrameTimes.Time(FrameTimes.Land);
        if (_sim == null) return;
        _since += delta;
        if (_since >= 1)
        {
            _since = 0;
            long sig = Signature();
            if (sig != _signature || (Timing && _next == _holders.Count && ++_timingRounds % 4 == 0))
            {
                _signature = sig;
                Begin();
            }
            Tags();
        }
        // A share of the ground a frame (about a millisecond), the old border kept till the new one is whole.
        if (_next < _holders.Count)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int budget = Budget;
            while (_next < _holders.Count && MeasureAround(_holders[_next], ref budget)) _next++;
            _frames++;
            _measureMs += watch.Elapsed.TotalMilliseconds;
            if (_next == _holders.Count)
            {
                _strips.Clear();
                _strips.AddRange(_building);
                _level = int.MinValue;
                if (Timing) GD.Print($"LandView: borders measured in {_measureMs:0.0} ms over {_frames} frames ({_strips.Count} strips)");
            }
        }
        bool far = _zoom() >= TagsFrom;
        if (far != _far)
        {
            _far = far;
            foreach (var tag in _tags.Values) tag.Visible = far;
        }
        if (_world.ViewLevel != _level)
        {
            _level = _world.ViewLevel;
            Draw();
        }
    }

    // ---- The border ------------------------------------------------------------------------------------------------

    /// <summary>What the border depends on: every pressing colony's built cultural sites, their rooms, ranks and reach.</summary>
    private long Signature()
    {
        long h = 17;
        h = h * 31 + Veil.Revision(_sim.World);
        foreach (var f in _sim.Factions)
        {
            h = h * 31 + (f.Folk.Presses ? 1 : 0);
            foreach (var s in f.Folk.Sites)
                if (s.Kind != null && s.Built) h = h * 1_000_003 + s.Room.Id * 131 + s.Rank * 17 + s.Reach * 7 + s.Room.Cells.Count;
        }
        return h;
    }

    private readonly struct Holder
    {
        public readonly int Faction;
        public readonly FolkSite Site;
        public readonly (TilePos Lo, TilePos Hi) Box;
        public Holder(int faction, FolkSite site) { Faction = faction; Site = site; Box = Folk.Box(site.Room); }
        public bool Covers(int x, int y) =>
            x >= Box.Lo.X - Site.Reach && x <= Box.Hi.X + Site.Reach && y >= Box.Lo.Y - Site.Reach && y <= Box.Hi.Y + Site.Reach;
    }

    private readonly List<Holder> _holders = new();
    private readonly Dictionary<long, int> _owner = new();
    private readonly HashSet<long> _edges = new();
    private readonly int[] _best = new int[64];

    private static long Key(int x, int y) => ((long)x << 32) | (uint)y;

    private int _hint = -1;

    /// <summary>The ground's top level in a column, found from the last column's (neighbours are near in height; a scan
    /// from the sky down is ~200 checks a column on a deep world).</summary>
    private int Surface(int x, int y)
    {
        var w = _sim.World;
        int z = _hint;
        if (z < 0 || z >= w.Height) { _hint = w.SurfaceLevel(x, y); return _hint; }
        if (w.IsSolid(x, y, z))
            while (z + 1 < w.Height && w.IsSolid(x, y, z + 1)) z++;
        else
        {
            while (z > 0 && !w.IsSolid(x, y, z)) z--;
            if (!w.IsSolid(x, y, z)) z = -1;
        }
        _hint = z;
        return z;
    }

    /// <summary>Who holds a grid point (as <see cref="Folk.CultureOwner"/>: the strictly strongest colony, -1 for none or a
    /// tie), measured at the ground's height there; remembered for this measuring.</summary>
    private int OwnerAt(int x, int y)
    {
        long key = Key(x, y);
        if (_owner.TryGetValue(key, out int o)) return o;
        o = -1;
        if (_sim.World.InBounds(x, y, 0))
        {
            var cell = new TilePos(x, y, Surface(x, y) + 1);
            int n = System.Math.Min(_sim.Factions.Count, _best.Length);
            System.Array.Fill(_best, -1, 0, n);
            foreach (var h in _holders)
                if (h.Faction < n && h.Covers(x, y)) _best[h.Faction] = System.Math.Max(_best[h.Faction], Folk.PressureOf(h.Site, h.Box, cell));
            int best = -1;
            bool tie = false;
            for (int f = 0; f < n; f++)
            {
                if (_best[f] < 0) continue;
                if (_best[f] > best) { (o, best, tie) = (f, _best[f], false); }
                else if (_best[f] == best) tie = true;
            }
            if (tie) o = -1;
        }
        _owner[key] = o;
        return o;
    }

    private readonly List<(Vector3 A, Vector3 B, Vector3 C, Vector3 D, int Z, Color Color)> _building = new();
    private int _next, _row = int.MinValue;
    private readonly HashSet<long> _visited = new();
    /// <summary>Grid points measured a frame (about a millisecond's worth).</summary>
    private const int Budget = 2500;
    private double _measureMs;
    private int _frames, _timingRounds;
    private static readonly bool Timing = System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--land-timing") >= 0;

    /// <summary>Starts measuring the border afresh: who holds the land is asked again round every pressing site.</summary>
    private void Begin()
    {
        _holders.Clear();
        _owner.Clear();
        _edges.Clear();
        _building.Clear();
        _next = 0;
        _row = int.MinValue;
        _visited.Clear();
        _measureMs = 0;
        _frames = 0;
        foreach (var f in _sim.Factions)
            if (f.Folk.Presses)
                foreach (var s in f.Folk.Sites)
                    if (s.Kind != null && s.Built && s.Reach > 0 && !Veil.Hides(_sim.World, s.Room)) _holders.Add(new Holder(f.Id, s));
        if (_holders.Count == 0 && _strips.Count > 0) { _strips.Clear(); _level = int.MinValue; } // the last site gone
    }

    /// <summary>The border within one site's reach, a row at a time from <see cref="_row"/>, until <paramref name="budget"/>
    /// grid points are spent: a band wherever a held square meets one held by another. True when the site is done.</summary>
    private bool MeasureAround(Holder h, ref int budget)
    {
        int r = h.Site.Reach + Step;
        int x0 = Snap(h.Box.Lo.X - r), x1 = Snap(h.Box.Hi.X + r), y0 = Snap(h.Box.Lo.Y - r), y1 = Snap(h.Box.Hi.Y + r);
        if (_row == int.MinValue) _row = y0;
        for (; _row <= y1; _row += Step)
        {
            if (budget <= 0) return false;
            int y = _row;
            for (int x = x0; x <= x1; x += Step)
            {
                if (!_visited.Add(Key(x, y))) continue; // measured round an earlier site
                budget--;
                int o = OwnerAt(x, y);
                if (o < 0) continue;
                Edge(x, y, o, x + Step, y, 0);
                Edge(x, y, o, x - Step, y, 1);
                Edge(x, y, o, x, y + Step, 2);
                Edge(x, y, o, x, y - Step, 3);
            }
        }
        _row = int.MinValue;
        return true;
    }

    private static int Snap(int v) => (int)System.Math.Floor(v / (double)Step) * Step;

    /// <summary>A band along the side of grid square (x, y) facing its neighbour, where the neighbour is held by another.</summary>
    private void Edge(int x, int y, int owner, int nx, int ny, int side)
    {
        if (OwnerAt(nx, ny) == owner || !_edges.Add(Key(x, y) * 4 + side)) return;
        int z = _sim.World.InBounds(x, y, 0) ? Surface(x, y) + 1 : 0;
        float lift = z + 0.07f;
        const float outer = 0.08f, inner = 0.42f; // the band: just inside the square's edge
        Vector3 P(float px, float py) => new(px, lift, py);
        var color = ColonistView.FactionColor(owner);
        color.A = 0.85f;
        switch (side)
        {
            case 0: // east edge
                _building.Add((P(x + Step - inner, y), P(x + Step - outer, y), P(x + Step - outer, y + Step), P(x + Step - inner, y + Step), z, color));
                break;
            case 1: // west
                _building.Add((P(x + outer, y), P(x + inner, y), P(x + inner, y + Step), P(x + outer, y + Step), z, color));
                break;
            case 2: // north
                _building.Add((P(x, y + Step - inner), P(x + Step, y + Step - inner), P(x + Step, y + Step - outer), P(x, y + Step - outer), z, color));
                break;
            default: // south
                _building.Add((P(x, y + outer), P(x + Step, y + outer), P(x + Step, y + inner), P(x, y + inner), z, color));
                break;
        }
    }

    /// <summary>The bands at or below the view level, as one mesh.</summary>
    private void Draw()
    {
        var verts = new List<Vector3>();
        var colors = new List<Color>();
        int top = _world.ViewLevel + 1;
        foreach (var s in _strips)
        {
            if (s.Z > top) continue;
            foreach (var v in new[] { s.A, s.B, s.C, s.A, s.C, s.D })
            {
                verts.Add(v);
                colors.Add(s.Color);
            }
        }
        if (verts.Count == 0) { _mesh.Mesh = null; return; }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        _mesh.Mesh = mesh;
    }

    // ---- Site names -------------------------------------------------------------------------------------------------

    /// <summary>A name over each civilization's site, seen from afar (not up close, where its streets speak for it).</summary>
    private void Tags()
    {
        var seen = new HashSet<int>();
        foreach (var civ in _sim.Civs.All)
            for (int i = 0; i < civ.Sites.Count; i++)
            {
                var site = civ.Sites[i];
                if (Veil.Hides(_sim.World, site.Center)) continue; // on an unvisited sky island: nobody knows it is there
                seen.Add(site.Id);
                if (!_tags.TryGetValue(site.Id, out var tag))
                {
                    tag = new Label3D
                    {
                        Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                        FontSize = 48,
                        PixelSize = 0.012f,
                        OutlineSize = 10,
                        Position = new Vector3(site.Center.X + 0.5f, site.Center.Z + 5f, site.Center.Y + 0.5f),
                        Modulate = ColonistView.FactionColor(civ.Faction).Lightened(0.4f),
                        Visible = _far,
                    };
                    AddChild(tag);
                    _tags[site.Id] = tag;
                }
                string text = i == 0 ? $"{site.Name}\n{civ.Name}" : site.Name;
                if (tag.Text != text) tag.Text = text;
            }
        foreach (var ruin in _sim.Civs.Ruins) // a ruin keeps its site's id: the tag goes grey
        {
            if (Veil.Hides(_sim.World, ruin.Center)) continue;
            seen.Add(ruin.Id);
            if (!_tags.TryGetValue(ruin.Id, out var tag))
            {
                tag = new Label3D
                {
                    Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                    FontSize = 40,
                    PixelSize = 0.012f,
                    OutlineSize = 10,
                    Position = new Vector3(ruin.Center.X + 0.5f, ruin.Center.Z + 5f, ruin.Center.Y + 0.5f),
                    Visible = _far,
                };
                AddChild(tag);
                _tags[ruin.Id] = tag;
            }
            tag.Modulate = new Color(0.62f, 0.58f, 0.54f);
            string text = $"ruins of {ruin.Name}";
            if (tag.Text != text) tag.Text = text;
        }
        if (_sim.World.Sky is { Keeps.Count: > 0 } sky)
            foreach (var keep in sky.Keeps) // the old keeps on the sky islands (ids below every site's)
            {
                var at = keep.Center;
                if (Veil.Hides(_sim.World, at)) continue; // its island unvisited, or the land under the fog: unknown
                int id = -1 - keep.Id;
                seen.Add(id);
                if (!_tags.TryGetValue(id, out var tag))
                {
                    tag = new Label3D
                    {
                        Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                        FontSize = 40,
                        PixelSize = 0.012f,
                        OutlineSize = 10,
                        Position = new Vector3(at.X + 0.5f, at.Z + 12f, at.Y + 0.5f),
                        Modulate = new Color(0.66f, 0.64f, 0.72f),
                        Visible = _far,
                    };
                    AddChild(tag);
                    _tags[id] = tag;
                }
                string text = $"{keep.Name}\nruined {SkyKeep.Word(Catalog.Skin)}";
                if (tag.Text != text) tag.Text = text;
            }
        if (seen.Count == _tags.Count) return;
        foreach (var id in new List<int>(_tags.Keys))
            if (!seen.Contains(id)) { _tags[id].QueueFree(); _tags.Remove(id); }
    }
}
