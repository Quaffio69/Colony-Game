using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core;
using Colony.Core.Lore;
using Colony.Core.Nature;

namespace ColonyGame.UI;

/// <summary>
/// What a statue can be asked to show, for the build menu's statue options and the dev sandbox: the subjects in order
/// (anything, a colonist, a moment, a god, a beast, a face from the carver's head) and, for each, the ones there are to
/// pick from (the colony's living champions, its chronicle, the pantheon, every beast), each with its name.
/// </summary>
public static class StatueChoices
{
    /// <summary>The subjects as the options step through them (null: anything, rolled when it is carved).</summary>
    public static readonly StatueSubject?[] Subjects = [null, StatueSubject.Colonist, StatueSubject.Moment, StatueSubject.God, StatueSubject.Animal, StatueSubject.Imagined];

    public static string SubjectName(StatueSubject? s) => s switch
    {
        null => "anything",
        StatueSubject.Colonist => "a colonist",
        StatueSubject.Moment => "a moment",
        StatueSubject.God => "a god",
        StatueSubject.Animal => "a beast",
        _ => "imagined",
    };

    /// <summary>The ones of a subject there are to pick from (id and name), in a steady order.</summary>
    public static List<(int Id, string Name)> Options(ColonySim sim, int faction, StatueSubject? s)
    {
        int race = (uint)faction < (uint)sim.Factions.Count ? sim.Factions[faction].Race : 0;
        return s switch
        {
            StatueSubject.Colonist => Statues.Living(sim, faction).OrderBy(c => c.Id).Select(c => (c.Id, c.Name)).ToList(),
            StatueSubject.Moment => sim.Chronicle.Of(faction).Select(e => (e.Id, e.Title)).ToList(),
            StatueSubject.God => Enumerable.Range(0, sim.Faith.Pantheon.Count).Select(g => (g, sim.Faith.NameOf(g, race))).ToList(),
            StatueSubject.Animal => Animals.All.Select(a => (a.Index, a.Name)).ToList(),
            _ => new List<(int, string)>(),
        };
    }

    /// <summary>The order after stepping its subject by <paramref name="by"/> (the carver's choice of which).</summary>
    public static StatueOrder StepSubject(StatueOrder o, int by)
    {
        int at = o.Random ? 0 : Math.Max(0, Array.IndexOf(Subjects, (StatueSubject?)o.Subject));
        var s = Subjects[(at + by + Subjects.Length) % Subjects.Length];
        return s is { } subject ? new StatueOrder(false, subject, -1) : StatueOrder.Any;
    }

    /// <summary>The order after stepping which one (through the carver's choice, -1, then each option).</summary>
    public static StatueOrder StepWhich(ColonySim sim, int faction, StatueOrder o, int by)
    {
        if (o.Random) return o;
        var list = Options(sim, faction, o.Subject);
        if (list.Count == 0) return o with { Ref = -1 };
        int at = o.Ref < 0 ? 0 : list.FindIndex(x => x.Id == o.Ref) + 1; // 0: the carver's choice
        at = (at + by + list.Count + 1) % (list.Count + 1);
        return o with { Ref = at == 0 ? -1 : list[at - 1].Id };
    }

    /// <summary>What an order's "which" reads as.</summary>
    public static string WhichName(ColonySim sim, int faction, StatueOrder o)
    {
        if (o.Random || o.Subject == StatueSubject.Imagined) return "—";
        if (o.Ref < 0) return "carver's choice";
        var hit = Options(sim, faction, o.Subject).FirstOrDefault(x => x.Id == o.Ref);
        return hit.Name ?? "gone";
    }
}
