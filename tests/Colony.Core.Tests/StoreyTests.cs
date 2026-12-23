using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Navigation;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Storeys added on top of a building (<see cref="Houses.SurveyStorey"/>), what holds upper floors up
/// (<see cref="DeckSupport"/>) and dormers.</summary>
public class StoreyTests
{
    // Ground: stone up to z=3, so floors stand at z=4.
    private static ColonySim FlatSim(int size = 40, int height = 16)
    {
        var w = new VoxelWorld(size, size, height);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++) w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w) { NeedsEnabled = false };
    }

    /// <summary>Builds every plan at once, bottom up (each piece only once what it is built from stands).</summary>
    private static void BuildAll(ColonySim sim)
    {
        for (int pass = 0; pass < 50 && sim.Constructions.Count > 0; pass++)
        {
            var ready = sim.Constructions.All.Where(bp => bp.Cell == bp.Target || Movement.IsStandable(sim.World, bp.Cell)).ToList();
            ready.Sort((a, b) => a.Target.Z.CompareTo(b.Target.Z));
            int z = ready.Count > 0 ? ready[0].Target.Z : 0;
            foreach (var bp in ready)
            {
                if (bp.Target.Z != z && bp.Kind is StructureKind.Deck or StructureKind.Stair) continue; // one level a pass
                sim.CompleteConstruction(bp);
            }
        }
        Assert.Equal(0, sim.Constructions.Count);
    }

    private static void House(ColonySim sim, int x0, int y0, int x1, int y1, int storeys = 1)
    {
        Assert.StartsWith("Building planned", sim.Commands.Execute(new PlaceHouse(new TilePos(x0, y0, 3), new TilePos(x1, y1, 3), storeys, 2, 1, 1)));
        BuildAll(sim);
    }

    [Fact]
    public void AStorey_GoesOnAOneStoreyHouse_WithAFlightUp_AndTheRoofMovesUp()
    {
        var sim = FlatSim();
        House(sim, 10, 10, 13, 13);
        Assert.Equal(1, sim.World.RoofAt(new TilePos(11, 11, 4)));
        Assert.Equal(5, Houses.StoreyLevel(sim, 10, 10, 13, 13, 4));

        var plan = Houses.SurveyStorey(sim, new TilePos(10, 10, 4), new TilePos(13, 13, 4), windows: 1, dormers: 1);
        Assert.True(plan.Conflicts.Count == 0, plan.Problem);
        Assert.Equal(0, plan.Overhangs);
        Assert.NotNull(plan.StairBelow);
        Assert.Equal(TileType.UpStair, plan.StairBelow!.Value.Type);
        var foot = plan.StairBelow.Value.Cell;
        Assert.Equal(4, foot.Z);

        string msg = sim.Commands.Execute(new AddStorey(new TilePos(10, 10, 4), new TilePos(13, 13, 4), 2, 1, 2, 1, 1));
        Assert.StartsWith("Storey planned", msg);
        Assert.NotEmpty(sim.Constructions.Dormers);
        BuildAll(sim);

        Assert.Equal(TileType.UpStair, sim.World.Get(foot));
        Assert.Equal(TileType.DownStair, sim.World.Get(foot with { Z = 5 }));
        for (int y = 10; y <= 13; y++)
        for (int x = 10; x <= 13; x++)
        {
            Assert.Equal(0, sim.World.RoofAt(new TilePos(x, y, 4)));   // the old roof came off...
            Assert.Equal(2, sim.World.RoofAt(new TilePos(x, y, 5)));   // ...and the new one is up top
            if (new TilePos(x, y, 5) != foot with { Z = 5 }) Assert.Equal(TileType.Deck, sim.World.Get(new TilePos(x, y, 5)));
        }
        Assert.Equal(EdgeKind.Wall, EdgeInfo.Kind(sim.World.Edge(new TilePos(10, 9, 5), EdgeInfo.North)));
        Assert.Contains(sim.Constructions.Dormers, d => d.Z == 5 && sim.World.RoofAt(d) != 0);
        // The old roof's slates and the floor under the flight came back as goods.
        Assert.Contains(sim.Items.All, kv => kv.Value.Type == Catalog.Item(RoofMaterials.All[1].Item));

        // In through the door and up the new flight.
        sim.Connectivity.Update();
        Assert.Equal(sim.Connectivity.ComponentOf(new TilePos(2, 2, 4)), sim.Connectivity.ComponentOf(new TilePos(11, 11, 5)));
        // Every new deck is held up.
        Assert.All(plan.Decks, d => Assert.True(DeckSupport.Held(sim, d)));
    }

    [Fact]
    public void AStoreyOnATwoStoreyHouse_CarriesTheFlightOnUp()
    {
        var sim = FlatSim();
        House(sim, 10, 10, 13, 13, storeys: 2);
        Assert.Equal(6, Houses.StoreyLevel(sim, 10, 10, 13, 13, 4));
        var plan = Houses.SurveyStorey(sim, new TilePos(10, 10, 5), new TilePos(13, 13, 5));
        Assert.True(plan.Conflicts.Count == 0, plan.Problem);
        Assert.Equal(TileType.UpDownStair, plan.StairBelow!.Value.Type);
        Assert.StartsWith("Storey planned", sim.Commands.Execute(new AddStorey(new TilePos(10, 10, 5), new TilePos(13, 13, 5), 2, 1, 1)));
        BuildAll(sim);
        var top = plan.Stair!.Value;
        Assert.Equal(TileType.UpDownStair, sim.World.Get(top with { Z = 5 }));
        Assert.Equal(TileType.DownStair, sim.World.Get(top));
        sim.Connectivity.Update();
        Assert.Equal(sim.Connectivity.ComponentOf(new TilePos(2, 2, 4)), sim.Connectivity.ComponentOf(new TilePos(11, 11, 6)));
    }

    [Fact]
    public void ASmallerStorey_KeepsTheRoofRoundIt()
    {
        var sim = FlatSim();
        House(sim, 10, 10, 15, 15);
        var plan = Houses.SurveyStorey(sim, new TilePos(11, 11, 4), new TilePos(14, 14, 4));
        Assert.True(plan.Conflicts.Count == 0, plan.Problem);
        Assert.StartsWith("Storey planned", sim.Commands.Execute(new AddStorey(new TilePos(11, 11, 4), new TilePos(14, 14, 4), 2, 1, 1)));
        BuildAll(sim);
        Assert.Equal(1, sim.World.RoofAt(new TilePos(10, 10, 4)));  // the skirt keeps its roof
        Assert.Equal(1, sim.World.RoofAt(new TilePos(15, 12, 4)));
        Assert.Equal(0, sim.World.RoofAt(new TilePos(12, 12, 4)));  // under the storey it came off
        Assert.Equal(TileType.Deck, sim.World.Get(new TilePos(12, 12, 5)));
        // Held on the ceiling joists spanning the walls below.
        Assert.True(DeckSupport.Held(sim, new TilePos(12, 12, 5)));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void AnUpperStorey_JutsOut_AtMostTwoCellsPastTheWallsBelow(int jut, bool fits)
    {
        var sim = FlatSim();
        House(sim, 14, 14, 17, 17);
        var a = new TilePos(14 - jut, 14 - jut, 4);
        var b = new TilePos(17 + jut, 17 + jut, 4);
        var plan = Houses.SurveyStorey(sim, a, b);
        Assert.Equal(fits, plan.Conflicts.Count == 0);
        if (!fits)
        {
            Assert.Contains(plan.Conflicts, c => c.Why.StartsWith("too far out"));
            return;
        }
        int side = 4 + 2 * jut;
        Assert.Equal(side * side - 16, plan.Overhangs);
        Assert.StartsWith("Storey planned", sim.Commands.Execute(new AddStorey(a, b, 2, 1, 1)));
        BuildAll(sim);
        // The jetty's decks stand, held, and the view reads them as jutting out (beams and corbels under them).
        var corner = new TilePos(14 - jut, 14 - jut, 5);
        Assert.Equal(TileType.Deck, sim.World.Get(corner));
        Assert.True(DeckSupport.Held(sim, corner));
        Assert.NotEqual(-1, DeckSupport.JutsOut(sim.World, new TilePos(14 - jut, 15, 5)));
        Assert.Equal(-1, DeckSupport.JutsOut(sim.World, new TilePos(15, 15, 5))); // over the room below
    }

    [Fact]
    public void AJetty_OverADrop_IsBuiltFromTheFloorBesideIt()
    {
        var sim = FlatSim();
        House(sim, 14, 14, 17, 17, storeys: 2);
        // A third storey jutting out over the second's side has only air two levels down below its jetty: those cells have
        // nothing below to stand on and are built from the decks beside them.
        var plan = Houses.SurveyStorey(sim, new TilePos(14, 14, 5), new TilePos(18, 17, 5));
        Assert.True(plan.Conflicts.Count == 0, plan.Problem);
        var p = Houses.PlaceStorey(sim, plan, 2, 1, 1, 0);
        var jetty = sim.Constructions.At(new TilePos(18, 15, 6))!;
        Assert.Equal(StructureKind.Deck, jetty.Kind);
        Assert.Equal(new TilePos(17, 15, 6), jetty.Cell); // the deck beside it (over the storey below)
        Assert.True(p.Decks > 0);
    }

    [Fact]
    public void TakingAwayTheWallsBelow_BringsAJettyDown()
    {
        var sim = FlatSim();
        House(sim, 14, 14, 17, 17);
        Assert.StartsWith("Storey planned", sim.Commands.Execute(new AddStorey(new TilePos(12, 14, 4), new TilePos(17, 17, 4), 2, 1, 1)));
        BuildAll(sim);
        var outer = new TilePos(12, 15, 5);
        Assert.Equal(TileType.Deck, sim.World.Get(outer));
        // Pull down the storey below (walls, roof and all; its flight stays): nothing holds most of the upper floor now.
        string msg = sim.Commands.Execute(new Demolish(new TilePos(14, 14, 3), new TilePos(17, 17, 3)));
        Assert.Contains("gave way", msg);
        Assert.Equal(TileType.Air, sim.World.Get(outer));
        Assert.Equal(TileType.Air, sim.World.Get(new TilePos(17, 17, 5)));
        Assert.Equal(TileType.Deck, sim.World.Get(new TilePos(15, 15, 5))); // beside the flight (stairs still bear), it holds
        Assert.Contains(sim.Events, e => e.Text.Contains("gave way"));
        // Its boards came down onto the ground.
        Assert.Contains(sim.Items.All, kv => kv.Key.Z == 4 && kv.Value.Type == Catalog.Item(FloorMaterials.All[1].Item));
    }

    [Fact]
    public void AStorey_NeedsABuildingUnderIt_AndRoomAbove()
    {
        var sim = FlatSim();
        Assert.Null(Houses.StoreyLevel(sim, 5, 5, 8, 8, 4));
        var plan = Houses.SurveyStorey(sim, new TilePos(5, 5, 4), new TilePos(8, 8, 4));
        Assert.NotNull(plan.Problem);
        Assert.StartsWith("Can't add the storey", sim.Commands.Execute(new AddStorey(new TilePos(5, 5, 4), new TilePos(8, 8, 4), 2, 1, 1)));
        Assert.Equal(0, sim.Constructions.Count);
    }

    [Fact]
    public void Dormers_GoOnRoofs_AndComeOffWithThem()
    {
        var sim = FlatSim();
        House(sim, 10, 10, 14, 13);
        Assert.StartsWith("Dormers: 1", sim.Commands.Execute(new SetDormers(new TilePos(12, 10, 3), new TilePos(12, 10, 3), true)));
        Assert.True(sim.Constructions.HasDormer(new TilePos(12, 10, 4)));
        Assert.StartsWith("Dormers: no roof", sim.Commands.Execute(new SetDormers(new TilePos(2, 2, 3), new TilePos(2, 2, 3), true)));
        // The roof taken off takes its dormer.
        sim.Commands.Execute(new Covers(StructureKind.Roof, new TilePos(12, 10, 3), new TilePos(12, 10, 3), 1, true));
        Assert.False(sim.Constructions.HasDormer(new TilePos(12, 10, 4)));
    }

    [Fact]
    public void Dormers_AreSavedAndHashed()
    {
        var settings = new Net.GameSettings(Seed: 8, Width: 96, Depth: 96, Height: 48, Colonists: 3, Colonies: 1);
        var sim = settings.Create();
        var cell = sim.Colonists[0].Position;
        sim.World.SetRoof(cell, 2);
        ulong before = Net.StateHash.Compute(sim);
        Assert.True(sim.Constructions.SetDormer(cell, true));
        Assert.NotEqual(before, Net.StateHash.Compute(sim));
        var loaded = Net.Snapshot.Load(Net.Snapshot.Take(sim, settings));
        Assert.True(loaded.Constructions.HasDormer(cell));
        Assert.Equal(Net.StateHash.Compute(sim), Net.StateHash.Compute(loaded));
    }

    [Fact]
    public void AHouseGoingUp_NeverFallsDown_HalfBuilt()
    {
        // Decks raised before the walls they rest on are built (their plans hold them meanwhile).
        var sim = FlatSim();
        Assert.StartsWith("Building planned", sim.Commands.Execute(new PlaceHouse(new TilePos(10, 10, 3), new TilePos(13, 13, 3), 2, 2, 1, 1)));
        foreach (var bp in sim.Constructions.All.Where(b => b.Kind == StructureKind.Stair && b.Target.Z == 4).ToList()) sim.CompleteConstruction(bp);
        foreach (var bp in sim.Constructions.All.Where(b => b.Kind == StructureKind.Deck).ToList()) sim.CompleteConstruction(bp);
        Assert.Equal(TileType.Deck, sim.World.Get(new TilePos(11, 11, 5)));
        Assert.Equal(0, DeckSupport.AfterRemoval(sim, new TilePos(11, 11, 4)));
        Assert.Equal(TileType.Deck, sim.World.Get(new TilePos(11, 11, 5)));
    }

    [Fact]
    public void Colonists_RaiseAStoreyWithAJetty_OnTheirHouse_AndClimbUpToIt()
    {
        var sim = FlatSim();
        House(sim, 14, 14, 17, 17, storeys: 2);
        sim.Items.Drop(new TilePos(30, 30, 4), ItemType.Plank, 60);
        sim.Items.Drop(new TilePos(30, 33, 4), ItemType.Plank, 60);
        sim.Items.Drop(new TilePos(33, 30, 4), ItemType.Fiber, 30);
        for (int i = 0; i < 4; i++) sim.AddColonist($"B{i}", new TilePos(2 + i, 2, 4));
        // A third storey jutting a cell east over the second's wall (built from the decks beside it).
        Assert.StartsWith("Storey planned", sim.Commands.Execute(new AddStorey(new TilePos(14, 14, 5), new TilePos(18, 17, 5), 2, 1, 1, 0, 1)));
        int planned = sim.Constructions.Count;
        for (int i = 0; i < 40000 && sim.Constructions.Count > 0; i++) sim.Step();
        Assert.True(sim.Constructions.Count == 0, $"{sim.Constructions.Count} of {planned} pieces left: " +
            string.Join(", ", sim.Constructions.All.Take(5).Select(b => $"{b.Kind}@{b.Target}")));
        Assert.Equal(TileType.Deck, sim.World.Get(new TilePos(18, 15, 6)));
        Assert.Equal(1, sim.World.RoofAt(new TilePos(18, 15, 6)));
        Assert.Equal(0, sim.World.RoofAt(new TilePos(15, 15, 5)));
        sim.Connectivity.Update();
        Assert.Equal(sim.Connectivity.ComponentOf(new TilePos(2, 2, 4)), sim.Connectivity.ComponentOf(new TilePos(15, 15, 6)));
        Assert.All(sim.Colonists, c => Assert.Equal(sim.Connectivity.ComponentOf(new TilePos(2, 2, 4)), sim.Connectivity.ComponentOf(c.Position))); // nobody shut in
    }
}
