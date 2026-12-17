using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Industry;

namespace ColonyGame;

/// <summary>
/// Which race's look a built wall, floor, roof or stair is drawn in (docs/design/bible.md: views draw by the owner's
/// race). Walls and coverings keep no owner, so the look comes from where they stand: inside a civilization's site, its
/// people's race; elsewhere the colony whose landing is nearest (one colony: always its own race). Cached per column
/// until a colony's side or the civilizations' sites change.
/// </summary>
public static class BuilderLook
{
    private static readonly Dictionary<long, int> s_cache = new();
    private static ColonySim? s_sim;
    private static long s_key = long.MinValue;

    /// <summary>A key that changes whenever <see cref="At"/> may answer differently (views rebuild on it).</summary>
    public static long Signature(ColonySim sim) => RaceLooks.Signature(sim) * 1_000_003L + sim.Civs.Version;

    /// <summary>The look (an index into <see cref="RaceLooks.Ids"/>) of what is built on column (x, y).</summary>
    public static int At(ColonySim sim, int x, int y)
    {
        long key = Signature(sim);
        if (!ReferenceEquals(sim, s_sim) || key != s_key)
        {
            s_cache.Clear();
            s_sim = sim;
            s_key = key;
        }
        long col = ((long)x << 32) | (uint)y;
        if (s_cache.TryGetValue(col, out int look)) return look;
        look = Find(sim, x, y);
        s_cache[col] = look;
        return look;
    }

    private static int Find(ColonySim sim, int x, int y)
    {
        if (sim.Civs.SiteAt(x, y) is { } site)
            foreach (var civ in sim.Civs.All)
                if (civ.Id == site.Civ) return RaceLooks.Of(civ.Race);
        int best = -1;
        long bestD = long.MaxValue;
        foreach (var f in sim.Factions)
        {
            if (f.IsCiv || f.Landing is not { } l) continue;
            long dx = l.X - x, dy = l.Y - y, d = dx * dx + dy * dy;
            if (d < bestD)
            {
                bestD = d;
                best = f.Id;
            }
        }
        return best >= 0 ? RaceLooks.OfFaction(sim, best) : RaceLooks.Of(System.Math.Max(0, Catalog.Skin));
    }
}
