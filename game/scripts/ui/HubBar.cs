using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace ColonyGame.UI;

/// <summary>One sub-menu of a bar category: a window, or one page of a window that has several (Build's Structures).</summary>
public sealed record HubView(string Label, string Glyph, string Tone, GlyphWindow Window, int Page = -1)
{
    /// <summary>The window's hotkey, shown on its first view only (B opens Build on whichever page it was on).</summary>
    public string Key => Page <= 0 ? Window.Hotkey : "";
    public bool Showing => Window.IsShown && (Page < 0 || Window.Page == Page);
}

/// <summary>A big button on the bar: its views open one at a time in the slot above it; or an action (the menu).</summary>
public sealed class HubCategory
{
    public required string Name { get; init; }
    /// <summary>One to three glyphs drawn large across the button (the Stats sparkline is three).</summary>
    public required string Glyph { get; init; }
    public required string Tone { get; init; }
    public required string About { get; init; }
    public string Key { get; init; } = "";
    public List<HubView> Views { get; init; } = new();
    /// <summary>A button that does something instead of opening views (Menu).</summary>
    public Action? Click { get; init; }
    /// <summary>The view shown last: the button opens it again.</summary>
    internal int Last;
}

/// <summary>
/// The bar (bottom left): a few big square buttons, one per category (Orders, Build, Stats, Manage, Menu), each framed
/// like a box-drawing cell grid. A category's windows open in one slot just above the bar, attached to it, with a ribbon
/// along their bottom to switch between the category's views; clicking the open category again closes it, another one
/// swaps it. A window can pop out (title button or drag) to float, so several can be open side by side to compare.
/// Researched against NN/g's tab and menu guidelines: few, plainly named top-level choices that stay visible; the
/// selected one marked in more than one way (accent frame, fill, bold label) and tied to the panel it opens; one row of
/// sub-views; no hover-only menus; every hotkey shown beside its control.
/// </summary>
public partial class HubBar : Control
{
    public const int ButtonCols = 10, Gap = 1;
    /// <summary>Rows the bar takes at the bottom of the screen.</summary>
    public const int BarRows = 4;

    public readonly List<HubCategory> Categories = new();
    private readonly GlyphManager _m;
    private readonly List<HubButton> _buttons = new();

    public HubBar(GlyphManager m)
    {
        _m = m;
        MouseFilter = MouseFilterEnum.Ignore;
    }
    public HubBar() : this(null!) { }

    public int Cols => Math.Max(0, Categories.Count * (ButtonCols + Gap) - Gap);

    public void Add(HubCategory c)
    {
        Categories.Add(c);
        foreach (var v in c.Views) v.Window.Category = c;
        var b = new HubButton(this, c);
        b.SetMeta("hub", c.Name);
        _buttons.Add(b);
        AddChild(b);
        Arrange();
        foreach (var v in c.Views) if (v.Window.Visible) _m.Layout(v.Window); // its ribbon and slot now apply
    }

    /// <summary>Lays the buttons out on the cell grid (on add and when the cell size changes).</summary>
    public void Arrange()
    {
        float cw = GlyphTheme.Cw, ch = GlyphTheme.Ch;
        for (int i = 0; i < _buttons.Count; i++)
        {
            _buttons[i].Position = new Vector2(i * (ButtonCols + Gap) * cw, 0);
            _buttons[i].Size = new Vector2(ButtonCols * cw, BarRows * ch);
        }
        Size = new Vector2(Cols * cw, BarRows * ch);
    }

    /// <summary>The category whose window is in the slot above the bar.</summary>
    public HubCategory? Open => _m.Docked?.Category;

    /// <summary>A button: run its action, close its open view, or open the view it showed last.</summary>
    public void Pick(HubCategory c)
    {
        if (c.Click != null) { c.Click(); return; }
        if (c.Views.Count == 0) return;
        if (_m.Docked is { } docked && docked.Category == c)
        {
            docked.Close();
            return;
        }
        var view = c.Views[Math.Clamp(c.Last, 0, c.Views.Count - 1)];
        // Popped out already: open one that isn't (each window is in one place at a time), else bring that one forward.
        if (Floating(view.Window)) view = c.Views.FirstOrDefault(v => !Floating(v.Window)) ?? view;
        Show(view);
    }

    private static bool Floating(GlyphWindow w) => w.IsShown && !w.Docked;

    /// <summary>A ribbon tab: that view in the slot (a page of the docked window, or another window in its place).</summary>
    public void Show(HubView v)
    {
        var w = v.Window;
        if (v.Page >= 0 && w.Page != v.Page) w.Page = v.Page;
        if (Floating(w)) _m.Focus(w);
        else _m.Open(w);
        Remember(v);
    }

    private static void Remember(HubView v)
    {
        if (v.Window.Category is { } c && c.Views.IndexOf(v) is >= 0 and var i) c.Last = i;
    }

    public override void _Process(double delta)
    {
        // The view in the slot is the one its button reopens, however it got there (a hotkey, a HUD pill).
        if (_m?.Docked is { Category: { } c } w && c.Views.FirstOrDefault(v => v.Window == w && (v.Page < 0 || v.Page == w.Page)) is { } shown)
            Remember(shown);
    }

    /// <summary>A category's button: a glass square with a box-drawing frame, its glyph large, its name, its key in a notch.</summary>
    private sealed partial class HubButton : GlyphPanel
    {
        private readonly HubBar _bar;
        private readonly HubCategory _c;
        private readonly Face _face;
        private bool _hover, _down;

        public HubButton(HubBar bar, HubCategory c)
        {
            _bar = bar; _c = c;
            MouseDefaultCursorShape = CursorShape.PointingHand;
            _face = new Face(this) { MouseFilter = MouseFilterEnum.Ignore };
            _face.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(_face);
            MouseEntered += () =>
            {
                _hover = true;
                _face.QueueRedraw();
                string views = _c.Views.Count > 0 ? "\n" + string.Join(" · ", _c.Views.Select(v => v.Key.Length > 0 ? $"{v.Label} ({v.Key})" : v.Label)) : "";
                GlyphStatus.Tip = $"{_c.Name}{(_c.Key.Length > 0 ? $"  ({_c.Key})" : "")}\n{_c.About}{views}";
            };
            MouseExited += () => { _hover = _down = false; _face.QueueRedraw(); GlyphStatus.Tip = null; };
        }
        public HubButton() : this(null!, null!) { }

        public bool On => _c != null && _bar.Open == _c;
        /// <summary>Views of this category popped out and open.</summary>
        public int Floating => _c.Views.Select(v => v.Window).Distinct().Count(w => w.IsShown && !w.Docked);

        public override void _GuiInput(InputEvent e)
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b)
            {
                AcceptEvent();
                _down = b.Pressed; // the pressed look until release
                if (b.Pressed) { Audio.Sfx.Click(); _bar.Pick(_c); } // on press, as the dock did: quick, and a click is never lost to a stray move
                _face.QueueRedraw();
            }
            else if (e is InputEventMouseButton) AcceptEvent();
        }

        private bool _wasOn;
        private int _wasFloating;

        public override void _Process(double delta)
        {
            if (_c == null) return;
            int floating = Floating;
            if (On == _wasOn && floating == _wasFloating) return;
            _wasOn = On;
            _wasFloating = floating;
            _face.QueueRedraw();
        }

        /// <summary>Draws above the glass.</summary>
        private sealed partial class Face : GlyphControl
        {
            private readonly HubButton _b;
            public Face(HubButton b) => _b = b;
            public Face() : this(null!) { }

            public override void _Draw()
            {
                if (_b == null) return;
                var c = _b._c;
                bool on = _b.On, hover = _b._hover, down = _b._down;
                float cw = Cw, ch = Ch;
                var accent = Tok("accent");
                var tone = GlyphTheme.Tok(c.Tone);

                // Fill: accent wash when open, a lift on hover.
                var inner = new Rect2(cw * 0.25f, ch * 0.25f, Size.X - cw * 0.5f, Size.Y - ch * 0.5f);
                if (on) GlyphDraw.Round(this, inner, GlyphTheme.Tok("accent", down ? 0.28f : 0.18f), cw * 0.5f);
                else if (hover) GlyphDraw.Round(this, inner, GlyphTheme.Tok("text", down ? 0.12f : 0.07f), cw * 0.5f);

                // The frame, box-drawing style: lines through the middle of the edge cells, rounded corners (╭╮╰╯), the
                // key in a notch on the top edge (╭──── B ╮) and a count of popped-out views in one on the bottom.
                var line = on ? accent : hover ? GlyphTheme.Tok("text", 0.55f) : GlyphTheme.Tok("text", 0.28f);
                float w = 1.5f;
                float l = cw * 0.5f, r = Size.X - cw * 0.5f, t = ch * 0.5f, btm = Size.Y - ch * 0.5f, rad = MathF.Min(cw * 0.6f, ch * 0.35f);
                string key = c.Key;
                float notchR = r - rad - cw * 0.3f, notchL = key.Length > 0 ? notchR - (key.Length + 1) * cw : notchR;
                string count = _b.Floating > 0 ? $"+{_b.Floating}" : "";
                float midX = Size.X / 2, countL = midX - (count.Length + 1) * cw / 2, countR = midX + (count.Length + 1) * cw / 2;
                Segment(new Vector2(l + rad, t), new Vector2(notchL, t), line, w);
                Segment(new Vector2(key.Length > 0 ? notchR : notchL, t), new Vector2(r - rad, t), line, w);
                if (count.Length > 0)
                {
                    Segment(new Vector2(l + rad, btm), new Vector2(countL, btm), line, w);
                    Segment(new Vector2(countR, btm), new Vector2(r - rad, btm), line, w);
                }
                else Segment(new Vector2(l + rad, btm), new Vector2(r - rad, btm), line, w);
                Segment(new Vector2(l, t + rad), new Vector2(l, btm - rad), line, w);
                Segment(new Vector2(r, t + rad), new Vector2(r, btm - rad), line, w);
                DrawArc(new Vector2(l + rad, t + rad), rad, MathF.PI, MathF.PI * 1.5f, 8, line, w, true);
                DrawArc(new Vector2(r - rad, t + rad), rad, MathF.PI * 1.5f, MathF.PI * 2, 8, line, w, true);
                DrawArc(new Vector2(r - rad, btm - rad), rad, 0, MathF.PI * 0.5f, 8, line, w, true);
                DrawArc(new Vector2(l + rad, btm - rad), rad, MathF.PI * 0.5f, MathF.PI, 8, line, w, true);
                if (key.Length > 0)
                    GlyphDraw.Text(this, key, new Vector2(notchL + cw * 0.5f, 0), key.Length * cw + 2, on ? accent : hover ? Tok("dim") : Tok("faint"), true);
                if (count.Length > 0)
                    GlyphDraw.Text(this, count, new Vector2(countL + cw * 0.5f, Size.Y - ch), count.Length * cw + 2, Tok("info"), true);

                // The glyph, large, in the upper half; the name below it.
                var glyphColor = on ? accent : hover ? tone.Lightened(0.15f) : tone;
                int n = c.Glyph.Length;
                float gw = n > 1 ? cw * 1.6f : cw * 2.6f, gh = n > 1 ? ch * 1.45f : ch * 1.5f; // one glyph drawn large; a sparkline of cells
                float gx = (Size.X - n * gw) / 2, gy = n > 1 ? ch * 0.85f : ch * 0.75f;
                for (int i = 0; i < n; i++)
                    GlyphDraw.Glyph(this, c.Glyph[i].ToString(), new Rect2(gx + i * gw, gy, gw, gh), glyphColor);
                GlyphDraw.Text(this, c.Name, new Vector2(0, ch * 2.1f), Size.X, on ? Tok("hi") : hover ? Tok("text") : Tok("dim"), on, HorizontalAlignment.Center);
            }

            private void Segment(Vector2 a, Vector2 b, Color c, float w)
            {
                if ((b - a).LengthSquared() > 0.5f) DrawLine(a, b, c, w, true);
            }
        }
    }
}

/// <summary>
/// The ribbon along a bar window's bottom: one tab per view (glyph, name, key), the one showing marked three ways (accent
/// fill, a bar on its top edge joining it to the panel, bold label). A view popped out into its own window is marked
/// ⧉-style; clicking it brings that window forward. Narrow windows drop the names.
/// </summary>
public partial class WindowRibbon : GlyphControl
{
    /// <summary>Rows the ribbon takes (a touch over one, for a comfortable target).</summary>
    public const float Rows = 1.25f;

    private readonly GlyphWindow _w;
    private readonly List<(int X, int Cells)> _spans = new();
    private int _hover = -1;
    private bool _compact;

    public WindowRibbon(GlyphWindow w)
    {
        _w = w;
        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        MouseExited += () => { _hover = -1; GlyphStatus.Tip = null; QueueRedraw(); };
    }
    public WindowRibbon() : this(null!) { }

    private static int TabCells(HubView v, bool compact) =>
        compact ? 3 + (v.Key.Length > 0 ? v.Key.Length + 1 : 0) : 3 + v.Label.Length + (v.Key.Length > 0 ? v.Key.Length + 1 : 0) + 2;

    public int CellsFor(bool compact) => _w.RibbonViews().Sum(v => TabCells(v, compact));

    private void Measure()
    {
        var views = _w.RibbonViews();
        _compact = CellsFor(false) > (int)(Size.X / Cw);
        _spans.Clear();
        int x = 0;
        foreach (var v in views)
        {
            int n = TabCells(v, _compact);
            _spans.Add((x, n));
            x += n;
        }
    }

    /// <summary>The middle of tab <paramref name="i"/>, in the ribbon's own coordinates (the UI self-test clicks it).</summary>
    public Vector2 TabCenter(int i)
    {
        Measure();
        return i < _spans.Count ? new Vector2((_spans[i].X + _spans[i].Cells / 2f) * Cw, Size.Y / 2) : Size / 2;
    }

    private int At(float px)
    {
        int col = (int)(px / Cw);
        for (int i = 0; i < _spans.Count; i++)
            if (col >= _spans[i].X && col < _spans[i].X + _spans[i].Cells) return i;
        return -1;
    }

    private string _drawn = "";

    public override void _Process(double delta)
    {
        if (!Visible || _w == null) return;
        string key = $"{Size.X}/{_hover}/" + string.Join(",", _w.RibbonViews().Select(v => $"{v.Showing}{v.Window.Docked}"));
        if (key != _drawn)
        {
            _drawn = key;
            QueueRedraw();
        }
    }

    public override void _GuiInput(InputEvent e)
    {
        var views = _w.RibbonViews();
        switch (e)
        {
            case InputEventMouseMotion m:
                int i = At(m.Position.X);
                if (i != _hover)
                {
                    _hover = i;
                    QueueRedraw();
                    if (i >= 0 && i < views.Count)
                    {
                        var v = views[i];
                        bool popped = v.Window.IsShown && !v.Window.Docked && v.Window != _w;
                        GlyphStatus.Tip = $"{v.Label}{(v.Key.Length > 0 ? $"  ({v.Key})" : "")}\n" +
                            (v.Showing && v.Window == _w ? "Showing" : popped ? "Popped out: click to bring it forward" : "Click to show it here");
                    }
                    else GlyphStatus.Tip = null;
                }
                AcceptEvent();
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } b:
                AcceptEvent(); // the window may swap or rebuild under this click
                Audio.Sfx.Click();
                if (At(b.Position.X) is >= 0 and var hit && hit < views.Count && GlyphManager.Instance?.Bar is { } bar)
                {
                    var v = views[hit];
                    if (v.Window == _w && v.Page >= 0) _w.Page = v.Page; // a page of this window (docked or not)
                    else Callable.From(() => bar.Show(v)).CallDeferred();
                }
                break;
            case InputEventMouseButton:
                AcceptEvent();
                break;
        }
    }

    public override void _Draw()
    {
        if (_w == null) return;
        Measure();
        var views = _w.RibbonViews();
        float cw = Cw, ch = Ch, h = Size.Y;
        // A hairline above, separating the ribbon from the window's content.
        DrawRect(new Rect2(0, -ch * 0.15f, Size.X, 1), GlyphTheme.Tok("text", 0.09f));
        for (int i = 0; i < views.Count && i < _spans.Count; i++)
        {
            var v = views[i];
            var (x0, n) = _spans[i];
            bool on = v.Showing && v.Window == _w;
            bool popped = !on && v.Window.IsShown && !v.Window.Docked && v.Window != _w;
            float x = x0 * cw;
            var r = new Rect2(x + cw * 0.15f, h * 0.1f, n * cw - cw * 0.3f, h * 0.8f);
            if (on)
            {
                GlyphDraw.Round(this, r, GlyphTheme.Tok("accent", 0.2f), ch * 0.3f);
                GlyphDraw.Round(this, new Rect2(r.Position.X + cw * 0.4f, 0, r.Size.X - cw * 0.8f, 2.5f), Tok("accent"), 1.25f);
            }
            else if (i == _hover) GlyphDraw.Round(this, r, GlyphTheme.Tok("text", 0.08f), ch * 0.3f);
            float y = (h - ch) / 2;
            x += cw;
            GlyphDraw.Chip(this, v.Glyph, new Vector2(x, y), popped ? Tok("faint") : GlyphTheme.Tok(v.Tone));
            x += 2 * cw;
            if (!_compact)
            {
                GlyphDraw.Text(this, v.Label, new Vector2(x, y), v.Label.Length * cw + 2, on ? Tok("hi") : popped ? Tok("faint") : Tok("text"), on);
                x += (v.Label.Length + 1) * cw;
            }
            if (v.Key.Length > 0)
                GlyphDraw.Text(this, v.Key, new Vector2(x, y), v.Key.Length * cw + 2, on ? Tok("accent") : Tok("faint"), true);
            if (popped)
            {
                // Out in its own window: two small offset squares at the tab's top right.
                float s = MathF.Round(ch * 0.12f);
                var at = new Vector2(r.End.X - cw * 0.55f, h * 0.3f);
                var c = Tok("info");
                DrawRect(new Rect2(at - new Vector2(s, 0), new Vector2(s * 1.5f, s * 1.5f)), c with { A = 0.6f }, false, 1f);
                DrawRect(new Rect2(at - new Vector2(s * 0.4f, s * 0.6f), new Vector2(s * 1.5f, s * 1.5f)), c, false, 1.2f);
            }
        }
    }
}
