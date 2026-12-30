using System;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Industry;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Mending rites on the alchemy workshop's Inspect (docs/design/injuries.md, Mending rites): the rites asked for here and how
/// far each has got (waiting for a hauler, carried, lying in the circle, worked), and below them the asking: a colonist with
/// something to mend and a relic to spend, picked with ◄ ►. The colonist's own Health tab only says how its rite goes.
/// </summary>
public partial class InspectorWindow
{
    /// <summary>The colonist and the relic picked for a rite (by id; -1: the first offered).</summary>
    private int _ritePatient = -1, _riteRelic = -1;

    private void RiteRows(Room room)
    {
        var sim = _ui.Sim;
        if (room.Type.Id != "alchemy") return;
        int race = sim.Factions[room.Faction].Race;
        string circleName = Rites.CircleType.NameIn(race);
        Section("Mending rites");
        var circle = Rites.Circle(room);
        if (circle is null)
        {
            Note("•", $"Build its {circleName.ToLowerInvariant()} to work mending rites: a relic spent there makes a colonist whole, every lost part back.", "Faint");
            return;
        }
        foreach (var rite in sim.Rites.All.Where(r => r.Room == room.Id))
        {
            var patient = sim.Colonists.FirstOrDefault(c => c.Id == rite.Patient);
            var relic = sim.Relics.ById(rite.Relic);
            string stage = rite.Placed
                ? rite.Alchemist >= 0 ? "in the circle: the rite is being worked" : $"in the circle: waiting for an alchemist of {Balance.RiteAlchemy}+"
                : patient?.CarriedBy >= 0 ? "being carried to the circle" : rite.Carrier >= 0 ? "a hauler is coming to carry them" : "waiting for a hauler to carry them";
            var row = new HBoxContainer();
            row.AddChild(G.Text($"{patient?.Name ?? "?"} · «{relic?.Name}»", "Accent", expand: true));
            if (room.Faction == _ui.Me)
                row.AddChild(G.Button(" Call off ", () => _ui.Tool.Issue(new Colony.Core.Commands.CancelRite(rite.Relic)), "Keep the relic; the colonist gets up", "Ghost"));
            Content.AddChild(row);
            Note(rite.Placed ? "◊" : "»", stage, rite.Placed ? "Good" : "Dim");
        }
        if (room.Faction != _ui.Me) return;

        var patients = _ui.Mine.Where(c => !c.IsFolk && !c.IsMachine && !c.IsCaptive && Rites.HasToMend(c) && sim.Rites.OfPatient(c.Id) is null)
            .OrderByDescending(c => c.Injuries.Lost != 0 || c.Injuries.Shattered != 0).ThenBy(c => c.Id).ToList();
        var relics = sim.Relics.All.Where(r => Colony.Core.Relics.Relics.HeldBy(r, room.Faction) && sim.Rites.OfRelic(r.Id) is null)
            .OrderBy(r => r.Rarity).ThenBy(r => r.Id).ToList();
        if (patients.Count == 0) { Note("•", "Nobody needs mending.", "Faint"); return; }
        if (relics.Count == 0) { Note("•", "The colony holds no relic to spare: a rite spends one, gone for good.", "Faint"); return; }
        int pi = Math.Max(0, patients.FindIndex(c => c.Id == _ritePatient)), ri = Math.Max(0, relics.FindIndex(r => r.Id == _riteRelic));
        var who = patients[pi];
        var what = relics[ri];
        _ritePatient = who.Id;
        _riteRelic = what.Id;

        string hurt = who.Injuries.Lost != 0 || who.Injuries.Shattered != 0 ? "lost or crooked parts" : who.Injuries.Wounds.Count > 0 ? G.Plural(who.Injuries.Wounds.Count, "wound") : "short of blood";
        Picker("Mend", $"{who.Name} · {hurt}", patients.Count, by => _ritePatient = patients[(pi + by + patients.Count) % patients.Count].Id);
        Picker("Spend", $"«{what.Name}» · {what.Rarity.ToString().ToLowerInvariant()}", relics.Count, by => _riteRelic = relics[(ri + by + relics.Count) % relics.Count].Id);
        var go = new HBoxContainer();
        go.AddChild(G.Spacer());
        var cell = circle.Cells.First();
        go.AddChild(G.Button(" Begin the rite ", () => _ui.Tool.Issue(new Colony.Core.Commands.AskRite(what.Id, who.Id, cell)),
            $"A hauler carries {who.Name} to the {circleName.ToLowerInvariant()} and lays them in it; an alchemist of {Balance.RiteAlchemy}+ then spends «{what.Name}» (gone for good) to make them whole"));
        Content.AddChild(go);
    }

    /// <summary>A row: a label, ◄ the choice ►.</summary>
    private void Picker(string label, string value, int count, Action<int> step)
    {
        var row = new HBoxContainer();
        row.AddChild(G.Text(label, "Dim", cols: 8));
        if (count > 1) row.AddChild(G.Button("◄", () => { step(-1); _refreshNow = true; }, "The one before", "Ghost"));
        var v = G.Text(value, "Hi", expand: true, align: HorizontalAlignment.Center);
        v.ClipText = true;
        row.AddChild(v);
        if (count > 1) row.AddChild(G.Button("►", () => { step(1); _refreshNow = true; }, "The next one", "Ghost"));
        Content.AddChild(row);
    }
}
