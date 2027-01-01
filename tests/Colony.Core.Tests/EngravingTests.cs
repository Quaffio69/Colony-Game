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

    [Theory]
    [InlineData(1)]
    [InlineData(77)]
    [InlineData(123456)]
    public void AWallsPillars_StandAtItsEnds_MirroredAboutItsMiddle_WithAMiddleBay(int scheme)
    {
        for (int n = 3; n <= 40; n++)
        {
            var pillar = Engravings.PillarColumns(n, scheme);
            Assert.True(pillar[0] && pillar[n - 1], $"ends of {n}");
            for (int u = 0; u < n; u++) Assert.Equal(pillar[u], pillar[n - 1 - u]);
            int bays = 0;
            for (int u = 1; u < n; u++) if (!pillar[u] && pillar[u - 1]) bays++;
            Assert.True(bays % 2 == 1, $"an odd count of bays in {n}: {bays}");
        }
        Assert.DoesNotContain(true, Engravings.PillarColumns(2, scheme));
    }

    [Fact]
    public void OneOrderAlongAWall_IsLaidOutAsAWhole_PillarsAtItsEnds_ACentrepieceInItsMiddle_KeptWhenCut()
    {
        var sim = Flat();
        for (int x = 10; x <= 18; x++) sim.World.Set(x, 20, 4, TileType.Wall); // a wall nine long, open both sides
        sim.Commands.Execute(new DesignateBox(new TilePos(10, 20, 4), new TilePos(18, 20, 4), DesignationKind.Engrave));

        var plans = Enumerable.Range(10, 9).Select(x => { Assert.True(sim.Engravings.TryGetPlan(new TilePos(x, 20, 4), out var q)); return q; }).ToArray();
        Assert.All(plans, q => Assert.True(q.IsWall && q.ULen == 9 && q.VLen == 1 && q.Scheme == plans[0].Scheme));
        Assert.Equal(EngraveRole.Pillar, plans[0].Role);
        Assert.Equal(EngraveRole.Pillar, plans[8].Role);
        Assert.Equal(EngraveRole.Centre, plans[4].Role);
        for (int u = 0; u < 9; u++) Assert.Equal(plans[u].Role, plans[8 - u].Role); // mirrored

        // a plan waiting for its engraver is saved
        var mid = Snapshot.Load(Snapshot.Take(sim, new GameSettings(1, 48, 48, 12, 0, 1)));
        Assert.True(mid.Engravings.TryGetPlan(new TilePos(14, 20, 4), out var mq) && mq == plans[4]);
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(mid));

        for (int x = 10; x <= 18; x++) sim.CompleteDesignation(new TilePos(x, 20, 4), skill: x * 2 - 20); // engravers of every hand
        Assert.True(sim.Engravings.TryGet(new TilePos(14, 20, 4), out var e) && e.Plan == plans[4] && e.Design == plans[0].Scheme);
        Assert.True(sim.Engravings.TryGet(new TilePos(18, 20, 4), out var master) && master.Quality == 4); // the better hand cuts finer
        Assert.False(sim.Engravings.TryGetPlan(new TilePos(14, 20, 4), out _));
        var loaded = Snapshot.Load(Snapshot.Take(sim, new GameSettings(1, 48, 48, 12, 0, 1)));
        Assert.True(loaded.Engravings.TryGet(new TilePos(14, 20, 4), out var le) && le == e);
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
    }

    [Fact]
    public void ADoorway_SplitsAWallInTwo_EachWithItsOwnPillars()
    {
        var sim = Flat();
        for (int x = 10; x <= 20; x++) if (x != 15) sim.World.Set(x, 20, 4, TileType.Wall);
        sim.Commands.Execute(new DesignateBox(new TilePos(10, 20, 4), new TilePos(20, 20, 4), DesignationKind.Engrave));
        foreach (int x in new[] { 10, 14, 16, 20 })
            Assert.True(sim.Engravings.TryGetPlan(new TilePos(x, 20, 4), out var q) && q.Role == EngraveRole.Pillar && q.ULen == 5, $"x {x}");
    }

    [Fact]
    public void OneOrderOverAFloor_GetsABorder_CornerRosettes_AndAMedallionAtItsHeart()
    {
        var sim = Flat();
        sim.Commands.Execute(new DesignateBox(new TilePos(10, 10, 3), new TilePos(16, 14, 3), DesignationKind.Engrave)); // 7 by 5
        int Count(EngraveRole r)
        {
            int n = 0;
            for (int y = 10; y <= 14; y++) for (int x = 10; x <= 16; x++)
                if (sim.Engravings.TryGetPlan(new TilePos(x, y, 3), out var q) && q.Role == r) n++;
            return n;
        }
        Assert.Equal(4, Count(EngraveRole.Corner));
        Assert.Equal(2 * 5 + 2 * 3, Count(EngraveRole.Border));
        Assert.Equal(9, Count(EngraveRole.Medallion)); // 3 by 3 at the heart
        Assert.Equal(35 - 4 - 16 - 9, Count(EngraveRole.Field));
        Assert.True(sim.Engravings.TryGetPlan(new TilePos(13, 12, 3), out var heart) && heart.Role == EngraveRole.Medallion);

        var one = new TilePos(30, 30, 3); // a tile alone keeps a design of its own
        sim.Commands.Execute(new DesignateBox(one, one, DesignationKind.Engrave));
        sim.CompleteDesignation(one, 0);
        Assert.True(sim.Engravings.TryGet(one, out var e) && e.Plan.Role == EngraveRole.Lone);
    }
}
