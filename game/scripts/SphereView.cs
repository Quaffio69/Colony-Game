using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// The sphere of a cultural site drawn on the map: its outline grown by its reach (round corners, as
/// <see cref="Culture.InReach"/> measures), a bright band for where its gifts reach now, a faint one for its next rank,
/// and a light wash inside. Shown for the site selected or pointed at, and, with a cultural site's room tool in hand,
/// for every one of the player's sites of that kind (to see where a new one would add). Drawn over the terrain (no depth
/// test) at the site's floor level, so it reads like a map overlay; rebuilt only when what it shows changes.
/// </summary>
public partial class SphereView : Node3D
{
    private ColonySim _sim = null!;
    private DesignationTool _tool = null!;
    private SelectionView _selection = null!;
    private System.Func<int> _player = null!;
    private MeshInstance3D _mesh = null!;
    private ImmediateMesh _im = null!;
    private StandardMaterial3D _mat = null!;
    private string _drawn = "";

    public void Initialize(ColonySim sim, DesignationTool tool, SelectionView selection, System.Func<int> player)
    {
        _sim = sim;
        _tool = tool;
        _selection = selection;
        _player = player;
        _im = new ImmediateMesh();
        _mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            NoDepthTest = true,
            VertexColorUseAsAlbedo = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            RenderPriority = 2,
        };
        _mesh = new MeshInstance3D { Mesh = _im, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, MaterialOverride = _mat };
        AddChild(_mesh);
    }

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        var shown = new List<(FolkSite Site, bool Focus)>();
        FolkSite? focus = null;
        if (_selection.Current is PickRoom { Room: { Type.IsCulture: true } sel }) focus = SiteOf(sel);
        else if (_tool.Mode == DesignationTool.ToolMode.None && _tool.Hovered is { } h && _sim.Rooms.RoomAt(h.Offset(0, 0, 1)) is { Type.IsCulture: true } hover)
            focus = SiteOf(hover);
        if (focus != null) shown.Add((focus, true));
        if (_tool.Mode == DesignationTool.ToolMode.Room && _tool.Workshop.IsCulture)
        {
            var folk = _sim.Factions[System.Math.Clamp(_player(), 0, _sim.Factions.Count - 1)].Folk;
            foreach (var s in folk.Sites)
                if (s.Room.Type == _tool.Workshop && s != focus) shown.Add((s, false));
        }
        string key = _sim.Rooms.Version + ":" + string.Join(",", shown.ConvertAll(x => $"{x.Site.Room.Id}{(x.Focus ? "*" : "")}"));
        if (key == _drawn) return;
        _drawn = key;
        _im.ClearSurfaces();
        if (shown.Count == 0) return;
        _im.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        foreach (var (site, isFocus) in shown)
        {
            var color = MeshKit.Rgb(site.Room.Type.Color);
            var (lo, hi) = Box(site.Room);
            float y = lo.Z + 0.08f;
            int reach = site.Reach;
            if (reach == 0) // no station built yet: only a faint ring where its sphere will reach
                Band(lo, hi, Culture.Reach(site.Rank), y, 0.18f, color with { A = isFocus ? 0.35f : 0.2f });
            else
            {
                Fill(lo, hi, reach, y, color with { A = isFocus ? 0.07f : 0.04f });
                Band(lo, hi, reach, y, 0.35f, color with { A = isFocus ? 0.85f : 0.45f });
            }
            if (isFocus && reach > 0 && site.Rank < Culture.MaxRank)
                Band(lo, hi, Culture.Reach(site.Rank + 1), y, 0.18f, color with { A = 0.3f }); // where the next rank would reach
            Band(lo, hi, 0, y, 0.15f, color with { A = isFocus ? 0.9f : 0.5f }); // its own outline
        }
        _im.SurfaceEnd();
    }

    private FolkSite? SiteOf(Colony.Core.Industry.Room room) => _sim.Factions[room.Faction].Folk.SiteOf(room);

    private static (TilePos Lo, TilePos Hi) Box(Colony.Core.Industry.Room room)
    {
        int x0 = int.MaxValue, y0 = int.MaxValue, z0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
        foreach (var c in room.Cells)
        {
            x0 = System.Math.Min(x0, c.X); y0 = System.Math.Min(y0, c.Y); z0 = System.Math.Min(z0, c.Z);
            x1 = System.Math.Max(x1, c.X); y1 = System.Math.Max(y1, c.Y);
        }
        return (new TilePos(x0, y0, z0), new TilePos(x1, y1, z0));
    }

    /// <summary>The outline of the box (cell edges) grown by <paramref name="r"/>: straight sides and quarter circles.</summary>
    private static List<Vector2> Outline(TilePos lo, TilePos hi, float r)
    {
        float x0 = lo.X, y0 = lo.Y, x1 = hi.X + 1, y1 = hi.Y + 1;
        var pts = new List<Vector2>();
        int seg = System.Math.Clamp((int)(r / 2), 2, 24);
        (float cx, float cy, float a0)[] corners = [(x1, y1, 0), (x0, y1, Mathf.Pi / 2), (x0, y0, Mathf.Pi), (x1, y0, 1.5f * Mathf.Pi)];
        foreach (var (cx, cy, a0) in corners)
            for (int i = 0; i <= seg; i++)
            {
                float a = a0 + Mathf.Pi / 2 * i / seg;
                pts.Add(new Vector2(cx + r * Mathf.Cos(a), cy + r * Mathf.Sin(a)));
            }
        return pts;
    }

    private void Band(TilePos lo, TilePos hi, float r, float y, float width, Color color)
    {
        var outer = Outline(lo, hi, r + width / 2);
        var inner = Outline(lo, hi, System.Math.Max(0, r - width / 2));
        for (int i = 0; i < outer.Count; i++)
        {
            int j = (i + 1) % outer.Count;
            Tri(outer[i], outer[j], inner[i], y, color);
            Tri(inner[i], outer[j], inner[j], y, color);
        }
    }

    private void Fill(TilePos lo, TilePos hi, float r, float y, Color color)
    {
        var pts = Outline(lo, hi, r);
        var c = new Vector2((lo.X + hi.X + 1) / 2f, (lo.Y + hi.Y + 1) / 2f);
        for (int i = 0; i < pts.Count; i++) Tri(c, pts[i], pts[(i + 1) % pts.Count], y, color);
    }

    private void Tri(Vector2 a, Vector2 b, Vector2 c, float y, Color color)
    {
        foreach (var p in new[] { a, b, c })
        {
            _im.SurfaceSetColor(color);
            _im.SurfaceAddVertex(new Vector3(p.X, y, p.Y)); // sim (x, y, z) -> Godot (x, z, y)
        }
    }
}
