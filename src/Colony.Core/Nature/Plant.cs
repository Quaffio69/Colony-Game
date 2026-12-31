using Colony.Core.World;

namespace Colony.Core.Nature;

/// <summary>Species of trees and surface plants.</summary>
public enum PlantKind : byte
{
    // Trees
    Oak,
    Birch,
    Pine,
    Spruce,
    Willow,
    // Surface plants
    Shrub,
    BerryBush,
    Fern,
    Flowers,
    Reeds,
    // Crops (sown on farm plots; see <see cref="Farms"/>)
    Wheat,
    Herbs,
    Glowcap,
    Flax,
    // More trees, one or two per biome (appended: saves store the kind's number)
    Larch,   // taiga: a light, open conifer
    Kapok,   // jungle: an emergent giant on buttress roots
    Palm,    // jungle and warm shores
    Acacia,  // savanna: a flat umbrella crown
    Cypress, // swamp: a tall, narrow bald cypress
    Cactus,  // desert and badlands: a saguaro
    // Under water (appended): grown and gathered on lake and sea floors, the kaijin's fields
    Kelp,    // a crop: sown on wet plots, harvested whole
    Oysters, // a perennial bed: picked for pearls and left to grow more
    Shoal,   // a perennial: a school of fish kept in a weir, netted and left to breed
    // A tree farm's crop (appended): never a plant itself; a plot of it is sown with the local tree (Farms.GroveTree) and
    // the tree felled for logs once grown, then sown again
    Grove,
    // Grain and fibre for the deep and the drowned (appended): sown like glowcaps under a roof, or like kelp under water
    Stonewheat, // cave grain: any floor under a roof, however deep
    Threadcap,  // cave fibre: a fungus with a stringy stalk, any floor under a roof
    Eelgrass,   // sea grain: a seagrass meadow, under water
    SeaFlax,    // sea fibre: long tough strands, under water
}

/// <summary>
/// One tree or plant, standing in the open cell <see cref="Position"/> on a soil/grass floor. Not a voxel:
/// it doesn't block movement and is drawn as an instanced stand-in.
/// </summary>
/// <param name="Growth">Maturity, 0 (seedling) to 255 (fully grown). Will drive yields once harvesting exists.</param>
/// <param name="Variant">Per-plant random byte for visual variety (rotation, size and tint jitter).</param>
public readonly record struct Plant(TilePos Position, PlantKind Kind, byte Growth, byte Variant);

/// <summary>Static facts about each <see cref="PlantKind"/>.</summary>
public static class PlantInfo
{
    public const int KindCount = 28;

    public static bool IsTree(PlantKind k) => k <= PlantKind.Willow || k is >= PlantKind.Larch and <= PlantKind.Cactus;

    /// <summary>Lives under water: grows only on a wet floor (a lake or sea bed, a flooded plot), never on dry ground.</summary>
    public static bool IsAquatic(PlantKind k) => k is PlantKind.Kelp or PlantKind.Oysters or PlantKind.Shoal or PlantKind.Eelgrass or PlantKind.SeaFlax;

    /// <summary>Grows on any solid floor, but only under a roof (glowcaps and the cave crops).</summary>
    public static bool IsCave(PlantKind k) => k is PlantKind.Glowcap or PlantKind.Stonewheat or PlantKind.Threadcap;

    /// <summary>Farmed: sown on plots, harvested whole when fully grown (then sown again).</summary>
    public static bool IsCrop(PlantKind k) => k is >= PlantKind.Wheat and <= PlantKind.Flax or PlantKind.Kelp or >= PlantKind.Stonewheat and <= PlantKind.SeaFlax;

    /// <summary>Grown on farm plots: the crops, and berry bushes (perennial: picked and left to fruit again, never resown).</summary>
    public static bool IsFarmable(PlantKind k) => IsCrop(k) || k is PlantKind.BerryBush or PlantKind.Oysters or PlantKind.Shoal or PlantKind.Grove;

    /// <summary>Its name in the display race's words (<see cref="Industry.Catalog.PlantName"/>).</summary>
    public static string Name(PlantKind k) => Industry.Catalog.PlantName(k, BaseName(k));

    private static string BaseName(PlantKind k) => k switch
    {
        PlantKind.Oak => "Oak tree",
        PlantKind.Birch => "Birch tree",
        PlantKind.Pine => "Pine tree",
        PlantKind.Spruce => "Spruce tree",
        PlantKind.Willow => "Willow tree",
        PlantKind.Shrub => "Shrub",
        PlantKind.BerryBush => "Berry bush",
        PlantKind.Fern => "Ferns",
        PlantKind.Flowers => "Wildflowers",
        PlantKind.Reeds => "Reeds",
        PlantKind.Wheat => "Wheat",
        PlantKind.Herbs => "Herb garden",
        PlantKind.Glowcap => "Glowcaps",
        PlantKind.Flax => "Flax",
        PlantKind.Larch => "Larch tree",
        PlantKind.Kapok => "Kapok tree",
        PlantKind.Palm => "Palm tree",
        PlantKind.Acacia => "Acacia tree",
        PlantKind.Cypress => "Cypress tree",
        PlantKind.Cactus => "Cactus",
        PlantKind.Kelp => "Kelp",
        PlantKind.Oysters => "Oyster bed",
        PlantKind.Shoal => "Fish shoal",
        PlantKind.Grove => "Tree farm",
        PlantKind.Stonewheat => "Stonewheat",
        PlantKind.Threadcap => "Threadcaps",
        PlantKind.Eelgrass => "Eelgrass",
        PlantKind.SeaFlax => "Sea flax",
        _ => k.ToString(),
    };

    /// <summary>Height in levels when fully grown (stand-in scale; also a hint for future wood yield).</summary>
    public static float MatureHeight(PlantKind k) => k switch
    {
        PlantKind.Oak => 5.5f,
        PlantKind.Birch => 6f,
        PlantKind.Pine => 7.5f,
        PlantKind.Spruce => 6.5f,
        PlantKind.Willow => 4.5f,
        PlantKind.Shrub => 0.8f,
        PlantKind.BerryBush => 0.9f,
        PlantKind.Fern => 0.5f,
        PlantKind.Flowers => 0.35f,
        PlantKind.Reeds => 1.1f,
        PlantKind.Wheat => 0.9f,
        PlantKind.Herbs => 0.5f,
        PlantKind.Glowcap => 0.45f,
        PlantKind.Flax => 1.0f,
        PlantKind.Larch => 7f,
        PlantKind.Kapok => 9f,
        PlantKind.Palm => 6f,
        PlantKind.Acacia => 4.5f,
        PlantKind.Cypress => 7f,
        PlantKind.Cactus => 2.5f,
        PlantKind.Kelp => 1.6f,
        PlantKind.Oysters => 0.25f,
        PlantKind.Shoal => 0.6f,
        PlantKind.Stonewheat => 0.7f,
        PlantKind.Threadcap => 0.6f,
        PlantKind.Eelgrass => 0.9f,
        PlantKind.SeaFlax => 1.3f,
        _ => 1f,
    };

    /// <summary>Growth a gatherable plant needs before it can be harvested.</summary>
    public const byte RipeGrowth = 160;
    /// <summary>Growth a plant is cut back to by gathering (it regrows once growth is simulated).</summary>
    public const byte GatheredGrowth = 40;

    /// <summary>What gathering this kind yields, or null if it can't be gathered.</summary>
    public static Items.ItemType? Harvest(PlantKind k) => k switch
    {
        PlantKind.BerryBush => Items.ItemType.Berries,
        PlantKind.Reeds or PlantKind.Shrub or PlantKind.Flax or PlantKind.Threadcap or PlantKind.SeaFlax => Items.ItemType.Fiber,
        PlantKind.Fern or PlantKind.Flowers or PlantKind.Herbs => Items.ItemType.Herbs,
        PlantKind.Wheat or PlantKind.Stonewheat or PlantKind.Eelgrass => Items.ItemType.Grain,
        PlantKind.Glowcap => Items.ItemType.Glowcaps,
        PlantKind.Kelp => Items.ItemType.Kelp,
        PlantKind.Oysters => Items.ItemType.Pearls,
        PlantKind.Shoal => Items.ItemType.Fish,
        PlantKind.Grove => Items.ItemType.Log, // (a tree farm's yield, for its harvest limit; its trees are felled, never gathered)
        _ => null,
    };

    public static bool IsGatherable(Plant p) => Harvest(p.Kind) is not null && p.Growth >= (IsCrop(p.Kind) ? (byte)255 : RipeGrowth);

    /// <summary>Units a ripe plant yields: 2-5, more the more grown it is.</summary>
    public static int HarvestYield(Plant p) => p.Kind == PlantKind.Glowcap ? Balance.GlowcapYield : p.Kind == PlantKind.Oysters ? Balance.PearlYield : IsCrop(p.Kind) ? Balance.CropYield : 2 + (p.Growth - RipeGrowth) * 3 / (255 - RipeGrowth);

    /// <summary>Ticks a crop takes from sowing to harvest.</summary>
    public static int GrowTicks(PlantKind k) => k switch
    {
        PlantKind.Wheat => Balance.WheatGrowTicks,
        PlantKind.Herbs => Balance.HerbGrowTicks,
        PlantKind.Glowcap => Balance.GlowcapGrowTicks,
        PlantKind.Flax => Balance.FlaxGrowTicks,
        PlantKind.BerryBush => Balance.BerryGrowTicks,
        PlantKind.Kelp => Balance.KelpGrowTicks,
        PlantKind.Oysters => Balance.OysterGrowTicks,
        PlantKind.Shoal => Balance.ShoalGrowTicks,
        PlantKind.Stonewheat or PlantKind.Eelgrass => Balance.DeepGrainGrowTicks,
        PlantKind.Threadcap or PlantKind.SeaFlax => Balance.DeepFiberGrowTicks,
        PlantKind.Grove => (int)(Balance.TreeGrowDays * Balance.Day),
        _ => 0,
    };

    /// <summary>
    /// Plants grow in an open cell whose floor is fertile (grass, dry grass, soil, mud); glowcaps grow on any solid floor, but only under
    /// a roof (some solid tile above, within <see cref="RoofSearch"/> levels).
    /// </summary>
    public static bool CanGrowAt<T>(in T tiles, TilePos p, PlantKind kind = PlantKind.Shrub) where T : ITileReader
    {
        if (p.Z <= 0 || !tiles.InBounds(p.X, p.Y, p.Z) || tiles.Get(p.X, p.Y, p.Z) != TileType.Air) return false;
        var floor = tiles.Get(p.X, p.Y, p.Z - 1);
        // Cacti root in sand and gravel, palms in sand (deserts and beaches); everything else wants fertile ground.
        if (kind == PlantKind.Cactus && floor is TileType.Sand or TileType.Gravel) return true;
        if (kind == PlantKind.Palm && floor == TileType.Sand) return true;
        if (kind == PlantKind.Grove && floor is TileType.Sand or TileType.Gravel) return true; // (a cactus or palm farm)
        if (IsAquatic(kind)) return TileInfo.IsSolid(floor); // any bed (sand, gravel, mud, rock): the water is checked by who has it (Farms.Suits)
        if (!IsCave(kind)) return TileInfo.IsFertile(floor);
        if (!TileInfo.IsSolid(floor)) return false;
        for (int z = p.Z + 1; z < p.Z + RoofSearch && tiles.InBounds(p.X, p.Y, z); z++)
            if (TileInfo.IsSolid(tiles.Get(p.X, p.Y, z))) return true;
        return false;
    }

    /// <summary>How far above a glowcap a roof may be.</summary>
    public const int RoofSearch = 24;
}
