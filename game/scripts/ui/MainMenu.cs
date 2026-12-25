using System;
using System.Linq;
using Colony.Core.Procedural;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The main menu. The game opens on it as the title screen (<see cref="TitleScreen"/>: a live world behind, the name, a
/// column of entries, the pages in a panel beside it); in a game Esc opens it over a solid backdrop with Continue, New colony (seed and map
/// size), Save, Load, Multiplayer, Dev mode, Graphics, Appearance, Help, Tests & demos, Quit to title and Quit, when nothing
/// else is left to close.
/// In a game the sim waits while it is up; behind the title it runs.
/// </summary>
public partial class MainMenu : Control
{
    private readonly GameUi _ui;
    private readonly ColorRect _backdrop = new();
    private readonly GlyphPanel _panel = new() { Opaque = true };
    private readonly VBoxContainer _box = new();
    private string _page = "";
    private string? _problem;
    private int _hostColonies = 2;
    private LineEdit? _name, _address, _port;
    private int _size = 1, _colonies = 1;
    private LineEdit? _seed;
    /// <summary>
    /// The map sizes New colony offers, smallest first, each with what it asks of the machine: generation time and memory
    /// as measured (Ryzen 5 9600X; the bench's <c>gen</c> mode, plus the game's own views), and the machine it suits.
    /// </summary>
    private static readonly MapSize[] MapSizes =
    [
        new(512, "Small", "a few seconds", "1 GB", "any machine", 1, "quick to make, good for trying things"),
        new(1024, "Medium", "a few seconds", "1.5 GB", "any machine", 1.5, "room for a colony and a neighbour or two"),
        new(2048, "Large", "about 10 s", "2 GB", "most machines", 2, "the usual world: several peoples, seas and mountain ranges"),
        new(4096, "Huge", "about 25 s", "2.5 GB", "needs 8 GB (3 GB at its peak)", 3, "four times Large; far water rests until someone comes near"),
        new(8192, "Vast", "about 2 min", "4 GB", "needs 16 GB (7 GB at its peak)", 7, "sixteen times Large"),
        new(12288, "Immense", "about 4 min", "6 GB", "needs 32 GB to make (12 GB at its peak)", 12, "thirty-six times Large"),
        new(16384, "Colossal", "about 8 min", "9 GB", "needs 32 GB to make (19 GB at its peak)", 19, "sixty-four times Large: for 32 GB machines only, and slow to make"),
    ];
    private static readonly int[] Sizes = Array.ConvertAll(MapSizes, m => m.Side);
    private Label? _sizeNote, _sizeWarn;
    private Button? _start;
    /// <summary>The size whose memory warning Start was pressed through once: the next press makes it (-1: none).</summary>
    private int _armedSize = -1;
    /// <summary>The seed last started with: kept when making that world failed and New colony comes back.</summary>
    private string? _seedText;

    /// <summary>A map size; <c>PeakGb</c> is the most memory the game held making it from the menu (measured), what
    /// <see cref="MemoryWarning"/> weighs against the machine.</summary>
    private readonly record struct MapSize(int Side, string Name, string Make, string Memory, string Machine, double PeakGb, string What)
    {
        public string Note => $"{Side}² · {Make} to make · {Memory} of memory\n{char.ToUpperInvariant(Machine[0]) + Machine[1..]}";
    }

    /// <summary>The machine's memory in GB, as .NET sees it (--pretend-ram=GB tries the warnings; 0 if unknown).</summary>
    private static double MachineGb =>
        Main.Arg("--pretend-ram") is { } s && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double gb)
            ? gb : GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (double)(1L << 30);

    /// <summary>
    /// What making a size asks beyond this machine: none where its peak fits in three quarters of the memory (or the
    /// memory is unknown), a caution where it fits at all, else a warning that it may page and fail (Bad).
    /// </summary>
    private static (string Text, bool Bad)? MemoryWarning(MapSize m)
    {
        double ram = MachineGb;
        if (ram <= 0 || m.PeakGb <= ram * 0.75) return null;
        string name = m.Name.ToLowerInvariant(), world = $"{("aeiou".Contains(name[0]) ? "an" : "a")} {name} world";
        if (m.PeakGb <= ram)
            return ($"This machine has {ram:0} GB of memory and making {world} takes nearly all of it ({m.PeakGb:0} GB at its peak): close other programs first.", false);
        return ($"This machine has {ram:0} GB of memory, less than the {m.PeakGb:0} GB making {world} needs at its peak: it will page to disk, " +
                "take far longer and may run out of memory and fail. A smaller map is safer.", true);
    }

    /// <summary>The note and memory warning under the map sizes, and the Start button's label, for the size picked.</summary>
    private void ShowSizeNote()
    {
        var m = MapSizes[_size];
        if (_sizeNote != null && IsInstanceValid(_sizeNote)) _sizeNote.Text = m.Note;
        var warn = MemoryWarning(m);
        if (_sizeWarn != null && IsInstanceValid(_sizeWarn))
        {
            _sizeWarn.Visible = warn != null;
            _sizeWarn.Text = warn?.Text ?? "";
            G.Retone(_sizeWarn, warn?.Bad == true ? "Bad" : "Warn");
        }
        if (_start != null && IsInstanceValid(_start)) _start.Text = _armedSize == _size ? "Start anyway" : "Start";
    }

    /// <summary>Making a new world failed (Main.GenerateFrame): back to New colony, with why.</summary>
    public void GenerationFailed(string why)
    {
        Visible = true;
        _page = "new";
        _problem = why;
        _armedSize = -1;
        Build();
    }

    public MainMenu(GameUi ui)
    {
        _ui = ui;
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.FullRect);
        _backdrop.SetAnchorsPreset(LayoutPreset.FullRect);
        _backdrop.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(_backdrop);
        AddChild(_panel);
        _box.MouseFilter = MouseFilterEnum.Ignore;
        _panel.AddChild(_box);
        GlyphTheme.Changed += Restyle;
    }
    public MainMenu() : this(null!) { }

    public override void _ExitTree() => GlyphTheme.Changed -= Restyle;

    /// <summary>Dev: --menu-page=new (or load, save, multiplayer) opens the menu on that page, for screenshots; --menu-size=NAME
    /// picks a map size (Colossal ...) first.</summary>
    public override void _Ready()
    {
        if (Main.Arg("--menu-size") is { Length: > 0 } sz && Array.FindIndex(MapSizes, m => m.Name.Equals(sz, StringComparison.OrdinalIgnoreCase)) is >= 0 and var k) _size = k;
        if (Main.Arg("--menu-page") is { Length: > 0 } page && _ui?.Main != null) Callable.From(() => Show(true, page)).CallDeferred();
    }

    private void Restyle()
    {
        if (Visible) Build();
    }

    public void Show(bool show, string page = "")
    {
        if (!show && _ui.Main.Generating) return; // the loading screen stays until the new world opens
        if (!show && Title)
        {
            // The title has nothing to go back to: Esc (or Back) returns from a page to the column.
            if (_page != "" && _page != "loading" && !_ui.Main.Loading) Go("");
            return;
        }
        Visible = show;
        if (page != _page) _seedText = null;
        _page = page;
        if (show) Build();
    }

    /// <summary>The game is on the title screen (its world is only the backdrop).</summary>
    private bool Title => _ui.Main?.OnTitle == true;
    private TitleScreen? _titleScreen;
    /// <summary>The title stepped aside for a window (Settings' Graphics, Interface, Help): it comes back once all are closed.</summary>
    private bool _aside;
    private string _asideWindow = "";

    private void Build()
    {
        _backdrop.Color = GlyphTheme.Tok("bg");
        G.Clear(_box);
        float cw = GlyphTheme.Cw, ch = GlyphTheme.Ch;
        bool title = Title;
        _backdrop.Visible = !title;
        bool busy = _ui.Main.Generating || _page == "loading" || _ui.Main.Loading;
        if (title)
        {
            if (_titleScreen == null)
            {
                _titleScreen = new TitleScreen();
                AddChild(_titleScreen);
                MoveChild(_titleScreen, 1); // over the backdrop, under the panel
            }
            _titleScreen.Visible = true;
            _titleScreen.Set(TitleEntries(), shown: !busy);
            _titleScreen.Mark(_page switch { "new" => "New colony", "load" => "Load game", "multiplayer" => "Multiplayer", "settings" => "Settings", _ => "" });
            _panel.Visible = busy || _page != "";
        }
        else
        {
            if (_titleScreen != null) _titleScreen.Visible = false;
            _panel.Visible = true;
            var name = new Label { Text = "COLONY", HorizontalAlignment = HorizontalAlignment.Center, ThemeTypeVariation = "AccentBold" };
            name.AddThemeFontSizeOverride("font_size", GlyphTheme.FontSize * 4);
            _box.AddChild(name);
            var sub = G.Text("dig deep · build big · grow a people", "Dim", align: HorizontalAlignment.Center);
            _box.AddChild(sub);
            _box.AddChild(G.Text($"v{GameInfo.Version}", "Faint", align: HorizontalAlignment.Center));
            _box.AddChild(G.Gap(1.5f));
        }

        if (_ui.Main.Generating) BuildGenerating();
        else if (_page == "loading" || _ui.Main.Loading) BuildLoading();
        else if (_page == "save") BuildSave();
        else if (_page == "load") BuildLoad();
        else if (_page == "multiplayer") BuildMultiplayer();
        else if (_page == "new") BuildNewColony();
        else if (_page == "settings") BuildSettings();
        else if (!title)
        {
            if (_ui.Sim.DevMode || !_ui.MyFaction.RaceChosen) SideRow(applyNow: true); // a side is chosen once; dev mode switches it
            Item("Continue", "Primary", () => Show(false), "Back to the colony (Esc)");
            Item("New colony", "", () => Go("new"), "A fresh world: pick a seed and a map size");
            var save = Item("Save game", "", () => Go("save"), _ui.Main.Shareable ? "Save this game (F5 quicksaves)" : _ui.Main.Client != null ? "Only the host saves an online game" : "A test's world can't be saved");
            save.Disabled = !_ui.Main.Shareable || _ui.Main.Client != null;
            Item("Load game", "", () => Go("load"), "Pick up a saved game (F9 loads the newest)");
            Item(_ui.Main.Online ? "Multiplayer (online)" : "Multiplayer", "", () => Go("multiplayer"), "Several players' colonies in one world: host a game or join one");
            var sim = _ui.Sim;
            bool solo = sim.ColonyCount == 1 && !_ui.Main.Online;
            var dev = Item(sim.DevMode ? "Dev mode (on)" : "Dev mode", "", () =>
            {
                if (!sim.DevMode) _ui.Tool.Issue(new Colony.Core.Commands.SetDevMode(true, true));
                Show(false);
                _ui.OpenWindow("dev");
            }, solo ? "Build anything to test it: instant, free construction, orders done at once, spawn items and machines (F7)" : "Dev mode is for single-player games");
            dev.Disabled = !solo;
            _box.AddChild(G.Gap(0.5f));
            Item("Graphics", "", () => { Show(false); _ui.OpenWindow("graphics"); }, "The pixel-art look of the world: presets, lighting, outlines, effects (F10)");
            Item("Appearance", "", () => { Show(false); _ui.OpenWindow("appearance"); }, "Themes, fonts and effects of the interface (F2)");
            Item("Sound", "", () => { Show(false); _ui.OpenWindow("sound"); }, "Volumes (master, interface, alerts, world), mute, and whether a raid slows or pauses the game");
            Item("Help", "", () => { Show(false); _ui.OpenWindow("help"); }, "Keys, mouse and what the windows do (F3)");
            if (GameInfo.DevBuild) Item("Tests & demos", "", () => { Show(false); _ui.OpenWindow("tests"); }, "Developer: run tests, build demos (F1)");
            _box.AddChild(G.Gap(0.5f));
            var toTitle = Item("Quit to title", "", () => _ui.Main.QuitToTitle(), _ui.Main.Online ? "Leave the online game first (Multiplayer)"
                : _ui.Main.Shareable ? "Back to the title screen (the game is saved as Autosave first)" : "Back to the title screen");
            toTitle.Disabled = _ui.Main.Online;
            Item("Quit", "", () => GetTree().Quit(), "Leave the game (what happened since the last save is lost)");
        }

        _box.Position = new Vector2(3 * cw, 1.5f * ch);
        _box.Size = new Vector2(38 * cw, 0);
        Callable.From(Layout).CallDeferred();
    }

    /// <summary>The title's column: Continue (the newest save, named), New colony, Load, Multiplayer, Settings, Quit.</summary>
    private TitleScreen.Entry[] TitleEntries()
    {
        var main = _ui.Main;
        var saves = main.ListSaves();
        var list = new System.Collections.Generic.List<TitleScreen.Entry>();
        if (saves.Count > 0)
        {
            var (file, h) = saves[0];
            list.Add(new("Continue", $"{h.Name} · day {h.Tick / Colony.Core.Agents.Needs.Day + 1} · {Ago(h.SavedAt)}", "Pick up where you left off: the newest save.", () =>
            {
                _problem = main.LoadSave(file);
                Go(_problem == null ? "loading" : "load");
            }));
        }
        list.Add(new("New colony", null, "Found a colony in a fresh world: your side, the seed, the map's size and how the land lies.", () => Go("new")));
        list.Add(new("Load game", null, saves.Count > 0 ? $"Pick up any of your {G.Plural(saves.Count, "save", "saves")}." : "No saves yet: a game saves itself every second day, and F5 quicksaves.",
            () => Go("load"), saves.Count == 0));
        list.Add(new("Multiplayer", null, "Several players' colonies in one world: host a game or join one.", () => Go("multiplayer")));
        list.Add(new("Settings", null, "The look of the world, the interface, sound, keys and help.", () => Go("settings")));
        if (GameInfo.DevBuild) list.Add(new("Tests & demos", null, "Developer: run tests and build demos.", () => Aside("tests")));
        list.Add(new("Quit", null, "Leave the game.", () => GetTree().Quit()));
        return list.ToArray();
    }

    /// <summary>Settings: each opens its window over the world (on the title, which steps aside until it is closed).</summary>
    private void BuildSettings()
    {
        _box.AddChild(new GlyphSection("Settings"));
        Item("Graphics", "", () => Aside("graphics"), "The pixel-art look of the world: presets, lighting, outlines, effects (F10)");
        Item("Interface", "", () => Aside("appearance"), "Themes, fonts, sizes and effects of the interface (F2)");
        Item("Sound", "", () => Aside("sound"), "Volumes (master, interface, alerts, world), mute, and what a raid does to the game speed");
        Item("Keys & help", "", () => Aside("help"), "Keys, mouse and what the windows do (F3)");
        _box.AddChild(G.Para(Title ? "Each opens over the world; close it to come back here." : "Each opens over the colony.", "Faint"));
        _box.AddChild(G.Gap(0.5f));
        Item("Back", "", () => Go(""), "Back to the menu");
    }

    /// <summary>Opens a window; on the title the menu steps aside until no window is left open.</summary>
    private void Aside(string window)
    {
        if (Title) { _aside = true; _asideWindow = window; Visible = false; GlyphManager.Instance?.ShowDesk(true); }
        else Show(false);
        _ui.OpenWindow(window);
    }

    private void Layout()
    {
        if (!IsInsideTree()) return; // the scene reloaded (a game joined) before this deferred call ran
        float cw = GlyphTheme.Cw, ch = GlyphTheme.Ch;
        var inner = _box.GetCombinedMinimumSize();
        float width = Mathf.Max(38 * cw, Mathf.Ceil(inner.X / cw) * cw); // at least 38 columns, wider when a row needs it
        var size = new Vector2(width + 6 * cw, inner.Y + 3 * ch);
        var screen = GetViewportRect().Size;
        _panel.Size = size;
        _panel.Position = ((screen - size) / 2).Floor();
        // On the title a page opens beside the column (if it fits; else centred over it).
        if (Title && _titleScreen != null && _page is not ("" or "loading") && !_ui.Main.Generating && !_ui.Main.Loading)
        {
            // Right of the name if it fits there (the page stands clear of it); else beside the column, below the name.
            float x = Mathf.Max(_titleScreen.ColumnRight, _titleScreen.LogoRight) + 4 * cw;
            float top = 2 * ch;
            if (x + size.X > screen.X - 2 * cw) { x = _titleScreen.ColumnRight + 4 * cw; top = _titleScreen.LogoBottom + ch; }
            if (x + size.X <= screen.X - 2 * cw) _panel.Position = new Vector2(Mathf.Floor(x), Mathf.Floor(Mathf.Clamp((screen.Y - size.Y) / 2, top, Mathf.Max(top, screen.Y - size.Y - 2 * ch))));
        }
        _box.Size = new Vector2(width, inner.Y);
    }

    private Button Item(string text, string variation, Action pressed, string tip)
    {
        var b = G.Button(text, pressed, tip, variation);
        b.CustomMinimumSize = new Vector2(30 * GlyphTheme.Cw, GlyphTheme.Ch * 1.2f);
        b.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        _box.AddChild(b);
        _box.AddChild(G.Gap(0.35f));
        return b;
    }

    /// <summary>
    /// Multiplayer: your name; host this world (when others can rebuild it and it has free colonies) or a new one for
    /// 2-4 colonies; join a host by address. Online: who is in, and Leave.
    /// </summary>
    private void Go(string page)
    {
        if (page != _page) _seedText = null;
        _page = page;
        _problem = null;
        Build();
    }

    private static string Ago(long unixSeconds)
    {
        var age = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        return age.TotalMinutes < 1 ? "just now" : age.TotalHours < 1 ? $"{(int)age.TotalMinutes} min ago"
            : age.TotalDays < 1 ? $"{(int)age.TotalHours} h ago" : $"{(int)age.TotalDays} d ago";
    }

    private static string Describe(Colony.Core.Net.SaveGame s) =>
        $"day {s.Tick / Colony.Core.Agents.Needs.Day + 1} · {s.Settings.Width}² · {G.Plural(s.Settings.Colonies, "colony", "colonies")}";

    /// <summary>Save: a name (blank: the colony and day), Save; the saves there are, to overwrite one by name.</summary>
    private void BuildSave()
    {
        var main = _ui.Main;
        _box.AddChild(new GlyphSection("Save game"));
        var row = new HBoxContainer();
        row.AddChild(G.Text("Name", "Dim", cols: 9));
        var name = new LineEdit { PlaceholderText = $"{_ui.MyFaction.Name}, day {_ui.Sim.Tick / Colony.Core.Agents.Needs.Day + 1}", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddChild(name);
        _box.AddChild(row);
        _box.AddChild(G.Gap(0.5f));
        Item("Save", "Primary", () =>
        {
            _problem = main.SaveAs(name.Text);
            if (_problem == null)
            {
                GlyphStatus.Say("Saved");
                Show(false);
            }
            else Build();
        }, "Saves the world's recipe and every order given: small, and exact when loaded");
        var saves = main.ListSaves();
        if (saves.Count > 0)
        {
            _box.AddChild(G.Gap(0.5f));
            _box.AddChild(new GlyphSection("Overwrite"));
            foreach (var (_, header) in saves.Take(6))
            {
                var h = header;
                var r = new GlyphRow { Clickable = true };
                r.AddChild(G.Text(h.Name, cols: 18));
                r.AddChild(G.Text(Ago(h.SavedAt), "Faint", expand: true, align: HorizontalAlignment.Right));
                r.Pressed += () => name.Text = h.Name;
                r.MouseEntered += () => GlyphStatus.Tip = $"{h.Name}: {Describe(h)} · click to save over it";
                r.MouseExited += () => GlyphStatus.Tip = null;
                _box.AddChild(r);
            }
        }
        if (_problem != null) _box.AddChild(G.Para(_problem, "Bad"));
        _box.AddChild(G.Gap(0.5f));
        Item("Back", "", () => Go(""), "Back to the menu");
    }

    /// <summary>Load: every save, newest first (name, day, map, when), Load or delete (×).</summary>
    private void BuildLoad()
    {
        var main = _ui.Main;
        _box.AddChild(new GlyphSection("Load game"));
        var saves = main.ListSaves();
        if (saves.Count == 0) _box.AddChild(G.Para("No saves yet. Save from this menu, or press F5 in a game.", "Faint"));
        foreach (var (file, header) in saves.Take(12))
        {
            var (f, h) = (file, header);
            var r = new GlyphRow { Clickable = true };
            r.AddChild(new GlyphChip("≡", h.Name is "Autosave" or "Quicksave" ? "dim" : "accent"));
            var text = new VBoxContainer();
            text.AddChild(G.Text(h.Name, "Text", cols: 22));
            r.AddChild(text);
            r.AddChild(G.Text(Ago(h.SavedAt), "Faint", expand: true, align: HorizontalAlignment.Right));
            var del = G.Button("×", () => { main.DeleteSave(f); Build(); }, "Delete this save", "Ghost");
            r.AddChild(del);
            r.Pressed += () =>
            {
                _problem = main.LoadSave(f);
                Go(_problem == null ? "loading" : "load");
            };
            r.MouseEntered += () => GlyphStatus.Tip = $"{h.Name}: {Describe(h)} · click to load";
            r.MouseExited += () => GlyphStatus.Tip = null;
            _box.AddChild(r);
            _box.AddChild(G.Text("   " + Describe(h), "Faint"));
        }
        if (_problem != null) _box.AddChild(G.Para(_problem, "Bad"));
        _box.AddChild(G.Gap(0.5f));
        Item("Back", "", () => Go(""), "Back to the menu");
    }

    private GlyphBar? _loadBar;

    /// <summary>Loading: the save's name and a progress bar (the world is rebuilt in the background).</summary>
    private void BuildLoading()
    {
        _box.AddChild(new GlyphSection("Loading"));
        _box.AddChild(G.Text(_ui.Main.LoadingName ?? "", "Hi", bold: true, align: HorizontalAlignment.Center));
        _box.AddChild(G.Gap(0.5f));
        _loadBar = new GlyphBar(_ui.Main.LoadProgress, 0, "accent", "  0%");
        _box.AddChild(_loadBar);
        _box.AddChild(G.Para("Making the world and replaying every order given. Long games take a little while.", "Faint"));
    }

    public override void _Process(double delta)
    {
        if (_aside && !Visible && _ui.Window(_asideWindow) is not { IsShown: true })
        {
            _aside = false;
            GlyphManager.Instance?.ShowDesk(false);
            Show(true, _page);
        }
        if (Visible && _ui.Main.Generating) UpdateGenerating();
        if (!Visible || _loadBar == null || !IsInstanceValid(_loadBar) || !_loadBar.IsInsideTree()) return;
        float p = _ui.Main.LoadProgress;
        _loadBar.Set(p, $"{p * 100,3:0}%", "accent");
    }

    private void BuildMultiplayer()
    {
        var main = _ui.Main;
        _box.AddChild(new GlyphSection("Multiplayer"));
        if (main.Online)
        {
            _box.AddChild(G.Text(main.NetStatus, "Accent", align: HorizontalAlignment.Center));
            var players = main.Host?.Players ?? main.Client?.Players ?? [];
            // Every colony: who plays it, and whether they're here. A colony held for an absent player waits for them
            // (their own again when they rejoin, even from a save); the host can free it for a newcomer.
            foreach (var colony in _ui.Sim.Colonies) // computer-run civilizations are nobody's to play
            {
                var f = colony;
                bool here = players.Any(p => p.Faction == f.Id);
                var row = new HBoxContainer();
                row.AddChild(new GlyphKV("☺", ColonistView.FactionColor(f.Id), f.Name,
                    here ? $"{players.First(p => p.Faction == f.Id).Name} · here" : f.Claimed ? $"{f.Player} · away" : "free")
                { SizeFlagsHorizontal = SizeFlags.ExpandFill });
                if (main.Host is { } host && !here && f.Claimed && f.Id > 0)
                    row.AddChild(G.Button(" Free ", () => { host.Free(f.Id); Build(); }, $"Stop holding {f.Name} for {f.Player}: the next player to join may take it"));
                _box.AddChild(row);
            }
            _box.AddChild(G.Para("A player who leaves gets their own colony back when they rejoin, even after the game is saved and hosted again.", "Faint"));
            _box.AddChild(G.Gap(0.5f));
            Item("Leave", "", () => { main.LeaveOnline(); Build(); }, "Stop hosting, or leave the game you joined (this world stays open, offline)");
            Item("Back", "", () => Go(""), "Back to the menu");
            return;
        }

        LineEdit Field(string label, string text, string tip)
        {
            var row = new HBoxContainer();
            row.AddChild(G.Text(label, "Dim", cols: 9));
            var field = new LineEdit { Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            field.WithTip(tip);
            row.AddChild(field);
            _box.AddChild(row);
            _box.AddChild(G.Gap(0.25f));
            return field;
        }

        var prefs = MultiplayerPrefs.Current;
        _name = Field("Name", main.PlayerName, "What other players see (hosts know you by this computer's key, so changing it keeps your colony)");
        _port = Field("Port", (prefs.LastPort > 0 ? prefs.LastPort : Main.DefaultPort).ToString(), "The TCP port the host listens on (forward it on your router to play over the internet)");
        int Port() => int.TryParse(_port!.Text.Trim(), out int p) && p is > 0 and < 65536 ? p : Main.DefaultPort;
        void TakeName() { if (_name!.Text.Trim() is { Length: > 0 } n) main.PlayerName = n; }

        _box.AddChild(G.Gap(0.5f));
        _box.AddChild(new GlyphSection("Host"));
        var hostHere = Item("Host this world", "Primary", () =>
        {
            TakeName();
            _problem = main.HostGame(Port());
            Build();
        }, main.Shareable && _ui.Sim.ColonyCount > 1
            ? $"Others join this world as its other colonies ({_ui.Sim.Colonies.Skip(1).Count(c => !c.Claimed)} free" + (_ui.Sim.Colonies.Skip(1).Any(c => c.Claimed) ? $"; held for {string.Join(", ", _ui.Sim.Colonies.Skip(1).Where(c => c.Claimed).Select(c => c.Player))}, theirs again when they rejoin)" : ")")
            : "Only a world made by New colony (or Host a new world) with room for guests can be shared");
        hostHere.Disabled = !main.Shareable || _ui.Sim.ColonyCount < 2;
        var coloniesRow = new HBoxContainer();
        coloniesRow.AddChild(G.Text("Players", "Dim", cols: 9));
        coloniesRow.AddChild(new GlyphSegmented(["2", "3", "4"], _hostColonies - 2, i => _hostColonies = i + 2) { Tips = ["You and one guest", "You and two guests", "You and three guests"] });
        _box.AddChild(coloniesRow);
        _box.AddChild(G.Gap(0.35f));
        Item("Host a new world", "", () =>
        {
            TakeName();
            main.HostNewGame(new Random().Next(1, 999_999), Sizes[_size], _hostColonies, Port());
        }, $"A fresh {MapSizes[_size].Name.ToLowerInvariant()} ({Sizes[_size]}²) world with a colony for each player (map size as in New colony)");

        _box.AddChild(G.Gap(0.5f));
        _box.AddChild(new GlyphSection("Join"));
        SideRow(applyNow: false);
        if (prefs.LastAddress.Length > 0)
        {
            Item($"Rejoin {prefs.LastAddress}:{prefs.LastPort}", "Primary", () =>
            {
                TakeName();
                _problem = main.JoinGame(prefs.LastAddress, prefs.LastPort);
                if (_problem != null) Build();
            }, "Back to the last game you joined: you get your own colony again");
            _box.AddChild(G.Gap(0.35f));
        }
        _address = Field("Address", prefs.LastAddress.Length > 0 ? prefs.LastAddress : "127.0.0.1", "The host's address (their IP, or 127.0.0.1 for a game on this computer)");
        Item("Join", "Primary", () =>
        {
            TakeName();
            _problem = main.JoinGame(_address!.Text.Trim(), Port());
            if (_problem != null) Build();
        }, "Connect, receive the game so far and take your colony (the one you played before, else a free one; building the world takes a moment)");
        if (_problem != null) _box.AddChild(G.Para(_problem, "Bad"));
        _box.AddChild(G.Gap(0.5f));
        Item("Back", "", () => Go(""), "Back to the menu");
    }


    /// <summary>
    /// The side the player plays: dwarves (magic-working, homunculi for folk) or aliens (a stranded crew, pips for folk).
    /// A skin over the same game: picking one sets it for new and joined colonies and, in a game this player controls,
    /// turns their colony to it at once (the main page, shown only in dev mode or for a colony that has not chosen yet: a
    /// colony keeps the side it was founded as; the New colony and Join pages only pick for the next colony).
    /// </summary>
    private void SideRow(bool applyNow)
    {
        var prefs = MultiplayerPrefs.Current;
        var row = new HBoxContainer();
        row.AddChild(G.Text("Side", "Dim", cols: 9));
        // The playable sides (a people of the world's only, such as the kaijin, too in dev mode).
        var races = Colony.Core.Industry.Catalog.Races.Where(r => r.Playable || _ui.Sim.DevMode).ToArray();
        int shownRace = applyNow && _ui.Main.Test == null ? _ui.MyFaction.Race : prefs.Race;
        int shown = Math.Max(0, Array.FindIndex(races, r => r.Index == shownRace));
        row.AddChild(new GlyphSegmented(races.Select(r => r.Name).ToArray(), shown, k =>
        {
            int i = races[k].Index;
            prefs.Race = i;
            prefs.Save();
            if (applyNow && _ui.Main.Test == null && _ui.MyFaction.Race != i)
            {
                _ui.Tool.Issue(new Colony.Core.Commands.ChooseRace(i));
                GlyphTheme.Set(o => o.Theme = i == 1 ? "orbit" : "hearth");
            }
            Callable.From(Build).CallDeferred();
        })
        { Tips = races.Select(r => $"{r.Colonists} lead, {r.FolkPlural.ToLowerInvariant()} follow. {r.About}").ToArray() });
        _box.AddChild(row);
        _box.AddChild(G.Gap(0.35f));
    }
    private void BuildNewColony()
    {
        _box.AddChild(new GlyphSection("New colony"));
        if (_problem != null) { _box.AddChild(G.Para(_problem, "Bad")); _box.AddChild(G.Gap(0.35f)); }
        SideRow(applyNow: false);
        var seedRow = new HBoxContainer();
        seedRow.AddChild(G.Text("Seed", "Dim", cols: 9));
        // A rebuild while the page is open (a side picked, a failed world) keeps the seed; opening the page rolls a new one.
        _seed = new LineEdit { Text = _seedText ??= new Random().Next(1, 999_999).ToString(), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _seed.TextChanged += t => _seedText = t;
        seedRow.AddChild(_seed);
        seedRow.AddChild(G.Button(" Random ", () => _seed.Text = new Random().Next(1, 999_999).ToString(), "Roll a new seed"));
        _box.AddChild(seedRow);
        _box.AddChild(G.Gap(0.35f));
        var sizeRow = new HBoxContainer();
        sizeRow.AddChild(G.Text("Map", "Dim", cols: 9));
        sizeRow.AddChild(new GlyphSegmented(Array.ConvertAll(MapSizes, m => m.Name), _size, i =>
        {
            _size = i;
            ShowSizeNote();
        })
        {
            Tips = Array.ConvertAll(MapSizes, m => $"{m.Name} ({m.Side}²): {m.What}. {char.ToUpperInvariant(m.Make[0]) + m.Make[1..]} to make, {m.Memory} of memory; {m.Machine}"),
        });
        _box.AddChild(sizeRow);
        // The note and any memory warning wrap within the box (a long note used to run past its edge).
        var noteRow = new HBoxContainer();
        noteRow.AddChild(G.Text("", "Dim", cols: 9));
        var notes = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        _sizeNote = G.Para("", "Dim");
        _sizeWarn = G.Para("", "Warn");
        notes.AddChild(_sizeNote);
        notes.AddChild(_sizeWarn);
        noteRow.AddChild(notes);
        _box.AddChild(noteRow);
        _box.AddChild(G.Gap(0.35f));
        var coloniesRow = new HBoxContainer();
        coloniesRow.AddChild(G.Text("Colonies", "Dim", cols: 9));
        coloniesRow.AddChild(new GlyphSegmented(["1", "2", "3", "4"], _colonies - 1, i => _colonies = i + 1)
        {
            Tips = ["Just yours", "Two colonies in one world (F4 switches which you play, until online play)", "Three colonies", "Four colonies"],
        });
        _box.AddChild(coloniesRow);
        _box.AddChild(G.Gap(0.5f));
        BuildWorldOptions();
        BuildNeighbourOptions();
        _box.AddChild(G.Gap(1));
        _start = Item("Start", "Primary", () =>
        {
            // A size this machine may not hold: the first press arms it (the warning above says why), the second makes it.
            if (MemoryWarning(MapSizes[_size]) != null && _armedSize != _size)
            {
                _armedSize = _size;
                ShowSizeNote();
                return;
            }
            _armedSize = -1;
            _problem = null;
            int seed = int.TryParse(_seed!.Text.Trim(), out int s) ? s : _seed.Text.GetHashCode();
            _ui.Main.NewColony(seed, Sizes[_size], _colonies);
            Build();
        }, "Make the world and found the colony (the current one is not saved)");
        ShowSizeNote();
        Item("Back", "", () => Go(""), "Back to the menu");
    }

    /// <summary>
    /// The world options (Main.WorldOptions, kept for the session): climate, rain, seas, mountains and rivers. Each is
    /// one segmented row; the tips say what the generator does with it.
    /// </summary>
    private void BuildWorldOptions()
    {
        _box.AddChild(new GlyphSection("World"));
        var shape = Main.WorldOptions;
        void Row<T>(string label, T current, string[] names, string[] tips, Func<WorldShape, T, WorldShape> set) where T : struct, Enum
        {
            var row = new HBoxContainer();
            row.AddChild(G.Text(label, "Dim", cols: 9));
            var values = Enum.GetValues<T>();
            row.AddChild(new GlyphSegmented(names, Array.IndexOf(values, current), i => Main.WorldOptions = set(Main.WorldOptions, values[i])) { Tips = tips });
            _box.AddChild(row);
            _box.AddChild(G.Gap(0.35f));
        }
        Row("Climate", shape.Climate, ["Frozen", "Cold", "Temperate", "Warm", "Tropical"],
            ["Ice and tundra, snow down to the shore", "Taiga and tundra, snowy mountains",
             "Forests, grassland and taiga from south to north", "Grassland, savanna and woods", "Jungle, savanna and desert"],
            (s, v) => s with { Climate = v });
        Row("Rain", shape.Rainfall, ["Arid", "Dry", "Normal", "Wet"],
            ["Deserts and badlands, rivers only from the mountains", "Steppe and savanna, deserts in the rain shadows",
             "Wet windward slopes, drier lee sides", "Lush everywhere: forests, jungle and swamps"],
            (s, v) => s with { Rainfall = v });
        Row("Seas", shape.Oceans, ["None", "Coasts", "Seas", "Islands"],
            ["All land: rivers run off the edge of the map", "Mostly land, with a coast or two",
             "Continents and seas", "An archipelago: island arcs and volcanoes in open sea"],
            (s, v) => s with { Oceans = v });
        Row("Peaks", shape.Relief, ["Gentle", "Rolling", "Mountainous", "Alpine"],
            ["Low hills where the plates meet", "Hills and modest ranges", "Real ranges along the plate seams",
             "Towering, snowy ranges: lots of rock to dig into"],
            (s, v) => s with { Relief = v });
        Row("Rivers", shape.Rivers, ["Few", "Normal", "Many"],
            ["Only the big rivers", "Rivers where the rain gathers", "Streams and rivers everywhere"],
            (s, v) => s with { Rivers = v });
    }

    private static readonly int[] CivCounts = [0, 1, 2, 3, 4, 6];
    private static readonly int[] WildCounts = [0, 2, 4, 6, 8];

    /// <summary>
    /// The neighbours (Main.CivOptions, kept for the session; Host a new world uses them too): how many computer-run
    /// civilizations share the world, how hard they push, and how long they have been growing when you land.
    /// </summary>
    private void BuildNeighbourOptions()
    {
        _box.AddChild(G.Gap(0.15f));
        _box.AddChild(new GlyphSection("Neighbours"));
        var civs = Main.CivOptions;
        void Row(string label, int current, string[] names, string[] tips, Action<int> set)
        {
            var row = new HBoxContainer();
            row.AddChild(G.Text(label, "Dim", cols: 9));
            row.AddChild(new GlyphSegmented(names, current, set) { Tips = tips });
            _box.AddChild(row);
            _box.AddChild(G.Gap(0.35f));
        }
        Row("Peoples", Math.Max(0, Array.IndexOf(CivCounts, civs.Count)), Array.ConvertAll(CivCounts, n => n == 0 ? "None" : n.ToString()),
            ["No civilizations (champion-led peoples of many sites)", "One civilization of many sites", "Two civilizations", "Three civilizations",
             "Four civilizations", "Six civilizations (a crowded world: best on large maps)"],
            i => Main.CivOptions = Main.CivOptions with { Count = CivCounts[i] });
        Row("Wild folk", Math.Max(0, Array.IndexOf(WildCounts, civs.Wild)), Array.ConvertAll(WildCounts, n => n == 0 ? "None" : n.ToString()),
            ["No wild folk", "Two lone sites of wild homunculi and pips: burrows and hives, folk with nobody to lead them", "Four lone sites",
             "Six lone sites", "Eight lone sites"],
            i => Main.CivOptions = Main.CivOptions with { Wild = WildCounts[i] });
        Row("Pressure", (int)civs.Difficulty, ["Peaceful", "Easy", "Normal", "Hard"],
            ["They grow slowly, keep their distance and claim no land: their culture never blocks you",
             "They grow slowly and found few sites", "They grow at a steady pace and spread a site about a month",
             "They grow fast, found many sites and push their borders hard"],
            i => Main.CivOptions = Main.CivOptions with { Difficulty = (Colony.Core.Civs.CivDifficulty)i });
        Row("History", (int)civs.History, ["None", "Young", "Settled", "Ancient"],
            ["They land when you do: a monument and a hall each", "Twenty days ahead: young towns round their first monuments",
             "Sixty days ahead: towns with risen monuments, a daughter site or two", "A hundred and fifty days ahead: old realms of many sites (a longer wait to make the world)"],
            i => Main.CivOptions = Main.CivOptions with { History = (Colony.Core.Civs.CivHistory)i });
    }

    // ---- Making the world ------------------------------------------------------------------------------------

    private Label? _genTitle, _genDetail;
    private GlyphBar? _genBar;
    private TextureRect? _genMap;
    private VBoxContainer? _genDone;
    private int _genVersion = -1;
    private object? _genMapShown;
    private const int DoneRows = 10;

    /// <summary>
    /// The loading screen while a new world is made: a map of the world as it forms (plates, rain, erosion, biomes), the
    /// step under way with a line about it, the progress bar, and the steps finished with their times.
    /// </summary>
    private void BuildGenerating()
    {
        var main = _ui.Main;
        _box.AddChild(new GlyphSection("Making the world"));
        if (main.GenSettings is { } gs)
            _box.AddChild(G.Text($"seed {gs.Seed} · {gs.Width}² · {gs.Shape.Describe()}", "Faint", align: HorizontalAlignment.Center));
        _box.AddChild(G.Gap(0.5f));
        // The map on the left, the steps beside it (fits a 900-pixel-high window).
        var split = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        split.AddThemeConstantOverride("separation", (int)(GlyphTheme.Cw * 2));
        _box.AddChild(split);
        float side = 17 * GlyphTheme.Ch;
        var frame = new GlyphPanel { CustomMinimumSize = new Vector2(side + GlyphTheme.Cw * 2, side + GlyphTheme.Ch), SizeFlagsVertical = SizeFlags.ShrinkBegin };
        _genMap = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            Position = new Vector2(GlyphTheme.Cw, GlyphTheme.Ch * 0.5f),
            Size = new Vector2(side, side),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        frame.AddChild(_genMap);
        split.AddChild(frame);
        var steps = new VBoxContainer { CustomMinimumSize = new Vector2(38 * GlyphTheme.Cw, 0), MouseFilter = MouseFilterEnum.Ignore };
        split.AddChild(steps);
        _genTitle = G.Text("", "Accent", bold: true);
        steps.AddChild(_genTitle);
        _genDetail = G.Text("", "Dim");
        _genDetail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _genDetail.CustomMinimumSize = new Vector2(38 * GlyphTheme.Cw, 2 * GlyphTheme.Ch);
        steps.AddChild(_genDetail);
        steps.AddChild(G.Gap(0.35f));
        _genBar = new GlyphBar(0, 0, "accent", "  0%");
        steps.AddChild(_genBar);
        steps.AddChild(G.Gap(0.5f));
        _genDone = new VBoxContainer { CustomMinimumSize = new Vector2(0, DoneRows * GlyphTheme.Ch), MouseFilter = MouseFilterEnum.Ignore };
        steps.AddChild(_genDone);
        _genVersion = -1;
        _genMapShown = null;
        _genDoneCount = -1;
        UpdateGenerating();
    }

    private void UpdateGenerating()
    {
        if (_ui.Main.GenProgress is not { } p || _genTitle == null || !IsInstanceValid(_genTitle)) return;
        if (p.Version == _genVersion) return;
        _genVersion = p.Version;
        _genTitle.Text = p.Title.Length > 0 ? p.Title + "…" : "Ready";
        _genDetail!.Text = p.Detail;
        _genBar!.Set(p.Fraction, $"{p.Fraction * 100,3:0}%", "accent");
        if (p.MapWithChart is { } shown && !ReferenceEquals(shown.Map.Rgb, _genMapShown))
        {
            var (map, chart) = shown;
            _genMapShown = map.Rgb;
            if (chart != null) // from the valleys on: an old chart on parchment, the shape of the land and no more
            {
                var image = Image.CreateFromData(map.Width, map.Height, false, Image.Format.Rgba8, chart);
                image.GenerateMipmaps(); // (the ripples off the coast read the chart blurred)
                _genMap!.Texture = ImageTexture.CreateFromImage(image);
                _genMap.TextureFilter = TextureFilterEnum.LinearWithMipmaps;
                _genMap.Material ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/old_map.gdshader") };
                ((ShaderMaterial)_genMap.Material).SetShaderParameter("seed", (_ui.Main.GenSettings?.Seed ?? 0) % 97 * 1.37f);
            }
            else // the plates and the rain: the coloured relief
            {
                var image = Image.CreateFromData(map.Width, map.Height, false, Image.Format.Rgb8, map.Rgb);
                _genMap!.Texture = ImageTexture.CreateFromImage(image);
                _genMap.TextureFilter = TextureFilterEnum.Nearest;
                _genMap.Material = null;
            }
        }
        var done = p.Finished;
        if (done.Length == _genDoneCount) return;
        _genDoneCount = done.Length;
        G.Clear(_genDone!);
        for (int k = Math.Max(0, done.Length - DoneRows); k < done.Length; k++) // the last few, newest brightest
        {
            var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            row.AddChild(G.Text("✓ " + done[k].Title, k == done.Length - 1 ? "Text" : "Faint", expand: true));
            row.AddChild(G.Text($"{done[k].Milliseconds / 1000.0:0.0} s", "Faint", align: HorizontalAlignment.Right));
            _genDone!.AddChild(row);
        }
    }

    private int _genDoneCount = -1;

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton) AcceptEvent();
    }
}
