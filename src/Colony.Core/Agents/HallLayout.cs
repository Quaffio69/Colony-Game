using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Navigation;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>
/// How a hall is furnished: bays of bunks, long tables with benches and hearths, in the style of its tier (straw pallets
/// and stools for Commoners; framed beds, chairs, crockery and lamps for Artisans and Burghers, with rugs and chests for
/// the Burghers; canopy beds, glimmer lamps and sculpture for Luminaries). Folk are counts, so this is the look of the
/// place (and where the view's figures sleep and sit), not state: it follows from the floor and the tier alone.
/// <para>
/// The floor is cut into 4x4 bays anchored to the world grid, so a hall's furniture stays put as it grows. Each bay's
/// first row and column are aisles, kept clear, so the free floor always joins up; its 3x3 middle is a dormitory (three
/// beds side by side, chests at their feet), a commons (a long table of three with benches either side) or a hearth
/// (a brazier with seats round it), chosen by a hash of the bay. The way in (floor leading out, stairs, and the cell
/// inside each) stays clear, as do the market crates. Pieces that don't fit whole are left out. O(cells).
/// </para>
/// </summary>
public static class HallLayout
{
    public const int Bay = 4;
    private static readonly (int X, int Y)[] Dir = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>The fixture tier (1 humble .. 3 fine) a folk tier's hall is furnished at.</summary>
    public static int FixtureTier(int folkTier) => folkTier switch { <= 0 => 1, 1 or 2 => 2, _ => 3 };

    public static List<Placement> Arrange(Room room, VoxelWorld world, int folkTier, Func<TilePos, bool>? blocked = null)
    {
        var placed = new List<Placement>();
        var inside = room.CellSet;
        if (inside.Count == 0) return placed;
        int ft = FixtureTier(folkTier);
        ItemType Item(string slot, int tier, string? place = null)
        {
            var all = Catalog.Fixtures[slot];
            ItemType best = all[0];
            foreach (var t in all)
                if (t.Def.FixtureTier <= tier && (place is null || t.Def.Place == place)) best = t;
            return best;
        }
        var bed = Item("bed", ft);
        var furniture = Item("furniture", ft);
        var ware = Item("tableware", ft);
        var light = Item("lighting", ft);
        var glow = Item("lighting", 3, "floor");
        var rug = Item("decor", 1, "floor");
        var statue = Item("decor", 3, "corner");

        // Kept clear: the way in (floor leading out, stairs), and for a hall with a few doorways the cell inside each
        // (an open hall, all doorway round its edge, keeps just its edge: the aisles lead on from it); crates and parts.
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

        // The bays this hall touches, in order.
        var bays = new SortedSet<(int Z, int Y, int X)>();
        foreach (var c in inside) bays.Add((c.Z, Floor(c.Y), Floor(c.X)));
        foreach (var (z, by, bx) in bays)
        {
            int x0 = bx * Bay, y0 = by * Bay;
            TilePos At(int lx, int ly) => new(x0 + lx, y0 + ly, z);
            float h = Noise.Hash(bx, by, z, 0x4A11);
            bool across = Noise.Hash(bx, by, z, 0x4A12) < 0.5f; // rows run along x, or along y
            // Local (a, b) -> cell, with a along the row and b across it.
            TilePos L(int a, int b) => across ? At(a, b) : At(b, a);
            int Facing(int alongB) => across ? (alongB > 0 ? 2 : 3) : (alongB > 0 ? 0 : 1);
            string kind = h < 0.6f ? "dorm" : h < 0.9f || folkTier == 0 && h < 0.95f ? "commons" : "hearth";
            switch (kind)
            {
                case "dorm":
                    for (int a = 1; a <= 3; a++)
                    {
                        TilePos head = L(a, 1), foot = L(a, 2);
                        if (!Free(head) || !Free(foot)) continue;
                        placed.Add(new Placement(FixtureRole.Bed, bed, ft, head, Facing(1), 0, 0, 0));
                        var end = L(a, 3);
                        if (folkTier >= 2 && a != 2 && Free(end))
                            placed.Add(new Placement(FixtureRole.Chest, furniture, ft, end, Facing(1), 0, 0, 0));
                    }
                    break;
                case "commons":
                    int tables = 0;
                    for (int a = 1; a <= 3; a++)
                    {
                        var t = L(a, 2);
                        if (!Free(t)) continue;
                        tables++;
                        placed.Add(new Placement(FixtureRole.Table, furniture, ft, t, Facing(1), 0, 0, 0));
                        if (Free(L(a, 1))) placed.Add(new Placement(FixtureRole.Chair, furniture, ft, L(a, 1), Facing(1), 0, 0, 0));
                        if (Free(L(a, 3))) placed.Add(new Placement(FixtureRole.Chair, furniture, ft, L(a, 3), Facing(-1), 0, 0, 0));
                        if (folkTier >= 1)
                        {
                            var (ox, oy) = across ? (0f, 0.18f) : (0.18f, 0f);
                            placed.Add(new Placement(FixtureRole.Tableware, ware, ft, t, 0, ox, oy, 0.47f));
                            placed.Add(new Placement(FixtureRole.Tableware, ware, ft, t, 0, -ox, -oy, 0.47f));
                        }
                        if (folkTier >= 1 && a == 2) placed.Add(new Placement(FixtureRole.TableLamp, light, ft, t, 0, 0.08f, -0.08f, 0.47f));
                        if (folkTier >= 2 && a == 2) placed.Add(new Placement(FixtureRole.Rug, rug, 1, t, Facing(1), 0, 0, 0));
                    }
                    break;
                default: // a hearth: a brazier (a glimmer lamp for the finest) with seats round it
                    var mid = L(2, 2);
                    if (!Free(mid)) break;
                    placed.Add(new Placement(FixtureRole.FloorLamp, folkTier >= 3 ? glow : light, ft, mid, 0, 0, 0, 0));
                    for (int d = 0; d < 4; d++)
                    {
                        var s = new TilePos(mid.X + Dir[d].X, mid.Y + Dir[d].Y, z);
                        if (Free(s)) placed.Add(new Placement(FixtureRole.Chair, furniture, ft, s, d ^ 1, 0, 0, 0));
                    }
                    if (folkTier >= 3)
                        foreach (var corner in new[] { L(1, 1), L(3, 3) })
                            if (Free(corner)) placed.Add(new Placement(FixtureRole.Statue, statue, 3, corner, Facing(1), 0, 0, 0));
                    break;
            }
        }
        return placed;
    }

    private static int Floor(int v) => (int)Math.Floor(v / (double)Bay);

    /// <summary>Cells a placement stands on (a bed covers its head and foot; small pieces on tables none of their own).</summary>
    public static IEnumerable<TilePos> CellsOf(Placement p)
    {
        switch (p.Role)
        {
            case FixtureRole.Bed:
                yield return p.Cell;
                yield return new TilePos(p.Cell.X + Dir[p.Facing].X, p.Cell.Y + Dir[p.Facing].Y, p.Cell.Z);
                break;
            case FixtureRole.Tableware or FixtureRole.TableLamp or FixtureRole.Rug or FixtureRole.WallLamp or FixtureRole.WallHanging:
                break;
            default:
                yield return p.Cell;
                break;
        }
    }
}
