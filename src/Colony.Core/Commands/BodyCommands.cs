using Colony.Core.World;

namespace Colony.Core.Commands;

// ---- Hospitals and healing (docs/design/injuries.md) -------------------------------------------------------------------

/// <summary>Sets the hospital at <paramref name="Cell"/>: how many beds it sets up (and of what tier) and how much medicine
/// its crates keep (<see cref="Agents.Hospitals"/>).</summary>
public sealed record SetHospital(TilePos Cell, int Beds, int Tier, int Medicine) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.RoomAt(Cell) is not { Type.IsHospital: true } room) return "No hospital there";
        if (room.Faction != Player) return "That hospital belongs to another colony";
        if (sim.Hospitals.Of(room.Id) is not { } h) return "That hospital isn't open yet";
        sim.Hospitals.Set(h, Beds, Tier, Medicine);
        return $"{room.Name}: {h.BedsWanted} beds ({Agents.Hospitals.BedItem(h.BedTier).Name.ToLowerInvariant()}), {h.MedicineWanted} {Agents.Hospitals.Medicine.Name.ToLowerInvariant()} kept";
    }
}

/// <summary>Assigns a colonist (by id) as a doctor of the hospital at <paramref name="Cell"/>, or (<paramref name="On"/> false)
/// lets it go.</summary>
public sealed record AssignDoctor(TilePos Cell, int Colonist, bool On) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.RoomAt(Cell) is not { Type.IsHospital: true } room) return "No hospital there";
        if (room.Faction != Player) return "That hospital belongs to another colony";
        if (sim.Hospitals.Of(room.Id) is not { } h) return "That hospital isn't open yet";
        if (Agents.Hospitals.AssignBlock(sim, h, Colonist, On) is { } why) return why;
        return sim.Hospitals.Assign(sim, h, Colonist, On);
    }
}
