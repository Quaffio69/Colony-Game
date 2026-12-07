using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>A colonist's pack: food taken along (drafted, two days' worth; at work, a meal or two) and eaten away from the stores.</summary>
public class PackTests
{
    private static ColonySim Field(int size = 160)
    {
        var w = new VoxelWorld(size, 32, 8);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < size; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w);
        sim.Factions[0].Folk.ArrivalsCome = false;
        sim.Society.SettlersCome = false;
        return sim;
    }

    [Fact]
    public void ADraftedColonist_PacksFood_AndEatsFromItWhereItStands()
    {
        var sim = Field();
        var bread = Catalog.Item("bread");
        sim.Items.Drop(new TilePos(6, 16, 4), bread, 20);
        var c = sim.AddColonist("Soldier", new TilePos(4, 16, 4));
        sim.Commands.Execute(new SetDrafted(c.Id, true));
        sim.Commands.Execute(new SquadMove(new TilePos(150, 16, 4))); // sent far at once: it packs before it marches
        for (int i = 0; i < 1500; i++) sim.Step();
        Assert.True(c.PackedMeals >= Balance.PackMealsDrafted, $"packed {c.PackedMeals} meals");
        Assert.True(c.PackWeight <= Balance.PackKg);
        // Sent far from the stores, it goes hungry there and eats from its pack, never walking back.
        int packed = c.PackedMeals;
        c.Satiety = Needs.Hungry - 1;
        sim.Step();
        Assert.True(c.Satiety >= Needs.Hungry, "it didn't eat");
        Assert.True(c.PackedMeals < packed);
        Assert.True(c.Position.X > 100, "it walked back to the stores");
    }

    [Fact]
    public void AtWork_AColonistKeepsAMealOrTwo_AndEatsThemFarFromTheStores()
    {
        var sim = Field();
        var bread = Catalog.Item("bread");
        sim.Items.Drop(new TilePos(6, 16, 4), bread, 20);
        var c = sim.AddColonist("Miner", new TilePos(4, 16, 4));
        c.Satiety = Needs.Hungry - 1;
        for (int i = 0; i < 200 && c.Satiety < Needs.Hungry; i++) sim.Step();
        for (int i = 0; i < 100; i++) sim.Step();
        Assert.True(c.PackedMeals >= Balance.PackMealsWork, $"packed {c.PackedMeals} meals at the stores");
        // Far out (past PackEatReach), hungry: it eats what it packed.
        sim.Commands.Execute(new SetDrafted(c.Id, true));
        sim.Commands.Execute(new SquadMove(new TilePos(120, 16, 4)));
        for (int i = 0; i < 1500; i++) sim.Step();
        sim.Commands.Execute(new SetDrafted(c.Id, false));
        sim.Step();
        int packed = c.PackedMeals;
        c.Satiety = Needs.Hungry - 1;
        for (int i = 0; i < 30; i++) sim.Step();
        Assert.True(c.PackedMeals < packed, "it didn't eat from its pack");
        Assert.True(c.Position.X > 80);
    }

    [Fact]
    public void ThePack_IsSaved_AndDroppedOnDeath()
    {
        var sim = Field();
        var settings = new GameSettings(Seed: 1, Width: 160, Depth: 32, Height: 8, Colonists: 0, Colonies: 1);
        var c = sim.AddColonist("Carrier", new TilePos(4, 16, 4));
        Assert.Equal(2, c.AddToPack(Catalog.Item("bread"), 2));
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.Equal(2, loaded.Colonists.Single().Pack.Single().Count);
        sim.QueueDeath(c, "test");
        sim.Step();
        Assert.Equal(2, sim.Items.Totals()[Catalog.Item("bread").Index]);
    }
}
