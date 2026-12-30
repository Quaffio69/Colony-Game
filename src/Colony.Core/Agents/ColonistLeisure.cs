using Colony.Core.Industry;
using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>What a colonist does with time to itself (<see cref="ColonistTask.Leisure"/>).</summary>
public enum LeisureKind : byte { None, Stroll, Skywatch, Water, Monument, Home, Sit, Chat, Waiting, Perform, Revel }

/// <summary>
/// Leisure: a colonist with no work to find doesn't stand about. After a short pause it strolls, lies back and watches the
/// clouds, sits by the water, admires its colony's monument, potters about at home, sits and hums, or goes over to someone
/// else at leisure for a chat (<see cref="Talk"/>). No buildings needed. It holds no claims, so anything can break it off:
/// it keeps looking for work on its turn (and starts what it finds), and hunger, tiredness, a draft or a fight end it.
/// Time at leisure lifts its mood a little (<see cref="LeisureBonus"/>). All of it is transient: a settle ends it.
/// </summary>
public sealed partial class Colonist
{
    private LeisureKind _leisure;
    private int _leisureWait; // idle ticks before it finds something to do
    private int _chatWith = -1; // the other one in a chat (or waited for, or walked to)
    private List<(int Speaker, string Text, TalkTone Tone)>? _convo; // the initiator holds the conversation's lines
    private int _convoLead; // ticks before its first line (a word in passing still in the air)
    private string _leisurePhrase = "", _lingerPhrase = "";
    private int _innRoom = -1; // the mead hall it performs or revels at
    /// <summary>Ticks spent at leisure today (reset each day; mood).</summary>
    internal int LeisureTicks;

    /// <summary>What it is doing at leisure (<see cref="LeisureKind.None"/> when not at leisure).</summary>
    public LeisureKind Leisure => Task == ColonistTask.Leisure ? _leisure : LeisureKind.None;
    /// <summary>Who it is chatting with (or waiting for, or on its way to), or -1.</summary>
    public int ChatPartner => Task == ColonistTask.Leisure ? _chatWith : -1;
    /// <summary>The mead hall it is performing or revelling at (or on its way to), or -1.</summary>
    public int InnRoom => Leisure is LeisureKind.Perform or LeisureKind.Revel ? _innRoom : -1;
    /// <summary>On the floor of a mead hall, performing (<see cref="Lore.Inn"/>).</summary>
    public bool Performing => Leisure == LeisureKind.Perform && State == ColonistState.Working;
    /// <summary>Lying on its back watching the sky (drawn so).</summary>
    public bool Lounging => Leisure == LeisureKind.Skywatch && State == ColonistState.Working;
    /// <summary>Sitting down (drawn lower).</summary>
    public bool Sitting => Leisure is LeisureKind.Sit or LeisureKind.Water && State == ColonistState.Working;

    /// <summary>Mood from leisure today: up to <see cref="Balance.LeisureMood"/> after <see cref="Balance.LeisureMoodTicks"/>.</summary>
    public float LeisureBonus => NoNeeds ? 0 : Balance.LeisureMood * Math.Min(1f, LeisureTicks / (float)Balance.LeisureMoodTicks);

    /// <summary>Whether it takes leisure at all: colonists and their children, not folk, machines, captives or soldiers.</summary>
    private bool TakesLeisure(ColonySim sim) =>
        sim.NeedsEnabled && sim.LeisureEnabled && !NoNeeds && !IsFolk && !IsMachine && !IsCaptive && !Drafted && !Downed && !_aboard && !Dead;

    private float Roll(ColonySim sim, int salt) => Procedural.Noise.Hash(Id, unchecked((int)sim.Tick), salt, 7717);

    private int Race(ColonySim sim) => (uint)Faction < (uint)sim.Factions.Count ? sim.Factions[Faction].Race : 0;

    /// <summary>Idle with nothing to do: after a pause, something to pass the time.</summary>
    private void TryLeisure(ColonySim sim)
    {
        if (!TakesLeisure(sim)) return;
        if (_leisureWait > 0) { _leisureWait--; return; }
        if (sim.PathBudgetExhausted) return;
        int component = sim.Connectivity.ComponentOf(Position);
        if (component < 0) return;
        float r = Roll(sim, 1);
        // The likeliest first; whatever can't be had here falls through to a stroll, then to sitting where it stands.
        bool started = r switch
        {
            < 0.26f => TryChatWalk(sim, component),
            < 0.36f => TrySkywatch(sim, component),
            < 0.44f => TryWaterside(sim, component),
            < 0.51f => TryMonument(sim, component),
            < 0.64f => TryInn(sim, component),
            < 0.71f => TryHome(sim, component),
            < 0.83f => StartSitting(sim),
            _ => false,
        };
        if (!started && !TryStroll(sim, component)) StartSitting(sim);
    }

    private string Phrase(ColonySim sim, string pool, int salt, Colonist? other = null) =>
        Talk.Fill(TalkBook.Leisure(pool, Race(sim), Roll(sim, salt)), key => key switch
        {
            "you" => other?.Name,
            "monument" => sim.Factions[Faction].Folk.MonumentWord(sim).ToLowerInvariant(),
            "hall" => sim.Rooms.ById(_innRoom)?.Name,
            _ => null,
        }, capital: false);

    private void BeginLeisure(ColonySim sim, LeisureKind kind, TilePos target, List<TilePos> path, string phrase, string linger)
    {
        _leisure = kind;
        _leisurePhrase = phrase;
        _lingerPhrase = linger;
        Begin(ColonistTask.Leisure, target, path);
        if (path.Count == 0) ArriveLeisure(sim); // already there
    }

    /// <summary>Leisure in place for a while (sitting, or waiting for someone).</summary>
    private void LeisureHere(LeisureKind kind, int ticks, string phrase)
    {
        _leisure = kind;
        _leisurePhrase = _lingerPhrase = phrase;
        Task = ColonistTask.Leisure;
        JobTarget = Position;
        _path.Clear();
        _trip = null;
        NextStep = null;
        StartWorking(ticks);
    }

    private bool StartSitting(ColonySim sim)
    {
        LeisureHere(LeisureKind.Sit, 200 + (int)(Roll(sim, 2) * 300), Phrase(sim, "sit", 3));
        return true;
    }

    /// <summary>A standable cell some way off in the component (a few tries in hashed directions), or null.</summary>
    private TilePos? SpotNear(ColonySim sim, int component, int min, int max, int salt, Func<TilePos, bool>? ok = null)
    {
        var w = sim.World;
        for (int t = 0; t < 6; t++)
        {
            float a = Roll(sim, salt + t * 2) * MathF.Tau, d = min + Roll(sim, salt + t * 2 + 1) * (max - min);
            int x = Position.X + (int)MathF.Round(MathF.Cos(a) * d), y = Position.Y + (int)MathF.Round(MathF.Sin(a) * d);
            foreach (int dz in (ReadOnlySpan<int>)[0, 1, -1, 2, -2, 3, -3])
            {
                var p = new TilePos(x, y, Position.Z + dz);
                if (!w.InBounds(p) || sim.Connectivity.ComponentOf(p) != component || !Movement.IsStandable(w, p)) continue;
                if (ok == null || ok(p)) return p;
                break;
            }
        }
        return null;
    }

    private bool WalkTo(ColonySim sim, TilePos spot, LeisureKind kind, string phrase, string linger)
    {
        if (Route(sim, new HashSet<TilePos> { spot }, spot) is not { } path) return false;
        BeginLeisure(sim, kind, spot, path, phrase, linger);
        return true;
    }

    private bool TryStroll(ColonySim sim, int component)
    {
        if (SpotNear(sim, component, 5, 14, 10) is not { } spot) return false;
        string walk = IsChild ? Phrase(sim, "play", 4) : Phrase(sim, "stroll", 4);
        return WalkTo(sim, spot, LeisureKind.Stroll, walk, IsChild ? walk : Phrase(sim, "linger", 5));
    }

    /// <summary>Nothing solid over a cell for a good way up: open sky (a sky island far overhead doesn't count).</summary>
    private static bool OpenSky(ColonySim sim, TilePos p)
    {
        var w = sim.World;
        for (int z = p.Z + 1, top = Math.Min(w.Height - 1, p.Z + 40); z <= top; z++)
            if (w.IsSolid(p.X, p.Y, z)) return false;
        return true;
    }

    private bool TrySkywatch(ColonySim sim, int component)
    {
        string phrase = Phrase(sim, "skywatch", 6);
        if (OpenSky(sim, Position) && Roll(sim, 7) < 0.4f) { LeisureHere(LeisureKind.Skywatch, 400 + (int)(Roll(sim, 8) * 400), phrase); return true; }
        if (SpotNear(sim, component, 3, 12, 20, p => OpenSky(sim, p)) is not { } spot) return false;
        return WalkTo(sim, spot, LeisureKind.Skywatch, phrase, phrase);
    }

    private bool TryWaterside(ColonySim sim, int component)
    {
        // The nearest water a level down or level with it, then a dry cell beside it.
        TilePos? best = null;
        int bestD = int.MaxValue;
        const int R = 10;
        for (int dz = -1; dz <= 0; dz++)
        for (int dy = -R; dy <= R; dy++)
        for (int dx = -R; dx <= R; dx++)
        {
            int d = Math.Abs(dx) + Math.Abs(dy);
            if (d >= bestD) continue;
            var p = Position.Offset(dx, dy, dz);
            if (!sim.World.InBounds(p) || sim.Water.DepthAt(p).Depth < 0.3f) continue;
            best = p;
            bestD = d;
        }
        if (best is not { } water) return false;
        var goals = new HashSet<TilePos>();
        for (int dz = 0; dz <= 1; dz++)
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            var s = water.Offset(dx, dy, dz);
            if (sim.Connectivity.ComponentOf(s) == component && sim.Water.DepthAt(s).Depth < 0.2f) goals.Add(s);
        }
        if (Route(sim, goals, water) is not { } path) return false;
        string phrase = Phrase(sim, "water", 9);
        BeginLeisure(sim, LeisureKind.Water, water, path, phrase, phrase);
        return true;
    }

    private bool TryMonument(ColonySim sim, int component)
    {
        foreach (var site in sim.Factions[Faction].Folk.Sites)
        {
            if (!site.IsMonument) continue;
            var goals = new HashSet<TilePos>();
            TilePos near = default;
            foreach (var c in site.Room.Cells)
            {
                if (Math.Abs(c.X - Position.X) + Math.Abs(c.Y - Position.Y) > 60 || sim.Connectivity.ComponentOf(c) != component) continue;
                if (goals.Count == 0) near = c;
                goals.Add(c);
                if (goals.Count >= 24) break;
            }
            if (goals.Count == 0) continue;
            if (Route(sim, goals, near) is not { } path) return false;
            string phrase = Phrase(sim, "monument", 11);
            BeginLeisure(sim, LeisureKind.Monument, near, path, phrase, phrase);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Off to the nearest mead hall of its colony (<see cref="Lore.Inn"/>): one with a performer's gift takes the floor while
    /// there is room on it; the rest come to watch (and listen: tales and songs teach the moments they tell).
    /// </summary>
    private bool TryInn(ColonySim sim, int component)
    {
        Room? best = null;
        int bestD = int.MaxValue;
        foreach (var site in sim.Factions[Faction].Folk.Sites)
        {
            if (!site.Room.Type.IsMeadHall || !site.Built || site.Room.Faction != Faction) continue;
            var spot = site.Room.Spot;
            int d = Math.Abs(spot.X - Position.X) + Math.Abs(spot.Y - Position.Y) + 2 * Math.Abs(spot.Z - Position.Z);
            if (d < bestD && d <= 80) { best = site.Room; bestD = d; }
        }
        if (best is null) return false;
        var goals = new HashSet<TilePos>();
        TilePos near = default;
        foreach (var c in best.Cells)
        {
            if (sim.Connectivity.ComponentOf(c) != component || !Movement.IsStandable(sim.World, c)) continue;
            if (goals.Count == 0 || Roll(sim, 41 + goals.Count) < 0.3f) near = c;
            goals.Add(c);
            if (goals.Count >= 24) break;
        }
        if (goals.Count == 0 || Route(sim, goals, near) is not { } path) return false;
        bool perform = Lore.Inn.Performs(this) && sim.Inn.OnStage(sim, best.Id) < Balance.InnStage && Roll(sim, 40) < 0.75f;
        _innRoom = best.Id;
        var kind = perform ? LeisureKind.Perform : LeisureKind.Revel;
        string phrase = Phrase(sim, perform ? "perform" : "revel", 42);
        BeginLeisure(sim, kind, path.Count > 0 ? path[^1] : Position, path, phrase, phrase);
        return true;
    }

    /// <summary>Tests: sits it down at a mead hall to watch, where it stands.</summary>
    internal void StageRevel(Room hall, int ticks = 600)
    {
        _innRoom = hall.Id;
        LeisureHere(LeisureKind.Revel, ticks, "watching the show");
    }

    private bool TryHome(ColonySim sim, int component)
    {
        if (Home is not { } home) return false;
        var bed = Housing.SleepCell(home, this);
        if (sim.Connectivity.ComponentOf(bed) != component || Math.Abs(bed.X - Position.X) + Math.Abs(bed.Y - Position.Y) > 60) return false;
        string phrase = Phrase(sim, "home", 12);
        return WalkTo(sim, bed, LeisureKind.Home, phrase, phrase);
    }

    // ---- Chats ---------------------------------------------------------------------------------------------

    /// <summary>Free for a chat: idle or at leisure (not already in one), standing, awake, fed and rested enough.</summary>
    internal bool FreeToChat(ColonySim sim) =>
        TakesLeisure(sim) && NextStep == null && !Hungry && !Tired && !HeadUnder &&
        (State == ColonistState.Idle && Task == ColonistTask.None || Task == ColonistTask.Leisure && _leisure is not (LeisureKind.Chat or LeisureKind.Waiting));

    /// <summary>Goes over to someone at leisure nearby (who waits for it) for a chat.</summary>
    private bool TryChatWalk(ColonySim sim, int component)
    {
        Colonist? best = null;
        int bestD = int.MaxValue;
        foreach (var o in sim.Colonists)
        {
            if (o == this || o.Faction != Faction) continue;
            int d = Math.Abs(o.Position.X - Position.X) + Math.Abs(o.Position.Y - Position.Y) + 2 * Math.Abs(o.Position.Z - Position.Z);
            if (d > 24 || d >= bestD || !o.FreeToChat(sim) || TalkedLately(o.Id, sim.Tick, Balance.TalkChatPairGap)) continue;
            if (sim.Connectivity.ComponentOf(o.Position) != component) continue;
            best = o;
            bestD = d;
        }
        if (best is null) return false;
        var path = Route(sim, ReachableAround(sim, best.Position, component), best.Position);
        if (path is null) return false;
        _chatWith = best.Id;
        best.WaitFor(sim, this);
        BeginLeisure(sim, LeisureKind.Chat, best.Position, path, Phrase(sim, "chat", 13, best), "");
        return true;
    }

    /// <summary>Stops what it was doing at leisure to wait for <paramref name="other"/>, coming over to chat.</summary>
    private void WaitFor(ColonySim sim, Colonist other)
    {
        if (Task == ColonistTask.Leisure) EndLeisure(sim);
        _chatWith = other.Id;
        LeisureHere(LeisureKind.Waiting, Balance.TalkWaitTicks, Phrase(sim, "waiting", 14, other));
    }

    /// <summary>Begins a conversation with <paramref name="other"/>, beside it: both stand and talk for its length.</summary>
    internal void StartConversation(ColonySim sim, Colonist other)
    {
        if (other.Task == ColonistTask.Leisure && other._chatWith != Id) other.EndLeisure(sim);
        if (Task == ColonistTask.Leisure && _leisure != LeisureKind.Chat) EndLeisure(sim);
        var lines = Talk.Converse(sim, this, other);
        // A word either was saying in passing finishes first.
        int lead = (int)Math.Clamp(Math.Max(LastSpoke, other.LastSpoke) - sim.Tick, 0, 2 * Balance.TalkLineTicks);
        int ticks = lead + lines.Count * Balance.TalkLineTicks + 20;
        LeisureHere(LeisureKind.Chat, ticks, Phrase(sim, "chat", 15, other));
        _chatWith = other.Id;
        _convo = lines;
        _convoLead = lead;
        JobTarget = other.Position;
        other.LeisureHere(LeisureKind.Chat, ticks, other.Phrase(sim, "chat", 16, this));
        other._chatWith = Id;
        other._convo = null;
        other.JobTarget = Position;
        long done = sim.Tick + ticks;
        Spoke(other.Id, done);
        other.Spoke(Id, done);
    }

    /// <summary>The initiator's next line, on the beat.</summary>
    private void SayNextLine(ColonySim sim)
    {
        int beat = WorkDone - _convoLead;
        if (_convo is null || beat < 0 || beat % Balance.TalkLineTicks != 0) return;
        int i = beat / Balance.TalkLineTicks;
        if (i >= _convo.Count) return;
        var (speaker, text, tone) = _convo[i];
        sim.Talk.Say(sim.Tick, speaker, speaker == Id ? _chatWith : Id, text, Faction, tone);
    }

    /// <summary>Its chat partner (if still with it) stops too.</summary>
    private void LeaveChat(ColonySim sim)
    {
        int other = _chatWith;
        _chatWith = -1;
        _convo = null;
        if (other < 0) return;
        if (ById(sim, other) is { Task: ColonistTask.Leisure } o && o._chatWith == Id)
        {
            o._chatWith = -1;
            o.EndLeisure(sim);
        }
    }

    /// <summary>Done at leisure (or broken off): idle again, without forgetting that there was no work last it looked.</summary>
    private void EndLeisure(ColonySim sim)
    {
        LeaveChat(sim);
        _leisure = LeisureKind.None;
        _leisurePhrase = _lingerPhrase = "";
        _innRoom = -1;
        Task = ColonistTask.None;
        State = ColonistState.Idle;
        JobTarget = null;
        _path.Clear();
        _trip = null;
        NextStep = null;
        WorkDone = WorkRequired = 0;
        _leisureWait = 40 + (int)(Roll(sim, 30) * 120);
    }

    private void ArriveLeisure(ColonySim sim)
    {
        switch (_leisure)
        {
            case LeisureKind.Chat:
                if (ById(sim, _chatWith) is { } o && o.Task == ColonistTask.Leisure && o._leisure == LeisureKind.Waiting && o._chatWith == Id &&
                    InReach(Position, o.Position))
                    StartConversation(sim, o);
                else EndLeisure(sim);
                break;
            case LeisureKind.Stroll:
                StartWorking(80 + (int)(Roll(sim, 31) * 140));
                break;
            case LeisureKind.Skywatch:
                StartWorking(400 + (int)(Roll(sim, 32) * 400));
                break;
            case LeisureKind.Water:
            case LeisureKind.Home:
                StartWorking(300 + (int)(Roll(sim, 33) * 400));
                break;
            case LeisureKind.Perform:
                if (sim.Rooms.ById(_innRoom) is not { } stage || stage.Faction != Faction || !stage.Type.IsMeadHall) { EndLeisure(sim); break; }
                _lingerPhrase = sim.Inn.Perform(sim, this, stage);
                StartWorking(300 + (int)(Roll(sim, 35) * 250));
                break;
            case LeisureKind.Revel:
                _lingerPhrase = Phrase(sim, "revel", 36);
                StartWorking(300 + (int)(Roll(sim, 36) * 300));
                break;
            default:
                StartWorking(200 + (int)(Roll(sim, 34) * 250));
                break;
        }
    }

    /// <summary>
    /// Each tick at leisure, before the state machine: counts the time, breaks off for hunger or sleep (the idle tick that
    /// follows sees to them), and on its search turn looks for work without giving up the leisure unless it finds some.
    /// True if the tick went to starting work.
    /// </summary>
    private bool TickLeisure(ColonySim sim)
    {
        LeisureTicks++;
        if (_leisure == LeisureKind.Revel && State == ColonistState.Working && (sim.Tick + Id) % 2 == 0 && sim.Inn.ShowOn(sim, _innRoom))
            LeisureTicks++; // a show on: an evening at the mead hall does it half as much good again
        if (!TakesLeisure(sim) || sim.NeedsEnabled && (Hungry && _foodRetry == 0 || Tired))
        {
            EndLeisure(sim);
            return false;
        }
        if (_leisure == LeisureKind.Chat && State == ColonistState.Moving && !(ById(sim, _chatWith) is { Task: ColonistTask.Leisure } w && w._chatWith == Id))
        {
            EndLeisure(sim); // the one it was going to see went off
            return false;
        }
        if (NextStep is null && (sim.Tick + Id) % 30 == 0 && TryHospital(sim)) return true; // hurt: off to a hospital bed
        if (_leisure == LeisureKind.Chat && State == ColonistState.Working || NextStep != null) return false; // mid-conversation, or mid-step
        if (NothingNewSinceLastSearch(sim) || (sim.Tick + Id) % sim.SearchStride != 0) return false;
        var kept = (Task, State, JobTarget, WorkDone, WorkRequired);
        Task = ColonistTask.None;
        State = ColonistState.Idle;
        FindWork(sim);
        if (Task == ColonistTask.None && State == ColonistState.Idle)
        {
            (Task, State, JobTarget, WorkDone, WorkRequired) = kept; // nothing yet: back to it
            _retryDelay = 0;
            return false;
        }
        LeaveChat(sim); // work: the leisure is over (it held nothing)
        _leisure = LeisureKind.None;
        _leisurePhrase = _lingerPhrase = "";
        _innRoom = -1;
        return true;
    }

    private string DescribeLeisure() =>
        State == ColonistState.Working && _lingerPhrase.Length > 0 ? _lingerPhrase : _leisurePhrase.Length > 0 ? _leisurePhrase : "idle";

    private void SettleLeisure()
    {
        _leisure = LeisureKind.None;
        _leisureWait = 0;
        _chatWith = -1;
        _convo = null;
        _convoLead = 0;
        _leisurePhrase = _lingerPhrase = "";
        _innRoom = -1;
    }
}
