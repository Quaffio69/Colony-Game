using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Lore;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>The colonies' books of history (<see cref="Chronicle"/>, docs/design/culture.md).</summary>
public class ChronicleTests
{
    private static ColonySim FlatSim(int size = 32)
    {
        var w = new VoxelWorld(size, size, 16);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w);
    }

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    [Fact]
    public void AColony_IsFoundedOnItsFirstTick_Once_NamingItsFounders()
    {
        var sim = FlatSim();
        var a = sim.AddColonist("Ama", new TilePos(10, 10, 4));
        var b = sim.AddColonist("Bo", new TilePos(12, 10, 4));
        Run(sim, 3);
        var founding = Assert.Single(sim.Chronicle.Of(0));
        Assert.Equal(ChronicleKind.Founding, founding.Kind);
        Assert.Equal(3, founding.Weight);
        Assert.Equal($"The Founding of {sim.Factions[0].Name}", founding.Title);
        Assert.Contains("Ama and Bo", founding.Text);
        Assert.Equal([a.Id, b.Id], founding.Subjects);
        Assert.Equal("the Founding of " + sim.Factions[0].Name, founding.Phrase); // as said in a sentence
        Run(sim, 10);
        Assert.Single(sim.Chronicle.Of(0)); // never again
    }

    [Fact]
    public void ADeath_IsWritten_AndKeepsTheNameOfTheDead()
    {
        var sim = FlatSim();
        sim.AddColonist("Ama", new TilePos(10, 10, 4));
        var b = sim.AddColonist("Bo", new TilePos(12, 10, 4));
        Run(sim, 2);
        sim.QueueDeath(b, "Bo died of old wounds");
        Run(sim, 1);
        var death = sim.Chronicle.Of(0).Last();
        Assert.Equal(ChronicleKind.Death, death.Kind);
        Assert.Equal("The Death of Bo", death.Title);
        Assert.Equal("Bo died of old wounds", death.Text);
        Assert.Equal(["Bo"], death.Names);
        Assert.Contains(death, sim.Chronicle.Deeds(b.Id));
    }

    [Fact]
    public void Eras_AreNamed_AndNewOnesBegin_WithEntriesUnderTheEraTheyFellIn()
    {
        var sim = FlatSim();
        sim.AddColonist("Ama", new TilePos(10, 10, 4));
        var b = sim.AddColonist("Bo", new TilePos(12, 10, 4));
        Run(sim, 2);
        Assert.Equal(Chronicle.FirstEra, sim.Chronicle.Eras(0)[0].Name);
        Assert.Contains("now called The Landing", sim.Commands.Execute(new NameEra("The Landing", false)));
        Assert.Equal("The Landing", Assert.Single(sim.Chronicle.Eras(0)).Name);
        Run(sim, 5);
        Assert.Contains("A new era begins", sim.Commands.Execute(new NameEra("  The Copper Years  ", true)));
        Assert.Equal(["The Landing", "The Copper Years"], sim.Chronicle.Eras(0).Select(e => e.Name));
        Assert.Contains("needs a name", sim.Commands.Execute(new NameEra("   ", true)));
        sim.QueueDeath(b, "Bo fell");
        Run(sim, 1);
        Assert.Equal(0, sim.Chronicle.Of(0).First().Era);
        Assert.Equal(1, sim.Chronicle.Of(0).Last().Era);
        string longName = new('x', 80);
        sim.Commands.Execute(new NameEra(longName, false));
        Assert.Equal(Chronicle.EraNameMax, sim.Chronicle.Eras(0)[^1].Name.Length);
    }

    [Fact]
    public void AColonist_RemembersWhatItsColonyLivedThroughSinceItJoined_AndWhatItTookPartIn()
    {
        var sim = FlatSim();
        var a = sim.AddColonist("Ama", new TilePos(10, 10, 4));
        Run(sim, 5);
        var late = sim.AddColonist("Cid", new TilePos(14, 10, 4));
        Assert.Empty(sim.Chronicle.Memories(late)); // it wasn't there for the founding
        Assert.Single(sim.Chronicle.Memories(a));
        Run(sim, 2);
        var deed = sim.Chronicle.Record(sim, late, ChronicleKind.BeastSlain, "The Slaying of the Basilisk", "Cid slew a basilisk", 2)!;
        Assert.Contains(deed, sim.Chronicle.Memories(late));
        Assert.Contains(deed, sim.Chronicle.Memories(a)); // the colony lived through it
    }

    [Fact]
    public void ColonistsTalkOfWhatTheyRemember()
    {
        var sim = FlatSim();
        var a = sim.AddColonist("Ama", new TilePos(14, 16, 4));
        var b = sim.AddColonist("Bo", new TilePos(16, 16, 4));
        sim.Step(); // founded
        var lines = new List<string>();
        for (int t = 0; t < 400 && !lines.Any(l => l.Contains("Founding of", StringComparison.Ordinal)); t++)
        {
            sim.Step(); // (each tick rolls the topic afresh)
            lines.AddRange(Talk.Converse(sim, a, b).Select(l => l.Text));
        }
        Assert.Contains(lines, l => l.Contains("Founding of", StringComparison.Ordinal)); // someone brought it up
        Assert.All(lines, l => Assert.DoesNotContain("{", l)); // every placeholder filled
    }

    [Fact]
    public void TheMemoryPools_AreThere_AndToldAsHistory()
    {
        foreach (var pool in new[] { "mem_open", "mem_there", "mem_mourn", "mem_react", "mem_mourn_react" })
        {
            Assert.True(TalkBook.HasLines(pool), pool);
            Assert.Equal(TalkTone.History, Talk.ToneOf(pool));
        }
    }

    [Fact]
    public void ChoosingASide_RenamesTheFoundersInTheChronicle()
    {
        var sim = FlatSim();
        var a = sim.AddColonist("Ama", new TilePos(10, 10, 4));
        Run(sim, 2);
        sim.Commands.Execute(new ChooseRace(1));
        var founding = sim.Chronicle.Of(0).First();
        Assert.Equal(a.Name, founding.Names[0]);
        Assert.Contains(a.Name, founding.Text);
        Assert.DoesNotContain("Ama", founding.Text);
    }

    [Fact]
    public void TheChronicle_SurvivesASave_WithoutBeingFoundedAgain()
    {
        var sim = FlatSim();
        var a = sim.AddColonist("Ama", new TilePos(10, 10, 4));
        Run(sim, 2);
        sim.Commands.Execute(new NameEra("The Copper Years", true));
        sim.Chronicle.Record(sim, a, ChronicleKind.RelicFound, "The Finding of «Ashbrand»", "Ama took up «Ashbrand»", 2);

        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) sim.Chronicle.SnapSave(w);
        ms.Position = 0;
        var copy = new Chronicle();
        SnapIO.ReadVersion = 71; // the version being written (Snapshot.Version)
        using (var r = new BinaryReader(ms)) copy.SnapLoad(r);
        Assert.Equal(sim.Chronicle.Hash(), copy.Hash());
        Assert.Equal(sim.Chronicle.All.Select(e => (e.Id, e.Title, e.Text, e.Weight, e.Era, e.At)), copy.All.Select(e => (e.Id, e.Title, e.Text, e.Weight, e.Era, e.At)));
        Assert.Equal(["Ama"], copy.All[1].Names);
        Assert.Equal(sim.Chronicle.Eras(0).Select(e => e.Name), copy.Eras(0).Select(e => e.Name));
        Assert.False(copy.First(sim, 0, Chronicle.Once.Founding)); // still founded
    }

    [Fact]
    public void ATwoColonyWorld_FoundsBoth_AndASnapshotCarriesTheirHistories()
    {
        var settings = new GameSettings(Seed: 8, Width: 96, Depth: 96, Height: 48, Colonists: 4, Colonies: 2);
        var sim = settings.Create();
        Run(sim, 5);
        Assert.Single(sim.Chronicle.Of(0), e => e.Kind == ChronicleKind.Founding);
        Assert.Single(sim.Chronicle.Of(1), e => e.Kind == ChronicleKind.Founding);
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(sim.Chronicle.All.Count, loaded.Chronicle.All.Count);
        Assert.Equal(sim.Colonists.Select(c => c.Joined), loaded.Colonists.Select(c => c.Joined));
        Run(loaded, 5);
        Assert.Equal(2, loaded.Chronicle.All.Count(e => e.Kind == ChronicleKind.Founding));
    }
}
