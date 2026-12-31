using System;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Lore;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The council (Manage; docs/design/culture.md, The Council, Courts, Nobility), in four pages under a strip of the colony's
/// numbers: <b>Seats</b> (grouped by the stage of growth they open at: the founding, a growing colony, a great one; each an
/// ASCII throne with the flair of its field, the holder's face in it, the seat's skills, gift, court and duty, and its petition;
/// seats not open yet drawn faint with what they wait for), <b>Nobility</b> (the pyramid, then a frame per tier from the top
/// down: each title's holder, court, sphere and gifts, and Promote where the tier beneath can bear it), <b>Courts</b> (each
/// court's role, furnishing, treasure and its grandeur part by part against what its role needs) and <b>Duties</b> (the
/// ledger, the militia, commissions, the call to arms). Appoint, Ennoble and Give pop up the <see cref="AppointWindow"/>.
/// </summary>
public partial class CouncilWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private long _key = long.MinValue;
    private int _page;
    public override int PageCount => 4;
    /// <summary>The page shown: 0 seats, 1 nobility, 2 courts, 3 duties (dev: <c>--council-page=N</c>).</summary>
    public override int Page { get => _page; set { _page = Math.Clamp(value, 0, 3); _key = long.MinValue; } }
    /// <summary>The seat whose duty alone is shown on the Duties page (-1: every duty).</summary>
    private int _duty = -1;
    /// <summary>Opens a seat's duty (dev: <c>--council-duty=N</c>).</summary>
    public int Duty { get => _duty; set { _duty = value; _page = 3; _key = long.MinValue; } }
    /// <summary>Pops up the candidates for a seat (dev: <c>--council-choose=N</c>).</summary>
    public int Choosing { get => -1; set { if (value >= 0) Appoint(Role.Of((Seat)value)); } }

    private static readonly string[] Pages = ["Seats", "Nobility", "Courts", "Duties"];
    private static readonly string[] PageHues = ["accent", GlyphStyle.Kin, GlyphStyle.Lore, GlyphStyle.Craft];

    public CouncilWindow(GameUi ui) : base("council", "Council", "Ω", "warn", "")
    {
        _ui = ui;
        MinCols = 40;
        Default = new WindowState { X = 3, Y = 3, W = 150, H = 44 };
    }
    public CouncilWindow() : this(null!) { }

    protected override void Build() => _key = long.MinValue;

    public override void Tick()
    {
        var sim = _ui.Sim;
        int me = Math.Clamp(_ui.Me, 0, sim.Factions.Count - 1);
        long key = sim.Council.Version * 31L + sim.Colonists.Count * 1009L + (sim.Tick / Balance.Day) * 131071L + me * 7 + sim.Factions[me].Race * 3
                   + sim.Works.All.Count * 8191L + sim.Ways.Version * 127L + sim.Civs.Diplomacy.Version * 65537L + _duty * 2147483647L + _page * 1_000_003L
                   + sim.Nobility.Version * 524287L + sim.Courts.Version * 39916801L;
        if (key == _key) return;
        _key = key;
        Rebuild(sim, me);
    }

    private void Refresh() => Callable.From(() => _key = long.MinValue).CallDeferred(); // a click that rebuilds its own window defers the rebuild

    private void Appoint(Role role)
    {
        if (_ui?.Window("appoint") is not AppointWindow w) return;
        w.ForRole(role);
        _ui.OpenWindow("appoint");
    }

    private void GiveCourt(int room)
    {
        if (_ui.Window("appoint") is not AppointWindow w) return;
        w.ForCourt(room);
        _ui.OpenWindow("appoint");
    }

    private void Rebuild(ColonySim sim, int me)
    {
        G.Clear(Content);
        var f = sim.Factions[me];
        int race = f.Race;
        if (f.IsCiv) { Content.AddChild(G.Para("A people's champions keep no council you can see.")); return; }
        int champions = Nobility.Champions(sim, me);
        int held = Enumerable.Range(0, Council.SeatCount).Count(i => sim.Council.Holder(me, (Seat)i) >= 0);
        int open = Enumerable.Range(0, Council.SeatCount).Count(i => sim.Council.Closed(sim, me, (Seat)i) == null);
        var titles = sim.Nobility.Of(me).ToList();
        int courts = sim.Courts.Of(sim, me).Count();
        Content.AddChild(new GlyphSection($"The council of {f.Name}"));
        Content.AddChild(new GlyphStats(
            (champions.ToString(), "CHAMPIONS", "hi", "Grown, free champions: seats open and titles come as they grow"),
            (f.Folk.Total.ToString(), "FOLK", "hi", "Folk in the halls: some seats open by them, and they add titles"),
            ($"{held}/{open}", "SEATS HELD", held < open ? "warn" : "good", $"{held} seats held of {open} open ({Council.SeatCount} in all)"),
            ($"{titles.Count(t => t.Held)}/{titles.Count}", "TITLES", titles.Any(t => !t.Held) ? "warn" : GlyphStyle.Kin, "Noble titles held, of those the colony has room for"),
            (courts.ToString(), "COURTS", courts == 0 ? "bad" : GlyphStyle.Lore, "Rooms zoned as courts: give each to a seat or a title")));
        Content.AddChild(G.Gap(0.3f));
        var tabs = new GlyphSegmented(Pages, _page, i => { _page = i; Refresh(); })
        {
            Hues = PageHues,
            Tips = ["The council's seats, by the stage of growth they open at", "Noble titles: the pyramid", "The courts and their grandeur", "What the held seats unlock"],
            CustomMinimumSize = new Vector2(48 * GlyphTheme.Cw, GlyphTheme.Ch),
        };
        Content.AddChild(tabs);
        Content.AddChild(G.Gap(0.4f));
        switch (_page)
        {
            case 1: NobilityPage(sim, me, race); break;
            case 2: CourtsPage(sim, me, race); break;
            case 3: DutiesPage(sim, me, race); break;
            default: SeatsPage(sim, me, race); break;
        }
    }

    // ---- Seats --------------------------------------------------------------------------------------------------------

    private static readonly string[] StageNames = ["Founding seats", "Seats of a growing colony", "Seats of a great colony"];
    private static readonly string[] StageHues = ["accent", "good", "legend"];
    private static readonly string[] StageAbout =
    [
        "Open from the first day: someone must keep the stores and the walls.",
        "Open once the colony has grown a little: more champions, folk in the halls.",
        "Open only to a colony of hundreds of champions and thousands of folk.",
    ];

    private void SeatsPage(ColonySim sim, int me, int race)
    {
        Content.AddChild(new GlyphCallout("Ω", "Seat your champions by hand: each seat gives a gift while held, and a duty only then. A seat is held fully only from a court of its own " +
            $"(grandeur {Balance.CourtSeatGrandeur}+; without one at {Balance.CourtlessSeat:P0}, its duty locked). When a councillor dies the seat stands empty, its court waiting, " +
            $"until you seat another. {Balance.PetitionDelayDays} days after taking a seat its holder petitions once in their life; grant it and they hold any seat {Balance.PetitionBoost:0}× as well.", "dim"));
        for (int stage = 0; stage < 3; stage++)
        {
            var seats = Enumerable.Range(0, Council.SeatCount).Select(i => (Seat)i).Where(s => Council.Stage(s) == stage).ToList();
            Content.AddChild(G.Gap(0.4f));
            Content.AddChild(new GlyphSection($"{StageNames[stage]} · {seats.Count(s => sim.Council.Holder(me, s) >= 0)}/{seats.Count} held", StageHues[stage]));
            Content.AddChild(G.Para(StageAbout[stage], "Faint"));
            var flow = new HFlowContainer();
            flow.AddThemeConstantOverride("h_separation", (int)(GlyphTheme.Cw * 2));
            flow.AddThemeConstantOverride("v_separation", (int)(GlyphTheme.Ch * 0.6f));
            foreach (var s in seats) flow.AddChild(SeatCard(sim, me, race, s));
            Content.AddChild(flow);
        }
    }

    private Control SeatCard(ColonySim sim, int me, int race, Seat seat)
    {
        var def = Council.Def(seat);
        var holder = sim.Council.HolderOf(sim, me, seat);
        string? closed = sim.Council.Closed(sim, me, seat);
        float strength = sim.Council.Strength(me, seat);
        var card = new VBoxContainer { CustomMinimumSize = new Vector2(CouncilSeatArt.W * GlyphTheme.Cw, 0) };
        card.AddThemeConstantOverride("separation", 0);
        card.AddChild(G.Text(def.NameIn(race).ToUpperInvariant(), closed != null ? "Faint" : CouncilSeatArt.Tone(seat), bold: true, align: HorizontalAlignment.Center, expand: true));
        card.AddChild(G.Text(def.Field, "Faint", align: HorizontalAlignment.Center, expand: true));
        var art = new CouncilSeatArt(seat, holder == null ? null : FaceArt.Of(Faces.Of(sim, holder), ColonistView.Clothes(sim, holder)),
            holder?.Name ?? "", sim.Council.Honoured(holder?.Id ?? -1)) { Closed = closed != null ? "opens later" : null };
        if (holder != null)
        {
            var who = holder;
            art.MouseFilter = MouseFilterEnum.Stop;
            art.MouseDefaultCursorShape = CursorShape.PointingHand;
            art.GuiInput += e =>
            {
                if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                {
                    _ui.Main.FocusOn(who.Position);
                    _ui.Main.Selection.Select(new PickColonist(who));
                }
            };
            art.WithTip($"{Epithets.Called(sim, who)}, {def.NameIn(race)} for {G.Plural((int)((sim.Tick - sim.Council.Since(me, seat)) / Balance.Day), "day")}\nClick: find them");
        }
        card.AddChild(art);
        if (closed != null)
        {
            // Not open yet: what it waits for, as meters.
            int champions = Nobility.Champions(sim, me), folk = sim.Factions[me].Folk.Total;
            card.AddChild(G.Para($"Opens {Council.Opens(seat)}.", "Warn"));
            if (def.Colonists > 0) card.AddChild(new GlyphMeter("☺", "Champions", champions / (float)def.Colonists, $"{champions}/{def.Colonists}", champions >= def.Colonists ? "good" : "warn", 10, 8));
            if (def.Folk > 0) card.AddChild(new GlyphMeter("∩", "Folk", folk / (float)def.Folk, $"{folk}/{def.Folk}", folk >= def.Folk ? "good" : "warn", 10, 8));
            if (def.Crown) card.AddChild(G.Para("Its holder must bear a crown relic.", "Faint"));
            card.AddChild(G.Para($"Will give: {Council.Effects(seat, 1)}. Unlocks {def.DutyIn(race).ToLowerInvariant()}.", "Faint").Hover($"{def.DutyIn(race)}: {def.Does}."));
            return card;
        }
        float effect = sim.Council.Effect(sim, me, seat);
        string skills = string.Join(", ", def.Skills.Select((k, i) => $"{SkillBook.Def(k).NameIn(race)}{(holder != null ? $" {holder.SkillLevel(k)}" : "")}{(i == 0 ? " (×2)" : "")}"));
        float master = Council.EffectAt(1, holder == null ? 1 : strength);
        card.AddChild(G.Para(holder == null ? $"Wants {skills}." : $"{skills} → {effect:0.0}× (best {master:0.0}×).", holder == null ? "Faint" : "Dim")
            .Hover($"How well the seat is held: {Balance.SeatFloor:0.0}× untried, {Balance.SeatCeil:0.0}× legendary in its skills (the first counts double), times {Balance.PetitionBoost:0} once the holder's petition is granted, {Balance.CourtlessSeat:P0} without a court. Its gift and duty scale with it."));
        string gift = Council.Effects(seat, holder == null ? 1 : effect);
        card.AddChild(G.Para(holder == null ? $"Empty. Held, it gives: {gift}." : $"♦ {Capital(gift)}{(strength > 1 ? " (petition granted)" : "")}.", holder == null ? "Faint" : "Good"));
        // Its court.
        var court = sim.Courts.For(me, Role.Of(seat));
        bool poor = court == null || court.Grandeur < Balance.CourtSeatGrandeur;
        string courtLine = court == null ? "▪ No court: give it one (Courts)." : $"▪ {sim.Rooms.ById(court.Room)?.Name}: grandeur {court.Grandeur}{(poor ? $" of {Balance.CourtSeatGrandeur}" : "")}";
        card.AddChild(G.Para(courtLine, poor ? holder == null ? "Faint" : "Warn" : GlyphStyle.Label(GlyphStyle.Lore)));
        string duty = def.DutyIn(race);
        string? locked = holder == null ? null : sim.Council.Locked(sim, me, seat);
        card.AddChild(G.Para(holder == null ? $"Locked: {def.Locked}." : locked != null && poor ? $"▸ {duty} waits for its court." : locked != null ? $"Locked: {Lower(locked)}" : $"▸ Unlocks {duty.ToLowerInvariant()}.", holder == null ? "Faint" : locked != null ? "Warn" : "Accent")
            .Hover($"{duty}: {def.Does}.\n{Capital(def.Learns)}."));
        if (holder != null) card.AddChild(G.Para(PetitionLine(sim, me, race, seat, holder), PetitionTone(sim, holder)));
        var buttons = new HBoxContainer();
        int s = (int)seat;
        buttons.AddChild(G.Button(holder == null ? " Appoint " : " Replace ", () => Appoint(Role.Of(seat)),
            $"Choose who holds the seat of {def.NameIn(race)}: the best suited first", holder == null ? "Primary" : ""));
        if (holder != null)
            buttons.AddChild(G.Button(" Step down ", () => _ui.Tool.Issue(new Colony.Core.Commands.Appoint((byte)s, -1)),
                $"{holder.Name} leaves the seat (a petition already made stays theirs)", "Ghost"));
        if (holder != null && locked == null && seat is Seat.Steward or Seat.Warden or Seat.Loremaster)
            buttons.AddChild(G.Button(" Duty ", () => { _duty = s; _page = 3; Refresh(); }, $"{duty}: {def.Does}", "Ghost"));
        card.AddChild(buttons);
        if (holder != null && locked == null) card.AddChild(InlineDuty(sim, me, seat));
        return card;
    }

    /// <summary>The duties small enough for a card: the Envoy's haggle, the Hearthkeeper's folk limit, the Marshal's call,
    /// the Guildmaster's charters.</summary>
    private Control InlineDuty(ColonySim sim, int me, Seat seat)
    {
        var row = new HBoxContainer();
        switch (seat)
        {
            case Seat.Envoy:
                var waiting = sim.Civs.Diplomacy.Envoys.FirstOrDefault(e => e.Colony == me && e.Leg == Colony.Core.Civs.EnvoyLeg.Waiting && e.Aim == Colony.Core.Civs.EnvoyAim.Tribute);
                if (waiting == null) { row.AddChild(G.Text("No envoy demands tribute now.", "Faint")); break; }
                if (sim.Council.HaggledWith(me, waiting.Id)) { row.AddChild(G.Text($"Haggled: {waiting.GoodsText}.", "Faint")); break; }
                int id = waiting.Id;
                row.AddChild(G.Button(" Haggle ", () => _ui.Tool.Issue(new Colony.Core.Commands.HaggleTribute(id)),
                    $"Bargain down {sim.Civs.All[waiting.Civ].Name}'s demand of {waiting.GoodsText}, once: lost, they take it ill", "Primary"));
                break;
            case Seat.Hearthkeeper:
                int limit = sim.Council.FolkLimit(me);
                row.AddChild(G.Text(limit > 0 ? $"Limit {limit} " : "No limit ", "Hi"));
                void Step(string text, int to, string tip) => row.AddChild(G.Button(text, () => _ui.Tool.Issue(new Colony.Core.Commands.SetFolkLimit(Math.Max(0, to))), tip, "Ghost"));
                int now = sim.Factions[me].Folk.Total;
                int from = limit > 0 ? limit : (now + 9) / 10 * 10;
                Step(" −10 ", limit > 0 ? limit - 10 : from, $"Take in fewer folk (the halls hold {now} now)");
                Step(" +10 ", from + 10, $"Take in more folk (the halls hold {now} now)");
                if (limit > 0) Step(" ∞ ", 0, "No limit: the halls take in all who come");
                break;
            case Seat.Marshal:
                bool on = sim.Council.CalledToArms(me);
                row.AddChild(G.Button(on ? " Stand down " : " Call to arms ", () => _ui.Tool.Issue(new Colony.Core.Commands.CallToArms(!on)),
                    on ? "The militia and the levy go back to work" : "Draft the militia and call the levy now, war band or none", on ? "" : "Primary"));
                if (on) row.AddChild(G.Text(" ⚑ called", "Warn"));
                break;
            case Seat.Guildmaster:
                row.AddChild(G.Text($"{G.Plural(sim.Council.ChartersBeyond(sim, me), "charter")} beyond the spheres", "Accent"));
                break;
            case Seat.Warden:
                row.AddChild(G.Text($"Militia of {sim.Council.Militia(me).Count}{(sim.Council.Mustering(me) ? " ⚑ out" : "")}", "Dim"));
                break;
        }
        return row;
    }

    // ---- Nobility -----------------------------------------------------------------------------------------------------

    private void NobilityPage(ColonySim sim, int me, int race)
    {
        int slots = Nobility.Slots(sim, me);
        Content.AddChild(new GlyphCallout("♛", $"Titles come with the colony: a {Nobility.TierName(1, race)} for every {Balance.NobleColonistsPer} champions and every {Balance.NobleFolkPer} folk " +
            $"({G.Plural(slots, "title")} now), made at the day's turn. Name nobles by hand; a title rises a tier only while the tier beneath holds {Balance.NoblePromoteNeed} for each above it, a pyramid. " +
            "A noble holds court in a court given to their title; once it is as grand as their tier asks, they give what a monument gives to all in their sphere.", "dim"));
        // The pyramid at a glance.
        var pyramid = new VBoxContainer();
        pyramid.AddThemeConstantOverride("separation", 0);
        for (int tier = Nobility.Tiers; tier >= 1; tier--)
        {
            int all = sim.Nobility.Count(me, tier, held: false), held = sim.Nobility.Count(me, tier, held: true);
            int width = Nobility.Tiers - tier;
            string blocks = new string(' ', 2 * (Nobility.Tiers - 1 - width)) + string.Concat(Enumerable.Repeat(all > 0 ? "▓▓" : "░░", 2 * width + 1));
            string tone = all > 0 ? GlyphStyle.Label(TierTone(tier)) : "Faint";
            var row = new HBoxContainer();
            row.AddChild(G.Text(blocks, tone, cols: 22));
            row.AddChild(G.Text(Nobility.TierName(tier, race), tone, bold: all > 0, cols: 20));
            row.AddChild(G.Text(all == 0 ? "—" : $"{held} held of {all}", all > 0 ? "Hi" : "Faint", cols: 16));
            row.AddChild(G.Text($"court {Balance.NobleGrandeur[tier - 1]}+ · sphere {Balance.NobleReach[tier - 1]}", "Dim", cols: 30));
            pyramid.AddChild(row);
        }
        G.Frame(Content, "The pyramid", GlyphStyle.Kin).AddChild(pyramid);
        for (int tier = Nobility.Tiers; tier >= 1; tier--)
        {
            var list = sim.Nobility.Of(me).Where(t => t.Tier == tier).OrderByDescending(t => t.Held).ThenBy(t => t.Id).ToList();
            if (list.Count == 0) continue;
            var body = G.Frame(Content, $"{Nobility.TierName(tier, race)} · {list.Count(t => t.Held)}/{list.Count} held", TierTone(tier),
                $"court {Balance.NobleGrandeur[tier - 1]}+");
            foreach (var t in list) TitleRow(sim, me, race, body, t);
        }
        if (titles(sim, me) == 0)
            Content.AddChild(new GlyphCallout("•", $"No titles yet: the first comes at the day's turn once the colony has {Balance.NobleColonistsPer} champions or {Balance.NobleFolkPer} folk.", "faint"));
        static int titles(ColonySim sim, int me) => sim.Nobility.Of(me).Count();
    }

    private static string TierTone(int tier) => tier switch { <= 2 => GlyphStyle.Kin, 3 => "accent", 4 => "warn", _ => "legend" };

    private void TitleRow(ColonySim sim, int me, int race, VBoxContainer into, Title t)
    {
        var holder = sim.Colonists.FirstOrDefault(c => c.Id == t.Holder);
        var role = Role.OfTitle(t.Id);
        var court = sim.Courts.For(me, role);
        int need = Balance.NobleGrandeur[t.Tier - 1];
        var row = new HBoxContainer();
        if (holder != null)
        {
            var who = holder;
            var name = G.Button(Epithets.Called(sim, holder), () => { _ui.Main.FocusOn(who.Position); _ui.Main.Selection.Select(new PickColonist(who)); }, "Show them", "Link");
            name.CustomMinimumSize = new Vector2(30 * GlyphTheme.Cw, 0);
            name.Alignment = HorizontalAlignment.Left;
            row.AddChild(name);
        }
        else row.AddChild(G.Text("— vacant —", "Faint", cols: 30));
        string courtText = court == null ? "no court" : $"{sim.Rooms.ById(court.Room)?.Name} {court.Grandeur}/{need}";
        row.AddChild(G.Text(courtText, court == null || court.Grandeur < need ? "Warn" : GlyphStyle.Label(GlyphStyle.Lore), cols: 28));
        var sphere = sim.Factions[me].Folk.NobleSpheres.FirstOrDefault(s => s.Title == t);
        string gifts = sphere == null ? holder == null ? "" : court == null ? "no sphere: give them a court" : "no sphere: their court is too poor"
            : $"sphere {sphere.Reach}: " + string.Join(", ", Enumerable.Range(0, Colony.Core.Industry.GiftInfo.Count).Where(g => sphere.Gifts[g] > 0)
                .Select(g => Colony.Core.Industry.GiftInfo.Line((Colony.Core.Industry.Gift)g, sphere.Gifts[g])));
        var giftLabel = G.Text(gifts, sphere != null ? "Good" : "Faint", expand: true);
        giftLabel.ClipText = true;
        row.AddChild(giftLabel.Hover(gifts.Length > 0 ? gifts : "Vacant"));
        row.AddChild(G.Button(holder == null ? " Ennoble " : " Replace ", () => Appoint(role), "Choose who holds it: the best suited first", holder == null ? "Primary" : ""));
        int id = t.Id;
        if (holder != null)
        {
            row.AddChild(G.Button(" Vacate ", () => _ui.Tool.Issue(new Colony.Core.Commands.Ennoble(id, -1)), $"{holder.Name} gives up the title", "Ghost"));
            if (t.Tier < Nobility.Tiers)
            {
                string? block = sim.Nobility.PromoteBlock(sim, t.Id);
                var b = G.Button(" Promote ", () => _ui.Tool.Issue(new Colony.Core.Commands.PromoteTitle(id)),
                    block ?? $"{holder.Name} rises to {Nobility.TierName(t.Tier + 1, race)}: their court must then reach {Balance.NobleGrandeur[t.Tier]}", block == null ? "Primary" : "Ghost");
                b.Disabled = block != null;
                row.AddChild(b);
            }
        }
        if (court == null)
            row.AddChild(G.Button(" Court… ", () => { _page = 2; Refresh(); }, "Give this title a court on the Courts page", "Ghost"));
        into.AddChild(row);
    }

    // ---- Courts -------------------------------------------------------------------------------------------------------

    private void CourtsPage(ColonySim sim, int me, int race)
    {
        string courtName = Colony.Core.Industry.Catalog.Court.NameIn(race);
        Content.AddChild(new GlyphCallout("▪", $"{courtName}: a room zoned for a councillor or a noble to hold court in (Build › Civic). Give each to a role, never a person: " +
            "when its holder dies it waits for the next. Its crates fetch a throne, a table, rugs, hangings and lamps, and the treasure you set; its grandeur counts its size, fittings, " +
            "floors and walls, that furnishing, the statues, relics and paintings in it, and its treasure.", "dim"));
        var list = sim.Courts.Of(sim, me).OrderBy(c => c.Room).ToList();
        if (list.Count == 0)
        {
            Content.AddChild(new GlyphCallout("⚠", $"No {courtName.ToLowerInvariant()} yet: zone one in Build › Civic, then come back to give it to a seat or a title.", "warn"));
            return;
        }
        foreach (var court in list)
        {
            var room = sim.Rooms.ById(court.Room);
            if (room == null) continue;
            int need = court.Role.Kind switch
            {
                RoleKind.Seat => Balance.CourtSeatGrandeur,
                RoleKind.Title when sim.Nobility.Title(court.Role.Index) is { } t => Balance.NobleGrandeur[t.Tier - 1],
                _ => 0,
            };
            string role = court.Role.IsNone ? "given to no one" : $"the {Courts.RoleName(sim, me, court.Role)}'s";
            var body = G.Frame(Content, $"{room.Name} · {role}", court.Role.IsNone ? "dim" : GlyphStyle.Lore);
            var top = new HBoxContainer();
            var meter = new GlyphMeter("♦", "Grandeur", need > 0 ? court.Grandeur / (float)need : 1, need > 0 ? $"{court.Grandeur} of {need}" : court.Grandeur.ToString(),
                need == 0 ? "dim" : court.Grandeur >= need ? "good" : "warn", 10, 20);
            top.AddChild(meter);
            top.AddChild(G.Spacer());
            int roomId = room.Id;
            top.AddChild(G.Button(court.Role.IsNone ? " Give to… " : " Give to another… ", () => GiveCourt(roomId), "Give this court to a seat or a title", court.Role.IsNone ? "Primary" : ""));
            var spot = room.Spot;
            top.AddChild(G.Button(" Show ", () => _ui.Main.FocusOn(spot), "Find it on the map", "Ghost"));
            body.AddChild(top);
            var p = sim.Courts.PartsOf(sim, court);
            var parts = new HFlowContainer();
            void Part(string name, int v, string tip) => parts.AddChild(G.Text($"{name} {v}", v > 0 ? "Text" : "Faint", cols: 16).Hover(tip));
            Part("Size", p.Size, "From its cells");
            Part("Fittings", p.Fittings, "Fittings built in it");
            Part("Built of", p.Materials, "Laid floors and walls, by their tier and quality");
            Part("Furnishing", p.Furnishing, $"Its throne, table, rugs, hangings and lamps: {Balance.CourtPieceGrandeur} a tier, the throne twice");
            Part("Statues", p.Statues, "Statues standing in it: grand ones, of metal or gem, with a gem garnish, by a fine hand count more");
            Part("Relics", p.Relics, "Relics laid in it");
            Part("Works", p.Works, "Paintings shown in it");
            Part("Treasure", p.Treasure, "Jewellery, cut gems, regalia and precious metal kept on show in it");
            body.AddChild(parts);
            var settings = new HBoxContainer();
            var cell = spot;
            int tier = court.FurnishTier, treasure = court.Treasure;
            settings.AddChild(G.Text($"Furnishing tier {tier}", "Dim", cols: 19));
            settings.AddChild(G.Button(" − ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetCourt(cell, tier - 1, treasure)), "Plainer furnishing for the pieces still to come", "Ghost"));
            settings.AddChild(G.Button(" + ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetCourt(cell, tier + 1, treasure)), "Finer furnishing for the pieces still to come", "Ghost"));
            settings.AddChild(G.Text($"   Treasure {treasure}", "Dim", cols: 17));
            settings.AddChild(G.Button(" −10 ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetCourt(cell, tier, treasure - 10)), "Less treasure on show", "Ghost"));
            settings.AddChild(G.Button(" +10 ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetCourt(cell, tier, treasure + 10)), "More treasure on show: jewellery, cut gems, regalia", "Ghost"));
            int pieces = sim.Courts.PiecesIn(room.Id).Count(), wanted = Courts.Wanted(court, room.Cells.Count).Count;
            settings.AddChild(G.Text($"   {pieces}/{wanted} pieces set up", pieces < wanted ? "Warn" : "Good", cols: 22));
            body.AddChild(settings);
        }
    }

    // ---- Duties -------------------------------------------------------------------------------------------------------

    private void DutiesPage(ColonySim sim, int me, int race)
    {
        Seat[] seats = _duty >= 0 ? [(Seat)_duty] : [Seat.Steward, Seat.Warden, Seat.Marshal, Seat.Loremaster, Seat.Guildmaster];
        if (_duty >= 0) Content.AddChild(G.Button(" ◂ All duties ", () => { _duty = -1; Refresh(); }, "Show every seat's duty", "Ghost"));
        foreach (var seat in seats)
        {
            var def = Council.Def(seat);
            var body = G.Frame(Content, def.DutyIn(race), CouncilSeatArt.Token(seat), def.NameIn(race));
            if (sim.Council.Closed(sim, me, seat) is not null) { body.AddChild(new GlyphCallout("▪", $"The seat opens {Council.Opens(seat)}.", "faint")); continue; }
            if (sim.Council.Holder(me, seat) < 0) { body.AddChild(new GlyphCallout("▪", $"Locked: {def.Locked}.", "faint")); continue; }
            if (sim.Council.Locked(sim, me, seat) is { } why) { body.AddChild(new GlyphCallout("⚠", why, "warn")); continue; }
            switch (seat)
            {
                case Seat.Steward: Ledger(sim, me, body); break;
                case Seat.Warden: Militia(sim, me, race, body); break;
                case Seat.Loremaster: Commissions(sim, me, body); break;
                default:
                    body.AddChild(G.Para(Capital(def.Does) + ".", "Dim"));
                    body.AddChild(InlineDuty(sim, me, seat));
                    break;
            }
        }
    }

    private static void Ledger(ColonySim sim, int me, VBoxContainer into)
    {
        var days = sim.Council.LedgerDays(me);
        int shown = Math.Min(sim.Council.LedgerShown(sim, me), days.Count);
        if (shown == 0) { into.AddChild(G.Para("The first tally is taken at the turn of the day.", "Faint")); return; }
        var now = sim.Council.Tally(me, 0)!;
        var yesterday = sim.Council.Tally(me, 1);
        var first = sim.Council.Tally(me, shown - 1)!;
        int span = days[^1] - days[days.Count - shown];
        into.AddChild(G.Para($"Tallied day {days[^1] + 1}. The Steward keeps {G.Plural(shown, "day")} of the ledger (a better Steward keeps up to {Balance.LedgerKeep}). " +
                             $"Food for {Society.FoodDays(sim, me):0} days.", "Dim"));
        into.AddChild(new GlyphTableHead(0, ("Good", 26), ("Held", 9), ("Since yesterday", 17), (span > 0 ? $"Over {G.Plural(span, "day")}" : "", 16), ("Lasts", 14)));
        var goods = Enumerable.Range(0, now.Length).Where(i => now[i] != 0 || (yesterday != null && i < yesterday.Length && yesterday[i] != 0) || i < first.Length && first[i] != 0)
            .OrderByDescending(i => now[i]).ThenBy(i => i).ToList();
        foreach (int i in goods)
        {
            int was = yesterday != null && i < yesterday.Length ? yesterday[i] : now[i];
            int then = i < first.Length ? first[i] : 0;
            int d1 = now[i] - was, dn = now[i] - then;
            var row = new HBoxContainer();
            row.AddChild(G.Text(Capital(new Colony.Core.Items.ItemType((ushort)i).Name), "Text", cols: 26));
            row.AddChild(G.Text(now[i].ToString(), "Hi", cols: 9));
            row.AddChild(G.Text(yesterday == null ? "" : d1 == 0 ? "·" : $"{d1:+0;-0}", d1 > 0 ? "Good" : d1 < 0 ? "Bad" : "Faint", cols: 17));
            row.AddChild(G.Text(span <= 0 ? "" : dn == 0 ? "·" : $"{dn:+0;-0}", dn > 0 ? "Good" : dn < 0 ? "Bad" : "Faint", cols: 16));
            string lasts = span > 0 && dn < 0 ? $"~{Math.Max(1, now[i] * span / -dn)} days" : "";
            row.AddChild(G.Text(lasts, "Warn", cols: 14));
            into.AddChild(row);
        }
    }

    private void Militia(ColonySim sim, int me, int race, VBoxContainer into)
    {
        long lead = sim.Council.MusterLead(sim, me);
        into.AddChild(G.Para($"When a war band comes within about {Math.Max(1, lead * 24 / Balance.Day)} hours of the colony, the {Council.Def(Seat.Warden).NameIn(race)} drafts the militia " +
                             $"and calls the levy; once none is marching on you, they stand down. {(sim.Council.Mustering(me) ? "The muster is out now." : "")}", sim.Council.Mustering(me) ? "Warn" : "Dim"));
        var list = sim.Colonists.Where(c => Council.CanSit(c, me)).OrderBy(c => c.Joined).ThenBy(c => c.Id).ToList();
        foreach (var c in list)
        {
            bool on = sim.Council.InMilitia(me, c.Id);
            int melee = c.SkillLevel(SkillBook.Melee), archery = c.SkillLevel(SkillBook.Archery);
            var row = new HBoxContainer();
            row.AddChild(G.Text(Epithets.Called(sim, c), on ? "Hi" : "Text", bold: on, cols: 34));
            row.AddChild(G.Text($"{SkillBook.Def(SkillBook.Melee).NameIn(race)} {melee}", GlyphStyle.Label(GlyphStyle.Tier(melee)), cols: 14));
            row.AddChild(G.Text($"{SkillBook.Def(SkillBook.Archery).NameIn(race)} {archery}", GlyphStyle.Label(GlyphStyle.Tier(archery)), cols: 18));
            row.AddChild(G.Text(c.Drafted ? "drafted" : "", "Warn", cols: 10));
            int id = c.Id;
            row.AddChild(G.Button(on ? " Leave militia " : " Name to militia ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetMilitia(id, !on)),
                on ? $"{c.Name} is no longer drafted by the muster" : $"{c.Name} is drafted when war bands near", on ? "Ghost" : ""));
            into.AddChild(row);
        }
    }

    private void Commissions(ColonySim sim, int me, VBoxContainer into)
    {
        int current = sim.Council.Commissioned(me);
        into.AddChild(G.Para("The colony's next tome, painting or song tells of the moment commissioned (its makers still need a library, gallery or mead hall with room).", "Dim"));
        var entries = sim.Chronicle.Of(me).Where(e => e.Id == current || !sim.Works.About(me, e.Id).Any())
            .OrderByDescending(e => e.Id == current).ThenByDescending(e => e.Weight).ThenByDescending(e => e.Tick).Take(14).ToList();
        if (entries.Count == 0) { into.AddChild(G.Para("Every moment of the chronicle is already told.", "Faint")); return; }
        foreach (var e in entries)
        {
            bool on = e.Id == current;
            var row = new HBoxContainer();
            row.AddChild(G.Text(new string('★', e.Weight), "Accent", cols: 4));
            row.AddChild(G.Text(e.Title, on ? "Hi" : "Text", bold: on, cols: 48));
            row.AddChild(G.Text($"day {e.Tick / Balance.Day + 1}", "Faint", cols: 10));
            int id = e.Id;
            row.AddChild(G.Button(on ? " Withdraw " : " Commission ", () => _ui.Tool.Issue(new Colony.Core.Commands.CommissionWork(on ? -1 : id)),
                on ? "The works go back to the greatest moments first" : $"The next work tells of {e.Phrase}", on ? "Ghost" : ""));
            into.AddChild(row);
        }
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    private static string Lower(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];

    private static string PetitionTone(ColonySim sim, Colonist holder) =>
        sim.Council.PetitionOf(holder.Id) switch { null => "Faint", { Open: true } => "Warn", _ => "Accent" };

    private static string PetitionLine(ColonySim sim, int me, int race, Seat seat, Colonist holder)
    {
        var p = sim.Council.PetitionOf(holder.Id);
        if (p == null)
        {
            long due = sim.Council.Since(me, seat) + Balance.PetitionDelayDays * Balance.Day - sim.Tick;
            int days = (int)Math.Max(1, (due + Balance.Day - 1) / Balance.Day);
            return $"Will petition the council in {G.Plural(days, "day")}.";
        }
        string wish = Council.Wish(sim, p, race);
        if (!p.Open) return $"★ Petition granted: {wish}.";
        string count = Council.Count(sim, p);
        string from = p.Seat != seat ? $" (asked as {Council.Def(p.Seat).NameIn(race)})" : "";
        return $"Petitions for {wish}{(count.Length > 0 ? $" ({count})" : "")}{from}. \"{Council.Why(p)}\"";
    }
}

/// <summary>A label that shows a tip while hovered (labels ignore the mouse by default).</summary>
file static class CouncilTips
{
    public static Label Hover(this Label label, string tip)
    {
        label.MouseFilter = Control.MouseFilterEnum.Pass;
        return label.WithTip(tip);
    }
}
