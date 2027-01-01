using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Orders;
using Colony.Core.World;
using Godot;

namespace ColonyGame.UI;

/// <summary>Colour of an item kind (its catalog colour), and a glyph for its category.</summary>
public static class ItemLook
{
    public static Color Color(ItemType t)
    {
        uint c = t.Def.Color;
        return new Color(((c >> 16) & 0xff) / 255f, ((c >> 8) & 0xff) / 255f, (c & 0xff) / 255f);
    }

    public static string Glyph(ItemType t)
    {
        if (t == ItemType.Log) return "♣";
        if (t == ItemType.Plank) return "≡";
        if (t == ItemType.Stone) return "•";
        if (t.Def.Nutrition > 0) return "%";
        return t.Def.Category switch
        {
            "raw" => "•",
            "material" => "≡",
            "metal" => "£",
            "component" => "÷",
            "textile" => "≈",
            "provision" => "¡",
            "culture" => "♦",
            "home" => "⌂",
            "knowledge" => "Θ",
            "arcane" => "☼",
            "mechanism" => "◘",
            "military" => "▲",
            "wonder" => "‼",
            _ => "•",
        };
    }
}

// ---- Colonists (C) ------------------------------------------------------------------------------------------

/// <summary>Everyone: what they do and their mood (Overview), food and rest (Needs), schooling and family (Family). Click to find.</summary>
public partial class ColonistsWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private int _tab, _selected = -1;
    private string _roster = "";
    private readonly List<(Colonist C, GlyphRow Row, Label A, Label B, GlyphBar Bar1, GlyphBar Bar2)> _rows = new();
    public static readonly string[] Tabs = ["Overview", "Needs", "Family"];

    public ColonistsWindow(GameUi ui) : base("colonists", "Colonists", "☺", "accent", "C")
    {
        _ui = ui;
        MinCols = 44;
        Default = new WindowState { X = 2, Y = 2, W = 66, H = 17 };
    }
    public ColonistsWindow() : this(null!) { }

    protected override void Build()
    {
        var bar = new HBoxContainer();
        bar.AddChild(new GlyphSegmented(Tabs, _tab, i => { _tab = i; _roster = ""; Tick(); }));
        bar.AddChild(G.Spacer());
        bar.AddChild(G.Button(" Find all ", _ui.Main.FocusHome, "Look at the colony (Home key)"));
        Header.AddChild(bar);
        Header.AddChild(G.Gap(0.25f));
        _roster = "";
    }

    public override void Tick()
    {
        var sim = _ui.Sim;
        string roster = _tab + ":" + string.Join(",", _ui.Mine.Select(c => c.Id) + "/" + _ui.Me);
        if (roster != _roster)
        {
            _roster = roster;
            BuildRows();
        }
        foreach (var r in _rows) Update(r);
    }

    private void BuildRows()
    {
        G.Clear(Content);
        _rows.Clear();
        var heads = new HBoxContainer();
        heads.AddChild(G.Text("", cols: 1));
        heads.AddChild(G.Text("NAME", "Dim", cols: 14));
        heads.AddChild(G.Text(_tab switch { 0 => "DOING", 1 => "FOOD", _ => "SCHOOLING" }, "Dim", cols: _tab == 1 ? 10 : 14));
        heads.AddChild(G.Text(_tab switch { 0 => "MOOD", 1 => "REST", _ => "FAMILY" }, "Dim", expand: true));
        Content.AddChild(heads);
        Content.AddChild(new GlyphSection("")); // a hairline under the column heads
        foreach (var c in _ui.Mine)
        {
            var colonist = c;
            var row = new GlyphRow { Clickable = true };
            row.AddChild(new GlyphChip(c.NoNeeds ? "◘" : "☺", c.IsCaptive ? new Color(0.72f, 0.7f, 0.62f) : GlyphTheme.Person(c.Id)));
            row.AddChild(G.Text(c.Name, c.IsCaptive ? "Dim" : c.Epithet.Length > 0 ? "Accent" : "Text", cols: 14));
            var a = G.Text("", "Dim", cols: _tab == 1 ? 0 : 14);
            var bar1 = new GlyphBar(0, 8, null, "100%");
            var bar2 = new GlyphBar(0, 8, null, "100%");
            var b = G.Text("", "Dim", expand: true);
            switch (_tab)
            {
                case 0: row.AddChild(a); row.AddChild(bar1); bar1.SizeFlagsHorizontal = SizeFlags.ExpandFill; break;
                case 1: row.AddChild(bar1); row.AddChild(bar2); row.AddChild(b); break;
                default: row.AddChild(a); row.AddChild(b); break;
            }
            row.Pressed += () =>
            {
                _selected = colonist.Id;
                _ui.Main.FocusOn(colonist.Position);
                _ui.Main.Selection.Select(new PickColonist(colonist)); // and show it in Inspect
                foreach (var r in _rows) r.Row.Selected = r.C.Id == _selected;
            };
            row.MouseEntered += () => GlyphStatus.Tip = $"{Colony.Core.Lore.Epithets.Called(_ui.Sim, colonist)}: {colonist.Describe()} · likes {colonist.DescribeLikes(_ui.Sim.Tick)}{(colonist.MistBonus > 0 ? " · enjoyed the falls' mist today" : "")} · click to find";
            row.MouseExited += () => GlyphStatus.Tip = null;
            row.Selected = c.Id == _selected;
            Content.AddChild(row);
            _rows.Add((c, row, a, b, bar1, bar2));
        }
    }

    /// <summary>What it is doing, in colour (GLYPH_UI.md 4b): in danger bad, idle warn, at work bright, resting or at leisure dim.</summary>
    public static string DoingTone(Colonist c) =>
        c.Downed || c.Starving ? "Bad" : c.Drafted ? "Warn" : c.IsMachine ? "Dim"
        : c.CurrentWork != null ? "Text"
        : !c.IsChild && c.Task == ColonistTask.None && c.State != ColonistState.Moving ? "Warn"
        : "Dim";

    public static string Doing(Colonist c) =>
        c.IsMachine ? (c.Driver != null ? "Driven" : "Parked")
        : c.IsChild && c.Task is ColonistTask.None or ColonistTask.Leisure ? "Playing"
        : c.Leisure is LeisureKind.Chat or LeisureKind.Waiting ? "Chatting"
        : c.Task == ColonistTask.Leisure ? "Leisure"
        : c.CurrentWork is { } w ? Colonist.WorkNames[(int)w]
        : c.Task == ColonistTask.Sleep ? "Sleeping"
        : c.Task == ColonistTask.Eat ? "Eating"
        : c.State == ColonistState.Moving ? "Walking"
        : "Idle";

    private void Update((Colonist C, GlyphRow Row, Label A, Label B, GlyphBar Bar1, GlyphBar Bar2) r)
    {
        var c = r.C;
        long tick = _ui.Sim.Tick;
        switch (_tab)
        {
            case 0:
                r.A.Text = Doing(c);
                G.Retone(r.A, DoingTone(c));
                if (c.NoNeeds) r.Bar1.Set(1, "  —", "faint");
                else r.Bar1.Set(c.Happiness, $"{c.Happiness * 100,3:0}%");
                break;
            case 1:
                if (c.NoNeeds)
                {
                    r.Bar1.Set(1, "  —", "faint");
                    r.Bar2.Set(1, "  —", "faint");
                }
                else
                {
                    float food = Math.Min(1, c.Satiety / (float)Needs.FullSatiety), rest = Math.Min(1, c.Rest / Needs.FullRest);
                    r.Bar1.Set(food, $"{food * 100,3:0}%");
                    r.Bar2.Set(rest, $"{rest * 100,3:0}%");
                }
                r.B.Text = c.NoNeeds ? "" : c.Home?.Name ?? "homeless";
                G.Retone(r.B, c.Home == null && !c.NoNeeds ? "Warn" : "Dim");
                break;
            default:
                r.A.Text = c.IsChild ? $"Child, {(tick - c.BornTick) / Needs.Day}d" : c.EducationName;
                r.B.Text = c.Spouse is { } s ? $"married to {s.Name}"
                    : c.IsChild ? "at home"
                    : c.InFamily ? "grown, at home"
                    : c.NoNeeds ? "" : "single";
                break;
        }
    }
}

// ---- Stocks (I) -------------------------------------------------------------------------------------------

/// <summary>What the colony has: food, materials and goods (stockpiled or not), and trends over the last days.</summary>
public partial class StocksWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private string _shown = "";

    public StocksWindow(GameUi ui) : base("stocks", "Stocks", "≡", "info", "I")
    {
        _ui = ui;
        MinCols = 30;
        Default = new WindowState { X = -2, Y = 2, W = 40, H = 22 };
    }
    public StocksWindow() : this(null!) { }

    protected override void Build() => _shown = "";

    public override void Tick()
    {
        var totals = _ui.Totals;
        float days = Society.FoodDays(_ui.Sim, _ui.Me);
        string key = string.Join(",", totals) + $"|{days:0.0}|{_ui.History.GetValueOrDefault("meals")?.Count}";
        if (key == _shown) return;
        _shown = key;
        G.Clear(Content);

        var food = G.Frame(Content, "Food", "good");
        food.AddChild(new GlyphKV("%", GlyphTheme.Tok("good"), "Days of food", float.IsInfinity(days) ? "-" : $"{days:0.0}", days < 2 ? "bad" : days < 5 ? "warn" : "good"));
        food.AddChild(new GlyphKV("%", GlyphTheme.Tok("good"), "Meals in store", Society.FoodInStore(_ui.Sim, _ui.Me).ToString()));
        var items = Enumerable.Range(0, totals.Length).Where(i => totals[i] > 0).Select(i => new ItemType((ushort)i)).ToList();
        foreach (var t in items.Where(t => t.Def.Nutrition > 0)) Add(food, t, totals);

        Group("Materials", GlyphStyle.Arms, items.Where(t => t.Def.Nutrition <= 0 && t.Def.Category is "raw" or "material" or "metal" or "component"), totals);
        Group("Goods", GlyphStyle.Craft, items.Where(t => t.Def.Nutrition <= 0 && t.Def.Category is not ("raw" or "material" or "metal" or "component")), totals);

        VBoxContainer? trends = null; // (framed once there is a trend to show)
        foreach (var (k, name, glyph, tone) in new[] { ("meals", "Meals", "%", "good"), ("log", "Logs", "♣", "pine"), ("plank", "Planks", "≡", "wood"), ("stone", "Stone", "•", "rock"), ("people", "Colonists", "☺", "accent") })
        {
            var list = _ui.History.GetValueOrDefault(k);
            if (list == null || list.Count < 2) continue;
            float d = _ui.DailyChange(k);
            var row = new HBoxContainer();
            row.AddChild(new GlyphChip(glyph, tone));
            row.AddChild(G.Text(name, "Dim", expand: true));
            row.AddChild(new GlyphSparkline(list.ToArray(), 16));
            row.AddChild(G.Text(d == 0 ? "0" : $"{d:+0;-0}", d > 0 ? "Good" : d < 0 ? "Bad" : "Dim", bold: d != 0, cols: 6, align: HorizontalAlignment.Right));
            (trends ??= G.Frame(Content, "Trends (3 days)", "info")).AddChild(row);
        }
        int loose = 0;
        foreach (var (p, pile) in _ui.Sim.Items.All) if (!_ui.Sim.Stockpiles.Contains(p)) loose += pile.Count;
        Content.AddChild(G.Gap(0.3f));
        Content.AddChild(new GlyphKV(null, default, "Lying about (not stockpiled)", loose.ToString(), loose > 0 ? "warn" : "dim"));
    }

    private void Group(string title, string hue, IEnumerable<ItemType> types, int[] totals)
    {
        var list = types.ToList();
        if (list.Count == 0) return;
        var body = G.Frame(Content, title, hue, list.Count.ToString());
        foreach (var t in list) Add(body, t, totals);
    }

    private static void Add(Node into, ItemType t, int[] totals) =>
        into.AddChild(new GlyphKV(ItemLook.Glyph(t), ItemLook.Color(t), t.Name, totals[t.Index].ToString()) { MouseFilter = MouseFilterEnum.Pass }
            .WithBanner(() => $"{t.Name}: {t.Def.Weight:0.#} kg each, {t.Def.CarryLimit} a load{(t.Def.Source is { } s ? $" · from {s}" : "")}"));
}


// ---- Chronicle (L) ----------------------------------------------------------------------------------------

/// <summary>
/// The colony's book of history and its news, newest at the bottom (stays there unless scrolled up). History: the
/// chronicle's entries by era (docs/design/culture.md), the great ones starred; name the era or begin a new one in the
/// header. News: the passing news and cave-ins.
/// </summary>
public partial class ChronicleWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private long _lastTick = -1;
    private int _lastCount = -1;
    private int _tab; // 0 history, 1 news, 2 heraldry, 3 ways
    private int _lastVersion = -1, _lastMe = -1;
    private HBoxContainer _eraRow = null!;
    private LineEdit _eraName = null!;
    public static readonly string[] Tabs = ["History", "News", "Heraldry", "Ways"];

    public ChronicleWindow(GameUi ui) : base("chronicle", "Chronicle", "‼", "bad", "L")
    {
        _ui = ui;
        MinCols = 30;
        StickToBottom = true;
        Default = new WindowState { X = -2, Y = 25, W = 56, H = 12 };
    }
    public ChronicleWindow() : this(null!) { }

    /// <summary>Which tab shows (0 history, 1 news, 2 heraldry, 3 ways): set before it opens (the demos).</summary>
    public int Tab { get => _tab; set => _tab = Math.Clamp(value, 0, Tabs.Length - 1); }

    protected override void Build()
    {
        _lastCount = -1;
        _lastVersion = -1;
        _heraldryKey = _waysKey = long.MinValue;
        var bar = new HBoxContainer();
        bar.AddChild(new GlyphSegmented(Tabs, _tab, i => { _tab = i; _lastCount = -1; _lastVersion = -1; _heraldryKey = _waysKey = long.MinValue; _eraRow.Visible = i == 0; Tick(); }));
        Header.AddChild(bar);
        _eraRow = new HBoxContainer { Visible = _tab == 0 };
        _eraName = new LineEdit { PlaceholderText = "Name the era", MaxLength = Colony.Core.Lore.Chronicle.EraNameMax, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CaretBlink = true };
        void Name(bool begin)
        {
            if (_eraName.Text.Trim().Length == 0) { GlyphStatus.Say(begin ? "Give the new era a name first" : "Type the era's new name first"); return; }
            _ui.Tool.Issue(new Colony.Core.Commands.NameEra(_eraName.Text, begin));
            _eraName.Text = "";
            _eraName.ReleaseFocus();
        }
        _eraName.TextSubmitted += _ => Name(false);
        _eraRow.AddChild(_eraName);
        _eraRow.AddChild(G.Button(" Rename ", () => Name(false), "Give the era the colony is in now this name", "Ghost"));
        _eraRow.AddChild(G.Button(" New era ", () => Name(true), "Begin a new era from today, by this name: what happens from now on is written under it", "Ghost"));
        Header.AddChild(G.Gap(0.2f));
        Header.AddChild(_eraRow);
        Header.AddChild(G.Gap(0.25f));
    }

    public override void Tick()
    {
        if (_tab == 0) TickHistory();
        else if (_tab == 2) TickHeraldry();
        else if (_tab == 3) TickWays();
        else TickNews();
    }

    private void TickHistory()
    {
        var book = _ui.Sim.Chronicle;
        int version = unchecked(book.Version * 31 + _ui.Sim.Works.Version * 7 + _ui.Sim.Colonists.Count);
        if (version == _lastVersion && _ui.Me == _lastMe) return;
        _lastVersion = version;
        _lastMe = _ui.Me;
        var eras = book.Eras(_ui.Me);
        _eraName.PlaceholderText = $"Name the era ({eras[^1].Name})";
        G.Clear(Content);
        var entries = book.Of(_ui.Me).ToList();
        if (entries.Count > 0)
        {
            int set = entries.Count(e => book.KeepingOf(_ui.Sim, e) == Colony.Core.Lore.Keeping.Written), gone = entries.Count(e => book.KeepingOf(_ui.Sim, e) == Colony.Core.Lore.Keeping.Forgotten);
            Content.AddChild(G.Para($"{set} of {entries.Count} moments set down in tomes{(gone > 0 ? $", {gone} forgotten" : "")}. What is not written lives only in the memories of those who were there: a library's scribes write it down.", set == entries.Count ? "Good" : "Dim"));
        }
        for (int k = 0; k < eras.Count; k++)
        {
            var era = eras[k];
            Content.AddChild(new GlyphSection($"{era.Name} · from the {Colony.Core.Lore.Calendar.Full(era.Tick, Catalog.Skin)}"));
            int era_ = k;
            var these = entries.Where(e => e.Era == era_).ToList();
            if (these.Count == 0) Content.AddChild(G.Para(k == eras.Count - 1 ? "Nothing written in this era yet." : "Nothing was written in this era.", "Faint"));
            foreach (var e in these) Content.AddChild(EntryRow(e));
        }
        if (entries.Count == 0)
            Content.AddChild(G.Para("The colony's history is written here as it happens: its founding, deaths, great works, wars, relics, great beasts slain.", "Faint"));
    }

    private GlyphRow EntryRow(Colony.Core.Lore.ChronicleEntry e)
    {
        var sim = _ui.Sim;
        var keeping = sim.Chronicle.KeepingOf(sim, e);
        bool lost = keeping == Colony.Core.Lore.Keeping.Forgotten;
        var (glyph, tone) = lost ? ("·", "faint") : e.Weight switch { 3 => ("★", "accent"), 2 => ("♦", "hi"), _ => ("•", "dim") };
        var row = new GlyphRow { Clickable = e.At.HasValue || e.Subjects.Length > 0 };
        row.AddChild(new GlyphChip(glyph, tone));
        var text = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        text.AddChild(G.Text(e.Title, lost ? "Faint" : e.Weight == 3 ? "Accent" : "Text", bold: e.Weight >= 2 && !lost));
        string date = Colony.Core.Lore.Calendar.Full(e.Tick, Catalog.Skin);
        var tome = sim.Works.About(e.Faction, e.Id).FirstOrDefault(w => w.Form == Colony.Core.Lore.WorkForm.Tome);
        int living = keeping == Colony.Core.Lore.Keeping.Remembered ? sim.Chronicle.Rememberers(sim, e).Count : 0;
        var (state, stateTone) = keeping switch
        {
            Colony.Core.Lore.Keeping.Written => ($"set down by {tome!.AuthorName}", "Good"),
            Colony.Core.Lore.Keeping.Remembered => ($"remembered by {living}, not yet written", "Warn"),
            _ => ("forgotten", "Faint"),
        };
        var dateRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        dateRow.AddChild(G.Text(date + " · ", "Faint"));
        dateRow.AddChild(G.Text(state, stateTone, expand: true));
        text.AddChild(dateRow);
        text.AddChild(G.Para(lost ? "Nobody living remembers it, and it was never written down." : e.Text, lost ? "Faint" : "Dim"));
        row.AddChild(text);
        int subject = e.Subjects.Length > 0 ? e.Subjects[0] : -1;
        var at = e.At;
        row.Pressed += () => _ui.Alerts?.GoTo(subject, at);
        string tip = keeping switch
        {
            Colony.Core.Lore.Keeping.Written => $"«{tome!.Title}» stands at {sim.Rooms.ById(tome.Room)?.Name}: the colony's for good.",
            Colony.Core.Lore.Keeping.Remembered => $"Only in the minds of {Colony.Core.Lore.Works.Join(sim.Chronicle.Rememberers(sim, e).Select(c => c.Name).Take(8).ToList())}. A library's scribes can write it down; once the last who remembers dies, it is forgotten.",
            _ => "Lost: write moments down before those who remember them die.",
        };
        if (e.Witnesses.Length > 0) tip += $" Witnessed by {Colony.Core.Lore.Works.Join(e.Witnesses.Take(8).ToList())}{(e.Witnesses.Length > 8 ? " and more" : "")}.";
        return row.WithTip(tip);
    }

    private void TickNews()
    {
        var sim = _ui.Sim;
        var events = sim.Events.Where(e => e.Faction == _ui.Me || e.Faction < 0).Select(e => (e.Tick, e.Text)).Concat(sim.RecentCaveIns.Select(c =>
            (c.Tick, $"Cave-in: {c.Tiles} tiles fell {c.Drop} levels near {c.Origin.X},{c.Origin.Y}"))).OrderBy(e => e.Item1).ToList();
        long last = events.Count > 0 ? events[^1].Item1 : -1;
        if (events.Count == _lastCount && last == _lastTick) return;
        _lastCount = events.Count;
        _lastTick = last;
        G.Clear(Content);
        if (events.Count == 0) Content.AddChild(G.Para("Nothing has happened yet. Weddings, births, arrivals, departures and cave-ins are written here.", "Faint"));
        foreach (var (tick, text) in events)
        {
            var (glyph, tone) = text.StartsWith("Cave-in") ? ("▼", "warn") : Kind(text);
            var row = new HBoxContainer();
            row.AddChild(new GlyphChip(glyph, tone));
            row.AddChild(G.Text($"D{tick / Needs.Day + 1} {GameUi.TimeOfDay(tick)}", "Faint", cols: 9));
            var para = G.Para(text, "Text");
            row.AddChild(para);
            Content.AddChild(row);
        }
    }

    public static bool IsAlert(string text) => text.Contains("left the colony") || text.Contains("starv", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("struck down") || text.Contains("died") || text.Contains("raid") || text.Contains("swarm out") || text.Contains("restless");

    private static (string Glyph, string Tone) Kind(string text) =>
        text.Contains("destroyed a nest") ? ("♠", "good")
        : text.Contains("struck down") || text.Contains("died") || text.Contains("raid") || text.Contains("swarm") || text.Contains("restless") ? ("♠", "bad")
        : text.Contains("back on their feet") ? ("♥", "good")
        : IsAlert(text) ? ("↓", "bad")
        : text.Contains("marry") ? ("♥", "bad")
        : text.Contains("born") ? ("☺", "good")
        : text.Contains("grown up") ? ("▲", "good")
        : text.Contains("settler") ? ("↑", "info")
        : text.Contains("graduated") || text.Contains("A wandering") ? ("Θ", "accent")
        : text.Contains("awakens") ? ("◘", "info")
        : text.Contains("food", StringComparison.OrdinalIgnoreCase) ? ("%", "warn")
        : ("•", "dim");
}

// ---- Inspector (V) ----------------------------------------------------------------------------------------

/// <summary>
/// Details of what is selected (click it in the world with no tool: a colonist, workshop, home, stockpile or farm
/// field, blueprint, pile, nest or tile; the window opens by itself), else of whatever is under the cursor (it keeps
/// the last thing while the mouse is on the UI). Go to, Follow (colonists) and Clear sit in the header.
/// </summary>
public partial class InspectorWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private Pick? _hover;
    private Label _mode = null!;
    private Button _goto = null!, _follow = null!, _clear = null!, _settings = null!, _copy = null!;

    /// <summary>The stockpile a selection is (null for anything else, a farm or a trade depot).</summary>
    private Colony.Core.Items.Stockpile? StockpileOf(Pick? pick) => pick is PickZone { Farm: false } z ? _ui.Sim.Stockpiles.ZoneAt(z.Cell) : null;
    /// <summary>The selected room if the copy tool can copy it: the player's own, not a cultural site or market (those are raised, not built).</summary>
    private Room? CopyableRoom(Pick? pick) =>
        pick is PickRoom { Room: var r } && _ui.Sim.Rooms.All.Contains(r) && r.Faction == _ui.Me && !r.Type.IsSite ? r : null;

    public InspectorWindow(GameUi ui) : base("inspect", "Inspect", "Θ", "info", "V")
    {
        _ui = ui;
        MinCols = 51; // the colonist tabs fit
        Default = new WindowState { X = -2, Y = 2, W = 54, H = 30 };
    }
    public InspectorWindow() : this(null!) { }

    private SelectionView Sel => _ui.Main.Selection;

    protected override void Build()
    {
        var bar = new HBoxContainer();
        _mode = G.Text("", "Faint", expand: true);
        _mode.ClipText = true;
        bar.AddChild(_mode);
        _goto = G.Button(" Go to ", () => { if (Sel.Where is { } w) _ui.Main.FocusOn(w); }, "Centre the camera on it");
        _follow = G.Button(" Follow ", () => Sel.Follow = !Sel.Follow, "Keep the camera on this colonist (WASD or a right-drag stops)");
        _clear = G.Button(" × ", () => Sel.Clear(), "Clear the selection (Esc, or a right click)");
        _settings = G.Button(" Settings ", () =>
        {
            if (StockpileOf(Sel.Current) is { } z && _ui.Window("stockpile") is StockpileWindow w) w.ShowZone(z.Id);
        }, "This stockpile's settings: what it takes, priority, reach, which workshops draw from it (F8)");
        bar.AddChild(_settings);
        _copy = G.Button(" Copy ", () => { if (CopyableRoom(Sel.Current) is { } r) _ui.Tool.HoldCopy(Colony.Core.Orders.Copies.Capture(_ui.Sim, _ui.Me, r), r.Name); },
            "Copy it and the building round it (walls, floors, roof, stations and their orders), then click to place copies: R turns, RMB done (Ctrl+C)");
        bar.AddChild(_copy);
        bar.AddChild(_goto);
        bar.AddChild(_follow);
        bar.AddChild(_clear);
        Header.AddChild(bar);
        BuildColonistTabs();
        WatchFrames();
        Header.AddChild(G.Gap(0.25f));
    }

    public override void Tick()
    {
        var sim = _ui.Sim;
        var pick = Sel.Current;
        if (pick == null && _ui.Tool.Hovered is { } h) _hover = Sel.PickFor(h, _ui.Me);
        pick ??= _hover;
        _mode.Text = Sel.Current != null ? "Selected · Esc clears" : "Under the cursor · click to keep";
        G.Retone(_mode, Sel.Current != null ? "Accent" : "Faint");
        _goto.Visible = Sel.Current != null;
        _clear.Visible = Sel.Current != null;
        _follow.Visible = Sel.Current is PickColonist;
        _follow.Text = Sel.Follow ? " Following " : " Follow ";
        _settings.Visible = StockpileOf(Sel.Current) is { } own && own.Faction == _ui.Me;
        _copy.Visible = CopyableRoom(Sel.Current) is not null;
        UpdateColonistTabs(pick);
        // The panel is rebuilt every tick; not while the pointer is on one of its buttons (it would flicker and lose
        // clicks), unless it shows something else now or a button was just pressed (so the change it made shows).
        bool afterPress = _refreshNow || (_pressTick >= 0 && sim.Tick != _pressTick);
        if (Equals(pick, _shown) && !afterPress && PointerOnButtonIn(Content)) return;
        if (!_refreshNow) _pressTick = -1; // the refresh after the next sim tick (online, a command lands later) is done
        _refreshNow = false;
        _shown = pick;
        G.Clear(Content);
        _into = null; // the frames it held are gone
        _hue = null;
        switch (pick)
        {
            case null:
                Into.AddChild(G.Para("Point at anything in the world, or click it (no tool in hand) to keep it here: colonists, workshops, homes, stockpiles, farms, blueprints, piles, nests.", "Faint"));
                break;
            case PickColonist c: ColonistPanel(c.Colonist); break;
            case PickRoom r when sim.Rooms.All.Contains(r.Room):
                var room = r.Room;
                if (room.Faction != _ui.Me) Into.AddChild(G.Para($"Belongs to {sim.Factions[room.Faction].Name}.", "Warn"));
                if (room.Type.IsHome && sim.Factions[room.Faction].Housing.HomeOf(room) is { } home) HomePanel(home);
                else if (room.Type.IsHall && sim.Factions[room.Faction].Folk.DistrictOf(room) is { } hall) HallPanel(hall);
                else if (room.Type.IsSite && sim.Factions[room.Faction].Folk.SiteOf(room) is { } site) SitePanel(site);
                else if (room.Type.IsPrison) PrisonPanel(room);
                else if (room.Type.IsHospital) HospitalPanel(room);
                else if (room.Type.IsCourt) CourtPanel(room);
                else if (!room.Type.IsHome && !room.Type.IsFolk) RoomPanel(room);
                break;
            case PickZone z: ZonePanel(z); break;
            case PickPile p: PilePanel(p.Cell); break;
            case PickSite s: SitePanel(s.Blueprint); break;
            case PickStatue st: StatuePanel(st.Statue); break;
            case PickLoose lp: LoosePanel(lp.Move); break;
            case PickBelt b: BeltPanel(b.Belt); break;
            case PickAnimal a: AnimalPanel(a.Animal); break;
            case PickRoamer r: RoamerPanel(r.Roamer); break;
            case PickTile t: TilePanel(t.Tile); break;
            case PickMachine m: TilePanel(m.Tile); break;
        }
        WatchPresses(Content);
    }

    private Pick? _shown;
    private bool _refreshNow;
    private long _pressTick = -1;

    /// <summary>A press on any of the panel's buttons refreshes it at once and again after the next sim tick.</summary>
    private void WatchPresses(Node n)
    {
        foreach (var child in n.GetChildren())
        {
            if (child is BaseButton b)
                b.Pressed += () =>
                {
                    _refreshNow = true;
                    _pressTick = _ui.Sim.Tick;
                    Callable.From(Tick).CallDeferred();
                };
            WatchPresses(child);
        }
    }

    private static readonly int[] HarvestSteps = [0, 20, 50, 100, 200, 500, 1000, 2000, 5000];

    /// <summary>
    /// A field's harvest limits, one row a crop it grows (the colony's, not the field's: one number a crop however many
    /// fields): ripe crops are left standing once the colony holds that many of the yield.
    /// </summary>
    private void HarvestLimits(System.Collections.Generic.IEnumerable<Colony.Core.World.TilePos> cells)
    {
        var sim = _ui.Sim;
        var kinds = cells.Where(c => sim.Farms.OwnerOf(c) == _ui.Me).Select(c => sim.Farms.TryGet(c, out var k) ? k : (Colony.Core.Nature.PlantKind?)null)
            .Where(k => k != null).Select(k => k!.Value).Distinct().OrderBy(k => Array.IndexOf(Colony.Core.Nature.Farms.Crops, k)).ToList();
        if (kinds.Count == 0) return;
        Section("Harvest");
        foreach (var crop in kinds)
        {
            if (Colony.Core.Nature.PlantInfo.Harvest(crop) is not { } yield) continue;
            int limit = sim.Farms.LimitOf(_ui.Me, crop), stock = Rooms.StockOf(sim, yield, _ui.Me);
            string name = Colony.Core.Nature.PlantInfo.Name(crop).ToLowerInvariant();
            var row = new HBoxContainer();
            row.AddChild(G.Text(crop == Colony.Core.Nature.PlantKind.Grove ? "Fell trees until" : $"Harvest {name} until", "Dim", expand: true));
            int Step(int dir)
            {
                int at = Array.FindIndex(HarvestSteps, v => v == limit);
                if (at < 0) at = Array.FindIndex(HarvestSteps, v => v > limit) - (dir > 0 ? 1 : 0);
                if (at < -1) at = HarvestSteps.Length - 1;
                return HarvestSteps[Math.Clamp(at + dir, 0, HarvestSteps.Length - 1)];
            }
            void Set(int value) => _ui.Tool.Issue(new Colony.Core.Commands.SetHarvestLimit((int)crop, value));
            row.AddChild(G.Button(" ‹ ", () => Set(Step(-1)), "Lower the harvest limit", "Ghost"));
            var shown = G.Text(limit == 0 ? "no limit" : $"{stock}/{limit} {yield.Name.ToLowerInvariant()}", limit > 0 && stock >= limit ? "Good" : "Hi", cols: 16, align: HorizontalAlignment.Center);
            shown.WithTip($"Harvest limit\nOnce the colony holds this many {yield.Name.ToLowerInvariant()}, ripe {name} is left standing in every field (no harvest, so no resowing) until the stock falls below it. One number for all your {name}.");
            row.AddChild(shown);
            row.AddChild(G.Button(" › ", () => Set(Step(1)), "Raise the harvest limit", "Ghost"));
            Into.AddChild(row);
        }
    }

    /// <summary>
    /// Who farms a field: colonists (orders) or the folk (farm hands from the halls, one per
    /// <see cref="Colony.Core.Balance.FolkFarmPlots"/> plots, after the guild crews), and the button that hands it over.
    /// </summary>
    private void FolkFieldPanel(Colony.Core.World.TilePos cell, int field)
    {
        var sim = _ui.Sim;
        if (sim.Farms.OwnerOf(cell) != _ui.Me) return;
        bool folk = sim.Farms.IsFolk(cell);
        Section("Farmers");
        var guilds = sim.Factions[_ui.Me].Guilds;
        int per = Colony.Core.Balance.FolkFarmPlots;
        if (folk)
        {
            int plots = sim.Farms.FolkPlotsOf(_ui.Me), kept = System.Math.Min(plots, guilds.FarmHands * per);
            KV("Farm hands", $"{guilds.FarmHands}/{guilds.FarmHandsWanted} folk", guilds.FarmHands >= guilds.FarmHandsWanted ? "good" : guilds.FarmHands == 0 ? "bad" : "warn");
            KV("Plots kept", $"{kept}/{plots} in all folk fields", kept >= plots ? "good" : "warn");
            if (kept < plots)
                Note("•", guilds.FarmHands == 0
                    ? "No folk free to farm: colonists keep these plots meanwhile. Halls send hands from the folk who stay in (not porters, not guild crews)."
                    : $"Short of hands: the last plots zoned fall to colonists. Each hand keeps {per} plots.", "Warn");
        }
        else KV("Worked by", "colonists", "hi");
        var row = new HBoxContainer();
        row.AddChild(G.Button(folk ? " Give back to colonists " : " Hand to the folk ", () => _ui.Tool.Issue(new Colony.Core.Commands.FolkField(cell, !folk)),
            folk ? "Colonists sow and reap this field again (farming work)"
                 : $"Folk from the halls farm this field: one hand per {per} plots ({(field + per - 1) / per} for these {field}), from the folk who are neither porters nor guild crews. They sow and reap; porters and haulers carry the crop in. Plots they can't cover fall to colonists.",
            "Ghost"));
        Into.AddChild(row);
    }

    /// <summary>Ticks as days, or hours under a day ("2.5 days", "6 h").</summary>
    public static string Days(int ticks)
    {
        double days = ticks / (double)Colony.Core.Balance.Day;
        return days >= 1 ? $"{days:0.#} {(days < 1.05 ? "day" : "days")}" : $"{Math.Max(1, Math.Round(days * 24)):0} h";
    }

    /// <summary>
    /// A farm field's Inspect: its crop and the key numbers (how far on, ripe, the next harvest, a day's yield), each crop's
    /// growth and growing conditions in the same green and red lines as a workshop's efficiency (<see cref="Colony.Core.Nature.CropReport.Lines"/>),
    /// chips to change what it grows (<see cref="Colony.Core.Commands.SetFarmCrop"/>), who farms it, and the harvest limits.
    /// </summary>
    private void FarmPanel(Colony.Core.World.TilePos cell, IReadOnlyList<Colony.Core.World.TilePos> cells, int levels)
    {
        var sim = _ui.Sim;
        var reports = Colony.Core.Nature.CropReport.Of(sim, cells);
        var main = reports.OrderByDescending(r => r.Plots).FirstOrDefault();
        var mainCrop = main?.Crop ?? Colony.Core.Nature.PlantKind.Wheat;
        var tool = Tools.Of(_ui.Tool, DesignationTool.FarmToolFor(mainCrop));
        bool mine = sim.Farms.OwnerOf(cell) == _ui.Me;
        string title = reports.Count == 1 ? tool.Name : "Farm field";
        string sub = $"{cells.Count} plots on {G.Plural(levels, "level")}" + (sim.Farms.IsFolk(cell) ? " · folk farm it" : "") + (mine || sim.Factions.Count < 2 ? "" : $" · {sim.Factions[sim.Farms.OwnerOf(cell)].Name}");
        Title(tool.Glyph, tool.Color, title, sub, tool.About + ". Shift-drag with the farm tool over plots removes them.");
        if (reports.Count == 0) return;

        int sown = reports.Sum(r => r.Sown), ripe = reports.Sum(r => r.Ripe), spots = reports.Sum(r => r.Spots);
        float growth = sown == 0 ? 0 : reports.Sum(r => r.Growth * r.Sown) / sown;
        int next = reports.Where(r => r.TicksToNext > 0).Select(r => r.TicksToNext).DefaultIfEmpty(0).Min();
        string yieldName = main != null && Colony.Core.Nature.PlantInfo.Harvest(main.Crop) is { } y ? y.Name.ToLowerInvariant() : "";
        Stats(
            ($"{sown}/{spots}", "sown", sown == 0 ? "faint" : sown < spots ? "warn" : "good", "Plots with a crop growing on them, of those that take one (a tree farm's are every other tile). Colonists sow the empty ones (farming work)."),
            ($"{growth:P0}", "grown", "hi", "How far the sown plots are on, on average."),
            (ripe > 0 ? ripe.ToString() : next > 0 ? Days(next) : "–", ripe > 0 ? "ripe now" : "next ripe", ripe > 0 ? "good" : "hi", ripe > 0 ? "Ripe plots waiting for a farmer (or held back by a harvest limit)." : "When the furthest-on plot ripens."),
            (reports.Count == 1 ? $"{main!.PerDay:0.#}" : "–", reports.Count == 1 ? $"{yieldName}/day" : "a day", "hi", "What the field yields a day once every plot grows, at the pace each plot grows (water near it speeds it)."));

        foreach (var r in reports)
        {
            string name = Colony.Core.Nature.PlantInfo.Name(r.Crop);
            string item = Colony.Core.Nature.PlantInfo.Harvest(r.Crop) is { } it ? it.Name.ToLowerInvariant() : "";
            Section(reports.Count == 1 ? "Growing" : $"{name} · {r.Plots} plots");
            BarRow("Growth", r.Growth, r.Sown == 0 ? "nothing sown" : $"{r.Growth:P0} · {r.Sown} sown", r.Ripe > 0 && r.Ripe == r.Sown ? "good" : null);
            KV("Each harvest", r.PerHarvest > 0 ? $"{r.PerHarvest} {item} a plot" : "–", "hi",
                r.Crop == Colony.Core.Nature.PlantKind.Grove ? "Logs a grown tree gives when felled (bigger kinds give more)." : "What a ripe plot gives when reaped (crops are sown again; perennials grow back).");
            KV("Cycle", r.Growable == 0 ? "can't grow here" : Days(Colony.Core.Nature.Farms.CycleTicks(r.Crop, r.Irrigated * 2 > r.Growable)) + (r.PerDay > 0 ? $" · ≈{r.PerDay:0.#} {item} a day" : ""),
                r.Growable == 0 ? "bad" : "hi", "From sowing to ripe, then what all the plots of it give a day.");
            foreach (var line in r.Lines(sim, sim.Farms.OwnerOf(cell))) RateRow(line.Name, line);
        }

        if (mine) CropChips(cell, cells, reports.Count == 1 ? mainCrop : null);
        FolkFieldPanel(cell, cells.Count);
        HarvestLimits(cells);
    }

    /// <summary>
    /// Chips to change a field's crop, one a crop that can grow on some of its plots (the current one lit), each saying on
    /// hover what it gives and how many plots can take it. What stands is harvested first, then the new crop is sown.
    /// </summary>
    private void CropChips(Colony.Core.World.TilePos cell, IReadOnlyList<Colony.Core.World.TilePos> cells, Colony.Core.Nature.PlantKind? current)
    {
        var sim = _ui.Sim;
        Section("Crop");
        var flow = new HFlowContainer();
        flow.AddThemeConstantOverride("h_separation", 4);
        flow.AddThemeConstantOverride("v_separation", 2);
        foreach (var crop in Colony.Core.Nature.Farms.Crops)
        {
            int can = 0, of = 0;
            foreach (var c in cells)
            {
                if (crop == Colony.Core.Nature.PlantKind.Grove && !Colony.Core.Nature.Farms.IsGroveSpot(c)) continue;
                of++;
                if (Colony.Core.Nature.PlantInfo.CanGrowAt(sim.World, c, crop) && Colony.Core.Nature.Farms.Suits(sim.Water, c, crop)) can++;
            }
            if (can == 0 && crop != current) continue;
            var info = Tools.Of(_ui.Tool, DesignationTool.FarmToolFor(crop));
            bool on = crop == current;
            string tip = on ? $"{info.Name}: what this field grows. {info.About}."
                : $"Grow {Colony.Core.Nature.PlantInfo.Name(crop).ToLowerInvariant()} here instead ({can} of {of} plots can). {info.About}. What stands now is harvested first, then the new crop is sown.";
            var b = G.Button($" {info.Glyph} {info.Short} ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetFarmCrop(cell, (int)crop)), tip, on ? "Primary" : "Ghost");
            flow.AddChild(b);
        }
        Into.AddChild(flow);
    }

    private void ZonePanel(PickZone z)
    {
        var sim = _ui.Sim;
        var cells = Sel.Current == z ? Sel.Zone : Sel.ZoneCells(z.Cell, z.Farm);
        if (cells.Count == 0) cells = Sel.ZoneCells(z.Cell, z.Farm);
        int levels = cells.Select(c => c.Z).Distinct().Count();
        if (z.Farm)
        {
            FarmPanel(z.Cell, cells, levels);
            return;
        }
        bool depot = sim.Stockpiles.IsDepot(z.Cell);
        var store = sim.Stockpiles.ZoneAt(z.Cell);
        if (store != null && Sel.Current != z) cells = Sel.ZoneCells(z.Cell, false); // its own cells (a stockpile, not whatever touches it)
        levels = cells.Select(c => c.Z).Distinct().Count();
        Title(depot ? "$" : "≡", GlyphTheme.Tok(depot ? "accent" : "item"), depot ? "Trade depot" : store?.Name ?? "Stockpile",
            depot ? "where traders deliver" : store != null ? $"stockpile · priority {store.Priority}" + (store.Reserve ? " · reserve" : "") : "stockpile",
            depot ? "Other colonies' traders deliver here what you buy from them (Trade, F6); your haulers carry it on to your stockpiles." : null);
        if (sim.Factions.Count > 1) KV("Colony", sim.Factions[sim.Stockpiles.OwnerOf(z.Cell)].Name);
        if (store != null)
        {
            int kinds = Catalog.Items.Count(d => d.Kind == ItemKind.Good), takes = Catalog.Items.Count(d => d.Kind == ItemKind.Good && store.Accepts(d.Type));
            KV("Takes", takes == kinds ? "everything" : takes == 0 ? "nothing" : $"{takes} of {kinds} items", takes == 0 ? "bad" : "hi");
            KV("Priority", store.Priority == 1 ? "1 (filled first)" : store.Priority.ToString());
            KV("Hauls from", store.Reach == 0 ? "any distance" : $"within {store.Reach} tiles");
            if (store.Cap > 0) KV("Keeps at most", $"{store.Cap} of each");
            if (store.Reserve) KV("Reserve", "only workshops and trade take from it", "warn");
            if (store.Access != WorkshopAccess.All)
                KV("Workshops", (store.Access == WorkshopAccess.Only ? "only " : "all but ") + (store.Workshops.Count == 0 ? "none listed" : G.Plural(store.Workshops.Count, "listed", "listed")));
        }
        int racks = 0, capacity = 0, used = 0;
        var goods = new Dictionary<Colony.Core.Items.ItemType, int>();
        foreach (var c in cells)
        {
            int cap = sim.Stockpiles.CapacityAt(c);
            capacity += cap;
            if (cap > 1) racks++;
            if (sim.Items.TryGet(c, out var pile) && pile.Count > 0)
            {
                goods[pile.Type] = goods.GetValueOrDefault(pile.Type) + pile.Count;
                used += (pile.Count + Colony.Core.Items.ItemInfo.StackLimit(pile.Type) - 1) / Colony.Core.Items.ItemInfo.StackLimit(pile.Type);
            }
        }
        KV("Size", $"{cells.Count} cells on {G.Plural(levels, "level")}");
        KV("Racks", racks > 0 ? racks.ToString() : "none (Build, Zones: storage rack)", racks > 0 ? "hi" : "faint");
        BarRow("Space", capacity == 0 ? 0 : used / (float)capacity, $"{used}/{capacity} stacks", used >= capacity ? "bad" : null);
        Section("Holding");
        if (goods.Count == 0) Into.AddChild(G.Para(depot ? "Nothing waiting: deliveries are carried on to the stockpiles." : "Nothing yet: haulers bring loose goods here.", "Faint"));
        foreach (var (type, n) in goods.OrderByDescending(g => g.Value).Take(24))
            Into.AddChild(new GlyphKV(ItemLook.Glyph(type), ItemLook.Color(type), type.Name, n.ToString()));
    }

    private void PilePanel(TilePos cell)
    {
        var sim = _ui.Sim;
        if (!sim.Items.TryGet(cell, out var pile)) return;
        Title(ItemLook.Glyph(pile.Type), ItemLook.Color(pile.Type), pile.Type.Name, $"{pile.Count} here", pile.Type.Def.Uses.Count > 0 ? "Used for: " + string.Join(", ", pile.Type.Def.Uses) : null);
        Into.AddChild(new TexIcon(pile.Type, animate: true) { CustomMinimumSize = new Vector2(0, GlyphTheme.Ch * 7), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        KV("Here", $"{pile.Count} of {sim.Items.LimitAt(cell, pile.Type)}");
        if (pile.Reserved > 0) KV("Promised to a hauler", pile.Reserved.ToString(), "dim");
        if (pile.Incoming > 0) KV("On its way", pile.Incoming.ToString(), "dim");
        var role = Colony.Core.Items.Hauling.RoleOf(cell, pile.Type, sim.Stockpiles, sim.Rooms, sim.Constructions);
        KV("Lying", role switch
        {
            _ when sim.Stockpiles.IsDepot(cell) => "in a trade depot: delivered, haulers take it on to the stockpiles",
            Colony.Core.Items.StorageRole.Loose =>sim.Stockpiles.Count == 0 ? "loose (zone a stockpile, Shift+P, to store it)" : "loose: haulers will store it",
            Colony.Core.Items.StorageRole.Stockpile => "in a stockpile",
            Colony.Core.Items.StorageRole.Input => "in a factory's input crate",
            Colony.Core.Items.StorageRole.Output => "in a factory's output crate",
            _ => "on a building site (its materials)",
        }, "dim");
        if (pile.Type.Def.Uses.Count > 0) Into.AddChild(G.Para("Used for: " + string.Join(", ", pile.Type.Def.Uses), "Faint"));
    }

    private void SitePanel(Blueprint bp)
    {
        Title("░", GlyphTheme.Tok("accent"), Tools.BuiltName(bp), "planned", "Shift+X over it cancels the plan (what was delivered stays).");
        if (bp.Kind == Colony.Core.Orders.StructureKind.Statue) StatueOrderRows(bp);
        KV("Made of", bp.Cost.Material.Name.ToLowerInvariant());
        Into.AddChild(G.Para(WorldInfo.Waiting(_ui, bp.Cost.Material, bp.Cost.Count,
            Colony.Core.Orders.Constructions.MaterialsOnSite(bp, _ui.Sim.Items)), "Dim"));
        KV("Builder", bp.BuilderId >= 0 ? _ui.Sim.Colonists.FirstOrDefault(c => c.Id == bp.BuilderId)?.Name ?? "someone" : "nobody yet", "dim");
    }

    /// <summary>A conveyor: what it joins, what it is doing, what it carries (and a filter to change that), take it down.</summary>
    private void BeltPanel(Colony.Core.Transport.Belt b)
    {
        var sim = _ui.Sim;
        Title("═", GlyphTheme.Tok("accent"), $"Conveyor {b.Id}", b.From.Kind == Colony.Core.Transport.PortKind.Belt ? "a branch" : "a belt",
            "Its start picks up from every output crate and stockpile in the 3x3 round it (and its hopper, which haulers fill); its end delivers into every input crate and stockpile in the 3x3 round it, only what they want; a bare end drops a workshop's products. A splitter sends each load down the branch whose end wants it.");
        if (b.Faction != _ui.Me) Into.AddChild(G.Para($"Belongs to {sim.Factions[b.Faction].Name}.", "Warn"));
        KV("Status", WorldInfo.BeltStatus(sim, b), b.Running ? "dim" : "warn");
        KV("Runs", WorldInfo.BeltEnds(sim, b), "dim");
        KV("Shape", WorldInfo.BeltShape(sim, b), "dim");
        KV("Delivered", $"{b.Delivered} so far");
        if (b.Packets > 0)
        {
            var riding = new Dictionary<Colony.Core.Items.ItemType, int>();
            for (int i = 0; i < b.Length; i++)
                if (b.PacketAt(i) is { Empty: false } p) riding[p.Type] = riding.GetValueOrDefault(p.Type) + p.Count;
            KV("On it", string.Join(", ", riding.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Value} {kv.Key.Name.ToLowerInvariant()}")), "dim");
        }
        if (b.HasHopper && b.Wants is { } want) KV("Hopper wants", want.Name.ToLowerInvariant(), "dim");
        if (b.Faction != _ui.Me) return;
        // What it carries: everything, or one item (‹ › step through what its start offers first, then everything else).
        var choices = BeltChoices(b);
        int at = b.Carries is null ? -1 : b.Carries.Count == 1 ? choices.IndexOf(new Colony.Core.Items.ItemType(b.Carries.First())) : -2;
        var row = new HBoxContainer();
        row.AddChild(G.Text("Carries", cols: 14));
        void Pick(int i)
        {
            if (i < 0) _ui.Tool.Issue(new Colony.Core.Commands.FilterConveyor(b.Cells[0], "", 0));
            else _ui.Tool.Issue(new Colony.Core.Commands.FilterConveyor(b.Cells[0], choices[i].Id, 3));
        }
        int Wrap(int i) => i < -1 ? choices.Count - 1 : i >= choices.Count ? -1 : i;
        row.AddChild(G.Button(" ‹ ", () => Pick(Wrap(Math.Max(-1, at) - 1)), "Carry the previous item only (or everything)", "Ghost"));
        string shown = at == -1 ? "everything" : at >= 0 ? $"only {choices[at].Name.ToLowerInvariant()}" : $"{b.Carries!.Count} kinds";
        row.AddChild(G.Text(shown, "Hi", cols: 22, align: HorizontalAlignment.Center));
        row.AddChild(G.Button(" › ", () => Pick(Wrap(Math.Max(-1, at) + 1)), "Carry the next item only (or everything)", "Ghost"));
        Into.AddChild(row);
        var buttons = new HBoxContainer();
        buttons.AddChild(G.Button(" Take down ", () => _ui.Tool.Issue(new Colony.Core.Commands.RemoveConveyor(b.Cells[0])), "Take the whole belt down: its planks and gears are left under it, the goods on it fall"));
        Into.AddChild(buttons);
    }

    /// <summary>A land animal: what it is and is doing, how hurt, what to expect of it; a button sends the drafted after it.</summary>
    private void AnimalPanel(Colony.Core.Nature.Animal a)
    {
        var sim = _ui.Sim;
        var k = a.Kind;
        string about = k.Behaviour switch
        {
            Colony.Core.Nature.AnimalBehaviour.Skittish => "Bolts from people and predators long before they come near.",
            Colony.Core.Nature.AnimalBehaviour.Grazer => "Grazes in a herd that runs together when one takes fright.",
            Colony.Core.Nature.AnimalBehaviour.Gentle => "Too big to fear much and too calm to fight: lumbers off when struck.",
            Colony.Core.Nature.AnimalBehaviour.Livestock => "Calm round people (only the armed send it off): the kind a colony could one day keep.",
            Colony.Core.Nature.AnimalBehaviour.Defender => "Leaves people be, but charges whoever comes too close, and its herd stands up to small hunters.",
            Colony.Core.Nature.AnimalBehaviour.Brute => "Stares down whoever comes near, then charges if they come on; even wolves give it room.",
            Colony.Core.Nature.AnimalBehaviour.Predator => "Hunts the herds when hungry and keeps clear of people, unless starving and finding one alone.",
            _ => "Came for the colony: it hunts people until it is driven off or tires of it.",
        };
        string herd = a.Leads ? (sim.Wildlife.All.Count(o => o.Herd == a.Id && o != a) is var n and > 0 ? $"leads {n} other{(n == 1 ? "" : "s")}" : "alone") : "follows its herd";
        Title(WorldInfo.AnimalGlyph(k), WorldInfo.AnimalColor(a), k.Name, WorldInfo.AnimalNature(k), about);
        Into.AddChild(new AnimalPortrait(k));
        Into.AddChild(G.Gap(0.3f));
        if (a.Caged >= 0) KV("Caught", "in a net trap: a console within reach lets it out, kept by the colony", "warn");
        else if (a.Kept >= 0) KV("Kept", a.Kept == _ui.Me ? "by your colony: it stays about where it was let out" : $"by {sim.Factions[a.Kept].Name}", "good");
        if (k.Habitat != Colony.Core.Nature.AnimalHabitat.Land)
            KV("Lives", k.IsAquatic ? "in the water: on dry ground it flops for it, and dies" : "by the water, on land and in it: runs for the water", "dim");
        else if (k.Realm != Colony.Core.Nature.AnimalRealm.Surface || k.Flies)
            KV("Lives", (k.Realm switch
            {
                Colony.Core.Nature.AnimalRealm.Caverns => "in the deep caverns, under the rock",
                Colony.Core.Nature.AnimalRealm.Abyss => "in the abyss, at the bottom of the world",
                Colony.Core.Nature.AnimalRealm.Sky => "on the sky islands",
                _ => "on the land",
            }) + (k.Flies ? "; flies" : ""), "dim");
        KV("Doing", a.Doing, a.Hostile || a.Mode == Colony.Core.Nature.AnimalMode.Stranded ? "warn" : "dim");
        KV("Health", $"{a.Health}/{k.MaxHealth}", a.Health * 100 < k.MaxHealth * 40 ? "bad" : "hi");
        KV("Herd", herd, "dim");
        if (k.Attack.Damage > 0) KV("Bite or blow", $"{k.Attack.Damage} every {k.Attack.Cooldown / 20f:0.#} s", "dim");
        if (k.Armour > 0) KV("Hide", $"turns {k.Armour} of each blow", "dim");
        KV("Meat", $"{k.Meat} when slain", "dim");
        var buttons = new HBoxContainer();
        int drafted = sim.Colonists.Count(c => c.Faction == _ui.Me && c.Drafted && !c.Downed);
        buttons.AddChild(G.Button(drafted > 0 ? $" Hunt it ({drafted} drafted) " : " Hunt it ",
            () => _ui.Tool.Issue(new Colony.Core.Commands.HuntAnimal(a.Id)),
            drafted > 0 ? "Send every drafted colonist after it (they bring it down and its meat drops)" : "Draft a squad first (G drafts everyone), then send them after it"));
        Into.AddChild(buttons);
    }

    /// <summary>A roaming group seen far off: only a kind and a head count until it comes out as animals (then its leader is
    /// selected instead, by the selection).</summary>
    private void RoamerPanel(Colony.Core.Nature.Roamer r)
    {
        var k = r.Kind;
        Title(WorldInfo.AnimalGlyph(k), WorldInfo.KindColor(k), r.Count > 1 ? $"{r.Count} {k.Plural}" : k.Name, WorldInfo.AnimalNature(k),
            "Far out in the wild: they come out as animals of their own once they come near, out of sight of your people.");
        Into.AddChild(new AnimalPortrait(k));
        Into.AddChild(G.Gap(0.3f));
        KV("Doing", WorldInfo.RoamerDoing(r), r.Drawn >= 0 ? "warn" : "dim");
        KV("Group", r.Count > 1 ? $"{r.Count} together" : "alone", "dim");
        if (WorldInfo.AnimalWarning(k) is { } warn) KV("Beware", warn, k.IsRavager || k.IsPredator ? "warn" : "dim");
        KV("Meat", $"{k.Meat} each when slain", "dim");
    }

    /// <summary>Items a belt's filter steps through: what its source holds or it carries now first, then the rest of the catalog.</summary>
    private List<Colony.Core.Items.ItemType> BeltChoices(Colony.Core.Transport.Belt b)
    {
        var sim = _ui.Sim;
        var first = new List<Colony.Core.Items.ItemType>();
        void Note(Colony.Core.Items.ItemType t) { if (!first.Contains(t)) first.Add(t); }
        if (sim.Items.TryGet(b.Start, out var src) && src.Count > 0) Note(src.Type);
        var (outs, _, stores) = Colony.Core.Transport.Conveyors.Reach(sim, b.Faction, b.Start);
        foreach (var crate in outs)
        {
            if (sim.Items.TryGet(crate.Cells[0], out var held) && held.Count > 0) Note(held.Type);
            foreach (var m in crate.Room.PartsWithRole(PartRole.Machine))
                if (m.Recipe is { Kind: Colony.Core.Items.ItemKind.Good } r) Note(r.Output);
        }
        foreach (var zone in stores)
            foreach (var c in sim.Stockpiles.CellsOf(zone).Take(400))
                if (sim.Items.TryGet(c, out var p) && p.Count > 0) Note(p.Type);
        for (int i = 0; i < b.Length; i++)
            if (b.PacketAt(i) is { Empty: false } pk) Note(pk.Type);
        foreach (var def in Catalog.Items)
            if (def.Kind == Colony.Core.Items.ItemKind.Good) Note(def.Type);
        return first;
    }

    /// <summary>A tile: its name and level, then what is built and lying there (the hover card's facts, with materials).</summary>
    private void TilePanel(TilePos tile)
    {
        var card = WorldInfo.For(_ui, tile);
        string where = $"{tile.X}, {tile.Y}, level {WorldInfo.Level(_ui.Sim, tile.Z)}";
        if (_ui.Sim.Machinery.ConsoleAt(tile) is not null) Title("☼", GlyphTheme.Tok("accent"), Constructions.Name(StructureKind.Console), where, "A bank of levers and cranks that works every gate, drawbridge, pump and net trap of the colony within reach, when someone comes to work it.");
        else if (_ui.Sim.Machinery.TrapAt(tile) is not null) Title("#", GlyphTheme.Tok("wood"), Constructions.Name(StructureKind.Trap), where, "Gears and a rope net baited with meat: it draws animals round about and holds the first it catches.");
        else Title("▒", GlyphTheme.Tok("dim"), WorldInfo.GroundName(_ui.Sim, tile), where);
        if ((_ui.Sim.Drawbridges.At(tile) ?? _ui.Sim.Drawbridges.At(tile.Offset(0, 0, 1))) is { } bridge && bridge.Faction == _ui.Me)
        {
            // The drawbridge's lever: raise it (once nobody is on it) or lower it.
            var lever = new HBoxContainer();
            string state = bridge.Broken ? "battered down: it lies across the gap for good"
                : bridge.Raised == bridge.WantRaised ? bridge.Raised ? (bridge.Retracts ? "slid back into its bank: the gap is open" : "raised: the gap is open") : "lowered: the way across is open"
                : bridge.WantRaised ? (bridge.Retracts ? "sliding back as soon as nobody is on it" : "rising as soon as nobody is on it") : "coming down";
            string size = bridge.Width > 1 ? $"{bridge.Width} wide, {bridge.Length} long" : $"{bridge.Length} long";
            lever.AddChild(G.Text($"{(bridge.Retracts ? "Sliding drawbridge" : "Drawbridge")} of {Colony.Core.Orders.DoorMaterials.Name(bridge.Material).ToLowerInvariant()}, {size} · {state}  ", "Dim"));
            var cell = bridge.Hinge;
            bool up = !bridge.WantRaised;
            if (!bridge.Broken)
                lever.AddChild(G.Button(up ? (bridge.Retracts ? " Withdraw " : " Raise ") : (bridge.Retracts ? " Extend " : " Lower "), () => _ui.Tool.Issue(new Colony.Core.Commands.SetDrawbridge(cell, up)),
                    up ? "Draw it up: nothing crosses the gap (it waits until nobody stands on it)" : "Let it down across the gap", "Primary"));
            Into.AddChild(lever);
            var (hp, max) = bridge.Health();
            var (done, total) = bridge.Progress();
            Into.AddChild(new GlyphKV("♥", GlyphTheme.Tok(hp * 2 < max ? "bad" : "good"), "Holds out", $"{hp} of {max} hit points" + (done < total ? $" (built {done * 100 / Math.Max(1, total)}%)" : ""), "dim"));
            LabelRow(Colony.Core.Orders.LinkKind.Drawbridge, bridge.Hinge, -1, "drawbridge");
        }
        else if (_ui.Sim.Gates.Near(tile) is { } gate && gate.Faction == _ui.Me)
        {
            // The door's bar: shut it (nobody passes, raiders batter it) or open it.
            var lever = new HBoxContainer();
            string noun = Colony.Core.Orders.Gates.Noun(gate);
            string state = gate.Shut == gate.WantShut ? gate.Shut ? "shut: nobody passes" : "open" : gate.WantShut ? "swinging shut" : "swinging open";
            lever.AddChild(G.Text($"{char.ToUpperInvariant(noun[0])}{noun[1..]} of {Colony.Core.Orders.DoorMaterials.Name(gate.Material).ToLowerInvariant()}, {gate.Width} x {gate.Height} · {state}  ", "Dim"));
            var cell = gate.EdgeCell(0, 0);
            bool shut = !gate.WantShut;
            lever.AddChild(G.Button(shut ? " Shut " : " Open ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetGate(cell, shut)),
                shut ? "Shut and bar it: nobody passes, your people neither; raiders shut out have to batter it down" : "Open it: everyone walks through", "Primary"));
            Into.AddChild(lever);
            var (hp, max) = _ui.Sim.Gates.Health(_ui.Sim.World, gate);
            var (done, total) = _ui.Sim.Gates.Progress(_ui.Sim.World, gate);
            Into.AddChild(new GlyphKV("♥", GlyphTheme.Tok(hp * 2 < max ? "bad" : "good"), "Holds out", $"{hp} of {max} hit points" + (done < total ? $" (built {done * 100 / Math.Max(1, total)}%, from the bottom)" : ""), "dim"));
            if (gate.Cells > 1) LabelRow(Colony.Core.Orders.LinkKind.Gate, cell, gate.Side, "gate");
            else Into.AddChild(G.Para("A door of one cell is shut by hand here; consoles work only gates bigger than one cell.", "Faint"));
        }
        MachineryPanel(tile);
        if (card.Lines.All(l => l.Tone == "Rule")) return;
        Section("Here");
        foreach (var l in card.Lines)
        {
            if (l.Tone == "Rule") continue;
            if (l.Value is { } value) { Into.AddChild(new GlyphKV(l.Glyph, l.Color, l.Text, value, l.Tone.ToLowerInvariant())); continue; }
            var row = new HBoxContainer();
            row.AddChild(new GlyphChip(l.Glyph, l.Color));
            row.AddChild(G.Para(l.Text, l.Tone));
            Into.AddChild(row);
        }
    }

    private void KV(string name, string value, string tone = "hi")
    {
        if (_compact) { Fact(name, value, tone, null); return; }
        Into.AddChild(new GlyphKV(null, default, name, value, tone));
    }

    /// <summary>A key/value row whose banner explains it.</summary>
    private void KV(string name, string value, string tone, string tip)
    {
        if (_compact) { Fact(name, value, tone, tip); return; }
        var kv = new GlyphKV(null, default, name, value, tone);
        kv.SetMeta(GlyphWindow.HoldsTip, true);
        kv.WithBanner(() => tip);
        Into.AddChild(kv);
    }

    private void BarRow(string name, float value, string label, string? tone = null)
    {
        if (_compact) { Into.AddChild(Meter(name, value, label, tone)); return; }
        var row = new HBoxContainer();
        row.AddChild(G.Text(name, cols: 14));
        var bar = new GlyphBar(value, 0, tone, label);
        row.AddChild(bar);
        Into.AddChild(row);
    }

    /// <summary>The panel's head: chip, name, what it is (the long explanation on hover).</summary>
    private void Title(string glyph, Color color, string title, string sub, string? about = null) =>
        Into.AddChild(new GlyphTitle(glyph, color, title, sub, about));

    /// <summary>The key numbers in a strip under the head.</summary>
    private void Stats(params (string Value, string Label, string Tone, string? Tip)[] stats)
    {
        Into.AddChild(G.Gap(0.3f));
        Into.AddChild(new GlyphStats(stats));
    }

    /// <summary>
    /// A section: a framed group in the panel's hue (<see cref="_hue"/>, else accent; GLYPH_UI.md 4b) that the rows after
    /// it go into, until the next section, <see cref="EndSection"/> or anything added straight to Content. A count after
    /// " · " ("Wounds · 4") sits at the right of the frame's top edge.
    /// </summary>
    private void Section(string name, string? hue = null)
    {
        int dot = name.LastIndexOf(" · ", StringComparison.Ordinal);
        var frame = new GlyphFrame(dot > 0 ? name[..dot] : name, hue ?? _hue ?? "accent", dot > 0 ? name[(dot + 3)..] : "");
        _into = null;
        Content.AddChild(G.Gap(0.3f));
        Content.AddChild(frame);
        _frame = frame;
        _into = frame.Body;
    }

    /// <summary>Rows after this go to the panel again, not into the last section's frame.</summary>
    private void EndSection() => _into = null;

    /// <summary>The hue the panel's sections take (a colonist tab's; reset each rebuild).</summary>
    private string? _hue;
    private GlyphFrame? _frame;
    private bool _watchingFrames;

    /// <summary>Anything added straight to Content closes the open frame (rows after it would otherwise land above it).</summary>
    private void WatchFrames()
    {
        if (_watchingFrames) return;
        _watchingFrames = true;
        Content.ChildEnteredTree += _ => { if (_frame != null && _into == _frame.Body) _into = null; };
    }

    /// <summary>A short warning or hint line with a glyph (instead of a paragraph): bad, warn and good ones as call-outs.</summary>
    private void Note(string glyph, string text, string tone) => Into.AddChild(new GlyphCallout(glyph, text, tone));

    private string Owner(Room room) => room.Faction != _ui.Me ? $" · {_ui.Sim.Factions[room.Faction].Name}" : "";

    private void HomePanel(Home home)
    {
        var plan = Housing.Plan(home);
        var room = home.Room;
        var sim = _ui.Sim;
        var given = home.Assigned >= 0 ? sim.Colonists.FirstOrDefault(c => c.Id == home.Assigned) : null;
        string who = given != null ? $"{given.Name}'s" + (given.InFamily ? " and family's" : "")
            : home.Family != 0 && home.Residents.FirstOrDefault(r => r.Spouse != null) is { } head ? $"the family of {head.Name} & {head.Spouse!.Name}"
            : home.Policy.Shared ? "lodging for singles" : home.Residents.Count == 0 ? "empty" : "lodgers";
        Title("⌂", GlyphTheme.Tok("furn"), home.Name, $"{home.Policy.Name} home · {who}{Owner(room)}",
            "A home: its size sets what fits, its housing policy how it is furnished (F switches the policy, H edits policies).");
        Stats(($"{home.Residents.Count}/{plan.Residents}", "residents", "hi", null),
            ($"{home.Beds}", "beds", "hi", null),
            ($"{room.Cells.Count}", "cells", room.Cells.Count < Housing.MinCells ? "bad" : "hi", $"At least {Housing.MinCells} cells make a home"));
        GiftsHere(room);
        if (room.Faction == _ui.Me) GivenTo(home, given);
        Section("Fixtures");
        for (int s = 0; s < Housing.SlotCount; s++)
        {
            if (plan.Count[s] == 0 && home.Count(s) == 0) continue;
            int have = home.Count(s);
            float wear = home.Fixtures.Where(f => f.Slot == s).Select(f => f.Condition).DefaultIfEmpty(1).Min();
            BarRow(Housing.Slots[s], plan.Count[s] == 0 ? 1 : have / (float)plan.Count[s],
                $"{have}/{plan.Count[s]} {Catalog.FixtureTiers[plan.Tier[s]]}{(wear < 0.25f ? " worn" : "")}");
        }
        var shell = home.Shell;
        Section("Building");
        BarRow("Walls", shell.Enclosure, shell.Enclosure <= 0 ? "none" : $"{shell.Enclosure:P0} {string.Join(", ", shell.Materials)}");
        KV("Windows", shell.Windows.ToString());
        KV("Floor", shell.Floored > 0 ? $"{shell.Floored:P0} {Catalog.FixtureTiers[Math.Clamp((int)MathF.Round(shell.FloorTier), 0, 3)]}" : "bare", shell.Floored > 0 ? "hi" : "dim");
        KV("Roof", shell.Covered > 0 ? $"{shell.Covered:P0} {Catalog.FixtureTiers[Math.Clamp((int)MathF.Round(shell.RoofTier), 0, 3)]}" : "open sky", shell.Covered > 0 ? "hi" : "dim");
        if (shell.Enclosure <= 0) Note("!", "No walls: raise them with Build (B), Structures.", "Warn");
        if (home.Residents.Count > 0)
        {
            Section("Living here");
            foreach (var c in home.Residents)
            {
                var row = new HBoxContainer();
                row.AddChild(new GlyphChip("☺", GlyphTheme.Person(c.Id)));
                row.AddChild(G.Text(c.Name, cols: 12));
                row.AddChild(G.Text(c.IsChild ? "child" : c.EducationName, "Dim", cols: 10));
                int noble = Housing.NobleTier(sim, c);
                float score = Housing.Score(home, c, noble);
                row.AddChild(new GlyphBar(score, 0, null, $"{score * 100,3:0}%"));
                Into.AddChild(row);
                if (Housing.Beneath(home, c, noble) is { } beneath)
                    Note("♛", $"{c.Name} is a {Colony.Core.Lore.Nobility.TierName(noble, sim.Factions[c.Faction].Race)}: this home is beneath them ({beneath}). Give them a finer one.", "Warn");
            }
        }
    }

    private int _givingHome = -1; // the home whose "Give to" list is open

    /// <summary>Who the home is given to, and the list to give it to one of the colony's champions (nobles first: they want
    /// homes of their own).</summary>
    private void GivenTo(Home home, Colonist? given)
    {
        var sim = _ui.Sim;
        var cell = home.Room.Cells.First();
        int id = home.Room.Id;
        bool open = _givingHome == id;
        var row = new HBoxContainer();
        row.AddChild(G.Text(given != null ? $"Given to {given.Name}" : "Open to anyone the colony houses", given != null ? "Hi" : "Dim", expand: true));
        row.AddChild(G.Button(open ? " Give to ▴ " : " Give to… ", () => _givingHome = open ? -1 : id,
            "Give this home to one of your champions: they and their family move in, and nobody else lodges here"));
        if (given != null) row.AddChild(G.Button(" Open ", () => _ui.Tool.Issue(new Colony.Core.Commands.AssignHome(cell, -1)), "Take it back: anyone may live here again"));
        Into.AddChild(row);
        if (!open) return;
        var who = sim.Colonists.Where(c => c.Faction == home.Room.Faction && !c.IsFolk && !c.IsMachine && !c.IsCaptive && !c.IsChild && !c.NoNeeds)
            .OrderByDescending(c => Housing.NobleTier(sim, c)).ThenBy(c => c.Name, StringComparer.Ordinal).ToList();
        foreach (var c in who)
        {
            var pick = new HBoxContainer();
            int noble = Housing.NobleTier(sim, c);
            pick.AddChild(new GlyphChip("☺", GlyphTheme.Person(c.Id)));
            pick.AddChild(G.Text(c.Name, cols: 14));
            pick.AddChild(G.Text(noble > 0 ? Colony.Core.Lore.Nobility.TierName(noble, sim.Factions[c.Faction].Race) : c.EducationName, noble > 0 ? "Accent" : "Dim", cols: 12));
            pick.AddChild(G.Text(c.Home is { } h ? (h == home ? "lives here" : $"in {h.Name}") : "no home", "Faint", expand: true));
            int cid = c.Id;
            pick.AddChild(G.Button(" Give ", () => { _ui.Tool.Issue(new Colony.Core.Commands.AssignHome(cell, cid)); _givingHome = -1; },
                $"{c.Name}{(c.InFamily ? " and their family" : "")} move in; nobody else lodges here"));
            Into.AddChild(pick);
        }
    }

    /// <summary>Stock limits a machine can be set to (0: none).</summary>
    private static readonly int[] LimitSteps = [0, 10, 20, 50, 100, 200, 500];

    private static Color TierColor(Colony.Core.Agents.FolkTier t) =>
        new(((t.Color >> 16) & 255) / 255f, ((t.Color >> 8) & 255) / 255f, (t.Color & 255) / 255f);

    /// <summary>A hall: its folk, their tier, and how well each need is met (the worst holds it back).</summary>
    private void HallPanel(Colony.Core.Agents.FolkDistrict d)
    {
        var sim = _ui.Sim;
        var room = d.Room;
        var folk = sim.Factions[room.Faction].Folk;
        var tier = d.TierInfo;
        Title("Ω", TierColor(tier), room.Name, $"{Catalog.Hall.Name} of {tier.Name}{Owner(room)}", Catalog.Hall.About);
        int crates = room.Count(PartRole.Input), wanted = room.CratesWanted;
        Stats(($"{d.Count}/{d.Capacity}", "folk", d.Count >= d.Capacity ? "warn" : "hi", null),
            (tier.Name, "tier", "accent", d.Tier + 1 < Catalog.FolkTiers.Count
                ? $"Meet every need above {Colony.Core.Balance.FolkRise:P0} for {Colony.Core.Balance.FolkRiseDays} days and they rise to {Catalog.FolkTiers[d.Tier + 1].Name}"
                : "The highest tier"),
            ($"{d.PortersOut}", "porters", "accent", d.PorterSetting < 0 ? $"Automatic: one per {Colony.Core.Balance.FolkPerPorter} folk" : $"Set to {d.PorterSetting}"),
            ($"{crates}", "crates", crates == 0 && d.Markets.Count == 0 ? "bad" : crates < wanted && d.Markets.Count == 0 ? "warn" : "hi", $"Its needs fill {wanted} crates"));
        if (!d.InSphere) Note("!", $"Outside every {folk.MonumentWord(sim).ToLowerInvariant()}'s sphere: it rises no higher than {Catalog.FolkTiers[d.TopTier].Name} and draws {Colony.Core.Balance.FolkOutsideDraw:P0} as many newcomers. Build one in reach.", "Warn");
        if (d.HeldBy >= 0) Note("!", $"Held back by {Colony.Core.Agents.Folk.Needs[d.HeldBy].Name.ToLowerInvariant()} ({d.Met[d.HeldBy]:P0} met)", "Warn");
        if (crates == 0 && d.Markets.Count == 0) Note("•", "No market crates: place input crates in it, or a market nearby.", "Bad");
        else if (crates < wanted && d.Markets.Count == 0) Note("•", $"Its needs fill {wanted} crates: place more.", "Warn");
        if (d.Employed > 0) KV("At work in guilds", d.Employed.ToString(), "accent");
        if (d.Farmers > 0) KV("Farming folk fields", d.Farmers.ToString(), "accent");
        if (d.Markets.Count > 0) KV("Shops at", string.Join(", ", d.Markets.Select(m => m.Room.Name)), "accent");
        if (room.Faction == _ui.Me)
        {
            var cell = room.Cells.First();
            var row = new HBoxContainer();
            row.AddChild(G.Text("Porters", "Dim", expand: true));
            row.AddChild(G.Button(" − ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetPorters(cell, Math.Max(0, d.Porters - 5))), "Five fewer porters: more folk free for guild crews", "Ghost"));
            row.AddChild(G.Button(" + ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetPorters(cell, d.Porters + 5)), "Five more porters: folk who haul for the colony", "Ghost"));
            row.AddChild(G.Button(" Auto ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetPorters(cell, -1)), $"One porter per {Colony.Core.Balance.FolkPerPorter} folk", "Ghost"));
            Into.AddChild(row);
            var levy = new HBoxContainer();
            levy.AddChild(G.Text(d.LevySetting > 0 ? $"Levy {d.LeviesOut}/{d.Levy} under arms" : "Levy: none", d.LevySetting > 0 ? "Warn" : "Dim", expand: true));
            levy.AddChild(G.Button(" − ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetLevy(cell, Math.Max(0, d.LevySetting - 5))), "Five fewer levies: they go home, leaving their gear where they stand", "Ghost"));
            levy.AddChild(G.Button(" + ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetLevy(cell, d.LevySetting + 5)), $"Five more levies: folk who take up arms (frail beside a colonist: {Colony.Core.Balance.LevyHealth} health), fetch what gear lies in the stores and muster at the hall: draft them (Military, M) to move with the squad, or send them scouting", "Ghost"));
            if (d.LevySetting > 0) levy.AddChild(G.Button(" None ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetLevy(cell, 0)), "Stand its levy down", "Ghost"));
            Into.AddChild(levy);
        }
        Section("Needs");
        foreach (var need in Colony.Core.Agents.Folk.Needs)
        {
            if (!d.Wants(need)) continue;
            float met = d.Met[need.Index];
            string goods = string.Join(" or ", need.Items.Select(i => i.Name.ToLowerInvariant()));
            var row = new HBoxContainer();
            row.AddChild(G.Text(need.Name, need.Tier > d.Tier ? "Dim" : "Text", cols: 14));
            row.AddChild(new GlyphBar(met, 0, met < Colony.Core.Balance.FolkFall ? "bad" : met < Colony.Core.Balance.FolkRise ? "warn" : null,
                need.Tier > d.Tier ? $"{met:P0} next" : $"{met:P0}"));
            row.MouseFilter = Control.MouseFilterEnum.Pass;
            row.SetMeta(GlyphWindow.HoldsTip, true);
            row.WithBanner(() => $"{need.Name}: met by {goods}." + (need.Tier > d.Tier ? $" Needed to rise to {Catalog.FolkTiers[need.Tier].Name}." : ""));
            Into.AddChild(row);
        }
        if (room.HallWants.Count > 0 && crates > 0)
        {
            Section("Its crates");
            foreach (var (item, want) in room.HallWants)
                Into.AddChild(new GlyphKV(ItemLook.Glyph(item), ItemLook.Color(item), item.Name, $"{Rooms.Stock(room, PartRole.Input, item, sim.Items, available: false)}/{want}"));
        }
        GiftsHere(room);
        Section("Recruits");
        Into.AddChild(G.Para($"A hall of {Colony.Core.Balance.FolkPerRecruit}+ sends you {G.Article(Catalog.EducationName(tier.Education))} colonist every {Colony.Core.Balance.FolkRecruitDays} days while a home has a free bed.", "Dim"));
        if (folk.Waiting > 0 && !folk.RoadReachable(sim)) Note("!", $"{folk.Waiting} folk wait on the road: no way leads from it to your halls.", "Warn");
    }

    /// <summary>A market (the halls it serves, what its stalls want) or a monument.</summary>
    private void SitePanel(Colony.Core.Agents.FolkSite s)
    {
        var sim = _ui.Sim;
        var room = s.Room;
        int crates = room.Count(PartRole.Input);
        if (!s.IsMarket)
        {
            MonumentPanel(s);
            return;
        }
        Title("∩", RoomView.RoomColor(room.Type) with { A = 1 }, room.Name, $"{room.Type.Name}{Owner(room)}",
            room.Type.About + " Halls shop here after their own crates run out, sending a pack animal back and forth. It sets out a stall for each good they need.");
        Stats(($"{crates}", "stalls", crates == 0 ? "bad" : "hi", null),
            ($"{s.Serves.Count}", "halls", s.Serves.Count == 0 ? "warn" : "accent", $"Halls within {Colony.Core.Balance.FolkMarketReach} tiles"),
            ($"{s.Serves.Sum(d => d.Count)}", "folk", "accent", null));
        int stalls = room.CratesWanted;
        if (crates < stalls) Note("•", room.HandCrates ? $"Its halls' goods want {stalls} stalls and {crates} stand: place more." : $"Setting out stalls: one for each good its halls need ({stalls}).", room.HandCrates ? "Warn" : "Faint");
        else if (crates == 0 && room.HallWants.Count == 0) Note("•", "No stalls yet: it sets them out itself once a hall is in reach.", "Faint");
        if (s.Serves.Count == 0) Note("!", $"No hall within {Colony.Core.Balance.FolkMarketReach} tiles.", "Warn");
        if (room.HallWants.Count > 0)
        {
            Section("Stocked for them");
            foreach (var (item, want) in room.HallWants)
                Into.AddChild(new GlyphKV(ItemLook.Glyph(item), ItemLook.Color(item), item.Name, $"{Rooms.Stock(room, PartRole.Input, item, sim.Items, available: false)}/{want}"));
        }
        if (s.Serves.Count > 0)
        {
            Section("Halls it serves");
            foreach (var d in s.Serves) Into.AddChild(new GlyphKV("Ω", TierColor(d.TierInfo), d.Room.Name, $"{d.Count} {d.TierInfo.Name.ToLowerInvariant()}", "dim"));
        }
    }

    /// <summary>
    /// A monument: its rank, sphere and store at a glance; its perks to buy (each with a tip); a festival; its keeper; its
    /// stations at work and its crates; what the next rank asks and the button; the halls in its sphere; its name.
    /// </summary>
    /// <summary>What a monument's grandeur is made of, and what it does.</summary>
    private static string GrandeurTip(ColonySim sim, Room room)
    {
        var (size, decor, materials, mist) = Colony.Core.Agents.Folk.GrandeurParts(sim, room);
        return $"Grandeur {room.Grandeur} (assessed at each day's turn; now {size + decor + materials + mist}): size {size}, stations and fittings {decor}, " +
               $"floors and walls {materials}, waterfall mist {mist}. Every {Colony.Core.Balance.GrandeurPerTile} widens its sphere a tile " +
               $"(now +{Culture.GrandeurReach(room.Grandeur)}, at most +{Colony.Core.Balance.GrandeurReachMax}). Grand monuments push culture borders further.";
    }

    private void MonumentPanel(Colony.Core.Agents.FolkSite s)
    {
        var sim = _ui.Sim;
        var room = s.Room;
        var kind = s.Kind!;
        var folk = sim.Factions[room.Faction].Folk;
        var cell = room.Cells.First();
        bool mine = room.Faction == _ui.Me;
        string word = folk.MonumentWord(sim);
        string good = kind.Good.Name.ToLowerInvariant();
        var color = RoomView.RoomColor(room.Type) with { A = 1 };
        bool top = s.Rank >= Culture.MaxRank;

        bool heart = folk.Heart == s;
        string? greatName = room.Great ? kind.Great!.NameIn(sim.Factions[room.Faction].Race) : null;
        Title(kind.Glyph, color, room.Name, $"{room.Type.Name} · {word} of rank {Culture.Numeral(s.Rank)}{(greatName != null ? $" · {greatName}" : "")}{(heart ? " · the heart" : "")}{Owner(room)}",
            $"{room.Type.About} Its stations turn what haulers bring into {good} for its store; the store buys its perks and festivals, and what it has made in all counts toward its next rank.");
        Stats((Culture.Numeral(s.Rank), "rank", "accent", top ? "Rank V, the highest" : $"Rank {Culture.Numeral(s.Rank + 1)} asks for what is listed under Next rank"),
            (s.Built ? $"{s.Reach}" : "0", "sphere", s.Built ? "accent" : "warn", s.Built ? $"Its gifts reach every room within {s.Reach} tiles (rank V: {Culture.Reach(Culture.MaxRank)})" : "It reaches nothing until a station of its own is built"),
            ($"{room.Store}/{room.StoreCap}", good, "good", $"{kind.Good.Name} in its store, to spend on perks and festivals ({room.Made} made in all). It holds {room.StoreCap} at rank {Culture.Numeral(room.MonumentRank)} (more each rank); full, its stations stop until some is spent"),
            ($"{s.ServedFolk}", "folk near", "hi", $"{G.Plural(s.Serves.Count, "hall")} in its sphere"),
            ($"{room.Grandeur}", "grandeur", "accent", GrandeurTip(sim, room)));
        if (heart) Note("♥", $"The colony's heart: its first {word.ToLowerInvariant()}. Newcomers, settlers, pilgrims and champions arrive here, and leavers set off from here.", "Accent");
        if (greatName != null) Note("★", $"{greatName}: {kind.Great!.About} Its gifts reach every room of the colony; it adds {kind.Great.Renown} renown.", "Good");
        if (!s.Built)
            Note("!", $"It reaches nothing yet: build one of its stations ({string.Join(", ", room.Type.Stations.Select(p => p.Name.ToLowerInvariant()))}) from Build > Culture.", "Warn");
        if (mine)
        {
            var row = new HBoxContainer();
            var name = new LineEdit { Text = room.Title ?? "", PlaceholderText = $"Name this {room.Type.Name.ToLowerInvariant()}", MaxLength = 40, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CaretBlink = true };
            void Rename() { _ui.Tool.Issue(new Colony.Core.Commands.NameMonument(cell, name.Text)); name.ReleaseFocus(); }
            name.TextSubmitted += _ => Rename();
            row.AddChild(name);
            row.AddChild(G.Button(" Name ", Rename, "Give it a name of your own (empty: its type and number again)", "Ghost"));
            Into.AddChild(G.Gap(0.3f));
            Into.AddChild(row);
        }

        if (room.Type.IsTemple) TemplePanel(s, mine); // its god
        if (room.Type.IsMeadHall) InnPanel(s, mine); // the inn: revelry, doors, performers, instruments, travellers
        WorksPanel(s); // its shelves (a library's tomes, a gallery's paintings, a mead hall's songs)

        // Perks: what each gives now, and the button for the next level (its cost); the tip lists every level.
        Section($"Perks · {room.Store} {good} to spend{(room.StoreRoom == 0 ? " (store full: its stations wait)" : "")}");
        foreach (var perk in kind.Perks)
        {
            int level = room.PerkLevel(perk.Index);
            int now = s.Gives(perk.Gift);
            var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Pass };
            var kv = new GlyphKV(kind.Glyph, level > 0 ? color : GlyphTheme.Tok("faint"), GiftInfo.Name(perk.Gift),
                level == 0 ? "—" : $"{GiftInfo.Amount(perk.Gift, now)} · {Culture.Numeral(level)}", level > 0 ? "good" : "faint");
            row.AddChild(kv);
            string ladder = string.Join("  ", perk.Values.Select((v, i) => $"{Culture.Numeral(i + 1)} {GiftInfo.Amount(perk.Gift, v)} ({CulturePerk.Cost(i + 1)})"));
            string where = GiftInfo.ColonyWide(perk.Gift) ? "For the whole colony (the best monument's counts)."
                : GiftInfo.OnGround(perk.Gift) ? $"Anywhere within {Culture.Reach(s.Rank)} tiles of it (the best monument's counts)."
                : $"For every room within {Culture.Reach(s.Rank)} tiles (the best of each kind counts; different kinds add up).";
            string tip = $"{GiftInfo.Name(perk.Gift)}: {GiftInfo.About(perk.Gift)} {where} Levels (cost in {good}): {ladder}. No level above the {word.ToLowerInvariant()}'s rank." +
                (s.Kept ? $" Its keeper adds {Colony.Core.Balance.KeeperBoost}%." : "");
            row.SetMeta(GlyphWindow.HoldsTip, true);
            row.WithBanner(() => tip);
            if (mine && level < Culture.MaxRank)
            {
                int cost = CulturePerk.Cost(level + 1);
                var block = folk.PerkBlock(sim, s, perk.Index);
                if (block == null)
                    row.AddChild(G.Button($" {GiftInfo.Amount(perk.Gift, perk.At(level + 1))} · {cost} ", () => _ui.Tool.Issue(new Colony.Core.Commands.BuyPerk(cell, perk.Index)),
                        $"Buy level {Culture.Numeral(level + 1)}: {GiftInfo.Line(perk.Gift, perk.At(level + 1))} for {cost} {good}"));
                else if (level >= s.Rank)
                    row.AddChild(G.Text($"at rank {Culture.Numeral(level + 1)}", "Faint", cols: 11, align: HorizontalAlignment.Right));
                else
                    row.AddChild(G.Text($"{cost} {good}", "Faint", cols: 11, align: HorizontalAlignment.Right));
            }
            Into.AddChild(row);
        }

        // Festival.
        if (mine)
        {
            var row = new HBoxContainer();
            if (s.Festive(sim.Tick))
                row.AddChild(G.Text($"♫ Festival on: {(room.FestivalUntil - sim.Tick) / ColonySim.TicksPerSecond / 60 + 1} min left", "Good", expand: true));
            else
            {
                row.AddChild(G.Text("Festival", "Dim", expand: true));
                var why = folk.FestivalBlock(sim, s);
                var b = G.Button($" Hold one · {Colony.Core.Balance.FestivalCost} {good} ", () => _ui.Tool.Issue(new Colony.Core.Commands.HoldFestival(cell)),
                    why ?? $"For half a day the folk of its sphere flock to it, colonists living there are merrier ({GiftInfo.Amount(Gift.Mood, Colony.Core.Balance.FestivalMood)}) and its halls rise sooner ({GiftInfo.Amount(Gift.TierRise, Colony.Core.Balance.FestivalRise)})");
                b.Disabled = why != null;
                row.AddChild(b);
            }
            Into.AddChild(row);
        }

        // Keeper.
        {
            var keeper = room.Keeper >= 0 ? sim.Colonists.FirstOrDefault(c => c.Id == room.Keeper) : null;
            var row = new HBoxContainer();
            row.AddChild(G.Text("Keeper", "Dim", cols: 9));
            row.AddChild(G.Text(keeper is null ? "none" : $"{keeper.Name} (+{Colony.Core.Balance.KeeperBoost}%)", keeper is null ? "Faint" : "Accent", expand: true));
            if (mine)
            {
                var pool = sim.Colonists.Where(c => c.Faction == room.Faction && !c.IsPorter && !c.IsOperator && !c.IsMachine && !c.Dead && !c.IsChild).OrderBy(c => c.Id).ToList();
                if (pool.Count > 0)
                {
                    var nextOne = pool.FirstOrDefault(c => c.Id > room.Keeper) ?? pool[0];
                    row.AddChild(G.Button(keeper is null ? " Appoint › " : " Next › ", () => _ui.Tool.Issue(new Colony.Core.Commands.AppointKeeper(cell, nextOne.Id)),
                        $"Appoint {nextOne.Name}: a keeper raises everything its perks give by {Colony.Core.Balance.KeeperBoost}% (a colonist keeps one monument at a time)", "Ghost"));
                }
                if (keeper is not null)
                    row.AddChild(G.Button(" × ", () => _ui.Tool.Issue(new Colony.Core.Commands.AppointKeeper(cell, -1)), "Dismiss the keeper", "Ghost"));
            }
            Into.AddChild(row);
        }

        // Guild seats: one a rank (a guildhall three), for chartered workshops in its sphere.
        {
            var (used, seats) = folk.Seats(sim, s);
            KV("Guild seats", s.Built ? $"{used}/{seats}" : "none until built", used >= seats ? "warn" : "hi",
                $"Guilds sit in a {word.ToLowerInvariant()}'s sphere: each seats as many chartered workshops as its rank, a guildhall three a rank (the seats of every {word.ToLowerInvariant()} in reach count).");
            if (kind.PaysCharters)
            {
                var guilds = sim.Factions[room.Faction].Guilds;
                KV("Charters' upkeep", $"{guilds.UpkeepDue(sim)} commissions a day", "hi",
                    $"Commissions in your guildhalls' stores keep your charters: the first {Colony.Core.Balance.GuildFreeCharters} are free, each one past them costs {Colony.Core.Balance.CharterUpkeep} a day (unpaid, a guild works {Colony.Core.Balance.GuildUnpaidFactor:0.#}x slower).");
            }
        }

        // Its stations at work and its crates.
        Section("At work");
        string status = Rooms.Status(room, sim);
        Note(status.StartsWith("working") ? "►" : "•", status, status.StartsWith("working") ? "Good" : "Warn");
        MachineRows(room, showLimits: false);
        CrateRows(room);
        BlueprintRows(room);

        // The next rank: each ask, met or not, and the button.
        Section(top ? "Rank V, the highest" : $"Next rank · {Culture.Numeral(s.Rank + 1)}");
        if (top) Into.AddChild(G.Para($"Its sphere reaches {s.Reach} tiles; every perk can go to level V.", "Good"));
        else
        {
            var needs = folk.NextRank(sim, s);
            foreach (var n in needs)
            {
                var kv = new GlyphKV(n.Met ? "√" : "·", GlyphTheme.Tok(n.Met ? "good" : "warn"), n.What, n.Have, n.Met ? "good" : "warn");
                kv.SetMeta(GlyphWindow.HoldsTip, true);
                kv.WithBanner(() => NeedTip(n, s));
                Into.AddChild(kv);
            }
            if (mine)
            {
                var block = folk.RaiseBlock(sim, s);
                var row = new HBoxContainer();
                bool allMet = needs.All(n => n.Met);
                row.AddChild(G.Text($"Sphere {Culture.Reach(s.Rank + 1)} tiles, perks to {Culture.Numeral(s.Rank + 1)}", block == null && allMet ? "Good" : "Faint", expand: true));
                if (block == null)
                    row.AddChild(G.Button($" Raise to {Culture.Numeral(s.Rank + 1)} ", () => _ui.Tool.Issue(new Colony.Core.Commands.RaiseMonument(cell)),
                        (allMet ? "" : "Dev mode: without the asks. ") + (kind.HasKeystone(s.Rank + 1) ? "The keystone is set in place (used up); its sphere widens at once" : "Its sphere widens at once"), "Primary"));
                Into.AddChild(row);
            }
        }

        // Its great work: one in the world.
        if (kind.Great is { } great && !room.Great)
        {
            string name = great.NameIn(sim.Factions[room.Faction].Race);
            var standing = sim.Rooms.All.FirstOrDefault(r => r.Great && r.Type == room.Type);
            Section($"Great work · {name}");
            if (standing != null)
                Note("★", $"{great.NameIn(sim.Factions[standing.Faction].Race)} stands at {standing.Name}{(standing.Faction != room.Faction ? $" ({sim.Factions[standing.Faction].Name}'s)" : "")}: there is one in the world.", "Dim");
            else
            {
                Into.AddChild(G.Para($"{great.About} At rank V it can become {name}: its gifts then reach the whole colony, and it adds {great.Renown} renown. Only one colony in the world can raise it.", "Dim"));
                foreach (var (item, count) in great.Items)
                {
                    int have = Rooms.Stock(room, PartRole.Input, item, sim.Items, available: true);
                    Into.AddChild(new GlyphKV(ItemLook.Glyph(item), ItemLook.Color(item), $"{count} {item.Name.ToLowerInvariant()} in its crates", $"{System.Math.Min(have, count)}/{count}", have >= count ? "good" : "warn"));
                }
                Into.AddChild(new GlyphKV(kind.Glyph, color, $"{great.Store} {good} from its store", $"{System.Math.Min(room.Store, great.Store)}/{great.Store}", room.Store >= great.Store ? "good" : "warn"));
                if (mine)
                {
                    var why = folk.GreatBlock(sim, s);
                    var b = G.Button($" Raise {name} ", () => _ui.Tool.Issue(new Colony.Core.Commands.MakeGreatWork(cell)), why ?? "Its goods are set in place and its store spent", "Primary");
                    b.Disabled = why != null;
                    Into.AddChild(b);
                }
            }
        }

        if (s.IsGallery)
        {
            Section("On show");
            var shown = folk.ShownAt(room).ToList();
            if (shown.Count == 0) Note("•", "Nothing yet: its spare crates show the colony's renowned goods (each kind counts once).", "Dim");
            foreach (var t in shown) Into.AddChild(new GlyphKV(ItemLook.Glyph(t), ItemLook.Color(t), t.Name, $"renown {t.Def.Renown}", "accent"));
        }
        Section("Visitors");
        int pilgrims = folk.Renown * Colony.Core.Balance.FolkPilgrimsPerRenown * (100 + folk.ColonyGift(Gift.Pilgrims)) / 100;
        KV("Here now", $"{s.VisitorCount} folk", "hi", "Folk of the halls in its sphere gather here a while (and flock to it in a festival); pilgrims come down the road to see your monuments.");
        KV("Colony's renown", $"{folk.Renown} · {pilgrims} pilgrims a day", "accent", $"Renown: each kind of wonder a gallery shows, each monument's rank, and a gallery's renown perk. {Colony.Core.Balance.FolkPilgrimSettle:P0} of pilgrims stay on in your halls while there is room.");
        if (s.Serves.Count > 0)
        {
            Section("Halls in its sphere");
            foreach (var d in s.Serves.OrderByDescending(d => d.Count).Take(8))
                Into.AddChild(new GlyphKV("Ω", TierColor(d.TierInfo), d.Room.Name, $"{d.Count} {d.TierInfo.Name.ToLowerInvariant()}", "dim"));
            if (s.Serves.Count > 8) Into.AddChild(G.Para($"and {s.Serves.Count - 8} more", "Faint"));
        }
    }

    /// <summary>What the monuments whose sphere a room lies in give it, one row each with a tip (nothing if none reach it).</summary>
    private void GiftsHere(Room room)
    {
        var gifts = Enumerable.Range(0, GiftInfo.Count).Select(i => (Gift)i).Where(g => !GiftInfo.ColonyWide(g) && !GiftInfo.OnGround(g) && room.Gift(g) > 0).ToList();
        if (gifts.Count == 0) return;
        Section("From monuments");
        foreach (var g in gifts)
        {
            var kv = new GlyphKV("♦", GlyphTheme.Tok("accent"), GiftInfo.Name(g), GiftInfo.Amount(g, room.Gift(g)), "good");
            kv.SetMeta(GlyphWindow.HoldsTip, true);
            kv.WithBanner(() => $"{GiftInfo.About(g)} From the best monument of each kind whose sphere reaches this room.");
            Into.AddChild(kv);
        }
    }

    private static string NeedTip(Colony.Core.Agents.Folk.RankNeed n, Colony.Core.Agents.FolkSite s) =>
        n.Keystone ? "A one-time delivery: haulers bring it to its crates once everything else is met, and raising it sets the keystone in place (used up)."
        : n.What.Contains("made in all") ? "Everything its stations have made, ever (spending the store doesn't take it back)."
        : n.What.Contains("floor") ? "Mark out more floor with its room tool (drag beside it; touching floor joins up)."
        : n.What.Contains("folk") ? $"Folk living in halls whose outline lies within {s.Reach} tiles of its own (a level counts two)."
        : "At least one hall in its sphere must have risen this far (meet its needs).";

    /// <summary>A workshop's guild: proof toward a charter and the button, or the chartered guild's crews.</summary>
    private void GuildRows(Room room)
    {
        if (room.Faction != _ui.Me) return; // another colony's charter is its own business
        var cell = room.Cells.First();
        Section(room.Chartered ? "Guild ⚑" : "Guild charter");
        var run = room.PartsWithRole(PartRole.Machine).Where(m => m.GuildRun).ToList();
        if (room.Chartered)
        {
            int staffed = run.Count(m => m.GuildStaffed), folk = run.Where(m => m.GuildStaffed).Sum(Colony.Core.Agents.Guilds.CrewOf);
            KV("Crews", $"{staffed}/{run.Count} machines · {folk} folk", staffed == run.Count && run.Count > 0 ? "good" : "warn",
                $"Folk from your halls work its goods machines ({Colony.Core.Balance.GuildCrewPerSize} a size step; learned recipes need halls of a learned tier). Your colonists leave them be; haulers and belts still fill and empty its crates.");
            KV("Made by the guild", G.Plural(room.GuildBatches, "batch", "batches"));
            var guilds = _ui.Sim.Factions[room.Faction].Guilds;
            int due = guilds.UpkeepDue(_ui.Sim), held = guilds.UpkeepHeld(_ui.Sim);
            KV("Upkeep", room.GuildUnpaid ? $"unpaid: {Colony.Core.Balance.GuildUnpaidFactor:0.#}x slower" : due > 0 ? $"colony: {due} commissions a day · {held} held" : "free",
                room.GuildUnpaid ? "bad" : due > held ? "warn" : "good",
                $"Your first {Colony.Core.Balance.GuildFreeCharters} charters keep for nothing; each one past them costs {Colony.Core.Balance.CharterUpkeep} commissions a day from your guildhalls' stores, paid at the day's turn. Unpaid, its crews work {Colony.Core.Balance.GuildUnpaidFactor:0.#}x slower until the next.");
            var row = new HBoxContainer();
            row.AddChild(G.Text("", expand: true));
            row.AddChild(G.Button(" End the charter ", () => _ui.Tool.Issue(new Colony.Core.Commands.CharterGuild(cell, false)), "Colonists work it again (batches under way finish)", "Ghost"));
            Into.AddChild(row);
            return;
        }
        int proof = Colony.Core.Balance.GuildProofBatches;
        BarRow("Proven by hand", Math.Min(1f, room.HandBatches / (float)proof), $"{Math.Min(room.HandBatches, proof)}/{proof} batches", room.HandBatches >= proof ? "good" : null);
        var seatBlock = _ui.Sim.Factions[room.Faction].Folk.CharterBlock(_ui.Sim, room);
        if (room.CharterBlock is null && seatBlock != null && !room.Chartered) Note("•", seatBlock, "Warn");
        if (seatBlock is null && !room.Chartered)
        {
            var row = new HBoxContainer();
            row.AddChild(G.Text("Folk from the halls can run it now.", "Dim", expand: true));
            row.AddChild(G.Button(" Charter a guild ", () => _ui.Tool.Issue(new Colony.Core.Commands.CharterGuild(cell, true)), "Folk from your halls take over its goods machines; colonists leave them be", "Primary"));
            Into.AddChild(row);
        }
    }

    private void PrisonPanel(Room room)
    {
        var sim = _ui.Sim;
        var held = sim.Colonists.Where(c => c.IsCaptive && c.Faction == room.Faction).OrderBy(c => c.Id).ToList();
        Title("‡", RoomView.RoomColor(room.Type) with { A = 1 }, room.Name, $"{room.Cells.Count} cells · {G.Plural(held.Count, "captive")}", room.Type.About);
        Section("Captives");
        if (held.Count == 0) Into.AddChild(G.Para("Nobody. Struck-down foes your colonists bind are brought here once on their feet.", "Faint"));
        foreach (var c in held)
            KV(c.Name, $"{Colonist.FateName(c.Fate).ToLowerInvariant()}{(c.InPrison(sim) ? "" : ", out")} · {c.Describe()}", c.Fate == Fate.Slave ? "bad" : "hi");
    }

    /// <summary>A court (Courts): the role it is given to and who holds that now, its grandeur part by part against what the role
    /// needs, its furnishing and treasure, and Give to… (the appoint pop-up).</summary>
    private void CourtPanel(Room room)
    {
        var sim = _ui.Sim;
        var court = sim.Courts.Of(room.Id);
        Title("♛", RoomView.RoomColor(room.Type) with { A = 1 }, room.Name, $"{room.Cells.Count} cells{Owner(room)}", room.Type.About);
        if (court is null) { Into.AddChild(G.Para("Opening: it asks for its furnishing shortly.", "Faint")); return; }
        int race = sim.Factions[room.Faction].Race;
        int need = court.Role.Kind switch
        {
            Colony.Core.Lore.RoleKind.Seat => Colony.Core.Balance.CourtSeatGrandeur,
            Colony.Core.Lore.RoleKind.Title when sim.Nobility.Title(court.Role.Index) is { } t => Colony.Core.Balance.NobleGrandeur[t.Tier - 1],
            _ => 0,
        };
        string holder = court.Role.Kind switch
        {
            Colony.Core.Lore.RoleKind.Seat => sim.Council.HolderOf(sim, room.Faction, (Colony.Core.Lore.Seat)court.Role.Index)?.Name ?? "the seat stands empty",
            Colony.Core.Lore.RoleKind.Title => sim.Colonists.FirstOrDefault(c => c.Id == sim.Nobility.Title(court.Role.Index)?.Holder)?.Name ?? "the title is vacant",
            _ => "",
        };
        int pieces = sim.Courts.PiecesIn(room.Id).Count(), wanted = Colony.Core.Lore.Courts.Wanted(court, room.Cells.Count).Count;
        Stats((court.Grandeur.ToString(), "grandeur", need > 0 && court.Grandeur < need ? "warn" : "accent", need > 0 ? $"Its role needs {need}" : "Give it to a role"),
            ($"{pieces}/{wanted}", "furnishing", pieces < wanted ? "warn" : "good", "Pieces set up of those its tier asks for: haulers carry them straight in"),
            (court.Treasure.ToString(), "treasure", court.Treasure > 0 ? "accent" : "dim", "Treasure asked for, kept on show in it"));
        if (court.Role.IsNone) Note("•", "Given to no one: give it to a council seat or a noble title.", "Warn");
        else
        {
            KV("Court of the", Colony.Core.Lore.Courts.RoleName(sim, room.Faction, court.Role), "hi");
            KV("Held by", holder, holder.Contains(' ') && !holder.StartsWith("the ") ? "hi" : "warn");
            if (need > 0) Into.AddChild(new GlyphMeter("♦", "Grandeur", court.Grandeur / (float)need, $"{court.Grandeur} of {need}", court.Grandeur >= need ? "good" : "warn", 10, 16));
        }
        var p = sim.Courts.PartsOf(sim, court);
        Section("Grandeur");
        KV("Size · fittings · built of", $"{p.Size} · {p.Fittings} · {p.Materials}", "dim");
        KV("Furnishing · treasure", $"{p.Furnishing} · {p.Treasure}", "dim");
        KV("Statues · relics · works", $"{p.Statues} · {p.Relics} · {p.Works}", "dim");
        if (room.Faction != _ui.Me) return;
        // Furnishing: the tier and the treasure it asks for, set right here, and what haulers are still to bring in.
        Section("Furnishing");
        var cell = room.Spot;
        int tier = court.FurnishTier, treasure = court.Treasure;
        var set = new HBoxContainer();
        set.AddChild(G.Text(tier == 0 ? "None" : $"Tier {tier}", "Hi", cols: 9));
        set.AddChild(G.Button(" − ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetCourt(cell, tier - 1, treasure)), "Plainer furnishing (0: none) for the pieces still to come", "Ghost"));
        set.AddChild(G.Button(" + ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetCourt(cell, tier + 1, treasure)), "Finer furnishing for the pieces still to come: a throne and a table, rugs or hangings, lamps", "Ghost"));
        set.AddChild(G.Text($"  Treasure {treasure}", "Hi", cols: 14));
        set.AddChild(G.Button(" −10 ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetCourt(cell, tier, treasure - 10)), "Less treasure asked for", "Ghost"));
        set.AddChild(G.Button(" +10 ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetCourt(cell, tier, treasure + 10)), "More treasure on show: jewellery, cut gems, regalia", "Ghost"));
        Into.AddChild(set);
        var wants = sim.Courts.Wants(court);
        if (wants.Count == 0) Note("✓", tier == 0 && treasure == 0 ? "Asks for nothing: raise its tier to have it furnished." : "Everything it asks for is in place.", "Good");
        else
        {
            Note("•", "Haulers carry these straight in from the stores (no crates): make them and they come.", "Dim");
            foreach (var (item, n) in wants)
            {
                int stock = 0;
                foreach (var (at, pile) in sim.Items.All)
                    if (Colony.Core.Lore.Courts.Fits(item, pile.Type) && sim.Rooms.RoomAt(at) is not { Type.IsCourt: true }) stock += pile.Count;
                KV($"{n} × {item.Name}", stock > 0 ? $"{stock} in store" : "none made yet", stock >= n ? "good" : stock > 0 ? "hi" : "warn");
            }
        }
        var row = new HBoxContainer();
        int id = room.Id;
        row.AddChild(G.Button(court.Role.IsNone ? " Give to… " : " Give to another… ", () =>
        {
            if (_ui.Window("appoint") is not AppointWindow w) return;
            w.ForCourt(id);
            _ui.OpenWindow("appoint");
        }, "Give this court to a seat or a title", court.Role.IsNone ? "Primary" : ""));
        row.AddChild(G.Button(" Council ", () => { if (_ui.Window("council") is CouncilWindow c) { c.Page = 2; _ui.OpenWindow("council"); } }, "The courts page of the Council window", "Ghost"));
        Into.AddChild(row);
    }

    /// <summary>A hospital: its beds and patients, the medicine in its crates, its doctors (assign and let go), its settings.</summary>
    private void HospitalPanel(Room room)
    {
        var sim = _ui.Sim;
        var h = sim.Hospitals.Of(room.Id);
        var beds = sim.Hospitals.BedsIn(room.Id).ToList();
        var patients = beds.Select(b => sim.Hospitals.Occupant(sim, b)).Where(c => c is not null).Select(c => c!).ToList();
        int medicine = sim.Hospitals.MedicineIn(sim, room);
        string medName = Hospitals.Medicine.Name.ToLowerInvariant();
        Title("+", RoomView.RoomColor(room.Type) with { A = 1 }, room.Name, $"{room.Cells.Count} cells{Owner(room)}", room.Type.About);
        if (h is null) { Into.AddChild(G.Para("Opening: its beds and crates come shortly.", "Faint")); return; }
        Stats(($"{patients.Count}/{beds.Count}", "patients", beds.Count == 0 ? "warn" : "hi", "Patients in its beds, of the beds set up (each bed is a place for one)"),
            ($"{medicine}", medName, medicine == 0 ? "warn" : "accent", $"In its crates: each treatment by a doctor here uses one, and is better for it"),
            ($"{h.Doctors.Count}", "doctors", h.Doctors.Count == 0 ? "warn" : "hi", "Colonists assigned to it: they do their rounds here first, however far"));
        if (beds.Count < h.BedsWanted) Note("•", $"{h.BedsWanted - beds.Count} more {Hospitals.BedItem(h.BedTier).Name.ToLowerInvariant()}s wanted: haulers bring them to its crates, then they are set up.", "Warn");
        if (room.Faction == _ui.Me)
        {
            var cell = room.Cells.First();
            void Row(string label, string tone, string tipLess, string tipMore, Action less, Action more)
            {
                var row = new HBoxContainer();
                row.AddChild(G.Text(label, tone, expand: true));
                row.AddChild(G.Button(" − ", less, tipLess, "Ghost"));
                row.AddChild(G.Button(" + ", more, tipMore, "Ghost"));
                Into.AddChild(row);
            }
            Row($"Beds {h.BedsWanted}", "Dim", "One bed fewer (those set up stay)", "One more bed: a place for another patient",
                () => _ui.Tool.Issue(new Colony.Core.Commands.SetHospital(cell, h.BedsWanted - 1, h.BedTier, h.MedicineWanted)),
                () => _ui.Tool.Issue(new Colony.Core.Commands.SetHospital(cell, h.BedsWanted + 1, h.BedTier, h.MedicineWanted)));
            Row($"Bed: {Hospitals.BedItem(h.BedTier).Name}", "Dim", "Plainer beds for new ones", $"Better beds for new ones: each tier heals {Colony.Core.Balance.HospitalBedTier:P0} faster",
                () => _ui.Tool.Issue(new Colony.Core.Commands.SetHospital(cell, h.BedsWanted, h.BedTier - 1, h.MedicineWanted)),
                () => _ui.Tool.Issue(new Colony.Core.Commands.SetHospital(cell, h.BedsWanted, h.BedTier + 1, h.MedicineWanted)));
            Row($"Keep {h.MedicineWanted} {medName}", "Dim", $"Five {medName} fewer in its crates", $"Five {medName} more in its crates",
                () => _ui.Tool.Issue(new Colony.Core.Commands.SetHospital(cell, h.BedsWanted, h.BedTier, h.MedicineWanted - 5)),
                () => _ui.Tool.Issue(new Colony.Core.Commands.SetHospital(cell, h.BedsWanted, h.BedTier, h.MedicineWanted + 5)));
        }
        Section("Patients");
        if (patients.Count == 0) Into.AddChild(G.Para("Nobody. Colonists hurt badly enough come and lie here until they are mended.", "Faint"));
        foreach (var c in patients) KV(c.Name, $"{c.Health}% · {c.Describe()}", c.Health < 50 ? "warn" : "hi");
        Section("Doctors");
        int skill = SkillBook.Medicine;
        string skillName = SkillBook.Def(skill).NameIn(sim.Factions[room.Faction].Race).ToLowerInvariant();
        foreach (int id in h.Doctors)
        {
            if (sim.Colonists.FirstOrDefault(c => c.Id == id) is not { } d) continue;
            var row = new HBoxContainer();
            row.AddChild(G.Text($"{d.Name} · {skillName} {d.SkillLevel(skill)} · {d.Describe()}", "Hi", expand: true));
            if (room.Faction == _ui.Me)
                row.AddChild(G.Button(" × ", () => _ui.Tool.Issue(new Colony.Core.Commands.AssignDoctor(room.Cells.First(), id, false)), "No longer a doctor here", "Ghost"));
            Into.AddChild(row);
        }
        if (room.Faction != _ui.Me) return;
        if (h.Doctors.Count == 0) Into.AddChild(G.Para($"None yet: assign colonists with {skillName}. Doctors here treat better than in the field and use its {medName}.", "Faint"));
        var free = _ui.Mine.Where(c => !c.IsChild && !c.IsCaptive && !h.Doctors.Contains(c.Id)).OrderByDescending(c => c.SkillLevel(skill)).ThenBy(c => c.Id).Take(5).ToList();
        foreach (var c in free)
        {
            var row = new HBoxContainer();
            string other = sim.Hospitals.DoctorAt(c.Id) is { } at && sim.Rooms.ById(at.Room) is { } r ? $" · doctors at {r.Name}" : "";
            row.AddChild(G.Text($"{c.Name} · {skillName} {c.SkillLevel(skill)}{other}", "Dim", expand: true));
            row.AddChild(G.Button(" Assign ", () => _ui.Tool.Issue(new Colony.Core.Commands.AssignDoctor(room.Cells.First(), c.Id, true)), $"Make {c.Name} a doctor here (its {skillName} work turned on)", "Ghost"));
            Into.AddChild(row);
        }
    }

    private void RoomPanel(Room room)
    {
        var sim = _ui.Sim;
        int levels = room.Cells.Select(c => c.Z).Distinct().Count();
        int machines = room.Count(PartRole.Machine), manned = room.PartsWithRole(PartRole.Machine).Count(m => m.ClaimedBy >= 0 || m.GuildStaffed);
        Title(room.Chartered ? "Γ" : "□", RoomView.RoomColor(room.Type) with { A = 1 }, room.Name,
            $"{room.Type.Name} {(room.Chartered ? "guild" : "workshop")}{Owner(room)}", room.Type.About);
        Stats(($"{manned}/{machines}", "manned", machines == 0 ? "warn" : "hi", "Machines being worked now"),
            ($"{room.Efficiency:P0}", "efficiency", "accent", "Tools and lanterns raise it, each covering so many machine tiles; skilled stations also want a roof (see Efficiency below)"),
            ($"{room.Cells.Count}", levels > 1 ? $"cells, {levels} lv" : "cells", "hi", null));
        string status = Rooms.Status(room, sim);
        Note(status.StartsWith("working") ? "►" : "•", status, status.StartsWith("working") || status.StartsWith("stocked") ? "Good" : "Warn");
        GiftsHere(room);
        if (machines > 0)
        {
            Section("Machines");
            MachineRows(room, showLimits: true);
            if (room.PartsWithRole(PartRole.Machine).FirstOrDefault()?.Recipe is { } first && _ui.Window("production") is ProductionWindow tree)
            {
                var link = new HBoxContainer();
                link.AddChild(G.Spacer());
                link.AddChild(G.Button(" ♣ In the production tree ", () => tree.ShowItem(first.Output), "Where its goods come from and what they go into (F11)", "Ghost"));
                Into.AddChild(link);
            }
        }
        if (machines > 0) EfficiencyRows(room);
        if (machines > 0) SupplyRows(room);
        RiteRows(room);
        BlueprintRows(room);
        RoomMoveRows(room);
        Section("Crates");
        CrateRows(room);
        GuildRows(room);
    }

    /// <summary>
    /// What makes the room's machines faster or slower, a line each (<see cref="Rooms.RateLines"/>): green what helps, red
    /// what is missing or hurts (a red line says what to do on hover), faint the notes. Lines for the whole room first (tools,
    /// lanterns, monuments), then the roof, a line a kind of station (how many of them stand under the open sky).
    /// </summary>
    private void EfficiencyRows(Room room)
    {
        var sim = _ui.Sim;
        var built = room.PartsWithRole(PartRole.Machine).Where(m => m.Recipe != null).ToList();
        if (built.Count == 0) return;
        var first = built[0];
        var shared = sim.Rooms.RateLines(first, first.Recipe!).Where(l => !IsRoof(l)).ToList();
        float best = built.Max(m => sim.Rooms.Rate(m, m.Recipe!));
        float worst = built.Min(m => sim.Rooms.Rate(m, m.Recipe!));
        string speed = Math.Abs(best - worst) < 0.005f ? $"{best:P0}" : $"{worst:P0}–{best:P0}";
        Section($"Efficiency · {speed}");
        foreach (var line in shared) RateRow(line.Name, line);
        foreach (var g in built.GroupBy(m => m.Type))
        {
            var station = g.Key;
            int open = g.Count(sim.Rooms.Unroofed), n = g.Count();
            var line = sim.Rooms.RateLines(open > 0 ? g.First(sim.Rooms.Unroofed) : g.First(), g.First().Recipe!).First(IsRoof);
            string name = $"{station.Name}: {line.Name.ToLowerInvariant()}" + (open > 0 && n > 1 ? $" ({open} of {n})" : "");
            RateRow(name, line);
        }

        static bool IsRoof(RateLine l) => l.Name is "Under a roof" or "Open to the sky" or "Works in the open";
    }

    /// <summary>One efficiency line: ✓ green, ✗ red or · faint, its name, the change it makes, its explanation on hover.</summary>
    private void RateRow(string name, RateLine line)
    {
        var (glyph, tone) = line.Tone switch
        {
            RateTone.Good => ("✓", "good"),
            RateTone.Bad => ("✗", "bad"),
            _ => ("·", "faint"),
        };
        string value = Math.Abs(line.Change) < 0.005f ? (line.Tone == RateTone.Bad ? "missing" : "–") : $"{line.Change:+0%;−0%}";
        var kv = new GlyphKV(glyph, GlyphTheme.Tok(tone), name, value, tone);
        kv.SetMeta(GlyphWindow.HoldsTip, true);
        kv.WithBanner(() => line.Tip);
        Into.AddChild(kv);
    }

    /// <summary>
    /// A room's machines, grouped by kind and recipe: a row naming the group and how fast it makes what it makes, then a
    /// card for each output its station can make (portrait, name, rate, inputs, stock; click to switch the group), and
    /// goods' stock limits.
    /// </summary>
    private void MachineRows(Room room, bool showLimits)
    {
        var sim = _ui.Sim;
        bool mine = room.Faction == _ui.Me;
        var totals = _ui.Totals;
        int schooled = sim.DevMode || room.Chartered ? int.MaxValue : _ui.Mine.Select(c => c.Education).DefaultIfEmpty(0).Max();
        // Grouped by station and the set of things they make (a card sets the whole group: Rooms.Alike).
        foreach (var g in room.PartsWithRole(PartRole.Machine).GroupBy(m => (m.Type, string.Join(",", m.Orders.Select(o => o.Recipe.Output.Id)))).ToList())
        {
            var station = g.Key.Type;
            var group = g.ToList();
            var orders = group[0].Orders;
            int working = group.Count(m => m.Working || m.GuildStaffed);
            // The group's rate: each order's rate by its share of the batches (its priority among them).
            int prioritySum = Math.Max(1, orders.Sum(o => o.Priority));
            double perMinute = orders.Sum(o => RecipeCard.PerMinute(sim.Rooms, group, o.Recipe) * o.Priority / prioritySum);
            string making = string.Join(", ", orders.Select(o => o.Recipe.Name.ToLowerInvariant()));
            var head = new HBoxContainer();
            head.AddThemeConstantOverride("separation", 0);
            head.AddChild(new GlyphChip("÷", "warn"));
            string name = group.Count == 1 ? group[0].Name : $"{group.Count} × {station.Name}";
            string sizes = string.Join(", ", group.GroupBy(m => m.Name).Select(s => s.Count() > 1 ? $"{s.Count()} {s.Key.ToLowerInvariant()}" : s.Key.ToLowerInvariant()));
            head.AddChild(G.Text($" {name}", "Hi", bold: true, expand: true));
            head.AddChild(G.Text($"{working}/{group.Count} at work · ", "Faint"));
            head.AddChild(G.Text((orders.Count > 1 ? "≈" : "") + RecipeCard.Rate(perMinute), "Accent", bold: true));
            head.SetMeta(GlyphWindow.HoldsTip, true);
            head.WithBanner(() => $"{station.Name}\n{(group.Count == 1 ? "One machine" : $"{group.Count} machines ({sizes})")} making {making}, " +
                                  $"{working} being worked now; {RecipeCard.Rate(perMinute)} between them at this room's rate" +
                                  (orders.Count > 1 ? ", the batches split by priority" : "") + ". " +
                                  (mine ? "Click cards to add or drop what they make; a card's ‹ › set its priority (F over one machine steps it alone)." : ""));
            Into.AddChild(head);

            var cards = new HFlowContainer();
            cards.AddThemeConstantOverride("h_separation", (int)GlyphTheme.Cw);
            cards.AddThemeConstantOverride("v_separation", (int)(GlyphTheme.Ch * 0.4f));
            var cell = group[0].Cells[0];
            var now = group[0].Recipe;
            // Another colony's machines: only what they make, on cards that do nothing.
            foreach (var r in mine ? station.Recipes : orders.Select(o => o.Recipe).ToList())
            {
                var order = group[0].OrderOf(r);
                bool active = order != null;
                string rate = RecipeCard.Rate(RecipeCard.PerMinute(sim.Rooms, group, r));
                int held = r.Kind == Colony.Core.Items.ItemKind.Good && r.Output.Index < totals.Length ? totals[r.Output.Index] : 0;
                string? locked = r.Education > schooled ? $"needs {Catalog.EducationName(r.Education)}" : null;
                var item = r.Output.Id;
                void Pick()
                {
                    // Shift: make only this. Else add it, or drop it (never the last: the command says so).
                    if (Input.IsKeyPressed(Key.Shift)) _ui.Tool.Issue(new Colony.Core.Commands.SetMachineRecipe(cell, item, Alike: true));
                    else _ui.Tool.Issue(new Colony.Core.Commands.SetRecipeOrder(cell, item, !active, Alike: true));
                }
                var card = new RecipeCard(r, active, rate, held, locked, Pick, order?.Priority ?? 0,
                    mine && orders.Count > 1 ? p => _ui.Tool.Issue(new Colony.Core.Commands.SetRecipePriority(cell, item, p, Alike: true)) : null,
                    now: active && r == now && orders.Count > 1);
                if (!mine)
                {
                    card.Disabled = true;
                    card.MouseDefaultCursorShape = Control.CursorShape.Arrow;
                }
                card.WithTip(mine ? RecipeCard.Tip(r, rate, held, locked, active, orders.Count, order?.Priority ?? 0)
                    : $"{r.Output.Name}\n{r.Describe()}. {_ui.Sim.Factions[room.Faction].Name}'s machines make {rate}; only they can change it.");
                cards.AddChild(card);
            }
            Into.AddChild(G.Gap(0.25f));
            Into.AddChild(cards);
            Into.AddChild(G.Gap(0.35f));
            if (!mine || !showLimits) continue;
            // Stock limits, one an order of goods: its batches stop once the colony holds this many.
            foreach (var order in orders)
            {
                var recipe = order.Recipe;
                if (recipe.Kind != Colony.Core.Items.ItemKind.Good) continue;
                int limit = order.Limit > 0 ? order.Limit : sim.Rooms.LimitOf(room.Faction, recipe.Output), stock = Rooms.StockOf(sim, recipe.Output, room.Faction);
                var item = recipe.Output.Id;
                var row = new HBoxContainer();
                row.AddChild(G.Text($"Keep {recipe.Name.ToLowerInvariant()} in store", "Dim", expand: true));
                void Set(int value)
                {
                    foreach (var m in group) _ui.Tool.Issue(new Colony.Core.Commands.SetOrderLimit(m.Cells[0], item, value));
                }
                int Step(int dir)
                {
                    int at = Array.FindIndex(LimitSteps, v => v == limit);
                    if (at < 0) at = Array.FindIndex(LimitSteps, v => v > limit) - (dir > 0 ? 1 : 0);
                    return LimitSteps[Math.Clamp(at + dir, 0, LimitSteps.Length - 1)];
                }
                row.AddChild(G.Button(" ‹ ", () => Set(Step(-1)), "Lower the stock limit", "Ghost"));
                row.AddChild(G.Text(limit == 0 ? "no limit" : $"{stock}/{limit}", limit > 0 && stock >= limit ? "Good" : "Hi", cols: 10, align: HorizontalAlignment.Center));
                row.AddChild(G.Button(" › ", () => Set(Step(1)), "Raise the stock limit (no batch of it starts once the colony holds this many; the limit holds for every machine making it)", "Ghost"));
                Into.AddChild(row);
            }
        }
    }

    private void BlueprintRows(Room room)
    {
        if (!room.Blueprints.Any()) return;
        var sim = _ui.Sim;
        Section("Under construction");
        foreach (var p in room.Blueprints)
        {
            int have = Rooms.MaterialsOnSite(p, sim.Items);
            string state = p.BuilderId >= 0 ? "building" : have >= p.Cost.Count ? "needs a builder" : $"{have}/{p.Cost.Count} {p.Cost.Material.Name.ToLowerInvariant()}";
            KV(p.Name, state, "dim");
        }
    }

    /// <summary>
    /// What the room's machines take, a line each: how much stands in its crates of what it keeps there, how much the colony
    /// holds (haulers bring it), and where it comes from (a workshop of yours making it, your fields, or the wild: red with
    /// what to do when nothing does).
    /// </summary>
    private void SupplyRows(Room room)
    {
        var sim = _ui.Sim;
        if (room.Type.IsFolk) return;
        var needs = room.InputNeeds().GroupBy(n => n.Item).Select(g => (Item: g.Key, Wanted: g.Sum(n => n.Wanted))).ToList();
        if (needs.Count == 0) return;
        Section("Supplies");
        var held = new Dictionary<ItemType, int>();
        foreach (var crate in room.PartsWithRole(PartRole.Input))
            if (sim.Items.TryGet(crate.Cells[0], out var pile) && pile.Count > 0) held[pile.Type] = held.GetValueOrDefault(pile.Type) + pile.Count;
        foreach (var (item, wanted) in needs)
        {
            int have = held.GetValueOrDefault(item), stock = Rooms.StockOf(sim, item, room.Faction);
            var maker = sim.Rooms.All.FirstOrDefault(r => r != room && r.Faction == room.Faction && r.PartsWithRole(PartRole.Machine).Any(m => m.Orders.Any(o => o.Recipe.Output == item)));
            bool grown = maker == null && sim.Farms.Cells.Any(c => sim.Farms.OwnerOf(c) == room.Faction && sim.Farms.TryGet(c, out var k) && Colony.Core.Nature.PlantInfo.Harvest(k) == item);
            string from = maker != null ? $"made at the {maker.Name.ToLowerInvariant()}" : grown ? "grown on your fields" : item.Def.Source is { } s ? $"from {s}" : "nothing of yours makes it";
            bool dry = have == 0 && stock == 0;
            string tone = have >= wanted ? "good" : have > 0 || stock > 0 ? "hi" : maker != null || grown ? "warn" : "bad";
            var kv = new GlyphKV(ItemLook.Glyph(item), ItemLook.Color(item), item.Name, $"{have}/{wanted} · {stock} in store", tone);
            kv.SetMeta(GlyphWindow.HoldsTip, true);
            string tip = $"{item.Name}: {have} in the crates of the {wanted} it keeps there (two batches), {stock} in the colony's stores; {from}."
                + (dry && maker == null && !grown ? item.Def.Source is { } src2 ? $" Get some {src2}." : " Build a workshop that makes it (the production tree, F11, says which)." : "")
                + (dry && (maker != null || grown) ? " None made yet: it waits on that." : "")
                + (!dry && have < wanted ? " Haulers carry it from the stores to the crates." : "");
            kv.WithBanner(() => tip);
            Into.AddChild(kv);
        }
    }

    private void CrateRows(Room room)
    {
        var sim = _ui.Sim;
        if (room.Faction == _ui.Me && !room.Type.IsFolk)
        {
            // Who places them: the workshop (a crate for each input and product, the default) or the player.
            var who = new HBoxContainer();
            who.AddChild(G.Text(room.HandCrates ? "Placed by hand" : "Kept by the workshop", "Dim", expand: true));
            var cell = room.Cells.First();
            who.AddChild(G.Button(room.HandCrates ? " Let it keep them " : " Place by hand ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetCrates(cell, !room.HandCrates)),
                room.HandCrates
                    ? "Hand the crates back to the workshop: it keeps a crate for each input and product of its machines, beside them, and takes away empty ones nothing wants."
                    : "Place this workshop's crates yourself (Build, Workshops, crates): for a conveyor's end or a layout of your own. The crates it has stay.",
                "Ghost"));
            Into.AddChild(who);
        }
        int n = 0;
        foreach (var (role, label) in new[] { (PartRole.Input, "In"), (PartRole.Output, "Out") })
            foreach (var crate in room.PartsWithRole(role))
            {
                n++;
                if (sim.Items.TryGet(crate.Cells[0], out var pile) && pile.Count > 0)
                    Into.AddChild(new GlyphKV(ItemLook.Glyph(pile.Type), ItemLook.Color(pile.Type), $"{label}: {pile.Type.Name}", pile.Count.ToString()));
                else KV($"{label}: empty crate", "–", "faint");
            }
        if (n == 0) Note("•", room.HandCrates ? "No crates: place input crates for what its machines take." : "No crates yet: it places them beside its machines.", room.HandCrates ? "Bad" : "Dim");
    }
}

// ---- Help (F3) ----------------------------------------------------------------------------------------------

/// <summary>Keys, and a debug readout (frame rate, sim cost, water, power).</summary>
public partial class HelpWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private readonly List<(GlyphKV Row, string Name, Func<string> Value)> _live = new();

    public HelpWindow(GameUi ui) : base("help", "Help", "?", "dim", "F3")
    {
        _ui = ui;
        MinCols = 36;
        Default = new WindowState { X = 40, Y = 3, W = 60, H = 30 };
    }
    public HelpWindow() : this(null!) { }

    /// <summary>Every key, grouped the way the game is played: looking around, giving orders, building, the windows.</summary>
    private static readonly (string Section, (string Key, string What)[] Keys)[] Sections =
    [
        ("Camera", [
            ("WASD / Q E", "pan / turn the camera"), ("RMB drag", "pan"), ("Wheel, middle drag", "zoom, orbit"),
            ("Shift / Ctrl (tap)", "view a level up / down"), ("Z X, PgDn PgUp", "view a level down / up"), ("LMB drag, no tool", "move through the levels"),
            ("Home", "look at the colony")]),
        ("Looking", [
            ("Hover", "the card at the bottom right says what is there"), ("Click, no tool", "keep it in Inspect (V)"), ("Esc / RMB click", "clear the selection")]),
        ("Orders", [
            ("N  Y", "dig, stairway"), ("U  K  O", "up, down, up/down stair"), ("T  P", "chop trees, gather plants"),
            ("Shift+P", "stockpile"), ("Shift+F", "farm (again: the next crop)"), ("Shift+B", "stone block (dams)"),
            ("Shift+O", "demolish"), ("Shift+N", "dowsing rods (underground)"), ("Shift+X, Del", "cancel orders"), ("Tab / Shift+Tab", "cycle the orders")]),
        ("Using a tool", [
            ("Drag", "a box (or click one corner, then the other)"), ("Shift + drag", "remove instead"),
            ("Shift / Ctrl, Z X", "stretch the box over levels"), ("RMB click, Esc", "abort the box, then put the tool down"),
            ("Walls: click / drag", "one piece / a line along an edge, or a box round"), ("R, [ ]", "turn, size of the part being placed"),
            ("F / Shift+F", "next recipe (machine) or policy (home) under the cursor"),
            ("Conveyor, splitter", "click the start, then the end (the route follows the mouse); Shift+click a belt: take it down"),
            ("Ctrl+C", "copy the selected workshop or home and its building (nothing selected: drag a box over built things); click to place copies, R / Shift+R turn, RMB done")]),
        ("People", [
            ("G", "the draft window: champions and each hall's levy; Squad orders there, then click ground to march (G again: done)"), ("Shift+G", "stand everyone down")]),
        ("Windows", [
            ("C  I  B  L", "colonists, stocks, build, chronicle"), ("H  J  V  M", "housing, work, inspect, military"), ("F6", "trade"), ("F11", "production tree"),
            ("F2  F3  F10", "appearance, this help, pixel look"), ("Esc", "close the window, then the menu"), ("Ctrl+Tab", "next window")]),
        ("Game", [
            ("Space, 1 2 3", "pause, speed"), ("F5 / F9", "quicksave / load the newest save"), ("F4", "play the next colony (hot-seat)")]),
    ];

    protected override void Build()
    {
        _live.Clear();
        foreach (var (section, keys) in Sections)
        {
            Content.AddChild(new GlyphSection(section));
            foreach (var (k, what) in keys) Content.AddChild(new GlyphKV(null, default, what, k, "accent"));
            Content.AddChild(G.Gap(0.4f));
        }
        Content.AddChild(G.Gap());
        Content.AddChild(new GlyphSection("Debug"));
        var sim = _ui.Sim;
        Live("Frame rate", () => $"{Engine.GetFramesPerSecond()} fps");
        Live("Sim per frame", () => $"{_ui.Main.SimMs:0.0} ms");
        Live("Terrain sections to build", () => _ui.Main.PendingSections.ToString());
        Live("Water spans moving", () => $"{sim.Water.LastStepCells} in {sim.Water.AwakeChunks} blocks ({sim.Water.WetChunks} wet)");
        Live("Power", () => $"{sim.Waterworks.GeneratedOf(_ui.Me):0.#} made, {sim.Waterworks.DemandOf(_ui.Me):0.#} wanted ({sim.Waterworks.SupplyOf(_ui.Me):P0}) · {sim.Conveyors.All.Count(b => b.Faction == _ui.Me)} belts");
        Live("Designations, blueprints", () => $"{sim.Designations.Count}, {sim.Constructions.Count}");
        Live("Stockpile cells, farm plots", () => $"{sim.Stockpiles.Count}, {sim.Farms.Count}");
        Live("Settlers, left, weddings, births", () => $"{_ui.MyFaction.Society.SettlersArrived}, {_ui.MyFaction.Society.Departed}, {_ui.MyFaction.Society.Marriages}, {_ui.MyFaction.Society.Births}");
        Live("Goods met", () => string.Join(", ", Needs.Goods.Select((g, k) => $"{g.Need} {_ui.MyFaction.Society.Met[k]:P0}")));
    }

    private void Live(string name, Func<string> value)
    {
        var kv = new GlyphKV(null, default, name, value());
        Content.AddChild(kv);
        _live.Add((kv, name, value));
    }

    public override void Tick()
    {
        foreach (var (row, name, value) in _live) row.Set(name, value());
    }
}

// ---- Appearance (F2) --------------------------------------------------------------------------------------

/// <summary>Theme, frame, corners, font, size, spacing, UI scale and effects; saved per user.</summary>
public partial class AppearanceWindow : GlyphWindow
{
    private readonly GameUi _ui;

    public AppearanceWindow(GameUi ui) : base("appearance", "Appearance", "☼", "accent", "F2")
    {
        _ui = ui;
        MinCols = 36;
        Default = new WindowState { X = -2, Y = 2, W = 46, H = 32 };
    }
    public AppearanceWindow() : this(null!) { }

    protected override void Build()
    {
        var o = GlyphTheme.Options;
        Content.AddChild(new GlyphSection("Theme"));
        foreach (var t in GlyphTheme.Themes)
        {
            var theme = t;
            var row = new GlyphRow { Clickable = true, Selected = t.Id == o.Theme };
            row.AddChild(new Swatches(t));
            row.AddChild(G.Text(t.Label, t.Id == o.Theme ? "Hi" : "Text", bold: t.Id == o.Theme, cols: 9));
            row.AddChild(G.Text(t.Blurb, "Faint", expand: true));
            row.Pressed += () => GlyphTheme.Set(x => x.Theme = theme.Id);
            Content.AddChild(row);
        }
        Content.AddChild(G.Gap());
        Content.AddChild(new GlyphSection("Frame"));
        Content.AddChild(Line(null, new GlyphSegmented(["Hairline", "Double", "Glow", "None"], Array.IndexOf(GlyphTheme.Frames, o.Frame),
            i => GlyphTheme.Set(x => x.Frame = GlyphTheme.Frames[i]))));
        Content.AddChild(Line("Corners", new GlyphSegmented(GlyphTheme.Radii.Select(r => r.ToString()).ToArray(), Array.IndexOf(GlyphTheme.Radii, o.Radius),
            i => GlyphTheme.Set(x => x.Radius = GlyphTheme.Radii[i]))));
        Content.AddChild(G.Gap());
        Content.AddChild(new GlyphSection("Type"));
        var fonts = GlyphTheme.Fonts.Keys.ToArray();
        Content.AddChild(Line(null, new GlyphSegmented(fonts.Select(f => GlyphTheme.Fonts[f].Label).ToArray(), Array.IndexOf(fonts, o.Font),
            i => GlyphTheme.Set(x => x.Font = fonts[i]))));
        var size = new HBoxContainer();
        size.AddChild(G.Text("Size", "Dim", cols: 8));
        size.AddChild(G.Button("−", () => GlyphTheme.Set(x => x.Size = Math.Max(10, x.Size - 1))));
        size.AddChild(G.Text($"{o.Size}px", "Hi", bold: true, cols: 5, align: HorizontalAlignment.Center));
        size.AddChild(G.Button("+", () => GlyphTheme.Set(x => x.Size = Math.Min(28, x.Size + 1))));
        Content.AddChild(size);
        var densities = GlyphTheme.Densities.Keys.ToArray();
        Content.AddChild(Line("Spacing", new GlyphSegmented(densities.Select(d => char.ToUpper(d[0]) + d[1..]).ToArray(), Array.IndexOf(densities, o.Density),
            i => GlyphTheme.Set(x => x.Density = densities[i]))));
        float[] scales = [1f, 1.25f, 1.5f, 2f];
        Content.AddChild(Line("UI scale", new GlyphSegmented(["1×", "1.25×", "1.5×", "2×"], Math.Max(0, Array.IndexOf(scales, o.Scale)),
            i => GlyphTheme.Set(x => x.Scale = scales[i]))));
        Content.AddChild(G.Gap());
        Content.AddChild(new GlyphSection("Effects"));
        Content.AddChild(new GlyphSwitch("Frosted glass", o.Glass, on => GlyphTheme.Set(x => x.Glass = on)));
        Content.AddChild(new GlyphSwitch("Soft shadows", o.Shadow, on => GlyphTheme.Set(x => x.Shadow = on)));
        Content.AddChild(new GlyphSwitch("Icon chips", o.Chips, on => GlyphTheme.Set(x => x.Chips = on)));
        Content.AddChild(G.Gap());
        Content.AddChild(new GlyphSection("World"));
        Content.AddChild(new GlyphSwitch("Pixel-art renderer (F10 tunes it)", o.PixelArt, on =>
        {
            GlyphTheme.Set(x => x.PixelArt = on);
            GlyphTheme.Save();
            Callable.From(_ui.Main.ReloadView).CallDeferred(); // views are built for one renderer: rebuild them on this world
        }).WithTip("Pixel art, outlines, palettes, dithered trees and ASCII zoom (off: the classic smooth look)"));
        Content.AddChild(G.Gap());
        var buttons = new HBoxContainer();
        buttons.AddChild(G.Button(" Reset ", GlyphTheme.ResetAppearance, "Default font, size, frame and effects (keeps the theme)"));
        buttons.AddChild(G.Button(" Reset layout ", _ui.ResetLayout, "Every window back to its default place and size"));
        Content.AddChild(buttons);
    }

    private static HBoxContainer Line(string? label, Control control)
    {
        var row = new HBoxContainer();
        if (label != null) row.AddChild(G.Text(label, "Dim", cols: 8));
        row.AddChild(control);
        return row;
    }

    /// <summary>Six dots: bg, panel, text, accent, good, bad.</summary>
    private sealed partial class Swatches : GlyphControl
    {
        private readonly GlyphTheme.ThemeData _t;
        public Swatches(GlyphTheme.ThemeData t) { _t = t; MouseFilter = MouseFilterEnum.Ignore; }
        public Swatches() : this(null!) { }
        public override Vector2 _GetMinimumSize() => new(7 * Cw, Ch);

        public override void _Draw()
        {
            string[] keys = ["bg", "panel", "text", "accent", "good", "bad"];
            for (int i = 0; i < keys.Length; i++)
            {
                var c = _t.Tokens[keys[i]];
                DrawCircle(new Vector2((i + 0.5f) * Cw, Ch / 2), Math.Min(Cw, Ch) * 0.36f, c, true, -1, true);
                DrawCircle(new Vector2((i + 0.5f) * Cw, Ch / 2), Math.Min(Cw, Ch) * 0.36f, GlyphTheme.Tok("text", 0.25f), false, 1, true);
            }
        }
    }
}
