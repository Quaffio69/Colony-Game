using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Orders;

/// <summary>One lane of a drawbridge: a row of decking from its own hinge across the gap.</summary>
public sealed class DrawbridgeLane
{
    public TilePos Hinge { get; internal init; }
    /// <summary>Cells of decking across the gap.</summary>
    public int Length { get; internal init; }
    /// <summary>0: still to build; 1: its leaf built (banded wood: its bands still to go on); 2: done.</summary>
    public int Stage { get; internal set; }
    public bool Built => Stage > 0;
}

/// <summary>
/// A drawbridge (docs/design/world.md, Drawbridges): a leaf of decking hinged on one bank of a gap (a moat, a chasm, a
/// river's cut), reaching across to the far bank, up to <see cref="Balance.DrawbridgeMaxWidth"/> lanes wide (each its own
/// length, to the far bank before it) and <see cref="Balance.DrawbridgeMaxSpan"/> long. Lowered, its span is walkable deck;
/// raised, the leaf stands up at the hinge and the gap is open again, so nothing walks across. Raising waits until nobody
/// stands on it. Built of a <see cref="DoorMaterials"/> stuff, a lane at a time.
/// </summary>
public sealed class Drawbridge
{
    public int Id { get; internal init; }
    public int Faction { get; internal init; }
    /// <summary>The cell on the near bank where it was placed (its middle lane's hinge); the lanes stand side by side.</summary>
    public TilePos Hinge { get; internal init; }
    /// <summary>Which way it reaches from the hinge (0..3: +x, +y, -x, -y).</summary>
    public int Facing { get; internal init; }
    /// <summary>Its stuff (<see cref="DoorMaterials"/>).</summary>
    public int Material { get; internal init; }
    /// <summary>Built before drawbridges had a stuff and a width (16 planks, given back when it is taken down).</summary>
    public bool Old { get; internal init; }
    /// <summary>A retracting bridge: opened, its deck slides back into the bank under the hinge instead of standing up as a
    /// leaf, so there is nothing for raiders to batter (and nothing to see but the slot it went into).</summary>
    public bool Retracts { get; internal set; }
    internal readonly List<DrawbridgeLane> LaneList = new();
    public IReadOnlyList<DrawbridgeLane> Lanes => LaneList;
    public int Width => LaneList.Count;
    /// <summary>Its longest lane.</summary>
    public int Length => LaneList.Count == 0 ? 0 : LaneList.Max(l => l.Length);
    public int Cells => LaneList.Sum(l => l.Length);
    /// <summary>Its span is up (the gap open).</summary>
    public bool Raised { get; internal set; }
    /// <summary>What the colony asked for: it is raised or lowered to match as soon as it can (raising waits for a clear span).</summary>
    public bool WantRaised { get; internal set; }
    public int Damage { get; internal set; }
    /// <summary>Battered down: it lies across the gap and can't be drawn up again (take it down and build another).</summary>
    public bool Broken { get; internal set; }
    public long LastStruck { get; internal set; } = long.MinValue / 2;

    /// <summary>The built lanes' cells (decking, walked in, at the hinge's level), nearest the hinge first.</summary>
    public IEnumerable<TilePos> Span()
    {
        foreach (var lane in LaneList)
            if (lane.Built)
                for (int k = 1; k <= lane.Length; k++) yield return Drawbridges.Step(lane.Hinge, Facing, k);
    }

    /// <summary>Pieces of its work done and in all (a lane of banded wood is two: its planks, then its bands).</summary>
    public (int Done, int Total) Progress()
    {
        int per = Old ? 1 : DoorMaterials.Stages(Material), done = 0;
        foreach (var l in LaneList) done += Math.Min(per, l.Stage == 2 ? per : l.Stage);
        return (done, per * LaneList.Count);
    }

    /// <summary>Hit points it has at most as built so far and has left.</summary>
    public (int Hp, int Max) Health()
    {
        var (done, total) = Progress();
        int max = (int)((long)DoorMaterials.MaxHp(Material, Cells) * done / Math.Max(1, total));
        return (Math.Max(0, max - Damage), max);
    }
}

public sealed class Drawbridges
{
    private readonly List<Drawbridge> _all = new();
    private int _next = 1;

    public IReadOnlyList<Drawbridge> All => _all;
    public int Version { get; private set; }

    internal static TilePos Step(TilePos p, int facing, int k) =>
        p.Offset((facing & 3) == 0 ? k : (facing & 3) == 2 ? -k : 0, (facing & 3) == 1 ? k : (facing & 3) == 3 ? -k : 0, 0);

    /// <summary>The hinges of a drawbridge <paramref name="width"/> lanes wide placed at <paramref name="hinge"/>: side by side
    /// across its facing, the placed one in the middle.</summary>
    public static IEnumerable<TilePos> LaneHinges(TilePos hinge, int facing, int width)
    {
        for (int j = -(width - 1) / 2; j <= width / 2; j++) yield return Step(hinge, facing + 1, j);
    }

    /// <summary>A lane's blueprint material: its stuff, its length and whether it is banded wood's bands (0: a drawbridge
    /// planned before they had a stuff, 16 planks).</summary>
    public static int LaneCode(int material, int length, bool bands = false) => 0x10000 | length << 4 | (bands ? 8 : 0) | DoorMaterials.Clamp(material);
    public static bool IsCode(int code) => (code & 0x10000) != 0;
    public static (int Material, int Length, bool Bands) Decode(int code) => (code & 7, (code >> 4) & 0xff, (code & 8) != 0);

    /// <summary>What a lane's piece of work costs.</summary>
    public static BuildCost LaneCost(int code)
    {
        if (!IsCode(code)) return new BuildCost(ItemType.Plank, 16);
        var (material, length, bands) = Decode(code);
        return bands ? DoorMaterials.BandCost(length) : DoorMaterials.CellCost(material, length);
    }

    /// <summary>Build ticks of a lane's piece of work (longer the longer it is; the bands are quicker).</summary>
    public static int LaneTicks(int code)
    {
        if (!IsCode(code)) return 120;
        var (_, length, bands) = Decode(code);
        return bands ? 20 + 5 * length : 40 + 10 * length;
    }

    /// <summary>
    /// The span a drawbridge hinged at <paramref name="hinge"/> facing <paramref name="facing"/> would have: across the open
    /// gap ahead (cells with no ground under the walker's level) to the far bank, within <see cref="Balance.DrawbridgeMaxSpan"/>.
    /// A length, or why not.
    /// </summary>
    public static (int Length, string? Why) SpanAt(VoxelWorld world, TilePos hinge, int facing)
    {
        if (!world.InBounds(hinge) || !Movement.IsStandable(world, hinge)) return (0, "a drawbridge stands on a bank: click the ground at the gap's edge");
        for (int k = 1; k <= Balance.DrawbridgeMaxSpan + 1; k++)
        {
            var at = Step(hinge, facing, k);
            if (!world.InBounds(at)) return (0, "the gap runs off the map");
            if (Movement.IsStandable(world, at)) return k == 1 ? (0, "no gap ahead to bridge (R turns it toward the gap)") : (k - 1, null);
            if (world.Get(at) != TileType.Air) return k == 1 ? (0, "no gap ahead to bridge (R turns it toward the gap)") : (0, "the far bank is a wall: it needs open ground to land on");
        }
        return (0, $"the far bank must be within {Balance.DrawbridgeMaxSpan} cells");
    }

    /// <summary>The lanes a drawbridge <paramref name="width"/> wide at <paramref name="hinge"/> would have (each hinge and its
    /// length), or why it can't go there.</summary>
    public (List<(TilePos Hinge, int Length)> Lanes, string? Why) Survey(ColonySim sim, TilePos hinge, int facing, int width)
    {
        var lanes = new List<(TilePos, int)>();
        if (width < 1 || width > Balance.DrawbridgeMaxWidth) return (lanes, $"a drawbridge is 1 to {Balance.DrawbridgeMaxWidth} lanes wide");
        foreach (var h in LaneHinges(hinge, facing, width))
        {
            string where = width > 1 ? $" (lane {lanes.Count + 1})" : "";
            if (!sim.World.InBounds(h) || h.Z <= 0) return (lanes, "outside the world" + where);
            if (sim.Constructions.At(h) is not null || sim.Constructions.IsOccupied?.Invoke(h) == true || At(h) is not null) return (lanes, "something is already planned or built here" + where);
            var (len, why) = SpanAt(sim.World, h, facing);
            if (why is not null) return (lanes, why + where);
            for (int k = 1; k <= len; k++)
                if (At(Step(h, facing, k)) is not null || sim.Constructions.At(Step(h, facing, k)) is not null) return (lanes, "another drawbridge or plan is in its way" + where);
            lanes.Add((h, len));
        }
        // A drawbridge is a rectangle: every lane spans the same gap (a ragged far bank is straightened first, by digging or building).
        for (int i = 1; i < lanes.Count; i++)
            if (lanes[i].Item2 != lanes[0].Item2)
                return (lanes, $"a drawbridge is rectangular: lane {i + 1} reaches {lanes[i].Item2} cells, lane 1 {lanes[0].Item2} (straighten the far bank, or make it narrower)");
        return (lanes, null);
    }

    /// <summary>Plans a drawbridge: a blueprint a lane at its hinge (its stuff brought there), built lane by lane.</summary>
    internal Drawbridge? Plan(ColonySim sim, TilePos hinge, int facing, int width, int material, int faction, bool retracts = false)
    {
        var (lanes, why) = Survey(sim, hinge, facing, width);
        if (why is not null) return null;
        var b = new Drawbridge { Id = _next++, Faction = faction, Hinge = hinge, Facing = facing & 3, Material = DoorMaterials.Clamp(material), Retracts = retracts };
        foreach (var (h, len) in lanes)
        {
            b.LaneList.Add(new DrawbridgeLane { Hinge = h, Length = len });
            sim.Constructions.PlaceLane(h, b.Facing, LaneCode(b.Material, len), faction);
        }
        _all.Add(b);
        Version++;
        return b;
    }

    /// <summary>The drawbridge whose hinge or span is this cell (or the cell under it, where a click lands), if any.</summary>
    public Drawbridge? At(TilePos p)
    {
        foreach (var b in _all)
            foreach (var lane in b.LaneList)
            {
                if (lane.Hinge == p || lane.Hinge == p.Offset(0, 0, 1)) return b;
                if (!lane.Built) continue;
                for (int k = 1; k <= lane.Length; k++)
                {
                    var s = Step(lane.Hinge, b.Facing, k);
                    if (s == p || s == p.Offset(0, 0, 1)) return b;
                }
            }
        return null;
    }

    /// <summary>A builder finished a lane's work (or, for a drawbridge planned before lanes, the whole of it).</summary>
    internal void Built(ColonySim sim, Blueprint bp)
    {
        if (!IsCode(bp.Material))
        {
            // Planned before drawbridges had lanes: one lane of planks, across whatever gap is there now.
            if (SpanAt(sim.World, bp.Cell, bp.Facing) is ({ } len, null) && len > 0) Add(sim, bp.Cell, bp.Facing, len, bp.Faction);
            else sim.Items.Drop(bp.Cell, bp.Cost.Material, bp.Cost.Count); // its gap filled in meanwhile
            return;
        }
        foreach (var b in _all)
        {
            if (b.Facing != (bp.Facing & 3)) continue;
            foreach (var lane in b.LaneList)
            {
                if (lane.Hinge != bp.Cell || lane.Stage >= 2) continue;
                bool was = lane.Built;
                if (b.Material == DoorMaterials.Banded && lane.Stage == 0)
                {
                    lane.Stage = 1; // its planks: the bands to go on next
                    sim.Constructions.PlaceLane(lane.Hinge, b.Facing, LaneCode(b.Material, lane.Length, bands: true), bp.Faction);
                }
                else lane.Stage = 2;
                if (!was && !b.Raised) LayLane(sim, b, lane);
                Version++;
                return;
            }
        }
        sim.Items.Drop(bp.Cell, bp.Cost.Material, bp.Cost.Count); // its drawbridge went meanwhile
    }

    /// <summary>A one-lane drawbridge of planks built, lowered (the old kind, and tests).</summary>
    internal Drawbridge Add(ColonySim sim, TilePos hinge, int facing, int length, int faction)
    {
        var b = new Drawbridge { Id = _next++, Faction = faction, Hinge = hinge, Facing = facing & 3, Old = true };
        b.LaneList.Add(new DrawbridgeLane { Hinge = hinge, Length = length, Stage = 2 });
        _all.Add(b);
        Lay(sim, b);
        Version++;
        return b;
    }

    /// <summary>Asks for a drawbridge raised or lowered (done at the next tick it can be). False: it is broken.</summary>
    internal bool Want(Drawbridge b, bool raised)
    {
        if (b.Broken && raised) return false;
        if (b.WantRaised == raised) return true;
        b.WantRaised = raised;
        Version++;
        return true;
    }

    /// <summary>Takes a drawbridge down: its span (if lowered) goes, its plans are called off, its stuff is left at each hinge
    /// (<paramref name="share"/> of it).</summary>
    internal void Remove(ColonySim sim, Drawbridge b, float share = 1f)
    {
        if (!b.Raised) Lift(sim, b);
        _all.Remove(b);
        foreach (var lane in b.LaneList)
        {
            if (sim.Constructions.At(lane.Hinge) is { Kind: StructureKind.Drawbridge } bp) sim.Constructions.Remove(bp);
            if (b.Old) { Drop(LaneCost(0)); continue; }
            if (lane.Built) Drop(LaneCost(LaneCode(b.Material, lane.Length)));
            if (lane.Stage == 2 && b.Material == DoorMaterials.Banded) Drop(LaneCost(LaneCode(b.Material, lane.Length, bands: true)));
            void Drop(BuildCost c)
            {
                int n = (int)(c.Count * share);
                if (n > 0) sim.Items.Drop(lane.Hinge, c.Material, n);
            }
        }
        Version++;
    }

    /// <summary>A raider's blow on a raised drawbridge's leaf: battered down, it crashes across the gap and stays there.</summary>
    internal void Strike(ColonySim sim, Drawbridge b, int blow)
    {
        bool first = sim.Tick - b.LastStruck > Balance.RaidTicks / 4;
        b.LastStruck = sim.Tick;
        b.Damage += blow;
        Version++;
        if (b.Health().Hp > 0)
        {
            if (first) sim.Announce("Raiders are battering at your drawbridge", b.Faction, EventKind.Raid, at: b.Hinge);
            return;
        }
        b.Broken = true;
        b.WantRaised = false;
        if (b.Raised)
        {
            Lay(sim, b);
            b.Raised = false;
        }
        sim.Announce("Raiders have battered down your drawbridge: it lies across the gap and can't be drawn up again", b.Faction, EventKind.Loss, at: b.Hinge);
    }

    /// <summary>Each tick: drawbridges wanted the other way are raised (once nobody stands on the span) or lowered; now and
    /// then lanes whose plans were called off are struck off (and a drawbridge with none left).</summary>
    internal void Tick(ColonySim sim)
    {
        for (int i = 0; i < _all.Count; i++)
        {
            var b = _all[i];
            if ((sim.Tick + b.Id) % 97 == 0 && Prune(sim, b))
            {
                _all.RemoveAt(i--);
                Version++;
                continue;
            }
            if (b.WantRaised == b.Raised) continue;
            if (b.WantRaised)
            {
                if (Busy(sim, b)) continue; // someone on it: it waits
                Lift(sim, b);
                b.Raised = true;
            }
            else
            {
                Lay(sim, b);
                b.Raised = false;
            }
            Version++;
        }
    }

    /// <summary>Drops lanes never built whose plan is gone; true when none is left.</summary>
    private static bool Prune(ColonySim sim, Drawbridge b)
    {
        b.LaneList.RemoveAll(l => !l.Built && sim.Constructions.At(l.Hinge) is not { Kind: StructureKind.Drawbridge });
        return b.LaneList.Count == 0;
    }

    private static bool Busy(ColonySim sim, Drawbridge b)
    {
        foreach (var c in sim.Colonists)
        {
            if (c.Dead) continue;
            foreach (var w in b.Span())
                if (c.Position == w) return true;
        }
        foreach (var a in sim.Wildlife.All)
            foreach (var w in b.Span())
                if (a.Position == w) return true;
        return false;
    }

    /// <summary>Lays the built lanes' decking (a lane whose gap has filled with something meanwhile stays as it is).</summary>
    private static void Lay(ColonySim sim, Drawbridge b)
    {
        foreach (var lane in b.LaneList)
            if (lane.Built) LayLane(sim, b, lane);
    }

    private static void LayLane(ColonySim sim, Drawbridge b, DrawbridgeLane lane)
    {
        for (int k = 1; k <= lane.Length; k++)
            if (sim.World.Get(Step(lane.Hinge, b.Facing, k)) != TileType.Air) return;
        for (int k = 1; k <= lane.Length; k++)
        {
            var d = Step(lane.Hinge, b.Facing, k);
            sim.World.Set(d, TileType.Deck);
            sim.World.SetFloor(d, Deck(b));
        }
    }

    /// <summary>The floor its decking shows (<see cref="FloorMaterials"/>): plank boards, or flagstones for one of stone or iron (plates).</summary>
    private static int Deck(Drawbridge b) => b.Material is DoorMaterials.Stone or DoorMaterials.Iron ? 2 : 1;

    private static void Lift(ColonySim sim, Drawbridge b)
    {
        foreach (var d in b.Span())
        {
            if (sim.World.Get(d) != TileType.Deck) continue;
            sim.World.Set(d, TileType.Air);
            sim.World.SetFloor(d, 0);
            sim.Items.Resettle(d); // what lay on it falls into the gap
        }
    }

    internal long Hash()
    {
        long h = _all.Count;
        foreach (var b in _all)
        {
            h = h * 1000003 + b.Id * 31L + b.Hinge.X * 7 + b.Hinge.Y * 13 + b.Hinge.Z * 3 + b.Facing * 5 + b.Length * 17 + (b.Raised ? 1 : 0) + (b.WantRaised ? 2 : 0);
            h = h * 31 + b.Material * 7 + b.Damage * 11L + (b.Broken ? 1 : 0) + (b.Old ? 2 : 0) + (b.Retracts ? 4 : 0);
            foreach (var l in b.LaneList) h = h * 17 + l.Hinge.X * 3 + l.Hinge.Y * 5 + l.Length * 7 + l.Stage;
        }
        return h;
    }

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_next);
        w.Write(_all.Count);
        foreach (var b in _all)
        {
            w.Write(b.Id); w.Write(b.Faction); Net.SnapIO.Write(w, b.Hinge); w.Write((byte)b.Facing); w.Write((byte)b.Length);
            w.Write(b.Raised); w.Write(b.WantRaised);
            // 84: stuff, lanes, hit points
            w.Write((byte)b.Material); w.Write(b.Old); w.Write(b.Damage); w.Write(b.Broken); w.Write(b.LastStruck);
            w.Write((byte)b.LaneList.Count);
            foreach (var l in b.LaneList) { Net.SnapIO.Write(w, l.Hinge); w.Write((byte)l.Length); w.Write((byte)l.Stage); }
            w.Write(b.Retracts); // 85: retracting bridges
        }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _all.Clear();
        _next = r.ReadInt32();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            int id = r.ReadInt32(), faction = r.ReadInt32();
            var hinge = Net.SnapIO.ReadPos(r);
            int facing = r.ReadByte(), length = r.ReadByte();
            bool raised = r.ReadBoolean(), want = r.ReadBoolean();
            Drawbridge b;
            if (Net.SnapIO.Before(84))
            {
                b = new Drawbridge { Id = id, Faction = faction, Hinge = hinge, Facing = facing, Old = true };
                b.LaneList.Add(new DrawbridgeLane { Hinge = hinge, Length = length, Stage = 2 });
            }
            else
            {
                b = new Drawbridge { Id = id, Faction = faction, Hinge = hinge, Facing = facing, Material = r.ReadByte(), Old = r.ReadBoolean() };
                b.Damage = r.ReadInt32(); b.Broken = r.ReadBoolean(); b.LastStruck = r.ReadInt64();
                for (int k = r.ReadByte(); k > 0; k--) b.LaneList.Add(new DrawbridgeLane { Hinge = Net.SnapIO.ReadPos(r), Length = r.ReadByte(), Stage = r.ReadByte() });
                if (!Net.SnapIO.Before(85)) b.Retracts = r.ReadBoolean();
            }
            b.Raised = raised;
            b.WantRaised = want;
            _all.Add(b);
        }
        Version++;
    }
}
