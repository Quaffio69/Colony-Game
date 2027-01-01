using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Items;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// Draws each colonist in its race's figure and as its portrait shows it (clothes, skin, hair, beard, eyes, gills: Looks), smoothed between simulation ticks: it turns to face where it walks or works,
/// hops up and down a level where there is no stair, swings its arms and legs as it goes and its tool as it works; its
/// load held out in front, its weapon in the right hand, shield on the left arm, body armour, a health bar when hurt, a
/// red marker when drafted; asleep, it lies on its back; struck down, on its side.
/// <para>People are instanced: one MultiMesh per part (bodies, loads, armour, weapons, shields, rings, bars, markers,
/// scaffolds), their buffers written each frame, so a crowd costs a few draws, not a node tree each (2000 colonists as nodes
/// were 10k+ draws and ~30 ms a frame). Name tags and ASCII markers come from small pools given to the people nearest
/// the camera. Machines (few, articulated) keep a node rig each.</para>
/// </summary>
public partial class ColonistView : Node3D
{
    private const float BodyHeight = 0.8f;
    /// <summary>Name tags shown at once (nearest the camera first); a crowd of names is unreadable anyway.</summary>
    private const int MaxTags = 48;
    /// <summary>ASCII markers (the renderer draws at most 64).</summary>
    private const int MaxMarkers = 64;

    private ColonySim _sim = null!;
    public ColonySim Sim => _sim;
    private WorldView _world = null!;
    private readonly List<View> _views = new(); // machines
    private float _time;
    private static readonly Shader BarShader = GD.Load<Shader>("res://shaders/health_bar.gdshader");
    private ShaderMaterial _barMat = null!;

    private sealed class View
    {
        public Colonist Colonist = null!;
        public Node3D Root = null!, Body = null!;
        public MeshInstance3D Load = null!;
        public Node3D? Boom, Stick, Bucket; // the excavator's arm (scoops while it digs)
        public MeshInstance3D? Seat; // a machine's driver, in its colour, while someone drives it
        public Label3D Tag = null!;
        public Colonist? ShownDriver;
        public float Heading; // where a machine's tracks or wheels point
        public Node3D? House; public float Slew; // the excavator's house and where it faces (world angle)
        public int Race; // its colony's race when built (rebuilt if the colony changes side)
    }

    /// <summary>The look a colonist is drawn in (its colony's race's: <see cref="RaceLooks"/>), a captive in its own people's.</summary>
    private int RaceOf(Colonist c) => RaceLooks.OfFaction(_sim, c.IsCaptive && (uint)c.CaptiveFrom < (uint)_sim.Factions.Count ? c.CaptiveFrom : c.Faction);
    /// <summary>The peoples drawn: dwarves, aliens, kaijin.</summary>
    private static int Rigs => RaceLooks.Count; // a rig per look

    // ---- The crowd: one MultiMesh per part ----------------------------------------------------------------------

    /// <summary>One instanced part: its buffer (12 transform floats, then colour and custom data if used) filled each frame.</summary>
    private sealed class Layer
    {
        /// <summary>While set, <see cref="Put"/> records the part as a model piece instead of drawing it (<see cref="Figure"/>).</summary>
        public static List<Piece>? Capture;
        private readonly Mesh _model;
        private readonly Material? _modelMat;
        public readonly MultiMeshInstance3D Node;
        private readonly int _stride;
        private readonly bool _colors, _custom;
        private float[] _buf = [];
        private int _n, _shown = -1;

        public Layer(Node3D parent, string name, Mesh mesh, Material material, bool colors, bool custom, bool shadows, Aabb box)
        {
            _model = mesh;
            _modelMat = material;
            _colors = colors;
            _custom = custom;
            _stride = 12 + (colors ? 4 : 0) + (custom ? 4 : 0);
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = colors, UseCustomData = custom, Mesh = mesh, InstanceCount = 0 };
            Node = new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = mm,
                MaterialOverride = material,
                CustomAabb = box,
                CastShadow = shadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
            };
            parent.AddChild(Node);
        }

        public void Begin()
        {
            _n = 0;
            if (_sprite is { Ready: true } s && !_swapped) Swap(s);
        }

        // ---- As a sprite part (PartSprites): asked for on the first Put, swapped in once baked ----------------------

        private System.Func<PartSprite?>? _request;
        private PartSprite? _sprite;
        private Layer? _absorbs;
        private bool _swapped, _hidden;

        /// <summary>Draws this part as a sprite once baked (the model till then). <paramref name="absorbs"/>: a layer
        /// drawn with the same transforms whose parts the sprite holds too (a body's fixed parts): hidden then.</summary>
        public Layer SpriteFrom(System.Func<PartSprite?> request, Layer? absorbs = null)
        {
            _request = request;
            _absorbs = absorbs;
            return this;
        }

        private void Swap(PartSprite s)
        {
            if (s.Material(Main.StyledRender, DwarfRender.GlyphAtlas.Dwarf) is not { } mat) return;
            var old = Node.Multimesh;
            Node.Multimesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = old.UseColors, UseCustomData = old.UseCustomData,
                Mesh = PartSprites.Quad, InstanceCount = 0,
            };
            Node.MaterialOverride = mat;
            _shown = -1;
            _swapped = true;
            if (_absorbs != null) { _absorbs._hidden = true; _absorbs.Node.Visible = false; }
        }

        /// <summary>One instance: its transform, colour, and custom data (a health bar's fill, or a skin colour: <paramref name="skin"/>).</summary>
        public void Put(in Transform3D t, Color c = default, float custom = 0, Color skin = default)
        {
            if (Capture != null) { Capture.Add(new Piece(_model, _modelMat, t, _colors ? c : Colors.White, _custom && skin.A > 0 ? skin : default)); return; }
            if (_hidden) return;
            if (_request != null) { _sprite = _request(); _request = null; }
            int o = _n * _stride;
            if (o + _stride > _buf.Length) System.Array.Resize(ref _buf, System.Math.Max(64 * _stride, _buf.Length * 2));
            var b = _buf;
            var x = t.Basis;
            b[o] = x.X.X; b[o + 1] = x.Y.X; b[o + 2] = x.Z.X; b[o + 3] = t.Origin.X;
            b[o + 4] = x.X.Y; b[o + 5] = x.Y.Y; b[o + 6] = x.Z.Y; b[o + 7] = t.Origin.Y;
            b[o + 8] = x.X.Z; b[o + 9] = x.Y.Z; b[o + 10] = x.Z.Z; b[o + 11] = t.Origin.Z;
            o += 12;
            if (_colors) { b[o] = c.R; b[o + 1] = c.G; b[o + 2] = c.B; b[o + 3] = c.A; o += 4; }
            if (_custom)
            {
                if (skin.A > 0) { b[o] = skin.R; b[o + 1] = skin.G; b[o + 2] = skin.B; b[o + 3] = 1; }
                else { b[o] = custom; b[o + 1] = b[o + 2] = b[o + 3] = 0; }
            }
            _n++;
        }

        public void End()
        {
            if (_n == 0 && _shown == 0) return;
            var mm = Node.Multimesh;
            int capacity = _buf.Length / _stride;
            if (mm.InstanceCount != capacity) mm.InstanceCount = capacity;
            if (_n > 0) mm.Buffer = _buf;
            mm.VisibleInstanceCount = _n;
            if (!_hidden) Node.Visible = _n > 0; // (an empty layer costs no draws: there are many, by race and style)
            _shown = _n;
        }
    }

    private Layer _loads = null!, _bars = null!, _markers = null!, _scaffolds = null!;
    // Features by style, each a layer in its own colour (Looks): beards, moustaches, hair styles and fur (dwarves), eyes,
    // antennae, crowns, gems, hair and fins (aliens), gills, eyes and jewels (kaijin).
    private Layer _beards = null!, _beardForked = null!, _beardBraids = null!, _beardBraid = null!, _beardBushy = null!, _tash = null!, _tashWide = null!, _fur = null!, _gills = null!;
    private Layer _alienEyes = null!, _alienEyes3 = null!, _alienAntennae = null!, _alienAntenna = null!, _alienCrest = null!, _alienBumps = null!, _alienGem = null!,
        _alienFilaments = null!, _alienFrill = null!, _alienFins = null!, _kaijinEyes = null!, _kaijinPearl = null!, _kaijinStuds = null!;
    private readonly Dictionary<string, Layer> _dwarfHair = new();
    private readonly List<Layer> _hair = new();
    private Aabb _box;

    /// <summary>Gear by item (<see cref="GearLooks"/>): a layer per model, made the first time someone wears it.</summary>
    private readonly Dictionary<ushort, Layer> _gear = new();
    private readonly List<Layer> _gearLayers = new();

    private Layer Gear(ItemType t)
    {
        if (_gear.TryGetValue(t.Index, out var layer)) return layer;
        var (mesh, tinted) = GearLooks.Model(t);
        Material? over = tinted ? GearLooks.Tint : null;
        layer = new Layer(this, $"Gear_{t.Id}", mesh, over!, true, false, true, _box)
            .SpriteFrom(() => PartSprites.Get($"gear_{t.Id}", () => mesh, over, this));
        _gear[t.Index] = layer;
        _gearLayers.Add(layer);
        return layer;
    }
    /// <summary>Per race: the tinted body (robe; flight suit; robe) and the fixed parts (bare head, belt, rune brooch; belt, neck, head; sash, head).</summary>
    private readonly Layer[] _bodies = new Layer[Rigs], _fixed = new Layer[Rigs], _arms = new Layer[Rigs], _legs = new Layer[Rigs];
    /// <summary>Dwarves by build and stage of dress (<see cref="DwarfBody"/>), bare arms, legs bare, trousered or booted; nobles' capes and trims.</summary>
    private readonly Layer[] _dwarfBodies = new Layer[Plumps * Dress.Stages], _dwarfLegs = new Layer[3], _trims = new Layer[3];
    private Layer _dwarfBareArm = null!, _cape = null!;
    private readonly List<Layer> _dressLayers = new();

    // ---- The two peoples (feet at the origin, facing +x, about BodyHeight tall) ------------------------------

    /// <summary>Dwarf builds: stout, round, barrel (<see cref="PlumpOf"/>), each a little wider and with more belly.</summary>
    private const int Plumps = 3;
    /// <summary>A colonist's build (a dwarf's), steady from its genes.</summary>
    private static int PlumpOf(Colonist c) => (int)(((c.Genes ^ (ulong)c.Id) * 0x9E3779B97F4A7C15UL >> 40) % Plumps);
    /// <summary>How much wider a build sets its shoulders and hips.</summary>
    private static float Girth(int plump) => 1 + 0.09f * plump;

    private static StandardMaterial3D Linen => new() { AlbedoColor = new Color("#dccca4"), Roughness = 0.95f };
    private static StandardMaterial3D Breeches => new() { AlbedoColor = new Color("#6e4c30"), Roughness = 0.9f };
    private static StandardMaterial3D Felt => new() { AlbedoColor = new Color("#4d3c2d"), Roughness = 1f };
    private static StandardMaterial3D Brass => new() { AlbedoColor = new Color("#d8b04a"), Metallic = 0.7f, Roughness = 0.35f };

    /// <summary>
    /// A dwarf's squat body in a build, in its skin (a smooth doll's body: nothing shown bare), and what it has on at a stage
    /// of dress (<see cref="Dress"/>): smallclothes; trousers; a tunic in the person's colour with the rune brooch at its
    /// collar; a belt with a brass buckle; a felt cowl, a strap and a pouch. Boots and sleeves come with the limbs.
    /// </summary>
    private static Mesh DwarfBody(Material tint, int plump, int stage)
    {
        var skin = DwarfSkin;
        float f = plump * 0.5f;                                   // 0 stout, ½ round, 1 barrel
        float tr = 0.165f + 0.035f * f, tsx = 0.9f + 0.12f * f;   // the chest's radius and depth
        float br = 0.1f + 0.055f * f, bx = 0.035f + 0.05f * f;    // the belly's radius and how far it stands out
        float pr = 0.13f + 0.03f * f;                             // the hips'
        var chest = new Vector3(tsx, 1, 1.05f);
        var belly = new Vector3(1, 1, 1.2f);
        var hips = new Vector3(0.92f, 1, 1.12f);
        var shoulders = new Vector3(0.85f, 1, 1.05f + 0.1f * f);
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Ball(tr, 0.34f, 16), MeshKit.Shaped(0, 0.44f, 0, chest), skin);
        p.Add(MeshKit.Ball(br, 0.2f + 0.06f * f, 14), MeshKit.Shaped(bx, 0.37f, 0, belly), skin);
        p.Add(MeshKit.Ball(pr, 0.2f, 14), MeshKit.Shaped(0, 0.3f, 0, hips), skin);
        p.Add(MeshKit.Ball(0.17f, 0.12f, 14), MeshKit.Shaped(0, 0.52f, 0, shoulders), skin);
        if (stage >= Dress.Smallclothes) // a wrap about the hips: linen smallclothes, then the trousers' seat
        {
            bool trousers = stage >= Dress.Trousers;
            p.Add(MeshKit.Cone(pr * 1.05f, pr, trousers ? 0.16f : 0.11f, 14), MeshKit.Shaped(0, trousers ? 0.3f : 0.28f, 0, hips), trousers ? Breeches : Linen);
        }
        float front = bx + br * 0.95f;
        if (stage >= Dress.Tunic) // the tunic over the chest, belly and shoulders, its skirt over the trousers' top
        {
            const float g = 1.06f;
            p.Add(MeshKit.Ball(tr * g, 0.35f, 16), MeshKit.Shaped(0, 0.44f, 0, chest), tint);
            p.Add(MeshKit.Ball(br * g, (0.2f + 0.06f * f) * 1.04f, 14), MeshKit.Shaped(bx, 0.37f, 0, belly), tint);
            p.Add(MeshKit.Ball(0.17f * g, 0.125f, 14), MeshKit.Shaped(0, 0.52f, 0, shoulders), tint);
            p.Add(MeshKit.Cone(pr * 1.16f, pr * 1.02f, 0.12f, 14), MeshKit.Shaped(0, 0.3f, 0, hips), tint);
            var rune = new StandardMaterial3D { AlbedoColor = new Color("#9fe8ff"), EmissionEnabled = true, Emission = new Color("#7fd8ff"), EmissionEnergyMultiplier = 2.2f };
            p.Add(MeshKit.Ball(0.03f, 0.06f, 8), tr * tsx * g * 0.93f + 0.012f, 0.5f, 0, rune);
            front = bx + br * g * 0.95f;
        }
        if (stage >= Dress.Belted) // a belt round the waist and belly, buckled in brass at the front
        {
            float back = -tr * tsx * 1.06f, hx = (front - back) / 2 + 0.012f, cx = (front + back) / 2, hz = tr * 1.05f * 1.06f + 0.012f;
            p.Add(MeshKit.Cone(1, 1, 0.045f, 18), MeshKit.Shaped(cx, 0.35f, 0, new Vector3(hx, 1, hz)), Leather);
            p.Add(MeshKit.Box(0.02f, 0.05f, 0.06f), front + 0.012f, 0.35f, 0, Brass);
        }
        if (stage >= Dress.Full) // a felt cowl about the shoulders, a strap across the chest to a pouch at the hip
        {
            p.Add(MeshKit.Ring(0.1f, 0.2f, 16), MeshKit.Shaped(-0.01f, 0.52f, 0, new Vector3(0.92f, 1.4f, 1.08f + 0.08f * f)), Felt);
            p.Add(MeshKit.Capsule(0.014f, 0.36f, 6), MeshKit.Shaped(tr * tsx * 1.06f + 0.004f, 0.43f, 0, Vector3.One, rx: 0.75f), Leather);
            p.Add(MeshKit.Box(0.07f, 0.08f, 0.04f), 0.03f, 0.29f, -(pr * 1.2f + 0.02f), Leather);
        }
        return MeshKit.Compose(p);
    }

    /// <summary>A dwarf's bare arm from the shoulder (hanging down -y, <see cref="ArmLength"/> to the hand), in its skin.</summary>
    private static Mesh DwarfBareArm()
    {
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Cone(0.055f, 0.042f, 0.2f, 10), 0, -0.1f, 0, DwarfSkin);
        p.Add(MeshKit.Ball(0.045f, 0.085f, 10), 0, -0.24f, 0, DwarfSkin);
        return MeshKit.Compose(p);
    }

    /// <summary>A dwarf's leg from the hip: bare (0), in trousers with a bare foot (1), or trousered and booted (2).</summary>
    private static Mesh DwarfLeg(int kind)
    {
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Capsule(kind == 0 ? 0.05f : 0.056f, 0.26f, 10), 0, -0.12f, 0, kind == 0 ? DwarfSkin : Breeches);
        if (kind < 2)
            p.Add(MeshKit.Ball(0.042f, 0.06f, 10), MeshKit.Shaped(0.03f, -0.275f, 0, new Vector3(1.6f, 1, 1.1f)), DwarfSkin); // a bare foot
        else
        {
            p.Add(MeshKit.Cone(0.06f, 0.062f, 0.11f, 10), 0, -0.22f, 0, Leather);                                         // boot shaft
            p.Add(MeshKit.Ball(0.052f, 0.07f, 10), MeshKit.Shaped(0.045f, -0.27f, 0, new Vector3(1.8f, 1, 1.15f)), Leather); // and toe
        }
        return MeshKit.Compose(p);
    }

    /// <summary>A noble's cape (in its tier's purple, deepened) hanging from the shoulders down the back, clasped in brass.</summary>
    private static Mesh NobleCape(Material tint)
    {
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Cone(0.21f, 0.16f, 0.44f, 16), MeshKit.Shaped(-0.1f, 0.31f, 0, new Vector3(0.42f, 1, 1.25f)), tint);
        foreach (float z in new[] { -1f, 1f }) p.Add(MeshKit.Ball(0.025f, 0.05f, 8), 0.1f, 0.53f, z * 0.12f, Brass);
        return MeshKit.Compose(p);
    }

    /// <summary>A noble's red adornment, richer up the tiers (<c>data/council.json</c> trim): a red stripe round the cape's hem;
    /// with a collar of red fur too; or with an ermine mantle over the shoulders, spotted black.</summary>
    private static Mesh NobleTrim(int kind)
    {
        var red = new StandardMaterial3D { AlbedoColor = new Color("#c8202c"), Roughness = 0.6f };
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Cone(0.214f, 0.2f, 0.08f, 16), MeshKit.Shaped(-0.1f, 0.13f, 0, new Vector3(0.44f, 1, 1.27f)), red); // hem stripe
        if (kind >= 1)
        {
            var fur = new StandardMaterial3D { AlbedoColor = new Color("#a32630"), Roughness = 1f };
            p.Add(MeshKit.Ring(0.1f, 0.21f, 16), MeshKit.Shaped(-0.01f, 0.54f, 0, new Vector3(0.95f, 1.6f, 1.12f)), fur);
        }
        if (kind >= 2)
        {
            var ermine = new StandardMaterial3D { AlbedoColor = new Color("#efe8da"), Roughness = 1f };
            var spot = new StandardMaterial3D { AlbedoColor = new Color("#1c1a1c"), Roughness = 1f };
            p.Add(MeshKit.Ball(0.22f, 0.17f, 16), MeshKit.Shaped(-0.01f, 0.5f, 0, new Vector3(0.95f, 1, 1.18f)), ermine);
            for (int i = 0; i < 8; i++)
            {
                float a = i / 8f * Mathf.Tau;
                p.Add(MeshKit.Ball(0.014f, 0.03f, 6), -0.01f + Mathf.Cos(a) * 0.2f, 0.47f, Mathf.Sin(a) * 0.25f, spot);
            }
        }
        return MeshKit.Compose(p);
    }

    /// <summary>Which red adornment a noble tier wears.</summary>
    private static int TrimKind(string trim) => trim switch { "mantle" => 2, "collar" => 1, _ => 0 };

    private static StandardMaterial3D DwarfSkin => PartSprites.Skin(new Color("#e2b28c"));
    private static StandardMaterial3D Leather => new() { AlbedoColor = new Color("#5a3a22"), Roughness = 0.9f };
    private static StandardMaterial3D UnderSuit => new() { AlbedoColor = new Color("#323a48"), Metallic = 0.3f, Roughness = 0.55f };
    private static StandardMaterial3D AlienSkin => PartSprites.Skin(new Color("#9b8ce6"), 0.55f);

    /// <summary>Eyes as the portraits draw them, big for the head: a white with a dark pupil looking out and a glint.</summary>
    private static readonly StandardMaterial3D EyeWhite = new() { AlbedoColor = new Color("#f2ece0"), Roughness = 0.4f };
    private static readonly StandardMaterial3D Pupil = new() { AlbedoColor = new Color("#16141a"), Roughness = 0.15f };

    /// <summary>The dwarf head's centre and size as modelled, and how much bigger it is drawn (a cartoon head, big for the
    /// body, as the portraits' are): the head, hair, beard and moustache are scaled about its centre (<see cref="Enlarge"/>).</summary>
    private const float DwarfHeadY = 0.68f, DwarfHeadR = 0.16f, DwarfHeadK = 1.18f;

    /// <summary>Parts from <paramref name="from"/> on scaled about the dwarf head's centre by <see cref="DwarfHeadK"/>.</summary>
    private static void Enlarge(MeshKit.Parts p, int from = 0)
    {
        var s = new Transform3D(Basis.FromScale(Vector3.One * DwarfHeadK), new Vector3(0, DwarfHeadY * (1 - DwarfHeadK), 0));
        for (int i = from; i < p.Count; i++) p[i] = (p[i].Mesh, s * p[i].At, p[i].Mat);
    }

    /// <summary>A point by the dwarf head, moved as <see cref="Enlarge"/> moves it.</summary>
    private static Vector3 OnHead(float x, float y, float z) => new Vector3(0, DwarfHeadY, 0) + (new Vector3(x, y, z) - new Vector3(0, DwarfHeadY, 0)) * DwarfHeadK;

    /// <summary>A dwarf's bare head (a big cartoon head in its skin: ears, a big nose, big eyes); its belt and the rune
    /// brooch at its collar come with its clothes (<see cref="DwarfBody"/>).</summary>
    private static Mesh DwarfHead()
    {
        var skin = DwarfSkin;
        var p = new MeshKit.Parts();
        const float y = DwarfHeadY, r = DwarfHeadR;
        p.Add(MeshKit.Ball(r, r * 1.85f, 16), MeshKit.Shaped(0, y, 0, new Vector3(0.95f, 1, 1)), skin);          // head
        p.Add(MeshKit.Ball(0.065f, 0.1f, 10), MeshKit.Shaped(0.11f, y - 0.07f, 0, new Vector3(1, 1, 1.5f)), skin); // jowls, under the cheeks
        p.Add(MeshKit.Ball(0.05f, 0.1f, 10), 0.155f, y - 0.03f, 0, skin);                                     // the big nose
        foreach (float z in new[] { -1f, 1f })
        {
            p.Add(MeshKit.Ball(0.04f, 0.08f, 8), MeshKit.Shaped(-0.01f, y - 0.005f, z * r * 0.98f, new Vector3(0.7f, 1, 0.45f)), skin); // ear
            p.Add(MeshKit.Ball(0.034f, 0.068f, 10), MeshKit.Shaped(0.128f, y + 0.035f, z * 0.06f, new Vector3(0.55f, 1, 1)), EyeWhite);
            p.Add(MeshKit.Ball(0.02f, 0.04f, 8), MeshKit.Shaped(0.148f, y + 0.03f, z * 0.058f, new Vector3(0.5f, 1, 1)), Pupil);
        }
        Enlarge(p);
        return MeshKit.Compose(p);
    }

    /// <summary>A dwarf's arm from the shoulder (hanging down -y, <see cref="ArmLength"/> to the hand): a wide sleeve in the
    /// person's colour, flaring at the cuff, and a hand.</summary>
    private static Mesh DwarfArm(Material tint)
    {
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Cone(0.068f, 0.045f, 0.2f, 10), 0, -0.1f, 0, tint);
        p.Add(MeshKit.Ball(0.045f, 0.085f, 10), 0, -0.24f, 0, DwarfSkin);
        return MeshKit.Compose(p);
    }

    /// <summary>An alien's flight suit (in the person's colour): an egg of a chest over rounded hips, and shoulder pads.</summary>
    private static Mesh AlienSuit(Material tint)
    {
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Ball(0.16f, 0.3f, 16), MeshKit.Shaped(0, 0.47f, 0, new Vector3(0.78f, 1, 1)), tint);  // chest
        p.Add(MeshKit.Ball(0.12f, 0.18f, 14), MeshKit.Shaped(0, 0.36f, 0, new Vector3(0.85f, 1, 1)), tint); // hips
        foreach (float z in new[] { -0.15f, 0.15f })
            p.Add(MeshKit.Ball(0.075f, 0.1f, 12), 0, 0.585f, z, tint);                                    // shoulder pads
        return MeshKit.Compose(p);
    }

    /// <summary>
    /// An alien's belt, its slender neck and great head in its skin (a domed cranium over a small round chin); its eyes,
    /// antennae, crest stone and the rest are their own layers, in their own colours (its limbs too, to swing).
    /// </summary>
    private static Mesh AlienBody()
    {
        var skin = AlienSkin;
        var signal = new StandardMaterial3D { AlbedoColor = new Color("#8ff0ff"), EmissionEnabled = true, Emission = new Color("#4fd8ff"), EmissionEnergyMultiplier = 2.6f };
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Ring(0.1f, 0.135f, 16), MeshKit.Shaped(0, 0.335f, 0, new Vector3(0.88f, 1.2f, 1)), UnderSuit); // belt
        p.Add(MeshKit.Ball(0.02f, 0.04f, 8), 0.122f, 0.335f, 0, signal);           // belt light
        p.Add(MeshKit.Cone(0.042f, 0.032f, 0.13f, 10), 0, 0.645f, 0, skin);        // neck
        p.Add(MeshKit.Ball(0.155f, 0.24f, 18), -0.015f, 0.83f, 0, skin);           // cranium
        p.Add(MeshKit.Ball(0.08f, 0.13f, 12), MeshKit.Shaped(0.03f, 0.735f, 0, new Vector3(1, 1, 0.85f)), skin); // small round chin
        return MeshKit.Compose(p);
    }

    /// <summary>An alien's arm from the shoulder (hanging down -y): a slim under-suit sleeve and a lavender hand.</summary>
    private static Mesh AlienArm()
    {
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Capsule(0.03f, 0.26f, 8), 0, -0.12f, 0, UnderSuit);
        p.Add(MeshKit.Ball(0.037f, 0.07f, 10), 0, -0.27f, 0, AlienSkin);
        return MeshKit.Compose(p);
    }

    /// <summary>An alien's leg from the hip: a rounded under-suit leg and a boot.</summary>
    private static Mesh AlienLeg()
    {
        var p = new MeshKit.Parts();
        var under = UnderSuit;
        p.Add(MeshKit.Capsule(0.042f, 0.3f, 8), 0, -0.15f, 0, under);
        p.Add(MeshKit.Ball(0.05f, 0.05f, 10), MeshKit.Shaped(0.03f, -0.3f, 0, new Vector3(1.5f, 1, 1.1f)), under);
        return MeshKit.Compose(p);
    }

    private static StandardMaterial3D KaijinScale => PartSprites.Skin(new Color("#f0abba"), 0.45f); // (an axolotl's smooth skin, in each one's colour)
    private static StandardMaterial3D Lacquer => new() { AlbedoColor = new Color("#b8322a"), Metallic = 0.1f, Roughness = 0.3f };

    /// <summary>A kaijin's robe (in the person's colour): a long layered robe flaring to the ground, broad shoulders under a
    /// stiff collar, and wide sleeves come with the arms.</summary>
    private static Mesh KaijinRobe(Material tint)
    {
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Cone(0.25f, 0.13f, 0.44f, 14), 0, 0.22f, 0, tint);                                      // robe
        p.Add(MeshKit.Cone(0.27f, 0.25f, 0.06f, 14), 0, 0.03f, 0, tint);                                      // its hem, flared
        p.Add(MeshKit.Ball(0.15f, 0.12f, 14), MeshKit.Shaped(0, 0.5f, 0, new Vector3(0.8f, 1, 1.25f)), tint); // shoulders
        p.Add(MeshKit.Cone(0.1f, 0.13f, 0.08f, 12), 0, 0.57f, 0, tint);                                       // high collar
        return MeshKit.Compose(p);
    }

    /// <summary>
    /// A kaijin's lacquered sash and its head: an axolotl's, broad and flat in its own skin's colour (the skin channel),
    /// a wide smile across the front. Its eyes, gills and jewels are their own layers, in their own colours.
    /// </summary>
    private static Mesh KaijinBody()
    {
        var skin = KaijinScale;
        var mouth = new StandardMaterial3D { AlbedoColor = new Color("#4a2030"), Roughness = 0.7f };
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Ring(0.15f, 0.19f, 18), MeshKit.Shaped(0, 0.36f, 0, new Vector3(1, 1.5f, 1)), Lacquer); // sash
        p.Add(MeshKit.Cone(0.07f, 0.1f, 0.1f, 12), 0, 0.6f, 0, skin);                                          // neck, under the collar
        p.Add(MeshKit.Ball(0.15f, 0.2f, 18), MeshKit.Shaped(0.03f, 0.71f, 0, new Vector3(1.05f, 0.85f, 1.3f)), skin); // the broad flat head
        p.Add(MeshKit.Ball(0.012f, 0.024f, 6), MeshKit.Shaped(0.185f, 0.665f, 0, new Vector3(0.6f, 0.5f, 8f)), mouth); // the wide smile
        return MeshKit.Compose(p);
    }

    /// <summary>A kaijin's gills (tinted their colour): three feathery fronds each side, fanning up, out and back from behind
    /// the head. Its origin is where they root (<see cref="GillRoot"/>), so a style scales them from there.</summary>
    private static Mesh KaijinGills(Material tint)
    {
        var p = new MeshKit.Parts();
        foreach (float s in new[] { -1f, 1f })
            for (int k = 0; k < 3; k++)
            {
                var root = new Vector3(-0.02f * k, -0.035f * k, s * 0.13f);
                var dir = new Vector3(-0.35f, 0.85f - 0.5f * k, s * 0.8f).Normalized();
                const float len = 0.15f;
                var turn = new Basis(new Quaternion(Vector3.Up, dir));
                p.Add(MeshKit.Cone(0.016f, 0.006f, len, 6), new Transform3D(turn, root + dir * len / 2), tint);                 // the stalk
                p.Add(MeshKit.Ball(0.035f, len * 0.9f, 8), new Transform3D(turn.Scaled(new Vector3(1, 1, 0.35f)), root + dir * len * 0.6f), tint); // its feathery fringe
            }
        return MeshKit.Compose(p);
    }

    /// <summary>Where a kaijin's gills root (behind the top of its head), in its body's frame.</summary>
    private static readonly Vector3 GillRoot = new(-0.04f, 0.74f, 0);

    // ---- Beards and hair (tinted the hair's colour; origins where they hang from, so styles scale from there) --------

    /// <summary>Where a dwarf's beard hangs from (its chin), in its body's frame.</summary>
    private static readonly Vector3 Chin = OnHead(0.1f, DwarfHeadY - 0.1f, 0);

    /// <summary>A full beard from the chin down, narrowing to a point (scaled for long, short, spade and the rest).</summary>
    private static Mesh BeardFull(Material tint) =>
        MeshKit.Compose(new MeshKit.Parts { { MeshKit.Cone(0.02f, 0.13f, 0.26f, 10), MeshKit.At(0, -0.13f, 0), tint } });

    /// <summary>A forked beard: two points under the chin.</summary>
    private static Mesh BeardForked(Material tint)
    {
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Cone(0.1f, 0.13f, 0.08f, 10), 0, -0.04f, 0, tint);
        foreach (float z in new[] { -0.055f, 0.055f })
            p.Add(MeshKit.Cone(0.012f, 0.075f, 0.24f, 8), MeshKit.At(0, -0.17f, z, z > 0 ? -0.18f : 0.18f), tint);
        return MeshKit.Compose(p);
    }

    /// <summary>A beard in braids (two, or one), each ringed in gold at its end.</summary>
    private static Mesh BeardBraids(Material tint, bool twin)
    {
        var gold = new StandardMaterial3D { AlbedoColor = new Color("#e8b840"), Metallic = 0.8f, Roughness = 0.3f };
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Cone(0.07f, 0.13f, 0.1f, 10), 0, -0.05f, 0, tint);
        foreach (float z in twin ? new[] { -0.045f, 0.045f } : new[] { 0f })
        {
            p.Add(MeshKit.Capsule(0.028f, 0.3f, 8), 0.01f, -0.2f, z, tint);
            p.Add(MeshKit.Cyl(0.034f, 0.035f, 8), 0.01f, -0.31f, z, gold);
        }
        return MeshKit.Compose(p);
    }

    /// <summary>A bushy beard: a great round bush under the chin, wider than the face.</summary>
    private static Mesh BeardBushy(Material tint) =>
        MeshKit.Compose(new MeshKit.Parts { { MeshKit.Ball(0.15f, 0.24f, 12), MeshKit.Shaped(-0.01f, -0.09f, 0, new Vector3(0.75f, 1, 1.2f)), tint } });

    /// <summary>The hair over the crown, the base of every dwarf style but a bald head and a crest: it leaves the face,
    /// ears and brow bare.</summary>
    private static void Cap(MeshKit.Parts p, Material tint, float puff = 1)
    {
        const float y = DwarfHeadY;
        p.Add(MeshKit.Ball(0.165f * puff, 0.25f * puff, 14), MeshKit.Shaped(-0.045f, y + 0.045f, 0, new Vector3(1, 1, 1.02f), 0, 0, 0.3f), tint);
    }

    /// <summary>A dwarf's hair by its portrait's style (<c>FaceLooks</c> HairIds: crop, long, mohawk, topknot, side, buns,
    /// crown, mane; bald draws none), in its hair's colour, on the bare head.</summary>
    private static Mesh DwarfHair(Material tint, string style)
    {
        const float y = DwarfHeadY;
        var p = new MeshKit.Parts();
        switch (style)
        {
            case "mohawk": // a crest from brow to nape, the sides shaved
                p.Add(MeshKit.Ball(0.17f, 0.19f, 12), MeshKit.Shaped(-0.03f, y + 0.08f, 0, new Vector3(1, 1, 0.28f), 0, 0, 0.2f), tint);
                break;
            case "topknot":
                Cap(p, tint);
                p.Add(MeshKit.Ball(0.06f, 0.11f, 10), -0.05f, y + 0.2f, 0, tint);
                p.Add(MeshKit.Cone(0.04f, 0.015f, 0.08f, 8), -0.06f, y + 0.28f, 0, tint);
                break;
            case "side": // braids hanging down each side of the face
                Cap(p, tint);
                foreach (float z in new[] { -1f, 1f })
                {
                    p.Add(MeshKit.Capsule(0.032f, 0.3f, 8), MeshKit.At(0.0f, y - 0.14f, z * 0.165f, z * 0.1f), tint);
                    p.Add(MeshKit.Ball(0.03f, 0.04f, 8), 0.0f, y - 0.3f, z * 0.18f, tint);
                }
                break;
            case "buns":
                Cap(p, tint);
                foreach (float z in new[] { -1f, 1f }) p.Add(MeshKit.Ball(0.07f, 0.13f, 10), -0.06f, y + 0.12f, z * 0.13f, tint);
                break;
            case "crown": // a braid round the head like a crown
                Cap(p, tint);
                p.Add(MeshKit.Ring(0.125f, 0.19f, 18), MeshKit.Shaped(-0.035f, y + 0.09f, 0, new Vector3(1, 1.6f, 1), 0, 0, 0.3f), tint);
                break;
            case "long": // loose down the back to the shoulder blades
                Cap(p, tint);
                p.Add(MeshKit.Ball(0.16f, 0.38f, 12), MeshKit.Shaped(-0.085f, y - 0.1f, 0, new Vector3(0.55f, 1, 1.08f)), tint);
                break;
            case "mane": // a wild mane all round
                Cap(p, tint, 1.18f);
                p.Add(MeshKit.Ball(0.2f, 0.42f, 12), MeshKit.Shaped(-0.08f, y - 0.06f, 0, new Vector3(0.6f, 1, 1.15f)), tint);
                break;
            default: // crop
                Cap(p, tint);
                break;
        }
        Enlarge(p);
        return MeshKit.Compose(p);
    }

    /// <summary>Where a dwarf's moustache hangs from (under its nose), in its body's frame.</summary>
    private static readonly Vector3 Lip = OnHead(0.16f, DwarfHeadY - 0.075f, 0);

    /// <summary>A moustache from under the nose: two lobes drooping to the sides (wide: waxed out level, as tusks or a
    /// handlebar).</summary>
    private static Mesh Moustache(Material tint, bool wide)
    {
        var p = new MeshKit.Parts();
        foreach (float z in new[] { -1f, 1f })
            p.Add(MeshKit.Capsule(0.026f, wide ? 0.17f : 0.13f, 8),
                MeshKit.At(0, wide ? 0 : -0.035f, z * (wide ? 0.075f : 0.05f), z * (wide ? 1.35f : 0.75f)), tint);
        return MeshKit.Compose(p);
    }

    /// <summary>A fur collar over the robe's shoulders (a dwarf whose portrait wears fur rather than a cloak).</summary>
    private static Mesh FurCollar()
    {
        var fur = new StandardMaterial3D { AlbedoColor = new Color("#8a6a4a"), Roughness = 1f };
        return MeshKit.Compose(new MeshKit.Parts { { MeshKit.Ring(0.1f, 0.2f, 16), MeshKit.Shaped(-0.01f, 0.53f, 0, new Vector3(0.9f, 1.5f, 1.05f)), fur } });
    }

    // ---- Aliens' and kaijin's features (origins at the body's, in its frame) ------------------------------------------

    /// <summary>A tinted material that glows in its tint once baked (the sprite's glow mask; the stand-in model doesn't).</summary>
    private static StandardMaterial3D GlowTint() => new()
    {
        AlbedoColor = Colors.White, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, EmissionEnabled = true, Emission = Colors.Black, Roughness = 0.3f,
    };

    /// <summary>An alien's eyes (tinted their colour, glossy): two great almonds slanting back, or three (a third over them).
    /// Their origin is between them, so a style scales them from there.</summary>
    private static Mesh AlienEyes(Material tint, bool three)
    {
        var p = new MeshKit.Parts();
        foreach (float z in new[] { -1f, 1f })
            p.Add(MeshKit.Ball(0.05f, 0.1f, 10), MeshKit.Shaped(0, 0, z * 0.065f, new Vector3(0.55f, 0.75f, 1.1f), -z * 0.55f), tint);
        if (three) p.Add(MeshKit.Ball(0.03f, 0.06f, 8), MeshKit.Shaped(0.005f, 0.075f, 0, new Vector3(0.55f, 1, 1)), tint);
        p.Add(MeshKit.Ball(0.012f, 0.024f, 6), MeshKit.Shaped(0.028f, 0.018f, 0.075f, new Vector3(0.5f, 1, 1)), EyeWhite); // a glint (one eye: it reads at any size)
        return MeshKit.Compose(p);
    }

    /// <summary>Where an alien's eyes sit on its face, in its body's frame.</summary>
    private static readonly Vector3 AlienEyeAt = new(0.12f, 0.79f, 0);

    /// <summary>An alien's antennae (one or two): stalks in its skin with tips glowing in its glow colour.</summary>
    private static Mesh AlienAntennae(Material skin, Material glow, bool two)
    {
        var p = new MeshKit.Parts();
        foreach (float z in two ? new[] { -1f, 1f } : new[] { 0f })
        {
            var root = new Vector3(0.0f, 0.93f, z * 0.06f);
            var dir = new Vector3(0.12f, 1f, z * 0.32f).Normalized();
            var turn = new Basis(new Quaternion(Vector3.Up, dir));
            p.Add(MeshKit.Cone(0.013f, 0.008f, 0.17f, 6), new Transform3D(turn, root + dir * 0.085f), skin);
            p.Add(MeshKit.Ball(0.03f, 0.06f, 8), new Transform3D(Basis.Identity, root + dir * 0.18f), glow);
        }
        return MeshKit.Compose(p);
    }

    /// <summary>An alien's crown: a ridge from brow to nape, or a cluster of bumps, in its skin.</summary>
    private static Mesh AlienCrown(Material skin, bool bumps)
    {
        var p = new MeshKit.Parts();
        if (!bumps) p.Add(MeshKit.Ball(0.15f, 0.12f, 12), MeshKit.Shaped(-0.02f, 0.92f, 0, new Vector3(1, 1, 0.22f), 0, 0, 0.25f), skin);
        else
            for (int i = 0; i < 5; i++)
            {
                float a = (i - 2) * 0.45f;
                p.Add(MeshKit.Ball(0.03f, 0.06f, 8), -0.02f + 0.12f * Mathf.Cos(a * 0.6f) * 0.3f, 0.955f - Mathf.Abs(a) * 0.03f, Mathf.Sin(a) * 0.12f, skin);
            }
        return MeshKit.Compose(p);
    }

    /// <summary>The stone on an alien's brow, glowing in its glow colour.</summary>
    private static Mesh AlienGem(Material glow) =>
        MeshKit.Compose(new MeshKit.Parts { { MeshKit.Ball(0.026f, 0.052f, 8), MeshKit.Shaped(0.13f, 0.9f, 0, new Vector3(0.7f, 1, 1)), glow } });

    /// <summary>An alien's hair by style: trailing filaments down the back, or a frill down the crown (in its glow colour).</summary>
    private static Mesh AlienHair(Material tint, bool frill)
    {
        var p = new MeshKit.Parts();
        if (frill) p.Add(MeshKit.Ball(0.17f, 0.2f, 12), MeshKit.Shaped(-0.08f, 0.88f, 0, new Vector3(1, 1, 0.16f), 0, 0, 0.55f), tint);
        else
            foreach (float z in new[] { -0.07f, 0f, 0.07f })
                p.Add(MeshKit.Capsule(0.014f, 0.32f, 6), MeshKit.At(-0.15f, 0.74f, z, z * 2f, 0, -0.35f), tint);
        return MeshKit.Compose(p);
    }

    /// <summary>An alien's ear fins, in its skin.</summary>
    private static Mesh AlienFins(Material skin)
    {
        var p = new MeshKit.Parts();
        foreach (float z in new[] { -1f, 1f })
            p.Add(MeshKit.Ball(0.06f, 0.12f, 8), MeshKit.Shaped(-0.03f, 0.82f, z * 0.15f, new Vector3(0.9f, 1, 0.22f), z * 0.5f, 0, 0.5f), skin);
        return MeshKit.Compose(p);
    }

    /// <summary>A kaijin's eyes (tinted: beady black, or ringed gold, ruby or silver), small and wide on top of its head,
    /// each with a glint. Their origin is between them.</summary>
    private static Mesh KaijinEyes(Material tint)
    {
        var p = new MeshKit.Parts();
        foreach (float z in new[] { -1f, 1f })
        {
            p.Add(MeshKit.Ball(0.03f, 0.06f, 8), 0, 0, z * 0.1f, tint);
            p.Add(MeshKit.Ball(0.01f, 0.02f, 6), 0.024f, 0.014f, z * 0.1f - 0.008f, EyeWhite);
        }
        return MeshKit.Compose(p);
    }

    /// <summary>Where a kaijin's eyes sit, in its body's frame.</summary>
    private static readonly Vector3 KaijinEyeAt = new(0.14f, 0.765f, 0);

    /// <summary>A kaijin's jewels (tinted their metal): a pearl on the brow, or a row of studs or beads along it.</summary>
    private static Mesh KaijinJewels(Material tint, bool row)
    {
        var p = new MeshKit.Parts();
        if (!row) p.Add(MeshKit.Ball(0.026f, 0.052f, 8), 0.15f, 0.79f, 0, tint);
        else foreach (float z in new[] { -0.05f, 0f, 0.05f }) p.Add(MeshKit.Ball(0.017f, 0.034f, 6), 0.145f - Mathf.Abs(z) * 0.3f, 0.795f, z, tint);
        return MeshKit.Compose(p);
    }

    /// <summary>A kaijin's arm from the shoulder: a wide sleeve in the person's colour and a webbed sea-green hand.</summary>
    private static Mesh KaijinArm(Material tint)
    {
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Cone(0.06f, 0.075f, 0.19f, 10), 0, -0.095f, 0, tint);
        p.Add(MeshKit.Ball(0.045f, 0.08f, 10), MeshKit.Shaped(0, -0.24f, 0, new Vector3(1.2f, 1, 0.8f)), KaijinScale);
        return MeshKit.Compose(p);
    }

    /// <summary>A kaijin's leg from the hip: a scaled shin and a long webbed foot.</summary>
    private static Mesh KaijinLeg()
    {
        var p = new MeshKit.Parts();
        var scale = KaijinScale;
        p.Add(MeshKit.Capsule(0.04f, 0.24f, 8), 0, -0.14f, 0, scale);
        p.Add(MeshKit.Ball(0.055f, 0.04f, 10), MeshKit.Shaped(0.06f, -0.29f, 0, new Vector3(2.1f, 1, 1.3f)), scale);
        return MeshKit.Compose(p);
    }

    // The rigs (per race: dwarves, aliens, kaijin): where the arms and legs hang from, how far out the arms splay and how long
    // they are to the hand. Side +1 is the right (+z when facing +x), -1 the left.
    private static readonly Vector3[] Shoulder = [new(0, 0.5f, 0.175f), new(0, 0.565f, 0.175f), new(0, 0.54f, 0.17f)];
    private static readonly Vector3[] Hip = [new(0, 0.3f, 0.08f), new(0, 0.33f, 0.065f), new(0, 0.3f, 0.07f)];
    private static readonly float[] ArmLength = [0.24f, 0.27f, 0.26f], Splay = [0.26f, 0.12f, 0.22f];

    /// <summary>
    /// What the figures draw of a face (<see cref="Colony.Core.Agents.Faces"/>, docs/design/people.md), simply, so a
    /// colonist on the map is the one in its portrait: the skin's colour and its features, each a layer put in its own
    /// colour (dwarves: hair style, beard, moustache, fur collar; aliens: eyes by shape and colour, antennae, crest or
    /// bumps, crest stone, filaments or frill, ear fins; kaijin: gills by shape, eyes, jewels). Kept per colonist, made
    /// again when its genes, look or age change.
    /// </summary>
    private struct Looks
    {
        public ulong Genes;
        public int Look;
        public bool Child;
        public Color Skin;
        public Feature[] Features;
    }

    /// <summary>One feature: its layer, where it sits in the body's frame (scaled for its style), its colour.</summary>
    private readonly record struct Feature(Layer Layer, Transform3D At, Color Colour);

    private readonly Dictionary<int, Looks> _looks = new();

    private Looks LooksOf(Colonist c, int look)
    {
        if (_looks.TryGetValue(c.Id, out var l) && l.Genes == c.Genes && l.Look == look && l.Child == c.IsChild) return l;
        if (_looks.Count > _sim.Colonists.Count * 2 + 64) _looks.Clear(); // (those who left)
        var face = Colony.Core.Agents.Faces.Of(c.Genes, RaceLooks.Ids[look], c.IsChild);
        l = new Looks { Genes = c.Genes, Look = look, Child = c.IsChild, Skin = MeshKit.Rgb(face.Skin.Rgb) };
        var f = new List<Feature>(6);
        var hair = MeshKit.Rgb(face.Colours[1]);
        Transform3D At(Vector3 at, Vector3 scale) => new(Basis.FromScale(scale), at);
        if (face.Dwarf)
        {
            if (_dwarfHair.TryGetValue(face.Hair.Id, out var style)) f.Add(new(style, Transform3D.Identity, hair));
            if (face.Bearded)
            {
                float len = 0.75f + 0.5f * face.G[FaceLooks.DBeardLen], wide = face.G[FaceLooks.DBeardWide];
                var (beard, scale) = face.Beard.Id switch
                {
                    "forked" => (_beardForked, Vector3.One),
                    "braids" => (_beardBraids, Vector3.One),
                    "braid" => (_beardBraid, Vector3.One),
                    "bushy" => (_beardBushy, Vector3.One),
                    "long" => (_beards, new Vector3(1, 1.45f, 1)),
                    "short" => (_beards, new Vector3(1, 0.5f, 1)),
                    "spade" => (_beards, new Vector3(1.2f, 0.85f, 1.2f)),
                    "chops" => (_beards, new Vector3(0.85f, 0.4f, 0.85f)),
                    "goatee" => (_beards, new Vector3(0.55f, 0.45f, 0.55f)),
                    _ => (_beards, Vector3.One),
                };
                f.Add(new(beard, At(Chin, scale * new Vector3(wide * DwarfHeadK, len, wide * DwarfHeadK)), hair));
            }
            if (face.Moustache.Id != "none")
            {
                bool wideTash = face.Moustache.Id is "tusks" or "handlebar";
                f.Add(new(wideTash ? _tashWide : _tash, At(Lip, Vector3.One * (DwarfHeadK * face.G[FaceLooks.DTashSize])), hair));
            }
            if (face.G[FaceLooks.DCollar] > 0.5f) f.Add(new(_fur, Transform3D.Identity, default));
        }
        else if (face.Alien)
        {
            float size = face.G[FaceLooks.AEyeSize];
            var eyes = (int)face.G[FaceLooks.AEyes] switch // great almond, huge wraparound, round, narrow, small, three
            {
                1 => new Vector3(1.1f, 1.25f, 1.3f),
                2 => new Vector3(1, 1.15f, 0.85f),
                3 => new Vector3(1, 0.55f, 1.1f),
                4 => new Vector3(0.8f, 0.7f, 0.7f),
                _ => Vector3.One,
            } * size;
            f.Add(new((int)face.G[FaceLooks.AEyes] == 5 ? _alienEyes3 : _alienEyes, At(AlienEyeAt, eyes), MeshKit.Rgb(face.Colours[4])));
            float ant = 0.7f + 0.6f * face.G[FaceLooks.AAntLen];
            switch (face.Extra.Id)
            {
                case "antennae": f.Add(new(_alienAntennae, At(new Vector3(0, 0.93f * (1 - ant), 0), new Vector3(1, ant, 1)), hair)); break;
                case "antenna": f.Add(new(_alienAntenna, At(new Vector3(0, 0.93f * (1 - ant), 0), new Vector3(1, ant, 1)), hair)); break;
                case "crest": f.Add(new(_alienCrest, Transform3D.Identity, default)); break;
                case "bumps": f.Add(new(_alienBumps, Transform3D.Identity, default)); break;
            }
            if (face.Extra2.Id == "gem") f.Add(new(_alienGem, Transform3D.Identity, hair));
            if (face.Hair.Id == "filaments") f.Add(new(_alienFilaments, Transform3D.Identity, hair));
            else if (face.Hair.Id == "frill") f.Add(new(_alienFrill, Transform3D.Identity, hair));
            if ((int)face.G[FaceLooks.AEars] == 2) f.Add(new(_alienFins, Transform3D.Identity, default));
        }
        else if (face.Kaijin)
        {
            float gills = face.Extra.Id switch { "short" => 0.6f, "fanned" => 1.25f, "swept" => 1.1f, "curled" => 0.85f, "frilly" => 1.15f, _ => 1f };
            var gillScale = face.Extra.Id == "drooping" ? new Vector3(1.1f, 0.6f, 1.1f) : Vector3.One * gills * face.G[FaceLooks.KGillLen];
            f.Add(new(_gills, At(GillRoot, gillScale), MeshKit.Rgb(face.Extra2.Rgb)));
            float eye = face.G[FaceLooks.KEyeSize] * ((int)face.G[FaceLooks.KEyes] switch { 1 => 1.3f, 3 => 1.15f, _ => 1f });
            var eyeScale = (int)face.G[FaceLooks.KEyes] == 2 ? new Vector3(eye, eye * 0.55f, eye) : Vector3.One * eye; // sleepy: half shut
            f.Add(new(_kaijinEyes, At(KaijinEyeAt, eyeScale), MeshKit.Rgb(face.Colours[4])));
            switch (face.Hair.Id) // its jewels: a pearl, or studs, beads or rings, in their metal
            {
                case "pearl": f.Add(new(_kaijinPearl, Transform3D.Identity, new Color("#f4f0e6"))); break;
                case "rings" or "studs" or "beads": f.Add(new(_kaijinStuds, Transform3D.Identity, MeshKit.Rgb(face.Colours[2]))); break;
            }
        }
        l.Features = f.ToArray();
        _looks[c.Id] = l;
        return l;
    }

    /// <summary>One model piece of a figure: the mesh, the material over it (or its own), where it sits, its tint and skin
    /// (a tinted surface takes the tint; a skin surface, <see cref="PartSprites.Skin"/>, the skin when given).</summary>
    public readonly record struct Piece(Mesh Mesh, Material? Over, Transform3D At, Color Tint, Color Skin);

    /// <summary>
    /// A colonist as its models, standing, facing +x with its feet at the origin (a body about 0.9 tall): body, head and
    /// features, cape, limbs and gear as on the map, the arms raised forward by <paramref name="arms"/> radians (the rods
    /// held out: the dowsing game draws its dowser from this, docs/design/world.md, Dowsing). Empty before the view starts.
    /// </summary>
    public List<Piece> Figure(Colonist c, float arms)
    {
        var got = new List<Piece>();
        if (_sim == null) return got;
        Layer.Capture = got;
        try
        {
            var body = Transform3D.Identity;
            int race = RaceOf(c);
            var colour = c.IsFolk ? PorterColour(c) : BodyColour(c);
            var looks = LooksOf(c, race);
            int plump = race == RaceLooks.Dwarves ? PlumpOf(c) : 0, dress = race != RaceLooks.Dwarves ? Dress.Full : c.IsFolk ? Dress.Tunic : c.DressStage;
            float girth = race == RaceLooks.Dwarves ? Girth(plump) : 1;
            (race == RaceLooks.Dwarves ? _dwarfBodies[plump * Dress.Stages + dress] : _bodies[race]).Put(body, colour, 0, looks.Skin);
            _fixed[race].Put(body, default, 0, looks.Skin);
            if (!c.IsFolk && _sim.Nobility.TitleOf(c.Id) is { } title && title.Faction == c.Faction)
            {
                var tier = Colony.Core.Lore.Nobility.Def(title.Tier);
                var hang = body * new Transform3D(Basis.FromScale(new Vector3(1, 1, girth)), new Vector3(0, Shoulder[race].Y - Shoulder[0].Y, 0));
                _cape.Put(hang, Dyed(tier.Robe).Darkened(0.3f));
                _trims[TrimKind(tier.Trim)].Put(hang);
            }
            DrawFeatures(body, looks);
            for (int k = -1; k <= 1; k += 2)
            {
                var at = Shoulder[race];
                var shoulder = body * new Transform3D(Basis.FromEuler(new Vector3(-k * Splay[race] * 0.4f, 0, arms)), new Vector3(at.X, at.Y, at.Z * k * girth));
                if (!c.Injuries.IsLost(k > 0 ? BodyPart.RightArm : BodyPart.LeftArm))
                    (race == RaceLooks.Dwarves && dress < Dress.Tunic ? _dwarfBareArm : _arms[race]).Put(shoulder, race != RaceLooks.Aliens ? colour : default, 0, looks.Skin);
                var hip = Hip[race];
                var legs = race != RaceLooks.Dwarves ? _legs[race] : _dwarfLegs[dress < Dress.Trousers ? 0 : dress < Dress.Belted ? 1 : 2];
                if (!c.Injuries.IsLost(k > 0 ? BodyPart.RightLeg : BodyPart.LeftLeg)) legs.Put(body * new Transform3D(Basis.Identity, new Vector3(hip.X, hip.Y, hip.Z * k * girth)), default, 0, looks.Skin);
            }
            if (c.Armour is { } armour) Gear(armour).Put(body * Offset(0, 0.42f, 0), ItemView.ItemColor(armour));
        }
        finally { Layer.Capture = null; }
        return got;
    }

    /// <summary>Where a figure's hands are (<see cref="Figure"/>'s frame) for the arms' raise: the right (+z) and the left.</summary>
    public Vector3 Hand(Colonist c, float arms, int side)
    {
        int race = _sim == null ? 0 : RaceOf(c);
        float girth = race == RaceLooks.Dwarves ? Girth(PlumpOf(c)) : 1;
        var at = Shoulder[race];
        var shoulder = new Transform3D(Basis.FromEuler(new Vector3(-side * Splay[race] * 0.4f, 0, arms)), new Vector3(at.X, at.Y, at.Z * side * girth));
        return shoulder * new Vector3(0, -ArmLength[race], 0);
    }

    /// <summary>A person's features (hair, beard, eyes, gills...: <see cref="Looks"/>), each in its colour.</summary>
    private static void DrawFeatures(in Transform3D body, in Looks looks)
    {
        foreach (var f in looks.Features) f.Layer.Put(body * f.At, f.Colour, 0, looks.Skin);
    }

    private Layer? _rings;
    private readonly List<Label3D> _tags = new();
    private readonly List<DwarfRender.AsciiMarker> _glyphs = new();

    /// <summary>The view of the current world (the selection ring and the follow camera ask it where people stand).</summary>
    public static ColonistView? Current { get; private set; }

    public override void _ExitTree()
    {
        if (Current == this) Current = null;
    }

    public void Initialize(ColonySim sim, WorldView world)
    {
        Current = this;
        _sim = sim;
        _world = world;
        _barMat = new ShaderMaterial { Shader = BarShader };
        var box = _box = new Aabb(new Vector3(-8, -8, -8), new Vector3(sim.World.Width + 16, sim.World.Height + 16, sim.World.Depth + 16));
        StandardMaterial3D Tinted(float metal = 0f, float rough = 0.6f) => new()
        {
            AlbedoColor = Colors.White, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Metallic = metal, Roughness = rough,
        };
        // People by race: a tinted body in each person's colour, a beard in their hair colour (dwarves), and fixed parts.
        var tint = Tinted();
        // Dwarves by build and stage of dress (DwarfBody: the skin by custom data, the clothes in the person's colour),
        // their limbs bare or clothed, and nobles' capes (all peoples) with their tier's red trim.
        Layer Part(string key, System.Func<Mesh> build, bool colors, bool custom)
        {
            var layer = new Layer(this, key, build(), null!, colors, custom, true, box).SpriteFrom(() => PartSprites.Get(key, build, null, this));
            _dressLayers.Add(layer);
            return layer;
        }
        for (int b = 0; b < Plumps; b++)
        for (int s = 0; s < Dress.Stages; s++)
        {
            int plump = b, stage = s;
            _dwarfBodies[b * Dress.Stages + s] = Part($"dwarf_body_{b}_{s}", () => DwarfBody(tint, plump, stage), true, true);
        }
        _dwarfBareArm = Part("dwarf_arm_bare", DwarfBareArm, false, true);
        _dwarfLegs[0] = Part("dwarf_leg_bare", () => DwarfLeg(0), false, true);
        _dwarfLegs[1] = Part("dwarf_leg_trousers", () => DwarfLeg(1), false, true);
        _dwarfLegs[2] = Part("dwarf_leg_boot", () => DwarfLeg(2), false, true);
        _cape = Part("noble_cape", () => NobleCape(tint), true, false);
        for (int k = 0; k < _trims.Length; k++) { int kind = k; _trims[k] = Part($"noble_trim_{k}", () => NobleTrim(kind), false, false); }
        // (the dwarves' slots in the race arrays: the head drawn on its own, a fully dressed body, booted legs)
        _bodies[0] = _dwarfBodies[Dress.Full];
        _dressLayers.Remove(_bodies[0]);
        // Beards and hair by style, and gills, tinted the hair's (gills') colour, each as a sprite once baked.
        var hair = Tinted(rough: 0.95f);
        Layer FeatureLayer(string key, System.Func<Material, Mesh> build) // tinted all over: in the feature's colour
        {
            var layer = new Layer(this, key, build(hair), hair, true, false, true, box).SpriteFrom(() => PartSprites.Get(key, () => build(hair), hair, this));
            _hair.Add(layer);
            return layer;
        }
        Layer Mixed(string key, System.Func<Mesh> build, bool tinted) // its own materials: skin (the person's), and tinted parts
        {
            var layer = new Layer(this, key, build(), null!, tinted, true, true, box).SpriteFrom(() => PartSprites.Get(key, build, null, this));
            _hair.Add(layer);
            return layer;
        }
        _beards = FeatureLayer("beard_full", BeardFull);
        _beardForked = FeatureLayer("beard_forked", BeardForked);
        _beardBraids = FeatureLayer("beard_braids", m => BeardBraids(m, true));
        _beardBraid = FeatureLayer("beard_braid", m => BeardBraids(m, false));
        _beardBushy = FeatureLayer("beard_bushy", BeardBushy);
        _tash = FeatureLayer("tash_droop", m => Moustache(m, false));
        _tashWide = FeatureLayer("tash_wide", m => Moustache(m, true));
        foreach (var style in new[] { "crop", "long", "mohawk", "topknot", "side", "buns", "crown", "mane" })
            _dwarfHair[style] = FeatureLayer($"hair_{style}", m => DwarfHair(m, style));
        _fur = Mixed("dwarf_fur", FurCollar, false);
        _gills = FeatureLayer("kaijin_gills", KaijinGills);
        var glossy = Tinted(rough: 0.1f);
        Layer Glossy(string key, System.Func<Material, Mesh> build)
        {
            var layer = new Layer(this, key, build(glossy), null!, true, false, true, box).SpriteFrom(() => PartSprites.Get(key, () => build(glossy), null, this));
            _hair.Add(layer);
            return layer;
        }
        _alienEyes = Glossy("alien_eyes", m => AlienEyes(m, false));
        _alienEyes3 = Glossy("alien_eyes3", m => AlienEyes(m, true));
        _kaijinEyes = Glossy("kaijin_eyes", KaijinEyes);
        var glow = GlowTint();
        _alienAntennae = Mixed("alien_antennae", () => AlienAntennae(AlienSkin, glow, true), true);
        _alienAntenna = Mixed("alien_antenna", () => AlienAntennae(AlienSkin, glow, false), true);
        _alienCrest = Mixed("alien_crest", () => AlienCrown(AlienSkin, false), false);
        _alienBumps = Mixed("alien_bumps", () => AlienCrown(AlienSkin, true), false);
        _alienFins = Mixed("alien_fins", () => AlienFins(AlienSkin), false);
        _alienGem = Glossy("alien_gem", _ => AlienGem(glow));
        _alienFilaments = FeatureLayer("alien_filaments", m => AlienHair(m, false));
        _alienFrill = FeatureLayer("alien_frill", m => AlienHair(m, true));
        _kaijinPearl = Glossy("kaijin_pearl", m => KaijinJewels(m, false));
        _kaijinStuds = Glossy("kaijin_studs", m => KaijinJewels(m, true));
        _fixed[0] = new Layer(this, "DwarfHeads", DwarfHead(), null!, false, true, true, box); // (custom data: the skin colour)
        var hull = Tinted(0.25f, 0.4f);
        _bodies[1] = new Layer(this, "AlienSuits", AlienSuit(hull), hull, true, true, true, box);
        _fixed[1] = new Layer(this, "AlienBodies", AlienBody(), null!, false, false, true, box);
        // Limbs (two a person, swung as they walk and work): sleeves in the person's colour with hands, boots; under-suit arms and legs.
        _arms[0] = new Layer(this, "DwarfArms", DwarfArm(tint), null!, true, true, true, box);
        _legs[0] = _dwarfLegs[2];
        _dressLayers.Remove(_legs[0]);
        _arms[1] = new Layer(this, "AlienArms", AlienArm(), null!, false, true, true, box);
        _legs[1] = new Layer(this, "AlienLegs", AlienLeg(), null!, false, true, true, box);
        _bodies[2] = new Layer(this, "KaijinRobes", KaijinRobe(tint), tint, true, true, true, box);
        _fixed[2] = new Layer(this, "KaijinHeads", KaijinBody(), null!, false, false, true, box);
        _arms[2] = new Layer(this, "KaijinArms", KaijinArm(tint), null!, true, true, true, box);
        _legs[2] = new Layer(this, "KaijinLegs", KaijinLeg(), null!, false, true, true, box);
        var crate = Tinted(rough: 1f);
        _loads = new Layer(this, "Loads", MeshKit.Box(0.34f, 0.22f, 0.3f), crate, true, false, true, box);
        // Each part as a sprite seen from every side (PartSprites), baked the first time it is drawn: the body with its
        // fixed parts in one, then the beard, limbs and load; gear by item (Gear).
        _fixed[0].SpriteFrom(() => PartSprites.Get("dwarf_head", DwarfHead, null, this));
        _bodies[1].SpriteFrom(() => PartSprites.Get("alien_body", [(AlienSuit(hull), hull), (AlienBody(), null)], this), _fixed[1]);
        _arms[0].SpriteFrom(() => PartSprites.Get("dwarf_arm", () => DwarfArm(tint), null, this));
        _arms[1].SpriteFrom(() => PartSprites.Get("alien_arm", AlienArm, null, this));
        _legs[1].SpriteFrom(() => PartSprites.Get("alien_leg", AlienLeg, null, this));
        _bodies[2].SpriteFrom(() => PartSprites.Get("kaijin_body", [(KaijinRobe(tint), tint), (KaijinBody(), null)], this), _fixed[2]);
        _arms[2].SpriteFrom(() => PartSprites.Get("kaijin_arm", () => KaijinArm(tint), null, this));
        _legs[2].SpriteFrom(() => PartSprites.Get("kaijin_leg", KaijinLeg, null, this));
        _loads.SpriteFrom(() => PartSprites.Get("load", () => MeshKit.Box(0.34f, 0.22f, 0.3f), crate, this));
        if (Colonies(sim) > 1)
            _rings = new Layer(this, "Rings", new TorusMesh { InnerRadius = 0.26f, OuterRadius = 0.36f, Rings = 16, RingSegments = 6 },
                new StandardMaterial3D { AlbedoColor = Colors.White, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
                true, false, false, box);
        _bars = new Layer(this, "Bars", new QuadMesh { Size = new Vector2(0.6f, 0.07f) }, _barMat, false, true, false, box);
        _markers = new Layer(this, "Markers", MeshKit.Cone(0.0f, 0.11f, 0.18f, 4),
            new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.2f, 0.15f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded }, false, false, false, box);
        _scaffolds = new Layer(this, "Scaffolds", ScaffoldMesh, null!, false, false, true, box);
        foreach (var c in sim.Colonists) if (c.IsMachine) AddView(c);
    }

    /// <summary>A name tag for the pool (given to a person each frame, or hidden).</summary>
    private Label3D NewTag(string text, Color colour)
    {
        var tag = new Label3D
        {
            Text = text,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FontSize = 48,
            PixelSize = 0.009f,
            OutlineSize = 10,
            NoDepthTest = true,
            Modulate = colour,
        };
        tag.SetMeta("person", true); // ScreenTags sizes it by its FontSize (folk smaller)
        return tag;
    }

    /// <summary>Whose eyes the view sees with (set by Main): a colonist of a faction at war with it is tagged in red.</summary>
    public System.Func<int> Viewer { get; set; } = () => 0;

    private static readonly Color FoeTag = new(1f, 0.38f, 0.32f), CaptiveTag = new(0.72f, 0.7f, 0.62f);

    /// <summary>Champions' tags are gold and folk's a plain grey (and smaller, see <see cref="TagSize"/>), so the two tiers
    /// read apart at a glance; another player's people take their colony's colour (folk a shade darker), foes red.</summary>
    private static readonly Color ChampionTag = new(1f, 0.85f, 0.45f), FolkTag = new(0.74f, 0.74f, 0.7f);

    private Color TagColour(Colonist c) =>
        c.IsCaptive ? CaptiveTag :
        _sim.Civs.Wars.Any && _sim.Civs.Wars.AtWar(_sim, Viewer(), c.Faction) ? FoeTag :
        Colonies(_sim) > 1 && c.Faction != Viewer() ? (c.IsFolk ? FactionColor(c.Faction).Darkened(0.1f) : FactionColor(c.Faction).Lightened(0.35f)) :
        c.IsFolk ? FolkTag : ChampionTag;

    private static int TagSize(Colonist c) => c.IsFolk ? 38 : 48;

    /// <summary>Player colonies in the world (the computer-run civilizations are factions too, but get no rings: with them
    /// counted every person wore a ring, which read as a stuck selection).</summary>
    private static int Colonies(ColonySim sim)
    {
        int n = 0;
        foreach (var f in sim.Factions) if (!f.IsCiv) n++;
        return n;
    }

    /// <summary>What a champion wears: their calling's colour (docs/design/people.md, Callings); a noble their tier's purple, deeper
    /// each tier; a councillor a pale purple.</summary>
    public static Color BodyColour(ColonySim sim, Colonist c)
    {
        uint rgb = sim.Nobility.TitleOf(c.Id) is { } t && t.Faction == c.Faction ? Colony.Core.Lore.Nobility.Def(t.Tier).Robe
            : sim.Council.SeatOf(c.Faction, c.Id) is not null ? CouncillorRobe : Colony.Core.Agents.Callings.Def(c.Calling).Colour;
        return Dyed(rgb);
    }

    /// <summary>A cloth colour as worn: richer than its swatch (the robe's shading and the styled look wash a pale tint out to grey).</summary>
    private static Color Dyed(uint rgb)
    {
        var c = MeshKit.Rgb(rgb);
        if (c.S < 0.08f) return c; // undyed and white stay as they are
        return Color.FromHsv(c.H, System.Math.Min(1f, c.S * 1.4f + 0.12f), c.V);
    }

    /// <summary>A councillor's robe: a paler purple than the lowest noble's.</summary>
    public const uint CouncillorRobe = 0xa98bd0;
    private Color BodyColour(Colonist c) => BodyColour(_sim, c);

    /// <summary>A porter (folk out hauling) wears its hall's tier colour, as the folk in the halls do.</summary>
    private Color PorterColour(Colonist c) => PorterColour(_sim, c);

    private static Color PorterColour(ColonySim sim, Colonist c)
    {
        foreach (var d in sim.Factions[c.Faction].Folk.Districts)
            if (d.Room.Id == (c.IsLevy ? c.LevyOf : c.IsOperator ? c.OperatorHall : c.PorterOf)) return MeshKit.Rgb(d.TierInfo.Color);
        return MeshKit.Rgb(Colony.Core.Industry.Catalog.FolkTiers[0].Color);
    }

    /// <summary>What a colonist wears (its tunic, robe or suit), as drawn and in its portrait: its own colour, a porter its hall's
    /// tier's; a dwarf with no tunic left (<see cref="Dress"/>) is painted bare-shouldered, in its skin.</summary>
    public static Color Clothes(ColonySim sim, Colonist c) => c.IsFolk ? PorterColour(sim, c)
        : c.DressStage < Dress.Tunic && RaceLooks.OfFaction(sim, c.Faction) == RaceLooks.Dwarves ? MeshKit.Rgb(Faces.Of(sim, c).Skin.Rgb) : BodyColour(sim, c);

    /// <summary>A machine's rig: its body, load, driver's seat and tag (people are drawn by the layers).</summary>
    private void AddView(Colonist c)
    {
        var v = new View { Colonist = c, Race = RaceOf(c) };
        v.Root = new Node3D { Name = $"Colonist_{c.Id}_{c.Name}" };
        v.Body = new Node3D { Name = "Body" };
        v.Root.AddChild(v.Body);
        AddMachineBody(v);
        v.Load = c.Machine == MachineKind.PowerWagon
            ? Part(v.Body, MeshKit.Box(0.46f, 0.2f, 0.4f), new Vector3(0.17f, 0.44f, 0)) // heaped in the wagon's bed
            : Part(v.Body, MeshKit.Box(0.34f, 0.22f, 0.3f), new Vector3(0, BodyHeight + 0.08f, 0));
        if (Colonies(_sim) > 1)
            v.Root.AddChild(new MeshInstance3D
            {
                Mesh = new TorusMesh { InnerRadius = 0.26f, OuterRadius = 0.36f, Rings = 16, RingSegments = 6 },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = FactionColor(c.Faction), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
                Position = new Vector3(0, 0.04f, 0),
                Scale = new Vector3(1, 0.3f, 1),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        v.Tag = NewTag(c.Name, TagColour(c));
        v.Tag.Position = new Vector3(0, BodyHeight + 0.3f, 0);
        v.Root.AddChild(v.Tag);
        if (Main.StyledRender)
            v.Root.AddChild(new DwarfRender.AsciiMarker { GlyphGroup = DwarfRender.GlyphAtlas.Dwarf, GlyphColour = BodyColour(c), Position = new Vector3(0, 0.5f, 0) });
        AddChild(v.Root);
        _views.Add(v);
    }

    // ---- Heavy machinery: dwarven steam engines on tracks and wheels (facing +x, turned by Heading) ----------------

    // Per race (0 dwarves: brass, copper and firelight; 1 aliens: hull white, graphite and signal cyan).
    private static readonly Mesh?[] _tracksMesh = new Mesh?[Rigs], _houseMesh = new Mesh?[Rigs], _wagonMesh = new Mesh?[Rigs],
        _boomMesh = new Mesh?[Rigs], _stickMesh = new Mesh?[Rigs], _bucketMesh = new Mesh?[Rigs];
    /// <summary>Building the aliens' version: <see cref="Mat"/> and <see cref="Glow"/> recolour as they go.</summary>
    private static bool s_alien;

    private static Mesh ForRace(int race, System.Func<Mesh> build)
    {
        s_alien = race == RaceLooks.Aliens;
        try { return build(); }
        finally { s_alien = false; }
    }

    /// <summary>
    /// The aliens' palette from the dwarves': warm metals and wood turn to hull white and cool greys (dark stays dark), so
    /// the same rigs read as machined composites; glows turn from firelight to signal cyan.
    /// </summary>
    public static Color AlienTone(Color c)
    {
        float lum = 0.3f * c.R + 0.59f * c.G + 0.11f * c.B;
        float v = lum < 0.25f ? lum * 0.9f : Mathf.Lerp(0.55f, 0.92f, (lum - 0.25f) / 0.75f);
        return new Color(v * 0.94f, v * 0.97f, Mathf.Min(1, v * 1.04f + 0.02f), c.A);
    }

    public static Color AlienGlow(Color c) => Color.FromHsv(0.53f, 0.7f, Mathf.Max(c.V, 0.9f));

    private static StandardMaterial3D Mat(string hex, float metal = 0f, float rough = 0.6f) =>
        new() { AlbedoColor = s_alien ? AlienTone(Color.FromHtml(hex)) : Color.FromHtml(hex), Metallic = metal, Roughness = s_alien ? rough * 0.7f : rough };

    private static StandardMaterial3D Glow(string hex) =>
        new() { AlbedoColor = Hue(hex), EmissionEnabled = true, Emission = Hue(hex), EmissionEnergyMultiplier = 2.5f };

    private static Color Hue(string hex) => s_alien ? AlienGlow(Color.FromHtml(hex)) : Color.FromHtml(hex);

    /// <summary>The excavator's arm at rest (radians about the side axis): the boom raised, the stick hanging forward,
    /// the bucket curled in.</summary>
    private const float BoomRest = 0.75f, StickRest = -1.95f, BucketRest = -0.5f;

    private void AddMachineBody(View v)
    {
        bool excavator = v.Colonist.Machine == MachineKind.Excavator;
        v.Body.Scale = Vector3.One * 1.3f; // heavy machinery: bigger than a person, still within its cell
        // The excavator's house turns on its slew ring apart from the tracks: the cab, boom and driver ride on it.
        Node3D top = v.Body;
        if (excavator)
        {
            v.Body.AddChild(new MeshInstance3D { Mesh = _tracksMesh[v.Race] ??= ForRace(v.Race, BuildTracks) });
            v.House = new Node3D { Name = "House" };
            v.House.AddChild(new MeshInstance3D { Mesh = _houseMesh[v.Race] ??= ForRace(v.Race, BuildHouse) });
            v.Body.AddChild(v.House);
            top = v.House;
        }
        else v.Body.AddChild(new MeshInstance3D { Mesh = _wagonMesh[v.Race] ??= ForRace(v.Race, BuildWagon) });
        // Its driver: head and shoulders out of the cab's roof hatch, or standing on the wagon's footplate behind the boiler.
        v.Seat = new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.065f, Height = 0.26f },
            Position = excavator ? new Vector3(0.14f, 0.66f, -0.13f) : new Vector3(-0.34f, 0.47f, 0),
            Visible = false,
        };
        top.AddChild(v.Seat);
        if (!excavator) return;
        // Boom -> stick -> bucket, each a pivot turned about the side (z) axis, mounted beside the cab.
        v.Boom = new Node3D { Position = new Vector3(0.14f, 0.42f, 0.08f), Rotation = new Vector3(0, 0, BoomRest) };
        v.Boom.AddChild(new MeshInstance3D { Mesh = _boomMesh[v.Race] ??= ForRace(v.Race, BuildBoom) });
        v.Stick = new Node3D { Position = new Vector3(BoomLength, 0, 0), Rotation = new Vector3(0, 0, StickRest) };
        v.Stick.AddChild(new MeshInstance3D { Mesh = _stickMesh[v.Race] ??= ForRace(v.Race, BuildStick) });
        v.Bucket = new Node3D { Position = new Vector3(StickLength, 0, 0), Rotation = new Vector3(0, 0, BucketRest) };
        v.Bucket.AddChild(new MeshInstance3D { Mesh = _bucketMesh[v.Race] ??= ForRace(v.Race, BuildBucket) });
        v.Stick.AddChild(v.Bucket);
        v.Boom.AddChild(v.Stick);
        top.AddChild(v.Boom);
    }

    private const float BoomLength = 0.5f, StickLength = 0.36f;

    /// <summary>The dig cycle: the boom dips, the stick drags the bucket in through the face and the bucket curls up with
    /// its load, then all rise again. Idle, the arm settles back to rest.</summary>
    private void Scoop(View v, bool digging, float delta)
    {
        float boom = BoomRest, stick = StickRest, bucket = BucketRest;
        if (digging)
        {
            float phase = _time * 2.6f + v.Colonist.Id;
            boom -= 0.28f * (0.5f + 0.5f * Mathf.Sin(phase));
            stick += 0.45f * Mathf.Sin(phase + 1.2f);
            bucket += 0.8f * (0.5f + 0.5f * Mathf.Sin(phase + 2.3f));
        }
        float k = digging ? 1f : Mathf.Min(1f, delta * 4f);
        v.Boom!.Rotation = new Vector3(0, 0, Mathf.Lerp(v.Boom.Rotation.Z, boom, k));
        v.Stick!.Rotation = new Vector3(0, 0, Mathf.Lerp(v.Stick.Rotation.Z, stick, k));
        v.Bucket!.Rotation = new Vector3(0, 0, Mathf.Lerp(v.Bucket.Rotation.Z, bucket, k));
    }

    /// <summary>The steam excavator's undercarriage: iron tracks on brass road wheels under the slew ring.</summary>
    private static Mesh BuildTracks()
    {
        var iron = Mat("#3a3634", 0.4f, 0.7f);
        var brass = Mat("#d0a040", 0.85f, 0.3f);
        var p = new MeshKit.Parts();
        foreach (float z in new[] { -0.27f, 0.27f })
        {
            p.Add(MeshKit.Box(0.86f, 0.2f, 0.17f), 0, 0.1f, z, iron); // tracks
            foreach (float x in new[] { -0.3f, 0f, 0.3f }) p.Add(MeshKit.Cyl(0.08f, 0.19f, 10), MeshKit.AlongZ(x, 0.1f, z), brass); // road wheels
        }
        p.Add(MeshKit.Cyl(0.24f, 0.06f, 16), 0, 0.23f, 0, brass); // slew ring
        return MeshKit.Compose(p);
    }

    /// <summary>The house that slews on the ring: a riveted deck with the driver's cab up front, a copper boiler and
    /// smokestack behind it, a glowing firebox and an iron counterweight at the back.</summary>
    private static Mesh BuildHouse()
    {
        var iron = Mat("#3a3634", 0.4f, 0.7f);
        var chassis = Mat("#5e554e", 0.5f, 0.55f);
        var copper = Mat("#b8733a", 0.8f, 0.35f);
        var brass = Mat("#d0a040", 0.85f, 0.3f);
        var soot = Mat("#262222", 0.3f, 0.8f);
        var glass = Mat("#ffd890", 0.2f, 0.2f);
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Box(0.66f, 0.1f, 0.5f), -0.04f, 0.31f, 0, chassis); // deck
        p.Add(MeshKit.Box(0.26f, 0.28f, 0.22f), 0.14f, 0.5f, -0.13f, chassis); // cab
        p.Add(MeshKit.Box(0.27f, 0.03f, 0.23f), 0.14f, 0.655f, -0.13f, iron); // cab roof
        p.Add(MeshKit.Box(0.012f, 0.1f, 0.16f), 0.275f, 0.54f, -0.13f, glass); // windows, lit from inside
        p.Add(MeshKit.Box(0.14f, 0.1f, 0.012f), 0.15f, 0.54f, -0.245f, glass);
        p.Add(MeshKit.Cyl(0.13f, 0.3f, 14), -0.17f, 0.51f, 0.08f, copper); // boiler
        foreach (float y in new[] { 0.42f, 0.6f }) p.Add(MeshKit.Cyl(0.142f, 0.03f, 14), -0.17f, y, 0.08f, brass);
        p.Add(MeshKit.Ball(0.13f, 0.1f, 14), -0.17f, 0.66f, 0.08f, copper); // dome
        p.Add(MeshKit.Cyl(0.04f, 0.3f, 8), -0.26f, 0.8f, -0.1f, soot); // smokestack
        p.Add(MeshKit.Cone(0.04f, 0.075f, 0.07f, 8), -0.26f, 0.98f, -0.1f, soot);
        p.Add(MeshKit.Box(0.16f, 0.16f, 0.46f), -0.32f, 0.44f, 0, iron); // counterweight
        p.Add(MeshKit.Box(0.012f, 0.06f, 0.14f), -0.405f, 0.42f, 0, Glow("#ff7a2a")); // firebox
        p.Add(MeshKit.Box(0.1f, 0.12f, 0.14f), 0.16f, 0.41f, 0.08f, iron); // boom foot
        return MeshKit.Compose(p);
    }

    /// <summary>The boom (from its foot pivot along +x): twin iron beams with a brass steam ram underneath.</summary>
    private static Mesh BuildBoom()
    {
        var iron = Mat("#4a4440", 0.5f, 0.55f);
        var brass = Mat("#d0a040", 0.85f, 0.3f);
        var steel = Mat("#a8b0b8", 0.9f, 0.25f);
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Box(BoomLength, 0.08f, 0.1f), BoomLength / 2, 0, 0, iron);
        p.Add(MeshKit.Cyl(0.035f, 0.22f, 8), MeshKit.At(0.16f, -0.07f, 0, 0, 0, -Mathf.Pi / 2 + 0.2f), brass); // ram
        p.Add(MeshKit.Cyl(0.018f, 0.18f, 6), MeshKit.At(0.33f, -0.04f, 0, 0, 0, -Mathf.Pi / 2 + 0.2f), steel); // its rod
        p.Add(MeshKit.Cyl(0.05f, 0.12f, 10), MeshKit.AlongZ(BoomLength, 0, 0), brass); // knuckle
        return MeshKit.Compose(p);
    }

    /// <summary>The stick (dipper arm) from the boom's knuckle along +x, with a small ram for the bucket.</summary>
    private static Mesh BuildStick()
    {
        var iron = Mat("#4a4440", 0.5f, 0.55f);
        var brass = Mat("#d0a040", 0.85f, 0.3f);
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Box(StickLength, 0.065f, 0.08f), StickLength / 2, 0, 0, iron);
        p.Add(MeshKit.Cyl(0.026f, 0.2f, 8), MeshKit.At(0.18f, 0.055f, 0, 0, 0, -Mathf.Pi / 2), brass); // bucket ram
        p.Add(MeshKit.Cyl(0.04f, 0.1f, 10), MeshKit.AlongZ(StickLength, 0, 0), brass); // bucket pin
        return MeshKit.Compose(p);
    }

    /// <summary>The bucket hanging from its pin: a steel scoop (back, floor, two cheeks) open to +x with three teeth.</summary>
    private static Mesh BuildBucket()
    {
        var steel = Mat("#8a9098", 0.85f, 0.35f);
        var teeth = Mat("#c8ccd2", 0.9f, 0.2f);
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Box(0.025f, 0.16f, 0.2f), 0, -0.06f, 0, steel); // back
        p.Add(MeshKit.Box(0.17f, 0.025f, 0.2f), 0.075f, -0.14f, 0, steel); // floor
        foreach (float z in new[] { -0.1f, 0.1f })
            p.Add(MeshKit.Box(0.17f, 0.16f, 0.02f), 0.075f, -0.06f, z, steel); // cheeks
        foreach (float z in new[] { -0.065f, 0f, 0.065f })
            p.Add(MeshKit.Cone(0.022f, 0.002f, 0.06f, 6), MeshKit.At(0.185f, -0.14f, z, 0, 0, -Mathf.Pi / 2), teeth);
        return MeshKit.Compose(p);
    }

    /// <summary>The power wagon: a plank bed on four iron-rimmed wheels with a copper boiler up front, its smokestack and firebox.</summary>
    private static Mesh BuildWagon()
    {
        var wood = Mat("#8c613a", 0f, 0.8f);
        var plank = Mat("#a8804e", 0f, 0.8f);
        var iron = Mat("#3a3634", 0.5f, 0.6f);
        var copper = Mat("#b8733a", 0.8f, 0.35f);
        var brass = Mat("#d0a040", 0.85f, 0.3f);
        var soot = Mat("#262222", 0.3f, 0.8f);
        var p = new MeshKit.Parts();
        foreach (float x in new[] { -0.26f, 0.3f })
        foreach (float z in new[] { -0.28f, 0.28f })
        {
            p.Add(MeshKit.Cyl(0.16f, 0.06f, 14), MeshKit.AlongZ(x, 0.16f, z), iron); // wheel
            p.Add(MeshKit.Cyl(0.06f, 0.08f, 8), MeshKit.AlongZ(x, 0.16f, z), brass); // hub
        }
        p.Add(MeshKit.Box(0.84f, 0.08f, 0.5f), 0.04f, 0.3f, 0, wood); // bed
        foreach (float z in new[] { -0.24f, 0.24f }) p.Add(MeshKit.Box(0.56f, 0.14f, 0.04f), 0.17f, 0.41f, z, plank); // sides
        p.Add(MeshKit.Box(0.04f, 0.14f, 0.5f), 0.45f, 0.41f, 0, plank); // tailboard
        p.Add(MeshKit.Cyl(0.15f, 0.34f, 14), MeshKit.AlongX(-0.24f, 0.5f, 0), copper); // boiler, lying along the wagon
        foreach (float x in new[] { -0.36f, -0.12f }) p.Add(MeshKit.Cyl(0.16f, 0.03f, 14), MeshKit.AlongX(x, 0.5f, 0), brass);
        p.Add(MeshKit.Cyl(0.045f, 0.3f, 8), -0.34f, 0.78f, 0, soot); // smokestack
        p.Add(MeshKit.Cone(0.045f, 0.08f, 0.07f, 8), -0.34f, 0.96f, 0, soot);
        p.Add(MeshKit.Box(0.04f, 0.08f, 0.14f), -0.42f, 0.38f, 0, Glow("#ff7a2a")); // firebox
        return MeshKit.Compose(p);
    }

    private static Mesh? _scaffoldMesh;
    /// <summary>A one-level scaffold standing in the colonist's cell: four poles, cross braces and a plank deck on top.</summary>
    private static Mesh ScaffoldMesh => _scaffoldMesh ??= BuildScaffold();

    private static Mesh BuildScaffold()
    {
        var pole = new StandardMaterial3D { AlbedoColor = new Color(0.62f, 0.47f, 0.3f), Roughness = 0.8f };
        var deck = new StandardMaterial3D { AlbedoColor = new Color(0.74f, 0.6f, 0.4f), Roughness = 0.8f };
        var rope = new StandardMaterial3D { AlbedoColor = new Color(0.82f, 0.76f, 0.6f), Roughness = 0.9f };
        var p = new MeshKit.Parts();
        foreach (float x in new[] { -0.38f, 0.38f })
        foreach (float z in new[] { -0.38f, 0.38f })
        {
            p.Add(MeshKit.Cyl(0.03f, 1.0f, 6), x, 0.5f, z, pole);
            p.Add(MeshKit.Cyl(0.04f, 0.05f, 6), x, 0.97f, z, rope); // lashing at the top
        }
        float len = Mathf.Sqrt(0.76f * 0.76f + 0.9f * 0.9f), a = Mathf.Atan2(0.76f, 0.9f);
        foreach (float z in new[] { -0.38f, 0.38f }) p.Add(MeshKit.Box(0.03f, len, 0.03f), MeshKit.At(0, 0.5f, z, 0, 0, a), pole); // X braces on two sides
        foreach (float x in new[] { -0.38f, 0.38f }) p.Add(MeshKit.Box(0.03f, len, 0.03f), MeshKit.At(x, 0.5f, 0, -a, 0, 0), pole);
        for (int i = 0; i < 4; i++) p.Add(MeshKit.Box(0.86f, 0.04f, 0.2f), 0, 1.0f, -0.3f + i * 0.2f, deck);
        return MeshKit.Compose(p);
    }

    private static MeshInstance3D Part(Node3D parent, Mesh mesh, Vector3 at)
    {
        var m = new MeshInstance3D { Mesh = mesh, Position = at, Visible = false };
        parent.AddChild(m);
        return m;
    }

    /// <summary>A colony's colour (rings and name tags when several share the world).</summary>
    public static Color FactionColor(int faction) => faction switch
    {
        0 => new Color(1f, 0.78f, 0.3f),
        1 => new Color(0.35f, 0.65f, 1f),
        2 => new Color(0.5f, 0.95f, 0.45f),
        3 => new Color(1f, 0.4f, 0.55f),
        _ => Color.FromHsv(faction * 0.17f % 1f, 0.7f, 1f),
    };

    public override void _Process(double delta)
    {
        using var _viewTime = FrameTimes.Time(FrameTimes.Colonists);
        if (_sim == null) return;
        float dt = (float)delta;
        _time += dt;
        Clock(dt);

        for (int i = _views.Count - 1; i >= 0; i--)
            if (_views[i].Race != RaceOf(_views[i].Colonist)) { _views[i].Root.QueueFree(); _views.RemoveAt(i); _machinesSeen = -1; } // its colony changed side
        SyncViews();
        foreach (var v in _views) DrawMachine(v, dt);
        DrawPeople(dt);
    }

    // ---- Moving smoothly ----------------------------------------------------------------------------------------
    // The sim moves people a tick at a time (20 a second, a flat step 7 ticks), so drawn straight from it they judder.
    // Each person keeps the step it was on at the last tick and the one before, and is drawn between them by how far the
    // clock has gone to the next tick: a tick behind the sim, and smooth. A step up or down a level with no stair is a hop.

    private struct Sample
    {
        public TilePos From, To;
        public float P; // how far along (0 standing)
    }

    /// <summary>How a person is drawn from frame to frame: its last two steps, where it faces, its stride.</summary>
    private sealed class Pose
    {
        public Sample Prev, Cur;
        public long Tick = long.MinValue, Seen;
        public float Yaw, Look, Stride, Walk, Sinking; // Sinking: seconds a sinker has been in over its head
        public float Swim; // 0 upright .. 1 laid out swimming
        public bool Fish;  // swimming as one with gills: low, a fish's kick, not at the surface
        public bool Faced, Moved;
        public Vector3 Last, At;
        public Vector3 Nudge; // stepped aside from others standing too near (Crowd)
    }

    private readonly Dictionary<int, Pose> _poses = new();
    private long _lastTick = -1, _frame;
    private float _sinceTick, _tickSeconds = 1f / ColonySim.TicksPerSecond;

    /// <summary>How long a tick takes at the speed played (measured), and how long since the last.</summary>
    private void Clock(float dt)
    {
        _frame++;
        _sinceTick += dt;
        if (_sim.Tick == _lastTick) return;
        long passed = _sim.Tick - _lastTick;
        if (_lastTick >= 0 && passed is > 0 and < 50)
            _tickSeconds = Mathf.Lerp(_tickSeconds, Mathf.Clamp(_sinceTick / passed, 0.002f, 0.5f), 0.25f);
        _lastTick = _sim.Tick;
        _sinceTick = 0;
    }

    /// <summary>The share of the way from the last tick to the next (1 once it is due: paused, it stands).</summary>
    private float TickShare => Mathf.Clamp(_sinceTick / _tickSeconds, 0f, 1f);

    private Pose PoseOf(Colonist c)
    {
        if (!_poses.TryGetValue(c.Id, out var p))
        {
            _poses[c.Id] = p = new Pose { Yaw = Colony.Core.Procedural.Noise.Hash(c.Id, 7, 0, 4242) * Mathf.Tau };
        }
        if (p.Tick != _sim.Tick)
        {
            var s = c.NextStep is { } n ? new Sample { From = c.Position, To = n, P = c.StepProgress } : new Sample { From = c.Position, To = c.Position };
            p.Prev = p.Tick != long.MinValue && _sim.Tick - p.Tick is > 0 and <= 4 ? p.Cur : s;
            p.Cur = s;
            p.Tick = _sim.Tick;
        }
        return p;
    }

    /// <summary>Just over a colonist's head as drawn this frame (or the last); false when it isn't drawn (out of view, cut away, veiled).</summary>
    public bool HeadOf(Colonist c, out Vector3 head)
    {
        head = default;
        if (!_poses.TryGetValue(c.Id, out var p) || _frame - p.Seen > 1) return false;
        float s = c.IsChild ? 0.6f : 1f;
        head = p.At + new Vector3(0, c.Lounging ? 0.7f : (BodyHeight + 0.75f) * s, 0);
        return true;
    }

    /// <summary>Where a colonist's feet are this frame (between ticks, hopping a level).</summary>
    public Vector3 FeetOf(Colonist c) => Smooth(PoseOf(c), !c.IsMachine, out _, out _) + PoseOf(c).Nudge;

    /// <summary>The pose's place between its last two samples: along one step, or finishing one and starting the next.</summary>
    private Vector3 Smooth(Pose p, bool hop, out float squash, out bool hopping)
    {
        float f = TickShare;
        var a = p.Prev;
        var b = p.Cur;
        if (a.From == b.From && a.To == b.To) return Curve(b.From, b.To, Mathf.Lerp(a.P, b.P, f), hop, out squash, out hopping);
        if (a.To == b.From)
        {
            float rest = a.From == a.To ? 0 : 1 - a.P, d = f * (rest + b.P);
            return d < rest ? Curve(a.From, a.To, a.P + d, hop, out squash, out hopping) : Curve(b.From, b.To, d - rest, hop, out squash, out hopping);
        }
        var from = Curve(a.From, a.To, a.P, hop, out _, out _); // turned back, or several steps in a frame (fast speeds)
        return from.Lerp(Curve(b.From, b.To, b.P, hop, out squash, out hopping), f);
    }

    /// <summary>
    /// The feet along one step at <paramref name="p"/>: a straight walk (on one level, or up or down a stair shaft), steps
    /// up onto or down off a stair; else a hop: up a level, crouch, spring up past the edge, land and walk on; down, walk
    /// to the edge, hop off and land. <paramref name="squash"/> squashes (under 1) or stretches the body as it goes.
    /// </summary>
    private Vector3 Curve(TilePos from, TilePos to, float p, bool hop, out float squash, out bool hopping)
    {
        squash = 1;
        hopping = false;
        var a = Foot(from);
        if (from == to) return a;
        var b = Foot(to);
        if (from.Z == to.Z || (from.X == to.X && from.Y == to.Y)) return a.Lerp(b, p);
        if (!hop || TileInfo.IsStair(_sim.World.Get(from)) || TileInfo.IsStair(_sim.World.Get(to)))
        {
            var q = a.Lerp(b, p);
            q.Y = Mathf.Lerp(a.Y, b.Y, Mathf.SmoothStep(0, 1, p));
            return q;
        }
        hopping = true;
        float h, y; // the share of the way across, and the height over the lower end (levels)
        if (to.Z > from.Z)
        {
            if (p < 0.2f) { h = 0; y = 0; squash = 1 - 0.2f * Mathf.Sin(p / 0.2f * Mathf.Pi); }
            else if (p < 0.7f)
            {
                float u = (p - 0.2f) / 0.5f;
                h = 0.8f * Mathf.SmoothStep(0, 1, u);
                y = 1 - (1 - u) * (1 - u) + 0.3f * Mathf.Sin(u * Mathf.Pi);
                squash = 1 + 0.1f * Mathf.Sin(u * Mathf.Pi);
            }
            else { float k = (p - 0.7f) / 0.3f; h = 0.8f + 0.2f * k; y = 1; squash = 1 - 0.15f * Mathf.Sin(k * Mathf.Pi); }
        }
        else
        {
            if (p < 0.3f) { h = 0.4f * p / 0.3f; y = 1; }
            else if (p < 0.75f)
            {
                float u = (p - 0.3f) / 0.45f;
                h = 0.4f + 0.5f * (1 - (1 - u) * (1 - u));
                y = 1 + 0.15f * Mathf.Sin(u * Mathf.Pi) - u * u;
                squash = 1 + 0.06f * Mathf.Sin(u * Mathf.Pi);
            }
            else { float k = (p - 0.75f) / 0.25f; h = 0.9f + 0.1f * k; y = 0; squash = 1 - 0.18f * Mathf.Sin(k * Mathf.Pi); }
        }
        return new Vector3(Mathf.Lerp(a.X, b.X, h), Mathf.Min(a.Y, b.Y) + y, Mathf.Lerp(a.Z, b.Z, h));
    }

    /// <summary>The turn that faces a (Godot-space) direction: the models face +x.</summary>
    private static float Heading(Vector3 d) => Mathf.Atan2(-d.Z, d.X);

    private readonly List<(float Dist, int Index)> _near = new();
    private readonly List<Colonist> _shown = new();

    private void DrawPeople(float dt)
    {
        foreach (var l in _bodies) l.Begin();
        foreach (var l in _fixed) l.Begin();
        foreach (var l in _arms) l.Begin();
        foreach (var l in _legs) l.Begin();
        foreach (var l in _hair) l.Begin();
        foreach (var l in _dressLayers) l.Begin();
        _loads.Begin();
        foreach (var l in _gearLayers) l.Begin();
        _rings?.Begin(); _bars.Begin(); _markers.Begin(); _scaffolds.Begin();
        var camera = GetViewport().GetCamera3D();
        var eye = camera?.GlobalPosition ?? Vector3.Zero;
        var face = camera?.GlobalBasis ?? Basis.Identity; // health bars face the camera
        int top = _world.ViewLevel + 1;
        float share = TickShare, turn = 1 - Mathf.Exp(-dt * 14f);
        _near.Clear();
        _shown.Clear();
        foreach (var c in _sim.Colonists)
        {
            if (c.IsMachine || c.Vehicle != null) continue; // in a machine: drawn there, its name on the machine's tag
            // Colonists stand in the cell above the solid they walk on, so show those on the cut surface too.
            if (c.Position.Z > top || Veil.Hides(_sim.World, c.Position)) continue; // (or up on an unvisited sky island)
            var pose = PoseOf(c);
            pose.Seen = _frame;
            var pos = Smooth(pose, true, out float squash, out bool hopping);
            // A mending rite's patient: carried on its bearer's shoulders, or laid out in the circle.
            Pose? bearer = null;
            bool carried = c.CarriedBy >= 0 && _poses.TryGetValue(c.CarriedBy, out bearer);
            if (carried) { pos = bearer!.At + new Vector3(0, 0.62f, 0); hopping = false; }
            bool laidOut = carried || !c.Downed && _sim.Rites.All.Count > 0 && c.InRiteCircle(_sim);
            // Personal space: nobody stands or walks through another (except squeezing past in a corridor).
            if (!laidOut && !c.Downed && !(c.Task == ColonistTask.Sleep && c.State == ColonistState.Working))
            {
                float radius = c.IsChild || c.IsPorter || c.IsOperator ? 0.14f : 0.21f;
                Crowd.Add(c.Id, pos, radius);
                var aside = Crowd.Keep(_sim.World, c.Position.Z, pos, Crowd.Push(c.Id, pos, radius));
                pose.Nudge = pose.Nudge.Lerp(aside, 1 - Mathf.Exp(-dt * 5f));
                pos += Crowd.Keep(_sim.World, c.Position.Z, pos, pose.Nudge);
            }
            else pose.Nudge = Vector3.Zero;
            // In deep water: a swimmer rides the surface, its head and shoulders out, bobbing; a sinker bobs up a moment,
            // then goes down to walk the bottom.
            // One with gills keeps low instead: in its halls (under a roof) it walks the floor; out in open water, on its
            // way somewhere, it swims a little over the bottom with a fish's kick.
            float swimTo = 0;
            pose.Fish = false;
            if (c.InWater is WaterState.Swimming or WaterState.Sunk && !c.Downed && _sim.Water.SurfaceAt(c.Position.X, c.Position.Y, c.Position.Z) is { } surface)
            {
                if (c.InWater == WaterState.Swimming && c.BodyOf(_sim).Gills)
                {
                    pose.Fish = true;
                    pose.Sinking = 0;
                    if (!Roofed(c.Position) && pose.Walk > 0.3f) swimTo = 1;
                    pos.Y += pose.Swim * (0.35f + 0.05f * Mathf.Sin(_time * 1.7f + c.Id));
                }
                else
                {
                    pose.Sinking = c.InWater == WaterState.Sunk ? pose.Sinking + dt : 0;
                    if (c.InWater == WaterState.Swimming && pose.Walk > 0.3f) swimTo = 1; // treading water when still
                    float afloat = surface - Mathf.Lerp(0.6f, 0.22f, pose.Swim) + 0.035f * Mathf.Sin(_time * 2.6f + c.Id);
                    float down = Mathf.Clamp((pose.Sinking - 0.7f) / 0.9f, 0, 1); // a moment at the top, then under
                    pos.Y = Mathf.Lerp(Mathf.Max(pos.Y, afloat), pos.Y, down);
                }
            }
            else pose.Sinking = 0;
            pose.Swim = Mathf.MoveToward(pose.Swim, swimTo, dt * 3f);

            // The stride: legs and arms swing with the ground covered.
            float moved = pose.Moved ? new Vector2(pos.X - pose.Last.X, pos.Z - pose.Last.Z).Length() : 0;
            if (moved > 1.5f) moved = 0; // put somewhere else
            pose.Last = pos;
            pose.Moved = true;
            pose.Stride += moved * Mathf.Tau / 0.8f;
            float walking = !hopping && dt > 0 && moved / dt > 0.3f ? 1 : 0;
            pose.Walk = Mathf.MoveToward(pose.Walk, walking, dt * 6f);

            bool asleep = c.Task == ColonistTask.Sleep && c.State == ColonistState.Working && !c.Downed;
            bool eating = c.Task == ColonistTask.Eat && c.State == ColonistState.Working;
            bool atWork = c.State == ColonistState.Working && !asleep && !eating && !c.Downed && c.Task != ColonistTask.Leisure;
            bool lounging = c.Lounging && !c.Downed, sitting = c.Sitting && !c.Downed; // at leisure: on its back watching the sky, or sat down
            bool speaking = _sim.Talk.Saying(c.Id, _sim.Tick) != null;
            float w = _time * 9f + c.Id; // the work rhythm: the tool up, and down on the beat
            float blow = 0.5f - 0.5f * Mathf.Sin(w); // 1 as it strikes

            // Where it faces: the way it steps, else its work; idle, it looks about now and then.
            float? want = null;
            var seg = pose.Cur.From != pose.Cur.To ? pose.Cur : pose.Prev;
            if (seg.From != seg.To && (seg.From.X != seg.To.X || seg.From.Y != seg.To.Y)) want = Heading(Foot(seg.To) - Foot(seg.From));
            else if (atWork && c.JobTarget is { } jt && Flat(SimSpace.TileCenter(jt) - pos) is { } toWork) want = Heading(toWork);
            else if (c.ChatPartner >= 0 && c.State == ColonistState.Working && _poses.TryGetValue(c.ChatPartner, out var other) && Flat(other.At - pos) is { } toThem) want = Heading(toThem); // face to face
            if (want is { } yawTo) pose.Yaw = Mathf.LerpAngle(pose.Yaw, yawTo, turn);
            bool idle = (c.State == ColonistState.Idle || c.Task == ColonistTask.Leisure && c.ChatPartner < 0 && !lounging) && c.NextStep == null && !c.Downed && !c.Drafted;
            pose.Look = Mathf.Lerp(pose.Look, idle ? 0.5f * Mathf.Sin(_time * 0.35f + c.Id * 2.3f) : 0, 1 - Mathf.Exp(-dt * 3f));
            float yaw = pose.Yaw + pose.Look;

            // Leaning into the work.
            if (atWork && c.JobTarget is { } t)
                pos += (SimSpace.TileCenter(t) - pos - new Vector3(0, 0.5f, 0)).Normalized() * 0.1f * blow;
            pose.At = pos;

            float s = c.IsChild ? 0.6f : c.IsPorter || c.IsOperator ? 0.55f : c.IsLevy ? 0.65f : 1f; // porters, operators and levies are folk: smaller than a colonist
            var root = new Transform3D(Basis.FromScale(new Vector3(s, s, s)), pos);
            // Working from a scaffold: it rises under the colonist as it is put up, and the colonist stands on its deck.
            float scaffold = c.ScaffoldHeight;
            if (scaffold > 0.01f) _scaffolds.Put(root * new Transform3D(Basis.FromScale(new Vector3(1, scaffold, 1)), Vector3.Zero));
            var turned = Basis.FromEuler(new Vector3(0, yaw, 0));
            Transform3D body;
            if (c.Downed) // struck down: on its side
                body = new Transform3D(turned * Basis.FromEuler(new Vector3(Mathf.Pi / 2, 0, 0)), turned * new Vector3(0, 0.2f, -0.4f));
            else if (lounging || laidOut) // on its back, watching the sky (or carried, or laid in a rite's circle)
                body = new Transform3D(turned * Basis.FromEuler(new Vector3(0, 0, Mathf.Pi / 2)), turned * new Vector3(0.4f, 0.2f, 0));
            else if (asleep) // on its back, breathing slow
                body = new Transform3D(turned * Basis.FromEuler(new Vector3(0, 0, Mathf.Pi / 2)).Scaled(new Vector3(1, 1 + 0.04f * Mathf.Sin(_time * 1.6f + c.Id), 1)), turned * new Vector3(0.4f, 0.2f, 0));
            else
            {
                // Upright: a bob in each step, a lean forward walking and into the blows, a little breathing standing.
                float bob = 0.035f * pose.Walk * Mathf.Abs(Mathf.Sin(pose.Stride)) - (sitting ? 0.22f : 0);
                float lean = 0.1f * pose.Walk + (atWork ? 0.06f + 0.12f * blow : 0) + (hopping ? 0.12f : 0);
                float roll = RaceOf(c) switch { RaceLooks.Dwarves => 0.07f, RaceLooks.Kaijin => 0.1f, _ => 0f } * pose.Walk * Mathf.Sin(pose.Stride); // dwarves waddle; kaijin sway, out of their water
                float sq = squash * (1 + (idle ? 0.012f * Mathf.Sin(_time * 2.2f + c.Id) : 0));
                var shape = Basis.FromScale(new Vector3(1 / Mathf.Sqrt(sq), sq, 1 / Mathf.Sqrt(sq)));
                // Swimming: laid out along the way it goes (from the feet, so drawn back half a body); a swimmer at the
                // top rolls with its strokes, one with gills undulates.
                float sw = pose.Swim;
                if (sw > 0)
                {
                    float st = _time * (pose.Fish ? 7f : 4.5f) + c.Id;
                    lean = Mathf.Lerp(lean, 1.4f + (pose.Fish ? 0.14f * Mathf.Sin(st) : 0), sw);
                    roll = Mathf.Lerp(roll, pose.Fish ? 0 : 0.3f * Mathf.Sin(st * 0.5f), sw);
                    bob *= 1 - sw;
                }
                body = new Transform3D(turned * Basis.FromEuler(new Vector3(roll, 0, -lean)) * shape,
                    new Vector3(0, bob + 0.15f * sw + (scaffold > 0.01f ? scaffold * 1.02f : 0), 0) + turned * new Vector3(-0.42f * sw, 0, 0));
            }
            body = root * body;
            int race = RaceOf(c);
            var colour = c.IsFolk ? PorterColour(c) : BodyColour(c);
            var looks = LooksOf(c, race);
            // A dwarf by its build and what it has on (folk in their hall's tunic); the other peoples in their robe or suit.
            int plump = race == RaceLooks.Dwarves ? PlumpOf(c) : 0, dress = race != RaceLooks.Dwarves ? Dress.Full : c.IsFolk ? Dress.Tunic : c.DressStage;
            float girth = race == RaceLooks.Dwarves ? Girth(plump) : 1;
            (race == RaceLooks.Dwarves ? _dwarfBodies[plump * Dress.Stages + dress] : _bodies[race]).Put(body, colour, 0, looks.Skin);
            _fixed[race].Put(body, default, 0, looks.Skin);
            // A noble's cape in its tier's purple, deepened, and the tier's red trim.
            if (!c.IsFolk && _sim.Nobility.TitleOf(c.Id) is { } title && title.Faction == c.Faction)
            {
                var tier = Colony.Core.Lore.Nobility.Def(title.Tier);
                var hang = body * new Transform3D(Basis.FromScale(new Vector3(1, 1, girth)), new Vector3(0, Shoulder[race].Y - Shoulder[0].Y, 0));
                _cape.Put(hang, Dyed(tier.Robe).Darkened(0.3f));
                _trims[TrimKind(tier.Trim)].Put(hang);
            }
            DrawFeatures(body, looks);

            // Arms and legs: swung in step (each arm against its leg); carrying, both hold the load out front; at work,
            // the right hand swings the tool; eating, it goes to the mouth; striking, it winds up and brings the weapon down.
            bool carrying = c.CarryingCount > 0 && !c.Downed;
            float swing = Mathf.Sin(pose.Stride) * pose.Walk, still = asleep || lounging || laidOut || c.Downed ? 0 : 1;
            Transform3D right = default;
            for (int k = -1; k <= 1; k += 2)
            {
                float leg = 0.5f * k * swing * still;
                float arm = -0.45f * k * swing;
                if (carrying) arm = 1.15f + 0.05f * swing;
                else if (atWork) arm = k > 0 ? 1.5f + 1.1f * Mathf.Sin(w) : 0.55f + 0.15f * Mathf.Sin(w);
                else if (eating) arm = k > 0 ? 2.05f + 0.3f * Mathf.Sin(_time * 5f + c.Id) : 0.35f;
                else if (c.Drafted && k > 0 && c.Weapon != null) arm = 0.6f + arm * 0.5f;
                else if (speaking && k > 0) arm = 0.8f + 0.35f * Mathf.Sin(_time * 5f + c.Id); // talking with its hands
                if (sitting) leg = 1.35f; // legs out in front
                arm *= still;
                if (pose.Swim > 0 && !c.Downed)
                {
                    // At the top, a crawl (the arms over in turn, a flutter kick); with gills, the arms swept back and
                    // both legs kicking together, as a tail.
                    float st = _time * (pose.Fish ? 7f : 4.5f) + c.Id;
                    float swimArm = pose.Fish ? -0.35f + 0.12f * Mathf.Sin(st) : Mathf.PosMod(st * 0.5f + (k > 0 ? 0 : Mathf.Pi), Mathf.Tau) - Mathf.Pi;
                    float swimLeg = pose.Fish ? 0.45f * Mathf.Sin(st) : 0.35f * k * Mathf.Sin(st * 2f);
                    arm = Mathf.Lerp(arm, swimArm, pose.Swim);
                    leg = Mathf.Lerp(leg, swimLeg, pose.Swim);
                }
                var at = Shoulder[race];
                var shoulder = body * new Transform3D(Basis.FromEuler(new Vector3(-k * Splay[race], 0, arm)), new Vector3(at.X, at.Y, at.Z * k * girth));
                bool armLost = c.Injuries.IsLost(k > 0 ? BodyPart.RightArm : BodyPart.LeftArm), legLost = c.Injuries.IsLost(k > 0 ? BodyPart.RightLeg : BodyPart.LeftLeg); // a lost limb is not drawn
                if (!armLost) (race == RaceLooks.Dwarves && dress < Dress.Tunic ? _dwarfBareArm : _arms[race]).Put(shoulder, race != RaceLooks.Aliens ? colour : default, 0, looks.Skin); // sleeves in its colour (dwarves, kaijin), hands in its skin
                var hip = Hip[race];
                var legs = race != RaceLooks.Dwarves ? _legs[race] : _dwarfLegs[dress < Dress.Trousers ? 0 : dress < Dress.Belted ? 1 : 2];
                if (!legLost) legs.Put(body * new Transform3D(Basis.FromEuler(new Vector3(0, 0, leg)), new Vector3(hip.X, hip.Y, hip.Z * k * girth)), default, 0, looks.Skin);
                if (k > 0) right = shoulder;
                else if (!c.TwoHanded && c.Shield is { } shield) // the shield on the left forearm, facing out
                    Gear(shield).Put(shoulder * new Transform3D(Basis.FromEuler(new Vector3(Mathf.Pi / 2, 0, 0)), new Vector3(0.03f, -ArmLength[race] * 0.62f, -0.06f)), ItemView.ItemColor(shield));
            }
            // Carried load: a box held out in front, coloured by item type.
            if (carrying) _loads.Put(body * Offset(0.3f, race == RaceLooks.Dwarves ? 0.38f : 0.42f, 0), ItemView.ItemColor(c.CarryingType));
            // Gear: a plate over the chest, the weapon in the right hand (pointing forward and up from the fist).
            // Each item its own model (GearLooks), in the frame its kind is built in.
            if (c.Armour is { } armour) Gear(armour).Put(body * Offset(0, 0.42f, 0), ItemView.ItemColor(armour));
            if (c.Weapon is { } weapon) // the fist at the origin, the weapon along +y pointing forward and up
                Gear(weapon).Put(right * new Transform3D(Basis.FromEuler(new Vector3(0, 0, -1.05f)), new Vector3(0, -ArmLength[race], 0)), ItemView.ItemColor(weapon));
            _rings?.Put(root * new Transform3D(Basis.FromScale(new Vector3(1, 0.3f, 1)), new Vector3(0, 0.04f, 0)), FactionColor(c.Faction));
            if (c.Health < Colonist.MaxHealth)
                _bars.Put(new Transform3D(face.Scaled(new Vector3(s, s, s)), root * new Vector3(0, BodyHeight + 0.52f, 0)), default, c.Health / (float)Colonist.MaxHealth);
            if (c.Drafted) _markers.Put(root * Offset(0, BodyHeight + 0.7f + 0.04f * Mathf.Sin(_time * 4f), 0));
            _near.Add((pos.DistanceSquaredTo(eye), _shown.Count));
            _shown.Add(c);
        }
        foreach (var l in _bodies) l.End();
        foreach (var l in _fixed) l.End();
        foreach (var l in _arms) l.End();
        foreach (var l in _legs) l.End();
        foreach (var l in _hair) l.End();
        foreach (var l in _dressLayers) l.End();
        _loads.End();
        foreach (var l in _gearLayers) l.End();
        _rings?.End(); _bars.End(); _markers.End(); _scaffolds.End();
        GivePools();
        // The departed's poses (and those long out of view, which start afresh when seen again).
        if (_frame % 600 == 0 && _poses.Count > _shown.Count + 64)
        {
            var gone = new List<int>();
            foreach (var (id, pose) in _poses)
                if (_frame - pose.Seen > 600) gone.Add(id);
            foreach (int id in gone) _poses.Remove(id);
        }
    }

    private static Transform3D Offset(float x, float y, float z) => new(Basis.Identity, new Vector3(x, y, z));

    /// <summary>A roof over the cell within a few levels (inside a hall, a cave or a tunnel).</summary>
    private bool Roofed(TilePos p)
    {
        var w = _sim.World;
        for (int z = p.Z + 1; z <= p.Z + 4 && z < w.Height; z++)
            if (TileInfo.IsSolid(w.Get(p.X, p.Y, z))) return true;
        return false;
    }

    /// <summary>Name tags (and in the styled look, â˜º markers) for the people nearest the camera.</summary>
    private void GivePools()
    {
        int wantMarkers = Main.StyledRender ? MaxMarkers : 0;
        int want = System.Math.Min(_near.Count, System.Math.Max(MaxTags, wantMarkers));
        if (_near.Count > want) _near.Sort((a, b) => a.Dist.CompareTo(b.Dist));
        for (int i = 0; i < System.Math.Max(_tags.Count, System.Math.Min(want, MaxTags)); i++)
        {
            if (i >= _tags.Count) { var t = NewTag("", Colors.White); AddChild(t); _tags.Add(t); }
            var tag = _tags[i];
            if (i >= System.Math.Min(want, MaxTags)) { tag.Visible = false; continue; }
            var c = _shown[_near[i].Index];
            float s = c.IsChild ? 0.6f : 1f;
            // Under a floor that is drawn (a storey below the one looked at): its tag would show through the boards.
            var over = c.Position.Offset(0, 0, 1);
            if (over.Z <= _world.ViewLevel + 1 && _sim.World.InBounds(over) && _sim.World.FloorAt(over) > 0) { tag.Visible = false; continue; }
            tag.Visible = true;
            if (tag.Text != c.Name) tag.Text = c.Name;
            var colour = TagColour(c);
            if (tag.Modulate != colour) tag.Modulate = colour;
            int size = TagSize(c);
            if (tag.FontSize != size) tag.FontSize = size;
            tag.Position = _poses[c.Id].At + new Vector3(0, (BodyHeight + 0.3f) * s, 0);
        }
        for (int i = 0; i < System.Math.Max(_glyphs.Count, System.Math.Min(want, wantMarkers)); i++)
        {
            if (i >= _glyphs.Count) { var g = new DwarfRender.AsciiMarker { GlyphGroup = DwarfRender.GlyphAtlas.Dwarf }; AddChild(g); _glyphs.Add(g); }
            var glyph = _glyphs[i];
            if (i >= System.Math.Min(want, wantMarkers)) { glyph.Visible = false; continue; }
            var c = _shown[_near[i].Index];
            glyph.Visible = true;
            glyph.GlyphColour = BodyColour(c);
            glyph.Position = _poses[c.Id].At + new Vector3(0, 0.5f, 0);
        }
    }

    private void DrawMachine(View v, float delta)
    {
        var c = v.Colonist;
        var pose = PoseOf(c);
        pose.Seen = _frame;
        var pos = Smooth(pose, false, out _, out _); // machines roll up and down a level, they don't hop
        var op = c.Driver;
        bool working = op is { State: ColonistState.Working } && !c.Downed;
        float turn = Mathf.Min(1f, delta * 8f);
        Vector3? work = working && op!.JobTarget is { } jt ? SimSpace.TileCenter(jt) - pos : null;
        if (v.House != null)
        {
            // The excavator: its tracks drive forward or back along their line, so they turn only to move off it (by at
            // most a quarter turn, whichever end leads); its house slews on the ring to face the dig, and otherwise
            // keeps facing where it was while the tracks move under it.
            if (c.NextStep is { } ns && Flat(Foot(ns) - Foot(c.Position)) is { } move)
            {
                float ahead = Mathf.Atan2(-move.Z, move.X);
                if (Mathf.Abs(Mathf.AngleDifference(v.Heading, ahead)) > Mathf.Pi / 2) ahead += Mathf.Pi; // reverse
                v.Heading = Mathf.LerpAngle(v.Heading, ahead, turn);
            }
            if (work is { } w && Flat(w) is { } at) v.Slew = Mathf.LerpAngle(v.Slew, Mathf.Atan2(-at.Z, at.X), turn);
            v.House.Rotation = new Vector3(0, v.Slew - v.Heading, 0);
        }
        else
        {
            // The wagon turns to face where it is driven (or its work).
            Vector3? toward = c.NextStep is { } ns ? Foot(ns) - Foot(c.Position) : work;
            if (toward is { } d && Flat(d) is { } f) v.Heading = Mathf.LerpAngle(v.Heading, Mathf.Atan2(-f.Z, f.X), turn);
        }
        if (v.Boom != null) Scoop(v, working && op!.Task == ColonistTask.Designation, delta);
        if (op != v.ShownDriver)
        {
            v.ShownDriver = op;
            v.Tag.Text = op is null ? c.Name : $"{c.Name} · {op.Name}";
            v.Seat!.Visible = op != null;
            if (op != null)
                v.Seat.MaterialOverride = new StandardMaterial3D { AlbedoColor = BodyColour(op), Roughness = 0.6f };
        }
        v.Root.Position = pos;
        v.Body.Rotation = new Vector3(0, v.Heading, c.Downed ? Mathf.Pi / 2 : 0);
        v.Body.Position = c.Downed ? new Vector3(-0.35f, 0.22f, 0) : Vector3.Zero;
        // Carried load: its driver's load heaped in its bed.
        v.Load.Visible = op is { CarryingCount: > 0 } && !c.Downed;
        if (v.Load.Visible && (v.Load.MaterialOverride as StandardMaterial3D)?.AlbedoColor != ItemView.ItemColor(op!.CarryingType))
            v.Load.MaterialOverride = new StandardMaterial3D { AlbedoColor = ItemView.ItemColor(op.CarryingType) };
        v.Root.Visible = c.Position.Z <= _world.ViewLevel + 1;
    }

    /// <summary>Machine rigs follow the colony's machines: new ones get one, those gone lose theirs.</summary>
    private int _machinesSeen = -1;

    private void SyncViews()
    {
        var machines = _sim.Machines;
        if (machines.Count == _views.Count && _machinesSeen == machines.Count && (_views.Count == 0 || _views[^1].Colonist == machines[^1])) return;
        _machinesSeen = machines.Count;
        var present = new HashSet<Colonist>(machines);
        for (int i = _views.Count - 1; i >= 0; i--)
            if (!present.Contains(_views[i].Colonist))
            {
                _views[i].Root.QueueFree();
                _views.RemoveAt(i);
            }
        var shown = new HashSet<Colonist>();
        foreach (var v in _views) shown.Add(v.Colonist);
        foreach (var c in machines)
            if (!shown.Contains(c)) AddView(c);
    }

    private static Vector3 Foot(TilePos p) => new(p.X + 0.5f, p.Z, p.Y + 0.5f);

    /// <summary>A direction with any horizontal part (null when straight up or down, or nothing).</summary>
    private static Vector3? Flat(Vector3 d) => new Vector2(d.X, d.Z).LengthSquared() > 0.001f ? d : null;
}
