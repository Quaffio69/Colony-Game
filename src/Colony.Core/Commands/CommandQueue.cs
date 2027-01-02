using Colony.Core.Agents;
using Colony.Core.Nature;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Commands;

/// <summary>A command and the tick it was applied before.</summary>
public readonly record struct LoggedCommand(long Tick, Command Command);

/// <summary>
/// Player commands for a sim. <see cref="Submit"/> queues; <see cref="Flush"/> applies everything queued before the
/// next tick (the sim also flushes at the start of every <see cref="ColonySim.Step"/>), in submission order, and logs
/// each with the tick it ran before. Replaying a log on the same starting world reproduces the game exactly
/// (<see cref="Replay"/>); lockstep multiplayer will schedule remote commands for a tick the same way.
/// </summary>
public sealed class CommandQueue
{
    private readonly ColonySim _sim;
    private readonly List<Command> _pending = new();
    private readonly List<LoggedCommand> _log = new();

    public CommandQueue(ColonySim sim) => _sim = sim;

    /// <summary>Every command applied so far, with its tick.</summary>
    public IReadOnlyList<LoggedCommand> Log => _log;
    /// <summary>Keep the log (on by default; a very long game could turn it off).</summary>
    public bool Recording { get; set; } = true;
    /// <summary>Fires for each applied command with its message (the UI shows the local player's).</summary>
    public event Action<Command, string>? Applied;

    public void Submit(Command command) => _pending.Add(command);

    /// <summary>Applies everything queued now (before the next tick). Returns the last message, if any.</summary>
    public string? Flush()
    {
        string? last = null;
        if (_pending.Count == 0) return null;
        var batch = _pending.ToArray();
        _pending.Clear();
        foreach (var c in batch) last = Run(c);
        return last;
    }

    /// <summary>Submits and applies at once (single player, or a command already agreed for this tick).</summary>
    public string Execute(Command command)
    {
        Flush();
        return Run(command);
    }

    private string Run(Command c)
    {
        // A computer-run civilization acts through its own rules, never through commands (nobody plays it).
        string message = (uint)c.Player < (uint)_sim.Factions.Count && _sim.Factions[c.Player].IsCiv ? $"{_sim.Factions[c.Player].Name} is a computer-run civilization: nobody plays it" : c.Apply(_sim);
        if (Recording) _log.Add(new LoggedCommand(_sim.Tick, c));
        Applied?.Invoke(c, message);
        return message;
    }

    /// <summary>
    /// Plays a recorded game on a fresh sim made the same way as the original: steps to each command's tick, applies
    /// it, and steps on to <paramref name="untilTick"/>.
    /// </summary>
    public static void Replay(ColonySim sim, IEnumerable<LoggedCommand> log, long untilTick)
    {
        foreach (var (tick, command) in log)
        {
            while (sim.Tick < tick) sim.Step();
            sim.Commands.Execute(command);
        }
        while (sim.Tick < untilTick) sim.Step();
    }
}

/// <summary>Binary form of commands (for the network and saved replays): a tag byte, the player, then the fields.</summary>
public static class CommandCodec
{
    private enum Tag : byte
    {
        DesignateBox = 1, DesignateStairs, DesignatePlants, CancelPlants, CancelOrders, AddStockpile, AddFarm, PlaceWalls,
        CancelWalls, DebugCompleteAll, PaintRoom, EraseRoom, PlacePart, RemoveParts, CycleRecipe, PlaceStructure,
        RemoveStructures, PlaceEdge, RemoveEdge, EdgeLine, PlaceOutline, ClearWalls, Covers, SetWorkPriority, SetHomePolicy,
        SetPolicyTier, SetPolicyPerResident, SetPolicyShared, AddPolicy, SettleGame, SetDrafted, SquadMove, PlaceRacks, Demolish,
        AddTradeDepot, ProposeTrade, CounterTrade, AcceptTrade, RejectTrade, SetMachineLimit, PlaceHouse, SetOrderPriority, SetDevMode, DevSpawn,
        ConfigureStockpile, ClaimColony, PlaceConveyor, RemoveConveyor, FilterConveyor, CharterGuild,
        RemoveZones, SetPorters, ChooseRace, RaiseMonument, NameMonument, BuyPerk, HoldFestival, AppointKeeper, MakeGreatWork, OfferToSite, Parley, AnswerEnvoy, SetLevy, CallLevy, SetWarAim, SetCaptive, Ransom, SetMachineRecipe, CommissionRelic, KeepRelic, HandRelic, GiveRelic,
        SetRecipeOrder, SetRecipePriority, SetOrderLimit, SetHarvestLimit, HuntAnimal, FolkField,
        PlaceCopy, SendScouts, RecallScouts, AddStorey, SetDormers, DesignatePlantsAt, CancelPlantsAt, SetCrates, SetFarmCrop, NameEra, SetBanner, AdoptWay, Appoint, Dedicate, AnswerGod, SetInnOpen,
        SetMilitia, CommissionWork, HaggleTribute, SetFolkLimit, // the council's duties
        SetHospital, AssignDoctor, AskRite, CancelRite,
        PlaceStatue, TurnStatue,
        MoveFurniture, CancelMove,
        CallToArms, AssignCourt, SetCourt, Ennoble, PromoteTitle, // seats that grow with the colony, courts, nobility
        MusterHall, SetDrawbridge, Dowse, ReadDowse, CancelDowse, // the draft window (G); drawbridges; dowsing rods
        PlaceDrawbridge, PlaceGate, SetGate, // drawbridges of a width and stuff; doors and gates up to 20 wide and tall
        BarDoor, SetPump, WorkConsole, SetOperator, // barred doors, pumps stopped, consoles of gears and their operators
        AssignHome, LabelMachine, PlacePump, // homes given to someone; machines named; pump stacks
        PlacePipeRun, // a run of pipe in one go
        DevRods, // dev mode: the grade of the colony's dowsing rods
    }

    private static void Copy(BinaryWriter w, BuildCopy c)
    {
        w.Write(c.Width); w.Write(c.Depth); w.Write(c.Height);
        w.Write(c.Edges.Count);
        foreach (var e in c.Edges) { w.Write(e.X); w.Write(e.Y); w.Write(e.Z); w.Write((byte)e.Side); w.Write((byte)e.Piece); w.Write(e.Material); }
        w.Write(c.Cells.Count);
        foreach (var e in c.Cells) { w.Write(e.X); w.Write(e.Y); w.Write(e.Z); w.Write((byte)e.Kind); w.Write(e.Material); }
        w.Write(c.Rooms.Count);
        foreach (var r in c.Rooms)
        {
            w.Write(r.RoomTypeId);
            w.Write(r.Cells.Count);
            foreach (var (x, y, z) in r.Cells) { w.Write(x); w.Write(y); w.Write(z); }
            w.Write(r.Parts.Count);
            foreach (var p in r.Parts)
            {
                w.Write(p.PartId); w.Write(p.X); w.Write(p.Y); w.Write(p.Z); w.Write(p.Rotated); w.Write(p.Size);
                w.Write(p.Orders.Count);
                foreach (var o in p.Orders) { w.Write(o.Item); w.Write(o.Priority); w.Write(o.Limit); }
            }
        }
    }

    private static BuildCopy Copy(BinaryReader r)
    {
        int Count() => Math.Clamp(r.ReadInt32(), 0, Copies.MaxEntries);
        int width = r.ReadInt32(), depth = r.ReadInt32(), height = r.ReadInt32();
        var edges = new List<CopyEdge>();
        for (int i = Count(); i > 0; i--) edges.Add(new CopyEdge(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadByte(), (StructureKind)r.ReadByte(), r.ReadInt32()));
        var cells = new List<CopyCell>();
        for (int i = Count(); i > 0; i--) cells.Add(new CopyCell(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), (CopyTile)r.ReadByte(), r.ReadInt32()));
        var rooms = new List<CopyRoom>();
        for (int i = Count(); i > 0; i--)
        {
            string type = r.ReadString();
            var roomCells = new List<(int, int, int)>();
            for (int k = Count(); k > 0; k--) roomCells.Add((r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
            var parts = new List<CopyPart>();
            for (int k = Count(); k > 0; k--)
            {
                string id = r.ReadString();
                int x = r.ReadInt32(), y = r.ReadInt32(), z = r.ReadInt32();
                bool rotated = r.ReadBoolean();
                int size = r.ReadInt32();
                var orders = new List<CopyOrder>();
                for (int j = Count(); j > 0; j--) orders.Add(new CopyOrder(r.ReadString(), r.ReadInt32(), r.ReadInt32()));
                parts.Add(new CopyPart(id, x, y, z, rotated, size, orders));
            }
            rooms.Add(new CopyRoom(type, roomCells, parts));
        }
        return new BuildCopy(width, depth, height, edges, cells, rooms);
    }

    private static void Terms(BinaryWriter w, Trade.TradeTerms t)
    {
        w.Write(t.Lines.Count);
        foreach (var l in t.Lines) { w.Write(l.From); w.Write(l.Item); w.Write(l.Count); }
    }

    private static Trade.TradeTerms Terms(BinaryReader r)
    {
        int n = Math.Clamp(r.ReadInt32(), 0, 256);
        var lines = new Trade.TradeTerm[n];
        for (int i = 0; i < n; i++) lines[i] = new Trade.TradeTerm(r.ReadInt32(), r.ReadString(), r.ReadInt32());
        return new Trade.TradeTerms(lines);
    }

    public static byte[] EncodeLog(IEnumerable<LoggedCommand> log)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        var list = log.ToList();
        w.Write(list.Count);
        foreach (var (tick, c) in list)
        {
            w.Write(tick);
            Write(w, c);
        }
        w.Flush();
        return ms.ToArray();
    }

    public static List<LoggedCommand> DecodeLog(byte[] data)
    {
        using var r = new BinaryReader(new MemoryStream(data));
        int n = r.ReadInt32();
        var list = new List<LoggedCommand>(n);
        for (int i = 0; i < n; i++)
        {
            long tick = r.ReadInt64();
            list.Add(new LoggedCommand(tick, Read(r)));
        }
        return list;
    }

    public static byte[] Encode(Command c)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        Write(w, c);
        w.Flush();
        return ms.ToArray();
    }

    public static Command Decode(ReadOnlySpan<byte> data) => Read(new BinaryReader(new MemoryStream(data.ToArray())));

    private static void P(BinaryWriter w, TilePos p) { w.Write(p.X); w.Write(p.Y); w.Write(p.Z); }
    private static TilePos P(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());

    public static void Write(BinaryWriter w, Command c)
    {
        void Head(Tag t) { w.Write((byte)t); w.Write(c.Player); }
        switch (c)
        {
            case DesignateBox x: Head(Tag.DesignateBox); P(w, x.A); P(w, x.B); w.Write((byte)x.Kind); break;
            case DesignateStairs x: Head(Tag.DesignateStairs); P(w, x.A); P(w, x.B); break;
            case DesignatePlants x:
                Head(x.At is null ? Tag.DesignatePlants : Tag.DesignatePlantsAt); w.Write((byte)x.Kind); w.Write(x.X0); w.Write(x.Y0); w.Write(x.X1); w.Write(x.Y1);
                if (x.At is { } da) P(w, da);
                break;
            case CancelPlants x:
                Head(x.At is null ? Tag.CancelPlants : Tag.CancelPlantsAt); w.Write((byte)x.Kind); w.Write(x.X0); w.Write(x.Y0); w.Write(x.X1); w.Write(x.Y1);
                if (x.At is { } ca) P(w, ca);
                break;
            case CancelOrders x: Head(Tag.CancelOrders); P(w, x.A); P(w, x.B); break;
            case AddStockpile x: Head(Tag.AddStockpile); P(w, x.A); P(w, x.B); break;
            case AddFarm x: Head(Tag.AddFarm); w.Write((int)x.Crop); P(w, x.A); P(w, x.B); break;
            case PlaceWalls x: Head(Tag.PlaceWalls); P(w, x.A); P(w, x.B); break;
            case CancelWalls x: Head(Tag.CancelWalls); P(w, x.A); P(w, x.B); break;
            case DebugCompleteAll: Head(Tag.DebugCompleteAll); break;
            case PaintRoom x: Head(Tag.PaintRoom); w.Write(x.RoomTypeId); P(w, x.A); P(w, x.B); break;
            case EraseRoom x: Head(Tag.EraseRoom); P(w, x.A); P(w, x.B); break;
            case PlacePart x: Head(Tag.PlacePart); w.Write(x.PartId); P(w, x.Origin); w.Write(x.Rotated); w.Write(x.Size); break;
            case RemoveParts x: Head(Tag.RemoveParts); P(w, x.A); P(w, x.B); break;
            case CycleRecipe x: Head(Tag.CycleRecipe); P(w, x.Cell); w.Write(x.Back); break;
            case PlaceStructure x: Head(Tag.PlaceStructure); w.Write((byte)x.Kind); P(w, x.Cell); w.Write(x.Facing); break;
            case RemoveStructures x: Head(Tag.RemoveStructures); P(w, x.A); P(w, x.B); break;
            case PlaceEdge x: Head(Tag.PlaceEdge); w.Write((byte)x.Piece); P(w, x.Cell); w.Write(x.Side); w.Write(x.Material); break;
            case RemoveEdge x: Head(Tag.RemoveEdge); P(w, x.Cell); w.Write(x.Side); break;
            case EdgeLine x: Head(Tag.EdgeLine); w.Write((byte)x.Piece); P(w, x.Start); w.Write(x.Side); w.Write(x.To); w.Write(x.Material); w.Write(x.Remove); break;
            case PlaceOutline x: Head(Tag.PlaceOutline); P(w, x.A); P(w, x.B); w.Write(x.Material); break;
            case PlaceHouse x: Head(Tag.PlaceHouse); P(w, x.A); P(w, x.B); w.Write(x.Storeys); w.Write(x.Wall); w.Write(x.Floor); w.Write(x.Roof); w.Write(x.Windows); break;
            case AddStorey x: Head(Tag.AddStorey); P(w, x.A); P(w, x.B); w.Write(x.Wall); w.Write(x.Floor); w.Write(x.Roof); w.Write(x.Windows); w.Write(x.Dormers); break;
            case SetDormers x: Head(Tag.SetDormers); P(w, x.A); P(w, x.B); w.Write(x.On); break;
            case SetOrderPriority x: Head(Tag.SetOrderPriority); P(w, x.A); P(w, x.B); w.Write((byte)x.Priority); break;
            case SetDevMode x: Head(Tag.SetDevMode); w.Write(x.On); w.Write(x.InstantOrders); break;
            case DevSpawn x: Head(Tag.DevSpawn); P(w, x.At); w.Write(x.ItemId); w.Write(x.Count); break;
            case ConfigureStockpile x: Head(Tag.ConfigureStockpile); w.Write(x.Stockpile); w.Write((byte)x.Option); w.Write(x.Value); w.Write(x.Arg); w.Write(x.Text); break;
            case ClaimColony x: Head(Tag.ClaimColony); w.Write(x.Colony); w.Write(x.Name); w.Write(x.KeyHash); break;
            case PlaceConveyor x: Head(Tag.PlaceConveyor); P(w, x.Start); w.Write(x.Route); w.Write((byte)x.FromKind); P(w, x.FromCell); w.Write((byte)x.ToKind); P(w, x.ToCell); break;
            case RemoveConveyor x: Head(Tag.RemoveConveyor); P(w, x.Cell); break;
            case FilterConveyor x: Head(Tag.FilterConveyor); P(w, x.Cell); w.Write(x.ItemId); w.Write(x.Mode); break;
            case CharterGuild x: Head(Tag.CharterGuild); P(w, x.Cell); w.Write(x.On); break;
            case FolkField x: Head(Tag.FolkField); P(w, x.Cell); w.Write(x.On); break;
            case RemoveZones x: Head(Tag.RemoveZones); P(w, x.A); P(w, x.B); w.Write(x.Stockpiles); w.Write(x.Farms); break;
            case SetPorters x: Head(Tag.SetPorters); P(w, x.Cell); w.Write(x.Count); break;
            case RaiseMonument x: Head(Tag.RaiseMonument); P(w, x.Cell); break;
            case NameMonument x: Head(Tag.NameMonument); P(w, x.Cell); w.Write(x.Name ?? ""); break;
            case BuyPerk x: Head(Tag.BuyPerk); P(w, x.Cell); w.Write(x.Perk); break;
            case HoldFestival x: Head(Tag.HoldFestival); P(w, x.Cell); break;
            case AppointKeeper x: Head(Tag.AppointKeeper); P(w, x.Cell); w.Write(x.Colonist); break;
            case MakeGreatWork x: Head(Tag.MakeGreatWork); P(w, x.Cell); break;
            case ChooseRace x: Head(Tag.ChooseRace); w.Write(x.Race); break;
            case ClearWalls x: Head(Tag.ClearWalls); P(w, x.A); P(w, x.B); break;
            case Covers x: Head(Tag.Covers); w.Write((byte)x.Kind); P(w, x.A); P(w, x.B); w.Write(x.Material); w.Write(x.Remove); break;
            case SetWorkPriority x: Head(Tag.SetWorkPriority); w.Write(x.ColonistId); w.Write((byte)x.Work); w.Write(x.Priority); break;
            case SetHomePolicy x: Head(Tag.SetHomePolicy); P(w, x.Cell); w.Write(x.Policy); break;
            case SetPolicyTier x: Head(Tag.SetPolicyTier); w.Write(x.Policy); w.Write(x.Slot); w.Write(x.Tier); break;
            case SetPolicyPerResident x: Head(Tag.SetPolicyPerResident); w.Write(x.Policy); w.Write(x.Slot); w.Write(x.PerResident); break;
            case SetPolicyShared x: Head(Tag.SetPolicyShared); w.Write(x.Policy); w.Write(x.Shared); break;
            case AddPolicy: Head(Tag.AddPolicy); break;
            case SettleGame: Head(Tag.SettleGame); break;
            case SetDrafted x: Head(Tag.SetDrafted); w.Write(x.ColonistId); w.Write(x.On); break;
            case SquadMove x: Head(Tag.SquadMove); P(w, x.Target); break;
            case HuntAnimal x: Head(Tag.HuntAnimal); w.Write(x.AnimalId); break;
            case SendScouts x: Head(Tag.SendScouts); w.Write(x.Size); break;
            case RecallScouts x: Head(Tag.RecallScouts); w.Write(x.Party); break;
            case PlaceRacks x: Head(Tag.PlaceRacks); P(w, x.A); P(w, x.B); w.Write(x.Facing); break;
            case Demolish x: Head(Tag.Demolish); P(w, x.A); P(w, x.B); break;
            case AddTradeDepot x: Head(Tag.AddTradeDepot); P(w, x.A); P(w, x.B); break;
            case ProposeTrade x: Head(Tag.ProposeTrade); w.Write(x.To); Terms(w, x.Terms); break;
            case CounterTrade x: Head(Tag.CounterTrade); w.Write(x.Deal); Terms(w, x.Terms); break;
            case AcceptTrade x: Head(Tag.AcceptTrade); w.Write(x.Deal); break;
            case OfferToSite x: Head(Tag.OfferToSite); w.Write(x.Site); Terms(w, x.Terms); break;
            case Parley x: Head(Tag.Parley); w.Write(x.Civ); w.Write((byte)x.Act); break;
            case SetLevy x: Head(Tag.SetLevy); P(w, x.Cell); w.Write(x.Count); break;
            case CallLevy x: Head(Tag.CallLevy); w.Write(x.On); break;
            case MusterHall x: Head(Tag.MusterHall); P(w, x.Cell); w.Write(x.Levy); w.Write(x.Squad); break;
            case SetDrawbridge x: Head(Tag.SetDrawbridge); P(w, x.Cell); w.Write(x.Raised); break;
            case Dowse x: Head(Tag.Dowse); P(w, x.Cell); break;
            case ReadDowse x: Head(Tag.ReadDowse); w.Write(x.Id); w.Write(x.Score); break;
            case CancelDowse x: Head(Tag.CancelDowse); w.Write(x.Id); break;
            case DevRods x: Head(Tag.DevRods); w.Write(x.Grade); break;
            case PlaceDrawbridge x: Head(Tag.PlaceDrawbridge); P(w, x.Cell); w.Write(x.Facing); w.Write(x.Width); w.Write(x.Material); w.Write(x.Retracts); break;
            case BarDoor x: Head(Tag.BarDoor); P(w, x.Cell); w.Write(x.Side); w.Write(x.Barred); break;
            case SetPump x: Head(Tag.SetPump); P(w, x.Cell); w.Write(x.On); break;
            case WorkConsole x: Head(Tag.WorkConsole); P(w, x.Console); w.Write((byte)x.Kind); P(w, x.Cell); w.Write(x.Side); w.Write(x.Action); break;
            case SetOperator x: Head(Tag.SetOperator); P(w, x.Console); w.Write(x.On); break;
            case AssignHome x: Head(Tag.AssignHome); P(w, x.Cell); w.Write(x.Colonist); break;
            case LabelMachine x: Head(Tag.LabelMachine); w.Write((byte)x.Kind); P(w, x.Cell); w.Write(x.Side); w.Write(x.Text); break;
            case PlacePump x: Head(Tag.PlacePump); P(w, x.Cell); w.Write(x.Facing); w.Write(x.Levels); break;
            case PlacePipeRun x: Head(Tag.PlacePipeRun); P(w, x.A); P(w, x.B); break;
            case PlaceGate x: Head(Tag.PlaceGate); P(w, x.Cell); w.Write(x.Side); w.Write(x.Width); w.Write(x.Height); w.Write(x.Material); break;
            case SetGate x: Head(Tag.SetGate); P(w, x.Cell); w.Write(x.Shut); break;
            case SetWarAim x: Head(Tag.SetWarAim); w.Write(x.Civ); w.Write(x.Raze); break;
            case SetCaptive x: Head(Tag.SetCaptive); w.Write(x.ColonistId); w.Write((byte)x.Order); break;
            case Ransom x: Head(Tag.Ransom); w.Write(x.HeldId); break;
            case AnswerEnvoy x: Head(Tag.AnswerEnvoy); w.Write(x.Envoy); w.Write(x.Accept); break;
            case RejectTrade x: Head(Tag.RejectTrade); w.Write(x.Deal); break;
            case SetMachineLimit x: Head(Tag.SetMachineLimit); P(w, x.Cell); w.Write(x.Limit); break;
            case SetMachineRecipe x: Head(Tag.SetMachineRecipe); P(w, x.Cell); w.Write(x.Item); w.Write(x.Alike); break;
            case SetRecipeOrder x: Head(Tag.SetRecipeOrder); P(w, x.Cell); w.Write(x.Item); w.Write(x.On); w.Write(x.Alike); break;
            case SetRecipePriority x: Head(Tag.SetRecipePriority); P(w, x.Cell); w.Write(x.Item); w.Write(x.Priority); w.Write(x.Alike); break;
            case SetOrderLimit x: Head(Tag.SetOrderLimit); P(w, x.Cell); w.Write(x.Item); w.Write(x.Limit); break;
            case SetCrates x: Head(Tag.SetCrates); P(w, x.Cell); w.Write(x.Hand); break;
            case SetFarmCrop x: Head(Tag.SetFarmCrop); P(w, x.Cell); w.Write(x.Crop); break;
            case NameEra x: Head(Tag.NameEra); w.Write(x.Name ?? ""); w.Write(x.Begin); break;
            case SetBanner x: Head(Tag.SetBanner); x.Banner.Write(w); break;
            case AdoptWay x: Head(Tag.AdoptWay); w.Write(x.Axis); w.Write(x.Side); break;
            case Appoint x: Head(Tag.Appoint); w.Write(x.Seat); w.Write(x.Colonist); break;
            case Dedicate x: Head(Tag.Dedicate); P(w, x.Cell); w.Write(x.God); break;
            case AnswerGod x: Head(Tag.AnswerGod); P(w, x.Cell); w.Write(x.Give); break;
            case SetInnOpen x: Head(Tag.SetInnOpen); P(w, x.Cell); w.Write(x.Open); break;
            case SetHospital x: Head(Tag.SetHospital); P(w, x.Cell); w.Write(x.Beds); w.Write(x.Tier); w.Write(x.Medicine); break;
            case AssignDoctor x: Head(Tag.AssignDoctor); P(w, x.Cell); w.Write(x.Colonist); w.Write(x.On); break;
            case AskRite x: Head(Tag.AskRite); w.Write(x.Relic); w.Write(x.Colonist); P(w, x.Cell); break;
            case CancelRite x: Head(Tag.CancelRite); w.Write(x.Relic); break;
            case PlaceStatue x: Head(Tag.PlaceStatue); P(w, x.Cell); w.Write(x.Material); w.Write((byte)x.Size); w.Write((byte)x.Facing); w.Write(x.Order.Random); w.Write((byte)x.Order.Subject); w.Write(x.Order.Ref); w.Write((sbyte)x.Gem); w.Write((byte)x.GemSetting); break;
            case TurnStatue x: Head(Tag.TurnStatue); P(w, x.Cell); w.Write((sbyte)x.By); break;
            case MoveFurniture x: Head(Tag.MoveFurniture); P(w, x.From); P(w, x.To); w.Write((byte)x.Facing); break;
            case CallToArms x: Head(Tag.CallToArms); w.Write(x.On); break;
            case AssignCourt x: Head(Tag.AssignCourt); P(w, x.Cell); w.Write(x.Kind); w.Write(x.Index); break;
            case SetCourt x: Head(Tag.SetCourt); P(w, x.Cell); w.Write(x.Tier); w.Write(x.Treasure); break;
            case Ennoble x: Head(Tag.Ennoble); w.Write(x.Title); w.Write(x.Colonist); break;
            case PromoteTitle x: Head(Tag.PromoteTitle); w.Write(x.Title); break;
            case CancelMove x: Head(Tag.CancelMove); P(w, x.Cell); break;
            case SetHarvestLimit x: Head(Tag.SetHarvestLimit); w.Write(x.Crop); w.Write(x.Limit); break;
            case CommissionRelic x: Head(Tag.CommissionRelic); P(w, x.Cell); break;
            case KeepRelic x: Head(Tag.KeepRelic); w.Write(x.Relic); P(w, x.Cell); break;
            case HandRelic x: Head(Tag.HandRelic); w.Write(x.Relic); w.Write(x.Colonist); break;
            case GiveRelic x: Head(Tag.GiveRelic); w.Write(x.Relic); w.Write(x.Civ); break;
            case SetMilitia x: Head(Tag.SetMilitia); w.Write(x.Colonist); w.Write(x.On); break;
            case CommissionWork x: Head(Tag.CommissionWork); w.Write(x.Entry); break;
            case HaggleTribute x: Head(Tag.HaggleTribute); w.Write(x.Envoy); break;
            case SetFolkLimit x: Head(Tag.SetFolkLimit); w.Write(x.Limit); break;
            case PlaceCopy x: Head(Tag.PlaceCopy); Copy(w, x.Copy); P(w, x.Origin); w.Write(x.Turns); break;
            default: throw new NotSupportedException($"No codec for {c.GetType().Name}");
        }
    }

    public static Command Read(BinaryReader r)
    {
        var tag = (Tag)r.ReadByte();
        int player = r.ReadInt32();
        Command c = tag switch
        {
            Tag.DesignateBox => new DesignateBox(P(r), P(r), (DesignationKind)r.ReadByte()),
            Tag.DesignateStairs => new DesignateStairs(P(r), P(r)),
            Tag.DesignatePlants => new DesignatePlants((DesignationKind)r.ReadByte(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()),
            Tag.CancelPlants => new CancelPlants((DesignationKind)r.ReadByte(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()),
            Tag.DesignatePlantsAt => new DesignatePlants((DesignationKind)r.ReadByte(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), P(r)),
            Tag.CancelPlantsAt => new CancelPlants((DesignationKind)r.ReadByte(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), P(r)),
            Tag.CancelOrders => new CancelOrders(P(r), P(r)),
            Tag.AddStockpile => new AddStockpile(P(r), P(r)),
            Tag.AddFarm => new AddFarm((PlantKind)r.ReadInt32(), P(r), P(r)),
            Tag.PlaceWalls => new PlaceWalls(P(r), P(r)),
            Tag.CancelWalls => new CancelWalls(P(r), P(r)),
            Tag.DebugCompleteAll => new DebugCompleteAll(),
            Tag.PaintRoom => new PaintRoom(r.ReadString(), P(r), P(r)),
            Tag.EraseRoom => new EraseRoom(P(r), P(r)),
            Tag.PlacePart => new PlacePart(r.ReadString(), P(r), r.ReadBoolean(), r.ReadInt32()),
            Tag.RemoveParts => new RemoveParts(P(r), P(r)),
            Tag.CycleRecipe => new CycleRecipe(P(r), r.ReadBoolean()),
            Tag.PlaceStructure => new PlaceStructure((StructureKind)r.ReadByte(), P(r), r.ReadInt32()),
            Tag.RemoveStructures => new RemoveStructures(P(r), P(r)),
            Tag.PlaceEdge => new PlaceEdge((StructureKind)r.ReadByte(), P(r), r.ReadInt32(), r.ReadInt32()),
            Tag.RemoveEdge => new RemoveEdge(P(r), r.ReadInt32()),
            Tag.EdgeLine => new EdgeLine((StructureKind)r.ReadByte(), P(r), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadBoolean()),
            Tag.PlaceOutline => new PlaceOutline(P(r), P(r), r.ReadInt32()),
            Tag.PlaceHouse => new PlaceHouse(P(r), P(r), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()),
            Tag.AddStorey => new AddStorey(P(r), P(r), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()),
            Tag.SetDormers => new SetDormers(P(r), P(r), r.ReadBoolean()),
            Tag.SetOrderPriority => new SetOrderPriority(P(r), P(r), r.ReadByte()),
            Tag.SetDevMode => new SetDevMode(r.ReadBoolean(), r.ReadBoolean()),
            Tag.DevSpawn => new DevSpawn(P(r), r.ReadString(), r.ReadInt32()),
            Tag.ConfigureStockpile => new ConfigureStockpile(r.ReadInt32(), (Items.StockpileOption)r.ReadByte(), r.ReadInt32(), r.ReadInt32(), r.ReadString()),
            Tag.ClaimColony => new ClaimColony(r.ReadInt32(), r.ReadString(), r.ReadString()),
            Tag.PlaceConveyor => new PlaceConveyor(P(r), r.ReadString(), (Transport.PortKind)r.ReadByte(), P(r), (Transport.PortKind)r.ReadByte(), P(r)),
            Tag.RemoveConveyor => new RemoveConveyor(P(r)),
            Tag.FilterConveyor => new FilterConveyor(P(r), r.ReadString(), r.ReadInt32()),
            Tag.CharterGuild => new CharterGuild(P(r), r.ReadBoolean()),
            Tag.FolkField => new FolkField(P(r), r.ReadBoolean()),
            Tag.RemoveZones => new RemoveZones(P(r), P(r), r.ReadBoolean(), r.ReadBoolean()),
            Tag.SetPorters => new SetPorters(P(r), r.ReadInt32()),
            Tag.RaiseMonument => new RaiseMonument(P(r)),
            Tag.NameMonument => new NameMonument(P(r), r.ReadString()),
            Tag.BuyPerk => new BuyPerk(P(r), r.ReadInt32()),
            Tag.HoldFestival => new HoldFestival(P(r)),
            Tag.AppointKeeper => new AppointKeeper(P(r), r.ReadInt32()),
            Tag.MakeGreatWork => new MakeGreatWork(P(r)),
            Tag.ChooseRace => new ChooseRace(r.ReadInt32()),
            Tag.ClearWalls => new ClearWalls(P(r), P(r)),
            Tag.Covers => new Covers((StructureKind)r.ReadByte(), P(r), P(r), r.ReadInt32(), r.ReadBoolean()),
            Tag.SetWorkPriority => new SetWorkPriority(r.ReadInt32(), (Work)r.ReadByte(), r.ReadInt32()),
            Tag.SetHomePolicy => new SetHomePolicy(P(r), r.ReadInt32()),
            Tag.SetPolicyTier => new SetPolicyTier(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()),
            Tag.SetPolicyPerResident => new SetPolicyPerResident(r.ReadInt32(), r.ReadInt32(), r.ReadSingle()),
            Tag.SetPolicyShared => new SetPolicyShared(r.ReadInt32(), r.ReadBoolean()),
            Tag.AddPolicy => new AddPolicy(),
            Tag.SettleGame => new SettleGame(),
            Tag.SetDrafted => new SetDrafted(r.ReadInt32(), r.ReadBoolean()),
            Tag.SquadMove => new SquadMove(P(r)),
            Tag.HuntAnimal => new HuntAnimal(r.ReadInt32()),
            Tag.SendScouts => new SendScouts(r.ReadInt32()),
            Tag.RecallScouts => new RecallScouts(r.ReadInt32()),
            Tag.PlaceRacks => new PlaceRacks(P(r), P(r), r.ReadInt32()),
            Tag.Demolish => new Demolish(P(r), P(r)),
            Tag.AddTradeDepot => new AddTradeDepot(P(r), P(r)),
            Tag.ProposeTrade => new ProposeTrade(r.ReadInt32(), Terms(r)),
            Tag.CounterTrade => new CounterTrade(r.ReadInt32(), Terms(r)),
            Tag.AcceptTrade => new AcceptTrade(r.ReadInt32()),
            Tag.OfferToSite => new OfferToSite(r.ReadInt32(), Terms(r)),
            Tag.Parley => new Parley(r.ReadInt32(), (Civs.DiploAct)r.ReadByte()),
            Tag.SetLevy => new SetLevy(P(r), r.ReadInt32()),
            Tag.CallLevy => new CallLevy(r.ReadBoolean()),
            Tag.MusterHall => new MusterHall(P(r), r.ReadInt32(), r.ReadBoolean()),
            Tag.SetDrawbridge => new SetDrawbridge(P(r), r.ReadBoolean()),
            Tag.Dowse => new Dowse(P(r)),
            Tag.ReadDowse => new ReadDowse(r.ReadInt32(), r.ReadInt32()),
            Tag.CancelDowse => new CancelDowse(r.ReadInt32()),
            Tag.DevRods => new DevRods(r.ReadInt32()),
            Tag.PlaceDrawbridge => new PlaceDrawbridge(P(r), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadBoolean()),
            Tag.BarDoor => new BarDoor(P(r), r.ReadInt32(), r.ReadBoolean()),
            Tag.SetPump => new SetPump(P(r), r.ReadBoolean()),
            Tag.WorkConsole => new WorkConsole(P(r), (Orders.LinkKind)r.ReadByte(), P(r), r.ReadInt32(), r.ReadInt32()),
            Tag.SetOperator => new SetOperator(P(r), r.ReadBoolean()),
            Tag.AssignHome => new AssignHome(P(r), r.ReadInt32()),
            Tag.LabelMachine => new LabelMachine((Orders.LinkKind)r.ReadByte(), P(r), r.ReadInt32(), r.ReadString()),
            Tag.PlacePump => new PlacePump(P(r), r.ReadInt32(), r.ReadInt32()),
            Tag.PlacePipeRun => new PlacePipeRun(P(r), P(r)),
            Tag.PlaceGate => new PlaceGate(P(r), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()),
            Tag.SetGate => new SetGate(P(r), r.ReadBoolean()),
            Tag.SetWarAim => new SetWarAim(r.ReadInt32(), r.ReadBoolean()),
            Tag.SetCaptive => new SetCaptive(r.ReadInt32(), (Agents.CaptiveOrder)r.ReadByte()),
            Tag.Ransom => new Ransom(r.ReadInt32()),
            Tag.AnswerEnvoy => new AnswerEnvoy(r.ReadInt32(), r.ReadBoolean()),
            Tag.RejectTrade => new RejectTrade(r.ReadInt32()),
            Tag.SetMachineLimit => new SetMachineLimit(P(r), r.ReadInt32()),
            Tag.SetMachineRecipe => new SetMachineRecipe(P(r), r.ReadString(), r.ReadBoolean()),
            Tag.SetRecipeOrder => new SetRecipeOrder(P(r), r.ReadString(), r.ReadBoolean(), r.ReadBoolean()),
            Tag.SetRecipePriority => new SetRecipePriority(P(r), r.ReadString(), r.ReadInt32(), r.ReadBoolean()),
            Tag.SetOrderLimit => new SetOrderLimit(P(r), r.ReadString(), r.ReadInt32()),
            Tag.SetCrates => new SetCrates(P(r), r.ReadBoolean()),
            Tag.SetFarmCrop => new SetFarmCrop(P(r), r.ReadInt32()),
            Tag.NameEra => new NameEra(r.ReadString(), r.ReadBoolean()),
            Tag.SetBanner => new SetBanner(Lore.Banner.Read(r)),
            Tag.AdoptWay => new AdoptWay(r.ReadByte(), r.ReadByte()),
            Tag.Appoint => new Appoint(r.ReadByte(), r.ReadInt32()),
            Tag.Dedicate => new Dedicate(P(r), r.ReadInt32()),
            Tag.AnswerGod => new AnswerGod(P(r), r.ReadBoolean()),
            Tag.SetInnOpen => new SetInnOpen(P(r), r.ReadBoolean()),
            Tag.SetHospital => new SetHospital(P(r), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()),
            Tag.AssignDoctor => new AssignDoctor(P(r), r.ReadInt32(), r.ReadBoolean()),
            Tag.AskRite => new AskRite(r.ReadInt32(), r.ReadInt32(), P(r)),
            Tag.CancelRite => new CancelRite(r.ReadInt32()),
            Tag.PlaceStatue => new PlaceStatue(P(r), r.ReadInt32(), (Lore.StatueSize)r.ReadByte(), r.ReadByte(), new Lore.StatueOrder(r.ReadBoolean(), (Lore.StatueSubject)r.ReadByte(), r.ReadInt32()), r.ReadSByte(), r.ReadByte()),
            Tag.TurnStatue => new TurnStatue(P(r), r.ReadSByte()),
            Tag.MoveFurniture => new MoveFurniture(P(r), P(r), r.ReadByte()),
            Tag.CallToArms => new CallToArms(r.ReadBoolean()),
            Tag.AssignCourt => new AssignCourt(P(r), r.ReadByte(), r.ReadInt32()),
            Tag.SetCourt => new SetCourt(P(r), r.ReadInt32(), r.ReadInt32()),
            Tag.Ennoble => new Ennoble(r.ReadInt32(), r.ReadInt32()),
            Tag.PromoteTitle => new PromoteTitle(r.ReadInt32()),
            Tag.CancelMove => new CancelMove(P(r)),
            Tag.SetHarvestLimit => new SetHarvestLimit(r.ReadInt32(), r.ReadInt32()),
            Tag.CommissionRelic => new CommissionRelic(P(r)),
            Tag.KeepRelic => new KeepRelic(r.ReadInt32(), P(r)),
            Tag.HandRelic => new HandRelic(r.ReadInt32(), r.ReadInt32()),
            Tag.GiveRelic => new GiveRelic(r.ReadInt32(), r.ReadInt32()),
            Tag.SetMilitia => new SetMilitia(r.ReadInt32(), r.ReadBoolean()),
            Tag.CommissionWork => new CommissionWork(r.ReadInt32()),
            Tag.HaggleTribute => new HaggleTribute(r.ReadInt32()),
            Tag.SetFolkLimit => new SetFolkLimit(r.ReadInt32()),
            Tag.PlaceCopy => new PlaceCopy(Copy(r), P(r), r.ReadInt32()),
            _ => throw new InvalidDataException($"Unknown command tag {tag}"),
        };
        return c with { Player = player };
    }
}
