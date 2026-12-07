using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Items;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// M: the colony's fighters. Each colonist with health, gear and a draft switch; Draft all
/// (G) / Stand down; the squad tool (G again: click ground to march there).
/// </summary>
public partial class MilitaryWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private string _roster = "";
    private readonly List<(Colonist C, GlyphBar Health, Label Gear, Label Doing, GlyphSwitch Draft)> _rows = new();
    private VBoxContainer _people = null!;
    private Label _summary = null!;

    public MilitaryWindow(GameUi ui) : base("military", "Military", "♠", "bad", "M")
    {
        _ui = ui;
        MinCols = 64;
        Default = new WindowState { X = -94, Y = 2, W = 92, H = 22 };
    }
    public MilitaryWindow() : this(null!) { }

    protected override void Build()
    {
        var bar = new HBoxContainer();
        bar.AddChild(G.Button(" Draft all ", () => _ui.Tool.Issue(new SetDrafted(-1, true)), "Draft every grown colonist: they drop their work and fetch the best arms lying about (G)", "Primary"));
        bar.AddChild(G.Button(" Stand down ", () => { _ui.Tool.Issue(new SetDrafted(-1, false)); _ui.Tool.SquadOrders = false; }, "Everyone back to work, keeping their gear (Shift+G)"));
        bar.AddChild(G.Button(" Squad orders ", () => _ui.Tool.SquadOrders = true, "Click the ground: the drafted march there · RMB: done (G)"));
        bar.AddChild(G.Spacer());
        _summary = G.Text("", "Dim");
        bar.AddChild(_summary);
        Header.AddChild(bar);
        Header.AddChild(G.Gap(0.25f));
        _people = new VBoxContainer();
        Content.AddChild(new GlyphSection("Fighters"));
        Content.AddChild(_people);
        Footer.AddChild(G.Para("Gear: one weapon (spear: reach and pierce · bow: range · war axe: cleaves crowds · sword: fast, takes a shield), " +
                               "body armour (takes damage off every hit) and a shield (blocks some blows). Make them in carpentry, textiles and the forge.", "Faint"));
        _roster = "";
    }

    public override void Tick()
    {
        var mine = _ui.Mine.Where(c => !c.IsChild && !c.IsCaptive).ToList(); // captives never bear arms
        string roster = string.Join(",", mine.Select(c => c.Id)) + "/" + _ui.Me;
        if (roster != _roster)
        {
            _roster = roster;
            BuildPeople(mine);
        }
        foreach (var r in _rows) Update(r);
        int drafted = mine.Count(c => c.Drafted), down = mine.Count(c => c.Downed);
        _summary.Text = $"{drafted}/{mine.Count} drafted" + (down > 0 ? $" · {down} down" : "") + (_ui.Sim.Deaths > 0 ? $" · {_ui.Sim.Deaths} dead" : "");
    }

    private void BuildPeople(List<Colonist> mine)
    {
        G.Clear(_people);
        _rows.Clear();
        var heads = new HBoxContainer();
        heads.AddChild(G.Text("", cols: 2));
        heads.AddChild(G.Text("Name", "Faint", cols: 13));
        heads.AddChild(G.Text("Health", "Faint", cols: 11));
        heads.AddChild(G.Text("Gear", "Faint", cols: 30));
        heads.AddChild(G.Text("Doing", "Faint", expand: true));
        _people.AddChild(heads);
        foreach (var c in mine)
        {
            var colonist = c;
            var row = new GlyphRow { Clickable = true };
            row.AddChild(new GlyphChip(c.NoNeeds ? "◘" : "☺", GlyphTheme.Person(c.Id)));
            row.AddChild(G.Text(" ", cols: 1));
            row.AddChild(G.Text(c.Name, "Text", cols: 13));
            var health = new GlyphBar(1, 10);
            row.AddChild(health);
            row.AddChild(G.Text(" ", cols: 1));
            var gear = Clip(G.Text("", "Dim", cols: 30));
            row.AddChild(gear);
            var doing = Clip(G.Text("", "Dim", cols: 22, expand: true));
            row.AddChild(doing);
            var draft = new GlyphSwitch("", c.Drafted, on => _ui.Tool.Issue(new SetDrafted(colonist.Id, on)));
            row.AddChild(draft);
            row.Pressed += () => { _ui.Main.FocusOn(colonist.Position); _ui.Main.Selection.Select(new PickColonist(colonist)); };
            row.MouseEntered += () => GlyphStatus.Tip = $"{colonist.Name}: {colonist.Describe()} · {GearLine(colonist, full: true)} · click to find";
            row.MouseExited += () => GlyphStatus.Tip = null;
            _people.AddChild(row);
            _rows.Add((c, health, gear, doing, draft));
        }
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
        float hp = c.Health / (float)Colonist.MaxHealth;
        r.Health.Set(hp, c.Downed ? "down" : $"{c.Health}", c.Downed || hp < 0.35f ? "bad" : hp < 0.7f ? "warn" : "good");
        r.Gear.Text = GearLine(c);
        r.Doing.Text = c.Downed ? "struck down" : c.Drafted || c.Task is ColonistTask.Fight or ColonistTask.Flee ? c.Describe() : ColonistsWindow.Doing(c);
        G.Retone(r.Doing, c.Downed ? "Bad" : c.Drafted ? "Warn" : "Dim");
        if (r.Draft.On != c.Drafted) r.Draft.On = c.Drafted;
    }
}
