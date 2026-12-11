using System;
using System.Linq;
using Colony.Core;
using Colony.Core.Industry;
using Colony.Core.Items;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// One output a group of machines can make, as a card: the item's ASCII portrait, its name, how many a minute the group
/// would make, what it takes (a coloured glyph and count per input) and how many the colony holds. The card being made
/// is framed in the accent and its portrait plays; the others play under the mouse. A click sets the whole group to it.
/// A button, so Inspect holds its rebuilds while the pointer is on one and refreshes after a press.
/// </summary>
public partial class RecipeCard : Button
{
    public const int Cols = 15, Rows = 8;
    private readonly Recipe _recipe;
    private readonly bool _active;
    private readonly string _rate;
    private readonly int _stock;
    private readonly string? _locked;
    private double _next;

    public RecipeCard(Recipe recipe, bool active, string rate, int stock, string? locked, Action pick)
    {
        _recipe = recipe;
        _active = active;
        _rate = rate;
        _stock = stock;
        _locked = locked;
        Flat = true;
        FocusMode = FocusModeEnum.None;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        CustomMinimumSize = GlyphTheme.Cells(Cols, Rows);
        Pressed += () => { if (!_active) pick(); };
        MouseEntered += QueueRedraw;
        MouseExited += QueueRedraw;
    }
    public RecipeCard() : this(null!, false, "", 0, null, () => { }) { }

    public Recipe Recipe => _recipe;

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
        ItemArt.Draw(this, item, new Rect2(cw * 1.5f, ch * 0.15f, cw * (Cols - 3), ch * 4.9f), Time.GetTicksMsec() / 1000.0, _active || hover, alpha: dim);

        // Corner marks: "now" on the one being made, the colony's stock on the right.
        if (_active) GlyphDraw.Text(this, "●", new Vector2(cw * 0.6f, ch * 0.2f), cw, accent);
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
    }

    private static string Short(int n) => n >= 10_000 ? $"{n / 1000}k" : n.ToString();

    /// <summary>The card's hover tip: the recipe in words, who may run it, the rate and the stock.</summary>
    public static string Tip(Recipe r, string rate, int stock, string? locked, bool active)
    {
        string who = r.Education == 0 ? "anyone" : $"{Catalog.EducationName(r.Education)}s or better";
        string head = r.Kind == ItemKind.Education ? $"Teach {r.Output.Name}" : r.Output.Name;
        string state = active ? "Being made now." : "Click to switch these machines to it (batches under way finish first).";
        return $"{head}\n{r.Describe()}. Run by {who}; {rate} with these machines. {stock} in store." +
               (locked != null ? $" No colonist of yours is {Catalog.EducationName(r.Education)} yet." : "") + $" {state}";
    }

    /// <summary>Units a minute a group of machines makes of a recipe in a room (each machine's own batch, the room's rate).</summary>
    public static double PerMinute(Room room, System.Collections.Generic.IEnumerable<Part> machines, Recipe recipe)
    {
        double sum = 0;
        foreach (var m in machines)
        {
            var b = PartInfo.MachineBatchOf(m.Type, m.Size, recipe);
            sum += b.OutCount * 60.0 * ColonySim.TicksPerSecond * room.WorkRate(recipe) / Math.Max(1, b.WorkTicks);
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
