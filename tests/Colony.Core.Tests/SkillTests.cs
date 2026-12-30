using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Skills (docs/design/skills.md): learned by doing, slower the more one practises in a day, no cheap ways up.</summary>
public class SkillTests
{
    private static ColonySim Flat(int size = 32)
    {
        var w = new VoxelWorld(size, size, 12);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w) { NeedsEnabled = false };
    }

    private static TilePos At(int x, int y) => new(x, y, 4);

    [Fact]
    public void TheBook_IsWhole_AndEveryRecipeTrainsASkill()
    {
        Assert.True(SkillBook.Count >= 20);
        Assert.Equal(SkillBook.Count, SkillBook.All.Select(d => d.Id).Distinct().Count());
        foreach (var d in SkillBook.All)
        {
            Assert.Contains(SkillBook.Groups, g => g.Id == d.Group);
            Assert.False(string.IsNullOrEmpty(d.Trains), $"{d.Id} says nothing of how it is learned");
            for (int race = 0; race < Catalog.Races.Count; race++) Assert.False(string.IsNullOrEmpty(d.NameIn(race)));
        }
        foreach (var r in Catalog.Recipes)
        {
            var (skill, cap) = SkillBook.ForRecipe(r);
            Assert.InRange(skill, 0, SkillBook.Count - 1);
            Assert.InRange(cap, 1, SkillBook.MaxLevel);
        }
    }

    [Fact]
    public void Levels_FollowTheCurve()
    {
        Assert.Equal(0, SkillBook.LevelOf(0));
        for (int l = 1; l <= SkillBook.MaxLevel; l++)
        {
            Assert.Equal(l, SkillBook.LevelOf(SkillBook.XpFor(l)));
            Assert.Equal(l - 1, SkillBook.LevelOf(SkillBook.XpFor(l) - 0.5f));
            Assert.True(SkillBook.XpFor(l) - SkillBook.XpFor(l - 1) > SkillBook.XpFor(l - 1) - SkillBook.XpFor(Math.Max(0, l - 2)) - 0.01f);
        }
        Assert.True(SkillBook.Speed(SkillBook.MaxLevel) > SkillBook.Speed(0));
    }

    [Fact]
    public void ADayOfGrinding_TeachesLessThanTheSameSpreadOverDays()
    {
        var sim = Flat();
        var a = sim.AddColonist("Grinder", At(10, 10));
        var b = sim.AddColonist("Steady", At(12, 10));
        sim.Step();
        int skill = SkillBook.Mining;
        float a0 = a.SkillXp(skill), b0 = b.SkillXp(skill);
        // (both learn at the same pace: compare against each one's own aptitude)
        for (int i = 0; i < 100; i++) a.Learn(sim, skill, 20);
        float grind = (a.SkillXp(skill) - a0) / a.Aptitude(skill);
        float spread = 0;
        for (int day = 0; day < 10; day++)
        {
            for (int i = 0; i < 10; i++) b.Learn(sim, skill, 20);
            do sim.Step(); while (sim.Tick % Balance.Day != 1);
        }
        spread = (b.SkillXp(skill) - b0) / b.Aptitude(skill);
        Assert.True(grind < spread * 0.75f, $"a day's grind gave {grind:0}, ten days' practice {spread:0}");
    }

    [Fact]
    public void TheSparringRing_TeachesOnlyTheBasics()
    {
        var sim = Flat();
        var c = sim.AddColonist("Sparrer", At(10, 10));
        sim.Step();
        var (skill, cap) = SkillBook.ForRecipe(Catalog.Recipes.First(r => r.Station?.Id == "warhall.sparring_ring"));
        Assert.Equal(SkillBook.Melee, skill);
        for (int day = 0; day < 40; day++)
        {
            c.Learn(sim, skill, 5000, cap);
            for (int i = 0; i < Balance.Day; i++) sim.Step();
        }
        Assert.Equal(cap, c.SkillLevel(skill));
        Assert.True(cap <= 5);
    }

    [Fact]
    public void Digging_TrainsMining()
    {
        var sim = Flat();
        var c = sim.AddColonist("Digger", At(10, 10));
        sim.Step();
        for (int x = 12; x < 18; x++)
        {
            sim.World.Set(x, 10, 4, TileType.Stone);
            sim.Designations.Designate(new TilePos(x, 10, 4));
        }
        float xp = c.SkillXp(SkillBook.Mining);
        for (int i = 0; i < 4000 && sim.World.Get(17, 10, 4) != TileType.Air; i++) sim.Step();
        Assert.Equal(TileType.Air, sim.World.Get(17, 10, 4));
        Assert.True(c.SkillXp(SkillBook.Mining) > xp);
    }

    [Fact]
    public void Gifts_AreTwo_AndOneSlowness()
    {
        var sim = Flat();
        for (int k = 0; k < 20; k++)
        {
            var c = sim.AddColonist($"C{k}", At(2 + k, 10));
            int gifted = 0, slow = 0;
            for (int s = 0; s < SkillBook.Count; s++)
            {
                if (c.Aptitude(s) > 1f) gifted++;
                if (c.Aptitude(s) < 1f) slow++;
            }
            Assert.Equal(2, gifted);
            Assert.Equal(1, slow);
        }
    }
}

public class SocialSkillTests
{
    private static ColonySim Flat(int size = 32)
    {
        var w = new VoxelWorld(size, size, 12);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w) { NeedsEnabled = false };
    }

    [Fact]
    public void TheColonyTrades_WithItsBestTrader_OnTradingWork()
    {
        var sim = Flat();
        var trader = sim.AddColonist("Trader", new TilePos(6, 6, 4));
        var other = sim.AddColonist("Other", new TilePos(8, 6, 4));
        sim.Step();
        for (int d = 0; d < 6; d++) { trader.Learn(sim, SkillBook.Bartering, 2000); for (int i = 0; i < Balance.Day; i++) sim.Step(); }
        int level = trader.SkillLevel(SkillBook.Bartering);
        Assert.True(level > other.SkillLevel(SkillBook.Bartering));
        Assert.Equal(level, sim.BarterLevel(0));
        trader.SetPriority(Work.Trading, 0); // not trading: its skill doesn't count
        Assert.Equal(other.SkillLevel(SkillBook.Bartering), sim.BarterLevel(0));
    }

    [Fact]
    public void TheNewSkills_AreInTheBook()
    {
        foreach (var id in new[] { "music", "singing", "poetry", "dancing", "storytelling", "brewing", "hospitality", "interviewing", "bartering", "diplomacy" })
            Assert.Contains(SkillBook.All, d => d.Id == id);
        Assert.Equal(SkillBook.All.First(d => d.Id == "brewing").Index, SkillBook.ForRecipe(Catalog.RecipeFor(Catalog.Item("berry_wine"))!).Skill);
        foreach (Lore.Art art in Enum.GetValues<Lore.Art>()) Assert.Equal("performance", SkillBook.Def(Lore.Inn.SkillOf(art)).Group);
    }
}
