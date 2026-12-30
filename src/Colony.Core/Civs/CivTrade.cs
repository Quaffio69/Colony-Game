using Colony.Core.Items;
using Colony.Core.Trade;

namespace Colony.Core.Civs;

/// <summary>
/// Trading with a civilization's site (a hold, a landing, a wild burrow or hive): what it sells, what it pays, and how it
/// answers an offer. Rules, not a market: a good's worth comes from its tier (<see cref="Value"/>); a site sells what its
/// workshops and fields make (<see cref="CivRules.GoodsOf"/>, so the higher its heart's rank the finer its wares, and a
/// wild burrow sells raw stuff), from a stock that refills day by day with its folk; it pays well for what it can use but
/// doesn't make (food and goods up to two tiers past its rank), little for what it makes itself or can't use yet; and its
/// people's opinion of yours moves both prices (a hostile people won't trade at all). Deterministic: answers come from
/// the terms and the site's state, no rolls.
/// </summary>
public static class CivTrade
{
    /// <summary>A unit's worth in trade (in "marks"): <see cref="Balance.TradeValueBase"/> times
    /// <see cref="Balance.TradeValueTier"/> a tier, times its rarity (<see cref="ItemDef.Worth"/>: gems and precious ores
    /// dear, sand and stone cheap), more for renowned and fixture goods.</summary>
    public static float Value(ItemType t)
    {
        var values = _values ??= Values();
        return (uint)t.Index < (uint)values.Length ? values[t.Index] : Own(t.Def);
    }

    private static float[]? _values;

    /// <summary>Every good's worth, once: its own (tier and rarity), but a made good no less than what went into it
    /// (<see cref="Balance.TradeCraftMarkup"/> times its inputs' worth a unit made), then more for renown and fixtures.</summary>
    private static float[] Values()
    {
        var v = new float[ItemInfo.TypeCount];
        var state = new byte[ItemInfo.TypeCount]; // 0 new, 1 working (a recipe loop), 2 done
        float Of(ItemType t)
        {
            int i = t.Index;
            if (state[i] == 2) return v[i];
            float own = Own(t.Def);
            if (state[i] == 1) return own; // a loop (sand from stone...): its own worth
            state[i] = 1;
            float made = 0;
            if (Industry.Catalog.RecipeFor(t) is { } r && r.Inputs.Count > 0)
            {
                foreach (var input in r.Inputs) made += Of(input.Item) * input.Count;
                made = made / Math.Max(1, r.OutCount) * Balance.TradeCraftMarkup;
            }
            var d = t.Def;
            float worth = Math.Max(own, made);
            if (d.Renown > 0) worth *= 1f + d.Renown * 0.25f;
            if (d.FixtureTier > 0) worth *= 1f + d.FixtureTier * 0.2f;
            v[i] = worth;
            state[i] = 2;
            return worth;
        }
        for (int i = 0; i < v.Length; i++) Of(new ItemType((ushort)i));
        return v;
    }

    private static float Own(ItemDef d) => Balance.TradeValueBase * MathF.Pow(Balance.TradeValueTier, d.Tier) * d.Worth;

    /// <summary>Whether a good can change hands at all (goods, not education, machines or a monument's culture).</summary>
    public static bool Tradable(ItemType t) => t.Def.Kind == ItemKind.Good;

    /// <summary>Why a civilization won't trade with a colony (it is hostile to it), or null.</summary>
    public static string? Refuses(ColonySim sim, Civilization civ, int faction) =>
        sim.Civs.Wars.Between(civ.Id, faction) is not null ? $"{civ.Name} will not trade with you: you are at war" :
        civ.Stance(sim, faction) == CivStance.Hostile ? $"{civ.Name} will not trade with you: they are hostile" : null;

    /// <summary>How a civilization's stance moves prices: what it asks (more when wary), what it pays (more when friendly).</summary>
    private static (float Ask, float Bid) Mood(CivStance s) => s switch
    {
        CivStance.Friendly => (0.9f, 1.1f),
        CivStance.Wary => (1.25f, 0.85f),
        _ => (1f, 1f),
    };

    /// <summary>What a site sells, by item index: its goods (<see cref="CivRules.GoodsOf"/>).</summary>
    public static List<ItemType> Wares(ColonySim sim, Civilization civ, CivSite site) =>
        civ.Rules.GoodsOf(sim, site).Where(Tradable).ToList();

    /// <summary>The most a site keeps of a ware: more the more folk it has, less the finer or rarer the good.</summary>
    public static int StockCap(ColonySim sim, CivSite site, ItemType t) =>
        (int)(Balance.TradeStockBase * (1f + site.Folk(sim) / 150f) / (1 + t.Def.Tier) / MathF.Sqrt(Math.Max(1f, t.Def.Worth)));

    /// <summary>A day's making: each ware's stock rises a fifth of the way to its cap.</summary>
    public static void Restock(ColonySim sim, Civilization civ, CivSite site)
    {
        site.Stock ??= new int[ItemInfo.TypeCount];
        foreach (var t in Wares(sim, civ, site))
        {
            int cap = StockCap(sim, site, t), have = site.Stock[t.Index];
            if (have < cap) site.Stock[t.Index] = Math.Min(cap, have + Math.Max(1, cap / 5));
        }
    }

    /// <summary>Units of a good a site has to sell now.</summary>
    public static int InStock(CivSite site, ItemType t) => site.Stock is { } s && t.Index < s.Length ? s[t.Index] : 0;

    /// <summary>What a site asks a unit of a good it sells, of a colony.</summary>
    public static float Ask(ColonySim sim, Civilization civ, ItemType t, int buyer) =>
        Value(t) * Balance.TradeMarkup * Mood(civ.Stance(sim, buyer)).Ask * ((civ.Pacts(buyer) & CivPact.Trade) != 0 ? Balance.DiploPactAsk : 1f) * sim.Ways.Prices(buyer).Ask * (1f - Balance.BarterPerLevel * sim.BarterLevel(buyer));

    /// <summary>How much a site wants a good (what it pays over its worth): food and what it can use but doesn't make
    /// most, what it makes itself least, what is beyond it little.</summary>
    public static float Want(ColonySim sim, Civilization civ, CivSite site, ItemType t)
    {
        if (!Tradable(t)) return 0;
        if (civ.Rules.GoodsOf(sim, site).Contains(t)) return 0.5f;
        if (t.Def.Need == "food") return 1.3f;
        return t.Def.Tier <= site.Rank(sim) + 2 ? 1.15f : 0.6f;
    }

    /// <summary>What a site pays a unit of a good, of a colony.</summary>
    public static float Bid(ColonySim sim, Civilization civ, CivSite site, ItemType t, int seller) =>
        Value(t) * Want(sim, civ, site, t) * Mood(civ.Stance(sim, seller)).Bid * ((civ.Pacts(seller) & CivPact.Trade) != 0 ? Balance.DiploPactBid : 1f) * sim.Ways.Prices(seller).Bid * (1f + Balance.BarterPerLevel * sim.BarterLevel(seller));

    /// <summary>The worth of a deal to a site: what it gets (at its bids) less what it gives (at its asks).</summary>
    public static float Worth(ColonySim sim, Civilization civ, CivSite site, IEnumerable<TradeLine> lines, int colony)
    {
        float sum = 0;
        foreach (var l in lines)
            sum += l.From == colony ? l.Count * Bid(sim, civ, site, l.Type, colony) : -l.Count * Ask(sim, civ, l.Type, colony);
        return sum;
    }

    /// <summary>Why a deal can't go ahead as it stands (the colony lacks the goods it offers, or a depot for what it gets),
    /// or null.</summary>
    public static string? Unready(ColonySim sim, TradeDeal deal)
    {
        if (sim.Civs.SiteById(deal.Site) is not { } found) return "That site is gone";
        if (Refuses(sim, found.Civ, deal.A) is { } no) return no;
        foreach (var l in deal.Lines)
            if (!Tradable(l.Type)) return $"{l.Type.Name} can't be traded";
        var stores = Trades.Stores(sim, deal.A);
        foreach (var l in deal.From(deal.A))
            if (stores[l.Type.Index] < l.Count) return $"You have only {stores[l.Type.Index]} {l.Type.Name.ToLowerInvariant()} to offer";
        if (deal.From(deal.B).Any() && !sim.Stockpiles.HasDepot(deal.A)) return "Zone a trade depot first (Build, Zones): their caravan unloads there";
        return null;
    }

    /// <summary>
    /// A site answers an offer: it takes only what it has in stock (asks for more are cut to its stock), then, if what it
    /// gets is worth what it gives (at its prices), accepts and sends its caravan; if not, it counters, giving less (its
    /// dearest goods cut first) until the deal is fair to it; if it would give nothing at all and still lose by it, it
    /// declines. Returns the message for the colony.
    /// </summary>
    public static string Answer(ColonySim sim, TradeDeal deal)
    {
        var (civ, site) = sim.Civs.SiteById(deal.Site)!.Value;
        int colony = deal.A;
        bool changed = false;
        var lines = deal.Lines.Select(l => new TradeLine { From = l.From, Type = l.Type, Count = l.Count }).ToList();
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l.From != civ.Faction) continue;
            int have = InStock(site, l.Type);
            if (l.Count <= have) continue;
            lines[i] = new TradeLine { From = l.From, Type = l.Type, Count = have };
            changed = true;
        }
        float worth = Worth(sim, civ, site, lines, colony);
        // Too dear: cut its own lines, the dearest unit first, till it no longer loses.
        while (worth < -0.001f)
        {
            int dearest = -1;
            float price = 0;
            for (int i = 0; i < lines.Count; i++)
                if (lines[i].From == civ.Faction && lines[i].Count > 0 && Ask(sim, civ, lines[i].Type, colony) > price)
                {
                    price = Ask(sim, civ, lines[i].Type, colony);
                    dearest = i;
                }
            if (dearest < 0) break;
            var l = lines[dearest];
            int cut = Math.Max(1, Math.Min(l.Count, (int)MathF.Ceiling(-worth / price)));
            lines[dearest] = new TradeLine { From = l.From, Type = l.Type, Count = l.Count - cut };
            worth += cut * price;
            changed = true;
        }
        lines.RemoveAll(l => l.Count <= 0);
        string name = site.Name;
        bool asked = deal.Lines.Any(l => l.From == civ.Faction), gives = lines.Any(l => l.From == civ.Faction);
        if (worth < -0.001f || lines.Count == 0 || asked && !gives)
        {
            sim.Trades.SiteDeclines(sim, deal);
            return $"{name} declines: what you offer isn't worth what you ask";
        }
        if (changed)
        {
            sim.Trades.SiteCounters(sim, deal, lines);
            return $"{name} counters: {Trades.Summary(deal, colony)}";
        }
        sim.Trades.SiteAccepts(sim, deal);
        return asked ? $"{name} accepts: a caravan sets out" : $"{name} accepts your gift: a caravan comes to fetch it";
    }

    /// <summary>A deal done: the site's people warm to the colony (a gift by its worth) and its industry gains from what it got.</summary>
    internal static void Settled(ColonySim sim, Civilization civ, CivSite site, TradeDeal deal)
    {
        float bought = 0;
        foreach (var l in deal.From(deal.A)) bought += l.Delivered * Value(l.Type);
        site.Industry = Math.Min(150f, site.Industry + bought / Balance.TradeIndustryPer);
        Diplomacy.Traded(sim, civ, deal.A, bought, gift: !deal.From(deal.B).Any());
    }
}
