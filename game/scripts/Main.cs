using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Colony.Core;
using Colony.Core.Procedural;
using Colony.Core.World;
using ColonyGame.UI;
using Godot;

namespace ColonyGame;

/// <summary>
/// Scene root: creates the simulation, runs it at a fixed tick rate, wires the views and tools to it,
/// and sets up lighting and the HUD.
/// </summary>
public partial class Main : Node3D
{
    [Export] public int Seed { get; set; } = 12345;
    [Export] public int WorldWidth { get; set; } = 2048;
    [Export] public int WorldDepth { get; set; } = 2048;
    [Export] public int WorldHeight { get; set; } = 384;
    [Export] public int StartingColonists { get; set; } = 7;
    /// <summary>How many colonies the world starts with (one per player; --colonies=N).</summary>
    [Export] public int Colonies { get; set; } = 1;

    private static readonly int[] Speeds = [1, 3, 10];
    private const double TickSeconds = 1.0 / ColonySim.TicksPerSecond;
    /// <summary>The most of a frame the sim's ticks take before the rest wait (the game runs slower, the frame rate holds).</summary>
    private const double SimFrameMs = 6.0;

    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private FloraView _flora = null!;
    private ItemView _items = null!;
    private WaterView _waterView = null!;
    private DesignationTool _tool = null!;
    private CameraRig _rig = null!;

    private int _speedIndex;
    private bool _paused;
    private double _tickAccumulator;

    public override void _Ready()
    {
        if (Arg("--stations-check") != null)
        {
            // Every station, lantern, crate and tool rack model built and checked against its footprint (no world).
            bool ok = Stations.StationCheck.Run();
            SetProcess(false); // no world: the frame before the quit lands must not draw one
            SetProcessInput(false);
            SetProcessUnhandledInput(false);
            GetTree().Quit(ok ? 0 : 1);
            return;
        }
        if (Arg("--export-animals") is { } exportIds)
        {
            // Every animal's built model (or those named, by id) written as .glb, to --to=DIR (default user://animals_export):
            // references for replacements' facing and size (no world).
            string dir = Arg("--to") is { Length: > 0 } to ? to : ProjectSettings.GlobalizePath("user://animals_export");
            DirAccess.MakeDirRecursiveAbsolute(dir);
            var only = exportIds.Length > 0 ? new HashSet<string>(exportIds.Split(',')) : null;
            int written = 0;
            foreach (var k in Colony.Core.Nature.Animals.All)
            {
                if (only != null && !only.Contains(k.Id)) continue;
                var err = AnimalModels.Export(k, dir.PathJoin(k.Id + ".glb"));
                if (err == Error.Ok) written++;
                else GD.PrintErr($"{k.Id}: {err}");
            }
            GD.Print($"Exported {written} animal models to {dir}");
            SetProcess(false);
            SetProcessInput(false);
            SetProcessUnhandledInput(false);
            GetTree().Quit(0);
            return;
        }
        DwarfRender.DwarfMaterials.ClearTerrains(); // the views below register this scene's tile materials
        GetViewport().Disable3D = false; // the pixel-art renderer turns it off; a reload into the classic look needs it back
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.45f, 0.6f, 0.8f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.65f, 0.68f, 0.75f),
            AmbientLightEnergy = 0.55f,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
        };
        AddChild(new WorldEnvironment { Environment = env });
        // Distant terrain is mostly 1-tile terraces; without AA their edges alias into speckle.
        GetViewport().Msaa3D = Viewport.Msaa.Msaa4X;

        AddChild(_sun = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-55, 215, 0), // behind the default view (rig yaw 200): we see the lit faces
            LightEnergy = 1.1f,
            ShadowEnabled = true,
            Name = "Sun",
        });

        ulong start = Time.GetTicksMsec();
        if (s_launch is { } launched)
        {
            // A world handed over by the test menu (a test's, or the colony coming back from one).
            _sim = launched;
            _test = s_launchResult;
            s_launch = null;
            s_launchResult = null;
            _paused = _test is { Stopped: true }; // watching: start where the test set up, Space to run
            OnTitle = _test == null && ReferenceEquals(launched, s_titleSim); // back from a test opened on the title
        }
        else
        {
            // A player's launch (no command-line flags), --title, or Quit to title opens on the title screen: a fresh
            // little world behind it (MainTitle.cs), its colonists about their day, while the player picks what to do.
            // Runs with dev flags (benches, screenshots, demos, tests) start straight on the world, its water settling
            // while the first frames mesh.
            OnTitle = s_toTitle || (s_firstLaunch && (OS.GetCmdlineUserArgs().Length == 0 || Arg("--title") != null));
            s_toTitle = false;
            s_firstLaunch = false;
            _sim = OnTitle
                ? ColonySim.Generate(new WorldGenSettings(TitleSeed(), TitleSize, TitleSize, WorldHeight) { Shape = s_shape }, TitleColonists,
                    settleWaterInBackground: true)
                : ColonySim.Generate(new WorldGenSettings(Seed, WorldWidth, WorldDepth, WorldHeight) { Shape = s_shape }, StartingColonists,
                    settleWaterInBackground: true, factions: Colonies, civs: s_civArgs);
            if (!OnTitle) GD.Print($"World {WorldWidth}x{WorldDepth}x{WorldHeight} built in {Time.GetTicksMsec() - start} ms: {_sim.StartupReport}");
            if (!OnTitle) foreach (var civ in _sim.Civs.All) GD.Print($"  {civ.Name}: " + string.Join(", ", civ.Sites.Select(s => $"{s.Name} at {s.Center.X},{s.Center.Y} (rank {s.Rank(_sim)}, {s.Folk(_sim)} folk; {string.Join(" ", s.Works.Select(w => $"{w.Kind.ToString()[0]}@{w.Middle.X},{w.Middle.Y}"))})")));
            if (!OnTitle) RememberSettings();
        }

        _sim.AsyncWater = true; // the water step computes on worker threads while a frame draws
        _world = GetNode<WorldView>("WorldView");
        _world.Initialize(_sim);
        _world.SetFog(_sim.Factions[Math.Clamp(s_player, 0, _sim.Factions.Count - 1)].IsCiv ? 0 : Math.Clamp(s_player, 0, _sim.Factions.Count - 1), FogOn); // before the first meshes

        _flora = new FloraView { Name = "FloraView" };
        AddChild(_flora);
        _flora.Initialize(_sim, _world);

        _items = new ItemView { Name = "ItemView" };
        AddChild(_items);
        _items.Initialize(_sim, _world);

        var racks = new RackView { Name = "RackView" };
        AddChild(racks);
        racks.Initialize(_sim, _world);
        var belts = new ConveyorView { Name = "ConveyorView" };
        AddChild(belts);
        belts.Initialize(_sim, _world);

        var homes = new HomeView { Name = "HomeView" };
        AddChild(homes);
        homes.Initialize(_sim, _world);
        var statues = new StatueView { Name = "StatueView" };
        AddChild(statues);
        statues.Initialize(_sim, _world);
        var rites = new RiteView { Name = "RiteView" };
        AddChild(rites);
        rites.Initialize(_sim, _world);

        var edges = new EdgeView { Name = "EdgeView" };
        AddChild(edges);
        edges.Initialize(_sim, _world);

        var covers = new CoverView { Name = "CoverView" };
        AddChild(covers);
        covers.Initialize(_sim, _world);

        var rooms = new RoomView { Name = "RoomView" };
        AddChild(rooms);
        rooms.Initialize(_sim, _world);

        _waterView = new WaterView { Name = "WaterView" };
        AddChild(_waterView);
        _waterView.Initialize(_sim, _world);

        var colonistView = GetNode<ColonistView>("ColonistView");
        colonistView.Initialize(_sim, _world);
        colonistView.Viewer = () => Player;
        var folkView = new FolkView { Name = "FolkView" };
        AddChild(folkView);
        folkView.Initialize(_sim, _world);
        var animalView = new AnimalView { Name = "AnimalView" };
        AddChild(animalView);
        animalView.Initialize(_sim, _world);
        animalView.Camera = () => (_rig?.Position ?? Vector3.Zero, _rig?.Distance ?? float.MaxValue);
        var land = new LandView { Name = "LandView" };
        AddChild(land);
        land.Initialize(_sim, _world, () => _rig?.Distance ?? 0f);

        _tool = GetNode<DesignationTool>("DesignationTool");
        _tool.Initialize(_sim, _world);
        _tool.StructurePreview = what => _waterView.ShowPreview(what, _tool.BridgeWidth, _tool.BridgeMaterial);
        _tool.PumpPreview = what => _waterView.ShowPumpPreview(what);
        _tool.Hold = () => Saving; // orders wait while a save is written on a worker
        Player = _tool.Player = _sim.Factions[Math.Clamp(s_player, 0, _sim.Factions.Count - 1)].IsCiv ? 0 : Math.Clamp(s_player, 0, _sim.Factions.Count - 1); // kept across test-world visits (never a civilization)
        Colony.Core.Industry.Catalog.Skin = _sim.Factions[Player].Race; // names in this player's race's words from the first frame

        _rig = GetNode<CameraRig>("CameraRig");
        _rig.GroundHeight = VisibleGround;
        _rig.WorldSpan = Math.Max(_sim.World.Width, _sim.World.Depth); // zoom out to the whole map, whatever its size
        var markers = new MapMarkers { Name = "MapMarkers" };
        var markerLayer = new CanvasLayer { Name = "MarkerLayer", Layer = 1 }; // over the 3D image, under name tags and the UI
        markerLayer.AddChild(markers);
        AddChild(markerLayer);
        markers.Initialize(_sim);
        if (_test != null) FocusOnTestWorld();
        else FocusOnColony();

        Selection = new SelectionView { Name = "SelectionView" };
        AddChild(Selection);
        Selection.Initialize(_sim, _world, _rig, _tool);
        // The building under the cursor (else round the selected room) opens: the storeys over it lift away.
        var reveal = Reveal = new BuildingReveal { Name = "BuildingReveal", DevSteps = int.TryParse(Arg("--reveal-step"), out int rs) ? rs : 0 };
        AddChild(reveal);
        reveal.Initialize(_sim, () => _tool.IndoorUnderCursor, () => (Selection.Current as PickRoom)?.Room);
        var veilWorld = _sim.World;
        _tool.Hidden = (x, y, z) => reveal.Hides(x, y, z) || (veilWorld.Sky is { VeiledCount: > 0 } sk && sk.Hides(x, y, z) && z > sk.TopAt(x, y))
                                     || (veilWorld.Fogged(x, y) && z > veilWorld.Fog!.BoardTop(x, y)); // an unvisited island: only its cloud is there to pick; the fog: only its board
        var spheres = new SphereView { Name = "SphereView" };
        AddChild(spheres);
        spheres.Initialize(_sim, _tool, Selection, () => Player);
        var relicView = new RelicView { Name = "RelicView" };
        AddChild(relicView);
        relicView.Initialize(_sim, colonistView);
        var hazes = new HazeView { Name = "HazeView" };
        AddChild(hazes);
        hazes.Initialize(_sim, _world, () => Player); // dowsing readings: lodes and hollows glowing through the rock
        var engravings = new EngravingView { Name = "EngravingView" };
        AddChild(engravings);
        engravings.Initialize(_sim, _world); // designs cut into stone

        var falls = new FallView { Name = "FallView" };
        AddChild(falls);
        falls.Initialize(_sim, _world, _rig);
        var mistView = new MistView { Name = "MistView" };
        AddChild(mistView);
        mistView.Initialize(_sim, _world, _rig);
        var weather = new WeatherView { Name = "WeatherView" };
        AddChild(weather);
        weather.Initialize(_sim, _world); // clouds drifting through the sky layer, among the islands

        _ui = new GameUi(this) { Name = "GameUi" };
        AddChild(_ui);
        ReadyNet();
        SetUpRenderer();
    }

    // ---- What the UI reads and drives ----------------------------------------------------------------

    public ColonySim Sim => _sim;
    public DesignationTool Tool => _tool;
    public WorldView View => _world;
    /// <summary>What the player clicked in the world (Inspect shows it).</summary>
    public SelectionView Selection { get; private set; } = null!;
    /// <summary>Opens the building under the cursor (its storeys for the hover card's hint).</summary>
    public BuildingReveal Reveal { get; private set; } = null!;
    public bool Paused { get => _paused; set => _paused = value; }
    public static IReadOnlyList<int> SpeedSteps => Speeds;
    public int SpeedIndex { get => _speedIndex; set => _speedIndex = Math.Clamp(value, 0, Speeds.Length - 1); }
    public double SimMs => _simMsThisFrame;
    public TestResult? Test => _test;
    public int PendingSections => _world.PendingSections;

    /// <summary>Looks at a tile from close up (keeps the camera's heading).</summary>
    public void FocusOn(TilePos p) => _rig.Focus(SimSpace.TileCenter(p), 18f);

    /// <summary>The colony, or the whole test world when one is open.</summary>
    /// <summary>The colony this player controls (commands are issued as it; the UI shows it).</summary>
    public int Player { get; private set; }

    /// <summary>Hot-seat (F4, until networking): play as another colony in this world.</summary>
    public void PlayAs(int faction)
    {
        Player = s_player = _sim.Factions[Math.Clamp(faction, 0, _sim.Factions.Count - 1)].IsCiv ? 0 : Math.Clamp(faction, 0, _sim.Factions.Count - 1);
        _ui.Reskin(); // names in that colony's race's words
        _tool.Player = Player;
        _tool.CancelPlacement();
        _world.SetFog(Player, FogOn); // that colony's fog of war
        UI.GlyphStatus.Say($"Playing as {_sim.Factions[Player].Name} (F4: next colony)");
        FocusOnColony();
    }

    public void FocusHome()
    {
        if (_test != null) FocusOnTestWorld();
        else FocusOnColony();
    }

    private static int s_player;

    /// <summary>Whether the world is drawn under the player's fog of war: not behind the title, not in a test world, not
    /// with --no-fog (dev mode's "Reveal everything" lifts it for a while).</summary>
    private bool FogOn => !OnTitle && _test == null && Arg("--no-fog") == null && (Arg("--look") == null || Arg("--fog") != null); // (--look frames far things: no fog unless --fog)
    private GameUi _ui = null!;

    // ---- Test menu ------------------------------------------------------------------------------
    // Opening a world (a test's, or the colony again) hands its sim to the next Main through these statics and
    // reloads the scene, so every view starts fresh on it. The colony waits in s_home while you look at tests.

    private static ColonySim? s_launch, s_home;
    private static TestResult? s_launchResult;
    private static bool s_devArgsDone;
    private TestResult? _test; // the test whose world this is, if any

    public bool InTestWorld => _test != null;
    public bool CanRunDemos => _test == null && _sim.Colonists.Count > 0 && _sim.Terrain != null;

    /// <summary>Opens the world a test built (the colony is kept to come back to).</summary>
    public void ShowTestWorld(TestResult result)
    {
        if (result.Sim == null) return;
        if (_test == null) s_home = _sim;
        s_launch = result.Sim;
        s_launchResult = result;
        GetTree().ReloadCurrentScene();
    }

    /// <summary>Back from a test's world to the colony, as it was left.</summary>
    public void ReturnHome()
    {
        if (s_home == null) return;
        s_launch = s_home;
        s_home = null;
        s_launchResult = null;
        GetTree().ReloadCurrentScene();
    }

    /// <summary>
    /// Every dev demo the menus offer (Dev mode F7, Tests &amp; demos F1), in groups: an id is the --xxx-demo flag's name,
    /// with ":ARG" for its =ARG form. Some play the sim on for a while first (a few seconds' wait).
    /// </summary>
    public static readonly (string Group, string Label, string Id, string Tip)[] Demos =
    [
        ("Building", "Dig", "dig", "A room designated into the mountain at the level in view"),
        ("Building", "Huge dig", "dig:huge", "A dig box 240 wide round the colony down to the bottom: stops at the order limit"),
        ("Building", "Stairs", "stairs", "A stair shaft down from the colony and a room at its foot"),
        ("Building", "Works", "works", "A drawbridge down and one drawn up over a trench, a three-door gate, a lone stair against a block, a coal boiler and a pump with a pipe"),
        ("Building", "Dowsing", "dowse", "A gallery deep in the rock by a cave nobody has seen, a lode of gold near it, and a dowser holding out the rods at their best (chartered): the reading opens (--dowse-read=SCORE reads it, --dowse-part=N jumps to a part)"),
        ("Building", "Dowsing, plain rods", "dowse:1", "The dowsing demo with the first grade of rods: caves only, within 40 paces"),
        ("Building", "Dowsing, attuned", "dowse:2", "The dowsing demo with attuned rods: 44 paces, ore felt too"),
        ("Building", "Dowsing ladder", "dowse:ladder", "No rods at the start (the tool locked): a forge makes dowsing rods and an alchemist attunes them beside the gallery; each grade the rods rise, the dowser reads them again (runs at top speed)"),
        ("Building", "Mine", "mine", "A shaft 20 levels down and a gallery dug there: rock layers, ore, fog of war"),
        ("Building", "Deep mine", "mine:deep", "A shaft down to just over the bedrock and a gallery there"),
        ("Building", "Cavern", "mine:cavern", "A shaft into the nearest cavern"),
        ("Building", "Cavern lake", "mine:lake", "A shaft to just over the nearest cavern lake"),
        ("Building", "House", "house", "A two-storey house built by colonists (plays until it stands), a second left planned"),
        ("Building", "Copy", "copy", "A planned two-storey carpentry with a joinery bench copied: one copy laid down turned, another in hand on the copy tool"),
        ("Building", "Tall house", "house:3", "The house demo three storeys high"),
        ("Building", "Materials", "house:materials", "Five finished buildings, one of each wall material, in the colony's race's style"),
        ("Building", "Storage", "storage", "A racked stockpile, and a ceiling dug from a scaffold (plays until both are up)"),
        ("Building", "Racks", "storage:racks", "The storage demo, framed on the racks once the haulers have filled them"),
        ("Industry", "Hauling", "haul", "Trees to chop and a stockpile for the logs"),
        ("Industry", "Factory", "factory", "A sawmill and a plank stockpile beside the hauling demo"),
        ("Industry", "Parts", "parts", "A workshop with stations, crates and tools: its efficiency"),
        ("Industry", "Showroom", "showroom", "Every workshop with every station in sizes 1-5, raw goods and farms"),
        ("Industry", "Machines", "machines", "An excavator and a power wagon at work"),
        ("Industry", "Conveyors", "conveyor", "Belts over a ridge and a trench, a splitter, a hopper and a climbing belt (turns dev mode on)"),
        ("People", "Movement", "people", "A yard split by a one-level ledge: colonists climb, drop, carry and dig"),
        ("People", "Homes", "homes", "Rooms walled and furnished into homes"),
        ("People", "Folk", "folk", "A hall for 420 folk behind a wall with one gap: they queue and fill it"),
        ("People", "Folk, wide gap", "folk:wide", "The folk demo with a five-wide gap"),
        ("People", "Guild", "guild", "A chartered carpentry with its folk crews at work"),
        ("People", "City", "city", "Two halls fed by a market, a monument, 420 folk and pilgrims"),
        ("People", "Big city", "city:big", "The city with 5000 folk in halls of 4000 (slow to build)"),
        ("People", "Monuments", "monuments", "A library, temple, guildhall and gallery raised to ranks I-V round two halls; the library's sphere shown (turns dev mode on)"),
        ("People", "Gear", "gear", "A row of colonists in every kit of arms and armour, drafted so they hold still"),
        ("People", "Gear, live", "gear:live", "The gear demo with nobody drafted and the clock running, to watch the parts move"),
        ("People", "Figures", "figures", "A row of bare colonists facing the camera, still: their figures beside their portraits (Inspect)"),
        ("World", "Animals", "animals", "Every land animal in rows on a levelled field, held still (the clock stopped)"),
        ("World", "Animals, live", "animals:live", "The animals demo with the clock running: herds graze, wolves hunt, the rest run"),
        ("People", "Relics", "relics", "One relic of each rarity laid by the first colonist, the two rarest handed to the first two"),
        ("People", "Statues", "statues", "A small statue of every stuff in a row, and grand ones of a colonist, beasts and a god behind (turns dev mode on)"),
        ("People", "Trade", "trade", "Trade depots, a deal under way and an offer waiting (needs two colonies or more)"),
        ("People", "War", "war", "A war band of the nearest people comes against the colony; two colonists in arms meet it (needs peoples: --civs=1)"),
        ("People", "War, undefended", "war:open", "The war demo with nobody drafted: the colony runs and the raiders loot its stores"),
        ("People", "Siege", "war:siege", "A squad in plate marches into a people's site: its levy turns out to defend its heart (needs peoples: --civs=1)"),
        ("People", "Peoples at war", "war:peoples", "Two peoples go to war: a war band of one marches on the other's nearest site (needs two peoples: --civs=2)"),
        ("World", "Water", "water", "A terrace spring, a waterfall wheel, a pond, a pump and an irrigated field"),
        ("World", "Falls", "falls", "A spring on a block of rock: water pours off its edges"),
        ("World", "Mist", "mist", "A tall mesa with four springs: big falls, played on until their mist banks up"),
        ("World", "Sky", "sky", "The sky vine nearest the colony, framed part way up under its island"),
    ];

    /// <summary>Whether a demo can run here now (the trade demo needs a second colony).</summary>
    public bool CanRunDemo(string id) => CanRunDemos && !Online && (id != "trade" || _sim.ColonyCount >= 2)
                                       && (id != "sky" || _sim.World.Sky is { Vines.Count: > 0 });

    /// <summary>Runs a dev demo in the current colony (the same as its --xxx-demo flag).</summary>
    public void RunDemo(string id)
    {
        if (!CanRunDemo(id)) return;
        _sim.WaitForWater();
        _stairsDemoAt = null;
        int colon = id.IndexOf(':');
        string name = colon < 0 ? id : id[..colon], arg = colon < 0 ? "" : id[(colon + 1)..];
        switch (name)
        {
            case "dig": DigDemo(arg); break;
            case "stairs": StairsDemo(); break;
            case "mine": MineDemo(arg); break;
            case "house": HouseDemo(arg); break;
            case "copy": CopyDemo(); break;
            case "storage": StorageDemo(arg); break;
            case "haul": HaulDemo(); break;
            case "factory": FactoryDemo(); break;
            case "parts": PartsDemo(); break;
            case "showroom": ShowroomDemo(arg); break;
            case "machines": MachinesDemo(); break;
            case "conveyor": ConveyorDemo(); break;
            case "people": PeopleDemo(); break;
            case "homes": HomesDemo(); break;
            case "folk": FolkDemo(arg); break;
            case "guild": GuildDemo(); break;
            case "city": CityDemo(arg == "big"); break;
            case "monuments": MonumentDemo(); break;
            case "gear": GearDemo(arg == "live"); break;
            case "figures": FiguresDemo(int.TryParse(arg, out int fn) ? fn : 8); break;
            case "relics": RelicsDemo(); break;
            case "statues": StatuesDemo(); break;
            case "animals": AnimalsDemo(arg == "live"); break;
            case "sky": SkyDemo(); break;
            case "trade": TradeDemo(); break;
            case "war": WarDemo(arg); break;
            case "water": WaterDemo(); break;
            case "falls": FallsDemo(); break;
            case "mist": MistDemo(); break;
            case "works": WorksDemo(); break;
            case "dowse": DowseDemo(arg); break;
        }
        if (_stairsDemoAt is { } s) _rig.Focus(SimSpace.TileCenter(s), 12f, yaw: 200f, pitch: -55f);
    }

    /// <summary>A test's world is small: frame all of it.</summary>
    private void FocusOnTestWorld()
    {
        var w = _sim.World;
        float size = Math.Max(w.Width, w.Depth);
        _rig.Focus(new Vector3(w.Width / 2f, w.Height / 2f, w.Depth / 2f), size * 1.2f + 12f, yaw: 205f, pitch: -50f);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } key) return;

        switch (key.Keycode)
        {
            case Key.Pageup or Key.X when !key.ShiftPressed: _world.ViewLevel++; break; // Shift+X: the cancel order
            case Key.Pagedown or Key.Z when !key.ShiftPressed: _world.ViewLevel--; break;
            case Key.Space when !key.Echo && s_client == null: _paused = !_paused; break;
            case Key.Key1 when s_client == null: _speedIndex = 0; _paused = false; break;
            case Key.Key2 when s_client == null: _speedIndex = 1; _paused = false; break;
            case Key.Key3 when s_client == null: _speedIndex = 2; _paused = false; break;
            case Key.Home when !key.Echo: FocusHome(); break;
            case Key.F5 when !key.Echo: QuickSave(); break;
            case Key.F9 when !key.Echo && s_client == null: QuickLoad(); break;
            case Key.F4 when !key.Echo && _sim.ColonyCount > 1: PlayAs(_sim.NextColony(Player)); break; // never a computer-run civilization
        }
    }

    /// <summary>Points the camera at the colonists' average position, close enough to see them.</summary>
    private void FocusOnColony()
    {
        if (_sim.Colonists.Count == 0)
        {
            _rig.Focus(_world.Center);
            return;
        }
        var sum = Vector3.Zero;
        var mine = _sim.Colonists.Where(c => c.Faction == Player).ToList();
        if (mine.Count == 0) mine = _sim.Colonists.ToList();
        foreach (var c in mine) sum += SimSpace.TileCenter(c.Position);
        // Colonists start south of the mountain; look at them from the valley so the slope does not block the view.
        _rig.Focus(sum / mine.Count, 22f, yaw: 200f);
    }

    public override void _Process(double delta)
    {
        StutterLog(delta);
        OrbitCheck();
        HandleDevArgs(delta);
        UpdateRenderer();
        UpdateWorldWindow();
        GameLooks.Tick(delta);

        // A client's sim runs only what the host confirms; everyone else runs at their own speed (a host also streams turns).
        if (!ClientFrame())
        {
            s_host?.Poll();
            // The world starts once its water has settled; it waits while the main menu is up (unless others play in it).
            if (!_paused && !Saving && (!_ui.MenuOpen || Online || OnTitle) && _sim.WaterReady)
            {
                // Fixed-rate simulation; cap catch-up so a long frame can't snowball. Ticks also stop once they have had
                // SimFrameMs of this frame: a world too big for the chosen speed runs slower instead of dropping the frame
                // rate (at 10x an 8192 world's ticks took 90-120 ms a frame). At least one tick a frame always runs.
                _tickAccumulator += delta * Speeds[_speedIndex];
                int budget = 20 * Speeds[_speedIndex];
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (_tickAccumulator >= TickSeconds && budget-- > 0)
                {
                    _sim.Step();
                    s_host?.AfterTick();
                    _tickAccumulator -= TickSeconds;
                    if (clock.Elapsed.TotalMilliseconds > SimFrameMs) { _tickAccumulator = Math.Min(_tickAccumulator, TickSeconds); break; }
                }
                if (budget <= 0) _tickAccumulator = 0;
                _simMsThisFrame = clock.Elapsed.TotalMilliseconds;
                _simMsTotal += _simMsThisFrame;
                _maxSimMs = System.Math.Max(_maxSimMs, _simMsThisFrame);
            }
            s_host?.Broadcast();
            HostNetCheckQuit();
        }
        NetOrders();
        SaveFrame();
        TitleFrame(delta);
        GenerateFrame();
        FinishGenerating();
        TidyMemory();
        WatchHeap();
        SaveDevArgs();
        NetCheck();
        NetDesyncTest();
    }

    /// <summary>
    /// Top of the ground you can see in a column (Godot Y): the highest solid tile at or below the view level,
    /// i.e. the cut surface once levels are peeled away. Null over open void (keeps the camera height).
    /// </summary>
    private float? VisibleGround(float gx, float gz)
    {
        var world = _sim.World;
        int x = (int)Mathf.Floor(gx), y = (int)Mathf.Floor(gz);
        if (x < 0 || y < 0 || x >= world.Width || y >= world.Depth) return null;
        int top = System.Math.Min(_world.ViewLevel, world.Height - 1);
        // The sky: an island drawn over the column carries the pivot (else orbiting swung round the land far below it).
        // Over the channels between islands the pivot keeps its height while it is up there, so panning from one island
        // to the next doesn't dive to the ground and back.
        if (world.Sky is { } sky && top >= sky.Level - 8)
        {
            int it = sky.TopAt(x, y);
            if (it >= 0)
            {
                for (int z = System.Math.Min(top, it + 4), bottom = sky.BottomAt(x, y); z >= bottom; z--)
                    if (world.IsSolid(x, y, z)) return z + 1;
            }
            else if (_rig.Position.Y > sky.Level - 32 && NearIsland(sky, x, y)) return null;
        }
        // Start just above the generated surface when that's lower (digging only lowers ground).
        if (_sim.Terrain is { } t) top = System.Math.Min(top, t.SurfaceAt(x, y) + 8);
        for (int z = top; z >= System.Math.Max(0, top - 128); z--)
            if (world.IsSolid(x, y, z)) return z + 1;
        return null;
    }

    /// <summary>
    /// --talk-shot: plays on (up to a game day) until a colonist starts a line of a chat (else any line), then frames the
    /// speaker close (--zoom), for a look at the talk icons over their heads; prints the conversation.
    /// </summary>
    private void TalkShot()
    {
        var log = _sim.Talk.Log;
        for (int i = 0; i < Balance.Day; i++)
        {
            int before = log.Count;
            _sim.Step();
            if (log.Count == before) continue;
            var u = log[^1];
            if (_sim.Colonists.FirstOrDefault(c => c.Id == u.Speaker) is not { } speaker || speaker.Leisure != Colony.Core.Agents.LeisureKind.Chat && i < Balance.Day / 2) continue;
            _rig.Focus(SimSpace.TileCenter(speaker.Position), float.TryParse(Arg("--zoom"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z) ? z : 8f);
            foreach (var l in log.Skip(Math.Max(0, log.Count - 6)))
                GD.Print($"[talk] {l.Tick}: {_sim.Colonists.FirstOrDefault(c => c.Id == l.Speaker)?.Name} ({l.Tone}): {l.Text}");
            GD.Print($"[talk] {speaker.Name} is {speaker.Describe()}");
            return;
        }
        GD.Print("[talk] nobody spoke");
    }

    /// <summary>Whether an island lies within a few dozen tiles of a column (the pivot is between islands, not past them all).</summary>
    private static bool NearIsland(Colony.Core.Procedural.SkyIslands sky, int x, int y)
    {
        for (int r = 16; r <= 48; r += 16)
        for (int d = 0; d < 8; d++)
        {
            float a = d * Mathf.Pi / 4f;
            if (sky.TopAt(x + (int)(Mathf.Cos(a) * r), y + (int)(Mathf.Sin(a) * r)) >= 0) return true;
        }
        return false;
    }

    // ---- Dev aids -------------------------------------------------------------------------------
    // godot --path game -- [--size=WxDxH] [--seed=N] [--level=N] [--look=X,Y (camera on that column)] [--dig-demo] [--stairs-demo] [--ticks=N]
    //                      [--zoom=DIST] [--screenshot=out.png] [--bench]
    // With --screenshot or --bench: waits until the world is fully meshed, measures 120 frames, prints a
    // performance report, saves the screenshot (if asked) and quits.

    private const int BenchFrames = 120;
    private int _frames;
    private TilePos? _stairsDemoAt;
    private ulong _startMs, _firstFrameMs;
    private bool _benchActive;
    private ulong _meshedAtMs;
    private readonly List<double> _frameMs = new();
    private double _maxSimMs, _simMsThisFrame, _simMsTotal;

    public override void _ExitTree()
    {
        UnhookNet();
        _saving?.Wait(); // a save still writing (the scene changes under it): its file finishes whole
    }

    public override void _EnterTree()
    {
        _startMs = Time.GetTicksMsec();
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--size="))
            {
                var parts = arg["--size=".Length..].Split('x');
                if (parts.Length == 3 && int.TryParse(parts[0], out int w) && int.TryParse(parts[1], out int d) && int.TryParse(parts[2], out int h))
                    (WorldWidth, WorldDepth, WorldHeight) = (w, d, h);
            }
            if (arg.StartsWith("--seed=") && int.TryParse(arg["--seed=".Length..], out int seed)) Seed = seed;
            if (arg.StartsWith("--colonies=") && int.TryParse(arg["--colonies=".Length..], out int colonies)) Colonies = Math.Clamp(colonies, 1, 8);
            if (arg.StartsWith("--colonists=") && int.TryParse(arg["--colonists=".Length..], out int founders)) StartingColonists = Math.Clamp(founders, 1, 20_000); // dev: crowd benches
        }
        if (!s_devArgsDone) ReadWorldArgs();
    }

    internal static string? Arg(string name)
    {
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg == name) return "";
            if (arg.StartsWith(name + "=")) return arg[(name.Length + 1)..];
        }
        return null;
    }

    private void HandleDevArgs(double delta)
    {
        _frames++;
        if (_frames == 1)
        {
            _firstFrameMs = Time.GetTicksMsec();
            if (int.TryParse(Arg("--level"), out int level)) _world.ViewLevel = level;
            if (Arg("--test-menu") != null) _ui.OpenWindow("tests");
            if (Arg("--work-menu") != null) _ui.OpenWindow("work");
            // --float=ID,...: those bar windows open popped out (before --open, which then fills the slot beside them).
            if (Arg("--float") is { Length: > 0 } floats) foreach (var id in floats.Split(',')) _ui.PopOut(id);
            if (Arg("--close-windows") != null && UI.GlyphManager.Instance is { } glyphs) foreach (var w in glyphs.Windows) if (w.IsShown) w.Close(); // a clear view whatever the saved layout
            if (Arg("--statue-sheet") is { Length: > 0 } sheetPath) _ = UI.TexArt.StatueSheet(this, sheetPath); // beasts' statues from every side, as one PNG
            if (Arg("--portrait-sheet") is { Length: > 0 } psPath) _ = UI.TexArt.PortraitSheet(this, psPath); // living animals' portraits from every side, as one PNG
            // --statue[=SPEC]: the dev window on its Statues tab (docs/design/culture.md, Statues), with choices (UI.Sandbox.Configure).
            if (Arg("--statue") is { } statueSpec)
            {
                UI.DevWindow.Tab = 1;
                UI.Sandbox.Configure(statueSpec);
                _ui.OpenWindow("dev");
                if (Arg("--statue-max") != null && _ui.Window("dev") is { } dev) { dev.Maximized = true; dev.Manager.Changed(); }
            }
            if (Arg("--open") is { Length: > 0 } open) foreach (var id in open.Split(',')) _ui.OpenWindow(id);
            if (Arg("--main-menu") is { } menuPage) _ui.ShowMenu(true, menuPage);
            if (Arg("--orders") != null) _ui.OpenOrders(); // the Orders window open
            if (Arg("--letters") is { } letters) _ui.Alerts?.Demo(letters == "open"); // a letter of each kind in the alert column (=open: the newest open)
            // --tree[=ITEM]: the production tree open (on that good).
            if (Arg("--tree") is { } treeItem && _ui.Window("production") is UI.ProductionWindow tree)
            {
                if (Colony.Core.Industry.Catalog.TryItem(treeItem, out var treeAt)) tree.ShowItem(treeAt);
                else _ui.OpenWindow("production");
                // --tree-hover=ITEM: that good as if under the mouse (its threads; screenshots can't hover).
                if (Arg("--tree-hover") is { } hoverItem && Colony.Core.Industry.Catalog.TryItem(hoverItem, out var hoverAt)) tree.HoverItem(hoverAt);
            }
            // --art-gallery[=cards]: every good's icon at once, animated, over everything (the tree's, or the cards' art).
            if (Arg("--art-gallery") is { } gallery)
            {
                var layer = new CanvasLayer { Layer = 120 };
                layer.AddChild(new UI.ArtGallery(gallery));
                AddChild(layer);
            }
            // --portraits[=FROM-TO | ID,ID...]: the animals' ASCII portraits (as Inspect shows them) in a grid, over everything.
            if (int.TryParse(Arg("--portrait-turn"), out int portraitTurn)) UI.PortraitGallery.Step = portraitTurn;
            if (Arg("--portraits") is { } portraits)
            {
                var layer = new CanvasLayer { Layer = 120 };
                layer.AddChild(new UI.PortraitGallery(portraits));
                AddChild(layer);
            }
            // --faces[=look[:count[:from]]]: colonists' portraits of a look (as Inspect shows them) in a grid, over everything
            // (looks: dwarves, aliens, kaijin, homunculi, pips, kani, reference); --faces-turns: each from three turns;
            // --faces-out=DIR: each portrait saved there as a PNG too.
            if (Arg("--faces") is { } faces)
            {
                var layer = new CanvasLayer { Layer = 120 };
                layer.AddChild(new UI.FaceGallery(faces, Arg("--faces-turns") != null, Arg("--faces-out")));
                AddChild(layer);
            }
            // --inspect-colonist[=N]: the Nth colonist in Inspect (its face, its state).
            if (Arg("--inspect-colonist") is { } inspectWho)
            {
                int n = int.TryParse(inspectWho, out int iw) ? iw : 0;
                if (_sim.Colonists.Where(x => !x.IsMachine).Skip(n).FirstOrDefault() is { } who)
                {
                    Selection.Select(new PickColonist(who));
                    if (Arg("--inspect-max") != null && _ui.Window("inspect") is { } bigInspect) { bigInspect.Maximized = true; bigInspect.Manager.Changed(); }
                    if (Arg("--inspect-tab") is { Length: > 0 } tab && _ui.Window("inspect") is UI.InspectorWindow tabbed) tabbed.ColonistTab = tab; // info, health, mood, social, gear, skills, story
                    _ui.OpenWindow("inspect");
                }
            }
            // UI checks: a tool in hand (--tool=Dig, --tool=Edge, ...) and the mouse parked on the screen (for the hover card).
            if (Arg("--tool") is { Length: > 0 } toolName && Enum.TryParse<DesignationTool.ToolMode>(toolName, true, out var toolMode))
            {
                if (toolMode == DesignationTool.ToolMode.Edge) Tool.SelectWall(Colony.Core.Orders.StructureKind.EdgeWall, 2);
                else Tool.SelectOrder(toolMode);
            }
            if (Arg("--mouse-late") == null) ParkMouse(); // --mouse-late: at the first measured frame (hover transitions, --shot-every)
            if (Arg("--tip") is { Length: > 0 } tip) UI.GlyphStatus.Tip = tip.Replace("\\n", "\n"); // the tooltip box, at the mouse
            if (int.TryParse(Arg("--play-as"), out int playAs)) PlayAs(playAs);
            if (Arg("--dev") != null) Tool.Issue(new Colony.Core.Commands.SetDevMode(true, true)); // dev mode from the start
            if (int.TryParse(Arg("--race"), out int race)) // --race=1: play this colony as aliens (0 dwarves), for looking at a side
            {
                Tool.Issue(new Colony.Core.Commands.ChooseRace(race));
                _ui.Reskin();
            }
            if (Arg("--ui-selftest") != null) AddChild(new UiSelfTest(_ui));
            // World-editing flags apply once, to the first world (not again when the test menu reloads the scene).
            if (!s_devArgsDone)
            {
                s_devArgsDone = true;
                // The dev demos below edit the world, which must wait for the water to settle (normal play doesn't).
                if (new[] { "--dig-demo", "--stairs-demo", "--haul-demo", "--factory-demo", "--parts-demo", "--showroom", "--water-demo", "--homes-demo", "--storage-demo", "--house-demo", "--falls-demo", "--mist-demo", "--mine-demo", "--machines-demo", "--people-demo", "--conveyor-demo", "--folk-demo", "--guild-demo", "--gear-demo", "--figures-demo", "--city-demo", "--ticks" }.Any(a => Arg(a) != null))
                    _sim.WaitForWater();
                if (Arg("--dig-demo") is { } digDemo) DigDemo(digDemo);
                if (Arg("--stairs-demo") != null) StairsDemo();
                if (Arg("--haul-demo") != null) HaulDemo();
                if (Arg("--factory-demo") != null) FactoryDemo();
                if (Arg("--parts-demo") != null) PartsDemo();
                if (Arg("--showroom") is { } showroom) ShowroomDemo(showroom);
                if (Arg("--build-menu") is { } menu) _ui.OpenBuild(menu);
                if (Arg("--water-demo") != null) WaterDemo();
                if (Arg("--homes-demo") != null) HomesDemo();
                if (Arg("--storage-demo") is { } storageDemo) StorageDemo(storageDemo);
                if (Arg("--house-demo") is { } houseDemo) HouseDemo(houseDemo);
                if (Arg("--falls-demo") != null) FallsDemo();
                if (Arg("--mist-demo") != null) MistDemo();
                if (Arg("--trade-demo") != null) TradeDemo();
                if (Arg("--mine-demo") is { } mineDemo) MineDemo(mineDemo);
                if (Arg("--machines-demo") != null) MachinesDemo();
                if (Arg("--people-demo") != null) PeopleDemo();
                if (Arg("--conveyor-demo") != null) ConveyorDemo();
                if (Arg("--folk-demo") is { } folkDemo) FolkDemo(folkDemo);
                if (Arg("--guild-demo") != null) GuildDemo();
                if (Arg("--gear-demo") != null) GearDemo(Arg("--gear-live") != null);
                if (Arg("--figures-demo") is { } figures) FiguresDemo(int.TryParse(figures, out int fn) ? fn : 8);
                if (Arg("--city-demo") is { } cityDemo) CityDemo(cityDemo == "big");
                // --demo=ID[,ID...]: runs demos as the menus do (ids as in Main.Demos, e.g. people, mine:deep).
                if (Arg("--demo") is { Length: > 0 } demoIds)
                    foreach (var id in demoIds.Split(','))
                    {
                        bool known = Demos.Any(d => d.Id == id);
                        GD.Print($"[demo] {id}: {(!known ? "no such demo" : CanRunDemo(id) ? "running" : "can't run here")}");
                        if (known) RunDemo(id);
                    }
                if (Arg("--no-evict") != null) _sim.EvictInterval = int.MaxValue; // dev: chunks keep their tiles (compare)
                if (int.TryParse(Arg("--ticks"), out int ticks))
                    for (int i = 0; i < ticks; i++) _sim.Step();
                // --dress-lineup[=nobles]: the champions in a row, each in the next stage of dress (or all dressed, five nobles in capes), paused and framed (--lineup-zoom, --lineup-yaw, --lineup-pitch).
                if (Arg("--dress-lineup") is { } lineup)
                {
                    var row = Colony.Core.Agents.Dress.StageDemo(_sim, Player, lineup == "nobles");
                    _paused = true;
                    _rig.Focus(SimSpace.TileCenter(row.Offset(_sim.Colonists.Count(x => x.Faction == Player && !x.IsFolk) - 1, 0, 0)), float.TryParse(Arg("--lineup-zoom"), out float lz) ? lz : 9f, yaw: float.TryParse(Arg("--lineup-yaw"), out float lyaw) ? lyaw : 180f, pitch: float.TryParse(Arg("--lineup-pitch"), out float lp) ? -lp : -35f);
                }
                if (_stairsDemoAt is { } s) _rig.Focus(SimSpace.TileCenter(s), float.TryParse(Arg("--demo-zoom"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float dz) ? dz : 12f, yaw: 200f, pitch: -55f);
                NetDevArgs(); // --host, --join (a join reloads the scene onto the host's world)
                // --test=NAME [--test-watch]: run the first test whose name contains NAME and open its world.
                if (Arg("--test") is { Length: > 0 } testName)
                {
                    var test = TestRunner.Discover().FirstOrDefault(c => c.FullName.Contains(testName, StringComparison.OrdinalIgnoreCase));
                    if (test == null) GD.PrintErr($"No test matches '{testName}'");
                    else
                    {
                        var result = TestRunner.RunNow(test, Arg("--test-watch") != null);
                        GD.Print($"Test {test.FullName}: {result.Message} ({result.Ms:0} ms)");
                        if (result.Sim != null)
                        {
                            ShowTestWorld(result);
                            _frames = 0; // this scene is going; the next one runs the bench flags
                            return;
                        }
                    }
                }
            }
            float benchYaw = float.TryParse(Arg("--yaw"), System.Globalization.CultureInfo.InvariantCulture, out float by) ? by : 200f; // dev: compare turns
            float benchPitch = float.TryParse(Arg("--pitch"), System.Globalization.CultureInfo.InvariantCulture, out float bp) ? bp : -50f; // dev: low views
            if (float.TryParse(Arg("--zoom"), out float zoom)) _rig.Focus(_world.Center, zoom, yaw: benchYaw, pitch: benchPitch);
            else if (Arg("--pitch") != null) _rig.Focus(_rig.Position, pitch: benchPitch);
            if (Arg("--talk-shot") != null) TalkShot(); // (after --zoom: it frames the speaker)
            if (Arg("--no-flora") != null) _flora.Visible = false; // dev: what the trees cost
            if (Arg("--sky-found") != null && _sim.World.Sky is { } devSky) // dev: every sky island as if visited
                for (int k = 0; k < devSky.Count; k++) _sim.World.FindIsland(k);
            if (Arg("--look")?.Split(',') is [var lx, var ly] && int.TryParse(lx, out int lookX) && int.TryParse(ly, out int lookY))
                _rig.Focus(SimSpace.TileCenter(new TilePos(lookX, lookY, _sim.World.SurfaceLevel(lookX, lookY))), float.TryParse(Arg("--zoom"), out float lz) ? lz : 60f, yaw: benchYaw, pitch: -55f);
            else if (Arg("--look") is { } lookKeep && lookKeep.StartsWith("keep") && _sim.World.Sky is { Keeps.Count: > 0 } keepSky) // --look=keep[N]: the Nth ruined sky keep (its island found)
            {
                var keep = keepSky.Keeps[(int.TryParse(lookKeep[4..], out int kn) ? kn : 0) % keepSky.Keeps.Count];
                _sim.World.FindIsland(keep.Island);
                var loot = System.Linq.Enumerable.Where(_sim.Relics.All, r => r.Place == Colony.Core.Relics.RelicPlace.Ground && keep.Covers(r.Cell.X, r.Cell.Y));
                GD.Print($"[look] keep {keep.Name} of {keepSky.Keeps.Count} at {keep.Center} ({keep.W}x{keep.D}, gate side {keep.Side}); relics: {string.Join(", ", System.Linq.Enumerable.Select(loot, r => $"{r.Name} ({r.Rarity}) at {r.Cell}"))}");
                _rig.Focus(SimSpace.TileCenter(keep.Center), float.TryParse(Arg("--zoom"), out float kz) ? kz : 40f, yaw: benchYaw, pitch: benchPitch);
            }
            else if (Arg("--look") is { } lookVine && lookVine.StartsWith("vine") && _sim.World.Sky is { Vines.Count: > 0 } vineSky) // --look=vine[N]: the Nth vine, part way up
            {
                var v = vineSky.Vines[(int.TryParse(lookVine[4..], out int vn) ? vn : 0) % vineSky.Vines.Count];
                GD.Print($"[look] vine at {v.X},{v.Y} from {v.Bottom} to {v.Top}");
                _rig.Focus(SimSpace.TileCenter(new TilePos(v.X, v.Y, (v.Bottom + v.Top) / 2)), float.TryParse(Arg("--zoom"), out float vz) ? vz : 30f, yaw: benchYaw, pitch: float.TryParse(Arg("--pitch"), out float vp) ? vp : -20f);
            }
            else if (Arg("--look") is { } lookIsland && lookIsland.StartsWith("island") && _sim.World.Sky is { Vines.Count: > 0 } islandSky) // --look=island[N]: on the island the Nth vine hangs from
            {
                var v = islandSky.Vines[(int.TryParse(lookIsland[6..], out int iv) ? iv : 0) % islandSky.Vines.Count];
                TilePos? on = null;
                for (int r = 0; r < 40 && on == null; r++)
                for (int dy = -r; dy <= r && on == null; dy++)
                for (int dx = -r; dx <= r && on == null; dx++)
                    if (islandSky.TopAt(v.X + dx, v.Y + dy) is int top and >= 0) on = new TilePos(v.X + dx, v.Y + dy, top + 1);
                if (on is { } at)
                {
                    _rig.Focus(SimSpace.TileCenter(at), float.TryParse(Arg("--zoom"), out float iz) ? iz : 30f, yaw: benchYaw, pitch: benchPitch);
                    // The pivot should stay up on the island (it used to sink to the land below, and orbit round that): printed a moment later.
                    GD.Print($"[look] island at {at}");
                    GetTree().CreateTimer(0.6).Timeout += () => GD.Print($"[look] island top {at.Z}, pivot settled at {_rig.Position.Y:0.0} (ground below {_sim.World.SurfaceLevel(at.X, at.Y)})");
                }
            }
            else if (Arg("--look") is { } lookRoam && lookRoam.StartsWith("roamer")) // --look=roamer[N]: the Nth nearest roaming group not out (once they roam)
            {
                int n = int.TryParse(lookRoam[6..], out int rn) ? rn : 0;
                if (_sim.Wildlife.Roamers.Count == 0) _sim.Step(); // (they roam from the first tick)
                var from = _sim.Colonists.Count > 0 ? _sim.Colonists[0].Position : new TilePos(_sim.World.Width / 2, _sim.World.Depth / 2, 0);
                var groups = System.Linq.Enumerable.ToList(System.Linq.Enumerable.OrderBy(System.Linq.Enumerable.Where(_sim.Wildlife.Roamers, r => !r.Out && r.Count > 1 && r.Kind.Size != Colony.Core.Nature.AnimalSize.Small),
                    r => System.Math.Max(System.Math.Abs(r.X - from.X), System.Math.Abs(r.Y - from.Y))));
                if (groups.Count > 0)
                {
                    var g = groups[n % groups.Count];
                    GD.Print($"[look] {g.Count} {g.Kind.Plural} roaming at {g.X},{g.Y}");
                    _rig.Focus(SimSpace.TileCenter(new TilePos(g.X, g.Y, _sim.World.GroundLevel(g.X, g.Y) + 1)), float.TryParse(Arg("--zoom"), out float rz) ? rz : 24f, yaw: benchYaw, pitch: float.TryParse(Arg("--pitch"), out float rp) ? rp : -40f);
                }
            }
            else if (Arg("--look") is { } lookSite && lookSite.StartsWith("site")) // --look=site[N]: the Nth civilization site's heart
            {
                int n = int.TryParse(lookSite[4..], out int sn) ? sn : 0;
                var sites = System.Linq.Enumerable.ToList(System.Linq.Enumerable.SelectMany(_sim.Civs.All, c => c.Sites));
                if (sites.Count > 0 && sites[n % sites.Count] is { } site)
                {
                    var at = site.Heart(_sim) is { } heart ? System.Linq.Enumerable.First(heart.Cells) : site.Center;
                    GD.Print($"[look] site {site.Name} at {at}");
                    _rig.Focus(SimSpace.TileCenter(at), float.TryParse(Arg("--zoom"), out float sz) ? sz : 30f, yaw: benchYaw, pitch: float.TryParse(Arg("--pitch"), out float sp) ? sp : -45f);
                }
            }
            else if (Arg("--look") is { } lookRoom && lookRoom.StartsWith("room:")) // --look=room:KIND[:N]: the Nth civilization monument of a kind
            {
                var parts = lookRoom.Split(':');
                int n = parts.Length > 2 && int.TryParse(parts[2], out int rn) ? rn : 0;
                var rooms = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Where(_sim.Rooms.All, r => r.Type.Id == parts[1] && _sim.Factions[r.Faction].IsCiv));
                if (rooms.Count > 0 && rooms[n % rooms.Count] is { } room)
                {
                    var at = System.Linq.Enumerable.First(room.Cells);
                    GD.Print($"[look] {room.Name} ({room.Type.Id}) at {at}, {rooms.Count} of its kind");
                    _rig.Focus(SimSpace.TileCenter(at), float.TryParse(Arg("--zoom"), out float rz) ? rz : 30f, yaw: benchYaw, pitch: float.TryParse(Arg("--pitch"), out float rp) ? rp : -45f);
                }
            }
            else if (Arg("--look") is { } lookSea && lookSea.StartsWith("sea")) // --look=sea[=DEPTH]: the nearest water this deep (default 16), cut under its surface
                LookSea(int.TryParse(lookSea.Split('=').Last(), out int seaDepth) ? seaDepth : 16, benchYaw);
            if (Arg("--relics") != null) RelicsDemo(benchYaw, frame: Arg("--look") == null); // dev: one relic of each rarity
            if (Arg("--reveal-all") != null) _sim.World.SetShowAll(true); // dev: caverns and sky islands drawn as they are
            _benchActive = Arg("--screenshot") != null || Arg("--bench") != null;
            if (Arg("--clean-shot") != null) _ui.HideWindowsForShot(); // the world without the windows over it
        }
        if (!_benchActive) return;

        if (_meshedAtMs == 0)
        {
            if (ViewBuilt()) // and the far blocks (play has them)
            {
                _meshedAtMs = Time.GetTicksMsec();
                if (Arg("--sim-profile") != null) _sim.Profile = new Colony.Core.TickProfile(); // where the sim's ticks go, printed per zoom
                _maxSimMs = 0;
                _waterView.MeshMs = _waterView.CapMs = 0;
                _waterView.Frames = _waterView.SectionsBuilt = 0;
                _simMsTotal = 0;
            }
            return;
        }
        if (Arg("--level-sweep") is { } sweep) { LevelSweep(sweep, delta); return; }
        if (Arg("--bench-zooms") is { Length: > 0 } zooms) { ZoomSweep(zooms, delta); return; }
        if (Arg("--pan-sweep") is { Length: > 0 } pans) { PanSweep(pans, delta); return; }
        if (Arg("--zoom-ramp") is { Length: > 0 } ramp) { ZoomRamp(ramp, delta); return; }
        if (Arg("--orbit-check") != null) return; // OrbitCheck runs (and quits) instead

        _frameMs.Add(delta * 1000.0);
        if (_frameMs.Count == 1 && Arg("--mouse-late") != null) ParkMouse();
        // --shot-every=N: a frame every N of the measured ones too, PATH_01.png and on (motion, frame by frame).
        if (int.TryParse(Arg("--shot-every"), out int every) && every > 0 && _frameMs.Count % every == 0 && Arg("--screenshot") is { Length: > 0 } seq)
            GetViewport().GetTexture().GetImage().SavePng($"{System.IO.Path.ChangeExtension(seq, null)}_{_frameMs.Count / every:00}.png");
        if (_frameMs.Count < BenchFrames) return;

        _frameMs.Sort();
        double avg = 0;
        foreach (var f in _frameMs) avg += f;
        avg /= _frameMs.Count;
        GD.Print($"[bench] world {WorldWidth}x{WorldDepth}x{WorldHeight}: {_sim.StartupReport}");
        GD.Print($"[bench] fully meshed {_meshedAtMs - _startMs} ms after start; {_world.SectionCount} sections, {_world.VisibleQuads} quads " +
                 $"(main thread: snapshots {_world.SnapshotMs:0} ms, uploads {_world.UploadMs:0} ms; workers: meshing {_world.WorkerMs:0} ms; first frame at {_firstFrameMs - _startMs} ms)");
        GD.Print($"[bench] frame ms over {BenchFrames} frames: avg {avg:0.00}, p95 {_frameMs[(int)(_frameMs.Count * 0.95)]:0.00}, max {_frameMs[^1]:0.00}; max sim step batch {_maxSimMs:0.00} ms");
        int wf = Math.Max(1, _waterView.Frames);
        GD.Print($"[bench] per frame: sim {_simMsTotal / _frameMs.Count:0.00} ms, water meshing {_waterView.MeshMs / wf:0.00} ms ({_waterView.SectionsBuilt} sections built, backlog {_waterView.Backlog}), water cap {_waterView.CapMs / wf:0.00} ms; world view {_world.SnapshotMs:0} ms snapshots total");
        if (GlyphManager.Instance is { } gm && gm.TickMs.Count > 0) GD.Print("[bench] worst UI window updates (ms): " + string.Join(", ", gm.TickMs.Select(kv => $"{kv.Key} {kv.Value:0.00}")));
        GD.Print($"[bench] draw calls {Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)}, " +
                 $"video mem {Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576:0} MB, " +
                 $"static mem {OS.GetStaticMemoryUsage() / 1048576} MB, managed {System.GC.GetTotalMemory(false) / 1048576} MB, process {System.Environment.WorkingSet / 1048576} MB");
        // Where the draw calls come from: visible geometry instances per view (each costs a draw per pass that sees it).
        var counts = new List<string>();
        foreach (var child in GetChildren())
            if (child is Node3D n3 && CountDrawables(n3) is var k and > 0) counts.Add($"{n3.Name} {k}");
        GD.Print("[bench] visible instances: " + string.Join(", ", counts) +
                 (_renderer != null ? $"; art {_renderer.ArtSize.X}x{_renderer.ArtSize.Y}, {_renderer.TexelWorld:0.00} tiles/texel, pixel {_renderer.PixelScreen:0.0} px" : "") +
                 $"; far view {(_world.FarView ? "on" : "off")}, {_world.FarProgress.Built}/{_world.FarProgress.Total} blocks, sampling {_world.FarSampleMs:0} ms total; {_world.FarSummary()}");

        if (Arg("--screenshot") is { Length: > 0 } path)
        {
            GetViewport().GetTexture().GetImage().SavePng(path);
            GD.Print($"Saved screenshot to {path}");
        }
        _benchActive = false; // Quit takes effect a few frames later
        GetTree().Quit();
    }

    private int _sweepIndex = -1, _sweepFrame;
    private readonly List<double> _sweepMs = new();
    private long _sweepDraws, _sweepPrims;
    private double _sweepGpu, _sweepCpu, _sweepSim, _sweepSimMax;

    /// <summary>GPU ms of the last frame's art pass (the world) and the render setup CPU ms (the bench's split of a frame).</summary>
    private (double Gpu, double Cpu) FrameSplit()
    {
        double gpu = 0;
        if (_renderer?.ArtViewport is { } art)
        {
            var rid = art.GetViewportRid();
            RenderingServer.ViewportSetMeasureRenderTime(rid, true);
            gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid);
        }
        return (gpu, RenderingServer.GetFrameSetupTimeCpu());
    }

    /// <summary>
    /// --bench-zooms=8,30,120,...: after the world is built, steps the camera through rig distances (40 frames to settle,
    /// 90 measured each) and prints frame time, draws, primitives and the renderer's state per zoom, then quits.
    /// </summary>
    private int _levelSweepStep = -1, _levelSweepFrom;
    private readonly List<(int Level, double Frame, double World)> _levelSweep = new();
    private readonly List<double> _levelSweepRest = new();

    /// <summary>
    /// --level-sweep[=N] (with --bench): once the world is built, steps the view down a level every other frame, N levels
    /// (default 40), and prints each change's frame time, the world view's share of it, and the worst, then quits.
    /// </summary>
    private void LevelSweep(string arg, double delta)
    {
        int levels = int.TryParse(arg, out int n) && n > 0 ? n : 40;
        if (_levelSweepStep < 0) { _levelSweepStep = 0; _levelSweepFrom = _world.ViewLevel; if (Arg("--no-vsync") != null) { DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled); Engine.MaxFps = 0; } }
        else if (_levelSweepStep % 2 == 1) _levelSweep.Add((_world.ViewLevel, delta * 1000.0, _world.LevelMs)); // the frame that applied it
        else if (_levelSweepStep > 0) _levelSweepRest.Add(delta * 1000.0); // a frame with no change, for comparison
        if (_levelSweepStep / 2 >= levels || _world.ViewLevel <= 0)
        {
            var frames = _levelSweep.Select(s => s.Frame).OrderBy(f => f).ToArray();
            foreach (var s in _levelSweep) GD.Print($"[levels] {WorldInfo.Level(_sim, s.Level),5}: frame {s.Frame,6:0.0} ms, world view {s.World,6:0.0} ms");
            if (frames.Length > 0)
                GD.Print($"[levels] {frames.Length} level changes from {WorldInfo.Level(_sim, _levelSweepFrom)} on {WorldWidth}x{WorldDepth}x{WorldHeight}: " +
                         $"frame avg {frames.Average():0.0} ms, p95 {frames[(int)(frames.Length * 0.95)]:0.0}, max {frames[^1]:0.0}; world view avg {_levelSweep.Average(s => s.World):0.0} ms; frames between changes avg {(_levelSweepRest.Count > 0 ? _levelSweepRest.Average() : 0):0.0} ms");
            _benchActive = false;
            GetTree().Quit();
            return;
        }
        if (_levelSweepStep % 2 == 0) _world.ViewLevel--;
        _levelSweepStep++;
    }

    private void ZoomSweep(string list, double delta)
    {
        var zooms = list.Split(',').Select(z => z == "max" ? _rig.MaxDistance : float.Parse(z, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        if (_sweepIndex < 0 && Arg("--no-vsync") != null) { DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled); Engine.MaxFps = 0; } // real frame times
        if (_breakdown != null)
        {
            if (!_breakdown.MoveNext()) { _breakdown = null; _sweepFrame = 131; }
            return;
        }
        if (_sweepIndex < 0 || _sweepFrame >= 130)
        {
            if (_sweepIndex >= 0 && _sweepFrame == 130)
            {
                _sweepMs.Sort();
                double avg = _sweepMs.Average();
                string look = _renderer != null
                    ? $"art {_renderer.ArtSize.X}x{_renderer.ArtSize.Y}, {_renderer.TexelWorld:0.00} t/px, far {(_world.FarView ? "on" : "off")}, ascii {_renderer.AsciiAmount * 100:0}%"
                    : "classic";
                GD.Print($"[zoom] {zooms[_sweepIndex],5:0} tiles: avg {avg,6:0.00} ms, p95 {_sweepMs[(int)(_sweepMs.Count * 0.95)],6:0.00}, max {_sweepMs[^1],6:0.00}; " +
                         $"sim {_sweepSim / _sweepMs.Count:0.00} ms (max {_sweepSimMax:0.0}), world GPU {_sweepGpu / _sweepMs.Count:0.00} ms, render CPU {_sweepCpu / _sweepMs.Count:0.00} ms; draws {_sweepDraws / _sweepMs.Count}, prims {_sweepPrims / _sweepMs.Count / 1000}k; {look}; shadow dist {_sun.DirectionalShadowMaxDistance:0} ({(_sun.ShadowEnabled ? "on" : "off")})");
                if (_sim.Profile is { } prof) { GD.Print("[sim] " + prof.Report() + $"; water: {_sim.Water.Timings}, {_sim.Water.AwakeChunks} awake, {_sim.Water.FrozenAwake} frozen"); prof.Clear(); }
                if (Arg("--ids-check") != null && _renderer != null) GD.Print("[ids] " + _renderer.CompareIds());
                if (Arg("--tree-count") != null) { var (n, tris) = _flora.FullTreesNear(_rig.Camera.GlobalPosition); GD.Print($"[trees] {n} full trees in range, {tris / 1000}k LOD-0 triangles"); }
                if (Arg("--bench-breakdown") != null) { _breakdown = BreakdownSteps(); return; }
            }
            _sweepIndex++;
            _sweepFrame = 0;
            _sweepMs.Clear();
            _sweepDraws = _sweepPrims = 0;
            _sweepGpu = _sweepCpu = _sweepSim = _sweepSimMax = 0;
            if (_sweepIndex >= zooms.Length) { GD.Print(MemLine()); _benchActive = false; GetTree().Quit(); return; }
            _rig.Focus(_rig.Position, zooms[_sweepIndex]);
            return;
        }
        _sweepFrame++;
        if (_sweepFrame <= 40) return;
        _sweepMs.Add(delta * 1000.0);
        _sweepDraws += (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
        _sweepPrims += (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame);
        var (g, c) = FrameSplit();
        _sweepGpu += g; _sweepCpu += c; _sweepSim += _simMsThisFrame; _sweepSimMax = Math.Max(_sweepSimMax, _simMsThisFrame);
    }

    private int _panIndex = -1, _panFrame;
    private readonly List<double> _panMs = new();
    private double _panSnap, _panUpload, _panFar, _panSim, _panTime;

    /// <summary>
    /// --pan-sweep=60,250,...: after the world is built, per rig distance ("max": all the way out) holds still 40 frames over the
    /// map's middle, then pans 5 seconds at a held pan key's speed for that zoom, circling the middle (never off the map), and prints frame time and the world view's main-thread
    /// costs a frame (section snapshots, uploads, far sampling), then quits: the frames play feels, which a still sweep misses.
    /// </summary>
    private void PanSweep(string list, double delta)
    {
        var zooms = list.Split(',').Select(z => z == "max" ? _rig.MaxDistance : float.Parse(z, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        const int Settle = 40;
        const double Seconds = 5;
        if (_panIndex < 0 && Arg("--no-vsync") != null) { DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled); Engine.MaxFps = 0; }
        if (_panIndex < 0 || _panTime >= Seconds * 1000)
        {
            if (_panIndex >= 0)
            {
                _panMs.Sort();
                int n = _panMs.Count, over = _panMs.Count(m => m > 1000.0 / 120);
                GD.Print($"[pan] {zooms[_panIndex],5:0} tiles: avg {_panMs.Average(),6:0.00} ms, p95 {_panMs[(int)(n * 0.95)],6:0.00}, max {_panMs[^1],6:0.00}, " +
                         $"{over * 100 / n}% over 8.3 ms; a frame: snapshots {_panSnap / n:0.00} ms, uploads {_panUpload / n:0.00}, far sampling {_panFar / n:0.00}, sim {_panSim / n:0.00}; far {(_world.FarView ? "on" : "off")}; chunks evicted {_sim.World.EvictedChunks}, regenerated {_sim.World.Restores}, nav packed {_sim.Connectivity.PackedChunks}, water packed {_sim.Water.PackedBlocks}");
            }
            _panIndex++;
            _panFrame = 0;
            _panMs.Clear();
            _panSnap = _panUpload = _panFar = _panSim = _panTime = 0;
            if (_panIndex >= zooms.Length) { GD.Print(MemLine()); _benchActive = false; GetTree().Quit(); return; }
            // every zoom starts over the map's middle and circles it, so no pan runs off the edge into the void
            var w = _sim.World;
            _panCentre = new Vector3(w.Width / 2f, _rig.Position.Y, w.Depth / 2f);
            _panAngle = 0;
            _rig.Focus(_panCentre + PanOffset(zooms[_panIndex]), zooms[_panIndex]);
            return;
        }
        _panFrame++;
        if (_panFrame <= Settle) return;
        if (_panFrame == Settle + 1) { _panSnapAt = _world.SnapshotMs; _panUploadAt = _world.UploadMs; _panFarAt = _world.FarSampleMs; }
        else
        {
            _panMs.Add(delta * 1000.0);
            _panTime += delta * 1000.0;
            _panSim += _simMsThisFrame;
        }
        _panSnap = _world.SnapshotMs - _panSnapAt; _panUpload = _world.UploadMs - _panUploadAt; _panFar = _world.FarSampleMs - _panFarAt;
        float speed = float.TryParse(Arg("--pan-speed"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float ps) ? ps : 1f; // a multiple of the pan key's pace
        _panAngle += _rig.PanSpeed * speed * (float)delta * (zooms[_panIndex] / 70f) / PanRadius(zooms[_panIndex]); // the pan key's pace along the circle
        _rig.Position = _panCentre + PanOffset(zooms[_panIndex]);
    }
    private double _panSnapAt, _panUploadAt, _panFarAt;

    private int _rampFrame;
    private double _rampTime;
    private readonly List<double> _rampMs = new();

    /// <summary>
    /// --zoom-ramp=SECONDS: after the world is built, over the map's middle, zooms smoothly from close (30) all the way out
    /// and back in, SECONDS each way (as a held wheel does, a steady factor a frame), and prints frame times and the frames
    /// over 8.3 ms with what took them: every far level of detail comes and goes on the way, which a still sweep never sees.
    /// </summary>
    private void ZoomRamp(string arg, double delta)
    {
        double seconds = double.Parse(arg, System.Globalization.CultureInfo.InvariantCulture);
        if (_rampFrame++ == 0)
        {
            if (Arg("--no-vsync") != null) { DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled); Engine.MaxFps = 0; }
            var w = _sim.World;
            _rig.Focus(new Vector3(w.Width / 2f, _rig.Position.Y, w.Depth / 2f), 30f);
            return;
        }
        if (_rampFrame < 40) return; // settle close in
        _rampTime += delta;
        _rampMs.Add(delta * 1000.0);
        double t = _rampTime / seconds; // 0..1 out, 1..2 back in
        float lo = MathF.Log(30f), hi = MathF.Log(_rig.MaxDistance);
        float k = (float)(t < 1 ? t : 2 - t);
        _rig.Focus(_rig.Position, MathF.Exp(lo + (hi - lo) * Math.Clamp(k, 0f, 1f)));
        if (delta * 1000.0 > 1000.0 / 120 && _rampTime > 0.1)
            GD.Print($"[ramp] {delta * 1000.0:0.0} ms at zoom {MathF.Exp(lo + (hi - lo) * Math.Clamp(k, 0f, 1f)):0} ({(t < 1 ? "out" : "in")})");
        if (t < 2) return;
        _rampMs.Sort();
        int n = _rampMs.Count, over = _rampMs.Count(m => m > 1000.0 / 120);
        GD.Print($"[ramp] {seconds:0.#} s each way: avg {_rampMs.Average():0.00} ms, p95 {_rampMs[(int)(n * 0.95)]:0.00}, p99 {_rampMs[(int)(n * 0.99)]:0.00}, max {_rampMs[^1]:0.00}, {over} of {n} frames over 8.3 ms");
        GD.Print(MemLine());
        _benchActive = false;
        GetTree().Quit();
    }
    /// <summary>What the process holds: its working set, the managed heap (live and committed) and Godot's own allocations.</summary>
    private static string MemLine()
    {
        var gc = System.GC.GetGCMemoryInfo();
        return $"[mem] process {System.Environment.WorkingSet / 1048576} MB, private {System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64 / 1048576} MB; managed live {System.GC.GetTotalMemory(false) / 1048576} MB, heap {gc.HeapSizeBytes / 1048576} MB, committed {gc.TotalCommittedBytes / 1048576} MB, fragmented {gc.FragmentedBytes / 1048576} MB; Godot static {OS.GetStaticMemoryUsage() / 1048576} MB, video {Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576:0} MB";
    }
    private Vector3 _panCentre;
    private float _panAngle;
    private float PanRadius(float zoom) => Mathf.Clamp(zoom * 0.5f, 24f, Math.Min(_sim.World.Width, _sim.World.Depth) * 0.25f);
    private Vector3 PanOffset(float zoom) { float r = PanRadius(zoom); return new Vector3(Mathf.Cos(_panAngle) * r, 0, Mathf.Sin(_panAngle) * r); }

    // --bench-breakdown: after each zoom of the sweep, hides each view (and then the sun's shadows) in turn and prints what the
    // frame costs without it: where the draws, primitives and milliseconds go.
    private IEnumerator<bool>? _breakdown;

    private IEnumerator<bool> BreakdownSteps()
    {
        var parts = new List<(string Name, Action<bool> Show)>();
        foreach (var child in GetChildren())
            if (child is Node3D n3 && n3 != _rig && n3.Visible && CountDrawables(n3) > 0) parts.Add((n3.Name, v => n3.Visible = v));
        parts.Add(("sun shadows", v => _sun.ShadowEnabled = v));
        var line = new System.Text.StringBuilder("[parts] without:");
        foreach (var (name, show) in parts)
        {
            show(false);
            for (int i = 0; i < 12; i++) yield return true;
            double ms = 0, gpu = 0; long draws = 0, prims = 0;
            const int N = 30;
            for (int i = 0; i < N; i++)
            {
                ms += GetProcessDeltaTime() * 1000.0;
                gpu += FrameSplit().Gpu;
                draws += (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
                prims += (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame);
                yield return true;
            }
            show(true);
            line.Append($" {name} {ms / N:0.00} ms (gpu {gpu / N:0.00}) {draws / N} draws {prims / N / 1000}k;");
        }
        GD.Print(line.ToString());
    }

    private int _orbitFrame = -1;
    private float _orbitLast, _orbitWorst;

    /// <summary>
    /// --orbit-check: half way into the top-down map view, turns 2° a frame for 400 frames like a steady mouse drag and prints
    /// the biggest change of the shown turn in one frame (a jolt; a steady turn glides a few degrees a frame), then quits.
    /// </summary>
    private void OrbitCheck()
    {
        if (Arg("--orbit-check") == null || _meshedAtMs == 0) return;
        if (_orbitFrame < 0) { _rig.Focus(_rig.Position, Mathf.Sqrt(_rig.TopDownFrom * _rig.TopDownAt)); _orbitFrame = 0; _orbitLast = _rig.ShownYawDegrees; return; }
        _rig.DevTurn(2f);
        float shown = _rig.ShownYawDegrees;
        if (++_orbitFrame > 5) _orbitWorst = Mathf.Max(_orbitWorst, Mathf.Abs(Mathf.Wrap(shown - _orbitLast, -180f, 180f)));
        _orbitLast = shown;
        if (_orbitFrame < 400) return;
        GD.Print($"[orbit] top-down {_rig.TopDown:0.00}: worst turn in one frame {_orbitWorst:0.0}°");
        GetTree().Quit();
    }

    private int _gc0, _gc1, _gc2;
    private (double Snap, double Up, double Far, double Water) _stWorld;
    private double _sweepSeen;

    /// <summary>
    /// --stutter-log: prints every frame over 50 ms (or --stutter-log=MS) with what ran in the previous frame (sim ticks, the material sweep,
    /// garbage collections), to find hitches that only show in play.
    /// </summary>
    private void StutterLog(double delta)
    {
        if (Arg("--stutter-log") == null) return;
        int g0 = System.GC.CollectionCount(0), g1 = System.GC.CollectionCount(1), g2 = System.GC.CollectionCount(2);
        bool swept = GameLooks.LastSweepMs != _sweepSeen;
        if (delta > (double.TryParse(Arg("--stutter-log"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double over) ? over : 50) / 1000.0)
            GD.Print($"[stutter] {delta * 1000:0} ms frame at tick {_sim.Tick}: sim {_simMsThisFrame:0.0} ms, " +
                     $"sweep {(swept ? $"{GameLooks.LastSweepMs:0.0} ms" : "-")}, GC {g0 - _gc0}/{g1 - _gc1}/{g2 - _gc2} (gen0/1/2), " +
                     $"world queue {_world.PendingSections}, far {(_world.FarView ? "on" : "off")}; world view: snapshots {_world.SnapshotMs - _stWorld.Snap:0.0} ms, uploads {_world.UploadMs - _stWorld.Up:0.0}, far sampling {_world.FarSampleMs - _stWorld.Far:0.0}; water {_waterView.MeshMs + _waterView.CapMs - _stWorld.Water:0.0} ms; GPU {FrameSplit().Gpu:0.0} ms; process {Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000:0.0} ms, views:" + ViewTimes());
        else if (swept && GameLooks.LastSweepMs > 5)
            GD.Print($"[stutter] sweep {GameLooks.LastSweepMs:0.0} ms (frame {delta * 1000:0} ms)");
        _sweepSeen = GameLooks.LastSweepMs;
        (_gc0, _gc1, _gc2) = (g0, g1, g2);
        Array.Copy(FrameTimes.Ms, _stViews, _stViews.Length);
        Array.Copy(_world.PartMs, _stParts, _stParts.Length);
        _stWorld = (_world.SnapshotMs, _world.UploadMs, _world.FarSampleMs, _waterView.MeshMs + _waterView.CapMs);
    }
    private readonly double[] _stViews = new double[FrameTimes.Names.Length];
    private readonly double[] _stParts = new double[WorldView.PartNames.Length];
    /// <summary>Each view's _Process ms since the last call, those over 1 ms (for the stutter log).</summary>
    private string ViewTimes()
    {
        var s = new System.Text.StringBuilder();
        for (int i = 0; i < _stViews.Length; i++)
        {
            double ms = FrameTimes.Ms[i] - _stViews[i];
            if (ms >= 1) s.Append($" {FrameTimes.Names[i]} {ms:0.0}");
        }
        s.Append(" (world:");
        for (int i = 0; i < _stParts.Length; i++)
        {
            double ms = _world.PartMs[i] - _stParts[i];
            if (ms >= 1) s.Append($" {WorldView.PartNames[i]} {ms:0.0}");
        }
        s.Append(')');
        return s.Length == 0 ? " -" : s.ToString();
    }

    /// <summary>Visible mesh / multimesh instances with something to draw under a node (bench diagnostics).</summary>
    private static int CountDrawables(Node3D root)
    {
        if (!root.Visible) return 0;
        int n = root switch
        {
            MeshInstance3D { Mesh: not null } => 1,
            MultiMeshInstance3D { Multimesh: { } mm } when mm.VisibleInstanceCount != 0 && mm.InstanceCount > 0 => 1,
            _ => 0,
        };
        foreach (var child in root.GetChildren())
            if (child is Node3D c) n += CountDrawables(c);
        return n;
    }

    /// <summary>Designates a room into the mountain's flank at the current level.</summary>
    private void DigDemo(string mode)
    {
        int z = _world.ViewLevel, cx = _sim.World.Width / 2, cy = _sim.World.Depth / 2;
        if (mode == "huge") // a huge box: stops at the order limit (a whole-map box once hung the game)
        {
            var c = _sim.Colonists[0].Position; // 240x240 round the colony, every level below it: past the limit
            GD.Print(_sim.Commands.Execute(new Colony.Core.Commands.DesignateBox(new TilePos(c.X - 120, c.Y - 120, 0), new TilePos(c.X + 120, c.Y + 120, c.Z - 1), Colony.Core.Orders.DesignationKind.Dig)));
        }
        else _sim.Designations.DesignateBox(new TilePos(cx - 6, cy - 4, z), new TilePos(cx + 6, cy + 4, z));
    }

    /// <summary>
    /// --mine-demo[=N]: a stair shaft from beside the colony down to N levels below zero (default 20; "deep": just over the
    /// bedrock; "cavern": into the nearest cavern; "lake": to just over the nearest cavern lake), and a gallery there
    /// (a cross of tunnels and a hall; none for a cavern), dug at once. Views that level, so its walls show the
    /// rock and what it holds, and the rock further in stays dark (fog of war).
    /// </summary>
    private void MineDemo(string arg)
    {
        var w = _sim.World;
        var c = _sim.Colonists[0].Position;
        int sx = c.X + 3, sy = c.Y + 3;
        int cavernFloor = -1;
        if (arg == "cavern" && w.Geology is { CavernLayers.Length: > 0 } geo)
        {
            // The nearest column over a roomy part of the first cavern layer: the shaft breaks into it.
            for (int r = 0; r < 400 && cavernFloor < 0; r += 2)
            for (int k = 0; k < 16 && cavernFloor < 0; k++)
            {
                int x = c.X + (int)(r * Math.Cos(k * Math.PI / 8)), y = c.Y + (int)(r * Math.Sin(k * Math.PI / 8));
                if (!w.InBounds(x, y, 0) || !geo.CavernSpan(x, y, 0, out int f, out int h) || h < 5 || !w.IsUnseen(x, y, f)) continue;
                (sx, sy, cavernFloor) = (x, y, f);
            }
        }
        else if (arg == "lake" && w.Geology is { CavernLakes.Length: > 0 } lg)
        {
            // The nearest cavern lake column with room over the water: the shaft stops just over it.
            long best = long.MaxValue;
            foreach (var l in lg.CavernLakes)
            {
                long d = (long)(l.X - c.X) * (l.X - c.X) + (long)(l.Y - c.Y) * (l.Y - c.Y);
                if (d >= best || w.Get(l.X, l.Y, l.Level + 1) != TileType.Air) continue;
                (best, sx, sy, cavernFloor) = (d, l.X, l.Y, l.Level + 1);
            }
        }
        int top = w.GroundLevel(sx, sy);
        int bottom = cavernFloor >= 0 ? cavernFloor : arg == "deep" && w.Geology is { } g ? g.BedrockTop(sx, sy) + 2
            : w.ZeroLevel - (int.TryParse(arg, out int n) ? n : 20);
        bottom = Math.Clamp(bottom, 2, top - 4);
        for (int z = top; z >= bottom; z--)
        {
            var p = new TilePos(sx, sy, z);
            _sim.Flora.Remove(p.Offset(0, 0, 1), out _);
            w.Set(p, z == top ? TileType.DownStair : z == bottom ? TileType.UpStair : TileType.UpDownStair);
        }
        void Open(int x, int y)
        {
            if (w.InBounds(x, y, bottom) && !w.IsBedrock(new TilePos(x, y, bottom)) && !(x == sx && y == sy)) w.Set(x, y, bottom, TileType.Air);
        }
        if (cavernFloor < 0) // a gallery (a cavern needs none: the shaft breaks into it)
        {
            for (int d = 1; d <= 26; d++) { Open(sx + d, sy); Open(sx - d, sy); Open(sx, sy + d); Open(sx, sy - d); }
            for (int y = sy + 8; y <= sy + 16; y++)
            for (int x = sx + 8; x <= sx + 16; x++) Open(x, y);
            for (int d = 1; d < 8; d++) Open(sx + 12, sy + d);
        }
        _sim.CheckSupport(new TilePos(sx, sy, bottom));
        var rocks = new System.Text.StringBuilder();
        for (int z = top; z >= 0; z -= 12) rocks.Append($" {z - w.ZeroLevel}:{w.RockAt(new TilePos(sx, sy, z))}");
        GD.Print($"[mine-demo] {(cavernFloor >= 0 ? $"into a cavern ({w.UnseenCells} cells still unseen); " : "")}shaft at {sx},{sy} from level {top - w.ZeroLevel} to {bottom - w.ZeroLevel} (zero is z {w.ZeroLevel}); rock down the shaft:{rocks}");
        _world.ViewLevel = bottom;
        float zoom = float.TryParse(Arg("--zoom"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float zf) ? zf : 34f;
        _rig.Focus(SimSpace.TileCenter(cavernFloor >= 0 ? new TilePos(sx, sy, bottom) : new TilePos(sx + 6, sy + 6, bottom)), zoom, yaw: 205f, pitch: -62f);
    }

    /// <summary>
    /// --people-demo: a levelled yard by the colony split by a ledge one level high (stone in two rows), stone to haul
    /// on one side and a stockpile on the other, and a block to dig: the colonists climb and drop over the ledge, carry
    /// and dig, framed close (<c>--people-zoom=N</c>, <c>--people-ticks=N</c> how long first). With <c>--shot-every</c>.
    /// </summary>
    private void PeopleDemo()
    {
        var c = _sim.Colonists.First(k => k.Faction == Player).Position;
        int g = c.Z - 1;
        for (int y = c.Y - 7; y <= c.Y + 7; y++)
        for (int x = c.X - 7; x <= c.X + 10; x++)
        {
            if (!_sim.World.InBounds(x, y, g)) continue;
            for (int z = g + 1; z <= g + 6 && z < _sim.World.Height; z++) { _sim.Flora.Remove(new TilePos(x, y, z), out _); _sim.World.Set(x, y, z, TileType.Air); }
            for (int z = g - 3; z <= g; z++) _sim.World.Set(x, y, z, z == g ? TileType.Grass : TileType.Soil);
            if (x == c.X + 2 || x == c.X + 3) _sim.World.Set(x, y, g + 1, TileType.Stone); // the ledge
        }
        for (int y = c.Y + 4; y <= c.Y + 5; y++)
        for (int x = c.X - 4; x <= c.X - 3; x++) _sim.World.Set(x, y, g + 1, TileType.Stone);
        _sim.Commands.Execute(new Colony.Core.Commands.DesignateBox(new TilePos(c.X - 4, c.Y + 4, g + 1), new TilePos(c.X - 3, c.Y + 5, g + 1), Colony.Core.Orders.DesignationKind.Dig));
        GD.Print("[people-demo] " + _sim.Commands.Execute(new Colony.Core.Commands.AddStockpile(new TilePos(c.X + 6, c.Y - 3, g), new TilePos(c.X + 9, c.Y + 3, g + 1))));
        for (int i = 0; i < 8; i++) _sim.Items.Drop(new TilePos(c.X - 2 - (i % 2), c.Y - 3 + i, g + 1), Colony.Core.Items.ItemType.Stone, 5);
        int ticks = int.TryParse(Arg("--people-ticks"), out int t) ? t : 300;
        for (int i = 0; i < ticks; i++) _sim.Step();
        _world.ViewLevel = g + 2;
        _rig.Focus(SimSpace.TileCenter(new TilePos(c.X + 2, c.Y, g + 1)), float.TryParse(Arg("--people-zoom"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z0) ? z0 : 9f,
            yaw: float.TryParse(Arg("--yaw"), System.Globalization.CultureInfo.InvariantCulture, out float yw) ? yw : 215f, pitch: -40f);
    }

    /// <summary>
    /// --machines-demo: an excavator and a power wagon beside the colony, a dig box for the one, rubble and a stockpile for
    /// the other (and charcoal to burn); runs a while and frames them close.
    /// </summary>
    private void MachinesDemo()
    {
        var c = _sim.Colonists[0].Position;
        int g = c.Z - 1;
        // Level a yard: ground at g, open above (plants on it go), so the machines have room.
        for (int y = c.Y - 8; y <= c.Y + 8; y++)
        for (int x = c.X - 2; x <= c.X + 16; x++)
        {
            if (!_sim.World.InBounds(x, y, g)) continue;
            for (int z = g + 1; z <= g + 6 && z < _sim.World.Height; z++) { _sim.Flora.Remove(new TilePos(x, y, z), out _); _sim.World.Set(x, y, z, TileType.Air); }
            for (int z = g - 3; z <= g; z++) _sim.World.Set(x, y, z, z == g ? TileType.Grass : TileType.Soil);
        }
        var ex = _sim.AddMachine(Colony.Core.Agents.MachineKind.Excavator, new TilePos(c.X + 2, c.Y - 4, g + 1));
        var wagon = _sim.AddMachine(Colony.Core.Agents.MachineKind.PowerWagon, new TilePos(c.X + 2, c.Y + 4, g + 1));
        _sim.Commands.Execute(new Colony.Core.Commands.DesignateBox(new TilePos(c.X + 6, c.Y - 7, g), new TilePos(c.X + 14, c.Y - 2, g - 2), Colony.Core.Orders.DesignationKind.Dig));
        GD.Print("[machines-demo] " + _sim.Commands.Execute(new Colony.Core.Commands.AddStockpile(new TilePos(c.X + 8, c.Y + 3, g), new TilePos(c.X + 14, c.Y + 7, g + 1))));
        for (int i = 0; i < 6; i++) _sim.Items.Drop(new TilePos(c.X + 3 + i, c.Y + 1, g + 1), Colony.Core.Items.ItemType.Stone, 20);
        _sim.Items.Drop(new TilePos(c.X - 1, c.Y + 6, g + 1), Colony.Core.Items.ItemType.Charcoal, 30);
        int ticks = int.TryParse(Arg("--machines-ticks"), out int t) ? t : 500;
        for (int i = 0; i < ticks; i++) _sim.Step();
        int stored = _sim.Stockpiles.Cells.Sum(s => _sim.Items.TryGet(s, out var p) && p.Type == Colony.Core.Items.ItemType.Stone ? p.Count : 0);
        GD.Print($"[machines-demo] {ex.Name}: {ex.Describe()}, fuel {ex.Fuel}; {wagon.Name}: {wagon.Describe()}, carrying {wagon.Driver?.CarryingCount ?? 0}; stone stockpiled {stored}; orders left {_sim.Designations.Count}");
        _world.ViewLevel = g + 1;
        _rig.Focus(SimSpace.TileCenter(new TilePos(c.X + 7, c.Y, g + 1)), float.TryParse(Arg("--machines-zoom"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z0) ? z0 : 14f, yaw: 215f, pitch: -42f);
    }

    /// <summary>
    /// --conveyor-demo: a levelled yard by the colony with a carpentry's output crate full of planks, a rock ridge and a
    /// trench, and over them a belt to a stockpile, a splitter branch to a joinery bench's input crate, and a hopper with
    /// stone round it belted to the stockpile too; built at once (powered free) and run a while, framed close.
    /// </summary>
    private void ConveyorDemo()
    {
        // Dev mode: belts build the tick they are planned and run without water wheels.
        GD.Print("[conveyor-demo] " + _sim.Commands.Execute(new Colony.Core.Commands.SetDevMode(true, false) { Player = Player }));
        var c = _sim.Colonists[0].Position;
        int g = c.Z - 1;
        for (int y = c.Y - 10; y <= c.Y + 10; y++)
        for (int x = c.X - 4; x <= c.X + 26; x++)
        {
            if (!_sim.World.InBounds(x, y, g)) continue;
            for (int z = g + 1; z <= g + 8 && z < _sim.World.Height; z++) { _sim.Flora.Remove(new TilePos(x, y, z), out _); _sim.World.Set(x, y, z, TileType.Air); }
            for (int z = g - 3; z <= g; z++) _sim.World.Set(x, y, z, z == g ? TileType.Grass : TileType.Soil);
        }
        // A ridge three high and a trench two deep between the yard's halves.
        for (int y = c.Y - 10; y <= c.Y + 10; y++)
        {
            for (int z = g + 1; z <= g + 3; z++) _sim.World.Set(c.X + 9, y, z, TileType.Stone);
            for (int z = g - 1; z <= g; z++) { _sim.World.Set(c.X + 14, y, z, TileType.Air); _sim.World.Set(c.X + 15, y, z, TileType.Air); }
        }
        var q = _sim.Commands;
        q.Execute(new Colony.Core.Commands.PaintRoom("carpentry", new TilePos(c.X - 3, c.Y - 3, g), new TilePos(c.X + 2, c.Y + 3, g)) { Player = Player });
        q.Execute(new Colony.Core.Commands.PaintRoom("carpentry", new TilePos(c.X + 19, c.Y - 9, g), new TilePos(c.X + 25, c.Y - 4, g)) { Player = Player });
        q.Execute(new Colony.Core.Commands.AddStockpile(new TilePos(c.X + 19, c.Y + 2, g), new TilePos(c.X + 24, c.Y + 7, g)) { Player = Player });
        _sim.Rooms.InstantBuild = true;
        var outCrate = new TilePos(c.X + 2, c.Y, g + 1);
        var inCrate = new TilePos(c.X + 19, c.Y - 6, g + 1);
        _sim.Rooms.Place(Colony.Core.Industry.PartType.OutputCrate, outCrate, false);
        _sim.Rooms.Place(Colony.Core.Industry.PartType.InputCrate, inCrate, false);
        if (_sim.Rooms.Place(Colony.Core.Industry.Catalog.Part("carpentry.joinery_bench"), new TilePos(c.X + 22, c.Y - 7, g + 1), false) is { } bench)
            _sim.Rooms.SetRecipe(bench, Colony.Core.Industry.Catalog.RecipeFor(Colony.Core.Industry.Catalog.Item("wooden_gears"))!);
        _sim.Rooms.InstantBuild = _sim.DevMode;
        _sim.Items.Drop(outCrate, Colony.Core.Items.ItemType.Plank, 28); // under three quarters full: haulers leave it to the belt
        string Lay(TilePos from, TilePos to)
        {
            var a = Colony.Core.Transport.Conveyors.PortAt(_sim, Player, from, true, out var whyA);
            var b = Colony.Core.Transport.Conveyors.PortAt(_sim, Player, to, false, out var whyB);
            if (a is null || b is null) return $"no port: {whyA ?? whyB}";
            var route = Colony.Core.Transport.ConveyorRouter.Route(_sim, Colony.Core.Transport.Conveyors.EndCells(_sim, a.Value, true), Colony.Core.Transport.Conveyors.EndCells(_sim, b.Value, false), out int nodes);
            if (route is null) return $"no route ({nodes} cells searched)";
            return q.Execute(new Colony.Core.Commands.PlaceConveyor(route[0], Colony.Core.Transport.Conveyors.Encode(route), a.Value.Kind, from, b.Value.Kind, to) { Player = Player }) + $" ({nodes} cells searched)";
        }
        GD.Print("[conveyor-demo] main: " + Lay(outCrate, new TilePos(c.X + 19, c.Y + 4, g + 1)));
        if (_sim.Conveyors.All.Count > 0)
        {
            var main = _sim.Conveyors.All[^1];
            int at = Array.FindIndex(main.Cells, p => p.X >= c.X + 17);
            if (at > 0) GD.Print("[conveyor-demo] branch: " + Lay(main.Cells[at], inCrate));
        }
        var hopper = new TilePos(c.X + 4, c.Y + 8, g + 1);
        GD.Print("[conveyor-demo] hopper: " + Lay(hopper, new TilePos(c.X + 20, c.Y + 7, g + 1)));
        // A stepped hill, and a belt that turns as it climbs it: a ramp leaving at a right angle to the way it came in.
        for (int x = c.X + 4; x <= c.X + 6; x++)
        {
            _sim.World.Set(x, c.Y - 6, g + 1, TileType.Stone);
            for (int y = c.Y - 9; y <= c.Y - 7; y++) { _sim.World.Set(x, y, g + 1, TileType.Stone); _sim.World.Set(x, y, g + 2, TileType.Stone); }
        }
        var climb = new System.Collections.Generic.List<TilePos> { new(c.X + 3, c.Y - 5, g + 1), new(c.X + 4, c.Y - 5, g + 1), new(c.X + 4, c.Y - 6, g + 2), new(c.X + 4, c.Y - 7, g + 3), new(c.X + 4, c.Y - 8, g + 3), new(c.X + 5, c.Y - 8, g + 3) };
        GD.Print("[conveyor-demo] climb: " + q.Execute(new Colony.Core.Commands.PlaceConveyor(climb[0], Colony.Core.Transport.Conveyors.Encode(climb), Colony.Core.Transport.PortKind.Ground, climb[0], Colony.Core.Transport.PortKind.Ground, climb[^1]) { Player = Player }));
        for (int i = 0; i < 6; i++) _sim.Items.Drop(new TilePos(c.X + 2 + i, c.Y + 6, g + 1), Colony.Core.Items.ItemType.Stone, 8);
        int ticks = int.TryParse(Arg("--conveyor-ticks"), out int t) ? t : 400;
        for (int i = 0; i < ticks; i++) _sim.Step();
        foreach (var b in _sim.Conveyors.All)
            GD.Print($"[conveyor-demo] belt {b.Id}: {b.Length} tiles, {b.Status}, {b.Packets} on it, {b.Delivered} delivered; {_sim.Conveyors.Explain(_sim, b)}");
        _world.ViewLevel = g + 4;
        var focus = Arg("--conveyor-focus") == "climb" ? climb[1] : new TilePos(c.X + 11, c.Y, g + 1);
        _rig.Focus(SimSpace.TileCenter(focus), float.TryParse(Arg("--conveyor-zoom"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z0) ? z0 : 22f, yaw: float.TryParse(Arg("--conveyor-yaw"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y0) ? y0 : 205f, pitch: -48f);
    }

    /// <summary>
    /// A whole chain next to the colony: fell the woods, stockpile the logs, a sawmill (two benches, a tool rack,
    /// a lantern, input and output crates) and a stockpile for the planks.
    /// </summary>
    private void FactoryDemo()
    {
        HaulDemo();
        var c = _sim.Colonists[0].Position;
        int g = c.Z - 1; // ground under the colonists
        var rooms = _sim.Rooms;
        int cells = rooms.Paint(Colony.Core.Industry.RoomType.Carpentry, new TilePos(c.X + 2, c.Y - 3, g - 4), new TilePos(c.X + 8, c.Y + 2, g));
        // The ground here is uneven, so put each part on the first floor cell (in a fixed order) where it fits,
        // spreading them out by trying cells from different ends of the room.
        var room = rooms.All.OrderByDescending(r => r.Cells.Count).First();
        var floor = room.Cells.OrderBy(p => p.Y).ThenBy(p => p.X).ToList();
        // Tries the asked size first, then smaller ones if nothing that big fits.
        void Put(Colony.Core.Industry.PartType t, bool fromEnd, int size = 1)
        {
            var order = fromEnd ? Enumerable.Reverse(floor).ToList() : floor;
            for (int s = size; s >= 1; s--)
            foreach (var cell in order)
                if (rooms.Place(t, cell, false, s) != null || rooms.Place(t, cell, true, s) != null) return;
        }
        Put(Colony.Core.Industry.PartType.InputCrate, false);
        Put(Colony.Core.Industry.PartType.OutputCrate, true);
        Put(Colony.Core.Industry.PartType.Sawbench, false);
        Put(Colony.Core.Industry.PartType.Sawbench, true, size: 2); // costs planks: built once the sawmill runs
        Put(Colony.Core.Industry.PartType.Sawbench, true);
        Put(Colony.Core.Industry.PartType.ToolRack, false);
        Put(Colony.Core.Industry.PartType.ToolRack, true);
        Put(Colony.Core.Industry.PartType.Lantern, true);
        int planks = _sim.Stockpiles.AddFloorBox(new TilePos(c.X + 2, c.Y + 5, g - 6), new TilePos(c.X + 6, c.Y + 7, g));
        GD.Print($"Factory demo: sawmill of {cells} cells with {rooms.All.Sum(r => r.Parts.Count)} parts, plank stockpile {planks} cells");
        _stairsDemoAt = new TilePos(c.X + 5, c.Y, c.Z);
    }

    /// <summary>
    /// A showroom next to the colony: levels a pad (dev only: edits tiles directly), paints a sawmill on it and
    /// lays out every size of saw (back row) and tools (front row), with crates and a lantern.
    /// </summary>
    private void PartsDemo()
    {
        var c = _sim.Colonists[0].Position;
        int g = c.Z - 1, x0 = c.X + 10, y0 = c.Y - 6, x1 = x0 + 25, y1 = y0 + 12;
        for (int y = y0 - 8; y <= y1 + 8; y++)
        for (int px = x0 - 8; px <= x1 + 8; px++)
        {
            for (int z = g - 3; z <= g; z++) _sim.World.Set(px, y, z, z == g ? TileType.Grass : TileType.Soil);
            for (int z = g + 1; z <= g + 16; z++)
            {
                _sim.World.Set(px, y, z, TileType.Air);
                _sim.Flora.Remove(new TilePos(px, y, z), out _);
            }
        }
        var rooms = _sim.Rooms;
        rooms.InstantBuild = true; // a showroom, not a construction site
        rooms.Paint(Colony.Core.Industry.RoomType.Carpentry, new TilePos(x0, y0, g), new TilePos(x1, y1, g));
        int f = g + 1, x = x0 + 1;
        for (int s = 1; s <= 5; s++)
        {
            rooms.Place(Colony.Core.Industry.PartType.Sawbench, new TilePos(x, y0 + 1, f), false, s);
            x += Colony.Core.Industry.PartInfo.Footprint(Colony.Core.Industry.PartType.Sawbench, s).W + 1;
        }
        x = x0 + 1;
        for (int s = 1; s <= 5; s++)
        {
            rooms.Place(Colony.Core.Industry.PartType.ToolRack, new TilePos(x, y0 + 7, f), false, s);
            x += Colony.Core.Industry.PartInfo.Footprint(Colony.Core.Industry.PartType.ToolRack, s).W + 1;
        }
        rooms.Place(Colony.Core.Industry.PartType.InputCrate, new TilePos(x0, y1, f), false);
        rooms.Place(Colony.Core.Industry.PartType.OutputCrate, new TilePos(x1, y1, f), false);
        rooms.Place(Colony.Core.Industry.PartType.Lantern, new TilePos(x1, y0 + 7, f), false);
        rooms.InstantBuild = false;
        _rig.Focus(SimSpace.TileCenter(new TilePos((x0 + x1) / 2, (y0 + y1) / 2, f)), 17f, yaw: 200f, pitch: -58f);
        GD.Print($"Parts demo: {rooms.All.Sum(r => r.Parts.Count)} parts, efficiency {rooms.All[0].Efficiency:P0}");
    }

    /// <summary>
    /// A small waterworks next to the colony (dev only: edits tiles directly): a spring-fed channel on a stone
    /// terrace falls onto a water wheel and runs on to a large pond (the spring never stops, so after some minutes
    /// it overflows: dam or drain it); a pump powered by the wheel lifts pond water into a ditch beside a wheat
    /// field (irrigated, so it grows half again as fast).
    /// </summary>
    /// <summary>
    /// Dev: frames the nearest column (rings out from the colony) whose water stands at least <paramref name="depth"/>
    /// levels deep, with the view cut a few levels under its surface (unless --level says otherwise): seeing through
    /// the slice into the water. Prints where.
    /// </summary>
    private void LookSea(int depth, float yaw)
    {
        var c = _sim.Colonists[0].Position;
        var water = _sim.Water;
        for (int r = 0; r < Math.Max(_sim.World.Width, _sim.World.Depth); r += 4)
        for (int dy = -r; dy <= r; dy += 4)
        for (int dx = -r; dx <= r; dx += 4)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue; // the ring only
            int x = c.X + dx, y = c.Y + dy;
            if (x < 0 || y < 0 || x >= _sim.World.Width || y >= _sim.World.Depth) continue;
            for (int k = 0; k < water.SpanCount(x, y); k++)
            {
                var (floor, _, surface) = water.Span(x, y, k);
                if (surface is not { } s || s - floor < depth) continue;
                GD.Print($"[look] sea at {x},{y}: floor {floor}, surface {s:0.0}");
                if (Arg("--sea-items") != null) // a line of piles across the sea floor round it, at their columns' depths
                {
                    var goods = new[] { Colony.Core.Items.ItemType.Stone, Colony.Core.Items.ItemType.Plank, Colony.Core.Items.ItemType.Charcoal };
                    for (int i = -12; i <= 12; i++)
                    for (int j = -1; j <= 1; j++)
                    {
                        int ix = x + i * 2, iy = y + j * 3;
                        if (ix < 0 || iy < 0 || ix >= _sim.World.Width || iy >= _sim.World.Depth) continue;
                        if (water.SpanCount(ix, iy) > 0 && water.Span(ix, iy, 0) is (var f, _, { }))
                            _sim.Items.Drop(new TilePos(ix, iy, f), goods[(i + 12 + j) % 3], 10);
                    }
                }
                if (Arg("--level") == null) _world.ViewLevel = (int)s - 4;
                _rig.Focus(SimSpace.TileCenter(new TilePos(x, y, floor)), float.TryParse(Arg("--zoom"), out float z) ? z : 40f, yaw: yaw,
                    pitch: float.TryParse(Arg("--pitch"), out float p) ? p : -55f);
                return;
            }
        }
        GD.PrintErr($"[look] no water {depth} deep");
    }

    private void WaterDemo()
    {
        var c = _sim.Colonists[0].Position;
        int g = c.Z - 1, x0 = c.X + 8, yc = c.Y + 12;
        LevelPad(x0 - 30, yc - 30, x0 + 75, yc + 30, g);
        void Set(int x0_, int y0, int z0, int x1, int y1, int z1, TileType t)
        {
            for (int z = z0; z <= z1; z++)
            for (int y = y0; y <= y1; y++)
            for (int x = x0_; x <= x1; x++) _sim.World.Set(x, y, z, t);
        }
        // Terrace (top at g+4) with a walled channel along y = yc on top; it ends at the terrace edge x0+12.
        Set(x0, yc - 3, g + 1, x0 + 12, yc + 3, g + 4, TileType.Stone);
        Set(x0, yc - 1, g + 5, x0 + 12, yc - 1, g + 6, TileType.Wall);
        Set(x0, yc + 1, g + 5, x0 + 12, yc + 1, g + 6, TileType.Wall);
        Set(x0, yc, g + 5, x0, yc, g + 6, TileType.Wall);
        _sim.Water.AddSpring(new TilePos(x0 + 1, yc, g + 5));
        // Below the fall, a walled channel at ground level runs on to a pond dug three deep.
        Set(x0 + 13, yc - 1, g + 1, x0 + 30, yc - 1, g + 3, TileType.Wall);
        Set(x0 + 13, yc + 1, g + 1, x0 + 30, yc + 1, g + 3, TileType.Wall);
        Set(x0 + 13, yc - 1, g + 4, x0 + 14, yc - 1, g + 6, TileType.Wall); // a flume around the fall
        Set(x0 + 13, yc + 1, g + 4, x0 + 14, yc + 1, g + 6, TileType.Wall);
        Set(x0 + 14, yc, g + 4, x0 + 14, yc, g + 6, TileType.Wall);
        Set(x0 + 31, yc - 6, g - 3, x0 + 50, yc + 6, g, TileType.Air);
        Set(x0 + 31, yc - 6, g - 4, x0 + 50, yc + 6, g - 4, TileType.Stone);
        // The wheel turns in the falling water; the pump in the pond's far corner lifts water east, onto the
        // bank, where it runs into a ditch alongside a wheat field.
        _sim.Waterworks.AddWheel(_sim.Water, new TilePos(x0 + 13, yc, g + 4), 0); // in the free fall, above the pool
        _sim.Waterworks.AddPump(new TilePos(x0 + 50, yc, g), 0);
        Set(x0 + 52, yc, g, x0 + 66, yc, g, TileType.Air);
        _sim.Farms.AddFloorBox(Colony.Core.Nature.PlantKind.Wheat, new TilePos(x0 + 52, yc - 3, g), new TilePos(x0 + 66, yc - 1, g));
        _sim.Farms.AddFloorBox(Colony.Core.Nature.PlantKind.Wheat, new TilePos(x0 + 52, yc + 1, g), new TilePos(x0 + 66, yc + 3, g));
        foreach (var cell in _sim.Farms.Cells)
            if (_sim.Farms.TryGet(cell, out var crop) && crop != Colony.Core.Nature.PlantKind.Grove)
                _sim.Flora.Add(new Colony.Core.Nature.Plant(cell, crop, (byte)(60 + (cell.X * 37 + cell.Y * 11) % 120), (byte)(cell.X * 7 + cell.Y)));
        _stairsDemoAt = null;
        _rig.Focus(SimSpace.TileCenter(new TilePos(x0 + 30, yc, g + 1)), 34f, yaw: 200f, pitch: -48f);
        GD.Print($"Water demo: spring at ({x0 + 1},{yc},{g + 5}), wheel, pump, pond and irrigated field");
    }

    /// <summary>
    /// Four walled homes beside the colony (dev only: edits tiles, installs fixtures directly): a dormitory, a cottage,
    /// a house and a manor, each furnished by its policy so the tiers and the home-vs-dormitory split are visible.
    /// </summary>
    private void HomesDemo()
    {
        var c = _sim.Colonists[0].Position;
        int g = c.Z - 1, x = c.X + 6, y0 = c.Y - 4;
        LevelPad(x - 2, y0 - 2, x + 44, y0 + 10, g);
        var housing = _sim.Housing;
        foreach (var (name, w, d, material, floor, roof) in new[] { ("Dormitory", 7, 5, 0, 0, 1), ("Cottage", 4, 3, 2, 1, 2), ("House", 6, 4, 3, 2, 3), ("Manor", 8, 6, 4, 3, 4) })
        {
            // Thin walls round the floor: a door in the middle of the south wall, windows along the north and sides.
            byte wall = EdgeInfo.Make(EdgeKind.Wall, material), window = EdgeInfo.Make(EdgeKind.Window, material);
            int z = g + 1;
            for (int i = 0; i < w; i++)
            {
                _sim.World.SetEdge(new TilePos(x + i, y0 - 1, z), EdgeInfo.North, i == w / 2 ? EdgeInfo.Make(EdgeKind.Door, material) : wall);
                _sim.World.SetEdge(new TilePos(x + i, y0 + d - 1, z), EdgeInfo.North, i % 3 == 1 ? window : wall);
            }
            for (int j = 0; j < d; j++)
            {
                _sim.World.SetEdge(new TilePos(x - 1, y0 + j, z), EdgeInfo.East, j == d / 2 && d > 3 ? window : wall);
                _sim.World.SetEdge(new TilePos(x + w - 1, y0 + j, z), EdgeInfo.East, j == d / 2 ? window : wall);
            }
            for (int i = 0; i < w; i++)
            for (int j = 0; j < d; j++)
            {
                if (floor > 0) _sim.World.SetFloor(new TilePos(x + i, y0 + j, z), floor);
                _sim.World.SetRoof(new TilePos(x + i, y0 + j, z), roof);
            }
            _sim.Rooms.Paint(Colony.Core.Industry.Catalog.Home, new TilePos(x, y0, g), new TilePos(x + w - 1, y0 + d - 1, g));
            _sim.Step(); // housing picks the room up
            // Nothing to furnish if the room didn't take (built over an earlier demo, or this one run twice).
            if (_sim.Rooms.RoomAt(new TilePos(x, y0, g + 1)) is not { } room || housing.HomeOf(room) is not { } home)
            {
                GD.PrintErr($"Homes demo: no home formed for the {name} (the ground was already built on)");
                x += w + 2;
                continue;
            }
            housing.SetPolicy(home, housing.Policies.First(p => p.Name == name));
            _sim.Step();
            var plan = Colony.Core.Agents.Housing.Plan(home);
            for (int s = 0; s < Colony.Core.Agents.Housing.SlotCount; s++)
                if (plan.Count[s] > 0)
                {
                    var item = Colony.Core.Industry.Catalog.Fixtures[Colony.Core.Agents.Housing.Slots[s]].First(i => i.Def.FixtureTier == plan.Tier[s]);
                    housing.Install(_sim, home, item, plan.Count[s]);
                }
            x += w + 2;
        }
        // --homes-look=N frames the Nth home close (--homes-zoom, --homes-pitch), to see its furniture.
        if (int.TryParse(Arg("--homes-look"), out int hl) && housing.All.Count > 0 && housing.All[Math.Clamp(hl, 0, housing.All.Count - 1)] is { } lookHome)
            _rig.Focus(SimSpace.TileCenter(lookHome.Room.Cells.First()), float.TryParse(Arg("--homes-zoom"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float hz) ? hz : 8f, yaw: 200f, pitch: float.TryParse(Arg("--homes-pitch"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float hp) ? hp : -50f);
        else _rig.Focus(SimSpace.TileCenter(new TilePos(c.X + 20, y0 + 2, g + 1)), 22f, yaw: 190f, pitch: -62f);
        GD.Print($"Homes demo: {housing.All.Count} homes, {housing.All.Sum(h => h.Beds)} beds, {housing.All.Sum(h => h.Fixtures.Count)} fixtures, floor level {g + 1} (Z/X to look inside)");
    }

    /// <summary>
    /// A hall for 420 folk across a field from the landing, its market crates stocked, behind a thin wall with one gap
    /// ("wide": five), and a wave of folk on the road: they queue at the gap and fill the hall (dev only: edits tiles,
    /// places crates built).
    /// </summary>
    private void FolkDemo(string arg)
    {
        var c = _sim.Colonists[0].Position;
        int g = c.Z - 1, z = g + 1;
        LevelPad(c.X - 4, c.Y - 14, c.X + 42, c.Y + 14, g);
        int gap = arg == "wide" ? 5 : 1;
        for (int y = c.Y - 12; y <= c.Y + 12; y++)
            if (y < c.Y - gap / 2 || y > c.Y + gap / 2) _sim.World.SetEdge(new TilePos(c.X + 12, y, z), EdgeInfo.East, EdgeInfo.Make(EdgeKind.Wall, 2));
        int x0 = c.X + 24, y0 = c.Y - 5;
        _sim.Rooms.Paint(Colony.Core.Industry.Catalog.Hall, new TilePos(x0, y0, g), new TilePos(x0 + 13, y0 + 9, g));
        _sim.Step();
        bool instant = _sim.Rooms.InstantBuild;
        _sim.Rooms.InstantBuild = true;
        string[] goods = ["bread", "berries", "clothing", "rushlights", "wooden_ware", "tinctures"];
        for (int i = 0; i < goods.Length; i++)
        {
            var at = new TilePos(x0 + 2 + i * 2, y0, z);
            _sim.Rooms.Place(Colony.Core.Industry.PartType.InputCrate, at, false);
            _sim.Items.Drop(at, Colony.Core.Industry.Catalog.Item(goods[i]), 30);
        }
        _sim.Rooms.InstantBuild = instant;
        _sim.Factions[0].Folk.Welcome(160);
        float zoom = float.TryParse(Arg("--folk-zoom"), out float fz) ? fz : 30f;
        _rig.Focus(SimSpace.TileCenter(new TilePos(c.X + 16, c.Y, z)), zoom, yaw: 180f, pitch: -58f);
        GD.Print($"Folk demo: a hall for {_sim.Factions[0].Folk.Capacity}, 160 folk on the road, a {gap}-wide gap in the wall");
    }

    /// <summary>
    /// A quarter of the city: two halls with no crates of their own, a market between them stocking both, and a monument
    /// showing an orrery and paintings by the road. Folk walk in, pilgrims come to the monument, shoppers walk to the
    /// market (dev only: edits tiles, places crates built). <c>--city-demo-ticks=N</c> runs it on first (default 900).
    /// </summary>
    private void CityDemo(bool big)
    {
        var c = _sim.Colonists[0].Position;
        int g = c.Z - 1, z = g + 1, w = big ? 40 : 15, d = big ? 32 : 11;
        LevelPad(c.X - 4, c.Y - d - 7, c.X + 31 + w, c.Y + d + 7, g);
        var rooms = _sim.Rooms;
        int hx = c.X + 22;
        rooms.Paint(Colony.Core.Industry.Catalog.Hall, new TilePos(hx, c.Y - d - 4, g), new TilePos(hx + w, c.Y - 4, g));
        rooms.Paint(Colony.Core.Industry.Catalog.Hall, new TilePos(hx, c.Y + 4, g), new TilePos(hx + w, c.Y + d + 4, g));
        rooms.Paint(Colony.Core.Industry.Catalog.Market, new TilePos(hx + 4, c.Y - 2, g), new TilePos(hx + 11, c.Y + 2, g));
        rooms.Paint(Colony.Core.Industry.Catalog.Monument, new TilePos(c.X + 6, c.Y - 14, g), new TilePos(c.X + 13, c.Y - 7, g));
        _sim.Step();
        bool instant = rooms.InstantBuild;
        rooms.InstantBuild = true;
        string[] goods = ["bread", "berries", "clothing", "rushlights", "wooden_ware", "tinctures"];
        var marketRoom = rooms.RoomAt(new TilePos(hx + 4, c.Y - 2, z))!;
        var stalls = Colony.Core.Agents.MarketLayout.StallSpots(marketRoom, _sim.World); // its rows of stalls, from the middle out
        for (int i = 0; i < goods.Length; i++)
        {
            var at = stalls.Count > i ? stalls[i].Cell : new TilePos(hx + 5 + i, c.Y - 2, z);
            var item = Colony.Core.Industry.Catalog.Item(goods[i]);
            rooms.Place(Colony.Core.Industry.PartType.InputCrate, at, false);
            _sim.Items.Drop(at, item, _sim.Items.LimitAt(at, item));
        }
        string[] wonders = ["orrery", "paintings", "sculptures"];
        for (int i = 0; i < wonders.Length; i++)
        {
            var at = new TilePos(c.X + 7 + i * 3, c.Y - 11, z);
            rooms.Place(Colony.Core.Industry.PartType.InputCrate, at, false);
            _sim.Items.Drop(at, Colony.Core.Industry.Catalog.Item(wonders[i]), 1);
        }
        rooms.InstantBuild = instant;
        var folk = _sim.Factions[0].Folk;
        folk.Welcome(big ? 5000 : 420);
        folk.WelcomePilgrims(80);
        int ticks = int.TryParse(Arg("--city-demo-ticks"), out int t) ? t : 900;
        for (int i = 0; i < ticks; i++) _sim.Step();
        float zoom = float.TryParse(Arg("--folk-zoom"), out float fz) ? fz : 40f;
        // --city-look=hall|market|monument: a closer look at one.
        var look = Arg("--city-look") switch
        {
            "hall" => new TilePos(hx + 8, c.Y + 10, z),
            "market" => new TilePos(hx + 7, c.Y, z),
            "monument" => new TilePos(c.X + 10, c.Y - 10, z),
            "pack" => folk.Districts.Where(d => d.Markets.Count > 0).OrderByDescending(d => d.Count).Select(d => d.Room.Cells.OrderBy(cc => System.Math.Abs(cc.X - d.Markets[0].Room.Spot.X) + System.Math.Abs(cc.Y - d.Markets[0].Room.Spot.Y)).First()).DefaultIfEmpty(new TilePos(hx + 7, c.Y, z)).First(),
            _ => new TilePos(c.X + 22, c.Y, z),
        };
        if (Arg("--city-look") != null && Arg("--folk-zoom") == null) zoom = 14f;
        _world.ViewLevel = z + 2; // the mountains round it sliced away
        _rig.Focus(SimSpace.TileCenter(look), zoom, yaw: 180f, pitch: float.TryParse(Arg("--city-pitch"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float cp) ? cp : -58f);
        GD.Print($"City demo: {folk.Housed} folk housed of {folk.Capacity}, {folk.OnTheMove} on the move, {folk.Visiting} pilgrims about ({folk.Pilgrims} came, {folk.Settled} stayed), renown {folk.Renown}, markets serve {folk.Sites.Where(s => s.IsMarket).Sum(s => s.Serves.Count)} halls");
    }

    /// <summary>
    /// A chartered carpentry (three saw benches, logs in its crates) beside a hall: folk walk in from the road, and once
    /// they're housed, crews of them work the benches (dev only: edits tiles, places parts built, charters unproven).
    /// </summary>
    /// <summary>
    /// --gear-demo: a row of the colony's people in every piece of gear (each weapon, shield and suit of armour, and
    /// one bare-handed with a load), drafted so they stand, framed close (--gear-zoom, --gear-pitch, --gear-yaw):
    /// what each looks like worn (GearLooks), as sprites or with --part-models as the models. --gear-live leaves them
    /// undrafted and the clock running.
    /// </summary>

    /// <summary>
    /// Statues (docs/design/culture.md, Statues) on a levelled pad beside the colony, in dev mode: a small one of every stuff
    /// in a row (each drawn with its class's generic model), grand ones behind of a colonist, a beast, a god, a winged beast
    /// and a face from nowhere (each drawn with its subject's own model). <c>--zoom</c> frames it.
    /// </summary>
    private void StatuesDemo()
    {
        var c = _sim.Colonists.First(k => k.Faction == Player).Position;
        int g = c.Z - 1, z = g + 1, n = Colony.Core.Lore.Statues.Materials.Count;
        int x0 = c.X + 4, y0 = c.Y + 4;
        LevelPad(x0 - 2, y0 - 2, x0 + n * 2 + 1, y0 + 6, g);
        // Trees round the pad go too (their crowns would hide the statues); the ground there is left as it is.
        for (int y = y0 - 7; y <= y0 + 11; y++)
        for (int x = x0 - 6; x <= x0 + n * 2 + 6; x++)
            for (int zz = Math.Max(1, g - 6); zz <= g + 16 && zz < _sim.World.Height && _sim.World.InBounds(x, y, g); zz++)
                _sim.Flora.Remove(new TilePos(x, y, zz), out _);
        _sim.Step();
        _sim.Commands.Execute(new Colony.Core.Commands.SetDevMode(true, false) { Player = Player });
        for (int i = 0; i < n; i++)
            _sim.Commands.Execute(new Colony.Core.Commands.PlaceStatue(new TilePos(x0 + i * 2, y0, z), i, Colony.Core.Lore.StatueSize.Small, 1, Colony.Core.Lore.StatueOrder.Any) { Player = Player });
        var big = Colony.Core.Nature.Animals.All.FirstOrDefault(a => a.IsRavager) ?? Colony.Core.Nature.Animals.All[0];
        var flier = Colony.Core.Nature.Animals.All.FirstOrDefault(a => a.Flies) ?? big;
        var grand = new (int Material, Colony.Core.Lore.StatueOrder Order)[]
        {
            (Colony.Core.Lore.Statues.MaterialIndex("stone"), new(false, Colony.Core.Lore.StatueSubject.Colonist, -1)),
            (Colony.Core.Lore.Statues.MaterialIndex("bronze"), new(false, Colony.Core.Lore.StatueSubject.Animal, big.Index)),
            (Colony.Core.Lore.Statues.MaterialIndex("gold"), new(false, Colony.Core.Lore.StatueSubject.God, -1)),
            (Colony.Core.Lore.Statues.MaterialIndex("emerald"), new(false, Colony.Core.Lore.StatueSubject.Animal, flier.Index)),
            (Colony.Core.Lore.Statues.MaterialIndex("wood"), new(false, Colony.Core.Lore.StatueSubject.Imagined, -1)),
        };
        for (int i = 0; i < grand.Length; i++)
            _sim.Commands.Execute(new Colony.Core.Commands.PlaceStatue(new TilePos(x0 + 2 + i * 4, y0 + 4, z), grand[i].Material, Colony.Core.Lore.StatueSize.Grand, 1, grand[i].Order) { Player = Player });
        _sim.Step();
        GD.Print($"[statues-demo] {_sim.Statues.Count} statues: " + string.Join(" | ", _sim.Statues.All.Select(s => s.Design.Title)));
        // --statue-inspect[=N|plan]: the Nth statue (default the first grand one) in Inspect; plan: a statue left planned
        // (dev mode off first), ordered to show a colonist, as Inspect tells it.
        if (Arg("--statue-inspect") is { } inspectWhich)
        {
            if (inspectWhich == "plan")
            {
                _sim.Commands.Execute(new Colony.Core.Commands.SetDevMode(false, false) { Player = Player });
                var who = UI.StatueChoices.Options(_sim, Player, Colony.Core.Lore.StatueSubject.Colonist).FirstOrDefault();
                var at = new TilePos(x0 + n, y0 + 6, z);
                _sim.Commands.Execute(new Colony.Core.Commands.PlaceStatue(at, Colony.Core.Lore.Statues.MaterialIndex("silver"), Colony.Core.Lore.StatueSize.Grand, 1,
                    new(false, Colony.Core.Lore.StatueSubject.Colonist, who.Name != null ? who.Id : -1)) { Player = Player });
                _sim.Step();
                if (_sim.Constructions.At(at) is { } planned) Selection.Select(new PickSite(planned));
            }
            else if ((int.TryParse(inspectWhich, out int ni) ? _sim.Statues.All.ElementAtOrDefault(ni)
                      : _sim.Statues.All.FirstOrDefault(s => s.Design.Size == Colony.Core.Lore.StatueSize.Grand)) is { } shown)
                Selection.Select(new PickStatue(shown));
            _ui.OpenWindow("inspect");
            if (Arg("--inspect-max") != null && _ui.Window("inspect") is { } bigInspect) { bigInspect.Maximized = true; bigInspect.Manager.Changed(); }
        }
        _rig.Focus(SimSpace.TileCenter(new TilePos(x0 + n, y0 + 2, z)), float.TryParse(Arg("--demo-zoom"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float sz) ? sz : 18f, yaw: 200f, pitch: -40f);
    }

    /// <summary>--relics: one relic of each rarity laid by the first colonist, the two rarest handed to the first two, framed close (--zoom).</summary>
    private void RelicsDemo(float yaw = 200f, bool frame = true)
    {
        if (_sim.Colonists.FirstOrDefault(c => c.Faction == Player) is not { } bearer) return;
        _sim.Relics.DevScatter(_sim, bearer.Position, Player);
        if (frame) _rig.Focus(SimSpace.TileCenter(bearer.Position), float.TryParse(Arg("--zoom"), out float rz) ? rz : 22f, yaw: yaw, pitch: -50f);
    }

    /// <summary>The sky vine nearest the colony, framed from the side part way up, with nothing cut away so its island shows
    /// over it (unvisited islands are plain cloud: dev mode's Reveal everything shows them as they are).</summary>
    private void SkyDemo()
    {
        if (_sim.World.Sky is not { Vines.Count: > 0 } sky) return;
        var c = _sim.Colonists.First(k => k.Faction == Player).Position;
        var v = sky.Vines.OrderBy(v => (long)(v.X - c.X) * (v.X - c.X) + (long)(v.Y - c.Y) * (v.Y - c.Y)).First();
        GD.Print($"[sky-demo] vine at {v.X},{v.Y} from {v.Bottom} to {v.Top}, colony at {c}");
        _world.ViewLevel = _sim.World.Height - 1;
        _rig.Focus(SimSpace.TileCenter(new TilePos(v.X, v.Y, v.Bottom + 6)), 60f, yaw: 200f, pitch: -12f);
    }

    /// <summary>
    /// Every land animal (docs/design/wildlife.md) in rows of ten on a levelled field beside the colony, held still with the
    /// clock stopped (<c>live</c>: running, to watch them graze, hunt and run). <c>--animal-look=ID</c> frames one kind close;
    /// <c>--animals-zoom</c>, <c>--animals-pitch</c>, <c>--animals-yaw</c> frame the field.
    /// </summary>
    private void AnimalsDemo(bool live)
    {
        var c = _sim.Colonists[0].Position;
        int g = c.Z - 1, z = g + 1;
        var kinds = Colony.Core.Nature.Animals.All;
        var land = kinds.Where(k => !k.IsAquatic).ToList();
        var water = kinds.Where(k => k.IsAquatic).ToList();
        int across = 10, rows = (land.Count + across - 1) / across, wetRows = (water.Count + across - 1) / across;
        int x0 = c.X + 4, y0 = c.Y + 6, wy0 = y0 + rows * 5 + 2;
        LevelPad(x0 - 3, y0 - 3, x0 + across * 4 + 2, wy0 + wetRows * 5 + 2, g);
        // The water's animals in a pool three deep beyond the field (dug, then filled once the water has seen it).
        const int deep = 3;
        for (int pz = g - deep + 1; pz <= g; pz++)
            for (int py = wy0 - 2; py <= wy0 + wetRows * 5; py++)
                for (int px = x0 - 2; px <= x0 + across * 4; px++)
                    _sim.World.Set(px, py, pz, Colony.Core.World.TileType.Air);
        _sim.Step();
        for (int pz = g - deep + 1; pz <= g; pz++)
            for (int py = wy0 - 2; py <= wy0 + wetRows * 5; py++)
                for (int px = x0 - 2; px <= x0 + across * 4; px++)
                    _sim.Water.Add(new TilePos(px, py, pz), Colony.Core.Fluids.Water.Full);
        TilePos? look = null;
        for (int i = 0; i < land.Count; i++)
        {
            var at = new TilePos(x0 + i % across * 4, y0 + i / across * 5, z);
            _sim.Wildlife.Spawn(_sim, land[i], at);
            if (land[i].Id == Arg("--animal-look")) look = at;
        }
        for (int i = 0; i < water.Count; i++)
        {
            var at = new TilePos(x0 + i % across * 4, wy0 + i / across * 5, g - deep + 1);
            _sim.Wildlife.Spawn(_sim, water[i], at);
            if (water[i].Id == Arg("--animal-look")) look = at;
        }
        rows += wetRows + 1;
        for (int i = 0; i < 2; i++) _sim.Step();
        _paused = !live;
        float zoom = float.TryParse(Arg("--animals-zoom"), out float az) ? az : look != null ? 5f : 30f;
        float pitch = float.TryParse(Arg("--animals-pitch"), out float ap) ? ap : -35f;
        float yaw = float.TryParse(Arg("--animals-yaw"), out float ay) ? ay : 180f;
        _rig.Focus(SimSpace.TileCenter(look ?? new TilePos(x0 + across * 2, y0 + rows * 5 / 2, z)), zoom, yaw: yaw, pitch: pitch);
        // --inspect with --animal-look: that animal selected, so Inspect shows its portrait.
        if (Arg("--inspect") != null && _sim.Wildlife.All.FirstOrDefault(a => a.Kind.Id == Arg("--animal-look")) is { } shown)
        {
            Selection.Select(new PickAnimal(shown));
            _ui.OpenWindow("inspect");
        }
    }

    private void GearDemo(bool live)
    {
        var c = _sim.Colonists[0].Position;
        int g = c.Z - 1, z = g + 1;
        LevelPad(c.X - 3, c.Y + 3, c.X + 16, c.Y + 14, g);
        string[][] kits =
        [
            ["sword", "wooden_shield", "padded_jerkin"], ["spear", "iron_shield", "plate_armor"], ["war_axe", "plate_armor"],
            ["bow", "padded_jerkin"], ["sword", "iron_shield", "power_armor"], [],
        ];
        for (int k = 0; k < kits.Length; k++)
        {
            var at = new TilePos(c.X + 2 + k * 2, c.Y + 8, z);
            var p = _sim.AddColonist(_sim.NameFor(Player, 0x9ea + k, _sim.ColonistsEver), at, education: 1, faction: Player);
            foreach (var id in kits[k]) p.PutOn(_sim, Colony.Core.Industry.Catalog.Item(id));
            if (kits[k].Length > 0 && !live) _sim.Commands.Execute(new Colony.Core.Commands.SetDrafted(p.Id, true) { Player = Player });
        }
        for (int i = 0; i < 2; i++) _sim.Step();
        _paused = !live; // they hold their pose (--gear-live: they go about their day, to watch the parts move)
        float zoom = float.TryParse(Arg("--gear-zoom"), out float gz) ? gz : 7f;
        float pitch = float.TryParse(Arg("--gear-pitch"), out float gp) ? gp : -30f;
        float yaw = float.TryParse(Arg("--gear-yaw"), out float gy) ? gy : 180f;
        _rig.Focus(SimSpace.TileCenter(new TilePos(c.X + 7, c.Y + 8, z)), zoom, yaw: yaw, pitch: pitch);
    }

    /// <summary>
    /// --figures-demo[=N]: N bare colonists of the colony's side (--race=N) in a row on a levelled pad, held still with the
    /// clock stopped and facing the camera, framed close (--figures-zoom, default 4; --figures-pitch, -30; --figures-yaw,
    /// 270 faces them): each figure's hair, beard, eyes, gills and colours beside its portrait (--inspect selects the
    /// first, --figures-pick=K the Kth).
    /// </summary>
    private void FiguresDemo(int count)
    {
        var c = _sim.Colonists[0].Position;
        int g = c.Z - 1, z = g + 1;
        LevelPad(c.X - 3, c.Y - 3, c.X + 6, c.Y + count * 2 + 4, g);
        var shown = new System.Collections.Generic.List<Colony.Core.Agents.Colonist>();
        for (int k = 0; k < count; k++)
            shown.Add(_sim.AddColonist(_sim.NameFor(Player, 0x5f1 + k, _sim.ColonistsEver), new TilePos(c.X + 2, c.Y + 2 + k * 2, z), education: 1, faction: Player));
        for (int i = 0; i < 2; i++) _sim.Step();
        _paused = true;
        foreach (var p in shown)
            if (Colony.Core.Agents.Faces.Of(_sim, p) is var face) GD.Print($"[figures] {p.Name}: {face.Describe(face.Look switch { "dwarves" => "dwarf", "aliens" => "alien", _ => face.Look })}");
        float zoom = float.TryParse(Arg("--figures-zoom"), out float fz) ? fz : 4f;
        float pitch = float.TryParse(Arg("--figures-pitch"), out float fp) ? fp : -30f;
        float yaw = float.TryParse(Arg("--figures-yaw"), out float fy) ? fy : 270f;
        _rig.Focus(SimSpace.TileCenter(new TilePos(c.X + 2, c.Y + 1 + count, z)), zoom, yaw: yaw, pitch: pitch);
        if (Arg("--inspect") != null && shown.Count > 0)
        {
            Selection.Select(new PickColonist(shown[Math.Clamp(int.TryParse(Arg("--figures-pick"), out int pick) ? pick : 0, 0, shown.Count - 1)]));
            _ui.OpenWindow("inspect");
        }
    }

    private void GuildDemo()
    {
        var c = _sim.Colonists[0].Position;
        int g = c.Z - 1, z = g + 1;
        LevelPad(c.X - 4, c.Y - 14, c.X + 36, c.Y + 14, g);
        int hx = c.X + 22, hy = c.Y - 5, wx = c.X + 6, wy = c.Y - 4;
        var rooms = _sim.Rooms;
        rooms.Paint(Colony.Core.Industry.Catalog.Hall, new TilePos(hx, hy, g), new TilePos(hx + 9, hy + 9, g));
        rooms.Paint(Colony.Core.Industry.RoomType.Carpentry, new TilePos(wx, wy, g), new TilePos(wx + 9, wy + 7, g));
        _sim.Step();
        bool instant = rooms.InstantBuild;
        rooms.InstantBuild = true;
        for (int i = 0; i < 3; i++) rooms.Place(Colony.Core.Industry.PartType.Sawbench, new TilePos(wx + 1 + i * 3, wy + 3, z), false, 2);
        for (int i = 0; i < 3; i++)
        {
            var at = new TilePos(wx + 1 + i * 3, wy, z);
            rooms.Place(Colony.Core.Industry.PartType.InputCrate, at, false);
            _sim.Items.Drop(at, Colony.Core.Items.ItemType.Log, _sim.Items.LimitAt(at, Colony.Core.Items.ItemType.Log));
            rooms.Place(Colony.Core.Industry.PartType.OutputCrate, new TilePos(wx + 1 + i * 3, wy + 7, z), false);
        }
        string[] goods = ["bread", "clothing"];
        for (int i = 0; i < goods.Length; i++)
        {
            var at = new TilePos(hx + 2 + i * 2, hy, z);
            rooms.Place(Colony.Core.Industry.PartType.InputCrate, at, false);
            _sim.Items.Drop(at, Colony.Core.Industry.Catalog.Item(goods[i]), _sim.Items.LimitAt(at, Colony.Core.Industry.Catalog.Item(goods[i])));
        }
        rooms.InstantBuild = instant;
        rooms.SetCharter(rooms.RoomAt(new TilePos(wx, wy, z))!, true);
        _sim.Factions[0].Folk.Welcome(80);
        for (int i = 0; i < 1500; i++) _sim.Step(); // they walk in, and the crews start
        float zoom = float.TryParse(Arg("--folk-zoom"), out float fz) ? fz : 26f;
        float pitch = float.TryParse(Arg("--folk-pitch"), out float fp) ? fp : -58f;
        _rig.Focus(SimSpace.TileCenter(new TilePos(zoom < 20 ? wx + 5 : c.X + 18, zoom < 20 ? wy + 4 : c.Y, z)), zoom, yaw: 180f, pitch: pitch);
        var guild = rooms.RoomAt(new TilePos(wx, wy, z))!;
        GD.Print($"Guild demo: {guild.Name}, {_sim.Factions[0].Folk.Housed} folk housed, {Colony.Core.Industry.Rooms.Status(guild, _sim)}");
    }

    /// <summary>
    /// Monuments round a quarter (dev only: edits tiles, places stations and crates built, raises ranks and buys perks
    /// free): two halls of folk between a library (rank III, a keeper), a temple, a guildhall (V), a gallery, a mead hall
    /// holding a festival, a garden and a war hall, each with its two stations and crates of what they take. The library
    /// is selected so its sphere shows; <c>--monument-look=KIND</c> selects another.
    /// </summary>
    private void MonumentDemo()
    {
        var c = _sim.Colonists[0].Position;
        int g = c.Z - 1, z = g + 1;
        LevelPad(c.X - 6, c.Y - 24, c.X + 46, c.Y + 24, g);
        var rooms = _sim.Rooms;
        rooms.Paint(Colony.Core.Industry.Catalog.Hall, new TilePos(c.X + 24, c.Y - 20, g), new TilePos(c.X + 40, c.Y - 6, g));
        rooms.Paint(Colony.Core.Industry.Catalog.Hall, new TilePos(c.X + 24, c.Y + 6, g), new TilePos(c.X + 40, c.Y + 20, g));
        var sites = new (string Kind, int X, int Y, int W, int Rank)[]
        {
            ("library", c.X + 8, c.Y - 4, 7, 3), ("temple", c.X + 8, c.Y - 18, 6, 1), ("guildhall", c.X + 8, c.Y + 10, 8, 5), ("monument", c.X - 3, c.Y - 4, 7, 2),
            ("meadhall", c.X - 3, c.Y - 18, 7, 2), ("garden", c.X - 3, c.Y + 10, 7, 1), ("warhall", c.X + 27, c.Y - 3, 7, 2),
        };
        _sim.Commands.Execute(new Colony.Core.Commands.SetDevMode(true, false)); // while staging: raises and buys without the asks, spawns folk
        foreach (var s in sites)
            rooms.Paint(Colony.Core.Industry.Catalog.CultureById(s.Kind).Room, new TilePos(s.X, s.Y, g), new TilePos(s.X + s.W, s.Y + s.W, g));
        _sim.Step();
        bool instant = rooms.InstantBuild;
        rooms.InstantBuild = true;
        foreach (var s in sites)
        {
            var room = rooms.RoomAt(new TilePos(s.X, s.Y, z))!;
            var kind = room.Type.Culture!;
            // Its two stations side by side, a crate of each thing they take along its edge.
            for (int k = 0; k < room.Type.Stations.Count; k++)
                rooms.Place(room.Type.Stations[k], new TilePos(s.X + 1 + 3 * k, s.Y + 3, z), false, size: k == 0 && s.W >= 7 ? 2 : 1);
            if (Arg("--works") != null && kind.Works is { } wd) rooms.Place(wd.Keep, new TilePos(s.X + 1, s.Y + 6, z), false, size: 3); // room for more works
            int i = 0;
            foreach (var item in room.Type.Recipes.SelectMany(r => r.Inputs).Select(n => n.Item).Distinct())
            {
                var at = new TilePos(s.X + i++, s.Y, z);
                rooms.Place(Colony.Core.Industry.PartType.InputCrate, at, false);
                _sim.Items.Drop(at, item, _sim.Items.LimitAt(at, item));
            }
            if (s.Kind == "monument")
                foreach (var w in new[] { "orrery", "paintings" })
                {
                    var at = new TilePos(s.X + i++, s.Y, z);
                    rooms.Place(Colony.Core.Industry.PartType.InputCrate, at, false);
                    _sim.Items.Drop(at, Colony.Core.Industry.Catalog.Item(w), 1);
                }
            if (s.Kind == "meadhall" && Arg("--inn") != null) // its instruments (all but the harp: one player waits for it)
                foreach (var w in new[] { "horn", "drum" })
                {
                    var at = new TilePos(s.X + i++, s.Y, z);
                    rooms.Place(Colony.Core.Industry.PartType.InputCrate, at, false);
                    _sim.Items.Drop(at, Colony.Core.Industry.Catalog.Item(w), 1);
                }
            var cell = new TilePos(s.X + s.W - 1, s.Y + s.W - 1, z);
            for (int r = 1; r < s.Rank; r++) _sim.Commands.Execute(new Colony.Core.Commands.RaiseMonument(cell) { Player = 0 }); // dev mode: no asks
            for (int p = 0; p < kind.Perks.Count; p++)
                for (int l = 0; l < Math.Max(0, s.Rank - p); l++) _sim.Commands.Execute(new Colony.Core.Commands.BuyPerk(cell, p) { Player = 0 });
            _sim.Commands.Execute(new Colony.Core.Commands.DevSpawn(cell, kind.Good.Id, 40 + 50 * s.Rank) { Player = 0 }); // its store
        }
        rooms.InstantBuild = instant;
        var lib = new TilePos(c.X + 8, c.Y - 4, z);
        _sim.Commands.Execute(new Colony.Core.Commands.NameMonument(lib, "The Deep Lorehold"));
        if (_sim.Colonists.Count > 1) _sim.Commands.Execute(new Colony.Core.Commands.AppointKeeper(lib, _sim.Colonists[1].Id));
        var folk = _sim.Factions[0].Folk;
        _sim.Step();
        _sim.Commands.Execute(new Colony.Core.Commands.DevSpawn(new TilePos(c.X + 30, c.Y - 10, z), "folk", int.TryParse(Arg("--monument-folk"), out int mf) ? mf : 900));
        _sim.Commands.Execute(new Colony.Core.Commands.HoldFestival(new TilePos(c.X - 3, c.Y - 18, z)));
        // Staged: dev mode off again, so perks cost from the stores and ranks ask for everything they should.
        _sim.Commands.Execute(new Colony.Core.Commands.SetDevMode(false, false));
        int warm = int.TryParse(Arg("--monument-warm"), out int mw) ? mw : 1500;
        for (int i = 0; i < warm; i++) _sim.Step(); // folk walk over to gather
        if (Arg("--works") != null) _sim.Works.StageDemo(_sim, 0); // the library's shelves, the gallery's walls, the songbook
        if (Arg("--heroes") != null) _sim.Epithets.StageDemo(_sim, 0); // a few named heroes, with scars
        if (Arg("--ways") != null) _sim.Ways.StageDemo(_sim, 0); // a few customs kept, others leaned toward
        if (Arg("--council") != null) _sim.Council.StageDemo(_sim, 0); // four seats held, one petition granted, two asked
        if (Arg("--courts") != null) GD.Print("[courts] " + _sim.Nobility.StageDemo(_sim, 0) + "; " + _sim.Courts.StageDemo(_sim, 0)); // a small pyramid of nobles, two furnished courts
        if (Arg("--faith") != null) _sim.Faith.StageDemo(_sim, 0); // the temple dedicated, most of the colony devout, an omen
        if (Arg("--faith-folk") != null) GD.Print("[faith-folk] " + _sim.Faith.StageFolkDemo(_sim, 0)); // the temple given to the god of death, which asks for folk
        if (Arg("--inn") != null) GD.Print("[inn] " + _sim.Inn.StageDemo(_sim, 0)); // the mead hall open, merry, travellers staying, performers practised
        string look = Arg("--monument-look") ?? "library";
        var pick = sites.FirstOrDefault(s => s.Kind == look);
        if (pick.Kind != null) Selection.Select(new PickRoom(rooms.RoomAt(new TilePos(pick.X, pick.Y, z))!));
        if (Arg("--hero-inspect") != null && _sim.Colonists.FirstOrDefault(x => x.Epithet.Length > 0) is { } hero) { Selection.Select(new PickColonist(hero)); if (Arg("--inspect-tab") is { Length: > 0 } tab && _ui.Window("inspect") is UI.InspectorWindow tabbed) tabbed.ColonistTab = tab; }
        TilePos? courtAt = null;
        if (Arg("--court-inspect") != null && _sim.Courts.All.OrderByDescending(c => c.Grandeur).FirstOrDefault() is { } shown && _sim.Rooms.ById(shown.Room) is { } courtRoom) { Selection.Select(new PickRoom(courtRoom)); _ui.OpenWindow("inspect"); courtAt = courtRoom.Spot; } // the grandest court, selected and framed
        if ((Arg("--heraldry") ?? Arg("--ways-tab")) != null && _ui.Window("chronicle") is ChronicleWindow cw) { cw.Tab = Arg("--ways-tab") != null ? 3 : 2; _ui.OpenWindow("chronicle"); if (Arg("--chronicle-max") != null) { cw.Maximized = true; cw.Manager.Changed(); } }
        if (Arg("--faith-window") != null && _ui.Window("faith") is FaithWindow fw) { _ui.OpenWindow("faith"); if (Arg("--faith-max") != null) { fw.Maximized = true; fw.Manager.Changed(); } }
        if (Arg("--council-window") != null && _ui.Window("council") is CouncilWindow council) { _ui.OpenWindow("council"); if (Arg("--council-max") != null) { council.Maximized = true; council.Manager.Changed(); } if (int.TryParse(Arg("--council-page"), out int cpage)) council.Page = cpage; if (int.TryParse(Arg("--council-choose"), out int seat)) council.Choosing = seat; if (int.TryParse(Arg("--council-duty"), out int duty)) council.Duty = duty; if (int.TryParse(Arg("--council-scroll"), out int cscroll)) GetTree().CreateTimer(1.5).Timeout += () => council.Scroll.ScrollVertical = cscroll; }
        if (Arg("--inspect-max") != null && _ui.Window("inspect") is { } big) { _ui.OpenWindow("inspect"); big.Maximized = true; big.Manager.Changed(); } // the whole window on screen
        if (int.TryParse(Arg("--inspect-scroll"), out int iscroll))
            GetTree().CreateTimer(1.5).Timeout += () => { if (_ui.Window("inspect") is { } w) w.Scroll.ScrollVertical = iscroll; };
        _world.ViewLevel = z + 2;
        float zoom = float.TryParse(Arg("--folk-zoom"), out float fz) ? fz : 70f;
        float pitch = float.TryParse(Arg("--monument-pitch"), out float mp) ? mp : -62f;
        var centre = courtAt is { } courtSpot ? courtSpot.Offset(-10, 0, 0) : look == "hall" ? new TilePos(c.X + 32, c.Y - 13, z) // the first hall's hamlet
            : Arg("--monument-look") != null && pick.Kind != null ? new TilePos(pick.X + pick.W / 2, pick.Y + pick.W / 2, z) : new TilePos(c.X + 12, c.Y, z);
        _rig.Focus(SimSpace.TileCenter(centre), zoom, yaw: 180f, pitch: pitch);
        GD.Print($"Monument demo: {string.Join(", ", folk.Sites.Where(s => s.Kind != null).Select(s => $"{s.Room.Name} rank {s.Rank} reach {s.Reach} store {s.Room.Store} visitors {s.VisitorCount}"))}; {folk.Housed} folk housed, {folk.Gathering} gathering");
    }

    /// <summary>Dev only: flattens a pad of grass over soil at ground level g (edits tiles directly).</summary>
    private void LevelPad(int x0, int y0, int x1, int y1, int g, int clear = 16)
    {
        for (int y = y0; y <= y1; y++)
        for (int px = x0; px <= x1; px++)
        {
            if (!_sim.World.InBounds(px, y, g)) continue;
            for (int z = g - 3; z <= g; z++) _sim.World.Set(px, y, z, z == g ? TileType.Grass : TileType.Soil);
            // Everything above goes, up to the old surface (hills included), and so do plants that stood on the old
            // ground, higher or lower, which would be left floating or buried.
            int top = Math.Max(g + clear, _sim.World.GroundLevel(px, y) + 1);
            for (int z = g + 1; z <= top && z < _sim.World.Height; z++) _sim.World.Set(px, y, z, TileType.Air);
            for (int z = Math.Max(1, g - 48); z <= top + 1 && z < _sim.World.Height; z++) _sim.Flora.Remove(new TilePos(px, y, z), out _);
        }
    }

    /// <summary>
    /// Every workshop in a grid on a levelled pad, each holding every one of its stations in sizes 1-5 (one row
    /// per station), crates, tools and a lantern; a stockpile of raw resources so the first recipes run; and
    /// farm plots for each crop (glowcaps under a stone roof). <c>--showroom=ID</c> focuses one workshop, <c>=farms</c> the farms.
    /// </summary>
    private void ShowroomDemo(string focus)
    {
        var c = _sim.Colonists[0].Position;
        int g = c.Z - 1, cols = 4;
        const int cellW = 24, cellD = 22;
        var workshops = Colony.Core.Industry.Catalog.Workshops;
        int rows = (workshops.Count + cols - 1) / cols;
        int ox = c.X + 6, oy = c.Y - rows * cellD / 2;
        LevelPad(ox - 40, oy - 40, ox + cols * cellW + 30, oy + rows * cellD + 30, g); // wide margins: room for the camera
        var rooms = _sim.Rooms;
        rooms.InstantBuild = true; // a showroom, not a construction site
        int f = g + 1;
        TilePos? focusAt = null;
        for (int i = 0; i < workshops.Count; i++)
        {
            var w = workshops[i];
            int x0 = ox + i % cols * cellW, y0 = oy + i / cols * cellD;
            int stations = w.Stations.Count;
            int y1 = y0 + 4 * stations + 2;
            rooms.Paint(w, new TilePos(x0, y0, g), new TilePos(x0 + cellW - 3, y1, g));
            for (int s = 0; s < stations; s++)
            {
                int x = x0 + 1;
                for (int size = 1; size <= Colony.Core.Industry.PartInfo.MaxSize; size++)
                {
                    var placed = rooms.Place(w.Stations[s], new TilePos(x, y0 + 1 + s * 4, f), false, size);
                    // A station with several recipes makes its first two, the second at priority 8: the split shows.
                    if (placed != null && w.Stations[s].Recipes.Count > 1)
                    {
                        rooms.SetOrder(placed, w.Stations[s].Recipes[1], true);
                        rooms.SetPriority(placed, w.Stations[s].Recipes[1], 8);
                    }
                    x += Colony.Core.Industry.PartInfo.Footprint(w.Stations[s], size).W + 1;
                }
            }
            for (int k = 0; k < 4; k++) rooms.Place(Colony.Core.Industry.PartType.InputCrate, new TilePos(x0 + k, y1, f), false);
            for (int k = 0; k < 2; k++) rooms.Place(Colony.Core.Industry.PartType.OutputCrate, new TilePos(x0 + cellW - 3 - k, y1, f), false);
            rooms.Place(Colony.Core.Industry.PartType.ToolRack, new TilePos(x0 + 6, y1, f), false, 3);
            rooms.Place(Colony.Core.Industry.PartType.Lantern, new TilePos(x0 + 10, y1, f), false);
            if (w.Id == focus) focusAt = new TilePos(x0 + 10, y0 + 2 * stations, f);
        }
        rooms.InstantBuild = false;

        // Raw goods next to the colony, so the unskilled first recipes start running.
        int sx = ox - 11, sy = oy;
        _sim.Stockpiles.AddFloorBox(new TilePos(sx, sy, g), new TilePos(sx + 7, sy + 11, g));
        int slot = 0;
        foreach (var item in Colony.Core.Industry.Catalog.Items)
        {
            if (!item.IsRaw) continue;
            _sim.Items.Drop(new TilePos(sx + slot % 8, sy + slot / 8, f), item.Type, item.StackLimit);
            slot++;
        }
        // Farms: grain and herbs in the open, glowcaps under a stone roof.
        _sim.Farms.AddFloorBox(Colony.Core.Nature.PlantKind.Wheat, new TilePos(sx, sy + 13, g), new TilePos(sx + 7, sy + 16, g));
        _sim.Farms.AddFloorBox(Colony.Core.Nature.PlantKind.Herbs, new TilePos(sx, sy + 18, g), new TilePos(sx + 7, sy + 20, g));
        _sim.Farms.AddFloorBox(Colony.Core.Nature.PlantKind.Flax, new TilePos(sx + 9, sy + 13, g), new TilePos(sx + 14, sy + 20, g));
        _sim.Farms.AddFloorBox(Colony.Core.Nature.PlantKind.BerryBush, new TilePos(sx + 9, sy + 22, g), new TilePos(sx + 14, sy + 26, g));
        if (focus == "farms") focusAt = new TilePos(sx + 7, sy + 18, f);
        for (int y = sy + 22; y <= sy + 26; y++)
        for (int x = sx; x <= sx + 7; x++) _sim.World.Set(x, y, g + 4, TileType.Stone);
        _sim.Farms.AddFloorBox(Colony.Core.Nature.PlantKind.Glowcap, new TilePos(sx + 1, sy + 23, g), new TilePos(sx + 6, sy + 25, g));
        // A tree farm beside them: saplings of the local tree on its spots, half grown (they are felled and replanted as usual).
        _sim.Farms.AddFloorBox(Colony.Core.Nature.PlantKind.Grove, new TilePos(sx - 9, sy + 13, g), new TilePos(sx - 2, sy + 20, g));
        foreach (var cell in _sim.Farms.Cells)
            if (_sim.Farms.TryGet(cell, out var kind) && kind == Colony.Core.Nature.PlantKind.Grove && Colony.Core.Nature.Farms.IsGroveSpot(cell))
                _sim.Flora.Add(new Colony.Core.Nature.Plant(cell, _sim.Farms.GroveTree?.Invoke(cell) ?? Colony.Core.Nature.PlantKind.Oak, (byte)(60 + (cell.X * 37 + cell.Y * 11) % 150), (byte)(cell.X * 7 + cell.Y)));
        // Grown crops straight away, so the models show (they are harvested and resown as usual).
        foreach (var cell in _sim.Farms.Cells)
            if (_sim.Farms.TryGet(cell, out var crop) && crop != Colony.Core.Nature.PlantKind.Grove)
                _sim.Flora.Add(new Colony.Core.Nature.Plant(cell, crop, (byte)(80 + (cell.X * 37 + cell.Y * 11) % 176), (byte)(cell.X * 7 + cell.Y)));

        var at = focusAt ?? new TilePos(ox + cols * cellW / 2, oy + rows * cellD / 2, f);
        float zoom = float.TryParse(Arg("--demo-zoom"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float dz) ? dz
            : focusAt is null ? 70f : focus == "farms" ? 16f : 20f;
        // --showroom-at=X,Y: the camera on that offset (tiles) from the focus, to frame one row of stations.
        if (Arg("--showroom-at")?.Split(',') is [var ax, var ay] && int.TryParse(ax, out int sxo) && int.TryParse(ay, out int syo))
            at = at.Offset(sxo, syo, 0);
        float yaw = float.TryParse(Arg("--demo-yaw"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float dy) ? dy : 200f;
        _rig.Focus(SimSpace.TileCenter(at), zoom, yaw: yaw, pitch: -58f);
        // --inspect: the focused workshop selected, so Inspect shows it (its output cards).
        if (Arg("--inspect") != null && focusAt is { } sel && rooms.RoomAt(sel) is { } room)
        {
            Selection.Select(new PickRoom(room));
            _ui.OpenWindow("inspect");
            // --inspect-scroll=PX: scrolled down that far once it has built (a screenshot of its lower sections).
            if (int.TryParse(Arg("--inspect-scroll"), out int scroll))
                GetTree().CreateTimer(1.5).Timeout += () => { if (_ui.Window("inspect") is { } w) w.Scroll.ScrollVertical = scroll; };
            if (Arg("--inspect-max") != null && _ui.Window("inspect") is { } big) { big.Maximized = true; big.Manager.Changed(); } // the whole window on screen
        }
        // --showroom=farms --inspect[=grove|flax]: the grain field (or the tree farm, or the flax) selected in Inspect.
        else if (Arg("--inspect") is { } which && focus == "farms")
        {
            var cell = which switch { "grove" => new TilePos(sx - 9, sy + 13, f), "flax" => new TilePos(sx + 9, sy + 13, f), _ => new TilePos(sx, sy + 13, f) };
            Selection.Select(new PickZone(cell, true));
            _ui.OpenWindow("inspect");
            if (int.TryParse(Arg("--inspect-scroll"), out int scroll))
                GetTree().CreateTimer(1.5).Timeout += () => { if (_ui.Window("inspect") is { } w) w.Scroll.ScrollVertical = scroll; };
            if (Arg("--inspect-max") != null && _ui.Window("inspect") is { } big) { big.Maximized = true; big.Manager.Changed(); } // the whole window on screen
        }
        GD.Print($"Showroom: {workshops.Count} workshops, {rooms.All.Sum(r => r.Parts.Count)} parts, {_sim.Farms.Count} farm plots");
    }

    /// <summary>Fells the woods around the colony and zones a stockpile next to it.</summary>
    private void HaulDemo()
    {
        var c = _sim.Colonists[0].Position;
        int chopped = _sim.Designations.DesignateBox(new TilePos(c.X - 16, c.Y - 16, c.Z - 8), new TilePos(c.X + 16, c.Y + 16, c.Z + 8),
            Colony.Core.Orders.DesignationKind.Chop);
        // Only surface ground qualifies (a buried tile has no walkable cell above it), so a tall box is fine.
        int cells = _sim.Stockpiles.AddFloorBox(new TilePos(c.X - 7, c.Y - 3, c.Z - 6), new TilePos(c.X - 2, c.Y + 3, c.Z));
        _stairsDemoAt = c;
        GD.Print($"Haul demo: {chopped} trees to chop, {cells} stockpile cells");
    }

    /// <summary>--falls-demo: a block of rock beside the colony with a spring on top: water pours off its open edges.</summary>
    private void FallsDemo()
    {
        var c = _sim.Colonists.First(k => k.Faction == Player).Position;
        int g = _sim.World.GroundLevel(c.X, c.Y);
        int x0 = c.X + 6, y0 = c.Y - 3;
        for (int y = y0 - 4; y <= y0 + 10; y++)
        for (int x = x0 - 4; x <= x0 + 12; x++)
        {
            for (int z = g - 2; z <= g; z++) _sim.World.Set(new TilePos(x, y, z), TileType.Soil);
            for (int z = g + 1; z <= g + 10; z++) _sim.World.Set(new TilePos(x, y, z), TileType.Air);
            _sim.Flora.Remove(new TilePos(x, y, g + 1), out _);
        }
        for (int y = y0; y <= y0 + 6; y++)
        for (int x = x0; x <= x0 + 6; x++)
        for (int z = g + 1; z <= g + 6; z++) _sim.World.Set(new TilePos(x, y, z), TileType.Stone);
        _sim.Water.AddSpring(new TilePos(x0 + 3, y0 + 3, g + 7), 300, head: 1);
        for (int t = 0; t < 1500; t++) _sim.Step();
        var falls = new List<Colony.Core.Fluids.Fall>();
        _sim.Water.Falls(x0 - 2, y0 - 2, x0 + 8, y0 + 8, falls);
        GD.Print($"Falls demo: {falls.Count} falls off the block at ({x0},{y0})");
        _stairsDemoAt = new TilePos(x0 + 8, y0 + 3, g + 1);
    }

    /// <summary>
    /// <summary>
    /// --mist-demo: a tall mesa beside the colony, a step at its foot, and springs on top pouring off both: many big falls,
    /// played on until their mist (<see cref="Colony.Core.Fluids.Mist"/>) has built into banks round the foot.
    /// </summary>
    private void MistDemo()
    {
        var c = _sim.Colonists.First(k => k.Faction == Player).Position;
        int g = _sim.World.GroundLevel(c.X, c.Y);
        int x0 = c.X + 8, y0 = c.Y - 12;
        for (int y = y0 - 10; y <= y0 + 34; y++)
        for (int x = x0 - 14; x <= x0 + 30; x++)
        {
            for (int z = g - 2; z <= g; z++) _sim.World.Set(new TilePos(x, y, z), TileType.Soil);
            for (int z = g - 6; z <= g + 14; z++) _sim.Flora.Remove(new TilePos(x, y, z), out _); // trees rooted on any slope
            for (int z = g + 1; z <= g + 14; z++) _sim.World.Set(new TilePos(x, y, z), TileType.Air);
        }
        for (int y = y0; y <= y0 + 24; y++)
        for (int x = x0 + 8; x <= x0 + 20; x++)
        for (int z = g + 1; z <= g + (x < x0 + 11 ? 4 : 11); z++) _sim.World.Set(new TilePos(x, y, z), TileType.Stone);
        for (int k = 0; k < 4; k++) _sim.Water.AddSpring(new TilePos(x0 + 16, y0 + 3 + k * 6, g + 12), 600, head: 1);
        for (int t = 0; t < 2400; t++) _sim.Step();
        GD.Print($"Mist demo: {_sim.Mist.ActiveCells} misty cells, {_sim.Mist.Total} mist in all");
        _rig.Focus(SimSpace.TileCenter(new TilePos(x0 + 6, y0 + 12, g + 1)), 34f, yaw: 235f, pitch: -42f);
    }

    /// <summary>
    /// --trade-demo (with --colonies=2 or more): a trade depot by each colony's people, an agreed deal under way (our
    /// logs for their berries) and a fresh offer from the next colony waiting on us; opens Trade (F6). Commands only, so
    /// it works online too.
    /// </summary>
    /// <summary>
    /// --demo=war[:open]: the first people (not wild folk) goes to war with the colony and sends a war band at once, which
    /// plays on until it is on the map (and --war-ticks=N more, default 300); unless open, the first two colonists are put in
    /// swords, shields and padded armour and drafted at home. A stockpile of goods by the colony gives the raiders something
    /// to carry off, and a prison by the colony takes the raiders struck down and bound. The camera frames the colony; the
    /// Peoples window opens.
    /// </summary>
    private void WarDemo(string arg)
    {
        var civ = _sim.Civs.All.FirstOrDefault(c => !c.Wild && c.Sites.Any(s => s.Champions.Count > 0));
        if (civ is null) { GD.Print("[war-demo] needs a people with champions: start with --civs=1 or more"); return; }
        if (arg == "siege") { SiegeDemo(civ); return; }
        if (arg == "peoples") { FeudDemo(); return; }
        var mine = _sim.Colonists.Where(c => c.Faction == Player && !c.IsMachine && !c.IsChild).OrderBy(c => c.Id).ToList();
        if (mine.Count == 0) return;
        var home = mine[0].Position;
        int g = _sim.World.GroundLevel(home.X - 4, home.Y - 4);
        _sim.Commands.Execute(new Colony.Core.Commands.AddStockpile(new TilePos(home.X - 5, home.Y - 5, g), new TilePos(home.X - 3, home.Y - 3, g)) { Player = Player });
        _sim.Items.Drop(new TilePos(home.X - 4, home.Y - 4, g + 1), Colony.Core.Items.ItemType.Plank, 40);
        int pg = _sim.World.GroundLevel(home.X + 4, home.Y + 4); // a prison for the raiders struck down and bound
        _sim.Commands.Execute(new Colony.Core.Commands.PaintRoom("prison", new TilePos(home.X + 3, home.Y + 3, pg + 1), new TilePos(home.X + 6, home.Y + 6, pg + 1)) { Player = Player });
        if (arg != "open")
            foreach (var c in mine.Take(2))
            {
                foreach (var id in new[] { "sword", "padded_jerkin", "wooden_shield" }) c.PutOn(_sim, Colony.Core.Industry.Catalog.Item(id));
                _sim.Commands.Execute(new Colony.Core.Commands.SetDrafted(c.Id, true) { Player = Player });
            }
        var band = _sim.Civs.Wars.DevRaid(_sim, civ.Id, Player, march: 200);
        if (band is null) { GD.Print("[war-demo] no champions to send"); return; }
        for (int i = 0; i < 4000 && band.Leg == Colony.Core.Civs.BandLeg.Marching; i++) _sim.Step();
        int warm = int.TryParse(Arg("--war-ticks"), out int w) ? w : 300;
        for (int i = 0; i < warm; i++) _sim.Step();
        GD.Print($"[war-demo] {civ.Name}: a band of {band.Strength} came in at {band.Entry}, now {band.Leg}; {band.Members.Count} left, loot {band.LootWorth:0} marks; captives {_sim.Colonists.Count(c => c.IsCaptive)} ({_sim.Colonists.Count(c => c.IsCaptive && c.InPrison(_sim))} in the prison), carried off {_sim.Civs.Wars.Captives.Count}");
        // Framed on the raiders and the colony's people nearest them.
        var raiders = band.Members.Select(m => _sim.Colonists.FirstOrDefault(c => c.Id == m.Id)).Where(c => c != null).Select(c => c!.Position).ToList();
        var at = raiders.Count > 0 ? raiders[0] : home;
        var near = mine.OrderBy(c => Math.Abs(c.Position.X - at.X) + Math.Abs(c.Position.Y - at.Y)).First().Position;
        var mid = new TilePos((at.X + near.X) / 2, (at.Y + near.Y) / 2, Math.Max(at.Z, near.Z));
        float span = Math.Max(Math.Abs(at.X - near.X), Math.Abs(at.Y - near.Y));
        _rig.Focus(SimSpace.TileCenter(mid), Math.Clamp(span * 1.1f + 10f, 14f, 60f), yaw: 205f, pitch: -55f);
        if (Arg("--war-window") != null) _ui.OpenWindow("civs");
    }

    /// <summary>
    /// --demo=war:peoples: the first two peoples with champions go to war; the first sends a war band against the other's
    /// nearest site at once. Plays until the band is there and --war-ticks=N more (default 600), and frames that site's heart.
    /// </summary>
    private void FeudDemo()
    {
        var peoples = _sim.Civs.All.Where(c => !c.Wild && c.Sites.Any(s => s.Champions.Count > 0)).ToList();
        if (peoples.Count < 2) { GD.Print("[war-demo] needs two peoples with champions: start with --civs=2"); return; }
        var band = _sim.Civs.Wars.DevFeud(_sim, peoples[0].Id, peoples[1].Id, march: 200);
        if (band is null) { GD.Print("[war-demo] no champions to send"); return; }
        for (int i = 0; i < 4000 && band.Leg == Colony.Core.Civs.BandLeg.Marching; i++) _sim.Step();
        int warm = int.TryParse(Arg("--war-ticks"), out int w) ? w : 600;
        for (int i = 0; i < warm; i++) _sim.Step();
        var target = _sim.Civs.SiteById(band.TargetSite);
        GD.Print($"[war-demo] {peoples[0].Name} against {peoples[1].Name}: a band of {band.Strength} at {target?.Site.Name}, now {band.Leg}, {band.Members.Count} left; site now {target?.Civ.Name}'s, hold {target?.Site.SiegeHold}");
        _rig.Focus(SimSpace.TileCenter(target?.Site.Center ?? band.Goal), 34f, yaw: 205f, pitch: -55f);
        if (Arg("--war-window") != null) _ui.OpenWindow("civs");
    }

    /// <summary>
    /// --demo=war:siege: the colony declares war on a people and a squad of six of its colonists in plate with war axes
    /// stands on a street of that people's most peopled site, sent into its heart; the site calls its levy and its
    /// champions and levies come out to meet them. Plays --war-ticks=N (default 600) and frames the heart.
    /// </summary>
    private void SiegeDemo(Colony.Core.Civs.Civilization civ)
    {
        var site = civ.Sites.OrderByDescending(s => s.Folk(_sim)).First();
        _sim.Commands.Execute(new Colony.Core.Commands.Parley(civ.Id, Colony.Core.Civs.DiploAct.DeclareWar) { Player = Player });
        if (Arg("--war-raze") != null) _sim.Commands.Execute(new Colony.Core.Commands.SetWarAim(civ.Id, true) { Player = Player });
        var center = site.Center;
        var street = site.Roads.OrderBy(p => Math.Abs(Math.Max(Math.Abs(p.X - center.X), Math.Abs(p.Y - center.Y)) - 14)).FirstOrDefault(center);
        int squad = int.TryParse(Arg("--war-squad"), out int n) ? Math.Clamp(n, 1, 40) : 6;
        for (int k = 0; k < squad; k++)
        {
            var c = _sim.AddColonist(_sim.NameFor(Player, 0x5e9e + k, _sim.ColonistsEver), street, education: 1, faction: Player);
            c.AddToPack(Colony.Core.Industry.Catalog.Item("bread"), 2); // two days' eating: they hold the siege, not walk home
            foreach (var id in new[] { "war_axe", "plate_armor" }) c.PutOn(_sim, Colony.Core.Industry.Catalog.Item(id));
            _sim.Commands.Execute(new Colony.Core.Commands.SetDrafted(c.Id, true) { Player = Player });
        }
        _sim.Step();
        _sim.Commands.Execute(new Colony.Core.Commands.SquadMove(center) { Player = Player });
        int warm = int.TryParse(Arg("--war-ticks"), out int w) ? w : 600;
        for (int i = 0; i < warm; i++) _sim.Step();
        GD.Print($"[war-demo] siege of {site.Name}: levy {site.Levies.Count}, champions {site.Champions.Count}, hold {site.SiegeHold}, sacked day {site.SackedDay}, taken {!civ.Sites.Contains(site)}, ruins {_sim.Civs.Ruins.Count}, squad fed {string.Join(" ", _sim.Colonists.Where(k => k.Faction == Player && k.Drafted).Select(k => k.PackedMeals))}, colony houses {_sim.Factions[Player].Folk.Housed}, captives {_sim.Colonists.Count(c => c.IsCaptive)}, carried off {_sim.Civs.Wars.Captives.Count}");
        _rig.Focus(SimSpace.TileCenter(center), 34f, yaw: 205f, pitch: -55f);
        if (Arg("--war-window") != null) _ui.OpenWindow("civs");
    }

    private void TradeDemo()
    {
        if (_sim.ColonyCount < 2) { GD.Print("[trade-demo] needs --colonies=2 or more"); return; }
        int other = Player == 0 ? 1 : 0;
        foreach (int f in new[] { Player, other })
        {
            var c = _sim.Colonists.First(k => k.Faction == f).Position;
            int g = _sim.World.GroundLevel(c.X + 4, c.Y + 4);
            _sim.Commands.Execute(new Colony.Core.Commands.AddTradeDepot(new TilePos(c.X + 3, c.Y + 3, g - 3), new TilePos(c.X + 6, c.Y + 6, g + 3)) { Player = f });
        }
        static Colony.Core.Trade.TradeTerm T(int from, string item, int n) => new(from, item, n);
        _sim.Commands.Execute(new Colony.Core.Commands.ProposeTrade(other, new([T(Player, "logs", 8), T(other, "berries", 20)])) { Player = Player });
        _sim.Commands.Execute(new Colony.Core.Commands.AcceptTrade(_sim.Trades.All[^1].Id) { Player = other });
        _sim.Commands.Execute(new Colony.Core.Commands.ProposeTrade(Player, new([T(other, "bread", 12), T(Player, "logs", 6), T(Player, "stone", 10)])) { Player = other });
        _ui.OpenWindow("trade");
    }

    /// <summary>
    /// --demo=copy: levels ground beside the colony, plans a two-storey house with a carpentry marked out on its ground
    /// floor and a joinery bench making two things, copies the workshop (<see cref="Colony.Core.Orders.Copies"/>), lays
    /// one copy down turned beside it (blueprints, room, bench and orders) and leaves the copy in hand on the copy tool,
    /// its ghost under the middle of the screen (with <c>--mouse</c> at the centre) on clear ground (green) beyond.
    /// </summary>
    private void CopyDemo()
    {
        var c = _sim.Colonists.First(k => k.Faction == Player).Position;
        int g = _sim.World.GroundLevel(c.X, c.Y);
        int x0 = c.X + 3, y0 = c.Y - 2;
        for (int y = y0 - 3; y <= y0 + 10; y++)
        for (int x = x0 - 2; x <= x0 + 26; x++)
        {
            for (int z = g - 3; z < g; z++) _sim.World.Set(new TilePos(x, y, z), TileType.Soil);
            _sim.World.Set(new TilePos(x, y, g), TileType.Grass);
            for (int z = g + 1; z <= g + 6; z++)
            {
                _sim.World.Set(new TilePos(x, y, z), TileType.Air);
                _sim.Flora.Validate(new TilePos(x, y, z));
            }
            _sim.Flora.Remove(new TilePos(x, y, g + 1), out _);
        }
        GD.Print("[copy-demo] " + _sim.Commands.Execute(new Colony.Core.Commands.PlaceHouse(new TilePos(x0, y0, g), new TilePos(x0 + 5, y0 + 3, g), 2, 2, 1, 1, 1) { Player = Player }));
        GD.Print("[copy-demo] " + _sim.Commands.Execute(new Colony.Core.Commands.PaintRoom("carpentry", new TilePos(x0, y0, g), new TilePos(x0 + 5, y0 + 3, g)) { Player = Player }));
        var bench = new TilePos(x0 + 2, y0 + 1, g + 1);
        GD.Print("[copy-demo] " + _sim.Commands.Execute(new Colony.Core.Commands.PlacePart("carpentry.joinery_bench", bench, true, 1) { Player = Player }));
        _sim.Commands.Execute(new Colony.Core.Commands.SetMachineRecipe(bench, "rough_furniture", false) { Player = Player });
        _sim.Commands.Execute(new Colony.Core.Commands.SetRecipeOrder(bench, "spear", true, false) { Player = Player });
        _sim.Commands.Execute(new Colony.Core.Commands.SetRecipePriority(bench, "spear", 8, false) { Player = Player });
        if (_sim.Rooms.RoomAt(bench) is not { } room) { GD.Print("[copy-demo] no workshop"); return; }
        var copy = Colony.Core.Orders.Copies.Capture(_sim, Player, room);
        GD.Print($"[copy-demo] copied {room.Name}: {copy.Width}x{copy.Depth}x{copy.Height}, {copy.Describe()}");
        GD.Print("[copy-demo] " + _sim.Commands.Execute(new Colony.Core.Commands.PlaceCopy(copy, new TilePos(x0 + 8, y0, g + 1), 1) { Player = Player }));
        Tool.HoldCopy(copy, room.Name);
        // --copy-blocked: a boulder where the ghost stands, so it shows red with the cell in its way marked.
        if (Arg("--copy-blocked") != null) _sim.World.Set(new TilePos(x0 + 19, y0 + 2, g + 1), TileType.Stone);
        _rig.Focus(SimSpace.TileCenter(new TilePos(x0 + 19, y0 + 2, g)), float.TryParse(Arg("--demo-zoom"), out float zd) ? zd : 20f, yaw: 205f, pitch: -50f);
    }

    /// <summary>
    /// --house-demo[=STOREYS]: levels ground beside the colony, plans a house (2 storeys by default) with the House tool's
    /// command, drops the planks and thatch it needs and plays until it is built (or 60k ticks); a second house beside it
    /// stays planned, to show its blueprints. The camera frames both.
    /// </summary>
    private void HouseDemo(string storeysArg)
    {
        if (storeysArg == "materials")
        {
            MaterialsDemo();
            return;
        }
        if (storeysArg == "storeys")
        {
            StoreysDemo();
            return;
        }
        int storeys = int.TryParse(storeysArg, out int s) ? Math.Clamp(s, 1, Colony.Core.Orders.Houses.MaxStoreys) : 2;
        var c = _sim.Colonists.First(k => k.Faction == Player).Position;
        int g = _sim.World.GroundLevel(c.X, c.Y);
        int x0 = c.X + 3, y0 = c.Y - 2;
        for (int y = y0 - 2; y <= y0 + 8; y++)
        for (int x = x0 - 2; x <= x0 + 14; x++)
        {
            for (int z = g - 3; z < g; z++) _sim.World.Set(new TilePos(x, y, z), TileType.Soil);
            _sim.World.Set(new TilePos(x, y, g), TileType.Grass);
            for (int z = g + 1; z <= g + storeys + 3; z++)
            {
                _sim.World.Set(new TilePos(x, y, z), TileType.Air);
                _sim.Flora.Validate(new TilePos(x, y, z));
            }
            _sim.Flora.Remove(new TilePos(x, y, g + 1), out _);
        }
        _sim.Items.Drop(new TilePos(x0 - 2, y0 - 2, g + 1), Colony.Core.Items.ItemType.Plank, 150);
        _sim.Items.Drop(new TilePos(x0 - 1, y0 - 2, g + 1), Colony.Core.Items.ItemType.Plank, 150);
        _sim.Items.Drop(new TilePos(x0, y0 - 2, g + 1), Colony.Core.Items.ItemType.Fiber, 60);
        string built = _sim.Commands.Execute(new Colony.Core.Commands.PlaceHouse(new TilePos(x0, y0, g), new TilePos(x0 + 4, y0 + 3, g), storeys, 2, 1, 1) { Player = Player });
        GD.Print($"[house-demo] {built}");
        int t = 0;
        for (; t < 60_000 && _sim.Constructions.Count > 0; t++) _sim.Step();
        GD.Print($"[house-demo] built in {t} ticks; {_sim.Constructions.Count} pieces left; ground at {g}");
        for (int z = g; z <= g + storeys + 1; z++)
        {
            var mid = new TilePos(x0 + 1, y0 + 1, z);
            GD.Print($"[house-demo]   level {z}: {_sim.World.Get(mid)}, floor {_sim.World.FloorAt(mid)}, roof {_sim.World.RoofAt(mid)}, stair corner {_sim.World.Get(new TilePos(x0 + 4, y0 + 3, z))}");
        }
        GD.Print("[house-demo] " + _sim.Commands.Execute(new Colony.Core.Commands.PlaceHouse(new TilePos(x0 + 7, y0, g), new TilePos(x0 + 11, y0 + 3, g), storeys, 3, 2, 3) { Player = Player }));
        _rig.Focus(SimSpace.TileCenter(new TilePos(x0 + 6, y0 + 2, g + 1)), float.TryParse(Arg("--house-zoom"), out float zd) ? zd : 14f, yaw: 205f, pitch: -38f);
    }

    /// <summary>
    /// --house-demo=storeys: storeys added on top of finished buildings (the Add Storey tool's command), on levelled ground:
    /// a timber house with an upper storey jutting a cell out over two sides, a wide brick hall with a smaller storey on
    /// it (the hall's roof left round it as a lean-to), and a two-storey stone house with a third storey jutting two cells
    /// out; dormers on their roofs. Finished at once (dev). --house-yaw, --house-pitch, --house-zoom frame it.
    /// </summary>
    private void StoreysDemo()
    {
        var c = _sim.Colonists.First(k => k.Faction == Player).Position;
        int g = _sim.World.GroundLevel(c.X, c.Y);
        int x0 = c.X + 4, y0 = c.Y + 4;
        for (int y = y0 - 14; y <= y0 + 20; y++)
        for (int x = x0 - 14; x <= x0 + 36; x++)
        {
            for (int z = g - 3; z < g; z++) _sim.World.Set(new TilePos(x, y, z), TileType.Soil);
            _sim.World.Set(new TilePos(x, y, g), TileType.Grass);
            for (int z = g + 1; z <= g + 24; z++) // trees cleared well round, so the buildings show
            {
                _sim.World.Set(new TilePos(x, y, z), TileType.Air);
                _sim.Flora.Validate(new TilePos(x, y, z));
            }
            _sim.Flora.Remove(new TilePos(x, y, g + 1), out _);
        }
        string Run(Colony.Core.Commands.Command cmd)
        {
            string said = _sim.Commands.Execute(cmd with { Player = Player });
            GD.Print("[storeys-demo] " + said);
            return said;
        }
        void Finish()
        {
            _sim.Commands.Execute(new Colony.Core.Commands.SetDevMode(true, false) { Player = Player });
            for (int i = 0; i < 3 && _sim.Constructions.Count > 0; i++) _sim.Step(); // dev mode puts every planned piece up in a tick
            _sim.Commands.Execute(new Colony.Core.Commands.SetDevMode(false, false) { Player = Player });
        }
        // The ground floors: timber 4x4, brick 6x6, stone 4x4 of two storeys.
        Run(new Colony.Core.Commands.PlaceHouse(new TilePos(x0, y0, g), new TilePos(x0 + 3, y0 + 3, g), 1, 2, 1, 2, 1));
        Run(new Colony.Core.Commands.PlaceHouse(new TilePos(x0 + 8, y0, g), new TilePos(x0 + 13, y0 + 5, g), 1, 4, 3, 4, 2));
        Run(new Colony.Core.Commands.PlaceHouse(new TilePos(x0 + 18, y0, g), new TilePos(x0 + 21, y0 + 3, g), 2, 3, 2, 3, 1));
        Finish();
        // The storeys on top: jutting west and south a cell; smaller and set in; jutting east two cells.
        Run(new Colony.Core.Commands.AddStorey(new TilePos(x0 - 1, y0 - 1, g + 1), new TilePos(x0 + 3, y0 + 3, g + 1), 2, 1, 2, 1, 1));
        Run(new Colony.Core.Commands.AddStorey(new TilePos(x0 + 9, y0 + 1, g + 1), new TilePos(x0 + 12, y0 + 4, g + 1), 4, 3, 4, 1, 1));
        Run(new Colony.Core.Commands.AddStorey(new TilePos(x0 + 18, y0, g + 2), new TilePos(x0 + 23, y0 + 3, g + 2), 3, 2, 3, 1, 1));
        Finish();
        GD.Print($"[storeys-demo] {_sim.Constructions.Count} pieces left; dormers {_sim.Constructions.Dormers.Count}");
        int[] centres = { x0 + 1, x0 + 11, x0 + 20 };
        var focus = int.TryParse(Arg("--house-focus"), out int fi) ? new TilePos(centres[Math.Clamp(fi, 0, 2)], y0 + 2, g + 2) : new TilePos(x0 + 11, y0 + 2, g + 1);
        _rig.Focus(SimSpace.TileCenter(focus), float.TryParse(Arg("--house-zoom"), out float zd) ? zd : 24f,
            yaw: float.TryParse(Arg("--house-yaw"), out float yaw) ? yaw : 200f, pitch: float.TryParse(Arg("--house-pitch"), out float p) ? p : -30f);
    }

    /// <summary>
    /// --house-demo=materials: a row of finished buildings on levelled ground, one per wall material (log, rubble, plank,
    /// cut stone, brick) with its matching floor and roof, two windows a wall and two storeys (the third one storey, a
    /// window a wall), finished at once (dev); framed from the front. With --race=N they are drawn in that side's look.
    /// --house-yaw, --house-pitch, --house-zoom frame it; --house-focus=N centres the Nth.
    /// </summary>
    private void MaterialsDemo()
    {
        var c = _sim.Colonists.First(k => k.Faction == Player).Position;
        int g = _sim.World.GroundLevel(c.X, c.Y);
        int x0 = c.X + 3, y0 = c.Y + 3, n = Colony.Core.World.WallMaterials.Count;
        for (int y = y0 - 3; y <= y0 + 7; y++)
        for (int x = x0 - 3; x <= x0 + n * 6 + 2; x++)
        {
            for (int z = g - 3; z < g; z++) _sim.World.Set(new TilePos(x, y, z), TileType.Soil);
            _sim.World.Set(new TilePos(x, y, g), TileType.Grass);
            for (int z = g + 1; z <= g + 6; z++)
            {
                _sim.World.Set(new TilePos(x, y, z), TileType.Air);
                _sim.Flora.Validate(new TilePos(x, y, z));
            }
            _sim.Flora.Remove(new TilePos(x, y, g + 1), out _);
        }
        for (int m = 0; m < n; m++)
        {
            var (floor, roof) = Colony.Core.Orders.Houses.Matching(m);
            int bx = x0 + m * 6;
            GD.Print("[house-demo] " + _sim.Commands.Execute(new Colony.Core.Commands.PlaceHouse(new TilePos(bx, y0, g), new TilePos(bx + 3, y0 + 3, g),
                m == 2 ? 1 : 2, m, floor, roof, m == 2 ? 1 : 2) { Player = Player }));
        }
        _sim.Commands.Execute(new Colony.Core.Commands.SetDevMode(true, false) { Player = Player });
        _sim.Step(); // dev mode puts every planned piece up in a tick
        _sim.Commands.Execute(new Colony.Core.Commands.SetDevMode(false, false) { Player = Player });
        var focus = int.TryParse(Arg("--house-focus"), out int fi) ? new TilePos(x0 + Math.Clamp(fi, 0, n - 1) * 6 + 2, y0 + 2, g + 1) : new TilePos(x0 + n * 3 - 1, y0 + 2, g + 1);
        _rig.Focus(SimSpace.TileCenter(focus), float.TryParse(Arg("--house-zoom"), out float zd) ? zd : 22f,
            yaw: float.TryParse(Arg("--house-yaw"), out float yaw) ? yaw : 20f, pitch: float.TryParse(Arg("--house-pitch"), out float p) ? p : -32f);
    }

    /// <summary>
    /// --storage-demo: a stockpile with storage racks planned on it (planks and loose stone to fill it), and beside it a
    /// stone ceiling two levels over flat ground with one tile to dig and a scaffold to reach it. Plays until the racks
    /// are up and someone stands on the scaffold (or 20k ticks).
    /// </summary>
    private void StorageDemo(string mode)
    {
        var c = _sim.Colonists.First(k => k.Faction == Player).Position;
        int g = _sim.World.GroundLevel(c.X, c.Y);
        // Level the ground: soil up to g, grass on top, air above (plants on it go).
        void Flatten(int x0, int y0, int x1, int y1)
        {
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                for (int z = g - 3; z < g; z++) _sim.World.Set(new TilePos(x, y, z), TileType.Soil);
                _sim.World.Set(new TilePos(x, y, g), TileType.Grass);
                for (int z = g + 1; z <= g + 6; z++)
                {
                    _sim.World.Set(new TilePos(x, y, z), TileType.Air);
                    _sim.Flora.Validate(new TilePos(x, y, z));
                }
                _sim.Flora.Remove(new TilePos(x, y, g + 1), out _);
            }
        }
        int rx = c.X + 3, ry = c.Y + 3;
        Flatten(rx - 1, ry - 1, rx + 8, ry + 6);
        var a = new TilePos(rx, ry, g);
        _sim.Commands.Execute(new Colony.Core.Commands.AddStockpile(a, a.Offset(5, 3, 0)) { Player = Player });
        _sim.Commands.Execute(new Colony.Core.Commands.PlaceRacks(a.Offset(0, 1, 0), a.Offset(5, 1, 0), 3) { Player = Player });
        _sim.Commands.Execute(new Colony.Core.Commands.PlaceRacks(a.Offset(0, 2, 0), a.Offset(5, 2, 0), 1) { Player = Player });
        _sim.Items.Drop(new TilePos(rx + 2, ry + 5, g + 1), Colony.Core.Items.ItemType.Plank, 120);
        _sim.Items.Drop(new TilePos(rx + 6, ry + 5, g + 1), Colony.Core.Items.ItemType.Stone, 150);
        _sim.Items.Drop(new TilePos(rx + 7, ry + 1, g + 1), Colony.Core.Items.ItemType.Log, 60);

        // The ceiling: a 3x3 slab at g+3 held up by a pillar, its middle tile designated.
        int cx = c.X - 6, cy = c.Y + 4;
        Flatten(cx - 3, cy - 3, cx + 3, cy + 3);
        for (int y = cy - 1; y <= cy + 1; y++)
        for (int x = cx - 1; x <= cx + 1; x++) _sim.World.Set(new TilePos(x, y, g + 3), TileType.Stone);
        for (int z = g + 1; z <= g + 3; z++) _sim.World.Set(new TilePos(cx + 2, cy, z), TileType.Stone);
        var target = new TilePos(cx, cy, g + 3);
        _sim.Items.Drop(new TilePos(cx - 2, cy - 2, g + 1), Colony.Core.Agents.Colonist.ScaffoldItem, 1);

        // Racks first; then the ceiling job, played until someone stands on the scaffold.
        int t = 0;
        for (; t < 20_000 && _sim.Stockpiles.Racks.Count < 12; t++) _sim.Step();
        _sim.Commands.Execute(new Colony.Core.Commands.DesignateBox(target, target, Colony.Core.Orders.DesignationKind.Dig) { Player = Player });
        for (; t < 30_000 && !_sim.Colonists.Any(k => k.OnScaffold && k.WorkDone * 2 > k.WorkRequired); t++) _sim.Step();
        _stairsDemoAt = mode == "racks" ? new TilePos(rx + 3, ry + 5, g + 1) : new TilePos((rx + cx) / 2, cy, g + 1);
        if (mode == "racks") for (int k = 0; k < 6000; k++) _sim.Step(); // let the haulers fill the shelves
        if (mode == "racks")
        {
            // Show the UI at work: the zone selected in Inspect, a tool in hand, paused.
            Selection.Select(new PickZone(a.Offset(4, 3, 1), false));
            _ui.OpenWindow("inspect");
            _tool.SelectOrder(DesignationTool.ToolMode.Dig);
            _paused = true;
        }
        GD.Print($"Storage demo: {_sim.Stockpiles.Racks.Count} racks up, scaffold in use: {_sim.Colonists.Any(k => k.OnScaffold)}, after {t} ticks");
    }

    /// <summary>Designates a 1x1 stair shaft 6 levels down next to the colonists, with a small room at the bottom.</summary>
    private void StairsDemo()
    {
        var c = _sim.Colonists[0].Position;
        var a = new TilePos(c.X + 3, c.Y + 3, _sim.World.GroundLevel(c.X + 3, c.Y + 3));
        var bottom = a.Offset(0, 0, -5);
        _sim.Designations.DesignateStairs(a, bottom);
        _sim.Designations.DesignateBox(bottom.Offset(1, -1, 0), bottom.Offset(3, 1, 0));
        _stairsDemoAt = bottom.Offset(1, 0, 0);
        GD.Print($"Stairs demo: shaft at ({a.X},{a.Y}), levels {a.Z}..{bottom.Z}, room east of the bottom");
    }
}
