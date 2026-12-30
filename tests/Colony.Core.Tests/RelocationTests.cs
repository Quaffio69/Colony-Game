using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Lore;
using Colony.Core.Net;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Moving statues and workshop stations (<see cref="Relocations"/>; docs/design/people.md, Moving furniture): a hauler
/// takes the piece down, carries it whole and sets it up elsewhere, in less work than building it, training Construction.</summary>
public class RelocationTests
{
    private static ColonySim Flat(int colonists = 1)
    {
        var w = new VoxelWorld(40, 40, 16);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 40; y++)
        for (int x = 0; x < 40; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w) { NeedsEnabled = false };
        for (int i = 0; i < colonists; i++) sim.AddColonist(i == 0 ? "Brannoc Tallow" : "Ilse Vane", new TilePos(4 + i, 4, 4));
        return sim;
    }

    private static TilePos At(int x, int y) => new(x, y, 4);

    /// <summary>A statue standing (dev mode raises it at once, then is switched off).</summary>
    private static Statue Raise(ColonySim sim, TilePos cell, int facing = 1, StatueSize size = StatueSize.Small)
    {
        sim.SetDevMode(true, false);
        sim.Commands.Execute(new PlaceStatue(cell, Statues.MaterialIndex("stone"), size, facing, StatueOrder.Any));
        sim.Step();
        sim.SetDevMode(false, false);
        return sim.Statues.At(cell) ?? throw new InvalidOperationException("no statue stood");
    }

    /// <summary>Steps until no move is left (or the limit), counting the ticks anyone spent working on one.</summary>
    private static int RunMoves(ColonySim sim, int limit = 20_000)
    {
        int work = 0;
        for (int i = 0; i < limit && sim.Relocations.All.Any(r => r.To is not null); i++)
        {
            sim.Step();
            foreach (var c in sim.Colonists)
                if (c.Task == ColonistTask.Move && c.State == ColonistState.Working) work++;
        }
        return work;
    }

    [Fact]
    public void AStatue_IsMovedWhole_InLessWorkThanCarvingIt_TrainingConstruction()
    {
        var sim = Flat();
        var mover = sim.Colonists[0];
        var from = At(14, 10);
        var s = Raise(sim, from);
        string key = s.Design.Key, title = s.Design.Title, sculptor = s.Design.Sculptor;
        int id = s.Id, quality = s.Design.Quality;
        var to = At(22, 16);
        float xp = mover.SkillXp(SkillBook.Construction);
        string said = sim.Commands.Execute(new MoveFurniture(from, to, 2));
        Assert.Contains("will be moved", said);
        Assert.True(sim.Relocations.Reserved(to), "the destination is kept free meanwhile");
        Assert.NotNull(sim.Constructions.CanPlace(StructureKind.Statue, to)); // no other plan may take it
        int work = RunMoves(sim);
        Assert.Empty(sim.Relocations.All);
        Assert.Null(sim.Statues.At(from));
        var moved = sim.Statues.At(to);
        Assert.Same(s, moved);
        Assert.Equal(id, moved!.Id);
        Assert.Equal(2, moved.Facing);
        Assert.Equal(key, moved.Design.Key);
        Assert.Equal(title, moved.Design.Title);
        Assert.Equal(sculptor, moved.Design.Sculptor);
        Assert.Equal(quality, moved.Design.Quality);
        Assert.Single(sim.Statues.All);
        Assert.True(mover.SkillXp(SkillBook.Construction) > xp, "taking down and setting up train Construction");
        // Far less labour than carving it again (and none of its stuff).
        int build = Constructions.BuildTicks(StructureKind.Statue);
        Assert.True(work > 0 && work < build, $"moving took {work} work ticks, carving takes {build}");
        Assert.False(sim.Items.All.Any(), "no stuff is used or left behind");
    }

    [Fact]
    public void AWorkshopStation_IsMovedWithItsOrders_AndTurned()
    {
        var sim = Flat();
        sim.Rooms.InstantBuild = true;
        sim.Commands.Execute(new PaintRoom("carpentry", At(10, 10), At(18, 16)));
        Assert.Contains("Placed", sim.Commands.Execute(new PlacePart("carpentry.joinery_bench", At(11, 11), false, 1)));
        sim.Rooms.InstantBuild = false;
        var bench = sim.Rooms.PartAt(At(11, 11))!;
        Assert.True(bench.Built);
        sim.Commands.Execute(new SetRecipeOrder(At(11, 11), "fine_furniture", true, false));
        sim.Commands.Execute(new SetRecipePriority(At(11, 11), "fine_furniture", 9, false));
        var orders = bench.Orders.Select(o => (o.Recipe.Output.Id, o.Priority)).ToList();
        Assert.Equal(2, orders.Count);
        var to = At(14, 13);
        Assert.Contains("will be moved", sim.Commands.Execute(new MoveFurniture(At(11, 11), to, 1)));
        Assert.Contains("being moved", sim.Rooms.CanPlace(bench.Type, to, true, bench.Size));
        int work = RunMoves(sim);
        Assert.Empty(sim.Relocations.All);
        Assert.Null(sim.Rooms.PartAt(At(11, 11)));
        var moved = sim.Rooms.PartAt(to);
        Assert.NotNull(moved);
        Assert.Equal(bench.Type, moved!.Type);
        Assert.Equal(to, moved.Origin);
        Assert.True(moved.Rotated);
        Assert.True(moved.Built, "set up, not a blueprint to build again");
        Assert.Equal(orders, moved.Orders.Select(o => (o.Recipe.Output.Id, o.Priority)).ToList());
        Assert.True(work < PartInfo.BuildTicks(bench.Type, bench.Size), $"moving took {work}, building takes {PartInfo.BuildTicks(bench.Type, bench.Size)}");
        // Out of a workshop it can't go.
        Assert.Contains("Can't move it there", sim.Commands.Execute(new MoveFurniture(to, At(30, 30), 0)));
    }

    [Fact]
    public void CalledOff_ItStays_OrLiesWhereItWasPutDown_AndMovesOnLater()
    {
        var sim = Flat();
        var from = At(14, 10);
        var s = Raise(sim, from);
        // Called off before anyone takes it down: it stays.
        sim.Commands.Execute(new MoveFurniture(from, At(22, 16), 0));
        Assert.Contains("stays", sim.Commands.Execute(new CancelMove(from)));
        Assert.Empty(sim.Relocations.All);
        Assert.Same(s, sim.Statues.At(from));
        // Called off while carried: it lies where it was put down.
        sim.Commands.Execute(new MoveFurniture(from, At(30, 30), 0));
        for (int i = 0; i < 20_000 && !sim.Relocations.All[0].Carried; i++) sim.Step();
        var r = Assert.Single(sim.Relocations.All);
        Assert.True(r.Loose && r.Carried);
        for (int i = 0; i < 30; i++) sim.Step(); // a few steps on the way
        Assert.Contains("left lying", sim.Commands.Execute(new CancelMove(r.At)));
        sim.Step();
        Assert.Null(r.To);
        Assert.False(r.Carried);
        Assert.Equal(0, sim.Statues.Count);
        Assert.NotEqual(ColonistTask.Move, sim.Colonists[0].Task);
        Assert.Same(s, r.Statue);
        // Moved again from where it lies: it is set up there, still itself.
        var dest = At(8, 20);
        Assert.Contains("will be moved", sim.Commands.Execute(new MoveFurniture(r.At, dest, 3)));
        RunMoves(sim);
        Assert.Empty(sim.Relocations.All);
        Assert.Same(s, sim.Statues.At(dest));
        Assert.Equal(3, s.Facing);
    }

    [Fact]
    public void ADestination_GoneBad_SendsItNowhere_AndALoosePieceIsBrokenUpByDemolishing()
    {
        var sim = Flat();
        var from = At(14, 10);
        var s = Raise(sim, from);
        Assert.Contains("Can't move it there", sim.Commands.Execute(new MoveFurniture(from, new TilePos(20, 20, 2), 0))); // inside the rock
        Assert.Contains("Can't move it there", sim.Commands.Execute(new MoveFurniture(from, from, 0)));
        Assert.Empty(sim.Relocations.All);
        // Standing still when its destination is walled up: it stays.
        var to = At(30, 30);
        sim.Commands.Execute(new MoveFurniture(from, to, 0));
        sim.World.Set(to, TileType.Stone);
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.Empty(sim.Relocations.All);
        Assert.Same(s, sim.Statues.At(from));
        sim.World.Set(to, TileType.Air);
        // Walled up while it is carried there: put down where its mover is, to go nowhere.
        sim.Commands.Execute(new MoveFurniture(from, to, 0));
        for (int i = 0; i < 20_000 && !sim.Relocations.All[0].Carried; i++) sim.Step();
        sim.World.Set(to, TileType.Stone);
        for (int i = 0; i < 4000 && sim.Relocations.All[0].To is not null; i++) sim.Step();
        var r = Assert.Single(sim.Relocations.All);
        Assert.Null(r.To);
        Assert.True(r.Loose);
        Assert.Equal(0, sim.Statues.Count);
        // Broken up where it lies: half its stuff back.
        sim.Commands.Execute(new Demolish(r.At.Offset(0, 0, -1), r.At.Offset(0, 0, -1)));
        Assert.Empty(sim.Relocations.All);
        Assert.True(sim.Items.TryGet(r.At, out var pile) && pile.Count >= 1);
    }

    [Fact]
    public void OnlyItsOwnColony_MovesIt()
    {
        var settings = new GameSettings(Seed: 7, Width: 96, Depth: 96, Height: 64, Colonists: 2, Colonies: 2);
        var sim = settings.Create();
        sim.NeedsEnabled = false;
        var at = sim.Colonists.First(c => c.Faction == 0).Position;
        TilePos? cell = null;
        for (int dx = 2; dx < 12 && cell is null; dx++)
            if (sim.Constructions.CanPlace(StructureKind.Statue, at.Offset(dx, 0, 0)) is null) cell = at.Offset(dx, 0, 0);
        Assert.NotNull(cell);
        sim.SetDevMode(true, false);
        sim.Commands.Execute(new PlaceStatue(cell!.Value, 0, StatueSize.Small, 0, StatueOrder.Any) { Player = 0 });
        sim.Step();
        sim.SetDevMode(false, false);
        Assert.NotNull(sim.Statues.At(cell.Value));
        Assert.Contains("isn't yours", sim.Commands.Execute(new MoveFurniture(cell.Value, cell.Value.Offset(0, 2, 0), 0) { Player = 1 }));
        Assert.Empty(sim.Relocations.All);
    }

    [Fact]
    public void AMoveUnderWay_SurvivesASnapshot_AndBothGoOnAlike()
    {
        var settings = new GameSettings(Seed: 5, Width: 96, Depth: 96, Height: 64, Colonists: 2, Colonies: 1);
        var sim = settings.Create();
        sim.NeedsEnabled = false;
        var at = sim.Colonists[0].Position;
        var free = new List<TilePos>();
        for (int dx = -10; dx <= 10; dx++)
        for (int dy = -10; dy <= 10; dy++)
        {
            var c = at.Offset(dx, dy, 0);
            if (Math.Abs(dx) + Math.Abs(dy) >= 3 && sim.Constructions.CanPlace(StructureKind.Statue, c) is null) free.Add(c);
        }
        Assert.True(free.Count >= 2);
        var from = free[0];
        var to = free.OrderByDescending(c => Math.Abs(c.X - from.X) + Math.Abs(c.Y - from.Y)).First();
        var s = Raise(sim, from, 0, StatueSize.Grand);
        Assert.Contains("will be moved", sim.Commands.Execute(new MoveFurniture(from, to, 1)));
        for (int i = 0; i < 20_000 && sim.Relocations.All.Count > 0 && !sim.Relocations.All[0].Loose; i++) sim.Step();
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(sim.Relocations.Hash(), loaded.Relocations.Hash());
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        for (int i = 0; i < 400; i++) { sim.Step(); loaded.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        RunMoves(sim);
        RunMoves(loaded);
        Assert.Equal(s.Design.Key, sim.Statues.At(to)?.Design.Key);
        Assert.Equal(s.Design.Key, loaded.Statues.At(to)?.Design.Key);
    }
}
