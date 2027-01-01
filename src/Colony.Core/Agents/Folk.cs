using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>One need of a folk tier: the goods that meet it (preferred first) and how much a folk uses a day.</summary>
public sealed class FolkNeed
{
    public required string Id { get; init; }
    private readonly string _name = "";
    public required string Name { get => Catalog.Skinned(_name, Skins); init => _name = value; }
    public string[]? Skins { get; internal set; }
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
    private readonly string _name = "";
    /// <summary>Its name in the display race's words (homunculi and pips rise through tiers of their own names).</summary>
    public required string Name { get => Catalog.Skinned(_name, Skins); init => _name = value; }
    public string[]? Skins { get; internal set; }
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
    /// <summary>Folk of this hall farming the colony's folk fields (derived by <see cref="Guilds"/>, after the guild crews).</summary>
    public int Farmers { get; internal set; }
    /// <summary>Porters the player asked of this hall, or -1: one per <see cref="Balance.FolkPerPorter"/> folk housed.</summary>
    public int PorterSetting { get; internal set; } = -1;
    /// <summary>Porters it sends now: the setting (or its automatic share), never more than its folk.</summary>
    public int Porters => Math.Min(Count, PorterSetting >= 0 ? PorterSetting : Count * (100 + Room.Gift(Gift.Porters)) / (100 * Balance.FolkPerPorter));
    /// <summary>Its porters out at work (derived each porter round, for views).</summary>
    public int PortersOut { get; internal set; }
    /// <summary>Whether a built monument's sphere takes it in (derived): outside every one, it rises no higher than
    /// <see cref="Balance.FolkTierOutsideSphere"/> and draws fewer newcomers.</summary>
    public bool InSphere { get; internal set; }
    /// <summary>The highest tier it can rise to: the top, or <see cref="Balance.FolkTierOutsideSphere"/> outside every sphere.</summary>
    public int TopTier => InSphere ? Catalog.FolkTiers.Count - 1 : Math.Min(Catalog.FolkTiers.Count - 1, Balance.FolkTierOutsideSphere);
    /// <summary>It sends no porters before this tick: one of its porters came home idle (<see cref="Balance.PorterRestTicks"/>).</summary>
    internal long PorterRestUntil;
    /// <summary>Levies the player asked of this hall (0: none; the levy is called hall by hall or all at once).</summary>
    public int LevySetting { get; internal set; }
    /// <summary>Levies it raises now: the setting, never more than its folk.</summary>
    public int Levy => Math.Min(Count, LevySetting);
    /// <summary>Its levies march with the squad: those under arms are drafted and new ones step out drafted, not at ease (the draft window, G).</summary>
    public bool Squad { get; internal set; }
    /// <summary>Its levies under arms (derived each levy round, for views).</summary>
    public int LeviesOut { get; internal set; }
    /// <summary>Its lowest cell (level, row, column): followed when halls merge or split.</summary>
    internal TilePos Anchor;
    /// <summary>Markets in reach (<see cref="Balance.FolkMarketReach"/>), nearest first: their crates serve it after its own
    /// (derived from the rooms).</summary>
    public IReadOnlyList<FolkSite> Markets => MarketList;
    internal readonly List<FolkSite> MarketList = new();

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

/// <summary>A colony's market or cultural site (library, temple ... gallery, guildhall): a folk room that isn't a home.</summary>
public sealed class FolkSite
{
    public required Room Room { get; set; }
    public bool IsMarket => Room.Type.IsMarket;
    /// <summary>The gallery (room id "monument"): its spare crates show renowned goods, which draw pilgrims.</summary>
    public bool IsGallery => Room.Type.IsMonument;
    /// <summary>Its kind of cultural site (null for a market).</summary>
    public CultureKind? Kind => Room.Type.Culture;
    /// <summary>A cultural site: a monument from the day it is zoned.</summary>
    public bool IsMonument => Kind != null;
    /// <summary>Its rank, I..V (0 for a market).</summary>
    public int Rank => Room.MonumentRank;
    /// <summary>Whether a station of its own stands built in it (derived): until then its sphere reaches nothing.</summary>
    public bool Built { get; internal set; }
    /// <summary>Its sphere's reach in tiles (<see cref="Culture.Reach"/>, 0 until a station is built; a market's is <see cref="Balance.FolkMarketReach"/>).</summary>
    public int Reach => IsMarket ? Balance.FolkMarketReach : Built ? Culture.Reach(Rank) + Culture.GrandeurReach(Room.Grandeur) : 0;
    /// <summary>Pilgrims looking round it now, in hundredths.</summary>
    public int Visitors { get; internal set; }
    /// <summary>Folk of its sphere's halls gathered here now, in hundredths (they go home after a while).</summary>
    public int Locals { get; internal set; }
    public int VisitorCount => (Visitors + Locals) / Folk.Unit;
    /// <summary>Folk its floor holds at once, in hundredths (<see cref="Balance.FolkVisitPerCell"/>).</summary>
    public int VisitCap => Floor.Count * Balance.FolkVisitPerCell * Folk.Unit;
    /// <summary>A monument folk walk to: built, and with room for more.</summary>
    internal bool Open => Kind != null && Built && Visitors + Locals < VisitCap;
    /// <summary>The halls in its reach (derived): a market serves them; a cultural site counts them toward its rank.</summary>
    public IReadOnlyList<FolkDistrict> Serves => ServeList;
    internal readonly List<FolkDistrict> ServeList = new();
    internal TilePos Anchor;
    /// <summary>Its standable floor in order (derived): where visitors set off from.</summary>
    internal List<TilePos> Floor = new();
    internal int Release;
    /// <summary>What it gives its sphere now, by <see cref="Gift"/> (derived: its perks, its keeper, its festival).</summary>
    public int Gives(Gift g) => GiftsNow[(int)g];
    internal readonly int[] GiftsNow = new int[GiftInfo.Count];
    /// <summary>Whether its keeper is a colonist of its colony alive now (derived).</summary>
    public bool Kept { get; internal set; }
    /// <summary>Folk living in the halls in its reach, and the best tier among them (derived).</summary>
    public int ServedFolk { get { int n = 0; foreach (var d in ServeList) n += d.Count; return n; } }
    public int BestTier { get { int t = -1; foreach (var d in ServeList) if (d.Units > 0) t = Math.Max(t, d.Tier); return t; } }
    public bool Festive(long tick) => Room.FestivalUntil > tick;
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
/// <para>
/// <b>Markets, monuments, migration.</b> A market's crates serve every hall in reach after the hall's own, so one market
/// stocks a quarter. Wonders and fine works shown in a monument give <see cref="Renown"/> (each kind once): pilgrims come
/// down the road daily, look round the monument a while (a third lane of the flow field, to the nearest monument) and
/// leave, some staying on in the halls; renown also swells the arrivals. With several colonies, folk move to the one that
/// keeps its folk clearly better (<see cref="Draw"/>, <see cref="Migrate"/>): they walk out of one and down the other's road.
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
    private readonly List<FolkSite> _sites = new();
    /// <summary>The colony's markets and monuments, in room order.</summary>
    public IReadOnlyList<FolkSite> Sites => _sites;
    public FolkSite? SiteOf(Room room) => _sites.FirstOrDefault(s => s.Room == room);
    /// <summary>The site for a room as of now: follows the rooms first if they changed since the last tick (a command naming a
    /// room painted earlier in the same batch). Deterministic: every peer applies the same commands in the same order.</summary>
    internal FolkSite? SiteNow(ColonySim sim, Room room)
    {
        if (sim.Rooms.Version != _seenRooms) Sync(sim);
        return SiteOf(room);
    }
    private bool _linked;

    /// <summary>Pilgrims (hundredths) waiting on the road to come and see the monuments.</summary>
    private int _pilgrimQueue;
    /// <summary>Pilgrims who have reached a monument.</summary>
    public int Pilgrims { get; private set; }
    /// <summary>Pilgrims who stayed on in the halls (hundredths).</summary>
    private int _settled;
    public int Settled => _settled / Unit;
    public int Emigrated { get; private set; }
    public int Immigrated { get; private set; }

    /// <summary>Renown: of what the galleries show (each kind of item once, <see cref="ItemDef.Renown"/>), plus each built monument's rank, plus a gallery's renown perk.</summary>
    public int Renown
    {
        get
        {
            int renown = 0;
            List<ItemType>? seen = null;
            foreach (var s in _sites)
                if (s.IsGallery)
                    foreach (var kind in Shown(_items, s.Room))
                    {
                        seen ??= new List<ItemType>();
                        if (seen.Contains(kind)) continue;
                        seen.Add(kind);
                        renown += kind.Def.Renown;
                    }
            foreach (var s in _sites)
                if (s.Kind != null && s.Built) renown += s.Rank + (s.Room.Great ? s.Kind.Great!.Renown : 0); // every monument draws a little, more as it rises; a great work much more
            return renown + _colonyGifts[(int)Gift.Renown]; // a gallery's renown perk adds more
        }
    }

    private ItemPiles? _items;

    /// <summary>Kinds of renowned items shown in a monument's crates.</summary>
    private static IEnumerable<ItemType> Shown(ItemPiles? items, Room room)
    {
        if (items is null) yield break;
        foreach (var p in room.PartList)
            if (p.Built && p.Role == PartRole.Input && items.TryGet(p.Cells[0], out var pile) && pile.Count > 0 && pile.Type.Def.Renown > 0)
                yield return pile.Type;
    }

    /// <summary>Kinds shown in a monument (for views).</summary>
    public IEnumerable<ItemType> ShownAt(Room room) => Shown(_items, room).Distinct();

    /// <summary>
    /// How strongly the colony draws folk: how well its halls are kept (their needs met; halved while they go hungry),
    /// times 1 + a quarter per tier, times its renown. What migrants compare between colonies.
    /// </summary>
    public float Draw
    {
        get
        {
            int units = Units;
            if (_districts.Count == 0) return 0;
            float sat = 0, tier = 0, food = 0;
            foreach (var d in _districts) { sat += d.Satisfaction * d.Units; tier += d.Tier * d.Units; food += FoodMet(d) * d.Units; }
            if (units > 0) { sat /= units; tier /= units; food /= units; }
            else { sat = 0.5f; food = 1; }
            return sat * (1 + 0.25f * tier) * (1 + Renown * Balance.FolkRenownDraw) * (food < Balance.FolkFall ? 0.5f : 1);
        }
    }

    /// <summary>Folk (hundredths) waiting on the road to come in.</summary>
    private int _queue;
    /// <summary>Folk on the move kept by position while there is no route map (just loaded, or settled).</summary>
    private readonly Dictionary<TilePos, (int Travel, int Leave, int Pilgrim, int Gather)> _loose = new();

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
    private int[] _dHall = [], _dGate = [], _dShrine = [];
    private int[] _travel = [], _leave = [], _nTravel = [], _nLeave = [], _inTravel = [], _inLeave = [];
    private int[] _pilg = [], _nPilg = [], _inPilg = [];
    private int[] _gath = [], _nGath = [], _inGath = [];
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

    /// <summary>Whether the route map reaches the road (it reads closed while the map is being drawn up; warnings go by
    /// <see cref="RoadReachable"/>).</summary>
    public bool RoadOpen => _graph && _gate >= 0 && _dHall[_gate] != Far;

    /// <summary>Whether folk on the road can walk to a hall at all: the arrival spot and some hall floor in one walkable
    /// region (<see cref="Navigation.Connectivity"/>). What the "no way from the road" warnings go by: the route map's own
    /// flag (<see cref="RoadOpen"/>) also reads closed while it is being drawn up or has no gate, and a playtest colony
    /// was told for days that no way led to a hall its folk were walking into.</summary>
    public bool RoadReachable(ColonySim sim)
    {
        if (_districts.Count == 0 || sim.ArrivalSpots(1, Faction) is not [var gate]) return true;
        int k = sim.Connectivity.ComponentOf(gate);
        if (k < 0) return true; // (not known yet)
        foreach (var d in _districts)
            foreach (var c in d.Room.Cells)
                if (sim.Connectivity.ComponentOf(c) == k) return true;
        return false;
    }
    public int RouteTiles => _graph ? _nodes : 0;

    /// <summary>Folk on the move by tile: (where, coming in, leaving, pilgrims and folk walking to gather at a monument), in hundredths. For views.</summary>
    public IEnumerable<(TilePos Cell, int Travel, int Leave, int Pilgrim)> Movers()
    {
        if (_graph)
            foreach (int i in _active)
                if (_travel[i] + _leave[i] + _pilg[i] + _gath[i] > 0) yield return (_node[i], _travel[i], _leave[i], _pilg[i] + _gath[i]);
        foreach (var (p, m) in _loose) yield return (p, m.Travel, m.Leave, m.Pilgrim + m.Gather);
    }

    private int MoverUnits(bool travel)
    {
        int n = 0;
        if (_graph) foreach (int i in _active) n += travel ? _travel[i] : _leave[i];
        foreach (var (_, m) in _loose) n += travel ? m.Travel : m.Leave;
        return n;
    }

    /// <summary>Pilgrims on the road, on the way and at the monuments.</summary>
    public int Visiting
    {
        get
        {
            int n = _pilgrimQueue;
            if (_graph) foreach (int i in _active) n += _pilg[i];
            foreach (var (_, m) in _loose) n += m.Pilgrim;
            foreach (var s in _sites) n += s.Visitors;
            return n / Unit;
        }
    }

    /// <summary>Folk of the halls out gathering at the monuments: on the way and there.</summary>
    public int Gathering
    {
        get
        {
            int n = 0;
            if (_graph) foreach (int i in _active) n += _gath[i];
            foreach (var (_, m) in _loose) n += m.Gather;
            foreach (var s in _sites) n += s.Locals;
            return n / Unit;
        }
    }

    // ---- Ticking ------------------------------------------------------------------------------------------

    /// <summary>
    /// Set for a computer-run civilization's folk (<see cref="Civs.Civilizations"/>): its halls are supplied by its sites'
    /// economy instead of market crates, newcomers move straight in, and nobody walks (no route map, no gathering, no
    /// porters, no recruits). Tiers, monuments, spheres, borders and defection work as for any colony; the day is run by
    /// the civilization (<see cref="ManagedDay"/>), not here.
    /// </summary>
    internal IManagedFolk? Managed { get; set; }

    internal void Tick(ColonySim sim)
    {
        _items = sim.Items;
        if (Managed != null)
        {
            if (sim.Rooms.Version != _seenRooms) Sync(sim);
            else if (!_linked) Link(sim);
            foreach (var s in _sites)
                if (s.Room.FestivalUntil == sim.Tick) sim.Rooms.Touch();
            return;
        }
        if (!_subscribed)
        {
            _subscribed = true;
            // A change where the map runs (or anywhere while one is being drawn up) draws it up again.
            sim.World.ChunkChanged += c => { if (_plan != null || (_graph && c < _chunkInDomain.Length && _chunkInDomain[c])) _dirty = true; };
        }
        if (sim.Rooms.Version != _seenRooms) Sync(sim);
        else if (!_linked) Link(sim);
        if (sim.World.EdgeRevision != _seenEdges) { _seenEdges = sim.World.EdgeRevision; _dirty = true; }
        if (sim.NeedsEnabled && sim.Tick % Agents.Needs.Day == 0) Daily(sim);
        if ((sim.Tick + 13 * Faction) % Balance.GrandeurAssessTicks == 0) // floors laid and walls raised count within the hour, not at the day's turn
            foreach (var s in _sites)
                if (s.Kind != null) sim.Rooms.SetGrandeur(s.Room, Grandeur(sim, s.Room));
        foreach (var s in _sites)
            if (s.Room.FestivalUntil == sim.Tick) { sim.Rooms.Touch(); sim.Announce(Lore.Voice.Say(sim, "festival_over", Faction, s.Room.Id, ("site", s.Room.Name)), Faction, at: s.Room.Spot); } // its gifts end: relinked next tick
        if ((sim.Tick + 7 * Faction) % Balance.FolkGatherTicks == 0) Gather(sim);
        if ((sim.Tick + Faction) % Balance.PorterRoundTicks == 0) PorterRound(sim);
        if ((sim.Tick + Faction + Balance.PorterRoundTicks / 2) % Balance.PorterRoundTicks == 0) LevyRound(sim);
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

        // Markets and monuments: followed the same way; pilgrims at a monument that is gone set off home.
        var oldSites = _sites.ToList();
        _sites.Clear();
        foreach (var room in sim.Rooms.All)
        {
            if (!room.Type.IsSite || room.Faction != Faction) continue;
            var s = oldSites.FirstOrDefault(x => x.Room == room) ?? new FolkSite { Room = room };
            s.Anchor = Lowest(room);
            _sites.Add(s);
        }
        foreach (var s in _sites)
            if (s.Kind != null) sim.Rooms.SetGrandeur(s.Room, Grandeur(sim, s.Room)); // and again at each day's turn (the mist moves)
        foreach (var s in oldSites)
        {
            if (_sites.Contains(s)) continue;
            s.Locals = 0; // folk of the halls gathered at a site that is gone just go home
            if (s.Visitors == 0) continue;
            if (sim.Rooms.RoomAt(s.Anchor) is { } now && SiteOf(now) is { IsMonument: true } into) into.Visitors += s.Visitors;
            else Place(s.Anchor, 0, s.Visitors);
            s.Visitors = 0;
        }
        Link(sim);
        AllWants(sim);
        _dirty = true;
        Version++;
    }

    /// <summary>Derived links: which markets serve which halls, sites' floors (what their crates want is set by Sync and daily, and saved).</summary>
    private void Link(ColonySim sim)
    {
        _linked = true;
        foreach (var d in _districts) d.MarketList.Clear();
        foreach (var s in _sites)
        {
            s.ServeList.Clear();
            s.Floor = Ordered(s.Room).Where(c => Movement.IsStandable(sim.World, c)).ToList();
            var box = Box(s.Room);
            if (s.Kind != null)
            {
                s.Built = s.Room.Count(PartRole.Machine) > 0;
                foreach (var d in _districts)
                    if (Culture.InReach(box, Box(d.Room), s.Reach)) s.ServeList.Add(d);
                continue;
            }
            var (lo, hi) = box;
            foreach (var d in _districts)
            {
                var (dlo, dhi) = Box(d.Room);
                int gap = Math.Max(Gap(lo.X, hi.X, dlo.X, dhi.X), Math.Max(Gap(lo.Y, hi.Y, dlo.Y, dhi.Y), 2 * Gap(lo.Z, hi.Z, dlo.Z, dhi.Z)));
                if (gap <= Balance.FolkMarketReach) { s.ServeList.Add(d); d.MarketList.Add(s); }
            }
        }
        // Expansion needs a monument: which halls lie in a built monument's sphere (a great work's: all of them).
        foreach (var d in _districts) d.InSphere = false;
        foreach (var s in _sites)
            if (s.Kind != null && s.Built)
                foreach (var d in s.Room.Great ? _districts : s.ServeList) d.InSphere = true;
        foreach (var d in _districts)
            d.MarketList.Sort((a, b) =>
            {
                int da = Dist(d.Anchor, a.Anchor), db = Dist(d.Anchor, b.Anchor);
                return da != db ? da.CompareTo(db) : a.Room.Id.CompareTo(b.Room.Id);
            });
        Influence(sim);
    }

    /// <summary>Links again now (after a load or a settle, on every peer alike): who serves whom and what each room's
    /// monuments give, so nothing acts on stale gifts before the first tick.</summary>
    internal void Relink(ColonySim sim) => Link(sim);

    /// <summary>Colony-wide gifts (<see cref="GiftInfo.ColonyWide"/>): the best monument's.</summary>
    public int ColonyGift(Gift g) => _colonyGifts[(int)g];
    private readonly int[] _colonyGifts = new int[GiftInfo.Count];
    private readonly List<(FolkSite Site, (TilePos Lo, TilePos Hi) Box)> _spheres = new();
    /// <summary>The nobles' spheres as last linked (<see cref="Lore.Nobility.Spheres"/>): what each gives the rooms in it.</summary>
    private List<Lore.NobleSphere> _nobles = new();
    public IReadOnlyList<Lore.NobleSphere> NobleSpheres => _nobles;

    /// <summary>
    /// What the monuments give: each built monument's gifts now (its perks' levels, raised by its keeper, plus its festival
    /// while one runs), then for every room of the colony, per kind the best of each gift among the monuments of that kind
    /// whose sphere it lies in (<see cref="Culture.InReach"/>), the kinds added up. Derived; run whenever the rooms, a
    /// perk, a keeper or a festival change. Rooms x monuments, both few.
    /// </summary>
    private void Influence(ColonySim sim)
    {
        Array.Clear(_colonyGifts);
        _spheres.Clear();
        _nobles = Managed != null ? new List<Lore.NobleSphere>() : sim.Nobility.Spheres(sim, Faction); // a colony's nobles reach like monuments
        foreach (var s in _sites)
        {
            Array.Clear(s.GiftsNow);
            if (s.Kind is not { } kind) continue;
            s.Kept = s.Room.Keeper >= 0 && sim.Colonists.Any(c => c.Id == s.Room.Keeper && c.Faction == Faction && !c.Dead && !c.IsPorter);
            if (!s.Built) continue;
            foreach (var perk in kind.Perks)
            {
                int v = perk.At(s.Room.PerkLevel(perk.Index));
                if (v > 0 && s.Kept) v = v * (100 + Balance.KeeperBoost) / 100;
                s.GiftsNow[(int)perk.Gift] += v;
            }
            if (s.Festive(sim.Tick))
            {
                s.GiftsNow[(int)Gift.Mood] += Balance.FestivalMood + sim.Works.SongMood(s.Room); // its songs sung
                s.GiftsNow[(int)Gift.TierRise] += Balance.FestivalRise;
            }
            _spheres.Add((s, Box(s.Room)));
            for (int g = 0; g < GiftInfo.Count; g++)
                if (GiftInfo.ColonyWide((Gift)g)) _colonyGifts[g] = Math.Max(_colonyGifts[g], s.GiftsNow[g]);
        }
        int kinds = Math.Max(1, Catalog.Cultures.Count);
        Span<int> best = stackalloc int[kinds * GiftInfo.Count];
        foreach (var room in sim.Rooms.All)
        {
            if (room.Faction != Faction) continue;
            Array.Clear(room.Gifts);
            NobleGifts(room);
            if (_spheres.Count == 0) continue;
            best.Clear();
            var box = Box(room);
            foreach (var (s, sbox) in _spheres)
            {
                if (s.Room != room && !s.Room.Great && !Culture.InReach(sbox, box, s.Reach)) continue; // a great work reaches the whole colony
                int at = s.Kind!.Index * GiftInfo.Count;
                for (int g = 0; g < GiftInfo.Count; g++) best[at + g] = Math.Max(best[at + g], s.GiftsNow[g]);
            }
            for (int k = 0; k < kinds; k++)
                for (int g = 0; g < GiftInfo.Count; g++)
                    if (!GiftInfo.ColonyWide((Gift)g) && !GiftInfo.OnGround((Gift)g)) room.Gifts[g] += best[k * GiftInfo.Count + g];
        }
    }

    /// <summary>A gift that works on the ground (<see cref="GiftInfo.OnGround"/>: ward, valour) at a cell: the best among the
    /// colony's monuments whose sphere takes it in.</summary>
    public int GroundGift(TilePos at, Gift g)
    {
        int best = 0;
        foreach (var (s, box) in _spheres)
            if (s.GiftsNow[(int)g] > best && (s.Room.Great || Culture.InReach(box, (at, at), s.Reach))) best = s.GiftsNow[(int)g];
        int noble = 0;
        foreach (var n in _nobles)
            if (n.Gifts[(int)g] > noble && Culture.InReach(n.Box, (at, at), n.Reach)) noble = n.Gifts[(int)g];
        return best + noble; // the nobles add to the monuments, as another kind
    }

    /// <summary>What the nobles give a room: per gift the best among the nobles whose sphere takes it in (nobles never stack
    /// with each other, as two monuments of a kind never do; they add to the monuments as another kind).</summary>
    private void NobleGifts(Room room)
    {
        if (_nobles.Count == 0) return;
        var box = Box(room);
        for (int g = 0; g < GiftInfo.Count; g++)
        {
            if (GiftInfo.ColonyWide((Gift)g) || GiftInfo.OnGround((Gift)g)) continue;
            int best = 0;
            foreach (var n in _nobles)
                if (n.Gifts[g] > best && (n.Court == room || Culture.InReach(n.Box, box, n.Reach))) best = n.Gifts[g];
            room.Gifts[g] += best;
        }
    }

    private static int Dist(TilePos a, TilePos b) => Math.Max(Math.Abs(a.X - b.X), Math.Max(Math.Abs(a.Y - b.Y), 2 * Math.Abs(a.Z - b.Z)));
    private static int Gap(int lo, int hi, int lo2, int hi2) => Math.Max(0, Math.Max(lo2 - hi, lo - hi2));

    /// <summary>A room's bounding box.</summary>
    public static (TilePos Lo, TilePos Hi) Box(Room room)
    {
        int x0 = int.MaxValue, y0 = int.MaxValue, z0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue, z1 = int.MinValue;
        foreach (var c in room.Cells)
        {
            x0 = Math.Min(x0, c.X); y0 = Math.Min(y0, c.Y); z0 = Math.Min(z0, c.Z);
            x1 = Math.Max(x1, c.X); y1 = Math.Max(y1, c.Y); z1 = Math.Max(z1, c.Z);
        }
        return (new TilePos(x0, y0, z0), new TilePos(x1, y1, z1));
    }

    private void AllWants(ColonySim sim)
    {
        foreach (var d in _districts) UpdateWants(sim, d);
        foreach (var s in _sites)
            if (s.IsMarket) MarketWants(sim, s);
        MonumentWants(sim);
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

    /// <summary>Where a hall's levies at ease wait: a standing cell of its floor, spread by <paramref name="salt"/> (null: the
    /// hall is gone or has no floor to stand on).</summary>
    internal TilePos? Muster(ColonySim sim, int hall, int salt)
    {
        if (sim.Rooms.ById(hall) is not { } room || room.Cells.Count == 0) return null;
        var floor = Ordered(room).Where(c => Movement.IsStandable(sim.World, c)).ToList();
        return floor.Count == 0 ? null : floor[(int)((uint)(salt * 7 + floor.Count / 2) % (uint)floor.Count)];
    }

    // ---- Porters ------------------------------------------------------------------------------------------

    /// <summary>Porters at work, all halls (as of the last round).</summary>
    public int PortersOut { get; private set; }

    /// <summary>
    /// Every <see cref="Balance.PorterRoundTicks"/>: each hall's porters out match what it sends (<see cref="FolkDistrict.Porters"/>).
    /// Missing ones step out of the hall (a few a round); surplus ones, and those of a hall that is gone, are dismissed:
    /// they finish the load in hand and go back to being counted in the hall. Colonists in roster order; deterministic.
    /// </summary>
    private void PorterRound(ColonySim sim)
    {
        foreach (var d in _districts) d.PortersOut = 0;
        List<Colonist>? gone = null;
        int total = 0;
        foreach (var c in sim.Colonists)
        {
            if (!c.IsPorter || c.Faction != Faction) continue;
            if (!c.Dismissed)
            {
                var d = _districts.Find(x => x.Room.Id == c.PorterOf);
                if (d is not null && d.PortersOut < d.Porters)
                {
                    if (c.State == ColonistState.Idle && c.CarryingCount == 0) // nothing to carry: home, and the hall rests a while
                    {
                        d.PorterRestUntil = sim.Tick + Balance.PorterRestTicks;
                        (gone ??= new()).Add(c);
                        continue;
                    }
                    d.PortersOut++; total++; continue;
                }
                c.Dismissed = true;
            }
            if (c.State == ColonistState.Idle && c.CarryingCount == 0) (gone ??= new()).Add(c);
            else total++;
        }
        if (gone is not null) foreach (var c in gone) sim.Depart(c);
        foreach (var d in _districts)
        {
            int missing = Math.Min(d.Porters - d.PortersOut, Balance.PortersPerRound);
            if (missing <= 0 || sim.Tick < d.PorterRestUntil) continue;
            var floor = Ordered(d.Room).Where(c => Movement.IsStandable(sim.World, c)).ToList();
            if (floor.Count == 0) continue;
            for (int k = 0; k < missing; k++)
            {
                var at = floor[(int)((long)(2 * k + 1) * floor.Count / (2 * missing))]; // spread over the floor
                var p = sim.AddColonist(sim.NameFor(Faction, unchecked((int)sim.Tick * 43 + d.Room.Id + k), sim.ColonistsEver), at, noNeeds: true, faction: Faction);
                p.SetUpPorter(d.Room.Id);
                d.PortersOut++;
                total++;
            }
        }
        if (total != PortersOut) Version++;
        PortersOut = total;
    }

    // ---- Levies -------------------------------------------------------------------------------------------

    /// <summary>Levies under arms, all halls (as of the last round).</summary>
    public int LeviesOut { get; private set; }

    /// <summary>
    /// Every <see cref="Balance.PorterRoundTicks"/> (half a round after the porters): each hall's levies under arms match
    /// what it raises (<see cref="FolkDistrict.Levy"/>). Missing ones step out of the hall (a few a round), drafted, and
    /// fetch what gear the colony has lying about; surplus ones, and those of a hall that is gone, go home (back into the
    /// hall's count, their gear dropped where they stand for the haulers) once they aren't fighting. They are counted in
    /// their hall all the while: one who dies is a folk the hall loses (<see cref="LevyFell"/>).
    /// </summary>
    private void LevyRound(ColonySim sim)
    {
        foreach (var d in _districts) d.LeviesOut = 0;
        List<Colonist>? home = null;
        int total = 0;
        foreach (var c in sim.Colonists)
        {
            if (!c.IsLevy || c.Faction != Faction || c.Dead) continue;
            var d = _districts.Find(x => x.Room.Id == c.LevyOf);
            if (d is not null && d.LeviesOut < d.Levy) { d.LeviesOut++; total++; continue; }
            if (c.Downed || c.FoeId >= 0) { total++; continue; } // not while it fights or lies wounded
            (home ??= new()).Add(c);
        }
        if (home is not null) foreach (var c in home) sim.Depart(c);
        foreach (var d in _districts)
        {
            int missing = Math.Min(d.Levy - d.LeviesOut, Balance.LeviesPerRound);
            if (missing <= 0) continue;
            var floor = Ordered(d.Room).Where(c => Movement.IsStandable(sim.World, c)).ToList();
            if (floor.Count == 0) continue;
            for (int k = 0; k < missing; k++)
            {
                var at = floor[(int)((long)(2 * k + 1) * floor.Count / (2 * missing))];
                var levy = sim.AddColonist(sim.NameFor(Faction, unchecked((int)sim.Tick * 59 + d.Room.Id + k), sim.ColonistsEver), at, noNeeds: true, faction: Faction);
                levy.SetUpLevy(sim, d.Room.Id);
                if (!sim.Factions[Faction].IsCiv && !d.Squad) levy.StandAtEase(sim); // it musters at its hall until drafted into the squad (unless its hall's levies march with it)
                d.LeviesOut++;
                total++;
            }
        }
        if (total != LeviesOut) Version++;
        LeviesOut = total;
    }

    /// <summary>Sets how many levies a hall raises (0: none).</summary>
    internal void SetLevy(FolkDistrict d, int count)
    {
        d.LevySetting = Math.Max(0, count);
        Version++;
    }

    /// <summary>Whether a hall's levies march with the squad (<see cref="FolkDistrict.Squad"/>).</summary>
    internal void SetSquad(FolkDistrict d, bool on)
    {
        if (d.Squad == on) return;
        d.Squad = on;
        Version++;
    }

    /// <summary>Calls the levy in every hall (one in <see cref="Balance.FolkPerLevy"/> of its folk, one at least) or stands
    /// it all down. Returns how many it raises.</summary>
    internal int CallLevy(bool on)
    {
        int n = 0;
        foreach (var d in _districts)
        {
            d.LevySetting = on && d.Count > 0 ? Math.Max(1, d.Count / Balance.FolkPerLevy) : 0;
            n += d.Levy;
        }
        Version++;
        return n;
    }

    /// <summary>Whether any hall raises a levy.</summary>
    public bool LevyCalled => _districts.Any(d => d.LevySetting > 0);

    /// <summary>Dev mode only (demos): a hall filled with <paramref name="folk"/> folk at once. False if not in dev mode or no such hall.</summary>
    public bool DevFill(ColonySim sim, Room hall, int folk)
    {
        if (!sim.DevMode) return false;
        if (sim.Rooms.Version != _seenRooms) Sync(sim);
        if (DistrictOf(hall) is not { } d) return false;
        d.Units = Math.Min(d.CapacityUnits, folk * Unit);
        Version++;
        return true;
    }

    /// <summary>A levy of a hall (by room id) died: the hall has one folk fewer.</summary>
    internal void LevyFell(int hall)
    {
        if (_districts.Find(x => x.Room.Id == hall) is not { } d || d.Units <= 0) return;
        d.Units -= Math.Min(Unit, d.Units);
        Departed++;
        Version++;
    }

    /// <summary>A hall about to change hands (a site taken in war): its folk (in hundredths) and tier, taken out of it so they
    /// don't count as leaving when the hall drops out of this faction's districts.</summary>
    internal (int Units, int Tier) Release(ColonySim sim, Room hall)
    {
        if (sim.Rooms.Version != _seenRooms) Sync(sim);
        if (DistrictOf(hall) is not { } d) return (0, 0);
        var out_ = (d.Units, d.Tier);
        d.Units = 0;
        d.LevySetting = 0;
        d.Squad = false;
        Version++;
        return out_;
    }

    /// <summary>A hall come into this faction's hands, with the folk who stayed (<see cref="Release"/>d by its old owner).</summary>
    internal void Receive(ColonySim sim, Room hall, int units, int tier)
    {
        if (sim.Rooms.Version != _seenRooms) Sync(sim);
        if (DistrictOf(hall) is not { } d) return;
        d.Units = Math.Min(d.CapacityUnits, d.Units + units);
        d.Tier = Math.Clamp(tier, 0, Catalog.FolkTiers.Count - 1);
        _dirty = true;
        Version++;
    }

    /// <summary>Folk given to a god at a temple (<see cref="Lore.Faith"/>): taken from the halls nearest it first, whole
    /// folk only. Returns how many were taken.</summary>
    internal int Offer(Room temple, int count)
    {
        var at = Box(temple).Lo;
        int taken = 0;
        foreach (var d in _districts.Where(d => d.Units >= Unit).OrderBy(d => Dist(Box(d.Room).Lo, at)).ThenBy(d => d.Room.Id).ToList())
        {
            int n = Math.Min(count - taken, d.Units / Unit);
            d.Units -= n * Unit;
            taken += n;
            if (taken >= count) break;
        }
        if (taken > 0) { Departed += taken; Version++; }
        return taken;
    }

    /// <summary>A monument sacked: a share of the folk of the halls in its sphere flee (gone). Returns how many.</summary>
    internal int Scatter(Room monument, float share)
    {
        var box = Box(monument);
        int reach = SiteOf(monument)?.Reach ?? 0, gone = 0;
        foreach (var d in _districts)
        {
            if (d.Units <= 0 || !Culture.InReach(box, Box(d.Room), Math.Max(reach, 1))) continue;
            int n = (int)(d.Units * share) / Unit * Unit;
            d.Units -= n;
            gone += n / Unit;
        }
        Departed += gone;
        if (gone > 0) Version++;
        return gone;
    }

    /// <summary>Sets how many porters a hall sends (-1: its automatic share).</summary>
    internal void SetPorters(FolkDistrict d, int count)
    {
        d.PorterSetting = Math.Max(-1, count);
        Version++;
    }

    /// <summary>Puts folk on the move at a cell (on the route map if it is there, else kept until the next rebuild).</summary>
    private void Place(TilePos at, int travel, int leave, int pilgrim = 0, int gather = 0)
    {
        if (travel + leave + pilgrim + gather <= 0) return;
        if (Managed != null) return; // a civilization's folk don't walk: those who leave are simply gone
        if (_graph && _index.TryGetValue(at, out int i))
        {
            _travel[i] += travel;
            _leave[i] += leave;
            _pilg[i] += pilgrim;
            _gath[i] += gather;
            Activate(i, _active);
            return;
        }
        var m = _loose.GetValueOrDefault(at);
        _loose[at] = (m.Travel + travel, m.Leave + leave, m.Pilgrim + pilgrim, m.Gather + gather);
        _dirty = true;
    }

    private void Activate(int i, List<int> into)
    {
        if (_listed[i]) return;
        _listed[i] = true;
        into.Add(i);
    }

    // ---- Days: needs, tiers, arrivals, recruits ------------------------------------------------------------

    /// <summary>The worst-met need of a hall's own tier (what its folk leave over; <see cref="FolkDistrict.HeldBy"/> may be a
    /// need of the tier above, which only holds it back).</summary>
    private static int WorstOwn(FolkDistrict d)
    {
        int worst = -1;
        foreach (var need in Needs)
            if (need.Tier <= d.Tier && d.Wants(need) && (worst < 0 || d.Met[need.Index] < d.Met[worst])) worst = need.Index;
        return worst;
    }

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
                if (food < Balance.FolkFall) { leaving = Share(d.Units, Balance.FolkHungryLeave * LeaveFactor(d)); hungry = true; }
                else if (sat < Balance.FolkFall) leaving = Share(d.Units, Balance.FolkUnhappyLeave * LeaveFactor(d));
                if (leaving > 0)
                {
                    LeaveFrom(d, leaving);
                    if (leaving / Unit >= 5)
                        sim.Announce(Lore.Voice.Say(sim, "folk_leave_hall", Faction, d.Room.Id, ("folk", Lore.Voice.Folk(sim, Faction, leaving / Unit)), ("hall", d.Room.Name),
                            ("why", food < Balance.FolkFall ? "hungry" : $"short of {NeedName(WorstOwn(d))}")), Faction, EventKind.Loss, at: d.Room.Spot);
                }
            }
            if (++d.RecruitDays >= Balance.FolkRecruitDays && d.Count >= Balance.FolkPerRecruit && freeBeds > 0 && Recruit(sim, d))
            {
                d.RecruitDays = 0;
                freeBeds--;
            }
        }
        MonumentDay(sim, ref freeBeds);
        Defection(sim);
        Arrivals(sim, hungry);
        PilgrimsCome(sim);
        AllWants(sim);
        int prosperity = 0;
        foreach (var d in _districts) prosperity += d.Count * (d.Tier + 1);
        Prosperity = prosperity;
        Version++;
    }

    /// <summary>
    /// A day of a civilization's halls (see <see cref="Managed"/>): each need met as its sites' economy supplies it, tiers
    /// rise and fall as for any colony, monuments are assessed, rivals' halls under its culture may defect to it, and the
    /// day's newcomers (and any defectors or migrants waiting) move straight into the halls with room.
    /// </summary>
    internal void ManagedDay(ColonySim sim)
    {
        var managed = Managed ?? throw new InvalidOperationException("not a civilization's folk");
        _items = sim.Items;
        if (sim.Rooms.Version != _seenRooms) Sync(sim);
        else if (!_linked) Link(sim);
        Days++;
        foreach (var d in _districts)
        {
            if (d.Units > 0)
                foreach (var need in Needs)
                    if (d.Wants(need)) d.Met[need.Index] = d.Met[need.Index] * 0.5f + Math.Clamp(managed.Met(d, need), 0f, 1f) * 0.5f;
            Tiers(sim, d);
        }
        int noBeds = 0;
        MonumentDay(sim, ref noBeds);
        Defection(sim);
        int waiting = _queue;
        _queue = 0;
        foreach (var d in _districts)
        {
            int room = d.CapacityUnits - d.Units;
            if (room <= 0) continue;
            int come = Math.Min(room, Math.Max(0, managed.Newcomers(sim, d)) * Unit + waiting);
            int fromQueue = Math.Min(waiting, come);
            waiting -= fromQueue;
            d.Units += come;
            Arrived += (come - fromQueue) / Unit;
        }
        AllWants(sim);
        int prosperity = 0;
        foreach (var d in _districts) prosperity += d.Count * (d.Tier + 1);
        Prosperity = prosperity;
        Version++;
    }

    private static int Share(int units, float share) => Math.Min(units, Math.Max(Unit, (int)(units * share) / Unit * Unit));

    /// <summary>The share of leavers who still go from a hall: a temple in reach keeps some of them.</summary>
    private static float LeaveFactor(FolkDistrict d) => (100 - Math.Clamp(d.Room.Gift(Gift.Leaving), 0, 100)) / 100f;

    // ---- Monuments: ranks, perks, festivals, keepers ---------------------------------------------------------------

    private static List<TilePos> Crates(Room room) => room.PartsWithRole(PartRole.Input).OrderBy(p => p.Id).Select(p => p.Cells[0]).ToList();

    /// <summary>What this colony calls a monument, in its own race's words ("Monument", "Beacon").</summary>
    public string MonumentWord(ColonySim sim) => Catalog.Race(sim.Factions[Faction].Race).Monument;

    /// <summary>One thing raising a monument to its next rank asks: what, whether it is met, and how it stands.</summary>
    public readonly record struct RankNeed(string What, bool Met, string Have, bool Keystone = false);

    /// <summary>What raising a monument to its next rank asks, each with whether it is met (empty at rank V or for a market).</summary>
    public List<RankNeed> NextRank(ColonySim sim, FolkSite s)
    {
        var needs = new List<RankNeed>();
        if (s.Kind is not { } kind || s.Rank >= Culture.MaxRank) return needs;
        int next = s.Rank + 1, k = next - 1;
        int cells = Balance.MonumentCells[k], folk = Balance.MonumentFolk[k], tier = Balance.MonumentTier[k], made = Balance.MonumentMade[k];
        needs.Add(new($"{made} {kind.Good.Name.ToLowerInvariant()} made in all", s.Room.Made >= made, $"{Math.Min(s.Room.Made, made)}/{made}"));
        needs.Add(new($"{cells} floor cells", s.Room.Cells.Count >= cells, $"{s.Room.Cells.Count}/{cells}"));
        needs.Add(new($"{folk} folk living in its sphere", s.ServedFolk >= folk, $"{Math.Min(s.ServedFolk, folk)}/{folk}"));
        if (tier > 0)
            // The tier's number too, and "best so far": "a hall of Quickened ... has Clayborn" read to a player as if Clayborn were asked.
            needs.Add(new($"a hall risen to {Catalog.FolkTiers[tier].Name} (tier {tier + 1} of {Catalog.FolkTiers.Count}) in its sphere", s.BestTier >= tier,
                s.BestTier >= 0 ? $"best so far {Catalog.FolkTiers[s.BestTier].Name}, tier {s.BestTier + 1}" : "no hall yet"));
        if (kind.HasKeystone(next))
        {
            var (item, count) = kind.Keystones[k];
            int have = Rooms.Stock(s.Room, PartRole.Input, item, sim.Items, available: true);
            bool asked = needs.All(n => n.Met); // its crates ask for it only once the rest is met (goods aren't tied up early)
            needs.Add(new($"keystone: {count} {item.Name.ToLowerInvariant()} in its crates{(asked ? "" : " (asked for once the rest is met)")}", have >= count, $"{Math.Min(have, count)}/{count}", Keystone: true));
        }
        return needs;
    }

    /// <summary>Null if the monument can be raised now (dev mode skips the asks), else why not.</summary>
    public string? RaiseBlock(ColonySim sim, FolkSite s)
    {
        if (s.Kind is null) return "Only monuments rise in rank";
        if (s.Rank >= Culture.MaxRank) return $"{s.Room.Name} is already rank V, the highest";
        if (sim.DevMode) return null;
        foreach (var n in NextRank(sim, s))
            if (!n.Met) return $"Not yet: it needs {n.What} (has {n.Have})";
        return null;
    }

    /// <summary>Raises a monument a rank (see <see cref="RaiseBlock"/>): the keystone is set in place (used up); its sphere
    /// widens at once and its perks can go a level higher. Returns the announcement.</summary>
    internal string Raise(ColonySim sim, FolkSite s)
    {
        var kind = s.Kind!;
        int next = s.Rank + 1;
        if (kind.HasKeystone(next))
        {
            var (item, count) = kind.Keystones[next - 1];
            int left = count;
            foreach (var c in Crates(s.Room))
            {
                if (left <= 0) break;
                if (sim.Items.TryGet(c, out var pile) && pile.Type == item && pile.Available > 0) left -= sim.Items.Consume(c, left);
            }
        }
        sim.Rooms.SetRank(s.Room, next);
        Sync(sim); // its sphere takes hold now
        string msg = $"{s.Room.Name} rises to rank {Culture.Numeral(next)}: its sphere reaches {s.Reach} tiles, and its perks may be bought up to level {Culture.Numeral(next)}";
        sim.Announce(msg, Faction, EventKind.Good, at: s.Room.Spot);
        if (next == 3 || next == Culture.MaxRank)
            sim.Chronicle.Record(sim, Faction, Lore.ChronicleKind.MonumentRank, $"The Raising of {s.Room.Name} to Rank {Culture.Numeral(next)}",
                $"{s.Room.Name} rose to rank {Culture.Numeral(next)}, its sphere reaching {s.Reach} tiles", next == 3 ? 1 : 2, KeeperOf(sim, s), s.Room.Spot);
        return msg;
    }

    /// <summary>A monument's keeper, as a list for the chronicle (empty: none).</summary>
    private static List<Colonist> KeeperOf(ColonySim sim, FolkSite s) =>
        s.Room.Keeper >= 0 && sim.Colonists.FirstOrDefault(c => c.Id == s.Room.Keeper) is { } k ? [k] : [];

    /// <summary>Null if a perk's next level can be bought now, else why not: no perk goes above the monument's rank, and the
    /// store must hold its cost (dev mode: free, up to V).</summary>
    public string? PerkBlock(ColonySim sim, FolkSite s, int perk)
    {
        if (s.Kind is not { } kind || (uint)perk >= (uint)kind.Perks.Count) return "No such perk";
        int level = s.Room.PerkLevel(perk);
        if (level >= Culture.MaxRank) return $"{GiftInfo.Name(kind.Perks[perk].Gift)} is at its highest level";
        if (sim.DevMode) return null;
        if (level >= s.Rank) return $"Raise {s.Room.Name} to rank {Culture.Numeral(level + 1)} first: no perk goes above its rank";
        int cost = CulturePerk.Cost(level + 1);
        if (s.Room.Store < cost) return $"Its store holds {s.Room.Store} {kind.Good.Name.ToLowerInvariant()}; this level costs {cost}";
        return null;
    }

    /// <summary>Buys a perk's next level from the store (see <see cref="PerkBlock"/>); its gift reaches the sphere at once.</summary>
    internal string BuyPerk(ColonySim sim, FolkSite s, int perk)
    {
        var p = s.Kind!.Perks[perk];
        int level = s.Room.PerkLevel(perk) + 1;
        sim.Rooms.BuyPerk(s.Room, perk, sim.DevMode ? 0 : Math.Min(s.Room.Store, CulturePerk.Cost(level)));
        Sync(sim);
        string msg = $"{s.Room.Name}: {GiftInfo.Line(p.Gift, p.At(level))}{(s.Built ? $" within {s.Reach} tiles" : " once a station is built")}";
        sim.Announce(msg, Faction, at: s.Room.Spot);
        return msg;
    }

    // ---- Monuments, phase 3: the heart, guild seats, grandeur, great works, borders, defection -----------------------

    /// <summary>The colony's heart: its first monument with a station built (the lowest room id), or null. Newcomers,
    /// settlers, pilgrims and champions arrive there, and leavers set off from it (<see cref="ColonySim.ArrivalSpots"/>).</summary>
    public FolkSite? Heart
    {
        get
        {
            FolkSite? heart = null;
            foreach (var s in _sites)
                if (s.Kind != null && s.Built && s.Floor.Count > 0 && (heart is null || (s.Room.Won, s.Room.Id).CompareTo((heart.Room.Won, heart.Room.Id)) < 0)) heart = s; // one it won only if it has no other
            return heart;
        }
    }

    /// <summary>The built monuments whose sphere takes a room in (a great work's takes in every room of the colony).</summary>
    public IEnumerable<FolkSite> SpheresOver(Room room)
    {
        var box = Box(room);
        foreach (var s in _sites)
            if (s.Kind != null && s.Built && (s.Room.Great || s.Room == room || Culture.InReach(Box(s.Room), box, s.Reach))) yield return s;
    }

    /// <summary>Guild seats at a monument: its rank times its kind's seats a rank (the guildhall 3, the rest 1), and how many
    /// chartered workshops of the colony sit in its sphere.</summary>
    public (int Used, int Seats) Seats(ColonySim sim, FolkSite s)
    {
        int used = 0;
        var box = Box(s.Room);
        foreach (var r in sim.Rooms.All)
            if (r.Faction == Faction && r.Chartered && (s.Room.Great || Culture.InReach(box, Box(r), s.Reach))) used++;
        return (used, SeatsAt(s));
    }

    /// <summary>Null if a workshop can be chartered (<see cref="Room.CharterBlock"/>, then guild seats: a guild sits in a
    /// built monument's sphere, as many as the ranks of the monuments in reach seat), else why not.</summary>
    public string? CharterBlock(ColonySim sim, Room room)
    {
        if (room.CharterBlock is { } why) return why;
        if (room.Chartered) return null;
        var over = SpheresOver(room).ToList();
        if (over.Count == 0)
        {
            // The Guildmaster's charters beyond the spheres (docs/design/culture.md, The Council).
            int beyond = sim.Council.ChartersBeyond(sim, Faction);
            if (beyond <= 0) return $"A guild sits in a {MonumentWord(sim).ToLowerInvariant()}'s sphere: none reaches {room.Name} (a Guildmaster charters beyond them)";
            int out_ = 0;
            foreach (var r in sim.Rooms.All)
                if (r.Faction == Faction && r.Chartered && r != room && !SpheresOver(r).Any()) out_++;
            return out_ >= beyond ? $"No charter beyond the spheres free: the Guildmaster's {beyond} are all taken" : null;
        }
        int seats = over.Sum(SeatsAt), used = 0;
        foreach (var r in sim.Rooms.All)
            if (r.Faction == Faction && r.Chartered && r != room && over.Any(s => s.Room.Great || Culture.InReach(Box(s.Room), Box(r), s.Reach))) used++;
        return used >= seats ? $"No guild seat free: the {MonumentWord(sim).ToLowerInvariant()}s in reach seat {seats} (one a rank, a guildhall three), all taken" : null;
    }

    /// <summary>Guild seats a built monument gives: its rank times its kind's seats a rank.</summary>
    public static int SeatsAt(FolkSite s) => s.Rank * (s.Kind?.Seats ?? 1);

    /// <summary>What a cultural site's grandeur is made of: its size, what stands in it (stations and fittings), what it is
    /// built of (laid floors, walls by their quality, engraved stone round it) and the waterfall mist round it.</summary>
    public static (int Size, int Decor, int Materials, int Mist) GrandeurParts(ColonySim sim, Room room)
    {
        int size = room.Cells.Count / 2, decor = 0, floors = 0, walls = 0, mist = 0;
        float engraved = 0;
        foreach (var p in room.Parts)
            if (p.Built) decor += p.Role == PartRole.Machine ? 3 * p.Size : p.Role == PartRole.Auxiliary ? 4 * p.Size : 0;
        var inside = room.CellSet;
        var seen = new HashSet<(int, int)>();
        foreach (var c in inside)
        {
            int floor = sim.World.FloorAt(c);
            if (floor > 0) floors += World.FloorMaterials.All[Math.Min(floor, World.FloorMaterials.Count - 1)].Tier;
            for (int d = 0; d < 4; d++)
            {
                var n = new TilePos(c.X + (d == 0 ? 1 : d == 1 ? -1 : 0), c.Y + (d == 2 ? 1 : d == 3 ? -1 : 0), c.Z);
                if (inside.Contains(n) || !sim.World.InBounds(n)) continue;
                byte edge = sim.World.EdgeBetween(c, n);
                if (edge != 0) walls += World.WallMaterials.All[World.WallMaterials.Clamp(World.EdgeInfo.Material(edge))].Quality + 1;
                else if (sim.Engravings.TryGet(n, out var en)) engraved += Lore.Engravings.Grandeur(en); // an engraved block or rock face bounding it
            }
            var below = c.Offset(0, 0, -1); // an engraved floor underfoot
            if (sim.Engravings.TryGet(below, out var eb)) engraved += Lore.Engravings.Grandeur(eb);
            if (seen.Add((c.X / Fluids.Mist.Cell, c.Y / Fluids.Mist.Cell)) && sim.Mist.At(c) is var m && m >= Fluids.Mist.Felt)
                mist += m * 10 / Fluids.Mist.Full;
        }
        return (size, decor, (floors + walls) / 3 + (int)engraved, Math.Min(mist, Balance.GrandeurMistMax));
    }

    /// <summary>A cultural site's grandeur: the sum of <see cref="GrandeurParts"/> and what relics enshrined in it add (assessed at each day's turn and saved;
    /// every <see cref="Balance.GrandeurPerTile"/> widens its sphere a tile, up to <see cref="Balance.GrandeurReachMax"/>).</summary>
    public static int Grandeur(ColonySim sim, Room room)
    {
        var (a, b, c, d) = GrandeurParts(sim, room);
        return a + b + c + d + sim.Relics.GrandeurOf(room) + sim.Works.GrandeurOf(room); // (relics enshrined in it, paintings shown)
    }

    /// <summary>Null if a monument can become its kind's great work now, else why not: rank V, nobody in the world has it
    /// yet, its crates hold the goods and its store the cost (dev mode: free, but still only one in the world).</summary>
    public string? GreatBlock(ColonySim sim, FolkSite s)
    {
        if (s.Kind is not { Great: { } great } kind) return "Only monuments become great works";
        if (s.Room.Great) return $"{s.Room.Name} is {great.NameIn(sim.Factions[Faction].Race)} already";
        foreach (var r in sim.Rooms.All)
            if (r.Great && r.Type == kind.Room)
                return $"{great.NameIn(sim.Factions[r.Faction].Race)} stands already, at {r.Name}{(r.Faction != Faction ? $" ({sim.Factions[r.Faction].Name}'s)" : "")}: there is one in the world";
        if (sim.DevMode) return null;
        if (s.Rank < Culture.MaxRank) return $"Raise {s.Room.Name} to rank V first";
        foreach (var (item, count) in great.Items)
        {
            int have = Rooms.Stock(s.Room, PartRole.Input, item, sim.Items, available: true);
            if (have < count) return $"Its crates need {count} {item.Name.ToLowerInvariant()} (have {have})";
        }
        if (s.Room.Store < great.Store) return $"Its store holds {s.Room.Store} {kind.Good.Name.ToLowerInvariant()}; the great work costs {great.Store}";
        return null;
    }

    /// <summary>What a great work's crates still want (its goods, once the site is rank V and none stands in the world).</summary>
    private static bool GreatOpen(ColonySim sim, FolkSite s) =>
        s.Kind?.Great != null && !s.Room.Great && s.Rank >= Culture.MaxRank && !sim.Rooms.All.Any(r => r.Great && r.Type == s.Room.Type);

    /// <summary>Raises a monument into its kind's great work (see <see cref="GreatBlock"/>): the goods are set in place and
    /// the store spent; its gifts reach the whole colony from now on.</summary>
    internal string MakeGreat(ColonySim sim, FolkSite s)
    {
        var great = s.Kind!.Great!;
        if (!sim.DevMode)
            foreach (var (item, count) in great.Items)
            {
                int left = count;
                foreach (var c in Crates(s.Room))
                {
                    if (left <= 0) break;
                    if (sim.Items.TryGet(c, out var pile) && pile.Type == item && pile.Available > 0) left -= sim.Items.Consume(c, left);
                }
            }
        sim.Rooms.MakeGreat(s.Room, sim.DevMode ? 0 : great.Store);
        Sync(sim);
        string name = great.NameIn(sim.Factions[Faction].Race);
        string msg = $"{s.Room.Name} becomes {name}: its gifts reach the whole colony, and the world will hear of it";
        sim.Announce(msg, Faction, EventKind.Good, at: s.Room.Spot);
        sim.Chronicle.Record(sim, Faction, Lore.ChronicleKind.GreatWork, $"The Raising of {name}",
            $"{s.Room.Name} became {name}, a wonder no other colony can raise", 3, KeeperOf(sim, s), s.Room.Spot);
        sim.Epithets.RaisedWonder(sim, KeeperOf(sim, s));
        foreach (var f in sim.Factions)
            if (f.Id != Faction) sim.Announce($"{sim.Factions[Faction].Name} has raised {name}: no other can", f.Id, EventKind.Bad);
        return msg;
    }

    /// <summary>
    /// Culture borders: how strongly a colony's culture holds a cell: the best of its built monuments whose sphere takes it
    /// in, each its reach less its distance plus <see cref="Balance.BorderRankWeight"/> a rank (-1: none reaches it). The
    /// colony holding it strongest owns it (<see cref="CultureOwner"/>): a rival can't mark rooms out there, and its halls
    /// there may defect.
    /// </summary>
    public int Pressure(TilePos cell)
    {
        if (Managed is { Presses: false }) return -1; // a peaceful civilization claims no land
        int best = -1;
        foreach (var s in _sites) best = Math.Max(best, PressureOf(s, cell));
        return best;
    }

    /// <summary>Whether this colony's culture presses on land at all (a peaceful civilization's doesn't).</summary>
    public bool Presses => Managed is not { Presses: false };

    /// <summary>One cultural site's pressure on a cell: its reach left over at that distance plus its rank's weight, or -1
    /// out of reach (or not a built cultural site). <see cref="Pressure"/> is the best of a colony's.</summary>
    public static int PressureOf(FolkSite s, TilePos cell) => s.Kind == null || !s.Built ? -1 : PressureOf(s, Box(s.Room), cell);

    /// <summary><see cref="PressureOf(FolkSite, TilePos)"/> with the site's room box already measured (<see cref="Box"/>).</summary>
    public static int PressureOf(FolkSite s, (TilePos Lo, TilePos Hi) box, TilePos cell)
    {
        if (s.Kind == null || !s.Built) return -1;
        var (lo, hi) = box;
        long gx = Gap(lo.X, hi.X, cell.X, cell.X), gy = Gap(lo.Y, hi.Y, cell.Y, cell.Y), gz = 2L * Gap(lo.Z, hi.Z, cell.Z, cell.Z);
        double dist = Math.Sqrt(gx * gx + gy * gy + gz * gz);
        if (dist > s.Reach) return -1;
        return (int)(s.Reach - dist) + Balance.BorderRankWeight * s.Rank;
    }

    /// <summary>The colony whose culture holds a cell (strictly strongest <see cref="Pressure"/>), or -1 (nobody, or a tie).</summary>
    public static int CultureOwner(ColonySim sim, TilePos cell)
    {
        int owner = -1, best = -1;
        bool tie = false;
        foreach (var f in sim.Factions)
        {
            int p = f.Folk.Pressure(cell);
            if (p < 0) continue;
            if (p > best) { (owner, best, tie) = (f.Id, p, false); }
            else if (p == best) tie = true;
        }
        return tie ? -1 : owner;
    }

    /// <summary>Null if a colony may mark rooms out over a box, else why not: no cell of it lies where a rival's culture holds.</summary>
    public static string? BorderBlock(ColonySim sim, int faction, TilePos a, TilePos b)
    {
        if (sim.Factions.Count < 2) return null;
        int x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y), z0 = Math.Min(a.Z, b.Z), z1 = Math.Max(a.Z, b.Z);
        // The corners and the middle: a sphere is round, so if those are clear, so is the rest (near enough).
        foreach (var c in new[] { new TilePos(x0, y0, z0), new TilePos(x1, y0, z0), new TilePos(x0, y1, z0), new TilePos(x1, y1, z1), new TilePos((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2) })
        {
            // A colony's landing claim (Balance.LandingClaim) is its own to build on, whatever culture presses there (the peoples
            // keep their distance from a landing when they found a site: CivColonyGap).
            if (LandingClaimOf(sim, c) == faction) continue;
            if (CultureOwner(sim, c) is var o && o >= 0 && o != faction)
                return $"That lies within {sim.Factions[o].Name}'s culture: raise a {sim.Factions[faction].Folk.MonumentWord(sim).ToLowerInvariant()} here or nearer (cultural sites may stand in a rival's culture), or higher, to push the border back";
        }
        return null;
    }

    /// <summary>The colony whose landing claim (<see cref="Balance.LandingClaim"/>) covers a cell, or -1.</summary>
    public static int LandingClaimOf(ColonySim sim, TilePos cell)
    {
        foreach (var f in sim.Factions)
            if (!f.IsCiv && f.Landing is { } l && Math.Max(Math.Abs(l.X - cell.X), Math.Abs(l.Y - cell.Y)) <= Balance.LandingClaim) return f.Id;
        return -1;
    }

    /// <summary>Defection, at the day's turn: a rival's hall that lies within this colony's culture and is badly kept
    /// (<see cref="Balance.FolkDefectSatisfaction"/>) loses <see cref="Balance.FolkDefectShare"/> of its folk, who come down
    /// this colony's road instead.</summary>
    private void Defection(ColonySim sim)
    {
        if (sim.Factions.Count < 2 || _districts.Count == 0) return;
        foreach (var f in sim.Factions)
        {
            if (f.Id == Faction) continue;
            foreach (var d in f.Folk._districts)
            {
                if (d.Units < Unit * 10 || d.Satisfaction >= Balance.FolkDefectSatisfaction) continue;
                if (CultureOwner(sim, d.Anchor) != Faction || Civs.Diplomacy.Has(sim, Faction, f.Id, Civs.CivPact.Borders)) continue; // a border pact keeps folk home
                int units = Share(d.Units, Balance.FolkDefectShare);
                d.Units -= units;
                f.Folk.Departed += units / Unit;
                f.Folk.Version++;
                _queue += units;
                Arrived += units / Unit;
                sim.Announce($"{units / Unit} folk of {d.Room.Name} defect to {sim.Factions[Faction].Name}, whose culture they live in", f.Id, EventKind.Loss, at: d.Room.Spot);
                sim.Announce($"{units / Unit} folk of {sim.Factions[f.Id].Name}'s {d.Room.Name} come over to you, drawn by your culture", Faction, EventKind.Good, at: d.Room.Spot);
            }
        }
    }

    /// <summary>Null if the monument can hold a festival now, else why not.</summary>
    public string? FestivalBlock(ColonySim sim, FolkSite s)
    {
        if (s.Kind is null) return "Only monuments hold festivals";
        if (!s.Built) return "Build a station in it first: until then nobody comes";
        if (s.Festive(sim.Tick)) return "A festival is on already";
        if (!sim.DevMode && s.Room.Store < Balance.FestivalCost) return $"A festival costs {Balance.FestivalCost} {s.Kind.Good.Name.ToLowerInvariant()}; its store holds {s.Room.Store}";
        return null;
    }

    /// <summary>Holds a festival (see <see cref="FestivalBlock"/>): for half a day the folk of its sphere flock to it, its
    /// colonists are merrier and its halls rise sooner.</summary>
    internal string Festival(ColonySim sim, FolkSite s)
    {
        sim.Rooms.HoldFestival(s.Room, sim.DevMode ? 0 : Balance.FestivalCost, sim.Tick + Balance.FestivalTicks);
        Sync(sim);
        Gather(sim); // the first of them set off now
        var songs = sim.Works.In(s.Room.Id).Where(w => w.Form == Lore.WorkForm.Song).ToList();
        string sung = songs.Count == 0 ? "" : $" They sing «{songs[(int)(sim.Tick / Balance.Day % songs.Count)].Title}».";
        if (s.Room.Type.IsMeadHall && sim.Inn.Festival(sim, s.Room) is { Length: > 0 } played) sung += $" {played}";
        string msg = $"A festival at {s.Room.Name}: mood {GiftInfo.Amount(Gift.Mood, Balance.FestivalMood + sim.Works.SongMood(s.Room))}, tier rise {GiftInfo.Amount(Gift.TierRise, Balance.FestivalRise)} in its sphere.{sung}";
        sim.Announce(msg, Faction, EventKind.Good, at: s.Room.Spot);
        return msg;
    }

    /// <summary>Appoints a keeper (a colonist of this colony; -1 dismisses): its gifts rise by <see cref="Balance.KeeperBoost"/>%. A
    /// colonist keeps one monument at a time.</summary>
    internal string Appoint(ColonySim sim, FolkSite s, int colonist)
    {
        if (colonist >= 0)
            foreach (var other in _sites)
                if (other != s && other.Room.Keeper == colonist) sim.Rooms.SetKeeper(other.Room, -1);
        sim.Rooms.SetKeeper(s.Room, colonist);
        Sync(sim);
        var who = colonist >= 0 ? sim.Colonists.FirstOrDefault(c => c.Id == colonist) : null;
        string msg = who is null ? $"{s.Room.Name} has no keeper now" : $"{who.Name} keeps {s.Room.Name}: its gifts rise by {Balance.KeeperBoost}%";
        sim.Announce(msg, Faction, at: s.Room.Spot);
        return msg;
    }

    /// <summary>Null if a colonist can be appointed keeper of a monument, else why not.</summary>
    public string? KeeperBlock(ColonySim sim, FolkSite s, int colonist)
    {
        if (s.Kind is null) return "Only monuments have keepers";
        if (colonist < 0) return null;
        var c = sim.Colonists.FirstOrDefault(x => x.Id == colonist);
        if (c is null || c.Dead) return "No such colonist";
        if (c.Faction != Faction) return $"{c.Name} isn't one of yours";
        if (c.IsPorter) return "Porters are folk: a keeper is a colonist";
        return null;
    }

    /// <summary>Names a monument (empty: back to its type and number).</summary>
    internal void Rename(ColonySim sim, FolkSite s, string title)
    {
        string t = title.Trim();
        if (t.Length > 40) t = t[..40];
        sim.Rooms.SetTitle(s.Room, t.Length == 0 ? null : t);
    }

    /// <summary>A day of the monuments: keepers who are gone are dismissed, and a wandering champion may come (the war hall's
    /// gift: a chance a day, while a bed is free).</summary>
    private void MonumentDay(ColonySim sim, ref int freeBeds)
    {
        foreach (var s in _sites)
            if (s.Kind != null) sim.Rooms.SetGrandeur(s.Room, Grandeur(sim, s.Room)); // assessed at the day's turn
        foreach (var s in _sites)
            if (s.Room.Keeper >= 0 && !sim.Colonists.Any(c => c.Id == s.Room.Keeper && c.Faction == Faction && !c.Dead))
            {
                sim.Rooms.SetKeeper(s.Room, -1);
                sim.Announce(Lore.Voice.Say(sim, "keeper_lost", Faction, s.Room.Id, ("hall", s.Room.Name)), Faction, EventKind.Bad, at: s.Room.Spot);
            }
        int chance = _colonyGifts[(int)Gift.Champions];
        if (chance <= 0 || freeBeds <= 0) return;
        if (Procedural.Noise.Hash(unchecked((int)sim.Tick), Faction, 0x6a3, 17) * 100 >= chance) return;
        var at = sim.ArrivalSpots(1, Faction) is [var spot] ? spot : (TilePos?)null;
        if (at is null) return;
        int education = Math.Max(0, Catalog.EducationLevels.Count - 2); // learned, but Magisters are still taught
        var c = sim.AddColonist(sim.NameFor(Faction, unchecked((int)sim.Tick * 53 + 11), sim.ColonistsEver), at.Value, education, faction: Faction);
        foreach (var gear in new[] { "sword", "plate_armor" })
            if (Catalog.TryItem(gear, out var g)) c.PutOn(sim, g);
        freeBeds--;
        Recruited++;
        sim.Announce(Lore.Voice.Say(sim, "champion_joins", Faction, c.Id, ("name", c.Name)), c, EventKind.Arrival);
        sim.Chronicle.Record(sim, c, Lore.ChronicleKind.Arrival, $"The Coming of {c.Name}", $"{c.Name}, a wandering champion, came to {sim.Factions[Faction].Name}, drawn by the glory of its halls", 1);
    }

    private static float FoodMet(FolkDistrict d)
    {
        foreach (var n in Needs)
            if (n.Food) return d.Met[n.Index];
        return 1;
    }

    public static string NeedName(int need) => need >= 0 && need < Needs.Count ? Needs[need].Name.ToLowerInvariant() : "nothing";

    /// <summary>A day of a hall's needs, from its market crates (preferred goods first), then the markets' in reach; how well each was met.</summary>
    private void Consume(ColonySim sim, FolkDistrict d)
    {
        var crates = d.Room.PartsWithRole(PartRole.Input).OrderBy(p => p.Id).Select(p => p.Cells[0]).ToList();
        foreach (var market in d.MarketList)
            crates.AddRange(market.Room.PartsWithRole(PartRole.Input).OrderBy(p => p.Id).Select(p => p.Cells[0]));
        foreach (var need in Needs)
        {
            if (!d.Wants(need)) continue;
            int milli = need.Food ? need.PerDayMilli * (100 - Math.Min(90, d.Room.Gift(Gift.FoodUse))) / 100 : need.PerDayMilli; // a garden: they eat less
            d.Owed[need.Index] += (int)((long)d.Units * milli / Unit);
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
        int top = d.TopTier; // expansion needs a monument: outside every sphere, no higher than Artisans
        float worst = float.MaxValue;
        d.HeldBy = -1;
        bool ready = d.Tier < top && d.Units > 0, failing = false;
        int failingNeed = -1; // the worst-met need of its own tier: what a fall is blamed on
        foreach (var need in Needs)
        {
            if (!d.Wants(need)) continue;
            float met = d.Met[need.Index];
            if (met < Balance.FolkRise)
            {
                ready = false;
                if (met < worst) { worst = met; d.HeldBy = need.Index; }
            }
            if (need.Tier <= d.Tier && need.Tier > 0 && met < Balance.FolkFall)
            {
                if (!failing || met < d.Met[failingNeed]) failingNeed = need.Index;
                failing = true;
            }
        }
        // A day all its needs are met counts a step toward the rise; a library in reach makes each step count for more.
        d.RiseDays = ready ? d.RiseDays + Balance.FolkRiseStep * (100 + d.Room.Gift(Gift.TierRise)) / 100 : 0;
        d.FallDays = failing ? d.FallDays + 1 : 0;
        if (d.RiseDays >= Balance.FolkRiseDays * Balance.FolkRiseStep)
        {
            d.Tier++;
            d.RiseDays = 0;
            foreach (var need in Needs)
                if (need.Tier == d.Tier + 1) d.Met[need.Index] = 0; // the new tier reaches for the next
            sim.Announce(Lore.Voice.Say(sim, "hall_rises", Faction, d.Room.Id, ("hall", d.Room.Name), ("tier", d.TierInfo.Name), ("count", Lore.Voice.Folk(sim, Faction, d.Count)),
                ("wants", string.Join(", ", NextNeeds(d)))), Faction, EventKind.Good, at: d.Room.Spot);
        }
        else if (d.FallDays >= Balance.FolkFallDays)
        {
            d.Tier--;
            d.FallDays = 0;
            sim.Announce(Lore.Voice.Say(sim, "hall_falls", Faction, d.Room.Id, ("hall", d.Room.Name), ("tier", d.TierInfo.Name), ("need", NeedName(failingNeed))), Faction, EventKind.Bad, at: d.Room.Spot);
        }
    }

    private static IEnumerable<string> NextNeeds(FolkDistrict d) =>
        d.Tier + 1 < Catalog.FolkTiers.Count ? Catalog.FolkTiers[d.Tier + 1].Needs.Select(n => n.Name.ToLowerInvariant()) : ["nothing more"];

    /// <summary>Pilgrims set off for the monuments: <see cref="Balance.FolkPilgrimsPerRenown"/> a day per renown (not while
    /// the last days' still wait on the road).</summary>
    private void PilgrimsCome(ColonySim sim)
    {
        int renown = Renown;
        if (renown <= 0 || !ArrivalsCome) return;
        int n = renown * Balance.FolkPilgrimsPerRenown * (100 + _colonyGifts[(int)Gift.Pilgrims]) / 100;
        if (_pilgrimQueue >= n * Unit) return;
        _pilgrimQueue += n * Unit;
        var best = _sites.Where(s => s.IsGallery).Select(s => (Site: s, Shown: ShownAt(s.Room).OrderByDescending(t => t.Def.Renown).ThenBy(t => t.Index).FirstOrDefault()))
            .Where(x => x.Shown != default).OrderByDescending(x => x.Shown.Def.Renown).FirstOrDefault();
        sim.Announce(best.Site is { } site
            ? Lore.Voice.Say(sim, "pilgrims", Faction, n, ("n", $"{n}"), ("thing", best.Shown.Name.ToLowerInvariant()), ("site", site.Room.Name))
            : Lore.Voice.Say(sim, "pilgrims_plain", Faction, n, ("n", $"{n}")), Faction);
    }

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
        // A library in reach: a chance it learned one level more (never to the top: only Magisters teach Magisters).
        if (d.Room.Gift(Gift.Learning) is > 0 and var learning && education < Catalog.EducationLevels.Count - 2
            && Procedural.Noise.Hash(unchecked((int)sim.Tick), d.Room.Id, Faction, 0x1ea) * 100 < learning) education++;
        var c = sim.AddColonist(sim.NameFor(Faction, unchecked((int)sim.Tick * 41 + d.Room.Id), sim.ColonistsEver), at, education, faction: Faction);
        d.Units -= Unit;
        Recruited++;
        sim.Announce(education == 0 ? Lore.Voice.Say(sim, "hall_sends", Faction, c.Id, ("hall", d.Room.Name), ("name", c.Name))
            : Lore.Voice.Say(sim, "hall_sends_learned", Faction, c.Id, ("hall", d.Room.Name), ("name", c.Name), ("level", Catalog.EducationName(education))), c, EventKind.Arrival);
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
        long cap = 0, boosted = 0; // mead halls: more newcomers, by the share of hall room their spheres cover
        float drawn = 0; // halls outside every sphere draw fewer
        foreach (var d in _districts) { cap += d.Capacity; boosted += (long)d.Capacity * d.Room.Gift(Gift.Arrivals); drawn += d.Capacity * (d.InSphere ? 1 : Balance.FolkOutsideDraw); }
        float boost = cap > 0 ? boosted / (float)cap / 100f : 0;
        float draw = cap > 0 ? drawn / cap : 1;
        int n = Math.Min(free, Balance.FolkArrivalsBase + (int)(housed * Balance.FolkGrowth * (0.5f + sat) * (1 + 0.25f * tier) * (1 + Renown * Balance.FolkRenownDraw) * (1 + boost) * draw * sim.Council.FolkRate(sim, Faction)));
        int room = sim.Council.FolkRoom(sim, Faction); // the Hearthkeeper's limit
        if (n > room)
        {
            int turned = n - room;
            n = room;
            sim.Council.Welcomed(sim, Faction);
            sim.Announce($"{turned} newcomers are turned back on the road: the halls are at the folk limit of {sim.Council.FolkLimit(Faction)}", Faction);
            if (n <= 0) return;
        }
        else if (n > 0) sim.Council.Welcomed(sim, Faction);
        if (n <= 0) return;
        _queue += n * Unit;
        Arrived += n;
        sim.Announce(Lore.Voice.Say(sim, RoadReachable(sim) ? "folk_arrive" : "folk_stuck", Faction, n, ("folk", Lore.Voice.Folk(sim, Faction, n))), Faction);
    }

    /// <summary>Folk who come down the road now, outside the daily waves (tests, dev mode). Not a player action: dev tools and demos only.</summary>
    public void Welcome(int folk)
    {
        _queue += folk * Unit;
        Arrived += folk;
        Version++;
    }

    /// <summary>Dev mode: folk move straight into the halls with room (no walk from the road), up to their room.
    /// Returns how many found a place.</summary>
    internal int DevHouse(int folk)
    {
        int placed = 0;
        foreach (var d in _districts)
        {
            int room = Math.Min(folk - placed, (d.CapacityUnits - d.Units) / Unit);
            if (room <= 0) continue;
            d.Units += room * Unit;
            placed += room;
        }
        Arrived += placed;
        Version++;
        return placed;
    }

    /// <summary>Pilgrims who come down the road now, outside the daily ones (dev tools and demos only).</summary>
    public void WelcomePilgrims(int folk)
    {
        _pilgrimQueue += folk * Unit;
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
            var chosen = Pick(sim, crates, need, d.Capacity);
            Add(wants, chosen, Want(d.Capacity, need, chosen));
        }
        d.Room.HallWants = wants;
    }

    /// <summary>Units of a good the crates for <paramref name="folk"/> folk ask for to meet a need.</summary>
    private static int Want(float folk, FolkNeed need, ItemType item) =>
        Math.Max(1, (int)MathF.Ceiling(folk * need.PerDayMilli / 1000f / (need.Food ? Math.Max(1, item.Def.Nutrition) : 1) * Balance.FolkStockDays));

    /// <summary>The good a crate set should ask for to meet a need: one already stocked there while the colony can keep it
    /// up, else the first (preferred) one the colony holds enough of, else the one it holds most of (in need units, so
    /// meals for food), else the first. A hall is never held to a good the colony has a handful of while another fills it.</summary>
    private static ItemType Pick(ColonySim sim, List<TilePos> crates, FolkNeed need, float folk)
    {
        foreach (var item in need.Items)
            if (crates.Any(c => sim.Items.TryGet(c, out var p) && p.Type == item) && sim.Items.UnitsOf(item) >= Want(folk, need, item)) return item;
        foreach (var item in need.Items)
            if (sim.Items.UnitsOf(item) >= Want(folk, need, item)) return item;
        ItemType? best = null;
        long bestUnits = 0;
        foreach (var item in need.Items)
        {
            long units = (long)sim.Items.UnitsOf(item) * (need.Food ? Math.Max(1, item.Def.Nutrition) : 1);
            if (units > bestUnits) { best = item; bestUnits = units; }
        }
        return best ?? need.Items[0];
    }

    /// <summary>Units of a good a full hall uses a day to meet a need.</summary>
    private static float PerDay(FolkDistrict d, FolkNeed need, ItemType item) =>
        d.Capacity * need.PerDayMilli / 1000f / (need.Food ? Math.Max(1, item.Def.Nutrition) : 1);

    private static void Add(List<(ItemType, int)> wants, ItemType item, int n)
    {
        int at = wants.FindIndex(w => w.Item1 == item);
        if (at >= 0) wants[at] = (item, wants[at].Item2 + n);
        else wants.Add((item, n));
    }

    /// <summary>A market's crates: every need of the halls it serves, their share of it (a hall served by two markets
    /// asks each for half), for <see cref="Balance.FolkStockDays"/>.</summary>
    private static void MarketWants(ColonySim sim, FolkSite s)
    {
        var crates = s.Room.PartsWithRole(PartRole.Input).Select(p => p.Cells[0]).ToList();
        var wants = new List<(ItemType, int)>();
        foreach (var need in Needs)
        {
            float perDay = 0, folk = 0;
            foreach (var d in s.ServeList)
                if (d.Wants(need)) folk += (float)d.Capacity / d.MarketList.Count;
            ItemType? chosen = null;
            foreach (var d in s.ServeList)
            {
                if (!d.Wants(need)) continue;
                chosen ??= Pick(sim, crates, need, folk);
                perDay += PerDay(d, need, chosen.Value) / d.MarketList.Count;
            }
            if (chosen is { } item) Add(wants, item, Math.Max(1, (int)MathF.Ceiling(perDay * Balance.FolkStockDays)));
        }
        s.Room.HallWants = wants;
        sim.Rooms.KeepMarketCrates(sim, s.Room);
    }

    /// <summary>
    /// Monuments' crates beyond what their stations take (<see cref="Room.InputNeeds"/>): once everything else the next rank
    /// asks is met, its keystone. A gallery's spare crates are plinths: one each of the renowned goods the colony has but
    /// shows nowhere yet, most renowned first.
    /// </summary>
    private void MonumentWants(ColonySim sim)
    {
        var shown = new List<ItemType>();
        foreach (var s in _sites)
            if (s.IsGallery) shown.AddRange(Shown(sim.Items, s.Room));
        var wanted = Catalog.Items.Where(i => i.Renown > 0 && i.Kind == ItemKind.Good && !shown.Contains(i.Type) && sim.Items.UnitsOf(i.Type) > 0)
            .OrderByDescending(i => i.Renown).ThenBy(i => i.Type.Index).Select(i => i.Type).ToList();
        int next = 0;
        foreach (var s in _sites)
        {
            if (s.Kind is not { } kind) continue;
            s.Room.HallWants = [];
            var wants = new List<(ItemType, int)>();
            int up = s.Rank + 1;
            if (kind.HasKeystone(up) && NextRank(sim, s).All(n => n.Met || n.Keystone))
                Add(wants, kind.Keystones[up - 1].Item, kind.Keystones[up - 1].Count);
            if (s.Room.Type.IsTemple && sim.Faith.DedicationOf(s.Room.Id) is var god and >= 0 && sim.Faith.IsGod(god)) // its god's offerings, for sacrifice
                Add(wants, Lore.Faith.SacrificeFor(sim, sim.Faith.God(god)), Balance.SacrificeStock);
            if (s.Room.Type.IsMeadHall) // its instruments, kept to be played (never used up)
                foreach (var t in Lore.Inn.Wanted(sim)) Add(wants, t, 1);
            if (GreatOpen(sim, s)) // rank V and none in the world yet: its crates ask for the great work's goods
                foreach (var (item, count) in kind.Great!.Items) Add(wants, item, count);
            if (s.IsGallery)
            {
                foreach (var t in Shown(sim.Items, s.Room).Distinct())
                    if (!wants.Any(w => w.Item1 == t)) wants.Add((t, 1)); // keep what it shows
                int free = s.Room.Count(PartRole.Input) - CratesFor(s.Room.InputNeeds()) - CratesFor(wants);
                for (; free > 0 && next < wanted.Count; free--) wants.Add((wanted[next++], 1));
            }
            s.Room.HallWants = wants;
        }
    }

    private static int CratesFor(List<(ItemType Item, int Want)> wants)
    {
        int n = 0;
        foreach (var (item, want) in wants) n += (want + ItemInfo.StackLimit(item) - 1) / ItemInfo.StackLimit(item);
        return n;
    }

    // ---- Migration between colonies ---------------------------------------------------------------------

    /// <summary>
    /// Once a day with several colonies: the folk of each colony look at the others, and if one draws clearly better
    /// (<see cref="Draw"/> over <see cref="Balance.FolkMigrateMargin"/> more) and has room, up to
    /// <see cref="Balance.FolkMigrate"/> of them (scaled by the gap) walk out of the worst-kept halls and down that
    /// colony's road. Colonies in order; deterministic.
    /// </summary>
    internal static void Migrate(ColonySim sim)
    {
        var fs = sim.Factions;
        if (fs.Count < 2) return;
        var draw = new float[fs.Count];
        var room = new int[fs.Count];
        for (int k = 0; k < fs.Count; k++)
        {
            draw[k] = fs[k].Folk.Draw;
            room[k] = fs[k].Folk._districts.Count == 0 ? 0 : Math.Min(fs[k].Folk.Capacity - fs[k].Folk.Total, sim.Council.FolkRoom(sim, k)); // (a colony at its folk limit takes none)
        }
        for (int a = 0; a < fs.Count; a++)
        {
            var from = fs[a].Folk;
            if (from.Units < Unit || from.Managed != null) continue; // a civilization's folk stay with it (they would have to walk)
            int best = -1;
            for (int b = 0; b < fs.Count; b++)
                if (b != a && room[b] > 0 && draw[b] > draw[a] * (1 + Balance.FolkMigrateMargin) && (best < 0 || draw[b] > draw[best]) && WillGo(sim, a, b)) best = b;
            if (best < 0) continue;
            float pull = Math.Min(1f, (draw[best] - draw[a]) / Math.Max(0.01f, draw[best]));
            int units = Math.Min(room[best] * Unit, Share(from.Units, Balance.FolkMigrate * pull)) / Unit * Unit;
            if (units < Unit) continue;
            var to = fs[best].Folk;
            int left = units;
            foreach (var d in from._districts.OrderBy(d => d.Satisfaction).ThenBy(d => d.Room.Id).ToList())
            {
                if (left <= 0) break;
                int take = Math.Min(left, d.Units);
                if (take <= 0) continue;
                from.LeaveFrom(d, take);
                left -= take;
            }
            int moved = (units - left) / Unit;
            from.Departed -= moved; // counted as emigrants, not leavers
            from.Emigrated += moved;
            from.Version++;
            to._queue += moved * Unit;
            to.Immigrated += moved;
            to.Arrived += moved;
            to.Version++;
            room[best] -= moved;
            sim.Announce(Lore.Voice.Say(sim, "folk_move_out", a, moved, ("folk", Lore.Voice.Folk(sim, a, moved)), ("to", fs[best].Name)), a, EventKind.Loss);
            sim.Announce(Lore.Voice.Say(sim, "folk_move_in", best, moved, ("folk", Lore.Voice.Folk(sim, best, moved)), ("from", fs[a].Name)), best, EventKind.Good);
        }
    }

    /// <summary>
    /// Whether a colony's folk would move to another faction: any other colony; a computer-run people only when it is near
    /// (a site within <see cref="Balance.FolkMigrateCivReach"/> of one of their halls), not at war with them nor hostile to
    /// them, and no border pact keeps folk home. A playtest's folk left every day for the highest-tiered people in the
    /// world, three hundred tiles off, and for the one at war with them.
    /// </summary>
    private static bool WillGo(ColonySim sim, int from, int to)
    {
        if (!sim.Factions[to].IsCiv) return true;
        if (sim.Civs.OfFaction(to) is not { } civ || civ.Gone || civ.Wild) return false; // nobody leaves halls for a wild hive or burrow
        if (sim.Civs.Wars.AtWar(sim, from, to) || civ.Stance(sim, from) == Civs.CivStance.Hostile) return false;
        if (Civs.Diplomacy.Has(sim, from, to, Civs.CivPact.Borders)) return false;
        int reach = Balance.FolkMigrateCivReach;
        foreach (var d in sim.Factions[from].Folk._districts)
            foreach (var s in civ.Sites)
                if (Math.Abs(s.Center.X - d.Anchor.X) <= reach && Math.Abs(s.Center.Y - d.Anchor.Y) <= reach) return true;
        return false;
    }

    // ---- Flow --------------------------------------------------------------------------------------------

    private void Flow(ColonySim sim)
    {
        if (_districts.Count == 0) _queue = 0;
        bool visiting = false, monument = false;
        foreach (var s in _sites) { visiting |= s.Visitors + s.Locals > 0; monument |= s.Kind != null && s.Built; }
        if (!monument) _pilgrimQueue = 0;
        bool moving = _queue > 0 || _pilgrimQueue > 0 || visiting || _loose.Count > 0 || (_graph && _active.Count > 0);
        if (!moving)
        {
            if (_graph || _plan != null) Drop(); // nobody on the move: no map is needed (one is drawn up for the next wave)
            return;
        }
        if (_plan == null && (!_graph || (_dirty && sim.Tick - _builtTick >= Balance.FolkRebuildTicks))) StartPlan(sim);
        if (visiting) Release();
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
        if (_pilgrimQueue > 0 && _gate >= 0 && _dShrine[_gate] != Far)
        {
            int add = Math.Min(_pilgrimQueue, Math.Min(Balance.FolkSpawnPerStep, Balance.FolkTransitCap - _pilg[_gate]));
            if (add > 0)
            {
                _pilg[_gate] += add;
                _pilgrimQueue -= add;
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
            int t = _travel[i], l = _leave[i], g = _pilg[i], h = _gath[i];
            if (g + h > 0 && _dShrine[i] == 0 && sim.Rooms.RoomAt(_node[i]) is { } at && SiteOf(at) is { Kind: not null } site)
            {
                site.Visitors += g; // they look round the monument a while
                site.Locals += h;
                Pilgrims += g / Unit;
                g = h = 0;
                if (site.Visitors + site.Locals >= site.VisitCap) full = true; // the way in now leads to the next
                Version++;
            }
            if (g > 0)
            {
                if (_dShrine[i] == Far) { l += g; g = 0; } // no monument to go to: they go home
                else g = Move(i, g, _dShrine, _pilg, _nPilg, _inPilg, next);
                _nPilg[i] += g;
            }
            if (h > 0)
            {
                if (_dShrine[i] == Far) h = 0; // no monument with room: back home (they never left their hall's count)
                else h = Move(i, h, _dShrine, _gath, _nGath, _inGath, next);
                _nGath[i] += h;
            }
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
            if (_nTravel[i] + _nLeave[i] + _nPilg[i] + _nGath[i] > 0) Activate(i, next);
        }
        foreach (int i in _active) { _travel[i] = 0; _leave[i] = 0; _pilg[i] = 0; _gath[i] = 0; }
        int keep = 0;
        for (int k = 0; k < next.Count; k++)
        {
            int i = next[k];
            _travel[i] = _nTravel[i];
            _leave[i] = _nLeave[i];
            _pilg[i] = _nPilg[i];
            _gath[i] = _nGath[i];
            _nTravel[i] = _nLeave[i] = _inTravel[i] = _inLeave[i] = _nPilg[i] = _inPilg[i] = _nGath[i] = _inGath[i] = 0;
            if (_travel[i] + _leave[i] + _pilg[i] + _gath[i] > 0) next[keep++] = i;
            else _listed[i] = false;
        }
        next.RemoveRange(keep, next.Count - keep);
        _spare = _active;
        _active = next;
        if (full) _dirty = true; // a hall or a monument filled: the way in now leads to the next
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

    /// <summary>Pilgrims done looking round a monument set off (about <see cref="Balance.FolkPilgrimStay"/> ticks each):
    /// <see cref="Balance.FolkPilgrimSettle"/> of them for the halls while there is room, the rest home. Folk of the halls
    /// gathered there go home too (they never left their hall's count). A monument with room again takes walkers again.</summary>
    private void Release()
    {
        foreach (var s in _sites)
        {
            if (s.Visitors + s.Locals <= 0) continue;
            bool wasFull = s.Kind != null && s.Visitors + s.Locals >= s.VisitCap;
            if (s.Visitors > 0)
            {
                int go = Math.Min(s.Visitors, Math.Max(1, (int)((long)s.Visitors * Balance.FolkStepTicks / Balance.FolkPilgrimStay)));
                s.Visitors -= go;
                int room = _districts.Count == 0 ? 0 : Math.Max(0, (Capacity - Total) * Unit);
                int stay = Math.Min(room, (int)(go * Balance.FolkPilgrimSettle));
                _settled += stay;
                var at = s.Floor.Count > 0 ? s.Floor[s.Release++ % s.Floor.Count] : s.Anchor;
                Place(at, stay, go - stay);
            }
            if (s.Locals > 0)
                s.Locals -= Math.Min(s.Locals, Math.Max(1, (int)((long)s.Locals * Balance.FolkStepTicks / Balance.FolkPilgrimStay)));
            if (wasFull && s.Visitors + s.Locals < s.VisitCap) _dirty = true;
        }
        Version++;
    }

    /// <summary>
    /// Every <see cref="Balance.FolkGatherTicks"/>: each hall in the sphere of a built monument sends
    /// <see cref="Balance.FolkGatherShare"/> of its folk (<see cref="Balance.FestivalGather"/> times as many while a monument
    /// reaching it holds a festival) to gather at the monuments: they walk to the nearest one with room, look round a while
    /// and go home. They stay counted in their hall (a visit, not a move).
    /// </summary>
    private void Gather(ColonySim sim)
    {
        int open = 0;
        foreach (var s in _sites) if (s.Open) open++;
        if (open == 0) return;
        if (open > 1) _dirty = true; // the next monument's turn: the way there is drawn up
        foreach (var d in _districts)
        {
            if (d.Units < Unit) continue;
            bool reached = false, festive = false;
            foreach (var s in _sites)
                if (s.Kind != null && s.Built && s.ServeList.Contains(d)) { reached = true; festive |= s.Festive(sim.Tick); }
            if (!reached) continue;
            int n = (int)(d.Units * Balance.FolkGatherShare * (festive ? Balance.FestivalGather : 1));
            if (n <= 0) continue;
            var floor = Ordered(d.Room).Where(c => Movement.IsStandable(sim.World, c)).ToList();
            if (floor.Count == 0) continue;
            Place(floor[(int)((sim.Tick / Balance.FolkGatherTicks + d.Room.Id) % floor.Count)], 0, 0, 0, n);
        }
    }

    /// <summary>Takes the folk on the move off the route map (kept by position) and forgets the map.</summary>
    private void Drop()
    {
        if (_plan != null) { _sparePlan ??= _plan; _plan = null; } // a map being drawn up is abandoned too (its buffers kept)
        if (!_graph) return;
        foreach (int i in _active)
        {
            if (_travel[i] + _leave[i] + _pilg[i] + _gath[i] == 0) continue;
            var m = _loose.GetValueOrDefault(_node[i]);
            _loose[_node[i]] = (m.Travel + _travel[i], m.Leave + _leave[i], m.Pilgrim + _pilg[i], m.Gather + _gath[i]);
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
        public int[] AdjStart = [], AdjArr = [], CostArr = [], DHall = [], DGate = [], DShrine = [];
        public readonly List<TilePos> Shrines = new();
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
        p.Shrines.Clear();
        p.Straight = p.Stretch = 0;
        foreach (var d in _districts)
            foreach (var c in Ordered(d.Room))
                if (Movement.IsStandable(sim.World, c)) p.Halls.Add(c);
        // Walkers head for one monument at a time, each in turn (by the gathering round): over a day the folk of a hall
        // visit every monument in reach, not only the nearest. A full one is passed by for the next.
        var open = _sites.Where(s => s.Open).ToList();
        var target = open.FirstOrDefault(s => s.Festive(sim.Tick)) // a festival draws everyone
            ?? (open.Count > 0 ? open[(int)(sim.Tick / Balance.FolkGatherTicks % open.Count)] : null);
        foreach (var s in _sites)
            if (s.Kind != null && s.Built)
                foreach (var c in Ordered(s.Room))
                    if (Movement.IsStandable(sim.World, c)) { p.Halls.Add(c); if (s == target) p.Shrines.Add(c); }
        if (p.Gate is { } gate)
            foreach (var room in _districts.Select(d => d.Room).Concat(_sites.Where(s => s.Kind != null && s.Built).Select(s => s.Room)))
            {
                // The farthest hall's (or monument's) nearest floor from the road: the ellipse must take in every one.
                int near = int.MaxValue;
                foreach (var c in room.Cells) near = Math.Min(near, Math.Max(Math.Abs(c.X - gate.X), Math.Abs(c.Y - gate.Y)));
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
                Fit(ref p.DShrine, n);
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
            // Walking distance to the nearest hall with room (phase 1), to the nearest monument (2), then to the road (3): Dijkstra.
            var dist = p.Phase == 1 ? p.DHall : p.Phase == 2 ? p.DShrine : p.DGate;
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
                var shrines = new List<int>();
                foreach (var c in p.Shrines)
                    if (p.Index.TryGetValue(c, out int k)) shrines.Add(k);
                shrines.Sort();
                StartDistances(p, p.DShrine, shrines);
                p.Phase = 2;
                continue;
            }
            if (p.Phase == 2)
            {
                StartDistances(p, p.DGate, p.Gate is { } gate && p.Index.TryGetValue(gate, out int gi) ? [gi] : []);
                p.Phase = 3;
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
        (_dHall, p.DHall) = (p.DHall, _dHall); (_dGate, p.DGate) = (p.DGate, _dGate); (_dShrine, p.DShrine) = (p.DShrine, _dShrine);
        _sparePlan = p; // the old map's buffers, for the next plan
        if (_travel.Length < _nodes)
        {
            int size = Math.Max(_nodes, _travel.Length * 2);
            _travel = new int[size]; _leave = new int[size]; _nTravel = new int[size]; _nLeave = new int[size]; _inTravel = new int[size]; _inLeave = new int[size];
            _pilg = new int[size]; _nPilg = new int[size]; _inPilg = new int[size];
            _gath = new int[size]; _nGath = new int[size]; _inGath = new int[size];
            _listed = new bool[size];
        }
        else
        {
            foreach (var a in new[] { _travel, _leave, _nTravel, _nLeave, _inTravel, _inLeave, _pilg, _nPilg, _inPilg, _gath, _nGath, _inGath }) Array.Clear(a, 0, _nodes);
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
            if (!_index.TryGetValue(pos, out int i)) { _queue += m.Travel; _pilgrimQueue += m.Pilgrim; continue; } // lost their way: back to the road
            _travel[i] += m.Travel;
            _leave[i] += m.Leave;
            _pilg[i] += m.Pilgrim;
            _gath[i] += m.Gather;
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

    /// <summary>Follows the rooms now if they changed (rooms deleted or handed over outside the folk's tick).</summary>
    internal void Follow(ColonySim sim)
    {
        if (sim.Rooms.Version != _seenRooms) Sync(sim);
    }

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
        foreach (var (p, m) in loose) { Net.SnapIO.Write(w, p); w.Write(m.Travel); w.Write(m.Leave); w.Write(m.Pilgrim); }
        // Version 20: markets, monuments, pilgrims, migrants.
        w.Write(_pilgrimQueue); w.Write(Pilgrims); w.Write(_settled); w.Write(Emigrated); w.Write(Immigrated);
        w.Write(_sites.Count);
        foreach (var s in _sites)
        {
            w.Write(s.Room.Id); w.Write(s.Visitors); w.Write(s.Release);
            Net.SnapIO.Write(w, s.Anchor);
            w.Write(s.Room.HallWants.Count);
            foreach (var (item, want) in s.Room.HallWants) { w.Write((int)item.Index); w.Write(want); }
        }
        // Version 21: porters.
        w.Write(PortersOut);
        foreach (var d in _districts) { w.Write(d.PorterSetting); w.Write(d.PortersOut); }
        // Version 24: monuments as workshops (their store, perks, keeper and festival are saved with the rooms): who gathers there.
        foreach (var s in _sites) w.Write(s.Locals);
        foreach (var (_, m) in loose) w.Write(m.Gather);
        // Version 25: porters resting.
        foreach (var d in _districts) w.Write(d.PorterRestUntil);
        // Version 33: levies.
        w.Write(LeviesOut);
        foreach (var d in _districts) { w.Write(d.LevySetting); w.Write(d.LeviesOut); }
        // Version 82: halls whose levies march with the squad.
        foreach (var d in _districts) w.Write(d.Squad);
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
        bool v20 = !Net.SnapIO.Before(20);
        int m = r.ReadInt32();
        for (int k = 0; k < m; k++) _loose[Net.SnapIO.ReadPos(r)] = (r.ReadInt32(), r.ReadInt32(), v20 ? r.ReadInt32() : 0, 0);
        _sites.Clear();
        if (v20)
        {
            _pilgrimQueue = r.ReadInt32(); Pilgrims = r.ReadInt32(); _settled = r.ReadInt32(); Emigrated = r.ReadInt32(); Immigrated = r.ReadInt32();
            int ns = r.ReadInt32();
            for (int k = 0; k < ns; k++)
            {
                int id = r.ReadInt32();
                var s = new FolkSite { Room = rooms.All.First(x => x.Id == id), Visitors = r.ReadInt32(), Release = r.ReadInt32(), Anchor = Net.SnapIO.ReadPos(r) };
                var wants = new List<(ItemType, int)>();
                int nw = r.ReadInt32();
                for (int q = 0; q < nw; q++) wants.Add((new ItemType((ushort)r.ReadInt32()), r.ReadInt32()));
                s.Room.HallWants = wants;
                _sites.Add(s);
            }
        }
        if (!Net.SnapIO.Before(21))
        {
            PortersOut = r.ReadInt32();
            foreach (var d in _districts) { d.PorterSetting = r.ReadInt32(); d.PortersOut = r.ReadInt32(); }
        }
        if (!Net.SnapIO.Before(24))
        {
            foreach (var s in _sites) s.Locals = r.ReadInt32();
            foreach (var (p, mv) in _loose.OrderBy(e => e.Key.Z).ThenBy(e => e.Key.Y).ThenBy(e => e.Key.X).ToList()) _loose[p] = mv with { Gather = r.ReadInt32() };
        }
        else if (!Net.SnapIO.Before(23))
            foreach (var s in _sites) { r.ReadSingle(); r.ReadInt32(); r.ReadInt32(); Net.SnapIO.ReadInts(r); } // upkeep, gone since 24
        if (!Net.SnapIO.Before(25))
            foreach (var d in _districts) d.PorterRestUntil = r.ReadInt64();
        if (!Net.SnapIO.Before(33))
        {
            LeviesOut = r.ReadInt32();
            foreach (var d in _districts) { d.LevySetting = r.ReadInt32(); d.LeviesOut = r.ReadInt32(); }
        }
        if (!Net.SnapIO.Before(82))
            foreach (var d in _districts) d.Squad = r.ReadBoolean();
        if (Net.SnapIO.Before(23))
            foreach (var d in _districts) d.RiseDays *= Balance.FolkRiseStep; // days toward a rise became steps
        _linked = false; // markets in reach and floors are derived: linked again next tick
        _graph = false;
        _dirty = true;
    }

}

/// <summary>What runs a civilization's folk (<see cref="Folk.Managed"/>): how well its economy meets each need of a hall,
/// and how many newcomers come to a hall today.</summary>
internal interface IManagedFolk
{
    float Met(FolkDistrict hall, FolkNeed need);
    int Newcomers(ColonySim sim, FolkDistrict hall);
    /// <summary>Whether its culture presses on rivals' land (borders, defection): off for a peaceful civilization.</summary>
    bool Presses { get; }
}
