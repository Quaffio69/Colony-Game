using System;
using System.Diagnostics;

namespace ColonyGame;

/// <summary>
/// Dev timing: the ms each big view spends in its _Process, summed since the start. The stutter log (--stutter-log) prints
/// what each took in a slow frame, so a hitch names its view. A view starts its _Process with
/// <c>using var _viewTime = FrameTimes.Time(FrameTimes.World);</c> (a struct: nothing allocated).
/// </summary>
public static class FrameTimes
{
    public const int World = 0, Flora = 1, Water = 2, Land = 3, Cover = 4, Folk = 5, Colonists = 6;
    public static readonly string[] Names = { "world", "flora", "water", "land", "cover", "folk", "colonists" };
    public static readonly double[] Ms = new double[Names.Length];

    public readonly struct Scope : IDisposable
    {
        private readonly int _view;
        private readonly long _start;
        public Scope(int view) { _view = view; _start = Stopwatch.GetTimestamp(); }
        public void Dispose() => Ms[_view] += (Stopwatch.GetTimestamp() - _start) * 1000.0 / Stopwatch.Frequency;
    }

    public static Scope Time(int view) => new(view);
}
