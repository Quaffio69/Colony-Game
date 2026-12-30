using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>
/// An alchemist working a mending rite (<see cref="Rites"/>): Industry work for one of <see cref="Balance.RiteAlchemy"/>
/// alchemy or better; it walks to the alchemy room's circle, works the rite there and, done, spends the relic to make the
/// colonist whole. It trains alchemy (<see cref="Balance.XpRite"/>): a real rite, never practice.
/// </summary>
public sealed partial class Colonist
{
    /// <summary>The rite it is working (by id; -1: none).</summary>
    private int _rite = -1;

    private bool TryRite(ColonySim sim, int component)
    {
        if (sim.Rites.All.Count == 0 || IsFolk || IsChild || IsCaptive || SkillLevel(SkillBook.Alchemy) < Balance.RiteAlchemy) return false;
        foreach (var rite in sim.Rites.All)
        {
            if (rite.Faction != Faction || rite.Alchemist >= 0 && rite.Alchemist != Id || !Rites.Valid(sim, rite)) continue;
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
            rite.Alchemist = Id;
            Begin(ColonistTask.Rite, circle.Origin, path);
            return true;
        }
        return false;
    }

    private MendingRite? MyRite(ColonySim sim) => _rite >= 0 && sim.Rites.ById(_rite) is { } r && r.Alchemist == Id && Rites.Valid(sim, r) ? r : null;

    private void ArriveRite(ColonySim sim)
    {
        if (MyRite(sim) is not { } rite || !Rites.Circle(sim.Rooms.ById(rite.Room)!)!.Cells.Any(c => InReach(Position, c))) { Abandon(sim); return; }
        StartWorking(Balance.RiteTicks);
    }

    private void FinishRite(ColonySim sim)
    {
        if (MyRite(sim) is { } rite)
        {
            sim.Rites.Complete(sim, rite, this);
            Learn(sim, SkillBook.Alchemy, Balance.XpRite);
        }
        _rite = -1;
        Finish();
    }

    private void ReleaseRite(ColonySim sim)
    {
        if (_rite >= 0 && sim.Rites.ById(_rite) is { } r && r.Alchemist == Id) r.Alchemist = -1;
        _rite = -1;
    }

    /// <summary>Made whole by a mending rite: every wound closed, every lost or crushed part back, its blood full.</summary>
    internal void MendWhole(ColonySim sim)
    {
        if (PlainBody) { _health = HealthCap; return; }
        _injuries.RestoreWhole();
        Refresh(Ctx(sim));
    }

    private string DescribeRite() => State == ColonistState.Working ? "working a mending rite" : "going to work a mending rite";
}
