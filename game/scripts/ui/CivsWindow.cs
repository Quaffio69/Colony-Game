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
/// halls, champions), each with a button to look at it and one to trade with it (the Trade window). Civilizations are
/// run by their own rules (<see cref="CivRules"/>); diplomacy comes later.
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
        string key = $"{sim.Civs.Version}|{_ui.Me}|{sim.Factions[_ui.Me].Race}|{sim.Tick / 200}";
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
        Content.AddChild(G.Para($"{G.Plural(sim.Civs.All.Count, "people", "peoples")} share the world ({sim.Civs.Settings.Difficulty.ToString().ToLowerInvariant()}): civilizations led by champions, of many sites grown round a {Catalog.Race(sim.Factions[me].Race).Monument.ToLowerInvariant()}, and wild folk in lone sites. Their culture presses on yours where their spheres reach; trade with any site that doesn't hate you.", "Dim"));
        foreach (var civ in sim.Civs.All)
        {
            Content.AddChild(G.Gap(0.5f));
            var race = Catalog.Race(civ.Race);
            var stance = civ.Stance(sim, me);
            int opinion = civ.Opinion(sim, me);
            var head = new HBoxContainer();
            head.AddChild(new GlyphChip("⌂", RaceColor(civ.Race)));
            head.AddChild(G.Text(" " + civ.Name, "Hi", bold: true, expand: true));
            var stanceLabel = G.Text(Civilization.StanceName(stance), Tone(stance), bold: true);
            stanceLabel.MouseFilter = Control.MouseFilterEnum.Pass;
            stanceLabel.WithTip($"How {civ.Name} regards you: {opinion:+0;−0;0} (from −100 to +100). Its people's feeling for {Catalog.Race(sim.Factions[me].Race).Colonists.ToLowerInvariant()}, its own temper, and friction where your cultures meet.");
            head.AddChild(stanceLabel);
            Content.AddChild(head);
            int folk = civ.FolkCount(sim);
            int champions = civ.Sites.Sum(s => s.Champions.Count);
            Content.AddChild(G.Para(civ.Wild
                ? $"Wild {race.FolkPlural.ToLowerInvariant()} with nobody to lead them: {G.Plural(civ.Sites.Count, "lone site", "lone sites")}, {folk} in all. {civ.People.About}"
                : $"{race.Colonists} leading their {race.FolkPlural.ToLowerInvariant()}: {G.Plural(champions, "champion", "champions")}, {G.Plural(civ.Sites.Count, "site", "sites")}, {folk} {race.FolkPlural.ToLowerInvariant()}. " +
                  $"Pride {Lean(civ.Pride)}, spreading {Lean(civ.Expansion)}, open to others {Lean(civ.Openness)}.", "Faint"));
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
                row.AddChild(G.Text($"{site.Folk(sim)} folk, {G.Plural(site.Halls(sim).Count, "hall", "halls")}" + (site.Champions.Count > 0 ? $", {G.Plural(site.Champions.Count, "champion", "champions")}" : ""), "Dim", expand: true));
                var at = site.Center;
                int siteId = site.Id;
                var tradeButton = G.Button(" Trade ", () => (_ui.Window("trade") as TradeWindow)?.TradeWith(siteId),
                    stance == CivStance.Hostile ? $"{civ.Name} will not trade with you" : $"Trade with {site.Name}: its wares, its prices, a caravan to your depot");
                tradeButton.Disabled = stance == CivStance.Hostile;
                row.AddChild(tradeButton);
                row.AddChild(G.Button(" Look ", () => _ui.Main.FocusOn(at), $"{site.Name}: {Bearing(sim, me, at)} of your landing. Founded on day {site.FoundedDay - sim.Civs.Settings.Days + 1} " +
                                                                              "(days before you landed count back from 1)"));
                Content.AddChild(row);
            }
        }
    }

    private static string Lean(float v) => v switch { < 0.33f => "low", < 0.66f => "middling", _ => "high" };
}
