using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>
/// A mending rite (<see cref="Rites"/>) has two hands in it. First a hauler carries the patient to the alchemy room's circle and
/// lays it there (Hauling work; it trains nothing: carrying a body is no craft). Then an alchemist of
/// <see cref="Balance.RiteAlchemy"/> alchemy or better (Industry work) walks to the circle, works the rite over it and, done,
/// spends the relic to make the colonist whole. That trains alchemy (<see cref="Balance.XpRite"/>): a real rite, never practice.
/// Both are the <see cref="ColonistTask.Rite"/> task; <see cref="_riteCarry"/> says which.
/// </summary>
public sealed partial class Colonist
{
    /// <summary>The rite it is working or carrying the patient to (by id; -1: none).</summary>
    private int _rite = -1;
    /// <summary>It is the rite's carrier (fetching the patient, then carrying it), not its alchemist.</summary>
    private bool _riteCarry;
    /// <summary>The patient is in its arms (on the way to the circle).</summary>
    private bool _riteHolding;

    /// <summary>The colonist carrying it to a mending rite's circle (-1: none). A claim: not saved, cleared by Settle.</summary>
    public int CarriedBy { get; internal set; } = -1;

    /// <summary>It lies in a circle waiting for (or under) its mending rite.</summary>
    public bool InRiteCircle(ColonySim sim) => sim.Rites.OfPatient(Id) is { Placed: true };

    /// <summary>
    /// A patient of a mending rite: carried, it goes where its carrier goes; laid in the circle, it lies there till the rite is
    /// done; asked for and not yet fetched, it waits where it is for its carrier. True: that was its tick.
    /// </summary>
    private bool TickRitePatient(ColonySim sim)
    {
        if (CarriedBy >= 0)
        {
            if (ById(sim, CarriedBy) is { Dead: false } carrier && carrier._rite >= 0 && carrier._riteHolding && sim.Rites.ById(carrier._rite) is { } r && r.Patient == Id)
            {
                if (Task != ColonistTask.None || State != ColonistState.Idle) Abandon(sim);
                StopMoving();
                Position = carrier.Position;
                return true;
            }
            CarriedBy = -1; // put down (or let fall) where it is
        }
        if (Downed || IsFolk || IsMachine || IsCaptive || sim.Rites.All.Count == 0 || sim.Rites.OfPatient(Id) is not { } rite) return false; // (the downed lie still anyway)
        if (!rite.Placed && Hungry && sim.NeedsEnabled) return false; // a meal while it waits (it comes back to wait)
        if (Task != ColonistTask.None || State != ColonistState.Idle) Abandon(sim);
        return true;
    }

    /// <summary>At work (hauling): a rite's patient not yet in its circle, which it can walk to and carry there.</summary>
    private bool TryRiteCarry(ColonySim sim, int component)
    {
        if (sim.Rites.All.Count == 0 || IsFolk || IsChild || IsCaptive) return false;
        foreach (var rite in sim.Rites.All)
        {
            if (rite.Faction != Faction || rite.Placed || rite.Carrier >= 0 && rite.Carrier != Id || rite.Patient == Id || !Rites.Valid(sim, rite)) continue;
            var patient = ById(sim, rite.Patient)!;
            if (patient.CarriedBy >= 0 || sim.Connectivity.ComponentOf(patient.Position) != component && sim.Connectivity.ComponentOf(patient.Position) >= 0) continue;
            if (_pathFailed.Contains(patient.Position)) continue;
            if (sim.PathBudgetExhausted)
            {
                _deferred = true;
                return false;
            }
            var path = Route(sim, ReachableAround(sim, patient.Position, component), patient.Position);
            if (path is null)
            {
                _pathFailed.Add(patient.Position);
                continue;
            }
            _rite = rite.Id;
            _riteCarry = true;
            _riteHolding = false;
            rite.Carrier = Id;
            Begin(ColonistTask.Rite, patient.Position, path);
            return true;
        }
        return false;
    }

    private bool TryRite(ColonySim sim, int component)
    {
        if (sim.Rites.All.Count == 0 || IsFolk || IsChild || IsCaptive || SkillLevel(SkillBook.Alchemy) < Balance.RiteAlchemy) return false;
        foreach (var rite in sim.Rites.All)
        {
            if (!rite.Placed || rite.Faction != Faction || rite.Patient == Id || rite.Alchemist >= 0 && rite.Alchemist != Id || !Rites.Valid(sim, rite)) continue;
            var circle = Rites.Circle(sim.Rooms.ById(rite.Room)!)!;
            if (_pathFailed.Contains(circle.Origin)) continue;
            if (sim.PathBudgetExhausted)
            {
                _deferred = true;
                return false;
            }
            var goals = new HashSet<TilePos>();
            foreach (var c in circle.Cells) goals.UnionWith(ReachableAround(sim, c, component));
            var path = goals.Count > 0 ? Route(sim, goals, circle.Origin) : null;
            if (path is null)
            {
                _pathFailed.Add(circle.Origin);
                continue;
            }
            _rite = rite.Id;
            _riteCarry = false;
            rite.Alchemist = Id;
            Begin(ColonistTask.Rite, circle.Origin, path);
            return true;
        }
        return false;
    }

    private MendingRite? MyRite(ColonySim sim) =>
        _rite >= 0 && sim.Rites.ById(_rite) is { } r && (_riteCarry ? r.Carrier : r.Alchemist) == Id && Rites.Valid(sim, r) ? r : null;

    private void ArriveRite(ColonySim sim)
    {
        if (MyRite(sim) is not { } rite) { Abandon(sim); return; }
        var circle = Rites.Circle(sim.Rooms.ById(rite.Room)!)!;
        if (_riteCarry)
        {
            var patient = ById(sim, rite.Patient)!;
            if (!_riteHolding)
            {
                // Beside the patient: up it comes, and off to the circle.
                if (!InReach(Position, patient.Position) || patient.CarriedBy >= 0) { Abandon(sim); return; }
                int component = sim.Connectivity.ComponentOf(Position);
                var goals = new HashSet<TilePos>();
                foreach (var c in circle.Cells) goals.UnionWith(ReachableAround(sim, c, component));
                if (component < 0 || goals.Count == 0 || Route(sim, goals, circle.Origin) is not { } path) { Abandon(sim); return; }
                if (patient.Task != ColonistTask.None || patient.State != ColonistState.Idle) patient.Abandon(sim);
                patient.StopMoving();
                patient.CarriedBy = Id;
                _riteHolding = true;
                Begin(ColonistTask.Rite, circle.Origin, path);
                return;
            }
            // At the circle: laid down in it.
            if (!circle.Cells.Any(c => InReach(Position, c))) { Abandon(sim); return; }
            StartWorking(HandleTicks);
            return;
        }
        if (!circle.Cells.Any(c => InReach(Position, c))) { Abandon(sim); return; }
        StartWorking(Balance.RiteTicks);
    }

    private void FinishRite(ColonySim sim)
    {
        if (MyRite(sim) is { } rite)
        {
            if (_riteCarry)
            {
                var patient = ById(sim, rite.Patient)!;
                patient.CarriedBy = -1;
                patient.StopMoving();
                patient.Position = Rites.Circle(sim.Rooms.ById(rite.Room)!)!.Origin;
                rite.Placed = true;
                rite.Carrier = -1;
                sim.Rites.Touch();
                sim.DownedVersion++; // (alchemists look for the work)
            }
            else
            {
                sim.Rites.Complete(sim, rite, this);
                Learn(sim, SkillBook.Alchemy, Balance.XpRite);
            }
        }
        _rite = -1;
        _riteCarry = _riteHolding = false;
        Finish();
    }

    private void ReleaseRite(ColonySim sim)
    {
        if (_rite >= 0 && sim.Rites.ById(_rite) is { } r)
        {
            if (_riteCarry && r.Carrier == Id)
            {
                r.Carrier = -1;
                if (ById(sim, r.Patient) is { } p && p.CarriedBy == Id) p.CarriedBy = -1; // put down where it is
            }
            if (!_riteCarry && r.Alchemist == Id) r.Alchemist = -1;
        }
        _rite = -1;
        _riteCarry = _riteHolding = false;
    }

    /// <summary>Made whole by a mending rite: every wound closed, every lost or crushed part back, its blood full.</summary>
    internal void MendWhole(ColonySim sim)
    {
        if (PlainBody) { _health = HealthCap; return; }
        _injuries.RestoreWhole();
        Refresh(Ctx(sim));
    }

    private string DescribeRite() => _riteCarry
        ? _riteHolding ? State == ColonistState.Working ? "laying a patient in the circle" : "carrying a patient to the circle" : "fetching a patient for a rite"
        : State == ColonistState.Working ? "working a mending rite" : "going to work a mending rite";
}
