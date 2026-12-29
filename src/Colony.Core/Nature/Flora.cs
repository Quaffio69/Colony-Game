using System.Collections;
using Colony.Core.World;

namespace Colony.Core.Nature;

/// <summary>
/// Every tree and surface plant in the world, at most one per cell, bucketed into square regions of
/// <see cref="RegionSize"/> columns. Each region has a version counter so views (and later, systems such as
/// forestry or gathering) can process only what changed. Deterministic: contents depend only on the order
/// of operations, never on hashing or timing.
/// </summary>
/// <remarks>
/// A region keeps its plants as one array of packed longs (8 bytes a plant: z, y and x within the region, kind, growth,
/// variant) sorted by cell, found by binary search: no index (a dictionary of every plant took 32 bytes each, and the
/// plants 16 more). So a region lists its plants by level, then row, then column. Readers on other threads (views) see
/// a region whole or a moment stale: the array only grows by replacement and the count moves after the entries.
/// </remarks>
public sealed class Flora
{
    public const int RegionShift = 7;
    public const int RegionSize = 1 << RegionShift; // 128 columns

    private readonly VoxelWorld _world;
    private readonly Region[] _regions;
    private readonly int[] _regionVersion;

    public int RegionsX { get; }
    public int RegionsY { get; }
    public int Count { get; private set; }
    /// <summary>Increments on every change anywhere.</summary>
    public int Version { get; private set; }

    public Flora(VoxelWorld world)
    {
        if (world.Height > 1 << 16) throw new ArgumentException("flora packs a plant's level in 16 bits");
        _world = world;
        RegionsX = (world.Width + RegionSize - 1) >> RegionShift;
        RegionsY = (world.Depth + RegionSize - 1) >> RegionShift;
        _regions = new Region[RegionsX * RegionsY];
        for (int i = 0; i < _regions.Length; i++)
            _regions[i] = new Region((i % RegionsX) << RegionShift, (i / RegionsX) << RegionShift);
        _regionVersion = new int[_regions.Length];
    }

    public IReadOnlyList<Plant> InRegion(int rx, int ry) => _regions[ry * RegionsX + rx];
    public int RegionVersion(int rx, int ry) => _regionVersion[ry * RegionsX + rx];

    public IEnumerable<Plant> All
    {
        get
        {
            foreach (var region in _regions)
                foreach (var p in region) yield return p;
        }
    }

    public bool TryGet(TilePos p, out Plant plant)
    {
        if (_world.InBounds(p))
        {
            var region = _regions[RegionOf(p)];
            int i = region.Find(Cell(p));
            if (i >= 0)
            {
                plant = region[i];
                return true;
            }
        }
        plant = default;
        return false;
    }

    /// <summary>Adds a plant if its cell is free and it can grow there.</summary>
    public bool Add(Plant plant)
    {
        var p = plant.Position;
        if (!PlantInfo.CanGrowAt(_world, p, plant.Kind)) return false;
        int r = RegionOf(p);
        if (!_regions[r].Insert(Pack(plant))) return false;
        Count++;
        Changed(r);
        return true;
    }

    public bool Remove(TilePos p, out Plant removed)
    {
        removed = default;
        if (!_world.InBounds(p)) return false;
        int r = RegionOf(p);
        var region = _regions[r];
        int i = region.Find(Cell(p));
        if (i < 0) return false;
        removed = region[i];
        region.RemoveAt(i);
        Count--;
        Changed(r);
        return true;
    }

    /// <summary>Replaces the plant in an occupied cell (same position), e.g. after a harvest cut it back.</summary>
    public bool Update(Plant plant)
    {
        var p = plant.Position;
        if (!_world.InBounds(p)) return false;
        int r = RegionOf(p);
        var region = _regions[r];
        int i = region.Find(Cell(p));
        if (i < 0) return false;
        region.Items[i] = Pack(plant);
        Changed(r);
        return true;
    }

    /// <summary>Removes the plant at <paramref name="p"/> if the ground changed so it can no longer grow there.</summary>
    public bool Validate(TilePos p) => TryGet(p, out var plant) && !PlantInfo.CanGrowAt(_world, p, plant.Kind) && Remove(p, out _);

    /// <summary>Bulk load for world generation: skips per-plant checks (the generator guarantees them).</summary>
    internal void AddGenerated(IEnumerable<List<Plant>> lists)
    {
        foreach (var list in lists)
            foreach (var plant in list)
            {
                int r = RegionOf(plant.Position);
                _regions[r].Append(Pack(plant));
                _regionVersion[r]++;
            }
        SortAll();
        Version++;
    }

    private void SortAll()
    {
        int count = 0;
        foreach (var region in _regions) count += region.SortUnique();
        Count = count;
    }

    private void Changed(int region)
    {
        _regionVersion[region]++;
        Version++;
    }

    private int RegionOf(TilePos p) => (p.Y >> RegionShift) * RegionsX + (p.X >> RegionShift);

    // A plant packed: its cell within the region (z << 14 | y << 7 | x) in the high bits, so longs sort by cell.
    private const int CellShift = 24;
    private static long Cell(TilePos p) => ((long)p.Z << 14) | ((long)(p.Y & (RegionSize - 1)) << 7) | (long)(p.X & (RegionSize - 1));
    private static long Pack(Plant p) => Cell(p.Position) << CellShift | (long)(byte)p.Kind << 16 | (long)p.Growth << 8 | p.Variant;

    private sealed class Region(int x0, int y0) : IReadOnlyList<Plant>
    {
        public long[] Items = [];
        private int _n;

        public int Count => _n;
        public Plant this[int i] => Unpack(Items[i]);

        private Plant Unpack(long v) => new(
            new TilePos(x0 + (int)((v >> CellShift) & (RegionSize - 1)), y0 + (int)((v >> (CellShift + 7)) & (RegionSize - 1)), (int)(v >> (CellShift + 14))),
            (PlantKind)(byte)(v >> 16), (byte)(v >> 8), (byte)v);

        /// <summary>The slot of the plant in a cell, or the complement of where it would go.</summary>
        public int Find(long cell)
        {
            var a = Items;
            int lo = 0, hi = _n - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >>> 1;
                long c = a[mid] >> CellShift;
                if (c == cell) return mid;
                if (c < cell) lo = mid + 1;
                else hi = mid - 1;
            }
            return ~lo;
        }

        public bool Insert(long v)
        {
            int i = Find(v >> CellShift);
            if (i >= 0) return false;
            i = ~i;
            var a = Items;
            if (_n == a.Length)
            {
                var grown = new long[Math.Max(4, a.Length + (a.Length >> 1))];
                Array.Copy(a, grown, i);
                Array.Copy(a, i, grown, i + 1, _n - i);
                grown[i] = v;
                Items = grown;
            }
            else
            {
                Array.Copy(a, i, a, i + 1, _n - i);
                a[i] = v;
            }
            _n++;
            return true;
        }

        public void RemoveAt(int i)
        {
            Array.Copy(Items, i + 1, Items, i, _n - i - 1);
            _n--;
        }

        public void Append(long v)
        {
            if (_n == Items.Length) Array.Resize(ref Items, Math.Max(4, Items.Length * 2));
            Items[_n++] = v;
        }

        /// <summary>Sorts what was appended by cell, keeps the first of each cell, trims the array. Returns the count.</summary>
        public int SortUnique()
        {
            if (_n == 0) { Items = []; return 0; }
            // Stable by cell (the first appended to a cell stays): sort (cell, order) pairs.
            var order = new (long Cell, int At)[_n];
            for (int i = 0; i < _n; i++) order[i] = (Items[i] >> CellShift, i);
            Array.Sort(order);
            var sorted = new long[_n];
            int n = 0;
            for (int i = 0; i < order.Length; i++)
            {
                if (n > 0 && sorted[n - 1] >> CellShift == order[i].Cell) continue;
                sorted[n++] = Items[order[i].At];
            }
            if (n < sorted.Length) Array.Resize(ref sorted, n);
            Items = sorted;
            _n = n;
            return n;
        }

        public void Clear() { Items = []; _n = 0; }

        /// <summary>Takes plants already sorted by cell, one a cell (a snapshot's).</summary>
        public void Adopt(long[] sorted) { Items = sorted; _n = sorted.Length; }

        public IEnumerator<Plant> GetEnumerator()
        {
            var a = Items;
            int n = Math.Min(_n, a.Length);
            for (int i = 0; i < n; i++) yield return Unpack(a[i]);
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // ---- Snapshot -----------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        Net.SnapIO.WriteInts(w, _regionVersion);
        w.Write(Version);
        // Each region's plants as they are kept (version 69): sorted packed longs, written in bulk. Plant by plant (15 bytes
        // each through the writer) they were a quarter of a big map's save.
        foreach (var region in _regions)
        {
            w.Write(region.Count);
            w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(region.Items.AsSpan(0, region.Count)));
        }
    }

    internal void SnapLoad(BinaryReader r)
    {
        var versions = Net.SnapIO.ReadInts(r);
        Array.Copy(versions, _regionVersion, Math.Min(versions.Length, _regionVersion.Length));
        Version = r.ReadInt32();
        if (!Net.SnapIO.Before(69))
        {
            // As kept: sorted by cell, one plant a cell.
            int count = 0;
            foreach (var region in _regions)
            {
                var items = new long[r.ReadInt32()];
                r.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(items.AsSpan()));
                region.Adopt(items);
                count += items.Length;
            }
            Count = count;
            return;
        }
        for (int i = 0; i < _regions.Length; i++)
        {
            var list = _regions[i];
            list.Clear();
            int n = r.ReadInt32();
            for (int k = 0; k < n; k++)
                list.Append(Pack(new Plant(Net.SnapIO.ReadPos(r), (PlantKind)r.ReadByte(), r.ReadByte(), r.ReadByte())));
        }
        if (Net.SnapIO.Before(58)) // the old index's order (cell keys), now gone
        {
            int count = r.ReadInt32();
            for (int i = 0; i < count; i++) r.ReadInt64();
        }
        SortAll();
    }
}
