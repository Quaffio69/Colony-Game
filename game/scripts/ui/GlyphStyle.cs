using System;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The Glyph UI's visual language for information (docs/ui/GLYPH_UI.md, section 4b): which colour says what, so every
/// window reads the same. All answers are token names (lower case, as <see cref="GlyphTheme.Tok(string)"/> takes them);
/// <see cref="Label"/> turns one into a Label tone variation. Nothing here allocates per call.
/// <list type="bullet">
/// <item>Status: <c>good</c> / <c>warn</c> / <c>bad</c> on a value's scale (<see cref="Level"/>, <see cref="Burden"/>),
/// <c>hi</c> for a plain value, <c>dim</c> for labels and secondary text, <c>faint</c> for nothing / none / disabled.</item>
/// <item>Hues, one per kind of information (a frame's edge and title, a tab): <c>body</c> health and wounds,
/// <c>mind</c> mood and thoughts, <c>kin</c> people and opinions, <c>arms</c> gear and fighting, <c>craft</c> skills and
/// work, <c>lore</c> story, chronicle and faith; <c>accent</c> for the thing's own head.</item>
/// <item>Tiers (skills; anything ranked): untried faint, then dim, good, craft, kin, legend (gold) (<see cref="Tier"/>).</item>
/// <item><c>link</c>: a name that can be clicked to show it (people, places).</item>
/// </list>
/// </summary>
public static class GlyphStyle
{
    // The hues (token names, each in every theme of glyph_themes.json).
    public const string Body = "body", Mind = "mind", Kin = "kin", Arms = "arms", Craft = "craft", Lore = "lore", Link = "link";

    /// <summary>A share where more is better (health, food, rest, mood): bad under a quarter, warn under a half, else good.</summary>
    public static string Level(float v) => v < 0.25f ? "bad" : v < 0.5f ? "warn" : "good";

    /// <summary>A share where more is worse (pain, wear, danger): good under a sixth, warn under 60%, else bad.</summary>
    public static string Burden(float v) => v < 0.15f ? "good" : v < 0.6f ? "warn" : "bad";

    /// <summary>A skill level's tier colour (0..20): untried faint; novice dim; competent good; expert craft; master kin; legendary legend (gold).</summary>
    public static string Tier(int level) => level <= 0 ? "faint" : level <= 4 ? "dim" : level <= 8 ? "good" : level <= 12 ? Craft : level <= 16 ? Kin : "legend";

    /// <summary>An opinion of someone (−100..100): friend good, rival bad, in between dim.</summary>
    public static string Opinion(int op) => op >= 10 ? "good" : op <= -20 ? "bad" : op <= -5 ? "warn" : "dim";

    /// <summary>A token name as a Label tone variation ("bad" → "Bad", "dim" → "Dim", "text" → "Text").</summary>
    public static string Label(string token) => token switch
    {
        "text" => "Text", "dim" => "Dim", "faint" => "Faint", "hi" => "Hi", "accent" => "Accent", "good" => "Good", "warn" => "Warn",
        "bad" => "Bad", "info" => "Info", Link => "Link", Body => "Body", Mind => "Mind", Kin => "Kin", Arms => "Arms", Craft => "Craft",
        Lore => "Lore", "legend" => "Legend",
        _ => "Hi",
    };

    /// <summary>A frame edge in a hue: strong enough to group, quiet enough not to shout.</summary>
    public static Color Edge(string hue) => GlyphTheme.Tok(hue, 0.42f, 0.55f);
    /// <summary>The faint wash inside a frame.</summary>
    public static Color Wash(string hue) => GlyphTheme.Tok(hue, 0.045f, 0.06f);
}

/// <summary>
/// A framed group (docs/ui/GLYPH_UI.md 4b): a rounded box-drawing frame (<c>╭─ TITLE ───╮ … ╰───╯</c>, drawn as lines
/// through the middle of the edge cells) in its hue, its title in the notch of the top edge in the hue, bold, and an
/// optional note at the right of the top edge (a count, a total) in dim; a faint wash of the hue inside. Rows go in
/// <see cref="Body"/>. Frames stack with a small gap between them.
/// </summary>
public partial class GlyphFrame : MarginContainer
{
    private readonly string _title, _hue;
    private string _note;
    private readonly string? _glyph;
    public VBoxContainer Body { get; }

    public GlyphFrame(string title, string hue = "accent", string note = "", string? glyph = null)
    {
        _title = title.ToUpperInvariant(); _hue = hue; _note = note; _glyph = glyph;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Ignore;
        Body = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(Body);
        Margins();
    }
    public GlyphFrame() : this("") { }

    public string Note
    {
        get => _note;
        set { if (_note != value) { _note = value; QueueRedraw(); } }
    }

    private Vector2 _marginsFor;

    /// <summary>Margins in cells (only when the cell changed: setting an override notifies a theme change again).</summary>
    private void Margins()
    {
        float cw = GlyphTheme.Cw, ch = GlyphTheme.Ch;
        if (_marginsFor == GlyphTheme.Cell) return;
        _marginsFor = GlyphTheme.Cell;
        AddThemeConstantOverride("margin_left", (int)MathF.Round(cw * 1.5f));
        AddThemeConstantOverride("margin_right", (int)MathF.Round(cw * 1.25f));
        AddThemeConstantOverride("margin_top", (int)MathF.Round(ch * 1.05f));
        AddThemeConstantOverride("margin_bottom", (int)MathF.Round(ch * 0.45f));
    }

    public override void _Notification(int what)
    {
        if (what == NotificationThemeChanged) { Margins(); QueueRedraw(); }
    }

    public override void _Draw()
    {
        float cw = GlyphTheme.Cw, ch = GlyphTheme.Ch;
        var edge = GlyphStyle.Edge(_hue);
        float x0 = MathF.Round(cw * 0.5f) + 0.5f, x1 = MathF.Round(Size.X - cw * 0.35f) - 0.5f;
        float y0 = MathF.Round(ch * 0.5f) + 0.5f, y1 = MathF.Round(Size.Y - ch * 0.15f) - 0.5f;
        if (x1 - x0 < cw * 4 || y1 - y0 < ch * 0.5f) return;
        float r = MathF.Min(MathF.Round(ch * 0.35f), 7);
        // The wash inside, then the frame.
        DrawStyleBox(GlyphTheme.Box(GlyphStyle.Wash(_hue), r), new Rect2(x0, y0, x1 - x0, y1 - y0));
        // The title in the top edge's notch: "─ ♥ HEALTH ─".
        float tx = x0 + cw * 1.1f;
        float gx = tx;
        if (_glyph != null) tx += cw * 1.5f;
        float tw = GlyphDraw.TextWidth(_title, true);
        float notchL = gx - cw * 0.45f, notchR = tx + tw + cw * 0.45f;
        float nw = _note.Length > 0 ? GlyphDraw.TextWidth(_note) : 0;
        float noteR = x1 - cw * 1.1f, noteL = noteR - nw;
        DrawLine(new Vector2(x0 + r, y0), new Vector2(notchL, y0), edge, 1);
        if (nw > 0 && noteL - cw * 0.45f > notchR)
        {
            DrawLine(new Vector2(notchR, y0), new Vector2(noteL - cw * 0.45f, y0), edge, 1);
            DrawLine(new Vector2(noteR + cw * 0.45f, y0), new Vector2(x1 - r, y0), edge, 1);
            GlyphDraw.Text(this, _note, new Vector2(noteL, 0), nw + 2, GlyphTheme.Tok("dim"));
        }
        else if (notchR < x1 - r) DrawLine(new Vector2(notchR, y0), new Vector2(x1 - r, y0), edge, 1);
        DrawLine(new Vector2(x0, y0 + r), new Vector2(x0, y1 - r), edge, 1);
        DrawLine(new Vector2(x1, y0 + r), new Vector2(x1, y1 - r), edge, 1);
        DrawLine(new Vector2(x0 + r, y1), new Vector2(x1 - r, y1), edge, 1);
        const int seg = 6;
        DrawArc(new Vector2(x0 + r, y0 + r), r, MathF.PI, MathF.PI * 1.5f, seg, edge, 1, true);
        DrawArc(new Vector2(x1 - r, y0 + r), r, MathF.PI * 1.5f, MathF.PI * 2f, seg, edge, 1, true);
        DrawArc(new Vector2(x1 - r, y1 - r), r, 0, MathF.PI * 0.5f, seg, edge, 1, true);
        DrawArc(new Vector2(x0 + r, y1 - r), r, MathF.PI * 0.5f, MathF.PI, seg, edge, 1, true);
        var hue = GlyphTheme.Tok(_hue);
        if (_glyph != null) GlyphDraw.Glyph(this, _glyph, new Rect2(gx, 0, cw, ch), hue);
        GlyphDraw.Text(this, _title, new Vector2(tx, 0), tw + 2, hue, bold: true);
    }
}

/// <summary>
/// A meter on one row, drawn in one control (cheap to rebuild): a glyph chip in its tone, a dim label, a run of small
/// square cells filled in the tone (the rest a faint track) and the value after it, in the tone when it is a warning,
/// else bright: "♥ Health  ■■■■■■■■□□□□ 48/100".
/// </summary>
public partial class GlyphMeter : GlyphControl
{
    private readonly string? _glyph;
    private readonly string _label, _value, _tone;
    private readonly float _fill;
    private readonly int _labelCols, _cells;

    public GlyphMeter(string? glyph, string label, float fill, string value, string tone, int labelCols = 8, int cells = 12)
    {
        _glyph = glyph; _label = label; _fill = Math.Clamp(fill, 0, 1); _value = value; _tone = tone; _labelCols = labelCols; _cells = cells;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Ignore;
    }
    public GlyphMeter() : this(null, "", 0, "", "good") { }

    /// <summary>The value's colour (null: the tone when it warns, else hi).</summary>
    public string? ValueTone { get; init; }
    /// <summary>The label's colour (dim; a skill's name may be bright).</summary>
    public string LabelTone { get; init; } = "dim";

    private float LabelX => _glyph != null ? 2 * Cw : 0;
    private float CellsX => LabelX + _labelCols * Cw;
    public override Vector2 _GetMinimumSize() => new(CellsX + (_cells + 1 + Math.Min(_value.Length, 10)) * Cw, Ch);

    public override void _Draw()
    {
        var tone = Tok(_tone);
        if (_glyph != null) GlyphDraw.Chip(this, _glyph, Vector2.Zero, tone);
        GlyphDraw.Text(this, _label, new Vector2(LabelX, 0), _labelCols * Cw - Cw * 0.5f, Tok(LabelTone));
        int filled = _fill <= 0 ? 0 : Math.Max(1, (int)MathF.Round(_fill * _cells));
        float s = MathF.Round(MathF.Min(Cw * 0.78f, Ch * 0.5f)), y = MathF.Round((Size.Y - s) / 2);
        var track = GlyphTheme.Tok("text", 0.10f, 0.12f);
        for (int i = 0; i < _cells; i++)
        {
            var r = new Rect2(MathF.Round(CellsX + i * Cw + (Cw - s) / 2), y, s, s);
            DrawRect(r, i < filled ? tone : track);
        }
        float vx = CellsX + (_cells + 1) * Cw;
        bool alarm = _tone is "bad" or "warn";
        GlyphDraw.Text(this, _value, new Vector2(vx, 0), MathF.Max(Cw, Size.X - vx), ValueTone != null ? Tok(ValueTone) : alarm ? tone : Tok("hi"), bold: alarm);
    }
}

/// <summary>
/// A call-out line for what needs seeing to: a glyph and a sentence on a wash of its tone with a bar of the tone down
/// its left edge (bad and warn notes stand apart from the facts; faint hints stay plain). The text wraps.
/// </summary>
public partial class GlyphCallout : MarginContainer
{
    private readonly string _tone;
    private readonly bool _plain;

    public GlyphCallout(string glyph, string text, string tone)
    {
        _tone = tone.ToLowerInvariant();
        _plain = _tone is "faint" or "dim" or "text";
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Ignore;
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        row.AddChild(new GlyphChip(glyph, _tone) { SizeFlagsVertical = SizeFlags.ShrinkBegin });
        row.AddChild(G.Para(text, GlyphStyle.Label(_tone)));
        AddChild(row);
        Margins();
    }
    public GlyphCallout() : this("•", "", "dim") { }

    private Vector2 _marginsFor;

    private void Margins()
    {
        if (_marginsFor == GlyphTheme.Cell) return; // (an override notifies a theme change again)
        _marginsFor = GlyphTheme.Cell;
        int pad = _plain ? 0 : (int)MathF.Round(GlyphTheme.Cw * 0.5f);
        AddThemeConstantOverride("margin_left", pad);
        AddThemeConstantOverride("margin_right", pad);
        AddThemeConstantOverride("margin_top", _plain ? 0 : 2);
        AddThemeConstantOverride("margin_bottom", _plain ? 0 : 2);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationThemeChanged) { Margins(); QueueRedraw(); }
    }

    public override void _Draw()
    {
        if (_plain) return;
        var box = new Rect2(0, 1, Size.X, Size.Y - 2); // a pixel apart from the next one
        DrawStyleBox(GlyphTheme.Box(GlyphTheme.Tok(_tone, 0.09f, 0.10f), 4), box);
        DrawRect(new Rect2(0, 3, 2, Size.Y - 6), GlyphTheme.Tok(_tone, 0.85f));
    }
}

/// <summary>
/// A table's column heads: each label faint, upper case, in its column (widths in cells; 0 = the rest), over a hairline
/// rule, so the rows under it line up with something.
/// </summary>
public partial class GlyphTableHead : GlyphControl
{
    private readonly (string Label, int Cols)[] _cols;
    private readonly float _indent;

    /// <param name="indent">Cells before the first column (a chip's room).</param>
    public GlyphTableHead(float indent, params (string Label, int Cols)[] cols)
    {
        _cols = cols; _indent = indent;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Ignore;
    }
    public GlyphTableHead() : this(0) { }

    public override Vector2 _GetMinimumSize()
    {
        float w = _indent;
        foreach (var (l, c) in _cols) w += c > 0 ? c + 1 : l.Length + 1;
        return new Vector2(w * Cw, Ch);
    }

    public override void _Draw()
    {
        float x = _indent * Cw;
        var faint = Tok("dim");
        foreach (var (l, c) in _cols)
        {
            float w = c > 0 ? c * Cw : Size.X - x;
            GlyphDraw.Text(this, l.ToUpperInvariant(), new Vector2(x, 0), w, faint);
            x += w + Cw;
        }
        float y = MathF.Round(Size.Y - 1) - 0.5f;
        DrawLine(new Vector2(0, y), new Vector2(Size.X, y), GlyphTheme.Tok("text", 0.12f, 0.18f), 1);
    }
}
