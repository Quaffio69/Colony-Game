using Colony.Core.Industry;
using Colony.Core.Navigation;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>What a piece of a hall's hamlet is: a house of the folk, or one of the small things round it.</summary>
public enum HamletKind : byte { House, Manor, Well, Tree, Barrels, Garden, Lamp, Bench, Statue }

/// <summary>
/// One piece of a hall's hamlet: what it is, its cell (a house's or manor's lowest corner: a house covers 2x2 cells, a
/// manor 3x3), the way its front faces (0 +x, 1 -x, 2 +y, 3 -y: a house's door, toward a street), how many stories a
/// house has (1-4), and a variant (0-2: which colours, which tree).
/// </summary>
public readonly record struct HamletPiece(HamletKind Kind, TilePos Cell, int Facing, int Stories = 1, int Variant = 0);

/// <summary>
/// How a hall looks: a hamlet of the folk's own little houses (the view draws them in its race's style: homunculi's
/// timber-and-stone cottages, pips' stacked pods), with wells, trees, barrels, garden plots, lamps and benches between,
/// finer the higher its tier. Folk are counts, so this is the look of the place (and where the view's figures walk and go
/// in), not state: it follows from the floor, the tier and how many live there.
/// <para>
/// The floor is cut into 4x4 bays anchored to the world grid, so the hamlet stays put as a hall grows. Each bay's first
/// row and column are streets, kept clear, so the free floor always joins up; its 3x3 middle holds a house (2x2, its
/// door on a street, a yard beside it) or, for Burghers and Luminaries now and then, a manor filling it. The more folk,
/// the more bays get a house (in an order fixed by a hash of the bay) and then the taller they grow:
/// <see cref="FolkPerStory"/> folk a story, up to two stories under a ceiling and four where the level above is open.
/// Bays still without a house hold a well, a tree or a garden plot, or stay open ground. The way in (floor leading out,
/// stairs, and the cell inside each) stays clear, as do the market crates. Pieces that don't fit whole are left out. O(cells).
/// </para>
/// </summary>
public static class HallLayout
{
    public const int Bay = 4;
    /// <summary>Folk a story of a house shows (a bay's 48 folk fill a four-story house).</summary>
    public const int FolkPerStory = 12;
    private static readonly (int X, int Y)[] Dir = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>How many folk a layout is drawn for, rounded so it changes a story at a time, not a folk at a time.</summary>
    public static int Stories(int folk) => (folk + FolkPerStory - 1) / FolkPerStory;

    public static List<HamletPiece> Arrange(Room room, VoxelWorld world, int folkTier, int folk, Func<TilePos, bool>? blocked = null)
    {
        var placed = new List<HamletPiece>();
        var inside = room.CellSet;
        if (inside.Count == 0) return placed;

        // Kept clear: the way in (floor leading out, stairs), and for a hall with a few doorways the cell inside each
        // (an open hall, all doorway round its edge, keeps just its edge: the streets lead on from it); crates and parts.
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
        if (doors.Count <= 12)
            foreach (var c in doors)
                for (int d = 0; d < 4; d++) clear.Add(new TilePos(c.X + Dir[d].X, c.Y + Dir[d].Y, c.Z));
        foreach (var p in room.PartList)
            foreach (var c in p.Cells) clear.Add(c);
        bool Free(TilePos c) => inside.Contains(c) && !clear.Contains(c) && blocked?.Invoke(c) != true;
        bool Open(TilePos c) => world.InBounds(c.X, c.Y, c.Z + 1) && world.Get(c.X, c.Y, c.Z + 1) == TileType.Air;

        // The bays this hall touches, the order they are built up in (a hash of each), and where a house fits in each.
        var bays = new SortedSet<(int Z, int Y, int X)>();
        foreach (var c in inside) bays.Add((c.Z, Floor(c.Y), Floor(c.X)));
        var plots = new List<(int Z, int BY, int BX, TilePos At, int Size, int Facing, int Cap, float Order)>();
        var empty = new List<(int Z, int BY, int BX)>();
        foreach (var (z, by, bx) in bays)
        {
            int x0 = bx * Bay, y0 = by * Bay;
            float order = Noise.Hash(bx, by, z, 0x4A13);
            bool Fits(int lx, int ly, int size)
            {
                for (int dy = 0; dy < size; dy++)
                    for (int dx = 0; dx < size; dx++)
                        if (!Free(new TilePos(x0 + lx + dx, y0 + ly + dy, z))) return false;
                return true;
            }
            int Cap(int lx, int ly, int size)
            {
                for (int dy = 0; dy < size; dy++)
                    for (int dx = 0; dx < size; dx++)
                        if (!Open(new TilePos(x0 + lx + dx, y0 + ly + dy, z))) return 2;
                return 4;
            }
            // A manor (3x3) for the well-to-do now and then; else a house at the bay's street corner, or nudged along.
            bool manor = folkTier >= 2 && Noise.Hash(bx, by, z, 0x4A14) < 0.3f && Fits(1, 1, 3);
            if (manor)
            {
                plots.Add((z, by, bx, new TilePos(x0 + 1, y0 + 1, z), 3, Noise.Hash(bx, by, z, 0x4A12) < 0.5f ? 3 : 1, Cap(1, 1, 3), order));
                continue;
            }
            bool done = false;
            foreach (var (lx, ly) in new[] { (1, 1), (2, 1), (1, 2) })
            {
                if (!Fits(lx, ly, 2)) continue;
                // The door faces the street it touches: the bay's first row (-y) or first column (-x).
                int facing = ly == 1 && lx == 1 ? (Noise.Hash(bx, by, z, 0x4A12) < 0.5f ? 3 : 1) : ly == 1 ? 3 : 1;
                plots.Add((z, by, bx, new TilePos(x0 + lx, y0 + ly, z), 2, facing, Cap(lx, ly, 2), order));
                done = true;
                break;
            }
            if (!done) empty.Add((z, by, bx));
        }
        plots.Sort((a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : (a.Z, a.BY, a.BX).CompareTo((b.Z, b.BY, b.BX)));

        // As many houses as the folk need stories (a story each, at least one house while anyone lives here), then each
        // grows a story in turn while folk are left over and it has room above.
        int stories = Stories(folk);
        int houses = Math.Min(plots.Count, Math.Max(folk > 0 ? 1 : 0, stories));
        var height = new int[houses];
        for (int i = 0; i < houses; i++) height[i] = 1;
        int left = stories - houses;
        for (bool grew = true; left > 0 && grew;)
        {
            grew = false;
            for (int i = 0; i < houses && left > 0; i++)
            {
                if (height[i] >= plots[i].Cap) continue;
                height[i]++;
                left--;
                grew = true;
            }
        }

        for (int i = 0; i < plots.Count; i++)
        {
            var p = plots[i];
            int x0 = p.BX * Bay, y0 = p.BY * Bay, z = p.Z;
            TilePos At(int lx, int ly) => new(x0 + lx, y0 + ly, z);
            int variant = (int)(Noise.Hash(p.BX, p.BY, z, 0x4A15) * 3) % 3;
            if (i >= houses)
            {
                Yard(p.BX, p.BY, z, x0, y0); // not built on yet
                continue;
            }
            placed.Add(new HamletPiece(p.Size == 3 ? HamletKind.Manor : HamletKind.House, p.At, p.Facing, height[i], variant));
            if (p.Size == 3) continue;
            // Its yard: the bay's far corner holds something (barrels; a tree for Artisans up; a statue for Luminaries);
            // a garden plot, a lamp by the door and a bench, by tier, stand where nobody need walk round them.
            var corner = At(3, 3);
            float h = Noise.Hash(p.BX, p.BY, z, 0x4A16);
            if (Free(corner))
            {
                var kind = folkTier >= 3 && h < 0.35f ? HamletKind.Statue : folkTier >= 1 && h < 0.6f ? HamletKind.Tree : HamletKind.Barrels;
                placed.Add(new HamletPiece(kind, corner, p.Facing, 1, variant));
            }
            // The side of the house away from its door: a garden plot (flat: folk walk past it).
            var (gx, gy) = p.Facing == 3 ? (p.At.X - x0, 3) : (3, p.At.Y - y0);
            var plot = At(gx, gy);
            if (Free(plot) && plot != corner) placed.Add(new HamletPiece(HamletKind.Garden, plot, p.Facing, 1, variant));
            if (folkTier >= 1)
            {
                var lamp = p.Facing == 3 ? At(p.At.X - x0 + 1, 0) : At(0, p.At.Y - y0 + 1); // on the street by the door
                if (inside.Contains(lamp)) placed.Add(new HamletPiece(HamletKind.Lamp, lamp, p.Facing, 1, variant));
            }
            if (folkTier >= 2 && h > 0.5f)
            {
                var bench = p.Facing == 3 ? At(3, 1) : At(1, 3);
                if (Free(bench) && bench != plot) placed.Add(new HamletPiece(HamletKind.Bench, bench, p.Facing == 3 ? 1 : 3, 1, variant));
            }
        }
        foreach (var (z, by, bx) in empty) Yard(bx, by, z, bx * Bay, by * Bay);
        return placed;

        // A bay without a house: a well (now and then), a tree, a garden plot, or open ground.
        void Yard(int bx, int by, int z, int x0, int y0)
        {
            var mid = new TilePos(x0 + 2, y0 + 2, z);
            if (!Free(mid)) return;
            float h = Noise.Hash(bx, by, z, 0x4A17);
            int variant = (int)(Noise.Hash(bx, by, z, 0x4A15) * 3) % 3;
            var kind = h < 0.2f ? HamletKind.Well : h < 0.55f ? HamletKind.Tree : h < 0.8f ? HamletKind.Garden : (HamletKind?)null;
            if (kind is { } k) placed.Add(new HamletPiece(k, mid, 2, 1, variant));
        }
    }

    private static int Floor(int v) => (int)Math.Floor(v / (double)Bay);

    /// <summary>Cells a piece stands on (a house 2x2, a manor 3x3; a garden plot, a lamp and a bench none: folk walk past them, so the streets and yards stay joined).</summary>
    public static IEnumerable<TilePos> CellsOf(HamletPiece p)
    {
        int size = p.Kind switch { HamletKind.House => 2, HamletKind.Manor => 3, HamletKind.Garden or HamletKind.Lamp or HamletKind.Bench => 0, _ => 1 };
        for (int dy = 0; dy < size; dy++)
            for (int dx = 0; dx < size; dx++)
                yield return new TilePos(p.Cell.X + dx, p.Cell.Y + dy, p.Cell.Z);
    }

    /// <summary>A house's or manor's door: the cell on the street in front of it (null for other pieces).</summary>
    public static TilePos? DoorStep(HamletPiece p)
    {
        int size = p.Kind switch { HamletKind.House => 2, HamletKind.Manor => 3, _ => 0 };
        if (size == 0) return null;
        int mid = size == 3 ? 1 : 0;
        return p.Facing switch
        {
            0 => new TilePos(p.Cell.X + size, p.Cell.Y + mid, p.Cell.Z),
            1 => new TilePos(p.Cell.X - 1, p.Cell.Y + mid, p.Cell.Z),
            2 => new TilePos(p.Cell.X + mid, p.Cell.Y + size, p.Cell.Z),
            _ => new TilePos(p.Cell.X + mid, p.Cell.Y - 1, p.Cell.Z),
        };
    }
}
