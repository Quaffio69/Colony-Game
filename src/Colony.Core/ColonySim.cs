using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Nature;
using Colony.Core.Navigation;
using Colony.Core.Orders;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core;

/// <summary>
/// Root of the simulation state. The presentation layer holds one of these, sends it commands, and calls
/// <see cref="Step"/> at a fixed rate of <see cref="TicksPerSecond"/>. Same seed + same commands at the
/// same ticks gives the same outcome.
/// </summary>
public sealed partial class ColonySim
{
    public const int TicksPerSecond = 20;

    private readonly List<Colonist> _colonists = new();

    public VoxelWorld World { get; }
    public Designations Designations { get; }
    public Connectivity Connectivity { get; }
    public JobBoard JobBoard { get; } = new();
    public IReadOnlyList<Colonist> Colonists => _colonists;
    public long Tick { get; private set; }

    /// <summary>The machines among the colonists (excavators, power wagons), in colonist order; rebuilt when the roster changes.</summary>
    public IReadOnlyList<Colonist> Machines
    {
        get
        {
            if (_machinesRoster == _roster) return _machines;
            _machines.Clear();
            foreach (var c in _colonists)
                if (c.IsMachine) _machines.Add(c);
            _machinesRoster = _roster;
            return _machines;
        }
    }
    private readonly List<Colonist> _machines = new();
    private int _roster, _machinesRoster = -1;
    /// <summary>Bumps whenever someone joins or leaves the map (caches keyed on who is here follow it).</summary>
    internal int Roster => _roster;

    /// <summary>
    /// Pathfinding nodes colonists may expand per tick before further searches wait for the next tick.
    /// Deterministic (counts nodes, not time), so it never changes outcomes between runs.
    /// </summary>
    public const int PathNodeBudgetPerTick = 6_000;

    private long _tickNodeStart;

    internal bool PathBudgetExhausted => Pathfinder.NodesExpanded - _tickNodeStart >= PathNodeBudgetPerTick;

    /// <summary>Path searches run by colonists so far (diagnostics and tests).</summary>
    public long PathSearches { get; internal set; }

    /// <summary>
    /// Idle colonists who look again because something changed (an item moved, a zone was drawn) take turns: about this
    /// many a tick. One who just finished a task looks at once. In a busy colony something changes every tick, and every
    /// idle colonist re-searching every tick was most of a 2500-colonist tick (each search scans piles, crates and jobs).
    /// </summary>
    public const int IdleSearchesPerTick = 32;

    /// <summary>This tick's turn length for idle re-searches (see <see cref="IdleSearchesPerTick"/>); 1 in small colonies.</summary>
    internal int SearchStride { get; private set; } = 1;

    /// <summary>Work searches run by colonists so far (diagnostics).</summary>
    public long WorkSearches { get; internal set; }

    private readonly CaveIns _caveIns;
    private readonly List<CaveIn> _recentCaveIns = new();
    private const int RecentCaveInsKept = 16;

    /// <summary>The most recent cave-ins, oldest first (for notifications).</summary>
    public IReadOnlyList<CaveIn> RecentCaveIns => _recentCaveIns;
    public int CaveInCount { get; private set; }

    /// <summary>Trees and surface plants.</summary>
    public Flora Flora
    {
        get => _flora;
        private set
        {
            _flora = value;
            Designations.Flora = value;
        }
    }
    private Flora _flora = null!;

    /// <summary>Item piles lying in the world (stored or loose).</summary>
    public ItemPiles Items { get; }
    public Stockpiles Stockpiles { get; }
    /// <summary>Products made by factories so far (stats).</summary>
    public long ItemsProduced { get; internal set; }

    /// <summary>Factory rooms and their parts.</summary>
    public Rooms Rooms { get; }

    /// <summary>Farm plots (grain, herbs, glowcaps).</summary>
    public Farms Farms { get; }

    /// <summary>Water in the world (rivers, lakes, floods): a compressible cellular fluid.</summary>
    public Fluids.Water Water { get; }
    /// <summary>Mist off the waterfalls (drawn by the game; lifts the mood of colonists in it).</summary>
    public Fluids.Mist Mist { get; }
    /// <summary>Water wheels, pumps and power.</summary>
    public Fluids.Waterworks Waterworks { get; } = new();
    /// <summary>Conveyor belts and the goods riding them.</summary>
    public Transport.Conveyors Conveyors { get; }
    /// <summary>Walls, wheels and pumps waiting to be built.</summary>
    public Constructions Constructions { get; }
    /// <summary>Grass growing back over dug-out dirt.</summary>
    public Regrowth Regrowth { get; } = new();
    public Reforestation Reforestation { get; } = new();

    /// <summary>Whether a scaffold lies anywhere (a running count, so colonists don't scan the piles for one).</summary>
    internal bool AnyScaffold => Items.UnitsOf(Colonist.ScaffoldItem) > 0;
    /// <summary>The computer-run civilizations: peoples of many sites that grow by their own rules (none unless the world was made with some).</summary>
    public Civs.Civilizations Civs { get; } = new();
    /// <summary>Every relic in the world: named items made at monuments, borne, enshrined, kept or lying about (docs/design/relics.md).</summary>
    public Relics.Relics Relics { get; } = new();
    /// <summary>What each colony has seen of the land (the fog of war its player is shown; of the rules only scouting parties
    /// read it, to find where nobody has been).</summary>
    public Exploration Exploration { get; } = new();
    /// <summary>Levy parties sent to scout the land (docs/design/combat.md, Scouting).</summary>
    public Scouting Scouting { get; } = new();
    /// <summary>The colonies' books of history (docs/design/culture.md, The Chronicle).</summary>
    public Lore.Chronicle Chronicle { get; } = new();
    /// <summary>Tomes, paintings and songs of the colonies' chronicles, and the scholars their libraries draw (docs/design/culture.md, The library).</summary>
    public Lore.Works Works { get; } = new();
    public Lore.Epithets Epithets { get; } = new();
    /// <summary>The customs each colony keeps (docs/design/culture.md, Ways).</summary>
    public Lore.Ways Ways { get; } = new();
    /// <summary>Each colony's council: its seats and its councillors' petitions (docs/design/culture.md, The Council).</summary>
    public Lore.Council Council { get; } = new();
    /// <summary>The world's pantheon, each champion's faith, temples' dedications and the gods' favour (docs/design/culture.md, Faith).</summary>
    public Lore.Faith Faith { get; } = new();
    /// <summary>The mead halls as inns: performers' shows, revelry, open doors and the travellers they draw (docs/design/culture.md, The Inn).</summary>
    public Lore.Inn Inn { get; } = new();
    /// <summary>Hospitals: beds set up for the hurt, assigned doctors, medicine (docs/design/injuries.md, Hospitals).</summary>
    public Agents.Hospitals Hospitals { get; } = new();
    /// <summary>Mending rites: relics spent at an alchemy circle to make a colonist whole (docs/design/injuries.md).</summary>
    public Agents.Rites Rites { get; } = new();
    /// <summary>Statues carved in the world, and what planned ones were asked to show (docs/design/culture.md, Statues).</summary>
    public Lore.Statues Statues { get; } = new();
    /// <summary>Designs cut into stone blocks and rock faces (docs/design/culture.md, Engravings).</summary>
    public Lore.Engravings Engravings { get; }
    /// <summary>Statues and workshop stations being moved: taken down, carried whole and set up elsewhere (docs/design/people.md, Moving furniture).</summary>
    public Relocations Relocations { get; } = new();
    /// <summary>Courts: the rooms councillors and nobles hold court in, given to roles (docs/design/culture.md, Courts).</summary>
    public Lore.Courts Courts { get; } = new();
    public Orders.Drawbridges Drawbridges { get; } = new();
    /// <summary>Doors built with the door tool: one entity each, up to 20 cells wide and tall, shut and opened as one, battered by raiders (docs/design/world.md, Doors and gates).</summary>
    public Orders.Gates Gates { get; } = new();
    public Orders.Dowsings Dowsings { get; } = new();
    /// <summary>Consoles of gears working machinery from afar, and net traps (docs/design/world.md, Consoles; wildlife.md, Net traps).</summary>
    public Orders.Machinery Machinery { get; } = new();
    /// <summary>Nobility: titles in five tiers, a pyramid, each noble's court a sphere of gifts (docs/design/culture.md, Nobility).</summary>
    public Lore.Nobility Nobility { get; } = new();
    /// <summary>Where fighters stand round their foes (claims are the fighters' own fields).</summary>
    public Combat.Melee Melee { get; } = new();
    /// <summary>Deals between colonies (offers, counters, deliveries to trade depots).</summary>
    public Trade.Trades Trades { get; } = new();
    /// <summary>The land animals near the colonies (docs/design/wildlife.md): none in a hand-built world unless placed.</summary>
    public Wildlife Wildlife { get; } = new();
    /// <summary>Colonists who died (stats).</summary>
    public int Deaths { get; private set; }

    /// <summary>Water steps every this many ticks.</summary>
    public const int WaterInterval = 4;

    /// <summary>Water steps within this many tiles of a colonist (a square); beyond it freezes (see Water.SetInterest). The
    /// same on every peer; tests shrink it to see freezing on small maps (not saved: set it again after loading).</summary>
    public int WaterInterestRadius { get; set; } = 384;
    private readonly List<TilePos> _interest = new();

    /// <summary>
    /// Chunks as generated let go of their tiles away from everyone (see <see cref="VoxelWorld.Evict"/>): a slice of the map
    /// every <see cref="EvictInterval"/> ticks. Kept: the chunk columns within <see cref="EvictKeepColonist"/> chunks of a
    /// colonist and <see cref="EvictKeepSite"/> of a civilization's site (they live and build there: their ground stays
    /// in memory and they simulate as ever). Lossless, so it is no one's state: nothing is saved and peers may differ.
    /// </summary>
    public int EvictInterval { get; set; } = 32;
    public const int EvictKeepColonist = 4, EvictKeepSite = 6;
    private bool[]? _keepColumns;

    /// <summary>
    /// Lets go now of what nobody is near, which play would otherwise let go of over its first minutes: far water packs
    /// (<see cref="Fluids.Water.PackFarNow"/>) and far land is evicted. For a world just made or loaded, behind the
    /// loading screen and before the heap is compacted (a new 12288 world opened holding 13 GB). Lossless: changes no
    /// state. Only while nothing else reads or steps this sim.
    /// </summary>
    public void LetGoOfFar()
    {
        _interest.Clear();
        foreach (var c in _colonists) _interest.Add(c.Position);
        if (_interest.Count == 0) return;
        Water.SetInterest(_interest, WaterInterestRadius);
        Water.PackFarNow();
        EvictFar(all: true);
    }

    internal void EvictFar(bool all = false)
    {
        if (World.Regenerate == null) return;
        int cw = World.ChunksX, ch = World.ChunksY;
        var keep = _keepColumns ??= new bool[cw * ch];
        Array.Clear(keep);
        void Stamp(TilePos p, int r)
        {
            int px = p.X >> Chunk.Shift, py = p.Y >> Chunk.Shift;
            for (int y = Math.Max(0, py - r); y <= Math.Min(ch - 1, py + r); y++)
            for (int x = Math.Max(0, px - r); x <= Math.Min(cw - 1, px + r); x++) keep[y * cw + x] = true;
        }
        foreach (var c in _colonists) Stamp(c.Position, EvictKeepColonist);
        foreach (var civ in Civs.All)
            foreach (var site in civ.Sites) Stamp(site.Center, EvictKeepSite);
        int columns = all ? cw * ch : Math.Max(64, cw * ch / 32);
        World.Evict((x, y) => keep[y * cw + x], columns, all ? -1 : 64);
        Connectivity.PackFar((x, y) => keep[y * cw + x], columns); // (their labels: compressed, not let go)
    }
    /// <summary>Whole-world water steps run while the world loads, so rivers and lakes start at their flowing rest.</summary>
    public const int WaterSettleSteps = 400;


    public ColonySim(VoxelWorld world)
    {
        World = world;
        Designations = new Designations(world);
        Connectivity = new Connectivity(world);
        Flora = new Flora(world);
        Items = new ItemPiles(world);
        Engravings = new Lore.Engravings(world);
        Stockpiles = new Stockpiles(world);
        Rooms = new Rooms(world);
        Farms = new Farms(world);
        Water = new Fluids.Water(world);
        Mist = new Fluids.Mist(world);
        Conveyors = new Transport.Conveyors(world);
        Constructions = new Constructions(world)
        {
            IsOccupied = c => Waterworks.Occupied(c) || Machinery.Occupied(c) || Stockpiles.Racks.ContainsKey(c) || Conveyors.Contains(c) || Statues.Occupied(c) || Relocations.Reserved(c), IsStorage = c => Stockpiles.Contains(c),
            Keeps = (c, t) => Conveyors.IsHopper(c) && Conveyors.At(c) is { } at && at.Belt.CarriesItem(t),
            IsPipe = c => Waterworks.IsPipe(c),
            Waits = bp => Gates.Waits(World, bp),
            GateEdge = (cell, side, takeDown, faction) =>
            {
                if (Gates.At(cell, side) is not { } gate || faction != Owners.Any && gate.Faction != faction) return false;
                if (takeDown) Gates.Remove(this, gate);
                else Gates.Cancel(this, gate);
                return true;
            },
        };
        Waterworks.OtherDemand = f => Conveyors.PowerDemand(f);
        Waterworks.IsSolid = c => !World.InBounds(c) || TileInfo.IsSolid(World.Get(c));
        Waterworks.WorldRevision = () => World.Revision;
        Rooms.IsPartBlocked = c => Conveyors.Contains(c) || Hospitals.BedAt(c) is not null;
        Rooms.IsReserved = Relocations.Reserved;
        Rooms.Removing = p => Guilds.Removing(this, p);
        Items.CapacityAt = Stockpiles.CapacityAt;
        Stockpiles.RackLost = (c, rack) => Items.Drop(c, ItemType.Plank, Constructions.Cost(StructureKind.Rack, rack.Levels).Count);
        // A floor cell is storage, factory or farm: never two of them.
        Stockpiles.IsBlocked = c => Rooms.RoomAt(c) is not null || Farms.Contains(c) || Conveyors.Contains(c);
        Rooms.IsBlocked = c => Stockpiles.Contains(c) || Farms.Contains(c);
        Farms.IsBlocked = c => Stockpiles.Contains(c) || Rooms.RoomAt(c) is not null || Conveyors.Contains(c);
        Farms.Tended = f => (uint)f < (uint)Factions.Count && Factions[f].IsCiv;
        Farms.Blessing = (f, aquatic) => Faith.Growth(f, aquatic); // the harvest's and the sea's gods (hidden boons)
        Farms.Stock = (item, f) => Rooms.StockOf(this, item, f);
        Farms.FolkHands = f => (uint)f < (uint)Factions.Count && !Factions[f].IsCiv ? Factions[f].Guilds.Hands(this) : 0;
        Farms.Reap = Harvest;
        Designations.CanEngrave = Engravings.CanEngrave;
        Designations.CanSow = c => Farms.TryGet(c, out var crop) && !Flora.TryGet(c, out _) && PlantInfo.CanGrowAt(World, c, crop) && Farms.Suits(Water, c, crop)
            && (crop != PlantKind.Grove || Farms.IsGroveSpot(c));
        Farms.GroveTree = c => FloraGenerator.GroveTree(Terrain, World, c);
        _caveIns = new CaveIns(world);
        DevHooks.SimCreated?.Invoke(this);
    }

    /// <summary>Harvests the ripe plant at a cell (a gather order done, or folk reaping their field), leaving its yield there.</summary>
    private void Harvest(TilePos p)
    {
        if (Farms.TryGet(p, out var plot) && Flora.TryGet(p, out var standing) && PlantInfo.IsTree(standing.Kind))
        {
            // A tree on a plot (a tree farm's, or one left on a field), felled where it stands: its logs, and the plot is sown again.
            if (!Flora.TryGet(p, out var tree) || !PlantInfo.IsTree(tree.Kind) || !Flora.Remove(p, out _)) return;
            Items.Drop(p, ItemType.Log, LogYield(tree));
            Farms.Harvested(Farms.OwnerOf(p), plot, Designations);
            return;
        }
        if (!Flora.TryGet(p, out var plant) || !PlantInfo.IsGatherable(plant) || PlantInfo.Harvest(plant.Kind) is not { } crop) return;
        Items.Drop(p, crop, PlantInfo.HarvestYield(plant));
        // Crops are harvested whole (the plot is sown again); wild plants are cut back and regrow.
        if (PlantInfo.IsCrop(plant.Kind)) Flora.Remove(p, out _);
        else Flora.Update(plant with { Growth = PlantInfo.GatheredGrowth });
        if (Farms.TryGet(p, out var farmed)) Farms.Harvested(Farms.OwnerOf(p), farmed, Designations);
    }

    /// <summary>
    /// Carries out a designation (dig, carve, or chop), leaves its yield, keeps plants and item piles on solid
    /// ground, then lets any mass it left unsupported cave in. Everything that changes the world on a
    /// colonist's (or the debug tool's) behalf should come through here.
    /// </summary>
    public bool CompleteDesignation(TilePos p, int skill = 0)
    {
        if (!Designations.TryGet(p, out var kind)) return false;
        if (kind == DesignationKind.Engrave)
        {
            int cutBy = Designations.OwnerOf(p);
            Designations.Complete(p);
            Engravings.Carve(p, Math.Clamp(skill / 4, 0, 4), cutBy, Tick); // its quality by the engraver's Artistry, as a statue's
            return true;
        }
        if (kind == DesignationKind.Chop)
        {
            Designations.Complete(p);
            if (Flora.Remove(p, out var tree)) Items.Drop(p, ItemType.Log, LogYield(tree));
            if (Farms.TryGet(p, out var grove)) Farms.Harvested(Farms.OwnerOf(p), grove, Designations); // a tree farm's harvest limit
            return true;
        }
        if (kind == DesignationKind.Gather)
        {
            Designations.Complete(p);
            Harvest(p);
            return true;
        }
        if (kind == DesignationKind.Sow)
        {
            Designations.Complete(p);
            Farms.Sow(p, Flora);
            return true;
        }

        var before = World.Get(p);
        int owner = Designations.OwnerOf(p);
        if (!Designations.Complete(p)) return false;
        if (MiningYield(p, before) is { } y) Items.Drop(p, y, MiningCount(before));
        Strike(p, before, owner);

        // Whatever stood on this tile lost (or changed) its ground.
        var above = p.Offset(0, 0, 1);
        if (Flora.Validate(above)) CancelPlantOrder(above);
        Items.Resettle(above);
        Rooms.ValidateCell(above); // a room floor dug out (or carved into stairs)
        Rooms.ValidateCell(p);

        if (kind == DesignationKind.Dig)
        {
            Regrowth.Watch(World, p.Offset(0, 0, -1), Tick); // fresh dirt laid bare: grass creeps back over it
            CheckSupport(p);
        }
        return true;
    }

    /// <summary>
    /// A builder finished a structure (its materials are already used up): a wall becomes a solid tile (water in
    /// the cell is pushed out by the next water step, a pile in it moves on top); a wheel or pump starts working.
    /// </summary>
    internal void CompleteConstruction(Blueprint bp)
    {
        if (bp.Removed) return;
        int builder = bp.BuilderId; // (cleared as the blueprint goes)
        Constructions.Remove(bp);
        if (bp.IsCover)
        {
            if (bp.Kind == StructureKind.Roof) World.SetRoof(bp.Cell, bp.Material);
            else World.SetFloor(bp.Cell, bp.Material);
            return;
        }
        if (bp.IsEdge)
        {
            // A door or window cut into a built wall gives back the wall's material.
            byte old = World.Edge(bp.EdgeCell, bp.Side);
            if (EdgeInfo.Kind(old) == EdgeKind.Wall && bp.Kind != StructureKind.EdgeWall)
            {
                var (mat, n) = Constructions.Cost(StructureKind.EdgeWall, EdgeInfo.Material(old));
                Items.Drop(bp.Cell, mat, n);
            }
            if (bp.Kind == StructureKind.Door && Gates.IsCode(bp.Material))
            {
                Gates.Built(this, bp); // a cell of a gate (shut if the gate is; banded wood's bands next)
                return;
            }
            World.SetEdge(bp.EdgeCell, bp.Side, EdgeInfo.Make(Constructions.EdgeKindOf(bp.Kind), bp.Material));
            return;
        }
        var cell = bp.Target;
        switch (bp.Kind)
        {
            case StructureKind.Deck:
                World.Set(cell, TileType.Deck);
                World.SetFloor(cell, bp.Material);
                RaiseRoof(cell, bp.Cell);
                break;
            case StructureKind.Stair:
                if (World.FloorAt(cell) is var laid and > 0 && World.Get(cell) != TileType.Deck)
                {
                    // Stairs put in over a laid floor (a flight up to a new storey) take its place.
                    World.SetFloor(cell, 0);
                    var (fm, fn) = Constructions.Cost(StructureKind.Floor, laid);
                    Items.Drop(bp.Cell, fm, fn);
                }
                World.Set(cell, (TileType)bp.Material);
                Flora.Remove(cell, out _);
                RaiseRoof(cell, bp.Cell);
                break;
            case StructureKind.Wall:
                World.Set(cell, TileType.Wall);
                Flora.Remove(cell, out _);
                Items.Resettle(cell);
                Stockpiles.Remove(cell);
                Rooms.ValidateCell(cell);
                break;
            case StructureKind.Conveyor:
                Conveyors.TileBuilt(cell);
                break;
            case StructureKind.Statue:
                Statues.Carve(this, bp, builder >= 0 ? _colonists.FirstOrDefault(c => c.Id == builder) : null);
                break;
            case StructureKind.WaterWheel:
                Waterworks.AddWheel(Water, cell, bp.Facing, bp.Faction);
                break;
            case StructureKind.Rack:
                if (!Stockpiles.AddRack(cell, bp.Material, bp.Facing)) Items.Drop(cell, bp.Cost.Material, bp.Cost.Count); // its zone went meanwhile
                break;
            case StructureKind.Boiler:
            case StructureKind.MagmaBoiler:
                Waterworks.AddBoiler(cell, bp.Facing, bp.Kind == StructureKind.MagmaBoiler, bp.Faction);
                break;
            case StructureKind.Pipe:
                Waterworks.AddPipe(cell, bp.Faction);
                break;
            case StructureKind.Console:
                Machinery.ConsoleBuilt(this, bp);
                break;
            case StructureKind.Trap:
                Machinery.TrapBuilt(this, bp); // its gears, its net, its bait: set
                break;
            case StructureKind.Drawbridge:
                Drawbridges.Built(this, bp); // a lane laid (lowered, it is walkable at once), or its bands on
                break;
            default:
                Waterworks.AddPump(cell, bp.Facing, bp.Faction, stack: bp.Material == Constructions.PumpStackCode);
                break;
        }
    }

    /// <summary>
    /// A new storey's floor (a deck or stair) went in over a roof: the roof under it comes off (its materials left at the
    /// site), so a storey added on top moves the roof up, and keeps it where the new storey doesn't reach.
    /// </summary>
    private void RaiseRoof(TilePos cell, TilePos site)
    {
        var below = cell.Offset(0, 0, -1);
        if (!World.InBounds(below) || World.RoofAt(below) is not (var roof and > 0)) return;
        World.SetRoof(below, 0);
        Constructions.RoofGone(below);
        var (m, n) = Constructions.Cost(StructureKind.Roof, roof);
        Items.Drop(site, m, n);
    }

    /// <summary>Takes down the wheel or pump in a cell, leaving its materials behind. False if there is none.</summary>
    public bool RemoveStructure(TilePos cell)
    {
        if (Drawbridges.At(cell) is { } bridge) { Drawbridges.Remove(this, bridge); return true; } // (before its decking, which is part of it)
        if (World.Get(cell) == TileType.Deck)
        {
            // A deck comes down with its floor; its boards are left on whatever is below it.
            var (mat, n) = Constructions.Cost(StructureKind.Deck, World.FloorAt(cell));
            World.Set(cell, TileType.Air);
            Items.Drop(cell, mat, n);
            return true;
        }
        if (Machinery.Remove(this, cell)) return true; // a console or net trap: its gears and rope left there
        if (Stockpiles.RemoveRack(cell)) return true; // its planks are dropped (RackLost)
        if (Statues.Remove(this, cell)) return true; // half its stuff left where it stood
        // A pump stack comes down whole, from whichever body: a stack cut in two would leave its upper bodies standing on air as
        // a stack of their own, drawing from the wrong place. Bodies still planned over it are called off.
        if (Waterworks.HeadOf(cell) is { Stack: true } head)
        {
            var pumpCost = Constructions.Cost(StructureKind.Pump);
            int bodies = Math.Max(1, head.Bodies);
            for (int k = 0; k < bodies; k++)
                if (Waterworks.Remove(head.Cell.Offset(0, 0, k)) is Fluids.Pump) Items.Drop(head.Cell, pumpCost.Material, pumpCost.Count);
            for (int k = bodies; k < bodies + Balance.PumpStackMax; k++)
            {
                var up = head.Cell.Offset(0, 0, k);
                if (Constructions.At(up) is not { Kind: StructureKind.Pump }) break;
                Constructions.CancelBox(up, up);
            }
            return true;
        }
        var thing = Waterworks.Remove(cell);
        if (thing is null) return false;
        var cost = Constructions.Cost(thing switch
        {
            Fluids.Pump => StructureKind.Pump,
            Fluids.Boiler { Magma: true } => StructureKind.MagmaBoiler,
            Fluids.Boiler => StructureKind.Boiler,
            Fluids.Waterworks.PipeCell => StructureKind.Pipe,
            _ => StructureKind.WaterWheel,
        });
        Items.Drop(cell, cost.Material, cost.Count);
        return true;
    }

    /// <summary>Simulation ticks of work a designation takes.</summary>
    public int WorkTicks(TilePos target, DesignationKind kind)
    {
        if (kind == DesignationKind.Gather) return Balance.GatherTicks;
        if (kind == DesignationKind.Sow) return Balance.SowTicks;
        if (kind == DesignationKind.Engrave) return World.Get(target) == TileType.Stone ? Balance.EngraveRockTicks : Balance.EngraveTicks;
        if (kind != DesignationKind.Chop)
            return Designations.WorkTicks(kind, World.Get(target), World.RockAt(target), World.ZeroLevel - target.Z);
        if (!Flora.TryGet(target, out var tree)) return 1;
        return Balance.ChopTicks + (int)(PlantInfo.MatureHeight(tree.Kind) * tree.Growth / 255f * Balance.ChopTicksPerLevel);
    }

    /// <summary>Logs a felled tree leaves: bigger and older trees give more.</summary>
    public static int LogYield(Plant tree) =>
        Balance.LogYieldScale * (1 + (int)MathF.Round(PlantInfo.MatureHeight(tree.Kind) * tree.Growth / 255f * Balance.LogsPerLevel));

    /// <summary>Item left by removing the rock at <paramref name="p"/> (digging it out or carving it into stairs).</summary>
    public static ItemType? MiningYield(TilePos p, TileType removed) => removed switch
    {
        TileType.Stone when Procedural.Noise.Hash(p.X, p.Y, p.Z, 0x5703E) < Balance.StoneYield => ItemType.Stone,
        TileType.Gravel when Procedural.Noise.Hash(p.X, p.Y, p.Z, 0x5703E) < Balance.StoneYield * 0.5f => ItemType.Stone,
        TileType.Clay => ItemType.Clay,
        TileType.Sand => ItemType.Sand,
        TileType.CopperOre => ItemType.CopperOre,
        TileType.TinOre => ItemType.TinOre,
        TileType.IronOre => ItemType.IronOre,
        TileType.SilverOre => ItemType.SilverOre,
        TileType.GoldOre => ItemType.GoldOre,
        TileType.Quartz => ItemType.Quartz,
        TileType.Sulfur => ItemType.Sulfur,
        TileType.Aetherite => ItemType.Aetherite,
        _ when TileInfo.IsGem(removed) => ItemType.RoughGem(removed),
        TileType.Wall => ItemType.Stone,
        _ => null,
    };

    /// <summary>How many of its yield a mined tile leaves: a metal ore tile <see cref="Balance.OreYield"/> (a lode is worked a long
    /// while, <see cref="Balance.DigOre"/>, and pays well: a playtest found a deposit gone after a few ore), quartz, sulfur and
    /// aetherite <see cref="Balance.MineralYield"/>, anything else (stone, a gem) one.</summary>
    public static int MiningCount(TileType removed) => removed switch
    {
        TileType.CopperOre or TileType.TinOre or TileType.IronOre or TileType.SilverOre or TileType.GoldOre => Balance.OreYield,
        TileType.Quartz or TileType.Sulfur or TileType.Aetherite => Balance.MineralYield,
        _ => 1,
    };

    // The lodes each colony has struck: a mineral and a coarse block of the map (32 x 32 x 16), so a vein is told of once.
    private readonly HashSet<(int Faction, TileType Mineral, int X, int Y, int Z)> _struck = new();

    /// <summary>
    /// A dig broke into a lode: the mineral dug out, or one laid bare beside the cell, told to the colony that dug the first
    /// time it meets that mineral in that part of the map ("Struck iron ore!"), with where.
    /// </summary>
    private void Strike(TilePos p, TileType removed, int faction)
    {
        if (Quiet || (uint)faction >= (uint)_factions.Count || _factions[faction].IsCiv) return;
        void Check(TilePos at, TileType t)
        {
            if (!TileInfo.IsMineral(t)) return;
            if (!_struck.Add((faction, t, at.X >> 5, at.Y >> 5, at.Z >> 4))) return;
            string what = Lower(TileInfo.Name(t));
            Announce(TileInfo.IsGem(t) ? $"Struck {what}! A gem pocket lies here." : $"Struck {what}! A lode lies here.", faction, EventKind.Good, at: at);
        }
        Check(p, removed);
        foreach (var (dx, dy, dz) in new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) })
        {
            var n = p.Offset(dx, dy, dz);
            if (World.InBounds(n)) Check(n, World.Get(n));
        }
        static string Lower(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];
    }

    private void CancelPlantOrder(TilePos p)
    {
        if (Designations.TryGet(p, out var k) && Designations.IsPlantOrder(k)) Designations.Cancel(p);
    }

    /// <summary>Call after removing a solid tile by any other means (tests, future tools).</summary>
    public void CheckSupport(TilePos removed)
    {
        _caveIns.AfterRemoval(removed, Tick, OnCaveIn);
        Orders.DeckSupport.AfterRemoval(this, removed); // an upper floor resting on what went
    }

    private void OnCaveIn(CaveIn caveIn, IReadOnlyList<TilePos> landed)
    {
        // Orders on tiles that fell no longer point at the rock they were placed on.
        foreach (var q in landed) Designations.Cancel(q.Offset(0, 0, caveIn.Drop));

        // Plants growing on top of the mass ride it down; plants where it lands are crushed.
        var riders = new List<Plant>();
        foreach (var q in landed)
        {
            var top = q.Offset(0, 0, caveIn.Drop + 1);
            if (!Flora.Remove(top, out var plant)) continue;
            CancelPlantOrder(top);
            riders.Add(plant with { Position = plant.Position.Offset(0, 0, -caveIn.Drop) });
        }
        foreach (var q in landed)
            if (Flora.Remove(q, out _)) CancelPlantOrder(q);
        foreach (var plant in riders) Flora.Add(plant);

        // Item piles: buried ones are pushed up out of the rock, ones left floating fall to the new floor.
        foreach (var q in landed)
        {
            Items.Resettle(q);
            Items.Resettle(q.Offset(0, 0, caveIn.Drop + 1));
            Rooms.ValidateCell(q); // buried under the fallen rock
            Rooms.ValidateCell(q.Offset(0, 0, caveIn.Drop + 1)); // its floor fell away
        }

        CaveInCount++;
        _recentCaveIns.Add(caveIn);
        if (_recentCaveIns.Count > RecentCaveInsKept) _recentCaveIns.RemoveAt(0);
        Crush(caveIn, landed);
        // Colonists caught underneath are pushed out of the rock by their own gravity next tick; those riding the mass fall
        // with it (a fall, Colonist.Landed).
    }



    /// <summary>The bartering skill a colony trades with: its best trader's (a champion on Trading work). Worked out each
    /// time (no cache: the UI asks prices between ticks, and a cache it filled would differ from a peer's).</summary>
    public int BarterLevel(int faction)
    {
        int best = 0;
        foreach (var c in _colonists)
            if (c.Faction == faction && !c.IsFolk && !c.IsMachine && !c.IsCaptive && !c.IsChild && !c.Dead && c.Priority(Agents.Work.Trading) > 0)
                best = Math.Max(best, c.SkillLevel(Agents.SkillBook.Bartering));
        return best;
    }
    /// <summary>Whoever stood where the falling rock passed is struck (docs/design/injuries.md, Cave-ins and falls):
    /// colonists, folk and machines through their bodies (<see cref="Colonist.Crushed"/>), beasts by their health.</summary>
    private void Crush(CaveIn caveIn, IReadOnlyList<TilePos> landed)
    {
        if (landed.Count == 0) return;
        var cells = new HashSet<TilePos>(landed);
        int sweep = Math.Min(caveIn.Drop, Balance.CaveInMaxLevels * 4);
        bool Under(TilePos p)
        {
            for (int k = 0; k < sweep; k++) // a tile that landed at z swept z .. z + drop - 1 on its way down
                if (cells.Contains(new TilePos(p.X, p.Y, p.Z - k))) return true;
            return false;
        }
        foreach (var c in _colonists.ToList())
            if (!c.Dead && Under(c.Position)) c.Crushed(this, caveIn.Drop);
        int damage = Balance.CaveInDamage + Balance.CaveInPerLevel * Math.Min(caveIn.Drop, Balance.CaveInMaxLevels);
        foreach (var a in Wildlife.All.ToList())
            if (!a.Dead && !a.Gone && Under(a.Position)) Wildlife.Hurt(this, a, damage, null, null);
    }
    /// <summary>
    /// Surface and hydrology data the world was generated from (rivers, lakes, intended water depths);
    /// null for hand-built worlds.
    /// </summary>
    public Terrain? Terrain { get; private set; }

    /// <summary>Called after each step of settling a new world's water: the genprint bench's memory probes (null otherwise).</summary>
    internal static Action<ColonySim, int>? SettleProbe;

    /// <summary>
    /// One full, compacting collection (large objects too), between the steps of making a world: each leaves gigabytes of
    /// scratch in the oldest generation on a big map (the terrain's maps, the tiles let go of band by band, the settling's),
    /// which the collector would otherwise keep until long after the next step had piled its own on top. Changes no state.
    /// </summary>
    private static void CompactHeap()
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    /// <summary>Generates a world and drops a starting party at the terrain's suggested spawn.</summary>
    /// <remarks>
    /// Without <paramref name="settleWaterInBackground"/> the water settles as part of generation (a "Settling the water"
    /// step on <paramref name="progress"/>): the world opens with its rivers and lakes at rest. <paramref name="finishProgress"/>
    /// false leaves the progress open for the caller's own last steps (the game builds its view of the world). <paramref name="streamed"/>
    /// false makes the whole world before anything reads it, as worlds were made before they streamed (tests: the same world).
    /// </remarks>
    public static ColonySim Generate(WorldGenSettings settings, int colonists = 7, bool settleWaterInBackground = false, int factions = 1,
        WorldGenProgress? progress = null, bool finishProgress = true, Civs.CivSettings? civs = null, bool streamed = true, Terrain? terrain = null)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // Streaming: the flora and connectivity's labels are made with the tiles, which are let go of band by band.
        var generated = WorldGenerator.GenerateWithTerrain(settings, progress, stream: streamed, made: terrain); // (New colony made the terrain first, for the embark map)
        generated.Terrain.DropScratch(); // the sim keeps the terrain; what only generation needed goes
        generated.World.Seal(); // from here on, changed chunks are what a snapshot stores
        var sim = new ColonySim(generated.World) { Terrain = generated.Terrain };
        if (generated.Prelabels is { } prelabels) sim.Connectivity.Adopt(prelabels);
        if (generated.Spans is { } spans) sim.Water.Adopt(spans);
        sim.Wildlife.Spawning = true; // animals come and go round the colonies
        long genMs = clock.ElapsedMilliseconds;

        clock.Restart();
        progress?.Step(generated.Terrain.SeaLevel > 0 ? "Pouring the seas" : "Pouring the rivers", "Springs start to flow; the water settles while the colony lands", 0.70f, 0.72f);
        long restoresAt = generated.World.Restores; // (chunks the opening reads back from eviction, for the report)
        CompactHeap(); // (generation's scratch and the tiles let go of band by band, before the water takes the most memory a new world holds)
        sim.Water.FillFromTerrain(generated.Terrain); 
        var stepping = DevHooks.Stepping; // generation's own settling isn't the caller's step (Wait may inline it)
        DevHooks.Stepping = null;
        // Settling the water only reads the terrain, as do flora placement and connectivity: run it alongside them.
        long waterMs = 0;
        int settled = 0;
        string waterSteps = "";
        var settle = Task.Run(() =>
        {
            var waterClock = System.Diagnostics.Stopwatch.StartNew();
            sim.Water.HoldPipes = true; // (no churn of pipes while everything settles: see Water.HoldPipes)
            long allocated = GC.GetTotalAllocatedBytes(precise: true);
            for (int i = 0; i < WaterSettleSteps && progress?.Cancelled != true; i++) // (a world the player stopped: no settling left running)
            {
                sim.Water.Step();
                // What a step lets go of (pipes and flows of blocks leaving play, more of them the first steps) would pile up in the
                // oldest generation until long after: a collection beside the steps every few (no state; a fraction of the time).
                if (i % 10 == 9) GC.Collect(2, GCCollectionMode.Forced, blocking: false, compacting: false);
                SettleProbe?.Invoke(sim, i);
                Volatile.Write(ref settled, i + 1);
            }
            sim.Water.ReleaseHeld();
            waterMs = waterClock.ElapsedMilliseconds;
            var ms = sim.Water.StepMs;
            double known = ms.Sum();
            allocated = GC.GetTotalAllocatedBytes(precise: true) - allocated;
            waterSteps = $"allocated {allocated >> 20} MB; rebuild {ms[0]:0}, pressure {ms[1]:0}, pack {ms[2]:0}, split {ms[3]:0}, prepare {ms[4]:0}, links {ms[5]:0}, finish {ms[6]:0}, compute {waterMs - known:0} ms";
        });

        progress?.Step("Growing trees", "Woods, groves and meadows, each where its climate suits it", 0.72f, civs is { Any: true } ? 0.76f : 0.84f);
        clock.Restart();
        sim.Flora = generated.Flora ?? FloraGenerator.Generate(settings, generated.Terrain, generated.World, progress);
        long floraMs = clock.ElapsedMilliseconds;
        int trees = sim.Flora.All.Count(p => PlantInfo.IsTree(p.Kind));
        sim.Relics.PlaceKeepRelics(sim, settings.Seed); // a few low relics left lying in the ruined sky keeps

        // Founders: one Scholar and a couple of Literates lead each party (schools need teachers; see Graduate).
        // The first colony lands at the terrain's spawn; others land on dry ground spaced round it (multiplayer).
        for (int f = 0; f < Math.Max(1, factions); f++)
        {
            var faction = f == 0 ? sim._factions[0] : sim.AddFaction(FactionNames[f % FactionNames.Length]);
            var (cx, cy) = f == 0 ? (generated.Terrain.SpawnX, generated.Terrain.SpawnY) : sim.OtherLanding(generated.Terrain, f, factions);
            faction.Landing = new TilePos(cx, cy, 0);
            faction.Banner = Lore.Heraldry.Roll(settings.Seed, f);
            int first = sim._colonists.Count;
            foreach (var p in sim.FindSpawnPoints(cx, cy, colonists, dry: f > 0))
            {
                int n = sim._colonists.Count - first;
                sim.AddColonist(NameGenerator.Generate(settings.Seed + f * 7919, n), p, education: n == 0 ? 2 : n <= 2 ? 1 : 0, faction: f);
            }
            if (sim._colonists.Count > first)
            {
                var landing = sim._colonists[^1].Position;
                // With several colonies, each one's provisions start in a little stockpile of its own (loose goods are
                // anyone's, and the neighbours would count them as theirs too).
                if (factions > 1)
                    sim.Stockpiles.AddFloorBox(landing.Offset(-1, -1, -1), landing.Offset(1, 1, -1), f);
                sim.Items.Drop(landing, ItemType.Berries, StartingBerries);
                sim.Items.Drop(landing, Catalog.Item("bread"), StartingBread);
                sim.Items.Drop(landing, ItemType.Log, StartingLogs);
                sim.Items.Drop(landing, ItemType.Plank, StartingPlanks);
            }
        }

        sim.Faith.Found(sim, settings.Seed); // the world's pantheon, and the gods the founders bring

        // Computer-run civilizations (after the players land, keeping clear of them). They build
        // on the world, so the water settles first (it reads the world on worker threads meanwhile).
        long civMs = 0;
        if (civs is { Any: true })
        {
            // The trees take a fraction of a second; the water's settling is most of this wait (and grows with the map).
            progress?.Step("Settling the water", "Rivers find their depth, lakes fill to the brim", 0.76f, 0.83f);
            while (!settle.Wait(50)) progress?.Within((float)Volatile.Read(ref settled) / WaterSettleSteps);
            settle.Wait(); // rethrows a failure
            CompactHeap(); // (the settling's scratch, before the civilizations build)
            progress?.Step("Raising the civilizations", $"{civs.Days} days of history: peoples found their sites and grow them by their ways", 0.83f, 0.84f);
            clock.Restart();
            Colony.Core.Civs.CivRules.WarmSpots(sim.World); // (this world let go of its land as it was made: read again all at once, not spot by spot)
            sim.Civs.Create(sim, civs, settings.Seed);
            sim.Civs.RunHistory(sim, civs.Days, progress);
            civMs = clock.ElapsedMilliseconds;
            // The water has settled and nothing else runs: far water packs and far land goes now (what founding read back
            // included), not after the paths are mapped with all of it still held (the most memory the end of making a
            // world took). Lossless; the caller's own LetGoOfFar finds little left.
            sim.LetGoOfFar();
            CompactHeap(); // (and what founding and the settling left behind)
        }

        progress?.Step("Mapping the paths", "Where colonists can walk, climb and swim", 0.84f, 0.90f);
        clock.Restart();
        sim.Connectivity.Update(); 
        long connMs = clock.ElapsedMilliseconds;
        progress?.Step("Waking the colonists", $"{sim._colonists.Count} settlers step off the wagon", 0.90f, 0.91f);
        if (settleWaterInBackground) sim._waterSettling = settle; // the game draws its first frames meanwhile
        else
        {
            if (!settle.IsCompleted) // already settled before the civilizations rose
                progress?.Step("Settling the water", "Rivers find their depth, lakes fill to the brim", 0.91f, 0.97f);
            while (!settle.Wait(50)) progress?.Within((float)Volatile.Read(ref settled) / WaterSettleSteps);
            settle.Wait(); // rethrows a failure
        }
        sim.Exploration.BeginAll(sim); // each colony has seen round its landing
        DevHooks.Stepping = stepping;
        var t = generated.Terrain;
        sim.StartupReport = $"terrain {genMs} ms ({t.RiverCells} river cells, {t.LakeCells} lake cells), " +
                            $"water settling {(settleWaterInBackground ? "in the background" : $"{waterMs} ms in parallel [{waterSteps}]")} ({sim.Water.WetChunks} wet chunks, {sim.Water.Springs.Count} springs), " +
                            $"flora {floraMs} ms ({trees} trees, {sim.Flora.Count - trees} plants), " +
                            (civMs > 0 ? $"civilizations {civMs} ms ({sim.Civs.All.Count} civilizations, {sim.Civs.All.Sum(c => c.Sites.Count)} sites), " : "") +
                            $"connectivity {connMs} ms " +
                            $"({sim.Connectivity.RegionCount} regions, {sim.Connectivity.ComponentCount} components)" + $"; {sim.World.Restores - restoresAt} chunks read back";
        if (finishProgress) progress?.Finish();
        return sim;
    }

    private Task? _waterSettling;

    /// <summary>False while generated water is still settling in the background (see <see cref="Generate"/>).</summary>
    public bool WaterReady => _waterSettling is null || _waterSettling.IsCompleted;

    /// <summary>Blocks until the water has settled. Call before changing the world after a background settle.</summary>
    public void WaitForWater()
    {
        _waterSettling?.Wait();
        _waterSettling = null;
    }

    /// <summary>Human-readable timings from <see cref="Generate"/>.</summary>
    public string StartupReport { get; private set; } = "";

    public Colonist AddColonist(string name, TilePos position, int education = 0, bool noNeeds = false, int faction = 0)
    {
        var c = new Colonist(ColonistsEver++, name, position, education) { NoNeeds = noNeeds, Faction = faction, Joined = Tick };
        c.Genes = Faces.Roll((uint)faction < (uint)_factions.Count ? _factions[faction].Banner.Hash() + faction : faction, c.Id, Tick); // (a banner differs by world)
        if (_stepping) _arriving.Add(c); // joining mid-tick (e.g. a machine rolled out): starts next tick
        else { _colonists.Add(c); _roster++; }
        return c;
    }

    /// <summary>Colonists who ever joined (ids are never reused, even after someone leaves).</summary>
    public int ColonistsEver { get; private set; }

    /// <summary>A new colonist's name in its colony's race style (dwarvish names, alien ones).</summary>
    public string NameFor(int faction, int seed, int index)
    {
        int f = Math.Clamp(faction, 0, _factions.Count - 1);
        string name = NameGenerator.Generate(_factions[f].Race, seed, index);
        // No two of a colony's living people share a name (the name pools are small): roll again.
        for (int k = 1; k < 16 && _colonists.Exists(c => c.Faction == f && !c.Dead && c.Name == name); k++)
            name = NameGenerator.Generate(_factions[f].Race, seed, index + k * 100_003);
        return name;
    }

    /// <summary>A colony becomes a race (<see cref="Faction.Race"/>): a skin, so only its colonists' names change with it.</summary>
    internal void SetRace(Faction f, int race)
    {
        f.Race = race;
        foreach (var c in _colonists)
            if (c.Faction != f.Id) continue;
            else if (!c.IsMachine)
            {
                string before = c.Name;
                c.Name = NameGenerator.Generate(race, 0x5eed + f.Id * 7919, c.Id);
                c.ForgetSwim(); // born again as one of them: their names, their bodies
                Chronicle.Renamed(f.Id, before, c.Name);
                Works.Renamed(f.Id, before, c.Name);
            }
            else if (c.Name.LastIndexOf(' ') is int at and > 0) c.Name = $"{Agents.MachineInfo.NameIn(c.Machine, race)}{c.Name[at..]}"; // "Excavator 2" -> "Mining Crawler 2"
    }

    /// <summary>Hunger, the living standard and settlers (<see cref="Society"/>). Off for sandbox tests that don't feed anyone.</summary>
    public bool NeedsEnabled { get; set; } = true;
    /// <summary>Colonists with nothing to do pass the time (strolls, chats: <see cref="Colonist"/> leisure) and talk (<see cref="Talk"/>). Needs on too.</summary>
    public bool LeisureEnabled { get; set; } = true;
    /// <summary>Colonists talking: words in passing and chats at leisure (the log the views draw from).</summary>
    public Talk Talk { get; } = new();

    /// <summary>Every colony in the world (index = faction id); the first is the local player's in single player.</summary>
    public IReadOnlyList<Faction> Factions => _factions;
    private readonly List<Faction> _factions = [new Faction(0, "The Colony")];

    /// <summary>The colonies players can play, in faction order (every faction but the computer-run civilizations).</summary>
    public IEnumerable<Faction> Colonies => _factions.Where(f => !f.IsCiv);

    /// <summary>How many colonies players can play (1 in single player, whatever civilizations share the world).</summary>
    public int ColonyCount
    {
        get
        {
            int n = 0;
            foreach (var f in _factions) if (!f.IsCiv) n++;
            return n;
        }
    }

    /// <summary>The next playable colony after <paramref name="from"/> (round the list; itself if it is the only one).</summary>
    public int NextColony(int from)
    {
        for (int k = 1; k <= _factions.Count; k++)
        {
            int f = ((from + k) % _factions.Count + _factions.Count) % _factions.Count;
            if (!_factions[f].IsCiv) return f;
        }
        return from;
    }

    /// <summary>A new colony (a player or an NPC) landing at a spot.</summary>
    public Faction AddFaction(string name, TilePos? landing = null)
    {
        var f = new Faction(_factions.Count, name) { Landing = landing };
        _factions.Add(f);
        return f;
    }

    /// <summary>The first colony's society (shorthand for <c>Factions[0].Society</c>).</summary>
    public Society Society => _factions[0].Society;

    /// <summary>Homes, their furnishing policies, fixtures and residents.</summary>
    public Housing Housing => _factions[0].Housing;
    /// <summary>Player commands: every change a player makes goes through these (see <see cref="Commands.Command"/>).</summary>
    public Commands.CommandQueue Commands => _commands ??= new Commands.CommandQueue(this);
    private Commands.CommandQueue? _commands;

    private int _families;

    /// <summary>A new family id (households of the married; never a colonist id).</summary>
    internal int NewFamily() => 1_000_000 + ++_families;

    /// <summary>A child born to a couple: in their household, at home with them, unschooled, too young to work.</summary>
    internal Colonist AddChild(Colonist mother, Colonist father)
    {
        var at = mother.Home is { } home ? Housing.SleepCell(home, mother) : mother.Position;
        var child = AddColonist(NameFor(mother.Faction, unchecked((int)Tick * 37 + 5), ColonistsEver), at, faction: mother.Faction);
        child.IsChild = true;
        child.BornTick = Tick;
        child.Genes = Faces.Inherit(mother.Genes, father.Genes, Faces.Mix(Tick, child.Id, 0xFACE));
        child.BornOf(mother, father, unchecked((int)Tick * 31 + child.Id)); // its constitution from theirs; no skills yet
        child.Household = mother.Household;
        return child;
    }

    /// <summary>A colonist leaves for good: drops what it carries and lets go of every claim.</summary>
    internal void Depart(Colonist c)
    {
        c.Leave(this);
        c.DropGear(this); // the colony's arms stay with the colony
        c.DropPack(this);
        Faith.Died(c); // (its faith leaves with it)
        _colonists.Remove(c);
        _roster++;
    }

    /// <summary>A colonist leaves the map for a while, keeping its gear (a civilization's champion setting out with a war
    /// band, or one leaving the map on its way home): it lets go of every claim and is taken off the roster.</summary>
    internal void Withdraw(Colonist c)
    {
        if (!_colonists.Contains(c)) return;
        c.LetGo(this); // a captive it led lies bound where it is
        _colonists.Remove(c);
        c.Leave(this);
        _roster++;
    }

    /// <summary>Bumps whenever someone is struck down (idle colonists look again for a foe to bind). Not saved: a cache key.</summary>
    internal int DownedVersion;

    /// <summary>A colonist taken off the map for good (carried off, or a captive gone home): lets go of every claim, drops
    /// what it holds, and is no one's spouse any more (taken off the roster after the colonists' tick, if in it).</summary>
    internal void TakeOff(Colonist c)
    {
        if (!_colonists.Contains(c) || _takenOff.Contains(c)) return;
        c.LetGo(this);
        c.Leave(this);
        c.DropGear(this);
        c.DropPack(this);
        if (c.Spouse is { } s && s.Spouse == c) s.Spouse = null;
        c.Spouse = null;
        if (_stepping) _takenOff.Add(c); // never mid-iteration
        else
        {
            _colonists.Remove(c);
            _roster++;
        }
    }

    private readonly List<Colonist> _takenOff = new();

    /// <summary>Taken off this tick (still on the roster until the colonists' tick ends).</summary>
    internal bool Leaving(Colonist c) => _takenOff.Count > 0 && _takenOff.Contains(c);

    private readonly List<(Colonist Colonist, string Message)> _dying = new();

    /// <summary>A colonist will die at the end of this tick (never mid-iteration).</summary>
    internal void QueueDeath(Colonist c, string message)
    {
        if (c.Dead || _dying.Any(d => d.Colonist == c)) return;
        _dying.Add((c, message));
    }

    /// <summary>Dies: drops its load and gear where it lies, is mourned, and is gone (its family stays a family).</summary>
    private void Bury()
    {
        foreach (var (c, message) in _dying)
        {
            if (!_colonists.Contains(c)) continue;
            c.Leave(this);
            c.DropGear(this);
            c.DropPack(this);
            c.Dead = true;
            if (c.Spouse is { } s && s.Spouse == c) s.Spouse = null;
            c.Spouse = null;
            _colonists.Remove(c);
            _roster++;
            if (c.IsLevy) _factions[c.Faction].Folk.LevyFell(c.LevyOf); // a folk lost to its hall
            if (c.IsOperator) { _factions[c.Faction].Folk.LevyFell(c.OperatorHall); Machinery.OperatorLost(this, c); } // a folk lost to its hall, and its console wants another
            Deaths++;
            Announce(message, c.Faction, EventKind.Death, c.Id, c.Position);
            if (!c.IsMachine && !c.IsFolk && !c.IsCaptive) Chronicle.Record(this, c, Lore.ChronicleKind.Death, $"The Death of {c.Name}", message, 2);
            Ways.Died(this, c);
            Council.Died(this, c);
            Nobility.Died(this, c);
            Faith.Died(c);
        }
        _dying.Clear();
    }

    /// <summary>Colony-wide orders for a colonist (drafting, squad moves): null if fine, else why not.</summary>
    internal string? CanCommand(Colonist c, int player) =>
        c.Faction != player ? $"{c.Name} belongs to another colony" : null;

    /// <summary>Where newcomers arrive: standable ground around the landing place (or the first colonist).</summary>
    internal List<TilePos> ArrivalSpots(int count, int faction = 0)
    {
        // The colony's heart: its first monument, once one stands, is where everyone arrives.
        if ((uint)faction < (uint)_factions.Count && _factions[faction].Folk.Heart is { } heart)
        {
            var floor = heart.Floor;
            var spots = new List<TilePos>();
            for (int k = 0; k < count && k < floor.Count; k++) spots.Add(floor[(int)((long)(2 * k + 1) * floor.Count / (2 * Math.Max(1, Math.Min(count, floor.Count))))]);
            if (spots.Count > 0) return spots;
        }
        if (_factions[faction].Landing is { } land) return FindSpawnPoints(land.X, land.Y, count);
        if (faction == 0 && Terrain is { } t) return FindSpawnPoints(t.SpawnX, t.SpawnY, count);
        if (_colonists.FirstOrDefault(c => c.Faction == faction) is { } member) return FindSpawnPoints(member.Position.X, member.Position.Y, count);
        return [];
    }

    /// <summary>Food the founders bring along, about two weeks for seven (dropped beside the landing place).</summary>
    public const int StartingBerries = 90, StartingBread = 48;
    /// <summary>Timber the founders bring: enough for the first workshop stations (a saw horse and a joinery bench) and a scaffold.</summary>
    public const int StartingLogs = 20;
    /// <summary>Planks they bring too: the first full-size bench, tools or a floor before the saw has run (the first hours had
    /// gone on sawing before anything else could stand).</summary>
    public const int StartingPlanks = 40;

    private readonly List<Colonist> _arriving = new();
    private bool _stepping;

    // ---- Events -----------------------------------------------------------------------------------------

    private readonly List<SimEvent> _events = new();
    /// <summary>While set, nothing is announced (the civilizations' history at world generation).</summary>
    internal bool Quiet { get; set; }
    private const int EventsKept = 400;

    /// <summary>Recent colony events (graduations, arrivals), oldest first.</summary>
    public IReadOnlyList<SimEvent> Events => _events;

    /// <summary>Tells a colony (-1: everyone) some news of a kind, about a colonist (by id) and at a place, if any, and the
    /// other side it concerns (a faction id: a people's, another colony's), if any.</summary>
    internal void Announce(string text, int faction = -1, EventKind kind = EventKind.News, int subject = -1, TilePos? at = null, int party = -1)
    {
        // History run at world generation says nothing; nor does a computer-run civilization (nobody reads its news).
        if (Quiet || ((uint)faction < (uint)_factions.Count && _factions[faction].IsCiv)) return;
        _events.Add(new SimEvent(Tick, text, faction, kind, subject, at, party));
        if (_events.Count > EventsKept) _events.RemoveAt(0);
    }

    /// <summary>News about a colonist, told to its colony: it names them and where they stand.</summary>
    internal void Announce(string text, Colonist about, EventKind kind) => Announce(text, about.Faction, kind, about.Id, about.Position);

    // ---- Education --------------------------------------------------------------------------------------

    private readonly Dictionary<(int Faction, int Level), int> _reservedStudents = new();

    /// <summary>The education level an Academy recipe teaches (its output item's id names a level).</summary>
    public static int Teaches(Recipe recipe) => Catalog.EducationOf(recipe.Output);

    /// <summary>Colonists one level below what <paramref name="recipe"/> teaches, not already booked for a class.</summary>
    public int StudentsAvailable(Recipe recipe, int faction = 0)
    {
        int level = Teaches(recipe);
        int n = 0;
        foreach (var c in _colonists)
            if (!c.NoNeeds && c.Faction == faction && c.Education == level - 1) n++;
        return Math.Max(0, n - _reservedStudents.GetValueOrDefault((faction, level)));
    }

    internal void ReserveStudents(Recipe recipe, int units, int faction = 0) =>
        _reservedStudents[(faction, Teaches(recipe))] = _reservedStudents.GetValueOrDefault((faction, Teaches(recipe))) + units;

    internal void ReleaseStudents(Recipe recipe, int units, int faction = 0)
    {
        int level = Teaches(recipe);
        _reservedStudents[(faction, level)] = Math.Max(0, _reservedStudents.GetValueOrDefault((faction, level)) - units);
    }

    /// <summary>A class finished: up to <paramref name="units"/> students (lowest id first) rise to the level taught.</summary>
    internal void Graduate(Recipe recipe, int units, int faction = 0)
    {
        ReleaseStudents(recipe, units, faction);
        int level = Teaches(recipe);
        foreach (var c in _colonists)
        {
            if (units == 0) break;
            if (c.NoNeeds || c.Faction != faction || c.Education != level - 1) continue;
            c.Education = level;
            units--;
            Announce(Lore.Voice.Say(this, "graduated", c.Faction, c.Id, ("name", c.Name), ("level", Catalog.EducationName(level))), c, EventKind.Good);
        }
    }

    /// <summary>Machines (excavator, power wagon) roll off the assembly frame fuelled, parked for a colonist to drive.</summary>
    internal void AddMachines(Recipe recipe, int units, TilePos at, int faction = 0)
    {
        var kind = Agents.MachineInfo.Of(recipe.Output.Id);
        if (kind == Agents.MachineKind.None) throw new InvalidOperationException($"'{recipe.Output.Id}' is no machine");
        for (int i = 0; i < units; i++) AddMachine(kind, at, faction);
    }

    /// <summary>Adds a machine of a kind to a colony (named "Excavator 2" ...), full of fuel.</summary>
    /// <summary>Whether a machine other than <paramref name="except"/> stands on <paramref name="cell"/> (arrivals this tick included).</summary>
    internal bool MachineStandsOn(TilePos cell, Colonist? except)
    {
        foreach (var m in _colonists) if (m.IsMachine && m != except && m.Position == cell) return true;
        foreach (var m in _arriving) if (m.IsMachine && m != except && m.Position == cell) return true;
        return false;
    }

    /// <summary>
    /// The nearest standable tile to <paramref name="at"/> no other machine stands on (heavy machinery never shares a
    /// tile): ring by ring on its level, then a level up and down, in the same component; <paramref name="at"/> itself
    /// when there is none within 8 tiles.
    /// </summary>
    internal TilePos FreeMachineCell(TilePos at, Colonist? except)
    {
        int component = Connectivity.ComponentOf(at);
        for (int r = 0; r <= 8; r++)
        foreach (int dz in new[] { 0, 1, -1 })
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
            var c = at.Offset(dx, dy, dz);
            if (!World.InBounds(c) || !Navigation.Movement.IsStandable(World, c) || MachineStandsOn(c, except)) continue;
            if (component >= 0 && c != at && Connectivity.ComponentOf(c) != component) continue;
            return c;
        }
        return at;
    }

    public Colonist AddMachine(Agents.MachineKind kind, TilePos at, int faction = 0)
    {
        int n = _colonists.Count(c => c.Machine == kind) + _arriving.Count(c => c.Machine == kind) + 1;
        string name = $"{Agents.MachineInfo.NameIn(kind, _factions[faction].Race)} {n}"; // stored: in its colony's words, never the viewer's
        var c = AddColonist(name, FreeMachineCell(at, null), noNeeds: true, faction: faction); // one machine to a tile
        c.Machine = kind;
        c.SetUpMachine();
        Announce($"{name} rolls out of the workshop, fired up and ready", c, EventKind.Good);
        return c;
    }

    private int _eventRoomsVersion = -1;

    /// <summary>
    /// Story events driven by what a colony has built. The first Magister can't be taught (only Magisters
    /// teach Magisters), so one arrives once a colony's Academy has an attunement circle to work at.
    /// </summary>
    private void CheckEvents()
    {
        if (Rooms.Version == _eventRoomsVersion) return;
        _eventRoomsVersion = Rooms.Version;
        int magister = Catalog.EducationLevels.Count - 1;
        foreach (var faction in _factions)
        {
            if (faction.MagisterArrived || faction.IsCiv) continue;
            if (_colonists.Any(c => c.Faction == faction.Id && c.Education >= magister))
            {
                faction.MagisterArrived = true;
                continue;
            }
            foreach (var room in Rooms.All)
            {
                if (room.Faction != faction.Id || faction.MagisterArrived) continue;
                foreach (var part in room.Parts)
                {
                    if (!part.Built || part.Recipe is null || part.Type.Recipes.All(r => r.Kind != ItemKind.Education || Teaches(r) < magister)) continue;
                    var at = Movement.IsStandable(World, part.Origin) ? part.Origin : room.Cells.First();
                    var name = NameFor(faction.Id, unchecked((int)Tick * 31 + 7), _colonists.Count);
                    var joined = AddColonist(name, at, education: magister, faction: faction.Id);
                    Announce(Lore.Voice.Say(this, "magister_joins", joined.Faction, joined.Id, ("name", name), ("level", Catalog.EducationName(magister)), ("part", part.Name.ToLowerInvariant())), joined, EventKind.Arrival);
                    Chronicle.Record(this, joined, Lore.ChronicleKind.Arrival, $"The Coming of {name}",
                        $"{name}, a wandering {Catalog.EducationName(magister)}, was drawn to the {part.Name.ToLowerInvariant()} and joined the colony", 1);
                    faction.MagisterArrived = true;
                    break;
                }
            }
        }
    }

    public void Step()
    {
        DevHooks.Stepping?.Invoke();
        var prof = Profile;
        prof?.Start();
        WaitForWater();
        prof?.Mark(0);
        _commands?.Flush(); // anything players queued applies before this tick
        prof?.Mark(1);
        Tick++;
        _tickNodeStart = Pathfinder.NodesExpanded;
        if (_waterworksDue) RunWaterworks(); // the step begun at the end of the last tick lands first
        DevStep(); // dev mode: what was just planned stands at once
        prof?.Mark(2);
        Farms.Tick(Tick, Flora, Designations, Water);
        prof?.Mark(3);
        Conveyors.Tick(this); // before colonists act: belts deliver, and haulers see what is on its way
        prof?.Mark(4);
        Regrowth.Tick(this);
        prof?.Mark(5);
        Reforestation.Tick(this);
        prof?.Mark(6);
        CheckEvents();
        prof?.Mark(7);
        Rooms.FollowEdges(); // a wall or door built between two homes makes them two
        Rooms.KeepCrates(this); // workshops keep the crates their machines want (only when the rooms changed)
        prof?.Mark(8);
        if (_arriving.Count > 0)
        {
            _colonists.AddRange(_arriving);
            _roster++;
            _arriving.Clear();
        }

        // Reachability data is only needed by colonists looking for work, so refresh it lazily.
        int idle = 0;
        foreach (var c in _colonists) if (c.State == ColonistState.Idle || c.Task == ColonistTask.Leisure) idle++; // (at leisure it still looks for work)
        SearchStride = Math.Max(1, (idle + IdleSearchesPerTick - 1) / IdleSearchesPerTick);
        if (idle > 0)
        {
            Connectivity.Update(); // O(1) unless the world changed
            prof?.Mark(9);
            JobBoard.Update(World, Designations, Connectivity); // no-op unless something changed
            prof?.Mark(10);
        }

        Relics.Prepare(this); // what each colonist bears gives it powers
        prof?.Mark(19);
        _stepping = true;
        try
        {
            foreach (var c in _colonists) c.Tick(this);
        }
        finally
        {
            _stepping = false;
        }
        prof?.Mark(11);
        Wildlife.Tick(this); // animals graze, flee, hunt and fight (blows on colonists land now; deaths are buried below)
        Talk.Tick(this); // words in passing, and chats between the idle
        if (_dying.Count > 0) Bury();
        if (_takenOff.Count > 0)
        {
            foreach (var c in _takenOff) _colonists.Remove(c);
            _roster++;
            _takenOff.Clear();
        }
        prof?.Mark(12);
        foreach (var f in _factions)
        {
            if (!f.IsCiv)
            {
                f.Housing.Tick(this); // follows home rooms, wears fixtures, houses people
                prof?.Mark(13);
                if (NeedsEnabled) f.Society.Tick(this); // (a civilization's champions are kept by their people: no homes, settlers or families)
                prof?.Mark(14);
            }
            if (Tick % Callings.Interval == 0) Callings.Assign(this, f.Id); // its champions' callings, by the work they have done (a people's too)
            f.Folk.Tick(this); // halls: folk on the move, and (daily, with needs) their needs and tiers
            prof?.Mark(15);
            f.Guilds.Tick(this); // chartered workshops: crews from the halls work their machines
            prof?.Mark(16);
        }
        if (NeedsEnabled && Tick % Needs.Day == 0) Folk.Migrate(this); // several colonies: folk move to the better kept
        prof?.Mark(17);
        Civs.Tick(this); // computer-run civilizations: a day of theirs once a day
        prof?.Mark(18);
        Relics.Tick(this); // relics taken up, their powers at work, commissions finished
        prof?.Mark(19);
        if (World.Sky is { VeiledCount: > 0 } && Tick % SkyLookInterval == 0) LookAtTheSky();
        Scouting.Tick(this); // levy parties out scouting pick where to go next
        Exploration.Tick(this); // what each colony has seen (the fog of war)
        Chronicle.Tick(this); // a colony's founding, the folk counts its history marks
        Works.Tick(this); // works lost or taken with their rooms; scholars come and go
        Inn.Tick(this); // the mead halls' revelry, and the travellers at open inns
        Council.Tick(this); // the Wardens' musters against war bands drawing near
        Hospitals.Tick(this); // hospital beds set up, crates told what to hold
        Rites.Tick(this); // mending rites whose relic, colonist or circle is gone called off
        Relocations.Tick(this); // pieces being moved: carried along, or sent nowhere when where they go goes bad
        Courts.Tick(this); // courts furnished from their crates, their grandeur assessed
        Drawbridges.Tick(this); // raised or lowered as asked (raising waits for a clear span)
        Gates.Tick(this); // gates shut or opened as asked
        Machinery.Tick(this); // net traps draw animals to their bait and catch them
        Dowsings.Tick(this); // a reading left waiting too long is taken anyway
        prof?.Mark(20);

        if (Tick % EvictInterval == 0) EvictFar();
        prof?.Mark(23);

        // Water steps last in the tick, after everything that changes the world. With AsyncWater it computes on
        // worker threads until the next tick begins (the game draws a frame meanwhile); the outcome is the same.
        if (Tick % WaterInterval == 0)
        {
            // Only water near people steps (see Water.SetInterest): far rivers freeze until someone comes.
            _interest.Clear();
            foreach (var c in _colonists) _interest.Add(c.Position);
            Water.SetInterest(_interest, WaterInterestRadius);
            prof?.Mark(22);
            Water.BeginStep(AsyncWater);
            _waterworksDue = true;
            if (!AsyncWater) RunWaterworks();
        }
        if (prof != null) { prof.Mark(21); prof.End(Tick); }
    }

    /// <summary>Dev: when set, each <see cref="Step"/> books its phases' wall-clock time here (tools and the bench read it;
    /// nothing in the sim does).</summary>
    public TickProfile? Profile { get; set; }

    /// <summary>
    /// Let the water step run in the background between ticks (the game sets this; tests and tools step
    /// synchronously so they can read the water right after <see cref="Step"/>). Either way the results are identical.
    /// </summary>
    public bool AsyncWater { get; set; }

    /// <summary>Ticks between looks for colonists standing on sky islands no one has visited.</summary>
    public const int SkyLookInterval = 20;

    /// <summary>
    /// A colony's colonist (not a captive, not a civilization's champion) standing on an unvisited sky island, or inside its
    /// cloud, finds it: from now on it is drawn as it is, for everyone (like a breached cavern).
    /// </summary>
    private void LookAtTheSky()
    {
        var sky = World.Sky!;
        foreach (var c in _colonists)
        {
            if (c.IsCaptive || (uint)c.Faction >= (uint)_factions.Count || _factions[c.Faction].IsCiv) continue;
            var p = c.Position;
            int k = sky.IslandAt(p.X, p.Y);
            if (k < 0 || sky.Found(k) || p.Z < sky.BottomAt(p.X, p.Y) || p.Z > sky.TopAt(p.X, p.Y) + 3) continue;
            if (!World.FindIsland(k)) continue;
            Announce(Lore.Voice.Say(this, "sky_island", c.Faction, c.Id, ("name", c.Name)), c, EventKind.Good);
            if (Chronicle.First(this, c.Faction, Lore.Chronicle.Once.SkyIsland))
                Chronicle.Record(this, c, Lore.ChronicleKind.SkyIsland, "The First Step on the Clouds", $"{c.Name} was the first of {_factions[c.Faction].Name} to set foot on a sky island", 2);
            if (sky.KeepOn(k) is { } keep)
            {
                string what = keep.Describe(_factions[c.Faction].Race);
                Announce(Lore.Voice.Say(this, "keep_seen", c.Faction, c.Id, ("name", c.Name), ("what", what)), c, EventKind.Good);
                Chronicle.Record(this, c, Lore.ChronicleKind.Keep, $"The Finding of {keep.Name}", $"{c.Name} found {what} on a sky island: crumbling walls and fallen towers", 2);
            }
        }
    }

    private bool _waterworksDue;

    private void RunWaterworks()
    {
        Water.Join();
        Waterworks.Tick(Water, World, _factions.Count);
        Mist.Sample(this); // reads the falls of the step just landed
        _waterworksDue = false;
    }

    /// <summary>Standable surface tiles nearest to (x, y), spiralling outwards, one per column.</summary>
    /// <summary>Names for the colonies after the first.</summary>
    public static readonly string[] FactionNames = ["The Colony", "Ironvale", "Stonebrook", "Ashford", "Highmere", "Duskhollow", "Fernwatch", "Coldharbor"];

    /// <summary>
    /// Where colony <paramref name="f"/> of <paramref name="count"/> lands: evenly round the first colony's spawn, a quarter of
    /// the map away (at least 24 tiles), nudged to the nearest dry land.
    /// </summary>
    private (int X, int Y) OtherLanding(Procedural.Terrain terrain, int f, int count)
    {
        float r = Math.Max(24, Math.Min(World.Width, World.Depth) / 4f);
        double angle = 2 * Math.PI * (f - 1) / Math.Max(1, count - 1);
        int x = Math.Clamp((int)(terrain.SpawnX + r * Math.Cos(angle)), 4, World.Width - 5);
        int y = Math.Clamp((int)(terrain.SpawnY + r * Math.Sin(angle)), 4, World.Depth - 5);
        return FindSpawnPoints(x, y, 1, dry: true) is [var p] ? (p.X, p.Y) : (x, y);
    }

    private List<TilePos> FindSpawnPoints(int cx, int cy, int count, bool dry = false)
    {
        var result = new List<TilePos>();
        for (int r = 0; result.Count < count && r < Math.Max(World.Width, World.Depth); r++)
        for (int dy = -r; dy <= r && result.Count < count; dy++)
        for (int dx = -r; dx <= r && result.Count < count; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue; // ring only
            int x = cx + dx, y = cy + dy;
            if (!World.InBounds(x, y, 0)) continue;
            var p = new TilePos(x, y, World.GroundLevel(x, y) + 1); // on the land, under any sky island (vines lead up)
            if (Movement.IsStandable(World, p) && (!dry || Water.MassAt(p) < Fluids.Water.MinMass)) result.Add(p);
        }
        return result;
    }
}

public sealed partial class ColonySim
{
    // ---- Snapshot (see Net.Snapshot) ----------------------------------------------------------------------

    /// <summary>
    /// Brings the game to a state a snapshot holds completely: water finished, queued commands applied, every
    /// colonist puts down what it was doing (claims released, loads dropped), containers compacted (their order no
    /// longer depends on history), connectivity brought up to date and the job board rebuilt from scratch. A loaded
    /// snapshot ends up in exactly this state, so both go on alike.
    /// </summary>
    public void Settle()
    {
        WaitForWater();
        Water.Join();
        Commands.Flush();
        foreach (var c in _colonists) c.Settle(this);
        Water.Join();
        Designations.Settle();
        Stockpiles.Settle();
        Farms.Settle();
        Items.Settle();
        Rooms.Settle();
        Constructions.Settle();
        Water.Settle();
        foreach (var f in _factions) f.Housing.Settle();
        foreach (var f in _factions) f.Folk.Settle();
        Hospitals.Settle();
        Rites.Settle();
        Relocations.Settle();
        Dowsings.Settle();
        Gates.Settle();
        Machinery.Settle();
        Courts.Settle();
        Waterworks.Settle();
        Trades.Settle();
        Conveyors.Settle();
        Wildlife.Settle();
        _reservedStudents.Clear();
        RebuildDerived(fresh: false);
    }

    /// <summary>The derived maps, as a loaded snapshot makes them. Connectivity is labelled from scratch only when loading
    /// (<paramref name="fresh"/>): kept up to date it is already exactly what labelling from scratch gives (a function of
    /// the tiles: see <see cref="Navigation.Connectivity"/>; ConnectivityTests checks it after play), and labelling a big
    /// map from scratch, its evicted chunks made again to be read, was most of an autosave (a second on 2048).</summary>
    private void RebuildDerived(bool fresh)
    {
        foreach (var f in _factions) f.Folk.Relink(this); // who serves whom, and what monuments give each room
        if (fresh) Connectivity.Reset();
        JobBoard.Reset();
        Connectivity.Update();
        JobBoard.Update(World, Designations, Connectivity);
    }

    /// <summary>Writes the whole state (settled: see <see cref="Settle"/>). Reads only, so it may run on another thread while
    /// nothing steps or changes the sim; <paramref name="progress"/> hears how far it has got (0 to 1, roughly by time).</summary>
    internal void SnapSave(BinaryWriter w, Action<float>? progress = null)
    {
        progress?.Invoke(0f);
        Net.SnapIO.Section(w, "world"); World.SnapSave(w);
        progress?.Invoke(0.02f);
        Net.SnapIO.Section(w, "flora"); Flora.SnapSave(w);
        progress?.Invoke(0.12f); // (flora: plants in bulk)
        Net.SnapIO.Section(w, "items"); Items.SnapSave(w);
        Net.SnapIO.Section(w, "orders"); Designations.SnapSave(w);
        Net.SnapIO.Section(w, "stockpiles"); Stockpiles.SnapSave(w);
        Net.SnapIO.Section(w, "farms"); Farms.SnapSave(w);
        Net.SnapIO.Section(w, "rooms"); Rooms.SnapSave(w);
        Net.SnapIO.Section(w, "blueprints"); Constructions.SnapSave(w);
        Net.SnapIO.Section(w, "waterworks"); Waterworks.SnapSave(w);
        progress?.Invoke(0.14f);
        Net.SnapIO.Section(w, "water"); Water.SnapSave(w, progress == null ? null : done => progress(0.14f + 0.7f * done)); // (most of it)
        progress?.Invoke(0.86f); // (the rest, then the last pieces compressed)
        Net.SnapIO.Section(w, "colonists");
        w.Write(_colonists.Count);
        foreach (var c in _colonists) c.SnapSave(w);
        Net.SnapIO.Section(w, "factions");
        w.Write(_factions.Count);
        foreach (var f in _factions)
        {
            w.Write(f.Name);
            w.Write(f.Landing.HasValue);
            if (f.Landing is { } l) Net.SnapIO.Write(w, l);
            w.Write(f.MagisterArrived);
            w.Write(f.Player);
            w.Write(f.PlayerKey);
            w.Write((byte)(f.Race | (f.RaceChosen ? 0x80 : 0))); // high bit: the side is chosen
            f.Banner.Write(w); // version 62
            f.Society.SnapSave(w);
            f.Housing.SnapSave(w);
            f.Folk.SnapSave(w);
        }
        Net.SnapIO.Section(w, "regrowth"); Regrowth.SnapSave(w);
        Net.SnapIO.Section(w, "forest"); Reforestation.SnapSave(w, this); // version 44
        Net.SnapIO.Section(w, "trades"); Trades.SnapSave(w);
        Net.SnapIO.Section(w, "mist"); Mist.SnapSave(w);
        Net.SnapIO.Section(w, "conveyors"); Conveyors.SnapSave(w);
        Net.SnapIO.Section(w, "civs"); Civs.SnapSave(w);
        Net.SnapIO.Section(w, "relics"); Relics.SnapSave(w);
        Net.SnapIO.Section(w, "sky"); SnapSaveSky(w); // version 47
        Net.SnapIO.Section(w, "animals"); Wildlife.SnapSave(w); // version 49
        Net.SnapIO.Section(w, "explored"); Exploration.SnapSave(w); // version 52
        Net.SnapIO.Section(w, "scouting"); Scouting.SnapSave(w); // version 53
        Net.SnapIO.Section(w, "chronicle"); Chronicle.SnapSave(w); // version 60
        Net.SnapIO.Section(w, "works"); Works.SnapSave(w); // version 61
        Net.SnapIO.Section(w, "epithets"); Epithets.SnapSave(w); // version 62
        Net.SnapIO.Section(w, "ways"); Ways.SnapSave(w); // version 63
        Net.SnapIO.Section(w, "council"); Council.SnapSave(w); // version 65
        Net.SnapIO.Section(w, "faith"); Faith.SnapSave(w); // version 66
        Net.SnapIO.Section(w, "inn"); Inn.SnapSave(w); // version 68
        Net.SnapIO.Section(w, "hospitals"); Hospitals.SnapSave(w); // version 72
        Net.SnapIO.Section(w, "rites"); Rites.SnapSave(w); // version 73
        Net.SnapIO.Section(w, "statues"); Statues.SnapSave(w); // version 71
        Net.SnapIO.Section(w, "relocations"); Relocations.SnapSave(w); // version 77
        Net.SnapIO.Section(w, "courts"); Courts.SnapSave(w); // version 78
        Net.SnapIO.Section(w, "nobility"); Nobility.SnapSave(w); // version 78
        Net.SnapIO.Section(w, "drawbridges"); Drawbridges.SnapSave(w); // version 82
        Net.SnapIO.Section(w, "dowsings"); Dowsings.SnapSave(w); // version 83
        Net.SnapIO.Section(w, "gates"); Gates.SnapSave(w); // version 84
        Net.SnapIO.Section(w, "machinery"); Machinery.SnapSave(w); // version 85
        Net.SnapIO.Section(w, "engravings"); Engravings.SnapSave(w); // version 92
        Net.SnapIO.Section(w, "sim");
        w.Write(Tick); w.Write(PathSearches); w.Write(CaveInCount); w.Write(ItemsProduced); w.Write(ColonistsEver);
        w.Write(_families); w.Write(_eventRoomsVersion); w.Write(_waterworksDue); w.Write(NeedsEnabled); w.Write(Deaths);
        w.Write(_recentCaveIns.Count);
        foreach (var c in _recentCaveIns) { Net.SnapIO.Write(w, c.Origin); w.Write(c.Tiles); w.Write(c.Drop); w.Write(c.Tick); }
        w.Write(_events.Count);
        foreach (var e in _events)
        {
            w.Write(e.Tick); w.Write(e.Text); w.Write(e.Faction);
            w.Write((byte)e.Kind); w.Write(e.Subject); w.Write(e.At.HasValue); // version 53
            if (e.At is { } at) Net.SnapIO.Write(w, at);
            w.Write(e.Party); // version 76
        }
        w.Write(DevMode); w.Write(DevInstantOrders);
        var struck = _struck.OrderBy(k => k.Faction).ThenBy(k => k.Mineral).ThenBy(k => k.Z).ThenBy(k => k.Y).ThenBy(k => k.X).ToList(); // version 82: the lodes struck
        w.Write(struck.Count);
        foreach (var k in struck) { w.Write(k.Faction); w.Write((byte)k.Mineral); w.Write(k.X); w.Write(k.Y); w.Write(k.Z); }
        Net.SnapIO.Section(w, "end");
    }


    /// <summary>The sky islands found (their ids; the islands themselves come back with the world).</summary>
    private void SnapSaveSky(BinaryWriter w)
    {
        var found = World.Sky?.FoundIslands().ToList() ?? [];
        w.Write(found.Count);
        foreach (int k in found) w.Write(k);
    }

    private void SnapLoadSky(BinaryReader r)
    {
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            int k = r.ReadInt32();
            World.Sky?.MarkFound(k);
        }
    }
    /// <summary>Reads past the wild creatures snapshots before 31 hold (nests and the creatures out walking).</summary>
    private static void SkipWildlife(BinaryReader r)
    {
        r.ReadBytes(6 * 4); // next ids, slain, destroyed, version, nest cap
        int nests = r.ReadInt32();
        // A nest: id, kind, entrance, population, out, health, founded, awake, crowded, 16 grudges, 4 timers, emerge.
        for (int i = 0; i < nests; i++) r.ReadBytes(4 + 4 + 12 + 4 + 4 + 4 + 8 + 1 + 8 + 16 * 8 + 4 * 8 + 4 + 1 + 8);
        int creatures = r.ReadInt32();
        // A creature: id, kind, position, health, nest, mode, timer, cooldown, grudges, last strike.
        for (int i = 0; i < creatures; i++) r.ReadBytes(4 + 4 + 12 + 4 + 4 + 1 + 4 + 4 + 8 + 8);
    }

    /// <summary>A sim from a snapshot body, over the regenerated <paramref name="world"/> (see <see cref="Net.Snapshot.Load"/>).</summary>
    internal static ColonySim SnapLoad(BinaryReader r, VoxelWorld world, Terrain? terrain)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var times = new List<string>();
        void Lap(string what) { times.Add($"{what} {clock.ElapsedMilliseconds}"); clock.Restart(); }
        Net.SnapIO.Section(r, "world"); world.SnapLoad(r);
        Lap("world");
        var sim = new ColonySim(world) { Terrain = terrain };
        Lap("sim");
        Net.SnapIO.Section(r, "flora"); sim.Flora.SnapLoad(r);
        Lap("flora");
        Net.SnapIO.Section(r, "items"); sim.Items.SnapLoad(r);
        Net.SnapIO.Section(r, "orders"); sim.Designations.SnapLoad(r);
        Net.SnapIO.Section(r, "stockpiles"); sim.Stockpiles.SnapLoad(r);
        Net.SnapIO.Section(r, "farms"); sim.Farms.SnapLoad(r);
        Net.SnapIO.Section(r, "rooms"); sim.Rooms.SnapLoad(r);
        Net.SnapIO.Section(r, "blueprints"); sim.Constructions.SnapLoad(r);
        Net.SnapIO.Section(r, "waterworks"); sim.Waterworks.SnapLoad(r);
        Lap("items to waterworks");
        Net.SnapIO.Section(r, "water"); sim.Water.SnapLoad(r, terrain);
        Lap("water");
        Net.SnapIO.Section(r, "colonists");
        int nc = r.ReadInt32();
        var spouses = new List<(Colonist, int)>();
        var byId = new Dictionary<int, Colonist>();
        for (int i = 0; i < nc; i++)
        {
            var (c, spouse) = Colonist.SnapLoad(r);
            sim._colonists.Add(c);
            sim._roster++;
            byId[c.Id] = c;
            spouses.Add((c, spouse));
        }
        foreach (var (c, spouse) in spouses) c.Spouse = spouse >= 0 ? byId[spouse] : null;
        foreach (var c in sim._colonists) c.LinkVehicle(byId); // drivers back in their machines
        Net.SnapIO.Section(r, "factions");
        int nf = r.ReadInt32();
        for (int i = 0; i < nf; i++)
        {
            string name = r.ReadString();
            TilePos? landing = r.ReadBoolean() ? Net.SnapIO.ReadPos(r) : null;
            var f = i == 0 ? sim._factions[0] : sim.AddFaction(name);
            f.Name = name;
            f.Landing = landing;
            f.MagisterArrived = r.ReadBoolean();
            if (!Net.SnapIO.Before(14)) { f.Player = r.ReadString(); f.PlayerKey = r.ReadString(); }
            if (!Net.SnapIO.Before(22)) { int race = r.ReadByte(); f.Race = race & 0x7f; f.RaceChosen = (race & 0x80) != 0; }
            if (!Net.SnapIO.Before(62)) f.Banner = Lore.Banner.Read(r);
            f.Society.SnapLoad(r);
            f.Housing.SnapLoad(r, sim.Rooms, byId);
            if (!Net.SnapIO.Before(18)) f.Folk.SnapLoad(r, sim.Rooms);
        }
        if (Net.SnapIO.Before(31)) { Net.SnapIO.Section(r, "wildlife"); SkipWildlife(r); } // the wild creatures older saves hold
        if (!Net.SnapIO.Before(3)) { Net.SnapIO.Section(r, "regrowth"); sim.Regrowth.SnapLoad(r); }
        if (!Net.SnapIO.Before(44)) { Net.SnapIO.Section(r, "forest"); sim.Reforestation.SnapLoad(r); }
        if (!Net.SnapIO.Before(4)) { Net.SnapIO.Section(r, "trades"); sim.Trades.SnapLoad(r); }
        if (!Net.SnapIO.Before(11)) { Net.SnapIO.Section(r, "mist"); sim.Mist.SnapLoad(r); }
        if (!Net.SnapIO.Before(15)) { Net.SnapIO.Section(r, "conveyors"); sim.Conveyors.SnapLoad(r); }
        if (!Net.SnapIO.Before(27)) { Net.SnapIO.Section(r, "civs"); sim.Civs.SnapLoad(r, sim); }
        if (!Net.SnapIO.Before(41)) { Net.SnapIO.Section(r, "relics"); sim.Relics.SnapLoad(r); } // (relics: snapshot 41)
        if (!Net.SnapIO.Before(47)) { Net.SnapIO.Section(r, "sky"); sim.SnapLoadSky(r); } // (islands found: snapshot 47)
        if (!Net.SnapIO.Before(49)) { Net.SnapIO.Section(r, "animals"); sim.Wildlife.SnapLoad(r); } // (land animals: snapshot 49)
        if (!Net.SnapIO.Before(52)) { Net.SnapIO.Section(r, "explored"); sim.Exploration.SnapLoad(r, sim.World); } // (what colonies have seen: snapshot 52)
        if (!Net.SnapIO.Before(55)) { Net.SnapIO.Section(r, "scouting"); sim.Scouting.SnapLoad(r); } // (scouting parties: snapshot 55)
        if (!Net.SnapIO.Before(60)) { Net.SnapIO.Section(r, "chronicle"); sim.Chronicle.SnapLoad(r); } // (the chronicle: snapshot 60)
        if (!Net.SnapIO.Before(61)) { Net.SnapIO.Section(r, "works"); sim.Works.SnapLoad(r); } // (tomes, art, songs, scholars: snapshot 61)
        if (!Net.SnapIO.Before(62)) { Net.SnapIO.Section(r, "epithets"); sim.Epithets.SnapLoad(r); } // (who slew whom: snapshot 62)
        if (!Net.SnapIO.Before(63)) { Net.SnapIO.Section(r, "ways"); sim.Ways.SnapLoad(r); } // (customs: snapshot 63)
        else if (!Net.SnapIO.Before(60)) sim.Chronicle.WitnessOld(sim); // (who remembers what: everyone who had joined)
        if (!Net.SnapIO.Before(65)) { Net.SnapIO.Section(r, "council"); sim.Council.SnapLoad(r); } // (the council: snapshot 65)
        if (!Net.SnapIO.Before(66)) { Net.SnapIO.Section(r, "faith"); sim.Faith.SnapLoad(r); } // (faith: snapshot 66; older worlds roll a pantheon on their next day)
        if (!Net.SnapIO.Before(68)) { Net.SnapIO.Section(r, "inn"); sim.Inn.SnapLoad(r); } // (the inn: snapshot 68)
        if (!Net.SnapIO.Before(72)) { Net.SnapIO.Section(r, "hospitals"); sim.Hospitals.SnapLoad(r); sim.Hospitals.Loaded(sim); } // (hospitals: snapshot 72)
        if (!Net.SnapIO.Before(73)) { Net.SnapIO.Section(r, "rites"); sim.Rites.SnapLoad(r); } // (mending rites: snapshot 73)
        if (!Net.SnapIO.Before(71)) { Net.SnapIO.Section(r, "statues"); sim.Statues.SnapLoad(r); } // (statues: snapshot 71)
        if (!Net.SnapIO.Before(77)) { Net.SnapIO.Section(r, "relocations"); sim.Relocations.SnapLoad(r); sim.Relocations.Loaded(sim); } // (moving furniture: snapshot 77)
        if (!Net.SnapIO.Before(78)) { Net.SnapIO.Section(r, "courts"); sim.Courts.SnapLoad(r); sim.Courts.Loaded(sim); Net.SnapIO.Section(r, "nobility"); sim.Nobility.SnapLoad(r); } // (courts and nobles: snapshot 78)
        if (!Net.SnapIO.Before(82)) { Net.SnapIO.Section(r, "drawbridges"); sim.Drawbridges.SnapLoad(r); } // (drawbridges: snapshot 82)
        if (!Net.SnapIO.Before(83)) { Net.SnapIO.Section(r, "dowsings"); sim.Dowsings.SnapLoad(r); } // (dowsings: snapshot 83)
        if (!Net.SnapIO.Before(84)) { Net.SnapIO.Section(r, "gates"); sim.Gates.SnapLoad(r); } // (gates: snapshot 84)
        if (!Net.SnapIO.Before(85)) { Net.SnapIO.Section(r, "machinery"); sim.Machinery.SnapLoad(r); } // (consoles and net traps: snapshot 85)
        if (!Net.SnapIO.Before(92)) { Net.SnapIO.Section(r, "engravings"); sim.Engravings.SnapLoad(r); } // (engravings: snapshot 92)
        Net.SnapIO.Section(r, "sim");
        sim.Tick = r.ReadInt64(); sim.PathSearches = r.ReadInt64(); sim.CaveInCount = r.ReadInt32(); sim.ItemsProduced = r.ReadInt64();
        sim.ColonistsEver = r.ReadInt32(); sim._families = r.ReadInt32(); sim._eventRoomsVersion = r.ReadInt32();
        sim._waterworksDue = r.ReadBoolean(); sim.NeedsEnabled = r.ReadBoolean(); sim.Deaths = r.ReadInt32();
        int ncv = r.ReadInt32();
        for (int i = 0; i < ncv; i++) sim._recentCaveIns.Add(new CaveIn(Net.SnapIO.ReadPos(r), r.ReadInt32(), r.ReadInt32(), r.ReadInt64()));
        int ne = r.ReadInt32();
        for (int i = 0; i < ne; i++)
        {
            var e = new SimEvent(r.ReadInt64(), r.ReadString(), r.ReadInt32());
            if (!Net.SnapIO.Before(56)) // (each event's kind, subject and place: snapshot 56)
            {
                var kind = (EventKind)r.ReadByte();
                int subject = r.ReadInt32();
                e = e with { Kind = kind, Subject = subject, At = r.ReadBoolean() ? Net.SnapIO.ReadPos(r) : null };
            }
            if (!Net.SnapIO.Before(76)) e = e with { Party = r.ReadInt32() }; // (the other side it concerns: snapshot 76)
            sim._events.Add(e);
        }
        if (!Net.SnapIO.Before(10)) { sim.DevMode = r.ReadBoolean(); sim.DevInstantOrders = r.ReadBoolean(); }
        if (!Net.SnapIO.Before(82))
            for (int n = r.ReadInt32(); n > 0; n--) sim._struck.Add((r.ReadInt32(), (TileType)r.ReadByte(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
        Net.SnapIO.Section(r, "end");
        Lap("colonists to end");
        foreach (var c in sim._colonists) { c.RefreshLoaded(sim); c.FillNewSkills(sim); } // bodies worked out against their races (factions now known); skills added since the save
        sim.RebuildDerived(fresh: true);
        Lap("connectivity + jobs");
        sim.Exploration.BeginAll(sim); // a save from before the fog of war: each colony has seen round its people
        Net.Snapshot.LastTimings = string.Join(", ", times) + " ms";
        return sim;
    }
}

/// <summary>
/// Something worth telling the player: when, what, and which colony it concerns (-1: everyone); what kind of news it is
/// (so the game can tell a raid from a birth without reading the words), who it is about (a colonist's id, -1: nobody)
/// and where it happened (null: nowhere in particular), and the other side it concerns (<c>Party</c>: a people's or another
/// colony's faction id, -1: none; a people's envoy names its people). The game draws its alerts and letters from these: a
/// click goes to the subject and opens Inspect on them (else to the place), and a party that is a people can be shown.
/// </summary>
public readonly record struct SimEvent(long Tick, string Text, int Faction = -1, EventKind Kind = EventKind.News, int Subject = -1, TilePos? At = null, int Party = -1);

/// <summary>
/// What kind of news a <see cref="SimEvent"/> is. News, Good and Bad are passing word; the rest are the big events the
/// game raises as letters (a raid, a death, an envoy at the gate...). Saved as a byte: add new kinds at the end.
/// </summary>
public enum EventKind : byte
{
    /// <summary>Plain word of the world (a caravan sets out, a far-off site is founded).</summary>
    News,
    /// <summary>Good news (a birth, a graduation, a wedding, a colonist back on their feet).</summary>
    Good,
    /// <summary>A worry that is not yet a disaster (a colonist miserable, a hall falling back, a keeper lost).</summary>
    Bad,
    /// <summary>Someone new joins the colony (settlers, a wandering champion, a Magister).</summary>
    Arrival,
    /// <summary>One of the colony's people died.</summary>
    Death,
    /// <summary>One of the colony's people was struck down.</summary>
    Downed,
    /// <summary>A threat is coming for the colony (war declared, a war band or siege, a raiding pack).</summary>
    Raid,
    /// <summary>One of the colony's people is attacked (a beast charges, a starving pack falls on someone).</summary>
    Attack,
    /// <summary>An envoy or a trade offer waits for the colony's answer, or a gift arrives.</summary>
    Envoy,
    /// <summary>A trade agreed or completed.</summary>
    Trade,
    /// <summary>The colony lost something: people left, a hall was sacked or taken, folk defected.</summary>
    Loss,
    /// <summary>One of the colony's people was taken captive.</summary>
    Captive,
    /// <summary>A relic was made or revealed a power.</summary>
    Relic,
}
