using Colony.Core.Agents;
using Colony.Core.Navigation;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Nature;

/// <summary>
/// Animals and the water (docs/design/wildlife.md, Water animals). <b>Aquatic</b> kinds live in it: they swim the floor
/// of the sea, lakes and rivers wherever the water over it is deep enough for them (<see cref="AnimalKind.Depth"/>; the
/// game draws them up in the water), come in where there is water round a colony and hunt only what is in reach of the
/// water. Out of it (the water drained or dug away from them, washed up) they are <b>stranded</b>: they flop for the
/// nearest water, slowly, losing their health, and die if they don't reach it in time. <b>Semiaquatic</b> kinds live by
/// the water: they go on land and in the water alike, swim nearly as fast as they walk, and run for the water when
/// frightened.
/// </summary>
public sealed partial class Wildlife
{
    /// <summary>How deep the water stands over a cell's floor (levels; 0 dry).</summary>
    internal static float DepthOf(ColonySim sim, TilePos p) => sim.Water.DepthAt(p).Depth;

    /// <summary>Whether a kind would go to a cell of its own accord (grazing, wandering, coming in): an aquatic kind where the
    /// water is deep enough, a land kind out of deep water, a semiaquatic one anywhere.</summary>
    internal static bool Suits(ColonySim sim, AnimalKind k, TilePos p) => k.Habitat switch
    {
        AnimalHabitat.Aquatic => DepthOf(sim, p) >= k.Depth,
        AnimalHabitat.Semiaquatic => true,
        _ => sim.Water.Level(p) < 3,
    };

    /// <summary>
    /// Whether a hunter can get at an animal where it is: an aquatic one only in water deep enough for it; a land one never
    /// at a fish in the water (a stranded one, yes); a semiaquatic one (a crocodile, a polar bear) anything.
    /// </summary>
    internal static bool CanReach(ColonySim sim, AnimalKind hunter, Animal prey) =>
        (hunter.IsRavager || FitsRealm(sim, hunter, prey.Position)) && hunter.Habitat switch
    {
        AnimalHabitat.Aquatic => DepthOf(sim, prey.Position) >= hunter.Depth,
        AnimalHabitat.Land => !prey.Kind.IsAquatic || prey.Mode == AnimalMode.Stranded,
        _ => true,
    };

    /// <summary>Whether an animal can get at a person where they stand: an aquatic one only at a swimmer or wader in water deep
    /// enough for it.</summary>
    internal static bool CanReach(ColonySim sim, AnimalKind k, Colonist c) =>
        (!k.IsAquatic || DepthOf(sim, c.Position) >= k.Depth) && (k.IsRavager || k.Realm == AnimalRealm.Surface || FitsRealm(sim, k, c.Position));

    // ---- Stranded --------------------------------------------------------------------------------------------------

    /// <summary>
    /// An aquatic animal's look at the water round it (each sense): out of it, it is stranded and finds the way to the nearest
    /// water; back in deep enough water, it swims off. Stranded, it loses its health a little at a time. True while
    /// stranded (it notices nothing else).
    /// </summary>
    private bool WaterCheck(ColonySim sim, Animal a)
    {
        long t = sim.Tick;
        var k = a.Kind;
        float depth = DepthOf(sim, a.Position);
        if (a.Mode != AnimalMode.Stranded)
        {
            if (depth >= Balance.StrandDepth) return false;
            a.Mode = AnimalMode.Stranded;
            a.ClearTarget();
            a.ModeUntil = t; // (looks for the water at once)
            Log(sim, $"{Who(a)} is stranded at {a.Position.X},{a.Position.Y}");
        }
        if (depth >= k.Depth)
        {
            Log(sim, $"{Who(a)} is back in the water");
            a.Path = null;
            Rest(sim, a, AnimalMode.Graze, 20, 60);
            return false;
        }
        // Out of the water it dies by degrees: StrandTicks from whole to dead (health checked every 40 ticks).
        if ((t + a.Id) % 40 < SenseEvery && depth < Balance.StrandDepth)
        {
            int hurt = Math.Max(1, (k.MaxHealth * 40 + Balance.StrandTicks - 1) / Balance.StrandTicks);
            Hurt(sim, a, hurt, null, null);
        }
        return true;
    }

    /// <summary>A stranded animal flops along its way to the water (found afresh when it has none or every so often); with
    /// none in reach it lies gasping.</summary>
    private void ActStranded(ColonySim sim, Animal a)
    {
        long t = sim.Tick;
        if (t >= a.ModeUntil)
        {
            a.ModeUntil = t + 400;
            a.Path = null;
            if (!sim.PathBudgetExhausted)
            {
                sim.PathSearches++;
                if (PathToWater(sim, a) is { Count: > 0 } path)
                {
                    a.Goal = path[^1];
                    a.Path = path;
                    a.PathAt = 0;
                }
                else a.Goal = a.Position; // nowhere to go: it lies where it is
            }
        }
        if (a.Goal == a.Position) return;
        StepToward(sim, a, a.Goal, 1f, path: false);
    }

    /// <summary>Cells a stranded animal's search for the water may look through (a flop of a dozen tiles or so).</summary>
    private const int StrandSearch = 1500;

    /// <summary>The way from a stranded animal to the nearest water deep enough for it (by its own moves: walking, and
    /// dropping off a bank into the water), breadth first; null if none is near.</summary>
    private List<TilePos>? PathToWater(ColonySim sim, Animal a)
    {
        var from = new Dictionary<TilePos, TilePos> { [a.Position] = a.Position };
        var queue = new Queue<TilePos>();
        queue.Enqueue(a.Position);
        var moves = new List<(TilePos To, float Cost)>(12);
        while (queue.Count > 0 && from.Count < StrandSearch)
        {
            var p = queue.Dequeue();
            if (p != a.Position && DepthOf(sim, p) >= a.Kind.Depth)
            {
                var path = new List<TilePos>();
                for (var q = p; q != a.Position; q = from[q]) path.Add(q);
                path.Reverse();
                return path;
            }
            Moves(sim, a, p, moves);
            foreach (var (to, _) in moves)
                if (from.TryAdd(to, p)) queue.Enqueue(to);
        }
        return null;
    }

    // ---- Swimmers' moves: off a bank into the water -----------------------------------------------------------------

    /// <summary>An animal's moves from a cell: everyone's (<see cref="Movement.GetMoves"/>), and for a swimmer a dive off a bank
    /// or ledge (2 to 5 levels) into water at least a level deep below.</summary>
    private static void Moves(ColonySim sim, Animal a, TilePos p, List<(TilePos To, float Cost)> moves)
    {
        Movement.GetMoves(sim.World, p, moves);
        if (a.Kind.Swims) Dives(sim, p, moves);
        if (a.Kind.Flies) Flights(sim, p, moves);
    }

    private static readonly (int Dx, int Dy)[] Sides = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    private static void Dives(ColonySim sim, TilePos p, List<(TilePos To, float Cost)> moves)
    {
        var w = sim.World;
        foreach (var (dx, dy) in Sides)
        {
            int x = p.X + dx, y = p.Y + dy;
            var edge = new TilePos(x, y, p.Z);
            if (!Movement.IsOpen(w, x, y, p.Z) || Movement.IsStandable(w, edge) || Movement.EdgeBlocks(w, p, edge)) continue;
            for (int z = p.Z - 1; z >= Math.Max(1, p.Z - 5); z--)
            {
                if (!Movement.IsOpen(w, x, y, z)) break;
                var q = new TilePos(x, y, z);
                if (!Movement.IsStandable(w, q)) continue;
                if (z < p.Z - 1 && DepthOf(sim, q) >= 1f) moves.Add((q, 1.5f + 0.3f * (p.Z - z))); // (a drop of one is anyone's)
                break;
            }
        }
    }

    /// <summary>The cost of a move an animal may make (a swimmer's dive included), or null.</summary>
    private float? MoveCost(ColonySim sim, Animal a, TilePos from, TilePos to)
    {
        Moves(sim, a, from, _costMoves);
        foreach (var (q, c) in _costMoves)
            if (q == to) return c;
        return null;
    }

    private readonly List<(TilePos To, float Cost)> _costMoves = new(12);

    // ---- Semiaquatic: the water is their refuge ---------------------------------------------------------------------

    /// <summary>
    /// A frightened semiaquatic animal on land makes for the water first when there is some near (within
    /// <see cref="Balance.WaterRefuge"/>) that isn't toward what frightened it: the nearest cell a level deep or more.
    /// </summary>
    private static void SeekWater(ColonySim sim, Animal a, TilePos from)
    {
        a.ToWater = false;
        if (a.Kind.Habitat != AnimalHabitat.Semiaquatic || DepthOf(sim, a.Position) >= 1f) return;
        var w = sim.World;
        int r = Balance.WaterRefuge, here = Dist(a.Position, from);
        TilePos? best = null;
        int bestD = int.MaxValue;
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
            if (d >= bestD || d == 0) continue;
            int x = a.Position.X + dx, y = a.Position.Y + dy;
            if (!w.InBounds(x, y, 0)) continue;
            foreach (int dz in (ReadOnlySpan<int>)[0, -1, 1, -2])
            {
                var p = new TilePos(x, y, a.Position.Z + dz);
                if (!Movement.IsStandable(w, p) || DepthOf(sim, p) < 1f) continue;
                if (Dist(p, from) < here - 1) break; // toward the danger: no refuge
                (best, bestD) = (p, d);
                break;
            }
        }
        if (best is not { } cell) return;
        a.Goal = cell;
        a.ToWater = true;
    }

    // ---- Coming in: aquatic groups where there is water ----------------------------------------------------------------

    /// <summary>How many groups of aquatic animals the water round a spot carries (by its sea, lake and river columns; none in a
    /// world without terrain).</summary>
    private static int AquaTarget(ColonySim sim, TilePos at)
    {
        if (sim.Terrain is not { } t) return 0;
        const int step = 4, r = Balance.AnimalDespawn;
        int n = 0;
        for (int y = Math.Max(0, at.Y - r); y < Math.Min(t.Depth, at.Y + r); y += step)
        for (int x = Math.Max(0, at.X - r); x < Math.Min(t.Width, at.X + r); x += step)
            if (t.Kind[y * t.Width + x] != SurfaceKind.Land) n++;
        return Math.Min(Balance.AquaGroupsNear, n * step * step / Balance.AquaTilesPerGroup);
    }

    /// <summary>An aquatic kind for a spot of water (its biome, climate and depth), weighted; null if none lives there.</summary>
    private AnimalKind? PickAquatic(ColonySim sim, TilePos at, float depth, float roll)
    {
        var biome = BiomeAt(sim, at.X, at.Y);
        var climate = ClimateAt(sim, at.X, at.Y);
        float hunted = 1f / (1 + _hunted.GetValueOrDefault(HuntedKey(at)));
        if (Roll(sim.Tick, at.X, at.Y, 0x5d) > hunted) return null;
        float total = 0;
        foreach (var k in Animals.All) total += AquaWeight(k, biome, climate, depth);
        if (total <= 0) return null;
        float pick = roll * total;
        foreach (var k in Animals.All)
        {
            float wgt = AquaWeight(k, biome, climate, depth);
            if (wgt > 0 && (pick -= wgt) < 0) return k;
        }
        return null;
    }

    private static float AquaWeight(AnimalKind k, Biome biome, AnimalClimate climate, float depth) =>
        !k.IsAquatic || Array.IndexOf(k.Biomes, biome) < 0 || (k.Climate & climate) == 0 || k.Depth > depth ? 0 : RarityWeight(k.Rarity) * Abundance(k);

    /// <summary>The climate of a column (temperate in a world without terrain).</summary>
    internal static AnimalClimate ClimateAt(ColonySim sim, int x, int y) =>
        sim.Terrain is { Landform: not null } t ? AnimalKind.ClimateOf(Biomes.At(t, x, y).Temperature) : AnimalClimate.Temperate;

    /// <summary>A group of aquatic animals in the water a little way round a spot (between <paramref name="min"/> and
    /// <paramref name="max"/> tiles), of a kind that water carries; null if no spot in a few tries suits.</summary>
    private List<Animal>? TrySpawnAquatic(ColonySim sim, TilePos centre, int min, int max, int salt)
    {
        var w = sim.World;
        long t = sim.Tick;
        if (sim.Terrain is not { } terrain) return null;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            float angle = Roll(t, salt, attempt, 0x65) * MathF.Tau;
            float dist = min + Roll(t, salt, attempt, 0x66) * (max - min);
            int x = centre.X + (int)MathF.Round(MathF.Cos(angle) * dist), y = centre.Y + (int)MathF.Round(MathF.Sin(angle) * dist);
            if (x < 2 || y < 2 || x >= w.Width - 2 || y >= w.Depth - 2) continue;
            if (terrain.Kind[y * terrain.Width + x] == SurfaceKind.Land) continue;
            var p = new TilePos(x, y, w.GroundLevel(x, y) + 1);
            float depth = DepthOf(sim, p);
            if (!Movement.IsStandable(w, p) || depth < Balance.SwimDepthSmall) continue;
            var kind = PickAquatic(sim, p, depth, Roll(t, salt, attempt, 0x67));
            if (kind is null) continue;
            int n = kind.GroupMin + (int)(Roll(t, salt, attempt, 0x68) * (kind.GroupMax - kind.GroupMin + 1));
            var group = SpawnGroup(sim, kind, p, Math.Min(n, kind.GroupMax));
            if (group.Count > 0)
            {
                Log(sim, $"{(group.Count > 1 ? $"{group.Count} {kind.Plural}" : kind.A)} came into the {Biomes.Name(BiomeAt(sim, x, y))} at {x},{y} ({depth:0.#} deep), {(int)dist} tiles out");
                return group;
            }
        }
        return null;
    }

    /// <summary>Aquatic groups (leaders) within the round of a spot.</summary>
    private int AquaGroups(TilePos at)
    {
        int n = 0;
        foreach (var a in _animals)
            if (a.Leads && !a.Dead && !a.Gone && a.Kind.IsAquatic && Math.Max(Math.Abs(a.Position.X - at.X), Math.Abs(a.Position.Y - at.Y)) <= Balance.AnimalRound + 2) n++;
        return n;
    }
}
