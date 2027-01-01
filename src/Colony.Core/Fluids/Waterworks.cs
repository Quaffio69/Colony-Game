using Colony.Core.World;

namespace Colony.Core.Fluids;

/// <summary>A built water wheel: power from the water flowing out of its cell, for the colony that built it.</summary>
public sealed class WaterWheel
{
    public required TilePos Cell { get; init; }
    public int Facing { get; init; }
    public int Faction { get; init; }
    /// <summary>Power made during the last water step.</summary>
    public float Power { get; internal set; }
}

/// <summary>
/// A built pump. A body of a <see cref="Stack"/> (every pump built now): the bottom body, its head, stands on the bank a level
/// above the water and dips an intake elbow into the cell ahead (<see cref="Facing"/>) and a level down; a body stands on
/// it for each further level; an outlet elbow behind the top body pours out there (or into a pipe beside it). Each body
/// lifts a level and draws a pump's power. An old pump (not a stack) lifts from its own cell to the cell ahead, a level up.
/// </summary>
public sealed class Pump
{
    public required TilePos Cell { get; init; }
    public int Facing { get; init; }
    public int Faction { get; init; }
    /// <summary>A body of a stack (see the class).</summary>
    public bool Stack { get; internal set; }
    /// <summary>A stack's head: how many bodies rise from it (it included); 0 for a body above the head; 1 for an old pump.</summary>
    public int Bodies { get; internal set; } = 1;
    /// <summary>Where it draws water from: the cell ahead and a level down (a stack), its own cell (an old pump).</summary>
    public TilePos Intake => Stack ? Cell.Offset(Waterworks.Dx(Facing), Waterworks.Dy(Facing), -1) : Cell;
    /// <summary>Where the water comes out (with no pipe): behind the top body, at its level (a stack); the cell ahead and a
    /// level up (an old pump).</summary>
    public TilePos Outlet => Stack ? Cell.Offset(-Waterworks.Dx(Facing), -Waterworks.Dy(Facing), Math.Max(1, Bodies) - 1) : Cell.Offset(Waterworks.Dx(Facing), Waterworks.Dy(Facing), 1);
    /// <summary>Water moved during the last water step.</summary>

    public int Pumped { get; internal set; }
    /// <summary>Stopped (from a console or Inspect): it draws no power and moves no water.</summary>
    public bool Off { get; internal set; }
}

/// <summary>
/// A built boiler: steam power for the colony that built it. A coal boiler burns charcoal haulers bring it (<see cref="Fuel"/>),
/// fired only while the colony wants more power than its wheels and magma boilers make; a magma boiler stands over the deep
/// heat near the bedrock and makes its power always, burning nothing.
/// </summary>
public sealed class Boiler
{
    public required TilePos Cell { get; init; }
    public int Facing { get; init; }
    public int Faction { get; init; }
    public bool Magma { get; init; }
    /// <summary>Water steps of burning left in its firebox (a charcoal is <see cref="Balance.BoilerStepsPerCharcoal"/>).</summary>
    public int Fuel { get; internal set; }
    /// <summary>Charcoal on its way to it (not saved: carriers start afresh on a load).</summary>
    public int Incoming { get; internal set; }
    /// <summary>Power made during the last water step.</summary>
    public float Power { get; internal set; }
    /// <summary>Charcoal it would take now (to a full firebox, less what is on its way).</summary>
    public int Wants => Magma ? 0 : Math.Max(0, Balance.BoilerFuelMax - (Fuel + Balance.BoilerStepsPerCharcoal - 1) / Balance.BoilerStepsPerCharcoal - Incoming);
}

/// <summary>
/// Water wheels, pumps, boilers, pipes and the power between them. A wheel makes power in proportion to the water flowing out
/// of its cell each step (so a wheel in a fast river or under a dam's spillway makes far more than one in a
/// pond), capped per wheel; a magma boiler makes its power always, a coal boiler while it has charcoal and the colony wants
/// more than the rest make. Power is one pool per colony: its wheels and boilers feed its pumps and conveyor belts, which all
/// run at the share of their demand the power covers. A pump with a pipe beside it sends what it lifts along the pipe to the
/// pipe's far end instead of the cell ahead. (Axles and separate networks are the natural next step.)
/// </summary>
public sealed class Waterworks
{
    /// <summary>Water flow (per water step) that makes one unit of power.</summary>
    public const int FlowPerPower = 20;
    public const float MaxWheelPower = 20f;
    public const float PumpPower = 5f;
    /// <summary>Water a fully powered pump moves per water step.</summary>
    public const int PumpRate = 150;

    private readonly List<WaterWheel> _wheels = new();
    private readonly List<Pump> _pumps = new();
    private readonly List<Boiler> _boilers = new();
    private readonly Dictionary<TilePos, int> _pipes = new(); // cell -> faction
    private readonly List<TilePos> _pipeOrder = new(); // in the order built (saved, hashed)
    private readonly Dictionary<TilePos, object> _byCell = new();
    private float[] _generated = [], _demand = [], _supply = [];

    public IReadOnlyList<WaterWheel> Wheels => _wheels;
    public IReadOnlyList<Pump> Pumps => _pumps;
    public IReadOnlyList<Boiler> Boilers => _boilers;
    public IReadOnlyList<TilePos> Pipes => _pipeOrder;
    public bool IsPipe(TilePos p) => _pipes.ContainsKey(p);
    public int Version { get; private set; }
    /// <summary>Power made, wanted, and the share covered, over every colony (see <see cref="GeneratedOf"/> for one).</summary>
    public float Generated { get; private set; }
    public float Demand { get; private set; }
    public float Supply { get; private set; }

    /// <summary>Power a colony's wheels made in the last water step.</summary>
    public float GeneratedOf(int faction) => faction >= 0 && faction < _generated.Length ? _generated[faction] : 0;
    /// <summary>Power a colony's pumps and belts want.</summary>
    public float DemandOf(int faction) => faction >= 0 && faction < _demand.Length ? _demand[faction] : 0;
    /// <summary>Share (0..1) of a colony's demand its wheels cover.</summary>
    public float SupplyOf(int faction) => faction >= 0 && faction < _supply.Length ? _supply[faction] : 0;

    /// <summary>What else draws on a colony's power (its conveyor belts; set by <see cref="ColonySim"/>).</summary>
    public Func<int, float>? OtherDemand { get; set; }

    public bool Occupied(TilePos p) => _byCell.ContainsKey(p);
    public object? At(TilePos p) => _byCell.GetValueOrDefault(p);

    public static int Dx(int facing) => facing switch { 0 => 1, 2 => -1, _ => 0 };
    public static int Dy(int facing) => facing switch { 1 => 1, 3 => -1, _ => 0 };

    public WaterWheel AddWheel(Water water, TilePos cell, int facing, int faction = 0)
    {
        var w = new WaterWheel { Cell = cell, Facing = facing, Faction = faction };
        _wheels.Add(w);
        _byCell[cell] = w;
        Version++;
        return w;
    }

    public Pump AddPump(TilePos cell, int facing, int faction = 0, bool stack = false)
    {
        var p = new Pump { Cell = cell, Facing = facing, Faction = faction, Stack = stack };
        _pumps.Add(p);
        _byCell[cell] = p;
        Version++;
        return p;
    }

    /// <summary>Starts or stops the pump in a cell (true if there is one).</summary>
    internal bool SetOn(TilePos cell, bool on)
    {
        if (HeadOf(cell) is not { } p) return false;
        if (p.Off == !on) return true;
        p.Off = !on;
        Version++;
        return true;
    }

    public Boiler AddBoiler(TilePos cell, int facing, bool magma, int faction = 0)
    {
        var b = new Boiler { Cell = cell, Facing = facing, Magma = magma, Faction = faction };
        _boilers.Add(b);
        _byCell[cell] = b;
        Version++;
        return b;
    }

    /// <summary>A length of pipe (what <see cref="At"/> gives for its cell: the boxed faction).</summary>
    public sealed record PipeCell(TilePos Cell, int Faction);

    public void AddPipe(TilePos cell, int faction = 0)
    {
        if (_byCell.ContainsKey(cell)) return;
        _pipes[cell] = faction;
        _pipeOrder.Add(cell);
        _byCell[cell] = new PipeCell(cell, faction);
        Version++;
    }

    /// <summary>Removes whatever stands in the cell. Returns what it was (or null).</summary>
    public object? Remove(TilePos cell)
    {
        if (!_byCell.Remove(cell, out var thing)) return null;
        if (thing is WaterWheel w) _wheels.Remove(w);
        if (thing is Pump p) _pumps.Remove(p);
        if (thing is Boiler b) _boilers.Remove(b);
        if (thing is PipeCell) { _pipes.Remove(cell); _pipeOrder.Remove(cell); }
        Version++;
        return thing;
    }

    /// <summary>A charcoal delivered to a boiler: more burning in its firebox. False if there is no coal boiler there.</summary>
    internal bool Fuel(TilePos cell, int charcoal)
    {
        if (At(cell) is not Boiler { Magma: false } b) return false;
        b.Fuel += charcoal * Balance.BoilerStepsPerCharcoal;
        return true;
    }

    internal void Expect(TilePos cell, int charcoal)
    {
        if (At(cell) is Boiler b) b.Incoming = Math.Max(0, b.Incoming + charcoal);
    }

    /// <summary>Whether a cell is over the deep heat a magma boiler needs: within <see cref="Balance.MagmaReach"/> levels of the bedrock.</summary>
    public static bool DeepHeat(VoxelWorld world, TilePos cell) =>
        world.Geology is { } g && cell.Z - g.BedrockTop(cell.X, cell.Y) <= Balance.MagmaReach;

    // ---- Stacks --------------------------------------------------------------------------------------------

    private int _stackedAt = -1;

    /// <summary>Counts each stack's bodies up from its head (when anything changed): a body with a body of its stack below it
    /// is not a head.</summary>
    private void Restack()
    {
        if (_stackedAt == Version) return;
        _stackedAt = Version;
        foreach (var p in _pumps)
        {
            if (!p.Stack) { p.Bodies = 1; continue; }
            if (BodyOf(p, p.Cell.Offset(0, 0, -1))) { p.Bodies = 0; continue; }
            int n = 1;
            while (BodyOf(p, p.Cell.Offset(0, 0, n))) n++;
            p.Bodies = n;
        }
    }

    private bool BodyOf(Pump head, TilePos c) =>
        _byCell.TryGetValue(c, out var t) && t is Pump { Stack: true } q && q.Facing == head.Facing && q.Faction == head.Faction;

    /// <summary>The pump that works the body in a cell: its stack's head (an old pump: itself), or null.</summary>
    public Pump? HeadOf(TilePos cell)
    {
        Restack();
        if (At(cell) is not Pump p) return null;
        while (p.Bodies == 0 && At(p.Cell.Offset(0, 0, -1)) is Pump below) p = below;
        return p;
    }

    /// <summary>The pumps that draw water: each stack's head and every old pump.</summary>
    public IEnumerable<Pump> Heads()
    {
        Restack();
        foreach (var p in _pumps) if (p.Bodies > 0) yield return p;
    }

    // ---- Pipes --------------------------------------------------------------------------------------------

    private readonly Dictionary<Pump, (TilePos? End, Pump? Feeds)> _runs = new();
    private readonly Dictionary<TilePos, Pump> _fedAt = new(); // a pipe cell a stack draws from -> that stack's head
    private readonly Dictionary<Pump, TilePos> _feeds = new(); // each fed stack's head -> the pipe it draws from
    private long _feedsSeen = -1;

    /// <summary>The ground was dug or built on since the runs were worked out and a stack now draws from elsewhere (its
    /// intake cell opened to water, or filled so the pipe ahead feeds it): the runs are stale.</summary>
    private bool FeedsMoved()
    {
        if (WorldRevision is not { } rev) return false;
        long now = rev();
        if (now == _feedsSeen) return false;
        _feedsSeen = now;
        foreach (var p in _pumps)
        {
            if (p.Bodies == 0) continue;
            var feed = FeedOf(p);
            if (feed != (_feeds.TryGetValue(p, out var was) ? was : null)) return true;
        }
        return false;
    }

    /// <summary>The world's tile revision (set by <see cref="ColonySim"/>), to notice ground that changes a stack's feed.</summary>
    public Func<long>? WorldRevision { get; set; }
    private int _runsAt = -1;

    /// <summary>
    /// Where a pump's water comes out: the far end of the pipe run that touches it (a pipe of its colony beside, above or below
    /// its bodies or its outlet; the end the most lengths away along the pipe, ties to the lowest, then by position), else null
    /// (its <see cref="Pump.Outlet"/>). A run that reaches another stack's intake feeds that stack instead (<see cref="Feeds"/>).
    /// </summary>
    public TilePos? PipeEnd(Pump pump) => Run(pump).End;

    /// <summary>The stack a pump's pipe run feeds (its intake elbow dipped into the run), which lifts the water on; or null.</summary>
    public Pump? Feeds(Pump pump) => Run(pump).Feeds;

    /// <summary>Whether a stack's intake draws from a pipe of its colony (<see cref="FeedOf"/>): it lifts what the pipe brings,
    /// not the water below.</summary>
    public bool Fed(Pump pump) => FeedOf(pump) is not null;

    /// <summary>Solid ground (set by <see cref="ColonySim"/>): where a stack's intake can't reach water, a pipe ahead of it or
    /// under it feeds it (<see cref="FeedCell"/>).</summary>
    public Func<TilePos, bool>? IsSolid { get; set; }

    /// <summary>The pipe of its colony a stack's head draws from, or null (it draws the water in its intake cell).</summary>
    public TilePos? FeedOf(Pump pump)
    {
        Restack();
        return !pump.Stack || pump.Bodies == 0 ? null
            : FeedCell(pump.Cell, pump.Facing, c => _pipes.TryGetValue(c, out int f) && f == pump.Faction, IsSolid ?? (_ => false));
    }

    /// <summary>
    /// Where a stack standing at <paramref name="bottom"/> draws from a pipe, if it does: a pipe in its intake cell (ahead and
    /// a level down, where the elbow dips); else one under it (it stands on the pipe's end); else, where the intake cell is solid
    /// (no water can be there), a pipe straight ahead on its own level (the elbow meets its joint). One rule for placing, lifting and
    /// drawing, so what connects never depends on the order things were built in.
    /// </summary>
    public static TilePos? FeedCell(TilePos bottom, int facing, Func<TilePos, bool> isPipe, Func<TilePos, bool> isSolid)
    {
        var intake = bottom.Offset(Dx(facing), Dy(facing), -1);
        if (isPipe(intake)) return intake;
        var under = bottom.Offset(0, 0, -1);
        if (isPipe(under)) return under;
        var ahead = bottom.Offset(Dx(facing), Dy(facing), 0);
        return isSolid(intake) && isPipe(ahead) ? ahead : null;
    }

    /// <summary>Where water leaves a pipe's end: into the open cell below it (it pours down a level), else the end's own cell.</summary>
    public static TilePos Pour(VoxelWorld world, TilePos end)
    {
        var below = end.Offset(0, 0, -1);
        return world.InBounds(below) && !TileInfo.IsSolid(world.Get(below)) ? below : end;
    }

    private (TilePos? End, Pump? Feeds) Run(Pump pump)
    {
        if (_runsAt != Version || FeedsMoved())
        {
            _runs.Clear();
            _fedAt.Clear();
            _feeds.Clear();
            _runsAt = Version;
            Restack();
            foreach (var p in _pumps)
                if (p.Bodies > 0 && FeedOf(p) is { } feed) { _fedAt.TryAdd(feed, p); _feeds[p] = feed; }
        }
        if (_runs.TryGetValue(pump, out var run)) return run;
        TilePos? end = null;
        Pump? feeds = null;
        if (_pipes.Count > 0)
        {
            var dist = new Dictionary<TilePos, int>();
            var queue = new Queue<TilePos>();
            var own = _feeds.TryGetValue(pump, out var f0) ? f0 : (TilePos?)null;
            bool Own(TilePos c) => own == c; // its own feed pipe is not where it pours
            void Seed(TilePos c)
            {
                if (!Own(c) && _pipes.TryGetValue(c, out int f) && f == pump.Faction && dist.TryAdd(c, 0)) queue.Enqueue(c);
            }
            Restack();
            for (int k = 0; k < Math.Max(1, pump.Bodies); k++) // every body of a stack
                foreach (var (dx, dy, dz) in Around)
                    Seed(pump.Cell.Offset(dx, dy, dz + k));
            foreach (var (dx, dy, dz) in Around)
                Seed(pump.Outlet.Offset(dx, dy, dz));
            Seed(pump.Outlet);
            TilePos best = default;
            int bestD = -1;
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                int d = dist[c];
                if (_fedAt.TryGetValue(c, out var next) && next != pump) { feeds = next; break; } // the nearest pump it reaches lifts it on
                if (d > bestD || d == bestD && (c.Z, c.Y, c.X).CompareTo((best.Z, best.Y, best.X)) < 0) { best = c; bestD = d; }
                foreach (var (dx, dy, dz) in Around)
                {
                    var n = c.Offset(dx, dy, dz);
                    if (!Own(n) && _pipes.TryGetValue(n, out int f) && f == pump.Faction && dist.TryAdd(n, d + 1)) queue.Enqueue(n);
                }
            }
            if (feeds == null && bestD >= 0) end = best;
        }
        run = (end, feeds);
        _runs[pump] = run;
        return run;
    }

    /// <summary>
    /// Where a pump's lift ends and how much gets there: along its pipe to the pump it feeds and on up that one (as many as are
    /// chained, the slowest setting the rate; a stopped one stops the water), out of the last one's pipe end (poured a level
    /// down) or its outlet. The pumps the water passes through, in order, go in <paramref name="chain"/>.
    /// </summary>
    private (TilePos To, int Rate) Lift(Pump pump, VoxelWorld world, List<Pump> chain)
    {
        chain.Clear();
        chain.Add(pump);
        int rate = (int)(PumpRate * SupplyOf(pump.Faction));
        var at = pump;
        while (Feeds(at) is { } next && !chain.Contains(next))
        {
            if (next.Off) return (at.Outlet, 0);
            rate = Math.Min(rate, (int)(PumpRate * SupplyOf(next.Faction)));
            chain.Add(next);
            at = next;
        }
        return (PipeEnd(at) is { } end ? Pour(world, end) : at.Outlet, rate);
    }

    private readonly List<Pump> _chain = new();

    /// <summary>How far under the top of the level it pours into a pump fills it (mass; still 7/7): filled to the brim, the level
    /// spilled a film of water out over the floor of the level above.</summary>
    public const int PourGap = Water.Full / 40;

    private static readonly (int, int, int)[] Around = [(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)];

    /// <summary>After each water step: wheels read their flow, then each colony's pumps run on the power its wheels make.</summary>
    internal void Tick(Water water, VoxelWorld world, int factions)
    {
        factions = Math.Max(1, factions);
        if (_generated.Length != factions)
        {
            _generated = new float[factions];
            _demand = new float[factions];
            _supply = new float[factions];
        }
        Array.Clear(_generated);
        for (int f = 0; f < factions; f++) _demand[f] = OtherDemand?.Invoke(f) ?? 0;
        foreach (var w in _wheels)
        {
            w.Power = Math.Min(MaxWheelPower, water.ThroughFlow(w.Cell) / (float)FlowPerPower);
            if (w.Faction < factions) _generated[w.Faction] += w.Power;
        }
        Restack();
        foreach (var p in _pumps)
            if (p.Faction < factions && !p.Off && p.Bodies > 0) _demand[p.Faction] += PumpPower * p.Bodies; // a level a body
        // Magma boilers always; then coal boilers, in the order built, each fired only while its colony wants more.
        foreach (var b in _boilers)
        {
            b.Power = 0;
            if (b.Magma && b.Faction < factions) { b.Power = Balance.MagmaBoilerPower; _generated[b.Faction] += b.Power; }
        }
        foreach (var b in _boilers)
        {
            if (b.Magma || b.Faction >= factions || b.Fuel <= 0 || _generated[b.Faction] >= _demand[b.Faction]) continue;
            b.Power = Balance.BoilerPower;
            b.Fuel--;
            _generated[b.Faction] += b.Power;
        }
        float generated = 0, demand = 0;
        for (int f = 0; f < factions; f++)
        {
            _supply[f] = _demand[f] > 0 ? Math.Min(1f, _generated[f] / _demand[f]) : 0f;
            generated += _generated[f];
            demand += _demand[f];
        }
        Generated = generated;
        Demand = demand;
        Supply = demand > 0 ? Math.Min(1f, generated / demand) : 0f;
        foreach (var p in _pumps) p.Pumped = 0;
        foreach (var p in _pumps)
        {
            if (p.Off || p.Bodies == 0 || Fed(p)) continue; // a fed stack lifts what its pipe brings (moved by the pump feeding it)
            var (to, rate) = Lift(p, world, _chain);
            int moved = rate > 0 ? water.Move(p.Intake, to, rate, PourGap) : 0;
            foreach (var q in _chain) q.Pumped += moved;
        }
    }

    internal void Settle() { foreach (var b in _boilers) b.Incoming = 0; }

    internal long Hash()
    {
        long h = _pipeOrder.Count;
        foreach (var b in _boilers) h = h * 1000003 + b.Cell.X * 7 + b.Cell.Y * 13 + b.Cell.Z * 3 + b.Fuel * 31L + (b.Magma ? 1 : 0) + b.Faction * 17;
        foreach (var c in _pipeOrder) h = h * 31 + c.X * 7 + c.Y * 13 + c.Z;
        foreach (var p in _pumps) if (p.Off) h = h * 37 + p.Cell.X * 7 + p.Cell.Y * 13 + p.Cell.Z;
        foreach (var p in _pumps) if (p.Stack) h = h * 41 + p.Cell.X * 7 + p.Cell.Y * 13 + p.Cell.Z + p.Facing;
        return h;
    }

    // ---- Snapshot -----------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_wheels.Count);
        foreach (var wh in _wheels) { Net.SnapIO.Write(w, wh.Cell); w.Write(wh.Facing); w.Write(wh.Power); w.Write(wh.Faction); }
        w.Write(_pumps.Count);
        foreach (var p in _pumps) { Net.SnapIO.Write(w, p.Cell); w.Write(p.Facing); w.Write(p.Pumped); w.Write(p.Faction); }
        w.Write(Version); w.Write(Generated); w.Write(Demand); w.Write(Supply);
        w.Write(_generated.Length);
        for (int f = 0; f < _generated.Length; f++) { w.Write(_generated[f]); w.Write(_demand[f]); w.Write(_supply[f]); }
        w.Write(_boilers.Count); // version 82: boilers and pipes
        foreach (var b in _boilers) { Net.SnapIO.Write(w, b.Cell); w.Write((byte)b.Facing); w.Write(b.Faction); w.Write(b.Magma); w.Write(b.Fuel); w.Write(b.Power); }
        w.Write(_pipeOrder.Count);
        foreach (var c in _pipeOrder) { Net.SnapIO.Write(w, c); w.Write(_pipes[c]); }
        foreach (var p in _pumps) w.Write(p.Off); // 85: pumps stopped
        foreach (var p in _pumps) w.Write(p.Stack); // 91: pump stacks
    }

    internal void SnapLoad(BinaryReader r)
    {
        bool factioned = !Net.SnapIO.Before(15); // 15: power per colony
        int nw = r.ReadInt32();
        for (int i = 0; i < nw; i++)
        {
            var cell = Net.SnapIO.ReadPos(r);
            int facing = r.ReadInt32();
            float power = r.ReadSingle();
            var wh = new WaterWheel { Cell = cell, Facing = facing, Faction = factioned ? r.ReadInt32() : 0 };
            wh.Power = power;
            _wheels.Add(wh);
            _byCell[wh.Cell] = wh;
        }
        int np = r.ReadInt32();
        for (int i = 0; i < np; i++)
        {
            var cell = Net.SnapIO.ReadPos(r);
            int facing = r.ReadInt32(), pumped = r.ReadInt32();
            var p = new Pump { Cell = cell, Facing = facing, Faction = factioned ? r.ReadInt32() : 0 };
            p.Pumped = pumped;
            _pumps.Add(p);
            _byCell[p.Cell] = p;
        }
        Version = r.ReadInt32(); Generated = r.ReadSingle(); Demand = r.ReadSingle(); Supply = r.ReadSingle();
        if (!factioned)
        {
            _generated = [Generated];
            _demand = [Demand];
            _supply = [Supply];
            return;
        }
        int n = r.ReadInt32();
        _generated = new float[n];
        _demand = new float[n];
        _supply = new float[n];
        for (int f = 0; f < n; f++) { _generated[f] = r.ReadSingle(); _demand[f] = r.ReadSingle(); _supply[f] = r.ReadSingle(); }
        if (Net.SnapIO.Before(82)) return;
        for (int k = r.ReadInt32(); k > 0; k--)
        {
            var b = new Boiler { Cell = Net.SnapIO.ReadPos(r), Facing = r.ReadByte(), Faction = r.ReadInt32(), Magma = r.ReadBoolean() };
            b.Fuel = r.ReadInt32(); b.Power = r.ReadSingle();
            _boilers.Add(b);
            _byCell[b.Cell] = b;
        }
        for (int k = r.ReadInt32(); k > 0; k--)
        {
            var c = Net.SnapIO.ReadPos(r);
            int f = r.ReadInt32();
            _pipes[c] = f;
            _pipeOrder.Add(c);
            _byCell[c] = new PipeCell(c, f);
        }
        if (!Net.SnapIO.Before(85)) foreach (var p in _pumps) p.Off = r.ReadBoolean();
        if (!Net.SnapIO.Before(91)) foreach (var p in _pumps) p.Stack = r.ReadBoolean();
    }
}
