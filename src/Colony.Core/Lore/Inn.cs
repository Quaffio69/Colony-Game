using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.World;

namespace Colony.Core.Lore;

/// <summary>What a performer does on the mead hall's floor. Saved as a byte: only append.</summary>
public enum Art : byte { Song, Dance, Poetry, Story, Comedy, Music }

/// <summary>What brought a traveller to the inn (what it knows best follows). Saved as a byte: only append.</summary>
public enum Purpose : byte { Bard, Scholar, Mercenary, Pilgrim, Merchant, Envoy, Wanderer }

/// <summary>What a traveller knows: the way to a place, word of a people, or a rumour. Saved as a byte: only append.</summary>
public enum TidingKind : byte { Place, People, Rumour }

/// <summary>Something a traveller knows and may tell at the inn: a title, what it says, where (shown on the map when told).</summary>
public sealed class Tiding
{
    /// <summary>What it is about, packed (a colony hears a thing once: <see cref="Inn"/> keeps the keys it has heard).</summary>
    public long Key { get; internal init; }
    public TidingKind Kind { get; internal init; }
    public string Title { get; internal init; } = "";
    public string Text { get; internal init; } = "";
    public TilePos? At { get; internal init; }
    public bool Told { get; internal set; }
}

/// <summary>
/// A traveller at an inn (an open mead hall): a person from a people's site with a name, a purpose, a temper (friendly or
/// cold, social or quiet), how much it is enjoying the inn and what it knows. Friendly, social travellers at an inn they
/// enjoy tell what they know; a bard performs; a wanderer may stay for good.
/// </summary>
public sealed class InnVisitor
{
    public int Id { get; internal init; }
    /// <summary>The colony it visits and the mead hall it stays at.</summary>
    public int Faction { get; internal init; }
    public int Room { get; internal init; }
    public string Name { get; internal init; } = "";
    /// <summary>Its people's name and faction, and the site it comes from.</summary>
    public string From { get; internal init; } = "";
    public int FromFaction { get; internal init; }
    public string Home { get; internal init; } = "";
    public Purpose Purpose { get; internal init; }
    public bool Friendly { get; internal init; }
    public bool Social { get; internal init; }
    /// <summary>How much it enjoys the inn, 0..100 (drink and food, revelry, songs, instruments, the hall's rank).</summary>
    public int Enjoyment { get; internal set; }
    /// <summary>Its last day's meal and drink came from the hall's store (false: there was nothing to serve).</summary>
    public bool Fed { get; internal set; } = true;
    public long Arrived { get; internal init; }
    public long Leaves { get; internal init; }
    /// <summary>A bard's art and gift.</summary>
    public Art Art { get; internal init; }
    public int Gift { get; internal init; }
    public List<Tiding> Knows { get; internal init; } = new();
    public int Told => Knows.Count(t => t.Told);
}

/// <summary>A champion's record as a performer: its shows in all, the last one's tick and hall.</summary>
public readonly record struct ShowRecord(int Shows, long Last, int Room);

/// <summary>
/// The inn (docs/design/culture.md, The Inn): the mead hall (a Commons Dome for aliens, a Bathhouse for the kaijin) as the
/// colony's tavern. Champions with a performer's gift (<see cref="Performs"/>) go there at leisure to sing, dance, recite,
/// tell tales, joke or play the instruments its crates keep (<see cref="Instruments"/>: a horn, a drum, a harp, named per
/// race); the rest come to watch. Shows build the hall's <b>revelry</b>, which cheers the champions living in its sphere,
/// and tales and songs teach their listeners the moments they tell (legends spread). All of that needs no outsiders.
/// <para>Its doors are closed until the colony opens them (<see cref="Commands.SetInnOpen"/>): an open inn draws
/// <b>travellers</b> from the peoples at peace with the colony. They eat and drink from its store, and, friendly, social
/// and enjoying themselves, tell what they know: the way to their people's sites, ruins and sky keeps (revealed on the
/// map), word of the peoples, rumours. Bards add to its revelry; a wanderer may stay for good.</para>
/// Saved (snapshot 68), in the state hash.
/// </summary>
public sealed class Inn
{
    /// <summary>The instrument goods (wind, drum, strings), in that order: one id each, named per race in the tech tree.</summary>
    public static readonly string[] InstrumentIds = ["horn", "drum", "harp"];
    private static ItemType[]? _instruments;
    public static IReadOnlyList<ItemType> Instruments => _instruments ??= InstrumentIds.Select(Catalog.Item).ToArray();

    private readonly SortedSet<int> _open = new();
    private readonly SortedDictionary<int, int> _revelry = new(); // room → 0..100
    private readonly SortedDictionary<int, ShowRecord> _shows = new(); // colonist → its record
    private readonly SortedSet<long> _heard = new(); // faction << 56 | tiding key
    private readonly List<InnVisitor> _visitors = new();
    private int _nextVisitor = 1;

    /// <summary>Bumps when doors open or close, a traveller comes, goes or tells something, or a show is given.</summary>
    public int Version { get; private set; }
    public IReadOnlyList<InnVisitor> Visitors => _visitors;
    public IEnumerable<InnVisitor> VisitorsAt(int room) => _visitors.Where(v => v.Room == room);

    /// <summary>Whether a traveller will tell a historian its people's histories: friendly or talkative ones, and scholars and
    /// bards (whose trade it is), as long as it is fed.</summary>
    public static bool WillTell(InnVisitor v) => v.Fed && (v.Friendly || v.Social || v.Purpose is Purpose.Scholar or Purpose.Bard);

    /// <summary>A historian asked a traveller of its people's past: it is glad to be asked.</summary>
    internal void Asked(InnVisitor v)
    {
        v.Enjoyment = Math.Min(100, v.Enjoyment + Balance.InnAskedEnjoyment);
        Version++;
    }

    // ---- Performers -----------------------------------------------------------------------------------------------

    /// <summary>A champion's art (rolled from its id: a skin of who it is, nothing saved).</summary>
    public static Art ArtOf(int colonist) => (Art)Math.Min(5, (int)(Procedural.Noise.Hash(colonist, 0, 0, 0x1A7) * 6));
    /// <summary>A champion's gift for performing, 0..100 (rolled from its id).</summary>
    public static int GiftOf(int colonist) => Math.Min(100, (int)(Procedural.Noise.Hash(colonist, 1, 0, 0x1A7) * 101));
    /// <summary>The instrument a musician plays (an index into <see cref="Instruments"/>).</summary>
    public static int InstrumentOf(int colonist) => Math.Min(2, (int)(Procedural.Noise.Hash(colonist, 2, 0, 0x1A7) * 3));
    /// <summary>Whether a colonist performs: a grown champion (not folk, a machine or a child) with the gift.</summary>
    public static bool Performs(Colonist c) => !c.IsFolk && !c.IsMachine && !c.IsChild && !c.Dead && GiftOf(c.Id) >= Balance.PerformerGift;

    public ShowRecord ShowsOf(int colonist) => _shows.TryGetValue(colonist, out var r) ? r : new ShowRecord(0, 0, -1);

    /// <summary>The skill an art is practised with (docs/design/skills.md, Performance): tales and jokes are both storytelling.</summary>
    public static int SkillOf(Art a) => a switch
    {
        Art.Song => SkillBook.Singing, Art.Dance => SkillBook.Dancing, Art.Poetry => SkillBook.Poetry, Art.Music => SkillBook.Music, _ => SkillBook.Storytelling,
    };

    /// <summary>How good a performer is at an art (its own by default), 0..100: a share of its gift
    /// (<see cref="Balance.PerformGiftShare"/>%) and <see cref="Balance.PerformPerLevel"/> a level of the art's skill.</summary>
    public static int Skill(Colonist c, Art? art = null) =>
        Math.Clamp(GiftOf(c.Id) * Balance.PerformGiftShare / 100 + c.SkillLevel(SkillOf(art ?? ArtOf(c.Id))) * Balance.PerformPerLevel, 0, 100);

    public static string SkillWord(int skill) => skill switch
    {
        >= 85 => "masterful", >= 70 => "stirring", >= 55 => "fine", >= 40 => "plain", _ => "clumsy",
    };

    /// <summary>What one who practises an art is called ("a storyteller").</summary>
    public static string Artist(Art a) => a switch
    {
        Art.Song => "singer", Art.Dance => "dancer", Art.Poetry => "poet", Art.Story => "storyteller", Art.Comedy => "jester", _ => "musician",
    };

    /// <summary>A purpose in a word ("a mercenary").</summary>
    public static string PurposeWord(Purpose p) => p switch
    {
        Purpose.Bard => "bard", Purpose.Scholar => "scholar", Purpose.Mercenary => "mercenary", Purpose.Pilgrim => "pilgrim",
        Purpose.Merchant => "merchant", Purpose.Envoy => "envoy", _ => "wanderer",
    };

    /// <summary>The champions (and travelling bards) performing at a hall now.</summary>
    public int OnStage(ColonySim sim, int room)
    {
        int n = 0;
        foreach (var c in sim.Colonists)
            if (c.InnRoom == room && c.Leisure == LeisureKind.Perform) n++;
        return n;
    }

    /// <summary>Whether there is a show on at a hall: a champion performing, or a bard staying.</summary>
    public bool ShowOn(ColonySim sim, int room)
    {
        foreach (var v in _visitors) if (v.Room == room && v.Purpose == Purpose.Bard) return true;
        foreach (var c in sim.Colonists)
            if (c.InnRoom == room && c.Performing) return true;
        return false;
    }

    // ---- Instruments ----------------------------------------------------------------------------------------------

    /// <summary>How many of each instrument a hall's crates keep (in <see cref="Instruments"/> order).</summary>
    public static int[] Stored(ColonySim sim, Room room)
    {
        var n = new int[Instruments.Count];
        for (int i = 0; i < n.Length; i++) n[i] = Rooms.Stock(room, PartRole.Input, Instruments[i], sim.Items);
        return n;
    }

    /// <summary>Kinds of instrument a hall keeps.</summary>
    public static int Kinds(ColonySim sim, Room room) => Stored(sim, room).Count(k => k > 0);

    /// <summary>The instruments a mead hall's crates ask for: one of each the colony holds anywhere (kept, never used up).</summary>
    internal static IEnumerable<ItemType> Wanted(ColonySim sim)
    {
        foreach (var t in Instruments)
            if (sim.Items.UnitsOf(t) > 0) yield return t;
    }

    // ---- Revelry --------------------------------------------------------------------------------------------------

    /// <summary>A hall's revelry, 0..100.</summary>
    public int Revelry(int room) => _revelry.TryGetValue(room, out int r) ? r : 0;

    private void AddRevelry(int room, int n) => _revelry[room] = Math.Clamp(Revelry(room) + n, 0, 100);

    /// <summary>A champion's mood from the revelry of the best mead hall whose sphere holds its home (or it, if homeless).</summary>
    public float Mood(ColonySim sim, Colonist c)
    {
        if ((uint)c.Faction >= (uint)sim.Factions.Count || _revelry.Count == 0) return 0;
        int best = 0;
        (TilePos, TilePos)? home = null;
        foreach (var s in sim.Factions[c.Faction].Folk.Sites)
        {
            if (!s.Room.Type.IsMeadHall || !s.Built || s.Room.Faction != c.Faction || Revelry(s.Room.Id) is not (> 0 and var r) || r <= best) continue;
            home ??= c.Home?.Room is { } h ? Folk.Box(h) : (c.Position, c.Position);
            if (s.Room.Great || Culture.InReach(Folk.Box(s.Room), home.Value, s.Reach)) best = r;
        }
        return Balance.RevelryMood * best / 100f;
    }

    /// <summary>A festival held at a mead hall: its instruments are played and its revelry leaps. Returns what the news adds
    /// ("" with no instrument to play).</summary>
    internal string Festival(ColonySim sim, Room room)
    {
        var stored = Stored(sim, room);
        int kinds = stored.Count(k => k > 0);
        AddRevelry(room.Id, Balance.FestivalRevelry + kinds * Balance.InstrumentFestivalRevelry);
        Version++;
        if (kinds == 0) return "";
        int race = sim.Factions[room.Faction].Race;
        var names = Enumerable.Range(0, stored.Length).Where(i => stored[i] > 0).Select(i => Instruments[i].Def.NameIn(race).ToLowerInvariant()).ToList();
        return $"The {Works.Join(names)} {(kinds == 1 ? "plays" : "play")} into the night.";
    }

    // ---- A show ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// A champion takes the floor at a mead hall: its show is counted (practice), the hall's revelry rises, and a tale or a
    /// song from the hall's songbook teaches those watching the moment it tells. A musician whose instrument the hall
    /// doesn't keep sings instead. Returns what it is doing, as said of it ("playing the anvil drum at the Mead Hall").
    /// </summary>
    internal string Perform(ColonySim sim, Colonist c, Room room)
    {
        int race = (uint)c.Faction < (uint)sim.Factions.Count ? sim.Factions[c.Faction].Race : 0;
        var art = ArtOf(c.Id);
        ItemType? instrument = null;
        if (art == Art.Music)
        {
            var t = Instruments[InstrumentOf(c.Id)];
            if (Rooms.Stock(room, PartRole.Input, t, sim.Items) > 0) instrument = t;
            else art = Art.Song;
        }
        int skill = Skill(c, art);
        var rec = ShowsOf(c.Id);
        Practised(sim, c, room, art);
        _shows[c.Id] = new ShowRecord(rec.Shows + 1, sim.Tick, room.Id);
        AddRevelry(room.Id, Balance.ShowRevelry + skill / Balance.ShowRevelrySkill);
        Version++;
        float roll = Procedural.Noise.Hash(c.Id, unchecked((int)sim.Tick), 3, 0x1A7);
        string hall = room.Name;
        ChronicleEntry? told = null;
        string what;
        switch (art)
        {
            case Art.Song:
            {
                var songs = sim.Works.In(room.Id).Where(w => w.Form == WorkForm.Song).ToList();
                if (songs.Count > 0)
                {
                    var song = songs[Math.Min(songs.Count - 1, (int)(roll * songs.Count))];
                    if (!song.Foreign && (uint)song.Entry < (uint)sim.Chronicle.All.Count) told = sim.Chronicle.All[song.Entry];
                    what = $"singing «{song.Title}» at {hall}";
                }
                else what = $"singing at {hall}";
                break;
            }
            case Art.Story:
            {
                var tales = sim.Chronicle.Memories(c).OrderByDescending(e => e.Weight).ThenBy(e => e.Id).Take(6).ToList();
                if (tales.Count > 0)
                {
                    told = tales[Math.Min(tales.Count - 1, (int)(roll * tales.Count))];
                    what = $"telling the tale of {told.Phrase} at {hall}";
                }
                else what = $"telling tall tales at {hall}";
                break;
            }
            case Art.Dance: what = $"dancing at {hall}"; break;
            case Art.Poetry: what = $"reciting verse at {hall}"; break;
            case Art.Comedy: what = $"telling jokes at {hall}"; break;
            default: what = $"playing the {instrument!.Value.Def.NameIn(race).ToLowerInvariant()} at {hall}"; break;
        }
        if (told != null) // legends spread: those watching now remember the moment too
            foreach (var o in sim.Colonists)
                if (o != c && o.Faction == c.Faction && o.InnRoom == room.Id && o.Leisure == LeisureKind.Revel && !o.IsFolk && !o.IsMachine)
                    sim.Chronicle.Learn(told, o.Id);
        return what;
    }


    /// <summary>A show teaches its art by the crowd that saw it (an empty hall teaches next to nothing: no rehearsing to the
    /// walls), and the hall's keeper learns hospitality from a full house.</summary>
    private void Practised(ColonySim sim, Colonist c, Room room, Art art)
    {
        int crowd = _visitors.Count(v => v.Room == room.Id);
        foreach (var o in sim.Colonists)
            if (o != c && o.InnRoom == room.Id && o.Leisure == LeisureKind.Revel && !o.IsMachine) crowd++;
        float share = Math.Min(1f, crowd / (float)Balance.ShowFullHouse);
        c.Learn(sim, SkillOf(art), Balance.XpShow * Math.Max(0.1f, share));
        if (crowd > 0 && KeeperOf(sim, room) is { } keeper && keeper != c) keeper.Learn(sim, SkillBook.Hospitality, Balance.XpHostShow * share);
    }

    /// <summary>The colonist who keeps a mead hall (its monument keeper), or null.</summary>
    private static Colonist? KeeperOf(ColonySim sim, Room room) =>
        room.Keeper >= 0 && sim.Colonists.FirstOrDefault(k => k.Id == room.Keeper) is { Dead: false } k && k.Faction == room.Faction && !k.IsCaptive ? k : null;
    // ---- The doors ------------------------------------------------------------------------------------------------

    public bool IsOpen(int room) => _open.Contains(room);

    /// <summary>Opens a colony's mead hall to travellers, or closes it (those staying are seen out). Null when done, else why not.</summary>
    public string? SetOpen(ColonySim sim, int faction, Room room, bool open)
    {
        if ((uint)faction >= (uint)sim.Factions.Count || sim.Factions[faction].IsCiv) return "only a colony keeps an inn";
        if (room.Faction != faction) return "that hall is not yours";
        if (!room.Type.IsMeadHall) return "only a mead hall is an inn";
        if (open == IsOpen(room.Id)) return open ? $"{room.Name} is already open to travellers" : $"{room.Name} is already closed to travellers";
        if (open) _open.Add(room.Id);
        else
        {
            _open.Remove(room.Id);
            for (int i = _visitors.Count - 1; i >= 0; i--)
                if (_visitors[i].Room == room.Id) _visitors.RemoveAt(i);
        }
        Version++;
        return null;
    }

    // ---- The day --------------------------------------------------------------------------------------------------

    internal void Tick(ColonySim sim)
    {
        if (sim.Tick % Balance.Day != 0 || sim.Tick == 0) return;
        Forget(sim);
        for (int f = 0; f < sim.Factions.Count; f++)
        {
            if (sim.Factions[f].IsCiv) continue;
            foreach (var s in sim.Factions[f].Folk.Sites)
            {
                if (!s.Room.Type.IsMeadHall || s.Room.Faction != f) continue;
                Day(sim, f, s);
            }
        }
    }

    /// <summary>Halls torn down, taken or no longer mead halls lose their doors, revelry and travellers.</summary>
    private void Forget(ColonySim sim)
    {
        bool Gone(int room, int faction = -1) => sim.Rooms.ById(room) is not { } r || !r.Type.IsMeadHall || faction >= 0 && r.Faction != faction;
        foreach (int id in _open.Where(id => Gone(id)).ToList()) { _open.Remove(id); Version++; }
        foreach (int id in _revelry.Keys.Where(id => Gone(id)).ToList()) _revelry.Remove(id);
        for (int i = _visitors.Count - 1; i >= 0; i--)
            if (Gone(_visitors[i].Room, _visitors[i].Faction)) { _visitors.RemoveAt(i); Version++; }
        foreach (int id in _shows.Keys.Where(id => !sim.Colonists.Any(c => c.Id == id && !c.Dead)).ToList()) _shows.Remove(id);
    }

    private void Day(ColonySim sim, int faction, FolkSite s)
    {
        var room = s.Room;
        int r = Revelry(room.Id);
        r -= (int)MathF.Ceiling(r * Balance.RevelryDecay);
        r += Kinds(sim, room) * Balance.InstrumentRevelry;
        foreach (var v in _visitors) if (v.Room == room.Id && v.Purpose == Purpose.Bard) r += Balance.BardRevelry * (60 + v.Gift) / 100;
        r = Math.Clamp(r, 0, 100);
        if (r > 0) _revelry[room.Id] = r; else _revelry.Remove(room.Id);

        int day = unchecked((int)(sim.Tick / Balance.Day));
        for (int i = 0; i < _visitors.Count; i++)
        {
            var v = _visitors[i];
            if (v.Room != room.Id) continue;
            Stay(sim, room, v, day);
            bool bored = v.Enjoyment < Balance.VisitorBored && sim.Tick >= v.Arrived + Balance.Day;
            if (sim.Tick < v.Leaves && !bored) continue;
            _visitors.RemoveAt(i--);
            Version++;
            Leave(sim, room, v, bored);
        }
        if (!IsOpen(room.Id) || !s.Built) return;
        int max = Balance.InnVisitorsMax + room.MonumentRank / 2;
        float chance = (Balance.InnVisitBase + Balance.InnVisitRevelry * Revelry(room.Id) / 100f + Balance.InnVisitRank * room.MonumentRank) * sim.Ways.SettlerRate(faction);
        if (_visitors.Count(v => v.Room == room.Id) >= max || Procedural.Noise.Hash(day, room.Id, faction, 0x1A70) >= chance) return;
        Arrive(sim, faction, room, day);
    }

    /// <summary>A traveller's day at the inn: it eats and drinks from the store, enjoys itself (or not), and may tell something.</summary>
    private void Stay(ColonySim sim, Room room, InnVisitor v, int day)
    {
        int songs = Math.Min(4, sim.Works.In(room.Id).Count(w => w.Form == WorkForm.Song));
        int target = 15 + Revelry(room.Id) * 40 / 100 + room.MonumentRank * 4 + songs * 2 + Kinds(sim, room) * 3;
        v.Fed = room.Store >= Balance.VisitorFeasts;
        if (v.Fed) Rooms.SpendStore(room, Balance.VisitorFeasts);
        if (KeeperOf(sim, room) is { } host) // a good host: travellers enjoy their stay the more, and each one fed teaches it
        {
            target += host.SkillLevel(SkillBook.Hospitality) * Balance.HostPerLevel;
            if (v.Fed) host.Learn(sim, SkillBook.Hospitality, Balance.XpHost);
        }
        else target -= 30;
        if (!v.Friendly) target = target * 7 / 10;
        target = Math.Clamp(target, 0, 100);
        v.Enjoyment = sim.Tick <= v.Arrived + Balance.Day ? (v.Enjoyment + target) / 2 : v.Enjoyment + (target - v.Enjoyment) / 2;
        float temper = v.Friendly && v.Social ? 1f : v.Friendly || v.Social ? 0.5f : 0.15f;
        if (Procedural.Noise.Hash(day, v.Id, 7, 0x1A71) >= temper * v.Enjoyment / 100f) return;
        if (v.Knows.FirstOrDefault(t => !t.Told && !Heard(v.Faction, t.Key)) is not { } tiding) return;
        Tell(sim, room, v, tiding);
    }

    private bool Heard(int faction, long key) => _heard.Contains((long)faction << 56 | key);

    private void Tell(ColonySim sim, Room room, InnVisitor v, Tiding t)
    {
        t.Told = true;
        _heard.Add((long)v.Faction << 56 | t.Key);
        Version++;
        if (t.At is { } at) sim.Exploration.Reveal(v.Faction, at.X, at.Y, Balance.InnReveal);
        sim.Announce($"Over a cup at {room.Name}, {v.Name} of {v.From} tells of {t.Title}: {t.Text}", v.Faction,
            t.Kind == TidingKind.Rumour ? EventKind.Bad : EventKind.News, at: t.At ?? room.Spot);
    }

    private void Leave(ColonySim sim, Room room, InnVisitor v, bool bored)
    {
        int untold = v.Knows.Count(t => !t.Told && !Heard(v.Faction, t.Key));
        if (v.Purpose == Purpose.Wanderer && v.Friendly && v.Enjoyment >= Balance.WandererJoins && sim.Factions[v.Faction].Housing.FreeBeds > 0
            && sim.ArrivalSpots(1, v.Faction) is [var spot])
        {
            var c = sim.AddColonist(v.Name, spot, Math.Max(0, Catalog.EducationLevels.Count - 3), faction: v.Faction);
            sim.Announce(Voice.Say(sim, "inn_stays", c.Faction, c.Id, ("name", v.Name), ("inn", room.Name)), c, EventKind.Arrival);
            sim.Chronicle.Record(sim, c, ChronicleKind.Arrival, $"The Coming of {v.Name}", $"{v.Name}, a wanderer from {v.Home}, stayed on at {room.Name} and joined {sim.Factions[v.Faction].Name}", 1);
            return;
        }
        string why = bored ? (v.Fed ? ", bored" : ", with nothing to eat or drink") : "";
        string left = untold > 0 ? $", taking {(untold == 1 ? "something" : untold + " things")} they knew untold" : "";
        if (!sim.Quiet) sim.Announce($"{v.Name} of {v.From} has left {room.Name}{why}{left}", v.Faction, EventKind.News, at: room.Spot);
    }

    // ---- Travellers -----------------------------------------------------------------------------------------------

    private void Arrive(ColonySim sim, int faction, Room room, int day)
    {
        var froms = sim.Civs.All.Where(c => !c.Wild && !c.Gone && !sim.Civs.Wars.AtWar(sim, c.Faction, faction)).ToList();
        if (froms.Count == 0) return;
        var civ = froms[Math.Min(froms.Count - 1, (int)(Procedural.Noise.Hash(day, room.Id, faction, 0x1A72) * froms.Count))];
        var sites = civ.Sites.Where(x => !x.Outpost).OrderBy(x => x.Id).ToList();
        var home = sites[Math.Min(sites.Count - 1, (int)(Procedural.Noise.Hash(day, room.Id, faction, 0x1A73) * sites.Count))];
        int id = _nextVisitor++;
        var purpose = (Purpose)Math.Min(6, (int)(Procedural.Noise.Hash(id, day, 1, 0x1A74) * 7));
        float warm = 0.5f + civ.Opinion(sim, faction) / 200f;
        bool friendly = Procedural.Noise.Hash(id, day, 2, 0x1A74) < warm;
        bool social = Procedural.Noise.Hash(id, day, 3, 0x1A74) < 0.55f;
        // A wanderer is named in the colony's tongue (it may stay); the rest in their own people's.
        string name = sim.NameFor(purpose == Purpose.Wanderer ? faction : civ.Faction, unchecked(day * 7919 + id), id + 500);
        var v = new InnVisitor
        {
            Id = id, Faction = faction, Room = room.Id, Name = name, From = civ.Name, FromFaction = civ.Faction, Home = home.Name, Purpose = purpose,
            Friendly = friendly, Social = social, Enjoyment = 40, Arrived = sim.Tick,
            Leaves = sim.Tick + (long)(Balance.VisitorStayDays + (int)(Procedural.Noise.Hash(id, day, 4, 0x1A74) * (Balance.VisitorStayMore + 1))) * Balance.Day,
            Art = (Art)Math.Min(5, (int)(Procedural.Noise.Hash(id, day, 5, 0x1A74) * 6)), Gift = 60 + (int)(Procedural.Noise.Hash(id, day, 6, 0x1A74) * 40),
            Knows = Knowledge(sim, faction, civ, room, purpose, id),
        };
        _visitors.Add(v);
        Version++;
        string temper = $"{(friendly ? "friendly" : "cold")} and {(social ? "talkative" : "quiet")}";
        sim.Announce($"{name}, {G(PurposeWord(purpose))} of {civ.Name} from {home.Name}, has taken a room at {room.Name} ({temper})", faction, EventKind.Arrival, at: room.Spot);
        sim.Ways.Drift(sim, faction, Way.Open); // a colony that welcomes travellers leans toward open gates
    }

    private static string G(string word) => ("aeiou".Contains(word[0]) ? "an " : "a ") + word;

    /// <summary>The way from one place to another, as a compass point ("north-east"; high y is north).</summary>
    public static string Bearing(TilePos from, TilePos to)
    {
        int dx = to.X - from.X, dy = to.Y - from.Y;
        if (Math.Abs(dx) + Math.Abs(dy) < 8) return "close by";
        string ns = dy > Math.Abs(dx) / 2 ? "north" : -dy > Math.Abs(dx) / 2 ? "south" : "";
        string ew = dx > Math.Abs(dy) / 2 ? "east" : -dx > Math.Abs(dy) / 2 ? "west" : "";
        return ns.Length > 0 && ew.Length > 0 ? $"{ns}-{ew}" : ns + ew;
    }

    /// <summary>
    /// What a traveller knows (one to three things the colony hasn't heard): the way to its people's sites, ruins and sky
    /// keeps the colony hasn't seen; word of its people and the others; rumours of relics in the keeps and of peoples
    /// massing for war. Its purpose decides what it knows best: merchants, pilgrims and wanderers places, scholars and
    /// envoys peoples, bards and mercenaries rumours.
    /// </summary>
    private List<Tiding> Knowledge(ColonySim sim, int host, Civilization civ, Room room, Purpose purpose, int id)
    {
        var from = room.Spot;
        var places = new List<Tiding>();
        foreach (var site in civ.Sites.Where(x => !x.Outpost).OrderBy(x => x.Id))
            if (!sim.Exploration.SeenAt(host, site.Center.X, site.Center.Y))
                places.Add(new Tiding { Key = 1L << 48 | (long)civ.Id << 24 | (uint)site.Id, Kind = TidingKind.Place, Title = $"the road to {site.Name}",
                    Text = $"a town of {civ.Name}, {Bearing(from, site.Center)} of here", At = site.Center });
        foreach (var ruin in sim.Civs.Ruins.OrderBy(x => x.Id))
            if (!sim.Exploration.SeenAt(host, ruin.Center.X, ruin.Center.Y))
                places.Add(new Tiding { Key = 3L << 48 | (uint)ruin.Id, Kind = TidingKind.Place, Title = $"the ruins of {ruin.Name}",
                    Text = $"a fallen town, {Bearing(from, ruin.Center)} of here", At = ruin.Center });
        var peoples = new List<Tiding>();
        foreach (var c in new[] { civ }.Concat(sim.Civs.All.Where(x => x != civ && !x.Gone && !x.Wild).OrderBy(x => x.Id)))
        {
            var seat = c.Sites.Where(x => !x.Outpost).OrderBy(x => x.FoundedDay).ThenBy(x => x.Id).FirstOrDefault();
            if (seat == null) continue;
            var wars = sim.Civs.All.Where(o => o != c && !o.Gone && sim.Civs.Wars.AtWar(sim, c.Faction, o.Faction)).Select(o => o.Name).ToList();
            string war = sim.Civs.Wars.AtWar(sim, c.Faction, host) ? "it is at war with you" : wars.Count > 0 ? $"it is at war with {Works.Join(wars)}" : "it is at peace";
            int towns = c.Sites.Count(x => !x.Outpost);
            peoples.Add(new Tiding { Key = 4L << 48 | (uint)c.Id, Kind = TidingKind.People, Title = c == civ ? "their own people" : c.Name,
                Text = $"{c.Name} hold {towns} {(towns == 1 ? "town" : "towns")} and {c.FolkCount(sim)} folk, their seat at {seat.Name}; {war}; they think of you as {Civilization.StanceName(c.Stance(sim, host)).ToLowerInvariant()}",
                At = seat.Center });
        }
        var rumours = new List<Tiding>();
        if (sim.World.Sky is { } sky)
            foreach (var k in sky.Keeps.OrderBy(x => x.Id))
                if (!sim.Exploration.SeenAt(host, k.Center.X, k.Center.Y))
                    rumours.Add(new Tiding { Key = 6L << 48 | (uint)k.Id, Kind = TidingKind.Rumour, Title = $"the keep of {k.Name}",
                        Text = $"they say old treasures lie in a ruined keep on the clouds, {Bearing(from, k.Center)} of here", At = k.Center });
        foreach (var c in sim.Civs.All.Where(x => !x.Gone && !x.Wild).OrderBy(x => x.Id))
        {
            bool war = sim.Civs.Wars.AtWar(sim, c.Faction, host);
            if (!war && c.Stance(sim, host) != CivStance.Hostile) continue;
            var seat = c.Sites.Where(x => !x.Outpost).OrderBy(x => x.Id).FirstOrDefault();
            if (seat == null) continue;
            rumours.Add(new Tiding { Key = 5L << 48 | (uint)c.Id << 16 | (uint)(sim.Tick / Balance.Day / 7 & 0xffff), Kind = TidingKind.Rumour,
                Title = $"{c.Name} at {seat.Name}", Text = war ? $"{c.Name} are gathering warriors at {seat.Name} to come against you" : $"{c.Name} speak ill of you at {seat.Name}, and there is talk of war",
                At = seat.Center });
        }
        var order = purpose switch
        {
            Purpose.Merchant or Purpose.Pilgrim or Purpose.Wanderer => new[] { places, rumours, peoples },
            Purpose.Scholar or Purpose.Envoy => new[] { peoples, places, rumours },
            _ => new[] { rumours, places, peoples },
        };
        int want = 1 + Math.Min(2, (int)(Procedural.Noise.Hash(id, 0, 8, 0x1A74) * 3));
        var known = new List<Tiding>();
        // Each list in turn, its first thing the colony hasn't heard (and no other traveller here brings): the first list twice over.
        for (int pass = 0; known.Count < want && pass < 3; pass++)
            foreach (var list in pass == 0 ? new[] { order[0], order[0], order[1], order[2] } : order)
            {
                if (known.Count >= want) break;
                var t = list.FirstOrDefault(x => !Heard(host, x.Key) && !known.Exists(k => k.Key == x.Key)
                                                 && !_visitors.Exists(v => v.Faction == host && v.Knows.Exists(k => k.Key == x.Key)));
                if (t != null) known.Add(t);
            }
        return known;
    }

    // ---- Dev ------------------------------------------------------------------------------------------------------

    /// <summary>Dev (<c>--inn</c>) and tests: a colony's mead halls opened, merry, their instruments in, a traveller of every
    /// purpose it can find staying, and a few shows given by its performers. Returns what it did.</summary>
    public string StageDemo(ColonySim sim, int faction)
    {
        var halls = sim.Factions[faction].Folk.Sites.Where(s => s.Room.Type.IsMeadHall && s.Room.Faction == faction).ToList();
        if (halls.Count == 0) return "the colony has no mead hall";
        int day = unchecked((int)(sim.Tick / Balance.Day));
        foreach (var s in halls)
        {
            if (!IsOpen(s.Room.Id)) SetOpen(sim, faction, s.Room, true);
            AddRevelry(s.Room.Id, 70);
            for (int k = 0; k < 3; k++) Arrive(sim, faction, s.Room, day + k * 101);
        }
        foreach (var c in sim.Colonists.Where(c => c.Faction == faction && Performs(c)).ToList())
        {
            var rec = ShowsOf(c.Id);
            _shows[c.Id] = new ShowRecord(rec.Shows + 3 + c.Id % 7, sim.Tick, halls[0].Room.Id);
        }
        Version++;
        return $"{halls.Count} hall(s) opened, {_visitors.Count(v => v.Faction == faction)} traveller(s) staying";
    }

    /// <summary>Tests: sets a hall's revelry.</summary>
    internal void SetRevelry(int room, int revelry)
    {
        if (revelry > 0) _revelry[room] = Math.Clamp(revelry, 0, 100); else _revelry.Remove(room);
    }

    /// <summary>Tests: a traveller arrives at an open hall now (as the day's roll would bring one).</summary>
    internal InnVisitor? ArriveNow(ColonySim sim, int faction, Room room, int salt = 0)
    {
        int before = _visitors.Count;
        Arrive(sim, faction, room, unchecked((int)(sim.Tick / Balance.Day)) + salt * 101);
        return _visitors.Count > before ? _visitors[^1] : null;
    }

    // ---- Snapshot and hash ----------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_nextVisitor);
        w.Write(_open.Count);
        foreach (int id in _open) w.Write(id);
        w.Write(_revelry.Count);
        foreach (var (id, r) in _revelry) { w.Write(id); w.Write((byte)r); }
        w.Write(_shows.Count);
        foreach (var (id, s) in _shows) { w.Write(id); w.Write(s.Shows); w.Write(s.Last); w.Write(s.Room); }
        w.Write(_heard.Count);
        foreach (long k in _heard) w.Write(k);
        w.Write(_visitors.Count);
        foreach (var v in _visitors)
        {
            w.Write(v.Id); w.Write(v.Faction); w.Write(v.Room); w.Write(v.Name); w.Write(v.From); w.Write(v.FromFaction); w.Write(v.Home);
            w.Write((byte)v.Purpose); w.Write(v.Friendly); w.Write(v.Social); w.Write((byte)v.Enjoyment); w.Write(v.Fed); w.Write(v.Arrived); w.Write(v.Leaves);
            w.Write((byte)v.Art); w.Write((byte)v.Gift);
            w.Write(v.Knows.Count);
            foreach (var t in v.Knows)
            {
                w.Write(t.Key); w.Write((byte)t.Kind); w.Write(t.Title); w.Write(t.Text); w.Write(t.Told);
                w.Write(t.At.HasValue);
                if (t.At is { } at) Net.SnapIO.Write(w, at);
            }
        }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _open.Clear(); _revelry.Clear(); _shows.Clear(); _heard.Clear(); _visitors.Clear();
        _nextVisitor = r.ReadInt32();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++) _open.Add(r.ReadInt32());
        n = r.ReadInt32();
        for (int i = 0; i < n; i++) { int id = r.ReadInt32(); _revelry[id] = r.ReadByte(); }
        n = r.ReadInt32();
        for (int i = 0; i < n; i++) { int id = r.ReadInt32(); _shows[id] = new ShowRecord(r.ReadInt32(), r.ReadInt64(), r.ReadInt32()); }
        n = r.ReadInt32();
        for (int i = 0; i < n; i++) _heard.Add(r.ReadInt64());
        n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            int id = r.ReadInt32(), faction = r.ReadInt32(), room = r.ReadInt32(); string name = r.ReadString(), from = r.ReadString();
            int fromFaction = r.ReadInt32(); string home = r.ReadString();
            var purpose = (Purpose)r.ReadByte(); bool friendly = r.ReadBoolean(), social = r.ReadBoolean(); int enjoyment = r.ReadByte(); bool fed = r.ReadBoolean();
            long arrived = r.ReadInt64(), leaves = r.ReadInt64(); var art = (Art)r.ReadByte(); int gift = r.ReadByte();
            var knows = new List<Tiding>();
            int nk = r.ReadInt32();
            for (int k = 0; k < nk; k++)
            {
                long key = r.ReadInt64(); var kind = (TidingKind)r.ReadByte(); string title = r.ReadString(), text = r.ReadString(); bool told = r.ReadBoolean();
                TilePos? at = r.ReadBoolean() ? Net.SnapIO.ReadPos(r) : null;
                knows.Add(new Tiding { Key = key, Kind = kind, Title = title, Text = text, Told = told, At = at });
            }
            _visitors.Add(new InnVisitor
            {
                Id = id, Faction = faction, Room = room, Name = name, From = from, FromFaction = fromFaction, Home = home, Purpose = purpose, Friendly = friendly,
                Social = social, Enjoyment = enjoyment, Fed = fed, Arrived = arrived, Leaves = leaves, Art = art, Gift = gift, Knows = knows,
            });
        }
        Version++;
    }

    internal long Hash()
    {
        long h = _nextVisitor * 31L;
        foreach (int id in _open) h = h * 31 + id;
        foreach (var (id, r) in _revelry) h = h * 31 + id * 7L + r;
        foreach (var (id, s) in _shows) h = h * 31 + id * 11L + s.Shows * 13L + s.Last + s.Room;
        foreach (long k in _heard) h = h * 31 + k;
        foreach (var v in _visitors) h = h * 1_000_033 + v.Id * 11L + v.Room + v.Leaves + v.Enjoyment * 7L + v.Told * 3L;
        return h;
    }
}
