using System;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Lore;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The Chronicle's Heraldry tab (docs/design/culture.md, section 2): the colony's banner, drawn and blazoned, with a
/// designer (each part stepped through, or rolled anew; every change is a <see cref="Colony.Core.Commands.SetBanner"/>), and
/// its heroes: the colonists who earned an epithet, and those named of old who are gone.
/// </summary>
public partial class ChronicleWindow
{
    private long _heraldryKey = long.MinValue;

    private void TickHeraldry()
    {
        var sim = _ui.Sim;
        var f = sim.Factions[Math.Clamp(_ui.Me, 0, sim.Factions.Count - 1)];
        long key = f.Banner.Hash() * 7 + f.Race + (long)sim.Epithets.Version * 1009 + sim.Chronicle.Version * 31L + sim.Colonists.Count * 131071L + _ui.Me;
        if (key == _heraldryKey) return;
        _heraldryKey = key;
        _lastVersion = -1; // (the history tab rebuilds when shown again)
        G.Clear(Content);
        BannerDesigner(f);
        Heroes(f);
    }

    private void BannerDesigner(Faction f)
    {
        var b = f.Banner;
        Content.AddChild(new GlyphSection($"The banner of {f.Name}"));
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", (int)(GlyphTheme.Cw * 2));
        row.AddChild(new GlyphBanner(b, f.Race, 13, 9, $"{f.Name}\n{Heraldry.Blazon(b, f.Race)}"));
        var parts = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        parts.AddChild(G.Para(Heraldry.Blazon(b, f.Race), "Hi"));
        parts.AddChild(G.Gap(0.3f));
        var t = Heraldry.Tinctures;
        int T(int i) => (i + t.Count) % t.Count;
        Part(parts, "Field", t[b.Field].Name, Swatch(b.Field), d => b with { Field = (byte)T(b.Field + d) });
        Part(parts, "Division", Heraldry.DivisionName(b.Division), null, d => b with { Division = (byte)((b.Division + d + Heraldry.DivisionCount) % Heraldry.DivisionCount) });
        if (b.Division != 0) Part(parts, "Second", t[b.Second].Name, Swatch(b.Second), d => b with { Second = (byte)T(b.Second + d) });
        Part(parts, "Charge", Heraldry.ChargeOf(f.Race, b.Charge).Name, null, d => b with { Charge = (byte)((b.Charge + d + Heraldry.ChargeCount) % Heraldry.ChargeCount) });
        Part(parts, "Ink", t[b.Ink].Name, Swatch(b.Ink), d => b with { Ink = (byte)T(b.Ink + d) });
        parts.AddChild(G.Gap(0.3f));
        var buttons = new HBoxContainer();
        buttons.AddChild(G.Button(" Roll anew ", () => Fly(Heraldry.Roll((int)(_ui.Sim.Tick % int.MaxValue) + System.Environment.TickCount, f.Id)),
            "A new banner by the old rule, metal on colour", "Ghost"));
        parts.AddChild(buttons);
        row.AddChild(parts);
        Content.AddChild(row);
        Content.AddChild(G.Gap(0.3f));
        Content.AddChild(G.Para("Every colony and people flies one. The peoples know you by it: it shows by your name in the hub and the Peoples window.", "Faint"));
    }

    private static Color Swatch(int tincture)
    {
        uint rgb = Heraldry.Tinctures[tincture].Rgb;
        return new Color(((rgb >> 16) & 0xff) / 255f, ((rgb >> 8) & 0xff) / 255f, (rgb & 0xff) / 255f);
    }

    /// <summary>One part of the banner: its name, ◄ and ► to step through what it can be, and its value.</summary>
    private void Part(VBoxContainer into, string label, string value, Color? swatch, Func<int, Banner> step)
    {
        var row = new HBoxContainer();
        row.AddChild(G.Text(label, "Faint", cols: 9));
        row.AddChild(G.Button(" ◄ ", () => Fly(step(-1)), $"The {label.ToLowerInvariant()} before", "Ghost"));
        if (swatch is { } c) row.AddChild(new GlyphChip("■", c));
        row.AddChild(G.Text(value, "Text", cols: 16));
        row.AddChild(G.Button(" ► ", () => Fly(step(1)), $"The next {label.ToLowerInvariant()}", "Ghost"));
        into.AddChild(row);
    }

    private void Fly(Banner b) => _ui.Tool.Issue(new Colony.Core.Commands.SetBanner(b));

    private void Heroes(Faction f)
    {
        var sim = _ui.Sim;
        var living = sim.Colonists.Where(c => c.Faction == f.Id && c.Epithet.Length > 0 && !c.Dead).ToList();
        var namings = sim.Chronicle.Of(f.Id).Where(e => e.Kind == ChronicleKind.Epithet).ToList();
        Content.AddChild(G.Gap(0.4f));
        Content.AddChild(new GlyphSection($"Its heroes · {living.Count}"));
        if (living.Count == 0)
            Content.AddChild(G.Para("Nobody has earned a name yet. Epithets come only from great deeds: blows enough to fell a dozen, falling and rising again and again, " +
                                    "a great beast slain, a friend avenged, a wonder raised, a relic of legend, a captivity survived, a shelf of history written.", "Faint"));
        foreach (var c in living.OrderByDescending(c => Epithets.Def(c.Epithet)?.Rank ?? 0))
        {
            var hero = c;
            var naming = namings.LastOrDefault(e => e.About(c.Id));
            var r = new GlyphRow { Clickable = true };
            int rank = Epithets.Def(c.Epithet)?.Rank ?? 1;
            r.AddChild(new GlyphChip("☼", rank >= 3 ? "accent" : "hi"));
            var text = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
            text.AddChild(G.Text(Epithets.Called(sim, c), rank >= 3 ? "Accent" : "Text", bold: true));
            if (naming is not null)
                text.AddChild(G.Para($"{naming.Text}. {Calendar.Full(naming.Tick, Colony.Core.Industry.Catalog.Skin)}", "Dim"));
            r.AddChild(text);
            r.Pressed += () =>
            {
                _ui.Main.FocusOn(hero.Position);
                _ui.Main.Selection.Select(new PickColonist(hero));
            };
            Content.AddChild(r.WithTip($"{Epithets.Called(sim, c)}\n{c.Wounds} health lost to blows · struck down {G.Plural(c.Falls, "time")} · {G.Plural(c.Felled, "foe")} felled. Click to find."));
        }
        var gone = namings.Where(e => e.Subjects.Length > 0 && !living.Any(c => c.Id == e.Subjects[0]))
            .GroupBy(e => e.Subjects[0]).Select(g => g.Last()).ToList();
        if (gone.Count == 0) return;
        Content.AddChild(G.Gap(0.3f));
        Content.AddChild(new GlyphSection($"Named of old · {gone.Count}"));
        foreach (var e in gone)
            Content.AddChild(G.Row(new GlyphChip("·", "faint"), G.Para($"{e.Title[(e.Title.StartsWith("The Naming of ", StringComparison.Ordinal) ? 14 : 0)..]}: {e.Text}", "Faint")));
    }
}
