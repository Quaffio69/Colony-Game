namespace Colony.Core.Commands;

// ---- The chronicle (docs/design/culture.md) ----------------------------------------------------------------------------

/// <summary>Names the issuing colony's era: the one it is in now, or (<paramref name="Begin"/>) a new one beginning now.
/// At most <see cref="Lore.Chronicle.EraNameMax"/> characters.</summary>
public sealed record NameEra(string Name, bool Begin) : Command
{
    public override string Apply(ColonySim sim) => sim.Chronicle.NameEra(sim, Player, Name ?? "", Begin);
}

/// <summary>
/// The issuing colony flies a new banner (<see cref="Lore.Heraldry"/>): a field, a division, a second tincture, a charge
/// from its race's set and the charge's ink, all by index.
/// </summary>
public sealed record SetBanner(Lore.Banner Banner) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (!Lore.Heraldry.Valid(Banner)) return "No such banner";
        if ((uint)Player >= (uint)sim.Factions.Count) return "No such colony";
        var f = sim.Factions[Player];
        if (f.IsCiv) return "A people's banner is its own";
        if (f.Banner == Banner) return $"{f.Name} already flies that banner";
        f.Banner = Banner;
        return $"{f.Name} flies a new banner: {Lore.Heraldry.Blazon(Banner, f.Race)}";
    }
}
