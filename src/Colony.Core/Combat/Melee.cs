using Colony.Core.Agents;
using Colony.Core.Nature;
using Colony.Core.World;

namespace Colony.Core.Combat;

/// <summary>
/// Where fighters stand round a foe in close combat (docs/design/combat.md, Spreading out): each fighter claims a cell of
/// its own within its weapon's reach of its foe, with a clear line to it, that no other fighter stands on or has claimed
/// (colonists, folk, champions and beasts alike). Of the free cells it takes the nearest (where it stands, if that is
/// free; a spear prefers striking from two tiles off, over the front rank), so a crowd closing on one foe spreads round it
/// and flanks it. With no free cell in reach it waits a step or two behind (<c>queued</c>) and steps in when one frees.
/// Claims are each fighter's own field (a cache cleared by Settle), read live by the next to pick: fighters pick one after
/// another in the colonists' (and animals') fixed order, so it is deterministic.
/// </summary>
public sealed class Melee
{
    /// <summary>How near (tiles) a fighter must be to its foe before it picks a spot round it (further off it simply closes in).</summary>
    public const int Near = 4;

    /// <summary>A key naming a fighter: a colonist's id, or for an animal -1 - its id.</summary>
    public static int KeyOf(Colonist c) => c.Id;
    public static int KeyOf(Animal a) => -1 - a.Id;

    private readonly List<(TilePos Cell, int Key)> _near = new();

    /// <summary>The cell a fighter takes round its foe: a free one within reach (with a line to the foe), else a free one a
    /// step or two further out to wait on (<paramref name="queued"/>), else null (nowhere: it closes in as before).</summary>
    /// <param name="key">The fighter's own key (its claim and the cell it stands on don't count against it).</param>
    /// <param name="held">The cell it has claimed already (kept over an equal one: no dithering).</param>
    /// <param name="fits">Whether it can stand on a cell and get there.</param>
    public TilePos? Pick(ColonySim sim, int key, TilePos self, TilePos? held, TilePos foe, int reach, Func<TilePos, bool> fits, out bool queued)
    {
        queued = false;
        reach = Math.Clamp(reach, 1, 2);
        Gather(sim, key, foe, reach + 3);
        var w = sim.World;
        TilePos? best = null;
        int bestScore = int.MaxValue;
        for (int dz = -1; dz <= 1; dz++)
        for (int dy = -reach; dy <= reach; dy++)
        for (int dx = -reach; dx <= reach; dx++)
        {
            int ring = Math.Max(Math.Abs(dx), Math.Abs(dy));
            if (ring == 0) continue;
            var cell = foe.Offset(dx, dy, dz);
            int score = Score(self, held, cell) + (ring == reach ? 0 : 6);
            if (score >= bestScore || !w.InBounds(cell) || !Gear.InReach(cell, foe, reach) || Taken(cell) || !fits(cell)) continue;
            if (!Gear.LineOfSight(w, cell, foe)) continue;
            (best, bestScore) = (cell, score);
        }
        if (best is not null) return best;
        // No room in reach: wait behind, a ring or two out.
        for (int r = reach + 1; r <= reach + 2 && best is null; r++)
        for (int dz = -1; dz <= 1; dz++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
            var cell = foe.Offset(dx, dy, dz);
            int score = Score(self, held, cell);
            if (score >= bestScore || !w.InBounds(cell) || Taken(cell) || !fits(cell)) continue;
            (best, bestScore) = (cell, score);
        }
        queued = best is not null;
        return best;
    }

    /// <summary>Lower is better: near the fighter, where it stands best of all, the spot it holds next.</summary>
    private static int Score(TilePos self, TilePos? held, TilePos cell) =>
        cell == self ? -1000 : held == cell ? -500 : 16 * Math.Max(Math.Abs(cell.X - self.X), Math.Abs(cell.Y - self.Y)) + 4 * Math.Abs(cell.Z - self.Z);

    private bool Taken(TilePos cell)
    {
        foreach (var (c, _) in _near)
            if (c == cell) return true;
        return false;
    }

    /// <summary>The cells other fighters near a foe stand on or have claimed.</summary>
    private void Gather(ColonySim sim, int key, TilePos foe, int range)
    {
        _near.Clear();
        foreach (var c in sim.Colonists)
        {
            if (c.Id == key || c.Dead || c.Downed || c.Task != ColonistTask.Fight) continue;
            var at = c.MeleeSpot ?? c.NextStep ?? c.Position;
            if (Math.Max(Math.Abs(at.X - foe.X), Math.Abs(at.Y - foe.Y)) <= range && Math.Abs(at.Z - foe.Z) <= 3) _near.Add((at, c.Id));
        }
        sim.Wildlife.FightersNear(foe, range, key, _near);
    }
}
