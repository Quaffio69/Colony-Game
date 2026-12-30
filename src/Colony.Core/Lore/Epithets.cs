using System.Reflection;
using System.Text.Json;
using Colony.Core.Agents;
using Colony.Core.Industry;

namespace Colony.Core.Lore;

/// <summary>An epithet a champion can earn (<c>data/epithets.json</c>): its saved id, rank (1-3), names per race and the deed.</summary>
public sealed class EpithetDef
{
    public required string Id { get; init; }
    public required int Rank { get; init; }
    public required string Name { get; init; }
    public required string?[] Names { get; init; }
    public required string Deed { get; init; }

    /// <summary>What it is called in a race's words ("the Hammerer", "the Fabricator"; "Wyrm-Bane" for a beast).</summary>
    public string NameIn(int race, string arg)
    {
        string n = (uint)race < (uint)Names.Length && Names[race] is { } s ? s : Name;
        return n.Replace("{beast}", Epithets.BeastName(arg), StringComparison.Ordinal);
    }
}

/// <summary>
/// Epithets: names a champion earns by great deeds and skill (docs/design/culture.md, Epithets), never by chores, so a
/// colony of a dozen has two or three. A colonist holds one (<see cref="Colonist.Epithet"/>, by id; a higher rank replaces a
/// lesser), earned where the deed happens (blows taken, falls risen from, foes struck down, a captivity survived, a great
/// beast slain, a friend avenged, a wonder raised, a legendary relic made, a shelf of history written, a hall's songs made)
/// and written to the Chronicle, so it is remembered, told and set down in tomes. Its words are the colony's race's.
/// </summary>
public sealed class Epithets
{
    private sealed class Data
    {
        public required EpithetDef[] Defs;
    }

    private static readonly Lazy<Data> D = new(Load);

    public static IReadOnlyList<EpithetDef> All => D.Value.Defs;

    public static EpithetDef? Def(string id)
    {
        if (id.Length == 0) return null;
        foreach (var d in D.Value.Defs)
            if (d.Id == id) return d;
        return null;
    }

    /// <summary>Who killed whom (champions, by id): so a friend can be avenged.</summary>
    private readonly List<(int Victim, int Killer)> _slain = new();
    /// <summary>Bumped when an epithet is earned (views).</summary>
    public int Version { get; private set; }

    /// <summary>A colonist's epithet in its colony's words ("the Ironclad"), or "".</summary>
    public static string Of(ColonySim sim, Colonist c) =>
        Def(c.Epithet) is { } d ? d.NameIn(RaceOf(sim, c.Faction), c.EpithetArg) : "";

    /// <summary>A colonist's name with its epithet ("Brannoc Tallow the Ironclad").</summary>
    public static string Called(ColonySim sim, Colonist c) => Of(sim, c) is { Length: > 0 } e ? $"{c.Name} {e}" : c.Name;

    private static int RaceOf(ColonySim sim, int faction) => (uint)faction < (uint)sim.Factions.Count ? sim.Factions[faction].Race : 0;

    /// <summary>A beast's name for an epithet, from its kind id, title-cased ("Rock Wyrm").</summary>
    internal static string BeastName(string kind)
    {
        if (kind.Length == 0) return "Beast";
        foreach (var k in Nature.Animals.All)
            if (k.Id == kind) return Chronicle.TitleCase(k.Name).Replace(' ', '-');
        return "Beast";
    }

    /// <summary>Whether a colonist can bear an epithet: champions only (not folk, machines, captives or the dead).</summary>
    private static bool Bears(Colonist c) => !c.IsFolk && !c.IsMachine && !c.IsCaptive && !c.Dead;

    /// <summary>
    /// A colonist earns an epithet, unless it holds one as great or greater: it is announced and written to the Chronicle
    /// (a notable moment). True if it took it.
    /// </summary>
    internal bool Grant(ColonySim sim, Colonist c, string id, string arg = "")
    {
        if (!Bears(c) || Def(id) is not { } def) return false;
        if (Def(c.Epithet) is { } had && had.Rank >= def.Rank) return false;
        c.Epithet = id;
        c.EpithetArg = arg;
        Version++;
        string called = def.NameIn(RaceOf(sim, c.Faction), arg);
        string deed = def.Deed.Replace("{name}", c.Name, StringComparison.Ordinal).Replace("{epithet}", called, StringComparison.Ordinal)
            .Replace("{beast}", BeastName(arg).Replace('-', ' ').ToLowerInvariant(), StringComparison.Ordinal);
        sim.Announce(deed, c, EventKind.Good);
        sim.Chronicle.Record(sim, c, ChronicleKind.Epithet, $"The Naming of {c.Name} {called}", deed, 2);
        return true;
    }

    // ---- Where the deeds happen ---------------------------------------------------------------------------------------

    /// <summary>A blow landed on a colonist (<paramref name="taken"/>: how much of its health it cost). Survived: the Ironclad.</summary>
    internal void Hurt(ColonySim sim, Colonist c, int taken)
    {
        if (taken <= 0 || !Bears(c)) return;
        c.Wounds += taken;
        if (c.Health > 0 && !c.Downed && c.Wounds >= Balance.IroncladWounds) Grant(sim, c, "ironclad");
    }

    /// <summary>
    /// A colonist was struck down (by <paramref name="by"/>, a colonist, or null), and dies of it if <paramref name="dies"/>:
    /// a fall to count, a foe felled for the striker, and for a death, a kinslaying or a friend avenged.
    /// </summary>
    internal void Fell(ColonySim sim, Colonist c, Colonist? by, bool dies)
    {
        if (!c.IsMachine) c.Falls++;
        if (by is null || by == c || by.Faction == c.Faction) return;
        if (!Bears(by)) return;
        by.Felled++;
        sim.Ways.Drift(sim, by.Faction, Way.War);
        sim.Council.Fell(by.Faction);
        if (dies) Killed(sim, c, by);
        if (by.Felled >= Balance.SlayerFelled) Grant(sim, by, "slayer");
    }

    /// <summary>A colonist died later of wounds <paramref name="by"/> gave it (bled out): the deed is theirs, as if the
    /// blow had killed it outright (its fall was counted when it fell).</summary>
    internal void Slain(ColonySim sim, Colonist c, Colonist? by)
    {
        if (by is null || by == c || by.Faction == c.Faction || !Bears(by)) return;
        Killed(sim, c, by);
    }

    private void Killed(ColonySim sim, Colonist c, Colonist by)
    {
        if (c.IsFolk || c.IsMachine) return;
        bool avenged = false;
        foreach (var (victim, killer) in _slain)
            if (killer == c.Id && victim != by.Id && by.OpinionOf(victim) >= Balance.AvengerFriendship) { avenged = true; break; }
        _slain.RemoveAll(s => s.Killer == c.Id || s.Victim == c.Id); // its debts are paid, and it is beyond avenging now
        if (!c.IsCaptive) _slain.Add((c.Id, by.Id));
        if (avenged) Grant(sim, by, "avenger");
        if (RaceOf(sim, c.Faction) == RaceOf(sim, by.Faction)) Grant(sim, by, "kinslayer");
    }

    /// <summary>A colonist got back on its feet after falling: the Thrice-Fallen, the Deathless; the Ironclad if it has earned it.</summary>
    internal void Rose(ColonySim sim, Colonist c)
    {
        if (!Bears(c)) return;
        if (c.Falls >= Balance.FallsDeathless) Grant(sim, c, "deathless");
        else if (c.Falls >= Balance.FallsThrice) Grant(sim, c, "thrice_fallen");
        if (c.Wounds >= Balance.IroncladWounds) Grant(sim, c, "ironclad");
    }

    /// <summary>A colonist came home from captivity: the Unbroken.</summary>
    internal void Returned(ColonySim sim, Colonist c) => Grant(sim, c, "unbroken");

    /// <summary>A colonist slew a great beast (a ravager): {Beast}-Bane.</summary>
    internal void SlewBeast(ColonySim sim, Colonist c, Nature.AnimalKind kind) => Grant(sim, c, "bane", kind.Id);

    /// <summary>A monument's keeper saw it become its colony's wonder: the Builder.</summary>
    internal void RaisedWonder(ColonySim sim, IReadOnlyList<Colonist>? keepers)
    {
        if (keepers is null) return;
        foreach (var k in keepers) Grant(sim, k, "builder");
    }

    /// <summary>A colonist made a relic: of legend or myth, the Hammerer.</summary>
    internal void MadeRelic(ColonySim sim, Colonist c, Relics.Rarity rarity)
    {
        if (rarity >= Relics.Rarity.Legendary) Grant(sim, c, "hammerer");
    }

    /// <summary>A colonist finished a work of the chronicle: a shelf of tomes makes the Chronicler, a hall's songs the Golden Voice.</summary>
    internal void Wrote(ColonySim sim, Colonist c, WorkForm form)
    {
        int made = sim.Works.By(c.Id).Count(w => w.Form == form);
        if (form == WorkForm.Tome && made >= Balance.ChroniclerTomes) Grant(sim, c, "chronicler");
        else if (form == WorkForm.Song && made >= Balance.GoldenVoiceSongs) Grant(sim, c, "golden_voice");
    }

    /// <summary>Dev only (the monuments demo, <c>--heroes</c>): names a few of a colony's colonists as if they had earned it,
    /// with scars to match.</summary>
    public void StageDemo(ColonySim sim, int faction)
    {
        var ravager = Nature.Animals.All.FirstOrDefault(k => k.IsRavager);
        (string Id, string Arg, int Wounds, int Falls, int Felled)[] heroes =
        [
            ("hammerer", "", 120, 0, 0), ("ironclad", "", 940, 2, 5), ("bane", ravager?.Id ?? "", 310, 1, 3), ("chronicler", "", 0, 0, 0), ("thrice_fallen", "", 520, 3, 2),
        ];
        int i = 0;
        foreach (var c in sim.Colonists)
        {
            if (i >= heroes.Length) break;
            if (c.Faction != faction || c.IsFolk || c.IsMachine || c.Dead) continue;
            var h = heroes[i++];
            c.Wounds = h.Wounds; c.Falls = h.Falls; c.Felled = h.Felled;
            if (i == 1) c.StageWounds(sim); // (the first, whom --hero-inspect shows)
            Grant(sim, c, h.Id, h.Arg);
        }
    }

    // ---- Snapshot -----------------------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_slain.Count);
        foreach (var (v, k) in _slain) { w.Write(v); w.Write(k); }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _slain.Clear();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++) _slain.Add((r.ReadInt32(), r.ReadInt32()));
    }

    internal long Hash()
    {
        long h = _slain.Count;
        foreach (var (v, k) in _slain) h = h * 31 + v * 7919L + k;
        return h;
    }

    // ---- Data ---------------------------------------------------------------------------------------------------------

    private static InvalidDataException Bad(string message) => new($"epithets.json: {message}");

    private static Data Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("epithets.json")
                           ?? throw new InvalidDataException("epithets.json is not embedded in Colony.Core");
        using var doc = JsonDocument.Parse(stream);
        var races = Catalog.Races;
        var defs = new List<EpithetDef>();
        foreach (var e in doc.RootElement.GetProperty("epithets").EnumerateArray())
        {
            string id = e.GetProperty("id").GetString()!;
            if (defs.Any(d => d.Id == id)) throw Bad($"epithet '{id}' twice");
            int rank = e.GetProperty("rank").GetInt32();
            if (rank is < 1 or > 3) throw Bad($"epithet '{id}': rank must be 1-3");
            var names = new string?[races.Count];
            for (int r = 0; r < races.Count; r++) names[r] = e.TryGetProperty(races[r].Id, out var n) ? n.GetString() : null;
            defs.Add(new EpithetDef
            {
                Id = id, Rank = rank, Name = e.GetProperty("name").GetString()!, Names = names, Deed = e.GetProperty("deed").GetString()!,
            });
        }
        foreach (var need in new[] { "chronicler", "golden_voice", "slayer", "ironclad", "thrice_fallen", "unbroken", "kinslayer", "deathless", "bane", "avenger", "builder", "hammerer" })
            if (!defs.Any(d => d.Id == need)) throw Bad($"epithet '{need}' is missing (the game earns it)");
        return new Data { Defs = defs.ToArray() };
    }
}
