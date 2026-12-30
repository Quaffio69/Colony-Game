using System;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Lore;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Inspect on a mead hall, the colony's inn (docs/design/culture.md, The Inn): its revelry and doors (closed until the
/// player opens them), the colony's performers (art, skill, shows, who is on the floor now) and the travelling bards, the
/// instruments its crates keep and who plays each, and the travellers staying (temper, enjoyment, what they have told).
/// </summary>
public partial class InspectorWindow
{
    private void InnPanel(FolkSite s, bool mine)
    {
        var sim = _ui.Sim;
        var room = s.Room;
        var inn = sim.Inn;
        int faction = room.Faction, race = sim.Factions[faction].Race;
        bool open = inn.IsOpen(room.Id);
        int revelry = inn.Revelry(room.Id);
        string good = room.Type.Culture!.Good.Name.ToLowerInvariant();

        Section($"The inn · {(open ? "open to travellers" : "doors closed")}");
        var row = new HBoxContainer();
        row.AddChild(G.Text("Revelry", cols: 14));
        row.AddChild(new GlyphBar(revelry / 100f, 0, revelry >= 50 ? "good" : revelry > 0 ? null : "faint", $"{revelry}"));
        row.MouseFilter = Control.MouseFilterEnum.Pass;
        row.SetMeta(GlyphWindow.HoldsTip, true);
        row.WithBanner(() => $"How merry the hall is (0..100). Each show adds to it ({Balance.ShowRevelry} and a point for every {Balance.ShowRevelrySkill} skill), " +
                             $"each kind of instrument in its crates {Balance.InstrumentRevelry} a day, each visiting bard about {Balance.BardRevelry}, a festival {Balance.FestivalRevelry} " +
                             $"(and {Balance.InstrumentFestivalRevelry} an instrument played); it loses {Balance.RevelryDecay:P0} a day. Champions living in its sphere gain up to " +
                             $"{Balance.RevelryMood:P0} mood from it, and those watching a show enjoy their leisure half as much again. No outsiders needed.");
        Content.AddChild(row);
        if (mine)
        {
            var cell = room.Cells.First();
            var doors = new HBoxContainer();
            doors.AddChild(G.Para(open
                ? $"Travellers from the peoples at peace with you stay here, eat and drink {Balance.VisitorFeasts} {good} a day each from its store, and tell what they know when they enjoy it."
                : "Closed to travellers: its performers and revelry are your people's own. Open it to draw travellers from the peoples at peace with you.", "Dim"));
            Content.AddChild(doors);
            Content.AddChild(G.Button(open ? " Close the doors " : " Open to travellers ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetInnOpen(cell, !open)),
                open ? "Close it to travellers: those staying are seen out, with whatever they had not told" : $"Let travellers in: bards, scholars, merchants, pilgrims, mercenaries, envoys and wanderers. They eat its {good}; friendly and talkative ones who enjoy it tell of places, peoples and rumours", open ? "Ghost" : "Primary"));
        }

        // Performers: the colony's champions with the gift, and travelling bards.
        var performers = sim.Colonists.Where(c => c.Faction == faction && Inn.Performs(c) && !c.IsCaptive)
            .OrderByDescending(c => c.InnRoom == room.Id && c.Performing).ThenByDescending(c => Inn.Skill(c)).ThenBy(c => c.Id).ToList();
        var bards = inn.VisitorsAt(room.Id).Where(v => v.Purpose == Purpose.Bard).ToList();
        var stored = Inn.Stored(sim, room);
        Section($"Performers · {performers.Count + bards.Count}");
        if (performers.Count == 0 && bards.Count == 0)
            Note("·", "None of your champions has a performer's gift yet. Newcomers may.", "Faint");
        foreach (var c in performers)
        {
            var art = Inn.ArtOf(c.Id);
            int skill = Inn.Skill(c);
            var rec = inn.ShowsOf(c.Id);
            string what = Inn.Artist(art);
            bool lacking = false;
            if (art == Art.Music)
            {
                int k = Inn.InstrumentOf(c.Id);
                what = $"plays the {Inn.Instruments[k].Def.NameIn(race).ToLowerInvariant()}";
                lacking = stored[k] == 0;
            }
            string status = c.InnRoom == room.Id && c.Leisure == LeisureKind.Perform ? (c.Performing ? "on the floor now" : "on the way") :
                c.InnRoom == room.Id && c.Leisure == LeisureKind.Revel ? "watching" :
                rec.Shows == 0 ? "no shows yet" : $"{G.Plural(rec.Shows, "show")}";
            var kv = new GlyphKV(ArtGlyph(art), GlyphTheme.Tok(c.Performing && c.InnRoom == room.Id ? "good" : "accent"), $"{Epithets.Called(sim, c)}",
                $"{what} · {Inn.SkillWord(skill)} · {status}", c.Performing && c.InnRoom == room.Id ? "good" : lacking ? "warn" : "hi");
            kv.SetMeta(GlyphWindow.HoldsTip, true);
            string last = rec.Shows == 0 ? "No shows given yet." : $"{G.Plural(rec.Shows, "show")} given, the last on {Calendar.Date(rec.Last, race)}{(sim.Rooms.ById(rec.Room) is { } r && r != room ? $" at {r.Name}" : "")}.";
            string tip = $"{c.Name}, {G.Article(Inn.Artist(art))}: skill {skill} ({Inn.SkillWord(skill)}), from a gift of {Inn.GiftOf(c.Id)} and its {SkillBook.Def(Inn.SkillOf(art)).NameIn(race).ToLowerInvariant()} ({c.SkillLevel(Inn.SkillOf(art))}: Skills tab), which grows with every show before a crowd. {last}" +
                         (art == Art.Story ? " Tells the colony's history: those watching come to remember the moments told." : "") +
                         (art == Art.Song ? " Sings the hall's songbook: those watching come to remember the moments sung." : "") +
                         (lacking ? $" The hall keeps no {Inn.Instruments[Inn.InstrumentOf(c.Id)].Def.NameIn(race).ToLowerInvariant()}: sings instead until one is in its crates." : "");
            kv.WithBanner(() => tip);
            Content.AddChild(kv);
        }
        foreach (var b in bards)
            Content.AddChild(new GlyphKV(ArtGlyph(b.Art), GlyphTheme.Tok("accent"), b.Name, $"a visiting bard, {Inn.Artist(b.Art)} of {b.From} · {Inn.SkillWord(b.Gift)}", "accent"));

        // Instruments in its crates.
        Section($"Instruments · {stored.Count(n => n > 0)} of {stored.Length} kinds");
        for (int i = 0; i < stored.Length; i++)
        {
            var t = Inn.Instruments[i];
            int k = i;
            int players = performers.Count(c => Inn.ArtOf(c.Id) == Art.Music && Inn.InstrumentOf(c.Id) == k);
            int anywhere = sim.Items.UnitsOf(t);
            string value = stored[i] > 0 ? $"{stored[i]} kept · {G.Plural(players, "player")}" : anywhere > 0 ? $"none here ({anywhere} in the colony: its crates ask for one)" : $"none · {G.Plural(players, "player")} waiting";
            var kv = new GlyphKV(ItemLook.Glyph(t), ItemLook.Color(t), t.Def.NameIn(race), value, stored[i] > 0 ? "good" : players > 0 ? "warn" : "faint");
            var recipe = Catalog.Recipes.FirstOrDefault(r => r.Output == t);
            kv.SetMeta(GlyphWindow.HoldsTip, true);
            string made = recipe == null ? "" : $" Made at the {recipe.Station?.Name.ToLowerInvariant() ?? "workshop"} ({string.Join(", ", recipe.Inputs.Select(x => $"{x.Count} {x.Item.Name.ToLowerInvariant()}"))}).";
            kv.WithBanner(() => $"{t.Def.NameIn(race)}: kept in the hall's crates (never used up), played by its musicians and at its festivals; each kind kept adds {Balance.InstrumentRevelry} revelry a day.{made}");
            Content.AddChild(kv);
        }

        // Travellers staying.
        var visitors = inn.VisitorsAt(room.Id).ToList();
        if (visitors.Count == 0 && !open) return;
        Section($"Travellers · {visitors.Count}");
        if (visitors.Count == 0)
        {
            Note("·", $"None staying yet. They come more often to a merry hall of high rank: {Balance.InnVisitBase:P0} a day, up to {Balance.InnVisitBase + Balance.InnVisitRevelry + Balance.InnVisitRank * room.MonumentRank:P0} at full revelry here.", "Faint");
            return;
        }
        foreach (var v in visitors)
        {
            string temper = $"{(v.Friendly ? "friendly" : "cold")}, {(v.Social ? "talkative" : "quiet")}";
            var head = new GlyphKV("☺", GlyphTheme.Tok(v.Friendly ? "good" : "dim"), v.Name, $"{G.Article(Inn.PurposeWord(v.Purpose))} of {v.From}, from {v.Home}", "accent");
            Content.AddChild(head);
            var bar = new HBoxContainer();
            bar.AddChild(G.Text($"  {temper}", "Dim", cols: 22));
            bar.AddChild(new GlyphBar(v.Enjoyment / 100f, 0, v.Enjoyment < Balance.VisitorBored + 10 ? "bad" : v.Enjoyment >= 60 ? "good" : null, $"enjoying it {v.Enjoyment}"));
            bar.MouseFilter = Control.MouseFilterEnum.Pass;
            bar.SetMeta(GlyphWindow.HoldsTip, true);
            bar.WithBanner(() => $"How much {v.Name} enjoys the inn: its revelry, rank, songs and instruments, and whether there are {good} to serve ({(v.Fed ? "there were today" : "there were none today")}). " +
                                 $"Cold travellers enjoy it less. Friendly, talkative ones who enjoy it tell what they know; below {Balance.VisitorBored} they leave early." +
                                 (v.Purpose == Purpose.Wanderer ? $" A friendly wanderer enjoying it {Balance.WandererJoins}+ may stay for good, if a bed is free." : ""));
            Content.AddChild(bar);
            foreach (var t in v.Knows.Where(t => t.Told))
                Content.AddChild(G.Para($"  told of {t.Title}: {t.Text}.", t.Kind == TidingKind.Rumour ? "Warn" : "Text"));
            var asking = sim.Colonists.FirstOrDefault(c => c.Faction == faction && c.AskingTraveller == v.Id);
            int histories = sim.Works.HistoriesOf(sim, faction, v.FromFaction).Count;
            string lore = asking != null ? $"  {asking.Name} is asking them of their people's past, for a tome"
                : !Inn.WillTell(v) ? "  will not speak of their people's past to a historian"
                : histories == 0 ? "  knows no history of their people your libraries lack"
                : $"  knows {(histories == 1 ? "a history" : histories + " histories")} of {v.From} your libraries lack: a historian may ask";
            var loreLine = G.Para(lore, asking != null ? "Good" : "Dim");
            loreLine.MouseFilter = Control.MouseFilterEnum.Pass;
            loreLine.WithBanner(() => "A historian with a free seat at a library's copying desk walks here to ask a traveller of its people's past (its towns' foundings and falls), " +
                                      "then sets it down as a tome. Friendly or talkative travellers tell, and scholars and bards always, while there is food to serve them.");
            Content.AddChild(loreLine);
            int untold = v.Knows.Count(t => !t.Told);
            Content.AddChild(G.Para($"  {(untold == 0 ? "has told all they know" : $"knows {(untold == 1 ? "something" : untold + " things")} more")} · leaves {Calendar.Date(v.Leaves, race)}", "Faint"));
        }
    }

    private static string ArtGlyph(Art a) => a switch
    {
        Art.Song => "♪", Art.Dance => "~", Art.Poetry => "§", Art.Story => "¶", Art.Comedy => "!", _ => "♫",
    };
}
