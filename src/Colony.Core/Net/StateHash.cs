using Colony.Core.World;

namespace Colony.Core.Net;

/// <summary>
/// A fingerprint of the simulation for desync checks between peers: the tick, every colonist (position, task, needs,
/// colony), every item pile, designations, stockpiles, rooms, blueprints and the world's chunk versions. Combines
/// entries order-independently (registries may enumerate in different orders) with a fixed 64-bit mix, never
/// <see cref="HashCode"/>, whose seed differs per process.
/// </summary>
public static class StateHash
{
    private static ulong Mix(ulong h)
    {
        h ^= h >> 33;
        h *= 0xff51afd7ed558ccdUL;
        h ^= h >> 33;
        h *= 0xc4ceb9fe1a85ec53UL;
        h ^= h >> 33;
        return h;
    }

    private static ulong Of(params long[] values)
    {
        ulong h = 0x9e3779b97f4a7c15UL;
        foreach (long v in values) h = Mix(h ^ (ulong)v) + 0x9e3779b97f4a7c15UL;
        return h;
    }

    /// <summary>A string as a number (FNV-1a: fixed, unlike string.GetHashCode).</summary>
    private static long Text(string s)
    {
        ulong h = 14695981039346656037UL;
        foreach (char c in s) h = (h ^ c) * 1099511628211UL;
        return (long)h;
    }

    private static long Pos(TilePos p) => ((long)p.Z << 42) | ((long)(p.Y & 0x1fffff) << 21) | (uint)(p.X & 0x1fffff);

    public static ulong Compute(ColonySim sim)
    {
        ulong sum = Of(sim.Tick, sim.Colonists.Count, sim.Designations.Count, sim.Stockpiles.Count, sim.Rooms.All.Count, sim.Constructions.Count,
            sim.World.UnseenCells, sim.DevMode ? 1 : 0, sim.DevInstantOrders ? 1 : 0, sim.World.Sky?.VeiledCount ?? -1);
        foreach (var c in sim.Colonists)
            sum += Of(1, c.Id, Pos(c.Position), (long)c.Task, (long)c.State, c.Satiety, (long)(c.Rest * 1000), c.Faction, c.CarryingCount, c.Education,
                c.Health, c.Downed ? 1 : 0, c.Drafted ? 1 : 0, c.Weapon?.Index ?? -1, c.Armour?.Index ?? -1, c.Shield?.Index ?? -1, (long)c.Machine, c.Fuel, c.Vehicle?.Id ?? -1, c.LevyOf * 7919L + c.OperatorOf, c.Pack.Sum(p => p.Type.Index * 131L + p.Count), (long)c.Fate, c.CaptiveFrom, c.Bound ? 1 : 0, c.SwimRaw, c.BreathRaw, c.TalkHash() * 3 + (c.AtEase ? 1 : 0));
        foreach (var c in sim.Colonists)
            if (c.Wounds + c.Falls + c.Felled > 0 || c.Epithet.Length > 0) sum += Of(62, c.Id, Text(c.Epithet), Text(c.EpithetArg), c.Wounds, c.Falls, c.Felled);
        foreach (var c in sim.Colonists) sum += Of(70, c.Id, c.BodyHash(), c.SkillHash()); // bodies and skills (snapshot 70)
        foreach (var c in sim.Colonists) sum += Of(80, c.Id, c.Calling); // callings (snapshot 79)
        foreach (var c in sim.Colonists) sum += Of(81, c.Id, c.ClothesMil); // clothes (snapshot 81)
        foreach (var (p, pile) in sim.Items.All)
            sum += Of(2, Pos(p), pile.Type.Index, pile.Count, pile.Reserved);
        foreach (var (p, kind) in sim.Designations.All)
            sum += Of(3, Pos(p), (long)kind, sim.Designations.OwnerOf(p), sim.Designations.PriorityOf(p));
        foreach (var p in sim.Stockpiles.Cells)
            sum += Of(4, Pos(p), sim.Stockpiles.OwnerOf(p));
        foreach (var (p, rack) in sim.Stockpiles.Racks)
            sum += Of(10, Pos(p), rack.Levels, rack.Facing);
        foreach (var f in sim.Factions)
        {
            sum += Of(17, f.Id, Text(f.Player), Text(f.PlayerKey), f.Race, f.RaceChosen ? 1 : 0, f.Banner.Hash());
            var folk = f.Folk;
            sum += Of(21, f.Id, folk.Total, folk.OnTheMove, folk.Arrived, folk.Departed, folk.Recruited, folk.Prosperity);
            foreach (var d in folk.Districts) sum += Of(22, f.Id, d.Room.Id, d.Units, d.Tier, d.RiseDays, d.FallDays, (int)d.PorterRestUntil, d.LevySetting * 2 + (d.Squad ? 1 : 0));
            sum += Of(24, f.Id, folk.Visiting, folk.Pilgrims, folk.Settled, folk.Emigrated, folk.Immigrated);
            foreach (var s in folk.Sites) sum += Of(25, f.Id, s.Room.Id, s.Visitors * 7 + s.Locals, s.Room.HallWants.Count, s.Room.Rank * 31 + s.Room.Keeper, s.Room.Store * 131L + s.Room.Made, s.Room.FestivalUntil + s.Room.PerkLevels.Sum() * 977L, s.Room.Grandeur * 2L + (s.Room.Great ? 1 : 0));
        }
        foreach (var z in sim.Stockpiles.Zones())
            sum += Of(16, z.Id, z.Faction, z.Priority, z.Reach, z.Cap, z.Reserve ? 1 : 0, (long)z.Access, z.CellCount, z.Fingerprint);
        sum += Of(11, sim.Regrowth.Count, sim.Regrowth.Greened);
        sum += Of(53, sim.Scouting.Parties.Count, sim.Scouting.Hash());
        sum += Of(60, sim.Chronicle.All.Count, sim.Chronicle.Hash());
        sum += Of(61, sim.Works.All.Count, sim.Works.Hash());
        sum += Of(63, sim.Epithets.Hash());
        sum += Of(64, sim.Ways.Hash());
        sum += Of(65, sim.Council.Hash());
        sum += Of(66, sim.Faith.Hash());
        sum += Of(68, sim.Inn.Hash());
        sum += Of(72, sim.Hospitals.Hash());
        sum += Of(73, sim.Rites.Hash());
        sum += Of(71, sim.Statues.Count, sim.Statues.Hash());
        sum += Of(92, sim.Engravings.Count, sim.Engravings.Hash());
        sum += Of(77, sim.Relocations.All.Count, sim.Relocations.Hash());
        sum += Of(78, sim.Courts.All.Count, sim.Courts.Hash());
        sum += Of(79, sim.Nobility.All.Count, sim.Nobility.Hash());
        sum += Of(39, sim.Reforestation.Count, sim.Reforestation.Sprouted);
        foreach (var f in sim.Factions)
            for (int c = 0; c < Nature.Farms.Crops.Length; c++)
                if (sim.Farms.LimitOf(f.Id, Nature.Farms.Crops[c]) is var limit and > 0) sum += Of(38, f.Id, c, limit);
        sum += Of(40, sim.Farms.FolkCount, sim.Farms.Version);
        sum += Of(15, sim.Mist.ActiveCells, sim.Mist.Total);
        foreach (var r in sim.Rooms.All)
        {
            sum += Of(5, r.Id, r.Cells.Count, r.Parts.Count, r.Faction, r.Parts.Sum(p => p.Limit),
                r.Parts.Sum(p => p.OrderList.Sum(o => (long)o.Recipe.Output.Index * 1009 + o.Priority * 31 + o.Limit * 7 + o.Credit)) + r.Parts.Sum(p => p.Recipe is { } x ? (long)x.Output.Index : 0));
            if (r.HandCrates || r.Parts.Any(p => p.Auto)) sum += Of(42, r.Id, r.HandCrates ? 1 : 0, r.Parts.Sum(p => p.Auto ? (long)p.Id : 0));
            if (r.Chartered || r.HandBatches > 0)
                sum += Of(23, r.Id, (r.Chartered ? 1 : 0) + (r.GuildUnpaid ? 2 : 0), r.HandBatches, r.GuildBatches, r.Parts.Sum(p => (long)p.GuildLeft * 31 + p.GuildUnits));
        }
        foreach (var bp in sim.Constructions.All)
            sum += Of(6, Pos(bp.Cell), (long)bp.Kind, bp.Faction, Pos(bp.Target));
        sum += Of(7, sim.World.EdgeRevision, sim.World.CoverRevision, sim.Deaths);
        foreach (var d in sim.Constructions.Dormers) sum += Of(41, Pos(d));
        foreach (var b in sim.Conveyors.All)
        {
            sum += Of(18, b.Id, b.Faction, b.Length, b.Unbuilt, b.Blocked, (long)b.From.Kind, Pos(b.From.Cell), (long)b.To.Kind, Pos(b.To.Cell), b.FilterPrint, b.Packets);
            for (int i = 0; i < b.Length; i++)
                if (b.PacketAt(i) is { Empty: false } p) sum += Of(19, b.Id, i, p.Type.Index, p.Count, p.Dest);
        }
        sum += Of(20, (long)(sim.Waterworks.Generated * 1000), (long)(sim.Waterworks.Demand * 1000), sim.Waterworks.Hash() + sim.Drawbridges.Hash() * 7919 + sim.Dowsings.Hash() * 104729 + sim.Gates.Hash() * 1299709 + sim.Machinery.Hash() * 15485863);
        foreach (var part in sim.Civs.HashParts()) sum += Of([26, .. part]);
        foreach (var part in sim.Relics.HashParts()) sum += Of([27, .. part]);
        foreach (var part in sim.Wildlife.HashParts()) sum += Of([28, .. part]);
        foreach (var p in sim.Stockpiles.DepotCells)
            sum += Of(12, Pos(p));
        foreach (var d in sim.Trades.All)
        {
            sum += Of(13, d.Id, d.A, d.B, (long)d.State, d.Turn, d.Round);
            foreach (var l in d.Lines) sum += Of(14, d.Id, l.From, l.Type.Index, l.Count, l.Delivered, l.InTransit);
        }
        return Mix(sum);
    }
}
