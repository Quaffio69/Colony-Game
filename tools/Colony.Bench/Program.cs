// Headless simulation stress benchmark. Run in Release:
//   dotnet run -c Release --project tools/Colony.Bench -- [size=1024] [colonists=20] [ticks=6000]
// Generates a size x size x 384 world, designates a mix of unreachable work (buried under the map
// centre, scattered across the surface) and reachable work (a pit and a staircase by the colony), then steps
// the sim and reports per-phase tick costs. Watch "max" for hitches and "avg" for steady-state cost.
using System.Diagnostics;
using Colony.Core;
using Colony.Core.Navigation;
using Colony.Core.Procedural;
using Colony.Core.World;

if (args.Length > 0 && args[0] == "faces")
{
    // Faces in words (docs/design/people.md, Faces; the portraits are drawn by the game: --faces): dotnet run --project tools/Colony.Bench -- faces [look=dwarves] [count=6] [from=0] [salt hex]
    string flook = args.Length > 1 ? args[1] : "dwarves";
    int fcount = args.Length > 2 ? int.Parse(args[2]) : 6, ffrom = args.Length > 3 ? int.Parse(args[3]) : 0;
    long fsalt = args.Length > 4 ? Convert.ToInt64(args[4], 16) : 0xFACE5; // (the --faces sheets' salt)
    for (int i = ffrom; i < ffrom + fcount; i++)
    {
        var face = Colony.Core.Agents.Faces.Of(Colony.Core.Agents.Faces.Roll(fsalt, i, 0), flook);
        Console.WriteLine($"#{i}: {face.Describe(Colony.Core.Industry.Catalog.Races.First(r => r.Look == flook).Colonist)}");
    }
    return;
}

if (args.Length > 0 && args[0] == "seas")
{
    // How much of a world is sea for each Seas option, over many seeds (SeaFit's bands come from this), and how long a
    // landform takes to build. dotnet run -c Release --project tools/Colony.Bench -- seas [size=1024] [seeds=40]
    int ssize = args.Length > 1 ? int.Parse(args[1]) : 1024, scount = args.Length > 2 ? int.Parse(args[2]) : 40;
    foreach (var oceans in new[] { Oceans.Coasts, Oceans.Seas, Oceans.Islands })
    {
        var shares = new List<float>();
        var sclock = Stopwatch.StartNew();
        for (int k = 1; k <= scount; k++)
            shares.Add(Landform.Build(new WorldGenSettings(k * 7919, ssize, ssize, 384) { Shape = WorldShape.Default with { Oceans = oceans } }).SeaShare);
        shares.Sort();
        float P(float q) => shares[Math.Min(shares.Count - 1, (int)(q * shares.Count))];
        var band = SeaFit.Band(WorldShape.Default with { Oceans = oceans })!.Value;
        int inBand = shares.Count(v => SeaFit.Miss(band, v) == 0);
        Console.WriteLine($"{oceans,-8} sea share min {shares[0]:0.00} p10 {P(0.1f):0.00} p25 {P(0.25f):0.00} median {P(0.5f):0.00} p75 {P(0.75f):0.00} p90 {P(0.9f):0.00} max {shares[^1]:0.00}; " +
                          $"band {band.Min:0.00}-{band.Max:0.00} keeps {inBand}/{shares.Count}; {sclock.ElapsedMilliseconds / scount} ms a landform");
    }
    return;
}

if (args.Length > 0 && args[0] == "gen")
{
    // World generation as the game makes it (civilizations included): each stage's time and the state hash, which an
    // optimization of generation must leave unchanged. dotnet run -c Release --project tools/Colony.Bench -- gen [size=2048] [seed=12345]
    int gsize = args.Length > 1 ? int.Parse(args[1]) : 2048, gseed = args.Length > 2 ? int.Parse(args[2]) : 12345;
    int gticks = args.Length > 3 ? int.Parse(args[3]) : 0;
    var gclock = Stopwatch.StartNew();
    // Memory per step: a sampler notes the most the process held (and the managed heap) while each step ran.
    var gprog = new WorldGenProgress();
    var peaks = new List<(string Title, long Ws, long Heap)>();
    bool sampling = true;
    var sampler = new Thread(() =>
    {
        while (Volatile.Read(ref sampling))
        {
            string title = gprog.Title;
            long ws = Environment.WorkingSet, heap = GC.GetTotalMemory(false);
            lock (peaks)
            {
                if (peaks.Count == 0 || peaks[^1].Title != title) peaks.Add((title, ws, heap));
                else peaks[^1] = (title, Math.Max(ws, peaks[^1].Ws), Math.Max(heap, peaks[^1].Heap));
            }
            Thread.Sleep(50);
        }
    }) { IsBackground = true };
    sampler.Start();
    var gset = new Colony.Core.Net.GameSettings(gseed, gsize, gsize, 384, 7, 1) { Civs = Colony.Core.Civs.CivSettings.Default };
    var gsim = gset.Create(settleWaterInBackground: false, gprog);
    Volatile.Write(ref sampling, false);
    sampler.Join();
    Console.WriteLine($"{gsize}: {gclock.ElapsedMilliseconds} ms: {gsim.StartupReport}");
    foreach (var (title, ws, heap) in peaks) Console.WriteLine($"  {ws / 1048576,6} MB process, {heap / 1048576,6} MB heap  {title}");
    Console.WriteLine($"state hash {Colony.Core.Net.StateHash.Compute(gsim):X16}, process {Environment.WorkingSet / 1048576} MB, peak {System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MB");
    if (gticks > 0)
    {
        // Then play: a change meant to keep the sim exact must leave this hash alone too (save and load it halfway as well).
        for (int t = 0; t < gticks / 2; t++) gsim.Step();
        var gload = Colony.Core.Net.Snapshot.Load(Colony.Core.Net.Snapshot.Take(gsim, gset));
        for (int t = gticks / 2; t < gticks; t++) { gsim.Step(); gload.Step(); }
        Console.WriteLine($"after {gticks} ticks: state hash {Colony.Core.Net.StateHash.Compute(gsim):X16}, loaded halfway {Colony.Core.Net.StateHash.Compute(gload):X16}");
    }
    return;
}

if (args.Length > 0 && args[0] == "genprint")
{
    // A new world exactly as the game makes it from the menu (generate, let go of what nobody is near, compact the heap),
    // with the time and memory of each step, then a fingerprint of everything in it: every chunk's tiles and extras, the
    // whole snapshot (water, flora, civilizations, colonists...), connectivity, the terrain maps, and the state hash after
    // play with a save and load halfway. An optimization of generation must leave every part of the fingerprint alone.
    // dotnet run -c Release --project tools/Colony.Bench -- genprint [size=2048] [seed=12345] [ticks=600]
    int psize = args.Length > 1 ? int.Parse(args[1]) : 2048, pseed = args.Length > 2 ? int.Parse(args[2]) : 12345;
    int pticks = args.Length > 3 ? int.Parse(args[3]) : 600;
    var pclock = Stopwatch.StartNew();
    var pprog = new WorldGenProgress();
    var ppeaks = new List<(string Title, long Ws, long Heap, long At)>();
    bool psampling = true;
    var psampler = new Thread(() =>
    {
        while (Volatile.Read(ref psampling))
        {
            string title = pprog.Title;
            long ws = Environment.WorkingSet, heap = GC.GetTotalMemory(false);
            lock (ppeaks)
            {
                if (ppeaks.Count == 0 || ppeaks[^1].Title != title) ppeaks.Add((title, ws, heap, pclock.ElapsedMilliseconds));
                else ppeaks[^1] = (title, Math.Max(ws, ppeaks[^1].Ws), Math.Max(heap, ppeaks[^1].Heap), ppeaks[^1].At);
            }
            Thread.Sleep(25);
        }
    }) { IsBackground = true };
    psampler.Start();
    if (Environment.GetEnvironmentVariable("COLONY_PROBE") is { } probeAt)
    {
        var probeSteps = probeAt.Split(',').Select(int.Parse).ToHashSet();
        ColonySim.SettleProbe = (sim, i) =>
        {
            if (!probeSteps.Contains(i)) return;
            Console.WriteLine($"PROBE step {i}: live {GC.GetTotalMemory(true) >> 20} MB; water {sim.Water.MemoryByState()}");
            Console.WriteLine("PIPES " + sim.Water.PipeStats()); if (Environment.GetEnvironmentVariable("COLONY_WALK") != null) HeapWalk.Print(sim, "sim");
        };
    }
    var pset = new Colony.Core.Net.GameSettings(pseed, psize, psize, 384, 7, 1) { Civs = Colony.Core.Civs.CivSettings.Default };
    var psim = pset.Create(settleWaterInBackground: false, pprog, finishProgress: false);
    long builtMs = pclock.ElapsedMilliseconds;
    Console.WriteLine($"  made: {psim.World.EvictedChunks} chunks evicted, {psim.World.Restores} brought back");
    if (Environment.GetEnvironmentVariable("COLONY_WALKEND") != null) { Console.WriteLine($"WALK made: live {GC.GetTotalMemory(true) >> 20} MB"); HeapWalk.Print(psim, "sim", 18); }
    pprog.Step("(letting go of far land)", "", 1, 1);
    var trim = Stopwatch.StartNew();
    psim.LetGoOfFar();
    long trimMs = trim.ElapsedMilliseconds;
    if (Environment.GetEnvironmentVariable("COLONY_WALKEND") != null) { Console.WriteLine($"WALK let go: live {GC.GetTotalMemory(true) >> 20} MB"); HeapWalk.Print(psim, "sim", 18); }
    pprog.Step("(compacting)", "", 1, 1);
    var compact = Stopwatch.StartNew();
    System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
    GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    long compactMs = compact.ElapsedMilliseconds, totalMs = pclock.ElapsedMilliseconds;
    Volatile.Write(ref psampling, false);
    psampler.Join();
    long peakWs = Process.GetCurrentProcess().PeakWorkingSet64;
    Console.WriteLine($"{psize} seed {pseed}: built {builtMs} ms, let go {trimMs} ms ({psim.World.EvictedChunks} chunks evicted), compacted {compactMs} ms; total {totalMs} ms");
    Console.WriteLine($"  {psim.StartupReport}");
    for (int k = 0; k < ppeaks.Count; k++)
    {
        var (title, ws, heap, at) = ppeaks[k];
        long until = k + 1 < ppeaks.Count ? ppeaks[k + 1].At : totalMs;
        Console.WriteLine($"  {ws / 1048576,6} MB process, {heap / 1048576,6} MB heap, {until - at,7} ms  {title}");
    }
    using (var me = Process.GetCurrentProcess())
        Console.WriteLine($"MEMORY peak {peakWs / 1048576} MB process, {me.PeakPagedMemorySize64 / 1048576} MB committed; opened at {Environment.WorkingSet / 1048576} MB process, {me.PrivateMemorySize64 / 1048576} MB committed, {GC.GetTotalMemory(false) / 1048576} MB managed; TIME {totalMs} ms");

    if (pticks < 0) return; // (memory and time only: the fingerprint brings every chunk back)
    // The fingerprint.
    static ulong MixBytes(ulong h, ReadOnlySpan<byte> bytes)
    {
        var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ulong>(bytes);
        foreach (ulong v in words) { h ^= v; h *= 0x9E3779B97F4A7C15UL; h ^= h >> 31; }
        for (int i = words.Length * 8; i < bytes.Length; i++) { h ^= bytes[i]; h *= 0x100000001B3UL; }
        h ^= (ulong)bytes.Length; h *= 0xff51afd7ed558ccdUL; h ^= h >> 33;
        return h;
    }
    static ulong Of<T>(T[] a) where T : unmanaged => OfSpan<T>(a);
    static ulong OfSpan<T>(Span<T> a) where T : unmanaged => MixBytes(17, System.Runtime.InteropServices.MemoryMarshal.AsBytes(a));
    var t = psim.Terrain!;
    ulong terrainPrint = OfSpan(t.Surface.AsSpan()) ^ OfSpan(t.Water.AsSpan()) * 3 ^ OfSpan(t.Kind.AsSpan()) * 5 ^ OfSpan(t.WaterDistance.AsSpan()) * 7;
    ulong navPrint = psim.Connectivity.Fingerprint();
    ulong statePrint = Colony.Core.Net.StateHash.Compute(psim);
    var fclock = Stopwatch.StartNew();
    var chunkPrints = new ulong[psim.World.Chunks.Count];
    Parallel.For(0, chunkPrints.Length, () => new MemoryStream(8192), (i, _, ms) =>
    {
        ms.SetLength(0);
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) psim.World.Chunks[i].SnapSave(w);
        chunkPrints[i] = MixBytes((ulong)i, ms.GetBuffer().AsSpan(0, (int)ms.Length));
        return ms;
    }, _ => { });
    ulong chunksPrint = Of(chunkPrints);
    ulong snapPrint = MixBytes(23, Colony.Core.Net.Snapshot.Take(psim, pset));
    Console.WriteLine($"PRINT terrain {terrainPrint:X16} chunks {chunksPrint:X16} nav {navPrint:X16} state {statePrint:X16} snapshot {snapPrint:X16} ({fclock.ElapsedMilliseconds} ms)");
    if (pticks > 0)
    {
        for (int k = 0; k < pticks / 2; k++) psim.Step();
        var pload = Colony.Core.Net.Snapshot.Load(Colony.Core.Net.Snapshot.Take(psim, pset));
        for (int k = pticks / 2; k < pticks; k++) { psim.Step(); pload.Step(); }
        Console.WriteLine($"PLAY after {pticks} ticks: state {Colony.Core.Net.StateHash.Compute(psim):X16}, loaded halfway {Colony.Core.Net.StateHash.Compute(pload):X16}, snapshot {MixBytes(29, Colony.Core.Net.Snapshot.Take(psim, pset)):X16}");
    }
    return;
}

if (args.Length > 0 && args[0] == "map")
{
    WorldMaps.Run(args);
    return;
}

if (args.Length > 0 && args[0] == "wildlife")
{
    // The land animals: -- wildlife [size=512] [days=12] [seed=7] [trace file]. Makes a world, runs its days and reports
    // each day what lives round the colony (by kind and what they are doing), the hunts and kills, what struck colonists,
    // and the ravagers that came. With a file, every arrival, flight, hunt, fight, blow and kill is written there.
    int wsize = args.Length > 1 ? int.Parse(args[1]) : 512;
    int wdays = args.Length > 2 ? int.Parse(args[2]) : 12;
    int wseed = args.Length > 3 ? int.Parse(args[3]) : 7;
    using var trace = args.Length > 4 ? new StreamWriter(args[4]) : null;
    var ws = new Colony.Core.Net.GameSettings(wseed, wsize, wsize, 384, 7, 1);
    var ww = Stopwatch.StartNew();
    var wsim = ws.Create();
    Console.WriteLine($"World {wsize}² seed {wseed} in {ww.ElapsedMilliseconds} ms; landing in {Colony.Core.Procedural.Biomes.Name(Colony.Core.Nature.Wildlife.BiomeAt(wsim, wsim.Colonists[0].Position.X, wsim.Colonists[0].Position.Y))}");
    var lines = new Dictionary<string, int>();
    wsim.Wildlife.Trace = s =>
    {
        trace?.WriteLine(s);
        foreach (var key in new[] { "came to", "runs from", "hunt", "gives up the chase", "was killed by", "strikes", "fights", "wandered off", "leaves", "charges" })
            if (s.Contains(key)) lines[key] = lines.GetValueOrDefault(key) + 1;
    };
    double wms = 0, wworst = 0;
    var events0 = 0;
    bool wdebug = Environment.GetEnvironmentVariable("WILD_DEBUG") == "1"; // where each ravager pack is, every 400 ticks
    for (int d = 1; d <= wdays; d++)
    {
        for (int i = 0; i < Colony.Core.Balance.Day; i++)
        {
            var tw = Stopwatch.StartNew();
            wsim.Step();
            double ms = tw.Elapsed.TotalMilliseconds;
            wms += ms;
            wworst = Math.Max(wworst, ms);
            if (wdebug && i % 400 == 0)
                foreach (var a in wsim.Wildlife.All.Where(a => a.Kind.IsRavager && a.Leads))
                    Console.WriteLine($"        R {a.Kind.Id} {a.Position} {a.Mode} home {a.Home} goal {a.Goal} stuck {a.Stuck} comp {wsim.Connectivity.ComponentOf(a.Position)} vs colonist comp {wsim.Connectivity.ComponentOf(wsim.Colonists[0].Position)} at {wsim.Colonists[0].Position}");
        }
        var all = wsim.Wildlife.All;
        Console.WriteLine($"day {d,2}: {all.Count} animals in {all.Count(a => a.Leads)} groups; colonists {wsim.Colonists.Count(c => !c.IsMachine)} ({wsim.Colonists.Count(c => c.Downed)} down, {wsim.Deaths} dead); slain by colonists {wsim.Wildlife.Slain}, by predators {wsim.Wildlife.Kills}");
        Console.WriteLine("        " + string.Join(", ", all.GroupBy(a => a.Kind.Name).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} {g.Key.ToLowerInvariant()}")));
        Console.WriteLine("        doing: " + string.Join(", ", all.GroupBy(a => a.Mode).OrderBy(g => g.Key).Select(g => $"{g.Key.ToString().ToLowerInvariant()} {g.Count()}")));
        var roam = wsim.Wildlife.Roamers;
        Console.WriteLine($"        roaming: {roam.Count} groups ({roam.Count(r => r.Out)} out, {roam.Count(r => r.Kind.IsRavager)} ravager, {roam.Count(r => r.Drawn >= 0)} drawn), {roam.Sum(r => r.Count)} head; scent {wsim.Wildlife.ScentOf(0):0.00}");
        foreach (var e in wsim.Events.Skip(events0)) if (e.Kind is EventKind.Raid or EventKind.Attack or EventKind.Downed or EventKind.Death || e.Text.Contains("sighted") || e.Text.Contains("glutted") || e.Text.Contains("bloodied") || e.Text.Contains("driven off") || e.Text.Contains("gave up")) Console.WriteLine($"        ! {e.Text}");
        events0 = wsim.Events.Count;
    }
    Console.WriteLine("events: " + string.Join(", ", lines.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} {kv.Value}")));
    Console.WriteLine($"tick cost: avg {wms / (wdays * Colony.Core.Balance.Day):0.000} ms, worst {wworst:0.0} ms");
    return;
}

if (args.Length > 0 && args[0] == "civs")
{
    // Computer-run peoples: -- civs [size=1024] [days=150] [count=3] [difficulty=normal] [wild=4]. Makes the world with no
    // head start, then runs their days and reports each civilization every 10 days (sites, ranks, folk) and the cost.
    int csize = args.Length > 1 ? int.Parse(args[1]) : 1024;
    int cdays = args.Length > 2 ? int.Parse(args[2]) : 150;
    int ccount = args.Length > 3 ? int.Parse(args[3]) : 3;
    var diff = args.Length > 4 ? Enum.Parse<Colony.Core.Civs.CivDifficulty>(args[4], true) : Colony.Core.Civs.CivDifficulty.Normal;
    int cwild = args.Length > 5 ? int.Parse(args[5]) : 4;
    var cs = new Colony.Core.Net.GameSettings(7, csize, csize, 384, 7, 1) { Civs = new Colony.Core.Civs.CivSettings(ccount, diff, Colony.Core.Civs.CivHistory.None, cwild) };
    var cw = Stopwatch.StartNew();
    var csim = cs.Create();
    Console.WriteLine($"World {csize}² with {ccount} civilizations ({diff}) in {cw.ElapsedMilliseconds} ms: {csim.StartupReport}");
    double worst = 0, spent = 0;
    for (int d = 1; d <= cdays; d++)
    {
        var dw = Stopwatch.StartNew();
        csim.Civs.RunDay(csim, live: false);
        double ms = dw.Elapsed.TotalMilliseconds;
        spent += ms;
        worst = Math.Max(worst, ms);
        if (d % 10 != 0) continue;
        Console.WriteLine($"day {d,3}: " + string.Join(" | ", csim.Civs.All.Select(c =>
            $"{c.Name[..Math.Min(18, c.Name.Length)]}: {c.Sites.Count} sites, ranks {string.Join("/", c.Sites.Select(s => s.Rank(csim)))}, folk {c.FolkCount(csim)}")));
    }
    foreach (var c in csim.Civs.All)
        foreach (var s in c.Sites)
        {
            var h = s.Heart(csim);
            Console.WriteLine($"  {s.Name}: halls {s.Halls(csim).Count}, fields {s.Count(Colony.Core.Civs.CivWorkKind.Field)}, workshops {s.Count(Colony.Core.Civs.CivWorkKind.Workshop)}, yards {s.Count(Colony.Core.Civs.CivWorkKind.Yard)} ({s.Goods.Count} piles), stuck {s.Stuck} (day {s.StuckDay}), labour {s.Labour:0.0}, industry {s.Industry:0}, heart {h?.Type.Id} cells {h?.Cells.Count} z {h?.Cells.Min(q => q.Z)}..{h?.Cells.Max(q => q.Z)} stations {h?.Count(Colony.Core.Industry.PartRole.Machine)} made {h?.Made} store {h?.Store}");
        }
    Console.WriteLine($"civilization days: {spent / cdays:0.0} ms average, {worst:0.0} ms worst");
    return;
}

if (args.Length > 0 && args[0] == "snapshot")
{
    // Snapshot cost on a real map: settle + write, size, load, and a check that the copy matches.
    //   dotnet run -c Release --project tools/Colony.Bench -- snapshot [size=2048] [ticks=2000]
    int ssize = args.Length > 1 ? int.Parse(args[1]) : 2048;
    int sticks = args.Length > 2 ? int.Parse(args[2]) : 2000;
    var settings = new Colony.Core.Net.GameSettings(12345, ssize, ssize, 384, 7, 2);
    var clock = Stopwatch.StartNew();
    var ssim = settings.Create();
    Console.WriteLine($"generate {clock.ElapsedMilliseconds} ms");
    var shome = ssim.Colonists[0].Position;
    ssim.Commands.Execute(new Colony.Core.Commands.DesignatePlants(Colony.Core.Orders.DesignationKind.Chop, shome.X - 40, shome.Y - 40, shome.X + 40, shome.Y + 40));
    ssim.Commands.Execute(new Colony.Core.Commands.DesignateBox(shome.Offset(3, -3, -1), shome.Offset(9, 3, -4), Colony.Core.Orders.DesignationKind.Dig));
    for (int i = 0; i < sticks; i++) ssim.Step();
    // As play leaves it: far water packed and far land evicted (a save reads them back, which once took minutes on 2048).
    clock.Restart();
    ssim.LetGoOfFar();
    Console.WriteLine($"let go of far {clock.ElapsedMilliseconds} ms");
    clock.Restart();
    var data = Colony.Core.Net.Snapshot.Take(ssim, settings);
    Console.WriteLine($"take (settle + write) {clock.ElapsedMilliseconds} ms, {data.Length / 1024} KB: {Colony.Core.Net.Snapshot.LastWriteTimings}");
    clock.Restart();
    var copy = Colony.Core.Net.Snapshot.Load(data);
    Console.WriteLine($"load {clock.ElapsedMilliseconds} ms: {Colony.Core.Net.Snapshot.LastTimings}");
    bool same = Colony.Core.Net.StateHash.Compute(ssim) == Colony.Core.Net.StateHash.Compute(copy);
    for (int i = 0; i < 400; i++) { ssim.Step(); copy.Step(); }
    same &= Colony.Core.Net.StateHash.Compute(ssim) == Colony.Core.Net.StateHash.Compute(copy);
    Console.WriteLine(same ? "copy matches (and after 400 more ticks)" : "COPY DIFFERS");
    return;
}

if (args.Length > 0 && args[0] == "flood")
{
    // Flooding check: dotnet run -c Release --project tools/Colony.Bench -- flood [size] [ticks]. Counts water standing
    // on land columns (outside the river and lake beds the terrain carved) inside the simulated area, over time.
    int fsize = args.Length > 1 ? int.Parse(args[1]) : 1024, fticks = args.Length > 2 ? int.Parse(args[2]) : 12000;
    var fs = ColonySim.Generate(new WorldGenSettings(12345, fsize, fsize, fsize == 512 ? 160 : 384), Environment.GetEnvironmentVariable("FLOOD_ALL") is null ? 7 : 0);
    var t = fs.Terrain!;
    for (int tick = 1; tick <= fticks; tick++)
    {
        fs.Step();
        if (Environment.GetEnvironmentVariable("FLOOD_WATCH") is { } watch && tick % 500 == 0)
        {
            var wp = watch.Split(',');
            int wx = int.Parse(wp[0]), wy = int.Parse(wp[1]);
            var line = new System.Text.StringBuilder($"  t{tick}:");
            for (int x = wx - 30; x <= wx + 30; x += 3)
            {
                int i = wy * fsize + x, s = t.Surface[i], top = s;
                while (top < 383 && fs.Water.MassAt(x, wy, top + 1) >= Colony.Core.Fluids.Water.Full / 4) top++;
                line.Append($" {(t.Kind[i] == SurfaceKind.RiverBed ? 'R' : t.Kind[i] == SurfaceKind.LakeBed ? 'K' : '.')}{s % 100}+{top - s}");
            }
            Console.WriteLine(line);
        }
        if (tick % (fticks / 8) != 0 && tick != 1) continue;
        int flooded = 0, wet = 0, films = 0;
        for (int y = 0; y < fsize; y++)
        for (int x = 0; x < fsize; x++)
        {

            { int fi = y * fsize + x; if (t.Kind[fi] == SurfaceKind.Land && fs.Water.MassAt(x, y, t.Surface[fi] + 1) >= 20) films++; }
            int i = y * fsize + x, s = t.Surface[i];
            bool any = false;
            for (int z = s + 1; z <= Math.Min(383, s + 6); z++)
                if (fs.Water.MassAt(x, y, z) >= Colony.Core.Fluids.Water.Full / 4) { any = true; break; }
            if (!any) continue;
            wet++;
            if (t.Kind[i] == SurfaceKind.Land && t.Water[i] == 0) flooded++;
        }
        var fillHist = new int[11];
        for (int y = 0; y < fsize; y++)
        for (int x = 0; x < fsize; x++)
        {
            int i = y * fsize + x;
            if (t.Kind[i] != SurfaceKind.RiverBed) continue;
            fillHist[Math.Min(10, fs.Water.MassAt(x, y, t.Surface[i] + t.Water[i]) / 100)]++;
        }
        Console.WriteLine($"  river top cells by tenths full: {string.Join(" ", fillHist)}");
        Console.WriteLine($"tick {tick}: {wet} wet columns, {flooded} of them on land (flooded), {films} land columns with a film; drained {fs.Water.Drained / 1000} cells; total {fs.Water.Total() / 1000}, sourced {fs.Water.Sourced / 1000}, evaporated {fs.Water.Evaporated / 1000}, balance {(fs.Water.Total() + fs.Water.Drained + fs.Water.Evaporated - fs.Water.Sourced) / 1000}");
    }
    // Where: flooded columns per 32x32 block, the worst first, with the distance to the nearest carved water.
    var blocks = new Dictionary<(int, int), (int N, int MinDist, int X, int Y)>();
    for (int y = 0; y < fsize; y++)
    for (int x = 0; x < fsize; x++)
    {
        int i = y * fsize + x, s = t.Surface[i];
        if (t.Kind[i] != SurfaceKind.Land || t.Water[i] != 0) continue;
        if (fs.Water.MassAt(x, y, s + 1) < Colony.Core.Fluids.Water.Full / 4) continue;
        var k = (x >> 5, y >> 5);
        var b = blocks.TryGetValue(k, out var have) ? have : (N: 0, MinDist: 999, X: x, Y: y);
        blocks[k] = (b.N + 1, Math.Min(b.MinDist, t.WaterDistance[i]), b.X, b.Y);
    }
    foreach (var (k, b) in blocks.OrderByDescending(kv => kv.Value.N).Take(8))
        Console.WriteLine($"  block {k}: {b.N} flooded, nearest carved water {b.MinDist} tiles, e.g. ({b.X},{b.Y})");
    if (Environment.GetEnvironmentVariable("FLOOD_TRACE") is { } trace)
    {
        var tp = trace.Split(',');
        int sx0 = int.Parse(tp[0]), sy0 = int.Parse(tp[1]);
        // Nearest river tile, then BFS over river tiles to an outlet (map edge, lake or frozen area).
        int start = -1, best = int.MaxValue;
        for (int y = sy0 - 8; y <= sy0 + 8; y++) for (int x = sx0 - 8; x <= sx0 + 8; x++)
            if (t.Kind[y * fsize + x] == SurfaceKind.RiverBed && (x - sx0) * (x - sx0) + (y - sy0) * (y - sy0) < best) { best = (x - sx0) * (x - sx0) + (y - sy0) * (y - sy0); start = y * fsize + x; }
        var from = new Dictionary<int, int> { [start] = -1 };
        var q = new Queue<int>(); q.Enqueue(start); int end = -1;
        while (q.TryDequeue(out int c) && end < 0)
        {
            int qx = c % fsize, qy = c / fsize;
            for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
            {
                if ((dx != 0) == (dy != 0)) continue;
                int nx = qx + dx, ny = qy + dy, n = ny * fsize + nx;
                if (nx < 0 || ny < 0 || nx >= fsize || ny >= fsize || from.ContainsKey(n)) continue;
                if (t.Kind[n] != SurfaceKind.Land && (nx == 0 || ny == 0 || nx == fsize - 1 || ny == fsize - 1)) { from[n] = c; end = n; break; }
                if (t.Kind[n] == SurfaceKind.Land) continue;
                from[n] = c; q.Enqueue(n);
            }
        }
        var path = new List<int>();
        for (int p = end; p >= 0; p = from[p]) path.Add(p);
        path.Reverse();
        Console.WriteLine($"  path of {path.Count} tiles to {(end < 0 ? "nowhere" : t.Kind[end] == SurfaceKind.LakeBed ? "a lake" : "the edge")}:");
        var sb2 = new System.Text.StringBuilder();
        for (int k = 0; k < path.Count; k += Math.Max(1, path.Count / 40))
        {
            int p = path[k], x = p % fsize, y = p / fsize, s = t.Surface[p], top = s;
            while (top < 383 && fs.Water.MassAt(x, y, top + 1) >= Colony.Core.Fluids.Water.Full / 4) top++;
            sb2.Append($" {(t.Kind[p] == SurfaceKind.LakeBed ? 'K' : 'R')}{t.Surface[p] + t.Water[p]}/{top}");
        }
        Console.WriteLine($"  carved top / water top along it:{sb2}");
    }
    if (Environment.GetEnvironmentVariable("FLOOD_MAP") is { } fmap)
    {
        // Every 3rd column: kind letter and water level % 100 (land: height % 100, '*' if water stands on it).
        var mp2 = fmap.Split(',');
        int ax = int.Parse(mp2[0]), ay = int.Parse(mp2[1]);
        for (int y = ay - 45; y <= ay + 45; y += 3)
        {
            var line = new System.Text.StringBuilder();
            for (int x = ax - 75; x <= ax + 75; x += 3)
            {
                if (x < 0 || y < 0 || x >= fsize || y >= fsize) { line.Append("    "); continue; }
                int i = y * fsize + x, top = t.Surface[i] + t.Water[i];
                bool wetLand = t.Kind[i] == SurfaceKind.Land && fs.Water.MassAt(x, y, t.Surface[i] + 1) >= 100;
                char k = t.Kind[i] == SurfaceKind.RiverBed ? 'R' : t.Kind[i] == SurfaceKind.LakeBed ? 'K' : wetLand ? '*' : '.';
                line.Append($"{k}{top % 100,2} ");
            }
            Console.WriteLine(line);
        }
    }
    if (Environment.GetEnvironmentVariable("FLOOD_MASS") is { } fm)
    {
        // Per column: kind, water level (or land height) % 100, and the mass in the top water cell / the cell above it.
        var mp = fm.Split(',');
        int mx0 = int.Parse(mp[0]), my0 = int.Parse(mp[1]);
        for (int y = my0 - 6; y <= my0 + 6; y++)
        {
            var line = new System.Text.StringBuilder();
            for (int x = mx0 - 9; x <= mx0 + 9; x++)
            {
                int i = y * fsize + x, top = t.Surface[i] + t.Water[i];
                char kind = t.Kind[i] == SurfaceKind.RiverBed ? 'R' : t.Kind[i] == SurfaceKind.LakeBed ? 'K' : '.';
                int below = t.Kind[i] == SurfaceKind.Land ? fs.Water.MassAt(x, y, top + 1) : fs.Water.MassAt(x, y, top);
                line.Append($"{kind}{top % 100,2}:{below,4}/{fs.Water.MassAt(x, y, top + 1 + (t.Kind[i] == SurfaceKind.Land ? 1 : 0)),3} ");
            }
            Console.WriteLine(line);
        }
    }
    if (Environment.GetEnvironmentVariable("FLOOD_AT") is { } at)
    {
        var parts = at.Split(',');
        int cx0 = int.Parse(parts[0]), cy0 = int.Parse(parts[1]);
        for (int y = cy0 - 8; y <= cy0 + 8; y++)
        {
            var line = new System.Text.StringBuilder();
            for (int x = cx0 - 20; x <= cx0 + 20; x++)
            {
                int i = y * fsize + x, s = t.Surface[i];
                int top = s;
                while (top < 383 && fs.Water.MassAt(x, y, top + 1) >= Colony.Core.Fluids.Water.Full / 4) top++;
                char kind = t.Kind[i] == SurfaceKind.RiverBed ? 'R' : t.Kind[i] == SurfaceKind.LakeBed ? 'K' : '.';
                line.Append($"{kind}{s % 100,2}{(top > s ? (top - s).ToString() : " ")} ");
            }
            Console.WriteLine(line);
        }
    }
    var spawn = fs.Colonists[0].Position;
    Console.WriteLine($"  colony at ({spawn.X},{spawn.Y}); springs: {fs.Water.Springs.Count}");
    return;
}

if (args.Length > 0 && args[0] == "regen")
{
    // Chunk regeneration speed: dotnet run -c Release --project tools/Colony.Bench -- regen [size]
    int rs = args.Length > 1 ? int.Parse(args[1]) : 2048;
    var rsim = ColonySim.Generate(new WorldGenSettings(12345, rs, rs, 384), 7);
    for (int i = 0; i < 8; i++) rsim.Step();
    rsim.EvictFar(all: true);
    int ev = rsim.World.EvictedChunks;
    var rc = System.Diagnostics.Stopwatch.StartNew();
    rsim.World.RestoreAll();
    Console.WriteLine($"regenerated {ev} chunks in {rc.ElapsedMilliseconds} ms ({rc.Elapsed.TotalMilliseconds * 1000 / Math.Max(1, ev):0} us each, one thread)");
    return;
}
if (args.Length > 0 && args[0] == "rivers")
{
    // River widths across (in the terrain, and wet after the water settles): dotnet run -c Release --project tools/Colony.Bench -- rivers [size]
    int sz = int.Parse(args[1]);
    var sim0 = ColonySim.Generate(new WorldGenSettings(12345, sz, sz, 384), 1);
    var t0 = sim0.Terrain;
    var tw = new int[12]; var ww = new int[12]; int wetCh = 0, dryCh = 0;
    bool Riv(int x, int y) => x >= 0 && y >= 0 && x < sz && y < sz && t0.Kind[y * sz + x] == SurfaceKind.RiverBed;
    bool Wet(int x, int y) { if (!Riv(x, y)) return false; int i = y * sz + x; for (int z = t0.Surface[i]; z <= t0.Surface[i] + t0.Water[i]; z++) if (sim0.Water.MassAt(x, y, z) > 0) return true; return false; }
    for (int y = 0; y < sz; y++) for (int x = 0; x < sz; x++)
    {
        int i = y * sz + x; if (t0.Kind[i] != SurfaceKind.RiverBed) continue;
        int rx = 1; while (Riv(x + rx, y)) rx++; int lx = 1; while (Riv(x - lx, y)) lx++; int ry = 1; while (Riv(x, y + ry)) ry++; int ly = 1; while (Riv(x, y - ly)) ly++; int px = rx + lx < ry + ly ? 1 : 0, py = 1 - px;
        int a = 1; while (Riv(x + px * a, y + py * a)) a++; int b = 1; while (Riv(x - px * b, y - py * b)) b++;
        tw[Math.Min(11, a + b - 1)]++;
        if (Wet(x, y)) { wetCh++; a = 1; while (Wet(x + px * a, y + py * a)) a++; b = 1; while (Wet(x - px * b, y - py * b)) b++; ww[Math.Min(11, a + b - 1)]++; } else dryCh++;
    }
    Console.WriteLine("terrain width hist 1..11: " + string.Join(",", tw[1..]));
    Console.WriteLine("wet width hist 1..11:     " + string.Join(",", ww[1..]) + "  wet " + wetCh + " dry " + dryCh);
    return;
}
if (args.Length > 0 && args[0] == "terrain")
{
    // Hydrology consistency: dotnet run -c Release --project tools/Colony.Bench -- terrain [size]
    int tsize = args.Length > 1 ? int.Parse(args[1]) : 1024;
    var tt = Terrain.Generate(new WorldGenSettings(12345, tsize, tsize, 384));
    int spills = 0, steps = 0, rivers = 0, lakes = 0, drops = 0, ex = -1, lakeSide = 0, intoLake = 0;
    for (int y = 0; y < tsize; y++)
    for (int x = 0; x < tsize; x++)
    {
        int i = y * tsize + x;
        if (tt.Kind[i] == SurfaceKind.Land) continue;
        if (tt.Kind[i] == SurfaceKind.RiverBed) rivers++; else lakes++;
        int lvl = tt.Surface[i] + tt.Water[i];
        for (int k = 0; k < 4; k++)
        {
            int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
            if (nx < 0 || ny < 0 || nx >= tsize || ny >= tsize) continue;
            int j = ny * tsize + nx;
            if (tt.Kind[j] == SurfaceKind.Land)
            {
                if (tt.Surface[j] < lvl) { spills++; if (ex < 0) ex = i; }
                continue;
            }
            int other = tt.Surface[j] + tt.Water[j];
            if (other == lvl) continue;
            if (other < lvl) { drops++; if (tt.FlowDirection[i] != (k == 0 ? 0 : k == 1 ? 2 : k == 2 ? 1 : 3)) { steps++; if (tt.Kind[i] == SurfaceKind.LakeBed) lakeSide++; else if (tt.Kind[j] == SurfaceKind.LakeBed) intoLake++; } }
        }
    }
    Console.WriteLine($"{rivers} river, {lakes} lake tiles; {spills} water-to-lower-land contacts (e.g. {ex % tsize},{ex / tsize}); " +
                      $"{drops} drops, {steps} of them not downstream (side steps: {lakeSide} from a lake, {intoLake} river beside a lower lake)");

    // Water systems (4-connected) that never reach the map edge, river tiles with no way out, big drops, heads.
    var comp = new int[tsize * tsize];
    int orphans = 0, orphanTiles = 0, orphanLakes = 0, noFlow = 0, bigDrops = 0, heads = 0;
    var oq = new Stack<int>();
    for (int s0 = 0; s0 < comp.Length; s0++)
    {
        if (tt.Kind[s0] == SurfaceKind.Land || comp[s0] != 0) continue;
        comp[s0] = 1;
        oq.Push(s0);
        bool edge = false, lake = false;
        int csize = 0;
        while (oq.TryPop(out int c))
        {
            csize++;
            int ocx = c % tsize, ocy = c / tsize;
            edge |= ocx == 0 || ocy == 0 || ocx == tsize - 1 || ocy == tsize - 1;
            lake |= tt.Kind[c] == SurfaceKind.LakeBed;
            for (int k = 0; k < 4; k++)
            {
                int nx = ocx + (k == 0 ? 1 : k == 1 ? -1 : 0), ny = ocy + (k == 2 ? 1 : k == 3 ? -1 : 0);
                if (nx < 0 || ny < 0 || nx >= tsize || ny >= tsize) continue;
                int j = ny * tsize + nx;
                if (tt.Kind[j] == SurfaceKind.Land || comp[j] != 0) continue;
                comp[j] = 1;
                oq.Push(j);
            }
        }
        if (!edge) { orphans++; orphanTiles += csize; if (lake) orphanLakes++; if (orphans <= 3) Console.WriteLine($"  orphan at {s0 % tsize},{s0 / tsize}: {tt.Kind[s0]} {tt.Surface[s0]}+{tt.Water[s0]}, {csize} tiles"); }
    }
    for (int i = 0; i < comp.Length; i++)
    {
        if (tt.Kind[i] != SurfaceKind.RiverBed) continue;
        if (tt.FlowDirection[i] == Terrain.NoFlow) noFlow++;
        int x = i % tsize, y = i / tsize, lvl = tt.Surface[i] + tt.Water[i];
        bool hasUp = false;
        for (int k = 0; k < 4; k++)
        {
            int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
            if (nx < 0 || ny < 0 || nx >= tsize || ny >= tsize) continue;
            int j = ny * tsize + nx;
            if (tt.Kind[j] == SurfaceKind.Land) continue;
            if (lvl - (tt.Surface[j] + tt.Water[j]) >= 3) bigDrops++;
            if (tt.Kind[j] == SurfaceKind.RiverBed && tt.FlowDirection[j] == (k == 0 ? 2 : k == 1 ? 0 : k == 2 ? 3 : 1)) hasUp = true;
        }
        if (!hasUp) heads++;
    }
    Console.WriteLine($"{orphans} water systems not reaching the edge ({orphanTiles} tiles, {orphanLakes} with a lake); " +
                      $"{noFlow} river tiles with no way out; {bigDrops} drops of 3+ levels; {heads} river tiles nothing flows into");

    // Traps: water tiles that can't reach the edge without flowing uphill (walking upstream from the edge only
    // ever to water at the same level or higher).
    var drainsOut = new bool[tsize * tsize];
    var dq = new Queue<int>();
    for (int i = 0; i < drainsOut.Length; i++)
    {
        int x = i % tsize, y = i / tsize;
        if (tt.Kind[i] != SurfaceKind.Land && (x == 0 || y == 0 || x == tsize - 1 || y == tsize - 1)) { drainsOut[i] = true; dq.Enqueue(i); }
    }
    while (dq.TryDequeue(out int c))
    {
        int cx2 = c % tsize, cy2 = c / tsize, lc = tt.Surface[c] + tt.Water[c];
        for (int k = 0; k < 4; k++)
        {
            int nx = cx2 + (k == 0 ? 1 : k == 1 ? -1 : 0), ny = cy2 + (k == 2 ? 1 : k == 3 ? -1 : 0);
            if (nx < 0 || ny < 0 || nx >= tsize || ny >= tsize) continue;
            int j = ny * tsize + nx;
            if (drainsOut[j] || tt.Kind[j] == SurfaceKind.Land || tt.Surface[j] + tt.Water[j] < lc) continue;
            drainsOut[j] = true;
            dq.Enqueue(j);
        }
    }
    int traps = 0, trapEx = -1;
    for (int i = 0; i < drainsOut.Length; i++)
        if (tt.Kind[i] != SurfaceKind.Land && !drainsOut[i])
        {
            traps++;
            int bx2 = i % tsize, by2 = i / tsize;
            foreach (int j in new[] { i + 1, i - 1, i + tsize, i - tsize })
                if (j >= 0 && j < drainsOut.Length && drainsOut[j] && trapEx < 0) { trapEx = i; Console.WriteLine($"  trap edge at ({bx2},{by2}) {tt.Kind[i]} level {tt.Surface[i] + tt.Water[i]} next to {tt.Kind[j]} level {tt.Surface[j] + tt.Water[j]} at ({j % tsize},{j / tsize}), flow {tt.FlowDirection[i]}"); }
        }
    Console.WriteLine($"{traps} water tiles with no downhill way out (e.g. {trapEx % tsize},{trapEx / tsize})");

    // Cliffs: steps between neighbouring land columns (walls the far view shows as faces), and those beside water.
    int walk = 0, cliff4 = 0, cliff10 = 0, wetCliffs = 0, maxStep = 0, maxAt = -1, landPairs = 0;
    for (int y = 0; y < tsize; y++)
    for (int x = 0; x + 1 < tsize; x++)
    for (int k = 0; k < 2; k++)
    {
        int i = y * tsize + x, j = k == 0 ? i + 1 : i + tsize;
        if (k == 1 && y + 1 >= tsize) continue;
        if (tt.Kind[i] != SurfaceKind.Land || tt.Kind[j] != SurfaceKind.Land) continue;
        landPairs++;
        int step = Math.Abs(tt.Surface[i] - tt.Surface[j]);
        if (step <= 1) walk++;
        if (step >= 4) cliff4++;
        if (step >= 10) { cliff10++; if (tt.WaterDistance[i] <= 3 || tt.WaterDistance[j] <= 3) wetCliffs++; }
        if (step > maxStep) { maxStep = step; maxAt = i; }
    }
    Console.WriteLine($"land steps: {walk * 100.0 / Math.Max(1, landPairs):0.0}% walkable, {cliff4} of 4+ levels, {cliff10} of 10+ ({wetCliffs} by water), " +
                      $"highest {maxStep} at ({maxAt % tsize},{maxAt / tsize})");

    if (args.Length > 3)
    {
        // Map around (x, y): kind, flow arrow, water level % 100 (land: '.' and height % 100).
        int mx = int.Parse(args[2]), my = int.Parse(args[3]), st = args.Length > 4 ? int.Parse(args[4]) : 1;
        for (int y = my - 12 * st; y <= my + 12 * st; y += st)
        {
            var sb = new System.Text.StringBuilder();
            for (int x = mx - 18 * st; x <= mx + 18 * st; x += st)
            {
                if (x < 0 || y < 0 || x >= tsize || y >= tsize) { sb.Append("    "); continue; }
                int i = y * tsize + x, lvl = tt.Surface[i] + tt.Water[i];
                char a = tt.Kind[i] == SurfaceKind.Land ? '.' : tt.Kind[i] == SurfaceKind.LakeBed ? 'K' :
                    tt.FlowDirection[i] switch { 0 => '>', 1 => 'v', 2 => '<', 3 => '^', _ => '?' };
                sb.Append($"{a}{lvl % 100,2} ");
            }
            Console.WriteLine(sb);
        }
    }
    return;
}

if (args.Length > 0 && args[0] == "far")
{
    // Long trips: dotnet run -c Release --project tools/Colony.Bench -- far [size] [ticks]. Digs the top off the
    // highest peak and follows the colonists walking there.
    int psize = args.Length > 1 ? int.Parse(args[1]) : 2048, pticks = args.Length > 2 ? int.Parse(args[2]) : 20000;
    var ps = ColonySim.Generate(new WorldGenSettings(12345, psize, psize, 384), 7);
    int bx = 0, by = 0, bz = 0;
    for (int y = 8; y < psize - 8; y += 2)
    for (int x = 8; x < psize - 8; x += 2)
        if (ps.World.SurfaceLevel(x, y) > bz) (bx, by, bz) = (x, y, ps.World.SurfaceLevel(x, y));
    int n = ps.Designations.DesignateBox(new(bx - 4, by - 4, bz - 3), new(bx + 4, by + 4, bz));
    var start = ps.Colonists[0].Position;
    Console.WriteLine($"peak ({bx},{by},{bz}), {n} digs; colony at {start}, {Math.Abs(bx - start.X) + Math.Abs(by - start.Y)} tiles away");
    var psw = new Stopwatch();
    double pworst = 0, ptotal = 0;
    for (int t = 1; t <= pticks; t++)
    {
        long nodes0 = Pathfinder.NodesExpanded, s0 = ps.PathSearches;
        psw.Restart();
        ps.Step();
        double ms = psw.Elapsed.TotalMilliseconds;
        ptotal += ms;
        if (ms > pworst || ms > 20)
        {
            pworst = Math.Max(pworst, ms);
            Console.WriteLine($"  tick {t}: {ms:0.0} ms, {ps.PathSearches - s0} searches, {Pathfinder.NodesExpanded - nodes0} nodes");
        }
        if (t % 1000 == 0)
        {
            var c = ps.Colonists;
            Console.WriteLine($"tick {t}: avg {ptotal / t:0.00} ms; digs left {ps.Designations.Count}; colonists {string.Join(" ", c.Select(k => $"{k.State}:{Math.Abs(bx - k.Position.X) + Math.Abs(by - k.Position.Y)}"))}");
        }
    }
    return;
}

if (args.Length > 0 && args[0] == "folk")
{
    // Folk walking from the road to a hall far off, while digging keeps changing the ground they cross (the route map is
    // re-planned every few seconds): the cost of a step with a re-plan. dotnet run ... -- folk [fsize] [distance] [folk]
    int fsize = args.Length > 1 ? int.Parse(args[1]) : 1024, dist = args.Length > 2 ? int.Parse(args[2]) : 200, wave = args.Length > 3 ? int.Parse(args[3]) : 400;
    var gen = Stopwatch.StartNew();
    var fsim = ColonySim.Generate(new WorldGenSettings(7, fsize, fsize, 384), colonists: 4);
    Console.WriteLine($"world {fsize}: {gen.ElapsedMilliseconds} ms");
    var land = fsim.Colonists[0].Position;
    int hx = Math.Min(fsize - 20, land.X + dist), hy = land.Y, g = fsim.World.SurfaceLevel(hx, hy);
    fsim.Rooms.Paint(Colony.Core.Industry.Catalog.Hall, new TilePos(hx, hy - 6, g - 4), new TilePos(hx + 11, hy + 5, g + 4));
    fsim.Step();
    var folk = fsim.Factions[0].Folk;
    Console.WriteLine($"hall at {hx - land.X} tiles: {folk.Districts.Sum(d => d.Room.Cells.Count)} cells, room for {folk.Capacity}");
    folk.Welcome(wave);
    double worst = 0, ftotal = 0;
    var worstBy = new Dictionary<string, double>();
    long worstTick = 0;
    int steps = 0, maxTiles = 0;
    var clock = new Stopwatch();
    for (int t = 0; t < 30_000 && (folk.OnTheMove > 0 || folk.Waiting > 0); t++)
    {
        if (t % 100 == 50) // a tile dug beside the way: the map is re-planned
        {
            int x = land.X + (int)((long)dist * (t / 100) % Math.Max(1, dist)), y = land.Y + 3;
            if (fsim.World.SurfaceLevel(x, y) is var top && top > 0) fsim.World.Set(x, y, top, TileType.Air);
        }
        bool planning = folk.Planning; int tiles = folk.RouteTiles; int gcs = GC.CollectionCount(2);
        clock.Restart();
        fsim.Step();
        double ms = clock.Elapsed.TotalMilliseconds;
        string kind = GC.CollectionCount(2) != gcs ? "gc2" : folk.RouteTiles != tiles ? "swap" : planning ? "plan" : "other";
        worstBy[kind] = Math.Max(worstBy.GetValueOrDefault(kind), ms);
        ftotal += ms;
        steps++;
        if (ms > worst) { worst = ms; worstTick = fsim.Tick; }
        maxTiles = Math.Max(maxTiles, folk.RouteTiles);
    }
    Console.WriteLine($"{steps} ticks: avg {ftotal / steps:0.000} ms, worst {worst:0.0} ms (tick {worstTick}); route map up to {maxTiles} tiles; " +
                      $"housed {folk.Housed}, on the move {folk.OnTheMove}, waiting {folk.Waiting}, lost {folk.Departed}");
    Console.WriteLine(folk.Diagnose());
    Console.WriteLine("worst by kind: " + string.Join(", ", worstBy.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value:0.0} ms")));
    return;
}

if (args.Length > 0 && args[0] == "families")
{
    // Population with homes and food to spare: settlers, weddings, births. dotnet run ... -- families [days]
    int fdays = args.Length > 1 ? int.Parse(args[1]) : 40;
    var fw = new VoxelWorld(96, 96, 12);
    for (int z = 0; z <= 3; z++)
    for (int y = 0; y < 96; y++)
    for (int x = 0; x < 96; x++) fw.Set(x, y, z, TileType.Stone);
    var fs = new ColonySim(fw);
    for (int i = 0; i < 7; i++) fs.AddColonist(Colony.Core.Agents.NameGenerator.Generate(1, i), new TilePos(40 + i, 60, 4), education: i == 0 ? 2 : i <= 2 ? 1 : 0);
    fs.Items.Drop(new TilePos(80, 80, 4), Colony.Core.Industry.Catalog.Item("bread"), 6000);
    fs.Items.Drop(new TilePos(80, 60, 4), Colony.Core.Industry.Catalog.Item("straw_pallet"), 120); // replacements for worn-out beds
    var pallet = Colony.Core.Industry.Catalog.Item("straw_pallet");
    void Home(int x0, int y0, int w0, int d0, int beds, bool dorm)
    {
        fs.Rooms.Paint(Colony.Core.Industry.Catalog.Home, new TilePos(x0, y0, 3), new TilePos(x0 + w0 - 1, y0 + d0 - 1, 3));
        fs.Step();
        var h = fs.Housing.HomeOf(fs.Rooms.RoomAt(new TilePos(x0, y0, 4))!)!;
        if (dorm) fs.Housing.SetPolicy(h, fs.Housing.Policies[0]);
        fs.Step();
        fs.Housing.Install(fs, h, pallet, beds);
    }
    for (int i = 0; i < 6; i++) Home(4 + i * 8, 4, 5, 5, 4, false);
    Home(4, 20, 8, 6, 8, true);
    var clock = Stopwatch.StartNew();
    for (int d = 1; d <= fdays; d++)
    {
        for (int t = 0; t < Colony.Core.Agents.Needs.Day; t++) fs.Step();
        var s = fs.Society;
        if (d % 4 == 0 || d == 1)
            Console.WriteLine($"day {d}: {fs.Colonists.Count} colonists ({fs.Colonists.Count(c => c.IsChild)} children, {fs.Colonists.Count(c => c.Home == null)} homeless), " +
                              $"settlers {s.SettlersArrived}, weddings {s.Marriages}, births {s.Births}, left {s.Departed}, mood {s.Happiness:P0}");
    }
    Console.WriteLine($"{fdays} days in {clock.ElapsedMilliseconds} ms; last events: {string.Join(" | ", fs.Events.TakeLast(6).Select(e => e.Text))}");
    return;
}

if (args.Length > 0 && args[0] == "tree")
{
    // The production tree rolled down to raw goods: per product, the raw materials one unit takes, the work ticks of every
    // batch behind it (by the station's size-1 rate), and the highest education on the way. dotnet run ... -- tree [item ...]
    var memo = new Dictionary<Colony.Core.Items.ItemType, (Dictionary<string, double> Raw, double Work, int Edu)>();
    (Dictionary<string, double> Raw, double Work, int Edu) Roll(Colony.Core.Items.ItemType t)
    {
        if (memo.TryGetValue(t, out var m)) return m;
        var raw = new Dictionary<string, double>();
        if (t.Def.IsRaw || Colony.Core.Industry.Catalog.RecipeFor(t) is not { } r) { raw[t.Id] = 1; return memo[t] = (raw, 0, 0); }
        double work = r.WorkTicks / (double)r.OutCount;
        int edu = r.Education;
        foreach (var ing in r.Inputs)
        {
            var (sub, w, e) = Roll(ing.Item);
            foreach (var (k, v) in sub) raw[k] = raw.GetValueOrDefault(k) + v * ing.Count / r.OutCount;
            work += w * ing.Count / r.OutCount;
            edu = Math.Max(edu, e);
        }
        return memo[t] = (raw, work, edu);
    }
    var wanted = args.Length > 1 ? args.Skip(1).Select(Colony.Core.Industry.Catalog.Item) :
        Colony.Core.Industry.Catalog.Recipes.Where(r => r.Kind != Colony.Core.Items.ItemKind.Good || r.Output.Def.Category is "wonder" or "culture" || r.Education >= 2).Select(r => r.Output);
    string[] eduNames = ["Unskilled", "Literate", "Scholar", "Magister"];
    foreach (var t in wanted.Distinct().OrderBy(t => Roll(t).Work))
    {
        var (raw, work, edu) = Roll(t);
        Console.WriteLine($"{t.Id,-20} {work,8:0} work ticks ({work / Colony.Core.Agents.Needs.Day:0.0} colonist-days), needs {eduNames[Math.Min(edu, 3)]}: " +
            string.Join(", ", raw.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Value:0.#} {kv.Key}")));
    }
    return;
}

if (args.Length > 0 && args[0] == "balance")
{
    // The pacing numbers as the player meets them (see Colony.Core.Balance): resources round the landing, labour and
    // food per tile, then the colony over days with no player. dotnet run ... -- balance [size] [days]
    int bsize = args.Length > 1 ? int.Parse(args[1]) : 512, bdays = args.Length > 2 ? int.Parse(args[2]) : 24;
    int bgen = args.Length > 3 ? int.Parse(args[3]) : Colony.Core.Procedural.WorldShape.Current; // -- balance size days generator
    var bs = ColonySim.Generate(new WorldGenSettings(12345, bsize, bsize, 384) { Shape = new Colony.Core.Procedural.WorldShape(Generator: bgen) }, 7);
    var bw = bs.World;
    int sx = bs.Terrain!.SpawnX, sy = bs.Terrain.SpawnY;
    Console.WriteLine($"== Round the landing ({sx},{sy}), world {bsize}x{bsize}");
    foreach (int r in new[] { 32, 64, 128 })
    {
        int trees = 0, logs = 0, berries = 0, fiber = 0, herbs = 0;
        foreach (var pl in bs.Flora.All)
        {
            if (Math.Max(Math.Abs(pl.Position.X - sx), Math.Abs(pl.Position.Y - sy)) > r) continue;
            if (Colony.Core.Nature.PlantInfo.IsTree(pl.Kind)) { trees++; logs += ColonySim.LogYield(pl); continue; }
            if (Colony.Core.Nature.PlantInfo.Harvest(pl.Kind) is not { } item || !Colony.Core.Nature.PlantInfo.IsGatherable(pl)) continue;
            int y = Colony.Core.Nature.PlantInfo.HarvestYield(pl);
            if (item == Colony.Core.Items.ItemType.Berries) berries += y;
            else if (item == Colony.Core.Items.ItemType.Fiber) fiber += y;
            else herbs += y;
        }
        Console.WriteLine($"within {r,3}: {trees} trees ({logs} logs), ripe now: {berries} berries ({berries / 21f:0.0} founder-days), {fiber} fiber, {herbs} herbs");
    }
    // Ore within 64 columns, from the surface down 48 levels (what a young colony could dig to).
    var ore = new Dictionary<TileType, int>();
    for (int y = Math.Max(0, sy - 64); y < Math.Min(bsize, sy + 64); y++)
    for (int x = Math.Max(0, sx - 64); x < Math.Min(bsize, sx + 64); x++)
    {
        int top = bw.GroundLevel(x, y); // the land's, not a sky island's over it
        for (int z = Math.Max(0, top - 48); z <= top; z++)
        {
            var t = bw.Get(x, y, z);
            if (TileInfo.IsMineral(t) || t is TileType.Clay or TileType.Sand) ore[t] = ore.GetValueOrDefault(t) + 1;
        }
    }
    Console.WriteLine("ore/clay/sand within 64 columns, 48 levels down: " + string.Join(", ", ore.OrderBy(e => e.Key).Select(e => $"{e.Key} {e.Value}")));
    // Clay and sand a young colony can dig: in the top three levels of the land, how near the landing and how much.
    foreach (var earth in new[] { TileType.Clay, TileType.Sand })
    {
        int nearest = -1, cols32 = 0, cols64 = 0;
        for (int r = 0; r <= 128; r++)
        for (int y = sy - r; y <= sy + r; y++)
        for (int x = sx - r; x <= sx + r; x++)
        {
            if (Math.Max(Math.Abs(x - sx), Math.Abs(y - sy)) != r || x < 0 || y < 0 || x >= bsize || y >= bsize) continue;
            int top = bw.GroundLevel(x, y);
            bool has = false;
            for (int z = top; z > top - 3 && z >= 0; z--) has |= bw.Get(x, y, z) == earth;
            if (!has) continue;
            if (nearest < 0) nearest = r;
            if (r <= 32) cols32++;
            if (r <= 64) cols64++;
        }
        Console.WriteLine($"{earth} in the top 3 levels: nearest {(nearest < 0 ? "none within 128" : $"{nearest} tiles")} from the landing, {cols32} columns within 32, {cols64} within 64");
    }

    Console.WriteLine("== Labour (ticks; 20 a second) and food");
    Console.WriteLine($"dig soil {Colony.Core.Orders.Designations.WorkTicks(Colony.Core.Orders.DesignationKind.Dig, TileType.Soil)}, " +
                      $"stone {Colony.Core.Orders.Designations.WorkTicks(Colony.Core.Orders.DesignationKind.Dig, TileType.Stone)}, " +
                      $"ore {Colony.Core.Orders.Designations.WorkTicks(Colony.Core.Orders.DesignationKind.Dig, TileType.IronOre)}; " +
                      $"walk {Colony.Core.Agents.Colonist.TicksPerFlatStep}/tile");
    float day = Colony.Core.Agents.Needs.Day, meals = 3; // meals a colonist eats a day
    foreach (var (kind, name, mealsPerUnit) in new[] { (Colony.Core.Nature.PlantKind.Wheat, "wheat->bread", 2f), (Colony.Core.Nature.PlantKind.Glowcap, "glowcaps (raw)", 1f) })
    {
        float perTileDay = Balance.CropYield * mealsPerUnit / (Colony.Core.Nature.PlantInfo.GrowTicks(kind) / day);
        Console.WriteLine($"{name}: {Colony.Core.Nature.PlantInfo.GrowTicks(kind) / day:0.0} days to grow, {perTileDay:0.00} meals/tile/day = " +
                          $"{meals / perTileDay:0.0} tiles a colonist ({meals / (perTileDay * Balance.IrrigationSpeed):0.0} irrigated)");
    }
    foreach (var id in new[] { "planks", "bread", "clothing", "copper_ingot", "tools", "literate", "scholar" })
    {
        var rec = Colony.Core.Industry.Catalog.Recipes.First(r => r.Output == Colony.Core.Industry.Catalog.Item(id) || r.Output.Def.Id == id);
        Console.WriteLine($"recipe {id}: {rec.WorkTicks} ticks ({rec.WorkTicks / 20f:0} s) for {rec.OutCount}");
    }

    // How deep a good's chain runs: the workshops it passes through and the schooling its makers need (and that
    // schooling's own chain), i.e. how many workshops a colony runs, or charters, before its first one.
    foreach (var id in new[] { "tools", "commissions" })
    {
        var shops = new SortedSet<string>();
        int edu = 0;
        void Walk(Colony.Core.Items.ItemType item, int depth)
        {
            if (depth > 12 || Colony.Core.Industry.Catalog.RecipeFor(item) is not { } r) return;
            shops.Add(r.Workshop.Name);
            edu = Math.Max(edu, r.Education);
            foreach (var ing in r.Inputs) Walk(ing.Item, depth + 1);
        }
        Walk(Colony.Core.Industry.Catalog.Item(id), 0);
        int goodsShops = shops.Count;
        if (edu > 0 && Colony.Core.Industry.Catalog.Recipes.FirstOrDefault(r => r.Kind == Colony.Core.Items.ItemKind.Education && r.Education == edu) is { } school)
            foreach (var ing in school.Inputs) { shops.Add(school.Workshop.Name); Walk(ing.Item, 1); }
        Console.WriteLine($"{id}: {goodsShops} workshops in its chain, makers {Colony.Core.Industry.Catalog.EducationLevels[edu]}; {shops.Count} with their schooling ({string.Join(", ", shops)})");
    }

    Console.WriteLine($"== {bdays} days with no player");
    var bclock = Stopwatch.StartNew();
    int seenEvents = 0;
    for (int d = 1; d <= bdays; d++)
    {
        for (int t = 0; t < Colony.Core.Agents.Needs.Day; t++) bs.Step();
        var s = bs.Society;
        Console.WriteLine($"day {d,2}: {bs.Colonists.Count} colonists, food {Colony.Core.Agents.Society.FoodDays(bs):0.0} days, settlers {s.SettlersArrived}, " +
                          $"left {s.Departed}");
        foreach (var e in bs.Events.Skip(seenEvents))
            if (e.Text.Contains("settler")) Console.WriteLine($"         {e.Text}");
        seenEvents = bs.Events.Count;
    }
    Console.WriteLine($"{bdays} days in {bclock.ElapsedMilliseconds} ms");
    return;
}

if (args.Length > 0 && args[0] == "farsample")
{
    // The far view's main-thread cost: FarMesher.Sample (with the sky layer) over blocks at each level of detail.
    // dotnet run -c Release --project tools/Colony.Bench -- farsample [size=2048]
    int fsz = args.Length > 1 ? int.Parse(args[1]) : 2048;
    var fsim = ColonySim.Generate(new WorldGenSettings(12345, fsz, fsz, 384), 0);
    var fcounts = Environment.GetEnvironmentVariable("NOCOUNTS") != null ? null : new Colony.Core.Nature.TreeCounts(fsim.Flora, fsim.World.Sky);
    fsim.WaitForWater();
    Console.WriteLine($"{fsz}: sky {(fsim.World.Sky != null ? "yes" : "no")}");
    for (int pass = 0; pass < 7; pass++)
    for (int level = 0; level < 5; level++)
    {
        int cell = 2 << level, bsz = 256 << level, cells = bsz / cell, len = (cells + 2) * (cells + 2);
        var h = new float[len]; var t = new TileType[len]; var sh = new float[len]; var st = new TileType[len]; var sf = new float[len];
        var fclock = Stopwatch.StartNew();
        int blocks = 0;
        for (int by = 0; by + bsz <= fsz && blocks < 24; by += bsz)
        for (int bx = 0; bx + bsz <= fsz && blocks < 24; bx += bsz, blocks++)
            Colony.Core.Meshing.FarMesher.Sample(fsim.World, pass == 5 ? null : fsim.Water, bx, by, cells, cells, cell, h, t, level > 0 && pass != 6 ? fsim.Flora : null,
                pass == 4 ? null : sh, st, sf, pass >= 2 ? fcounts : null);
        Console.WriteLine($"{(pass < 4 ? (pass % 2 == 0 ? "cold" : "warm") : "warm")}{(pass >= 2 ? " counts" : " walk")}{pass switch { 4 => " no sky", 5 => " no water", 6 => " no flora", _ => "" }} level {level} (cell {cell}, block {bsz}): {fclock.Elapsed.TotalMilliseconds / Math.Max(1, blocks):0.00} ms a block over {blocks}");
    }
    return;
}

if (args.Length > 0 && args[0] == "profile")
{
    // Where a tick's time goes in a game-like world (civilizations as the game makes them, water stepping off the main
    // thread): per game day, each phase's cost a tick and the phases whose worst single tick took 4+ ms (the hitches).
    // dotnet run -c Release --project tools/Colony.Bench -- profile [size=2048] [days=3] [colonists=7]
    int psize = args.Length > 1 ? int.Parse(args[1]) : 2048, pdays = args.Length > 2 ? int.Parse(args[2]) : 3;
    int pcol = args.Length > 3 ? int.Parse(args[3]) : 7;
    var gen = Stopwatch.StartNew();
    var ps = ColonySim.Generate(new WorldGenSettings(12345, psize, psize, 384), pcol);
    ps.WaitForWater();
    ps.AsyncWater = true;
    Console.WriteLine($"{psize}: generated in {gen.ElapsedMilliseconds} ms ({ps.Civs.All.Count} civilizations, {ps.Colonists.Count} people)");
    ps.Profile = new TickProfile();
    for (int d = 1; d <= pdays; d++)
    {
        var day = Stopwatch.StartNew();
        for (int t = 0; t < Colony.Core.Agents.Needs.Day; t++) ps.Step();
        Console.WriteLine($"day {d}: {day.ElapsedMilliseconds} ms; {ps.Profile.Report()}");
        Console.WriteLine("  water step parts (ms a tick): " + string.Join(", ", Colony.Core.Fluids.Water.StepParts.Select((n, k) => $"{n} {ps.Water.StepMs[k] / Colony.Core.Agents.Needs.Day:0.00}")) + $"; {ps.Water.AwakeChunks} awake, {ps.Water.FrozenAwake} frozen, {ps.Water.WetChunks} wet; {ps.World.EvictedChunks} evicted");
        Array.Clear(ps.Water.StepMs);
        ps.Profile.Clear();
    }
    return;
}

if (args.Length > 0 && args[0] == "colony")
{
    // Population over game days with no player: the founders' food, settlers, hunger, departures.
    // dotnet run -c Release --project tools/Colony.Bench -- colony [size] [days]
    int csize = args.Length > 1 ? int.Parse(args[1]) : 512, days = args.Length > 2 ? int.Parse(args[2]) : 12;
    var cs = ColonySim.Generate(new WorldGenSettings(12345, csize, csize, 384), 7);
    var clock = Stopwatch.StartNew();
    for (int d = 1; d <= days; d++)
    {
        for (int t = 0; t < Colony.Core.Agents.Needs.Day; t++) cs.Step();
        var s = cs.Society;
        Console.WriteLine($"day {d}: {cs.Colonists.Count} colonists ({cs.Colonists.Count(c => c.Hungry)} hungry, {cs.Colonists.Count(c => c.Starving)} starving), " +
                          $"food {Colony.Core.Agents.Society.FoodInStore(cs)} meals = {Colony.Core.Agents.Society.FoodDays(cs):0.0} days, " +
                          $"standard {s.Standard:P0}, settlers {s.SettlersArrived}, left {s.Departed}");
    }
    Console.WriteLine($"{days} days in {clock.ElapsedMilliseconds} ms; events: {string.Join(" | ", cs.Events.Select(e => e.Text))}");
    return;
}

if (args.Length > 0 && args[0] == "upipe")
{
    // A U-pipe under the deepest lake near the centre, dug a cell every 2 steps like colonists would: a shaft from the
    // lake bed down 30 levels, a 30-tile tunnel, a shaft back up to the land. dotnet run ... -- upipe [size] [steps]
    int usize = args.Length > 1 ? int.Parse(args[1]) : 1024, steps = args.Length > 2 ? int.Parse(args[2]) : 1200;
    var us = ColonySim.Generate(new WorldGenSettings(12345, usize, usize, 384), 0);
    var t = us.Terrain!;
    int best = -1;
    double bestScore = double.MinValue;
    for (int i = 0; i < t.Kind.Length; i++)
    {
        if (t.Kind[i] != Colony.Core.Procedural.SurfaceKind.LakeBed || t.Water[i] < 3) continue;
        int x = i % usize, y = i / usize;
        if (x + 40 >= usize) continue;
        double score = t.Water[i] * 4 - Math.Abs(x - usize / 2) / 50.0 - Math.Abs(y - usize / 2) / 50.0;
        if (score > bestScore) (best, bestScore) = (i, score);
    }
    int lx = best % usize, ly = best / usize, bed = us.World.SurfaceLevel(lx, ly), bottom = bed - 30;
    Console.WriteLine($"world {usize}: {us.StartupReport}\nlake at ({lx},{ly}) bed {bed}, water {t.Water[best]} deep; tunnel at z={bottom}");
    var cells = new List<TilePos>();
    for (int z = bed; z >= bottom; z--) cells.Add(new(lx, ly, z));
    for (int x = lx + 1; x <= lx + 30; x++) cells.Add(new(x, ly, bottom));
    for (int z = bottom + 1; z <= us.World.SurfaceLevel(lx + 30, ly); z++) cells.Add(new(lx + 30, ly, z));
    cells.Reverse(); // dig from the far end, the lake's bed last (as a careful player would)
    var clock = new Stopwatch();
    double sum = 0, worst = 0;
    var water = us.Water;
    for (int s = 1; s <= steps; s++)
    {
        if (s % 2 == 0 && cells.Count > 0)
        {
            us.World.Set(cells[^1].X, cells[^1].Y, cells[^1].Z, TileType.Air);
            cells.RemoveAt(cells.Count - 1);
        }
        clock.Restart();
        water.Step();
        double ms = clock.Elapsed.TotalMilliseconds;
        sum += ms;
        worst = Math.Max(worst, ms);
        if (s % 50 == 0)
            Console.WriteLine($"  step {s}: {ms:0.00} ms [{water.Timings}], far shaft surface {water.SurfaceAt(lx + 30, ly, bottom + 1):0.0}, {water.AwakeChunks} awake");
    }
    Console.WriteLine($"upipe: avg {sum / steps:0.00} ms/step, worst {worst:0.00} ms");
    return;
}

if (args.Length > 0 && args[0] == "mem")
{
    // Memory by system after generation: dotnet run -c Release --project tools/Colony.Bench -- mem [size]
    int msize = args.Length > 1 ? int.Parse(args[1]) : 2048;
    var ms = ColonySim.Generate(new WorldGenSettings(12345, msize, msize, 384), 7);
    Console.WriteLine($"world {msize}: {ms.StartupReport}");
    for (int i = 0; i < 40; i++) ms.Step(); // play a little: far water freezes and lets go of its pipes
    var evClock = System.Diagnostics.Stopwatch.StartNew(); ms.EvictFar(all: true); Console.WriteLine($"evicted {ms.World.EvictedChunks} chunks in {evClock.ElapsedMilliseconds} ms");
    ms.Connectivity.Update();
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    double heapMb = GC.GetTotalMemory(true) / 1048576.0;
    long tiles = 0, edges = 0, covers = 0, unseen = 0, uniform = 0;
    foreach (var c in ms.World.Chunks)
    {
        if (!c.IsUniform) tiles += c.StorageBytes; else uniform++;
        if (c.Edges != null) edges += c.Edges.Length * 2L;
        if (c.Covers != null) covers += c.Covers.Length;
        if (c.Unseen != null) unseen += c.Unseen.Length * 8L;
    }
    long chunkObjects = ms.World.Chunks.Count * 64L;
    // Connectivity: per-chunk nav objects and label arrays (private: reflection).
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var nav = (Array)typeof(Connectivity).GetField("_nav", flags)!.GetValue(ms.Connectivity)!;
    long labels = 0, labelled = 0, cellLinks = 0, navObjects = nav.Length * 8L;
    foreach (var n in nav)
    {
        if (n == null) continue;
        labelled++;
        navObjects += 72;
        foreach (var name in new[] { "Bits", "Labels8", "Labels16", "CellLinks", "RegionLinks" })
        {
            if (n.GetType().GetField(name)!.GetValue(n) is not Array a) continue;
            long bytes = a.GetType().GetElementType()!.IsPrimitive ? Buffer.ByteLength(a) : a.Length * (long)System.Runtime.InteropServices.Marshal.SizeOf(a.GetType().GetElementType()!);
            if (name.EndsWith("Links")) cellLinks += bytes; else labels += bytes;
        }
    }
    // Water blocks: every array field of every block.
    var blocks = (Array)typeof(Colony.Core.Fluids.Water).GetField("_blocks", flags)!.GetValue(ms.Water)!;
    long waterBytes = 0; int waterBlocks = 0, asleep = 0, dryBlocks = 0;
    var byField = new SortedDictionary<string, long>();
    foreach (var b in blocks)
    {
        if (b == null) continue;
        waterBlocks++;
        foreach (var f in b.GetType().GetFields())
            if (f.GetValue(b) is Array a)
            {
                long bytes = a.GetType().GetElementType()!.IsPrimitive ? Buffer.ByteLength(a) : a.Length * (long)System.Runtime.InteropServices.Marshal.SizeOf(a.GetType().GetElementType()!);
                waterBytes += bytes;
                byField[f.Name] = byField.GetValueOrDefault(f.Name) + bytes;
            }
        if (!(bool)b.GetType().GetField("Awake")!.GetValue(b)!) asleep++;
        if ((int)b.GetType().GetField("Wet")!.GetValue(b)! == 0) dryBlocks++;
    }
    static string MB(long b) => $"{b / 1048576.0:0} MB";
    Console.WriteLine($"managed total {heapMb:0} MB");
    Console.WriteLine($"  chunks: {ms.World.Chunks.Count} ({uniform} uniform), tiles {MB(tiles)}, edges {MB(edges)}, covers {MB(covers)}, unseen {MB(unseen)}, objects ~{MB(chunkObjects)}");
    Console.WriteLine($"  connectivity: labels {MB(labels)} in {labelled} chunks, links {MB(cellLinks)}, nav objects ~{MB(navObjects)}");
    Console.WriteLine($"  water: {waterBlocks} blocks ({asleep} asleep, {dryBlocks} dry), arrays {MB(waterBytes)}: " + string.Join(", ", byField.Where(kv => kv.Value > 1048576).Select(kv => $"{kv.Key} {MB(kv.Value)}")));
    Console.WriteLine($"  water by state: {ms.Water.MemoryByState()}");
    Console.WriteLine($"  flora: {ms.Flora.Count} plants");
    // Everything else: walks every field reachable from the sim and totals arrays by the field that holds them (arrays of
    // arrays and lists of arrays count under their owner), so nothing big hides outside the systems named above.
    var owners = new Dictionary<string, long>();
    var seenObjs = new HashSet<object>(ReferenceEqualityComparer.Instance);
    var stack = new Stack<(object Obj, string Path)>();
    stack.Push((ms, "sim"));
    long ArrayBytes(Array a)
    {
        var et = a.GetType().GetElementType()!;
        if (et.IsPrimitive) return Buffer.ByteLength(a);
        if (et.IsEnum) return a.LongLength * System.Runtime.InteropServices.Marshal.SizeOf(Enum.GetUnderlyingType(et));
        if (et.IsValueType) { try { return a.LongLength * System.Runtime.InteropServices.Marshal.SizeOf(et); } catch { return a.LongLength * 16; } }
        return a.LongLength * 8;
    }
    while (stack.Count > 0)
    {
        var (obj, path) = stack.Pop();
        if (!seenObjs.Add(obj)) continue;
        var type = obj.GetType();
        if (obj is Array arr)
        {
            owners[path] = owners.GetValueOrDefault(path) + ArrayBytes(arr);
            var et = type.GetElementType()!;
            if (!et.IsPrimitive && !et.IsEnum)
                foreach (var item in arr)
                    if (item != null && !item.GetType().IsPrimitive && !(item is string)) stack.Push((item, path)); // elements count under the array's field
            continue;
        }
        if (type.IsPrimitive || obj is string || obj is Delegate || type.Namespace?.StartsWith("System.Threading") == true || obj is Type) continue;
        for (var t = type; t != null && t != typeof(object); t = t.BaseType)
            foreach (var f in t.GetFields(flags | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
            {
                if (f.IsStatic || f.FieldType.IsPrimitive || f.FieldType.IsEnum) continue;
                object? v; try { v = f.GetValue(obj); } catch { continue; }
                if (v == null || v is string || v is System.Reflection.Pointer) continue;
                // Collections' inner arrays are named for the field that holds the collection.
                bool inner = t.Namespace?.StartsWith("System.Collections") == true;
                string fieldName = f.Name.Replace("<", "").Replace(">k__BackingField", "");
                stack.Push((v, inner ? path : (path.Length > 60 ? path[..60] : path) + "." + fieldName));
            }
    }
    Console.WriteLine("  biggest holders (arrays reachable from the sim, by field):");
    foreach (var (path, bytes) in owners.OrderByDescending(kv => kv.Value).Take(25))
        Console.WriteLine($"    {MB(bytes),8}  {path}");
    return;
}

if (args.Length > 0 && args[0] == "water")
{
    // Water only: dotnet run -c Release --project tools/Colony.Bench -- water [size] [steps]
    int wsize = args.Length > 1 ? int.Parse(args[1]) : 1024, steps = args.Length > 2 ? int.Parse(args[2]) : 600;
    var ws = ColonySim.Generate(new WorldGenSettings(12345, wsize, wsize, 384), 0);
    Console.WriteLine($"world {wsize}: {ws.StartupReport}");
    var clock = new Stopwatch();
    double worst = 0, sum = 0;
    for (int s = 1; s <= steps; s++)
    {
        clock.Restart();
        ws.Water.Step();
        double ms = clock.Elapsed.TotalMilliseconds;
        sum += ms;
        worst = Math.Max(worst, ms);
        if (s % 50 == 0 || s <= 3)
            Console.WriteLine($"  step {s}: {ms:0.00} ms [{ws.Water.Timings}], {ws.Water.LastStepCells} wet cells visited, {ws.Water.AwakeChunks} awake / {ws.Water.WetChunks} wet chunks, drained {ws.Water.Drained / Colony.Core.Fluids.Water.Full} cells");
    }
    Console.WriteLine($"water: avg {sum / steps:0.00} ms/step, worst {worst:0.00} ms");
    return;
}

int size = args.Length > 0 ? int.Parse(args[0]) : 1024;
int colonists = args.Length > 1 ? int.Parse(args[1]) : 20;
int ticks = args.Length > 2 ? int.Parse(args[2]) : 6000;

var sim = ColonySim.Generate(new WorldGenSettings(12345, size, size, 384), colonists);
var w = sim.World;
Console.WriteLine($"world {size}x{size}x{w.Height}, {colonists} colonists: {sim.StartupReport}");

var home = sim.Colonists[0].Position;
int cx = size / 2, cy = size / 2;
int buried = w.SurfaceLevel(cx, cy) - 10;
sim.Designations.DesignateBox(new(cx - 30, cy - 30, buried), new(cx + 29, cy + 29, buried));
for (int i = 0; i < 40; i++)
{
    int x = cx + i * 3 - 60, y = cy + 20;
    sim.Designations.Designate(new(x, y, w.SurfaceLevel(x, y)));
}
int pit = w.SurfaceLevel(home.X + 10, home.Y + 10);
sim.Designations.DesignateBox(new(home.X + 5, home.Y + 5, pit), new(home.X + 34, home.Y + 24, pit));
int stairTop = w.SurfaceLevel(home.X - 8, home.Y + 5);
sim.Designations.DesignateStairs(new(home.X - 8, home.Y + 5, stairTop), new(home.X - 7, home.Y + 6, stairTop - 7));
// Industry load: fell the woods around the colony and haul everything (logs, dug stone) to a stockpile.
int chops = sim.Designations.DesignateBox(new(home.X - 40, home.Y - 40, home.Z - 12), new(home.X + 40, home.Y + 40, home.Z + 12),
    Colony.Core.Orders.DesignationKind.Chop);
int zone = sim.Stockpiles.AddFloorBox(new(home.X - 12, home.Y - 12, home.Z - 8), new(home.X - 3, home.Y - 3, home.Z));
Console.WriteLine($"designations: {sim.Designations.Count} ({chops} trees to chop), stockpile cells: {zone}");

var sw = new Stopwatch();
double max = 0, total = 0, connTotal = 0, boardTotal = 0, stepTotal = 0;
int slowTicks = 0;
for (int t = 0; t < ticks; t++)
{
    // Run the lazily-triggered phases explicitly first so their cost can be attributed.
    sw.Restart();
    sim.Connectivity.Update();
    double conn = sw.Elapsed.TotalMilliseconds;
    sw.Restart();
    sim.JobBoard.Update(w, sim.Designations, sim.Connectivity);
    double board = sw.Elapsed.TotalMilliseconds;
    long searches = sim.PathSearches, nodes = Pathfinder.NodesExpanded;
    int gc0 = GC.CollectionCount(0), gc2 = GC.CollectionCount(2);
    sw.Restart();
    sim.Step();
    double step = sw.Elapsed.TotalMilliseconds;

    double ms = conn + board + step;
    total += ms;
    connTotal += conn; boardTotal += board; stepTotal += step;
    if (ms > 5 && ++slowTicks <= 4 && conn > 2) Console.WriteLine($"  slow connectivity at tick {t}: {conn:0.00} ms [{sim.Connectivity.LastTimings}]");
    if (ms > max)
    {
        max = ms;
        Console.WriteLine($"  new max {ms:0.00} ms at tick {t}: connectivity {conn:0.00}, job board {board:0.00}, " +
                          $"colonists {step:0.00} ({sim.PathSearches - searches} searches, {Pathfinder.NodesExpanded - nodes} nodes)" +
                          (conn > 0.5 ? $" [{sim.Connectivity.LastTimings}]" : "") +
                          $" gc0+{GC.CollectionCount(0) - gc0} gc2+{GC.CollectionCount(2) - gc2}");
    }
}

Console.WriteLine($"{ticks} ticks: avg {total / ticks:0.000} ms, max {max:0.00} ms; {sim.PathSearches} path searches, {sim.WorkSearches} work searches, " +
                  $"{Pathfinder.NodesExpanded} nodes; {sim.Designations.Count} designations left " +
                  $"({sim.JobBoard.InaccessibleCount} inaccessible)");
var stored = sim.Items.Totals(sim.Stockpiles.Contains).Sum();
var loose = sim.Items.Totals(p => !sim.Stockpiles.Contains(p)).Sum();
Console.WriteLine($"items: {stored} stored, {loose} loose in {sim.Items.Count} piles");
Console.WriteLine($"phase totals: connectivity {connTotal:0} ms, job board {boardTotal:0} ms, colonists {stepTotal:0} ms; " +
                  $"{slowTicks} ticks over 5 ms; GCs gen0 {GC.CollectionCount(0)}, gen2 {GC.CollectionCount(2)}");
