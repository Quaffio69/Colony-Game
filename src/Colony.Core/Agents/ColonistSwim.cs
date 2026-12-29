using Colony.Core.Industry;
using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>Where a colonist stands in the water (read fresh each tick from the water; for views and descriptions).</summary>
public enum WaterState : byte { Dry, Wading, Swimming, Sunk }

/// <summary>
/// Swimming (<c>docs/design/people.md</c>, Swimming). Every colonist has a swimming skill (0..100), rolled from its race's
/// body when it first lives (<see cref="RaceBody"/>: dwarves are born nearly unable, aliens middling, the sea people
/// near the best), that grows with time in the water but never past its race's cap. In water deeper than
/// <see cref="Balance.DeepDepth"/> one with <see cref="Balance.SwimFloat"/> or more swims at the surface, slow or quick by
/// skill; one with less bobs and sinks, trudging the bottom with its head under. Under water it holds its breath (a
/// race's <see cref="RaceBody.Breath"/>; gills need none); once breath runs low it drops what it was doing and makes for
/// the nearest air, and out of breath it drowns, a little health at a time. Paths weigh water by the walker: a sinker
/// goes well round a lake, a fish-person through it, a swimmer by whichever is quicker. Folk (flow-field counts) don't
/// swim; porters and levies (folk out of their halls as colonists) do, by their race.
/// </summary>
public sealed partial class Colonist
{
    /// <summary>Swimming skill in tenths (0..1000), or -1 until rolled from its race's body (its first tick, or after its
    /// colony took a side).</summary>
    private short _swim = -1;
    /// <summary>Breath left under water (ticks), or -1: full.</summary>
    private int _breath = -1;
    private ColonySim? _weightSim;
    private Func<TilePos, float>? _pathWeight;

    /// <summary>Its swimming skill, 0..100.</summary>
    public float Swimming => Math.Max((short)0, _swim) / 10f;
    /// <summary>Where it stands in the water this tick.</summary>
    public WaterState InWater { get; private set; }
    /// <summary>Its head is under water (holding its breath, unless it has gills).</summary>
    public bool HeadUnder { get; private set; }
    /// <summary>Breath left, 0..1 of its race's.</summary>
    public float BreathLeft(ColonySim sim) => _breath < 0 ? 1f : Math.Clamp(_breath / (float)BodyOf(sim).Breath, 0f, 1f);

    internal int SwimRaw => _swim;
    internal int BreathRaw => _breath;

    /// <summary>The race it was born (a captive stays its own people).</summary>
    public int RaceIn(ColonySim sim)
    {
        int f = IsCaptive && (uint)CaptiveFrom < (uint)sim.Factions.Count ? CaptiveFrom : Faction;
        return (uint)f < (uint)sim.Factions.Count ? sim.Factions[f].Race : 0;
    }

    public RaceBody BodyOf(ColonySim sim) => Catalog.Race(RaceIn(sim)).Body;

    /// <summary>Its colony took a side: it is rolled again as one of them (only ever at founding, or in dev mode).</summary>
    internal void ForgetSwim()
    {
        _swim = -1;
        _breath = -1;
    }

    private void RollSwim(RaceBody body)
    {
        float roll = Procedural.Noise.Hash(Id, 0x5717, 31, 977);
        int tenths = body.SwimLow * 10 + (int)(roll * ((body.SwimHigh - body.SwimLow) * 10 + 1));
        _swim = (short)Math.Clamp(tenths, 0, body.SwimCap * 10);
    }

    private bool Floats => !Downed && _swim >= Balance.SwimFloat * 10;

    /// <summary>
    /// The water's tick: where it stands, practice, breath, drowning, and (head under, breath running low) making for the
    /// air. True when that took the tick.
    /// </summary>
    private bool TickWater(ColonySim sim)
    {
        if (IsMachine || _aboard) { InWater = WaterState.Dry; HeadUnder = false; return false; }
        var body = BodyOf(sim);
        if (_swim < 0) RollSwim(body);
        if (_swim > body.SwimCap * 10) _swim = (short)(body.SwimCap * 10); // (its colony changed side in dev mode)
        if (_breath < 0 || _breath > body.Breath) _breath = body.Breath;

        var (depth, airless) = sim.Water.DepthAt(Position);
        InWater = depth < Balance.WadeDepth ? WaterState.Dry : depth < Balance.DeepDepth ? WaterState.Wading
            : Floats ? WaterState.Swimming : WaterState.Sunk;
        HeadUnder = Downed ? depth >= Balance.DownedHeadDepth : InWater == WaterState.Swimming ? airless : depth >= Balance.HeadDepth;

        // Practice: time in the water makes a better swimmer, up to what its race can be.
        if (InWater != WaterState.Dry && !Downed && _swim < body.SwimCap * 10)
        {
            int every = InWater == WaterState.Wading ? 4 * Balance.SwimPracticeTicks : Balance.SwimPracticeTicks;
            if ((sim.Tick + Id) % every == 0) _swim++;
        }

        if (HeadUnder && !body.Gills && !IsCaptive) // (a captive is kept alive: its captors of the deep hold it in an air pocket)
        {
            if (_breath > 0) _breath--;
            else if ((sim.Tick + Id) % Balance.DrownEvery == 0 && Drown(sim)) return true;
        }
        else if (_breath < body.Breath) _breath = Math.Min(body.Breath, _breath + Balance.BreathRegain);

        if (!HeadUnder || body.Gills || Downed || IsCaptive)
        {
            if (Task == ColonistTask.Surface) Finish();
            return false;
        }
        if (Task != ColonistTask.Surface)
        {
            if (BreathEnough(sim, body)) return false; // on with the job (a ford it can hold its breath across, a flooded dig)
            if ((sim.Tick + Id) % 20 != 0 && _breath > 0) return false; // looked lately and found no way up: look again soon
            // The job it was on lies past more water than its breath: it gives it up until the world changes (as a path
            // that failed), rather than diving for it again and again.
            if (JobTarget is { } gaveUp && Task != ColonistTask.Surface)
            {
                if (_pathFailedConnectivity != sim.Connectivity.Version) { _pathFailed.Clear(); _pathFailedConnectivity = sim.Connectivity.Version; }
                _pathFailed.Add(gaveUp);
            }
            if (Task != ColonistTask.None || State != ColonistState.Idle || CarryingCount > 0) Abandon(sim);
            if (NextStep is not null) StopMoving();
            sim.PathSearches++;
            var path = Pathfinder.FindNearest(sim.World, Position, p => CanBreathe(sim, p), out var air, 4000, PathWeight(sim));
            if (path is null) return false; // nowhere to come up within reach: it does what it can where it is
            Begin(ColonistTask.Surface, air, path);
            return true;
        }
        if (State == ColonistState.Moving && AdvanceMove(sim) == MoveResult.Moving) return true;
        Finish(); // there, or the way was lost: it looks again next tick if still under
        return true;
    }

    /// <summary>
    /// Under water, whether it has breath enough to carry on. On its way somewhere: if the air along its path (the step it
    /// is on, then the rest) lies within the breath it has left; a path that ends under water needs
    /// <see cref="Balance.SurfaceAt"/> of its breath to spare at the end. Otherwise (working, idle): while it has that much.
    /// Worked out afresh each tick from the path, so nothing needs carrying across a save.
    /// </summary>
    private bool BreathEnough(ColonySim sim, RaceBody body)
    {
        float spare = body.Breath * Balance.SurfaceAt;
        if (State != ColonistState.Moving || NextStep is null && _path.Count == 0) return _breath > spare;
        bool floats = _swim >= Balance.SwimFloat * 10;
        float run = NextStep is null ? 0 : (_stepTicksTotal - _stepTicksDone);
        var at = NextStep ?? Position;
        foreach (var q in _path)
        {
            var (depth, airless) = sim.Water.DepthAt(at);
            if (!(floats ? depth >= Balance.DeepDepth && airless : depth >= Balance.HeadDepth)) return run < _breath; // air there
            float moves = at.Z != q.Z ? Movement.ClimbUpCost : at.X != q.X && at.Y != q.Y ? Movement.DiagonalCost : Movement.FlatCost;
            run += moves * TicksPerFlatStep * WaterStep(sim, q, path: false);
            if (run >= _breath) return false;
            at = q;
        }
        var (d, a) = sim.Water.DepthAt(at);
        bool endUnder = floats ? d >= Balance.DeepDepth && a : d >= Balance.HeadDepth;
        return run + (endUnder ? spare : 0) < _breath;
    }

    /// <summary>Out of breath under water: it loses health, and at none it drowns. True when it drowned.</summary>
    private bool Drown(ColonySim sim)
    {
        LastHurt = sim.Tick;
        Health -= Balance.DrownDamage;
        if (Health > 0) return false;
        Health = 0;
        if (!Downed)
        {
            Downed = true;
            sim.DownedVersion++;
            _foe = -1;
            Abandon(sim);
            StopMoving();
        }
        sim.QueueDeath(this, Lore.Voice.Say(sim, "drowned", Faction, Id, ("name", Name)));
        return true;
    }

    /// <summary>It could breathe standing (or swimming) in this cell.</summary>
    private bool CanBreathe(ColonySim sim, TilePos p)
    {
        if (!Movement.IsStandable(sim.World, p)) return false;
        var (depth, airless) = sim.Water.DepthAt(p);
        return depth < Balance.HeadDepth || Floats && !airless;
    }

    /// <summary>
    /// How much longer a step into <paramref name="q"/> takes it than a dry one for everyone (its race on land, wading,
    /// swimming by skill, trudging the bottom). For paths (<paramref name="path"/>) a tile it would cross with its head
    /// under and no gills weighs <see cref="Balance.DrownPathFactor"/> times more again.
    /// </summary>
    internal float WaterStep(ColonySim sim, TilePos q, bool path)
    {
        var body = BodyOf(sim);
        var (depth, airless) = sim.Water.DepthAt(q);
        if (depth < Balance.WadeDepth) return body.LandStep;
        if (depth < Balance.DeepDepth) return Balance.WadeStep * MathF.Min(1f, body.SwimStep);
        bool floats = _swim >= Balance.SwimFloat * 10; // (the walker's own skill, not whether it is struck down now)
        float step;
        bool under;
        if (floats)
        {
            float t = (_swim / 10f - Balance.SwimFloat) / (100f - Balance.SwimFloat);
            step = (Balance.SwimStepSlow + (Balance.SwimStepFast - Balance.SwimStepSlow) * Math.Clamp(t, 0f, 1f)) * body.SwimStep;
            under = airless;
        }
        else
        {
            step = Balance.SinkStep;
            under = depth >= Balance.HeadDepth;
        }
        return path && under && !body.Gills ? step * Balance.DrownPathFactor : step;
    }

    /// <summary>Its weighting of tiles for path searches over a box (null where there is no water in it and it walks
    /// like everyone: plain costs are the same and cheaper).</summary>
    private Func<TilePos, float>? PathWeight(ColonySim sim, TilePos min, TilePos max)
    {
        if (IsMachine || _aboard) return null;
        if (!sim.Water.AnyWetIn(min.X - 1, min.Y - 1, max.X + 1, max.Y + 1)) return BodyOf(sim).LandStep == 1f ? null : PathWeight(sim);
        return PathWeight(sim);
    }

    private Func<TilePos, float> PathWeight(ColonySim sim)
    {
        if (_pathWeight is null || _weightSim != sim)
        {
            _weightSim = sim;
            _pathWeight = q => WaterStep(sim, q, path: true);
        }
        return _pathWeight;
    }

    /// <summary>
    /// Whether it can walk a planned path without drowning: no stretch of it with its head under takes longer than
    /// <see cref="Balance.BreathPlan"/> of its breath (of what is left, if it is under now). Gills always can. A path that
    /// fails is no way at all for it: a dwarf won't try a river it can't hold its breath across (it goes round, bridges
    /// it or tunnels under), and a war band of them never comes over one.
    /// </summary>
    private bool FitsBreath(ColonySim sim, TilePos from, List<TilePos> path)
    {
        if (IsMachine || _aboard || path.Count == 0) return true;
        var body = BodyOf(sim);
        if (body.Gills) return true;
        if (_swim < 0) RollSwim(body);
        bool floats = _swim >= Balance.SwimFloat * 10;
        bool Under(TilePos q)
        {
            var (depth, airless) = sim.Water.DepthAt(q);
            return floats ? depth >= Balance.DeepDepth && airless : depth >= Balance.HeadDepth;
        }
        float budget = (from == Position && HeadUnder && _breath >= 0 ? _breath : body.Breath) * Balance.BreathPlan;
        float run = 0;
        var at = from;
        foreach (var q in path)
        {
            if (!Under(q)) run = 0;
            else
            {
                float moves = at.Z != q.Z ? Movement.ClimbUpCost : at.X != q.X && at.Y != q.Y ? Movement.DiagonalCost : Movement.FlatCost;
                run += moves * TicksPerFlatStep * WaterStep(sim, q, path: false);
                if (run > budget) return false;
            }
            at = q;
        }
        return true;
    }

    /// <summary>Its head would be under water in this cell and it has no gills (a long trip's legs never end in one).</summary>
    private bool Drowns(ColonySim sim, TilePos p)
    {
        if (IsMachine || _aboard) return false;
        var body = BodyOf(sim);
        if (body.Gills) return false;
        var (depth, airless) = sim.Water.DepthAt(p);
        return _swim >= Balance.SwimFloat * 10 ? depth >= Balance.DeepDepth && airless : depth >= Balance.HeadDepth;
    }

    /// <summary>A step's time for the water and its body (1: a dry step as anyone takes it).</summary>
    private float StepWeight(ColonySim sim, TilePos to) => IsMachine || _aboard ? 1f : WaterStep(sim, to, path: false);

    private void SnapSaveSwim(BinaryWriter w)
    {
        w.Write(_swim);
        w.Write(_breath);
    }

    private void SnapLoadSwim(BinaryReader r)
    {
        _swim = r.ReadInt16();
        _breath = r.ReadInt32();
    }
}
