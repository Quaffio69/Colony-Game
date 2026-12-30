using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>
/// A colonist in hospital (<see cref="Hospitals"/>; <c>docs/design/injuries.md</c>, Hospitals): hurt enough
/// (<see cref="Injuries.WantsHospital"/>), it walks to the nearest free bed of its colony's hospitals and lies in it (a sleep
/// that lasts until it is mended, or hungry) while its wounds heal faster and the hospital's doctors treat it.
/// </summary>
public sealed partial class Colonist
{
    /// <summary>The hospital bed it lies in or is walking to (-1: none; a claim, let go when its task ends).</summary>
    private int _bed = -1;
    public int HospitalBed => _bed;
    /// <summary>When it went to its hospital bed: a wound tended before that is looked at again by the hospital's doctors.</summary>
    private long _admitted;

    /// <summary>Lying in a hospital bed now (not on the way to one).</summary>
    public bool InHospital => _bed >= 0 && Task == ColonistTask.Sleep && State == ColonistState.Working;

    /// <summary>The bed it lies in, if it lies in one.</summary>
    private HospitalBed? LyingIn(ColonySim sim) => InHospital ? sim.Hospitals.Bed(_bed) : null;

    /// <summary>A free bed for it, if it is hurt enough and its colony has one in reach.</summary>
    private HospitalBed? BedFor(ColonySim sim)
    {
        if (IsFolk || IsMachine || IsCaptive || Drafted || Downed || sim.PathBudgetExhausted) return null;
        if (!sim.Hospitals.AnyIn(Faction) || !_injuries.WantsHospital) return null;
        int component = sim.Connectivity.ComponentOf(Position);
        return component < 0 ? null : sim.Hospitals.FreeBed(sim, Faction, component, Position);
    }

    /// <summary>Goes to a free hospital bed if it is hurt enough and its colony has one in reach.</summary>
    private bool TryHospital(ColonySim sim)
    {
        if (BedFor(sim) is not { } bed) return false;
        if (Route(sim, new HashSet<TilePos> { bed.Head }, bed.Head) is not { } path) return false;
        if (Task == ColonistTask.Leisure) EndLeisure(sim);
        _sleepRate = Housing.RestRate(null, this);
        Begin(ColonistTask.Sleep, bed.Head, path);
        _bed = bed.Id;
        _admitted = sim.Tick;
        bed.Patient = Id;
        return true;
    }

    /// <summary>A patient's sleep: rested or not, it stays until mended; hunger gets it up (it comes back after its meal).</summary>
    private void TickPatient(ColonySim sim)
    {
        Rest = Math.Min(Needs.FullRest, Rest + _sleepRate);
        if (_injuries.Mended || Hungry && sim.NeedsEnabled || sim.Hospitals.Bed(_bed) is null) Finish();
    }

    /// <summary>Healing in its hospital bed, against awake: better beds heal faster.</summary>
    private float HospitalRest(ColonySim sim) =>
        LyingIn(sim) is { } bed ? Balance.HealHospital * (1 + Balance.HospitalBedTier * (bed.Tier - 1)) : Balance.HealAsleep;

    /// <summary>Lies down where it stands (tests: healing asleep against a hospital bed).</summary>
    internal void SleepNow() => StartSleeping(onTheFloor: true);

    private string DescribePatient() => State == ColonistState.Working ? "in a hospital bed" : "going to hospital";
}
