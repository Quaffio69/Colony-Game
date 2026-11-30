using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>One need of a folk tier: the goods that meet it (preferred first) and how much a folk uses a day.</summary>
public sealed class FolkNeed
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required IReadOnlyList<ItemType> Items { get; init; }
    /// <summary>The tier that adds it.</summary>
    public required int Tier { get; init; }
    /// <summary>Units (meals, for food) a folk uses a day, in thousandths.</summary>
    public required int PerDayMilli { get; init; }
    /// <summary>Met by food: counted in meals, not units.</summary>
    public bool Food { get; init; }
    /// <summary>Index in <see cref="Folk.Needs"/> (every tier's needs in order).</summary>
    public int Index { get; internal set; }
}

/// <summary>A folk tier (Commoners, Artisans...): the needs it adds and what its colonists have learned.</summary>
public sealed class FolkTier
{
    public required int Index { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required IReadOnlyList<FolkNeed> Needs { get; init; }
    /// <summary>Education of the colonists a hall of this tier sends.</summary>
    public int Education { get; init; }
    /// <summary>sRGB colour as 0xRRGGBB (the tier's folk and banner).</summary>
    public uint Color { get; init; }
}

/// <summary>A hall and the folk who live in it: a district, with its tier and how well each need is met.</summary>
public sealed class FolkDistrict
{
    public required Room Room { get; set; }
    /// <summary>Folk living here, in hundredths (<see cref="Folk.Unit"/>).</summary>
    public int Units { get; internal set; }
    public int Count => Units / Folk.Unit;
    /// <summary>How many folk it houses: <see cref="Balance.FolkPerCell"/> a floor cell.</summary>
    public int Capacity => Room.Cells.Count * Balance.FolkPerCell;
    internal int CapacityUnits => Capacity * Folk.Unit;
    public int Tier { get; internal set; }
    public FolkTier TierInfo => Catalog.FolkTiers[Tier];
    /// <summary>Per need (<see cref="Folk.Needs"/>): how well it has been met, smoothed over days (0..1).</summary>
    public float[] Met { get; } = new float[Folk.Needs.Count];
    /// <summary>Per need: thousandths of a unit owed (carried to the next day).</summary>
    internal readonly int[] Owed = new int[Folk.Needs.Count];
    /// <summary>The worst-met need up to the next tier: what holds the hall back (-1: nothing).</summary>
    public int HeldBy { get; internal set; } = -1;
    /// <summary>Days running the next tier's needs were met, or a need of this tier was not.</summary>
    public int RiseDays { get; internal set; }
    public int FallDays { get; internal set; }
    internal int RecruitDays;
    /// <summary>Folk of this hall at work in guilds (derived each tick by <see cref="Guilds"/>).</summary>
    public int Employed { get; internal set; }
    /// <summary>Its lowest cell (level, row, column): followed when halls merge or split.</summary>
    internal TilePos Anchor;

    /// <summary>Whether a need counts here: the needs of its tier and below, and the next tier's it reaches for.</summary>
    public bool Wants(FolkNeed need) => need.Tier <= Tier + 1;

    /// <summary>Average of how well its tier's needs are met (0..1).</summary>
    public float Satisfaction
    {
        get
        {
            float sum = 0;
            int n = 0;
            foreach (var need in Folk.Needs)
                if (need.Tier <= Tier) { sum += Met[need.Index]; n++; }
            return n == 0 ? 1 : sum / n;
        }
    }

    internal FolkDistrict()
    {
        foreach (var need in Folk.Needs)
            if (need.Tier == 0) Met[need.Index] = 1; // a new hall gets the benefit of the doubt
    }
}

/// <summary>
/// The folk: a colony's population beyond its colonists, by the hundred. They aren't agents; they are counts. Each
/// <b>hall</b> (a room of type <see cref="Catalog.Hall"/>) is a district housing <see cref="Balance.FolkPerCell"/> folk a
/// floor cell, and its market crates (input crates, filled by haulers and belts like a workshop's) hold what they use.
/// <para>
/// <b>Flow.</b> Folk on the move are a density on walkable tiles (a flow field, like the mist): newcomers step off the
/// road at the colony's landing and walk downhill on the distance to the nearest hall with room, leavers walk to the
/// road. A tile edge passes at most <see cref="Balance.FolkEdgeRate"/> and a tile holds <see cref="Balance.FolkTransitCap"/>,
/// so a narrow tunnel jams and a wide hall entrance doesn't. The route map is rebuilt from scratch (bounded breadth-first
/// searches, node counts not time) only while folk are moving and the ground or halls changed.
/// </para>
/// <para>
/// <b>Tiers.</b> Once a day each hall uses up its needs from its crates (<see cref="Catalog.FolkTiers"/>: each tier adds
/// needs) and records how well each was met. Every need up to the next tier met well (<see cref="Balance.FolkRise"/>)
/// for a couple of days raises the hall a tier; one need of its tier badly met drops it back. The worst-met need is what
/// holds it back (<see cref="FolkDistrict.HeldBy"/>). A hungry hall loses folk; a well-kept, high-tier colony draws more.
/// </para>
/// <para>
/// <b>What they give.</b> Halls send colonists: one every <see cref="Balance.FolkRecruitDays"/> days from a hall of
/// <see cref="Balance.FolkPerRecruit"/>+ while a home has a free bed, educated as the hall's tier (Artisans send
/// Literates). <see cref="Prosperity"/> (folk x tier) is the colony's score.
/// </para>
/// Deterministic: integer densities, sorted active lists, fixed neighbour order; saved in snapshots (the route map is derived).
/// </summary>
public sealed class Folk
{
    /// <summary>Density units per folk.</summary>
    public const int Unit = 100;
    private const int Far = int.MaxValue;

    /// <summary>Every tier's needs, in tier order.</summary>
    public static IReadOnlyList<FolkNeed> Needs { get; } = AllNeeds();

    private static List<FolkNeed> AllNeeds()
    {
        var all = new List<FolkNeed>();
        foreach (var t in Catalog.FolkTiers)
            foreach (var n in t.Needs) { n.Index = all.Count; all.Add(n); }
        return all;
    }

    public int Faction { get; init; }

    private readonly List<FolkDistrict> _districts = new();
    public IReadOnlyList<FolkDistrict> Districts => _districts;
    public FolkDistrict? DistrictOf(Room room) => _districts.FirstOrDefault(d => d.Room == room);

    /// <summary>Folk (hundredths) waiting on the road to come in.</summary>
    private int _queue;
    /// <summary>Folk on the move kept by position while there is no route map (just loaded, or settled).</summary>
    private readonly Dictionary<TilePos, (int Travel, int Leave)> _loose = new();

    /// <summary>Whether daily waves come (tests switch them off).</summary>
    public bool ArrivalsCome { get; set; } = true;
    public int Arrived { get; private set; }
    public int Departed { get; private set; }
    public int Recruited { get; private set; }
    public int Days { get; private set; }
    /// <summary>Folk x (tier + 1), summed over the halls: the colony's standing.</summary>
    public int Prosperity { get; private set; }
    /// <summary>Bumps when districts, tiers or folk counts change (for views).</summary>
    public int Version { get; private set; }
    /// <summary>Bumps every flow step that moved anyone (for views).</summary>
    public int FlowVersion { get; private set; }

    /// <summary>Folk living in the halls.</summary>
    public int Housed { get { int n = 0; foreach (var d in _districts) n += d.Units; return n / Unit; } }
    public int Capacity { get { int n = 0; foreach (var d in _districts) n += d.Capacity; return n; } }
    /// <summary>Folk on the move (coming in and leaving) and waiting on the road.</summary>
    public int OnTheMove => (MoverUnits(travel: true) + MoverUnits(travel: false)) / Unit;
    public int Waiting => _queue / Unit;
    /// <summary>All the colony's folk: housed, on the way in and waiting at the road (not those leaving).</summary>
    public int Total => (Units + MoverUnits(travel: true) + _queue) / Unit;
    private int Units { get { int n = 0; foreach (var d in _districts) n += d.Units; return n; } }

    // ---- Route map (derived; rebuilt) ---------------------------------------------------------------------

    private TilePos[] _node = [];
    private int _nodes;
    private Dictionary<TilePos, int> _index = new();
    private int[] _adjStart = [], _adj = [], _adjCost = [];
    private int[] _dHall = [], _dGate = [];
    private int[] _travel = [], _leave = [], _nTravel = [], _nLeave = [], _inTravel = [], _inLeave = [];
    private bool[] _listed = [];
    private List<int> _active = new(), _spare = new();
    private bool _graph, _dirty = true;
    private long _builtTick = long.MinValue;
    private int _gate = -1;
    private bool[] _chunkInDomain = [];
    private bool _subscribed;
    private long _seenEdges = -1;
    private int _seenRooms = -1;
    private readonly List<(TilePos To, float Cost)> _moves = new(12);

    /// <summary>Whether the route map reaches the road (folk can come in).</summary>
    public bool RoadOpen => _graph && _gate >= 0 && _dHall[_gate] != Far;
    public int RouteTiles => _graph ? _nodes : 0;

    /// <summary>Folk on the move by tile: (where, coming in, leaving), in hundredths. For views.</summary>
    public IEnumerable<(TilePos Cell, int Travel, int Leave)> Movers()
    {
        if (_graph)
            foreach (int i in _active)
                if (_travel[i] + _leave[i] > 0) yield return (_node[i], _travel[i], _leave[i]);
        foreach (var (p, m) in _loose) yield return (p, m.Travel, m.Leave);
    }

    private int MoverUnits(bool travel)
    {
        int n = 0;
        if (_graph) foreach (int i in _active) n += travel ? _travel[i] : _leave[i];
        foreach (var (_, m) in _loose) n += travel ? m.Travel : m.Leave;
        return n;
    }

    // ---- Ticking ------------------------------------------------------------------------------------------

    internal void Tick(ColonySim sim)
    {
        if (!_subscribed)
        {
            _subscribed = true;
            // A change where the map runs (or anywhere while one is being drawn up) draws it up again.
            sim.World.ChunkChanged += c => { if (_plan != null || (_graph && c < _chunkInDomain.Length && _chunkInDomain[c])) _dirty = true; };
        }
        if (sim.Rooms.Version != _seenRooms) Sync(sim);
        if (sim.World.EdgeRevision != _seenEdges) { _seenEdges = sim.World.EdgeRevision; _dirty = true; }
        if (sim.NeedsEnabled && sim.Tick % Agents.Needs.Day == 0) Daily(sim);
        if (_plan != null) PlanStep(sim);
        if (sim.Tick % Balance.FolkStepTicks == 0) Flow(sim);
    }

    /// <summary>Follows the rooms: a district per hall; folk of a hall that merged move with it, of one that is gone leave.</summary>
    private void Sync(ColonySim sim)
    {
        _seenRooms = sim.Rooms.Version;
        var old = _districts.ToList();
        _districts.Clear();
        foreach (var room in sim.Rooms.All)
        {
            if (!room.Type.IsHall || room.Faction != Faction) continue;
            var d = old.FirstOrDefault(x => x.Room == room) ?? new FolkDistrict { Room = room };
            d.Anchor = Lowest(room);
            _districts.Add(d);
        }
        foreach (var d in old)
        {
            if (_districts.Contains(d) || d.Units == 0) continue;
            if (sim.Rooms.RoomAt(d.Anchor) is { } now && DistrictOf(now) is { } into)
                into.Units += d.Units; // merged into another hall: they come along
            else { Place(d.Anchor, 0, d.Units); Departed += d.Units / Unit; } // the hall is gone: they leave
            d.Units = 0;
        }
        foreach (var d in _districts)
            if (d.Units > d.CapacityUnits)
            {
                Place(d.Anchor, 0, d.Units - d.CapacityUnits); // a shrunken hall: who doesn't fit leaves
                Departed += (d.Units - d.CapacityUnits) / Unit;
                d.Units = d.CapacityUnits;
            }
        foreach (var d in _districts) UpdateWants(sim, d);
        _dirty = true;
        Version++;
    }

    private static TilePos Lowest(Room room)
    {
        TilePos best = default;
        bool any = false;
        foreach (var c in room.Cells)
            if (!any || (c.Z, c.Y, c.X).CompareTo((best.Z, best.Y, best.X)) < 0) { best = c; any = true; }
        return best;
    }

    private static IEnumerable<TilePos> Ordered(Room room) => room.Cells.OrderBy(c => c.Z).ThenBy(c => c.Y).ThenBy(c => c.X);

    /// <summary>Puts folk on the move at a cell (on the route map if it is there, else kept until the next rebuild).</summary>
    private void Place(TilePos at, int travel, int leave)
    {
        if (travel + leave <= 0) return;
        if (_graph && _index.TryGetValue(at, out int i))
        {
            _travel[i] += travel;
            _leave[i] += leave;
            Activate(i, _active);
            return;
        }
        var m = _loose.GetValueOrDefault(at);
        _loose[at] = (m.Travel + travel, m.Leave + leave);
        _dirty = true;
    }

    private void Activate(int i, List<int> into)
    {
        if (_listed[i]) return;
        _listed[i] = true;
        into.Add(i);
    }

    // ---- Days: needs, tiers, arrivals, recruits ------------------------------------------------------------

    private void Daily(ColonySim sim)
    {
        Days++;
        int freeBeds = sim.Factions[Faction].Housing.FreeBeds;
        bool hungry = false;
        foreach (var d in _districts)
        {
            if (d.Units > 0) Consume(sim, d);
            Tiers(sim, d);
            int leaving = 0;
            if (d.Units > 0)
            {
                float food = FoodMet(d), sat = d.Satisfaction;
                if (food < Balance.FolkFall) { leaving = Share(d.Units, Balance.FolkHungryLeave); hungry = true; }
                else if (sat < Balance.FolkFall) leaving = Share(d.Units, Balance.FolkUnhappyLeave);
                if (leaving > 0)
                {
                    LeaveFrom(d, leaving);
                    if (leaving / Unit >= 5)
                        sim.Announce($"{leaving / Unit} folk leave {d.Room.Name}, {(food < Balance.FolkFall ? "hungry" : $"short of {NeedName(d.HeldBy)}")}", Faction);
                }
            }
            if (++d.RecruitDays >= Balance.FolkRecruitDays && d.Count >= Balance.FolkPerRecruit && freeBeds > 0 && Recruit(sim, d))
            {
                d.RecruitDays = 0;
                freeBeds--;
            }
        }
        Arrivals(sim, hungry);
        foreach (var d in _districts) UpdateWants(sim, d);
        int prosperity = 0;
        foreach (var d in _districts) prosperity += d.Count * (d.Tier + 1);
        Prosperity = prosperity;
        Version++;
    }

    private static int Share(int units, float share) => Math.Min(units, Math.Max(Unit, (int)(units * share) / Unit * Unit));

    private static float FoodMet(FolkDistrict d)
    {
        foreach (var n in Needs)
            if (n.Food) return d.Met[n.Index];
        return 1;
    }

    public static string NeedName(int need) => need >= 0 && need < Needs.Count ? Needs[need].Name.ToLowerInvariant() : "nothing";

    /// <summary>A day of a hall's needs, from its market crates (preferred goods first); how well each was met.</summary>
    private void Consume(ColonySim sim, FolkDistrict d)
    {
        var crates = d.Room.PartsWithRole(PartRole.Input).OrderBy(p => p.Id).Select(p => p.Cells[0]).ToList();
        foreach (var need in Needs)
        {
            if (!d.Wants(need)) continue;
            d.Owed[need.Index] += (int)((long)d.Units * need.PerDayMilli / Unit);
            int due = d.Owed[need.Index] / 1000;
            d.Owed[need.Index] -= due * 1000;
            if (due == 0) continue; // a small hall's share rolls over to tomorrow
            int left = due;
            foreach (var item in need.Items)
            {
                int per = need.Food ? Math.Max(1, item.Def.Nutrition) : 1;
                foreach (var c in crates)
                {
                    if (left <= 0) break;
                    if (!sim.Items.TryGet(c, out var pile) || pile.Type != item || pile.Available <= 0) continue;
                    int taken = sim.Items.Consume(c, (left + per - 1) / per);
                    left -= taken * per;
                }
            }
            float met = Math.Clamp((due - Math.Max(0, left)) / (float)due, 0, 1);
            d.Met[need.Index] = d.Met[need.Index] * 0.5f + met * 0.5f;
        }
    }

    /// <summary>Rises a tier when every need up to the next is met well for days; falls back when one of its own isn't.</summary>
    private void Tiers(ColonySim sim, FolkDistrict d)
    {
        int top = Catalog.FolkTiers.Count - 1;
        float worst = float.MaxValue;
        d.HeldBy = -1;
        bool ready = d.Tier < top && d.Units > 0, failing = false;
        foreach (var need in Needs)
        {
            if (!d.Wants(need)) continue;
            float met = d.Met[need.Index];
            if (met < Balance.FolkRise)
            {
                ready = false;
                if (met < worst) { worst = met; d.HeldBy = need.Index; }
            }
            if (need.Tier <= d.Tier && need.Tier > 0 && met < Balance.FolkFall) failing = true;
        }
        d.RiseDays = ready ? d.RiseDays + 1 : 0;
        d.FallDays = failing ? d.FallDays + 1 : 0;
        if (d.RiseDays >= Balance.FolkRiseDays)
        {
            d.Tier++;
            d.RiseDays = 0;
            foreach (var need in Needs)
                if (need.Tier == d.Tier + 1) d.Met[need.Index] = 0; // the new tier reaches for the next
            sim.Announce($"{d.Room.Name} rises to {d.TierInfo.Name}: its {d.Count} folk now want {string.Join(", ", NextNeeds(d))}", Faction);
        }
        else if (d.FallDays >= Balance.FolkFallDays)
        {
            d.Tier--;
            d.FallDays = 0;
            sim.Announce($"{d.Room.Name} falls back to {d.TierInfo.Name}, short of {NeedName(d.HeldBy)}", Faction);
        }
    }

    private static IEnumerable<string> NextNeeds(FolkDistrict d) =>
        d.Tier + 1 < Catalog.FolkTiers.Count ? Catalog.FolkTiers[d.Tier + 1].Needs.Select(n => n.Name.ToLowerInvariant()) : ["nothing more"];

    /// <summary>Folk of a hall set off for the road, spread over its floor.</summary>
    private void LeaveFrom(FolkDistrict d, int units)
    {
        units = Math.Min(units, d.Units);
        d.Units -= units;
        Departed += units / Unit;
        var cells = Ordered(d.Room).ToList();
        int spots = Math.Min(8, cells.Count);
        for (int k = 0; k < spots; k++)
        {
            int part = units / (spots - k) / Unit * Unit;
            if (k == spots - 1) part = units;
            Place(cells[k * cells.Count / spots], 0, part);
            units -= part;
        }
    }

    /// <summary>One of a hall's folk becomes a colonist, trained as its tier.</summary>
    private bool Recruit(ColonySim sim, FolkDistrict d)
    {
        var at = Ordered(d.Room).FirstOrDefault(c => Movement.IsStandable(sim.World, c));
        if (at == default) return false;
        int education = d.TierInfo.Education;
        var c = sim.AddColonist(NameGenerator.Generate(unchecked((int)sim.Tick * 41 + d.Room.Id), sim.ColonistsEver), at, education, faction: Faction);
        d.Units -= Unit;
        Recruited++;
        sim.Announce($"{d.Room.Name} sends you {c.Name}, {(education == 0 ? "a willing pair of hands" : $"a {Catalog.EducationName(education)}")}", Faction);
        return true;
    }

    /// <summary>A day's newcomers line up on the road: more the bigger, happier and higher the colony, up to the room it has.</summary>
    private void Arrivals(ColonySim sim, bool hungry)
    {
        if (_districts.Count == 0) { _queue = 0; return; }
        int free = Capacity - Total;
        if (free <= 0 || hungry || !ArrivalsCome) return;
        int housed = Housed;
        float sat = 0, tier = 0;
        foreach (var d in _districts) { sat += d.Satisfaction * d.Units; tier += d.Tier * d.Units; }
        int units = Math.Max(1, Units);
        sat = housed > 0 ? sat / units : 1;
        tier = housed > 0 ? tier / units : 0;
        int n = Math.Min(free, Balance.FolkArrivalsBase + (int)(housed * Balance.FolkGrowth * (0.5f + sat) * (1 + 0.25f * tier)));
        if (n <= 0) return;
        _queue += n * Unit;
        Arrived += n;
        sim.Announce(RoadOpen || !_graph
            ? $"{n} folk come down the road, looking for a place in your halls"
            : $"{n} folk wait on the road: no way leads from it to your halls", Faction);
    }

    /// <summary>Folk who come down the road now, outside the daily waves (tests, dev mode). Not a player action: dev tools and demos only.</summary>
    public void Welcome(int folk)
    {
        _queue += folk * Unit;
        Arrived += folk;
        Version++;
    }

    /// <summary>What a hall's market crates should hold: for each need it has, one good (one already stocked here, else
    /// one the colony has, else the first), enough for <see cref="Balance.FolkStockDays"/> of a full hall.</summary>
    private static void UpdateWants(ColonySim sim, FolkDistrict d)
    {
        var crates = d.Room.PartsWithRole(PartRole.Input).Select(p => p.Cells[0]).ToList();
        var wants = new List<(ItemType, int)>();
        foreach (var need in Needs)
        {
            if (!d.Wants(need)) continue;
            ItemType? pick = null;
            foreach (var item in need.Items)
                if (crates.Any(c => sim.Items.TryGet(c, out var p) && p.Type == item)) { pick = item; break; }
            if (pick is null)
                foreach (var item in need.Items)
                    if (sim.Items.UnitsOf(item) > 0) { pick = item; break; }
            var chosen = pick ?? need.Items[0];
            float perDay = d.Capacity * need.PerDayMilli / 1000f / (need.Food ? Math.Max(1, chosen.Def.Nutrition) : 1);
            int want = Math.Max(1, (int)MathF.Ceiling(perDay * Balance.FolkStockDays));
            int at = wants.FindIndex(w => w.Item1 == chosen);
            if (at >= 0) wants[at] = (chosen, wants[at].Item2 + want);
            else wants.Add((chosen, want));
        }
        d.Room.HallWants = wants;
    }

    // ---- Flow --------------------------------------------------------------------------------------------

    private void Flow(ColonySim sim)
    {
        if (_districts.Count == 0) _queue = 0;
        bool moving = _queue > 0 || _loose.Count > 0 || (_graph && _active.Count > 0);
        if (!moving)
        {
            if (_graph || _plan != null) Drop(); // nobody on the move: no map is needed (one is drawn up for the next wave)
            return;
        }
        if (_plan == null && (!_graph || (_dirty && sim.Tick - _builtTick >= Balance.FolkRebuildTicks))) StartPlan(sim);
        if (!_graph) return;

        // The road: a wave steps onto the colony's land, as fast as the first tile clears.
        if (_queue > 0 && _gate >= 0 && _dHall[_gate] != Far)
        {
            int add = Math.Min(_queue, Math.Min(Balance.FolkSpawnPerStep, Balance.FolkTransitCap - _travel[_gate]));
            if (add > 0)
            {
                _travel[_gate] += add;
                _queue -= add;
                Activate(_gate, _active);
            }
        }
        if (_active.Count == 0) return;

        _active.Sort();
        var next = _spare;
        next.Clear();
        foreach (int i in _active) _listed[i] = false;
        bool full = false;
        foreach (int i in _active)
        {
            int t = _travel[i], l = _leave[i];
            if (t > 0)
            {
                if (_dHall[i] == 0 && sim.Rooms.RoomAt(_node[i]) is { } room && DistrictOf(room) is { } d)
                {
                    int take = Math.Min(t, d.CapacityUnits - d.Units);
                    if (take > 0) { d.Units += take; t -= take; Version++; }
                    if (d.Units >= d.CapacityUnits) full = true;
                }
                if (t > 0 && _dHall[i] == Far) { l += t; Departed += t / Unit; t = 0; } // no hall to go to: they turn back
                if (t > 0) t = Move(i, t, _dHall, _travel, _nTravel, _inTravel, next);
                _nTravel[i] += t;
            }
            if (l > 0)
            {
                if (_dGate[i] == 0 || _dGate[i] == Far) l = 0; // at the road (or lost): gone
                else l = Move(i, l, _dGate, _leave, _nLeave, _inLeave, next);
                _nLeave[i] += l;
            }
            if (_nTravel[i] + _nLeave[i] > 0) Activate(i, next);
        }
        foreach (int i in _active) { _travel[i] = 0; _leave[i] = 0; }
        int keep = 0;
        for (int k = 0; k < next.Count; k++)
        {
            int i = next[k];
            _travel[i] = _nTravel[i];
            _leave[i] = _nLeave[i];
            _nTravel[i] = _nLeave[i] = _inTravel[i] = _inLeave[i] = 0;
            if (_travel[i] + _leave[i] > 0) next[keep++] = i;
            else _listed[i] = false;
        }
        next.RemoveRange(keep, next.Count - keep);
        _spare = _active;
        _active = next;
        if (full) _dirty = true; // a hall filled: the way in now leads to the next
        FlowVersion++;
    }

    /// <summary>
    /// Moves up to <paramref name="amount"/> from node <paramref name="i"/> to its neighbours closer to the goal, the best way
    /// first (a single file while the way is clear; it spreads to the next best when that tile is full), each edge
    /// passing at most <see cref="Balance.FolkEdgeRate"/> into a tile with room (as it was, plus what came in this step).
    /// Returns what stays.
    /// </summary>
    private int Move(int i, int amount, int[] dist, int[] lane, int[] into, int[] incoming, List<int> next)
    {
        int d = dist[i], n = 0;
        Span<int> best = stackalloc int[16];
        Span<int> key = stackalloc int[16];
        for (int e = _adjStart[i]; e < _adjStart[i + 1] && n < 16; e++)
        {
            int j = _adj[e];
            if (dist[j] >= d) continue;
            int k = dist[j] + _adjCost[e], at = n++;
            while (at > 0 && key[at - 1] > k) { key[at] = key[at - 1]; best[at] = best[at - 1]; at--; } // stable: ties keep move order
            key[at] = k;
            best[at] = j;
        }
        for (int b = 0; b < n && amount > 0; b++)
        {
            int j = best[b];
            int room = Balance.FolkTransitCap - lane[j] - incoming[j]; // each way has its own lane: the two pass each other
            int go = Math.Min(amount, Math.Min(Balance.FolkEdgeRate, room));
            if (go <= 0) continue;
            into[j] += go;
            incoming[j] += go;
            amount -= go;
            Activate(j, next);
        }
        return amount;
    }

    /// <summary>Takes the folk on the move off the route map (kept by position) and forgets the map.</summary>
    private void Drop()
    {
        if (_plan != null) { _sparePlan ??= _plan; _plan = null; } // a map being drawn up is abandoned too (its buffers kept)
        if (!_graph) return;
        foreach (int i in _active)
        {
            if (_travel[i] + _leave[i] == 0) continue;
            var m = _loose.GetValueOrDefault(_node[i]);
            _loose[_node[i]] = (m.Travel + _travel[i], m.Leave + _leave[i]);
        }
        _graph = false;
        _active.Clear();
        _index.Clear();
        _dirty = true;
    }

    /// <summary>
    /// A route map being drawn up, a little each tick (<see cref="Balance.FolkPlanBudget"/>): the walkable tiles between
    /// the halls and the road, then each tile's walking distance to the nearest hall with room and to the road. Folk keep
    /// walking on the old map meanwhile; the new one replaces it when done, so no tick pays for a whole map.
    /// <para>
    /// The tiles: breadth-first over colonist moves from every hall's floor, keeping only tiles whose steps from a hall plus
    /// their straight distance to the road stay within the farthest hall's straight distance to it, stretched, plus
    /// <see cref="Balance.FolkRouteSlack"/>: an ellipse round the way (a 200-tile walk maps ~20k tiles, not a disc of 150k),
    /// widened and drawn again while it doesn't reach the road (a detour round a mountain). At most
    /// <see cref="Balance.FolkMaxNodes"/> tiles.
    /// </para>
    /// </summary>
    private sealed class Plan
    {
        public TilePos? Gate;
        public readonly List<TilePos> Halls = new();
        public int Straight, Stretch, Bound, Phase, Head;
        public bool Found;
        public Dictionary<TilePos, int> Index = new();
        public int Count; // tiles on the finished map (its arrays may be longer: they are reused)
        public readonly List<TilePos> Nodes = new();
        public readonly List<int> Hops = new(), Start = new(), Adj = new(), Cost = new();
        public TilePos[] Node = [];
        public int[] AdjStart = [], AdjArr = [], CostArr = [], DHall = [], DGate = [];
        public readonly PriorityQueue<int, int> Queue = new();
    }

    private static readonly int[] Stretches = [4, 6, 8, 16, 32]; // quarters of the straight distance
    private Plan? _plan, _sparePlan;

    private static void Fit(ref int[] a, int n) { if (a.Length < n) a = new int[Math.Max(n, a.Length * 5 / 4)]; }
    private static void Fit(ref TilePos[] a, int n) { if (a.Length < n) a = new TilePos[Math.Max(n, a.Length * 5 / 4)]; }

    /// <summary>Whether a new route map is being drawn up.</summary>
    public bool Planning => _plan != null;

    /// <summary>Starts drawing up a new route map.</summary>
    private void StartPlan(ColonySim sim)
    {
        _builtTick = sim.Tick;
        _dirty = false;
        var p = _plan = _sparePlan ?? new Plan(); // the buffers of the map before last: no garbage once warmed up
        _sparePlan = null;
        p.Gate = sim.ArrivalSpots(1, Faction) is [var g] ? g : null;
        p.Halls.Clear();
        p.Straight = p.Stretch = 0;
        foreach (var d in _districts)
            foreach (var c in Ordered(d.Room))
                if (Movement.IsStandable(sim.World, c)) p.Halls.Add(c);
        if (p.Gate is { } gate)
            foreach (var d in _districts)
            {
                // The farthest hall's nearest floor from the road: the ellipse must take in every hall.
                int near = int.MaxValue;
                foreach (var c in d.Room.Cells) near = Math.Min(near, Math.Max(Math.Abs(c.X - gate.X), Math.Abs(c.Y - gate.Y)));
                if (near != int.MaxValue) p.Straight = Math.Max(p.Straight, near);
            }
        BeginTiles(p);
    }

    private static void BeginTiles(Plan p)
    {
        p.Bound = p.Gate is null ? Balance.FolkRouteSlack : p.Straight * Stretches[p.Stretch] / 4 + Balance.FolkRouteSlack;
        p.Index.Clear(); p.Nodes.Clear(); p.Hops.Clear(); p.Start.Clear(); p.Adj.Clear(); p.Cost.Clear();
        p.Head = 0;
        p.Found = false;
        p.Phase = 0;
        foreach (var c in p.Halls)
            if (p.Index.TryAdd(c, p.Nodes.Count)) { p.Nodes.Add(c); p.Hops.Add(0); }
    }

    /// <summary>A tick's worth of drawing up the route map (a tile mapped costs 3, a distance settled 1); swaps it in when done.</summary>
    private void PlanStep(ColonySim sim)
    {
        var p = _plan!;
        int budget = Balance.FolkPlanBudget;
        while (budget > 0)
        {
            if (p.Phase == 0) // the tiles
            {
                if (p.Head < p.Nodes.Count)
                {
                    MapTile(sim.World, p);
                    budget -= 3;
                    continue;
                }
                p.Start.Add(p.Adj.Count);
                if (!p.Found && p.Gate is not null && p.Stretch < Stretches.Length - 1 && p.Nodes.Count < Balance.FolkMaxNodes)
                {
                    p.Stretch++; // the road lies beyond the ellipse (a detour): widen it
                    BeginTiles(p);
                    continue;
                }
                int n = p.Nodes.Count;
                p.Count = n;
                Fit(ref p.Node, n); System.Runtime.InteropServices.CollectionsMarshal.AsSpan(p.Nodes).CopyTo(p.Node);
                Fit(ref p.AdjStart, n + 1); System.Runtime.InteropServices.CollectionsMarshal.AsSpan(p.Start).CopyTo(p.AdjStart);
                Fit(ref p.AdjArr, p.Adj.Count); System.Runtime.InteropServices.CollectionsMarshal.AsSpan(p.Adj).CopyTo(p.AdjArr);
                Fit(ref p.CostArr, p.Cost.Count); System.Runtime.InteropServices.CollectionsMarshal.AsSpan(p.Cost).CopyTo(p.CostArr);
                Fit(ref p.DHall, n);
                Fit(ref p.DGate, n);
                var open = new List<int>();
                foreach (var d in _districts)
                    if (d.Units < d.CapacityUnits)
                        foreach (var c in d.Room.Cells)
                            if (p.Index.TryGetValue(c, out int k)) open.Add(k);
                open.Sort();
                StartDistances(p, p.DHall, open);
                p.Phase = 1;
                continue;
            }
            // Walking distance to the nearest hall with room (phase 1), then to the road (2): Dijkstra.
            var dist = p.Phase == 1 ? p.DHall : p.DGate;
            if (p.Queue.TryDequeue(out int i, out int di))
            {
                budget--;
                if (di != dist[i]) continue; // a stale entry
                for (int e = p.AdjStart[i]; e < p.AdjStart[i + 1]; e++)
                {
                    int j = p.AdjArr[e], dj = di + p.CostArr[e];
                    if (dj >= dist[j]) continue;
                    dist[j] = dj;
                    p.Queue.Enqueue(j, dj);
                }
                continue;
            }
            if (p.Phase == 1)
            {
                StartDistances(p, p.DGate, p.Gate is { } gate && p.Index.TryGetValue(gate, out int gi) ? [gi] : []);
                p.Phase = 2;
                continue;
            }
            Swap(sim, p);
            return;
        }
    }

    private static void StartDistances(Plan p, int[] dist, List<int> sources)
    {
        Array.Fill(dist, Far, 0, p.Count);
        p.Queue.Clear();
        foreach (int s in sources)
            if (dist[s] != 0) { dist[s] = 0; p.Queue.Enqueue(s, 0); }
    }

    /// <summary>The next tile's moves: neighbours within the ellipse join the map, in the order first met.</summary>
    private void MapTile(VoxelWorld world, Plan p)
    {
        int head = p.Head++;
        p.Start.Add(p.Adj.Count);
        var here = p.Nodes[head];
        if (p.Gate is { } gt && here == gt) p.Found = true;
        Movement.GetMoves(world, here, _moves);
        foreach (var (q, c) in _moves)
        {
            if (!p.Index.TryGetValue(q, out int j))
            {
                int h = p.Hops[head] + 1;
                if (p.Gate is { } gq && h + Math.Max(Math.Abs(q.X - gq.X), Math.Abs(q.Y - gq.Y)) > p.Bound) continue;
                if (p.Nodes.Count >= Balance.FolkMaxNodes) continue;
                j = p.Nodes.Count;
                p.Index[q] = j;
                p.Nodes.Add(q);
                p.Hops.Add(h);
            }
            p.Adj.Add(j);
            p.Cost.Add((int)MathF.Round(c * 10));
        }
    }

    /// <summary>The new route map replaces the old: folk on the move are laid back on it by position (off it: those coming
    /// in are lost on the way, those leaving have left).</summary>
    private void Swap(ColonySim sim, Plan p)
    {
        bool dirty = _dirty; // the ground changed while the map was drawn up: draw it again (after the usual wait)
        Drop(); // movers off the old map, by position
        _dirty = dirty;
        (_index, p.Index) = (p.Index, _index);
        _nodes = p.Count;
        (_node, p.Node) = (p.Node, _node);
        (_adjStart, p.AdjStart) = (p.AdjStart, _adjStart); (_adj, p.AdjArr) = (p.AdjArr, _adj); (_adjCost, p.CostArr) = (p.CostArr, _adjCost);
        (_dHall, p.DHall) = (p.DHall, _dHall); (_dGate, p.DGate) = (p.DGate, _dGate);
        _sparePlan = p; // the old map's buffers, for the next plan
        if (_travel.Length < _nodes)
        {
            int size = Math.Max(_nodes, _travel.Length * 2);
            _travel = new int[size]; _leave = new int[size]; _nTravel = new int[size]; _nLeave = new int[size]; _inTravel = new int[size]; _inLeave = new int[size];
            _listed = new bool[size];
        }
        else
        {
            foreach (var a in new[] { _travel, _leave, _nTravel, _nLeave, _inTravel, _inLeave }) Array.Clear(a, 0, _nodes);
            Array.Clear(_listed, 0, _nodes);
        }
        _gate = p.Gate is { } gate && _index.TryGetValue(gate, out int gi) ? gi : -1;

        // Chunks the map covers (a change there draws it up again).
        var world = sim.World;
        int chunks = world.ChunksX * world.ChunksY * world.ChunksZ;
        if (_chunkInDomain.Length != chunks) _chunkInDomain = new bool[chunks];
        else Array.Clear(_chunkInDomain);
        for (int k = 0; k < _nodes; k++)
        {
            var c = _node[k];
            _chunkInDomain[world.ChunkIndex(c.X >> Chunk.Shift, c.Y >> Chunk.Shift, c.Z >> Chunk.Shift)] = true;
            if (c.Z > 0) _chunkInDomain[world.ChunkIndex(c.X >> Chunk.Shift, c.Y >> Chunk.Shift, (c.Z - 1) >> Chunk.Shift)] = true; // its floor
        }

        _graph = true;
        _active.Clear();
        foreach (var (pos, m) in _loose.OrderBy(e => e.Key.Z).ThenBy(e => e.Key.Y).ThenBy(e => e.Key.X))
        {
            if (!_index.TryGetValue(pos, out int i)) { _queue += m.Travel; continue; } // lost their way: back to the road
            _travel[i] += m.Travel;
            _leave[i] += m.Leave;
            Activate(i, _active);
        }
        _loose.Clear();
        FlowVersion++;
    }

    /// <summary>Where folk on the move stand and why they don't go on (bench and tests).</summary>
    internal string Diagnose()
    {
        if (!_graph) return $"no map (planning {_plan != null}), loose {_loose.Count}";
        var s = new System.Text.StringBuilder($"map {_nodes} tiles, gate {_gate} (to hall {(_gate >= 0 ? _dHall[_gate] : -1)}), active {_active.Count}\n");
        foreach (int i in _active.Take(12))
        {
            int down = 0, full = 0;
            for (int e = _adjStart[i]; e < _adjStart[i + 1]; e++)
            {
                int j = _adj[e];
                if (_travel[i] > 0 && _dHall[j] < _dHall[i]) { down++; if (_travel[j] >= Balance.FolkTransitCap) full++; }
                if (_leave[i] > 0 && _dGate[j] < _dGate[i]) { down++; if (_leave[j] >= Balance.FolkTransitCap) full++; }
            }
            s.Append($"  {_node[i]} travel {_travel[i]} leave {_leave[i]} dHall {(_dHall[i] == Far ? "far" : _dHall[i])} dGate {(_dGate[i] == Far ? "far" : _dGate[i])} downhill {down} full {full}\n");
        }
        return s.ToString();
    }

    // ---- Snapshot ----------------------------------------------------------------------------------------

    /// <summary>Folk on the move come off the route map (it is rebuilt next step, as a loaded copy rebuilds it).</summary>
    internal void Settle() => Drop();

    internal void SnapSave(BinaryWriter w)
    {
        Drop();
        w.Write(_queue); w.Write(Arrived); w.Write(Departed); w.Write(Recruited); w.Write(Days); w.Write(Prosperity);
        w.Write(_seenRooms); w.Write(_builtTick); w.Write(ArrivalsCome);
        w.Write(_districts.Count);
        foreach (var d in _districts)
        {
            w.Write(d.Room.Id); w.Write(d.Units); w.Write(d.Tier); w.Write(d.HeldBy); w.Write(d.RiseDays); w.Write(d.FallDays); w.Write(d.RecruitDays);
            Net.SnapIO.Write(w, d.Anchor);
            Net.SnapIO.WriteFloats(w, d.Met);
            Net.SnapIO.WriteInts(w, d.Owed);
            w.Write(d.Room.HallWants.Count);
            foreach (var (item, want) in d.Room.HallWants) { w.Write((int)item.Index); w.Write(want); }
        }
        var loose = _loose.OrderBy(e => e.Key.Z).ThenBy(e => e.Key.Y).ThenBy(e => e.Key.X).ToList();
        w.Write(loose.Count);
        foreach (var (p, m) in loose) { Net.SnapIO.Write(w, p); w.Write(m.Travel); w.Write(m.Leave); }
    }

    internal void SnapLoad(BinaryReader r, Rooms rooms)
    {
        _queue = r.ReadInt32(); Arrived = r.ReadInt32(); Departed = r.ReadInt32(); Recruited = r.ReadInt32(); Days = r.ReadInt32(); Prosperity = r.ReadInt32();
        _seenRooms = r.ReadInt32(); _builtTick = r.ReadInt64(); ArrivalsCome = r.ReadBoolean();
        int n = r.ReadInt32();
        _districts.Clear();
        for (int k = 0; k < n; k++)
        {
            int id = r.ReadInt32();
            var room = rooms.All.First(x => x.Id == id);
            var d = new FolkDistrict { Room = room, Units = r.ReadInt32(), Tier = r.ReadInt32(), HeldBy = r.ReadInt32(), RiseDays = r.ReadInt32(), FallDays = r.ReadInt32() };
            d.RecruitDays = r.ReadInt32();
            d.Anchor = Net.SnapIO.ReadPos(r);
            Net.SnapIO.ReadFloatsInto(r, d.Met);
            var owed = Net.SnapIO.ReadInts(r);
            Array.Copy(owed, d.Owed, Math.Min(owed.Length, d.Owed.Length));
            var wants = new List<(ItemType, int)>();
            int nw = r.ReadInt32();
            for (int q = 0; q < nw; q++) wants.Add((new ItemType((ushort)r.ReadInt32()), r.ReadInt32()));
            room.HallWants = wants;
            _districts.Add(d);
        }
        int m = r.ReadInt32();
        for (int k = 0; k < m; k++) _loose[Net.SnapIO.ReadPos(r)] = (r.ReadInt32(), r.ReadInt32());
        _graph = false;
        _dirty = true;
    }

}
