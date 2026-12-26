using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Lore;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Inspect on a cultural site that keeps works of the chronicle (docs/design/culture.md, The library): its shelves drawn as
/// an ASCII bookcase (a gallery's walls, a mead hall's songbook), every work's story on hover, a library's note and the
/// scholars visiting, who is at work on what, and how much of the colony's history is still unwritten.
/// </summary>
public partial class InspectorWindow
{
    /// <summary>Book bindings and paint (fixed, not the theme's: oxblood, forest, navy, tan, plum, ochre, teal, slate).</summary>
    private static readonly Color[] Leathers = [new("8e3030"), new("2f6e3c"), new("2c4c80"), new("a5763c"), new("643c74"), new("b38a2a"), new("2e706a"), new("4a4e5c")];
    private static readonly Color Vellum = new("d9cfae"), Gilt = new("e8bf4c"), Silver = new("c9ced8");

    private void WorksPanel(FolkSite s)
    {
        var sim = _ui.Sim;
        var room = s.Room;
        if (s.Kind?.Works is not { } def) return;
        int faction = room.Faction, race = sim.Factions[faction].Race;
        var works = sim.Works.In(room.Id).ToList();
        int slots = Works.Slots(room);
        string noun = def.NounIn(race), nouns = noun + "s";
        string standing = "";
        int note = 0;
        if (def.Form == WorkForm.Tome)
        {
            note = sim.Works.Note(room.Id);
            standing = $" · {Works.Standings[Works.Standing(note)]}";
        }
        string head = def.Form switch { WorkForm.Art => "On its walls", WorkForm.Song => "Its songbook", _ => "Its shelves" };
        Section($"{head} · {works.Count}/{slots} {nouns}{standing}");
        if (slots == 0)
            Note("!", $"No {def.Keep.Name.ToLowerInvariant()} built: each one keeps {def.Slots} {nouns} a size.", "Warn");
        else
        {
            var items = works.Select(w => ShelfItem(sim, def, w, race)).ToList();
            Content.AddChild(new GlyphShelf(items, slots, def.Form == WorkForm.Tome ? 16 : 8));
            if (works.Count >= slots) Note("•", $"Full: build another {def.Keep.Name.ToLowerInvariant()} (or a bigger one) for more {nouns}.", "Warn");
        }
        if (!room.Parts.Any(p => p.Built && p.Type == def.Make))
            Note("!", $"No {def.Make.Name.ToLowerInvariant()}: {nouns} are made at one.", "Warn");

        // What it does.
        switch (def.Form)
        {
            case WorkForm.Tome:
            {
                int st = Works.Standing(note);
                string next = st < Balance.NoteMarks.Length ? $" {Works.Standings[st + 1]} at {Balance.NoteMarks[st]}." : "";
                KV("Its note", $"{note} · {Works.Standings[st]}", st == 0 ? "faint" : "accent",
                    $"What its tomes are worth abroad: {Balance.NotePoints[0]} for a minor moment (or a foreign history), {Balance.NotePoints[1]} a notable one, " +
                    $"{Balance.NotePoints[2]} a great one.{next} A known library draws scholars ({Balance.ScholarChance[Math.Min(st, Balance.ScholarChance.Length - 1)]:P0} a day now, " +
                    $"{Balance.ScholarChance[^1]:P0} once famed), who stay {Balance.ScholarStayDays} days and leave their people's history on its shelves, showing on the map where it happened.");
                break;
            }
            case WorkForm.Art:
                KV("Grandeur from art", $"+{sim.Works.GrandeurOf(room)}", "accent",
                    $"Each painting adds to its grandeur: {Balance.ArtGrandeur[0]}, {Balance.ArtGrandeur[1]} or {Balance.ArtGrandeur[2]} by how great the moment it shows.");
                break;
            case WorkForm.Song:
                KV("At its festivals", $"mood +{sim.Works.SongMood(room)}", "accent",
                    $"Every song in its songbook is sung at its festivals: +{Balance.SongFestivalMood} mood each (at most +{Balance.SongFestivalMoodMax}). Colonists hum them at leisure.");
                break;
        }

        // Scholars visiting (libraries).
        foreach (var sc in sim.Works.Scholars.Where(x => x.Room == room.Id))
        {
            string brings = sc.GiftKey == 0 ? "has nothing new to tell" : $"brings «{sc.GiftTitle}»";
            Note("☺", $"{sc.Name} of {sc.From}, a visiting scholar, {brings}; leaves {Colony.Core.Lore.Calendar.Date(sc.Leaves, race)}.", "Accent");
        }

        // Who is at it now.
        foreach (var c in sim.Colonists.Where(c => c.WorksRoom == room.Id))
            Note("►", $"{c.Name}: {c.Describe()}", "Good");

        // The colony's history still to be made into works here.
        var entries = sim.Chronicle.Of(faction).Where(e => e.Weight >= def.MinWeight).ToList();
        if (entries.Count == 0) return;
        if (def.Form == WorkForm.Tome)
        {
            int written = 0, remembered = 0, forgotten = 0;
            foreach (var e in entries)
                switch (sim.Chronicle.KeepingOf(sim, e))
                {
                    case Keeping.Written: written++; break;
                    case Keeping.Remembered: remembered++; break;
                    default: forgotten++; break;
                }
            KV("The colony's history", $"{written}/{entries.Count} set down", remembered > 0 ? "warn" : "good",
                $"A moment is the colony's for good once a tome of it stands on a shelf. {remembered} are only remembered: their witnesses carry them, and when the last dies the moment is forgotten" +
                (forgotten > 0 ? $" ({forgotten} already are)." : ".") +
                " Literate colonists at Industry write them at its copying desks, from their own memory or by asking those who were there.");
        }
        else
        {
            int done = entries.Count(e => sim.Works.Has(faction, e.Id, def.Form));
            string what = def.Form == WorkForm.Art ? "painted" : "sung";
            KV($"Moments {what}", $"{done}/{entries.Count}", "hi",
                $"Notable and great moments of the colony's history can be {what} here. The maker must know the moment: from its own memory, from a tome of it in the colony's library, or by asking someone who remembers.");
        }
    }

    /// <summary>How a work looks on the shelf and what its hover tells.</summary>
    private GlyphShelf.Item ShelfItem(ColonySim sim, WorksDef def, ChronicleWork w, int race)
    {
        uint h = (uint)(w.Id * 2654435761u);
        var look = def.Form switch { WorkForm.Art => GlyphShelf.Look.Picture, WorkForm.Song => GlyphShelf.Look.Note, _ => GlyphShelf.Look.Book };
        Color color = def.Form switch
        {
            WorkForm.Tome => w.Foreign ? Vellum : Leathers[h % Leathers.Length],
            WorkForm.Art => Leathers[h % Leathers.Length].Lightened(0.25f),
            _ => w.Weight >= 3 ? Gilt : w.Weight == 2 ? Silver : GlyphTheme.Tok("text"),
        };
        Color? band = w.Weight >= 3 ? Gilt : w.Weight == 2 && def.Form == WorkForm.Tome ? Silver with { A = 0.8f } : null;
        float height = 0.6f + 0.08f * (h / 7 % 3) + 0.06f * w.Weight;
        Action? go = w.At is { } at ? () => _ui.Alerts?.GoTo(-1, at) : null;
        return new GlyphShelf.Item(look, color, band, height, WorkTip(sim, def, w, race), go);
    }

    private string WorkTip(ColonySim sim, WorksDef def, ChronicleWork w, int race)
    {
        string noun = def.NounIn(race);
        string great = w.Weight >= 3 ? "a great" : w.Weight == 2 ? "a notable" : "a minor";
        var lines = new List<string> { $"«{w.Title}»" };
        lines.Add(w.Foreign ? $"{Cap(G.Article(noun))} of the history of {w.From}" : $"{Cap(G.Article(noun))} of {great} moment");
        string when = Calendar.Full(w.EventTick, race);
        if (!w.Foreign && (uint)w.Entry < (uint)sim.Chronicle.All.Count)
        {
            var e = sim.Chronicle.All[w.Entry];
            var eras = sim.Chronicle.Eras(e.Faction);
            if ((uint)e.Era < (uint)eras.Count) when += $", in {eras[e.Era].Name}";
        }
        lines.Add($"When: {when}");
        lines.Add($"What happened: {w.About}.");
        if (w.Witnesses.Length > 0)
            lines.Add($"Witnessed by {Works.Join(w.Witnesses.Take(6).Concat(w.Witnesses.Length > 6 ? [$"{w.Witnesses.Length - 6} more"] : []).ToList())}.");
        string made = Calendar.Full(w.Tick, race);
        if (w.Foreign)
            lines.Add($"Left by {w.AuthorName}, a visiting scholar, on {made}." + (w.At != null ? " It tells where that lies: click to go there." : ""));
        else
        {
            string verb = def.Form switch { WorkForm.Art => "Painted", WorkForm.Song => "Made", _ => "Set down" };
            string from = w.Sources.Length == 0 ? "from memory" : $"from {Works.Join(w.Sources)}";
            lines.Add($"{verb} by {w.AuthorName} on {made}, {from}.");
            if (w.At != null) lines.Add("Click to go to where it happened.");
        }
        return lines[0] + "\n" + string.Join("\n", lines.Skip(1));
    }

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
