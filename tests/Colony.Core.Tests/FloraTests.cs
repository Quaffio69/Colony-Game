using Colony.Core.Nature;
using Colony.Core.Orders;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Tests;

public class FloraTests
{
    private static readonly WorldGenSettings Large = new(Seed: 12345, Width: 512, Depth: 512, Height: 192);

    [Fact]
    public void Generation_IsDeterministic_AndOnlyOnFertileDryLand()
    {
        var (w, t) = WorldGenerator.GenerateWithTerrain(Large);
        var a = FloraGenerator.Generate(Large, t, w);
        var b = FloraGenerator.Generate(Large, t, w);
        Assert.Equal(a.All.ToList(), b.All.ToList());

        int trees = 0, conifers = 0, reeds = 0, aquatic = 0;
        foreach (var p in a.All)
        {
            if (p.Kind == PlantKind.Glowcap && w.IsUnseen(p.Position))
            {
                Assert.True(PlantInfo.CanGrowAt(w, p.Position, PlantKind.Glowcap), $"{p}: cave glowcap with no ground or roof");
                continue; // wild glowcaps on cavern floors (CavernTests)
            }
            if (PlantInfo.IsAquatic(p.Kind))
            {
                // Life on the beds: under the terrain's water, never on dry land.
                int k = p.Position.Y * w.Width + p.Position.X;
                Assert.True(PlantInfo.CanGrowAt(w, p.Position, p.Kind), $"{p}: no bed");
                Assert.True(t.Water[k] >= 2 && t.Kind[k] != SurfaceKind.Land, $"{p}: not under water");
                aquatic++;
                continue;
            }
            Assert.True(PlantInfo.CanGrowAt(w, p.Position), $"{p} has no ground");
            int i = p.Position.Y * w.Width + p.Position.X;
            bool up = w.Sky?.TopAt(p.Position.X, p.Position.Y) == p.Position.Z - 1; // on a sky island, whatever lies under it
            if (!up) Assert.Equal(SurfaceKind.Land, t.Kind[i]);
            Assert.True(TileInfo.IsFertile(w.Get(p.Position.X, p.Position.Y, p.Position.Z - 1)), $"{p} not on fertile ground");
            if (PlantInfo.IsTree(p.Kind))
            {
                trees++;
                Assert.True(Procedural.Biomes.At(t, p.Position.X, p.Position.Y).Temperature > -1.5f, $"{p} above the treeline");
                if (p.Kind is PlantKind.Pine or PlantKind.Spruce) conifers++;
            }
            if (p.Kind == PlantKind.Reeds)
            {
                reeds++;
                Assert.True(t.WaterDistance[i] <= 2 || Procedural.Biomes.At(t, p.Position.X, p.Position.Y).Biome == Procedural.Biome.Swamp, $"{p} reeds far from water");
            }
        }
        Assert.True(trees > 2000, $"only {trees} trees");
        Assert.True(a.Count - trees > 2000, $"only {a.Count - trees} plants");
        Assert.True(conifers > 0 && conifers < trees);
        Assert.True(reeds > 0);
        Assert.True(aquatic > 50, $"only {aquatic} kelp beds, oyster beds and shoals");
    }

    [Fact]
    public void AddRemoveAndLookup_KeepRegionsConsistent()
    {
        var w = new VoxelWorld(300, 300, 8);
        for (int y = 0; y < 300; y++)
        for (int x = 0; x < 300; x++)
            w.Set(x, y, 0, TileType.Grass);
        var f = new Flora(w);
        var a = new Plant(new TilePos(5, 5, 1), PlantKind.Oak, 255, 0);
        var b = new Plant(new TilePos(6, 5, 1), PlantKind.Fern, 100, 1);
        var c = new Plant(new TilePos(200, 150, 1), PlantKind.Pine, 255, 2);
        Assert.True(f.Add(a) && f.Add(b) && f.Add(c));
        Assert.False(f.Add(a with { Kind = PlantKind.Birch })); // occupied
        Assert.False(f.Add(a with { Position = new TilePos(9, 9, 3) })); // floating: no ground
        int v = f.RegionVersion(0, 0);

        Assert.True(f.Remove(a.Position, out var removed));
        Assert.Equal(a, removed);
        Assert.True(f.TryGet(b.Position, out var stillThere) && stillThere == b); // swap-remove kept the index right
        Assert.NotEqual(v, f.RegionVersion(0, 0));
        Assert.Equal(1, f.InRegion(1, 1).Count);
        Assert.Equal(2, f.Count);
    }

    [Fact]
    public void PackedRegions_AnswerLikeAPlainMap_AndSaveAndLoadAlike()
    {
        // Grass on several levels (a terraced block) so plants sit at many heights and in many regions.
        var w = new VoxelWorld(300, 260, 40);
        for (int y = 0; y < 260; y++)
        for (int x = 0; x < 300; x++)
            w.Set(x, y, (x * 7 + y * 3) % 37, TileType.Grass);
        var f = new Flora(w);
        var truth = new Dictionary<TilePos, Plant>();
        for (int i = 0; i < 60000; i++)
        {
            uint h = (uint)i * 2654435761u ^ (uint)(i >> 3) * 40503u;
            int x = (int)(h % 300), y = (int)((h >> 9) % 260);
            var cell = new TilePos(x, y, (x * 7 + y * 3) % 37 + 1);
            var plant = new Plant(cell, (PlantKind)((h >> 20) % 6), (byte)(h >> 3), (byte)(h >> 11));
            switch ((h >> 27) % 4)
            {
                case 0 or 1:
                    Assert.Equal(!truth.ContainsKey(cell), f.Add(plant));
                    truth.TryAdd(cell, plant);
                    break;
                case 2:
                    Assert.Equal(truth.Remove(cell, out var gone), f.Remove(cell, out var removed));
                    if (gone != default) Assert.Equal(gone, removed);
                    break;
                default:
                    var grown = plant with { Kind = truth.TryGetValue(cell, out var had) ? had.Kind : plant.Kind };
                    Assert.Equal(truth.ContainsKey(cell), f.Update(grown));
                    if (truth.ContainsKey(cell)) truth[cell] = grown;
                    break;
            }
            if (i % 997 == 0) Assert.False(f.TryGet(cell with { Z = cell.Z + 1 }, out _));
        }
        Assert.Equal(truth.Count, f.Count);
        Assert.True(truth.Count > 5000);
        foreach (var (cell, plant) in truth) Assert.True(f.TryGet(cell, out var got) && got == plant, $"{cell}");
        Assert.Equal(truth.Count, f.All.Count());
        for (int ry = 0; ry < f.RegionsY; ry++)
        for (int rx = 0; rx < f.RegionsX; rx++)
            foreach (var p in f.InRegion(rx, ry))
                Assert.True(p.Position.X >> Flora.RegionShift == rx && p.Position.Y >> Flora.RegionShift == ry && truth[p.Position] == p);

        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) f.SnapSave(bw);
        ms.Position = 0;
        var g = new Flora(w);
        using (var br = new BinaryReader(ms)) g.SnapLoad(br);
        Assert.Equal(f.All.ToList(), g.All.ToList());
        Assert.Equal(f.Count, g.Count);
    }

    [Fact]
    public void DiggingTheGround_RemovesThePlantOnIt()
    {
        var w = new VoxelWorld(20, 20, 8);
        for (int z = 0; z <= 2; z++)
        for (int y = 0; y < 20; y++)
        for (int x = 0; x < 20; x++)
            w.Set(x, y, z, z == 2 ? TileType.Grass : TileType.Stone);
        var sim = new ColonySim(w);
        sim.Flora.Add(new Plant(new TilePos(5, 5, 3), PlantKind.Oak, 255, 0));
        sim.Flora.Add(new Plant(new TilePos(8, 8, 3), PlantKind.Shrub, 255, 0));

        sim.Designations.Designate(new TilePos(5, 5, 2));
        sim.CompleteDesignation(new TilePos(5, 5, 2));
        sim.Designations.Designate(new TilePos(8, 8, 2), DesignationKind.DownStair);
        sim.CompleteDesignation(new TilePos(8, 8, 2));

        Assert.Equal(0, sim.Flora.Count);
    }

    [Fact]
    public void PlantOrders_KeepToTheLayerTheyWerePaintedOn()
    {
        // Ground to z=9 (grass at 9) with a cavern hollowed out at z=4..5 under the same columns.
        var w = new VoxelWorld(20, 20, 16);
        for (int z = 0; z <= 9; z++)
        for (int y = 0; y < 20; y++)
        for (int x = 0; x < 20; x++)
            w.Set(x, y, z, z == 9 ? TileType.Grass : z is 4 or 5 && x is > 2 and < 12 && y is > 2 and < 12 ? TileType.Air : TileType.Stone);
        var sim = new ColonySim(w);
        Assert.True(sim.Flora.Add(new Plant(new TilePos(5, 5, 10), PlantKind.BerryBush, 255, 0)));
        Assert.True(sim.Flora.Add(new Plant(new TilePos(6, 6, 4), PlantKind.Glowcap, 255, 0)));
        Assert.Equal(VoxelWorld.LayerSurface, w.LayerOf(5, 5, 10));
        Assert.Equal(VoxelWorld.LayerDeep, w.LayerOf(6, 6, 4));

        // Painted on the land: only the bush up there.
        Assert.Equal(1, sim.Designations.DesignatePlantArea(DesignationKind.Gather, 0, 0, 19, 19, at: new TilePos(8, 8, 10)));
        Assert.True(sim.Designations.Contains(new TilePos(5, 5, 10)));
        Assert.False(sim.Designations.Contains(new TilePos(6, 6, 4)));
        // Cancelled in the cavern: the land's order stays.
        Assert.Equal(0, sim.Designations.CancelPlantArea(DesignationKind.Gather, 0, 0, 19, 19, at: new TilePos(8, 8, 4)));
        // Painted in the cavern: the glowcaps down there; with no layer, every one.
        Assert.Equal(1, sim.Designations.DesignatePlantArea(DesignationKind.Gather, 0, 0, 19, 19, at: new TilePos(8, 8, 4)));
        Assert.Equal(2, sim.Designations.CancelPlantArea(DesignationKind.Gather, 0, 0, 19, 19));
    }

    [Fact]
    public void CaveIns_CarryPlantsDown_AndCrushThoseBelow()
    {
        var w = new VoxelWorld(24, 24, 16);
        for (int y = 0; y < 24; y++)
        for (int x = 0; x < 24; x++)
        {
            for (int z = 0; z <= 2; z++) w.Set(x, y, z, TileType.Stone);
            w.Set(x, y, 3, TileType.Grass);
        }
        // A grassy slab two levels up, held by a corner post.
        for (int z = 4; z <= 5; z++) w.Set(12, 12, z, TileType.Stone);
        for (int y = 8; y <= 12; y++)
        for (int x = 8; x <= 12; x++)
            w.Set(x, y, 6, TileType.Grass);
        var sim = new ColonySim(w);
        var rider = new Plant(new TilePos(9, 9, 7), PlantKind.Birch, 255, 3);
        Assert.True(sim.Flora.Add(rider));

        w.Set(12, 12, 4, TileType.Air); // cut the post at its base...
        var victim = new Plant(new TilePos(12, 12, 4), PlantKind.Flowers, 255, 4);
        Assert.True(sim.Flora.Add(victim)); // ...where flowers now grow, right under the falling post
        sim.CheckSupport(new TilePos(12, 12, 4));

        int drop = sim.RecentCaveIns[0].Drop;
        Assert.Equal(1, drop);
        Assert.True(sim.Flora.TryGet(rider.Position.Offset(0, 0, -drop), out var moved));
        Assert.Equal(PlantKind.Birch, moved.Kind);
        Assert.False(sim.Flora.TryGet(victim.Position, out _));
    }

    [Fact]
    public void AFelledWood_GrowsBackWhereTreesStood_AndNowhereElse()
    {
        var settings = new WorldGenSettings(Seed: 1, Width: 64, Depth: 64, Height: 40);
        var sim = ColonySim.Generate(settings, colonists: 0);
        var trees = sim.Flora.All.Where(p => PlantInfo.IsTree(p.Kind)).ToList();
        Assert.NotEmpty(trees);
        // World generation and regrowth agree on every spot.
        foreach (var t in trees)
            Assert.Equal(t, FloraGenerator.NaturalTree(settings, sim.Terrain!, sim.World, t.Position.X / 3, t.Position.Y / 3));

        foreach (var t in trees) sim.Flora.Remove(t.Position, out _);
        var spots = trees.ToDictionary(t => t.Position, t => t.Kind);
        long rounds = (long)(3 * Balance.TreeRegrowDays * Balance.Day / Reforestation.Interval);
        for (long r = 1; r <= rounds; r++) sim.Reforestation.Round(sim, r);

        var regrown = sim.Flora.All.Where(p => PlantInfo.IsTree(p.Kind)).ToList();
        Assert.True(regrown.Count > trees.Count / 2, $"{regrown.Count} of {trees.Count} trees back");
        Assert.All(regrown, p => Assert.Equal(spots[p.Position], p.Kind));
        Assert.Contains(regrown, p => p.Growth == 255);
        Assert.Contains(regrown, p => p.Growth < 255);

        // Saplings finish growing and are let go.
        for (long r = rounds + 1; r <= rounds + (long)(Balance.TreeGrowDays * Balance.Day / Reforestation.Interval) + 1; r++) sim.Reforestation.Round(sim, r);
        Assert.True(sim.Reforestation.Count < sim.Reforestation.Sprouted);
    }

    [Fact]
    public void NoSaplingSprouts_OnAStockpile()
    {
        var settings = new WorldGenSettings(Seed: 1, Width: 64, Depth: 64, Height: 40);
        var sim = ColonySim.Generate(settings, colonists: 0);
        var tree = sim.Flora.All.First(p => PlantInfo.IsTree(p.Kind));
        sim.Flora.Remove(tree.Position, out _);
        Assert.True(Reforestation.CanSprout(sim, tree.Position, tree.Kind));
        sim.Stockpiles.Add(tree.Position);
        Assert.False(Reforestation.CanSprout(sim, tree.Position, tree.Kind));
    }
}
