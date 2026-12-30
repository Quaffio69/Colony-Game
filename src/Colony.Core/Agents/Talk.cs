using System.Text;
using Colony.Core.Industry;

namespace Colony.Core.Agents;

/// <summary>A line said: by whom, to whom, from which tick (shown for <see cref="Balance.TalkLineTicks"/>), and its
/// <see cref="TalkTone"/> (what the views draw over the heads: a greeting, a quarrel, a joke...).</summary>
public readonly record struct Utterance(long Tick, int Speaker, int Listener, string Text, int Faction, TalkTone Tone = TalkTone.Small);

/// <summary>What a line is, for the little icons over talking heads: from the pool of talk.json it was drawn from
/// (<see cref="Talk.ToneOf"/>).</summary>
public enum TalkTone : byte { Small, Greet, Remark, Favorite, Bond, Quarrel, News, History, Gossip, Complaint, Sympathy, Work, Lore, Joke, Laugh, Groan, Unknown }

/// <summary>
/// Colonists talking, RimWorld/DF style, for character more than consequence:
/// <list type="bullet">
/// <item>In passing: two colonists of a colony within a couple of tiles, the speaker silent for
/// <see cref="Balance.TalkGap"/> and not having spoken to that one for <see cref="Balance.TalkPairGap"/>, trade a word (a
/// greeting or a remark, often a quick reply) without stopping what they do.</item>
/// <item>At leisure: two with nothing to do stop and talk (<see cref="Colonist.StartConversation"/>), a few lines on one
/// topic: small talk, their favourite things (agreeing, shrugging, or quarrelling), the colony's news (<see
/// cref="ColonySim.Events"/>), the history of the peoples about them (sites founded, ruins, wars, how a people regards
/// the colony), gossip about another colonist, complaints and sympathy, their work, their race's lore, jokes.</item>
/// </list>
/// Who talks when and for how long is sim state (decided by hashed rolls on ids and ticks, and saved); the words are not:
/// they come from <see cref="TalkBook"/> in the viewer's words and only feed the log the views draw from (not saved).
/// </summary>
public sealed class Talk
{
    private const int Kept = 400;
    private readonly List<Utterance> _log = new();

    /// <summary>Recent lines, by the tick they are said (a reply may be timed just ahead), oldest first.</summary>
    public IReadOnlyList<Utterance> Log => _log;
    /// <summary>Changes with every line logged.</summary>
    public int Version { get; private set; }

    internal void Say(long tick, int speaker, int listener, string text, int faction, TalkTone tone = TalkTone.Small)
    {
        _log.Add(new Utterance(tick, speaker, listener, text, faction, tone));
        if (_log.Count > Kept) _log.RemoveRange(0, _log.Count - Kept);
        Version++;
    }

    /// <summary>What a colonist is saying at <paramref name="tick"/>, if anything.</summary>
    public Utterance? Saying(int colonist, long tick)
    {
        for (int i = _log.Count - 1; i >= 0; i--)
        {
            var u = _log[i];
            if (u.Tick + Balance.TalkLineTicks * 2 < tick) break; // older still: none (replies are timed at most a line ahead)
            if (u.Speaker == colonist && u.Tick <= tick && tick < u.Tick + Balance.TalkLineTicks) return u;
        }
        return null;
    }

    /// <summary>The last <paramref name="count"/> lines a colonist said or heard up to now, oldest first.</summary>
    public List<Utterance> Recent(int colonist, long tick, int count)
    {
        var found = new List<Utterance>();
        for (int i = _log.Count - 1; i >= 0 && found.Count < count; i--)
            if ((_log[i].Speaker == colonist || _log[i].Listener == colonist) && _log[i].Tick <= tick) found.Add(_log[i]);
        found.Reverse();
        return found;
    }

    /// <summary>
    /// Words in passing: each colonist on its turn (every <see cref="Balance.TalkStride"/> ticks), if it may speak, greets or
    /// remarks to the first colonist of its colony close by it hasn't spoken to lately; two free ones close by start a chat.
    /// </summary>
    internal void Tick(ColonySim sim)
    {
        if (!sim.NeedsEnabled || !sim.LeisureEnabled) return;
        var all = sim.Colonists;
        long tick = sim.Tick;
        for (int i = 0; i < all.Count; i++)
        {
            var a = all[i];
            if ((tick + a.Id) % Balance.TalkStride != 0 || tick - a.LastSpoke < Balance.TalkGap || !a.CanTalk(sim)) continue;
            for (int j = 0; j < all.Count; j++)
            {
                var b = all[j];
                if (b == a || b.Faction != a.Faction) continue;
                var (pa, pb) = (a.Position, b.Position);
                if (Math.Abs(pa.X - pb.X) > 2 || Math.Abs(pa.Y - pb.Y) > 2 || Math.Abs(pa.Z - pb.Z) > 1) continue;
                if (tick - b.LastSpoke < Balance.TalkLineTicks * 2 || !b.CanTalk(sim) || a.TalkedLately(b.Id, tick, Balance.TalkPairGap)) continue;
                float roll = Roll(a, b, tick, 1);
                if (roll < 0.6f && a.FreeToChat(sim) && b.FreeToChat(sim) && !a.TalkedLately(b.Id, tick, Balance.TalkChatPairGap)) a.StartConversation(sim, b);
                else Pass(sim, a, b, tick);
                break;
            }
        }
    }

    private static float Roll(Colonist a, Colonist b, long tick, int salt) => Procedural.Noise.Hash(a.Id, b.Id, unchecked((int)tick) * 7 + salt, 3307);

    private static int RaceOf(ColonySim sim, Colonist c) => (uint)c.Faction < (uint)sim.Factions.Count ? sim.Factions[c.Faction].Race : 0;

    /// <summary>A word in passing, and often a word back.</summary>
    private void Pass(ColonySim sim, Colonist a, Colonist b, long tick)
    {
        bool busy = a.CurrentWork != null;
        bool stranger = !a.TalkedLately(b.Id, tick, Balance.Day);
        float r = Roll(a, b, tick, 2);
        string pool = stranger || r < 0.35f ? "greet" : busy && r < 0.7f ? "remark_busy" : "remark";
        var ctx = new Context(sim, a, b, tick);
        Say(tick, a.Id, b.Id, ctx.Line(pool, a, b, Roll(a, b, tick, 3)), a.Faction, ToneOf(pool));
        long until = tick + Balance.TalkLineTicks;
        if (Roll(a, b, tick, 4) < 0.6f)
        {
            Say(until, b.Id, a.Id, ctx.Line("pass_reply", b, a, Roll(a, b, tick, 5)), a.Faction, ToneOf("pass_reply"));
            until += Balance.TalkLineTicks;
        }
        a.Spoke(b.Id, until);
        b.Spoke(a.Id, until);
        if (a.OpinionOf(b.Id) < 10) { a.Regard(b.Id, 1); b.Regard(a.Id, 1); } // nodding acquaintance
    }

    // ---- Conversations --------------------------------------------------------------------------------------

    private enum Topic { Small, Favorite, News, History, Gossip, Complaint, Work, Lore, Joke, Memory }

    /// <summary>
    /// The lines of a conversation <paramref name="a"/> opens with <paramref name="b"/> (alternating, a few of them), and
    /// what it does to their opinions of each other (applied now). The topic and every pick are hashed rolls; only the words
    /// depend on the viewer.
    /// </summary>
    internal static List<(int Speaker, string Text, TalkTone Tone)> Converse(ColonySim sim, Colonist a, Colonist b)
    {
        long tick = sim.Tick;
        var ctx = new Context(sim, a, b, tick);
        var lines = new List<(int, string, TalkTone)>();
        int salt = 10;
        float R() => Roll(a, b, tick, salt++);
        void L(Colonist who, string pool) => lines.Add((who.Id, ctx.Line(pool, who, who == a ? b : a, R()), ToneOf(pool)));
        a.Learn(sim, SkillBook.Speech, Balance.XpTalk); // (a conversation, not a word in passing: talk is practice)
        b.Learn(sim, SkillBook.Speech, Balance.XpTalk);
        int opinion = a.OpinionOf(b.Id);

        // Weigh the topics that have something to say.
        Span<int> weight = stackalloc int[10];
        weight[(int)Topic.Small] = 10;
        weight[(int)Topic.Favorite] = 18;
        weight[(int)Topic.News] = ctx.HasNews ? 14 : 0;
        weight[(int)Topic.History] = ctx.HasHistory ? 12 : 0;
        weight[(int)Topic.Gossip] = ctx.Third != null ? 12 : 0;
        weight[(int)Topic.Complaint] = ctx.ComplaintOf(a) != null ? 10 : 0;
        weight[(int)Topic.Work] = a.IsChild ? 0 : 7;
        weight[(int)Topic.Lore] = 9;
        weight[(int)Topic.Joke] = opinion > 20 ? 12 : 7;
        weight[(int)Topic.Memory] = ctx.HasMemory || ctx.HasSong ? 12 : 0;
        int total = 0;
        foreach (int w in weight) total += w;
        int pick = (int)(R() * total);
        var topic = Topic.Small;
        for (int t = 0; t < weight.Length; t++)
        {
            if (pick < weight[t]) { topic = (Topic)t; break; }
            pick -= weight[t];
        }

        switch (topic)
        {
            case Topic.Small:
                L(a, "small_open"); L(b, "small_reply");
                if (R() < 0.6f) L(a, "small_close");
                Both(a, b, 1);
                break;
            case Topic.Favorite:
                ctx.Category = (int)(R() * TalkBook.Categories.Count) % TalkBook.Categories.Count;
                L(a, "fav_open");
                if (a.FavoriteIn(sim, ctx.Category) == b.FavoriteIn(sim, ctx.Category))
                {
                    L(b, "fav_same"); L(a, "fav_bond");
                    Both(a, b, 5);
                }
                else
                {
                    L(b, "fav_differ");
                    // Quarrels come easier between those who already dislike each other, harder between friends.
                    float quarrel = 0.25f + (opinion < 0 ? 0.35f : 0) - (opinion > 30 ? 0.15f : 0);
                    if (R() < quarrel)
                    {
                        L(a, "argue_push"); L(b, "argue_back"); L(a, "argue_end");
                        Both(a, b, -6);
                    }
                    else
                    {
                        L(a, "fav_shrug");
                        Both(a, b, 1);
                    }
                }
                break;
            case Topic.News:
                ctx.PickNews(R());
                L(a, "news_open"); L(b, "news_react");
                Both(a, b, 1);
                break;
            case Topic.History:
                L(a, ctx.PickHistory(R(), R())); L(b, "hist_react");
                Both(a, b, 1);
                break;
            case Topic.Gossip:
                var third = ctx.Third!;
                L(a, ctx.GossipPool(R()));
                bool likes = b.OpinionOf(third.Id) >= 0 && R() < 0.8f;
                L(b, likes ? "gossip_like" : "gossip_dislike");
                Both(a, b, 1);
                if (!likes) b.Regard(third.Id, -1);
                break;
            case Topic.Complaint:
                L(a, ctx.ComplaintOf(a)!); L(b, "sympathy");
                a.Regard(b.Id, 3);
                break;
            case Topic.Work:
                L(a, "work_open"); L(b, "work_reply");
                Both(a, b, 1);
                break;
            case Topic.Lore:
                string lore = ctx.LorePool(R()); // its colony's ways and holidays, or lore
                L(a, lore); L(b, lore == "lore_open" ? "lore_reply" : lore == "holiday_open" ? "holiday_reply" : "way_reply");
                Both(a, b, 1);
                break;
            case Topic.Joke:
                var joke = TalkBook.Line("joke", RaceOf(sim, a), R()).Split('|', 2);
                lines.Add((a.Id, joke[0], TalkTone.Joke));
                if (joke.Length > 1) lines.Add((a.Id, joke[1], TalkTone.Joke));
                if (R() < 0.65f) { L(b, "laugh"); Both(a, b, 3); }
                else L(b, "groan");
                break;
            case Topic.Memory:
                string recall = ctx.HasSong && (!ctx.HasMemory || R() < 0.3f) ? ctx.PickSong(R()) : ctx.PickMemory(R());
                L(a, recall);
                L(b, recall == "mem_mourn" ? "mem_mourn_react" : recall == "mem_song" ? "mem_song_react" : "mem_react");
                Both(a, b, 2); // what they lived through together
                break;
        }
        return lines;
    }

    /// <summary>What a conversation does to their opinions of each other: each one's speech shapes what the other makes of
    /// it (a step for every <see cref="Balance.SpeechPerStep"/> levels: warmer when it went well, less sour when it did not).</summary>
    private static void Both(Colonist a, Colonist b, int delta)
    {
        a.Regard(b.Id, delta + Charm(b, delta));
        b.Regard(a.Id, delta + Charm(a, delta));
    }

    private static int Charm(Colonist speaker, int delta) =>
        Math.Min(Math.Abs(delta), speaker.SkillLevel(SkillBook.Speech) / Balance.SpeechPerStep); // (never more than doubles a warm word, never turns a sour one sweet)

    /// <summary>What a conversation can talk about, and the words for its placeholders.</summary>
    private sealed class Context
    {
        private readonly ColonySim _sim;
        private readonly Colonist _a, _b;
        private readonly long _tick;
        public int Category;
        public Colonist? Third;
        private string _event = "", _civ = "", _site = "", _ruin = "", _when = "", _foe = "";
        private readonly List<SimEvent> _news = new();

        public Context(ColonySim sim, Colonist a, Colonist b, long tick)
        {
            _sim = sim;
            _a = a;
            _b = b;
            _tick = tick;
            foreach (var e in sim.Events)
                if ((e.Faction == a.Faction || e.Faction < 0) && tick - e.Tick < 2 * Balance.Day) _news.Add(e);
            // Someone else of the colony to gossip about (chosen by a hashed roll among them).
            int n = 0;
            foreach (var c in sim.Colonists) if (Gossipable(c)) n++;
            if (n > 0)
            {
                int k = (int)(Roll(a, b, tick, 90) * n);
                foreach (var c in sim.Colonists)
                    if (Gossipable(c) && k-- == 0) { Third = c; break; }
            }
        }

        private bool Gossipable(Colonist c) => c != _a && c != _b && c.Faction == _a.Faction && !c.IsFolk && !c.IsMachine && !c.Dead;

        private List<Lore.ChronicleEntry>? _memories;
        private string _deed = "", _who = "", _song = "";

        /// <summary>What the speaker remembers of its colony's history (looked up on first asking).</summary>
        private List<Lore.ChronicleEntry> Memories => _memories ??= _sim.Chronicle.Memories(_a).ToList();
        public bool HasMemory => Memories.Count > 0;

        /// <summary>
        /// Picks something the speaker remembers (the great moments and those it took part in come up more often, and a
        /// colonist mourned by name over one it never knew) and returns its pool of lines.
        /// </summary>
        public string PickMemory(float roll)
        {
            var list = Memories;
            int total = 0;
            foreach (var e in list) total += Heft(e);
            int pick = (int)(roll * total);
            var m = list[^1];
            foreach (var e in list)
                if ((pick -= Heft(e)) < 0) { m = e; break; }
            _deed = m.Phrase;
            _who = m.Names.Length > 0 ? m.Names[0] : "";
            _when = When((int)((_tick - m.Tick) / Balance.Day));
            return m.Kind == Lore.ChronicleKind.Death && m.Names.Length > 0 ? "mem_mourn" : m.About(_a.Id) ? "mem_there" : "mem_open";
        }

        /// <summary>Whether the colony has a song to hum (a mead hall's repertoire).</summary>
        public bool HasSong => _sim.Works.SongToSing(_a.Faction, 0) is not null;

        /// <summary>Picks one of the colony's songs to hum and returns its pool of lines.</summary>
        public string PickSong(float roll)
        {
            var song = _sim.Works.SongToSing(_a.Faction, roll)!;
            _song = song.Title;
            _deed = song.About;
            return "mem_song";
        }

        private int Heft(Lore.ChronicleEntry e) => e.Weight * e.Weight * (e.About(_a.Id) ? 3 : 1);

        public bool HasNews => _news.Count > 0;
        public bool HasHistory => _sim.Civs.Any;

        public void PickNews(float roll)
        {
            var e = _news[Math.Clamp((int)(roll * _news.Count), 0, _news.Count - 1)];
            _event = e.Text.TrimEnd('.', '!', ' ');
        }

        private string When(int days) => days switch
        {
            <= 0 => "just today",
            1 => "only yesterday",
            < 30 => $"{days} days ago",
            < 200 => "a good while back",
            _ => "long, long ago",
        };

        /// <summary>Picks a fact of the peoples' history and returns its pool of lines.</summary>
        public string PickHistory(float r1, float r2)
        {
            var civs = _sim.Civs;
            // Wars first when there are any (they are what everyone talks about), else a people and one of its facts.
            if (civs.Wars.All.Count > 0 && r1 < 0.3f)
            {
                var war = civs.Wars.All[Math.Clamp((int)(r2 * civs.Wars.All.Count), 0, civs.Wars.All.Count - 1)];
                var wc = civs.All.FirstOrDefault(c => c.Id == war.Civ);
                if (wc != null && (uint)war.Foe < (uint)_sim.Factions.Count)
                {
                    _civ = wc.Name;
                    _foe = _sim.Factions[war.Foe].Name;
                    _when = When(civs.Day - war.Since);
                    return "hist_war";
                }
            }
            if (civs.Ruins.Count > 0 && r1 < 0.5f)
            {
                var ruin = civs.Ruins[Math.Clamp((int)(r2 * civs.Ruins.Count), 0, civs.Ruins.Count - 1)];
                _ruin = ruin.Name;
                _when = When(civs.Day - ruin.Day);
                return "hist_ruin";
            }
            var civ = civs.All[Math.Clamp((int)(r2 * civs.All.Count), 0, civs.All.Count - 1)];
            _civ = civ.Name;
            if (r1 < 0.75f && civ.Sites.Count > 0)
            {
                var site = civ.Sites[Math.Clamp((int)(r1 * 7919) % civ.Sites.Count, 0, civ.Sites.Count - 1)];
                _site = site.Name;
                _when = When(civs.Day - site.FoundedDay);
                return "hist_site";
            }
            return civ.Stance(_sim, _a.Faction) >= Civs.CivStance.Neutral ? "hist_stance_good" : "hist_stance_bad";
        }

        private string _way = "", _holiday = "";

        /// <summary>The Lore topic: on a holiday, the holiday; otherwise now and then one of the colony's ways; else lore.</summary>
        public string LorePool(float roll)
        {
            var ways = _sim.Ways;
            int f = _a.Faction, race = RaceOf(_sim, _a);
            if (ways.HolidayOn(f, _tick) is var h and not Lore.Way.None)
            {
                _holiday = Lore.Ways.Def(h).HolidayIn(race);
                _way = Lore.Ways.Def(h).NameIn(race);
                return "holiday_open";
            }
            var kept = new List<Lore.Way>();
            for (int a = 0; a < Lore.Ways.AxisCount; a++)
                if (ways.Side(f, a) is var w and not Lore.Way.None) kept.Add(w);
            if (kept.Count == 0 || roll >= 0.6f) return "lore_open";
            var pick = kept[Math.Clamp((int)(roll / 0.6f * kept.Count), 0, kept.Count - 1)];
            _way = Lore.Ways.Def(pick).NameIn(race);
            _holiday = Lore.Ways.Def(pick).HolidayIn(race);
            return "way_open";
        }

        public string GossipPool(float roll)
        {
            var t = Third!;
            var options = new List<string> { "gossip_doing" };
            if (t.Spouse != null) options.Add("gossip_spouse");
            if (t.Education > 0) options.Add("gossip_learning");
            if (t.Epithet.Length > 0) { options.Add("gossip_epithet"); options.Add("gossip_epithet"); } // a name like that gets said
            if (t.Happiness < Needs.Unhappy) options.Add("gossip_sad");
            else if (t.Happiness > 0.75f) options.Add("gossip_happy");
            return options[Math.Clamp((int)(roll * options.Count), 0, options.Count - 1)];
        }

        public string? ComplaintOf(Colonist c) =>
            c.Satiety < Needs.Hungry * 3 / 2 && !c.NoNeeds ? "complain_hungry"
            : c.Rest < Needs.Tired * 1.5f && !c.NoNeeds ? "complain_tired"
            : c.Home == null && !c.IsChild ? "complain_homeless"
            : c.Happiness < Needs.Unhappy ? "complain_sad"
            : c.WorkTicks >= 200 && c.PreferredTicks * 2 < c.WorkTicks ? "complain_work"
            : null;

        public string Line(string pool, Colonist speaker, Colonist listener, float roll) =>
            Fill(TalkBook.Line(pool, RaceOf(_sim, speaker), roll), key => Value(key, speaker, listener));

        private string? Value(string key, Colonist speaker, Colonist listener) => key switch
        {
            "me" => speaker.Name,
            "you" => listener.Name,
            "fav" => speaker.FavoriteIn(_sim, Category),
            "theirs" => listener.FavoriteIn(_sim, Category),
            "cat" => TalkBook.Categories[Category].Label,
            "food" => speaker.FavoriteFood.Name.ToLowerInvariant(),
            "work" => WorkWord(speaker.PreferredWork),
            "doing" => speaker.Describe(),
            "third_doing" => Third?.Describe(),
            "event" => _event,
            "civ" => _civ,
            "site" => _site,
            "ruin" => _ruin,
            "when" => _when,
            "foe" => _foe,
            "third" => Third?.Name,
            "epithet" => Third is { } h ? Lore.Epithets.Of(_sim, h) : null,
            "way" => _way,
            "holiday" => _holiday,
            "spouse" => Third?.Spouse?.Name,
            "learning" => Third is { } t ? Catalog.EducationName(t.Education) : null,
            "monument" => _sim.Factions[speaker.Faction].Folk.MonumentWord(_sim).ToLowerInvariant(),
            "folk" => Catalog.Race(RaceOf(_sim, speaker)).FolkPlural.ToLowerInvariant(),
            "race" => Catalog.Race(RaceOf(_sim, speaker)).Colonist.ToLowerInvariant(),
            "colony" => _sim.Factions[speaker.Faction].Name,
            "deed" => _deed,
            "who" => _who,
            "song" => _song,
            _ => null,
        };
    }

    /// <summary>A preferred kind of work as people say it.</summary>
    public static string WorkWord(Labor labor) => labor switch
    {
        Labor.Designations => "digging",
        Labor.Industry => "crafting",
        _ => "hauling",
    };

    /// <summary>What a line drawn from a pool of talk.json is (<see cref="TalkTone.Unknown"/> for a pool not listed here:
    /// a new pool needs a case).</summary>
    public static TalkTone ToneOf(string pool) => pool switch
    {
        "greet" => TalkTone.Greet,
        "remark" or "remark_busy" or "pass_reply" => TalkTone.Remark,
        "small_open" or "small_reply" or "small_close" => TalkTone.Small,
        "fav_open" or "fav_differ" or "fav_shrug" => TalkTone.Favorite,
        "fav_same" or "fav_bond" => TalkTone.Bond,
        "argue_push" or "argue_back" or "argue_end" => TalkTone.Quarrel,
        "news_open" or "news_react" => TalkTone.News,
        "sympathy" => TalkTone.Sympathy,
        "work_open" or "work_reply" => TalkTone.Work,
        "lore_open" or "lore_reply" or "way_open" or "way_reply" or "holiday_open" or "holiday_reply" => TalkTone.Lore,
        "joke" => TalkTone.Joke,
        "laugh" => TalkTone.Laugh,
        "groan" => TalkTone.Groan,
        _ when pool.StartsWith("hist_", StringComparison.Ordinal) || pool.StartsWith("mem_", StringComparison.Ordinal) => TalkTone.History,
        _ when pool.StartsWith("gossip_", StringComparison.Ordinal) => TalkTone.Gossip,
        _ when pool.StartsWith("complain_", StringComparison.Ordinal) => TalkTone.Complaint,
        _ => TalkTone.Unknown,
    };

    /// <summary>
    /// Puts words into a template's {placeholders} (a placeholder with no word is left as it is); the first letter of the
    /// result is a capital unless <paramref name="capital"/> is false.
    /// </summary>
    public static string Fill(string template, Func<string, string?> value, bool capital = true)
    {
        if (template.IndexOf('{') < 0) return capital ? Capital(template) : template;
        var sb = new StringBuilder(template.Length + 16);
        for (int i = 0; i < template.Length; i++)
        {
            int close;
            if (template[i] == '{' && (close = template.IndexOf('}', i + 1)) > i)
            {
                string key = template.Substring(i + 1, close - i - 1);
                if (value(key) is { } v) { sb.Append(v); i = close; continue; }
            }
            sb.Append(template[i]);
        }
        return capital ? Capital(sb.ToString()) : sb.ToString();
    }

    private static string Capital(string s) => s.Length > 0 && char.IsLower(s[0]) ? char.ToUpperInvariant(s[0]) + s[1..] : s;
}
