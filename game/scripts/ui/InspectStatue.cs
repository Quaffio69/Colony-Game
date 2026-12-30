using System;
using System.Linq;
using Colony.Core;
using Colony.Core.Lore;
using Colony.Core.Orders;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Inspect on a statue (docs/design/culture.md, Statues): a carved one shows its portrait in its stuff's colours on its
/// base, its title and the description in its carvers' voice; a planned one what it was asked to show.
/// </summary>
public partial class InspectorWindow
{
    private void StatuePanel(Statue s)
    {
        var sim = _ui.Sim;
        var d = s.Design;
        Title("Ω", Tools.Rgb(d.Stuff.Colour), d.Title, $"{(d.Size == StatueSize.Grand ? "a grand" : "a small")} {d.Stuff.Word} statue",
            "Carved by a colonist (Artistry); Shift+X over it takes it down (half its stuff comes back).");
        if (s.Faction != _ui.Me && s.Faction < sim.Factions.Count) Content.AddChild(G.Para($"Belongs to {sim.Factions[s.Faction].Name}.", "Warn"));
        Content.AddChild(new StatuePortrait(d, d.Size == StatueSize.Grand ? 22 : 16));
        Content.AddChild(G.Gap(0.3f));
        Content.AddChild(G.Para(d.Description, "Text"));
        Content.AddChild(G.Gap(0.3f));
        KV("Sculptor", d.Sculptor.Length > 0 ? d.Sculptor : "unknown", "dim");
        KV("Quality", Quality(d.Quality), "dim");
        if (d.Gem >= 0) KV("Gem", $"{Statues.Material(d.Gem).Word}, set {(d.GemSetting == 0 ? "as its eyes" : "in its base")}", "dim");
        else if (sim.Constructions.At(s.Cell) is { } garnish && Constructions.IsGarnish(garnish))
        {
            var (gem, setting, _) = Statues.DecodeGem(garnish.Material);
            KV("Gem", $"{Statues.Material(gem).Word} to be set {(setting == 0 ? "as its eyes" : "in its base")}", "warn", "Haulers bring the cut gems; a builder sets them");
        }
        if (s.Faction == _ui.Me || sim.Factions.Count <= 1) { TurnRow(s.Cell); MoveRow(s.Cell, s.Cell); }
    }

    /// <summary>Buttons that turn a statue (standing or planned) a quarter either way.</summary>
    private void TurnRow(Colony.Core.World.TilePos cell)
    {
        var row = new HBoxContainer();
        row.AddChild(G.Text("Facing", "Dim", cols: 12));
        row.AddChild(G.Button(" ↺ Turn ", () => _ui.Tool.Issue(new Colony.Core.Commands.TurnStatue(cell, -1)), "Turn it a quarter to the left"));
        row.AddChild(G.Text("", cols: 1));
        row.AddChild(G.Button(" Turn ↻ ", () => _ui.Tool.Issue(new Colony.Core.Commands.TurnStatue(cell, 1)), "Turn it a quarter to the right"));
        Content.AddChild(row);
    }

    private static string Quality(int q) => q switch { 0 => "rough", 1 => "plain", 2 => "fine", 3 => "superior", _ => "masterful" };

    /// <summary>A planned statue: its stuff and size, and the subject it was ordered to show (decided when it is carved).</summary>
    private void StatueOrderRows(Blueprint bp)
    {
        var sim = _ui.Sim;
        var (material, size) = Statues.Decode(bp.Material);
        var order = sim.Statues.OrderAt(bp.Cell);
        KV("Size", size == StatueSize.Grand ? "grand (its own model)" : "small", "dim");
        KV("Stuff", Statues.Materials[material].Word, "dim");
        string shows = order.Random ? "whatever the carver chooses" : StatueChoices.SubjectName(order.Subject).ToLowerInvariant();
        string which = StatueChoices.WhichName(sim, bp.Faction, order);
        KV("To show", which == "—" ? shows : $"{shows}: {which}", "dim",
            "What it shows, its pose, base and words are decided by the carver when the carving is done");
        var (gem, setting, _) = Statues.DecodeGem(bp.Material);
        if (gem >= 0) KV("Gem", $"{Statues.Material(gem).Word}, set {(setting == 0 ? "as its eyes" : "in its base")} once carved", "dim");
        if (bp.Faction == _ui.Me || sim.Factions.Count <= 1) TurnRow(bp.Cell);
    }
}
