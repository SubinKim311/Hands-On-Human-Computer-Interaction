using UnityEngine;

/// <summary>
/// Game 2's repair, in the real world (see GameSession): replaces the space walk.
/// 1. The pilot asks for the repair (A): the game freezes and blurs, and a tutorial explains what to do, step by step
///    (a ring shows the time left on each step; arrows go to the previous / next one).
/// 2. The player stands up and takes the headset off, holding it in both hands, lenses toward them. Their chair is now
///    the ship: the damage is somewhere around it (the side the asteroid hit; never right in front of the chair).
/// 3. Walking around the chair, the headset beeps: louder on the right speaker = keep going right, on the left = go
///    left; the closer to the damage, the more even (and faster) the beeps. Facing the damage: one continuous tone.
/// 4. There, the player turns the headset a full circle around its front axis (like a steering wheel, to "aim").
///    Right place: a bright chime, the ship is repaired. Wrong place: a low buzz, keep looking.
/// 5. The player puts the headset back on and sits down: once the head is back where it was, the game goes on.
/// Everything happens in the real room: positions are read in the rig's tracking space (the room), not the ship's.
/// Note: a Quest pauses the game when it is taken off, unless its proximity sensor is disabled.
/// </summary>
public class HeadsetRepair : MonoBehaviour
{
    [SerializeField] SpaceshipController m_Ship;
    [SerializeField] ShipHealth m_Health;

    [Header("Messages")]
    [SerializeField] string m_Title = "Repair the ship";
    [Tooltip("The steps, shown one at a time (1 or 2 lines each), each followed by its video (Resources/Videos/" +
             "RepairingTuto1, 2...), in a loop until the repair is done. Rich text: <b>bold</b>, <color=#FFCC33>color</color>.")]
    [TextArea(2, 4)]
    [SerializeField] string[] m_StepTexts =
    {
        "<color=#FFCC33><b>Stand up</b></color> and <color=#FFCC33><b>take off</b></color> the headset: your chair is the ship.",
        "<color=#FFCC33><b>Walk around the chair</b></color>, toward the side that beeps.",
        "Continuous tone: you found it! <color=#FFCC33><b>Turn the headset</b></color> one full circle.",
        "At the <color=#FFCC33><b>success sound</b></color>, put the headset <color=#FFCC33><b>back on</b></color> and <color=#FFCC33><b>sit down</b></color>.",
    };
    [Tooltip("Shown first, alone in front of the player (once per repair), before the tutorial: watch it all before starting.")]
    [TextArea(2, 4)]
    [SerializeField] string m_IntroText = "Before you start, <color=#FFCC33><b>watch ALL the steps</b></color> of the tutorial: once the headset is off, you won't see them anymore.";
    [Tooltip("How long that warning is shown, in seconds.")]
    [SerializeField] float m_IntroTime = 4f;
    [Tooltip("Width and height of a step's text, in meters (before the panel's scale).")]
    [SerializeField] Vector2 m_StepSize = new Vector2(0.46f, 0.06f);
    [Tooltip("Height of the video, in meters (before the panel's scale); its width follows the video's shape.")]
    [SerializeField] float m_VideoHeight = 0.25f;
    [Tooltip("A step's text is shown this long before its video starts, in seconds.")]
    [SerializeField] float m_TextFirstTime = 1.5f;
    [Tooltip("Fade in and out of each video, in seconds.")]
    [SerializeField] float m_VideoFadeTime = 0.5f;
    [Tooltip("Replaces the title once repaired.")]
    [SerializeField] string m_DoneTitle = "Repaired!";
    [Tooltip("Replaces the steps once repaired.")]
    [SerializeField] string m_DoneMessage = "Put the headset back on and <b>sit down</b>.";

    [Header("Finding the damage")]
    [Tooltip("The damage is never closer than this to the front of the chair (where the legs or a desk are), in degrees.")]
    [SerializeField] float m_AvoidFront = 50f;
    [Tooltip("Facing the damage: within this angle around the chair, in degrees.")]
    [SerializeField] float m_OnTargetAngle = 15f;
    [Tooltip("Farther than this around the chair, in degrees, the beeps are fully on one side.")]
    [SerializeField] float m_FullPanAngle = 90f;
    [Tooltip("Time between beeps, far from the damage and right next to it, in seconds (facing it: one continuous tone).")]
    [SerializeField] Vector2 m_BeepTimes = new Vector2(0.9f, 0.1f);
    [Tooltip("Loudness of the repair's sounds, compared to the other sounds of the game (they are louder, heard with the headset held in the hands).")]
    [SerializeField] float m_Loudness = 2f;
    [Tooltip("The beeps start once the head is this far from where it was seated (the player stood up), in meters.")]
    [SerializeField] float m_StandUpDistance = 0.35f;
    [Tooltip("The message is shown at least this long before the beeps start, in seconds.")]
    [SerializeField] float m_ReadingTime = 4f;

    [Header("Aiming")]
    [Tooltip("Turn of the headset around its front axis to aim, in degrees.")]
    [SerializeField] float m_AimTurn = 360f;
    [Tooltip("The turn is forgotten after this long without turning, in seconds.")]
    [SerializeField] float m_AimForgetTime = 1.5f;

    [Header("Back in the seat")]
    [Tooltip("The head is back in the seat when closer than this to where it was, in meters...")]
    [SerializeField] float m_SeatedDistance = 0.3f;
    [Tooltip("...for this long, in seconds.")]
    [SerializeField] float m_SeatedTime = 1.5f;
    [Tooltip("Blur in and out, in seconds.")]
    [SerializeField] float m_BlurTime = 0.6f;

    enum Phase { Idle, Reading, Searching, Done }

    Phase m_Phase = Phase.Idle;
    Transform m_Head;          // The cockpit camera: the real headset
    Vector3 m_SeatedHead;      // Where the head was, seated (tracking space)
    Vector3 m_SeatForward;     // Where the seated player was looking (tracking space, flat): the ship's front
    Vector3 m_Chair;           // Center of the chair (tracking space, flat)
    float m_TargetAngle;       // Where the damage is around the chair, in degrees from the front, clockwise
    float m_PhaseTime;
    float m_NextBeep;
    float m_Turned;            // Turn of the headset around its front axis so far, in degrees
    float m_LastTurnTime;
    float m_NextTick;
    Vector3 m_LastUp;
    bool m_HasLastUp;
    float m_SeatedFor;
    BlurOverlay m_Blur;
    OverlayPanel m_Panel;
    TMPro.TextMeshPro m_Message;
    TMPro.TextMeshPro m_TitleText;
    AudioSource m_Audio;

    /// <summary>True from the repair request until the player is back in the seat.</summary>
    public bool Active => m_Phase != Phase.Idle;

    /// <summary>True while the instructions are being read (until the player stands up): the game's clock waits.</summary>
    public bool Reading => m_Phase == Phase.Reading;

    AudioSource m_Tone;        // Continuous tone, facing the damage
    AudioClip m_Beep, m_Tick, m_Chime, m_Buzz;

    void Awake()
    {
        m_Audio = Tones.Source(gameObject);
        m_Audio.volume = 1f;
        m_Tone = Tones.Source(gameObject);
        m_Tone.clip = Tones.Louder(Tones.Tone, m_Loudness);
        m_Tone.loop = true;
        m_Tone.volume = 0f;
        m_Beep = Tones.Louder(Tones.Beep, m_Loudness);
        m_Tick = Tones.Louder(Tones.Tick, m_Loudness);
        m_Chime = Tones.Louder(Tones.Chime, m_Loudness);
        m_Buzz = Tones.Louder(Tones.Buzz, m_Loudness);
    }

    /// <summary>The pilot asked for the repair (called by ShipHealth in Game 2).</summary>
    public void Begin()
    {
        if (Active || m_Ship == null)
            return;
        var camera = m_Ship.CockpitRig.GetComponentInChildren<Camera>();
        if (camera == null)
        {
            Finish();
            return;
        }

        // The room, seen from the rig's tracking space (the head's parent): y is up.
        m_Head = camera.transform;
        m_SeatedHead = m_Head.localPosition;
        // The ship's front (where the seated player faces; not where they look now: often down at the gauge).
        m_SeatForward = Flat(m_Head.parent != null ? m_Head.parent.InverseTransformDirection(m_Ship.transform.forward) : m_Head.localRotation * Vector3.forward);
        if (m_SeatForward.sqrMagnitude < 1e-4f)
            m_SeatForward = Vector3.forward;
        m_SeatForward.Normalize();
        m_Chair = Flat(m_SeatedHead) - m_SeatForward * 0.15f; // The head is a bit in front of the chair's center
        m_TargetAngle = PickTargetAngle();

        // Pause: the ship stops (the game's time keeps running, so the hands keep moving normally), the view blurs,
        // the instructions show up in front of the player.
        AudioListener.pause = true;
        m_Ship.Parked = true;
        m_Blur = BlurOverlay.On(camera, 0f);
        m_Blur.FadeTo(1f, m_BlurTime);

        var up = m_Head.parent != null ? m_Head.parent.up : Vector3.up;
        // Right in front of the seat, facing the ship's front.
        m_Panel = OverlayPanel.Create("Headset Repair", m_Ship.SeatedHead, m_Ship.transform.forward, up, 0.6f, m_Head.parent, 0.85f);
        m_TitleText = m_Panel.AddText(m_Title, 16f, new Vector2(0f, 0.15f), new Vector2(0.9f, 0.06f), OverlayPanel.Accent);
        // One step at a time, just under the title (its next line under the text, not under the number), then its video.
        const float stepTop = 0.115f;
        m_Message = m_Panel.AddText("", 10f, new Vector2(0f, stepTop - m_StepSize.y * 0.5f), m_StepSize, Color.white,
            TMPro.TextAlignmentOptions.TopLeft, TMPro.FontStyles.Normal);
        var videoTop = stepTop - m_StepSize.y - 0.012f;
        var videoSize = new Vector2(m_VideoHeight * k_VideoPixels.x / k_VideoPixels.y, m_VideoHeight);
        m_Video = m_Panel.AddVideo(new Vector2(0f, videoTop - m_VideoHeight * 0.5f), videoSize, k_VideoPixels);
        // Under the video: the time left on this step (a ring around the step's number), and previous / next.
        var bottom = videoTop - m_VideoHeight - 0.04f;
        m_Ring = m_Panel.AddRing(new Vector2(0f, bottom), 0.05f, 0.005f);
        m_RingLabel = m_Panel.AddText("", 7f, new Vector2(0f, bottom), new Vector2(0.05f, 0.03f), Color.white);
        m_Previous = m_Panel.AddArrowButton(new Vector2(-0.19f, bottom), new Vector2(0.07f, 0.05f), false, () => GoToStep(m_Step - 1));
        m_Next = m_Panel.AddArrowButton(new Vector2(0.19f, bottom), new Vector2(0.07f, 0.05f), true, () => GoToStep(m_Step + 1));

        m_Phase = Phase.Reading;
        m_PhaseTime = 0f;
        m_Turned = 0f;
        m_NextTick = 0.125f;
        m_HasLastUp = false;
        m_HasLastAngle = false;
        m_ChairTurned = 0f;
        m_FoundTarget = false;
        m_Panel.gameObject.SetActive(false); // The warning first, alone; then the tutorial
        m_Tutorial = StartCoroutine(Warning(up));
        GameLog.RepairTask("Real world");
    }

    static readonly Vector2Int k_VideoPixels = new Vector2Int(1280, 1080); // The tutorial videos' picture
    UnityEngine.Video.VideoPlayer m_Video;
    Coroutine m_Tutorial;
    UnityEngine.Video.VideoClip[] m_Clips;
    int m_Step;
    GameObject m_Ring, m_Previous, m_Next;
    TMPro.TextMeshPro m_RingLabel;
    float m_StepDone, m_StepLength; // Time spent on this step and its full length, in seconds (the ring)

    bool Explaining => m_Phase == Phase.Reading || m_Phase == Phase.Searching; // Until the repair is done

    // The steps one after the other, again and again until the repair is done: the step's text (1 or 2 lines), then
    // its video, fading in and out. The ring fills up meanwhile: the time left before the next step.
    System.Collections.IEnumerator Tutorial(int first)
    {
        if (m_Clips == null)
        {
            m_Clips = new UnityEngine.Video.VideoClip[m_StepTexts.Length];
            for (var i = 0; i < m_Clips.Length; i++)
                m_Clips[i] = Resources.Load<UnityEngine.Video.VideoClip>("Videos/RepairingTuto" + (i + 1));
        }

        for (var step = first; Explaining; step = (step + 1) % m_StepTexts.Length)
        {
            // The text changes softly.
            if (m_Message.alpha > 0f)
                for (var t = 0f; t < 0.25f && Explaining; t += Time.unscaledDeltaTime)
                {
                    m_Message.alpha = 1f - t / 0.25f;
                    yield return null;
                }
            if (!Explaining)
                break;
            m_Step = step;
            ShowStep(step);
            var clip = m_Clips[step];
            var waitFor = clip != null ? m_TextFirstTime : m_TextFirstTime + 4f; // No video: the text stays a bit longer
            var length = clip != null ? (float)clip.length : 0f;
            var fadeOutAt = clip != null ? Mathf.Max(length - m_VideoFadeTime, length * 0.5f) : 0f;
            var textTime = 0.25f + waitFor;
            m_StepLength = textTime + fadeOutAt;
            m_StepDone = 0f;
            for (var t = 0f; t < 0.25f; t += Time.unscaledDeltaTime)
            {
                m_Message.alpha = t / 0.25f;
                m_StepDone = t;
                yield return null;
            }
            m_Message.alpha = 1f;

            // Read it first, then its video.
            for (var t = 0f; t < waitFor && Explaining; t += Time.unscaledDeltaTime)
            {
                m_StepDone = 0.25f + t;
                yield return null;
            }
            m_StepDone = textTime;
            if (clip == null || !Explaining)
                continue;

            m_Video.clip = clip;
            m_Video.Prepare();
            for (var t = 0f; t < 3f && !m_Video.isPrepared && Explaining; t += Time.unscaledDeltaTime)
                yield return null;
            if (!m_Video.isPrepared || !Explaining)
                continue;
            m_Video.Play();
            for (var t = 0f; t < 1f && m_Video.frame < 1 && Explaining; t += Time.unscaledDeltaTime)
                yield return null; // Its first picture is there

            while (Explaining && m_Video.isPlaying && m_Video.time < fadeOutAt)
            {
                SetVideoAlpha(Mathf.Clamp01((float)m_Video.time / m_VideoFadeTime));
                m_StepDone = textTime + (float)m_Video.time;
                yield return null;
            }
            m_StepDone = m_StepLength;
            yield return FadeVideoOut();
        }
        yield return FadeVideoOut();
    }

    OverlayPanel m_WarningPanel;

    // The warning, alone right in front of the player (fades in, stays, fades out), then the tutorial.
    System.Collections.IEnumerator Warning(Vector3 up)
    {
        m_WarningPanel = OverlayPanel.Create("Repair Warning", m_Ship.SeatedHead, m_Ship.transform.forward, up, 0.6f, m_Head.parent, 0.85f);
        var text = m_WarningPanel.AddText(m_IntroText, 12f, new Vector2(0f, 0.06f), new Vector2(0.5f, 0.12f), Color.white,
            TMPro.TextAlignmentOptions.Center, TMPro.FontStyles.Normal);
        const float fade = 0.4f;
        for (var t = 0f; t < m_IntroTime + 2f * fade; t += Time.unscaledDeltaTime)
        {
            text.alpha = Mathf.Clamp01(Mathf.Min(t, m_IntroTime + 2f * fade - t) / fade);
            yield return null;
        }
        Destroy(m_WarningPanel.gameObject);
        m_WarningPanel = null;
        if (!Explaining)
            yield break;
        m_Panel.gameObject.SetActive(true);
        m_PhaseTime = 0f; // The tutorial is read at least Reading Time before the player can start
        m_Tutorial = StartCoroutine(Tutorial(0));
    }

    // An arrow pressed: straight to that step (its text, then its video).
    void GoToStep(int step)
    {
        if (!Explaining || m_Panel == null)
            return;
        StopTutorial();
        SetVideoAlpha(0f);
        m_Video.Stop();
        m_Tutorial = StartCoroutine(Tutorial(step < 0 ? m_StepTexts.Length - 1 : step % m_StepTexts.Length)); // Back from the first: the last
    }

    // The ring: how much of this step is done; the arrows and the ring go once repaired.
    void UpdateTutorialControls()
    {
        if (m_Ring == null)
            return;
        var show = Explaining;
        m_Ring.SetActive(show);
        m_RingLabel.gameObject.SetActive(show);
        m_Previous.SetActive(show);
        m_Next.SetActive(show);
        OverlayPanel.SetRing(m_Ring, m_StepLength > 0f ? m_StepDone / m_StepLength : 0f);
    }

    void StopTone()
    {
        m_Tone.Stop();
        m_Tone.volume = 0f;
    }

    System.Collections.IEnumerator FadeVideoOut()
    {
        var from = m_VideoAlpha;
        for (var t = 0f; t < m_VideoFadeTime && from > 0f; t += Time.unscaledDeltaTime)
        {
            SetVideoAlpha(from * (1f - t / m_VideoFadeTime));
            yield return null;
        }
        SetVideoAlpha(0f);
        if (m_Video != null)
            m_Video.Stop();
    }

    float m_VideoAlpha;

    void StopTutorial()
    {
        if (m_Tutorial != null)
            StopCoroutine(m_Tutorial);
        m_Tutorial = null;
        if (m_WarningPanel != null)
            Destroy(m_WarningPanel.gameObject);
        m_WarningPanel = null;
        m_VideoAlpha = 0f;
    }

    void SetVideoAlpha(float alpha)
    {
        m_VideoAlpha = alpha;
        if (m_Panel != null)
            m_Panel.SetVideoAlpha(alpha);
    }

    // The step's text, numbered like a list, as wide as its longest line (so it stays centered, lines left-aligned).
    void ShowStep(int step)
    {
        var text = $"{step + 1}.<indent=1.6em>{m_StepTexts[step]}</indent>";
        m_Message.text = text;
        if (m_RingLabel != null)
            m_RingLabel.text = $"{step + 1}/{m_StepTexts.Length}";
        m_Message.rectTransform.sizeDelta = new Vector2(Mathf.Min(m_StepSize.x * 100f, m_Message.GetPreferredValues(text, m_StepSize.x * 100f, 0f).x + 1f), m_StepSize.y * 100f);
    }

    /// <summary>The game ended during the repair: everything stops (the score screen takes over).</summary>
    public void Abort()
    {
        if (!Active)
            return;
        m_Phase = Phase.Idle;
        StopTone();
        StopTutorial();
        m_Audio.Stop();
        if (m_Panel != null)
            Destroy(m_Panel.gameObject);
        if (m_Blur != null)
            Destroy(m_Blur.gameObject);
    }

    void Update()
    {
        if (!Active || m_Head == null)
            return;
        var dt = Time.unscaledDeltaTime; // The game is frozen
        m_PhaseTime += dt;
        UpdateTutorialControls();

        switch (m_Phase)
        {
            case Phase.Reading:
                if (m_WarningPanel == null && m_PhaseTime > m_ReadingTime && Vector3.Distance(m_Head.localPosition, m_SeatedHead) > m_StandUpDistance)
                {
                    m_Phase = Phase.Searching;
                    m_PhaseTime = 0f;
                    GameLog.RepairTutorialDone(); // Read: the player stood up
                }
                break;

            case Phase.Searching:
                Search();
                break;

            case Phase.Done:
                // Back in the seat (the head where it was) for a moment: the game goes on.
                var seated = Vector3.Distance(m_Head.localPosition, m_SeatedHead) < m_SeatedDistance;
                m_SeatedFor = seated ? m_SeatedFor + dt : 0f;
                if (seated && m_SeatedFor >= m_SeatedTime)
                    Finish();
                break;
        }
    }

    void Search()
    {
        // Where the player is around the chair, and which way (and how far) the damage is.
        var fromChair = Flat(m_Head.localPosition) - m_Chair;
        var playerAngle = Vector3.SignedAngle(m_SeatForward, fromChair, Vector3.up);
        var toTarget = Mathf.DeltaAngle(playerAngle, m_TargetAngle); // > 0: clockwise (seen from above)
        var onTarget = Mathf.Abs(toTarget) <= m_OnTargetAngle;
        RecordSearch(fromChair, playerAngle, onTarget);

        // Beeps: on the side the player must walk to, as the headset is held (its own right speaker), more even and
        // faster when close, until one continuous tone when facing the damage.
        m_Tone.volume = Mathf.MoveTowards(m_Tone.volume, onTarget ? 1f : 0f, Time.unscaledDeltaTime / 0.03f); // No click
        if (m_Tone.volume > 0f && !m_Tone.isPlaying)
            m_Tone.Play();
        else if (m_Tone.volume <= 0f && m_Tone.isPlaying)
            m_Tone.Stop();
        if (onTarget)
            m_NextBeep = Time.unscaledTime + 0.15f; // Back to beeps a moment after leaving it
        else if (Time.unscaledTime >= m_NextBeep)
        {
            // Walking direction along the circle around the chair, toward the damage.
            var clockwise = Quaternion.AngleAxis(90f, Vector3.up) * fromChair.normalized;
            var walk = clockwise * Mathf.Sign(toTarget);
            var headsetRight = Flat(m_Head.localRotation * Vector3.right).normalized;
            var side = Vector3.Dot(walk, headsetRight) >= 0f ? 1f : -1f;
            m_Audio.panStereo = side * Mathf.Lerp(0.15f, 1f, Mathf.Clamp01((Mathf.Abs(toTarget) - m_OnTargetAngle) / m_FullPanAngle));
            m_Audio.pitch = 1f;
            m_Audio.PlayOneShot(m_Beep);
            // From far (half a turn away) to the edge of the damage.
            var closeness = 1f - Mathf.Clamp01((Mathf.Abs(toTarget) - m_OnTargetAngle) / (180f - m_OnTargetAngle));
            m_NextBeep = Time.unscaledTime + Mathf.Lerp(m_BeepTimes.x, m_BeepTimes.y, closeness * closeness);
        }

        // Aiming: turn of the headset around its own front axis.
        var forward = m_Head.localRotation * Vector3.forward;
        var up = m_Head.localRotation * Vector3.up;
        if (m_HasLastUp)
        {
            var step = Vector3.SignedAngle(Vector3.ProjectOnPlane(m_LastUp, forward), up, forward);
            if (Mathf.Abs(step) > 0.3f)
            {
                m_Turned += step;
                m_LastTurnTime = Time.unscaledTime;
            }
        }
        m_LastUp = up;
        m_HasLastUp = true;
        if (Time.unscaledTime - m_LastTurnTime > m_AimForgetTime)
            m_Turned = 0f;

        // A tick every eighth of a turn while facing the damage, higher and higher.
        var progress = Mathf.Abs(m_Turned) / m_AimTurn;
        if (progress < m_NextTick - 0.125f) // Turned back, or forgotten
            m_NextTick = Mathf.Floor(progress * 8f) / 8f + 0.125f;
        if (onTarget && progress >= m_NextTick && progress < 1f)
        {
            m_Audio.panStereo = 0f;
            m_Audio.pitch = 1f + progress;
            m_Audio.PlayOneShot(m_Tick, 0.8f);
            m_NextTick += 0.125f;
        }

        if (progress >= 1f)
        {
            m_Turned = 0f;
            m_NextTick = 0.125f;
            m_Audio.panStereo = 0f;
            m_Audio.pitch = 1f;
            if (onTarget)
            {
                m_Audio.PlayOneShot(m_Chime);
                if (m_TitleText != null)
                    m_TitleText.text = m_DoneTitle;
                if (m_Message != null)
                {
                    m_Message.text = m_DoneMessage; // The tutorial stops (its video fades out)
                    m_Message.alpha = 1f;
                    m_Message.alignment = TMPro.TextAlignmentOptions.Top;
                    m_Message.rectTransform.sizeDelta = new Vector2(90f, m_Message.rectTransform.sizeDelta.y);
                }
                m_Phase = Phase.Done;
                StopTone();
                m_SeatedFor = 0f;
                GameLog.RepairTaskDone(); // Found and aimed: now back to the seat
            }
            else
            {
                GameLog.RepairWrongTurn();
                m_Audio.PlayOneShot(m_Buzz);
                m_NextBeep = Time.unscaledTime + 0.6f; // Let the buzz be heard
            }
        }
    }

    float m_LastPlayerAngle;
    bool m_HasLastAngle;
    float m_ChairTurned; // Degrees walked around the chair
    bool m_FoundTarget;

    // Game data: how far the player walks around the chair before first facing the damage (then: found).
    void RecordSearch(Vector3 fromChair, float playerAngle, bool onTarget)
    {
        if (m_FoundTarget)
            return;
        if (fromChair.magnitude > 0.2f) // Right above the chair, the angle means nothing
        {
            if (m_HasLastAngle)
                m_ChairTurned += Mathf.Abs(Mathf.DeltaAngle(m_LastPlayerAngle, playerAngle));
            m_LastPlayerAngle = playerAngle;
            m_HasLastAngle = true;
        }
        GameLog.RepairChairTurns(m_ChairTurned / 360f);
        if (onTarget)
        {
            m_FoundTarget = true;
            GameLog.RepairFound();
        }
    }

    // Back in the game: the blur fades out, the ship is repaired, the engine at 0%.
    void Finish()
    {
        m_Phase = Phase.Idle;
        StopTone();
        StopTutorial();
        if (m_Panel != null)
            Destroy(m_Panel.gameObject);
        if (m_Blur != null)
            m_Blur.FadeOutAndRemove(m_BlurTime);
        m_Audio.pitch = 1f;
        m_Audio.panStereo = 0f;
        AudioListener.pause = false;
        m_Ship.ResetControls();
        m_Ship.Parked = false;
        if (m_Health != null)
            m_Health.Repair();
    }

    // The side of the ship the asteroid hit (seen from above), never right in front of the chair; else anywhere.
    float PickTargetAngle()
    {
        float angle;
        if (m_Ship.LastHitPoint.HasValue)
        {
            var hit = m_Ship.LastHitPoint.Value;
            angle = Mathf.Atan2(hit.x, hit.z) * Mathf.Rad2Deg;
        }
        else
        {
            angle = Random.Range(-180f, 180f);
        }
        if (Mathf.Abs(angle) < m_AvoidFront)
            angle = (angle >= 0f ? 1f : -1f) * m_AvoidFront;
        return angle;
    }

    static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
}
