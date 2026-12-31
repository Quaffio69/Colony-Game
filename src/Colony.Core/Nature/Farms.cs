using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Nature;

/// <summary>
/// Farm plots: zoned floor cells that grow one crop each (wheat and herbs on grass or soil, glowcaps on any
/// floor under a roof). Farms run themselves: every <see cref="GrowInterval"/> ticks all plots grow at once
/// (one flora rebuild per region, not one per plant), empty plots get a Sow order and fully grown crops a
/// Gather order, which colonists take like any designation. Harvesting removes the crop and leaves its yield;
/// the plot is then sown again. Deterministic: plots are processed in the order they were zoned.
/// <para>
/// <b>Folk fields.</b> A colony can hand a field (connected plots) to its folk (<see cref="SetFolkField"/>, command
/// <see cref="Commands.FolkField"/>). Its plots are then kept by farm hands from the halls, one per
/// <see cref="Balance.FolkFarmPlots"/> plots (<see cref="Agents.Guilds"/> finds them after the guild crews): a kept plot
/// is sown and reaped right there at the round, like a guild machine nobody walks to, and the crop is left lying on the
/// plot for porters and haulers to carry in. Plots the hands can't cover (the last zoned) get orders as before, so
/// colonists fill the gap.
/// </para>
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

    // ---- Folk fields ----

    /// <summary>Farm hands a colony's folk fields have right now (set by <see cref="ColonySim"/>: <see cref="Agents.Guilds"/>).</summary>
    public Func<int, int>? FolkHands { get; set; }

    /// <summary>Reaps a ripe plot where it stands, leaving its yield (set by <see cref="ColonySim"/>, as a finished harvest order).</summary>
    public Action<TilePos>? Reap { get; set; }

    // Plots handed to the folk. Never enumerated (the snapshot writes them in zoning order).
    private readonly HashSet<TilePos> _folk = new();
    private int[] _folkOf = [];
    private int _folkSeen = -1;
    private readonly Dictionary<int, int> _keep = new(); // per colony, plots its farm hands still keep this round

    /// <summary>Whether a plot is the folk's.</summary>
    public bool IsFolk(TilePos p) => _folk.Contains(p);
    public int FolkCount => _folk.Count;

    /// <summary>A colony's plots in folk fields.</summary>
    public int FolkPlotsOf(int faction)
    {
        if (_folk.Count == 0) return 0;
        if (_folkSeen != Version)
        {
            _folkSeen = Version;
            Array.Clear(_folkOf);
            foreach (var c in _order)
                if (_folk.Contains(c) && _owners.Of(c) is var f and >= 0)
                {
                    if (f >= _folkOf.Length) Array.Resize(ref _folkOf, f + 1);
                    _folkOf[f]++;
                }
        }
        return (uint)faction < (uint)_folkOf.Length ? _folkOf[faction] : 0;
    }

    /// <summary>Farm hands a colony's folk fields want: one per <see cref="Balance.FolkFarmPlots"/> plots.</summary>
    public int FolkHandsWanted(int faction) => (FolkPlotsOf(faction) + Balance.FolkFarmPlots - 1) / Balance.FolkFarmPlots;

    /// <summary>
    /// Hands the field holding <paramref name="cell"/> (its plots joined side, corner or level to level, as the game
    /// selects a field) to the colony's folk, or gives it back to the colonists. Only the colony's own plots. Returns the
    /// field's plots (0: no plot of theirs there). An order on a plot stays until the next round sorts it out.
    /// </summary>
    public int SetFolkField(TilePos cell, int faction, bool on)
    {
        var field = FieldOf(cell, faction);
        bool changed = false;
        foreach (var c in field) changed |= on ? _folk.Add(c) : _folk.Remove(c);
        if (changed) Version++;
        return field.Count;
    }

    /// <summary>A colony's field round a plot: its plots joined through any of the 26 neighbours.</summary>
    public List<TilePos> FieldOf(TilePos cell, int faction)
    {
        var field = new List<TilePos>();
        if (!_plots.ContainsKey(cell) || _owners.Of(cell) != faction) return field;
        var seen = new HashSet<TilePos> { cell };
        var queue = new Queue<TilePos>();
        queue.Enqueue(cell);
        while (queue.Count > 0)
        {
            var p = queue.Dequeue();
            field.Add(p);
            for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                var n = p.Offset(dx, dy, dz);
                if (_plots.ContainsKey(n) && _owners.Of(n) == faction && seen.Add(n)) queue.Enqueue(n);
            }
        }
        return field;
    }

    /// <summary>Whether the folk keep this plot this round (a hand free for it), counting it against its colony's hands.</summary>
    private bool Keep(int owner)
    {
        if (!_keep.TryGetValue(owner, out int left)) left = (FolkHands?.Invoke(owner) ?? 0) * Balance.FolkFarmPlots;
        _keep[owner] = left - 1;
        return left > 0;
    }

    /// <summary>A folk plot about to be worked: an order on it nobody has taken is withdrawn; one a colonist is on stands (false).</summary>
    private static bool Unordered(TilePos cell, Designations orders)
    {
        if (!orders.Contains(cell)) return true;
        if (orders.IsClaimed(cell)) return false;
        orders.Cancel(cell);
        return true;
    }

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
            if (_plots[cell] == crop && _owners.Of(cell) == faction && orders.TryGet(cell, out var kind) && kind is DesignationKind.Gather or DesignationKind.Chop && !orders.IsClaimed(cell))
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
    public static readonly PlantKind[] Crops = { PlantKind.Wheat, PlantKind.Herbs, PlantKind.Glowcap, PlantKind.Flax, PlantKind.BerryBush, PlantKind.Kelp, PlantKind.Oysters, PlantKind.Shoal, PlantKind.Grove,
        PlantKind.Stonewheat, PlantKind.Threadcap, PlantKind.Eelgrass, PlantKind.SeaFlax }; // (appended: indices are hashed and saved)

    /// <summary>
    /// Tree farms (<see cref="PlantKind.Grove"/>): a tree stands on every other cell of every other row (the cells between are
    /// the plantation's rides), sown as the tree that grows there naturally (<see cref="GroveTree"/>), grown over
    /// <see cref="Balance.TreeGrowDays"/> as a wild one would, then felled by a chop order the farm places itself (woodcutters
    /// take it) and sown again: logs with no chop orders to paint. Any grown tree on the plot, wild ones too, is felled.
    /// </summary>
    public static bool IsGroveSpot(TilePos c) => (c.X & 1) == 0 && (c.Y & 1) == 0;

    /// <summary>The kind of tree a tree farm sows at a cell (set by <see cref="ColonySim"/> from the land's biome; oak without it).</summary>
    public Func<TilePos, PlantKind>? GroveTree { get; set; }

    /// <summary>Whether a plant on a plot is tended and harvested as its crop: a crop or farmed perennial, whatever the plot grows now
    /// (a field whose crop changed reaps what stands first), and any tree (felled once grown: a tree farm's, a wild one, one left
    /// on a field turned to wheat). Anything else (wild ferns, shrubs) is left be.</summary>
    private static bool IsCropOf(PlantKind plant) => PlantInfo.IsTree(plant) || PlantInfo.IsFarmable(plant);

    /// <summary>The order that harvests a ripe plant on a plot: a tree is felled, anything else gathered.</summary>
    public static DesignationKind HarvestOrder(Plant plant) => PlantInfo.IsTree(plant.Kind) ? DesignationKind.Chop : DesignationKind.Gather;

    /// <summary>What a plant on a plot grows at: a tree as a tree farm's, anything else as itself.</summary>
    private static PlantKind GrowsAs(PlantKind plant) => PlantInfo.IsTree(plant) ? PlantKind.Grove : plant;

    /// <summary>Growth a plot's crop starts from: a crop sown from nothing, a tree farm's sapling, a perennial cut back after picking.</summary>
    public static byte StartGrowth(PlantKind crop) => crop == PlantKind.Grove ? Reforestation.SproutGrowth : PlantInfo.IsCrop(crop) ? (byte)0 : PlantInfo.GatheredGrowth;

    /// <summary>Ticks a crop takes to grow from its start to ripe (irrigated: half again as fast).</summary>
    public static int CycleTicks(PlantKind crop, bool irrigated)
    {
        int full = PlantInfo.GrowTicks(crop);
        if (irrigated && !PlantInfo.IsAquatic(crop)) full = (int)(full / Balance.IrrigationSpeed);
        return full * (255 - StartGrowth(crop)) / 255;
    }

    /// <summary>Ticks until a growing plant on a plot of <paramref name="crop"/> is ripe (rounds of growth, so roughly).</summary>
    public static int TicksToRipe(Plant plant, PlantKind crop, bool irrigated)
    {
        int full = PlantInfo.GrowTicks(GrowsAs(plant.Kind));
        if (irrigated && !PlantInfo.IsAquatic(crop)) full = (int)(full / Balance.IrrigationSpeed);
        return full * (255 - plant.Growth) / 255;
    }

    /// <summary>
    /// Changes what a colony's plots among <paramref name="cells"/> grow (command <see cref="Commands.SetFarmCrop"/>). What
    /// stands on them grows on and is harvested as it is (a tree on a field turned to wheat stays until felled), then the new
    /// crop is sown. Returns how many plots changed.
    /// </summary>
    public int SetCrop(IEnumerable<TilePos> cells, PlantKind crop, int faction)
    {
        if (Array.IndexOf(Crops, crop) < 0) return 0;
        int n = 0;
        foreach (var c in cells)
            if (_plots.TryGetValue(c, out var old) && old != crop && _owners.Of(c) == faction) { _plots[c] = crop; n++; }
        if (n > 0) Version++;
        return n;
    }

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
        if (n > 0 && _folk.Count > 0) JoinFolkFields(_order.Count - n, faction); // plots zoned onto a folk field are the folk's too
        if (n > 0) Version++;
        return n;
    }

    /// <summary>New plots (from <paramref name="first"/> in zoning order) touching a colony's folk field join it, and so does
    /// the field they make together.</summary>
    private void JoinFolkFields(int first, int faction)
    {
        for (int i = first; i < _order.Count; i++)
        {
            var cell = _order[i];
            if (_folk.Contains(cell)) continue;
            bool touches = false;
            for (int dz = -1; dz <= 1 && !touches; dz++)
            for (int dy = -1; dy <= 1 && !touches; dy++)
            for (int dx = -1; dx <= 1 && !touches; dx++)
            {
                var n = cell.Offset(dx, dy, dz);
                touches = _folk.Contains(n) && _owners.Of(n) == faction;
            }
            if (touches) foreach (var c in FieldOf(cell, faction)) _folk.Add(c);
        }
    }

    /// <summary>Plots of one faction whose columns lie in a box pass to another (a site taken in war). Returns how many.</summary>
    public int SetOwner(int x0, int y0, int x1, int y1, int from, int to)
    {
        int n = 0;
        foreach (var c in _order)
            if (c.X >= x0 && c.X <= x1 && c.Y >= y0 && c.Y <= y1 && _owners.Of(c) == from) { _owners.Set(c, to); _folk.Remove(c); n++; } // the folk who farmed it are gone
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
                    _folk.Remove(c);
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
        if (crop == PlantKind.Grove && !IsGroveSpot(cell)) return false;
        byte variant = (byte)(Procedural.Noise.Hash(cell.X, cell.Y, cell.Z, 0xFA2) * 255);
        var kind = crop == PlantKind.Grove ? GroveTree?.Invoke(cell) ?? PlantKind.Oak : crop;
        return flora.Add(new Plant(cell, kind, crop == PlantKind.Grove ? Reforestation.SproutGrowth : (byte)0, variant));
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
        _keep.Clear();
        foreach (var cell in _order)
        {
            var crop = _plots[cell];
            int owner = _owners.Of(cell);
            bool tended = owner != 0 && Tended?.Invoke(owner) == true;
            // A folk plot a farm hand keeps this round (the first zoned get the hands; the rest fall to colonists' orders).
            bool folk = !tended && _folk.Count > 0 && _folk.Contains(cell) && Keep(owner);
            if (!flora.TryGet(cell, out var plant))
            {
                if (crop == PlantKind.Grove && !IsGroveSpot(cell)) continue; // a ride between a tree farm's trees
                if (tended) { if (PlantInfo.CanGrowAt(_world, cell, crop) && Suits(water, cell, crop)) Sow(cell, flora); }
                else if (folk) { if (PlantInfo.CanGrowAt(_world, cell, crop) && Suits(water, cell, crop) && Unordered(cell, orders)) Sow(cell, flora); }
                else if (!orders.Contains(cell) && PlantInfo.CanGrowAt(_world, cell, crop) && Suits(water, cell, crop)) orders.Designate(cell, DesignationKind.Sow, owner);
                continue;
            }
            if (!IsCropOf(plant.Kind)) continue; // a wild plant got there first; leave it
            if (plant.Growth < 255)
            {
                if (!Suits(water, cell, plant.Kind)) continue; // a weir or kelp bed run dry: it waits for the water
                int ticks = PlantInfo.GrowTicks(GrowsAs(plant.Kind));
                if (water is not null && Irrigated(water, cell)) ticks = (int)(ticks / Balance.IrrigationSpeed); // irrigated plots grow faster
                if (Blessing?.Invoke(owner, PlantInfo.IsAquatic(plant.Kind)) is { } blessed and > 1) ticks = Math.Max(1, (int)(ticks / blessed)); // a god's favour
                int step = GrowthStep(round, ticks);
                flora.Update(plant with { Growth = (byte)Math.Min(255, plant.Growth + step) });
            }
            else if (tended) { if (Procedural.Noise.Hash(cell.X, cell.Y, (int)round, 0x4ea9) < ReapChance) flora.Remove(cell, out _); }
            else if (StockedUp(owner, crop))
            {
                // Stocked up: left standing ripe; a harvest order nobody has taken yet is withdrawn.
                if (orders.TryGet(cell, out var kind) && kind == HarvestOrder(plant) && !orders.IsClaimed(cell)) orders.Cancel(cell);
            }
            else if (folk) { if (Unordered(cell, orders)) Reap?.Invoke(cell); } // reaped where it stands; porters carry the crop in
            else if (!orders.Contains(cell)) orders.Designate(cell, HarvestOrder(plant), owner);
        }
    }

    /// <summary>How much faster a colony's crops grow by its gods' favour (<see cref="Lore.Faith.Growth"/>): owner, water crop.</summary>
    internal Func<int, bool, float>? Blessing { get; set; }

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
        w.Write(_folk.Count); // version 53: folk fields, in zoning order
        foreach (var p in _order) if (_folk.Contains(p)) Net.SnapIO.Write(w, p);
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
        if (!Net.SnapIO.Before(53))
            for (int i = 0, count = r.ReadInt32(); i < count; i++) _folk.Add(Net.SnapIO.ReadPos(r));
        Version = r.ReadInt32();
    }
}
