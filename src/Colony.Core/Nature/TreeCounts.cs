using Colony.Core.Procedural;

namespace Colony.Core.Nature;

/// <summary>
/// How many trees stand on the ground (not on a sky island) in each square of <see cref="Fine"/> and of
/// <see cref="Coarse"/> columns, for the far view's woodland. Counted per flora region and recounted only when that
/// region's <see cref="Flora.RegionVersion"/> moves, so a coarse far block (thousands of columns across, millions of
/// plants) reads a few thousand counts instead of walking every plant. A view-side cache: not sim state, never saved;
/// make a new one with a new <see cref="Flora"/> (a loaded world). Thread-safe (far blocks sample on workers); a
/// region read while the sim changes it throws (the list moved under it) and is counted again next time.
/// </summary>
public sealed class TreeCounts
{
    public const int Fine = 4, Coarse = 32;
    private const int FinePer = Flora.RegionSize / Fine, CoarsePer = Flora.RegionSize / Coarse;

    private readonly Flora _flora;
    private readonly SkyIslands? _sky;
    private readonly int[] _version;
    private readonly byte[]?[] _fine;
    private readonly ushort[]?[] _coarse;

    public TreeCounts(Flora flora, SkyIslands? sky)
    {
        _flora = flora;
        _sky = sky;
        int n = flora.RegionsX * flora.RegionsY;
        _version = new int[n];
        _fine = new byte[n][];
        _coarse = new ushort[n][];
    }

    /// <summary>
    /// Adds to <paramref name="trees"/> (index (y - ay) / cell * stride + (x - ax) / cell) the ground trees of every
    /// column in [ax, ax + stride * cell) x [ay, ay + rows * cell). <paramref name="cell"/> is a multiple of
    /// <see cref="Fine"/> and <paramref name="ax"/>, <paramref name="ay"/> are multiples of it, as far blocks are.
    /// </summary>
    public void Add(int ax, int ay, int stride, int rows, int cell, int[] trees)
    {
        lock (_version) AddLocked(ax, ay, stride, rows, cell, trees);
    }

    private void AddLocked(int ax, int ay, int stride, int rows, int cell, int[] trees)
    {
        if (cell % Fine != 0 || ax % cell != 0 || ay % cell != 0) throw new ArgumentException("Cells must align with the count grid.");
        bool coarse = cell % Coarse == 0;
        int g = coarse ? Coarse : Fine, per = coarse ? CoarsePer : FinePer;
        int x1 = ax + stride * cell, y1 = ay + rows * cell;
        int rx0 = Math.Max(0, ax) >> Flora.RegionShift, ry0 = Math.Max(0, ay) >> Flora.RegionShift;
        int rx1 = Math.Min(_flora.RegionsX - 1, (x1 - 1) >> Flora.RegionShift), ry1 = Math.Min(_flora.RegionsY - 1, (y1 - 1) >> Flora.RegionShift);
        for (int ry = ry0; ry <= ry1; ry++)
        for (int rx = rx0; rx <= rx1; rx++)
        {
            int r = ry * _flora.RegionsX + rx;
            Ensure(r, rx, ry);
            int ox = rx << Flora.RegionShift, oy = ry << Flora.RegionShift;
            for (int sy = 0; sy < per; sy++)
            {
                int y = oy + sy * g;
                if (y < ay || y >= y1) continue;
                int row = (y - ay) / cell * stride;
                for (int sx = 0; sx < per; sx++)
                {
                    int x = ox + sx * g;
                    if (x < ax || x >= x1) continue;
                    int c = coarse ? _coarse[r]![sy * per + sx] : _fine[r]![sy * per + sx];
                    if (c != 0) trees[row + (x - ax) / cell] += c;
                }
            }
        }
    }

    private void Ensure(int r, int rx, int ry)
    {
        int v = _flora.RegionVersion(rx, ry);
        var fine = _fine[r];
        if (fine != null && _version[r] == v) return;
        fine ??= _fine[r] = new byte[FinePer * FinePer];
        var coarse = _coarse[r] ??= new ushort[CoarsePer * CoarsePer];
        Array.Clear(fine);
        Array.Clear(coarse);
        int ox = rx << Flora.RegionShift, oy = ry << Flora.RegionShift;
        foreach (var p in _flora.InRegion(rx, ry))
        {
            if (!PlantInfo.IsTree(p.Kind)) continue;
            int x = p.Position.X, y = p.Position.Y;
            if (_sky != null && p.Position.Z > _sky.BottomAt(x, y)) continue; // on an island: not the land's woods
            int lx = x - ox, ly = y - oy;
            fine[ly / Fine * FinePer + lx / Fine]++;
            coarse[ly / Coarse * CoarsePer + lx / Coarse]++;
        }
        _version[r] = v;
    }
}
