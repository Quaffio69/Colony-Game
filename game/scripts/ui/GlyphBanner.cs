using System;
using Colony.Core.Lore;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// A banner drawn as a pixel-art heater shield (<see cref="Heraldry.Paint"/>): its field, division and charge in its
/// race's set, outlined. Sized in cells; small ones (the hub, a people's row) sample a coarser grid so the charge still
/// reads. Hovering it shows its blazon.
/// </summary>
public partial class GlyphBanner : GlyphControl
{
    private Banner _banner;
    private int _race;
    private readonly int _cols, _rows;
    private string? _tip;

    /// <summary>The shield's box: this many pixels across at full size, and its height for that width.</summary>
    private const int FullW = 22, FullH = 26;

    public GlyphBanner(Banner banner, int race, int cols, int rows, string? tip = null)
    {
        _banner = banner;
        _race = race;
        _cols = Math.Max(1, cols);
        _rows = Math.Max(1, rows);
        _tip = tip;
        MouseFilter = tip is null ? MouseFilterEnum.Ignore : MouseFilterEnum.Pass;
        if (tip is not null)
        {
            SetMeta(GlyphWindow.HoldsTip, true);
            MouseEntered += () => GlyphStatus.Tip = _tip;
            MouseExited += () => GlyphStatus.Tip = null;
        }
    }
    public GlyphBanner() : this(default, 0, 2, 1) { }

    public Banner Banner => _banner;
    public int Race => _race;

    /// <summary>Shows another banner (the editor's preview, the hub when the colony's changes).</summary>
    public void Show(Banner banner, int race, string? tip = null)
    {
        if (banner == _banner && race == _race && tip == _tip) return;
        _banner = banner;
        _race = race;
        _tip = tip;
        QueueRedraw();
    }

    public override Vector2 _GetMinimumSize() => new(_cols * Cw, _rows * Ch);

    public override void _Draw()
    {
        // The largest shield that fits, on as fine a grid as its size allows (at least 1.5 screen pixels a cell).
        float boxW = MathF.Min(Size.X, Size.Y * FullW / FullH);
        int gw = Math.Clamp((int)(boxW / 1.5f), 8, FullW);
        int gh = (int)MathF.Round(gw * (float)FullH / FullW);
        float px = MathF.Min(Size.X / gw, Size.Y / gh);
        var origin = new Vector2((Size.X - gw * px) / 2, (Size.Y - gh * px) / 2);
        var tinctures = Heraldry.Tinctures;
        var outline = new Color(0.09f, 0.08f, 0.07f);
        int Paint(int x, int y) => x < 0 || y < 0 || x >= gw || y >= gh ? -1 : Heraldry.Paint(_banner, _race, (x + 0.5f) / gw, (y + 0.5f) / gh);
        for (int y = 0; y < gh; y++)
            for (int x = 0; x < gw; x++)
            {
                int t = Paint(x, y);
                if (t < 0) continue;
                bool edge = Paint(x - 1, y) < 0 || Paint(x + 1, y) < 0 || Paint(x, y - 1) < 0 || Paint(x, y + 1) < 0;
                Color c;
                if (edge) c = outline;
                else
                {
                    uint rgb = tinctures[t].Rgb;
                    c = new Color(((rgb >> 16) & 0xff) / 255f, ((rgb >> 8) & 0xff) / 255f, (rgb & 0xff) / 255f);
                    // A little light from the upper left, so it reads as a shield and not a flat sticker.
                    float shade = 1.06f - 0.16f * ((float)x / gw * 0.5f + (float)y / gh * 0.5f);
                    c = new Color(MathF.Min(1, c.R * shade), MathF.Min(1, c.G * shade), MathF.Min(1, c.B * shade));
                }
                DrawRect(new Rect2(origin.X + x * px, origin.Y + y * px, px + 0.02f, px + 0.02f), c);
            }
    }
}
