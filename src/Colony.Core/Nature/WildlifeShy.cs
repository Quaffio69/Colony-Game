using Colony.Core.Industry;
using Colony.Core.World;

namespace Colony.Core.Nature;

/// <summary>
/// Wild animals keep away from what people build (docs/design/wildlife.md, Keeping clear of buildings): roaming groups don't
/// walk within <see cref="Balance.WildShy"/> of a building, and animals out grazing and wandering pick their ways and ranges
/// outside it. Raiders on a scent, hunters on a chase, fleeing and fighting animals go where they must.
/// <para>
/// What counts as built: any room (a workshop, a home, a hall, of any colony or civilization) and any thin wall, door, window,
/// floor or roof. Kept as a coarse map of 8x8 columns, made again only when the rooms, the walls or the floors and roofs
/// change (their version counters), and only when asked: a pure function of the world, so it needs no saving.
/// </para>
/// </summary>
public sealed partial class Wildlife
{
    private const int BuiltShift = 3;
    private bool[] _builtRooms = [], _builtWorld = [], _built = [];
    private int _builtW, _builtD;
    private long _builtEdgeRev = -1, _builtCoverRev = -1;
    private int _builtRoomsVer = -1;
    private Rooms? _builtRoomsOf;

    /// <summary>The coarse map of built columns, brought up to date with the world if anything was built or taken down.</summary>
    private void EnsureBuilt(ColonySim sim)
    {
        var w = sim.World;
        int bw = (w.Width >> BuiltShift) + 1, bd = (w.Depth >> BuiltShift) + 1;
        bool resized = bw != _builtW || bd != _builtD;
        if (resized)
        {
            (_builtW, _builtD) = (bw, bd);
            _builtRooms = new bool[bw * bd];
            _builtWorld = new bool[bw * bd];
            _built = new bool[bw * bd];
            _builtEdgeRev = _builtCoverRev = -1;
            _builtRoomsVer = -1;
        }
        bool changed = false;
        if (w.EdgeRevision != _builtEdgeRev || w.CoverRevision != _builtCoverRev)
        {
            (_builtEdgeRev, _builtCoverRev) = (w.EdgeRevision, w.CoverRevision);
            Array.Clear(_builtWorld);
            if (w.HasEdges || w.HasCovers)
                foreach (var chunk in w.Chunks)
                {
                    if (chunk.EdgeCells == 0 && chunk.CoverCells == 0) continue;
                    var o = chunk.Origin;
                    for (int y = o.Y; y < o.Y + Chunk.Size && y < w.Depth; y += 1 << BuiltShift)
                    for (int x = o.X; x < o.X + Chunk.Size && x < w.Width; x += 1 << BuiltShift)
                        _builtWorld[(y >> BuiltShift) * bw + (x >> BuiltShift)] = true;
                }
            changed = true;
        }
        if (sim.Rooms.Version != _builtRoomsVer || !ReferenceEquals(sim.Rooms, _builtRoomsOf))
        {
            (_builtRoomsVer, _builtRoomsOf) = (sim.Rooms.Version, sim.Rooms);
            Array.Clear(_builtRooms);
            foreach (var room in sim.Rooms.All)
                foreach (var c in room.Cells) // (order is no matter: each marks its column)
                    _builtRooms[(c.Y >> BuiltShift) * bw + (c.X >> BuiltShift)] = true;
            changed = true;
        }
        if (!changed) return;
        for (int i = 0; i < _built.Length; i++) _built[i] = _builtRooms[i] || _builtWorld[i];
    }

    /// <summary>Whether a column is within <see cref="Balance.WildShy"/> of something built (by the 8x8 columns: within that
    /// and up to 7 more).</summary>
    internal bool NearBuilt(ColonySim sim, int x, int y)
    {
        EnsureBuilt(sim);
        int r = Balance.WildShy;
        int bx0 = Math.Max(0, (x - r) >> BuiltShift), bx1 = Math.Min(_builtW - 1, (x + r) >> BuiltShift);
        int by0 = Math.Max(0, (y - r) >> BuiltShift), by1 = Math.Min(_builtD - 1, (y + r) >> BuiltShift);
        for (int by = by0; by <= by1; by++)
        for (int bx = bx0; bx <= bx1; bx++)
            if (_built[by * _builtW + bx]) return true;
        return false;
    }

    /// <summary>The way away from what is built near a column (the sum of the ways from each built column within the shy range
    /// and a little more), or (0, 0) if nothing is.</summary>
    private (float X, float Y) AwayFromBuilt(ColonySim sim, int x, int y)
    {
        EnsureBuilt(sim);
        int r = Balance.WildShy + 8;
        int bx0 = Math.Max(0, (x - r) >> BuiltShift), bx1 = Math.Min(_builtW - 1, (x + r) >> BuiltShift);
        int by0 = Math.Max(0, (y - r) >> BuiltShift), by1 = Math.Min(_builtD - 1, (y + r) >> BuiltShift);
        float ax = 0, ay = 0;
        for (int by = by0; by <= by1; by++)
        for (int bx = bx0; bx <= bx1; bx++)
        {
            if (!_built[by * _builtW + bx]) continue;
            float dx = x - ((bx << BuiltShift) + 4), dy = y - ((by << BuiltShift) + 4);
            float len = MathF.Max(1f, MathF.Sqrt(dx * dx + dy * dy));
            ax += dx / len;
            ay += dy / len;
        }
        float n = MathF.Sqrt(ax * ax + ay * ay);
        return n < 1e-3f ? (0, 0) : (ax / n, ay / n);
    }

    /// <summary>An animal at ease (grazing, wandering, resting, feeding; not raiding, fleeing, hunting or fighting): it keeps clear
    /// of buildings.</summary>
    private static bool AtEase(Animal a) => a.Mode is AnimalMode.Graze or AnimalMode.Wander or AnimalMode.Rest or AnimalMode.Feed or AnimalMode.Warn;

    /// <summary>
    /// Whether a step goes into a building or through a door: a station's or a machine's cell, a rack, a water wheel or pump, or
    /// a door on the way; into a room (a workshop, a home, a hall) from outside one. Only an animal besetting people (a raider,
    /// or one fighting a person) goes in; an animal already inside may walk out.
    /// </summary>
    private static bool IntoBuilding(ColonySim sim, Animal a, TilePos to)
    {
        if (a.Mode == AnimalMode.Raid || a.Mode == AnimalMode.Fight && !a.TargetIsAnimal) return false;
        var rooms = sim.Rooms;
        if (rooms.PartAt(to) is not null || sim.Stockpiles.Racks.ContainsKey(to) || sim.Waterworks.Occupied(to)) return true;
        if (DoorBetween(sim.World, a.Position, to)) return true;
        return rooms.RoomAt(to) is not null && rooms.RoomAt(a.Position) is null;
    }

    /// <summary>A door on the way between two neighbouring cells (at the upper level of a climb; either side of a diagonal).</summary>
    internal static bool DoorBetween(VoxelWorld w, TilePos from, TilePos to)
    {
        if (!w.HasEdges) return false;
        int dx = to.X - from.X, dy = to.Y - from.Y;
        if (Math.Abs(dx) > 1 || Math.Abs(dy) > 1 || dx == 0 && dy == 0) return false;
        int z = Math.Max(from.Z, to.Z);
        var a = new TilePos(from.X, from.Y, z);
        var b = new TilePos(to.X, to.Y, z);
        if (dx == 0 || dy == 0) return IsDoor(w.EdgeBetween(a, b));
        var side1 = new TilePos(from.X + dx, from.Y, z);
        var side2 = new TilePos(from.X, from.Y + dy, z);
        return IsDoor(w.EdgeBetween(a, side1)) || IsDoor(w.EdgeBetween(side1, b)) || IsDoor(w.EdgeBetween(a, side2)) || IsDoor(w.EdgeBetween(side2, b));
    }

    private static bool IsDoor(byte info) => info != 0 && EdgeInfo.Kind(info) == EdgeKind.Door;

    /// <summary>A place for an animal at ease to make for, away from buildings: <paramref name="goal"/> if it is clear of them,
    /// else a spot out the far side (from where it is, away from what is built), or where it is.</summary>
    private TilePos ShyGoal(ColonySim sim, Animal a, TilePos goal)
    {
        if (a.Kind.Realm != AnimalRealm.Surface || a.Kind.IsAquatic) return goal;
        if (!NearBuilt(sim, goal.X, goal.Y)) return goal;
        var (ax, ay) = AwayFromBuilt(sim, goal.X, goal.Y);
        if (ax == 0 && ay == 0) (ax, ay) = AwayFromBuilt(sim, a.Position.X, a.Position.Y);
        if (ax == 0 && ay == 0) return a.Position;
        var w = sim.World;
        // Out past the shy ground, from the nearer of where it is and where it meant to go.
        var start = NearBuilt(sim, a.Position.X, a.Position.Y) ? a.Position : goal;
        for (int reach = Balance.WildShy + 8; reach <= Balance.WildShy * 3; reach += 8)
        {
            int x = start.X + (int)MathF.Round(ax * reach), y = start.Y + (int)MathF.Round(ay * reach);
            if (!w.InBounds(x, y, 0)) break;
            if (NearBuilt(sim, x, y)) continue;
            int g = w.GroundLevel(x, y);
            if (g < 0) break;
            return Around(sim, new TilePos(x, y, g + 1), 2, a.Id, a.Kind);
        }
        return NearBuilt(sim, a.Position.X, a.Position.Y) ? goal : a.Position; // (hemmed in: as it was)
    }

    /// <summary>Whether a roaming group keeps clear of buildings and the colonies' people here (not one on a scent).</summary>
    private bool RoamerShuns(ColonySim sim, Roamer r, int x, int y) =>
        r.Drawn < 0 && (NearBuilt(sim, x, y) || NearPeople(x, y, Balance.RoamOutMin));

    /// <summary>Some colony's people within a range of a column (the presence cells' bounds first).</summary>
    private bool NearPeople(int x, int y, int range)
    {
        if (x < _pMinX - range - 4 || x > _pMaxX + range + 4 || y < _pMinY - range - 4 || y > _pMaxY + range + 4) return false;
        return NearestPresence(x, y) < range;
    }
}
