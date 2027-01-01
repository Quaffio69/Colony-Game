using System.Collections.Generic;
using Colony.Core.Navigation;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// Personal space on screen: people and animals that would stand or walk through one another are drawn stepping apart.
/// The sim lets several share a cell (a lockstep sim can't afford a reservation for every step); each view adds where
/// its figures stand this frame (<see cref="Add"/>) and asks how far to step aside from the others it stood near last frame
/// (<see cref="Push"/>), eased so nobody jumps. The step is held to open ground (<see cref="Keep"/>): never into a wall or
/// over a drop, so in a corridor one cell wide they still squeeze past each other.
/// </summary>
public static class Crowd
{
    private struct Entry
    {
        public long Key;
        public Vector3 At;
        public float Radius;
    }

    private static Dictionary<long, List<Entry>> _cur = new(), _prev = new();
    private static readonly Stack<List<Entry>> Pool = new();
    private static ulong _frame = ulong.MaxValue;

    /// <summary>The furthest anyone is drawn from where the sim has them.</summary>
    public const float MaxStep = 0.42f;

    /// <summary>A new frame: what was added becomes what is asked about.</summary>
    private static void Roll()
    {
        ulong f = Engine.GetProcessFrames();
        if (f == _frame) return;
        _frame = f;
        foreach (var l in _prev.Values) { l.Clear(); Pool.Push(l); }
        _prev.Clear();
        (_prev, _cur) = (_cur, _prev);
    }

    private static long Cell(int x, int z, int y) => ((long)(x & 0xFFFFF)) | ((long)(z & 0xFFFFF) << 20) | ((long)(y & 0xFFFFF) << 40);

    /// <summary>Someone stands at <paramref name="at"/> (where the sim has them, before any step aside) this frame.</summary>
    public static void Add(long key, Vector3 at, float radius)
    {
        Roll();
        long c = Cell(Mathf.FloorToInt(at.X), Mathf.FloorToInt(at.Z), Mathf.FloorToInt(at.Y + 0.5f));
        if (!_cur.TryGetValue(c, out var list)) _cur[c] = list = Pool.Count > 0 ? Pool.Pop() : new List<Entry>();
        list.Add(new Entry { Key = key, At = at, Radius = radius });
    }

    /// <summary>How far to step aside (flat) from the others who stood near <paramref name="at"/> last frame: each gives half
    /// the overlap, two on one spot part in opposite directions.</summary>
    public static Vector3 Push(long key, Vector3 at, float radius)
    {
        Roll();
        var push = Vector3.Zero;
        if (_prev.Count == 0) return push;
        int cx = Mathf.FloorToInt(at.X), cz = Mathf.FloorToInt(at.Z), cy = Mathf.FloorToInt(at.Y + 0.5f);
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if (!_prev.TryGetValue(Cell(cx + dx, cz + dz, cy), out var list)) continue;
            foreach (var e in list)
            {
                if (e.Key == key || Mathf.Abs(e.At.Y - at.Y) > 0.6f) continue;
                float ox = at.X - e.At.X, oz = at.Z - e.At.Z, min = radius + e.Radius, len2 = ox * ox + oz * oz;
                if (len2 >= min * min) continue;
                float len = Mathf.Sqrt(len2);
                if (len < 1e-3f)
                {
                    // On one spot: a direction fixed for the pair, opposite for each.
                    long lo = System.Math.Min(key, e.Key), hi = System.Math.Max(key, e.Key);
                    float angle = Colony.Core.Procedural.Noise.Hash((int)lo, (int)hi, (int)(lo >> 32), 0x5EA7) * Mathf.Tau;
                    float sign = key < e.Key ? 1 : -1;
                    ox = Mathf.Cos(angle) * sign;
                    oz = Mathf.Sin(angle) * sign;
                    len = 1;
                    push += new Vector3(ox, 0, oz) * (min * 0.5f);
                    continue;
                }
                push += new Vector3(ox / len, 0, oz / len) * ((min - len) * 0.5f);
            }
        }
        float l = push.Length();
        return l > MaxStep ? push * (MaxStep / l) : push;
    }

    /// <summary>
    /// The step aside held to open ground: it may take the figure into a neighbouring cell only if that cell can be stood on
    /// at the same level with no wall between; otherwise it stops short of the cell's side.
    /// </summary>
    public static Vector3 Keep(VoxelWorld world, int level, Vector3 at, Vector3 step)
    {
        const float margin = 0.18f;
        int cx = Mathf.FloorToInt(at.X), cy = Mathf.FloorToInt(at.Z);
        var cell = new TilePos(cx, cy, level);
        var p = at + step;
        if (p.X < cx + margin && !Open(world, cell, -1, 0)) p.X = Mathf.Max(p.X, Mathf.Min(at.X, cx + margin));
        if (p.X > cx + 1 - margin && !Open(world, cell, 1, 0)) p.X = Mathf.Min(p.X, Mathf.Max(at.X, cx + 1 - margin));
        if (p.Z < cy + margin && !Open(world, cell, 0, -1)) p.Z = Mathf.Max(p.Z, Mathf.Min(at.Z, cy + margin));
        if (p.Z > cy + 1 - margin && !Open(world, cell, 0, 1)) p.Z = Mathf.Min(p.Z, Mathf.Max(at.Z, cy + 1 - margin));
        return new Vector3(p.X - at.X, 0, p.Z - at.Z);
    }

    private static bool Open(VoxelWorld world, TilePos cell, int dx, int dy)
    {
        var n = cell.Offset(dx, dy, 0);
        if (!world.InBounds(n) || !world.InBounds(cell)) return false;
        return Movement.IsStandable(world, n) && world.EdgeBetween(cell, n) == 0;
    }
}
