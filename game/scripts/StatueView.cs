using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Lore;
using Colony.Core.Orders;
using Godot;
using static ColonyGame.MeshKit;

namespace ColonyGame;

/// <summary>
/// Statues in the world (docs/design/culture.md, Statues). A small statue is drawn with its stuff's generic model, one per
/// class, tinted the stuff's colour and instanced: stone a robed figure on a square plinth, wood a carved post, terracotta a
/// squat figure on a drum, glass a tall cut crystal, metal a bust on a slender pedestal, gem a great cut stone on a plinth.
/// A grand statue is drawn with its subject's own model, in the stuff's colour on a tall plinth: a beast's model (as its
/// sprites and portrait are baked from), a person a great bust in its race's shape (a dwarf's beard where it has one, an
/// alien's vault, a kaijin's gill-fronds). Planned ones show as a bare plinth. Sliced by the view level like the homes.
/// </summary>
public partial class StatueView : Node3D
{
    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private Shader _shader = null!;
    private readonly List<ShaderMaterial> _materials = new();
    private readonly Dictionary<int, ShaderMaterial> _stuff = new();          // per statue material
    private readonly Dictionary<int, MultiMeshInstance3D> _small = new();     // per statue material
    private readonly Dictionary<int, Node3D> _grand = new();                  // per statue id
    private MultiMeshInstance3D? _planned;
    private int _drawnVersion = -1, _drawnBlueprints = -1, _drawnMoves = -1, _drawnLevel = int.MinValue;
    private long _drawnVeil = -1;

    public void Initialize(ColonySim sim, WorldView world)
    {
        _sim = sim;
        _world = world;
        _shader = GD.Load<Shader>("res://shaders/flora.gdshader");
    }

    private ShaderMaterial Mat(Color c, float glow = 0, bool instanced = true)
    {
        var m = new ShaderMaterial { Shader = _shader };
        m.SetShaderParameter("albedo", c);
        m.SetShaderParameter("tint_mix", 0.0f);
        m.SetShaderParameter("emission", glow);
        m.SetShaderParameter("instanced", instanced);
        m.SetShaderParameter("cut_height", (float)(_world.ViewLevel + 1));
        _materials.Add(m);
        return m;
    }

    private ShaderMaterial Stuff(int material, bool instanced = true)
    {
        int key = material * 2 + (instanced ? 1 : 0);
        if (_stuff.TryGetValue(key, out var m)) return m;
        var s = Statues.Material(material);
        float glow = s.Class == StatueClass.Gem ? 0.35f : s.Class == StatueClass.Glass ? 0.2f : s.Id == "aether" ? 0.5f : 0;
        return _stuff[key] = Mat(Rgb(s.Colour), glow, instanced);
    }

    private static readonly float[] Angle = [Mathf.Pi / 2, 0, -Mathf.Pi / 2, Mathf.Pi]; // facing +x, +y, -x, -y (front: +Z)

    private static Vector3 Foot(Colony.Core.World.TilePos c) => new(c.X + 0.5f, c.Z, c.Y + 0.5f);

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        int level = _world.ViewLevel;
        if (level != _drawnLevel)
        {
            _drawnLevel = level;
            foreach (var m in _materials) m.SetShaderParameter("cut_height", (float)(level + 1));
        }
        long veil = Veil.Revision(_sim.World);
        bool carried = false;
        foreach (var r in _sim.Relocations.All) carried |= r.Carried && r.Statue != null; // (a statue in a mover's arms goes where it goes)
        if (_sim.Statues.Version == _drawnVersion && _sim.Constructions.Version == _drawnBlueprints && _sim.Relocations.Version == _drawnMoves && veil == _drawnVeil && !carried) return;
        _drawnMoves = _sim.Relocations.Version;
        _drawnVersion = _sim.Statues.Version;
        _drawnBlueprints = _sim.Constructions.Version;
        _drawnVeil = veil;
        Redraw();
    }

    /// <summary>Every statue to draw and where: standing ones on their cells, and ones being moved (Relocations) lying on their backs
    /// where they were put down, or small in their mover's arms.</summary>
    private IEnumerable<(Statue, Transform3D)> Placed()
    {
        foreach (var s in _sim.Statues.All)
            if (!Veil.Hides(_sim.World, s.Cell)) yield return (s, new Transform3D(new Basis(Vector3.Up, Angle[s.Facing & 3]), Foot(s.Cell)));
        foreach (var r in _sim.Relocations.All)
        {
            if (r.Statue is not { } s || Veil.Hides(_sim.World, r.At)) continue;
            var turn = new Basis(Vector3.Up, Angle[r.Facing & 3]);
            if (r.Carried) yield return (s, new Transform3D(turn.Scaled(new Vector3(0.45f, 0.45f, 0.45f)), Foot(r.At) + new Vector3(0, 0.45f, 0)));
            else yield return (s, new Transform3D(turn * new Basis(Vector3.Right, -Mathf.Pi / 2), Foot(r.At) + new Vector3(0, 0.22f, 0)));
        }
    }

    private void Redraw()
    {
        // Small ones: instanced per stuff.
        var lists = new Dictionary<int, List<Transform3D>>();
        var live = new HashSet<int>();
        foreach (var (s, at) in Placed())
        {
            if (s.Design.Size == StatueSize.Small)
            {
                if (!lists.TryGetValue(s.Design.Material, out var list)) lists[s.Design.Material] = list = new List<Transform3D>();
                list.Add(at);
                continue;
            }
            live.Add(s.Id);
            if (!_grand.TryGetValue(s.Id, out var node))
            {
                node = Grand(s);
                AddChild(node);
                _grand[s.Id] = node;
            }
            node.Transform = at; // (it may have been turned)
        }
        foreach (int id in new List<int>(_grand.Keys))
            if (!live.Contains(id)) { _grand[id].QueueFree(); _grand.Remove(id); }
        foreach (var (material, mmi) in _small)
            if (!lists.ContainsKey(material)) mmi.Multimesh.InstanceCount = 0;
        foreach (var (material, list) in lists)
        {
            if (!_small.TryGetValue(material, out var mmi))
            {
                mmi = new MultiMeshInstance3D { Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = Generic(material) } };
                AddChild(mmi);
                _small[material] = mmi;
            }
            var mm = mmi.Multimesh;
            mm.InstanceCount = list.Count;
            for (int i = 0; i < list.Count; i++) { mm.SetInstanceTransform(i, list[i]); mm.SetInstanceCustomData(i, new Color(1, 1, 1)); }
        }
        // Planned ones: a bare plinth, pale.
        var planned = new List<Transform3D>();
        foreach (var bp in _sim.Constructions.All)
            if (bp.Kind == StructureKind.Statue && !Colony.Core.Orders.Constructions.IsGarnish(bp) && !Veil.Hides(_sim.World, bp.Cell))
                planned.Add(new Transform3D(new Basis(Vector3.Up, Angle[bp.Facing & 3]), Foot(bp.Cell)));
        foreach (var r in _sim.Relocations.All) // where a statue is being moved to: a bare plinth too
            if (r.Kind == MoveKind.Statue && r.To is { } to && !Veil.Hides(_sim.World, to))
                planned.Add(new Transform3D(new Basis(Vector3.Up, Angle[r.Facing & 3]), Foot(to)));
        if (_planned == null)
        {
            var p = new Parts { { Box(0.5f, 0.18f, 0.5f), 0, 0.09f, 0, Mat(new Color(0.82f, 0.82f, 0.86f)) }, { Box(0.08f, 0.5f, 0.08f), 0, 0.43f, 0, Mat(new Color(0.6f, 0.45f, 0.3f)) } };
            _planned = new MultiMeshInstance3D { Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = Compose(p) } };
            AddChild(_planned);
        }
        _planned.Multimesh.InstanceCount = planned.Count;
        for (int i = 0; i < planned.Count; i++) { _planned.Multimesh.SetInstanceTransform(i, planned[i]); _planned.Multimesh.SetInstanceCustomData(i, new Color(1, 1, 1)); }
    }

    // ---- The generic models (small statues), one per class ---------------------------------------------------------

    /// <summary>A small statue of a stuff: its class's model, in its colour (front toward +Z, standing on y = 0, about a
    /// colonist's height on its base).</summary>
    private ArrayMesh Generic(int material)
    {
        var stuff = Statues.Material(material);
        var m = Stuff(material);
        var dark = Mat(Rgb(stuff.Colour).Darkened(0.25f));
        var p = new Parts();
        switch (stuff.Class)
        {
            case StatueClass.Wood: // a carved post: stacked drums, faces cut in, a beak of a brow
                p.Add(Box(0.42f, 0.08f, 0.42f), 0, 0.04f, 0, dark);
                p.Add(Cyl(0.15f, 0.34f, 8), 0, 0.25f, 0, m);
                p.Add(Box(0.22f, 0.05f, 0.08f), 0, 0.3f, 0.12f, dark);
                p.Add(Cyl(0.13f, 0.3f, 8), 0, 0.57f, 0, m);
                p.Add(Box(0.2f, 0.05f, 0.08f), 0, 0.62f, 0.1f, dark);
                p.Add(Cone(0.16f, 0.04f, 0.16f, 8), 0, 0.8f, 0, m);
                break;
            case StatueClass.Clay: // a squat figure on a drum
                p.Add(Cyl(0.2f, 0.16f, 12), 0, 0.08f, 0, dark);
                p.Add(Capsule(0.12f, 0.42f, 10), 0, 0.37f, 0, m);
                p.Add(Ball(0.1f), 0, 0.65f, 0, m);
                p.Add(Cone(0.11f, 0.02f, 0.1f, 8), 0, 0.77f, 0, dark);
                break;
            case StatueClass.Glass: // a tall cut crystal on a slim foot
                p.Add(Cyl(0.12f, 0.1f, 6), 0, 0.05f, 0, dark);
                p.Add(Cone(0.03f, 0.16f, 0.36f, 6), 0, 0.28f, 0, m);
                p.Add(Cone(0.16f, 0.0f, 0.42f, 6), 0, 0.67f, 0, m);
                break;
            case StatueClass.Metal: // a bust on a slender pedestal
                p.Add(Box(0.32f, 0.06f, 0.32f), 0, 0.03f, 0, dark);
                p.Add(Cyl(0.07f, 0.4f, 8), 0, 0.26f, 0, dark);
                p.Add(Box(0.3f, 0.12f, 0.16f), 0, 0.52f, 0, m);
                p.Add(Ball(0.11f, 0.24f, 10), 0, 0.7f, 0, m);
                break;
            case StatueClass.Gem: // a great cut stone on a plinth
                p.Add(Box(0.36f, 0.22f, 0.36f), 0, 0.11f, 0, Mat(new Color(0.7f, 0.7f, 0.72f)));
                p.Add(Cone(0.05f, 0.18f, 0.16f, 6), 0, 0.3f, 0, m);
                p.Add(Cone(0.18f, 0.08f, 0.12f, 6), 0, 0.44f, 0, m);
                break;
            default: // stone: a robed figure on a square plinth
                p.Add(Box(0.4f, 0.22f, 0.4f), 0, 0.11f, 0, m);
                p.Add(Box(0.44f, 0.04f, 0.44f), 0, 0.24f, 0, m);
                p.Add(Cone(0.14f, 0.09f, 0.4f, 8), 0, 0.46f, 0, m);
                p.Add(Ball(0.085f), 0, 0.73f, 0, m);
                break;
        }
        return Compose(p);
    }

    // ---- Grand statues: the subject's own model -------------------------------------------------------------------

    private static AnimalModels.Paint? _paint;

    private Node3D Grand(Statue s)
    {
        var d = s.Design;
        var root = new Node3D();
        var m = Stuff(d.Material, instanced: false);
        var plinth = new MeshInstance3D { Mesh = Compose([(Box(0.82f, 0.5f, 0.82f), At(0, 0.25f, 0), Mat(Rgb(d.Stuff.Colour).Darkened(0.12f), 0, false)),
                                                          (Box(0.9f, 0.06f, 0.9f), At(0, 0.53f, 0), m)]) };
        root.AddChild(plinth);
        var main = d.Figures.Length > 0 ? d.Figures[0] : StatueFigure.Person(0, "dwarves");
        Node3D figure;
        if (main.Kind == FigureKind.Beast)
        {
            _paint ??= new AnimalModels.Paint(new Shader { Code = AnimalSprites.BakeCode });
            var mesh = AnimalModels.Build(main.Animal, _paint);
            var box = mesh.GetAabb();
            float span = Mathf.Max(box.Size.X, box.Size.Z), tall = box.Size.Y;
            float scale = Mathf.Min(1.5f / Mathf.Max(0.01f, span), 1.6f / Mathf.Max(0.01f, tall));
            var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = m };
            mi.Transform = new Transform3D(new Basis(Vector3.Up, -Mathf.Pi / 2).Scaled(Vector3.One * scale), new Vector3(0, 0.56f - box.Position.Y * scale, 0));
            figure = mi;
        }
        else figure = new MeshInstance3D { Mesh = Bust(main, m), Position = new Vector3(0, 0.56f, 0) };
        root.AddChild(figure);
        return root;
    }

    /// <summary>A great bust in a race's shape (front +Z, standing on y = 0): shoulders, neck, the head, and what the face
    /// has that a carver would cut: a dwarf's beard, an alien's vault, a kaijin's fronds.</summary>
    private static ArrayMesh Bust(StatueFigure f, Material m)
    {
        var face = f.Face;
        var p = new Parts
        {
            { Ball(0.5f, 1f, 12), Shaped(0, 0.16f, 0, new Vector3(0.62f, 0.32f, 0.36f)), m }, // shoulders
            { Cyl(0.1f, 0.2f, 8), 0, 0.36f, 0, m },
        };
        switch (face.Look)
        {
            case "aliens":
                p.Add(Ball(0.5f, 1f, 12), Shaped(0, 0.66f, 0.02f, new Vector3(0.36f, 0.5f, 0.38f)), m); // the tall vault
                break;
            case "kaijin":
                p.Add(Ball(0.5f, 1f, 12), Shaped(0, 0.58f, 0.03f, new Vector3(0.48f, 0.34f, 0.4f)), m); // the broad head
                foreach (float x in new[] { -1f, 1f })
                    for (int i = 0; i < 3; i++)
                        p.Add(Cone(0.035f, 0.005f, 0.2f, 5), At(x * 0.25f, 0.62f + 0.06f * (i - 1), -0.02f, 0, 0, -x * (0.9f + 0.25f * i)), m); // gill-fronds
                break;
            default:
                p.Add(Ball(0.19f, 0.4f, 12), 0, 0.6f, 0.01f, m);
                if (face.Bearded) p.Add(Cone(0.17f, 0.04f, 0.34f, 8), At(0, 0.42f, 0.11f, Mathf.Pi, 0, 0), m); // the beard, falling
                if (face.Hair.Id is "mane" or "long" or "buns" or "crown") p.Add(Ball(0.2f, 0.3f, 10), 0, 0.68f, -0.04f, m);
                break;
        }
        return Compose(p);
    }
}
