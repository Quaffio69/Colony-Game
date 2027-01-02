using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Net;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Dowsing (docs/design/world.md): a miner walks to an underground spot with the rods, the player's reading lays down
/// hazes of lodes and hollows round it, sharper for a better reading, and teaches Dowsing once per spot.</summary>
public class DowsingTests
{
    /// <summary>Stone to level 8 on a 40x24 map: a tunnel at level 4 along y = 8, a gold lode up and east of its middle, a
    /// sealed cave to the west.</summary>
    private static ColonySim Mine(int grade = Dowsings.MaxGrade)
    {
        var w = new VoxelWorld(40, 24, 12);
        for (int z = 0; z <= 8; z++)
        for (int y = 0; y < 24; y++)
        for (int x = 0; x < 40; x++)
            w.Set(x, y, z, TileType.Stone);
        for (int x = 2; x <= 22; x++) w.Set(x, 8, 4, TileType.Air); // the tunnel (its floor the stone at level 3)
        for (int z = 5; z <= 6; z++)
        for (int y = 12; y <= 14; y++)
        for (int x = 18; x <= 20; x++)
            w.Set(x, y, z, TileType.GoldOre); // the lode
        for (int z = 3; z <= 5; z++)
        for (int y = 2; y <= 4; y++)
        for (int x = 4; x <= 7; x++)
            w.Set(x, y, z, TileType.Air); // the cave (not joined to the tunnel)
        var sim = new ColonySim(w) { NeedsEnabled = false };
        sim.Dowsings.DevSetGrade(0, grade); // the rods made (none at the start of a real game)
        return sim;
    }

    private static Dowsing WaitForRods(ColonySim sim)
    {
        for (int i = 0; i < 3000; i++)
        {
            sim.Step();
            if (sim.Dowsings.All.FirstOrDefault(d => d.Stage == DowseStage.Waiting) is { } d) return d;
        }
        throw new Xunit.Sdk.XunitException("nobody held out the rods");
    }

    [Fact]
    public void ADowsing_WalksThere_AndItsReading_LeavesLodesAndHollows_TeachingOncePerSpot()
    {
        var sim = Mine();
        var miner = sim.AddColonist("Miner", new TilePos(2, 8, 4));
        Assert.NotNull(Dowsings.Problem(sim.World, new TilePos(2, 8, 9))); // up top, under the sky: no
        Assert.NotNull(Dowsings.Problem(sim.World, new TilePos(12, 3, 4))); // inside the rock: no
        var spot = new TilePos(14, 8, 4);
        Assert.Null(Dowsings.Problem(sim.World, spot));
        sim.Commands.Execute(new Dowse(spot));
        Assert.Contains("already", sim.Commands.Execute(new Dowse(spot.Offset(-2, 0, 0)))); // one at a time

        var d = WaitForRods(sim);
        Assert.Equal(spot, miner.Position);
        Assert.Equal(ColonistTask.Dowse, miner.Task);
        Assert.True(d.PullX > 0 && d.PullY > 0 && d.PullZ > 0, $"the rods pull toward the lode (up and to the east): {d.PullX},{d.PullY},{d.PullZ}");

        // Waiting on the reading, it stays put.
        for (int i = 0; i < 200; i++) sim.Step();
        Assert.Equal(spot, miner.Position);

        float xp0 = miner.SkillXp(SkillBook.Dowsing);
        sim.Commands.Execute(new ReadDowse(d.Id, 95));
        Assert.Equal(DowseStage.Read, d.Stage);
        Assert.NotEqual(ColonistTask.Dowse, miner.Task);
        Assert.True(miner.SkillXp(SkillBook.Dowsing) > xp0, "a reading teaches Dowsing");
        Assert.Contains(d.Hazes, h => !h.Hollow && Near(h.Cell, new TilePos(19, 13, 5), 3));
        Assert.Contains(d.Hazes, h => h.Hollow && Near(h.Cell, new TilePos(5, 3, 4), 4));
        Assert.DoesNotContain(d.Hazes, h => !h.Hollow && Near(h.Cell, new TilePos(6, 3, 4), 4)); // no ore by the cave
        // The tunnel the dowser walked down is known ground, no hollow to find (a playtest's readings all found their shaft).
        Assert.DoesNotContain(d.Hazes, h => h.Hollow && h.Cell.X >= 11 && Math.Abs(h.Cell.Y - 8) <= 1 && Math.Abs(h.Cell.Z - 4) <= 1);
        Assert.True(d.Radius >= Balance.DowseRadius, $"reaches {d.Radius}");

        // A snapshot keeps the reading.
        var loaded = Snapshot.Load(Snapshot.Take(sim, new GameSettings(1, 40, 24, 12, 0, 1)));
        Assert.Equal(d.Hazes.Count, Assert.Single(loaded.Dowsings.All).Hazes.Count);
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));

        // Read again at the same spot: nothing more learned (no easy ways up).
        sim.Commands.Execute(new Dowse(spot));
        var again = WaitForRods(sim);
        float xp1 = miner.SkillXp(SkillBook.Dowsing);
        sim.Commands.Execute(new ReadDowse(again.Id, 95));
        Assert.Equal(xp1, miner.SkillXp(SkillBook.Dowsing));
    }

    [Fact]
    public void APoorReading_IsCoarser_AndAnUnheededOne_IsTakenRoughly()
    {
        var sim = Mine();
        sim.AddColonist("Miner", new TilePos(2, 8, 4));
        var spot = new TilePos(14, 8, 4);
        sim.Commands.Execute(new Dowse(spot));
        var sharp = WaitForRods(sim);
        sim.Commands.Execute(new ReadDowse(sharp.Id, 100));
        int sharpLodeHazes = sharp.Lodes;
        int sharpSize = sharp.Hazes.Min(h => h.Size);

        sim.Commands.Execute(new CancelDowse(sharp.Id)); // wiped off the maps
        Assert.Empty(sim.Dowsings.All);

        // Nobody plays the reading: after a while the rods' rough reading is taken anyway.
        sim.Commands.Execute(new Dowse(spot.Offset(-1, 0, 0)));
        var rough = WaitForRods(sim);
        for (int i = 0; i < Balance.DowseWaitTicks + 40 && rough.Stage != DowseStage.Read; i++) sim.Step();
        Assert.Equal(DowseStage.Read, rough.Stage);
        Assert.Equal(Balance.DowseUnheededScore, rough.Score);
        Assert.True(rough.Hazes.Min(h => h.Size) > sharpSize, "a poor reading's hazes are coarser");
        Assert.True(rough.Lodes <= sharpLodeHazes);
    }

    [Fact]
    public void TheRods_ComeAGradeAtATime_LockedAtTheStart_CavesFirst_OreWithAttunedRods()
    {
        var sim = Mine(grade: 0);
        var miner = sim.AddColonist("Miner", new TilePos(2, 8, 4));
        var spot = new TilePos(14, 8, 4);
        Assert.Equal(0, sim.Dowsings.Grade(sim, 0));
        Assert.Contains("Forge", sim.Commands.Execute(new Dowse(spot))); // no rods yet: locked, and says how to get them
        Assert.Empty(sim.Dowsings.All);
        Assert.Contains("dev mode", sim.Commands.Execute(new DevRods(3))); // the dev command wants dev mode

        // The first pair of dowsing rods made opens it: caves nobody has seen within the short reach, no ore.
        sim.Dowsings.Produced(sim, 0, Dowsings.RodsItem);
        Assert.Equal(1, sim.Dowsings.Grade(sim, 0));
        Assert.Contains(sim.Events, e => e.Text.Contains("first dowsing rods"));
        sim.Commands.Execute(new Dowse(spot));
        var first = WaitForRods(sim);
        Assert.Equal(1, first.Grade);
        Assert.True(first.PullX < 0 && first.PullY < 0, $"plain rods pull toward the cave (west and north), not the lode: {first.PullX},{first.PullY},{first.PullZ}");
        Assert.Equal(Balance.DowseReach[1] + miner.SkillLevel(SkillBook.Dowsing), first.Radius);
        sim.Commands.Execute(new ReadDowse(first.Id, 95));
        Assert.True(first.Hollows > 0);
        Assert.Equal(0, first.Lodes); // the lode up to the east is in reach, but plain rods don't feel ore

        // Attuned rods: farther, and the lode is felt.
        sim.Dowsings.Produced(sim, 0, Dowsings.AttunedItem);
        sim.Dowsings.Produced(sim, 0, Dowsings.RodsItem); // a lesser pair made later takes nothing away
        Assert.Equal(2, sim.Dowsings.Grade(sim, 0));
        sim.Commands.Execute(new Dowse(spot.Offset(-1, 0, 0)));
        var attuned = WaitForRods(sim);
        Assert.Equal(Balance.DowseReach[2] + miner.SkillLevel(SkillBook.Dowsing), attuned.Radius);
        sim.Commands.Execute(new ReadDowse(attuned.Id, 95));
        Assert.True(attuned.Lodes > 0 && attuned.Hollows > 0);

        // Saved with the grade.
        var loaded = Snapshot.Load(Snapshot.Take(sim, new GameSettings(1, 40, 24, 12, 0, 1)));
        Assert.Equal(2, loaded.Dowsings.Grade(loaded, 0));
        Assert.Equal(1, loaded.Dowsings.All.First(d => d.Id == first.Id).Grade);
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
    }

    [Fact]
    public void ANobleOfTheSecondTier_ChartersTheSurveyors_OnlyOverAttunedRods()
    {
        var w = new VoxelWorld(48, 48, 12);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 48; y++)
        for (int x = 0; x < 48; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w) { NeedsEnabled = false };
        for (int i = 0; i < 18; i++) sim.AddColonist($"Champion {i}", new TilePos(2 + i, 40, 4));
        sim.Nobility.Day(sim, 0);
        var titles = sim.Nobility.Of(0).ToList();
        var ch = sim.Colonists.Where(c => Lore.Council.CanSit(c, 0)).OrderBy(c => c.Id).ToList();
        for (int i = 0; i < 3; i++) sim.Commands.Execute(new Ennoble(titles[i].Id, ch[i].Id));
        sim.Commands.Execute(new PromoteTitle(titles[0].Id));
        Assert.Equal(Balance.DowseCharterTier, titles[0].Tier);
        Assert.True(Dowsings.Chartered(sim, 0));
        Assert.Equal(0, sim.Dowsings.Grade(sim, 0)); // a noble alone gives no rods
        sim.Dowsings.Produced(sim, 0, Dowsings.RodsItem);
        Assert.Equal(1, sim.Dowsings.Grade(sim, 0));
        sim.Dowsings.Produced(sim, 0, Dowsings.AttunedItem);
        Assert.Equal(Dowsings.MaxGrade, sim.Dowsings.Grade(sim, 0));
        Assert.Null(sim.Dowsings.NextGrade(sim, 0));
        // The title vacated: the charter lapses, the attuned rods stay.
        sim.Commands.Execute(new Ennoble(titles[0].Id, -1));
        Assert.Equal(2, sim.Dowsings.Grade(sim, 0));
        Assert.Contains("noble", sim.Dowsings.NextGrade(sim, 0));
    }

    [Fact]
    public void TheRods_AreInTheProductionTree_MadeAtTheForgeThenAttunedByTheAlchemist()
    {
        var rods = Industry.Catalog.RecipeFor(Dowsings.RodsItem)!;
        Assert.Equal("forge", rods.Workshop.Id);
        var attuned = Industry.Catalog.RecipeFor(Dowsings.AttunedItem)!;
        Assert.Equal("alchemy", attuned.Workshop.Id);
        Assert.Contains(attuned.Inputs, i => i.Item == Dowsings.RodsItem); // attuned rods are made from a pair of rods
        Assert.Equal("Sounding Fork", Dowsings.RodsItem.Def.NameIn(1));
        Assert.Equal("Tide Rods", Dowsings.RodsItem.Def.NameIn(2));
        Assert.Equal(1, new Industry.RecipeOrder(rods).Limit); // one pair is enough: a new order stops there ("keep")
        Assert.Equal(1, new Industry.RecipeOrder(attuned).Limit);
    }

    private static bool Near(TilePos a, TilePos b, int r) =>
        Math.Abs(a.X - b.X) <= r && Math.Abs(a.Y - b.Y) <= r && Math.Abs(a.Z - b.Z) <= r;
}
