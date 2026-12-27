using System;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Lore;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Faith (Manage; docs/design/culture.md, Faith): the gods the colony knows, each a card with its sigil, its name and realm
/// in the colony's words, its temper, the offerings it takes, its believers, its temples and how it regards the colony (a
/// vague word: the boons themselves stay hidden). Gods the colony has not heard of are only counted. Temples are dedicated
/// from their own panel (Inspect).
/// </summary>
public partial class FaithWindow : GlyphWindow
{
    private readonly GameUi _ui;
    private long _key = long.MinValue;

    public FaithWindow(GameUi ui) : base("faith", "Faith", "†", "accent", "")
    {
        _ui = ui;
        MinCols = 40;
        Default = new WindowState { X = 5, Y = 4, W = 132, H = 42 };
    }
    public FaithWindow() : this(null!) { }

    protected override void Build() => _key = long.MinValue;

    public override void Tick()
    {
        var sim = _ui.Sim;
        int me = Math.Clamp(_ui.Me, 0, sim.Factions.Count - 1);
        long key = sim.Faith.Version * 31L + sim.Colonists.Count * 1009L + (sim.Tick / Balance.Day) * 131071L + me * 7 + sim.Factions[me].Race * 3 + sim.Rooms.Version * 8191L;
        if (key == _key) return;
        _key = key;
        Rebuild(sim, me);
    }

    private void Rebuild(ColonySim sim, int me)
    {
        G.Clear(Content);
        var f = sim.Factions[me];
        int race = f.Race;
        if (f.IsCiv) { Content.AddChild(G.Para("A people's gods are its own.")); return; }
        var faith = sim.Faith;
        var known = faith.KnownGods(me).ToList();
        Content.AddChild(new GlyphSection($"The gods of {f.Name}"));
        Content.AddChild(G.Para("Every people worships the same gods under its own names. Each of your champions holds one god, brought with them; " +
                                "your colony knows only the gods its people (and the peoples you have pacts with) have brought it. Dedicate a temple to a god " +
                                "from the temple's own panel: it draws the champions living in its sphere to that god, and burns the god's offerings from its crates. " +
                                "The gods notice what they are given and how widely they are held.", "Dim"));
        int unknown = faith.Pantheon.Count - known.Count;
        if (faith.Pantheon.Count > 0)
            Content.AddChild(G.Para(unknown > 0 ? $"{G.Plural(unknown, "god")} of the world {(unknown == 1 ? "is" : "are")} not yet known to {f.Name}: newcomers or a pact may bring word."
                : $"{f.Name} knows every god of the world.", "Faint"));
        Content.AddChild(G.Gap(0.4f));
        if (known.Count == 0) { Content.AddChild(G.Para("Your people have not yet spoken of their gods (at the day's turn).", "Faint")); return; }
        var flow = new HFlowContainer();
        flow.AddThemeConstantOverride("h_separation", (int)(GlyphTheme.Cw * 2));
        flow.AddThemeConstantOverride("v_separation", (int)(GlyphTheme.Ch * 0.6f));
        int favoured = faith.Favoured(me);
        foreach (int g in known.OrderByDescending(g => g == favoured).ThenByDescending(g => faith.Believers(sim, me, g).Count()).ThenBy(g => g))
            flow.AddChild(GodCard(sim, me, race, g, g == favoured));
        Content.AddChild(flow);
    }

    private const int CardCols = 38;

    private Control GodCard(ColonySim sim, int me, int race, int god, bool favoured)
    {
        var faith = sim.Faith;
        var def = faith.God(god);
        var card = new VBoxContainer { CustomMinimumSize = new Vector2(CardCols * GlyphTheme.Cw, 0) };
        card.AddThemeConstantOverride("separation", 0);
        string tone = Tone(def.Domain);
        card.AddChild(G.Text($"{(favoured ? "★ " : "")}{Faith.Cap(def.NameIn(race))}".ToUpperInvariant(), tone, bold: true, align: HorizontalAlignment.Center, expand: true));
        card.AddChild(G.Text($"god of {def.RealmIn(race)}", "Faint", align: HorizontalAlignment.Center, expand: true));
        foreach (var line in Sigil(def.Domain))
            card.AddChild(G.Text(line, tone, align: HorizontalAlignment.Center, expand: true));
        var believers = faith.Believers(sim, me, god).ToList();
        int devotion = believers.Count == 0 ? 0 : (int)believers.Average(c => faith.BeliefOf(c.Id)!.Value.Devotion);
        var temples = faith.TemplesOf(sim, me, god).ToList();
        card.AddChild(new GlyphKV("♦", GlyphTheme.Tok("hi"), "Temper", def.Temper, "hi"));
        card.AddChild(new GlyphKV("☺", GlyphTheme.Tok("accent"), "Believers",
            believers.Count == 0 ? "none" : $"{believers.Count}, {Faith.DevotionWord(devotion)}", believers.Count == 0 ? "faint" : "accent"));
        card.AddChild(new GlyphKV("▲", GlyphTheme.Tok("good"), "Temples", temples.Count == 0 ? "none" : string.Join(", ", temples.Select(t => t.Name)), temples.Count == 0 ? "faint" : "good"));
        string regard = faith.Regard(me, god);
        card.AddChild(new GlyphKV("☼", GlyphTheme.Tok(regard is "generous" or "pleased" ? "good" : regard == "watchful" ? "hi" : "faint"), "Its regard", regard,
            regard is "generous" or "pleased" ? "good" : "dim"));
        string offerings = string.Join(", ", def.Sacrifices.Take(4).Select(s => s.Item.Name.ToLowerInvariant()));
        card.AddChild(G.Para($"Takes offerings of {offerings}.", "Dim"));
        if (believers.Count > 0)
            card.AddChild(G.Para(string.Join(", ", believers.OrderByDescending(c => faith.BeliefOf(c.Id)!.Value.Devotion).ThenBy(c => c.Id).Take(6).Select(c => c.Name))
                                 + (believers.Count > 6 ? $" and {believers.Count - 6} more" : ""), "Faint"));
        if (def.WantsFolk)
        {
            string folkName = Colony.Core.Industry.Catalog.Race(race).FolkPlural.ToLowerInvariant();
            card.AddChild(G.Para(faith.DemandOf(me) is { } ask && ask.God == god
                ? $"† It asks for {ask.Count} {folkName}, given to it alive. Answer at its temple."
                : $"† It asks for {folkName}, given to it alive, once it has a temple.", "Bad"));
        }
        if (favoured) card.AddChild(G.Para($"The god most devoutly held in {sim.Factions[me].Name}.", "Accent"));
        return card;
    }

    /// <summary>A domain's colour token.</summary>
    public static string Tone(Domain d) => d switch
    {
        Domain.Forge => "Warn", Domain.Harvest => "Good", Domain.Sea => "Info", Domain.War => "Bad",
        Domain.Lore => "Accent", Domain.Hearth => "Hi", Domain.Fortune => "Accent", _ => "Dim",
    };

    /// <summary>A god's sigil: a small glyph drawing of its domain.</summary>
    public static string[] Sigil(Domain d) => d switch
    {
        Domain.Forge => ["   ) ( )   ", "  (  )  (  ", " ▄███████▄ ", "   ▀███▀   ", "  ▄█████▄  "],
        Domain.Harvest => ["  \\ │ /    ", " ─ ☼ ─  ψ  ", "  / │ \\ ψψψ", " ψ  ψ ψψψψψ", "▓▓▓▓▓▓▓▓▓▓▓"],
        Domain.Sea => ["    ~~~    ", "  ~ ╱▀▀╲ ~ ", " ~ ( ◉  )≈ ", "≈≈≈╲▄▄╱≈≈≈", "≈≈≈≈≈≈≈≈≈≈≈"],
        Domain.War => ["     ▲     ", "  ╲  ║  ╱  ", "   ╲ ║ ╱   ", "  ══╬═╬══  ", "     ║     "],
        Domain.Lore => ["  ╭──┬──╮  ", "  │≡≡│≡≡│  ", "  │≡≡│≡≡│  ", "  ╰──┴──╯  ", "    (◉)    "],
        Domain.Hearth => ["    ╱▀╲    ", "   ╱   ╲   ", "  │ ┌─┐ │  ", "  │ │♨│ │  ", " ▀▀▀▀▀▀▀▀▀ "],
        Domain.Fortune => ["  ·  ★  ·  ", "    ╱◊╲    ", " ★ ◊ ✦ ◊ ★ ", "    ╲◊╱    ", "  ·  ★  ·  "],
        _ => ["    ___    ", "   (o o)   ", "   ( ∆ )   ", "   /|||\\   ", "  ═══════  "],
    };
}
