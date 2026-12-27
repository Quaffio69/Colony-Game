using System;
using Colony.Core.Agents;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// A colonist's face (docs/design/people.md, Faces): the brushstroke-ASCII sketch <see cref="TexArt.FaceSketch"/> builds,
/// on its race's night, fitted square in a box. Animated, hair and gills sway, embers and bubbles rise, glows breathe.
/// </summary>
public static class FaceArt
{
    /// <summary>The portrait of a face in clothes of a colour (cached).</summary>
    public static TexArt.Sketch Of(in Face face, Color clothes) => TexArt.FaceSketch(face, clothes);

    /// <summary>A portrait fitted square and centred in <paramref name="box"/>; unanimated it is a still frame.</summary>
    public static void Draw(CanvasItem ci, TexArt.Sketch sketch, Rect2 box, double time = 0, bool animate = false)
    {
        float side = MathF.Min(box.Size.X, box.Size.Y);
        if (side < 8) return;
        var o = box.Position + (box.Size - new Vector2(side, side)) / 2;
        if (sketch.Plate is { } plate) GlyphDraw.Round(ci, new Rect2(o, new Vector2(side, side)), plate, 6);
        TexArt.DrawSketch(ci, sketch, o, side, time, animate);
    }
}

/// <summary>A colonist's face in Inspect: <paramref name="rows"/> lines of the UI tall, square, alive.</summary>
public partial class FaceView : GlyphControl
{
    private readonly TexArt.Sketch _sketch;
    private readonly float _rows;
    private double _next;

    public FaceView(TexArt.Sketch sketch, float rows = 12)
    {
        _sketch = sketch;
        _rows = rows;
        MouseFilter = MouseFilterEnum.Ignore;
    }
    public FaceView() : this(FaceArt.Of(Faces.Of(0, "dwarves"), new Color(0.5f, 0.5f, 0.5f))) { }

    public override Vector2 _GetMinimumSize() => new(Ch * _rows, Ch * _rows);

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _next) return;
        _next = now + 1 / 30.0;
        QueueRedraw();
    }

    public override void _Draw() => FaceArt.Draw(this, _sketch, new Rect2(Vector2.Zero, Size), Time.GetTicksMsec() / 1000.0, true);
}

/// <summary>Dev view (<c>--faces[=dwarves|aliens|kaijin[:count[:from]]]</c>): faces of a look in a grid, each named, for
/// judging the art (still: <c>--faces-animate</c> plays them).</summary>
public partial class FaceGallery : Control
{
    private readonly string _look;
    private readonly int _race;
    private readonly int _count = 50, _from;
    private readonly bool _animate;
    private double _next;

    public FaceGallery(string look, bool animate = false)
    {
        var spec = look.Split(':');
        _look = spec[0].Length == 0 ? "dwarves" : spec[0];
        if (spec.Length > 1 && int.TryParse(spec[1], out int n)) _count = Math.Clamp(n, 1, 200);
        if (spec.Length > 2 && int.TryParse(spec[2], out int from)) _from = from;
        _animate = animate;
        _race = 0;
        for (int r = 0; r < Colony.Core.Industry.Catalog.Races.Count; r++)
            if (Colony.Core.Industry.Catalog.Race(r).Look == _look) { _race = r; break; }
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
    }
    public FaceGallery() : this("") { }

    public override void _Process(double delta)
    {
        if (!_animate) return;
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _next) return;
        _next = now + 1 / 30.0;
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), GlyphTheme.Tok("bg"));
        int cols = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(_count * Size.X / Size.Y))), rows = (_count + cols - 1) / cols;
        float w = Size.X / cols, h = Size.Y / rows;
        int fs = Math.Max(9, (int)(h * 0.07f));
        double time = Time.GetTicksMsec() / 1000.0;
        for (int k = 0; k < _count; k++)
        {
            int i = _from + k;
            float x = k % cols * w, y = k / cols * h;
            var face = Faces.Of(Faces.Roll(0xFACE5, i, 0), _look, child: i % 17 == 16);
            var clothes = Color.FromHsv(Colony.Core.Procedural.Noise.Hash(i, 0, 0, 4242), 0.55f, 0.75f);
            FaceArt.Draw(this, FaceArt.Of(face, clothes), new Rect2(x + 3, y + 3, w - 6, h - fs * 1.5f - 6), time, _animate);
            string name = NameGenerator.Generate(_race, 0xFACE5, i) + (face.Child ? " (child)" : face.Female ? " ♀" : " ♂");
            DrawString(GlyphTheme.Regular, new Vector2(x, y + h - fs * 0.45f), name, HorizontalAlignment.Center, w, fs, GlyphTheme.Tok("dim"));
        }
    }
}
