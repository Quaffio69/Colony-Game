using System;
using System.Linq;
using Colony.Core.Industry;
using Colony.Core.Lore;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The dev window's Statues tab (docs/design/culture.md, Statues): rolls statues as carvers will, without carving any. Pick
/// what it shows (anything, or a subject and which), the stuff, the size, whose carvers (each race's voice and likeness)
/// and the carver, then reroll the seed; the portrait and the description it makes appear below, with the facts both are
/// made from. "Place it" hands the same choices to the statue tool (in dev mode it stands at once, rolled afresh).
/// </summary>
public static class Sandbox
{
    private static StatueOrder _order = StatueOrder.Any;
    private static int _material, _race = -1, _seed = 1, _carver = -1;
    private static StatueSize _size;

    /// <summary>Changes whenever a choice does (the window redraws).</summary>
    public static string Key => $"{_order}|{_material}|{_race}|{_seed}|{_carver}|{_size}";

    /// <summary>Opens with choices (--statue=SUBJECT[:REF][,MATERIAL][,grand][,seed=N][,race=N]: the screenshot check).</summary>
    public static void Configure(string spec)
    {
        foreach (var part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "grand") _size = StatueSize.Grand;
            else if (part.StartsWith("seed=") && int.TryParse(part[5..], out int s)) _seed = s;
            else if (part.StartsWith("race=") && int.TryParse(part[5..], out int r)) _race = r;
            else if (Statues.MaterialIndex(part) is var m and >= 0) _material = m;
            else
            {
                var bits = part.Split(':');
                if (Enum.TryParse<StatueSubject>(bits[0], true, out var subject))
                    _order = new StatueOrder(false, subject, bits.Length > 1 && int.TryParse(bits[1], out int id) ? id : -1);
            }
        }
    }

    public static void Build(GameUi ui, Control content, Action redraw)
    {
        var sim = ui.Sim;
        int me = ui.Main.Player;
        int race = _race >= 0 ? _race : (uint)me < (uint)sim.Factions.Count ? sim.Factions[me].Race : 0;
        content.AddChild(new GlyphSection("Statue sandbox"));
        content.AddChild(G.Para("Roll statues as carvers will, without carving one: what it shows, its stuff and size, whose carvers. " +
                                "The picture and the words are made from the same facts.", "Faint"));
        void Row(string name, string value, Action<int> step)
        {
            var row = new HBoxContainer();
            row.AddChild(G.Text(name, "Dim", expand: true));
            row.AddChild(G.Button("◄", () => { step(-1); redraw(); }, $"{name}: back"));
            row.AddChild(G.Text(value, "Hi", bold: true, cols: 20, align: HorizontalAlignment.Center));
            row.AddChild(G.Button("►", () => { step(1); redraw(); }, $"{name}: on"));
            content.AddChild(row);
        }
        int n = Statues.Materials.Count;
        Row("Shows", StatueChoices.SubjectName(_order.Random ? null : _order.Subject), by => _order = StatueChoices.StepSubject(_order, by));
        if (!_order.Random && _order.Subject != StatueSubject.Imagined)
            Row("Which", StatueChoices.WhichName(sim, me, _order), by => _order = StatueChoices.StepWhich(sim, me, _order, by));
        Row("Stuff", Statues.Material(_material).Word, by => _material = (_material + by + n) % n);
        Row("Size", _size == StatueSize.Grand ? "grand (fine)" : "small (coarse)", _ => _size = _size == StatueSize.Grand ? StatueSize.Small : StatueSize.Grand);
        int races = Catalog.Races.Count;
        Row("Carvers", Catalog.Race(race).Colonists, by => _race = (race + by + races) % races);
        var people = Statues.Living(sim, me).OrderBy(c => c.Id).ToList();
        var carver = people.FirstOrDefault(c => c.Id == _carver);
        Row("Carver", carver?.Name ?? "nobody (quality rolled)", by =>
        {
            int at = carver == null ? 0 : people.IndexOf(carver) + 1;
            at = (at + by + people.Count + 1) % (people.Count + 1);
            _carver = at == 0 ? -1 : people[at - 1].Id;
        });
        var bar = new HBoxContainer();
        bar.AddChild(G.Text($"Seed {_seed}", "Dim", expand: true));
        bar.AddChild(G.Button(" Reroll ", () => { _seed = unchecked(_seed * 1103515245 + 12345) & 0x7fffffff; redraw(); }, "Another statue from the same choices"));
        bar.AddChild(G.Button(" Place it ", () => Callable.From(() =>
        {
            ui.Tool.StatueMaterial = _material;
            ui.Tool.StatueSize = _size;
            ui.Tool.StatueOrder = _order;
            ui.Tool.SelectStatue();
            GlyphStatus.Say("Statue tool: click the floor to place it");
        }).CallDeferred(), "Hand these choices to the statue tool (in dev mode it stands at once, rolled afresh)"));
        content.AddChild(bar);

        var d = Statues.Design(sim, me, _material, _size, _order, _seed, carver, race);
        if (Main.Arg("--statue-pair") is { } pair && d.Figures.Length == 1) // (a check of how a moment's two figures stand: with a beast, or a second person)
            d = new StatueDesign
            {
                Material = d.Material, Size = d.Size, Subject = StatueSubject.Moment, SubjectName = "The Slaying of the Beast", SubjectText = "a beast was slain",
                SubjectNames = ["The hero", "Their friend"], Turn = d.Turn, Base = d.Base, Inscribed = d.Inscribed, Quality = d.Quality, Race = d.Race, Seed = d.Seed,
                Figures = [d.Figures[0], pair == "person" ? StatueFigure.Person((ulong)_seed * 7919, Catalog.Race(race).Look) : StatueFigure.Of(Colony.Core.Nature.Animals.ByIndex(_seed % Colony.Core.Nature.Animals.All.Count))],
            };
        content.AddChild(G.Gap(0.3f));
        content.AddChild(new GlyphSection(d.Title));
        content.AddChild(new StatuePortrait(d, d.Size == StatueSize.Grand ? 30 : 24));
        content.AddChild(G.Gap(0.3f));
        content.AddChild(G.Para(d.Description, "Text"));
        content.AddChild(G.Gap(0.3f));
        string turn = d.Figures[0].Kind == FigureKind.Person ? (d.Turn < 0 ? "head turned left" : d.Turn > 0 ? "head turned right" : "facing out") : "a beast";
        string figures = string.Join(" and ", d.Figures.Select(f => f.Kind == FigureKind.Beast ? f.Animal.Name.ToLowerInvariant() : $"a {f.Look} bust"));
        content.AddChild(G.Para($"Facts: {figures}; {turn}; {(d.Base == 1 ? "round drum" : d.Base == 2 ? "stepped base" : "square plinth")}" +
                                $"{(d.Inscribed ? ", inscribed" : "")}; {d.Stuff.Class.ToString().ToLowerInvariant()}; quality {d.Quality} of 4; " +
                                $"{(d.Size == StatueSize.Grand ? "grand: its own model in the world, fine glyphs" : "small: the stuff's model in the world, coarse glyphs")}.", "Faint"));
    }
}
