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
    }
}
