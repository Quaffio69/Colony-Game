using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>
/// Working a console (<see cref="Machinery"/>): Construction work. A console asked for switches with nobody on the way gets a
/// colonist, who walks to it (to its cell or one beside it), works its levers a moment and throws every switch asked; that
/// teaches a little Artifice.
/// </summary>
public sealed partial class Colonist
{
    /// <summary>The console it is going to work (by id; -1: none).</summary>
    private int _console = -1;

    private ControlConsole? MyConsole(ColonySim sim) =>
        _console >= 0 && sim.Machinery.ConsoleById(_console) is { } c && c.Worker == Id && c.Pending.Count > 0 ? c : null;

    /// <summary>At work (construction): a console with switches asked and nobody on the way, which it can walk to.</summary>
    private bool TryOperate(ColonySim sim, int component)
    {
        if (sim.Machinery.Consoles.Count == 0 || IsChild || IsCaptive || IsMachine || IsPorter) return false;
        foreach (var c in sim.Machinery.Consoles)
        {
            if (c.Faction != Faction || c.Pending.Count == 0 || c.Worker >= 0 || c.Operator >= 0 || _pathFailed.Contains(c.Cell)) continue;
            var spots = new HashSet<TilePos>();
            foreach (var s in new[] { c.Cell, c.Cell.Offset(1, 0, 0), c.Cell.Offset(-1, 0, 0), c.Cell.Offset(0, 1, 0), c.Cell.Offset(0, -1, 0) })
                if (sim.World.InBounds(s) && Navigation.Movement.IsStandable(sim.World, s) && sim.Connectivity.ComponentOf(s) == component) spots.Add(s);
            if (spots.Count == 0) continue;
            if (sim.PathBudgetExhausted)
            {
                _deferred = true;
                return false;
            }
            var path = Route(sim, spots, c.Cell);
            if (path is null)
            {
                _pathFailed.Add(c.Cell);
                continue;
            }
            _console = c.Id;
            sim.Machinery.Claim(c, Id);
            Begin(ColonistTask.Operate, c.Cell, path);
            return true;
        }
        return false;
    }

    private void ArriveOperate(ColonySim sim)
    {
        if (MyConsole(sim) is not { } c || Math.Max(Math.Abs(Position.X - c.Cell.X), Math.Abs(Position.Y - c.Cell.Y)) > 1 || Position.Z != c.Cell.Z) { Abandon(sim); return; }
        StartWorking(Balance.ConsoleWorkTicks);
    }

    /// <summary>The levers are worked: every switch asked of the console is thrown.</summary>
    private void FinishOperate(ColonySim sim)
    {
        if (MyConsole(sim) is { } c)
        {
            sim.Machinery.Work(sim, c, this);
            LearnFromWork(sim, Balance.XpOperate);
        }
        _console = -1;
        Finish();
    }

    private void ReleaseOperate(ColonySim sim)
    {
        if (_console >= 0 && sim.Machinery.ConsoleById(_console) is { } c) sim.Machinery.Release(c, Id);
        _console = -1;
    }

    private string DescribeOperate() => State == ColonistState.Working ? "working the console's levers" : "going to work a console";
}

/// <summary>
/// A console's operator (docs/design/world.md, Consoles): a folk the player posts at a console (<see cref="Commands.SetOperator"/>).
/// It steps out of the nearest hall (still counted in it, like a levy), stands by the console under arms and at ease, and works
/// it: every switch asked is thrown as soon as it is there, it shuts the gates and raises the drawbridges in reach when foes or
/// hunting beasts come near (and opens them again once all is quiet), and now and then it pulls the wrong lever. It stays
/// until it is sent home or dies; a new one is posted only by hand.
/// </summary>
public sealed partial class Colonist
{
    /// <summary>The console it minds (by id; -1: it is no operator).</summary>
    public int OperatorOf { get; internal set; } = -1;
    public bool IsOperator => OperatorOf >= 0;
    /// <summary>The hall it came from (room id): one who dies is a folk that hall loses.</summary>
    public int OperatorHall { get; internal set; } = -1;

    /// <summary>Makes it a console's operator: no work, frail as a levy, under arms at ease at its post, working the levers.</summary>
    internal void SetUpOperator(ColonySim sim, int hall, ControlConsole c, TilePos post)
    {
        OperatorOf = c.Id;
        OperatorHall = hall;
        _inj = null; // (folk keep no body: a plain pool of health)
        for (int w = 0; w < WorkTypes; w++) _priority[w] = 0;
        Health = Math.Min(Health, Balance.LevyHealth);
        SetDrafted(sim, true);
        AtEase = true; // (never moved with the squad)
        OrderDuty(post, c.Cell, long.MaxValue);
    }

    /// <summary>Whether it stands at its console's levers (beside it or on it, on its level, up and well).</summary>
    public bool AtPost(ControlConsole c) =>
        !Dead && !Downed && !IsCaptive && Position.Z == c.Cell.Z && Math.Max(Math.Abs(Position.X - c.Cell.X), Math.Abs(Position.Y - c.Cell.Y)) <= 1;
}
