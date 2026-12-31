using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ToolMode = ColonyGame.DesignationTool.ToolMode;

namespace ColonyGame.UI;

/// <summary>
/// The orders ribbon: a pill beside the bar listing every order with its icon and hotkey. It shows while an order
/// tool is in hand (pressing any order's hotkey brings it up) and the Orders window is closed; clicking
/// an entry picks it. Names, icons and keys come from <see cref="Tools"/>, shown DF-style: lowercase is the key alone,
/// uppercase is Shift+key.
/// </summary>
public partial class OrdersRibbon : Control
{
    /// <summary>One order on the ribbon (its look comes from <see cref="Tools.Of"/>).</summary>
    public sealed record Entry(ToolMode Mode, Key Key, bool Shift)
    {
        /// <summary>DF-style: "n" is N, "P" is Shift+P.</summary>
        public string KeyName => Shift ? Key.ToString().ToUpperInvariant() : Key.ToString().ToLowerInvariant();
    }

    public static readonly Entry[] Entries = Tools.Hotkeys.Select(h => new Entry(h.Mode, h.Key, h.Shift)).ToArray();

    /// <summary>The order a key picks (null: not an order key).</summary>
    public static ToolMode? OrderFor(Key key, bool shift)
    {
        if (key == Key.Delete) return ToolMode.Cancel;
        foreach (var e in Entries)
            if (e.Key == key && e.Shift == shift) return e.Mode;
        return null;
    }

    /// <summary>Order tools (dig .. cancel): the ribbon shows while one is in hand.</summary>
    public static bool IsOrder(ToolMode m) => m is not ToolMode.None && !DesignationTool.IsBuild(m);

    private static bool Covers(Entry e, ToolMode m) =>
        e.Mode == m || e.Mode == ToolMode.FarmGrain && m is ToolMode.FarmHerbs or ToolMode.FarmGlowcaps or ToolMode.FarmFlax or ToolMode.FarmBerries or ToolMode.FarmKelp or ToolMode.FarmOysters or ToolMode.FarmShoal or ToolMode.FarmGrove or ToolMode.FarmStonewheat or ToolMode.FarmThreadcap or ToolMode.FarmEelgrass or ToolMode.FarmSeaFlax;

    private readonly GameUi _ui;
    private readonly GlyphPanel _ribbonPanel = new() { Pill = true };
    private readonly Row _row;

    public OrdersRibbon(GameUi ui)
    {
        _ui = ui;
        MouseFilter = MouseFilterEnum.Ignore;
        _row = new Row(this);
        _ribbonPanel.AddChild(_row);
        AddChild(_ribbonPanel);
    }
    public OrdersRibbon() : this(null!) { }

    public override void _Ready()
    {
        if (GlyphManager.Instance is { } m) m.Blockers.Add(_ribbonPanel);
    }

    public override void _ExitTree()
    {
        if (GlyphManager.Instance is { } m) m.Blockers.Remove(_ribbonPanel);
    }

    /// <summary>Up while an order is in hand, unless the Orders window (which lists them all) is open.</summary>
    public bool Open => _ui != null && IsOrder(_ui.Tool.Mode) && !_ui.OrdersWindowShown;
    private ToolMode Current => _ui.Tool.Mode;

    private void Pick(Entry e) => _ui.Tool.PickOrder(e.Mode);

    public override void _Process(double delta)
    {
        if (_ui == null || GlyphManager.Instance is not { } m) return;
        float cw = GlyphTheme.Cw, ch = GlyphTheme.Ch;
        _ribbonPanel.Visible = Open && !m.MenuOpen;
        if (!_ribbonPanel.Visible) return;
        // Beside the bar, on its middle row.
        int left = m.BarEndCol, room = m.Cols - 1 - left;
        _row.Compact = _row.CellsFor(false) > room;
        _row.Refresh();
        _ribbonPanel.Position = m.Origin + new Vector2(left * cw, (m.Rows - 2) * ch);
        _ribbonPanel.Size = new Vector2(_row.Cells * cw, ch);
        _row.Size = _ribbonPanel.Size;
    }

    /// <summary>The entries: icon chip, name, hotkey; the one in hand highlighted.</summary>
    private sealed partial class Row : GlyphControl
    {
        private readonly OrdersRibbon _r;
        private int _hover = -1;
        private string _drawn = "";
        public bool Compact;
        private readonly List<(int X, int Cells)> _spans = new();
        public int Cells { get; private set; }

        public Row(OrdersRibbon r)
        {
            _r = r;
            MouseDefaultCursorShape = CursorShape.PointingHand;
            MouseExited += () => { _hover = -1; GlyphStatus.Banner = null; QueueRedraw(); };
        }
        public Row() : this(null!) { }

        /// <summary>The entry as the tool would be: the farm entry shows the crop in hand ("Farm" otherwise).</summary>
        private ToolInfo InfoOf(Entry e, ToolMode current)
        {
            var info = Tools.Of(_r._ui.Tool, Covers(e, current) ? current : e.Mode);
            return e.Mode == ToolMode.FarmGrain && !Covers(e, current) ? info with { Short = "Farm" } : info;
        }

        private string NameOf(Entry e, ToolMode current) => InfoOf(e, current).Short;

        private int EntryCells(Entry e, ToolMode current, bool compact) => compact ? 2 + e.KeyName.Length + 1 : 2 + NameOf(e, current).Length + 1 + e.KeyName.Length + 2;

        public int CellsFor(bool compact) => 1 + Entries.Sum(e => EntryCells(e, _r.Current, compact));

        public void Refresh()
        {
            var current = _r.Current;
            string key = $"{current}/{Compact}/{_hover}";
            if (key == _drawn) return;
            _drawn = key;
            _spans.Clear();
            int x = 1;
            foreach (var e in Entries)
            {
                int n = EntryCells(e, current, Compact);
                _spans.Add((x, n));
                x += n;
            }
            Cells = x;
            QueueRedraw();
        }

        private int At(float px)
        {
            int col = (int)(px / Cw);
            for (int i = 0; i < _spans.Count; i++)
                if (col >= _spans[i].X && col < _spans[i].X + _spans[i].Cells) return i;
            return -1;
        }

        public override void _GuiInput(InputEvent e)
        {
            switch (e)
            {
                case InputEventMouseMotion m:
                    int i = At(m.Position.X);
                    if (i != _hover)
                    {
                        _hover = i;
                        var en = i >= 0 ? Entries[i] : null;
                        if (en is null) GlyphStatus.Banner = null;
                        else
                        {
                            var info = InfoOf(en, _r.Current);
                            string name = en.Mode == ToolMode.FarmGrain ? "Farm" : info.Name;
                            string more = en.Mode == ToolMode.FarmGrain ? "\nPress again for the next crop: grain, herbs, flax, glowcaps" : "";
                            GlyphStatus.Banner = $"{name}  ({(en.Shift ? "Shift+" : "")}{en.Key})\n{info.About}{more}";
                        }
                        QueueRedraw();
                    }
                    break;
                case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } b:
                    AcceptEvent();
                    if (At(b.Position.X) is >= 0 and var hit) _r.Pick(Entries[hit]);
                    break;
            }
        }

        public override void _Draw()
        {
            var current = _r.Current;
            for (int i = 0; i < Entries.Length && i < _spans.Count; i++)
            {
                var e = Entries[i];
                var (x0, n) = _spans[i];
                bool on = Covers(e, current);
                float x = x0 * Cw;
                var r = new Rect2(x - 0.4f * Cw, Ch * 0.14f, (n - (Compact ? 0.2f : 1.2f)) * Cw, Ch * 0.72f);
                if (on) GlyphDraw.Round(this, r, GlyphTheme.Tok("accent", 0.2f), Ch * 0.36f);
                else if (i == _hover) GlyphDraw.Round(this, r, GlyphTheme.Tok("text", 0.08f), Ch * 0.36f);
                var info = InfoOf(e, current);
                GlyphDraw.Chip(this, info.Glyph, new Vector2(x, 0), info.Color);
                x += 2 * Cw;
                if (!Compact)
                {
                    string name = NameOf(e, current);
                    GlyphDraw.Text(this, name, new Vector2(x, 0), name.Length * Cw + 2, on ? Tok("hi") : Tok("text"), on);
                    x += (name.Length + 1) * Cw;
                }
                GlyphDraw.Text(this, e.KeyName, new Vector2(x, 0), e.KeyName.Length * Cw + 2, on ? Tok("accent") : Tok("faint"), true);
            }
        }
    }
}
