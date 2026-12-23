using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core.Industry;
using Colony.Core.Items;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The production tree (Stats, F11): every good from raw resource to wonder, each with its ASCII portrait, read top to
/// bottom: a band per tier (raw at the top), its goods in centred rows, each band ordered by where its inputs read, so
/// the player scrolls down to the finer goods. The good under the mouse shows threads to its inputs (accent) and its uses
/// (info); it (else the one clicked) lights its whole chain and dims the rest. No threads otherwise. Drag to pan, wheel
/// to scroll. The strip along the bottom tells the clicked good's story:
/// what it is, where it's made and by whom, its recipe and rates, what uses it, how many the colony holds.
/// </summary>
public partial class ProductionWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private ScrollContainer _pane = null!;
    private TreeCanvas _canvas = null!;
    private HBoxContainer _strip = null!;
    private ItemType? _selected;
    private string _stripKey = "";

    public ProductionWindow(GameUi ui) : base("production", "Production", "♣", "good", "F11")
    {
        _ui = ui;
        MinCols = 56;
        MinRows = 20;
        Default = new WindowState { X = 3, Y = 2, W = 118, H = 44 };
    }
    public ProductionWindow() : this(null!) { }

    public GameUi Ui => _ui;

    protected override void Build()
    {
        var hint = new HBoxContainer();
        hint.AddChild(G.Text("Point at a good: its ", "Faint"));
        hint.AddChild(G.Text("inputs", "Accent"));
        hint.AddChild(G.Text(" and ", "Faint"));
        hint.AddChild(G.Text("uses", "Info"));
        hint.AddChild(G.Text(" light up · click keeps it · drag to pan", "Faint"));
        foreach (var c in hint.GetChildren()) if (c is Label l) l.ClipText = false;
        var clip = new Control { ClipContents = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, GlyphTheme.Ch) };
        clip.AddChild(hint);
        var row = new HBoxContainer();
        row.AddChild(clip);
        row.AddChild(G.Text(" ● ", "Good"));
        row.AddChild(G.Text("made now  ", "Faint"));
        Header.AddChild(row);
        Header.AddChild(G.Gap(0.3f));

        _pane = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = GlyphTheme.Cells(40, 8),
        };
        _canvas = new TreeCanvas(this);
        _pane.AddChild(_canvas);
        Content.AddChild(_pane);

        Footer.AddChild(G.Gap(0.3f));
        _strip = new HBoxContainer { CustomMinimumSize = new Vector2(0, GlyphTheme.Ch * 7) };
        _strip.AddThemeConstantOverride("separation", (int)(GlyphTheme.Cw * 2));
        Footer.AddChild(_strip);
        _stripKey = "";
        Callable.From(FitPane).CallDeferred();
        if (_selected is { } s) Callable.From(() => Select(s, scroll: true)).CallDeferred();
    }

    /// <summary>The tree fills the body: the window's own scroll stays put and the pane scrolls both ways.</summary>
    private void FitPane()
    {
        if (_pane == null || !IsInstanceValid(_pane)) return;
        float h = MathF.Max(GlyphTheme.Ch * 6, Scroll.Size.Y - 2);
        if (MathF.Abs(_pane.CustomMinimumSize.Y - h) > 1) _pane.CustomMinimumSize = new Vector2(GlyphTheme.Cw * 40, h);
    }

    public override void Tick()
    {
        FitPane();
        _canvas?.Refresh();
        Strip();
    }

    /// <summary>Opens the window on a good (from Inspect's workshop cards).</summary>
    public void ShowItem(ItemType item)
    {
        _selected = item;
        if (!IsShown) Manager.Open(this);
        Callable.From(() => Select(item, scroll: true)).CallDeferred();
    }

    /// <summary>Shows a good as if the mouse were on it (dev: --tree-hover, for screenshots).</summary>
    public void HoverItem(ItemType item) => Callable.From(() => _canvas?.HoverItem(item)).CallDeferred();

    internal ItemType? Selected => _selected;

    internal void Select(ItemType? item, bool scroll = false)
    {
        _selected = item;
        _canvas?.Focus(item, scroll);
        _stripKey = "";
        Strip();
    }

    // ---- The strip: the selected good's story ---------------------------------------------------------------------

    private void Strip()
    {
        if (_strip == null) return;
        var totals = _ui.Totals;
        int held = _selected is { } sel && sel.Index < totals.Length ? totals[sel.Index] : -1;
        string key = $"{_selected?.Index}|{held}|{_canvas?.MakingKey}";
        if (key == _stripKey) return;
        _stripKey = key;
        G.Clear(_strip);
        if (_selected is not { } item)
        {
            var empty = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            empty.AddChild(G.Gap(1.5f));
            empty.AddChild(Clip(G.Text("Click a good to see how it is made, by whom, how fast, and what it goes into.", "Faint")));
            _strip.AddChild(empty);
            return;
        }
        var d = item.Def;
        var recipe = Catalog.RecipeFor(item);
        float side = GlyphTheme.Ch * 7;
        _strip.AddChild(new TexIcon(item, animate: true) { CustomMinimumSize = new Vector2(side, side) });

        var about = Column(30);
        about.AddChild(Clip(G.Text(d.Kind == ItemKind.Education ? $"{item.Name} (schooling)" : item.Name, "Hi", bold: true)));
        about.AddChild(Clip(G.Text(d.IsRaw ? $"Raw resource · {Category(d.Category)}" : $"Tier {d.Tier} · {Category(d.Category)}", "Faint")));
        about.AddChild(G.Gap(0.3f));
        if (recipe != null)
        {
            about.AddChild(Line("□", "furn", $"{recipe.Workshop.Name} · {recipe.Station.Name}", "Dim"));
            about.AddChild(Line("☺", "info", recipe.Education == 0 ? "Anyone can make it" : $"{Catalog.EducationName(recipe.Education)}s or better", "Dim"));
        }
        else about.AddChild(Line("▼", "ore", Source(d) ?? "Found in the world", "Dim"));
        bool making = _canvas?.MakingNow(item) == true;
        about.AddChild(Line("≡", "good", d.Kind is ItemKind.Good ? $"{Math.Max(0, held)} in store{(making ? " · being made" : "")}" : making ? "being made" : "not made yet", making ? "Good" : "Dim"));
        _strip.AddChild(about);

        var how = Column(30);
        how.AddChild(Clip(G.Text(recipe != null ? "RECIPE" : "WHERE FROM", "Faint", bold: true)));
        if (recipe != null)
        {
            foreach (var input in recipe.Inputs) how.AddChild(Link(input.Item, $"{input.Count} {input.Item.Name.ToLowerInvariant()}"));
            string outs = d.Kind == ItemKind.Education ? $"promotes a colonist to {item.Name}" : $"→ {recipe.OutCount} {item.Name.ToLowerInvariant()}";
            how.AddChild(Clip(G.Text(outs, "Accent")));
            double small = RecipeCard.PerMinute(recipe, 1), grand = RecipeCard.PerMinute(recipe, PartInfo.MaxSize);
            var rate = Clip(G.Text($"{RecipeCard.Rate(small)} small · {RecipeCard.Rate(grand)} grand", "Faint"));
            rate.WithTip($"Rates\nOne machine at a plain room's rate: the smallest {recipe.Station.Name.ToLowerInvariant()} makes {RecipeCard.Rate(small)}, the grandest {RecipeCard.Rate(grand)} (bigger machines take bigger batches for less labour a unit). Tools, lanterns and monuments raise a room's rate.");
            how.AddChild(rate);
        }
        else if (Source(d) is { } src) foreach (var line in GlyphDraw.Wrap(d.Source!, 30).Take(4)) how.AddChild(Clip(G.Text(line, "Dim")));
        _strip.AddChild(how);

        var uses = Column(30);
        uses.AddChild(Clip(G.Text("GOES INTO", "Faint", bold: true)));
        var into = _canvas?.UsesOf(item) ?? [];
        foreach (var o in into.Take(4)) uses.AddChild(Link(o, o.Name));
        if (into.Count > 4) uses.AddChild(Clip(G.Text($"and {into.Count - 4} more", "Faint")));
        var ends = d.Uses.Where(u => !u.StartsWith("need:", StringComparison.Ordinal)).Take(Math.Max(0, 5 - Math.Min(4, into.Count) - (into.Count > 4 ? 1 : 0))).ToList();
        if (d.Need is { } need) uses.AddChild(Line("♥", "bad", $"meets the need for {need}", "Dim"));
        foreach (var u in ends) uses.AddChild(Line("•", "dim", u, "Dim"));
        if (into.Count == 0 && ends.Count == 0 && d.Need == null) uses.AddChild(Clip(G.Text(d.Kind == ItemKind.Education ? "the colonist it schools" : "nothing else: an end product", "Dim")));
        _strip.AddChild(uses);
    }

    private static VBoxContainer Column(int cols)
    {
        var v = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(GlyphTheme.Cw * 8, 0), ClipContents = true };
        v.AddThemeConstantOverride("separation", 0);
        v.SetMeta("cols", cols);
        return v;
    }

    private static Label Clip(Label l)
    {
        l.ClipText = true;
        l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        return l;
    }

    private static Control Line(string glyph, string tone, string text, string textTone)
    {
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", 0);
        h.AddChild(new GlyphChip(glyph, tone));
        h.AddChild(Clip(G.Text(" " + text, textTone)));
        return h;
    }

    /// <summary>A good named in the strip: its glyph in its colour, and a click goes to it in the tree.</summary>
    private Control Link(ItemType item, string text)
    {
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", 0);
        h.AddChild(new GlyphChip(ItemLook.Glyph(item), ItemLook.Color(item)));
        var b = new Button
        {
            Text = " " + text, Flat = true, FocusMode = FocusModeEnum.None, ClipText = true, Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseDefaultCursorShape = CursorShape.PointingHand,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };
        b.ThemeTypeVariation = "Ghost";
        b.Pressed += () => Callable.From(() => Select(item, scroll: true)).CallDeferred();
        b.WithTip($"{item.Name}\nShow it in the tree.");
        h.AddChild(b);
        return h;
    }

    private static string? Source(ItemDef d)
    {
        if (string.IsNullOrEmpty(d.Source)) return null;
        string s = d.Source!;
        int cut = s.IndexOfAny([',', '(']);
        return (cut > 0 ? s[..cut] : s).Trim();
    }

    public static string Category(string id) => id switch
    {
        "raw" => "raw resources", "material" => "building materials", "metal" => "metallurgy", "provision" => "food & drink",
        "textile" => "textiles & clothing", "component" => "components", "arcane" => "alchemy & the arcane", "mechanism" => "mechanisms",
        "home" => "home fixtures", "culture" => "fine goods & art", "knowledge" => "knowledge & learning", "military" => "arms & armour",
        "machine" => "heavy machinery", "wonder" => "wonders", _ => id,
    };

    // ---- The tree -------------------------------------------------------------------------------------------------

    /// <summary>The tree drawn on one canvas, top to bottom: a band per tier (raw at the top), its goods in centred rows as
    /// many to a row as the pane fits (laid out in cells, again when the pane's width changes; a theme change only rescales).
    /// Threads only for the good under the mouse. Each node's dense-ASCII icon (<see cref="TexArt"/>) is a child of its own,
    /// made once it first scrolls into view and drawn once (dimmed by its modulate, never redrawn); the good under the mouse
    /// and the selected one play live copies laid over their nodes.</summary>
    private sealed partial class TreeCanvas : GlyphControl
    {
        private const float NodeW = 27, NodeH = 4.4f, HGap = 3, RowGap = 1.2f, BandHead = 2.4f, BandGap = 2.4f, TopPad = 0.4f, Left = 1;
        private sealed class Node
        {
            public required ItemType Item;
            public required int Tier;
            public float X, Y;
            /// <summary>Where it reads in its band, 0..1 (orders the band below).</summary>
            public float Order;
            public string Sub = "";
            public readonly List<Node> Ins = new(), Outs = new();
        }

        private readonly ProductionWindow _w;
        private readonly List<Node> _nodes = new();
        private readonly Dictionary<int, Node> _byItem = new();
        private readonly List<List<Node>> _tiers = new();
        private readonly List<(float Y, float H)> _bands = new();
        private int _perRow;
        private float _fitCols = -1;
        private readonly TexIcon _livePick, _liveHover;
        private readonly Dictionary<Node, TexIcon> _icons = new();
        private Node? _hover, _pick;
        private HashSet<Node> _upstream = new(), _downstream = new();
        private HashSet<int> _making = new();
        private int[] _held = [];
        private Vector2 _press;
        private bool _pressed, _dragging;
        private Vector2 _dragFrom;
        private float _width, _height;

        public string MakingKey { get; private set; } = "";

        public TreeCanvas(ProductionWindow w)
        {
            _w = w;
            MouseFilter = MouseFilterEnum.Pass;
            MouseDefaultCursorShape = CursorShape.Arrow;
            _livePick = new TexIcon(default, animate: true) { Visible = false };
            _liveHover = new TexIcon(default, animate: true) { Visible = false };
            AddChild(_livePick);
            AddChild(_liveHover);
            Layout();
            MouseExited += () => SetHover(null);
        }
        public TreeCanvas() : this(null!) { }

        private void Layout()
        {
            var items = Catalog.Items.Where(d => d.IsRaw || Catalog.RecipeFor(d.Type) != null).ToList();
            foreach (var d in items)
            {
                var r = Catalog.RecipeFor(d.Type);
                var n = new Node
                {
                    Item = d.Type, Tier = d.IsRaw ? 0 : Math.Max(1, d.Tier),
                    Sub = r != null ? r.Workshop.Name : Source(d) ?? "raw resource",
                };
                _nodes.Add(n);
                _byItem[d.Type.Index] = n;
            }
            // Every recipe's inputs to its output (culture goods have several recipes).
            foreach (var r in Catalog.Recipes)
            {
                if (!_byItem.TryGetValue(r.Output.Index, out var to)) continue;
                foreach (var i in r.Inputs)
                    if (_byItem.TryGetValue(i.Item.Index, out var from) && !to.Ins.Contains(from))
                    {
                        to.Ins.Add(from);
                        from.Outs.Add(to);
                    }
            }
            int tiers = _nodes.Max(n => n.Tier) + 1;
            for (int t = 0; t < tiers; t++)
            {
                var band = _nodes.Where(n => n.Tier == t).ToList();
                // Raw in catalog order; each later band by where its inputs read (so a good sits under what it takes), then category.
                if (t > 0)
                    band = band.OrderBy(n => n.Ins.Count > 0 ? n.Ins.Average(i => i.Order) : 0)
                               .ThenBy(n => n.Item.Def.Category, StringComparer.Ordinal).ThenBy(n => n.Item.Index).ToList();
                for (int i = 0; i < band.Count; i++) band[i].Order = band.Count > 1 ? i / (float)(band.Count - 1) : 0.5f;
                _tiers.Add(band);
            }
            Arrange(4, 0);
        }

        /// <summary>
        /// Lays the bands out top to bottom (raw first), <paramref name="perRow"/> nodes a row, each row centred in
        /// <paramref name="cols"/> cells (at least the widest row), so the tree reads down like a pyramid.
        /// </summary>
        private void Arrange(int perRow, float cols)
        {
            _perRow = perRow;
            float content = perRow * (NodeW + HGap) - HGap;
            _width = MathF.Max(cols, content + 2 * Left);
            _bands.Clear();
            float y = TopPad;
            foreach (var band in _tiers)
            {
                float top = y;
                y += BandHead;
                for (int start = 0; start < band.Count; start += perRow)
                {
                    int k = Math.Min(perRow, band.Count - start);
                    float x0 = (_width - (k * (NodeW + HGap) - HGap)) / 2;
                    for (int i = 0; i < k; i++)
                    {
                        band[start + i].X = x0 + i * (NodeW + HGap);
                        band[start + i].Y = y;
                    }
                    y += NodeH + RowGap;
                }
                y += BandGap - RowGap;
                _bands.Add((top, y - top));
            }
            _height = y;
        }

        /// <summary>Lays the tree out again when the pane's width fits a different number of nodes a row.</summary>
        private void Fit(ScrollContainer pane)
        {
            float cols = MathF.Floor((pane.Size.X - 14) / Cw);
            int perRow = Math.Max(1, (int)((cols - 2 * Left + HGap) / (NodeW + HGap)));
            if (perRow == _perRow && cols == _fitCols) return;
            _fitCols = cols;
            Arrange(perRow, cols);
            foreach (var (n, icon) in _icons)
            {
                var r = IconRect(n);
                icon.Position = r.Position;
                icon.Size = r.Size;
            }
            UpdateMinimumSize();
            _scrollFrames = 0; // a pending scroll to a good waits for the new layout
            QueueRedraw();
        }

        public override Vector2 _GetMinimumSize() => new(_width * Cw, _height * Ch);

        public List<ItemType> UsesOf(ItemType item) =>
            _byItem.TryGetValue(item.Index, out var n) ? n.Outs.OrderBy(o => o.Tier).ThenBy(o => o.Item.Index).Select(o => o.Item).ToList() : [];

        public bool MakingNow(ItemType item) => _making.Contains(item.Index);

        /// <summary>Live facts (4x a second): what the colony's machines are set to, and its stock. Redraws on a change.</summary>
        public void Refresh()
        {
            var ui = _w.Ui;
            var making = new HashSet<int>();
            foreach (var room in ui.Sim.Rooms.All)
            {
                if (room.Faction != ui.Me) continue;
                foreach (var m in room.PartsWithRole(PartRole.Machine))
                    if (m.Built && m.Recipe is { } r) making.Add(r.Output.Index);
            }
            string key = string.Join(",", making.OrderBy(i => i));
            bool changed = key != MakingKey || !ui.Totals.AsSpan().SequenceEqual(_held);
            _making = making;
            MakingKey = key;
            if (changed)
            {
                _held = ui.Totals.ToArray();
                QueueRedraw();
            }
        }

        /// <summary>Selects a good (the strip shows it) and, asked to, scrolls it into the middle of the pane.</summary>
        public void Focus(ItemType? item, bool scroll)
        {
            _pick = item is { } i && _byItem.TryGetValue(i.Index, out var n) ? n : null;
            Relate();
            _scrollTo = scroll ? _pick : null;
        }

        private Node? _scrollTo;
        private int _scrollFrames;

        /// <summary>
        /// Scrolls a just-picked good into the middle once the pane is laid out (a window opening on it has no size yet the
        /// frame it is asked; tried for a few frames, since the pane's range settles after its child's). And gives the nodes
        /// in view (and a screen round them) their icons, so opening the tree draws only what can be seen.
        /// </summary>
        public override void _Process(double delta)
        {
            if (GetParent() is not ScrollContainer pane || pane.Size.X < Cw * 4 || Size.X < Cw * 4) return;
            Fit(pane);
            if (_scrollTo != null)
            {
                pane.ScrollHorizontal = (int)MathF.Max(0, (_scrollTo.X + NodeW / 2) * Cw - pane.Size.X / 2);
                pane.ScrollVertical = (int)MathF.Max(0, (_scrollTo.Y + NodeH / 2) * Ch - pane.Size.Y / 2);
                if (++_scrollFrames >= 3) _scrollTo = null;
            }
            else _scrollFrames = 0;
            if (_icons.Count == _nodes.Count) return;
            var view = new Rect2(pane.ScrollHorizontal, pane.ScrollVertical, pane.Size).Grow(MathF.Max(pane.Size.X, pane.Size.Y) * 0.5f);
            bool added = false;
            foreach (var n in _nodes)
            {
                if (_icons.ContainsKey(n) || !view.Intersects(NodeRect(n))) continue;
                var r = IconRect(n);
                var icon = new TexIcon(n.Item) { Position = r.Position, Size = r.Size };
                _icons[n] = icon;
                AddChild(icon);
                added = true;
            }
            if (added)
            {
                MoveChild(_livePick, -1);
                MoveChild(_liveHover, -1);
                Shade();
            }
        }

        public void HoverItem(ItemType item) => SetHover(_byItem.GetValueOrDefault(item.Index));

        private void SetHover(Node? n)
        {
            if (n == _hover) return;
            _hover = n;
            Relate();
        }

        /// <summary>What the focused good (hovered, else picked) draws on: its whole chain upstream, and what it goes into.</summary>
        private void Relate()
        {
            var focus = _hover ?? _pick;
            _upstream = new HashSet<Node>();
            _downstream = new HashSet<Node>();
            if (focus != null)
            {
                var stack = new Stack<Node>(focus.Ins);
                while (stack.Count > 0)
                {
                    var n = stack.Pop();
                    if (_upstream.Add(n)) foreach (var i in n.Ins) stack.Push(i);
                }
                foreach (var o in focus.Outs) _downstream.Add(o);
            }
            Place(_livePick, _pick);
            Place(_liveHover, _hover != _pick ? _hover : null);
            Shade();
            QueueRedraw();
        }

        /// <summary>Dims the icons of goods unrelated to the focus (by modulate: the icons are not redrawn), and hides the
        /// still icon under a live one.</summary>
        private void Shade()
        {
            var focus = _hover ?? _pick;
            foreach (var (n, icon) in _icons)
            {
                bool related = focus == null || n == focus || _upstream.Contains(n) || _downstream.Contains(n);
                icon.Modulate = new Color(1, 1, 1, related ? 1f : 0.3f);
                icon.Visible = n != _pick && n != _hover;
            }
        }

        private void Place(TexIcon p, Node? n)
        {
            p.Visible = n != null;
            if (n == null) return;
            p.Item = n.Item;
            var r = IconRect(n);
            p.Position = r.Position;
            p.Size = r.Size;
        }

        private Rect2 NodeRect(Node n) => new(n.X * Cw, n.Y * Ch, NodeW * Cw, NodeH * Ch);

        /// <summary>The square the icon fills at the left of its node.</summary>
        private Rect2 IconRect(Node n)
        {
            float side = (NodeH - 0.3f) * Ch;
            return new Rect2(n.X * Cw + Ch * 0.15f, (n.Y + 0.15f) * Ch, side, side);
        }

        public override void _Notification(int what)
        {
            base._Notification(what);
            if (what != NotificationThemeChanged) return;
            foreach (var (n, icon) in _icons)
            {
                var r = IconRect(n);
                icon.Position = r.Position;
                icon.Size = r.Size;
            }
        }

        private Node? NodeAt(Vector2 p)
        {
            foreach (var n in _nodes) if (NodeRect(n).HasPoint(p)) return n;
            return null;
        }

        public override void _GuiInput(InputEvent e)
        {
            switch (e)
            {
                case InputEventMouseMotion m:
                    if (_pressed && !_dragging && (m.Position - _press).Length() > 5) _dragging = true;
                    if (_dragging && GetParent() is ScrollContainer pane)
                    {
                        var delta = m.GlobalPosition - _dragFrom;
                        pane.ScrollHorizontal -= (int)delta.X;
                        pane.ScrollVertical -= (int)delta.Y;
                        _dragFrom = m.GlobalPosition;
                        AcceptEvent();
                        return;
                    }
                    var at = NodeAt(m.Position);
                    SetHover(at);
                    MouseDefaultCursorShape = at != null ? CursorShape.PointingHand : CursorShape.Drag;
                    GlyphStatus.Tip = at != null ? NodeTip(at) : null;
                    break;
                case InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Middle } b:
                    if (b.Pressed)
                    {
                        _pressed = true;
                        _dragging = false;
                        _press = b.Position;
                        _dragFrom = b.GlobalPosition;
                    }
                    else
                    {
                        if (!_dragging && b.ButtonIndex == MouseButton.Left)
                        {
                            var hit = NodeAt(b.Position);
                            _w.Select(hit?.Item == _pick?.Item ? null : hit?.Item);
                        }
                        _pressed = _dragging = false;
                    }
                    AcceptEvent();
                    break;
            }
        }

        private string NodeTip(Node n)
        {
            var d = n.Item.Def;
            var r = Catalog.RecipeFor(n.Item);
            string made = r != null ? $"{r.Describe()}, at a {r.Workshop.Name.ToLowerInvariant()}'s {r.Station.Name.ToLowerInvariant()}" + (r.Education > 0 ? $" ({Catalog.EducationName(r.Education)})" : "") + "."
                : $"{d.Source ?? "Found in the world"}.";
            return $"{n.Item.Name}\n{made} Goes into {n.Outs.Count} other good{(n.Outs.Count == 1 ? "" : "s")}. Click to keep it.";
        }

        public override void _Draw()
        {
            float cw = Cw, ch = Ch;
            var focus = _hover ?? _pick;
            var accent = Tok("accent");
            var info = Tok("info");
            bool light = GlyphTheme.Light;

            // Tier bands and headings.
            float left = Left * cw, wide = (_width - 2 * Left) * cw;
            for (int t = 0; t < _bands.Count; t++)
            {
                var (by, bh) = _bands[t];
                if (t % 2 == 1) DrawRect(new Rect2(0, (by - 0.2f) * ch, _width * cw, (bh - BandGap / 2) * ch), GlyphTheme.Tok("text", 0.018f, 0.03f));
                string head = t == 0 ? "RAW" : $"TIER {Roman(t)}";
                float hy = (by + 0.4f) * ch;
                GlyphDraw.Text(this, head, new Vector2(left, hy), wide, Tok("dim"), true);
                GlyphDraw.Text(this, $"{_tiers[t].Count}", new Vector2(left, hy), wide, Tok("faint"), align: HorizontalAlignment.Right);
                DrawRect(new Rect2(left, hy + ch * 1.05f, wide, 1), GlyphTheme.Tok("text", 0.12f));
            }

            // Threads only for the good under the mouse (they cluttered the tree drawn everywhere): its inputs and its uses.
            if (_hover is { } hover)
            {
                foreach (var from in hover.Ins) Thread(from, hover, accent with { A = 0.9f }, 2f);
                foreach (var to in hover.Outs) Thread(hover, to, info with { A = 0.9f }, 2f);
            }

            // Nodes: the box (the icon is a child on top), name, where it's made and the stock, what it takes.
            foreach (var n in _nodes)
            {
                var rect = NodeRect(n);
                bool picked = n == _pick, hovered = n == _hover;
                bool up = _upstream.Contains(n), down = _downstream.Contains(n);
                bool related = focus == null || n == focus || up || down;
                float a = related ? 1f : 0.32f;
                Color fill = picked ? accent with { A = light ? 0.16f : 0.18f } : GlyphTheme.Tok("text", hovered ? 0.10f : 0.05f, hovered ? 0.11f : 0.06f);
                Color edge = picked || n == focus ? accent with { A = 0.9f }
                    : up && focus!.Ins.Contains(n) ? accent with { A = 0.75f } : up ? accent with { A = 0.35f }
                    : down ? info with { A = 0.8f }
                    : GlyphTheme.Tok("text", 0.10f, 0.14f);
                fill.A *= a;
                edge.A *= related ? 1f : 0.5f;
                DrawStyleBox(GlyphTheme.Box(fill, MathF.Max(3, GlyphTheme.Options.Radius * 0.6f), edge), rect);

                var icon = IconRect(n);
                float tx = icon.End.X + cw * 0.8f, tw = rect.End.X - tx - cw * 0.6f;
                int cols = (int)(tw / cw);
                string name = n.Item.Name;
                int room = cols - (_making.Contains(n.Item.Index) ? 2 : 0);
                if (name.Length > room) name = name[..Math.Max(1, room - 1)] + "…";
                GlyphDraw.Text(this, name, new Vector2(tx, (n.Y + 0.45f) * ch), tw, Tok(n == focus ? "hi" : "text") with { A = a }, true);
                if (_making.Contains(n.Item.Index))
                    GlyphDraw.Text(this, "●", new Vector2(tx, (n.Y + 0.45f) * ch), tw, Tok("good") with { A = a }, align: HorizontalAlignment.Right);
                string sub = n.Sub;
                int held = n.Item.Index < _held.Length ? _held[n.Item.Index] : 0;
                string count = n.Item.Def.Kind == ItemKind.Good && held > 0 ? (held >= 10_000 ? $"{held / 1000}k" : held.ToString()) : "";
                int subRoom = cols - (count.Length > 0 ? count.Length + 1 : 0);
                if (sub.Length > subRoom) sub = sub[..Math.Max(1, subRoom - 1)] + "…";
                GlyphDraw.Text(this, sub, new Vector2(tx, (n.Y + 1.5f) * ch), tw, Tok(focus != null && related ? "dim" : "faint") with { A = a });
                if (count.Length > 0) GlyphDraw.Text(this, count, new Vector2(tx, (n.Y + 1.5f) * ch), tw, Tok("dim") with { A = a }, align: HorizontalAlignment.Right);
                // What it takes: a count and each input's glyph in its colour.
                if (Catalog.RecipeFor(n.Item) is { } recipe)
                {
                    float px = tx;
                    foreach (var part in recipe.Inputs)
                    {
                        string c = part.Count.ToString();
                        if (px + (c.Length + 2) * cw > tx + tw) break;
                        GlyphDraw.Text(this, c, new Vector2(px, (n.Y + 2.65f) * ch), c.Length * cw + 2, Tok("faint") with { A = a });
                        px += c.Length * cw;
                        GlyphDraw.Glyph(this, ItemLook.Glyph(part.Item), new Rect2(px, (n.Y + 2.65f) * ch, cw, ch), ItemLook.Color(part.Item) with { A = a * 0.9f });
                        px += cw * 2;
                    }
                }
                // An accent tick on the side a lit node joins the focus from.
                // (inputs feed down from their bottom edge, uses take it in at their top).
                if (focus != null && focus.Ins.Contains(n)) DrawRect(new Rect2(rect.Position.X + 6, rect.End.Y - 2, rect.Size.X - 12, 2), accent);
                if (focus != null && down) DrawRect(new Rect2(rect.Position.X + 6, rect.Position.Y, rect.Size.X - 12, 2), info);
            }
            Place(_livePick, _pick);
            Place(_liveHover, _hover != _pick ? _hover : null);
        }

        private void Thread(Node from, Node to, Color color, float width)
        {
            // From the bottom of the input down to the top of what it goes into (a later tier: always lower).
            var a = new Vector2((from.X + NodeW / 2) * Cw, (from.Y + NodeH) * Ch);
            var b = new Vector2((to.X + NodeW / 2) * Cw, to.Y * Ch);
            float dy = MathF.Max(BandGap * Ch * 0.6f, (b.Y - a.Y) * 0.45f);
            var pts = new Vector2[17];
            for (int i = 0; i <= 16; i++)
            {
                float t = i / 16f, u = 1 - t;
                pts[i] = u * u * u * a + 3 * u * u * t * (a + new Vector2(0, dy)) + 3 * u * t * t * (b - new Vector2(0, dy)) + t * t * t * b;
            }
            DrawPolyline(pts, color, width, true);
        }

        private static string Roman(int n) => n switch
        {
            1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", 6 => "VI", 7 => "VII", 8 => "VIII", 9 => "IX", 10 => "X", _ => n.ToString(),
        };
    }
}
