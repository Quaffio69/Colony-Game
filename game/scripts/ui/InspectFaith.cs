using System;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Lore;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Inspect on a temple (docs/design/culture.md, Faith): the god it is dedicated to, with its sigil, the offerings its crates
/// ask for and the believers in its sphere; for its owner, a button per god the colony knows to dedicate (or turn) it.
/// </summary>
public partial class InspectorWindow
{
    private void TemplePanel(FolkSite s, bool mine)
    {
        var sim = _ui.Sim;
        var room = s.Room;
        var faith = sim.Faith;
        int faction = room.Faction, race = sim.Factions[faction].Race;
        int god = faith.DedicationOf(room.Id);
        Section(god < 0 ? "Its god · none" : $"Its god · {Faith.Cap(faith.NameOf(god, race))}");
        if (god >= 0)
        {
            var def = faith.God(god);
            string tone = FaithWindow.Tone(def.Domain);
            foreach (var line in FaithWindow.Sigil(def.Domain)) Content.AddChild(G.Text(line, tone, align: HorizontalAlignment.Center, expand: true));
            Content.AddChild(G.Para($"Dedicated to {def.NameIn(race)}, god of {def.RealmIn(race)} ({def.Temper}). It draws the champions living in its sphere to its god, " +
                                    $"and burns up to {Balance.SacrificePerDay} of the god's offerings from its crates each day ({Balance.SacrificeOfferings} {room.Type.Culture!.Good.Name.ToLowerInvariant()} each).", "Dim"));
            var want = Faith.SacrificeFor(sim, def);
            KV("Offerings", string.Join(", ", def.Sacrifices.Select(x => x.Item.Name.ToLowerInvariant())), "hi",
                $"What {def.NameIn(race)} takes. Its crates ask for the first of them your colony holds (now {want.Name.ToLowerInvariant()}).");
            int held = faith.Believers(sim, faction, god).Count();
            KV("Believers", $"{held} in {sim.Factions[faction].Name}", "accent");
            KV("Its regard", faith.Regard(faction, god), "dim", "How the god regards the colony. What it gives in return, it keeps to itself.");
            string folkName = Colony.Core.Industry.Catalog.Race(race).FolkPlural.ToLowerInvariant();
            if (def.WantsFolk)
            {
                var (given, refused) = faith.FolkAnswers(faction);
                KV("Asks for folk", given + refused == 0 ? "not yet" : $"given {given}, refused {refused}", "warn",
                    $"{Faith.Cap(def.NameIn(race))} asks now and then for {folkName} given to it alive, more each time it is given. Refused, it is angered.");
            }
            if (faith.DemandOf(faction) is { } ask && ask.Temple == room.Id)
            {
                long days = Math.Max(0, (ask.Due - sim.Tick + Balance.Day - 1) / Balance.Day);
                Note("†", $"{Faith.Cap(faith.NameOf(ask.God, race))} asks for {ask.Count} {folkName}, given to it alive ({G.Plural((int)days, "day")} left to answer; unanswered, it is refused).", "Bad");
                if (mine)
                {
                    var tcell = room.Cells.First();
                    int housed = sim.Factions[faction].Folk.Housed;
                    var row = new HBoxContainer();
                    var give = G.Button($" Give {ask.Count} {folkName} ", () => _ui.Tool.Issue(new Colony.Core.Commands.AnswerGod(tcell, true)),
                        housed < ask.Count ? $"Your halls hold only {housed}" : $"Taken from the halls nearest the temple. The god is sated a while; your champions who hold other gods are afraid, and peoples who hold other gods think worse of you", "Primary");
                    give.Disabled = housed < ask.Count;
                    row.AddChild(give);
                    row.AddChild(G.Button(" Refuse ", () => _ui.Tool.Issue(new Colony.Core.Commands.AnswerGod(tcell, false)), "The god is angered: its favour is lost", "Ghost"));
                    Content.AddChild(row);
                }
            }
        }
        else Note("†", "Dedicate it to a god your colony knows: its sphere is drawn to that god, and its crates take the god's offerings.", "Warn");
        if (!mine) return;
        var cell = room.Cells.First();
        var flow = new HFlowContainer();
        foreach (int g in faith.KnownGods(faction))
        {
            if (g == god) continue;
            var def = faith.God(g);
            int k = g;
            string tip = god < 0
                ? $"Dedicate it to {def.NameIn(race)}, god of {def.RealmIn(race)}"
                : $"Turn it to {def.NameIn(race)}, god of {def.RealmIn(race)}: the {room.Store} {room.Type.Culture!.Good.Name.ToLowerInvariant()} in its store are cast out";
            flow.AddChild(G.Button($" {Faith.Cap(def.NameIn(race))} ", () => _ui.Tool.Issue(new Colony.Core.Commands.Dedicate(cell, k)), tip, god < 0 ? "Primary" : "Ghost"));
        }
        if (god >= 0) flow.AddChild(G.Button(" To none ", () => _ui.Tool.Issue(new Colony.Core.Commands.Dedicate(cell, -1)), "Dedicate it to no god", "Ghost"));
        if (flow.GetChildCount() > 0) { Content.AddChild(G.Gap(0.3f)); Content.AddChild(flow); }
        int unknown = faith.Pantheon.Count - faith.KnownGods(faction).Count();
        if (unknown > 0) Content.AddChild(G.Para($"{G.Plural(unknown, "god")} of the world {(unknown == 1 ? "is" : "are")} unknown to your colony: newcomers or a pact may bring word.", "Faint"));
    }
}
