using Colony.Core.Items;
using Colony.Core.Trade;
using Colony.Core.World;

namespace Colony.Core.Civs;

/// <summary>Where a caravan is.</summary>
public enum CaravanLeg : byte { Coming, AtDepot, Going }

/// <summary>
/// A site's caravan for one deal: it sets out from the site's heart, walks to the colony's trade depot (the time the
/// distance takes at <see cref="Balance.CaravanTicksPerTile"/>), takes what the colony owes from its stores, unloads
/// the site's goods at the depot, and walks home.
/// </summary>
public sealed class Caravan
{
    public required int Deal { get; init; }
    public required int Site { get; init; }
    public required int Colony { get; init; }
    public required TilePos From { get; init; }
    public TilePos To { get; internal set; }
    public CaravanLeg Leg { get; internal set; }
    public long Departed { get; internal set; }
    /// <summary>When it reaches the depot (coming), gives up waiting (at the depot), or is home (going).</summary>
    public long Until { get; internal set; }
    /// <summary>How far along its leg it is (0..1), for the view.</summary>
    public float Along(long tick) => Leg == CaravanLeg.AtDepot ? 1f : Math.Clamp((tick - Departed) / (float)Math.Max(1, Until - Departed), 0f, 1f);
}

/// <summary>
/// Every caravan on the road (<see cref="Civilizations.Caravans"/>). At the depot a caravan takes the colony's side of the
/// deal from its stores (any of its goods it may send: <see cref="Trades.Sendable"/>), and when that is all there it
/// unloads the site's side and the deal is done. Short of goods, it waits up to <see cref="Balance.CaravanWait"/> ticks,
/// then leaves, unloading only the share of its goods that what it got pays for. Deterministic: caravans in order, piles
/// in cell order.
/// </summary>
public sealed class Caravans
{
    private readonly List<Caravan> _list = new();
    public IReadOnlyList<Caravan> All => _list;
    public int Version { get; private set; }

    /// <summary>A site's caravan sets out for an agreed deal.</summary>
    internal void Send(ColonySim sim, TradeDeal deal)
    {
        if (sim.Civs.SiteById(deal.Site) is not { } found) return;
        var to = DepotOf(sim, deal.A) ?? (sim.Factions[deal.A].Landing ?? found.Site.Center);
        var from = found.Site.Center;
        float tiles = MathF.Sqrt((float)(to.X - from.X) * (to.X - from.X) + (float)(to.Y - from.Y) * (to.Y - from.Y));
        _list.Add(new Caravan
        {
            Deal = deal.Id, Site = deal.Site, Colony = deal.A, From = from, To = to, Leg = CaravanLeg.Coming,
            Departed = sim.Tick, Until = sim.Tick + Math.Max(Balance.CaravanMinTicks, (long)(tiles * Balance.CaravanTicksPerTile)),
        });
        Version++;
        sim.Announce($"A caravan sets out from {found.Site.Name} for your trade depot", deal.A, EventKind.Trade);
    }

    /// <summary>The colony's depot cell a caravan makes for: the first by level, row and column.</summary>
    internal static TilePos? DepotOf(ColonySim sim, int faction)
    {
        TilePos? best = null;
        foreach (var c in sim.Stockpiles.DepotCells)
            if (sim.Stockpiles.OwnerOf(c) == faction && (best is not { } b || (c.Z, c.Y, c.X).CompareTo((b.Z, b.Y, b.X)) < 0)) best = c;
        return best;
    }

    internal void Tick(ColonySim sim, Civilizations civs)
    {
        for (int i = 0; i < _list.Count; i++)
        {
            var c = _list[i];
            if (sim.Tick < c.Until && !(c.Leg == CaravanLeg.AtDepot && sim.Tick % 100 == 0)) continue;
            var deal = sim.Trades.Get(c.Deal);
            switch (c.Leg)
            {
                case CaravanLeg.Coming:
                    c.To = DepotOf(sim, c.Colony) ?? c.To;
                    c.Leg = CaravanLeg.AtDepot;
                    c.Departed = sim.Tick;
                    c.Until = sim.Tick + Balance.CaravanWait;
                    Version++;
                    if (deal is { State: TradeState.Accepted } && Exchange(sim, deal, c, final: false)) GoHome(sim, c);
                    break;
                case CaravanLeg.AtDepot:
                    if (deal is not { State: TradeState.Accepted } || Exchange(sim, deal, c, final: sim.Tick >= c.Until)) GoHome(sim, c);
                    break;
                case CaravanLeg.Going:
                    _list.RemoveAt(i--);
                    Version++;
                    break;
            }
        }
    }

    private void GoHome(ColonySim sim, Caravan c)
    {
        float tiles = MathF.Sqrt((float)(c.To.X - c.From.X) * (c.To.X - c.From.X) + (float)(c.To.Y - c.From.Y) * (c.To.Y - c.From.Y));
        c.Leg = CaravanLeg.Going;
        c.Departed = sim.Tick;
        c.Until = sim.Tick + Math.Max(Balance.CaravanMinTicks, (long)(tiles * Balance.CaravanTicksPerTile));
        Version++;
    }

    /// <summary>Takes what the colony owes from its stores; once it is all there (or, <paramref name="final"/>, the caravan
    /// gives up waiting) unloads the site's goods (all, or the share paid for) at the depot and closes the deal. True when
    /// the caravan is done here.</summary>
    private static bool Exchange(ColonySim sim, TradeDeal deal, Caravan c, bool final)
    {
        if (sim.Civs.SiteById(deal.Site) is not { } found) { sim.Trades.Close(sim, deal); return true; }
        var (civ, site) = found;
        // The colony's goods: from its stores, cell by cell in order.
        var owed = deal.From(deal.A).Where(l => !l.Complete).ToList();
        if (owed.Count > 0)
        {
            var cells = sim.Items.All.Where(kv => kv.Value.Available > 0).Select(kv => kv.Key).OrderBy(p => (p.Z, p.Y, p.X)).ToList();
            foreach (var line in owed)
                foreach (var p in cells)
                {
                    if (line.Complete) break;
                    if (!sim.Items.TryGet(p, out var pile) || pile.Type != line.Type || !Trades.Sendable(sim, p, line.Type, deal.A)) continue;
                    int took = sim.Items.Consume(p, line.Count - line.Delivered);
                    if (took > 0) sim.Trades.Delivered(sim, deal, line, took);
                }
        }
        bool paid = deal.From(deal.A).All(l => l.Complete);
        if (!paid && !final) return false;
        // Its goods: all if paid in full, else the share of their worth what it got pays for.
        float share = 1f;
        if (!paid)
        {
            float due = 0, got = 0;
            foreach (var l in deal.From(deal.A)) { due += l.Count * CivTrade.Value(l.Type); got += l.Delivered * CivTrade.Value(l.Type); }
            share = due <= 0 ? 1f : got / due;
        }
        var depot = DepotOf(sim, deal.A) ?? c.To;
        foreach (var line in deal.From(deal.B).ToList())
        {
            int give = Math.Min(paid ? line.Count : (int)(line.Count * share), CivTrade.InStock(site, line.Type) + line.Delivered) - line.Delivered;
            if (give <= 0) continue;
            sim.Items.Drop(depot, line.Type, give);
            if (site.Stock is { } stock) stock[line.Type.Index] = Math.Max(0, stock[line.Type.Index] - give);
            sim.Trades.Delivered(sim, deal, line, give);
        }
        sim.Trades.Close(sim, deal); // (already done if every line was delivered)
        CivTrade.Settled(sim, civ, site, deal);
        sim.Announce(paid ? $"The caravan from {site.Name} has traded at your depot" : $"The caravan from {site.Name} gave up waiting and left with what you had", deal.A, paid ? EventKind.Trade : EventKind.Bad);
        return true;
    }

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_list.Count);
        foreach (var c in _list)
        {
            w.Write(c.Deal); w.Write(c.Site); w.Write(c.Colony); Net.SnapIO.Write(w, c.From); Net.SnapIO.Write(w, c.To);
            w.Write((byte)c.Leg); w.Write(c.Departed); w.Write(c.Until);
        }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _list.Clear();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
            _list.Add(new Caravan
            {
                Deal = r.ReadInt32(), Site = r.ReadInt32(), Colony = r.ReadInt32(), From = Net.SnapIO.ReadPos(r), To = Net.SnapIO.ReadPos(r),
                Leg = (CaravanLeg)r.ReadByte(), Departed = r.ReadInt64(), Until = r.ReadInt64(),
            });
    }

    internal IEnumerable<long> HashParts()
    {
        foreach (var c in _list) { yield return c.Deal; yield return (long)c.Leg; yield return c.Until; }
    }
}
