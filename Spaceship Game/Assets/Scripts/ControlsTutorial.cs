using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Hands;

/// <summary>
/// Teaches the controls inside the cockpit, without any menu or button to press. Each step shows a soft yellow
/// pulsing glow on what to use and a short hint next to it, and both go away for good once the player has done it:
/// 1. throttle: "Pull to take off", until the ship really flies;
/// 2. joystick: "Tilt to steer", until the player has steered a bit;
/// 3. the first time the ship is broken: "(A)" on the health gauge, "Tap the gauge to repair", until it is repaired.
/// One step at a time: the throttle glows from the start (so the player wants to grab it), the joystick only once the
/// throttle step is done; a lever doesn't glow while a hand holds it.
/// A step the player already did on their own is skipped.
/// After each repair, back in the seat: "Raise your hands in view", until the headset tracks the hands again.
/// </summary>
public class ControlsTutorial : MonoBehaviour
{
    [SerializeField] SpaceshipController m_Ship;
    [SerializeField] ShipHealth m_Health;
    [SerializeField] CockpitLever m_Throttle;
    [SerializeField] CockpitLever m_Joystick;
    [Tooltip("The pilot seat: the hints face the pilot's head above it.")]
    [SerializeField] Transform m_Seat;

    [Header("Glow")]
    [Tooltip("Glow shell material (Lever Glow shader).")]
    [SerializeField] Material m_GlowMaterial;
    [SerializeField] Color m_GlowColor = new Color(1f, 0.8f, 0.2f);
    [Tooltip("How far the glow spreads around the lever, in meters.")]
    [SerializeField] float m_GlowWidth = 0.015f;
    [Tooltip("Small details (buttons...) narrower than this are smoothed out of the glow's shape, in meters.")]
    [SerializeField] float m_GlowSmoothing = 0.015f;
    [Tooltip("Brightness of the glow right against the lever.")]
    [SerializeField] float m_GlowIntensity = 0.8f;
    [Tooltip("Pulses per second.")]
    [SerializeField] float m_PulseSpeed = 0.8f;

    [Header("Hints")]
    [SerializeField] string m_TakeOffHint = "Pull to take off";
    [SerializeField] string m_SteerHint = "Tilt to steer";
    [SerializeField] string m_RepairHint = "Tap the gauge to repair";
    [Tooltip("Shown back in the seat after a repair, until the headset tracks the hands again (it needs to see them).")]
    [SerializeField] string m_HandsHint = "Raise your hands in view";
    [Tooltip("How far in front of the pilot's eyes the hands hint is, in meters.")]
    [SerializeField] float m_HandsHintDistance = 0.5f;
    [Tooltip("Seconds before the first hint appears.")]
    [SerializeField] float m_FirstHintDelay = 2f;
    [Tooltip("Thrust (0 to 1) to hold for a moment to finish the take-off step.")]
    [SerializeField] float m_TakeOffThrust = 0.3f;
    [Tooltip("Seconds of steering to finish the steering step.")]
    [SerializeField] float m_SteerTime = 1.5f;

    class LeverGlow
    {
        public CockpitLever lever;
        public readonly List<Renderer> shells = new List<Renderer>();
        public float level; // 0 = off, 1 = full glow (fades in and out)
    }

    LeverGlow m_ThrottleGlow;
    LeverGlow m_JoystickGlow;
    MaterialPropertyBlock m_Properties;
    TextMeshProUGUI m_TakeOffLabel;
    TextMeshProUGUI m_SteerLabel;
    TextMeshProUGUI m_RepairLabel;
    TextMeshProUGUI m_HandsLabel;
    bool m_WaitingForHands; // Back in the seat after a repair, hands not tracked yet
    readonly List<XRHandSubsystem> m_HandSubsystems = new List<XRHandSubsystem>();
    RawImage m_RepairGlow;

    bool m_TakeOffLearned;
    bool m_SteerLearned;
    bool m_RepairLearned;
    float m_TakeOffTimer; // Time the throttle has been held at a real thrust
    float m_SteerTimer;   // Steering time, counted from the start (a player may steer before taking off)

    void Start()
    {
        m_Properties = new MaterialPropertyBlock();
        m_ThrottleGlow = CreateGlow(m_Throttle);
        m_JoystickGlow = CreateGlow(m_Joystick);
        m_TakeOffLabel = CreateLabel(HandleBounds(m_Throttle), m_TakeOffHint);
        m_SteerLabel = CreateLabel(HandleBounds(m_Joystick), m_SteerHint);
        // Right in front of the pilot's eyes, a bit lower.
        var ship = m_Ship.transform;
        var inFront = CockpitDisplay.PilotHead(m_Seat) + ship.forward * m_HandsHintDistance - ship.up * 0.1f;
        m_HandsLabel = CreateLabelAt(inFront, m_HandsHint);
        m_Health.Repaired += () =>
        {
            m_RepairLearned = true;
            m_WaitingForHands = true;
        };
    }

    void Update()
    {
        UpdateSteps();

        // Slow breathing pulse, between half and full glow.
        var pulse = Mathf.Lerp(0.5f, 1f, 0.5f + 0.5f * Mathf.Sin(Time.time * m_PulseSpeed * Mathf.PI * 2f));
        UpdateGlow(m_ThrottleGlow, !m_TakeOffLearned, pulse);
        UpdateGlow(m_JoystickGlow, m_TakeOffLearned && !m_SteerLearned, pulse); // After the throttle

        // Hints fade in when their step comes, and out when it's done.
        var started = Time.timeSinceLevelLoad > m_FirstHintDelay;
        FadeLabel(m_TakeOffLabel, started && !m_TakeOffLearned);
        FadeLabel(m_SteerLabel, started && m_TakeOffLearned && !m_SteerLearned);
        UpdateRepair(pulse);

        // Back from the repair with the controllers in hand: the headset switches back to the hands only once it sees them.
        // Not needed anymore once the ship flies again (the player went on with the controllers).
        if (m_WaitingForHands && (HandsTracked() != false || (!m_Ship.Parked && m_Ship.Thrust > 0.05f)))
            m_WaitingForHands = false;
        FadeLabel(m_HandsLabel, m_WaitingForHands);
    }

    /// <summary>True if a hand is tracked, false if not, null if there is no hand tracking (editor, no headset).</summary>
    bool? HandsTracked()
    {
        SubsystemManager.GetSubsystems(m_HandSubsystems);
        foreach (var hands in m_HandSubsystems)
            if (hands.running)
                return hands.leftHand.isTracked || hands.rightHand.isTracked;
        return null;
    }

    void UpdateSteps()
    {
        // Take off: hold the throttle at a real thrust for a moment.
        m_TakeOffTimer = m_Ship.Thrust >= m_TakeOffThrust ? m_TakeOffTimer + Time.deltaTime : 0f;
        if (m_TakeOffTimer > 1f)
            m_TakeOffLearned = true;

        // Steer: tilt the joystick for a little while in total.
        if (Mathf.Max(Mathf.Abs(m_Joystick.Side), Mathf.Abs(m_Joystick.Forward)) > 0.3f)
            m_SteerTimer += Time.deltaTime;
        if (m_SteerTimer >= m_SteerTime)
            m_SteerLearned = true;
    }

    /// <summary>The lever glows until its step is learned, except while a hand holds it.</summary>
    void UpdateGlow(LeverGlow glow, bool needed, float pulse)
    {
        var target = needed && !glow.lever.isSelected ? 1f : 0f;
        glow.level = Mathf.MoveTowards(glow.level, target, Time.deltaTime * 2f);

        var visible = glow.level > 0f;
        m_Properties.SetColor("_Color", m_GlowColor);
        m_Properties.SetFloat("_Intensity", m_GlowIntensity * glow.level * pulse);
        m_Properties.SetFloat("_Grow", m_GlowWidth);
        foreach (var shell in glow.shells)
        {
            shell.enabled = visible;
            if (visible)
                shell.SetPropertyBlock(m_Properties);
        }
    }

    /// <summary>The first time the ship is broken: the "(A)" glows and a hint says what to do, until the repair starts.</summary>
    void UpdateRepair(float pulse)
    {
        // Repair asked: learned, the hint goes away at once (it would show through the canopy during the space walk).
        if (m_Health.RepairInProgress && !m_RepairLearned)
        {
            m_RepairLearned = true;
            if (m_RepairLabel != null)
            {
                m_RepairLabel.alpha = 0f;
                m_RepairGlow.color = Color.clear;
            }
        }
        var needed = !m_RepairLearned && m_Health.IsBroken;
        if (m_RepairLabel == null)
        {
            if (!needed || m_Health.RepairButton == null)
                return;

            // Soft yellow glow behind the "(A)", on the gauge.
            var button = m_Health.RepairButton;
            m_RepairGlow = CockpitDisplay.AddImage(button.parent, CockpitDisplay.SoftGlow, new Vector2(48f, 48f), button.anchoredPosition);
            m_RepairGlow.transform.SetSiblingIndex(button.GetSiblingIndex()); // Behind the text
            m_RepairGlow.color = Color.clear;

            m_RepairLabel = CreateLabel(new Bounds(button.position, Vector3.one * 0.05f), m_RepairHint);
            // Above the gauge, the canopy's frame passes between the eyes and the hint: drawn over it, always readable.
            CockpitDisplay.DrawOnTop(m_RepairLabel);
        }

        FadeLabel(m_RepairLabel, needed);
        var glowColor = m_GlowColor;
        glowColor.a = m_RepairLabel.alpha * pulse * 0.8f;
        m_RepairGlow.color = glowColor;
    }

    /// <summary>One glow shell around each handle of the lever: a smoothed copy of its mesh, inflated by the shader.</summary>
    LeverGlow CreateGlow(CockpitLever lever)
    {
        var glow = new LeverGlow { lever = lever };
        foreach (var handle in lever.Handles)
        {
            var smoothing = m_GlowSmoothing / handle.lossyScale.x; // In the mesh's own units
            var shell = new GameObject("Glow");
            shell.transform.SetParent(handle, false); // Follows the handle when it tilts
            shell.AddComponent<MeshFilter>().sharedMesh = SmoothShape(handle.GetComponent<MeshFilter>().sharedMesh, smoothing);
            var shellRenderer = shell.AddComponent<MeshRenderer>();
            shellRenderer.sharedMaterial = m_GlowMaterial;
            shellRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            shellRenderer.receiveShadows = false;
            shellRenderer.enabled = false;
            glow.shells.Add(shellRenderer);
        }
        return glow;
    }

    /// <summary>
    /// Copy of the mesh with its small details smoothed out: each point (and its normal) becomes the average of all
    /// points within the radius. The glow then follows the overall shape of the handle, not each button,
    /// and inflating it along the normals leaves no gaps at the sharp edges.
    /// </summary>
    static Mesh SmoothShape(Mesh source, float radius)
    {
        if (!source.isReadable)
            return source;

        var mesh = Instantiate(source);
        var vertices = mesh.vertices;
        var normals = mesh.normals;

        // Points at the same place (split for sharp edges or UVs) count once, with their normals summed.
        var index = new Dictionary<Vector3, int>();
        var points = new List<Vector3>();
        var pointNormals = new List<Vector3>();
        var vertexPoint = new int[vertices.Length];
        for (var i = 0; i < vertices.Length; i++)
        {
            if (!index.TryGetValue(vertices[i], out var p))
            {
                p = points.Count;
                index[vertices[i]] = p;
                points.Add(vertices[i]);
                pointNormals.Add(Vector3.zero);
            }
            pointNormals[p] += normals[i];
            vertexPoint[i] = p;
        }

        // Grid of cells as big as the radius: neighbors are in the 27 cells around a point.
        var grid = new Dictionary<Vector3Int, List<int>>();
        Vector3Int Cell(Vector3 point) => Vector3Int.FloorToInt(point / radius);
        for (var p = 0; p < points.Count; p++)
        {
            if (!grid.TryGetValue(Cell(points[p]), out var list))
                grid[Cell(points[p])] = list = new List<int>();
            list.Add(p);
        }

        var smoothPoints = new Vector3[points.Count];
        var smoothNormals = new Vector3[points.Count];
        for (var p = 0; p < points.Count; p++)
        {
            var cell = Cell(points[p]);
            var position = Vector3.zero;
            var normal = Vector3.zero;
            var count = 0;
            for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
            for (var z = -1; z <= 1; z++)
            {
                if (!grid.TryGetValue(cell + new Vector3Int(x, y, z), out var list))
                    continue;
                foreach (var q in list)
                {
                    if ((points[q] - points[p]).sqrMagnitude > radius * radius)
                        continue;
                    position += points[q];
                    normal += pointNormals[q].normalized;
                    count++;
                }
            }
            smoothPoints[p] = position / count;
            smoothNormals[p] = normal.sqrMagnitude > 0f ? normal.normalized : pointNormals[p].normalized;
        }

        for (var i = 0; i < vertices.Length; i++)
        {
            vertices[i] = smoothPoints[vertexPoint[i]];
            normals[i] = smoothNormals[vertexPoint[i]];
        }
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>A small hint floating just above the given place, turned toward the pilot.</summary>
    TextMeshProUGUI CreateLabel(Bounds above, string text)
    {
        var position = above.center + m_Ship.transform.up * (above.extents.magnitude + 0.06f);
        return CreateLabelAt(position, text);
    }

    /// <summary>A small hint at the given place, turned toward the pilot.</summary>
    TextMeshProUGUI CreateLabelAt(Vector3 position, string text)
    {
        var up = m_Ship.transform.up;
        var pilotHead = CockpitDisplay.PilotHead(m_Seat);

        var canvas = new GameObject("Hint", typeof(RectTransform), typeof(Canvas));
        canvas.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(300f, 40f); // Millimeters
        canvas.transform.SetPositionAndRotation(position, Quaternion.LookRotation(position - pilotHead, up));
        canvas.transform.localScale = Vector3.one * 0.001f;
        canvas.transform.SetParent(m_Ship.transform, true);

        var label = CockpitDisplay.AddHint(canvas.transform, 22f, new Vector2(300f, 40f), Vector2.zero);
        label.text = text;
        label.color = m_GlowColor;
        label.alpha = 0f;
        label.gameObject.SetActive(false);
        return label;
    }

    static void FadeLabel(TextMeshProUGUI label, bool visible)
    {
        label.alpha = Mathf.MoveTowards(label.alpha, visible ? 1f : 0f, Time.deltaTime * 1.5f);
        label.gameObject.SetActive(label.alpha > 0f || visible);
    }

    static Bounds HandleBounds(CockpitLever lever)
    {
        var bounds = lever.Handles[0].GetComponent<Renderer>().bounds;
        foreach (var handle in lever.Handles)
            bounds.Encapsulate(handle.GetComponent<Renderer>().bounds);
        return bounds;
    }
}
