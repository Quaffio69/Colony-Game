using System;
using System.Linq;
using Colony.Core;
using Colony.Core.Industry;
using Colony.Core.Items;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// One output a group of machines can make, as a card: the item's ASCII portrait, its name, how many a minute the group
/// would make, what it takes (a coloured glyph and count per input) and how many the colony holds. The cards the machines
/// make are framed in the accent (the one on the bench now marked ●) and play; the others play under the mouse. A click
/// adds or drops the output for the whole group; a card being made carries its priority along its foot (‹ 5 ›: click
/// either arrow, 1..10), its share of the batches. A button, so Inspect holds its rebuilds while
/// the pointer is on one and refreshes after a press.
/// </summary>
public partial class RecipeCard : Button
{
    public const int Cols = 15, Rows = 9;
    private readonly Recipe _recipe;
    private readonly bool _active, _now;
    private readonly string _rate;
    private readonly int _stock;
    private readonly string? _locked;
    private readonly Action<int>? _setPriority;
    private int _priority;
    private double _next;

    public RecipeCard(Recipe recipe, bool active, string rate, int stock, string? locked, Action pick, int priority = 0, Action<int>? setPriority = null, bool now = false)
    {
        _recipe = recipe;
        _active = active;
        _now = now;
        _rate = rate;
        _stock = stock;
        _locked = locked;
        _priority = priority;
        _setPriority = setPriority;
        Flat = true;
        FocusMode = FocusModeEnum.None;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        CustomMinimumSize = GlyphTheme.Cells(Cols, Rows);
        Pressed += pick;
        MouseEntered += QueueRedraw;
        MouseExited += QueueRedraw;
    }
    public RecipeCard() : this(null!, false, "", 0, null, () => { }) { }

    public Recipe Recipe => _recipe;

    /// <summary>Where the priority strip lies (the card's foot), when it has one.</summary>
    private bool HasPriority => _active && _setPriority != null;
    private float FootY => GlyphTheme.Ch * (Rows - 1.15f);

    public override void _GuiInput(InputEvent e)
    {
        if (!HasPriority || Disabled) return;
        // A click on an arrow of its foot steps the priority (and doesn't toggle the card). Not the wheel: it scrolls Inspect.
        if (e is InputEventMouseButton { Pressed: true } mb)
        {
            int dir = mb.ButtonIndex switch
            {
                MouseButton.Left when mb.Position.Y >= FootY && mb.Position.X < Size.X * 0.38f => -1,
                MouseButton.Left when mb.Position.Y >= FootY && mb.Position.X > Size.X * 0.62f => 1,
                _ => 0,
            };
            if (dir == 0)
            {
                if (mb.ButtonIndex == MouseButton.Left && mb.Position.Y >= FootY) AcceptEvent(); // the number itself: nothing
                return;
            }
            int next = Math.Clamp(_priority + dir, RecipeOrder.MinPriority, RecipeOrder.MaxPriority);
            AcceptEvent();
            if (next == _priority) return;
            _priority = next; // shown at once; the command follows
            _setPriority!(next);
            QueueRedraw();
        }
        else if (e is InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left } up && up.Position.Y >= FootY)
            AcceptEvent();
    }

    public override void _Process(double delta)
    {
        if (!(_active || IsHovered() && !Disabled) || !IsVisibleInTree()) return;
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _next) return;
        _next = now + 1 / 30.0;
        QueueRedraw();
    }

    public override void _Draw()
    {
        float cw = GlyphTheme.Cw, ch = GlyphTheme.Ch;
        bool hover = IsHovered() && !Disabled, light = GlyphTheme.Light;
        var accent = GlyphTheme.Tok("accent");
        var rect = new Rect2(Vector2.Zero, Size).Grow(-1);
        Color fill = _active ? accent with { A = light ? 0.14f : 0.16f } : GlyphTheme.Tok("text", hover ? 0.09f : 0.04f, hover ? 0.10f : 0.05f);
        Color edge = _active ? accent with { A = 0.85f } : GlyphTheme.Tok("text", hover ? 0.28f : 0.10f, hover ? 0.30f : 0.14f);
        float radius = MathF.Max(4, GlyphTheme.Options.Radius);
        DrawStyleBox(GlyphTheme.Box(fill, radius, edge), rect);
        if (_active) // a second hairline inside: the chosen card reads at a glance
            DrawStyleBox(new StyleBoxFlat
            {
                DrawCenter = false, BorderColor = accent with { A = 0.3f }, AntiAliasing = true,
                BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
                CornerRadiusTopLeft = (int)radius - 1, CornerRadiusTopRight = (int)radius - 1, CornerRadiusBottomLeft = (int)radius - 1, CornerRadiusBottomRight = (int)radius - 1,
            }, rect.Grow(-2));

        var item = _recipe.Output;
        float dim = _locked != null && !hover ? 0.45f : 1f;
        TexArt.Draw(this, item, new Rect2(cw * 1.5f, ch * 0.1f, cw * (Cols - 3), ch * 5f), Time.GetTicksMsec() / 1000.0, _active || hover, alpha: dim);

        // Corner marks: "now" on the one being made, the colony's stock on the right.
        if (_now) GlyphDraw.Text(this, "●", new Vector2(cw * 0.6f, ch * 0.2f), cw, accent);
        if (_stock > 0) GlyphDraw.Text(this, Short(_stock), new Vector2(0, ch * 0.2f), Size.X - cw * 0.6f, GlyphTheme.Tok("faint"), align: HorizontalAlignment.Right);

        float x = cw * 0.5f, w = Size.X - cw;
        string name = _recipe.Kind == ItemKind.Education ? $"Teach {item.Name}" : item.Name;
        if (name.Length > Cols - 1) name = name[..(Cols - 2)] + "…";
        GlyphDraw.Text(this, name, new Vector2(x, ch * 5.1f), w, GlyphTheme.Tok(_active ? "hi" : _locked != null ? "dim" : "text"), true, HorizontalAlignment.Center);
        GlyphDraw.Text(this, _rate, new Vector2(x, ch * 6.0f), w, _active ? accent : GlyphTheme.Tok("dim"), _active, HorizontalAlignment.Center);
        if (_locked != null)
        {
            GlyphDraw.Text(this, _locked, new Vector2(x, ch * 6.9f), w, GlyphTheme.Tok("warn"), false, HorizontalAlignment.Center);
            return;
        }
        // Inputs: a count and the input's glyph in its colour, centred ("3≡ 1≈").
        var parts = _recipe.Inputs.Select(i => ($"{i.Count}", ItemLook.Glyph(i.Item), ItemLook.Color(i.Item))).ToList();
        float total = parts.Sum(p => p.Item1.Length + 1) + Math.Max(0, parts.Count - 1);
        float px = (Size.X - total * cw) / 2;
        foreach (var (count, glyph, color) in parts)
        {
            GlyphDraw.Text(this, count, new Vector2(px, ch * 6.9f), count.Length * cw + 2, GlyphTheme.Tok("dim"));
            px += count.Length * cw;
            GlyphDraw.Glyph(this, glyph, new Rect2(px, ch * 6.9f, cw, ch), color);
            px += cw * 2;
        }
        if (!HasPriority) return;
        // The priority foot: ‹ n ›, the arrows lit under the mouse, a hairline above it.
        float fy = FootY;
        DrawLine(new Vector2(cw, fy - 2), new Vector2(Size.X - cw, fy - 2), accent with { A = 0.25f }, 1);
        var local = GetLocalMousePosition();
        bool overFoot = hover && local.Y >= fy;
        var arrowOn = accent;
        var arrowOff = GlyphTheme.Tok("dim");
        GlyphDraw.Text(this, "‹", new Vector2(cw * 1.2f, fy), cw * 2, overFoot && local.X < Size.X * 0.38f ? arrowOn : arrowOff, true);
        GlyphDraw.Text(this, "›", new Vector2(Size.X - cw * 2.2f, fy), cw * 2, overFoot && local.X > Size.X * 0.62f ? arrowOn : arrowOff, true);
        GlyphDraw.Text(this, $"priority {_priority}", new Vector2(x, fy), w, GlyphTheme.Tok(_priority >= 8 ? "hi" : _priority <= 3 ? "faint" : "text"), _priority >= 8, HorizontalAlignment.Center);
    }

    private static string Short(int n) => n >= 10_000 ? $"{n / 1000}k" : n.ToString();

    /// <summary>The card's hover tip: the recipe in words, who may run it, the rate and the stock.</summary>
    public static string Tip(Recipe r, string rate, int stock, string? locked, bool active, int orders = 1, int priority = 0)
    {
        string who = r.Education == 0 ? "anyone" : $"{Catalog.EducationName(r.Education)}s or better";
        string head = r.Kind == ItemKind.Education ? $"Teach {r.Output.Name}" : r.Output.Name;
        string state = !active ? "Click to have these machines make it too (shift-click: make only this)."
            : orders == 1 ? "All these machines make now: click another card to add it, shift-click one to switch to it."
            : $"Made at priority {priority}: its share of the batches beside the others (‹ › on its foot, 1 to 10). Click to stop making it.";
        return $"{head}\n{r.Describe()}. Run by {who}; {rate} with these machines. {stock} in store." +
               (locked != null ? $" No colonist of yours is {Catalog.EducationName(r.Education)} yet." : "") + $" {state}";
    }

    /// <summary>Units a minute a group of machines makes of a recipe in a room (each machine's own batch and rate: the room's, less for a skilled one under the open sky).</summary>
    public static double PerMinute(Rooms rooms, System.Collections.Generic.IEnumerable<Part> machines, Recipe recipe)
    {
        double sum = 0;
        foreach (var m in machines)
        {
            var b = PartInfo.MachineBatchOf(m.Type, m.Size, recipe);
            sum += b.OutCount * 60.0 * ColonySim.TicksPerSecond * rooms.Rate(m, recipe) / Math.Max(1, b.WorkTicks);
        }
        return sum;
    }

    /// <summary>Units a minute one machine of a size makes of a recipe at a plain room's rate.</summary>
    public static double PerMinute(Recipe recipe, int size)
    {
        var b = PartInfo.MachineBatchOf(recipe.Station, size, recipe);
        return b.OutCount * 60.0 * ColonySim.TicksPerSecond / Math.Max(1, b.WorkTicks);
    }

    public static string Rate(double perMinute) => perMinute >= 10 ? $"{perMinute:0}/min" : $"{perMinute:0.#}/min";
}
