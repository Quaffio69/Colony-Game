using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Lore;
using Colony.Core.Net;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Statues (<see cref="Statues"/>, <see cref="StatueText"/>; docs/design/culture.md, Statues): placed, carved,
/// designed from hashes, described from the same facts their portrait draws, saved.</summary>
public class StatueTests
{
    private static ColonySim Flat(int colonists = 2)
    {
        var w = new VoxelWorld(40, 40, 16);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 40; y++)
        for (int x = 0; x < 40; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w) { NeedsEnabled = false };
        for (int i = 0; i < colonists; i++) sim.AddColonist(i == 0 ? "Brannoc Tallow" : "Ilse Vane", new TilePos(4 + i, 4, 4));
        return sim;
    }

    [Fact]
    public void Materials_CoverEveryClass_AndCodesRoundTrip()
    {
        foreach (StatueClass c in Enum.GetValues<StatueClass>())
            Assert.Contains(Statues.Materials, m => m.Class == c);
        foreach (var m in Statues.Materials)
        {
            Assert.True(m.SmallCost > 0 && m.GrandCost > m.SmallCost, m.Id);
            foreach (var size in new[] { StatueSize.Small, StatueSize.Grand })
                Assert.Equal((m.Index, size), Statues.Decode(Statues.Code(m.Index, size)));
            Assert.Equal(m.Item, Constructions.StatueCost(Statues.Code(m.Index, StatueSize.Grand)).Material);
        }
    }

    [Fact]
    public void Design_IsDeterministic_AndVariesWithTheSeed()
    {
        var sim = Flat();
        var a = Statues.Design(sim, 0, 2, StatueSize.Small, StatueOrder.Any, 1234, null);
        var b = Statues.Design(sim, 0, 2, StatueSize.Small, StatueOrder.Any, 1234, null);
        Assert.Equal(a.Key, b.Key);
        Assert.Equal(a.Title, b.Title);
        Assert.Equal(a.Description, b.Description);
        var texts = Enumerable.Range(0, 40).Select(s => Statues.Design(sim, 0, s % Statues.Materials.Count, StatueSize.Small, StatueOrder.Any, s * 7919, null).Description).ToHashSet();
        Assert.True(texts.Count > 30, "many seeds, many descriptions");
    }

    [Fact]
    public void Descriptions_AgreeWithTheFactsThePortraitDraws()
    {
        var sim = Flat();
        sim.Chronicle.Record(sim, sim.Colonists[0], ChronicleKind.BeastSlain, "The Slaying of the Basilisk", "Brannoc Tallow slew a basilisk", 2)!.Beast = 3;
        sim.Chronicle.Record(sim, 0, ChronicleKind.War, "The War with the Ashkin", "War was declared on the Ashkin", 3);
        var orders = new List<StatueOrder> { StatueOrder.Any };
        foreach (StatueSubject s in Enum.GetValues<StatueSubject>()) orders.Add(new StatueOrder(false, s, -1));
        for (int race = 0; race < Catalog.Races.Count; race++)
        {
            sim.Factions[0].Race = race;
            for (int seed = 0; seed < 120; seed++)
            foreach (var order in orders)
            {
                var d = Statues.Design(sim, 0, seed % Statues.Materials.Count, seed % 2 == 0 ? StatueSize.Small : StatueSize.Grand, order, seed * 31 + 5, seed % 3 == 0 ? null : sim.Colonists[1]);
                var pieces = StatueText.Pieces(d);
                var keys = pieces.Select(p => p.Key).ToList();
                foreach (var (key, text) in pieces)
                {
                    Assert.DoesNotContain("{", text);
                    Assert.False(string.IsNullOrWhiteSpace(text), key);
                }
                Assert.DoesNotContain("{", d.Title);
                Assert.Contains(keys, k => k.StartsWith("open.") && k.EndsWith(d.Size == StatueSize.Grand ? ".grand" : ".small"));
                Assert.Contains(keys, k => k == (d.Figures.Length > 1 ? $"open.group.{(d.Size == StatueSize.Grand ? "grand" : "small")}" : k));
                // The head's turn and the base's shape are said as drawn.
                var main = d.Figures[0];
                if (main.Kind == FigureKind.Person)
                    Assert.Contains(d.Turn < 0 ? "turn.left" : d.Turn > 0 ? "turn.right" : "turn.front", keys);
                else
                    Assert.DoesNotContain(keys, k => k.StartsWith("turn."));
                Assert.Contains(d.Base switch { 1 => "base.round", 2 => "base.stepped", _ => "base.square" }, keys);
                Assert.Equal(d.Inscribed, keys.Contains("inscription"));
                // A second figure is named only when one is carved.
                Assert.Equal(d.Figures.Length > 1, keys.Any(k => k.StartsWith("second.")));
                // A feature named is one the face has (a beard only on a bearded face).
                if (keys.Contains("feature"))
                {
                    var face = main.Face;
                    string feature = StatueText.Feature(d)!;
                    if (feature.Contains("beard") || feature.Contains("whiskers")) Assert.True(face.Bearded);
                }
                Assert.Equal(d.Sculptor.Length > 0, keys.Contains("maker"));
            }
        }
    }

    [Fact]
    public void AMomentWithABeast_IsCarvedWithIt_AndNamesItsHero()
    {
        var sim = Flat();
        var e = sim.Chronicle.Record(sim, sim.Colonists[0], ChronicleKind.BeastSlain, "The Slaying of the Basilisk", "Brannoc Tallow slew a basilisk", 2)!;
        e.Beast = 5;
        var d = Statues.Design(sim, 0, 0, StatueSize.Grand, new StatueOrder(false, StatueSubject.Moment, e.Id), 99, null);
        Assert.Equal(2, d.Figures.Length);
        Assert.Equal(FigureKind.Person, d.Figures[0].Kind);
        Assert.Equal(sim.Colonists[0].Genes, d.Figures[0].Genes);
        Assert.Equal(FigureKind.Beast, d.Figures[1].Kind);
        Assert.Equal(5, d.Figures[1].Beast);
        Assert.Contains("Brannoc Tallow", d.Description);
        Assert.Contains("second.beast", StatueText.Pieces(d).Select(p => p.Key));
    }

    [Fact]
    public void AStatue_IsHauledFor_AndCarvedByABuilder_WhoLearnsArtistry()
    {
        var sim = Flat(1);
        var carver = sim.Colonists[0];
        int stone = Statues.MaterialIndex("stone");
        var cell = new TilePos(14, 10, 4);
        string said = sim.Commands.Execute(new PlaceStatue(cell, stone, StatueSize.Small, 1, new StatueOrder(false, StatueSubject.Colonist, carver.Id)));
        Assert.StartsWith("Placed a stone statue", said);
        Assert.Equal(StatueOrder.Any with { Random = false, Subject = StatueSubject.Colonist, Ref = carver.Id }, sim.Statues.OrderAt(cell));
        sim.Items.Drop(new TilePos(8, 8, 4), Catalog.Item("stone_blocks"), 10);
        float before = carver.SkillXp(SkillBook.Artistry);
        for (int i = 0; i < 20_000 && sim.Statues.Count == 0; i++) sim.Step();
        var s = Assert.Single(sim.Statues.All);
        Assert.Equal(cell, s.Cell);
        Assert.Equal(1, s.Facing);
        Assert.Equal(StatueSubject.Colonist, s.Design.Subject);
        Assert.Equal(carver.Id, s.Design.SubjectRef);
        Assert.Equal(carver.Name, s.Design.Sculptor);
        Assert.True(carver.SkillXp(SkillBook.Artistry) > before, "carving trains Artistry");
        Assert.Null(sim.Constructions.At(cell));
        Assert.Equal("A statue already stands there", sim.Commands.Execute(new PlaceStatue(cell, stone, StatueSize.Small, 0, StatueOrder.Any)));
        // Taken down: half its stuff back.
        Assert.True(sim.RemoveStructure(cell));
        Assert.Equal(0, sim.Statues.Count);
        Assert.True(sim.Items.TryGet(cell, out var pile) && pile.Count >= 1);
    }

    [Fact]
    public void AGem_IsSetAfterTheCarving_AsAGarnish_AndAStatueTurns()
    {
        var sim = Flat(1);
        int stone = Statues.MaterialIndex("stone"), ruby = Statues.MaterialIndex("ruby");
        // A statue wholly of gems is very dear; a garnish of the same gem is cheap.
        Assert.True(Statues.Material(ruby).SmallCost >= 4 * Balance.StatueGemSmall);
        Assert.Contains("no gem", sim.Commands.Execute(new PlaceStatue(new TilePos(12, 10, 4), stone, StatueSize.Small, 0, StatueOrder.Any, Gem: stone)));
        var cell = new TilePos(14, 10, 4);
        Assert.Contains("as its eyes", sim.Commands.Execute(new PlaceStatue(cell, stone, StatueSize.Small, 0, StatueOrder.Any, Gem: ruby, GemSetting: 0)));
        Assert.Equal(Catalog.Item("stone_blocks"), sim.Constructions.At(cell)!.Cost.Material); // the carving first
        sim.Commands.Execute(new TurnStatue(cell, 1)); // a planned one turns too
        Assert.Equal(1, sim.Constructions.At(cell)!.Facing);
        sim.Items.Drop(new TilePos(8, 8, 4), Catalog.Item("stone_blocks"), 10);
        sim.Items.Drop(new TilePos(8, 9, 4), Statues.Material(ruby).Item, Balance.StatueGemSmall);
        for (int i = 0; i < 20_000 && sim.Statues.Count == 0; i++) sim.Step();
        var s = Assert.Single(sim.Statues.All);
        Assert.Equal(-1, s.Design.Gem); // carved, the gems not yet set
        var garnish = sim.Constructions.At(cell);
        Assert.NotNull(garnish);
        Assert.True(Constructions.IsGarnish(garnish!));
        Assert.Equal(Statues.Material(ruby).Item, garnish!.Cost.Material);
        Assert.Equal(Balance.StatueGemSmall, garnish.Cost.Count);
        for (int i = 0; i < 20_000 && s.Design.Gem < 0; i++) sim.Step();
        Assert.Equal(ruby, s.Design.Gem);
        Assert.Equal(0, s.Design.GemSetting);
        Assert.Contains(StatueText.Pieces(s.Design), p => p.Key == "gem.eyes");
        Assert.Null(sim.Constructions.At(cell));
        Assert.Equal(1, s.Facing);
        sim.Commands.Execute(new TurnStatue(cell, -1));
        Assert.Equal(0, s.Facing);
        sim.Commands.Execute(new TurnStatue(cell, -1));
        Assert.Equal(3, s.Facing);
    }

    [Fact]
    public void Statues_SurviveASnapshot()
    {
        var settings = new GameSettings(Seed: 5, Width: 96, Depth: 96, Height: 64, Colonists: 2, Colonies: 1);
        var sim = settings.Create();
        sim.NeedsEnabled = false;
        sim.Commands.Execute(new SetDevMode(true, false));
        var at = sim.Colonists[0].Position;
        TilePos? placed = null, planned = null;
        for (int dx = 2; dx < 12 && planned is null; dx++)
        {
            var c = at.Offset(dx, 0, 0);
            if (sim.Constructions.CanPlace(StructureKind.Statue, c) is not null) continue;
            if (placed is null)
            {
                sim.Commands.Execute(new PlaceStatue(c, Statues.MaterialIndex("gold"), StatueSize.Grand, 2, StatueOrder.Any));
                sim.Step();
                placed = c;
            }
            else
            {
                sim.Commands.Execute(new SetDevMode(false, false));
                sim.Commands.Execute(new PlaceStatue(c, Statues.MaterialIndex("wood"), StatueSize.Small, 0, new StatueOrder(false, StatueSubject.Animal, 7)));
                planned = c;
            }
        }
        Assert.NotNull(planned);
        var s = Assert.Single(sim.Statues.All);
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(sim.Statues.Hash(), loaded.Statues.Hash());
        var t = Assert.Single(loaded.Statues.All);
        Assert.Equal(s.Design.Key, t.Design.Key);
        Assert.Equal(s.Design.Description, t.Design.Description);
        Assert.Equal(s.Design.Title, t.Design.Title);
        Assert.Equal(new StatueOrder(false, StatueSubject.Animal, 7), loaded.Statues.OrderAt(planned!.Value));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
    }
}
