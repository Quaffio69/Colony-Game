using Colony.Core.Commands;
using Colony.Core.Navigation;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Building out over a drop: floors become decks built out from the edge, blocks are held by what is beside them.</summary>
public class OverAirTests
{
    // A cliff: stone up to z=3 for x < 10, then a chasm down to z=0 (stone only at z=0) for x >= 10.
    private static ColonySim Cliff(int size = 32, int height = 12)
    {
        var w = new VoxelWorld(size, size, height);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            for (int z = 0; z <= (x < 10 ? 3 : 0); z++) w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w) { NeedsEnabled = false };
    }

    [Fact]
    public void AFloorBox_ReachesOutOverTheDrop_AsDecks_ThatHold()
    {
        var sim = Cliff();
        // A floor box at the cliff top (ground z=3, floors at z=4) from x=7 out to x=12, over the drop from x=10.
        string reply = sim.Commands.Execute(new Covers(StructureKind.Floor, new TilePos(7, 5, 3), new TilePos(12, 6, 3), 1, false));
        Assert.Contains("Planned 12", reply);
        for (int x = 10; x <= 12; x++) Assert.Equal(StructureKind.Deck, sim.Constructions.At(new TilePos(x, 5, 4))?.Kind);
        // Built from the cliff edge outwards, the first out is held on the lip and within reach of the next.
        Assert.Equal(new TilePos(9, 5, 4), sim.Constructions.At(new TilePos(10, 5, 4))!.Cell);
        Assert.True(DeckSupport.Bears(sim, new TilePos(10, 5, 4)));
    }

    [Fact]
    public void Blocks_ReachOutFromTheCliff_EachHeldByTheLast()
    {
        var sim = Cliff();
        // A row of blocks at the cliff's top level (z=3), out over the chasm from x=10 to x=13.
        Assert.Null(sim.Constructions.CanPlace(StructureKind.Wall, new TilePos(10, 5, 3)));
        Assert.NotNull(sim.Constructions.CanPlace(StructureKind.Wall, new TilePos(11, 5, 3))); // nothing beside it yet
        int n = sim.Constructions.PlaceWalls(new TilePos(10, 5, 2), new TilePos(13, 5, 2));
        Assert.Equal(4, n);
        var first = sim.Constructions.At(new TilePos(10, 5, 3))!;
        Assert.Equal(new TilePos(9, 5, 4), first.Cell); // its stone brought to the cliff top beside it
        Assert.Equal(new TilePos(10, 5, 4), sim.Constructions.At(new TilePos(11, 5, 3))!.Cell); // the next: atop the first
        // Built one by one, the row is a walkway over the drop.
        foreach (var x in new[] { 10, 11, 12, 13 }) sim.CompleteConstruction(sim.Constructions.At(new TilePos(x, 5, 3))!);
        Assert.True(Movement.IsStandable(sim.World, new TilePos(13, 5, 4)));
    }
}
