using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Fixes from the 2026-12-08 playtest of war and monuments (docs/playtest/reports/2026-12-08-war-monuments.md).</summary>
public class PlaytestFixTests
{
    private static ColonySim Meadow(int size = 40, int height = 14)
    {
        var w = new VoxelWorld(size, size, height);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            for (int z = 0; z <= 2; z++) w.Set(x, y, z, TileType.Stone);
            w.Set(x, y, 3, TileType.Grass);
        }
        var sim = new ColonySim(w);
        sim.Rooms.InstantBuild = true;
        return sim;
    }

    private static TilePos G(int x, int y) => new(x, y, 3);
    private static TilePos F(int x, int y) => new(x, y, 4);

    [Fact]
    public void AKitchenWhoseFlourCrateWasFilledWithGrain_ClearsItAndBakesAgain()
    {
        var sim = Meadow();
        sim.NeedsEnabled = false;
        sim.Stockpiles.AddFloorBox(G(2, 2), G(8, 8));
        sim.Items.Drop(F(2, 2), Catalog.Item("charcoal"), 20);
        sim.Rooms.Paint(Catalog.Workshop("kitchen"), G(20, 20), G(27, 26));
        var room = sim.Rooms.All[0];
        var mill = sim.Rooms.Place(Catalog.Part("kitchen.millstone"), F(22, 21), false)!;
        var oven = sim.Rooms.Place(Catalog.Part("kitchen.oven"), F(22, 24), false)!;
        Assert.True(sim.Rooms.SetRecipe(oven, Catalog.RecipeFor(Catalog.Item("bread"))!) || oven.Recipe!.Output.Id == "bread");
        var crates = Enumerable.Range(0, 3).Select(i => sim.Rooms.Place(PartType.InputCrate, F(20, 20 + i), false)!).ToList();
        sim.Rooms.Place(PartType.OutputCrate, F(27, 20), false);
        sim.Rooms.Place(PartType.OutputCrate, F(27, 21), false);
        // The deadlock the playtest found: grain in two crates, charcoal in the third, flour nowhere to go but the millstone's full crate.
        sim.Items.Drop(crates[0].Cells[0], ItemType.Grain, 20);
        sim.Items.Drop(crates[1].Cells[0], ItemType.Grain, 4);
        sim.Items.Drop(crates[2].Cells[0], Catalog.Item("charcoal"), 20);
        sim.Items.Drop(F(27, 20), Catalog.Item("flour"), 40);
        Assert.True(Hauling.Surplus(crates[1], ItemType.Grain, sim.Items));
        Assert.False(Hauling.Surplus(crates[0], ItemType.Grain, sim.Items));
        for (int i = 0; i < 3; i++) sim.AddColonist($"C{i}", F(12 + i, 12));
        var bread = Catalog.Item("bread");
        for (int t = 0; t < 20_000 && sim.Items.Totals()[bread.Index] == 0; t++) sim.Step();
        Assert.True(sim.Items.Totals()[bread.Index] > 0, "the kitchen never baked again");
    }

    [Fact]
    public void AColonyShortOfFood_WorksItsKitchenBeforeItsCarpentry()
    {
        var sim = Meadow(48);
        sim.Stockpiles.AddFloorBox(G(2, 2), G(8, 8));
        sim.Rooms.Paint(Catalog.Workshop("carpentry"), G(10, 20), G(17, 26)); // painted first: listed first
        var saw = sim.Rooms.Place(Catalog.Part("carpentry.saw_bench"), F(12, 21), false)!;
        sim.Rooms.Place(PartType.InputCrate, F(10, 20), false);
        sim.Rooms.Place(PartType.OutputCrate, F(17, 20), false);
        sim.Items.Drop(F(10, 20), ItemType.Log, 20);
        sim.Rooms.Paint(Catalog.Workshop("kitchen"), G(30, 20), G(37, 26));
        var mill = sim.Rooms.Place(Catalog.Part("kitchen.millstone"), F(32, 21), false)!;
        sim.Rooms.Place(PartType.InputCrate, F(30, 20), false);
        sim.Rooms.Place(PartType.OutputCrate, F(37, 20), false);
        sim.Items.Drop(F(30, 20), ItemType.Grain, 20);
        sim.Items.Drop(F(3, 3), ItemType.Berries, 2); // under a day of food
        for (int t = 0; t < Society.FoodCheckTicks + 2; t++) sim.Step();
        var eater = sim.AddColonist("Eater", F(3, 4)); // someone to feed, who works no machines
        sim.Commands.Execute(new SetWorkPriority(eater.Id, Work.Industry, 0));
        for (int t = 0; t < Society.FoodCheckTicks + 2; t++) sim.Step();
        Assert.True(sim.Society.FoodShort);
        var cook = sim.AddColonist("Cook", F(20, 12));
        for (int t = 0; t < 4000 && mill.ClaimedBy < 0 && saw.ClaimedBy < 0; t++) sim.Step();
        Assert.True(mill.ClaimedBy >= 0 || saw.ClaimedBy >= 0, $"nobody worked a machine: the cook is {cook.Describe()}");
        Assert.Equal(cook.Id, mill.ClaimedBy);
    }

    private static (ColonySim Sim, Civilization Civ) Civs(int seed = 31)
    {
        var settings = new GameSettings(Seed: seed, Width: 256, Depth: 256, Height: 96, Colonists: 3, Colonies: 1) { Civs = new CivSettings(2, CivDifficulty.Hard, CivHistory.Young, Wild: 0) };
        var sim = settings.Create();
        sim.NeedsEnabled = false;
        var civ = sim.Civs.All.First(c => !c.Wild);
        civ.Ensure(sim.Factions.Count);
        return (sim, civ);
    }

    [Fact]
    public void APeopleWinningAWar_IsSlowerToMakePeace()
    {
        var (sim, civ) = Civs();
        sim.Commands.Execute(new Parley(civ.Id, DiploAct.DeclareWar));
        var war = sim.Civs.Wars.Between(civ.Id, 0)!;
        int before = sim.Civs.Wars.PeaceScore(sim, civ, war);
        for (int i = 0; i < 4; i++) sim.Civs.Wars.Fallen(sim, 0, civ.Faction); // four of the colony's taken
        Assert.Equal(before - 4 * Balance.WarVictoryZeal, sim.Civs.Wars.PeaceScore(sim, civ, war));
        for (int d = 0; d < Balance.WarMinDays; d++) sim.Civs.RunDay(sim, live: false);
        if (sim.Civs.Wars.PeaceScore(sim, civ, war) <= Balance.CivHostile)
            Assert.Contains("winning", sim.Commands.Execute(new Parley(civ.Id, DiploAct.OfferPeace)));
    }

    [Fact]
    public void NewSiteNames_AreUniqueInTheWorld()
    {
        var (sim, _) = Civs(44);
        var names = sim.Civs.All.SelectMany(c => c.Sites).Select(s => s.Name).Concat(sim.Civs.Ruins.Select(r => r.Name)).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Fact]
    public void AColonysPeople_NeverShareAName()
    {
        var sim = Meadow();
        for (int i = 0; i < 40; i++) sim.AddColonist(sim.NameFor(0, 7, i % 3), F(10 + i % 20, 10 + i / 20));
        var names = sim.Colonists.Select(c => c.Name).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Fact]
    public void GoodsLyingByAnEnemySite_AreLeftAlone()
    {
        var (sim, civ) = Civs();
        var site = civ.Sites[0];
        Assert.False(sim.Civs.Wars.Perilous(sim, 0, site.Center));
        sim.Commands.Execute(new Parley(civ.Id, DiploAct.DeclareWar));
        Assert.True(sim.Civs.Wars.Perilous(sim, 0, site.Center));
        Assert.True(sim.Civs.Wars.Perilous(sim, 0, site.Center.Offset(Balance.SiegeNear, 0, 0)));
        Assert.False(sim.Civs.Wars.Perilous(sim, 0, site.Center.Offset(Balance.SiegeNear + 1, 0, 0)));
        Assert.False(sim.Civs.Wars.Perilous(sim, civ.Faction, site.Center)); // its own people go there
    }

    [Fact]
    public void AMillstonesOutputCrateHoldingSpiltGrain_IsClearedEvenWithTheStoresFull()
    {
        var sim = Meadow();
        sim.NeedsEnabled = false;
        sim.Rooms.Paint(Catalog.Workshop("kitchen"), G(20, 20), G(27, 26));
        sim.Rooms.Place(Catalog.Part("kitchen.millstone"), F(22, 21), false);
        var input = sim.Rooms.Place(PartType.InputCrate, F(20, 20), false)!;
        var output = sim.Rooms.Place(PartType.OutputCrate, F(27, 20), false)!;
        sim.Items.Drop(input.Cells[0], ItemType.Grain, 20);
        sim.Items.Drop(output.Cells[0], ItemType.Grain, 14); // set down there: no flour can go in
        sim.AddColonist("Miller", F(12, 12)); // no stockpile at all
        var flour = Catalog.Item("flour");
        for (int t = 0; t < 8000 && sim.Items.Totals()[flour.Index] == 0; t++) sim.Step();
        Assert.True(sim.Items.Totals()[flour.Index] > 0, "the millstone never stored its flour");
    }

    [Fact]
    public void AMadeGood_IsWorthMoreThanWhatWentIntoIt()
    {
        Assert.True(CivTrade.Value(Catalog.Item("cut_diamond")) > CivTrade.Value(Catalog.Item("rough_diamond")));
        Assert.True(CivTrade.Value(Catalog.Item("sword")) > 2 * CivTrade.Value(Catalog.Item("steel")));
        Assert.True(CivTrade.Value(Catalog.Item("regalia")) > CivTrade.Value(Catalog.Item("cut_diamond")) + CivTrade.Value(Catalog.Item("cut_ruby")));
        Assert.True(CivTrade.Value(ItemType.Stone) < CivTrade.Value(ItemType.Plank));
    }

    [Fact]
    public void ShortOfFood_ColonistsEatTheHallsBread_AndTheHallsAreNotRefilled()
    {
        var sim = Meadow();
        sim.Rooms.Paint(Catalog.Hall, G(20, 20), G(26, 26));
        var crate = sim.Rooms.Place(PartType.InputCrate, F(21, 21), false)!;
        sim.Items.Drop(crate.Cells[0], Catalog.Item("bread"), 10);
        sim.Stockpiles.AddFloorBox(G(2, 2), G(6, 6));
        var c = sim.AddColonist("Hungry", F(10, 10));
        c.Satiety = Needs.Famished - 1;
        for (int t = 0; t < 1500 && sim.Items.UnitsOf(Catalog.Item("bread")) == 10; t++) sim.Step();
        Assert.True(sim.Society.FoodShort);
        Assert.True(sim.Items.UnitsOf(Catalog.Item("bread")) < 10, "the colonist starved beside the hall's bread");
        // Food that turns up goes to the colonists' stores, not into the hall's crates.
        sim.Items.Drop(F(12, 12), ItemType.Berries, 5);
        for (int t = 0; t < 600; t++) sim.Step();
        Assert.Equal(0, Rooms.Stock(sim.Rooms.RoomAt(F(21, 21))!, PartRole.Input, ItemType.Berries, sim.Items));
    }

    [Fact]
    public void WallsRoundABox_OnASlope_StepWithTheGround()
    {
        var w = new VoxelWorld(30, 30, 14);
        for (int y = 0; y < 30; y++)
        for (int x = 0; x < 30; x++)
        {
            int top = x >= 15 ? 4 : 3; // a one-level step up at x 15
            for (int z = 0; z < top; z++) w.Set(x, y, z, TileType.Stone);
            w.Set(x, y, top, TileType.Grass);
        }
        var sim = new ColonySim(w);
        int n = sim.Constructions.PlaceOutline(new TilePos(10, 10, 3), new TilePos(19, 14, 4), 1);
        Assert.Equal(2 * 10 + 2 * 5, n); // every edge of the 10x5 outline, on both sides of the step
    }

    [Fact]
    public void APeopleThatHasClearlyWon_DictatesPeace_TakingTribute_AndKeepingWhomItHolds()
    {
        var (sim, civ) = Civs();
        sim.Commands.Execute(new Parley(civ.Id, DiploAct.DeclareWar));
        var war = sim.Civs.Wars.Between(civ.Id, 0)!;
        sim.Items.Drop(sim.Colonists.First(c => c.Faction == 0).Position, ItemType.Plank, 200);
        for (int i = 0; i < 16; i++) sim.Civs.Wars.Fallen(sim, 0, civ.Faction); // sixteen of the colony's fallen, none of theirs
        Assert.True(Wars.Victorious(war));
        for (int d = 0; d <= Balance.WarMinDays && sim.Civs.Wars.Between(civ.Id, 0) is not null; d++) sim.Civs.RunDay(sim, live: true);
        Assert.Null(sim.Civs.Wars.Between(civ.Id, 0));
        Assert.Contains(sim.Events, e => e.Text.Contains("dictate peace"));
        Assert.True(sim.Items.UnitsOf(ItemType.Plank) < 200, "no tribute was taken");
    }

    [Fact]
    public void Fighters_NeverStrikeAChild()
    {
        var (sim, civ) = Civs();
        sim.Commands.Execute(new Parley(civ.Id, DiploAct.DeclareWar));
        var parent = sim.Colonists.First(c => c.Faction == 0);
        var child = sim.AddColonist("Child", parent.Position);
        child.IsChild = true;
        var foe = sim.AddColonist("Raider", parent.Position, noNeeds: true, faction: civ.Faction);
        foe.Kit(Catalog.Item("sword"), null, null);
        foe.SetDrafted(sim, true);
        foreach (var c in sim.Colonists.Where(c => c.Faction == 0 && c != child).ToList()) sim.Commands.Execute(new SetDrafted(c.Id, false));
        for (int t = 0; t < 600; t++) sim.Step();
        Assert.Equal(Colonist.MaxHealth, child.Health);
    }
}
