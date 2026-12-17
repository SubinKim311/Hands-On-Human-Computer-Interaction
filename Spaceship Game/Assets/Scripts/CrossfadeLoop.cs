using UnityEngine;

/// <summary>
/// Plays a clip in a seamless loop, even if its end and its start don't match (or the file has small gaps):
/// shortly before the end, a second copy starts from the beginning and the two crossfade (equal power, no volume dip).
/// Uses two AudioSources on the same GameObject, so audio filters on that GameObject apply to both.
/// Call Update() every frame.
/// </summary>
public class CrossfadeLoop
{
    readonly AudioClip m_Clip;
    readonly float m_CrossfadeTime;
    AudioSource m_Current;
    AudioSource m_Next;

    /// <summary>Overall volume (0 to 1).</summary>
    public float Volume { get; set; } = 1f;

    /// <summary>Playback speed and pitch (1 = normal).</summary>
    public float Pitch { get; set; } = 1f;

    public CrossfadeLoop(GameObject owner, AudioClip clip, float crossfadeTime)
    {
        m_Clip = clip;
        m_CrossfadeTime = Mathf.Min(crossfadeTime, clip.length * 0.5f);
        m_Current = CreateSource(owner);
        m_Next = CreateSource(owner);
    }

    public void Play(float startTime = 0f)
    {
        m_Current.time = Mathf.Clamp(startTime, 0f, m_Clip.length - m_CrossfadeTime);
        m_Current.Play();
    }

    public void Update()
    {
        m_Current.pitch = m_Next.pitch = Mathf.Max(Pitch, 0.01f);

        // Time left before the end, in real seconds (a higher pitch plays faster).
        var remaining = (m_Clip.length - m_Current.time) / m_Current.pitch;
        if (!m_Next.isPlaying && m_Current.isPlaying && remaining <= m_CrossfadeTime)
        {
            m_Next.time = 0f;
            m_Next.Play();
        }

        if (m_Next.isPlaying)
        {
            // Crossfade: the ending copy fades out while the new one fades in.
            var t = m_Current.isPlaying ? Mathf.Clamp01(1f - remaining / m_CrossfadeTime) : 1f;
            m_Current.volume = Volume * Mathf.Cos(t * Mathf.PI * 0.5f);
            m_Next.volume = Volume * Mathf.Sin(t * Mathf.PI * 0.5f);

            if (t >= 1f)
            {
                m_Current.Stop();
                (m_Current, m_Next) = (m_Next, m_Current);
            }
        }
        else
        {
            m_Current.volume = Volume;
        }
    }

    AudioSource CreateSource(GameObject owner)
    {
        var source = owner.AddComponent<AudioSource>();
        source.clip = m_Clip;
        source.loop = false;
        source.playOnAwake = false;
        source.spatialBlend = 0f; // Heard the same in the whole cockpit
        return source;
    }
}
