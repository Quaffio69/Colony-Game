using System.Reflection;
using System.Text.Json;
using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Items;

namespace Colony.Core.Lore;

/// <summary>What a god rules. Saved by number: only append.</summary>
public enum Domain : byte { Forge, Harvest, Sea, War, Lore, Hearth, Fortune, Death }

/// <summary>A god's words (<c>data/faith.json</c>): its name and realm per race, its temper, the offerings it prefers,
/// its omens.</summary>
public sealed class GodDef
{
    public required Domain Domain { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string?[] Names { get; init; }
    public required string Realm { get; init; }
    public required string?[] Realms { get; init; }
    public required string Temper { get; init; }
    /// <summary>The offerings it takes, preferred first, and the favour each unit buys.</summary>
    public required (ItemType Item, int Favour)[] Sacrifices { get; init; }
    public required string Omen { get; init; }
    public required string Fades { get; init; }
    /// <summary>It asks the colony, now and then, for folk given to it alive (<see cref="Faith"/>, Demand); with its words.</summary>
    public bool WantsFolk { get; init; }
    public string Asks { get; init; } = "";
    public string Given { get; init; } = "";
    public string Refused { get; init; } = "";
    public string NameIn(int race) => (uint)race < (uint)Names.Length && Names[race] is { } s ? s : Name;
    public string RealmIn(int race) => (uint)race < (uint)Realms.Length && Realms[race] is { } s ? s : Realm;
    /// <summary>The favour a unit of an item buys (0: not an offering it takes).</summary>
    public int FavourOf(ItemType item)
    {
        foreach (var (t, f) in Sacrifices) if (t == item) return f;
        return 0;
    }
}

/// <summary>A colonist's faith: a god (its index in the world's pantheon) and how devout they are (0..100).</summary>
public readonly record struct Belief(int God, int Devotion);

/// <summary>
/// Faith (docs/design/culture.md, Faith): the world has one pantheon of six to eight gods, rolled from its seed, which every
/// race worships under its own names. Each champion holds one god (<see cref="Belief"/>): founders and newcomers bring
/// their own, so a colony knows only the gods its people (and the peoples it has pacts with) have brought it, and may lack
/// a worshipper of many. A temple is <b>dedicated</b> to a known god (<see cref="Commands.Dedicate"/>): each day it pulls
/// the champions whose homes lie in its sphere toward that god (its believers grow devout, the rest waver and convert;
/// one in <see cref="Balance.HoldoutOneIn"/> holds out), and burns the god's preferred offerings from its crates as
/// <b>sacrifices</b> (offerings for its store, and the god's favour). The god most devoutly held is the colony's
/// <b>favoured</b> god; a people whose god it is thinks better of the colony.
/// <para>The hidden part: a god widely worshipped (<see cref="Balance.WorshipFrom"/>..<see cref="Balance.WorshipFull"/> of
/// the colony's devotion) and given regular sacrifices (favour, which fades each day) grants a <b>boon</b> in its domain:
/// faster work at the forge, crops that grow faster, harder blows, quicker lore, merrier homes, luckier relics, fewer
/// deaths. The player is told only omens; nothing on screen says what a god gives or how much.</para>
/// </summary>
public sealed class Faith
{
    public const int DomainCount = 8;

    private static readonly Lazy<GodDef[]> D = new(Load);
    /// <summary>Every god the data knows, by domain.</summary>
    public static IReadOnlyList<GodDef> Gods => D.Value;
    public static GodDef Def(Domain d) => D.Value[(int)d];

    /// <summary>One colony's worship: the gods it knows, their favour, boons and omens (by pantheon index).</summary>
    private sealed class Worship
    {
        public ulong Known;
        public readonly int[] Favour = new int[DomainCount];
        public readonly int[] Boon = new int[DomainCount]; // percent
        public readonly bool[] Omen = new bool[DomainCount];
        public int Favoured = -1;
        // A god that wants folk: its open demand (god -1: none), when it asks next, how often it was given and refused,
        // and the last offering of folk (what dread, scorn and a sated god follow).
        public int DemandGod = -1, DemandTemple = -1, DemandCount;
        public long DemandDue, NextAsk;
        public int Gifts, Refusals;
        public int OfferedGod = -1;
        public long OfferedTick = long.MinValue / 2;
    }

    /// <summary>A god's open demand for folk from a colony: its god, the temple to answer at, how many, by when.</summary>
    public readonly record struct Demand(int God, int Temple, int Count, long Due);

    private readonly List<Domain> _pantheon = new();
    private readonly int[] _godOf = [-1, -1, -1, -1, -1, -1, -1, -1]; // domain → pantheon index
    private int _seed;
    private readonly SortedDictionary<int, Belief> _beliefs = new(); // by colonist id
    private readonly List<Worship> _worship = new(); // by faction
    private readonly SortedDictionary<int, int> _temples = new(); // room id → pantheon index
    /// <summary>Bumped on every change a view shows (dedications, conversions, gods learned).</summary>
    public int Version { get; private set; }

    private Worship? Of(int faction) => (uint)faction < (uint)_worship.Count ? _worship[faction] : null;

    private Worship Ensure(int faction)
    {
        while (_worship.Count <= faction) _worship.Add(new Worship());
        return _worship[faction];
    }

    // ---- The pantheon ------------------------------------------------------------------------------------------------

    /// <summary>The world's gods, in pantheon order (an index here is how a god is named in commands and saves).</summary>
    public IReadOnlyList<Domain> Pantheon => _pantheon;
    public GodDef God(int god) => Def(_pantheon[god]);
    public bool IsGod(int god) => (uint)god < (uint)_pantheon.Count;
    /// <summary>The pantheon index of a domain's god, or -1 if this world has none.</summary>
    public int GodOf(Domain d) => _godOf[(int)d];
    /// <summary>A god's name in a race's words ("the Forge-Father").</summary>
    public string NameOf(int god, int race) => IsGod(god) ? God(god).NameIn(race) : "no god";

    /// <summary>Rolls the world's pantheon from its seed: six to eight of the eight domains, in a rolled order.</summary>
    internal void Roll(int seed)
    {
        _seed = seed;
        _pantheon.Clear();
        Array.Fill(_godOf, -1);
        var all = Enumerable.Range(0, DomainCount).Select(d => (Domain)d).ToList();
        int count = Balance.PantheonMin + (int)(Procedural.Noise.Hash(seed, 0, 0, 0xFA17) * (Balance.PantheonMax - Balance.PantheonMin + 1));
        count = Math.Clamp(count, Balance.PantheonMin, Math.Min(Balance.PantheonMax, DomainCount));
        for (int i = 0; i < count; i++)
        {
            int k = (int)(Procedural.Noise.Hash(seed, i, 1, 0xFA17) * all.Count) % all.Count;
            _godOf[(int)all[k]] = _pantheon.Count;
            _pantheon.Add(all[k]);
            all.RemoveAt(k);
        }
        Version++;
    }

    private void EnsurePantheon()
    {
        if (_pantheon.Count == 0) Roll(_seed);
    }

    /// <summary>The god a people holds first (its seed's roll over the pantheon), or -1 before there is one.</summary>
    public int CivGod(Civs.Civilization civ) =>
        _pantheon.Count == 0 ? -1 : (int)(Procedural.Noise.Hash(civ.Seed, civ.Id, 2, 0xFA17) * _pantheon.Count) % _pantheon.Count;

    // ---- Queries -----------------------------------------------------------------------------------------------------

    /// <summary>A colonist's faith, or null (folk, machines, and newcomers until the day's turn).</summary>
    public Belief? BeliefOf(int colonist) => _beliefs.TryGetValue(colonist, out var b) ? b : null;
    /// <summary>Whether a colony has heard of a god (only a known god can have a temple).</summary>
    public bool Known(int faction, int god) => IsGod(god) && Of(faction) is { } w && (w.Known & (1UL << god)) != 0;
    public IEnumerable<int> KnownGods(int faction) => Enumerable.Range(0, _pantheon.Count).Where(g => Known(faction, g));
    /// <summary>The god held most devoutly in a colony (-1: none yet).</summary>
    public int Favoured(int faction) => Of(faction)?.Favoured ?? -1;
    /// <summary>The god a temple is dedicated to, or -1.</summary>
    public int DedicationOf(int room) => _temples.TryGetValue(room, out int g) ? g : -1;
    /// <summary>The temples of a colony dedicated to a god.</summary>
    public IEnumerable<Room> TemplesOf(ColonySim sim, int faction, int god)
    {
        foreach (var (id, g) in _temples)
            if (g == god && sim.Rooms.ById(id) is { } r && r.Faction == faction) yield return r;
    }
    /// <summary>A colony's champions who hold a god.</summary>
    public IEnumerable<Colonist> Believers(ColonySim sim, int faction, int god) =>
        People(sim, faction).Where(c => _beliefs.TryGetValue(c.Id, out var b) && b.God == god);

    /// <summary>Who has a faith: a colony's grown or growing champions, free and alive (folk and machines have none).</summary>
    public static bool Believes(Colonist c) => !c.IsFolk && !c.IsMachine && !c.Dead;
    private static IEnumerable<Colonist> People(ColonySim sim, int faction) =>
        sim.Colonists.Where(c => c.Faction == faction && Believes(c) && !c.IsCaptive);

    /// <summary>How devout a colonist is, in a word.</summary>
    public static string DevotionWord(int devotion) => devotion switch
    {
        >= 85 => "zealous", >= 65 => "devout", >= 40 => "faithful", >= 20 => "lukewarm", _ => "wavering",
    };

    /// <summary>A god's regard for a colony, in a vague word (the boon itself is never shown).</summary>
    public string Regard(int faction, int god)
    {
        if (Of(faction) is not { } w || !IsGod(god)) return "unknown";
        int b = w.Boon[god];
        return b >= 80 ? "generous" : b >= Balance.OmenAt ? "pleased" : b >= Balance.OmenFades ? "watchful" : "silent";
    }

    // ---- The hidden boons --------------------------------------------------------------------------------------------

    /// <summary>A domain's boon for a colony, 0..1 (0: its world has no such god, or the god gives nothing).</summary>
    public float Boon(int faction, Domain d)
    {
        int g = _godOf[(int)d];
        return g < 0 || Of(faction) is not { } w ? 0 : w.Boon[g] / 100f;
    }

    /// <summary>The forge: champions work faster.</summary>
    public float WorkRate(int faction) => 1 + Balance.ForgeBoon * Boon(faction, Domain.Forge);
    /// <summary>War: champions strike harder.</summary>
    public float StrikeRate(int faction) => 1 + Balance.WarBoon * Boon(faction, Domain.War);
    /// <summary>Lore: tomes, songs, paintings and interviews take less time (a factor on their ticks).</summary>
    public float LoreTime(int faction) => 1 / (1 + Balance.LoreBoon * Boon(faction, Domain.Lore));
    /// <summary>The hearth: colonists' mood, added to the day's.</summary>
    public float Mood(int faction) => Balance.HearthBoon * Boon(faction, Domain.Hearth);
    /// <summary>The harvest (land crops) or the sea (water crops): how much faster a colony's crops grow.</summary>
    public float Growth(int faction, bool aquatic) =>
        aquatic ? 1 + Balance.SeaBoon * Boon(faction, Domain.Sea) : 1 + Balance.HarvestBoon * Boon(faction, Domain.Harvest);
    /// <summary>Fortune: how much the odds of a rarer relic made at a colony's monuments are lifted.</summary>
    public float Fortune(int faction) => 1 + Balance.FortuneBoon * Boon(faction, Domain.Fortune);
    /// <summary>Death: a factor on the chance a struck-down champion dies.</summary>
    public float DeathChance(int faction) => 1 - Balance.DeathBoon * Boon(faction, Domain.Death);

    /// <summary>A people warms to a colony whose favoured god is its own; lately given folk to a god, a people holding that
    /// god warms to it and the rest are scornful.</summary>
    public int Warmth(Civs.Civilization civ, int faction, long tick)
    {
        int f = Favoured(faction), g = CivGod(civ);
        int warmth = f >= 0 && f == g ? Balance.SharedGodWarmth : 0;
        if (Of(faction) is { OfferedGod: >= 0 } w && tick < w.OfferedTick + (long)Balance.FolkScornDays * Balance.Day)
            warmth += w.OfferedGod == g ? Balance.FolkScorn : -Balance.FolkScorn;
        return warmth;
    }

    /// <summary>A champion's dread after folk were given to a god they don't hold (mood, added to the day's; 0 or less).</summary>
    public float Dread(ColonySim sim, Colonist c)
    {
        if (Of(c.Faction) is not { OfferedGod: >= 0 } w || sim.Tick >= w.OfferedTick + (long)Balance.FolkDreadDays * Balance.Day) return 0;
        return _beliefs.TryGetValue(c.Id, out var b) && b.God == w.OfferedGod ? 0 : -Balance.FolkDread;
    }

    // ---- A god that wants folk -------------------------------------------------------------------------------------------

    /// <summary>A colony's open demand for folk, or null.</summary>
    public Demand? DemandOf(int faction) =>
        Of(faction) is { DemandGod: >= 0 } w ? new Demand(w.DemandGod, w.DemandTemple, w.DemandCount, w.DemandDue) : null;
    /// <summary>How often a colony has given a god folk, and refused it.</summary>
    public (int Given, int Refused) FolkAnswers(int faction) => Of(faction) is { } w ? (w.Gifts, w.Refusals) : (0, 0);

    private string Words(string template, int god, int race, string temple, int n) =>
        template.Replace("{God}", Cap(NameOf(god, race))).Replace("{god}", NameOf(god, race)).Replace("{temple}", temple)
            .Replace("{n}", n.ToString()).Replace("{folk}", Catalog.Race(race).FolkPlural.ToLowerInvariant());

    /// <summary>The day's turn for a god that wants folk: an unanswered demand past its day is refused; otherwise, some days
    /// after the last answer, the first such god with a temple of the colony's (built, its halls holding enough folk) asks.</summary>
    private void Demands(ColonySim sim, int faction, Worship w)
    {
        if (w.DemandGod >= 0)
        {
            if (sim.Tick >= w.DemandDue) Answer(sim, faction, w, give: false, ignored: true);
            return;
        }
        if (sim.Tick < w.NextAsk) return;
        var folk = sim.Factions[faction].Folk;
        int count = Balance.FolkDemand[Math.Min(w.Gifts, Balance.FolkDemand.Length - 1)];
        if (folk.Housed < count) return;
        foreach (var (id, god) in _temples)
        {
            if (!God(god).WantsFolk || sim.Rooms.ById(id) is not { } room || room.Faction != faction) continue;
            if (folk.Sites.FirstOrDefault(s => s.Room == room) is not { Reach: > 0 }) continue;
            w.DemandGod = god;
            w.DemandTemple = id;
            w.DemandCount = count;
            w.DemandDue = sim.Tick + (long)Balance.FolkDemandWaitDays * Balance.Day;
            Version++;
            int race = sim.Factions[faction].Race;
            sim.Announce($"{Words(God(god).Asks, god, race, room.Name, count)}. Answer at the temple within {Balance.FolkDemandWaitDays} days", faction, EventKind.Bad, at: room.Spot);
            return;
        }
    }

    /// <summary>Answers a colony's open demand for folk at its temple: give the folk (taken from the halls nearest it) or refuse.
    /// Null when done, else why not.</summary>
    public string? Answer(ColonySim sim, int faction, Room room, bool give)
    {
        if (Of(faction) is not { DemandGod: >= 0 } w || w.DemandTemple != room.Id) return "no god asks anything at this temple";
        if (give && sim.Factions[faction].Folk.Housed < w.DemandCount)
            return $"the halls hold only {sim.Factions[faction].Folk.Housed} {Catalog.Race(sim.Factions[faction].Race).FolkPlural.ToLowerInvariant()}, not the {w.DemandCount} asked for";
        Answer(sim, faction, w, give, ignored: false);
        return null;
    }

    private void Answer(ColonySim sim, int faction, Worship w, bool give, bool ignored)
    {
        int god = w.DemandGod, count = w.DemandCount;
        var f = sim.Factions[faction];
        var room = sim.Rooms.ById(w.DemandTemple);
        string temple = room?.Name ?? "its temple";
        var def = God(god);
        w.DemandGod = w.DemandTemple = -1;
        w.DemandCount = 0;
        w.NextAsk = sim.Tick + (long)Balance.FolkDemandEveryDays * Balance.Day;
        Version++;
        if (give && room != null)
        {
            int taken = f.Folk.Offer(room, count);
            w.Gifts++;
            w.OfferedGod = god;
            w.OfferedTick = sim.Tick;
            w.Favour[god] = Balance.FavourMax;
            string text = Words(def.Given, god, f.Race, temple, taken) + ".";
            sim.Announce($"{text} Those who hold other gods are afraid", faction, EventKind.Loss, at: room.Spot);
            sim.Chronicle.Record(sim, faction, ChronicleKind.Faith, w.Gifts == 1 ? $"The First Offering to {NameOf(god, f.Race)}" : $"An Offering to {NameOf(god, f.Race)}",
                text, w.Gifts == 1 ? 2 : 1, [], room.Spot);
            return;
        }
        w.Refusals++;
        w.Favour[god] = 0;
        string refused = Words(def.Refused, god, f.Race, temple, count) + (ignored ? " (its asking went unanswered)." : ".");
        sim.Announce(refused, faction, EventKind.Bad, at: room?.Spot);
        if (w.Refusals == 1) sim.Chronicle.Record(sim, faction, ChronicleKind.Faith, $"The Refusal of {NameOf(god, f.Race)}", refused, 1, [], room?.Spot);
    }

    // ---- Founding and newcomers --------------------------------------------------------------------------------------

    /// <summary>A new world: its pantheon rolled, and the founders' faiths.</summary>
    internal void Found(ColonySim sim, int seed)
    {
        Roll(seed);
        for (int f = 0; f < sim.Factions.Count; f++)
            if (!sim.Factions[f].IsCiv) Welcome(sim, f);
    }

    /// <summary>Gives each of a colony's champions without a faith one, and learns the gods they hold.</summary>
    private void Welcome(ColonySim sim, int faction)
    {
        var w = Ensure(faction);
        foreach (var c in People(sim, faction))
        {
            if (!_beliefs.TryGetValue(c.Id, out var b))
            {
                b = new Belief(RollGod(sim, faction, c, w), Balance.DevotionStart);
                _beliefs[c.Id] = b;
                Version++;
            }
            Learn(sim, faction, b.God, c.Name);
        }
    }

    /// <summary>
    /// A newcomer's god: a child holds its household's; otherwise often the colony's favoured god (or, before there is
    /// one, the god most of it holds), sometimes another it knows, and now and then any god of the pantheon (perhaps one the
    /// colony never heard of).
    /// </summary>
    private int RollGod(ColonySim sim, int faction, Colonist c, Worship w)
    {
        if (c.IsChild)
            foreach (var kin in People(sim, faction))
                if (kin != c && kin.Household == c.Household && _beliefs.TryGetValue(kin.Id, out var kb)) return kb.God;
        float r = Procedural.Noise.Hash(c.Id, faction, _seed, 0xFA1);
        int lead = w.Favoured >= 0 ? w.Favoured : Plurality(sim, faction);
        if (lead >= 0 && r < Balance.NewcomerFavoured) return lead;
        var known = KnownGods(faction).ToList();
        if (known.Count > 0 && r < Balance.NewcomerFavoured + Balance.NewcomerKnown)
            return known[(int)(Procedural.Noise.Hash(c.Id, faction, _seed, 0xFA2) * known.Count) % known.Count];
        return (int)(Procedural.Noise.Hash(c.Id, faction, _seed, 0xFA3) * _pantheon.Count) % _pantheon.Count;
    }

    /// <summary>The god most of a colony's people hold (-1: none).</summary>
    private int Plurality(ColonySim sim, int faction)
    {
        var n = new int[DomainCount];
        foreach (var c in People(sim, faction))
            if (_beliefs.TryGetValue(c.Id, out var b)) n[b.God]++;
        int best = -1;
        for (int g = 0; g < _pantheon.Count; g++) if (n[g] > 0 && (best < 0 || n[g] > n[best])) best = g;
        return best;
    }

    /// <summary>A colony hears of a god (told when it already knew others: a founding's gods are simply known).</summary>
    private void Learn(ColonySim sim, int faction, int god, string from)
    {
        var w = Ensure(faction);
        ulong bit = 1UL << god;
        if ((w.Known & bit) != 0) return;
        bool first = w.Known == 0;
        w.Known |= bit;
        Version++;
        if (first || sim.Tick == 0) return;
        var f = sim.Factions[faction];
        var def = God(god);
        sim.Announce($"{from} brings word of {def.NameIn(f.Race)}, god of {def.RealmIn(f.Race)}, to {f.Name}: a temple may now be dedicated to them", faction, EventKind.News);
    }

    /// <summary>A champion died or left the colony: their faith goes with them.</summary>
    internal void Died(Colonist c)
    {
        if (_beliefs.Remove(c.Id)) Version++;
    }

    // ---- Dedication --------------------------------------------------------------------------------------------------

    /// <summary>
    /// Dedicates a colony's temple to a god it knows (-1: to none). A temple turned to another god casts out the offerings in
    /// its store. One the player never named takes the god's name. Null when done, else why not.
    /// </summary>
    public string? Dedicate(ColonySim sim, int faction, Room room, int god)
    {
        if ((uint)faction >= (uint)sim.Factions.Count || sim.Factions[faction].IsCiv) return "only a colony dedicates temples";
        if (room.Faction != faction) return "that temple is not yours";
        if (!room.Type.IsTemple) return "only a temple can be dedicated to a god";
        EnsurePantheon();
        var f = sim.Factions[faction];
        int had = DedicationOf(room.Id);
        if (god == had) return god < 0 ? $"{room.Name} is dedicated to no god" : $"{room.Name} is already dedicated to {NameOf(god, f.Race)}";
        if (god >= 0 && !IsGod(god)) return "no such god";
        if (god >= 0 && !Known(faction, god)) return $"{f.Name} has never heard of that god";
        string? auto = had >= 0 ? TempleTitle(room, had, f.Race) : null;
        string before = room.Name;
        bool named = room.Title is { Length: > 0 } t && t != auto;
        if (god < 0)
        {
            _temples.Remove(room.Id);
            if (Of(faction) is { } nw && nw.DemandTemple == room.Id) { nw.DemandGod = nw.DemandTemple = -1; nw.DemandCount = 0; }
            if (!named) sim.Rooms.SetTitle(room, null);
            Version++;
            sim.Announce($"{room.Name} is dedicated to no god now", faction, EventKind.News, at: room.Spot);
            return null;
        }
        if (had >= 0 && room.Store > 0)
        {
            room.Store = 0; // the old god's offerings are cast out
            sim.Rooms.Touch();
        }
        _temples[room.Id] = god;
        if (Of(faction) is { } dw && dw.DemandTemple == room.Id) { dw.DemandGod = dw.DemandTemple = -1; dw.DemandCount = 0; } // its old god's asking lapses
        if (!named) sim.Rooms.SetTitle(room, TempleTitle(room, god, f.Race));
        Version++;
        var def = God(god);
        string text = had >= 0
            ? $"{f.Name} turned {before} from {NameOf(had, f.Race)} to {def.NameIn(f.Race)}, god of {def.RealmIn(f.Race)}; the old offerings were cast out."
            : $"{f.Name} dedicated {before} to {def.NameIn(f.Race)}, god of {def.RealmIn(f.Race)}.";
        sim.Announce(text, faction, EventKind.Good, at: room.Spot);
        sim.Chronicle.Record(sim, faction, ChronicleKind.Faith, $"The Dedication of {room.Name}", text, 1, [], room.Spot);
        return null;
    }

    /// <summary>The name a temple dedicated to a god takes ("Rune Temple of the Forge-Father").</summary>
    public string TempleTitle(Room room, int god, int race) => $"{room.Type.NameIn(race)} of {NameOf(god, race)}";

    /// <summary>A phrase at the start of a sentence.</summary>
    public static string Cap(string s) => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;

    /// <summary>The offering a dedicated temple asks its crates for: the first its god takes that the colony holds, else its first.</summary>
    public static ItemType SacrificeFor(ColonySim sim, GodDef god)
    {
        foreach (var (item, _) in god.Sacrifices)
            if (sim.Items.UnitsOf(item) > 0) return item;
        return god.Sacrifices[0].Item;
    }

    // ---- The day -----------------------------------------------------------------------------------------------------

    internal void Day(ColonySim sim, int faction)
    {
        if ((uint)faction >= (uint)sim.Factions.Count || sim.Factions[faction].IsCiv) return;
        EnsurePantheon();
        var w = Ensure(faction);
        var f = sim.Factions[faction];
        Welcome(sim, faction);
        foreach (var civ in sim.Civs.All) // a people the colony has a pact with tells it of its god
            if (!civ.Gone && civ.Pacts(faction) != Civs.CivPact.None && CivGod(civ) is var cg and >= 0) Learn(sim, faction, cg, civ.Name);

        var people = People(sim, faction).ToList();
        var steady = new HashSet<int>(); // reached by a temple of their own god
        var touched = new HashSet<int>(); // reached by any temple
        var folk = f.Folk;
        foreach (var (id, god) in _temples.ToList())
        {
            var room = sim.Rooms.ById(id);
            if (room == null || !room.Type.IsTemple) { _temples.Remove(id); Version++; continue; }
            if (room.Faction != faction) continue;
            Learn(sim, faction, god, room.Name); // a temple taken in war teaches its god
            var site = folk.Sites.FirstOrDefault(s => s.Room == room);
            if (site == null || site.Reach <= 0) continue;
            var box = Folk.Box(room);
            int pull = Balance.TemplePull[Math.Clamp(room.MonumentRank, 1, Culture.MaxRank) - 1] + room.Grandeur / Balance.GrandeurPerPull;
            foreach (var c in people)
            {
                var home = c.Home?.Room is { } h ? Folk.Box(h) : (c.Position, c.Position);
                if (!room.Great && !Culture.InReach(box, home, site.Reach)) continue;
                touched.Add(c.Id);
                Pull(sim, faction, c, god, pull, steady);
            }
            Sacrifice(sim, w, room, god);
        }
        foreach (var c in people) // untended faith settles back to a habit
        {
            if (touched.Contains(c.Id) || !_beliefs.TryGetValue(c.Id, out var b) || b.Devotion == Balance.DevotionRest) continue;
            _beliefs[c.Id] = b with { Devotion = b.Devotion + Math.Sign(Balance.DevotionRest - b.Devotion) * Math.Min(2, Math.Abs(Balance.DevotionRest - b.Devotion)) };
        }
        bool sated = w.OfferedGod >= 0 && sim.Tick < w.OfferedTick + (long)Balance.FolkSatedDays * Balance.Day;
        for (int g = 0; g < _pantheon.Count; g++)
            if (!(sated && g == w.OfferedGod)) w.Favour[g] = Math.Max(0, w.Favour[g] - Balance.FavourDecay); // a god given folk stays sated a while
        Demands(sim, faction, w);
        Reckon(sim, faction, w, people);
    }

    /// <summary>A temple's pull on one colonist: its god's believer grows devout; another wavers, and with no devotion left
    /// converts.</summary>
    private void Pull(ColonySim sim, int faction, Colonist c, int god, int pull, HashSet<int> steady)
    {
        if (!_beliefs.TryGetValue(c.Id, out var b)) return;
        if (b.God == god)
        {
            steady.Add(c.Id);
            if (b.Devotion < 100) { _beliefs[c.Id] = b with { Devotion = Math.Min(100, b.Devotion + pull) }; }
            return;
        }
        if (steady.Contains(c.Id)) return; // a temple of their own god keeps them steady
        bool holdout = Procedural.Noise.Hash(c.Id, _seed, 3, 0xFA4) * Balance.HoldoutOneIn < 1;
        int d = b.Devotion - (holdout ? Math.Max(1, pull / 3) : pull);
        if (d > 0) { _beliefs[c.Id] = b with { Devotion = d }; return; }
        _beliefs[c.Id] = new Belief(god, Balance.DevotionConvert);
        steady.Add(c.Id);
        Version++;
        var race = sim.Factions[faction].Race;
        sim.Announce($"{c.Name} has turned from {NameOf(b.God, race)} to {NameOf(god, race)}", c, EventKind.News);
    }

    /// <summary>A dedicated temple burns its god's offerings from its crates: favour with the god, and offerings for its store.</summary>
    private void Sacrifice(ColonySim sim, Worship w, Room room, int god)
    {
        var def = God(god);
        int left = Balance.SacrificePerDay, favour = 0, units = 0;
        foreach (var crate in room.PartsWithRole(PartRole.Input))
        {
            if (left <= 0) break;
            var cell = crate.Cells[0];
            if (!sim.Items.TryGet(cell, out var pile) || def.FavourOf(pile.Type) is not (> 0 and var each)) continue;
            int n = sim.Items.Consume(cell, left);
            left -= n;
            units += n;
            favour += n * each;
        }
        if (units == 0) return;
        w.Favour[god] = Math.Min(Balance.FavourMax, w.Favour[god] + favour);
        int offerings = units * Balance.SacrificeOfferings;
        if (room.CanMakeCulture(offerings)) Rooms.AddCulture(room, offerings);
    }

    /// <summary>The day's reckoning: each god's share of the colony's devotion, its favoured god, the boons and their omens.</summary>
    private void Reckon(ColonySim sim, int faction, Worship w, List<Colonist> people)
    {
        var f = sim.Factions[faction];
        var count = new int[DomainCount];
        var devotion = new long[DomainCount];
        foreach (var c in people)
            if (_beliefs.TryGetValue(c.Id, out var b)) { count[b.God]++; devotion[b.God] += b.Devotion; }
        int n = people.Count;

        int lead = w.Favoured;
        for (int g = 0; g < _pantheon.Count; g++)
            if (devotion[g] > 0 && (lead < 0 || devotion[g] > devotion[lead])) lead = g;
        if (lead >= 0 && devotion[lead] == 0) lead = -1;
        if (lead != w.Favoured)
        {
            int was = w.Favoured;
            w.Favoured = lead;
            Version++;
            if (lead >= 0 && was >= 0)
            {
                string text = $"{NameOf(lead, f.Race)} became the god most devoutly held in {f.Name}, above {NameOf(was, f.Race)}.";
                sim.Announce(text, faction, EventKind.News);
                sim.Chronicle.Record(sim, faction, ChronicleKind.Faith, $"The Rise of {NameOf(lead, f.Race)}", text, 1, [], null);
            }
        }

        for (int g = 0; g < _pantheon.Count; g++)
        {
            float share = n == 0 || count[g] == 0 ? 0 : count[g] / (float)n * (0.5f + 0.5f * devotion[g] / (100f * count[g]));
            float worship = Math.Clamp((share - Balance.WorshipFrom) / (Balance.WorshipFull - Balance.WorshipFrom), 0, 1);
            float favour = w.Favour[g] / (float)Balance.FavourMax;
            int boon = (int)MathF.Round(100 * Math.Clamp(Balance.BoonWorship * worship + Balance.BoonFavour * favour, 0, 1));
            w.Boon[g] = boon;
            var def = God(g);
            if (!w.Omen[g] && boon >= Balance.OmenAt)
            {
                w.Omen[g] = true;
                Version++;
                sim.Announce($"An omen in {f.Name}: {def.Omen}. {Cap(def.NameIn(f.Race))} is pleased", faction, EventKind.Good);
            }
            else if (w.Omen[g] && boon < Balance.OmenFades)
            {
                w.Omen[g] = false;
                Version++;
                sim.Announce($"{def.Fades} in {f.Name}: {def.NameIn(f.Race)} has turned away", faction, EventKind.Bad);
            }
        }
    }

    // ---- Dev and tests -----------------------------------------------------------------------------------------------

    /// <summary>Sets a colonist's faith (the demo and tests).</summary>
    internal void SetBelief(int colonist, int god, int devotion)
    {
        _beliefs[colonist] = new Belief(god, Math.Clamp(devotion, 0, 100));
        Version++;
    }

    /// <summary>Sets a god's favour with a colony (the demo and tests).</summary>
    internal void SetFavour(int faction, int god, int favour)
    {
        Ensure(faction).Favour[god] = Math.Clamp(favour, 0, Balance.FavourMax);
        Version++;
    }

    /// <summary>Reckons a colony's worship now (the demo and tests), as the day's turn would.</summary>
    internal void ReckonNow(ColonySim sim, int faction) => Reckon(sim, faction, Ensure(faction), People(sim, faction).ToList());

    /// <summary>Dev (<c>--faith</c>): the colony's temples dedicated to the gods it knows, its people mostly devout to the
    /// first, sacrifices made, an omen told.</summary>
    public void StageDemo(ColonySim sim, int faction)
    {
        EnsurePantheon();
        Welcome(sim, faction);
        var known = KnownGods(faction).ToList();
        if (known.Count == 0) return;
        int main = Favoured(faction) >= 0 ? Favoured(faction) : known[0];
        int i = 0;
        foreach (var room in sim.Rooms.All.Where(r => r.Faction == faction && r.Type.IsTemple).ToList())
            Dedicate(sim, faction, room, i++ == 0 ? main : known[i % known.Count]);
        int k = 0;
        foreach (var c in People(sim, faction).ToList())
            if (k++ % 4 != 3) SetBelief(c.Id, main, 70 + k * 7 % 25);
        SetFavour(faction, main, 80);
        ReckonNow(sim, faction);
    }

    /// <summary>Dev (<c>--faith-folk</c>): the god of death known, the colony's temple dedicated to it, and its demand
    /// asked at once.</summary>
    public string StageFolkDemo(ColonySim sim, int faction)
    {
        EnsurePantheon();
        int death = GodOf(Domain.Death);
        if (death < 0) return $"this world has no god of death (its pantheon: {string.Join(", ", _pantheon)}); try another --seed";
        var w = Ensure(faction);
        Learn(sim, faction, death, "a dream");
        if (sim.Rooms.All.FirstOrDefault(r => r.Faction == faction && r.Type.IsTemple) is not { } temple) return "the colony has no temple";
        Dedicate(sim, faction, temple, death);
        w.NextAsk = 0;
        Demands(sim, faction, w);
        return w.DemandGod >= 0 ? $"{NameOf(death, 0)} asks for {w.DemandCount} folk at {temple.Name}" : "the god did not ask (too few folk in the halls, or the temple has no station)";
    }

    // ---- Snapshot ----------------------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_seed);
        w.Write((byte)_pantheon.Count);
        foreach (var d in _pantheon) w.Write((byte)d);
        w.Write(_beliefs.Count);
        foreach (var (id, b) in _beliefs) { w.Write(id); w.Write((byte)b.God); w.Write((byte)b.Devotion); }
        w.Write(_worship.Count);
        foreach (var x in _worship)
        {
            w.Write(x.Known); w.Write(x.Favoured);
            for (int g = 0; g < DomainCount; g++) { w.Write(x.Favour[g]); w.Write(x.Boon[g]); w.Write(x.Omen[g]); }
            w.Write(x.DemandGod); w.Write(x.DemandTemple); w.Write(x.DemandCount); w.Write(x.DemandDue); w.Write(x.NextAsk); // version 67: folk asked for
            w.Write(x.Gifts); w.Write(x.Refusals); w.Write(x.OfferedGod); w.Write(x.OfferedTick);
        }
        w.Write(_temples.Count);
        foreach (var (room, god) in _temples) { w.Write(room); w.Write((byte)god); }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _seed = r.ReadInt32();
        _pantheon.Clear();
        Array.Fill(_godOf, -1);
        int p = r.ReadByte();
        for (int i = 0; i < p; i++)
        {
            var d = (Domain)r.ReadByte();
            _godOf[(int)d] = _pantheon.Count;
            _pantheon.Add(d);
        }
        _beliefs.Clear();
        int nb = r.ReadInt32();
        for (int i = 0; i < nb; i++)
        {
            int id = r.ReadInt32();
            _beliefs[id] = new Belief(r.ReadByte(), r.ReadByte());
        }
        _worship.Clear();
        int nw = r.ReadInt32();
        for (int f = 0; f < nw; f++)
        {
            var x = new Worship { Known = r.ReadUInt64(), Favoured = r.ReadInt32() };
            for (int g = 0; g < DomainCount; g++) { x.Favour[g] = r.ReadInt32(); x.Boon[g] = r.ReadInt32(); x.Omen[g] = r.ReadBoolean(); }
            if (!Net.SnapIO.Before(67))
            {
                x.DemandGod = r.ReadInt32(); x.DemandTemple = r.ReadInt32(); x.DemandCount = r.ReadInt32(); x.DemandDue = r.ReadInt64(); x.NextAsk = r.ReadInt64();
                x.Gifts = r.ReadInt32(); x.Refusals = r.ReadInt32(); x.OfferedGod = r.ReadInt32(); x.OfferedTick = r.ReadInt64();
            }
            _worship.Add(x);
        }
        _temples.Clear();
        int nt = r.ReadInt32();
        for (int i = 0; i < nt; i++)
        {
            int room = r.ReadInt32();
            _temples[room] = r.ReadByte();
        }
        Version++;
    }

    internal long Hash()
    {
        long h = _seed * 31L + _pantheon.Count;
        foreach (var d in _pantheon) h = h * 31 + (long)d;
        foreach (var (id, b) in _beliefs) h = h * 31 + id * 131L + b.God * 17L + b.Devotion;
        foreach (var x in _worship)
        {
            h = h * 31 + (long)x.Known + x.Favoured * 7L;
            for (int g = 0; g < DomainCount; g++) h = h * 31 + x.Favour[g] * 3L + x.Boon[g] * 11L + (x.Omen[g] ? 1 : 0);
            h = h * 31 + x.DemandGod * 7L + x.DemandTemple * 13L + x.DemandCount + x.DemandDue * 3 + x.NextAsk * 5 + x.Gifts * 17L + x.Refusals * 19L + x.OfferedGod * 23L + x.OfferedTick;
        }
        foreach (var (room, god) in _temples) h = h * 31 + room * 5L + god;
        return h;
    }

    // ---- Data --------------------------------------------------------------------------------------------------------

    private static InvalidDataException Bad(string message) => new($"faith.json: {message}");

    private static readonly string[] DomainIds = ["forge", "harvest", "sea", "war", "lore", "hearth", "fortune", "death"];

    private static GodDef[] Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("faith.json")
                           ?? throw new InvalidDataException("faith.json is not embedded in Colony.Core");
        using var doc = JsonDocument.Parse(stream);
        var races = Catalog.Races;
        var gods = new GodDef[DomainCount];
        foreach (var e in doc.RootElement.GetProperty("gods").EnumerateArray())
        {
            string id = e.GetProperty("id").GetString()!;
            int index = Array.IndexOf(DomainIds, id);
            if (index < 0) throw Bad($"unknown god '{id}' (the game knows {string.Join(", ", DomainIds)})");
            if (gods[index] is not null) throw Bad($"god '{id}' twice");
            var names = new string?[races.Count];
            var realms = new string?[races.Count];
            for (int r = 0; r < races.Count; r++)
            {
                names[r] = e.TryGetProperty(races[r].Id, out var v) ? v.GetString() : null;
                realms[r] = e.TryGetProperty(races[r].Id + "_realm", out var rv) ? rv.GetString() : null;
            }
            var sacrifices = new List<(ItemType, int)>();
            foreach (var s in e.GetProperty("sacrifice").EnumerateObject())
            {
                var def = Catalog.Items.FirstOrDefault(i => i.Id == s.Name) ?? throw Bad($"god '{id}': unknown offering '{s.Name}'");
                if (def.Kind != ItemKind.Good) throw Bad($"god '{id}': '{s.Name}' is not a good haulers can bring");
                sacrifices.Add((def.Type, s.Value.GetInt32()));
            }
            if (sacrifices.Count == 0) throw Bad($"god '{id}' takes no offering");
            gods[index] = new GodDef
            {
                Domain = (Domain)index, Id = id, Name = e.GetProperty("name").GetString()!, Names = names,
                Realm = e.GetProperty("realm").GetString()!, Realms = realms, Temper = e.GetProperty("temper").GetString()!,
                Sacrifices = sacrifices.ToArray(), Omen = e.GetProperty("omen").GetString()!, Fades = e.GetProperty("fades").GetString()!,
                WantsFolk = e.TryGetProperty("folk", out var fk) && fk.GetBoolean(),
                Asks = e.TryGetProperty("asks", out var a) ? a.GetString()! : "", Given = e.TryGetProperty("given", out var gv) ? gv.GetString()! : "",
                Refused = e.TryGetProperty("refused", out var rf) ? rf.GetString()! : "",
            };
            if (gods[index].WantsFolk && (gods[index].Asks == "" || gods[index].Given == "" || gods[index].Refused == "")) throw Bad($"god '{id}' wants folk but lacks 'asks', 'given' or 'refused'");
        }
        for (int i = 0; i < DomainCount; i++)
            if (gods[i] is null) throw Bad($"god '{DomainIds[i]}' is missing");
        return gods;
    }
}
