using Colony.Core.Agents;
using Colony.Core.Items;
using Colony.Core.Trade;
using Colony.Core.World;

namespace Colony.Core.Civs;

/// <summary>A colony's colonist a people holds: carried off by its war band (on the band's record until it is home) or by
/// one of its sites' champions. Kept off the map, put to work there; it comes home at peace, by ransom, or when the site
/// holding it falls.</summary>
public sealed class Held
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required int Education { get; init; }
    public int Health { get; internal set; }
    /// <summary>The colony it was taken from.</summary>
    public required int Colony { get; init; }
    /// <summary>The site holding it (where its band came from, while on the road).</summary>
    public int Site { get; internal set; }
    /// <summary>The band carrying it home (-1: at its site).</summary>
    public int Band { get; internal set; } = -1;
    /// <summary>The civilization day it was taken.</summary>
    public required int Day { get; init; }
    /// <summary>The epithet it bore when taken (by id), and what it names: it keeps it while held.</summary>
    public string Epithet { get; init; } = "";
    public string EpithetArg { get; init; } = "";
}

/// <summary>Captives (docs/design/combat.md, Captives): the war side of them. A colony's captives are colonists on the map
/// (<see cref="Colonist.Fate"/>); a people's are records (<see cref="Held"/>).</summary>
public sealed partial class Wars
{
    private readonly List<Held> _held = new();
    private int _nextHeld = 1;

    /// <summary>Colonies' colonists the peoples hold.</summary>
    public IReadOnlyList<Held> Captives => _held;

    /// <summary>The people holding a colony's colonist (null: nobody, its site and band gone).</summary>
    public Civilization? HolderOf(ColonySim sim, Held h)
    {
        if (h.Band >= 0)
            foreach (var b in _bands)
                if (b.Id == h.Band) return sim.Civs.All[b.Civ];
        return sim.Civs.SiteById(h.Site)?.Civ;
    }


    /// <summary>What its holders ask to give it back, in marks.</summary>
    public static int RansomOf(Held h) => Balance.RansomPer * (h.Education + 1);

    /// <summary>A people's colonist (champion or levy) taken captive by a colony: struck off its sites and its band, and
    /// counted among the war's fallen.</summary>
    internal void Captured(ColonySim sim, Colonist c, int from, int captor)
    {
        if (sim.Civs.OfFaction(from) is { } civ)
            foreach (var s in civ.SiteList)
            {
                s.ChampionIds.Remove(c.Id);
                s.LevyIds.Remove(c.Id);
            }
        foreach (var b in _bands) b.Members.RemoveAll(m => m.Id == c.Id);
        Fallen(sim, from, captor, c.IsLevy);
        Version++;
    }

    /// <summary>
    /// A people's fighter has led a bound colonist to its band's way off the map, or to its site's heart: the colonist is
    /// carried off, held (on the band's record until it is home, or at the site). It was counted among the colony's fallen
    /// when bound (<see cref="Colonist.Capture"/>). Bound colonists lie where they fell until led away, and are freed by one
    /// of their own on the way (the user's call, 2026-12-08).
    /// </summary>
    internal void CarryAway(ColonySim sim, Colonist by, Colonist taken, WarBand? band)
    {
        int colony = taken.CaptiveFrom;
        if (sim.Civs.OfFaction(by.Faction) is not { } civ || colony < 0) return;
        int site = band?.Site ?? -1;
        if (band is null)
            foreach (var s in civ.SiteList)
                if (s.ChampionIds.Contains(by.Id) || s.LevyIds.Contains(by.Id)) { site = s.Id; break; }
        if (site < 0 && civ.SiteList.FirstOrDefault(s => !s.Outpost) is { } any) site = any.Id;
        if (site < 0) return;
        _held.Add(new Held
        {
            Id = _nextHeld++, Name = taken.Name, Education = taken.Education, Health = Math.Max(1, taken.Health), Colony = colony,
            Site = site, Band = band?.Id ?? -1, Day = sim.Civs.Day, Epithet = taken.Epithet, EpithetArg = taken.EpithetArg,
        });
        taken.Unbind();
        sim.TakeOff(taken);
        Version++;
        sim.Announce($"{taken.Name} has been carried off by {civ.Name}. Ransom them, make peace, or take the site that holds them to get them back", colony, EventKind.Captive);
        if (taken.LevyOf < 0)
            sim.Chronicle.Record(sim, colony, Lore.ChronicleKind.Captive, $"The Taking of {taken.Name}", $"{taken.Name} was carried off by {civ.Name}", 2, [taken], taken.Position);
    }

    /// <summary>A band home: those it carried off are held at its site now.</summary>
    private void Lodge(WarBand b, CivSite site)
    {
        foreach (var h in _held)
            if (h.Band == b.Id) (h.Band, h.Site) = (-1, site.Id);
    }

    /// <summary>A colonist a people held comes home (to its colony's arrival spot, or <paramref name="at"/>).</summary>
    private void Free(ColonySim sim, Held h, string message, TilePos? at = null)
    {
        _held.Remove(h);
        Version++;
        if ((uint)h.Colony >= (uint)sim.Factions.Count) return;
        var spot = at ?? (sim.ArrivalSpots(1, h.Colony) is [var s, ..] ? s : (TilePos?)null);
        if (spot is not { } p) return;
        var c = sim.AddColonist(h.Name, p, h.Education, faction: h.Colony);
        c.Health = Math.Clamp(h.Health, 1, Colonist.MaxHealth);
        c.Epithet = h.Epithet; c.EpithetArg = h.EpithetArg;
        sim.Announce(message, c, EventKind.Arrival);
        sim.Chronicle.Record(sim, c, Lore.ChronicleKind.Returned, $"The Return of {c.Name}", $"{c.Name} came home from captivity", 1);
        sim.Epithets.Returned(sim, c);
    }

    /// <summary>A colony pays a ransom for one of its colonists a people holds: goods worth <see cref="RansomOf"/> from its
    /// stores (the most worth first), and it comes home.</summary>
    internal string Ransom(ColonySim sim, int colony, int heldId)
    {
        var h = _held.FirstOrDefault(x => x.Id == heldId);
        if (h is null || h.Colony != colony) return "They hold nobody of that name";
        if (HolderOf(sim, h) is not { } civ) return "Nobody holds them now";
        if (h.Band >= 0) return $"{h.Name} is still on the road with the war band of {civ.Name}";
        float price = RansomOf(h);
        var stores = Trades.Stores(sim, colony);
        var goods = new List<(ItemType Type, int Count)>();
        var order = Enumerable.Range(0, stores.Length).Where(i => stores[i] > 0 && CivTrade.Tradable(new ItemType((ushort)i)))
            .OrderByDescending(i => CivTrade.Value(new ItemType((ushort)i)) * stores[i]).ThenBy(i => i).ToList();
        foreach (int i in order)
        {
            if (price <= 0) break;
            var t = new ItemType((ushort)i);
            float value = Math.Max(0.01f, CivTrade.Value(t));
            int n = Math.Min(stores[i], (int)MathF.Ceiling(price / value));
            goods.Add((t, n));
            price -= n * value;
        }
        if (price > 0) return $"You haven't goods worth {RansomOf(h)} marks to ransom {h.Name}";
        foreach (var (t, n) in goods) Diplomacy.Take(sim, colony, t, n);
        Free(sim, h, $"You ransom {h.Name} from {civ.Name} for {string.Join(", ", goods.Select(g => $"{g.Count} {g.Type.Name.ToLowerInvariant()}"))}. They come home");
        return $"{h.Name} is ransomed";
    }

    /// <summary>A people makes peace with a colony: each gives back the other's captives (a colony keeps its slaves).</summary>
    private void ReturnCaptives(ColonySim sim, Civilization civ, int colony, bool keepHeld = false)
    {
        foreach (var h in _held.ToList())
            if (!keepHeld && h.Colony == colony && HolderOf(sim, h) == civ) Free(sim, h, $"{civ.Name} send {h.Name} home with the peace");
        foreach (var c in sim.Colonists.ToList())
            if (c.Faction == colony && c.CaptiveFrom == civ.Faction && c.Fate is Fate.Prisoner or Fate.Labor) SendHome(sim, c, null);
            else if (c.Faction == civ.Faction && c.CaptiveFrom == colony) SendHome(sim, c, null); // one of the colony's still lying bound by them
    }

    /// <summary>A site falls to a colony: its colonists held there are freed where they are.</summary>
    private void FreeAt(ColonySim sim, CivSite site, int colony)
    {
        foreach (var h in _held.ToList())
            if (h.Band < 0 && h.Site == site.Id && h.Colony == colony)
                Free(sim, h, $"{h.Name}, held at {site.Name}, is free", sim.Civs.All[site.Civ].Rules.ChampionSpot(sim, site) ?? site.Center);
    }

    /// <summary>
    /// A captive goes home (released, escaped, rescued, or given back at peace): a people's champion to its people's
    /// nearest site (a champion again), a levy back among its folk; a colony's colonist one of its colony's again.
    /// </summary>
    internal void SendHome(ColonySim sim, Colonist c, string? message)
    {
        int captor = c.Faction, home = c.CaptiveFrom;
        if (message is not null) sim.Announce(message, captor);
        if ((uint)home < (uint)sim.Factions.Count && !sim.Factions[home].IsCiv)
        {
            c.SetFree(sim, home); // a colony's own: back with its colony
            sim.Announce($"{c.Name} is back with you", home, EventKind.Arrival, c.Id, c.Position);
            sim.Chronicle.Record(sim, c, Lore.ChronicleKind.Returned, $"The Return of {c.Name}", $"{c.Name} came home from captivity", 1);
            sim.Epithets.Returned(sim, c);
            return;
        }
        var at = c.Position;
        bool levy = c.WasLevy;
        sim.TakeOff(c);
        Version++;
        if (levy || sim.Civs.OfFaction(home) is not { Gone: false } civ) return; // folk melt back among their people
        CivSite? site = null;
        foreach (var s in civ.SiteList)
            if (!s.Outpost && (site is null || Dist(s.Center, at) < Dist(site.Center, at))) site = s;
        if (site is null || civ.Rules.ChampionSpot(sim, site) is not { } spot) return;
        var back = sim.AddColonist(c.Name, spot, c.Education, noNeeds: true, faction: civ.Faction);
        back.Health = Math.Max(1, c.Health);
        back.SetDrafted(sim, true);
        site.ChampionIds.Add(back.Id);
    }

    /// <summary>A colony's order for one of its captives. Null if done, else why not.</summary>
    internal string? Order(ColonySim sim, Colonist c, CaptiveOrder order)
    {
        if (!c.IsCaptive) return $"{c.Name} is no captive";
        var civ = sim.Civs.OfFaction(c.CaptiveFrom);
        switch (order)
        {
            case CaptiveOrder.Prisoner:
            case CaptiveOrder.Labor:
                if (c.Fate == Fate.Slave) return $"{c.Name} is a slave: free them, or let them go";
                c.SetFate(sim, order == CaptiveOrder.Prisoner ? Fate.Prisoner : Fate.Labor);
                return null;
            case CaptiveOrder.Slave:
                if (c.Fate == Fate.Slave) return null;
                c.SetFate(sim, Fate.Slave);
                if (civ is not null) Regard(sim, civ, c.Faction, -Balance.EnslaveRegard);
                sim.Announce($"{c.Name} is your slave now{(civ is not null ? $": {civ.Name} will not forget it" : "")}", c.Faction);
                return null;
            case CaptiveOrder.Release:
                if (civ is not null) Regard(sim, civ, c.Faction, Balance.ReleaseRegard * (c.WasLevy ? 1 : 2));
                SendHome(sim, c, $"You let {c.Name} go home{(civ is not null ? $"; {civ.Name} take it kindly" : "")}");
                return null;
            case CaptiveOrder.Free:
                if (c.Fate != Fate.Slave) return "Only a slave may be freed into the colony (make them one, or let them go)";
                int days = (int)((sim.Tick - c.SlaveSince) / Balance.Day);
                if (days < Balance.SlaveFreeDays) return $"{c.Name} has served {days} of {Balance.SlaveFreeDays} days: not yet won over";
                if (civ is not null) Regard(sim, civ, c.Faction, Balance.ReleaseRegard);
                c.SetFree(sim, c.Faction);
                sim.Announce($"{c.Name} is freed, and stays with you as one of your own", c.Faction);
                return null;
        }
        return "Unknown order";
    }

    private static void Regard(ColonySim sim, Civilization civ, int colony, int by)
    {
        civ.Ensure(sim.Factions.Count);
        civ.Regard[colony] = Math.Clamp(civ.Regard[colony] + by, -Balance.DiploRegardMax, Balance.DiploRegardMax);
    }

    /// <summary>A people's grudge a day against each colony that keeps its folk as slaves.</summary>
    internal void SlaveGrudge(ColonySim sim, Civilization civ)
    {
        civ.Ensure(sim.Factions.Count);
        for (int f = 0; f < sim.Factions.Count; f++)
        {
            if (sim.Factions[f].IsCiv) continue;
            int slaves = 0;
            foreach (var c in sim.Colonists)
                if (c.Faction == f && c.Fate == Fate.Slave && c.CaptiveFrom == civ.Faction) slaves++;
            if (slaves > 0) civ.Grudge[f] = Math.Max(-60, civ.Grudge[f] - Math.Min(Balance.SlaveGrudgeMax, slaves));
        }
    }

    /// <summary>Once a day: those the peoples hold whose band or site is gone slip home.</summary>
    internal void CaptivesDay(ColonySim sim)
    {
        foreach (var h in _held.ToList())
        {
            if (h.Band >= 0 && !_bands.Any(b => b.Id == h.Band)) h.Band = -1;
            if (h.Band < 0 && sim.Civs.SiteById(h.Site) is null) Free(sim, h, $"{h.Name} slips away from captivity and comes home");
        }
    }

    // ---- Snapshot -----------------------------------------------------------------------------------------------------

    private void SnapSaveCaptives(BinaryWriter w)
    {
        w.Write(_nextHeld);
        w.Write(_held.Count);
        foreach (var h in _held)
        {
            w.Write(h.Id); w.Write(h.Name); w.Write(h.Education); w.Write(h.Health); w.Write(h.Colony); w.Write(h.Site); w.Write(h.Band); w.Write(h.Day);
            w.Write(h.Epithet); w.Write(h.EpithetArg); // version 62
        }
    }

    private void SnapLoadCaptives(BinaryReader r)
    {
        _nextHeld = r.ReadInt32();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
            _held.Add(new Held
            {
                Id = r.ReadInt32(), Name = r.ReadString(), Education = r.ReadInt32(), Health = r.ReadInt32(), Colony = r.ReadInt32(),
                Site = r.ReadInt32(), Band = r.ReadInt32(), Day = r.ReadInt32(),
                Epithet = Net.SnapIO.Before(62) ? "" : r.ReadString(), EpithetArg = Net.SnapIO.Before(62) ? "" : r.ReadString(),
            });
    }

    private IEnumerable<long> CaptiveHashParts()
    {
        yield return _nextHeld;
        foreach (var h in _held) yield return h.Id * 31L + h.Colony * 7L + h.Site * 131L + h.Band * 17L + h.Health;
    }
}
