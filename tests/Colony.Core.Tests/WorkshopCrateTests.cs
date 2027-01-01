using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Workshops keep their own crates, and skilled stations want a roof.</summary>
public class WorkshopCrateTests
{
    /// <summary>Stone up to z=2, grass at z=3: the floor cells are at z=4.</summary>
    private static ColonySim Meadow(int size = 40, int height = 14)
    {
        var w = new VoxelWorld(size, size, height);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            for (int z = 0; z <= 2; z++) w.Set(x, y, z, TileType.Stone);
            w.Set(x, y, 3, TileType.Grass);
        }
        return new ColonySim(w);
    }

    private static TilePos G(int x, int y) => new(x, y, 3);
    private static TilePos F(int x, int y) => new(x, y, 4);

    private static List<Part> Crates(Room room, PartRole role) => room.Parts.Where(p => p.Role == role).ToList();

    [Fact]
    public void AWorkshop_KeepsACrateForEachInputAndProduct_AndTakesAwayWhatNoMachineWants()
    {
        var sim = Meadow();
        sim.Commands.Execute(new PaintRoom("carpentry", G(2, 2), G(10, 7)));
        var room = sim.Rooms.All[0];
        var joinery = sim.Rooms.Place(Catalog.Part("carpentry.joinery_bench"), F(4, 4), false)!; // a blueprint: its crates come at once
        Assert.Equal(Catalog.RecipeFor(Catalog.Item("furniture")), joinery.Recipe); // its first recipe: planks + cloth
        sim.Step();
        Assert.Equal(2, Crates(room, PartRole.Input).Count);
        Assert.Single(Crates(room, PartRole.Output));
        Assert.All(room.Parts.Where(p => PartInfo.IsCrate(p.Type)), c => Assert.True(c.Auto && c.Built, "a crate the room keeps stands at once"));
        // Beside the machine, not across the room.
        Assert.All(room.Parts.Where(p => PartInfo.IsCrate(p.Type)), c => Assert.True(joinery.Cells.Min(m => Math.Abs(m.X - c.Cells[0].X) + Math.Abs(m.Y - c.Cells[0].Y)) <= 2));

        // A shield takes planks alone: the cloth crate (empty) goes; a second product wants a second output crate.
        Assert.True(sim.Rooms.SetRecipe(joinery, Catalog.RecipeFor(Catalog.Item("wooden_shield"))!));
        Assert.True(sim.Rooms.SetOrder(joinery, Catalog.RecipeFor(Catalog.Item("wooden_ware"))!, true));
        sim.Step();
        Assert.Single(Crates(room, PartRole.Input));
        Assert.Equal(2, Crates(room, PartRole.Output).Count);

        // A crate holding goods stays until it is emptied, even when nothing wants it.
        var kept = Crates(room, PartRole.Output)[0];
        sim.Items.Drop(kept.Cells[0], ItemType.Plank, 3);
        sim.Rooms.RemovePart(joinery);
        sim.Step();
        Assert.Equal([kept], room.Parts.Where(p => PartInfo.IsCrate(p.Type)).ToList());
    }

    [Fact]
    public void HandCrates_AreLeftToThePlayer_AndPlacedCratesNeedNoBuilding()
    {
        var sim = Meadow();
        sim.Commands.Execute(new PaintRoom("carpentry", G(2, 2), G(10, 7)));
        var room = sim.Rooms.All[0];
        Assert.Contains("you place", sim.Commands.Execute(new SetCrates(F(2, 2), true)));
        sim.Rooms.Place(PartType.Sawbench, F(4, 4), false);
        sim.Step();
        Assert.Empty(room.Parts.Where(p => PartInfo.IsCrate(p.Type)));
        var crate = sim.Rooms.Place(PartType.InputCrate, F(8, 6), false)!;
        Assert.True(crate.Built);
        Assert.False(crate.Auto);
        Assert.Equal(0, crate.Cost.Count);

        // Handed back to the room: it adds only the output crate it lacks (the player's input crate counts).
        sim.Commands.Execute(new SetCrates(F(2, 2), false));
        sim.Step();
        Assert.Single(Crates(room, PartRole.Input));
        Assert.Single(Crates(room, PartRole.Output));
    }

    [Fact]
    public void ASkilledStation_WorksSlowerUnderTheOpenSky_UntilItIsRoofed()
    {
        var sim = Meadow();
        sim.Rooms.InstantBuild = true;
        sim.Commands.Execute(new PaintRoom("textiles", G(2, 2), G(10, 7)));
        var loom = sim.Rooms.Place(Catalog.Part("textiles.loom"), F(4, 4), false)!;
        var wheel = sim.Rooms.Place(Catalog.Part("textiles.spinning_wheel"), F(4, 6), false)!;
        Assert.True(loom.Type.Indoors);
        Assert.False(wheel.Type.Indoors);
        var cloth = loom.Recipe!;
        float room = loom.Room.WorkRate(cloth);
        Assert.Equal(room * Balance.OpenSkyRate, sim.Rooms.Rate(loom, cloth), 0.001f);
        Assert.Equal(room, sim.Rooms.Rate(wheel, wheel.Recipe!), 0.001f);
        var open = sim.Rooms.RateLines(loom, cloth);
        Assert.Contains(open, l => l.Name == "Open to the sky" && l.Tone == RateTone.Bad && l.Change < 0);
        Assert.Contains(open, l => l.Name == "No tools" && l.Tone == RateTone.Bad);
        Assert.Contains(sim.Rooms.RateLines(wheel, wheel.Recipe!), l => l.Tone == RateTone.Note);

        // A roof over half of it isn't enough; over all of it is.
        sim.World.SetRoof(loom.Cells[0], 1);
        Assert.True(sim.Rooms.Unroofed(loom));
        foreach (var c in loom.Cells) sim.World.SetRoof(c, 1);
        Assert.Equal(room, sim.Rooms.Rate(loom, cloth), 0.001f);
        Assert.Contains(sim.Rooms.RateLines(loom, cloth), l => l.Name == "Under a roof" && l.Tone == RateTone.Good);

        // Tools show what they give.
        sim.Rooms.Place(PartType.ToolRack, F(8, 4), false, size: 2);
        Assert.Contains(sim.Rooms.RateLines(loom, cloth), l => l.Name == "Tools" && l.Tone == RateTone.Good && l.Change > 0);
    }

    [Fact]
    public void RockOverhead_IsARoof()
    {
        var sim = Meadow();
        sim.World.Set(5, 5, 9, TileType.Stone); // a ledge five levels up
        Assert.True(sim.Rooms.Covered(F(5, 5)));
        Assert.False(sim.Rooms.Covered(F(6, 5)));
        sim.World.SetFloor(new TilePos(6, 5, 6), 1); // a floor laid two levels up
        Assert.True(sim.Rooms.Covered(F(6, 5)));
    }

    [Fact]
    public void AScarceInput_GoesToTheMachineMakingWhatTheColonyLacks()
    {
        // A playtest's textile hall spun all its fiber into thread, rope and rushlights (the wheel came first) and made no cloth.
        var sim = Meadow();
        sim.Rooms.InstantBuild = true;
        sim.Commands.Execute(new PaintRoom("textiles", G(2, 2), G(12, 9)));
        var wheel = sim.Rooms.Place(Catalog.Part("textiles.spinning_wheel"), F(4, 6), false)!;
        var loom = sim.Rooms.Place(Catalog.Part("textiles.loom"), F(4, 3), false)!;
        sim.Step();
        var room = wheel.Room;
        var crate = Crates(room, PartRole.Input).First(c => !sim.Items.TryGet(c.Cells[0], out _)).Cells[0];
        var thread = wheel.OrderOf(Catalog.RecipeFor(Catalog.Item("thread"))!)!;
        sim.Items.Drop(crate, Catalog.Item("fiber"), 2); // one batch's worth
        sim.Items.Drop(F(11, 8), Catalog.Item("thread"), 20); // thread plenty, cloth none
        Assert.True(Rooms.Yields(sim, wheel, thread, guild: false));
        Assert.False(Rooms.Yields(sim, loom, loom.OrderOf(loom.Recipe!)!, guild: false));

        // Cloth plentiful: the wheel may spin.
        sim.Items.Drop(F(11, 7), Catalog.Item("cloth"), 40);
        Assert.False(Rooms.Yields(sim, wheel, thread, guild: false));
    }
}
