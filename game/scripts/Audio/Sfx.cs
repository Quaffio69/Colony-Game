using System;
using Godot;
using ColonyGame.UI;

namespace ColonyGame.Audio;

/// <summary>The game's sounds (all made by <see cref="SoundSynth"/>).</summary>
public enum Sound { Click, Good, Info, Warning, Threat, Rumble }

/// <summary>
/// The audio layer: the bus layout (Master, and UI, Alerts and World sending to it), the sounds made once at startup, a
/// few players per bus, and the volumes from the Sound window (<see cref="GlyphOptions"/>). Lives under the game's UI
/// (worlds swap by scene reload; the buses and the sounds outlast it). <see cref="Play"/> is safe to call at any time:
/// with no layer up (tests, headless runs) it does nothing. A sound asked for again within a moment plays once.
/// </summary>
public partial class Sfx : Node
{
    public static Sfx? Instance { get; private set; }

    public const string UiBus = "UI", AlertsBus = "Alerts", WorldBus = "World";

    private static AudioStreamWav[]? _streams;
    private readonly AudioStreamPlayer[][] _players = new AudioStreamPlayer[3][];
    private readonly int[] _next = new int[3];
    private readonly double[] _last = new double[Enum.GetValues<Sound>().Length];

    public override void _EnterTree()
    {
        Instance = this;
        EnsureBuses();
        ApplyVolumes();
        _streams ??= [SoundSynth.Click(), SoundSynth.Good(), SoundSynth.Info(), SoundSynth.Warning(), SoundSynth.Threat(), SoundSynth.Rumble()];
        string[] buses = [UiBus, AlertsBus, WorldBus];
        for (int b = 0; b < buses.Length; b++)
        {
            _players[b] = new AudioStreamPlayer[b == 0 ? 3 : 2];
            for (int i = 0; i < _players[b].Length; i++)
            {
                var p = new AudioStreamPlayer { Bus = buses[b] };
                AddChild(p);
                _players[b][i] = p;
            }
        }
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>Plays a sound on its bus (clicks on UI, chimes on Alerts, the rumble on World).</summary>
    public static void Play(Sound sound) => Instance?.PlayNow(sound);

    /// <summary>A UI click (buttons, switches, rows).</summary>
    public static void Click() => Play(Sound.Click);

    private void PlayNow(Sound sound)
    {
        if (_streams == null) return;
        double now = Time.GetTicksMsec() / 1000.0;
        if (now - _last[(int)sound] < (sound == Sound.Click ? 0.05 : 0.35)) return; // a burst of the same is one sound
        _last[(int)sound] = now;
        int bus = sound switch { Sound.Click => 0, Sound.Rumble => 2, _ => 1 };
        var pool = _players[bus];
        var player = pool[_next[bus]];
        _next[bus] = (_next[bus] + 1) % pool.Length;
        player.Stream = _streams[(int)sound];
        player.Play();
    }

    /// <summary>Makes the UI, Alerts and World buses (sending to Master) if the project's layout lacks them.</summary>
    public static void EnsureBuses()
    {
        foreach (var name in new[] { UiBus, AlertsBus, WorldBus })
        {
            if (AudioServer.GetBusIndex(name) >= 0) continue;
            AudioServer.AddBus();
            int i = AudioServer.BusCount - 1;
            AudioServer.SetBusName(i, name);
            AudioServer.SetBusSend(i, "Master");
        }
    }

    /// <summary>Sets every bus from the options (a volume of 0 mutes its bus; Mute silences Master).</summary>
    public static void ApplyVolumes()
    {
        EnsureBuses();
        var o = GlyphTheme.Options;
        Set("Master", o.VolumeMaster, o.Muted);
        Set(UiBus, o.VolumeUi, false);
        Set(AlertsBus, o.VolumeAlerts, false);
        Set(WorldBus, o.VolumeWorld, false);
    }

    private static void Set(string bus, float volume, bool mute)
    {
        int i = AudioServer.GetBusIndex(bus);
        if (i < 0) return;
        // A slider is linear to the ear rather than to the signal: square it (half way is about -12 dB).
        float v = Math.Clamp(volume, 0f, 1f);
        AudioServer.SetBusVolumeDb(i, v <= 0 ? -80f : Mathf.LinearToDb(v * v));
        AudioServer.SetBusMute(i, mute || v <= 0);
    }
}
