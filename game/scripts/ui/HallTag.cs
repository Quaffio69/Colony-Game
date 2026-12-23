using System;
using Colony.Core.Agents;
using Colony.Core.Industry;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// "x/x folk" over the folk hall under the mouse (with no tool in hand): how many live there and how many it houses, on a
/// small glass pill above the middle of its hamlet, its edge in the hall's tier colour (warn when full). Drawn under the
/// windows, hidden over the UI, while boxing and in the menu.
/// </summary>
public partial class HallTag : Control
{
    private readonly GameUi _ui;
    private Room? _room;
    private System.Collections.Generic.List<HamletPiece>? _layout;
    private int _tallest = 1;
    private int _roomsVersion = -1;
    private Vector3 _top;
    private string _text = "";
    private Color _edge;
    private Vector2 _at;
    private bool _show, _drawn;

    public HallTag(GameUi ui)
    {
        _ui = ui;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }
    public HallTag() : this(null!) { }

    public override void _Process(double delta)
    {
        bool was = _show;
        var at = _at;
        string text = _text;
        _show = false;
        if (_ui != null && GlyphManager.Instance is { } m && !m.MenuOpen && GetViewport().GetCamera3D() is { } camera)
        {
            var tool = _ui.Tool;
            var sim = _ui.Sim;
            if (tool.Mode == DesignationTool.ToolMode.None && !tool.Selecting && tool.Hovered is { } h && !m.Blocks(GetViewport().GetMousePosition())
                && (tool.IndoorUnderCursor != null ? tool.RoomUnderCursor : sim.Rooms.RoomAt(h.Offset(0, 0, 1))) is { Type.IsHall: true } room
                && sim.Factions[room.Faction].Folk.DistrictOf(room) is { } hall)
            {
                if (room != _room || sim.Rooms.Version != _roomsVersion) Measure(room, sim.Rooms.Version);
                // Over the hamlet's roofs: its tallest house (stories of about half a level).
                var layout = HallFurnishing.Of(sim, hall);
                if (!ReferenceEquals(layout, _layout))
                {
                    _layout = layout;
                    _tallest = 1;
                    foreach (var p in layout)
                        if (p.Kind is HamletKind.House or HamletKind.LongHouse) _tallest = Math.Max(_tallest, p.Stories);
                }
                var top = _top + new Vector3(0, 0.35f + 0.45f * _tallest, 0);
                if (!camera.IsPositionBehind(top))
                {
                    _show = true;
                    _at = camera.UnprojectPosition(top).Round();
                    _text = $"{hall.Count}/{hall.Capacity} folk";
                    var c = hall.TierInfo.Color;
                    _edge = hall.Count >= hall.Capacity ? GlyphTheme.Tok("warn")
                        : new Color(((c >> 16) & 255) / 255f, ((c >> 8) & 255) / 255f, (c & 255) / 255f);
                }
            }
        }
        if (_show != was || (_show && (at != _at || text != _text)) || (_drawn && !_show)) QueueRedraw();
        _drawn = _show;
    }

    /// <summary>The middle of the hall's floor (Godot space, on the floor), cached per room and rooms version.</summary>
    private void Measure(Room room, int version)
    {
        _room = room;
        _roomsVersion = version;
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue, z = int.MinValue;
        foreach (var c in room.Cells)
        {
            x0 = Math.Min(x0, c.X); x1 = Math.Max(x1, c.X);
            y0 = Math.Min(y0, c.Y); y1 = Math.Max(y1, c.Y);
            z = Math.Max(z, c.Z);
        }
        _top = z == int.MinValue ? Vector3.Zero : SimSpace.ToGodot((x0 + x1 + 1) / 2f, (y0 + y1 + 1) / 2f, z);
    }

    public override void _Draw()
    {
        if (!_show) return;
        float cw = GlyphTheme.Cw, ch = GlyphTheme.Ch;
        float w = MathF.Round(GlyphDraw.TextWidth(_text, true) + 2 * cw), h = MathF.Round(ch * 1.3f);
        var box = new Rect2(MathF.Round(_at.X - w / 2), MathF.Round(_at.Y - h), w, h);
        DrawStyleBox(GlyphTheme.Box(new Color(0.07f, 0.06f, 0.05f, 0.88f), h / 2, _edge with { A = 0.85f }), box);
        var ink = GlyphTheme.Tok("hi");
        GlyphDraw.Text(this, _text, box.Position, w, ink, true, HorizontalAlignment.Center, h);
    }
}
