using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Nature;

/// <summary>
/// Farm plots: zoned floor cells that grow one crop each (wheat and herbs on grass or soil, glowcaps on any
/// floor under a roof). Farms run themselves: every <see cref="GrowInterval"/> ticks all plots grow at once
/// (one flora rebuild per region, not one per plant), empty plots get a Sow order and fully grown crops a
/// Gather order, which colonists take like any designation. Harvesting removes the crop and leaves its yield;
/// the plot is then sown again. Deterministic: plots are processed in the order they were zoned.
/// </summary>
public sealed class Farms
{
    public const int GrowInterval = 100;

    private readonly VoxelWorld _world;
    private readonly Dictionary<TilePos, PlantKind> _plots = new();
    private readonly List<TilePos> _order = new();
    private readonly Owners _owners = new();

    /// <summary>The faction whose plot this is (its sow and harvest orders are theirs).</summary>
    public int OwnerOf(TilePos p) => _owners.Of(p);

    public Farms(VoxelWorld world) => _world = world;

    public int Version { get; private set; }
    public int Count => _plots.Count;
    public IReadOnlyList<TilePos> Cells => _order;
    public bool Contains(TilePos p) => _plots.ContainsKey(p);
    public bool TryGet(TilePos p, out PlantKind crop) => _plots.TryGetValue(p, out crop);

    /// <summary>Whether a faction tends its plots itself (a civilization: sown and reaped without orders). Set by <see cref="ColonySim"/>.</summary>
    public Func<int, bool>? Tended { get; set; }

    /// <summary>Units of an item a faction holds (set by <see cref="ColonySim"/>): what harvest limits are measured against.</summary>
    public Func<Items.ItemType, int, int>? Stock { get; set; }

    // Harvest limits: per faction, per crop (index in Crops), the stock of its yield at which no more is harvested (0: none).
    private readonly Dictionary<int, int[]> _limits = new();

    /// <summary>
    /// A colony's harvest limit for a crop: once it holds this many of the crop's yield, its ripe crops are left standing
    /// (no harvest orders, so no resowing either) until stock falls below it; 0 is no limit. One number a crop for the
    /// whole colony, as fields grow huge (a player found farms had no balance: grain piled up while flax was short).
    /// </summary>
    public int LimitOf(int faction, PlantKind crop) =>
        _limits.TryGetValue(faction, out var l) && Array.IndexOf(Crops, crop) is var i and >= 0 ? l[i] : 0;

    public bool SetLimit(int faction, PlantKind crop, int limit)
    {
        int i = Array.IndexOf(Crops, crop);
        if (i < 0) return false;
        if (!_limits.TryGetValue(faction, out var l)) _limits[faction] = l = new int[Crops.Length];
        l[i] = Math.Max(0, limit);
        Version++;
        return true;
    }

    /// <summary>
    /// A plot of a colony's crop was harvested: once that brings it to its limit, the crop's harvest orders nobody has
    /// taken are withdrawn at once (the rounds alone let a field ripening together overshoot by the whole field).
    /// </summary>
    internal void Harvested(int faction, PlantKind crop, Designations orders)
    {
        if (!Enough(faction, crop)) return;
        foreach (var cell in _order)
            if (_plots[cell] == crop && _owners.Of(cell) == faction && orders.TryGet(cell, out var kind) && kind == DesignationKind.Gather && !orders.IsClaimed(cell))
                orders.Cancel(cell);
    }

    /// <summary>Whether a faction holds its harvest limit of a crop's yield.</summary>
    public bool Enough(int faction, PlantKind crop)
    {
        int limit = LimitOf(faction, crop);
        return limit > 0 && PlantInfo.Harvest(crop) is { } yield && Stock is not null && Stock(yield, faction) >= limit;
    }

    /// <summary>Cells farms may not claim (rooms, stockpiles). Set by <see cref="ColonySim"/>.</summary>
    public Func<TilePos, bool>? IsBlocked { get; set; }

    /// <summary>Crops a plot can grow.</summary>
    public static readonly PlantKind[] Crops = { PlantKind.Wheat, PlantKind.Herbs, PlantKind.Glowcap, PlantKind.Flax, PlantKind.BerryBush, PlantKind.Kelp, PlantKind.Oysters, PlantKind.Shoal };

    /// <summary>Whether a plot's crop grows where it stands: anything on land, but the water's crops (<see cref="PlantInfo.IsAquatic"/>)
    /// only with water at least half way up the cell (a lake or sea bed, a flooded pond). Without water to ask (a bare
    /// world in tests), never.</summary>
    public static bool Suits(Fluids.Water? water, TilePos cell, PlantKind crop) =>
        !PlantInfo.IsAquatic(crop) || water is not null && water.MassAt(cell) >= Fluids.Water.Full / 2;

    /// <summary>Zones the floor in the box between two ground tiles for <paramref name="crop"/>. Returns how many cells.</summary>
    public int AddFloorBox(PlantKind crop, TilePos a, TilePos b, int faction = 0)
    {
        if (!PlantInfo.IsFarmable(crop)) throw new ArgumentException($"{crop} is not a crop", nameof(crop));
        int n = 0;
        ForBox(a, b, p =>
        {
            var cell = p.Offset(0, 0, 1);
            if (!TileInfo.IsSolid(_world.Get(p)) || _plots.ContainsKey(cell) || IsBlocked?.Invoke(cell) == true) return;
            if (!PlantInfo.CanGrowAt(_world, cell, crop)) return;
            _plots[cell] = crop;
            _owners.Set(cell, faction);
            _order.Add(cell);
            n++;
        });
        if (n > 0) Version++;
        return n;
    }

    /// <summary>Plots of one faction whose columns lie in a box pass to another (a site taken in war). Returns how many.</summary>
    public int SetOwner(int x0, int y0, int x1, int y1, int from, int to)
    {
        int n = 0;
        foreach (var c in _order)
            if (c.X >= x0 && c.X <= x1 && c.Y >= y0 && c.Y <= y1 && _owners.Of(c) == from) { _owners.Set(c, to); n++; }
        if (n > 0) Version++;
        return n;
    }

    /// <summary>Removes plots standing on (or in) the box. Returns how many. Crops already growing stay until harvested or cleared.</summary>
    public int RemoveBox(TilePos a, TilePos b, int faction = Owners.Any)
    {
        int n = 0;
        ForBox(a, b, p =>
        {
            foreach (var c in new[] { p.Offset(0, 0, 1), p })
                if (_plots.ContainsKey(c) && _owners.Matches(c, faction) && _plots.Remove(c))
                {
                    _order.Remove(c);
                    _owners.Clear(c);
                    n++;
                }
        });
        if (n > 0) Version++;
        return n;
    }

    /// <summary>Plants the plot's crop at <paramref name="cell"/> (a Sow order was completed).</summary>
    internal bool Sow(TilePos cell, Flora flora)
    {
        if (!_plots.TryGetValue(cell, out var crop) || flora.TryGet(cell, out _)) return false;
        byte variant = (byte)(Procedural.Noise.Hash(cell.X, cell.Y, cell.Z, 0xFA2) * 255);
        return flora.Add(new Plant(cell, crop, 0, variant));
    }

    /// <summary>Grows every plot's crop and places Sow and Gather orders. Call once per tick. A tended plot (a
    /// civilization's) is sown at once and reaped a patch at a time once ripe (a roll a round), no orders.</summary>
    internal void Tick(long tick, Flora flora, Designations orders, Fluids.Water? water = null)
    {
        if (tick % GrowInterval != 0 || _order.Count == 0) return;
        long round = tick / GrowInterval;
        // Harvest limits, looked up once a round per colony and crop (a colony's stock, not a scan per plot).
        Dictionary<(int, PlantKind), bool>? enough = null;
        bool StockedUp(int owner, PlantKind crop)
        {
            if (_limits.Count == 0) return false;
            enough ??= new();
            if (!enough.TryGetValue((owner, crop), out bool e)) enough[(owner, crop)] = e = Enough(owner, crop);
            return e;
        }
        foreach (var cell in _order)
        {
            var crop = _plots[cell];
            int owner = _owners.Of(cell);
            bool tended = owner != 0 && Tended?.Invoke(owner) == true;
            if (!flora.TryGet(cell, out var plant))
            {
                if (tended) { if (PlantInfo.CanGrowAt(_world, cell, crop) && Suits(water, cell, crop)) Sow(cell, flora); }
                else if (!orders.Contains(cell) && PlantInfo.CanGrowAt(_world, cell, crop) && Suits(water, cell, crop)) orders.Designate(cell, DesignationKind.Sow, owner);
                continue;
            }
            if (!PlantInfo.IsFarmable(plant.Kind)) continue; // a wild plant got there first; leave it
            if (plant.Growth < 255)
            {
                if (!Suits(water, cell, plant.Kind)) continue; // a weir or kelp bed run dry: it waits for the water
                int ticks = PlantInfo.GrowTicks(plant.Kind);
                if (water is not null && Irrigated(water, cell)) ticks = (int)(ticks / Balance.IrrigationSpeed); // irrigated plots grow faster
                int step = GrowthStep(round, ticks);
                flora.Update(plant with { Growth = (byte)Math.Min(255, plant.Growth + step) });
            }
            else if (tended) { if (Procedural.Noise.Hash(cell.X, cell.Y, (int)round, 0x4ea9) < ReapChance) flora.Remove(cell, out _); }
            else if (StockedUp(owner, crop))
            {
                // Stocked up: left standing ripe; a harvest order nobody has taken yet is withdrawn.
                if (orders.TryGet(cell, out var kind) && kind == DesignationKind.Gather && !orders.IsClaimed(cell)) orders.Cancel(cell);
            }
            else if (!orders.Contains(cell)) orders.Designate(cell, DesignationKind.Gather, owner);
        }
    }

    /// <summary>Chance a round that a ripe tended crop is reaped (it stands ripe a while, then goes a patch at a time).</summary>
    public const float ReapChance = 0.06f;

    /// <summary>
    /// Growth gained in growth round <paramref name="round"/> by a crop taking <paramref name="growTicks"/>: the exact
    /// share, its fractions spread over rounds (a byte of growth can't hold them), so slow crops keep their true pace.
    /// </summary>
    public static int GrowthStep(long round, int growTicks)
    {
        long per = 255L * GrowInterval;
        return (int)((round + 1) * per / growTicks - round * per / growTicks);
    }

    /// <summary>Water within <see cref="IrrigationRadius"/> tiles, on the plot's level or the one below (a ditch beside it).</summary>
    public static bool Irrigated(Fluids.Water water, TilePos cell)
    {
        for (int dz = -1; dz <= 0; dz++)
        for (int dy = -IrrigationRadius; dy <= IrrigationRadius; dy++)
        for (int dx = -IrrigationRadius; dx <= IrrigationRadius; dx++)
            if (water.MassAt(cell.X + dx, cell.Y + dy, cell.Z + dz) >= Fluids.Water.Full / 4) return true;
        return false;
    }

    public const int IrrigationRadius = 2;

    private static void ForBox(TilePos a, TilePos b, Action<TilePos> action)
    {
        for (int z = Math.Min(a.Z, b.Z); z <= Math.Max(a.Z, b.Z); z++)
        for (int y = Math.Min(a.Y, b.Y); y <= Math.Max(a.Y, b.Y); y++)
        for (int x = Math.Min(a.X, b.X); x <= Math.Max(a.X, b.X); x++)
            action(new TilePos(x, y, z));
    }

    // ---- Snapshot -----------------------------------------------------------------------------------------

    internal void Settle()
    {
        Net.SnapIO.Compact(_plots);
        _owners.Compact();
    }

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_plots.Count);
        foreach (var (p, crop) in _plots) { Net.SnapIO.Write(w, p); w.Write((int)crop); }
        w.Write(_order.Count);
        foreach (var p in _order) Net.SnapIO.Write(w, p);
        _owners.SnapSave(w);
        w.Write(_limits.Count); // version 43: harvest limits, by faction in order
        foreach (var faction in _limits.Keys.OrderBy(k => k)) { w.Write(faction); Net.SnapIO.WriteInts(w, _limits[faction]); }
        w.Write(Version);
    }

    internal void SnapLoad(BinaryReader r)
    {
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++) _plots[Net.SnapIO.ReadPos(r)] = (PlantKind)r.ReadInt32();
        int no = r.ReadInt32();
        for (int i = 0; i < no; i++) _order.Add(Net.SnapIO.ReadPos(r));
        _owners.SnapLoad(r);
        if (!Net.SnapIO.Before(43))
            for (int i = 0, count = r.ReadInt32(); i < count; i++)
            {
                int faction = r.ReadInt32();
                var l = Net.SnapIO.ReadInts(r);
                if (l.Length != Crops.Length) System.Array.Resize(ref l, Crops.Length);
                _limits[faction] = l;
            }
        Version = r.ReadInt32();
    }
}
