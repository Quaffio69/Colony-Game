using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Agents;

namespace ColonyGame;

/// <summary>
/// Each hall's furniture (<see cref="HallLayout.Arrange"/>), cached per room until the rooms or its tier change. Shared by
/// <see cref="HomeView"/> (which draws it) and <see cref="FolkView"/> (whose figures walk the aisles, sit and sleep in it).
/// </summary>
public static class HallFurnishing
{
    private static ColonySim? _sim;
    private static readonly Dictionary<int, (int Version, int Tier, List<Placement> Layout)> Cache = new();

    public static List<Placement> Of(ColonySim sim, FolkDistrict d)
    {
        if (!ReferenceEquals(sim, _sim)) { _sim = sim; Cache.Clear(); } // a new world: room ids start again
        if (Cache.TryGetValue(d.Room.Id, out var c) && c.Version == sim.Rooms.Version && c.Tier == d.Tier) return c.Layout;
        var layout = HallLayout.Arrange(d.Room, sim.World, d.Tier, sim.Rooms.IsPartBlocked);
        Cache[d.Room.Id] = (sim.Rooms.Version, d.Tier, layout);
        return layout;
    }

    /// <summary>Changes when any hall's furniture would: the rooms, or a hall's tier.</summary>
    public static long Signature(ColonySim sim)
    {
        long sig = sim.Rooms.Version * 7919L;
        foreach (var f in sim.Factions)
            foreach (var d in f.Folk.Districts) sig += (d.Room.Id * 31L + d.Tier + 1) * 131;
        return sig;
    }
}
