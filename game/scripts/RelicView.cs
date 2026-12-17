using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Relics;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// Relics on the map: each one that is somewhere (borne, laid in a room, kept in a site's treasury, lying loose) gets a
/// motes-of-light aura in its rarity's colour and its name over it in that colour. Rarer relics shed more, larger,
/// longer-lived motes, and their names are seen from further off: a mythic's name carries across the map, so the few
/// that exist can be tracked from afar. A bearer's aura follows the bearer's drawn (smoothed) feet.
/// </summary>
public partial class RelicView : Node3D
{
    private ColonySim _sim = null!;
    private ColonistView _colonists = null!;
    private readonly Dictionary<int, Glow> _glows = new();
    private readonly List<int> _gone = new();
    private readonly HashSet<int> _seen = new();
    private readonly Dictionary<(RelicPlace, int), int> _stack = new();

    private sealed class Glow
    {
        public Node3D Root = null!;
        public CpuParticles3D Motes = null!;
        public Label3D Tag = null!;
        public Rarity Rarity;
    }

    public void Initialize(ColonySim sim, ColonistView colonists)
    {
        _sim = sim;
        _colonists = colonists;
    }

    // How far off (in tiles) a rarity's name still shows.
    private static readonly float[] TagRange = [40, 70, 140, 0]; // 0: no limit

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        _seen.Clear();
        _stack.Clear();
        foreach (var r in _sim.Relics.All)
        {
            Vector3? at = null;
            if (r.Place == RelicPlace.Bearer)
            {
                var c = System.Linq.Enumerable.FirstOrDefault(_sim.Colonists, x => x.Id == r.Holder);
                if (c != null && !Veil.Hides(_sim.World, c.Position)) at = _colonists.FeetOf(c) + new Vector3(0, 0.45f, 0);
            }
            else if (_sim.Relics.Position(_sim, r) is { } p && !Veil.Hides(_sim.World, p)) at = SimSpace.TileCenter(p) + new Vector3(0, -0.2f, 0);
            if (at is not { } pos) continue;
            _seen.Add(r.Id);
            if (!_glows.TryGetValue(r.Id, out var g) || g.Rarity != r.Rarity)
            {
                if (g != null) g.Root.QueueFree();
                _glows[r.Id] = g = Make(r);
            }
            g.Root.Position = pos;
            // Several relics on one bearer: stack the names.
            // Several relics in one place (a bearer, a room): their names stack above it.
            var key = (r.Place, r.Place == RelicPlace.Ground ? r.Cell.GetHashCode() : r.Holder);
            int n = _stack.TryGetValue(key, out int k) ? k : 0;
            _stack[key] = n + 1;
            g.Tag.Position = new Vector3(0, (r.Place == RelicPlace.Bearer ? 1.25f : 0.9f) + 0.32f * n, 0);
        }
        foreach (var (id, g) in _glows)
            if (!_seen.Contains(id))
            {
                g.Root.QueueFree();
                _gone.Add(id);
            }
        foreach (var id in _gone) _glows.Remove(id);
        _gone.Clear();
    }

    private Glow Make(Relic r)
    {
        var colour = Color.FromHtml(RelicData.RarityColor(r.Rarity));
        int tier = (int)r.Rarity;
        var root = new Node3D();
        AddChild(root);
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            VertexColorUseAsAlbedo = true,
            NoDepthTest = tier >= (int)Rarity.Legendary, // the great ones shine through walls
        };
        var quad = new QuadMesh { Size = Vector2.One * (0.12f + 0.05f * tier), Material = mat };
        var fade = new Gradient();
        fade.SetColor(0, colour with { A = 0 });
        fade.SetColor(1, colour with { A = 0 });
        fade.AddPoint(0.2f, colour with { A = 0.9f });
        fade.AddPoint(0.7f, colour.Lightened(0.3f) with { A = 0.6f });
        var motes = new CpuParticles3D
        {
            Mesh = quad,
            Amount = 6 << tier,                       // 6, 12, 24, 48
            Lifetime = 1.2 + 0.5 * tier,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere,
            EmissionSphereRadius = 0.25f + 0.15f * tier,
            Direction = Vector3.Up,
            Spread = 30 + 20 * tier,
            Gravity = new Vector3(0, 0.25f + 0.1f * tier, 0),
            InitialVelocityMin = 0.05f,
            InitialVelocityMax = 0.2f + 0.1f * tier,
            ColorRamp = fade,
            LocalCoords = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        motes.AddToGroup("dr_keep"); // keep its own glowing material in the styled look
        root.AddChild(motes);
        if (tier == (int)Rarity.Mythic)
            root.AddChild(new OmniLight3D { LightColor = colour, LightEnergy = 1.6f, OmniRange = 5f, ShadowEnabled = false });
        var tag = new Label3D
        {
            Text = r.Name,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FontSize = 44,
            PixelSize = 0.009f,
            OutlineSize = 10,
            NoDepthTest = true,
            Modulate = colour,
            VisibilityRangeEnd = TagRange[tier],
        };
        root.AddChild(tag);
        return new Glow { Root = root, Motes = motes, Tag = tag, Rarity = r.Rarity };
    }
}
