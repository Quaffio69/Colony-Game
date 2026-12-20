using System.Collections.Generic;
using System.Linq;
using Colony.Core;
using Colony.Core.Items;
using Colony.Core.World;
using Godot;
using static ColonyGame.MeshKit;

namespace ColonyGame;

/// <summary>
/// Item piles, as sprites (<see cref="ItemSprites"/>: each good's simple ASCII sprite standing on its tile, more of them
/// the fuller the pile, turning into its detailed icon as the view zooms into ASCII; the goods in the civilizations' store
/// yards the same way; the old 3D pile models are kept in <c>recycle/</c>), and stockpile zones and farm plots
/// (translucent floor plates). Piles rebuild when <see cref="ItemPiles.LayoutVersion"/> (or the racks, or the yards)
/// change, zones when their version or the view level changes.
/// </summary>
public partial class ItemView : Node3D
{
    public static readonly Color StockpileColor = new(0.35f, 0.75f, 1f, 0.22f);
    public static readonly Color FarmColor = new(0.55f, 0.4f, 0.2f, 0.45f);
    /// <summary>Trade depots: where other colonies' traders deliver.</summary>
    public static readonly Color DepotColor = new(1f, 0.78f, 0.25f, 0.3f);

    public static Color ItemColor(ItemType t) => Rgb(t.Def.Color);

    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private ItemSprites _sprites = null!;
    private MultiMeshInstance3D _zones = null!, _farms = null!, _depots = null!;
    private int _drawnLayout = -1, _drawnZones = -1, _drawnFarms = -1, _drawnLevel = int.MinValue;

    public void Initialize(ColonySim sim, WorldView world)
    {
        _sim = sim;
        _world = world;
        _sprites = new ItemSprites { World = world, Water = sim.Water };
        AddChild(_sprites);
        _zones = Plates(StockpileColor);
        _farms = Plates(FarmColor);
        _depots = Plates(DepotColor);
    }

    private MultiMeshInstance3D Plates(Color color)
    {
        var mmi = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = new PlaneMesh { Size = new Vector2(0.96f, 0.96f), Material = Overlay.Material(color) },
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(mmi);
        return mmi;
    }

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        int level = _world.ViewLevel;

        if (_sim.Items.LayoutVersion != _drawnLayout || _sim.Stockpiles.RackVersion != _drawnRacks || _sim.Civs.GoodsVersion != _drawnGoods || Veil.Revision(_sim.World) != _drawnFound) RedrawPiles();
        int veil = Veil.Revision(_sim.World);
        _sinceVeil += delta;
        bool unveiled = veil != _drawnPlateVeil && _sinceVeil >= 1; // land explored: plates there show (once a second at most)
        if (unveiled) (_drawnPlateVeil, _sinceVeil) = (veil, 0);
        if (_sim.Stockpiles.Version != _drawnZones || level != _drawnLevel || unveiled)
        {
            _drawnZones = _sim.Stockpiles.Version;
            RedrawPlates(_zones, _sim.Stockpiles.Cells.Where(c => !_sim.Stockpiles.IsDepot(c)), level);
            RedrawPlates(_depots, _sim.Stockpiles.DepotCells, level);
        }
        if (_sim.Farms.Version != _drawnFarms || level != _drawnLevel || unveiled)
        {
            _drawnFarms = _sim.Farms.Version;
            RedrawPlates(_farms, _sim.Farms.Cells, level);
        }
        _drawnLevel = level;
    }

    private int _drawnRacks = -1, _drawnGoods = -1, _drawnFound = -1, _drawnPlateVeil = int.MinValue;
    private double _sinceVeil = 1;

    // Where a pile's sprites stand on its tile, by how many show (sim x, y offsets) and how big each is (tiles).
    private static readonly (float X, float Y)[][] Spots =
    [
        [(0f, 0f)],
        [(-0.16f, -0.1f), (0.16f, 0.1f)],
        [(-0.17f, -0.12f), (0.17f, -0.1f), (0f, 0.16f)],
        [(-0.18f, -0.16f), (0.18f, -0.13f), (-0.15f, 0.17f), (0.17f, 0.17f)],
    ];
    // Kept inside the tile: the outer sprites of a full pile reach ~0.4 from its centre (zoom in to read them).
    private static readonly float[] SpotSize = [0.62f, 0.5f, 0.45f, 0.42f];

    private void RedrawPiles()
    {
        _drawnLayout = _sim.Items.LayoutVersion;
        _drawnRacks = _sim.Stockpiles.RackVersion;
        _drawnGoods = _sim.Civs.GoodsVersion;
        _drawnFound = Veil.Revision(_sim.World);
        var slots = _sprites.Slots;
        slots.Clear();
        // On the floor, a quarter-full pile shows one sprite, a full one four; on a storage rack one per shelf it fills.
        void Floor(TilePos p, int type, float fill)
        {
            int n = System.Math.Clamp((int)System.MathF.Ceiling(fill * 4 - 0.01f), 1, 4);
            uint h = (uint)(p.X * 73856093 ^ p.Y * 19349663 ^ p.Z * 83492791);
            for (int i = 0; i < n; i++)
            {
                var (dx, dy) = Spots[n - 1][(i + (int)(h % 4)) % n];
                float jx = ((h >> (i * 4)) & 15) / 15f - 0.5f, jy = ((h >> (i * 4 + 16)) & 15) / 15f - 0.5f;
                slots.Add(new ItemSprites.Slot(new Vector3(p.X + 0.5f + dx + jx * 0.06f, p.Z, p.Y + 0.5f + dy + jy * 0.06f), (ushort)type, SpotSize[n - 1], p.Z));
            }
        }
        foreach (var (p, pile) in _sim.Items.All)
        {
            if (pile.Count <= 0 || Veil.Hides(_sim.World, p)) continue; // (none under the fog of war)
            int limit = ItemInfo.StackLimit(pile.Type);
            if (_sim.Stockpiles.Racks.TryGetValue(p, out var rack))
            {
                int shelves = Stockpiles.Capacity(rack.Levels);
                for (int s = 0, left = pile.Count; s < shelves && left > 0; s++, left -= limit)
                    slots.Add(new ItemSprites.Slot(new Vector3(p.X + 0.5f, p.Z + s * RackView.ShelfStep + (s > 0 ? RackView.BoardThickness : 0), p.Y + 0.5f),
                        pile.Type.Index, 0.3f + 0.16f * Mathf.Min(1f, left / (float)limit), p.Z));
            }
            else Floor(p, pile.Type.Index, pile.Count / (float)limit);
        }
        // The goods in the civilizations' store yards: shown as piles, never items (nobody hauls them).
        foreach (var civ in _sim.Civs.All)
            foreach (var site in civ.Sites)
                foreach (var g in site.Goods)
                    if (g.Type < ItemInfo.TypeCount && !Veil.Hides(_sim.World, g.Cell)) Floor(g.Cell, g.Type, g.Fill / 255f);
        _sprites.Changed();
    }

    private void RedrawPlates(MultiMeshInstance3D mmi, IEnumerable<TilePos> cells, int level)
    {
        var visible = new List<TilePos>();
        foreach (var c in cells)
            if (c.Z <= level + 1 && !Veil.Hides(_sim.World, c)) visible.Add(c); // (none under the fog of war)
        var mm = mmi.Multimesh;
        mm.InstanceCount = visible.Count;
        for (int i = 0; i < visible.Count; i++)
        {
            var c = visible[i];
            mm.SetInstanceTransform(i, new Transform3D(Basis.Identity, new Vector3(c.X + 0.5f, c.Z + 0.02f, c.Y + 0.5f)));
        }
    }

}
