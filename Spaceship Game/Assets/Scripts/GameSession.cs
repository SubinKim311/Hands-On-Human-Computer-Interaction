using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// One play session, from the start menu to the score screen.
/// - First game of a player: their name, typed on a keyboard in front of them (or left blank, for tests); kept for
///   their next games, until "New player" on the score screen. Saved with the game's data (see GameLog).
/// - Start menu (the game frozen, the cockpit strongly blurred): "Game 1" or "Game 2".
///   Game 1: the game as it is (repair = space walk around the ship, see RepairMission).
///   Game 2: the repair is done in the real world, headset off, around the chair (see HeadsetRepair).
/// - Then a fixed time to play (2 minutes), shown on a cockpit screen as the mission clock. It keeps running during
///   the repairs.
/// - When the time is up: the game freezes and blurs, and the results show up (coins first, then the rest), with a
///   button to start again (back to the start menu).
/// Keyboard, to test in the editor: 1 / 2 in the start menu, R on the score screen.
/// </summary>
public class GameSession : MonoBehaviour
{
    public enum Game { Game1, Game2 }
    enum State { Name, Menu, Duration, Playing, Ended }

    [SerializeField] SpaceshipController m_Ship;
    [SerializeField] ShipHealth m_Health;
    [Tooltip("The pilot seat: menus face the pilot's head above it.")]
    [SerializeField] Transform m_Seat;
    [Tooltip("Cockpit screen showing the mission clock.")]
    [SerializeField] Transform m_TimerScreen;
    [Tooltip("Game 2's repair, headset off (replaces the space walk).")]
    [SerializeField] HeadsetRepair m_HeadsetRepair;

    [Header("Game")]
    [Tooltip("Time to play, in seconds, until the player chooses it (the choice is kept when starting again).")]
    [SerializeField] float m_GameDuration = 120f;
    [Tooltip("Mission time the player can choose, in minutes.")]
    [SerializeField] Vector2Int m_DurationRange = new Vector2Int(1, 30);
    [SerializeField] string m_Game1Label = "Game 1";
    [SerializeField] string m_Game2Label = "Game 2";
    [Tooltip("The mission clock turns red and blinks for the last seconds.")]
    [SerializeField] float m_HurryTime = 10f;

    [Header("Look")]
    [Tooltip("Blur in and out of the menus, in seconds.")]
    [SerializeField] float m_BlurTime = 0.6f;
    [Tooltip("Distance of the menus in front of the eyes, in meters (within arm's reach, to press the buttons).")]
    [SerializeField] float m_MenuDistance = 0.45f;
    [Tooltip("Size of the menus (1 = as designed).")]
    [SerializeField] float m_MenuScale = 0.75f;
    [SerializeField] Color m_ClockColor = new Color(0.25f, 0.75f, 1f);
    [SerializeField] Color m_HurryColor = new Color(1f, 0.2f, 0.15f);

    /// <summary>The game chosen in the start menu (kept when starting again).</summary>
    public static Game Mode { get; private set; }
    /// <summary>The time is up (the results are shown): the space walk's guide hides.</summary>
    public static bool IsOver { get; private set; }
    static float s_Minutes; // Mission time chosen, in minutes (0: not chosen yet)

    State m_State = State.Menu;
    float m_TimeLeft;
    bool m_ClockRunning; // Once the player has pushed the throttle
    OverlayPanel m_Panel;
    BlurOverlay m_Blur;
    AudioSource m_Audio;
    TextMeshProUGUI m_Clock;
    TextMeshPro m_MinutesText;
    UnityEngine.UI.RawImage m_ClockBar;
    float m_ClockBarWidth;

    // Results
    float m_DamageTaken;
    int m_TimesBroken;
    float m_TimeInRepair;
    float m_Distance;
    float m_TopSpeed;
    float m_LastHealth = ShipHealth.MaxHealth;

    void Start()
    {
        ScoreManager.ResetAll();
        IsOver = false;
        RepairHint.ResetAll(); // New game: the repair hints show again
        m_Audio = Tones.Source(gameObject);
        if (s_Minutes > 0f)
            m_GameDuration = s_Minutes * 60f;
        m_TimeLeft = m_GameDuration;
        CreateClock();

        if (m_Health != null)
        {
            m_Health.Damaged += () =>
            {
                var damage = Mathf.Max(0f, m_LastHealth - m_Health.Health);
                m_DamageTaken += damage;
                m_LastHealth = m_Health.Health;
                GameLog.Damage(damage);
            };
            m_Health.Broken += () => { m_TimesBroken++; GameLog.ShipBroken(); };
            m_Health.Repaired += () => { m_LastHealth = m_Health.Health; GameLog.Repaired(); };
        }
        if (m_Ship != null)
            m_Ship.TouchingAsteroid += asteroid => GameLog.AsteroidTouched(asteroid, m_Ship.Speed);

        ShowMenu();
    }

    // The game's data is kept even if it is cut short (headset taken off, app closed, scene reloaded).
    void OnApplicationPause(bool paused)
    {
        if (paused)
            GameLog.Save();
    }

    void OnApplicationQuit() => GameLog.Save();

    void OnDestroy()
    {
        GameLog.Save();
        if (Keyboard.current != null)
            Keyboard.current.onTextInput -= OnTextInput;
    }

    void Update()
    {
        var keyboard = Keyboard.current;
        if (m_State == State.Menu && keyboard != null)
        {
            if (keyboard.digit1Key.wasPressedThisFrame) Choose(Game.Game1);
            else if (keyboard.digit2Key.wasPressedThisFrame) Choose(Game.Game2);
        }
        else if (m_State == State.Duration && keyboard != null && m_Panel != null)
        {
            if (keyboard.leftArrowKey.wasPressedThisFrame) m_Panel.SetSliderValue(0, s_Minutes - 1);
            else if (keyboard.rightArrowKey.wasPressedThisFrame) m_Panel.SetSliderValue(0, s_Minutes + 1);
            else if (keyboard.enterKey.wasPressedThisFrame) StartGame();
        }
        else if (m_State == State.Ended && keyboard != null && keyboard.rKey.wasPressedThisFrame)
        {
            Restart();
        }

        // The start menu stays in front of the seated pilot's head (the ship keeps the head there, see
        // SpaceshipController), whatever the headset does (recentering...).
        if ((m_State == State.Name || m_State == State.Menu || m_State == State.Duration) && m_Panel != null)
            m_Panel.Place(m_Ship.SeatedHead, m_Ship.transform.forward, m_Ship.transform.up, m_MenuDistance);

        if (m_State == State.Playing)
        {
            // The clock starts with the first push on the throttle (not when the menu closes).
            if (!m_ClockRunning && m_Ship != null && m_Ship.Thrust > 0.05f)
            {
                m_ClockRunning = true;
                GameLog.FirstThrottle();
            }
            // Real time: the clock goes on while the game is frozen for Game 2's repair (but waits while its
            // instructions are read).
            if (m_ClockRunning && (m_HeadsetRepair == null || !m_HeadsetRepair.Reading))
                m_TimeLeft -= Time.unscaledDeltaTime;
            if (m_Health != null && m_Health.IsBroken)
                m_TimeInRepair += Time.unscaledDeltaTime;
            if (m_Ship != null && !m_Ship.Parked)
            {
                m_Distance += m_Ship.Speed * Time.deltaTime;
                m_TopSpeed = Mathf.Max(m_TopSpeed, m_Ship.Speed);
            }
            RecordData();
            if (m_TimeLeft <= 0f)
            {
                m_TimeLeft = 0f;
                End();
            }
        }
        UpdateClock();
    }

    // ---------------------------------------------------------------- Start menu

    void ShowMenu()
    {
        // The game starts on the menu: black, then straight into the blurred cockpit (never the sharp ship first).
        var camera = CockpitCamera();
        Freeze(camera, true);
        if (camera != null)
            StartCoroutine(FadeInWhenSeated(ScreenFade.On(camera, 1f)));

        if (GameLog.PlayerName == null)
            ShowName(); // A new player: their name first
        else
            ShowGameChoice();
    }

    void ShowGameChoice()
    {
        m_State = State.Menu;
        m_Panel = OverlayPanel.Create("Start Menu", m_Ship.SeatedHead, m_Ship.transform.forward, m_Ship.transform.up, m_MenuDistance, m_Ship.transform, m_MenuScale);
        m_Panel.AddText("Choose a game", 16f, new Vector2(0f, 0.09f), new Vector2(0.46f, 0.06f), OverlayPanel.Accent);
        m_Panel.AddButton(m_Game1Label, new Vector2(-0.11f, -0.03f), new Vector2(0.18f, 0.1f), () => Choose(Game.Game1), 16f);
        m_Panel.AddButton(m_Game2Label, new Vector2(0.11f, -0.03f), new Vector2(0.18f, 0.1f), () => Choose(Game.Game2), 16f);
    }

    // ---------------------------------------------------------------- Player name

    const int k_MaxNameLength = 40;
    readonly StringBuilder m_Typed = new StringBuilder();
    TextMeshPro m_NameText;

    // First step for a new player: their real name, on a keyboard (QWERTZ, like in Germany) pressed with the fingers or
    // the controllers. "Skip" leaves it blank (tests).
    void ShowName()
    {
        m_State = State.Name;
        m_Typed.Clear();
        m_Panel = OverlayPanel.Create("Player Name", m_Ship.SeatedHead, m_Ship.transform.forward, m_Ship.transform.up, m_MenuDistance, m_Ship.transform, m_MenuScale);
        m_Panel.AddText("Your name", 16f, new Vector2(0f, 0.2f), new Vector2(0.5f, 0.05f), OverlayPanel.Accent);
        m_NameText = m_Panel.AddText("", 13f, new Vector2(0f, 0.12f), new Vector2(0.46f, 0.05f), Color.white, TextAlignmentOptions.Center, FontStyles.Normal);
        UpdateNameText();

        // Big keys, each one only pressed when the fingertip is on it (a tiny margin: no neighbor pressed by mistake).
        const float step = 0.05f;   // From one key to the next
        const float key = 0.044f;
        const float margin = 0.003f;
        void Row(string keys, float y, float shift)
        {
            for (var i = 0; i < keys.Length; i++)
            {
                var letter = keys[i].ToString();
                m_Panel.AddButton(letter, new Vector2((i - (keys.Length - 1) * 0.5f) * step + shift, y), Vector2.one * key, () => Type(letter), 11f, margin);
            }
        }
        Row("QWERTZUIOP", 0.065f, 0f);
        Row("ASDFGHJKL", 0.015f, 0f);
        Row("YXCVBNM-", -0.035f, -step * 0.5f);
        m_Panel.AddButton("DEL", new Vector2(4.5f * step, -0.035f), new Vector2(key + step, key), () => Type("DEL"), 9f, margin);
        m_Panel.AddButton("SPACE", new Vector2(0f, -0.085f), new Vector2(0.28f, key), () => Type(" "), 9f, margin);

        m_Panel.AddButton("Skip", new Vector2(-0.12f, -0.165f), new Vector2(0.18f, 0.06f), () => ConfirmName(false), 12f);
        m_Panel.AddButton("Continue", new Vector2(0.12f, -0.165f), new Vector2(0.18f, 0.06f), () => ConfirmName(true), 12f);

        if (Keyboard.current != null)
            Keyboard.current.onTextInput += OnTextInput; // The PC's keyboard works too (editor)
    }

    // A key: letters (capital at the start of each word), space, dash, or DEL (erases the last letter).
    void Type(string key)
    {
        if (m_State != State.Name)
            return;
        if (key == "DEL")
        {
            if (m_Typed.Length > 0)
                m_Typed.Length--;
        }
        else if (m_Typed.Length < k_MaxNameLength)
        {
            var last = m_Typed.Length > 0 ? m_Typed[m_Typed.Length - 1] : ' ';
            if (key == " ")
            {
                if (m_Typed.Length > 0 && last != ' ')
                    m_Typed.Append(' ');
            }
            else
                m_Typed.Append(last == ' ' || last == '-' ? key.ToUpperInvariant() : key.ToLowerInvariant());
        }
        m_Audio.PlayOneShot(Tones.Tick);
        UpdateNameText();
    }

    void OnTextInput(char c)
    {
        if (m_State != State.Name)
            return;
        if (c == '\b')
            Type("DEL");
        else if (c == '\r' || c == '\n')
            ConfirmName(true);
        else if (char.IsLetter(c) || c == ' ' || c == '-')
            Type(c.ToString());
    }

    void UpdateNameText()
    {
        if (m_NameText != null)
            m_NameText.text = m_Typed + "<color=#FFCC33>|</color>";
    }

    // Continue: the name typed (blank if none). Skip: blank. Kept for this player's next games.
    void ConfirmName(bool keep)
    {
        if (m_State != State.Name)
            return;
        GameLog.PlayerName = keep ? m_Typed.ToString().Trim() : "";
        if (Keyboard.current != null)
            Keyboard.current.onTextInput -= OnTextInput;
        m_Audio.PlayOneShot(Tones.Click);
        ClosePanel();
        ShowGameChoice();
    }

    // Stays black until the player is placed in the seat (the headset tracks, see SpaceshipController), at most a few
    // seconds (no headset in the editor), so they never see the cockpit jump into place.
    System.Collections.IEnumerator FadeInWhenSeated(ScreenFade fade)
    {
        for (var time = 0f; time < 3f && !m_Ship.Calibrated; time += Time.unscaledDeltaTime)
            yield return null;
        if (fade != null)
            fade.FadeInAndRemove(m_BlurTime);
    }

    void Choose(Game game)
    {
        if (m_State != State.Menu)
            return;
        Mode = game;
        m_Audio.PlayOneShot(Tones.Click);
        if (m_Health != null)
            m_Health.RepairOverride = game == Game.Game2 && m_HeadsetRepair != null ? m_HeadsetRepair.Begin : null;

        ClosePanel();
        ShowDuration();
    }

    // ---------------------------------------------------------------- Mission time

    // Second step of the start menu: the mission time, on a line from 1 to 30 minutes (the dashboard clock shows it too).
    void ShowDuration()
    {
        m_State = State.Duration;
        var minutes = Mathf.Clamp(Mathf.RoundToInt(m_GameDuration / 60f), m_DurationRange.x, m_DurationRange.y);
        SetMinutes(minutes);

        m_Panel = OverlayPanel.Create("Mission Time", m_Ship.SeatedHead, m_Ship.transform.forward, m_Ship.transform.up, m_MenuDistance, m_Ship.transform, m_MenuScale);
        m_Panel.AddText("Mission time", 16f, new Vector2(0f, 0.11f), new Vector2(0.46f, 0.06f), OverlayPanel.Accent);
        m_MinutesText = m_Panel.AddText(MinutesLabel(minutes), 22f, new Vector2(0f, 0.045f), new Vector2(0.3f, 0.07f), Color.white);
        m_Panel.AddSlider(new Vector2(0f, -0.02f), 0.36f, m_DurationRange.x, m_DurationRange.y, minutes, value =>
        {
            SetMinutes(Mathf.RoundToInt(value));
            m_Audio.PlayOneShot(Tones.Tick); // One tick per minute while dragging
        });
        var ends = new Color(0.75f, 0.85f, 1f);
        m_Panel.AddText(MinutesLabel(m_DurationRange.x), 7f, new Vector2(-0.18f, -0.06f), new Vector2(0.12f, 0.03f), ends, TextAlignmentOptions.Center, FontStyles.Normal);
        m_Panel.AddText(MinutesLabel(m_DurationRange.y), 7f, new Vector2(0.18f, -0.06f), new Vector2(0.12f, 0.03f), ends, TextAlignmentOptions.Center, FontStyles.Normal);
        m_Panel.AddButton("Start", new Vector2(0f, -0.13f), new Vector2(0.18f, 0.07f), StartGame, 14f);
    }

    void SetMinutes(int minutes)
    {
        s_Minutes = minutes;
        m_GameDuration = minutes * 60f;
        m_TimeLeft = m_GameDuration;
        if (m_MinutesText != null)
            m_MinutesText.text = MinutesLabel(minutes);
    }

    static string MinutesLabel(int minutes) => minutes + " min";

    void StartGame()
    {
        if (m_State != State.Duration)
            return;
        m_Audio.PlayOneShot(Tones.Click);
        ClosePanel();
        Unfreeze();
        m_TimeLeft = m_GameDuration;
        m_ClockRunning = false;
        m_State = State.Playing;
        m_NextSpeedSample = k_SpeedSampleTime;
        m_LastCoins = ScoreManager.Coins;
        m_WasRepairing = false;
        GameLog.Begin(Mode == Game.Game1 ? 1 : 2, Mathf.RoundToInt(m_GameDuration / 60f));
    }

    // ---------------------------------------------------------------- Game data (see GameLog)

    const float k_SpeedSampleTime = 2f;
    const float k_MovingSpeed = 0.5f; // Slower than this (m/s): the ship counts as stopped
    float m_MovingTime;  // Time the ship was moving (for the average speed while moving)
    float m_MovingDistance;
    float m_NextSpeedSample;
    int m_LastCoins;
    bool m_WasRepairing;

    float MissionTime => m_GameDuration - m_TimeLeft;

    void RecordData()
    {
        var time = MissionTime;
        GameLog.Clock = time;
        if (m_ClockRunning)
            while (time >= m_NextSpeedSample)
            {
                GameLog.Speed(m_NextSpeedSample, m_Ship.Speed);
                m_NextSpeedSample += k_SpeedSampleTime;
            }
        if (ScoreManager.Coins != m_LastCoins)
        {
            GameLog.Coin(ScoreManager.Coins - m_LastCoins);
            m_LastCoins = ScoreManager.Coins;
        }
        var repairing = m_Health != null && m_Health.RepairInProgress;
        if (repairing && !m_WasRepairing)
            GameLog.RepairStarted(); // The pilot asked for the repair
        m_WasRepairing = repairing;
        if (!m_Ship.Parked && m_Ship.Speed >= k_MovingSpeed)
        {
            m_MovingTime += Time.deltaTime;
            m_MovingDistance += m_Ship.Speed * Time.deltaTime;
        }
        GameLog.Movement(m_Distance / Mathf.Max(1f, time), m_MovingTime > 0f ? m_MovingDistance / m_MovingTime : 0f, m_Distance, m_TopSpeed);
        GameLog.Tick();
    }

    // ---------------------------------------------------------------- End of the game

    void End()
    {
        m_State = State.Ended;
        IsOver = true;
        GameLog.Clock = MissionTime;
        GameLog.Finish();
        if (m_HeadsetRepair != null)
            m_HeadsetRepair.Abort();

        // Wherever the player is (cockpit, space walk): in front of the camera in use.
        var camera = ActiveCamera();
        Freeze(camera);
        m_Audio.PlayOneShot(Tones.TimeUp);

        // In the cockpit: in front of the seat, like the start menu. Outside: in front of the head.
        if (camera == null || camera == CockpitCamera())
            m_Panel = OverlayPanel.Create("Results", m_Ship.SeatedHead, m_Ship.transform.forward, m_Ship.transform.up, m_MenuDistance, m_Ship.transform, m_MenuScale);
        else
            m_Panel = OverlayPanel.Create("Results", camera.transform.position, camera.transform.forward, camera.transform.parent.up, m_MenuDistance, camera.transform.parent, m_MenuScale);
        m_Panel.AddText("Time's up!", 14f, new Vector2(0f, 0.235f), new Vector2(0.6f, 0.05f), Color.white);
        m_Panel.AddText($"<size=60%>COINS</size>\n{ScoreManager.Coins}", 30f, new Vector2(0f, 0.145f), new Vector2(0.6f, 0.12f), OverlayPanel.Accent);

        var labels = new StringBuilder();
        var values = new StringBuilder();
        void Line(string label, string value) { labels.AppendLine(label); values.AppendLine(value); }
        Line("Game", Mode == Game.Game1 ? m_Game1Label : m_Game2Label);
        Line("Asteroid hits", ScoreManager.AsteroidHits.ToString());
        Line("Damage taken", $"{Mathf.RoundToInt(m_DamageTaken)} %");
        Line("Ship broken", $"{m_TimesBroken} time{(m_TimesBroken == 1 ? "" : "s")}");
        Line("Time in repair", FormatTime(m_TimeInRepair));
        Line("Distance flown", m_Distance >= 1000f ? $"{m_Distance / 1000f:0.0} km" : $"{Mathf.RoundToInt(m_Distance)} m");
        Line("Top speed", $"{Mathf.RoundToInt(m_TopSpeed)} m/s");
        Line("Average speed", $"{Mathf.RoundToInt(m_Distance / Mathf.Max(1f, m_GameDuration))} m/s");
        Line("Coins per minute", $"{ScoreManager.Coins / Mathf.Max(1f / 60f, m_GameDuration / 60f):0.#}");

        // Secondary font, with room between the lines.
        var listSize = new Vector2(0.29f, 0.34f);
        var labelText = m_Panel.AddText(labels.ToString(), 9f, new Vector2(-0.15f, -0.085f), listSize, new Color(0.75f, 0.85f, 1f), TextAlignmentOptions.TopRight, FontStyles.Normal);
        var valueText = m_Panel.AddText(values.ToString(), 9f, new Vector2(0.15f, -0.085f), listSize, Color.white, TextAlignmentOptions.TopLeft, FontStyles.Normal);
        labelText.lineSpacing = valueText.lineSpacing = 40f;
        m_Panel.AddButton("Play again", new Vector2(-0.125f, -0.29f), new Vector2(0.22f, 0.06f), Restart, 12f);
        m_Panel.AddButton("New player", new Vector2(0.125f, -0.29f), new Vector2(0.22f, 0.06f), () =>
        {
            GameLog.PlayerName = null; // The next player types their name
            Restart();
        }, 12f);
    }

    void Restart()
    {
        // The sounds stay paused through the reload (the new start menu keeps them paused): unpausing here let the
        // engine and music play for a split second before the reload cut them. No click either: it would be cut too.
        ScoreManager.ResetAll();
        SceneManager.LoadScene(gameObject.scene.name, LoadSceneMode.Single); // Also closes the repair scene, if open
    }

    // ---------------------------------------------------------------- Freeze and blur

    // The ship stops (parked) and the view blurs. The game time keeps running: the hands (and everything VR) must
    // keep moving normally, to press the buttons.
    void Freeze(Camera camera, bool instant = false)
    {
        m_Ship.Parked = true;
        AudioListener.pause = true; // Engine, music... (the menu sounds still play)
        if (m_Blur != null)
            Destroy(m_Blur.gameObject);
        if (camera != null)
        {
            m_Blur = BlurOverlay.On(camera, instant ? 1f : 0f);
            if (!instant)
                m_Blur.FadeTo(1f, m_BlurTime);
        }
    }

    void Unfreeze()
    {
        m_Ship.ResetControls(); // The levers may have been touched while reaching for the menu
        m_Ship.Parked = false;
        AudioListener.pause = false;
        if (m_Blur != null)
            m_Blur.FadeOutAndRemove(m_BlurTime); // The game is already moving again behind the blur
        m_Blur = null;
    }

    void ClosePanel()
    {
        if (m_Panel != null)
            Destroy(m_Panel.gameObject);
        m_Panel = null;
    }

    Camera CockpitCamera() => m_Ship != null ? m_Ship.CockpitRig.GetComponentInChildren<Camera>(true) : Camera.main;

    // The camera the player sees through: the cockpit's, or the space walk's.
    Camera ActiveCamera()
    {
        var cockpit = CockpitCamera();
        if (cockpit != null && cockpit.isActiveAndEnabled)
            return cockpit;
        return Camera.main != null ? Camera.main : cockpit;
    }

    // ---------------------------------------------------------------- Mission clock

    // The whole right screen of the dashboard becomes the mission clock: same dark blue and cyan as the other screens,
    // a thin frame, the time in big digits, and a bar showing the time left.
    void CreateClock()
    {
        if (m_TimerScreen == null || m_Seat == null)
            return;
        var canvas = CockpitDisplay.CreateCanvas("Mission Clock", m_TimerScreen, m_Seat, 100f, 0.002f);

        // The screen's size and center, in the canvas (millimeters).
        var meshFilter = m_TimerScreen.GetComponentInChildren<MeshFilter>();
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        foreach (var v in meshFilter.sharedMesh.vertices)
        {
            var p = (Vector2)canvas.InverseTransformPoint(meshFilter.transform.TransformPoint(v));
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
        }
        var size = max - min;
        var center = (min + max) * 0.5f;
        ((RectTransform)canvas).sizeDelta = size;

        var dim = new Color(m_ClockColor.r, m_ClockColor.g, m_ClockColor.b, 0.35f);
        CockpitDisplay.AddImage(canvas, null, size, center).color = CockpitDisplay.Background;
        var inset = size.y * 0.06f;
        var line = Mathf.Max(0.6f, size.y * 0.012f);
        CockpitDisplay.AddImage(canvas, null, new Vector2(size.x - 2f * inset, line), center + new Vector2(0f, size.y * 0.5f - inset)).color = dim;
        CockpitDisplay.AddImage(canvas, null, new Vector2(size.x - 2f * inset, line), center - new Vector2(0f, size.y * 0.5f - inset)).color = dim;
        CockpitDisplay.AddImage(canvas, null, new Vector2(line, size.y - 2f * inset), center + new Vector2(size.x * 0.5f - inset, 0f)).color = dim;
        CockpitDisplay.AddImage(canvas, null, new Vector2(line, size.y - 2f * inset), center - new Vector2(size.x * 0.5f - inset, 0f)).color = dim;

        var font = Resources.Load<TMP_FontAsset>("Fonts/ScienceAndFiction-Bold SDF");
        var title = CockpitDisplay.AddText(canvas, size.y * 0.11f, new Vector2(size.x - 4f * inset, size.y * 0.16f), center + new Vector2(0f, size.y * 0.3f));
        title.text = "MISSION TIME";
        title.color = new Color(m_ClockColor.r, m_ClockColor.g, m_ClockColor.b, 0.75f);
        title.characterSpacing = 12f;
        m_Clock = CockpitDisplay.AddText(canvas, size.y * 0.5f, new Vector2(size.x - 4f * inset, size.y * 0.5f), center + new Vector2(0f, -size.y * 0.02f));
        m_Clock.color = m_ClockColor;
        // Always on one line: from 10 minutes on (4 digits), the digits get a bit smaller to fit the screen.
        m_Clock.textWrappingMode = TextWrappingModes.NoWrap;
        m_Clock.enableAutoSizing = true;
        m_Clock.fontSizeMax = size.y * 0.5f;
        m_Clock.fontSizeMin = size.y * 0.2f;
        if (font != null)
        {
            title.font = font;
            m_Clock.font = font;
            title.fontStyle = FontStyles.Normal;
            m_Clock.fontStyle = FontStyles.Normal;
        }

        // Time left: a bar emptying from the right.
        var barSize = new Vector2(size.x * 0.7f, size.y * 0.05f);
        var barPosition = center - new Vector2(0f, size.y * 0.33f);
        CockpitDisplay.AddImage(canvas, null, barSize, barPosition).color = new Color(m_ClockColor.r, m_ClockColor.g, m_ClockColor.b, 0.15f);
        m_ClockBar = CockpitDisplay.AddImage(canvas, null, barSize, barPosition - new Vector2(barSize.x * 0.5f, 0f));
        m_ClockBar.rectTransform.pivot = new Vector2(0f, 0.5f);
        m_ClockBarWidth = barSize.x;
    }

    void UpdateClock()
    {
        if (m_Clock == null)
            return;
        m_Clock.text = FormatTime(Mathf.Ceil(m_TimeLeft));
        var hurry = m_State == State.Playing && m_TimeLeft <= m_HurryTime;
        var blink = 0.45f + 0.55f * Mathf.Abs(Mathf.Cos(Time.unscaledTime * Mathf.PI));
        var color = hurry ? new Color(m_HurryColor.r, m_HurryColor.g, m_HurryColor.b, blink) : m_TimeLeft <= 0f ? m_HurryColor : m_ClockColor;
        m_Clock.color = color;
        var left = m_GameDuration > 0f ? Mathf.Clamp01(m_TimeLeft / m_GameDuration) : 0f;
        m_ClockBar.rectTransform.sizeDelta = new Vector2(m_ClockBarWidth * left, m_ClockBar.rectTransform.sizeDelta.y);
        m_ClockBar.color = color;
    }

    static string FormatTime(float seconds)
    {
        var s = Mathf.Max(0, Mathf.RoundToInt(seconds));
        return $"{s / 60}:{s % 60:00}";
    }
}
