using System.Collections.Generic;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// Draws the folk: little figures in their tier's colour milling about in every hall (one per folk, up to the
/// hall's <see cref="Balance.FolkPerCell"/> a cell), and the crowds on the move (newcomers walking in from the road,
/// leavers in grey walking out), one figure per folk on each tile of the flow field. One MultiMesh for all of them; a
/// shader bobs and sways each figure (its phase in the instance's custom data), so the CPU only rebuilds the
/// instances when the folk or the view level change. A tile on the road holds up to three, so a jam shows as a packed queue.
/// </summary>
public partial class FolkView : Node3D
{
    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private MultiMeshInstance3D _figures = null!;
    private int _version = -1, _flow = -1, _level = -1, _factions = -1;
    private readonly Dictionary<int, (int Version, List<TilePos> Cells)> _cells = new();

    private const string ShaderCode = @"
shader_type spatial;
render_mode cull_back;
uniform vec3 skin : source_color = vec3(0.86, 0.69, 0.55);
varying float head;
void vertex() {
    head = step(0.33, VERTEX.y);
    float phase = INSTANCE_CUSTOM.x * 6.2832;
    float pace = INSTANCE_CUSTOM.y;            // 0: idling in a hall, 1: walking
    float t = TIME * mix(1.6, 9.0, pace) + phase;
    VERTEX.y += abs(sin(t)) * mix(0.015, 0.05, pace);
    VERTEX.x += sin(t * 0.37) * 0.05 * (1.0 - pace) * step(0.0, VERTEX.y);
}
void fragment() {
    ALBEDO = mix(COLOR.rgb, skin, head);
    ROUGHNESS = 0.85;
}";

    public void Initialize(ColonySim sim, WorldView world)
    {
        _sim = sim;
        _world = world;
        var mat = new ShaderMaterial { Shader = new Shader { Code = ShaderCode } };
        var p = new MeshKit.Parts();
        p.Add(MeshKit.Cone(0.1f, 0.06f, 0.3f, 8), 0, 0.15f, 0, mat); // body (tier colour)
        p.Add(MeshKit.Ball(0.065f, 0.13f, 8), 0, 0.38f, 0, mat);   // head (skin)
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            UseCustomData = true,
            Mesh = MeshKit.Compose(p),
            InstanceCount = 1024,
            VisibleInstanceCount = 0,
        };
        _figures = new MultiMeshInstance3D { Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.On };
        AddChild(_figures);
    }

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        int version = 0, flow = 0;
        foreach (var f in _sim.Factions) { version += f.Folk.Version + f.Guilds.Version * 7919; flow += f.Folk.FlowVersion; }
        if (version == _version && flow == _flow && _world.ViewLevel == _level && _sim.Factions.Count == _factions) return;
        (_version, _flow, _level, _factions) = (version, flow, _world.ViewLevel, _sim.Factions.Count);
        Rebuild();
    }

    private static readonly Color Leaving = new(0.55f, 0.55f, 0.58f);

    private void Rebuild()
    {
        var mm = _figures.Multimesh;
        int top = _world.ViewLevel + 1, n = 0;
        var arriving = Rgb(Colony.Core.Industry.Catalog.FolkTiers[0].Color).Lightened(0.15f);

        void Put(TilePos cell, int slot, Color color, bool walking)
        {
            if (n >= mm.InstanceCount) mm.InstanceCount = mm.InstanceCount * 2;
            float h1 = Colony.Core.Procedural.Noise.Hash(cell.X, cell.Y, cell.Z * 7 + slot, 0xF01C);
            float h2 = Colony.Core.Procedural.Noise.Hash(cell.X, cell.Y, cell.Z * 7 + slot, 0xF01D);
            // Three to a tile, spread round its middle: never on top of one another.
            float a = (slot + h1 * 0.6f) * Mathf.Tau / 3f, r = 0.22f + 0.1f * h2;
            var at = new Vector3(cell.X + 0.5f + Mathf.Cos(a) * r, cell.Z, cell.Y + 0.5f + Mathf.Sin(a) * r);
            var basis = new Basis(Vector3.Up, h2 * Mathf.Tau).Scaled(Vector3.One * (0.9f + 0.2f * h1));
            mm.SetInstanceTransform(n, new Transform3D(basis, at));
            mm.SetInstanceColor(n, color);
            mm.SetInstanceCustomData(n, new Color(h1, walking ? 1 : 0, 0, 0));
            n++;
        }

        foreach (var faction in _sim.Factions)
        {
            var folk = faction.Folk;
            foreach (var d in folk.Districts)
            {
                if (d.Count == 0) continue;
                var cells = CellsOf(d.Room);
                var color = Rgb(d.TierInfo.Color);
                int shown = System.Math.Min(d.Count, cells.Count * Balance.FolkPerCell);
                for (int k = 0; k < shown; k++)
                {
                    var cell = cells[k % cells.Count];
                    if (cell.Z > top) continue;
                    Put(cell, k / cells.Count, color, false);
                }
            }
            // Guild crews: a figure beside each cell of a crewed machine (on free floor next to it), busy while a batch
            // is under way.
            foreach (var room in _sim.Rooms.All)
            {
                if (!room.Chartered || room.Faction != faction.Id) continue;
                foreach (var m in room.Parts)
                {
                    if (!m.GuildStaffed && m.GuildLeft == 0) continue;
                    var tier = Colony.Core.Industry.Catalog.FolkTiers.FirstOrDefault(t => t.Education >= (m.Recipe?.Education ?? 0)) ?? Colony.Core.Industry.Catalog.FolkTiers[0];
                    var color = Rgb(tier.Color);
                    foreach (var cell in CrewSpots(m))
                        if (cell.Z <= top) Put(cell, 1, color, m.GuildLeft > 0);
                }
            }
            foreach (var (cell, travel, leave) in folk.Movers())
            {
                if (cell.Z > top) continue;
                int coming = (travel + Folk.Unit / 2) / Folk.Unit, going = (leave + Folk.Unit / 2) / Folk.Unit;
                int slot = 0;
                for (int k = 0; k < coming && slot < 3; k++) Put(cell, slot++, arriving, true);
                for (int k = 0; k < going && slot < 3; k++) Put(cell, slot++, Leaving, true);
            }
        }
        mm.VisibleInstanceCount = n;
    }

    private readonly Dictionary<int, (int Version, List<TilePos> Cells)> _crewSpots = new();
    private static readonly (int X, int Y)[] Beside = [(0, 1), (0, -1), (1, 0), (-1, 0)];

    /// <summary>Where a machine's crew stands: for each of its cells, the first free floor cell of its room beside it.</summary>
    private List<TilePos> CrewSpots(Colony.Core.Industry.Part m)
    {
        if (_crewSpots.TryGetValue(m.Id, out var c) && c.Version == _sim.Rooms.Version) return c.Cells;
        var spots = new List<TilePos>();
        foreach (var cell in m.Cells)
            foreach (var (dx, dy) in Beside)
            {
                var q = new TilePos(cell.X + dx, cell.Y + dy, cell.Z);
                if (_sim.Rooms.RoomAt(q) != m.Room || _sim.Rooms.PartAt(q) != null || spots.Contains(q)) continue;
                spots.Add(q);
                break;
            }
        _crewSpots[m.Id] = (_sim.Rooms.Version, spots);
        return spots;
    }

    /// <summary>A hall's floor cells in a scattered but stable order, so the figures spread over it as it fills.</summary>
    private List<TilePos> CellsOf(Colony.Core.Industry.Room room)
    {
        if (_cells.TryGetValue(room.Id, out var c) && c.Version == _sim.Rooms.Version) return c.Cells;
        var cells = room.Cells.OrderBy(p => Colony.Core.Procedural.Noise.Hash(p.X, p.Y, p.Z, 0xF01E)).ToList();
        _cells[room.Id] = (_sim.Rooms.Version, cells);
        return cells;
    }

    private static Color Rgb(uint rgb) => MeshKit.Rgb(rgb);
}
