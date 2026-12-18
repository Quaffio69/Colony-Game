using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Colony.Core.Meshing;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// The cut surface's per-column map (WorldView's cap: what the view level shows where the cut hides a tile top), kept in
/// square tiles, each a layer of a <see cref="Texture2DArray"/> (512 columns a side, larger if a map would need more than
/// 256 layers). A dig or a wall changes one tile's upload (256 KB) instead of the whole map's (64 MB at 8192, every change
/// on the view level), and a level change fills the tiles round the view at once and the rest a few a frame, nearest
/// first (filling a whole 8192 map was ~70 ms a level). A tile still waiting shows the level it was last filled for:
/// next to the new one, nearly the same.
/// </summary>
public sealed class CapTiles
{
    public readonly int Shift, Size, TilesX, TilesY;
    private readonly int _width, _depth;
    /// <summary>The whole map's texels (rows the map's width), as <see cref="CutCap"/> fills them.</summary>
    public readonly byte[] Data;
    private readonly bool[] _dirty;
    private readonly int[] _filled; // the level each tile was last filled for
    private readonly byte[] _scratch;
    private readonly List<int> _pending = new();
    private readonly List<int> _batch = new();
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
        Data = new byte[width * depth];
        _dirty = new bool[TilesX * TilesY];
        _filled = new int[TilesX * TilesY];
        Array.Fill(_filled, int.MinValue);
        _scratch = new byte[Size * Size];
        var images = new Godot.Collections.Array<Image>();
        for (int t = 0; t < TilesX * TilesY; t++) images.Add(Image.CreateFromData(Size, Size, false, Image.Format.R8, _scratch));
        Texture = new Texture2DArray();
        Texture.CreateFromImages(images);
    }

    /// <summary>Tiles still to fill for the current level (a level change is under way).</summary>
    public int Pending => _pending.Count;

    private (int X0, int Y0, int SX, int SY) Rect(int t)
    {
        int x0 = t % TilesX << Shift, y0 = t / TilesX << Shift;
        return (x0, y0, Math.Min(Size, _width - x0), Math.Min(Size, _depth - y0));
    }

    /// <summary>Whether the tile holding column (x, y) has been filled for <paramref name="level"/> (a chunk change there
    /// patches it; otherwise its fill, still to come, reads the change anyway).</summary>
    public bool FilledAt(int x, int y, int level) => _filled[(y >> Shift) * TilesX + (x >> Shift)] == level;

    /// <summary>Marks the tile holding column (x, y) for upload (its texels were patched).</summary>
    public void Touch(int x, int y) => _dirty[(y >> Shift) * TilesX + (x >> Shift)] = true;

    /// <summary>The view level changed: every tile is to fill again. The first time, all at once (nothing to show meanwhile);
    /// after that, the tiles within <paramref name="radius"/> of (cx, cy) at once and the rest by <see cref="Continue"/>.</summary>
    public void Restart(VoxelWorld world, int level, float cx, float cy, float radius)
    {
        _pending.Clear();
        bool first = _filled[0] == int.MinValue;
        // Every tile, even one last filled for this level: changes made meanwhile on other levels were not patched into it.
        for (int t = 0; t < _filled.Length; t++)
        {
            _pending.Add(t);
            _filled[t] = int.MinValue + 1;
        }
        Sort(cx, cy);
        _batch.Clear();
        foreach (int t in _pending)
            if (first || Distance(t, cx, cy) <= radius) _batch.Add(t);
        Fill(world, level);
    }

    /// <summary>Fills the next few waiting tiles, nearest (cx, cy) first; true if any were.</summary>
    public bool Continue(VoxelWorld world, int level, float cx, float cy, int count)
    {
        if (_pending.Count == 0) return false;
        Sort(cx, cy);
        _batch.Clear();
        for (int i = 0; i < _pending.Count && _batch.Count < count; i++) _batch.Add(_pending[i]);
        Fill(world, level);
        return true;
    }

    private void Fill(VoxelWorld world, int level)
    {
        if (_batch.Count == 0) return;
        Parallel.ForEach(_batch, t =>
        {
            var (x0, y0, sx, sy) = Rect(t);
            CutCap.Fill(world, level, x0, y0, sx, sy, Data);
        });
        foreach (int t in _batch)
        {
            _filled[t] = level;
            _dirty[t] = true;
            _pending.Remove(t);
        }
    }

    private void Sort(float cx, float cy) => _pending.Sort((a, b) => Distance(a, cx, cy).CompareTo(Distance(b, cx, cy)));

    private float Distance(int t, float cx, float cy)
    {
        var (x0, y0, sx, sy) = Rect(t);
        float dx = Math.Max(0, Math.Max(x0 - cx, cx - (x0 + sx))), dy = Math.Max(0, Math.Max(y0 - cy, cy - (y0 + sy)));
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
            var (x0, y0, sx, sy) = Rect(t);
            if (sx < Size || sy < Size) Array.Clear(_scratch);
            for (int y = 0; y < sy; y++) Buffer.BlockCopy(Data, (y0 + y) * _width + x0, _scratch, y * Size, sx);
            RenderingServer.Texture2DUpdate(rid, Image.CreateFromData(Size, Size, false, Image.Format.R8, _scratch), t);
        }
    }
}
