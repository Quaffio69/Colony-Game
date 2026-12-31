using System;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Lore;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The list that pops up to fill a role (docs/design/culture.md, Courts and Nobility): for a council seat or a noble title, the
/// colony's champions best suited first (by the seat's two skills, or a noble's leadership and speech), those already holding a
/// title or seat listed apart after them (they would leave it: one title at a time, but a swap is allowed); for a court, the
/// roles it can be given to. Every choice is a command (<see cref="Colony.Core.Commands.Appoint"/>,
/// <see cref="Colony.Core.Commands.Ennoble"/>, <see cref="Colony.Core.Commands.AssignCourt"/>); the window closes on a choice.
/// </summary>
public partial class AppointWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private Role _role = Role.None;
    private int _court = -1;
    private long _key = long.MinValue;

    public AppointWindow(GameUi ui) : base("appoint", "Appoint", "♛", "kin", "")
    {
        _ui = ui;
        MinCols = 60;
        MinRows = 12;
        Default = new WindowState { X = 20, Y = 5, W = 96, H = 34 };
    }
    public AppointWindow() : this(null!) { }

    /// <summary>Opens the candidates for a role (a seat or a title).</summary>
    public void ForRole(Role role)
    {
        _role = role;
        _court = -1;
        Title = "Appoint";
        _key = long.MinValue;
    }

    /// <summary>Opens the roles a court can be given to.</summary>
    public void ForCourt(int room)
    {
        _court = room;
        _role = Role.None;
        Title = "Give the court";
        _key = long.MinValue;
    }

    protected override void Build() => _key = long.MinValue;

    public override void Tick()
    {
        var sim = _ui.Sim;
        long key = sim.Council.Version * 31L + sim.Nobility.Version * 131L + sim.Courts.Version * 8191L + sim.Colonists.Count * 524287L + (sim.Tick / Balance.Day) * 1_000_003L + (int)_role.Kind * 7 + _role.Index * 17L + _court * 65537L;
        if (key == _key) return;
        _key = key;
        G.Clear(Content);
        int me = Math.Clamp(_ui.Me, 0, sim.Factions.Count - 1);
        if (_court >= 0) Roles(sim, me);
        else if (!_role.IsNone) Candidates(sim, me);
        else Content.AddChild(G.Para("Choose a seat, a title or a court in the Council window.", "Faint"));
    }

    private void Done() => Callable.From(Close).CallDeferred(); // a click that rebuilds or closes its own window defers it

    // ---- Candidates for a seat or a title -------------------------------------------------------------------------------

    /// <summary>How well a colonist would fill the role (0..1) and its words ("leadership 9, speech 4 → 1.4×").</summary>
    private static (float Fit, string Words) Fit(ColonySim sim, Colonist c, Role role, int race)
    {
        if (role.Kind == RoleKind.Seat)
        {
            var seat = (Seat)role.Index;
            float skill = Council.Skill(c, seat);
            float would = Council.EffectAt(skill, sim.Council.Honoured(c.Id) ? Balance.PetitionBoost : 1);
            var def = Council.Def(seat);
            return (would / (Balance.SeatCeil * Balance.PetitionBoost), $"{string.Join(", ", def.Skills.Select(k => $"{SkillBook.Def(k).NameIn(race)} {c.SkillLevel(k)}"))} → {would:0.0}×");
        }
        float s = Nobility.Skill(c);
        return (s, $"{SkillBook.Def(SkillBook.Leadership).NameIn(race)} {c.SkillLevel(SkillBook.Leadership)}, {SkillBook.Def(SkillBook.Speech).NameIn(race)} {c.SkillLevel(SkillBook.Speech)} → gifts {Nobility.Factor(s) * 100:0}%");
    }

    /// <summary>The title or seat a colonist holds now, in words, or null.</summary>
    public static string? Held(ColonySim sim, int me, int race, Colonist c)
    {
        if (sim.Council.SeatOf(me, c.Id) is { } seat) return Council.Def(seat).NameIn(race);
        if (sim.Nobility.TitleOf(c.Id) is { } t) return Nobility.TierName(t.Tier, race);
        return null;
    }

    private void Candidates(ColonySim sim, int me)
    {
        int race = sim.Factions[me].Race;
        string roleName = Courts.RoleName(sim, me, _role);
        int holder = _role.Kind == RoleKind.Seat ? sim.Council.Holder(me, (Seat)_role.Index) : sim.Nobility.Title(_role.Index)?.Holder ?? -1;
        Content.AddChild(new GlyphTitle("♛", GlyphTheme.Tok("kin"), $"Who shall be {roleName}?",
            _role.Kind == RoleKind.Seat ? Council.Def((Seat)_role.Index).Field : "a noble of the colony"));
        string why = _role.Kind == RoleKind.Seat
            ? $"Best suited first, by {string.Join(" and ", Council.Def((Seat)_role.Index).Skills.Select(k => SkillBook.Def(k).NameIn(race)))} (the first counts double)."
            : "Best suited first, by leadership and speech: a noble's gifts scale with how well they rule.";
        Content.AddChild(G.Para(why + " Those holding a title or seat already come last: nobody holds two, so taking this one leaves the other.", "Dim"));
        if (_role.Kind == RoleKind.Seat && sim.Council.Closed(sim, me, (Seat)_role.Index) is { } closed)
            Content.AddChild(new GlyphCallout("⚠", $"This seat is not open yet. {closed}.", "warn"));
        var all = sim.Colonists.Where(c => Council.CanSit(c, me)).Select(c => (C: c, F: Fit(sim, c, _role, race), Held: Held(sim, me, race, c)))
            .OrderByDescending(x => x.F.Fit).ThenBy(x => x.C.Joined).ThenBy(x => x.C.Id).ToList();
        if (all.Count == 0) { Content.AddChild(G.Para("No grown, free champion can take it.", "Faint")); return; }
        var current = all.Where(x => x.C.Id == holder).ToList();
        var free = all.Where(x => x.C.Id != holder && x.Held == null).ToList();
        var titled = all.Where(x => x.C.Id != holder && x.Held != null).ToList();
        float best = all.Max(x => x.F.Fit);
        if (current.Count > 0)
        {
            var body = G.Frame(Content, "Holds it now", "accent");
            foreach (var x in current) Row(sim, me, race, body, x.C, x.F, null, best, isHolder: true);
        }
        var freeBody = G.Frame(Content, $"Free to take it · {free.Count}", "good");
        if (free.Count == 0) freeBody.AddChild(G.Para("Every champion holds a title or seat already.", "Faint"));
        foreach (var x in free) Row(sim, me, race, freeBody, x.C, x.F, null, best, false);
        if (titled.Count > 0)
        {
            var body = G.Frame(Content, $"Holding another title · {titled.Count}", "warn");
            body.AddChild(G.Para("Only if you must: they would leave what they hold, and it would stand empty until you fill it.", "Faint"));
            foreach (var x in titled) Row(sim, me, race, body, x.C, x.F, x.Held, best, false);
        }
    }

    private void Row(ColonySim sim, int me, int race, VBoxContainer into, Colonist c, (float Fit, string Words) fit, string? held, float best, bool isHolder)
    {
        var row = new HBoxContainer();
        var who = c;
        var name = G.Button(Epithets.Called(sim, c), () => { _ui.Main.FocusOn(who.Position); _ui.Main.Selection.Select(new PickColonist(who)); }, "Show them", "Link");
        name.CustomMinimumSize = new Vector2(30 * GlyphTheme.Cw, 0);
        name.Alignment = HorizontalAlignment.Left;
        row.AddChild(name);
        string tone = fit.Fit >= best - 0.0001f && best > 0 ? "legend" : GlyphStyle.Level(Math.Clamp(fit.Fit * 2, 0, 1));
        row.AddChild(new GlyphMeter(null, "", fit.Fit, "", tone, 0, 8) { CustomMinimumSize = new Vector2(10 * GlyphTheme.Cw, 0), SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin });
        row.AddChild(G.Text(fit.Words, fit.Fit >= best - 0.0001f && best > 0 ? "Legend" : "Text", cols: 40));
        row.AddChild(G.Text(held != null ? $"now {held}" : c.EducationName, held != null ? "Warn" : "Dim", cols: 18));
        row.AddChild(G.Spacer());
        if (!isHolder)
        {
            int id = c.Id;
            var role = _role;
            string verb = role.Kind == RoleKind.Seat ? " Seat " : " Ennoble ";
            string tip = held != null ? $"{c.Name} leaves the {held} for this" : $"{c.Name} becomes {Courts.RoleName(sim, me, role)}";
            row.AddChild(G.Button(verb, () =>
            {
                if (role.Kind == RoleKind.Seat) _ui.Tool.Issue(new Colony.Core.Commands.Appoint((byte)role.Index, id));
                else _ui.Tool.Issue(new Colony.Core.Commands.Ennoble(role.Index, id));
                Done();
            }, tip, held != null ? "" : "Primary"));
        }
        else row.AddChild(G.Text("holds it", "Accent", cols: 10));
        into.AddChild(row);
    }

    // ---- Roles for a court ---------------------------------------------------------------------------------------------

    private void Roles(ColonySim sim, int me)
    {
        int race = sim.Factions[me].Race;
        var court = sim.Courts.Of(_court);
        var room = sim.Rooms.ById(_court);
        if (court == null || room == null) { Content.AddChild(G.Para("That court is gone.", "Faint")); return; }
        Content.AddChild(new GlyphTitle("♛", GlyphTheme.Tok("kin"), $"Give {room.Name} to…", $"grandeur {court.Grandeur}"));
        Content.AddChild(G.Para("A court belongs to the role, not the person: when its holder dies it waits for the next. A role holds one court; giving this one takes the role's old court from it.", "Dim"));
        var cell = room.Cells.First();
        void Option(VBoxContainer into, Role role, string label, string note, int need)
        {
            var row = new HBoxContainer();
            bool mine = court.Role == role;
            row.AddChild(G.Text(label, mine ? "Hi" : "Text", bold: mine, cols: 26));
            row.AddChild(G.Text(note, "Dim", cols: 34));
            string fits = need <= 0 ? "" : court.Grandeur >= need ? $"grand enough ({need})" : $"needs {need} grandeur";
            row.AddChild(G.Text(fits, court.Grandeur >= need ? "Good" : "Warn", cols: 22));
            if (sim.Courts.NameFor(sim, me, role) is { } other && !mine) row.AddChild(G.Text($"has {other}", "Faint", cols: 18));
            row.AddChild(G.Spacer());
            if (!mine)
                row.AddChild(G.Button(" Give ", () => { _ui.Tool.Issue(new Colony.Core.Commands.AssignCourt(cell, (byte)role.Kind, role.Index)); Done(); },
                    $"{room.Name} becomes the {Courts.RoleName(sim, me, role)}'s court", "Primary"));
            else row.AddChild(G.Text("given", "Accent", cols: 8));
            into.AddChild(row);
        }
        var seats = G.Frame(Content, "Council seats", "accent");
        for (int i = 0; i < Council.SeatCount; i++)
        {
            var seat = (Seat)i;
            var h = sim.Council.HolderOf(sim, me, seat);
            string note = h != null ? h.Name : sim.Council.Closed(sim, me, seat) != null ? $"opens {Council.Opens(seat)}" : "empty";
            Option(seats, Role.Of(seat), Council.Def(seat).NameIn(race), note, Balance.CourtSeatGrandeur);
        }
        var titles = sim.Nobility.Of(me).OrderByDescending(t => t.Tier).ThenBy(t => t.Id).ToList();
        var nobles = G.Frame(Content, $"Noble titles · {titles.Count}", "kin");
        if (titles.Count == 0) nobles.AddChild(G.Para($"No titles yet: one comes for every {Balance.NobleColonistsPer} champions and {Balance.NobleFolkPer} folk, at the day's turn.", "Faint"));
        foreach (var t in titles)
        {
            var h = sim.Colonists.FirstOrDefault(c => c.Id == t.Holder);
            Option(nobles, Role.OfTitle(t.Id), $"{Nobility.TierName(t.Tier, race)} #{t.Id}", h?.Name ?? "vacant", Balance.NobleGrandeur[t.Tier - 1]);
        }
        if (!court.Role.IsNone)
        {
            Content.AddChild(G.Gap(0.4f));
            Content.AddChild(G.Button(" Give it to no one ", () => { _ui.Tool.Issue(new Colony.Core.Commands.AssignCourt(cell, 0, -1)); Done(); }, "The court stands unused", "Ghost"));
        }
    }
}
