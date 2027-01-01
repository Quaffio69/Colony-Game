using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Lore;

/// <summary>What holds a court: nobody, a council seat, or a noble title.</summary>
public enum RoleKind : byte { None, Seat, Title }

/// <summary>
/// A role a court is given to (docs/design/culture.md, Courts): a council seat (<see cref="Index"/> the seat) or a noble title
/// (<see cref="Index"/> the title's id). A court belongs to the role, never to the person: when its holder dies the court
/// waits for the next one the player names.
/// </summary>
public readonly record struct Role(RoleKind Kind, int Index)
{
    public static readonly Role None = new(RoleKind.None, -1);
    public static Role Of(Seat seat) => new(RoleKind.Seat, (int)seat);
    public static Role OfTitle(int title) => new(RoleKind.Title, title);
    public bool IsNone => Kind == RoleKind.None;
}

/// <summary>A piece of a court's furnishing set up in it (the throne, a table, rugs, hangings, lamps): consumed from its crates.</summary>
public sealed class CourtPiece
{
    public int Id { get; internal init; }
    public int Room { get; internal set; }
    public ItemType Item { get; internal init; }
    public FixtureRole Role { get; internal init; }
    public TilePos Cell { get; internal init; }
    public int Facing { get; internal init; }
    public float Height { get; internal init; }
    public int Tier => Item.Def.FixtureTier;
    /// <summary>The throne: the court's seat, counted twice.</summary>
    public bool Throne { get; internal init; }
    public Placement Placement => new(Role, Item, Tier, Cell, Facing, 0, 0, Height);
}

/// <summary>A court: a room zoned as one, the role it is given to, how it is furnished and the treasure it shows.</summary>
public sealed class Court
{
    public int Room { get; internal init; }
    public int Faction { get; internal set; }
    public Role Role { get; internal set; } = Role.None;
    /// <summary>The tier of furnishing haulers bring it (0: none).</summary>
    public int FurnishTier { get; internal set; } = 1;
    /// <summary>Treasure (jewellery, cut gems, regalia) it asks for, to keep on show.</summary>
    public int Treasure { get; internal set; }
    /// <summary>Its grandeur as last assessed (at each day's turn and whenever its pieces or rooms change; saved).</summary>
    public int Grandeur { get; internal set; }
    /// <summary>The treasure brought to it and kept on show (no crates: haulers carry it straight in; saved).</summary>
    public List<(ItemType Item, int Count)> Hoard { get; } = new();
    /// <summary>A cell of its room as last seen, where its hoard is dropped if the room stops being a court (saved).</summary>
    public TilePos Spot { get; internal set; }
    public int HoardOf(ItemType item) { foreach (var (i, n) in Hoard) if (i == item) return n; return 0; }
}

/// <summary>
/// Courts (docs/design/culture.md, Courts): the rooms the colony's councillors and nobles hold court in. Each is named per race
/// (an Audience Hall, a Bridge, a Pearl Grotto). The player gives a court to a role (<see cref="Commands.AssignCourt"/>), never
/// to a person; the role is then filled by whoever holds it. Its crates ask for furnishing of the tier set (a throne, a table,
/// rugs and hangings, lamps: set up in it once delivered) and treasure for show. Its <b>grandeur</b> (<see cref="Assess"/>):
/// its size, its fittings, what it is built of, its furnishing, statues standing in it, relics laid in it, paintings shown, and
/// its treasure. A councillor holds their seat fully only from a court of <see cref="Balance.CourtSeatGrandeur"/>; a noble's
/// sphere reaches only from a court as grand as their tier asks (<see cref="Balance.NobleGrandeur"/>).
/// </summary>
public sealed class Courts
{
    public const int Interval = 20;
    private readonly List<Court> _all = new();
    private readonly List<CourtPiece> _pieces = new();
    private int _nextPiece = 1, _roomsSeen = -1;
    /// <summary>Bumped on every change (views redraw, windows rebuild).</summary>
    public int Version { get; private set; }

    public IReadOnlyList<Court> All => _all;
    public IReadOnlyList<CourtPiece> Pieces => _pieces;
    public Court? Of(int room) => _all.Find(c => c.Room == room);
    public IEnumerable<Court> Of(ColonySim sim, int faction) => _all.Where(c => c.Faction == faction);
    public IEnumerable<CourtPiece> PiecesIn(int room) => _pieces.Where(p => p.Room == room);
    /// <summary>The court given to a role in a colony, or null.</summary>
    public Court? For(int faction, Role role)
    {
        if (role.IsNone) return null;
        foreach (var c in _all) if (c.Faction == faction && c.Role == role) return c;
        return null;
    }
    /// <summary>The grandeur of the court given to a role (-1: it has none).</summary>
    public int GrandeurFor(int faction, Role role) => For(faction, role)?.Grandeur ?? -1;

    /// <summary>The court a role's holder would see named: its room's name, or null.</summary>
    public string? NameFor(ColonySim sim, int faction, Role role) => For(faction, role) is { } c ? sim.Rooms.ById(c.Room)?.Name : null;

    // ---- Treasure -----------------------------------------------------------------------------------------------------

    /// <summary>What counts as treasure in a court's crates, and the grandeur each unit adds.</summary>
    private static (ItemType Item, int Worth)[]? _treasure;
    public static IReadOnlyList<(ItemType Item, int Worth)> TreasureKinds => _treasure ??= new (string, int)[]
        { ("regalia", 8), ("cut_ruby", 3), ("jewellery", 2), ("pearl_strand", 2), ("gold_ingot", 1), ("silver_ingot", 1) }
        .Where(t => Catalog.Items.Any(i => i.Id == t.Item1)).Select(t => (Catalog.Item(t.Item1), t.Item2)).ToArray();

    // ---- Settings and roles -------------------------------------------------------------------------------------------

    /// <summary>Gives a court to a role (taking that role from any other court of the colony), or takes its role away (<see cref="Role.None"/>).</summary>
    internal string Assign(ColonySim sim, Court court, Role role)
    {
        string where = sim.Rooms.ById(court.Room)?.Name ?? "The court";
        if (!role.IsNone)
            foreach (var other in _all)
                if (other != court && other.Faction == court.Faction && other.Role == role) other.Role = Role.None;
        court.Role = role;
        Version++;
        sim.Nobility.Changed(sim, court.Faction);
        return role.IsNone ? $"{where} is given to no one" : $"{where} is given to the {RoleName(sim, court.Faction, role)}";
    }

    /// <summary>A role's name in a colony's race ("the Steward", "the Thane"): a title by its tier.</summary>
    public static string RoleName(ColonySim sim, int faction, Role role)
    {
        int race = (uint)faction < (uint)sim.Factions.Count ? sim.Factions[faction].Race : 0;
        return role.Kind switch
        {
            RoleKind.Seat => Council.Def((Seat)role.Index).NameIn(race),
            RoleKind.Title => sim.Nobility.Title(role.Index) is { } t ? Nobility.TierName(t.Tier, race) : "noble",
            _ => "no one",
        };
    }

    internal void Set(ColonySim sim, Court court, int tier, int treasure)
    {
        court.FurnishTier = Math.Clamp(tier, 0, Balance.CourtFurnishMax);
        court.Treasure = Math.Clamp(treasure, 0, Balance.CourtTreasureMax);
        if (sim.Rooms.ById(court.Room) is { } room) Want(sim, court, room);
        Version++;
    }

    /// <summary>A role is gone (a title struck off): its court waits, given to no one.</summary>
    internal void RoleGone(int faction, Role role)
    {
        foreach (var c in _all)
            if (c.Faction == faction && c.Role == role) { c.Role = Role.None; Version++; }
    }

    // ---- The tick -----------------------------------------------------------------------------------------------------

    internal void Tick(ColonySim sim)
    {
        if (sim.Tick % Interval != 0) return;
        if (_roomsSeen != sim.Rooms.Version) Follow(sim);
        else if (sim.Tick % Balance.GrandeurAssessTicks == 0) foreach (var c in _all) Assess(sim, c); // floors laid, walls raised: seen within the hour
        foreach (var c in _all)
        {
            if (sim.Rooms.ById(c.Room) is not { } room) continue;
            if (Missing(c).Count > 0) SetUp(sim, c, room);
            if (room.Count(PartRole.Input) > 0) Absorb(sim, c, room);
        }
    }

    /// <summary>Treasure left in a court's crates (from before courts took none) joins its hoard, so the crates empty and go.</summary>
    private void Absorb(ColonySim sim, Court court, Room room)
    {
        bool changed = false;
        foreach (var crate in room.PartsWithRole(PartRole.Input).ToList())
        {
            if (!sim.Items.TryGet(crate.Cells[0], out var pile) || pile.Available <= 0) continue;
            var item = pile.Type;
            if (!TreasureKinds.Any(t => t.Item == item)) continue;
            int n = sim.Items.Consume(crate.Cells[0], pile.Available);
            if (n <= 0) continue;
            int at = court.Hoard.FindIndex(h => h.Item == item);
            if (at < 0) court.Hoard.Add((item, n));
            else court.Hoard[at] = (item, court.Hoard[at].Count + n);
            changed = true;
        }
        if (changed) { Version++; Assess(sim, court); }
    }

    /// <summary>At the day's turn: every court assessed again (statues carved, relics laid, treasure brought since).</summary>
    internal void Day(ColonySim sim, int faction)
    {
        foreach (var c in _all) if (c.Faction == faction) Assess(sim, c);
    }

    /// <summary>Follows the rooms: a court for each court room of a colony; pieces whose room is no longer a court dropped where
    /// they stood (as goods again); each court's crates told what to hold and its grandeur assessed.</summary>
    private void Follow(ColonySim sim)
    {
        var live = new List<Court>();
        foreach (var room in sim.Rooms.All)
        {
            if (!room.Type.IsCourt || (uint)room.Faction < (uint)sim.Factions.Count && sim.Factions[room.Faction].IsCiv) continue;
            var c = Of(room.Id) ?? new Court { Room = room.Id };
            if (c.Faction != room.Faction) { c.Faction = room.Faction; c.Role = Role.None; }
            c.Spot = room.Spot;
            live.Add(c);
        }
        bool changed = live.Count != _all.Count || live.Exists(c => !_all.Contains(c));
        var lost = _all.Where(c => !live.Contains(c)).ToList();
        foreach (var c in lost)
        {
            // Its treasure drops as goods where the court was.
            foreach (var (item, n) in c.Hoard) if (n > 0) sim.Items.Drop(sim.Items.Settle(c.Spot), item, n);
            c.Hoard.Clear();
        }
        foreach (var key in _pending.Keys.Where(k => !live.Exists(c => c.Room == k.Room)).ToList()) _pending.Remove(key);
        _all.Clear();
        _all.AddRange(live);
        for (int i = _pieces.Count - 1; i >= 0; i--)
        {
            var p = _pieces[i];
            if (sim.Rooms.RoomAt(p.Cell) is { Type.IsCourt: true } room && Of(room.Id) is not null)
            {
                if (p.Room != room.Id) { p.Room = room.Id; changed = true; }
                continue;
            }
            sim.Items.Drop(p.Cell, p.Item, 1);
            _pieces.RemoveAt(i);
            changed = true;
        }
        foreach (var c in _all)
            if (sim.Rooms.ById(c.Room) is { } room) Want(sim, c, room);
        foreach (var c in _all) Assess(sim, c);
        _roomsSeen = sim.Rooms.Version;
        if (changed) Version++;
        foreach (var c in lost) if (!c.Role.IsNone) sim.Nobility.Changed(sim, c.Faction);
    }

    /// <summary>The furnishing a court's tier asks for: a throne and a table (furniture), rugs or hangings (decor: one, and one
    /// more for every dozen cells, at most six) and lamps (one, and one more for every sixteen cells, at most four).</summary>
    public static List<(string Slot, int Tier, bool Throne)> Wanted(Court court, int cells)
    {
        var list = new List<(string, int, bool)>();
        int t = court.FurnishTier;
        if (t <= 0) return list;
        list.Add(("furniture", t, true));
        list.Add(("furniture", t, false));
        for (int i = Math.Min(6, 1 + cells / 12); i > 0; i--) list.Add(("decor", t, false));
        for (int i = Math.Min(4, 1 + cells / 16); i > 0; i--) list.Add(("lighting", t, false));
        return list;
    }

    /// <summary>The item a slot's piece of a tier is (the slot's best up to that tier; alternating among a tier's items).</summary>
    public static ItemType PieceItem(string slot, int tier, int n)
    {
        var all = Catalog.Fixtures[slot];
        int top = all.Max(i => i.Def.FixtureTier);
        int at = Math.Clamp(tier, 1, top);
        var of = all.Where(i => i.Def.FixtureTier == at).ToList();
        while (of.Count == 0 && at > 1) of = all.Where(i => i.Def.FixtureTier == --at).ToList();
        return of[n % of.Count];
    }

    /// <summary>What is still to set up: the wanted pieces not yet standing (a piece of a lower tier than asked still counts as standing).</summary>
    private List<(string Slot, int Tier, bool Throne)> Missing(Court court)
    {
        var room = _cellsOf.GetValueOrDefault(court.Room);
        var wanted = Wanted(court, room);
        var have = PiecesIn(court.Room).ToList();
        var missing = new List<(string, int, bool)>();
        foreach (var w in wanted)
        {
            int at = have.FindIndex(p => p.Item.Def.Fixture == w.Slot && p.Throne == w.Throne);
            if (at >= 0) have.RemoveAt(at);
            else missing.Add(w);
        }
        return missing;
    }

    private readonly Dictionary<int, int> _cellsOf = new(); // room id -> cell count (kept by Want)

    /// <summary>
    /// Keeps a court's room asking for no crates (a court takes none: haulers carry its pieces and treasure straight in, see
    /// <see cref="Demands"/>; a playtest found a court needing input crates odd). Older saves' crates still give up what they hold.
    /// </summary>
    private void Want(ColonySim sim, Court court, Room room, bool touch = true)
    {
        _cellsOf[room.Id] = room.CellSet.Count;
        if (room.HallWants.Count == 0) return;
        room.HallWants = [];
        if (touch) sim.Rooms.Touch();
    }

    /// <summary>All a court still asks for: the piece for each missing slot (its tier's item) and the treasure not yet brought.</summary>
    public List<(ItemType Item, int Count)> Wants(Court court)
    {
        var wants = new List<(ItemType Item, int Count)>();
        void Add(ItemType item, int k)
        {
            if (k <= 0) return;
            int at = wants.FindIndex(x => x.Item == item);
            if (at < 0) wants.Add((item, k));
            else wants[at] = (item, wants[at].Count + k);
        }
        int n = 0;
        foreach (var (slot, tier, _) in Missing(court)) Add(PieceItem(slot, tier, n++), 1);
        foreach (var (item, want) in TreasureWanted(court)) Add(item, want - court.HoardOf(item));
        return wants;
    }

    /// <summary>The treasure a court's setting asks for: half its worth as jewellery, a quarter cut gems, an eighth regalia (each at least one).</summary>
    public static List<(ItemType Item, int Count)> TreasureWanted(Court court)
    {
        var list = new List<(ItemType, int)>();
        if (court.Treasure <= 0) return list;
        void Add(string id, int share) { if (Catalog.Items.Any(i => i.Id == id)) list.Add((Catalog.Item(id), Math.Max(1, court.Treasure * share / 8))); }
        Add("jewellery", 4);
        Add("cut_ruby", 2);
        Add("regalia", 1);
        return list;
    }

    // ---- Deliveries (haulers: Colonist.TryFurnishCourt) ---------------------------------------------------------------

    private readonly Dictionary<(int Room, int Key), int> _pending = new(); // on its way (not saved: carriers start afresh on a load)

    /// <summary>What a promise is counted under: a piece by its kind (any rug serves a rug's slot), treasure by its item.</summary>
    private static int PendingKey(ItemType item) => item.Def.Fixture is not null ? -1 - Housing.SlotOf(item) : item.Index;

    /// <summary>What a colony's courts still want brought, less what haulers are already bringing: (court, item, count), courts in order.</summary>
    public List<(Court Court, ItemType Item, int Count)> Demands(ColonySim sim, int faction)
    {
        var list = new List<(Court, ItemType, int)>();
        var promised = new Dictionary<int, int>();
        foreach (var c in _all)
        {
            if (c.Faction != faction || sim.Rooms.ById(c.Room) is null) continue;
            promised.Clear();
            foreach (var (item, n) in Wants(c))
            {
                int key = PendingKey(item);
                if (!promised.TryGetValue(key, out int p)) p = _pending.GetValueOrDefault((c.Room, key));
                int covered = Math.Min(n, p);
                promised[key] = p - covered;
                if (n - covered > 0) list.Add((c, item, n - covered));
            }
        }
        return list;
    }

    /// <summary>Whether a pile of <paramref name="have"/> serves a court's want of <paramref name="want"/>: the same, or a piece of the same kind as fine or finer.</summary>
    public static bool Fits(ItemType want, ItemType have) =>
        have == want || want.Def.Fixture is { } slot && have.Def.Fixture == slot && have.Def.FixtureTier >= want.Def.FixtureTier;

    internal void Promise(int room, ItemType want, int n) => _pending[(room, PendingKey(want))] = _pending.GetValueOrDefault((room, PendingKey(want))) + n;
    internal void Unpromise(int room, ItemType want, int n)
    {
        var key = (room, PendingKey(want));
        int left = _pending.GetValueOrDefault(key) - n;
        if (left > 0) _pending[key] = left;
        else _pending.Remove(key);
    }

    /// <summary>A hauler brings <paramref name="count"/> of an item to a court: pieces set up where each kind stands, treasure kept
    /// on show. Returns how many it took (the rest the hauler drops).</summary>
    internal int Deliver(ColonySim sim, int roomId, ItemType item, int count)
    {
        if (Of(roomId) is not { } court || sim.Rooms.ById(roomId) is not { } room) return 0;
        int used = 0;
        if (item.Def.Fixture is not null)
        {
            foreach (var w in Missing(court))
            {
                if (used >= count) break;
                if (w.Slot != item.Def.Fixture) continue;
                if (Spot(sim, room, item, w.Throne) is not { } spot) break;
                _pieces.Add(new CourtPiece { Id = _nextPiece++, Room = room.Id, Item = item, Role = spot.Role, Cell = spot.Cell, Facing = spot.Facing, Height = spot.Height, Throne = w.Throne });
                used++;
            }
        }
        else
            foreach (var (t, want) in TreasureWanted(court))
                if (t == item)
                {
                    int take = Math.Min(count, Math.Max(0, want - court.HoardOf(item)));
                    if (take == 0) break;
                    int at = court.Hoard.FindIndex(h => h.Item == item);
                    if (at < 0) court.Hoard.Add((item, take));
                    else court.Hoard[at] = (item, court.Hoard[at].Count + take);
                    used = take;
                    break;
                }
        if (used == 0) return 0;
        Version++;
        Assess(sim, court);
        return used;
    }

    /// <summary>Sets up the pieces delivered to a court's crates, each where its kind stands (the throne against a wall facing in,
    /// the table before it, lamps and statues in corners, hangings on walls, rugs on open floor).</summary>
    private void SetUp(ColonySim sim, Court court, Room room)
    {
        bool changed = false;
        foreach (var w in Missing(court))
        {
            ItemType? found = null;
            TilePos crateCell = default;
            foreach (var crate in room.PartsWithRole(PartRole.Input))
                if (sim.Items.TryGet(crate.Cells[0], out var pile) && pile.Available > 0 && pile.Type.Def.Fixture == w.Slot && pile.Type.Def.FixtureTier >= Math.Min(w.Tier, 1))
                {
                    found = pile.Type;
                    crateCell = crate.Cells[0];
                    break;
                }
            if (found is not { } item) continue;
            if (Spot(sim, room, item, w.Throne) is not { } spot) break;
            if (sim.Items.Consume(crateCell, 1) != 1) continue;
            _pieces.Add(new CourtPiece { Id = _nextPiece++, Room = room.Id, Item = item, Role = spot.Role, Cell = spot.Cell, Facing = spot.Facing, Height = spot.Height, Throne = w.Throne });
            changed = true;
        }
        if (!changed) return;
        Version++;
        Want(sim, court, room);
        Assess(sim, court);
    }

    private static readonly (int Dx, int Dy)[] Dirs = [(1, 0), (-1, 0), (0, 1), (0, -1)];
    private static int Opposite(int d) => d ^ 1;

    /// <summary>Where a piece goes, or null (no room left). Deterministic: cells in sorted order.</summary>
    private (TilePos Cell, int Facing, FixtureRole Role, float Height)? Spot(ColonySim sim, Room room, ItemType item, bool throne)
    {
        var cells = room.CellSet.Where(c => sim.World.Get(c) == TileType.Air && Movement.IsStandable(sim.World, c))
            .OrderBy(c => c.Z).ThenBy(c => c.Y).ThenBy(c => c.X).ToList();
        if (cells.Count == 0) return null;
        var pieces = PiecesIn(room.Id).ToList();
        bool Standing(TilePos c) => pieces.Exists(p => p.Cell == c && p.Role is FixtureRole.Chair or FixtureRole.Table or FixtureRole.FloorLamp or FixtureRole.Statue);
        bool Free(TilePos c) => !Standing(c) && sim.Rooms.PartAt(c) is null && sim.Statues.At(c) is null && sim.Constructions.At(c) is null;
        bool Out(TilePos c, int d) => !room.CellSet.Contains(c.Offset(Dirs[d].Dx, Dirs[d].Dy, 0));
        int Walls(TilePos c) { int n = 0; for (int d = 0; d < 4; d++) if (Out(c, d)) n++; return n; }
        double cx = cells.Average(c => c.X), cy = cells.Average(c => c.Y);
        double Centre(TilePos c) => Math.Abs(c.X - cx) + Math.Abs(c.Y - cy);
        string place = item.Def.Place ?? "wall";
        if (throne)
        {
            // Against the middle of a wall, facing in.
            foreach (var c in cells.Where(c => Free(c) && Walls(c) == 1).OrderBy(Centre).ThenBy(c => c.Y).ThenBy(c => c.X))
                for (int d = 0; d < 4; d++)
                    if (Out(c, d) && room.CellSet.Contains(c.Offset(-Dirs[d].Dx, -Dirs[d].Dy, 0))) return (c, Opposite(d), FixtureRole.Chair, 0);
            return cells.FirstOrDefault(Free) is var any && Free(any) ? (any, 0, FixtureRole.Chair, 0) : null;
        }
        if (item.Def.Fixture == "furniture")
        {
            // The table: two cells before the throne, else the free cell nearest the middle.
            if (pieces.Find(p => p.Throne) is { } th)
            {
                var ahead = th.Cell.Offset(Dirs[th.Facing].Dx * 2, Dirs[th.Facing].Dy * 2, 0);
                if (room.CellSet.Contains(ahead) && Free(ahead)) return (ahead, th.Facing, FixtureRole.Table, 0);
            }
            return cells.Where(Free).OrderBy(Centre).Select(c => ((TilePos, int, FixtureRole, float)?)(c, 0, FixtureRole.Table, 0f)).FirstOrDefault();
        }
        if (item.Def.Fixture == "lighting" && place == "table" && pieces.Find(p => p.Role == FixtureRole.Table) is { } table
            && !pieces.Exists(p => p.Cell == table.Cell && p.Role == FixtureRole.TableLamp))
            return (table.Cell, 0, FixtureRole.TableLamp, 0.47f);
        if (place is "floor" or "corner" && item.Def.Fixture == "lighting" || place == "corner")
        {
            var role = item.Def.Fixture == "lighting" ? FixtureRole.FloorLamp : FixtureRole.Statue;
            foreach (var c in cells.Where(c => Free(c) && Walls(c) >= 1).OrderByDescending(Walls).ThenByDescending(Centre))
            {
                int facing = Enumerable.Range(0, 4).FirstOrDefault(d => !Out(c, d) && Out(c, Opposite(d)));
                return (c, facing, role, 0);
            }
        }
        if (place == "floor")
        {
            // Rugs on open floor away from the walls, nearest the middle, one a cell.
            foreach (var c in cells.Where(c => !pieces.Exists(p => p.Cell == c && p.Role == FixtureRole.Rug) && !Standing(c)).OrderBy(Centre).ThenBy(c => c.Y).ThenBy(c => c.X))
                return (c, (c.X + c.Y) % 2 == 0 ? 0 : 2, FixtureRole.Rug, 0);
            return null;
        }
        // On a wall: hangings and wall lamps, one of each a wall face.
        var hung = item.Def.Fixture == "lighting" ? FixtureRole.WallLamp : FixtureRole.WallHanging;
        foreach (var c in cells.OrderByDescending(Centre).ThenBy(c => c.Y).ThenBy(c => c.X))
            for (int d = 0; d < 4; d++)
                if (Out(c, d) && !pieces.Exists(p => p.Cell == c && p.Facing == Opposite(d) && p.Role is FixtureRole.WallHanging or FixtureRole.WallLamp))
                    return (c, Opposite(d), hung, hung == FixtureRole.WallLamp ? 0.78f : 0.55f);
        return null;
    }

    // ---- Dev ----------------------------------------------------------------------------------------------------------

    /// <summary>Dev (<c>--courts</c>): two courts zoned on open floor near the colony's champions and furnished at once, one given
    /// to the Steward and one, with treasure, to the highest noble title (run after <see cref="Nobility.StageDemo"/>). Returns what it did.</summary>
    public string StageDemo(ColonySim sim, int faction)
    {
        var at = sim.Colonists.Where(c => c.Faction == faction).OrderBy(c => c.Id).FirstOrDefault()?.Position;
        if (at is not { } home) return "no champions to build near";
        int made = 0;
        var roles = new List<Role> { Role.Of(Seat.Steward) };
        if (sim.Nobility.Of(faction).Where(t => t.Held).OrderByDescending(t => t.Tier).ThenBy(t => t.Id).FirstOrDefault() is { } top) roles.Insert(0, Role.OfTitle(top.Id));
        foreach (var role in roles)
        {
            if (FreeBox(sim, home, 9, 7) is not { } box) break;
            if (sim.Rooms.Paint(Catalog.Court, box.Lo, box.Hi, faction) <= 0) break;
            Follow(sim);
            if (sim.Rooms.RoomAt(box.Lo) is not { Type.IsCourt: true } room || Of(room.Id) is not { } court) break;
            court.FurnishTier = role.Kind == RoleKind.Title ? 3 : 2;
            int n = 0;
            foreach (var (slot, tier, throne) in Missing(court))
            {
                var item = PieceItem(slot, tier, n++);
                if (Spot(sim, room, item, throne) is not { } spot) continue;
                _pieces.Add(new CourtPiece { Id = _nextPiece++, Room = room.Id, Item = item, Role = spot.Role, Cell = spot.Cell, Facing = spot.Facing, Height = spot.Height, Throne = throne });
            }
            if (role.Kind == RoleKind.Title) court.Treasure = 40;
            Assign(sim, court, role);
            Want(sim, court, room);
            Assess(sim, court);
            made++;
        }
        Version++;
        sim.Nobility.Changed(sim, faction);
        return $"{made} court(s) zoned and furnished";
    }

    /// <summary>A w × h box of open, standable floor at a cell's level, in no room, nearest it (searched in rings).</summary>
    private static (TilePos Lo, TilePos Hi)? FreeBox(ColonySim sim, TilePos near, int w, int h)
    {
        bool Ok(int x0, int y0)
        {
            for (int y = y0; y < y0 + h; y++)
            for (int x = x0; x < x0 + w; x++)
            {
                var c = new TilePos(x, y, near.Z);
                if (!sim.World.InBounds(c.X, c.Y, c.Z) || sim.World.Get(c) != TileType.Air || !Movement.IsStandable(sim.World, c)) return false;
                if (sim.Rooms.RoomAt(c) is not null || sim.Rooms.PartAt(c) is not null || sim.Constructions.At(c) is not null || sim.Statues.At(c) is not null) return false;
            }
            return true;
        }
        for (int r = 3; r < 60; r++)
            for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                int x0 = near.X + dx, y0 = near.Y + dy;
                if (Ok(x0, y0)) return (new TilePos(x0, y0, near.Z), new TilePos(x0 + w - 1, y0 + h - 1, near.Z));
            }
        return null;
    }

    // ---- Grandeur -----------------------------------------------------------------------------------------------------

    /// <summary>What a court's grandeur is made of, in the order its card lists it.</summary>
    public readonly record struct Parts(int Size, int Fittings, int Materials, int Furnishing, int Statues, int Relics, int Works, int Treasure)
    {
        public int Total => Size + Fittings + Materials + Furnishing + Statues + Relics + Works + Treasure;
    }

    /// <summary>A court's grandeur, part by part: its size (cells / 2), fittings (auxiliary parts, 4 a size), what it is built of
    /// (laid floors and walls, as a monument's), its furnishing (<see cref="Balance.CourtPieceGrandeur"/> a tier, the throne twice),
    /// statues standing in it (by size and stuff, a gem garnish, quality), relics laid in it, paintings shown, and the treasure in
    /// its crates.</summary>
    public Parts PartsOf(ColonySim sim, Court court)
    {
        if (sim.Rooms.ById(court.Room) is not { } room) return default;
        var (size, decor, materials, _) = Folk.GrandeurParts(sim, room);
        int furnishing = 0;
        foreach (var p in PiecesIn(room.Id)) furnishing += Balance.CourtPieceGrandeur * p.Tier * (p.Throne ? 2 : 1);
        int statues = 0;
        foreach (var c in room.CellSet)
            if (sim.Statues.At(c) is { } s && s.Cell == c) statues += StatueGrandeur(s);
        int treasure = 0;
        var kinds = TreasureKinds;
        foreach (var crate in room.PartsWithRole(PartRole.Input))
            if (sim.Items.TryGet(crate.Cells[0], out var pile))
                foreach (var (item, worth) in kinds)
                    if (pile.Type == item) treasure += worth * pile.Count;
        foreach (var (item, n) in court.Hoard)
            foreach (var (t, worth) in kinds)
                if (t == item) treasure += worth * n;
        return new Parts(size, decor, materials, furnishing, statues, sim.Relics.GrandeurOf(room), sim.Works.GrandeurOf(room), treasure);
    }

    /// <summary>A statue's grandeur in a court: by size, its stuff (metal more, gem most), a gem garnish, and its carver's quality.</summary>
    public static int StatueGrandeur(Statue s)
    {
        var d = s.Design;
        int g = d.Size == StatueSize.Grand ? Balance.StatueGrandeurGrand : Balance.StatueGrandeurSmall;
        var cls = Statues.Material(d.Material).Class;
        if (cls == StatueClass.Metal) g += Balance.StatueGrandeurMetal;
        if (cls == StatueClass.Gem) g += Balance.StatueGrandeurGem;
        if (d.Gem >= 0) g += Balance.StatueGrandeurGarnish;
        return g + d.Quality * 2;
    }

    /// <summary>Assesses a court's grandeur again; tells the nobility when it moved (a sphere may open, close or widen).</summary>
    internal void Assess(ColonySim sim, Court court)
    {
        int g = PartsOf(sim, court).Total;
        if (g == court.Grandeur) return;
        court.Grandeur = g;
        Version++;
        if (!court.Role.IsNone) sim.Nobility.Changed(sim, court.Faction);
    }

    // ---- Snapshot -----------------------------------------------------------------------------------------------------

    internal void Settle() { _roomsSeen = -1; _pending.Clear(); }

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_nextPiece);
        w.Write(_all.Count);
        foreach (var c in _all)
        {
            w.Write(c.Room); w.Write(c.Faction); w.Write((byte)c.Role.Kind); w.Write(c.Role.Index);
            w.Write((byte)c.FurnishTier); w.Write(c.Treasure); w.Write(c.Grandeur);
            Net.SnapIO.Write(w, c.Spot); w.Write(c.Hoard.Count); // version 82: the hoard
            foreach (var (item, n) in c.Hoard) { w.Write(item.Index); w.Write(n); }
        }
        w.Write(_pieces.Count);
        foreach (var p in _pieces)
        {
            w.Write(p.Id); w.Write(p.Room); w.Write(p.Item.Index); w.Write((byte)p.Role); Net.SnapIO.Write(w, p.Cell);
            w.Write((byte)p.Facing); w.Write(p.Height); w.Write(p.Throne);
        }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _all.Clear();
        _pieces.Clear();
        _cellsOf.Clear();
        _nextPiece = r.ReadInt32();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var c = new Court { Room = r.ReadInt32() };
            c.Faction = r.ReadInt32();
            c.Role = new Role((RoleKind)r.ReadByte(), r.ReadInt32());
            c.FurnishTier = r.ReadByte(); c.Treasure = r.ReadInt32(); c.Grandeur = r.ReadInt32();
            if (!Net.SnapIO.Before(82))
            {
                c.Spot = Net.SnapIO.ReadPos(r);
                for (int k = r.ReadInt32(); k > 0; k--) c.Hoard.Add((new ItemType(r.ReadUInt16()), r.ReadInt32()));
            }
            _all.Add(c);
        }
        for (int n = r.ReadInt32(); n > 0; n--)
            _pieces.Add(new CourtPiece
            {
                Id = r.ReadInt32(), Room = r.ReadInt32(), Item = new ItemType(r.ReadUInt16()), Role = (FixtureRole)r.ReadByte(), Cell = Net.SnapIO.ReadPos(r),
                Facing = r.ReadByte(), Height = r.ReadSingle(), Throne = r.ReadBoolean(),
            });
        _roomsSeen = -1;
        Version++;
    }

    /// <summary>After loading: each court's crates told again what to hold (worked out from its settings and pieces).</summary>
    internal void Loaded(ColonySim sim)
    {
        foreach (var c in _all)
            if (sim.Rooms.ById(c.Room) is { } room) Want(sim, c, room, touch: false);
    }

    internal long Hash()
    {
        long h = _nextPiece;
        foreach (var c in _all) h = h * 1000003 + c.Room * 31 + (long)c.Role.Kind * 7 + c.Role.Index * 131L + c.FurnishTier * 3 + c.Treasure * 17L + c.Grandeur * 5L;
        foreach (var c in _all) foreach (var (item, n) in c.Hoard) h = h * 31 + item.Index * 7 + n;
        foreach (var p in _pieces) h = h * 1000003 + p.Id * 17 + p.Cell.X * 5 + p.Cell.Y * 3 + p.Cell.Z + p.Room * 11 + p.Item.Index * 7;
        return h;
    }
}
