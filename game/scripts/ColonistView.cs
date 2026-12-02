using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Items;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// Draws each colonist as a capsule, interpolating between simulation steps: its load on its head, its weapon, shield and
/// body armour, a health bar when hurt, a red marker when drafted; struck down, it lies on the ground.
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

    /// <summary>A colonist's race (its colony's): how it is drawn. 0 dwarves, 1 aliens.</summary>
    private int RaceOf(Colonist c) => _sim.Factions[c.Faction].Race == 1 ? 1 : 0;

    // ---- The crowd: one MultiMesh per part ----------------------------------------------------------------------

    /// <summary>One instanced part: its buffer (12 transform floats, then colour and custom data if used) filled each frame.</summary>
    private sealed class Layer
    {
        public readonly MultiMeshInstance3D Node;
        private readonly int _stride;
        private readonly bool _colors, _custom;
        private float[] _buf = [];
        private int _n, _shown = -1;

        public Layer(Node3D parent, string name, Mesh mesh, Material material, bool colors, bool custom, bool shadows, Aabb box)
        {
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

        public void Begin() => _n = 0;

        public void Put(in Transform3D t, Color c = default, float custom = 0)
        {
            int o = _n * _stride;
            if (o + _stride > _buf.Length) System.Array.Resize(ref _buf, System.Math.Max(64 * _stride, _buf.Length * 2));
            var b = _buf;
            var x = t.Basis;
            b[o] = x.X.X; b[o + 1] = x.Y.X; b[o + 2] = x.Z.X; b[o + 3] = t.Origin.X;
            b[o + 4] = x.X.Y; b[o + 5] = x.Y.Y; b[o + 6] = x.Z.Y; b[o + 7] = t.Origin.Y;
            b[o + 8] = x.X.Z; b[o + 9] = x.Y.Z; b[o + 10] = x.Z.Z; b[o + 11] = t.Origin.Z;
            o += 12;
            if (_colors) { b[o] = c.R; b[o + 1] = c.G; b[o + 2] = c.B; b[o + 3] = c.A; o += 4; }
            if (_custom) { b[o] = custom; b[o + 1] = b[o + 2] = b[o + 3] = 0; }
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
            _shown = _n;
        }
    }

    private Layer _loads = null!, _armour = null!, _weapons = null!, _shields = null!, _bars = null!, _markers = null!, _scaffolds = null!, _beards = null!;
    /// <summary>Per race: the tinted body (robe and hat; flight suit) and the fixed parts (head, belt, rune; under-suit, head, eyes, crest).</summary>
    private readonly Layer[] _bodies = new Layer[2], _fixed = new Layer[2];

    // ---- The two peoples (feet at the origin, facing +x, about BodyHeight tall) ------------------------------

    /// <summary>A dwarven mage's robe and pointed hat (both take the person's colour).</summary>
    private static Mesh DwarfRobe(Material tint)
    {
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Cone(0.26f, 0.15f, 0.46f, 14), 0, 0.23f, 0, tint); // robe
        p.Add(MeshKit.Cyl(0.15f, 0.06f, 14), 0, 0.49f, 0, tint);         // shoulders
        p.Add(MeshKit.Cyl(0.22f, 0.03f, 14), 0, 0.71f, 0, tint);         // hat brim
        p.Add(MeshKit.Cone(0.15f, 0.0f, 0.25f, 12), MeshKit.At(-0.02f, 0.84f, 0, 0, 0, 0.18f), tint); // hat, its tip tipped back
        return MeshKit.Compose(p);
    }

    /// <summary>A dwarf's head and nose, leather belt and the rune that glows on its hat.</summary>
    private static Mesh DwarfHead()
    {
        var skin = new StandardMaterial3D { AlbedoColor = new Color("#e2b28c"), Roughness = 0.8f };
        var leather = new StandardMaterial3D { AlbedoColor = new Color("#5a3a22"), Roughness = 0.9f };
        var rune = new StandardMaterial3D { AlbedoColor = new Color("#9fe8ff"), EmissionEnabled = true, Emission = new Color("#7fd8ff"), EmissionEnergyMultiplier = 2.2f };
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Ball(0.13f, 0.26f, 12), 0, 0.6f, 0, skin);
        p.Add(MeshKit.Ball(0.04f, 0.08f, 8), 0.125f, 0.6f, 0, skin);    // nose
        p.Add(MeshKit.Cyl(0.185f, 0.04f, 14), 0, 0.36f, 0, leather);     // belt
        p.Add(MeshKit.Ball(0.03f, 0.06f, 8), 0.155f, 0.76f, 0, rune);    // rune on the hat band
        return MeshKit.Compose(p);
    }

    /// <summary>An alien's flight suit: torso and shoulder pads (in the person's colour).</summary>
    private static Mesh AlienSuit(Material tint)
    {
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Cone(0.12f, 0.17f, 0.27f, 12), 0, 0.455f, 0, tint);       // torso, broad at the shoulders
        p.Add(MeshKit.Ball(0.07f, 0.1f, 10), 0, 0.57f, 0.15f, tint);              // shoulder pads
        p.Add(MeshKit.Ball(0.07f, 0.1f, 10), 0, 0.57f, -0.15f, tint);
        return MeshKit.Compose(p);
    }

    /// <summary>
    /// An alien's limbs in the dark under-suit, its long neck and great lavender head (a domed cranium over a narrow chin),
    /// two big glossy eyes slanting back, and the crest stone that glows on its brow.
    /// </summary>
    private static Mesh AlienBody()
    {
        var under = new StandardMaterial3D { AlbedoColor = new Color("#323a48"), Metallic = 0.3f, Roughness = 0.55f };
        var skin = new StandardMaterial3D { AlbedoColor = new Color("#9b8ce6"), Roughness = 0.55f };
        var eye = new StandardMaterial3D { AlbedoColor = new Color("#0b1018"), Metallic = 0.4f, Roughness = 0.08f };
        var signal = new StandardMaterial3D { AlbedoColor = new Color("#8ff0ff"), EmissionEnabled = true, Emission = new Color("#4fd8ff"), EmissionEnergyMultiplier = 2.6f };
        static Transform3D Shaped(float x, float y, float z, Vector3 scale, float rx = 0, float rz = 0) =>
            new(Basis.FromEuler(new Vector3(rx, 0, rz)).Scaled(scale), new Vector3(x, y, z));
        var p = new MeshKit.Parts();
        foreach (float z in new[] { -0.065f, 0.065f })
        {
            p.Add(MeshKit.Cone(0.04f, 0.055f, 0.32f, 8), 0, 0.17f, z, under);       // leg
            p.Add(MeshKit.Ball(0.06f, 0.06f, 8), 0.03f, 0.025f, z, under);          // boot
            p.Add(MeshKit.Cyl(0.03f, 0.27f, 8), MeshKit.At(0, 0.44f, z * 2.9f, z > 0 ? 0.12f : -0.12f), under); // arm
            p.Add(MeshKit.Ball(0.035f, 0.07f, 8), 0, 0.3f, z * 3.2f, skin);        // hand
        }
        p.Add(MeshKit.Cyl(0.13f, 0.035f, 12), 0, 0.33f, 0, under);                  // belt
        p.Add(MeshKit.Box(0.02f, 0.025f, 0.08f), 0.128f, 0.33f, 0, signal);         // belt light
        p.Add(MeshKit.Cyl(0.035f, 0.1f, 8), 0, 0.64f, 0, skin);                     // neck
        p.Add(MeshKit.Ball(0.155f, 0.24f, 14), -0.015f, 0.83f, 0, skin);            // cranium
        p.Add(MeshKit.Cone(0.04f, 0.115f, 0.13f, 12), 0.02f, 0.72f, 0, skin);       // narrow chin
        foreach (float z in new[] { -0.06f, 0.06f })
            p.Add(MeshKit.Ball(0.045f, 0.09f, 10), Shaped(0.115f, 0.79f, z, new Vector3(0.55f, 0.75f, 1.1f), z > 0 ? -0.55f : 0.55f), eye); // almond eye
        p.Add(MeshKit.Ball(0.022f, 0.044f, 8), 0.125f, 0.9f, 0, signal);           // crest stone
        return MeshKit.Compose(p);
    }

    private static readonly Color[] Hair =
        [new("#6b4a2e"), new("#a8562a"), new("#c9c2b4"), new("#2e2622"), new("#e8dcc4"), new("#8a6a3a"), new("#c0782e")];
    private static Color HairColour(Colonist c) => Hair[(int)(Colony.Core.Procedural.Noise.Hash(c.Id, 1, 0, 4242) * (Hair.Length - 1e-3f))];
    private Layer? _rings;
    private readonly List<Label3D> _tags = new();
    private readonly List<DwarfRender.AsciiMarker> _glyphs = new();
    /// <summary>Which way each person last turned to strike (they keep facing it).</summary>
    private readonly Dictionary<int, float> _yaw = new();

    public void Initialize(ColonySim sim, WorldView world)
    {
        _sim = sim;
        _world = world;
        _barMat = new ShaderMaterial { Shader = BarShader };
        var box = new Aabb(new Vector3(-8, -8, -8), new Vector3(sim.World.Width + 16, sim.World.Height + 16, sim.World.Depth + 16));
        StandardMaterial3D Tinted(float metal = 0f, float rough = 0.6f) => new()
        {
            AlbedoColor = Colors.White, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Metallic = metal, Roughness = rough,
        };
        // People by race: a tinted body in each person's colour, a beard in their hair colour (dwarves), and fixed parts.
        var tint = Tinted();
        _bodies[0] = new Layer(this, "DwarfRobes", DwarfRobe(tint), tint, true, false, true, box);
        _beards = new Layer(this, "Beards", MeshKit.Cone(0.02f, 0.13f, 0.26f, 10), Tinted(rough: 0.95f), true, false, true, box);
        _fixed[0] = new Layer(this, "DwarfHeads", DwarfHead(), null!, false, false, true, box);
        var hull = Tinted(0.25f, 0.4f);
        _bodies[1] = new Layer(this, "AlienSuits", AlienSuit(hull), hull, true, false, true, box);
        _fixed[1] = new Layer(this, "AlienBodies", AlienBody(), null!, false, false, true, box);
        _loads = new Layer(this, "Loads", MeshKit.Box(0.34f, 0.22f, 0.3f), Tinted(rough: 1f), true, false, true, box);
        _armour = new Layer(this, "Armour", new CapsuleMesh { Radius = 0.245f, Height = 0.5f, RadialSegments = 16, Rings = 4 }, Tinted(0.5f, 0.45f), true, false, true, box);
        _weapons = new Layer(this, "Weapons", MeshKit.Box(0.06f, 0.62f, 0.06f), Tinted(0.7f, 0.45f), true, false, true, box);
        _shields = new Layer(this, "Shields", MeshKit.Cyl(0.22f, 0.05f, 12), Tinted(0.4f, 0.45f), true, false, true, box);
        if (sim.Factions.Count > 1)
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
        return tag;
    }

    private Color TagColour(Colonist c) => _sim.Factions.Count > 1 ? FactionColor(c.Faction).Lightened(0.35f) : Colors.White;

    private static Color BodyColour(Colonist c) => Color.FromHsv(Colony.Core.Procedural.Noise.Hash(c.Id, 0, 0, 4242), 0.65f, 0.9f);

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
        if (_sim.Factions.Count > 1)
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
    private static readonly Mesh?[] _tracksMesh = new Mesh?[2], _houseMesh = new Mesh?[2], _wagonMesh = new Mesh?[2],
        _boomMesh = new Mesh?[2], _stickMesh = new Mesh?[2], _bucketMesh = new Mesh?[2];
    /// <summary>Building the aliens' version: <see cref="Mat"/> and <see cref="Glow"/> recolour as they go.</summary>
    private static bool s_alien;

    private static Mesh ForRace(int race, System.Func<Mesh> build)
    {
        s_alien = race == 1;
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
        if (_sim == null) return;
        _time += (float)delta;

        for (int i = _views.Count - 1; i >= 0; i--)
            if (_views[i].Race != RaceOf(_views[i].Colonist)) { _views[i].Root.QueueFree(); _views.RemoveAt(i); _machinesSeen = -1; } // its colony changed side
        SyncViews();
        foreach (var v in _views) DrawMachine(v, (float)delta);
        DrawPeople();
    }

    /// <summary>Where a colonist stands this frame: between its cells as it steps, leaning into its work, lunging at a foe.</summary>
    private Vector3 Place(Colonist c, out bool swinging, out long since)
    {
        var pos = Foot(c.Position);
        if (c.NextStep is { } next) pos = pos.Lerp(Foot(next), c.StepProgress);
        if (c.State == ColonistState.Working && c.JobTarget is { } t && !c.Downed && !c.IsMachine)
        {
            // Lean into the work with a rhythmic swing.
            var toward = (SimSpace.TileCenter(t) - pos - new Vector3(0, 0.5f, 0)).Normalized();
            pos += toward * 0.15f * Mathf.Abs(Mathf.Sin(_time * 9f + c.Id));
        }
        // A blow: a quick lunge towards the foe, the weapon swung down.
        since = _sim.Tick - c.LastStrike;
        swinging = since is >= 0 and < 8;
        if (swinging && c.Foe is { } foe)
        {
            var d = Foot(foe.Position) - pos;
            d.Y = 0;
            if (d.LengthSquared() > 0.01f)
            {
                pos += d.Normalized() * 0.18f * (1 - since / 8f);
                _yaw[c.Id] = Mathf.Atan2(d.X, d.Z) - Mathf.Pi / 2;
            }
        }
        return pos;
    }

    private readonly List<(float Dist, int Index)> _near = new();
    private readonly List<Colonist> _shown = new();

    private void DrawPeople()
    {
        foreach (var l in _bodies) l.Begin();
        foreach (var l in _fixed) l.Begin();
        _beards.Begin(); _loads.Begin(); _armour.Begin(); _weapons.Begin(); _shields.Begin();
        _rings?.Begin(); _bars.Begin(); _markers.Begin(); _scaffolds.Begin();
        var camera = GetViewport().GetCamera3D();
        var eye = camera?.GlobalPosition ?? Vector3.Zero;
        var face = camera?.GlobalBasis ?? Basis.Identity; // health bars face the camera
        int top = _world.ViewLevel + 1;
        _near.Clear();
        _shown.Clear();
        foreach (var c in _sim.Colonists)
        {
            if (c.IsMachine || c.Vehicle != null) continue; // in a machine: drawn there, its name on the machine's tag
            // Colonists stand in the cell above the solid they walk on, so show those on the cut surface too.
            if (c.Position.Z > top) continue;
            var pos = Place(c, out bool swinging, out long since);
            float s = c.IsChild ? 0.6f : 1f;
            var root = new Transform3D(Basis.FromScale(new Vector3(s, s, s)), pos);
            // Working from a scaffold: it rises under the colonist as it is put up, and the colonist stands on its deck.
            float scaffold = c.ScaffoldHeight;
            if (scaffold > 0.01f) _scaffolds.Put(root * new Transform3D(Basis.FromScale(new Vector3(1, scaffold, 1)), Vector3.Zero));
            float yaw = _yaw.GetValueOrDefault(c.Id);
            // Struck down: lying on its side.
            var body = root * new Transform3D(Basis.FromEuler(new Vector3(0, yaw, c.Downed ? Mathf.Pi / 2 : 0)),
                c.Downed ? new Vector3(-0.35f, 0.22f, 0) : new Vector3(0, scaffold > 0.01f ? scaffold * 1.02f : 0, 0));
            int race = RaceOf(c);
            _bodies[race].Put(body, BodyColour(c));
            _fixed[race].Put(body);
            if (race == 0) _beards.Put(body * Offset(0.07f, 0.47f, 0), HairColour(c));
            // Carried load: a box on the head, coloured by item type.
            if (c.CarryingCount > 0 && !c.Downed) _loads.Put(body * Offset(0, BodyHeight + 0.08f, 0), ItemView.ItemColor(c.CarryingType));
            // Gear: a plate over the chest, a weapon in the right hand, a shield on the left arm.
            if (c.Armour is { } armour) _armour.Put(body * Offset(0, 0.42f, 0), ItemView.ItemColor(armour));
            if (c.Weapon is { } weapon)
                _weapons.Put(body * new Transform3D(Basis.FromEuler(new Vector3(0, 0, swinging ? -1.2f * (1 - since / 8f) : 0.15f)), new Vector3(0.27f, 0.45f, 0.05f)), ItemView.ItemColor(weapon));
            if (!c.TwoHanded && c.Shield is { } shield)
                _shields.Put(body * new Transform3D(Basis.FromEuler(new Vector3(0, 0, Mathf.Pi / 2)), new Vector3(-0.27f, 0.42f, 0)), ItemView.ItemColor(shield));
            _rings?.Put(root * new Transform3D(Basis.FromScale(new Vector3(1, 0.3f, 1)), new Vector3(0, 0.04f, 0)), FactionColor(c.Faction));
            if (c.Health < Colonist.MaxHealth)
                _bars.Put(new Transform3D(face.Scaled(new Vector3(s, s, s)), root * new Vector3(0, BodyHeight + 0.52f, 0)), default, c.Health / (float)Colonist.MaxHealth);
            if (c.Drafted) _markers.Put(root * Offset(0, BodyHeight + 0.7f + 0.04f * Mathf.Sin(_time * 4f), 0));
            _near.Add((pos.DistanceSquaredTo(eye), _shown.Count));
            _shown.Add(c);
        }
        foreach (var l in _bodies) l.End();
        foreach (var l in _fixed) l.End();
        _beards.End(); _loads.End(); _armour.End(); _weapons.End(); _shields.End();
        _rings?.End(); _bars.End(); _markers.End(); _scaffolds.End();
        GivePools();
    }

    private static Transform3D Offset(float x, float y, float z) => new(Basis.Identity, new Vector3(x, y, z));

    /// <summary>Name tags (and in the styled look, ☺ markers) for the people nearest the camera.</summary>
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
            tag.Visible = true;
            if (tag.Text != c.Name) tag.Text = c.Name;
            var colour = TagColour(c);
            if (tag.Modulate != colour) tag.Modulate = colour;
            tag.Position = Place(c, out _, out _) + new Vector3(0, (BodyHeight + 0.3f) * s, 0);
        }
        for (int i = 0; i < System.Math.Max(_glyphs.Count, System.Math.Min(want, wantMarkers)); i++)
        {
            if (i >= _glyphs.Count) { var g = new DwarfRender.AsciiMarker { GlyphGroup = DwarfRender.GlyphAtlas.Dwarf }; AddChild(g); _glyphs.Add(g); }
            var glyph = _glyphs[i];
            if (i >= System.Math.Min(want, wantMarkers)) { glyph.Visible = false; continue; }
            var c = _shown[_near[i].Index];
            glyph.Visible = true;
            glyph.GlyphColour = BodyColour(c);
            glyph.Position = Place(c, out _, out _) + new Vector3(0, 0.5f, 0);
        }
    }

    private void DrawMachine(View v, float delta)
    {
        var c = v.Colonist;
        var pos = Place(c, out _, out _);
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
        if (_yaw.Count > 2 * _sim.Colonists.Count + 64) _yaw.Clear(); // the departed's facings
    }

    private static Vector3 Foot(TilePos p) => new(p.X + 0.5f, p.Z, p.Y + 0.5f);

    /// <summary>A direction with any horizontal part (null when straight up or down, or nothing).</summary>
    private static Vector3? Flat(Vector3 d) => new Vector2(d.X, d.Z).LengthSquared() > 0.001f ? d : null;
}
