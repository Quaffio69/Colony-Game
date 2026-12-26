using System;
using System.Collections.Generic;
using Colony.Core.Agents;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Draws a colonist's face (<see cref="FacePortrait"/>, docs/design/people.md, Faces): each cell's fill, then its glyph,
/// in the UI's bold monospace sized so the glyphs sit in their cells. Built portraits are kept by genes, look and clothes.
/// </summary>
public static class FaceArt
{
    private static readonly Dictionary<(ulong, string, bool, uint), FacePortrait> Cache = new();

    /// <summary>The portrait of a face in clothes of a colour (cached).</summary>
    public static FacePortrait Of(in Face face, Color clothes)
    {
        uint rgb = (uint)(clothes.R8 << 16 | clothes.G8 << 8 | clothes.B8);
        var key = (face.Genes, face.Look, face.Child, rgb);
        if (Cache.TryGetValue(key, out var p)) return p;
        if (Cache.Count > 512) Cache.Clear();
        return Cache[key] = FacePortrait.Of(face, rgb);
    }

    private static Color Rgb(uint c) => new(((c >> 16) & 255) / 255f, ((c >> 8) & 255) / 255f, (c & 255) / 255f);

    /// <summary>A portrait fitted into <paramref name="box"/> (centred, cells kept to their aspect).</summary>
    public static void Draw(CanvasItem ci, FacePortrait p, Rect2 box)
    {
        const int W = FacePortrait.W, H = FacePortrait.H;
        float ch = MathF.Floor(MathF.Min(box.Size.Y / H, box.Size.X / (W * FacePortrait.Aspect)));
        if (ch < 3) return;
        float cw = ch * FacePortrait.Aspect;
        var at = box.Position + new Vector2((box.Size.X - cw * W) / 2, (box.Size.Y - ch * H) / 2);
        var font = GlyphTheme.Bold;
        int size = Math.Max(4, (int)(ch * 0.9f));
        float advance = font.GetStringSize("M", HorizontalAlignment.Left, -1, size).X;
        float ascent = font.GetAscent(size), height = font.GetHeight(size);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                var c = p[x, y];
                var cell = new Vector2(at.X + x * cw, at.Y + y * ch);
                if (c.Bg >> 24 != 0) ci.DrawRect(new Rect2(cell, new Vector2(cw + 0.6f, ch + 0.6f)), Rgb(c.Bg));
                if (c.G == ' ') continue;
                var pos = new Vector2(cell.X + (cw - advance) / 2, cell.Y + (ch - height) / 2 + ascent);
                ci.DrawString(font, pos, c.G.ToString(), HorizontalAlignment.Left, -1, size, Rgb(c.Fg));
            }
    }
}

/// <summary>A colonist's face in Inspect: <paramref name="rows"/> lines of the UI tall.</summary>
public partial class FaceView : GlyphControl
{
    private readonly FacePortrait _portrait;
    private readonly float _rows;

    public FaceView(FacePortrait portrait, float rows = 12)
    {
        _portrait = portrait;
        _rows = rows;
        MouseFilter = MouseFilterEnum.Ignore;
    }
    public FaceView() : this(FacePortrait.Of(Faces.Of(0, "dwarves"), 0x808080)) { }

    public override Vector2 _GetMinimumSize()
    {
        float h = Ch * _rows;
        return new Vector2(h / FacePortrait.H * FacePortrait.W * FacePortrait.Aspect, h);
    }

    public override void _Draw() => FaceArt.Draw(this, _portrait, new Rect2(Vector2.Zero, Size));
}

/// <summary>Dev view (<c>--faces[=dwarves|aliens|kaijin]</c>): 50 faces of a look in a grid, each named, for judging the art.</summary>
public partial class FaceGallery : Control
{
    private readonly string _look;
    private readonly int _race;
    private readonly int _count = 50, _from;

    public FaceGallery(string look)
    {
        var spec = look.Split(':');
        _look = spec[0].Length == 0 ? "dwarves" : spec[0];
        if (spec.Length > 1 && int.TryParse(spec[1], out int n)) _count = Math.Clamp(n, 1, 200);
        if (spec.Length > 2 && int.TryParse(spec[2], out int from)) _from = from;
        _race = 0;
        for (int r = 0; r < Colony.Core.Industry.Catalog.Races.Count; r++)
            if (Colony.Core.Industry.Catalog.Race(r).Look == _look) { _race = r; break; }
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
    }
    public FaceGallery() : this("") { }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), GlyphTheme.Tok("bg"));
        int cols = Math.Max(1, (int)MathF.Round(MathF.Sqrt(_count * 2f))), rows = (_count + cols - 1) / cols;
        float w = Size.X / cols, h = Size.Y / rows;
        int fs = Math.Max(9, (int)(h * 0.065f));
        for (int k = 0; k < _count; k++)
        {
            int i = _from + k;
            float x = k % cols * w, y = k / cols * h;
            var face = Faces.Of(Faces.Roll(0xFACE5, i, 0), _look, child: i % 17 == 16);
            var clothes = Color.FromHsv(Colony.Core.Procedural.Noise.Hash(i, 0, 0, 4242), 0.65f, 0.9f);
            DrawRect(new Rect2(x + 3, y + 3, w - 6, h - 6), GlyphTheme.Tok("panel"));
            FaceArt.Draw(this, FaceArt.Of(face, clothes), new Rect2(x + 6, y + 6, w - 12, h - fs * 1.6f - 10));
            string name = Colony.Core.Agents.NameGenerator.Generate(_race, 0xFACE5, i) + (face.Child ? " (child)" : face.Female ? " ♀" : " ♂");
            DrawString(GlyphTheme.Regular, new Vector2(x, y + h - fs * 0.6f), name, HorizontalAlignment.Center, w, fs, GlyphTheme.Tok("dim"));
        }
    }
}
