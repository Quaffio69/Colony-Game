using Colony.Core.Agents;
using Colony.Core.Net;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>Faces (docs/design/people.md, Faces): genes rolled and inherited, read as a face in each look.</summary>
public class FacesTests(ITestOutputHelper output)
{
    private static readonly string[] Looks = ["dwarves", "aliens", "kaijin"];

    /// <summary>Every trait a face shows (what its portrait is drawn from).</summary>
    private static string Traits(Face f) => string.Join(",", f.Female, f.Skin.Id, f.HairColour.Id, f.EyeColour.Id, f.Head.Id, f.Eyes.Id, f.Brows.Id, f.Nose.Id,
        f.Mouth.Id, f.Hair.Id, f.Beard.Id, f.Moustache.Id, f.Mark.Id, f.Ears.Id, f.Extra.Id, f.Extra2.Id);

    [Fact]
    public void SameGenesSameFace()
    {
        foreach (string look in Looks)
            for (int i = 0; i < 40; i++)
            {
                ulong g = Faces.Roll(99, i, 7);
                Assert.Equal(g, Faces.Roll(99, i, 7));
                var a = Faces.Of(g, look);
                var b = Faces.Of(g, look);
                Assert.Equal(a.Describe("x"), b.Describe("x"));
                Assert.Equal(Traits(a), Traits(b));
            }
    }

    [Fact]
    public void EveryLookDescribesEveryFace()
    {
        foreach (string look in Looks)
            for (int i = 0; i < 600; i++)
            {
                var face = Faces.Of(Faces.Roll(5, i, 0), look, child: i % 5 == 0);
                Assert.True(face.Skin.Rgb != 0, $"{look} #{i}: no skin colour");
                string about = face.Describe("Someone");
                Assert.EndsWith(".", about);
                Assert.DoesNotContain("  ", about);
                Assert.DoesNotContain(" a a", about);
            }
    }

    [Fact]
    public void FacesDiffer()
    {
        foreach (string look in Looks)
        {
            var seen = new HashSet<string>();
            for (int i = 0; i < 50; i++) seen.Add(Traits(Faces.Of(Faces.Roll(0xFACE5, i, 0), look)));
            output.WriteLine($"{look}: {seen.Count} of 50 faces differ");
            Assert.True(seen.Count >= 48, $"{look}: only {seen.Count} distinct faces of 50");
        }
    }

    [Fact]
    public void DwarfMenAreBeardedWomenAndChildrenNot()
    {
        int men = 0, bearded = 0;
        for (int i = 0; i < 400; i++)
        {
            ulong g = Faces.Roll(3, i, 0);
            var grown = Faces.Of(g, "dwarves");
            var young = Faces.Of(g, "dwarves", child: true);
            Assert.False(young.Bearded);
            if (grown.Female) Assert.False(grown.Bearded);
            else { men++; if (grown.Bearded) bearded++; }
            Assert.False(Faces.Of(g, "aliens").Bearded);
        }
        output.WriteLine($"{bearded} of {men} dwarf men bearded");
        Assert.InRange(men, 150, 250); // about half
        Assert.True(bearded > men * 0.85, "most dwarf men wear beards");
    }

    [Fact]
    public void ChildrenTakeTraitsFromTheirParents()
    {
        ulong mother = Faces.Roll(1, 1, 0), father = Faces.Roll(2, 2, 0);
        int fromParents = 0, total = 0;
        for (int k = 0; k < 200; k++)
        {
            var child = Faces.Of(Faces.Inherit(mother, father, (ulong)k), "dwarves");
            var m = Faces.Of(mother, "dwarves");
            var f = Faces.Of(father, "dwarves");
            foreach (var (c, a, b) in new[] { (child.Skin, m.Skin, f.Skin), (child.HairColour, m.HairColour, f.HairColour), (child.EyeColour, m.EyeColour, f.EyeColour), (child.Nose, m.Nose, f.Nose) })
            {
                total++;
                if (c == a || c == b) fromParents++;
            }
        }
        output.WriteLine($"{fromParents} of {total} traits from a parent");
        Assert.True(fromParents > total * 0.88);
    }

    [Fact]
    public void ColonistsGetGenesThatSurviveASave()
    {
        var settings = new GameSettings(Seed: 4, Width: 128, Depth: 128, Height: 64, Colonists: 5, Colonies: 1);
        var sim = settings.Create();
        var genes = sim.Colonists.Where(c => !c.IsMachine).Select(c => c.Genes).ToList();
        Assert.Equal(genes.Count, genes.Distinct().Count());
        Assert.DoesNotContain(0UL, genes);
        var other = new GameSettings(Seed: 5, Width: 128, Depth: 128, Height: 64, Colonists: 5, Colonies: 1).Create();
        Assert.NotEqual(genes[0], other.Colonists[0].Genes); // another world, other faces
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        foreach (var c in sim.Colonists)
            Assert.Equal(c.Genes, loaded.Colonists.Single(x => x.Id == c.Id).Genes);
        // A child born takes after its parents.
        var mum = sim.Colonists[0];
        var dad = sim.Colonists[1];
        var child = sim.AddChild(mum, dad);
        Assert.NotEqual(0UL, child.Genes);
        Assert.True(Faces.Of(sim, child).Child);
    }
}
