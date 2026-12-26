namespace Colony.Core.Commands;

// ---- The chronicle (docs/design/culture.md) ----------------------------------------------------------------------------

/// <summary>Names the issuing colony's era: the one it is in now, or (<paramref name="Begin"/>) a new one beginning now.
/// At most <see cref="Lore.Chronicle.EraNameMax"/> characters.</summary>
public sealed record NameEra(string Name, bool Begin) : Command
{
    public override string Apply(ColonySim sim) => sim.Chronicle.NameEra(sim, Player, Name ?? "", Begin);
}
