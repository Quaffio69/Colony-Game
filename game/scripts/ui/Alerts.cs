using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Trade;
using Colony.Core.World;
using ColonyGame.Audio;
using Godot;

namespace ColonyGame.UI;

/// <summary>How much a piece of news matters: the colour of its alert or letter and the chime it plays.</summary>
public enum Severity { Good, Info, Warning, Threat }

/// <summary>
/// How the game tells each <see cref="EventKind"/>: its severity and colour, its glyph, whether it comes as a letter
/// (the big events: a raid, a death, an envoy at the gate), a letter's title and the few lines explaining what it means
/// and what to do, and which window answers it.
/// </summary>
public static class AlertKinds
{
    public static Severity Of(EventKind k) => k switch
    {
        EventKind.Death or EventKind.Downed or EventKind.Raid or EventKind.Attack or EventKind.Captive => Severity.Threat,
        EventKind.Bad or EventKind.Loss => Severity.Warning,
        EventKind.Good or EventKind.Arrival or EventKind.Relic or EventKind.Trade => Severity.Good,
        _ => Severity.Info,
    };

    /// <summary>The theme token of a severity (red, amber, green, blue).</summary>
    public static string Tone(Severity s) => s switch { Severity.Threat => "bad", Severity.Warning => "warn", Severity.Good => "good", _ => "info" };

    /// <summary>A Label tone variation for a severity.</summary>
    public static string LabelTone(Severity s) => s switch { Severity.Threat => "Bad", Severity.Warning => "Warn", Severity.Good => "Good", _ => "Hi" };

    public static Sound Chime(Severity s) => s switch { Severity.Threat => Sound.Threat, Severity.Warning => Sound.Warning, Severity.Good => Sound.Good, _ => Sound.Info };

    /// <summary>The big events, raised as letters; everything else passes as a toast under the HUD.</summary>
    public static bool IsLetter(EventKind k) => k is EventKind.Raid or EventKind.Death or EventKind.Captive or EventKind.Arrival or EventKind.Envoy
        or EventKind.Loss or EventKind.Relic;

    /// <summary>Big threats: their letter may slow or pause the game (the Sound window's "On a big threat").</summary>
    public static bool IsBigThreat(EventKind k) => k == EventKind.Raid;

    public static string Glyph(EventKind k) => k switch
    {
        EventKind.Raid or EventKind.Attack => "‼",
        EventKind.Death => "†",
        EventKind.Downed => "↓",
        EventKind.Captive => "×",
        EventKind.Arrival => "☺",
        EventKind.Envoy => "⌂",
        EventKind.Trade => "$",
        EventKind.Loss => "↓",
        EventKind.Relic => "♦",
        EventKind.Good => "♥",
        EventKind.Bad => "!",
        _ => "•",
    };

    public static string Title(EventKind k, string text) => k switch
    {
        EventKind.Raid when text.Contains("declared war") => "War declared",
        EventKind.Raid when text.Contains("sets out") => "War band coming",
        EventKind.Raid when text.Contains("scent") => "Beasts on the scent",
        EventKind.Raid => "Raid",
        EventKind.Death => "Death",
        EventKind.Captive => "Taken captive",
        EventKind.Arrival => "Newcomer",
        EventKind.Envoy when text.Contains("(Trade, F6)") => "Trade offer",
        EventKind.Envoy when text.Contains("gift") => "A gift",
        EventKind.Envoy => "Envoy",
        EventKind.Loss => "Loss",
        EventKind.Relic => "Relic",
        _ => "News",
    };

    /// <summary>A few lines on what the event means and what to do about it.</summary>
    public static string Explain(EventKind k, string text) => k switch
    {
        EventKind.Raid => "Draft your fighters (G everyone, M the list) and meet it together, or keep everyone indoors. " +
                          "Undrafted colonists run.",
        EventKind.Death => "Their gear lies where they fell; someone will haul it back.",
        EventKind.Captive => "Free them with a colonist beside them while no guard stands near, ransom them or make peace " +
                             "in Peoples (Stats), or take the site that holds them.",
        EventKind.Arrival => "They need a bed (Housing, H), food and work (Work, J).",
        EventKind.Envoy when text.Contains("(Trade, F6)") => "Accept, counter or decline in Trade (F6).",
        EventKind.Envoy when text.Contains("gift") => "They think well of you. The goods wait where they were left.",
        EventKind.Envoy => "Answer in Peoples (Stats) before the envoy leaves. Pacts warm a people; refusing a demand " +
                           "chills them, and a people that resents you may go to war.",
        EventKind.Loss => "People stay when fed, housed and content (Colonists, C; Housing, H). Halls keep folk whose needs are met.",
        EventKind.Relic => "One of a kind, and the peoples want it. Every relic abroad is listed in Stats, Relics.",
        _ => "",
    };

    /// <summary>The window that answers a letter: (button label, window id), or null.</summary>
    public static (string Label, string Window)? Answer(EventKind k, string text) => k switch
    {
        EventKind.Raid => (" Military ", "military"),
        EventKind.Captive => (" Peoples ", "civs"),
        EventKind.Envoy when text.Contains("(Trade, F6)") => (" Trade ", "trade"),
        EventKind.Envoy => (" Peoples ", "civs"),
        EventKind.Arrival => (" Colonists ", "colonists"),
        EventKind.Relic => (" Relics ", "relics"),
        EventKind.Loss => (" Colonists ", "colonists"),
        _ => null,
    };
}

/// <summary>A letter in the stack: a big event to open and read (or a cave-in).</summary>
public sealed class Letter
{
    public required long Tick { get; init; }
    public required EventKind Kind { get; init; }
    public required string Title { get; init; }
    public required string Text { get; init; }
    public string Explain { get; init; } = "";
    public Severity Severity { get; init; }
    public int Subject { get; init; } = -1;
    public TilePos? At { get; init; }
    /// <summary>The other side it concerns (a faction id, -1: none): a people's can be shown (its capital's heart).</summary>
    public int Party { get; init; } = -1;
    public (string Label, string Window)? Answer { get; init; }
    public bool Read { get; set; }
    /// <summary>When it arrived on screen (seconds of real time): it slides in and glows a moment.</summary>
    public double Shown { get; set; }
}

/// <summary>An ongoing problem shown until it is resolved (colonists starving, a raid on the map, an envoy waiting).</summary>
public sealed class Alert
{
    public required string Key { get; init; }
    public required string Text { get; init; }
    public required string Tip { get; init; }
    public required Severity Severity { get; init; }
    public required string Glyph { get; init; }
    /// <summary>How many it concerns (a right-click hides it until this grows).</summary>
    public int Count { get; init; } = 1;
    /// <summary>Colonists it is about (by id): a click steps through them.</summary>
    public List<int> Colonists { get; init; } = new();
    /// <summary>Places it is about, when no colonist is.</summary>
    public List<TilePos> Places { get; init; } = new();
    /// <summary>A window to open on click.</summary>
    public string? Window { get; init; }
}

/// <summary>
/// The RimWorld-style alert column on the right edge, under the HUD: first the <b>alerts</b> (ongoing problems worked out
/// from the sim twice a second, shown until they are resolved), then the <b>letters</b> (the big events the sim reports,
/// newest first, each with its own chime; a raid can slow or pause the game). Coloured by severity: threat red, warning
/// amber, good green, word blue. A click jumps the camera to what it is about and opens its details (a letter opens in the
/// Letter window; an alert steps through the colonists it concerns, selecting each); a right-click dismisses (an alert
/// stays hidden until it grows). Letters fade after two days. Read-only: everything it shows comes from the sim.
/// </summary>
public partial class AlertStack : Control
{
    private readonly GameUi _ui;
    private readonly List<Letter> _letters = new();
    private List<Alert> _alerts = new();
    private readonly Dictionary<string, int> _snoozed = new(); // key -> the count it was hidden at
    private readonly Dictionary<string, int> _cycle = new();
    private readonly Dictionary<int, long> _leisureSince = new(); // colonist id -> tick it went idle
    private readonly List<AlertRow> _rows = new();
    private SimEvent? _lastEvent;
    private long _lastCaveIn = long.MinValue;
    private double _recompute;
    private float _right; // the column's right edge (px), eased
    private const int MaxLetters = 10, MaxCols = 34;

    public AlertStack(GameUi ui)
    {
        _ui = ui;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }
    public AlertStack() : this(null!) { }

    public IReadOnlyList<Letter> Letters => _letters;
    public IReadOnlyList<Alert> Alerts => _alerts;
    /// <summary>The row showing a letter (the UI self-test clicks it), or null.</summary>
    public Control? RowOf(Letter letter) => _rows.FirstOrDefault(r => r.Visible && r.L == letter);

    public override void _Ready()
    {
        if (_ui == null) return;
        // News from before this view opened is old news (a loaded game, a reloaded scene).
        if (_ui.Sim.Events.Count > 0) _lastEvent = _ui.Sim.Events[^1];
        if (_ui.Sim.RecentCaveIns.Count > 0) _lastCaveIn = _ui.Sim.RecentCaveIns[^1].Tick;
    }

    public override void _Process(double delta)
    {
        if (_ui == null || GlyphManager.Instance is not { } m || m.Cols == 0) return;
        TakeNews();
        if ((_recompute -= delta) <= 0)
        {
            _recompute = 0.5;
            _alerts = Work();
            long old = _ui.Sim.Tick - 2 * Needs.Day;
            _letters.RemoveAll(l => l.Tick < old);
        }
        Place(m);
    }

    // ---- Letters ------------------------------------------------------------------------------------------

    private void TakeNews()
    {
        var sim = _ui.Sim;
        var events = sim.Events;
        if (events.Count > 0 && !events[^1].Equals(_lastEvent))
        {
            var fresh = new List<SimEvent>();
            for (int i = events.Count - 1; i >= 0 && !events[i].Equals(_lastEvent) && fresh.Count < 16; i--) fresh.Add(events[i]);
            _lastEvent = events[^1];
            fresh.Reverse();
            foreach (var e in fresh)
                if ((e.Faction < 0 || e.Faction == _ui.Me) && AlertKinds.IsLetter(e.Kind))
                    Post(new Letter
                    {
                        Tick = e.Tick, Kind = e.Kind, Title = AlertKinds.Title(e.Kind, e.Text), Text = e.Text, Explain = AlertKinds.Explain(e.Kind, e.Text),
                        Severity = AlertKinds.Of(e.Kind), Subject = e.Subject, At = e.At, Party = e.Party, Answer = AlertKinds.Answer(e.Kind, e.Text),
                    });
        }
        foreach (var c in sim.RecentCaveIns)
        {
            if (c.Tick <= _lastCaveIn) continue;
            _lastCaveIn = c.Tick;
            Post(new Letter
            {
                Tick = c.Tick, Kind = EventKind.Bad, Title = "Cave-in", Severity = Severity.Warning, At = c.Origin,
                Text = $"{c.Tiles} tiles of ground fell {G.Plural(c.Drop, "level")} near {c.Origin.X}, {c.Origin.Y}.",
                Explain = "Ground with nothing under it and nothing beside it to hold it comes down. Dig with care under overhangs and " +
                          "leave pillars in wide halls; anyone below may be hurt.",
            }, Sound.Rumble);
        }
    }

    /// <summary>Adds a letter to the top of the stack with its chime (and, for a big threat, slows or pauses the game).</summary>
    public void Post(Letter letter, Sound? extra = null)
    {
        letter.Shown = Time.GetTicksMsec() / 1000.0;
        _letters.Insert(0, letter);
        if (_letters.Count > MaxLetters) _letters.RemoveAt(_letters.Count - 1);
        Sfx.Play(AlertKinds.Chime(letter.Severity));
        if (extra is { } s) Sfx.Play(s);
        if (AlertKinds.IsBigThreat(letter.Kind) && !_ui.Main.Online && _ui.Main.Test == null)
        {
            switch (GlyphTheme.Options.ThreatSpeed)
            {
                case "pause":
                    _ui.Main.Paused = true;
                    GlyphStatus.Say($"{letter.Title}: paused (Space resumes)");
                    break;
                case "slow" when _ui.Main.SpeedIndex > 0 && !_ui.Main.Paused:
                    _ui.Main.SpeedIndex = 0;
                    GlyphStatus.Say($"{letter.Title}: back to normal speed");
                    break;
            }
        }
    }

    /// <summary>--letters: a letter of each kind, about the colony's first colonists (screenshots of the column).</summary>
    public void Demo(bool open = false)
    {
        var who = _ui.Mine;
        Letter Make(EventKind kind, string text, int i) => new()
        {
            Tick = _ui.Sim.Tick, Kind = kind, Title = AlertKinds.Title(kind, text), Text = text, Explain = AlertKinds.Explain(kind, text),
            Severity = AlertKinds.Of(kind), Subject = who.Count > i ? who[i].Id : -1, At = who.Count > i ? who[i].Position : null,
            Answer = AlertKinds.Answer(kind, text),
        };
        Post(Make(EventKind.Relic, "A relic has been made: «Dawnbreaker», a sword of starsteel", 0));
        Post(Make(EventKind.Arrival, "A wandering champion comes to join you, drawn by the glory of your halls", 1));
        Post(Make(EventKind.Envoy, "An envoy of the Ashen Reach has come and offers a trade pact: answer in the Peoples window (Stats) before it leaves", 2));
        Post(Make(EventKind.Loss, "12 folk leave the Lower Hall, hungry", 0));
        Post(Make(EventKind.Raid, "A pack of 6 dire wolves is coming for your colony! Draft your people or keep them in", 1));
        _letters[1].Read = true;
        _letters[4].Read = true;
        if (open) Open(_letters[0]);
    }

    public void Dismiss(Letter letter)
    {
        _letters.Remove(letter);
        if (_ui.Window("letter") is LetterWindow { IsShown: true } w && w.Current == letter) w.Close();
    }

    /// <summary>Opens a letter: the camera goes to what it is about, and the Letter window shows it.</summary>
    public void Open(Letter letter)
    {
        letter.Read = true;
        GoTo(letter.Subject, letter.At, inspect: true);
        if (_ui.Window("letter") is LetterWindow w)
        {
            w.Show(letter);
            GlyphManager.Instance?.Open(w);
        }
    }

    /// <summary>Centres the camera on a colonist (selecting them, and with <paramref name="inspect"/> opening Inspect on them) or,
    /// failing that, a place; lifts the view level if it hides it.</summary>
    public void GoTo(int subject, TilePos? at, bool inspect = false)
    {
        var sim = _ui.Sim;
        var c = subject >= 0 ? sim.Colonists.FirstOrDefault(k => k.Id == subject) : null;
        TilePos? where = c?.Position ?? at;
        if (where is not { } p) return;
        if (p.Z <= 0 && sim.World.InBounds(p.X, p.Y, 0)) // a column, not a cell (an old save's landing): its top, not the world's floor
        {
            int top = sim.World.GroundLevel(p.X, p.Y);
            if (top >= 0 && top + 1 < sim.World.Height) p = new TilePos(p.X, p.Y, top + 1);
        }
        _ui.Main.FocusOn(p);
        var view = _ui.Main.View;
        bool hidden = p.Z > view.ViewLevel;
        for (int z = p.Z + 1; z <= view.ViewLevel && !hidden && z < sim.World.Height; z++) hidden = sim.World.IsSolid(p.X, p.Y, z);
        if (hidden) view.ViewLevel = p.Z + 1;
        if (c != null)
        {
            _ui.Main.Selection.Select(new PickColonist(c));
            if (inspect && _ui.Window("inspect") is { IsShown: false } window) GlyphManager.Instance?.Open(window);
        }
    }

    /// <summary>Takes the camera to a people's heart: the heart monument of its capital (its first site it still holds),
    /// at the monument's own level (a sky hall, a sea-floor town or a hold under the mountain alike).</summary>
    public void GoToCiv(int civId)
    {
        var sim = _ui.Sim;
        if ((uint)civId >= (uint)sim.Civs.All.Count) return;
        var civ = sim.Civs.All[civId];
        var capital = civ.Sites.FirstOrDefault(s => !s.Outpost && s.Heart(sim) != null) ?? civ.Sites.FirstOrDefault();
        if (capital is null)
        {
            GlyphStatus.Say($"{civ.Name} hold no site now");
            return;
        }
        GoTo(-1, capital.Center);
        GlyphStatus.Say($"{capital.Name}, the heart of {civ.Name}");
    }

    // ---- Alerts -------------------------------------------------------------------------------------------

    /// <summary>The colony's ongoing problems, worst first.</summary>
    private List<Alert> Work()
    {
        var sim = _ui.Sim;
        int me = _ui.Me;
        var list = new List<Alert>();
        var mine = sim.Colonists.Where(c => c.Faction == me && !c.IsFolk && !c.IsCaptive && !c.Dead).ToList();

        // A raid on the map: beasts come for the colony, war bands raiding it.
        var foes = new List<TilePos>();
        foreach (var a in sim.Wildlife.All)
            if (a.RaidFaction == me && !a.Dead) foes.Add(a.Position);
        int bandFoes = 0;
        var coming = new List<WarBand>();
        foreach (var b in sim.Civs.Wars.Bands)
        {
            if (b.Colony != me || b.TargetSite >= 0) continue;
            if (b.Leg == BandLeg.Marching) { coming.Add(b); continue; }
            if (b.Leg != BandLeg.Raiding) continue;
            foreach (var r in b.Members)
                if (r.Id >= 0 && sim.Colonists.FirstOrDefault(c => c.Id == r.Id) is { Dead: false } foe) { foes.Add(foe.Position); bandFoes++; }
        }
        if (foes.Count > 0)
            list.Add(new Alert
            {
                Key = "raid", Severity = Severity.Threat, Glyph = "‼", Count = foes.Count, Places = foes, Window = "military",
                Text = $"Raid · {G.Plural(foes.Count, "foe")}",
                Tip = $"Raid in progress\n{(bandFoes > 0 ? $"{G.Plural(bandFoes, "raider")} of the peoples" : "")}{(bandFoes > 0 && foes.Count > bandFoes ? " and " : "")}" +
                      $"{(foes.Count > bandFoes ? G.Plural(foes.Count - bandFoes, "beast") : "")} on the map. Draft your fighters (G) and meet them together.",
            });

        Add(list, "downed", Severity.Threat, "↓", mine.Where(c => c.Downed).ToList(), n => $"{n} downed", c => $"{c.Name} down",
            "Struck down\nThey lie where they fell until they recover, or someone tends them. A downed colonist can be killed or carried off.");
        Add(list, "starving", Severity.Threat, "%", mine.Where(c => c.Starving).ToList(), n => $"{n} starving", c => $"{c.Name} starving",
            "Starving\nNothing left in them: they will leave the colony if it goes on. Gather, farm and bake (Stocks, I shows the food).");

        if (coming.Count > 0)
        {
            long soon = coming.Min(b => b.Until) - sim.Tick;
            int hours = Math.Max(1, (int)(soon * 24 / Needs.Day));
            list.Add(new Alert
            {
                Key = "coming", Severity = Severity.Warning, Glyph = "‼", Count = coming.Count, Window = "military",
                Text = coming.Count == 1 ? $"War band coming · {hours}h" : $"{coming.Count} war bands · {hours}h",
                Tip = $"War band on the way\n{string.Join(", ", coming.Select(b => $"{b.Strength} of {sim.Civs.All[b.Civ].Name}{(b.Siege ? " (a siege)" : "")}"))}. " +
                      "The first comes in about " + G.Plural(hours, "hour") + ": gear up and get ready to draft (Military, M).",
            });
        }

        float days = Society.FoodDays(sim, me);
        if (Society.Eaters(sim, me) > 0 && days < 1)
            list.Add(new Alert
            {
                Key = "food", Severity = days <= 0 ? Severity.Threat : Severity.Warning, Glyph = "%", Window = "stocks",
                Text = days <= 0 ? "No food" : $"Food · {days:0.0} days",
                Tip = "Food running out\nGather berries, farm grain and bake bread (it feeds four times as many). Click: Stocks.",
            });

        Add(list, "leaving", Severity.Warning, "↓", mine.Where(c => !c.NoNeeds && !c.IsChild && !c.InFamily && c.UnhappyDays >= Needs.UnhappyDaysToLeave - 1).ToList(),
            n => $"{n} about to leave", c => $"{c.Name} unhappy",
            "Miserable\nThey will leave the colony tomorrow unless things get better: food, a home, rest, something to enjoy.");

        foreach (var e in sim.Civs.Diplomacy.Envoys)
            if (e.Colony == me && e.Leg == EnvoyLeg.Waiting && e.Aim != EnvoyAim.Gift)
            {
                string who = sim.Civs.All[e.Civ].Name;
                list.Add(new Alert
                {
                    Key = $"envoy{e.Id}", Severity = Severity.Info, Glyph = "⌂", Places = [e.To], Window = "civs", Colonists = e.Here ? [e.Person] : new(),
                    Text = "Envoy waiting", Tip = $"An envoy of {who} waits\nIt {e.Purpose}. Answer in Peoples (Stats) before it leaves.",
                });
            }
        int offers = sim.Trades.All.Count(d => d.State == TradeState.Offered && d.Turn == me);
        if (offers > 0)
            list.Add(new Alert
            {
                Key = "trade", Severity = Severity.Info, Glyph = "$", Count = offers, Window = "trade",
                Text = offers == 1 ? "Trade offer" : $"{offers} trade offers",
                Tip = "Trade offer waiting\nAccept, counter or decline in Trade (F6).",
            });

        int homeless = mine.Count(c => !c.NoNeeds && c.Home == null);
        if (homeless > 0)
            list.Add(new Alert
            {
                Key = "homeless", Severity = Severity.Info, Glyph = "⌂", Count = homeless, Window = "housing",
                Colonists = mine.Where(c => !c.NoNeeds && c.Home == null).Select(c => c.Id).ToList(),
                Text = $"{homeless} homeless", Tip = "Homeless\nNo bed of their own: build homes (Orders, Zones) and beds. Click: Housing.",
            });

        // Idle: at leisure (nothing to do) for over an hour of the game's day.
        long hour = Needs.Day / 24;
        var idle = new List<Colonist>();
        var seen = new HashSet<int>();
        foreach (var c in mine)
        {
            if (c.IsChild || c.NoNeeds || c.Drafted || c.Task != ColonistTask.Leisure) continue;
            seen.Add(c.Id);
            if (!_leisureSince.TryGetValue(c.Id, out long since)) _leisureSince[c.Id] = since = sim.Tick;
            if (sim.Tick - since >= hour) idle.Add(c);
        }
        foreach (var id in _leisureSince.Keys.Where(k => !seen.Contains(k)).ToList()) _leisureSince.Remove(id);
        Add(list, "idle", Severity.Info, "☺", idle, n => $"{n} idle", c => $"{c.Name} idle",
            "Idle\nNothing to do: give them orders (dig, chop, build) or let them take other work (Work, J).");

        // A right-click hides an alert until it grows (or clears and comes back).
        foreach (var key in _snoozed.Keys.Where(k => list.All(a => a.Key != k)).ToList()) _snoozed.Remove(key);
        list.RemoveAll(a => _snoozed.TryGetValue(a.Key, out int n) && a.Count <= n);
        return list;
    }

    private static void Add(List<Alert> list, string key, Severity sev, string glyph, List<Colonist> who, Func<int, string> many, Func<Colonist, string> one, string tip)
    {
        if (who.Count == 0) return;
        list.Add(new Alert
        {
            Key = key, Severity = sev, Glyph = glyph, Count = who.Count, Colonists = who.Select(c => c.Id).ToList(),
            Text = who.Count == 1 ? one(who[0]) : many(who.Count),
            Tip = tip + (who.Count > 1 ? $"\n{string.Join(", ", who.Take(8).Select(c => c.Name))}{(who.Count > 8 ? "…" : "")}" : ""),
        });
    }

    private void Click(Alert a)
    {
        int n = Math.Max(a.Colonists.Count, a.Places.Count);
        int i = _cycle.TryGetValue(a.Key, out int last) ? (last + 1) % Math.Max(1, n) : 0;
        _cycle[a.Key] = i;
        if (a.Colonists.Count > 0) GoTo(a.Colonists[i], null, inspect: true);
        else if (a.Places.Count > 0) GoTo(-1, a.Places[i]);
        if (a.Window != null && (n == 0 || a.Key is "raid" or "coming" || a.Key.StartsWith("envoy"))) _ui.OpenWindow(a.Window);
    }

    private void Snooze(Alert a)
    {
        _snoozed[a.Key] = a.Count;
        _alerts.Remove(a);
    }

    // ---- Layout -------------------------------------------------------------------------------------------

    /// <summary>Lays the rows out down the right edge: alerts, a gap, then letters; as many as fit above the hover card.</summary>
    private void Place(GlyphManager m)
    {
        float cw = GlyphTheme.Cw, ch = GlyphTheme.Ch;
        bool show = !m.MenuOpen && !m.Title;
        int maxRows = Math.Max(2, (int)((m.Rows - 14) / 1.2f));
        var items = new List<(Alert? A, Letter? L)>();
        foreach (var a in _alerts) items.Add((a, null));
        foreach (var l in _letters) items.Add((null, l));
        if (items.Count > maxRows) items = items.Take(maxRows).ToList();
        while (_rows.Count < items.Count)
        {
            var row = new AlertRow(this);
            AddChild(row);
            m.Blockers.Add(row);
            _rows.Add(row);
        }
        double now = Time.GetTicksMsec() / 1000.0;
        // The column's right edge: the screen's, or left of any window open over it (eased there, so it glides aside).
        float top = m.Origin.Y + 2.2f * ch, bottom = top + (items.Count * 1.2f + 0.35f) * ch;
        float edge = m.Origin.X + (m.Cols - 1) * cw, right = edge;
        for (int pass = 0; pass < 3; pass++)
            foreach (var w in m.Windows)
            {
                if (!w.Visible) continue;
                var r = w.GetGlobalRect();
                if (r.Position.Y < bottom && r.End.Y > top && r.End.X > right - MaxCols * cw && r.Position.X < right) right = r.Position.X - cw;
            }
        right = Math.Max(right, m.Origin.X + (MaxCols + 2) * cw);
        _right = _right <= 0 || !show ? right : _right + (right - _right) * Math.Min(1f, (float)GetProcessDeltaTime() * 14f);
        float y = 2.2f * ch;
        bool gap = false;
        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            if (i >= items.Count || !show) { row.Visible = false; row.Set(null, null); continue; }
            var (a, l) = items[i];
            if (l != null && !gap && _alerts.Count > 0) { y += 0.35f * ch; gap = true; }
            row.Set(a, l);
            int cols = Math.Min(MaxCols, row.Cells);
            float w = cols * cw;
            float slide = l != null ? (float)Math.Clamp((now - l.Shown) / 0.25, 0, 1) : 1;
            float x = _right - w + (1 - slide * slide) * (edge - _right + w + 2 * cw);
            row.Visible = true;
            row.Position = new Vector2(MathF.Round(x), m.Origin.Y + y);
            row.Size = new Vector2(w, ch);
            y += 1.2f * ch;
        }
    }

    /// <summary>One alert or letter: a glass pill with a coloured seal (letters) or chip (alerts), its text, a glow while new.</summary>
    private sealed partial class AlertRow : GlyphPanel
    {
        private readonly AlertStack _stack;
        private readonly Face _face;
        public Alert? A { get; private set; }
        public Letter? L { get; private set; }
        private bool _hover;

        public AlertRow(AlertStack stack)
        {
            _stack = stack;
            Pill = true;
            MouseDefaultCursorShape = CursorShape.PointingHand;
            _face = new Face(this);
            _face.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(_face);
            MouseEntered += () => { _hover = true; GlyphStatus.Tip = TipText(); _face.QueueRedraw(); };
            MouseExited += () => { _hover = false; GlyphStatus.Tip = null; _face.QueueRedraw(); };
        }
        public AlertRow() : this(null!) { }

        public int Cells => L != null ? 5 + L.Title.Length + 1 + Age(L).Length + 1 : A != null ? 4 + A.Text.Length + 1 : 4;

        public void Set(Alert? a, Letter? l)
        {
            bool changed = a != A || l != L || (a != null && A != null && a.Text != A.Text);
            (A, L) = (a, l);
            if (changed && _hover) GlyphStatus.Tip = TipText();
            _face.QueueRedraw();
        }

        private string? TipText() =>
            L != null ? $"{L.Title}\n{L.Text}\nClick: open and go there · Right-click: dismiss"
            : A != null ? $"{A.Tip}\nClick: {(A.Colonists.Count + A.Places.Count > 1 ? "go to the next" : "go there")} · Right-click: hide"
            : null;

        public string Age(Letter l)
        {
            long ticks = Math.Max(0, _stack._ui.Sim.Tick - l.Tick);
            long hours = ticks * 24 / Needs.Day;
            return hours < 1 ? "now" : hours < 24 ? $"{hours}h" : $"{hours / 24}d";
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is not InputEventMouseButton { Pressed: true } b) { base._GuiInput(e); return; }
            AcceptEvent();
            if (b.ButtonIndex == MouseButton.Left)
            {
                Sfx.Click();
                if (L != null) _stack.Open(L);
                else if (A != null) _stack.Click(A);
            }
            else if (b.ButtonIndex == MouseButton.Right)
            {
                if (L != null) _stack.Dismiss(L);
                else if (A != null) _stack.Snooze(A);
                GlyphStatus.Tip = null;
            }
        }

        private sealed partial class Face : GlyphControl
        {
            private readonly AlertRow _r;
            public Face(AlertRow r) { _r = r; MouseFilter = MouseFilterEnum.Ignore; }
            public Face() : this(null!) { }

            public override void _Process(double delta)
            {
                if (_r?.L is { } l && (!l.Read || Time.GetTicksMsec() / 1000.0 - l.Shown < 1.5)) QueueRedraw(); // the glow of a new letter
            }

            public override void _Draw()
            {
                if (_r == null) return;
                float h = Size.Y;
                if (_r.L is { } l)
                {
                    var tone = Tok(AlertKinds.Tone(l.Severity));
                    double age = Time.GetTicksMsec() / 1000.0 - l.Shown;
                    float glow = age < 1.5 ? (float)(1 - age / 1.5) : !l.Read ? 0.12f + 0.1f * MathF.Sin((float)age * 3f) : 0;
                    if (glow > 0) GlyphDraw.Round(this, new Rect2(0, 0, Size.X, h), tone with { A = 0.18f * glow + 0.05f }, h / 2);
                    if (_r._hover) GlyphDraw.Round(this, new Rect2(0, 0, Size.X, h), GlyphTheme.Tok("text", 0.08f), h / 2);
                    // The seal: a solid pill in the severity's colour with the kind's glyph cut out of it.
                    var seal = new Rect2(0.25f * Cw, 0.12f * h, 3.2f * Cw, 0.76f * h);
                    GlyphDraw.Round(this, seal, l.Read ? tone with { A = 0.55f } : tone, seal.Size.Y / 2);
                    GlyphDraw.Glyph(this, AlertKinds.Glyph(l.Kind), new Rect2(seal.Position.X + 1.1f * Cw, 0, Cw, h), Tok("bg"));
                    float x = 4.2f * Cw;
                    string age2 = _r.Age(l);
                    float tw = Size.X - x - (age2.Length + 1.2f) * Cw;
                    GlyphDraw.Text(this, l.Title, new Vector2(x, 0), tw, l.Read ? Tok("text") : Tok("hi"), bold: !l.Read);
                    GlyphDraw.Text(this, age2, new Vector2(Size.X - (age2.Length + 1) * Cw, 0), age2.Length * Cw + 2, Tok("faint"));
                }
                else if (_r.A is { } a)
                {
                    var tone = Tok(AlertKinds.Tone(a.Severity));
                    if (a.Severity == Severity.Threat)
                    {
                        float pulse = 0.5f + 0.5f * MathF.Sin(Time.GetTicksMsec() / 1000f * 4f);
                        GlyphDraw.Round(this, new Rect2(0, 0, Size.X, h), tone with { A = 0.1f + 0.1f * pulse }, h / 2);
                        QueueRedraw();
                    }
                    if (_r._hover) GlyphDraw.Round(this, new Rect2(0, 0, Size.X, h), GlyphTheme.Tok("text", 0.08f), h / 2);
                    GlyphDraw.Chip(this, a.Glyph, new Vector2(1.1f * Cw, 0), tone);
                    GlyphDraw.Text(this, a.Text, new Vector2(3.2f * Cw, 0), Size.X - 3.8f * Cw, tone, bold: a.Severity >= Severity.Warning);
                }
            }
        }
    }
}

/// <summary>
/// A letter opened from the alert column: its title over what happened, when, a few lines on what it means and what to
/// do, and buttons: go to what it is about, the window that answers it (Military, Peoples, Trade...), dismiss.
/// </summary>
public partial class LetterWindow : GlyphWindow
{
    private readonly GameUi _ui;
    public Letter? Current { get; private set; }

    public LetterWindow(GameUi ui) : base("letter", "Letter", "≡", "accent", "")
    {
        _ui = ui;
        MinCols = 36;
        MinRows = 10;
        Default = new WindowState { X = -38, Y = 3, W = 46, H = 19 };
    }
    public LetterWindow() : this(null!) { }

    public void Show(Letter letter)
    {
        Current = letter;
        Callable.From(Rebuild).CallDeferred(); // deferred: a click may have come from this window
    }

    protected override void Build()
    {
        if (Current is not { } l)
        {
            Content.AddChild(G.Para("No letter open. Letters come in on the right edge: click one to read it.", "Faint"));
            return;
        }
        var tone = GlyphTheme.Tok(AlertKinds.Tone(l.Severity));
        Content.AddChild(new GlyphTitle(AlertKinds.Glyph(l.Kind), tone, l.Title, $"{GameUi.Date(l.Tick)} · {Word(l.Severity)}"));
        Content.AddChild(G.Gap(0.25f));
        Content.AddChild(G.Para(l.Text, AlertKinds.LabelTone(l.Severity)));
        if (l.Explain.Length > 0)
        {
            Content.AddChild(G.Gap());
            Content.AddChild(G.Para(l.Explain, "Dim"));
        }
        var buttons = new HBoxContainer();
        if (l.Subject >= 0 || l.At != null)
            buttons.AddChild(G.Button(" Go to ", () => _ui.Alerts?.GoTo(l.Subject, l.At, inspect: true), "Centre the camera on it (and Inspect whom it is about)", "Primary"));
        if (_ui.Sim.Civs.OfFaction(l.Party) is { } civ)
        {
            int civId = civ.Id;
            buttons.AddChild(G.Button(" Show civilization ", () => _ui.Alerts?.GoToCiv(civId), $"Take the camera to {civ.Name}'s heart: the monument of their capital"));
        }
        if (l.Answer is { } answer) buttons.AddChild(G.Button(answer.Label, () => _ui.OpenWindow(answer.Window), "Answer it there"));
        buttons.AddChild(G.Spacer());
        buttons.AddChild(G.Button(" Dismiss ", () =>
        {
            _ui.Alerts?.Dismiss(l);
            Current = null;
            Callable.From(Close).CallDeferred();
        }, "Take it off the stack (a right-click on the letter does too)"));
        Footer.AddChild(buttons);
    }

    private static string Word(Severity s) => s switch { Severity.Threat => "a threat", Severity.Warning => "a warning", Severity.Good => "good news", _ => "word" };
}
