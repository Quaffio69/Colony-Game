using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Items;
using Colony.Core.World;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The game's Glyph UI: the HUD pill (colony, date, key stocks with daily trends, alerts, level, speed), the bar of
/// five categories (Orders: orders, zones; Build B: structures, workshops; Stats: colonists C, stocks I, chronicle L;
/// Manage: work J, housing H, military M, trade F6, stockpiles F8; Menu Esc), free windows (inspect V, F7 dev mode, F1
/// tests, F2 appearance, F3 help, F10 graphics), the status pill and the main menu (Esc when nothing is left to close).
/// Reads the sim; player actions go through the same calls the old menus made.
/// </summary>
public partial class GameUi : CanvasLayer
{
    public readonly Main Main;
    public ColonySim Sim => Main.Sim;
    /// <summary>The local player's colony: what the HUD and windows show.</summary>
    public int Me => Main.Player;
    public Colony.Core.Agents.Faction MyFaction => Sim.Factions[Me];
    /// <summary>This colony's colonists.</summary>
    /// <summary>The player's colonists (not porters: those are folk of the halls, shown there).</summary>
    public List<Colony.Core.Agents.Colonist> Mine => Sim.Colonists.Where(c => c.Faction == Me && !c.IsFolk).ToList();

    /// <summary>Goods this colony can use: loose, or in its own stockpiles, crates and sites.</summary>
    public bool Ours(TilePos p) =>
        (!Sim.Stockpiles.Contains(p) || Sim.Stockpiles.OwnerOf(p) == Me) && (Sim.Rooms.PartAt(p) is not { } part || part.Room.Faction == Me);
    public DesignationTool Tool => Main.Tool;
    private readonly GlyphManager _m;
    private readonly Dictionary<string, GlyphWindow> _windows = new();
    private readonly MainMenu _menu;
    private readonly SaveBox _saveBox = new() { Name = "SaveBox" };
    private BuildWindow _build = null!, _orders = null!;
    /// <summary>The orders ribbon above the dock (and its pill).</summary>
    public OrdersRibbon Ribbon { get; private set; } = null!;

    public GameUi(Main main)
    {
        Main = main;
        Layer = 5;
        // --ui-theme=ID: a theme for this run (hearth, orbit, glacier, midnight, phosphor, amber, paper; screenshots).
        if (ColonyGame.Main.Arg("--ui-theme") is { Length: > 0 } uiTheme)
        {
            GlyphTheme.EnsureLoaded();
            GlyphTheme.Options.Theme = uiTheme;
            GlyphTheme.Rebuild();
        }
        _m = new GlyphManager();
        AddChild(_m);
        _m.CancelPlacement = () => Tool.CancelPlacement();
        _m.EscapeFallback = () => ShowMenu(!_menu!.Visible);

        _orders = new BuildWindow(this, "orders", "Orders", "▼", "ore", "", [0, 1]);
        Add(_orders, Key.None); // its tools have their own keys (n dig, t chop, P stockpile ...)
        _build = new BuildWindow(this, "build", "Build", "◢", "warn", "B", [2, 3]);
        Add(_build, Key.B);
        var colonists = Add(new ColonistsWindow(this), Key.C);
        var stocks = Add(new StocksWindow(this), Key.I);
        var chronicle = Add(new ChronicleWindow(this), Key.L);
        var peoples = Add(new CivsWindow(this), Key.None); // the computer-run civilizations (Stats)
        var relics = Add(new RelicsWindow(this), Key.None); // every relic in the world (Stats)
        var production = Add(new ProductionWindow(this), Key.F11); // the production tree (Stats)
        var work = Add(new WorkWindow(this), Key.J);
        var housing = Add(new HousingWindow(this), Key.H);
        var military = Add(new MilitaryWindow(this), Key.M);
        Add(new DraftWindow(this), Key.None); // G (through the tool: G also ends squad orders)
        Add(new DowseWindow(this), Key.None); // the reading of the dowsing rods: opens when the dowser holds them out
        var trade = Add(new TradeWindow(this), Key.F6);
        var stockpiles = Add(new StockpileWindow(this), Key.F8);
        var council = Add(new CouncilWindow(this), Key.None); // the seats and their petitions (Manage)
        Add(new AppointWindow(this), Key.None); // the pop-up list of who may take a seat or title, best suited first, and of the roles a court may serve
        var faith = Add(new FaithWindow(this), Key.None); // the gods the colony knows, their believers and temples (Manage)
        // Free windows: Inspect follows the selection; the rest are reached from the main menu (and their F-keys).
        Add(new InspectorWindow(this), Key.V);
        if (GameInfo.DevBuild) Add(new TestsWindow(this), Key.F1); // developer builds only: it loads the test DLL from the source tree
        Add(new AppearanceWindow(this), Key.F2);
        Add(new HelpWindow(this), Key.F3);
        Add(new GraphicsWindow(this), Key.F10);
        Add(new SoundWindow(), Key.None); // volumes and alert options (main menu, the title's Settings)
        Add(new LetterWindow(this), Key.None); // a letter opened from the alert column
        Add(new DevWindow(this), Key.F7);

        // The bar: five big buttons, each opening its views one at a time above it (a ribbon switches between them).
        static HubView V(GlyphWindow w) => new(w.Title, w.Glyph, w.Tone, w);
        _m.Bar.Add(new HubCategory
        {
            Name = "Orders", Glyph = "▼", Tone = "ore",
            About = "Tell your people what to do with the land: dig, stairs, chop, gather, cancel; mark stockpiles, farms, homes and halls. Every order has its own key",
            Views = [new("Orders", "▼", "ore", _orders, 0), new("Zones", "≡", "good", _orders, 1)],
        });
        _m.Bar.Add(new HubCategory
        {
            Name = "Build", Glyph = "◢", Tone = "warn", Key = "B",
            About = "Put things up: houses, walls, doors, floors, roofs, waterworks, conveyors; workshops and their stations",
            Views = [new("Structures", "◢", "warn", _build, 0), new("Workshops", "□", "furn", _build, 1)],
        });
        _m.Bar.Add(new HubCategory
        {
            Name = "Stats", Glyph = "▃▅▇", Tone = "good",
            About = "How the colony is doing: its people, its stocks, the production tree of every good, what has happened, the peoples who share the world, and the relics abroad in it",
            Views = [V(colonists), V(stocks), V(production), V(chronicle), V(peoples), V(relics)],
        });
        _m.Bar.Add(new HubCategory
        {
            Name = "Manage", Glyph = "τ", Tone = "info",
            About = "Run the colony: who does which work, who lives where, fighters, the council, its gods, trade and stockpile settings",
            Views = [V(work), V(housing), V(military), V(council), V(faith), V(trade), V(stockpiles)],
        });
        _m.Bar.Add(new HubCategory
        {
            Name = "Menu", Glyph = "≡", Tone = "dim", Key = "Esc",
            About = "Save, load, multiplayer, graphics, appearance, help, dev mode and quit. The game waits while it is open",
            Click = () => ShowMenu(!_menu!.Visible),
        });

        BuildHud();
        Ribbon = new OrdersRibbon(this) { Name = "OrdersRibbon" };
        _m.AddChild(Ribbon);
        _m.AddChild(new Notices(this) { Name = "Notices" });
        // Marks over the world (talk icons over heads, the hovered hall's folk) go first: under the glass and the windows.
        var talk = new TalkIcons(this) { Name = "TalkIcons" };
        _m.AddChild(talk);
        _m.MoveChild(talk, 0);
        var hallTag = new HallTag(this) { Name = "HallTag" };
        _m.AddChild(hallTag);
        _m.MoveChild(hallTag, 1);
        Alerts = new AlertStack(this) { Name = "Alerts" }; // letters and ongoing problems down the right edge
        _m.AddChild(Alerts);
        _m.MoveChild(Alerts, 3); // under the windows (after the world marks and the backbuffer copy): a window opened over the column wins
        _m.AddChild(new BeltBubbles(this) { Name = "BeltBubbles" });
        _m.AddChild(new HoverCard(this) { Name = "HoverCard" });
        if (main != null)
        {
            // A click with no tool selects what is under the cursor and shows it in Inspect; Esc / a right click clears it.
            main.Tool.Clicked += tile =>
            {
                main.Selection.PickAt(tile, Me);
                if (main.Selection.Current != null && Window("inspect") is { IsShown: false } inspect) _m.Open(inspect);
            };
            main.Tool.NothingToCancel = () => main.Selection.Clear();
            main.Tool.DraftMenu = () => Toggle("draft");
            main.Tool.SelectedRoom = () => main.Selection.Current is PickRoom pr ? pr.Room : null; // Ctrl+C copies it
        }
        _m.AddChild(new ProfilerPanel(this) { Name = "Profiler" });
        _menu = new MainMenu(this);
        _m.Overlay.AddChild(_menu);
        _m.Overlay.AddChild(_saveBox); // over the menu too
        _m.Changed();
    }
    public GameUi() : this(null!) { }

    /// <summary>The alert column on the right edge (letters and ongoing problems).</summary>
    public AlertStack? Alerts { get; private set; }

    public override void _Ready()
    {
        AddChild(new Audio.Sfx { Name = "Sfx" }); // the buses, the sounds and their players
        GetTree().Root.ContentScaleFactor = GlyphTheme.Options.Scale;
    }

    private GlyphWindow Add(GlyphWindow w, Key key)
    {
        _windows[w.Id] = w;
        _m.Register(w, key);
        return w;
    }

    /// <summary>The Orders window (orders and zones): while it is up, the orders ribbon stays out of its way.</summary>
    public bool OrdersWindowShown => _orders.IsShown;

    /// <summary>Opens a bar window popped out of its slot (--float).</summary>
    public void PopOut(string id)
    {
        if (Window(id) is not { Category: not null } w) return;
        if (!w.IsShown) _m.Open(w);
        if (w.Docked) _m.PopOut(w);
    }

    /// <summary>Opens the Orders window (--orders).</summary>
    public void OpenOrders() => _m.Open(_orders);

    public bool MenuOpen => _m.MenuOpen;
    public GlyphWindow? Window(string id) => _windows.GetValueOrDefault(id);
    public void OpenWindow(string id) { if (Window(id) is { } w) _m.Open(w); }
    /// <summary>--clean-shot: hides every window for a screenshot of the world, without closing them (the saved layout
    /// stays as it was).</summary>
    public void HideWindowsForShot() { foreach (var w in _windows.Values) w.Visible = false; }
    public void Toggle(string id) { if (Window(id) is { } w) _m.Toggle(w); }
    public void ShowMenu(bool show, string page = "") => _menu.Show(show, page);
    /// <summary>Dev (--embark-shot): a click on the embark map at tile (x, y).</summary>
    public void DevPickLanding(int x, int y) => _menu.DevPickLanding(x, y);
    /// <summary>The box over the game while it saves (see <see cref="SaveBox"/>), its bar at <paramref name="progress"/> (0 to 1).</summary>
    public void ShowSaving(string title, string name, float progress) => _saveBox.Show(title, name, progress);
    public void HideSaving() => _saveBox.Close();
    public bool SavingShown => _saveBox.Visible;
    /// <summary>Making a new world failed or was stopped: the menu comes back to New colony saying why (null: stopped).</summary>
    public void MenuProblem(string? why) => _menu.GenerationFailed(why);
    /// <summary>The title screen: the HUD, bar and the rest hide; the menu shows the title.</summary>
    public void ShowTitle(string page = "")
    {
        _m.Title = true;
        _menu.Show(true, page);
    }
    public void ResetLayout() => _m.ResetLayout();

    /// <summary>--build-menu=WORKSHOP: opens Build on that workshop's room tab.</summary>
    public void OpenBuild(string workshopId)
    {
        var window = Colony.Core.Industry.Catalog.Cultures.Any(k => k.Id == workshopId) ? _orders : _build; // monuments are zoned (Orders, Zones)
        _m.Open(window);
        window.ShowWorkshop(workshopId);
    }

    // ---- HUD --------------------------------------------------------------------------------------------

    private Label _colony = null!, _date = null!, _level = null!, _terrain = null!, _net = null!;
    private GlyphBanner _banner = null!;
    private int _bannerOf = -1;
    private readonly List<HudStat> _stats = new();
    private HudStat _alerts = null!;
    private GlyphSegmented _speed = null!;

    private void BuildHud()
    {
        var row = _m.HudRow;
        _banner = new GlyphBanner(MyFaction.Banner, MyFaction.Race, 2, 1, "Your banner\nDesign it in the Chronicle (L), Heraldry");
        row.AddChild(_banner);
        row.AddChild(Space(1));
        _colony = G.Text("", "Hi", bold: true);
        _colony.MouseFilter = Control.MouseFilterEnum.Pass;
        _colony.WithBanner(() => Sim.ColonyCount > 1 ? $"Your colony, {MyFaction.Name} · F4: play the next" : $"Your colony, {MyFaction.Name}");
        row.AddChild(_colony);
        row.AddChild(Space(2));
        _date = G.Text("", "Dim");
        _date.MouseFilter = Control.MouseFilterEnum.Pass;
        _date.WithBanner(() => $"{Colony.Core.Lore.Calendar.Full(Sim.Tick, MyFaction.Race)}: day {Sim.Tick / Needs.Day + 1} · four seasons of {Balance.SeasonDays} days make a year ({string.Join(", ", Colony.Core.Industry.Catalog.Race(MyFaction.Race).Seasons)}) · a day is {Needs.Day / ColonySim.TicksPerSecond / 60} minutes at normal speed");
        row.AddChild(_date);
        row.AddChild(Space(2));
        _stats.Add(new HudStat("☺", "accent", () => Toggle("colonists")));
        _stats.Add(new HudStat("%", "good", () => Toggle("stocks")));
        _stats.Add(new HudStat("♣", "pine", () => Toggle("stocks")));
        _stats.Add(new HudStat("≡", "wood", () => Toggle("stocks")));
        _stats.Add(new HudStat("•", "rock", () => Toggle("stocks")));
        _stats.Add(new HudStat("♥", "bad", () => Toggle("colonists")));
        _stats.Add(new HudStat("⌂", "furn", () => Toggle("housing")));
        _stats.Add(new HudStat("Ω", "accent", () => Toggle("colonists"))); // folk in the halls
        foreach (var s in _stats)
        {
            row.AddChild(s);
            row.AddChild(Space(1));
        }
        _alerts = new HudStat("‼", "bad", () => OpenWindow("chronicle")) { Pill = true };
        row.AddChild(_alerts);
        row.AddChild(G.Spacer());
        _net = G.Text("", "Info");
        _net.MouseFilter = Control.MouseFilterEnum.Pass;
        _net.WithBanner(() => "Online play · Esc, Multiplayer: host, join or leave");
        row.AddChild(_net);
        row.AddChild(Space(2));
        _terrain = G.Text("", "Faint");
        row.AddChild(_terrain);
        row.AddChild(Space(2));
        _level = G.Text("", "Dim");
        _level.MouseFilter = Control.MouseFilterEnum.Pass;
        _level.WithBanner(() => "View level · tap Shift / Ctrl: up / down · drag with no tool · Z/X, PgDn/PgUp");
        row.AddChild(_level);
        row.AddChild(Space(2));
        _speed = new GlyphSegmented(["‖", "►", "►►", "►►►"], 1, i =>
        {
            if (i == 0) Main.Paused = true;
            else
            {
                Main.Paused = false;
                Main.SpeedIndex = i - 1;
            }
        })
        {
            Solid = true,
            BannerTips = true,
            Tips = ["Pause (Space)", $"Normal speed (1)", $"Fast: {Main.SpeedSteps[1]}x (2)", $"Fastest: {Main.SpeedSteps[2]}x (3)"],
        };
        row.AddChild(_speed);
    }

    private static Control Space(int cells) => new() { CustomMinimumSize = new Vector2(cells * GlyphTheme.Cw, 0), MouseFilter = Control.MouseFilterEnum.Ignore };

    // ---- History (daily trends) ------------------------------------------------------------------------

    /// <summary>Samples taken every eighth of a day: meals in store and totals of a few goods.</summary>
    public const int SamplesPerDay = 8;
    public readonly Dictionary<string, List<float>> History = new();
    private long _lastSample = -1;
    private int[] _totals = [];
    private double _hudIn;

    public int[] Totals => _totals;

    private void Sample()
    {
        _totals = Sim.Items.Totals(Ours);
        long step = Needs.Day / SamplesPerDay;
        if (_lastSample >= 0 && Sim.Tick - _lastSample < step) return;
        _lastSample = Sim.Tick;
        void Add(string key, float v)
        {
            if (!History.TryGetValue(key, out var list)) History[key] = list = new List<float>();
            list.Add(v);
            if (list.Count > SamplesPerDay * 4) list.RemoveAt(0);
        }
        Add("meals", Society.FoodInStore(Sim, Me));
        Add("log", Count(ItemType.Log));
        Add("plank", Count(ItemType.Plank));
        Add("stone", Count(ItemType.Stone));
        Add("people", Mine.Count);
        Add("mood", MyFaction.Society.Happiness * 100);
    }

    public int Count(ItemType t) => t.Index < _totals.Length ? _totals[t.Index] : 0;

    /// <summary>Change over the last day (or since the first sample).</summary>
    public float DailyChange(string key)
    {
        if (!History.TryGetValue(key, out var list) || list.Count < 2) return 0;
        int back = Math.Min(SamplesPerDay, list.Count - 1);
        return list[^1] - list[^(back + 1)];
    }

    public static string TimeOfDay(long tick)
    {
        long inDay = tick % Needs.Day;
        int minutes = (int)(inDay * 24 * 60 / Needs.Day);
        return $"{minutes / 60:00}:{minutes % 60:00}";
    }

    /// <summary>"7th of Ruby · 14:30", in the viewer's race's calendar.</summary>
    public static string Date(long tick) => $"{Colony.Core.Lore.Calendar.Date(tick, Colony.Core.Industry.Catalog.Skin)} · {TimeOfDay(tick)}";

    /// <summary>Recent alerts: threats and warnings (departures, deaths, raids, losses...) and cave-ins in the last day.</summary>
    public int AlertCount()
    {
        long since = Sim.Tick - Needs.Day;
        int n = Sim.Events.Count(e => e.Tick >= since && (e.Faction == Me || e.Faction < 0) &&
            (e.Kind == EventKind.News ? ChronicleWindow.IsAlert(e.Text) : AlertKinds.Of(e.Kind) >= Severity.Warning)); // News: an old save's untyped events
        n += Sim.RecentCaveIns.Count(c => c.Tick >= since);
        return n;
    }

    public override void _Process(double delta)
    {
        if (Main == null) return;
        if (Main.Test == null && Main.TakeRaceChoice())
        {
            int race = MultiplayerPrefs.Current.Race;
            Tool.Issue(new Colony.Core.Commands.ChooseRace(race)); // also when it already is: that fixes the side
        }
        if ((_hudIn -= delta) > 0) return;
        _hudIn = 0.2;
        if (Colony.Core.Industry.Catalog.Skin != MyFaction.Race) Reskin();
        Sample();
        UpdateHud();
        WatchDowse();
        if (Tool.LastAction is { } act && Tool.ActionSerial != _lastAction)
        {
            _lastAction = Tool.ActionSerial;
            GlyphStatus.Say(act);
        }
    }

    private int _lastAction;

    private int _dowseOpened = -1;
    private DesignationTool.ToolMode _dowseTool;

    /// <summary>The colony's dowser holds out the rods: the reading opens (once by itself; again when the rods tool is picked).</summary>
    private void WatchDowse()
    {
        var mode = Tool.Mode;
        bool picked = mode == DesignationTool.ToolMode.Dowse && _dowseTool != mode;
        _dowseTool = mode;
        if (Window("dowse") is not DowseWindow w) return;
        foreach (var d in Sim.Dowsings.All)
        {
            if (d.Faction != Me || d.Stage != Colony.Core.Orders.DowseStage.Waiting) continue;
            if (d.Id != _dowseOpened || picked && !w.IsShown)
            {
                _dowseOpened = d.Id;
                w.Begin(d.Id);
                if (!w.IsShown) OpenWindow("dowse");
            }
            return;
        }
    }

    /// <summary>The player's colony changed race (or another colony is played): names in its words, windows rebuilt.</summary>
    internal void Reskin()
    {
        Colony.Core.Industry.Catalog.Skin = MyFaction.Race;
        GlyphTheme.Rebuild();
    }

    private void UpdateHud()
    {
        if (Main.Test is { } test)
        {
            _colony.Text = "Test world";
            G.Retone(_colony, "Warn", bold: true);
        }
        else _colony.Text = Sim.ColonyCount > 1 ? $"{MyFaction.Name} ({Me + 1}/{Sim.ColonyCount})" : MyFaction.Name;
        if (_banner.Banner != MyFaction.Banner || _banner.Race != MyFaction.Race || _bannerOf != Me) { _bannerOf = Me; _banner.Show(MyFaction.Banner, MyFaction.Race, $"{MyFaction.Name}\n{Colony.Core.Lore.Heraldry.Blazon(MyFaction.Banner, MyFaction.Race)}. Design it in the Chronicle (L), Heraldry."); }
        _date.Text = Date(Sim.Tick);
        _date.Visible = _m.Cols > 110;

        int people = Mine.Count, children = Mine.Count(c => c.IsChild);
        int starving = Mine.Count(c => c.Starving), hungry = Mine.Count(c => c.Hungry);
        _stats[0].Set(people.ToString(), Math.Sign(DailyChange("people")), starving > 0,
            $"Colonists: {people}" + (children > 0 ? $" ({children} children)" : "") + (starving > 0 ? $", {starving} starving" : hungry > 0 ? $", {hungry} hungry" : "") + " · click: colonists");
        float days = Society.FoodDays(Sim, Me);
        _stats[1].Set(float.IsInfinity(days) ? "-" : $"{days:0.0}d", Math.Sign(DailyChange("meals")), days < 2,
            $"Food: {(float.IsInfinity(days) ? "nobody eats" : $"{days:0.0} days")} ({Society.FoodInStore(Sim, Me)} meals){(days < Needs.SettlerFoodDays ? $" · settlers come at {Needs.SettlerFoodDays:0} days" : "")}");
        _stats[2].Set(Count(ItemType.Log).ToString(), Math.Sign(DailyChange("log")), false, $"Logs: {Count(ItemType.Log)} ({DailyChange("log"):+0;-0;0}/day)");
        _stats[3].Set(Count(ItemType.Plank).ToString(), Math.Sign(DailyChange("plank")), false, $"Planks: {Count(ItemType.Plank)} ({DailyChange("plank"):+0;-0;0}/day)");
        _stats[4].Set(Count(ItemType.Stone).ToString(), Math.Sign(DailyChange("stone")), false, $"Stone: {Count(ItemType.Stone)} ({DailyChange("stone"):+0;-0;0}/day)");
        float mood = MyFaction.Society.Happiness;
        _stats[5].Set($"{mood * 100:0}%", Math.Sign(DailyChange("mood")), mood < Needs.Unhappy + 0.1f, $"Mood: {mood:P0} (goods standard {MyFaction.Society.Standard:P0}) · below {Needs.Unhappy:P0} for {Needs.UnhappyDaysToLeave} days, singles leave");
        int homeless = Mine.Count(c => !c.NoNeeds && c.Home == null);
        _stats[6].Set(homeless > 0 ? $"{homeless}!" : MyFaction.Housing.FreeBeds.ToString(), 0, homeless > 0,
            homeless > 0 ? $"{homeless} homeless · {MyFaction.Housing.FreeBeds} free beds in {MyFaction.Housing.All.Count} homes" : $"{MyFaction.Housing.FreeBeds} free beds in {MyFaction.Housing.All.Count} homes");
        var folk = MyFaction.Folk;
        _stats[7].Visible = folk.Districts.Count > 0;
        _stats[7].Set(folk.Total.ToString(), 0, folk.Waiting > 0 && !folk.RoadReachable(Sim),
            $"Folk: {folk.Housed} in {G.Plural(folk.Districts.Count, "hall")} (room for {folk.Capacity})" +
            (folk.OnTheMove > 0 ? $", {folk.OnTheMove} on the move" : "") + (folk.Waiting > 0 ? $", {folk.Waiting} waiting on the road" : "") +
            $" · prosperity {folk.Prosperity} · {folk.Recruited} sent you as colonists");
        int alerts = AlertCount();
        _alerts.Visible = alerts > 0;
        _alerts.Set(alerts.ToString(), 0, false, "Alerts today · click: chronicle");
        _level.Text = $"Level {WorldInfo.Level(Sim, Main.View.ViewLevel)}";
        _terrain.Text = Main.PendingSections > 0 ? $"building terrain {Main.PendingSections}" : !Sim.WaterReady ? "settling water…" : "";
        _speed.Index = Main.Paused ? 0 : Main.SpeedIndex + 1;
        _speed.Visible = Main.Client == null; // a guest runs at the host's pace
        _net.Text = Main.NetStatus;
        G.Retone(_net, _net.Text.StartsWith("Out of step") || _net.Text.StartsWith("Disconnected") ? "Bad" : "Info");
    }

}

/// <summary>A HUD resource: chip, bold value, ↑/↓ for the daily change; blinks bad when low; hover hint, click opens.</summary>
public partial class HudStat : GlyphControl
{
    private readonly string _glyph, _tone;
    private readonly Action _click;
    private string _value = "";
    private int _trend;
    private bool _warn, _hover;
    private string _tip = "";
    public bool Pill { get; init; }

    public HudStat(string glyph, string tone, Action click)
    {
        _glyph = glyph; _tone = tone; _click = click;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        MouseEntered += () => { _hover = true; GlyphStatus.Tip = GlyphStatus.Banner = _tip; QueueRedraw(); };
        MouseExited += () => { _hover = false; GlyphStatus.Tip = GlyphStatus.Banner = null; QueueRedraw(); };
    }
    public HudStat() : this("•", "dim", () => { }) { }

    public void Set(string value, int trend, bool warn, string tip)
    {
        _tip = tip;
        if (_hover) GlyphStatus.Tip = GlyphStatus.Banner = tip;
        if (value == _value && trend == _trend && warn == _warn && !warn) return;
        bool resize = value.Length != _value.Length || (trend != 0) != (_trend != 0);
        _value = value; _trend = trend; _warn = warn;
        if (resize) UpdateMinimumSize();
        QueueRedraw();
    }

    private int Cells => 2 + _value.Length + (_trend != 0 ? 1 : 0) + (Pill ? 1 : 0);
    public override Vector2 _GetMinimumSize() => new(Cells * Cw, Ch);

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
        {
            AcceptEvent();
            _click();
        }
    }

    public override void _Draw()
    {
        if (Pill) GlyphDraw.Round(this, new Rect2(0, Ch * 0.1f, Size.X, Ch * 0.8f), GlyphTheme.Tok("bad", 0.2f), Ch * 0.4f);
        else if (_hover) GlyphDraw.Round(this, new Rect2(-Cw * 0.3f, Ch * 0.1f, Size.X + Cw * 0.3f, Ch * 0.8f), GlyphTheme.Tok("text", 0.07f), Ch * 0.4f);
        float x = Pill ? Cw * 0.5f : 0;
        if (Pill) GlyphDraw.Glyph(this, _glyph, new Rect2(x, 0, Cw, Ch), Tok(_tone));
        else GlyphDraw.Chip(this, _glyph, new Vector2(x, 0), Tok(_tone));
        x += 2 * Cw;
        bool blink = _warn && (Time.GetTicksMsec() / 500) % 2 == 0;
        GlyphDraw.Text(this, _value, new Vector2(x, 0), _value.Length * Cw + 2, Pill ? Tok("bad") : blink ? Tok("bad") : Tok("text"), bold: true);
        x += _value.Length * Cw;
        if (_trend != 0) GlyphDraw.Glyph(this, _trend > 0 ? "↑" : "↓", new Rect2(x, 0, Cw, Ch), _trend > 0 ? Tok("good") : Tok("bad"));
    }

    public override void _Process(double delta)
    {
        if (_warn) QueueRedraw(); // blink
    }
}
