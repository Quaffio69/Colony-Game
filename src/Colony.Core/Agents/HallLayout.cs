using Colony.Core.Industry;
using Colony.Core.Navigation;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>What a piece of a hall's hamlet is: a house of the folk, a road, or one of the things round them.</summary>
public enum HamletKind : byte { House, LongHouse, Road, Well, Tree, Barrels, Crates, Cart, Garden, Lamp, Bench, Statue, Stall }

/// <summary>
/// One piece of a hall's hamlet: what it is, its cell, the way its front faces (0 +x, 1 -x, 2 +y, 3 -y: a house's door,
/// toward the road or alley it opens on), how many stories a house has (1-4), a variant (0-2: colours, shape), and how
/// it sits in its cell: turned <see cref="Yaw"/> radians off its facing, set off by (<see cref="X"/>, <see cref="Y"/>)
/// tiles. A long house covers its cell and the next one across its front (+y when it faces along x, else +x).
/// </summary>
public readonly record struct HamletPiece(HamletKind Kind, TilePos Cell, int Facing, int Stories = 1, int Variant = 0, float Yaw = 0, float X = 0, float Y = 0);

/// <summary>
/// How a hall looks: a hamlet of the folk's own little houses (the view draws them in its race's style: homunculi's
/// timber-and-stone cottages, pips' stacked pods) along winding roads, with barrels, crates, carts, wells, trees,
/// gardens, lamps and benches between. Folk are counts, so this is the look of the place (and where the view's figures
/// walk and go in), not state: it follows from the floor, the tier and how many live there. O(cells x roads).
/// <para>
/// <b>Roads</b> (the user's call, December 2026: "randomly laid out, with roads throughout"): a small plaza round a well
/// at the middle of each level of the hall, a street from each way in (a few, for an open hall) and one from each of a
/// scatter of points about the floor, each found as the cheapest way over a noisy cost to the roads already there, so
/// they wind and branch. <b>Houses</b> line the roads, door to the road, each turned a little and set off in its cell
/// (now and then a long house of two cells); once the roads are lined, the cells behind fill in, each opening on an
/// alley kept clear for it. Every piece is laid in one fixed order (the roads from the middle out, the houses along
/// them, the infill last), and a hall shows as many of its houses as its folk need, the roads they stand on, and the
/// barrels, crates and carts beside them: a few folk are a few houses on a street or two; a full hall is a packed,
/// many-storied sprawl (<see cref="FolkPerStory"/> folk a cell a story, up to two stories under a ceiling and four where
/// the level above is open). Open ground left over holds trees and garden plots, fewer as the hall fills; lamps stand
/// along the roads, more as it fills.
/// </para>
/// <para>
/// Nothing that blocks a cell is put where it would cut the free floor in two: a cell is only taken if the free cells
/// round it stay joined round its ring (so the free floor stays one piece, every door reachable). The way in (floor
/// leading out, stairs, and the cell inside each) stays clear, as do crates and parts.
/// </para>
/// </summary>
public static class HallLayout
{
    /// <summary>Folk a cell of house holds per story.</summary>
    public const int FolkPerStory = 3;
    private static readonly (int X, int Y)[] Dir = [(1, 0), (-1, 0), (0, 1), (0, -1)];
    // The ring round a cell, in order (each 4-adjacent to the next): N, NE, E, SE, S, SW, W, NW (y up).
    private static readonly (int X, int Y)[] Ring = [(0, 1), (1, 1), (1, 0), (1, -1), (0, -1), (-1, -1), (-1, 0), (-1, 1)];

    /// <summary>How the folk a layout is drawn for are rounded: it changes a few folk at a time, not one at a time.</summary>
    public static int Stories(int folk) => (folk + FolkPerStory - 1) / FolkPerStory;

    /// <summary>The second cell of a long house.</summary>
    public static TilePos Second(HamletPiece p) => p.Facing < 2 ? new TilePos(p.Cell.X, p.Cell.Y + 1, p.Cell.Z) : new TilePos(p.Cell.X + 1, p.Cell.Y, p.Cell.Z);

    public static List<HamletPiece> Arrange(Room room, VoxelWorld world, int folkTier, int folk, Func<TilePos, bool>? blocked = null)
    {
        var placed = new List<HamletPiece>();
        var inside = room.CellSet;
        if (inside.Count == 0) return placed;

        // Kept clear: the way in (floor leading out, stairs), and for a hall with a few doorways the cell inside each;
        // crates and parts are not floor at all.
        var clear = new HashSet<TilePos>();
        var doors = new List<TilePos>();
        foreach (var c in inside)
        {
            bool door = TileInfo.IsStair(world.Get(c));
            for (int d = 0; d < 4 && !door; d++)
            {
                var n = new TilePos(c.X + Dir[d].X, c.Y + Dir[d].Y, c.Z);
                if (!inside.Contains(n) && world.InBounds(n) && Movement.MoveCost(world, c, n) is not null) door = true;
            }
            if (door) { doors.Add(c); clear.Add(c); }
        }
        doors.Sort((a, b) => (a.Z, a.Y, a.X).CompareTo((b.Z, b.Y, b.X)));
        if (doors.Count <= 12)
            foreach (var c in doors)
                for (int d = 0; d < 4; d++) clear.Add(new TilePos(c.X + Dir[d].X, c.Y + Dir[d].Y, c.Z));
        var parts = new HashSet<TilePos>();
        foreach (var p in room.PartList)
            foreach (var c in p.Cells) parts.Add(c);

        int capacity = Math.Max(1, inside.Count * Balance.FolkPerCell);
        float fill = Math.Clamp(folk / (float)capacity, 0, 1);
        var levels = new SortedSet<int>();
        foreach (var c in inside) levels.Add(c.Z);
        foreach (int z in levels)
        {
            var cells = inside.Where(c => c.Z == z).OrderBy(c => (c.Y, c.X)).ToList();
            int share = (int)((long)folk * cells.Count / inside.Count); // its folk: by floor
            Level(cells, z, doors.Where(d => d.Z == z).ToList(), share, fill);
        }
        return placed;

        void Level(List<TilePos> cells, int z, List<TilePos> ways, int levelFolk, float fill)
        {
            var taken = new HashSet<TilePos>();   // cells a piece stands on
            var road = new Dictionary<TilePos, int>(); // road cell -> the batch it was laid in
            var roadOrder = new List<TilePos>();
            var reserved = new HashSet<TilePos>(); // alleys in front of infill doors
            bool Floor(TilePos c) => inside.Contains(c) && !parts.Contains(c) && blocked?.Invoke(c) != true;
            bool Free(TilePos c) => Floor(c) && !taken.Contains(c);
            bool Buildable(TilePos c) => Free(c) && !clear.Contains(c) && !road.ContainsKey(c) && !reserved.Contains(c);
            bool Open(TilePos c) => world.InBounds(c.X, c.Y, c.Z + 1) && world.Get(c.X, c.Y, c.Z + 1) == TileType.Air;
            float H(TilePos c, int salt) => Noise.Hash(c.X, c.Y, c.Z, salt);
            // Taking c keeps the free floor one piece if the free cells beside it are joined round its ring.
            bool Safe(TilePos c)
            {
                int runs = 0;
                bool any = false;
                for (int i = 0; i < 8; i++)
                {
                    var (dx, dy) = Ring[i];
                    bool free = Free(new TilePos(c.X + dx, c.Y + dy, z));
                    var (px, py) = Ring[(i + 7) % 8];
                    bool prev = Free(new TilePos(c.X + px, c.Y + py, z));
                    if (free && !prev) runs++;
                    if (free) any = true;
                }
                if (!any) return true;
                if (runs == 0) return true; // all eight free: one ring
                // Runs count only if they hold a side neighbour (a lone free corner is not reached through c anyway).
                int counted = 0;
                for (int i = 0; i < 8; i++)
                {
                    var (dx, dy) = Ring[i];
                    var (px, py) = Ring[(i + 7) % 8];
                    if (!Free(new TilePos(c.X + dx, c.Y + dy, z)) || Free(new TilePos(c.X + px, c.Y + py, z))) continue;
                    bool side = false;
                    for (int j = i; ; j = (j + 1) % 8)
                    {
                        var (qx, qy) = Ring[j];
                        if (!Free(new TilePos(c.X + qx, c.Y + qy, z))) break;
                        if (j % 2 == 0) side = true;
                        if ((j + 1) % 8 == i) break;
                    }
                    if (side) counted++;
                }
                return counted <= 1;
            }
            bool Take(TilePos c)
            {
                if (!Buildable(c) || !Safe(c)) return false;
                taken.Add(c);
                return true;
            }

            // ---- Roads: the plaza, the streets in, and branches from points about the floor.
            int batch = 0;
            void Lay(TilePos c) { if (road.TryAdd(c, batch)) roadOrder.Add(c); }
            var floor = cells.Where(Floor).ToList();
            if (floor.Count == 0) return;
            double cx = floor.Average(c => c.X), cy = floor.Average(c => c.Y);
            var centre = floor.OrderBy(c => (c.X - cx) * (c.X - cx) + (c.Y - cy) * (c.Y - cy)).ThenBy(c => (c.Y, c.X)).First();
            bool plaza = floor.Count >= 60;
            TilePos? well = null;
            if (plaza)
            {
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        var c = new TilePos(centre.X + dx, centre.Y + dy, z);
                        if (Floor(c) && (dx != 0 || dy != 0)) Lay(c);
                    }
                if (!clear.Contains(centre) && taken.Add(centre)) well = centre;
                else Lay(centre);
            }
            else Lay(centre);
            void Path(TilePos from)
            {
                if (road.ContainsKey(from) || !Free(from)) return;
                var dist = new Dictionary<TilePos, float> { [from] = 0 };
                var back = new Dictionary<TilePos, TilePos>();
                var open = new PriorityQueue<TilePos, (float, int, int)>();
                open.Enqueue(from, (0, from.Y, from.X));
                TilePos? hit = null;
                while (open.TryDequeue(out var c, out var pri))
                {
                    if (pri.Item1 > dist[c]) continue;
                    if (road.ContainsKey(c)) { hit = c; break; }
                    for (int d = 0; d < 4; d++)
                    {
                        var n = new TilePos(c.X + Dir[d].X, c.Y + Dir[d].Y, z);
                        if (!Free(n)) continue;
                        float nd = dist[c] + 1 + 2.5f * H(n, 0x4A20); // a noisy cost: roads wind
                        if (dist.TryGetValue(n, out var old) && old <= nd) continue;
                        dist[n] = nd;
                        back[n] = c;
                        open.Enqueue(n, (nd, n.Y, n.X));
                    }
                }
                if (hit is not { } end) return;
                batch++;
                for (var c = end; c != from;) { c = back[c]; Lay(c); }
            }
            var entries = ways.Count <= 12 ? ways : ways.OrderBy(w => H(w, 0x4A21)).Take(4).OrderBy(w => (w.Y, w.X)).ToList();
            foreach (var w in entries) Path(w);
            int streets = batch;
            // Points about the floor, spread apart, nearest the middle first: each branch joins the roads already there.
            var nodes = new List<TilePos>();
            int most = floor.Count / 22 + 1;
            foreach (var c in floor.OrderBy(c => H(c, 0x4A22)))
            {
                if (nodes.Count >= most) break;
                if (clear.Contains(c)) continue;
                if (Math.Max(Math.Abs(c.X - centre.X), Math.Abs(c.Y - centre.Y)) < 4) continue;
                bool far = true;
                foreach (var n in nodes)
                    if (Math.Max(Math.Abs(c.X - n.X), Math.Abs(c.Y - n.Y)) < 5) { far = false; break; }
                if (far) nodes.Add(c);
            }
            nodes.Sort((a, b) =>
            {
                double da = Math.Sqrt((a.X - centre.X) * (a.X - centre.X) + (a.Y - centre.Y) * (a.Y - centre.Y)) + 3 * H(a, 0x4A23);
                double db = Math.Sqrt((b.X - centre.X) * (b.X - centre.X) + (b.Y - centre.Y) * (b.Y - centre.Y)) + 3 * H(b, 0x4A23);
                return da != db ? da.CompareTo(db) : (a.Y, a.X).CompareTo((b.Y, b.X));
            });
            foreach (var n in nodes) Path(n);

            // ---- Houses (and what stands beside each), in the order they go up: along the roads from the middle out,
            // then the cells behind them on alleys. Each entry belongs to a house; a hall shows a prefix of them.
            var seq = new List<(HamletPiece Piece, int House, int Batch)>();
            int houses = 0;
            void Beside(TilePos[] home, int facing, int house, int b)
            {
                float h = H(home[0], 0x4A30);
                if (h > 0.75f) return;
                foreach (var hc in home)
                    for (int k = 0; k < 4; k++)
                    {
                        int d = (k + (int)(h * 40)) % 4;
                        var q = new TilePos(hc.X + Dir[d].X, hc.Y + Dir[d].Y, z);
                        if (d == facing || !Buildable(q)) continue;
                        float roll = H(q, 0x4A31);
                        var kind = roll < 0.32f ? HamletKind.Barrels : roll < 0.56f ? HamletKind.Crates : roll < 0.7f && folkTier >= 1 ? HamletKind.Cart
                            : roll < 0.84f ? HamletKind.Garden : folkTier >= 3 && roll < 0.9f ? HamletKind.Statue : HamletKind.Tree;
                        if (kind != HamletKind.Garden && !Take(q)) continue;
                        if (kind == HamletKind.Garden) reserved.Add(q); // flat: walked over, never built on
                        seq.Add((new HamletPiece(kind, q, d, 1, (int)(roll * 30) % 3, (H(q, 0x4A32) - 0.5f) * 6.28f,
                            (H(q, 0x4A33) - 0.5f) * 0.24f, (H(q, 0x4A34) - 0.5f) * 0.24f), house, b));
                        return;
                    }
            }
            bool House(TilePos at, int facing, int b, bool alley)
            {
                if (!Buildable(at)) return false;
                bool tryLong = !alley && H(at, 0x4A35) < 0.28f;
                var second = facing < 2 ? new TilePos(at.X, at.Y + 1, z) : new TilePos(at.X + 1, at.Y, z);
                if (!Take(at)) return false;
                bool isLong = tryLong && Take(second);
                var home = isLong ? new[] { at, second } : new[] { at };
                int cap = home.All(Open) ? 4 : 2;
                float jitter = isLong ? 0.2f : 0.6f;
                seq.Add((new HamletPiece(isLong ? HamletKind.LongHouse : HamletKind.House, at, facing, cap, (int)(H(at, 0x4A36) * 30) % 3,
                    (H(at, 0x4A37) - 0.5f) * jitter, isLong ? 0 : (H(at, 0x4A38) - 0.5f) * 0.1f, isLong ? 0 : (H(at, 0x4A39) - 0.5f) * 0.1f), houses, b));
                Beside(home, facing, houses, b);
                houses++;
                return true;
            }
            foreach (var r in roadOrder)
            {
                int turn = (int)(H(r, 0x4A3A) * 4);
                for (int k = 0; k < 4; k++)
                {
                    int d = (k + turn) % 4;
                    House(new TilePos(r.X + Dir[d].X, r.Y + Dir[d].Y, z), d ^ 1, road[r], false); // facing back to the road
                }
            }
            // Infill: cells behind, each on a free cell beside it (kept clear as its alley), nearest the middle first.
            foreach (var c in floor.OrderBy(c => Math.Abs(c.X - centre.X) + Math.Abs(c.Y - centre.Y) + 4 * H(c, 0x4A3B)).ThenBy(c => (c.Y, c.X)))
            {
                if (!Buildable(c)) continue;
                int turn = (int)(H(c, 0x4A3C) * 4);
                for (int k = 0; k < 4; k++)
                {
                    int d = (k + turn) % 4;
                    var s = new TilePos(c.X + Dir[d].X, c.Y + Dir[d].Y, z);
                    if (!Free(s)) continue;
                    bool mine = reserved.Add(s); // another house's alley already, or its own now
                    if (House(c, d, batch + 1, true)) break;
                    if (mine) reserved.Remove(s);
                }
            }

            // ---- How much shows: as many houses as the folk need (taller as the hall fills), what stands beside them,
            // the roads they need, then the open ground and the lamps.
            int need = (levelFolk + FolkPerStory - 1) / FolkPerStory; // cell-stories
            float target = 1 + 2.2f * fill;
            var shown = new List<int>(); // seq indexes of the houses shown
            int have = 0, used = 0;
            for (int i = 0; i < seq.Count && have < need; i++)
            {
                if (seq[i].Piece.Kind is not (HamletKind.House or HamletKind.LongHouse)) continue;
                int size = seq[i].Piece.Kind == HamletKind.LongHouse ? 2 : 1;
                shown.Add(i);
                have += (int)(size * Math.Min(target, seq[i].Piece.Stories));
                used++;
            }
            if (levelFolk > 0 && used == 0 && seq.Count > 0) { int first = seq.FindIndex(e => e.Piece.Kind is HamletKind.House or HamletKind.LongHouse); if (first >= 0) shown.Add(first); used = shown.Count; }
            var height = new int[shown.Count];
            int stories = 0;
            for (int k = 0; k < shown.Count; k++) { height[k] = 1; stories += Size(seq[shown[k]].Piece); }
            for (bool grew = true; stories < need && grew;)
            {
                grew = false;
                for (int k = 0; k < shown.Count && stories < need; k++)
                {
                    if (height[k] >= seq[shown[k]].Piece.Stories) continue;
                    height[k]++;
                    stories += Size(seq[shown[k]].Piece);
                    grew = true;
                }
            }
            int lastBatch = streets;
            var houseShown = new HashSet<int>();
            for (int k = 0; k < shown.Count; k++)
            {
                var (piece, house, b) = seq[shown[k]];
                placed.Add(piece with { Stories = height[k] });
                houseShown.Add(house);
                lastBatch = Math.Max(lastBatch, b);
            }
            foreach (var (piece, house, _) in seq)
                if (piece.Kind is not (HamletKind.House or HamletKind.LongHouse) && houseShown.Contains(house)) placed.Add(piece);
            // The roads up to the last batch a shown house stands on (the infill's alleys show as road too).
            var shownRoad = new HashSet<TilePos>();
            foreach (var r in roadOrder)
                if (road[r] <= lastBatch) shownRoad.Add(r);
            foreach (int i in shown)
                if (seq[i].Piece.Kind is HamletKind.House or HamletKind.LongHouse && DoorStep(seq[i].Piece) is { } step && reserved.Contains(step))
                    shownRoad.Add(step);
            foreach (var r in shownRoad.OrderBy(r => (r.Y, r.X)))
                placed.Add(new HamletPiece(HamletKind.Road, r, 0, 1, (int)(H(r, 0x4A40) * 30) % 3));
            if (well is { } wc) placed.Add(new HamletPiece(folkTier >= 3 ? HamletKind.Statue : HamletKind.Well, wc, 2, 1, 0));
            if (plaza && folkTier >= 2)
                foreach (var (dx, dy, f) in new[] { (0, 1, 2), (0, -1, 3) })
                {
                    var b = new TilePos(centre.X + dx, centre.Y + dy, z);
                    if (shownRoad.Contains(b)) placed.Add(new HamletPiece(HamletKind.Bench, b, f, 1, 0, 0, dx * 0.3f, dy * 0.3f));
                }
            // Shown pieces take their cells for good; what is left of the floor is open ground.
            var occupied = new HashSet<TilePos>();
            foreach (var p in placed)
                foreach (var c in CellsOf(p)) occupied.Add(c);
            taken.Clear();
            foreach (var c in occupied) taken.Add(c);
            foreach (var r in roadOrder)
            {
                if (!shownRoad.Contains(r)) continue;
                // Lamps along the roads, more as the hall fills, at the edge toward a house or the open ground.
                if (H(r, 0x4A41) > 0.05f + 0.12f * fill) continue;
                for (int d = 0; d < 4; d++)
                {
                    var n = new TilePos(r.X + Dir[d].X, r.Y + Dir[d].Y, z);
                    if (shownRoad.Contains(n) || !inside.Contains(n)) continue;
                    placed.Add(new HamletPiece(HamletKind.Lamp, r, d, 1, 0, 0, Dir[d].X * 0.4f, Dir[d].Y * 0.4f));
                    break;
                }
            }
            float green = 0.1f * (1 - fill);
            foreach (var c in floor)
            {
                if (occupied.Contains(c) || shownRoad.Contains(c) || clear.Contains(c)) continue;
                float h = H(c, 0x4A42);
                if (h >= green) continue;
                road.Remove(c);
                reserved.Remove(c);
                bool tree = h < green * 0.6f;
                if (tree && !Take(c)) continue;
                placed.Add(new HamletPiece(tree ? HamletKind.Tree : HamletKind.Garden, c, 2, 1, (int)(H(c, 0x4A43) * 30) % 3,
                    (H(c, 0x4A44) - 0.5f) * 6.28f, (H(c, 0x4A45) - 0.5f) * 0.3f, (H(c, 0x4A46) - 0.5f) * 0.3f));
            }
        }
    }

    private static int Size(HamletPiece p) => p.Kind == HamletKind.LongHouse ? 2 : 1;

    /// <summary>Cells a piece stands on (a long house two; roads, garden plots, lamps and benches none: folk walk over them).</summary>
    public static IEnumerable<TilePos> CellsOf(HamletPiece p)
    {
        switch (p.Kind)
        {
            case HamletKind.Road or HamletKind.Garden or HamletKind.Lamp or HamletKind.Bench:
                yield break;
            case HamletKind.LongHouse:
                yield return p.Cell;
                yield return Second(p);
                break;
            default:
                yield return p.Cell;
                break;
        }
    }

    /// <summary>A house's door: the cell in front of it (null for other pieces).</summary>
    public static TilePos? DoorStep(HamletPiece p) => p.Kind is HamletKind.House or HamletKind.LongHouse
        ? new TilePos(p.Cell.X + Dir[p.Facing].X, p.Cell.Y + Dir[p.Facing].Y, p.Cell.Z)
        : null;
}
