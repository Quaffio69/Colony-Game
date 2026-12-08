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
        bool levy = IsLevy;
        string people = sim.Civs.OfFaction(from)?.Name ?? sim.Factions[from].Name;
        sim.Civs.Wars.Captured(sim, this, from, captor);
        if (levy)
        {
            sim.Factions[from].Folk.LevyFell(LevyOf); // a folk lost to its hall
            LevyOf = -1;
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
        sim.Announce($"{Name} of {people} has been taken captive{(by is not null ? $" by {by.Name}" : "")}", captor);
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
                Fate.Labor => (Work)w is Work.Industry or Work.Trading ? (byte)0 : (Work)w == Work.Construction ? (byte)3 : (byte)2,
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
        Fate.Labor => work is Work.Industry or Work.Trading,
        Fate.Slave => work == Work.Trading,
        _ => false,
    };

    // ---- Binding a struck-down foe ------------------------------------------------------------------------------------

    /// <summary>At work: the nearest struck-down foe within <see cref="Balance.CaptureReach"/> it can walk to, to bind.</summary>
    private bool TryBind(ColonySim sim, int component)
    {
        if (!sim.Civs.Wars.Any || IsCaptive || IsFolk || sim.Factions[Faction].IsCiv) return false;
        Colonist? best = null;
        int bestD = Balance.CaptureReach;
        foreach (var c in sim.Colonists)
        {
            if (!c.Downed || c == this) continue;
            int d = Math.Max(Math.Abs(c.Position.X - Position.X), Math.Abs(c.Position.Y - Position.Y)) + 2 * Math.Abs(c.Position.Z - Position.Z);
            if (d > bestD || best is not null && d == bestD && c.Id > best.Id || !c.Bindable(sim, this)) continue;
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
        if (target is not null && InReach(Position, target.Position) && target.Bindable(sim, this)) target.Capture(sim, Faction, this);
        Finish();
    }

    private void ReleaseBind(ColonySim sim)
    {
        if (_bind >= 0 && ById(sim, _bind) is { } t && t.BoundBy == Id) t.BoundBy = -1;
        _bind = -1;
    }

    /// <summary>
    /// A drafted colonist binds the struck-down foes within <see cref="Balance.CaptureReachDrafted"/> before it chases runners:
    /// walks up and binds at once. A
    /// people's champion carries off a colony's colonists instead (<see cref="Civs.Wars.CarryOff"/>). False: none to bind.
    /// </summary>
    private bool BindingNear(ColonySim sim)
    {
        var target = _bind >= 0 ? ById(sim, _bind) : null;
        if (target is not null && !target.Bindable(sim, this)) target = null;
        if (target is null)
        {
            ReleaseBind(sim);
            if ((sim.Tick + Id) % 20 != 0 || IsCaptive || IsMachine) return false;
            if (sim.Factions[Faction].IsCiv && !sim.Civs.Wars.CanCarry(this)) return false; // its band carries all it can
            int component = sim.Connectivity.ComponentOf(Position);
            int bestD = Balance.CaptureReachDrafted;
            foreach (var c in sim.Colonists)
            {
                if (!c.Downed || c == this) continue;
                int d = Math.Max(Math.Abs(c.Position.X - Position.X), Math.Abs(c.Position.Y - Position.Y)) + 2 * Math.Abs(c.Position.Z - Position.Z);
                if (d > bestD || target is not null && d == bestD && c.Id > target.Id || !c.Bindable(sim, this)) continue;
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
            if (sim.Factions[Faction].IsCiv) { if (sim.Civs.Wars.CanCarry(this)) sim.Civs.Wars.CarryOff(sim, this, target); }
            else target.Capture(sim, Faction, this);
            return true;
        }
        Chase(sim, target.Position);
        return true;
    }

    // ---- A captive's life ---------------------------------------------------------------------------------------------

    /// <summary>A captive on its feet: rescued or escaped, else a prisoner (or an idle labourer) goes to its prison. True:
    /// that was the tick (it is gone, or walking there); false: it gets on with its life (eating, sleeping, its work).</summary>
    private bool CaptiveTick(ColonySim sim)
    {
        long t = sim.Tick;
        if (Task is ColonistTask.Fight or ColonistTask.Flee or ColonistTask.Rally) EndCombat();
        if ((t + Id) % 20 == 0 && sim.Civs.Wars.Any && Rescued(sim)) return true;
        if ((t + Id * 7L) % Needs.Day == 0 && CaptiveDay(sim)) return true;
        if (Fate == Fate.Slave || Task != ColonistTask.None || State != ColonistState.Idle || _retryDelay > 0 && Fate == Fate.Labor) return false;
        if (Hungry || Tired || InPrison(sim) || (t + Id) % (Fate == Fate.Labor ? 60 : 20) != 0 || sim.PathBudgetExhausted) return false;
        int component = sim.Connectivity.ComponentOf(Position);
        if (component < 0 || PrisonCell(sim, component) is not { } cell) return false;
        var path = Route(sim, new HashSet<TilePos> { cell }, cell);
        if (path is null) return false;
        Begin(ColonistTask.ToPrison, cell, path);
        return true;
    }

    /// <summary>A fighter of its own people beside it, and no guard of its captors fit to fight near: freed, it goes with them.</summary>
    private bool Rescued(ColonySim sim)
    {
        if (Downed) return false;
        bool friend = false;
        foreach (var c in sim.Colonists)
        {
            if (!c.Drafted || c.Downed || c.Dead || c.IsMachine || c.IsCaptive) continue;
            int d = Math.Max(Math.Abs(c.Position.X - Position.X), Math.Abs(c.Position.Y - Position.Y));
            if (Math.Abs(c.Position.Z - Position.Z) > 1) continue;
            if (c.Faction == Faction && d <= Balance.RescueGuard && c.Health * 2 >= c.HealthCap) return false; // guarded
            if (c.Faction == CaptiveFrom && d <= Balance.RescueReach) friend = true;
        }
        if (!friend) return false;
        sim.Civs.Wars.SendHome(sim, this, $"{Name} has been freed by their own people");
        return true;
    }

    /// <summary>A captive's day: its mood (its belly, its fate), death if it has starved, and its chance to slip away.</summary>
    private bool CaptiveDay(ColonySim sim)
    {
        if (!sim.NeedsEnabled) return false;
        if (StarvingTicks >= Needs.StarvingLimit)
        {
            sim.QueueDeath(this, $"{Name}, your captive, has starved to death");
            return true;
        }
        float food = Starving ? 0 : Hungry ? 0.5f : 1;
        float today = Math.Clamp(0.1f + 0.3f * food + (Fate == Fate.Slave ? 0.2f * sim.Factions[Faction].Society.Standard : 0.1f), 0, 1);
        Happiness += (today - Happiness) * Balance.MoodChange;
        UnhappyDays = Happiness < Needs.Unhappy ? UnhappyDays + 1 : 0;
        if (Downed) return false;
        float chance = Balance.CaptiveEscape[(int)Fate - 1] * (Prisons(sim).Any() ? 1 : Balance.EscapeNoPrison) * (Happiness < Needs.Unhappy ? Balance.EscapeUnhappy : 1);
        if (Procedural.Noise.Hash(Id, (int)(sim.Tick / Needs.Day), 0x5c1, 977) >= chance) return false;
        sim.Civs.Wars.SendHome(sim, this, $"{Name}, your {FateName(Fate).ToLowerInvariant()}, has escaped");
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
        _ => "",
    };

    // ---- Snapshot -----------------------------------------------------------------------------------------------------

    private void SettleCaptive()
    {
        _bind = -1;
        BoundBy = -1;
    }

    private void SnapSaveCaptive(BinaryWriter w)
    {
        w.Write((byte)Fate); w.Write(CaptiveFrom); w.Write(CaptiveSince); w.Write(SlaveSince); w.Write(WasLevy);
    }

    private void SnapLoadCaptive(BinaryReader r)
    {
        Fate = (Fate)r.ReadByte(); CaptiveFrom = r.ReadInt32(); CaptiveSince = r.ReadInt64(); SlaveSince = r.ReadInt64(); WasLevy = r.ReadBoolean();
    }
}
