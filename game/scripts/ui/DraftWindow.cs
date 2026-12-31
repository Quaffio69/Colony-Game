using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.World;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// G: the draft window (docs/design/combat.md, Drafting). One place to call people to arms: the champions with a draft switch
/// each, and every hall with its folk, the levy it raises (− + by one, its usual share, all of them, none) and whether that levy
/// marches with the squad. Everything is one command (<see cref="SetDrafted"/>, <see cref="MusterHall"/>); Squad orders hands
/// over to the squad tool (click ground to march, an animal or foe to attack; G again ends it).
/// </summary>
public partial class DraftWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private string _roster = "";
    private Label _summary = null!;
    private VBoxContainer _champions = null!, _halls = null!;
    private readonly List<(Colonist C, GlyphSwitch Draft, Label Doing)> _people = new();
    private readonly List<(FolkDistrict D, Label Folk, Label Levy, Label Out, GlyphSwitch March)> _rows = new();

    public DraftWindow(GameUi ui) : base("draft", "Draft", "♠", "bad", "G")
    {
        _ui = ui;
        MinCols = 60;
        MinRows = 14;
        Default = new WindowState { X = 24, Y = 4, W = 84, H = 30 };
    }
    public DraftWindow() : this(null!) { }

    private Folk MyFolk => _ui.Sim.Factions[Math.Clamp(_ui.Me, 0, _ui.Sim.Factions.Count - 1)].Folk;

    protected override void Build()
    {
        var bar = new HBoxContainer();
        bar.AddChild(G.Button(" Draft everyone ", () => _ui.Tool.Issue(new SetDrafted(-1, true)),
            "Every grown champion and every levy under arms takes up arms and joins the squad; levies the halls raise from now on step out ready to march", "Primary"));
        bar.AddChild(G.Button(" Call every hall ", () => _ui.Tool.Issue(new MusterHall(new TilePos(-1, -1, -1), -2, true)),
            $"Each hall raises its usual share (one in {Balance.FolkPerLevy} of its folk) and they march with the squad"));
        bar.AddChild(G.Button(" Stand all down ", () =>
        {
            _ui.Tool.Issue(new SetDrafted(-1, false));
            _ui.Tool.SquadOrders = false;
        }, "Champions back to work; levies at ease at their halls (Shift+G)", "Ghost"));
        bar.AddChild(G.Spacer());
        bar.AddChild(G.Button(" Squad orders ► ", () =>
        {
            _ui.Tool.SquadOrders = true;
            Close();
        }, "Click the ground: the squad marches there · click an animal or foe: attack it · G or RMB: done", "Primary"));
        Header.AddChild(bar);
        _summary = G.Text("", "Dim");
        Header.AddChild(_summary);
        _champions = new VBoxContainer();
        _halls = new VBoxContainer();
        Content.AddChild(new GlyphSection("Halls: their levies"));
        Content.AddChild(_halls);
        Content.AddChild(new GlyphSection("Champions"));
        Content.AddChild(_champions);
        Footer.AddChild(G.Para("Levies are folk of a hall under arms: frail but many, armed from the stores. A hall's March switch sends its levy " +
                               "with the squad (and those it raises later); off, they wait at ease at the hall. The full roster is in Military (M).", "Faint"));
        _roster = "";
    }

    public override void Tick()
    {
        var sim = _ui.Sim;
        var mine = _ui.Mine.Where(c => !c.IsChild && !c.IsCaptive && !c.IsMachine).OrderBy(c => c.Id).ToList();
        var halls = MyFolk.Districts.ToList();
        string roster = string.Join(",", mine.Select(c => c.Id)) + "|" + string.Join(",", halls.Select(d => d.Room.Id)) + "/" + _ui.Me;
        if (roster != _roster)
        {
            _roster = roster;
            BuildHalls(halls);
            BuildChampions(mine);
        }
        foreach (var (c, draft, doing) in _people)
        {
            if (draft.On != c.Drafted) draft.On = c.Drafted;
            doing.Text = c.Downed ? "struck down" : c.Drafted ? c.Describe() : ColonistsWindow.Doing(c);
        }
        foreach (var (d, folk, levy, out_, march) in _rows)
        {
            folk.Text = $"{d.Count} folk";
            levy.Text = $" {d.LevySetting} ";
            out_.Text = d.LeviesOut == 0 ? (d.LevySetting == 0 ? "none raised" : "stepping out") : $"{d.LeviesOut} under arms";
            if (march.On != d.Squad) march.On = d.Squad;
        }
        var levies = sim.Colonists.Where(c => c.Faction == _ui.Me && c.IsLevy && !c.Dead && !c.IsCaptive).ToList();
        int drafted = mine.Count(c => c.Drafted), squad = levies.Count(c => c.InSquad);
        _summary.Text = $"{drafted}/{mine.Count} champions drafted · {squad}/{levies.Count} levies with the squad" +
                        (_ui.Tool.SquadOrders ? " · giving squad orders" : "");
    }

    private void BuildHalls(List<FolkDistrict> halls)
    {
        G.Clear(_halls);
        _rows.Clear();
        if (halls.Count == 0)
        {
            _halls.AddChild(G.Text("No halls: folk live in halls (Orders ▸ Zones ▸ Hall), and a hall raises levies from its folk", "Faint"));
            return;
        }
        var heads = new HBoxContainer();
        heads.AddChild(G.Text("Hall", "Faint", cols: 20));
        heads.AddChild(G.Text("Folk", "Faint", cols: 9));
        heads.AddChild(G.Text("Levy", "Faint", cols: 30));
        heads.AddChild(G.Text("", "Faint", expand: true));
        heads.AddChild(G.Text("March", "Faint", cols: 6));
        _halls.AddChild(heads);
        foreach (var d in halls.OrderBy(d => d.Room.Id))
        {
            var hall = d;
            var cell = hall.Room.Spot;
            var row = new GlyphRow { Clickable = true };
            row.AddChild(G.Text(hall.Room.Name, "Text", cols: 20));
            var folk = G.Text("", "Dim", cols: 9);
            row.AddChild(folk);
            void Set(int n) => _ui.Tool.Issue(new MusterHall(cell, n, hall.Squad));
            row.AddChild(G.Button("−", () => Set(Math.Max(0, hall.LevySetting - 1)), "One levy fewer", "Ghost"));
            var levy = G.Text("", "Hi", align: HorizontalAlignment.Center, cols: 5);
            row.AddChild(levy);
            row.AddChild(G.Button("+", () => Set(Math.Min(hall.Count, hall.LevySetting + 1)), "One levy more", "Ghost"));
            row.AddChild(G.Button("share", () => Set(-2), $"Its usual share: one in {Balance.FolkPerLevy} of its folk", "Ghost"));
            row.AddChild(G.Button("all", () => Set(hall.Count), "Every folk of the hall under arms (its work stops while they fight)", "Ghost"));
            row.AddChild(G.Button("none", () => Set(0), "Its levy goes home", "Ghost"));
            var out_ = G.Text("", "Dim", expand: true);
            row.AddChild(out_);
            var march = new GlyphSwitch("", hall.Squad, on => _ui.Tool.Issue(new MusterHall(cell, -1, on)));
            row.AddChild(march);
            row.Pressed += () => _ui.Main.FocusOn(cell);
            row.MouseEntered += () => GlyphStatus.Tip = $"{hall.Room.Name}: {hall.Count} folk · levy {hall.LevySetting} ({hall.LeviesOut} under arms) · " +
                                                        (hall.Squad ? "they march with the squad" : "they wait at ease at the hall") + " · click to find";
            row.MouseExited += () => GlyphStatus.Tip = null;
            _halls.AddChild(row);
            _rows.Add((hall, folk, levy, out_, march));
        }
    }

    private void BuildChampions(List<Colonist> mine)
    {
        G.Clear(_champions);
        _people.Clear();
        if (mine.Count == 0)
        {
            _champions.AddChild(G.Text("No champions", "Faint"));
            return;
        }
        foreach (var c in mine)
        {
            var colonist = c;
            var row = new GlyphRow { Clickable = true };
            row.AddChild(new GlyphChip(c.NoNeeds ? "◘" : "☺", GlyphTheme.Person(c.Id)));
            row.AddChild(G.Text(" " + c.Name, "Text", cols: 16));
            var gear = G.Text(MilitaryWindow.GearLine(c), "Dim", cols: 26);
            gear.ClipText = true;
            row.AddChild(gear);
            var doing = G.Text("", "Dim", expand: true);
            doing.ClipText = true;
            row.AddChild(doing);
            var draft = new GlyphSwitch("", c.Drafted, on => _ui.Tool.Issue(new SetDrafted(colonist.Id, on)));
            row.AddChild(draft);
            row.Pressed += () => { _ui.Main.FocusOn(colonist.Position); _ui.Main.Selection.Select(new PickColonist(colonist)); };
            row.MouseEntered += () => GlyphStatus.Tip = $"{colonist.Name}: {MilitaryWindow.GearLine(colonist, full: true)} · click to find";
            row.MouseExited += () => GlyphStatus.Tip = null;
            _champions.AddChild(row);
            _people.Add((c, draft, doing));
        }
    }
}
