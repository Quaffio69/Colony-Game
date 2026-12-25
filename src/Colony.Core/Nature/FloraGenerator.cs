using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Nature;

/// <summary>
/// Scatters trees and surface plants over generated terrain. Placement uses jittered grids (one candidate
/// per cell, so plants never clump onto the same tile) accepted by a density built from:
/// <list type="bullet">
/// <item>forest patches (low-frequency noise): woods, groves and open meadows;</item>
/// <item>moisture (distance to rivers and lakes): denser and greener near water, reeds and willows on banks;</item>
/// <item>elevation: broadleaf in the lowlands, conifers higher up, nothing above the treeline;</item>
/// <item>footing: grass or soil only, never in river or lake beds or on steep, bare rock.</item>
/// </list>
/// Regions are generated in parallel and merged in a fixed order; output depends only on the seed.
/// </summary>
public static class FloraGenerator
{
    private const int TreeCell = 3;  // at most one tree per 3x3 tiles
    private const int PlantCell = 2; // at most one surface plant per 2x2 tiles

    public static Flora Generate(WorldGenSettings s, Terrain t, VoxelWorld world, WorldGenProgress? progress = null)
    {
        var flora = new Flora(world);
        int regions = flora.RegionsX * flora.RegionsY;
        var lists = new List<Plant>[regions];
        int done = 0, trees = 0;
        Parallel.For(0, regions, r =>
        {
            lists[r] = Region(s, t, world, r % flora.RegionsX, r / flora.RegionsX);
            if (progress == null) return;
            int grown = Interlocked.Add(ref trees, lists[r].Count(p => PlantInfo.IsTree(p.Kind)));
            int n = Interlocked.Increment(ref done);
            if ((n & 15) == 0 || n == regions)
            {
                progress.Retitle($"Growing {grown:N0} trees");
                progress.Within((float)n / regions);
            }
        });
        flora.AddGenerated(lists);
        if (progress != null) progress.Retitle($"Growing {lists.Sum(l => l.Count(p => PlantInfo.IsTree(p.Kind))):N0} trees");
        return flora;
    }

    /// <summary>
    /// One region's plants. Reads the terrain, the sky and only this region's own columns of the world (with the cavern lakes
    /// known), so regions come out the same whenever they are made: as world generation goes (see <see cref="Rows"/>) or after.
    /// </summary>
    private static List<Plant> Region(WorldGenSettings s, Terrain t, VoxelWorld world, int rx, int ry)
    {
        int x0 = rx * Flora.RegionSize, y0 = ry * Flora.RegionSize;
        var list = t.Landform != null ? GenerateBiomeRegion(s, t, world, x0, y0) : GenerateRegion(s, t, world, x0, y0);
        CaveGlowcaps(s, world, x0, y0, list);
        if (s.Shape.Generator >= 10 && t.Water.Length > 0) Underwater(s, t, world, x0, y0, list);
        if (world.Sky is { } sky) SkyWoods(s, sky, world, x0, y0, list);
        return list;
    }

    /// <summary>
    /// Plants made a row of regions at a time while the world is generated (each row as soon as its tiles are, before they
    /// are let go of), then gathered into the flora: the same plants <see cref="Generate"/> makes.
    /// </summary>
    internal sealed class Rows(WorldGenSettings s, Terrain t, VoxelWorld world)
    {
        private readonly Flora _flora = new(world);
        private List<Plant>[]? _lists;
        private int _trees;

        public int RegionsY => _flora.RegionsY;

        /// <summary>The regions of row <paramref name="ry"/> (their columns' tiles must be generated).</summary>
        public void Grow(int ry)
        {
            int rw = _flora.RegionsX;
            var lists = _lists ??= new List<Plant>[rw * _flora.RegionsY];
            Parallel.For(0, rw, rx =>
            {
                var list = lists[ry * rw + rx] = Region(s, t, world, rx, ry);
                Interlocked.Add(ref _trees, list.Count(p => PlantInfo.IsTree(p.Kind)));
            });
        }

        public int Trees => _trees;

        /// <summary>The flora of every row grown.</summary>
        public Flora Gather()
        {
            var lists = _lists ?? [];
            for (int i = 0; i < lists.Length; i++) lists[i] ??= [];
            _flora.AddGenerated(lists);
            _lists = null;
            return _flora;
        }
    }

    /// <summary>
    /// Flora of the tectonic generator: trees and undergrowth by biome (dense jungle and taiga, woods and groves in the
    /// temperate lands, lone trees on the savanna, next to nothing in deserts and on the ice), species by temperature,
    /// water and soil acidity (<see cref="Biomes.Acidity"/>: conifers, birch and berries on acid ground, oaks, shrubs
    /// and flowers on alkaline), reeds along every warm shore.
    /// </summary>
    private static List<Plant> GenerateBiomeRegion(WorldGenSettings s, Terrain t, VoxelWorld world, int x0, int y0)
    {
        var result = new List<Plant>();
        var trees = new HashSet<(int, int)>();
        int x1 = Math.Min(x0 + Flora.RegionSize, s.Width), y1 = Math.Min(y0 + Flora.RegionSize, s.Depth);
        bool species = s.Shape.Generator >= 6; // generator 6: every biome its own trees (older worlds keep their flora)

        for (int gy = y0 / TreeCell; gy * TreeCell < y1; gy++)
        for (int gx = x0 / TreeCell; gx * TreeCell < x1; gx++)
        {
            int x = gx * TreeCell + (int)(Noise.Hash(gx, gy, 1, s.Seed + 700) * TreeCell);
            int y = gy * TreeCell + (int)(Noise.Hash(gx, gy, 2, s.Seed + 700) * TreeCell);
            if (x < x0 || y < y0 || x >= x1 || y >= y1) continue;
            if ((species ? BiomeTree(s, t, world, x, y, gx, gy) : OldBiomeTree(s, t, world, x, y, gx, gy)) is { } tree)
            {
                result.Add(tree);
                trees.Add((x, y));
            }
        }

        for (int gy = y0 / PlantCell; gy * PlantCell < y1; gy++)
        for (int gx = x0 / PlantCell; gx * PlantCell < x1; gx++)
        {
            int x = gx * PlantCell + (int)(Noise.Hash(gx, gy, 11, s.Seed + 800) * PlantCell);
            int y = gy * PlantCell + (int)(Noise.Hash(gx, gy, 12, s.Seed + 800) * PlantCell);
            if (x < x0 || y < y0 || x >= x1 || y >= y1 || trees.Contains((x, y))) continue;
            if (!Growable(s, t, world, x, y, out int surface)) continue;
            var c = Biomes.At(t, x, y);
            float roll = Noise.Hash(gx, gy, 13, s.Seed + 800);
            float pick = Noise.Hash(gx, gy, 14, s.Seed + 800);
            int wd = t.WaterDistance[y * s.Width + x];
            PlantKind? kind = null;
            if (wd <= 2 && c.Temperature > 2f)
            {
                if (roll < 0.55f) kind = PlantKind.Reeds;
            }
            else
            {
                float acid = Biomes.Acidity(t, world, x, y, c);
                float meadow = Noise.Fbm2D(x / 70f, y / 70f, s.Seed + 81, 3);
                switch (c.Biome)
                {
                    case Biome.Jungle:
                        if (roll < 0.45f) kind = pick < 0.65f ? PlantKind.Fern : pick < 0.85f ? PlantKind.Shrub : PlantKind.BerryBush;
                        break;
                    case Biome.Forest:
                    case Biome.Taiga:
                        if (roll < 0.22f) kind = pick < 0.45f ? PlantKind.Fern : pick < (acid < 6f ? 0.6f : 0.8f) ? PlantKind.Shrub : PlantKind.BerryBush;
                        break;
                    case Biome.Swamp:
                        if (roll < 0.45f) kind = pick < 0.65f ? PlantKind.Reeds : PlantKind.Fern;
                        break;
                    case Biome.Grassland:
                        if (roll < 0.03f + Math.Max(0f, meadow - 0.5f) * 0.5f)
                            kind = pick < (acid > 7f ? 0.7f : 0.5f) ? PlantKind.Flowers : pick < 0.8f ? PlantKind.Shrub : PlantKind.BerryBush;
                        break;
                    case Biome.Savanna:
                    case Biome.Steppe:
                        if (roll < 0.06f) kind = pick < 0.75f ? PlantKind.Shrub : PlantKind.Flowers;
                        break;
                    case Biome.Tundra:
                        if (roll < 0.08f) kind = pick < 0.55f ? PlantKind.Shrub : PlantKind.BerryBush;
                        break;
                    case Biome.Beach:
                    case Biome.Alpine:
                    case Biome.Volcanic:
                        if (roll < 0.03f) kind = PlantKind.Shrub;
                        break;
                }
            }
            if (kind is { } k) result.Add(MakePlant(s, x, y, surface, k, gx, gy, mostlyMature: false));
        }
        return result;
    }

    /// <summary>The biome generator's trees before generator 6 (older worlds keep their flora).</summary>
    private static Plant? OldBiomeTree(WorldGenSettings s, Terrain t, VoxelWorld world, int x, int y, int gx, int gy)
    {
        if (!Growable(s, t, world, x, y, out int surface)) return null;
        var c = Biomes.At(t, x, y);
        float forest = Forest(s, x, y);
        int wd = t.WaterDistance[y * s.Width + x];
        float density = c.Biome switch
        {
            Biome.Jungle => 0.86f,
            Biome.Taiga => 0.45f + 0.35f * forest,
            Biome.Forest => 0.38f + 0.5f * forest,
            Biome.Swamp => 0.35f,
            Biome.Grassland => 0.015f + 0.6f * MathF.Max(0f, forest - 0.55f), // open land with groves
            Biome.Savanna => 0.045f,
            Biome.Steppe => 0.008f,
            Biome.Tundra => c.Temperature > 0f ? 0.02f : 0f,
            Biome.Beach => 0.02f,
            _ => 0f,
        };
        if (density <= 0) return null;
        density = Math.Clamp(density + 0.15f * MathF.Max(0f, 1f - wd / 30f), 0f, 0.92f);
        density *= Math.Clamp((c.Temperature + 1f) / 4f, 0f, 1f); // the tree line
        if (Noise.Hash(gx, gy, 3, s.Seed + 700) >= density) return null;

        float roll = Noise.Hash(gx, gy, 4, s.Seed + 700);
        float acid = Biomes.Acidity(t, world, x, y, c);
        PlantKind kind;
        if (c.Biome == Biome.Swamp && roll < 0.7f || wd <= 5 && roll < 0.5f && c.Temperature > 3f) kind = PlantKind.Willow;
        else if (c.Biome is Biome.Taiga or Biome.Tundra || c.Temperature < 6f)
            kind = roll < 0.55f + (6f - acid) * 0.1f ? PlantKind.Spruce : PlantKind.Pine;
        else if (c.Biome == Biome.Jungle) kind = roll < 0.75f ? PlantKind.Oak : PlantKind.Willow;
        else if (c.Temperature < 10f && roll < 0.45f) kind = acid < 5.8f ? PlantKind.Pine : PlantKind.Spruce;
        else if (acid < 5.8f && roll < 0.55f || Noise.Fbm2D(x / 90f, y / 90f, s.Seed + 92, 3) > 0.6f) kind = PlantKind.Birch;
        else kind = PlantKind.Oak;
        return MakePlant(s, x, y, surface, kind, gx, gy, mostlyMature: true);
    }

    /// <summary>
    /// The tree world generation put in a tree grid cell (its spot jittered inside it), or null: what a forest grows back
    /// to (<see cref="Reforestation"/>). Reads the generated terrain, so it answers for the land as it was made.
    /// </summary>
    public static Plant? NaturalTree(WorldGenSettings s, Terrain t, VoxelWorld world, int gx, int gy)
    {
        int x = gx * TreeCell + (int)(Noise.Hash(gx, gy, 1, s.Seed + 700) * TreeCell);
        int y = gy * TreeCell + (int)(Noise.Hash(gx, gy, 2, s.Seed + 700) * TreeCell);
        if (x >= s.Width || y >= s.Depth) return null;
        if (t.Landform != null)
            return s.Shape.Generator >= 6 ? BiomeTree(s, t, world, x, y, gx, gy) : OldBiomeTree(s, t, world, x, y, gx, gy);
        return PlainTree(s, t, world, x, y, gx, gy);
    }

    /// <summary>
    /// The cell <see cref="NaturalTree"/>'s tree would stand in, read from the terrain alone (no tiles), or null where it
    /// would be none for that reason or the generator places trees otherwise (before generator 6). Lets reforestation pass
    /// over a spot whose tree still stands without reading the world there.
    /// </summary>
    public static TilePos? NaturalTreeSpot(WorldGenSettings s, Terrain t, int gx, int gy)
    {
        if (t.Landform == null || s.Shape.Generator < 6) return null;
        int x = gx * TreeCell + (int)(Noise.Hash(gx, gy, 1, s.Seed + 700) * TreeCell);
        int y = gy * TreeCell + (int)(Noise.Hash(gx, gy, 2, s.Seed + 700) * TreeCell);
        if (x >= s.Width || y >= s.Depth) return null;
        int i = y * s.Width + x, surface = t.Surface[i];
        if (t.Kind[i] != SurfaceKind.Land || surface + 1 >= s.Height) return null;
        return new TilePos(x, y, surface + 1);
    }

    /// <summary>
    /// The tree a tree farm (<see cref="Farms.IsGroveSpot"/>) sows at a cell: the biome's own, as generator 6 picks them
    /// (conifers where it is cold, kapok and palm in the jungle, acacia on the savanna, cypress and willow in the swamp, oak
    /// and birch elsewhere), palms or cacti on sand, oak, birch and pine on a sky island. Without the terrain it came from
    /// (a hand-built world), oak and birch. Always one that can root there, else oak.
    /// </summary>
    public static PlantKind GroveTree(Terrain? t, VoxelWorld world, TilePos c)
    {
        float roll = Noise.Hash(c.X, c.Y, c.Z, 0x6a07e);
        var floor = world.Get(c.X, c.Y, c.Z - 1);
        bool sandy = floor is TileType.Sand or TileType.Gravel;
        PlantKind kind;
        if (t?.Landform == null || c.X >= t.Width || c.Y >= t.Depth) kind = roll < 0.6f ? PlantKind.Oak : PlantKind.Birch;
        else if (c.Z > t.Surface[c.Y * t.Width + c.X] + 12) kind = roll < 0.45f ? PlantKind.Oak : roll < 0.75f ? PlantKind.Birch : PlantKind.Pine; // a sky island
        else
        {
            var col = Biomes.At(t, c.X, c.Y);
            kind = col.Biome switch
            {
                Biome.Desert or Biome.Badlands => sandy ? PlantKind.Cactus : PlantKind.Acacia,
                Biome.Beach => col.Temperature >= 16f ? PlantKind.Palm : PlantKind.Pine,
                Biome.Swamp => roll < 0.45f ? PlantKind.Cypress : PlantKind.Willow,
                Biome.Jungle => roll < 0.35f ? PlantKind.Palm : PlantKind.Kapok,
                Biome.Savanna => PlantKind.Acacia,
                _ when col.Biome is Biome.Taiga or Biome.Tundra || col.Temperature < 6f => roll < 0.25f ? PlantKind.Larch : roll < 0.65f ? PlantKind.Spruce : PlantKind.Pine,
                _ when col.Temperature < 10f && roll < 0.45f => PlantKind.Pine,
                _ => roll < 0.6f ? PlantKind.Oak : PlantKind.Birch,
            };
        }
        if (sandy && kind is not (PlantKind.Cactus or PlantKind.Palm)) kind = t?.Landform != null && Biomes.At(t, Math.Min(c.X, t.Width - 1), Math.Min(c.Y, t.Depth - 1)).Temperature >= 16f ? PlantKind.Palm : PlantKind.Cactus;
        return PlantInfo.CanGrowAt(world, c, kind) ? kind : PlantKind.Oak;
    }

    /// <summary>Tree grid cells across and down the world (see <see cref="NaturalTree"/>).</summary>
    public static (int X, int Y) TreeGrid(WorldGenSettings s) => ((s.Width + TreeCell - 1) / TreeCell, (s.Depth + TreeCell - 1) / TreeCell);

    /// <summary>
    /// Generator 6's trees: each biome its own. Temperate woods oak and birch (conifers where it is cool); taiga spruce, pine
    /// and larch; jungle kapok giants and palms; savanna acacias (palms by water); swamps bald cypress and willow; warm
    /// beaches palms; deserts and badlands saguaro cacti, rooted in sand and gravel. Willows line warm temperate rivers.
    /// Null where no tree stands. Same placement grid and rolls as before, so woods keep their shapes.
    /// </summary>
    private static Plant? BiomeTree(WorldGenSettings s, Terrain t, VoxelWorld world, int x, int y, int gx, int gy)
    {
        int i = y * s.Width + x, surface = t.Surface[i];
        if (t.Kind[i] != SurfaceKind.Land || surface + 1 >= s.Height) return null;
        var c = Biomes.At(t, x, y);
        bool dry = c.Biome is Biome.Desert or Biome.Badlands;
        bool warmShore = c.Biome == Biome.Beach && c.Temperature >= 16f;

        float forest = Forest(s, x, y);
        int wd = t.WaterDistance[i];
        float density = c.Biome switch
        {
            Biome.Jungle => 0.8f,
            Biome.Taiga => 0.45f + 0.35f * forest,
            Biome.Forest => 0.38f + 0.5f * forest,
            Biome.Swamp => 0.4f,
            Biome.Grassland => 0.015f + 0.6f * MathF.Max(0f, forest - 0.55f),
            Biome.Savanna => 0.05f,
            Biome.Steppe => 0.008f,
            Biome.Tundra => c.Temperature > 0f ? 0.02f : 0f,
            Biome.Beach => warmShore ? 0.07f : 0.02f,
            Biome.Desert => 0.022f,
            Biome.Badlands => 0.012f,
            _ => 0f,
        };
        if (density <= 0) return null;
        if (!dry) density = Math.Clamp(density + 0.15f * MathF.Max(0f, 1f - wd / 30f), 0f, 0.92f);
        density *= Math.Clamp((c.Temperature + 1f) / 4f, 0f, 1f); // the tree line
        if (Noise.Hash(gx, gy, 3, s.Seed + 700) >= density) return null;
        // The ground's tile last: the rolls above need no tiles, and most spots end there (reforestation asks about spots all
        // over the map, where a read brings back a chunk eviction let go of).
        var top = world.Get(x, y, surface);
        bool fertile = TileInfo.IsFertile(top), sandy = top is TileType.Sand or TileType.Gravel;
        if (!fertile && !(sandy && (dry || warmShore && top == TileType.Sand))) return null;

        float roll = Noise.Hash(gx, gy, 4, s.Seed + 700);
        float acid = Biomes.Acidity(t, world, x, y, c);
        PlantKind kind = c.Biome switch
        {
            Biome.Desert or Biome.Badlands => PlantKind.Cactus,
            Biome.Beach => warmShore ? PlantKind.Palm : PlantKind.Pine,
            Biome.Swamp => roll < 0.45f ? PlantKind.Cypress : PlantKind.Willow,
            Biome.Jungle => wd <= 6 && roll < 0.6f || roll < 0.35f ? PlantKind.Palm : PlantKind.Kapok,
            Biome.Savanna => wd <= 8 && roll < 0.35f ? PlantKind.Palm : PlantKind.Acacia,
            _ when c.Biome is Biome.Taiga or Biome.Tundra || c.Temperature < 6f =>
                roll < 0.25f ? PlantKind.Larch : roll < 0.25f + 0.75f * (0.55f + (6f - acid) * 0.1f) ? PlantKind.Spruce : PlantKind.Pine,
            _ when wd <= 5 && roll < 0.5f && c.Temperature > 3f => PlantKind.Willow,
            _ when c.Temperature < 10f && roll < 0.45f => acid < 5.8f ? PlantKind.Pine : PlantKind.Spruce,
            _ when acid < 5.8f && roll < 0.55f || Noise.Fbm2D(x / 90f, y / 90f, s.Seed + 92, 3) > 0.6f => PlantKind.Birch,
            _ => PlantKind.Oak,
        };
        if (!PlantInfo.CanGrowAt(world, new TilePos(x, y, surface + 1), kind)) return null;
        return MakePlant(s, x, y, surface, kind, gx, gy, mostlyMature: true);
    }

    /// <summary>
    /// What grows on the sky islands: woods of oak, birch and pine in patches (a third of the ground where it is thickest),
    /// berry bushes, shrubs and flowers between. Timber and food within reach of whoever lives up there.
    /// </summary>
    private static void SkyWoods(WorldGenSettings s, SkyIslands sky, VoxelWorld world, int x0, int y0, List<Plant> into)
    {
        int x1 = Math.Min(x0 + Flora.RegionSize, s.Width), y1 = Math.Min(y0 + Flora.RegionSize, s.Depth);
        var trees = new HashSet<(int, int)>();
        var small = new HashSet<(int, int)>();
        for (int gy = y0 / TreeCell; gy * TreeCell < y1; gy++)
        for (int gx = x0 / TreeCell; gx * TreeCell < x1; gx++)
        {
            int x = gx * TreeCell + (int)(Noise.Hash(gx, gy, 1, s.Seed + 1700) * TreeCell);
            int y = gy * TreeCell + (int)(Noise.Hash(gx, gy, 2, s.Seed + 1700) * TreeCell);
            if (x < x0 || y < y0 || x >= x1 || y >= y1 || sky.TopAt(x, y) is not (var top and >= 0)) continue;
            if (world.Get(x, y, top) != TileType.Grass) continue;
            float wood = Math.Clamp((Noise.Fbm2D(x / 60f, y / 60f, s.Seed + 1701, 3) - 0.38f) / 0.25f, 0f, 1f);
            if (Noise.Hash(gx, gy, 3, s.Seed + 1700) >= 0.03f + 0.32f * wood) continue;
            float roll = Noise.Hash(gx, gy, 4, s.Seed + 1700);
            var kind = roll < 0.45f ? PlantKind.Oak : roll < 0.75f ? PlantKind.Birch : PlantKind.Pine;
            if (!PlantInfo.CanGrowAt(world, new TilePos(x, y, top + 1), kind)) continue;
            into.Add(MakePlant(s, x, y, top, kind, gx, gy, mostlyMature: true));
            trees.Add((x, y));
        }
        for (int gy = y0 / PlantCell; gy * PlantCell < y1; gy++)
        for (int gx = x0 / PlantCell; gx * PlantCell < x1; gx++)
        {
            int x = gx * PlantCell + (int)(Noise.Hash(gx, gy, 11, s.Seed + 1800) * PlantCell);
            int y = gy * PlantCell + (int)(Noise.Hash(gx, gy, 12, s.Seed + 1800) * PlantCell);
            if (x < x0 || y < y0 || x >= x1 || y >= y1 || trees.Contains((x, y)) || sky.TopAt(x, y) is not (var top and >= 0)) continue;
            if (world.Get(x, y, top) != TileType.Grass || Noise.Hash(gx, gy, 13, s.Seed + 1800) >= 0.08f) continue;
            float pick = Noise.Hash(gx, gy, 14, s.Seed + 1800);
            var kind = pick < 0.4f ? PlantKind.BerryBush : pick < 0.7f ? PlantKind.Flowers : PlantKind.Shrub;
            if (!PlantInfo.CanGrowAt(world, new TilePos(x, y, top + 1), kind)) continue;
            into.Add(MakePlant(s, x, y, top, kind, gx, gy, mostlyMature: false));
            small.Add((x, y));
        }
        // The ruined keeps run wild: shrubs, ferns and flowers thick in their courtyards and fallen towers, a tree here and
        // there grown up in them since their lords left.
        foreach (var keep in sky.Keeps)
        {
            if (keep.BX1 < x0 || keep.BX0 >= x1 || keep.BY1 < y0 || keep.BY0 >= y1) continue;
            for (int y = Math.Max(y0, keep.BY0); y <= Math.Min(y1 - 1, keep.BY1); y++)
            for (int x = Math.Max(x0, keep.BX0); x <= Math.Min(x1 - 1, keep.BX1); x++)
            {
                if (trees.Contains((x, y)) || small.Contains((x, y)) || world.Get(x, y, keep.Floor) != TileType.Grass) continue;
                float roll = Noise.Hash(x, y, 31, s.Seed + 1900), pick = Noise.Hash(x, y, 32, s.Seed + 1900);
                PlantKind kind;
                if (roll < 0.012f) kind = pick < 0.5f ? PlantKind.Oak : PlantKind.Birch;
                else if (roll < 0.22f) kind = pick < 0.35f ? PlantKind.Shrub : pick < 0.6f ? PlantKind.Fern : pick < 0.85f ? PlantKind.Flowers : PlantKind.BerryBush;
                else continue;
                if (!PlantInfo.CanGrowAt(world, new TilePos(x, y, keep.Floor + 1), kind)) continue;
                into.Add(MakePlant(s, x, y, keep.Floor, kind, x, y, mostlyMature: PlantInfo.IsTree(kind)));
            }
        }
    }

    /// <summary>Dry land with a fertile top (grass, dry grass, soil, mud) and open air above.</summary>
    private static bool Growable(WorldGenSettings s, Terrain t, VoxelWorld world, int x, int y, out int surface)
    {
        int i = y * s.Width + x;
        surface = t.Surface[i];
        return t.Kind[i] == SurfaceKind.Land && surface + 1 < s.Height && TileInfo.IsFertile(world.Get(x, y, surface))
            && world.Get(x, y, surface + 1) == TileType.Air; // not where a vine comes down
    }

    /// <summary>
    /// What grows on lake and sea beds: kelp in patchy forests where the water stands two to eight levels deep, oyster beds
    /// (pearls) scattered on sand and gravel, and shoals of fish anywhere two levels deep or more, rivers too (gather any
    /// of them: a kaijin swims down for it, a dwarf holds its breath). Read from the terrain's water, as poured.
    /// </summary>
    private static void Underwater(WorldGenSettings s, Terrain t, VoxelWorld world, int x0, int y0, List<Plant> into)
    {
        int x1 = Math.Min(x0 + Flora.RegionSize, s.Width), y1 = Math.Min(y0 + Flora.RegionSize, s.Depth);
        for (int gy = y0 / PlantCell; gy * PlantCell < y1; gy++)
        for (int gx = x0 / PlantCell; gx * PlantCell < x1; gx++)
        {
            int x = gx * PlantCell + (int)(Noise.Hash(gx, gy, 11, s.Seed + 820) * PlantCell);
            int y = gy * PlantCell + (int)(Noise.Hash(gx, gy, 12, s.Seed + 820) * PlantCell);
            if (x < x0 || y < y0 || x >= x1 || y >= y1) continue;
            int i = y * s.Width + x, depth = t.Water[i], surface = t.Surface[i];
            if (depth < 2 || t.Kind[i] == SurfaceKind.Land || surface + 1 >= s.Height) continue;
            var bed = world.Get(x, y, surface);
            if (!TileInfo.IsSolid(bed) || world.Get(x, y, surface + 1) != TileType.Air) continue;
            float roll = Noise.Hash(gx, gy, 13, s.Seed + 820), pick = Noise.Hash(gx, gy, 14, s.Seed + 820);
            bool river = t.Kind[i] == SurfaceKind.RiverBed;
            PlantKind? kind = null;
            if (!river && depth <= 8 && Noise.Value2D(x / 18f, y / 18f, s.Seed + 821) > 0.55f && roll < 0.6f) kind = PlantKind.Kelp;
            else if (!river && bed is TileType.Sand or TileType.Gravel && roll < 0.035f) kind = PlantKind.Oysters;
            else if (roll < (river ? 0.04f : 0.025f) && pick < 0.9f) kind = PlantKind.Shoal;
            if (kind is { } k) into.Add(MakePlant(s, x, y, surface, k, gx, gy, mostlyMature: false));
        }
    }

    /// <summary>
    /// Wild glowcaps on cavern floors, in patches (ripe: gather them once the cavern is found). Read from the cavern spans,
    /// so only cells the generator really carved (open, rock beneath) get one.
    /// </summary>
    private static void CaveGlowcaps(WorldGenSettings s, VoxelWorld world, int x0, int y0, List<Plant> into)
    {
        if (world.Geology is not { CavernLayers.Length: > 0 } g) return;
        int x1 = Math.Min(x0 + Flora.RegionSize, s.Width), y1 = Math.Min(y0 + Flora.RegionSize, s.Depth);
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
        {
            if (Noise.Hash(x, y, 3, s.Seed + 740) > 0.18f) continue;
            for (int layer = 0; layer < g.CavernLayers.Length; layer++)
            {
                if (Noise.Value2D(x / 14f, y / 14f, s.Seed + 741 + layer) < 0.62f) continue; // patches
                if (!g.CavernSpan(x, y, layer, out int floor, out _)) continue;
                var p = new TilePos(x, y, floor);
                if (g.IsLakeFloor(x, y, floor)) continue; // under a cavern lake
                if (world.Get(p) == TileType.Air && world.IsUnseen(p) && TileInfo.IsSolid(world.Get(x, y, floor - 1)))
                    into.Add(new Plant(p, PlantKind.Glowcap, 255, (byte)(Noise.Hash(x, y, 4, s.Seed + 740) * 4)));
            }
        }
    }

    /// <summary>Highest surface level trees grow on.</summary>
    public static int TreeLine(WorldGenSettings s) => (int)(s.Height * 0.74f);

    /// <summary>The first generator's trees (no biomes): woods by forest noise and moisture, thinning to the treeline.</summary>
    private static Plant? PlainTree(WorldGenSettings s, Terrain t, VoxelWorld world, int x, int y, int gx, int gy)
    {
        if (!Fertile(s, t, world, x, y, out int surface)) return null;
        int treeLine = TreeLine(s);
        if (surface > treeLine) return null;
        float forest = Forest(s, x, y);
        float moisture = Moisture(t, x, y);
        float altitude = (float)surface / s.Height;
        float taper = Math.Clamp((treeLine - surface) / 12f, 0f, 1f); // thinning towards the treeline
        float density = Math.Clamp(forest * 0.8f + moisture * 0.25f, 0f, 0.92f) * taper;
        if (Noise.Hash(gx, gy, 3, s.Seed + 700) >= density) return null;
        var kind = TreeSpecies(s, x, y, altitude, t.WaterDistance[y * s.Width + x], Noise.Hash(gx, gy, 4, s.Seed + 700));
        return MakePlant(s, x, y, surface, kind, gx, gy, mostlyMature: true);
    }

    private static List<Plant> GenerateRegion(WorldGenSettings s, Terrain t, VoxelWorld world, int x0, int y0)
    {
        var result = new List<Plant>();
        var trees = new HashSet<(int, int)>();
        int x1 = Math.Min(x0 + Flora.RegionSize, s.Width), y1 = Math.Min(y0 + Flora.RegionSize, s.Depth);
        int treeLine = TreeLine(s);

        // Trees. A grid cell can straddle two regions; its (hash-fixed) position lies in exactly one of them,
        // and only that region keeps it.
        for (int gy = y0 / TreeCell; gy * TreeCell < y1; gy++)
        for (int gx = x0 / TreeCell; gx * TreeCell < x1; gx++)
        {
            int x = gx * TreeCell + (int)(Noise.Hash(gx, gy, 1, s.Seed + 700) * TreeCell);
            int y = gy * TreeCell + (int)(Noise.Hash(gx, gy, 2, s.Seed + 700) * TreeCell);
            if (x < x0 || y < y0 || x >= x1 || y >= y1) continue;
            if (PlainTree(s, t, world, x, y, gx, gy) is { } tree)
            {
                result.Add(tree);
                trees.Add((x, y));
            }
        }

        // Surface plants: undergrowth in the woods, flowers and shrubs in the open, reeds on the banks.
        for (int gy = y0 / PlantCell; gy * PlantCell < y1; gy++)
        for (int gx = x0 / PlantCell; gx * PlantCell < x1; gx++)
        {
            int x = gx * PlantCell + (int)(Noise.Hash(gx, gy, 11, s.Seed + 800) * PlantCell);
            int y = gy * PlantCell + (int)(Noise.Hash(gx, gy, 12, s.Seed + 800) * PlantCell);
            if (x < x0 || y < y0 || x >= x1 || y >= y1 || trees.Contains((x, y))) continue;
            if (!Fertile(s, t, world, x, y, out int surface)) continue;

            float roll = Noise.Hash(gx, gy, 13, s.Seed + 800);
            float pick = Noise.Hash(gx, gy, 14, s.Seed + 800);
            int water = t.WaterDistance[y * s.Width + x];
            PlantKind? kind = null;
            if (water <= 2)
            {
                if (roll < 0.55f) kind = PlantKind.Reeds;
            }
            else if (surface > treeLine)
            {
                if (roll < 0.04f) kind = PlantKind.Shrub;
            }
            else
            {
                float forest = Forest(s, x, y);
                float meadow = Noise.Fbm2D(x / 70f, y / 70f, s.Seed + 81, 3);
                if (forest > 0.5f)
                {
                    if (roll < 0.22f) kind = pick < 0.5f ? PlantKind.Fern : pick < 0.7f ? PlantKind.Shrub : PlantKind.BerryBush;
                }
                else if (roll < 0.03f + Math.Max(0f, meadow - 0.5f) * 0.5f)
                {
                    kind = pick < 0.55f ? PlantKind.Flowers : pick < 0.78f ? PlantKind.Shrub : PlantKind.BerryBush;
                }
            }
            if (kind is { } k) result.Add(MakePlant(s, x, y, surface, k, gx, gy, mostlyMature: false));
        }
        return result;
    }

    /// <summary>Dry land with a grass top and open air above.</summary>
    private static bool Fertile(WorldGenSettings s, Terrain t, VoxelWorld world, int x, int y, out int surface)
    {
        int i = y * s.Width + x;
        surface = t.Surface[i];
        return t.Kind[i] == SurfaceKind.Land && surface + 1 < s.Height && world.Get(x, y, surface) == TileType.Grass
            && world.Get(x, y, surface + 1) == TileType.Air;
    }

    /// <summary>0..1: how wooded this area is (patches a few hundred tiles across, with some open glades).</summary>
    private static float Forest(WorldGenSettings s, int x, int y)
    {
        float n = Noise.Fbm2D(x / 240f, y / 240f, s.Seed + 71, 4);
        return Math.Clamp((n - 0.42f) / 0.2f, 0f, 1f);
    }

    /// <summary>0..1: wetter near rivers and lakes.</summary>
    private static float Moisture(Terrain t, int x, int y) =>
        1f - Math.Min(1f, t.WaterDistance[y * t.Width + x] / 60f);

    private static PlantKind TreeSpecies(WorldGenSettings s, int x, int y, float altitude, int waterDistance, float roll)
    {
        if (waterDistance <= 5 && roll < 0.6f) return PlantKind.Willow;
        // Conifers take over with altitude; patchy noise mixes the boundary.
        float conifer = Math.Clamp((altitude - 0.50f) / 0.14f, 0f, 1f)
                        + (Noise.Fbm2D(x / 180f, y / 180f, s.Seed + 91, 3) - 0.5f) * 0.8f;
        if (roll < conifer) return altitude > 0.62f || roll < conifer * 0.4f ? PlantKind.Spruce : PlantKind.Pine;
        // Broadleaf: birch groves within oak woods.
        return Noise.Fbm2D(x / 90f, y / 90f, s.Seed + 92, 3) > 0.56f ? PlantKind.Birch : PlantKind.Oak;
    }

    private static Plant MakePlant(WorldGenSettings s, int x, int y, int surface, PlantKind kind, int gx, int gy, bool mostlyMature)
    {
        float g = Noise.Hash(gx, gy, 21, s.Seed + (int)kind * 31);
        // Trees: mostly mature, some saplings. Small plants: late summer, most of them ripe (wild food to start on).
        byte growth = (byte)(mostlyMature ? (g < 0.15f ? 40 + g * 900 : 200 + g * 55) : 120 + g * 135);
        byte variant = (byte)(Noise.Hash(gx, gy, 22, s.Seed + 900) * 255);
        return new Plant(new TilePos(x, y, surface + 1), kind, growth, variant);
    }
}
