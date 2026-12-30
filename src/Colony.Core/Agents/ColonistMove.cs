using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>
/// Moving a statue or workshop station (<see cref="Relocations"/>): Hauling work, for a champion or a folk porter. The mover
/// walks to the piece and takes it down (or, lying loose, picks it up), carries it to where it is to go and sets it up. Taking it
/// down and setting it up are construction work and train Construction (by their ticks, as building does); the carrying
/// between trains nothing. All one <see cref="ColonistTask.Move"/> task; <see cref="_moveHolding"/> says which leg.
/// </summary>
public sealed partial class Colonist
{
    /// <summary>The move it is on (by id; -1: none).</summary>
    private int _move = -1;
    /// <summary>The piece is in its arms (on the way to where it goes).</summary>
    private bool _moveHolding;

    /// <summary>The move it is working on (-1: none), so the moves can tell a mover that went off to something else.</summary>
    internal int MoveId => Task == ColonistTask.Move ? _move : -1;

    private Relocation? MyMove(ColonySim sim) =>
        _move >= 0 && sim.Relocations.ById(_move) is { } r && r.Worker == Id && r.To is not null ? r : null;

    /// <summary>Where a mover stands to work on the piece: round a statue's cell (not in it), round a station's cells.</summary>
    private static HashSet<TilePos> MoveSpots(ColonySim sim, Relocation r, bool destination, int component)
    {
        var spots = new HashSet<TilePos>();
        if (destination)
        {
            foreach (var c in sim.Relocations.Footprint(sim, r)) spots.UnionWith(ReachableAround(sim, c, component));
            if (r.Kind == MoveKind.Statue && r.To is { } to) spots.Remove(to);
            return spots;
        }
        if (Relocations.StandingPart(sim, r) is { } p)
        {
            foreach (var c in p.Cells) spots.UnionWith(ReachableAround(sim, c, component));
            return spots;
        }
        spots.UnionWith(ReachableAround(sim, r.Where, component));
        if (!r.Loose) spots.Remove(r.From);
        return spots;
    }

    /// <summary>Whether it stands where it can work on the piece (or its destination).</summary>
    private static bool InMoveReach(ColonySim sim, Relocation r, TilePos at, bool destination)
    {
        if (destination) return sim.Relocations.Footprint(sim, r).Any(c => InReach(at, c));
        if (Relocations.StandingPart(sim, r) is { } p) return p.Cells.Any(c => InReach(at, c));
        return InReach(at, r.Where);
    }

    /// <summary>At work (hauling): a piece ordered moved that nobody is moving, whose destination it can reach too.</summary>
    private bool TryRelocate(ColonySim sim, int component)
    {
        if (sim.Relocations.All.Count == 0 || IsChild || IsCaptive || IsMachine) return false;
        foreach (var r in sim.Relocations.All)
        {
            if (r.Faction != Faction || r.To is null || r.Worker >= 0 || r.Carried || _pathFailed.Contains(r.Where)) continue;
            if (sim.Relocations.Problem(sim, r) is not null) continue; // (the moves' tick sends it nowhere)
            if (MoveSpots(sim, r, destination: true, component).Count == 0) continue; // can't get it there from here
            var spots = MoveSpots(sim, r, destination: false, component);
            if (spots.Count == 0) continue;
            if (sim.PathBudgetExhausted)
            {
                _deferred = true;
                return false;
            }
            var path = Route(sim, spots, r.Where);
            if (path is null)
            {
                _pathFailed.Add(r.Where);
                continue;
            }
            _move = r.Id;
            _moveHolding = false;
            sim.Relocations.Claim(r, Id);
            Begin(ColonistTask.Move, r.Where, path);
            return true;
        }
        return false;
    }

    private void ArriveMove(ColonySim sim)
    {
        if (MyMove(sim) is not { } r) { Abandon(sim); return; }
        if (!InMoveReach(sim, r, Position, _moveHolding)) { Abandon(sim); return; }
        if (_moveHolding)
        {
            if (sim.Relocations.Problem(sim, r) is { } problem)
            {
                sim.Relocations.Stranded(sim, r, Position, problem);
                _move = -1;
                _moveHolding = false;
                Finish();
                return;
            }
            StartWorking(sim.Relocations.InstallTicks(sim, r));
            return;
        }
        StartWorking(r.Loose ? HandleTicks : sim.Relocations.UninstallTicks(sim, r));
    }

    private void FinishMove(ColonySim sim)
    {
        if (MyMove(sim) is not { } r) { Abandon(sim); return; }
        if (!_moveHolding)
        {
            bool wasStanding = !r.Loose;
            int ticks = sim.Relocations.UninstallTicks(sim, r);
            if (!sim.Relocations.TakeUp(sim, r, Position)) { Abandon(sim); return; }
            if (wasStanding) LearnFromWork(sim, ticks * Balance.XpPerWorkTick); // taking it down is real construction work
            _moveHolding = true;
            int component = sim.Connectivity.ComponentOf(Position);
            var spots = component >= 0 ? MoveSpots(sim, r, destination: true, component) : new HashSet<TilePos>();
            var path = spots.Count > 0 ? Route(sim, spots, r.To!.Value) : null;
            if (path is null)
            {
                Abandon(sim); // put down here: someone fetches it from here (or it is sent elsewhere)
                return;
            }
            Begin(ColonistTask.Move, r.To!.Value, path);
            return;
        }
        int install = sim.Relocations.InstallTicks(sim, r);
        string name = sim.Relocations.Name(sim, r);
        if (!sim.Relocations.SetUp(sim, r))
        {
            sim.Relocations.Stranded(sim, r, Position, sim.Relocations.Problem(sim, r) ?? "it won't stand there");
            _move = -1;
            _moveHolding = false;
            Finish();
            return;
        }
        LearnFromWork(sim, install * Balance.XpPerWorkTick);
        _move = -1;
        _moveHolding = false;
        Finish();
    }

    /// <summary>Gives up a move: the piece is put down where it stands (if it was carrying it), for anyone to fetch.</summary>
    private void ReleaseMove(ColonySim sim)
    {
        if (_move >= 0 && sim.Relocations.ById(_move) is { } r) sim.Relocations.PutDown(r, Id, Position);
        _move = -1;
        _moveHolding = false;
    }

    private string DescribeMove(ColonySim? sim = null) => (_moveHolding, State) switch
    {
        (true, ColonistState.Working) => "setting up a piece it moved",
        (true, _) => "carrying a piece to where it goes",
        (false, ColonistState.Working) => "taking down a piece to move it",
        _ => "going to move a piece",
    };
}
