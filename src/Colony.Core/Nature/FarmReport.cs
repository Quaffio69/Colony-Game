using Colony.Core.Industry;
using Colony.Core.World;

namespace Colony.Core.Nature;

/// <summary>
/// How a field (some farm plots) is doing, crop by crop, for its Inspect and hover card: how many plots and how many of them
/// are sown, ripe and growing, how far on the sown ones are, when the next ripens, what one harvest and a day of it give, and
/// what helps or holds it back (<see cref="Lines"/>, in the same green and red lines as a workshop's efficiency). Read only.
/// </summary>
public sealed record CropReport(PlantKind Crop, int Plots, int Spots, int Sown, int Ripe, int Barren, int Irrigated, float Growth, int TicksToNext, int PerHarvest, float PerDay)
{
    /// <summary>The cells it may grow on (a tree farm's are its spots) that can grow it now.</summary>
    public int Growable => Spots - Barren;

    /// <summary>Each crop of a field, in <see cref="Farms.Crops"/> order.</summary>
    public static List<CropReport> Of(ColonySim sim, IEnumerable<TilePos> cells)
    {
        var by = new Dictionary<PlantKind, List<TilePos>>();
        foreach (var c in cells)
            if (sim.Farms.TryGet(c, out var crop)) (by.TryGetValue(crop, out var l) ? l : by[crop] = new()).Add(c);
        var result = new List<CropReport>();
        foreach (var crop in Farms.Crops)
            if (by.TryGetValue(crop, out var plots)) result.Add(Make(sim, crop, plots));
        return result;
    }

    private static CropReport Make(ColonySim sim, PlantKind crop, List<TilePos> plots)
    {
        bool grove = crop == PlantKind.Grove;
        int spots = 0, sown = 0, ripe = 0, barren = 0, irrigated = 0, next = int.MaxValue;
        float growth = 0, perDay = 0;
        int perHarvest = 0;
        foreach (var c in plots)
        {
            bool has = sim.Flora.TryGet(c, out var plant);
            bool ours = has && (grove ? PlantInfo.IsTree(plant.Kind) : PlantInfo.IsFarmable(plant.Kind));
            if (grove && !Farms.IsGroveSpot(c) && !ours) continue; // a ride between the trees
            spots++;
            bool can = PlantInfo.CanGrowAt(sim.World, c, crop) && Farms.Suits(sim.Water, c, crop);
            if (!can && !ours) { barren++; continue; }
            bool wet = sim.Water is { } w && Farms.Irrigated(w, c);
            if (wet) irrigated++;
            int yield = Yield(sim, crop, c);
            perHarvest = Math.Max(perHarvest, yield);
            int full = Farms.CycleTicks(crop, wet);
            if (full > 0) perDay += yield * (float)Balance.Day / full;
            if (!ours) continue;
            sown++;
            growth += plant.Growth / 255f;
            if (plant.Growth >= 255) ripe++;
            else next = Math.Min(next, Farms.TicksToRipe(plant, crop, wet));
        }
        return new CropReport(crop, plots.Count, spots, sown, ripe, barren, irrigated, sown == 0 ? 0 : growth / sown, next == int.MaxValue ? 0 : next, perHarvest, perDay);
    }

    /// <summary>What one plot's harvest gives: a tree farm's tree felled grown, a crop reaped whole, a perennial picked.</summary>
    private static int Yield(ColonySim sim, PlantKind crop, TilePos c) => crop == PlantKind.Grove
        ? ColonySim.LogYield(new Plant(c, sim.Farms.GroveTree?.Invoke(c) ?? PlantKind.Oak, 255, 0))
        : PlantInfo.HarvestYield(new Plant(c, crop, 255, 0));

    /// <summary>
    /// What helps or holds the crop back, a line each: where it must grow (fertile ground, under a roof for glowcaps, under
    /// water for the water's crops) and how many plots can't, water near the plots (half again as fast), and its harvest limit.
    /// </summary>
    public List<RateLine> Lines(ColonySim sim, int faction)
    {
        var lines = new List<RateLine>();
        string name = PlantInfo.Name(Crop).ToLowerInvariant();
        string some = Barren > 0 ? $" ({Barren} of {Spots})" : "";
        var (good, bad, how) = Crop switch
        {
            _ when PlantInfo.IsCave(Crop) => ("Under a roof", "Open to the sky", $"{PlantInfo.Name(Crop)} grow on any floor, but only under a roof (rock, a floor or a roof overhead)."),
            _ when PlantInfo.IsAquatic(Crop) => ("Under water", "Dry bed", $"{PlantInfo.Name(Crop)} grows only with water standing at least half a level over its plot: a lake or sea bed, or a flooded pond."),
            PlantKind.Grove => ("Ground trees root in", "Barren ground", "Trees root in grass, soil or mud (palms and cacti in sand too), open to the sky above."),
            _ => ("Fertile ground", "Barren ground", $"{PlantInfo.Name(Crop)} grows on grass, soil or mud, open to the sky."),
        };
        lines.Add(Barren == 0
            ? new RateLine(good, 0, RateTone.Good, how)
            : new RateLine(bad + some, -(float)Barren / Math.Max(1, Spots), RateTone.Bad, $"{Barren} plots can't grow {name}: {how} Change the crop or zone the field elsewhere."));
        if (!PlantInfo.IsAquatic(Crop) && Growable > 0)
        {
            string share = Irrigated > 0 && Irrigated < Growable ? $" ({Irrigated} of {Growable})" : "";
            lines.Add(Irrigated > 0
                ? new RateLine("Irrigated" + share, Balance.IrrigationSpeed - 1, RateTone.Good, $"Water within {Farms.IrrigationRadius} tiles of a plot (a ditch, a pond, a river) grows it half again as fast." + (share.Length > 0 ? " Dig a ditch to the rest." : ""))
                : new RateLine("Not irrigated", 0, RateTone.Bad, $"Water within {Farms.IrrigationRadius} tiles of a plot (a ditch, a pond, a river) grows it half again as fast: +50%."));
        }
        int limit = sim.Farms.LimitOf(faction, Crop);
        if (limit > 0 && PlantInfo.Harvest(Crop) is { } item)
            lines.Add(sim.Farms.Enough(faction, Crop)
                ? new RateLine("Stocked up", -1, RateTone.Bad, $"The colony holds its harvest limit of {limit} {item.Name.ToLowerInvariant()}: ripe {name} stands unharvested until stock falls below it (Harvest, below).")
                : new RateLine($"Harvested until {limit}", 0, RateTone.Note, $"Ripe {name} is left standing once the colony holds {limit} {item.Name.ToLowerInvariant()}."));
        return lines;
    }
}
