using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Nature;
using Colony.Core.Net;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>A console's operator (docs/design/world.md, Consoles): a folk posted at it by hand works it by itself.</summary>
public class OperatorTests
{
    private static (ColonySim Sim, FolkDistrict Hall, ControlConsole Console) Field()
    {
        var w = new VoxelWorld(64, 64, 8);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w) { NeedsEnabled = false };
        sim.Factions[0].Landing = new TilePos(30, 30, 4);
        sim.Factions[0].Folk.ArrivalsCome = false;
        sim.Rooms.Paint(Catalog.Hall, new TilePos(4, 4, 4), new TilePos(11, 11, 4));
        sim.Step();
        var d = sim.Factions[0].Folk.DistrictOf(sim.Rooms.RoomAt(new TilePos(4, 4, 4))!)!;
        d.Units = 20 * Folk.Unit;
        d.PorterSetting = 0;
        // A palisade across row 40 with a gate in it, a pump, and a console between.
        for (int x = 0; x < 64; x++)
            sim.World.SetEdge(new TilePos(x, 40, 4), EdgeInfo.North, EdgeInfo.Make(EdgeKind.Wall, 0));
        var placed = sim.Commands.Execute(new PlaceGate(new TilePos(20, 40, 4), EdgeInfo.North, 3, 1, DoorMaterials.Wood));
        Assert.True(placed.Contains("Planned a"), placed);
        foreach (var bp in sim.Constructions.All.ToList()) sim.CompleteConstruction(bp);
        sim.Waterworks.AddPump(new TilePos(26, 30, 4), 0);
        var at = new TilePos(24, 30, 4);
        sim.CompleteConstruction(sim.Constructions.Place(StructureKind.Console, at, 0)!);
        return (sim, d, Assert.Single(sim.Machinery.Consoles));
    }

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    [Fact]
    public void AnOperator_WorksTheConsole_ShutsTheGateOnFoes_AndIsReplacedOnlyByHand()
    {
        var (sim, hall, c) = Field();
        var gate = Assert.Single(sim.Gates.All);
        Assert.False(gate.WantShut);

        // Posted: a folk of the hall steps out (still counted there) and walks to the levers.
        Assert.Contains("steps out", sim.Commands.Execute(new SetOperator(c.Cell, true)));
        var op = Assert.Single(sim.Colonists, x => x.IsOperator);
        Assert.True(op.IsFolk);
        Assert.Equal(op.Id, c.Operator);
        Assert.Equal(20 * Folk.Unit, hall.Units);
        Assert.StartsWith("Can't", sim.Commands.Execute(new SetOperator(c.Cell, true)));
        for (int i = 0; i < 3000 && !op.AtPost(c); i++) sim.Step();
        Assert.True(op.AtPost(c), $"{op.Name} never reached the console ({op.Position})");

        // A switch asked is thrown by the operator: nobody else on the map comes.
        Assert.Contains("Asked", sim.Commands.Execute(new WorkConsole(c.Cell, LinkKind.Pump, new TilePos(26, 30, 4), -1, 0)));
        Run(sim, 2 * Balance.OperatorRoundTicks);
        Assert.Empty(c.Pending);
        Assert.True(sim.Waterworks.At(new TilePos(26, 30, 4)) is Fluids.Pump { Off: true });

        // A wolf on the hunt comes near: the gate is shut against it, and that is kept in a snapshot.
        var wolf = sim.Wildlife.Spawn(sim, Animals.ById("grey_wolf"), new TilePos(24, 44, 4));
        wolf.Mode = AnimalMode.Hunt;
        for (int i = 0; i < Balance.OperatorRoundTicks; i++) { wolf.Mode = AnimalMode.Hunt; sim.Step(); } // (kept on the hunt)
        Assert.True(gate.WantShut, $"wolf {wolf.Mode} at {wolf.Position}, dead {wolf.Dead}, op at post {op.AtPost(c)}, gates {gate.Id} in reach {Machinery.Within(sim, c, false).Count}");
        Assert.Single(c.AutoShut);
        var loaded = Snapshot.Load(Snapshot.Take(sim, new GameSettings(1, 64, 64, 8, 0, 1)));
        Assert.Equal(op.Id, Assert.Single(loaded.Machinery.Consoles).Operator);
        Assert.True(Assert.Single(loaded.Colonists, x => x.IsOperator).IsOperator);
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));

        // Gone and all quiet a while: it opens the gate again.
        sim.Wildlife.Hurt(sim, wolf, 1000, null, null);
        Run(sim, Balance.OperatorCalmTicks + 2 * Balance.OperatorRoundTicks);
        Assert.False(gate.WantShut);
        Assert.Empty(c.AutoShut);

        // It dies: the hall has a folk fewer, the console none until another is posted by hand.
        sim.QueueDeath(op, "test");
        sim.Step();
        Assert.Equal(-1, c.Operator);
        Assert.Equal(19 * Folk.Unit, hall.Units);
        Run(sim, 5 * Balance.OperatorRoundTicks);
        Assert.DoesNotContain(sim.Colonists, x => x.IsOperator);
        Assert.Contains("steps out", sim.Commands.Execute(new SetOperator(c.Cell, true)));
        var second = Assert.Single(sim.Colonists, x => x.IsOperator);

        // Sent home: back in the hall's count, nothing lost.
        Assert.Contains("goes home", sim.Commands.Execute(new SetOperator(c.Cell, false)));
        Assert.DoesNotContain(sim.Colonists, x => x.Id == second.Id);
        Assert.Equal(19 * Folk.Unit, hall.Units);
        Assert.Equal(-1, c.Operator);
    }

    [Fact]
    public void AConsoleWithoutHallFolk_CannotBeManned()
    {
        var (sim, hall, c) = Field();
        hall.Units = 0;
        Assert.Contains("No hall", sim.Commands.Execute(new SetOperator(c.Cell, true)));
        Assert.Equal(-1, c.Operator);
    }

    [Fact]
    public void AnOperator_PullsTheWrongLever_NowAndThen()
    {
        var (sim, _, c) = Field();
        sim.Commands.Execute(new SetOperator(c.Cell, true));
        var gate = Assert.Single(sim.Gates.All);
        var pump = (Fluids.Pump)sim.Waterworks.At(new TilePos(26, 30, 4))!;
        int flips = 0;
        bool shut = gate.WantShut, off = pump.Off;
        for (int day = 0; day < 40; day++)
        {
            Run(sim, Balance.Day);
            if (gate.WantShut != shut || pump.Off != off) flips++;
            (shut, off) = (gate.WantShut, pump.Off);
        }
        Assert.InRange(flips, 1, 15); // about one day in fourteen
    }
}
