using Colony.Core.Commands;
using Colony.Core.Navigation;
using Colony.Core.Nature;
using Colony.Core.Net;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Consoles, barred doors, stopped pumps and net traps (docs/design/world.md, Consoles; wildlife.md, Net traps).</summary>
public class MachineryTests
{
    /// <summary>Stone to level 3 on a 48x48x12 map: walkers stand on level 4.</summary>
    private static ColonySim Flat()
    {
        var w = new VoxelWorld(48, 48, 12);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 48; y++)
        for (int x = 0; x < 48; x++)
            w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w) { NeedsEnabled = false };
    }

    private static TilePos At(int x, int y) => new(x, y, 4);

    /// <summary>A wall of thin walls across the map north of row 20 (levels 4..6), a plain door in it at x = 10.</summary>
    private static void WallWithDoor(ColonySim sim)
    {
        for (int z = 4; z < 7; z++)
        for (int x = 0; x < 48; x++)
            sim.World.SetEdge(new TilePos(x, 20, z), EdgeInfo.North, x == 10 && z == 4 ? EdgeInfo.Make(EdgeKind.Door, 0) : EdgeInfo.Make(EdgeKind.Wall, 0));
    }

    private static void Build(ColonySim sim, StructureKind kind, TilePos at)
    {
        Assert.Null(sim.Constructions.CanPlace(kind, at, 0));
        sim.CompleteConstruction(sim.Constructions.Place(kind, at, 0)!);
        while (sim.Constructions.At(at) is { } next) sim.CompleteConstruction(next); // a trap's later stages
    }

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    [Fact]
    public void ABarredDoor_ShutsEveryoneOut_UntilUnbarred()
    {
        var sim = Flat();
        WallWithDoor(sim);
        sim.Connectivity.Update();
        Assert.Equal(sim.Connectivity.ComponentOf(At(10, 10)), sim.Connectivity.ComponentOf(At(10, 30)));
        Assert.Contains("barred", sim.Commands.Execute(new BarDoor(At(10, 21), -1, true))); // (the cell north of the door finds it too)
        Assert.True(sim.Gates.Barred(At(10, 20), EdgeInfo.North));
        Assert.True(Movement.EdgeBlocks(sim.World, At(10, 20), At(10, 21)));
        sim.Step();
        sim.Connectivity.Update();
        Assert.NotEqual(sim.Connectivity.ComponentOf(At(10, 10)), sim.Connectivity.ComponentOf(At(10, 30)));

        var loaded = Snapshot.Load(Snapshot.Take(sim, new GameSettings(1, 48, 48, 12, 0, 1)));
        Assert.True(loaded.Gates.Barred(At(10, 20), EdgeInfo.North));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));

        sim.Commands.Execute(new BarDoor(At(10, 20), EdgeInfo.North, false));
        sim.Step();
        Assert.Empty(sim.Gates.Bars);
        sim.Connectivity.Update();
        Assert.Equal(sim.Connectivity.ComponentOf(At(10, 10)), sim.Connectivity.ComponentOf(At(10, 30)));
        Assert.StartsWith("No plain door", sim.Commands.Execute(new BarDoor(At(30, 30), -1, true)));
    }

    [Fact]
    public void AConsole_WorksItsMachines_OnlyWhenSomeoneComesToThrowTheSwitch()
    {
        var sim = Flat();
        WallWithDoor(sim);
        var pump = sim.Waterworks.AddPump(At(14, 10), 0);
        var console = At(12, 12);
        Build(sim, StructureKind.Console, console);
        var c = Assert.Single(sim.Machinery.Consoles);

        // No linking: every machine of the colony in reach is worked from it (the pump, a gate bigger than a cell), never a
        // plain door or a door of one cell (those are barred by hand).
        var small = sim.Gates.Place(sim, At(16, 14), EdgeInfo.North, 1, 1, DoorMaterials.Wood, 0)!;
        var wide = sim.Gates.Place(sim, At(18, 14), EdgeInfo.North, 2, 1, DoorMaterials.Wood, 0)!;
        foreach (var bp in sim.Constructions.All.ToList()) sim.CompleteConstruction(bp);
        var within = Machinery.Within(sim, c, doors: false);
        Assert.DoesNotContain(within, l => l.Kind == LinkKind.Door || l.Kind == LinkKind.Gate && l.Id == small.Id);
        Assert.Contains(within, l => l.Kind == LinkKind.Gate && l.Id == wide.Id);
        Assert.Contains("Consoles work only gates", sim.Commands.Execute(new WorkConsole(console, LinkKind.Door, At(10, 20), -1, 1)));
        Assert.Contains("Consoles work only gates", sim.Commands.Execute(new WorkConsole(console, LinkKind.Gate, small.EdgeCell(0, 0), small.Side, 1)));
        Assert.Contains(within, l => l.Kind == LinkKind.Pump);
        Assert.Contains("no net trap", sim.Commands.Execute(new WorkConsole(console, LinkKind.Trap, At(20, 20), -1, 1)));
        var pumpLink = within.First(l => l.Kind == LinkKind.Pump);

        sim.Commands.Execute(new WorkConsole(console, LinkKind.Gate, wide.EdgeCell(0, 0), wide.Side, 1)); // shut the gate
        sim.Commands.Execute(new WorkConsole(console, LinkKind.Pump, pump.Cell, -1, 0)); // stop the pump
        Run(sim, 20);
        Assert.Equal(2, c.Pending.Count); // nobody to work it
        Assert.False(wide.WantShut);

        // A snapshot keeps what was asked.
        var loaded = Snapshot.Load(Snapshot.Take(sim, new GameSettings(1, 48, 48, 12, 0, 1)));
        Assert.Equal(2, Assert.Single(loaded.Machinery.Consoles).Pending.Count);
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));

        var smith = sim.AddColonist("Smith", At(30, 10));
        float xp = smith.SkillXp(Agents.SkillBook.Engineering);
        for (int i = 0; i < 1500 && c.Pending.Count > 0; i++) sim.Step();
        Assert.Empty(c.Pending);
        Assert.True(wide.WantShut);
        Assert.True(pump.Off);
        Assert.Equal(0, Machinery.StateOf(sim, pumpLink));
        Assert.True(smith.SkillXp(Agents.SkillBook.Engineering) > xp, "working a console trains engineering");

        // Taken down, the console leaves its gears.
        Assert.True(sim.RemoveStructure(console));
        Assert.Empty(sim.Machinery.Consoles);
        Assert.True(sim.Items.TryGet(console, out var gears) && gears.Count == Balance.ConsoleGears);
    }

    [Fact]
    public void AMachine_KeepsTheNameGivenIt_ThroughASave_UntilItIsGone()
    {
        var sim = Flat();
        var pump = sim.Waterworks.AddPump(At(14, 10), 0);
        var gate = sim.Gates.Place(sim, At(18, 14), EdgeInfo.North, 3, 2, DoorMaterials.Wood, 0)!;
        var (gl, _) = Machinery.Find(sim, LinkKind.Gate, gate.EdgeCell(1, 0), gate.Side, 0);
        Assert.Contains("Named", sim.Commands.Execute(new LabelMachine(LinkKind.Gate, gate.EdgeCell(2, 1), gate.Side, "  North gate  ")));
        sim.Commands.Execute(new LabelMachine(LinkKind.Pump, pump.Cell, -1, new string('x', 60)));
        Assert.Equal("North gate", sim.Machinery.LabelOf(gl!.Value));
        var (pl, _) = Machinery.Find(sim, LinkKind.Pump, pump.Cell, -1, 0);
        Assert.Equal(LabelMachine.MaxLength, sim.Machinery.LabelOf(pl!.Value)!.Length);

        var loaded = Snapshot.Load(Snapshot.Take(sim, new GameSettings(1, 48, 48, 12, 0, 1)));
        Assert.Equal("North gate", loaded.Machinery.LabelOf(gl.Value));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));

        sim.Commands.Execute(new LabelMachine(LinkKind.Gate, gate.EdgeCell(0, 0), gate.Side, ""));
        Assert.Null(sim.Machinery.LabelOf(gl.Value));
        Assert.StartsWith("Can't", sim.Commands.Execute(new LabelMachine(LinkKind.Trap, At(30, 30), -1, "Zoo")));
    }

    [Fact]
    public void ANetTrap_BuiltInThreeStages_CatchesAnAnimal_AndAConsoleLetsItOut_Kept()
    {
        var sim = Flat();
        var trapCell = At(24, 24);
        Assert.Null(sim.Constructions.CanPlace(StructureKind.Trap, trapCell, 0));
        sim.CompleteConstruction(sim.Constructions.Place(StructureKind.Trap, trapCell, 0)!);
        var trap = Assert.Single(sim.Machinery.Traps);
        Assert.Equal(TrapStage.Rope, trap.Stage);
        Assert.Equal("rope", sim.Constructions.At(trapCell)!.Cost.Material.Id);
        sim.CompleteConstruction(sim.Constructions.At(trapCell)!);
        Assert.Equal("meat", sim.Constructions.At(trapCell)!.Cost.Material.Id);
        sim.CompleteConstruction(sim.Constructions.At(trapCell)!);
        Assert.True(trap.Armed);

        // A hare nearby is drawn to the bait and caught.
        var hare = sim.Wildlife.Spawn(sim, Animals.ById("hare"), At(30, 24));
        for (int i = 0; i < 3000 && trap.Caught < 0; i++) sim.Step();
        Assert.Equal(hare.Id, trap.Caught);
        Assert.Equal(trap.Id, hare.Caged);
        Assert.Contains("net trap", hare.Doing);
        Assert.Contains("net trap", sim.Commands.Execute(new HuntAnimal(hare.Id)));
        Run(sim, 200);
        Assert.Equal(trapCell, hare.Position); // held fast

        var loaded = Snapshot.Load(Snapshot.Take(sim, new GameSettings(1, 48, 48, 12, 0, 1)));
        Assert.Equal(trap.Id, loaded.Wildlife.ById(hare.Id)!.Caged);
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));

        // A console lets it out: kept, it stays about the trap; the trap wants baiting again.
        var console = At(20, 20);
        Build(sim, StructureKind.Console, console);
        Assert.Same(sim.Machinery.ConsoleAt(console), sim.Machinery.ConsoleFor(sim, trapCell, 0));
        Assert.StartsWith("Asked", sim.Commands.Execute(new WorkConsole(console, LinkKind.Trap, trapCell, -1, 1)));
        sim.AddColonist("Keeper", At(18, 18));
        for (int i = 0; i < 1500 && trap.Caught >= 0; i++) sim.Step();
        Assert.Equal(-1, hare.Caged);
        Assert.Equal(0, hare.Kept);
        Assert.Equal(TrapStage.Bait, trap.Stage);
        Run(sim, 2000);
        Assert.False(hare.Gone);
        Assert.True(Wildlife.Dist(hare.Position, trapCell) <= 24, $"a kept animal stays about where it was let out ({hare.Position})");
    }

    [Fact]
    public void ARetractingDrawbridge_IsNeverBattered()
    {
        var w = new VoxelWorld(32, 16, 10);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 32; x++)
            w.Set(x, y, z, x is >= 12 and <= 15 && z >= 1 ? TileType.Air : TileType.Stone);
        var sim = new ColonySim(w) { NeedsEnabled = false };
        Assert.Contains("drawbridge", sim.Commands.Execute(new PlaceDrawbridge(new TilePos(11, 8, 4), 0, 1, 0, true)));
        foreach (var bp in sim.Constructions.All.ToList()) sim.CompleteConstruction(bp);
        var b = Assert.Single(sim.Drawbridges.All);
        Assert.True(b.Retracts);
        var loaded = Snapshot.Load(Snapshot.Take(sim, new GameSettings(1, 32, 16, 10, 0, 1)));
        Assert.True(Assert.Single(loaded.Drawbridges.All).Retracts);
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
    }
}
