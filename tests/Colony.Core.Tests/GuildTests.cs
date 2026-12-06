using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

public class GuildTests
{
    private static readonly TilePos In = new(20, 20, 4), Out = new(27, 24, 4), Bench = new(21, 21, 4);

    /// <summary>A flat field (ground at level 4) with a carpentry: a saw bench, an input crate of logs, an output crate.</summary>
    private static (ColonySim Sim, Room Room) Carpentry(int logs = 20)
    {
        var w = new VoxelWorld(64, 64, 16);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w);
        sim.Factions[0].Landing = new TilePos(2, 32, 0);
        sim.Factions[0].Folk.ArrivalsCome = false;
        sim.Rooms.InstantBuild = true;
        sim.Rooms.Paint(RoomType.Carpentry, new TilePos(20, 20, 4), new TilePos(27, 24, 4));
        Assert.NotNull(sim.Rooms.Place(PartType.Sawbench, Bench, false));
        Assert.NotNull(sim.Rooms.Place(PartType.InputCrate, In, false));
        Assert.NotNull(sim.Rooms.Place(PartType.OutputCrate, Out, false));
        if (logs > 0) sim.Items.Drop(In, ItemType.Log, logs);
        // A guildhall of rank II in reach: guilds sit in a monument's sphere, two seats.
        var seat = sim.Rooms.RoomAt(new TilePos(20, 6, 4)) ?? (sim.Rooms.Paint(Catalog.CultureById("guildhall").Room, new TilePos(20, 6, 4), new TilePos(25, 11, 4)) > 0 ? sim.Rooms.RoomAt(new TilePos(20, 6, 4)) : null);
        Assert.NotNull(sim.Rooms.Place(Catalog.Part("guildhall.master_bench"), new TilePos(21, 8, 4), false));
        sim.Rooms.SetRank(seat!, 2);
        sim.Step();
        return (sim, sim.Rooms.RoomAt(In)!);
    }

    /// <summary>A 10x10 hall with <paramref name="folk"/> living in it.</summary>
    private static FolkDistrict Hall(ColonySim sim, int folk, int tier = 0)
    {
        sim.Rooms.Paint(Catalog.Hall, new TilePos(50, 27, 4), new TilePos(59, 36, 4));
        sim.Step();
        var d = sim.Factions[0].Folk.DistrictOf(sim.Rooms.RoomAt(new TilePos(50, 27, 4))!)!;
        d.Units = folk * Folk.Unit;
        d.Tier = tier;
        d.PorterSetting = 0; // these halls only crew guilds
        return d;
    }

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    private static string Charter(ColonySim sim) => sim.Commands.Execute(new CharterGuild(In, true));

    [Fact]
    public void ACharter_WaitsUntilColonistsHaveProvenTheWorkshop()
    {
        var (sim, room) = Carpentry(logs: 40);
        Assert.StartsWith("Prove it first", Charter(sim));
        Assert.False(room.Chartered);
        sim.AddColonist("Hand", new TilePos(10, 12, 4));
        room.HandBatches = Balance.GuildProofBatches - 3; // the last few by hand
        int t = 0;
        for (; t < 20_000 && room.HandBatches < Balance.GuildProofBatches; t++) sim.Step();
        Assert.True(room.HandBatches >= Balance.GuildProofBatches, $"{room.HandBatches} batches by hand after {t} ticks");
        Assert.Contains("chartered", Charter(sim));
        Assert.True(room.Chartered);
        Assert.Contains("guild", room.Name);
        Assert.Equal("Halls are for folk; they aren't workshops", new Room { Id = 99, Type = Catalog.Hall }.CharterBlock);
    }

    [Fact]
    public void AGuild_WorksItsMachines_WithNoColonistAtAll()
    {
        var (sim, room) = Carpentry(logs: 8); // 32 planks: one output crate holds them
        room.HandBatches = Balance.GuildProofBatches;
        var hall = Hall(sim, 20);
        Assert.Contains("chartered", Charter(sim));
        Run(sim, 2000);
        var bench = room.PartsWithRole(PartRole.Machine).Single();
        Assert.True(room.GuildBatches >= 4, $"guild batches {room.GuildBatches}: {Rooms.Status(room, sim)}");
        Assert.True(sim.Items.TryGet(Out, out var planks) && planks.Type == ItemType.Plank && planks.Count > 0);
        Assert.Equal(Guilds.CrewOf(bench), hall.Employed);
        Assert.Equal(1, sim.Factions[0].Guilds.Staffed);
        Assert.Empty(sim.Colonists);
        // Every log sawn: what went in came out, and no promise is left hanging.
        Run(sim, 4000);
        var recipe = Catalog.RecipeFor(ItemType.Plank)!;
        Assert.Equal(8 * recipe.OutCount / recipe.Inputs[0].Count, sim.Items.UnitsOf(ItemType.Plank));
        Assert.Equal(0, sim.Items.UnitsOf(ItemType.Log));
        Assert.All(sim.Items.All, kv => Assert.True(kv.Value is { Reserved: 0, Incoming: 0 }, $"{kv.Key}: {kv.Value}"));
        Assert.Equal(0, bench.GuildLeft);
    }

    [Fact]
    public void AGuildWithoutFolk_StandsIdle_AndSaysWhoItNeeds()
    {
        var (sim, room) = Carpentry(logs: 20);
        room.HandBatches = Balance.GuildProofBatches;
        Charter(sim);
        sim.AddColonist("Hand", new TilePos(10, 12, 4)); // a colonist could saw, but a guild's machines are its folk's
        Run(sim, 1500);
        Assert.Equal(0, sim.ItemsProduced);
        Assert.Contains("guild needs 6 Commoners", Rooms.Status(room, sim));
        // The charter ends: the colonist takes the work back.
        sim.Commands.Execute(new CharterGuild(In, false));
        Run(sim, 2000);
        Assert.True(sim.ItemsProduced > 0);
    }

    [Fact]
    public void LearnedRecipes_NeedFolkOfALearnedTier()
    {
        var (sim, room) = Carpentry(logs: 0);
        var joinery = sim.Rooms.Place(Catalog.Part("carpentry.joinery_bench"), new TilePos(24, 21, 4), false)!;
        sim.Rooms.RemovePart(sim.Rooms.PartAt(Bench)!);
        Assert.True(sim.Rooms.SetRecipe(joinery, Catalog.RecipeFor(Catalog.Item("fine_furniture"))!)); // Literate
        foreach (var (item, x) in new[] { ("furniture", 20), ("gold_leaf", 21), ("pigments", 22) })
        {
            var cell = new TilePos(x, 24, 4);
            sim.Rooms.Place(PartType.InputCrate, cell, false);
            sim.Items.Drop(cell, Catalog.Item(item), 4);
        }
        room.HandBatches = Balance.GuildProofBatches;
        var hall = Hall(sim, 50, tier: 0);
        Charter(sim);
        Run(sim, 600);
        Assert.Equal(0, room.GuildBatches);
        Assert.Contains("Artisans", Rooms.Status(room, sim));
        hall.Tier = 1; // Artisans have learned their letters
        Run(sim, 3000);
        Assert.True(room.GuildBatches > 0, Rooms.Status(room, sim));
        Assert.True(sim.Items.UnitsOf(Catalog.Item("fine_furniture")) > 0);
    }

    [Fact]
    public void AMachineRemovedMidBatch_LeavesItsInputsBehind()
    {
        var (sim, room) = Carpentry(logs: 3);
        room.HandBatches = Balance.GuildProofBatches;
        Hall(sim, 20);
        Charter(sim);
        var bench = sim.Rooms.PartAt(Bench)!;
        int t = 0;
        for (; t < 200 && bench.GuildLeft == 0; t++) sim.Step();
        Assert.True(bench.GuildLeft > 0, "a batch under way");
        int logs = sim.Items.UnitsOf(ItemType.Log);
        Assert.True(logs < 3);
        sim.Rooms.RemovePart(bench);
        Assert.Equal(3, sim.Items.UnitsOf(ItemType.Log));
        Assert.All(sim.Items.All, kv => Assert.True(kv.Value.Incoming == 0, $"{kv.Key}: {kv.Value}"));
    }

    [Fact]
    public void AGuildMidBatch_SurvivesASnapshot_AndPlaysOnIdentically()
    {
        var settings = new GameSettings(Seed: 8, Width: 96, Depth: 96, Height: 48, Colonists: 0, Colonies: 1);
        var (sim, room) = Carpentry(logs: 30);
        room.HandBatches = Balance.GuildProofBatches;
        Hall(sim, 20);
        Charter(sim);
        var bench = sim.Rooms.PartAt(Bench)!;
        for (int t = 0; t < 300 && bench.GuildLeft == 0; t++) sim.Step();
        Run(sim, 20);
        Assert.True(bench.GuildLeft > 0);

        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.True(loaded.Rooms.RoomAt(In)!.Chartered);
        for (int i = 1; i <= 1500; i++)
        {
            sim.Step();
            loaded.Step();
            if (i % 100 == 0) Assert.True(StateHash.Compute(sim) == StateHash.Compute(loaded), $"diverged by tick {sim.Tick}");
        }
        Assert.Equal(room.GuildBatches, loaded.Rooms.RoomAt(In)!.GuildBatches);
    }

    [Fact]
    public void AnIdleGuild_SaysWhatItsCratesAreShortOf()
    {
        var (sim, room) = Carpentry(logs: 0);
        room.HandBatches = Balance.GuildProofBatches;
        Hall(sim, 20);
        sim.Rooms.RemovePart(sim.Rooms.PartAt(Bench)!);
        var bench = sim.Rooms.Place(PartType.Sawbench, Bench, false, size: 3)!; // a big saw: several logs a batch
        Charter(sim);
        int full = bench.Batch.InCount(0);
        Assert.True(full > 1);
        sim.Items.Drop(In, ItemType.Log, full - 1);
        Assert.True(sim.Items.ReserveIncoming(In, ItemType.Log, 1)); // more on its way: it waits for a full batch
        sim.Step();
        Assert.Equal($"guild waiting for a full batch: logs {full - 1}/{full}", Rooms.Status(room, sim));
    }

    [Fact]
    public void ChartersAGuildWhoseCrewsNeedItsOwnGoods_Warns()
    {
        // A playtest chartered alchemy: its crews must be Artisans, Artisans need its remedies, and when the hall fell
        // to Commoners the guild stopped and could never lift it back.
        var (sim, _) = Carpentry(logs: 0);
        sim.Rooms.Paint(Catalog.Workshop("alchemy"), new TilePos(30, 20, 4), new TilePos(36, 24, 4));
        var alembic = sim.Rooms.Place(Catalog.Part("alchemy.alembic"), new TilePos(31, 21, 4), false)!;
        sim.Rooms.SetRecipe(alembic, Catalog.RecipeFor(Catalog.Item("tinctures"))!);
        Assert.Equal("tinctures", alembic.Recipe!.Output.Id);
        sim.Rooms.Place(PartType.InputCrate, new TilePos(30, 24, 4), false);
        sim.Rooms.Place(PartType.InputCrate, new TilePos(31, 24, 4), false);
        sim.Rooms.Place(PartType.OutputCrate, new TilePos(36, 24, 4), false);
        var lab = sim.Rooms.RoomAt(new TilePos(30, 20, 4))!;
        lab.HandBatches = Balance.GuildProofBatches;
        var reply = sim.Commands.Execute(new CharterGuild(new TilePos(30, 20, 4), true));
        Assert.Contains("Careful: its crews must be Artisans, and Artisans need remedies", reply);
        Hall(sim, 50, tier: 0);
        Assert.Contains("which this guild makes: end the charter", Rooms.Status(lab, sim));
        Assert.DoesNotContain("Careful", sim.Commands.Execute(new CharterGuild(In, true)) is var r && r.Contains("Prove") ? "" : r); // sawing feeds no tier
    }
}
