using Colony.Core.Agents;
using Colony.Core.Net;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>Faces (docs/design/people.md, Faces): genes rolled and inherited, read as a face in each look.</summary>
public class FacesTests(ITestOutputHelper output)
{
    private static readonly string[] Looks = ["dwarves", "aliens", "kaijin", "homunculi", "pips", "kani"];

    private static string Numbers(Face f) => string.Join(",", f.G) + "|" + string.Join(",", f.Colours);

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
                Assert.Equal(Numbers(a), Numbers(b));
                Assert.Equal(look, a.Look);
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
                Assert.All(face.Colours, c => Assert.True(c != 0, $"{look} #{i}: a colour missing"));
                string about = face.Describe("Someone");
                Assert.EndsWith(".", about);
                Assert.DoesNotContain("  ", about);
                Assert.DoesNotContain(" a a", about);
                Assert.DoesNotContain(", ,", about);
                Assert.DoesNotContain("{", about);
            }
    }

    [Fact]
    public void FacesDiffer()
    {
        foreach (string look in Looks)
        {
            var seen = new HashSet<string>();
            for (int i = 0; i < 50; i++) seen.Add(Numbers(Faces.Of(Faces.Roll(0xFACE5, i, 0), look)));
            output.WriteLine($"{look}: {seen.Count} of 50 faces differ");
            Assert.True(seen.Count >= 49, $"{look}: only {seen.Count} distinct faces of 50");
        }
    }

    /// <summary>A portrait shows the person, never gear they could be holding in the stores: no helm, hood, circlet or plate.</summary>
    [Fact]
    public void DwarvesWearNoGear()
    {
        for (int i = 0; i < 1000; i++)
        {
            var f = Faces.Of(Faces.Roll(8, i, 0), "dwarves", child: i % 7 == 0);
            Assert.Equal(0f, f.G[FaceLooks.DGear]);
            Assert.True(f.G[FaceLooks.DCollar] < 2, "a plate collar is armour");
        }
    }

    [Fact]
    public void DwarfMenAreBeardedChildrenNot()
    {
        int men = 0, hairy = 0;
        for (int i = 0; i < 400; i++)
        {
            ulong g = Faces.Roll(3, i, 0);
            var grown = Faces.Of(g, "dwarves");
            var young = Faces.Of(g, "dwarves", child: true);
            Assert.False(young.Bearded);
            Assert.Equal("none", young.Moustache.Id);
            if (!grown.Female) { men++; if (grown.Bearded || grown.Moustache.Id != "none") hairy++; }
            Assert.False(Faces.Of(g, "aliens").Bearded);
        }
        output.WriteLine($"{hairy} of {men} dwarf men bearded or moustached");
        Assert.InRange(men, 150, 250); // about half
        Assert.Equal(men, hairy); // (a man with neither is given tusks, as the handoff does)
    }

    [Fact]
    public void ChildrenTakeAfterTheirParents()
    {
        ulong mother = Faces.Roll(1, 1, 0), father = Faces.Roll(2, 2, 0);
        var m = Faces.Of(mother, "dwarves");
        var f = Faces.Of(father, "dwarves");
        int fromParents = 0, total = 0;
        for (int k = 0; k < 200; k++)
        {
            var child = Faces.Of(Faces.Inherit(mother, father, (ulong)k), "dwarves");
            foreach (var (c, a, b) in new[] { (child.Skin.Rgb, m.Skin.Rgb, f.Skin.Rgb), (child.EyeColour.Rgb, m.EyeColour.Rgb, f.EyeColour.Rgb), (child.Colours[2], m.Colours[2], f.Colours[2]) })
            {
                total++;
                if (c == a || c == b) fromParents++;
            }
            // The nose: a parent's numbers (drawn from the same group's seed), unless the child rolled its own.
            total++;
            if (child.G[FaceLooks.DNoseHook] == m.G[FaceLooks.DNoseHook] || child.G[FaceLooks.DNoseHook] == f.G[FaceLooks.DNoseHook]) fromParents++;
        }
        output.WriteLine($"{fromParents} of {total} traits from a parent");
        Assert.True(fromParents > total * 0.88);
    }

    [Fact]
    public void TheReferenceDwarfIsAsChosen()
    {
        var u = FaceLooks.Reference();
        Assert.Equal(1.011f, u.G[FaceLooks.DHeadW]);
        Assert.Equal(4f, u.G[FaceLooks.DBeard]);
        Assert.Equal("forked", u.Beard.Id);
        Assert.Equal(0xb56f50u, u.Colours[0]);
        output.WriteLine(u.Describe("dwarf"));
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
