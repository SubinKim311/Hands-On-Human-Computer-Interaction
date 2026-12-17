using UnityEngine;

/// <summary>
/// Sounds of the game: background music, coin pickup and engine.
/// - Music and engine loop seamlessly: their end crossfades into their start (see CrossfadeLoop).
/// - Coin: the silence at the start of the coin sound is cut off, and the sound starts just before the ship reaches the coin.
/// - Music fades under the engine: you hear it fully at idle, the engine covers it at full power.
/// - Engine: one engine loop, shaped procedurally. The engine speed (RPM) follows the throttle with inertia:
///   it spools up when the pilot pushes the throttle and winds down more slowly when they pull it back.
///   Pitch follows the RPM, volume and brightness follow the engine power, and the engine sounds strained
///   while accelerating. The coin boost pushes it a bit further (afterburner). When the ship is broken,
///   the engine dies out; it spools back up after the repair.
/// </summary>
public class ShipAudio : MonoBehaviour
{
    [SerializeField] SpaceshipController m_Ship;

    [Header("Music")]
    [SerializeField] AudioClip m_Music;
    [Range(0f, 1f)]
    [SerializeField] float m_MusicVolume = 0.35f;
    [Tooltip("Crossfade between the end and the start of the music when it loops, in seconds.")]
    [SerializeField] float m_MusicCrossfade = 6f;
    [Tooltip("How much the music is lowered when the engine is at full power (0 = not at all, 1 = silent).")]
    [Range(0f, 1f)]
    [SerializeField] float m_MusicDucking = 0.7f;

    [Header("Coin")]
    [SerializeField] AudioClip m_CoinSound;
    [Range(0f, 1f)]
    [SerializeField] float m_CoinVolume = 0.8f;
    [Tooltip("Level (0 to 1, compared to the loudest moment) where the coin's ding starts; everything before it is cut off.")]
    [Range(0.01f, 1f)]
    [SerializeField] float m_CoinAttackLevel = 0.3f;
    [Tooltip("The coin sound starts this long before the ship reaches the coin, so it is heard right on time despite the audio delay, in seconds.")]
    [SerializeField] float m_CoinSoundLead = 0.12f;

    [Header("Engine")]
    [SerializeField] AudioClip m_EngineLoop;
    [Tooltip("Engine volume when idle and at full power.")]
    [SerializeField] Vector2 m_EngineVolume = new Vector2(0.15f, 1f);
    [Tooltip("Engine pitch when idle and at full power.")]
    [SerializeField] Vector2 m_EnginePitch = new Vector2(0.7f, 1.3f);
    [Tooltip("Extra pitch at the maximum coin boost.")]
    [SerializeField] float m_BoostPitch = 0.2f;
    [Tooltip("Engine brightness (low-pass cutoff, in Hz) when idle and at full power.")]
    [SerializeField] Vector2 m_EngineBrightness = new Vector2(2500f, 16000f);
    [Tooltip("Time for the engine to spool up from idle to full power, in seconds.")]
    [SerializeField] float m_SpoolUpTime = 2.5f;
    [Tooltip("Time for the engine to wind down from full power to idle, in seconds.")]
    [SerializeField] float m_SpoolDownTime = 4f;
    [Tooltip("Extra volume and pitch while the engine is spooling up (strain).")]
    [SerializeField] float m_Strain = 0.3f;
    [Tooltip("Crossfade between the end and the start of the engine sound when it loops, in seconds.")]
    [SerializeField] float m_EngineCrossfade = 3f;

    CrossfadeLoop m_MusicLoop;
    CrossfadeLoop m_EngineSound;
    AudioLowPassFilter m_EngineFilter;
    AudioSource m_CoinSource;
    AudioClip m_CoinClip;
    float m_Rpm;     // Engine speed, from 0 (idle) to 1 (full power), a bit more with the boost
    float m_Running = 1f; // 1 = engine running, 0 = engine dead (broken ship)
    int m_LastCoinCount;
    readonly System.Collections.Generic.HashSet<Coin> m_AnnouncedCoins = new System.Collections.Generic.HashSet<Coin>();
    readonly System.Collections.Generic.List<float> m_AnnouncedTimes = new System.Collections.Generic.List<float>();
    readonly Collider[] m_Overlaps = new Collider[32]; // Reused every frame: no memory garbage, no hiccups

    void Start()
    {
        // Music and engine loop with a crossfade, so their end flows into their start without a jump.
        if (m_Music != null)
        {
            m_MusicLoop = new CrossfadeLoop(AddChild("Music"), m_Music, m_MusicCrossfade) { Volume = m_MusicVolume };
            m_MusicLoop.Play();
        }

        if (m_CoinSound != null)
        {
            m_CoinSource = AddChild("Coin Sound").AddComponent<AudioSource>();
            m_CoinSource.playOnAwake = false;
            m_CoinSource.spatialBlend = 0f;
            m_CoinClip = CutSilence(m_CoinSound, m_CoinAttackLevel);
        }

        if (m_EngineLoop != null)
        {
            var engine = AddChild("Engine Sound");
            m_EngineSound = new CrossfadeLoop(engine, m_EngineLoop, m_EngineCrossfade);
            m_EngineFilter = engine.AddComponent<AudioLowPassFilter>(); // Applies to both copies of the loop
            m_EngineSound.Play(Random.Range(0f, m_EngineLoop.length)); // Not always the same start
        }

        m_LastCoinCount = ScoreManager.Coins;
    }

    void Update()
    {
        if (m_CoinClip != null)
            UpdateCoinSound();

        // Music fades under the engine: full music at idle, mostly engine at full power.
        if (m_MusicLoop != null)
        {
            m_MusicLoop.Volume = m_MusicVolume * (1f - m_MusicDucking * Mathf.Clamp01(m_Rpm) * m_Running);
            m_MusicLoop.Update();
        }

        if (m_EngineSound != null && m_Ship != null)
        {
            UpdateEngine();
            m_EngineSound.Update();
        }
    }

    /// <summary>
    /// Plays the coin sound slightly before the ship reaches a coin (its hull, moved forward by the lead time,
    /// already touches it), so the sound is on time. Coins caught without warning still get their sound.
    /// </summary>
    void UpdateCoinSound()
    {
        var hull = m_Ship != null ? m_Ship.Hull : null;
        if (hull != null && m_CoinSoundLead > 0f)
        {
            var t = hull.transform;
            var ahead = t.TransformPoint(hull.center) + m_Ship.transform.forward * (m_Ship.Speed * m_CoinSoundLead);
            var halfSize = Vector3.Scale(hull.size * 0.5f, t.lossyScale);
            var count = Physics.OverlapBoxNonAlloc(ahead, halfSize, m_Overlaps, t.rotation, ~0, QueryTriggerInteraction.Collide);
            for (var i = 0; i < count; i++)
            {
                var coin = m_Overlaps[i].GetComponentInParent<Coin>();
                if (coin != null && m_AnnouncedCoins.Add(coin))
                {
                    m_CoinSource.PlayOneShot(m_CoinClip, m_CoinVolume);
                    m_AnnouncedTimes.Add(Time.time);
                }
            }
        }

        // Each coin actually caught: silent if it was announced just before, otherwise play the sound now.
        var caught = ScoreManager.Coins - m_LastCoinCount;
        m_LastCoinCount = ScoreManager.Coins;
        m_AnnouncedTimes.RemoveAll(time => Time.time - time > m_CoinSoundLead + 0.4f);
        for (var i = 0; i < caught; i++)
        {
            if (m_AnnouncedTimes.Count > 0)
                m_AnnouncedTimes.RemoveAt(0);
            else
                m_CoinSource.PlayOneShot(m_CoinClip, m_CoinVolume);
        }
        m_AnnouncedCoins.RemoveWhere(coin => coin == null);
    }

    void UpdateEngine()
    {
        // Target engine speed: throttle, plus a bit more with the coin boost (afterburner).
        var target = m_Ship.Thrust + m_Ship.BoostRatio * 0.3f;

        // Inertia: spools up and winds down progressively, slower when winding down.
        var rate = target > m_Rpm ? 1f / m_SpoolUpTime : 1f / m_SpoolDownTime;
        m_Rpm = Mathf.MoveTowards(m_Rpm, target, rate * Time.deltaTime);
        var strain = Mathf.Clamp01(target - m_Rpm) * m_Strain; // While accelerating

        // Broken ship: the engine dies out in about 1.5 s; repaired: it comes back.
        m_Running = Mathf.MoveTowards(m_Running, m_Ship.IsBroken ? 0f : 1f, Time.deltaTime / 1.5f);

        var power = Mathf.Clamp01(m_Rpm);
        m_EngineSound.Volume = Mathf.Clamp01((Mathf.Lerp(m_EngineVolume.x, m_EngineVolume.y, power) + strain) * m_Running);
        var pitch = Mathf.Lerp(m_EnginePitch.x, m_EnginePitch.y, power) + m_Ship.BoostRatio * m_BoostPitch + strain * 0.3f;
        m_EngineSound.Pitch = Mathf.Lerp(0.2f, pitch, m_Running); // Dying engine: pitch falls
        m_EngineFilter.cutoffFrequency = Mathf.Lerp(m_EngineBrightness.x, m_EngineBrightness.y, power * power) * Mathf.Lerp(0.3f, 1f, m_Running);
    }

    /// <summary>
    /// Copy of the clip starting just before the first moment its level reaches the given part of its loudest level,
    /// so the sound's attack is heard right away.
    /// </summary>
    static AudioClip CutSilence(AudioClip clip, float attackLevel)
    {
        var data = new float[clip.samples * clip.channels];
        if (!clip.GetData(data, 0))
            return clip;

        var loudest = 0f;
        foreach (var sample in data)
            loudest = Mathf.Max(loudest, Mathf.Abs(sample));

        var attack = 0;
        while (attack < data.Length && Mathf.Abs(data[attack]) < loudest * attackLevel)
            attack++;

        // Keep 5 ms before the attack, so it isn't cut sharply.
        var startFrame = Mathf.Max(0, attack / clip.channels - (int)(clip.frequency * 0.005f));
        var frames = clip.samples - startFrame;
        var trimmed = new float[frames * clip.channels];
        System.Array.Copy(data, startFrame * clip.channels, trimmed, 0, trimmed.Length);

        var result = AudioClip.Create(clip.name + " (trimmed)", frames, clip.channels, clip.frequency, false);
        result.SetData(trimmed, 0);
        return result;
    }

    GameObject AddChild(string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        return go;
    }
}
