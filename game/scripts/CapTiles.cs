using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Colony.Core.Meshing;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// The cut surface's per-column map (WorldView's cap: what the view level shows where the cut hides a tile top), kept in
/// square tiles, each a layer of a <see cref="Texture2DArray"/> (512 columns a side, larger if a map would need more than
/// 256 layers). A dig or a wall changes one tile's upload (256 KB) instead of the whole map's (64 MB at 8192, every change
/// on the view level).
/// <para>A level change fills by blocks of <see cref="Block"/> columns: the blocks round the view at once, then those the
/// camera can see a few milliseconds a frame, nearest first; blocks out of sight wait until they come into view (filling a
/// whole 12288 map at every level change regenerated every chunk eviction had let go on three levels: seconds of frames
/// and gigabytes held). Its reads don't bring evicted chunks back to stay (<see cref="CutCap.Fill"/> with a peek cache).
/// A block still waiting shows the level it was last filled for: next to the new one, nearly the same.</para>
/// </summary>
public sealed class CapTiles
{
    public readonly int Shift, Size, TilesX, TilesY;
    /// <summary>Columns a side of a fill block (a few chunks: the ring a fill reads round it stays small beside it).</summary>
    public const int Block = 64;
    private readonly int _width, _depth, _blocksX, _blocksY;
    /// <summary>The whole map's texels (rows the map's width), as <see cref="CutCap"/> fills them.</summary>
    public readonly byte[] Data;
    private readonly bool[] _dirty;
    private readonly int[] _filled; // per block: the fill generation it was last filled in
    private int _generation, _filledCount, _level;
    private readonly byte[] _scratch;
    private readonly List<int> _batch = new();
    private readonly ConcurrentDictionary<int, Chunk> _peeked = new();
    public readonly Texture2DArray Texture;

    public CapTiles(int width, int depth)
    {
        _width = width;
        _depth = depth;
        Shift = 9;
        while ((((width - 1) >> Shift) + 1) * (((depth - 1) >> Shift) + 1) > 256) Shift++; // Vulkan promises 256 layers
        Size = 1 << Shift;
        TilesX = ((width - 1) >> Shift) + 1;
        TilesY = ((depth - 1) >> Shift) + 1;
        _blocksX = (width + Block - 1) / Block;
        _blocksY = (depth + Block - 1) / Block;
        Data = new byte[width * depth];
        _dirty = new bool[TilesX * TilesY];
        _filled = new int[_blocksX * _blocksY];
        _filledCount = _filled.Length; // nothing to fill until the first level is set
        _scratch = new byte[Size * Size];
        var images = new Godot.Collections.Array<Image>();
        for (int t = 0; t < TilesX * TilesY; t++) images.Add(Image.CreateFromData(Size, Size, false, Image.Format.R8, _scratch));
        Texture = new Texture2DArray();
        Texture.CreateFromImages(images);
    }

    /// <summary>Blocks still to fill for the current level (in view or not).</summary>
    public bool Waiting => _filledCount < _filled.Length;

    private int BlockOf(int x, int y) => (y / Block) * _blocksX + x / Block;

    /// <summary>Whether the block holding column (x, y) has been filled for <paramref name="level"/> (a chunk change there
    /// patches it; otherwise its fill, still to come, reads the change anyway).</summary>
    public bool FilledAt(int x, int y, int level) => level == _level && _filled[BlockOf(x, y)] == _generation;

    /// <summary>Marks the tile holding column (x, y) for upload (its texels were patched).</summary>
    public void Touch(int x, int y) => _dirty[(y >> Shift) * TilesX + (x >> Shift)] = true;

    /// <summary>The view level changed (or the whole cap is to be made again): every block is to fill again, those within
    /// <paramref name="radius"/> of (cx, cy) at once, the rest by <see cref="Continue"/> as they are seen.</summary>
    public void Restart(VoxelWorld world, int level, float cx, float cy, float radius)
    {
        // A new generation, even for the level last filled: changes made meanwhile on other levels were not patched in.
        _generation++;
        _level = level;
        _filledCount = 0;
        _batch.Clear();
        int bx0 = Math.Max(0, (int)((cx - radius) / Block)), bx1 = Math.Min(_blocksX - 1, (int)((cx + radius) / Block));
        int by0 = Math.Max(0, (int)((cy - radius) / Block)), by1 = Math.Min(_blocksY - 1, (int)((cy + radius) / Block));
        for (int by = by0; by <= by1; by++)
        for (int bx = bx0; bx <= bx1; bx++)
            if (Distance(bx, by, cx, cy) <= radius) _batch.Add(by * _blocksX + bx);
        Fill(world);
    }

    /// <summary>
    /// Fills waiting blocks the camera can see (within <paramref name="reach"/> of (cx, cy), or inside <paramref name="seenBox"/>
    /// and meeting the view's footprint as <paramref name="seen"/> says: x0, y0, size), nearest first, until
    /// <paramref name="budgetMs"/> is spent. True if any were.
    /// </summary>
    public bool Continue(VoxelWorld world, float cx, float cy, float reach, (float X0, float Y0, float X1, float Y1) seenBox,
        Func<float, float, float, bool> seen, double budgetMs)
    {
        if (!Waiting) return false;
        var clock = Stopwatch.StartNew();
        int bcx = Math.Clamp((int)(cx / Block), 0, _blocksX - 1), bcy = Math.Clamp((int)(cy / Block), 0, _blocksY - 1);
        // Rings out to the farthest block anything in view could be in (the reach's square and the footprint's box).
        float lx = Math.Min(cx - reach, seenBox.X0), hx = Math.Max(cx + reach, seenBox.X1);
        float ly = Math.Min(cy - reach, seenBox.Y0), hy = Math.Max(cy + reach, seenBox.Y1);
        int rings = (int)MathF.Ceiling(Math.Max(Math.Max(bcx - lx / Block, hx / Block - bcx), Math.Max(bcy - ly / Block, hy / Block - bcy))) + 1;
        rings = Math.Min(rings, Math.Max(Math.Max(bcx, _blocksX - 1 - bcx), Math.Max(bcy, _blocksY - 1 - bcy)));
        bool InBox(int bx, int by) => bx * Block + Block >= seenBox.X0 && bx * Block <= seenBox.X1 && by * Block + Block >= seenBox.Y0 && by * Block <= seenBox.Y1;
        int batchSize = Math.Max(2, System.Environment.ProcessorCount);
        bool any = false;
        _batch.Clear();
        for (int r = 0; r <= rings; r++)
        {
            // The ring r blocks out (Chebyshev) round the centre's block, clipped to the map.
            for (int by = bcy - r; by <= bcy + r; by++)
            {
                if ((uint)by >= (uint)_blocksY) continue;
                int step = by == bcy - r || by == bcy + r ? 1 : 2 * r;
                for (int bx = bcx - r; bx <= bcx + r; bx += Math.Max(1, step))
                {
                    if ((uint)bx >= (uint)_blocksX) continue;
                    int b = by * _blocksX + bx;
                    if (_filled[b] == _generation) continue;
                    if (Distance(bx, by, cx, cy) > reach && !(InBox(bx, by) && seen(bx * Block, by * Block, Block))) continue;
                    _batch.Add(b);
                    if (_batch.Count < batchSize) continue;
                    Fill(world);
                    any = true;
                    if (clock.Elapsed.TotalMilliseconds >= budgetMs) return true;
                }
            }
        }
        if (_batch.Count > 0) { Fill(world); any = true; }
        return any;
    }

    private void Fill(VoxelWorld world)
    {
        if (_batch.Count == 0) return;
        int level = _level;
        Parallel.ForEach(_batch, b =>
        {
            int x0 = b % _blocksX * Block, y0 = b / _blocksX * Block;
            CutCap.Fill(world, level, x0, y0, Math.Min(Block, _width - x0), Math.Min(Block, _depth - y0), Data, _peeked);
        });
        _peeked.Clear(); // chunks generated just to read: let go (eviction let go of them for a reason)
        foreach (int b in _batch)
        {
            if (_filled[b] == _generation) continue;
            _filled[b] = _generation;
            _filledCount++;
            Touch(b % _blocksX * Block, b / _blocksX * Block);
        }
        _batch.Clear();
    }

    private float Distance(int bx, int by, float cx, float cy)
    {
        float x0 = bx * Block, y0 = by * Block, x1 = Math.Min(x0 + Block, _width), y1 = Math.Min(y0 + Block, _depth);
        float dx = Math.Max(0, Math.Max(x0 - cx, cx - x1)), dy = Math.Max(0, Math.Max(y0 - cy, cy - y1));
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Uploads the tiles whose texels changed.</summary>
    public void Upload()
    {
        var rid = Texture.GetRid();
        for (int t = 0; t < _dirty.Length; t++)
        {
            if (!_dirty[t]) continue;
            _dirty[t] = false;
            int x0 = t % TilesX << Shift, y0 = t / TilesX << Shift;
            int sx = Math.Min(Size, _width - x0), sy = Math.Min(Size, _depth - y0);
            if (sx < Size || sy < Size) Array.Clear(_scratch);
            for (int y = 0; y < sy; y++) Buffer.BlockCopy(Data, (y0 + y) * _width + x0, _scratch, y * Size, sx);
            RenderingServer.Texture2DUpdate(rid, Image.CreateFromData(Size, Size, false, Image.Format.R8, _scratch), t);
        }
    }
}
