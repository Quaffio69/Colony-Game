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
        "Health, blood and pain; its wounds part by part; what its body can still do; its constitution and its race's hardiness; scars",
        "Its thoughts: what lifts and lowers its mood today, and where its mood is heading; likes and favourite things",
        "Spouse and family, who it gets on with and who not, its god, its council seat, what it said lately",
        "Weapon, armour and shield, the relics it bears, what is in its hands and its pack",
        "Its learning, work priorities (click to change), its skills group by group (gifts, progress, the day's practice), swimming, art",
        "Its renown, how it looks, its deeds in the chronicle and the works it made",
    ];

    /// <summary>Each tab's hue (GlyphStyle): its pill when chosen and its sections' frames.</summary>
    private static readonly string[] CTabHues = ["accent", GlyphStyle.Body, GlyphStyle.Mind, GlyphStyle.Kin, GlyphStyle.Arms, GlyphStyle.Craft, GlyphStyle.Lore];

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
            _ctabs.Hues = tabs.Select(t => CTabHues[(int)t]).ToArray();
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
        float room = (Content.Size.X > 0 ? Content.Size.X : Size.X - GlyphTheme.Cw * 2) - GlyphTheme.Cw * 3; // inside a section's frame
        float w = FacePainter.Chosen.Out.W;
        return room >= w ? 1 : System.MathF.Max(0.4f, room / w);
    }

    private void ColonistPanel(Colonist c)
    {
        var sim = _ui.Sim;
        _into = null;
        string what = c.IsMachine ? "machine" : c.IsPorter ? "porter (folk)" : c.IsLevy ? "levy (folk)" : c.IsOperator ? "console operator (folk)" : c.IsChild ? "child" : c.IsCaptive ? $"{Colonist.FateName(c.Fate).ToLowerInvariant()} ({c.EducationName.ToLowerInvariant()})" : c.EducationName;
        Title(c.NoNeeds ? "◘" : "☺", GlyphTheme.Person(c.Id), Epithets.Called(sim, c),
            what + (sim.Factions.Count > 1 ? $" · {sim.Factions[c.Faction].Name}" : ""));
        _compact = true; // the sheet's own rows: facts beside their labels, short meters (InspectSheet.cs)
        _hue = CTabHues[(int)Showing]; // its sections framed in the tab's hue (GLYPH_UI.md 4b)
        try
        {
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
        finally { _compact = false; }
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
            Into.AddChild(side);
            _into = facts;
        }
        // What it is doing, as a line of its own (the first thing one asks of a colonist).
        var doing = new HBoxContainer();
        doing.AddChild(new GlyphChip(c.Downed ? "‼" : c.Drafted ? "†" : "►", GlyphTheme.Tok(c.Downed ? "bad" : c.Drafted ? "warn" : "accent")));
        doing.AddChild(G.Text("", cols: 1));
        var what = G.Text(Cap(c.Describe()), c.Downed ? "Bad" : c.Drafted ? "Warn" : "Accent", bold: true, expand: true);
        what.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        what.CustomMinimumSize = new Vector2(8 * GlyphTheme.Cw, GlyphTheme.Ch);
        doing.AddChild(what);
        Into.AddChild(doing);
        Into.AddChild(G.Gap(0.35f));
        if (!c.NoNeeds)
        {
            BarRow("Health", c.Health / (float)c.HealthCap, c.Downed ? "struck down" : $"{c.Health}/{c.HealthCap}", c.Health < 35 ? "bad" : null);
            BarRow("Food", c.Satiety / (float)Needs.FullSatiety, c.Starving ? "starving" : c.Hungry ? "hungry" : "fed", c.Hungry ? "warn" : null);
            BarRow("Rest", c.Rest / Needs.FullRest, c.Rest < Needs.FullRest * 0.25f ? "tired" : "rested");
            BarRow("Mood", c.Happiness, $"{c.Happiness:P0}", c.Happiness < Needs.Unhappy ? "bad" : null);
        }
        else BarRow("Health", c.Health / (float)c.HealthCap, $"{c.Health}/{c.HealthCap}", c.Health < 35 ? "bad" : null);
        Into.AddChild(G.Gap(0.35f));
        if (Council.CanSit(c, c.Faction)) KV("Clothes", $"{Colony.Core.Agents.Dress.Name(c.DressStage)} · {c.Clothes * 100:0}%", c.DressStage >= Colony.Core.Agents.Dress.Tunic ? "hi" : "warn", "What they have on: it wears away a little each day and is mended from the colony's clothes (its dress need); bare, then smallclothes, trousers, a tunic, belt and boots, a cowl and pouch");
        if (Council.CanSit(c, c.Faction)) { var calling = Colony.Core.Agents.Callings.Def(c.Calling); KV("Calling", calling.NameIn(sim.Factions[c.Faction].Race) + (calling.Work is { } cw ? $" · {cw.ToString().ToLowerInvariant()} first" : ""), "hi", "What they have become by the work they have done (their most worked field of skills): they try its work first among work of the same priority, and wear its colour"); }
        if (!c.NoNeeds && !c.IsCaptive) KV("Home", c.Home?.Name ?? "homeless", c.Home == null ? "bad" : "hi");
        if (c.Spouse != null) KV("Married to", c.Spouse.Name, "dim");
        if (c.IsLevy) KV("Levy of", sim.Rooms.ById(c.LevyOf)?.Name ?? "a hall now gone", "bad");
        else if (c.Drafted && c.Faction == _ui.Me) KV("Drafted", "yes (Military, M)", "bad");
        if (sim.Factions[c.Faction].Folk.Sites.FirstOrDefault(s => s.Room.Keeper == c.Id) is { } kept) KV("Keeper of", kept.Room.Name, "accent");
        if (sim.Council.SeatOf(c.Faction, c.Id) is { } seat) KV("Council", Council.Def(seat).NameIn(sim.Factions[c.Faction].Race), "accent");
        if (sim.Nobility.TitleOf(c.Id) is { } title && title.Faction == c.Faction) KV("Title", Nobility.TierName(title.Tier, sim.Factions[c.Faction].Race) + (sim.Courts.NameFor(sim, c.Faction, Role.OfTitle(title.Id)) is { } hall ? $" · {hall}" : " · no court"), GlyphStyle.Kin);
        if (!c.IsMachine && c.Constitution.Describe() is { Length: > 0 } built) KV("Body", built, "dim", "Its constitution (Health tab): resilience, healing, fortitude, immunity");
        if (!c.IsMachine && !c.IsChild && c.HasSkills && BestSkills(c) is { Length: > 0 } best) KV("Best at", best, "dim", "Its highest skills (Skills tab)");
        _into = null;
        // What needs seeing to, worst first.
        var body = c.BodyOf(sim);
        if (c.HeadUnder && !body.Gills) Note("≈", $"Under water: breath {c.BreathLeft(sim) * 100:0}% left.", "Bad");
        if (c.Downed) Note("‼", "Struck down: lying where it fell until it heals enough to stand.", "Bad");
        if (!c.IsMachine)
        {
            var inj = c.Injuries;
            if (inj.BleedingUntended) Note("♥", "Bleeding, untended: it needs a doctor (Medicine) or it may bleed out (Health tab).", "Bad");
            if (inj.Wounds.Exists(w => w.Infected)) Note("‼", "A wound festers (Health tab).", "Bad");
            var lost = Enumerable.Range(0, Anatomy.PartCount).Select(i => (BodyPart)i).Where(inj.IsLost).Select(Anatomy.Name).ToList();
            if (lost.Count > 0) Note("✗", $"Lost: {string.Join(", ", lost)}.", "Warn");
        }
        if (c.Starving) Note("‼", "Starving: it needs food it can reach.", "Bad");
        if (!c.NoNeeds && !c.IsCaptive && !c.IsChild && !c.InFamily && c.UnhappyDays > 0)
            Note("☹", $"Unhappy {G.Plural(c.UnhappyDays, "day")} running: after {Needs.UnhappyDaysToLeave} it may leave the colony (Mood tab).", "Warn");
        if (!c.NoNeeds && !c.IsCaptive && c.Home == null) Note("⌂", "Homeless: a home is half of its mood.", "Warn");
        if (c.IsCaptive) CaptivePanel(c);
        if (sim.Civs.Diplomacy.EnvoyOf(c.Id) is { } envoy) EnvoyPanel(c, envoy);
    }

    /// <summary>"Mining 9 · Fighting 7": its two best skills worth naming (level 5 up).</summary>
    private string BestSkills(Colonist c)
    {
        var sim = _ui.Sim;
        int race = (uint)c.Faction < (uint)sim.Factions.Count ? sim.Factions[c.Faction].Race : 0;
        return string.Join(" · ", SkillBook.All.Select(d => (d, l: c.SkillLevel(d.Index))).Where(x => x.l >= 5)
            .OrderByDescending(x => x.l).ThenBy(x => x.d.Index).Take(2).Select(x => $"{x.d.NameIn(race)} {x.l}"));
    }

    // ---- Health ------------------------------------------------------------------------------------------------------

    private void HealthTab(Colonist c)
    {
        var sim = _ui.Sim;
        if (c.IsMachine)
        {
            Stats(($"{c.Health}/{c.HealthCap}", "health", c.Health < 35 ? "bad" : "hi", "At 0 it breaks down; it runs again at " + Colonist.StandUpHealth),
                ($"{c.Protect}", "armour", c.Protect > 0 ? "hi" : "faint", "What its plating takes off each blow"));
            Section("Condition");
            BarRow("Health", c.Health / (float)c.HealthCap, c.Downed ? "broken down" : $"{c.Health}/{c.HealthCap}", c.Health < 35 ? "bad" : null);
            return;
        }
        if (c.IsFolk)
        {
            Stats(($"{c.Health}/{c.HealthCap}", "health", c.Health * 2 < c.HealthCap ? "bad" : "hi", "Folk have no limbs to lose: blows wear down their health, and they heal whole by themselves. At 0 they fall; they stand again at " + Colonist.StandUpHealth),
                ($"{c.Protect}", "armour", c.Protect > 0 ? "hi" : "faint", "What its armour takes off each blow"));
            Section("Condition");
            BarRow("Health", c.Health / (float)c.HealthCap, c.FolkHurt ?? "unhurt", c.Health * 2 < c.HealthCap ? "bad" : c.FolkHurt is null ? null : "warn");
            Note("•", "Clay, crabs and stranger stuff: folk mend whole on their own, with no doctor.", "Faint");
            return;
        }
        var inj = c.Injuries;
        var ctx = c.BodyContextOf(sim);
        var race = c.BodyOf(sim);
        Stats(($"{c.Health}/{c.HealthCap}", "health", c.Health < 35 ? "bad" : "hi",
                "Its body's worst failing: pain, blood lost, a battered head or body. At 0 it falls; it stands again at " + Colonist.StandUpHealth),
            ($"{inj.Blood * 100:0}%", "blood", inj.Blood < 0.7f ? "bad" : inj.Blood < 1f ? "warn" : "hi", $"It faints below {Balance.FaintBlood * 100:0}%; blood comes back slowly"),
            ($"{c.Protect}", "armour", c.Protect > 0 ? "hi" : "faint", "What its armour takes off each blow (Gear tab)"),
            ($"{c.Block}%", "block", c.Block > 0 ? "hi" : "faint", c.TwoHanded ? "A two-handed weapon leaves no hand for a shield" : !c.BothArms ? "One arm: no shield" : "The chance its shield turns a blow"));
        Section("Condition");
        BarRow("Health", c.Health / (float)c.HealthCap, c.Downed ? "struck down" : $"{c.Health}/{c.HealthCap}", c.Health < 35 ? "bad" : null);
        if (inj.Blood < 1f) BarRow("Blood", inj.Blood, inj.Bleeding > 0 ? "bleeding" : "coming back", inj.Blood < 0.7f ? "bad" : "warn");
        if (inj.PainShare > 0.01f) BarRow("Pain", Math.Min(1f, inj.PainShare), PainWord(inj.PainShare), inj.PainShare > 0.6f ? "bad" : "warn");
        if (!c.NoNeeds)
        {
            BarRow("Food", c.Satiety / (float)Needs.FullSatiety, c.Starving ? "starving" : c.Hungry ? "hungry" : "fed", c.Hungry ? "warn" : null);
            BarRow("Rest", c.Rest / Needs.FullRest, c.Rest < Needs.FullRest * 0.25f ? "tired" : "rested");
        }
        if (c.HeadUnder && !race.Gills) BarRow("Breath", c.BreathLeft(sim), $"{c.BreathLeft(sim) * 100:0}%", "bad");
        if (inj.Bleeding > 0)
        {
            float hours = (inj.Blood - Balance.FaintBlood) / inj.Bleeding / (Balance.Day / 24f);
            Note("♥", inj.BleedingUntended
                ? $"Bleeding, untended: {(hours < 1 ? "it will fall within the hour" : $"it falls in about {hours:0} h")} unless a doctor binds it (Medicine)."
                : "Bleeding, bound: it should clot.", inj.BleedingUntended ? "Bad" : "Warn");
        }
        if (inj.Wounds.Exists(w => w.Infected))
            Note("‼", "A wound festers: its body fights the infection (tending helps); if it loses, the rot spreads.", "Bad");
        long since = sim.Tick - c.LastHurt;
        if (since < long.MaxValue / 4 && since >= 0)
            KV("Last hurt", since < Balance.Day ? "today" : $"{G.Plural((int)(since / Balance.Day), "day")} ago", since < Balance.Day ? "warn" : "dim");
        if (c.RelicPowers is { } p && (p.Has(Colony.Core.Relics.Trait.SecondDawn) || p.Has(Colony.Core.Relics.Trait.Thirst)))
            Note("☼", "Its relics mend it (Gear tab).", "Accent");

        // What the body can still do (only what is short of whole).
        var caps = new (string Name, float V, string Tip)[]
        {
            ("Moving", inj.Moving, "Walking speed: legs, pain, consciousness"),
            ("Hands", inj.Manipulation, "Work and blows: arms, pain, consciousness"),
            ("Sight", inj.Sight, "Eyes: aim and fine work"),
            ("Hearing", inj.Hearing, "Ears"),
            ("Awareness", inj.Consciousness, "Pain, blood and breath; at nothing it falls"),
        };
        if (caps.Any(x => x.V < 0.995f))
        {
            Section("What it can do");
            foreach (var (name, v, tip) in caps)
                if (v < 0.995f) BarRow(name, v, $"{v * 100:0}%", v < 0.5f ? "bad" : "warn");
        }

        // Wounds by part (head down), then parts lost or crooked.
        var wounds = inj.Wounds.Where(w => w.Regrow ? w.Severity > 0 : !inj.IsLost(w.Part)).OrderBy(w => w.Part).ThenByDescending(w => w.Severity).ToList();
        int gone = 0;
        for (int i = 0; i < Anatomy.PartCount; i++) if (inj.IsLost((BodyPart)i) || inj.IsShattered((BodyPart)i)) gone++;
        if (wounds.Count + gone > 0)
        {
            Section($"Wounds · {wounds.Count}");
            foreach (var w in wounds)
            {
                string part = Cap(Anatomy.Name(w.Part));
                if (w.Regrow)
                {
                    KV(part, $"growing back ({100 - w.Severity / ctx.PartHp(w.Part) * 100:0}%)", "accent", "Its race grows lost parts back, slowly");
                    continue;
                }
                float share = w.Severity / Math.Max(1f, ctx.PartHp(w.Part));
                var state = new List<string> { Anatomy.Word(w.Type, share) };
                if (w.Mortal && w.Bleed > 0) state.Add("artery cut");
                else if (w.Bleed > 0) state.Add(w.Tended > 0 ? "bound" : "bleeding");
                if (w.Infected) state.Add($"festering {w.Infection / 10:0}% · body {w.Immunity / 10:0}%");
                else if (w.Tended > 0) state.Add($"tended ({TendWord(w.Tended)})");
                string tone = w.Mortal || w.Infected || w.Bleed > 0 && w.Tended <= 0 ? "bad" : share > 0.5f ? "warn" : "dim";
                KV(part, string.Join(", ", state), tone, WoundTip(w));
            }
            for (int i = 0; i < Anatomy.PartCount; i++)
            {
                var bp = (BodyPart)i;
                if (inj.IsLost(bp))
                {
                    bool bleeds = inj.Wounds.Exists(w => w.Part == bp && w.Bleed > 0);
                    KV(Cap(Anatomy.Name(bp)), (race.Regrows ? "lost (will grow back)" : "lost") + (bleeds ? ", the stump bleeding" : ""), "bad");
                }
                else if (inj.IsShattered(bp)) KV(Cap(Anatomy.Name(bp)), "healed crooked", "warn", "A crushed limb: it works, but never as well");
            }
        }
        else if (!c.Downed) Note("✓", "Whole: no wounds.", "Good");
        if (c.InHospital) Note("+", "In a hospital bed: it heals faster there, and the hospital's doctors treat it.", "Accent");
        RiteStatus(c);

        // Its constitution: the four stats a body is born with, most near the middle.
        Section("Constitution");
        var con = c.Constitution;
        string[] tips =
        [
            "How much a body part takes before it fails: resilient bodies take harder blows and die of them less often",
            "How fast wounds close and blood clots",
            "How much pain it bears before it falls",
            "How well it fights off a festering wound",
        ];
        for (int i = 0; i < 4; i++)
        {
            int v = con[i];
            string word = Constitution.Word(i, v);
            string tone = v < 90 ? "warn" : v > 110 ? "good" : "dim";
            Into.AddChild(CellRow(Constitution.Names[i], 12, (v - Constitution.Min) / (float)(Constitution.Max - Constitution.Min),
                tone, word.Length > 0 ? $"{v} · {word}" : $"{v} · average", tone == "dim" ? "text" : tone,
                tip: tips[i] + " (100 is the middle; most are within 20 of it)."));
        }
        if (race.Hardiness.Length > 0) Into.AddChild(G.Para(Cap(race.Hardiness.TrimEnd('.')) + ".", "Faint"));
        string harm = HarmLine(race);
        if (harm.Length > 0) KV("Its race", harm, "dim", "How its race's body takes each kind of harm (cut, stab, blunt, bite, burn, frost)");
        KV("In water", race.Gills ? "breathes water" : c.Swimming >= Balance.SwimFloat ? "floats" : "sinks",
            race.Gills ? "good" : c.Swimming >= Balance.SwimFloat ? "hi" : "warn", "How its race's body takes to water; swimming skill is on the Skills tab");

        if (c.Wounds + c.Falls + inj.Scars.Count > 0)
        {
            Section("Scars");
            if (inj.Scars.Count > 0)
                Into.AddChild(G.Para(string.Join(" · ", inj.Scars.Select(s => $"{Anatomy.Name(s.Part)} ({Anatomy.DamageIds[(int)s.Type]})")), "Dim"));
            if (c.Wounds > 0) KV("Blows taken", $"{c.Wounds} harm borne", "dim");
            if (c.Falls > 0) KV("Struck down", G.Plural(c.Falls, "time"), "dim");
        }
    }

    private static string PainWord(float share) => share < 0.15f ? "aches" : share < 0.35f ? "sore" : share < 0.6f ? "in pain" : share < 0.85f ? "agony" : "past bearing";
    private static string TendWord(float q) => q < 0.4f ? "roughly" : q < 0.7f ? "well" : q < 0.9f ? "skilfully" : "masterfully";

    /// <summary>How its mending rite goes, if one is asked for (rites are asked for at the alchemy workshop: Inspect it), or
    /// where to ask for one when something will not heal by itself.</summary>
    private void RiteStatus(Colonist c)
    {
        var sim = _ui.Sim;
        if (c.Faction != _ui.Me || c.IsFolk || c.IsMachine || c.IsCaptive) return;
        int race = sim.Factions[c.Faction].Race;
        string workshop = Catalog.Workshop("alchemy").NameIn(race);
        if (sim.Rites.OfPatient(c.Id) is { } asked)
        {
            Section("Mending rite");
            var relic = sim.Relics.ById(asked.Relic);
            string room = sim.Rooms.ById(asked.Room)?.Name ?? workshop;
            string stage = asked.Placed ? asked.Alchemist >= 0 ? "lies in the circle while the rite is worked" : "lies in the circle, waiting for an alchemist"
                : c.CarriedBy >= 0 ? "is being carried to the circle" : "waits to be carried to the circle";
            var row = new HBoxContainer();
            row.AddChild(G.Text($"«{relic?.Name}» at {room}: {stage}", "Accent", expand: true));
            row.AddChild(G.Button(" Call off ", () => _ui.Tool.Issue(new Colony.Core.Commands.CancelRite(asked.Relic)), "Keep the relic", "Ghost"));
            Into.AddChild(row);
            return;
        }
        var inj = c.Injuries;
        if (inj.Lost == 0 && inj.Shattered == 0) return; // (the rite is for what will not heal: lost and crooked parts)
        Section("Mending rite");
        Note("•", $"What is lost will not grow back by itself: a relic spent at a {Rites.CircleType.NameIn(race).ToLowerInvariant()} makes it whole. Ask for the rite at a {workshop} (Inspect it).", "Faint");
    }
    private static string WoundTip(Wound w)
    {
        string kind = Anatomy.DamageIds[(int)w.Type];
        string s = $"A {kind} wound, {w.Severity:0.#} deep. ";
        if (w.Mortal && w.Bleed > 0) s += "An artery: it will not clot by itself. ";
        else if (w.Bleed > 0) s += w.Tended > 0 ? "Bound: it will clot. " : "Bleeding: a doctor's binding stops it sooner. ";
        if (w.Infected) s += "Festering: when the rot reaches 100% before its body does, the infection kills or takes the limb. ";
        else if (w.Infection == 0) s += "It may yet fester. ";
        return s + "Wounds heal slowly, faster tended and asleep.";
    }

    private static string HarmLine(Colony.Core.Industry.RaceBody body)
    {
        var parts = new List<string>();
        for (int i = 0; i < Anatomy.DamageTypes; i++)
        {
            float h = body.Harm[i];
            if (h < 0.97f) parts.Add($"{Anatomy.DamageIds[i]} −{(1 - h) * 100:0}%");
            else if (h > 1.03f) parts.Add($"{Anatomy.DamageIds[i]} +{(h - 1) * 100:0}%");
        }
        if (body.Healing > 1.03f) parts.Add($"heals {body.Healing:0.#}×");
        else if (body.Healing < 0.97f) parts.Add($"heals {body.Healing:0.##}×");
        if (body.Regrows) parts.Add("regrows limbs");
        return string.Join(" · ", parts);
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
        if (c.UnhappyDays == 0 && !c.NoNeeds && !c.IsChild && !c.InFamily && c.Happiness < Needs.Unhappy && Needs.InGrace(sim, c))
            Note("☺", $"Settling in: unhappiness won't drive it away for {G.Plural((int)Math.Ceiling(((long)Balance.MoodGraceDays * Balance.Day - (sim.Tick - c.Joined)) / (double)Balance.Day), "more day")}.", "Dim");

        Section("Thoughts today");
        int race = sim.Factions[c.Faction].Race;
        var rows = new List<(string Text, float Mood, string Tip, int Max)>();
        var (treat, material, art, work) = c.LikesMet(sim.Tick);
        string food = c.Starving ? "Starving" : c.Hungry ? "Hungry" : "Well fed";
        int nobleTier = Housing.NobleTier(sim, c);
        string? beneath = Housing.Beneath(c.Home, c, nobleTier);
        rows.Add((c.Home is { } h ? beneath != null ? $"Its home, {h.Name}: beneath a noble" : $"Its home, {h.Name}" : "No home of its own", today.Home,
            nobleTier > 0 ? $"Half of mood: a noble expects a finer home (finer pieces; from the second tier no lodgers, then more room){(beneath != null ? $": {beneath}" : "")}. Give one from a home's Inspect"
                          : "Half of mood: its bed, furniture and walls against what its learning expects (Housing, H)", 50));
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
            Into.AddChild(kv);
        }
        if (MathF.Abs(today.Sum - rows.Sum(r => r.Mood)) > 0.005f)
            Note("·", "Mood never goes below 0% or above 100%.", "Faint");

        if (!c.IsChild)
        {
            Section("Likes");
            static string Met(bool m) => m ? "good" : "dim";
            KV("Food", c.FavoriteFood.Name.ToLowerInvariant() + (treat ? " ✓" : ""), Met(treat), "Met when it ate one in the last day");
            KV("Material", c.LikedMaterial + (material ? " ✓" : ""), Met(material), "Met by furniture or walls of it at home");
            KV("Art", c.LikedArt.Name.ToLowerInvariant() + (art ? " ✓" : ""), Met(art), "Met by one at home");
            KV("Work", c.PreferredWork.ToString().ToLowerInvariant() + (work ? " ✓" : ""), Met(work), "Met by a day spent mostly at it (Skills tab: priorities)");
        }
        Section("Favourite things");
        // Each a label (dim) and its choice (bright), flowing across the frame.
        var favs = new HFlowContainer { MouseFilter = MouseFilterEnum.Ignore };
        favs.AddThemeConstantOverride("h_separation", (int)(GlyphTheme.Cw * 2));
        foreach (var fav in c.Favorites(sim))
        {
            var pair = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            pair.AddThemeConstantOverride("separation", (int)GlyphTheme.Cw);
            pair.AddChild(G.Text(fav.Category.Label, "Dim"));
            pair.AddChild(G.Text(fav.Choice, "Text"));
            favs.AddChild(pair);
        }
        Into.AddChild(favs);
    }

    // ---- Social ------------------------------------------------------------------------------------------------------

    /// <summary>A person's row: their name as a button that shows them, what they are to this one, a value.</summary>
    private void PersonRow(Colonist? who, string name, string relation, string value, string tone)
    {
        var row = new HBoxContainer();
        if (who != null) row.AddChild(G.Button($" {name} ", () => Sel.Select(new PickColonist(who)), $"Show {name}", "Link"));
        else row.AddChild(G.Text($" {name} ", "Faint"));
        row.AddChild(G.Text(relation, "Dim", expand: true));
        if (value.Length > 0) row.AddChild(G.Text(value + " ", tone));
        Into.AddChild(row);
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
        if (ops.Count == 0) Into.AddChild(G.Para("No one it knows well yet: opinions grow from talk.", "Faint"));
        const int shown = 12;
        foreach (var (who, op) in ops.Count > shown ? ops.Take(shown / 2).Concat(ops.TakeLast(shown / 2)) : ops)
            PersonRow(who, who!.Name, op >= 30 ? "friend" : op >= 10 ? "gets on with" : op <= -20 ? "rival" : op <= -5 ? "quarrels with" : "knows",
                op > 0 ? $"+{op}" : $"{op}", GlyphStyle.Label(GlyphStyle.Opinion(op)));
        if (ops.Count > shown) Into.AddChild(G.Para($"… and {ops.Count - shown} in between.", "Faint"));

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
            Into.AddChild(G.Para($"{Find(u.Speaker)?.Name ?? "someone gone"}: “{u.Text}”", u.Speaker == c.Id ? "Hi" : "Faint"));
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
                Into.AddChild(kv);
                foreach (var (t, s) in r.Traits)
                    Into.AddChild(G.Para($"   {Colony.Core.Relics.RelicData.TraitOf(t).Name} {Colony.Core.Relics.RelicData.Numeral(s)}: {Colony.Core.Relics.RelicData.TraitOf(t).Does(s)}", "Faint"));
            }
        }
        // The colony's other relics, handed to it with a click (who bears each now, or where it is laid).
        if (c.Faction == _ui.Me && Colony.Core.Relics.Relics.CanBear(sim, c))
        {
            var others = sim.Relics.All.Where(r => Colony.Core.Relics.Relics.HeldBy(r, c.Faction) && !(r.Place == Colony.Core.Relics.RelicPlace.Bearer && r.Holder == c.Id))
                .OrderByDescending(r => r.Rarity).ThenByDescending(r => r.Worth).ThenBy(r => r.Id).ToList();
            if (others.Count > 0)
            {
                int race = sim.Factions[c.Faction].Race;
                Section("Give a relic");
                foreach (var r in others)
                {
                    int rid = r.Id, cid = c.Id;
                    var row = new HBoxContainer();
                    var name = G.Text($" «{r.Name}»", "Text", expand: true);
                    name.AddThemeColorOverride("font_color", new Color(Colony.Core.Relics.RelicData.RarityColor(r.Rarity)));
                    name.MouseFilter = Control.MouseFilterEnum.Pass;
                    name.WithTip($"{r.Describe(race)}: {sim.Relics.Where(sim, r)}");
                    row.AddChild(name);
                    row.AddChild(G.Button(" Bear it ", () => _ui.Tool.Issue(new Colony.Core.Commands.HandRelic(rid, cid)), $"{c.Name} takes it up: its powers work for them"));
                    Into.AddChild(row);
                }
            }
        }
        Section("Carrying");
        KV("In hand", c.CarryingCount > 0 ? $"{c.CarryingCount} {c.CarryingType.Name.ToLowerInvariant()}" : "nothing", c.CarryingCount > 0 ? "hi" : "faint");
        if (!c.NoNeeds)
        {
            KV("Pack", $"{c.PackWeight:0.#}/{Balance.PackKg:0} kg · {G.Plural(c.PackedMeals, "meal")}", c.PackedMeals > 0 ? "hi" : "faint",
                "Food it takes along for work far from the stores");
            foreach (var p in c.Pack)
                Into.AddChild(G.Para($"   {p.Count} {p.Type.Name.ToLowerInvariant()}", "Dim"));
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
            Into.AddChild(G.Para("1 first … 4 last, – never. Click: next, right click: back.", "Faint"));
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
                row.AddChild(G.Text(Colonist.WorkNames[w], c.Priority(work) > 0 ? "Hi" : "Faint", cols: 14));
                row.AddChild(G.Text(liked ? "♥ likes" : "", "Mind", expand: true));
                Into.AddChild(row);
            }
        }
        SkillRows(c);
        Section("Other skills");
        var body = c.BodyOf(sim);
        KV("Swimming", $"{c.Swimming:0} of {body.SwimCap:0}", "hi", "Grows with time in the water, up to its race's cap");
        if (Inn.Performs(c) && (uint)c.Faction < (uint)sim.Factions.Count)
        {
            var art = Inn.ArtOf(c.Id);
            int skill = Inn.Skill(c), shows = sim.Inn.ShowsOf(c.Id).Shows;
            string what = art == Art.Music
                ? $"plays the {Inn.Instruments[Inn.InstrumentOf(c.Id)].Def.NameIn(sim.Factions[c.Faction].Race).ToLowerInvariant()}"
                : Inn.Artist(art);
            KV("Performer", $"{what} · {Inn.SkillWord(skill)} ({skill}) · {G.Plural(shows, "show")}", "accent",
                $"Has a performer's gift ({Inn.GiftOf(c.Id)}): at leisure takes the floor at the colony's mead hall, which makes it merrier. Skill grows with every show.");
        }
    }


    /// <summary>Its skills, group by group (docs/design/skills.md): level and word, progress to the next, gifts, and
    /// how much of the day's practice it has had (practice wears thin within a day).</summary>
    private void SkillRows(Colonist c)
    {
        var sim = _ui.Sim;
        if (!c.HasSkills) return;
        int race = (uint)c.Faction < (uint)sim.Factions.Count ? sim.Factions[c.Faction].Race : 0;
        foreach (var (group, groupName) in SkillBook.Groups)
        {
            var defs = SkillBook.All.Where(d => d.Group == group).ToList();
            if (defs.Count == 0) continue;
            Section(groupName);
            foreach (var d in defs)
            {
                int level = c.SkillLevel(d.Index);
                float xp = c.SkillXp(d.Index), from = SkillBook.XpFor(level), to = SkillBook.XpFor(Math.Min(SkillBook.MaxLevel, level + 1));
                float frac = level >= SkillBook.MaxLevel ? 1f : (xp - from) / Math.Max(1f, to - from);
                float apt = c.Aptitude(d.Index);
                string mark = apt > 1f ? " ★" : apt < 1f ? " ▾" : "";
                float today = c.SkillToday(d.Index);
                // Its tier's colour (GlyphStyle.Tier: novice dim, competent good, expert craft, master kin, legend gold).
                string tier = GlyphStyle.Tier(level);
                string tip = $"Skilled, it {d.Does}.\nLearned by {d.Trains}." + (apt > 1f ? "\n★ A gift: it learns this half again as fast." : apt < 1f ? "\n▾ Slow at it: it learns this at half pace." : "")
                    + $"\n{(level >= SkillBook.MaxLevel ? "Legendary: nothing left to learn." : $"{xp - from:0} of {to - from:0} to level {level + 1}.")}"
                    + (today > 0 ? $"\nPractised today: {today:0} (each day the first practice teaches most)." : "");
                Into.AddChild(CellRow(d.NameIn(race) + mark, 16, level / (float)SkillBook.MaxLevel + frac / SkillBook.MaxLevel, tier,
                    $"{level} · {SkillBook.LevelWord(level)}" + (today > Balance.SkillDailySoft * 0.5f ? " · weary of it" : ""),
                    tier is "dim" ? "text" : tier, level > 0 ? "text" : "faint", tip));
            }
        }
    }
    /// <summary>The labour a work type is part of (what <see cref="Colonist.PreferredWork"/> names).</summary>
    private static Labor WorkLabor(Work w) => w switch
    {
        Work.Hauling or Work.Trading => Labor.Hauling,
        Work.Industry or Work.Medicine => Labor.Industry,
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
            Into.AddChild(G.Para("Nothing told of it yet: deeds, epithets and works will be written here.", "Faint"));
        if (!c.IsMachine)
        {
            var face = Faces.Of(sim, c);
            var race = Catalog.Race(Faces.RaceOf(sim, c));
            Section("Looks");
            Into.AddChild(new FaceView(face, ColonistView.Clothes(sim, c), PortraitScale()));
            Into.AddChild(G.Para(face.Describe(face.Folk ? race.Folk : race.Colonist), "Dim"));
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
        Into.AddChild(row);
    }
}
