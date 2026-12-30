using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Agents;
using Godot;

namespace ColonyGame;

/// <summary>
/// The mending rite at its circle (docs/design/injuries.md, Mending rites): once the patient lies in the circle a faint ring
/// glows round it; while the alchemist works the rite the ring burns bright and turns, a column of light stands over the
/// patient and motes spiral up through it. In the colony's race's colour (dwarves' rune fire, aliens' starlight, kaijin's
/// tide-glow). Purely a view: it reads the rites and their alchemists each frame (there are only ever a few).
/// </summary>
public partial class RiteView : Node3D
{
    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private readonly Dictionary<int, (Node3D Root, MeshInstance3D Ring, MeshInstance3D Column, MeshInstance3D[] Motes, StandardMaterial3D Glow)> _shown = new();
    private const int Motes = 10;
    private float _time;

    public void Initialize(ColonySim sim, WorldView world)
    {
        _sim = sim;
        _world = world;
    }

    private static Color RaceGlow(int race) => race switch
    {
        1 => new Color(0.55f, 0.85f, 1f),   // aliens: starlight
        2 => new Color(0.4f, 1f, 0.8f),     // kaijin: tide-glow
        _ => new Color(1f, 0.62f, 0.25f),   // dwarves: rune fire
    };

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        _time += (float)delta;
        var live = new HashSet<int>();
        foreach (var rite in _sim.Rites.All)
        {
            if (!rite.Placed || _sim.Rooms.ById(rite.Room) is not { } room || Rites.Circle(room) is not { } circle) continue;
            var at = circle.Origin;
            if (at.Z > _world.ViewLevel + 1 || Veil.Hides(_sim.World, at)) continue;
            live.Add(rite.Id);
            if (!_shown.TryGetValue(rite.Id, out var fx)) _shown[rite.Id] = fx = Make(RaceGlow(_sim.Factions[rite.Faction].Race));
            bool worked = false;
            foreach (var c in _sim.Colonists)
                if (c.Id == rite.Alchemist) { worked = c.Task == ColonistTask.Rite && c.State == ColonistState.Working; break; }
            fx.Root.Position = new Vector3(at.X + 0.5f, at.Z + 0.03f, at.Y + 0.5f);
            float pulse = 0.5f + 0.5f * Mathf.Sin(_time * (worked ? 4f : 1.5f));
            fx.Ring.Rotation = new Vector3(0, _time * (worked ? 1.6f : 0.25f), 0);
            float ring = worked ? 1f + 0.06f * pulse : 0.92f;
            fx.Ring.Scale = new Vector3(ring, 1, ring);
            fx.Glow.Emission = fx.Glow.AlbedoColor;
            fx.Glow.EmissionEnergyMultiplier = worked ? 2.2f + 1.6f * pulse : 0.5f + 0.4f * pulse;
            fx.Column.Visible = worked;
            if (worked) fx.Column.Scale = new Vector3(0.9f + 0.1f * pulse, 1, 0.9f + 0.1f * pulse);
            for (int i = 0; i < Motes; i++)
            {
                var m = fx.Motes[i];
                m.Visible = worked;
                if (!worked) continue;
                float t = (_time * 0.45f + i / (float)Motes) % 1f; // each rises, then starts again at the floor
                float a = i * 2.4f + _time * 2.2f + t * 5f;
                float r = 0.42f * (1 - 0.6f * t);
                m.Position = new Vector3(Mathf.Cos(a) * r, 0.05f + t * 1.6f, Mathf.Sin(a) * r);
                float s = 0.06f * (1 - t) + 0.02f;
                m.Scale = new Vector3(s, s, s) / 0.06f;
            }
        }
        foreach (int id in new List<int>(_shown.Keys))
            if (!live.Contains(id)) { _shown[id].Root.QueueFree(); _shown.Remove(id); }
    }

    private (Node3D, MeshInstance3D, MeshInstance3D, MeshInstance3D[], StandardMaterial3D) Make(Color colour)
    {
        var glow = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            AlbedoColor = colour with { A = 0.9f },
            EmissionEnabled = true,
            Emission = colour,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        var column = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            AlbedoColor = colour with { A = 0.22f },
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        var root = new Node3D { Name = "Rite" };
        var ring = new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = 0.40f, OuterRadius = 0.47f, Rings = 32, RingSegments = 6 }, MaterialOverride = glow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        root.AddChild(ring);
        var inner = new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = 0.22f, OuterRadius = 0.25f, Rings = 24, RingSegments = 4 }, MaterialOverride = glow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        ring.AddChild(inner);
        var col = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.3f, BottomRadius = 0.44f, Height = 1.8f, RadialSegments = 20, CapTop = false, CapBottom = false },
            MaterialOverride = column, Position = new Vector3(0, 0.9f, 0), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false,
        };
        root.AddChild(col);
        var motes = new MeshInstance3D[Motes];
        var moteMesh = new SphereMesh { Radius = 0.06f, Height = 0.12f, RadialSegments = 6, Rings = 3 };
        for (int i = 0; i < Motes; i++)
        {
            motes[i] = new MeshInstance3D { Mesh = moteMesh, MaterialOverride = glow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
            root.AddChild(motes[i]);
        }
        AddChild(root);
        return (root, ring, col, motes, glow);
    }
}
