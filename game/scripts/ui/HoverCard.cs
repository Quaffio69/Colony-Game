using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core.World;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Inspect on hover: a glass card at the bottom right describing what is under the cursor (<see cref="WorldInfo"/>): the
/// thing a click would select, then the tile's facts with their materials, and what a click or key does there. Hidden
/// over the UI, while dragging a box and in the menu. Clicking still keeps the thing in the Inspect window.
/// </summary>
public partial class HoverCard : Control
{
    private readonly GameUi _ui;
    private readonly GlyphPanel _panel = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly Body _body;
    private TilePos? _tile;
    private double _refreshIn;
    private string _shown = "";
    /// <summary>Widest the card grows (columns, frame included).</summary>
    public const int MaxCols = 50;

    public HoverCard(GameUi ui)
    {
        _ui = ui;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        _body = new Body();
        _panel.AddChild(_body);
        AddChild(_panel);
    }
    public HoverCard() : this(null!) { }

    /// <summary>The card is up (for laying out what shares the corner).</summary>
    public bool Showing => _panel.Visible;

    public override void _Process(double delta)
    {
        if (_ui == null || GlyphManager.Instance is not { } m || m.Cols == 0) return;
        var tool = _ui.Tool;
        bool show = !m.MenuOpen && tool.Hovered is not null && !tool.Selecting && m.Cols >= 60 && !m.Blocks(GetViewport().GetMousePosition());
        if (!show)
        {
            _panel.Visible = false;
            _tile = null;
            return;
        }
        // Rebuild when the tile changes, else a few times a second (colonists walk, crops ripen).
        if (tool.Hovered != _tile || (_refreshIn -= delta) <= 0)
        {
            _tile = tool.Hovered;
            _refreshIn = 0.25;
            var card = WorldInfo.For(_ui, _tile!.Value);
            int maxCols = Math.Min(MaxCols, Math.Max(30, m.Cols / 3)) - 4;
            if (card.Key + maxCols != _shown)
            {
                _shown = card.Key + maxCols;
                _body.Show(card, maxCols);
            }
        }
        float cw = GlyphTheme.Cw, ch = GlyphTheme.Ch;
        int cols = _body.Cols + 4;
        float h = (_body.Rows + 0.8f) * ch;
        _panel.Visible = true;
        _panel.Size = new Vector2(cols * cw, h);
        _panel.Position = m.Origin + new Vector2((m.Cols - 1 - cols) * cw, (m.Rows - 1.3f) * ch - h);
        _body.Position = new Vector2(2 * cw, 0.4f * ch);
        _body.Size = new Vector2(_body.Cols * cw, _body.Rows * ch);
    }

    /// <summary>Title row (chip, bold title), the subtitle on its own row (wrapped, never cut), fact rows (glyph and text, or a
    /// label with its value at the right), a rule between the thing and the ground, and a faint hint row under a rule.</summary>
    private sealed partial class Body : GlyphControl
    {
        private InfoCard? _card;
        private readonly List<InfoLine> _lines = new();
        private readonly List<string> _sub = new();
        public int Cols { get; private set; } = 20;
        public int Rows { get; private set; } = 1;
        private const int MaxLines = 10;

        public Body() => MouseFilter = MouseFilterEnum.Ignore;

        public void Show(InfoCard card, int maxCols)
        {
            _card = card;
            _lines.Clear();
            foreach (var l in card.Lines)
            {
                if (l.Value != null || l.Tone == "Rule") { _lines.Add(l); continue; }
                // Long facts wrap onto a second row, indented under their text; the glyph only on the first.
                var wrapped = GlyphDraw.Wrap(l.Text, Math.Max(10, maxCols - 3));
                for (int i = 0; i < wrapped.Count && i < 2; i++) _lines.Add(l with { Glyph = i == 0 ? l.Glyph : "", Text = wrapped[i] });
                if (_lines.Count >= MaxLines) break;
            }
            while (_lines.Count > 0 && _lines[^1].Tone == "Rule") _lines.RemoveAt(_lines.Count - 1);
            int title = 3 + card.Title.Length;
            int widest = _lines.Count == 0 ? 0 : _lines.Max(l => l.Value != null ? l.Text.Length + l.Value.Length + 6 : l.Text.Length + 3);
            Cols = Math.Clamp(Math.Max(Math.Max(title, card.Sub.Length + 3), Math.Max(card.Hint.Length, widest)), 26, maxCols);
            _sub.Clear();
            if (card.Sub.Length > 0) _sub.AddRange(GlyphDraw.Wrap(card.Sub, Cols - 3).Take(2));
            Rows = 1 + _sub.Count + _lines.Count + (card.Hint.Length > 0 ? 1 : 0);
            QueueRedraw();
        }

        public override void _Draw()
        {
            if (_card == null) return;
            float w = Size.X, x = 2.4f * Cw;
            GlyphDraw.Chip(this, _card.Glyph, new Vector2(0, 0), _card.Color);
            string title = _card.Title.Length > Cols - 3 ? _card.Title[..Math.Max(1, Cols - 4)] + "…" : _card.Title;
            GlyphDraw.Text(this, title, new Vector2(x, 0), w - x, Tok("hi"), true);
            float y = Ch;
            foreach (var s in _sub)
            {
                GlyphDraw.Text(this, s, new Vector2(x, y), w - x, Tok("dim"));
                y += Ch;
            }
            foreach (var l in _lines)
            {
                if (l.Tone == "Rule")
                {
                    DrawRect(new Rect2(x, y + Ch / 2, w - x, 1), GlyphTheme.Tok("text", 0.08f));
                    y += Ch;
                    continue;
                }
                if (l.Glyph.Length > 0) GlyphDraw.Glyph(this, l.Glyph, new Rect2(0.15f * Cw, y, Cw, Ch), l.Color);
                if (l.Value is { } value)
                {
                    float vw = GlyphDraw.TextWidth(value, true);
                    GlyphDraw.Text(this, l.Text, new Vector2(x, y), w - x - vw - Cw, Tok("dim"));
                    GlyphDraw.Text(this, value, new Vector2(w - vw, y), vw + 2, Tok(l.Tone.ToLowerInvariant()), true);
                }
                else GlyphDraw.Text(this, l.Text, new Vector2(x, y), w - x, Tok(l.Tone.ToLowerInvariant()));
                y += Ch;
            }
            if (_card.Hint.Length > 0)
            {
                DrawRect(new Rect2(0, y + 1, w, 1), GlyphTheme.Tok("text", 0.08f));
                GlyphDraw.Text(this, _card.Hint, new Vector2(0, y), w, Tok("faint"));
            }
        }
    }
}
