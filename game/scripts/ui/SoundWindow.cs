using System;
using ColonyGame.Audio;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// Sound and alerts (main menu and the title's Settings): a volume slider for each bus (master, interface clicks, alert
/// chimes, the world) and a mute, a sample of each chime, and what a big threat's letter does to the game speed (keep
/// going, back to normal speed, pause). Changes apply at once and are kept with the other preferences
/// (user://glyph_ui.json).
/// </summary>
public partial class SoundWindow : GlyphWindow
{
    public SoundWindow() : base("sound", "Sound", "♫", "accent", "")
    {
        MinCols = 40;
        MinRows = 12;
        Default = new WindowState { X = -48, Y = 3, W = 46, H = 22 };
    }

    private static readonly string[] Speeds = ["off", "slow", "pause"];

    protected override void Build()
    {
        var o = GlyphTheme.Options;
        Content.AddChild(new GlyphSection("Volume"));
        Content.AddChild(new GlyphSwitch("Mute everything", o.Muted, on => Change(x => x.Muted = on)).WithTip("Silences every sound (the volumes are kept)"));
        Content.AddChild(Slider("Master", o.VolumeMaster, v => o.VolumeMaster = v, Sound.Info, "Everything the game plays"));
        Content.AddChild(Slider("Interface", o.VolumeUi, v => o.VolumeUi = v, Sound.Click, "Clicks on buttons, switches and rows"));
        Content.AddChild(Slider("Alerts", o.VolumeAlerts, v => o.VolumeAlerts = v, Sound.Warning, "The chimes of letters as they come in: one for each kind of news"));
        Content.AddChild(Slider("World", o.VolumeWorld, v => o.VolumeWorld = v, Sound.Rumble, "Sounds of the world itself (for now, the rumble of a cave-in)"));

        Content.AddChild(G.Gap());
        Content.AddChild(new GlyphSection("Chimes"));
        var chimes = new HBoxContainer();
        chimes.AddChild(G.Button(" Threat ", () => Sfx.Play(Sound.Threat), "A raid, a death, someone taken"));
        chimes.AddChild(G.Button(" Warning ", () => Sfx.Play(Sound.Warning), "A loss, a cave-in, a worry"));
        chimes.AddChild(G.Button(" Good ", () => Sfx.Play(Sound.Good), "A newcomer, a relic, good news"));
        chimes.AddChild(G.Button(" Word ", () => Sfx.Play(Sound.Info), "An envoy, a trade offer"));
        Content.AddChild(chimes);

        Content.AddChild(G.Gap());
        Content.AddChild(new GlyphSection("Alerts"));
        var row = new HBoxContainer();
        row.AddChild(G.Text("On a big threat", "Dim", cols: 16));
        row.AddChild(new GlyphSegmented(["Keep going", "Normal speed", "Pause"], Math.Max(0, Array.IndexOf(Speeds, o.ThreatSpeed)),
            i => Change(x => x.ThreatSpeed = Speeds[i]))
        {
            Tips = ["A raid's letter changes nothing", "A raid's letter drops fast-forward back to normal speed", "A raid's letter pauses the game (Space resumes)"],
        });
        Content.AddChild(row);
        Content.AddChild(G.Para("Letters for big events come in on the right edge under the HUD, with ongoing problems above them. " +
                                "Click one to go there and read it; right-click to dismiss.", "Faint"));
        Footer.AddChild(G.Para("Changes apply at once and are kept for every game.", "Faint"));
    }

    private static void Change(Action<GlyphOptions> change)
    {
        change(GlyphTheme.Options);
        Sfx.ApplyVolumes();
        GlyphTheme.SaveSoon();
    }

    private static Control Slider(string label, float value, Action<float> set, Sound sample, string tip)
    {
        var row = new HBoxContainer();
        row.AddChild(G.Text(label, "Text", cols: 12));
        row.AddChild(new GlyphSlider(0, 1, 0.05, value, v => v <= 0 ? "off" : $"{v * 100:0}%", v =>
        {
            Change(_ => set((float)v));
            Sfx.Play(sample); // hear it as it changes (a burst of steps plays once)
        }));
        row.WithTip(tip);
        row.MouseFilter = Control.MouseFilterEnum.Pass;
        return row;
    }
}
