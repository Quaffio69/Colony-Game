using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Nature;
using Colony.Core.Orders;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Tests;

public class CommandTests
{
    private static readonly TilePos A = new(3, 4, 5), B = new(9, 10, 6);

    private static readonly BuildCopy SampleCopy = new(6, 4, 2,
        [new CopyEdge(-1, 0, 0, EdgeInfo.East, StructureKind.EdgeWall, 2), new CopyEdge(3, 3, 1, EdgeInfo.North, StructureKind.Window, 4)],
        [new CopyCell(0, 0, 0, CopyTile.Floor, 1), new CopyCell(5, 3, 1, CopyTile.Stair, (int)TileType.DownStair)],
        [new CopyRoom("carpentry", [(0, 0, 0), (1, 0, 0)], [new CopyPart("carpentry.joinery_bench", 0, 0, 0, true, 2, [new CopyOrder("spear", 9, 12)])])]);

    public static IEnumerable<object[]> EveryCommand() => new Command[]
    {
        new DesignateBox(A, B, DesignationKind.UpDownStair), new DesignateStairs(A, B), new SettleGame(), new SetDrafted(3, true), new SetDrafted(-1, false), new SquadMove(B), new HuntAnimal(7), new SendScouts(4) { Player = 1 }, new RecallScouts(-1), new RecallScouts(3) { Player = 2 }, new DesignatePlants(DesignationKind.Chop, 1, 2, 3, 4), new DesignatePlants(DesignationKind.Gather, 1, 2, 3, 4, B), new CancelPlants(DesignationKind.Chop, 4, 3, 2, 1, A),
        new CancelPlants(DesignationKind.Gather, 4, 3, 2, 1), new CancelOrders(A, B), new AddStockpile(A, B), new AddFarm(PlantKind.Glowcap, A, B),
        new PlaceWalls(A, B), new CancelWalls(A, B), new DebugCompleteAll(), new PaintRoom("carpentry", A, B), new EraseRoom(A, B),
        new PlacePart("carpentry.saw", A, true, 3), new RemoveParts(A, B), new CycleRecipe(A, true), new PlaceStructure(StructureKind.Pump, A, 3),
        new RemoveStructures(A, B), new PlaceEdge(StructureKind.Door, A, EdgeInfo.North, 2), new RemoveEdge(A, EdgeInfo.East),
        new EdgeLine(StructureKind.Window, A, EdgeInfo.East, 12, 4, true), new PlaceOutline(A, B, 3), new PlaceHouse(A, B, 3, 2, 1, 4, 2), new AddStorey(A, B, 1, 2, 3, 2, 1), new SetDormers(A, B, true), new ClearWalls(A, B), new PlaceCopy(Copies.Empty, A, 0), new PlaceCopy(SampleCopy, B, 3) { Player = 1 },
        new Covers(StructureKind.Roof, A, B, 2, false), new SetWorkPriority(7, Work.Hauling, 1) { Player = 3 }, new SetHomePolicy(A, 2),
        new SetPolicyTier(1, 4, 3), new SetPolicyPerResident(0, 2, 1.25f), new SetPolicyShared(3, true), new AssignHome(new(3, 4, 5), 7), new LabelMachine(Orders.LinkKind.Gate, new(3, 4, 5), 1, "North gate") { Player = 1 }, new LabelMachine(Orders.LinkKind.Pump, new(6, 7, 8), -1, ""), new PlacePump(new(3, 4, 5), 2, 6) { Player = 1 }, new PlacePipeRun(new(3, 4, 5), new(9, 4, 6)) { Player = 1 }, new AddPolicy(),
        new PlaceRacks(A, B, 2), new Demolish(A, B), new AddTradeDepot(A, B) { Player = 1 },
        new ProposeTrade(2, new Trade.TradeTerms([new Trade.TradeTerm(0, "planks", 20), new Trade.TradeTerm(2, "iron_ingot", 3)])),
        new OfferToSite(4, new Trade.TradeTerms([new Trade.TradeTerm(0, "planks", 20), new Trade.TradeTerm(2, "bread", 3)])),
        new Parley(2, Civs.DiploAct.ProposeBorders) { Player = 1 }, new Parley(0, Civs.DiploAct.Insult), new AnswerEnvoy(7, true), new AnswerEnvoy(3, false) { Player = 2 },
        new SetLevy(new TilePos(4, 5, 6), 12), new MusterHall(new TilePos(4, 5, 6), -2, true) { Player = 1 }, new MusterHall(new TilePos(-1, -1, -1), 3, false), new SetDrawbridge(new TilePos(3, 4, 5), true) { Player = 1 }, new Dowse(new TilePos(6, 7, 8)) { Player = 1 }, new ReadDowse(3, 77), new CancelDowse(4) { Player = 1 }, new DevRods(2) { Player = 1 }, new DevRods(0), new PlaceDrawbridge(new TilePos(3, 4, 5), 2, 7, 3) { Player = 1 }, new PlaceDrawbridge(new TilePos(3, 4, 5), 1, 2, 0, true), new BarDoor(new TilePos(3, 4, 5), 1, true) { Player = 1 }, new BarDoor(new TilePos(3, 4, 5), -1, false), new SetPump(new TilePos(3, 4, 5), false) { Player = 1 }, new WorkConsole(new TilePos(3, 4, 5), Orders.LinkKind.Trap, new TilePos(6, 7, 8), -1, 1) { Player = 1 }, new WorkConsole(new TilePos(3, 4, 5), Orders.LinkKind.Door, new TilePos(6, 7, 8), 1, 0), new SetOperator(new TilePos(3, 4, 5), true) { Player = 1 }, new SetOperator(new TilePos(3, 4, 5), false), new PlaceGate(new TilePos(3, 4, 5), 1, 4, 6, 1) { Player = 1 }, new SetGate(new TilePos(3, 4, 5), true), new CallLevy(true) { Player = 1 }, new CallLevy(false), new SetWarAim(2, true) { Player = 1 }, new SetCaptive(7, Agents.CaptiveOrder.Slave) { Player = 1 }, new Ransom(3),
        new CounterTrade(5, new Trade.TradeTerms([new Trade.TradeTerm(1, "bread", 9)])) { Player = 1 }, new AcceptTrade(5), new RejectTrade(6) { Player = 2 }, new SetMachineLimit(A, 50), new SetMachineRecipe(A, "furniture", true) { Player = 1 }, new SetRecipeOrder(A, "wooden_bed", true, false) { Player = 2 }, new SetRecipePriority(B, "furniture", 9, true), new SetOrderLimit(A, "planks", 40) { Player = 1 }, new SetCrates(B, true) { Player = 2 }, new SetFarmCrop(A, 8) { Player = 1 }, new NameEra("The Copper Years", true) { Player = 1 }, new SetBanner(new Lore.Banner(1, 2, 6, 3, 7)) { Player = 1 }, new AdoptWay(3, 2) { Player = 1 }, new Appoint(2, 14) { Player = 1 }, new Appoint(4, -1), new Dedicate(A, 3) { Player = 1 }, new Dedicate(B, -1), new AnswerGod(A, true) { Player = 1 }, new AnswerGod(B, false), new SetInnOpen(A, true) { Player = 1 }, new SetInnOpen(B, false), new SetHospital(A, 6, 2, 20) { Player = 1 }, new AssignDoctor(B, 7, true), new AssignDoctor(A, 3, false) { Player = 2 }, new AskRite(4, 9, A) { Player = 1 }, new CancelRite(4), new PlaceStatue(A, 3, Lore.StatueSize.Grand, 2, new Lore.StatueOrder(false, Lore.StatueSubject.God, 1)) { Player = 1 }, new PlaceStatue(B, 0, Lore.StatueSize.Small, 0, Lore.StatueOrder.Any), new PlaceStatue(A, 2, Lore.StatueSize.Small, 1, Lore.StatueOrder.Any, 12, 1) { Player = 2 }, new TurnStatue(A, 1) { Player = 1 }, new TurnStatue(B, -1), new MoveFurniture(A, B, 3) { Player = 1 }, new MoveFurniture(B, A, 0), new CancelMove(A) { Player = 2 }, new CallToArms(true) { Player = 1 }, new CallToArms(false), new AssignCourt(A, 1, 4) { Player = 1 }, new AssignCourt(B, 2, 17), new AssignCourt(A, 0, -1) { Player = 2 }, new SetCourt(A, 3, 40) { Player = 1 }, new SetCourt(B, 0, 0), new Ennoble(5, 12) { Player = 1 }, new Ennoble(6, -1), new PromoteTitle(5) { Player = 2 }, new SetHarvestLimit(3, 200) { Player = 1 }, new CommissionRelic(A) { Player = 1 }, new KeepRelic(7, B), new HandRelic(3, 12) { Player = 2 }, new GiveRelic(4, 1), new SetMilitia(12, true) { Player = 1 }, new SetMilitia(3, false), new CommissionWork(41) { Player = 2 }, new CommissionWork(-1), new HaggleTribute(6) { Player = 1 }, new SetFolkLimit(250), new SetFolkLimit(0) { Player = 1 }, new CharterGuild(A, true) { Player = 1 }, new FolkField(B, false) { Player = 2 }, new SetOrderPriority(A, B, 1) { Player = 2 }, new SetDevMode(true, false), new DevSpawn(A, "excavator", 2) { Player = 1 },
        new ConfigureStockpile(3, Items.StockpileOption.Name, Text: "Pantry"), new ConfigureStockpile(4, Items.StockpileOption.Workshop, 12, 1) { Player = 2 }, new ConfigureStockpile(1, Items.StockpileOption.Reach), new ClaimColony(2, "Ann", "abc123"),
        new PlaceConveyor(A, "EENfUUaD", Transport.PortKind.Crate, B, Transport.PortKind.Belt, A) { Player = 1 }, new RemoveConveyor(B), new FilterConveyor(A, "planks", 3),
        new RemoveZones(A, B, true, false) { Player = 1 }, new RemoveZones(A, B, false, true), new SetPorters(A, 12), new SetPorters(B, -1) { Player = 2 }, new ChooseRace(1) { Player = 1 }, new RaiseMonument(A) { Player = 1 }, new NameMonument(B, "The Lorehold of Thrain"), new NameMonument(A, ""), new BuyPerk(A, 2) { Player = 1 }, new HoldFestival(B), new AppointKeeper(A, 7), new AppointKeeper(B, -1) { Player = 3 }, new MakeGreatWork(A) { Player = 1 },
    }.Select(c => new object[] { c });

    [Theory]
    [MemberData(nameof(EveryCommand))]
    public void EveryCommand_SurvivesTheWire(Command command)
    {
        var back = CommandCodec.Decode(CommandCodec.Encode(command));
        Assert.Equal(command, back);
        Assert.Equal(command.Player, back.Player);
    }

    /// <summary>What a colony looks like, compactly: anything a lost or misordered command would change.</summary>
    private static string Fingerprint(ColonySim sim)
    {
        var parts = new List<string> { $"tick {sim.Tick}", $"orders {sim.Designations.Count}", $"zones {sim.Stockpiles.Count}", $"rooms {sim.Rooms.All.Count}" };
        foreach (var c in sim.Colonists) parts.Add($"{c.Id}@{c.Position}:{c.Task}:{c.Satiety}");
        parts.Add(string.Join(",", sim.Items.Totals()));
        long tiles = 17;
        var w = sim.World;
        for (int z = 0; z < w.Height; z++)
        for (int y = 0; y < w.Depth; y++)
        for (int x = 0; x < w.Width; x++)
            tiles = tiles * 31 + (int)w.Get(x, y, z);
        parts.Add($"tiles {tiles}");
        return string.Join(" | ", parts);
    }

    [Fact]
    public void AGame_ReplaysExactly_FromItsCommandLog()
    {
        static ColonySim Make() => ColonySim.Generate(new WorldGenSettings(Seed: 7, Width: 64, Depth: 64, Height: 40), colonists: 4);
        var sim = Make();
        var home = sim.Colonists[0].Position;
        int g = home.Z - 1;
        for (int i = 0; i < 200; i++) sim.Step();
        sim.Commands.Submit(new DesignateBox(new TilePos(home.X + 3, home.Y - 2, g), new TilePos(home.X + 6, home.Y + 2, g), DesignationKind.Dig));
        sim.Commands.Submit(new AddStockpile(new TilePos(home.X - 4, home.Y - 4, g), new TilePos(home.X - 2, home.Y - 2, g)));
        for (int i = 0; i < 300; i++) sim.Step();
        sim.Commands.Execute(new DesignatePlants(DesignationKind.Chop, 0, 0, 63, 63));
        sim.Commands.Execute(new SetWorkPriority(sim.Colonists[1].Id, Work.Mining, 1));
        sim.Commands.Execute(new SetWorkPriority(sim.Colonists[2].Id, Work.Hauling, 0));
        int ordered = sim.Designations.Count;
        for (int i = 0; i < 1500; i++) sim.Step();
        Assert.Equal(5, sim.Commands.Log.Count);
        Assert.True(sim.Designations.Count < ordered - 5, $"the colonists did some of the work: {sim.Designations.Count} of {ordered} orders left"); // so the replay has something to match

        var bytes = CommandCodec.EncodeLog(sim.Commands.Log);
        var replayed = Make();
        CommandQueue.Replay(replayed, CommandCodec.DecodeLog(bytes), sim.Tick);
        Assert.Equal(Fingerprint(sim), Fingerprint(replayed));
    }

    [Fact]
    public void QueuedCommands_ApplyBeforeTheNextTick_AndAreLoggedWithIt()
    {
        var sim = ColonySim.Generate(new WorldGenSettings(Seed: 3, Width: 48, Depth: 48, Height: 32), colonists: 0);
        for (int i = 0; i < 10; i++) sim.Step();
        var c = sim.Colonists.Count > 0 ? sim.Colonists[0].Position : new TilePos(24, 24, sim.World.SurfaceLevel(24, 24));
        string? message = null;
        sim.Commands.Applied += (_, m) => message = m;
        sim.Commands.Submit(new DesignateBox(new TilePos(20, 20, 1), new TilePos(22, 22, 1), DesignationKind.Dig));
        Assert.Equal(0, sim.Designations.Count); // queued, not yet applied
        sim.Step();
        Assert.Equal(9, sim.Designations.Count);
        Assert.Equal("Dig: designated 9 tiles", message);
        Assert.Equal(10, sim.Commands.Log[0].Tick); // applied before tick 11
    }
}
