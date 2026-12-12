using Colony.Core.Relics;
using Colony.Core.World;

namespace Colony.Core.Commands;

// ---- Relics (docs/design/relics.md) -----------------------------------------------------------------------------------

/// <summary>Commissions a relic at a monument (its keeper makes it, for a cost from its store; see
/// <see cref="Relics.Relics.CommissionBlock"/>).</summary>
public sealed record CommissionRelic(TilePos Cell) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.RoomAt(Cell) is not { } room || !room.Type.IsCulture) return "No monument there";
        if (sim.Relics.CommissionBlock(sim, room, Player) is { } why) return why;
        return sim.Relics.BeginCommission(sim, room);
    }
}

/// <summary>Lays a relic the colony holds in one of its rooms: a bed in a home, an idol in a monument, anything else
/// enshrined (its grandeur adds to a monument's).</summary>
public sealed record KeepRelic(int Relic, TilePos Cell) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Relics.ById(Relic) is not { } r || !Relics.Relics.HeldBy(r, Player)) return "Your colony doesn't hold that relic";
        if (sim.Rooms.RoomAt(Cell) is not { } room || room.Faction != Player) return "Lay it in a room of your own";
        if (r.Place == RelicPlace.Room && r.Holder == room.Id) return $"«{r.Name}» is there already";
        string how = r.Def.Slot == RelicSlot.Installed ? "set" : "enshrined";
        sim.Relics.Lay(sim, r, room, $"{how} in {room.Name}");
        string note = r.Kind == RelicKind.Bed && !room.Type.IsHome ? " (a bed works only in a home: for those who live there)"
            : r.Def.Slot != RelicSlot.Installed && !room.Type.IsCulture ? " (only a monument's grandeur grows by what is enshrined)" : "";
        return $"«{r.Name}» is {how} in {room.Name}{note}";
    }
}

/// <summary>Hands a relic the colony holds to one of its colonists, who bears it (its powers work for them).</summary>
public sealed record HandRelic(int Relic, int Colonist) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Relics.ById(Relic) is not { } r || !Relics.Relics.HeldBy(r, Player)) return "Your colony doesn't hold that relic";
        if (sim.Colonists.FirstOrDefault(c => c.Id == Colonist) is not { } c || c.Faction != Player) return "No such colonist of yours";
        if (!Relics.Relics.CanBear(sim, c)) return $"{c.Name} can't bear a relic (folk, machines, children, captives and the struck down can't)";
        if (r.Place == RelicPlace.Bearer && r.Holder == c.Id) return $"{c.Name} bears it already";
        sim.Relics.Give(sim, r, c, $"given to {c.Name}");
        return $"{c.Name} now bears «{r.Name}»";
    }
}

/// <summary>Gives a relic the colony holds to a people: back to its makers (they warm to you greatly and let go their
/// grudge over it) or as a gift.</summary>
public sealed record GiveRelic(int Relic, int Civ) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Relics.ById(Relic) is not { } r || !Relics.Relics.HeldBy(r, Player)) return "Your colony doesn't hold that relic";
        if ((uint)Civ >= (uint)sim.Civs.All.Count) return "No such people";
        var civ = sim.Civs.All[Civ];
        if (sim.Civs.Wars.AtWar(sim, Player, civ.Faction)) return $"You are at war with {civ.Name}";
        return sim.Relics.Return(sim, r, civ, Player);
    }
}
