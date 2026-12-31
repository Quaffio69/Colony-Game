using Colony.Core.Commands;
using Colony.Core.Navigation;
using Colony.Core.Net;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Drawbridges (docs/design/world.md): across a gap from bank to bank; raised, nothing walks across.</summary>
public class DrawbridgeTests
{
    /// <summary>Stone to level 3 on a 32x16 map with a trench 4 wide (x 12..15) dug three levels deep across it.</summary>
    private static ColonySim Moat()
    {
        var w = new VoxelWorld(32, 16, 10);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 32; x++)
            w.Set(x, y, z, x is >= 12 and <= 15 && z >= 1 ? TileType.Air : TileType.Stone);
        return new ColonySim(w) { NeedsEnabled = false };
    }

    [Fact]
    public void ADrawbridge_SpansTheGap_AndRaised_NothingWalksAcross()
    {
        var sim = Moat();
        var hinge = new TilePos(11, 8, 4); // on the west bank, facing +x
        Assert.Equal((4, (string?)null), Drawbridges.SpanAt(sim.World, hinge, 0));
        Assert.NotNull(Drawbridges.SpanAt(sim.World, hinge, 2).Why); // facing away from the gap
        Assert.NotNull(sim.Constructions.CanPlace(StructureKind.Drawbridge, new TilePos(5, 8, 4), 0)); // no gap ahead
        Assert.Null(sim.Constructions.CanPlace(StructureKind.Drawbridge, hinge, 0));
        var bp = sim.Constructions.Place(StructureKind.Drawbridge, hinge, 0);
        Assert.NotNull(bp);
        sim.CompleteConstruction(bp!);
        var b = Assert.Single(sim.Drawbridges.All);
        Assert.Equal(4, b.Length);
        foreach (var c in b.Span()) Assert.True(Movement.IsStandable(sim.World, c), $"{c}: the span is walkable");
        Assert.Same(b, sim.Drawbridges.At(new TilePos(13, 8, 4)));

        // Raised: the gap is open again.
        sim.Commands.Execute(new SetDrawbridge(new TilePos(13, 8, 4), true));
        sim.Step();
        Assert.True(b.Raised);
        foreach (var c in b.Span()) Assert.False(Movement.IsStandable(sim.World, c));

        // A snapshot keeps it, raised.
        var loaded = Snapshot.Load(Snapshot.Take(sim, new GameSettings(1, 32, 16, 10, 0, 1)));
        Assert.True(Assert.Single(loaded.Drawbridges.All).Raised);
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));

        // Someone on it when it is asked up: it waits for them to step off.
        sim.Commands.Execute(new SetDrawbridge(hinge, false));
        sim.Step();
        Assert.False(b.Raised);
        var walker = sim.AddColonist("Walker", new TilePos(13, 8, 4));
        walker.SetDrafted(sim, true); // (stands where it is)
        sim.Commands.Execute(new SetDrawbridge(hinge, true));
        sim.Step();
        Assert.False(b.Raised);
        walker.PlaceAt(sim, new TilePos(20, 8, 4)); walker.SetDrafted(sim, true); // (stays put off the span)
        sim.Step();
        Assert.True(b.Raised);

        // Taken down: the planks are left at the hinge.
        Assert.True(sim.RemoveStructure(hinge));
        Assert.Empty(sim.Drawbridges.All);
        Assert.True(sim.Items.TryGet(hinge, out var planks) && planks.Count == Constructions.Cost(StructureKind.Drawbridge).Count);
    }
}
