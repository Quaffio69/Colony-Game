using System;
using System.Linq;
using Colony.Core;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Relics;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Every relic known in the world (Stats, beside the Peoples), tracked wherever it goes: yours first, then those abroad and
/// those lying loose, each named in its rarity's colour with its kind, quality, worth and where it is (Look finds it).
/// Its traits read as their powers once understood, else as their omens. Yours can be handed to the selected colonist,
/// laid in the selected room (a bed in a home, an idol or anything else enshrined in a monument) or given back to the
/// people who made it. Your monuments that can make relics are listed with a Commission button.
/// </summary>
public partial class RelicsWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private string _shown = "";
    private int _handing = -1; // the relic whose "Hand to" list is open

    public RelicsWindow(GameUi ui) : base("relics", "Relics", "†", "accent", "")
    {
        _ui = ui;
        MinCols = 52;
        Default = new WindowState { X = 6, Y = 4, W = 66, H = 28 };
    }
    public RelicsWindow() : this(null!) { }

    protected override void Build() => _shown = "";

    public static Color RarityColor(Rarity r) => new(RelicData.RarityColor(r));

    public override void Tick()
    {
        var sim = _ui.Sim;
        var sel = _ui.Main.Selection.Current;
        string key = $"{sim.Relics.Version}|{sim.Tick / 120}|{_ui.Me}|{sel}|{sim.Rooms.Version}";
        if (key == _shown) return;
        _shown = key;
        Rebuild(sim);
    }

    private void Rebuild(ColonySim sim)
    {
        G.Clear(Content);
        int me = _ui.Me;
        // Loose relics nobody has seen (in an unvisited sky keep, under the fog) are not known yet.
        var all = sim.Relics.All.Where(r => r.Place != RelicPlace.Lost && !(r.Place == RelicPlace.Ground && Veil.Hides(sim.World, r.Cell))).ToList();
        string counts = string.Join(", ", Enum.GetValues<Rarity>().Reverse().Select(r => (r, n: all.Count(x => x.Rarity == r))).Where(x => x.n > 0).Select(x => $"{x.n} {RelicData.RarityName(x.r).ToLowerInvariant()}"));
        Content.AddChild(G.Para(all.Count == 0
            ? "No relics are known in the world yet. A monument of rank II or more makes them: appoint a skilled keeper and commission one below. The peoples make theirs too."
            : $"{G.Plural(all.Count, "relic", "relics")} known in the world ({counts}). Named things made once, by skilled hands at monuments: their powers work for whoever bears them, and peoples covet those of their own making. " +
              "A relic's powers show themselves over the days your colony holds it.", "Dim"));
        Commissions(sim, me);
        var mine = all.Where(r => Relics.HeldBy(r, me)).ToList();
        Section(sim, me, "Yours", mine);
        Section(sim, me, "Lying loose", all.Where(r => r.Place == RelicPlace.Ground).ToList());
        Section(sim, me, "Abroad", all.Where(r => !mine.Contains(r) && r.Place != RelicPlace.Ground).ToList());
    }

    private void Section(ColonySim sim, int me, string title, System.Collections.Generic.List<Relic> relics)
    {
        if (relics.Count == 0) return;
        Content.AddChild(G.Gap(0.5f));
        Content.AddChild(new GlyphSection($"{title} ({relics.Count})"));
        foreach (var r in relics.OrderByDescending(r => r.Rarity).ThenByDescending(r => r.Worth).ThenBy(r => r.Id)) Row(sim, me, r);
    }

    /// <summary>A label in a rarity's colour.</summary>
    public static Label Named(Relic r, bool bold = true, bool expand = false)
    {
        var l = G.Text($"«{r.Name}»", "Text", bold: bold, expand: expand);
        l.AddThemeColorOverride("font_color", RarityColor(r.Rarity));
        return l;
    }

    private void Row(ColonySim sim, int me, Relic r)
    {
        int race = sim.Factions[me].Race;
        var head = new HBoxContainer();
        head.AddChild(new GlyphChip(r.Def.Glyph, RarityColor(r.Rarity)));
        head.AddChild(G.Text(" ", "Dim"));
        head.AddChild(Named(r, expand: true));
        if (sim.Relics.Position(sim, r) is { } at)
            head.AddChild(G.Button(" Look ", () =>
            {
                _ui.Main.FocusOn(at);
                if (r.Place == RelicPlace.Bearer && sim.Colonists.FirstOrDefault(c => c.Id == r.Holder) is { } bearer) _ui.Main.Selection.Select(new PickColonist(bearer));
            }, "Find it on the map"));
        if (Relics.HeldBy(r, me)) Actions(sim, me, r, head);
        Content.AddChild(head);
        if (_handing == r.Id && Relics.HeldBy(r, me)) Bearers(sim, me, r);
        string whose = r.OriginCiv >= 0 ? $" of {sim.Civs.All[r.OriginCiv].Name}" : r.OriginFaction >= 0 && r.OriginFaction < sim.Factions.Count ? $" of {sim.Factions[r.OriginFaction].Name}" : "";
        Content.AddChild(G.Para($"    {("aeiou".Contains(r.Describe(race)[0]) ? "An" : "A")} {r.Describe(race)} made by {r.Maker}{whose}, worth {r.Worth} marks{(r.Felled > 0 ? $"; {r.Felled} felled by it" : "")}. {Capital(sim.Relics.Where(sim, r))}.", "Faint"));
        for (int i = 0; i < r.Traits.Count; i++)
        {
            var (t, s) = r.Traits[i];
            var def = RelicData.TraitOf(t);
            bool known = i < r.Revealed;
            bool strange = RelicData.MythicOnly(t);
            var line = known
                ? G.Para($"    {(strange ? "✶" : "•")} {def.Name}{(def.Binary ? "" : " " + RelicData.Numeral(s))}: {def.Does(s)}", strange ? "Accent" : "Good")
                : G.Para($"    ◦ {def.Omen}", "Faint");
            if (!known) line.MouseFilter = Control.MouseFilterEnum.Pass;
            if (!known) line.WithTip(Relics.HeldBy(r, me) ? "A power not yet understood: it shows itself over the days your colony holds it" : "A power nobody outside its holders understands");
            Content.AddChild(line);
        }
        if (r.Story.Count > 1)
        {
            var story = G.Para($"    {r.Story[^1]}", "Faint");
            story.MouseFilter = Control.MouseFilterEnum.Pass;
            story.WithTip(string.Join("\n", r.Story));
            Content.AddChild(story);
        }
    }

    private static string Capital(string s) => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;

    /// <summary>Hand it to the selected colonist, lay it in the selected room, give it back to its makers.</summary>
    private void Actions(ColonySim sim, int me, Relic r, HBoxContainer row)
    {
        int id = r.Id;
        var sel = _ui.Main.Selection.Current;
        if (sel is PickColonist { Colonist: var c } && c.Faction == me && !(r.Place == RelicPlace.Bearer && r.Holder == c.Id))
            row.AddChild(G.Button($" Hand to {c.Name} ", () => Send(new HandRelic(id, c.Id)), $"{c.Name} bears it: its powers work for them"));
        else if (sel is PickRoom { Room: var room } && room.Faction == me && !(r.Place == RelicPlace.Room && r.Holder == room.Id))
        {
            var cell = room.Cells.First();
            string verb = r.Def.Slot == RelicSlot.Installed ? "Set" : "Enshrine";
            row.AddChild(G.Button($" {verb} in {room.Name} ", () => Send(new KeepRelic(id, cell)),
                r.Kind == RelicKind.Bed ? "A bed works for those who live in the home it is set in"
                : r.Def.Slot == RelicSlot.Installed ? "An idol works in the room it is set in (best a monument)"
                : "Enshrined in a monument, it adds to its grandeur (a wider sphere); its powers rest"));
        }
        bool open = _handing == id;
        row.AddChild(G.Button(open ? " Hand to ▴ " : " Hand to… ", () => { _handing = open ? -1 : id; _shown = ""; },
            "Choose which of your champions bears it (or select a room to lay it there)"));
        if (r.OriginCiv >= 0 && sim.Civs.All[r.OriginCiv] is { Gone: false } makers && !sim.Civs.Wars.AtWar(sim, me, makers.Faction))
        {
            int civ = makers.Id;
            row.AddChild(G.Button(" Give back ", () => Send(new GiveRelic(id, civ)), $"Give it back to {makers.Name}, its makers: they warm to you greatly, and let go their grudge over it"));
        }
    }

    /// <summary>The relic's "Hand to" list: every champion of yours who can bear it (what each bears already, its best
    /// skill at arms), a click hands it over.</summary>
    private void Bearers(ColonySim sim, int me, Relic r)
    {
        int id = r.Id;
        var who = sim.Colonists.Where(c => c.Faction == me && Relics.CanBear(sim, c)).OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
        if (who.Count == 0)
        {
            Content.AddChild(G.Para("    None of your colonists can bear a relic now (folk, machines, children, captives and the struck down can't).", "Faint"));
            return;
        }
        var flow = new HFlowContainer();
        flow.AddChild(G.Text("    ", "Dim"));
        foreach (var c in who)
        {
            if (r.Place == RelicPlace.Bearer && r.Holder == c.Id) continue;
            int cid = c.Id;
            var borne = sim.Relics.BorneBy(c.Id).Select(x => $"«{x.Name}»").ToList();
            string tip = $"{c.Name} bears it: its powers work for them" + (borne.Count > 0 ? $"\nBears already: {string.Join(", ", borne)}" : "");
            flow.AddChild(G.Button($" {c.Name}{(borne.Count > 0 ? $" ({borne.Count})" : "")} ", () => { _handing = -1; Send(new HandRelic(id, cid)); }, tip));
        }
        Content.AddChild(flow);
    }

    private void Send(Command c)
    {
        _ui.Tool.Issue(c);
        _shown = "";
    }

    /// <summary>Your monuments that make relics: what each makes, and a Commission button (or why not yet).</summary>
    private void Commissions(ColonySim sim, int me)
    {
        var rooms = sim.Rooms.All.Where(r => r.Faction == me && r.Type.Culture is { } k && RelicData.MadeAt(k.Id).Any()).OrderBy(r => r.Id).ToList();
        if (rooms.Count == 0) return;
        Content.AddChild(G.Gap(0.5f));
        Content.AddChild(new GlyphSection("Commissions"));
        int race = sim.Factions[me].Race;
        foreach (var room in rooms)
        {
            var kind = room.Type.Culture!;
            var row = new HBoxContainer();
            row.AddChild(new GlyphChip(kind.Glyph, "accent"));
            row.AddChild(G.Text($" {room.Name} {Culture.Numeral(room.MonumentRank)}", "Text", bold: true, cols: 26));
            string makes = string.Join(", ", RelicData.MadeAt(kind.Id).Select(k => k.NameIn(race).ToLowerInvariant()));
            if (sim.Relics.CommissionAt(room.Id) is { } c)
            {
                string who = sim.Colonists.FirstOrDefault(x => x.Id == c.Keeper)?.Name ?? "its keeper";
                row.AddChild(G.Text($"{who} is at work (done on the {Colony.Core.Lore.Calendar.Date(c.Due, Catalog.Skin)})", "Good", expand: true));
            }
            else
            {
                row.AddChild(G.Text($"makes {makes}", "Faint", expand: true));
                string? why = sim.Relics.CommissionBlock(sim, room, me);
                var cell = room.Cells.First();
                var b = G.Button($" Commission ({Relics.Cost(room.MonumentRank)}) ", () => Send(new CommissionRelic(cell)),
                    why ?? $"Its keeper makes a relic ({makes}) in {Balance.RelicWorkDays} days, for {Relics.Cost(room.MonumentRank)} {kind.Good.Name.ToLowerInvariant()} from its store. " +
                           "The keeper's learning and the monument's rank make it finer and rarer");
                b.Disabled = why != null;
                row.AddChild(b);
            }
            Content.AddChild(row);
        }
    }
}
