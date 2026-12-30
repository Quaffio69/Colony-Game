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
/// Inspect on a colonist (docs/design/ui.md, Inspect): tabs under the header, in the way of RimWorld's and Dwarf Fortress's
/// unit sheets. Info is the short sheet (what it is doing, the key numbers, home, what needs seeing to); Health its body
/// (health, belly, rest, gear's guard, swimming, scars); Mood its thoughts (the day's mood term by term, from
/// <see cref="Society.Today"/>), likes and favourite things; Social its spouse, family, opinions, faith, council and
/// talk; Gear its arms, relics, hands and pack; Skills its learning, work priorities (click to change), swimming and
/// art; Story its renown, looks, deeds in the chronicle and works. Machines and folk show only Info, Health and Gear;
/// children have no gear or skills yet; a captive has no thoughts the colony hears. The chosen tab is kept from one
/// colonist to the next.
/// </summary>
public partial class InspectorWindow
{
    private enum CTab { Info, Health, Mood, Social, Gear, Skills, Story }

    private static readonly string[] CTabNames = ["Info", "Health", "Mood", "Social", "Gear", "Skills", "Story"];
    private static readonly string[] CTabTips =
    [
        "The short sheet: what it is doing, its health, belly, mood and rest, its home, and what needs seeing to",
        "Health, belly and rest; how well its gear guards it; swimming and breath; its scars",
        "Its thoughts: what lifts and lowers its mood today, and where its mood is heading; likes and favourite things",
        "Spouse and family, who it gets on with and who not, its god, its council seat, what it said lately",
        "Weapon, armour and shield, the relics it bears, what is in its hands and its pack",
        "Its learning and the recipes it opens, work priorities (click to change), the work it likes, swimming, art",
        "Its renown, how it looks, its deeds in the chronicle and the works it made",
    ];

    private GlyphSegmented _ctabs = null!;
    /// <summary>The colonist tab bar (the UI self-test clicks it).</summary>
    internal GlyphSegmented ColonistTabBar => _ctabs;
    private CTab _ctab;              // the tab chosen (kept when another colonist is picked)
    private CTab[] _ctabsShown = []; // the tabs the inspected colonist has
    private CTab Showing => _ctabsShown.Contains(_ctab) ? _ctab : CTab.Info;

    /// <summary>The colonist tab chosen, by name (Info, Health, Mood, Social, Gear, Skills, Story; <c>--inspect-tab</c>).</summary>
    public string ColonistTab
    {
        get => _ctab.ToString();
        set { if (Enum.TryParse<CTab>(value, true, out var t)) { _ctab = t; _refreshNow = true; } }
    }

    /// <summary>The colonist tab bar, a header row of its own (built once; it would lose clicks rebuilt every tick).</summary>
    private void BuildColonistTabs()
    {
        _ctabs = new GlyphSegmented(CTabNames, 0, i =>
        {
            if ((uint)i < (uint)_ctabsShown.Length) _ctab = _ctabsShown[i];
            _refreshNow = true;
            Callable.From(Tick).CallDeferred();
        }) { Visible = false };
        Header.AddChild(_ctabs);
    }

    private static CTab[] TabsOf(Colonist c) =>
        c.IsMachine || c.IsFolk ? [CTab.Info, CTab.Health, CTab.Gear]
        : c.IsChild ? [CTab.Info, CTab.Health, CTab.Mood, CTab.Social, CTab.Story]
        : c.IsCaptive ? [CTab.Info, CTab.Health, CTab.Social, CTab.Gear, CTab.Skills, CTab.Story]
        : Enum.GetValues<CTab>();

    /// <summary>Shows the tab bar for what is inspected (hidden for anything but a colonist).</summary>
    private void UpdateColonistTabs(Pick? pick)
    {
        _ctabs.Visible = pick is PickColonist;
        if (pick is not PickColonist { Colonist: var c }) return;
        var tabs = TabsOf(c);
        if (!tabs.SequenceEqual(_ctabsShown))
        {
            _ctabsShown = tabs;
            _ctabs.SetLabels(tabs.Select(t => CTabNames[(int)t]).ToArray(), tabs.Select(t => CTabTips[(int)t]).ToArray());
        }
        _ctabs.Index = Array.IndexOf(_ctabsShown, Showing);
    }

    /// <summary>Where the panel helpers (KV, BarRow, Section, Note...) put their rows: a column of the panel, else the panel.</summary>
    private Node? _into;
    private Node Into => _into ?? Content;

    /// <summary>The Info tab's portrait: small, beside the facts.</summary>
    private const float InfoPortraitScale = 0.4f;

    /// <summary>The scale a portrait is shown at in this panel: whole (crisp) while the panel is as wide as it, else to fit.</summary>
    private float PortraitScale()
    {
        float room = Content.Size.X > 0 ? Content.Size.X : Size.X - GlyphTheme.Cw * 2;
        float w = FacePainter.Chosen.Out.W;
        return room >= w ? 1 : System.MathF.Max(0.4f, room / w);
    }

    private void ColonistPanel(Colonist c)
    {
        var sim = _ui.Sim;
        _into = null;
        string what = c.IsMachine ? "machine" : c.IsPorter ? "porter (folk)" : c.IsLevy ? "levy (folk)" : c.IsChild ? "child" : c.IsCaptive ? $"{Colonist.FateName(c.Fate).ToLowerInvariant()} ({c.EducationName.ToLowerInvariant()})" : c.EducationName;
        Title(c.NoNeeds ? "◘" : "☺", GlyphTheme.Person(c.Id), Epithets.Called(sim, c),
            what + (sim.Factions.Count > 1 ? $" · {sim.Factions[c.Faction].Name}" : ""));
        switch (Showing)
        {
            case CTab.Info: InfoTab(c); break;
            case CTab.Health: HealthTab(c); break;
            case CTab.Mood: MoodTab(c); break;
            case CTab.Social: SocialTab(c); break;
            case CTab.Gear: GearTab(c); break;
            case CTab.Skills: SkillsTab(c); break;
            case CTab.Story: StoryTab(c); break;
        }
    }

    // ---- Info --------------------------------------------------------------------------------------------------------

    private void InfoTab(Colonist c)
    {
        var sim = _ui.Sim;
        // The portrait small at the left, the facts beside it (a short sheet: the full portrait is on the Story tab).
        var facts = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        if (!c.IsMachine)
        {
            var side = new HBoxContainer();
            side.AddChild(new FaceView(Faces.Of(sim, c), ColonistView.Clothes(sim, c), InfoPortraitScale) { SizeFlagsVertical = Control.SizeFlags.ShrinkBegin });
            side.AddChild(new Control { CustomMinimumSize = new Vector2(GlyphTheme.Cw, 0), MouseFilter = Control.MouseFilterEnum.Ignore });
            side.AddChild(facts);
            Content.AddChild(side);
            _into = facts;
        }
        KV("Doing", c.Describe(), c.Downed ? "bad" : c.Drafted ? "warn" : "hi");
        if (!c.NoNeeds)
        {
            BarRow("Health", c.Health / (float)c.HealthCap, c.Downed ? "struck down" : $"{c.Health}/{c.HealthCap}", c.Health < 35 ? "bad" : null);
            BarRow("Food", c.Satiety / (float)Needs.FullSatiety, c.Starving ? "starving" : c.Hungry ? "hungry" : "fed", c.Hungry ? "warn" : null);
            BarRow("Rest", c.Rest / Needs.FullRest, c.Rest < Needs.FullRest * 0.25f ? "tired" : "rested");
            BarRow("Mood", c.Happiness, $"{c.Happiness:P0}", c.Happiness < Needs.Unhappy ? "bad" : null);
        }
        else BarRow("Health", c.Health / (float)c.HealthCap, $"{c.Health}/{c.HealthCap}", c.Health < 35 ? "bad" : null);
        if (!c.NoNeeds && !c.IsCaptive) KV("Home", c.Home?.Name ?? "homeless", c.Home == null ? "bad" : "hi");
        if (c.Spouse != null) KV("Married to", c.Spouse.Name, "dim");
        if (c.IsLevy) KV("Levy of", sim.Rooms.ById(c.LevyOf)?.Name ?? "a hall now gone", "bad");
        else if (c.Drafted) KV("Drafted", "yes (Military, M)", "bad");
        if (sim.Factions[c.Faction].Folk.Sites.FirstOrDefault(s => s.Room.Keeper == c.Id) is { } kept) KV("Keeper of", kept.Room.Name, "accent");
        if (sim.Council.SeatOf(c.Faction, c.Id) is { } seat) KV("Council", Council.Def(seat).NameIn(sim.Factions[c.Faction].Race), "accent");
        _into = null;
        // What needs seeing to, worst first.
        var body = c.BodyOf(sim);
        if (c.HeadUnder && !body.Gills) Note("≈", $"Under water: breath {c.BreathLeft(sim) * 100:0}% left.", "Bad");
        if (c.Downed) Note("‼", "Struck down: lying where it fell until it heals enough to stand.", "Bad");
        if (c.Starving) Note("‼", "Starving: it needs food it can reach.", "Bad");
        if (!c.NoNeeds && !c.IsCaptive && !c.IsChild && !c.InFamily && c.UnhappyDays > 0)
            Note("☹", $"Unhappy {G.Plural(c.UnhappyDays, "day")} running: after {Needs.UnhappyDaysToLeave} it may leave the colony (Mood tab).", "Warn");
        if (!c.NoNeeds && !c.IsCaptive && c.Home == null) Note("⌂", "Homeless: a home is half of its mood.", "Warn");
        if (c.IsCaptive) CaptivePanel(c);
    }

    // ---- Health ------------------------------------------------------------------------------------------------------

    private void HealthTab(Colonist c)
    {
        var sim = _ui.Sim;
        Stats(($"{c.Health}/{c.HealthCap}", "health", c.Health < 35 ? "bad" : "hi", "At 0 it is struck down; it stands again at " + Colonist.StandUpHealth),
            ($"{c.Protect}", "armour", c.Protect > 0 ? "hi" : "faint", "What its armour takes off each blow (Gear tab)"),
            ($"{c.Block}%", "block", c.Block > 0 ? "hi" : "faint", c.TwoHanded ? "A two-handed weapon leaves no hand for a shield" : "The chance its shield turns a blow"));
        Section("Condition");
        BarRow("Health", c.Health / (float)c.HealthCap, c.Downed ? "struck down" : $"{c.Health}/{c.HealthCap}", c.Health < 35 ? "bad" : null);
        if (!c.NoNeeds)
        {
            BarRow("Food", c.Satiety / (float)Needs.FullSatiety, c.Starving ? "starving" : c.Hungry ? "hungry" : "fed", c.Hungry ? "warn" : null);
            BarRow("Rest", c.Rest / Needs.FullRest, c.Rest < Needs.FullRest * 0.25f ? "tired" : "rested");
        }
        string state = c.Dead ? "dead" : c.Downed ? "struck down, recovering" : c.Health >= c.HealthCap ? "whole" : c.Health >= 70 ? "bruised" : c.Health >= 35 ? "hurt" : "badly hurt";
        KV("State", state, c.Downed || c.Health < 35 ? "bad" : c.Health < c.HealthCap ? "warn" : "good",
            "Wounds heal slowly by themselves, faster asleep; relics of mending and a good bed help");
        long since = sim.Tick - c.LastHurt;
        if (since < long.MaxValue / 4 && since >= 0)
            KV("Last hurt", since < Balance.Day ? "today" : $"{G.Plural((int)(since / Balance.Day), "day")} ago", since < Balance.Day ? "warn" : "dim");
        if (c.RelicPowers is { } p && (p.Has(Colony.Core.Relics.Trait.SecondDawn) || p.Has(Colony.Core.Relics.Trait.Thirst)))
            Note("☼", "Its relics mend it (Gear tab).", "Accent");
        if (!c.IsMachine)
        {
            Section("Body");
            var body = c.BodyOf(sim);
            KV("In water", body.Gills ? "breathes water" : c.Swimming >= Balance.SwimFloat ? "floats" : "sinks",
                body.Gills ? "good" : c.Swimming >= Balance.SwimFloat ? "hi" : "warn", "How its race's body takes to water; swimming skill is on the Skills tab");
            if (c.HeadUnder && !body.Gills) BarRow("Breath", c.BreathLeft(sim), $"{c.BreathLeft(sim) * 100:0}%", "bad");
        }
        if (c.Wounds + c.Falls > 0)
        {
            Section("Scars");
            if (c.Wounds > 0) KV("Blows taken", $"{c.Wounds} health lost", "dim");
            if (c.Falls > 0) KV("Struck down", G.Plural(c.Falls, "time"), "dim");
        }
    }

    // ---- Mood (thoughts) ---------------------------------------------------------------------------------------------

    private void MoodTab(Colonist c)
    {
        var sim = _ui.Sim;
        var today = sim.Factions[c.Faction].Society.Today(sim, c);
        float toward = today.Sum;
        BarRow("Mood", c.Happiness, $"{c.Happiness:P0}", c.Happiness < Needs.Unhappy ? "bad" : null);
        string arrow = toward > c.Happiness + 0.005f ? "rising" : toward < c.Happiness - 0.005f ? "falling" : "steady";
        KV("Today", $"{toward:P0} ({arrow})", toward < Needs.Unhappy ? "bad" : toward > c.Happiness ? "good" : "hi",
            $"What today's thoughts add up to. Each day its mood moves {Balance.MoodChange:P0} of the way there. Below {Needs.Unhappy:P0} it is unhappy; unhappy {Needs.UnhappyDaysToLeave} days running, it may leave.");
        if (c.UnhappyDays > 0 && !c.IsChild && !c.InFamily)
            Note("☹", $"Unhappy {G.Plural(c.UnhappyDays, "day")} running (it may leave after {Needs.UnhappyDaysToLeave}).", "Warn");

        Section("Thoughts today");
        int race = sim.Factions[c.Faction].Race;
        var rows = new List<(string Text, float Mood, string Tip, int Max)>();
        var (treat, material, art, work) = c.LikesMet(sim.Tick);
        string food = c.Starving ? "Starving" : c.Hungry ? "Hungry" : "Well fed";
        rows.Add((c.Home is { } h ? $"Its home, {h.Name}" : "No home of its own", today.Home,
            "Half of mood: its bed, furniture and walls against what its learning expects (Housing, H)", 50));
        rows.Add((food, today.Food, "A fifth of mood: a full belly", 20));
        rows.Add(("The colony's living standard", today.Standard, "The goods the colony keeps up with (Stocks): clothes, crafts, the comforts of its learning", 30));
        int met = (treat ? 1 : 0) + (material ? 1 : 0) + (art ? 1 : 0) + (work ? 1 : 0);
        if (met > 0) rows.Add(($"Likes met ({met} of 4)", today.Likes, "Its favourite food lately, its material and art at home, a day of the work it likes", 0));
        if (today.Mist > 0) rows.Add(("Waterfall mist", today.Mist, "Time spent where a waterfall's mist drifts", 0));
        if (today.Leisure > 0) rows.Add(("Leisure", today.Leisure, "Time off: talk, games, a walk, a show", 0));
        if (today.Sites > 0) rows.Add(("Sites near its home", today.Sites, "A temple, garden or mead hall whose sphere reaches its home", 0));
        if (today.Relics > 0) rows.Add(("Relics of joy and dreams", today.Relics, "A relic of joy borne, or of dreams in its bed", 0));
        foreach (var (kind, way, mood) in sim.Ways.MoodParts(sim, c.Faction))
            rows.Add((kind switch
            {
                WayMood.Holiday => Faith.Cap(Ways.Def(way).HolidayIn(race)),
                WayMood.Feast => "Feasting (the colony's way)",
                WayMood.Fast => "Fasting (the colony's way)",
                WayMood.Closed => "Closed gates (the colony's way)",
                WayMood.Ancestors => "The honoured dead watch over it",
                WayMood.Grief => "Grief for a champion lost",
                _ => "A way forsaken",
            }, mood, "The colony's ways (Chronicle, L): the same for all its people", 0));
        if (today.Hearth != 0) rows.Add(("A warmth at the hearth", today.Hearth, "From somewhere it cannot name", 0));
        if (today.Dread != 0) rows.Add(("Dread of a strange god", today.Dread, "Folk were given to a god it does not hold", 0));
        if (today.Revelry > 0) rows.Add(("Revelry at the mead hall", today.Revelry, "The merriment of a mead hall whose sphere reaches its home", 0));
        // The three that make up the day's mood have a ceiling (shown: "0 of 50" says what a homeless one lacks); the rest
        // add to it or take away, shown only when they count.
        foreach (var r in rows.OrderByDescending(r => r.Mood))
        {
            int pts = (int)MathF.Round(r.Mood * 100);
            if (pts == 0 && r.Max == 0) continue;
            string tone = r.Max > 0 ? (pts * 2 <= r.Max ? (pts == 0 ? "bad" : "warn") : "good") : pts > 0 ? "good" : "bad";
            var kv = new GlyphKV(pts > 0 ? "+" : pts < 0 ? "−" : "·", GlyphTheme.Tok(tone), r.Text,
                (pts > 0 ? $"+{pts}" : pts < 0 ? $"−{-pts}" : "0") + (r.Max > 0 ? $" of {r.Max}" : ""), tone);
            kv.SetMeta(GlyphWindow.HoldsTip, true);
            string tip = r.Tip;
            kv.WithBanner(() => tip);
            Content.AddChild(kv);
        }
        if (MathF.Abs(today.Sum - rows.Sum(r => r.Mood)) > 0.005f)
            Note("·", "Mood never goes below 0% or above 100%.", "Faint");

        if (!c.IsChild)
        {
            Section("Likes");
            static string Met(bool m) => m ? "good" : "faint";
            KV("Food", c.FavoriteFood.Name.ToLowerInvariant() + (treat ? " ✓" : ""), Met(treat), "Met when it ate one in the last day");
            KV("Material", c.LikedMaterial + (material ? " ✓" : ""), Met(material), "Met by furniture or walls of it at home");
            KV("Art", c.LikedArt.Name.ToLowerInvariant() + (art ? " ✓" : ""), Met(art), "Met by one at home");
            KV("Work", c.PreferredWork.ToString().ToLowerInvariant() + (work ? " ✓" : ""), Met(work), "Met by a day spent mostly at it (Skills tab: priorities)");
        }
        Section("Favourite things");
        Content.AddChild(G.Para(string.Join(" · ", c.Favorites(sim).Select(f => $"{f.Category.Label}: {f.Choice}")), "Dim"));
    }

    // ---- Social ------------------------------------------------------------------------------------------------------

    /// <summary>A person's row: their name as a button that shows them, what they are to this one, a value.</summary>
    private void PersonRow(Colonist? who, string name, string relation, string value, string tone)
    {
        var row = new HBoxContainer();
        if (who != null) row.AddChild(G.Button($" {name} ", () => Sel.Select(new PickColonist(who)), $"Show {name}", "Ghost"));
        else row.AddChild(G.Text($" {name} ", "Faint"));
        row.AddChild(G.Text(relation, "Faint", expand: true));
        if (value.Length > 0) row.AddChild(G.Text(value + " ", tone));
        Content.AddChild(row);
    }

    private void SocialTab(Colonist c)
    {
        var sim = _ui.Sim;
        Colonist? Find(int id) => sim.Colonists.FirstOrDefault(o => o.Id == id);
        // Family: spouse, then the household's others (parents of a child, children of a parent).
        var family = c.InFamily ? sim.Colonists.Where(o => o.Id != c.Id && o.Household == c.Household).ToList() : [];
        if (c.Spouse != null || family.Count > 0)
        {
            Section("Family");
            if (c.Spouse is { } s) PersonRow(s, s.Name, "spouse", "", "hi");
            foreach (var o in family.Where(o => o != c.Spouse).OrderBy(o => o.Id))
                PersonRow(o, o.Name, c.IsChild == o.IsChild ? "sibling" : o.IsChild ? "child" : "parent", "", "hi");
        }
        var ops = c.Opinions.Select(o => (Who: Find(o.Colonist), o.Opinion)).Where(o => o.Who != null).OrderByDescending(o => o.Opinion).ToList();
        Section(ops.Count > 0 ? $"Opinions · {ops.Count}" : "Opinions");
        if (ops.Count == 0) Content.AddChild(G.Para("No one it knows well yet: opinions grow from talk.", "Faint"));
        const int shown = 12;
        foreach (var (who, op) in ops.Count > shown ? ops.Take(shown / 2).Concat(ops.TakeLast(shown / 2)) : ops)
            PersonRow(who, who!.Name, op >= 30 ? "friend" : op >= 10 ? "gets on with" : op <= -20 ? "rival" : op <= -5 ? "quarrels with" : "knows",
                op > 0 ? $"+{op}" : $"{op}", op >= 10 ? "Good" : op <= -5 ? "Bad" : "Dim");
        if (ops.Count > shown) Content.AddChild(G.Para($"… and {ops.Count - shown} in between.", "Faint"));

        if (sim.Faith.BeliefOf(c.Id) is { } belief && (uint)c.Faction < (uint)sim.Factions.Count)
        {
            int frace = sim.Factions[c.Faction].Race;
            var god = sim.Faith.God(belief.God);
            Section("Faith");
            KV("God", $"{Faith.Cap(god.NameIn(frace))} ({Faith.DevotionWord(belief.Devotion)})", "accent",
                $"Holds {god.NameIn(frace)}, god of {god.RealmIn(frace)}. A temple of their god near their home makes them more devout; a temple of another god may turn them.");
        }
        var seat = sim.Council.SeatOf(c.Faction, c.Id);
        var petition = sim.Council.PetitionOf(c.Id);
        if (seat != null || petition != null)
        {
            int race = sim.Factions[c.Faction].Race;
            Section("The council");
            if (seat is { } st)
                KV("Seat", $"{Council.Def(st).NameIn(race)}: {Council.Effects(st, sim.Council.Strength(c.Faction, st))}", "accent");
            if (petition != null)
                Note(petition.Open ? "♦" : "★", petition.Open
                    ? $"Petitions for {Council.Wish(sim, petition, race)}{(Council.Count(sim, petition) is { Length: > 0 } n ? $" ({n})" : "")}."
                    : $"Its petition was granted ({Council.Wish(sim, petition, race)}): its gift is {Balance.PetitionBoost:0}× as strong.", petition.Open ? "Warn" : "Accent");
        }
        var talk = sim.Talk.Recent(c.Id, sim.Tick, 6);
        if (talk.Count == 0) return;
        Section("Overheard");
        foreach (var u in talk)
            Content.AddChild(G.Para($"{Find(u.Speaker)?.Name ?? "someone gone"}: “{u.Text}”", u.Speaker == c.Id ? "Hi" : "Faint"));
    }

    // ---- Gear --------------------------------------------------------------------------------------------------------

    private void GearTab(Colonist c)
    {
        var sim = _ui.Sim;
        var a = c.Attack;
        Stats(($"{a.Damage}", "damage", "hi", "Harm a blow does before armour"),
            ($"{a.Cooldown / (float)ColonySim.TicksPerSecond:0.#}s", "a blow", "hi", "Time between blows"),
            ($"{a.Reach}", "reach", a.Ranged ? "accent" : "hi", a.Ranged ? "It shoots from afar" : "Tiles it reaches"),
            ($"{c.Protect}", "armour", c.Protect > 0 ? "hi" : "faint", "Taken off each blow it suffers"));
        Section("Arms");
        KV("Weapon", c.Weapon?.Name ?? "bare hands", c.Weapon != null ? "hi" : "faint",
            a.Cleave > 1 || a.Pierce > 0 ? $"Strikes {(a.Cleave >= 99 ? "every foe in reach" : G.Plural(a.Cleave, "foe"))} at once{(a.Pierce > 0 ? $", pierces {a.Pierce} armour" : "")}" : "One foe a blow");
        KV("Armour", c.Armour?.Name ?? "none", c.Armour != null ? "hi" : "faint");
        if (!c.TwoHanded) KV("Shield", c.Shield?.Name ?? "none", c.Shield != null ? "hi" : "faint");
        else KV("Shield", "no hand free (two-handed weapon)", "faint");
        var relics = sim.Relics.BorneBy(c.Id).ToList();
        if (relics.Count > 0)
        {
            int race = sim.Factions[c.Faction].Race;
            Section($"Relics · {relics.Count}");
            foreach (var r in relics)
            {
                var kv = new GlyphKV("☼", new Color(Colony.Core.Relics.RelicData.RarityColor(r.Rarity)), r.Name, r.Describe(race), "accent");
                kv.SetMeta(GlyphWindow.HoldsTip, true);
                string tip = string.Join("\n", r.Traits.Select(t => $"{Colony.Core.Relics.RelicData.TraitOf(t.Trait).Name} {Colony.Core.Relics.RelicData.Numeral(t.Strength)}: {Colony.Core.Relics.RelicData.TraitOf(t.Trait).Does(t.Strength)}"));
                kv.WithBanner(() => tip);
                Content.AddChild(kv);
                foreach (var (t, s) in r.Traits)
                    Content.AddChild(G.Para($"   {Colony.Core.Relics.RelicData.TraitOf(t).Name} {Colony.Core.Relics.RelicData.Numeral(s)}: {Colony.Core.Relics.RelicData.TraitOf(t).Does(s)}", "Faint"));
            }
        }
        Section("Carrying");
        KV("In hand", c.CarryingCount > 0 ? $"{c.CarryingCount} {c.CarryingType.Name.ToLowerInvariant()}" : "nothing", c.CarryingCount > 0 ? "hi" : "faint");
        if (!c.NoNeeds)
        {
            KV("Pack", $"{c.PackWeight:0.#}/{Balance.PackKg:0} kg · {G.Plural(c.PackedMeals, "meal")}", c.PackedMeals > 0 ? "hi" : "faint",
                "Food it takes along for work far from the stores");
            foreach (var p in c.Pack)
                Content.AddChild(G.Para($"   {p.Count} {p.Type.Name.ToLowerInvariant()}", "Dim"));
        }
    }

    // ---- Skills ------------------------------------------------------------------------------------------------------

    private void SkillsTab(Colonist c)
    {
        var sim = _ui.Sim;
        var levels = Catalog.EducationLevels;
        int can = Catalog.Recipes.Count(r => r.Education <= c.Education), all = Catalog.Recipes.Count;
        Section("Learning");
        KV("Level", $"{c.EducationName} ({c.Education + 1} of {levels.Count})", "accent",
            "Learning opens finer recipes and works, and raises the home it expects. Schools teach the next level.");
        KV("Recipes", $"{can} of {all} it may work", "hi");
        if (c.Education + 1 < levels.Count)
        {
            int more = Catalog.Recipes.Count(r => r.Education == c.Education + 1);
            KV("Next", $"{levels[c.Education + 1]}: {G.Plural(more, "recipe")} more", "dim");
        }
        if (!c.IsChild)
        {
            Section("Work priorities (J)");
            Content.AddChild(G.Para("1 first … 4 last, – never. Click: next, right click: back.", "Faint"));
            for (int w = 0; w < Colonist.WorkTypes; w++)
            {
                var work = (Work)w;
                var row = new HBoxContainer();
                var cell = new PriorityCell(c, work, 4, cmd =>
                {
                    _ui.Tool.Issue(cmd);
                    _refreshNow = true;
                    _pressTick = sim.Tick;
                    Callable.From(Tick).CallDeferred();
                });
                cell.SetMeta(GlyphWindow.HoldsTip, true);
                if (c.Faction != _ui.Me) cell.MouseFilter = MouseFilterEnum.Ignore; // another colony's: read only
                row.AddChild(cell);
                bool liked = WorkLabor(work) == c.PreferredWork;
                row.AddChild(G.Text(Colonist.WorkNames[w] + (liked ? "  ♥ likes" : ""), c.Priority(work) > 0 ? "Hi" : "Faint", expand: true));
                Content.AddChild(row);
            }
        }
        Section("Other skills");
        var body = c.BodyOf(sim);
        KV("Swimming", $"{c.Swimming:0} of {body.SwimCap:0}", "hi", "Grows with time in the water, up to its race's cap");
        if (Inn.Performs(c) && (uint)c.Faction < (uint)sim.Factions.Count)
        {
            var art = Inn.ArtOf(c.Id);
            int skill = sim.Inn.Skill(c.Id), shows = sim.Inn.ShowsOf(c.Id).Shows;
            string what = art == Art.Music
                ? $"plays the {Inn.Instruments[Inn.InstrumentOf(c.Id)].Def.NameIn(sim.Factions[c.Faction].Race).ToLowerInvariant()}"
                : Inn.Artist(art);
            KV("Performer", $"{what} · {Inn.SkillWord(skill)} ({skill}) · {G.Plural(shows, "show")}", "accent",
                $"Has a performer's gift ({Inn.GiftOf(c.Id)}): at leisure takes the floor at the colony's mead hall, which makes it merrier. Skill grows with every show.");
        }
    }

    /// <summary>The labour a work type is part of (what <see cref="Colonist.PreferredWork"/> names).</summary>
    private static Labor WorkLabor(Work w) => w switch
    {
        Work.Hauling or Work.Trading => Labor.Hauling,
        Work.Industry => Labor.Industry,
        _ => Labor.Designations,
    };

    // ---- Story -------------------------------------------------------------------------------------------------------

    private void StoryTab(Colonist c)
    {
        var sim = _ui.Sim;
        if (c.Epithet.Length > 0 && sim.Chronicle.Deeds(c.Id).LastOrDefault(e => e.Kind == ChronicleKind.Epithet) is { } named)
            Note("☼", named.Text, "Accent");
        if (c.BornTick >= 0) KV("Born", Calendar.Full(c.BornTick, Catalog.Skin), "dim");
        if (c.Joined > 0 && c.BornTick < 0) KV("Joined", Calendar.Full(c.Joined, Catalog.Skin), "dim");
        if (c.Felled > 0) KV("Foes felled", $"{c.Felled}", "hi");
        var deeds = sim.Chronicle.Deeds(c.Id).ToList();
        if (deeds.Count > 0)
        {
            Section($"In the chronicle (L) · {deeds.Count}");
            foreach (var e in deeds.TakeLast(8))
                Note(e.Weight == 3 ? "★" : e.Weight == 2 ? "♦" : "•", $"{e.Title}, {Calendar.Full(e.Tick, Catalog.Skin)}", e.Weight == 3 ? "Accent" : "Dim");
        }
        var made = sim.Works.By(c.Id).ToList();
        if (made.Count > 0)
        {
            Section($"Its works · {made.Count}");
            foreach (var w in made.TakeLast(6))
                Note(w.Form == WorkForm.Art ? "□" : w.Form == WorkForm.Song ? "♫" : "§", $"«{w.Title}» at {sim.Rooms.ById(w.Room)?.Name ?? "a lost room"}", "Dim");
        }
        int remembers = c.IsFolk ? 0 : sim.Chronicle.Memories(c).Count(e => sim.Chronicle.KeepingOf(sim, e) == Keeping.Remembered);
        if (remembers > 0)
            Note("⌂", $"Remembers {G.Plural(remembers, "moment")} nobody has written down yet: when it dies, any no one else remembers die with it.", "Faint");
        if (deeds.Count == 0 && made.Count == 0 && c.Epithet.Length == 0)
            Content.AddChild(G.Para("Nothing told of it yet: deeds, epithets and works will be written here.", "Faint"));
        if (!c.IsMachine)
        {
            var face = Faces.Of(sim, c);
            var race = Catalog.Race(Faces.RaceOf(sim, c));
            Section("Looks");
            Content.AddChild(new FaceView(face, ColonistView.Clothes(sim, c), PortraitScale()));
            Content.AddChild(G.Para(face.Describe(face.Folk ? race.Folk : race.Colonist), "Dim"));
        }
    }

    /// <summary>A captive: whom it was taken from and when, where it is held, and its fate (the orders: prisoner, prison
    /// labour, slave, let go, free a slave who has served).</summary>
    private void CaptivePanel(Colonist c)
    {
        var sim = _ui.Sim;
        Section("Captive");
        string from = sim.Civs.OfFaction(c.CaptiveFrom)?.Name ?? ((uint)c.CaptiveFrom < (uint)sim.Factions.Count ? sim.Factions[c.CaptiveFrom].Name : "nobody now");
        long days = (sim.Tick - c.CaptiveSince) / Balance.Day;
        KV("Taken from", $"{from}, {G.Plural((int)days, "day")} ago{(c.WasLevy ? " (one of their folk)" : "")}", "warn");
        KV("Fate", Colonist.FateName(c.Fate), c.Fate == Fate.Slave ? "bad" : "hi");
        KV("Held", c.InPrison(sim) ? "in the prison" : sim.Rooms.All.Any(r => r.Type.IsPrison && r.Faction == c.Faction) ? "out of the prison" : "no prison: likely to slip away", c.InPrison(sim) ? "good" : "warn");
        KV("Mood", $"{c.Happiness:P0}", c.Happiness < Needs.Unhappy ? "bad" : "hi", "A captive's mood: its belly, and its fate");
        if (c.Faction != _ui.Me) return;
        var row = new HFlowContainer();
        void Order(string label, CaptiveOrder order, string tip, bool on = true)
        {
            var b = G.Button($" {label} ", () => _ui.Tool.Issue(new Colony.Core.Commands.SetCaptive(c.Id, order)), tip, "Ghost");
            b.Disabled = !on;
            row.AddChild(b);
        }
        bool slave = c.Fate == Fate.Slave;
        Order("Prisoner", CaptiveOrder.Prisoner, "Hold them in the prison: they do no work (peace with their people sends them home)", !slave && c.Fate != Fate.Prisoner);
        Order("Labour", CaptiveOrder.Labor, "Prison labour: they dig, fell, farm, build and haul, and go back to the prison to sleep and when idle (peace sends them home)", !slave && c.Fate != Fate.Labor);
        Order("Enslave", CaptiveOrder.Slave, $"Make them a slave: any work their learning allows but trade, yours for good (not given back at peace). Their people take it ill, and bear a grudge while you keep them", !slave);
        Order("Let go", CaptiveOrder.Release, "Send them home: their people think better of you");
        int served = slave ? (int)((sim.Tick - c.SlaveSince) / Balance.Day) : 0;
        Order("Free", CaptiveOrder.Free, slave ? $"Free them into the colony as one of your own ({served}/{Balance.SlaveFreeDays} days served)" : "Only a slave who has served a while may be freed into the colony",
            slave && served >= Balance.SlaveFreeDays);
        Content.AddChild(row);
    }
}
