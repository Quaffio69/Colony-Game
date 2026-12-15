using System.Linq;
using Colony.Core.World;
using Godot;

namespace ColonyGame;

/// <summary>
/// The title screen's world: a player's launch (no command-line flags), --title[=SEED] or Quit to title opens the scene
/// on a fresh little world (a new seed each time) with a few colonists going about their day, and the main menu shows
/// the title over it (<see cref="UI.TitleScreen"/>). The sim runs; the camera drifts slowly round the landing. New
/// colony, Load, Continue and Join leave it the usual way (the scene reloads onto the chosen world). It is never saved.
/// </summary>
public partial class Main
{
    private const int TitleSize = 256, TitleColonists = 7;
    /// <summary>The next scene opens on the title (Quit to title).</summary>
    private static bool s_toTitle;
    /// <summary>The title's world, so a test opened from the title comes back to the title.</summary>
    private static Colony.Core.ColonySim? s_titleSim;

    /// <summary>The scene's world is the title's backdrop, not a game.</summary>
    public bool OnTitle { get; private set; }
    private bool _titleShown;
    private float _titleTime;
    private Vector3 _titleCentre;

    private static int TitleSeed() =>
        int.TryParse(Arg("--title"), out int seed) ? seed : new System.Random().Next(1, 999_999);

    /// <summary>Every frame on the title: shows it once the first frame is up, then drifts the camera while it is open.</summary>
    private void TitleFrame(double delta)
    {
        if (!OnTitle) return;
        s_titleSim = _sim;
        if (!_titleShown)
        {
            if (_frames < 2) return; // after the first frame's own framing of the colony
            _titleShown = true;
            _ui.ShowTitle(Arg("--menu-page") ?? ""); // dev: --menu-page=new (load, settings...) for screenshots
            var mine = _sim.Colonists.ToList();
            var c = mine.Count > 0 ? mine.Aggregate(Vector3.Zero, (s, k) => s + SimSpace.TileCenter(k.Position)) / mine.Count : _world.Center;
            _titleCentre = c;
            _rig.Focus(c, 46f, yaw: 200f, pitch: -42f);
        }
        if (!_ui.MenuOpen) return; // stepped aside for a window (Settings): the player may look round meanwhile
        // A slow loop round the landing, a lap every five minutes: the colony slides by, and the land beyond it.
        _titleTime += (float)delta;
        float a = _titleTime * Mathf.Tau / 300f;
        float edge = 24f, w = _sim.World.Width - edge, d = _sim.World.Depth - edge;
        var at = _titleCentre + new Vector3(Mathf.Sin(a) * 30f, 0, (1 - Mathf.Cos(a)) * -18f);
        _rig.Position = new Vector3(Mathf.Clamp(at.X, edge, w), _rig.Position.Y, Mathf.Clamp(at.Z, edge, d));
    }

    /// <summary>Back to the title from a game (the menu's Quit to title): the game is autosaved first if it can be.</summary>
    public void QuitToTitle()
    {
        if (Online) return;
        if (Shareable && s_client == null) SaveAs("Autosave");
        s_toTitle = true;
        s_home = null;
        s_launch = null;
        s_launchResult = null;
        s_player = 0;
        GetTree().ReloadCurrentScene();
    }
}
