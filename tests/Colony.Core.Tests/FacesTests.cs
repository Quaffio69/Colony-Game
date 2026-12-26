using Colony.Core.Agents;
using Colony.Core.Net;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>Faces (docs/design/people.md, Faces): genes rolled and inherited, read as a face in each look, drawn as ASCII.</summary>
public class FacesTests(ITestOutputHelper output)
{
    private static readonly string[] Looks = ["dwarves", "aliens", "kaijin"];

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
                Assert.Equal(FacePortrait.Of(a, 0x4060a0).Text(), FacePortrait.Of(b, 0x4060a0).Text());
            }
    }

    [Fact]
    public void EveryLookDrawsWholePortraits()
    {
        foreach (string look in Looks)
            for (int i = 0; i < 600; i++)
            {
                var face = Faces.Of(Faces.Roll(5, i, 0), look, child: i % 5 == 0);
                var p = FacePortrait.Of(face, 0x808080);
                Assert.Equal(FacePortrait.W * FacePortrait.H, p.Cells.Length);
                int skin = p.Cells.Count(c => (c.Bg & 0xFFFFFF) != 0 && c.Bg >> 24 != 0);
                Assert.True(skin > 60, $"{look} #{i}: only {skin} filled cells");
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
            for (int i = 0; i < 50; i++) seen.Add(FacePortrait.Of(Faces.Of(Faces.Roll(0xFACE5, i, 0), look), 0x808080).Text());
            output.WriteLine($"{look}: {seen.Count} of 50 portraits differ");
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
