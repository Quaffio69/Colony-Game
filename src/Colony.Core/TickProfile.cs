using System.Diagnostics;

namespace Colony.Core;

/// <summary>
/// Dev measurement of where a tick's time goes (<see cref="ColonySim.Profile"/>): wall-clock milliseconds summed per phase of
/// <see cref="ColonySim.Step"/>, and each phase's worst single tick (the hitches). Only ever read by tools and the bench;
/// nothing in the sim decides by it (determinism).
/// </summary>
public sealed class TickProfile
{
    public static readonly string[] Names =
    [
        "water wait", "commands", "waterworks", "farms", "conveyors", "regrowth", "reforestation", "events", "rooms",
        "connectivity", "job board", "colonists", "talk", "housing", "society", "folk", "guilds", "migration", "civs", "relics",
        "sky", "water begin", "water interest", "evict",
    ];

    public readonly double[] Ms = new double[Names.Length];
    /// <summary>Each phase's dearest single tick (ms) and the tick it was.</summary>
    public readonly double[] Max = new double[Names.Length];
    public readonly long[] MaxAt = new long[Names.Length];
    private readonly double[] _cur = new double[Names.Length];
    public long Ticks;
    private long _at;

    internal void Start() => _at = Stopwatch.GetTimestamp();

    /// <summary>Books the time since the last mark to phase <paramref name="phase"/>.</summary>
    internal void Mark(int phase)
    {
        long now = Stopwatch.GetTimestamp();
        _cur[phase] += (now - _at) * 1000.0 / Stopwatch.Frequency;
        _at = now;
    }

    /// <summary>Ends a tick: its phases go into the totals and the worst.</summary>
    internal void End(long tick)
    {
        for (int i = 0; i < _cur.Length; i++)
        {
            Ms[i] += _cur[i];
            if (_cur[i] > Max[i]) { Max[i] = _cur[i]; MaxAt[i] = tick; }
            _cur[i] = 0;
        }
        Ticks++;
    }

    public void Clear()
    {
        System.Array.Clear(Ms);
        System.Array.Clear(Max);
        Ticks = 0;
    }

    /// <summary>Phases costing at least 0.01 ms a tick, dearest first ("civs 4.10, ..."), then any whose worst tick took 4+ ms.</summary>
    public string Report()
    {
        if (Ticks == 0) return "no ticks";
        var order = new int[Ms.Length];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        System.Array.Sort(order, (a, b) => Ms[b].CompareTo(Ms[a]));
        double total = 0;
        foreach (double m in Ms) total += m;
        var sb = new System.Text.StringBuilder($"{total / Ticks:0.00} ms a tick over {Ticks}:");
        foreach (int i in order)
            if (Ms[i] / Ticks >= 0.01) sb.Append($" {Names[i]} {Ms[i] / Ticks:0.00},");
        sb.Length--;
        string worst = "";
        for (int i = 0; i < Max.Length; i++)
            if (Max[i] >= 4) worst += $" {Names[i]} {Max[i]:0.0} (tick {MaxAt[i]}),";
        if (worst.Length > 0) sb.Append("; worst ticks:").Append(worst.TrimEnd(','));
        return sb.ToString();
    }
}
