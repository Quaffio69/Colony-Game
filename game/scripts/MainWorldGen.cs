using System;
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
    /// <summary>True until the game's first scene has started: a player's first world is then made on the loading screen.</summary>
    private static bool s_firstLaunch = true;
    /// <summary>The scene stands on a stand-in world; the first frame starts the real one (see <see cref="StartFirstWorld"/>).</summary>
    private static bool s_firstWorldPending;

    /// <summary>
    /// Every frame: on a player's first launch the scene opens on a tiny stand-in world, hidden behind the menu's solid
    /// backdrop, and the real first world is made like a new colony (loading screen, steps, map), so the game never opens
    /// on a frozen splash or a half-built world.
    /// </summary>
    private void StartFirstWorld()
    {
        if (!s_firstWorldPending || _frames < 1) return;
        s_firstWorldPending = false;
        NewColony(Seed, WorldWidth, Colonies);
        _ui.ShowMenu(true);
    }
    private int _finishFrom;
    private ulong _finishStartMs;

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

    /// <summary>A new world is being made (the menu shows its progress).</summary>
    public bool Generating => s_generating != null || s_finishing;
    public WorldGenProgress? GenProgress => s_genProgress;
    public GameSettings? GenSettings => s_genSettings;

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
        if (s_generating != null || s_loading != null) return;
        if (Online) LeaveOnline();
        var settings = new GameSettings(seed, size, size, WorldHeight, StartingColonists, colonies) { Shape = s_shape, Civs = s_civs };
        var progress = new WorldGenProgress();
        s_genSettings = settings;
        s_genProgress = progress;
        s_generating = Task.Run(() =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var sim = settings.Create(settleWaterInBackground: false, progress, finishProgress: false);
            GD.Print($"World {size}x{size}x{settings.Height} ({settings.Shape.Describe()}) built in {clock.ElapsedMilliseconds} ms: {sim.StartupReport}");
            return sim;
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

    /// <summary>Every frame: opens a finished new world.</summary>
    private void GenerateFrame()
    {
        GenShot();
        if (s_generating is not { IsCompleted: true } done) return;
        s_generating = null;
        if (done.IsFaulted)
        {
            s_genProgress = null;
            UI.GlyphStatus.Say($"Couldn't make the world: {done.Exception?.InnerException?.Message}", 8);
            GD.PrintErr(done.Exception);
            return;
        }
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
        if (!ViewBuilt() && Time.GetTicksMsec() - _finishStartMs < FinishTimeoutMs) return;
        GD.Print($"The world is drawn: the loading screen lifts after {Time.GetTicksMsec() - _finishStartMs} ms (" +
                 $"{(ViewBuilt() ? "view built" : "timed out")}, water {(_sim.WaterReady ? "settled" : "settling")})");
        s_genProgress?.Finish();
        s_finishing = false;
        s_genProgress = null;
        _ui.ShowMenu(false);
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
