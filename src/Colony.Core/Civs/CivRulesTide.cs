using Colony.Core.Navigation;
using Colony.Core.Procedural;

namespace Colony.Core.Civs;

/// <summary>
/// A people of the deep (<c>behaviour: "tide"</c>, with <c>build.underwater</c>: the kaijin): it founds its sites on the
/// sea floor (or a deep lake's bed) and builds there as other peoples do on a meadow, its halls, shrines and streets under
/// the water, its fields kelp beds, oyster beds and fish weirs (<see cref="PeopleDef.Underwater"/>; every builder's test of
/// wet ground goes through <see cref="CivRules.DryFor"/>). Only where it settles differs, so this overrides only the
/// habitat: a level, open bed with <see cref="Balance.TideMinDepth"/> to <see cref="Balance.TideMaxDepth"/> levels of
/// water over it, deeper the better up to the middle of that; a world with no such water (no sea, shallow lakes) leaves
/// it the shore, as a people of the shallows.
/// </summary>
public sealed class TideRules : CivRules
{
    public override float Habitat(ColonySim sim, Civilization civ, int x, int y, float jitter)
    {
        float deep = Deep(sim, civ, x, y, jitter);
        if (!float.IsNaN(deep)) return deep;
        float shore = base.Habitat(sim, civ, x, y, jitter);
        return float.IsNaN(shore) ? shore : shore - 6f; // any deep bed first
    }

    private static float Deep(ColonySim sim, Civilization civ, int x, int y, float jitter)
    {
        var w = sim.World;
        int margin = Math.Max(Balance.CivCoreRadius + 6, Math.Min(w.Width, w.Depth) / 24);
        if (x < margin || y < margin || x >= w.Width - margin || y >= w.Depth - margin) return float.NaN;
        var t = sim.Terrain;
        int z = Surface(sim, x, y);
        if (z < 0) return float.NaN;
        var stand = new World.TilePos(x, y, z + 1);
        if (!Movement.IsStandable(w, stand)) return float.NaN;
        var (depth, _) = sim.Water.DepthAt(stand);
        if (depth < Balance.TideMinDepth || depth > Balance.TideMaxDepth) return float.NaN;
        // Level round the heart (the monument grows to 13 across), and every column of it under the water, none a river.
        int lo = int.MaxValue, hi = int.MinValue, r = Balance.CivCoreRadius - 2;
        for (int dy = -r; dy <= r; dy += 2)
        for (int dx = -r; dx <= r; dx += 2)
        {
            int s = Surface(sim, x + dx, y + dy);
            if (t != null && t.Kind[(y + dy) * t.Width + x + dx] == SurfaceKind.RiverBed) return float.NaN;
            if (!Wet(sim, new World.TilePos(x + dx, y + dy, s + 1))) return float.NaN;
            lo = Math.Min(lo, s);
            hi = Math.Max(hi, s);
        }
        if (hi - lo > 1) return float.NaN;
        float mid = (Balance.TideMinDepth + Balance.TideMaxDepth) / 2f;
        float score = 4f - MathF.Abs(depth - mid) / mid * 2f;
        score += civ.People.Flat * (hi == lo ? 1f : 0.4f);
        return score + jitter * 1.5f;
    }
}
