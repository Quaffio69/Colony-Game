using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.World;

namespace Colony.Core.Civs;

/// <summary>How a civilization stands toward another faction (from its <see cref="Civilization.Opinion"/>).</summary>
public enum CivStance : byte { Hostile, Wary, Neutral, Friendly }

/// <summary>
/// A computer-run civilization (Dwarf Fortress's entities): one people of one race, holding several <see cref="CivSite"/>s
/// that each grow round a monument by its people's rules. It owns its sites' rooms through its own <see cref="Faction"/>
/// (so spheres, ranks, perks and culture borders work as for any colony); its folk are counts run by its economy
/// (<see cref="IManagedFolk"/>); it has no colonists. Its temper is rolled within its people's leanings, so two
/// civilizations of one race still differ, and each site rolls its own character within the civilization's.
/// </summary>
public sealed class Civilization : IManagedFolk
{
    public required int Id { get; init; }
    /// <summary>The faction that owns its rooms (<see cref="Faction.Civ"/> points back here).</summary>
    public required int Faction { get; init; }
    public required int Race { get; init; }
    public required string Name { get; init; }
    /// <summary>Its seed: every roll of its own is a hash of this.</summary>
    public required int Seed { get; init; }
    /// <summary>Its people (<see cref="Peoples.All"/>): its race's civilization, or its wild folk.</summary>
    public int PeopleIndex { get; internal set; }
    /// <summary>How it builds: its people's style when it was founded (a civilization from before styles keeps the old
    /// halls, so its buildings stand as planned).</summary>
    public CivStyle Style { get; internal set; }
    public PeopleDef People => Peoples.ByIndex(PeopleIndex);
    public bool Wild => People.Wild;
    public CivRules Rules => CivRules.For(People);

    /// <summary>Its temper, rolled within its people's leanings: how eagerly it spreads, how much it puts into monuments,
    /// how near others it settles and how fast it warms to them.</summary>
    public float Expansion { get; internal set; }
    public float Pride { get; internal set; }
    public float Openness { get; internal set; }
    /// <summary>How it builds, rolled within its people's leanings (each site rolls again round these).</summary>
    public float Density { get; internal set; }
    public float Straightness { get; internal set; }
    public float Spread { get; internal set; }

    internal readonly List<CivSite> SiteList = new();
    public IReadOnlyList<CivSite> Sites => SiteList;
    /// <summary>The day it last founded a site.</summary>
    public int LastFounded { get; internal set; }
    /// <summary>Sites it has ever founded (names are drawn from this, so a lost site's name isn't reused).</summary>
    internal int Founded;
    /// <summary>What has passed between it and each faction (by id): friction where cultures meet, eased by time.
    /// Added to its people's attitude to that faction's race (<see cref="Opinion"/>).</summary>
    internal int[] Grudge = [];
    /// <summary>Its own lean toward everyone (temper and a roll), added to every opinion.</summary>
    internal int Warmth;
    /// <summary>Its own lean toward everyone (part of every opinion).</summary>
    public int Temper => Warmth;
    /// <summary>What each faction (by id) has done by it (gifts, trade, insults, tribute paid or refused), -60..60,
    /// fading slowly toward what their pacts hold it at (<see cref="Diplomacy"/>).</summary>
    internal int[] Regard = [];
    /// <summary>Its pacts with each faction (by id).</summary>
    internal CivPact[] PactList = [];
    /// <summary>The day it last sent an envoy to each faction (by id).</summary>
    internal int[] EnvoyDay = [];

    /// <summary>Its pacts with a faction.</summary>
    public CivPact Pacts(int faction) => (uint)faction < (uint)PactList.Length ? PactList[faction] : CivPact.None;
    /// <summary>What a faction has done by it, -60..60 (part of its <see cref="Opinion"/>).</summary>
    public int RegardOf(int faction) => (uint)faction < (uint)Regard.Length ? Regard[faction] : 0;
    /// <summary>Its grudge against a faction (culture pressing its hearts), -60..0.</summary>
    public int GrudgeOf(int faction) => (uint)faction < (uint)Grudge.Length ? Grudge[faction] : 0;

    /// <summary>Its per-faction records grown to cover every faction.</summary>
    internal void Ensure(int factions)
    {
        if (Grudge.Length < factions) Array.Resize(ref Grudge, factions);
        if (Regard.Length < factions) Array.Resize(ref Regard, factions);
        if (PactList.Length < factions) Array.Resize(ref PactList, factions);
        if (EnvoyDay.Length < factions) Array.Resize(ref EnvoyDay, factions);
    }

    /// <summary>Set by <see cref="Civilizations"/>: the difficulty it plays at (index into the Balance arrays).</summary>
    internal int Level;
    /// <summary>Whether its culture presses on rivals' land (borders, defection): off when peaceful.</summary>
    public bool Presses { get; internal set; } = true;

    /// <summary>How it regards a faction, -100..100: its people's attitude to that faction's race (as it is now: a
    /// player picks a side after landing), its own warmth, friction where cultures meet (its grudge) and what that faction
    /// has done by it (its regard: gifts, trade, insults, tribute). Itself: 100.</summary>
    public int Opinion(ColonySim sim, int faction)
    {
        if (faction == Faction) return 100;
        if ((uint)faction >= (uint)sim.Factions.Count) return 0;
        return Math.Clamp(People.Attitude(sim.Factions[faction].Race) + Warmth + GrudgeOf(faction) + RegardOf(faction) + sim.Ways.Warmth(this, faction) + sim.Council.Opinion(sim, faction) + sim.Faith.Warmth(this, faction, sim.Tick), -100, 100);
    }

    public CivStance Stance(ColonySim sim, int faction) => Opinion(sim, faction) switch
    {
        <= Balance.CivHostile => CivStance.Hostile,
        < Balance.CivWary => CivStance.Wary,
        >= Balance.CivFriendly => CivStance.Friendly,
        _ => CivStance.Neutral,
    };

    public static string StanceName(CivStance s) => s switch
    {
        CivStance.Hostile => "Hostile",
        CivStance.Wary => "Wary",
        CivStance.Friendly => "Friendly",
        _ => "Neutral",
    };

    /// <summary>The site a room belongs to, or null.</summary>
    public CivSite? SiteOfRoom(int roomId)
    {
        foreach (var s in SiteList)
            if (s.RoomIds.Contains(roomId)) return s;
        return null;
    }

    /// <summary>Whether it is no more: every site it founded lost.</summary>
    public bool Gone => !SiteList.Exists(s => !s.Outpost);

    /// <summary>Folk living in its halls, all told.</summary>
    public int FolkCount(ColonySim sim) => sim.Factions[Faction].Folk.Housed;

    // ---- Its folk (IManagedFolk) ----------------------------------------------------------------------------------

    /// <summary>How well a hall's need is met: commoners' needs always are; each tier above opens up as its site's industry
    /// passes that tier's mark (<see cref="Balance.CivTierIndustry"/>).</summary>
    public float Met(FolkDistrict hall, FolkNeed need)
    {
        var site = SiteOfRoom(hall.Room.Id);
        float industry = site?.Industry ?? 0;
        if (need.Tier <= 0) return 0.97f;
        int tier = Math.Min(need.Tier, Balance.CivTierIndustry.Length - 1);
        return Math.Clamp((industry - Balance.CivTierIndustry[tier]) / Balance.CivIndustryRamp, 0f, 0.97f);
    }

    /// <summary>A day's newcomers to a hall: its share of the site's base, plus a share of those it houses.</summary>
    public int Newcomers(ColonySim sim, FolkDistrict hall)
    {
        var site = SiteOfRoom(hall.Room.Id);
        if (site is null) return 0;
        int halls = Math.Max(1, site.Halls(sim).Count);
        float n = ((float)Balance.CivArrivalsBase / halls + hall.Count * Balance.CivGrowth[Level]) * (Wild ? Balance.CivWildGrowth : 1f); // wild folk grow slower
        int whole = (int)n;
        if (Procedural.Noise.Hash(sim.Civs.Day, hall.Room.Id, Id, 0x6e3) < n - whole) whole++;
        return whole;
    }

    public override string ToString() => Name;
}

/// <summary>
/// One site of a civilization (a hold, a landing, a town): a heart monument it grows round, its halls, any later
/// cultural sites, and the roads between them, laid out by its people's rules over the land it stands on. Its character
/// (how dense, how straight its roads, how far it spreads, walls or not, what it paves with) is rolled per site.
/// </summary>
public sealed class CivSite
{
    public required int Id { get; init; }
    public int Civ { get; internal set; } // (a site taken by another people changes hands)
    public required string Name { get; init; }
    /// <summary>Its centre: the standing cell in the middle of its heart monument.</summary>
    public required TilePos Center { get; init; }
    /// <summary>The civilization day it was founded.</summary>
    public required int FoundedDay { get; init; }

    /// <summary>Work banked toward its next building step.</summary>
    public float Labour { get; internal set; }
    /// <summary>What its workshops (abstract) turn out: supplies its halls' needs tier by tier, and stands in for keystones.</summary>
    public float Industry { get; internal set; }
    public float Density { get; internal set; }
    public float Straightness { get; internal set; }
    public float Spread { get; internal set; }
    public bool Walled { get; internal set; }
    public bool Plaza { get; internal set; }
    /// <summary>Its floor, road and wall materials.</summary>
    public int Floor { get; internal set; }
    public int Road { get; internal set; }
    public int Wall { get; internal set; }
    /// <summary>Its roof material (0: it roofs nothing; sites from before roofs).</summary>
    public int Roof { get; internal set; }
    /// <summary>The walls of its storeys over the ground floor, of its towers, and its towers' roofs (since snapshot 40;
    /// older sites: its wall and roof throughout).</summary>
    public int Upper { get; internal set; }
    public int Accent { get; internal set; }
    public int AccentRoof { get; internal set; }
    /// <summary>The site of its people it is joined to (a tunnel or a highway, <see cref="CivRules.Link"/>), or -1; the day
    /// it last tried; the cells of the way (a highway's are claimed like its streets).</summary>
    public int LinkedTo { get; internal set; } = -1;
    public int LinkTried { get; internal set; } = int.MinValue / 2;
    internal readonly List<TilePos> LinkCells = new();
    public IReadOnlyList<TilePos> Link => LinkCells;
    /// <summary>Whether its link is a tunnel (under the ground) rather than a highway.</summary>
    public bool Tunnel { get; internal set; }
    /// <summary>The last building step it found nowhere to put, and the day: it tries something else for a few days.</summary>
    public string? Stuck { get; internal set; }
    public int StuckDay { get; internal set; }
    /// <summary>Building steps taken (a salt for its rolls).</summary>
    public int Steps { get; internal set; }

    /// <summary>Its rooms by id: the heart monument first, then halls and cultural sites in the order raised.</summary>
    internal readonly List<int> RoomIds = new();
    /// <summary>Its streets as planned (standing cells) and the way each was laid (0..7, <see cref="CivRules.Dirs"/>): plots
    /// are taken along them, but a cell is paved only once a building needs the way there (<see cref="RoadPaved"/>).</summary>
    internal readonly List<TilePos> RoadCells = new();
    internal readonly List<byte> RoadDirs = new();
    /// <summary>Each planned cell's way back toward the heart: the index of the cell it was laid on from (-1: off the heart).</summary>
    internal readonly List<int> RoadParent = new();
    /// <summary>Whether each planned cell is paved yet.</summary>
    internal readonly List<bool> RoadPaved = new();
    /// <summary>Its paved road cells, in the order paved.</summary>
    internal readonly List<TilePos> PavedCells = new();
    /// <summary>Boxes of columns it has taken for its rooms (the heart's whole reserve, each hall's or site's plot).</summary>
    internal readonly List<(int X0, int Y0, int X1, int Y1)> Plots = new();

    /// <summary>Its paved roads (what you see, and what its folk and champions walk).</summary>
    public IReadOnlyList<TilePos> Roads => PavedCells;
    /// <summary>What it works round its halls: fields, workshops and store yards, in the order laid out.</summary>
    internal readonly List<CivWork> WorkList = new();
    /// <summary>The goods its yards show: a pile kind and how full (1..255) on each yard cell that holds one.</summary>
    internal readonly List<CivGoods> GoodsList = new();
    /// <summary>Its champions: colonists of its civilization (by id) who lead it, walk its streets and guard it.</summary>
    internal readonly List<int> ChampionIds = new();
    public IReadOnlyList<int> Champions => ChampionIds;
    /// <summary>Its levy under arms (colonists by id): folk of its halls called out when foes come near (<see cref="Wars"/>).</summary>
    internal readonly List<int> LevyIds = new();
    public IReadOnlyList<int> Levies => LevyIds;
    /// <summary>The tick a foe was last near it (its levy goes home a while after).</summary>
    internal long LevyLastFoe = long.MinValue / 2;
    /// <summary>A siege of its heart: the colony holding it, and ticks held (0: none).</summary>
    public int SiegeBy { get; internal set; } = -1;
    public long SiegeHold { get; internal set; }
    /// <summary>The civilization day it was last sacked.</summary>
    public int SackedDay { get; internal set; } = int.MinValue / 2;
    /// <summary>The colony it was taken from (-1: one it founded): a colony's heart its people hold, an outpost that never
    /// grows, given back at peace (<see cref="Wars"/>).</summary>
    public int TakenFrom { get; internal set; } = -1;
    public bool Outpost => TakenFrom >= 0;
    /// <summary>Civilization days running it has had no folk or levy (it falls to ruin at <see cref="Balance.RuinEmptyDays"/>).</summary>
    public int EmptyDays { get; internal set; }
    /// <summary>What it has to trade, units by item index (null until its first day).</summary>
    internal int[]? Stock;

    public IReadOnlyList<CivWork> Works => WorkList;
    public IReadOnlyList<CivGoods> Goods => GoodsList;
    public int Count(CivWorkKind kind) => WorkList.Count(w => w.Kind == kind);

    /// <summary>Its rooms as they stand (a room lost to a cave-in or a dig drops out).</summary>
    public List<Room> Rooms(ColonySim sim)
    {
        var list = new List<Room>(RoomIds.Count);
        foreach (int id in RoomIds)
            if (sim.Rooms.ById(id) is { } r) list.Add(r);
        return list;
    }

    public List<Room> Halls(ColonySim sim) => Rooms(sim).Where(r => r.Type.IsHall).ToList();
    public List<Room> Monuments(ColonySim sim) => Rooms(sim).Where(r => r.Type.IsCulture).ToList();

    /// <summary>Its heart monument (the first it raised), or null if it is gone.</summary>
    public Room? Heart(ColonySim sim) => RoomIds.Count > 0 ? sim.Rooms.ById(RoomIds[0]) is { Type.IsCulture: true } r ? r : null : null;

    /// <summary>Folk living in its halls.</summary>
    public int Folk(ColonySim sim)
    {
        var folk = sim.Factions[sim.Civs.All[Civ].Faction].Folk;
        int n = 0;
        foreach (var r in Halls(sim))
            if (folk.DistrictOf(r) is { } d) n += d.Count;
        return n;
    }

    /// <summary>Room for folk in its halls.</summary>
    public int Capacity(ColonySim sim)
    {
        int n = 0;
        foreach (var r in Halls(sim)) n += r.Cells.Count * Balance.FolkPerCell;
        return n;
    }

    /// <summary>Its heart's rank (0 if the heart is gone).</summary>
    public int Rank(ColonySim sim) => Heart(sim)?.MonumentRank ?? 0;

    public override string ToString() => Name;
}

/// <summary>Something a site works round its halls.</summary>
public enum CivWorkKind : byte
{
    /// <summary>A field of one crop (real farm plots of its faction, sown and reaped by its folk without orders).</summary>
    Field,
    /// <summary>A workshop of one of its people's trades: a room of its faction with a station or two.</summary>
    Workshop,
    /// <summary>A store yard: piles of what its workshops and fields make, shown, never hauled.</summary>
    Yard,
}

/// <summary>A field, workshop or yard of a site: its box of columns and what it holds (a field's crop, a workshop's room id).</summary>
public readonly record struct CivWork(CivWorkKind Kind, int X0, int Y0, int X1, int Y1, int What)
{
    public bool Contains(int x, int y) => x >= X0 && x <= X1 && y >= Y0 && y <= Y1;
    public (int X, int Y) Middle => ((X0 + X1) / 2, (Y0 + Y1) / 2);
}

/// <summary>A pile shown in a site's store yard: an item kind and how full it looks (1..255). Not an item: nobody hauls it.</summary>
public readonly record struct CivGoods(TilePos Cell, ushort Type, byte Fill);

/// <summary>
/// The ruins of a site (<see cref="Civilizations.Ruins"/>): razed by a colony at war, or abandoned when nobody was left in
/// it. What stands of it is in the world (half-fallen walls and roofs, its streets, whatever goods were left lying); this
/// remembers its name, its people and its fall.
/// </summary>
public sealed class CivRuin
{
    /// <summary>The site's id (ids are never reused).</summary>
    public required int Id { get; init; }
    public required string Name { get; init; }
    /// <summary>The civilization whose site it was.</summary>
    public required int Civ { get; init; }
    public required TilePos Center { get; init; }
    /// <summary>The civilization day it fell.</summary>
    public required int Day { get; init; }
    /// <summary>The colony that razed it (-1: abandoned).</summary>
    public required int RazedBy { get; init; }
    /// <summary>The boxes of columns it had taken (what it covered).</summary>
    public List<(int X0, int Y0, int X1, int Y1)> Plots { get; } = new();
}
