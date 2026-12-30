using Colony.Core.Industry;
using Colony.Core.Lore;
using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>
/// Works of the chronicle (docs/design/culture.md, The library): a colonist at its Industry work, schooled enough, takes a
/// seat at a cultural site that keeps works (a library's copying desk, a gallery's easel, a mead hall's hearth: one a size)
/// and makes a tome, painting or song of a moment of its colony's history that the site has room for and the colony has
/// none of yet. It must know the moment first: from its own memory, from a tome of it on a shelf (read at the shelf: never
/// for a tome, which would be a copy), or by finding someone who remembers it and asking (<see cref="ColonistTask.Interview"/>:
/// a historian walking round the colony). Then it works at the station and the work is set down (<see cref="Works.Add"/>).
/// It holds no claims; a settle drops it.
/// </summary>
public sealed partial class Colonist
{
    private int _worksRoom = -1, _worksEntry = -1, _worksSource = -1, _worksChases;
    private WorkForm _worksForm;
    private readonly List<string> _worksSources = new();
    private string _worksPlace = "";
    /// <summary>A foreign history it is after (<see cref="Works.HistoriesOf"/>; 0: its colony's own moment), the people it is
    /// of (faction and name) and the inn traveller telling it (<see cref="_worksSource"/> then names an <see cref="InnVisitor"/>).</summary>
    private long _worksKey;
    private int _worksFrom = -1;
    private string _worksPeople = "";

    /// <summary>The foreign history it is making a tome of (0: none, or its colony's own moment).</summary>
    public long WorksKey => OnWorks ? _worksKey : 0;
    /// <summary>The inn traveller it is asking (an <see cref="InnVisitor"/> id), or -1.</summary>
    public int AskingTraveller => Task == ColonistTask.Interview && _worksKey != 0 ? _worksSource : -1;

    private bool OnWorks => Task is ColonistTask.Interview or ColonistTask.Study or ColonistTask.Compose;
    /// <summary>The cultural site it is making a work for (-1: none).</summary>
    public int WorksRoom => OnWorks ? _worksRoom : -1;
    /// <summary>The chronicle entry it is making a work of (-1: none).</summary>
    public int WorksEntry => OnWorks ? _worksEntry : -1;
    /// <summary>Whom it is asking (<see cref="ColonistTask.Interview"/>), or -1.</summary>
    public int Interviewing => Task == ColonistTask.Interview && _worksKey == 0 ? _worksSource : -1;

    private bool TryWorks(ColonySim sim, int component)
    {
        if (IsFolk || IsMachine || NoNeeds || IsChild || IsCaptive || _aboard) return false;
        var openings = sim.Works.Openings(sim, Faction);
        if (openings.Count == 0) return TryInnHistory(sim, component);
        int routes = 0;
        Room? checkedRoom = null;
        bool roomOpen = false;
        foreach (var o in openings)
        {
            if (o.Room != checkedRoom) // (openings come site by site: each site's seats and station checked once)
            {
                checkedRoom = o.Room;
                roomOpen = (Education >= o.Def.Education || sim.DevMode) && SeatsTaken(sim, o.Room) < Seats(o.Room, o.Def)
                           && MakeStation(sim, o.Room, o.Def, component) is not null;
            }
            if (!roomOpen || Claimed(sim, o.Entry.Id, o.Def.Form)) continue;
            // How it would learn the moment (no path searched yet): its own memory, a tome on a shelf, or someone who remembers.
            bool knows = o.Entry.Knows(Id);
            var shelf = knows || o.Def.Form == WorkForm.Tome ? null : TomeToRead(sim, o.Entry, component);
            var witness = knows || shelf != null ? null : Witness(sim, o.Entry, component);
            if (!knows && shelf is null && witness is null) continue; // nobody left to tell it
            if (routes++ >= CandidatesPerSearch) return false;
            if (sim.PathBudgetExhausted)
            {
                _deferred = true;
                return false;
            }
            _worksRoom = o.Room.Id;
            _worksEntry = o.Entry.Id;
            _worksForm = o.Def.Form;
            _worksSource = -1;
            _worksKey = 0;
            _worksChases = 0;
            _worksSources.Clear();
            _worksPlace = o.Room.Name;
            if (knows)
            {
                if (GoCompose(sim, component)) return true;
            }
            else if (shelf != null)
            {
                if (Route(sim, MachineSpots(sim, shelf, component), shelf.Origin) is { } readPath)
                {
                    _worksSource = sim.Works.About(Faction, o.Entry.Id).First(w => w.Form == WorkForm.Tome && w.Room == shelf.Room.Id).Id;
                    Begin(ColonistTask.Study, shelf.Origin, readPath);
                    return true;
                }
            }
            else if (Route(sim, ReachableAround(sim, witness!.Position, component), witness.Position) is { } path)
            {
                _worksSource = witness.Id;
                Begin(ColonistTask.Interview, witness.Position, path);
                return true;
            }
        }
        return TryInnHistory(sim, component);
    }

    /// <summary>
    /// A history of another people for the colony's library: a traveller staying at its inn who will tell
    /// (<see cref="Inn.WillTell"/>) knows its people's histories (<see cref="Works.HistoriesOf"/>: their towns' foundings
    /// and falls); the historian walks to the mead hall, asks, and goes to set it down at the library's desk.
    /// </summary>
    private bool TryInnHistory(ColonySim sim, int component)
    {
        if (sim.Inn.Visitors.Count == 0) return false;
        InnVisitor? visitor = null;
        foreach (var v in sim.Inn.Visitors)
            if (v.Faction == Faction && Inn.WillTell(v) && !Asking(sim, v.Id)) { visitor = v; break; }
        if (visitor is null || sim.Rooms.ById(visitor.Room) is not { } hall || hall.Faction != Faction) return false;
        Room? library = null;
        foreach (var site in sim.Factions[Faction].Folk.Sites)
        {
            if (site.Kind?.Works is not { Form: WorkForm.Tome } def || site.Room.Faction != Faction) continue;
            if ((Education < def.Education && !sim.DevMode) || sim.Works.CountIn(site.Room.Id) >= Works.Slots(site.Room)
                || SeatsTaken(sim, site.Room) >= Seats(site.Room, def) || MakeStation(sim, site.Room, def, component) is null) continue;
            library = site.Room;
            break;
        }
        if (library is null) return false;
        ForeignHistory? history = null;
        foreach (var h in sim.Works.HistoriesOf(sim, Faction, visitor.FromFaction))
            if (!ClaimedKey(sim, h.Key)) { history = h; break; }
        if (history is null) return false;
        if (sim.PathBudgetExhausted)
        {
            _deferred = true;
            return false;
        }
        var goals = new HashSet<TilePos>();
        foreach (var c in hall.Cells)
        {
            if (sim.Connectivity.ComponentOf(c) != component || !Movement.IsStandable(sim.World, c)) continue;
            goals.Add(c);
            if (goals.Count >= 16) break;
        }
        if (Route(sim, goals, hall.Spot) is not { } path) return false;
        _worksRoom = library.Id;
        _worksEntry = -1;
        _worksForm = WorkForm.Tome;
        _worksSource = visitor.Id;
        _worksKey = history.Key;
        _worksFrom = visitor.FromFaction;
        _worksPeople = visitor.From;
        _worksChases = 0;
        _worksSources.Clear();
        _worksPlace = library.Name;
        Begin(ColonistTask.Interview, path.Count > 0 ? path[^1] : Position, path);
        return true;
    }

    /// <summary>Whether another historian of its colony is asking this traveller.</summary>
    private bool Asking(ColonySim sim, int visitor)
    {
        foreach (var c in sim.Colonists) if (c != this && c.Faction == Faction && c.AskingTraveller == visitor) return true;
        return false;
    }

    private bool ClaimedKey(ColonySim sim, long key)
    {
        foreach (var c in sim.Colonists) if (c != this && c.Faction == Faction && c.WorksKey == key) return true;
        return false;
    }

    private InnVisitor? TravellerNow(ColonySim sim)
    {
        foreach (var v in sim.Inn.Visitors) if (v.Id == _worksSource && v.Faction == Faction) return v;
        return null;
    }

    /// <summary>The foreign history it is after, if the colony still holds none of it.</summary>
    private ForeignHistory? HistoryNow(ColonySim sim)
    {
        if (sim.Works.Held(Faction, _worksKey)) return null;
        foreach (var h in sim.Works.HistoriesOf(sim, Faction, _worksFrom)) if (h.Key == _worksKey) return h;
        return null;
    }

    private void ArriveForeign(ColonySim sim)
    {
        if (HistoryNow(sim) is not { } h) { Abandon(sim); return; }
        switch (Task)
        {
            case ColonistTask.Interview:
                if (TravellerNow(sim) is not { } v || !Inn.WillTell(v)) { Abandon(sim); return; }
                StartWorking(Math.Max(1, (int)(Balance.InterviewTicks * sim.Ways.InterviewTime(Faction) * sim.Council.LoreTime(sim, Faction) * sim.Faith.LoreTime(Faction))));
                string deed = h.Title.Length > 0 ? char.ToLowerInvariant(h.Title[0]) + h.Title[1..] : h.Title;
                sim.Talk.Say(sim.Tick, Id, -1, Talk.Fill(TalkBook.Line("mem_ask", Race(sim), Roll(sim, 64)), key => key switch
                {
                    "deed" => deed,
                    "who" or "you" => v.Name,
                    "me" => Name,
                    _ => null,
                }), Faction, TalkTone.History);
                sim.Inn.Asked(v);
                break;
            case ColonistTask.Compose:
                if (sim.Rooms.ById(_worksRoom) is not { Type.Culture.Works: { Form: WorkForm.Tome } def } room || sim.Works.CountIn(room.Id) >= Works.Slots(room)) { Abandon(sim); return; }
                float speed = room.Keeper == Id ? 1 + Balance.KeeperBoost / 100f : 1f;
                StartWorking(Math.Max(1, (int)(def.TicksFor(h.Weight) * sim.Ways.WorkTime(Faction, def.Form) * sim.Council.LoreTime(sim, Faction) * sim.Faith.LoreTime(Faction) / speed)));
                break;
            default:
                Abandon(sim);
                break;
        }
    }

    private void FinishForeignStep(ColonySim sim)
    {
        var h = HistoryNow(sim);
        if (h is null) { Abandon(sim); return; }
        switch (Task)
        {
            case ColonistTask.Interview:
                // (a traveller who left mid-tale has told enough)
                string teller = TravellerNow(sim) is { } v ? $"{v.Name} of {v.From}" : $"a traveller of {_worksPeople}";
                _worksSources.Add(teller);
                sim.Talk.Say(sim.Tick, Id, -1, Talk.Fill(TalkBook.Line("mem_thanks", Race(sim), Roll(sim, 65)), key => key == "you" ? teller : null), Faction, TalkTone.History);
                int component = sim.Connectivity.ComponentOf(Position);
                if (component < 0 || !GoCompose(sim, component)) Abandon(sim);
                break;
            case ColonistTask.Compose:
                if (sim.Rooms.ById(_worksRoom) is { Type.Culture.Works: { Form: WorkForm.Tome } } room && room.Faction == Faction && sim.Works.CountIn(room.Id) < Works.Slots(room))
                    sim.Works.AddForeign(sim, room, h, _worksPeople, this, _worksSources.ToArray());
                Finish();
                break;
            default:
                Abandon(sim);
                break;
        }
    }

    /// <summary>Seats at a site's makers' stations: one a size of each built one.</summary>
    private static int Seats(Room room, WorksDef def)
    {
        int n = 0;
        foreach (var p in room.Parts) if (p.Built && p.Type == def.Make) n += p.Size;
        return n;
    }

    private int SeatsTaken(ColonySim sim, Room room)
    {
        int n = 0;
        foreach (var c in sim.Colonists) if (c != this && c.WorksRoom == room.Id) n++;
        return n;
    }

    private bool Claimed(ColonySim sim, int entry, WorkForm form)
    {
        foreach (var c in sim.Colonists) if (c != this && c.WorksEntry == entry && c._worksForm == form && c.Faction == Faction) return true;
        return false;
    }

    /// <summary>A built maker's station of the site it can walk to, or null.</summary>
    private static Part? MakeStation(ColonySim sim, Room room, WorksDef def, int component)
    {
        foreach (var p in room.Parts)
            if (p.Built && p.Type == def.Make && MachineSpots(sim, p, component).Count > 0) return p;
        return null;
    }

    /// <summary>A shelf holding a tome of the moment in one of its colony's libraries that it can walk to, or null.</summary>
    private Part? TomeToRead(ColonySim sim, ChronicleEntry e, int component)
    {
        foreach (var w in sim.Works.About(Faction, e.Id))
        {
            if (w.Form != WorkForm.Tome || sim.Rooms.ById(w.Room) is not { Type.Culture.Works: { } def } room) continue;
            foreach (var p in room.Parts)
                if (p.Built && p.Type == def.Keep && MachineSpots(sim, p, component).Count > 0) return p;
        }
        return null;
    }

    /// <summary>The nearest colonist of its colony who remembers the moment and can tell it, in its component.</summary>
    private Colonist? Witness(ColonySim sim, ChronicleEntry e, int component)
    {
        Colonist? best = null;
        int bestD = int.MaxValue;
        foreach (var c in sim.Colonists)
        {
            if (c == this || c.Faction != Faction || !e.Knows(c.Id) || !c.CanTalk(sim) || c.Drafted || sim.Scouting.IsScout(c.Id)) continue;
            int d = Math.Abs(c.Position.X - Position.X) + Math.Abs(c.Position.Y - Position.Y) + 2 * Math.Abs(c.Position.Z - Position.Z);
            if (d >= bestD || sim.Connectivity.ComponentOf(c.Position) != component) continue;
            best = c;
            bestD = d;
        }
        return best;
    }

    private bool GoCompose(ColonySim sim, int component)
    {
        if (sim.Rooms.ById(_worksRoom) is not { Type.Culture.Works: { } def } room || MakeStation(sim, room, def, component) is not { } desk) return false;
        if (Route(sim, MachineSpots(sim, desk, component), desk.Origin) is not { } path) return false;
        Begin(ColonistTask.Compose, desk.Origin, path);
        return true;
    }

    private ChronicleEntry? WorksEntryNow(ColonySim sim) =>
        (uint)_worksEntry < (uint)sim.Chronicle.All.Count && sim.Chronicle.All[_worksEntry] is { } e && e.Id == _worksEntry ? e : null;

    private void ArriveWorks(ColonySim sim)
    {
        if (_worksKey != 0) { ArriveForeign(sim); return; }
        var e = WorksEntryNow(sim);
        if (e is null || sim.Works.Has(Faction, e.Id, _worksForm)) { Abandon(sim); return; }
        switch (Task)
        {
            case ColonistTask.Interview:
                if (ById(sim, _worksSource) is not { } w || w.Dead || !w.CanTalk(sim)) { Abandon(sim); return; }
                if (Math.Max(Math.Abs(w.Position.X - Position.X), Math.Abs(w.Position.Y - Position.Y)) > Balance.InterviewReach || Math.Abs(w.Position.Z - Position.Z) > 1)
                {
                    // It moved off: after it, a few times.
                    int component = sim.Connectivity.ComponentOf(Position);
                    if (_worksChases++ >= Balance.InterviewChases || component < 0 ||
                        Route(sim, ReachableAround(sim, w.Position, component), w.Position) is not { } path) { Abandon(sim); return; }
                    var keep = (_worksRoom, _worksEntry, _worksSource, _worksChases, _worksForm);
                    Begin(ColonistTask.Interview, w.Position, path);
                    (_worksRoom, _worksEntry, _worksSource, _worksChases, _worksForm) = keep;
                    return;
                }
                StartWorking(Math.Max(1, (int)(Balance.InterviewTicks * sim.Ways.InterviewTime(Faction) * sim.Council.LoreTime(sim, Faction) * sim.Faith.LoreTime(Faction))));
                AskAbout(sim, w, e);
                break;
            case ColonistTask.Study:
                StartWorking(Balance.InterviewTicks);
                break;
            case ColonistTask.Compose:
                if (sim.Rooms.ById(_worksRoom) is not { Type.Culture.Works: { } def } room || sim.Works.CountIn(room.Id) >= Works.Slots(room)) { Abandon(sim); return; }
                float speed = room.Keeper == Id ? 1 + Balance.KeeperBoost / 100f : 1f; // its keeper works faster
                StartWorking(Math.Max(1, (int)(def.TicksFor(e.Weight) * sim.Ways.WorkTime(Faction, def.Form) * sim.Council.LoreTime(sim, Faction) * sim.Faith.LoreTime(Faction) / speed)));
                break;
        }
    }

    /// <summary>The historian asks and the witness tells (lines in the talk log, at the interview's start and middle).</summary>
    private void AskAbout(ColonySim sim, Colonist witness, ChronicleEntry e)
    {
        string Fill(Colonist speaker, string pool, int salt) => Talk.Fill(TalkBook.Line(pool, Race(sim), Roll(sim, salt)), key => key switch
        {
            "deed" => e.Phrase,
            "who" => e.Names.Length > 0 ? e.Names[0] : witness.Name,
            "you" => speaker == this ? witness.Name : Name,
            "me" => speaker.Name,
            _ => null,
        });
        long tick = sim.Tick;
        sim.Talk.Say(tick, Id, witness.Id, Fill(this, "mem_ask", 61), Faction, TalkTone.History);
        sim.Talk.Say(tick + Balance.TalkLineTicks, witness.Id, Id, Fill(witness, e.About(witness.Id) ? "mem_tell_there" : "mem_tell", 62), Faction, TalkTone.History);
        long done = tick + Balance.InterviewTicks;
        Spoke(witness.Id, done);
        witness.Spoke(Id, done);
    }

    private void FinishWorksStep(ColonySim sim)
    {
        if (_worksKey != 0) { FinishForeignStep(sim); return; }
        var e = WorksEntryNow(sim);
        if (e is null) { Abandon(sim); return; }
        int component = sim.Connectivity.ComponentOf(Position);
        switch (Task)
        {
            case ColonistTask.Interview:
                if (ById(sim, _worksSource) is { } w)
                {
                    _worksSources.Add(w.Name);
                    sim.Talk.Say(sim.Tick, Id, w.Id, Talk.Fill(TalkBook.Line("mem_thanks", Race(sim), Roll(sim, 63)), key => key == "you" ? w.Name : null), Faction, TalkTone.History);
                    Regard(w.Id, 2); // asked and told: a bond
                    w.Regard(Id, 2);
                }
                sim.Chronicle.Learn(e, Id);
                if (component < 0 || !GoCompose(sim, component)) Abandon(sim);
                break;
            case ColonistTask.Study:
                if (sim.Works.All.FirstOrDefault(x => x.Id == _worksSource) is { } tome) _worksSources.Add($"«{tome.Title}»");
                sim.Chronicle.Learn(e, Id);
                if (component < 0 || !GoCompose(sim, component)) Abandon(sim);
                break;
            case ColonistTask.Compose:
                if (sim.Rooms.ById(_worksRoom) is { Type.Culture.Works: { } def } room && room.Faction == Faction && def.Form == _worksForm &&
                    !sim.Works.Has(Faction, e.Id, def.Form) && sim.Works.CountIn(room.Id) < Works.Slots(room))
                    sim.Works.Add(sim, room, def, e, this, _worksSources.ToArray());
                Finish();
                break;
        }
    }

    private string DescribeWorks()
    {

        string noun = _worksForm switch { WorkForm.Art => "a painting", WorkForm.Song => "a song", _ => "a tome" };
        return Task switch
        {
            ColonistTask.Interview when _worksKey != 0 && State == ColonistState.Working => $"asking a traveller of {_worksPeople} about their past, for a tome",
            ColonistTask.Interview when _worksKey != 0 => $"going to the inn to ask a traveller of {_worksPeople} about their past",
            ColonistTask.Compose when _worksKey != 0 && State == ColonistState.Working => $"setting down a history of {_worksPeople} at {_worksPlace} ({WorkDone * 100 / Math.Max(1, WorkRequired)}%)",
            ColonistTask.Interview when State == ColonistState.Working => "asking about the past, for " + noun,
            ColonistTask.Interview => "looking for someone who remembers, for " + noun,
            ColonistTask.Study when State == ColonistState.Working => "reading at the shelves, for " + noun,
            ColonistTask.Study => "going to read, for " + noun,
            ColonistTask.Compose when State == ColonistState.Working => $"making {noun} of the past at {_worksPlace} ({WorkDone * 100 / Math.Max(1, WorkRequired)}%)",
            _ => $"going to make {noun} at {_worksPlace}",
        };
    }

    private void SettleWorks()
    {
        _worksRoom = _worksEntry = _worksSource = _worksFrom = -1;
        _worksKey = 0;
        _worksChases = 0;
        _worksSources.Clear();
    }
}
