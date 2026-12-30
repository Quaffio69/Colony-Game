using Colony.Core.Agents;
using Colony.Core.World;

namespace Colony.Core.Lore;

/// <summary>What a <see cref="ChronicleEntry"/> tells of. Saved as a byte: add new kinds at the end.</summary>
public enum ChronicleKind : byte
{
    Founding, Death, Arrival, SkyIsland, Keep, MonumentRank, GreatWork, RelicMade, RelicFound, RelicLooted,
    War, Peace, Sacked, Fallen, SackedSite, PeopleFell, BeastSlain, Captive, Returned, Folk, Epithet, Way, Council, Faith,
}

/// <summary>
/// One moment of a colony's history: when, what kind, a title in the colony's words ("The Death of Brannoc Tallow"),
/// a line of what happened, how great it was (1 minor, 2 notable, 3 great), the era it fell in, who it was about (ids and
/// their names then: the dead stay named) and where.
/// </summary>
public sealed class ChronicleEntry
{
    public int Id { get; internal init; }
    public long Tick { get; internal init; }
    public int Faction { get; internal init; }
    public ChronicleKind Kind { get; internal init; }
    public string Title { get; internal set; } = "";
    public string Text { get; internal set; } = "";
    public int Weight { get; internal init; }
    public int Era { get; internal init; }
    public int[] Subjects { get; internal init; } = [];
    public string[] Names { get; internal set; } = [];
    public TilePos? At { get; internal init; }
    /// <summary>The beast it tells of (an animal kind's index: a slaying), or -1. Statues of it carve the beast too.</summary>
    public int Beast { get; internal set; } = -1;
    /// <summary>Who remembers it (colonist ids): those who were there, then those who heard it told (a historian who asked).</summary>
    internal List<int> KnownBy { get; set; } = new();
    public IReadOnlyList<int> Known => KnownBy;
    /// <summary>Who was there, by their names then (the dead stay named).</summary>
    public string[] Witnesses { get; internal set; } = [];

    /// <summary>Whether a colonist (by id) took part in it.</summary>
    public bool About(int colonist) => Array.IndexOf(Subjects, colonist) >= 0;

    /// <summary>Whether a colonist (by id) remembers it.</summary>
    public bool Knows(int colonist) => KnownBy.Contains(colonist);

    /// <summary>The title as said in a sentence ("the death of Brannoc Tallow").</summary>
    public string Phrase => Title.StartsWith("The ", StringComparison.Ordinal) ? "the " + Title[4..] : Title;
}

/// <summary>Where a moment stands in its colony's keeping (<see cref="Chronicle.KeepingOf"/>).</summary>
public enum Keeping : byte { Written, Remembered, Forgotten }

/// <summary>An age of a colony's history, from a tick, by the name its player gave it.</summary>
public sealed record Era(long Tick, string Name);

/// <summary>
/// The colonies' books of history (docs/design/culture.md, The Chronicle). The sim writes down the big moments as they
/// happen (<see cref="Record"/>, called where each happens); unlike the news (<see cref="ColonySim.Events"/>) entries are
/// kept for good. History is split into eras the player names (<see cref="Commands.NameEra"/>). Colonists remember what
/// their colony lived through since they joined (<see cref="Memories"/>). Only colonies played by people keep one: the
/// civilizations' chronicles come later. Saved (snapshot 60); its size and newest id are in the state hash.
/// </summary>
public sealed class Chronicle
{
    /// <summary>The longest an era's name may be.</summary>
    public const int EraNameMax = 40;
    /// <summary>What a colony's first era is called until its player names it.</summary>
    public const string FirstEra = "The Founding Years";
    /// <summary>The folk counts a colony's history marks.</summary>
    public static readonly int[] FolkMarks = [100, 500, 1000, 5000, 10000];

    /// <summary>What is written down only once per colony (<see cref="First"/>).</summary>
    internal enum Once { Founding, SkyIsland, Folk100, Folk500, Folk1000, Folk5000, Folk10000 }

    private readonly List<ChronicleEntry> _entries = new();
    private readonly List<List<Era>> _eras = new(); // per faction
    private readonly List<ulong> _once = new(); // per faction: the Once bits written
    private int _next;

    /// <summary>Every entry of every colony, oldest first.</summary>
    public IReadOnlyList<ChronicleEntry> All => _entries;
    /// <summary>Changes with every entry written or era named.</summary>
    public int Version { get; private set; }

    /// <summary>A colony's entries, oldest first.</summary>
    public IEnumerable<ChronicleEntry> Of(int faction) => _entries.Where(e => e.Faction == faction);

    /// <summary>A colony's eras, oldest first (always at least its first).</summary>
    public IReadOnlyList<Era> Eras(int faction) => (uint)faction < (uint)_eras.Count && _eras[faction].Count > 0 ? _eras[faction] : [new Era(0, FirstEra)];

    /// <summary>The era a colony is in now (its index in <see cref="Eras"/>).</summary>
    public int EraNow(int faction) => Eras(faction).Count - 1;

    private List<Era> EraList(int faction)
    {
        while (_eras.Count <= faction) _eras.Add(new List<Era>());
        var list = _eras[faction];
        if (list.Count == 0) list.Add(new Era(0, FirstEra));
        return list;
    }

    private static bool Keeps(ColonySim sim, int faction) =>
        !sim.Quiet && (uint)faction < (uint)sim.Factions.Count && !sim.Factions[faction].IsCiv;

    /// <summary>
    /// Writes a moment into a colony's history (nothing for a civilization, an unknown colony or history run at world
    /// generation). The subjects' names are kept as they are now. Returns the entry, or null if nothing was written.
    /// </summary>
    internal ChronicleEntry? Record(ColonySim sim, int faction, ChronicleKind kind, string title, string text, int weight,
                                    IReadOnlyList<Colonist>? subjects = null, TilePos? at = null)
    {
        if (!Keeps(sim, faction)) return null;
        var e = new ChronicleEntry
        {
            Id = _next++, Tick = sim.Tick, Faction = faction, Kind = kind, Title = title, Text = text,
            Weight = Math.Clamp(weight, 1, 3), Era = EraList(faction).Count - 1,
            Subjects = subjects?.Select(c => c.Id).ToArray() ?? [], Names = subjects?.Select(c => c.Name).ToArray() ?? [],
            At = at,
        };
        Witness(sim, e, subjects);
        _entries.Add(e);
        Version++;
        sim.Ways.Chronicled(sim, e); // what a colony does leans its ways
        return e;
    }

    /// <summary>
    /// Who remembers a moment: those it was about, and the colony's colonists who were near (<see cref="Balance.WitnessMinor"/>
    /// tiles for a minor one, <see cref="Balance.WitnessNotable"/> for a notable one). A great moment, or one with no place,
    /// every colonist of the colony remembers (word of it gets round). Folk and machines keep no memories.
    /// </summary>
    private static void Witness(ColonySim sim, ChronicleEntry e, IReadOnlyList<Colonist>? subjects)
    {
        var names = new List<string>();
        if (subjects != null)
            foreach (var c in subjects)
                if (!c.IsFolk && !c.IsMachine && !e.KnownBy.Contains(c.Id)) { e.KnownBy.Add(c.Id); names.Add(c.Name); }
        bool everyone = e.Weight >= 3 || e.At is null;
        int reach = e.Weight >= 2 ? Balance.WitnessNotable : Balance.WitnessMinor;
        foreach (var c in sim.Colonists)
        {
            if (c.Faction != e.Faction || c.Dead || c.NoNeeds || c.IsFolk || c.IsMachine || e.KnownBy.Contains(c.Id)) continue;
            if (!everyone)
            {
                var at = e.At!.Value;
                if (Math.Abs(c.Position.X - at.X) + Math.Abs(c.Position.Y - at.Y) + 2 * Math.Abs(c.Position.Z - at.Z) > reach) continue;
            }
            e.KnownBy.Add(c.Id);
            names.Add(c.Name);
        }
        e.Witnesses = names.ToArray();
    }

    /// <summary>A colonist heard a moment told (a historian asked a witness): it remembers it too.</summary>
    internal void Learn(ChronicleEntry e, int colonist)
    {
        if (e.KnownBy.Contains(colonist)) return;
        e.KnownBy.Add(colonist);
        Version++;
    }

    /// <summary>The colony's living colonists who remember a moment (in id order).</summary>
    public List<Colonist> Rememberers(ColonySim sim, ChronicleEntry e)
    {
        var list = new List<Colonist>();
        foreach (var c in sim.Colonists)
            if (c.Faction == e.Faction && !c.Dead && e.KnownBy.Contains(c.Id)) list.Add(c);
        return list;
    }

    /// <summary>Whether any living colonist of its colony remembers a moment.</summary>
    public bool Remembered(ColonySim sim, ChronicleEntry e)
    {
        foreach (var c in sim.Colonists)
            if (c.Faction == e.Faction && !c.Dead && e.KnownBy.Contains(c.Id)) return true;
        return false;
    }

    /// <summary>
    /// Where a moment stands in its colony's keeping: <see cref="Keeping.Written"/> (a tome of it is on a shelf: the colony's
    /// for good), <see cref="Keeping.Remembered"/> (only in the minds of the living) or <see cref="Keeping.Forgotten"/>
    /// (unwritten, and nobody left who remembers).
    /// </summary>
    public Keeping KeepingOf(ColonySim sim, ChronicleEntry e) =>
        sim.Works.Has(e.Faction, e.Id, WorkForm.Tome) ? Keeping.Written : Remembered(sim, e) ? Keeping.Remembered : Keeping.Forgotten;

    /// <summary>Snapshots before 61 kept no witnesses: everyone of the colony who had joined by then, and its subjects, remember.</summary>
    internal void WitnessOld(ColonySim sim)
    {
        foreach (var e in _entries)
        {
            if (e.KnownBy.Count > 0) continue;
            var names = new List<string>();
            foreach (var id in e.Subjects) if (!e.KnownBy.Contains(id)) e.KnownBy.Add(id);
            names.AddRange(e.Names);
            foreach (var c in sim.Colonists)
            {
                if (c.Faction != e.Faction || c.NoNeeds || c.IsFolk || c.IsMachine || c.Joined > e.Tick || e.KnownBy.Contains(c.Id)) continue;
                e.KnownBy.Add(c.Id);
                names.Add(c.Name);
            }
            e.Witnesses = names.ToArray();
        }
        Version++;
    }

    /// <summary>A moment about one colonist, in its colony's history, where it stands.</summary>
    internal ChronicleEntry? Record(ColonySim sim, Colonist about, ChronicleKind kind, string title, string text, int weight) =>
        Record(sim, about.Faction, kind, title, text, weight, [about], about.Position);

    /// <summary>True the first time it is asked for a colony and a moment (then marked written), false after.</summary>
    internal bool First(ColonySim sim, int faction, Once what)
    {
        if (!Keeps(sim, faction)) return false;
        while (_once.Count <= faction) _once.Add(0);
        ulong bit = 1UL << (int)what;
        if ((_once[faction] & bit) != 0) return false;
        _once[faction] |= bit;
        return true;
    }

    /// <summary>
    /// Each tick: a colony with people and no history yet is founded (the first tick it has colonists); once a day, the
    /// folk counts its history marks.
    /// </summary>
    internal void Tick(ColonySim sim)
    {
        var factions = sim.Factions;
        for (int f = 0; f < factions.Count; f++)
        {
            if (factions[f].IsCiv || (f < _once.Count && (_once[f] & 1UL << (int)Once.Founding) != 0)) continue;
            Found(sim, f);
        }
        if (sim.Tick % Balance.Day != 0) return;
        for (int f = 0; f < factions.Count; f++)
        {
            if (factions[f].IsCiv) continue;
            int folk = factions[f].Folk.Total;
            for (int i = 0; i < FolkMarks.Length; i++)
            {
                if (folk < FolkMarks[i] || !First(sim, f, Once.Folk100 + i)) continue;
                var race = Industry.Catalog.Race(factions[f].Race);
                Record(sim, f, ChronicleKind.Folk, $"The {Ordinal(FolkMarks[i])} of the {race.FolkPlural}",
                    $"{factions[f].Name} is home to {FolkMarks[i]:N0} {race.FolkPlural.ToLowerInvariant()}", i < 2 ? 1 : i < 4 ? 2 : 3);
            }
        }
    }

    /// <summary>A word with its article ("an exquisite bow", "a storied grimoire").</summary>
    public static string A(string phrase) => (phrase.Length > 0 && "aeiouAEIOU".Contains(phrase[0]) ? "an " : "a ") + phrase;

    /// <summary>Every word with a capital ("dire wolf" -> "Dire Wolf"), for titles.</summary>
    public static string TitleCase(string s)
    {
        var chars = s.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (i == 0 || chars[i - 1] == ' ' || chars[i - 1] == '-') chars[i] = char.ToUpperInvariant(chars[i]);
        return new string(chars);
    }

    private static string Ordinal(int n) => n switch
    {
        100 => "Hundred", 500 => "Five Hundred", 1000 => "Thousand", 5000 => "Five Thousand", 10000 => "Ten Thousand", _ => $"{n}",
    };

    private void Found(ColonySim sim, int faction)
    {
        var founders = sim.Colonists.Where(c => c.Faction == faction && !c.NoNeeds && !c.IsFolk && !c.Dead).ToList();
        if (founders.Count == 0 || !First(sim, faction, Once.Founding)) return;
        var f = sim.Factions[faction];
        var race = Industry.Catalog.Race(f.Race);
        string who = founders.Count == 1 ? founders[0].Name : $"{string.Join(", ", founders.Take(founders.Count - 1).Select(c => c.Name))} and {founders[^1].Name}";
        Record(sim, faction, ChronicleKind.Founding, $"The Founding of {f.Name}",
            $"{founders.Count} {(founders.Count == 1 ? race.Colonist : race.Colonists).ToLowerInvariant()} came to this land and founded {f.Name}: {who}",
            3, founders, f.Landing);
    }

    /// <summary>
    /// Names a colony's era: the one it is in now, or (<paramref name="begin"/>) a new one beginning now. Returns what
    /// happened, for the player.
    /// </summary>
    internal string NameEra(ColonySim sim, int faction, string name, bool begin)
    {
        if (!Keeps(sim, faction)) return "Only a colony keeps a chronicle";
        name = (name ?? "").Trim();
        if (name.Length == 0) return "An era needs a name";
        if (name.Length > EraNameMax) name = name[..EraNameMax];
        var list = EraList(faction);
        Version++;
        if (begin)
        {
            if (list[^1].Tick == sim.Tick) list[^1] = list[^1] with { Name = name }; // two begun on one tick: the last name holds
            else list.Add(new Era(sim.Tick, name));
            return $"A new era begins: {name}";
        }
        string before = list[^1].Name;
        list[^1] = list[^1] with { Name = name };
        return $"{before} is now called {name}";
    }

    /// <summary>A colony's colonist took a new name (its colony chose its side): its history says the new one.</summary>
    internal void Renamed(int faction, string before, string after)
    {
        if (before == after) return;
        foreach (var e in _entries)
        {
            if (e.Faction != faction) continue;
            for (int i = 0; i < e.Names.Length; i++)
                if (e.Names[i] == before) e.Names[i] = after;
            for (int i = 0; i < e.Witnesses.Length; i++)
                if (e.Witnesses[i] == before) e.Witnesses[i] = after;
            e.Title = e.Title.Replace(before, after, StringComparison.Ordinal);
            e.Text = e.Text.Replace(before, after, StringComparison.Ordinal);
        }
        Version++;
    }

    /// <summary>What a colonist remembers, oldest first: what it saw or took part in, and what it was told.</summary>
    public IEnumerable<ChronicleEntry> Memories(Colonist c) =>
        _entries.Where(e => e.Faction == c.Faction && (e.Knows(c.Id) || e.About(c.Id)));

    /// <summary>The entries a colonist took part in, oldest first.</summary>
    public IEnumerable<ChronicleEntry> Deeds(int colonist) => _entries.Where(e => e.About(colonist));

    // ---- Snapshot and hash -----------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_next);
        w.Write(_entries.Count);
        foreach (var e in _entries)
        {
            w.Write(e.Id); w.Write(e.Tick); w.Write(e.Faction); w.Write((byte)e.Kind); w.Write(e.Title); w.Write(e.Text);
            w.Write((byte)e.Weight); w.Write(e.Era);
            w.Write(e.Subjects.Length);
            for (int i = 0; i < e.Subjects.Length; i++) { w.Write(e.Subjects[i]); w.Write(e.Names[i]); }
            w.Write(e.At.HasValue);
            if (e.At is { } at) Net.SnapIO.Write(w, at);
            w.Write(e.KnownBy.Count); // version 61
            foreach (int id in e.KnownBy) w.Write(id);
            w.Write(e.Witnesses.Length);
            foreach (var name in e.Witnesses) w.Write(name);
            w.Write(e.Beast); // version 71
        }
        w.Write(_eras.Count);
        foreach (var list in _eras)
        {
            w.Write(list.Count);
            foreach (var era in list) { w.Write(era.Tick); w.Write(era.Name); }
        }
        w.Write(_once.Count);
        foreach (ulong bits in _once) w.Write(bits);
    }

    internal void SnapLoad(BinaryReader r)
    {
        _entries.Clear(); _eras.Clear(); _once.Clear();
        _next = r.ReadInt32();
        int n = r.ReadInt32();
        for (int k = 0; k < n; k++)
        {
            int id = r.ReadInt32(); long tick = r.ReadInt64(); int faction = r.ReadInt32(); var kind = (ChronicleKind)r.ReadByte();
            string title = r.ReadString(), text = r.ReadString();
            int weight = r.ReadByte(), era = r.ReadInt32();
            int s = r.ReadInt32();
            var subjects = new int[s];
            var names = new string[s];
            for (int i = 0; i < s; i++) { subjects[i] = r.ReadInt32(); names[i] = r.ReadString(); }
            TilePos? at = r.ReadBoolean() ? Net.SnapIO.ReadPos(r) : null;
            var known = new List<int>();
            var witnesses = Array.Empty<string>();
            if (!Net.SnapIO.Before(61))
            {
                int nk = r.ReadInt32();
                for (int i = 0; i < nk; i++) known.Add(r.ReadInt32());
                witnesses = new string[r.ReadInt32()];
                for (int i = 0; i < witnesses.Length; i++) witnesses[i] = r.ReadString();
            }
            int beast = Net.SnapIO.Before(71) ? -1 : r.ReadInt32();
            _entries.Add(new ChronicleEntry
            {
                Id = id, Tick = tick, Faction = faction, Kind = kind, Title = title, Text = text, Weight = weight, Era = era,
                Subjects = subjects, Names = names, At = at, KnownBy = known, Witnesses = witnesses, Beast = beast,
            });
        }
        int ne = r.ReadInt32();
        for (int f = 0; f < ne; f++)
        {
            var list = new List<Era>();
            int c = r.ReadInt32();
            for (int i = 0; i < c; i++) list.Add(new Era(r.ReadInt64(), r.ReadString()));
            _eras.Add(list);
        }
        int no = r.ReadInt32();
        for (int f = 0; f < no; f++) _once.Add(r.ReadUInt64());
        Version++;
    }

    internal long Hash()
    {
        long h = _next * 31L + _entries.Count;
        foreach (var e in _entries) h = h * 1_000_003 + e.Id * 7 + (int)e.Kind * 131 + e.Faction + e.Tick + e.KnownBy.Count * 524287L;
        foreach (var list in _eras) h = h * 17 + list.Count;
        foreach (ulong bits in _once) h = h * 13 + (long)bits;
        return h;
    }
}
