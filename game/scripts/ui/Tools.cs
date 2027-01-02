using System;
using System.Linq;
using Colony.Core;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Orders;
using Colony.Core.World;
using Godot;
using ToolMode = ColonyGame.DesignationTool.ToolMode;

namespace ColonyGame.UI;

/// <summary>
/// One tool as the player sees it: icon, colour, full name, short name (the orders ribbon), one line on what it does,
/// and the controls as key hints ("Drag" a box, "Ctrl" remove, "RMB" done).
/// </summary>
public sealed record ToolInfo(string Glyph, Color Color, string Name, string Short, string About, (string Key, string What)[] How);

/// <summary>
/// The single source for what every tool is called, how it looks and how it is used: the Build window, the orders
/// ribbon, the tool card and the help all read it, so a tool has one name everywhere. Also names built things with
/// their material first ("Plank wall", "Flagstone floor", "Thatch roof").
/// </summary>
public static class Tools
{
    private static Color Tok(string t) => GlyphTheme.Tok(t);

    /// <summary>The dowsing rods by the viewer's race: the dwarves' forked rods, the aliens' sounding fork, the kaijin's tide rods.</summary>
    public static string RodsName => Colony.Core.Industry.Catalog.Skin switch { 1 => "Sounding fork", 2 => "Tide rods", _ => "Dowsing rods" };
    /// <summary>What the colony's rods read now, by their grade (docs/design/world.md, Dowsing), and what the next grade wants.</summary>
    private static string RodsAbout(DesignationTool t)
    {
        var sim = t.Sim;
        if (sim is null) return "";
        int grade = sim.Dowsings.Grade(sim, t.Player);
        int reach = Colony.Core.Balance.DowseReach[Math.Max(1, grade)];
        string reads = grade switch
        {
            0 => "The colony has no rods yet",
            1 => $"Afterwards the map marks the caves nobody has seen round the spot, up to {reach} paces: blue tiles, brightest at the level you look at and fading below it (slice down to follow them). These plain rods feel no ore (a cave may hold some)",
            _ => $"Afterwards the map marks what lies round the spot, up to {reach} paces: gold tiles for ore, blue for caves nobody has seen, brightest at the level you look at and fading below it (slice down to follow them)" +
                 (grade >= Dowsings.MaxGrade ? ". The colony's surveyors are chartered: sharper readings" : ""),
        };
        string next = sim.Dowsings.NextGrade(sim, t.Player) is { } n ? $". Next: {n}" : "";
        return $"{reads}. The better the reading (and the dowser's Dowsing), the sharper and farther{next}";
    }
    private static string RodsShort => Colony.Core.Industry.Catalog.Skin == 1 ? "Sound" : "Dowse";
    public static Color Rgb(uint c) => new(((c >> 16) & 0xff) / 255f, ((c >> 8) & 0xff) / 255f, (c & 0xff) / 255f);

    // ---- Names of built things ----------------------------------------------------------------------------

    public static string WallName(int m) => $"{WallMaterials.All[WallMaterials.Clamp(m)].Name} wall";
    public static Color WallColor(int m) => Rgb(WallMaterials.All[WallMaterials.Clamp(m)].Color);

    public static string FloorName(int m)
    {
        string n = FloorMaterials.All[Math.Clamp(m, 0, FloorMaterials.Count - 1)].Name;
        return n.Contains("floor", StringComparison.OrdinalIgnoreCase) ? n : n + " floor";
    }

    public static string RoofName(int m) => RoofMaterials.All[Math.Clamp(m, 0, RoofMaterials.Count - 1)].Name + " roof";

    /// <summary>A planned structure's name with its material: "Plank wall", "Flagstone floor", "Stone block".</summary>
    public static string BuiltName(Blueprint bp) => Name(bp.Kind, bp.Material);

    public static string Name(StructureKind kind, int material) => kind switch
    {
        StructureKind.EdgeWall => WallName(material),
        StructureKind.Floor => FloorName(material),
        StructureKind.Roof => RoofName(material),
        StructureKind.Wall => "Stone block",
        StructureKind.Deck => FloorName(material) + " (upper storey)",
        StructureKind.Stair => "Stairs",
        _ => Constructions.Name(kind),
    };

    /// <summary>What stands on an edge, with its material ("Brick wall", "Door", "Window"); null for nothing.</summary>
    public static string? EdgeName(byte info) => EdgeInfo.Kind(info) switch
    {
        EdgeKind.Wall => WallName(EdgeInfo.Material(info)),
        EdgeKind.Door => "Door",
        EdgeKind.Window => "Window",
        _ => null,
    };

    // ---- Hotkeys (DF-style: lowercase = the key, uppercase = Shift+key) ---------------------------------------

    /// <summary>
    /// The orders' keys. DF: d mine, u/j/i stairs, t chop, p gather, x remove; d, j and i are taken here (pan right,
    /// Work, Stocks), so mine is n, down stair k, up/down stair o, and the removal box is X (Shift+X, or Del).
    /// Stockpile (DF s p) is P, farm F (again: the next crop), stone block B, demolish O (DF o: remove construction).
    /// </summary>
    public static readonly (ToolMode Mode, Key Key, bool Shift)[] Hotkeys =
    [
        (ToolMode.Dig, Key.N, false), (ToolMode.Stairs, Key.Y, false), (ToolMode.UpStair, Key.U, false), (ToolMode.DownStair, Key.K, false),
        (ToolMode.UpDownStair, Key.O, false), (ToolMode.Chop, Key.T, false), (ToolMode.Gather, Key.P, false), (ToolMode.Stockpile, Key.P, true),
        (ToolMode.FarmGrain, Key.F, true), (ToolMode.Block, Key.B, true), (ToolMode.Demolish, Key.O, true), (ToolMode.Cancel, Key.X, true), (ToolMode.Dowse, Key.N, true),
    ];

    /// <summary>"n", "P" (Shift+P), or null when the tool has no key of its own (farm crops share F).</summary>
    public static string? KeyOf(ToolMode m)
    {
        if (m is ToolMode.FarmHerbs or ToolMode.FarmFlax or ToolMode.FarmBerries or ToolMode.FarmGlowcaps or ToolMode.FarmKelp or ToolMode.FarmOysters or ToolMode.FarmShoal or ToolMode.FarmGrove or ToolMode.FarmStonewheat or ToolMode.FarmThreadcap or ToolMode.FarmEelgrass or ToolMode.FarmSeaFlax) m = ToolMode.FarmGrain;
        foreach (var (mode, key, shift) in Hotkeys)
            if (mode == m) return shift ? key.ToString().ToUpperInvariant() : key.ToString().ToLowerInvariant();
        return null;
    }

    /// <summary>"Shift+P" for the hint text.</summary>
    public static string? KeySpoken(ToolMode m) => KeyOf(m) is { } k ? char.IsUpper(k[0]) ? $"Shift+{k}" : k.ToUpperInvariant() : null;

    // ---- Controls -----------------------------------------------------------------------------------------

    private static readonly (string, string)[] BoxKeys = [("Drag", "a box"), ("Ctrl", "remove"), ("RMB", "done")];
    private static readonly (string, string)[] AreaKeys = [("Drag", "an area"), ("Ctrl", "remove"), ("RMB", "done")];
    private static readonly (string, string)[] RemoveKeys = [("Drag", "a box"), ("RMB", "done")];

    // ---- What a mode is -----------------------------------------------------------------------------------

    /// <summary>The tool in hand, with its current pick (workshop, part, material, size) and the controls for its state.</summary>
    public static ToolInfo Current(DesignationTool t)
    {
        var info = Of(t, t.Mode);
        if (t.Selecting && t.Mode == ToolMode.House)
            info = info with { How = [("Click", "confirm"), ("[ ] or Z/X", "storeys"), ("RMB", "abort")] };
        else if (t.Selecting && t.Mode != ToolMode.Edge)
            info = info with { How = [("Click", "confirm"), ("RMB", "abort")] };
        else if (t.Selecting)
            info = info with { How = [("Release", "confirm"), ("RMB", "abort")] };
        return info;
    }

    /// <summary>A mode as the tool would be with its current picks.</summary>
    public static ToolInfo Of(DesignationTool t, ToolMode m)
    {
        var info = Base(t, m);
        if (!DesignationTool.IsDigTool(m)) return info;
        // Dig and stair orders carry a priority: 1 is dug first, 5 last.
        string pri = t.DigPriority == Designations.DefaultPriority ? "" : $", priority {t.DigPriority}";
        return info with
        {
            Name = info.Name + pri,
            About = info.About + $". Priority {t.DigPriority}: [ more urgent, ] less",
            How = [("Drag", "a box"), ("[ ]", "priority"), ("Ctrl", "remove"), ("RMB", "done")],
        };
    }

    private static ToolInfo Base(DesignationTool t, ToolMode m) => m switch
    {
        ToolMode.None => new("·", Tok("dim"), "Look", "Look", "Click anything to inspect it", [("Click", "inspect"), ("Drag", "levels"), ("RMB drag", "pan")]),
        ToolMode.Dig => new("▼", Tok("ore"), "Dig", "Dig", "Dig out rock and soil. Ore, gems, clay and sand always drop; stone half the time", BoxKeys),
        ToolMode.Stairs => new("≡", Tok("stair"), "Stairway", "Stairs", "Stairs through every level of a box", BoxKeys),
        ToolMode.UpStair => new("▲", Tok("stair"), "Up stair", "Up", "Carve stairs that lead up", BoxKeys),
        ToolMode.DownStair => new("▼", Tok("stair"), "Down stair", "Down", "Carve stairs that lead down", BoxKeys),
        ToolMode.UpDownStair => new("÷", Tok("stair"), "Up/down stair", "Up/down", "Carve stairs that lead both ways", BoxKeys),
        ToolMode.Chop => new("♣", Tok("pine"), "Chop trees", "Chop", "Fell trees for logs. Bigger trees give more", AreaKeys),
        ToolMode.Gather => new("♦", Tok("good"), "Gather plants", "Gather", "Pick ripe berries, fiber and herbs", AreaKeys),
        ToolMode.Stockpile => new("≡", Tok("item"), "Stockpile", "Stockpile", "Zone floor where haulers store loose goods", BoxKeys),
        ToolMode.FarmGrain => new("τ", Tok("farm"), "Grain farm", "Grain", "Wheat for grain, on grass or soil; faster within 2 tiles of water", BoxKeys),
        ToolMode.FarmHerbs => new("♣", Tok("good"), "Herb farm", "Herbs", "Herbs, on grass or soil; faster within 2 tiles of water", BoxKeys),
        ToolMode.FarmFlax => new("‖", Tok("info"), "Flax farm", "Flax", "Flax for fiber, on grass or soil", BoxKeys),
        ToolMode.FarmBerries => new("♥", Tok("bad"), "Berry farm", "Berries", "Berries for food, wine and pigment, on grass or soil. Bushes fruit again", BoxKeys),
        ToolMode.FarmGlowcaps => new("°", Tok("gem"), "Glowcap farm", "Glowcaps", "Glowcaps, on any roofed floor, however deep", BoxKeys),
        ToolMode.FarmKelp => new("≈", Tok("farm"), "Kelp bed", "Kelp", "Kelp for food, on a lake or sea bed under water", BoxKeys),
        ToolMode.FarmStonewheat => new("τ", Tok("item"), $"{Colony.Core.Nature.PlantInfo.Name(Colony.Core.Nature.PlantKind.Stonewheat)} farm", Colony.Core.Nature.PlantInfo.Name(Colony.Core.Nature.PlantKind.Stonewheat), "Grain, on any roofed floor, however deep. Slower than wheat", BoxKeys),
        ToolMode.FarmThreadcap => new("‖", Tok("item"), $"{Colony.Core.Nature.PlantInfo.Name(Colony.Core.Nature.PlantKind.Threadcap)} farm", Colony.Core.Nature.PlantInfo.Name(Colony.Core.Nature.PlantKind.Threadcap), "Fiber, on any roofed floor, however deep. Slower than flax", BoxKeys),
        ToolMode.FarmEelgrass => new("τ", Tok("water"), $"{Colony.Core.Nature.PlantInfo.Name(Colony.Core.Nature.PlantKind.Eelgrass)} meadow", Colony.Core.Nature.PlantInfo.Name(Colony.Core.Nature.PlantKind.Eelgrass), "Grain, on a lake or sea bed under water. Slower than wheat", BoxKeys),
        ToolMode.FarmSeaFlax => new("‖", Tok("water"), $"{Colony.Core.Nature.PlantInfo.Name(Colony.Core.Nature.PlantKind.SeaFlax)} bed", Colony.Core.Nature.PlantInfo.Name(Colony.Core.Nature.PlantKind.SeaFlax), "Fiber, on a lake or sea bed under water. Slower than flax", BoxKeys),
        ToolMode.FarmOysters => new("○", Tok("gem"), "Oyster bed", "Oysters", "Oysters for pearls, under water", BoxKeys),
        ToolMode.FarmShoal => new("~", Tok("info"), "Fish weir", "Fish", "Fish kept in a weir, under water. They breed back", BoxKeys),
        ToolMode.FarmGrove => new("♠", Tok("wood"), "Tree farm", "Trees", $"Saplings that grow into logs in {Colony.Core.Balance.TreeGrowDays:0} days, felled and replanted for you", BoxKeys),
        ToolMode.Engrave => new("☼", Tok("gem"), "Engrave", "Engrave", "Cut a design into stone blocks and rock faces open to the air. Trains Artistry; a finer hand cuts finer designs, and they raise the grandeur of the rooms they face", BoxKeys),
        ToolMode.Block => new("■", Tok("wall"), "Stone block", "Block", "A stone block for dams and canals. 1 stone; stack to raise", BoxKeys),
        ToolMode.Demolish => new("▓", Tok("warn"), "Demolish", "Demolish", "Take down anything built. Materials stay behind", RemoveKeys),
        ToolMode.Cancel => new("×", Tok("bad"), "Cancel orders", "Cancel", "Cancel orders and unbuilt plans. Farms and stockpiles stay (Shift-drag with their tool)", RemoveKeys),
        ToolMode.Room when t.Workshop.IsHome => new("⌂", Tok("furn"), "Home", "Home",
            $"A home, any shape, at least {Colony.Core.Agents.Housing.MinCells} cells", [("Drag", "mark out"), ("Ctrl", "shrink"), ("RMB", "done")]),
        ToolMode.Room when t.Workshop.IsHall => new("Ω", RoomView.RoomColor(t.Workshop) with { A = 1 }, "Hall", "Hall",
            $"A hall for folk, {Colony.Core.Balance.FolkPerCell} a cell. Its input crates are its stalls",
            [("Drag", "mark out"), ("Ctrl", "shrink"), ("RMB", "done")]),
        ToolMode.Room when t.Workshop.IsPrison => new("‡", RoomView.RoomColor(t.Workshop) with { A = 1 }, t.Workshop.Name, t.Workshop.Name,
            "Holds captives. Put a food stockpile inside", [("Drag", "mark out"), ("Ctrl", "shrink"), ("RMB", "done")]),
        ToolMode.Room when t.Workshop.IsCourt => new("♛", RoomView.RoomColor(t.Workshop) with { A = 1 }, t.Workshop.Name, t.Workshop.Name,
            "A court for a councillor or a noble: give it to a role", [("Drag", "mark out"), ("Ctrl", "shrink"), ("RMB", "done")]),
        ToolMode.Room when t.Workshop.IsHospital => new("+", RoomView.RoomColor(t.Workshop) with { A = 1 }, t.Workshop.Name, t.Workshop.Name,
            "Beds for the hurt, doctors and medicine", [("Drag", "mark out"), ("Ctrl", "shrink"), ("RMB", "done")]),
        ToolMode.Room when t.Workshop.IsMarket => new("∩", RoomView.RoomColor(t.Workshop) with { A = 1 }, "Market", "Market",
            $"Its input crates serve every hall within {Colony.Core.Balance.FolkMarketReach} tiles",
            [("Drag", "mark out"), ("Ctrl", "shrink"), ("RMB", "done")]),
        ToolMode.Room when t.Workshop.Culture is { } kind => new(kind.Glyph, RoomView.RoomColor(t.Workshop) with { A = 1 }, t.Workshop.Name, t.Workshop.Name,
            $"A monument, rank I. Needs its stations ({string.Join(", ", kind.Room.Stations.Select(p => p.Name.ToLowerInvariant()))}) and input crates" +
            (kind.Room.IsMonument ? " (spare crates show your wonders)" : "") + $". Its sphere reaches {Culture.Reach(1)} tiles",
            [("Drag", "mark out"), ("Ctrl", "shrink"), ("RMB", "done")]),
        ToolMode.Room => new("□", RoomView.RoomColor(t.Workshop) with { A = 1 }, $"{t.Workshop.Name} workshop", t.Workshop.Name,
            $"Mark it out, then place its stations. Touching {t.Workshop.Name} workshops join up", [("Drag", "mark out"), ("Ctrl", "shrink"), ("RMB", "done")]),
        ToolMode.Part => PartInfoOf(t),
        ToolMode.Structure when t.Structure == StructureKind.Statue => new("Ω", Rgb(Colony.Core.Lore.Statues.Material(t.StatueMaterial).Colour), "Statue", "Statue",
            $"A {(t.StatueSize == Colony.Core.Lore.StatueSize.Grand ? "grand " : "")}{Colony.Core.Lore.Statues.Material(t.StatueMaterial).Word} statue; a builder carves it, training Artistry",
            [("Click", "place"), ("R", "turn"), ("Ctrl+drag", "remove"), ("RMB", "done")]),
        ToolMode.Structure => new(t.Structure == StructureKind.WaterWheel ? "☼" : "↑", Tok("water"), Constructions.Name(t.Structure), Constructions.Name(t.Structure),
            t.Structure == StructureKind.WaterWheel ? "Power from flowing water. Hang it in a waterfall"
                : "Lifts water one level, using power",
            [("Click", "place"), ("R", "turn"), ("Ctrl+drag", "remove"), ("RMB", "done")]),
        ToolMode.Edge when t.EdgePiece == StructureKind.EdgeWall => new("#", WallColor(t.WallMaterial), WallName(t.WallMaterial), "Wall",
            "A thin wall between cells. Drag a line, or a box to wall it in",
            [("Click", "one"), ("Drag", "a line or a box"), ("Ctrl", "remove"), ("RMB", "done")]),
        ToolMode.Edge when t.EdgePiece == StructureKind.Door => new("◘", Rgb(DoorMaterials.All[t.GateMaterial].Color),
            $"{(t.GateWidth * t.GateHeight > 1 ? "Gate" : "Door")}, {t.GateWidth} x {t.GateHeight}, {DoorMaterials.Name(t.GateMaterial).ToLowerInvariant()}", "Door",
            "Open, people and water pass; shut, nobody does and raiders batter it. Fits in a built wall; goes up from the bottom",
            [("Click", "this size"), ("Drag", "as wide"), ("Ctrl", "remove"), ("RMB", "done")]),
        ToolMode.Edge => new("°", Tok("water2"), Constructions.Name(t.EdgePiece), Constructions.Name(t.EdgePiece), "Lets light in. Fits in a built wall",
            [("Click", "one"), ("Drag", "a line"), ("Ctrl", "remove"), ("RMB", "done")]),
        ToolMode.Floor => new("_", Rgb(FloorMaterials.All[t.FloorMaterial].Color), FloorName(t.FloorMaterial), "Floor",
            $"Lay floor over a box ({Catalog.FixtureTiers[FloorMaterials.All[t.FloorMaterial].Tier].ToLowerInvariant()} for homes)", BoxKeys),
        ToolMode.Roof => new("▲", Rgb(RoofMaterials.All[t.RoofMaterial].Color), RoofName(t.RoofMaterial), "Roof",
            $"Roof over a box of floor ({Catalog.FixtureTiers[RoofMaterials.All[t.RoofMaterial].Tier].ToLowerInvariant()} for homes)", BoxKeys),
        ToolMode.Rack => new("╥", Tok("wood"), "Storage rack", "Rack",
            $"Shelving over stockpile cells, up to {Stockpiles.MaxRackLevels} levels: {Stockpiles.Capacity(Stockpiles.MaxRackLevels)} stacks a cell ({Constructions.RackPlanksPerLevel} planks a level)",
            [("Drag", "a box"), ("R", "turn"), ("Ctrl", "remove"), ("RMB", "done")]),
        ToolMode.House => new("Π", WallColor(t.HouseWall), t.Storeys == 1 ? "Auto-Structure" : $"Auto-Structure, {t.Storeys} storeys", "Auto-Structure",
            $"A whole building over a box, planned for you: {WallName(t.HouseWall).ToLowerInvariant()}s with a door" +
            $"{(t.HouseWindows == 0 ? "" : t.HouseWindows == 1 ? " and a window along each wall" : $" and {t.HouseWindows} windows along each wall")}" +
            $", {FloorName(t.HouseFloor).ToLowerInvariant()}{(t.Storeys > 1 ? ", stairs up through the storeys" : "")}, " +
            $"a {RoofName(t.HouseRoof).ToLowerInvariant()} unless rock is overhead. Pick material and windows in Build, Buildings. " +
            "Red means something is in the way",
            [("Drag", "a box"), ("[ ]", "storeys"), ("Ctrl", "remove"), ("RMB", "done")]),
        ToolMode.Storey => new("⌂", WallColor(t.HouseWall), "Add Storey", "Add Storey",
            $"A storey on top of a building: drag a box over it (any size the walls below hold up; it may jut out up to {Colony.Core.Orders.DeckSupport.MaxOverhang + 1} cells on beams). " +
            $"{WallName(t.HouseWall)}s{(t.HouseWindows == 0 ? "" : t.HouseWindows == 1 ? " with a window along each wall" : $" with {t.HouseWindows} windows along each wall")}, " +
            $"{FloorName(t.HouseFloor).ToLowerInvariant()} boards, the stairs carried on up, and a {RoofName(t.HouseRoof).ToLowerInvariant()}" +
            $"{(t.HouseDormers == 0 ? "" : $" with {t.HouseDormers} dormer{(t.HouseDormers == 1 ? "" : "s")} a side")}: the old roof comes off under it. Picks in Build, Buildings",
            [("Drag", "a box"), ("Ctrl", "remove"), ("RMB", "done")]),
        ToolMode.Dormer => new("⌂", Rgb(RoofMaterials.All[t.HouseRoof].Color), "Dormers", "Dormers",
            "Gabled windows on a roof, for looks. Free",
            [("Drag", "a box"), ("Ctrl", "take off"), ("RMB", "done")]),
        ToolMode.Conveyor => new("═", Tok("wood"), "Conveyor", "Conveyor",
            "A belt from an output crate, a stockpile or a hopper on open ground to an input crate, a stockpile, the ground or another belt. Its route is planned for you: round rock, up hills and cliffs, over gaps. Built on site: a plank a tile, wooden gears for its drive. Runs on water-wheel power",
            [("Click", "start, then end"), ("Ctrl+click", "take a belt down"), ("RMB", "back")]),
        ToolMode.Splitter => new("╦", Tok("warn"), "Splitter", "Splitter",
            "A branch off a belt: click a tile of the belt, then where the branch goes. Each load rides down the branch if what it ends at wants it, else on along the belt",
            [("Click", "a belt, then the end"), ("Ctrl+click", "take a belt down"), ("RMB", "back")]),
        ToolMode.TradeDepot => new("$", Tok("accent"), "Trade depot", "Depot", "Where other colonies' traders deliver what you buy; haulers carry it on to your stockpiles", BoxKeys),
        ToolMode.Copy when t.CopyInHand is { } copy => new("╬", Tok("accent"), CopyName(copy, t.CopyTurns), "Copy",
            $"Lays down a copy of what was copied ({copy.Describe()}): planned as blueprints like anything built by hand, " +
            "with its rooms marked out and each station's orders, priorities and stock limits. Nothing is planned if anything is in the way (shown red)",
            [("Click", "place"), ("R", "turn"), ("RMB", "done")]),
        ToolMode.Copy => new("╬", Tok("accent"), "Copy", "Copy",
            "Drag a box over built things (walls, floors, roofs, workshops and their stations, plans too) to copy them; " +
            "Ctrl+C on a selected workshop or home copies it and its building at once",
            [("Drag", "a box to copy"), ("RMB", "done")]),
        ToolMode.Dowse => new("Ψ", Tok("warn"), RodsName, RodsShort,
            "Click an underground floor (rock over it, not under the open sky): a miner walks there and holds out the rods, then you read them. " +
            RodsAbout(t),
            [("Click", "dowse here"), ("RMB", "done")]),
        ToolMode.Spawn => new("+", Tok("warn"), $"Spawn: {SpawnName(t)}", "Spawn", "Dev mode: drops it on the floor you click", [("Click", "drop"), ("RMB", "done")]),
        ToolMode.Move when t.MoveFrom is null => new("↔", Tok("furn"), "Move", "Move",
            "Click a statue or a workshop station to move it. A hauler takes it down, carries it whole and sets it up: half the work of building it, none of its stuff",
            [("Click", "pick it"), ("RMB", "done")]),
        ToolMode.Move => new("↔", Tok("furn"), "Move: where to", "Move",
            "Click where it is to stand (red: it can't stand there). It keeps all it is: a statue its carving, a station its orders",
            [("Click", "place"), ("R", "turn"), ("RMB", "put back")]),
        _ => new("?", Tok("dim"), m.ToString(), m.ToString(), "", BoxKeys),
    };

    private static ToolInfo PartInfoOf(DesignationTool t)
    {
        var part = t.Part;
        int size = t.SizeFor(part);
        var (fw, fd) = PartInfo.Footprint(part, size);
        if (t.Rotated) (fw, fd) = (fd, fw);
        var (material, cost) = PartInfo.Cost(part, size);
        string role = PartInfo.Role(part) switch
        {
            PartRole.Machine => MachineInfo(part, size),
            PartRole.Auxiliary => $"+{PartInfo.Bonus(part, size):P0} speed for up to {PartInfo.Coverage(part, size)} machine tiles nearby",
            PartRole.Input => "holds one of the workshop's inputs (a workshop keeps its own: for one set to hand crates)",
            _ => "holds the workshop's products (a workshop keeps its own: for one set to hand crates)",
        };
        var keys = PartInfo.Sizes(part) > 1
            ? new[] { ("Click", "place"), ("R", "turn"), ("[ ]", "size"), ("Ctrl+drag", "remove"), ("RMB", "done") }
            : new[] { ("Click", "place"), ("R", "turn"), ("Ctrl+drag", "remove"), ("RMB", "done") };
        return new(PartGlyph(part), PartInfo.Role(part) == PartRole.Machine ? Tok("warn") : Tok("dim"), PartInfo.Name(part, size), part.Name,
            $"{fw}×{fd}, {(cost == 0 ? "free" : $"{cost} {material.Name.ToLowerInvariant()}")}: {role}{(part.Indoors ? $"; wants a roof ({Colony.Core.Balance.OpenSkyRate:P0} under the open sky)" : "")}", keys);
    }

    private static string CopyName(BuildCopy copy, int turns)
    {
        var (w, d) = copy.Turned(turns);
        string what = copy.Rooms.Count == 1 ? Catalog.Workshops.Concat(Catalog.Civic).FirstOrDefault(r => r.Id == copy.Rooms[0].RoomTypeId)?.Name ?? "building"
            : copy.Rooms.Count > 1 ? $"{copy.Rooms.Count} rooms" : "building";
        return $"Copy: {what}, {w}×{d}{(copy.Height > 1 ? $", {copy.Height} levels" : "")}";
    }

    private static string SpawnName(DesignationTool t) =>
        t.SpawnItem == "colonist" ? G.Plural(t.SpawnCount, "colonist", "colonists")
        : Catalog.TryItem(t.SpawnItem, out var item) ? $"{t.SpawnCount} × {item.Name.ToLowerInvariant()}" : t.SpawnItem;

    public static string PartGlyph(PartType part) => PartInfo.Role(part) switch { PartRole.Machine => "÷", PartRole.Auxiliary => "☼", PartRole.Input => "↓", _ => "↑" };

    /// <summary>"makes 16 planks from 4 logs a batch, 0.6 s a unit; also: ..." for a station.</summary>
    public static string MachineInfo(PartType part, int size)
    {
        var first = part.Recipes[0];
        var batch = PartInfo.MachineBatchOf(part, size, first);
        double labour = batch.WorkTicks / (double)batch.Units / ColonySim.TicksPerSecond;
        string others = part.Recipes.Count > 1 ? $"; also {string.Join(", ", part.Recipes.Skip(1).Select(r => r.Name.ToLowerInvariant()))}" : "";
        return $"{first.Describe(batch.Units)} a batch, {labour:0.0} s a unit{others}";
    }
}
