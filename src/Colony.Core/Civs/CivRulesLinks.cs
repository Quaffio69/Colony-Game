using Colony.Core.Industry;
using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Civs;

/// <summary>
/// How a people's sites are joined: each site (but its first) to the nearest of its people's older sites, once, by the
/// way its people go (the user's call, December 2026: sites "partially underground and connected (depending on race)").
/// A delving people digs a tunnel from the lowest hall under one heart to the lowest under the other, through sound
/// rock at one level (a stair shaft down to it at either end), sealed from the sky, caves and water; a people of the
/// surface lays a paved highway over the land between their streets, climbing a level at most a step, kept clear of
/// building (its cells claimed like streets). Wild folk keep to their lone sites. A way that can't be found is tried
/// again every <see cref="LinkRetryDays"/>.
/// </summary>
public partial class CivRules
{
    /// <summary>Days a site waits to try again for a way to its people's nearest site.</summary>
    public const int LinkRetryDays = 10;

    /// <summary>Columns a search for a way looks through at most (a budget in nodes, never in time).</summary>
    public const int LinkNodes = 60_000;

    /// <summary>Joins a site to the nearest of its people's older sites, by tunnel or highway. True when it is joined.</summary>
    public virtual bool Link(ColonySim sim, Civilizations civs, Civilization civ, CivSite site)
    {
        site.LinkTried = civs.Day;
        if (!FoundsSites(civ)) return false; // wild folk: lone sites
        CivSite? to = null;
        float best = float.MaxValue;
        foreach (var o in civ.SiteList)
        {
            if (o == site || o.Outpost || o.Id > site.Id) continue;
            float d = Dist(site.Center.X, site.Center.Y, o.Center.X, o.Center.Y);
            if (d < best) { best = d; to = o; }
        }
        if (to is null) return false;
        bool ok = civ.People.Delve > 0 ? DigTunnel(sim, site, to) : LayHighway(sim, civs, site, to);
        if (ok) site.LinkedTo = to.Id;
        return ok;
    }

    // ---- Tunnels ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// A tunnel between the halls under two hearts: at the level of the deeper (or lower, where the rock between won't
    /// take it), each cell sound rock with rock over and under it, no water beside it; a stair shaft at each end from its
    /// hall down to it. Floored in the site's road paving.
    /// </summary>
    protected virtual bool DigTunnel(ColonySim sim, CivSite site, CivSite to)
    {
        var w = sim.World;
        if (Mouths(sim, site) is not { Count: > 0 } a || Mouths(sim, to) is not { Count: > 0 } b) return false;
        int deepest = Math.Min(a[0].Z, b[0].Z);
        for (int attempt = 0; attempt < 4; attempt++)
        {
            int zt = deepest - attempt * 3;
            if (zt < 3) break;
            var ma = Mouth(sim, a, to.Center, zt);
            var mb = Mouth(sim, b, site.Center, zt);
            if (ma is not { } sa || mb is not { } sb) continue;
            var path = Route(w, sa.X, sa.Y, sb.X, sb.Y, (x, y) =>
            {
                var p = new TilePos(x, y, zt);
                if ((x == sa.X && y == sa.Y) || (x == sb.X && y == sb.Y)) return true;
                if (w.Get(p) == TileType.Air && w.FloorAt(p) != 0 && w.SurfaceLevel(x, y) > zt) return true; // a hall (or tunnel) dug before (under the rock: not a street paved on the surface at that level)
                if (!SoundColumn(sim, x, y, zt - 1, zt + 1) || !TileInfo.IsSolid(w.Get(p.Offset(0, 0, -1))) || !TileInfo.IsSolid(w.Get(p.Offset(0, 0, 1)))) return false; // rock under it and over it (not a hall's floor)
                foreach (var (dx, dy) in Four)
                    if (sim.Water.MassAt(p.Offset(dx, dy, 0)) >= Fluids.Water.MinMass) return false;
                return true;
            }, (x, y, nx, ny) => 1f);
            if (path is null) continue;
            site.LinkCells.Clear();
            foreach (var (x, y) in path)
            {
                var p = new TilePos(x, y, zt);
                if (TileInfo.IsSolid(w.Get(p))) w.Set(p, TileType.Air);
                if (w.FloorAt(p) == 0 || !TileInfo.IsStair(w.Get(p))) w.SetFloor(p, site.Road);
                site.LinkCells.Add(p);
            }
            Shaft(sim, site, sa, zt);
            Shaft(sim, site, sb, zt);
            site.Tunnel = true;
            return true;
        }
        return false;
    }

    /// <summary>The floor cells of the lowest hall dug under a site's heart, in (y, x) order, or null.</summary>
    private List<TilePos>? Mouths(ColonySim sim, CivSite site)
    {
        if (site.Heart(sim) is not { } heart || heart.Cells.Count == 0) return null;
        var w = sim.World;
        int ground = GroundLevel(heart);
        for (int d = MaxStoreys; d >= 1; d--)
        {
            int z = ground - 2 * d;
            if (z < 2) continue;
            var list = new List<TilePos>();
            foreach (var (x, y) in Columns(heart))
            {
                var p = new TilePos(x, y, z);
                if (w.Get(p) == TileType.Air && w.FloorAt(p) != 0) list.Add(p);
            }
            if (list.Count > 0) return list;
        }
        return null;
    }

    /// <summary>The hall cell to sink a tunnel's shaft from: one whose rock is sound down to <paramref name="zt"/>, nearest
    /// <paramref name="toward"/>.</summary>
    private static TilePos? Mouth(ColonySim sim, List<TilePos> halls, TilePos toward, int zt)
    {
        TilePos? best = null;
        float bestD = float.MaxValue;
        foreach (var c in halls)
        {
            if (TileInfo.IsStair(sim.World.Get(c))) continue;
            if (zt < c.Z && !SoundColumn(sim, c.X, c.Y, zt - 1, c.Z - 1)) continue;
            float d = Dist(c.X, c.Y, toward.X, toward.Y);
            if (d < bestD) { bestD = d; best = c; }
        }
        return best;
    }

    /// <summary>A stair down from a hall cell to a tunnel's level (none where they are one level).</summary>
    private static void Shaft(ColonySim sim, CivSite site, TilePos hall, int zt)
    {
        if (zt >= hall.Z) return;
        var w = sim.World;
        for (int z = zt; z <= hall.Z; z++)
        {
            var p = hall with { Z = z };
            w.Set(p, z == zt ? TileType.UpStair : z == hall.Z ? TileType.DownStair : TileType.UpDownStair);
            if (z == zt) w.SetFloor(p, site.Road);
            site.LinkCells.Add(p);
        }
    }

    // ---- Highways ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// A highway from a site's paved street nearest the other to the other's nearest: over the land, a level at most a
    /// step, round water, rooms, zones and others' plots; on paving already laid where it can. Paved in the site's road
    /// material, its woods cleared, its cells claimed so nobody builds over it.
    /// </summary>
    protected virtual bool LayHighway(ColonySim sim, Civilizations civs, CivSite site, CivSite to)
    {
        var w = sim.World;
        var a = Gate(sim, site, to.Center);
        var b = Gate(sim, to, site.Center);
        var path = Route(w, a.X, a.Y, b.X, b.Y, (x, y) =>
        {
            if ((x == a.X && y == a.Y) || (x == b.X && y == b.Y)) return true;
            if (x < 2 || y < 2 || x >= w.Width - 2 || y >= w.Depth - 2 || civs.Claimed(x, y, roadsToo: false)) return false;
            var stand = new TilePos(x, y, Surface(sim, x, y) + 1);
            if (!Movement.IsStandable(w, stand) || !DryFor(sim, civs.All[site.Civ].People, stand)) return false;
            return sim.Rooms.RoomAt(stand) is null && !sim.Stockpiles.Contains(stand) && !sim.Farms.Contains(stand) && !sim.Conveyors.Contains(stand);
        }, (x, y, nx, ny) =>
        {
            int dh = Math.Abs(Surface(sim, nx, ny) - Surface(sim, x, y));
            if (dh > 1) return float.NaN;
            var stand = new TilePos(nx, ny, Surface(sim, nx, ny) + 1);
            return (w.FloorAt(stand) != 0 ? 0.7f : 1f) + dh * 1.5f;
        });
        if (path is null) return false;
        site.LinkCells.Clear();
        foreach (var (x, y) in path)
        {
            var cell = new TilePos(x, y, Surface(sim, x, y) + 1);
            if (sim.Rooms.RoomAt(cell) is null)
            {
                sim.Flora.Remove(cell, out _);
                if (w.FloorAt(cell) == 0) w.SetFloor(cell, site.Road);
            }
            civs.ClaimRoad(x, y);
            site.LinkCells.Add(cell);
        }
        site.Tunnel = false;
        return true;
    }

    /// <summary>Where a highway leaves a site: its paved street cell nearest <paramref name="toward"/> (its centre if none).</summary>
    private static TilePos Gate(ColonySim sim, CivSite site, TilePos toward)
    {
        TilePos best = site.Center;
        float bestD = float.MaxValue;
        foreach (var c in site.PavedCells)
        {
            float d = Dist(c.X, c.Y, toward.X, toward.Y);
            if (d < bestD) { bestD = d; best = c; }
        }
        return best;
    }

    // ---- The search -------------------------------------------------------------------------------------------------

    /// <summary>
    /// The cheapest way over columns from one to another (4-way steps), within a box round both, looking through
    /// <see cref="LinkNodes"/> columns at most; <paramref name="cost"/> NaN forbids a step. Deterministic: ties broken by
    /// the column's index. Null if there is none within the budget.
    /// </summary>
    protected static List<(int X, int Y)>? Route(VoxelWorld world, int x0, int y0, int x1, int y1, Func<int, int, bool> passable, Func<int, int, int, int, float> cost)
    {
        const int margin = 32;
        int bx0 = Math.Max(0, Math.Min(x0, x1) - margin), by0 = Math.Max(0, Math.Min(y0, y1) - margin);
        int bx1 = Math.Min(world.Width - 1, Math.Max(x0, x1) + margin), by1 = Math.Min(world.Depth - 1, Math.Max(y0, y1) + margin);
        int bw = bx1 - bx0 + 1, bh = by1 - by0 + 1;
        var g = new float[bw * bh];
        var from = new int[bw * bh];
        Array.Fill(g, float.MaxValue);
        var open = new PriorityQueue<int, (float, int)>();
        int start = (y0 - by0) * bw + x0 - bx0, goal = (y1 - by0) * bw + x1 - bx0;
        g[start] = 0;
        from[start] = -1;
        open.Enqueue(start, (Heuristic(x0, y0), start));
        float Heuristic(int x, int y) => (Math.Abs(x - x1) + Math.Abs(y - y1)) * 0.7f;
        int seen = 0;
        while (open.TryDequeue(out int i, out var pri))
        {
            int x = bx0 + i % bw, y = by0 + i / bw;
            if (pri.Item1 > g[i] + Heuristic(x, y) + 1e-4f) continue; // a stale entry
            if (i == goal)
            {
                var path = new List<(int, int)>();
                for (int k = i; k >= 0; k = from[k]) path.Add((bx0 + k % bw, by0 + k / bw));
                path.Reverse();
                return path;
            }
            if (++seen > LinkNodes) return null;
            foreach (var (dx, dy) in Four)
            {
                int nx = x + dx, ny = y + dy;
                if (nx < bx0 || ny < by0 || nx > bx1 || ny > by1 || !passable(nx, ny)) continue;
                float step = cost(x, y, nx, ny);
                if (float.IsNaN(step)) continue;
                int j = (ny - by0) * bw + nx - bx0;
                float ng = g[i] + step;
                if (ng >= g[j]) continue;
                g[j] = ng;
                from[j] = i;
                open.Enqueue(j, (ng + Heuristic(nx, ny), j));
            }
        }
        return null;
    }
}
