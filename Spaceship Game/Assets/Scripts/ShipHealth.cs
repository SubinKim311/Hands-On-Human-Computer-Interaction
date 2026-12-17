using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Health of the ship, shown on the small round gauge of the cockpit (left pillar) as a notched wheel:
/// one notch per ~2%, switching off clockwise from the top as the ship takes damage
/// (blue above 60%, orange down to 30%, red below), with the percentage in the center.
/// At 0% the ship is broken: its engines stop (see SpaceshipController) and a blinking "(A)" asks the pilot
/// to press A on the right controller, or to touch the "(A)" on the gauge with a finger. This opens the Repair Scene
/// (space walk around the ship, see RepairMission), which repairs the ship to 100% when every task is done;
/// without a Repair Scene, the repair is instant.
/// </summary>
public class ShipHealth : MonoBehaviour
{
    [Header("Health")]
    [Tooltip("After a hit, the ship can't be damaged again for this time, in seconds.")]
    [SerializeField] float m_InvulnerableTime = 1f;

    [Header("Gauge")]
    [Tooltip("The round gauge screen the health is drawn on.")]
    [SerializeField] Transform m_Gauge;
    [Tooltip("The pilot seat: the gauge faces the pilot's head above it.")]
    [SerializeField] Transform m_Seat;
    [SerializeField] Color m_GoodColor = new Color(0.25f, 0.75f, 1f);
    [SerializeField] Color m_WarningColor = new Color(1f, 0.6f, 0.15f);
    [SerializeField] Color m_DangerColor = new Color(1f, 0.2f, 0.15f);
    [SerializeField] Color m_OffColor = new Color(0.1f, 0.17f, 0.26f);

    public const float MaxHealth = 100f;
    const int k_Notches = 48;

    /// <summary>Health, from 0 to 100.</summary>
    public float Health { get; private set; } = MaxHealth;
    public bool IsBroken => Health <= 0f;

    /// <summary>The "(A)" shown in the center of the gauge when the ship is broken (null before Start).</summary>
    public RectTransform RepairButton => m_Label != null ? m_Label.rectTransform : null;

    public event Action Damaged;
    public event Action Broken;
    public event Action Repaired;

    [Header("Hit glow")]
    [Tooltip("Color of the glow around the dial when the ship is hit.")]
    [SerializeField] Color m_HitColor = new Color(1f, 0.15f, 0.1f);
    [Tooltip("Duration of the glow, in seconds.")]
    [SerializeField] float m_HitGlowTime = 1.4f;
    [Tooltip("Number of times the glow blinks.")]
    [SerializeField] int m_HitBlinks = 4;

    [Header("Repair")]
    [Tooltip("A fingertip (or controller tip) closer than this to the \"(A)\" repairs the ship, in meters.")]
    [SerializeField] float m_TouchRadius = 0.03f;
    [Tooltip("Scene loaded on top of this one to repair the ship from outside (space walk), when the pilot asks for the repair. " +
             "Empty: the repair is instant.")]
    [SerializeField] string m_RepairScene = "";

    bool m_RepairInProgress;

    /// <summary>True from the moment the pilot asks for the repair until the ship is repaired.</summary>
    public bool RepairInProgress => m_RepairInProgress;

    /// <summary>If set, called instead of opening the Repair Scene when the pilot asks for the repair (it must call Repair() when done).</summary>
    public Action RepairOverride;

    InputAction m_RepairAction;
    float m_InvulnerableTimer;
    float m_FlashTimer;
    float m_DisplayedHealth = -1f;
    RawImage[] m_Notches;
    RawImage m_Ring;
    RawImage m_Glow;
    TextMeshProUGUI m_Label;
    XRPokeInteractor[] m_Fingers; // Poke points of the hands and controllers (the XR rig's poke interactors)

    void OnEnable()
    {
        // "A" on the right controller (and the A key, handy to test in the editor).
        m_RepairAction = new InputAction("Repair", InputActionType.Button);
        m_RepairAction.AddBinding("<XRController>{RightHand}/primaryButton");
        m_RepairAction.AddBinding("<Keyboard>/a");
        m_RepairAction.Enable();
    }

    void OnDisable()
    {
        m_RepairAction.Disable();
        m_RepairAction.Dispose();
    }

    void Start()
    {
        var canvas = CockpitDisplay.CreateCanvas("Health Gauge", m_Gauge, m_Seat, 90f, 0.002f);

        // Red glow around the dial, invisible until the ship is hit (drawn first, so the dial covers its inner part).
        m_Glow = CockpitDisplay.AddImage(canvas, GlowTexture(), new Vector2(104f, 104f), Vector2.zero);
        m_Glow.color = Color.clear;

        // Drawn over the gauge's raised rim, which would otherwise hide most of it.
        var onTop = new Material(Canvas.GetDefaultCanvasMaterial());
        onTop.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        m_Glow.material = onTop;

        // Covers the whole gauge face, including its original notched wheel, which ours replaces.
        CockpitDisplay.AddImage(canvas, CockpitDisplay.Disk, new Vector2(82f, 82f), Vector2.zero).color = CockpitDisplay.Background;

        m_Notches = new RawImage[k_Notches];
        for (var i = 0; i < k_Notches; i++)
        {
            var angle = -i * 360f / k_Notches;
            var position = (Vector2)(Quaternion.Euler(0f, 0f, angle) * new Vector2(0f, 34f));
            m_Notches[i] = CockpitDisplay.AddImage(canvas, null, new Vector2(2.4f, 9f), position, angle);
        }

        // Thin inner circle (a colored disk under a slightly smaller dark one), then the label.
        m_Ring = CockpitDisplay.AddImage(canvas, CockpitDisplay.Disk, new Vector2(52f, 52f), Vector2.zero);
        CockpitDisplay.AddImage(canvas, CockpitDisplay.Disk, new Vector2(50f, 50f), Vector2.zero).color = CockpitDisplay.Background;
        m_Label = CockpitDisplay.AddText(canvas, 15f, new Vector2(44f, 20f), Vector2.zero);

        m_Fingers = FindObjectsByType<XRPokeInteractor>(FindObjectsInactive.Include, FindObjectsSortMode.None);
    }

    /// <summary>Removes health, unless the ship was hit just before or is already broken.</summary>
    public void TakeDamage(float amount)
    {
        if (IsBroken || m_InvulnerableTimer > 0f || amount <= 0f)
            return;

        Health = Mathf.Max(0f, Health - amount);
        m_InvulnerableTimer = m_InvulnerableTime;
        m_FlashTimer = m_HitGlowTime;
        Damaged?.Invoke();
        if (IsBroken)
            Broken?.Invoke();
    }

    void Update()
    {
        m_InvulnerableTimer -= Time.deltaTime;
        m_FlashTimer = Mathf.Max(0f, m_FlashTimer - Time.deltaTime);

        if (IsBroken && !m_RepairInProgress && (m_RepairAction.WasPressedThisFrame() || FingerOnRepairButton()))
        {
            if (RepairOverride != null)
            {
                // Another kind of repair (see GameSession, Game 2): it calls Repair() when done.
                m_RepairInProgress = true;
                RepairOverride();
            }
            else if (string.IsNullOrEmpty(m_RepairScene))
            {
                Repair();
            }
            else
            {
                // Space walk: the repair scene is loaded on top of this one; it calls Repair() once every task is done.
                m_RepairInProgress = true;
                SceneManager.LoadSceneAsync(m_RepairScene, LoadSceneMode.Additive);
            }
        }

        UpdateGauge();
    }

    /// <summary>Puts the ship back to 100% (its engines restart).</summary>
    public void Repair()
    {
        Health = MaxHealth;
        m_RepairInProgress = false;
        Repaired?.Invoke();
    }

    /// <summary>True if a fingertip (hand tracking) or controller tip touches the "(A)" in the center of the gauge.</summary>
    bool FingerOnRepairButton()
    {
        if (m_Fingers == null || m_Label == null)
            return false;

        var button = m_Label.transform.position;
        foreach (var finger in m_Fingers)
        {
            if (finger == null || !finger.isActiveAndEnabled)
                continue;
            var tip = finger.attachTransform != null ? finger.attachTransform.position : finger.transform.position;
            if (Vector3.Distance(tip, button) < m_TouchRadius)
                return true;
        }
        return false;
    }

    void UpdateGauge()
    {
        if (m_Label == null)
            return;

        var color = Health > 60f ? m_GoodColor : Health > 30f ? m_WarningColor : m_DangerColor;

        if (!Mathf.Approximately(Health, m_DisplayedHealth))
        {
            m_DisplayedHealth = Health;
            var lit = Mathf.RoundToInt(Health / MaxHealth * k_Notches);
            for (var i = 0; i < k_Notches; i++)
                m_Notches[i].color = i < lit ? color : m_OffColor;
            m_Label.text = IsBroken ? "<size=70%>(</size>A<size=70%>)</size>" : Mathf.CeilToInt(Health) + "<size=55%>%</size>";
        }

        // When hit: a red glow around the dial and a white flash of the inner circle, both fading out.
        // The glow blinks a few times (each blink a bit weaker), then stops; the white flash is only at the start.
        var hit = m_HitGlowTime > 0f ? m_FlashTimer / m_HitGlowTime : 0f;
        var elapsed = 1f - hit;
        var blink = hit > 0f ? Mathf.Sin(elapsed * m_HitBlinks * Mathf.PI) : 0f;
        m_Glow.color = new Color(m_HitColor.r, m_HitColor.g, m_HitColor.b, blink * blink * Mathf.Lerp(0.5f, 1f, hit));
        m_Ring.color = Color.Lerp(color, Color.white, Mathf.Clamp01((hit - 0.75f) * 4f));

        // "(A)" blinks while the ship is broken.
        m_Label.color = IsBroken
            ? new Color(m_DangerColor.r, m_DangerColor.g, m_DangerColor.b, 0.35f + 0.65f * Mathf.Abs(Mathf.Sin(Time.time * Mathf.PI * 2f)))
            : Color.white;
    }

    /// <summary>Soft ring of light: transparent inside, brightest just outside the dial, fading outward.</summary>
    static Texture2D GlowTexture()
    {
        const int size = 128;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            // Distance from the center, 0 to 1 at the texture edge; the dial edge is at 82 / 104 ≈ 0.79.
            var d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size / 2f, size / 2f)) / (size / 2f);
            var glow = Mathf.Clamp01(1f - Mathf.Abs(d - 0.8f) / 0.2f);
            texture.SetPixel(x, y, new Color(1f, 1f, 1f, glow * glow));
        }
        texture.Apply();
        return texture;
    }
}
