using System;
using System.Linq;
using System.Threading.Tasks;
using Colony.Core;
using Colony.Core.Net;
using Colony.Core.Procedural;
using Godot;

namespace ColonyGame;

/// <summary>
/// Making a new world: New colony (and Host a new world) generate it on a background task while the main menu shows the
/// loading screen (<see cref="WorldGenProgress"/>: each step, a map of the world so far), then the scene reloads onto it.
/// The world options (<see cref="WorldOptions"/>) come from the menu, or --oceans= --relief= --climate= --rainfall=
/// --rivers= for the first world.
/// </summary>
public partial class Main
{
    private static WorldShape s_shape = WorldShape.Default;
    private static Colony.Core.Civs.CivSettings s_civs = Colony.Core.Civs.CivSettings.Default;
    /// <summary>Civilizations asked for on the command line (--civs= --civ-difficulty= --civ-history=): dev runs make their first world with them.</summary>
    private static Colony.Core.Civs.CivSettings? s_civArgs;
    private static Task<ColonySim>? s_generating;
    private static WorldGenProgress? s_genProgress;
    private static GameSettings? s_genSettings;
    /// <summary>The new world is open but its view is still being built: the loading screen stays (see FinishGenerating).</summary>
    private static bool s_finishing;
    private bool _finishShown;
    /// <summary>True until the game's first scene has started: a player's launch then opens on the title screen.</summary>
    private static bool s_firstLaunch = true;
    private int _finishFrom;
    private ulong _finishStartMs, _finishReportMs;

    /// <summary>The computer-run civilizations new worlds are made with (the menu's Neighbours options; kept for the session).</summary>
    public static Colony.Core.Civs.CivSettings CivOptions
    {
        get => s_civs;
        set => s_civs = value;
    }

    /// <summary>The world options new worlds are made with (kept for the session).</summary>
    public static WorldShape WorldOptions
    {
        get => s_shape;
        set => s_shape = value;
    }

    /// <summary>A new world's terrain, made first (its seas checked against the option) for the embark map.</summary>
    public sealed record EmbarkWorld(GameSettings Settings, Terrain Terrain, SeaFit.Result Fit);

    private static Task<EmbarkWorld>? s_terrainTask;
    private static EmbarkWorld? s_embark;
    private static volatile string s_seaNote = "";

    /// <summary>A new world is being made (the menu shows its progress, or the embark map once its terrain is made).</summary>
    public bool Generating => s_terrainTask != null || s_embark != null || s_generating != null || s_finishing;
    public WorldGenProgress? GenProgress => s_genProgress;
    public GameSettings? GenSettings => s_genSettings;

    /// <summary>The terrain is made and waits for the player to choose where to land (the embark map), or null.</summary>
    public EmbarkWorld? Embarking => s_embark;

    /// <summary>The seeds turned down because their seas didn't fit the Seas option, for the loading screen ("" if none).</summary>
    public string SeaNote => s_seaNote;

    /// <summary>The new world can still be stopped (its terrain is being made, or waits on the embark map, or the rest of it
    /// is being made: not once the scene has moved onto it).</summary>
    public bool CanStopGenerating => (s_terrainTask != null || s_embark != null || s_generating != null) && !s_finishing;

    /// <summary>
    /// Stops making the new world (the player didn't like the map): generation stops at its next step and is let go of; the
    /// menu goes back to New colony, and the old world plays on as before.
    /// </summary>
    public void StopGenerating()
    {
        if (!CanStopGenerating) return;
        s_genProgress?.Cancel();
        // A task still running finishes by throwing at its next step; GenerateFrame lets go of it then. What waits on the
        // embark map goes now.
        if (s_embark != null) DropNewWorld("");
    }

    /// <summary>Lets go of a new world stopped or failed: the menu comes back to New colony (with why, if anything).</summary>
    private void DropNewWorld(string why)
    {
        s_terrainTask = null;
        s_generating = null;
        s_embark = null;
        s_genProgress = null;
        s_genSettings = null;
        s_seaNote = "";
        s_hostPort = null; // a world to host that never came
        GD.Print(CompactHeap());
        if (why.Length > 0) UI.GlyphStatus.Say(why, 12);
        _ui.MenuProblem(why.Length > 0 ? why : null);
    }

    /// <summary>
    /// The player chose where to land on the embark map (<paramref name="spot"/>, or null for the generator's own pick): the
    /// rest of the world is made round it in the background behind the loading screen, as before.
    /// </summary>
    public void Embark((int X, int Y)? spot)
    {
        if (s_embark is not { } e || s_genProgress is not { } progress) return;
        s_embark = null;
        var settings = e.Settings with { Embark = spot };
        s_genSettings = settings;
        var terrain = e.Terrain;
        s_generating = Task.Run(() =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            // Dev: --fail-gen makes the world fail as if the machine ran out of memory (the menu's recovery, by hand).
            if (Arg("--fail-gen") != null) throw new OutOfMemoryException("--fail-gen");
            var sim = settings.Create(settleWaterInBackground: false, progress, finishProgress: false, terrain: terrain);
            GD.Print($"World {settings.Width}x{settings.Width}x{settings.Height} ({settings.Shape.Describe()}) built in {clock.ElapsedMilliseconds} ms after the embark: {sim.StartupReport}");
            var trim = System.Diagnostics.Stopwatch.StartNew();
            sim.LetGoOfFar(); // far water packs, far land goes: before the heap is compacted, not over the first minutes of play
            GD.Print($"Let go of what nobody is near in {trim.ElapsedMilliseconds} ms ({sim.World.EvictedChunks} chunks evicted, {sim.Water.PackedBlocks} water blocks packed)");
            GD.Print(CompactHeap()); // still behind the loading screen
            return sim;
        });
        _ui.ShowMenu(true);
    }

    /// <summary>The embark map's Another world: this one is let go of and a new one made from <paramref name="seed"/>, with
    /// the same size, colonies and options (a world to host stays one to host).</summary>
    public void AnotherWorld(int seed)
    {
        if (s_embark is not { } e) return;
        var port = s_hostPort;
        s_embark = null;
        s_genProgress = null;
        s_genSettings = null;
        s_seaNote = "";
        NewColony(seed, e.Settings.Width, e.Settings.Colonies);
        s_hostPort = port;
        _ui.ShowMenu(true);
    }

    /// <summary>Dev runs and tests land where the generator picks, with no embark map to wait on.</summary>
    private static bool AutoEmbark => Arg("--gen-world") != null || Arg("--gen-shot") != null || Arg("--embark") == "auto";

    /// <summary>Starts a new colony: a fresh world from this seed, size and the world options, made in the background.</summary>
    private static bool s_chooseRace;

    /// <summary>True once after a new or joined world opens: the side picked in the menu (MultiplayerPrefs.Race) goes to
    /// the player's colony as a ChooseRace command. A loaded game keeps the race it was saved with.</summary>
    public static bool TakeRaceChoice()
    {
        bool take = s_chooseRace;
        s_chooseRace = false;
        return take;
    }

    public void NewColony(int seed, int size, int colonies = 1)
    {
        if (Generating || s_loading != null) return;
        if (Online) LeaveOnline();
        var settings = new GameSettings(seed, size, size, WorldHeight, StartingColonists, colonies) { Shape = s_shape, Civs = s_civs };
        var progress = new WorldGenProgress();
        s_genSettings = settings;
        s_genProgress = progress;
        s_seaNote = "";
        // First the terrain: landforms from this seed and the ones after it until the seas fit the Seas option (SeaFit), then
        // the rivers and the land's shape. The embark map shows it; the rest is made once the player has chosen (Embark).
        s_terrainTask = Task.Run(() =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var turnedDown = new System.Collections.Generic.List<string>();
            var fit = SeaFit.Pick(settings.World, progress, rejected: (tried, share, band) =>
            {
                turnedDown.Add($"{share:P0}");
                s_seaNote = $"Turned down {turnedDown.Count} {(turnedDown.Count == 1 ? "seed" : "seeds")} whose seas didn't fit " +
                            $"({string.Join(", ", turnedDown)} sea; {settings.Shape.Oceans} wants {band.Min:P0}-{band.Max:P0})";
                GD.Print($"Seed {tried}: {share:P0} sea, outside {band.Min:P0}-{band.Max:P0} for {settings.Shape.Oceans}: trying another");
            });
            var kept = settings with { Seed = fit.Settings.Seed };
            s_genSettings = kept; // (the loading screen names the seed kept)
            if (fit.Rejected > 0)
                s_seaNote += fit.Rejected >= SeaFit.Tries - 1 && SeaFit.Band(settings.Shape) is { } b && SeaFit.Miss(b, fit.SeaShare) > 0
                    ? $". Kept the nearest, seed {kept.Seed} ({fit.SeaShare:P0} sea)"
                    : $". Kept seed {kept.Seed} ({fit.SeaShare:P0} sea)";
            var terrain = Terrain.Generate(fit.Settings, progress, fit.Landform);
            var (rgb, pw, ph) = terrain.Picture();
            progress.Show(rgb, pw, ph, terrain.Chart().Data);
            GD.Print($"Terrain {size}x{size} ({settings.Shape.Describe()}, seed {kept.Seed}, {fit.SeaShare:P0} sea, {fit.Rejected} seeds turned down) made in {clock.ElapsedMilliseconds} ms");
            return new EmbarkWorld(kept, terrain, fit);
        });
    }

    private static bool s_genShotDone;
    private int _genShotWait;

    /// <summary>
    /// Dev check of the loading screen: --gen-shot=PATH[,SIZE[,SHARE]] makes a new world (SIZE², default 1024) and saves
    /// the screen once SHARE (default 0.5) of it is done, then quits.
    /// </summary>
    private void GenShot()
    {
        if (s_genShotDone || Arg("--gen-shot") is not { Length: > 0 } shot || _frames < 5) return;
        var parts = shot.Split(',');
        int size = parts.Length > 1 && int.TryParse(parts[1], out int sz) ? sz : 1024;
        float share = parts.Length > 2 && float.TryParse(parts[2], System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : 0.5f;
        if (s_generating == null && s_genProgress == null)
        {
            NewColony(Seed + 1, size, 1);
            _ui.ShowMenu(true);
            return;
        }
        if (s_genProgress is not { } p || p.Fraction < share || ++_genShotWait < 4) return;
        GetViewport().GetTexture().GetImage().SavePng(parts[0]);
        GD.Print($"Saved the loading screen ({p.Title}, {p.Fraction:0.00}) to {parts[0]}");
        s_genShotDone = true;
        GetTree().Quit();
    }

    private static int s_embarkShotStage;
    private static (int X, int Y)? s_embarkShotSpot;
    private int _embarkShotWait;

    /// <summary>
    /// Dev check of the embark map and of stopping a world: --embark-shot=PATH[,SIZE[,stop]] makes a new world (SIZE²,
    /// default 1024), saves the embark map once its terrain is made (after a click beside the suggested spot), and quits.
    /// With "stop" it presses Stop a fifth of the way in instead, and saves the menu it comes back to; with "go" it embarks
    /// beside the suggested spot and saves the world once it opens (the log says where the colony landed).
    /// </summary>
    private void EmbarkShot()
    {
        if (Arg("--embark-shot") is not { Length: > 0 } shot || _frames < 5 || s_embarkShotStage < 0) return;
        var parts = shot.Split(',');
        bool stop = parts.Length > 2 && parts[2] == "stop";
        switch (s_embarkShotStage)
        {
            case 0:
                NewColony(Seed + 1, parts.Length > 1 && int.TryParse(parts[1], out int sz) ? sz : 1024, 1);
                _ui.ShowMenu(true);
                s_embarkShotStage = 1;
                return;
            case 1 when stop:
                if (s_genProgress is not { Fraction: >= 0.2f }) return;
                StopGenerating();
                _ui.ShowMenu(true);
                s_embarkShotStage = 2;
                return;
            case 1 when parts.Length > 2 && parts[2] == "go":
                if (s_embark is not { } g || ++_embarkShotWait < 5) return;
                s_embarkShotSpot = g.Terrain.LandingNear(g.Terrain.SpawnX + g.Terrain.Width / 6, g.Terrain.SpawnY, 64);
                GD.Print($"[embark-shot] embarking at {s_embarkShotSpot} (the generator's pick was {g.Terrain.SuggestedLanding})");
                Embark(s_embarkShotSpot);
                s_embarkShotStage = 4;
                return;
            case 4:
                if (Generating || ++_embarkShotWait < 30) return;
                GD.Print($"[embark-shot] the world is open: colony 0 landed at {_sim.Factions[0].Landing}, settings say {s_settings?.Embark}, " +
                         $"colonists at {string.Join(" ", _sim.Colonists.Take(3).Select(c => c.Position))}");
                break;
            case 1:
                if (s_embark is not { } e || ++_embarkShotWait < 5) return;
                _ui.DevPickLanding(e.Terrain.SpawnX + e.Terrain.Width / 6, e.Terrain.SpawnY);
                s_embarkShotStage = 3;
                _embarkShotWait = 0;
                return;
            case 2:
                if (Generating || ++_embarkShotWait < 5) return;
                break;
            case 3:
                if (++_embarkShotWait < 5) return;
                break;
        }
        GetViewport().GetTexture().GetImage().SavePng(parts[0]);
        GD.Print($"[embark-shot] saved {(stop ? "the menu after Stop" : s_embarkShotStage == 4 ? "the world" : "the embark map")} to {parts[0]}; generating {Generating}, embarking {s_embark != null}");
        s_embarkShotStage = -1;
        GetTree().Quit();
    }

    private static bool s_genWorldStarted;

    /// <summary>
    /// Dev check of the New colony path: --gen-world=SIZE makes a new SIZE² world the way the menu does (generated in the
    /// background behind the loading screen, then the scene reloads onto it) and quits once the loading screen lifts
    /// (FinishGenerating prints how long that took). With --stutter-log, the slow frames on the way.
    /// </summary>
    private void GenWorld()
    {
        if (s_genWorldStarted || Arg("--gen-world") is not { Length: > 0 } arg || _frames < 5) return;
        s_genWorldStarted = true;
        NewColony(Seed + 1, int.TryParse(arg, out int size) ? size : 1024, 1);
        _ui.ShowMenu(true);
    }

    /// <summary>Every frame: opens a finished new world.</summary>
    private void GenerateFrame()
    {
        GenShot();
        EmbarkShot();
        GenWorld();
        if (s_terrainTask is { IsCompleted: true } made)
        {
            s_terrainTask = null;
            if (s_genProgress is not { Cancelled: false } || made.IsFaulted) { GenerationFailed(made); return; }
            s_embark = made.Result;
            GD.Print($"[embark] the terrain is made; the generator would land at ({made.Result.Terrain.SpawnX}, {made.Result.Terrain.SpawnY})");
            if (AutoEmbark) Embark(null);
            else _ui.ShowMenu(true); // the embark map
            return;
        }
        if (s_generating is not { IsCompleted: true } done) return;
        if (s_genProgress is not { Cancelled: false } || done.IsFaulted) { GenerationFailed(done); return; }
        s_generating = null;
        s_settings = s_genSettings;
        s_replayable = done.Result;
        s_player = 0;
        s_launch = done.Result;
        s_home = null;
        s_launchResult = null;
        // The new colony takes the side picked in the menu once it opens. Set here, not when generation starts: the old
        // world stays on screen meanwhile and would take the choice itself.
        s_chooseRace = true;
        s_devArgsDone = true; // the demos and dev flags were for the first world
        s_finishing = true; // the loading screen stays up over the new scene until the world is drawn
        GetTree().ReloadCurrentScene();
    }

    /// <summary>
    /// A new world stopped by the player, or failed: out of memory (a map too big for the machine) or anything else. The
    /// menu comes back to New colony (with why, if it failed), and the heap gives back what the half-made world held, so the
    /// old world plays on as before.
    /// </summary>
    private void GenerationFailed(Task task)
    {
        int side = s_genSettings?.Width ?? 0;
        var errors = task.Exception?.Flatten().InnerExceptions.ToArray() ?? Array.Empty<Exception>();
        if (s_genProgress is null or { Cancelled: true } || errors.Length > 0 && errors.All(e => e is OperationCanceledException))
        {
            GD.Print("[embark] the new world was stopped");
            DropNewWorld("");
            return;
        }
        bool memory = errors.Any(e => e is OutOfMemoryException or InsufficientMemoryException);
        string why = memory
            ? $"Not enough memory to make a {side}² world. Close other programs or pick a smaller map."
            : $"Couldn't make the world: {errors.FirstOrDefault()?.Message ?? "unknown error"}";
        GD.PrintErr(task.Exception);
        DropNewWorld(why);
        if (Arg("--gen-world") != null && Arg("--screenshot") == null) GetTree().Quit(); // a dev run would wait on a world that never comes
    }

    /// <summary>
    /// The terrain, plants and water near the camera are meshed and the far view is up: what the bench waits for before
    /// it measures, and the loading screen before it lifts.
    /// </summary>
    private bool ViewBuilt() =>
        _frames > 2 && _world.PendingSections == 0 && _flora.PendingRegions == 0 && (_waterView.PendingSections == 0 || _world.FarView) &&
        (_renderer == null || _world.FarProgress.Built == _world.FarProgress.Total);

    /// <summary>Most a new world's view may take to build before the loading screen lifts anyway (ms).</summary>
    private const ulong FinishTimeoutMs = 120_000;

    /// <summary>
    /// Every frame: while a new world's view is still being built (<see cref="s_finishing"/>) the loading screen stays up
    /// with a last step, "Raising the ground", and the sim waits (the menu is open); once everything near the camera is
    /// drawn the screen lifts. The player's first sight of the world is the finished one, never half-meshed ground.
    /// </summary>
    private void FinishGenerating()
    {
        if (!s_finishing) return;
        if (!_finishShown)
        {
            _finishShown = true;
            _finishStartMs = Time.GetTicksMsec();
            _finishFrom = Math.Max(1, _world.PendingSections);
            s_genProgress?.Step("Raising the ground", "Hills, rivers and trees take shape around the colony", 0.97f, 1f);
            _ui.ShowMenu(true);
            return;
        }
        s_genProgress?.Within(1f - (float)_world.PendingSections / _finishFrom);
        if (Arg("--gen-world") != null && Time.GetTicksMsec() - _finishReportMs >= 10_000)
        {
            _finishReportMs = Time.GetTicksMsec();
            GD.Print($"[gen-world] {(_finishReportMs - _finishStartMs) / 1000} s raising the ground: sections {_world.PendingSections}, flora {_flora.PendingRegions}, " +
                     $"water {_waterView.PendingSections} (far view {_world.FarView}), far blocks {_world.FarProgress.Built}/{_world.FarProgress.Total}, " +
                     $"frames {_frames}; process {System.Environment.WorkingSet / 1048576} MB, managed {System.GC.GetTotalMemory(false) / 1048576} MB; {_sim.World.Restores} chunks regenerated");
        }
        if (!ViewBuilt() && Time.GetTicksMsec() - _finishStartMs < FinishTimeoutMs) return;
        GD.Print($"The world is drawn: the loading screen lifts after {Time.GetTicksMsec() - _finishStartMs} ms (" +
                 $"{(ViewBuilt() ? "view built" : "timed out")}, water {(_sim.WaterReady ? "settled" : "settling")})");
        s_genProgress?.Finish();
        s_finishing = false;
        s_genProgress = null;
        _ui.ShowMenu(false);
        if (Arg("--gen-world") != null)
        {
            GD.Print($"[gen-world] process {System.Environment.WorkingSet / 1048576} MB, managed {System.GC.GetTotalMemory(false) / 1048576} MB, live {System.GC.GetTotalMemory(true) / 1048576} MB; {_sim.World.EvictedChunks} chunks evicted, {_sim.World.Restores} regenerated");
            GetTree().Quit();
        }
    }

    private bool _memoryTidied;
    private static volatile bool s_heapCompacted;

    /// <summary>
    /// One full, compacting collection, run where a new or loaded world is finished (behind the loading screen). Making a
    /// world leaves gigabytes of scratch (height and climate maps, water settling) in the oldest generation, and the game
    /// allocates so little afterwards that the collector would hold it for good (8192: 13.6 GB for 6.9 GB live; 8.1 GB
    /// after). Compacting the large-object heap hands the space back to the system. Costs ~2 s on 8192.
    /// </summary>
    public static string CompactHeap()
    {
        long before = System.Environment.WorkingSet;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        System.GC.Collect(2, System.GCCollectionMode.Aggressive, blocking: true, compacting: true);
        s_heapCompacted = true;
        return $"Memory compacted in {clock.ElapsedMilliseconds} ms: process {before / 1048576} MB -> {System.Environment.WorkingSet / 1048576} MB, managed {System.GC.GetTotalMemory(false) / 1048576} MB";
    }

    private double _heapCheckedAt;
    private long _heapAfterCollect;

    /// <summary>
    /// Once a second: when the managed heap has grown 2 GB past where the last full collection left it, starts a background
    /// one (concurrent: no pause to speak of). The views make big short-lived arrays (each far block's vertices, megabytes
    /// on the large-object heap) that only a full collection frees, and a still game rarely triggers one: zooming the 8192
    /// map out and in held 3 GB more than it used.
    /// </summary>
    private void WatchHeap()
    {
        double now = Time.GetTicksMsec() / 1000.0;
        if (now - _heapCheckedAt < 1) return;
        _heapCheckedAt = now;
        long heap = System.GC.GetTotalMemory(false); // now, garbage included (GetGCMemoryInfo is as of the last collection)
        if (_heapAfterCollect == 0 || heap < _heapAfterCollect) { _heapAfterCollect = heap; return; }
        if (heap - _heapAfterCollect < 2L << 30) return;
        System.GC.Collect(2, System.GCCollectionMode.Forced, blocking: false);
        _heapAfterCollect = heap; // lowered to the true level once the collection has run (above)
    }

    /// <summary>Worlds made another way (the first world from the command line, dev and bench runs): compacts once their
    /// view is drawn and their water has settled in the background.</summary>
    private void TidyMemory()
    {
        if (_memoryTidied) return;
        if (s_heapCompacted) { s_heapCompacted = false; _memoryTidied = true; return; } // done as it was made or loaded
        if (!_sim.WaterReady || s_generating != null || !ViewBuilt()) return;
        _memoryTidied = true;
        GD.Print(CompactHeap());
        s_heapCompacted = false;
    }

    /// <summary>World options from the command line (--oceans=islands --climate=warm ...), for the first world.</summary>
    private static void ReadWorldArgs()
    {
        T? Pick<T>(string name) where T : struct, Enum =>
            Arg(name) is { } v && Enum.TryParse<T>(v, true, out var e) ? e : null;
        if (Pick<Oceans>("--oceans") is { } o) s_shape = s_shape with { Oceans = o };
        if (Pick<Relief>("--relief") is { } r) s_shape = s_shape with { Relief = r };
        if (Pick<Climate>("--climate") is { } c) s_shape = s_shape with { Climate = c };
        if (Pick<Rainfall>("--rainfall") is { } f) s_shape = s_shape with { Rainfall = f };
        if (Pick<Rivers>("--rivers") is { } v) s_shape = s_shape with { Rivers = v };
        if (Arg("--classic-terrain") != null) s_shape = WorldShape.Legacy;
        // Computer-run peoples: --civs=N (0-8), --civ-wild=N (lone wild sites, 0-12), --civ-difficulty=peaceful|easy|normal|hard, --civ-history=none|young|established|ancient.
        if (Arg("--civs") is { } n && int.TryParse(n, out int count)) s_civArgs = (s_civArgs ?? s_civs) with { Count = Math.Clamp(count, 0, Colony.Core.Civs.CivSettings.MaxCount) };
        if (Pick<Colony.Core.Civs.CivDifficulty>("--civ-difficulty") is { } cd) s_civArgs = (s_civArgs ?? s_civs) with { Difficulty = cd };
        if (Pick<Colony.Core.Civs.CivHistory>("--civ-history") is { } ch) s_civArgs = (s_civArgs ?? s_civs) with { History = ch };
        if (Arg("--civ-wild") is { } wn && int.TryParse(wn, out int wild)) s_civArgs = (s_civArgs ?? s_civs) with { Wild = Math.Clamp(wild, 0, Colony.Core.Civs.CivSettings.MaxWild) };
        if (s_civArgs is { } civs) s_civs = civs;
    }
}
