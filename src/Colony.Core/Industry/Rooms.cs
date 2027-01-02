using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Industry;

/// <summary>A placed room part (machine, auxiliary or crate) covering one or more cells of a room's floor.</summary>
public sealed class Part
{
    public required int Id { get; init; }
    public required PartType Type { get; init; }
    /// <summary>1..<see cref="PartInfo.Sizes"/>: bigger machines batch more, bigger tools cover more.</summary>
    public int Size { get; init; } = 1;
    public required TilePos Origin { get; init; }
    public required bool Rotated { get; init; }
    public required TilePos[] Cells { get; init; }
    public Room Room { get; internal set; } = null!;
    public PartRole Role => PartInfo.Role(Type);
    public string Name => PartInfo.Name(Type, Size);
    /// <summary>
    /// What this machine is making, or makes next: one of its <see cref="Orders"/> (null for other parts). Each batch it
    /// starts picks its order afresh (<see cref="Rooms.Rotation"/>). Set directly, a recipe not among its orders becomes
    /// its only order.
    /// </summary>
    public Recipe? Recipe
    {
        get => _recipe;
        internal set
        {
            _recipe = value;
            if (value != null && OrderList.Find(o => o.Recipe == value) is null)
            {
                OrderList.Clear();
                OrderList.Add(new RecipeOrder(value));
            }
        }
    }
    private Recipe? _recipe;
    /// <summary>The recipes it makes, splitting its batches between them by priority (a player asked to make several
    /// things at one bench). Never empty for a machine.</summary>
    public IReadOnlyList<RecipeOrder> Orders => OrderList;
    internal readonly List<RecipeOrder> OrderList = new();
    public RecipeOrder? OrderOf(Recipe recipe) => OrderList.Find(o => o.Recipe == recipe);
    /// <summary>Makes one of its orders the recipe it is on (the order set stays).</summary>
    internal void Choose(RecipeOrder order) => _recipe = order.Recipe;
    /// <summary>The stock limit of the order it is on (see <see cref="RecipeOrder.Limit"/>).</summary>
    public int Limit => _recipe is { } r ? OrderOf(r)?.Limit ?? 0 : 0;
    /// <summary>One full batch at this machine: its recipe scaled by the machine's size.</summary>
    public Batch Batch => PartInfo.MachineBatchOf(Type, Size, Recipe ?? throw new InvalidOperationException($"{Name} is not a machine"));

    /// <summary>Colonist operating this machine (-1 = free).</summary>
    public int ClaimedBy { get; internal set; } = -1;
    /// <summary>A worker is processing at this machine right now (for animation and status).</summary>
    public bool Working { get; internal set; }
    /// <summary>Set once the part is removed, so anyone holding a reference notices.</summary>
    public bool Removed { get; internal set; }
    /// <summary>A crate the workshop placed itself (<see cref="Rooms.KeepCrates"/>): taken away again, while empty, once no
    /// machine wants it.</summary>
    public bool Auto { get; internal set; }

    /// <summary>False while it is a blueprint: it does nothing until its materials arrive and a builder puts it up.</summary>
    public bool Built { get; internal set; }
    /// <summary>Colonist building this blueprint (-1 = nobody).</summary>
    public int BuilderId { get; internal set; } = -1;
    public BuildCost Cost => PartInfo.Cost(Type, Size);

    // ---- Guild work (see Agents.Guilds) ----
    /// <summary>Ticks left on the batch a guild crew is working here (0: none). It finishes even if the charter ends.</summary>
    public int GuildLeft { get; internal set; }
    /// <summary>The guild batch's recipe and units (a recipe change lets work in progress finish as planned), and its output crate.</summary>
    internal Recipe? GuildRecipe;
    internal int GuildUnits;
    internal TilePos GuildOut;
    /// <summary>A guild crew of folk is assigned to it (derived each tick from the halls; for status and views).</summary>
    public bool GuildStaffed { get; internal set; }
    /// <summary>Whether a guild works this machine: its room is chartered and it makes goods.</summary>
    public bool GuildRun => Room.Chartered && OrderList.Exists(o => o.Recipe.Kind == Items.ItemKind.Good);
    /// <summary>The schooling its orders ask, the most of them (a guild crew must be able to work every one).</summary>
    public int Education { get { int e = 0; foreach (var o in OrderList) e = Math.Max(e, o.Recipe.Education); return e; } }
}

/// <summary>
/// One recipe a machine makes, with how big a share of its batches it gets (<see cref="Priority"/>, 1..10, 5 at first)
/// and its stock limit. Batches go round the orders by smooth weighted round robin (<see cref="Credit"/>), so a 10
/// beside a 5 gets two batches in three; an order that can't start (no inputs, stocked up) waits without losing its turn.
/// </summary>
public sealed class RecipeOrder(Recipe recipe)
{
    public const int MinPriority = 1, MaxPriority = 10, DefaultPriority = 5;
    public Recipe Recipe { get; } = recipe;
    public int Priority { get; internal set; } = DefaultPriority;
    /// <summary>Stock limit: no batch of it starts while the colony holds this many of its product (0: no limit).
    /// Without one, stations ran forever (a playtest ended with 42 tableware nobody needed, and a writing desk ate the
    /// paper the lectern wanted).</summary>
    public int Limit { get; internal set; } = recipe.Output.Def.Keep;
    /// <summary>Its standing in the round robin (see <see cref="Rooms.Rotation"/>).</summary>
    internal int Credit;
}

/// <summary>
/// A factory room: a contiguous set of floor cells (connected by moves a worker could make within the room,
/// so it can span several levels joined by stairs) plus the parts placed on it.
/// </summary>
public sealed class Room
{
    internal readonly HashSet<TilePos> CellSet = new();
    internal readonly List<Part> PartList = new();

    public required int Id { get; init; }
    /// <summary>The colony that owns it: only its colonists work, live or store goods here.</summary>
    public int Faction { get; internal set; }
    public required RoomType Type { get; init; }
    public IReadOnlyCollection<TilePos> Cells => CellSet;
    public IReadOnlyList<Part> Parts => PartList;
    /// <summary>A cell to point at when telling of it (its first part, else its lowest corner cell): where news of it happened.</summary>
    public TilePos Spot => PartList.Count > 0 ? PartList[0].Origin
        : CellSet.Count == 0 ? default : CellSet.OrderBy(c => c.Z).ThenBy(c => c.Y).ThenBy(c => c.X).First();
    public string Name => Title is { Length: > 0 } title ? title : Chartered ? $"{RoomInfo.Name(Type)} guild #{Id}" : $"{RoomInfo.Name(Type)} #{Id}";

    /// <summary>A cultural site's rank as saved: 0 or 1 is rank I (every cultural site is a monument once zoned; see <see cref="MonumentRank"/>).</summary>
    public int Rank { get; internal set; }
    /// <summary>A cultural site's rank, I..V (0 for any other room).</summary>
    public int MonumentRank => Type.IsCulture ? Math.Max(1, Rank) : 0;
    /// <summary>The name the player gave it (cultural sites), or null: then it is called by its type and id.</summary>
    public string? Title { get; internal set; }
    /// <summary>A cultural site's store: its good (tomes, offerings...) made by its stations and not yet spent on perks or festivals.</summary>
    public int Store { get; internal set; }
    /// <summary>A cultural site's good made in all, ever (what its ranks ask for).</summary>
    public int Made { get; internal set; }
    /// <summary>The most its store holds at its rank (<see cref="Balance.MonumentStore"/>; 0 for any other room).</summary>
    public int StoreCap => Type.IsCulture ? Balance.MonumentStore[MonumentRank - 1] : 0;
    /// <summary>Room left in its store.</summary>
    public int StoreRoom => Math.Max(0, StoreCap - Store);
    /// <summary>Whether its stations may make <paramref name="count"/> more of its good: room in its store, or (its store
    /// full) still short of what its next rank asks made in all, the surplus lost but counted. A full store stopped its
    /// stations, so a rank waited on the player spending (a playtest).</summary>
    public bool CanMakeCulture(int count) => StoreRoom >= count || MonumentRank < Culture.MaxRank && Made < Balance.MonumentMade[MonumentRank];
    /// <summary>A cultural site's perk levels, by <see cref="CulturePerk.Index"/> (0: not bought).</summary>
    internal int[] PerkLevels = [];
    public int PerkLevel(int perk) => (uint)perk < (uint)PerkLevels.Length ? PerkLevels[perk] : 0;
    /// <summary>A cultural site's keeper: the colonist appointed to it (-1: none), who raises its gifts by <see cref="Balance.KeeperBoost"/>.</summary>
    public int Keeper { get; internal set; } = -1;
    /// <summary>A cultural site's festival runs until this tick (0: none held).</summary>
    public long FestivalUntil { get; internal set; }
    /// <summary>A cultural site's grandeur, assessed at each day's turn (<see cref="Agents.Folk.Grandeur"/>: its size, what stands in
    /// it, what it is built of, the mist round it): it widens its sphere.</summary>
    public int Grandeur { get; internal set; }
    /// <summary>A cultural site raised into its kind's great work (<see cref="CultureKind.Great"/>): one in the world at most;
    /// its gifts reach the whole colony.</summary>
    public bool Great { get; internal set; }
    /// <summary>Taken in war from another faction: never its owner's heart while it has a monument of its own (snapshot 34).</summary>
    public bool Won { get; internal set; }
    /// <summary>What the monuments whose sphere it lies in give it, by <see cref="Industry.Gift"/> (derived by
    /// <see cref="Agents.Folk"/>: the best of each kind, kinds added).</summary>
    internal int[] Gifts = new int[GiftInfo.Count];
    public int Gift(Gift g) => Gifts[(int)g];
    /// <summary>How fast a recipe runs here: the auxiliaries' efficiency, times the work speed (and, for education, the
    /// schooling speed) its monuments give.</summary>
    public float WorkRate(Recipe recipe) =>
        Efficiency * (1 + (Gifts[(int)Industry.Gift.WorkSpeed] + (recipe.Kind == Items.ItemKind.Education ? Gifts[(int)Industry.Gift.Schooling] : 0)) / 100f);

    /// <summary>The player places its crates by hand (a conveyor's end, a layout of their own). Otherwise, the default, the
    /// workshop keeps a crate for each input and product of its machines itself (<see cref="Rooms.KeepCrates"/>).</summary>
    public bool HandCrates { get; internal set; }

    /// <summary>A guild charter: folk from the halls staff its goods machines and colonists leave them be
    /// (<see cref="Agents.Guilds"/>). Granted once colonists have proven it (<see cref="HandBatches"/>).</summary>
    public bool Chartered { get; internal set; }
    /// <summary>Batches of goods colonists have made here: the proof a charter asks for.</summary>
    public int HandBatches { get; internal set; }
    /// <summary>Its charter's upkeep went unpaid at the last day's turn: its crews work <see cref="Balance.GuildUnpaidFactor"/>
    /// times slower until the next (<see cref="Agents.Guilds"/>).</summary>
    public bool GuildUnpaid { get; internal set; }
    /// <summary>Batches the guild has made here.</summary>
    public int GuildBatches { get; internal set; }
    /// <summary>Null if it can be chartered now, else why not.</summary>
    public string? CharterBlock =>
        Type.IsFolk ? $"{Type.Name}s are for folk; they aren't workshops"
        : Type.IsCulture ? "A monument is worked by colonists (or its keeper), never chartered"
        : !PartList.Any(p => p.Built && p.Role == PartRole.Machine && p.OrderList.Exists(o => o.Recipe.Kind == Items.ItemKind.Good)) ? "Needs a built machine making goods"
        : HandBatches < Balance.GuildProofBatches ? $"Prove it first: colonists have made {HandBatches}/{Balance.GuildProofBatches} batches here"
        : null;

    /// <summary>A folk room's crates (hall, market, monument): the goods (and how many) wanted there, set by
    /// <see cref="Agents.Folk"/> (a hall's from its capacity and tier, a market's from the halls it serves, a
    /// monument's the colony's wonders not yet shown). Saved with the folk.</summary>
    public IReadOnlyList<(Items.ItemType Item, int Wanted)> HallWants { get; internal set; } = [];

    /// <summary>Input crates a folk room needs to hold all it wants (a crate holds one stack of one good).</summary>
    public int CratesWanted
    {
        get
        {
            int n = 0;
            foreach (var (item, want) in HallWants) n += (want + Items.ItemInfo.StackLimit(item) - 1) / Items.ItemInfo.StackLimit(item);
            return n;
        }
    }

    /// <summary>
    /// What the room's input crates should hold: for each input of its built machines' recipes (in machine
    /// then ingredient order), two full batches' worth, so the next batch is ready while one is worked.
    /// </summary>
    public List<(Items.ItemType Item, int Wanted)> InputNeeds()
    {
        if (Type.IsFolk) return HallWants.ToList(); // a hall's or market's crates: set by Folk
        var needs = new List<(Items.ItemType, int)>();
        foreach (var (item, want) in HallWants) needs.Add((item, want)); // a monument's keystone and a gallery's plinths (set by Folk)
        foreach (var m in PartList)
        {
            if (!m.Built || m.Role != PartRole.Machine || m.Recipe is null) continue;
            foreach (var order in m.OrderList)
            {
                var recipe = order.Recipe;
                var batch = PartInfo.MachineBatchOf(m.Type, m.Size, recipe);
                for (int i = 0; i < recipe.Inputs.Count; i++)
                {
                    var item = recipe.Inputs[i].Item;
                    // Two batches, and at least a hauler's full load (to a crate's stack), so crates are refilled by full trips:
                    // at two batches a small machine called a hauler for every log it used.
                    int want = Math.Max(2 * batch.InCount(i), Math.Min(Items.ItemInfo.CarryLimit(item), Items.ItemInfo.StackLimit(item)));
                    int at = needs.FindIndex(n => n.Item1 == item);
                    if (at < 0) needs.Add((item, want));
                    else needs[at] = (item, needs[at].Item2 + want);
                }
            }
        }
        return needs;
    }

    /// <summary>True if some built machine's recipe takes <paramref name="item"/>.</summary>
    public bool Needs(Items.ItemType item)
    {
        if (Type.IsFolk)
        {
            foreach (var (t, _) in HallWants)
                if (t == item) return true;
            return false;
        }
        foreach (var (t, _) in HallWants)
            if (t == item) return true;
        foreach (var m in PartList)
            if (m.Built && m.Recipe is not null)
                foreach (var o in m.OrderList)
                    foreach (var i in o.Recipe.Inputs)
                        if (i.Item == item) return true;
        return false;
    }

    /// <summary>Whether some built machine of the room makes <paramref name="item"/> among its orders.</summary>
    public bool Makes(Items.ItemType item)
    {
        foreach (var m in PartList)
            if (m.Built && m.Recipe is not null)
                foreach (var o in m.OrderList)
                    if (o.Recipe.Output == item) return true;
        return false;
    }

    /// <summary>Built parts with a role (blueprints don't work yet).</summary>
    public IEnumerable<Part> PartsWithRole(PartRole role) => PartList.Where(p => p.Built && p.Role == role);
    public int Count(PartRole role) => PartList.Count(p => p.Built && p.Role == role);
    /// <summary>Parts still waiting for materials or a builder.</summary>
    public IEnumerable<Part> Blueprints => PartList.Where(p => !p.Built);

    /// <summary>Work-speed multiplier from auxiliaries (see <see cref="Rooms.Efficiency"/>).</summary>
    public float Efficiency => Rooms.Efficiency(this);
}

/// <summary>
/// All factory rooms and their parts. Rooms are always contiguous: painting merges into the same-type room it
/// touches and splits disconnected pieces into separate rooms; erasing or losing floor (digging, cave-ins)
/// re-splits, and parts follow the piece they stand on (or are removed if cut in two). Deterministic.
/// Placed parts start as blueprints (see <see cref="Part.Built"/>): haulers bring their materials onto the
/// footprint and a builder turns them into working parts.
/// </summary>
public sealed class Rooms
{
    /// <summary>Sandbox/dev switch: parts are placed already built, at no cost.</summary>
    public bool InstantBuild { get; set; }

    private readonly VoxelWorld _world;
    private readonly List<Room> _rooms = new();
    private readonly Dictionary<TilePos, Room> _cellRoom = new();
    private readonly Dictionary<TilePos, Part> _cellPart = new();
    private readonly List<(TilePos, float)> _moves = new(12);
    private int _nextRoomId = 1, _nextPartId = 1;

    public Rooms(VoxelWorld world) => _world = world;

    /// <summary>Cells rooms may not claim (e.g. stockpile zones). Set by <see cref="ColonySim"/>.</summary>
    public Func<TilePos, bool>? IsBlocked { get; set; }
    /// <summary>Cells no part may stand on (a conveyor belt runs there; set by <see cref="ColonySim"/>).</summary>
    public Func<TilePos, bool>? IsPartBlocked { get; set; }
    /// <summary>Cells a station or statue is being moved to (<see cref="Orders.Relocations"/>; set by <see cref="ColonySim"/>).</summary>
    public Func<TilePos, bool>? IsReserved { get; set; }

    public int Version { get; private set; }
    public IReadOnlyList<Room> All => _rooms;
    public Room? RoomAt(TilePos cell) => _cellRoom.GetValueOrDefault(cell);

    /// <summary>The room with an id, or null if it is gone (rooms are listed in id order: a binary search).</summary>
    public Room? ById(int id)
    {
        int lo = 0, hi = _rooms.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            int at = _rooms[mid].Id;
            if (at == id) return _rooms[mid];
            if (at < id) lo = mid + 1; else hi = mid - 1;
        }
        foreach (var r in _rooms) if (r.Id == id) return r; // (never out of order today; cheap insurance)
        return null;
    }
    public Part? PartAt(TilePos cell) => _cellPart.GetValueOrDefault(cell);

    // ---- Room cells ----------------------------------------------------------------------------------

    /// <summary>
    /// Paints a room of <paramref name="type"/> over every walkable cell in the box between two ground tiles
    /// (their levels and the level above, so a multi-level box takes every floor in it). Cells already in a
    /// room or blocked are skipped. Returns how many cells were added.
    /// </summary>
    public int Paint(RoomType type, TilePos a, TilePos b, int faction = 0)
    {
        var cells = new List<TilePos>();
        ForCells(a, b, cells.Add);
        return PaintCells(type, cells, faction);
    }

    /// <summary>
    /// Paints a room of <paramref name="type"/> over these cells (the copy tool's rooms keep their own shape): the
    /// walkable ones not already in a room or blocked, merged into touching same-type rooms as <see cref="Paint"/> does.
    /// Returns how many cells were added.
    /// </summary>
    public int PaintCells(RoomType type, IReadOnlyList<TilePos> cells, int faction = 0)
    {
        var candidates = new List<TilePos>();
        var taken = new HashSet<TilePos>();
        foreach (var c in cells)
        {
            if (!_world.InBounds(c) || _cellRoom.ContainsKey(c) || IsBlocked?.Invoke(c) == true || !taken.Add(c)) continue;
            if (Movement.IsStandable(_world, c)) candidates.Add(c);
        }
        if (candidates.Count == 0) return 0;

        // Same-type rooms the new cells touch get merged with them.
        var touched = new List<Room>();
        foreach (var c in candidates)
        {
            Movement.GetMoves(_world, c, _moves);
            foreach (var (q, _) in _moves)
                if (_cellRoom.TryGetValue(q, out var r) && r.Type == type && r.Faction == faction && Linked(type, c, q) && !touched.Contains(r)) touched.Add(r);
        }
        touched.Sort((x, y) => x.Id.CompareTo(y.Id));
        var target = touched.Count > 0 ? touched[0] : NewRoom(type, faction);
        for (int i = 1; i < touched.Count; i++) Merge(touched[i], target);
        foreach (var c in candidates)
        {
            target.CellSet.Add(c);
            _cellRoom[c] = target;
        }
        SplitIfDisconnected(target);
        Version++;
        return candidates.Count;
    }

    /// <summary>Removes room cells (and any parts on them) in the box. Returns how many cells were removed.</summary>
    public int Erase(TilePos a, TilePos b, int faction = Owners.Any)
    {
        var affected = new List<Room>();
        int n = 0;
        ForCells(a, b, c =>
        {
            if (!_cellRoom.TryGetValue(c, out var r) || (faction != Owners.Any && r.Faction != faction)) return;
            RemoveCell(c, r);
            if (!affected.Contains(r)) affected.Add(r);
            n++;
        });
        foreach (var r in affected) SplitIfDisconnected(r);
        if (n > 0) Version++;
        return n;
    }

    /// <summary>A room is gone (a site razed or fallen to ruin): every cell and part of it.</summary>
    internal void Delete(Room room)
    {
        foreach (var c in room.CellSet.ToList()) RemoveCell(c, room);
        SplitIfDisconnected(room);
        Version++;
    }

    /// <summary>A room changes hands (a site or heart taken in war): it belongs to another faction from now on, with no keeper.</summary>
    internal void SetOwner(Room room, int faction, bool won)
    {
        if (room.Faction == faction && room.Won == won) return;
        room.Faction = faction;
        room.Keeper = -1;
        room.Won = won;
        Version++;
    }

    /// <summary>Drops a room cell whose floor is gone (dug out, caved in), re-splitting its room if needed.</summary>
    public void ValidateCell(TilePos c)
    {
        if (!_cellRoom.TryGetValue(c, out var r) || Movement.IsStandable(_world, c)) return;
        RemoveCell(c, r);
        SplitIfDisconnected(r);
        Version++;
    }

    private Room NewRoom(RoomType type, int faction)
    {
        var r = new Room { Id = _nextRoomId++, Type = type, Faction = faction };
        _rooms.Add(r);
        return r;
    }

    private void Merge(Room from, Room into)
    {
        foreach (var c in from.CellSet)
        {
            into.CellSet.Add(c);
            _cellRoom[c] = into;
        }
        foreach (var p in from.PartList)
        {
            p.Room = into;
            into.PartList.Add(p);
        }
        into.Chartered |= from.Chartered;
        into.HandBatches += from.HandBatches;
        into.GuildBatches += from.GuildBatches;
        if (from.Rank > into.Rank) into.Rank = from.Rank; // a monument joined by more floor keeps its rank
        into.Title ??= from.Title;
        into.Store += from.Store;
        into.Made += from.Made;
        if (from.PerkLevels.Length > into.PerkLevels.Length) Array.Resize(ref into.PerkLevels, from.PerkLevels.Length);
        for (int i = 0; i < from.PerkLevels.Length; i++) into.PerkLevels[i] = Math.Max(into.PerkLevels[i], from.PerkLevels[i]);
        if (into.Keeper < 0) into.Keeper = from.Keeper;
        into.FestivalUntil = Math.Max(into.FestivalUntil, from.FestivalUntil);
        into.Grandeur = Math.Max(into.Grandeur, from.Grandeur);
        into.Great |= from.Great;
        into.HandCrates |= from.HandCrates;
        _rooms.Remove(from);
    }

    private void RemoveCell(TilePos c, Room r)
    {
        if (_cellPart.TryGetValue(c, out var part)) RemovePart(part);
        r.CellSet.Remove(c);
        _cellRoom.Remove(c);
    }

    /// <summary>
    /// Keeps the invariant: a room is one connected piece. The largest piece keeps the room; the others become
    /// new rooms of the same type, taking the parts standing on them. Empty rooms are removed.
    /// </summary>
    private void SplitIfDisconnected(Room room)
    {
        if (room.CellSet.Count == 0)
        {
            _rooms.Remove(room);
            return;
        }
        var pieces = Components(room.CellSet, room.Type);
        if (pieces.Count == 1) return;

        pieces.Sort((x, y) => y.Count != x.Count ? y.Count.CompareTo(x.Count) : Order(x[0]).CompareTo(Order(y[0])));
        for (int i = 1; i < pieces.Count; i++)
        {
            var piece = new HashSet<TilePos>(pieces[i]);
            var split = NewRoom(room.Type, room.Faction);
            split.Chartered = room.Chartered; // each piece keeps the charter and its proof
            split.Won = room.Won;
            split.HandBatches = room.HandBatches;
            split.HandCrates = room.HandCrates;
            foreach (var c in pieces[i])
            {
                room.CellSet.Remove(c);
                split.CellSet.Add(c);
                _cellRoom[c] = split;
            }
            foreach (var p in room.PartList.ToList())
            {
                int inside = p.Cells.Count(piece.Contains);
                if (inside == 0) continue;
                if (inside < p.Cells.Length)
                {
                    RemovePart(p); // cut in two: can't stand in either piece
                    continue;
                }
                room.PartList.Remove(p);
                split.PartList.Add(p);
                p.Room = split;
            }
        }
    }

    /// <summary>Connected pieces of a cell set under the movement rules, each sorted, in a deterministic order.</summary>
    /// <summary>
    /// Whether two neighbouring cells of a room (a move between them) hold it together. Homes are bounded by walls and
    /// doors: across a wall, a door or a diagonal they are two homes (two homes painted side by side, a wall and a door
    /// between, used to join into one big home). Other rooms join wherever one can walk.
    /// </summary>
    private bool Linked(RoomType type, TilePos c, TilePos q)
    {
        if (!type.IsHome) return true;
        if (c.X == q.X && c.Y == q.Y) return true; // stairs between its levels
        if (c.Z != q.Z || Math.Abs(c.X - q.X) + Math.Abs(c.Y - q.Y) != 1) return false;
        return _world.EdgeBetween(c, q) == 0;
    }

    private long _splitEdges = -1;

    /// <summary>Walls or doors went up or came down: homes they now cut in two become two homes. Cheap (homes are small);
    /// called each tick, it works only when the edges changed.</summary>
    internal void FollowEdges()
    {
        if (_world.EdgeRevision == _splitEdges) return;
        _splitEdges = _world.EdgeRevision;
        int before = _rooms.Count;
        foreach (var r in _rooms.Where(r => r.Type.IsHome).ToList()) SplitIfDisconnected(r);
        if (_rooms.Count != before) Version++;
    }

    private List<List<TilePos>> Components(HashSet<TilePos> cells, RoomType type)
    {
        var ordered = cells.OrderBy(Order).ToList();
        var seen = new HashSet<TilePos>();
        var result = new List<List<TilePos>>();
        var stack = new Stack<TilePos>();
        foreach (var start in ordered)
        {
            if (!seen.Add(start)) continue;
            var piece = new List<TilePos>();
            stack.Push(start);
            while (stack.TryPop(out var c))
            {
                piece.Add(c);
                Movement.GetMoves(_world, c, _moves);
                foreach (var (q, _) in _moves)
                    if (cells.Contains(q) && Linked(type, c, q) && seen.Add(q)) stack.Push(q);
            }
            piece.Sort((x, y) => Order(x).CompareTo(Order(y)));
            result.Add(piece);
        }
        return result;
    }

    private static (int, int, int) Order(TilePos p) => (p.Z, p.Y, p.X);

    private void ForCells(TilePos a, TilePos b, Action<TilePos> action)
    {
        for (int z = Math.Min(a.Z, b.Z); z <= Math.Max(a.Z, b.Z) + 1; z++)
        for (int y = Math.Min(a.Y, b.Y); y <= Math.Max(a.Y, b.Y); y++)
        for (int x = Math.Min(a.X, b.X); x <= Math.Max(a.X, b.X); x++)
        {
            var c = new TilePos(x, y, z);
            if (_world.InBounds(c)) action(c);
        }
    }

    // ---- Parts -----------------------------------------------------------------------------------------

    /// <summary>Cells a part would cover with its origin cell at <paramref name="origin"/> (same level).</summary>
    public static TilePos[] Footprint(PartType type, TilePos origin, bool rotated, int size = 1)
    {
        var (w, d) = PartInfo.Footprint(type, size);
        if (rotated) (w, d) = (d, w);
        var cells = new TilePos[w * d];
        for (int j = 0; j < d; j++)
        for (int i = 0; i < w; i++)
            cells[j * w + i] = origin.Offset(i, j, 0);
        return cells;
    }

    /// <summary>Why the part can't go here, or null if it can.</summary>
    /// <remarks><paramref name="ignore"/>: a part being moved, whose own cells don't count as in the way.</remarks>
    public string? CanPlace(PartType type, TilePos origin, bool rotated, int size = 1, Part? ignore = null)
    {
        Room? room = null;
        foreach (var c in Footprint(type, origin, rotated, PartInfo.ClampSize(type, size)))
        {
            var r = RoomAt(c);
            if (r is null)
                return RoomAt(c.Offset(0, 0, 1)) is not null || RoomAt(c.Offset(0, 0, -1)) is not null
                    ? "needs level floor: the room steps up or down under it" // (a playtest read "inside a workshop" on a slope, inside one)
                    : "must be placed inside a workshop";
            if (room is not null && r != room) return "must fit inside one room";
            room = r;
            if (_cellPart.TryGetValue(c, out var there) && there != ignore) return "space is occupied";
            if (IsPartBlocked?.Invoke(c) == true) return "a conveyor runs here";
            if (IsReserved?.Invoke(c) == true) return "something is being moved here";
        }
        if (!RoomInfo.Allows(room!.Type, type)) return $"doesn't belong in a {RoomInfo.Name(room.Type)}";
        return null;
    }

    public Part? Place(PartType type, TilePos origin, bool rotated, int size = 1)
    {
        size = PartInfo.ClampSize(type, size);
        if (CanPlace(type, origin, rotated, size) is not null) return null;
        var cells = Footprint(type, origin, rotated, size);
        var room = RoomAt(cells[0])!;
        var part = new Part
        {
            Id = _nextPartId++, Type = type, Size = size, Origin = origin, Rotated = rotated, Cells = cells, Room = room,
            Built = InstantBuild || PartInfo.IsCrate(type), // crates are free and stand at once
            Recipe = type.Role == PartRole.Machine ? type.Recipes[0] : null,
        };
        room.PartList.Add(part);
        foreach (var c in cells) _cellPart[c] = part;
        Version++;
        return part;
    }

    /// <summary>A station carried here from elsewhere (<see cref="Orders.Relocations"/>) set up at once, built, with the orders it
    /// had (recipe, priority, stock limit). Null if it can't stand here.</summary>
    internal Part? PlaceMoved(PartType type, TilePos origin, bool rotated, int size, IReadOnlyList<(Recipe Recipe, int Priority, int Limit)> orders)
    {
        if (Place(type, origin, rotated, size) is not { } part) return null;
        part.Built = true;
        if (part.Role == PartRole.Machine && orders.Count > 0)
        {
            part.OrderList.Clear();
            foreach (var (recipe, priority, limit) in orders)
                if (recipe.Station == type) part.OrderList.Add(new RecipeOrder(recipe) { Priority = priority, Limit = limit });
            if (part.OrderList.Count == 0) part.OrderList.Add(new RecipeOrder(type.Recipes[0]));
            part.Choose(part.OrderList[0]);
        }
        Version++;
        return part;
    }

    /// <summary>Called as a part is removed, before it goes (the sim drops a guild batch's goods there).</summary>
    internal Action<Part>? Removing { get; set; }

    /// <summary>Grants or ends a room's guild charter (see <see cref="Room.CharterBlock"/>). Batches under way finish.</summary>
    public void SetCharter(Room room, bool on)
    {
        if (room.Chartered == on) return;
        room.Chartered = on;
        if (!on) room.GuildUnpaid = false;
        Version++;
    }

    /// <summary>Sets a cultural site's rank (0..5; <see cref="Agents.Folk"/> decides when). Its sphere follows.</summary>
    internal void SetRank(Room room, int rank)
    {
        rank = Math.Clamp(rank, 0, Culture.MaxRank);
        if (room.Rank == rank) return;
        room.Rank = rank;
        Version++;
    }

    /// <summary>Names a cultural site (null: by its type and number).</summary>
    internal void SetTitle(Room room, string? title)
    {
        if (room.Title == title) return;
        room.Title = title;
        Version++;
    }

    /// <summary>A cultural site's station made some of its good: into its store (no version bump: views read it live).</summary>
    internal static void AddCulture(Room room, int count)
    {
        room.Store = Math.Max(room.Store, Math.Min(room.StoreCap, room.Store + count)); // beyond its cap is lost (its stations stop first)
        room.Made += count;
    }

    /// <summary>Spends from a cultural site's store on what it serves (an inn's travellers eat and drink its feasts): read live, no version bump.</summary>
    internal static void SpendStore(Room room, int count) => room.Store = Math.Max(0, room.Store - count);

    /// <summary>Spends from a cultural site's store on a perk level (its gifts follow: the version bumps).</summary>
    internal void BuyPerk(Room room, int perk, int cost)
    {
        if (room.PerkLevels.Length <= perk) Array.Resize(ref room.PerkLevels, perk + 1);
        room.PerkLevels[perk]++;
        room.Store -= cost;
        Version++;
    }

    /// <summary>Spends from a cultural site's store on a festival running until <paramref name="until"/>.</summary>
    internal void HoldFestival(Room room, int cost, long until)
    {
        room.Store -= cost;
        room.FestivalUntil = until;
        Version++;
    }

    /// <summary>Appoints a cultural site's keeper (-1: none).</summary>
    internal void SetKeeper(Room room, int colonist)
    {
        if (room.Keeper == colonist) return;
        room.Keeper = colonist;
        Version++;
    }

    /// <summary>Sets a cultural site's grandeur (its sphere follows).</summary>
    internal void SetGrandeur(Room room, int grandeur)
    {
        if (room.Grandeur == grandeur) return;
        room.Grandeur = grandeur;
        Version++;
    }

    /// <summary>Raises a cultural site into its kind's great work, spending its cost from the store.</summary>
    internal void MakeGreat(Room room, int cost)
    {
        room.Store -= cost;
        room.Great = true;
        Version++;
    }

    /// <summary>A change to what monuments give that the rooms don't show (a festival ending): views and folk follow.</summary>
    internal void Touch() => Version++;

    public void RemovePart(Part part)
    {
        if (part.Removed) return;
        Removing?.Invoke(part);
        foreach (var c in part.Cells) _cellPart.Remove(c);
        part.Room.PartList.Remove(part);
        part.Removed = true;
        part.ClaimedBy = -1;
        part.Working = false;
        Version++;
    }

    /// <summary>Sets what a machine makes: this recipe alone (its order kept, the others dropped). Work in progress finishes as planned.</summary>
    public bool SetRecipe(Part machine, Recipe recipe)
    {
        if (machine.Removed || machine.Role != PartRole.Machine || recipe.Station != machine.Type
            || machine.Recipe == recipe && machine.OrderList.Count == 1) return false;
        var order = machine.OrderOf(recipe) ?? new RecipeOrder(recipe);
        machine.OrderList.Clear();
        machine.OrderList.Add(order);
        machine.Choose(order);
        Version++;
        return true;
    }

    /// <summary>Adds a recipe to what a machine makes (priority 5), or drops one (never its last). False if nothing changed.</summary>
    public bool SetOrder(Part machine, Recipe recipe, bool on)
    {
        if (machine.Removed || machine.Role != PartRole.Machine || recipe.Station != machine.Type) return false;
        var order = machine.OrderOf(recipe);
        if (on)
        {
            if (order != null) return false;
            // In the station's own recipe order, so the cards and the round robin's ties read the same everywhere.
            var added = new RecipeOrder(recipe);
            int at = machine.OrderList.FindIndex(o => machine.Type.Recipes.IndexOf(o.Recipe) > machine.Type.Recipes.IndexOf(recipe));
            machine.OrderList.Insert(at < 0 ? machine.OrderList.Count : at, added);
        }
        else
        {
            if (order == null || machine.OrderList.Count == 1) return false;
            machine.OrderList.Remove(order);
            if (machine.Recipe == recipe) machine.Choose(machine.OrderList[0]); // a batch under way finishes as planned (it holds its own)
        }
        Version++;
        return true;
    }

    /// <summary>Sets an order's priority (1..10: its share of the machine's batches). False if it has no such order.</summary>
    public bool SetPriority(Part machine, Recipe recipe, int priority)
    {
        if (machine.OrderOf(recipe) is not { } order) return false;
        priority = Math.Clamp(priority, RecipeOrder.MinPriority, RecipeOrder.MaxPriority);
        if (order.Priority == priority) return false;
        order.Priority = priority;
        Version++;
        return true;
    }

    /// <summary>Whether two machines make the same set of things (Inspect groups them so, and its cards set the group).</summary>
    public static bool SameOrders(Part a, Part b)
    {
        if (a.Type != b.Type || a.OrderList.Count != b.OrderList.Count) return false;
        for (int i = 0; i < a.OrderList.Count; i++)
            if (a.OrderList[i].Recipe != b.OrderList[i].Recipe) return false;
        return true;
    }

    /// <summary>The machine alone, or (<paramref name="alike"/>) with every machine of its room making the same set of things.</summary>
    public static List<Part> Alike(Part machine, bool alike) =>
        alike ? machine.Room.PartsWithRole(PartRole.Machine).Where(m => SameOrders(m, machine)).ToList() : [machine];

    /// <summary>
    /// The machine's orders in the order to try them for its next batch: those not stocked up, by smooth weighted round
    /// robin (each order's credit plus its priority, highest first; ties in station order). The caller starts the first it
    /// can (inputs, worker, crate) and reports it with <see cref="Started"/>.
    /// </summary>
    public static List<RecipeOrder> Rotation(ColonySim sim, Part machine)
    {
        var list = new List<RecipeOrder>(machine.OrderList.Count);
        foreach (var o in machine.OrderList)
            if (!AtLimit(sim, machine, o)) list.Add(o);
        if (list.Count > 1)
        {
            var index = machine.OrderList;
            list.Sort((a, b) => a.Credit + a.Priority != b.Credit + b.Priority ? (b.Credit + b.Priority).CompareTo(a.Credit + a.Priority) : index.IndexOf(a).CompareTo(index.IndexOf(b)));
        }
        return list;
    }

    /// <summary>
    /// Whether <paramref name="machine"/> should leave a scarce input to another machine of its room: one that is free, could
    /// start now, draws the same input for a product the colony holds less of, and the crates can't feed both. A playtest's
    /// textile hall spun thread, rope and rushlights (one wheel, first in line) from all its fiber while the loom sat idle
    /// and cloth ran short: a scarce input now goes to what is scarcest.
    /// </summary>
    public static bool Yields(ColonySim sim, Part machine, RecipeOrder order, bool guild)
    {
        var room = machine.Room;
        var recipe = order.Recipe;
        if (recipe.Kind != Items.ItemKind.Good) return false;
        int mine = -1;
        foreach (var peer in room.PartList)
        {
            if (peer == machine || !peer.Built || peer.Role != PartRole.Machine || peer.Removed || peer.ClaimedBy >= 0 || peer.GuildLeft > 0) continue;
            if (guild ? !peer.GuildStaffed : peer.GuildRun) continue; // no one would work it
            foreach (var other in peer.OrderList)
            {
                var r = other.Recipe;
                if (r.Kind != Items.ItemKind.Good || r.Output == recipe.Output || !Shares(r, recipe) || AtLimit(sim, peer, other)) continue;
                var peerBatch = PartInfo.MachineBatchOf(peer.Type, peer.Size, r);
                var myBatch = PartInfo.MachineBatchOf(machine.Type, machine.Size, recipe);
                bool short_ = false, peerCan = true;
                for (int i = 0; i < r.Inputs.Count; i++)
                {
                    int have = InCrates(sim, room, r.Inputs[i].Item);
                    if (have < r.Inputs[i].Count) { peerCan = false; break; }
                    int j = -1;
                    for (int k = 0; k < recipe.Inputs.Count; k++) if (recipe.Inputs[k].Item == r.Inputs[i].Item) j = k;
                    if (j >= 0 && have < peerBatch.InCount(i) + myBatch.InCount(j)) short_ = true;
                }
                if (!peerCan || !short_) continue;
                if (OutputCrateFor(room, r.Output, 1, sim.Items, _ => true) is null) continue;
                if (mine < 0) mine = StockOf(sim, recipe.Output, room.Faction);
                if (StockOf(sim, r.Output, room.Faction) < mine) return true;
            }
        }
        return false;

        static bool Shares(Recipe a, Recipe b)
        {
            foreach (var x in a.Inputs)
                foreach (var y in b.Inputs)
                    if (x.Item == y.Item) return true;
            return false;
        }
    }

    private static int InCrates(ColonySim sim, Room room, Items.ItemType item)
    {
        int n = 0;
        foreach (var c in room.PartList)
            if (c.Built && c.Role == PartRole.Input && sim.Items.TryGet(c.Cells[0], out var pile) && pile.Type == item) n += pile.Available;
        return n;
    }

    /// <summary>
    /// A batch of <paramref name="order"/> started: it becomes the recipe the machine is on, and the round robin moves on
    /// (every order not stocked up gains its priority, the one started gives up the sum). Credits are kept within a few
    /// rounds, so an order that waited long on its inputs doesn't then hog the machine.
    /// </summary>
    internal static void Started(ColonySim sim, Part machine, RecipeOrder order)
    {
        machine.Choose(order);
        if (machine.OrderList.Count < 2) return;
        int sum = 0;
        foreach (var o in machine.OrderList)
            if (o == order || !AtLimit(sim, machine, o)) { o.Credit += o.Priority; sum += o.Priority; }
        order.Credit -= sum;
        foreach (var o in machine.OrderList) o.Credit = Math.Clamp(o.Credit, -2 * sum, 2 * sum);
    }

    /// <summary>Steps a machine to its station's next (or previous) recipe.</summary>
    public bool CycleRecipe(Part machine, bool back = false)
    {
        if (machine.Recipe is not { } r) return false;
        var list = machine.Type.Recipes;
        int i = list.IndexOf(r);
        return SetRecipe(machine, list[(i + (back ? list.Count - 1 : 1)) % list.Count]);
    }

    /// <summary>A builder finished the blueprint (its materials are used up by the caller).</summary>
    internal void CompleteConstruction(Part part)
    {
        if (part.Removed || part.Built) return;
        part.Built = true;
        part.BuilderId = -1;
        Version++;
    }

    /// <summary>Units of the blueprint's material lying on its footprint (<paramref name="available"/>: unreserved only).</summary>
    public static int MaterialsOnSite(Part part, Items.ItemPiles items, bool available = false)
    {
        var material = part.Cost.Material;
        int n = 0;
        foreach (var c in part.Cells)
            if (items.TryGet(c, out var pile) && pile.Type == material) n += available ? pile.Available : pile.Count;
        return n;
    }

    /// <summary>Removes every part with a cell in the box. Returns how many were removed.</summary>
    /// <summary>Built parts with a cell in the box (the room cells of its levels), each once, in cell order.</summary>
    public List<Part> BuiltPartsIn(TilePos a, TilePos b, int faction = Owners.Any)
    {
        var parts = new List<Part>();
        ForCells(a, b, c =>
        {
            if (_cellPart.TryGetValue(c, out var p) && p.Built && (faction == Owners.Any || p.Room.Faction == faction) && !parts.Contains(p)) parts.Add(p);
        });
        return parts;
    }

    public int RemovePartsIn(TilePos a, TilePos b, int faction = Owners.Any, bool onlyPlanned = false)
    {
        var parts = new List<Part>();
        ForCells(a, b, c =>
        {
            if (_cellPart.TryGetValue(c, out var p) && !(onlyPlanned && p.Built) && (faction == Owners.Any || p.Room.Faction == faction) && !parts.Contains(p)) parts.Add(p);
        });
        foreach (var p in parts) RemovePart(p);
        return parts.Count;
    }

    // ---- Crates the workshop keeps itself --------------------------------------------------------------

    private int _cratesSeen = -1;

    /// <summary>Lets the player place a room's crates by hand (<paramref name="hand"/>), or hands them back to the room.</summary>
    public void SetHandCrates(Room room, bool hand)
    {
        if (room.HandCrates == hand) return;
        room.HandCrates = hand;
        Version++;
    }

    /// <summary>
    /// Every workshop not set to hand crates (<see cref="Room.HandCrates"/>) keeps the crates its machines want: an input
    /// crate for each input of their orders (two if two batches overflow one crate's stack), an output crate for each good they
    /// make, placed on free floor nearest its machines (planned machines count, so the crates are there when they stand), and
    /// its own crates taken away again, once empty, when no machine wants them. A missing crate was the commonest way a playtest's
    /// workshop sat idle, and placing them by hand was busywork. Works only after something about the rooms changed (their
    /// version), so it costs nothing while nothing does. Deterministic: candidates are sorted, never read in set order.
    /// </summary>
    internal void KeepCrates(ColonySim sim)
    {
        if (_cratesSeen == Version) return;
        foreach (var room in _rooms.ToList())
        {
            if (room.HandCrates || room.Type.IsFolk || room.Type.IsHome || room.Type.IsPrison) continue;
            if ((uint)room.Faction < (uint)sim.Factions.Count && sim.Factions[room.Faction].IsCiv) continue; // their sites are run in the abstract
            KeepCrates(sim, room);
        }
        _cratesSeen = Version;
    }

    /// <summary>The crates a room's machines want: input crates (by input, as many as two batches fill) and output crates (one a good).</summary>
    public static (int Inputs, int Outputs) CratesWanted(Room room)
    {
        var wants = new List<(Items.ItemType Item, int Want)>();
        foreach (var (item, want) in room.HallWants) wants.Add((item, want)); // a monument's keystones, a gallery's wonders
        var products = new List<Items.ItemType>();
        foreach (var m in room.PartList)
        {
            if (m.Role != PartRole.Machine || m.Removed) continue;
            foreach (var order in m.OrderList)
            {
                var recipe = order.Recipe;
                var batch = PartInfo.MachineBatchOf(m.Type, m.Size, recipe);
                for (int i = 0; i < recipe.Inputs.Count; i++)
                {
                    var item = recipe.Inputs[i].Item;
                    int want = Math.Max(2 * batch.InCount(i), Math.Min(Items.ItemInfo.CarryLimit(item), Items.ItemInfo.StackLimit(item)));
                    int at = wants.FindIndex(n => n.Item == item);
                    if (at < 0) wants.Add((item, want));
                    else wants[at] = (item, wants[at].Want + want);
                }
                if (recipe.Kind == Items.ItemKind.Good && !products.Contains(recipe.Output)) products.Add(recipe.Output);
            }
        }
        int inputs = 0;
        foreach (var (item, want) in wants) inputs += Math.Clamp((want + Items.ItemInfo.StackLimit(item) - 1) / Items.ItemInfo.StackLimit(item), 1, 2);
        return (inputs, room.Type.IsCulture ? 0 : products.Count);
    }

    /// <summary>A market keeps a stall (input crate) for each good it stocks, two where one stack won't hold it, as a workshop
    /// keeps its crates (not one set to hand crates): short a stall, a good its halls need was never stocked and they never
    /// reached full contentment. Called when the market's wants are set (<see cref="Agents.Folk"/>).</summary>
    internal void KeepMarketCrates(ColonySim sim, Room room)
    {
        if (room.HandCrates || !_rooms.Contains(room)) return;
        if ((uint)room.Faction < (uint)sim.Factions.Count && sim.Factions[room.Faction].IsCiv) return;
        var spots = Agents.MarketLayout.StallSpots(room, _world); // set out in rows of stalls with aisles between, from the middle out
        var rank = new Dictionary<TilePos, int>();
        for (int i = 0; i < spots.Count; i++) rank[spots[i].Cell] = i;
        Keep(sim, room, PartType.InputCrate, CratesWanted(room).Inputs, rank);
    }

    private void KeepCrates(ColonySim sim, Room room)
    {
        var (inputs, outputs) = CratesWanted(room);
        Keep(sim, room, PartType.InputCrate, inputs);
        if (!room.Type.IsCulture) Keep(sim, room, PartType.OutputCrate, outputs);
    }

    private void Keep(ColonySim sim, Room room, PartType crate, int want, Dictionary<TilePos, int>? rank = null)
    {
        var have = room.PartList.Where(p => p.Type == crate && !p.Removed).ToList();
        if (have.Count == want) return;
        var machineCells = room.PartList.Where(p => p.Role == PartRole.Machine && !p.Removed).SelectMany(p => p.Cells).ToList();
        int Distance(TilePos c)
        {
            int best = machineCells.Count == 0 ? 0 : int.MaxValue; // (a hospital has no machines: any free floor)
            foreach (var m in machineCells) best = Math.Min(best, Math.Abs(c.X - m.X) + Math.Abs(c.Y - m.Y) + 2 * Math.Abs(c.Z - m.Z));
            return best;
        }
        if (have.Count > want)
        {
            // Its own crates no machine wants any more, empty and with nothing on its way: the farthest go first.
            var spare = have.Where(p => p.Auto && !sim.Items.TryGet(p.Cells[0], out _))
                .OrderByDescending(p => Distance(p.Cells[0])).ThenBy(p => p.Id).Take(have.Count - want).ToList();
            foreach (var p in spare) RemovePart(p);
            return;
        }
        // Free floor: no part, belt or planned structure; a plain open cell (not stairs). Beside the machines first, on the
        // room's edge rather than in its middle (the middle stays free for more machines), bare floor before a cell with goods on it.
        var spots = new List<(int Score, TilePos Cell)>();
        foreach (var c in room.CellSet)
        {
            if (_cellPart.ContainsKey(c) || IsPartBlocked?.Invoke(c) == true || IsReserved?.Invoke(c) == true || sim.Constructions.At(c) is not null) continue;
            if (_world.Get(c) != TileType.Air) continue;
            int inside = 0;
            for (int s = 0; s < 4; s++)
                if (room.CellSet.Contains(c.Offset(s == 0 ? 1 : s == 1 ? -1 : 0, s == 2 ? 1 : s == 3 ? -1 : 0, 0))) inside++;
            int score = Distance(c) * 8 + inside * 2 + (sim.Items.TryGet(c, out _) ? 40 : 0);
            if (rank != null) score = rank.TryGetValue(c, out int r) ? r : 1_000_000 + score; // a market's stall spots first, in their order
            spots.Add((score, c));
        }
        spots.Sort((a, b) => a.Score != b.Score ? a.Score.CompareTo(b.Score) : Order(a.Cell).CompareTo(Order(b.Cell)));
        int placed = 0;
        foreach (var (_, cell) in spots)
        {
            if (placed >= want - have.Count) break;
            if (Place(crate, cell, false) is { } p) { p.Auto = true; placed++; }
        }
    }

    // ---- Roofs and work rates ---------------------------------------------------------------------------

    /// <summary>How far up a roof, floor or rock may be and still cover a machine (a cavern's high ceiling is a roof).</summary>
    public const int RoofReach = 24;

    /// <summary>Whether a cell is under cover: a roof on it, or a floor, roof or anything solid above within <see cref="RoofReach"/>.</summary>
    public bool Covered(TilePos c)
    {
        if (_world.RoofAt(c) != 0) return true;
        for (int z = c.Z + 1, top = Math.Min(_world.Height - 1, c.Z + RoofReach); z <= top; z++)
        {
            var q = new TilePos(c.X, c.Y, z);
            if (_world.Get(q) != TileType.Air || _world.CoverAt(q) != 0) return true;
        }
        return false;
    }

    /// <summary>Whether every cell of a part is under cover.</summary>
    public bool Roofed(Part part)
    {
        foreach (var c in part.Cells)
            if (!Covered(c)) return false;
        return true;
    }

    /// <summary>A station wanting a roof (<see cref="PartType.Indoors"/>) stands with open sky over some of it.</summary>
    public bool Unroofed(Part machine) => machine.Type.Indoors && !Roofed(machine);

    /// <summary>
    /// How fast a machine works a recipe: its room's rate (tools, lanterns, monuments; <see cref="Room.WorkRate"/>) times
    /// <see cref="Balance.OpenSkyRate"/> if it wants a roof and has open sky over it.
    /// </summary>
    public float Rate(Part machine, Recipe recipe) => machine.Room.WorkRate(recipe) * (Unroofed(machine) ? Balance.OpenSkyRate : 1f);

    /// <summary>
    /// What makes a machine faster or slower, line by line, for the efficiency section of its workshop's Inspect: each with a
    /// name, the change it makes (0.3 = +30%), whether it helps or hurts (or is only a note), and what it needs. Every
    /// line that could be there is: a missing tool rack is a red line saying what to place.
    /// </summary>
    public List<RateLine> RateLines(Part machine, Recipe recipe)
    {
        var room = machine.Room;
        var lines = new List<RateLine>();
        int tiles = 0;
        foreach (var p in room.PartList) if (p.Built && p.Role == PartRole.Machine) tiles += p.Cells.Length;
        foreach (var (family, bonus, covered) in AuxiliaryShares(room))
        {
            string what = family == PartType.ToolRack ? "Tools" : family.Name;
            string full = covered >= tiles ? "every machine tile" : $"{covered} of its {tiles} machine tiles";
            if (bonus > 0)
                lines.Add(new RateLine(what, bonus, RateTone.Good,
                    $"{what} cover {full} here. Each size covers more tiles with a bigger bonus" + (covered < tiles ? "; add more (or a bigger one) to cover the rest." : ".")));
            else
                lines.Add(new RateLine(family == PartType.ToolRack ? "No tools" : $"No {family.Name.ToLowerInvariant()}", 0, RateTone.Bad,
                    family == PartType.ToolRack
                        ? "Place tools in the workshop (Build, Workshops: tool pegs to a tool crib): +20% to +60% on the machine tiles each covers."
                        : $"Place a {family.Name.ToLowerInvariant()}: +10% on the 8 machine tiles it covers."));
        }
        if (machine.Type.Indoors)
            lines.Add(Roofed(machine)
                ? new RateLine("Under a roof", 0, RateTone.Good, $"{machine.Type.Name}: skilled work that wants a roof over it, and has one.")
                : new RateLine("Open to the sky", Balance.OpenSkyRate - 1, RateTone.Bad,
                    $"{machine.Type.Name} is skilled work that wants a roof: under the open sky it goes at {Balance.OpenSkyRate:P0}. " +
                    "Build a roof over it (Build, Structures, Roof), lay a floor on the level above, or move it under rock."));
        else
            lines.Add(new RateLine("Works in the open", 0, RateTone.Note, $"{machine.Type.Name} is rough work: it goes as well under the sky as under a roof."));
        int speed = room.Gift(Industry.Gift.WorkSpeed);
        if (speed > 0) lines.Add(new RateLine("Monuments", speed / 100f, RateTone.Good, "A guildhall in reach speeds every workshop in its sphere."));
        if (recipe.Kind == Items.ItemKind.Education && room.Gift(Industry.Gift.Schooling) is var school and > 0)
            lines.Add(new RateLine("Schooling", school / 100f, RateTone.Good, "A library in reach speeds the schooling here."));
        if (machine.GuildRun)
        {
            lines.Add(new RateLine("Guild crew", 1 / Balance.GuildWorkFactor - 1, Balance.GuildWorkFactor > 1 ? RateTone.Bad : RateTone.Good,
                $"Folk crews work at {1 / Balance.GuildWorkFactor:P0} of a colonist's pace, but there are many of them and they cost no colonist's time."));
            if (room.GuildUnpaid)
                lines.Add(new RateLine("Charter unpaid", 1 / Balance.GuildUnpaidFactor - 1, RateTone.Bad, "Its charter's upkeep went unpaid at the day's turn: commissions from a guildhall pay it."));
        }
        return lines;
    }

    /// <summary>Each auxiliary family (tools, lanterns) with the average bonus it gives the room's machine tiles and how many it
    /// covers (see <see cref="Efficiency"/>), every family listed even with none placed.</summary>
    public static List<(PartType Family, float Bonus, int Covered)> AuxiliaryShares(Room room)
    {
        int tiles = 0;
        foreach (var p in room.PartList) if (p.Built && p.Role == PartRole.Machine) tiles += p.Cells.Length;
        var result = new List<(PartType, float, int)>();
        foreach (var family in new[] { PartType.ToolRack, PartType.Lantern })
        {
            var aux = room.PartList.Where(p => p.Built && p.Type == family).Select(p => (Bonus: PartInfo.Bonus(p.Type, p.Size), Coverage: PartInfo.Coverage(p.Type, p.Size)))
                .OrderByDescending(a => a.Bonus).ToList();
            float sum = 0;
            int left = tiles;
            foreach (var (bonus, coverage) in aux)
            {
                int covered = Math.Min(coverage, left);
                sum += bonus * covered;
                left -= covered;
            }
            result.Add((family, tiles == 0 ? 0 : sum / tiles, tiles - left));
        }
        return result;
    }

    // ---- Status ----------------------------------------------------------------------------------------

    /// <summary>What a room is doing or missing, most important first (for the builder's info panel).</summary>
    public static string Status(Room room, ColonySim sim)
    {
        if ((uint)room.Faction < (uint)sim.Factions.Count && sim.Factions[room.Faction].IsCiv) return "a workshop of their people"; // not ours to fit out
        var items = sim.Items;
        var machines = room.PartsWithRole(PartRole.Machine).ToList();
        if (machines.Count == 0) return Pending(room, PartRole.Machine) ? "machine under construction" : "needs a machine";
        int crates = room.Count(PartRole.Input);
        // A workshop keeping its own crates is short of one only when no free floor is left for it.
        string full = "no free floor left for its crates: make the workshop bigger, or set its crates by hand";
        if (crates == 0) return room.HandCrates ? "needs an input crate" : full;
        bool makesGoods = machines.Any(m => m.OrderList.Any(o => o.Recipe.Kind == Items.ItemKind.Good));
        if (makesGoods && room.Count(PartRole.Output) == 0)
            return room.HandCrates ? "needs an output crate" : full;
        var needs = room.InputNeeds();
        if (crates < needs.Count)
        {
            // Named, as the recipe cards' input icons are small: a player read "5 inputs" as wrong with two crates stocked
            // (bread also wants charcoal, wine glass).
            var held = room.PartsWithRole(PartRole.Input).Select(c => items.TryGet(c.Cells[0], out var p) ? p.Type : (Items.ItemType?)null).ToHashSet();
            var without = needs.Where(n => !held.Contains(n.Item)).Select(n => n.Item.Name.ToLowerInvariant());
            return $"needs {needs.Count} input crates (one per input), has {crates}: none yet for {string.Join(", ", without)}";
        }
        // A crate holds one kind of item: machines making different products each need an output crate, or the
        // busiest one keeps the only crate full of its product and the others never start (found by a playtest).
        var products = machines.SelectMany(m => m.OrderList).Where(o => o.Recipe.Kind == Items.ItemKind.Good).Select(o => o.Recipe.Output).Distinct().ToList();
        int outCrates = room.Count(PartRole.Output);
        if (outCrates < products.Count)
            return $"needs {products.Count} output crates (one per product: {string.Join(", ", products.Select(p => p.Name.ToLowerInvariant()))}), has {outCrates}";
        if (room.Chartered && Agents.Guilds.Status(room, sim) is { } guild) return guild;
        int manned = machines.Count(m => m.ClaimedBy >= 0);
        if (manned > 0) return $"working ({manned}/{machines.Count} machines manned)";
        if (machines.All(m => AtLimit(sim, m)))
            return $"stocked up: {string.Join(", ", machines.SelectMany(m => m.OrderList).Select(o => $"{o.Recipe.Name.ToLowerInvariant()} {StockOf(sim, o.Recipe.Output, room.Faction)}/{sim.Rooms.LimitOf(room.Faction, o.Recipe.Output)}").Distinct())}";

        // Why nobody is working: the first idle machine's first problem.
        foreach (var m in machines)
        {
            var r = m.Recipe!;
            if (!sim.DevMode && !m.GuildRun && !sim.Colonists.Any(c => c.Faction == room.Faction && !c.IsPorter && c.Education >= r.Education))
                return r.Education == Catalog.EducationLevels.Count - 1
                    ? $"{r.Name.ToLowerInvariant()} needs a {Catalog.EducationName(r.Education)} (only Magisters teach Magisters: the first wanders in once an academy has a built attunement circle)"
                    : $"{r.Name.ToLowerInvariant()} needs a {Catalog.EducationName(r.Education)} worker";
            if (r.Kind == Items.ItemKind.Education && sim.StudentsAvailable(r, room.Faction) == 0)
                return $"no colonists ready to become {r.Name}";
        }
        // Machines take partial batches when nothing more is coming, so one unit is the least they can start on.
        var missing = new List<string>();
        foreach (var m in machines)
            foreach (var ing in m.OrderList.SelectMany(o => o.Recipe.Inputs))
                if (Stock(room, PartRole.Input, ing.Item, items, available: true) < ing.Count && !missing.Contains(ing.Item.Name.ToLowerInvariant()))
                    missing.Add(ing.Item.Name.ToLowerInvariant());
        if (missing.Count > 0 && machines.All(m => m.OrderList.All(o => o.Recipe.Inputs.Any(i => Stock(room, PartRole.Input, i.Item, items, available: true) < i.Count))))
            return $"waiting for {string.Join(", ", missing)}";
        var goods = machines.Where(m => m.Recipe!.Kind == Items.ItemKind.Good).ToList();
        if (goods.Count > 0 && goods.All(m => room.PartsWithRole(PartRole.Output).All(c => items.RoomAt(c.Cells[0], m.Recipe!.Output) < m.Recipe!.OutCount)))
            return "output crates full";
        // A cultural site's stations stop while its store is full (a playtest's read "waiting for workers" for days).
        if (room.Type.IsCulture && machines.All(m => m.Recipe!.Kind == Items.ItemKind.Culture) && !room.CanMakeCulture(machines.Min(m => m.Batch.OutCount)))
            return $"store full ({room.Store}/{room.StoreCap}): spend it on perks or a festival, or raise its rank for a bigger store";
        if (room.Type.IsCulture && room.StoreRoom == 0 && machines.Any(m => m.ClaimedBy >= 0))
            return $"store full ({room.Store}/{room.StoreCap}): its stations work on toward its next rank, the surplus lost (spend it on perks or a festival)";
        if (room.Chartered)
        {
            // A guild starts only on a full batch while more is on its way: say what the crates are short of.
            var short_ = new List<string>();
            foreach (var m in machines.Where(m => m.GuildRun))
            {
                var batch = m.Batch;
                for (int i = 0; i < m.Recipe!.Inputs.Count; i++)
                {
                    var item = m.Recipe.Inputs[i].Item;
                    int have = Stock(room, PartRole.Input, item, items, available: true), need = batch.InCount(i);
                    string line = $"{item.Name.ToLowerInvariant()} {have}/{need}";
                    if (have < need && !short_.Any(s => s.StartsWith(item.Name.ToLowerInvariant() + " "))) short_.Add(line);
                }
            }
            return short_.Count > 0 ? $"guild waiting for a full batch: {string.Join(", ", short_)}" : "guild waiting for its crates";
        }
        return "waiting for workers";
    }

    private static bool Pending(Room room, PartRole role) => room.Blueprints.Any(p => p.Role == role);

    /// <summary>Units of an item a colony holds anywhere it may use them (all of them when there is one colony).</summary>
    public static int StockOf(ColonySim sim, Items.ItemType type, int faction)
    {
        if (sim.Factions.Count == 1) return sim.Items.UnitsOf(type);
        int n = 0;
        foreach (var (p, pile) in sim.Items.All)
            if (pile.Type == type && Agents.Needs.Owned(sim, p, faction)) n += pile.Count;
        return n;
    }

    /// <summary>Whether every order of a machine has met its stock limit (it starts no new batch until stock drops below one).</summary>
    public static bool AtLimit(ColonySim sim, Part machine)
    {
        foreach (var o in machine.OrderList)
            if (!AtLimit(sim, machine, o)) return false;
        return machine.OrderList.Count > 0;
    }

    /// <summary>Whether an order has met its stock limit (no batch of it starts until stock drops below it).</summary>
    public static bool AtLimit(ColonySim sim, Part machine, RecipeOrder order)
    {
        if (order.Recipe.Kind != Items.ItemKind.Good) return false;
        int limit = EffectiveLimit(sim, machine, order);
        return limit > 0 && StockOf(sim, order.Recipe.Output, machine.Room.Faction) >= limit;
    }

    /// <summary>
    /// An order's stock limit: its own, or else the colony's for that product (a limit is the colony's, not one machine's:
    /// set on any machine it holds for every machine making the same thing, a machine built later too). A playtest set
    /// planks to 50 at one saw bench and the colony's other benches sawed on to 1500.
    /// </summary>
    public static int EffectiveLimit(ColonySim sim, Part machine, RecipeOrder order) =>
        order.Limit > 0 ? order.Limit : sim.Rooms.LimitOf(machine.Room.Faction, order.Recipe.Output);

    private int _limitsAt = -1;
    private readonly Dictionary<(int Faction, int Item), int> _limits = new();

    /// <summary>A colony's stock limit for a product: the lowest set on any of its machines' orders for it (0: none).</summary>
    public int LimitOf(int faction, Items.ItemType item)
    {
        if (_limitsAt != Version)
        {
            _limitsAt = Version;
            _limits.Clear();
            foreach (var room in _rooms)
                foreach (var p in room.PartList)
                    foreach (var o in p.OrderList)
                        if (o.Limit > 0)
                        {
                            var key = (room.Faction, o.Recipe.Output.Index);
                            _limits[key] = _limits.TryGetValue(key, out var had) ? Math.Min(had, o.Limit) : o.Limit;
                        }
        }
        return _limits.TryGetValue((faction, item.Index), out var v) ? v : 0;
    }

    /// <summary>Sets the stock limit (0: none) of the order the machine is on.</summary>
    public void SetLimit(Part machine, int limit)
    {
        if (machine.Recipe is { } r) SetLimit(machine, r, limit);
    }

    /// <summary>
    /// Sets the colony's stock limit (0: none) for what an order makes: on this machine's order and on every order of the
    /// colony's machines making the same thing. False if the machine has no such order.
    /// </summary>
    public bool SetLimit(Part machine, Recipe recipe, int limit)
    {
        if (machine.OrderOf(recipe) is null) return false;
        limit = Math.Max(0, limit);
        foreach (var room in _rooms)
        {
            if (room.Faction != machine.Room.Faction) continue;
            foreach (var p in room.PartList)
                foreach (var o in p.OrderList)
                    if (o.Recipe.Output == recipe.Output && o.Recipe.Kind == recipe.Kind) o.Limit = limit;
        }
        Version++;
        return true;
    }

    /// <summary>
    /// The output crate a batch of <paramref name="product"/> goes to: one already holding it with room, else an empty
    /// one, but only while enough empty crates stay free for the room's other products that hold none yet (as input
    /// crates do). Without that, the busiest machine's product took every crate that came free and the others never
    /// ran (found by a playtest: planks in the crates meant for furniture).
    /// </summary>
    public static TilePos? OutputCrateFor(Room room, Items.ItemType product, int count, Items.ItemPiles items, Func<TilePos, bool> usable, TilePos? near = null)
    {
        var crates = room.PartsWithRole(PartRole.Output).Select(c => c.Cells[0]).Where(usable).ToList();
        foreach (var c in crates)
            if (items.TryGet(c, out var pile) && pile.Type == product && items.RoomAt(c, product) >= count) return c;
        // An empty crate: the one nearest the machine, so each machine's goods gather by it (not the room's first crate).
        var empty = crates.Where(c => !items.TryGet(c, out _)).ToList();
        if (near is { } at)
            empty = empty.OrderBy(c => Math.Abs(c.X - at.X) + Math.Abs(c.Y - at.Y) + 2 * Math.Abs(c.Z - at.Z)).ThenBy(Order).ToList();
        if (empty.Count == 0) return null;
        int othersWithout = room.PartsWithRole(PartRole.Machine)
            .SelectMany(m => m.OrderList).Where(o => o.Recipe.Kind == Items.ItemKind.Good && o.Recipe.Output != product).Select(o => o.Recipe.Output).Distinct()
            .Count(o => !room.PartsWithRole(PartRole.Output).Any(c => items.TryGet(c.Cells[0], out var p) && p.Type == o));
        return empty.Count > othersWithout && items.RoomAt(empty[0], product) >= count ? empty[0] : null;
    }

    /// <summary>Units of <paramref name="type"/> in the room's crates with the given role.</summary>
    public static int Stock(Room room, PartRole role, Items.ItemType type, Items.ItemPiles items, bool available = false)
    {
        int n = 0;
        foreach (var crate in room.PartsWithRole(role))
            if (items.TryGet(crate.Cells[0], out var pile) && pile.Type == type) n += available ? pile.Available : pile.Count;
        return n;
    }

    // ---- Efficiency ------------------------------------------------------------------------------------

    /// <summary>
    /// 1 + for each auxiliary family (tools, light): the average bonus over the room's machine tiles. Each
    /// auxiliary covers <see cref="PartInfo.Coverage"/> machine tiles with its <see cref="PartInfo.Bonus"/>;
    /// the best ones are assigned first, so extra or lesser auxiliaries never hurt, and coverage beyond the
    /// machine area adds nothing. Auxiliaries scale with the factory instead of stacking.
    /// </summary>
    public static float Efficiency(Room room)
    {
        int machineTiles = 0;
        foreach (var p in room.PartList)
            if (p.Built && p.Role == PartRole.Machine) machineTiles += p.Cells.Length;
        if (machineTiles == 0) return 1f;

        var aux = new List<(PartType Type, float Bonus, int Coverage)>();
        foreach (var p in room.PartList)
            if (p.Built && p.Role == PartRole.Auxiliary) aux.Add((p.Type, PartInfo.Bonus(p.Type, p.Size), PartInfo.Coverage(p.Type, p.Size)));
        aux.Sort((a, b) => a.Type != b.Type ? a.Type.Index.CompareTo(b.Type.Index) : b.Bonus.CompareTo(a.Bonus));

        float e = 1f, sum = 0f;
        int remaining = 0;
        PartType? family = null;
        foreach (var (type, bonus, coverage) in aux)
        {
            if (type != family)
            {
                e += sum / machineTiles;
                (family, sum, remaining) = (type, 0f, machineTiles);
            }
            int covered = Math.Min(coverage, remaining);
            sum += bonus * covered;
            remaining -= covered;
        }
        return e + sum / machineTiles;
    }

    // ---- Snapshot -----------------------------------------------------------------------------------------

    /// <summary>Rebuilds the cell maps from the rooms (in room, then cell order), as a loaded copy builds them.</summary>
    internal void Settle()
    {
        foreach (var room in _rooms) Net.SnapIO.Compact(room.CellSet);
        Reindex();
    }

    private void Reindex()
    {
        _cellRoom.Clear();
        _cellPart.Clear();
        foreach (var room in _rooms)
        {
            foreach (var c in room.CellSet) _cellRoom[c] = room;
            foreach (var part in room.PartList)
                foreach (var c in part.Cells) _cellPart[c] = part;
        }
    }

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_rooms.Count);
        foreach (var room in _rooms)
        {
            w.Write(room.Id);
            w.Write(room.Faction);
            w.Write(room.Type.Id);
            w.Write(room.CellSet.Count);
            foreach (var c in room.CellSet) Net.SnapIO.Write(w, c);
            w.Write(room.PartList.Count);
            foreach (var p in room.PartList)
            {
                w.Write(p.Id); w.Write(p.Type.Id); w.Write(p.Size); Net.SnapIO.Write(w, p.Origin); w.Write(p.Rotated);
                w.Write(p.Cells.Length);
                foreach (var c in p.Cells) Net.SnapIO.Write(w, c);
                w.Write(p.Recipe is { } recipe ? p.Type.Recipes.IndexOf(recipe) : -1);
                w.Write(p.ClaimedBy); w.Write(p.Working); w.Write(p.Removed); w.Write(p.Built); w.Write(p.BuilderId);
                w.Write(p.Limit);
                w.Write(p.GuildLeft); w.Write(p.GuildRecipe is { } gr ? p.Type.Recipes.IndexOf(gr) : -1); w.Write(p.GuildUnits);
                Net.SnapIO.Write(w, p.GuildOut);
                w.Write(p.OrderList.Count); // version 42: its orders
                foreach (var o in p.OrderList) { w.Write(p.Type.Recipes.IndexOf(o.Recipe)); w.Write(o.Priority); w.Write(o.Limit); w.Write(o.Credit); }
                w.Write(p.Auto); // version 59: crates the workshop placed itself
            }
            w.Write(room.Chartered); w.Write(room.HandBatches); w.Write(room.GuildBatches);
            w.Write(room.Rank); w.Write(room.Title ?? ""); // version 23: monuments
            w.Write(room.Store); w.Write(room.Made); Net.SnapIO.WriteInts(w, room.PerkLevels); w.Write(room.Keeper); w.Write(room.FestivalUntil); // version 24: stores, perks, keepers, festivals
            w.Write(room.Grandeur); w.Write(room.Great); // version 26: grandeur, great works
            w.Write(room.Won); // version 34: taken in war
            w.Write(room.GuildUnpaid); // version 53: a charter's upkeep unpaid
            w.Write(room.HandCrates); // version 59
        }
        w.Write(_nextRoomId); w.Write(_nextPartId); w.Write(Version); w.Write(InstantBuild);
    }

    internal void SnapLoad(BinaryReader r)
    {
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            int id = r.ReadInt32(), faction = r.ReadInt32();
            string typeId = r.ReadString();
            var room = new Room { Id = id, Faction = faction, Type = Catalog.RoomType(typeId) };
            int cells = r.ReadInt32();
            for (int k = 0; k < cells; k++) room.CellSet.Add(Net.SnapIO.ReadPos(r));
            int parts = r.ReadInt32();
            for (int k = 0; k < parts; k++)
            {
                int pid = r.ReadInt32();
                var type = Catalog.Part(r.ReadString());
                int size = r.ReadInt32();
                var origin = Net.SnapIO.ReadPos(r);
                bool rotated = r.ReadBoolean();
                var pc = new TilePos[r.ReadInt32()];
                for (int c = 0; c < pc.Length; c++) pc[c] = Net.SnapIO.ReadPos(r);
                var part = new Part { Id = pid, Type = type, Size = size, Origin = origin, Rotated = rotated, Cells = pc, Room = room };
                int recipe = r.ReadInt32();
                part.Recipe = recipe >= 0 ? type.Recipes[recipe] : null;
                part.ClaimedBy = r.ReadInt32(); part.Working = r.ReadBoolean(); part.Removed = r.ReadBoolean();
                part.Built = r.ReadBoolean(); part.BuilderId = r.ReadInt32();
                int limit = Net.SnapIO.Before(5) ? 0 : r.ReadInt32();
                if (!Net.SnapIO.Before(19))
                {
                    part.GuildLeft = r.ReadInt32();
                    int gr = r.ReadInt32();
                    part.GuildRecipe = gr >= 0 ? type.Recipes[gr] : null;
                    part.GuildUnits = r.ReadInt32();
                    part.GuildOut = Net.SnapIO.ReadPos(r);
                }
                if (!Net.SnapIO.Before(42))
                {
                    // Version 42: several recipes a machine, by priority.
                    int orders = r.ReadInt32();
                    if (orders > 0) part.OrderList.Clear();
                    for (int o = 0; o < orders; o++)
                    {
                        var order = new RecipeOrder(type.Recipes[r.ReadInt32()]) { Priority = r.ReadInt32(), Limit = r.ReadInt32() };
                        order.Credit = r.ReadInt32();
                        part.OrderList.Add(order);
                    }
                }
                else if (part.Recipe is { } only && part.OrderOf(only) is { } single) single.Limit = limit;
                if (!Net.SnapIO.Before(59)) part.Auto = r.ReadBoolean();
                else if (PartInfo.IsCrate(type)) part.Built = true; // crates are free now: one planned before stands
                room.PartList.Add(part);
            }
            if (!Net.SnapIO.Before(19))
            {
                room.Chartered = r.ReadBoolean(); room.HandBatches = r.ReadInt32(); room.GuildBatches = r.ReadInt32();
            }
            if (!Net.SnapIO.Before(23))
            {
                room.Rank = r.ReadInt32();
                string title = r.ReadString();
                room.Title = title.Length > 0 ? title : null;
            }
            if (!Net.SnapIO.Before(24))
            {
                room.Store = r.ReadInt32(); room.Made = r.ReadInt32(); room.PerkLevels = Net.SnapIO.ReadInts(r);
                room.Keeper = r.ReadInt32(); room.FestivalUntil = r.ReadInt64();
            }
            if (!Net.SnapIO.Before(26)) { room.Grandeur = r.ReadInt32(); room.Great = r.ReadBoolean(); }
            if (!Net.SnapIO.Before(34)) room.Won = r.ReadBoolean();
            if (!Net.SnapIO.Before(54)) room.GuildUnpaid = r.ReadBoolean();
            if (!Net.SnapIO.Before(59)) room.HandCrates = r.ReadBoolean();
            _rooms.Add(room);
        }
        _nextRoomId = r.ReadInt32(); _nextPartId = r.ReadInt32(); Version = r.ReadInt32(); InstantBuild = r.ReadBoolean();
        Reindex();
    }
}
