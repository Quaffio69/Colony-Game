using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.World;
using Colony.Core.Navigation;

namespace Colony.Core.Orders;

/// <summary>Things built in a single world cell outside rooms.</summary>
public enum StructureKind : byte
{
    /// <summary>A solid stone wall: dams, canal sides, embankments.</summary>
    Wall,
    /// <summary>Turns water flowing through its cell into power.</summary>
    WaterWheel,
    /// <summary>Lifts water from its cell to the cell ahead and one level up, using power.</summary>
    Pump,
    /// <summary>A thin wall on a cell edge (see <see cref="EdgeInfo"/>): rooms keep their floor; walls, dams.</summary>
    EdgeWall,
    /// <summary>A door on a cell edge: walkers pass, water too.</summary>
    Door,
    /// <summary>A window on a cell edge: lets in light, stops walkers and water.</summary>
    Window,
    /// <summary>A floor laid over a cell's ground (plank, flagstone, tiles).</summary>
    Floor,
    /// <summary>A roof over a cell (thatch, shingle, slate, clay tile).</summary>
    Roof,
    /// <summary>Warehouse shelving on a stockpile cell, rising up to three levels: holds several stacks (see <see cref="Stockpiles.Racks"/>).</summary>
    Rack,
    /// <summary>A built floor over open air (an upper storey): the cell becomes a <see cref="TileType.Deck"/> with a floor of
    /// <see cref="Blueprint.Material"/>. Built from the cell below.</summary>
    Deck,
    /// <summary>A built stair (<see cref="Blueprint.Material"/> = its <see cref="TileType"/>): from its own floor, or from the
    /// stair below it.</summary>
    Stair,
    /// <summary>One tile of a conveyor belt (<see cref="Transport.Conveyors"/>; <see cref="Blueprint.Material"/>: a tile or its
    /// drive). <see cref="Blueprint.Target"/> is the tile, <see cref="Blueprint.Cell"/> the ground it is built from.</summary>
    Conveyor,
    /// <summary>A statue (<see cref="Lore.Statues"/>): <see cref="Blueprint.Material"/> is <see cref="Lore.Statues.Code"/> (its stuff and
    /// size); carved by a builder, who trains Artistry.</summary>
    Statue,
    /// <summary>A coal boiler: burns charcoal haulers bring it for power (<see cref="Fluids.Boiler"/>).</summary>
    Boiler,
    /// <summary>A magma boiler: power always, from the deep heat near the bedrock (<see cref="Fluids.Waterworks.DeepHeat"/>).</summary>
    MagmaBoiler,
    /// <summary>A length of pipe: a pump beside it sends its water along the pipe to the far end (<see cref="Fluids.Waterworks.PipeEnd"/>).</summary>
    Pipe,
    /// <summary>A drawbridge hinged on a bank, its span reaching across the gap ahead (<see cref="Drawbridges"/>; facing: which way).</summary>
    Drawbridge,
    /// <summary>A console of gears: works the machinery linked to it from afar (<see cref="Machinery"/>).</summary>
    Console,
    /// <summary>A net trap of gears and rope, baited with meat (<see cref="Machinery"/>; <see cref="Blueprint.Material"/>: the stage).</summary>
    Trap,
}

/// <summary>A structure waiting for its material and a builder.</summary>
public sealed class Blueprint
{
    /// <summary>Where its materials are brought and the builder works from (for most kinds, the cell it is built in).</summary>
    public required TilePos Cell { get; init; }
    /// <summary>The cell it is built in: <see cref="Cell"/>, except for decks and stairs built from the cell below.</summary>
    public TilePos Target { get => _target ?? Cell; init => _target = value; }
    private readonly TilePos? _target;
    /// <summary>Built somewhere other than where its materials go.</summary>
    public bool Remote => _target is { } t && t != Cell;
    public required StructureKind Kind { get; init; }
    /// <summary>The colony that planned it: its haulers supply it, its builders build it.</summary>
    public int Faction { get; init; }
    /// <summary>0..3: +x, +y, -x, -y (which way a pump pushes, or a wheel's axle runs).</summary>
    public int Facing { get; internal set; }
    public BuildCost Cost => Constructions.Cost(Kind, Material);
    /// <summary>For edge pieces: the cell owning the edge and its side (<see cref="EdgeInfo.East"/>/<see cref="EdgeInfo.North"/>);
    /// <see cref="Cell"/> is then the site beside it where materials are brought. Side -1: a whole-cell structure.</summary>
    public TilePos EdgeCell { get; init; }
    public int Side { get; init; } = -1;
    /// <summary>Wall material (<see cref="WallMaterials"/>) of an edge piece: what a wall costs, how any piece looks.</summary>
    public int Material { get; init; }
    public bool IsEdge => Side >= 0;
    public bool IsCover => Kind is StructureKind.Floor or StructureKind.Roof;
    /// <summary>Colonist building it (-1 = nobody).</summary>
    public int BuilderId { get; internal set; } = -1;
    public bool Removed { get; internal set; }
}

/// <summary>
/// Single-cell structure blueprints (walls, water wheels, pumps). Like room parts: haulers deliver the cost
/// onto the cell as an ordinary pile, a builder (Designations labor) uses it up and the structure appears
/// (see <see cref="ColonySim.CompleteConstruction"/>). Walls stack: a wall can go on a wall blueprint below,
/// whose cell becomes a floor once built, so dams rise level by level. Deterministic order (placement order).
/// </summary>
public sealed class Constructions
{
    private readonly VoxelWorld _world;
    private readonly Dictionary<TilePos, Blueprint> _byCell = new();
    private readonly List<Blueprint> _order = new();

    public Constructions(VoxelWorld world) => _world = world;

    public int Version { get; private set; }
    /// <summary>Something about a blueprint changed in place (a statue turned): views redraw.</summary>
    internal void Touch() => Version++;
    public int Count => _order.Count;
    public IReadOnlyList<Blueprint> All => _order;
    public Blueprint? At(TilePos p) => _byCell.GetValueOrDefault(p);
    /// <summary>Whether a blueprint is built in this cell or has its materials brought here (an edge or cover piece, a deck
    /// or stair from below): goods lying here may be its materials, so nobody gathers them up as loose.</summary>
    public bool Holds(TilePos p) => _byCell.ContainsKey(p) || _bySite.ContainsKey(p);

    /// <summary>Units of <paramref name="type"/> the blueprints whose materials are brought to this cell cost in all.</summary>
    public int Wanted(TilePos p, ItemType type)
    {
        int n = 0;
        if (_byCell.TryGetValue(p, out var own) && own.Cell == p && own.Cost.Material == type) n += own.Cost.Count;
        if (_bySite.TryGetValue(p, out var here))
            foreach (var bp in here)
                if (bp.Cost.Material == type) n += bp.Cost.Count;
        return n;
    }

    /// <summary>Cells already taken by a built structure (set by <see cref="ColonySim"/>).</summary>
    public Func<TilePos, bool>? IsOccupied { get; set; }

    public static BuildCost Cost(StructureKind kind, int material = 0) => kind switch
    {
        StructureKind.Wall => new BuildCost(ItemType.Stone, 1),
        StructureKind.WaterWheel => new BuildCost(ItemType.Plank, 6),
        StructureKind.Pump => new BuildCost(ItemType.Plank, 8),
        StructureKind.Boiler => new BuildCost(Catalog.Item("bricks"), 10),
        StructureKind.MagmaBoiler => new BuildCost(Catalog.Item("iron_ingot"), 8),
        StructureKind.Pipe => new BuildCost(ItemType.Plank, 1),
        StructureKind.Drawbridge => Drawbridges.LaneCost(material), // (0: one planned before lanes, 16 planks)
        StructureKind.Console => Machinery.ConsoleCost(),
        StructureKind.Trap => Machinery.TrapCost(material),
        StructureKind.EdgeWall => new BuildCost(Catalog.Item(WallMaterials.All[WallMaterials.Clamp(material)].Item), 1),
        StructureKind.Door => Gates.IsCode(material) ? Gates.EdgeCost(material) : new BuildCost(ItemType.Plank, 2), // a cell of a gate, or a plain door
        StructureKind.Window => new BuildCost(Catalog.Item("glass"), 1),
        StructureKind.Floor => new BuildCost(Catalog.Item(FloorMaterials.All[Math.Clamp(material, 1, FloorMaterials.Count - 1)].Item), 1),
        StructureKind.Rack => new BuildCost(ItemType.Plank, RackPlanksPerLevel * Math.Clamp(material, 1, Stockpiles.MaxRackLevels)), // material = its levels
        StructureKind.Deck => new BuildCost(Catalog.Item(FloorMaterials.All[Math.Clamp(material, 1, FloorMaterials.Count - 1)].Item), DeckCost),
        StructureKind.Stair => new BuildCost(ItemType.Plank, StairPlanks),
        StructureKind.Conveyor => material == ConveyorDrive ? new BuildCost(Catalog.Item("wooden_gears"), 1) : new BuildCost(ItemType.Plank, 1),
        StructureKind.Statue => StatueCost(material),
        _ => new BuildCost(Catalog.Item(RoofMaterials.All[Math.Clamp(material, 1, RoofMaterials.Count - 1)].Item), 1),
    };

    public static int BuildTicks(StructureKind kind) => (int)(Balance.StructureBuildScale * kind switch
    {
        StructureKind.Wall => 50,
        StructureKind.EdgeWall => 40,
        StructureKind.Floor => 30,
        StructureKind.Roof => 45,
        StructureKind.Door or StructureKind.Window => 80,
        StructureKind.Rack => 90,
        StructureKind.Deck => 50,
        StructureKind.Stair => 90,
        StructureKind.Conveyor => Balance.ConveyorTileTicks,
        StructureKind.Statue => Balance.StatueTicks,
        _ => 120,
    });

    /// <summary>Build time of a conveyor tile: its drive (the gears) takes longer than a plank tile.</summary>
    public static int BuildTicks(Blueprint bp) =>
        bp.Kind == StructureKind.Conveyor && bp.Material == ConveyorDrive ? (int)(Balance.StructureBuildScale * Balance.ConveyorDriveTicks)
        : IsGarnish(bp) ? (int)(Balance.StructureBuildScale * Balance.StatueGemTicks)
        : bp.Kind == StructureKind.Statue && Lore.Statues.Decode(bp.Material).Size == Lore.StatueSize.Grand ? (int)(Balance.StructureBuildScale * Balance.StatueGrandTicks)
        : bp.Kind == StructureKind.Drawbridge ? (int)(Balance.StructureBuildScale * Drawbridges.LaneTicks(bp.Material))
        : bp.Kind == StructureKind.Trap ? (int)(Balance.StructureBuildScale * Machinery.TrapTicks(bp.Material))
        : bp.Kind == StructureKind.Door && Gates.IsCode(bp.Material) && (bp.Material & EdgeInfo.DoorBands) != 0 ? (int)(Balance.StructureBuildScale * 40) // banded wood's bands
        : BuildTicks(bp.Kind);

    /// <summary>A conveyor tile's <see cref="Blueprint.Material"/>: a belt tile (a plank) or the belt's first tile, its drive
    /// or splitter (wooden gears).</summary>
    public const int ConveyorTile = 0, ConveyorDrive = 1;

    /// <summary>Piles a structure keeps where they lie (a conveyor's hopper holding what its belt carries; set by <see cref="ColonySim"/>).</summary>
    public Func<TilePos, ItemType, bool>? Keeps { get; set; }

    /// <summary>Plans one tile of a conveyor belt (the belt itself is <see cref="Transport.Conveyors"/>'): built in
    /// <paramref name="tile"/> from <paramref name="site"/>, where its material goes.</summary>
    internal Blueprint PlaceConveyor(TilePos tile, TilePos site, int material, int faction) =>
        AddRemote(new Blueprint { Cell = site, Target = tile, Kind = StructureKind.Conveyor, Material = material, Faction = faction });

    /// <summary>Planks a storage rack costs per level it rises.</summary>
    public const int RackPlanksPerLevel = 3;
    /// <summary>Items of its floor material a deck costs (it needs joists under the boards, so more than a laid floor).</summary>
    public const int DeckCost = 2;
    /// <summary>Planks a built stair costs per level.</summary>
    public const int StairPlanks = 3;

    /// <summary>Stockpile cells (set by <see cref="ColonySim"/>): racks only go on them.</summary>
    public Func<TilePos, bool>? IsStorage { get; set; }

    public static string Name(StructureKind kind) => kind switch
    {
        StructureKind.Wall => "Stone block",
        StructureKind.WaterWheel => "Water wheel",
        StructureKind.Pump => "Pump",
        StructureKind.Boiler => "Coal boiler",
        StructureKind.MagmaBoiler => "Magma boiler",
        StructureKind.Pipe => "Pipe",
        StructureKind.Drawbridge => "Drawbridge",
        StructureKind.Console => "Console",
        StructureKind.Trap => "Net trap",
        StructureKind.EdgeWall => "Wall",
        StructureKind.Door => "Door",
        StructureKind.Floor => "Floor",
        StructureKind.Roof => "Roof",
        StructureKind.Rack => "Storage rack",
        StructureKind.Deck => "Upper floor",
        StructureKind.Stair => "Stairs",
        StructureKind.Conveyor => "Conveyor",
        StructureKind.Statue => "Statue",
        _ => "Window",
    };

    /// <summary>
    /// Someone can stand here now, or will once a planned deck or stair in it is built: upper walls, roofs and the decks
    /// above are planned on it, and their materials wait until it is built (haulers only deliver to cells they can reach).
    /// </summary>
    public bool WillStand(TilePos cell) =>
        Navigation.Movement.IsStandable(_world, cell) || At(cell) is { Kind: StructureKind.Deck or StructureKind.Stair };

    public static bool IsEdgeKind(StructureKind kind) => kind is StructureKind.EdgeWall or StructureKind.Door or StructureKind.Window;

    public static EdgeKind EdgeKindOf(StructureKind kind) => kind switch
    {
        StructureKind.EdgeWall => EdgeKind.Wall,
        StructureKind.Door => EdgeKind.Door,
        _ => EdgeKind.Window,
    };

    // ---- Edge pieces: thin walls, doors, windows -------------------------------------------------------

    private readonly Dictionary<(TilePos, int), Blueprint> _byEdge = new();

    public Blueprint? EdgeAt(TilePos cell, int side) => _byEdge.GetValueOrDefault((cell, side));

    /// <summary>The cell beside an edge where its materials go: whichever of its two cells has floor (its own first).</summary>
    public TilePos? SiteOf(TilePos cell, int side)
    {
        var other = side == EdgeInfo.East ? cell.Offset(1, 0, 0) : cell.Offset(0, 1, 0);
        if (WillStand(cell)) return cell;
        if (_world.InBounds(other) && WillStand(other)) return other;
        return null;
    }

    /// <summary>Why a wall, door or window can't go on this edge, or null if it can.</summary>
    public string? CanPlaceEdge(StructureKind kind, TilePos cell, int side)
    {
        if (!IsEdgeKind(kind) || side is not (EdgeInfo.East or EdgeInfo.North)) return "not an edge piece";
        if (!_world.InBounds(cell) || cell.Z <= 0) return "outside the world";
        var other = side == EdgeInfo.East ? cell.Offset(1, 0, 0) : cell.Offset(0, 1, 0);
        if (!_world.InBounds(other)) return "at the edge of the world";
        if (TileInfo.IsSolid(_world.Get(cell)) && TileInfo.IsSolid(_world.Get(other))) return "solid on both sides";
        if (SiteOf(cell, side) is null) return "needs floor on one side";
        if (_byEdge.ContainsKey((cell, side))) return "something is already planned here";
        var now = EdgeInfo.Kind(_world.Edge(cell, side));
        if (now == EdgeKindOf(kind)) return $"there is already a {Name(kind).ToLowerInvariant()} here";
        if (kind == StructureKind.EdgeWall && now != EdgeKind.None) return "something is already built here";
        return null;
    }

    /// <summary>A cell of a gate (<see cref="Gates"/>): built from <paramref name="site"/>, the floor at its column's foot, where its
    /// materials go. Placed by <see cref="Gates.Place"/>, which checks it.</summary>
    internal Blueprint PlaceGateEdge(TilePos cell, int side, TilePos site, int code, int faction)
    {
        var bp = new Blueprint { Cell = site, Kind = StructureKind.Door, EdgeCell = cell, Side = side, Material = code, Faction = faction };
        _byEdge[(cell, side)] = bp;
        AddSite(bp);
        _order.Add(bp);
        Version++;
        return bp;
    }


    /// <summary>A later stage of a whole-cell structure already standing in its cell (a net trap's rope, then its bait), built
    /// there. Placed by what owns it, which checks it.</summary>
    internal Blueprint PlaceStage(StructureKind kind, TilePos cell, int material, int faction)
    {
        var bp = new Blueprint { Cell = cell, Kind = kind, Material = material, Faction = faction };
        _byCell[cell] = bp;
        _order.Add(bp);
        Version++;
        return bp;
    }
    /// <summary>A lane of a drawbridge (<see cref="Drawbridges.Plan"/>, which checks it): built at its hinge.</summary>
    internal Blueprint PlaceLane(TilePos hinge, int facing, int code, int faction)
    {
        var bp = new Blueprint { Cell = hinge, Kind = StructureKind.Drawbridge, Facing = facing & 3, Material = code, Faction = faction };
        _byCell[hinge] = bp;
        _order.Add(bp);
        Version++;
        return bp;
    }

    /// <summary>A blueprint that must wait before anyone builds it (a gate's cell over one not yet built; set by <see cref="ColonySim"/>).</summary>
    public Func<Blueprint, bool>? Waits { get; set; }

    /// <summary>A gate's edge cancelled (false) or taken down (true), by a faction (set by <see cref="ColonySim"/>): the whole
    /// gate's plans go, or the whole gate. True if the edge was a gate's.</summary>
    public Func<TilePos, int, bool, int, bool>? GateEdge { get; set; }

    /// <summary>Plans a thin wall, door or window (a door or window may replace a built wall: it is cut in when built).</summary>
    public Blueprint? PlaceEdge(StructureKind kind, TilePos cell, int side, int material = 0, int faction = 0)
    {
        if (CanPlaceEdge(kind, cell, side) is not null) return null;
        var bp = new Blueprint { Cell = SiteOf(cell, side)!.Value, Kind = kind, EdgeCell = cell, Side = side, Material = WallMaterials.Clamp(material), Faction = faction };
        _byEdge[(cell, side)] = bp;
        AddSite(bp);
        _order.Add(bp);
        Version++;
        return bp;
    }

    /// <summary>
    /// Walls all round a box of floor cells (the edges on its outline, on the level above each corner's ground: the
    /// box's floor level). Returns how many were planned.
    /// </summary>
    public int PlaceOutline(TilePos a, TilePos b, int material, StructureKind kind = StructureKind.EdgeWall, int faction = 0)
    {
        int x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y);
        int lo = Math.Min(a.Z, b.Z) + 1, hi = Math.Max(a.Z, b.Z) + 1;
        // Each edge on the level of the floor just inside it: on a slope the outline steps with the ground (one level for the
        // whole box planned the walls along the higher ground inside the hill, and only 9 of 26 went up: a playtest).
        int Z(int x, int y)
        {
            for (int z = hi; z >= lo; z--)
                if (Movement.IsStandable(_world, new TilePos(x, y, z))) return z;
            return lo;
        }
        int n = 0;
        for (int x = x0; x <= x1; x++)
        {
            if (PlaceEdge(kind, new TilePos(x, y0 - 1, Z(x, y0)), EdgeInfo.North, material, faction) is not null) n++; // south side
            if (PlaceEdge(kind, new TilePos(x, y1, Z(x, y1)), EdgeInfo.North, material, faction) is not null) n++;     // north side
        }
        for (int y = y0; y <= y1; y++)
        {
            if (PlaceEdge(kind, new TilePos(x0 - 1, y, Z(x0, y)), EdgeInfo.East, material, faction) is not null) n++;  // west side
            if (PlaceEdge(kind, new TilePos(x1, y, Z(x1, y)), EdgeInfo.East, material, faction) is not null) n++;      // east side
        }
        return n;
    }

    // ---- Floors and roofs ------------------------------------------------------------------------------

    private readonly Dictionary<(TilePos, bool Roof), Blueprint> _byCover = new();
    /// <summary>Edge and cover pieces by the cell their materials are brought to (several may share one).</summary>
    private readonly Dictionary<TilePos, List<Blueprint>> _bySite = new();

    private void AddSite(Blueprint bp)
    {
        if (!_bySite.TryGetValue(bp.Cell, out var list)) _bySite[bp.Cell] = list = new List<Blueprint>();
        list.Add(bp);
    }

    public Blueprint? CoverAt(TilePos cell, bool roof) => _byCover.GetValueOrDefault((cell, roof));

    /// <summary>Why a floor or roof of this material can't go on this cell, or null if it can.</summary>
    public string? CanPlaceCover(StructureKind kind, TilePos cell, int material)
    {
        bool roof = kind == StructureKind.Roof;
        if (kind is not (StructureKind.Floor or StructureKind.Roof)) return "not a floor or roof";
        if (material < 1 || material >= (roof ? RoofMaterials.Count : FloorMaterials.Count)) return "no such material";
        if (!_world.InBounds(cell) || cell.Z <= 0) return "outside the world";
        if (!WillStand(cell)) return "needs floor to stand on";
        if (!roof && (TileInfo.IsStair(_world.Get(cell)) || At(cell)?.Kind == StructureKind.Stair)) return "there are stairs here";
        if (!roof && At(cell)?.Kind == StructureKind.Deck) return "an upper floor is planned here";
        if (roof && (!_world.InBounds(cell.Offset(0, 0, 1)) || TileInfo.IsSolid(_world.Get(cell.Offset(0, 0, 1))))) return "already under rock";
        if (_byCover.ContainsKey((cell, roof))) return "already planned";
        if ((roof ? _world.RoofAt(cell) : _world.FloorAt(cell)) == material) return roof ? "already roofed so" : "already floored so";
        return null;
    }

    public Blueprint? PlaceCover(StructureKind kind, TilePos cell, int material, int faction = 0)
    {
        if (CanPlaceCover(kind, cell, material) is not null) return null;
        var bp = new Blueprint { Cell = cell, Kind = kind, Material = material, Faction = faction };
        _byCover[(cell, kind == StructureKind.Roof)] = bp;
        AddSite(bp);
        _order.Add(bp);
        Version++;
        return bp;
    }

    /// <summary>Floors (or roofs) over every floor cell in a box between ground tiles, like painting a room. Returns how many.</summary>
    public int PlaceCoverBox(StructureKind kind, TilePos a, TilePos b, int material, int faction = 0)
    {
        int n = 0;
        for (int z = Math.Min(a.Z, b.Z) + 1; z <= Math.Max(a.Z, b.Z) + 1; z++)
        for (int y = Math.Min(a.Y, b.Y); y <= Math.Max(a.Y, b.Y); y++)
        for (int x = Math.Min(a.X, b.X); x <= Math.Max(a.X, b.X); x++)
            if (PlaceCover(kind, new TilePos(x, y, z), material, faction) is not null) n++;
        if (kind != StructureKind.Floor) return n;
        // Floor out over air: a deck (an upper floor of its own) in each open cell with nothing under it, built out from the
        // ground or the decks beside it, in passes so a box reaches out over a drop as far as it is drawn. Only over a real drop
        // (nothing to stand on just below): over a dip or down a slope the floor tool lays nothing, as before.
        for (bool more = true; more;)
        {
            more = false;
            for (int z = Math.Min(a.Z, b.Z) + 1; z <= Math.Max(a.Z, b.Z) + 1; z++)
            for (int y = Math.Min(a.Y, b.Y); y <= Math.Max(a.Y, b.Y); y++)
            for (int x = Math.Min(a.X, b.X); x <= Math.Max(a.X, b.X); x++)
            {
                var c = new TilePos(x, y, z);
                if (WillStand(c.Offset(0, 0, -1))) continue; // a dip or a slope (standable below): not a drop, left as it is
                if (PlaceDeck(c, material, faction) is not null) { n++; more = true; }
            }
        }
        return n;
    }

    /// <summary>Takes up floors or roofs (planned or built) on the floor cells of a box, refunding built ones. Returns how many.</summary>
    public int ClearCoverBox(StructureKind kind, TilePos a, TilePos b, ItemPiles items, int faction = Owners.Any)
    {
        bool roof = kind == StructureKind.Roof;
        int n = 0;
        for (int z = Math.Min(a.Z, b.Z) + 1; z <= Math.Max(a.Z, b.Z) + 1; z++)
        for (int y = Math.Min(a.Y, b.Y); y <= Math.Max(a.Y, b.Y); y++)
        for (int x = Math.Min(a.X, b.X); x <= Math.Max(a.X, b.X); x++)
        {
            var c = new TilePos(x, y, z);
            if (CoverAt(c, roof) is { } bp && (faction == Owners.Any || bp.Faction == faction))
            {
                Remove(bp);
                n++;
            }
            if (roof) RoofGone(c);
            int built = roof ? _world.RoofAt(c) : _world.FloorAt(c);
            if (built == 0 || !roof && _world.Get(c) == TileType.Deck) continue; // a deck's floor comes down with the deck (Demolish)
            if (roof) _world.SetRoof(c, 0);
            else _world.SetFloor(c, 0);
            var (mat, count) = Cost(kind, built);
            items.Drop(c, mat, count);
            n++;
        }
        if (n > 0) Version++;
        return n;
    }

    /// <summary>Cancels the blueprint on an edge (delivered materials stay as a loose pile). False if there is none.</summary>
    public bool CancelEdge(TilePos cell, int side, int faction = Owners.Any)
    {
        if (EdgeAt(cell, side) is not { } bp || (faction != Owners.Any && bp.Faction != faction)) return false;
        if (GateEdge?.Invoke(cell, side, false, faction) == true) return true;
        Remove(bp);
        return true;
    }

    /// <summary>Takes down a built thin wall, door or window at once, leaving its materials at its site.</summary>
    public bool Demolish(TilePos cell, int side, ItemPiles items)
    {
        byte info = _world.Edge(cell, side);
        if (info == 0) return false;
        if (EdgeInfo.IsGateDoor(info) && GateEdge?.Invoke(cell, side, true, Owners.Any) == true) return true;
        var kind = EdgeInfo.Kind(info) switch { EdgeKind.Door => StructureKind.Door, EdgeKind.Window => StructureKind.Window, _ => StructureKind.EdgeWall };
        var site = SiteOf(cell, side);
        _world.SetEdge(cell, side, 0);
        var (mat, n) = Cost(kind, EdgeInfo.Material(info));
        if (site is { } s) items.Drop(s, mat, n);
        Version++;
        return true;
    }

    /// <summary>Why a structure can't go in this cell, or null if it can.</summary>
    public string? CanPlace(StructureKind kind, TilePos cell, int facing = 0)
    {
        if (!_world.InBounds(cell) || cell.Z <= 0) return "outside the world";
        if (kind == StructureKind.Drawbridge && (_byCell.ContainsKey(cell) || IsOccupied?.Invoke(cell) == true)) return "something is already planned or built here";
        if (kind == StructureKind.Drawbridge) return Drawbridges.SpanAt(_world, cell, facing).Why;
        var tile = _world.Get(cell);
        if (TileInfo.IsSolid(tile)) return "the cell is solid";
        if (TileInfo.IsStair(tile)) return "there are stairs here";
        if (_byCell.ContainsKey(cell) || IsOccupied?.Invoke(cell) == true) return "something is already planned or built here";
        var below = cell.Offset(0, 0, -1);
        bool onFloor = TileInfo.IsSolid(_world.Get(below));
        if (kind == StructureKind.Rack)
            return IsStorage?.Invoke(cell) != true ? "racks go on stockpile cells" : onFloor ? null : "needs ground below";
        if (kind == StructureKind.Wall)
            return onFloor || _byCell.TryGetValue(below, out var under) && under.Kind == StructureKind.Wall || BlockSite(cell) is not null ? null
                : "a stone block needs ground or a block below, or rock or a block beside it to build out from";
        if (kind == StructureKind.WaterWheel)
        {
            // A wheel can hang on a wall beside a fall (where it makes the most power), or stand on the ground.
            // ...or a thin wall on one of its edges (a dam of edge walls, a house wall), or a solid wall still being built.
            bool Solid(TilePos p) => TileInfo.IsSolid(_world.Get(p)) || _byCell.TryGetValue(p, out var w) && w.Kind == StructureKind.Wall;
            bool edgeWall = EdgeInfo.Kind(_world.Edge(cell, EdgeInfo.East)) != EdgeKind.None || EdgeInfo.Kind(_world.Edge(cell, EdgeInfo.North)) != EdgeKind.None ||
                            EdgeInfo.Kind(_world.Edge(cell.Offset(-1, 0, 0), EdgeInfo.East)) != EdgeKind.None || EdgeInfo.Kind(_world.Edge(cell.Offset(0, -1, 0), EdgeInfo.North)) != EdgeKind.None;
            bool mounted = onFloor || edgeWall || Solid(cell.Offset(1, 0, 0)) || Solid(cell.Offset(-1, 0, 0)) || Solid(cell.Offset(0, 1, 0)) || Solid(cell.Offset(0, -1, 0));
            return mounted ? null : "needs ground below or a wall beside it";
        }
        if (kind == StructureKind.MagmaBoiler && onFloor && !Fluids.Waterworks.DeepHeat(_world, cell))
            return $"no deep heat here: dig down to within {Balance.MagmaReach} levels of the bedrock";
        if (kind == StructureKind.Pipe && !onFloor)
            return PipeBelow(cell) ? null : PipeUnheld;
        if (kind == StructureKind.Pump && !onFloor && PipeBelow(cell)) return null; // set on a pipe's end: it draws from it
        return onFloor ? null : "needs ground below";
    }

    public Blueprint? Place(StructureKind kind, TilePos cell, int facing = 0, int faction = 0)
    {
        if (CanPlace(kind, cell, facing) is not null) return null;
        if (kind == StructureKind.Pipe && !TileInfo.IsSolid(_world.Get(cell.Offset(0, 0, -1))))
        {
            // A riser: built from the foot of the pipe it stands on (its plank brought there).
            var foot = cell.Offset(0, 0, -1);
            while (foot.Z > 1 && !TileInfo.IsSolid(_world.Get(foot.Offset(0, 0, -1)))) foot = foot.Offset(0, 0, -1);
            return AddRemote(new Blueprint { Cell = foot, Target = cell, Kind = kind, Facing = facing & 3, Faction = faction });
        }
        if (kind == StructureKind.Wall && !TileInfo.IsSolid(_world.Get(cell.Offset(0, 0, -1))) && !(_byCell.TryGetValue(cell.Offset(0, 0, -1), out var under) && under.Kind == StructureKind.Wall))
            return AddRemote(new Blueprint { Cell = BlockSite(cell)!.Value, Target = cell, Kind = kind, Faction = faction }); // out over air: built from beside it
        var bp = new Blueprint
        {
            Cell = cell, Kind = kind, Facing = facing & 3, Faction = faction,
            Material = kind == StructureKind.Rack ? Stockpiles.RackLevelsAt(_world, cell) : 0, // a rack's levels set its size and cost
        };
        _byCell[cell] = bp;
        _order.Add(bp);
        Version++;
        return bp;
    }

    /// <summary>
    /// Why a pump stack can't stand here, or null: its bottom body on ground, a level above the water it draws from (the open
    /// cell ahead and a level down, where its intake elbow dips), and a clear column over it for a body each further level.
    /// </summary>
    public string? CanPlacePump(TilePos bottom, int facing, int levels)
    {
        if (levels < 1 || levels > Balance.PumpStackMax) return $"a pump stack is 1 to {Balance.PumpStackMax} levels tall";
        if (CanPlace(StructureKind.Pump, bottom, facing) is { } why) return why;
        var intake = bottom.Offset(Fluids.Waterworks.Dx(facing), Fluids.Waterworks.Dy(facing), -1);
        bool fed = Fluids.Waterworks.FeedCell(bottom, facing, PipeOrPlanned, c => !_world.InBounds(c) || TileInfo.IsSolid(_world.Get(c))) is not null;
        if (!fed && (!_world.InBounds(intake) || TileInfo.IsSolid(_world.Get(intake))))
            return "its intake needs open water (or a pit) ahead and a level down, or a pipe to draw from: ahead of it, under it, or ahead and a level down";
        for (int k = 1; k < levels; k++)
        {
            var c = bottom.Offset(0, 0, k);
            if (!_world.InBounds(c)) return "too tall for the world";
            var tile = _world.Get(c);
            if (TileInfo.IsSolid(tile) || TileInfo.IsStair(tile)) return $"the column is blocked {k} level{(k == 1 ? "" : "s")} up";
            if (_byCell.ContainsKey(c) || IsOccupied?.Invoke(c) == true) return $"something is in the way {k} level{(k == 1 ? "" : "s")} up";
        }
        return null;
    }

    /// <summary>A pump stack <paramref name="levels"/> tall: its bottom body, and a body over it for each further level, built
    /// from the bottom's cell (like a pipe riser). Null if it can't stand there.</summary>
    public List<Blueprint>? PlacePump(TilePos bottom, int facing, int levels, int faction = 0)
    {
        if (CanPlacePump(bottom, facing, levels) is not null) return null;
        var bps = new List<Blueprint>();
        var head = new Blueprint { Cell = bottom, Kind = StructureKind.Pump, Facing = facing & 3, Faction = faction, Material = PumpStackCode };
        _byCell[bottom] = head;
        _order.Add(head);
        bps.Add(head);
        for (int k = 1; k < levels; k++)
            bps.Add(AddRemote(new Blueprint { Cell = bottom, Target = bottom.Offset(0, 0, k), Kind = StructureKind.Pump, Facing = facing & 3, Faction = faction, Material = PumpStackCode }));
        Version++;
        return bps;
    }

    /// <summary>A pump blueprint's material: a body of a stack (0: an old pump, lifting to the cell ahead a level up).</summary>
    public const int PumpStackCode = 1;

    /// <summary>Whether a pipe (built or planned) stands in the cell below: a pipe can rise up a shaft on the one below it.</summary>
    private bool PipeBelow(TilePos cell)
    {
        var below = cell.Offset(0, 0, -1);
        return IsPipe?.Invoke(below) == true || At(below) is { Kind: StructureKind.Pipe };
    }

    /// <summary>A pipe built or planned in the cell.</summary>
    public bool PipeOrPlanned(TilePos c) => IsPipe?.Invoke(c) == true || At(c) is { Kind: StructureKind.Pipe };

    /// <summary>Built pipes (set by <see cref="ColonySim"/>).</summary>
    public Func<TilePos, bool>? IsPipe { get; set; }

    /// <summary>Why a lone pipe can't stand in a cell with air under it (a run spans such a gap: <see cref="PlacePipeRun"/>).</summary>
    public const string PipeUnheld = "a pipe needs ground below or a pipe below it (to rise up a shaft), or to span a gap in a run";

    /// <summary>The cells a run of pipe dragged from one cell to another passes: along x, then y, then up or down the column it
    /// reaches (at most 256).</summary>
    public static List<TilePos> PipeRoute(TilePos a, TilePos b)
    {
        var cells = new List<TilePos> { a };
        var at = a;
        while (at != b && cells.Count < 256)
        {
            at = at.X != b.X ? at.Offset(Math.Sign(b.X - at.X), 0, 0) : at.Y != b.Y ? at.Offset(0, Math.Sign(b.Y - at.Y), 0) : at.Offset(0, 0, Math.Sign(b.Z - at.Z));
            cells.Add(at);
        }
        return cells;
    }

    private bool PipeHere(TilePos c) => IsPipe?.Invoke(c) == true || At(c) is { Kind: StructureKind.Pipe };

    /// <summary>
    /// Plans a run of pipe from one cell to another (<see cref="PipeRoute"/>) in one go: each cell that can take a pipe gets
    /// one, already piped cells are kept. A cell held by ground, or by pipe below it (a riser), stands; a stretch of cells over
    /// open air along the run up to <see cref="Balance.PipeSpanMax"/> long, held at both ends (by a cell of the run that
    /// stands, or pipe beyond its end), spans the gap: built from the nearer held end. Returns the cells planned, and in
    /// <paramref name="why"/> what stopped the rest (or null). <paramref name="dryRun"/>: plans nothing, says what it would (the tool's preview).
    /// </summary>
    public List<TilePos> PlacePipeRun(TilePos a, TilePos b, int faction, out string? why, bool dryRun = false)
    {
        why = null;
        var route = PipeRoute(a, b);
        var index = new Dictionary<TilePos, int>();
        for (int i = 0; i < route.Count; i++) index[route[i]] = i;
        var state = new int[route.Count]; // 0 blocked, 1 held, 2 unheld (may span), 3 piped already
        for (int i = 0; i < route.Count; i++)
        {
            var c = route[i];
            if (PipeHere(c)) { state[i] = 3; continue; }
            string? problem = CanPlace(StructureKind.Pipe, c);
            state[i] = problem is null ? 1 : problem == PipeUnheld ? 2 : 0;
            if (state[i] == 0) why ??= problem;
        }
        // A column rising from a held cell of the run is held too (the route climbs only at its end, in order).
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < route.Count; i++)
                if (state[i] == 2 && index.TryGetValue(route[i].Offset(0, 0, -1), out int below) && state[below] is 1 or 3) state[i] = 1;
        // Gaps along the run: a stretch of unheld cells on one level, held at both ends.
        var anchor = new Dictionary<int, TilePos>();
        for (int i = 0; i < route.Count; i++)
        {
            if (state[i] != 2) continue;
            int j = i;
            while (j + 1 < route.Count && state[j + 1] == 2 && route[j + 1].Z == route[i].Z) j++;
            TilePos? left = i > 0 && state[i - 1] is 1 or 3 && route[i - 1].Z == route[i].Z ? route[i - 1] : null;
            TilePos? right = j + 1 < route.Count && state[j + 1] is 1 or 3 && route[j + 1].Z == route[j].Z ? route[j + 1] : null;
            if (left == null && i == 0) left = HeldBeside(route[i], i + 1 < route.Count ? route[i + 1] : route[i]);
            if (right == null && j == route.Count - 1) right = HeldBeside(route[j], j > 0 ? route[j - 1] : route[j]);
            int len = j - i + 1;
            if (left != null && right != null && len <= Balance.PipeSpanMax)
                for (int k = i; k <= j; k++) anchor[k] = k - i < j - k + 1 ? left.Value : right.Value;
            else if ((left ?? right) is { } one && (left == null ? i == 0 : j == route.Count - 1) && len <= Balance.PipeOverhangMax)
                for (int k = i; k <= j; k++) anchor[k] = one; // the run's end juts out over the air: a spout
            else why ??= left == null != (right == null) ? $"a pipe's end juts out at most {Balance.PipeOverhangMax} over open air" : len > Balance.PipeSpanMax ? $"a pipe spans a gap of at most {Balance.PipeSpanMax}" : "a span of pipe needs holding at both ends";
            i = j;
        }
        var placed = new List<TilePos>();
        for (int i = 0; i < route.Count; i++)
        {
            var c = route[i];
            if (dryRun) { if (state[i] == 1 || state[i] == 2 && anchor.ContainsKey(i)) placed.Add(c); continue; } // only asked what it would lay
            if (state[i] == 1) { if (Place(StructureKind.Pipe, c, 0, faction) != null) placed.Add(c); }
            else if (state[i] == 2 && anchor.TryGetValue(i, out var held))
            {
                var foot = held;
                while (foot.Z > 1 && !TileInfo.IsSolid(_world.Get(foot.Offset(0, 0, -1)))) foot = foot.Offset(0, 0, -1);
                AddRemote(new Blueprint { Cell = foot, Target = c, Kind = StructureKind.Pipe, Faction = faction }); // out over the gap from its end
                placed.Add(c);
            }
        }
        return placed;
    }

    /// <summary>Pipe on the far side of a run's end cell (straight on from the run), holding a span that ends the run.</summary>
    private TilePos? HeldBeside(TilePos end, TilePos towardRun)
    {
        int dx = end.X - towardRun.X, dy = end.Y - towardRun.Y;
        if (dx == 0 && dy == 0) return null;
        var beyond = end.Offset(Math.Sign(dx), Math.Sign(dy), 0);
        return PipeHere(beyond) ? beyond : null;
    }

    /// <summary>
    /// Where a stone block out over air is built from (its stone brought there), or null if it can't be: it must be held by
    /// rock or a block (built or planned) beside it on its own level, and built from a cell beside it a builder can stand
    /// in (ground or a floor on its level, or the top of the rock or block holding it). So blocks reach out from a cliff
    /// or a wall one by one, each held by the last, like a bridge built out over a drop.
    /// </summary>
    public TilePos? BlockSite(TilePos cell)
    {
        bool held = false;
        TilePos? site = null;
        foreach (var n in new[] { cell.Offset(1, 0, 0), cell.Offset(-1, 0, 0), cell.Offset(0, 1, 0), cell.Offset(0, -1, 0) })
        {
            if (!_world.InBounds(n)) continue;
            bool block = TileInfo.IsSolid(_world.Get(n)) || At(n) is { Kind: StructureKind.Wall };
            held |= block;
            if (site is null && !block && _world.Get(n) == TileType.Air && WillStand(n)) site = n;
        }
        if (!held) return null;
        if (site is not null) return site;
        foreach (var n in new[] { cell.Offset(1, 0, 0), cell.Offset(-1, 0, 0), cell.Offset(0, 1, 0), cell.Offset(0, -1, 0) })
        {
            var top = n.Offset(0, 0, 1);
            if (!_world.InBounds(top) || _world.Get(top) != TileType.Air || _byCell.ContainsKey(top)) continue;
            if (TileInfo.IsSolid(_world.Get(n)) || At(n) is { Kind: StructureKind.Wall }) return top;
        }
        return null;
    }


    /// <summary>What a statue of a stuff and size costs (<see cref="Lore.Statues.Code"/>).</summary>
    public static BuildCost StatueCost(int code)
    {
        var (material, size) = Lore.Statues.Decode(code);
        var (gem, _, stage) = Lore.Statues.DecodeGem(code);
        if (stage && gem >= 0) return new BuildCost(Lore.Statues.Material(gem).Item, Lore.Statues.GemCount(size)); // the garnish: its gems
        var m = Lore.Statues.Material(material);
        return new BuildCost(m.Item, m.Cost(size));
    }

    /// <summary>The gem garnish of a statue just carved (<see cref="Lore.Statues.Code"/> with its garnish stage): a second blueprint in
    /// its cell, its cost the gems, set by a builder (training Artistry). Placed by the carving, so no checks.</summary>
    internal Blueprint PlaceGarnish(TilePos cell, int code, int facing, int faction)
    {
        var bp = new Blueprint { Cell = cell, Kind = StructureKind.Statue, Facing = facing & 3, Faction = faction, Material = code };
        _byCell[cell] = bp;
        _order.Add(bp);
        Version++;
        return bp;
    }

    /// <summary>A statue's blueprint that sets its gem into a statue already carved (not a statue of its own).</summary>
    public static bool IsGarnish(Blueprint bp) => bp.Kind == StructureKind.Statue && Lore.Statues.DecodeGem(bp.Material).Stage;

    /// <summary>Plans a statue of a stuff and size (<see cref="Lore.Statues.Code"/>) facing 0..3; null where one can't stand.</summary>
    public Blueprint? PlaceStatue(TilePos cell, int code, int facing, int faction = 0)
    {
        if (CanPlace(StructureKind.Statue, cell) is not null) return null;
        var bp = new Blueprint { Cell = cell, Kind = StructureKind.Statue, Facing = facing & 3, Faction = faction, Material = code };
        _byCell[cell] = bp;
        _order.Add(bp);
        Version++;
        return bp;
    }

    // ---- Decks and built stairs (multi-storey buildings) --------------------------------------------------

    /// <summary>Why a deck (built floor over open air) can't go in this cell, or null if it can.</summary>
    public string? CanPlaceDeck(TilePos cell, int material)
    {
        if (material < 1 || material >= FloorMaterials.Count) return "no such material";
        if (!_world.InBounds(cell) || cell.Z <= 1) return "outside the world";
        if (_world.Get(cell) != TileType.Air) return TileInfo.IsSolid(_world.Get(cell)) ? "the cell is solid" : "there is a floor or stairs here already";
        if (_byCell.ContainsKey(cell) || IsOccupied?.Invoke(cell) == true) return "something is already planned or built here";
        var below = cell.Offset(0, 0, -1);
        if (TileInfo.IsSolid(_world.Get(below))) return "on the ground: lay a floor instead";
        if (DeckSite(cell) is null) return "nothing to build it from (below, or a floor beside it)";
        return null;
    }

    /// <summary>
    /// Where a deck's boards go and its builder works: the floor below it, or, out past the storey below (a jetty over a
    /// drop), the first floor beside it on its own level (+x, -x, +y, -y), built or planned, else ground beside it on its own
    /// level (built out from a cliff edge). Null: nowhere.
    /// </summary>
    public TilePos? DeckSite(TilePos cell)
    {
        var below = cell.Offset(0, 0, -1);
        if (WillStand(below)) return below;
        foreach (var n in new[] { cell.Offset(1, 0, 0), cell.Offset(-1, 0, 0), cell.Offset(0, 1, 0), cell.Offset(0, -1, 0) })
            if (_world.InBounds(n) && (_world.Get(n) == TileType.Deck || At(n) is { Kind: StructureKind.Deck })) return n;
        // Out from the ground beside it, on its own level: the first floor out over a drop from its edge.
        foreach (var n in new[] { cell.Offset(1, 0, 0), cell.Offset(-1, 0, 0), cell.Offset(0, 1, 0), cell.Offset(0, -1, 0) })
            if (_world.InBounds(n) && _world.Get(n) == TileType.Air && Navigation.Movement.IsStandable(_world, n)) return n;
        return null;
    }

    /// <summary>Plans a deck, built by someone standing on the floor below (its materials go there), or beside it.</summary>
    public Blueprint? PlaceDeck(TilePos cell, int material, int faction = 0)
    {
        if (CanPlaceDeck(cell, material) is not null) return null;
        return AddRemote(new Blueprint { Cell = DeckSite(cell)!.Value, Target = cell, Kind = StructureKind.Deck, Material = material, Faction = faction });
    }

    /// <summary>Why a built stair of this type can't go in this cell, or null if it can.</summary>
    public string? CanPlaceStair(TilePos cell, TileType type)
    {
        if (!TileInfo.IsStair(type)) return "not a stair";
        if (!_world.InBounds(cell) || cell.Z <= 0) return "outside the world";
        var now = _world.Get(cell);
        // A built stair may be rebuilt to lead more ways (the top of a flight carried on up to a new storey).
        bool adds = TileInfo.IsStair(now) && now != type && (!TileInfo.GoesUp(now) || TileInfo.GoesUp(type)) && (!TileInfo.GoesDown(now) || TileInfo.GoesDown(type));
        if (now != TileType.Air && !adds) return TileInfo.IsSolid(now) ? "the cell is solid" : "there is a floor or stairs here already";
        if (_byCell.ContainsKey(cell) || (!adds && IsOccupied?.Invoke(cell) == true)) return "something is already planned or built here";
        var below = cell.Offset(0, 0, -1);
        bool grounded = TileInfo.IsSolid(_world.Get(below));
        if (TileInfo.GoesDown(type) && !grounded)
        {
            // Leading down: onto a stair (built or planned) that leads up.
            bool upBelow = TileInfo.GoesUp(_world.Get(below)) || At(below) is { Kind: StructureKind.Stair } s && TileInfo.GoesUp((TileType)s.Material);
            if (!upBelow) return "no stair below leading up to it";
        }
        else if (!grounded) return "needs ground below";
        return null;
    }

    /// <summary>Plans a built stair: on the ground it is built where it stands; above, from the stair below it.</summary>
    public Blueprint? PlaceStair(TilePos cell, TileType type, int faction = 0)
    {
        if (CanPlaceStair(cell, type) is not null) return null;
        var site = TileInfo.IsSolid(_world.Get(cell.Offset(0, 0, -1))) ? cell : cell.Offset(0, 0, -1);
        return AddRemote(new Blueprint { Cell = site, Target = cell, Kind = StructureKind.Stair, Material = (int)type, Faction = faction });
    }

    private Blueprint AddRemote(Blueprint bp)
    {
        _byCell[bp.Target] = bp;
        if (bp.Remote) AddSite(bp);
        _order.Add(bp);
        Version++;
        return bp;
    }

    /// <summary>
    /// Walls in every open cell of the box between two ground tiles, from the level above the lower corner up
    /// to the level above the upper one (so a box spanning levels raises a dam that high). Returns how many.
    /// </summary>
    public int PlaceWalls(TilePos a, TilePos b, int faction = 0)
    {
        int n = 0;
        // In passes: a block out over air is held by one planned beside it, so a box reaches out over a drop as far as it is drawn.
        for (bool more = true; more;)
        {
            more = false;
            for (int z = Math.Min(a.Z, b.Z) + 1; z <= Math.Max(a.Z, b.Z) + 1; z++)
            for (int y = Math.Min(a.Y, b.Y); y <= Math.Max(a.Y, b.Y); y++)
            for (int x = Math.Min(a.X, b.X); x <= Math.Max(a.X, b.X); x++)
                if (Place(StructureKind.Wall, new TilePos(x, y, z), 0, faction) is not null) { n++; more = true; }
        }
        return n;
    }

    /// <summary>Cancels blueprints in the box (and the level above it). Delivered materials stay as loose piles.</summary>
    public int CancelBox(TilePos a, TilePos b, int faction = Owners.Any)
    {
        bool In(TilePos c) => c.X >= Math.Min(a.X, b.X) && c.X <= Math.Max(a.X, b.X) && c.Y >= Math.Min(a.Y, b.Y) && c.Y <= Math.Max(a.Y, b.Y) &&
            c.Z >= Math.Min(a.Z, b.Z) && c.Z <= Math.Max(a.Z, b.Z) + 1;
        // Conveyor tiles go with their belt (Conveyors.RemoveIn), never one by one.
        var hits = _order.Where(bp => bp.Kind != StructureKind.Conveyor && (faction == Owners.Any || bp.Faction == faction) && (In(bp.Cell) || In(bp.Target))).ToList();
        foreach (var bp in hits)
        {
            Remove(bp);
            if (bp.Kind == StructureKind.Roof && _world.RoofAt(bp.Cell) == 0) RoofGone(bp.Cell); // a dormer on a roof never built
        }
        return hits.Count;
    }

    internal void Remove(Blueprint bp)
    {
        if (bp.Removed) return;
        bp.Removed = true;
        bp.BuilderId = -1;
        if (bp.IsEdge) _byEdge.Remove((bp.EdgeCell, bp.Side));
        else if (bp.IsCover) _byCover.Remove((bp.Cell, bp.Kind == StructureKind.Roof));
        else _byCell.Remove(bp.Target);
        if (_bySite.TryGetValue(bp.Cell, out var site))
        {
            site.Remove(bp);
            if (site.Count == 0) _bySite.Remove(bp.Cell);
        }
        _order.Remove(bp);
        Version++;
    }

    /// <summary>Units of the blueprint's material lying in its cell (<paramref name="available"/>: unreserved only).</summary>
    /// <summary>Whether a pile of <paramref name="type"/> here is materials for a blueprint (a structure, or an edge piece sited here).</summary>
    public bool IsSite(TilePos p, ItemType type) =>
        (At(p) is { } site && site.Cost.Material == type) || (_bySite.TryGetValue(p, out var here) && here.Exists(bp => bp.Cost.Material == type));

    public static int MaterialsOnSite(Blueprint bp, ItemPiles items, bool available = false) =>
        items.TryGet(bp.Cell, out var pile) && pile.Type == bp.Cost.Material ? (available ? pile.Available : pile.Count) : 0;

    // ---- Dormers: little gabled windows standing out of a roof, for looks --------------------------------------

    private readonly HashSet<TilePos> _dormers = new();

    /// <summary>Roofed cells with a dormer (the cell the roof covers; drawn while the roof is there). For looks only: the
    /// view stands it facing the nearest eave.</summary>
    public IReadOnlyCollection<TilePos> Dormers => _dormers;
    /// <summary>Bumped whenever a dormer comes or goes (the view redraws).</summary>
    public int DormerVersion { get; private set; }
    public bool HasDormer(TilePos cell) => _dormers.Contains(cell);

    /// <summary>Why a dormer can't stand on this cell's roof, or null if it can: it needs a roof, built or planned.</summary>
    public string? CanPlaceDormer(TilePos cell) =>
        !_world.InBounds(cell) ? "outside the world"
        : _world.RoofAt(cell) == 0 && CoverAt(cell, true) is null ? "no roof here"
        : null;

    /// <summary>Puts a dormer on a roofed cell or takes it off. True if anything changed.</summary>
    public bool SetDormer(TilePos cell, bool on)
    {
        if (on ? CanPlaceDormer(cell) is not null || !_dormers.Add(cell) : !_dormers.Remove(cell)) return false;
        DormerVersion++;
        return true;
    }

    /// <summary>A roof went (taken down, or moved up under a new storey): its dormer goes with it.</summary>
    internal void RoofGone(TilePos cell)
    {
        if (_dormers.Count > 0 && _dormers.Remove(cell)) DormerVersion++;
    }

    // ---- Snapshot -----------------------------------------------------------------------------------------

    /// <summary>Rebuilds the lookups from the blueprint list (in its order), as a loaded copy builds them.</summary>
    internal void Settle() => Reindex();

    private void Reindex()
    {
        _byCell.Clear();
        _byEdge.Clear();
        _byCover.Clear();
        _bySite.Clear();
        foreach (var bp in _order)
        {
            if (bp.IsEdge) _byEdge[(bp.EdgeCell, bp.Side)] = bp;
            else if (bp.IsCover) _byCover[(bp.Cell, bp.Kind == StructureKind.Roof)] = bp;
            else _byCell[bp.Target] = bp;
            if (bp.IsEdge || bp.IsCover || bp.Remote) AddSite(bp);
        }
    }

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_order.Count);
        foreach (var bp in _order)
        {
            Net.SnapIO.Write(w, bp.Cell); w.Write((byte)bp.Kind); w.Write(bp.Faction); w.Write(bp.Facing);
            Net.SnapIO.Write(w, bp.EdgeCell); w.Write(bp.Side); w.Write(bp.Material); w.Write(bp.BuilderId); w.Write(bp.Removed);
            Net.SnapIO.Write(w, bp.Target);
        }
        w.Write(Version);
        var dormers = _dormers.ToList();
        dormers.Sort((a, b) => a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
        w.Write(dormers.Count);
        foreach (var d in dormers) Net.SnapIO.Write(w, d);
        w.Write(DormerVersion);
    }

    internal void SnapLoad(BinaryReader r)
    {
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var cell = Net.SnapIO.ReadPos(r);
            var kind = (StructureKind)r.ReadByte();
            int faction = r.ReadInt32(), facing = r.ReadInt32();
            var edgeCell = Net.SnapIO.ReadPos(r);
            int side = r.ReadInt32(), material = r.ReadInt32(), builder = r.ReadInt32();
            bool removed = r.ReadBoolean();
            var target = Net.SnapIO.Before(6) ? cell : Net.SnapIO.ReadPos(r); // 6: decks and stairs built from below
            var bp = new Blueprint
            {
                Cell = cell, Target = target, Kind = kind, Faction = faction, Facing = facing, EdgeCell = edgeCell, Side = side, Material = material,
            };
            bp.BuilderId = builder;
            bp.Removed = removed;
            _order.Add(bp);
        }
        Version = r.ReadInt32();
        if (!Net.SnapIO.Before(57)) // 57: dormers
        {
            int dormers = r.ReadInt32();
            for (int i = 0; i < dormers; i++) _dormers.Add(Net.SnapIO.ReadPos(r));
            DormerVersion = r.ReadInt32();
        }
        Reindex();
    }
}
