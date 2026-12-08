// The peoples, war and captives in the playtest: what the Peoples and Military windows show, as text, and the orders
// their buttons issue.
using System.Text;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Trade;
using Colony.Core.World;

static class CivPlay
{
    /// <summary>"civs=2 wild=4 difficulty=normal history=established" (the menu's defaults when left out; civs=0 wild=0: none).</summary>
    public static CivSettings Settings(IEnumerable<string> args)
    {
        var s = CivSettings.Default;
        foreach (var a in args)
        {
            var kv = a.Split('=', 2);
            if (kv.Length != 2) continue;
            s = kv[0].ToLowerInvariant() switch
            {
                "civs" => s with { Count = int.Parse(kv[1]) },
                "wild" => s with { Wild = int.Parse(kv[1]) },
                "difficulty" => s with { Difficulty = Enum.Parse<CivDifficulty>(kv[1], true) },
                "history" => s with { History = Enum.Parse<CivHistory>(kv[1], true) },
                _ => s,
            };
        }
        return s;
    }

    private static string Bearing(ColonySim sim, TilePos to)
    {
        var from = sim.Factions[0].Landing ?? new TilePos(sim.World.Width / 2, sim.World.Depth / 2, 0);
        int dx = to.X - from.X, dy = to.Y - from.Y;
        int dist = (int)MathF.Round(MathF.Sqrt(dx * dx + dy * dy));
        if (dist < 4) return "here";
        string[] names = ["east", "north-east", "north", "north-west", "west", "south-west", "south", "south-east"];
        int octant = ((int)MathF.Round(MathF.Atan2(dy, dx) / (MathF.PI / 4)) + 8) % 8;
        return $"{dist} tiles {names[octant]}";
    }

    private static int Hours(ColonySim sim, long until) => (int)MathF.Ceiling(Math.Max(0, until - sim.Tick) * 24f / Balance.Day);

    /// <summary>The Peoples window as text: bands, levy, envoys, each people (stance, pacts, wars, sites), captives, ruins.</summary>
    public static string Section(ColonySim sim)
    {
        if (!sim.Civs.Any) return "";
        const int me = 0;
        var s = new StringBuilder();
        s.AppendLine();
        s.AppendLine("## Peoples");
        foreach (var b in sim.Civs.Wars.Bands.Where(b => b.Colony == me && b.Leg != BandLeg.Returning))
        {
            var civ = sim.Civs.All[b.Civ];
            int levies = b.Members.Count(m => m.Levy);
            string who = $"{b.Members.Count - levies} champions{(levies > 0 ? $" and {levies} levies" : "")}";
            s.AppendLine("- WAR BAND " + b.Leg switch
            {
                BandLeg.Marching => $"{(b.Siege ? "(a host) " : "")}of {civ.Name} ({who}) marches on you: here in about {Hours(sim, b.Until)} h",
                BandLeg.Raiding when b.Siege => $"{who} of {civ.Name} besiege your heart{(b.Hold > 0 ? $": held {b.Hold * 100 / Balance.TakeHoldTicks}% of the way to taking it{(b.Sacked ? " (sacked)" : "")}" : "")}",
                BandLeg.Raiding => $"{who} of {civ.Name} are raiding, came in at {b.Entry.X},{b.Entry.Y}",
                _ => $"of {civ.Name} falls back",
            });
        }
        var folk = sim.Factions[me].Folk;
        if (sim.Civs.Wars.All.Any(w => w.Foe == me) || folk.LevyCalled)
            s.AppendLine($"- Levy: {(folk.LevyCalled ? $"{folk.LeviesOut} under arms" : "not called")} (`callevy on|off`, `levy X Y N` per hall)");
        foreach (var e in sim.Civs.Diplomacy.Envoys.Where(e => e.Colony == me && e.Leg != EnvoyLeg.Going))
        {
            var civ = sim.Civs.All[e.Civ];
            s.AppendLine(e.Leg == EnvoyLeg.Coming
                ? $"- An envoy of {civ.Name} is on the way (about {Hours(sim, e.Until)} h)"
                : $"- ENVOY #{e.Id} of {civ.Name} {e.Purpose} ({Hours(sim, e.Until)} h left to answer: `envoy {e.Id} yes|no`)");
        }
        foreach (var civ in sim.Civs.All)
        {
            var race = Catalog.Race(civ.Race);
            if (civ.Gone) { s.AppendLine($"- [{civ.Id}] {civ.Name}: no more (every site fallen)"); continue; }
            int champions = civ.Sites.Sum(x => x.Champions.Count);
            var pacts = civ.Pacts(me);
            s.AppendLine($"- [{civ.Id}] {civ.Name} ({(civ.Wild ? $"wild {race.FolkPlural.ToLowerInvariant()}" : race.Colonists.ToLowerInvariant())}): " +
                         $"{Civilization.StanceName(civ.Stance(sim, me))} {civ.Opinion(sim, me):+0;-0;0} (race feeling {civ.People.Attitude(sim.Factions[me].Race):+0;-0;0}, temper {civ.Temper:+0;-0;0}, border friction {civ.GrudgeOf(me):+0;-0;0}, your deeds {civ.RegardOf(me):+0;-0;0}); " +
                         $"{civ.Sites.Count} sites, {champions} champions, {civ.FolkCount(sim)} folk; pacts with you: {(pacts == CivPact.None ? "none" : Diplomacy.PactName(pacts))}");
            if (sim.Civs.Wars.Between(civ.Id, me) is { } war)
                s.AppendLine($"  - AT WAR with you ({(war.ByColony ? "you declared" : "they declared")}, {sim.Civs.Day - war.Since} days): their fallen {war.TheirFallen} champions + {war.TheirLevies} levies, yours {war.FoeFallen} + {war.FoeLevies}; " +
                             $"{war.Raids} bands sent, {war.Sacks} of their sites sacked, your heart sacked {war.Sacked}x, {war.SitesTaken} sites taken, {war.SitesRazed} razed, your heart taken {war.HeartsTaken}x; " +
                             $"aim {(war.Raze ? "raze" : "take")}; peace score {sim.Civs.Wars.PeaceScore(sim, civ, war)} (they agree above {Balance.CivHostile} after {Balance.WarMinDays} days)");
            foreach (var feud in sim.Civs.Wars.FeudsOf(civ.Id))
            {
                int side = feud.Side(civ.Id);
                s.AppendLine($"  - at war with {sim.Civs.All[feud.Other(civ.Id)].Name} for {sim.Civs.Day - feud.Since} days: {feud.Fallen[side]} champions, {feud.Levies[side]} levies lost; taken {feud.Taken[side]}, razed {feud.Razed[side]}");
            }
            foreach (var site in civ.Sites)
            {
                var heart = site.Heart(sim);
                string what = heart is { Type.Culture: { } kind } ? $"{kind.Room.NameIn(civ.Race)} {Culture.Numeral(heart.MonumentRank)}" : "no heart";
                string war2 = site.SiegeHold > 0 && site.SiegeBy == me ? $", BESIEGED by you {site.SiegeHold * 100 / Balance.TakeHoldTicks}%"
                    : site.Outpost ? $", holds {sim.Factions[site.TakenFrom].Name}'s heart"
                    : sim.Civs.Day - site.SackedDay < Balance.SackRest ? ", sacked lately"
                    : site.Levies.Count > 0 ? $", {site.Levies.Count} levies under arms" : "";
                s.AppendLine($"  - site #{site.Id} {site.Name} at {site.Center.X},{site.Center.Y},{site.Center.Z} ({Bearing(sim, site.Center)}): {what}, {site.Folk(sim)} folk, {site.Halls(sim).Count} halls, {site.Champions.Count} champions{war2}{(site.Stuck is { } st2 ? $"; stuck since day {site.StuckDay - sim.Civs.Settings.Days + 1}: {st2}" : "")}");
            }
        }
        var land = sim.Factions[me].Landing ?? new TilePos(sim.World.Width / 2, sim.World.Depth / 2, 0);
        foreach (var c in sim.Colonists.Where(c => c.Faction != me && !c.Dead && Math.Max(Math.Abs(c.Position.X - land.X), Math.Abs(c.Position.Y - land.Y)) <= 60))
            s.AppendLine($"- FOREIGNER near you: {c.Name} (#{c.Id}) of {sim.Civs.OfFaction(c.Faction)?.Name ?? sim.Factions[c.Faction].Name}{(c.IsFolk ? ", levy/folk" : "")}{(c.Drafted ? ", under arms" : "")}{(c.Downed ? ", DOWN" : "")} at {c.Position.X},{c.Position.Y},{c.Position.Z}: {c.Describe()}");
        var mine = sim.Colonists.Where(c => c.IsCaptive && c.Faction == me).ToList();
        foreach (var c in mine)
            s.AppendLine($"- CAPTIVE {c.Name} (#{c.Id}, of {sim.Civs.OfFaction(c.CaptiveFrom)?.Name ?? "?"}, {Catalog.EducationName(c.Education)}): {Colonist.FateName(c.Fate)}{(c.InPrison(sim) ? ", in prison" : "")} at {c.Position.X},{c.Position.Y},{c.Position.Z}: {c.Describe()} (`captive {c.Id} prisoner|labor|slave|release|free`)");
        foreach (var c in sim.Colonists.Where(c => c.IsCaptive && c.CaptiveFrom == me && c.Faction != me))
            s.AppendLine($"- BOUND by {sim.Civs.OfFaction(c.Faction)?.Name}: {c.Name} at {c.Position.X},{c.Position.Y},{c.Position.Z}: {c.Describe()} (a colonist beside them frees them, if none of their captors stands guard)");
        foreach (var h in sim.Civs.Wars.Captives.Where(h => h.Colony == me))
        {
            var holder = sim.Civs.Wars.HolderOf(sim, h);
            s.AppendLine($"- TAKEN: {h.Name} by {holder?.Name ?? "nobody now"}, {(h.Band >= 0 ? "on the road with their band" : sim.Civs.SiteById(h.Site) is { } st ? $"held at {st.Site.Name}" : "held")}; ransom {Wars.RansomOf(h)} marks (`ransom {h.Id}`)");
        }
        foreach (var ruin in sim.Civs.Ruins)
            s.AppendLine($"- Ruin {ruin.Name} at {ruin.Center.X},{ruin.Center.Y} ({Bearing(sim, ruin.Center)}), once of {sim.Civs.All[ruin.Civ].Name}, {(ruin.RazedBy == me ? "razed by you" : ruin.RazedBy >= 0 ? $"razed by {sim.Factions[ruin.RazedBy].Name}" : "abandoned")}");
        var deals = sim.Trades.All.Where(d => d.WithSite && d.Involves(me) && d.Open).ToList();
        foreach (var d in deals)
            s.AppendLine($"- Deal #{d.Id} with site #{d.Site}: {d.State}, {(d.Turn == me ? "YOUR turn (`accept`/`reject` " + d.Id + ")" : "their turn")}: {string.Join(", ", d.Lines.Select(l => $"{(l.From == me ? "you give" : "they give")} {l.Count} {l.Type.Id}"))}");
        foreach (var cv in sim.Civs.Caravans.All.Where(c => c.Colony == me))
            s.AppendLine($"- Caravan from site #{cv.Site}: {cv.Leg}, {Hours(sim, cv.Until)} h");
        return s.ToString();
    }

    /// <summary>The orders of the Peoples, Military and Trade windows; null when the order isn't one of them.</summary>
    public static string? Order(ColonySim sim, string[] a, Func<Command, string> run, Func<int, int, int> level)
    {
        int I(int i) => int.Parse(a[i]);
        int Civ(string s) => int.TryParse(s, out int n) ? n
            : sim.Civs.All.FirstOrDefault(c => c.Name.Contains(s, StringComparison.OrdinalIgnoreCase))?.Id ?? throw new ArgumentException($"no people called {s}");
        Colonist Who(string s) => sim.Colonists.FirstOrDefault(c => int.TryParse(s, out int id) ? c.Id == id : c.Name.Equals(s, StringComparison.OrdinalIgnoreCase))
                                  ?? throw new ArgumentException($"nobody called {s}");
        switch (a[0].ToLowerInvariant())
        {
            case "parley": // parley CIV trade|borders|endtrade|endborders|insult|war|peace
            {
                var act = a[2].ToLowerInvariant() switch
                {
                    "trade" => DiploAct.ProposeTrade, "borders" => DiploAct.ProposeBorders, "endtrade" => DiploAct.EndTrade,
                    "endborders" => DiploAct.EndBorders, "insult" => DiploAct.Insult, "war" => DiploAct.DeclareWar, "peace" => DiploAct.OfferPeace,
                    _ => throw new ArgumentException("parley CIV trade|borders|endtrade|endborders|insult|war|peace"),
                };
                return run(new Parley(Civ(a[1]), act));
            }
            case "envoy": return run(new AnswerEnvoy(I(1), a[2].ToLowerInvariant() is "yes" or "pay" or "agree"));
            case "waraim": return run(new SetWarAim(Civ(a[1]), a[2].ToLowerInvariant() == "raze"));
            case "captive":
                return run(new SetCaptive(Who(a[1]).Id, a[2].ToLowerInvariant() switch
                {
                    "prisoner" => CaptiveOrder.Prisoner, "labor" or "labour" => CaptiveOrder.Labor, "slave" => CaptiveOrder.Slave,
                    "release" => CaptiveOrder.Release, "free" => CaptiveOrder.Free,
                    _ => throw new ArgumentException("captive ID prisoner|labor|slave|release|free"),
                }));
            case "ransom": return run(new Ransom(I(1)));
            case "callevy": return run(new CallLevy(a.Length < 2 || a[1] != "off"));
            case "levy": return run(new SetLevy(new TilePos(I(1), I(2), level(I(1), I(2))), I(3)));
            case "draftone": return run(new SetDrafted(Who(a[1]).Id, a.Length < 3 || a[2] != "off"));
            case "depot": return run(new AddTradeDepot(new TilePos(I(1), I(2), level(I(1), I(2)) - 1), new TilePos(I(3), I(4), level(I(3), I(4)) - 1)));
            case "offer": // offer SITE give ITEM N ... get ITEM N ...: a deal with a site (only give: a gift)
            {
                var lines = new List<TradeTerm>();
                int from = 0;
                for (int i = 2; i < a.Length; i++)
                {
                    if (a[i] == "give") { from = 0; continue; }
                    if (a[i] == "get") { from = sim.Civs.SiteById(I(1)) is { } f ? f.Civ.Faction : -1; continue; }
                    lines.Add(new TradeTerm(from, a[i], int.Parse(a[++i])));
                }
                return run(new OfferToSite(I(1), new TradeTerms(lines)));
            }
            case "dev": return run(new SetDevMode(a.Length < 2 || a[1] != "off", a.Contains("instant")));
            case "spawn": return run(new DevSpawn(new TilePos(I(3), I(4), level(I(3), I(4))), a[1], I(2))); // spawn ITEM N X Y (dev mode)
            case "accept": return run(new AcceptTrade(I(1)));
            case "reject": return run(new RejectTrade(I(1)));
            default: return null;
        }
    }

    public const string Reference = """
        | `parley CIV trade|borders|endtrade|endborders|insult|war|peace` | treat with a people (CIV: its number or part of its name, as the Peoples section lists them) |
        | `envoy ID yes|no` | answer an envoy waiting at your colony (agree to its pact, pay its tribute, or refuse) |
        | `offer SITE give ITEM N ... get ITEM N ...` | offer a site a deal (only `give`: a gift); its caravan comes to your trade depot |
        | `accept ID`, `reject ID` | answer a site's counter-offer |
        | `depot X1 Y1 X2 Y2` | zone a trade depot (where caravans deliver) |
        | `waraim CIV take|raze` | what happens to a site of theirs whose heart you hold long enough |
        | `draftone NAME [off]` | draft (or stand down) one colonist |
        | `callevy on|off`, `levy X Y N` | call the levy of every hall (folk under arms), or set one hall's |
        | `captive ID prisoner|labor|slave|release|free` | a captive's fate (free: a slave who served 5 days joins the colony) |
        | `ransom ID` | pay a people the ransom for one of your colonists they hold |
        | `room prison X1 Y1 X2 Y2 [z=LEVEL]` | a prison for captives (beds brought like a home's) |
        | `dev [off] [instant]`, `spawn ITEM N X Y` | dev mode (builds at once, for free; instant: digs too) and spawning goods (dev mode only) |
        """;
}

static class CivWares
{
    /// <summary>What a site sells (stock, its asking price a unit) and what it pays for your goods: the Trade window as text.</summary>
    public static string Text(ColonySim sim, int siteId)
    {
        if (sim.Civs.SiteById(siteId) is not { } found) return $"no site #{siteId}";
        var (civ, site) = found;
        var s = new StringBuilder($"# {site.Name} of {civ.Name}\n");
        if (CivTrade.Refuses(sim, civ, 0) is { } no) s.AppendLine($"Won't trade: {no}");
        s.AppendLine("## It sells (stock, asks a unit)");
        foreach (var t in CivTrade.Wares(sim, civ, site))
            s.AppendLine($"- {t.Id}: {CivTrade.InStock(site, t)} in stock, {CivTrade.Ask(sim, civ, t, 0):0.#} marks");
        s.AppendLine("## It pays for yours (bid a unit; what you hold)");
        var stores = Colony.Core.Trade.Trades.Stores(sim, 0);
        for (int i = 0; i < stores.Length; i++)
        {
            var t = new Colony.Core.Items.ItemType((ushort)i);
            if (stores[i] <= 0 || !CivTrade.Tradable(t)) continue;
            s.AppendLine($"- {t.Id}: {CivTrade.Bid(sim, civ, site, t, 0):0.#} marks (you hold {stores[i]})");
        }
        return s.ToString();
    }
}
