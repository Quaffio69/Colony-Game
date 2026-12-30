using System.Reflection;
using System.Text.Json;
using Colony.Core.Agents;
using Colony.Core.Industry;

namespace Colony.Core.Lore;

/// <summary>A seat on a colony's council. Saved by number: only append.</summary>
public enum Seat : byte { Steward, Warden, Loremaster, Envoy, Hearthkeeper }

/// <summary>What a petition asks for. Saved by number: only append.</summary>
public enum PetitionKind : byte { None, Workshop, Relic, Monument, Felled, Prison, Tomes, Song, Pact, Opinion, Folk, Hall, Market, Way }

/// <summary>A seat's words (<c>data/council.json</c>): its name per race, what it oversees, the ways its holder may ask for.</summary>
public sealed class SeatDef
{
    public required Seat Seat { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string?[] Names { get; init; }
    public required string Field { get; init; }
    public required Way[] Ways { get; init; }
    public string NameIn(int race) => (uint)race < (uint)Names.Length && Names[race] is { } s ? s : Name;
}

/// <summary>
/// What a councillor asked of the colony, once in their life: a kind, what it names (<see cref="Arg"/>: a workshop's
/// index, a people's id, a way) and the count to reach. Granted when the colony gets there; ignoring it costs only the reward.
/// </summary>
public sealed class Petition
{
    public required int Colonist { get; init; }
    public required int Faction { get; init; }
    public required Seat Seat { get; init; }
    public required PetitionKind Kind { get; init; }
    public required int Arg { get; init; }
    public required int Target { get; init; }
    public required long Asked { get; init; }
    /// <summary>When it was granted (-1: still open).</summary>
    public long Granted { get; internal set; } = -1;
    public bool Open => Granted < 0;
}

/// <summary>
/// The council (docs/design/culture.md, The Council): five seats a colony fills with its champions (the
/// <see cref="Commands.Appoint"/> command). Each seat gives the colony a gift while held (<see cref="Effects"/>). Some days
/// after taking a seat, its holder makes one <b>petition</b>, once in their life: build a workshop, write tomes, make a pact
/// with a people, take up a way... When the colony meets it, the petition is granted (a notable Chronicle entry) and that
/// councillor's gift is <see cref="Balance.PetitionBoost"/> times as strong for good, on whatever seat they hold. When a
/// councillor dies, the colony's longest-serving champion without a seat takes theirs.
/// </summary>
public sealed class Council
{
    public const int SeatCount = 5;

    private sealed class Data
    {
        public required SeatDef[] Seats;
        public required Dictionary<PetitionKind, (string Wish, string Why)> Petitions;
    }

    private static readonly Lazy<Data> D = new(Load);

    public static IReadOnlyList<SeatDef> Seats => D.Value.Seats;
    public static SeatDef Def(Seat s) => D.Value.Seats[(int)s];

    /// <summary>One colony's seats and what it has seen.</summary>
    private sealed class Sitting
    {
        public readonly int[] Holder = [-1, -1, -1, -1, -1];
        public readonly long[] Since = new long[SeatCount];
        /// <summary>Foes its champions struck down (what a Warden's petition counts).</summary>
        public int Felled;
    }

    private readonly List<Sitting> _sittings = new(); // by faction
    private readonly List<Petition> _petitions = new(); // in the order asked; a councillor's stays until they die
    /// <summary>Bumped on every change (the council window rebuilds on it).</summary>
    public int Version { get; private set; }

    private Sitting? Of(int faction) => (uint)faction < (uint)_sittings.Count ? _sittings[faction] : null;

    private Sitting Ensure(int faction)
    {
        while (_sittings.Count <= faction) _sittings.Add(new Sitting());
        return _sittings[faction];
    }

    // ---- Queries -----------------------------------------------------------------------------------------------------

    /// <summary>The id of the colonist holding a seat, or -1.</summary>
    public int Holder(int faction, Seat seat) => Of(faction)?.Holder[(int)seat] ?? -1;
    public Colonist? HolderOf(ColonySim sim, int faction, Seat seat)
    {
        int id = Holder(faction, seat);
        return id < 0 ? null : sim.Colonists.FirstOrDefault(c => c.Id == id);
    }
    /// <summary>When the seat's holder took it.</summary>
    public long Since(int faction, Seat seat) => Of(faction)?.Since[(int)seat] ?? 0;
    /// <summary>The seat a colonist holds, or null.</summary>
    public Seat? SeatOf(int faction, int colonist)
    {
        var s = Of(faction);
        if (s == null || colonist < 0) return null;
        for (int i = 0; i < SeatCount; i++) if (s.Holder[i] == colonist) return (Seat)i;
        return null;
    }
    public int Felled(int faction) => Of(faction)?.Felled ?? 0;
    /// <summary>The petition a colonist made (open or granted), or null if they have made none yet.</summary>
    public Petition? PetitionOf(int colonist)
    {
        foreach (var p in _petitions) if (p.Colonist == colonist) return p;
        return null;
    }
    public IEnumerable<Petition> Petitions(int faction) => _petitions.Where(p => p.Faction == faction);
    /// <summary>A colonist's petition was granted: their gift is stronger on any seat.</summary>
    public bool Honoured(int colonist) => PetitionOf(colonist) is { Open: false };

    /// <summary>How strong a seat's gift is: 0 empty, 1 held, <see cref="Balance.PetitionBoost"/> held by one whose petition was granted.</summary>
    public float Strength(int faction, Seat seat)
    {
        int id = Holder(faction, seat);
        return id < 0 ? 0 : Honoured(id) ? Balance.PetitionBoost : 1;
    }

    // ---- What the seats give -----------------------------------------------------------------------------------------

    /// <summary>The Steward: champions' work goes faster.</summary>
    public float WorkRate(int faction) => 1 + Balance.StewardWork * Strength(faction, Seat.Steward);
    /// <summary>The Warden: champions strike harder.</summary>
    public float StrikeRate(int faction) => 1 + Balance.WardenStrike * Strength(faction, Seat.Warden);
    /// <summary>The Loremaster: tomes, songs, paintings and interviews take less time (a factor on their ticks).</summary>
    public float LoreTime(int faction) => 1 / (1 + Balance.LoremasterLore * Strength(faction, Seat.Loremaster));
    /// <summary>The Envoy: every people thinks better of the colony.</summary>
    public int Opinion(ColonySim sim, int faction) =>
        (int)MathF.Round(Balance.EnvoyOpinion * Strength(faction, Seat.Envoy) * (1 + Balance.DiplomacyPerLevel * (HolderOf(sim, faction, Seat.Envoy)?.SkillLevel(Agents.SkillBook.Diplomacy) ?? 0)));
    /// <summary>The Hearthkeeper: more folk come down the road to the halls.</summary>
    public float FolkRate(int faction) => 1 + Balance.HearthFolk * Strength(faction, Seat.Hearthkeeper);

    /// <summary>A seat's gift in words, at a strength (1 held, <see cref="Balance.PetitionBoost"/> honoured).</summary>
    public static string Effects(Seat seat, float strength) => seat switch
    {
        Seat.Steward => $"champions work {Balance.StewardWork * strength * 100:0}% faster",
        Seat.Warden => $"champions strike {Balance.WardenStrike * strength * 100:0}% harder",
        Seat.Loremaster => $"tomes, songs, paintings and interviews {Balance.LoremasterLore * strength * 100:0}% faster",
        Seat.Envoy => $"every people's opinion of the colony +{MathF.Round(Balance.EnvoyOpinion * strength):0}",
        _ => $"{Balance.HearthFolk * strength * 100:0}% more folk come to the halls",
    };

    // ---- Appointing --------------------------------------------------------------------------------------------------

    /// <summary>Who may sit on a council: a grown champion of the colony, free.</summary>
    public static bool CanSit(Colonist c, int faction) =>
        c.Faction == faction && !c.IsFolk && !c.IsMachine && !c.IsChild && !c.IsCaptive && !c.Dead;

    /// <summary>
    /// Puts a colonist in a seat (leaving any seat they held; the seat's holder steps down), or empties it
    /// (<paramref name="colonist"/> -1). Null when done, else why not.
    /// </summary>
    public string? Appoint(ColonySim sim, int faction, Seat seat, int colonist)
    {
        if ((uint)faction >= (uint)sim.Factions.Count || sim.Factions[faction].IsCiv) return "only a colony has a council";
        if ((int)seat >= SeatCount) return "no such seat";
        var f = sim.Factions[faction];
        var k = Ensure(faction);
        string name = Def(seat).NameIn(f.Race);
        if (colonist < 0)
        {
            if (k.Holder[(int)seat] < 0) return $"the {name}'s seat is empty";
            var was = HolderOf(sim, faction, seat);
            k.Holder[(int)seat] = -1;
            Version++;
            sim.Announce($"{was?.Name ?? "The holder"} steps down as {name} of {f.Name}", faction, EventKind.News);
            return null;
        }
        var c = sim.Colonists.FirstOrDefault(x => x.Id == colonist);
        if (c == null) return "no such colonist";
        if (!CanSit(c, faction)) return $"{c.Name} cannot sit on the council";
        if (k.Holder[(int)seat] == colonist) return $"{c.Name} is already {name}";
        for (int i = 0; i < SeatCount; i++) if (k.Holder[i] == colonist) k.Holder[i] = -1;
        k.Holder[(int)seat] = colonist;
        k.Since[(int)seat] = sim.Tick;
        Version++;
        sim.Announce($"{c.Name} takes the seat of {name} of {f.Name}: {Effects(seat, Strength(faction, seat))}", faction, EventKind.Good, c.Id, c.Position);
        return null;
    }

    /// <summary>A champion died: their seat passes to the colony's longest-serving champion without one.</summary>
    internal void Died(ColonySim sim, Colonist c)
    {
        _petitions.RemoveAll(p => p.Colonist == c.Id);
        var k = Of(c.Faction);
        if (k == null) return;
        for (int i = 0; i < SeatCount; i++)
        {
            if (k.Holder[i] != c.Id) continue;
            k.Holder[i] = -1;
            Version++;
            Succeed(sim, c.Faction, (Seat)i, c.Name);
        }
    }

    private void Succeed(ColonySim sim, int faction, Seat seat, string dead)
    {
        var f = sim.Factions[faction];
        var k = Ensure(faction);
        string name = Def(seat).NameIn(f.Race);
        Colonist? heir = null;
        foreach (var c in sim.Colonists)
        {
            if (!CanSit(c, faction) || SeatOf(faction, c.Id) != null) continue;
            if (heir == null || c.Joined < heir.Joined || c.Joined == heir.Joined && c.Id < heir.Id) heir = c;
        }
        if (heir == null)
        {
            sim.Announce($"The seat of {name} stands empty: {dead} is dead and none is left to take it", faction, EventKind.Bad);
            return;
        }
        k.Holder[(int)seat] = heir.Id;
        k.Since[(int)seat] = sim.Tick;
        string text = $"With {dead} dead, the seat of {name} passed to {heir.Name}, longest of {f.Name}'s champions without a seat.";
        sim.Announce(text, faction, EventKind.News, heir.Id, heir.Position);
        sim.Chronicle.Record(sim, faction, ChronicleKind.Council, $"{heir.Name} Becomes {name}", text, 1, [heir], heir.Position);
    }

    /// <summary>A foe struck down by one of a colony's champions.</summary>
    internal void Fell(int faction)
    {
        if (faction < 0) return;
        Ensure(faction).Felled++;
    }

    // ---- The day: seats kept, petitions asked and granted ------------------------------------------------------------

    internal void Day(ColonySim sim, int faction)
    {
        var k = Of(faction);
        if (k == null || sim.Factions[faction].IsCiv) return;
        for (int i = 0; i < SeatCount; i++)
        {
            int id = k.Holder[i];
            if (id < 0) continue;
            var c = sim.Colonists.FirstOrDefault(x => x.Id == id);
            if (c == null || !CanSit(c, faction))
            {
                k.Holder[i] = -1; // taken captive, or gone from the colony
                Version++;
                sim.Announce($"The seat of {Def((Seat)i).NameIn(sim.Factions[faction].Race)} stands empty: {c?.Name ?? "its holder"} can no longer hold it", faction, EventKind.Bad);
                continue;
            }
            c.Learn(sim, (Seat)i == Seat.Envoy ? Agents.SkillBook.Diplomacy : Agents.SkillBook.Leadership, Balance.XpCouncilDay); // a day in the seat (the envoy's is diplomacy)
            if (PetitionOf(id) == null && sim.Tick - k.Since[i] >= Balance.PetitionDelayDays * Balance.Day) Ask(sim, faction, (Seat)i, c);
        }
        for (int i = _petitions.Count - 1; i >= 0; i--)
        {
            var p = _petitions[i];
            if (p.Faction != faction || !p.Open) continue;
            if (Lapsed(sim, p)) { _petitions.RemoveAt(i); Version++; continue; } // what it named is gone: they will ask again
            if (Progress(sim, p) >= p.Target) Grant(sim, p);
        }
    }

    private void Ask(ColonySim sim, int faction, Seat seat, Colonist c)
    {
        var p = Roll(sim, faction, seat, c.Id);
        if (p == null) return;
        _petitions.Add(p);
        Version++;
        var f = sim.Factions[faction];
        sim.Announce($"{c.Name}, {Def(seat).NameIn(f.Race)}, petitions the council: {Wish(sim, p, f.Race)}. Grant it and their gift grows for good", faction, EventKind.News, c.Id, c.Position);
    }

    private void Grant(ColonySim sim, Petition p)
    {
        p.Granted = sim.Tick;
        Version++;
        var f = sim.Factions[p.Faction];
        var c = sim.Colonists.FirstOrDefault(x => x.Id == p.Colonist);
        string who = c?.Name ?? "a councillor";
        string seat = Def(p.Seat).NameIn(f.Race);
        string text = $"{f.Name} granted the petition of {who}, {seat}: {Wish(sim, p, f.Race)}. Their gift to the colony grows for good.";
        sim.Announce(text, p.Faction, EventKind.Good, c?.Id ?? -1, c?.Position);
        sim.Chronicle.Record(sim, p.Faction, ChronicleKind.Council, $"The Petition of {who}", text, 2, c == null ? [] : [c], c?.Position);
    }

    /// <summary>A petition that can no longer be met (its people fell).</summary>
    private static bool Lapsed(ColonySim sim, Petition p) =>
        p.Kind is PetitionKind.Pact or PetitionKind.Opinion && ((uint)p.Arg >= (uint)sim.Civs.All.Count || sim.Civs.All[p.Arg].Gone);

    // ---- Petitions ---------------------------------------------------------------------------------------------------

    private static readonly PetitionKind[][] Kinds =
    [
        [PetitionKind.Workshop, PetitionKind.Relic, PetitionKind.Monument, PetitionKind.Way],
        [PetitionKind.Felled, PetitionKind.Prison, PetitionKind.Way],
        [PetitionKind.Tomes, PetitionKind.Song, PetitionKind.Way],
        [PetitionKind.Pact, PetitionKind.Opinion, PetitionKind.Way],
        [PetitionKind.Folk, PetitionKind.Hall, PetitionKind.Market, PetitionKind.Way],
    ];

    private static bool HasRoom(ColonySim sim, int faction, RoomType type) => sim.Rooms.All.Any(r => r.Faction == faction && r.Type == type);

    private static int BestMonument(ColonySim sim, int faction)
    {
        int best = 0;
        foreach (var r in sim.Rooms.All) if (r.Faction == faction) best = Math.Max(best, r.MonumentRank);
        return best;
    }

    private static int BestHall(ColonySim sim, int faction)
    {
        int best = -1;
        foreach (var d in sim.Factions[faction].Folk.Districts) if (d.Units > 0) best = Math.Max(best, d.Tier);
        return best;
    }

    /// <summary>The people a colony's envoy would court: of those still standing, the one it lacks a pact with that thinks best of it.</summary>
    private static int Courted(ColonySim sim, int faction, bool pactless)
    {
        int best = -1, bestOpinion = int.MinValue;
        foreach (var civ in sim.Civs.All)
        {
            if (civ.Gone || pactless && civ.Pacts(faction) != Civs.CivPact.None) continue;
            int o = civ.Opinion(sim, faction);
            if (o > bestOpinion) { best = civ.Id; bestOpinion = o; }
        }
        return best;
    }

    /// <summary>What a councillor asks for, from what their seat cares about and what the colony lacks (null: nothing to ask).</summary>
    internal static Petition? Roll(ColonySim sim, int faction, Seat seat, int colonist)
    {
        var options = new List<Petition>();
        void Add(PetitionKind kind, int arg, int target) =>
            options.Add(new Petition { Colonist = colonist, Faction = faction, Seat = seat, Kind = kind, Arg = arg, Target = target, Asked = sim.Tick });
        foreach (var kind in Kinds[(int)seat])
        {
            int now;
            switch (kind)
            {
                case PetitionKind.Workshop:
                    var missing = Catalog.Workshops.FirstOrDefault(t => !HasRoom(sim, faction, t)); // the first the colony lacks: the early ones come first
                    if (missing != null) Add(kind, missing.Index, 1);
                    break;
                case PetitionKind.Relic:
                case PetitionKind.Tomes:
                case PetitionKind.Song:
                case PetitionKind.Felled:
                case PetitionKind.Folk:
                    var probe = new Petition { Colonist = colonist, Faction = faction, Seat = seat, Kind = kind, Arg = 0, Target = 0, Asked = sim.Tick };
                    now = Progress(sim, probe);
                    Add(kind, 0, kind switch
                    {
                        PetitionKind.Tomes => now + Balance.PetitionTomes,
                        PetitionKind.Felled => now + Balance.PetitionFelled,
                        PetitionKind.Folk => (Math.Max(now + Balance.PetitionFolk, 100) + 9) / 10 * 10,
                        _ => now + 1,
                    });
                    break;
                case PetitionKind.Monument:
                    now = BestMonument(sim, faction);
                    if (now >= 1 && now < Culture.MaxRank) Add(kind, 0, now + 1);
                    break;
                case PetitionKind.Prison:
                    if (!HasRoom(sim, faction, Catalog.Civic.First(t => t.IsPrison))) Add(kind, 0, 1);
                    break;
                case PetitionKind.Market:
                    if (!HasRoom(sim, faction, Catalog.Civic.First(t => t.IsMarket)) && sim.Factions[faction].Folk.Districts.Count > 0) Add(kind, 0, 1);
                    break;
                case PetitionKind.Hall:
                    now = BestHall(sim, faction);
                    if (now >= 0 && now + 1 < Catalog.FolkTiers.Count) Add(kind, 0, now + 1);
                    break;
                case PetitionKind.Pact:
                    int pactless = Courted(sim, faction, pactless: true);
                    if (pactless >= 0) Add(kind, pactless, 1);
                    break;
                case PetitionKind.Opinion:
                    int civ = Courted(sim, faction, pactless: false);
                    if (civ >= 0)
                    {
                        int o = sim.Civs.All[civ].Opinion(sim, faction);
                        if (o < Balance.PetitionOpinionMax) Add(kind, civ, Math.Clamp(o + Balance.PetitionOpinion, Balance.PetitionOpinion, Balance.PetitionOpinionMax));
                    }
                    break;
                case PetitionKind.Way:
                    foreach (var w in Def(seat).Ways)
                        if (!sim.Ways.Keeps(faction, w)) { Add(kind, (int)w, 1); break; }
                    break;
            }
        }
        if (options.Count == 0) return null;
        return options[(int)(Procedural.Noise.Hash(colonist, (int)seat, faction, 0xC0C11) * options.Count) % options.Count];
    }

    /// <summary>How far the colony has come toward a petition (granted at <see cref="Petition.Target"/>).</summary>
    public static int Progress(ColonySim sim, Petition p)
    {
        int f = p.Faction;
        switch (p.Kind)
        {
            case PetitionKind.Workshop: return (uint)p.Arg < (uint)Catalog.Workshops.Count && HasRoom(sim, f, Catalog.Workshops[p.Arg]) ? 1 : 0;
            case PetitionKind.Relic: return sim.Relics.All.Count(r => r.OriginFaction == f && r.OriginCiv < 0);
            case PetitionKind.Monument: return BestMonument(sim, f);
            case PetitionKind.Felled: return sim.Council.Felled(f);
            case PetitionKind.Prison: return HasRoom(sim, f, Catalog.Civic.First(t => t.IsPrison)) ? 1 : 0;
            case PetitionKind.Tomes: return sim.Works.Of(f).Count(w => !w.Foreign && w.Form == WorkForm.Tome);
            case PetitionKind.Song: return sim.Works.Of(f).Count(w => !w.Foreign && w.Form != WorkForm.Tome);
            case PetitionKind.Pact: return (uint)p.Arg < (uint)sim.Civs.All.Count && sim.Civs.All[p.Arg].Pacts(f) != Civs.CivPact.None ? 1 : 0;
            case PetitionKind.Opinion: return (uint)p.Arg < (uint)sim.Civs.All.Count ? sim.Civs.All[p.Arg].Opinion(sim, f) : 0;
            case PetitionKind.Folk: return sim.Factions[f].Folk.Total;
            case PetitionKind.Hall: return BestHall(sim, f);
            case PetitionKind.Market: return HasRoom(sim, f, Catalog.Civic.First(t => t.IsMarket)) ? 1 : 0;
            case PetitionKind.Way: return sim.Ways.Keeps(f, (Way)p.Arg) ? 1 : 0;
            default: return 0;
        }
    }

    /// <summary>What a petition asks, in a race's words ("a smithy built", "a pact with the Ashkin").</summary>
    public static string Wish(ColonySim sim, Petition p, int race)
    {
        string thing = p.Kind switch
        {
            PetitionKind.Workshop => (uint)p.Arg < (uint)Catalog.Workshops.Count ? Catalog.Workshops[p.Arg].NameIn(race).ToLowerInvariant() : "workshop",
            PetitionKind.Monument => Roman(p.Target),
            PetitionKind.Pact or PetitionKind.Opinion => (uint)p.Arg < (uint)sim.Civs.All.Count ? sim.Civs.All[p.Arg].Name : "a people",
            PetitionKind.Hall => (uint)p.Target < (uint)Catalog.FolkTiers.Count ? Catalog.FolkTiers[p.Target].Name.ToLowerInvariant() : "next",
            PetitionKind.Way => Ways.Def((Way)p.Arg).NameIn(race).ToLowerInvariant(),
            _ => "",
        };
        int n = p.Kind switch
        {
            PetitionKind.Tomes => Balance.PetitionTomes,
            PetitionKind.Felled => Balance.PetitionFelled,
            _ => p.Target,
        };
        return D.Value.Petitions[p.Kind].Wish.Replace("{thing}", thing).Replace("{n}", n.ToString());
    }

    /// <summary>Why the councillor wants it, in their words.</summary>
    public static string Why(Petition p) => D.Value.Petitions[p.Kind].Why;

    /// <summary>How far along, in words ("1 of 2", "opinion 12 of 30"); "" for a thing either done or not.</summary>
    public static string Count(ColonySim sim, Petition p)
    {
        if (p.Target <= 1 && p.Kind is not (PetitionKind.Relic or PetitionKind.Song)) return "";
        int now = Progress(sim, p);
        return p.Kind switch
        {
            PetitionKind.Tomes => $"{Math.Clamp(Balance.PetitionTomes - (p.Target - now), 0, Balance.PetitionTomes)} of {Balance.PetitionTomes}",
            PetitionKind.Felled => $"{Math.Clamp(Balance.PetitionFelled - (p.Target - now), 0, Balance.PetitionFelled)} of {Balance.PetitionFelled}",
            PetitionKind.Relic or PetitionKind.Song => now >= p.Target ? "done" : "not yet",
            PetitionKind.Opinion => $"now {now}",
            PetitionKind.Monument => $"now {Roman(now)}",
            PetitionKind.Hall => now >= 0 && now < Catalog.FolkTiers.Count ? $"now {Catalog.FolkTiers[now].Name.ToLowerInvariant()}" : "",
            _ => $"{Math.Min(now, p.Target)} of {p.Target}",
        };
    }

    private static string Roman(int n) => n switch { 1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", _ => n.ToString() };

    /// <summary>Moves back when a seat was taken (the demo and tests: as if held that long).</summary>
    internal void Backdate(int faction, Seat seat, long ticks)
    {
        Ensure(faction).Since[(int)seat] -= ticks;
        Version++;
    }

    /// <summary>Files a petition as made (the demo and tests).</summary>
    internal void File(Petition p)
    {
        _petitions.RemoveAll(x => x.Colonist == p.Colonist);
        _petitions.Add(p);
        Version++;
    }

    // ---- Demo --------------------------------------------------------------------------------------------------------

    /// <summary>Dev (<c>--council</c>): the colony's first champions seated, one petition granted and one asked.</summary>
    public void StageDemo(ColonySim sim, int faction)
    {
        var free = sim.Colonists.Where(c => CanSit(c, faction)).OrderBy(c => c.Joined).ThenBy(c => c.Id).ToList();
        for (int i = 0; i < SeatCount && i < free.Count; i++)
        {
            if (i == 3) continue; // one seat left empty
            Appoint(sim, faction, (Seat)i, free[i].Id);
        }
        var k = Ensure(faction);
        for (int i = 0; i < SeatCount; i++)
        {
            if (k.Holder[i] < 0) continue;
            k.Since[i] = sim.Tick - Balance.PetitionDelayDays * Balance.Day;
            if (i == 4) continue; // the Hearthkeeper waits to ask
            var p = Roll(sim, faction, (Seat)i, k.Holder[i]);
            if (p == null) continue;
            _petitions.Add(p);
            if (i == 1) p.Granted = sim.Tick; // the Warden's was granted
        }
        Version++;
    }

    // ---- Snapshot ----------------------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_sittings.Count);
        foreach (var s in _sittings)
        {
            for (int i = 0; i < SeatCount; i++) { w.Write(s.Holder[i]); w.Write(s.Since[i]); }
            w.Write(s.Felled);
        }
        w.Write(_petitions.Count);
        foreach (var p in _petitions)
        {
            w.Write(p.Colonist); w.Write(p.Faction); w.Write((byte)p.Seat); w.Write((byte)p.Kind);
            w.Write(p.Arg); w.Write(p.Target); w.Write(p.Asked); w.Write(p.Granted);
        }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _sittings.Clear();
        _petitions.Clear();
        int n = r.ReadInt32();
        for (int f = 0; f < n; f++)
        {
            var s = new Sitting();
            for (int i = 0; i < SeatCount; i++) { s.Holder[i] = r.ReadInt32(); s.Since[i] = r.ReadInt64(); }
            s.Felled = r.ReadInt32();
            _sittings.Add(s);
        }
        int m = r.ReadInt32();
        for (int i = 0; i < m; i++)
        {
            var p = new Petition
            {
                Colonist = r.ReadInt32(), Faction = r.ReadInt32(), Seat = (Seat)r.ReadByte(), Kind = (PetitionKind)r.ReadByte(),
                Arg = r.ReadInt32(), Target = r.ReadInt32(), Asked = r.ReadInt64(),
            };
            p.Granted = r.ReadInt64();
            _petitions.Add(p);
        }
        Version++;
    }

    internal long Hash()
    {
        long h = _sittings.Count;
        foreach (var s in _sittings)
        {
            for (int i = 0; i < SeatCount; i++) h = h * 31 + s.Holder[i] * 7L + s.Since[i];
            h = h * 31 + s.Felled;
        }
        foreach (var p in _petitions)
            h = h * 31 + p.Colonist * 131L + p.Faction * 17L + (long)p.Seat * 5 + (long)p.Kind * 11 + p.Arg * 3L + p.Target * 7L + p.Asked + p.Granted * 13;
        return h;
    }

    // ---- Data --------------------------------------------------------------------------------------------------------

    private static InvalidDataException Bad(string message) => new($"council.json: {message}");

    private static readonly string[] SeatIds = ["steward", "warden", "loremaster", "envoy", "hearthkeeper"];
    private static readonly string[] KindIds = ["", "workshop", "relic", "monument", "felled", "prison", "tomes", "song", "pact", "opinion", "folk", "hall", "market", "way"];
    private static readonly string[] WayIds = ["", "entomb", "burn", "open", "closed", "feast", "fast", "craft", "war", "hoard", "give", "written", "spoken"];

    private static Data Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("council.json")
                           ?? throw new InvalidDataException("council.json is not embedded in Colony.Core");
        using var doc = JsonDocument.Parse(stream);
        var races = Catalog.Races;
        var seats = new SeatDef[SeatCount];
        foreach (var e in doc.RootElement.GetProperty("seats").EnumerateArray())
        {
            string id = e.GetProperty("id").GetString()!;
            int index = Array.IndexOf(SeatIds, id);
            if (index < 0) throw Bad($"unknown seat '{id}' (the game knows {string.Join(", ", SeatIds)})");
            if (seats[index] is not null) throw Bad($"seat '{id}' twice");
            var names = new string?[races.Count];
            for (int r = 0; r < races.Count; r++) names[r] = e.TryGetProperty(races[r].Id, out var v) ? v.GetString() : null;
            var ways = e.GetProperty("ways").EnumerateArray().Select(w =>
            {
                int wi = Array.IndexOf(WayIds, w.GetString());
                if (wi <= 0) throw Bad($"seat '{id}': unknown way '{w.GetString()}'");
                return (Way)wi;
            }).ToArray();
            if (ways.Length == 0) throw Bad($"seat '{id}' needs a way to ask for");
            seats[index] = new SeatDef { Seat = (Seat)index, Id = id, Name = e.GetProperty("name").GetString()!, Names = names, Field = e.GetProperty("field").GetString()!, Ways = ways };
        }
        for (int i = 0; i < SeatCount; i++)
            if (seats[i] is null) throw Bad($"seat '{SeatIds[i]}' is missing");
        var petitions = new Dictionary<PetitionKind, (string, string)>();
        var pe = doc.RootElement.GetProperty("petitions");
        for (int k = 1; k < KindIds.Length; k++)
        {
            if (!pe.TryGetProperty(KindIds[k], out var e)) throw Bad($"petition '{KindIds[k]}' is missing");
            petitions[(PetitionKind)k] = (e.GetProperty("wish").GetString()!, e.GetProperty("why").GetString()!);
        }
        return new Data { Seats = seats, Petitions = petitions };
    }
}
