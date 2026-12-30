using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.World;

namespace Colony.Core.Lore;

/// <summary>
/// The form a work of the chronicle takes. Saved as a byte: add new forms at the end (poems, treatises, maps and the
/// knowledge that schooling will read are next: docs/design/culture.md, The library).
/// </summary>
public enum WorkForm : byte { Tome, Art, Song }

/// <summary>
/// A culture kind's works (the tech tree's <c>works</c> on a kind): its <see cref="Make"/> station is where they are made, its
/// <see cref="Keep"/> stations hold <see cref="Slots"/> a size, a maker needs <see cref="Education"/>, a work takes
/// <see cref="Ticks"/> (more for greater moments) and tells only of moments of <see cref="MinWeight"/> or more, and each
/// adds <see cref="Culture"/> of the site's good a weight to its store. Named per race.
/// </summary>
public sealed class WorksDef
{
    public required WorkForm Form { get; init; }
    public required PartType Make { get; init; }
    public required PartType Keep { get; init; }
    public required int Slots { get; init; }
    public required int Education { get; init; }
    public required int Ticks { get; init; }
    public required int MinWeight { get; init; }
    public required int Culture { get; init; }
    public required string Noun { get; init; }
    public required string?[] Nouns { get; init; }
    public required string Title { get; init; }
    public required string?[] Titles { get; init; }

    /// <summary>What one is called in a race's words ("tome", "data record", "scroll").</summary>
    public string NounIn(int race) => (uint)race < (uint)Nouns.Length && Nouns[race] is { } n ? n : Noun;

    /// <summary>A work's title in a race's words, of a moment's phrase ("An Account of the Death of Brannoc").</summary>
    public string TitleOf(int race, string phrase)
    {
        string t = (uint)race < (uint)Titles.Length && Titles[race] is { } s ? s : Title;
        string deed = phrase.Length > 0 ? char.ToUpperInvariant(phrase[0]) + phrase[1..] : phrase;
        return t.Replace("{Deed}", deed, StringComparison.Ordinal).Replace("{deed}", phrase, StringComparison.Ordinal);
    }

    /// <summary>How long a work of a moment of this weight takes to make.</summary>
    public int TicksFor(int weight) => Ticks * (1 + Math.Clamp(weight, 1, 3)) / 2;
}

/// <summary>
/// A tome, painting or song: one moment of the chronicle set down by a colonist (or a foreign people's history brought by a
/// visiting scholar), kept at a cultural site (shelved in a library, shown in a gallery, sung in a mead hall). It is what
/// makes a moment the colony's own for good: the memory of those who were there dies with them.
/// </summary>
public sealed class ChronicleWork
{
    public int Id { get; internal init; }
    /// <summary>The colony it belongs to (whoever holds its room: a library taken in war takes its tomes).</summary>
    public int Faction { get; internal set; }
    public WorkForm Form { get; internal init; }
    /// <summary>The room it is kept in.</summary>
    public int Room { get; internal set; }
    /// <summary>The chronicle entry it tells of (-1: a foreign history, see <see cref="From"/>).</summary>
    public int Entry { get; internal init; } = -1;
    /// <summary>For a foreign history, what it tells of (packed: <see cref="Works.SiteKey"/>, <see cref="Works.EntryKey"/>).</summary>
    public long Key { get; internal init; }
    /// <summary>The people or colony a foreign history came from (null for the colony's own).</summary>
    public string? From { get; internal init; }
    public string Title { get; internal set; } = "";
    /// <summary>What happened: the moment's line.</summary>
    public string About { get; internal set; } = "";
    public int Weight { get; internal init; }
    /// <summary>When the moment happened.</summary>
    public long EventTick { get; internal init; }
    /// <summary>When it was set down.</summary>
    public long Tick { get; internal init; }
    /// <summary>Who made it (a colonist id; -1 for a visiting scholar) and their name then.</summary>
    public int Author { get; internal init; } = -1;
    public string AuthorName { get; internal set; } = "";
    /// <summary>Whom its maker learned it from (names; empty: from its own memory). A tome read counts by its title.</summary>
    public string[] Sources { get; internal set; } = [];
    /// <summary>Who was there (names then).</summary>
    public string[] Witnesses { get; internal set; } = [];
    public TilePos? At { get; internal init; }

    public bool Foreign => Entry < 0;
}

/// <summary>A history of a people or another colony that a colony's libraries could hold: a packed key (<see cref="Works.SiteKey"/>,
/// <see cref="Works.FallKey"/>, <see cref="Works.EntryKey"/>), its title and line, when, where, how great.</summary>
public sealed record ForeignHistory(long Key, string Title, string About, long Tick, TilePos? At, int Weight);

/// <summary>A scholar visiting a library, drawn by its note: it stays <see cref="Balance.ScholarStayDays"/> and leaves a copy
/// of its people's history (<see cref="GiftTitle"/>) behind, revealing on the map where that happened.</summary>
public sealed class Scholar
{
    public int Id { get; internal init; }
    /// <summary>The colony it visits and the library it sits in.</summary>
    public int Faction { get; internal init; }
    public int Room { get; internal init; }
    public string Name { get; internal init; } = "";
    /// <summary>Where it comes from: a people's name or a colony's.</summary>
    public string From { get; internal init; } = "";
    public int FromFaction { get; internal init; }
    public long Arrived { get; internal init; }
    public long Leaves { get; internal init; }
    /// <summary>The history it brings (packed key, title, line, when, where, how great; key 0: nothing new to tell).</summary>
    public long GiftKey { get; internal init; }
    public string GiftTitle { get; internal init; } = "";
    public string GiftAbout { get; internal init; } = "";
    public long GiftTick { get; internal init; }
    public TilePos? GiftAt { get; internal init; }
    public int GiftWeight { get; internal init; } = 1;
}

/// <summary>
/// The works of the chronicle (docs/design/culture.md, The library): tomes, paintings and songs that colonists make of their
/// colony's moments at its cultural sites, and the scholars a noted library draws. A moment is the colony's for good once
/// a tome of it stands on a shelf; until then only those who remember it (<see cref="ChronicleEntry.Known"/>) keep it, and
/// with the last of them it is forgotten. Colonists choose the work (<see cref="Openings"/>) and make it
/// (<c>Colonist.TryWorks</c>); this keeps them, moves them with their rooms and brings the scholars. Saved (snapshot 61), in
/// the state hash.
/// </summary>
public sealed class Works
{
    public static readonly string[] Standings = ["Unknown", "Known", "Noted", "Renowned", "Famed"];

    private readonly List<ChronicleWork> _works = new();
    private readonly List<Scholar> _scholars = new();
    private int _next = 1, _nextScholar = 1;

    public IReadOnlyList<ChronicleWork> All => _works;
    public IReadOnlyList<Scholar> Scholars => _scholars;
    /// <summary>Bumps when a work is made, moved or lost, or a scholar comes or goes.</summary>
    public int Version { get; private set; }

    /// <summary>The works kept in a room, oldest first.</summary>
    public IEnumerable<ChronicleWork> In(int room) => _works.Where(w => w.Room == room);
    public int CountIn(int room)
    {
        int n = 0;
        foreach (var w in _works) if (w.Room == room) n++;
        return n;
    }

    /// <summary>A colony's works, oldest first.</summary>
    public IEnumerable<ChronicleWork> Of(int faction) => _works.Where(w => w.Faction == faction);

    /// <summary>The colony's works about a chronicle entry.</summary>
    public IEnumerable<ChronicleWork> About(int faction, int entry) => _works.Where(w => w.Faction == faction && w.Entry == entry);

    /// <summary>Whether a colony has a work of this form about a chronicle entry.</summary>
    public bool Has(int faction, int entry, WorkForm form)
    {
        foreach (var w in _works) if (w.Entry == entry && w.Form == form && w.Faction == faction) return true;
        return false;
    }

    /// <summary>The works a colonist made, oldest first.</summary>
    public IEnumerable<ChronicleWork> By(int colonist) => _works.Where(w => w.Author == colonist && !w.Foreign);

    /// <summary>Slots a cultural site has for its works: its built keeping stations' sizes times the kind's slots.</summary>
    public static int Slots(Room room)
    {
        if (room.Type.Culture?.Works is not { } def) return 0;
        int n = 0;
        foreach (var p in room.Parts) if (p.Built && p.Type == def.Keep) n += p.Size * def.Slots;
        return n;
    }

    /// <summary>A library's note: what its tomes are worth (<see cref="Balance.NotePoints"/>; a foreign one counts as minor).</summary>
    public int Note(int room)
    {
        int n = 0;
        foreach (var w in _works)
            if (w.Room == room && w.Form == WorkForm.Tome) n += Balance.NotePoints[w.Foreign ? 0 : Math.Clamp(w.Weight, 1, 3) - 1];
        return n;
    }

    /// <summary>The standing a note gives (0 Unknown .. 4 Famed; <see cref="Balance.NoteMarks"/>).</summary>
    public static int Standing(int note)
    {
        int s = 0;
        while (s < Balance.NoteMarks.Length && note >= Balance.NoteMarks[s]) s++;
        return s;
    }

    /// <summary>Grandeur a gallery's paintings add (<see cref="Balance.ArtGrandeur"/>).</summary>
    public int GrandeurOf(Room room)
    {
        int g = 0;
        foreach (var w in _works) if (w.Room == room.Id && w.Form == WorkForm.Art) g += Balance.ArtGrandeur[Math.Clamp(w.Weight, 1, 3) - 1];
        return g;
    }

    /// <summary>Mood a festival at a room gains from the songs of its repertoire.</summary>
    public int SongMood(Room room)
    {
        int n = 0;
        foreach (var w in _works) if (w.Room == room.Id && w.Form == WorkForm.Song) n++;
        return Math.Min(Balance.SongFestivalMoodMax, n * Balance.SongFestivalMood);
    }

    /// <summary>A song of a colony's to hum (by a roll in 0..1), or null if it has none.</summary>
    public ChronicleWork? SongToSing(int faction, float roll)
    {
        int n = 0;
        foreach (var w in _works) if (w.Faction == faction && w.Form == WorkForm.Song) n++;
        if (n == 0) return null;
        int pick = Math.Min(n - 1, (int)(roll * n));
        foreach (var w in _works)
            if (w.Faction == faction && w.Form == WorkForm.Song && pick-- == 0) return w;
        return null;
    }

    public static long SiteKey(int civ, int site) => 1L << 56 | (long)(uint)civ << 28 | (uint)site;
    public static long EntryKey(int entry) => 2L << 56 | (uint)entry;
    public static long FallKey(int civ, int site) => 3L << 56 | (long)(uint)civ << 28 | (uint)site;

    // ---- What colonists make -------------------------------------------------------------------------------------

    /// <summary>A work waiting to be made: a site of a colony with room for one more, and a moment it has none of yet.</summary>
    public readonly record struct Opening(Room Room, WorksDef Def, ChronicleEntry Entry);

    private readonly Dictionary<int, (int Key, List<Opening> List)> _openings = new();

    /// <summary>
    /// What a colony's works could be made of now, best first: for each of its cultural sites that keeps works and has a
    /// maker's station built and a slot free, the moments it has no work of yet (the greatest, then the oldest). Cached
    /// until the chronicle, the works or the rooms change, or the day turns.
    /// </summary>
    internal List<Opening> Openings(ColonySim sim, int faction)
    {
        int key = HashCode32(sim.Chronicle.Version, Version, sim.Rooms.Version, (int)(sim.Tick / Balance.Day)) * 31 + sim.Council.Version;
        if (_openings.TryGetValue(faction, out var cached) && cached.Key == key) return cached.List;
        var list = new List<Opening>();
        if ((uint)faction < (uint)sim.Factions.Count && !sim.Factions[faction].IsCiv)
        {
            int commission = sim.Council.Commissioned(faction); // the Loremaster's commission first
            var entries = sim.Chronicle.Of(faction).OrderByDescending(e => e.Id == commission).ThenByDescending(e => e.Weight).ThenBy(e => e.Tick).ThenBy(e => e.Id).ToList();
            foreach (var site in sim.Factions[faction].Folk.Sites)
            {
                if (site.Kind?.Works is not { } def || site.Room.Faction != faction) continue;
                if (!site.Room.Parts.Any(p => p.Built && p.Type == def.Make) || CountIn(site.Room.Id) >= Slots(site.Room)) continue;
                foreach (var e in entries)
                    if (e.Weight >= def.MinWeight && !Has(faction, e.Id, def.Form)) list.Add(new Opening(site.Room, def, e));
            }
        }
        _openings[faction] = (key, list);
        return list;
    }

    private static int HashCode32(int a, int b, int c, int d) => unchecked(((a * 31 + b) * 31 + c) * 31 + d);

    /// <summary>Sets a work down in its room (a colonist finished it): adds its good to the site's store and tells the colony.</summary>
    internal ChronicleWork Add(ColonySim sim, Room room, WorksDef def, ChronicleEntry e, Colonist maker, string[] sources)
    {
        int race = sim.Factions[room.Faction].Race;
        var w = new ChronicleWork
        {
            Id = _next++, Faction = room.Faction, Form = def.Form, Room = room.Id, Entry = e.Id, Title = def.TitleOf(race, e.Phrase), About = e.Text,
            Weight = e.Weight, EventTick = e.Tick, Tick = sim.Tick, Author = maker.Id, AuthorName = maker.Name, Sources = sources,
            Witnesses = e.Witnesses.ToArray(), At = e.At,
        };
        _works.Add(w);
        Version++;
        if (def.Culture > 0) Rooms.AddCulture(room, def.Culture * e.Weight);
        string verb = def.Form switch { WorkForm.Art => "painted", WorkForm.Song => "made the song", _ => "set down" };
        string from = sources.Length == 0 ? "from memory" : sources[0].StartsWith("«", StringComparison.Ordinal) ? $"from {Join(sources)}" : $"as {Join(sources)} told it";
        sim.Announce($"{maker.Name} {verb} «{w.Title}» at {room.Name}, {from}",
            room.Faction, EventKind.Good, maker.Id, room.Spot);
        sim.Epithets.Wrote(sim, maker, def.Form);
        sim.Council.WorkMade(sim, room.Faction, e.Id); // a commission met
        sim.Ways.Made(sim, room.Faction, def.Form, e.Kind);
        return w;
    }

    /// <summary>Names as said in a sentence ("A, B and C").</summary>
    public static string Join(IReadOnlyList<string> names) =>
        names.Count == 0 ? "" : names.Count == 1 ? names[0] : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";

    // ---- The day's turn: rooms lost or taken, scholars --------------------------------------------------------------

    internal void Tick(ColonySim sim)
    {
        if (sim.Tick % Balance.Day != 0 || sim.Tick == 0) return;
        FollowRooms(sim);
        Visits(sim);
    }

    /// <summary>Works follow their room to whoever holds it; a room torn down loses them.</summary>
    private void FollowRooms(ColonySim sim)
    {
        for (int i = _works.Count - 1; i >= 0; i--)
        {
            var w = _works[i];
            var room = sim.Rooms.ById(w.Room);
            if (room is null || room.Type.Culture?.Works?.Form != w.Form)
            {
                _works.RemoveAt(i);
                Version++;
                if (!sim.Quiet) sim.Announce($"«{w.Title}» was lost with the room that kept it", w.Faction, EventKind.Bad);
            }
            else if (room.Faction != w.Faction)
            {
                w.Faction = room.Faction;
                Version++;
            }
        }
        for (int i = _scholars.Count - 1; i >= 0; i--)
            if (sim.Rooms.ById(_scholars[i].Room) is not { } r || r.Faction != _scholars[i].Faction) { _scholars.RemoveAt(i); Version++; }
    }

    /// <summary>Scholars leave what they brought, and a noted library may draw another.</summary>
    private void Visits(ColonySim sim)
    {
        for (int i = 0; i < _scholars.Count; i++)
        {
            var s = _scholars[i];
            if (s.Leaves > sim.Tick) continue;
            _scholars.RemoveAt(i--);
            Version++;
            Leave(sim, s);
        }
        for (int f = 0; f < sim.Factions.Count; f++)
        {
            if (sim.Factions[f].IsCiv) continue;
            foreach (var site in sim.Factions[f].Folk.Sites)
            {
                if (site.Kind?.Works is not { Form: WorkForm.Tome } || site.Room.Faction != f || !site.Built) continue;
                int standing = Standing(Note(site.Room.Id));
                float chance = Balance.ScholarChance[standing] * sim.Ways.ScholarRate(f);
                if (chance <= 0 || _scholars.Count(s => s.Room == site.Room.Id) >= Balance.ScholarsMax) continue;
                if (Procedural.Noise.Hash(unchecked((int)(sim.Tick / Balance.Day)), site.Room.Id, f, 0x5c401a) >= chance) continue;
                Arrive(sim, f, site.Room, standing);
            }
        }
    }

    private void Arrive(ColonySim sim, int faction, Room room, int standing)
    {
        int day = unchecked((int)(sim.Tick / Balance.Day));
        // Whence: a people at peace with the colony (not the wild ones: they keep no histories), or another colony.
        var froms = new List<int>();
        foreach (var civ in sim.Civs.All)
            if (!civ.Wild && !civ.Gone && !sim.Civs.Wars.AtWar(sim, civ.Faction, faction)) froms.Add(civ.Faction);
        for (int f = 0; f < sim.Factions.Count; f++)
            if (f != faction && !sim.Factions[f].IsCiv && sim.Chronicle.Of(f).Any()) froms.Add(f);
        if (froms.Count == 0) return;
        int from = froms[Math.Min(froms.Count - 1, (int)(Procedural.Noise.Hash(day, room.Id, faction, 0x5c401b) * froms.Count))];
        var gift = GiftFrom(sim, faction, from);
        string name = sim.NameFor(from, unchecked(day * 977 + room.Id), _nextScholar);
        var civOf = sim.Civs.All.FirstOrDefault(c => c.Faction == from);
        string people = civOf?.Name ?? sim.Factions[from].Name;
        var s = new Scholar
        {
            Id = _nextScholar++, Faction = faction, Room = room.Id, Name = name, From = people, FromFaction = from, Arrived = sim.Tick,
            Leaves = sim.Tick + Balance.ScholarStayDays * Balance.Day,
            GiftKey = gift?.Key ?? 0, GiftTitle = gift?.Title ?? "", GiftAbout = gift?.About ?? "", GiftTick = gift?.Tick ?? 0, GiftAt = gift?.At,
            GiftWeight = gift?.Weight ?? 1,
        };
        _scholars.Add(s);
        Version++;
        sim.Announce($"{name}, a scholar of {people}, has come to {room.Name}: its tomes are {Standings[standing].ToLowerInvariant()} abroad",
            faction, EventKind.Arrival, at: room.Spot);
        sim.Ways.Drift(sim, faction, Way.Open); // a colony that welcomes scholars leans toward open gates
    }

    private ForeignHistory? GiftFrom(ColonySim sim, int host, int from) => HistoriesOf(sim, host, from).FirstOrDefault();

    /// <summary>Whether a colony's libraries hold (or a scholar staying with it brings) a foreign history.</summary>
    public bool Held(int host, long key) => _works.Exists(w => w.Faction == host && w.Key == key)
                                           || _scholars.Exists(s => s.Faction == host && s.GiftKey == key);

    /// <summary>
    /// The histories a people or colony could tell that a colony's libraries don't hold yet, in the order they'd be told: a
    /// people's sites' foundings (oldest first, its seat the greatest), then the falls of its towns (razed by a colony, or
    /// abandoned); another colony's greatest moments. Scholars bring the first; historians ask travellers at the inn for
    /// any (<see cref="Agents.Colonist"/>, <see cref="Inn"/>).
    /// </summary>
    public List<ForeignHistory> HistoriesOf(ColonySim sim, int host, int from)
    {
        var list = new List<ForeignHistory>();
        if (sim.Civs.All.FirstOrDefault(c => c.Faction == from) is { } civ)
        {
            var sites = civ.Sites.Where(s => !s.Outpost).OrderBy(s => s.FoundedDay).ThenBy(s => s.Id).ToList();
            foreach (var site in sites)
            {
                long key = SiteKey(civ.Id, site.Id);
                if (Held(host, key)) continue;
                bool first = site == sites[0];
                list.Add(new ForeignHistory(key, $"The Founding of {site.Name}",
                    first ? $"{civ.Name} raised its first hall at {site.Name}, the seat of its people" : $"{civ.Name} founded {site.Name}",
                    (long)site.FoundedDay * Balance.Day, site.Center, first ? 2 : 1));
            }
            foreach (var ruin in sim.Civs.Ruins.Where(r => r.Civ == civ.Id).OrderBy(r => r.Day).ThenBy(r => r.Id))
            {
                long key = FallKey(civ.Id, ruin.Id);
                if (Held(host, key)) continue;
                bool razed = (uint)ruin.RazedBy < (uint)sim.Factions.Count;
                list.Add(new ForeignHistory(key, $"The Fall of {ruin.Name}",
                    razed ? $"{sim.Factions[ruin.RazedBy].Name} razed {ruin.Name}, a town of {civ.Name}" : $"{civ.Name} abandoned {ruin.Name} to the wild",
                    (long)ruin.Day * Balance.Day, ruin.Center, razed ? 2 : 1));
            }
            return list;
        }
        if ((uint)from >= (uint)sim.Factions.Count) return list;
        foreach (var e in sim.Chronicle.Of(from).Where(e => e.Weight >= 2).OrderByDescending(e => e.Weight).ThenBy(e => e.Tick))
        {
            long key = EntryKey(e.Id);
            if (!Held(host, key)) list.Add(new ForeignHistory(key, e.Title, e.Text, e.Tick, e.At, e.Weight));
        }
        return list;
    }

    /// <summary>A historian set down a foreign history it heard from a traveller at the inn: a tome on the library's shelf,
    /// told as the traveller told it, and the map shows where it happened.</summary>
    internal ChronicleWork AddForeign(ColonySim sim, Room room, ForeignHistory h, string people, Colonist maker, string[] sources)
    {
        var w = new ChronicleWork
        {
            Id = _next++, Faction = room.Faction, Form = WorkForm.Tome, Room = room.Id, Key = h.Key, From = people, Title = h.Title,
            About = h.About, Weight = h.Weight, EventTick = h.Tick, Tick = sim.Tick, Author = maker.Id, AuthorName = maker.Name,
            Sources = sources, At = h.At,
        };
        _works.Add(w);
        Version++;
        if (h.At is { } at) sim.Exploration.Reveal(room.Faction, at.X, at.Y, Balance.ScholarReveal);
        sim.Announce($"{maker.Name} set down «{w.Title}», a history of {people}, at {room.Name}, as {Join(sources)} told it{(h.At is null ? "" : ": it tells where that lies")}",
            room.Faction, EventKind.Good, maker.Id, h.At ?? room.Spot);
        sim.Epithets.Wrote(sim, maker, WorkForm.Tome);
        return w;
    }

    /// <summary>A scholar leaves: its history goes onto the library's shelves (if there is room) and shows where it happened.</summary>
    private void Leave(ColonySim sim, Scholar s)
    {
        var room = sim.Rooms.ById(s.Room);
        if (room is null || room.Faction != s.Faction) return;
        if (s.GiftKey == 0 || room.Type.Culture?.Works is not { Form: WorkForm.Tome } || CountIn(room.Id) >= Slots(room))
        {
            sim.Announce($"{s.Name} of {s.From} has left {room.Name}{(s.GiftKey == 0 ? ", with nothing new to tell" : ": no room on its shelves for what they brought")}",
                s.Faction, EventKind.News, at: room.Spot);
            return;
        }
        var w = new ChronicleWork
        {
            Id = _next++, Faction = s.Faction, Form = WorkForm.Tome, Room = room.Id, Key = s.GiftKey, From = s.From, Title = s.GiftTitle,
            About = s.GiftAbout, Weight = s.GiftWeight, EventTick = s.GiftTick, Tick = sim.Tick, AuthorName = $"{s.Name} of {s.From}", At = s.GiftAt,
        };
        _works.Add(w);
        Version++;
        if (s.GiftAt is { } at) sim.Exploration.Reveal(s.Faction, at.X, at.Y, Balance.ScholarReveal);
        sim.Announce($"{s.Name} of {s.From} left «{w.Title}» at {room.Name}{(s.GiftAt is null ? "" : ": it tells where that lies")}",
            s.Faction, EventKind.Good, at: s.GiftAt ?? room.Spot);
    }

    /// <summary>
    /// Dev demos only (<c>--works</c>, not a command): writes a run of history for a colony (deaths, beasts, wars, relics,
    /// great works) and fills its libraries' shelves, galleries' walls and mead halls' songbooks most of the way with works
    /// of it by its colonists, one remembered moment left unwritten and one forgotten, and seats a visiting scholar.
    /// </summary>
    public void StageDemo(ColonySim sim, int faction)
    {
        var people = sim.Colonists.Where(c => c.Faction == faction && !c.IsFolk && !c.IsMachine && !c.Dead).ToList();
        if (people.Count == 0) return;
        var c0 = people[0];
        string N(int i) => people[i % people.Count].Name;
        (string Title, string Text, int Weight)[] moments =
        [
            ($"The Death of Orsa Flint", "Orsa Flint was crushed when the lower gallery fell in", 2),
            ("The Slaying of the Basilisk", $"{N(1)} slew a basilisk at the river ford", 3),
            ("The War with the Ashkin", "The Ashkin declared war over the eastern hills", 2),
            ("The Making of «Ashbrand»", $"{N(0)} made «Ashbrand», a storied sword, at the forge", 2),
            ("The Coming of Hale Venn", "Hale Venn, a wandering champion, joined the colony", 1),
            ("The First Step on the Clouds", $"{N(2)} was the first to set foot on a sky island", 2),
            ("The Peace with the Ashkin", "After 12 days of war, the Ashkin made peace", 2),
            ("The Finding of the Drowned Keep", $"{N(3)} found a ruined keep on a sky island", 1),
            ("The Thousand of the Homunculi", "The colony is home to 1,000 homunculi", 2),
            ("The Raising of the Deep Archive", "The Lorehold became the Deep Archive", 3),
            ("The Taking of Brin Ash", "Brin Ash was carried off by the Ashkin", 2),
            ("The Return of Brin Ash", "Brin Ash came home", 1),
        ];
        var entries = new List<ChronicleEntry>();
        foreach (var (title, text, weight) in moments)
            if (sim.Chronicle.Record(sim, faction, ChronicleKind.Folk, title, text, weight, [c0], c0.Position) is { } e) entries.Add(e);
        entries.AddRange(sim.Chronicle.Of(faction).Where(e => !entries.Contains(e)));
        var forgotten = sim.Chronicle.Record(sim, faction, ChronicleKind.Arrival, "The Coming of the Grey Wanderer", "A stranger stayed a night and was gone", 1);
        forgotten?.KnownBy.Clear();
        foreach (var site in sim.Factions[faction].Folk.Sites)
        {
            if (site.Kind?.Works is not { } def || site.Room.Faction != faction) continue;
            int room = Slots(site.Room) - CountIn(site.Room.Id), k = 0;
            foreach (var e in entries)
            {
                if (room <= 1 || e.Weight < def.MinWeight || Has(faction, e.Id, def.Form)) continue;
                var maker = people[k++ % people.Count];
                Add(sim, site.Room, def, e, maker, k % 3 == 0 ? [] : [people[(k + 1) % people.Count].Name]);
                room--;
            }
            if (def.Form == WorkForm.Tome)
                _scholars.Add(new Scholar
                {
                    Id = _nextScholar++, Faction = faction, Room = site.Room.Id, Name = "Ysolde Marr", From = "the Ashkin", FromFaction = faction,
                    Arrived = sim.Tick, Leaves = sim.Tick + Balance.ScholarStayDays * Balance.Day, GiftKey = 1, GiftTitle = "The Founding of Emberhold",
                    GiftAbout = "The Ashkin raised their first hall at Emberhold",
                });
        }
        Version++;
    }

    // ---- Snapshot and hash -----------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_next); w.Write(_nextScholar);
        w.Write(_works.Count);
        foreach (var k in _works)
        {
            w.Write(k.Id); w.Write(k.Faction); w.Write((byte)k.Form); w.Write(k.Room); w.Write(k.Entry); w.Write(k.Key); w.Write(k.From ?? "");
            w.Write(k.Title); w.Write(k.About); w.Write((byte)k.Weight); w.Write(k.EventTick); w.Write(k.Tick); w.Write(k.Author); w.Write(k.AuthorName);
            WriteNames(w, k.Sources); WriteNames(w, k.Witnesses);
            w.Write(k.At.HasValue);
            if (k.At is { } at) Net.SnapIO.Write(w, at);
        }
        w.Write(_scholars.Count);
        foreach (var s in _scholars)
        {
            w.Write(s.Id); w.Write(s.Faction); w.Write(s.Room); w.Write(s.Name); w.Write(s.From); w.Write(s.FromFaction); w.Write(s.Arrived); w.Write(s.Leaves);
            w.Write(s.GiftKey); w.Write(s.GiftTitle); w.Write(s.GiftAbout); w.Write(s.GiftTick); w.Write((byte)s.GiftWeight);
            w.Write(s.GiftAt.HasValue);
            if (s.GiftAt is { } at) Net.SnapIO.Write(w, at);
        }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _works.Clear(); _scholars.Clear(); _openings.Clear();
        _next = r.ReadInt32(); _nextScholar = r.ReadInt32();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            int id = r.ReadInt32(), faction = r.ReadInt32(); var form = (WorkForm)r.ReadByte(); int room = r.ReadInt32(), entry = r.ReadInt32();
            long key = r.ReadInt64(); string from = r.ReadString();
            string title = r.ReadString(), about = r.ReadString(); int weight = r.ReadByte(); long eventTick = r.ReadInt64(), tick = r.ReadInt64();
            int author = r.ReadInt32(); string authorName = r.ReadString();
            var sources = ReadNames(r); var witnesses = ReadNames(r);
            TilePos? at = r.ReadBoolean() ? Net.SnapIO.ReadPos(r) : null;
            _works.Add(new ChronicleWork
            {
                Id = id, Faction = faction, Form = form, Room = room, Entry = entry, Key = key, From = from.Length > 0 ? from : null, Title = title, About = about,
                Weight = weight, EventTick = eventTick, Tick = tick, Author = author, AuthorName = authorName, Sources = sources, Witnesses = witnesses, At = at,
            });
        }
        int ns = r.ReadInt32();
        for (int i = 0; i < ns; i++)
        {
            int id = r.ReadInt32(), faction = r.ReadInt32(), room = r.ReadInt32(); string name = r.ReadString(), from = r.ReadString();
            int fromFaction = r.ReadInt32(); long arrived = r.ReadInt64(), leaves = r.ReadInt64();
            long giftKey = r.ReadInt64(); string giftTitle = r.ReadString(), giftAbout = r.ReadString(); long giftTick = r.ReadInt64(); int giftWeight = r.ReadByte();
            TilePos? at = r.ReadBoolean() ? Net.SnapIO.ReadPos(r) : null;
            _scholars.Add(new Scholar
            {
                Id = id, Faction = faction, Room = room, Name = name, From = from, FromFaction = fromFaction, Arrived = arrived, Leaves = leaves,
                GiftKey = giftKey, GiftTitle = giftTitle, GiftAbout = giftAbout, GiftTick = giftTick, GiftWeight = giftWeight, GiftAt = at,
            });
        }
        Version++;
    }

    private static void WriteNames(BinaryWriter w, string[] names)
    {
        w.Write(names.Length);
        foreach (var s in names) w.Write(s);
    }

    private static string[] ReadNames(BinaryReader r)
    {
        var a = new string[r.ReadInt32()];
        for (int i = 0; i < a.Length; i++) a[i] = r.ReadString();
        return a;
    }

    /// <summary>A colony's colonist took a new name: its works say the new one.</summary>
    internal void Renamed(int faction, string before, string after)
    {
        if (before == after) return;
        foreach (var w in _works)
        {
            if (w.Faction != faction || w.Foreign) continue;
            if (w.AuthorName == before) w.AuthorName = after;
            for (int i = 0; i < w.Sources.Length; i++) if (w.Sources[i] == before) w.Sources[i] = after;
            for (int i = 0; i < w.Witnesses.Length; i++) if (w.Witnesses[i] == before) w.Witnesses[i] = after;
            w.Title = w.Title.Replace(before, after, StringComparison.Ordinal);
            w.About = w.About.Replace(before, after, StringComparison.Ordinal);
        }
        Version++;
    }

    internal long Hash()
    {
        long h = _next * 31L + _nextScholar;
        foreach (var w in _works) h = h * 1_000_003 + w.Id * 7 + w.Room * 131 + w.Faction + (int)w.Form * 17 + w.Entry;
        foreach (var s in _scholars) h = h * 1_000_033 + s.Id * 11 + s.Room + s.Leaves;
        return h;
    }
}
