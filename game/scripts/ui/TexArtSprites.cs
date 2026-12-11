using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Colony.Core.Items;
using Godot;

namespace ColonyGame.UI;

// The simple sprites: each good's detailed icon boiled down to a small upright grid of characters, so the two always
// match (the same glyphs where they matter: 8's of mail, slashes of hair, # of stone, in the same colours and places).
// Items on the ground are drawn with these, turning into the detailed icons as the view zooms into ASCII.
public static partial class TexArt
{
    public const int SimpleCols = 12, SimpleRows = 7;
    private static readonly Dictionary<int, (char G, Color C)[]> Coarse = new();

    /// <summary>The simple sprite of a good: <see cref="SimpleCols"/> x <see cref="SimpleRows"/> cells, row by row ('\0' empty).</summary>
    public static (char G, Color C)[] Simple(ItemType item)
    {
        if (Coarse.TryGetValue(item.Index, out var grid)) return grid;
        var marks = Of(item).Marks;
        const int cols = SimpleCols, rows = SimpleRows, front = 12;
        var cells = new List<int>[cols * rows];
        var cover = new float[cols * rows];
        for (int i = 0; i < marks.Length; i++) // front to back: each cell keeps its front marks
        {
            ref readonly var m = ref marks[i];
            if ((m.A & Anim.Drift) != 0 || m.C.A < 0.3f) continue; // particles in flight, faint gauze
            float x = m.X, y = m.Y;
            if ((m.A & Anim.Orbit) != 0) { x = m.U + MathF.Cos(m.P) * m.X; y = m.V + MathF.Sin(m.P) * m.Y; }
            int cx = (int)MathF.Floor(x * cols), cy = (int)MathF.Floor(y * rows);
            if (cx < 0 || cy < 0 || cx >= cols || cy >= rows) continue;
            int k = cy * cols + cx;
            cover[k] += m.S * m.S * 0.6f * m.C.A;
            (cells[k] ??= new List<int>()).Add(i);
        }
        grid = new (char, Color)[cols * rows];
        float cellArea = 1f / (cols * rows);
        Span<char> seen = stackalloc char[front];
        Span<float> weight = stackalloc float[front];
        for (int k = 0; k < grid.Length; k++)
        {
            if (cells[k] is not { } list || cover[k] < cellArea * 0.1f) continue;
            // the glyph the cell's marks use most (by size, the front ones counting more), turned upright; their mean colour
            int n = 0, count = list.Count;
            float r = 0, g = 0, bl = 0, total = 0;
            for (int j = 0; j < count; j++)
            {
                ref readonly var m = ref marks[list[j]];
                char ch = Upright(m.G, m.R);
                float w = m.S * MathF.Pow(0.88f, j);
                int at = seen[..n].IndexOf(ch);
                if (at < 0 && n == front) continue;
                if (at < 0) { seen[n] = ch; weight[n] = w; n++; }
                else weight[at] += w;
                r += m.C.R * w; g += m.C.G * w; bl += m.C.B * w; total += w;
            }
            int best = 0;
            for (int j = 1; j < n; j++) if (weight[j] > weight[best]) best = j;
            grid[k] = (seen[best], new Color(r / total, g / total, bl / total));
        }
        Coarse[item.Index] = grid;
        return grid;
    }

    /// <summary>A line glyph turned by <paramref name="r"/> as the upright glyph nearest its slant.</summary>
    private static char Upright(char g, float r)
    {
        float dir;
        switch (g)
        {
            case '-' or '=' or '~' or '_': dir = r; break;
            case '|' or '!' or 'l' or 'I' or '‖' or '¦': dir = r + MathF.PI / 2; break;
            case '/': dir = r - 1.07f; break;
            case '\\': dir = r + 1.07f; break;
            default: return g;
        }
        dir %= MathF.PI;
        if (dir < 0) dir += MathF.PI; // 0..pi, y down: 0 across, pi/2 down
        bool flat = g is '-' or '=' or '~' or '_';
        if (dir < 0.4f || dir > MathF.PI - 0.4f) return flat ? g : '-';
        if (dir > 1.17f && dir < MathF.PI - 1.17f) return '|';
        return dir < MathF.PI / 2 ? '\\' : '/';
    }

    /// <summary>Draws a good's simple sprite fitted square in <paramref name="box"/>, its glows behind it.</summary>
    public static void DrawSimple(CanvasItem ci, ItemType item, Rect2 box, float alpha = 1f)
    {
        var grid = Simple(item);
        var font = Font;
        float side = MathF.Min(box.Size.X, box.Size.Y);
        var o = box.Position + (box.Size - new Vector2(side, side)) / 2;
        foreach (var (gx, gy, gr, gc, _) in Of(item).Glows)
            for (int i = 3; i >= 1; i--)
                ci.DrawCircle(o + new Vector2(gx, gy) * side, side * gr * (0.4f + i * 0.2f), gc with { A = 0.07f * alpha });
        float cw = side / SimpleCols, ch = side / SimpleRows;
        int fs = Math.Max(4, (int)MathF.Round(ch * 1.05f));
        var rid = ci.GetCanvasItem();
        for (int k = 0; k < grid.Length; k++)
        {
            var (g, c) = grid[k];
            if (g == '\0') continue;
            float px = o.X + (k % SimpleCols + 0.5f) * cw, py = o.Y + (k / SimpleCols + 0.5f) * ch;
            var (gf, adv) = GlyphOf(g);
            if (gf == null) { GlyphDraw.Glyph(ci, g.ToString(), new Rect2(px - cw / 2, py - ch / 2, cw, ch), c with { A = alpha }); continue; }
            gf.DrawChar(rid, new Vector2(px - adv * fs * 0.5f, py + (_ascent - _descent) * 0.5f * fs), g, fs, c with { A = alpha });
        }
    }
}

/// <summary>
/// Every good's still icon, detailed and simple, rendered once into two texture atlases (cell <c>i</c> = item index, row by
/// row, <see cref="Cols"/> across) with mipmaps: what the item sprites on the ground sample. Built on first use, a frame later.
/// </summary>
public static partial class ItemAtlas
{
    public const int Cols = 16, DetailCell = 192, SimpleCell = 96;
    public static Texture2D? Detail { get; private set; }
    public static Texture2D? Simple { get; private set; }
    public static int Rows => (ItemInfo.TypeCount + Cols - 1) / Cols;
    private static bool _building;

    public static bool Ready => Detail != null && Simple != null;

    public static void Build(Node host)
    {
        if (_building || Ready) return;
        _building = true;
        _ = Render(host);
    }

    private static async Task Render(Node host)
    {
        int n = ItemInfo.TypeCount;
        var detail = Painter(host, DetailCell, (ci, t, box) => TexArt.Draw(ci, t, box, 0, false));
        var simple = Painter(host, SimpleCell, (ci, t, box) => TexArt.DrawSimple(ci, t, box));
        for (int i = 0; i < 3; i++) await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Detail = Grab(detail);
        Simple = Grab(simple);
        _building = false;
    }

    private static SubViewport Painter(Node host, int cell, Action<CanvasItem, ItemType, Rect2> paint)
    {
        var size = new Vector2I(Cols * cell, Rows * cell);
        var vp = new SubViewport
        {
            Size = size, TransparentBg = true, Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
            RenderTargetClearMode = SubViewport.ClearMode.Always, GuiDisableInput = true,
        };
        var canvas = new AtlasCanvas(cell, paint) { Size = size };
        vp.AddChild(canvas);
        host.AddChild(vp);
        return vp;
    }

    private static Texture2D Grab(SubViewport vp)
    {
        var img = vp.GetTexture().GetImage();
        img.GenerateMipmaps();
        vp.QueueFree();
        return ImageTexture.CreateFromImage(img);
    }

    private partial class AtlasCanvas : Control
    {
        private readonly int _cell;
        private readonly Action<CanvasItem, ItemType, Rect2> _paint;
        public AtlasCanvas(int cell, Action<CanvasItem, ItemType, Rect2> paint) { _cell = cell; _paint = paint; MouseFilter = MouseFilterEnum.Ignore; }
        public AtlasCanvas() : this(1, (_, _, _) => { }) { }
        public override void _Draw()
        {
            for (int i = 0; i < ItemInfo.TypeCount; i++)
                _paint(this, new ItemType((ushort)i), new Rect2(i % Cols * _cell, i / Cols * _cell, _cell, _cell).Grow(-_cell * 0.03f));
        }
    }
}
