using System;
using Colony.Core.Agents;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// A colonist's portrait (docs/design/people.md, Faces): its face raymarched and drawn in characters by
/// <see cref="FacePainter"/>, shown crisp at whole-number scales (nearest filtering), smoothly scaled down only where a box
/// is smaller than the portrait.
/// </summary>
public static class FaceArt
{
    /// <summary>The portrait of a face in clothes of a colour, from a turn (cached; null where none can be painted).</summary>
    public static Texture2D? Of(in Face face, Color clothes, int turn = FacePainter.Front) => FacePainter.Portrait(face, clothes, turn);

    /// <summary>The scale a portrait is shown at in a box: the largest whole number that fits, or less than one.</summary>
    public static float Fit(Texture2D tex, Vector2 box)
    {
        float s = MathF.Min(box.X / tex.GetWidth(), box.Y / tex.GetHeight());
        return s >= 1 ? MathF.Floor(s) : s;
    }

    /// <summary>A portrait fitted and centred in <paramref name="box"/> (set the item's filter with <see cref="Filter"/>).</summary>
    public static void Draw(CanvasItem ci, Texture2D? tex, Rect2 box)
    {
        if (tex == null || box.Size.X < 8 || box.Size.Y < 8) return;
        float s = Fit(tex, box.Size);
        var size = new Vector2(tex.GetWidth(), tex.GetHeight()) * s;
        var at = (box.Position + (box.Size - size) / 2).Round();
        ci.DrawTextureRect(tex, new Rect2(at, size.Round()), false);
    }

    /// <summary>Nearest for whole-number scales, smooth for smaller.</summary>
    public static CanvasItem.TextureFilterEnum Filter(Texture2D? tex, Vector2 box) =>
        tex != null && Fit(tex, box) < 1 ? CanvasItem.TextureFilterEnum.LinearWithMipmaps : CanvasItem.TextureFilterEnum.Nearest;
}

/// <summary>
/// A colonist's portrait in Inspect: drag it (or click its sides) to turn the head, from profile through the front to the
/// other profile. As tall as <paramref name="scale"/> times the portrait (at most as wide as its panel).
/// </summary>
public partial class FaceView : GlyphControl
{
    private readonly Face _face;
    private readonly Color _clothes;
    private readonly float _scale;
    private bool _hover;
    private float _dragX;
    private bool _dragging;
    // The turn each face is seen from (kept apart from the control, which Inspect rebuilds every tick).
    private static readonly System.Collections.Generic.Dictionary<string, int> Turned = new();

    public FaceView(Face face, Color clothes, float scale = 1)
    {
        _face = face;
        _clothes = clothes;
        _scale = scale;
        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = CursorShape.Drag;
        SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        SetMeta(GlyphWindow.HoldsTip, true); // Inspect holds its rebuild while the mouse is on it (or it would lose hover and drag)
        MouseEntered += () => { _hover = true; QueueRedraw(); };
        MouseExited += () => { _hover = false; QueueRedraw(); };
    }
    public FaceView() : this(Faces.Of(0, "dwarves"), new Color(0.5f, 0.5f, 0.5f)) { }

    private int Turn
    {
        get => (Turned.TryGetValue(_face.Key, out int t) ? t : FacePainter.Front);
        set { Turned[_face.Key] = Math.Clamp(value, 0, FacePainter.Turns.Length - 1); QueueRedraw(); }
    }

    public override Vector2 _GetMinimumSize()
    {
        var (w, h) = FacePainter.Chosen.Out;
        return new Vector2(w, h) * _scale;
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
        {
            if (mb.Pressed && mb.DoubleClick) Turn = FacePainter.Front;
            else if (mb.Pressed) { _dragging = true; _dragX = mb.Position.X; }
            else if (_dragging)
            {
                _dragging = false;
                if (MathF.Abs(mb.Position.X - _dragX) < 4) Turn += mb.Position.X < Size.X / 2 ? 1 : -1; // a click: a step that way
            }
            AcceptEvent();
        }
        else if (e is InputEventMouseMotion mm && _dragging)
        {
            float step = Math.Max(24, Size.X / 8);
            if (mm.Position.X - _dragX > step) { Turn -= 1; _dragX = mm.Position.X; }
            else if (_dragX - mm.Position.X > step) { Turn += 1; _dragX = mm.Position.X; }
            AcceptEvent();
        }
    }

    public override void _Draw()
    {
        var tex = FaceArt.Of(_face, _clothes, Turn);
        var box = new Rect2(Vector2.Zero, Size);
        if (tex == null)
        {
            GlyphDraw.Round(this, box, new Color(0.094f, 0.196f, 0.224f), 6);
            GlyphDraw.Text(this, "☺", new Vector2(0, Size.Y / 2 - Ch / 2), Size.X, Tok("faint"), true, HorizontalAlignment.Center);
            return;
        }
        TextureFilter = FaceArt.Filter(tex, Size);
        FaceArt.Draw(this, tex, box);
        if (_hover)
        {
            const string hint = "◄ drag to turn ►";
            var col = Tok("dim");
            col.A = 0.85f;
            GlyphDraw.Text(this, hint, new Vector2(0, Size.Y - Ch * 1.2f), Size.X, col, false, HorizontalAlignment.Center);
        }
    }
}

/// <summary>Dev view (<c>--faces[=look[:count[:from]]]</c>, looks: dwarves, aliens, kaijin, homunculi, pips, kani, or
/// <c>reference</c> for the handoff's own dwarf): faces of a look in a grid at whole-number scale, each named;
/// <c>--faces-turns</c> shows each from its three turns.</summary>
public partial class FaceGallery : Control
{
    private readonly string _look;
    private readonly int _race;
    private readonly int _count = 12, _from;
    private readonly bool _turns;

    private readonly string? _out;
    private bool _saved;

    public FaceGallery(string look, bool turns = false, string? saveTo = null)
    {
        _out = saveTo;
        var spec = look.Split(':');
        _look = spec[0].Length == 0 ? "dwarves" : spec[0];
        if (spec.Length > 1 && int.TryParse(spec[1], out int n)) _count = Math.Clamp(n, 1, 200);
        if (spec.Length > 2 && int.TryParse(spec[2], out int from)) _from = from;
        _turns = turns;
        string raceLook = _look switch { "homunculi" => "dwarves", "pips" => "aliens", "kani" => "kaijin", "reference" => "dwarves", _ => _look };
        for (int r = 0; r < Colony.Core.Industry.Catalog.Races.Count; r++)
            if (Colony.Core.Industry.Catalog.Race(r).Look == raceLook) { _race = r; break; }
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        TextureFilter = TextureFilterEnum.Nearest;
    }
    public FaceGallery() : this("") { }

    private Face FaceAt(int i) => _look == "reference" ? FaceLooks.Reference() : Faces.Of(Faces.Roll(0xFACE5, i, 0), _look, child: i % 17 == 16);

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), GlyphTheme.Tok("bg"));
        int per = _turns ? 3 : 1;
        int items = _count * per;
        int cols = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(items * Size.X / Size.Y / 0.85f))), rows = (items + cols - 1) / cols;
        float w = Size.X / cols, h = Size.Y / rows;
        int fs = Math.Max(10, (int)Math.Min(16, h * 0.04f));
        for (int k = 0; k < items; k++)
        {
            int i = _from + k / per;
            float x = k % cols * w, y = k / cols * h;
            var face = FaceAt(i);
            var clothes = new Color((face.Colours[3] << 8) | 0xffu);
            int turn = _turns ? FacePainter.Front + k % per : FacePainter.Front;
            var tex = FaceArt.Of(face, clothes, turn);
            FaceArt.Draw(this, tex, new Rect2(x + 2, y + 2, w - 4, h - fs * 1.6f - 4));
            if (_out is { Length: > 0 } && !_saved && tex != null)
            {
                DirAccess.MakeDirRecursiveAbsolute(_out);
                var img = tex.GetImage();
                img.ClearMipmaps();
                img.SavePng($"{_out}/{_look}_{i}_{turn}.png");
            }
            if (k % per != 0) continue;
            string name = (_look == "reference" ? "Ulfin Slatekeg" : NameGenerator.Generate(_race, 0xFACE5, i)) + (face.Folk ? "" : face.Child ? " (child)" : face.Female ? " ♀" : " ♂");
            DrawString(GlyphTheme.Regular, new Vector2(x, y + h - fs * 0.5f), name, HorizontalAlignment.Center, w * per, fs, GlyphTheme.Tok("dim"));
        }
        _saved = true;
    }
}
