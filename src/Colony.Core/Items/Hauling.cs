using Colony.Core.Industry;
using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Items;

/// <summary>One trip: carry <see cref="Amount"/> units of <see cref="Type"/> from one cell to another.</summary>
public readonly record struct HaulPlan(TilePos Source, TilePos Destination, ItemType Type, int Amount);

/// <summary>What a cell holding items is for, which decides where haulers take things from and to.</summary>
public enum StorageRole : byte
{
    /// <summary>Lying around: haul to storage (or straight to a factory that wants it).</summary>
    Loose,
    /// <summary>Stockpile zone: stays unless a factory wants it.</summary>
    Stockpile,
    /// <summary>Factory input crate: filled with the room's input, never emptied by haulers.</summary>
    Input,
    /// <summary>Factory output crate: products to be taken away (to stockpiles or other factories).</summary>
    Output,
    /// <summary>Building materials on a blueprint's footprint: stays until a builder uses it.</summary>
    Construction,
}

/// <summary>
/// Chooses haul trips, in priority order:
/// <list type="number">
/// <item>Demand: factory input crates with room pull their room's input from loose piles, stockpiles or other
/// factories' output crates (this is what links factories together; conveyor belts too: <see cref="Transport.Conveyors"/>).</item>
/// <item>Supply: loose piles and output crates go to the nearest stockpile cell with room.</item>
/// </list>
/// Linear scans over piles, crates and stockpile cells: fine for thousands of each; a spatial index is the
/// upgrade path once colonies get industrial-scale stockpiles.
/// </summary>
public static class Hauling
{
    private const int Considered = 3;
    /// <summary>Levels tried, nearest first, for free floor to set down goods in a plan's way when no stockpile has room.</summary>
    private static readonly int[] ClearLevels = [0, -1, 1, -2, 2];

    /// <summary>Role of the pile at <paramref name="p"/>. Wrong goods in an input crate count as loose (cleared out), and so
    /// (given <paramref name="items"/>) does a second crate of one input while another input has none (<see cref="Surplus"/>).</summary>
    public static StorageRole RoleOf(TilePos p, ItemType type, Stockpiles stockpiles, Rooms rooms, Orders.Constructions? sites = null, ItemPiles? items = null)
    {
        if (sites is not null && sites.IsSite(p, type)) return StorageRole.Construction;
        if (sites?.Keeps?.Invoke(p, type) == true) return StorageRole.Input; // a conveyor hopper: its belt takes it
        if (sites?.At(p) is not null) return StorageRole.Loose; // wrong material in a structure's cell
        var part = rooms.PartAt(p);
        if (part is { Built: false }) return part.Cost.Material == type ? StorageRole.Construction : StorageRole.Loose;
        if (part?.Role == PartRole.Input) return part.Room.Needs(type) && (items is null || !Surplus(part, type, items)) ? StorageRole.Input : StorageRole.Loose;
        if (part?.Role == PartRole.Output) return StorageRole.Output;
        // A trade depot's deliveries are its owner's (only its haulers take them: see Ours) and go on to its stockpiles.
        if (!stockpiles.Contains(p) || stockpiles.IsDepot(p)) return StorageRole.Loose;
        // Goods a stockpile no longer takes (its filter changed) are hauled out like loose ones.
        return stockpiles.ZoneAt(p) is { } zone && !zone.Accepts(type) ? StorageRole.Loose : StorageRole.Stockpile;
    }

    /// <summary>
    /// What each stockpile holds and has room for, gathered once per search: its count of each item (for caps), whether
    /// it has an empty cell, and the items it has a part-filled stack of.
    /// </summary>
    private sealed class StoreView
    {
        private readonly Dictionary<int, (int Empty, HashSet<ushort> Partial, Dictionary<ushort, int> Held)> _zones = new();
        private readonly List<Stockpile> _list;

        public StoreView(Stockpiles stockpiles, ItemPiles items, Orders.Constructions? sites, int faction)
        {
            _list = stockpiles.Zones(faction).ToList();
            foreach (var z in _list) _zones[z.Id] = (0, new HashSet<ushort>(), new Dictionary<ushort, int>());
            foreach (var z in _list)
            {
                var (empty, partial, held) = _zones[z.Id];
                foreach (var c in stockpiles.CellsOf(z))
                {
                    if (sites?.Holds(c) == true) continue;
                    if (!items.TryGet(c, out var p)) { empty++; continue; }
                    held[p.Type.Index] = held.GetValueOrDefault(p.Type.Index) + p.Count + p.Incoming;
                    if (items.RoomAt(c, p.Type) > 0) partial.Add(p.Type.Index);
                }
                _zones[z.Id] = (empty, partial, held);
            }
        }

        /// <summary>Units of the item in all the colony's stockpiles (with what is on its way there).</summary>
        public int Stored(ItemType type)
        {
            int n = 0;
            foreach (var z in _list) n += _zones[z.Id].Held.GetValueOrDefault(type.Index);
            return n;
        }

        /// <summary>How many more of the item the stockpile takes (its filter and cap).</summary>
        public int Takes(Stockpile z, ItemType type) => _zones.TryGetValue(z.Id, out var s) ? z.Takes(type, s.Held.GetValueOrDefault(type.Index)) : 0;

        /// <summary>Whether a stockpile of better priority than <paramref name="priority"/> takes the item and has room for it.</summary>
        public bool BetterHome(int priority, ItemType type)
        {
            foreach (var z in _list)
            {
                if (z.Priority >= priority || Takes(z, type) <= 0) continue;
                var s = _zones[z.Id];
                if (s.Empty > 0 || s.Partial.Contains(type.Index)) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Offers the stockpile cells that would take <paramref name="type"/> from <paramref name="src"/>: of stockpiles that
    /// accept it (under their cap, within their reach unless <paramref name="anyReach"/>), better than
    /// <paramref name="worseThan"/>, best priority first, then nearest.
    /// </summary>
    private static void OfferStores(Nearest<(TilePos Cell, int Room)> dest, StoreView view, Stockpiles stockpiles, ItemPiles items,
        Connectivity connectivity, Orders.Constructions? sites, TilePos src, ItemType type, int worseThan, int faction, int component, bool anyReach = false)
    {
        foreach (var cell in stockpiles.Cells)
        {
            if (stockpiles.ZoneAt(cell) is not { } zone || zone.Priority >= worseThan) continue; // depots keep room for deliveries
            if (faction != Owners.Any && zone.Faction != faction) continue;
            if (sites?.Holds(cell) == true || connectivity.ComponentOf(cell) != component) continue; // a rack or floor going up here wants only its materials
            int take = view.Takes(zone, type);
            if (take <= 0 || !anyReach && !zone.InReach(src, cell)) continue;
            int space = Math.Min(items.RoomAt(cell, type), take);
            if (space > 0) dest.Offer(zone.Priority * (1L << 52) + Dist(cell, src), (cell, space), cell);
        }
    }

    public static List<HaulPlan> Plans(ItemPiles items, Stockpiles stockpiles, Rooms rooms, Connectivity connectivity,
        TilePos from, int component, IReadOnlySet<TilePos>? exclude = null, Orders.Constructions? sites = null, int faction = 0,
        Transport.Conveyors? belts = null, ColonySim? sim = null)
    {
        var plans = new List<HaulPlan>();
        bool Usable(TilePos p) => (exclude is null || !exclude.Contains(p)) && connectivity.ComponentOf(p) == component;
        // Goods a hauler of this colony may take: loose (anyone's), or in its own stockpiles and rooms.
        // Loose goods by a site of a people at war with it are left lying (see Wars.Perilous).
        bool Ours(TilePos p) => faction == Owners.Any || (!stockpiles.Contains(p) || stockpiles.OwnerOf(p) == faction) && (rooms.PartAt(p) is not { } part || part.Room.Faction == faction)
            && (sim is null || stockpiles.Contains(p) || rooms.PartAt(p) is not null || !sim.Civs.Wars.Perilous(sim, faction, p));

        // 0. Clearing: goods lying on a blueprint's footprint that aren't its material block its delivery (a cell holds
        // one kind of item), so they go first: to the nearest stockpile with room, else to a free floor cell nearby.
        // Found by a playtest: crates planned on dig rubble waited for days, as those piles were rarely among the few
        // loose piles a hauler considers.
        var blocked = new Nearest<(TilePos Cell, ItemPile Pile)>(Considered);
        void Blocked(TilePos c, ItemType material)
        {
            // (Another blueprint sharing the cell may be waiting on that very pile: then it isn't in the way.)
            if (items.TryGet(c, out var pile) && pile.Type != material && pile.Available > 0 && Usable(c) && Ours(c) && sites?.IsSite(c, pile.Type) != true)
                blocked.Offer(Dist(c, from), (c, pile), c);
        }
        foreach (var room in rooms.All)
        {
            if (faction != Owners.Any && room.Faction != faction) continue;
            foreach (var bp in room.Blueprints)
                foreach (var c in bp.Cells) Blocked(c, bp.Cost.Material);
            // An input crate holding what its room doesn't need, or a second crate of one input while another input has none
            // (see Surplus): emptied even with the stores full (onto free floor nearby), so its machines get their inputs.
            foreach (var crate in room.PartsWithRole(PartRole.Input))
                if (crate.Built && items.TryGet(crate.Cells[0], out var held) && held.Available > 0 && Usable(crate.Cells[0]) && Surplus(crate, held.Type, items))
                    blocked.Offer(Dist(crate.Cells[0], from), (crate.Cells[0], held), crate.Cells[0]);
            // An output crate holding what none of its machines makes (set down there): cleared even with the stores full,
            // or its machine never stores another batch (a millstone's crate of spilt grain starved a playtest colony).
            foreach (var crate in room.PartsWithRole(PartRole.Output))
                if (crate.Built && items.TryGet(crate.Cells[0], out var odd) && odd.Available > 0 && Usable(crate.Cells[0]) && room.Count(PartRole.Machine) > 0 && !Makes(room, odd.Type)
                    && !(sim is not null && belts?.Drains(sim, crate.Cells[0], odd) == true))
                    blocked.Offer(Dist(crate.Cells[0], from), (crate.Cells[0], odd), crate.Cells[0]);
        }
        if (sites is not null)
            foreach (var bp in sites.All)
                if (faction == Owners.Any || bp.Faction == faction) Blocked(bp.Cell, bp.Cost.Material);
        StoreView? view = null;
        StoreView View() => view ??= new StoreView(stockpiles, items, sites, faction);
        foreach (var (src, pile) in blocked.Items)
        {
            var dest = new Nearest<(TilePos Cell, int Room)>(1);
            // A surplus crate's goods go first into the crate of theirs that stays, if it has room.
            if (rooms.PartAt(src) is { Role: PartRole.Input } surplus)
                foreach (var c in surplus.Room.PartsWithRole(PartRole.Input))
                {
                    var cell = c.Cells[0];
                    if (c == surplus || !items.TryGet(cell, out var kept) || kept.Type != pile.Type || items.RoomAt(cell, pile.Type) <= 0 || !Usable(cell)) continue;
                    dest.Offer(0, (cell, items.RoomAt(cell, pile.Type)), cell);
                    break;
                }
            if (!dest.Items.Any())
                OfferStores(dest, View(), stockpiles, items, connectivity, sites, src, pile.Type, int.MaxValue, faction, component, anyReach: true); // in the way: any reach
            if (!dest.Items.Any())
                // No stockpile room: set it down on free floor beside the footprint, never on another plan's site (it would
                // be in that one's way, and haulers carried logs back and forth between two decks' sites: a player). An upper
                // storey is all sites, so the levels below and above are tried too.
                foreach (int dz in ClearLevels)
                for (int r = 1; r <= 8 && !dest.Items.Any(); r++)
                for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    var c = src.Offset(dx, dy, dz);
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r || !Usable(c) || items.TryGet(c, out _) || rooms.PartAt(c) != null || sites?.Holds(c) == true) continue;
                    dest.Offer(Dist(c, src), (c, ItemInfo.StackLimit(pile.Type)), c);
                }
            foreach (var (cell, space) in dest.Items)
                plans.Add(new HaulPlan(src, cell, pile.Type, Math.Min(Math.Min(pile.Available, space), ItemInfo.CarryLimit(pile.Type))));
        }

        // 1. Demand: input crates that want their machines' inputs.
        // (The workshop asking, by room id, decides which stockpiles it may draw from; -1: a structure, any.)
        // Only goods some pile could supply compete for the few demands considered: blueprints wanting planks nobody had
        // took all three slots nearest the haulers, and a saw horse beside them waited forever on logs the stores held
        // plenty of (a player's colony stood idle, so it never made the planks either).
        HashSet<ushort>? supplied = null;
        bool Supplied(ItemType type)
        {
            if (supplied is null)
            {
                supplied = new HashSet<ushort>();
                foreach (var (p, pile) in items.All)
                    if (pile.Available > 0 && !supplied.Contains(pile.Type.Index) && Usable(p) && Ours(p)
                        && RoleOf(p, pile.Type, stockpiles, rooms, sites, items) is not (StorageRole.Input or StorageRole.Construction))
                        supplied.Add(pile.Type.Index);
            }
            return supplied.Contains(type.Index);
        }
        var demands = new Nearest<(TilePos Cell, ItemType Type, int Room, int Workshop)>(Considered);
        foreach (var room in rooms.All)
        {
            if (faction != Owners.Any && room.Faction != faction) continue;
            bool hungry = room.Type.IsFolk && sim is not null && (uint)room.Faction < (uint)sim.Factions.Count && sim.Factions[room.Faction].Society.FoodShort;
            foreach (var (cell, type, space) in InputDemands(room, items, Supplied))
                if (!(hungry && Agents.Needs.IsFood(type)) && Usable(cell) && Supplied(type)) demands.Offer(Dist(cell, from), (cell, type, space, room.Id)); // short of food: the halls go without, the colonists eat first
            // Blueprints want their materials, spread over their footprint (one pile per cell).
            foreach (var bp in room.Blueprints)
            {
                var (material, cost) = bp.Cost;
                int need = cost;
                foreach (var c in bp.Cells)
                    if (items.TryGet(c, out var pile) && pile.Type == material) need -= pile.Count + pile.Incoming;
                if (need <= 0 || !Supplied(material)) continue;
                foreach (var c in bp.Cells)
                {
                    int space = Math.Min(items.RoomAt(c, material), need);
                    if (space <= 0 || !Usable(c)) continue;
                    demands.Offer(Dist(c, from), (c, material, space, room.Id));
                    break;
                }
            }
        }
        // Structure blueprints (walls, wheels, pumps, conveyor tiles) want their material at their site; blueprints sharing
        // a site (the tiles of a conveyor lift, built from the ground under it) are summed, so it is brought in one go.
        if (sites is not null)
        {
            var wanted = new Dictionary<(TilePos Cell, ushort Type), int>();
            var order = new List<(TilePos Cell, ItemType Type)>();
            foreach (var bp in sites.All)
            {
                if (faction != Owners.Any && bp.Faction != faction) continue;
                var (material, cost) = bp.Cost;
                var key = (bp.Cell, material.Index);
                if (!wanted.TryGetValue(key, out int sum)) order.Add((bp.Cell, material));
                wanted[key] = sum + cost;
            }
            foreach (var (cell, material) in order)
            {
                int need = wanted[(cell, material.Index)];
                if (items.TryGet(cell, out var pile)) need = pile.Type == material ? need - pile.Count - pile.Incoming : 0;
                int space = Math.Min(items.RoomAt(cell, material), need);
                if (space > 0 && Usable(cell) && Supplied(material)) demands.Offer(Dist(cell, from), (cell, material, space, -1));
            }
        }
        // Conveyor hoppers want what their belts' sinks take: from the stockpile they load from (-2 - its id), or loose goods nearby.
        if (belts is not null)
            foreach (var (_, cell, type, space, store) in belts.HopperDemands(faction))
            {
                int room = Math.Min(space, items.RoomAt(cell, type));
                if (room > 0 && Usable(cell) && Supplied(type)) demands.Offer(Dist(cell, from), (cell, type, room, store >= 0 ? -2 - store : -1_000_000));
            }
        foreach (var (cell, type, space, workshop) in demands.Items)
        {
            // The source that moves the most per step walked: a full load a little further beats a crumb next door
            // (thousands of small piles lie about once a colony is big; nearest-first sent haulers off for one log at a time).
            int load = Math.Max(1, Math.Min(space, ItemInfo.CarryLimit(type)));
            var source = new Nearest<(TilePos Pos, int Available)>(1);
            foreach (var (p, pile) in items.All)
            {
                if (pile.Type != type || pile.Available <= 0 || !Usable(p) || !Ours(p)) continue;
                var role = RoleOf(p, pile.Type, stockpiles, rooms, sites, items);
                if (role is StorageRole.Input or StorageRole.Construction) continue;
                if (workshop == -1_000_000 && (role != StorageRole.Loose || Math.Max(Math.Abs(p.X - cell.X), Math.Abs(p.Y - cell.Y)) > Transport.Conveyors.HopperReach)) continue; // a hopper on open ground: loose goods round it
                if (workshop <= -2 && workshop > -1_000_000 && stockpiles.ZoneAt(p)?.Id != -2 - workshop) continue; // a hopper by a stockpile: from that stockpile
                if (workshop >= 0 && stockpiles.ZoneAt(p) is { } store && !store.Lets(workshop)) continue; // a stockpile closed to this workshop
                if (role == StorageRole.Output && belts?.Serves(p, cell) == true) continue; // a belt carries it there
                source.Offer((Dist(p, cell) + 1) * load / Math.Min(load, pile.Available), (p, pile.Available));
            }
            foreach (var (src, available) in source.Items)
                plans.Add(new HaulPlan(src, cell, type, Math.Min(Math.Min(available, space), ItemInfo.CarryLimit(type))));
        }

        // 2. Supply: loose piles, output crates and goods a stockpile no longer takes, to the stockpile that takes them
        // (best priority first, then nearest; within its reach and under its cap). Goods already stored move up to a
        // stockpile of better priority that takes them and has room.
        if (stockpiles.Count == 0) return plans;
        var sources = new Nearest<(TilePos Pos, ItemPile Pile, int Priority)>(Considered);
        // Dig stone is left where it falls once the stores hold plenty (it still goes straight to builds and crates that
        // want it, step 1, and out of a blueprint's way, step 0): a deep mine otherwise had its haulers carry every
        // other dug tile up the shaft, over half their time (a playtest).
        bool stoneFull = View().Stored(ItemType.Stone) >= Balance.StoneStoreEnough;
        foreach (var (p, pile) in items.All)
        {
            if (pile.Available <= 0 || !Usable(p) || !Ours(p)) continue;
            var role = RoleOf(p, pile.Type, stockpiles, rooms, sites, items);
            if (stoneFull && role == StorageRole.Loose && pile.Type == ItemType.Stone && !stockpiles.Contains(p)) continue;
            if (role == StorageRole.Output && sim is not null && belts?.Drains(sim, p, pile) == true) continue; // a belt empties this crate
            if (role is StorageRole.Loose or StorageRole.Output) sources.Offer(Dist(p, from), (p, pile, int.MaxValue));
            else if (role == StorageRole.Stockpile && stockpiles.ZoneAt(p) is { } home && home.Priority > 1 && View().BetterHome(home.Priority, pile.Type))
                sources.Offer(Dist(p, from), (p, pile, home.Priority));
        }
        foreach (var (src, pile, worseThan) in sources.Items)
        {
            var dest = new Nearest<(TilePos Cell, int Room)>(1);
            OfferStores(dest, View(), stockpiles, items, connectivity, sites, src, pile.Type, worseThan, faction, component);
            foreach (var (cell, space) in dest.Items)
                plans.Add(new HaulPlan(src, cell, pile.Type, Math.Min(Math.Min(pile.Available, space), ItemInfo.CarryLimit(pile.Type))));
        }
        return plans;
    }

    /// <summary>
    /// Deliveries a room's input crates want: for each input its machines need (see <see cref="Room.InputNeeds"/>)
    /// still short of its target, a crate already holding it with room, or else an empty crate. Each needed input
    /// that has no crate yet keeps one empty crate set aside, so one input can't fill every crate and starve the
    /// others. Inputs nothing could supply now (<paramref name="supplied"/>) are passed over and set no crate aside: a
    /// carpentry's two empty crates were kept for planks and cloth nobody had, so its saw horse never got the logs that
    /// would have made the planks.
    /// </summary>
    public static IEnumerable<(TilePos Cell, ItemType Type, int Space)> InputDemands(Room room, ItemPiles items, Func<ItemType, bool>? supplied = null)
    {
        var needs = room.InputNeeds();
        var crates = room.PartsWithRole(PartRole.Input).Select(c => c.Cells[0]).ToList();
        bool HasCrate(ItemType t) => crates.Any(c => items.TryGet(c, out var p) && p.Type == t);
        // Counted over every input, those nobody can supply too, as Surplus counts them: counting only the suppliable ones,
        // a second crate of berries was filled into the crate kept for bread, Surplus cleared it out again, and haulers
        // carried a market's berries back and forth all day (a player).
        int crateless = needs.Count(n => !HasCrate(n.Item));
        if (supplied is not null) needs = needs.FindAll(n => supplied(n.Item));
        if (needs.Count == 0) yield break;
        var empty = crates.Where(c => !items.TryGet(c, out _)).ToList();
        foreach (var (type, wanted) in needs)
        {
            int have = 0;
            TilePos? withRoom = null;
            bool first = true;
            foreach (var c in crates)
            {
                if (!items.TryGet(c, out var p) || p.Type != type) continue;
                have += p.Count + p.Incoming;
                // A second crate of this input isn't topped up while another input has no crate (it is being cleared for it).
                if (withRoom is null && items.RoomAt(c, type) > 0 && (first || crateless <= empty.Count)) withRoom = c;
                first = false;
            }
            // Topped up a half load at a time at least (a crate still holding some doesn't call for every unit used).
            if (have >= wanted || have > 0 && wanted - have < Math.Min(wanted, ItemInfo.CarryLimit(type)) / 2) continue;
            bool has = HasCrate(type);
            if (withRoom is null && empty.Count > 0 && (!has || empty.Count > crateless))
            {
                withRoom = empty[0];
                empty.RemoveAt(0);
                if (!has) crateless--;
            }
            if (withRoom is { } cell) yield return (cell, type, Math.Min(items.RoomAt(cell, type), wanted - have));
        }
    }

    /// <summary>Whether one of a room's machines makes this (its output crates are for that).</summary>
    private static bool Makes(Room room, ItemType type) => room.Makes(type);

    /// <summary>
    /// Whether an input crate is in the way: one input's second (an earlier crate of the room holds the same), or holding
    /// what the room doesn't need, while another input its machines need has no crate and none stands empty. Then it is
    /// cleared (into the input's first crate, else the stores, else free floor nearby) and the crateless input gets it.
    /// Without this a kitchen whose flour crate ran dry and was refilled with grain baked nothing ever again, its flour
    /// piling up in the millstone's crate while the colony starved (a playtest).
    /// </summary>
    internal static bool Surplus(Part crate, ItemType type, ItemPiles items)
    {
        var crates = crate.Room.PartsWithRole(PartRole.Input);
        bool earlier = false;
        foreach (var c in crates)
        {
            if (c == crate) break;
            if (items.TryGet(c.Cells[0], out var p) && p.Type == type) { earlier = true; break; }
        }
        if (!earlier && crate.Room.Needs(type)) return false; // its input's only crate (goods it doesn't need at all count too)
        foreach (var c in crates)
            if (c.Built && !items.TryGet(c.Cells[0], out _)) return false; // an empty crate stands ready for the crateless
        foreach (var (need, _) in crate.Room.InputNeeds())
        {
            bool has = false;
            foreach (var c in crates)
                if (items.TryGet(c.Cells[0], out var p) && p.Type == need) { has = true; break; }
            if (!has) return true;
        }
        return false;
    }

    private static long Dist(TilePos a, TilePos b)
    {
        long dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
        return dx * dx + dy * dy + 4 * dz * dz;
    }

    /// <summary>
    /// Keeps the <c>k</c> nearest offers. Ties are broken by a cell key when one is given (for sets whose
    /// iteration order must not matter), otherwise by arrival order (for deterministically ordered sources).
    /// </summary>
    private sealed class Nearest<T>(int k)
    {
        private readonly List<(long Dist, long Tie, T Item)> _best = new(k + 1);

        public void Offer(long dist, T item, TilePos? tieCell = null)
        {
            long tie = tieCell is { } c ? ((long)c.Z << 40) | ((long)c.Y << 20) | (uint)c.X : 0;
            if (_best.Count == k && (dist, tie).CompareTo((_best[^1].Dist, _best[^1].Tie)) >= 0) return;
            int at = _best.FindIndex(b => (b.Dist, b.Tie).CompareTo((dist, tie)) > 0);
            _best.Insert(at < 0 ? _best.Count : at, (dist, tie, item));
            if (_best.Count > k) _best.RemoveAt(_best.Count - 1);
        }

        public IEnumerable<T> Items => _best.Select(b => b.Item);
    }
}
