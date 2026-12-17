using Colony.Core.Industry;
using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Civs;

/// <summary>A column of a building as it is built up: its floor, its top level (where its roof lies) and what its plan
/// makes it (a tower, a court, a lower aisle).</summary>
public readonly record struct CivColumn(int X, int Y, int Floor, int Top, PlanCell Cell);

/// <summary>
/// How a site's buildings stand: its cultural sites laid out by their kind's plan (<see cref="BuildingPlan"/>) and built
/// up in storeys, each column as high as its plan says (towers and spires over the body, lower aisles and porches, open
/// courts), in mixed materials (the ground floor in the site's wall, the storeys over it in its upper material, towers in
/// its accent under their own roofs); its workshops in the people's materials, some L-shaped, some of two storeys; its
/// halls, for a delving people, dug a level into the rock beneath (an undercroft).
/// </summary>
public partial class CivRules
{
    /// <summary>The most a plan lifts a column over its body (what <see cref="ClearStoreys"/> looks through, with
    /// <see cref="MaxStoreys"/>).</summary>
    public const int MaxLift = 4;

    /// <summary>The most storeys any people raises.</summary>
    public const int MaxStoreys = 6;

    // ---- Plans ------------------------------------------------------------------------------------------------------

    protected static bool IsHeart(CivSite site, Room room) => site.RoomIds.Count > 0 && site.RoomIds[0] == room.Id;

    /// <summary>The middle of the plot a column lies in (past the heart's reserve), and how far a building may reach from it.</summary>
    protected static (int X, int Y, int Limit) PlotMiddle(CivSite site, int x, int y)
    {
        for (int i = 1; i < site.Plots.Count; i++)
        {
            var p = site.Plots[i];
            if (x >= p.X0 && x <= p.X1 && y >= p.Y0 && y <= p.Y1)
                return ((p.X0 + p.X1) / 2, (p.Y0 + p.Y1) / 2, Math.Min((p.X1 - p.X0) / 2, (p.Y1 - p.Y0) / 2));
        }
        return (x, y, 4);
    }

    /// <summary>
    /// The plan of a cultural site of a kind at a size round a centre: its heart faces the site's first street, any other
    /// faces the heart; a tall people (three storeys) lifts its towers higher; a roll per site and kind picks between its
    /// form's ways.
    /// </summary>
    protected virtual BuildingPlan PlanFor(Civilization civ, CivSite site, CultureKind kind, int size, TilePos center, bool heart, int limit)
    {
        var to = heart ? DoorToward(site) : site.Center;
        int facing = BuildingPlan.FacingToward(to.X - center.X, to.Y - center.Y);
        float tall = civ.People.Storeys >= 3 ? 1f : 0.3f;
        float variant = Roll(site.Id * 7 + 3, kind.Index, 0, 0x9a1);
        return BuildingPlan.For(kind.Id, size, facing, limit, tall, variant, civ.Style);
    }

    /// <summary>Where a monument stands: its centre and how far it may reach (the heart: the site's centre and reserve; any
    /// other: its plot).</summary>
    protected static (TilePos Center, int Limit) Footing(CivSite site, Room room)
    {
        if (IsHeart(site, room)) return (site.Center, Balance.CivCoreRadius - 1);
        var m = MinCell(room);
        var (x, y, limit) = PlotMiddle(site, m.X, m.Y);
        return (new TilePos(x, y, m.Z), limit);
    }

    private static TilePos MinCell(Room room)
    {
        TilePos best = default;
        bool any = false;
        foreach (var c in room.Cells)
            if (!any || (c.Z, c.Y, c.X).CompareTo((best.Z, best.Y, best.X)) < 0) { best = c; any = true; }
        return best;
    }

    /// <summary>
    /// A monument's plan as it stands: its kind's form round its footing, at the size of its rank or the next (grown and
    /// not yet risen), whichever its floor matches best. Null for a room that is no cultural site.
    /// </summary>
    public BuildingPlan? PlanOf(ColonySim sim, Civilization civ, CivSite site, Room room, out TilePos center)
    {
        center = site.Center;
        if (room.Type.Culture is not { } kind || room.Cells.Count == 0) return null;
        bool heart = IsHeart(site, room);
        (center, int limit) = Footing(site, room);
        var cols = new HashSet<(int, int)>();
        foreach (var c in room.Cells) cols.Add((c.X, c.Y));
        BuildingPlan? best = null;
        int bestScore = int.MinValue, rank = Math.Clamp(room.MonumentRank, 1, Culture.MaxRank);
        for (int size = rank; size <= Math.Min(Culture.MaxRank, rank + 1); size++)
        {
            var plan = PlanFor(civ, site, kind, size, center, heart, limit);
            int score = 0, matched = 0;
            foreach (var (dx, dy, _) in plan.Offsets())
                if (cols.Contains((center.X + dx, center.Y + dy))) { score++; matched++; }
                else score--;
            score -= cols.Count - matched;
            if (score > bestScore) { bestScore = score; best = plan; }
        }
        return best;
    }

    /// <summary>Marks out (or grows) a cultural site to a plan round <paramref name="center"/>: its woods cleared, painted
    /// a row at a time at the level of its lowest ground, floored in the site's floor (a court in its road's paving).</summary>
    protected Room? MarkMonument(ColonySim sim, Civilization civ, CivSite site, CultureKind kind, TilePos center, BuildingPlan plan)
    {
        var w = sim.World;
        var offsets = plan.Offsets();
        int z = int.MaxValue;
        foreach (var (dx, dy, _) in offsets)
        {
            int x = center.X + dx, y = center.Y + dy;
            // (Not a stair shaft down to its own halls: the ground there reads low, and the halls would be painted in.)
            // Nor a pond or stream in its plan: the floor would be dragged down into the water.
            if (w.InBounds(x, y, 0) && !TileInfo.IsStair(w.Get(x, y, Surface(sim, x, y) + 1)) && DryFor(sim, civ.People, new TilePos(x, y, Surface(sim, x, y) + 1))) z = Math.Min(z, Surface(sim, x, y) + 1);
        }
        if (z == int.MaxValue) return null;
        var (bx0, by0, bx1, by1) = plan.Bounds();
        Clear(sim, center.X + bx0, center.Y + by0, center.X + bx1, center.Y + by1);
        // A row of the plan at a time (its offsets are in (y, x) order): a run of columns is one box.
        for (int i = 0; i < offsets.Count;)
        {
            int j = i;
            while (j + 1 < offsets.Count && offsets[j + 1].Y == offsets[i].Y && offsets[j + 1].X == offsets[j].X + 1) j++;
            int y = center.Y + offsets[i].Y;
            sim.Rooms.Paint(kind.Room, new TilePos(center.X + offsets[i].X, y, z), new TilePos(center.X + offsets[j].X, y, z), civ.Faction);
            i = j + 1;
        }
        var room = sim.Rooms.RoomAt(center with { Z = z }) ?? sim.Rooms.RoomAt(center with { Z = z + 1 })
                   ?? FirstRoomIn(sim, kind.Room, civ.Faction, center.X + bx0, center.Y + by0, center.X + bx1, center.Y + by1, z);
        if (room is null) return null;
        foreach (var other in sim.Civs.All) // never another site's monument (a plan laid next to one would merge with it)
            foreach (var s in other.SiteList)
                if (s != site && s.RoomIds.Contains(room.Id)) return null;
        if (!site.RoomIds.Contains(room.Id)) site.RoomIds.Add(room.Id);
        foreach (var c in room.Cells)
            w.SetFloor(c, plan.Covers(c.X - center.X, c.Y - center.Y, out var cell) && cell.Open ? site.Road : site.Floor);
        return room;
    }

    /// <summary>Takes a grown monument's floor off the columns its new plan leaves out (its old square's corners), and paves
    /// them as a forecourt.</summary>
    protected static void TrimToPlan(ColonySim sim, CivSite site, Room room, BuildingPlan plan, TilePos center)
    {
        var gone = new List<TilePos>();
        foreach (var c in room.Cells)
            if (!plan.Covers(c.X - center.X, c.Y - center.Y, out _)) gone.Add(c);
        gone.Sort((a, b) => (a.Z, a.Y, a.X).CompareTo((b.Z, b.Y, b.X)));
        foreach (var c in gone)
        {
            sim.Rooms.Erase(c, c, room.Faction);
            if (Movement.IsStandable(sim.World, c)) sim.World.SetFloor(c, site.Road);
        }
    }

    // ---- Walls ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Walls round a monument's ground floor: towers in the site's accent, the rest in its wall material, a window every
    /// third cell along a straight run (mirrored about its middle), the door in the middle of its front (and one at its back
    /// on a big one). Its storeys come from <see cref="RaiseStoreys"/>.
    /// </summary>
    public virtual void WallMonument(ColonySim sim, Civilization civ, CivSite site, Room room)
    {
        var plan = PlanOf(sim, civ, site, room, out var center);
        int facing = plan?.Facing ?? 0;
        (int X, int Y) side = facing switch { 0 => (1, 0), 1 => (0, 1), 2 => (-1, 0), _ => (0, -1) };
        WallRoomSide(sim, room, side, c =>
        {
            PlanCell cell = default;
            bool accent = plan != null && plan.Covers(c.X - center.X, c.Y - center.Y, out cell) && cell.Accent;
            return accent ? site.Accent : site.Wall;
        }, center, every: 3);
    }

    /// <summary>A point just outside a monument's front, for its stair to keep away from.</summary>
    protected static TilePos FrontOf(BuildingPlan? plan, TilePos center)
    {
        if (plan is null) return center;
        var (x, y) = plan.World(plan.U1 + 1, 0);
        return new TilePos(center.X + x, center.Y + y, center.Z);
    }

    protected static TilePos DoorToward(CivSite site) =>
        site.RoadCells.Count > 0 ? site.RoadCells[0] : site.Center.Offset(Balance.CivCoreRadius + 1, 0, 0);

    /// <summary>Walls round a room in one material, its door in the middle of the side facing <paramref name="toward"/>
    /// (and one opposite on a big room).</summary>
    protected static void WallRoom(ColonySim sim, CivSite site, Room room, TilePos toward, int material = -1)
    {
        int cx = (room.Cells.Min(c => c.X) + room.Cells.Max(c => c.X)) / 2, cy = (room.Cells.Min(c => c.Y) + room.Cells.Max(c => c.Y)) / 2;
        int ddx = toward.X - cx, ddy = toward.Y - cy;
        (int X, int Y) side = Math.Abs(ddx) >= Math.Abs(ddy) ? (Math.Sign(ddx), 0) : (0, Math.Sign(ddy));
        if (side == (0, 0)) side = (1, 0);
        int mat = material >= 0 ? material : site.Wall;
        WallRoomSide(sim, room, side, _ => mat, null, every: 0);
    }

    /// <summary>
    /// Walls round a room, each cell's in its own material, its door in the middle of side <paramref name="side"/> (and
    /// one opposite on a room of 64 cells or more). With <paramref name="every"/>, a window in a straight run of wall
    /// where the cell's offset along it from <paramref name="center"/> is a multiple of it, plus one (so mirrored).
    /// </summary>
    protected static void WallRoomSide(ColonySim sim, Room room, (int X, int Y) side, Func<TilePos, int> material, TilePos? center, int every)
    {
        var inside = room.CellSet;
        int cx = (room.Cells.Min(c => c.X) + room.Cells.Max(c => c.X)) / 2, cy = (room.Cells.Min(c => c.Y) + room.Cells.Max(c => c.Y)) / 2;
        if (center is { } m) { cx = m.X; cy = m.Y; }
        TilePos? door = null, back = null;
        int bestDoor = int.MaxValue, bestBack = int.MaxValue;
        foreach (var c in room.Cells.OrderBy(c => (c.Z, c.Y, c.X)))
        {
            int along = side.X != 0 ? Math.Abs(c.Y - cy) : Math.Abs(c.X - cx);
            if (!inside.Contains(c.Offset(side.X, side.Y, 0)) && along < bestDoor) { bestDoor = along; door = c; }
            if (!inside.Contains(c.Offset(-side.X, -side.Y, 0)) && along < bestBack) { bestBack = along; back = c; }
        }
        foreach (var c in room.Cells)
            foreach (var (dx, dy) in Four)
            {
                var n = c.Offset(dx, dy, 0);
                if (inside.Contains(n) || !sim.World.InBounds(n)) continue;
                bool isDoor = (c == door && (dx, dy) == side) || (room.Cells.Count >= 64 && c == back && (dx, dy) == (-side.X, -side.Y));
                int mat = material(c);
                var kind = isDoor ? EdgeKind.Door
                    : every > 0 && Straight(inside, c, dx, dy) && Math.Abs(dx != 0 ? c.Y - cy : c.X - cx) % every == 1 % every ? EdgeKind.Window
                    : EdgeKind.Wall;
                SetEdge(sim, c, n, EdgeInfo.Make(kind, mat));
            }
    }

    private static readonly (int X, int Y)[] Four = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>Whether a cell's wall on side (dx, dy) runs straight on through it: both its neighbours along the wall are in
    /// the room and walled on that side too (not a corner, not a step in the wall).</summary>
    private static bool Straight(HashSet<TilePos> inside, TilePos c, int dx, int dy)
    {
        var a = c.Offset(dy != 0 ? 1 : 0, dx != 0 ? 1 : 0, 0);
        var b = c.Offset(dy != 0 ? -1 : 0, dx != 0 ? -1 : 0, 0);
        return inside.Contains(a) && inside.Contains(b) && !inside.Contains(a.Offset(dx, dy, 0)) && !inside.Contains(b.Offset(dx, dy, 0));
    }

    /// <summary>A roof over every cell of a one-storey room (a workshop) in a roof material (the site's by default; none
    /// for a site from before roofs).</summary>
    protected static void RoofRoom(ColonySim sim, CivSite site, Room room, int roof = -1)
    {
        int r = roof >= 0 ? roof : site.Roof;
        if (r <= 0) return;
        foreach (var c in room.Cells) sim.World.SetRoof(c, r);
    }

    /// <summary>Whether a monument's walls stand whole round it (a grown one's new edge isn't walled yet).</summary>
    protected bool WallsWhole(ColonySim sim, CivSite site, Room room)
    {
        var inside = room.CellSet;
        foreach (var c in room.Cells)
            foreach (var (dx, dy) in Four)
            {
                var n = c.Offset(dx, dy, 0);
                if (!inside.Contains(n) && sim.World.InBounds(n) && sim.World.EdgeBetween(c, n) == 0) return false;
            }
        return true;
    }

    /// <summary>Takes down the walls round (and within) a monument, and its roof, before it grows.</summary>
    protected static void ClearWalls(ColonySim sim, Room room)
    {
        foreach (var c in room.Cells)
            if (sim.World.RoofAt(c) != 0) sim.World.SetRoof(c, 0);
        foreach (var c in room.Cells)
            foreach (var (dx, dy) in Four)
            {
                var n = c.Offset(dx, dy, 0);
                if (sim.World.InBounds(n) && sim.World.EdgeBetween(c, n) != 0) SetEdge(sim, c, n, 0);
            }
    }

    protected static void SetEdge(ColonySim sim, TilePos a, TilePos b, byte info)
    {
        if (b.X > a.X) sim.World.SetEdge(a, EdgeInfo.East, info);
        else if (b.X < a.X) sim.World.SetEdge(b, EdgeInfo.East, info);
        else if (b.Y > a.Y) sim.World.SetEdge(a, EdgeInfo.North, info);
        else sim.World.SetEdge(b, EdgeInfo.North, info);
    }

    // ---- Storeys and delvings ----------------------------------------------------------------------------------------

    /// <summary>Levels a monument's body stands (its ground floor counted): two, three from rank III, up to its people's
    /// <see cref="PeopleDef.Storeys"/>. Its plan lifts towers over that and lowers aisles under it.</summary>
    public virtual int StoreysWanted(Civilization civ, Room room) =>
        Math.Clamp(2 + (room.MonumentRank >= 3 ? 1 : 0), 1, Math.Max(1, civ.People.Storeys));

    /// <summary>Halls dug under a monument, one below another (a level of rock between): one, two from rank III, up to
    /// its people's <see cref="PeopleDef.Delve"/> (dwarves delve; aliens build only up).</summary>
    public virtual int DelveWanted(Civilization civ, Room room) =>
        Math.Min(Math.Max(0, civ.People.Delve), room.MonumentRank >= 3 ? 2 : 1);

    /// <summary>The level of a monument's ground floor (its lowest cells; the ground under it may step up one).</summary>
    protected static int GroundLevel(Room room) => room.Cells.Min(c => c.Z);

    /// <summary>
    /// A monument's columns as its plan builds them up, in (y, x) order: each column's floor; its top, its body's storeys
    /// over the highest floor cell (one roofline where the ground steps) lifted or lowered by its plan (never under its
    /// floor); a court's top is its floor (open to the sky). Columns its plan leaves out (a room from before plans) stand
    /// as the body.
    /// </summary>
    public List<CivColumn> Profile(ColonySim sim, Civilization civ, CivSite site, Room room, out BuildingPlan? plan, out TilePos center)
    {
        plan = PlanOf(sim, civ, site, room, out center);
        int roofline = room.Cells.Max(c => c.Z) + StoreysWanted(civ, room) - 1;
        var floors = new Dictionary<(int, int), int>();
        foreach (var c in room.Cells) floors[(c.X, c.Y)] = floors.TryGetValue((c.X, c.Y), out int f) ? Math.Min(f, c.Z) : c.Z;
        var list = new List<CivColumn>(floors.Count);
        foreach (var (x, y) in Columns(room))
        {
            int floor = floors[(x, y)];
            PlanCell cell = default;
            plan?.Covers(x - center.X, y - center.Y, out cell);
            int top = cell.Open ? floor : Math.Clamp(roofline + cell.Lift, floor, sim.World.Height - 1);
            list.Add(new CivColumn(x, y, floor, top, cell));
        }
        return list;
    }

    /// <summary>
    /// Raises a monument's storeys and digs its halls below. Everything over its floor is taken down first (so a grown
    /// or replanned one comes out clean), then over every column decks up to its top (<see cref="Profile"/>), walled on
    /// each level where the next column stands lower or open (a window in each straight run every other cell, mirrored),
    /// in the site's upper material (its towers in its accent), and roofed at its top (towers under the accent roof);
    /// under it (if its people delve) halls the size of its floor, dug in sound rock two levels apart, floored; one stair
    /// in a tower if it has one (else the edge cell farthest from its door) from the lowest hall to its column's top.
    /// </summary>
    public virtual void RaiseStoreys(ColonySim sim, Civilization civ, CivSite site, Room room)
    {
        if (room.Cells.Count == 0) return;
        var w = sim.World;
        var cols = Profile(sim, civ, site, room, out var plan, out var center);
        int ground = GroundLevel(room), delve = DelveWanted(civ, room);
        ClearAbove(sim, room, cols);
        BuildUp(sim, site, cols, center, site.Upper, site.Accent, site.Roof, site.AccentRoof > 0 ? site.AccentRoof : site.Roof);

        var stair = StairCell(sim, room, cols, ground, FrontOf(plan, center));
        if (stair is not { } s) return;
        int sTop = ground;
        foreach (var c in cols) if (c.X == s.X && c.Y == s.Y) sTop = Math.Max(c.Top, c.Floor);
        int bottom = ground - 2 * Depth(sim, s, ground, delve);
        for (int d = 1; ground - 2 * d >= bottom && d <= delve; d++)
        {
            int z = ground - 2 * d;
            foreach (var c in cols)
            {
                var p = new TilePos(c.X, c.Y, z);
                if (!TileInfo.IsSolid(w.Get(p)) || !SoundColumn(sim, c.X, c.Y, z - 1, z + 1) || DugAbove(sim, p)) continue;
                w.Set(p, TileType.Air);
                w.SetFloor(p, site.Floor);
            }
        }
        if (bottom == sTop) return;
        for (int z = bottom; z <= sTop; z++)
            w.Set(new TilePos(s.X, s.Y, z), z == bottom ? TileType.UpStair : z == sTop ? TileType.DownStair : TileType.UpDownStair);
    }

    /// <summary>
    /// Decks over a set of columns up to their tops, walled on each level where the next column stands lower or open or
    /// is no part of them (a window every other cell of a straight run, mirrored about <paramref name="center"/>), in
    /// <paramref name="upper"/> (accent columns in <paramref name="accent"/>), and roofed at their tops in
    /// <paramref name="roof"/> (accent columns in <paramref name="accentRoof"/>). Courts get nothing.
    /// </summary>
    protected static void BuildUp(ColonySim sim, CivSite site, List<CivColumn> cols, TilePos center, int upper, int accent, int roof, int accentRoof)
    {
        var w = sim.World;
        var at = new Dictionary<(int, int), CivColumn>(cols.Count);
        foreach (var c in cols) at[(c.X, c.Y)] = c;
        bool Inside(int x, int y, int z) => at.TryGetValue((x, y), out var n) && !n.Cell.Open && n.Top >= z && n.Floor <= z;
        foreach (var c in cols)
        {
            if (c.Cell.Open) continue;
            for (int z = c.Floor + 1; z <= c.Top; z++)
            {
                var p = new TilePos(c.X, c.Y, z);
                if (w.Get(p) == TileType.Air && sim.Rooms.RoomAt(p) is null && !WetFor(sim, sim.Civs.All[site.Civ].People, p))
                {
                    w.Set(p, TileType.Deck);
                    w.SetFloor(p, site.Floor);
                }
            }
        }
        foreach (var c in cols)
        {
            if (c.Cell.Open) continue;
            int mat = c.Cell.Accent ? accent : upper;
            for (int z = c.Floor + 1; z <= c.Top; z++)
            {
                var p = new TilePos(c.X, c.Y, z);
                if (TileInfo.IsSolid(w.Get(p)) || sim.Rooms.RoomAt(p) is not null) continue; // ground stepping up: walled (and its door) as the floor
                foreach (var (dx, dy) in Four)
                {
                    if (Inside(c.X + dx, c.Y + dy, z)) continue;
                    var n = p.Offset(dx, dy, 0);
                    if (!w.InBounds(n)) continue;
                    // A window in a straight run of wall: both neighbours along it stand at this level, open on this side.
                    int ax = dy != 0 ? 1 : 0, ay = dx != 0 ? 1 : 0;
                    bool straight = Inside(c.X + ax, c.Y + ay, z) && Inside(c.X - ax, c.Y - ay, z)
                                    && !Inside(c.X + ax + dx, c.Y + ay + dy, z) && !Inside(c.X - ax + dx, c.Y - ay + dy, z);
                    int along = Math.Abs(dx != 0 ? c.Y - center.Y : c.X - center.X);
                    SetEdge(sim, p, n, EdgeInfo.Make(straight && along % 2 == 0 ? EdgeKind.Window : EdgeKind.Wall, mat));
                }
            }
        }
        foreach (var c in cols)
        {
            if (c.Cell.Open) continue;
            int r = c.Cell.Accent ? accentRoof : roof;
            var p = new TilePos(c.X, c.Y, c.Top);
            if (r > 0 && !TileInfo.IsSolid(w.Get(p))) w.SetRoof(p, r);
        }
    }

    /// <summary>Takes down everything over a building's floor: roofs, decks and stairs above it, and the walls round them
    /// (not a wall onto its own floor where the ground steps up: that is its ground floor's).</summary>
    protected static void ClearAbove(ColonySim sim, Room room, List<CivColumn> cols)
    {
        var w = sim.World;
        int highest = Math.Min(w.Height - 1, room.Cells.Max(c => c.Z) + MaxStoreys + MaxLift);
        foreach (var c in cols)
            for (int z = c.Floor; z <= highest; z++)
            {
                var p = new TilePos(c.X, c.Y, z);
                if (w.RoofAt(p) != 0) w.SetRoof(p, 0);
                if (z == c.Floor || sim.Rooms.RoomAt(p) == room) continue;
                var t = w.Get(p);
                if (t == TileType.Deck || TileInfo.IsStair(t))
                {
                    w.Set(p, TileType.Air);
                    if (w.FloorAt(p) != 0) w.SetFloor(p, 0);
                }
                foreach (var (dx, dy) in Four)
                {
                    var n = p.Offset(dx, dy, 0);
                    if (w.InBounds(n) && sim.Rooms.RoomAt(n) != room && w.EdgeBetween(p, n) != 0) SetEdge(sim, p, n, 0);
                }
            }
    }

    /// <summary>Whether a monument stands as tall (and as deep) as it wants: every column's top decked (or solid) and
    /// roofed, no deck over a court, and its stair reaching the lowest hall.</summary>
    public virtual bool Storeyed(ColonySim sim, Civilization civ, CivSite site, Room room) => Shortfall(sim, civ, site, room) is null;

    /// <summary>What a monument lacks of its storeys and halls (null: nothing), in words (tests and dev logs).</summary>
    public string? Shortfall(ColonySim sim, Civilization civ, CivSite site, Room room)
    {
        if (room.Cells.Count == 0) return null;
        var w = sim.World;
        var cols = Profile(sim, civ, site, room, out var plan, out var center);
        int ground = GroundLevel(room), delve = DelveWanted(civ, room);
        foreach (var c in cols)
        {
            if (c.Cell.Open)
            {
                if (c.Floor + 1 < w.Height && w.Get(new TilePos(c.X, c.Y, c.Floor + 1)) == TileType.Deck) return $"a deck over its court at {c.X},{c.Y}";
                continue;
            }
            var p = new TilePos(c.X, c.Y, c.Top);
            var t = w.Get(p);
            if (TileInfo.IsSolid(t)) continue;
            if (c.Top > c.Floor && t == TileType.Air && sim.Rooms.RoomAt(p) is null && !WetFor(sim, civ.People, p)) return $"no storey at {p}";
            if (site.Roof > 0 && w.RoofAt(p) == 0) return $"no roof at {p} ({t})";
        }
        // Halls wanted below, the rock sound for some, and the stair not yet reaching the lowest it can.
        if (delve > 0 && StairCell(sim, room, cols, ground, FrontOf(plan, center)) is { } s && Depth(sim, s, ground, delve) is var depth && depth > 0
            && w.Get(s.Offset(0, 0, -2 * depth)) != TileType.UpStair)
            return $"its stair at {s} short of its halls {depth} down";
        return null;
    }

    /// <summary>Takes down a monument's upper storeys (decks, their walls and roofs, the stair above the ground floor)
    /// before it grows. Its halls below stay; the next storeys reach them again.</summary>
    protected static void ClearStoreys(ColonySim sim, Room room)
    {
        if (room.Cells.Count == 0) return;
        var w = sim.World;
        int ground = GroundLevel(room);
        var columns = Columns(room);
        foreach (var (x, y) in columns)
            for (int z = ground; z <= Math.Min(w.Height - 1, room.Cells.Max(c => c.Z) + MaxStoreys + MaxLift); z++)
            {
                var p = new TilePos(x, y, z);
                if (w.RoofAt(p) != 0) w.SetRoof(p, 0);
                if (z == ground) continue;
                var t = w.Get(p);
                if (t == TileType.Deck || TileInfo.IsStair(t))
                {
                    w.Set(p, TileType.Air);
                    if (w.FloorAt(p) != 0) w.SetFloor(p, 0);
                }
                foreach (var (dx, dy) in Four)
                {
                    var n = p.Offset(dx, dy, 0);
                    if (w.InBounds(n) && w.EdgeBetween(p, n) != 0) SetEdge(sim, p, n, 0);
                }
            }
    }

    /// <summary>A room's columns, in (y, x) order.</summary>
    protected static List<(int X, int Y)> Columns(Room room)
    {
        var set = new HashSet<(int, int)>();
        foreach (var c in room.Cells) set.Add((c.X, c.Y));
        var list = set.ToList();
        list.Sort((a, b) => a.Item2 != b.Item2 ? a.Item2.CompareTo(b.Item2) : a.Item1.CompareTo(b.Item1));
        return list;
    }

    /// <summary>Where a monument's stair goes: a stair already in its ground floor, else a ground-floor edge cell with no
    /// station on it, not in a court: the tallest such column (a tower), farthest from <paramref name="front"/>. (An old stair
    /// in a column now open or one storey is left to its halls below, and a new one rises.)</summary>
    private static TilePos? StairCell(ColonySim sim, Room room, List<CivColumn> cols, int ground, TilePos front)
    {
        var at = new Dictionary<(int, int), CivColumn>(cols.Count);
        foreach (var c in cols) at[(c.X, c.Y)] = c;
        TilePos? best = null;
        (int Top, int D) bestKey = (int.MinValue, -1);
        foreach (var c in room.Cells.OrderBy(c => (c.Y, c.X)))
        {
            if (c.Z != ground || !at.TryGetValue((c.X, c.Y), out var col)) continue;
            if (TileInfo.IsStair(sim.World.Get(c)) && col.Top > col.Floor && !col.Cell.Open) return c; // an old stair, where it still rises
            if (col.Cell.Open) continue;
            if (!Edge(room.CellSet, c) || sim.Rooms.PartAt(c) is not null) continue;
            var key = (col.Top, Math.Abs(c.X - front.X) + Math.Abs(c.Y - front.Y));
            if (key.CompareTo(bestKey) > 0) { bestKey = key; best = c; }
        }
        return best;
    }

    /// <summary>How many halls (up to <paramref name="delve"/>) the rock under a stair cell is sound for, top down.</summary>
    private static int Depth(ColonySim sim, TilePos stair, int ground, int delve)
    {
        for (int d = delve; d >= 1; d--)
            if (SoundColumn(sim, stair.X, stair.Y, ground - 2 * d - 1, ground - 1)) return d;
        return 0;
    }

    /// <summary>Whether every cell of a column from <paramref name="lo"/> to <paramref name="hi"/> is diggable sound rock or
    /// earth (solid, not bedrock, no water at it), or already dug by a delving before (open with a floor, or a stair).</summary>
    protected static bool SoundColumn(ColonySim sim, int x, int y, int lo, int hi)
    {
        var w = sim.World;
        if (lo < 1) return false;
        for (int z = lo; z <= hi; z++)
        {
            var p = new TilePos(x, y, z);
            var t = w.Get(p);
            if (t == TileType.Bedrock || sim.Water.MassAt(p) >= Fluids.Water.MinMass) return false;
            if (TileInfo.IsSolid(t) || TileInfo.IsStair(t)) continue;
            if (t == TileType.Air && w.FloorAt(p) != 0) continue; // a hall dug before
            return false;
        }
        return true;
    }

    /// <summary>Whether the cell over one is dug and floored (a hall or tunnel there stands on it): digging it out would
    /// take that floor away (a heart regrown a level higher dug its halls round a tunnel, and cut it).</summary>
    protected static bool DugAbove(ColonySim sim, TilePos p)
    {
        var up = p.Offset(0, 0, 1);
        return sim.World.InBounds(up) && sim.World.Get(up) == TileType.Air && sim.World.FloorAt(up) != 0;
    }

    // ---- Workshops and halls ----------------------------------------------------------------------------------------

    /// <summary>A material for one of a site's lesser buildings: mostly the site's own, now and then another its people use.</summary>
    protected static int Vary(int[] choices, int own, int seed, int salt)
    {
        if (choices.Length == 0 || Roll(seed, 1, 0, salt) < 0.6f) return own;
        return choices[(int)(Roll(seed, 2, 0, salt) * (choices.Length - 1e-3f))];
    }

    /// <summary>
    /// A workshop built on its painted plot: L-shaped now and then (a back corner left as a yard, paved), floored, walled
    /// in one of its people's materials with its door on its street, and roofed; in a dense site sometimes a second storey
    /// over it in the site's upper material.
    /// </summary>
    protected void BuildWorkshop(ColonySim sim, Civilization civ, CivSite site, Room room, (int X0, int Y0, int X1, int Y1) box, int seed)
    {
        if (civ.Style == CivStyle.Sky) { BuildSaucer(sim, civ, site, room, box, seed); return; }
        var road = NearestRoad(site, box);
        int w = box.X1 - box.X0 + 1, d = box.Y1 - box.Y0 + 1;
        if (w >= 5 && d >= 4 && Roll(seed, 5, 0, 0x3b4) < 0.4f)
        {
            // The back corner away from its street (left or right, rolled) is left out: an L.
            int mx = (box.X0 + box.X1) / 2, my = (box.Y0 + box.Y1) / 2;
            bool alongX = Math.Abs(road.X - mx) < Math.Abs(road.Y - my); // the street runs along x (it lies north or south)
            bool left = Roll(seed, 6, 0, 0x3b4) < 0.5f;
            int cw = Math.Max(2, w / 2 - 1), cd = Math.Max(2, d / 2 - 1);
            int x0, y0, x1, y1;
            if (alongX)
            {
                (y0, y1) = road.Y > my ? (box.Y0, box.Y0 + cd - 1) : (box.Y1 - cd + 1, box.Y1);
                (x0, x1) = left ? (box.X0, box.X0 + cw - 1) : (box.X1 - cw + 1, box.X1);
            }
            else
            {
                (x0, x1) = road.X > mx ? (box.X0, box.X0 + cw - 1) : (box.X1 - cw + 1, box.X1);
                (y0, y1) = left ? (box.Y0, box.Y0 + cd - 1) : (box.Y1 - cd + 1, box.Y1);
            }
            int z = room.Cells.Min(c => c.Z);
            bool clear = true; // never through a station
            foreach (var c in room.Cells)
                if (c.X >= x0 && c.X <= x1 && c.Y >= y0 && c.Y <= y1 && sim.Rooms.PartAt(c) != null) { clear = false; break; }
            if (clear) sim.Rooms.Erase(new TilePos(x0, y0, z), new TilePos(x1, y1, z), civ.Faction);
            for (int y = y0; clear && y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                var cell = new TilePos(x, y, Surface(sim, x, y) + 1);
                if (Movement.IsStandable(sim.World, cell)) sim.World.SetFloor(cell, site.Road);
            }
        }
        foreach (var c in room.Cells) sim.World.SetFloor(c, site.Floor);
        int wall = Vary(civ.People.WallMaterials, site.Wall, seed, 0x3b5), roof = Vary(civ.People.RoofMaterials, site.Roof, seed, 0x3b6);
        if (site.Roof <= 0) roof = 0;
        WallRoom(sim, site, room, road, wall);
        if (Roll(seed, 7, 0, 0x3b4) < site.Density * 0.5f && civ.People.Storeys >= 2)
        {
            // A second storey: decks over it, walled in its upper material, roofed over the top.
            int top = room.Cells.Max(c => c.Z) + 1;
            var cols = Columns(room).Select(c => new CivColumn(c.X, c.Y, room.Cells.Where(r => r.X == c.X && r.Y == c.Y).Min(r => r.Z), top, default)).ToList();
            var mid = new TilePos((box.X0 + box.X1) / 2, (box.Y0 + box.Y1) / 2, 0);
            BuildUp(sim, site, cols, mid, site.Upper, site.Upper, roof, roof);
        }
        else RoofRoom(sim, site, room, roof);
    }

    /// <summary>
    /// A delving people's hall goes down as well as along: an undercroft dug a level of rock beneath it (in sound rock
    /// only), floored, joined to it by a stair from its edge cell nearest the middle, and painted into the same hall, so
    /// half its folk live under the street. False where the rock won't take it (the hall stands as it is).
    /// </summary>
    protected virtual bool DigUndercroft(ColonySim sim, Civilization civ, CivSite site, Room hall)
    {
        if (civ.People.Delve <= 0 || hall.Cells.Count == 0) return false;
        var w = sim.World;
        int ground = hall.Cells.Min(c => c.Z), z = ground - 2;
        if (z < 2) return false;
        var cols = Columns(hall);
        // The stair: the cell on its edge nearest its middle, on the ground floor, its rock sound down to the undercroft.
        int mx = (cols.Min(c => c.X) + cols.Max(c => c.X)) / 2, my = (cols.Min(c => c.Y) + cols.Max(c => c.Y)) / 2;
        TilePos? stair = null;
        int best = int.MaxValue;
        foreach (var c in hall.Cells.OrderBy(c => (c.Y, c.X)))
        {
            if (c.Z != ground || !Edge(hall.CellSet, c) || !SoundColumn(sim, c.X, c.Y, z - 1, ground - 1) || !TileInfo.IsSolid(w.Get(c.X, c.Y, z - 1))) continue;
            int dd = Math.Abs(c.X - mx) + Math.Abs(c.Y - my);
            if (dd < best) { best = dd; stair = c; }
        }
        if (stair is not { } s) return false;
        int dug = 0;
        foreach (var (x, y) in cols)
        {
            var p = new TilePos(x, y, z);
            if (!SoundColumn(sim, x, y, z - 1, z + 1) || !TileInfo.IsSolid(w.Get(x, y, z - 1)) || DugAbove(sim, p)) continue; // (rock under it: never broken into a tunnel's roof)
            w.Set(p, TileType.Air);
            w.SetFloor(p, site.Floor);
            dug++;
        }
        if (dug * 2 < cols.Count) return dug > 0 && Stair(); // too little sound rock for much: keep what was dug, joined
        return Stair();

        bool Stair()
        {
            w.Set(s with { Z = z }, TileType.UpStair);
            w.Set(s with { Z = z + 1 }, TileType.UpDownStair);
            w.Set(s, TileType.DownStair);
            sim.Rooms.Paint(hall.Type, new TilePos(cols.Min(c => c.X), cols.Min(c => c.Y), z), new TilePos(cols.Max(c => c.X), cols.Max(c => c.Y), z), civ.Faction);
            return true;
        }
    }
}
