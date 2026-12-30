using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// --ui-selftest: drives the Glyph UI with real input events (hotkeys, Esc, the bar and its slot, ribbons, pop-out, drag, resize,
/// the main menu) and prints PASS/FAIL per check, then quits. A smoke test for the window manager's behaviour.
/// </summary>
public partial class UiSelfTest : Node
{
    private readonly GameUi _ui;
    private int _failed;

    public UiSelfTest(GameUi ui) => _ui = ui;
    public UiSelfTest() : this(null!) { }

    public override async void _Ready()
    {
        try
        {
            await Run();
        }
        catch (Exception e)
        {
            GD.PrintErr($"[ui-selftest] crashed: {e}");
            _failed++;
        }
        GD.Print(_failed == 0 ? "[ui-selftest] ALL PASSED" : $"[ui-selftest] {_failed} FAILED");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    private async Task Frames(int n = 2)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>Waits for the sim to run <paramref name="n"/> ticks (it ticks every few frames, so frames alone race it).</summary>
    private async Task Ticks(int n = 2)
    {
        long until = _ui.Sim.Tick + n;
        for (int i = 0; i < 600 && _ui.Sim.Tick < until; i++) await Frames(1);
    }

    private void Check(string what, bool ok)
    {
        GD.Print($"[ui-selftest] {(ok ? "PASS" : "FAIL")} {what}");
        if (!ok) _failed++;
    }

    private static void Key(Key k, bool ctrl = false)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = true, CtrlPressed = ctrl });
        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = false, CtrlPressed = ctrl });
    }

    private static void Mouse(Vector2 at, bool pressed, MouseButton button = MouseButton.Left, bool doubleClick = false)
    {
        Input.ParseInputEvent(new InputEventMouseButton
        {
            Position = at, GlobalPosition = at, ButtonIndex = button, Pressed = pressed, DoubleClick = doubleClick,
            ButtonMask = pressed ? (MouseButtonMask)(1 << ((int)button - 1)) : 0,
        });
    }

    private static void Move(Vector2 from, Vector2 to, bool held)
    {
        Input.ParseInputEvent(new InputEventMouseMotion
        {
            Position = to, GlobalPosition = to, Relative = to - from,
            ButtonMask = held ? MouseButtonMask.Left : 0,
        });
    }

    private async Task Click(Vector2 at)
    {
        Move(at - Vector2.One, at, false);
        await Frames(1);
        Mouse(at, true);
        await Frames(1);
        Mouse(at, false);
        await Frames(2);
    }

    private async Task Run()
    {
        await Frames(10);
        // The world takes no orders until its water has settled (a few seconds on a fresh world): wait for it, or the
        // world-input checks below fail for no reason of their own.
        for (int i = 0; i < 3000 && !_ui.Sim.WaterReady; i++) await Frames(1);
        Check("the world is ready for orders (water settled)", _ui.Sim.WaterReady);
        var m = GlyphManager.Instance!;
        var colonists = _ui.Window("colonists")!;
        var build = _ui.Window("build")!;
        float cw = GlyphTheme.Cw, ch = GlyphTheme.Ch;
        // Start from the default layout (every bar window in its slot) and no windows, whatever the saved layout restored
        // (the Esc-order checks count the open ones).
        m.ResetLayout();
        foreach (var w in m.Windows) if (w.IsShown) w.Close();
        await Frames();

        // Hotkeys: a bar window opens in the slot above the bar, one at a time; its key again (while active) closes it.
        var stocks = _ui.Window("stocks")!;
        Key(Godot.Key.C);
        await Frames();
        Check("C opens Colonists in the slot above the bar", colonists.IsShown && colonists.Visible && m.Docked == colonists);
        Check("its bottom rests on the bar", Math.Abs(colonists.GetGlobalRect().End.Y - m.Bar.GetGlobalRect().Position.Y) < 2);
        Key(Godot.Key.B);
        await Frames();
        Check("B puts Build in the slot instead (Colonists closes)", build.IsShown && m.Docked == build && !colonists.IsShown);
        Key(Godot.Key.B);
        await Frames();
        Check("B on the active window closes it", !build.IsShown && m.Docked == null);

        // The bar: a button opens its category's last view; again closes it. Resting on it brings up its tooltip.
        var statsButton = FindHub(m, "Stats");
        Check("the bar has a Stats button", statsButton != null);
        if (statsButton != null)
        {
            var over = statsButton.GlobalPosition + statsButton.Size / 2;
            await Click(over);
            Check($"clicking Stats opens one of its views ({m.Docked?.Id})", m.Docked?.Category?.Name == "Stats");
            await Click(over);
            Check("clicking it again closes it", m.Docked == null);
            over += new Vector2(1, 0);
            Move(over - Vector2.One, over, false);
            await Frames(2);
            bool early = m.TipShowing;
            for (int i = 0; i < 120 && !m.TipShowing; i++) await Frames(1);
            Check($"resting on it shows its tooltip after a delay (at once: {early})", !early && m.TipShowing);
            // A tip whose control forgets to clear it (as some did: set on every move, never on leave) still goes once the
            // mouse is off that control.
            var world = GetViewport().GetVisibleRect().Size / 2;
            var leaky = new Control { MouseFilter = Control.MouseFilterEnum.Stop, Size = new Vector2(40, 40), Name = "LeakyTip" };
            m.Overlay.AddChild(leaky);
            leaky.GlobalPosition = world + new Vector2(160, -20);
            await Frames(2);
            Move(over, world + new Vector2(180, 0), false);
            await Frames(2);
            GlyphStatus.Tip = "a stale tip"; // set while on it, and nobody clears it on leave
            await Frames(2);
            Move(world + new Vector2(180, 0), world, false);
            await Frames(3);
            leaky.QueueFree();
            Check($"a tip goes when the mouse leaves its control, cleared or not (now: {GlyphStatus.Tip ?? "none"})", GlyphStatus.Tip == null && !m.TipShowing);

            // A window rebuilding its rows under a still mouse (Inspect does every tick) must not drop the tip.
            Control Row() => new Control { MouseFilter = Control.MouseFilterEnum.Stop, Size = new Vector2(60, 30), Name = "RebuiltRow" }.WithTip("a row's tip");
            var row = Row();
            m.Overlay.AddChild(row);
            row.GlobalPosition = world + new Vector2(150, -15);
            await Frames(2);
            Move(world, world + new Vector2(180, 0), false);
            for (int i = 0; i < 120 && !m.TipShowing; i++) await Frames(1);
            bool shownFirst = m.TipShowing;
            int dropped = 0;
            for (int k = 0; k < 6; k++)
            {
                row.QueueFree(); // rebuilt: the old row goes, an identical one takes its place
                row = Row();
                m.Overlay.AddChild(row);
                row.GlobalPosition = world + new Vector2(150, -15);
                for (int f = 0; f < 10; f++) { await Frames(1); if (!m.TipShowing) dropped++; }
            }
            Check($"a row rebuilt under a still mouse keeps its tip (showing first: {shownFirst}; frames without it: {dropped} of 60)", shownFirst && dropped == 0);
            row.QueueFree();
            Move(world + new Vector2(180, 0), world, false);
            await Frames(2);
        }

        // The ribbon along a docked window's bottom switches between its category's views.
        _ui.OpenWindow("colonists");
        await Frames(3);
        var ribbon = FindFirst<WindowRibbon>(colonists);
        Check("a docked window has its category's ribbon", ribbon is { Visible: true });
        if (ribbon != null)
        {
            await Click(ribbon.GlobalPosition + ribbon.TabCenter(1));
            await Frames(3);
            Check("clicking Stocks on the ribbon shows Stocks in its place", stocks.IsShown && m.Docked == stocks && !colonists.IsShown);
        }

        // Pop out: the title's first button floats the window, freeing the slot for another view to compare with.
        _ui.OpenWindow("stocks");
        await Frames(2);
        await Click(stocks.GlobalPosition + new Vector2(stocks.Size.X - 6 * cw, ch / 2));
        Check("the pop-out button floats it and frees the slot", stocks.IsShown && !stocks.Docked && m.Docked == null);
        Key(Godot.Key.C);
        await Frames();
        Check("Colonists then opens in the slot, Stocks still up beside it", m.Docked == colonists && stocks.IsShown);

        // Drag a floating window by the title row: whole cells.
        int x0 = stocks.State.X, y0 = stocks.State.Y;
        var grab = stocks.GlobalPosition + new Vector2(8 * cw, ch / 2);
        Move(grab - Vector2.One, grab, false);
        await Frames(1);
        Mouse(grab, true);
        await Frames(1);
        var to = grab + new Vector2(-5 * cw - 1, 2 * ch + 1);
        Move(grab, to, true);
        await Frames(1);
        Mouse(to, false);
        await Frames(2);
        Check($"dragging the title moves by whole cells ({x0},{y0} -> {stocks.State.X},{stocks.State.Y})", stocks.State.X == x0 - 5 && stocks.State.Y == y0 + 2);

        // Resize from the corner grip.
        int w0 = stocks.State.W, h0 = stocks.State.H;
        var corner = stocks.GlobalPosition + stocks.Size - new Vector2(cw / 2, ch / 2);
        Move(corner - Vector2.One, corner, false);
        await Frames(1);
        Mouse(corner, true);
        await Frames(1);
        var to2 = corner + new Vector2(2 * cw, 3 * ch);
        Move(corner, to2, true);
        await Frames(1);
        Mouse(to2, false);
        await Frames(2);
        Check($"the corner grip resizes ({w0}x{h0} -> {stocks.State.W}x{stocks.State.H})", stocks.State.W == w0 + 2 && stocks.State.H == h0 + 3);

        // Double-click the title maximises and restores.
        var title = stocks.GlobalPosition + new Vector2(10 * cw, ch / 2);
        Mouse(title, true, doubleClick: true);
        Mouse(title, false);
        await Frames(2);
        Check("double-clicking the title maximises", stocks.Maximized && stocks.Size.X > (m.Cols - 4) * cw);
        Mouse(title = stocks.GlobalPosition + new Vector2(10 * cw, ch / 2), true, doubleClick: true);
        Mouse(title, false);
        await Frames(2);
        Check("and again restores", !stocks.Maximized);

        // Put Stocks back where it was.
        stocks.State.X = x0; stocks.State.Y = y0; stocks.State.W = w0; stocks.State.H = h0;
        m.Layout(stocks);
        await Frames();

        // Dock it back (the same title button), then tear it off again by dragging its title.
        await Click(stocks.GlobalPosition + new Vector2(stocks.Size.X - 6 * cw, ch / 2));
        Check("the dock button puts it back in the slot (Colonists closes)", m.Docked == stocks && !colonists.IsShown);
        grab = stocks.GlobalPosition + new Vector2(8 * cw, ch / 2);
        Move(grab - Vector2.One, grab, false);
        await Frames(1);
        Mouse(grab, true);
        await Frames(1);
        to = grab + new Vector2(6 * cw, -4 * ch);
        Move(grab, to, true);
        await Frames(1);
        Move(to, to + new Vector2(cw, 0), true);
        await Frames(1);
        Mouse(to + new Vector2(cw, 0), false);
        await Frames(2);
        Check($"dragging a docked window's title tears it off to float ({stocks.State.X},{stocks.State.Y})", stocks.IsShown && !stocks.Docked && m.Docked == null);
        stocks.State.X = x0; stocks.State.Y = y0; // back up and to the right, clear of the slot
        m.Layout(stocks);
        await Frames();

        // Clicking a window brings it to the front.
        Key(Godot.Key.B);
        await Frames();
        Check("B opens Build in the slot, active", m.Active == build && m.Docked == build);
        await Click(stocks.GlobalPosition + new Vector2(stocks.Size.X - 2 * cw, stocks.Size.Y - 2 * ch));
        Check("clicking inside Stocks brings it to the front", m.Active == stocks);

        // Pages: Build's ribbon picks Structures or Workshops.
        Key(Godot.Key.B);
        await Frames();
        var pages = FindFirst<WindowRibbon>(build);
        Check("Build has its ribbon", pages is { Visible: true });
        if (pages != null)
        {
            await Click(pages.GlobalPosition + pages.TabCenter(1));
            await Frames(3);
            Check($"clicking Workshops on the ribbon turns Build to that page (page {build.Page})", build.Page == 1);
        }

        // A build tool, then Esc order: cancel placement, then close the active window, then the menu.
        _ui.Tool.SelectWorkshop(Colony.Core.Industry.Catalog.Home);
        await Frames();
        Key(Godot.Key.Escape);
        await Frames();
        Check("Esc first drops the build tool", _ui.Tool.Mode == DesignationTool.ToolMode.None && build.IsShown);
        var active = m.Active;
        Key(Godot.Key.Escape);
        await Frames();
        Check($"Esc then closes the active window ({active?.Id})", active != null && !active.IsShown);
        Key(Godot.Key.Escape);
        await Frames();
        Key(Godot.Key.Escape);
        await Frames();
        Check("with no windows left, Esc opens the main menu", m.Windows.TrueForAll(w => !w.IsShown) && _ui.MenuOpen);
        long tick = _ui.Sim.Tick;
        await Frames(10);
        Check("the sim waits while the menu is up", _ui.Sim.Tick == tick);
        Key(Godot.Key.Escape);
        await Frames();
        Check("Esc closes the menu", !_ui.MenuOpen);

        // Ctrl+Tab cycles focus.
        _ui.OpenWindow("work"); // in the slot
        _ui.OpenWindow("help"); // a free window beside it
        await Frames();
        var before = m.Active;
        Key(Godot.Key.Tab, ctrl: true);
        await Frames();
        Check($"Ctrl+Tab brings another window forward ({before?.Id} -> {m.Active?.Id})", m.Active != before && m.Active != null);

        // Appearance: switching theme rebuilds without errors.
        string theme = GlyphTheme.Options.Theme;
        GlyphTheme.Set(o => o.Theme = "glacier");
        await Frames(3);
        Check("theme switch applies", GlyphTheme.Current.Id == "glacier");
        GlyphTheme.Set(o => o.Theme = theme);
        await Frames(3);
        Check("windows survive the rebuild", _ui.Window("work")!.Content.GetChildCount() > 0);

        // Orders: no tool to begin with; an order's hotkey picks it and brings up the ribbon; a right click puts it down.
        foreach (var w in m.Windows.Where(w => w.IsShown).ToList()) w.Close();
        while (_ui.Tool.CancelPlacement()) { }
        await Frames();
        var tool = _ui.Tool;
        Check("no tool once everything is put down, and no ribbon", tool.Mode == DesignationTool.ToolMode.None && !_ui.Ribbon.Open);
        Key(Godot.Key.N);
        await Frames();
        Check("n picks Dig and brings up the orders ribbon", tool.Mode == DesignationTool.ToolMode.Dig && _ui.Ribbon.Open);
        var mid = GetViewport().GetVisibleRect().Size / 2;
        Move(mid - Vector2.One, mid, false);
        await Frames(1);
        Mouse(mid, true, MouseButton.Right);
        Mouse(mid, false, MouseButton.Right);
        await Frames();
        Check("a right click puts the order down (the ribbon goes)", tool.Mode == DesignationTool.ToolMode.None && !_ui.Ribbon.Open);
        // Ctrl+C: the copy tool (a box to copy, or the room under the mouse in hand); a copy in hand stays after a click; Esc puts it down.
        _ui.Main.Selection.Clear();
        Key(Godot.Key.C, ctrl: true);
        await Frames();
        Check("Ctrl+C picks the copy tool (and opens no window)", tool.Mode == DesignationTool.ToolMode.Copy && !_ui.Window("colonists")!.IsShown);
        var floorCopy = new Colony.Core.Orders.BuildCopy(2, 2, 1, [], [new(0, 0, 0, Colony.Core.Orders.CopyTile.Floor, 1), new(1, 1, 0, Colony.Core.Orders.CopyTile.Floor, 1)], []);
        tool.HoldCopy(floorCopy, "two floor cells");
        int copySerial = tool.ActionSerial;
        Move(mid - Vector2.One, mid, false);
        await Frames(2);
        Mouse(mid, true);
        Mouse(mid, false);
        await Frames();
        Check($"a click lays the copy down and keeps it in hand ({tool.LastAction})", tool.ActionSerial > copySerial && tool.CopyInHand != null && tool.Mode == DesignationTool.ToolMode.Copy);
        Key(Godot.Key.Escape);
        await Frames();
        Check("Esc puts the copy down", tool.Mode == DesignationTool.ToolMode.None && tool.CopyInHand == null);
        Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.Shift, PhysicalKeycode = Godot.Key.Shift, Pressed = true, ShiftPressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.P, PhysicalKeycode = Godot.Key.P, Pressed = true, ShiftPressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.P, PhysicalKeycode = Godot.Key.P, Pressed = false, ShiftPressed = true });
        int level = _ui.Main.View.ViewLevel;
        Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.Shift, PhysicalKeycode = Godot.Key.Shift, Pressed = false });
        await Frames();
        Check("Shift+P picks Stockpile (and doesn't change the level)", tool.Mode == DesignationTool.ToolMode.Stockpile && _ui.Main.View.ViewLevel == level);
        // Shift+drag with a tool in hand moves the level (up the screen = up), and starts no box.
        Input.ParseInputEvent(new InputEventMouseButton { Position = mid, GlobalPosition = mid, ButtonIndex = MouseButton.Left, Pressed = true, ShiftPressed = true, ButtonMask = MouseButtonMask.Left });
        Move(mid, mid - new Vector2(0, 30), true);
        Input.ParseInputEvent(new InputEventMouseButton { Position = mid - new Vector2(0, 30), GlobalPosition = mid - new Vector2(0, 30), ButtonIndex = MouseButton.Left, Pressed = false, ShiftPressed = true });
        await Frames();
        Check($"Shift+drag up with a tool goes two levels up ({level} -> {_ui.Main.View.ViewLevel})", _ui.Main.View.ViewLevel == level + 2 && !tool.Selecting);
        _ui.Main.View.ViewLevel = level;
        Key(Godot.Key.Escape);
        await Frames();
        Key(Godot.Key.Shift);
        await Frames();
        Check("tapping Shift alone no longer changes the level", _ui.Main.View.ViewLevel == level);
        // A click with no tool selects what is under it and opens Inspect; a right click clears the selection.
        foreach (var w in m.Windows.Where(w => w.IsShown).ToList()) w.Close();
        await Frames();
        Move(mid - Vector2.One, mid, false);
        await Frames(2);
        var under = _ui.Main.Tool.Hovered is { } ht ? _ui.Main.Selection.PickFor(ht, _ui.Me) : null;
        bool interesting = SelectionView.Selectable(under);
        Mouse(mid, true);
        Mouse(mid, false);
        await Frames(3);
        Check($"a click selects what is under it only if it is of interest ({under?.GetType().Name}: {(interesting ? "opens" : "no")} Inspect)",
            (_ui.Main.Selection.Current != null) == interesting && _ui.Window("inspect")!.IsShown == interesting);
        // Right-click open world: Inspect may now cover the middle (wherever the player's layout puts it).
        var screen = GetViewport().GetVisibleRect().Size;
        var open = mid;
        for (float y = screen.Y * 0.2f; y < screen.Y * 0.8f && m.Blocks(open); y += 24)
        for (float x = screen.X * 0.1f; x < screen.X * 0.9f && m.Blocks(open = new Vector2(x, y)); x += 24) { }
        Move(mid, open, false);
        await Frames(2);
        Mouse(open, true, MouseButton.Right);
        Mouse(open, false, MouseButton.Right);
        await Frames();
        Check($"a right click clears the selection (at {open}, clear of windows: {!m.Blocks(open)})", _ui.Main.Selection.Current == null);
        // With an order in hand the ribbon is up, but not while the Orders window (which lists every order) is open.
        tool.SelectOrder(DesignationTool.ToolMode.Dig);
        await Frames();
        bool ribbonUp = _ui.Ribbon.Open;
        _ui.OpenOrders();
        await Frames();
        Check($"the Orders window stands in for the ribbon (ribbon before: {ribbonUp}, with the window: {_ui.Ribbon.Open})", ribbonUp && !_ui.Ribbon.Open && _ui.OrdersWindowShown);
        while (tool.CancelPlacement()) { }

        // Boxes: drag and let go applies the box; a click in place leaves it open for the second corner.
        foreach (var w in m.Windows.Where(w => w.IsShown).ToList()) w.Close();
        await Frames();
        tool.SelectOrder(DesignationTool.ToolMode.Dig);
        int serial = tool.ActionSerial;
        Move(mid - Vector2.One, mid, false);
        await Frames(2);
        Mouse(mid, true);
        await Frames(1);
        var drag = mid + new Vector2(80, 40);
        Move(mid, drag, true);
        await Frames(2);
        Mouse(drag, false);
        await Frames(2);
        Check("dragging a dig box and letting go applies it", tool.ActionSerial == serial + 1 && !tool.Selecting);
        Mouse(mid, true);
        Mouse(mid, false);
        await Frames(2);
        Check("a click in place starts a box and waits for the second corner", tool.Selecting && tool.ActionSerial == serial + 1);
        Mouse(mid + new Vector2(40, 0), true);
        Mouse(mid + new Vector2(40, 0), false);
        await Frames(2);
        Check("the second click applies it", !tool.Selecting && tool.ActionSerial == serial + 2);

        // The wall tool: one click places a single piece at once (no second click).
        tool.SelectWall(Colony.Core.Orders.StructureKind.EdgeWall, 2);
        Move(mid - Vector2.One, mid, false);
        await Frames(3);
        serial = tool.ActionSerial;
        Mouse(mid, true);
        await Frames(1);
        Mouse(mid, false);
        await Frames(2);
        Check($"a click with the wall tool plans a piece at once ({tool.LastAction})", tool.ActionSerial == serial + 1 && !tool.Selecting);
        // Dragging well away from the edge walls round a box.
        var from = mid + new Vector2(-150, -90);
        Move(from - Vector2.One, from, false);
        await Frames(3);
        Mouse(from, true);
        await Frames(1);
        var away = from + new Vector2(140, 110);
        Move(from, away, true);
        await Frames(2);
        int pieces = tool.EdgePieces ?? 0;
        Mouse(away, false);
        await Frames(2);
        Check($"dragging the wall tool away from its edge walls round a box ({pieces} pieces: {tool.LastAction})",
            pieces > 4 && tool.LastAction?.StartsWith("Walls:") == true);
        while (tool.CancelPlacement()) { }

        // Placing a water wheel shows its model turned the way it will be built; R turns it; putting the tool down hides it.
        tool.SelectStructure(Colony.Core.Orders.StructureKind.WaterWheel);
        Move(mid - Vector2.One, mid, false);
        await Frames(3);
        // On a slope's side face the wheel hangs on it and faces off it (R doesn't apply): find the top of the ground.
        var spot = mid;
        for (int k = 1; k <= 24 && tool.FacingFromWall; k++)
        {
            var next = mid + new Vector2((k % 5 - 2) * 37, (k / 5 - 2) * 29);
            Move(spot, next, false);
            spot = next;
            await Frames(2);
        }
        Node3D? Preview() => GetTree().Root.FindChild("PlacementPreview", true, false) as Node3D;
        float yaw = Preview()?.Rotation.Y ?? float.NaN;
        Check("placing a water wheel shows it at the cursor", Preview() != null);
        Key(Godot.Key.R);
        await Frames(3);
        Check($"R turns the wheel's preview ({yaw:0.00} -> {Preview()?.Rotation.Y:0.00})", Preview() is { } turned && MathF.Abs(turned.Rotation.Y - yaw) > 0.1f);
        while (tool.CancelPlacement()) { }
        await Frames(3);
        Check("putting the tool down hides the preview", Preview() == null);

        // Dev mode: F7 opens it; switched on, the spawn tool drops what it holds with a click.
        var sim = _ui.Sim;
        Key(Godot.Key.F7);
        await Frames();
        Check("F7 opens Dev mode", _ui.Window("dev")!.IsShown);
        tool.Issue(new Colony.Core.Commands.SetDevMode(true, false));
        await Frames(2);
        Check("dev mode switches on", sim.DevMode);
        foreach (var w in m.Windows.Where(w => w.IsShown).ToList()) w.Close();
        tool.SelectSpawn("planks", 10);
        int planks = sim.Items.All.Where(kv => kv.Value.Type == Colony.Core.Items.ItemType.Plank).Sum(kv => kv.Value.Count);
        Move(mid - Vector2.One, mid, false);
        await Frames(3);
        Mouse(mid, true);
        Mouse(mid, false);
        await Frames(2);
        int after = sim.Items.All.Where(kv => kv.Value.Type == Colony.Core.Items.ItemType.Plank).Sum(kv => kv.Value.Count);
        Check($"a click with the spawn tool drops 10 planks ({tool.LastAction})", after == planks + 10);
        while (tool.CancelPlacement()) { }

        // The conveyor tool: a click where it starts, the route follows the mouse, a click where it ends places it.
        int belts = sim.Conveyors.Count;
        tool.SelectConveyor(false);
        var beltAt = mid + new Vector2(-120, 60);
        var beltTo = beltAt + new Vector2(200, -20);
        Move(beltTo - Vector2.One, beltTo, false);
        await Frames(3);
        if (tool.Hovered is { } yard) tool.Issue(new Colony.Core.Commands.AddStockpile(yard.Offset(-1, -1, 0), yard.Offset(1, 1, 0))); // where it ends
        await Frames(2);
        Move(beltAt - Vector2.One, beltAt, false);
        await Frames(3);
        Mouse(beltAt, true);
        Mouse(beltAt, false);
        await Frames(2);
        Move(beltAt, beltTo, false);
        await Frames(4);
        string note = tool.BeltNote?.Text ?? "";
        Check($"the start and the end each show what they work with ({tool.BeltBubbles.Count} bubbles)", tool.BeltBubbles.Count >= 1);
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--selftest-shot=")) is { } shot)
        {
            await Frames(3);
            GetViewport().GetTexture().GetImage().SavePng(shot["--selftest-shot=".Length..]); // what the tool shows mid-placement
        }
        Check($"the conveyor tool plans a route as the mouse moves ({note})", tool.BeltNote is { Good: true });
        Mouse(beltTo, true);
        Mouse(beltTo, false);
        await Frames(3);
        Check($"a second click places the belt ({tool.LastAction})", sim.Conveyors.Count == belts + 1);
        await Frames(3);
        var placed = sim.Conveyors.Count > belts ? sim.Conveyors.All[^1] : null;
        await Ticks();
        Check("in dev mode it is built at once", placed?.Complete == true);
        // Shift+click on it takes it down (aimed at a tile the mouse can reach: a ledge can hide some from the camera).
        if (placed != null)
        {
            var onBelt = Vector2.Zero;
            foreach (int i in Enumerable.Range(0, placed.Length).OrderBy(i => Math.Abs(i - placed.Length / 2)))
            {
                onBelt = GetViewport().GetCamera3D().UnprojectPosition(ConveyorView.Point(placed.Cells[i]));
                Move(onBelt - Vector2.One, onBelt, false);
                await Frames(2);
                if (tool.HoveredBelt != null) break;
            }
            Input.ParseInputEvent(new InputEventMouseButton { Position = onBelt, GlobalPosition = onBelt, ButtonIndex = MouseButton.Left, Pressed = true, CtrlPressed = true, ButtonMask = MouseButtonMask.Left });
            Input.ParseInputEvent(new InputEventMouseButton { Position = onBelt, GlobalPosition = onBelt, ButtonIndex = MouseButton.Left, Pressed = false, CtrlPressed = true });
            await Ticks();
            Check($"Ctrl+click with the tool takes a belt down ({tool.LastAction})", sim.Conveyors.Count == belts);
        }
        // Laid again: the inspector's Take down button holds still under the pointer (the panel is rebuilt every tick,
        // which made it flicker and lose clicks) and a click on it lands.
        Move(beltAt - Vector2.One, beltAt, false);
        await Frames(3);
        Mouse(beltAt, true);
        Mouse(beltAt, false);
        await Frames(2);
        Move(beltAt, beltTo, false);
        await Frames(4);
        Mouse(beltTo, true);
        Mouse(beltTo, false);
        await Ticks();
        var again = sim.Conveyors.Count > belts ? sim.Conveyors.All[^1] : null;
        while (tool.CancelPlacement()) { }
        if (again != null && _ui.Window("inspect") is InspectorWindow inspect)
        {
            _ui.Main.Selection.Select(new PickBelt(again, again.Cells[0]));
            m.Open(inspect);
            inspect.Tick();
            await Frames(3);
            var button = FindAll<Button>(inspect).FirstOrDefault(b => b.Text.Trim() == "Take down" && b.IsVisibleInTree());
            if (button != null)
            {
                // Aim where it is: a row can appear above it (goods on the belt) before the pointer is on it.
                var at = button.GetGlobalRect().GetCenter();
                for (int i = 0; i < 6; i++)
                {
                    button = FindAll<Button>(inspect).FirstOrDefault(b => b.Text.Trim() == "Take down" && b.IsVisibleInTree()) ?? button;
                    if (!IsInstanceValid(button)) { await Frames(1); continue; }
                    at = button.GetGlobalRect().GetCenter();
                    Move(at - Vector2.One, at, false);
                    await Frames(2);
                    if (GetViewport().GuiGetHoveredControl() == button) break;
                }
                for (int i = 0; i < 3; i++) { inspect.Tick(); await Frames(1); }
                Check($"the inspector keeps the button under the pointer through its ticks (hovered {GetViewport().GuiGetHoveredControl()?.Name})", IsInstanceValid(button) && button.IsInsideTree());
                // Aim where it is now: a row can appear above it (goods on the belt) before the pointer is on it.
                for (int i = 0; i < 5 && IsInstanceValid(button); i++)
                {
                    at = button.GetGlobalRect().GetCenter();
                    Move(at - Vector2.One, at, false);
                    await Frames(1);
                    if (GetViewport().GuiGetHoveredControl() == button) break;
                }
                await Click(at);
                await Ticks();
                Check($"a click on the inspector's Take down takes the belt down ({tool.LastAction})", sim.Conveyors.Count == belts);
            }
            else Check("the inspector shows a belt's Take down button", false);
            _ui.Main.Selection.Clear();
            inspect.Close();
        }
        else Check("the belt is laid again for the inspector", false);
        while (tool.CancelPlacement()) { }
        tool.Issue(new Colony.Core.Commands.SetDevMode(false, false));
        await Frames();
        Check("dev mode switches off", !sim.DevMode);


        await ColonistTabs();
        await AlertsAndSound();
        await StatueTurning();
    }

    /// <summary>A statue's portrait (the dev window's Statues tab shows one): dragged across, it turns with the pointer,
    /// carries on through a rebuild of its window mid-drag, and the world under it takes no click.</summary>
    private async Task StatueTurning()
    {
        var m = GlyphManager.Instance!;
        foreach (var w in m.Windows) if (w.IsShown) w.Close();
        _ui.Main.Selection.Clear();
        DevWindow.Tab = 1;
        _ui.OpenWindow("dev");
        var dev = _ui.Window("dev")!;
        dev.Maximized = true;
        dev.Rebuild(); // (it may have been built on its first tab)
        m.Changed();
        await Frames(4);
        StatuePortrait? Portrait() => FindAll<StatuePortrait>(dev).FirstOrDefault(p => p.IsVisibleInTree());
        var portrait = Portrait();
        Check("the Statues tab shows a statue's portrait", portrait != null);
        if (portrait == null) { dev.Close(); return; }
        var design = portrait.Design;
        float before = StatuePortrait.TurnOf(design);
        var rect = portrait.GetGlobalRect().Intersection(portrait.GetViewportRect());
        var at = new Vector2(rect.GetCenter().X - 60, rect.Position.Y + Math.Min(40, rect.Size.Y / 2));
        Move(at - Vector2.One, at, false);
        await Frames(1);
        Mouse(at, true);
        await Frames(1);
        for (int i = 1; i <= 6; i++) { var to = at + new Vector2(10 * i, 0); Move(to - new Vector2(10, 0), to, true); await Frames(1); }
        float mid = StatuePortrait.TurnOf(design);
        Check($"dragging it right turns it toward the right ({Mathf.RadToDeg(mid - before):0}°)", mid - before > 0.3f);
        dev.Rebuild(); // (the window rebuilt under the drag: the drag goes on in the new portrait)
        await Frames(1);
        var from = at + new Vector2(60, 0);
        for (int i = 1; i <= 6; i++) { var to = from + new Vector2(10 * i, 0); Move(to - new Vector2(10, 0), to, true); await Frames(1); }
        Mouse(from + new Vector2(60, 0), false);
        await Frames(2);
        float after = StatuePortrait.TurnOf(design);
        Check($"the drag carries on through a rebuild ({Mathf.RadToDeg(after - before):0}° in all)", after - mid > 0.3f && Portrait() is { } again && again != portrait);
        Check("the world under it took no click (nothing selected)", _ui.Main.Selection.Current == null);
        Move(Vector2.One, Vector2.Zero, false);
        dev.Maximized = false;
        dev.Close();
        DevWindow.Tab = 0;
    }

    /// <summary>Inspect on a colonist: the tab bar shows, a click on a tab shows that sheet, and the chosen tab is kept for
    /// the next colonist.</summary>
    private async Task ColonistTabs()
    {
        var sim = _ui.Sim;
        var people = sim.Colonists.Where(c => !c.IsMachine && !c.IsFolk && !c.IsChild && c.Faction == _ui.Me).Take(2).ToList();
        if (people.Count == 0 || _ui.Window("inspect") is not InspectorWindow inspect) { Check("a colonist to inspect", false); return; }
        var m = GlyphManager.Instance!;
        _ui.Main.Selection.Select(new PickColonist(people[0]));
        m.Open(inspect);
        inspect.ColonistTab = "Info";
        inspect.Tick();
        await Frames(3);
        var bar = inspect.ColonistTabBar;
        Check("Inspect on a colonist shows its tabs", bar.IsVisibleInTree());
        // Mood is the third segment: each is its label and a cell either side wide.
        float x = (("Info".Length + 2) + ("Health".Length + 2) + ("Mood".Length + 2) / 2f) * GlyphTheme.Cw;
        await Click(bar.GetGlobalRect().Position + new Vector2(x, bar.Size.Y / 2));
        await Frames(2);
        Check($"a click on Mood shows its thoughts (showing {inspect.ColonistTab})", inspect.ColonistTab == "Mood" && FindAll<GlyphFrame>(inspect).Any(s => s.IsVisibleInTree()));
        if (people.Count > 1)
        {
            _ui.Main.Selection.Select(new PickColonist(people[1]));
            inspect.Tick();
            await Frames(2);
            Check("the next colonist opens on the same tab", inspect.ColonistTab == "Mood" && bar.Index == 2);
        }
        // A still mouse keeps its hover through the panel's rebuilds: on the portrait (Inspect holds it), and on a row that
        // is made again (the new row is told the mouse is on it).
        inspect.ColonistTab = "Story";
        inspect.Tick();
        await Frames(3);
        if (FindAll<FaceView>(inspect).FirstOrDefault(f => f.IsVisibleInTree()) is { } face)
        {
            var at = face.GetGlobalRect().GetCenter();
            Move(at - Vector2.One, at, false);
            await Frames(40);
            var hovered = inspect.GetViewport().GuiGetHoveredControl();
            Check("the portrait keeps the mouse while it rests on it", hovered == face && IsInstanceValid(face) && face.IsInsideTree());
        }
        else Check("the Story tab shows a portrait", false);
        inspect.ColonistTab = "Info";
        inspect.Tick();
        await Frames(3);
        // A plain fact row of the compact sheet (no tip, so the rebuild is not held off while the mouse is on it).
        static bool Plain(Control k) => k.HasMeta(InspectorWindow.SheetRow) && !k.HasMeta(GlyphWindow.HoldsTip);
        var row = FindAll<HBoxContainer>(inspect).FirstOrDefault(k => k.IsVisibleInTree() && Plain(k));
        if (row != null)
        {
            var at = row.GetGlobalRect().GetCenter();
            Move(at - Vector2.One, at, false);
            await Frames(40);
            // (a rebuild drops the hover; the row made in its place hears of the mouse a frame later)
            Control? hovered = null;
            static Control? RowOf(Control? c) { for (var n = c; n != null; n = n.GetParent() as Control) if (n.HasMeta(InspectorWindow.SheetRow)) return n; return null; }
            for (int f = 0; f < 4 && RowOf(hovered) == null; f++) { hovered = inspect.GetViewport().GuiGetHoveredControl(); if (RowOf(hovered) == null) await Frames(1); }
            hovered = RowOf(hovered) ?? hovered;
            Check($"a row made again under a still mouse is hovered (on {hovered?.GetType().Name ?? "nothing"}, the row first {(IsInstanceValid(row) ? "kept" : "made again")})", hovered != null && hovered.HasMeta(InspectorWindow.SheetRow) && hovered.IsInsideTree() && inspect.IsAncestorOf(hovered));
        }
        else Check($"the Info tab has a plain row ({FindAll<HBoxContainer>(inspect).Count(Plain)} rows)", false);
        Move(Vector2.One, Vector2.Zero, false);
        inspect.ColonistTab = "Info";
        _ui.Main.Selection.Clear();
        inspect.Close();
    }

    /// <summary>The alert column and the Sound window: a letter comes in on the right edge, a click opens it, a right-click
    /// dismisses it; the audio buses are there; the Sound window opens with its sliders.</summary>
    private async Task AlertsAndSound()
    {
        var m = GlyphManager.Instance!;
        Check("the audio buses are there (UI, Alerts, World)", AudioServer.GetBusIndex("UI") > 0 && AudioServer.GetBusIndex("Alerts") > 0 && AudioServer.GetBusIndex("World") > 0);
        foreach (var w in m.Windows) if (w.IsShown) w.Close();
        await Frames();
        var who = _ui.Mine.FirstOrDefault();
        var letter = new Letter
        {
            Tick = _ui.Sim.Tick, Kind = Colony.Core.EventKind.Arrival, Title = "Newcomer", Text = "A test settler arrives", Severity = Severity.Good,
            Subject = who?.Id ?? -1, At = who?.Position, Answer = (" Colonists ", "colonists"),
        };
        _ui.Alerts!.Post(letter);
        await Frames(30); // it slides in
        var row = _ui.Alerts.RowOf(letter);
        Check("a letter comes in on the right edge", row != null && row.GetGlobalRect().End.X > m.Origin.X + (m.Cols - 3) * GlyphTheme.Cw);
        if (row == null) return;
        await Click(row.GetGlobalRect().GetCenter());
        await Frames(3);
        Check("clicking it opens the Letter window", _ui.Window("letter") is LetterWindow { IsShown: true } lw && lw.Current == letter && letter.Read);
        foreach (var w in m.Windows) if (w.IsShown) w.Close();
        await Frames();
        await Frames(20); // the column glides back to the edge
        var at = row.GetGlobalRect().GetCenter();
        Move(at - Vector2.One, at, false);
        await Frames(1);
        Mouse(at, true, MouseButton.Right);
        await Frames(1);
        Mouse(at, false, MouseButton.Right);
        await Frames(3);
        Check("a right-click dismisses it", !_ui.Alerts.Letters.Contains(letter));
        _ui.OpenWindow("sound");
        await Frames(3);
        Check("the Sound window opens with its sliders", _ui.Window("sound") is { IsShown: true } sw && FindAll<GlyphSlider>(sw).Count() == 4);
        _ui.Window("sound")!.Close();
        _ui.Main.Selection.Clear();
        await Frames();
        await SavingBox();
    }

    /// <summary>A save shown with its progress (the autosave, F5): the box with its bar goes up, the world waits, an order
    /// given meanwhile waits for it, and the box goes once the save is written. Saved under its own name, then deleted.</summary>
    private async Task SavingBox()
    {
        var main = _ui.Main;
        var sim = _ui.Sim;
        const string name = "UI self-test save";
        string file = Main.SaveFileOf(name);
        long tick = sim.Tick;
        int logged = sim.Commands.Log.Count;
        bool paused = main.Paused;
        main.Paused = false; // (the world would run but for the save)
        main.SaveWithProgress(name);
        await Frames(1);
        Check("a save puts up the box with its bar", main.Saving && _ui.SavingShown);
        main.Tool.Issue(new Colony.Core.Commands.SetDevMode(false, false));
        bool orderWaited = sim.Commands.Log.Count == logged + (main.Saving ? 0 : 1);
        bool waited = true;
        for (int i = 0; i < 1200 && main.Saving; i++)
        {
            await Frames(1);
            waited &= sim.Tick == tick || !main.Saving;
        }
        Check($"the world waits while it saves (tick {tick} -> {sim.Tick}), and an order given meanwhile waits for it", waited && orderWaited);
        Check("the box goes once the save is written, and the order is given then", !main.Saving && !_ui.SavingShown && System.IO.File.Exists(file) && sim.Commands.Log.Count > logged);
        main.Paused = paused;
        try { System.IO.File.Delete(file); } catch (System.Exception) { }
    }

    private static System.Collections.Generic.IEnumerable<T> FindAll<T>(Node root) where T : class
    {
        foreach (var c in root.GetChildren())
        {
            if (c is T t) yield return t;
            foreach (var d in FindAll<T>(c)) yield return d;
        }
    }

    private static T? FindFirst<T>(Node root) where T : class
    {
        foreach (var c in root.GetChildren())
        {
            if (c is T t) return t;
            if (FindFirst<T>(c) is { } d) return d;
        }
        return null;
    }

    /// <summary>The bar's button for a category.</summary>
    private static Control? FindHub(GlyphManager m, string name)
    {
        foreach (var c in m.Bar.GetChildren())
            if (c is Control ctl && ctl.HasMeta("hub") && ctl.GetMeta("hub").AsString() == name) return ctl;
        return null;
    }
}
