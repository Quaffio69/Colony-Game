using System;
using Godot;

namespace ColonyGame.Audio;

/// <summary>
/// The game's first sounds, made in code (there are no audio assets): short mono 16-bit clips synthesised once at
/// startup into <see cref="AudioStreamWav"/>s. Soft bell and marimba tones for the alert chimes (each severity its own
/// small figure: rising for good news, a single ping for word, a falling pair for a worry, a low triple pulse for a
/// threat), a dry tick for UI clicks and a low rumble for cave-ins. Deterministic: noise is a fixed-seed hash.
/// </summary>
public static class SoundSynth
{
    public const int Rate = 44100;

    /// <summary>A UI click: a short damped tick (about 30 ms).</summary>
    public static AudioStreamWav Click()
    {
        var s = new float[(int)(Rate * 0.035)];
        for (int i = 0; i < s.Length; i++)
        {
            float t = i / (float)Rate;
            float env = MathF.Exp(-t * 180f);
            s[i] = env * (0.55f * MathF.Sin(Tau * 1750f * t) + 0.25f * MathF.Sin(Tau * 3100f * t) + 0.2f * Noise(i) * MathF.Exp(-t * 600f));
        }
        return Wav(s, 0.32f);
    }

    /// <summary>Good news: two bell notes rising a fifth (C6, G6).</summary>
    public static AudioStreamWav Good()
    {
        var s = new float[(int)(Rate * 0.9)];
        Bell(s, 0.00f, 1046.5f, 0.8f, 5.5f);
        Bell(s, 0.11f, 1568.0f, 0.75f, 5f);
        return Wav(s, 0.42f);
    }

    /// <summary>Word of something: one soft bell (A5) with a quiet octave shimmer.</summary>
    public static AudioStreamWav Info()
    {
        var s = new float[(int)(Rate * 0.8)];
        Bell(s, 0.00f, 880f, 0.8f, 6f);
        Bell(s, 0.00f, 1760f, 0.15f, 9f);
        return Wav(s, 0.38f);
    }

    /// <summary>A worry: a wooden marimba pair falling a major third (E5, C5).</summary>
    public static AudioStreamWav Warning()
    {
        var s = new float[(int)(Rate * 0.75)];
        Marimba(s, 0.00f, 659.3f, 0.9f);
        Marimba(s, 0.14f, 523.3f, 0.9f);
        return Wav(s, 0.5f);
    }

    /// <summary>A threat: three low, round pulses (D4 over A3), the last held a little, then a bell above to cut through.</summary>
    public static AudioStreamWav Threat()
    {
        var s = new float[(int)(Rate * 1.0)];
        float[] at = [0f, 0.16f, 0.32f];
        for (int k = 0; k < at.Length; k++)
        {
            float len = k == at.Length - 1 ? 0.42f : 0.12f;
            Horn(s, at[k], 293.7f, len, 0.8f);
            Horn(s, at[k], 220.0f, len, 0.45f);
        }
        Bell(s, 0.32f, 1174.7f, 0.22f, 7f);
        return Wav(s, 0.5f);
    }

    /// <summary>A cave-in far off: low, filtered noise that swells and dies away (about 1.4 s).</summary>
    public static AudioStreamWav Rumble()
    {
        var s = new float[(int)(Rate * 1.4)];
        float lp1 = 0, lp2 = 0;
        for (int i = 0; i < s.Length; i++)
        {
            float t = i / (float)Rate;
            float env = MathF.Min(1f, t / 0.08f) * MathF.Exp(-t * 2.6f);
            lp1 += (Noise(i) - lp1) * 0.02f; // two one-pole low-passes: a deep rumble, no hiss
            lp2 += (lp1 - lp2) * 0.05f;
            s[i] = env * (lp2 * 9f + 0.25f * MathF.Sin(Tau * 48f * t) * MathF.Exp(-t * 4f));
        }
        return Wav(s, 0.7f);
    }

    // ---- Voices -----------------------------------------------------------------------------------------

    private const float Tau = MathF.PI * 2;

    /// <summary>A glassy bell: inharmonic partials, a 4 ms attack and an exponential decay (higher partials die faster).</summary>
    private static void Bell(float[] s, float start, float freq, float amp, float decay)
    {
        float[] ratio = [1f, 2.0f, 2.76f, 5.4f];
        float[] gain = [1f, 0.45f, 0.25f, 0.08f];
        int i0 = (int)(start * Rate);
        for (int i = i0; i < s.Length; i++)
        {
            float t = (i - i0) / (float)Rate;
            float attack = MathF.Min(1f, t / 0.004f);
            float v = 0;
            for (int p = 0; p < ratio.Length; p++) v += gain[p] * MathF.Exp(-t * decay * (1 + p * 0.7f)) * MathF.Sin(Tau * freq * ratio[p] * t);
            s[i] += amp * attack * v;
        }
    }

    /// <summary>A marimba bar: the fundamental and a quickly fading fourth partial (the wooden knock).</summary>
    private static void Marimba(float[] s, float start, float freq, float amp)
    {
        int i0 = (int)(start * Rate);
        for (int i = i0; i < s.Length; i++)
        {
            float t = (i - i0) / (float)Rate;
            float attack = MathF.Min(1f, t / 0.003f);
            float v = MathF.Exp(-t * 7f) * MathF.Sin(Tau * freq * t) + 0.35f * MathF.Exp(-t * 30f) * MathF.Sin(Tau * freq * 3.93f * t);
            s[i] += amp * attack * v;
        }
    }

    /// <summary>A round horn-like pulse: the first five harmonics, softened, with a short swell and release.</summary>
    private static void Horn(float[] s, float start, float freq, float length, float amp)
    {
        int i0 = (int)(start * Rate);
        int n = (int)((length + 0.12f) * Rate);
        for (int i = i0; i < Math.Min(s.Length, i0 + n); i++)
        {
            float t = (i - i0) / (float)Rate;
            float env = MathF.Min(1f, t / 0.015f) * (t < length ? 1f : MathF.Exp(-(t - length) * 30f));
            float v = 0;
            for (int h = 1; h <= 5; h++) v += MathF.Sin(Tau * freq * h * t) / (h * h * 0.8f + 0.2f);
            s[i] += amp * env * v * 0.6f;
        }
    }

    /// <summary>White noise in -1..1 from a fixed integer hash (the same every run).</summary>
    private static float Noise(int i)
    {
        uint x = (uint)i * 747796405u + 2891336453u;
        x = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
        x = (x >> 22) ^ x;
        return x / (float)uint.MaxValue * 2f - 1f;
    }

    /// <summary>Normalises to a peak of <paramref name="peak"/>, fades the last 10 ms out, and packs 16-bit PCM.</summary>
    private static AudioStreamWav Wav(float[] s, float peak)
    {
        float max = 1e-6f;
        foreach (var v in s) max = MathF.Max(max, MathF.Abs(v));
        int fade = Math.Min(s.Length, Rate / 100);
        var bytes = new byte[s.Length * 2];
        for (int i = 0; i < s.Length; i++)
        {
            float v = s[i] / max * peak;
            if (i >= s.Length - fade) v *= (s.Length - i) / (float)fade;
            short q = (short)Math.Clamp((int)MathF.Round(v * 32767f), short.MinValue, short.MaxValue);
            bytes[2 * i] = (byte)(q & 0xff);
            bytes[2 * i + 1] = (byte)((q >> 8) & 0xff);
        }
        return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = Rate, Stereo = false, Data = bytes };
    }
}
