using Colony.Core.Items;
using Colony.Core.Procedural;
using Colony.Core.Trade;
using Colony.Core.World;

namespace Colony.Core.Civs;

/// <summary>Pacts between a people and another faction (a colony or another people).</summary>
[Flags]
public enum CivPact : byte
{
    None = 0,
    /// <summary>Better prices both ways at all its sites (<see cref="Balance.DiploPactAsk"/>), and its regard rests higher.</summary>
    Trade = 1,
    /// <summary>Each side's culture leaves the other's be: no friction where they meet, no folk drawn across.</summary>
    Borders = 2,
}

/// <summary>What a colony does toward a people from the Peoples window.</summary>
public enum DiploAct : byte { ProposeTrade, ProposeBorders, EndTrade, EndBorders, Insult, DeclareWar, OfferPeace }

/// <summary>What an envoy comes for.</summary>
public enum EnvoyAim : byte { TradePact, BorderPact, Tribute, Gift }

/// <summary>Where an envoy is.</summary>
public enum EnvoyLeg : byte { Coming, Waiting, Going }

/// <summary>
/// A people's envoy (one of its champions in the telling): sets out from its site nearest a colony, walks there (the time
/// the distance takes, like a caravan), and offers a pact or demands a tribute, waiting half a day for the colony's answer;
/// or brings a gift, leaves it and goes. Drawn by the game as a lone figure on the way.
/// </summary>
public sealed class Envoy
{
    public required int Id { get; init; }
    public required int Civ { get; init; }
    public required int Site { get; init; }
    public required int Colony { get; init; }
    public required EnvoyAim Aim { get; init; }
    public required TilePos From { get; init; }
    public TilePos To { get; internal set; }
    public EnvoyLeg Leg { get; internal set; }
    public long Departed { get; internal set; }
    /// <summary>When it arrives (coming), gives up waiting (waiting), or is home (going).</summary>
    public long Until { get; internal set; }
    /// <summary>Goods by item index: the tribute it asks, or the gift it brings.</summary>
    public List<(int Type, int Count)> Goods { get; init; } = new();

    /// <summary>How far along its leg it is (0..1), for the view.</summary>
    public float Along(long tick) => Leg == EnvoyLeg.Waiting ? 1f : Math.Clamp((tick - Departed) / (float)Math.Max(1, Until - Departed), 0f, 1f);

    /// <summary>The goods it names, in words ("40 bread, 12 planks").</summary>
    public string GoodsText => string.Join(", ", Goods.Select(g => $"{g.Count} {new ItemType((ushort)g.Type).Name.ToLowerInvariant()}"));

    /// <summary>What it comes for, in words.</summary>
    public string Purpose => Aim switch
    {
        EnvoyAim.TradePact => "offers a trade pact",
        EnvoyAim.BorderPact => "offers a border pact",
        EnvoyAim.Tribute => $"demands a tribute of {GoodsText}",
        _ => $"brings a gift of {GoodsText}",
    };
}

/// <summary>
/// Diplomacy between the peoples and the colonies (<see cref="Civilizations.Diplomacy"/>). A people's opinion of a faction
/// carries its <b>regard</b>: what that faction has done by it, moved by deeds (gifts and trade warm it; insults, ended
/// pacts and refused tributes chill it) and fading slowly back. <b>Pacts</b> (<see cref="CivPact"/>) are made when a colony
/// proposes one and the people's opinion is high enough (friendly for trade, not wary for borders), or when a people's
/// envoy offers one and the colony agrees; they lapse when the people turns wary. Peoples make pacts among themselves the
/// same way, when both are willing. Envoys come from the civilizations (wild folk have nobody to send): offering pacts to
/// a colony they like, demanding tribute of one they resent, bringing gifts to one they trade with. Deterministic: rolls
/// are hashes of the people's seed, the day and the faction.
/// </summary>
public sealed class Diplomacy
{
    private readonly List<Envoy> _list = new();
    private int _next = 1;
    public IReadOnlyList<Envoy> Envoys => _list;
    /// <summary>Bumps when an envoy sets out, arrives, is answered or goes home, or a pact is made or ends.</summary>
    public int Version { get; private set; }

    /// <summary>Whether two factions have a pact (whichever is a people holds it).</summary>
    public static bool Has(ColonySim sim, int a, int b, CivPact pact)
    {
        if (a == b || (uint)a >= (uint)sim.Factions.Count || (uint)b >= (uint)sim.Factions.Count) return false;
        if (sim.Factions[a].IsCiv) return (sim.Civs.All[sim.Factions[a].Civ].Pacts(b) & pact) != 0;
        if (sim.Factions[b].IsCiv) return (sim.Civs.All[sim.Factions[b].Civ].Pacts(a) & pact) != 0;
        return false;
    }

    /// <summary>A pact's name.</summary>
    public static string PactName(CivPact p) => p switch
    {
        CivPact.Trade => "trade pact",
        CivPact.Borders => "border pact",
        CivPact.Trade | CivPact.Borders => "trade and border pacts",
        _ => "no pacts",
    };

    private static void Move(Civilization civ, int faction, int by) =>
        civ.Regard[faction] = Math.Clamp(civ.Regard[faction] + by, -Balance.DiploRegardMax, Balance.DiploRegardMax);

    /// <summary>Regard after a deal with one of its sites: a gift (nothing asked back) by its worth, a trade a little.</summary>
    internal static void Traded(ColonySim sim, Civilization civ, int faction, float given, bool gift)
    {
        civ.Ensure(sim.Factions.Count);
        // Its ways: giving freely warms them more to gifts and trade, keeping the hoard less to gifts.
        if (gift) Move(civ, faction, Math.Min(Balance.DiploGiftMax, (int)(given / Balance.DiploGiftPer * sim.Ways.GiftRate(faction))));
        else if (civ.Regard[faction] < Balance.TradeWarmthMax)
            civ.Regard[faction] = Math.Min(Balance.TradeWarmthMax, civ.Regard[faction] + (int)(Balance.TradeWarmth * (sim.Ways.Keeps(faction, Lore.Way.Give) ? Balance.GiveTrade : 1f)));
        sim.Ways.Drift(sim, faction, gift ? Lore.Way.Give : Lore.Way.Hoard, gift ? 2 : 1);
    }

    // ---- What a colony does ------------------------------------------------------------------------------------------

    /// <summary>A colony's act toward a people: proposing a pact (answered at once, by its opinion), ending one, or an
    /// insult. Returns what happened.</summary>
    internal string Act(ColonySim sim, int faction, int civId, DiploAct act)
    {
        if ((uint)civId >= (uint)sim.Civs.All.Count) return "There is no such people";
        if ((uint)faction >= (uint)sim.Factions.Count || sim.Factions[faction].IsCiv) return "Only a colony can treat with a people";
        var civ = sim.Civs.All[civId];
        civ.Ensure(sim.Factions.Count);
        int opinion = civ.Opinion(sim, faction);
        var pacts = civ.PactList[faction];
        string name = civ.Name;
        if (act == DiploAct.DeclareWar) return sim.Civs.Wars.DeclareByColony(sim, civ, faction);
        if (act == DiploAct.OfferPeace) return sim.Civs.Wars.OfferPeace(sim, civ, faction);
        if (act is DiploAct.ProposeTrade or DiploAct.ProposeBorders && sim.Civs.Wars.Between(civId, faction) is not null) return $"You are at war with {name}: make peace first";
        switch (act)
        {
            case DiploAct.ProposeTrade:
                if ((pacts & CivPact.Trade) != 0) return $"You already have a trade pact with {name}";
                if (opinion < Balance.CivFriendly) return $"{name} decline a trade pact: they would have to be friendly first (opinion {opinion:+0;-0;0}, friendly from {Balance.CivFriendly:+0})";
                Make(sim, civ, faction, CivPact.Trade);
                sim.Council.Treated(sim, faction); // (the Envoy carried it)
                return $"{name} agree to a trade pact: better prices at all their sites";
            case DiploAct.ProposeBorders:
                if ((pacts & CivPact.Borders) != 0) return $"You already have a border pact with {name}";
                if (opinion < Balance.CivWary) return $"{name} decline a border pact: they are too wary of you (opinion {opinion:+0;-0;0}, from {Balance.CivWary:+0;-0})";
                Make(sim, civ, faction, CivPact.Borders);
                sim.Council.Treated(sim, faction);
                return $"{name} agree to a border pact: neither culture will press on the other's";
            case DiploAct.EndTrade:
            case DiploAct.EndBorders:
                var which = act == DiploAct.EndTrade ? CivPact.Trade : CivPact.Borders;
                if ((pacts & which) == 0) return $"You have no {PactName(which)} with {name}";
                civ.PactList[faction] &= ~which;
                Move(civ, faction, -Balance.DiploBreak);
                Version++;
                return $"You end your {PactName(which)} with {name}; they take it ill";
            case DiploAct.Insult:
                Move(civ, faction, -Balance.DiploInsult);
                Version++;
                Lapse(sim, civ, faction, live: false);
                return $"You send {name} an insult. They will remember it (opinion now {civ.Opinion(sim, faction):+0;-0;0})";
        }
        return "Nothing happens";
    }

    private void Make(ColonySim sim, Civilization civ, int faction, CivPact pact)
    {
        civ.PactList[faction] |= pact;
        Move(civ, faction, Balance.DiploPactMade);
        Version++;
    }

    /// <summary>Pacts end when a people turns wary of the other side.</summary>
    private void Lapse(ColonySim sim, Civilization civ, int faction, bool live)
    {
        if (civ.PactList[faction] == CivPact.None || civ.Opinion(sim, faction) >= Balance.CivWary) return;
        var had = civ.PactList[faction];
        civ.PactList[faction] = CivPact.None;
        if (sim.Factions[faction].IsCiv && sim.Civs.All[sim.Factions[faction].Civ] is var other)
        {
            other.Ensure(sim.Factions.Count);
            other.PactList[civ.Faction] = CivPact.None;
        }
        Version++;
        sim.Announce($"{civ.Name} end their {PactName(had)} with you", faction, EventKind.Bad);
    }

    // ---- A people's day ----------------------------------------------------------------------------------------------

    /// <summary>A people's diplomatic day: regard fades toward its rest, pacts lapse where it has turned wary, it makes or
    /// ends pacts with other peoples, and (in play) it may send an envoy to a colony.</summary>
    internal void Day(ColonySim sim, Civilizations civs, Civilization civ, bool live)
    {
        civ.Ensure(sim.Factions.Count);
        for (int f = 0; f < sim.Factions.Count; f++)
        {
            if (f == civ.Faction) continue;
            int rest = (civ.PactList[f] & CivPact.Trade) != 0 ? Balance.DiploPactRegard : 0;
            if (civs.Day % Balance.DiploRegardFade == 0 && civ.Regard[f] != rest) civ.Regard[f] += Math.Sign(rest - civ.Regard[f]);
            if (!sim.Factions[f].IsCiv) Lapse(sim, civ, f, live);
        }
        foreach (var other in civs.All)
            if (other.Id > civ.Id) Peers(sim, civ, other, live);
        if (!live) return;
        for (int f = 0; f < sim.Factions.Count; f++)
            if (!sim.Factions[f].IsCiv) MaybeSend(sim, civs, civ, f);
    }

    /// <summary>Two peoples' pacts: a trade pact when both are friendly, a border pact when neither is wary and their sites
    /// are near; both lapse when either turns wary.</summary>
    private void Peers(ColonySim sim, Civilization a, Civilization b, bool live)
    {
        a.Ensure(sim.Factions.Count);
        b.Ensure(sim.Factions.Count);
        if (sim.Civs.Wars.FeudBetween(a.Id, b.Id) is not null) return; // at war: no pacts (ended when it began)
        int ab = a.Opinion(sim, b.Faction), ba = b.Opinion(sim, a.Faction), low = Math.Min(ab, ba);
        var had = a.PactList[b.Faction];
        var now = low >= Balance.CivWary ? had : CivPact.None;
        if (low >= Balance.CivFriendly) now |= CivPact.Trade;
        if (low >= Balance.CivWary && Nearest(a, b) <= Balance.DiploNear) now |= CivPact.Borders;
        if (now == had) return;
        a.PactList[b.Faction] = now;
        b.PactList[a.Faction] = now;
        Version++;
        if (!live) return;
        var made = now & ~had;
        if (made != CivPact.None) sim.Announce($"{a.Name} and {b.Name} make a {PactName(made)}");
        else sim.Announce($"{a.Name} and {b.Name} end their {PactName(had & ~now)}");
    }

    private static float Nearest(Civilization a, Civilization b)
    {
        float best = float.MaxValue;
        foreach (var s in a.SiteList)
            foreach (var t in b.SiteList)
                best = Math.Min(best, Dist(s.Center, t.Center));
        return best;
    }

    private static float Dist(TilePos a, TilePos b) => MathF.Sqrt((float)(a.X - b.X) * (a.X - b.X) + (float)(a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>
    /// Maybe an envoy to a colony, once enough days have passed since its last (a roll a day): a trade pact offered if it
    /// is friendly and has none; a border pact if it isn't wary, has none, and a site of its lies near (or the colony's
    /// culture has pressed it); a tribute demanded if it is wary or hostile or holds a grudge, of the goods the colony has
    /// most worth; a gift of its finest ware if it is friendly and trades under a pact. Never from wild folk.
    /// </summary>
    private void MaybeSend(ColonySim sim, Civilizations civs, Civilization civ, int colony)
    {
        if (civ.Wild || civ.SiteList.Count == 0) return;
        if (civs.Day - civ.EnvoyDay[colony] < Balance.DiploEnvoyDays) return;
        if (civs.Wars.Between(civ.Id, colony) is not null) return; // at war: no envoys
        if (sim.Factions[colony].Landing is not { } home) return;
        foreach (var e in _list)
            if (e.Civ == civ.Id && e.Colony == colony) return;
        if (Noise.Hash(civ.Seed, civs.Day, colony, 0xd1e) >= Balance.DiploEnvoyChance) return;
        CivSite site = civ.SiteList[0];
        foreach (var s in civ.SiteList)
            if (Dist(s.Center, home) < Dist(site.Center, home)) site = s;
        var stance = civ.Stance(sim, colony);
        var pacts = civ.PactList[colony];
        int opinion = civ.Opinion(sim, colony), grudge = civ.GrudgeOf(colony);
        var goods = new List<(int Type, int Count)>();
        EnvoyAim aim;
        if (stance == CivStance.Friendly && (pacts & CivPact.Trade) == 0) aim = EnvoyAim.TradePact;
        else if (opinion >= Balance.CivWary && (pacts & CivPact.Borders) == 0 && (Dist(site.Center, home) <= Balance.DiploNear || grudge < 0)) aim = EnvoyAim.BorderPact;
        else if ((stance <= CivStance.Wary || grudge <= -15) && Tribute(sim, civ, site, colony, goods)) aim = EnvoyAim.Tribute;
        else if (stance == CivStance.Friendly && (pacts & CivPact.Trade) != 0 && Gift(civ, site, goods)) aim = EnvoyAim.Gift;
        else return;
        civ.EnvoyDay[colony] = civs.Day;
        var to = Caravans.DepotOf(sim, colony) ?? home;
        long ticks = Math.Max(Balance.CaravanMinTicks, (long)(Dist(site.Center, to) * Balance.CaravanTicksPerTile));
        _list.Add(new Envoy
        {
            Id = _next++, Civ = civ.Id, Site = site.Id, Colony = colony, Aim = aim, From = site.Center, To = to,
            Leg = EnvoyLeg.Coming, Departed = sim.Tick, Until = sim.Tick + ticks, Goods = goods,
        });
        Version++;
        sim.Announce(Lore.Voice.Say(sim, "envoy_out", colony, site.Id, ("civ", civ.Name), ("site", site.Name)), colony);
    }

    /// <summary>A tribute's goods: the one or two the colony has most worth of (to the site), about
    /// <see cref="Balance.DiploTribute"/> marks, never more than half of any.</summary>
    internal static bool Tribute(ColonySim sim, Civilization civ, CivSite site, int colony, List<(int Type, int Count)> goods, float worth = Balance.DiploTribute)
    {
        var stores = Trades.Stores(sim, colony);
        var ranked = new List<(int Type, float Score)>();
        for (int i = 0; i < stores.Length; i++)
        {
            if (stores[i] < 4) continue;
            var t = new ItemType((ushort)i);
            if (!CivTrade.Tradable(t)) continue;
            ranked.Add((i, CivTrade.Value(t) * CivTrade.Want(sim, civ, site, t) * MathF.Min(stores[i], 60)));
        }
        ranked.Sort((x, y) => y.Score != x.Score ? y.Score.CompareTo(x.Score) : x.Type.CompareTo(y.Type));
        float left = worth;
        foreach (var (type, _) in ranked.Take(2))
        {
            float value = CivTrade.Value(new ItemType((ushort)type));
            int n = Math.Min(stores[type] / 2, (int)MathF.Ceiling(left / value / (goods.Count == 0 && ranked.Count > 1 ? 2 : 1)));
            if (n <= 0) continue;
            goods.Add((type, n));
            left -= n * value;
        }
        return goods.Count > 0;
    }

    /// <summary>A gift's goods: the site's finest ware in stock, about <see cref="Balance.DiploGift"/> marks, never more than
    /// half its stock (taken from it now: the envoy carries it).</summary>
    private static bool Gift(Civilization civ, CivSite site, List<(int Type, int Count)> goods)
    {
        if (site.Stock is not { } stock) return false;
        int best = -1;
        for (int i = 0; i < stock.Length; i++)
            if (stock[i] >= 2 && (best < 0 || CivTrade.Value(new ItemType((ushort)i)) > CivTrade.Value(new ItemType((ushort)best)))) best = i;
        if (best < 0) return false;
        int n = Math.Max(1, Math.Min(stock[best] / 2, (int)MathF.Ceiling(Balance.DiploGift / CivTrade.Value(new ItemType((ushort)best)))));
        stock[best] -= n;
        goods.Add((best, n));
        return true;
    }

    // ---- Envoys on the way -------------------------------------------------------------------------------------------

    internal void Tick(ColonySim sim)
    {
        for (int i = 0; i < _list.Count; i++)
        {
            var e = _list[i];
            if (sim.Tick < e.Until) continue;
            switch (e.Leg)
            {
                case EnvoyLeg.Coming:
                    e.To = Caravans.DepotOf(sim, e.Colony) ?? e.To;
                    var civ = sim.Civs.All[e.Civ];
                    if (e.Aim == EnvoyAim.Gift)
                    {
                        foreach (var (type, count) in e.Goods) sim.Items.Drop(e.To, new ItemType((ushort)type), count);
                        sim.Announce($"An envoy of {civ.Name} brings you a gift of {e.GoodsText}, left at {(Caravans.DepotOf(sim, e.Colony) is null ? "your landing" : "your trade depot")}", e.Colony, EventKind.Envoy, at: e.To);
                        GoHome(sim, e);
                        break;
                    }
                    e.Leg = EnvoyLeg.Waiting;
                    e.Departed = sim.Tick;
                    e.Until = sim.Tick + Balance.DiploEnvoyWait;
                    Version++;
                    sim.Announce($"An envoy of {civ.Name} has come and {e.Purpose}: answer in the Peoples window (Stats) before it leaves", e.Colony, EventKind.Envoy, at: e.To);
                    break;
                case EnvoyLeg.Waiting:
                    Resolve(sim, e, accept: false, waited: true);
                    break;
                case EnvoyLeg.Going:
                    _list.RemoveAt(i--);
                    Version++;
                    break;
            }
        }
    }

    /// <summary>A colony answers an envoy waiting on it. Paying a tribute needs the goods in its stores.</summary>
    internal string Answer(ColonySim sim, int colony, int envoyId, bool accept)
    {
        var e = _list.FirstOrDefault(x => x.Id == envoyId);
        if (e is null || e.Colony != colony) return "That envoy has gone";
        if (e.Leg == EnvoyLeg.Going) return "That envoy has gone";
        if (e.Leg != EnvoyLeg.Waiting) return "The envoy hasn't arrived yet";
        if (accept && e.Aim == EnvoyAim.Tribute)
        {
            var stores = Trades.Stores(sim, colony);
            foreach (var (type, count) in e.Goods)
                if (stores[type] < count) return $"You have only {stores[type]} {new ItemType((ushort)type).Name.ToLowerInvariant()} of the {count} they ask";
        }
        sim.Council.Treated(sim, colony); // (the Envoy answered it)
        return Resolve(sim, e, accept, waited: false);
    }

    /// <summary>
    /// The colony's Envoy (<see cref="Lore.Council"/>) bargains over the tribute a waiting envoy demands, once an envoy: won
    /// (<see cref="Balance.HaggleChance"/>, more with skill), the tribute falls by a share that grows with the Envoy's
    /// effect; lost, the people take it ill (<see cref="Balance.DiploHaggleFail"/>) and the tribute stands.
    /// </summary>
    internal string Haggle(ColonySim sim, int colony, int envoyId)
    {
        var e = _list.FirstOrDefault(x => x.Id == envoyId);
        if (e is null || e.Colony != colony || e.Leg == EnvoyLeg.Going) return "That envoy has gone";
        if (e.Leg != EnvoyLeg.Waiting) return "The envoy hasn't arrived yet";
        if (e.Aim != EnvoyAim.Tribute) return "That envoy asks no tribute";
        var (won, cut, why) = sim.Council.Haggle(sim, colony, e.Id);
        if (why is not null) return why;
        var civ = sim.Civs.All[e.Civ];
        civ.Ensure(sim.Factions.Count);
        Version++;
        if (!won)
        {
            Move(civ, colony, -Balance.DiploHaggleFail);
            return $"{civ.Name}'s envoy will not bargain, and takes it ill: the tribute stands at {e.GoodsText}";
        }
        for (int i = 0; i < e.Goods.Count; i++)
            e.Goods[i] = (e.Goods[i].Type, Math.Max(1, (int)MathF.Round(e.Goods[i].Count * (1 - cut))));
        return $"{civ.Name}'s envoy is talked down by {cut * 100:0}%: the tribute is now {e.GoodsText}";
    }

    private string Resolve(ColonySim sim, Envoy e, bool accept, bool waited)
    {
        var civ = sim.Civs.All[e.Civ];
        civ.Ensure(sim.Factions.Count);
        int f = e.Colony;
        string msg;
        switch (e.Aim)
        {
            case EnvoyAim.TradePact:
            case EnvoyAim.BorderPact:
                var pact = e.Aim == EnvoyAim.TradePact ? CivPact.Trade : CivPact.Borders;
                if (accept)
                {
                    Make(sim, civ, f, pact);
                    msg = $"You agree a {PactName(pact)} with {civ.Name}";
                }
                else
                {
                    Move(civ, f, -Balance.DiploRefusePact);
                    msg = waited ? $"The envoy of {civ.Name} leaves without an answer" : $"You turn down {civ.Name}'s {PactName(pact)}";
                }
                break;
            case EnvoyAim.Tribute:
                if (accept)
                {
                    foreach (var (type, count) in e.Goods) Take(sim, f, new ItemType((ushort)type), count);
                    Move(civ, f, Balance.DiploPaidTribute);
                    civ.Grudge[f] /= 2;
                    msg = $"You pay {civ.Name} their tribute; they are appeased";
                }
                else
                {
                    Move(civ, f, -Balance.DiploRefuseTribute);
                    msg = waited ? $"The envoy of {civ.Name} leaves unpaid: they will remember it" : $"You refuse {civ.Name} their tribute: they will remember it";
                }
                break;
            default:
                msg = "";
                break;
        }
        Lapse(sim, civ, f, live: true);
        if (waited) sim.Announce(msg, f);
        GoHome(sim, e);
        return msg;
    }

    /// <summary>Takes goods from a colony's stores (what it may send), cell by cell in order.</summary>
    internal static void Take(ColonySim sim, int faction, ItemType type, int count)
    {
        var cells = sim.Items.All.Where(kv => kv.Value.Type == type && kv.Value.Available > 0).Select(kv => kv.Key).OrderBy(p => (p.Z, p.Y, p.X)).ToList();
        foreach (var p in cells)
        {
            if (count <= 0) return;
            if (!Trades.Sendable(sim, p, type, faction)) continue;
            count -= sim.Items.Consume(p, count);
        }
    }

    private void GoHome(ColonySim sim, Envoy e)
    {
        e.Leg = EnvoyLeg.Going;
        e.Departed = sim.Tick;
        e.Until = sim.Tick + Math.Max(Balance.CaravanMinTicks, (long)(Dist(e.From, e.To) * Balance.CaravanTicksPerTile));
        Version++;
    }

    // ---- Snapshot and hash ---------------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_next);
        w.Write(_list.Count);
        foreach (var e in _list)
        {
            w.Write(e.Id); w.Write(e.Civ); w.Write(e.Site); w.Write(e.Colony); w.Write((byte)e.Aim);
            Net.SnapIO.Write(w, e.From); Net.SnapIO.Write(w, e.To); w.Write((byte)e.Leg); w.Write(e.Departed); w.Write(e.Until);
            w.Write(e.Goods.Count);
            foreach (var (type, count) in e.Goods) { w.Write((ushort)type); w.Write(count); }
        }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _list.Clear();
        _next = r.ReadInt32();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var e = new Envoy
            {
                Id = r.ReadInt32(), Civ = r.ReadInt32(), Site = r.ReadInt32(), Colony = r.ReadInt32(), Aim = (EnvoyAim)r.ReadByte(),
                From = Net.SnapIO.ReadPos(r), To = Net.SnapIO.ReadPos(r), Leg = (EnvoyLeg)r.ReadByte(), Departed = r.ReadInt64(), Until = r.ReadInt64(),
            };
            int g = r.ReadInt32();
            for (int k = 0; k < g; k++) e.Goods.Add((r.ReadUInt16(), r.ReadInt32()));
            _list.Add(e);
        }
    }

    internal IEnumerable<long> HashParts()
    {
        yield return _next;
        foreach (var e in _list) { yield return e.Id; yield return (long)e.Leg; yield return e.Until; yield return e.Goods.Sum(g => g.Type * 31L + g.Count); }
    }
}
