using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Colony.Core;
using Colony.Core.Net;
using Godot;

namespace ColonyGame;

/// <summary>
/// Saving and loading (<see cref="SaveGame"/>: settings + command log + tick, in user://saves). Loading rebuilds the
/// world on a background task (generation plus a replay at sim speed) while the main menu shows progress, then opens
/// it. F5 quicksaves, F9 loads the newest save, and the game autosaves at the start of every game day.
/// </summary>
public partial class Main
{
    public const string SaveDir = "user://saves";
    private static Task<(ColonySim Sim, SaveGame Save)>? s_loading;
    private static float s_loadProgress;
    private static string? s_loadName;
    private long _lastAutosaveDay = -1;

    public bool Loading => s_loading != null;
    public float LoadProgress => s_loadProgress;
    public string? LoadingName => s_loadName;

    private static string SavePath(string file) => Path.Combine(ProjectSettings.GlobalizePath(SaveDir), file);

    private string SaveName(string name) =>
        string.IsNullOrWhiteSpace(name) ? $"{_sim.Factions[Player].Name}, day {_sim.Tick / Colony.Core.Agents.Needs.Day + 1}" : name.Trim();

    private static string SaveFile(string name) =>
        SavePath(string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '_')) + ".colony");

    /// <summary>Writes a save beside its file and then over it, so a game closed mid-write leaves the last save whole.</summary>
    private static void WriteSave(SaveGame save, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string part = path + ".part";
        using (var stream = File.Create(part)) save.Write(stream);
        File.Move(part, path, overwrite: true);
    }

    private string? CantSave() =>
        s_client != null ? "Only the host can save an online game (its save holds every colony)"
        : !Shareable ? "A test's world can't be saved" : null;

    /// <summary>Saves this game under a name now (a file per name; the same name overwrites). Null on success, else why
    /// not. The menu's Save and leaving for the title save this way; F5 and the autosave show their progress (BeginSave).</summary>
    public string? SaveAs(string name)
    {
        if (CantSave() is { } why) return why;
        FinishSaving(); // a save shown with progress still writing: it finishes first (both read the sim)
        name = SaveName(name);
        try
        {
            _sim.Commands.Flush();
            WriteSave(SaveGame.Of(_sim, s_settings!, name, Player), SaveFile(name));
            return null;
        }
        catch (Exception e)
        {
            return $"Couldn't save: {e.Message}";
        }
    }

    // ---- A save shown with progress (the autosave, F5) ---------------------------------------------------------------
    // The box goes up and the world waits; a frame later the game settles (it changes the sim: here, on the main thread;
    // quick since settling only brings connectivity up to date), then the save is written on a worker (it only reads the
    // sim, which nothing steps or changes meanwhile: orders given wait, see DesignationTool.Issue) while the box shows how
    // far it has got. Online the host saves at once as before: the others' games would wait on it.

    private Task<string?>? _saving;     // the write, once settled
    private string? _savingName, _savingTitle;
    private ulong _savingFrom;          // the frame the box went up (it settles once the box has been drawn)
    private volatile float _saveProgress; // 0 to 1, written by the worker

    /// <summary>A save shown with progress is under way: the world waits and orders wait for it.</summary>
    public bool Saving => _savingName != null;

    /// <summary>A save shown with its progress, as F5 makes one (the UI self-test saves under its own name and deletes it).</summary>
    public void SaveWithProgress(string name, string title = "Saving") => BeginSave(name, title);

    /// <summary>The file a save of this name is written to.</summary>
    public static string SaveFileOf(string name) => SaveFile(name.Trim());

    /// <summary>Starts a save shown with its progress (<paramref name="title"/>: "Autosaving", "Saving").</summary>
    private void BeginSave(string name, string title)
    {
        if (Saving) return;
        if (Online || CantSave() != null)
        {
            var problem = SaveAs(name);
            if (title != "Autosaving" || problem != null) UI.GlyphStatus.Say(problem ?? "Saved (F9 loads the newest save)", problem == null ? 3 : 6);
            return;
        }
        _savingName = SaveName(name);
        _savingTitle = title;
        _savingFrom = Engine.GetProcessFrames();
        _saveProgress = 0;
        _ui.ShowSaving(title, Shown(), 0);
    }

    /// <summary>Every frame while saving: settle once the box is up, start the write, move the bar, finish.</summary>
    private void SavingFrame()
    {
        if (_savingName is not { } name) return;
        if (_saving == null)
        {
            if (Engine.GetProcessFrames() < _savingFrom + 2) return; // let the box be drawn first
            try
            {
                _sim.Commands.Flush();
                Snapshot.Settle(_sim);
            }
            catch (Exception e)
            {
                EndSaving($"Couldn't save: {e.Message}");
                return;
            }
            _saveProgress = 0.1f;
            var (sim, settings, player, path) = (_sim, s_settings!, Player, SaveFile(name));
            _saving = Task.Run(() =>
            {
                try
                {
                    var save = SaveGame.Settled(sim, settings, name, player, p => _saveProgress = 0.1f + 0.85f * p);
                    WriteSave(save, path);
                    _saveProgress = 1;
                    return (string?)null;
                }
                catch (Exception e)
                {
                    return $"Couldn't save: {e.Message}";
                }
            });
        }
        _ui.ShowSaving(_savingTitle!, Shown(), _saveProgress);
        if (_saving.IsCompleted) EndSaving(_saving.Result);
    }

    private string Shown() => _savingTitle == "Autosaving" ? "" : _savingName ?? "";

    private void EndSaving(string? problem)
    {
        bool auto = _savingTitle == "Autosaving";
        _saving = null;
        _savingName = _savingTitle = null;
        _ui.HideSaving();
        _sim.Commands.Flush(); // orders given meanwhile
        if (!auto || problem != null) UI.GlyphStatus.Say(problem ?? "Saved (F9 loads the newest save)", problem == null ? 3 : 6);
    }

    /// <summary>Waits for a save shown with progress to finish (before anything else reads or changes the sim's state for good).</summary>
    private void FinishSaving()
    {
        if (!Saving) return;
        if (_saving == null)
        {
            _savingName = _savingTitle = null; // not settled yet: nothing started
            _ui.HideSaving();
            return;
        }
        EndSaving(_saving.Result);
    }

    /// <summary>Every save, newest first, with its header (name, tick, settings, when).</summary>
    public List<(string File, SaveGame Header)> ListSaves()
    {
        var list = new List<(string, SaveGame)>();
        var dir = ProjectSettings.GlobalizePath(SaveDir);
        if (!Directory.Exists(dir)) return list;
        foreach (var path in Directory.GetFiles(dir, "*.colony"))
        {
            try
            {
                using var stream = File.OpenRead(path);
                list.Add((path, SaveGame.Read(stream, headerOnly: true)));
            }
            catch (Exception)
            {
                // Not a save we can read (an older version, a partial write): skip it.
            }
        }
        return list.OrderByDescending(s => s.Item2.SavedAt).ToList();
    }

    public void DeleteSave(string file)
    {
        try { File.Delete(file); } catch (Exception) { }
    }

    /// <summary>Starts rebuilding a save in the background; the scene switches to it when done (see <see cref="SaveFrame"/>).</summary>
    public string? LoadSave(string file)
    {
        if (s_loading != null) return "Already loading";
        SaveGame save;
        try
        {
            using var stream = File.OpenRead(file);
            save = SaveGame.Read(stream);
        }
        catch (Exception e)
        {
            return $"Couldn't read the save: {e.Message}";
        }
        if (Online) LeaveOnline();
        s_loadName = save.Name;
        s_loadProgress = 0;
        s_loading = Task.Run(() =>
        {
            var loaded = save.Load(p => s_loadProgress = p);
            loaded.LetGoOfFar(); // far water packs, far land goes, before the heap is compacted
            GD.Print(CompactHeap()); // while the load screen still shows
            return (loaded, save);
        });
        return null;
    }

    /// <summary>Every frame: open a finished load, quick keys' work, the daily autosave.</summary>
    private void SaveFrame()
    {
        if (s_loading is { IsCompleted: true } done)
        {
            s_loading = null;
            if (done.IsFaulted)
            {
                UI.GlyphStatus.Say($"Couldn't load {s_loadName}: {done.Exception?.InnerException?.Message}", 8);
                return;
            }
            var (sim, save) = done.Result;
            if (s_justLoaded) // --load-newest check: the world exactly as loaded, before it runs a tick
            {
                GD.Print($"[save] loaded tick {sim.Tick} hash {StateHash.Compute(sim):x16}");
                GetTree().Quit();
                return;
            }
            s_settings = save.Settings;
            s_replayable = sim;
            s_player = Math.Clamp(save.Player, 0, sim.Factions.Count - 1);
            s_launch = sim;
            s_home = null;
            s_launchResult = null;
            s_devArgsDone = true;
            GetTree().ReloadCurrentScene();
            return;
        }
        SavingFrame();
        // Autosave every second game day (a snapshot: about a second on a big map, shown with its progress).
        long day = _sim.Tick / Colony.Core.Agents.Needs.Day;
        if (day > 0 && day != _lastAutosaveDay && Shareable && s_client == null && _sim.Tick % Colony.Core.Agents.Needs.Day < 40)
        {
            if (_lastAutosaveDay >= 0 && day % 2 == 0) BeginSave("Autosave", "Autosaving");
            _lastAutosaveDay = day;
        }
        else if (_lastAutosaveDay < 0) _lastAutosaveDay = day;
    }

    private static bool s_justLoaded, s_loadArgDone;

    /// <summary>
    /// Dev check: --save-at=TICKS saves as "Save check" when the sim gets there, prints its hash and quits;
    /// --load-newest loads the newest save, prints the loaded world's hash and quits. The two hashes must match.
    /// </summary>
    private void SaveDevArgs()
    {
        // --save-box=0.4: the saving box held up at that much done, for screenshots (nothing is saved).
        if (Arg("--save-box") is { } shown && float.TryParse(shown, System.Globalization.CultureInfo.InvariantCulture, out float done) && !Saving)
            _ui.ShowSaving("Autosaving", "", Math.Clamp(done, 0, 1));
        if (long.TryParse(Arg("--save-at"), out long at) && _sim.Tick >= at && !s_justLoaded)
        {
            var problem = SaveAs("Save check");
            GD.Print(problem ?? $"[save] saved tick {_sim.Tick} hash {StateHash.Compute(_sim):x16}");
            GetTree().Quit();
        }
        if (Arg("--load-newest") != null && !s_loadArgDone && _frames > 2)
        {
            s_loadArgDone = true;
            var newest = ListSaves().FirstOrDefault();
            if (newest.File == null || LoadSave(newest.File) is { } problem) GD.PrintErr($"[save] nothing to load");
            else s_justLoaded = true;
        }
    }

    private void QuickSave() => BeginSave("Quicksave", "Saving");

    private void QuickLoad()
    {
        var newest = ListSaves().FirstOrDefault();
        if (newest.File == null)
        {
            UI.GlyphStatus.Say("No saves yet (F5 saves)");
            return;
        }
        var problem = LoadSave(newest.File);
        UI.GlyphStatus.Say(problem ?? $"Loading {newest.Header.Name}…");
        if (problem == null) _ui.ShowMenu(true, "loading");
    }
}
