using Colony.Core.World;

namespace Colony.Core.Civs;

/// <summary>What a column of a building's plan holds: storeys more (or fewer) than its body, open to the sky (a court),
/// built in the site's accent (a tower, a spire, a gatehouse).</summary>
public readonly record struct PlanCell(sbyte Lift, bool Open, bool Accent);

/// <summary>The forms a people's great buildings take (<see cref="BuildingPlan.For"/>).</summary>
public enum PlanForm : byte { Block, Cathedral, Cloister, LongHall, Keep, Rotunda, Wings, Disc, Pagoda }

/// <summary>
/// A building's plan: its footprint as columns round a centre, each with its storeys and its look (<see cref="PlanCell"/>),
/// in its own frame: <c>u</c> runs toward its front (the door), <c>v</c> across it. Every plan is mirror-symmetric
/// across its long axis (<c>v</c> to <c>-v</c>). Built by rules from the kind of building and its size, never drawn by
/// hand, and turned to face its street (<see cref="Facing"/>). Pure: no world, no state.
/// <para>
/// The forms (the user's call, December 2026: "cathedrals, courtyards, symmetry ... of varying sizes and complexity"):
/// a temple grows into a cross-planned cathedral (nave, transept, apse, a pair of towers at its front and a spire over
/// the crossing); a garden and a guildhall into cloisters round an open court (pavilions at the corners, a gatehouse);
/// a mead hall into a long hall (lower aisles down its sides, a porch); a war hall into a keep (towers at its corners,
/// a gate tower, a bailey); a gallery into a rotunda (an octagon, its ambulatory lower than the drum, a spire); a
/// library into an H of two wings and a centre range. At size 1 each is a plain block.
/// </para>
/// </summary>
public sealed class BuildingPlan
{
    /// <summary>How far a plan may reach from its centre (its grid is twice this and one across).</summary>
    public const int Reach = 9;
    private const int N = 2 * Reach + 1;
    private readonly PlanCell[] _cells = new PlanCell[N * N];
    private readonly bool[] _in = new bool[N * N];

    public PlanForm Form { get; private init; }
    /// <summary>Columns it covers.</summary>
    public int Count { get; private set; }
    /// <summary>Its bounds in its own frame.</summary>
    public int U0 { get; private set; } = int.MaxValue;
    public int U1 { get; private set; } = int.MinValue;
    public int V0 { get; private set; } = int.MaxValue;
    public int V1 { get; private set; } = int.MinValue;
    /// <summary>The way its front faces: 0 +x, 1 +y, 2 -x, 3 -y.</summary>
    public int Facing { get; init; }

    private BuildingPlan(PlanForm form, int facing) { Form = form; Facing = facing; }

    private static int Index(int u, int v) => (v + Reach) * N + u + Reach;

    /// <summary>Whether a column (in its own frame) is in the plan.</summary>
    public bool Has(int u, int v) => Math.Abs(u) <= Reach && Math.Abs(v) <= Reach && _in[Index(u, v)];
    public PlanCell At(int u, int v) => Has(u, v) ? _cells[Index(u, v)] : default;

    /// <summary>A column of the world (as an offset from the plan's centre) in the plan's frame.</summary>
    public (int U, int V) Local(int dx, int dy) => Facing switch
    {
        0 => (dx, dy),
        1 => (dy, -dx),
        2 => (-dx, -dy),
        _ => (-dy, dx),
    };

    /// <summary>A column of the plan as an offset in the world.</summary>
    public (int X, int Y) World(int u, int v) => Facing switch
    {
        0 => (u, v),
        1 => (-v, u),
        2 => (-u, -v),
        _ => (v, -u),
    };

    /// <summary>Whether a world offset from its centre is in the plan, and what it holds.</summary>
    public bool Covers(int dx, int dy, out PlanCell cell)
    {
        var (u, v) = Local(dx, dy);
        cell = At(u, v);
        return Has(u, v);
    }

    /// <summary>Its columns as world offsets from its centre, in (y, x) order.</summary>
    public List<(int X, int Y, PlanCell Cell)> Offsets()
    {
        var list = new List<(int, int, PlanCell)>(Count);
        for (int v = -Reach; v <= Reach; v++)
        for (int u = -Reach; u <= Reach; u++)
            if (_in[Index(u, v)])
            {
                var (x, y) = World(u, v);
                list.Add((x, y, _cells[Index(u, v)]));
            }
        list.Sort((a, b) => a.Item2 != b.Item2 ? a.Item2.CompareTo(b.Item2) : a.Item1.CompareTo(b.Item1));
        return list;
    }

    /// <summary>The farthest it reaches from its centre along x and y, each way (world offsets).</summary>
    public (int X0, int Y0, int X1, int Y1) Bounds()
    {
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
        foreach (var (u, v) in new[] { (U0, V0), (U0, V1), (U1, V0), (U1, V1) })
        {
            var (x, y) = World(u, v);
            x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
        }
        return (x0, y0, x1, y1);
    }

    /// <summary>Lays a box of columns (both halves of it, mirrored across the long axis). A later box over an earlier one
    /// sets what its columns hold; <paramref name="onlyOver"/>: only over columns already laid (a tower in a body).</summary>
    private void Box(int u0, int v0, int u1, int v1, int lift = 0, bool open = false, bool accent = false, bool onlyOver = false)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            int a = pass == 0 ? v0 : -v1, b = pass == 0 ? v1 : -v0;
            for (int v = a; v <= b; v++)
            for (int u = u0; u <= u1; u++)
            {
                if (Math.Abs(u) > Reach || Math.Abs(v) > Reach) continue;
                int i = Index(u, v);
                if (onlyOver && !_in[i]) continue;
                if (!_in[i])
                {
                    _in[i] = true;
                    Count++;
                    U0 = Math.Min(U0, u); U1 = Math.Max(U1, u); V0 = Math.Min(V0, v); V1 = Math.Max(V1, v);
                }
                _cells[i] = new PlanCell((sbyte)lift, open, accent);
            }
        }
    }

    /// <summary>Takes columns out (both halves).</summary>
    private void Cut(Func<int, int, bool> cut)
    {
        for (int v = -Reach; v <= Reach; v++)
        for (int u = -Reach; u <= Reach; u++)
        {
            int i = Index(u, v);
            if (_in[i] && cut(u, v)) { _in[i] = false; Count--; }
        }
        U0 = V0 = int.MaxValue; U1 = V1 = int.MinValue;
        for (int v = -Reach; v <= Reach; v++)
        for (int u = -Reach; u <= Reach; u++)
            if (_in[Index(u, v)]) { U0 = Math.Min(U0, u); U1 = Math.Max(U1, u); V0 = Math.Min(V0, v); V1 = Math.Max(V1, v); }
    }

    /// <summary>The cells a building of a size must cover: enough floor for the rank it is grown for.</summary>
    public static int Need(int size) => size <= 1 ? 0 : Balance.MonumentCells[Math.Min(size - 1, Balance.MonumentCells.Length - 1)];

    /// <summary>The form a kind of cultural site takes in a people's style: the sky people build every one round (a disc), the
    /// reef people stepped pagodas (a garden a cloister round its court), the halls by kind.</summary>
    public static PlanForm FormOf(string kind, CivStyle style = CivStyle.Halls) => style switch
    {
        CivStyle.Sky => PlanForm.Disc,
        CivStyle.Reef => kind == "garden" ? PlanForm.Cloister : PlanForm.Pagoda,
        _ => FormOf(kind),
    };

    /// <summary>The form a kind of cultural site takes in halls.</summary>
    public static PlanForm FormOf(string kind) => kind switch
    {
        "temple" => PlanForm.Cathedral,
        "garden" or "guildhall" => PlanForm.Cloister,
        "meadhall" => PlanForm.LongHall,
        "warhall" => PlanForm.Keep,
        "monument" => PlanForm.Rotunda,
        "library" => PlanForm.Wings,
        _ => PlanForm.Block,
    };

    /// <summary>
    /// The plan of a cultural site of a kind at a size (1-5: the rank it is grown for), facing <paramref name="facing"/>,
    /// no wider than <paramref name="limit"/> from its centre either way: its kind's form, grown until it covers the floor
    /// that rank asks (<see cref="Need"/>); a plain block where the form won't fit. <paramref name="tall"/> (0..1, the
    /// people's leaning to height) lifts its towers; <paramref name="variant"/> (0..1, rolled per site) picks between
    /// a form's ways (one tower or two, pavilions or none).
    /// </summary>
    public static BuildingPlan For(string kind, int size, int facing, int limit, float tall = 0f, float variant = 0f, CivStyle style = CivStyle.Halls)
    {
        size = Math.Clamp(size, 1, 5);
        int need = Need(size);
        var form = size <= 1 && style == CivStyle.Halls ? PlanForm.Block : FormOf(kind, style);
        if (form != PlanForm.Block)
            for (int grow = 0; grow < 8; grow++)
            {
                var plan = Make(form, size, grow, facing, tall, variant, kind);
                if (plan.U1 - plan.U0 > 2 * limit || plan.V1 - plan.V0 > 2 * limit || !Within(plan, limit)) break;
                if (plan.Count >= need) return plan;
            }
        // A plain block: the smallest square with the floor (5 across at least).
        int h = 2;
        while ((2 * h + 1) * (2 * h + 1) < need) h++;
        h = Math.Min(h, Math.Max(2, limit));
        var block = new BuildingPlan(PlanForm.Block, facing);
        block.Box(-h, 0, h, h);
        return block;
    }

    private static bool Within(BuildingPlan p, int limit) => Math.Max(Math.Max(-p.U0, p.U1), Math.Max(-p.V0, p.V1)) <= limit;

    private static BuildingPlan Make(PlanForm form, int s, int g, int facing, float tall, float variant, string kind)
    {
        var p = new BuildingPlan(form, facing);
        int h = s + 1; // half-width of the body: 7 across at size 2, 13 at 5
        int up = tall > 0.6f ? 1 : 0; // a tall people's towers rise a storey more
        switch (form)
        {
            case PlanForm.Cathedral:
            {
                // Nave along u (its front the door), a transept across it toward the back, an apse behind; towers flank the
                // front (one over the door on a narrow one), and a spire over the crossing once it is great.
                h += g / 2;
                int a = Math.Max(1, (h + 2) / 2 + (g + 1) / 2); // the nave's half-width
                if (a >= h) a = h - 1;
                int tw = s >= 4 ? 3 : 2, uc = -(h / 3), t0 = uc - tw / 2, t1 = t0 + tw - 1;
                p.Box(-h + 1, 0, h, a);                       // nave
                p.Box(t0, 0, t1, h);                          // transept
                p.Box(-h, 0, -h, a - 1);                      // apse
                if (s >= 3 && variant >= 0.3f)
                {
                    int span = h - a >= 2 ? 2 : 1;             // twin towers on the front corners
                    p.Box(h - 1, a - 1 + (span == 2 ? 1 : 0), h, a + (span == 2 ? 1 : 0), lift: 1 + s / 4 + up, accent: true);
                }
                else p.Box(h - 1, 0, h, 0, lift: 1 + s / 4 + up, accent: true); // a single tower over the door
                if (s >= 4) p.Box(t0, 0, t1, 1, lift: s - 3 + up, accent: true, onlyOver: true); // the crossing's spire
                if (s >= 3)
                {
                    // Lower aisles down the nave's sides, either side of the transept.
                    p.Box(-h + 1, a, t0 - 1, a, lift: -1, onlyOver: true);
                    p.Box(t1 + 1, a, h - 2, a, lift: -1, onlyOver: true);
                }
                break;
            }
            case PlanForm.Cloister:
            {
                // Ranges round an open court; a gatehouse over the way in; corner pavilions (a garden) or a tall back
                // range (a guildhall).
                h += g;
                int w = s <= 3 ? 2 : 3;
                p.Box(-h, 0, h, h);
                p.Box(-h + w, 0, h - w, h - w, open: true);
                p.Box(h - w + 1, 0, h, 1, lift: 1 + up / 2, accent: true); // the gatehouse
                bool pavilions = kind == "garden" ? variant >= 0.25f : variant >= 0.7f;
                if (s >= 3 && pavilions) p.Box(-h, h - w + 1, -h + w - 1, h, lift: 1, accent: true);
                if (s >= 3 && pavilions) p.Box(h - w + 1, h - w + 1, h, h, lift: 1, accent: true);
                if (s >= 4 && !pavilions) p.Box(-h, 0, -h + w - 1, h, lift: 1, onlyOver: true); // the great hall at the back
                break;
            }
            case PlanForm.LongHall:
            {
                // A long hall: twice as long as it is wide, lower aisles along its sides, a porch at the front; towers at
                // its back corners when great.
                int len = h + 1 + g / 2, a = h - 1 + (g + 1) / 2;
                if (len > h + 2) len = h + 2;
                p.Box(-len, 0, len - 1, a);
                if (s >= 3) p.Box(-len, a, len - 1, a, lift: -1, onlyOver: true);
                p.Box(len, 0, len, Math.Min(1, a - 1), lift: -1, accent: true); // the porch
                if (s >= 4) p.Box(-len, a - 1, -len + 1, a, lift: 1 + up, accent: true);
                break;
            }
            case PlanForm.Keep:
            {
                // A square keep with a tower on each corner (standing out past its walls), a gate tower; a bailey (an
                // open court) inside it once great.
                int b = h - 1 + g;
                p.Box(-b, 0, b, b);
                if (s >= 4) p.Box(-b + 3, 0, b - 3, b - 3, open: true);
                p.Box(b - 1, -1, b, 1, lift: 1 + up, accent: true); // the gate tower (mirrored: three across)
                foreach (int cu in new[] { -b, b }) p.Box(cu - 1, b - 1, cu + 1, b + 1, lift: 2 + s / 5 + up, accent: true);
                break;
            }
            case PlanForm.Rotunda:
            {
                // An octagon: its ambulatory lower than its drum, a spire at the middle.
                h += g;
                int cut = h + h / 2;
                p.Box(-h, 0, h, h);
                p.Cut((u, v) => Math.Abs(u) + Math.Abs(v) > cut);
                if (s >= 3) p.Box(-h, 0, h, h, lift: -1, onlyOver: true);                  // the ambulatory...
                if (s >= 3) p.Box(-h + 2, 0, h - 2, h - 2, onlyOver: true);              // ...round the drum
                p.Box(-1, 0, 1, 1, lift: s >= 5 ? 3 + up : s >= 3 ? 2 + up : 1, accent: true, onlyOver: true); // the spire
                break;
            }
            case PlanForm.Wings:
            {
                // An H: two wings along u, a centre range between; pavilions at the wings' ends when great.
                h += g / 3;
                int w = s <= 3 ? 2 : 3, c = 1 + g % 3 + (s >= 4 ? 1 : 0);
                if (c > h - 2) c = h - 2;
                p.Box(-h, h - w + 1, h, h);
                p.Box(-c, 0, c, h - w);
                if (s >= 3) p.Box(h - 1, h - w + 1, h, h, lift: 1 + up, accent: true);
                if (s >= 3) p.Box(-h, h - w + 1, -h + 1, h, lift: 1 + up, accent: true);
                if (s >= 4) p.Box(-1, 0, 1, 1, lift: 1, onlyOver: true); // a lantern over the centre
                break;
            }
            case PlanForm.Disc:
            {
                // Round (the sky people): a drum at the middle (a spire over a temple or monument), a lower rim round it from
                // rank III, and round a garden or guildhall an open ring between the two: a court like a crop circle.
                int r = h + g;
                p.Box(-r, 0, r, r);
                p.Cut((u, v) => u * u + v * v > r * r + r);
                int core = Math.Max(1, r / 3), drum = core * core + core;
                bool spire = kind is "temple" or "monument";
                bool ring = (kind is "garden" or "guildhall") && s >= 2 && r >= 4;
                int rimFrom = (r - 1) * (r - 1) - 1;
                p.Each((u, v, c) =>
                {
                    int d2 = u * u + v * v;
                    if (d2 <= drum) return new PlanCell((sbyte)(spire ? Math.Min(MaxDrum, 1 + s / 2 + up) : 1), false, true);
                    if (ring && d2 <= (core + 2) * (core + 2) + core + 2) return new PlanCell(0, true, false);
                    if (s >= 3 && d2 > rimFrom) return new PlanCell(-1, false, false);
                    return c;
                });
                break;
            }
            case PlanForm.Pagoda:
            {
                // Stepped tiers (the reef people): every second ring in from the edge rises a storey, the eaves of each
                // tier over the one below; a lower veranda round it from rank III; posts in the accent at its corners,
                // and over a temple or monument a spire at the top.
                int b = h - 1 + g;
                p.Box(-b, 0, b, b);
                bool spire = kind is "temple" or "monument";
                p.Each((u, v, c) =>
                {
                    int t = Math.Max(Math.Abs(u), Math.Abs(v)); // the ring it lies in
                    int lift = Math.Min(MaxDrum, (b - t) / 2) - (s >= 3 && t == b ? 1 : 0);
                    bool corner = Math.Abs(u) == b && Math.Abs(v) == b;
                    if (spire && t <= 0 && s >= 3) lift = Math.Min(MaxDrum, lift + 1);
                    return new PlanCell((sbyte)lift, false, corner || (spire && t <= 0));
                });
                break;
            }
            default:
                p.Box(-h, 0, h, h);
                break;
        }
        return p;
    }

    /// <summary>The most a drum or tier rises over the body (within <see cref="CivRules.MaxLift"/>).</summary>
    private const int MaxDrum = 4;

    /// <summary>Sets what each column of the plan holds from where it lies and what it held (radial and tiered forms:
    /// symmetric by construction).</summary>
    private void Each(Func<int, int, PlanCell, PlanCell> f)
    {
        for (int v = -Reach; v <= Reach; v++)
        for (int u = -Reach; u <= Reach; u++)
        {
            int i = Index(u, v);
            if (_in[i]) _cells[i] = f(u, v, _cells[i]);
        }
    }

    /// <summary>The way a building faces to look toward a point (offset from its centre): the axis it is furthest along.</summary>
    public static int FacingToward(int dx, int dy) =>
        Math.Abs(dx) >= Math.Abs(dy) ? (dx >= 0 ? 0 : 2) : (dy >= 0 ? 1 : 3);

    public override string ToString() => $"{Form} {Count} cells u{U0}..{U1} v{V0}..{V1}";

    /// <summary>A text picture of the plan (tests and dev logs): '#' body, 'o' open court, 'T' accent, digits for lift.</summary>
    public string Picture()
    {
        var sb = new System.Text.StringBuilder();
        for (int v = V1; v >= V0; v--)
        {
            for (int u = U0; u <= U1; u++)
            {
                if (!Has(u, v)) { sb.Append('.'); continue; }
                var c = At(u, v);
                sb.Append(c.Open ? 'o' : c.Accent ? 'T' : c.Lift > 0 ? (char)('0' + c.Lift) : c.Lift < 0 ? '-' : '#');
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }
}
