using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Orders;

/// <summary>
/// A drawbridge (docs/design/world.md, Drawbridges): a span of decking hinged on one bank of a gap (a moat, a chasm, a
/// river's cut), reaching across to the far bank. Lowered, its span is walkable deck; raised, the span stands up at the hinge
/// and the gap is open again, so nothing walks across. Raising waits until nobody stands on it.
/// </summary>
public sealed class Drawbridge
{
    public int Id { get; internal init; }
    public int Faction { get; internal init; }
    /// <summary>The cell on the near bank a walker stands in at its foot (the hinge); the span reaches ahead at the same level.</summary>
    public TilePos Hinge { get; internal init; }
    /// <summary>Which way it reaches from the hinge (0..3: +x, +y, -x, -y).</summary>
    public int Facing { get; internal init; }
    /// <summary>Cells of decking across the gap.</summary>
    public int Length { get; internal init; }
    /// <summary>Its span is up (the gap open).</summary>
    public bool Raised { get; internal set; }
    /// <summary>What the colony asked for: it is raised or lowered to match as soon as it can (raising waits for a clear span).</summary>
    public bool WantRaised { get; internal set; }

    /// <summary>The span's cells (decking, walked in, at the hinge's level), nearest the hinge first.</summary>
    public IEnumerable<TilePos> Span()
    {
        for (int k = 1; k <= Length; k++) yield return Drawbridges.Step(Hinge, Facing, k);
    }
}

public sealed class Drawbridges
{
    private readonly List<Drawbridge> _all = new();
    private int _next = 1;

    public IReadOnlyList<Drawbridge> All => _all;
    public int Version { get; private set; }

    internal static TilePos Step(TilePos p, int facing, int k) =>
        p.Offset(facing == 0 ? k : facing == 2 ? -k : 0, facing == 1 ? k : facing == 3 ? -k : 0, 0);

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

    /// <summary>The drawbridge whose hinge or span is this cell (or the cell under it, where a click lands), if any.</summary>
    public Drawbridge? At(TilePos p)
    {
        foreach (var b in _all)
        {
            if (b.Hinge == p || b.Hinge == p.Offset(0, 0, 1)) return b;
            foreach (var s in b.Span())
                if (s == p || s == p.Offset(0, 0, 1)) return b;
        }
        return null;
    }

    /// <summary>A drawbridge built: lowered, its span laid as deck.</summary>
    internal Drawbridge Add(ColonySim sim, TilePos hinge, int facing, int length, int faction)
    {
        var b = new Drawbridge { Id = _next++, Faction = faction, Hinge = hinge, Facing = facing & 3, Length = length };
        _all.Add(b);
        Lay(sim, b);
        Version++;
        return b;
    }

    /// <summary>Asks for a drawbridge raised or lowered (done at the next tick it can be).</summary>
    internal void Want(Drawbridge b, bool raised)
    {
        if (b.WantRaised == raised) return;
        b.WantRaised = raised;
        Version++;
    }

    /// <summary>Takes a drawbridge down: its span (if lowered) goes, its timber and iron are left at the hinge.</summary>
    internal void Remove(ColonySim sim, Drawbridge b)
    {
        if (!b.Raised) Lift(sim, b);
        _all.Remove(b);
        var (m, n) = Constructions.Cost(StructureKind.Drawbridge);
        sim.Items.Drop(b.Hinge, m, n);
        Version++;
    }

    /// <summary>Each tick: drawbridges wanted the other way are raised (once nobody stands on the span) or lowered.</summary>
    internal void Tick(ColonySim sim)
    {
        foreach (var b in _all)
        {
            if (b.WantRaised == b.Raised) continue;
            if (b.WantRaised)
            {
                if (Busy(sim, b)) continue; // someone on it: it waits
                Lift(sim, b);
                b.Raised = true;
            }
            else
            {
                if (!Lay(sim, b)) continue; // its gap filled with something meanwhile
                b.Raised = false;
            }
            Version++;
        }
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

    private static bool Lay(ColonySim sim, Drawbridge b)
    {
        foreach (var d in b.Span())
            if (sim.World.Get(d) != TileType.Air) return false;
        foreach (var d in b.Span())
        {
            sim.World.Set(d, TileType.Deck);
            sim.World.SetFloor(d, 1); // plank boards
        }
        return true;
    }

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
        foreach (var b in _all) h = h * 1000003 + b.Id * 31L + b.Hinge.X * 7 + b.Hinge.Y * 13 + b.Hinge.Z * 3 + b.Facing * 5 + b.Length * 17 + (b.Raised ? 1 : 0) + (b.WantRaised ? 2 : 0);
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
        }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _all.Clear();
        _next = r.ReadInt32();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var b = new Drawbridge { Id = r.ReadInt32(), Faction = r.ReadInt32(), Hinge = Net.SnapIO.ReadPos(r), Facing = r.ReadByte(), Length = r.ReadByte() };
            b.Raised = r.ReadBoolean();
            b.WantRaised = r.ReadBoolean();
            _all.Add(b);
        }
        Version++;
    }
}
