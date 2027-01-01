using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Agents;

namespace ColonyGame;

/// <summary>
/// Each hall's hamlet (<see cref="HallLayout.Arrange"/>), cached per room until the rooms, its tier or its stories (its
/// folk, a dozen at a time) change. Shared by <see cref="HomeView"/> (which draws the houses) and <see cref="FolkView"/>
/// (whose figures walk the streets and go in and out of the doors).
/// </summary>
public static class HallFurnishing
{
    private static ColonySim? _sim;
    private static readonly Dictionary<int, (int Version, int Tier, int Stories, List<HamletPiece> Layout)> Cache = new();

    public static List<HamletPiece> Of(ColonySim sim, FolkDistrict d)
    {
        if (!ReferenceEquals(sim, _sim)) { _sim = sim; Cache.Clear(); Markets.Clear(); } // a new world: room ids start again
        int stories = HallLayout.Stories(d.Count);
        if (Cache.TryGetValue(d.Room.Id, out var c) && c.Version == sim.Rooms.Version && c.Tier == d.Tier && c.Stories == stories) return c.Layout;
        var layout = HallLayout.Arrange(d.Room, sim.World, d.Tier, d.Count, sim.Rooms.IsPartBlocked);
        Cache[d.Room.Id] = (sim.Rooms.Version, d.Tier, stories, layout);
        return layout;
    }

    private static readonly Dictionary<int, (int Version, List<HamletPiece> Layout)> Markets = new();

    /// <summary>A market's rows of stalls and aisles (<see cref="MarketLayout.Arrange"/>): a stall round each of its crates,
    /// cached until the rooms change (a crate set or taken away bumps them).</summary>
    public static List<HamletPiece> Market(ColonySim sim, Colony.Core.Industry.Room room)
    {
        if (!ReferenceEquals(sim, _sim)) { _sim = sim; Cache.Clear(); Markets.Clear(); }
        if (Markets.TryGetValue(room.Id, out var m) && m.Version == sim.Rooms.Version) return m.Layout;
        var crates = new List<Colony.Core.World.TilePos>();
        foreach (var part in room.Parts)
            if (part.Role == Colony.Core.Industry.PartRole.Input && !part.Removed) crates.Add(part.Cells[0]);
        var layout = MarketLayout.Arrange(room, sim.World, crates, c => sim.Rooms.PartAt(c) != null || sim.Rooms.IsPartBlocked?.Invoke(c) == true);
        Markets[room.Id] = (sim.Rooms.Version, layout);
        return layout;
    }

    /// <summary>Changes when any hall's hamlet would: the rooms, or a hall's tier or stories.</summary>
    public static long Signature(ColonySim sim)
    {
        long sig = sim.Rooms.Version * 7919L;
        foreach (var f in sim.Factions)
            foreach (var d in f.Folk.Districts) sig += (d.Room.Id * 31L + d.Tier + 1) * 131 + (d.Room.Id + 7L) * 104729L * HallLayout.Stories(d.Count);
        return sig;
    }
}
