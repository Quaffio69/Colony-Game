using Xunit.Abstractions;
using Colony.Core.Procedural;

namespace Colony.Core.Tests;

/// <summary>
/// Generator 15: rivers wander and coasts fray. Before, rain on a gentle slope drained to the same axis neighbour every
/// tile (streams ruler-straight for hundreds of tiles, side by side like a comb), flats drained along the lines through
/// their outlet, and coasts followed plate seams, straight bisectors between two plates, for a thousand tiles and more.
/// </summary>
public class NaturalShapeTests(ITestOutputHelper output)
{
    /// <summary>River tiles in one-wide runs of 24+ along a row or column, as a share of all river tiles, and the longest.</summary>
    internal static (double Share, int Longest) StraightRivers(Terrain t)
    {
        int runTiles = 0, longest = 0, river = 0;
        bool River(int x, int y) => (uint)x < (uint)t.Width && (uint)y < (uint)t.Depth && t.Kind[y * t.Width + x] == SurfaceKind.RiverBed;
        for (int pass = 0; pass < 2; pass++)
        for (int a = 0; a < (pass == 0 ? t.Depth : t.Width); a++)
        {
            int len = 0;
            for (int b = 0; b <= (pass == 0 ? t.Width : t.Depth); b++)
            {
                int x = pass == 0 ? b : a, y = pass == 0 ? a : b;
                if (River(x, y) && (pass == 0 ? !River(x, y - 1) && !River(x, y + 1) : !River(x - 1, y) && !River(x + 1, y))) { len++; continue; }
                if (len >= 24) { runTiles += len; longest = Math.Max(longest, len); }
                len = 0;
            }
        }
        foreach (var k in t.Kind) if (k == SurfaceKind.RiverBed) river++;
        return ((double)runTiles / Math.Max(1, river), longest);
    }

    /// <summary>Coast tiles (land beside the sea) per thousand tiles of the shorter of land and sea: how frayed the coasts are.</summary>
    internal static double Coastline(Terrain t)
    {
        int coast = 0, sea = 0, land = 0;
        for (int y = 1; y < t.Depth - 1; y++)
        for (int x = 1; x < t.Width - 1; x++)
        {
            int i = y * t.Width + x;
            if (t.IsSea(i)) { sea++; continue; }
            land++;
            if (t.IsSea(i + 1) || t.IsSea(i - 1) || t.IsSea(i + t.Width) || t.IsSea(i - t.Width)) coast++;
        }
        return 1000.0 * coast / Math.Max(1, Math.Sqrt((double)Math.Min(sea, land) * t.Width));
    }

    [Theory]
    [InlineData(17)] // generator 14: 7.9% straight, runs to 157 tiles; generator 15: 1.1%, 37
    [InlineData(42)] // 7.9%, 159; 3.4%, 33 (coasts 204 -> 344)
    public void Rivers_Wander_AndCoasts_Fray(int seed)
    {
        GeneratedWorld Make(int g) => WorldGenerator.GenerateWithTerrain(new WorldGenSettings(seed, 1024, 1024, 384) { Shape = WorldShape.Default with { Generator = g } });
        var old = Make(14).Terrain;
        var now = Make(15).Terrain;
        var (oldShare, oldLongest) = StraightRivers(old);
        var (share, longest) = StraightRivers(now);
        output.WriteLine($"straight rivers: {oldShare:P1} (longest {oldLongest}) -> {share:P1} ({longest}); coast {Coastline(old):0} -> {Coastline(now):0}");
        Assert.True(share < 0.045 && share < oldShare, $"{share:P1} of river tiles in straight runs");
        Assert.True(longest < 64, $"a straight run of {longest}");
        Assert.True(Coastline(now) > 1.25 * Coastline(old), "coasts no more frayed than before");
    }
}
