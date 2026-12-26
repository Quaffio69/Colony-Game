using System;
using System.Collections.Generic;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// An ASCII bookcase (a library's shelves, a gallery's walls, a mead hall's songbook): a double-lined frame with a plank
/// over every shelf of slots, each slot a book spine, a framed picture or a note, or a faint dot while empty. Hovering a
/// slot shows its tip at the cursor (a first line ending in '\n' is the title); clicking a filled one calls back.
/// Built fresh by windows that rebuild (it holds its tip through a rebuild: <see cref="GlyphWindow.HoldsTip"/>).
/// </summary>
public partial class GlyphShelf : GlyphControl
{
    public enum Look : byte { Book, Picture, Note }

    /// <summary>A filled slot: how it looks, its colour, its band (gilt for a great moment; null for none), how tall
    /// (0..1), its tip, and what a click does.</summary>
    public sealed record Item(Look Look, Color Color, Color? Band, float Height, string Tip, Action? Clicked = null);

    /// <summary>Cell rows a shelf takes: a plank, then two rows of books.</summary>
    private const int Band = 3;

    private readonly IReadOnlyList<Item> _items;
    private readonly int _slots, _perRow;
    private int _hover = -1;

    public GlyphShelf(IReadOnlyList<Item> items, int slots, int perRow = 16)
    {
        _items = items;
        _slots = Math.Max(slots, items.Count);
        _perRow = Math.Max(4, perRow);
        MouseFilter = MouseFilterEnum.Stop;
        SetMeta(GlyphWindow.HoldsTip, true);
        MouseExited += () =>
        {
            _hover = -1;
            GlyphStatus.Tip = null;
            QueueRedraw();
        };
    }
    public GlyphShelf() : this([], 0) { }

    private int Rows => Math.Max(1, (_slots + _perRow - 1) / _perRow);
    private int Cols => Math.Min(_perRow, Math.Max(1, _slots));

    public override Vector2 _GetMinimumSize() => new((Cols + 2) * Cw, (Band * Rows + 1) * Ch);

    /// <summary>The slot under a point, or -1.</summary>
    private int At(Vector2 p)
    {
        int col = (int)MathF.Floor(p.X / Cw) - 1, row = (int)MathF.Floor(p.Y / Ch);
        if (col < 0 || col >= Cols || row % Band == 0 || row >= Band * Rows) return -1;
        int i = row / Band * _perRow + col;
        return i < _slots ? i : -1;
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseMotion m)
        {
            int h = At(m.Position);
            if (h != _hover)
            {
                _hover = h;
                GlyphStatus.Tip = h >= 0 && h < _items.Count ? _items[h].Tip : h >= 0 ? "An empty place, waiting" : null;
                MouseDefaultCursorShape = h >= 0 && h < _items.Count && _items[h].Clicked != null ? CursorShape.PointingHand : CursorShape.Arrow;
                QueueRedraw();
            }
        }
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } b && At(b.Position) is >= 0 and var i && i < _items.Count && _items[i].Clicked is { } click)
        {
            AcceptEvent();
            Audio.Sfx.Click();
            click();
        }
    }

    public override void _Draw()
    {
        Color frame = Tok("wood"), faint = Tok("faint");
        int cols = Cols, rows = Rows;
        void Put(string glyph, int cx, int cy, Color c) => GlyphDraw.Glyph(this, glyph, new Rect2(cx * Cw, cy * Ch, Cw, Ch), c);
        // The case: a double frame, a plank over each shelf, the sides between.
        for (int r = 0; r <= rows; r++)
        {
            int y = Band * r;
            Put(r == 0 ? "╔" : r == rows ? "╚" : "╠", 0, y, frame);
            Put(r == 0 ? "╗" : r == rows ? "╝" : "╣", cols + 1, y, frame);
            for (int x = 1; x <= cols; x++) Put("═", x, y, frame);
            if (r == rows) break;
            for (int k = 1; k < Band; k++)
            {
                Put("║", 0, y + k, frame);
                Put("║", cols + 1, y + k, frame);
            }
        }
        // The slots: each a column one cell wide and a shelf's books tall.
        for (int i = 0; i < _slots; i++)
        {
            int col = i % _perRow + 1, top = Band * (i / _perRow) + 1;
            var cell = new Rect2(col * Cw, top * Ch, Cw, (Band - 1) * Ch);
            if (i == _hover) GlyphDraw.Round(this, cell.Grow(-1), GlyphTheme.Tok("text", 0.12f), 2);
            if (i >= _items.Count)
            {
                Put("·", col, top + Band - 2, faint);
                continue;
            }
            var it = _items[i];
            switch (it.Look)
            {
                case Look.Book:
                {
                    float w = MathF.Max(3, MathF.Round(Cw * 0.7f)), h = MathF.Round(cell.Size.Y * Math.Clamp(it.Height, 0.45f, 0.94f));
                    var spine = new Rect2(cell.Position.X + MathF.Round((Cw - w) / 2), cell.End.Y - h, w, h);
                    DrawRect(spine, it.Color);
                    DrawRect(new Rect2(spine.Position, new Vector2(1, h)), it.Color.Lightened(0.3f)); // its lit edge
                    DrawRect(new Rect2(spine.End.X - 1, spine.Position.Y, 1, h), it.Color.Darkened(0.35f)); // and its shade
                    float line = MathF.Max(1, MathF.Round(Ch * 0.08f));
                    if (it.Band is { } band)
                    {
                        DrawRect(new Rect2(spine.Position.X, spine.Position.Y + MathF.Round(h * 0.16f), w, line), band);
                        DrawRect(new Rect2(spine.Position.X, spine.End.Y - MathF.Round(h * 0.16f) - line, w, line), band);
                    }
                    // A label on the spine.
                    DrawRect(new Rect2(spine.Position.X + MathF.Round(w * 0.25f), spine.Position.Y + MathF.Round(h * 0.38f), MathF.Max(1, MathF.Round(w * 0.5f)), MathF.Round(h * 0.18f)), it.Color.Lightened(0.45f) with { A = 0.7f });
                    break;
                }
                case Look.Picture:
                {
                    float w = MathF.Round(Cw * 0.9f), h = MathF.Round(cell.Size.Y * 0.62f);
                    var pic = new Rect2(cell.Position.X + MathF.Round((Cw - w) / 2), cell.Position.Y + MathF.Round((cell.Size.Y - h) / 2), w, h);
                    DrawRect(pic, it.Band ?? frame);
                    float b = MathF.Max(1, MathF.Round(w * 0.16f));
                    var inner = pic.Grow(-b);
                    DrawRect(inner, it.Color.Darkened(0.3f));
                    DrawRect(new Rect2(inner.Position.X, inner.Position.Y + inner.Size.Y * 0.55f, inner.Size.X, inner.Size.Y * 0.45f), it.Color); // a horizon
                    break;
                }
                default:
                    Put("♫", col, top + Band - 2, it.Color);
                    if (it.Band is { } gilt) Put("·", col, top, gilt);
                    break;
            }
        }
    }
}
