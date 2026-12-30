using Colony.Core.World;

namespace Colony.Core.Commands;

// ---- Moving furniture (docs/design/people.md, Moving furniture) ---------------------------------------------------------

/// <summary>
/// Moves the statue or built workshop station at <paramref name="From"/> (any of its cells; or a piece lying loose there) to
/// <paramref name="To"/> (a statue's cell, a station's origin), facing 0..3 (a station is turned when odd): checked by the rules
/// that build it there. A hauler takes it down, carries it whole and sets it up (<see cref="Orders.Relocations"/>). A move
/// already ordered for the piece goes to the new place instead. Only its own colony may move it.
/// </summary>
public sealed record MoveFurniture(TilePos From, TilePos To, int Facing) : Command
{
    public override string Apply(ColonySim sim) => sim.Relocations.Order(sim, Player, From, To, Facing);
}

/// <summary>Calls off the move of the piece standing or lying at <paramref name="Cell"/> (or bound there): standing, it stays;
/// already taken down, it is left lying where it was put down.</summary>
public sealed record CancelMove(TilePos Cell) : Command
{
    public override string Apply(ColonySim sim) => sim.Relocations.Cancel(sim, Player, Cell);
}
