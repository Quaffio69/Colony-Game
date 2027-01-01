using Colony.Core.Industry;
using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>
/// How a market looks and where its stalls stand (docs/design/people.md, Markets): rows of small shop stalls with aisles
/// between, as a hall lays out houses and roads. The floor is cut into bands three cells deep across its longer side: two
/// rows of stalls back to back, then an aisle. The way in (floor leading out, stairs, and the cell inside each) stays clear.
/// <see cref="StallSpots"/> gives the stall cells from the middle out, where the market's own crates are set
/// (<see cref="Rooms.KeepMarketCrates"/>), so a small market is a few stalls at its heart and a big one fills in rows;
/// <see cref="Arrange"/> gives the look: a stall round each crate facing its aisle, the aisles as paved ways, lamps along
/// them, the stall spots not yet taken paved too with barrels and baskets now and then. Derived, not saved.
/// </summary>
public static class MarketLayout
{
    private static readonly (int X, int Y)[] Dir = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>The bands run along x (stall rows facing ±y) when the market is at least as wide as it is deep.</summary>
    private static bool AlongX(Room room) => room.Cells.Max(c => c.X) - room.Cells.Min(c => c.X) >= room.Cells.Max(c => c.Y) - room.Cells.Min(c => c.Y);

    /// <summary>A cell's place in its band: 0 and 1 are stalls (0 faces back toward the aisle before it, 1 ahead), 2 the aisle.</summary>
    private static int Lane(Room room, TilePos c, bool alongX)
    {
        int across = alongX ? c.Y - room.Cells.Min(p => p.Y) : c.X - room.Cells.Min(p => p.X);
        return (across + 2) % 3; // an aisle along the near edge, then two rows of stalls, then an aisle...
    }

    /// <summary>The way in, kept clear: floor leading out of the room, stairs, and the cell inside each.</summary>
    private static HashSet<TilePos> Clear(Room room, VoxelWorld world)
    {
        var inside = room.CellSet;
        var clear = new HashSet<TilePos>();
        foreach (var c in inside)
        {
            bool door = TileInfo.IsStair(world.Get(c));
            for (int d = 0; d < 4 && !door; d++)
            {
                var n = new TilePos(c.X + Dir[d].X, c.Y + Dir[d].Y, c.Z);
                if (!inside.Contains(n) && world.InBounds(n) && Movement.MoveCost(world, c, n) is not null) door = true;
            }
            if (!door) continue;
            clear.Add(c);
        }
        if (clear.Count <= 12) // a few doorways: the cell inside each too (an open market's whole rim is a way in)
            foreach (var c in clear.ToList())
                for (int d = 0; d < 4; d++)
                {
                    var n = new TilePos(c.X + Dir[d].X, c.Y + Dir[d].Y, c.Z);
                    if (inside.Contains(n)) clear.Add(n);
                }
        else clear.Clear();
        return clear;
    }

    /// <summary>The stall cells with the way each faces (toward its aisle: 0 +x, 1 -x, 2 +y, 3 -y), from the middle of the
    /// market out (ties by position). A market too thin for a band (under three cells deep) has one row, facing its long side.</summary>
    public static List<(TilePos Cell, int Facing)> StallSpots(Room room, VoxelWorld world)
    {
        var spots = new List<(TilePos Cell, int Facing)>();
        if (room.Cells.Count == 0) return spots;
        bool alongX = AlongX(room);
        int minX = room.Cells.Min(c => c.X), maxX = room.Cells.Max(c => c.X), minY = room.Cells.Min(c => c.Y), maxY = room.Cells.Max(c => c.Y);
        int deep = alongX ? maxY - minY + 1 : maxX - minX + 1;
        var clear = Clear(room, world);
        float cx = (minX + maxX) / 2f, cy = (minY + maxY) / 2f;
        foreach (var c in room.CellSet)
        {
            if (clear.Contains(c) || TileInfo.IsStair(world.Get(c))) continue;
            int facing;
            if (deep < 3)
            {
                int across = alongX ? c.Y - minY : c.X - minX;
                if (across != 0) continue; // one row, its backs to the near edge, facing the rest
                facing = alongX ? 2 : 0;
            }
            else
            {
                int lane = Lane(room, c, alongX);
                if (lane == 2) continue;
                facing = alongX ? (lane == 0 ? 3 : 2) : (lane == 0 ? 1 : 0);
            }
            spots.Add((c, facing));
        }
        spots.Sort((a, b) =>
        {
            float da = MathF.Abs(a.Cell.X - cx) + MathF.Abs(a.Cell.Y - cy), db = MathF.Abs(b.Cell.X - cx) + MathF.Abs(b.Cell.Y - cy);
            return da != db ? da.CompareTo(db) : (a.Cell.Z, a.Cell.Y, a.Cell.X).CompareTo((b.Cell.Z, b.Cell.Y, b.Cell.X));
        });
        return spots;
    }

    /// <summary>A stall's aisle-facing from its cell (the spot's, or for a crate set by hand off the rows, toward open floor).</summary>
    public static int FacingAt(Room room, TilePos cell, IReadOnlyList<(TilePos Cell, int Facing)> spots)
    {
        foreach (var s in spots) if (s.Cell == cell) return s.Facing;
        for (int d = 0; d < 4; d++)
            if (room.CellSet.Contains(new TilePos(cell.X + Dir[d].X, cell.Y + Dir[d].Y, cell.Z))) return d;
        return 2;
    }

    /// <summary>
    /// The market's look: a <see cref="HamletKind.Stall"/> round each of its crates (<paramref name="crates"/>: their cells),
    /// facing its aisle; each aisle cell free of parts a <see cref="HamletKind.Road"/> (paved), a lamp every few along them;
    /// stall spots not yet taken hold barrels or baskets now and then. <paramref name="blocked"/>: cells parts stand in.
    /// </summary>
    public static List<HamletPiece> Arrange(Room room, VoxelWorld world, IReadOnlyCollection<TilePos> crates, Func<TilePos, bool>? blocked = null)
    {
        var placed = new List<HamletPiece>();
        if (room.Cells.Count == 0) return placed;
        var spots = StallSpots(room, world);
        var stallCells = new HashSet<TilePos>();
        foreach (var s in spots) stallCells.Add(s.Cell);
        var crateSet = new HashSet<TilePos>(crates);
        foreach (var c in crates.OrderBy(c => (c.Z, c.Y, c.X)))
            placed.Add(new HamletPiece(HamletKind.Stall, c, FacingAt(room, c, spots), Variant: (c.X * 7 + c.Y * 13 + c.Z) % 3));
        int k = 0;
        foreach (var c in room.Cells.OrderBy(c => (c.Z, c.Y, c.X)))
        {
            if (crateSet.Contains(c) || blocked?.Invoke(c) == true || TileInfo.IsStair(world.Get(c))) continue;
            int v = (int)(Procedural.Noise.Hash(c.X, c.Y, c.Z, 7211) * 3) % 3;
            if (!stallCells.Contains(c))
            {
                placed.Add(new HamletPiece(HamletKind.Road, c, 0, Variant: v));
                if (++k % 5 == 0) placed.Add(new HamletPiece(HamletKind.Lamp, c, 0, X: 0.38f, Y: 0.38f));
            }
            else
            {
                placed.Add(new HamletPiece(HamletKind.Road, c, 0, Variant: v)); // paved too, the market one floor
                if (Procedural.Noise.Hash(c.X, c.Y, c.Z, 7212) < 0.18f)
                    placed.Add(new HamletPiece(v == 0 ? HamletKind.Barrels : HamletKind.Crates, c, 0, Variant: v));
            }
        }
        return placed;
    }
}
