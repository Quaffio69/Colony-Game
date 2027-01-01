using Colony.Core.Industry;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>What a captive is kept for: held (a prisoner), put to hard labour from a prison, or a slave.</summary>
public enum Fate : byte { Free, Prisoner, Labor, Slave }

/// <summary>What a colony orders for one of its captives (command <c>SetCaptive</c>).</summary>
public enum CaptiveOrder : byte { Prisoner, Labor, Slave, Release, Free }

/// <summary>
/// Captives (docs/design/combat.md, Captives). A struck-down foe is bound by a colonist (one at work goes up to
/// <see cref="Balance.CaptureReach"/> to do it, a drafted one <see cref="Balance.CaptureReachDrafted"/>) and is its
/// colony's captive from then on: its arms and pack dropped where it lay, its people's no more. On its feet again it lives
/// by its fate: a <b>prisoner</b> waits in the colony's prison, eating from its stores and sleeping there; a <b>prison
/// labourer</b> does the hard work (digging, felling, farming, building, hauling) and goes back to the prison to sleep and
/// whenever it has nothing to do; a <b>slave</b> works at anything its learning allows but trading, its people holding a
/// grudge while it serves. Captives never fight and nobody fights them. Each day one may slip away (more often with no
/// prison to hold it, or unhappy), and one with a fighter of its own people beside it and no guard of its captors near is
/// freed. Released, it goes home; a slave who has served <see cref="Balance.SlaveFreeDays"/> may be freed into the colony.
/// </summary>
public sealed partial class Colonist
{
    /// <summary>Free, or what it is kept for as a captive of <see cref="Faction"/>.</summary>
    public Fate Fate { get; private set; }
    public bool IsCaptive => Fate != Fate.Free;
    /// <summary>The faction it was taken from (-1: never taken).</summary>
    public int CaptiveFrom { get; private set; } = -1;
    /// <summary>When it was taken, and when it was made a slave.</summary>
    public long CaptiveSince { get; private set; }
    public long SlaveSince { get; private set; }
    /// <summary>It was one of its hall's levy (folk) when taken, not a champion.</summary>
    public bool WasLevy { get; private set; }
    /// <summary>Who is coming to bind it (a colonist id; -1: nobody). A claim (cleared by Settle).</summary>
    internal int BoundBy = -1;
    /// <summary>The struck-down foe it is going to bind (-1: none). Cleared by Settle.</summary>
    private int _bind = -1;
    /// <summary>
    /// Lying bound where it was taken: it doesn't move, work, eat or sleep until escorted (to its captors' prison by a
    /// colony's worker, or off the map and to their site by a people's fighter), and each day may slip its bonds when no
    /// fit captor stands guard. The user's call (2026-12-08): captives stay bound where they are until they try to escape
    /// or are escorted (they had walked a hundred tiles to the prison alone).
    /// </summary>
    public bool Bound { get; private set; }
    /// <summary>Who is leading it (a colonist id; -1: nobody). A claim (cleared by Settle): it follows a step behind.</summary>
    public int EscortedBy { get; internal set; } = -1;
    /// <summary>The bound captive it is leading, or going to fetch (-1: none). Cleared by Settle.</summary>
    private int _escorting = -1;
    /// <summary>Its last cell before the step it took (a led captive follows into it). A cache.</summary>
    private TilePos _left;

    /// <summary>Whether it may be bound by <paramref name="by"/>: struck down, a person, not already a captive, of a faction
    /// at war with the binder's. A people's champion only carries off a colony's colonists (never its folk).</summary>
    internal bool Bindable(ColonySim sim, Colonist by) =>
        Downed && !Dead && !IsMachine && !IsCaptive && !IsChild && (BoundBy < 0 || BoundBy == by.Id) && !sim.Leaving(this) &&
        sim.Civs.Wars.AtWar(sim, by.Faction, Faction) &&
        (!sim.Factions[by.Faction].IsCiv || !sim.Factions[Faction].IsCiv && !IsFolk);

    /// <summary>The colony's prisons (rooms of its own).</summary>
    private IEnumerable<Room> Prisons(ColonySim sim)
    {
        foreach (var r in sim.Rooms.All)
            if (r.Type.IsPrison && r.Faction == Faction) yield return r;
    }

    public bool InPrison(ColonySim sim) => sim.Rooms.RoomAt(Position) is { Type.IsPrison: true } r && r.Faction == Faction;

    /// <summary>A cell of the nearest prison it can walk to (spread over the room by its id), or null.</summary>
    private TilePos? PrisonCell(ColonySim sim, int component)
    {
        TilePos? best = null;
        long bestD = long.MaxValue;
        foreach (var room in Prisons(sim))
        {
            var cells = room.Cells.Where(c => sim.Connectivity.ComponentOf(c) == component && sim.Rooms.PartAt(c) == null)
                .OrderBy(c => (c.Z, c.Y, c.X)).ToList();
            if (cells.Count == 0) continue;
            var cell = cells[(int)((uint)(Id * 2654435761u) % (uint)cells.Count)];
            long d = Math.Abs(cell.X - Position.X) + Math.Abs(cell.Y - Position.Y) + 2L * Math.Abs(cell.Z - Position.Z);
            if (d < bestD) (best, bestD) = (cell, d);
        }
        return best;
    }

    // ---- Taken --------------------------------------------------------------------------------------------------------

    /// <summary>Taken captive by a colony: its people's no more (struck off their sites and bands, counted among their
    /// fallen), its arms and pack dropped where it lies, a prisoner of <paramref name="captor"/>.</summary>
    internal void Capture(ColonySim sim, int captor, Colonist? by)
    {
        int from = Faction;
        bool levy = IsLevy || IsOperator; // (folk: a body taken up below)
        string people = sim.Civs.OfFaction(from)?.Name ?? sim.Factions[from].Name;
        sim.Civs.Wars.Captured(sim, this, from, captor);
        if (IsOperator)
        {
            sim.Factions[from].Folk.LevyFell(OperatorHall); // a folk lost to its hall, and its console wants another
            sim.Machinery.OperatorLost(sim, this);
            OperatorOf = -1;
        }
        if (levy)
        {
            sim.Factions[from].Folk.LevyFell(LevyOf); // a folk lost to its hall
            float share = _health / (float)HealthCap;
            LevyOf = -1;
            TakeUpBody(sim, share); // a champion's body now, as hurt as its pool was
        }
        Abandon(sim);
        StopMoving();
        DropGear(sim);
        DropPack(sim);
        Drafted = false;
        Rally = null;
        _foe = -1;
        _fleeTo = null;
        if (Spouse is { } s && s.Spouse == this) s.Spouse = null;
        Spouse = null;
        Household = Id;
        Home = null;
        WasLevy = levy;
        CaptiveFrom = from;
        Faction = captor;
        NoNeeds = false;
        CaptiveSince = sim.Tick;
        Satiety = Math.Max(Satiety, Needs.FullSatiety / 2);
        Rest = Math.Max(Rest, Needs.FullRest / 2);
        Happiness = 0.3f;
        UnhappyDays = 0;
        SetFate(sim, Fate.Prisoner);
        LetGoOfEscort(sim);
        Bound = true;
        sim.DownedVersion++;
        EscortedBy = -1;
        if (sim.Factions[captor].IsCiv)
            sim.Announce($"{Name} has been bound by {sim.Civs.OfFaction(captor)?.Name ?? sim.Factions[captor].Name}: free them before they are led away (a colonist beside them, with none of their captors standing guard)", from, EventKind.Captive, Id, Position);
        else
            sim.Announce($"{Name} of {people} has been taken captive{(by is not null ? $" by {by.Name}" : "")}: they lie bound until escorted to your prison{(Prisons(sim).Any() ? "" : " (build one: Build, Homes)")}", captor, EventKind.Good, Id, Position);
    }

    internal void LetGo(ColonySim sim) => LetGoOfEscort(sim);

    /// <summary>Lets go of the captive it leads or was going to fetch: that one lies bound where it is now.</summary>
    private void LetGoOfEscort(ColonySim sim)
    {
        if (_escorting >= 0 && ById(sim, _escorting) is { } led && led.EscortedBy == Id) led.EscortedBy = -1;
        _escorting = -1;
    }

    /// <summary>Unbound: in its captors' prison (led there), or no captive any more.</summary>
    internal void Unbind()
    {
        Bound = false;
        EscortedBy = -1;
    }

    /// <summary>Its fate: the work it may do follows (a prisoner none, a labourer the hard work, a slave all but trading).</summary>
    internal void SetFate(ColonySim sim, Fate fate)
    {
        if (fate == Fate.Slave && Fate != Fate.Slave) SlaveSince = sim.Tick;
        Fate = fate;
        for (int w = 0; w < WorkTypes; w++)
            _priority[w] = fate switch
            {
                Fate.Prisoner => 0,
                Fate.Labor => (Work)w is Work.Industry or Work.Trading or Work.Medicine ? (byte)0 : (Work)w == Work.Construction ? (byte)3 : (byte)2,
                Fate.Slave => (Work)w == Work.Trading ? (byte)0 : (Work)w == Work.Hauling ? (byte)2 : (byte)3,
                _ => LaborOf((Work)w) == PreferredWork ? (byte)2 : (byte)3,
            };
        if (fate == Fate.Prisoner && CurrentWork is not null) Abandon(sim);
        _searchedDesignations = -1;
        _retryDelay = 0;
    }

    /// <summary>No captive any more: one of its colony's own (freed), or back with its own colony.</summary>
    internal void SetFree(ColonySim sim, int faction)
    {
        if (Task != ColonistTask.None || State != ColonistState.Idle) Abandon(sim);
        Unbind();
        Faction = faction;
        CaptiveFrom = -1;
        WasLevy = false;
        Happiness = Math.Max(Happiness, 0.5f);
        UnhappyDays = 0;
        SetFate(sim, Fate.Free);
    }

    /// <summary>The highest a work's priority may be set for a captive of its fate (0: never).</summary>
    private bool Barred(Work work) => Fate switch
    {
        Fate.Prisoner => true,
        Fate.Labor => work is Work.Industry or Work.Trading or Work.Medicine,
        Fate.Slave => work == Work.Trading,
        _ => false,
    };

    // ---- Binding a struck-down foe ------------------------------------------------------------------------------------

    /// <summary>One of its own lying bound by another people, nobody of theirs fit standing guard: a worker goes to free it.</summary>
    private bool Freeable(ColonySim sim, Colonist c) =>
        c.IsCaptive && c.Bound && c.CaptiveFrom == Faction && c.Faction != Faction && !c.Downed && !c.Dead && c.EscortedBy < 0 &&
        (c.BoundBy < 0 || c.BoundBy == Id) && !c.Guarded(sim);

    /// <summary>At work: the nearest struck-down foe within <see cref="Balance.CaptureReach"/> it can walk to, to bind, or one
    /// of its own lying bound by a people (unguarded), to free. Never by a site of a people at war with it.</summary>
    private bool TryBind(ColonySim sim, int component)
    {
        if (!sim.Civs.Wars.Any || IsCaptive || IsFolk || sim.Factions[Faction].IsCiv) return false;
        Colonist? best = null;
        int bestD = Balance.CaptureReach;
        foreach (var c in sim.Colonists)
        {
            if (!(c.Downed || c.Bound) || c == this) continue;
            int d = Math.Max(Math.Abs(c.Position.X - Position.X), Math.Abs(c.Position.Y - Position.Y)) + 2 * Math.Abs(c.Position.Z - Position.Z);
            if (d > bestD || best is not null && d == bestD && c.Id > best.Id || !(c.Bindable(sim, this) || Freeable(sim, c))) continue;
            if (sim.Civs.Wars.Perilous(sim, Faction, c.Position)) continue;
            (best, bestD) = (c, d);
        }
        if (best is null) return false;
        var path = Route(sim, ReachableAround(sim, best.Position, component), best.Position);
        if (path is null) return false;
        best.BoundBy = Id;
        _bind = best.Id;
        Begin(ColonistTask.Bind, best.Position, path);
        return true;
    }

    private void FinishBind(ColonySim sim)
    {
        var target = _bind >= 0 ? ById(sim, _bind) : null;
        ReleaseBind(sim);
        if (target is not null && InReach(Position, target.Position))
        {
            if (target.Bindable(sim, this)) target.Capture(sim, Faction, this);
            else if (Freeable(sim, target)) sim.Civs.Wars.SendHome(sim, target, null);
        }
        Finish();
    }

    /// <summary>Whether its bind order still stands on arrival: a foe still down, or one of its own still bound and unguarded.</summary>
    private bool StillToBind(ColonySim sim, Colonist c) => c.Bindable(sim, this) || Freeable(sim, c);

    /// <summary>
    /// At work (hauling): the nearest of its colony's captives lying bound, on its feet, that nobody leads, which it can walk to
    /// and then on to a prison: it fetches it and leads it there (<see cref="ColonistTask.Escort"/>; the captive a step behind).
    /// None with no prison. Never by a site of a people at war with it.
    /// </summary>
    private bool TryEscort(ColonySim sim, int component)
    {
        if (IsCaptive || IsFolk || IsMachine || sim.Factions[Faction].IsCiv || !Prisons(sim).Any()) return false;
        Colonist? best = null;
        int bestD = int.MaxValue;
        foreach (var c in sim.Colonists)
        {
            if (!c.Bound || c.Faction != Faction || c.Downed || c.Dead || c.EscortedBy >= 0 || c.BoundBy >= 0 && c.BoundBy != Id) continue;
            int d = Math.Max(Math.Abs(c.Position.X - Position.X), Math.Abs(c.Position.Y - Position.Y)) + 2 * Math.Abs(c.Position.Z - Position.Z);
            if (d > bestD || best is not null && d == bestD && c.Id > best.Id) continue;
            int at = sim.Connectivity.ComponentOf(c.Position);
            if (at != component || c.PrisonCell(sim, at) is null || sim.Civs.Wars.Perilous(sim, Faction, c.Position)) continue;
            (best, bestD) = (c, d);
        }
        if (best is null) return false;
        var path = Route(sim, ReachableAround(sim, best.Position, component), best.Position);
        if (path is null) return false;
        best.BoundBy = Id;
        _escorting = best.Id;
        Begin(ColonistTask.Escort, best.Position, path);
        return true;
    }

    /// <summary>Escort, at the end of a leg: beside the captive, it takes it in hand and sets out for the prison; at the
    /// prison, the captive is unbound there (it lives by its fate from now on).</summary>
    private void EscortArrived(ColonySim sim)
    {
        var captive = _escorting >= 0 ? ById(sim, _escorting) : null;
        if (captive is null || !captive.Bound || captive.Faction != Faction || captive.Dead)
        {
            LetGoOfEscort(sim);
            Finish();
            return;
        }
        if (captive.EscortedBy != Id)
        {
            // Fetched: in hand, now to the prison.
            if (captive.BoundBy == Id) captive.BoundBy = -1;
            int component = sim.Connectivity.ComponentOf(Position);
            if (!InReach(Position, captive.Position) || component < 0 || captive.PrisonCell(sim, component) is not { } cell ||
                Route(sim, new HashSet<TilePos> { cell }, cell) is not { } path)
            {
                _escorting = -1;
                Finish();
                return;
            }
            Lead(captive);
            Begin(ColonistTask.Escort, cell, path);
            return;
        }
        // At the prison.
        captive.StopMoving();
        captive.Position = Position;
        captive.Unbind();
        _escorting = -1;
        sim.Announce($"{captive.Name} is held in your prison", Faction, EventKind.Good, captive.Id, Position);
        Finish();
    }

    /// <summary>An escort given up on the way: the captive lies bound where it is now.</summary>
    private void AbandonEscort(ColonySim sim)
    {
        if (_escorting >= 0 && ById(sim, _escorting) is { } c)
        {
            if (c.BoundBy == Id) c.BoundBy = -1;
            if (c.EscortedBy == Id) c.EscortedBy = -1;
        }
        _escorting = -1;
        sim.DownedVersion++;
    }

    private void ReleaseBind(ColonySim sim)
    {
        if (_bind >= 0 && ById(sim, _bind) is { } t && t.BoundBy == Id) t.BoundBy = -1;
        _bind = -1;
    }

    /// <summary>The captive it is leading (null: none, or the claim lapsed).</summary>
    internal Colonist? Led(ColonySim sim) =>
        _escorting >= 0 && ById(sim, _escorting) is { } c && c.EscortedBy == Id && c.IsCaptive && c.Bound && c.Faction == Faction ? c : null;

    /// <summary>Starts leading a bound captive of its own colony or people (it follows a step behind).</summary>
    private void Lead(Colonist captive)
    {
        _escorting = captive.Id;
        captive.EscortedBy = Id;
        _left = Position;
    }

    /// <summary>
    /// A drafted colonist binds the struck-down foes within <see cref="Balance.CaptureReachDrafted"/> before it chases runners:
    /// walks up and binds at once; they lie bound there. A people's fighter binds a colony's colonists the same way and leads
    /// one at a time away (<see cref="Escorting"/>), and takes up captives of its own left lying. False: nothing to do here.
    /// </summary>
    private bool BindingNear(ColonySim sim)
    {
        bool civ = sim.Factions[Faction].IsCiv;
        if (civ && Escorting(sim) is { } busy) return busy;
        var target = _bind >= 0 ? ById(sim, _bind) : null;
        if (target is not null && !target.Bindable(sim, this) && !(civ && Unled(target))) target = null;
        if (target is null)
        {
            ReleaseBind(sim);
            if ((sim.Tick + Id) % 20 != 0 || IsCaptive || IsMachine) return false;
            int component = sim.Connectivity.ComponentOf(Position);
            int bestD = Balance.CaptureReachDrafted;
            foreach (var c in sim.Colonists)
            {
                if (c == this || !(c.Downed || civ && Unled(c))) continue;
                int d = Math.Max(Math.Abs(c.Position.X - Position.X), Math.Abs(c.Position.Y - Position.Y)) + 2 * Math.Abs(c.Position.Z - Position.Z);
                if (d > bestD || target is not null && d == bestD && c.Id > target.Id || !(c.Bindable(sim, this) || civ && Unled(c))) continue;
                if (component < 0 || !ReachableAround(sim, c.Position, component).Any()) continue;
                (target, bestD) = (c, d);
            }
            if (target is null) return false;
            target.BoundBy = Id;
            _bind = target.Id;
        }
        if (InReach(Position, target.Position))
        {
            if (NextStep is not null) { AdvanceMove(sim); return true; } // finish the step it is on
            if (_chasing) StopMoving();
            ReleaseBind(sim);
            if (!Unled(target)) target.Capture(sim, Faction, this);
            if (civ && Unled(target)) Lead(target); // a people's fighter leads it away at once
            return true;
        }
        Chase(sim, target.Position);
        return true;

        bool Unled(Colonist c) => c.IsCaptive && c.Bound && c.Faction == Faction && c.EscortedBy < 0 && !c.Dead;
    }

    /// <summary>
    /// A people's fighter leading a captive: to its band's way off the map (raiders) or its site's heart (defenders), where
    /// the captive is carried off (<see cref="Civs.Wars.CarryAway"/>), unless a foe fit to fight comes near (it fights, the
    /// captive at its heels). Null: it leads none.
    /// </summary>
    private bool? Escorting(ColonySim sim)
    {
        if (Led(sim) is not { } led)
        {
            _escorting = -1;
            return null;
        }
        if (led.Downed || !InReach(Position, led.Position) && led.Position != Position)
        {
            // It can't walk yet (or has fallen behind): stand over it, unless a fighter comes.
            if (Spot(sim, Balance.WarSight, fight: false) is not null) return false;
            if (!InReach(Position, led.Position)) Chase(sim, led.Position);
            else if (NextStep is not null) AdvanceMove(sim);
            else if (_chasing) StopMoving();
            return true;
        }
        var band = sim.Civs.Wars.BandOf(Id);
        TilePos? home = band is not null ? band.Entry : sim.Civs.SiteOfChampion(Id)?.Center;
        if (home is not { } to)
        {
            sim.Civs.Wars.CarryAway(sim, this, led, band);
            _escorting = -1;
            return true;
        }
        int reach = band is not null ? 2 : Balance.EscortHome;
        if (Math.Max(Math.Abs(to.X - Position.X), Math.Abs(to.Y - Position.Y)) <= reach)
        {
            sim.Civs.Wars.CarryAway(sim, this, led, band);
            _escorting = -1;
            return true;
        }
        if (Spot(sim, Balance.WarSight, fight: false) is not null) return false; // a fighter near: it fights first
        Chase(sim, to);
        return true;
    }

    /// <summary>A led captive keeps a step behind its escort; one whose escort is gone (or let go) lies bound where it is.</summary>
    private void FollowEscort(ColonySim sim)
    {
        if (EscortedBy < 0) return;
        if (ById(sim, EscortedBy) is not { Dead: false, Downed: false } escort || escort._escorting != Id || escort.Faction != Faction)
        {
            EscortedBy = -1;
            sim.DownedVersion++; // lying bound again: someone may take it up
            return;
        }
        if (Position != escort.Position && Position != escort._left) { StopMoving(); Position = escort._left; }
    }

    // ---- A captive's life ---------------------------------------------------------------------------------------------

    /// <summary>A captive on its feet: rescued or escaped, else a prisoner (or an idle labourer) goes to its prison. True:
    /// that was the tick (it is gone, or walking there); false: it gets on with its life (eating, sleeping, its work).</summary>
    private bool CaptiveTick(ColonySim sim)
    {
        long t = sim.Tick;
        if (Task is ColonistTask.Fight or ColonistTask.Flee or ColonistTask.Rally) EndCombat();
        if ((t + Id) % 20 == 0 && Rescued(sim)) return true;
        if ((t + Id * 7L) % Needs.Day == 0 && CaptiveDay(sim)) return true;
        if (Bound)
        {
            // Bound: it lies where it was taken (or follows whoever leads it), doing nothing else.
            if (Task != ColonistTask.None || State != ColonistState.Idle) Abandon(sim);
            if (!Downed) FollowEscort(sim);
            return true;
        }
        if (Fate == Fate.Slave || Task != ColonistTask.None || State != ColonistState.Idle || _retryDelay > 0 && Fate == Fate.Labor) return false;
        if (Hungry || Tired || InPrison(sim) || (t + Id) % (Fate == Fate.Labor ? 60 : 20) != 0 || sim.PathBudgetExhausted) return false;
        int component = sim.Connectivity.ComponentOf(Position);
        if (component < 0 || PrisonCell(sim, component) is not { } cell) return false;
        var path = Route(sim, new HashSet<TilePos> { cell }, cell);
        if (path is null) return false;
        Begin(ColonistTask.ToPrison, cell, path);
        return true;
    }

    /// <summary>A fighter of its own people beside it (for one lying bound, any of its own on their feet), and no guard of its
    /// captors fit to fight near: freed, it goes with them.</summary>
    private bool Rescued(ColonySim sim)
    {
        if (Downed || CaptiveFrom < 0) return false;
        bool friend = false;
        foreach (var c in sim.Colonists)
        {
            if (c.Downed || c.Dead || c.IsMachine || c.IsCaptive || c.IsChild) continue;
            if (Math.Abs(c.Position.Z - Position.Z) > 1) continue;
            int d = Math.Max(Math.Abs(c.Position.X - Position.X), Math.Abs(c.Position.Y - Position.Y));
            if (c.Drafted && c.Faction == Faction && d <= Balance.RescueGuard && c.Health * 2 >= c.HealthCap) return false; // guarded
            if (c.Faction == CaptiveFrom && d <= Balance.RescueReach && (c.Drafted || Bound && !c.IsFolk)) friend = true;
        }
        if (!friend) return false;
        sim.Civs.Wars.SendHome(sim, this, $"{Name} has been freed by their own people");
        return true;
    }

    /// <summary>Whether a fit captor stands guard over it (within <see cref="Balance.RescueGuard"/>).</summary>
    private bool Guarded(ColonySim sim)
    {
        foreach (var c in sim.Colonists)
            if (c.Faction == Faction && c != this && !c.IsCaptive && !c.Downed && !c.Dead && !c.IsMachine && !c.IsChild &&
                Math.Abs(c.Position.Z - Position.Z) <= 1 && Math.Max(Math.Abs(c.Position.X - Position.X), Math.Abs(c.Position.Y - Position.Y)) <= Balance.RescueGuard &&
                c.Health * 2 >= c.HealthCap)
                return true;
        return false;
    }

    /// <summary>A captive's day: its mood (its belly, its fate), death if it has starved, and its chance to slip away.</summary>
    private bool CaptiveDay(ColonySim sim)
    {
        if (!sim.NeedsEnabled) return false;
        if (StarvingTicks >= Needs.StarvingLimit)
        {
            sim.QueueDeath(this, Lore.Voice.Say(sim, "captive_starved", Faction, Id, ("name", Name)));
            return true;
        }
        float food = Starving ? 0 : Hungry ? 0.5f : 1;
        float today = Math.Clamp(0.1f + 0.3f * food + (Fate == Fate.Slave ? 0.2f * sim.Factions[Faction].Society.Standard : 0.1f), 0, 1);
        Happiness += (today - Happiness) * Balance.MoodChange;
        UnhappyDays = Happiness < Needs.Unhappy ? UnhappyDays + 1 : 0;
        if (Downed) return false;
        float chance = Bound
            ? EscortedBy >= 0 || Guarded(sim) ? 0 : Balance.EscapeBound // lying bound: slips away unless watched
            : Balance.CaptiveEscape[(int)Fate - 1] * (Prisons(sim).Any() ? 1 : Balance.EscapeNoPrison) * (Happiness < Needs.Unhappy ? Balance.EscapeUnhappy : 1);
        if (Procedural.Noise.Hash(Id, (int)(sim.Tick / Needs.Day), 0x5c1, 977) >= chance) return false;
        sim.Civs.Wars.SendHome(sim, this, Bound ? $"{Name}, your captive, has slipped their bonds and got away" : $"{Name}, your {FateName(Fate).ToLowerInvariant()}, has escaped");
        return true;
    }

    public static string FateName(Fate f) => f switch
    {
        Fate.Prisoner => "Prisoner",
        Fate.Labor => "Prison labourer",
        Fate.Slave => "Slave",
        _ => "Free",
    };

    private string DescribeCaptive() => Task switch
    {
        ColonistTask.Bind => State == ColonistState.Working ? "binding a captive" : "going to bind a captive",
        ColonistTask.ToPrison => "going to the prison",
        ColonistTask.Escort => _escorting >= 0 && State == ColonistState.Moving ? "leading a captive" : "fetching a captive",
        _ => "",
    };

    // ---- Snapshot -----------------------------------------------------------------------------------------------------

    private void SettleCaptive()
    {
        _bind = -1;
        BoundBy = -1;
        _escorting = -1;
        EscortedBy = -1;
    }

    private void SnapSaveCaptive(BinaryWriter w)
    {
        w.Write((byte)Fate); w.Write(CaptiveFrom); w.Write(CaptiveSince); w.Write(SlaveSince); w.Write(WasLevy);
        w.Write(Bound); // version 39
    }

    private void SnapLoadCaptive(BinaryReader r)
    {
        Fate = (Fate)r.ReadByte(); CaptiveFrom = r.ReadInt32(); CaptiveSince = r.ReadInt64(); SlaveSince = r.ReadInt64(); WasLevy = r.ReadBoolean();
        Bound = !Net.SnapIO.Before(39) && r.ReadBoolean();
    }
}
