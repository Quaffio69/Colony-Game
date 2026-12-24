using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Nature;

/// <summary>
/// Forests growing back, slowly, where they stood when the world was made. Every <see cref="Interval"/> ticks a handful
/// of tree grid cells are drawn at random (hashed from the round: deterministic) and asked what world generation put
/// there (<see cref="FloraGenerator.NaturalTree"/>); if that was a tree and its spot stands empty on open ground under the
/// sky, with nothing built, zoned, stored or ordered on it, a sapling of that kind sprouts and grows to full height over
/// <see cref="Balance.TreeGrowDays"/>. The draw rate makes a cleared spot wait <see cref="Balance.TreeRegrowDays"/> on
/// average, so a felled wood fills in over a season while land that never had trees (meadow, a colony's yards) never
/// gets any. Only saplings are tracked, so nothing scans the map. Worlds without their generated terrain (hand-built) regrow nothing.
/// </summary>
public sealed class Reforestation
{
    /// <summary>Ticks between rounds.</summary>
    public const int Interval = 480;
    /// <summary>A sapling's growth when it sprouts.</summary>
    public const byte SproutGrowth = 12;

    private readonly List<TilePos> _saplings = new();
    private bool _tame; // loaded from a world that had no terrain to regrow from

    private WorldGenSettings? Wild(ColonySim sim) =>
        !_tame && sim.Terrain is { Settings: { } s } && s.Width == sim.World.Width && s.Depth == sim.World.Depth ? s : null;

    /// <summary>Saplings growing now.</summary>
    public int Count => _saplings.Count;
    /// <summary>Trees that have sprouted since the world began (for tests and the bench).</summary>
    public int Sprouted { get; private set; }

    internal void Tick(ColonySim sim)
    {
        // A round's draws spread over its ticks (each tick the draws whose index falls on its place in the round): all at
        // once they were ~30 ms every 480 ticks on an 8192 map. Saplings grow at the round's start.
        long round = sim.Tick / Interval;
        int phase = (int)(sim.Tick % Interval);
        if (phase == 0) Grow(sim, round);
        if (Wild(sim) is { } settings) Seed(sim, settings, sim.Terrain!, round, phase, Interval);
    }

    /// <summary>One round at once (tests): saplings grow, then a few spots are tried.</summary>
    internal void Round(ColonySim sim, long round)
    {
        Grow(sim, round);
        // Only over the terrain this world was made from: a hand-built world has none (and keeps none through a save).
        if (Wild(sim) is { } settings)
            Seed(sim, settings, sim.Terrain!, round, 0, 1);
    }

    /// <summary>Grid cells drawn a round: the whole grid once per <see cref="Balance.TreeRegrowDays"/> on average.</summary>
    public static int Draws(long gridCells) =>
        (int)Math.Max(1, gridCells * Interval / (long)(Balance.TreeRegrowDays * Balance.Day));

    /// <summary>The round's draws whose index is <paramref name="slice"/> modulo <paramref name="slices"/>.</summary>
    private void Seed(ColonySim sim, WorldGenSettings settings, Procedural.Terrain terrain, long round, int slice, int slices)
    {
        var (gw, gd) = FloraGenerator.TreeGrid(settings);
        long cells = (long)gw * gd;
        int draws = Draws(cells);
        for (int i = slice; i < draws; i += slices)
        {
            // Two hashes make the index (a float's 24 bits alone would leave cells of a big grid out).
            long hi = (long)(Procedural.Noise.Hash(i, (int)round, 1, 0x7EE5) * 4096), lo = (long)(Procedural.Noise.Hash(i, (int)round, 2, 0x7EE5) * 4096);
            long index = (hi * 4096 + lo) % cells;
            int gx = (int)(index % gw), gy = (int)(index / gw);
            // Its tree still standing (most of the map, most of the time): nothing to do, and no tiles read to know it (a
            // read far from everyone brings back a chunk eviction let go of: milliseconds a tick and memory kept on 12288).
            if (FloraGenerator.NaturalTreeSpot(settings, terrain, gx, gy) is { } spot && sim.Flora.TryGet(spot, out _)) continue;
            if (FloraGenerator.NaturalTree(settings, terrain, sim.World, gx, gy) is not { } tree) continue;
            var p = tree.Position;
            if (sim.Flora.TryGet(p, out _) || !CanSprout(sim, p, tree.Kind)) continue;
            if (!sim.Flora.Add(new Plant(p, tree.Kind, SproutGrowth, tree.Variant))) continue;
            _saplings.Add(p);
            Sprouted++;
        }
    }

    /// <summary>
    /// Whether a sapling may sprout at a spot: open ground it can root in, under the sky, dry, with no floor or roof, no
    /// wall near it, and nothing of anyone's there (zone, room, farm, belt, blueprint, pile, order).
    /// </summary>
    public static bool CanSprout(ColonySim sim, TilePos p, PlantKind kind)
    {
        var world = sim.World;
        if (!PlantInfo.CanGrowAt(world, p, kind)) return false;
        if (world.LayerTop(p.X, p.Y, p.Z) != p.Z - 1) return false; // under an overhang or a deck (not a sky island far overhead)
        if (world.CoverAt(p) != 0 || sim.Water.MassAt(p) >= Fluids.Water.MinMass) return false;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
            if (world.EdgesAt(p.X + dx, p.Y + dy, p.Z) != 0) return false; // beside a house wall
        if (sim.Stockpiles.Contains(p) || sim.Rooms.RoomAt(p) != null || sim.Farms.Contains(p) || sim.Conveyors.Contains(p)) return false;
        if (sim.Constructions.At(p) != null || sim.Constructions.CoverAt(p, false) != null || sim.Constructions.CoverAt(p, true) != null) return false;
        if (sim.Items.TryGet(p, out _) || sim.Designations.Contains(p) || sim.Rooms.PartAt(p) != null) return false;
        return true;
    }

    private void Grow(ColonySim sim, long round)
    {
        if (_saplings.Count == 0) return;
        int ticks = (int)(Balance.TreeGrowDays * Balance.Day);
        int step = (int)((round + 1) * 255L * Interval / ticks - round * 255L * Interval / ticks);
        int keep = 0;
        for (int i = 0; i < _saplings.Count; i++)
        {
            var p = _saplings[i];
            if (!sim.Flora.TryGet(p, out var plant) || !PlantInfo.IsTree(plant.Kind) || plant.Growth >= 255) continue; // felled, or grown
            if (step > 0) sim.Flora.Update(plant with { Growth = (byte)Math.Min(255, plant.Growth + step) });
            _saplings[keep++] = p;
        }
        _saplings.RemoveRange(keep, _saplings.Count - keep);
    }

    // ---- Snapshot -----------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w, ColonySim sim)
    {
        w.Write(_saplings.Count);
        foreach (var p in _saplings) Net.SnapIO.Write(w, p);
        w.Write(Sprouted);
        w.Write(Wild(sim) == null);
    }

    internal void SnapLoad(BinaryReader r)
    {
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++) _saplings.Add(Net.SnapIO.ReadPos(r));
        Sprouted = r.ReadInt32();
        _tame = r.ReadBoolean();
    }
}
