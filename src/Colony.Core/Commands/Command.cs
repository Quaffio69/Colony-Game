using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Nature;
using Colony.Core.Orders;
using Colony.Core.Transport;
using Colony.Core.World;

namespace Colony.Core.Commands;

/// <summary>
/// A player action on the simulation (dig here, paint a room, set a priority ...). Every change a player makes goes
/// through one, so a game is its starting world plus a log of (tick, command): replayable, and the basis of lockstep
/// multiplayer (every peer applies the same commands before the same tick). Commands name things by stable ids and
/// cells, never by object references. <see cref="Apply"/> returns a short message for the issuing player.
/// <see cref="Player"/> is who issued it (0 for now; factions build on it).
/// </summary>
public abstract record Command
{
    public int Player { get; init; }

    /// <summary>Carries the command out on the sim; the message says what happened (or why not).</summary>
    public abstract string Apply(ColonySim sim);

    // Shared helpers.
    protected static string Lower(string s) => s.ToLowerInvariant();
    protected static string Mat(ItemType t) => t.Name.ToLowerInvariant();
    /// <summary>The issuing colony's homes and housing policies.</summary>
    protected Housing Homes(ColonySim sim) => sim.Factions[Math.Clamp(Player, 0, sim.Factions.Count - 1)].Housing;
    /// <summary>Taken-down built parts leave their materials where they stood (blueprints leave what was delivered).</summary>
    protected static void Refund(ColonySim sim, List<Part> built)
    {
        foreach (var p in built) sim.Items.Drop(p.Cells[0], p.Cost.Material, p.Cost.Count);
    }
}

// ---- Orders and zones ------------------------------------------------------------------------------------

/// <summary>Dig or carve (one kind) every solid tile in a box.</summary>
public sealed record DesignateBox(TilePos A, TilePos B, DesignationKind Kind) : Command
{
    public override string Apply(ColonySim sim)
    {
        int n = sim.Designations.DesignateBox(A, B, Kind, Player);
        if (Kind == DesignationKind.Engrave && n > 0) sim.Engravings.Plan(A, B, Player, sim.Tick, sim.Designations); // laid out as a whole
        string kept = sim.Designations.KeptStairs > 0 ? $"; {sim.Designations.KeptStairs} stair orders in it kept (they dig those cells too)" : "";
        int wet = n > 0 && !Designations.IsPlantOrder(Kind) ? BesideWater(sim) : 0;
        string flood = wet > 0 ? $". Warning: {wet} of them lie beside water: dug out, they flood (and the water runs on into the rest)" : "";
        return $"{Kind}: designated {n} tiles{kept}{sim.Designations.LimitNote}{flood}";
    }

    /// <summary>Ordered cells in the box with water beside or above them.</summary>
    private int BesideWater(ColonySim sim)
    {
        int n = 0;
        long volume = (long)(Math.Abs(A.X - B.X) + 1) * (Math.Abs(A.Y - B.Y) + 1) * (Math.Abs(A.Z - B.Z) + 1);
        if (volume > 4_000_000) return 0; // a giant box: not worth the look
        for (int z = Math.Min(A.Z, B.Z); z <= Math.Max(A.Z, B.Z); z++)
        for (int y = Math.Min(A.Y, B.Y); y <= Math.Max(A.Y, B.Y); y++)
        for (int x = Math.Min(A.X, B.X); x <= Math.Max(A.X, B.X); x++)
        {
            var p = new TilePos(x, y, z);
            if (!sim.Designations.TryGet(p, out var k) || k != Kind) continue;
            foreach (var q in (ReadOnlySpan<TilePos>)[p.Offset(1, 0, 0), p.Offset(-1, 0, 0), p.Offset(0, 1, 0), p.Offset(0, -1, 0), p.Offset(0, 0, 1)])
                if (sim.World.InBounds(q) && sim.Water.IsWet(q)) { n++; break; }
        }
        return n;
    }
}

/// <summary>Stairs through a box of levels: down on top, up/down between, up at the bottom. Solid tiles are carved;
/// cells already open (a dug hall's floor, a shaft's gap) get a built stair (planks) instead, bottom first, so a shaft
/// dug down to a hall joins it.</summary>
public sealed record DesignateStairs(TilePos A, TilePos B) : Command
{
    public override string Apply(ColonySim sim)
    {
        int carved = sim.Designations.DesignateStairs(A, B, Player);
        int top = Math.Max(A.Z, B.Z), bottom = Math.Max(1, Math.Min(A.Z, B.Z)), built = 0;
        for (int z = bottom; z <= top; z++)
        {
            var type = top == bottom ? TileType.UpDownStair : z == top ? TileType.DownStair : z == bottom ? TileType.UpStair : TileType.UpDownStair;
            for (int x = Math.Min(A.X, B.X); x <= Math.Max(A.X, B.X); x++)
            for (int y = Math.Min(A.Y, B.Y); y <= Math.Max(A.Y, B.Y); y++)
            {
                var cell = new TilePos(x, y, z);
                if (sim.World.InBounds(cell) && sim.World.Get(cell) == TileType.Air && sim.Constructions.PlaceStair(cell, type, Player) is not null) built++;
            }
        }
        string builtNote = built > 0 ? $", {built} built from planks where the cell is already open" : "";
        return $"Stairs: designated {carved} tiles{builtNote}{sim.Designations.LimitNote}";
    }
}

/// <summary>
/// Chop or gather every suitable plant in a 2D area, whatever the level, on the layer of the world the order was painted
/// on: <paramref name="At"/> is an open cell where the drag began (the land's surface, a sky island, a cavern), and only
/// plants in that same layer are marked (<see cref="VoxelWorld.LayerOf"/>). Without it, every layer.
/// </summary>
public sealed record DesignatePlants(DesignationKind Kind, int X0, int Y0, int X1, int Y1, TilePos? At = null) : Command
{
    public override string Apply(ColonySim sim)
    {
        sim.Designations.LimitReached = false;
        int n = sim.Designations.DesignatePlantArea(Kind, X0, Y0, X1, Y1, Player, At);
        return Kind == DesignationKind.Chop ? $"Chop trees: marked {n} trees{sim.Designations.LimitNote}" : $"Gather plants: marked {n} ripe plants{sim.Designations.LimitNote}";
    }
}

/// <summary>Cancels plant orders of one kind in a 2D area, on the layer of <paramref name="At"/> (every layer without it).</summary>
public sealed record CancelPlants(DesignationKind Kind, int X0, int Y0, int X1, int Y1, TilePos? At = null) : Command
{
    public override string Apply(ColonySim sim) =>
        $"Cancelled {sim.Designations.CancelPlantArea(Kind, X0, Y0, X1, Y1, Player, At)} {(Kind == DesignationKind.Chop ? "chop" : "gather")} orders";
}

/// <summary>
/// The general cancel box: designations in it (and on the cells above its ground) and plans not yet built. It never
/// touches stockpiles or farms: those are zones, taken away only with <see cref="RemoveZones"/> (a cancel box drawn
/// over a farm to call off a gather order used to delete the farm with it).
/// </summary>
public sealed record CancelOrders(TilePos A, TilePos B) : Command
{
    public override string Apply(ColonySim sim)
    {
        int orders = sim.Designations.CancelBox(A with { Z = Math.Min(A.Z, B.Z) }, B with { Z = Math.Max(A.Z, B.Z) + 1 }, Player);
        // Every plan in the box too: walls, doors, windows, floors, roofs, racks, waterworks and room parts not yet built.
        int plans = sim.Constructions.CancelBox(A, B, Player) + sim.Rooms.RemovePartsIn(A, B, Player, onlyPlanned: true)
                  + sim.Conveyors.RemoveIn(sim, A, B, Player, onlyPlanned: true); // belts not finished yet
        int moves = sim.Relocations.CancelIn(sim, A, B, Player); // moves of pieces in it, or bound into it
        return $"Cancelled {orders} designations and {plans} plans" + (moves > 0 ? $"; called off {moves} moves" : "");
    }
}

/// <summary>Takes stockpile cells (trade depots too) and/or farm plots out of a box. Crops and goods stay where they are.</summary>
public sealed record RemoveZones(TilePos A, TilePos B, bool Stockpiles, bool Farms) : Command
{
    public override string Apply(ColonySim sim)
    {
        int zones = Stockpiles ? sim.Stockpiles.RemoveBox(A, B, Player) : 0;
        int plots = Farms ? sim.Farms.RemoveBox(A, B, Player) : 0;
        var parts = new List<string>();
        if (Stockpiles) parts.Add($"{zones} stockpile cells");
        if (Farms) parts.Add($"{plots} farm plots");
        return parts.Count == 0 ? "Nothing to remove" : $"Removed {string.Join(" and ", parts)}";
    }
}

/// <summary>
/// Takes down everything built in a box (on the cells above its ground), at once, leaving its materials: thin walls,
/// doors and windows on any edge touching the box, floors and roofs, storage racks, water wheels and pumps, and room
/// parts. Plans there are cancelled too. (Solid dam walls are tiles: dig them out.)
/// </summary>
public sealed record Demolish(TilePos A, TilePos B) : Command
{
    public override string Apply(ColonySim sim)
    {
        int x0 = Math.Min(A.X, B.X), x1 = Math.Max(A.X, B.X), y0 = Math.Min(A.Y, B.Y), y1 = Math.Max(A.Y, B.Y);
        int z0 = Math.Min(A.Z, B.Z) + 1, z1 = Math.Max(A.Z, B.Z) + 1;
        int plans = sim.Constructions.CancelBox(A, B, Player);
        int walls = 0, structures = sim.Conveyors.RemoveIn(sim, A, B, Player, onlyPlanned: false); // whole belts with a tile in the box
        for (int z = z0; z <= z1; z++)
        for (int y = y0 - 1; y <= y1; y++)
        for (int x = x0 - 1; x <= x1; x++)
        {
            var c = new TilePos(x, y, z);
            if (!sim.World.InBounds(c)) continue;
            // Edges owned by this cell (east, north) that touch the box: inside it or on its outline.
            if (y >= y0 && x <= x1 && sim.Constructions.Demolish(c, EdgeInfo.East, sim.Items)) walls++;
            if (x >= x0 && y <= y1 && sim.Constructions.Demolish(c, EdgeInfo.North, sim.Items)) walls++;
            if (x < x0 || y < y0) continue;
            if (sim.Stockpiles.Racks.ContainsKey(c) && sim.Stockpiles.OwnerOf(c) != Player) continue; // another colony's rack
            if (sim.RemoveStructure(c)) structures++;
        }
        int covers = sim.Constructions.ClearCoverBox(StructureKind.Floor, A, B, sim.Items, Player)
                   + sim.Constructions.ClearCoverBox(StructureKind.Roof, A, B, sim.Items, Player);
        // Built parts leave their materials (blueprints leave whatever was delivered, as ever).
        var built = new List<Part>();
        for (int z = z0; z <= z1; z++)
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
            if (sim.Rooms.PartAt(new TilePos(x, y, z)) is { Built: true } p && p.Room.Faction == Player && !built.Contains(p)) built.Add(p);
        int parts = sim.Rooms.RemovePartsIn(A, B, Player);
        Refund(sim, built);
        structures += sim.Relocations.ScrapIn(sim, A, B, Player); // statues and stations lying loose, half-way through a move
        // Upper floors that rested on what came down give way (DeckSupport).
        int fell = walls + structures + covers > 0 ? DeckSupport.AfterRemoval(sim, new TilePos(x0 - 1, y0 - 1, z0), new TilePos(x1 + 1, y1 + 1, z1)) : 0;
        return $"Demolished {walls} wall pieces, {covers} floors and roofs, {structures} structures, {parts} workshop parts; cancelled {plans} plans" +
               (fell > 0 ? $"; {fell} cells of upper floor above gave way" : "");
    }
}

public sealed record AddStockpile(TilePos A, TilePos B) : Command
{
    public override string Apply(ColonySim sim) => $"Stockpile: zoned {sim.Stockpiles.AddFloorBox(A, B, Player)} cells";
}

public sealed record AddFarm(PlantKind Crop, TilePos A, TilePos B) : Command
{
    public override string Apply(ColonySim sim)
    {
        int n = sim.Farms.AddFloorBox(Crop, A, B, Player);
        return n > 0 ? $"Farm plot ({Lower(PlantInfo.Name(Crop))}): zoned {n} plots"
            : PlantInfo.IsCave(Crop) ? $"No plots: {Lower(PlantInfo.Name(Crop))} need a solid floor under a roof"
            : PlantInfo.IsAquatic(Crop) ? "No plots: the water's crops need a free bed (they grow once water stands over it)" : "No plots: crops need free grass or soil";
    }
}

/// <summary>Full stone wall cells (dams, canals), stacking on walls below.</summary>
public sealed record PlaceWalls(TilePos A, TilePos B) : Command
{
    public override string Apply(ColonySim sim)
    {
        int n = sim.Constructions.PlaceWalls(A, B, Player);
        return n > 0 ? $"Stone blocks: {n} planned (each needs 1 stone and a builder)" : "Stone blocks: no open cell with ground or a block below in that box";
    }
}

public sealed record CancelWalls(TilePos A, TilePos B) : Command
{
    public override string Apply(ColonySim sim) => $"Cancelled {sim.Constructions.CancelBox(A, B, Player)} wall blueprints";
}

/// <summary>Debug: completes every designation at once (top-down, as colonists would).</summary>
public sealed record DebugCompleteAll : Command
{
    public override string Apply(ColonySim sim)
    {
        var all = sim.Designations.All.Keys.Where(p => sim.Designations.OwnerOf(p) == Player).ToList();
        all.Sort((p, q) => q.Z != p.Z ? q.Z.CompareTo(p.Z) : q.Y != p.Y ? q.Y.CompareTo(p.Y) : q.X.CompareTo(p.X));
        foreach (var p in all) sim.CompleteDesignation(p);
        return $"Debug: completed {all.Count} designations";
    }
}

// ---- Rooms and parts -------------------------------------------------------------------------------------

/// <summary>Paints a room of a workshop type (or a home) over the floor in a box.</summary>
public sealed record PaintRoom(string RoomTypeId, TilePos A, TilePos B) : Command
{
    public override string Apply(ColonySim sim)
    {
        var type = Catalog.RoomType(RoomTypeId);
        if (!type.IsCulture && Folk.BorderBlock(sim, Player, A, B) is { } border) return border; // a rival's culture holds it (a cultural site may contest it)
        int n = sim.Rooms.Paint(type, A, B, Player);
        if (n <= 0) return $"{type.Name}: no free floor in that box";
        // A home keeps to one level: over uneven ground the box becomes a home per level (say so, or it looks like a bug).
        int x0 = Math.Min(A.X, B.X), x1 = Math.Max(A.X, B.X), y0 = Math.Min(A.Y, B.Y), y1 = Math.Max(A.Y, B.Y);
        int pieces = type.IsHome ? sim.Rooms.All.Count(r => r.Type == type && r.Faction == Player && r.Cells.Any(c => c.X >= x0 && c.X <= x1 && c.Y >= y0 && c.Y <= y1)) : 1;
        // Cells still to be dug don't join (a room is floor): say so, or a half-made room looks like a bug (a playtest).
        int z0 = Math.Min(A.Z, B.Z), z1 = Math.Max(A.Z, B.Z) + 1, pending = 0;
        foreach (var (p, kind) in sim.Designations.All)
            if (kind is Orders.DesignationKind.Dig && p.X >= x0 && p.X <= x1 && p.Y >= y0 && p.Y <= y1 && p.Z >= z0 && p.Z <= z1) pending++;
        string undug = pending > 0 ? $" ({pending} cells still to be dug: paint again once they are)" : "";
        return pieces > 1
            ? $"{type.Name}: marked out {n} floor cells, as {pieces} homes: the ground is uneven and a home keeps to one level (dig or build it level, or join levels with stairs inside){undug}"
            : $"{type.Name}: marked out {n} floor cells{undug}";
    }
}

public sealed record EraseRoom(TilePos A, TilePos B) : Command
{
    public override string Apply(ColonySim sim)
    {
        var built = sim.Rooms.BuiltPartsIn(A, B, Player); // they come down with their cells, leaving their materials
        int cells = sim.Rooms.Erase(A, B, Player);
        Refund(sim, built);
        return built.Count == 0 ? $"Erased {cells} room cells" : $"Erased {cells} room cells and took down {built.Count} parts";
    }
}

/// <summary>Places a part (a blueprint unless instant build) with its origin cell, rotation and size.</summary>
public sealed record PlacePart(string PartId, TilePos Origin, bool Rotated, int Size) : Command
{
    public override string Apply(ColonySim sim)
    {
        var part = Catalog.Part(PartId);
        if (sim.Rooms.RoomAt(Origin) is { } room && room.Faction != Player) return "That room belongs to another colony";
        string name = Lower(PartInfo.Name(part, Size));
        var placed = sim.Rooms.Place(part, Origin, Rotated, Size);
        return placed is not null
            ? placed.Built ? $"Placed a {name} in {placed.Room.Name}"
                : $"Placed a {name} blueprint in {placed.Room.Name}: needs {placed.Cost.Count} {Mat(placed.Cost.Material)} and a builder"
            : $"Can't place {name}: {sim.Rooms.CanPlace(part, Origin, Rotated, Size)}";
    }
}

public sealed record RemoveParts(TilePos A, TilePos B) : Command
{
    public override string Apply(ColonySim sim)
    {
        var built = sim.Rooms.BuiltPartsIn(A, B, Player);
        int n = sim.Rooms.RemovePartsIn(A, B, Player);
        Refund(sim, built);
        return $"Removed {n} parts";
    }
}

/// <summary>Switches the machine covering this cell to its next (or previous) recipe.</summary>
public sealed record CycleRecipe(TilePos Cell, bool Back) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.PartAt(Cell) is not { Role: PartRole.Machine } machine) return "No machine there";
        if (machine.Room.Faction != Player) return "That machine belongs to another colony";
        return sim.Rooms.CycleRecipe(machine, Back)
            ? $"{machine.Name} in {machine.Room.Name} now makes {Lower(machine.Recipe!.Name)}: {machine.Recipe.Describe()}"
            : $"{machine.Name} only makes {Lower(machine.Recipe!.Name)}";
    }
}

/// <summary>
/// Sets the machine covering this cell to make <see cref="Item"/> (an item id: one of its station's recipes). With
/// <see cref="Alike"/>, every machine of the same station in that workshop that made what this one made switches too
/// (Inspect groups machines that way, and its output cards set the whole group).
/// </summary>
public sealed record SetMachineRecipe(TilePos Cell, string Item, bool Alike) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.PartAt(Cell) is not { Role: PartRole.Machine } machine) return "No machine there";
        if (machine.Room.Faction != Player) return "That machine belongs to another colony";
        if (!Catalog.TryItem(Item, out var item) || machine.Type.Recipes.FirstOrDefault(r => r.Output == item) is not { } recipe)
            return $"{machine.Name} can't make that";
        var machines = Rooms.Alike(machine, Alike);
        int n = 0;
        foreach (var m in machines) if (sim.Rooms.SetRecipe(m, recipe)) n++;
        if (n == 0) return $"{machine.Name} already makes {Lower(recipe.Name)}";
        string what = n == 1 ? machine.Name : $"{n} machines";
        return $"{what} in {machine.Room.Name} now make{(n == 1 ? "s" : "")} {Lower(recipe.Name)}: {recipe.Describe()}";
    }

    /// <summary>The machine's station recipe making an item id, or why there is none.</summary>
    internal static (Recipe? Recipe, string? Why) RecipeOf(ColonySim sim, TilePos cell, string item, int player, out Part? machine)
    {
        machine = null;
        if (sim.Rooms.PartAt(cell) is not { Role: PartRole.Machine } m) return (null, "No machine there");
        machine = m;
        if (m.Room.Faction != player) return (null, "That machine belongs to another colony");
        if (!Catalog.TryItem(item, out var it) || m.Type.Recipes.FirstOrDefault(r => r.Output == it) is not { } recipe) return (null, $"{m.Name} can't make that");
        return (recipe, null);
    }
}

/// <summary>
/// Adds <see cref="Item"/> to what the machine covering this cell makes (<see cref="On"/>), or drops it (never its last):
/// its batches are split between its orders by priority. <see cref="Alike"/>: every machine of the same station in that
/// workshop making the same set of things too (Inspect's cards set the whole group).
/// </summary>
public sealed record SetRecipeOrder(TilePos Cell, string Item, bool On, bool Alike) : Command
{
    public override string Apply(ColonySim sim)
    {
        var (recipe, why) = SetMachineRecipe.RecipeOf(sim, Cell, Item, Player, out var machine);
        if (recipe is null) return why!;
        int n = 0;
        foreach (var m in Rooms.Alike(machine!, Alike)) if (sim.Rooms.SetOrder(m, recipe, On)) n++;
        if (n == 0) return On ? $"{machine!.Name} already makes {Lower(recipe.Name)}" : $"{machine!.Name} must make something: pick another first";
        string what = n == 1 ? machine!.Name : $"{n} machines";
        return On ? $"{what} in {machine!.Room.Name} also make{(n == 1 ? "s" : "")} {Lower(recipe.Name)} now (priority {RecipeOrder.DefaultPriority})"
            : $"{what} in {machine!.Room.Name} no longer make{(n == 1 ? "s" : "")} {Lower(recipe.Name)}";
    }
}

/// <summary>Sets the priority (1..10, its share of the batches) of one of the machine's orders; <see cref="Alike"/> as in <see cref="SetRecipeOrder"/>.</summary>
public sealed record SetRecipePriority(TilePos Cell, string Item, int Priority, bool Alike) : Command
{
    public override string Apply(ColonySim sim)
    {
        var (recipe, why) = SetMachineRecipe.RecipeOf(sim, Cell, Item, Player, out var machine);
        if (recipe is null) return why!;
        int n = 0;
        foreach (var m in Rooms.Alike(machine!, Alike)) if (sim.Rooms.SetPriority(m, recipe, Priority)) n++;
        int now = machine!.OrderOf(recipe)?.Priority ?? 0;
        return n == 0 && now == 0 ? $"{machine.Name} doesn't make {Lower(recipe.Name)}" : $"{Lower(recipe.Name)} at priority {now} of {RecipeOrder.MaxPriority}";
    }
}

/// <summary>
/// Sets this colony's harvest limit for a crop (<see cref="Nature.PlantKind"/> as an int): once it holds
/// <see cref="Limit"/> of the crop's yield, its ripe crops are left standing until stock falls (0: no limit).
/// </summary>
public sealed record SetHarvestLimit(int Crop, int Limit) : Command
{
    public override string Apply(ColonySim sim)
    {
        var crop = (Nature.PlantKind)Crop;
        if (Array.IndexOf(Nature.Farms.Crops, crop) < 0 || Nature.PlantInfo.Harvest(crop) is not { } yield) return "Not a crop";
        sim.Farms.SetLimit(Player, crop, Limit);
        int now = sim.Farms.LimitOf(Player, crop);
        string name = Nature.PlantInfo.Name(crop).ToLowerInvariant();
        return now == 0 ? $"{name} is harvested without limit" : $"{name} is harvested until {now} {yield.Name.ToLowerInvariant()} are in store";
    }
}

/// <summary>Sets one order's stock limit: its batches stop once the colony holds <see cref="Limit"/> of it (0: no limit).</summary>
public sealed record SetOrderLimit(TilePos Cell, string Item, int Limit) : Command
{
    public override string Apply(ColonySim sim)
    {
        var (recipe, why) = SetMachineRecipe.RecipeOf(sim, Cell, Item, Player, out var machine);
        if (recipe is null) return why!;
        if (!sim.Rooms.SetLimit(machine!, recipe, Limit)) return $"{machine!.Name} doesn't make {Lower(recipe.Name)}";
        int limit = machine!.OrderOf(recipe)!.Limit;
        return limit == 0 ? $"the colony makes {Lower(recipe.Name)} without limit" : $"the colony keeps {limit} {Lower(recipe.Name)} in store (every machine making it stops there)";
    }
}

/// <summary>
/// Sets who places the crates of the workshop covering this cell: the player by hand (<see cref="Hand"/>), or the workshop
/// itself, a crate for each input and product of its machines (<see cref="Rooms.KeepCrates"/>; the default).
/// </summary>
public sealed record SetCrates(TilePos Cell, bool Hand) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.RoomAt(Cell) is not { } room) return "No workshop there";
        if (room.Faction != Player) return "That workshop belongs to another colony";
        sim.Rooms.SetHandCrates(room, Hand);
        return Hand ? $"{room.Name}: you place its crates" : $"{room.Name} keeps its own crates";
    }
}

/// <summary>
/// Grants (or ends) a guild charter for the workshop covering this cell: folk from the halls work its goods machines and
/// colonists leave them be (<see cref="Agents.Guilds"/>). A charter needs the workshop proven by hand first.
/// </summary>
public sealed record CharterGuild(TilePos Cell, bool On) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.RoomAt(Cell) is not { } room) return "No workshop there";
        if (room.Faction != Player) return "That workshop belongs to another colony";
        if (!On)
        {
            if (!room.Chartered) return $"{room.Name} has no charter";
            sim.Rooms.SetCharter(room, false);
            return $"{room.Name}'s charter ends: colonists work it again";
        }
        if (room.Chartered) return $"{room.Name} is already a guild";
        if (sim.Factions[room.Faction].Folk.CharterBlock(sim, room) is { } why) return why; // proven, and a guild seat free
        sim.Rooms.SetCharter(room, true);
        if (!sim.Factions[room.Faction].Folk.SpheresOver(room).Any()) sim.Council.CharteredBeyond(sim, room.Faction); // the Guildmaster's charter beyond the spheres
        string warn = Guilds.SelfNeed(room) is { } loop
            ? $". Careful: its crews must be {loop.Tier.Name}, and {loop.Tier.Name} need {Lower(loop.Need.Name)}, which it makes ({Lower(loop.Item.Name)}). " +
              $"If the halls fall below {loop.Tier.Name} it stops and can't lift them back: end the charter then"
            : "";
        return $"{room.Name} is chartered: folk from the halls will work it{warn}";
    }
}

/// <summary>
/// Changes what the farm field covering this cell grows (<see cref="Farms.SetCrop"/>): what stands is harvested as it is,
/// then the new crop sown. <see cref="Crop"/> is a <see cref="PlantKind"/> number, one of <see cref="Farms.Crops"/>.
/// </summary>
public sealed record SetFarmCrop(TilePos Cell, int Crop) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (!sim.Farms.Contains(Cell)) return "No farm field there";
        if (sim.Farms.OwnerOf(Cell) != Player) return "That field belongs to another colony";
        var crop = (PlantKind)Crop;
        if (Array.IndexOf(Farms.Crops, crop) < 0) return "Not a crop";
        var field = sim.Farms.FieldOf(Cell, Player);
        int n = sim.Farms.SetCrop(field, crop, Player);
        return n == 0 ? $"The field already grows {PlantInfo.Name(crop).ToLowerInvariant()}" : $"{n} plots turn to {PlantInfo.Name(crop).ToLowerInvariant()}";
    }
}

/// <summary>
/// Hands the farm field holding <see cref="Cell"/> (its joined plots) to the colony's folk, or gives it back to the
/// colonists: farm hands from the halls (one per <see cref="Balance.FolkFarmPlots"/> plots, from the folk the guilds
/// leave) sow and reap it, and porters carry the crop in (<see cref="Nature.Farms.SetFolkField"/>).
/// </summary>
public sealed record FolkField(TilePos Cell, bool On) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (!sim.Farms.Contains(Cell)) return "No farm field there";
        if (sim.Farms.OwnerOf(Cell) != Player) return "That field belongs to another colony";
        if (sim.Factions[Player].IsCiv) return "Not a colony"; // a civilization tends its own
        bool was = sim.Farms.IsFolk(Cell);
        int plots = sim.Farms.SetFolkField(Cell, Player, On);
        if (!On) return was ? $"Colonists farm the field again ({plots} plots)" : "Colonists already farm that field";
        int hands = (plots + Balance.FolkFarmPlots - 1) / Balance.FolkFarmPlots;
        int folk = sim.Factions[Player].Folk.Districts.Sum(d => d.Count);
        return $"The folk farm the field ({plots} plots): it wants {hands} hands from the halls" +
               (folk == 0 ? ", and you have no folk yet: colonists keep it until halls fill" : "");
    }
}

/// <summary>
/// How many porters the hall covering this cell sends out to haul (-1: its automatic share, one per
/// <see cref="Balance.FolkPerPorter"/> folk). Porters are folk: they haul and nothing else, and guilds crew only from
/// the folk who stay in.
/// </summary>
public sealed record SetPorters(TilePos Cell, int Count) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.RoomAt(Cell) is not { } room || !room.Type.IsHall) return "No hall there";
        if (room.Faction != Player) return "That hall belongs to another colony";
        var folk = sim.Factions[room.Faction].Folk;
        if (folk.DistrictOf(room) is not { } d) return "No hall there";
        folk.SetPorters(d, Math.Min(Count, 10_000));
        return d.PorterSetting < 0
            ? $"{room.Name} sends one porter per {Balance.FolkPerPorter} folk ({d.Porters} now)"
            : $"{room.Name} sends {d.PorterSetting} porters{(d.Porters < d.PorterSetting ? $" (it has {d.Count} folk)" : "")}";
    }
}

/// <summary>Sets how many levies the hall covering this cell raises (0: none): folk under arms (<see cref="Folk"/>).</summary>
public sealed record SetLevy(TilePos Cell, int Count) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.RoomAt(Cell) is not { } room || !room.Type.IsHall) return "No hall there";
        if (room.Faction != Player) return "That hall belongs to another colony";
        var folk = sim.Factions[room.Faction].Folk;
        if (folk.DistrictOf(room) is not { } d) return "No hall there";
        folk.SetLevy(d, Math.Min(Count, 10_000));
        return d.LevySetting == 0
            ? $"{room.Name} stands its levy down"
            : $"{room.Name} raises {d.LevySetting} levies{(d.Levy < d.LevySetting ? $" (it has {d.Count} folk)" : "")}";
    }
}

/// <summary>Calls the levy in every hall of the colony (one in <see cref="Balance.FolkPerLevy"/> of its folk) or stands it all down.</summary>
public sealed record CallLevy(bool On) : Command
{
    public override string Apply(ColonySim sim)
    {
        var folk = sim.Factions[Player].Folk;
        if (folk.Districts.Count == 0) return "No halls: the levy is raised from the folk of the halls";
        int n = folk.CallLevy(On);
        return On ? $"The levy is called: {n} folk take up arms (they fetch what gear lies in the stores and muster at their halls: draft them to move with the squad)" : "The levy stands down: the folk go home";
    }
}

/// <summary>
/// The draft window (G), for one hall (the hall covering <see cref="Cell"/>) or, with a cell off the map (z &lt; 0), every hall
/// of the colony: how many levies it raises (<see cref="Levy"/>: a count; -1 keeps what it raises; -2 its usual share, one in
/// <see cref="Balance.FolkPerLevy"/> of its folk) and whether they march with the squad (<see cref="Squad"/>: those under arms
/// are drafted or stood at ease, and new ones step out the same way).
/// </summary>
public sealed record MusterHall(TilePos Cell, int Levy, bool Squad) : Command
{
    public override string Apply(ColonySim sim)
    {
        var folk = sim.Factions[Player].Folk;
        List<FolkDistrict> halls;
        if (Cell.Z < 0) halls = folk.Districts.ToList();
        else
        {
            if (sim.Rooms.RoomAt(Cell) is not { } room || !room.Type.IsHall) return "No hall there";
            if (room.Faction != Player) return "That hall belongs to another colony";
            if (folk.DistrictOf(room) is not { } d) return "No hall there";
            halls = [d];
        }
        if (halls.Count == 0) return "No halls: the levy is raised from the folk of the halls";
        int raised = 0;
        foreach (var d in halls)
        {
            if (Levy >= 0) folk.SetLevy(d, Math.Min(Levy, 10_000));
            else if (Levy == -2) folk.SetLevy(d, d.Count > 0 ? Math.Max(1, d.Count / Balance.FolkPerLevy) : 0);
            folk.SetSquad(d, Squad);
            raised += d.Levy;
        }
        var ids = new HashSet<int>(halls.Select(d => d.Room.Id));
        foreach (var c in sim.Colonists)
        {
            if (!c.IsLevy || c.Faction != Player || c.Dead || c.IsCaptive || !ids.Contains(c.LevyOf) || sim.Scouting.IsScout(c.Id)) continue;
            if (Squad) c.JoinSquad();
            else c.StandAtEase(sim);
        }
        string what = halls.Count == 1 ? halls[0].Room.Name : "Every hall";
        return raised == 0 ? $"{what}: no levy raised"
            : Squad ? $"{what}: {raised} levies under arms, marching with the squad (send them with squad orders)"
            : $"{what}: {raised} levies under arms, at ease at their halls";
    }
}

/// <summary>
/// Raises the cultural site covering this cell a rank: a site becomes a monument (rank I), a monument rises toward rank
/// V. Each rank asks for floor, folk in reach, a hall of some tier, upkeep kept for days and sometimes a keystone
/// (<see cref="Folk.NextRank"/>); its gifts then reach a wider sphere.
/// </summary>
public sealed record RaiseMonument(TilePos Cell) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.RoomAt(Cell) is not { } room || !room.Type.IsCulture) return "No cultural site there";
        if (room.Faction != Player) return "That belongs to another colony";
        var folk = sim.Factions[room.Faction].Folk;
        if (folk.SiteNow(sim, room) is not { } site) return "No cultural site there";
        if (folk.RaiseBlock(sim, site) is { } why) return why;
        return folk.Raise(sim, site);
    }
}

/// <summary>Names the cultural site covering this cell (empty: by its type and number again). At most 40 characters.</summary>
public sealed record NameMonument(TilePos Cell, string Name) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.RoomAt(Cell) is not { } room || !room.Type.IsCulture) return "No cultural site there";
        if (room.Faction != Player) return "That belongs to another colony";
        var folk = sim.Factions[room.Faction].Folk;
        if (folk.SiteNow(sim, room) is not { } site) return "No cultural site there";
        string before = room.Name;
        folk.Rename(sim, site, Name ?? "");
        return room.Title is null ? $"{before} goes by {room.Name} again" : $"{before} is now called {room.Name}";
    }
}

/// <summary>Buys the next level of a monument's perk (its index in the kind's perks) from its store.</summary>
public sealed record BuyPerk(TilePos Cell, int Perk) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.RoomAt(Cell) is not { } room || !room.Type.IsCulture) return "No monument there";
        if (room.Faction != Player) return "That belongs to another colony";
        var folk = sim.Factions[room.Faction].Folk;
        if (folk.SiteNow(sim, room) is not { } site) return "No monument there";
        if (folk.PerkBlock(sim, site, Perk) is { } why) return why;
        return folk.BuyPerk(sim, site, Perk);
    }
}

/// <summary>Raises a rank V monument into its kind's great work (one in the world): goods from its crates, a cost from
/// its store; its gifts then reach the whole colony (<see cref="Folk.GreatBlock"/>).</summary>
public sealed record MakeGreatWork(TilePos Cell) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.RoomAt(Cell) is not { } room || !room.Type.IsCulture) return "No monument there";
        if (room.Faction != Player) return "That belongs to another colony";
        var folk = sim.Factions[room.Faction].Folk;
        if (folk.SiteNow(sim, room) is not { } site) return "No monument there";
        if (folk.GreatBlock(sim, site) is { } why) return why;
        return folk.MakeGreat(sim, site);
    }
}

/// <summary>Holds a festival at a monument, paid from its store: its sphere's folk flock to it for half a day.</summary>
public sealed record HoldFestival(TilePos Cell) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.RoomAt(Cell) is not { } room || !room.Type.IsCulture) return "No monument there";
        if (room.Faction != Player) return "That belongs to another colony";
        var folk = sim.Factions[room.Faction].Folk;
        if (folk.SiteNow(sim, room) is not { } site) return "No monument there";
        if (folk.FestivalBlock(sim, site) is { } why) return why;
        return folk.Festival(sim, site);
    }
}

/// <summary>Appoints a colonist (by id; -1 dismisses) keeper of a monument: its gifts rise while they live.</summary>
public sealed record AppointKeeper(TilePos Cell, int Colonist) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.RoomAt(Cell) is not { } room || !room.Type.IsCulture) return "No monument there";
        if (room.Faction != Player) return "That belongs to another colony";
        var folk = sim.Factions[room.Faction].Folk;
        if (folk.SiteNow(sim, room) is not { } site) return "No monument there";
        if (folk.KeeperBlock(sim, site, Colonist) is { } why) return why;
        return folk.Appoint(sim, site, Colonist);
    }
}

// ---- Structures, walls, floors and roofs --------------------------------------------------------------------

/// <summary>A water wheel or pump blueprint in a cell, facing 0..3 (east, south, west, north).</summary>
public sealed record PlaceStructure(StructureKind Kind, TilePos Cell, int Facing) : Command
{
    public override string Apply(ColonySim sim)
    {
        string name = Lower(Constructions.Name(Kind));
        if (Kind == StructureKind.Drawbridge) return new PlaceDrawbridge(Cell, Facing, 1, DoorMaterials.Wood) { Player = Player }.Apply(sim); // one lane of wood
        if (Kind == StructureKind.Pump) return new PlacePump(Cell, Facing, 1) { Player = Player }.Apply(sim); // a stack of one
        var bp = sim.Constructions.Place(Kind, Cell, Facing, Player);
        return bp is not null
            ? $"Placed a {name} blueprint: needs {bp.Cost.Count} {Mat(bp.Cost.Material)} and a builder"
            : $"Can't place a {name}: {sim.Constructions.CanPlace(Kind, Cell, Facing)}";
    }
}

/// <summary>A run of pipe dragged from one cell to another, planned in one go (<see cref="Constructions.PlacePipeRun"/>): along
/// x, then y, then up or down; gaps over open air up to <see cref="Balance.PipeSpanMax"/> wide spanned.</summary>
public sealed record PlacePipeRun(TilePos A, TilePos B) : Command
{
    public override string Apply(ColonySim sim)
    {
        var placed = sim.Constructions.PlacePipeRun(A, B, Player, out string? why);
        string rest = why is null ? "" : $" ({why})";
        return placed.Count > 0 ? $"Placed {placed.Count} lengths of pipe: a plank each and a builder{rest}" : $"Can't lay pipe there{rest}";
    }
}

/// <summary>Removes built waterworks in a box (and the cell above its ground) and cancels blueprints there.</summary>
public sealed record RemoveStructures(TilePos A, TilePos B) : Command
{
    public override string Apply(ColonySim sim)
    {
        int built = 0;
        for (int z = Math.Min(A.Z, B.Z); z <= Math.Max(A.Z, B.Z) + 1; z++)
        for (int y = Math.Min(A.Y, B.Y); y <= Math.Max(A.Y, B.Y); y++)
        for (int x = Math.Min(A.X, B.X); x <= Math.Max(A.X, B.X); x++)
        {
            var c = new TilePos(x, y, z);
            if (sim.Stockpiles.Racks.ContainsKey(c) && sim.Stockpiles.OwnerOf(c) != Player) continue; // another colony's rack
            if (sim.RemoveStructure(c)) built++;
        }
        built += sim.Conveyors.RemoveIn(sim, A, B, Player, onlyPlanned: false);
        return $"Took down {built} structures, cancelled {sim.Constructions.CancelBox(A, B, Player)} blueprints";
    }
}

/// <summary>Storage racks on every stockpile cell of this colony in a box (on the cells above its ground), fronts facing 0..3.</summary>
public sealed record PlaceRacks(TilePos A, TilePos B, int Facing) : Command
{
    public override string Apply(ColonySim sim)
    {
        int n = 0, planks = 0;
        string? why = null;
        for (int z = Math.Min(A.Z, B.Z); z <= Math.Max(A.Z, B.Z); z++)
        for (int y = Math.Min(A.Y, B.Y); y <= Math.Max(A.Y, B.Y); y++)
        for (int x = Math.Min(A.X, B.X); x <= Math.Max(A.X, B.X); x++)
        {
            var cell = new TilePos(x, y, z + 1);
            if (!sim.World.InBounds(cell) || !TileInfo.IsSolid(sim.World.Get(x, y, z))) continue;
            if (sim.Stockpiles.Contains(cell) && sim.Stockpiles.OwnerOf(cell) != Player) continue;
            if (sim.Constructions.Place(StructureKind.Rack, cell, Facing, Player) is { } bp) { n++; planks += bp.Cost.Count; }
            else why ??= sim.Constructions.CanPlace(StructureKind.Rack, cell);
        }
        return n > 0 ? $"Planned {n} storage racks: {planks} planks and builders" : $"No racks placed: {why ?? "no floor in the box"}";
    }
}

/// <summary>A thin wall, door or window on one cell edge.</summary>
public sealed record PlaceEdge(StructureKind Piece, TilePos Cell, int Side, int Material) : Command
{
    public override string Apply(ColonySim sim)
    {
        var bp = sim.Constructions.PlaceEdge(Piece, Cell, Side, Material, Player);
        string name = Lower(Constructions.Name(Piece));
        return bp is not null
            ? $"Planned a {name}: needs {bp.Cost.Count} {Mat(bp.Cost.Material)} and a builder"
            : $"Can't place a {name}: {sim.Constructions.CanPlaceEdge(Piece, Cell, Side)}";
    }
}

/// <summary>Cancels the planned piece on an edge, or takes the built one down (its material is left beside it).</summary>
public sealed record RemoveEdge(TilePos Cell, int Side) : Command
{
    public override string Apply(ColonySim sim) =>
        sim.Constructions.CancelEdge(Cell, Side, Player) ? "Cancelled the planned piece"
        : sim.Constructions.Demolish(Cell, Side, sim.Items) ? "Took the piece down (its material is left beside it)"
        : "Nothing on that edge";
}

/// <summary>
/// A straight line of edge pieces: from <see cref="Start"/> along its edge direction to coordinate <see cref="To"/>
/// (y for east edges, x for north edges). Remove takes pieces down instead.
/// </summary>
public sealed record EdgeLine(StructureKind Piece, TilePos Start, int Side, int To, int Material, bool Remove) : Command
{
    public IEnumerable<(TilePos Cell, int Side)> Edges()
    {
        if (Side == EdgeInfo.East)
            for (int y = Math.Min(Start.Y, To); y <= Math.Max(Start.Y, To); y++) yield return (Start with { Y = y }, Side);
        else
            for (int x = Math.Min(Start.X, To); x <= Math.Max(Start.X, To); x++) yield return (Start with { X = x }, Side);
    }

    public override string Apply(ColonySim sim)
    {
        int done = 0;
        foreach (var (cell, side) in Edges().ToList())
        {
            if (Remove)
            {
                if (sim.Constructions.CancelEdge(cell, side, Player) || sim.Constructions.Demolish(cell, side, sim.Items)) done++;
            }
            else if (sim.Constructions.PlaceEdge(Piece, cell, side, Material, Player) is not null) done++;
        }
        return Remove ? $"Removed {done} wall pieces along the line" : $"Planned {done} {Lower(Constructions.Name(Piece))}s along the line";
    }
}

/// <summary>Walls of one material on every edge round a box of floor.</summary>
public sealed record PlaceOutline(TilePos A, TilePos B, int Material) : Command
{
    public override string Apply(ColonySim sim)
    {
        int n = sim.Constructions.PlaceOutline(A, B, Material, StructureKind.EdgeWall, Player);
        var (mat, _) = Constructions.Cost(StructureKind.EdgeWall, Material);
        return n > 0 ? $"Walls: {n} planned round the box ({n} {Mat(mat)}); add doors with the Door tool"
            : "Walls: none fit (already walled, or no floor beside the outline)";
    }
}

/// <summary>
/// A whole building over a box between ground tiles (<see cref="Houses"/>, the Auto-Structure tool): walls round each of
/// its storeys with <see cref="Windows"/> windows along each wall, a door, floors, stairs between storeys and a roof
/// unless rock roofs it. Nothing is planned if anything is in the way.
/// </summary>
public sealed record PlaceHouse(TilePos A, TilePos B, int Storeys, int Wall, int Floor, int Roof, int Windows = 0) : Command
{
    public override string Apply(ColonySim sim)
    {
        var plan = Houses.Survey(sim, A, B, Storeys, Windows);
        if (plan.Problem is { } why) return $"Can't plan the building: {why}";
        int floor = Math.Clamp(Floor, 1, FloorMaterials.Count - 1), roof = Math.Clamp(Roof, 1, RoofMaterials.Count - 1);
        var p = Houses.Place(sim, plan, WallMaterials.Clamp(Wall), floor, roof, Player);
        string storeys = plan.Storeys == 1 ? "one storey" : $"{plan.Storeys} storeys";
        string needs = string.Join(", ", p.Cost.Select(kv => $"{kv.Value} {Mat(kv.Key)}"));
        string roofed = p.Roofs == 0 ? "rock overhead for a roof" : p.Roofs < plan.Width * plan.Depth ? $"a roof of {p.Roofs} cells (rock covers the rest)" : "a roof";
        return $"Building planned, {plan.Width}x{plan.Depth}, {storeys}: {p.Walls} wall pieces, {(p.Door ? "a door, " : "")}" +
               $"{(p.Windows > 0 ? $"{p.Windows} windows, " : "")}" +
               $"{p.Floors + p.Decks} floor cells{(p.Stairs > 0 ? $", {p.Stairs} stairs" : "")}, {roofed}. Needs {needs}";
    }
}

/// <summary>
/// Lays down a copy of built things (<see cref="Copies"/>, the copy tool): <see cref="Copy"/> turned <see cref="Turns"/>
/// quarter turns with its footprint's corner at <see cref="Origin"/> (its lowest level there). Every piece is planned as
/// the build tools would plan it (blueprints wanting materials and builders), rooms are marked out and their stations
/// placed with each machine's orders. Nothing is planned if anything is in the way.
/// </summary>
public sealed record PlaceCopy(BuildCopy Copy, TilePos Origin, int Turns) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (Copy.IsEmpty) return "Nothing to copy";
        if (Copy.Width > Copies.MaxSide || Copy.Depth > Copies.MaxSide || Copy.Height > Copies.MaxHeight) return "Too big to copy";
        var laid = Copies.Lay(Copy, Origin, Turns);
        var conflicts = Copies.Survey(sim, Player, laid);
        if (conflicts.Count > 0)
            return conflicts.Count == 1 ? $"Can't place the copy: {conflicts[0].Why} at {conflicts[0].Cell}"
                : $"Can't place the copy: {conflicts[0].Why} ({conflicts.Count} cells in the way)";
        if (laid.Rooms.Count > 0)
        {
            var (w, d) = Copy.Turned(Turns);
            if (Folk.BorderBlock(sim, Player, Origin, Origin.Offset(w - 1, d - 1, Copy.Height - 1)) is { } border) return border;
        }
        var p = Copies.Place(sim, laid, Player);
        var bits = new List<string>();
        void Add(int n, string one, string many) { if (n > 0) bits.Add($"{n} {(n == 1 ? one : many)}"); }
        Add(p.Parts, "station", "stations");
        Add(p.Edges, "wall piece", "wall pieces");
        Add(p.Floors + p.Decks, "floor cell", "floor cells");
        Add(p.Stairs, "stair", "stairs");
        Add(p.Roofs, "roof cell", "roof cells");
        if (p.RoomCells > 0) bits.Add($"{p.RoomCells} room cells marked out");
        if (bits.Count == 0) return "Copy: everything in it is already there";
        string needs = p.Cost.Count == 0 ? "" : ". Needs " + string.Join(", ", p.Cost.Select(kv => $"{kv.Value} {Mat(kv.Key)}"));
        string orders = p.Orders > 0 ? $" ({p.Orders} orders set as in the original)" : "";
        string waiting = p.RoomCellsWaiting > 0 ? $". {p.RoomCellsWaiting} room cells wait for their floor: mark them out once it is built" : "";
        return $"Copy planned: {string.Join(", ", bits)}{orders}{needs}{waiting}";
    }
}

/// <summary>
/// A storey added on top of a building (<see cref="Houses.SurveyStorey"/>, the Add Storey tool): over a box whose corners'
/// level is the roof's (the new floor is the level above), any size the walls below hold up, jutting out on beams up to two
/// cells; the stairs carried on up, walls with <see cref="Windows"/> windows a wall, a roof with <see cref="Dormers"/>
/// dormers a side. Nothing is planned if anything is in the way.
/// </summary>
public sealed record AddStorey(TilePos A, TilePos B, int Wall, int Floor, int Roof, int Windows = 0, int Dormers = 0) : Command
{
    public override string Apply(ColonySim sim)
    {
        var plan = Houses.SurveyStorey(sim, A, B, Windows, Dormers);
        if (plan.Problem is { } why) return $"Can't add the storey: {why}";
        int floor = Math.Clamp(Floor, 1, FloorMaterials.Count - 1), roof = Math.Clamp(Roof, 1, RoofMaterials.Count - 1);
        var p = Houses.PlaceStorey(sim, plan, WallMaterials.Clamp(Wall), floor, roof, Player);
        string needs = string.Join(", ", p.Cost.Select(kv => $"{kv.Value} {Mat(kv.Key)}"));
        return $"Storey planned on level {plan.Z0}, {plan.Width}x{plan.Depth}: {p.Walls} wall pieces, " +
               $"{(p.Windows > 0 ? $"{p.Windows} windows, " : "")}{p.Decks} floor cells{(plan.Overhangs > 0 ? $" ({plan.Overhangs} jutting out on beams)" : "")}, " +
               $"{(p.Stairs > 0 ? $"{p.Stairs} stairs, " : "")}a roof{(plan.Dormers.Count > 0 ? $" with {plan.Dormers.Count} dormers" : "")} (the old one comes off under it). Needs {needs}";
    }
}

/// <summary>Puts dormers on (or takes them off) every roofed cell in a box between ground tiles, like the Roofs tool. Looks only.</summary>
public sealed record SetDormers(TilePos A, TilePos B, bool On) : Command
{
    public override string Apply(ColonySim sim)
    {
        int n = 0, x0 = Math.Min(A.X, B.X), x1 = Math.Max(A.X, B.X), y0 = Math.Min(A.Y, B.Y), y1 = Math.Max(A.Y, B.Y);
        if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > 4096) return "Dormers: that box is too big";
        for (int z = Math.Min(A.Z, B.Z) + 1; z <= Math.Max(A.Z, B.Z) + 1; z++)
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
            if (sim.Constructions.SetDormer(new TilePos(x, y, z), On)) n++;
        return On ? n > 0 ? $"Dormers: {n} put on the roof" : "Dormers: no roof there (or they have them already)"
            : n > 0 ? $"Dormers: {n} taken off" : "Dormers: none there";
    }
}

/// <summary>Cancels planned and takes down built walls, doors and windows on every edge in or round a box.</summary>
public sealed record ClearWalls(TilePos A, TilePos B) : Command
{
    public override string Apply(ColonySim sim)
    {
        int x0 = Math.Min(A.X, B.X), x1 = Math.Max(A.X, B.X), y0 = Math.Min(A.Y, B.Y), y1 = Math.Max(A.Y, B.Y);
        int planned = 0, built = 0;
        for (int z = Math.Min(A.Z, B.Z) + 1; z <= Math.Max(A.Z, B.Z) + 1; z++)
        for (int y = y0 - 1; y <= y1; y++)
        for (int x = x0 - 1; x <= x1; x++)
        {
            var c = new TilePos(x, y, z);
            if (!sim.World.InBounds(c)) continue;
            foreach (int side in new[] { EdgeInfo.East, EdgeInfo.North })
            {
                bool onBox = side == EdgeInfo.East ? y >= y0 : x >= x0; // the edge touches the box
                if (!onBox) continue;
                if (sim.Constructions.CancelEdge(c, side, Player)) planned++;
                else if (sim.Constructions.Demolish(c, side, sim.Items)) built++;
            }
        }
        return $"Cancelled {planned} planned and took down {built} built wall pieces";
    }
}

/// <summary>Floors or roofs (<see cref="StructureKind.Floor"/> / <see cref="StructureKind.Roof"/>) over a box; Remove takes them up.</summary>
public sealed record Covers(StructureKind Kind, TilePos A, TilePos B, int Material, bool Remove) : Command
{
    public override string Apply(ColonySim sim)
    {
        bool floor = Kind == StructureKind.Floor;
        if (Remove) return $"Took up {sim.Constructions.ClearCoverBox(Kind, A, B, sim.Items, Player)} {(floor ? "floor" : "roof")} cells";
        string what = floor ? Lower(FloorMaterials.All[Material].Name) : Lower(RoofMaterials.All[Material].Name) + " roof";
        var cost = Constructions.Cost(Kind, Material);
        return $"Planned {sim.Constructions.PlaceCoverBox(Kind, A, B, Material, Player)} cells of {what} ({cost.Count} {Mat(cost.Material)} each)";
    }
}

// ---- People and homes ------------------------------------------------------------------------------------

public sealed record SetWorkPriority(int ColonistId, Work Work, int Priority) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Colonists.FirstOrDefault(c => c.Id == ColonistId) is not { } c) return "No such colonist";
        if (c.Faction != Player) return $"{c.Name} belongs to another colony";
        c.SetPriority(Work, Priority);
        return $"{c.Name}: {Lower(Colonist.WorkNames[(int)Work])} {(Priority == 0 ? "off" : $"priority {Priority}")}";
    }
}

/// <summary>Sets the home whose room covers this cell to a housing policy (by index).</summary>
public sealed record SetHomePolicy(TilePos Cell, int Policy) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (Player >= sim.Factions.Count) return "No such colony";
        var housing = sim.Factions[Player].Housing;
        var policies = housing.Policies;
        if (sim.Rooms.RoomAt(Cell) is not { Type.IsHome: true } room || housing.HomeOf(room) is not { } home) return "No home there";
        if (Policy < 0 || Policy >= policies.Count) return "No such policy";
        housing.SetPolicy(home, policies[Policy]);
        return $"{home.Name} is now a {Lower(policies[Policy].Name)}: room for {Housing.Plan(home).Residents}";
    }
}

/// <summary>Gives the home at a cell to a colonist (and their family), or takes it back (<paramref name="Colonist"/> -1): they
/// move in at once and nobody else lodges there. A colonist holds one home given to them.</summary>
public sealed record AssignHome(TilePos Cell, int Colonist) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (Player >= sim.Factions.Count) return "No such colony";
        var housing = sim.Factions[Player].Housing;
        if (sim.Rooms.RoomAt(Cell) is not { Type.IsHome: true } room || housing.HomeOf(room) is not { } home) return "No home there";
        if (sim.Factions.Count > 1 && room.Faction != Player) return "Not your home";
        if (Colonist < 0)
        {
            if (home.Assigned < 0) return $"{home.Name} is no one's in particular";
            home.Assigned = -1;
            housing.AssignResidents(sim);
            return $"{home.Name} is open to anyone again";
        }
        var c = sim.Colonists.FirstOrDefault(x => x.Id == Colonist);
        if (c == null || c.Faction != room.Faction || c.IsFolk || c.IsMachine || c.IsCaptive) return "Only your own champions are given homes";
        foreach (var other in housing.All) if (other.Assigned == c.Id) other.Assigned = -1;
        home.Assigned = c.Id;
        housing.AssignResidents(sim);
        housing.Touch();
        return $"{home.Name} is now {c.Name}'s" + (c.InFamily ? " and their family's" : "");
    }
}

public sealed record SetPolicyTier(int Policy, int Slot, int Tier) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (Policy < 0 || Policy >= Homes(sim).Policies.Count) return "No such policy";
        Homes(sim).SetTier(Homes(sim).Policies[Policy], Slot, Tier);
        return $"{Homes(sim).Policies[Policy].Name}: {Housing.Slots[Slot]} {Catalog.FixtureTiers[Homes(sim).Policies[Policy].Tier[Slot]]}";
    }
}

public sealed record SetPolicyPerResident(int Policy, int Slot, float PerResident) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (Policy < 0 || Policy >= Homes(sim).Policies.Count) return "No such policy";
        Homes(sim).SetPerResident(Homes(sim).Policies[Policy], Slot, PerResident);
        return $"{Homes(sim).Policies[Policy].Name}: {Homes(sim).Policies[Policy].PerResident[Slot]:0.##} {Housing.Slots[Slot]} each";
    }
}

public sealed record SetPolicyShared(int Policy, bool Shared) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (Policy < 0 || Policy >= Homes(sim).Policies.Count) return "No such policy";
        Homes(sim).SetShared(Homes(sim).Policies[Policy], Shared);
        return $"{Homes(sim).Policies[Policy].Name}: {(Shared ? "singles only" : "families or singles")}";
    }
}

/// <summary>A new housing policy, a copy of the last one.</summary>
public sealed record AddPolicy : Command
{
    public override string Apply(ColonySim sim)
    {
        if (Player >= sim.Factions.Count) return "No such colony";
        var housing = sim.Factions[Player].Housing;
        var policies = housing.Policies;
        var last = policies[^1];
        policies.Add(last.Clone($"{last.Name} {policies.Count + 1}"));
        housing.Touch();
        return $"New policy: {policies[^1].Name}";
    }
}

/// <summary>
/// Settles the game for a snapshot (<see cref="ColonySim.Settle"/>): a command, so in an online game every peer
/// settles before the same tick and the host's snapshot matches everyone's world.
/// </summary>
public sealed record SettleGame : Command
{
    public override string Apply(ColonySim sim)
    {
        sim.Settle();
        return "Saved the game's state";
    }
}

// ---- Military --------------------------------------------------------------------------------------------

/// <summary>Drafts a colonist (or, with id -1, every grown colonist of the colony and its levies) to fight, or stands them
/// down. A levy drafted joins the squad; stood down it waits at ease at its hall, still under arms (its hall's levy setting
/// sends it home).</summary>
public sealed record SetDrafted(int ColonistId, bool On) : Command
{
    public override string Apply(ColonySim sim)
    {
        var people = ColonistId < 0
            ? sim.Colonists.Where(c => c.Faction == Player && !c.IsChild && !c.IsMachine && !c.IsPorter && !c.IsOperator && !c.IsCaptive).ToList() // machines are driven, porters carry
            : sim.Colonists.Where(c => c.Id == ColonistId).ToList();
        if (people.Count == 0) return ColonistId < 0 ? "Nobody to draft" : "No such colonist";
        if (ColonistId >= 0 && sim.CanCommand(people[0], Player) is { } why) return why;
        if (ColonistId >= 0 && people[0].IsChild && On) return $"{people[0].Name} is a child";
        if (ColonistId >= 0 && people[0].IsMachine && On) return $"{people[0].Name} is a machine: draft its driver";
        if (ColonistId >= 0 && people[0].IsPorter) return $"{people[0].Name} is a porter: porters carry, they don't fight";
        if (ColonistId >= 0 && people[0].IsOperator) return $"{people[0].Name} minds a console: send it home from the console's Inspect";
        if (ColonistId >= 0 && people[0].IsCaptive && On) return $"{people[0].Name} is a captive: captives never bear arms";
        if (ColonistId >= 0 && people[0].IsLevy && sim.Scouting.IsScout(people[0].Id)) return $"{people[0].Name} is out scouting: recall the party first";
        int levies = 0, colonists = 0;
        foreach (var c in people)
        {
            if (c.IsLevy)
            {
                if (sim.Scouting.IsScout(c.Id)) continue; // (scouts answer to their party)
                if (On) c.JoinSquad();
                else c.StandAtEase(sim);
                levies++;
                continue;
            }
            c.SetDrafted(sim, On);
            colonists++;
        }
        if (ColonistId < 0) // everyone: the halls' levies yet to step out follow
        {
            var halls = sim.Factions[Player].Folk;
            foreach (var d in halls.Districts) halls.SetSquad(d, On);
        }
        if (ColonistId >= 0)
            return people[0].IsLevy ? On ? $"{people[0].Name} joins the squad" : $"{people[0].Name} stands at ease at their hall"
                : On ? $"{people[0].Name} drafted" : $"{people[0].Name} stood down";
        string folk = levies > 0 ? On ? $" and {levies} levies" : $" ({levies} levies at ease at their halls)" : "";
        return On ? $"Drafted {colonists} colonists{folk}: send them with the squad tool (G)" : $"{colonists} colonists stood down{folk}";
    }
}

/// <summary>Sends the colony's squad (its drafted colonists and levies, not those at ease or scouting) to a spot.</summary>
public sealed record SquadMove(TilePos Target) : Command
{
    /// <summary>A loose formation round a spot: the spot first, the rest on standable cells joined to it, spiralling out.</summary>
    internal static List<TilePos> Formation(ColonySim sim, TilePos target, int want = 64)
    {
        var spots = new List<TilePos>();
        for (int r = 0; r <= 4 && spots.Count < Math.Max(1, want); r++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
            var p = target.Offset(dx, dy, 0);
            if (Navigation.Movement.IsStandable(sim.World, p) && (r == 0 || sim.Connectivity.Connected(p, target))) spots.Add(p);
        }
        return spots;
    }

    public override string Apply(ColonySim sim)
    {
        var spots = Formation(sim, Target);
        int n = 0;
        foreach (var c in sim.Colonists)
            if (c.Faction == Player && c.InSquad && !sim.Scouting.IsScout(c.Id))
            {
                c.OrderMove(spots.Count > 0 ? spots[n % spots.Count] : Target);
                n++;
            }
        return n == 0 ? "Nobody is drafted (G drafts everyone)" : $"Squad of {n} moving out";
    }
}

/// <summary>Sends the colony's squad after an animal: they chase it until it is slain or gone, or they are sent elsewhere
/// (docs/design/wildlife.md).</summary>
public sealed record HuntAnimal(int AnimalId) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Wildlife.ById(AnimalId) is not { } a) return "That animal is gone";
        if (a.Caged >= 0) return "It is caught in a net trap: let it out from a console first";
        int n = 0;
        foreach (var c in sim.Colonists)
            if (c.Faction == Player && c.InSquad && !c.Downed && !sim.Scouting.IsScout(c.Id))
            {
                c.OrderHunt(AnimalId);
                n++;
            }
        return n == 0 ? "Nobody is drafted (G drafts everyone)" : $"Squad of {n} sent after {a.Kind.A}";
    }
}

/// <summary>Sends up to <see cref="Size"/> of the colony's levies (those at ease first) to scout the land nobody of the colony
/// has seen: they go from unseen ground to unseen ground and come home (<see cref="Agents.Scouting"/>).</summary>
public sealed record SendScouts(int Size) : Command
{
    public override string Apply(ColonySim sim) => sim.Scouting.Send(sim, Player, Size);
}

/// <summary>Calls a scouting party (by id; -1: every party of the colony) home.</summary>
public sealed record RecallScouts(int Party) : Command
{
    public override string Apply(ColonySim sim) => sim.Scouting.Recall(sim, Player, Party);
}

// ---- Trade -------------------------------------------------------------------------------------------------

/// <summary>Zones a trade depot over the floor of a box: where other colonies' traders deliver what they sold us.</summary>
public sealed record AddTradeDepot(TilePos A, TilePos B) : Command
{
    public override string Apply(ColonySim sim) =>
        $"Trade depot: zoned {sim.Stockpiles.AddFloorBox(A, B, Player, depot: true)} cells";
}

/// <summary>Offers another colony a deal: what each side gives.</summary>
public sealed record ProposeTrade(int To, Trade.TradeTerms Terms) : Command
{
    public override string Apply(ColonySim sim) => sim.Trades.Propose(sim, Player, To, Terms);
}

/// <summary>Offers a civilization's site (a hold, a landing, a wild burrow or hive) a deal: it answers at once, and if it
/// agrees its caravan sets out for the colony's depot (<see cref="Civs.CivTrade"/>).</summary>
public sealed record OfferToSite(int Site, Trade.TradeTerms Terms) : Command
{
    public override string Apply(ColonySim sim) => sim.Trades.ProposeToSite(sim, Player, Site, Terms);
}

/// <summary>Treats with a people (<see cref="Civs.Diplomacy"/>): proposes a trade or border pact (answered at once, by its
/// opinion of us), ends one, or sends an insult.</summary>
public sealed record Parley(int Civ, Civs.DiploAct Act) : Command
{
    public override string Apply(ColonySim sim) => sim.Civs.Diplomacy.Act(sim, Player, Civ, Act);
}

/// <summary>Answers a people's envoy waiting at the colony: agrees to its pact or pays its tribute, or refuses.</summary>
public sealed record AnswerEnvoy(int Envoy, bool Accept) : Command
{
    public override string Apply(ColonySim sim) => sim.Civs.Diplomacy.Answer(sim, Player, Envoy, Accept);
}

/// <summary>Answers an offer with new terms (the other colony's turn next).</summary>
public sealed record CounterTrade(int Deal, Trade.TradeTerms Terms) : Command
{
    public override string Apply(ColonySim sim) => sim.Trades.Counter(sim, Deal, Player, Terms);
}

/// <summary>Accepts the offer on the table: binding, the traders set out.</summary>
public sealed record AcceptTrade(int Deal) : Command
{
    public override string Apply(ColonySim sim) => sim.Trades.Accept(sim, Deal, Player);
}

/// <summary>Declines an offer made to us, or withdraws our own.</summary>
public sealed record RejectTrade(int Deal) : Command
{
    public override string Apply(ColonySim sim) => sim.Trades.Reject(sim, Deal, Player);
}

// ---- Factories (continued) -----------------------------------------------------------------------------------

/// <summary>Sets the machine covering a cell to stop starting batches once the colony holds <see cref="Limit"/> of its product (0: no limit).</summary>
public sealed record SetMachineLimit(TilePos Cell, int Limit) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Rooms.PartAt(Cell) is not { Role: PartRole.Machine } machine) return "No machine there";
        if (machine.Room.Faction != Player) return "That machine belongs to another colony";
        sim.Rooms.SetLimit(machine, Limit);
        string what = machine.Recipe?.Name.ToLowerInvariant() ?? "its product";
        return machine.Limit == 0 ? $"{machine.Name} makes {what} without limit" : $"{machine.Name} keeps {machine.Limit} {what} in store";
    }
}

/// <summary>
/// Sets the priority (1 first ... 5 last) of this colony's orders in a box. The dig tools send it right after each box, so
/// it says nothing (the box's own message stands).
/// </summary>
public sealed record SetOrderPriority(TilePos A, TilePos B, int Priority) : Command
{
    public override string Apply(ColonySim sim)
    {
        sim.Designations.SetPriorityBox(A, B, Priority, Player);
        return "";
    }
}

// ---- Stockpiles ----------------------------------------------------------------------------------------------

/// <summary>
/// Changes one setting of a stockpile (by id): its name, priority, reach, cap, reserve, workshop access and list, or
/// which items it takes (see <see cref="StockpileOption"/> for what <see cref="Value"/>, <see cref="Arg"/> and
/// <see cref="Text"/> mean for each).
/// </summary>
public sealed record ConfigureStockpile(int Stockpile, StockpileOption Option, int Value = 0, int Arg = 0, string Text = "") : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Stockpiles.ZoneById(Stockpile) is not { } zone) return "No such stockpile";
        if (zone.Faction != Player) return "That stockpile belongs to another colony";
        if (Option == StockpileOption.Workshop && Arg != 0 && sim.Rooms.All.FirstOrDefault(r => r.Id == Value) is null) return "No such workshop";
        if (!sim.Stockpiles.Configure(zone, Option, Value, Arg, Text)) return "";
        return Option switch
        {
            StockpileOption.Name => $"Stockpile renamed {zone.Name}",
            StockpileOption.Priority => $"{zone.Name}: priority {zone.Priority}",
            StockpileOption.Reach => zone.Reach == 0 ? $"{zone.Name} takes goods from any distance" : $"{zone.Name} takes goods from within {zone.Reach} tiles",
            StockpileOption.Cap => zone.Cap == 0 ? $"{zone.Name} keeps any amount of each item" : $"{zone.Name} keeps at most {zone.Cap} of each item",
            StockpileOption.Reserve => zone.Reserve ? $"{zone.Name} is a reserve: kept for workshops and trade" : $"{zone.Name} is open to everyone",
            _ => "",
        };
    }
}

// ---- Conveyors -----------------------------------------------------------------------------------------------

/// <summary>
/// Plans a conveyor belt along a route (from <see cref="Start"/>, one step a letter: see <see cref="Conveyors.Encode"/>),
/// joining what is at <see cref="FromCell"/> to what is at <see cref="ToCell"/> (by kind: a crate, a stockpile, another
/// belt's tile for a splitter or a merge, or open ground). The game plans the route (<see cref="ConveyorRouter"/>); the
/// sim checks every tile again.
/// </summary>
public sealed record PlaceConveyor(TilePos Start, string Route, PortKind FromKind, TilePos FromCell, PortKind ToKind, TilePos ToCell) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (Conveyors.Decode(Start, Route) is not { } cells) return "Can't place a conveyor: the route is garbled";
        if (Conveyors.Resolve(sim, FromKind, FromCell) is not { } from) return "Can't place a conveyor: nothing to start from there";
        if (Conveyors.Resolve(sim, ToKind, ToCell) is not { } to) return "Can't place a conveyor: nothing to end at there";
        if (Conveyors.CanPlace(sim, Player, cells, from, to) is { } why) return $"Can't place a conveyor: {why}";
        string toText = Conveyors.Describe(sim, to, false, Player);
        if (sim.Conveyors.Extends(from))
        {
            var longer = sim.Conveyors.Place(sim, Player, cells, from, to);
            return $"Extended belt {longer.Id} by {cells.Count} tiles {toText}: {cells.Count} planks and builders";
        }
        string fromText = Conveyors.Describe(sim, from, true, Player);
        var belt = sim.Conveyors.Place(sim, Player, cells, from, to);
        string what = from.Kind == PortKind.Belt ? "a branch" : to.Kind == PortKind.Belt ? "a feeder" : "a conveyor";
        return $"Planned {what} of {belt.Length} tiles, {fromText} {toText}: {belt.Length - 1} planks, 1 wooden gears and builders";
    }
}

/// <summary>Takes down the colony's belt with a tile at <see cref="Cell"/> (built tiles leave their materials).</summary>
public sealed record RemoveConveyor(TilePos Cell) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Conveyors.At(Cell) is not { } at) return "No conveyor there";
        if (at.Belt.Faction != Player) return "That belt belongs to another colony";
        bool built = at.Belt.Complete;
        sim.Conveyors.Remove(sim, at.Belt);
        return built ? "Took the conveyor down (its planks and gears are left under it)" : "Cancelled the conveyor";
    }
}

/// <summary>
/// What the belt with a tile at <see cref="Cell"/> carries: <see cref="Mode"/> 0 everything, 1 also <see cref="ItemId"/>,
/// 2 not it, 3 only it.
/// </summary>
public sealed record FilterConveyor(TilePos Cell, string ItemId, int Mode) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Conveyors.At(Cell) is not { } at) return "No conveyor there";
        if (at.Belt.Faction != Player) return "That belt belongs to another colony";
        ItemType? item = Catalog.TryItem(ItemId, out var t) ? t : null;
        if (Mode != 0 && item is null) return $"No item '{ItemId}'";
        if (!sim.Conveyors.Configure(at.Belt, item, Mode)) return "";
        return Mode switch
        {
            0 => "The belt carries everything",
            1 => $"The belt carries {Mat(item!.Value)} too",
            2 => $"The belt no longer carries {Mat(item!.Value)}",
            _ => $"The belt carries only {Mat(item!.Value)}",
        };
    }
}

// ---- Online play -------------------------------------------------------------------------------------------

/// <summary>
/// The host records who plays a colony (<see cref="Name"/>, and a hash of their key), or with an empty name frees it for
/// anyone. Kept in the game and its saves: a player who comes back to a saved game gets their own colony again. Only the
/// host (colony 0) issues it; a guest's copy is refused.
/// </summary>
public sealed record ClaimColony(int Colony, string Name, string KeyHash) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (Player != 0) return "Only the host hands out colonies";
        if (Colony < 0 || Colony >= sim.Factions.Count) return "No such colony";
        if (sim.Factions[Colony].IsCiv) return $"{sim.Factions[Colony].Name} is a computer-run civilization: nobody plays it";
        var f = sim.Factions[Colony];
        bool freeing = Name.Trim().Length == 0;
        f.Player = freeing ? "" : Name.Trim();
        f.PlayerKey = freeing ? "" : KeyHash;
        return freeing ? $"{f.Name} is free for anyone to join" : $"{f.Name} is {f.Player}'s";
    }
}

/// <summary>
/// The issuing player's colony becomes a race (index into <see cref="Catalog.Races"/>: dwarves or aliens). A skin, not
/// a rule: its colonists take names in the race's style and the game draws its people, folk and machines that way.
/// The game sends it when a player starts or takes a colony as the side they picked. A colony chooses once
/// (<see cref="Faction.RaceChosen"/>); after that only dev mode switches it.
/// </summary>
public sealed record ChooseRace(int Race) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (Race < 0 || Race >= Catalog.Races.Count) return "No such race";
        if (!Catalog.Race(Race).Playable && !sim.DevMode) return $"{Catalog.Race(Race).Colonists} are a people of the world, not a side to play (dev mode can)";
        var f = sim.Factions[Math.Clamp(Player, 0, sim.Factions.Count - 1)];
        var race = Catalog.Race(Race);
        if (f.Race == Race) { f.RaceChosen = true; return $"{f.Name}: already {race.Name.ToLowerInvariant()}"; }
        if (f.RaceChosen && !sim.DevMode) return $"{f.Name} chose its side at founding: {Catalog.Race(f.Race).Name.ToLowerInvariant()}";
        sim.SetRace(f, Race);
        f.RaceChosen = true;
        return $"{f.Name} are {race.Name.ToLowerInvariant()}: {race.Colonists.ToLowerInvariant()} lead, {race.FolkPlural.ToLowerInvariant()} follow";
    }
}

// ---- Dev mode ----------------------------------------------------------------------------------------------

/// <summary>Turns dev mode on or off (single-player games only): instant, free construction, no schooling needed, and
/// with <see cref="InstantOrders"/> work orders done at once (see <see cref="ColonySim.DevMode"/>).</summary>
public sealed record SetDevMode(bool On, bool InstantOrders) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (On && sim.ColonyCount > 1) return "Dev mode is for single-player games"; // computer-run civilizations don't count: nobody plays them
        sim.SetDevMode(On, InstantOrders);
        return !On ? "Dev mode off" : InstantOrders ? "Dev mode: everything builds and digs at once, for free" : "Dev mode: everything builds at once, for free";
    }
}

/// <summary>Dev mode: drops <see cref="Count"/> of a catalog item (by id) at a cell; machines roll out
/// there, and "colonist" brings settlers.</summary>
public sealed record DevSpawn(TilePos At, string ItemId, int Count) : Command
{
    public override string Apply(ColonySim sim) =>
        !sim.DevMode ? "Spawning needs dev mode" : sim.DevSpawn(At, ItemId, Count, Player);
}

/// <summary>What the colony does with a site of a people it is at war with once it holds its heart long enough: takes it
/// (its rooms, fields and the folk who stay) or razes it (it falls to ruin).</summary>
public sealed record SetWarAim(int Civ, bool Raze) : Command
{
    public override string Apply(ColonySim sim)
    {
        if ((uint)Civ >= (uint)sim.Civs.All.Count) return "No such people";
        var civ = sim.Civs.All[Civ];
        if (sim.Civs.Wars.Between(Civ, Player) is not { } war) return $"You are not at war with {civ.Name}";
        war.Raze = Raze;
        sim.Civs.Wars.Touch();
        return Raze ? $"Sites of {civ.Name} you hold will be razed" : $"Sites of {civ.Name} you hold will be taken";
    }
}

/// <summary>What becomes of one of the colony's captives: prisoner, prison labourer or slave; let go home; or (a slave who
/// has served long enough) freed into the colony.</summary>
public sealed record SetCaptive(int ColonistId, Agents.CaptiveOrder Order) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Colonists.FirstOrDefault(c => c.Id == ColonistId) is not { } c) return "No such colonist";
        if (sim.CanCommand(c, Player) is { } why) return why;
        return sim.Civs.Wars.Order(sim, c, Order) ?? (Order switch
        {
            Agents.CaptiveOrder.Release => $"{c.Name} goes home",
            Agents.CaptiveOrder.Free => $"{c.Name} is free",
            _ => $"{c.Name}: {Agents.Colonist.FateName(c.Fate).ToLowerInvariant()}",
        });
    }
}

/// <summary>Pays a people the ransom for one of the colony's colonists it holds (<see cref="Civs.Held"/>).</summary>
public sealed record Ransom(int HeldId) : Command
{
    public override string Apply(ColonySim sim) => sim.Civs.Wars.Ransom(sim, Player, HeldId);
}

/// <summary>Raises or lowers the drawbridge at this cell (its hinge or span): raising waits until nobody stands on it.</summary>
public sealed record SetDrawbridge(TilePos Cell, bool Raised) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Drawbridges.At(Cell) is not { } b) return "No drawbridge there";
        if (b.Faction != Player) return "That drawbridge belongs to another colony";
        if (!sim.Drawbridges.Want(b, Raised)) return "The drawbridge is broken: it can't be drawn up (take it down and build another)";
        return Raised ? b.Raised ? "The drawbridge is already up" : b.Retracts ? "The drawbridge slides back into its bank (once nobody is on it): the gap is open" : "The drawbridge rises (once nobody is on it): the gap is open"
            : b.Raised ? b.Retracts ? "The drawbridge slides out across the gap: the way across is open" : "The drawbridge comes down: the way across is open" : "The drawbridge is already down";
    }
}

/// <summary>A drawbridge <see cref="Width"/> lanes wide of a <see cref="DoorMaterials"/> stuff, hinged at <see cref="Cell"/> (its
/// middle lane) facing 0..3 across a gap: each lane reaches to the far bank before it.</summary>
public sealed record PlaceDrawbridge(TilePos Cell, int Facing, int Width, int Material, bool Retracts = false) : Command
{
    public override string Apply(ColonySim sim)
    {
        var b = sim.Drawbridges.Plan(sim, Cell, Facing, Width, Material, Player, Retracts);
        if (b is null) return $"Can't place a drawbridge: {sim.Drawbridges.Survey(sim, Cell, Facing, Width).Why}";
        int stuff = b.Lanes.Sum(l => Drawbridges.LaneCost(Drawbridges.LaneCode(b.Material, l.Length)).Count);
        var item = DoorMaterials.CellCost(b.Material).Material;
        string bands = b.Material == DoorMaterials.Banded ? $", then {DoorMaterials.BandCost(b.Cells).Count} iron ingots for its bands" : "";
        return $"Planned a {(b.Retracts ? "retracting " : "")}drawbridge of {DoorMaterials.Name(b.Material).ToLowerInvariant()}, {b.Width} wide and {b.Length} long: needs {stuff} {Mat(item)}{bands} and builders";
    }
}

/// <summary>A door <see cref="Width"/> x <see cref="Height"/> cells of a <see cref="DoorMaterials"/> stuff, its first bottom
/// edge on <see cref="Cell"/>'s <see cref="Side"/>, running along it (+y for an east edge, +x for a north edge): one entity,
/// built row by row from the bottom (<see cref="Gates"/>).</summary>
public sealed record PlaceGate(TilePos Cell, int Side, int Width, int Height, int Material) : Command
{
    public override string Apply(ColonySim sim)
    {
        var g = sim.Gates.Place(sim, Cell, Side, Width, Height, Material, Player);
        if (g is null) return $"Can't place a door: {Gates.CanPlace(sim, Cell, Side, Width, Height)}";
        var cost = DoorMaterials.CellCost(g.Material, g.Cells);
        string bands = g.Material == DoorMaterials.Banded ? $", then {DoorMaterials.BandCost(g.Cells).Count} iron ingots for its bands" : "";
        return $"Planned a {Gates.Noun(g)} of {DoorMaterials.Name(g.Material).ToLowerInvariant()}, {g.Width} wide and {g.Height} tall: needs {cost.Count} {Mat(cost.Material)}{bands} and builders (it goes up from the bottom)";
    }
}

/// <summary>Shuts or opens the gate on an edge of this cell (or the cell over it): shut, nobody passes, and raiders batter it.</summary>
public sealed record SetGate(TilePos Cell, bool Shut) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Gates.Near(Cell) is not { } g) return "No door there";
        if (g.Faction != Player) return "That door belongs to another colony";
        sim.Gates.Want(g, Shut);
        string noun = Gates.Noun(g);
        return Shut ? $"The {noun} swings shut: nobody passes until it is opened" : $"The {noun} swings open";
    }
}

/// <summary>Asks for a dowsing at an underground spot: a colonist on mining work walks there and holds out the rods, then the
/// reading (the game's minigame) comes in as <see cref="ReadDowse"/>.</summary>
public sealed record Dowse(TilePos Cell) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Dowsings.Locked(sim, Player) is { } locked) return locked;
        if (Orders.Dowsings.Problem(sim.World, Cell) is { } why) return why;
        foreach (var o in sim.Dowsings.All)
            if (o.Faction == Player && o.Stage != Orders.DowseStage.Read) return "A dowsing is already asked for: one reading at a time";
        sim.Dowsings.Ask(sim, Cell, Player);
        return "Dowsing asked for: a miner will walk there with the rods";
    }
}

/// <summary>The player's reading of a dowsing (0..100, how well the minigame went): its hazes are laid down.</summary>
public sealed record ReadDowse(int Id, int Score) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Dowsings.ById(Id) is not { } d) return "That dowsing is gone";
        if (d.Faction != Player) return "That dowsing belongs to another colony";
        return sim.Dowsings.Read(sim, d, Score);
    }
}

/// <summary>Dev mode: sets the grade of the colony's dowsing rods (0 none, 1 dowsing rods, 2 attuned, 3 chartered whatever
/// its nobles), as if it had made them.</summary>
public sealed record DevRods(int Grade) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (!sim.DevMode) return "Setting the rods needs dev mode";
        sim.Dowsings.DevSetGrade(Player, Grade);
        return sim.Dowsings.Grade(sim, Player) switch
        {
            0 => "The colony has no rods: dowsing locked",
            1 => "Dowsing rods: ore only, a short reach",
            2 => "Attuned rods: farther, and hollows felt",
            _ => "Chartered surveyors: the rods at their best",
        };
    }
}

/// <summary>Calls off a dowsing, or wipes a reading's hazes off the colony's maps.</summary>
public sealed record CancelDowse(int Id) : Command
{
    public override string Apply(ColonySim sim)
    {
        if (sim.Dowsings.ById(Id) is not { } d) return "That dowsing is gone";
        if (d.Faction != Player) return "That dowsing belongs to another colony";
        bool read = d.Stage == Orders.DowseStage.Read;
        sim.Dowsings.Cancel(d);
        return read ? "The reading is wiped from the maps" : "Dowsing called off";
    }
}
