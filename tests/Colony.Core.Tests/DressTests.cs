using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>
/// Clothes (docs/design/people.md, Clothes): a champion starts fully dressed; with no clothes in store it wears down a stage
/// at a time over weeks, never below bare; clothes in store mend it back; it is saved and hashed.
/// </summary>
public class DressTests
{
    private static ColonySim Colony(int colonists)
    {
        var w = new VoxelWorld(32, 32, 16);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < 32; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w);
        for (int i = 0; i < colonists; i++) sim.AddColonist($"C{i}", new TilePos(2 + i, 2, 4)).Satiety = Needs.FullSatiety;
        sim.NeedsEnabled = true;
        return sim;
    }

    private static void Days(ColonySim sim, int days)
    {
        for (int i = 0; i < days * Needs.Day; i++) sim.Step();
    }

    [Fact]
    public void Stages_RiseWithTheLevel()
    {
        Assert.Equal(Dress.Bare, Dress.StageOf(0f));
        Assert.Equal(Dress.Smallclothes, Dress.StageOf(0.1f));
        Assert.Equal(Dress.Tunic, Dress.StageOf(0.5f));
        Assert.Equal(Dress.Full, Dress.StageOf(1f));
        for (int s = 1; s < Dress.Stages; s++) Assert.True(Dress.From[s] > Dress.From[s - 1]);
    }

    [Fact]
    public void WithNoClothesInStore_TheStartingClothesLastWeeks_ThenWearToBare()
    {
        var sim = Colony(3);
        Assert.All(sim.Colonists, c => Assert.Equal(Dress.Full, c.DressStage));
        Days(sim, 10);
        Assert.All(sim.Colonists, c => Assert.InRange(c.Clothes, 0.75f, 0.85f)); // a fiftieth a day
        Assert.All(sim.Colonists, c => Assert.True(c.DressStage >= Dress.Belted)); // still booted after ten days
        foreach (var c in sim.Colonists) c.ClothesMil = 30;
        Days(sim, 3);
        Assert.All(sim.Colonists, c => { Assert.Equal(0f, c.Clothes); Assert.Equal(Dress.Bare, c.DressStage); });
    }

    [Fact]
    public void ClothesInStore_MendThemBackUp()
    {
        var sim = Colony(10); // (a set of clothes a day between them)
        foreach (var c in sim.Colonists) c.ClothesMil = 300;
        sim.Items.Drop(new TilePos(16, 16, 4), Catalog.Item("clothing"), 20);
        Days(sim, 5);
        Assert.All(sim.Colonists, c => Assert.True(c.Clothes > 0.3f, $"mended to {c.Clothes}"));
    }

    [Fact]
    public void Clothes_AreSaved_AndInTheStateHash()
    {
        var settings = new GameSettings(Seed: 8, Width: 64, Depth: 64, Height: 48, Colonists: 3, Colonies: 1);
        var sim = settings.Create();
        sim.Colonists[0].ClothesMil = 420;
        ulong hash = StateHash.Compute(sim);
        var copy = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(420, copy.Colonists[0].ClothesMil);
        Assert.Equal(hash, StateHash.Compute(copy));
        sim.Colonists[1].ClothesMil = 10;
        Assert.NotEqual(hash, StateHash.Compute(sim));
    }
}
