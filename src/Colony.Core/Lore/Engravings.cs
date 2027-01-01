using Colony.Core.World;

namespace Colony.Core.Lore;

/// <summary>An engraved stone: its design (a seed the view grows a symmetric pattern from), how well it was cut (0..4, by the
/// engraver's Artistry), the colony that cut it and when.</summary>
public readonly record struct Engraving(int Design, int Quality, int Faction, long Tick);

/// <summary>
/// Engravings (docs/design/culture.md, Engravings): designs cut into stone blocks and the faces of rock, by colonists on an
/// engrave order (<see cref="Orders.DesignationKind.Engrave"/>), training Artistry. Each is a seed the view grows a
/// symmetric pattern from (finer and richer the better the engraver); it raises the grandeur of the rooms it faces, and
/// is lost with its stone. Saved and hashed in the order cut.
/// </summary>
public sealed class Engravings
{
    private readonly VoxelWorld _world;
    private readonly Dictionary<TilePos, Engraving> _at = new();
    private readonly List<TilePos> _order = new(); // the order cut (saves and hashes never read the dictionary's order)

    public Engravings(VoxelWorld world)
    {
        _world = world;
        world.GroundLost += Lost;
    }

    /// <summary>Bumps on every change (views redraw).</summary>
    public int Version { get; private set; }
    public int Count => _order.Count;
    public IReadOnlyList<TilePos> Cells => _order;

    public bool TryGet(TilePos p, out Engraving e) => _at.TryGetValue(p, out e);
    public bool Has(TilePos p) => _at.ContainsKey(p);

    /// <summary>Whether a tile can be engraved: a stone block or bare rock (not soil, ore or gems), with a face open to the air
    /// beside or above it, not engraved already.</summary>
    public bool CanEngrave(TilePos p)
    {
        if (!_world.InBounds(p) || _at.ContainsKey(p)) return false;
        if (_world.Get(p) is not (TileType.Wall or TileType.Stone) || _world.IsBedrock(p)) return false;
        return Exposed(_world, p);
    }

    /// <summary>A face of the tile open to the air (beside it or above it).</summary>
    public static bool Exposed(VoxelWorld world, TilePos p)
    {
        foreach (var n in (ReadOnlySpan<TilePos>)[p.Offset(1, 0, 0), p.Offset(-1, 0, 0), p.Offset(0, 1, 0), p.Offset(0, -1, 0), p.Offset(0, 0, 1)])
            if (world.InBounds(n) && !TileInfo.IsSolid(world.Get(n))) return true;
        return false;
    }

    /// <summary>Cuts a design into the stone (its seed from the tick and the cell: deterministic).</summary>
    internal void Carve(TilePos p, int quality, int faction, long tick)
    {
        if (!_world.InBounds(p) || !TileInfo.IsSolid(_world.Get(p))) return;
        int design = (int)(((uint)(p.X * 73856093) ^ (uint)(p.Y * 19349663) ^ (uint)(p.Z * 83492791) ^ (uint)(tick * 2654435761L)) & 0x7fffffff);
        if (!_at.ContainsKey(p)) _order.Add(p);
        _at[p] = new Engraving(design, Math.Clamp(quality, 0, 4), faction, tick);
        Version++;
    }

    /// <summary>The stone went (dug, caved in, taken down): its engraving with it.</summary>
    private void Lost(TilePos p)
    {
        if (!_at.ContainsKey(p) || TileInfo.IsSolid(_world.Get(p))) return;
        _at.Remove(p);
        _order.Remove(p);
        Version++;
    }

    /// <summary>What an engraving adds to the grandeur of a room it faces (by quality).</summary>
    public static float Grandeur(Engraving e) => Balance.EngraveGrandeur + e.Quality * Balance.EngraveGrandeurPerQuality;

    internal long Hash()
    {
        long h = _order.Count;
        foreach (var p in _order)
        {
            var e = _at[p];
            h = h * 1000003 + p.X * 7 + p.Y * 13 + p.Z * 3 + e.Design * 31L + e.Quality * 5 + e.Faction;
        }
        return h;
    }

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_order.Count);
        foreach (var p in _order)
        {
            var e = _at[p];
            Net.SnapIO.Write(w, p); w.Write(e.Design); w.Write((byte)e.Quality); w.Write(e.Faction); w.Write(e.Tick);
        }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _at.Clear();
        _order.Clear();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var p = Net.SnapIO.ReadPos(r);
            var e = new Engraving(r.ReadInt32(), r.ReadByte(), r.ReadInt32(), r.ReadInt64());
            _at[p] = e;
            _order.Add(p);
        }
        Version++;
    }
}
