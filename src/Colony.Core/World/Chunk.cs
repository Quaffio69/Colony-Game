namespace Colony.Core.World;

/// <summary>
/// A cubic block of <see cref="Size"/>³ tiles. Storage is allocated lazily, so empty sky chunks cost
/// almost nothing. <see cref="Version"/> increases whenever anything that affects this chunk's
/// appearance or navigation changes (its own tiles, or a nearby tile in a neighbouring chunk), which lets
/// renderers rebuild only what changed.
/// </summary>
public sealed class Chunk
{
    public const int Shift = 4;
    public const int Size = 1 << Shift; // 16
    public const int Mask = Size - 1;

    public const int Volume = Size * Size * Size;

    // Storage, smallest that fits, in one object (_t) swapped whole, so a reader on another thread (the far view samples
    // the world while the sim runs) always sees one consistent storage:
    //  - uniform: _t null while every tile equals _fill (sky, deep solid rock), so deep worlds cost almost nothing;
    //  - packed: Bits (1, 2 or 4) per tile into Packed, indexing Palette (2, 4 or 16 types). A chunk rarely holds more
    //    than a handful of kinds (air, grass, soil, a rock or two): tiles were 1.1 GB at 4096 as a byte each;
    //  - bytes: Bytes, a byte per tile, once a chunk holds more than 16 kinds;
    //  - evicted: _t is the world's Evicted mark: the chunk is as generated, its tiles let go and generated again when
    //    next read (VoxelWorld.Evict, Restore). Its counters, version and extras stay.
    // A write that needs more room widens the storage; Compact narrows it again.
    internal sealed class TileStore
    {
        public TileType[]? Bytes;
        public ulong[]? Packed;
        public TileType[]? Palette;
        public int Bits, Count;
        /// <summary>Set only on a world's evicted mark (see <see cref="VoxelWorld.Evicted"/>).</summary>
        public VoxelWorld? EvictedFrom;
    }

    private TileStore? _t;
    private TileType _fill;

    public ChunkCoord Coord { get; }
    public int Version { get; private set; }

    /// <summary>True while every tile in the chunk is <see cref="UniformType"/> (no per-tile storage). An evicted chunk is never
    /// uniform (only chunks with storage are evicted).</summary>
    public bool IsUniform => _t is null;
    public TileType UniformType => _fill;

    /// <summary>Whether the chunk's tiles are let go (as generated: read again from the generator when needed).</summary>
    public bool IsEvicted => _t?.EvictedFrom != null;

    /// <summary>Bytes of per-tile storage (diagnostics).</summary>
    public int StorageBytes => _t is not { EvictedFrom: null } t ? 0 : t.Bytes != null ? t.Bytes.Length : t.Packed!.Length * 8 + t.Palette!.Length;

    /// <summary>Number of non-air tiles; lets meshers and other passes skip empty chunks outright.</summary>
    public int NonAirCount { get; private set; }

    /// <summary>Number of movement-blocking tiles (<see cref="TileInfo.IsSolid"/>; stairs excluded).</summary>
    public int SolidCount { get; private set; }

    /// <summary>Number of stair cells (views find stairs without scanning every chunk).</summary>
    public int StairCount { get; private set; }

    /// <summary>World-space tile position of this chunk's (0,0,0) corner.</summary>
    public TilePos Origin => new(Coord.X << Shift, Coord.Y << Shift, Coord.Z << Shift);

    public Chunk(ChunkCoord coord) => Coord = coord;

    public TileType Get(int lx, int ly, int lz) => At(Index(lx, ly, lz));

    /// <summary>The tile at storage index <paramref name="i"/> (see <see cref="Index"/>).</summary>
    internal TileType At(int i)
    {
        var t = _t;
        if (t == null) return _fill;
        if (t.Packed is { } packed)
        {
            int bit = i * t.Bits;
            return t.Palette![(int)(packed[bit >> 6] >> (bit & 63)) & ((1 << t.Bits) - 1)];
        }
        if (t.Bytes is { } bytes) return bytes[i];
        Live();
        return At(i);
    }

    /// <summary>The storage, generated again first if the chunk is evicted (never null).</summary>
    private TileStore Live()
    {
        var t = _t!;
        if (t.EvictedFrom is not { } world) return t;
        world.Restore(this);
        return _t!;
    }

    /// <summary>VoxelWorld only: lets go of the tiles (the chunk is as generated). See <see cref="VoxelWorld.Evict"/>.</summary>
    internal void Evict(TileStore mark) => _t = mark;

    /// <summary>VoxelWorld only: takes the tiles generated again for an evicted chunk (if it still is: another thread may have
    /// restored it first). True if taken.</summary>
    internal bool Readopt(Chunk generated, TileStore mark)
    {
        if (generated._t is not { EvictedFrom: null } t) return false;
        return Interlocked.CompareExchange(ref _t, t, mark) == mark;
    }

    /// <summary>Whether this chunk's tiles are exactly <paramref name="other"/>'s (tests, the regeneration check).</summary>
    internal bool SameTiles(Chunk other)
    {
        for (int i = 0; i < Volume; i++) if (At(i) != other.At(i)) return false;
        return true;
    }

    /// <summary>Copies <paramref name="dest"/>.Length tiles from storage index <paramref name="i"/> (a run along x within one row).</summary>
    internal void CopyRun(int i, Span<TileType> dest)
    {
        var t = _t;
        if (t == null)
        {
            dest.Fill(_fill);
            return;
        }
        if (t.EvictedFrom != null) t = Live();
        if (t.Bytes != null)
        {
            t.Bytes.AsSpan(i, dest.Length).CopyTo(dest);
            return;
        }
        var packed = t.Packed!;
        var palette = t.Palette!;
        int bits = t.Bits, mask = (1 << bits) - 1;
        for (int k = 0; k < dest.Length; k++)
        {
            int bit = (i + k) * bits;
            dest[k] = palette[(int)(packed[bit >> 6] >> (bit & 63)) & mask];
        }
    }

    /// <summary>Every tile, unpacked, in storage order (snapshots keep this format).</summary>
    internal TileType[] Unpacked()
    {
        var all = new TileType[Volume];
        CopyRun(0, all);
        return all;
    }

    /// <returns>True if the tile actually changed.</returns>
    internal bool Set(int lx, int ly, int lz, TileType type)
    {
        int i = Index(lx, ly, lz);
        var old = At(i); // (restores an evicted chunk)
        if (old == type) return false;
        Store(i, type);

        if (old == TileType.Air) NonAirCount++;
        else if (type == TileType.Air) NonAirCount--;
        if (TileInfo.IsSolid(old)) SolidCount--;
        if (TileInfo.IsSolid(type)) SolidCount++;
        if (TileInfo.IsStair(old)) StairCount--;
        if (TileInfo.IsStair(type)) StairCount++;

        Version++;
        return true;
    }

    /// <summary>Writes a tile at a storage index, widening the storage if it has no room for the type (a wider storage is a new
    /// object, swapped in whole).</summary>
    private void Store(int i, TileType type)
    {
        var t = _t == null ? null : Live();
        if (t?.Bytes is { } bytes)
        {
            bytes[i] = type;
            return;
        }
        if (t == null) // uniform: becomes a two-kind palette
        {
            t = new TileStore { Bits = 1, Palette = new TileType[2], Count = 1, Packed = new ulong[Volume / 64] };
            t.Palette[0] = _fill;
            _t = t;
        }
        int index = Array.IndexOf(t.Palette!, type, 0, t.Count);
        if (index < 0)
        {
            if (t.Count == 1 << t.Bits)
            {
                if (t.Bits == 4)
                {
                    var all = Unpacked();
                    all[i] = type;
                    _t = new TileStore { Bytes = all };
                    return;
                }
                _t = t = Repacked(t, t.Bits * 2);
            }
            index = t.Count++;
            t.Palette![index] = type;
        }
        int bit = i * t.Bits;
        ulong mask = ((1UL << t.Bits) - 1) << (bit & 63);
        t.Packed![bit >> 6] = (t.Packed[bit >> 6] & ~mask) | ((ulong)index << (bit & 63));
    }

    /// <summary>The packed tiles re-encoded at <paramref name="bits"/> per tile (same palette order).</summary>
    private static TileStore Repacked(TileStore t, int bits)
    {
        var packed = new ulong[Volume * bits / 64];
        int oldBits = t.Bits, oldMask = (1 << oldBits) - 1;
        for (int i = 0; i < Volume; i++)
        {
            int ob = i * oldBits, nb = i * bits;
            ulong v = (t.Packed![ob >> 6] >> (ob & 63)) & (ulong)oldMask;
            packed[nb >> 6] |= v << (nb & 63);
        }
        var palette = new TileType[1 << bits];
        Array.Copy(t.Palette!, palette, t.Count);
        return new TileStore { Packed = packed, Palette = palette, Bits = bits, Count = t.Count };
    }

    /// <summary>Stores a full tile array as compactly as it fits (uniform, packed or bytes). Counters are the caller's.</summary>
    private void Adopt(TileType[] tiles)
    {
        Span<TileType> kinds = stackalloc TileType[16];
        int count = 0;
        foreach (var t in tiles)
        {
            int seen = 0;
            while (seen < count && kinds[seen] != t) seen++;
            if (seen < count) continue;
            if (count == 16) { _t = new TileStore { Bytes = tiles }; return; }
            kinds[count++] = t;
        }
        _fill = kinds[0];
        if (count == 1) { _t = null; return; }
        int bits = count <= 2 ? 1 : count <= 4 ? 2 : 4;
        var palette = new TileType[1 << bits];
        kinds[..count].CopyTo(palette);
        var packed = new ulong[Volume * bits / 64];
        for (int i = 0; i < Volume; i++)
        {
            int index = Array.IndexOf(palette, tiles[i], 0, count), bit = i * bits;
            packed[bit >> 6] |= (ulong)index << (bit & 63);
        }
        _t = new TileStore { Packed = packed, Palette = palette, Bits = bits, Count = count };
    }

    internal void Touch() => Version++;

    // What few chunks hold (thin walls, coverings, unseen cells) lives apart, made with the first of them: as fields of
    // every chunk they were 28 bytes of each of 1.6M chunks at 4096 (most of them solid rock or open sky).
    private sealed class Extra
    {
        public ushort[]? Edges;
        public int EdgeCells;
        public byte[]? Covers;
        public int CoverCells;
        public ulong[]? Unseen;
        public int UnseenCount;
    }
    private Extra? _x;
    private Extra X => _x ??= new Extra();

    /// <summary>Thin walls on each cell's east and north edges (see <see cref="EdgeInfo"/>); null until the first one.</summary>
    internal ushort[]? Edges { get => _x?.Edges; set { if (value != null || _x != null) X.Edges = value; } }
    /// <summary>Cells with any edge set.</summary>
    internal int EdgeCells { get => _x?.EdgeCells ?? 0; set { if (value != 0 || _x != null) X.EdgeCells = value; } }

    /// <summary>Floor and roof coverings per cell (see <see cref="CoverInfo"/>); null until the first one.</summary>
    internal byte[]? Covers { get => _x?.Covers; set { if (value != null || _x != null) X.Covers = value; } }
    internal int CoverCells { get => _x?.CoverCells ?? 0; set { if (value != 0 || _x != null) X.CoverCells = value; } }

    internal bool SetCover(int lx, int ly, int lz, byte value)
    {
        Covers ??= new byte[Volume];
        int i = Index(lx, ly, lz);
        if (Covers[i] == value) return false;
        if (Covers[i] == 0) CoverCells++;
        else if (value == 0) CoverCells--;
        Covers[i] = value;
        Version++;
        return true;
    }

    internal bool SetEdges(int lx, int ly, int lz, ushort value)
    {
        Edges ??= new ushort[Volume];
        int i = Index(lx, ly, lz);
        if (Edges[i] == value) return false;
        if (Edges[i] == 0) EdgeCells++;
        else if (value == 0) EdgeCells--;
        Edges[i] = value;
        Version++;
        return true;
    }

    /// <summary>
    /// Open cells no one has seen (cavern air before it is breached), one bit a cell; null when the chunk has none. Drawn
    /// and picked as rock; a dig that opens beside one reveals the whole connected cavern (<see cref="VoxelWorld"/>).
    /// </summary>
    internal ulong[]? Unseen { get => _x?.Unseen; set { if (value != null || _x != null) X.Unseen = value; } }
    internal int UnseenCount { get => _x?.UnseenCount ?? 0; set { if (value != 0 || _x != null) X.UnseenCount = value; } }

    /// <summary>Unseen open cells in the chunk (cavern air before it is breached).</summary>
    public int UnseenCells => UnseenCount;

    internal bool IsUnseen(int i) => Unseen is { } u && (u[i >> 6] >> (i & 63) & 1UL) != 0;

    /// <returns>True if the bit changed.</returns>
    internal bool SetUnseen(int i, bool value)
    {
        if (value == IsUnseen(i)) return false;
        Unseen ??= new ulong[Volume / 64];
        if (value) { Unseen[i >> 6] |= 1UL << (i & 63); UnseenCount++; }
        else { Unseen[i >> 6] &= ~(1UL << (i & 63)); UnseenCount--; }
        if (UnseenCount == 0) Unseen = null;
        return true;
    }

    /// <summary>World generation: make the whole chunk one tile type without allocating storage.</summary>
    internal void InitUniform(TileType type)
    {
        _t = null;
        _fill = type;
        NonAirCount = type == TileType.Air ? 0 : Volume;
        SolidCount = TileInfo.IsSolid(type) ? Volume : 0;
        StairCount = TileInfo.IsStair(type) ? Volume : 0;
    }

    /// <summary>World generation: adopt a filled tile array (kept only if the tiles actually vary).</summary>
    internal void InitTiles(TileType[] tiles)
    {
        int nonAir = 0, solid = 0, stairs = 0;
        var first = tiles[0];
        bool uniform = true;
        foreach (var t in tiles)
        {
            if (t != TileType.Air) nonAir++;
            if (TileInfo.IsSolid(t)) solid++;
            if (TileInfo.IsStair(t)) stairs++;
            uniform &= t == first;
        }
        if (uniform)
        {
            InitUniform(first);
            return;
        }
        Adopt(tiles);
        NonAirCount = nonAir;
        SolidCount = solid;
        StairCount = stairs;
    }

    /// <summary>Stores the tiles as compactly as they fit again: uniform if every tile is the same, else packed when 16
    /// kinds or fewer (after generation passes that add variety, or edits that brought in kinds that have gone again).</summary>
    internal void Compact()
    {
        if (IsUniform) return;
        var all = Unpacked();
        var first = all[0];
        bool uniform = true;
        foreach (var t in all) uniform &= t == first;
        if (uniform) InitUniform(first);
        else Adopt(all);
    }

    internal static int Index(int lx, int ly, int lz) => (lz << (2 * Shift)) | (ly << Shift) | lx;

    // ---- Snapshot -----------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(Version);
        w.Write(NonAirCount);
        w.Write(SolidCount);
        // Tiles a byte each whatever the storage (a loaded copy packs them again); the fill only means something when uniform.
        w.Write((byte)(IsUniform ? _fill : TileType.Air));
        w.Write(!IsUniform);
        if (!IsUniform) w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Unpacked().AsSpan()));
        w.Write(Edges != null);
        if (Edges != null) w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Edges.AsSpan()));
        w.Write(EdgeCells);
        w.Write(Covers != null);
        if (Covers != null) w.Write(Covers);
        w.Write(CoverCells);
        w.Write(Unseen != null);
        if (Unseen != null) w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Unseen.AsSpan()));
    }

    internal void SnapLoad(BinaryReader r)
    {
        Version = r.ReadInt32();
        int nonAir = r.ReadInt32(), solid = r.ReadInt32();
        InitUniform((TileType)r.ReadByte());
        NonAirCount = nonAir;
        SolidCount = solid;
        if (r.ReadBoolean())
        {
            var tiles = new TileType[Volume];
            r.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(tiles.AsSpan()));
            Adopt(tiles);
        }
        StairCount = 0; // derived (not saved)
        if (IsUniform) StairCount = TileInfo.IsStair(_fill) ? Volume : 0;
        else for (int i = 0; i < Volume; i++) if (TileInfo.IsStair(At(i))) StairCount++;
        Edges = null;
        if (r.ReadBoolean())
        {
            Edges = new ushort[Volume];
            r.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Edges.AsSpan()));
        }
        EdgeCells = r.ReadInt32();
        Covers = null;
        if (r.ReadBoolean())
        {
            Covers = new byte[Volume];
            r.BaseStream.ReadExactly(Covers);
        }
        CoverCells = r.ReadInt32();
        if (Net.SnapIO.Before(8)) return; // older snapshots: the generated caverns stay as generated
        Unseen = null;
        UnseenCount = 0;
        if (r.ReadBoolean())
        {
            Unseen = new ulong[Volume / 64];
            r.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Unseen.AsSpan()));
            foreach (ulong v in Unseen) UnseenCount += System.Numerics.BitOperations.PopCount(v);
            if (UnseenCount == 0) Unseen = null;
        }
    }
}
