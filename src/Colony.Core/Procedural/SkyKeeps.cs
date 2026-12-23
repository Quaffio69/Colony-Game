using Colony.Core.Industry;
using Colony.Core.World;

namespace Colony.Core.Procedural;

/// <summary>
/// A ruined keep on a sky island (generator 12; docs/design/world.md, the bible's "Old keeps of the air"): a castle of the
/// vanished lords of the air, the stone-builders who held the clouds before the sky people came, long abandoned and fallen
/// into ruin. A curtain wall (breached, its parapet broken) with a gate and a tower at each corner (some fallen to stumps),
/// a two-storey keep inside (a corner sometimes caved in, its upper floor holed, a stair up to what is left), fallen
/// masonry in an overgrown courtyard. A pure function of the world's recipe, like the islands themselves: rebuilt with the
/// world, never saved. What lies in it (a few low relics: <see cref="RelicSpots"/>) is placed once, when the world is made.
/// <para>Laid out in its own frame: <c>u</c> across its front (0..<see cref="W"/>-1), <c>v</c> from its gate (0) to its
/// back wall (<see cref="D"/>-1); <see cref="Side"/> turns that frame onto the map (the gate faces south, east, north or
/// west).</para>
/// </summary>
public sealed class SkyKeep
{
    /// <summary>Levels above its floor its tallest stones reach (a tower's merlons).</summary>
    public const int Tallest = 9;
    /// <summary>Levelled ground kept round its towers.</summary>
    public const int Apron = 2;
    private const int TowerH = 8, KeepH = 8, CurtainH = 4, PierH = 7, UpperFloor = 5;

    public int Id { get; }
    /// <summary>The island it stands on (it never straddles two).</summary>
    public int Island { get; }
    /// <summary>The level of its ground (grass in the courtyard, flagstones in the keep); its walls stand from one above.</summary>
    public int Floor { get; }
    /// <summary>Its name in the tongue of its builders (the same for every race: theirs, not ours).</summary>
    public string Name { get; }
    /// <summary>Across its front and from its gate to its back wall (the curtain, tiles).</summary>
    public int W { get; }
    public int D { get; }
    /// <summary>Which way its gate faces: 0 south (low y), 1 east (high x), 2 north, 3 west.</summary>
    public int Side { get; }
    /// <summary>The curtain wall's corners on the map (inclusive).</summary>
    public int X0 { get; }
    public int Y0 { get; }
    public int X1 { get; }
    public int Y1 { get; }
    /// <summary>All it covers, its corner towers and levelled apron included (inclusive).</summary>
    public int BX0 => X0 - 2 - Apron;
    public int BY0 => Y0 - 2 - Apron;
    public int BX1 => X1 + 2 + Apron;
    public int BY1 => Y1 + 2 + Apron;
    /// <summary>The middle of its courtyard, on its floor's standing level.</summary>
    public TilePos Center => new((X0 + X1) / 2, (Y0 + Y1) / 2, Floor + 1);

    private readonly int _seed;
    private readonly bool[] _towerFallen = new bool[4];
    /// <summary>The keep's corner that has caved in (0..2: never the stair's), or -1.</summary>
    private readonly int _caved;

    internal SkyKeep(int id, int island, int x0, int y0, int w, int d, int side, int floor, int seed)
    {
        Id = id;
        Island = island;
        W = w;
        D = d;
        Side = side;
        X0 = x0;
        Y0 = y0;
        X1 = x0 + (side % 2 == 0 ? w : d) - 1;
        Y1 = y0 + (side % 2 == 0 ? d : w) - 1;
        Floor = floor;
        _seed = seed;
        for (int t = 0; t < 4; t++) _towerFallen[t] = Noise.Hash(id, t, 1, seed) < 0.4f;
        if (_towerFallen.All(f => !f)) _towerFallen[(int)(Noise.Hash(id, 0, 2, seed) * 3.99f)] = true; // one at least: it is a ruin
        _caved = Noise.Hash(id, 0, 3, seed) < 0.55f ? (int)(Noise.Hash(id, 0, 4, seed) * 2.99f) : -1;
        Name = MakeName(seed, id);
    }

    // ---- Words ------------------------------------------------------------------------------------------------------

    private static readonly string[] Starts = ["Ael", "Cor", "Hal", "Myr", "Ost", "Vael", "Eld", "Sor", "Tir", "Wyn", "Aur", "Cael", "Ith", "Mor", "Nes", "Ser"];
    private static readonly string[] Ends = ["mere", "gard", "hold", "spire", "crest", "wick", "fell", "mont", "aine", "ward", "helm", "dun"];

    private static string MakeName(int seed, int id) =>
        Starts[(int)(Noise.Hash(id, 1, 5, seed) * (Starts.Length - 1e-3f))] + Ends[(int)(Noise.Hash(id, 2, 5, seed) * (Ends.Length - 1e-3f))];

    /// <summary>What a race calls one (a skin: the thing is the same): the dwarves a sky keep, the aliens a precursor
    /// citadel (not theirs: older than their ship's fall), the kaijin a cloud castle.</summary>
    public static string Word(int race) => Catalog.Race(race).Id switch
    {
        "aliens" => "precursor citadel",
        "kaijin" => "cloud castle",
        _ => "sky keep",
    };

    /// <summary>"the ruined sky keep of Aelmere", in a race's words.</summary>
    public string Describe(int race) => $"the ruined {Word(race)} of {Name}";

    // ---- Its frame ----------------------------------------------------------------------------------------------------

    /// <summary>Whether a column is under it (towers and apron included).</summary>
    public bool Covers(int x, int y) => x >= BX0 && x <= BX1 && y >= BY0 && y <= BY1;

    private (int U, int V) Local(int x, int y) => Side switch
    {
        0 => (x - X0, y - Y0),
        1 => (y - Y0, X1 - x),
        2 => (X1 - x, Y1 - y),
        _ => (Y1 - y, x - X0),
    };

    private TilePos World(int u, int v, int h) => Side switch
    {
        0 => new TilePos(X0 + u, Y0 + v, Floor + h),
        1 => new TilePos(X1 - v, Y0 + u, Floor + h),
        2 => new TilePos(X1 - u, Y1 - v, Floor + h),
        _ => new TilePos(X0 + v, Y1 - u, Floor + h),
    };

    private int Gate => W / 2;
    private int KeepU => W / 2;
    private int KeepV => D - 7;

    private (int U, int V) Corner(int t) => (t % 2 == 0 ? 0 : W - 1, t < 2 ? 0 : D - 1);

    /// <summary>The cell of a corner tower's door (on its courtyard side).</summary>
    private (int U, int V) TowerDoor(int t)
    {
        var (cu, cv) = Corner(t);
        int su = cu == 0 ? 1 : -1, sv = cv == 0 ? 1 : -1;
        return (cu + 2 * su, cv + sv);
    }

    // ---- Its stones -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// What stands in a cell <paramref name="h"/> levels over its floor (0: the floor itself), or null to leave the island's
    /// own (grass and air). Walls are built stone (<see cref="TileType.Wall"/>: digs back out as stone), the keep's upper
    /// floor decks, its stair a stair.
    /// </summary>
    public TileType? Tile(int x, int y, int h)
    {
        if (!Covers(x, y) || h < 0 || h > Tallest) return null;
        var (u, v) = Local(x, y);
        int kdu = u - KeepU, kdv = v - KeepV, km = Math.Max(Math.Abs(kdu), Math.Abs(kdv));
        if (h == 0) return km <= 3 ? TileType.Stone : null; // the keep's flagstones; grass everywhere else
        for (int t = 0; t < 4; t++)
        {
            var (cu, cv) = Corner(t);
            int du = u - cu, dv = v - cv, m = Math.Max(Math.Abs(du), Math.Abs(dv));
            if (m <= 2) return TowerTile(t, du, dv, m, h, x, y, u, v);
        }
        if (km <= 4) return KeepTile(kdu, kdv, km, h, x, y);
        bool curtain = (u >= 0 && u < W && (v == 0 || v == D - 1)) || (v >= 0 && v < D && (u == 0 || u == W - 1));
        if (curtain)
        {
            if (v == 0 && Math.Abs(u - Gate) <= 1) return null; // the gate (its doors long gone)
            if (v == 0 && Math.Abs(u - Gate) == 2) return Stone(h, Ruined(PierH, x, y, breaches: false)); // the gate's piers
            return Stone(h, Ruined(CurtainH, x, y, breaches: true), full: CurtainH, x, y);
        }
        if (v == 1 && Math.Abs(u - Gate) == 2) return Stone(h, Ruined(PierH, x, y, breaches: false));
        // The courtyard: here and there a block of fallen masonry in the grass, never in the way of a door or the path.
        if (h <= 2 && u > 0 && u < W - 1 && v > 0 && v < D - 1 && Math.Abs(u - Gate) > 1 && !(Math.Abs(kdu) <= 1 && kdv >= -6))
        {
            for (int t = 0; t < 4; t++)
            {
                var (du, dv) = TowerDoor(t);
                if (Math.Abs(u - du) <= 1 && Math.Abs(v - dv) <= 1) return null;
            }
            float r = Noise.Hash(x, y, 7, _seed);
            if (r < (h == 1 ? 0.035f : 0.008f)) return TileType.Wall;
        }
        return null;
    }

    /// <summary>Solid up to <paramref name="height"/> levels; a whole wall (<paramref name="full"/>) keeps its merlons, every
    /// other cell one higher.</summary>
    private static TileType? Stone(int h, int height, int full = -1, int x = 0, int y = 0)
    {
        if (h <= height) return TileType.Wall;
        if (full > 0 && height == full && h == full + 1 && ((x + y) & 1) == 0) return TileType.Wall;
        return null;
    }

    /// <summary>How high a wall still stands in a column: broken down a level here and there, breached to its footing where
    /// the broad decay runs deep.</summary>
    private int Ruined(int full, int x, int y, bool breaches)
    {
        float decay = Noise.Value2D(x / 6f, y / 6f, _seed + 3);
        if (breaches && decay > 0.7f) return Noise.Hash(x, y, 4, _seed) < 0.5f ? 0 : 1;
        return full - (Noise.Hash(x, y, 5, _seed) < 0.3f ? 1 : 0) - (decay > 0.6f ? 2 : 0);
    }

    private TileType? TowerTile(int t, int du, int dv, int m, int h, int x, int y, int u, int v)
    {
        var door = TowerDoor(t);
        if (m == 2)
        {
            if (u == door.U && v == door.V && h <= 2) return null;
            if (_towerFallen[t]) return h <= 1 + (int)(Noise.Hash(x, y, 8, _seed) * 3.99f) ? TileType.Wall : null; // a stump
            if (h == 6 && (du == 0 || dv == 0)) return null; // arrow slits
            return Stone(h, Ruined(TowerH, x, y, breaches: false), TowerH, x, y);
        }
        // Inside: grass gone wild, and (standing) the floor of its upper room, holed.
        if (!_towerFallen[t] && h == UpperFloor && Noise.Hash(x, y, 9, _seed) > 0.3f) return TileType.Deck;
        return null;
    }

    private bool InCave(int du, int dv)
    {
        if (_caved < 0) return false;
        int su = _caved % 2 == 0 ? -1 : 1, sv = _caved < 2 ? -1 : 1; // (0: -,-; 1: +,-; 2: -,+); the stair's (+,+) stands
        return du * su >= 1 && dv * sv >= 1;
    }

    private TileType? KeepTile(int du, int dv, int m, int h, int x, int y)
    {
        bool caved = InCave(du, dv);
        if (m == 4)
        {
            if (du == 0 && dv == -4 && h <= 2) return null; // its door
            if (caved) return h <= 2 + (int)(Noise.Hash(x, y, 10, _seed) * 3.99f) ? TileType.Wall : null;
            if ((h == 6 || h == 7) && (Math.Abs(du) == 1 || Math.Abs(dv) == 1)) return null; // windows of the upper hall
            int height = Noise.Value2D(x / 4f, y / 4f, _seed + 11) > 0.72f ? KeepH - 2 : KeepH;
            return Stone(h, height, KeepH, x, y);
        }
        // The stair in its back corner, up to its upper floor.
        if (du == 3 && dv == 3) return h == 1 ? TileType.UpStair : h < UpperFloor ? TileType.UpDownStair : h == UpperFloor ? TileType.DownStair : null;
        if (h == UpperFloor && !caved && !Holed(du, dv, x, y)) return TileType.Deck;
        return null;
    }

    /// <summary>Whether the keep's upper floor has fallen through in a cell (never round the head of its stair).</summary>
    private bool Holed(int du, int dv, int x, int y) =>
        Math.Max(Math.Abs(du - 3), Math.Abs(dv - 3)) > 1 && Noise.Value2D(x / 2.5f, y / 2.5f, _seed + 12) > 0.6f;

    // ---- Floors, roofs, and where things lie ------------------------------------------------------------------------------

    /// <summary>Floor and roof coverings (world generation, after the tiles): flagstones on the keep's ground floor and its
    /// path from the gate (many cracked away), planks on its upper floors, a few patches of its slate roof still on.</summary>
    internal void LayCovers(VoxelWorld world)
    {
        for (int y = BY0; y <= BY1; y++)
        for (int x = BX0; x <= BX1; x++)
        {
            if (!world.InBounds(x, y, Floor + Tallest)) continue;
            var (u, v) = Local(x, y);
            int du = u - KeepU, dv = v - KeepV, km = Math.Max(Math.Abs(du), Math.Abs(dv));
            float r = Noise.Hash(x, y, 13, _seed);
            var ground = new TilePos(x, y, Floor + 1);
            if (km <= 3 && world.Get(ground) == TileType.Air && r < 0.7f) world.SetFloor(ground, 2);
            else if (Math.Abs(u - Gate) <= 1 && v >= 0 && v < KeepV - 4 && world.Get(ground) == TileType.Air && r < 0.5f) world.SetFloor(ground, 2);
            for (int h = 1; h <= Tallest; h++)
            {
                var p = new TilePos(x, y, Floor + h);
                if (world.Get(p) != TileType.Deck) continue;
                world.SetFloor(p, 1);
                if (km <= 3 && Noise.Value2D(x / 3f, y / 3f, _seed + 14) > 0.55f) world.SetRoof(p, 3);
            }
        }
    }

    /// <summary>
    /// Where its relics may lie, best first, each a standing cell reached from its gate: the keep's ground floor, the upper
    /// floor beside the head of its stair, the standing towers' rooms.
    /// </summary>
    public IReadOnlyList<TilePos> RelicSpots()
    {
        var spots = new List<TilePos>();
        for (int dv = -3; dv <= 3; dv++)
        for (int du = -3; du <= 3; du++)
            if (!(du == 3 && dv == 3) && !(du == 0 && dv == -3)) spots.Add(World(KeepU + du, KeepV + dv, 1));
        spots.Add(World(KeepU + 2, KeepV + 3, UpperFloor));
        spots.Add(World(KeepU + 3, KeepV + 2, UpperFloor));
        for (int t = 0; t < 4; t++)
            if (!_towerFallen[t])
            {
                var (cu, cv) = Corner(t);
                spots.Add(World(cu, cv, 1));
            }
        return spots;
    }

    /// <summary>A standing cell just inside its gate (for tests and the camera).</summary>
    public TilePos GateCell => World(Gate, 1, 1);
}

public sealed partial class SkyIslands
{
    /// <summary>The share of islands (those with a vine down, big enough) that bear a ruined keep.</summary>
    public const float KeepShare = 0.1f;

    private readonly List<SkyKeep> _keeps = new();
    private readonly HashSet<int> _vineClumps = new();

    /// <summary>The ruined keeps standing on the islands (generator 12).</summary>
    public IReadOnlyList<SkyKeep> Keeps => _keeps;

    /// <summary>The keep over a column, or null.</summary>
    public SkyKeep? KeepOver(int x, int y)
    {
        foreach (var k in _keeps)
            if (k.Covers(x, y)) return k;
        return null;
    }

    /// <summary>Tiles round a keep over which its levelled ground eases back into the island's own (ragged by noise).</summary>
    private const int Feather = 7;

    /// <summary>The keep whose ground a column is levelled by: <paramref name="ease"/> 0 on it (wholly its floor), rising to 1
    /// over <see cref="Feather"/> ragged tiles round it (the island's own top).</summary>
    private SkyKeep? KeepNear(int x, int y, out float ease)
    {
        ease = 1;
        foreach (var k in _keeps)
        {
            int d = Math.Max(Math.Max(k.BX0 - x, x - k.BX1), Math.Max(k.BY0 - y, y - k.BY1));
            if (d > Feather) continue;
            if (d <= 0) { ease = 0; return k; }
            ease = Math.Clamp((d - 4f * Noise.Value2D(x / 5f, y / 5f, _seed + 0x4ef)) / (Feather - 3f), 0f, 1f);
            return k;
        }
        return null;
    }

    /// <summary>The keep on an island, or null.</summary>
    public SkyKeep? KeepOn(int island)
    {
        foreach (var k in _keeps)
            if (k.Island == island) return k;
        return null;
    }

    /// <summary>Whether a column lies within <paramref name="margin"/> tiles of a keep (a sky people keeps clear of them).</summary>
    public bool NearKeep(int x, int y, int margin)
    {
        foreach (var k in _keeps)
            if (x >= k.BX0 - margin && x <= k.BX1 + margin && y >= k.BY0 - margin && y <= k.BY1 + margin) return true;
        return false;
    }

    /// <summary>
    /// A few islands bear a keep: an island whose clump has a vine down to the land (so it can be reached) is rolled
    /// against <see cref="KeepShare"/>; then a spot is sought near its middle where the keep fits wholly on the island's
    /// grass, clear of its cloudy rim and with the ground nearly level.
    /// </summary>
    private void PlaceKeeps()
    {
        for (int k = 0; k < Count; k++)
        {
            if (!_exists[k] || !_vineClumps.Contains(_clump[k]) || Noise.Hash(k, 0, 70, _seed) >= KeepShare) continue;
            int w = 19 + 2 * (int)(Noise.Hash(k, 1, 70, _seed) * 2.99f);
            int d = 21 + 2 * (int)(Noise.Hash(k, 2, 70, _seed) * 2.99f);
            int side = (int)(Noise.Hash(k, 3, 70, _seed) * 3.99f);
            int spanX = side % 2 == 0 ? w : d, spanY = side % 2 == 0 ? d : w;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                float reach = attempt == 0 ? 0 : 0.35f * _r[k];
                int cx = (int)(_cx[k] + reach * (Noise.Hash(k, attempt, 71, _seed) * 2 - 1));
                int cy = (int)(_cy[k] + reach * (Noise.Hash(k, attempt, 72, _seed) * 2 - 1));
                int x0 = cx - spanX / 2, y0 = cy - spanY / 2;
                if (Fits(k, x0, y0, spanX, spanY) is not { } floor) continue;
                _keeps.Add(new SkyKeep(_keeps.Count, k, x0, y0, w, d, side, floor, _seed + 0x4ee));
                break;
            }
        }
        if (_keeps.Count > 0) Array.Clear(_pages); // pages worked out before (the vines') lack the keeps' levelled ground
    }

    /// <summary>The floor a keep would stand on with its curtain's corner at (x0, y0), or null where it doesn't fit: every
    /// column of it and a margin round it (its eased ground and a little more) this island's grass (not its rim, not pierced), the ground within three levels.</summary>
    private int? Fits(int island, int x0, int y0, int spanX, int spanY)
    {
        const int margin = 2 + SkyKeep.Apron + Feather + 2;
        int lo = int.MaxValue, hi = int.MinValue;
        long sum = 0;
        int n = 0;
        foreach (var other in _keeps)
            if (x0 - margin <= other.BX1 + 16 && x0 + spanX + margin >= other.BX0 - 16 && y0 - margin <= other.BY1 + 16 && y0 + spanY + margin >= other.BY0 - 16) return null;
        for (int y = y0 - margin; y < y0 + spanY + margin; y++)
        for (int x = x0 - margin; x < x0 + spanX + margin; x++)
        {
            if (!Column(x, y, out int top, out _, out int owner, out bool cloud) || cloud || owner != island) return null;
            lo = Math.Min(lo, top);
            hi = Math.Max(hi, top);
            if (hi - lo > 3) return null;
            sum += top;
            n++;
        }
        return (int)MathF.Round((float)sum / n);
    }

    /// <summary>Lays the keeps' floors and roofs (world generation, after every column is filled; see <see cref="SkyKeep.LayCovers"/>).</summary>
    internal void LayKeepCovers(VoxelWorld world)
    {
        foreach (var k in _keeps) k.LayCovers(world);
    }
}
