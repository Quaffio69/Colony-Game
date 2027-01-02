using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Orders;
using Colony.Core.World;
using Godot;
using ToolMode = ColonyGame.DesignationTool.ToolMode;

namespace ColonyGame.UI;

/// <summary>
/// Build (B): every tool that changes the world, in four tabs. Orders (dig, stairs, plants, cancel and demolish), Zones
/// (stockpiles, racks, the trade depot, farms, homes), Structures (walls by material, doors and windows, floors,
/// roofs, stone blocks, waterworks) and Workshops (mark out the room, then place its stations and fittings). The left
/// column picks a category, the right an item: icon, name, hotkey and cost (red when short); hovering one explains
/// it. The footer names the tool in hand with its controls as key hints (the same as the tool card) and offers size,
/// rotation and Done. Names and icons come from <see cref="Tools"/>. Closing the window drops build tools.
/// </summary>
public partial class BuildWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private DesignationTool Tool => _ui.Tool;
    private int _tab, _cat;
    private string _drawn = "";
    private GlyphChip _footChip = null!;
    private Label _footName = null!, _footInfo = null!;
    private KeyHints _footKeys = null!;
    private HBoxContainer _footActions = null!;

    private sealed record Item(string Glyph, Color Color, string Name, string? Key, (ItemType Material, int Count)? Cost, string About, Func<bool> On, Action Pick)
    {
        /// <summary>An option row (a tool's submenu): its value, stepped by ◄ ► (a click on the row steps on).</summary>
        public string? Value { get; init; }
        public Action<int>? Step { get; init; }
        /// <summary>A few words on what it does, shown dimmed beside its name (the full text is the footer and tooltip).</summary>
        public string? Brief { get; init; }
        /// <summary>Why it can't be picked yet (null: it can): the row is dimmed, says so, and a click tells why.</summary>
        public string? Locked { get; init; }
    }
    private sealed record Group(string Name, string Glyph, Color Color, Func<List<Item>> Items, string? About = null);
    /// <summary>The row under the mouse: the footer describes it.</summary>
    private Item? _hover;

    public static readonly string[] Tabs = ["Orders", "Zones", "Structures", "Workshops"];
    public const int WorkshopsTab = 3;
    /// <summary>The tabs (of <see cref="Tabs"/>) this window offers as its pages: Orders and Zones, or Structures and Workshops.</summary>
    private readonly int[] _pages;

    public BuildWindow(GameUi ui, string id, string title, string glyph, string tone, string hotkey, int[] pages) : base(id, title, glyph, tone, hotkey)
    {
        _ui = ui;
        _pages = pages;
        _tab = pages[0];
        MinCols = 60;
        MinRows = 14;
        Default = new WindowState { X = 2, Y = 18, W = 78, H = 21 };
        // Closing drops a build tool in hand, unless the other build window is still up offering it.
        Closed += _ => { if (!Manager.Windows.Any(w => w != this && w is BuildWindow && w.IsShown)) Tool.LeaveBuild(); };
    }
    public BuildWindow() : this(null!, "build", "Build", "#", "warn", "B", [2, 3]) { }

    public override int PageCount => _pages.Length;
    public override int Page
    {
        get => Math.Max(0, Array.IndexOf(_pages, _tab));
        set
        {
            int tab = _pages[Math.Clamp(value, 0, _pages.Length - 1)];
            if (tab == _tab) return;
            _tab = tab;
            _cat = 0;
            _drawn = "";
            if (Content.IsInsideTree()) Tick();
        }
    }
    /// <summary>The name of one of this window's pages.</summary>
    public string PageName(int page) => Tabs[_pages[page]];

    /// <summary>Opens on a workshop (--build-menu=ID).</summary>
    public void ShowWorkshop(string id)
    {
        if (id is "doors" or "drawbridge")
        {
            // A Structures group (its tools and their options): the door tool or the drawbridge in hand.
            _tab = 2;
            _cat = Math.Max(0, Categories().FindIndex(c => c.Name == (id == "doors" ? "Doors & windows" : "Drawbridge")));
            if (id == "doors") Tool.SelectWall(StructureKind.Door, Tool.WallMaterial);
            else Tool.SelectStructure(StructureKind.Drawbridge);
            Rebuild();
            return;
        }
        var ws = Catalog.Workshops.FirstOrDefault(w => w.Id == id) ?? Catalog.Cultures.FirstOrDefault(k => k.Id == id)?.Room;
        _tab = ws?.IsCulture == true ? 1 : WorkshopsTab; // monuments are zoned (Orders, Zones)
        var cats = Categories();
        _cat = Math.Max(0, cats.FindIndex(c => c.Name == ws?.Name));
        if (ws != null) Tool.SelectWorkshop(ws);
        Rebuild();
    }

    protected override void Build()
    {
        // Its pages are picked on the ribbon along the bottom (the bar's sub-menus).
        Footer.AddChild(G.Gap(0.25f));
        Footer.AddChild(new GlyphSection(""));
        var top = new HBoxContainer();
        _footChip = new GlyphChip("·", GlyphTheme.Tok("dim"));
        _footName = G.Text("", "Hi", bold: true);
        _footInfo = G.Text("", "Dim", expand: true);
        _footInfo.AutowrapMode = TextServer.AutowrapMode.WordSmart; // wraps whole: at least two lines, more when it needs them
        _footInfo.CustomMinimumSize = new Vector2(0, 2 * GlyphTheme.Ch);
        _footInfo.VerticalAlignment = VerticalAlignment.Top;
        top.AddChild(_footChip);
        top.AddChild(_footName);
        top.AddChild(G.Text("", cols: 1));
        top.AddChild(_footInfo);
        Footer.AddChild(top);
        var bottom = new HBoxContainer();
        _footKeys = new KeyHints { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _footActions = new HBoxContainer();
        bottom.AddChild(_footKeys);
        bottom.AddChild(_footActions);
        Footer.AddChild(bottom);
        _drawn = "";
    }

    private string StateKey() =>
        $"{_tab}/{_cat}/{Tool.Mode}/{Tool.Workshop.Id}/{Tool.Part.Index}/{Tool.Structure}/{Tool.EdgePiece}/{Tool.WallMaterial}/{Tool.FloorMaterial}/{Tool.RoofMaterial}/" +
        $"{Tool.HouseWall}/{Tool.HouseFloor}/{Tool.HouseRoof}/{Tool.HouseWindows}/{Tool.Storeys}/{Tool.HouseDormers}/" +
        $"{(Tool.PartFor(Tool.Mode) is { } p ? Tool.SizeFor(p) : 0)}/{Tool.Rotated}/{Tool.Selecting}/{Tool.Removing}/{TotalsHash()}/{Tool.StatueMaterial}/{Tool.StatueSize}/{Tool.StatueOrder}/{Tool.StatueGem}/{Tool.StatueGemSetting}/{Tool.GateWidth}/{Tool.GateHeight}/{Tool.GateMaterial}/{Tool.BridgeWidth}/{Tool.BridgeMaterial}/{_ui.Sim.Dowsings.Grade(_ui.Sim, _ui.Me)}";

    /// <summary>Changes when any stock total does (costs turn red or back).</summary>
    private long TotalsHash()
    {
        long h = 17;
        foreach (int t in _ui.Totals) h = h * 31 + t;
        return h;
    }

    public override void Tick()
    {
        string key = StateKey();
        if (key == _drawn) return;
        _drawn = key;
        DrawList();
        DrawFooter();
    }

    // ---- The list -------------------------------------------------------------------------------------

    private void DrawList()
    {
        var cats = Categories();
        _cat = Math.Clamp(_cat, 0, Math.Max(0, cats.Count - 1));
        var items = cats.Count > 0 ? cats[_cat].Items() : new List<Item>();
        _hover = null; // its row is about to go
        G.Clear(Content);
        int n = Math.Max(cats.Count, items.Count);
        for (int i = 0; i < n; i++)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 0);
            // The group column: glyph, name; past the last group a blank row of the same build keeps the items lined up.
            bool isCat = i < cats.Count;
            int ci = i;
            var catRow = new GlyphRow { Clickable = isCat, Selected = isCat && i == _cat, CustomMinimumSize = new Vector2(24 * GlyphTheme.Cw, GlyphTheme.Ch) };
            catRow.AddChild(isCat ? new GlyphChip(cats[i].Glyph, i == _cat ? cats[i].Color : cats[i].Color with { A = 0.7f }) : G.Text("", cols: 1));
            catRow.AddChild(G.Text("", cols: 1));
            catRow.AddChild(G.Text(isCat ? cats[i].Name : "", i == _cat ? "Hi" : "Dim", bold: i == _cat, cols: 21));
            if (isCat)
            {
                catRow.Pressed += () => { _cat = ci; _drawn = ""; Tick(); };
                if (cats[i].About is { } about) catRow.WithTip($"{cats[i].Name}\n{about}");
            }
            row.AddChild(catRow);
            row.AddChild(new VRule());
            row.AddChild(G.Text("", cols: 1));
            if (i < items.Count) row.AddChild(ItemRow(items[i]));
            Content.AddChild(row);
        }
    }

    private Control ItemRow(Item it)
    {
        if (it.Step is { } step) return OptionRow(it, step);
        bool on = it.On();
        var row = new GlyphRow { Clickable = true, Selected = on, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddChild(new GlyphChip(it.Glyph, it.Color));
        row.AddChild(G.Text("", cols: 1));
        row.AddChild(G.Text(it.Name, on ? "Accent" : it.Locked != null ? "Faint" : "Text", bold: on));
        var brief = G.Text(it.Locked != null ? "  locked" : it.Brief is { Length: > 0 } b ? "  " + b : "", it.Locked != null ? "Bad" : "Faint", expand: true);
        brief.ClipText = true; // a long one is cut at the row's end: the footer says it whole
        row.AddChild(brief);
        row.AddChild(G.Text(it.Key ?? "", on ? "Accent" : "Faint", bold: true, cols: 3, align: HorizontalAlignment.Center));
        if (it.Cost is { } cost)
        {
            bool enough = _ui.Count(cost.Material) >= cost.Count;
            row.AddChild(new GlyphChip(ItemLook.Glyph(cost.Material), ItemLook.Color(cost.Material)));
            row.AddChild(G.Text(cost.Count.ToString(), enough ? "Text" : "Bad", cols: 4, align: HorizontalAlignment.Right));
        }
        else row.AddChild(G.Text("", cols: 6));
        row.Pressed += () => { if (it.Locked is { } why) Tool.ShowResult(why); else it.Pick(); _drawn = ""; Tick(); };
        row.MouseEntered += () => { _hover = it; DrawFooter(); };
        row.MouseExited += () => { if (_hover == it) { _hover = null; DrawFooter(); } };
        string key = it.Key is { } k ? $"  ({(char.IsUpper(k[0]) ? "Shift+" + k : k.ToUpperInvariant())})" : "";
        string cost2 = it.Cost is { } c ? $"\nCosts {c.Count} {c.Material.Name.ToLowerInvariant()} · you have {_ui.Count(c.Material)}" : "";
        row.WithTip($"{it.Name}{key}\n{it.About}{cost2}{(it.Locked is { } lk ? "\nLocked: " + lk : "")}");
        return row;
    }

    /// <summary>A submenu row: indented name, then ◄ value ►. Its buttons rebuild the list after the click (deferred).</summary>
    private Control OptionRow(Item it, Action<int> step)
    {
        var row = new GlyphRow { Clickable = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        void Go(int by)
        {
            step(by);
            it.Pick();
            _drawn = "";
            Callable.From(Tick).CallDeferred();
        }
        row.AddChild(G.Text("", cols: 2));
        row.AddChild(new GlyphChip(it.Glyph, it.Color));
        row.AddChild(G.Text("", cols: 1));
        row.AddChild(G.Text(it.Name, "Dim", expand: true));
        row.AddChild(G.Button("◄", () => Go(-1), $"{it.Name}: back"));
        row.AddChild(G.Text(it.Value ?? "", "Hi", bold: true, cols: 16, align: HorizontalAlignment.Center));
        row.AddChild(G.Button("►", () => Go(1), $"{it.Name}: on"));
        row.Pressed += () => Go(1);
        row.MouseEntered += () => { _hover = it; DrawFooter(); };
        row.MouseExited += () => { if (_hover == it) { _hover = null; DrawFooter(); } };
        row.WithTip($"{it.Name}: {it.Value}\n{it.About}");
        return row;
    }

    /// <summary>The statue tool and its options: its stuff, its size, what it shows and which (docs/design/culture.md, Statues).</summary>
    private List<Item> StatueItems()
    {
        var sim = _ui.Sim;
        int me = _ui.Main.Player;
        var stuff = Colony.Core.Lore.Statues.Material(Tool.StatueMaterial);
        var cost = Constructions.StatueCost(Colony.Core.Lore.Statues.Code(Tool.StatueMaterial, Tool.StatueSize));
        void Pick() { if (!(Tool.Mode == ToolMode.Structure && Tool.Structure == StructureKind.Statue)) Tool.SelectStatue(); }
        Item Option(string glyph, Color color, string name, string value, string about, Action<int> step) =>
            new(glyph, color, name, null, null, about, () => false, Pick) { Value = value, Step = step };
        int n = Colony.Core.Lore.Statues.Materials.Count;
        var order = Tool.StatueOrder;
        var items = new List<Item>
        {
            new("Ω", Tools.Rgb(stuff.Colour), "Statue", null, (cost.Material, cost.Count),
                "Place it, then haulers bring its stuff and a builder carves it (training Artistry: a skilled hand makes a finer one). " +
                "What it shows is decided as the last stroke falls. R turns it",
                () => Tool.Mode == ToolMode.Structure && Tool.Structure == StructureKind.Statue, Tool.SelectStatue),
            Option("≈", Tools.Rgb(stuff.Colour), "Stuff", stuff.Word, $"What it is made of: stone, wood, terracotta, glass, metals (a statue wholly of gems is very dear: set a gem below instead) ({cost.Count} {cost.Material.Name.ToLowerInvariant()})",
                by => { Tool.StatueMaterial = (Tool.StatueMaterial + by + n) % n; Pick(); }),
            Option("▲", Tk("dim"), "Size", Tool.StatueSize == Colony.Core.Lore.StatueSize.Grand ? "grand" : "small",
                "Small: about a colonist's height. Grand: towering, and slower to carve",
                _ => { Tool.StatueSize = Tool.StatueSize == Colony.Core.Lore.StatueSize.Grand ? Colony.Core.Lore.StatueSize.Small : Colony.Core.Lore.StatueSize.Grand; Pick(); }),
            Option("☺", Tk("accent"), "Shows", StatueChoices.SubjectName(order.Random ? null : order.Subject),
                "Anything (the carver's pick from the colony's people, history, gods and beasts), or a subject you choose",
                by => { Tool.StatueOrder = StatueChoices.StepSubject(Tool.StatueOrder, by); Pick(); }),
        };
        if (!order.Random && order.Subject != Colony.Core.Lore.StatueSubject.Imagined)
            items.Add(Option("·", Tk("accent"), "Which", StatueChoices.WhichName(sim, me, order), "Which one it shows (or leave it to the carver)",
                by => { Tool.StatueOrder = StatueChoices.StepWhich(sim, me, Tool.StatueOrder, by); Pick(); }));
        // The garnish: a gem set as its eyes or in its base once the carving stands (a few cut gems, not a statue of them).
        var gems = Enumerable.Range(0, n).Where(Colony.Core.Lore.Statues.IsGem).ToList();
        int gi = gems.IndexOf(Tool.StatueGem); // -1: none
        var gem = Tool.StatueGem >= 0 ? Colony.Core.Lore.Statues.Material(Tool.StatueGem) : null;
        int gemCount = Colony.Core.Lore.Statues.GemCount(Tool.StatueSize);
        items.Add(Option("◊", gem != null ? Tools.Rgb(gem.Colour) : Tk("dim"), "Gem", gem?.Word ?? "none",
            $"Optional: {gemCount} cut gems set into it once it is carved, shown in the portrait in their colour" +
            (gem != null ? $" ({gemCount} {gem.Item.Name.ToLowerInvariant()})" : ""),
            by => { int i = ((gi + 1 + by) % (gems.Count + 1) + gems.Count + 1) % (gems.Count + 1); Tool.StatueGem = i == 0 ? -1 : gems[i - 1]; Pick(); }));
        if (gem != null)
            items.Add(Option("•", Tools.Rgb(gem.Colour), "Set in", Tool.StatueGemSetting == 0 ? "the eyes" : "the base", "Where the gems go: the eyes, or a band round the base",
                _ => { Tool.StatueGemSetting ^= 1; Pick(); }));
        return items;
    }

    /// <summary>The colour a door or drawbridge stuff shows in.</summary>
    private static Color DoorColor(int material) => Tools.Rgb(DoorMaterials.All[DoorMaterials.Clamp(material)].Color);

    /// <summary>What a door or drawbridge of a stuff holds out against, for its option row.</summary>
    private static string Strength(int material, int cells) =>
        $"{DoorMaterials.MaxHp(material, cells)} hit points" + (material == DoorMaterials.Banded ? $", {DoorMaterials.BandCost(cells).Count} iron ingots for its bands after the planks" : "");

    /// <summary>The door tool and its submenu (its width, height and stuff), then the window.</summary>
    private List<Item> DoorItems()
    {
        void Pick() { if (!(Tool.Mode == ToolMode.Edge && Tool.EdgePiece == StructureKind.Door)) Tool.SelectWall(StructureKind.Door, Tool.WallMaterial); }
        Item Option(string glyph, Color color, string name, string value, string about, Action<int> step) =>
            new(glyph, color, name, null, null, about, () => false, Pick) { Value = value, Step = step };
        int cells = Tool.GateWidth * Tool.GateHeight, m = Tool.GateMaterial;
        var cost = DoorMaterials.CellCost(m, cells);
        var window = Constructions.Cost(StructureKind.Window);
        int max = Colony.Core.Balance.GateMaxSide;
        return
        [
            new Item("◘", DoorColor(m), cells > 1 ? "Gate" : "Door", null, (cost.Material, cost.Count),
                $"Click an edge for a door of the size below (centred on it), or drag along one for a door that wide; it can be cut into a built wall. " +
                "It goes up row by row from the bottom. Select it to shut or open it: shut, nobody passes, and raiders shut out batter it down",
                () => Tool.Mode == ToolMode.Edge && Tool.EdgePiece == StructureKind.Door, Pick) { Brief = $"{Tool.GateWidth} x {Tool.GateHeight}, {DoorMaterials.Name(m).ToLowerInvariant()}" },
            Option("↔", Tk("dim"), "Wide", Tool.GateWidth.ToString(), $"Cells along the wall, 1 to {max} (a drag along the edge sets it too)", Tool.StepGateWidth),
            Option("↕", Tk("dim"), "Tall", Tool.GateHeight.ToString(), $"Levels high, 1 to {max}: a great gate for a hall or a cave mouth", Tool.StepGateHeight),
            Option("≈", DoorColor(m), "Made of", DoorMaterials.Name(m),
                $"Wood, banded wood (planks, then iron bands), stone or iron: each holds out longer against raiders. This one: {Strength(m, cells)}", Tool.StepGateMaterial),
            new Item("°", Tk("water2"), Constructions.Name(StructureKind.Window), null, (window.Material, window.Count),
                "Lets light in, nothing through. Click an edge, or drag along one for a row; it can be cut into a built wall",
                () => Tool.Mode == ToolMode.Edge && Tool.EdgePiece == StructureKind.Window, () => Tool.SelectWall(StructureKind.Window, Tool.WallMaterial)),
        ];
    }

    /// <summary>The drawbridge tool and its submenu: its width (lanes) and stuff.</summary>
    private List<Item> DrawbridgeItems()
    {
        void Pick() { if (!(Tool.Mode == ToolMode.Structure && Tool.Structure == StructureKind.Drawbridge)) Tool.SelectStructure(StructureKind.Drawbridge); }
        Item Option(string glyph, Color color, string name, string value, string about, Action<int> step) =>
            new(glyph, color, name, null, null, about, () => false, Pick) { Value = value, Step = step };
        int m = Tool.BridgeMaterial, span = Colony.Core.Balance.DrawbridgeMaxSpan;
        var cost = DoorMaterials.CellCost(m);
        return
        [
            new Item("╪", DoorColor(m), Constructions.Name(StructureKind.Drawbridge), null, null,
                $"Click the ground at a gap's edge (a moat, a chasm) facing across it: each lane reaches its far bank, up to {span} cells (raised, its leaf stands that tall). " +
                $"{cost.Count} {cost.Material.Name.ToLowerInvariant()} a cell of it. R turns it. Select it to raise or lower it",
                () => Tool.Mode == ToolMode.Structure && Tool.Structure == StructureKind.Drawbridge, Pick) { Brief = $"{Tool.BridgeWidth} wide, {DoorMaterials.Name(m).ToLowerInvariant()}" },
            Option("↔", Tk("dim"), "Wide", Tool.BridgeWidth.ToString(), $"Lanes side by side, 1 to {Colony.Core.Balance.DrawbridgeMaxWidth}, centred where you click", Tool.StepBridgeWidth),
            Option(Tool.BridgeRetracts ? "⇤" : "⊼", Tk("dim"), "Works by", Tool.BridgeRetracts ? "Sliding back" : "Drawing up",
                "Drawn up, its leaf stands on end at the hinge, and raiders who reach its foot batter it. Sliding back, it withdraws into its bank and leaves nothing to batter (it opens and closes the same way)",
                _ => Tool.BridgeRetracts = !Tool.BridgeRetracts),
            Option("≈", DoorColor(m), "Made of", DoorMaterials.Name(m),
                $"Wood, banded wood (planks, then iron bands), stone or iron: each holds out longer against raiders who reach its leaf. A cell: {cost.Count} {cost.Material.Name.ToLowerInvariant()}; " +
                $"{DoorMaterials.MaxHp(m, 1)} hit points for one cell, more the bigger it is", Tool.StepBridgeMaterial),
        ];
    }

    /// <summary>Consoles and net traps.</summary>
    private List<Item> MachineryItems()
    {
        var console = Machinery.ConsoleCost();
        var gears = Machinery.TrapCost(Machinery.TrapGears);
        return
        [
            new Item("☼", Tk("accent"), Constructions.Name(StructureKind.Console), null, (console.Material, console.Count),
                $"A bank of levers and cranks that works all machinery within {Colony.Core.Balance.ConsoleReach} cells (gates bigger than one cell, drawbridges, pumps, net traps), no linking: " +
                "select it to throw their switches from afar; someone on construction work comes and works it (trains Engineering)",
                () => Tool.Mode == ToolMode.Structure && Tool.Structure == StructureKind.Console, () => Tool.SelectStructure(StructureKind.Console)),
            new Item("#", Tk("wood"), Constructions.Name(StructureKind.Trap), null, (gears.Material, gears.Count),
                $"Built in three stages: gears, then a net of {Colony.Core.Balance.TrapRope} rope, then {Colony.Core.Balance.TrapBait} meat for bait. Set, it draws animals within {Colony.Core.Balance.TrapLure} cells " +
                "and holds the first it catches. A console within reach lets the animal out, kept where it stands: wall a pen round the trap for a zoo",
                () => Tool.Mode == ToolMode.Structure && Tool.Structure == StructureKind.Trap, () => Tool.SelectStructure(StructureKind.Trap)),
        ];
    }

    /// <summary>The Auto-Structure tool and its submenu: the building's material, floor, roof, windows and storeys.</summary>
    private List<Item> BuildingItems()
    {
        var tool = Mode(ToolMode.House, Tool.SelectHouse) with { Name = "Auto-Structure" };
        void Pick() { if (Tool.Mode != ToolMode.House) Tool.SelectHouse(); }
        Item Option(string glyph, Color color, string name, string value, string about, Action<int> step) =>
            new(glyph, color, name, null, null, about, () => false, Pick) { Value = value, Step = step };
        var wallCost = Constructions.Cost(StructureKind.EdgeWall, Tool.HouseWall);
        return
        [
            tool,
            Option("#", Tools.WallColor(Tool.HouseWall), "Material", Tools.WallName(Tool.HouseWall),
                $"What the walls are built of ({wallCost.Count} {wallCost.Material.Name.ToLowerInvariant()} a piece); the floor and roof change to go with it",
                Tool.StepHouseMaterial),
            Option("_", Tools.Rgb(FloorMaterials.All[Tool.HouseFloor].Color), "Floor", Tools.FloorName(Tool.HouseFloor),
                "Laid on the ground floor, and the boards of the storeys above", Tool.StepHouseFloor),
            Option("▲", Tools.Rgb(RoofMaterials.All[Tool.HouseRoof].Color), "Roof", Tools.RoofName(Tool.HouseRoof),
                "Over the top storey, wherever rock isn't already overhead", Tool.StepHouseRoof),
            Option("°", Tk("water2"), "Windows a wall", Tool.HouseWindows == 0 ? "none" : Tool.HouseWindows.ToString(),
                $"Windows spaced along each wall of each storey, 0 to {Houses.MaxWindows} (1 glass each; fewer on a wall too short for them)",
                by => Tool.SetHouseWindows((Tool.HouseWindows + by + Houses.MaxWindows + 1) % (Houses.MaxWindows + 1))),
            Option("≡", Tk("stair"), "Storeys", Tool.Storeys.ToString(),
                $"1 to {Houses.MaxStoreys}, stairs up through them in a corner ([ ] or Z/X while dragging)", Tool.StepStoreys),
            // The copy tool: a box over built things (or Ctrl+C on a selected workshop), then copies of it.
            new Item("╬", Tk("accent"), "Copy (Ctrl+C)", null, null, Tools.Of(Tool, ToolMode.Copy).About, () => Tool.Mode == ToolMode.Copy, Tool.SelectCopy),
            Mode(ToolMode.Storey, Tool.SelectStorey) with { Name = "Add Storey" },
            new("⌂", Tools.Rgb(RoofMaterials.All[Tool.HouseRoof].Color), "Dormers a side", null, null,
                $"Dormers along each side of an added storey's roof, 0 to {Houses.MaxDormers} (for looks; none on a side shorter than three)",
                () => false, () => { if (Tool.Mode != ToolMode.Storey) Tool.SelectStorey(); })
            {
                Value = Tool.HouseDormers == 0 ? "none" : Tool.HouseDormers.ToString(),
                Step = by => Tool.SetHouseDormers((Tool.HouseDormers + by + Houses.MaxDormers + 1) % (Houses.MaxDormers + 1)),
            },
            Mode(ToolMode.Dormer, Tool.SelectDormer) with { Name = "Dormers" },
        ];
    }

    private void DrawFooter()
    {
        var mode = Tool.Mode;
        G.Clear(_footActions);
        if (_hover is { } h)
        {
            // What the row under the mouse is (a building, a station, an order), and what it costs.
            _footChip.Set(h.Glyph, h.Color);
            _footName.Text = h.Name;
            G.Retone(_footName, "Hi", bold: true);
            _footInfo.Text = h.About + (h.Cost is { } c ? $" · costs {c.Count} {c.Material.Name.ToLowerInvariant()} (you have {_ui.Count(c.Material)})" : "");
            _footKeys.Set([("Click", "pick it"), (Hotkey.Length > 0 ? Hotkey : "Esc", "close")]);
            return;
        }
        if (mode == ToolMode.None && !Tool.Selecting)
        {
            // Nothing in hand: what the group picked on the left is.
            var cats = Categories();
            var g = cats.Count > 0 ? cats[Math.Clamp(_cat, 0, cats.Count - 1)] : null;
            _footChip.Set(g?.Glyph ?? "·", g?.Color ?? GlyphTheme.Tok("faint"));
            _footName.Text = g?.Name ?? "";
            G.Retone(_footName, "Hi", bold: true);
            _footInfo.Text = g?.About ?? "Pick one on the right to place it; hover one to read what it is";
            _footKeys.Set(Hotkey.Length > 0 ? [("Tab", "cycle orders"), (Hotkey, "close")] : [("Tab", "cycle orders"), ("Esc", "close")]);
            return;
        }
        var info = Tools.Current(Tool);
        _footChip.Set(info.Glyph, info.Color);
        _footName.Text = Tool.Removing ? "Remove: " + info.Name : info.Name;
        G.Retone(_footName, Tool.Removing ? "Bad" : "Hi", bold: true);
        _footInfo.Text = info.About;
        _footKeys.Set(Tool.IsArea && Tool.Selecting ? [("Click", "confirm"), ("RMB", "abort")] : info.How);
        if (Tool.PartFor(mode) is { } part && PartInfo.Sizes(part) > 1)
        {
            _footActions.AddChild(G.Text("Size ", "Dim"));
            _footActions.AddChild(G.Button("−", () => Tool.ChangeSize(-1), "Smaller ([)"));
            _footActions.AddChild(G.Text($"{Tool.SizeFor(part)}/{PartInfo.Sizes(part)}", "Hi", bold: true, cols: 4, align: HorizontalAlignment.Center));
            _footActions.AddChild(G.Button("+", () => Tool.ChangeSize(1), "Bigger (])"));
            _footActions.AddChild(G.Text("", cols: 1));
        }
        if (mode == ToolMode.House)
        {
            _footActions.AddChild(G.Text("Windows ", "Dim"));
            _footActions.AddChild(G.Button("−", () => Tool.SetHouseWindows(Tool.HouseWindows - 1), "Fewer windows a wall"));
            _footActions.AddChild(G.Text(Tool.HouseWindows.ToString(), "Hi", bold: true, cols: 3, align: HorizontalAlignment.Center));
            _footActions.AddChild(G.Button("+", () => Tool.SetHouseWindows(Tool.HouseWindows + 1), "More windows a wall"));
            _footActions.AddChild(G.Text("  Storeys ", "Dim"));
            _footActions.AddChild(G.Button("−", () => Tool.StepStoreys(-1), "Fewer storeys ([)"));
            _footActions.AddChild(G.Text(Tool.Storeys.ToString(), "Hi", bold: true, cols: 3, align: HorizontalAlignment.Center));
            _footActions.AddChild(G.Button("+", () => Tool.StepStoreys(1), "More storeys (])"));
            _footActions.AddChild(G.Text("", cols: 1));
        }
        if (mode == ToolMode.Storey)
        {
            _footActions.AddChild(G.Text("Windows ", "Dim"));
            _footActions.AddChild(G.Button("−", () => Tool.SetHouseWindows(Tool.HouseWindows - 1), "Fewer windows a wall"));
            _footActions.AddChild(G.Text(Tool.HouseWindows.ToString(), "Hi", bold: true, cols: 3, align: HorizontalAlignment.Center));
            _footActions.AddChild(G.Button("+", () => Tool.SetHouseWindows(Tool.HouseWindows + 1), "More windows a wall"));
            _footActions.AddChild(G.Text("  Dormers ", "Dim"));
            _footActions.AddChild(G.Button("−", () => Tool.SetHouseDormers(Tool.HouseDormers - 1), "Fewer dormers a side"));
            _footActions.AddChild(G.Text(Tool.HouseDormers.ToString(), "Hi", bold: true, cols: 3, align: HorizontalAlignment.Center));
            _footActions.AddChild(G.Button("+", () => Tool.SetHouseDormers(Tool.HouseDormers + 1), "More dormers a side"));
            _footActions.AddChild(G.Text("", cols: 1));
        }
        if (Tool.PartFor(mode) is not null || mode is ToolMode.Structure or ToolMode.Rack)
            _footActions.AddChild(G.Button(" Turn ", Tool.Rotate, "Turn it (R)"));
        _footActions.AddChild(G.Text("", cols: 1));
        _footActions.AddChild(G.Button(" Done ", () => Tool.CancelPlacement(), "Put the tool down (right click or Esc)"));
    }

    // ---- What each tab offers ---------------------------------------------------------------------------

    private static Color Tk(string token) => GlyphTheme.Tok(token);

    /// <summary>An order or zone tool, as <see cref="Tools"/> describes it.</summary>
    private Item Mode(ToolMode mode, Action? pick = null)
    {
        var info = Tools.Of(Tool, mode);
        return new Item(info.Glyph, info.Color, info.Name, Tools.KeyOf(mode), null, info.About, () => Tool.Mode == mode, pick ?? (() => Tool.SelectOrder(mode)))
            { Brief = ModeBrief(mode), Locked = mode == ToolMode.Dowse ? _ui.Sim.Dowsings.Locked(_ui.Sim, _ui.Me) : null };
    }

    /// <summary>A few words on what an order or zone does, for its row.</summary>
    private static string? ModeBrief(ToolMode mode) => mode switch
    {
        ToolMode.Dig => "clear out rock and soil",
        ToolMode.Stairs => "stairs through a box of levels",
        ToolMode.UpStair => "stairs going up",
        ToolMode.DownStair => "stairs going down",
        ToolMode.UpDownStair => "stairs both ways",
        ToolMode.Chop => "fell trees for logs",
        ToolMode.Gather => "pick wild berries, fiber, herbs",
        ToolMode.Cancel => "call off orders and plans",
        ToolMode.Demolish => "pull down what was built",
        ToolMode.Move => "statues and stations, whole",
        ToolMode.Stockpile => "haulers store goods here",
        ToolMode.Rack => "shelves that stack goods high",
        ToolMode.TradeDepot => "traders deliver here",
        ToolMode.FarmGrain => "grain for bread",
        ToolMode.FarmHerbs => "herbs for remedies",
        ToolMode.FarmFlax => "fiber for cloth and rope",
        ToolMode.FarmBerries => "food, wine and pigment",
        ToolMode.FarmGlowcaps => "food grown underground",
        ToolMode.FarmKelp => "food grown underwater",
        ToolMode.FarmStonewheat => "grain grown underground",
        ToolMode.FarmThreadcap => "fiber grown underground",
        ToolMode.FarmEelgrass => "grain grown underwater",
        ToolMode.FarmSeaFlax => "fiber grown underwater",
        ToolMode.FarmOysters => "pearls, underwater",
        ToolMode.FarmShoal => "fish that breed back",
        ToolMode.FarmGrove => "grows logs, replants itself",
        ToolMode.Block => "for dams and canals",
        ToolMode.Dowse => "feel for ore and caves round a spot",
        ToolMode.Engrave => "cut designs into stone",
        ToolMode.Conveyor => "carries goods along",
        ToolMode.Splitter => "splits a belt in two",
        _ => null,
    };

    /// <summary>A few words on what a workshop or civic room is for, by id (names change with the race skin).</summary>
    private static string RoomBrief(RoomType w) => w.Id switch
    {
        "carpentry" => "planks, furniture, wooden goods",
        "kiln" => "charcoal, brick and pottery",
        "masonry" => "cut stone, blocks and carvings",
        "glassworks" => "glass, lenses and cut gems",
        "textiles" => "spinning, weaving, clothes",
        "kitchen" => "food and drink",
        "smelter" => "ore into metal and alloys",
        "forge" => "tools, arms and armour",
        "artificer" => "mechanisms and great machines",
        "alchemy" => "remedies, then the arcane",
        "scriptorium" => "paper, ink, books and art",
        "academy" => "trains educated colonists",
        "home" => "where colonists live",
        "hall" => "where the folk live",
        "market" => "feeds the halls around it",
        "prison" => "holds captives",
        "hospital" => "beds and doctors heal the hurt",
        _ => w.Culture is { } k ? $"makes {k.Good.Name.ToLowerInvariant()} for its perks" : "",
    };

    private List<Group> Categories() => _tab switch
    {
        0 =>
        [
            new("Digging", "▼", Tk("stair"), () => [Mode(ToolMode.Dig), Mode(ToolMode.Stairs), Mode(ToolMode.UpStair), Mode(ToolMode.DownStair), Mode(ToolMode.UpDownStair), Mode(ToolMode.Dowse), Mode(ToolMode.Engrave)], "Dig out rock and soil (what is dug is hauled away), cut stairs between levels, send a miner with the rods to feel for ore and caves, and engrave smooth stone with designs that raise a room's grandeur"),
            new("Plants", "♣", Tk("pine"), () => [Mode(ToolMode.Chop), Mode(ToolMode.Gather)], "Fell trees for logs and gather wild plants"),
            new("Remove", "×", Tk("bad"), () => [Mode(ToolMode.Cancel), Mode(ToolMode.Demolish)], "Call off orders, or pull down what was built (half its cost comes back)"),
            new("Move", "↔", Tk("furn"), () => [Mode(ToolMode.Move, () => Tool.SelectMove())], "Move a statue or a workshop station: a hauler takes it down, carries it whole and sets it up where you say (half the work of building it, none of its stuff)"),
        ],
        1 =>
        [
            new("Storage", "≡", Tk("item"), () =>
            [
                Mode(ToolMode.Stockpile),
                Mode(ToolMode.Rack, Tool.SelectRack) with { Cost = (ItemType.Plank, Constructions.Cost(StructureKind.Rack, Stockpiles.MaxRackLevels).Count) },
                Mode(ToolMode.TradeDepot, Tool.SelectTradeDepot),
            ], "Stockpiles where haulers keep goods, racks that stack them higher, and trade depots for dealing with other colonies"),
            new("Farms", "τ", Tk("farm"), () => [Mode(ToolMode.FarmGrain), Mode(ToolMode.FarmHerbs) with { Key = null }, Mode(ToolMode.FarmFlax) with { Key = null }, Mode(ToolMode.FarmBerries) with { Key = null }, Mode(ToolMode.FarmGlowcaps) with { Key = null }, Mode(ToolMode.FarmStonewheat) with { Key = null }, Mode(ToolMode.FarmThreadcap) with { Key = null }, Mode(ToolMode.FarmKelp) with { Key = null }, Mode(ToolMode.FarmEelgrass) with { Key = null }, Mode(ToolMode.FarmSeaFlax) with { Key = null }, Mode(ToolMode.FarmOysters) with { Key = null }, Mode(ToolMode.FarmShoal) with { Key = null }, Mode(ToolMode.FarmGrove) with { Key = null }], "Fields: colonists sow, tend and harvest them; glowcaps, stonewheat and threadcaps grow under a roof, kelp, eelgrass, sea flax, oysters and fish under water, the rest in the open; a tree farm grows logs and fells its own trees"),
            new("Homes", "⌂", Tk("furn"), () =>
            [
                new Item("⌂", Tk("furn"), "Home", null, null,
                    $"{Catalog.Home.About} Mark out any shape, at least {Colony.Core.Agents.Housing.MinCells} cells; Housing (H) sets who lives where",
                    () => Tool.Mode == ToolMode.Room && Tool.Workshop.IsHome, () => Tool.SelectWorkshop(Catalog.Home)) { Brief = RoomBrief(Catalog.Home) },
                new Item("Ω", RoomView.RoomColor(Catalog.Hall) with { A = 1 }, "Hall", null, null,
                    $"{Catalog.Hall.About} {Colony.Core.Balance.FolkPerCell} folk a cell; put input crates in it as market stalls (haulers and belts fill them)",
                    () => Tool.Mode == ToolMode.Room && Tool.Workshop.IsHall, () => Tool.SelectWorkshop(Catalog.Hall)) { Brief = RoomBrief(Catalog.Hall) },
                new Item("∩", RoomView.RoomColor(Catalog.Market) with { A = 1 }, "Market", null, null,
                    $"{Catalog.Market.About} Halls within {Colony.Core.Balance.FolkMarketReach} tiles; put input crates in it as its stalls",
                    () => Tool.Mode == ToolMode.Room && Tool.Workshop.IsMarket, () => Tool.SelectWorkshop(Catalog.Market)) { Brief = RoomBrief(Catalog.Market) },
                new Item("‡", RoomView.RoomColor(Catalog.Prison) with { A = 1 }, Catalog.Prison.Name, null, null,
                    $"{Catalog.Prison.About} Mark out any shape on floor",
                    () => Tool.Mode == ToolMode.Room && Tool.Workshop.IsPrison, () => Tool.SelectWorkshop(Catalog.Prison)) { Brief = RoomBrief(Catalog.Prison) },
                new Item("+", RoomView.RoomColor(Catalog.Hospital) with { A = 1 }, Catalog.Hospital.Name, null, null,
                    $"{Catalog.Hospital.About} Mark out any shape on floor; its crates and beds come by themselves (beds and medicine from your stores); assign its doctors in Inspect",
                    () => Tool.Mode == ToolMode.Room && Tool.Workshop.IsHospital, () => Tool.SelectWorkshop(Catalog.Hospital)) { Brief = RoomBrief(Catalog.Hospital) },
                new Item("♛", RoomView.RoomColor(Catalog.Court) with { A = 1 }, Catalog.Court.Name, null, null,
                    $"{Catalog.Court.About} Mark out any shape on floor; its crates fetch a throne, a table and finery by themselves; give it to a seat or a noble title in Inspect or the Council window",
                    () => Tool.Mode == ToolMode.Room && Tool.Workshop.IsCourt, () => Tool.SelectWorkshop(Catalog.Court)) { Brief = RoomBrief(Catalog.Court) },
            ], "Homes for colonists, halls where the many folk live (they build their own little houses there), markets that supply the halls, a prison for captives, a hospital for the hurt and a court for a councillor or noble"),
            // Each cultural site (a monument once zoned): mark it out, then its stations, input crates and fittings, like a workshop.
            .. Catalog.Cultures.Select(k => new Group(k.Room.Name, k.Glyph, RoomView.RoomColor(k.Room) with { A = 1f }, () => WorkshopItems(k.Room), k.Room.About)),
        ],
        2 =>
        [
            new("Buildings", "Π", Tk("wood"), BuildingItems,
                "Auto-Structure: drag a box and a whole building is planned in it (walls, door, windows, floors, stairs, roof); pick its material and windows below"),
            new("Walls", "#", Tk("wall"), () => Enumerable.Range(0, WallMaterials.Count).Select(m =>
            {
                var cost = Constructions.Cost(StructureKind.EdgeWall, m);
                return new Item("#", Tools.WallColor(m), Tools.WallName(m), null, (cost.Material, cost.Count),
                    $"Stands on the edge between cells. Click for one, drag along an edge for a line, drag away from it to wall round a box · " +
                    $"{Catalog.FixtureTiers[Math.Clamp(WallMaterials.All[m].Quality + 1, 0, Catalog.FixtureTiers.Length - 1)].ToLowerInvariant()} for homes",
                    () => Tool.Mode == ToolMode.Edge && Tool.EdgePiece == StructureKind.EdgeWall && Tool.WallMaterial == m,
                    () => Tool.SelectWall(StructureKind.EdgeWall, m));
            }).ToList()),
            new("Doors & windows", "◘", Tk("wood"), DoorItems,
                "Doors and gates of wood, banded wood, stone or iron, up to 20 cells wide and tall: shut, nobody passes, and raiders shut out have to batter them down. Windows let light in"),
            new("Floors", "_", Tk("dim"), () => Enumerable.Range(1, FloorMaterials.Count - 1).Select(m =>
            {
                var cost = Constructions.Cost(StructureKind.Floor, m);
                return new Item("_", Tools.Rgb(FloorMaterials.All[m].Color), Tools.FloorName(m), null, (cost.Material, cost.Count),
                    $"Floor over a box of ground, one {cost.Material.Name.ToLowerInvariant().TrimEnd('s')} a cell · {Catalog.FixtureTiers[FloorMaterials.All[m].Tier].ToLowerInvariant()} for homes",
                    () => Tool.Mode == ToolMode.Floor && Tool.FloorMaterial == m, () => Tool.SelectFloor(m));
            }).ToList()),
            new("Roofs", "▲", Tk("warn"), () => Enumerable.Range(1, RoofMaterials.Count - 1).Select(m =>
            {
                var cost = Constructions.Cost(StructureKind.Roof, m);
                return new Item("▲", Tools.Rgb(RoofMaterials.All[m].Color), Tools.RoofName(m), null, (cost.Material, cost.Count),
                    $"Roof over a box of floor, per cell · {Catalog.FixtureTiers[RoofMaterials.All[m].Tier].ToLowerInvariant()} for homes; glowcaps grow under any roof",
                    () => Tool.Mode == ToolMode.Roof && Tool.RoofMaterial == m, () => Tool.SelectRoof(m));
            }).ToList()),
            new("Stone blocks", "■", Tk("wall"), () => [Mode(ToolMode.Block) with { Cost = (ItemType.Stone, 1) }]),
            new("Conveyors", "»", Tk("accent"), () =>
            [
                Mode(ToolMode.Conveyor, () => Tool.SelectConveyor(false)) with { Cost = (ItemType.Plank, 1) },
                Mode(ToolMode.Splitter, () => Tool.SelectConveyor(true)) with { Cost = (Catalog.Item("wooden_gears"), 1) },
            ]),
            new("Waterworks", "≈", Tk("water"), () => new[] { StructureKind.WaterWheel, StructureKind.Pump, StructureKind.Pipe, StructureKind.Boiler, StructureKind.MagmaBoiler }.Select(k =>
            {
                var cost = Constructions.Cost(k);
                var (glyph, about) = k switch
                {
                    StructureKind.WaterWheel => ("☼", "Makes power from water flowing through its cell; hang it on a wall in a waterfall. R turns it"),
                    StructureKind.Pump => ("↑", "Lifts water straight up from the water ahead and a level down, pouring it out behind its top. Press on the bank, hold and raise the view (Z/X) a level for each level to lift, let go. A body a level, each drawing power from wheels and boilers. R turns it; lay pipe beside it to send the water further"),
                    StructureKind.Pipe => ("═", "Carries a pump's water to the far end of the pipe. Drag to lay a run; build up a shaft from a pipe below"),
                    StructureKind.Boiler => ("♨", $"Burns charcoal haulers bring it for {Colony.Core.Balance.BoilerPower} power, firing only when the colony needs more. R turns it"),
                    _ => ("♨", $"Steady {Colony.Core.Balance.MagmaBoilerPower} power, no fuel; only deep, within {Colony.Core.Balance.MagmaReach} levels of the magma under the world"),
                };
                return new Item(glyph, k == StructureKind.MagmaBoiler ? new Color(1f, 0.45f, 0.2f) : k == StructureKind.Boiler ? new Color(0.9f, 0.6f, 0.35f) : Tk("water"),
                    Constructions.Name(k), null, (cost.Material, cost.Count), about,
                    () => Tool.Mode == ToolMode.Structure && Tool.Structure == k, () => Tool.SelectStructure(k));
            }).ToList(), "Wheels and boilers make power, pumps spend it lifting water, pipes carry it"),
            new("Drawbridge", "╪", Tk("wood"), DrawbridgeItems, "A span over a gap that can be drawn up, leaving the gap open to keep raiders and beasts out"),
            new("Machinery", "☼", Tk("accent"), MachineryItems, "A console of gears works doors, drawbridges, pumps and net traps from afar; net traps catch animals for a zoo"),
            new("Statues", "Ω", Tk("accent"), StatueItems, "Statues of the colony's people, its history, its gods and beasts, in any stuff from stone to diamond"),
        ],
        _ => Catalog.Workshops.Select(w => new Group(w.Name, WorkshopGlyph(w), RoomView.RoomColor(w) with { A = 1f }, () => WorkshopItems(w), w.About)).ToList(),
    };

    /// <summary>A glyph per workshop for the group list (by id: names change with the race skin).</summary>
    private static string WorkshopGlyph(RoomType w) => w.Id switch
    {
        "carpentry" => "≡", "kiln" => "Θ", "masonry" => "▓", "glassworks" => "•", "textiles" => "§", "kitchen" => "♥",
        "smelter" => "Φ", "forge" => "╤", "artificer" => "☼", "alchemy" => "!", "scriptorium" => "¶", "academy" => "Σ", _ => "□",
    };

    private List<Item> WorkshopItems(RoomType w)
    {
        string markOut = w.Culture is { } kind
            ? $"{w.About} Drag a box over floor: it is a {Catalog.Race(Math.Max(0, Catalog.Skin)).Monument.ToLowerInvariant()} of rank I at once. Its sphere ({Culture.Reach(1)} tiles, {Culture.Reach(Culture.MaxRank)} at rank V) " +
              $"reaches nothing until one of its stations below is built; they make {kind.Good.Name.ToLowerInvariant()} for its store, which buys " +
              $"{string.Join(", ", kind.Perks.Select(p => GiftInfo.Name(p.Gift).ToLowerInvariant()))}"
            : $"{w.About} Drag a box over floor for the workshop, then place its stations below (it keeps its own crates). Makes {string.Join(", ", w.Recipes.Select(r => r.Name.ToLowerInvariant()))}";
        var list = new List<Item>
        {
            new(w.Culture?.Glyph ?? "□", RoomView.RoomColor(w) with { A = 1f }, $"Mark out the {w.Name}", null, null, markOut,
                () => Tool.Mode == ToolMode.Room && Tool.Workshop == w, () => Tool.SelectWorkshop(w)) { Brief = RoomBrief(w) },
        };
        foreach (var part in w.Stations.Concat(Catalog.GenericParts).Where(p => RoomInfo.Allows(w, p)))
        {
            var pt = part;
            int size = Tool.SizeFor(part);
            var (material, count) = PartInfo.Cost(part, size);
            var role = PartInfo.Role(part);
            string brief = part.Recipes.Count > 0 ? "makes " + string.Join(", ", part.Recipes.Select(r => r.Name.ToLowerInvariant()).Distinct())
                : role switch
                {
                    PartRole.Auxiliary => "speeds up machines nearby",
                    PartRole.Input => "holds an input",
                    _ => "holds products",
                };
            string about = part.Recipes.Count > 0
                ? $"Made of {material.Name.ToLowerInvariant()}. " + string.Join("; ", part.Recipes.Select(r => $"{r.Describe()} ({Catalog.EducationName(r.Education)})")) + (part.Indoors ? $". Wants a roof: skilled work, {Colony.Core.Balance.OpenSkyRate:P0} speed under the open sky" : "")
                : (count == 0 ? "Free, standing at once. " : $"Made of {material.Name.ToLowerInvariant()}. ") + role switch
                {
                    PartRole.Auxiliary => $"Speeds up machines nearby (+{PartInfo.Bonus(part, size):P0})",
                    PartRole.Input => "Holds one of the workshop's inputs. A workshop keeps its own crates (one for each input and product, beside its machines): place them yourself only once its crates are set by hand (Inspect, Crates)",
                    _ => "Holds the workshop's products. A workshop keeps its own crates: place them yourself only once its crates are set by hand (Inspect, Crates)",
                };
            list.Add(new Item(Tools.PartGlyph(part), role == PartRole.Machine ? Tk("warn") : Tk("dim"),
                PartInfo.Sizes(part) > 1 ? $"{PartInfo.Name(part, size)} ({size}/{PartInfo.Sizes(part)})" : part.Name, null, count > 0 ? (material, count) : null, about,
                () => Tool.Mode == ToolMode.Part && Tool.Part == pt, () => Tool.SelectPart(pt)) { Brief = brief });
        }
        return list;
    }
}
