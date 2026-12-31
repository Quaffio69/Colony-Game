using System.Reflection;
using System.Text.Json;
using Colony.Core.Agents;
using Colony.Core.Industry;

namespace Colony.Core.Lore;

/// <summary>A seat on a colony's council. Saved by number: only append.</summary>
public enum Seat : byte { Steward, Warden, Loremaster, Envoy, Hearthkeeper, Guildmaster, Marshal, Sovereign }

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
    /// <summary>The skills (<see cref="Agents.SkillBook"/> indices) that make its holder effective: the first counts double.</summary>
    public required int[] Skills { get; init; }
    /// <summary>Its duty: the feature the colony has only while the seat is held (name per race), what it gives, why it is
    /// missing while the seat is empty, and how its real work trains the holder.</summary>
    public required string Duty { get; init; }
    public required string?[] Duties { get; init; }
    public required string Does { get; init; }
    public required string Locked { get; init; }
    public required string Learns { get; init; }
    /// <summary>What the colony needs before the seat can be filled: grown champions, folk in the halls, and whether both (else either).</summary>
    public int Colonists { get; init; }
    public int Folk { get; init; }
    public bool All { get; init; }
    /// <summary>Its holder must bear a crown relic (the Sovereign).</summary>
    public bool Crown { get; init; }
    public string NameIn(int race) => (uint)race < (uint)Names.Length && Names[race] is { } s ? s : Name;
    public string DutyIn(int race) => (uint)race < (uint)Duties.Length && Duties[race] is { } s ? s : Duty;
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
    public const int SeatCount = 8;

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
        public readonly int[] Holder = Enumerable.Repeat(-1, SeatCount).ToArray();
        public readonly long[] Since = new long[SeatCount];
        /// <summary>Foes its champions struck down (what a Warden's petition counts).</summary>
        public int Felled;

        // The seats' duties (snapshot 74).
        /// <summary>The Steward's ledger: the day each tally was taken (by day number), oldest first, and the stores then (by item index).</summary>
        public readonly List<int> LedgerDays = new();
        public readonly List<int[]> Ledger = new();
        /// <summary>The Warden's militia (colonist ids, in the order named), those the muster drafted, whether it is out, and
        /// whether it called the levy.</summary>
        public readonly List<int> Militia = new();
        public readonly List<int> Mustered = new();
        public bool Mustering, MusterLevy;
        /// <summary>The chronicle entry the Loremaster commissioned the next work of (-1: none).</summary>
        public int Commission = -1;
        /// <summary>Envoys (by id) the Envoy has haggled with: once an envoy.</summary>
        public readonly List<int> Haggled = new();
        /// <summary>The Hearthkeeper's folk limit (0: none).</summary>
        public int FolkLimit;
        /// <summary>The Marshal called the colony to arms (snapshot 78).</summary>
        public bool Called;
        /// <summary>The holders found (not saved: see Seated), and the roster they were found in.</summary>
        public readonly Colonist?[] Ref = new Colonist?[SeatCount];
        public readonly int[] RefKey = Enumerable.Repeat(-1, SeatCount).ToArray();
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

    // ---- How well a seat is held -------------------------------------------------------------------------------------

    /// <summary>A colonist's grasp of a seat's skills, 0 (untried) to 1 (legendary in both): the first skill counts double.</summary>
    public static float Skill(Colonist? c, Seat seat)
    {
        if (c == null) return 0;
        var s = Def(seat).Skills;
        return (2f * c.SkillLevel(s[0]) + c.SkillLevel(s[1])) / (3f * SkillBook.MaxLevel);
    }

    /// <summary>How well a seat would be held by one of this skill (0..1) and strength (1, or the petition boost).</summary>
    public static float EffectAt(float skill, float strength) => strength * (Balance.SeatFloor + (Balance.SeatCeil - Balance.SeatFloor) * Math.Clamp(skill, 0, 1));

    /// <summary>
    /// How well a seat is held: 0 empty, else from <see cref="Balance.SeatFloor"/> (an untried holder) to
    /// <see cref="Balance.SeatCeil"/> (legendary in its skills), times <see cref="Balance.PetitionBoost"/> once the holder's
    /// petition was granted. The seat's gift and its duty scale with it. Read from the holder's skills as they are now.
    /// </summary>
    public float Effect(ColonySim sim, int faction, Seat seat)
    {
        var c = Seated(sim, faction, seat);
        if (c == null) return 0;
        if (Def(seat).Crown && !BearsCrown(sim, c)) return 0; // a Sovereign without a crown rules nothing
        float e = EffectAt(Skill(c, seat), Honoured(c.Id) ? Balance.PetitionBoost : 1);
        if (!Courted(sim, faction, seat)) e *= Balance.CourtlessSeat;
        if (seat != Seat.Sovereign && Holder(faction, Seat.Sovereign) >= 0) e *= 1 + Balance.SovereignSeats * Decree(sim, faction);
        return e;
    }

    /// <summary>Whether a seat's holder has a court of their seat grand enough (<see cref="Balance.CourtSeatGrandeur"/>; tests may waive it).</summary>
    public bool Courted(ColonySim sim, int faction, Seat seat) => Ungated || sim.Courts.GrandeurFor(faction, Role.Of(seat)) >= Balance.CourtSeatGrandeur;

    /// <summary>The Sovereign's decree: their effectiveness (0 with none seated, or none crowned, or no court).</summary>
    public float Decree(ColonySim sim, int faction)
    {
        var c = Seated(sim, faction, Seat.Sovereign);
        if (c == null || !BearsCrown(sim, c)) return 0;
        float e = EffectAt(Skill(c, Seat.Sovereign), Honoured(c.Id) ? Balance.PetitionBoost : 1);
        return Courted(sim, faction, Seat.Sovereign) ? e : e * Balance.CourtlessSeat;
    }

    /// <summary>Whether a colonist bears a crown relic.</summary>
    public static bool BearsCrown(ColonySim sim, Colonist c)
    {
        foreach (var r in sim.Relics.All)
            if (r.Place == Relics.RelicPlace.Bearer && r.Holder == c.Id && r.Def.Kind == Relics.RelicKind.Crown) return true;
        return false;
    }

    /// <summary>Tests and the demo: seats open whatever the colony's size and are held fully without a court.</summary>
    internal bool Ungated;

    /// <summary>Null if a seat can be filled now (the colony is big enough: its champions, its folk), else what it still needs.</summary>
    public string? Closed(ColonySim sim, int faction, Seat seat)
    {
        if (Ungated || sim.DevMode || Holder(faction, seat) >= 0) return null; // a seat already held stays held
        var def = Def(seat);
        int champions = Nobility.Champions(sim, faction), folk = (uint)faction < (uint)sim.Factions.Count ? sim.Factions[faction].Folk.Total : 0;
        bool c = champions >= def.Colonists, f = folk >= def.Folk;
        bool open = def.All ? c && f : def.Colonists <= 0 && def.Folk <= 0 || def.Colonists > 0 && c || def.Folk > 0 && f;
        if (open) return null;
        var asks = new List<string>();
        if (def.Colonists > 0 && !c) asks.Add($"{def.Colonists} champions ({champions} now)");
        if (def.Folk > 0 && !f) asks.Add($"{def.Folk} folk in the halls ({folk} now)");
        return $"Opens with {string.Join(def.All ? " and " : " or ", asks)}";
    }

    /// <summary>A seat's opening in words ("from the start", "at 12 champions", "at 50 champions and 1000 folk").</summary>
    public static string Opens(Seat seat)
    {
        var def = Def(seat);
        if (def.Colonists <= 0 && def.Folk <= 0) return "from the founding";
        var parts = new List<string>();
        if (def.Colonists > 0) parts.Add($"{def.Colonists} champions");
        if (def.Folk > 0) parts.Add($"{def.Folk} folk");
        return "at " + string.Join(def.All ? " and " : " or ", parts) + (def.Crown ? ", with a crown relic" : "");
    }

    /// <summary>The stage of the colony's growth a seat opens at: 0 the founding, 1 a growing colony, 2 a great one.</summary>
    public static int Stage(Seat seat) => Def(seat) switch { { Colonists: <= 0, Folk: <= 0 } => 0, { Colonists: < 40, Folk: < 1000 } => 1, _ => 2 };

    /// <summary>The colonist in a seat, found by id and kept until the roster changes (gifts are read in hot paths).</summary>
    private Colonist? Seated(ColonySim sim, int faction, Seat seat)
    {
        var k = Of(faction);
        if (k == null) return null;
        int i = (int)seat, id = k.Holder[i];
        if (id < 0) return null;
        if (k.RefKey[i] != sim.Roster || k.Ref[i]?.Id != id)
        {
            k.Ref[i] = sim.Colonists.FirstOrDefault(c => c.Id == id);
            k.RefKey[i] = sim.Roster;
        }
        return k.Ref[i];
    }

    // ---- What the seats give -----------------------------------------------------------------------------------------

    /// <summary>The Steward: champions' work goes faster.</summary>
    public float WorkRate(ColonySim sim, int faction) => 1 + Balance.StewardWork * Effect(sim, faction, Seat.Steward);
    /// <summary>The Warden: champions strike harder.</summary>
    public float StrikeRate(ColonySim sim, int faction) => 1 + Balance.WardenStrike * Effect(sim, faction, Seat.Warden);
    /// <summary>The Loremaster: tomes, songs, paintings and interviews take less time (a factor on their ticks).</summary>
    public float LoreTime(ColonySim sim, int faction) => 1 / (1 + Balance.LoremasterLore * Effect(sim, faction, Seat.Loremaster));
    /// <summary>The Envoy: every people thinks better of the colony.</summary>
    public int Opinion(ColonySim sim, int faction) => (int)MathF.Round(Balance.EnvoyOpinion * Effect(sim, faction, Seat.Envoy));
    /// <summary>The Hearthkeeper: more folk come down the road to the halls.</summary>
    public float FolkRate(ColonySim sim, int faction) => 1 + Balance.HearthFolk * Effect(sim, faction, Seat.Hearthkeeper);
    /// <summary>The Guildmaster: guild crews finish batches faster.</summary>
    public float GuildRate(ColonySim sim, int faction) => 1 + Balance.GuildmasterWork * Effect(sim, faction, Seat.Guildmaster);
    /// <summary>The Marshal: the levies strike harder.</summary>
    public float LevyRate(ColonySim sim, int faction) => 1 + Balance.MarshalLevy * Effect(sim, faction, Seat.Marshal);

    /// <summary>A seat's gift in words, at an effect (<see cref="Effect"/>: 1 an ordinary holder).</summary>
    public static string Effects(Seat seat, float strength) => seat switch
    {
        Seat.Steward => $"champions work {Balance.StewardWork * strength * 100:0}% faster",
        Seat.Warden => $"champions strike {Balance.WardenStrike * strength * 100:0}% harder",
        Seat.Loremaster => $"tomes, songs, paintings and interviews {Balance.LoremasterLore * strength * 100:0}% faster",
        Seat.Envoy => $"every people's opinion of the colony +{MathF.Round(Balance.EnvoyOpinion * strength):0}",
        Seat.Guildmaster => $"guild crews work {Balance.GuildmasterWork * strength * 100:0}% faster",
        Seat.Marshal => $"the levies strike {Balance.MarshalLevy * strength * 100:0}% harder",
        Seat.Sovereign => $"every other seat gives {Balance.SovereignSeats * strength * 100:0}% more, noble spheres {MathF.Round(Balance.SovereignReach * strength):0} tiles wider",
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
        if (Closed(sim, faction, seat) is { } closed) return $"the seat of {name} is not open yet: {char.ToLowerInvariant(closed[0])}{closed[1..]}";
        if (Def(seat).Crown && !BearsCrown(sim, c) && !Ungated && !sim.DevMode) return $"{c.Name} bears no crown: the {name} must bear a crown relic";
        for (int i = 0; i < SeatCount; i++) if (k.Holder[i] == colonist) k.Holder[i] = -1;
        sim.Nobility.Vacate(sim, faction, colonist); // one title at a time: a noble who takes a seat leaves their title
        k.Holder[(int)seat] = colonist;
        k.Since[(int)seat] = sim.Tick;
        Version++;
        string court = Courted(sim, faction, seat) ? "" : " (give the seat a court to hold it fully)";
        sim.Announce($"{c.Name} takes the seat of {name} of {f.Name}: {Effects(seat, Effect(sim, faction, seat))}{court}", faction, EventKind.Good, c.Id, c.Position);
        return null;
    }

    /// <summary>Empties a seat quietly (its holder took a title instead).</summary>
    internal void Vacate(ColonySim sim, int faction, Seat seat)
    {
        var k = Of(faction);
        if (k == null || k.Holder[(int)seat] < 0) return;
        k.Holder[(int)seat] = -1;
        Version++;
    }

    /// <summary>A champion died: their seat stands empty (its court waits for it) until the player seats another. Nobody takes
    /// it by themselves: the user's call, seats are filled by hand.</summary>
    internal void Died(ColonySim sim, Colonist c)
    {
        _petitions.RemoveAll(p => p.Colonist == c.Id);
        var k = Of(c.Faction);
        if (k == null) return;
        if (k.Militia.Remove(c.Id)) Version++;
        k.Mustered.Remove(c.Id);
        for (int i = 0; i < SeatCount; i++)
        {
            if (k.Holder[i] != c.Id) continue;
            k.Holder[i] = -1;
            Version++;
            string name = Def((Seat)i).NameIn(sim.Factions[c.Faction].Race);
            string court = sim.Courts.NameFor(sim, c.Faction, Role.Of((Seat)i)) is { } room ? $"; {room} waits for the next" : "";
            sim.Announce($"The seat of {name} stands empty: {c.Name} is dead{court}. Seat another in the Council window", c.Faction, EventKind.Bad);
        }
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
            if (PetitionOf(id) == null && sim.Tick - k.Since[i] >= Balance.PetitionDelayDays * Balance.Day) Ask(sim, faction, (Seat)i, c);
        }
        for (int i = _petitions.Count - 1; i >= 0; i--)
        {
            var p = _petitions[i];
            if (p.Faction != faction || !p.Open) continue;
            if (Lapsed(sim, p)) { _petitions.RemoveAt(i); Version++; continue; } // what it named is gone: they will ask again
            if (Progress(sim, p) >= p.Target) Grant(sim, p);
        }
        TakeTally(sim, faction, k); // the Steward's ledger
        if (Seated(sim, faction, Seat.Sovereign) is { } sovereign && Locked(sim, faction, Seat.Sovereign) == null) sovereign.Learn(sim, Def(Seat.Sovereign).Skills[0], Balance.XpHoldCourt); // a day holding court
        if (k.Haggled.Count > 0 && k.Haggled.RemoveAll(id => !sim.Civs.Diplomacy.Envoys.Any(e => e.Id == id)) > 0) Version++; // envoys gone home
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
        [PetitionKind.Workshop, PetitionKind.Monument, PetitionKind.Way],
        [PetitionKind.Felled, PetitionKind.Prison, PetitionKind.Way],
        [PetitionKind.Relic, PetitionKind.Monument, PetitionKind.Way],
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

    // ---- The duties: what a held seat unlocks -------------------------------------------------------------------------

    /// <summary>Null when a seat's duty can be used (its seat is held), else why not.</summary>
    public string? Locked(ColonySim sim, int faction, Seat seat)
    {
        var c = Seated(sim, faction, seat);
        if (c == null) return Capital(Def(seat).Locked);
        string name = Def(seat).NameIn((uint)faction < (uint)sim.Factions.Count ? sim.Factions[faction].Race : 0);
        if (Def(seat).Crown && !BearsCrown(sim, c) && !Ungated) return $"{c.Name} bears no crown: the {name} rules only with a crown relic";
        if (!Courted(sim, faction, seat))
        {
            int g = sim.Courts.GrandeurFor(faction, Role.Of(seat));
            return g < 0 ? $"The {name} holds no court: give the seat a court (zone one, then give it in the Council window)"
                : $"The {name}'s court is too poor to hold court in: grandeur {g} of {Balance.CourtSeatGrandeur}";
        }
        return null;
    }

    // The Guildmaster's charters beyond the spheres.

    /// <summary>How many workshops may be chartered beyond any monument's sphere (0 without a Guildmaster at work).</summary>
    public int ChartersBeyond(ColonySim sim, int faction)
    {
        if (Locked(sim, faction, Seat.Guildmaster) != null) return 0;
        float e = Effect(sim, faction, Seat.Guildmaster);
        return Balance.GuildmasterCharters + (int)MathF.Round((Balance.GuildmasterChartersMax - Balance.GuildmasterCharters) * Math.Min(1, Reach(e)));
    }

    /// <summary>A guild was chartered beyond the spheres: the Guildmaster's real work.</summary>
    internal void CharteredBeyond(ColonySim sim, int faction)
    {
        if (Seated(sim, faction, Seat.Guildmaster) is { } gm) gm.Learn(sim, Def(Seat.Guildmaster).Skills[0], Balance.XpCallToArms);
    }

    // The Marshal's call to arms.

    /// <summary>Whether the Marshal has called the colony to arms (the militia drafted and the levy out, at a word).</summary>
    public bool CalledToArms(int faction) => Of(faction)?.Called ?? false;

    /// <summary>Calls the colony to arms (the militia drafted, the levy called) or stands it down. Null when done, else why not.</summary>
    public string? CallToArms(ColonySim sim, int faction, bool on)
    {
        if ((uint)faction >= (uint)sim.Factions.Count || sim.Factions[faction].IsCiv) return "Only a colony is called to arms";
        if (Locked(sim, faction, Seat.Marshal) is { } why) return why;
        var k = Ensure(faction);
        if (on == k.Called) return on ? "The colony is under arms already" : "The colony is not under arms";
        var f = sim.Factions[faction];
        var marshal = Seated(sim, faction, Seat.Marshal)!;
        if (on)
        {
            int drafted = 0;
            foreach (int id in k.Militia)
            {
                var c = sim.Colonists.FirstOrDefault(x => x.Id == id);
                if (c == null || !CanSit(c, faction) || c.Drafted) continue;
                c.SetDrafted(sim, true);
                k.Mustered.Add(id);
                drafted++;
            }
            int levies = f.Folk.Districts.Count > 0 && !f.Folk.LevyCalled ? f.Folk.CallLevy(true) : 0;
            k.MusterLevy |= levies > 0;
            k.Called = true;
            marshal.Learn(sim, Def(Seat.Marshal).Skills[0], Balance.XpCallToArms);
            sim.Announce($"{marshal.Name}, {Def(Seat.Marshal).NameIn(f.Race)}, calls {f.Name} to arms: {drafted} of the militia drafted{(levies > 0 ? $", {levies} of the levy called" : "")}",
                faction, EventKind.Raid, marshal.Id, marshal.Position);
        }
        else
        {
            k.Called = false;
            if (!k.Mustering) StandDown(sim, faction, k);
        }
        Version++;
        return null;
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>A holder's effect as a share of the way from untried to legendary (0..1; an honoured holder may pass 1).</summary>
    private static float Reach(float effect) => Math.Max(0, (effect - Balance.SeatFloor) / (Balance.SeatCeil - Balance.SeatFloor));

    // The Steward's ledger.

    /// <summary>The days the ledger has a tally of (day numbers, oldest first).</summary>
    public IReadOnlyList<int> LedgerDays(int faction) => Of(faction)?.LedgerDays ?? (IReadOnlyList<int>)Array.Empty<int>();

    /// <summary>A tally from the ledger: <paramref name="back"/> 0 the latest, 1 the one before... (null: none so far back).
    /// Units of each item (by index) in the colony's stores that day.</summary>
    public int[]? Tally(int faction, int back)
    {
        var k = Of(faction);
        if (k == null || back < 0 || back >= k.Ledger.Count) return null;
        return k.Ledger[k.Ledger.Count - 1 - back];
    }

    /// <summary>How many days of tallies the Steward shows: more the better they keep it (none without a Steward).</summary>
    public int LedgerShown(ColonySim sim, int faction)
    {
        float e = Effect(sim, faction, Seat.Steward);
        if (e <= 0) return 0;
        return Math.Min(Balance.LedgerKeep, Balance.LedgerShownMin + (int)MathF.Round((Balance.LedgerKeep - Balance.LedgerShownMin) * Math.Min(1, Reach(e))));
    }

    /// <summary>The day's tally, while a Steward sits: the stores counted into the ledger. Counting goods that moved since
    /// the last tally is the Steward's real work (it teaches bartering, by how many moved); a still store teaches nothing.</summary>
    private void TakeTally(ColonySim sim, int faction, Sitting k)
    {
        var steward = Seated(sim, faction, Seat.Steward);
        if (steward == null) return;
        var now = Trade.Trades.Stores(sim, faction);
        if (k.Ledger.Count > 0)
        {
            var last = k.Ledger[^1];
            int moved = 0;
            for (int i = 0; i < now.Length; i++) if (now[i] != (i < last.Length ? last[i] : 0)) moved++;
            if (moved > 0) steward.Learn(sim, Def(Seat.Steward).Skills[0], Math.Min(Balance.XpLedgerMax, moved * Balance.XpLedgerGood));
        }
        k.LedgerDays.Add((int)(sim.Tick / Balance.Day));
        k.Ledger.Add(now);
        while (k.Ledger.Count > Balance.LedgerKeep) { k.Ledger.RemoveAt(0); k.LedgerDays.RemoveAt(0); }
        Version++;
    }

    // The Warden's muster.

    /// <summary>The champions named to the militia (ids, in the order named).</summary>
    public IReadOnlyList<int> Militia(int faction) => Of(faction)?.Militia ?? (IReadOnlyList<int>)Array.Empty<int>();
    public bool InMilitia(int faction, int colonist) => Of(faction)?.Militia.Contains(colonist) ?? false;
    /// <summary>Whether the muster is out (the militia drafted against a war band).</summary>
    public bool Mustering(int faction) => Of(faction)?.Mustering ?? false;

    /// <summary>How long before a war band arrives the Warden musters (ticks; 0 without a Warden).</summary>
    public long MusterLead(ColonySim sim, int faction) => (long)(Balance.MusterLeadHours * Effect(sim, faction, Seat.Warden) * Balance.Day / 24);

    /// <summary>Names a champion to the militia or takes them off it. Null when done, else why not.</summary>
    public string? SetMilitia(ColonySim sim, int faction, int colonist, bool on)
    {
        if ((uint)faction >= (uint)sim.Factions.Count || sim.Factions[faction].IsCiv) return "Only a colony keeps a militia";
        if (Locked(sim, faction, Seat.Warden) is { } why) return why;
        var k = Ensure(faction);
        if (!on)
        {
            if (!k.Militia.Remove(colonist)) return "They are not in the militia";
            Version++;
            return null;
        }
        var c = sim.Colonists.FirstOrDefault(x => x.Id == colonist);
        if (c == null) return "No such colonist";
        if (!CanSit(c, faction)) return $"{c.Name} cannot serve in the militia: only the colony's grown, free champions";
        if (k.Militia.Contains(colonist)) return $"{c.Name} is already in the militia";
        k.Militia.Add(colonist);
        Version++;
        return null;
    }

    /// <summary>The war band coming against a colony that the muster answers: one at its gates, or one marching that will
    /// be there within <paramref name="lead"/> ticks (null: none).</summary>
    private static Civs.WarBand? Threat(ColonySim sim, int faction, long lead)
    {
        foreach (var b in sim.Civs.Wars.Bands)
        {
            if (b.Colony != faction) continue;
            if (b.Leg == Civs.BandLeg.Raiding || b.Leg == Civs.BandLeg.Marching && b.Until - sim.Tick <= lead) return b;
        }
        return null;
    }

    /// <summary>
    /// Every <see cref="Balance.MusterCheck"/> ticks: a colony whose Warden sees a war band coming within its lead drafts its
    /// militia and calls the levy (the muster: a real call to arms teaches the Warden leadership); once no band is marching
    /// on it or at its gates, those the muster drafted stand down and a levy it called goes home.
    /// </summary>
    internal void Tick(ColonySim sim)
    {
        if (sim.Tick % Balance.MusterCheck != 0 || !sim.Civs.Wars.Any && !_sittings.Exists(s => s.Mustering)) return;
        for (int f = 0; f < _sittings.Count && f < sim.Factions.Count; f++)
        {
            var k = _sittings[f];
            if (sim.Factions[f].IsCiv) continue;
            if (k.Mustering)
            {
                if (Threat(sim, f, long.MaxValue) == null) { if (k.Called) { k.Mustering = false; Version++; } else StandDown(sim, f, k); } // called to arms: they stay out
                continue;
            }
            if (k.Militia.Count == 0) continue;
            var warden = Seated(sim, f, Seat.Warden);
            if (warden == null || Threat(sim, f, MusterLead(sim, f)) is not { } band) continue;
            Muster(sim, f, k, warden, band);
        }
    }

    private void Muster(ColonySim sim, int faction, Sitting k, Colonist warden, Civs.WarBand band)
    {
        int drafted = 0;
        foreach (int id in k.Militia)
        {
            var c = sim.Colonists.FirstOrDefault(x => x.Id == id);
            if (c == null || !CanSit(c, faction) || c.Drafted) continue;
            c.SetDrafted(sim, true);
            k.Mustered.Add(id);
            drafted++;
        }
        var folk = sim.Factions[faction].Folk;
        int levies = 0;
        if (folk.Districts.Count > 0 && !folk.LevyCalled)
        {
            levies = folk.CallLevy(true);
            k.MusterLevy = true;
        }
        k.Mustering = true;
        Version++;
        warden.Learn(sim, Def(Seat.Warden).Skills[0], Balance.XpMuster);
        var f = sim.Factions[faction];
        string civ = (uint)band.Civ < (uint)sim.Civs.All.Count ? sim.Civs.All[band.Civ].Name : "the foe";
        string levy = levies > 0 ? $" and calls {levies} of the levy" : "";
        sim.Announce($"{warden.Name}, {Def(Seat.Warden).NameIn(f.Race)}, sounds the muster against the war band of {civ}: {drafted} of the militia drafted{levy}",
            faction, EventKind.Raid, warden.Id, warden.Position);
    }

    private void StandDown(ColonySim sim, int faction, Sitting k)
    {
        int n = 0;
        foreach (int id in k.Mustered)
        {
            var c = sim.Colonists.FirstOrDefault(x => x.Id == id);
            if (c == null || !c.Drafted) continue;
            c.SetDrafted(sim, false);
            n++;
        }
        if (k.MusterLevy) sim.Factions[faction].Folk.CallLevy(false);
        k.Mustered.Clear();
        k.Mustering = k.MusterLevy = false;
        Version++;
        sim.Announce($"No war band comes on: the muster stands down ({n} of the militia back to work)", faction, EventKind.News);
    }

    // The Loremaster's commissions.

    /// <summary>The chronicle entry the Loremaster commissioned the next work of (-1: none).</summary>
    public int Commissioned(int faction) => Of(faction)?.Commission ?? -1;

    /// <summary>Commissions the colony's next work of a moment of its chronicle (an entry id; -1 withdraws it). Null when
    /// done, else why not.</summary>
    public string? Commission(ColonySim sim, int faction, int entry)
    {
        if ((uint)faction >= (uint)sim.Factions.Count || sim.Factions[faction].IsCiv) return "Only a colony commissions works";
        if (Locked(sim, faction, Seat.Loremaster) is { } why) return why;
        var k = Ensure(faction);
        if (entry < 0)
        {
            if (k.Commission < 0) return "Nothing is commissioned";
            k.Commission = -1;
            Version++;
            return null;
        }
        var e = sim.Chronicle.All.FirstOrDefault(x => x.Id == entry);
        if (e == null || e.Faction != faction) return "No such moment in the colony's chronicle";
        if (sim.Works.About(faction, entry).Any()) return "That moment is already told in a work";
        if (e.Weight < MinWorkWeight()) return "That moment is too slight for any work";
        k.Commission = entry;
        Version++;
        return null;
    }

    /// <summary>The slightest moment any kind of work tells of.</summary>
    private static int MinWorkWeight()
    {
        int min = 3;
        foreach (var kind in Catalog.Cultures) if (kind.Works is { } w) min = Math.Min(min, w.MinWeight);
        return min;
    }

    /// <summary>A work was set down: if it tells of the commissioned moment, the commission is met (teaching the Loremaster).</summary>
    internal void WorkMade(ColonySim sim, int faction, int entry)
    {
        var k = Of(faction);
        if (k == null || k.Commission < 0 || k.Commission != entry) return;
        k.Commission = -1;
        Version++;
        if (Seated(sim, faction, Seat.Loremaster) is { } lm) lm.Learn(sim, Def(Seat.Loremaster).Skills[0], Balance.XpCommission);
    }

    // The Envoy's haggling and treating.

    /// <summary>Whether the Envoy has haggled with an envoy (once each).</summary>
    public bool HaggledWith(int faction, int envoy) => Of(faction)?.Haggled.Contains(envoy) ?? false;

    /// <summary>The Envoy's side of a haggle (<see cref="Civs.Diplomacy.Haggle"/>): whether it was won and the share taken
    /// off, or why it cannot be tried. Haggling with a real envoy teaches the Envoy diplomacy, won or lost.</summary>
    internal (bool Won, float Cut, string? Why) Haggle(ColonySim sim, int faction, int envoy)
    {
        if (Locked(sim, faction, Seat.Envoy) is { } why) return (false, 0, why);
        var k = Ensure(faction);
        if (k.Haggled.Contains(envoy)) return (false, 0, "You have haggled with this envoy already: pay or refuse");
        var holder = Seated(sim, faction, Seat.Envoy)!;
        k.Haggled.Add(envoy);
        Version++;
        float chance = Balance.HaggleChance + Balance.HaggleChanceSkill * Skill(holder, Seat.Envoy);
        bool won = Procedural.Noise.Hash(envoy, unchecked((int)(sim.Tick / Balance.MusterCheck)), faction, 0x4A661E) < chance;
        holder.Learn(sim, Def(Seat.Envoy).Skills[0], Balance.XpHaggle);
        return (won, won ? Math.Min(Balance.HaggleCutMax, Balance.HaggleCut * Effect(sim, faction, Seat.Envoy)) : 0, null);
    }

    /// <summary>The colony treated with a people (an envoy answered, a pact proposed and made): its Envoy learns diplomacy.</summary>
    internal void Treated(ColonySim sim, int faction)
    {
        if (Seated(sim, faction, Seat.Envoy) is { } holder) holder.Learn(sim, Def(Seat.Envoy).Skills[0], Balance.XpTreat);
    }

    // The Hearthkeeper's folk limit.

    /// <summary>The folk limit set (0: none). It holds only while a Hearthkeeper sits.</summary>
    public int FolkLimit(int faction) => Of(faction)?.FolkLimit ?? 0;

    /// <summary>Sets how many folk the halls take in (0: no limit). Null when done, else why not.</summary>
    public string? SetFolkLimit(ColonySim sim, int faction, int limit)
    {
        if ((uint)faction >= (uint)sim.Factions.Count || sim.Factions[faction].IsCiv) return "Only a colony keeps halls";
        if (Locked(sim, faction, Seat.Hearthkeeper) is { } why) return why;
        Ensure(faction).FolkLimit = Math.Clamp(limit, 0, 1_000_000);
        Version++;
        return null;
    }

    /// <summary>How many more folk the halls take in under the limit (<see cref="int.MaxValue"/>: no limit, or no Hearthkeeper to keep it).</summary>
    public int FolkRoom(ColonySim sim, int faction)
    {
        var k = Of(faction);
        if (k == null || k.FolkLimit <= 0 || Seated(sim, faction, Seat.Hearthkeeper) == null) return int.MaxValue;
        return Math.Max(0, k.FolkLimit - sim.Factions[faction].Folk.Total);
    }

    /// <summary>A band of newcomers came down the road (welcomed, or turned away at the limit): the Hearthkeeper's real work.</summary>
    internal void Welcomed(ColonySim sim, int faction)
    {
        if (Seated(sim, faction, Seat.Hearthkeeper) is { } holder) holder.Learn(sim, Def(Seat.Hearthkeeper).Skills[0], Balance.XpWelcome);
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
        // Their duties at work: two of the militia named, a commission, a folk limit, the ledger's first tally.
        foreach (var c in free.Where(c => SeatOf(faction, c.Id) == null).Take(2)) SetMilitia(sim, faction, c.Id, true);
        if (MinWorkWeight() is var least && sim.Chronicle.Of(faction).Where(e => e.Weight >= least && !sim.Works.About(faction, e.Id).Any())
                .OrderByDescending(e => e.Weight).ThenBy(e => e.Id).FirstOrDefault() is { } moment) Commission(sim, faction, moment.Id);
        SetFolkLimit(sim, faction, (sim.Factions[faction].Folk.Total + 150) / 100 * 100);
        TakeTally(sim, faction, k);
        Version++;
    }

    // ---- Snapshot ----------------------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_sittings.Count);
        foreach (var s in _sittings)
        {
            w.Write((byte)SeatCount); // (snapshot 78: the count; five before)
            for (int i = 0; i < SeatCount; i++) { w.Write(s.Holder[i]); w.Write(s.Since[i]); }
            w.Write(s.Felled);
        }
        w.Write(_petitions.Count);
        foreach (var p in _petitions)
        {
            w.Write(p.Colonist); w.Write(p.Faction); w.Write((byte)p.Seat); w.Write((byte)p.Kind);
            w.Write(p.Arg); w.Write(p.Target); w.Write(p.Asked); w.Write(p.Granted);
        }
        // The seats' duties (snapshot 74).
        foreach (var s in _sittings)
        {
            w.Write(s.Ledger.Count);
            for (int d = 0; d < s.Ledger.Count; d++)
            {
                w.Write(s.LedgerDays[d]);
                var tally = s.Ledger[d];
                int held = 0;
                foreach (int units in tally) if (units != 0) held++;
                w.Write(held);
                for (int i = 0; i < tally.Length; i++) if (tally[i] != 0) { w.Write((ushort)i); w.Write(tally[i]); }
            }
            WriteIds(w, s.Militia);
            WriteIds(w, s.Mustered);
            w.Write(s.Mustering); w.Write(s.MusterLevy);
            w.Write(s.Commission);
            WriteIds(w, s.Haggled);
            w.Write(s.FolkLimit);
            w.Write(s.Called);
        }
    }

    private static void WriteIds(BinaryWriter w, List<int> ids)
    {
        w.Write(ids.Count);
        foreach (int id in ids) w.Write(id);
    }

    private static void ReadIds(BinaryReader r, List<int> ids)
    {
        ids.Clear();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++) ids.Add(r.ReadInt32());
    }

    internal void SnapLoad(BinaryReader r)
    {
        _sittings.Clear();
        _petitions.Clear();
        int n = r.ReadInt32();
        for (int f = 0; f < n; f++)
        {
            var s = new Sitting();
            int seats = Net.SnapIO.Before(78) ? 5 : r.ReadByte();
            for (int i = 0; i < seats; i++) { int holder = r.ReadInt32(); long since = r.ReadInt64(); if (i < SeatCount) { s.Holder[i] = holder; s.Since[i] = since; } }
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
        if (!Net.SnapIO.Before(74))
            foreach (var s in _sittings)
            {
                int days = r.ReadInt32();
                for (int d = 0; d < days; d++)
                {
                    s.LedgerDays.Add(r.ReadInt32());
                    var tally = new int[Items.ItemInfo.TypeCount];
                    int held = r.ReadInt32();
                    for (int j = 0; j < held; j++)
                    {
                        int i = r.ReadUInt16(), units = r.ReadInt32();
                        if (i < tally.Length) tally[i] = units;
                    }
                    s.Ledger.Add(tally);
                }
                ReadIds(r, s.Militia);
                ReadIds(r, s.Mustered);
                s.Mustering = r.ReadBoolean(); s.MusterLevy = r.ReadBoolean();
                s.Commission = r.ReadInt32();
                ReadIds(r, s.Haggled);
                s.FolkLimit = r.ReadInt32();
                if (!Net.SnapIO.Before(78)) s.Called = r.ReadBoolean();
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
            for (int d = 0; d < s.Ledger.Count; d++)
            {
                h = h * 31 + s.LedgerDays[d];
                var tally = s.Ledger[d];
                for (int i = 0; i < tally.Length; i++) if (tally[i] != 0) h = h * 31 + i * 7919L + tally[i];
            }
            foreach (int id in s.Militia) h = h * 31 + id;
            foreach (int id in s.Mustered) h = h * 37 + id;
            foreach (int id in s.Haggled) h = h * 41 + id;
            h = h * 31 + (s.Mustering ? 1 : 0) + (s.MusterLevy ? 2 : 0) + (s.Called ? 4 : 0) + s.Commission * 5L + s.FolkLimit * 11L;
        }
        foreach (var p in _petitions)
            h = h * 31 + p.Colonist * 131L + p.Faction * 17L + (long)p.Seat * 5 + (long)p.Kind * 11 + p.Arg * 3L + p.Target * 7L + p.Asked + p.Granted * 13;
        return h;
    }

    // ---- Data --------------------------------------------------------------------------------------------------------

    private static InvalidDataException Bad(string message) => new($"council.json: {message}");

    private static readonly string[] SeatIds = ["steward", "warden", "loremaster", "envoy", "hearthkeeper", "guildmaster", "marshal", "sovereign"];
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
            var skills = e.GetProperty("skills").EnumerateArray().Select(s =>
            {
                string sid = s.GetString()!;
                var def = Agents.SkillBook.All.FirstOrDefault(d => d.Id == sid) ?? throw Bad($"seat '{id}': unknown skill '{sid}'");
                return def.Index;
            }).ToArray();
            if (skills.Length != 2) throw Bad($"seat '{id}' names two skills (its holder's first and second)");
            var duty = e.GetProperty("duty");
            var duties = new string?[races.Count];
            for (int r = 0; r < races.Count; r++) duties[r] = duty.TryGetProperty(races[r].Id, out var v) ? v.GetString() : null;
            seats[index] = new SeatDef
            {
                Seat = (Seat)index, Id = id, Name = e.GetProperty("name").GetString()!, Names = names, Field = e.GetProperty("field").GetString()!, Ways = ways,
                Skills = skills, Duty = duty.GetProperty("name").GetString()!, Duties = duties, Does = duty.GetProperty("does").GetString()!,
                Locked = duty.GetProperty("locked").GetString()!, Learns = duty.GetProperty("learns").GetString()!,
                Colonists = e.TryGetProperty("opens", out var op) && op.TryGetProperty("colonists", out var oc) ? oc.GetInt32() : 0,
                Folk = op.ValueKind == JsonValueKind.Object && op.TryGetProperty("folk", out var of) ? of.GetInt32() : 0,
                All = op.ValueKind == JsonValueKind.Object && op.TryGetProperty("all", out var oa) && oa.GetBoolean(),
                Crown = e.TryGetProperty("crown", out var cr) && cr.GetBoolean(),
            };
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
