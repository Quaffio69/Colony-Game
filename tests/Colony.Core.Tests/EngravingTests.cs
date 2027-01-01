using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Lore;
using Colony.Core.Net;
using Colony.Core.Orders;
using Colony.Core.Industry;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Engravings cut into stone (docs/design/culture.md, Engravings).</summary>
public class EngravingTests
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

    [Fact]
    public void AColonist_EngravesExposedStone_TrainingArtistry_AndTheEngravingIsSavedHashedAndLostWithItsStone()
    {
        var sim = Flat();
        var c = sim.AddColonist("Brannoc Tallow", new TilePos(4, 4, 4));
        var floor = new TilePos(8, 4, 3);      // the rock under foot: its top is open
        var buried = new TilePos(8, 4, 1);     // deep in the rock: no face to cut
        sim.World.Set(12, 4, 4, TileType.Wall); // a built block standing on the floor
        var block = new TilePos(12, 4, 4);

        Assert.False(sim.Engravings.CanEngrave(buried));
        Assert.False(sim.Designations.Designate(buried, DesignationKind.Engrave));
        Assert.False(sim.Designations.Designate(new TilePos(8, 4, 5), DesignationKind.Engrave)); // air
        sim.Commands.Execute(new DesignateBox(floor, floor, DesignationKind.Engrave));
        sim.Commands.Execute(new DesignateBox(block, block, DesignationKind.Engrave));
        Assert.True(sim.Designations.TryGet(floor, out var k) && k == DesignationKind.Engrave);

        float xp = c.SkillXp(SkillBook.Artistry);
        for (int i = 0; i < 4000 && sim.Engravings.Count < 2; i++) sim.Step();
        Assert.Equal(2, sim.Engravings.Count);
        Assert.Equal(TileType.Stone, sim.World.Get(floor)); // the stone stays
        Assert.Equal(TileType.Wall, sim.World.Get(block));
        Assert.False(sim.Designations.Contains(floor));
        Assert.True(c.SkillXp(SkillBook.Artistry) > xp, "engraving trains Artistry");
        Assert.True(sim.Engravings.TryGet(floor, out var e) && e.Quality == 0); // a novice's plain cut
        Assert.False(sim.Engravings.CanEngrave(floor)); // engraved already

        var loaded = Snapshot.Load(Snapshot.Take(sim, new GameSettings(1, 48, 48, 12, 0, 1)));
        Assert.True(loaded.Engravings.TryGet(floor, out var le) && le == e);
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));

        sim.World.Set(block, TileType.Air); // taken down: its engraving goes with it
        Assert.False(sim.Engravings.Has(block));
        Assert.Equal(1, sim.Engravings.Count);
    }

    [Fact]
    public void AMastersEngraving_IsFiner_AndRaisesTheGrandeurOfTheRoomItFaces()
    {
        var sim = Flat();
        sim.Rooms.InstantBuild = true;
        sim.Rooms.Paint(Catalog.CultureById("library").Room, new TilePos(10, 10, 4), new TilePos(14, 14, 4), 0);
        sim.Step();
        var lib = sim.Rooms.RoomAt(new TilePos(10, 10, 4))!;
        int before = Folk.GrandeurParts(sim, lib).Materials;

        for (int x = 10; x <= 14; x++)
        {
            var p = new TilePos(x, 12, 3);
            Assert.True(sim.Designations.Designate(p, DesignationKind.Engrave));
            sim.CompleteDesignation(p, skill: SkillBook.MaxLevel);
        }
        Assert.True(sim.Engravings.TryGet(new TilePos(12, 12, 3), out var e) && e.Quality == 4);
        Assert.True(Engravings.Grandeur(e) > Engravings.Grandeur(e with { Quality = 0 }));
        Assert.Equal(before + (int)(5 * Engravings.Grandeur(e)), Folk.GrandeurParts(sim, lib).Materials);
    }
}
