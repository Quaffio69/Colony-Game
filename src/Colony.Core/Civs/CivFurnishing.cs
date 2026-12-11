using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Civs;

/// <summary>
/// What a civilization's building is furnished with, for the view: as a hall's hamlet is (<see cref="HallLayout"/>),
/// it is a picture drawn from the room, not sim state, so it costs nothing to play or save and grows with the building
/// (every storey of it, laid out afresh as it widens). Each kind of building is fitted as it is used:
/// <list type="bullet">
/// <item>a temple: rows of pews down its length either side of a carpeted aisle, facing a statue at the far end from its door;</item>
/// <item>a mead hall: long tables with benches down both sides;</item>
/// <item>a library: shelves round every wall, reading tables between;</item>
/// <item>a guildhall: counting tables, chests along the walls;</item>
/// <item>a war hall: banners and chests along the walls, statues in its corners, a war table;</item>
/// <item>a monument: a ring of statues round a carpeted middle;</item>
/// <item>a garden: statues and lamps;</item>
/// <item>a workshop: chests and shelves along its walls; an upper storey: tables and shelves.</item>
/// </list>
/// Walls carry lamps and hangings. The way in (doors, stairs, steps, a cell round each station) is kept clear. The
/// pieces are home fixtures (<see cref="Placement"/>), so the view draws them with the homes' models.
/// </summary>
public static class CivFurnishing
{
    private static readonly (int X, int Y)[] Dir = [(1, 0), (-1, 0), (0, 1), (0, -1)];
    private const int MaxPieces = 900;
    private const int Reach = 13; // levels over and under a room searched for its other storeys

    private static TilePos Step(TilePos c, int d) => new(c.X + Dir[d].X, c.Y + Dir[d].Y, c.Z);

    /// <summary>The tier a building's fittings are: its rank (monuments), else 2.</summary>
    public static int TierOf(Room room) => room.Type.IsCulture ? room.MonumentRank >= 4 ? 3 : room.MonumentRank >= 2 ? 2 : 1 : 2;

    /// <param name="occupied">Cells a station, crate or anything else already stands on.</param>
    /// <param name="elsewhere">Cells another room holds.</param>
    public static List<Placement> Arrange(Room room, VoxelWorld world, Func<TilePos, bool> occupied, Func<TilePos, bool> elsewhere)
    {
        var placed = new List<Placement>();
        if (room.Cells.Count == 0 || room.Type.Id is "hall" or "home" or "market") return placed;
        string kind = room.Type.Culture?.Id ?? "workshop";
        int tier = TierOf(room);
        var furniture = Catalog.Item(tier >= 3 ? "fine_furniture" : tier == 2 ? "furniture" : "rough_furniture");
        var lamp = Catalog.Item("bronze_lantern");
        var standing = Catalog.Item("glimmer_lamp");
        var rug = Catalog.Item("woven_rug");
        var hanging = Catalog.Item(tier >= 3 ? "paintings" : "tapestry");
        var statue = Catalog.Item("sculptures");
        // Its storeys over and under it (decks raised on it, halls dug below) are no part of the room: every open floor
        // in its footprint that no room holds, a few storeys up or down, is furnished as an upper storey.
        var inside = new HashSet<TilePos>(room.CellSet);
        var added = new HashSet<TilePos>();
        int lo = int.MaxValue, hi = int.MinValue;
        var columns = new HashSet<(int, int)>();
        foreach (var c in room.CellSet) { lo = Math.Min(lo, c.Z); hi = Math.Max(hi, c.Z); columns.Add((c.X, c.Y)); }
        foreach (var c in room.CellSet.OrderBy(c => (c.Z, c.Y, c.X)))
        {
            if (!columns.Remove((c.X, c.Y))) continue;
            for (int z = Math.Max(0, lo - Reach); z <= Math.Min(world.Height - 1, hi + Reach); z++)
            {
                var p = new TilePos(c.X, c.Y, z);
                if (inside.Contains(p) || elsewhere(p) || world.Get(p) is not (TileType.Air or TileType.Deck) || !Navigation.Movement.IsStandable(world, p)) continue;
                inside.Add(p);
                added.Add(p);
            }
        }
        // Level by level, its own floor apart from the storeys built on or dug under it (on sloping ground they share levels).
        foreach (var level in inside.GroupBy(c => (c.Z, Upper: added.Contains(c))).OrderBy(g => g.Key))
        {
            var cells = level.OrderBy(c => (c.Y, c.X)).ToList();
            var here = new HashSet<TilePos>(cells);
            int seed = room.Id * 7919 + level.Key.Z * 131 + (level.Key.Upper ? 17 : 0);
            float Jitter(TilePos c, int k) => Noise.Hash(c.X * 4 + k, c.Y, c.Z, seed);

            // Each cell's walls (a wall, window or rock on that side) and ways out (a door, an open side, a step).
            var walls = new Dictionary<TilePos, int>();
            var keep = new HashSet<TilePos>(); // kept clear: the ways in and round the stations and stairs
            foreach (var c in cells)
            {
                int mask = 0;
                // A station or stair: it and the cells beside it (where its worker stands, the way on and off).
                bool busy = occupied(c) || TileInfo.IsStair(world.Get(c)) || world.InBounds(c.Offset(0, 0, -1)) && TileInfo.IsStair(world.Get(c.Offset(0, 0, -1)));
                for (int d = 0; d < 4; d++)
                {
                    var n = Step(c, d);
                    if (here.Contains(n) || inside.Contains(n.Offset(0, 0, 1)) || inside.Contains(n.Offset(0, 0, -1))) continue; // more of it, or a step to it
                    byte edge = world.InBounds(n) ? world.EdgeBetween(c, n) : (byte)0;
                    if (edge != 0 && EdgeInfo.Kind(edge) == EdgeKind.Wall) mask |= 1 << d;
                    else if (edge != 0 && EdgeInfo.Kind(edge) == EdgeKind.Window) mask |= 1 << (d + 4); // a window: lamps may not hang there
                    else if (edge == 0 && (!world.InBounds(n) || world.IsSolid(n.X, n.Y, n.Z))) mask |= 1 << d;
                    else { keep.Add(c); keep.Add(Step(c, d ^ 1)); } // a door, an opening or a step: it and the cell in from it
                }
                walls[c] = mask;
                if (!busy) continue;
                keep.Add(c);
                for (int d = 0; d < 4; d++) keep.Add(Step(c, d));
            }
            bool Free(TilePos c) => here.Contains(c) && !keep.Contains(c);
            int Walls(TilePos c) => walls[c] & 15;
            var used = new HashSet<TilePos>();
            void Put(FixtureRole role, ItemType item, TilePos c, int facing, float h = 0, bool floor = true)
            {
                if (placed.Count >= MaxPieces) return;
                placed.Add(new Placement(role, item, tier, c, facing, 0, 0, h));
                if (floor) used.Add(c);
            }
            bool Open(TilePos c) => Free(c) && !used.Contains(c);

            // The level's frame: its long axis, the side its way in is on (the far end: an altar's, a high table's).
            int x0 = cells.Min(c => c.X), x1 = cells.Max(c => c.X), y0 = cells.Min(c => c.Y), y1 = cells.Max(c => c.Y);
            bool alongX = x1 - x0 >= y1 - y0;
            int Along(TilePos c) => alongX ? c.X : c.Y;
            int Across(TilePos c) => alongX ? c.Y : c.X;
            int a0 = alongX ? x0 : y0, a1 = alongX ? x1 : y1, b0 = alongX ? y0 : x0, b1 = alongX ? y1 : x1;
            float mid = (b0 + b1) / 2f;
            float doors = 0;
            int doorCount = 0;
            foreach (var c in cells)
                if (keep.Contains(c) && !occupied(c)) { doors += Along(c); doorCount++; }
            bool farIsHigh = doorCount == 0 || doors / doorCount <= (a0 + a1) / 2f; // the way in at the low end: the far end is high
            int toFar = alongX ? (farIsHigh ? 0 : 1) : (farIsHigh ? 2 : 3);
            bool upper = level.Key.Upper; // a storey over or under it
            string k = upper ? "upper" : kind;

            // Floor pieces first, by kind.
            switch (k)
            {
                case "temple":
                {
                    // The statue at the far end, on the aisle; pews in rows either side of it, facing it; a carpet down it.
                    var altar = cells.Where(c => Open(c) && Math.Abs(Across(c) - mid) <= 0.5f)
                        .OrderByDescending(c => farIsHigh ? Along(c) : -Along(c)).FirstOrDefault();
                    if (here.Contains(altar)) Put(FixtureRole.Statue, statue, altar, toFar ^ 1);
                    int far = here.Contains(altar) ? Along(altar) : farIsHigh ? a1 : a0;
                    foreach (var c in cells)
                    {
                        if (!Open(c) || Math.Abs(Along(c) - far) < 2) continue;
                        if (Math.Abs(Across(c) - mid) <= 0.5f) Put(FixtureRole.Rug, rug, c, alongX ? 0 : 2, floor: false);
                        else if ((Along(c) - far) % 2 == 0) Put(FixtureRole.Chair, furniture, c, toFar);
                    }
                    break;
                }
                case "meadhall":
                    LongTables(3);
                    break;
                case "library":
                    AlongWalls(FixtureRole.Shelf, 1);
                    Tables(3);
                    break;
                case "guildhall":
                    AlongWalls(FixtureRole.Chest, 2);
                    Tables(3);
                    break;
                case "warhall":
                    Corners(statue);
                    AlongWalls(FixtureRole.Chest, 3);
                    Tables(4);
                    break;
                case "monument":
                {
                    // A ring of statues facing in, round a carpeted middle.
                    float cx = (x0 + x1) / 2f, cy = (y0 + y1) / 2f, r = Math.Max(1.5f, Math.Min(x1 - x0, y1 - y0) / 2f);
                    foreach (var c in cells)
                    {
                        if (!Open(c)) continue;
                        float dist = MathF.Sqrt((c.X - cx) * (c.X - cx) + (c.Y - cy) * (c.Y - cy));
                        if (dist <= r * 0.3f + 0.5f) Put(FixtureRole.Rug, rug, c, 0, floor: false);
                        else if (dist >= r * 0.45f && !Statues(c)) Put(FixtureRole.Statue, statue, c, Toward(c, cx, cy));
                    }
                    break;
                }
                case "garden":
                    Corners(statue);
                    if (tier >= 3) Corners(standing, FixtureRole.FloorLamp);
                    break;
                case "workshop":
                    AlongWalls(FixtureRole.Chest, 3);
                    AlongWalls(FixtureRole.Shelf, 3, 1);
                    break;
                default: // an upper storey: tables and shelves
                    AlongWalls(FixtureRole.Shelf, 2);
                    Tables(3);
                    break;
            }

            // Still bare (a small or crowded storey): more of the same, smaller.
            int pieces = cells.Count(used.Contains);
            if (pieces * 7 < cells.Count)
            {
                if (k is "temple" or "monument" or "garden") AlongWalls(FixtureRole.Chair, 3); // benches along the walls
                else { Tables(2); AlongWalls(FixtureRole.Shelf, 2); }
            }

            // Then the walls: lamps spread round (every fourth face), hangings between them.
            int face = 0;
            bool hangs = k is "temple" or "meadhall" or "warhall" or "guildhall" or "monument" or "upper";
            foreach (var c in cells)
                for (int d = 0; d < 4; d++)
                {
                    if ((walls[c] & (1 << d)) == 0 || keep.Contains(c)) continue;
                    int n = face++;
                    if (n % 4 == 1) Put(FixtureRole.WallLamp, lamp, c, d ^ 1, 0.78f, floor: false);
                    else if (hangs && n % 4 == 3 && !used.Contains(c)) Put(FixtureRole.WallHanging, hanging, c, d ^ 1, 0.55f, floor: false);
                }

            // Long tables down the hall's length, a bench each side (every `every` rows across).
            void LongTables(int every)
            {
                foreach (var c in cells)
                {
                    int row = Across(c) - b0;
                    if (row % every != 1 || !Open(c) || Walls(c) != 0) continue;
                    var sideA = alongX ? c.Offset(0, -1, 0) : c.Offset(-1, 0, 0);
                    var sideB = alongX ? c.Offset(0, 1, 0) : c.Offset(1, 0, 0);
                    if (!Open(sideA) && !Open(sideB)) continue;
                    Put(FixtureRole.Table, furniture, c, alongX ? 0 : 2);
                    int toA = alongX ? 3 : 1;
                    if (Open(sideA)) Put(FixtureRole.Chair, furniture, sideA, toA ^ 1);
                    if (Open(sideB)) Put(FixtureRole.Chair, furniture, sideB, toA);
                }
            }

            // Tables standing apart (every `every` cells each way), chairs round them.
            void Tables(int every)
            {
                foreach (var c in cells)
                {
                    if ((c.X - x0) % every != 1 || (c.Y - y0) % every != 1 || !Open(c) || Walls(c) != 0) continue;
                    Put(FixtureRole.Table, furniture, c, 0);
                    for (int d = 0; d < 4; d++)
                        if (Open(Step(c, d)) && Jitter(c, d) < 0.75f) Put(FixtureRole.Chair, furniture, Step(c, d), d ^ 1);
                }
            }

            // One piece on every `every`th free cell along the walls, its back to the wall.
            void AlongWalls(FixtureRole role, int every, int offset = 0)
            {
                int n = 0;
                foreach (var c in cells)
                {
                    if (!Open(c) || Walls(c) == 0) continue;
                    if (n++ % every != offset) continue;
                    int d = 0;
                    while ((walls[c] & (1 << d)) == 0) d++;
                    Put(role, furniture, c, d ^ 1);
                }
            }

            // A statue with no other within a step of it (8 round).
            bool Statues(TilePos c)
            {
                foreach (var p in placed)
                    if (p.Role == FixtureRole.Statue && p.Cell.Z == c.Z && Math.Abs(p.Cell.X - c.X) <= 1 && Math.Abs(p.Cell.Y - c.Y) <= 1) return true;
                return false;
            }

            // In each corner (walls on two sides that meet).
            void Corners(ItemType item, FixtureRole role = FixtureRole.Statue)
            {
                foreach (var c in cells)
                {
                    int w = Walls(c);
                    if (!Open(c) || !((w & 3) != 0 && (w & 12) != 0)) continue;
                    Put(role, item, c, (w & 1) != 0 ? 1 : 0);
                }
            }
        }
        return placed;
    }

    /// <summary>The way from a cell toward a point.</summary>
    private static int Toward(TilePos c, float x, float y) =>
        Math.Abs(x - c.X) >= Math.Abs(y - c.Y) ? (x > c.X ? 0 : 1) : (y > c.Y ? 2 : 3);
}
