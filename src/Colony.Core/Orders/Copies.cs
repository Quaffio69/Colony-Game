using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Navigation;
using Colony.Core.Nature;
using Colony.Core.World;

namespace Colony.Core.Orders;

/// <summary>What a cell of a <see cref="BuildCopy"/> holds (one entry each: a cell may hold a floor and a roof).</summary>
public enum CopyTile : byte
{
    /// <summary>A floor laid over the ground (<see cref="StructureKind.Floor"/>; material: <see cref="FloorMaterials"/>).</summary>
    Floor,
    /// <summary>A roof over the cell (<see cref="RoofMaterials"/>).</summary>
    Roof,
    /// <summary>An upper floor built over open air (<see cref="StructureKind.Deck"/>; material: its floor).</summary>
    Deck,
    /// <summary>A built stair (material: its <see cref="TileType"/>).</summary>
    Stair,
}

/// <summary>A wall, door or window of a copy: the edge's owning cell (offset from the copy's corner), side and piece.</summary>
public readonly record struct CopyEdge(int X, int Y, int Z, int Side, StructureKind Piece, int Material);

/// <summary>A floor, roof, deck or stair of a copy, at an offset from its corner.</summary>
public readonly record struct CopyCell(int X, int Y, int Z, CopyTile Kind, int Material);

/// <summary>One of a copied machine's orders: what it makes (an item id), its priority and stock limit.</summary>
public readonly record struct CopyOrder(string Item, int Priority, int Limit);

/// <summary>A station or other part of a copied room: its origin (offset), rotation, size and, for machines, its orders.</summary>
public sealed record CopyPart(string PartId, int X, int Y, int Z, bool Rotated, int Size, IReadOnlyList<CopyOrder> Orders)
{
    public bool Equals(CopyPart? o) => o is not null && PartId == o.PartId && X == o.X && Y == o.Y && Z == o.Z && Rotated == o.Rotated
                                       && Size == o.Size && Orders.SequenceEqual(o.Orders);
    public override int GetHashCode() => (PartId, X, Y, Z, Rotated, Size, Orders.Count).GetHashCode();
}

/// <summary>A copied room (a workshop, home, hall ...): its type id, its cells (offsets) and its parts.</summary>
public sealed record CopyRoom(string RoomTypeId, IReadOnlyList<(int X, int Y, int Z)> Cells, IReadOnlyList<CopyPart> Parts)
{
    public bool Equals(CopyRoom? o) => o is not null && RoomTypeId == o.RoomTypeId && Cells.SequenceEqual(o.Cells) && Parts.SequenceEqual(o.Parts);
    public override int GetHashCode() => (RoomTypeId, Cells.Count, Parts.Count).GetHashCode();
}

/// <summary>
/// Built things (and plans) lifted off the map to be laid down again elsewhere (<see cref="Copies"/>, the copy tool):
/// walls, doors and windows, floors, roofs, upper floors and stairs, and rooms with their stations and the stations'
/// orders. Every position is an offset from the copy's corner (x, y from 0 to <see cref="Width"/>/<see cref="Depth"/>
/// minus one, z from 0 up through <see cref="Height"/> levels; edges may sit one cell west or south of it, the outline).
/// Plain data naming things by ids, so it travels in a command (<see cref="Commands.PlaceCopy"/>); new kinds of built
/// thing (storeys, overhangs) add entries, not a new format.
/// </summary>
public sealed record BuildCopy(int Width, int Depth, int Height, IReadOnlyList<CopyEdge> Edges, IReadOnlyList<CopyCell> Cells, IReadOnlyList<CopyRoom> Rooms)
{
    public bool IsEmpty => Edges.Count == 0 && Cells.Count == 0 && Rooms.Count == 0;
    public bool Equals(BuildCopy? o) => o is not null && Width == o.Width && Depth == o.Depth && Height == o.Height
                                        && Edges.SequenceEqual(o.Edges) && Cells.SequenceEqual(o.Cells) && Rooms.SequenceEqual(o.Rooms);
    public override int GetHashCode() => (Width, Depth, Height, Edges.Count, Cells.Count, Rooms.Count).GetHashCode();

    /// <summary>Its footprint once turned <paramref name="turns"/> quarter turns.</summary>
    public (int W, int D) Turned(int turns) => (turns & 1) == 0 ? (Width, Depth) : (Depth, Width);

    /// <summary>Stations in it (for the tool card).</summary>
    public int PartCount => Rooms.Sum(r => r.Parts.Count);

    /// <summary>A short line on what it holds: "2 rooms, 6 stations, 24 wall pieces, 30 floor cells".</summary>
    public string Describe()
    {
        var bits = new List<string>();
        void Add(int n, string one, string many) { if (n > 0) bits.Add($"{n} {(n == 1 ? one : many)}"); }
        Add(Rooms.Count, "room", "rooms");
        Add(PartCount, "station", "stations");
        Add(Edges.Count, "wall piece", "wall pieces");
        Add(Cells.Count(c => c.Kind is CopyTile.Floor or CopyTile.Deck), "floor cell", "floor cells");
        Add(Cells.Count(c => c.Kind == CopyTile.Roof), "roof cell", "roof cells");
        Add(Cells.Count(c => c.Kind == CopyTile.Stair), "stair", "stairs");
        return bits.Count == 0 ? "nothing" : string.Join(", ", bits);
    }
}

/// <summary>
/// The copy tool's rules: <see cref="Capture"/> lifts what a colony has built (or planned) in a box or a room into a
/// <see cref="BuildCopy"/>; <see cref="Lay"/> turns it and puts it at a corner; <see cref="Survey"/> lists every cell in
/// its way there; <see cref="Place"/> plans it all through the same calls the build tools use (blueprints that need
/// materials and builders, as if each piece had been placed by hand), with each machine's orders, priorities and stock
/// limits. All or nothing, like the Auto-Structure tool: nothing is planned while anything is in the way.
/// </summary>
public static class Copies
{
    /// <summary>Longest side and most levels a copy takes (a copy is of a building or a few, not a town).</summary>
    public const int MaxSide = 64, MaxHeight = 16;
    /// <summary>Most entries of any kind (the command carries them all).</summary>
    public const int MaxEntries = 20_000;

    // ---- Capture ------------------------------------------------------------------------------------------

    /// <summary>
    /// What <paramref name="faction"/> has built or planned in the box between two ground tiles (the levels above them,
    /// like every box tool), and in the levels above it while they hold more of the building (its upper storeys and
    /// roof). Walls on the box's outline count; rooms are cut to the box, and only stations wholly inside come along.
    /// Another colony's rooms and plans are left out (built walls and floors belong to no one). Cultural sites and
    /// markets are not copied (each is raised, not built).
    /// </summary>
    public static BuildCopy Capture(ColonySim sim, int faction, TilePos a, TilePos b) => Capture(sim, faction, a, b, null);

    /// <summary>A room and the building round it: everything in the box its cells span, but of the rooms only this one.</summary>
    public static BuildCopy Capture(ColonySim sim, int faction, Room room)
    {
        int x0 = int.MaxValue, y0 = int.MaxValue, z0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue, z1 = int.MinValue;
        foreach (var c in room.Cells)
        {
            x0 = Math.Min(x0, c.X); x1 = Math.Max(x1, c.X);
            y0 = Math.Min(y0, c.Y); y1 = Math.Max(y1, c.Y);
            z0 = Math.Min(z0, c.Z); z1 = Math.Max(z1, c.Z);
        }
        if (x0 == int.MaxValue) return Empty;
        return Capture(sim, faction, new TilePos(x0, y0, z0 - 1), new TilePos(x1, y1, z1 - 1), room);
    }

    public static readonly BuildCopy Empty = new(0, 0, 0, [], [], []);

    private static BuildCopy Capture(ColonySim sim, int faction, TilePos a, TilePos b, Room? only)
    {
        var world = sim.World;
        var bps = sim.Constructions;
        int x0 = Math.Max(0, Math.Min(a.X, b.X)), x1 = Math.Min(world.Width - 1, Math.Max(a.X, b.X));
        int y0 = Math.Max(0, Math.Min(a.Y, b.Y)), y1 = Math.Min(world.Depth - 1, Math.Max(a.Y, b.Y));
        if (x1 - x0 + 1 > MaxSide) x1 = x0 + MaxSide - 1;
        if (y1 - y0 + 1 > MaxSide) y1 = y0 + MaxSide - 1;
        int zLo = Math.Max(1, Math.Min(a.Z, b.Z) + 1), zHi = Math.Min(world.Height - 1, Math.Max(a.Z, b.Z) + 1);
        if (zHi - zLo + 1 > MaxHeight) zHi = zLo + MaxHeight - 1;
        bool Mine(Blueprint? bp) => bp is not null && !bp.Removed && (bp.Faction == faction || sim.Factions.Count < 2);

        var edges = new List<(TilePos Cell, int Side, StructureKind Piece, int Material)>();
        var cells = new List<(TilePos Cell, CopyTile Kind, int Material)>();
        var roomCells = new Dictionary<Room, List<TilePos>>();
        var roomOrder = new List<Room>();

        // One level: what it holds; true if anything.
        bool Level(int z)
        {
            int before = edges.Count + cells.Count;
            int roomsBefore = roomCells.Values.Sum(l => l.Count);
            for (int y = y0 - 1; y <= y1; y++)
            for (int x = x0 - 1; x <= x1; x++)
            {
                var c = new TilePos(x, y, z);
                if (!world.InBounds(c)) continue;
                // Edges touching the box: east edges of x0-1..x1 within its rows, north edges of y0-1..y1 within its columns.
                if (y >= y0) AddEdge(c, EdgeInfo.East);
                if (x >= x0) AddEdge(c, EdgeInfo.North);
                if (x < x0 || y < y0) continue;

                var tile = world.Get(c);
                var plan = bps.At(c);
                bool planHere = Mine(plan) && plan!.Target == c;
                if (planHere && plan!.Kind == StructureKind.Deck) cells.Add((c, CopyTile.Deck, plan.Material));
                else if (tile == TileType.Deck) cells.Add((c, CopyTile.Deck, Math.Max(1, world.FloorAt(c))));
                if (planHere && plan!.Kind == StructureKind.Stair) cells.Add((c, CopyTile.Stair, plan.Material));
                else if (TileInfo.IsStair(tile)) cells.Add((c, CopyTile.Stair, (int)tile));
                var floorPlan = bps.CoverAt(c, false);
                if (Mine(floorPlan)) cells.Add((c, CopyTile.Floor, floorPlan!.Material));
                else if (tile != TileType.Deck && world.FloorAt(c) is > 0 and var f) cells.Add((c, CopyTile.Floor, f));
                var roofPlan = bps.CoverAt(c, true);
                if (Mine(roofPlan)) cells.Add((c, CopyTile.Roof, roofPlan!.Material));
                else if (world.RoofAt(c) is > 0 and var r) cells.Add((c, CopyTile.Roof, r));

                if (sim.Rooms.RoomAt(c) is { } room && (only is null ? room.Faction == faction || sim.Factions.Count < 2 : room == only) && !room.Type.IsSite)
                {
                    if (!roomCells.TryGetValue(room, out var list)) { roomCells[room] = list = new List<TilePos>(); roomOrder.Add(room); }
                    list.Add(c);
                }
            }
            return edges.Count + cells.Count > before || roomCells.Values.Sum(l => l.Count) > roomsBefore;

            void AddEdge(TilePos c, int side)
            {
                var other = side == EdgeInfo.East ? c.Offset(1, 0, 0) : c.Offset(0, 1, 0);
                if (!world.InBounds(other)) return;
                if (bps.EdgeAt(c, side) is { } bp && Mine(bp)) { edges.Add((c, side, bp.Kind, bp.Material)); return; }
                byte info = world.Edge(c, side);
                var kind = EdgeInfo.Kind(info) switch
                {
                    EdgeKind.Wall => StructureKind.EdgeWall,
                    EdgeKind.Door => StructureKind.Door,
                    EdgeKind.Window => StructureKind.Window,
                    _ => (StructureKind?)null,
                };
                if (kind is { } k) edges.Add((c, side, k, EdgeInfo.Material(info)));
            }
        }

        for (int z = zLo; z <= zHi; z++) Level(z);
        // On up while the levels above hold more of the building: its upper storeys and its roof.
        for (int z = zHi + 1; z < world.Height && z < zLo + MaxHeight && Level(z); z++) { }

        // Stations wholly inside the copied cells, with their orders.
        var rooms = new List<(Room Room, List<TilePos> Cells, List<Part> Parts)>();
        foreach (var room in roomOrder)
        {
            var list = roomCells[room];
            var set = new HashSet<TilePos>(list);
            var parts = room.Parts.Where(p => !p.Removed && p.Cells.All(set.Contains)).OrderBy(p => p.Id).ToList();
            rooms.Add((room, list, parts));
        }

        // The content's own corner and extent (a loose box round a small building copies the building, not the box).
        int cx0 = int.MaxValue, cy0 = int.MaxValue, cz0 = int.MaxValue, cx1 = int.MinValue, cy1 = int.MinValue, cz1 = int.MinValue;
        void Grow(int x, int y, int z)
        {
            cx0 = Math.Min(cx0, x); cx1 = Math.Max(cx1, x);
            cy0 = Math.Min(cy0, y); cy1 = Math.Max(cy1, y);
            cz0 = Math.Min(cz0, z); cz1 = Math.Max(cz1, z);
        }
        foreach (var (c, _, _) in cells) Grow(c.X, c.Y, c.Z);
        foreach (var r in rooms) foreach (var c in r.Cells) Grow(c.X, c.Y, c.Z);
        foreach (var (c, side, _, _) in edges)
        {
            // An edge counts its cell inside the box (the outline's west and south edges belong to the cell outside).
            var inside = c.X >= x0 && c.Y >= y0 ? c : side == EdgeInfo.East ? c.Offset(1, 0, 0) : c.Offset(0, 1, 0);
            Grow(inside.X, inside.Y, inside.Z);
        }
        if (cx0 == int.MaxValue) return Empty;

        var outEdges = edges.Take(MaxEntries).Select(e => new CopyEdge(e.Cell.X - cx0, e.Cell.Y - cy0, e.Cell.Z - cz0, e.Side, e.Piece, e.Material)).ToList();
        var outCells = cells.Take(MaxEntries).Select(e => new CopyCell(e.Cell.X - cx0, e.Cell.Y - cy0, e.Cell.Z - cz0, e.Kind, e.Material)).ToList();
        var outRooms = rooms.Select(r => new CopyRoom(
            r.Room.Type.Id,
            r.Cells.Take(MaxEntries).Select(c => (c.X - cx0, c.Y - cy0, c.Z - cz0)).ToList(),
            r.Parts.Select(p => new CopyPart(p.Type.Id, p.Origin.X - cx0, p.Origin.Y - cy0, p.Origin.Z - cz0, p.Rotated, p.Size,
                p.Role == PartRole.Machine ? p.Orders.Select(o => new CopyOrder(o.Recipe.Output.Id, o.Priority, o.Limit)).ToList() : [])).ToList()
        )).ToList();
        return new BuildCopy(cx1 - cx0 + 1, cy1 - cy0 + 1, cz1 - cz0 + 1, outEdges, outCells, outRooms);
    }

    // ---- Turning and laying it down ------------------------------------------------------------------------

    /// <summary>A copied room laid down: its type id, cells and stations (origin, rotation, size, orders) in the world.</summary>
    public sealed record LaidRoom(string RoomTypeId, List<TilePos> Cells, List<(CopyPart Part, TilePos Origin, bool Rotated)> Parts);

    /// <summary>A copy turned and put at a corner: every piece where it will go in the world.</summary>
    public sealed record Laid(List<(TilePos Cell, int Side, StructureKind Piece, int Material)> Edges, List<(TilePos Cell, CopyTile Kind, int Material)> Cells, List<LaidRoom> Rooms)
    {
        /// <summary>Every cell it stands in (floors, roofs, decks, stairs, rooms), once each.</summary>
        public HashSet<TilePos> Footprint()
        {
            var set = new HashSet<TilePos>();
            foreach (var (c, _, _) in Cells) set.Add(c);
            foreach (var r in Rooms) foreach (var c in r.Cells) set.Add(c);
            return set;
        }
    }

    /// <summary>
    /// Where an offset goes once the copy is turned <paramref name="turns"/> quarter turns (each one east → south, as the
    /// waterworks' facings step) inside its footprint, whose corner then lies at the origin.
    /// </summary>
    public static (int X, int Y) Turn(int x, int y, int turns, int w, int d) => (turns & 3) switch
    {
        1 => (y, w - 1 - x),
        2 => (w - 1 - x, d - 1 - y),
        3 => (d - 1 - y, x),
        _ => (x, y),
    };

    /// <summary>An edge turned the same way: worked on doubled coordinates (cell centres odd, edges even on one axis).</summary>
    public static (int X, int Y, int Side) TurnEdge(int x, int y, int side, int turns, int w, int d)
    {
        int px = side == EdgeInfo.East ? 2 * x + 2 : 2 * x + 1, py = side == EdgeInfo.East ? 2 * y + 1 : 2 * y + 2;
        int W = 2 * w, D = 2 * d;
        (px, py) = (turns & 3) switch
        {
            1 => (py, W - px),
            2 => (W - px, D - py),
            3 => (D - py, px),
            _ => (px, py),
        };
        // Exact halvings: the even coordinate names the edge's line, the odd one its cell.
        return (px & 1) == 0 ? ((px - 2) / 2, (py - 1) / 2, EdgeInfo.East) : ((px - 1) / 2, (py - 2) / 2, EdgeInfo.North);
    }

    /// <summary>A waterworks-style facing (0..3: east, south, west, north) turned the same way.</summary>
    public static int TurnFacing(int facing, int turns) => (facing + turns) & 3;

    /// <summary>The copy turned <paramref name="turns"/> quarter turns with its footprint's corner at <paramref name="origin"/> (its lowest level there).</summary>
    public static Laid Lay(BuildCopy copy, TilePos origin, int turns)
    {
        turns &= 3;
        int w = copy.Width, d = copy.Depth;
        TilePos At(int x, int y, int z)
        {
            var (tx, ty) = Turn(x, y, turns, w, d);
            return new TilePos(origin.X + tx, origin.Y + ty, origin.Z + z);
        }
        var edges = copy.Edges.Select(e =>
        {
            var (tx, ty, side) = TurnEdge(e.X, e.Y, e.Side, turns, w, d);
            return (new TilePos(origin.X + tx, origin.Y + ty, origin.Z + e.Z), side, e.Piece, e.Material);
        }).ToList();
        var cells = copy.Cells.Select(c => (At(c.X, c.Y, c.Z), c.Kind, c.Material)).ToList();
        var rooms = new List<LaidRoom>();
        foreach (var r in copy.Rooms)
        {
            var parts = new List<(CopyPart, TilePos, bool)>();
            foreach (var p in r.Parts)
            {
                if (PartOf(p.PartId) is not { } type) continue;
                var (pw, pd) = PartInfo.Footprint(type, PartInfo.ClampSize(type, p.Size));
                if (p.Rotated) (pw, pd) = (pd, pw);
                var (ax, ay) = Turn(p.X, p.Y, turns, w, d);
                var (bx, by) = Turn(p.X + pw - 1, p.Y + pd - 1, turns, w, d);
                parts.Add((p, new TilePos(origin.X + Math.Min(ax, bx), origin.Y + Math.Min(ay, by), origin.Z + p.Z), p.Rotated ^ ((turns & 1) == 1)));
            }
            rooms.Add(new LaidRoom(r.RoomTypeId, r.Cells.Select(c => At(c.X, c.Y, c.Z)).ToList(), parts));
        }
        return new Laid(edges, cells, rooms);
    }

    private static PartType? PartOf(string id) => Catalog.Parts.FirstOrDefault(p => p.Id == id);
    private static RoomType? RoomTypeOf(string id)
    {
        try { return Catalog.RoomType(id); }
        catch (KeyNotFoundException) { return null; }
    }

    // ---- Survey -----------------------------------------------------------------------------------------------

    /// <summary>
    /// Every cell in the laid copy's way (nothing is planned while any is): rock or earth, no ground to stand on (cells
    /// over an upper floor of the copy itself want open air instead), a tree, another colony's room, a different room,
    /// a station where the copy puts one, stairs or plans where it puts an upper floor or stair, an edge with no floor
    /// either side. Pieces already there (a wall shared with the building next door) are fine: they are skipped.
    /// </summary>
    public static List<(TilePos Cell, string Why)> Survey(ColonySim sim, int faction, Laid laid)
    {
        var world = sim.World;
        var conflicts = new List<(TilePos, string)>();
        var seen = new HashSet<TilePos>();
        void Add(TilePos c, string why) { if (seen.Add(c)) conflicts.Add((c, why)); }

        var overAir = new Dictionary<TilePos, CopyTile>(); // decks and stairs: they stand in open air
        foreach (var (c, kind, mat) in laid.Cells)
            if (kind is CopyTile.Deck or CopyTile.Stair) overAir[c] = kind;
        var roomOf = new Dictionary<TilePos, string>();
        var partCells = new HashSet<TilePos>();
        foreach (var r in laid.Rooms)
        {
            foreach (var c in r.Cells) roomOf[c] = r.RoomTypeId;
            foreach (var (p, origin, rotated) in r.Parts)
                if (PartOf(p.PartId) is { } type)
                    foreach (var c in Rooms.Footprint(type, origin, rotated, PartInfo.ClampSize(type, p.Size))) partCells.Add(c);
        }

        foreach (var c in laid.Footprint())
        {
            if (!world.InBounds(c) || c.Z <= 1 || c.Z >= world.Height - 1) { Add(c, "outside the world"); continue; }
            var tile = world.Get(c);
            if (overAir.TryGetValue(c, out var kind))
            {
                var plan = sim.Constructions.At(c);
                bool same = kind == CopyTile.Deck ? tile == TileType.Deck || plan?.Kind == StructureKind.Deck
                    : TileInfo.IsStair(tile) || plan?.Kind == StructureKind.Stair;
                if (same) continue;
                if (TileInfo.IsSolid(tile)) Add(c, "rock or earth in the way");
                else if (tile != TileType.Air) Add(c, "a floor or stairs in the way");
                else if (plan != null || sim.Constructions.IsOccupied?.Invoke(c) == true) Add(c, "a structure or plan in the way");
                else if (kind == CopyTile.Stair && !TileInfo.IsSolid(world.Get(c.Offset(0, 0, -1))) && !overAir.ContainsKey(c.Offset(0, 0, -1))
                         && !TileInfo.IsStair(world.Get(c.Offset(0, 0, -1)))) Add(c, "no ground under the stairs");
                else if (kind == CopyTile.Deck && TileInfo.IsSolid(world.Get(c.Offset(0, 0, -1)))) Add(c, "uneven ground (an upper floor would sit on it)");
                continue;
            }
            if (TileInfo.IsSolid(tile)) { Add(c, "uneven ground (rock or earth in the way)"); continue; }
            if (!Movement.IsStandable(world, c) && !overAir.ContainsKey(c)) { Add(c, "no ground to build on"); continue; }
            if (sim.Flora.TryGet(c, out var plant) && PlantInfo.IsTree(plant.Kind)) { Add(c, "a tree in the way (chop it first)"); continue; }
            if (roomOf.TryGetValue(c, out var typeId) && sim.Rooms.RoomAt(c) is { } room)
            {
                if (room.Faction != faction && sim.Factions.Count > 1) { Add(c, "another colony's room"); continue; }
                if (room.Type.Id != typeId) { Add(c, $"a {RoomInfo.Name(room.Type).ToLowerInvariant()} in the way"); continue; }
            }
            if (partCells.Contains(c) && sim.Rooms.PartAt(c) != null) { Add(c, "a station in the way"); continue; }
            if (partCells.Contains(c) && sim.Rooms.IsPartBlocked?.Invoke(c) == true) { Add(c, "a conveyor in the way"); continue; }
        }
        var foot = laid.Footprint();
        foreach (var (c, side, _, _) in laid.Edges)
        {
            if (!world.InBounds(c) || c.Z <= 1) { Add(c, "outside the world"); continue; }
            var other = side == EdgeInfo.East ? c.Offset(1, 0, 0) : c.Offset(0, 1, 0);
            if (!world.InBounds(other)) { Add(c, "at the edge of the world"); continue; }
            if (TileInfo.IsSolid(world.Get(c)) && TileInfo.IsSolid(world.Get(other))) { Add(c, "a wall in solid rock"); continue; }
            if (!foot.Contains(c) && !foot.Contains(other) && sim.Constructions.SiteOf(c, side) is null) Add(c, "a wall with no floor beside it");
        }
        return conflicts;
    }

    // ---- Placing ----------------------------------------------------------------------------------------------

    /// <summary>What a copy planned, counted by piece, and what it costs.</summary>
    public sealed record Placed(int Edges, int Floors, int Decks, int Stairs, int Roofs, int RoomCells, int Parts, int Orders,
        int RoomCellsWaiting, Dictionary<ItemType, int> Cost);

    /// <summary>
    /// Plans the laid copy for <paramref name="faction"/> (call once <see cref="Survey"/> finds nothing in the way): bottom
    /// up, stairs, floors and upper floors before the walls on them, then roofs, then the rooms over the floor that
    /// stands now, their stations as blueprints and each machine's orders. Room cells on an upper floor not built yet
    /// can't be marked out (a room is floor): they are counted in <see cref="Placed.RoomCellsWaiting"/>.
    /// </summary>
    public static Placed Place(ColonySim sim, Laid laid, int faction)
    {
        var bps = sim.Constructions;
        var cost = new Dictionary<ItemType, int>();
        int edges = 0, floors = 0, decks = 0, stairs = 0, roofs = 0, roomCells = 0, parts = 0, orders = 0, waiting = 0;
        void Count(BuildCost c) => cost[c.Material] = cost.GetValueOrDefault(c.Material) + c.Count;

        var levels = laid.Cells.Select(c => c.Cell.Z).Concat(laid.Edges.Select(e => e.Cell.Z)).Distinct().OrderBy(z => z).ToList();
        foreach (int z in levels)
        {
            foreach (var (c, kind, mat) in laid.Cells)
            {
                if (c.Z != z) continue;
                Blueprint? bp = kind switch
                {
                    CopyTile.Stair => TileInfo.IsStair((TileType)mat) ? bps.PlaceStair(c, (TileType)mat, faction) : null,
                    CopyTile.Deck => bps.PlaceDeck(c, mat, faction),
                    CopyTile.Floor => bps.PlaceCover(StructureKind.Floor, c, mat, faction),
                    _ => null,
                };
                if (bp is null) continue;
                Count(bp.Cost);
                if (kind == CopyTile.Stair) stairs++;
                else if (kind == CopyTile.Deck) decks++;
                else floors++;
            }
            // Doors and windows before walls, as the Auto-Structure tool does.
            foreach (bool openings in new[] { true, false })
                foreach (var (c, side, piece, mat) in laid.Edges)
                {
                    if (c.Z != z || (piece != StructureKind.EdgeWall) != openings) continue;
                    if (bps.PlaceEdge(piece, c, side, mat, faction) is { } bp) { edges++; Count(bp.Cost); }
                }
        }
        foreach (var (c, kind, mat) in laid.Cells)
            if (kind == CopyTile.Roof && bps.PlaceCover(StructureKind.Roof, c, mat, faction) is { } bp) { roofs++; Count(bp.Cost); }

        foreach (var r in laid.Rooms)
        {
            if (RoomTypeOf(r.RoomTypeId) is not { } type || type.IsSite) continue;
            int painted = sim.Rooms.PaintCells(type, r.Cells, faction);
            roomCells += painted;
            foreach (var c in r.Cells)
                if (sim.Rooms.RoomAt(c) is null) waiting++;
            foreach (var (p, origin, rotated) in r.Parts)
            {
                if (PartOf(p.PartId) is not { } partType) continue;
                if (sim.Rooms.RoomAt(origin) is not { } room || room.Faction != faction && sim.Factions.Count > 1) continue;
                if (sim.Rooms.Place(partType, origin, rotated, p.Size) is not { } part) continue;
                parts++;
                if (!part.Built) Count(part.Cost);
                if (part.Role != PartRole.Machine || p.Orders.Count == 0) continue;
                bool first = true;
                foreach (var o in p.Orders)
                {
                    if (partType.Recipes.FirstOrDefault(x => x.Output.Id == o.Item) is not { } recipe) continue;
                    if (first) sim.Rooms.SetRecipe(part, recipe);
                    else sim.Rooms.SetOrder(part, recipe, true);
                    first = false;
                    sim.Rooms.SetPriority(part, recipe, o.Priority);
                    sim.Rooms.SetLimit(part, recipe, o.Limit);
                    orders++;
                }
            }
        }
        return new Placed(edges, floors, decks, stairs, roofs, roomCells, parts, orders, waiting, cost);
    }
}
