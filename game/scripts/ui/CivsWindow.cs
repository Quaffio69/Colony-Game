using System;
using System.Linq;
using Colony.Core;
using Colony.Core.Civs;
using Colony.Core.Industry;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The peoples who share the world (Stats, beside the Chronicle): each computer-run civilization, its race, how it regards
/// you (its stance, the number in the tip), its folk, and its sites (name, its heart monument's kind and rank, folk,
/// halls, champions), each with a button to look at it and one to trade with it (the Trade window). Diplomacy is acted
/// from here: envoys waiting on your answer at the top, and per people its pacts with you and with other peoples, what
/// its opinion is made of, and buttons to propose or end a pact or send an insult (gifts go through the Trade window).
/// </summary>
public partial class CivsWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private string _shown = "";

    public CivsWindow(GameUi ui) : base("civs", "Peoples", "⌂", "info", "")
    {
        _ui = ui;
        MinCols = 52;
        Default = new WindowState { X = 4, Y = 4, W = 64, H = 26 };
    }
    public CivsWindow() : this(null!) { }

    protected override void Build() => _shown = "";

    public override void Tick()
    {
        var sim = _ui.Sim;
        string key = $"{sim.Civs.Version}|{sim.Civs.Diplomacy.Version}|{sim.Civs.Wars.Version}|{sim.Factions[_ui.Me].Folk.LeviesOut}|{sim.Factions[_ui.Me].Folk.LevyCalled}|{_ui.Me}|{sim.Factions[_ui.Me].Race}|{sim.Tick / 200}";
        if (key == _shown) return;
        _shown = key;
        Rebuild(sim);
    }

    private static Color RaceColor(int race)
    {
        uint c = Catalog.Race(race).Color;
        return new Color(((c >> 16) & 0xff) / 255f, ((c >> 8) & 0xff) / 255f, (c & 0xff) / 255f);
    }

    private static string Tone(CivStance s) => s switch
    {
        CivStance.Hostile => "Bad",
        CivStance.Wary => "Warn",
        CivStance.Friendly => "Good",
        _ => "Dim",
    };

    /// <summary>"120 tiles north-east" from your landing (or the map's middle).</summary>
    /// <summary>". A tunnel runs from its deepest hall to X" / ". A highway joins it to X", or nothing.</summary>
    private static string LinkTip(Civilization civ, CivSite site)
    {
        if (site.LinkedTo < 0) return "";
        string other = "";
        foreach (var s in civ.Sites) if (s.Id == site.LinkedTo) other = s.Name;
        if (other.Length == 0) return "";
        return site.Tunnel ? $". A tunnel runs from the halls under its heart to {other}'s" : $". A highway joins it to {other}";
    }

    private static string Bearing(ColonySim sim, int me, Colony.Core.World.TilePos to)
    {
        var from = sim.Factions[me].Landing ?? new Colony.Core.World.TilePos(sim.World.Width / 2, sim.World.Depth / 2, 0);
        int dx = to.X - from.X, dy = to.Y - from.Y;
        int dist = (int)MathF.Round(MathF.Sqrt(dx * dx + dy * dy));
        if (dist < 4) return "here";
        // +y is north (as the map is drawn).
        string[] names = ["east", "north-east", "north", "north-west", "west", "south-west", "south", "south-east"];
        int octant = ((int)MathF.Round(MathF.Atan2(dy, dx) / (MathF.PI / 4)) + 8) % 8;
        return $"{dist} tiles {names[octant]}";
    }

    private void Rebuild(ColonySim sim)
    {
        G.Clear(Content);
        if (!sim.Civs.Any)
        {
            Content.AddChild(G.Para("No other peoples share this world. Start a New colony with neighbours (Neighbours: Peoples) to meet them.", "Dim"));
            return;
        }
        int me = _ui.Me;
        Content.AddChild(G.Para($"{G.Plural(sim.Civs.All.Count, "people", "peoples")} share the world ({sim.Civs.Settings.Difficulty.ToString().ToLowerInvariant()}): civilizations led by champions, of many sites grown round a {Catalog.Race(sim.Factions[me].Race).Monument.ToLowerInvariant()}, and wild folk in lone sites. Their culture presses on yours where their spheres reach; trade with any site that doesn't hate you, give gifts, make pacts.", "Dim"));
        Bands(sim, me);
        Levy(sim, me);
        Envoys(sim, me);
        foreach (var civ in sim.Civs.All)
        {
            var race = Catalog.Race(civ.Race);
            var stance = civ.Stance(sim, me);
            int opinion = civ.Opinion(sim, me);
            // Each people in a frame: what it is on the top edge, its stance by it, the frame in the stance's colour (GLYPH_UI.md 4b).
            var box = G.Frame(Content, civ.Gone ? "Gone" : civ.Wild ? "Wild folk" : "Civilization", civ.Gone ? "faint" : Tone(stance).ToLowerInvariant() is "dim" ? "accent" : Tone(stance).ToLowerInvariant());
            var head = new HBoxContainer();
            head.AddChild(new GlyphBanner(sim.Factions[civ.Faction].Banner, civ.Race, 2, 1, $"The banner of {civ.Name}\n{Colony.Core.Lore.Heraldry.Blazon(sim.Factions[civ.Faction].Banner, civ.Race)}"));
            head.AddChild(G.Text(" " + civ.Name, civ.Gone ? "Dim" : "Hi", bold: true, expand: true));
            if (civ.Gone)
            {
                box.AddChild(head);
                box.AddChild(G.Para($"No more: every site they founded has fallen. {civ.People.About}", "Faint"));
                continue;
            }
            var stanceLabel = G.Text($"{Civilization.StanceName(stance)} {opinion:+0;−0;0}", Tone(stance), bold: true);
            stanceLabel.MouseFilter = Control.MouseFilterEnum.Pass;
            stanceLabel.WithTip(OpinionTip(sim, civ, me));
            head.AddChild(stanceLabel);
            box.AddChild(head);
            Diplomacy(sim, civ, me, stance, box);
            int folk = civ.FolkCount(sim);
            int champions = civ.Sites.Sum(s => s.Champions.Count);
            box.AddChild(G.Para(civ.Wild
                ? $"Wild {race.FolkPlural.ToLowerInvariant()} with nobody to lead them: {G.Plural(civ.Sites.Count, "lone site", "lone sites")}, {folk} in all. {civ.People.About}"
                : $"{race.Colonists} leading their {race.FolkPlural.ToLowerInvariant()}: {G.Plural(champions, "champion", "champions")}, {G.Plural(civ.Sites.Count, "site", "sites")}, {folk} {race.FolkPlural.ToLowerInvariant()}. " +
                  $"Pride {Lean(civ.Pride)}, spreading {Lean(civ.Expansion)}, open to others {Lean(civ.Openness)}.", "Dim"));
            foreach (var feud in sim.Civs.Wars.FeudsOf(civ.Id))
            {
                var foe = sim.Civs.All[feud.Other(civ.Id)];
                int s = feud.Side(civ.Id), o = 1 - s, days = sim.Civs.Day - feud.Since;
                string won = (feud.Taken[s] > 0 ? $", {G.Plural(feud.Taken[s], "site", "sites")} taken" : "") + (feud.Razed[s] > 0 ? $", {feud.Razed[s]} razed" : "") +
                             (feud.Taken[o] + feud.Razed[o] > 0 ? $", {feud.Taken[o] + feud.Razed[o]} lost" : "");
                var line = G.Text($"  At war with {foe.Name} ({(feud.A == civ.Id ? "they declared it" : "declared on them")}, {G.Plural(days, "day", "days")}): " +
                                  $"{feud.Fallen[s]} champions and {feud.Levies[s]} levies fallen, {feud.Fallen[o]} and {feud.Levies[o]} of theirs{won}.", "Warn", expand: true);
                line.MouseFilter = Control.MouseFilterEnum.Pass;
                line.WithTip($"Their war bands march on each other's nearest sites; a site whose heart is held half a day changes hands (a people's last site only yields). " +
                             $"Peace when one side is worn down (now {Signed(sim.Civs.Wars.FeudScore(sim, feud, civ.Id))}; it sues at {Signed(Balance.WarSuesAt)}).");
                box.AddChild(line);
            }
            foreach (var site in civ.Sites)
            {
                var heart = site.Heart(sim);
                string what = heart is { Type.Culture: { } kind }
                    ? $"{kind.Room.NameIn(civ.Race)} {Culture.Numeral(heart.MonumentRank)}"
                    : "ruins";
                var row = new HBoxContainer();
                row.AddChild(G.Text("  ", "Dim"));
                row.AddChild(new GlyphChip("♦", RaceColor(civ.Race)));
                row.AddChild(G.Text($" {site.Name}", "Text", bold: true, cols: 18));
                row.AddChild(G.Text(what, "Accent", cols: 18));
                string war = site.SiegeHold > 0 && site.SiegeBy == me ? $", besieged: {site.SiegeHold * 100 / Balance.TakeHoldTicks}% of the way to taking it"
                    : site.Outpost ? $", {(site.TakenFrom == me ? "your" : $"{sim.Factions[site.TakenFrom].Name}'s")} heart, held by them"
                    : sim.Civs.Day - site.SackedDay < Balance.SackRest ? ", sacked lately"
                    : site.Levies.Count > 0 ? $", {G.Plural(site.Levies.Count, "levy", "levies")} under arms" : "";
                var info = G.Text((site.Outpost ? "" : $"{site.Folk(sim)} folk, {G.Plural(site.Halls(sim).Count, "hall", "halls")}") +
                                  (site.Champions.Count > 0 ? $"{(site.Outpost ? "" : ", ")}{G.Plural(site.Champions.Count, "champion", "champions")}" : "") + war,
                    war.Length > 0 ? "Warn" : "Dim", expand: true);
                if (sim.Civs.Wars.Between(civ.Id, me) is not null)
                {
                    info.MouseFilter = Control.MouseFilterEnum.Pass;
                    info.WithTip(site.Outpost
                        ? $"To take it back, stand in it with none of their fighters within {Balance.SiegeNear} tiles for {Balance.TakeHoldTicks * 24 / Balance.Day} hours. Peace gives it back too."
                        : $"Stand in its heart with none of its fighters within {Balance.SiegeNear} tiles: held {Balance.SiegeHoldTicks * 24 / Balance.Day} hours, it is sacked (half its goods left strewn there for the taking); " +
                          $"held {Balance.TakeHoldTicks * 24 / Balance.Day} hours, it is yours, its halls and the folk who stay with it. Each wearies its people of the war. Its levy turns out when your fighters come near.");
                }
                row.AddChild(info);
                var at = site.Center;
                int siteId = site.Id;
                string? refuses = CivTrade.Refuses(sim, civ, me);
                var tradeButton = G.Button(" Trade ", () => (_ui.Window("trade") as TradeWindow)?.TradeWith(siteId),
                    refuses ?? $"Trade with {site.Name}: its wares, its prices, a caravan to your depot");
                tradeButton.Disabled = refuses != null;
                row.AddChild(tradeButton);
                row.AddChild(G.Button(" Look ", () => _ui.Alerts?.GoTo(-1, at), $"{site.Name}: {Bearing(sim, me, at)} of your landing. Founded on day {site.FoundedDay - sim.Civs.Settings.Days + 1} " +
                                                                              "(days before you landed count back from 1)" + LinkTip(civ, site)));
                box.AddChild(row);
            }
        }
        Captives(sim, me);
        Ruins(sim, me);
    }

    /// <summary>Captives: yours (how many of each people, by fate) and those of your colonists the peoples hold (ransom).</summary>
    private void Captives(ColonySim sim, int me)
    {
        var mine = sim.Colonists.Where(c => c.IsCaptive && c.Faction == me).ToList();
        var held = sim.Civs.Wars.Captives.Where(h => h.Colony == me).ToList();
        if (mine.Count == 0 && held.Count == 0) return;
        Content.AddChild(G.Gap(0.5f));
        Content.AddChild(new GlyphSection("Captives"));
        foreach (var g in mine.GroupBy(c => c.CaptiveFrom).OrderBy(g => g.Key))
        {
            string from = sim.Civs.OfFaction(g.Key)?.Name ?? ((uint)g.Key < (uint)sim.Factions.Count ? sim.Factions[g.Key].Name : "nobody now");
            var row = new HBoxContainer();
            row.AddChild(G.Text("  ", "Dim"));
            row.AddChild(new GlyphChip("☺", new Color(0.72f, 0.7f, 0.62f)));
            string fates = string.Join(", ", g.GroupBy(c => c.Fate).OrderBy(f => f.Key).Select(f => $"{f.Count()} {Colony.Core.Agents.Colonist.FateName(f.Key).ToLowerInvariant()}{(f.Count() == 1 ? "" : "s")}"));
            row.AddChild(G.Text($" Of {from}: {fates}", "Text", expand: true));
            var first = g.OrderBy(c => c.Id).First();
            row.AddChild(G.Button(" Look ", () => { _ui.Main.FocusOn(first.Position); _ui.Main.Selection.Select(new PickColonist(first)); }, "Find one of them (click a captive for its fate: prisoner, labour, slave, let go)"));
            Content.AddChild(row);
        }
        foreach (var h in held)
        {
            var civ = sim.Civs.Wars.HolderOf(sim, h);
            var row = new HBoxContainer();
            row.AddChild(G.Text("  ", "Dim"));
            row.AddChild(new GlyphChip("☺", GlyphTheme.Tok("bad")));
            string where = h.Band >= 0 ? "on the road with their war band" : sim.Civs.SiteById(h.Site) is { } s ? $"held at {s.Site.Name}" : "held";
            row.AddChild(G.Text($" {h.Name}, taken by {civ?.Name ?? "nobody now"}: {where}", "Warn", expand: true));
            int id = h.Id;
            var b = G.Button($" Ransom · {Colony.Core.Civs.Wars.RansomOf(h)} marks ", () => _ui.Tool.Issue(new Colony.Core.Commands.Ransom(id)),
                h.Band >= 0 ? "They can be ransomed once the band is home" : "Pay their captors in goods from your stores (the most worth first), and they come home. Peace, or taking the site that holds them, also frees them");
            b.Disabled = h.Band >= 0 || civ is null;
            row.AddChild(b);
            Content.AddChild(row);
        }
        Content.AddChild(G.Para("Your colonists bind struck-down foes (workers go up to " + Balance.CaptureReach + " tiles, drafted ones " + Balance.CaptureReachDrafted + "). Raiders left lying when their band falls back are yours too. Captives are held in a prison: build one (Build, Homes).", "Faint"));
    }

    /// <summary>Sites razed or abandoned: where they stood, whose they were and how they fell.</summary>
    private void Ruins(ColonySim sim, int me)
    {
        if (sim.Civs.Ruins.Count == 0) return;
        Content.AddChild(G.Gap(0.5f));
        Content.AddChild(new GlyphSection("Ruins"));
        foreach (var ruin in sim.Civs.Ruins)
        {
            var civ = sim.Civs.All[ruin.Civ];
            var row = new HBoxContainer();
            row.AddChild(G.Text("  ", "Dim"));
            row.AddChild(new GlyphChip("¤", new Color(0.55f, 0.5f, 0.45f)));
            row.AddChild(G.Text($" {ruin.Name}", "Dim", bold: true, cols: 18));
            int day = ruin.Day - sim.Civs.Settings.Days + 1;
            string how = ruin.RazedBy == me ? "razed by you" : ruin.RazedBy >= 0 ? $"razed by {sim.Factions[ruin.RazedBy].Name}" : "abandoned";
            row.AddChild(G.Text($"once of {civ.Name}; {how} {(day >= 1 ? $"on day {day}" : "before you landed")}", "Faint", expand: true));
            var at = ruin.Center;
            row.AddChild(G.Button(" Look ", () => _ui.Alerts?.GoTo(-1, at), $"{ruin.Name}: {Bearing(sim, me, at)} of your landing. What stands of it, and whatever goods were left there, is anyone's"));
            Content.AddChild(row);
        }
    }

    private static string Lean(float v) => v switch { < 0.33f => "low", < 0.66f => "middling", _ => "high" };

    private static string Signed(int v) => v.ToString("+0;−0;0");

    /// <summary>What a people's opinion of you is made of.</summary>
    private static string OpinionTip(ColonySim sim, Civilization civ, int me)
    {
        int attitude = civ.People.Attitude(sim.Factions[me].Race);
        return $"How {civ.Name} regards you: {Signed(civ.Opinion(sim, me))} (from −100 to +100; hostile at {Balance.CivHostile}, wary below {Balance.CivWary}, friendly from {Signed(Balance.CivFriendly)}).\n" +
               $"  Their people's feeling for {Catalog.Race(sim.Factions[me].Race).Colonists.ToLowerInvariant()}: {Signed(attitude)}\n" +
               $"  Their own temper: {Signed(civ.Temper)}\n" +
               $"  Friction where your cultures meet: {Signed(civ.GrudgeOf(me))}\n" +
               $"  What you have done by them (gifts, trade, pacts, insults, tribute): {Signed(civ.RegardOf(me))}\n" +
               $"  Your ways and theirs (shared, opposed: the Chronicle's Ways): {Signed(sim.Ways.Warmth(civ, me))}";
    }

    /// <summary>War bands against your colony: on the way (hours off), raiding now, falling back.</summary>
    private void Bands(ColonySim sim, int me)
    {
        var mine = sim.Civs.Wars.Bands.Where(b => b.Colony == me && b.Leg != BandLeg.Returning).ToList();
        if (mine.Count == 0) return;
        Content.AddChild(new GlyphSection("War bands"));
        foreach (var b in mine)
        {
            var civ = sim.Civs.All[b.Civ];
            var row = new HBoxContainer();
            row.AddChild(new GlyphChip("‼", RaceColor(civ.Race)));
            int hours = (int)MathF.Ceiling(Math.Max(0, b.Until - sim.Tick) * 24f / Balance.Day);
            int levies = b.Members.Count(m => m.Levy);
            string champions = G.Plural(b.Members.Count - levies, "champion", "champions") + (levies > 0 ? $" and {G.Plural(levies, "levy", "levies")}" : "");
            string host = b.Siege ? "A host" : "A war band";
            row.AddChild(G.Text(b.Leg switch
            {
                BandLeg.Marching => $" {host} of {civ.Name} ({champions}) marches on you: here in about {hours} h",
                BandLeg.Raiding when b.Siege => $" {champions} of {civ.Name} lay siege to your heart" +
                    (b.Hold > 0 ? $": held {b.Hold * 100 / Balance.TakeHoldTicks}% of the way to taking it{(b.Sacked ? " (sacked)" : $", sacked at {Balance.SiegeHoldTicks * 100 / Balance.TakeHoldTicks}%")}" : ""),
                BandLeg.Raiding => $" {champions} of {civ.Name} are raiding your colony",
                _ => $" The raiders of {civ.Name} fall back",
            }, b.Leg == BandLeg.Raiding ? "Bad" : "Warn", expand: true));
            if (b.Leg != BandLeg.Marching)
            {
                var at = b.Entry;
                row.AddChild(G.Button(" Look ", () => _ui.Alerts?.GoTo(-1, at), "Where they came onto the map"));
            }
            Content.AddChild(row);
        }
        Content.AddChild(G.Para($"Draft your colonists and call the levy (they fetch the best arms and armour lying about) to meet them; those who aren't drafted run from them. A band falls back when half of it is down, when it has carried off enough, or after half a day. A host makes for your {Catalog.Race(sim.Factions[me].Race).Monument.ToLowerInvariant()} at the heart of your colony: held unopposed (none of your fighters within {Balance.SiegeNear} tiles) for {Balance.SiegeHoldTicks * 24 / Balance.Day} hours, it is sacked.", "Faint"));
    }

    /// <summary>The colony's levy: folk of its halls under arms, called or stood down all at once (hall by hall in a hall's window).</summary>
    private void Levy(ColonySim sim, int me)
    {
        var folk = sim.Factions[me].Folk;
        bool atWar = sim.Civs.Wars.All.Any(w => w.Foe == me);
        if (!atWar && !folk.LevyCalled) return;
        Content.AddChild(new GlyphSection("Levy"));
        var row = new HBoxContainer();
        if (folk.Districts.Count == 0)
        {
            row.AddChild(G.Text("  No halls: the levy is raised from the folk of the halls.", "Faint", expand: true));
            Content.AddChild(row);
            return;
        }
        row.AddChild(G.Text(folk.LevyCalled ? $"  {G.Plural(folk.LeviesOut, "levy", "levies")} under arms" : "  The levy isn't called", folk.LevyCalled ? "Warn" : "Dim", expand: true));
        if (folk.LevyCalled)
            row.AddChild(G.Button(" Stand down ", () => _ui.Tool.Issue(new Colony.Core.Commands.CallLevy(false)), "Send the levy home: they leave their gear where they stand for the haulers"));
        row.AddChild(G.Button(folk.LevyCalled ? " Call all " : " Call the levy ", () => _ui.Tool.Issue(new Colony.Core.Commands.CallLevy(true)),
            $"Every hall raises one levy in {Balance.FolkPerLevy} of its folk: under arms, they fetch what arms and armour lie in your stores and muster at their halls; draft them (G, or Military) to move with the squad, or send them scouting (Military). Frail beside a colonist ({Balance.LevyHealth} health, softer blows) and {Balance.LevyDeathChance:P0} likely to die when struck down: each who dies is a folk lost to its hall", folk.LevyCalled ? "" : "Primary"));
        Content.AddChild(row);
    }

    /// <summary>Envoys at your colony waiting on an answer, and those on the way.</summary>
    private void Envoys(ColonySim sim, int me)
    {
        var mine = sim.Civs.Diplomacy.Envoys.Where(e => e.Colony == me && e.Leg != EnvoyLeg.Going).ToList();
        if (mine.Count == 0) return;
        Content.AddChild(new GlyphSection("Envoys"));
        foreach (var e in mine)
        {
            var civ = sim.Civs.All[e.Civ];
            var row = new HBoxContainer();
            row.AddChild(new GlyphChip("☼", RaceColor(civ.Race)));
            int hours = (int)MathF.Ceiling(Math.Max(0, e.Until - sim.Tick) * 24f / Balance.Day);
            if (e.Leg == EnvoyLeg.Coming)
            {
                row.AddChild(G.Text($" An envoy of {civ.Name} is on the way (about {hours} h)", "Dim", expand: true));
                Content.AddChild(row);
                continue;
            }
            row.AddChild(G.Text($" {civ.Name}'s envoy {e.Purpose}", "Hi", expand: true));
            row.AddChild(G.Text($"{hours} h ", "Faint"));
            if (e.Here)
            {
                int person = e.Person;
                var spot = e.To;
                row.AddChild(G.Button(" Find ", () => _ui.Alerts?.GoTo(person, spot, inspect: true), $"Go to {(e.Name.Length > 0 ? e.Name : "the envoy")}: they wait about your heart"));
            }
            if (e.Aim == EnvoyAim.Gift) // nothing to answer: it leaves its gift at your depot and goes
            {
                Content.AddChild(row);
                continue;
            }
            int id = e.Id;
            string yes = e.Aim == EnvoyAim.Tribute ? " Pay " : " Agree ";
            string yesTip = e.Aim switch
            {
                EnvoyAim.Tribute => $"Pay {e.GoodsText} from your stores: they are appeased (regard {Signed(Balance.DiploPaidTribute)}, their grudge halved)",
                EnvoyAim.TradePact => "A trade pact: better prices both ways at all their sites, and their regard for you rests higher",
                _ => "A border pact: neither culture presses on the other's (no friction, no folk drawn across)",
            };
            row.AddChild(G.Button(yes, () => _ui.Tool.Issue(new Colony.Core.Commands.AnswerEnvoy(id, true)), yesTip, "Primary"));
            if (e.Aim == EnvoyAim.Tribute && !sim.Council.HaggledWith(me, id)) // the Envoy's duty (the council)
            {
                string? locked = sim.Council.Locked(sim, me, Colony.Core.Lore.Seat.Envoy);
                var haggle = G.Button(" Haggle ", () => _ui.Tool.Issue(new Colony.Core.Commands.HaggleTribute(id)),
                    locked ?? $"Your {Colony.Core.Lore.Council.Def(Colony.Core.Lore.Seat.Envoy).NameIn(sim.Factions[me].Race)} bargains the tribute down, once: " +
                    $"won, it falls by up to {Balance.HaggleCutMax * 100:0}%; lost, they take it ill (regard {Signed(-Balance.DiploHaggleFail)})");
                haggle.Disabled = locked != null;
                row.AddChild(haggle);
            }
            row.AddChild(G.Button(" Refuse ", () => _ui.Tool.Issue(new Colony.Core.Commands.AnswerEnvoy(id, false)),
                e.Aim == EnvoyAim.Tribute ? $"Send them away unpaid: they will remember it (regard {Signed(-Balance.DiploRefuseTribute)})" : $"Turn it down (regard {Signed(-Balance.DiploRefusePact)})"));
            Content.AddChild(row);
        }
    }

    /// <summary>A people's pacts (with you and other peoples) and what you can do toward it.</summary>
    private void Diplomacy(ColonySim sim, Civilization civ, int me, CivStance stance, Node into)
    {
        var pacts = civ.Pacts(me);
        var others = sim.Civs.All.Where(o => o != civ && civ.Pacts(o.Faction) != CivPact.None)
            .Select(o => $"{Colony.Core.Civs.Diplomacy.PactName(civ.Pacts(o.Faction))} with {o.Name}").ToList();
        int id = civ.Id;
        HBoxContainer row;
        void Act(string label, DiploAct act, string tip, bool disabled = false)
        {
            var b = G.Button(label, () => _ui.Tool.Issue(new Colony.Core.Commands.Parley(id, act)), tip);
            b.Disabled = disabled;
            row.AddChild(b);
        }
        if (sim.Civs.Wars.Between(civ.Id, me) is { } war)
        {
            int days = sim.Civs.Day - war.Since, score = sim.Civs.Wars.PeaceScore(sim, civ, war);
            row = new HBoxContainer();
            row.AddChild(G.Text($"  At war ({(war.ByColony ? "you declared it" : "they declared it")}, {G.Plural(days, "day", "days")}): " +
                                $"{G.Plural(war.TheirFallen, "champion", "champions")} and {G.Plural(war.TheirLevies, "levy", "levies")} of theirs fallen, {war.FoeFallen} and {war.FoeLevies} of yours; " +
                                $"{G.Plural(war.Raids, "war band", "war bands")} sent" + (war.Sacks > 0 ? $"; {G.Plural(war.Sacks, "site", "sites")} of theirs sacked" : "") +
                                (war.Sacked > 0 ? $"; your heart sacked {G.Plural(war.Sacked, "time", "times")}" : "") +
                                (war.SitesTaken > 0 ? $"; {G.Plural(war.SitesTaken, "site", "sites")} of theirs taken" : "") +
                                (war.SitesRazed > 0 ? $"; {G.Plural(war.SitesRazed, "site", "sites")} of theirs razed" : "") +
                                (war.HeartsTaken > 0 ? $"; your heart taken {G.Plural(war.HeartsTaken, "time", "times")}" : "") + ".", "Bad", bold: true, expand: true));
            Act(" Offer peace ", DiploAct.OfferPeace,
                $"Offer them peace. They talk of it after {Balance.WarMinDays} days, and agree once no longer bent on war: their opinion and weariness " +
                $"(each champion of theirs fallen {Signed(Balance.WarWeariness)}, each levy {Signed(Balance.WarLevyWeariness)}, each site sacked {Signed(Balance.WarSackWeariness)}, taken or razed {Signed(Balance.WarTakeWeariness)}, each day {Balance.WarDayWeariness:0.#}), less their zeal while winning (each of yours fallen or carried off {Signed(-Balance.WarVictoryZeal)}, your heart sacked {Signed(-Balance.WarSackZeal)}), above {Balance.CivHostile} (now {Signed(score)}). " +
                $"They sue for peace themselves at {Signed(Balance.WarSuesAt)}.", days < Balance.WarMinDays);
            bool raze = war.Raze;
            row.AddChild(G.Button(raze ? " Raze sites " : " Take sites ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetWarAim(id, !raze)),
                raze ? "Sites of theirs whose heart you hold long enough will be razed: thrown down to ruins, their folk scattered, their goods left lying. Click to take them instead"
                     : "Sites of theirs whose heart you hold long enough will be yours: their halls, monuments, workshops and fields, with the folk who stay. Click to raze them instead"));
            into.AddChild(row);
            return;
        }
        string line = pacts == CivPact.None ? "No pacts with you." : $"With you: a {Colony.Core.Civs.Diplomacy.PactName(pacts)}.";
        if (others.Count > 0) line += $" Among the peoples: {string.Join("; ", others)}.";
        row = new HBoxContainer();
        row.AddChild(G.Text("  " + line, pacts == CivPact.None ? "Faint" : "Good", expand: true));
        if ((pacts & CivPact.Trade) == 0)
            Act(" Trade pact ", DiploAct.ProposeTrade, $"Propose a trade pact: better prices both ways at all their sites. They agree if friendly (opinion {Signed(Balance.CivFriendly)} or more)");
        else
            Act(" End trade ", DiploAct.EndTrade, $"End the trade pact: they take it ill (regard {Signed(-Balance.DiploBreak)})");
        if ((pacts & CivPact.Borders) == 0)
            Act(" Border pact ", DiploAct.ProposeBorders, $"Propose a border pact: neither culture presses on the other's (no friction where they meet, no folk drawn across). They agree unless wary of you (opinion {Signed(Balance.CivWary)} or more)");
        else
            Act(" End borders ", DiploAct.EndBorders, $"End the border pact: they take it ill (regard {Signed(-Balance.DiploBreak)})");
        Act(" Insult ", DiploAct.Insult, $"Send them an insult (regard {Signed(-Balance.DiploInsult)}): pacts end if they turn wary. To warm them instead, trade, or give a gift from the Trade window");
        if (!civ.Wild)
            Act(" War ", DiploAct.DeclareWar, $"Declare war on {civ.Name} (regard {Signed(-Balance.DiploWar)}): pacts and trade end, your drafted colonists and their champions fight on sight, and they send war bands against you until peace is made");
        into.AddChild(row);
    }
}
