using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>
/// Dowsing (<see cref="Dowsings"/>): Mining work. The dowser walks to the spot the player clicked with the rods and holds
/// them out until the player's reading comes in (or the rods have waited long enough for a rough one); the reading teaches
/// Dowsing (<see cref="Dowsings.Read"/>: by how good it was, nothing at a spot read before).
/// </summary>
public sealed partial class Colonist
{
    /// <summary>The dowsing it is on (by id; -1: none).</summary>
    private int _dowse = -1;

    private Dowsing? MyDowse(ColonySim sim) =>
        _dowse >= 0 && sim.Dowsings.ById(_dowse) is { } d && d.Worker == Id && d.Stage != DowseStage.Read ? d : null;

    /// <summary>At work (mining): a dowsing asked for that nobody has gone to, which it can walk to.</summary>
    private bool TryDowse(ColonySim sim, int component)
    {
        if (sim.Dowsings.All.Count == 0 || IsChild || IsCaptive || IsMachine || IsPorter) return false;
        foreach (var d in sim.Dowsings.All)
        {
            if (d.Faction != Faction || d.Stage != DowseStage.Asked || d.Worker >= 0 || _pathFailed.Contains(d.Cell)) continue;
            if (sim.Connectivity.ComponentOf(d.Cell) != component) continue;
            if (sim.PathBudgetExhausted)
            {
                _deferred = true;
                return false;
            }
            var path = Route(sim, new HashSet<TilePos> { d.Cell }, d.Cell);
            if (path is null)
            {
                _pathFailed.Add(d.Cell);
                continue;
            }
            _dowse = d.Id;
            sim.Dowsings.Claim(d, Id);
            Begin(ColonistTask.Dowse, d.Cell, path);
            return true;
        }
        return false;
    }

    private void ArriveDowse(ColonySim sim)
    {
        if (MyDowse(sim) is not { } d || Position != d.Cell) { Abandon(sim); return; }
        sim.Dowsings.Arrive(sim, d, this);
        StartWorking(int.MaxValue / 4); // the rods held out until the reading comes in (Dowsings.Read ends it)
    }

    /// <summary>The reading is in (<see cref="Dowsings.Read"/>): the lesson, and back to work.</summary>
    internal void FinishDowse(ColonySim sim, float xp)
    {
        if (Task != ColonistTask.Dowse) return;
        if (xp > 0) LearnFromWork(sim, xp);
        _dowse = -1;
        Finish();
    }

    private void ReleaseDowse(ColonySim sim)
    {
        if (_dowse >= 0 && sim.Dowsings.ById(_dowse) is { } d) sim.Dowsings.Release(d, Id);
        _dowse = -1;
    }

    private string DescribeDowse() => State == ColonistState.Working ? "holding out the dowsing rods" : "going to dowse";
}
