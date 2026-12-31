using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Items;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// M: the colony's fighters. Each colonist and each levy (folk under arms) with health, gear and a draft switch (a levy
/// drafted joins the squad, stood down it waits at ease at its hall); Draft all (G) / Stand down; the squad tool (G again:
/// click ground to march there). Scouting: send a party of levies across the land nobody has seen, and call parties home.
/// </summary>
public partial class MilitaryWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private string _roster = "";
    private readonly List<(Colonist C, GlyphBar Health, Label Gear, Label Doing, GlyphSwitch Draft)> _rows = new();
    private readonly List<(ScoutParty P, Label Line)> _partyRows = new();
    private VBoxContainer _people = null!, _levies = null!, _parties = null!;
    private Label _summary = null!, _scoutSize = null!, _scoutFree = null!;
    private int _size = 3;

    public MilitaryWindow(GameUi ui) : base("military", "Military", "♠", "bad", "M")
    {
        _ui = ui;
        MinCols = 64;
        Default = new WindowState { X = -94, Y = 2, W = 92, H = 26 };
    }
    public MilitaryWindow() : this(null!) { }

    protected override void Build()
    {
        var bar = new HBoxContainer();
        bar.AddChild(G.Button(" Draft all ", () => _ui.Tool.Issue(new SetDrafted(-1, true)), "Draft every grown colonist and every levy: they drop their work and fetch the best arms lying about (the draft window, G, has this and each hall's levy)", "Primary"));
        bar.AddChild(G.Button(" Stand down ", () => { _ui.Tool.Issue(new SetDrafted(-1, false)); _ui.Tool.SquadOrders = false; }, "Everyone back to work, keeping their gear; levies wait at ease at their halls (Shift+G)"));
        bar.AddChild(G.Button(" Squad orders ", () => _ui.Tool.SquadOrders = true, "Click the ground: the drafted march there · RMB or G: done"));
        bar.AddChild(G.Spacer());
        _summary = G.Text("", "Dim");
        bar.AddChild(_summary);
        Header.AddChild(bar);
        var scout = new HBoxContainer();
        scout.AddChild(G.Text("Scouting party ", "Dim"));
        scout.AddChild(G.Button(" − ", () => { _size = Math.Max(1, _size - 1); _scoutSize.Text = $" {_size} "; }, "One levy fewer in the next party", "Ghost"));
        _scoutSize = G.Text($" {_size} ", "Hi", align: HorizontalAlignment.Center, cols: 4);
        scout.AddChild(_scoutSize);
        scout.AddChild(G.Button(" + ", () => { _size = Math.Min(20, _size + 1); _scoutSize.Text = $" {_size} "; }, "One levy more in the next party", "Ghost"));
        scout.AddChild(G.Button(" Send scouts ", () => _ui.Tool.Issue(new SendScouts(_size)),
            $"Levies (those at ease first) set out across the land nobody of the colony has seen, mapping it as they go, and come home after {Colony.Core.Balance.ScoutDays} days, when half of them are down, or when nothing unseen lies within reach. Raise levies at a hall (its window) first"));
        scout.AddChild(G.Button(" Recall all ", () => _ui.Tool.Issue(new RecallScouts(-1)), "Call every scouting party home", "Ghost"));
        scout.AddChild(G.Spacer());
        _scoutFree = G.Text("", "Faint");
        scout.AddChild(_scoutFree);
        Header.AddChild(scout);
        Header.AddChild(G.Gap(0.25f));
        _people = new VBoxContainer();
        _levies = new VBoxContainer();
        _parties = new VBoxContainer();
        Content.AddChild(new GlyphSection("Fighters"));
        Content.AddChild(_people);
        Content.AddChild(new GlyphSection("Levies"));
        Content.AddChild(_levies);
        Content.AddChild(new GlyphSection("Scouting parties"));
        Content.AddChild(_parties);
        Footer.AddChild(G.Para("Gear: one weapon (spear: reach and pierce · bow: range · war axe: cleaves crowds · sword: fast, takes a shield), " +
                               "body armour (takes damage off every hit) and a shield (blocks some blows). Make them in carpentry, textiles and the forge. " +
                               "Levies are folk a hall raises (its window): frail, but many.", "Faint"));
        _roster = "";
    }

    public override void Tick()
    {
        var sim = _ui.Sim;
        var mine = _ui.Mine.Where(c => !c.IsChild && !c.IsCaptive).ToList(); // captives never bear arms
        var levies = sim.Colonists.Where(c => c.Faction == _ui.Me && c.IsLevy && !c.IsCaptive && !c.Dead).ToList();
        var parties = sim.Scouting.Parties.Where(p => p.Faction == _ui.Me).ToList();
        string roster = string.Join(",", mine.Select(c => c.Id)) + "|" + string.Join(",", levies.Select(c => c.Id)) + "|" + sim.Scouting.Version + "/" + _ui.Me;
        if (roster != _roster)
        {
            _roster = roster;
            _rows.Clear();
            BuildPeople(_people, mine, "No colonists", false);
            BuildPeople(_levies, levies, "No levies: a hall raises them (the draft window, G, or the hall's own window)", true);
            BuildParties(parties);
        }
        foreach (var r in _rows) Update(r);
        foreach (var (p, line) in _partyRows) line.Text = PartyLine(p);
        int drafted = mine.Count(c => c.Drafted), down = mine.Count(c => c.Downed);
        int inSquad = levies.Count(c => c.InSquad && !sim.Scouting.IsScout(c.Id));
        _summary.Text = $"{drafted}/{mine.Count} drafted" + (levies.Count > 0 ? $" · {inSquad}/{levies.Count} levies in the squad" : "") +
                        (down > 0 ? $" · {down} down" : "") + (sim.Deaths > 0 ? $" · {sim.Deaths} dead" : "");
        int free = sim.Scouting.Available(sim, _ui.Me).Count;
        _scoutFree.Text = free == 0 ? "no levies free" : $"{free} levies free";
    }

    private void BuildPeople(VBoxContainer into, List<Colonist> people, string none, bool levies)
    {
        G.Clear(into);
        if (people.Count == 0)
        {
            into.AddChild(G.Text(none, "Faint"));
            return;
        }
        var heads = new HBoxContainer();
        heads.AddChild(G.Text("", cols: 2));
        heads.AddChild(G.Text("Name", "Faint", cols: 13));
        heads.AddChild(G.Text("Health", "Faint", cols: 11));
        heads.AddChild(G.Text("Gear", "Faint", cols: 30));
        heads.AddChild(G.Text("Doing", "Faint", expand: true));
        heads.AddChild(G.Text(levies ? "Squad" : "Draft", "Faint", cols: 6));
        into.AddChild(heads);
        foreach (var c in people)
        {
            var colonist = c;
            var row = new GlyphRow { Clickable = true };
            row.AddChild(new GlyphChip(levies ? "♣" : c.NoNeeds ? "◘" : "☺", GlyphTheme.Person(c.Id)));
            row.AddChild(G.Text(" ", cols: 1));
            row.AddChild(G.Text(c.Name, "Text", cols: 13));
            var health = new GlyphBar(1, 10);
            row.AddChild(health);
            row.AddChild(G.Text(" ", cols: 1));
            var gear = Clip(G.Text("", "Dim", cols: 30));
            row.AddChild(gear);
            var doing = Clip(G.Text("", "Dim", cols: 22, expand: true));
            row.AddChild(doing);
            var draft = new GlyphSwitch("", levies ? c.InSquad : c.Drafted, on => _ui.Tool.Issue(new SetDrafted(colonist.Id, on)));
            row.AddChild(draft);
            string hall = levies ? $" · levy of {_ui.Sim.Rooms.ById(c.LevyOf)?.Name ?? "a hall now gone"}" : "";
            row.Pressed += () => { _ui.Main.FocusOn(colonist.Position); _ui.Main.Selection.Select(new PickColonist(colonist)); };
            row.MouseEntered += () => GlyphStatus.Tip = $"{colonist.Name}{hall}: {colonist.Describe()} · {GearLine(colonist, full: true)} · click to find" +
                                                        (levies ? " · switch: in the squad, or at ease at its hall" : "");
            row.MouseExited += () => GlyphStatus.Tip = null;
            into.AddChild(row);
            _rows.Add((c, health, gear, doing, draft));
        }
    }

    private void BuildParties(List<ScoutParty> parties)
    {
        G.Clear(_parties);
        _partyRows.Clear();
        if (parties.Count == 0)
        {
            _parties.AddChild(G.Text("None out: send levies to map the land beyond what the colony has seen", "Faint"));
            return;
        }
        foreach (var p in parties)
        {
            var party = p;
            var row = new GlyphRow { Clickable = true };
            row.AddChild(new GlyphChip("☼", "accent"));
            row.AddChild(G.Text(" ", cols: 1));
            var line = Clip(G.Text(PartyLine(p), "Text", expand: true));
            row.AddChild(line);
            if (!p.Homeward) row.AddChild(G.Button(" Recall ", () => _ui.Tool.Issue(new RecallScouts(party.Id)), "Call this party home", "Ghost"));
            row.Pressed += () =>
            {
                if (party.Members.Select(id => _ui.Sim.Colonists.FirstOrDefault(c => c.Id == id)).FirstOrDefault(c => c is not null) is { } lead)
                    _ui.Main.FocusOn(lead.Position);
            };
            row.MouseEntered += () => GlyphStatus.Tip = "Click to find the party";
            row.MouseExited += () => GlyphStatus.Tip = null;
            _parties.AddChild(row);
            _partyRows.Add((p, line));
        }
    }

    private string PartyLine(ScoutParty p)
    {
        var sim = _ui.Sim;
        float hours = (sim.Tick - p.Since) * 24f / Colony.Core.Balance.Day;
        int mapped = Math.Max(0, sim.Exploration.Count(p.Faction) - p.SeenAtStart);
        string where = p.Homeward ? "heading home" : p.Goal is { } g ? $"making for unseen land at {g.X},{g.Y}" : "looking for unseen land";
        return $"{p.Members.Count}/{p.Size} levies · {where} · out {hours:0}h · {mapped} stretches mapped";
    }

    private static Label Clip(Label l)
    {
        l.ClipText = true;
        l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        l.MouseFilter = Control.MouseFilterEnum.Pass;
        return l;
    }

    private static string Short(ItemType? t) => t is { } i ? i.Name.Replace("Armour", "").Replace("Wooden ", "Wood ").Trim() : "";

    public static string GearLine(Colonist c, bool full = false)
    {
        var parts = new List<string>();
        var a = c.Attack;
        parts.Add(c.Weapon is { } w ? (full ? $"{w.Name} ({a.Damage} dmg{(a.Reach > 1 ? $", reach {a.Reach}" : "")}{(a.Cleave > 1 ? $", cleaves {a.Cleave}" : "")})" : Short(w)) : full ? "bare hands" : "fists");
        if (c.Armour is { } b) parts.Add(full ? $"{b.Name} (-{c.Protect} a hit)" : Short(b));
        if (c.Shield is { } s && !c.TwoHanded) parts.Add(full ? $"{s.Name} (blocks {c.Block}%)" : Short(s));
        return string.Join(full ? ", " : " · ", parts);
    }

    private void Update((Colonist C, GlyphBar Health, Label Gear, Label Doing, GlyphSwitch Draft) r)
    {
        var c = r.C;
        float hp = c.Health / (float)c.HealthCap;
        r.Health.Set(hp, c.Downed ? "down" : $"{c.Health}", c.Downed || hp < 0.35f ? "bad" : hp < 0.7f ? "warn" : "good");
        r.Gear.Text = GearLine(c);
        r.Doing.Text = c.Downed ? "struck down" : c.Drafted || c.Task is ColonistTask.Fight or ColonistTask.Flee ? c.Describe() : ColonistsWindow.Doing(c);
        bool on = c.IsLevy ? c.InSquad : c.Drafted;
        G.Retone(r.Doing, c.Downed ? "Bad" : on ? "Warn" : "Dim");
        if (r.Draft.On != on) r.Draft.On = on;
    }
}
