using System;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Lore;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The council (Manage; docs/design/culture.md, The Council): each seat drawn as an ASCII throne with the flair of its
/// field (an anvil and ingots for the Steward, spears and shields for the Warden, shelves and candles for the Loremaster,
/// banners and scales for the Envoy, houses and a hearth for the Hearthkeeper), the holder's face in it and their name on
/// its plaque; under each, the seat's gift and its holder's petition. Appoint opens the champions who may take the seat;
/// every change is the <see cref="Colony.Core.Commands.Appoint"/> command.
/// </summary>
public partial class CouncilWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private long _key = long.MinValue;
    /// <summary>The seat whose candidates are listed (-1: none).</summary>
    private int _choosing = -1;
    /// <summary>Opens the candidates for a seat (dev: <c>--council-choose=N</c>).</summary>
    public int Choosing { get => _choosing; set { _choosing = value; _key = long.MinValue; } }
    /// <summary>The seat whose duty is open below the seats (the ledger, the militia, commissions; -1: none).</summary>
    private int _duty = -1;
    /// <summary>Opens a seat's duty (dev: <c>--council-duty=N</c>).</summary>
    public int Duty { get => _duty; set { _duty = value; _choosing = -1; _key = long.MinValue; } }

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
        long key = sim.Council.Version * 31L + sim.Colonists.Count * 1009L + (sim.Tick / Balance.Day) * 131071L + me * 7 + sim.Factions[me].Race * 3 + _choosing * 524287L
                   + sim.Works.All.Count * 8191L + sim.Ways.Version * 127L + sim.Civs.Diplomacy.Version * 65537L + _duty * 2147483647L;
        if (key == _key) return;
        _key = key;
        Rebuild(sim, me);
    }

    private void Choose(int seat)
    {
        _choosing = _choosing == seat ? -1 : seat;
        _duty = -1;
        Callable.From(() => _key = long.MinValue).CallDeferred(); // a click that rebuilds its own window defers the rebuild
    }

    private void Rebuild(ColonySim sim, int me)
    {
        G.Clear(Content);
        var f = sim.Factions[me];
        int race = f.Race;
        if (f.IsCiv) { Content.AddChild(G.Para("A people's champions keep no council you can see.")); return; }
        Content.AddChild(new GlyphSection($"The council of {f.Name}"));
        Content.AddChild(G.Para("Seat your champions. Each seat gives a gift while it is held, and a duty the colony has only then (locked while the seat is empty). " +
                                "How much either gives rests on the holder's two skills in the seat (the first counts double), and a seat teaches only by doing its duty. " +
                                $"{Balance.PetitionDelayDays} days after taking a seat, its holder petitions the council, once in their life; grant it and they hold their seat " +
                                $"{Balance.PetitionBoost:0}× as well for good. When a councillor dies, the longest-serving champion without a seat takes theirs.", "Dim"));
        Content.AddChild(G.Gap(0.4f));
        var flow = new HFlowContainer();
        flow.AddThemeConstantOverride("h_separation", (int)(GlyphTheme.Cw * 2));
        flow.AddThemeConstantOverride("v_separation", (int)(GlyphTheme.Ch * 0.6f));
        for (int i = 0; i < Council.SeatCount; i++) flow.AddChild(SeatCard(sim, me, race, (Seat)i));
        Content.AddChild(flow);
        if (_choosing >= 0) Candidates(sim, me, race, (Seat)_choosing);
        else if (_duty >= 0) DutyPanel(sim, me, race, (Seat)_duty);
    }

    private Control SeatCard(ColonySim sim, int me, int race, Seat seat)
    {
        var def = Council.Def(seat);
        var holder = sim.Council.HolderOf(sim, me, seat);
        float strength = sim.Council.Strength(me, seat);
        var card = new VBoxContainer { CustomMinimumSize = new Vector2(CouncilSeatArt.W * GlyphTheme.Cw, 0) };
        card.AddThemeConstantOverride("separation", 0);
        card.AddChild(G.Text(def.NameIn(race).ToUpperInvariant(), CouncilSeatArt.Tone(seat), bold: true, align: HorizontalAlignment.Center, expand: true));
        card.AddChild(G.Text(def.Field, "Faint", align: HorizontalAlignment.Center, expand: true));
        var art = new CouncilSeatArt(seat, holder == null ? null : FaceArt.Of(Faces.Of(sim, holder), ColonistView.Clothes(sim, holder)),
            holder?.Name ?? "", sim.Council.Honoured(holder?.Id ?? -1));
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
            art.WithTip($"{Colony.Core.Lore.Epithets.Called(sim, who)}, {def.NameIn(race)} for {G.Plural((int)((sim.Tick - sim.Council.Since(me, seat)) / Balance.Day), "day")}\nClick: find them");
        }
        card.AddChild(art);
        float effect = sim.Council.Effect(sim, me, seat);
        string skills = string.Join(", ", def.Skills.Select((k, i) => $"{SkillBook.Def(k).NameIn(race)}{(holder != null ? $" {holder.SkillLevel(k)}" : "")}{(i == 0 ? " (×2)" : "")}"));
        float master = Council.EffectAt(1, holder == null ? 1 : strength);
        card.AddChild(G.Para(holder == null ? $"Wants {skills}." : $"{skills} → {effect:0.0}× (best {master:0.0}×).", holder == null ? "Faint" : "Dim")
            .Hover($"How well the seat is held: {Balance.SeatFloor:0.0}× untried, {Balance.SeatCeil:0.0}× legendary in its skills (the first counts double), times {Balance.PetitionBoost:0} once the holder's petition is granted. Its gift and duty scale with it."));
        string gift = Council.Effects(seat, holder == null ? 1 : effect);
        card.AddChild(G.Para(holder == null ? $"Empty. Held, it gives: {gift}." : $"♦ {Capital(gift)}{(strength > 1 ? " (petition granted)" : "")}.", holder == null ? "Faint" : "Good"));
        string duty = def.DutyIn(race);
        card.AddChild(G.Para(holder == null ? $"Locked: {def.Locked}." : $"▸ Unlocks {duty.ToLowerInvariant()}.", holder == null ? "Warn" : "Accent")
            .Hover($"{duty}: {def.Does}.\n{Capital(def.Learns)}."));
        if (holder != null) card.AddChild(G.Para(PetitionLine(sim, me, race, seat, holder), PetitionTone(sim, holder)));
        var buttons = new HBoxContainer();
        int s = (int)seat;
        buttons.AddChild(G.Button(_choosing == s ? " Close " : holder == null ? " Appoint " : " Replace ", () => Choose(s),
            $"Choose the champion who holds the seat of {def.NameIn(race)}", holder == null ? "Primary" : ""));
        if (holder != null)
            buttons.AddChild(G.Button(" Step down ", () => _ui.Tool.Issue(new Colony.Core.Commands.Appoint((byte)s, -1)),
                $"{holder.Name} leaves the seat (a petition already made stays theirs)", "Ghost"));
        card.AddChild(buttons);
        if (holder != null) card.AddChild(DutyControls(sim, me, race, seat));
        return card;
    }

    private void OpenDuty(int seat)
    {
        _duty = _duty == seat ? -1 : seat;
        _choosing = -1;
        Callable.From(() => _key = long.MinValue).CallDeferred();
    }

    /// <summary>A held seat's duty on its card: a button opening its panel (the ledger, the militia, commissions), the
    /// Envoy's haggle with a waiting envoy, the Hearthkeeper's folk limit.</summary>
    private Control DutyControls(ColonySim sim, int me, int race, Seat seat)
    {
        var row = new HBoxContainer();
        int s = (int)seat;
        string duty = Council.Def(seat).DutyIn(race);
        switch (seat)
        {
            case Seat.Steward:
            case Seat.Warden:
            case Seat.Loremaster:
                string label = seat switch
                {
                    Seat.Warden => $" Militia ({sim.Council.Militia(me).Count}){(sim.Council.Mustering(me) ? " ⚑" : "")} ",
                    Seat.Loremaster => sim.Council.Commissioned(me) >= 0 ? " Commission ★ " : " Commission ",
                    _ => $" {duty} ",
                };
                row.AddChild(G.Button(_duty == s ? " Close " : label, () => OpenDuty(s), $"{duty}: {Council.Def(seat).Does}", _duty == s ? "" : "Primary"));
                break;
            case Seat.Envoy:
                var waiting = sim.Civs.Diplomacy.Envoys.FirstOrDefault(e => e.Colony == me && e.Leg == Colony.Core.Civs.EnvoyLeg.Waiting && e.Aim == Colony.Core.Civs.EnvoyAim.Tribute);
                if (waiting == null) { row.AddChild(G.Text("No envoy demands tribute now.", "Faint")); break; }
                if (sim.Council.HaggledWith(me, waiting.Id)) { row.AddChild(G.Text($"Haggled: {waiting.GoodsText}.", "Faint")); break; }
                int id = waiting.Id;
                row.AddChild(G.Button(" Haggle ", () => _ui.Tool.Issue(new Colony.Core.Commands.HaggleTribute(id)),
                    $"Bargain down {sim.Civs.All[waiting.Civ].Name}'s demand of {waiting.GoodsText}, once: lost, they take it ill", "Primary"));
                break;
            default:
                int limit = sim.Council.FolkLimit(me);
                row.AddChild(G.Text(limit > 0 ? $"Limit {limit} " : "No limit ", "Hi"));
                void Step(string text, int to, string tip) => row.AddChild(G.Button(text, () => _ui.Tool.Issue(new Colony.Core.Commands.SetFolkLimit(Math.Max(0, to))), tip, "Ghost"));
                int now = sim.Factions[me].Folk.Total;
                int from = limit > 0 ? limit : (now + 9) / 10 * 10;
                Step(" −10 ", limit > 0 ? limit - 10 : from, $"Take in fewer folk (the halls hold {now} now)");
                Step(" +10 ", from + 10, $"Take in more folk (the halls hold {now} now)");
                if (limit > 0) Step(" ∞ ", 0, "No limit: the halls take in all who come");
                break;
        }
        return row;
    }

    /// <summary>The open duty under the seats: the Steward's ledger, the Warden's militia, the Loremaster's commissions.</summary>
    private void DutyPanel(ColonySim sim, int me, int race, Seat seat)
    {
        Content.AddChild(G.Gap(0.5f));
        Content.AddChild(new GlyphSection(Council.Def(seat).DutyIn(race)));
        if (sim.Council.Locked(sim, me, seat) is { } why) { Content.AddChild(G.Para(why, "Warn")); return; }
        switch (seat)
        {
            case Seat.Steward: Ledger(sim, me); break;
            case Seat.Warden: Militia(sim, me, race); break;
            case Seat.Loremaster: Commissions(sim, me, race); break;
        }
    }

    private void Ledger(ColonySim sim, int me)
    {
        var days = sim.Council.LedgerDays(me);
        int shown = Math.Min(sim.Council.LedgerShown(sim, me), days.Count);
        if (shown == 0) { Content.AddChild(G.Para("The first tally is taken at the turn of the day.", "Faint")); return; }
        var now = sim.Council.Tally(me, 0)!;
        var yesterday = sim.Council.Tally(me, 1);
        var first = sim.Council.Tally(me, shown - 1)!;
        int span = days[^1] - days[days.Count - shown];
        Content.AddChild(G.Para($"Tallied day {days[^1] + 1}. The Steward keeps {G.Plural(shown, "day")} of the ledger (a better Steward keeps up to {Balance.LedgerKeep}). " +
                                $"Food for {Colony.Core.Agents.Society.FoodDays(sim, me):0} days.", "Dim"));
        var head = new HBoxContainer();
        head.AddChild(G.Text("Good", "Faint", cols: 26));
        head.AddChild(G.Text("Held", "Faint", cols: 9));
        head.AddChild(G.Text("Since yesterday", "Faint", cols: 17));
        head.AddChild(G.Text(span > 0 ? $"Over {G.Plural(span, "day")}" : "", "Faint", cols: 16));
        head.AddChild(G.Text("Lasts", "Faint", cols: 14));
        Content.AddChild(head);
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
            Content.AddChild(row);
        }
    }

    private void Militia(ColonySim sim, int me, int race)
    {
        long lead = sim.Council.MusterLead(sim, me);
        Content.AddChild(G.Para($"When a war band comes within about {Math.Max(1, lead * 24 / Balance.Day)} hours of the colony, the {Council.Def(Seat.Warden).NameIn(race)} drafts the militia " +
                                $"and calls the levy; once none is marching on you, they stand down. {(sim.Council.Mustering(me) ? "The muster is out now." : "")}", sim.Council.Mustering(me) ? "Warn" : "Dim"));
        var list = sim.Colonists.Where(c => Council.CanSit(c, me)).OrderBy(c => c.Joined).ThenBy(c => c.Id).ToList();
        foreach (var c in list)
        {
            bool on = sim.Council.InMilitia(me, c.Id);
            var row = new HBoxContainer();
            row.AddChild(G.Text(Colony.Core.Lore.Epithets.Called(sim, c), on ? "Hi" : "Text", bold: on, cols: 34));
            row.AddChild(G.Text($"{SkillBook.Def(SkillBook.Melee).NameIn(race)} {c.SkillLevel(SkillBook.Melee)}", "Dim", cols: 14));
            row.AddChild(G.Text($"{SkillBook.Def(SkillBook.Archery).NameIn(race)} {c.SkillLevel(SkillBook.Archery)}", "Dim", cols: 18));
            row.AddChild(G.Text(c.Drafted ? "drafted" : "", "Warn", cols: 10));
            int id = c.Id;
            row.AddChild(G.Button(on ? " Leave militia " : " Name to militia ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetMilitia(id, !on)),
                on ? $"{c.Name} is no longer drafted by the muster" : $"{c.Name} is drafted when war bands near", on ? "Ghost" : ""));
            Content.AddChild(row);
        }
    }

    private void Commissions(ColonySim sim, int me, int race)
    {
        int current = sim.Council.Commissioned(me);
        Content.AddChild(G.Para("The colony's next tome, painting or song tells of the moment commissioned (its makers still need a library, gallery or mead hall with room).", "Dim"));
        var entries = sim.Chronicle.Of(me).Where(e => e.Id == current || !sim.Works.About(me, e.Id).Any())
            .OrderByDescending(e => e.Id == current).ThenByDescending(e => e.Weight).ThenByDescending(e => e.Tick).Take(14).ToList();
        if (entries.Count == 0) { Content.AddChild(G.Para("Every moment of the chronicle is already told.", "Faint")); return; }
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
            Content.AddChild(row);
        }
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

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

    private void Candidates(ColonySim sim, int me, int race, Seat seat)
    {
        var def = Council.Def(seat);
        Content.AddChild(G.Gap(0.5f));
        Content.AddChild(new GlyphSection($"Who shall be {def.NameIn(race)}?"));
        var list = sim.Colonists.Where(c => Council.CanSit(c, me)).OrderBy(c => c.Joined).ThenBy(c => c.Id).ToList();
        if (list.Count == 0) { Content.AddChild(G.Para("No grown, free champion can take a seat.", "Faint")); return; }
        int holder = sim.Council.Holder(me, seat);
        foreach (var c in list)
        {
            var row = new HBoxContainer();
            string called = Colony.Core.Lore.Epithets.Called(sim, c);
            row.AddChild(G.Text(called, c.Id == holder ? "Hi" : "Text", bold: c.Id == holder, cols: 34));
            row.AddChild(G.Text(c.EducationName, "Dim", cols: 14));
            float would = Council.EffectAt(Council.Skill(c, seat), sim.Council.Honoured(c.Id) ? Balance.PetitionBoost : 1);
            row.AddChild(G.Text($"{string.Join(" ", def.Skills.Select(k => c.SkillLevel(k)))} → {would:0.0}×", would >= 1 ? "Good" : "Dim", cols: 14).Hover($"{string.Join(", ", def.Skills.Select(k => $"{SkillBook.Def(k).NameIn(race)} {c.SkillLevel(k)}"))}: they would hold the seat {would:0.0}× as well as an ordinary holder"));
            var sat = sim.Council.SeatOf(me, c.Id);
            row.AddChild(G.Text(sat is { } st ? Council.Def(st).NameIn(race) : "", "Accent", cols: 18));
            var p = sim.Council.PetitionOf(c.Id);
            row.AddChild(G.Text(p == null ? "no petition yet" : p.Open ? "petition open" : "★ petition granted", p == null ? "Faint" : p.Open ? "Warn" : "Accent", cols: 20));
            row.AddChild(G.Text($"joined day {c.Joined / Balance.Day + 1}", "Faint", cols: 16));
            if (c.Id != holder)
            {
                int id = c.Id;
                byte s = (byte)seat;
                row.AddChild(G.Button(" Seat ", () => { _ui.Tool.Issue(new Colony.Core.Commands.Appoint(s, id)); Choose(-1); },
                    sat is { } from ? $"{c.Name} leaves the seat of {Council.Def(from).NameIn(race)} for this one" : $"{c.Name} becomes {def.NameIn(race)}"));
            }
            Content.AddChild(row);
        }
    }
}

/// <summary>
/// A council seat drawn in ASCII: the throne's back framing the holder's face, a plaque with their name, and around it
/// the flair of its field. Blocks and lines are drawn as shapes so they join in any font; other glyphs come from the font.
/// </summary>
public partial class CouncilSeatArt : GlyphControl
{
    public const int W = 27, H = 19;
    private const int FrameX = 5, FrameY = 2, FrameW = 17, FrameH = 13; // the throne's back: the face sits inside it
    private const int PlaqueY = 15;

    private readonly Seat _seat;
    private readonly Texture2D? _face;
    private readonly string _name;
    private readonly bool _honoured;

    public CouncilSeatArt(Seat seat, Texture2D? face, string name, bool honoured)
    {
        _seat = seat;
        _face = face;
        _name = name;
        _honoured = honoured;
        MouseFilter = MouseFilterEnum.Ignore;
    }
    public CouncilSeatArt() : this(Seat.Steward, null, "", false) { }

    public static string Tone(Seat seat) => seat switch
    {
        Seat.Steward => "Warn",
        Seat.Warden => "Bad",
        Seat.Loremaster => "Info",
        Seat.Envoy => "Good",
        _ => "Accent",
    };

    private static string Token(Seat seat) => seat switch
    {
        Seat.Steward => "warn",
        Seat.Warden => "bad",
        Seat.Loremaster => "info",
        Seat.Envoy => "good",
        _ => "accent",
    };

    /// <summary>A seat's flair: two crest lines over the throne, its left side by rows (the right mirrors it), two base lines.</summary>
    private readonly record struct Flair(string[] Crest, string[] Side, string[] Base);

    private static Flair Of(Seat seat) => seat switch
    {
        Seat.Steward => new(
            ["τ    ▄▄▄▄▄▄▄▄▄    τ", "│     ▀▀▀█▀▀▀     │"],
            ["  ☼  ", " ☼ ☼ ", "  ☼  ", "     ", "  ▬  ", " ▬▬▬ ", "▬▬▬▬▬", "     ", "  τ  ", "  │  ", "  │  ", "  │  ", "     "],
            ["  █▌    ☼   ☼   ☼    ▐█  ", "▄▄█▄▄ ▬▬▬ ▬▬▬ ▬▬▬ ▬▬▬▄▄█▄▄"]),
        Seat.Warden => new(
            ["▲    ▄ ▄ ▄ ▄ ▄    ▲", "│    █████████    │"],
            ["  ▲  ", "  │  ", " ▄▄▄ ", " █Θ█ ", " ▀█▀ ", "  │  ", "  │  ", "     ", " ↑ ↑ ", " │ │ ", " │ │ ", " │ │ ", "     "],
            ["  █▌   >─┼─<   >─┼─<  ▐█  ", "▄▄█▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄█▄▄"]),
        Seat.Loremaster => new(
            ["¡   ▄▄▄▄▄▄ ▄▄▄▄▄▄   ¡", "║   █≡≡≡≡≡█≡≡≡≡≡█   ║"],
            ["  ¡  ", "  ║  ", "     ", "█▌█▐█", "▀▀▀▀▀", "▐█▌██", "▀▀▀▀▀", "█▐██▌", "▀▀▀▀▀", "     ", "  §  ", "  ¶  ", "     "],
            ["  █▌  ≡  ≡  ≡  ≡  ≡  ▐█  ", "▄▄█▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄█▄▄"]),
        Seat.Envoy => new(
            ["►     ─────┬─────     ◄", "│     ▀▀   │   ▀▀     │"],
            ["▐►   ", "▐    ", "▐    ", "     ", " ○ ○ ", "  ♦  ", " ○ ○ ", "     ", "  ∞  ", "     ", "  ↔  ", "     ", "     "],
            ["  █▌   ═══════════   ▐█  ", "▄▄█▄▄ ○  ♦  ○  ♦  ○ ▄▄█▄▄"]),
        _ => new(
            ["°  ⌂  ⌂  ⌂  ⌂  ⌂  °", "   ▀▀▀▀▀▀▀▀▀▀▀▀▀   "],
            [" ° ° ", "  °  ", " ▄█▄ ", "▐⌂⌂⌂▌", " ▀▀▀ ", "     ", "  ⌂  ", " ⌂⌂⌂ ", "     ", "  ♥  ", "     ", "  ⌂  ", "     "],
            ["  █▌  ▒▓▲▓▲▓▲▓▲▓▲▓▒  ▐█  ", "▄▄█▄▄▄▓▓▓▓▓▓▓▓▓▓▓▓▓▄▄█▄▄"]),
    };

    private float Aw => Cw;
    private float Ah => MathF.Round(GlyphTheme.Regular.GetHeight(GlyphTheme.FontSize) * 1.02f);

    public override Vector2 _GetMinimumSize() => new(W * Aw, H * Ah);

    public override void _Draw()
    {
        float aw = Aw, ah = Ah;
        var accent = Tok(Token(_seat));
        var wood = Tok("wood").Lerp(accent, 0.25f);
        var warm = Tok("warn");
        var flair = Of(_seat);
        bool Warm(char c) => c is '°' or '¡' or '▲' or '♥' && (_seat is Seat.Hearthkeeper or Seat.Loremaster) || c == '☼' && _seat == Seat.Steward;
        void Line(int row, string s, bool centre)
        {
            int x0 = centre ? (W - s.Length) / 2 : 0;
            for (int i = 0; i < s.Length && x0 + i < W; i++)
                Cell(s[i], x0 + i, row, Warm(s[i]) ? warm : accent);
        }
        // The crest and the base.
        Line(0, flair.Crest[0], true);
        Line(1, flair.Crest[1], true);
        Line(H - 2, flair.Base[0], true);
        Line(H - 1, flair.Base[1], true);
        // The sides: the left as written, the right mirrored.
        for (int r = 0; r < flair.Side.Length && FrameY + r < PlaqueY + 1; r++)
        {
            string left = flair.Side[r].PadRight(FrameX)[..FrameX];
            for (int i = 0; i < FrameX; i++)
            {
                Cell(left[i], i, FrameY + r, Warm(left[i]) ? warm : accent);
                Cell(Mirror(left[i]), W - 1 - i, FrameY + r, Warm(left[i]) ? warm : accent);
            }
        }
        // The throne's back: a double frame round the face.
        var outer = new Rect2(FrameX * aw + aw * 0.5f, FrameY * ah + ah * 0.5f, (FrameW - 1) * aw, (FrameH - 1) * ah);
        float d = MathF.Max(2, MathF.Round(aw * 0.18f));
        DrawRect(outer.Grow(-d), Tok("bg").Darkened(0.25f));
        DrawRect(outer, wood, false, 1.5f);
        DrawRect(outer.Grow(-d), wood, false, 1);
        // Its finials.
        Cell('▲', FrameX, FrameY - 1, accent);
        Cell('▲', FrameX + FrameW - 1, FrameY - 1, accent);
        var inner = new Rect2(outer.Position + new Vector2(aw * 0.6f, ah * 0.4f), outer.Size - new Vector2(aw * 1.2f, ah * 0.8f));
        if (_face is { } face)
        {
            TextureFilter = FaceArt.Filter(face, inner.Size);
            FaceArt.Draw(this, face, inner);
        }
        else
        {
            for (int y = FrameY + 1; y < FrameY + FrameH - 1; y++)
                for (int x = FrameX + 1; x < FrameX + FrameW - 1; x++)
                    if ((x + y) % 2 == 0) Cell('·', x, y, Tok("faint"));
            GlyphDraw.Text(this, "?", new Vector2(FrameX * aw, (FrameY + FrameH / 2) * ah), FrameW * aw, Tok("faint"), true, HorizontalAlignment.Center, ah);
        }
        // The plaque with the name, and the seat under it.
        var plaque = new Rect2(2 * aw, PlaqueY * ah + 1, (W - 4) * aw, ah - 2);
        DrawRect(plaque, wood.Darkened(0.45f));
        DrawRect(plaque, wood, false, 1);
        string label = _name.Length == 0 ? "— empty —" : (_honoured ? "★ " : "") + _name;
        if (label.Length > W - 6) label = label[..(W - 7)] + "…";
        GlyphDraw.Text(this, label, new Vector2(plaque.Position.X, PlaqueY * ah), plaque.Size.X, _name.Length == 0 ? Tok("dim") : Tok("hi"), true, HorizontalAlignment.Center, ah);
        // The seat: a cushion between the arms.
        DrawRect(new Rect2(1.5f * aw, (PlaqueY + 1) * ah + ah * 0.25f, (W - 3) * aw, ah * 0.5f), wood);
        DrawRect(new Rect2(1.5f * aw, (PlaqueY + 1) * ah + ah * 0.25f, (W - 3) * aw, ah * 0.18f), accent.Darkened(0.2f));
    }

    private static char Mirror(char c) => c switch
    {
        '▌' => '▐', '▐' => '▌', '►' => '◄', '◄' => '►', '(' => ')', ')' => '(', '<' => '>', '>' => '<', '/' => '\\', '\\' => '/',
        '┌' => '┐', '┐' => '┌', '└' => '┘', '┘' => '└', '├' => '┤', '┤' => '├',
        _ => c,
    };

    /// <summary>One art cell: blocks and lines as shapes, any other glyph from the font.</summary>
    private void Cell(char c, int x, int y, Color color)
    {
        if (c == ' ') return;
        float aw = Aw, ah = Ah;
        var r = new Rect2(x * aw, y * ah, aw, ah);
        float cx = MathF.Floor(r.Position.X + aw / 2) + 0.5f, cy = MathF.Floor(r.Position.Y + ah / 2) + 0.5f;
        float t = MathF.Max(1, MathF.Round(aw * 0.12f));
        switch (c)
        {
            case '█': DrawRect(r, color); return;
            case '▄': DrawRect(new Rect2(r.Position.X, r.Position.Y + ah / 2, aw, ah / 2), color); return;
            case '▀': DrawRect(new Rect2(r.Position, new Vector2(aw, ah / 2)), color); return;
            case '▌': DrawRect(new Rect2(r.Position, new Vector2(aw / 2, ah)), color); return;
            case '▐': DrawRect(new Rect2(r.Position.X + aw / 2, r.Position.Y, aw / 2, ah), color); return;
            case '░': DrawRect(r, new Color(color, 0.25f)); return;
            case '▒': DrawRect(r, new Color(color, 0.5f)); return;
            case '▓': DrawRect(r, new Color(color, 0.75f)); return;
            case '▬': DrawRect(new Rect2(r.Position.X, r.Position.Y + ah * 0.35f, aw, ah * 0.3f), color); return;
            case '─': DrawLine(new Vector2(r.Position.X, cy), new Vector2(r.End.X, cy), color, t); return;
            case '│': DrawLine(new Vector2(cx, r.Position.Y), new Vector2(cx, r.End.Y), color, t); return;
            case '┼': DrawLine(new Vector2(r.Position.X, cy), new Vector2(r.End.X, cy), color, t); DrawLine(new Vector2(cx, r.Position.Y), new Vector2(cx, r.End.Y), color, t); return;
            case '┬': DrawLine(new Vector2(r.Position.X, cy), new Vector2(r.End.X, cy), color, t); DrawLine(new Vector2(cx, cy), new Vector2(cx, r.End.Y), color, t); return;
            case '═': DrawLine(new Vector2(r.Position.X, cy - t * 1.5f), new Vector2(r.End.X, cy - t * 1.5f), color, t); DrawLine(new Vector2(r.Position.X, cy + t * 1.5f), new Vector2(r.End.X, cy + t * 1.5f), color, t); return;
            case '║': DrawLine(new Vector2(cx - t * 1.5f, r.Position.Y), new Vector2(cx - t * 1.5f, r.End.Y), color, t); DrawLine(new Vector2(cx + t * 1.5f, r.Position.Y), new Vector2(cx + t * 1.5f, r.End.Y), color, t); return;
            // Symbols the UI's fonts may lack, drawn as shapes.
            case '○': DrawArc(new Vector2(cx, cy), aw * 0.3f, 0, MathF.Tau, 16, color, t, true); return;
            case '♦':
                float dw = aw * 0.38f, dh = ah * 0.32f;
                DrawColoredPolygon([new Vector2(cx, cy - dh), new Vector2(cx + dw, cy), new Vector2(cx, cy + dh), new Vector2(cx - dw, cy)], color);
                return;
            case '☼':
                float sr = aw * 0.22f;
                DrawCircle(new Vector2(cx, cy), sr, color);
                for (int k = 0; k < 8; k++)
                {
                    var dir = Vector2.FromAngle(k * MathF.Tau / 8);
                    DrawLine(new Vector2(cx, cy) + dir * sr * 1.4f, new Vector2(cx, cy) + dir * MathF.Min(aw * 0.48f, ah * 0.4f), color, 1);
                }
                return;
            case '♥':
                float hr = aw * 0.17f;
                DrawCircle(new Vector2(cx - hr, cy - hr * 0.6f), hr, color);
                DrawCircle(new Vector2(cx + hr, cy - hr * 0.6f), hr, color);
                DrawColoredPolygon([new Vector2(cx - hr * 2, cy - hr * 0.4f), new Vector2(cx + hr * 2, cy - hr * 0.4f), new Vector2(cx, cy + hr * 2.2f)], color);
                return;
        }
        GlyphDraw.Text(this, c.ToString(), r.Position, aw, color, false, HorizontalAlignment.Center, ah); // the regular face: it has more of the symbols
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
