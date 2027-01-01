namespace Colony.Core.Procedural;

/// <summary>
/// New colony's check of a world's seas against the Seas option. Whether a plate is continental is a roll per plate, and a
/// map holds only a handful of plates, so one seed's "Coasts" can come out half sea and another's "Islands" mostly land. The
/// landform (plates, climate, erosion on the coarse grid: a second or two) is built first and its sea measured
/// (<see cref="Landform.SeaShare"/>); a world outside the option's band is rejected and the next seed tried. The accepted
/// seed is the world's: it is what the settings, saves and the other players carry, so nothing after depends on the
/// rejections (the check runs only where a world is first made, never where one is rebuilt).
/// </summary>
public static class SeaFit
{
    /// <summary>How many seeds New colony tries before it keeps the nearest miss.</summary>
    public const int Tries = 16;

    /// <summary>
    /// The share of the map that may be sea for each Seas option (measured over many seeds with the bench's <c>seas</c>
    /// mode), or null where the option has no sea or the generator no landform.
    /// </summary>
    public static (float Min, float Max)? Band(WorldShape shape) => shape.IsLegacy ? null : shape.Oceans switch
    {
        Oceans.Coasts => (0.05f, 0.30f),
        Oceans.Seas => (0.25f, 0.55f),
        Oceans.Islands => (0.60f, 0.90f),
        _ => null,
    };

    /// <summary>The seed tried after <paramref name="tried"/> misses (the first try is the seed asked for).</summary>
    public static int SeedAfter(int seed, int tried) =>
        tried == 0 ? seed : (int)(Noise.Hash(seed, tried, 7, 90_211) * 999_999) + 1;

    /// <summary>How far a share falls outside the band (0 inside it).</summary>
    public static float Miss((float Min, float Max) band, float share) =>
        share < band.Min ? band.Min - share : share > band.Max ? share - band.Max : 0f;

    /// <summary>The outcome: the recipe kept (its seed may differ from the one asked for), its landform (null for the first
    /// generator), its sea share, and how many seeds were turned down on the way.</summary>
    public readonly record struct Result(WorldGenSettings Settings, Landform? Landform, float SeaShare, int Rejected);

    /// <summary>
    /// Builds landforms from <paramref name="s"/>'s seed and the ones after it until one's seas fit the option (at most
    /// <paramref name="tries"/>; then the nearest miss). <paramref name="rejected"/> hears each seed turned down, its share
    /// and the band. Reports to <paramref name="progress"/> as the landform does (and throws if it is cancelled).
    /// </summary>
    public static Result Pick(WorldGenSettings s, WorldGenProgress? progress = null, int tries = Tries,
        Action<int, float, (float Min, float Max)>? rejected = null)
    {
        if (s.Shape.IsLegacy) return new Result(s, null, 0f, 0);
        var band = Band(s.Shape);
        Result? nearest = null;
        float nearestMiss = float.MaxValue;
        for (int k = 0; k < Math.Max(1, tries); k++)
        {
            var candidate = s with { Seed = SeedAfter(s.Seed, k) };
            var lf = Landform.Build(candidate, progress);
            float share = lf.SeaShare;
            var result = new Result(candidate, lf, share, k);
            if (band is not { } b) return result;
            float miss = Miss(b, share);
            if (miss == 0f) return result;
            rejected?.Invoke(candidate.Seed, share, b);
            if (miss < nearestMiss) { nearestMiss = miss; nearest = result; }
        }
        return nearest!.Value with { Rejected = Math.Max(1, tries) - 1 };
    }
}
