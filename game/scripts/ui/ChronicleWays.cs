using System;
using System.Linq;
using Colony.Core;
using Colony.Core.Industry;
using Colony.Core.Lore;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The Chronicle's Ways tab (docs/design/culture.md, section 3): the colony's customs, one pair to a row with both ways as
/// buttons (the one kept lit; a click takes a way up with a voice, or forsakes the one kept, each an
/// <see cref="Colony.Core.Commands.AdoptWay"/>), how far the colony leans toward each by what it does, its holidays by date,
/// and how the peoples' ways sit with its own.
/// </summary>
public partial class ChronicleWindow
{
    private long _waysKey = long.MinValue;

    private void TickWays()
    {
        var sim = _ui.Sim;
        int me = Math.Clamp(_ui.Me, 0, sim.Factions.Count - 1);
        var f = sim.Factions[me];
        long day = sim.Tick / Balance.Day;
        long key = sim.Ways.Version * 31L + sim.Chronicle.Version * 1009L + day * 131071L + me * 7 + f.Race;
        for (int a = 0; a < Ways.AxisCount; a++) key = key * 17 + sim.Ways.LeanOf(me, a);
        if (key == _waysKey) return;
        _waysKey = key;
        _lastVersion = -1;
        G.Clear(Content);
        int race = f.Race;
        int voices = sim.Ways.Voices(sim, me), spent = sim.Ways.Spent(me), free = voices - spent;
        Content.AddChild(new GlyphSection($"The ways of {f.Name}"));
        Content.AddChild(G.Para($"{G.Plural(free, "voice")} to spare of {voices}. A colony takes up a way with a voice: it has one from its founding, and another " +
                                $"for each great moment of its history (★) and for every {Balance.WayNotablePerVoice} notable ones (♦). What it keeps doing, it takes to by itself.",
            free > 0 ? "Text" : "Dim"));
        string mood = Mood(sim, me);
        if (mood.Length > 0) Content.AddChild(G.Para(mood, "Bad"));
        Content.AddChild(G.Gap(0.3f));
        foreach (var axis in Ways.Axes) Axis(sim, me, race, axis, free);
        Holidays(sim, me, race);
        Peoples(sim, me, race);
    }

    private static string Mood(ColonySim sim, int me)
    {
        var parts = new System.Collections.Generic.List<string>();
        if (sim.Ways.Grieving(me, sim.Tick)) parts.Add($"grieving a death (−{Balance.GriefMood * 100:0}% mood)");
        if (sim.Ways.Sore(me, sim.Tick)) parts.Add($"sore over a forsaken way (−{Balance.WaySoreMood * 100:0}% mood)");
        return parts.Count == 0 ? "" : "Its people are " + string.Join(" and ", parts) + ".";
    }

    private void Axis(ColonySim sim, int me, int race, WayAxis axis, int free)
    {
        var kept = sim.Ways.Side(me, axis.Index);
        bool chosen = sim.Ways.ChosenOf(me, axis.Index);
        int lean = sim.Ways.LeanOf(me, axis.Index);
        var head = new HBoxContainer();
        head.AddChild(G.Text(axis.Name, "Hi", bold: true, cols: 12));
        head.AddChild(G.Text(LeanBar(lean) + "  ", "Faint", cols: 2 * Balance.WayDrift + 3)
            .WithTip($"How far the colony leans, by what it does: toward {axis.A.NameIn(race).ToLowerInvariant()} on the left, {axis.B.NameIn(race).ToLowerInvariant()} on the right. " +
                     $"At {Balance.WayDrift} it takes the way up by itself, if it keeps neither."));
        string status = kept == Way.None
            ? lean == 0 ? "neither kept" : $"leaning toward {Ways.Def(lean > 0 ? axis.A.Way : axis.B.Way).NameIn(race).ToLowerInvariant()} ({Math.Abs(lean)} of {Balance.WayDrift})"
            : chosen ? "taken up by choice (a voice)" : "taken to by custom";
        head.AddChild(G.Text(status, kept == Way.None ? "Faint" : "Dim", expand: true));
        Content.AddChild(head);
        var row = new HBoxContainer();
        row.AddChild(G.Text("", cols: 2));
        foreach (int side in new[] { 1, 2 })
        {
            var def = axis.Side(side);
            bool on = kept == def.Way;
            byte ax = (byte)axis.Index, sd = (byte)(on ? 0 : side);
            string act = on ? $"Click to forsake it: its people will be sore for {Balance.WaySoreDays} days{(chosen ? ", and its voice comes back" : "")}."
                : kept == Ways.Opposite(def.Way) ? $"Click to turn from {Ways.Def(kept).NameIn(race).ToLowerInvariant()} to this (its people will be sore{(chosen ? "" : "; it takes a voice")})."
                : free > 0 ? "Click to take it up with a voice." : "No voice to spare: a great moment of the colony's history gives another.";
            row.AddChild(G.Button($" {(on ? "♦" : "·")} {def.NameIn(race)} ", () => _ui.Tool.Issue(new Colony.Core.Commands.AdoptWay(ax, sd)),
                $"{def.NameIn(race)}\n{def.AboutIn(race)}\n{Ways.Effects(def.Way)}.\nHoliday: {def.HolidayIn(race)}, the {Calendar.Ordinal(def.Day)} of {Calendar.Season(def.Season, race)}.\n" +
                $"Leans a colony toward it: {Ways.Leans(def.Way)}.\n{act}", on ? "Primary" : "Ghost"));
        }
        Content.AddChild(row);
        Content.AddChild(G.Gap(0.2f));
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>The lean as a bar: toward the first way on the left, the second on the right.</summary>
    private static string LeanBar(int lean)
    {
        int n = Balance.WayDrift, l = Math.Max(0, lean), r = Math.Max(0, -lean);
        return new string('·', n - l) + new string('■', l) + "│" + new string('■', r) + new string('·', n - r);
    }

    private void Holidays(ColonySim sim, int me, int race)
    {
        var kept = Enumerable.Range(0, Ways.AxisCount).Select(a => sim.Ways.Side(me, a)).Where(w => w != Way.None)
            .Select(Ways.Def).OrderBy(d => d.Season * 100 + d.Day).ToList();
        Content.AddChild(G.Gap(0.2f));
        Content.AddChild(new GlyphSection($"Holidays · {kept.Count}"));
        if (kept.Count == 0)
        {
            Content.AddChild(G.Para("Each way kept brings a holiday, once a year: a merry day for the whole colony.", "Faint"));
            return;
        }
        var today = Calendar.Of(sim.Tick);
        int todayIndex = today.Season * Balance.SeasonDays + today.Day - 1;
        foreach (var d in kept)
        {
            int index = d.Season * Balance.SeasonDays + d.Day - 1;
            int until = (index - todayIndex + Calendar.YearDays) % Calendar.YearDays;
            string when = until == 0 ? "today" : until == 1 ? "tomorrow" : $"in {until} days";
            Content.AddChild(G.Row(new GlyphChip("☼", until == 0 ? "accent" : "faint"),
                G.Text(Capital(d.HolidayIn(race)), until == 0 ? "Accent" : "Text", cols: 30),
                G.Text($"the {Calendar.Ordinal(d.Day)} of {Calendar.Season(d.Season, race)} · {when}", "Dim"))
                .WithTip($"{d.HolidayIn(race)}: kept for {d.NameIn(race).ToLowerInvariant()}. +{Balance.HolidayMood * 100:0}% mood for the day."));
        }
    }

    private void Peoples(ColonySim sim, int me, int race)
    {
        var civs = sim.Civs.All.Where(c => !c.Gone).ToList();
        if (civs.Count == 0) return;
        Content.AddChild(G.Gap(0.2f));
        Content.AddChild(new GlyphSection("The peoples' ways"));
        Content.AddChild(G.Para($"Each way you share with a people warms them to you (+{Balance.WayShared}); each you hold opposed sours them (−{Balance.WayOpposed}).", "Faint"));
        foreach (var civ in civs)
        {
            var (shared, opposed) = sim.Ways.Accord(civ, me);
            int warmth = sim.Ways.Warmth(civ, me);
            var theirs = Enumerable.Range(0, Ways.AxisCount).Select(a => Ways.CivSide(civ, a)).Where(w => w != Way.None).ToList();
            string list = theirs.Count == 0 ? "no ways to speak of" : string.Join(", ", theirs.Select(w => Ways.Def(w).NameIn(civ.Race).ToLowerInvariant()));
            var row = new HBoxContainer();
            row.AddChild(new GlyphBanner(sim.Factions[civ.Faction].Banner, civ.Race, 2, 1, $"The banner of {civ.Name}"));
            row.AddChild(G.Text(civ.Name, "Text", cols: 28));
            row.AddChild(G.Text(warmth == 0 ? "±0" : warmth.ToString("+0;−0"), warmth > 0 ? "Good" : warmth < 0 ? "Bad" : "Faint", cols: 4));
            row.AddChild(G.Text(list, "Dim", expand: true));
            string Names(Func<Way, bool> pick) => string.Join(", ", theirs.Where(pick).Select(w => Ways.Def(w).NameIn(race).ToLowerInvariant()));
            string tip = $"{civ.Name} keep {list}.";
            if (shared > 0) tip += $"\nShared: {Names(w => sim.Ways.Keeps(me, w))} (+{shared * Balance.WayShared}).";
            if (opposed > 0) tip += $"\nOpposed: {Names(w => sim.Ways.Keeps(me, Ways.Opposite(w)))} (−{opposed * Balance.WayOpposed}).";
            Content.AddChild(row.WithTip(tip));
        }
    }
}
