using UnityEngine;

/// <summary>
/// Short sounds made by code (no audio files): beeps, ticks, chimes and buzzes for the menus, the timer and the
/// headset repair (see HeadsetRepair).
/// </summary>
public static class Tones
{
    const int k_Rate = 44100;

    static AudioClip s_Beep, s_Tick, s_Chime, s_Buzz, s_TimeUp, s_Click, s_Tone;

    /// <summary>Short, sharp beep (guidance).</summary>
    public static AudioClip Beep => s_Beep != null ? s_Beep : s_Beep = Notes("Beep", 0.08f, 1f, 1320f);
    /// <summary>Very short tick (progress of the headset turn).</summary>
    public static AudioClip Tick => s_Tick != null ? s_Tick : s_Tick = Notes("Tick", 0.035f, 1f, 2200f);
    /// <summary>Rising bright arpeggio: success.</summary>
    public static AudioClip Chime => s_Chime != null ? s_Chime : s_Chime = Notes("Chime", 0.9f, 0.12f, 784f, 988f, 1175f, 1568f);
    /// <summary>Low buzz: wrong.</summary>
    public static AudioClip Buzz => s_Buzz != null ? s_Buzz : s_Buzz = Square("Buzz", 0.4f, 150f);
    /// <summary>Falling three notes: the time is up.</summary>
    public static AudioClip TimeUp => s_TimeUp != null ? s_TimeUp : s_TimeUp = Notes("Time Up", 1.2f, 0.25f, 880f, 698f, 523f);
    /// <summary>Soft click: a button is pressed.</summary>
    public static AudioClip Click => s_Click != null ? s_Click : s_Click = Notes("Click", 0.05f, 1f, 900f);

    /// <summary>Steady tone, to loop (guidance: right there).</summary>
    public static AudioClip Tone => s_Tone != null ? s_Tone : s_Tone = Steady("Tone", 0.5f, 1320f);

    /// <summary>A copy of the sound, this many times louder (cut at the loudest a sound can be).</summary>
    public static AudioClip Louder(AudioClip clip, float gain)
    {
        var samples = new float[clip.samples * clip.channels];
        clip.GetData(samples, 0);
        for (var i = 0; i < samples.Length; i++)
            samples[i] = Mathf.Clamp(samples[i] * gain, -1f, 1f);
        var louder = AudioClip.Create(clip.name + " (louder)", clip.samples, clip.channels, clip.frequency, false);
        louder.SetData(samples, 0);
        return louder;
    }

    /// <summary>Plays a sound that is heard even while the game is paused (AudioListener.pause).</summary>
    public static AudioSource Source(GameObject owner)
    {
        var source = owner.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.ignoreListenerPause = true;
        return source;
    }

    // Sine notes starting one after the other (spacing in seconds), each with a fast attack and a bell-like decay.
    static AudioClip Notes(string name, float length, float spacing, params float[] frequencies)
    {
        var samples = new float[Mathf.CeilToInt(length * k_Rate)];
        for (var n = 0; n < frequencies.Length; n++)
        {
            var start = Mathf.RoundToInt(n * spacing * k_Rate);
            var noteLength = samples.Length - start;
            for (var i = 0; i < noteLength; i++)
            {
                var t = i / (float)k_Rate;
                var envelope = Mathf.Min(1f, t / 0.004f) * Mathf.Exp(-t * 6f / Mathf.Max(0.05f, length - n * spacing));
                var end = Mathf.Clamp01((noteLength - i) / (0.005f * k_Rate)); // No click at the end
                samples[start + i] += 0.6f * envelope * end * Mathf.Sin(2f * Mathf.PI * frequencies[n] * t);
            }
        }
        return Clip(name, samples);
    }

    // A plain sine, a whole number of periods long: loops without a click.
    static AudioClip Steady(string name, float length, float frequency)
    {
        var periods = Mathf.Max(1, Mathf.RoundToInt(length * frequency));
        var samples = new float[Mathf.RoundToInt(periods / frequency * k_Rate)];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = 0.6f * Mathf.Sin(2f * Mathf.PI * periods * i / samples.Length);
        return Clip(name, samples);
    }

    static AudioClip Square(string name, float length, float frequency)
    {
        var samples = new float[Mathf.CeilToInt(length * k_Rate)];
        for (var i = 0; i < samples.Length; i++)
        {
            var t = i / (float)k_Rate;
            var envelope = Mathf.Min(1f, t / 0.01f) * Mathf.Clamp01((length - t) / 0.05f);
            samples[i] = 0.35f * envelope * Mathf.Sign(Mathf.Sin(2f * Mathf.PI * frequency * t));
        }
        return Clip(name, samples);
    }

    static AudioClip Clip(string name, float[] samples)
    {
        var clip = AudioClip.Create(name, samples.Length, 1, k_Rate, false);
        clip.SetData(samples, 0);
        return clip;
    }
}
