using System;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The title screen's dressing, over a live world (a fresh little world the camera drifts across, its colonists going
/// about their day): a shade from the left so the words read, the name carved in big glyph blocks that catch a glint
/// now and then, a column of entries (mouse or Up/Down and Enter, the chosen one marked ►, what it does written under
/// the column), the version, and a tip that changes every few seconds. The pages behind the entries (New colony, Load,
/// Multiplayer, Settings) open in the main menu's glass panel beside the column.
/// </summary>
public partial class TitleScreen : Control
{
    public sealed record Entry(string Text, string? Sub, string About, Action Pick, bool Disabled = false);

    private readonly TextureRect _shade = new(), _floor = new();
    private readonly Logo _logo = new();
    private readonly Label _tagline = new(), _version = new(), _tip = new(), _about = new();
    private readonly VBoxContainer _column = new();
    private readonly PanelContainer _tipBox = new() { MouseFilter = MouseFilterEnum.Ignore };
    private Entry[] _entries = [];
    private int _chosen;
    private double _tipFor;
    private int _tipAt = -1;
    private bool _columnShown = true;

    /// <summary>The right edge of the column (where the pages' panel goes).</summary>
    public float ColumnRight => _column.Position.X + 32 * GlyphTheme.Cw;
    /// <summary>The right edge of the name.</summary>
    public float LogoRight => _logo.Position.X + _logo.Extent.X;
    /// <summary>The bottom of the tagline under the name.</summary>
    public float LogoBottom => _tagline.Position.Y + GlyphTheme.Ch;

    /// <summary>Marks the entry whose page is open (by its name).</summary>
    public void Mark(string text)
    {
        int k = Array.FindIndex(_entries, e => e.Text == text);
        if (k >= 0) Choose(k);
    }

    public TitleScreen()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        foreach (var t in new[] { _shade, _floor })
        {
            t.SetAnchorsPreset(LayoutPreset.FullRect);
            t.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
            t.StretchMode = TextureRect.StretchModeEnum.Scale;
            t.MouseFilter = MouseFilterEnum.Ignore;
            AddChild(t);
        }
        AddChild(_logo);
        _tip.MouseFilter = MouseFilterEnum.Ignore;
        _tipBox.AddChild(_tip);
        AddChild(_tipBox);
        foreach (var l in new[] { _tagline, _version, _about })
        {
            l.MouseFilter = MouseFilterEnum.Ignore;
            AddChild(l);
        }
        _about.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _tip.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _column.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(_column);
    }

    /// <summary>Fills the column. <paramref name="shown"/> false: a page that wants the screen (making the world, loading) has it.</summary>
    public void Set(Entry[] entries, bool shown)
    {
        _entries = entries;
        _columnShown = shown;
        _chosen = Math.Clamp(_chosen, 0, Math.Max(0, entries.Length - 1));
        while (_chosen < entries.Length - 1 && entries[_chosen].Disabled) _chosen++;
        Restyle();
    }

    private void Restyle()
    {
        var bg = GlyphTheme.Tok("bg");
        // Dark at the left where the words are, clearing to the world by the middle; a little at the foot for the tip.
        _shade.Texture = Gradient(new Vector2(1, 0), (0, bg with { A = 0.94f }), (0.28f, bg with { A = 0.78f }), (0.62f, bg with { A = 0.12f }), (1, bg with { A = 0 }));
        _floor.Texture = Gradient(new Vector2(0, 1), (0.7f, bg with { A = 0 }), (1, bg with { A = 0.55f }));
        float cw = GlyphTheme.Cw, ch = GlyphTheme.Ch;
        int fs = GlyphTheme.FontSize;

        _logo.Visible = _tagline.Visible = _column.Visible = _about.Visible = _columnShown;
        Style(_tagline, "dig deep · build big · grow a people", "Dim", fs);
        Style(_version, $"v{GameInfo.Version}", "Faint", fs);
        Style(_about, "", "Dim", fs);
        var pill = new StyleBoxFlat { BgColor = bg with { A = 0.8f }, ContentMarginLeft = cw, ContentMarginRight = cw, ContentMarginTop = ch * 0.3f, ContentMarginBottom = ch * 0.3f };
        pill.SetCornerRadiusAll((int)(ch * 0.45f));
        _tipBox.AddThemeStyleboxOverride("panel", pill);

        G.Clear(_column);
        for (int i = 0; i < _entries.Length; i++)
        {
            int k = i;
            var row = new Row(this, k, _entries[k]);
            row.MouseEntered += () => { if (!_entries[k].Disabled) Choose(k); };
            _column.AddChild(row);
        }
        _column.AddThemeConstantOverride("separation", (int)(ch * 0.25f));
        Choose(_chosen);
        Callable.From(Place).CallDeferred();
    }

    private static void Style(Label l, string text, string variation, int size)
    {
        if (text.Length > 0) l.Text = text;
        l.ThemeTypeVariation = variation;
        l.AddThemeFontSizeOverride("font_size", size);
    }

    private static GradientTexture2D Gradient(Vector2 to, params (float At, Color Color)[] stops)
    {
        var g = new Gradient();
        g.Offsets = Array.ConvertAll(stops, s => s.At);
        g.Colors = Array.ConvertAll(stops, s => s.Color);
        return new GradientTexture2D { Gradient = g, FillFrom = Vector2.Zero, FillTo = to, Width = 256, Height = 256 };
    }

    /// <summary>Lays the pieces out on the cell grid: the name high on the left, the column under it, the foot lines.</summary>
    private void Place()
    {
        if (!IsInsideTree()) return;
        float cw = GlyphTheme.Cw, ch = GlyphTheme.Ch;
        var size = GetViewportRect().Size;
        float left = Mathf.Round(Mathf.Clamp(size.X * 0.05f, 3 * cw, 10 * cw) / cw) * cw;
        float pixel = Mathf.Clamp(Mathf.Floor(Mathf.Min(size.X * 0.42f / Logo.Columns, size.Y * 0.16f / Logo.Rows)), 6, 22);
        _logo.Pixel = pixel;
        _logo.Position = new Vector2(left, Mathf.Round(size.Y * 0.09f));
        _logo.Size = _logo.Extent;
        _tagline.Position = new Vector2(left + pixel * 0.2f, _logo.Position.Y + _logo.Extent.Y + ch * 0.6f);
        _tagline.Size = new Vector2(_logo.Extent.X, ch);
        float top = Mathf.Max(_tagline.Position.Y + ch * 3f, size.Y * 0.40f);
        _column.Position = new Vector2(left, top);
        _column.Size = new Vector2(32 * cw, 0);
        var col = _column.GetCombinedMinimumSize();
        _about.Position = new Vector2(left, top + col.Y + ch * 1.2f);
        _about.Size = new Vector2(34 * cw, 3 * ch);
        _version.Position = new Vector2(left, size.Y - ch * 2f);
        _version.Size = new Vector2(20 * cw, ch);
        PlaceTip();
    }

    /// <summary>The tip in its dark pill at the foot, right.</summary>
    private void PlaceTip()
    {
        if (!IsInsideTree()) return;
        var screen = GetViewportRect().Size;
        var s = _tipBox.GetCombinedMinimumSize();
        _tipBox.Size = s;
        _tipBox.Position = new Vector2(screen.X - s.X - 2 * GlyphTheme.Cw, screen.Y - s.Y - 1.2f * GlyphTheme.Ch).Floor();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized) Callable.From(Place).CallDeferred();
    }

    private void Choose(int k)
    {
        if (_entries.Length == 0) return;
        _chosen = k;
        for (int i = 0; i < _column.GetChildCount(); i++)
            if (_column.GetChild(i) is Row r) r.Chosen = i == k;
        _about.Text = _entries[k].About;
    }

    private void Step(int by)
    {
        if (_entries.Length == 0) return;
        int k = _chosen;
        for (int n = 0; n < _entries.Length; n++)
        {
            k = (k + by + _entries.Length) % _entries.Length;
            if (!_entries[k].Disabled) break;
        }
        Choose(k);
    }

    public override void _Input(InputEvent e)
    {
        if (!IsVisibleInTree() || !_columnShown || _entries.Length == 0) return;
        if (GetViewport().GuiGetFocusOwner() is LineEdit) return;
        if (e is not InputEventKey { Pressed: true } k) return;
        switch (k.Keycode)
        {
            case Key.Up or Key.W: Step(-1); break;
            case Key.Down or Key.S: Step(1); break;
            case Key.Enter or Key.KpEnter or Key.Space when !k.Echo:
                if (!_entries[_chosen].Disabled) _entries[_chosen].Pick();
                break;
            default: return;
        }
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        if ((_tipFor -= delta) <= 0)
        {
            _tipFor = 9;
            _tipAt = _tipAt < 0 ? (int)(Time.GetTicksUsec() % (ulong)Tips.Length) : (_tipAt + 1) % Tips.Length;
            string tip = "Tip · " + Tips[_tipAt];
            Style(_tip, tip, "Dim", GlyphTheme.FontSize);
            float wide = GlyphTheme.Regular.GetStringSize(tip, HorizontalAlignment.Left, -1, GlyphTheme.FontSize).X + 4;
            _tip.CustomMinimumSize = new Vector2(Mathf.Min(wide, 52 * GlyphTheme.Cw), 0);
            _tipBox.Size = Vector2.Zero;
            Callable.From(PlaceTip).CallDeferred();
        }
        // The tip fades in and out with each change.
        float t = (float)_tipFor;
        _tipBox.Modulate = Colors.White with { A = Mathf.Clamp(Mathf.Min(9 - t, t) / 0.6f, 0, 1) };
    }

    /// <summary>Hints that are true of the game, shown one at a time at the foot of the title screen.</summary>
    private static readonly string[] Tips =
    [
        "A bench can run several recipes: click their cards, and the ‹ › on each card sets its share of the work.",
        "\"Keep in store\" stops a recipe once the colony holds enough of what it makes.",
        "A farm field can be told to harvest a crop only until the colony holds enough; the rest stays standing.",
        "Felled woods grow back, slowly, where trees stood when the world was made.",
        "Colonists are few and hard to replace; folk are many. Send folk where it is dangerous.",
        "A workshop that has proven itself can be chartered as a guild: folk crews take over its benches.",
        "Halls rise through tiers as their folk are fed and supplied, and grow into hamlets of little houses.",
        "Monuments are workshops too: keep their stores stocked to raise their rank and buy perks.",
        "Space pauses, Home looks at the colony, Esc opens the menu.",
        "The game saves itself every second day; F5 quicksaves and F9 loads the newest save.",
        "Caravans trade with any site, and a people can be courted with gifts and pacts.",
        "G drafts everyone for squad orders; Shift+G stands them down.",
        "Dig into the mountain for room: rock is shelter that no one has to build.",
        "Every save is the world's seed and the orders given, so even a long game's save stays small.",
    ];

    /// <summary>One entry of the column: its name large, a line under it (Continue: which game), ► when chosen.</summary>
    private sealed partial class Row : Control
    {
        private readonly TitleScreen _title;
        private readonly int _index;
        private readonly Entry _entry;
        private bool _chosen, _hover;
        private float _slide;

        public bool Chosen { get => _chosen; set { _chosen = value; QueueRedraw(); } }

        public Row(TitleScreen title, int index, Entry entry)
        {
            _title = title;
            _index = index;
            _entry = entry;
            MouseFilter = MouseFilterEnum.Stop;
            MouseDefaultCursorShape = entry.Disabled ? CursorShape.Arrow : CursorShape.PointingHand;
            float ch = GlyphTheme.Ch;
            CustomMinimumSize = new Vector2(32 * GlyphTheme.Cw, ch * (entry.Sub != null ? 2.6f : 1.7f));
            MouseEntered += () => { _hover = true; QueueRedraw(); };
            MouseExited += () => { _hover = false; QueueRedraw(); };
        }

        public override void _Process(double delta)
        {
            float to = _chosen && !_entry.Disabled ? 1 : 0;
            if (Mathf.IsEqualApprox(_slide, to)) return;
            _slide = Mathf.MoveToward(_slide, to, (float)delta * 7f);
            QueueRedraw();
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } && !_entry.Disabled)
            {
                AcceptEvent();
                Audio.Sfx.Click();
                _entry.Pick();
            }
        }

        public override void _Draw()
        {
            Font font = GlyphTheme.Bold, small = GlyphTheme.Regular;
            int big = (int)(GlyphTheme.FontSize * 1.55f);
            float cw = GlyphTheme.Cw, ch = GlyphTheme.Ch;
            var accent = GlyphTheme.Tok("accent");
            var text = _entry.Disabled ? GlyphTheme.Tok("faint") : _chosen ? GlyphTheme.Tok("hi") : GlyphTheme.Tok("text");
            float baseline = ch * 1.15f;
            float x = 2.4f * cw * _slide;
            if (_slide > 0.01f)
            {
                // The mark and a faint bar behind the chosen entry, sliding in.
                DrawRect(new Rect2(0, ch * 0.1f, Size.X * _slide, Size.Y - ch * 0.2f), accent with { A = 0.07f * _slide });
                DrawRect(new Rect2(0, ch * 0.1f, 2, Size.Y - ch * 0.2f), accent with { A = _slide });
                GlyphDraw.Text(this, "►", new Vector2(cw * 0.6f, baseline - ch * 0.75f), cw * 1.5f, accent with { A = _slide }, true);
            }
            DrawString(font, new Vector2(x + cw * 0.6f, baseline), _entry.Text, HorizontalAlignment.Left, -1, big, text);
            if (_entry.Sub is { } sub)
                DrawString(small, new Vector2(x + cw * 0.7f, baseline + ch * 1.05f), sub, HorizontalAlignment.Left, Size.X - x - cw, GlyphTheme.FontSize,
                    GlyphTheme.Tok(_entry.Disabled ? "faint" : "dim"));
        }
    }

    /// <summary>
    /// The name in big blocks cut from the glyph grid: each lit cell of a 5x7 letter drawn as a stone block with a lit top
    /// edge and its depth showing below and to the right, in the theme's accent. Every few seconds a glint runs across.
    /// </summary>
    private sealed partial class Logo : Control
    {
        private const string Word = "COLONY";
        public const int Columns = 6 * 6 - 1, Rows = 7;
        public float Pixel { get; set; } = 12;
        public Vector2 Extent => new(Columns * Pixel + Pixel * 0.5f, Rows * Pixel + Pixel * 0.5f);
        private double _time;

        private static readonly System.Collections.Generic.Dictionary<char, string[]> Letters = new()
        {
            ['C'] = [".###.", "#...#", "#....", "#....", "#....", "#...#", ".###."],
            ['O'] = [".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###."],
            ['L'] = ["#....", "#....", "#....", "#....", "#....", "#....", "#####"],
            ['N'] = ["#...#", "##..#", "#.#.#", "#.#.#", "#..##", "#...#", "#...#"],
            ['Y'] = ["#...#", "#...#", ".#.#.", "..#..", "..#..", "..#..", "..#.."],
        };

        public Logo() => MouseFilter = MouseFilterEnum.Ignore;

        public override void _Process(double delta)
        {
            _time += delta;
            QueueRedraw();
        }

        public override void _Draw()
        {
            var accent = GlyphTheme.Tok("accent");
            var deep = accent.Darkened(0.62f);
            var lit = accent.Lightened(0.35f);
            float p = Pixel, gap = Mathf.Max(1, Mathf.Round(p * 0.1f)), depth = Mathf.Max(2, Mathf.Round(p * 0.28f));
            // A glint every 7 s: a bright band sweeping left to right over a second.
            double cycle = _time % 7.0;
            float sweep = cycle < 1.2 ? (float)(cycle / 1.2) * (Columns + 14) - 7 : -100;
            for (int pass = 0; pass < 2; pass++)
                for (int l = 0; l < Word.Length; l++)
                {
                    var rows = Letters[Word[l]];
                    for (int j = 0; j < Rows; j++)
                    for (int i = 0; i < 5; i++)
                    {
                        if (rows[j][i] != '#') continue;
                        int col = l * 6 + i;
                        var r = new Rect2(col * p, j * p, p - gap, p - gap);
                        if (pass == 0) { DrawRect(new Rect2(r.Position + new Vector2(depth * 0.6f, depth), r.Size), deep); continue; }
                        float glint = Mathf.Clamp(1 - Mathf.Abs(col + j * 0.5f - sweep) / 2.5f, 0, 1);
                        DrawRect(r, accent.Lerp(Colors.White, glint * 0.55f));
                        DrawRect(new Rect2(r.Position, new Vector2(r.Size.X, Mathf.Max(1, Mathf.Round(p * 0.14f)))), lit.Lerp(Colors.White, glint * 0.6f));
                    }
                }
        }
    }
}
