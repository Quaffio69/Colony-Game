using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Industry;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// Colonists and monuments always have a tile on screen. Once the camera is far enough out that one would draw smaller
/// than a glyph cell (or fall between the art pixels), this layer draws it as a glyph cell in the Glyph UI font at its
/// screen position: a colonist ☺ in its colony's colour, a monument its kind's glyph in its room colour. Drawn whatever
/// hides it (the view level's cut, a roof, the far view's symbols), at every zoom out to the whole map.
/// </summary>
public partial class MapMarkers : Control
{
    /// <summary>A colonist gets its marker while a tile is narrower than this on screen (pixels).</summary>
    public const float ColonistBelow = 14f;
    /// <summary>A monument gets its marker while its whole square is narrower than this on screen (pixels).</summary>
    public const float MonumentBelow = 28f;

    private ColonySim _sim = null!;
    private readonly List<(Vector3 At, int Side, string Glyph, Color Color)> _monuments = new();
    private int _roomsVersion = -1;
    private static readonly Color Back = new(0.05f, 0.04f, 0.04f, 0.85f);

    public void Initialize(ColonySim sim)
    {
        _sim = sim;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        var camera = GetViewport().GetCamera3D();
        if (_sim == null || camera == null) return;
        float height = Mathf.Max(1f, GetViewport().GetVisibleRect().Size.Y);
        var screen = GetViewport().GetVisibleRect();
        float tanHalf = Mathf.Tan(Mathf.DegToRad(camera.Fov * 0.5f));
        // Pixels a tile spans at a point: the same everywhere in iso, falling off with distance in perspective.
        float TilePixels(Vector3 at) => camera.Projection == Camera3D.ProjectionType.Orthogonal
            ? height / Mathf.Max(0.001f, camera.Size)
            : height / Mathf.Max(0.001f, 2f * camera.GlobalPosition.DistanceTo(at) * tanHalf);

        var cell = new Vector2(UI.GlyphTheme.Cw, UI.GlyphTheme.Ch);

        void Mark(Vector3 at, string glyph, Color color)
        {
            if (camera.IsPositionBehind(at)) return;
            var p = camera.UnprojectPosition(at);
            if (!screen.Grow(cell.Y).HasPoint(p)) return;
            var box = new Rect2((p - cell / 2).Round(), cell);
            DrawRect(box.Grow(1), Back);
            UI.GlyphDraw.Glyph(this, glyph, box, color, bold: true);
        }

        RefreshMonuments();
        foreach (var (at, side, glyph, color) in _monuments)
            if (TilePixels(at) * side < MonumentBelow) Mark(at, glyph, color);
        foreach (var c in _sim.Colonists)
        {
            if (c.Dead || c.IsFolk || Veil.Hides(_sim.World, c.Position)) continue;
            var at = SimSpace.TileCenter(c.Position);
            if (TilePixels(at) < ColonistBelow) Mark(at, "☺", ColonistView.FactionColor(c.Faction));
        }
    }

    /// <summary>Every monument's middle (over its top floor), size, glyph and colour; rebuilt when the rooms change.</summary>
    private int _found = -1;

    private void RefreshMonuments()
    {
        if (_roomsVersion == _sim.Rooms.Version && _found == Veil.Revision(_sim.World)) return;
        _found = Veil.Revision(_sim.World);
        _roomsVersion = _sim.Rooms.Version;
        _monuments.Clear();
        foreach (var room in _sim.Rooms.All)
        {
            if (room.Type.Culture is not { } kind || room.Cells.Count == 0 || Veil.Hides(_sim.World, room)) continue; // (none on unvisited sky islands)
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue, z = int.MinValue;
            foreach (var c in room.Cells)
            {
                x0 = Mathf.Min(x0, c.X); y0 = Mathf.Min(y0, c.Y); x1 = Mathf.Max(x1, c.X); y1 = Mathf.Max(y1, c.Y); z = Mathf.Max(z, c.Z);
            }
            var middle = new TilePos((x0 + x1) / 2, (y0 + y1) / 2, z + 1);
            _monuments.Add((SimSpace.TileCenter(middle), Mathf.Max(x1 - x0, y1 - y0) + 1, kind.Glyph, RoomView.RoomColor(room.Type) with { A = 1f }));
        }
    }
}
