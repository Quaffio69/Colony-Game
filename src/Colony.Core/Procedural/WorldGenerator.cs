using Colony.Core.World;

namespace Colony.Core.Procedural;

/// <summary>A world's recipe: seed, size and the world-generation choices (<see cref="WorldShape"/>).</summary>
public sealed record WorldGenSettings(int Seed, int Width = 64, int Depth = 64, int Height = 40)
{
    public WorldShape Shape { get; init; } = WorldShape.Default;

    /// <summary>
    /// Where the player chose to land (the embark map), or null for the generator's own pick (<see cref="Terrain.SpawnX"/>).
    /// Changes nothing about the land: only the first colony's landing, and what is placed round it after.
    /// </summary>
    public (int X, int Y)? Embark { get; init; }
}

/// <summary>A generated world plus the surface/hydrology data it was built from.</summary>
public sealed record GeneratedWorld(VoxelWorld World, Terrain Terrain)
{
    /// <summary>Made with the tiles when generated streaming (see <see cref="WorldGenerator.GenerateWithTerrain"/>), else null.</summary>
    public Nature.Flora? Flora { get; init; }
    /// <summary>Connectivity's labels made with the tiles when generated streaming (see <see cref="Navigation.Connectivity.Adopt"/>).</summary>
    internal Navigation.Connectivity.Prelabels? Prelabels { get; init; }
    /// <summary>The water's spans read with the tiles when generated streaming (see <see cref="Fluids.Water.Adopt"/>).</summary>
    internal Fluids.Water.SpansAhead? Spans { get; init; }
}

/// <summary>
/// Turns a <see cref="Terrain"/> heightmap into voxels: grass (or bare rock on steep or high ground, mud in
/// river and lake beds) over a few levels of soil over deep stone, with clustered ore deposits that get richer
/// with depth. Chunks wholly below the soil are written as uniform stone without per-tile storage, so world
/// depth costs almost no memory. Chunk columns are filled in parallel; output depends only on the seed.
/// </summary>
public static class WorldGenerator
{
    /// <summary>Edge length of the grid cells ore deposits are scattered over (at most one deposit per cell).</summary>
    public const int DepositCell = 20;
    private const float MaxDepositRadius = 17.6f; // (generator 16: 4.5 x 1.3 x 1.5 x a stretch of 2; older worlds stay within 4.5)

    public static VoxelWorld Generate(WorldGenSettings s) => GenerateWithTerrain(s).World;

    /// <summary>
    /// The world and its terrain. With <paramref name="stream"/> (a new game's world), whatever reads the tiles of the whole
    /// map is done as they are made, a band of chunk rows at a time: the flora (<see cref="Nature.FloraGenerator.Rows"/>) and
    /// connectivity's labels (<see cref="Navigation.Connectivity.Prelabel"/>); then the band's tiles are let go of
    /// (<see cref="VoxelWorld.EvictGenerated"/>) and come back when read, as far land does in play. The world is the same
    /// either way; only the memory it takes to make it differs (a 12288 world was once held whole).
    /// </summary>
    public static GeneratedWorld GenerateWithTerrain(WorldGenSettings s, WorldGenProgress? progress = null, bool stream = false, Terrain? made = null)
    {
        // A terrain made already (New colony makes it first, for the embark map) must be this recipe's, the landing aside.
        if (made != null && made.Settings != s with { Embark = null } && made.Settings != s)
            throw new ArgumentException("the terrain given was made from another recipe", nameof(made));
        var terrain = made ?? Terrain.Generate(s, progress);
        if (s.Embark is { } embark) terrain.Land(embark.X, embark.Y);
        bool tectonic = terrain.Landform != null;
        if (tectonic) progress?.Step("Laying strata", "Sandstone and limestone over slate, granite and basalt, folded up under the mountains", 0.56f, s.Shape.Generator >= 11 ? 0.575f : 0.58f);
        var world = new VoxelWorld(s.Width, s.Depth, s.Height) { Geology = Geology.For(s, terrain) };
        if (tectonic && s.Shape.Generator >= 11 && s.Height >= SkyIslands.MinHeight)
            progress?.Step("Shaping clouds", "Islands of cloud gather high over the land, here thin and scattered, there heaped into great banks", 0.575f, 0.58f);
        var sky = world.Sky = SkyIslands.For(s, terrain); // generator 11: islands of cloud over the land, vines down from them
        // Fun titles for the ground being laid, by the biomes this world has (a census every 16 tiles).
        var phases = tectonic ? GroundPhases(terrain) : [];
        int phaseShown = 0;
        if (tectonic) progress?.Step(phases[0].Title, phases[0].Detail, 0.58f, 0.58f + 0.12f / phases.Length);
        int columns = world.ChunksX * world.ChunksY, done = 0;
        // The cavern lakes come from the terrain alone and no tile pass reads them; the flora does (no glowcaps under a lake),
        // so they are known before the columns when the flora grows with them.
        bool lakesFirst = stream && s.Shape.Generator >= 7;
        if (lakesFirst) world.Geology.SetLakes(CavernFeatures.FindLakes(s, terrain, world.Geology));
        world.Regenerate = (cx, cy, cz) => RegenerateChunk(s, terrain, world, cx, cy, cz);
        void Column(int column)
        {
            int cx = column % world.ChunksX, cy = column / world.ChunksX;
            GenerateColumn(s, terrain, world, cx, cy, 0, world.ChunksZ - 1);
            int n = Interlocked.Increment(ref done);
            if (progress != null && (n & 31) == 0)
            {
                float share = (float)n / columns;
                // Each biome's turn is a step of its own (one thread moves it on; the rest just report).
                int k = Math.Min(phases.Length - 1, (int)(share * phases.Length));
                int shown = Volatile.Read(ref phaseShown);
                if (k > shown && Interlocked.CompareExchange(ref phaseShown, k, shown) == shown)
                    progress.Step(phases[k].Title, phases[k].Detail, 0.58f + 0.12f * k / phases.Length, 0.58f + 0.12f * (k + 1) / phases.Length);
                else progress.Within(share * phases.Length - k);
            }
        }
        Nature.FloraGenerator.Rows? flora = null;
        Navigation.Connectivity.Prelabels? labels = null;
        Fluids.Water.SpansAhead? spans = null;
        if (!stream) Parallel.For(0, columns, Column);
        else
        {
            // A band of chunk rows (a row of flora regions) at a time: make its columns, grow its plants, label every row whose
            // neighbours are made, then let go of the rows nothing to come reads (the next row labelled reads the one before it).
            flora = new Nature.FloraGenerator.Rows(s, terrain, world);
            labels = new Navigation.Connectivity.Prelabels(world);
            spans = new Fluids.Water.SpansAhead(world);
            var poured = Fluids.Water.BlocksPoured(terrain, world.Geology, world.ChunksX, world.ChunksY);
            int cw = world.ChunksX, ch = world.ChunksY, band = Nature.Flora.RegionSize >> Chunk.Shift, labelled = 0, gone = 0;
            for (int y0 = 0; y0 < ch; y0 += band)
            {
                int y1 = Math.Min(ch, y0 + band);
                Parallel.For(y0 * cw, y1 * cw, Column);
                flora.Grow(y0 / band);
                spans.Read(poured, y0, y1);
                int ready = y1 == ch ? ch : y1 - 1;
                Navigation.Connectivity.Prelabel(world, labels, labelled, ready);
                labelled = ready;
                int drop = y1 == ch ? ch : labelled - 1;
                Parallel.For(gone * cw, drop * cw, k => world.EvictGenerated(k % cw, k / cw));
                gone = Math.Max(gone, drop);
            }
        }
        sky?.LayKeepCovers(world); // generator 12: the ruined keeps' flagstones, planks and what is left of their roofs
        if (s.Shape.Generator >= 7 && !lakesFirst) world.Geology.SetLakes(CavernFeatures.FindLakes(s, terrain, world.Geology));
        if (tectonic && progress != null)
        {
            var (rgb, pw, ph) = terrain.Picture();
            progress.Show(rgb, pw, ph, terrain.Chart().Data); // (same size as the picture)
        }
        return new GeneratedWorld(world, terrain) { Flora = flora?.Gather(), Prelabels = labels, Spans = spans };
    }

    /// <summary>
    /// Every tile pass over chunk levels <paramref name="cz0"/>..<paramref name="cz1"/> of a chunk column: ground and strata,
    /// ore, caverns, cavern lodes, sky islands. Each pass reads only the seed, the terrain and this column's own tiles, so a
    /// column (or one chunk of it) comes out the same whenever and wherever it is made.
    /// </summary>
    private static void GenerateColumn(WorldGenSettings s, Terrain terrain, IGenWorld world, int cx, int cy, int cz0, int cz1)
    {
        FillColumn(s, terrain, world, cx, cy, cz0, cz1);
        PlaceOre(s, world, cx, cy, cz0, cz1);
        CarveCaverns(terrain, world, cx, cy, cz0, cz1);
        if (s.Shape.Generator >= 7) CavernFeatures.PlaceLodes(s, terrain, world, cx, cy, cz0, cz1); // generator 7: caverns worth finding
        world.Sky?.Fill(world, cx, cy, cz0, cz1);
    }

    /// <summary>
    /// One chunk's tiles as generated, made again on its own (an evicted chunk read again: <see cref="VoxelWorld.Restore"/>).
    /// What the world's generation adds besides tiles (unseen cavern cells, the keeps' floors and roofs) stays on the chunk,
    /// which is never evicted with them.
    /// </summary>
    internal static Chunk RegenerateChunk(WorldGenSettings s, Terrain terrain, VoxelWorld world, int cx, int cy, int cz)
    {
        var one = new OneChunk(world, cx, cy, cz);
        GenerateColumn(s, terrain, one, cx, cy, cz, cz);
        return one.Chunk;
    }

    /// <summary>A single chunk to generate into (see <see cref="RegenerateChunk"/>): the passes touch nothing else.</summary>
    private sealed class OneChunk(VoxelWorld world, int cx, int cy, int cz) : IGenWorld
    {
        public readonly Chunk Chunk = new(new ChunkCoord(cx, cy, cz));
        public int Width => world.Width;
        public int Depth => world.Depth;
        public int Height => world.Height;
        public Geology? Geology => world.Geology;
        public SkyIslands? Sky => world.Sky;
        private bool Mine(int x, int y, int z) => x >> Chunk.Shift == cx && y >> Chunk.Shift == cy && z >> Chunk.Shift == cz;

        public TileType Get(int x, int y, int z) =>
            Mine(x, y, z) ? Chunk.Get(x & Chunk.Mask, y & Chunk.Mask, z & Chunk.Mask) : throw new InvalidOperationException($"generating chunk ({cx},{cy},{cz}) read ({x},{y},{z})");

        public void SetForGeneration(int x, int y, int z, TileType type)
        {
            if (!Mine(x, y, z)) throw new InvalidOperationException($"generating chunk ({cx},{cy},{cz}) wrote ({x},{y},{z})");
            Chunk.Set(x & Chunk.Mask, y & Chunk.Mask, z & Chunk.Mask, type);
        }

        public void SetUnseenForGeneration(int x, int y, int z) { } // (the chunk keeps its own)

        public Chunk? GetChunk(int x, int y, int z) => x == cx && y == cy && z == cz ? Chunk : null;
    }

    /// <summary>The loading screen's titles while the ground goes down: one for each biome the world has much of.</summary>
    private static (string Title, string Detail)[] GroundPhases(Terrain t)
    {
        var count = new int[Enum.GetValues<Biome>().Length];
        int total = 0;
        for (int y = 8; y < t.Depth; y += 16)
        for (int x = 8; x < t.Width; x += 16)
        {
            count[(int)Biomes.At(t, x, y).Biome]++;
            total++;
        }
        var list = new List<(string, string)>();
        void Add(Biome b, string title, string detail)
        {
            if (count[(int)b] * 50 >= total) list.Add((title, detail));
        }
        Add(Biome.Grassland, "Soiling the plains", "Grass over soil, with clay beds where it is damp");
        Add(Biome.Forest, "Mulching forest floors", "Leaf litter over deep soil");
        Add(Biome.Desert, "Baking deserts", "Where the rain shadow falls, the sand piles into dunes");
        Add(Biome.Badlands, "Weathering badlands", "Red clay and bare rock, stepped into mesas");
        Add(Biome.Savanna, "Drying the savanna", "Tall dry grass under a hot sun");
        Add(Biome.Steppe, "Settling the steppe", "Dry grass over cold, open ground");
        Add(Biome.Jungle, "Steaming the jungle", "Warm rain all year round");
        Add(Biome.Swamp, "Bogging down swamps", "Mud and still water in the low, wet places");
        Add(Biome.Taiga, "Needling the taiga", "Cold forest floors, acid and dark");
        Add(Biome.Tundra, "Freezing the tundra", "Thin soil, dry grass and frost-shattered stones");
        Add(Biome.Snow, "Snowing on the peaks", "Above the snow line it never melts");
        Add(Biome.Volcanic, "Cooling lava fields", "Black basalt and cinders round the volcanoes");
        Add(Biome.Beach, "Raking the beaches", "Sand where the sea meets the land");
        if (list.Count == 0) list.Add(("Laying the ground", "Topsoil, subsoil and rock"));
        list.Add(("Seeding ore", "Copper and tin near the top, iron below, gold, gems and aetherite in the deep"));
        list.Add(("Hollowing caverns", "Dark halls deep under the surface, veined with ore, some with still black lakes, waiting to be found"));
        return list.ToArray();
    }

    /// <summary>Levels above which mountain tops are bare rock.</summary>
    public static int RockLine(WorldGenSettings s) => (int)(s.Height * 0.78f);

    private static void FillColumn(WorldGenSettings s, Terrain t, IGenWorld world, int cx, int cy, int cz0, int cz1)
    {
        int x0 = cx * Chunk.Size, y0 = cy * Chunk.Size;
        int x1 = Math.Min(x0 + Chunk.Size, s.Width), y1 = Math.Min(y0 + Chunk.Size, s.Depth);
        int n = Chunk.Size * Chunk.Size;
        Span<int> surface = stackalloc int[n], stoneTop = stackalloc int[n];
        Span<byte> top = stackalloc byte[n], sub = stackalloc byte[n];
        int minStone = int.MaxValue, maxSurface = -1;

        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
        {
            int i = (y - y0) * Chunk.Size + (x - x0);
            int sz = t.SurfaceAt(x, y);
            var (topType, soil, subType) = SurfaceMaterial(s, t, x, y, sz);
            sub[i] = (byte)subType;
            surface[i] = sz;
            top[i] = (byte)topType;
            stoneTop[i] = sz - soil;
            minStone = Math.Min(minStone, stoneTop[i]); // every level <= stoneTop is stone
            maxSurface = Math.Max(maxSurface, sz);
        }

        for (int cz = cz0; cz <= cz1; cz++)
        {
            var chunk = world.GetChunk(cx, cy, cz)!;
            int zLo = cz * Chunk.Size, zHi = zLo + Chunk.Size - 1;
            if (zHi <= minStone)
            {
                chunk.InitUniform(TileType.Stone);
                continue;
            }
            if (zLo > maxSurface) continue; // sky: uniform air already

            var tiles = new TileType[Chunk.Volume];
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int i = (y - y0) * Chunk.Size + (x - x0);
                int zEnd = Math.Min(zHi, surface[i]);
                for (int z = zLo; z <= zEnd; z++)
                {
                    var type = z == surface[i] ? (TileType)top[i] : z > stoneTop[i] ? (TileType)sub[i] : TileType.Stone;
                    tiles[Chunk.Index(x - x0, y - y0, z - zLo)] = type;
                }
            }
            chunk.InitTiles(tiles);
        }
    }

    /// <summary>
    /// Top tile, how many levels of loose ground (top tile included) sit on the stone, and what fills those
    /// levels under the top. River channels are sand over clay, lake basins clay; flat ground right by the
    /// water is beach sand; elsewhere soil, with clay beds in patches of it.
    /// </summary>
    private static (TileType Top, int Soil, TileType Sub) SurfaceMaterial(WorldGenSettings s, Terrain t, int x, int y, int surface)
    {
        if (t.Landform != null)
        {
            var column = Biomes.At(t, x, y);
            return Biomes.Ground(t, x, y, column);
        }
        int i = y * s.Width + x;
        var kind = t.Kind[i];
        if (kind == SurfaceKind.RiverBed) return (TileType.Sand, 3, TileType.Clay);
        if (kind == SurfaceKind.LakeBed) return (TileType.Clay, 3, TileType.Clay);

        int slope = 0;
        // A river or lake bed beside the land is its bank, not a cliff: only land neighbours count.
        int Drop(int nx, int ny) => t.Kind[ny * s.Width + nx] == SurfaceKind.Land ? Math.Abs(t.SurfaceAt(nx, ny) - surface) : 0;
        if (x > 0) slope = Math.Max(slope, Drop(x - 1, y));
        if (x < s.Width - 1) slope = Math.Max(slope, Drop(x + 1, y));
        if (y > 0) slope = Math.Max(slope, Drop(x, y - 1));
        if (y < s.Depth - 1) slope = Math.Max(slope, Drop(x, y + 1));

        if (slope >= 3 || surface >= RockLine(s)) return (TileType.Stone, 0, TileType.Stone); // cliffs and peaks: bare rock
        int soil = 1 + (slope <= 1 ? 2 : 0) + (int)(Noise.Hash(x, y, 7, s.Seed) * 2); // 1..4
        if (t.WaterDistance[i] <= 1 && slope <= 1) return (TileType.Sand, soil, TileType.Sand); // beach
        // Clay beds: patches of the soil layer, commoner in damp ground near water.
        float damp = 1f - Math.Min(1f, t.WaterDistance[i] / 40f);
        bool clay = Noise.Value2D(x / 23f, y / 23f, s.Seed + 811) > 0.74f - 0.14f * damp;
        return (TileType.Grass, Math.Max(soil, clay ? 3 : 1), clay ? TileType.Clay : TileType.Soil);
    }

    /// <summary>
    /// Ore deposits: lumpy ellipsoids, at most one per <see cref="DepositCell"/>³ cell, more likely deeper down.
    /// Each chunk column writes only its own tiles, enumerating every deposit that could overlap it, so
    /// columns run in parallel and the result does not depend on scheduling.
    /// </summary>
    private static void PlaceOre(WorldGenSettings s, IGenWorld world, int cx, int cy, int cz0, int cz1)
    {
        int x0 = cx * Chunk.Size, y0 = cy * Chunk.Size;
        int x1 = Math.Min(x0 + Chunk.Size, s.Width) - 1, y1 = Math.Min(y0 + Chunk.Size, s.Depth) - 1;
        int r = (int)MathF.Ceiling(MaxDepositRadius);
        int gx0 = FloorDiv(x0 - r, DepositCell), gx1 = FloorDiv(x1 + r, DepositCell);
        int gy0 = FloorDiv(y0 - r, DepositCell), gy1 = FloorDiv(y1 + r, DepositCell);
        int gz1 = s.Height / DepositCell;

        for (int gz = 0; gz <= gz1; gz++)
        for (int gy = gy0; gy <= gy1; gy++)
        for (int gx = gx0; gx <= gx1; gx++)
        {
            float depth01 = 1f - Math.Clamp((gz + 0.5f) * DepositCell / s.Height, 0f, 1f);
            if (Noise.Hash(gx, gy, gz, s.Seed + 501) > 0.07f + 0.16f * depth01) continue;
            var mineral = DepositMineral(1f - depth01, Noise.Hash(gx, gy, gz, s.Seed + 509));

            float px = (gx + Noise.Hash(gx, gy, gz, s.Seed + 502)) * DepositCell;
            float py = (gy + Noise.Hash(gx, gy, gz, s.Seed + 503)) * DepositCell;
            float pz = (gz + Noise.Hash(gx, gy, gz, s.Seed + 504)) * DepositCell;
            // Deeper deposits are bigger (the reward for digging down); gems are small pockets.
            float scale = (0.8f + 0.5f * depth01) * (TileInfo.IsGem(mineral) ? 0.45f : 1f);
            // Generator 16: ore lodes are long veins, not lumps (a playtest found a deposit gone after a few ore): every non-gem
            // deposit half again as big, and drawn out along one axis up to twice as far.
            bool veins = s.Shape.Generator >= 16 && !TileInfo.IsGem(mineral);
            if (veins) scale *= 1.5f;
            float stretch = veins ? 1f + Noise.Hash(gx, gy, gz, s.Seed + 510) : 1f;
            bool alongX = Noise.Hash(gx, gy, gz, s.Seed + 511) < 0.5f;
            float rx = (1.5f + Noise.Hash(gx, gy, gz, s.Seed + 505) * 3f) * scale * (alongX ? stretch : 1f);
            float ry = (1.5f + Noise.Hash(gx, gy, gz, s.Seed + 506) * 3f) * scale * (alongX ? 1f : stretch);
            float rz = (1.2f + Noise.Hash(gx, gy, gz, s.Seed + 507) * 1.8f) * scale; // flattish, like seams

            int bx0 = Math.Max(x0, (int)MathF.Floor(px - rx)), bx1 = Math.Min(x1, (int)MathF.Ceiling(px + rx));
            int by0 = Math.Max(y0, (int)MathF.Floor(py - ry)), by1 = Math.Min(y1, (int)MathF.Ceiling(py + ry));
            int bz0 = Math.Max(Math.Max(1, cz0 << Chunk.Shift), (int)MathF.Floor(pz - rz)), bz1 = Math.Min(Math.Min(s.Height - 1, (cz1 << Chunk.Shift) + Chunk.Mask), (int)MathF.Ceiling(pz + rz));
            for (int z = bz0; z <= bz1; z++)
            for (int y = by0; y <= by1; y++)
            for (int x = bx0; x <= bx1; x++)
            {
                float dx = (x + 0.5f - px) / rx, dy = (y + 0.5f - py) / ry, dz = (z + 0.5f - pz) / rz;
                float lumpy = 0.75f + 0.5f * Noise.Hash(x, y, z, s.Seed + 508);
                if (dx * dx + dy * dy + dz * dz > lumpy) continue;
                if (world.Get(x, y, z) == TileType.Stone && z > world.Geology!.BedrockTop(x, y)) world.SetForGeneration(x, y, z, mineral);
            }
        }
    }

    /// <summary>
    /// Caverns (<see cref="Geology.CavernSpan"/>): open spans carved out of the rock of each cavern layer, never within
    /// <see cref="CavernRoof"/> levels of the surface nor into the bedrock. Their cells start unseen (drawn as rock until a dig
    /// breaks in). Per chunk column, like the ore.
    /// </summary>
    private static void CarveCaverns(Terrain t, IGenWorld world, int cx, int cy, int cz0, int cz1)
    {
        var g = world.Geology!;
        if (g.CavernLayers.Length == 0) return;
        int x0 = cx * Chunk.Size, y0 = cy * Chunk.Size;
        int x1 = Math.Min(x0 + Chunk.Size, world.Width), y1 = Math.Min(y0 + Chunk.Size, world.Depth);
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
        {
            int roof = t.SurfaceAt(x, y) - CavernRoof, bottom = g.BedrockTop(x, y) + 2;
            for (int layer = 0; layer < g.CavernLayers.Length; layer++)
            {
                if (!g.CavernSpan(x, y, layer, out int floor, out int height)) continue;
                for (int z = Math.Max(Math.Max(floor, bottom), cz0 << Chunk.Shift); z < floor + height && z < roof && z <= (cz1 << Chunk.Shift) + Chunk.Mask; z++)
                {
                    world.SetForGeneration(x, y, z, TileType.Air);
                    world.SetUnseenForGeneration(x, y, z);
                }
            }
        }
    }

    /// <summary>Rock left between a cavern and the surface above it.</summary>
    public const int CavernRoof = 10;

    /// <summary>
    /// Which mineral a deposit is, by height in the world (0 = bottom, 1 = top) and a random pick weighted by
    /// stratum: copper and tin near the surface, iron in the middle, silver, gold and sulfur deep, aetherite
    /// only at the very bottom; quartz geodes anywhere; gems from the middle down, the finest (diamond) only near the bottom.
    /// </summary>
    public static TileType DepositMineral(float height01, float pick)
    {
        Span<(TileType Type, float Weight)> table =
        [
            (TileType.Quartz, 1f),
            (TileType.CopperOre, height01 > 0.45f ? 3f : 0.3f),
            (TileType.TinOre, height01 > 0.45f ? 2f : 0.2f),
            (TileType.IronOre, height01 is > 0.25f and < 0.8f ? 3f : 0.4f),
            (TileType.SilverOre, height01 < 0.5f ? 1.5f : 0f),
            (TileType.GoldOre, height01 < 0.4f ? 1f : 0f),
            (TileType.Sulfur, height01 < 0.35f ? 1.5f : 0f),
            (TileType.Aetherite, height01 < 0.18f ? 2f : 0f),
            // Gems: the deeper, the rarer and finer.
            (TileType.Garnet, height01 < 0.45f ? 1.2f : 0f),
            (TileType.Sapphire, height01 < 0.3f ? 0.8f : 0f),
            (TileType.Ruby, height01 < 0.3f ? 0.8f : 0f),
            (TileType.Emerald, height01 < 0.25f ? 0.7f : 0f),
            (TileType.Diamond, height01 < 0.12f ? 0.9f : 0f),
        ];
        float total = 0;
        foreach (var (_, w) in table) total += w;
        float at = pick * total;
        foreach (var (type, w) in table)
        {
            if (at < w) return type;
            at -= w;
        }
        return TileType.Quartz;
    }

    private static int FloorDiv(int a, int b) => a >= 0 ? a / b : (a - b + 1) / b;
}
