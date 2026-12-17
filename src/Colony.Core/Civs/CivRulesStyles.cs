using Colony.Core.Industry;
using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Civs;

/// <summary>
/// The peoples' own architectures (<see cref="CivStyle"/>), beside the halls every rule set builds by default. The sky
/// people (the aliens) raise their halls and workshops as round platforms hanging in the air, each with a lift down to
/// the street, roof their workshops as saucers, lay their streets as rings round the heart joined by spokes and pave
/// their plaza in rings, like a crop circle. The reef people (the kaijin) raise stepped pagodas (<see cref="BuildingPlan"/>)
/// and put torii gates over their streets. A civilization from before styles keeps the halls.
/// </summary>
public partial class CivRules
{
    // ---- The sky: platforms ------------------------------------------------------------------------------------------

    /// <summary>How high a platform hangs over the ground under it (levels between, the lowest the ground's own).</summary>
    public const int PlatformLift = 3;

    /// <summary>Whether a column of a plot lies in the round it is built to (the ellipse inscribed in its box).</summary>
    public static bool InDisc((int X0, int Y0, int X1, int Y1) b, int x, int y)
    {
        if (x < b.X0 || x > b.X1 || y < b.Y0 || y > b.Y1) return false;
        long w = b.X1 - b.X0 + 1, d = b.Y1 - b.Y0 + 1;
        long dx = 2 * x - (b.X0 + b.X1), dy = 2 * y - (b.Y0 + b.Y1);
        return dx * dx * d * d + dy * dy * w * w <= w * w * d * d;
    }

    /// <summary>
    /// A hall or workshop of the sky people, raised: a round deck <see cref="PlatformLift"/> (now and then one more) levels
    /// over the plot's ground, nothing under it but the lift (a stair up from the ground at its edge nearest its street).
    /// Only where the air over every column of it is clear; false (and nothing built) where not, and it stands on the
    /// ground. <paramref name="raised"/>: the level of its floor.
    /// </summary>
    protected bool Platform(ColonySim sim, CivSite site, (int X0, int Y0, int X1, int Y1) box, int z, int seed, out int raised)
    {
        var w = sim.World;
        raised = z + PlatformLift + (Roll(seed, 9, 0, 0x5c1) < 0.35f ? 1 : 0);
        if (raised + 3 >= w.Height) return false;
        for (int y = box.Y0; y <= box.Y1; y++)
        for (int x = box.X0; x <= box.X1; x++)
        {
            if (!InDisc(box, x, y)) continue;
            for (int zz = Surface(sim, x, y) + 1; zz <= raised + 2; zz++)
            {
                var p = new TilePos(x, y, zz);
                if (w.Get(p) != TileType.Air || (zz > z && w.FloorAt(p) != 0) || sim.Rooms.RoomAt(p) != null || sim.Water.MassAt(p) >= Fluids.Water.MinMass) return false;
            }
        }
        // The lift: the cell on its rim nearest its street.
        var road = NearestRoad(site, box);
        TilePos? lift = null;
        int best = int.MaxValue;
        for (int y = box.Y0; y <= box.Y1; y++)
        for (int x = box.X0; x <= box.X1; x++)
        {
            if (!InDisc(box, x, y) || (InDisc(box, x + 1, y) && InDisc(box, x - 1, y) && InDisc(box, x, y + 1) && InDisc(box, x, y - 1))) continue;
            int dd = Math.Abs(x - road.X) + Math.Abs(y - road.Y);
            if (dd < best) { best = dd; lift = new TilePos(x, y, Surface(sim, x, y) + 1); }
        }
        if (lift is not { } s || !Movement.IsStandable(w, s)) return false;
        for (int y = box.Y0; y <= box.Y1; y++)
        for (int x = box.X0; x <= box.X1; x++)
        {
            if (!InDisc(box, x, y)) continue;
            var p = new TilePos(x, y, raised);
            w.Set(p, TileType.Deck);
            w.SetFloor(p, site.Floor);
        }
        for (int zz = s.Z; zz <= raised; zz++)
            w.Set(s with { Z = zz }, zz == s.Z ? TileType.UpStair : zz == raised ? TileType.DownStair : TileType.UpDownStair);
        return true;
    }

    /// <summary>A sky people's workshop on its platform: walled round its rim (its door to the street side, over the
    /// drop: a balcony), its middle raised a storey under the accent roof and its rim roofed low, a saucer.</summary>
    protected void BuildSaucer(ColonySim sim, Civilization civ, CivSite site, Room room, (int X0, int Y0, int X1, int Y1) box, int seed)
    {
        var road = NearestRoad(site, box);
        foreach (var c in room.Cells)
            if (!TileInfo.IsStair(sim.World.Get(c))) sim.World.SetFloor(c, site.Floor);
        int wall = Vary(civ.People.WallMaterials, site.Wall, seed, 0x3b5), roof = Vary(civ.People.RoofMaterials, site.Roof, seed, 0x3b6);
        if (site.Roof <= 0) roof = 0;
        WallRoom(sim, site, room, road, wall);
        int floor = room.Cells.Min(c => c.Z);
        var inner = (box.X0 + 1, box.Y0 + 1, box.X1 - 1, box.Y1 - 1);
        bool dome = box.X1 - box.X0 >= 4 && box.Y1 - box.Y0 >= 4;
        var cols = Columns(room).Select(c => new CivColumn(c.X, c.Y, floor, dome && InDisc(inner, c.X, c.Y) && !Rim(c.X, c.Y) ? floor + 1 : floor, default)).ToList();
        var mid = new TilePos((box.X0 + box.X1) / 2, (box.Y0 + box.Y1) / 2, 0);
        BuildUp(sim, site, cols, mid, site.Upper, site.Accent, roof, site.AccentRoof > 0 ? site.AccentRoof : roof);

        bool Rim(int x, int y) => !room.CellSet.Contains(new TilePos(x + 1, y, floor)) || !room.CellSet.Contains(new TilePos(x - 1, y, floor))
                                  || !room.CellSet.Contains(new TilePos(x, y + 1, floor)) || !room.CellSet.Contains(new TilePos(x, y - 1, floor));
    }

    // ---- The sky: ring streets ---------------------------------------------------------------------------------------

    /// <summary>The radius of a sky site's <paramref name="k"/>th ring street round its heart.</summary>
    public static int RingRadius(int k) => Balance.CivCoreRadius + 4 + 7 * k;

    /// <summary>
    /// A sky site's streets: rings round the heart joined by spokes. The first step leads a spoke out to the first ring and
    /// runs the ring both ways from it; after that, from a street cell (rolled), on round its ring, or a spoke out to the
    /// next ring and that ring both ways. Each cell is planned as the others' (paved as the buildings along it come), and
    /// each ring stops where the ground steps more than a level, water or a plot is in the way.
    /// </summary>
    protected void ExtendRings(ColonySim sim, Civilizations civs, CivSite site)
    {
        int n = site.RoadCells.Count;
        int seed = site.Id * 613 + site.Steps * 7 + n;
        int len = RoadLength(site, n + site.Steps) * 2;
        if (n == 0)
        {
            int dir = (int)(Roll(seed, 1, 0, 0xe7) * 8);
            int r = Balance.CivCoreRadius + 1;
            int end = Spoke(sim, civs, site, site.Center.X + Dirs[dir].X * r, site.Center.Y + Dirs[dir].Y * r, dir, RingRadius(0), -1);
            if (end >= 0) { Arc(sim, civs, site, end, RingRadius(0), 1, len / 2); Arc(sim, civs, site, end, RingRadius(0), -1, len / 2); }
            return;
        }
        int i = (int)(Roll(seed, 2, 0, 0xe7) * n);
        var from = site.RoadCells[i];
        int dx = from.X - site.Center.X, dy = from.Y - site.Center.Y;
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        int k = 0;
        while (k < 12 && RingRadius(k) + 3.5f < dist) k++;
        bool onRing = MathF.Abs(dist - RingRadius(k)) <= 1.5f;
        if (onRing && Roll(seed, 3, 0, 0xe7) < 0.6f)
            Arc(sim, civs, site, i, RingRadius(k), Roll(seed, 4, 0, 0xe7) < 0.5f ? 1 : -1, len);
        else
        {
            int next = onRing || dist > RingRadius(k) ? k + 1 : k;
            int dir = Outward(dx, dy);
            int end = Spoke(sim, civs, site, from.X + Dirs[dir].X, from.Y + Dirs[dir].Y, dir, RingRadius(next), i);
            if (end >= 0) { Arc(sim, civs, site, end, RingRadius(next), 1, len / 2); Arc(sim, civs, site, end, RingRadius(next), -1, len / 2); }
        }
        site.Steps++;
    }

    /// <summary>Of the eight ways, the one nearest straight out from the centre along an offset.</summary>
    private static int Outward(int dx, int dy)
    {
        int sx = Math.Sign(dx), sy = Math.Sign(dy);
        if (Math.Abs(dx) > 2 * Math.Abs(dy)) sy = 0;
        else if (Math.Abs(dy) > 2 * Math.Abs(dx)) sx = 0;
        if (sx == 0 && sy == 0) sx = 1;
        return DirOf(sx, sy);
    }

    private static int DirOf(int dx, int dy)
    {
        for (int d = 0; d < 8; d++)
            if (Dirs[d].X == dx && Dirs[d].Y == dy) return d;
        return 0;
    }

    /// <summary>A straight street from a column out along <paramref name="dir"/> until it reaches <paramref name="radius"/>
    /// from the centre (or the way is barred). The planned index of its last cell, or -1 if none was planned.</summary>
    private int Spoke(ColonySim sim, Civilizations civs, CivSite site, int x, int y, int dir, int radius, int parent)
    {
        var world = sim.World;
        if (!world.InBounds(x, y, 0) || !RoadOk(sim, civs, site, x, y)) return -1;
        if (parent >= 0 && Math.Abs(Surface(sim, x, y) - site.RoadCells[parent].Z + 1) > 1) return -1;
        int last = parent;
        PlanCell(sim, civs, site, x, y, dir, ref last);
        var (dx, dy) = Dirs[dir];
        for (int guard = 0; guard < 64; guard++)
        {
            int ox = x - site.Center.X, oy = y - site.Center.Y;
            if (ox * ox + oy * oy >= radius * radius) break;
            if (!StreetStep(sim, civs, site, ref x, ref y, dx, dy, dir, ref last)) break;
        }
        return last;
    }

    /// <summary>A street round a ring (<paramref name="radius"/> about the centre) from a planned cell, one way
    /// (<paramref name="way"/>: 1 or -1) for up to <paramref name="length"/> cells.</summary>
    private void Arc(ColonySim sim, Civilizations civs, CivSite site, int from, int radius, int way, int length)
    {
        var ring = RingCells(radius);
        var at = site.RoadCells[from];
        int x = at.X, y = at.Y, j = 0, near = int.MaxValue;
        for (int q = 0; q < ring.Length; q++)
        {
            int ex = site.Center.X + ring[q].X - x, ey = site.Center.Y + ring[q].Y - y;
            if (ex * ex + ey * ey < near) { near = ex * ex + ey * ey; j = q; }
        }
        int last = from;
        for (int s = 0; s < length; s++)
        {
            j = (j + way + ring.Length) % ring.Length;
            int nx = site.Center.X + ring[j].X, ny = site.Center.Y + ring[j].Y;
            int dx = nx - x, dy = ny - y;
            if (dx == 0 && dy == 0) continue;
            if (Math.Abs(dx) > 1 || Math.Abs(dy) > 1) break;
            if (!StreetStep(sim, civs, site, ref x, ref y, dx, dy, DirOf(dx, dy), ref last)) break;
        }
    }

    /// <summary>One step of a planned street to the next column (a diagonal paves its corner too, so the way stays one
    /// walkable strip). False where the way is barred or steps more than a level.</summary>
    private bool StreetStep(ColonySim sim, Civilizations civs, CivSite site, ref int x, ref int y, int dx, int dy, int dir, ref int last)
    {
        var world = sim.World;
        int nx = x + dx, ny = y + dy;
        int h = Surface(sim, x, y);
        if (!world.InBounds(nx, ny, 0) || !RoadOk(sim, civs, site, nx, ny) || Math.Abs(Surface(sim, nx, ny) - h) > 1) return false;
        if (dx != 0 && dy != 0)
        {
            if (RoadOk(sim, civs, site, x + dx, y) && Math.Abs(Surface(sim, x + dx, y) - h) <= 1) PlanCell(sim, civs, site, x + dx, y, dir, ref last);
            else if (RoadOk(sim, civs, site, x, y + dy) && Math.Abs(Surface(sim, x, y + dy) - h) <= 1) PlanCell(sim, civs, site, x, y + dy, dir, ref last);
            else return false;
        }
        x = nx;
        y = ny;
        PlanCell(sim, civs, site, x, y, dir, ref last);
        return true;
    }

    private static readonly Dictionary<int, (int X, int Y)[]> Rings = new();

    /// <summary>The columns of a circle of a radius about the origin (those within half a cell of it), in order round it:
    /// whole numbers only, the same everywhere.</summary>
    public static (int X, int Y)[] RingCells(int radius)
    {
        lock (Rings)
        {
            if (Rings.TryGetValue(radius, out var had)) return had;
            var list = new List<(int X, int Y)>();
            int lo = (2 * radius - 1) * (2 * radius - 1), hi = (2 * radius + 1) * (2 * radius + 1);
            for (int y = -radius - 1; y <= radius + 1; y++)
            for (int x = -radius - 1; x <= radius + 1; x++)
            {
                int d = 4 * (x * x + y * y);
                if (d >= lo && d < hi) list.Add((x, y));
            }
            list.Sort((a, b) =>
            {
                int ha = a.Y > 0 || (a.Y == 0 && a.X > 0) ? 0 : 1, hb = b.Y > 0 || (b.Y == 0 && b.X > 0) ? 0 : 1;
                if (ha != hb) return ha.CompareTo(hb);
                long cross = (long)a.X * b.Y - (long)a.Y * b.X;
                return cross > 0 ? -1 : cross < 0 ? 1 : (a.X * a.X + a.Y * a.Y).CompareTo(b.X * b.X + b.Y * b.Y);
            });
            var ring = list.ToArray();
            Rings[radius] = ring;
            return ring;
        }
    }

    /// <summary>A sky site's plaza: rings round its heart paved in its road's material with the ground left between, like a
    /// crop circle.</summary>
    protected static void PaveCropCircle(ColonySim sim, Civilizations civs, CivSite site, Room heart)
    {
        int reach = 0;
        foreach (var c in heart.Cells)
        {
            int dx = c.X - site.Center.X, dy = c.Y - site.Center.Y;
            reach = Math.Max(reach, dx * dx + dy * dy);
        }
        int r = (int)MathF.Ceiling(MathF.Sqrt(reach)) + 4;
        for (int y = site.Center.Y - r; y <= site.Center.Y + r; y++)
        for (int x = site.Center.X - r; x <= site.Center.X + r; x++)
        {
            int dx = x - site.Center.X, dy = y - site.Center.Y, d2 = dx * dx + dy * dy;
            if (d2 > r * r || !sim.World.InBounds(x, y, 0)) continue;
            int ring = (int)MathF.Round(MathF.Sqrt(d2));
            if (ring % 2 == 1 && dx != 0 && dy != 0) continue; // the ground between the rings (the four ways in stay paved)
            var cell = new TilePos(x, y, Surface(sim, x, y) + 1);
            if (heart.CellSet.Contains(cell) || !Movement.IsStandable(sim.World, cell) || !Buildable(sim, civs.All[site.Civ].People, cell) || sim.Rooms.RoomAt(cell) != null) continue;
            if (civs.Claimed(x, y, roadsToo: false)) continue;
            sim.Flora.Remove(cell, out _);
            sim.World.SetFloor(cell, site.Road);
        }
    }

    // ---- The reef: torii -------------------------------------------------------------------------------------------

    /// <summary>
    /// A torii over a reef people's street as it is paved: where a street leaves the heart, and now and then along a
    /// straight run (rolled per cell). Two posts on the columns either side (walled round in the site's accent, three
    /// levels high), a lintel roofed over both and the street between, reaching a column past each post. Only where both
    /// posts' columns are free and level with the street; each post is claimed as a plot of one column.
    /// </summary>
    protected static void Torii(ColonySim sim, Civilizations civs, CivSite site, int k)
    {
        var w = sim.World;
        var at = site.RoadCells[k];
        var (dx, dy) = Dirs[site.RoadDirs[k]];
        if (dx != 0 && dy != 0) return;
        if (site.RoadParent[k] >= 0 && Roll(site.Id, at.X, at.Y, 0x7011) >= 0.08f) return;
        int px = -dy, py = dx, z = at.Z;
        if (z + 3 >= w.Height) return;
        foreach (int s in new[] { 1, -1 })
        {
            int x = at.X + px * s, y = at.Y + py * s;
            if (!w.InBounds(x, y, 0) || civs.Claimed(x, y, roadsToo: true) || Surface(sim, x, y) + 1 != z) return;
            for (int zz = z; zz <= z + 2; zz++)
            {
                var p = new TilePos(x, y, zz);
                if (w.Get(p) != TileType.Air || sim.Rooms.RoomAt(p) != null) return;
            }
        }
        int post = site.Accent > 0 ? site.Accent : site.Wall;
        int lintel = site.AccentRoof > 0 ? site.AccentRoof : site.Roof;
        if (lintel <= 0) return;
        foreach (int s in new[] { 1, -1 })
        {
            int x = at.X + px * s, y = at.Y + py * s;
            for (int zz = z; zz <= z + 2; zz++)
            {
                var p = new TilePos(x, y, zz);
                foreach (var (ex, ey) in Four)
                {
                    var n = p.Offset(ex, ey, 0);
                    if (w.InBounds(n)) SetEdge(sim, p, n, EdgeInfo.Make(EdgeKind.Wall, post));
                }
            }
            sim.Flora.Remove(new TilePos(x, y, z), out _);
            civs.Claim(site, x, y, x, y);
        }
        for (int s = -2; s <= 2; s++)
        {
            var top = new TilePos(at.X + px * s, at.Y + py * s, z + 2);
            if (w.InBounds(top) && w.Get(top) == TileType.Air && w.RoofAt(top) == 0) w.SetRoof(top, lintel);
        }
    }
}
