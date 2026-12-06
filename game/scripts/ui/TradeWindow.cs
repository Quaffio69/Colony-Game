using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Commands;
using Colony.Core.Items;
using Colony.Core.Trade;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// F6: trade with the other colonies and with the world's peoples. The left column lists who you can trade with: other
/// colonies, then each civilization's sites and the wild folk's lone sites (rank, how they regard you, how far). On the
/// right: offers and deals (whose move, what each side gives, delivery progress) with Accept / Counter / Decline /
/// Withdraw; and the offer being drawn up: what you give from your stores and what you ask for (click an item to add it,
/// − + to change the amount, Shift for tens), sent as a new offer or as the counter to one. A colony's deals are carried
/// by each side's traders (work: Trading) to the other's depot; a site answers at once, at its own prices (shown, with
/// whether it would agree), and sends a caravan that takes your side from your stores and unloads its side at your depot.
/// </summary>
public partial class TradeWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private int _partner = -1;
    /// <summary>The site traded with (-1: a colony, <see cref="_partner"/>).</summary>
    private int _site = -1;
    /// <summary>The deal the offer being drawn up answers (0: a new offer).</summary>
    private int _counter;
    private readonly SortedDictionary<int, int> _give = new(), _ask = new();
    private string _shown = "";
    private int _edits;
    private const int ShownStock = 14;

    public TradeWindow(GameUi ui) : base("trade", "Trade", "$", "accent", "F6")
    {
        _ui = ui;
        MinCols = 96;
        Default = new WindowState { X = 3, Y = 3, W = 112, H = 34 };
    }
    public TradeWindow() : this(null!) { }

    protected override void Build() => _shown = "";

    private int Me => _ui.Me;

    /// <summary>Opens on a site (the Peoples window's Trade button).</summary>
    public void TradeWith(int site)
    {
        if (_site != site) ClearOffer();
        _site = site;
        _partner = _ui.Sim.Civs.SiteById(site) is { } found ? found.Civ.Faction : -1;
        _ui.OpenWindow("trade");
        Changed();
    }

    public override void Tick()
    {
        var sim = _ui.Sim;
        if (_site >= 0 && sim.Civs.SiteById(_site) is null) _site = -1;
        if (_site < 0 && (_partner == Me || _partner >= sim.Factions.Count || (_partner >= 0 && sim.Factions[_partner].IsCiv))) _partner = -1;
        if (_partner < 0 && _site < 0)
        {
            if (sim.ColonyCount > 1) _partner = sim.NextColony(Me);
            else if (Sites(sim).FirstOrDefault() is { Site: { } first, Civ: { } civ }) (_site, _partner) = (first.Id, civ.Faction);
        }
        string key = $"{sim.Trades.Version}|{Me}|{_partner}|{_site}|{_counter}|{_edits}|{sim.Factions.Count}|{sim.Stockpiles.Version}|{sim.Civs.Version}|{sim.Civs.Caravans.Version}|{sim.Tick / 60}";
        if (key == _shown) return;
        _shown = key;
        Rebuild();
    }

    /// <summary>After a click: rebuilt next frame (the pressed button may not be freed inside its own signal).</summary>
    private void Changed()
    {
        _edits++;
        Callable.From(() => { _shown = ""; Tick(); }).CallDeferred();
    }

    private static IEnumerable<(Civilization Civ, CivSite Site)> Sites(ColonySim sim) =>
        sim.Civs.All.OrderBy(c => c.Wild).SelectMany(c => c.Sites.Select(s => (c, s)));

    private (Civilization Civ, CivSite Site)? Site => _site >= 0 ? _ui.Sim.Civs.SiteById(_site) : null;

    private string PartnerName => Site is { } s ? s.Site.Name : _partner >= 0 ? _ui.Sim.Factions[_partner].Name : "";

    private void Rebuild()
    {
        var sim = _ui.Sim;
        G.Clear(Header);
        G.Clear(Content);
        G.Clear(Footer);
        if (sim.ColonyCount < 2 && !sim.Civs.Any)
        {
            Content.AddChild(G.Para("There is nobody to trade with. Start a game with neighbours (New colony: Neighbours) or with two or more " +
                                    "colonies, or play online (Multiplayer); F4 plays the next colony in a hot-seat game.", "Dim"));
            return;
        }

        int waiting = sim.Trades.All.Count(d => d.State == TradeState.Offered && d.Turn == Me);
        var bar = new HBoxContainer();
        bar.AddChild(G.Text($"Trading with {PartnerName}", "Hi", bold: true));
        bar.AddChild(G.Spacer());
        bar.AddChild(G.Text(waiting > 0 ? $"{G.Plural(waiting, "offer")} waiting on you" : "", "Warn"));
        Header.AddChild(bar);
        if (!sim.Stockpiles.HasDepot(Me))
            Header.AddChild(G.Para("You have no trade depot: zone one (Build, Zones, Trade depot) so what you buy can be delivered.", "Warn"));

        var cols = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        cols.AddThemeConstantOverride("separation", (int)(GlyphTheme.Cell.X * 2));
        var left = new VBoxContainer { CustomMinimumSize = new Vector2(GlyphTheme.Cell.X * 30, 0) };
        var right = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        cols.AddChild(left);
        cols.AddChild(right);
        Content.AddChild(cols);
        Partners(left);

        // Deals: open ones first (newest first), then a few settled ones.
        var mine = sim.Trades.All.Where(d => d.Involves(Me)).ToList();
        var open = mine.Where(d => d.Open).OrderByDescending(d => d.Updated).ThenByDescending(d => d.Id).ToList();
        var closed = mine.Where(d => !d.Open).OrderByDescending(d => d.Updated).ThenByDescending(d => d.Id).Take(4).ToList();
        right.AddChild(new GlyphSection("Offers and deals"));
        if (open.Count == 0 && closed.Count == 0) right.AddChild(G.Para("None yet: draw up an offer below.", "Faint"));
        foreach (var d in open.Concat(closed)) DealRow(right, d);

        right.AddChild(G.Gap());
        if (_partner >= 0) Composer(right);

        // Footer: send or clear the offer.
        var foot = new HBoxContainer();
        bool any = _give.Count + _ask.Count > 0;
        var send = G.Button(_counter != 0 ? " Send counter-offer " : " Propose ", Send,
            _counter != 0 ? $"Answer {PartnerName}'s offer with these terms" : $"Offer these terms to {PartnerName}", "Primary");
        send.Disabled = !any || _partner < 0;
        foot.AddChild(send);
        if (Site is not null && _counter == 0)
        {
            // A gift: what you offer, nothing asked back. Their people warm to you by its worth.
            var gift = G.Button(" Give as gift ", () => { _ask.Clear(); Send(); },
                $"Give {PartnerName} what you offer, asking nothing back: their people warm to you by its worth (diplomacy)");
            gift.Disabled = _give.Count == 0;
            foot.AddChild(gift);
        }
        foot.AddChild(G.Button(" Clear ", () => { ClearOffer(); Changed(); }, "Start the offer afresh"));
        foot.AddChild(G.Spacer());
        foot.AddChild(G.Text(Site is null ? "Agreed deals: traders (work: Trading) carry the goods to the buyer's depot"
            : "Agreed deals: their caravan takes your side from your stores and unloads theirs at your depot", "Faint"));
        Footer.AddChild(foot);
    }

    // ---- Who to trade with ----------------------------------------------------------------------------------

    private void Partners(VBoxContainer col)
    {
        var sim = _ui.Sim;
        var colonies = Enumerable.Range(0, sim.Factions.Count).Where(f => f != Me && !sim.Factions[f].IsCiv).ToList();
        if (colonies.Count > 0)
        {
            col.AddChild(new GlyphSection("Colonies"));
            foreach (int f in colonies)
            {
                int faction = f;
                col.AddChild(PartnerRow("☺", ColonistView.FactionColor(f), sim.Factions[f].Name, "", "Dim", _site < 0 && _partner == f,
                    $"Trade with {sim.Factions[f].Name}: offers go in turns", () => { _site = -1; _partner = faction; ClearOffer(); Changed(); }));
            }
        }
        Civilization? last = null;
        foreach (var (civ, site) in Sites(sim))
        {
            if (civ != last)
            {
                last = civ;
                col.AddChild(new GlyphSection(civ.Wild ? $"{civ.Name} (wild)" : civ.Name));
            }
            var stance = civ.Stance(sim, Me);
            string rank = site.Heart(sim) is { } h ? Colony.Core.Industry.Culture.Numeral(h.MonumentRank) : "–";
            var s = site;
            var c = civ;
            col.AddChild(PartnerRow("♦", ColonistView.FactionColor(civ.Faction), site.Name, $"{rank} {Civilization.StanceName(stance).ToLowerInvariant()}",
                stance switch { CivStance.Hostile => "Bad", CivStance.Wary => "Warn", CivStance.Friendly => "Good", _ => "Dim" }, _site == site.Id,
                $"{site.Name} ({civ.Name}): rank {rank}, {site.Folk(sim)} folk; {Civilization.StanceName(stance).ToLowerInvariant()} toward you. " +
                (stance == CivStance.Hostile ? "They will not trade." : "They sell what they make; their caravan comes to your depot."),
                () => { _site = s.Id; _partner = c.Faction; ClearOffer(); Changed(); }));
        }
    }

    private static Control PartnerRow(string glyph, Color color, string name, string note, string tone, bool on, string tip, Action pick)
    {
        var row = new GlyphRow { Clickable = true };
        row.AddChild(new GlyphChip(glyph, color));
        row.AddChild(G.Text($" {name}", on ? "Hi" : "Text", bold: on, expand: true));
        row.AddChild(G.Text(note, tone));
        row.Pressed += pick;
        row.MouseEntered += () => GlyphStatus.Tip = tip;
        row.MouseExited += () => GlyphStatus.Tip = null;
        return row;
    }

    // ---- Deals ---------------------------------------------------------------------------------------------

    private void DealRow(VBoxContainer into, TradeDeal d)
    {
        var sim = _ui.Sim;
        int other = d.Other(Me);
        var site = d.WithSite ? sim.Civs.SiteById(d.Site) : null;
        string name = site?.Site.Name ?? sim.Factions[other].Name;
        var caravan = d.WithSite ? sim.Civs.Caravans.All.FirstOrDefault(c => c.Deal == d.Id) : null;
        var (status, tone) = d.State switch
        {
            TradeState.Offered when d.Turn == Me => (d.Round > 0 ? "they counter: your move" : "your move", "Warn"),
            TradeState.Offered => ("waiting for their answer", "Dim"),
            TradeState.Accepted when caravan is { Leg: CaravanLeg.Coming } => ($"caravan on the way ({caravan.Along(sim.Tick):P0})", "Info"),
            TradeState.Accepted when caravan is { Leg: CaravanLeg.AtDepot } => ("caravan at your depot: waiting for your goods", "Warn"),
            TradeState.Accepted => ("agreed: delivering", "Info"),
            TradeState.Done => ("done", "Good"),
            TradeState.Declined => (d.Turn == Me ? "you declined" : "they declined", "Faint"),
            _ => (d.Turn == Me ? "they withdrew" : "you withdrew", "Faint"),
        };
        var row = new HBoxContainer();
        row.AddChild(new GlyphChip("$", d.Open ? "accent" : "dim"));
        row.AddChild(G.Text($" #{d.Id} with {name}", d.Open ? "Hi" : "Dim", bold: d.Open, cols: 26));
        row.AddChild(G.Text(status, tone, expand: true));
        if (d.State == TradeState.Offered && d.Turn == Me)
        {
            var deal = d;
            row.AddChild(G.Button(" Accept ", () => { _ui.Tool.Issue(new AcceptTrade(deal.Id)); Changed(); },
                "Agree to these terms: binding", "Primary"));
            row.AddChild(G.Button(" Counter ", () => { LoadOffer(deal); Changed(); }, "Change the terms below and send them back"));
            row.AddChild(G.Button(" Decline ", () => { _ui.Tool.Issue(new RejectTrade(deal.Id)); Changed(); }, "Turn the offer down"));
        }
        else if (d.State == TradeState.Offered)
        {
            var deal = d;
            row.AddChild(G.Button(" Withdraw ", () => { _ui.Tool.Issue(new RejectTrade(deal.Id)); Changed(); }, "Take your offer back"));
        }
        into.AddChild(row);
        into.AddChild(Terms("   You give", d, d.From(Me), Me, site));
        into.AddChild(Terms("   You get", d, d.From(other), other, site));
    }

    private Control Terms(string label, TradeDeal d, IEnumerable<TradeLine> lines, int from, (Civilization Civ, CivSite Site)? site)
    {
        var sim = _ui.Sim;
        var row = new HBoxContainer();
        row.AddChild(G.Text(label, "Faint", cols: 13));
        var list = lines.ToList();
        if (list.Count == 0)
        {
            row.AddChild(G.Text("nothing", "Faint"));
            return row;
        }
        int[]? stores = d.Open ? Stock(from, site) : null;
        var parts = new List<string>();
        foreach (var l in list)
        {
            string s = $"{l.Count} {l.Type.Name.ToLowerInvariant()}";
            if (d.State == TradeState.Offered && stores![l.Type.Index] < l.Count)
                s += from == Me ? $" (you have {stores[l.Type.Index]})" : $" (they have {stores[l.Type.Index]})";
            if (d.State == TradeState.Accepted)
            {
                s += $" ({l.Delivered} delivered{(l.InTransit > 0 ? $", {l.InTransit} on the way" : "")}";
                if (l.Unclaimed > 0 && stores![l.Type.Index] == 0) s += from == Me ? ", none in your stores" : ", they have none yet";
                s += ")";
            }
            parts.Add(s);
        }
        var text = G.Text(string.Join(" · ", parts), d.Open ? "Text" : "Dim", expand: true);
        text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        row.AddChild(text);
        return row;
    }

    /// <summary>What a side has to trade: a colony's stores, or a site's stock.</summary>
    private int[] Stock(int faction, (Civilization Civ, CivSite Site)? site)
    {
        if (faction == Me || site is null) return Trades.Stores(_ui.Sim, faction);
        var stock = new int[ItemInfo.TypeCount];
        foreach (var t in CivTrade.Wares(_ui.Sim, site.Value.Civ, site.Value.Site)) stock[t.Index] = CivTrade.InStock(site.Value.Site, t);
        return stock;
    }

    // ---- The offer being drawn up ---------------------------------------------------------------------------

    private void Composer(VBoxContainer into)
    {
        var sim = _ui.Sim;
        var site = Site;
        into.AddChild(new GlyphSection(_counter != 0 ? $"Counter-offer to {PartnerName} (deal #{_counter})" : $"New offer to {PartnerName}"));
        if (site is { } s && CivTrade.Refuses(sim, s.Civ, Me) is { } no)
        {
            into.AddChild(G.Para(no, "Bad"));
            return;
        }
        var mineStock = Trades.Stores(sim, Me);
        var theirStock = Stock(_partner, site);
        var cols = new HBoxContainer();
        cols.AddThemeConstantOverride("separation", (int)(GlyphTheme.Cell.X * 3));
        Func<ItemType, string>? give = null, ask = null;
        if (site is { } st)
        {
            give = t => CivTrade.Tradable(t) ? $"{CivTrade.Bid(sim, st.Civ, st.Site, t, Me):0.#}" : "–";
            ask = t => $"{CivTrade.Ask(sim, st.Civ, t, Me):0.#}";
        }
        cols.AddChild(Side("You give", _give, mineStock, "your stores", give, site is null ? null : "they pay"));
        cols.AddChild(Side("You ask for", _ask, theirStock, site is { } p ? $"{p.Site.Name}'s wares" : $"{PartnerName}'s stores", ask, site is null ? null : "they ask"));
        into.AddChild(cols);
        if (site is { } at && _give.Count + _ask.Count > 0)
        {
            float gets = _give.Sum(e => e.Value * CivTrade.Bid(sim, at.Civ, at.Site, new ItemType((ushort)e.Key), Me));
            float gives = _ask.Sum(e => e.Value * CivTrade.Ask(sim, at.Civ, new ItemType((ushort)e.Key), Me));
            bool fair = gets >= gives - 0.001f;
            into.AddChild(G.Gap(0.3f));
            into.AddChild(G.Para($"To {at.Site.Name} your side is worth {gets:0.#} marks and theirs {gives:0.#}: " +
                                 (fair ? "they would agree." : $"they would want {gives - gets:0.#} more, or give you less."), fair ? "Good" : "Warn"));
        }
    }

    private Control Side(string title, SortedDictionary<int, int> terms, int[] stock, string storeName, Func<ItemType, string>? price, string? priceLabel)
    {
        var col = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var head = new HBoxContainer();
        head.AddChild(G.Text(title, "Hi", bold: true, expand: true));
        if (priceLabel != null) head.AddChild(G.Text(priceLabel + " (each)", "Faint"));
        col.AddChild(head);
        if (terms.Count == 0) col.AddChild(G.Text("nothing yet", "Faint"));
        foreach (var (index, count) in terms.ToList())
        {
            var type = new ItemType((ushort)index);
            int i = index;
            var row = new HBoxContainer();
            row.AddChild(new GlyphChip(ItemLook.Glyph(type), ItemLook.Color(type)));
            row.AddChild(G.Text($" {type.Name}", "Text", cols: 18));
            row.AddChild(G.Button(" − ", () => { Step(terms, i, -1); Changed(); }, "One fewer (Shift: ten)", "Ghost"));
            row.AddChild(G.Text(count.ToString(), "Hi", cols: 6, align: HorizontalAlignment.Center));
            row.AddChild(G.Button(" + ", () => { Step(terms, i, 1); Changed(); }, "One more (Shift: ten)", "Ghost"));
            if (count > stock[i]) row.AddChild(G.Text($" {stock[i]} in store", "Warn"));
            row.AddChild(G.Spacer());
            if (price != null) row.AddChild(G.Text(price(type), "Dim", cols: 6, align: HorizontalAlignment.Right));
            row.AddChild(G.Button(" × ", () => { terms.Remove(i); Changed(); }, "Take it off the offer", "Ghost"));
            col.AddChild(row);
        }
        col.AddChild(G.Gap(0.3f));
        col.AddChild(G.Text($"Add from {storeName}:", "Faint"));
        // Your stores: the most first. A site's wares: the finest first (all of them: what it makes says what it is).
        var held = Enumerable.Range(0, stock.Length).Where(i => stock[i] > 0 && !terms.ContainsKey(i));
        var top = (price != null && priceLabel == "they ask"
            ? held.OrderByDescending(i => CivTrade.Value(new ItemType((ushort)i))).ThenBy(i => i).Take(ShownStock * 2)
            : held.OrderByDescending(i => stock[i]).ThenBy(i => i).Take(ShownStock)).ToList();
        if (top.Count == 0) col.AddChild(G.Text("  nothing in store", "Faint"));
        foreach (int i in top)
        {
            var type = new ItemType((ushort)i);
            int have = stock[i], index = i;
            var row = new GlyphRow { Clickable = true };
            row.AddChild(new GlyphChip(ItemLook.Glyph(type), ItemLook.Color(type)));
            row.AddChild(G.Text($" {type.Name}", "Text", expand: true));
            row.AddChild(G.Text(have.ToString(), "Dim", cols: 7, align: HorizontalAlignment.Right));
            if (price != null) row.AddChild(G.Text(price(type), "Faint", cols: 6, align: HorizontalAlignment.Right));
            row.Pressed += () => { terms[index] = Math.Min(have, 10); Changed(); };
            row.MouseEntered += () => GlyphStatus.Tip = $"Add {type.Name.ToLowerInvariant()} to the offer ({have} in {storeName})" + (price != null ? $": {price(type)} marks each" : "");
            row.MouseExited += () => GlyphStatus.Tip = null;
            col.AddChild(row);
        }
        return col;
    }

    private static void Step(SortedDictionary<int, int> terms, int index, int sign)
    {
        int by = Input.IsKeyPressed(Key.Shift) ? 10 : 1;
        int n = Math.Clamp(terms.GetValueOrDefault(index) + sign * by, 0, Trades.MaxCount);
        if (n == 0) terms.Remove(index);
        else terms[index] = n;
    }

    private void ClearOffer()
    {
        _give.Clear();
        _ask.Clear();
        _counter = 0;
    }

    /// <summary>Loads a deal's terms to counter it.</summary>
    private void LoadOffer(TradeDeal d)
    {
        ClearOffer();
        _partner = d.Other(Me);
        _site = d.Site;
        _counter = d.Id;
        foreach (var l in d.Lines) (l.From == Me ? _give : _ask)[l.Type.Index] = l.Count;
    }

    private void Send()
    {
        var lines = _give.Select(e => new TradeTerm(Me, new ItemType((ushort)e.Key).Id, e.Value))
            .Concat(_ask.Select(e => new TradeTerm(_partner, new ItemType((ushort)e.Key).Id, e.Value))).ToArray();
        var terms = new TradeTerms(lines);
        _ui.Tool.Issue(_counter != 0 ? new CounterTrade(_counter, terms) : _site >= 0 ? new OfferToSite(_site, terms) : new ProposeTrade(_partner, terms));
        ClearOffer();
        Changed();
    }
}
