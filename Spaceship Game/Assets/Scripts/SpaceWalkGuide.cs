using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// Guide of the space walk (Game 1), created by the Repair Mission, following the player's head, in the tutorial's
/// yellow and font:
/// - Just out of the cockpit: why they are there ("Find what's broken on your ship") and how to move (the joysticks),
///   until they have moved a bit (or done a task).
/// - A yellow arrow at the edge of the view, pointing toward the nearest task left to do while it is out of sight.
/// - While it is in sight but still far: a yellow arrow above it, pointing down at it, seen through the hull.
/// </summary>
public class SpaceWalkGuide : MonoBehaviour
{
    const float k_Distance = 0.6f;                 // In front of the eyes, in meters
    const float k_MinReadTime = 4f;                // The intro stays at least this long, in seconds...
    const float k_MoveToLearn = 1.5f;              // ...and until the player has moved this far, in meters
    const float k_MarkerUntil = 1.5f;              // The arrow above the task goes away once the player is this close, in meters
    const float k_FoundDistance = 1f;             // For the game data: the head this close to a task = the place found
    static readonly Vector2 k_ArrowRing = new Vector2(0.16f, 0.1f); // Where the arrow goes around the center of the view

    Camera m_Camera;
    Transform m_Rig;
    IReadOnlyList<RepairTask> m_Tasks;
    Vector3 m_RigStart;
    Vector3 m_RigLast;
    bool m_Found;
    float m_Time;
    bool m_IntroDone;
    readonly List<TextMeshProUGUI> m_IntroLines = new List<TextMeshProUGUI>();
    Transform m_Arrow;
    Material m_ArrowMaterial;
    Transform m_Marker;
    Material m_MarkerMaterial;
    float m_MarkerAlpha;
    float m_ArrowAlpha;
    float m_ArrowAngle;
    bool m_ArrowPlaced;

    /// <summary>The guide in front of the camera; moving is measured on the rig; points toward the tasks.</summary>
    public static SpaceWalkGuide Create(Camera camera, Transform rig, IReadOnlyList<RepairTask> tasks)
    {
        var guide = new GameObject("Space Walk Guide").AddComponent<SpaceWalkGuide>();
        guide.transform.SetParent(camera.transform, false);
        guide.m_Camera = camera;
        guide.m_Rig = rig;
        guide.m_Tasks = tasks;
        guide.m_RigStart = guide.m_RigLast = rig.position;
        guide.BuildIntro();
        guide.BuildArrow();
        return guide;
    }

    void BuildIntro()
    {
        var canvas = new GameObject("Intro", typeof(RectTransform), typeof(Canvas));
        canvas.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(400f, 120f); // Millimeters
        canvas.transform.SetParent(transform, false);
        canvas.transform.SetLocalPositionAndRotation(new Vector3(0f, 0.06f, k_Distance), Quaternion.identity);
        canvas.transform.localScale = Vector3.one * 0.001f;

        // The goal stands out (tutorial yellow); how to move is a detail under it, like the other details.
        var details = new Color(1f, 0.93f, 0.75f);
        AddLine(canvas.transform, "Find what's broken on your ship", 26f, 22f, RepairFx.Yellow);
        AddLine(canvas.transform, "Fly with the joysticks", 15f, -10f, details, FontStyles.Normal);
        AddLine(canvas.transform, "Left: move     Right: turn, up/down", 15f, -32f, details, FontStyles.Normal);
    }

    void AddLine(Transform canvas, string text, float size, float y, Color color, FontStyles style = FontStyles.Bold)
    {
        var label = CockpitDisplay.AddHint(canvas, size, new Vector2(400f, size * 1.4f), new Vector2(0f, y));
        label.fontStyle = style; // Bold: the tutorial's hints; normal: details
        label.text = text;
        label.color = color;
        label.alpha = 0f;
        CockpitDisplay.DrawOnTop(label); // Never hidden by the ship
        m_IntroLines.Add(label);
    }

    // A flat arrowhead pointing right (+x), drawn over everything (it's part of the view, not of the world).
    void BuildArrow()
    {
        var mesh = new Mesh { name = "Guide Arrow" };
        mesh.vertices = new[]
        {
            new Vector3(0.022f, 0f, 0f),      // Tip
            new Vector3(-0.014f, 0.022f, 0f), // Top
            new Vector3(-0.004f, 0f, 0f),     // Notch
            new Vector3(-0.014f, -0.022f, 0f) // Bottom
        };
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.RecalculateBounds();
        m_ArrowMaterial = RepairFx.GlowMaterial(new Color(RepairFx.Yellow.r, RepairFx.Yellow.g, RepairFx.Yellow.b, 0f));
        m_ArrowMaterial.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
        m_ArrowMaterial.renderQueue = 4000;
        var arrow = RepairFx.Part("Arrow", transform, mesh, m_ArrowMaterial, new Vector3(0f, 0f, k_Distance));
        m_Arrow = arrow.transform;
        // The same arrow, bigger, above the task in the world.
        m_MarkerMaterial = new Material(m_ArrowMaterial);
        m_Marker = RepairFx.Part("Marker", transform, mesh, m_MarkerMaterial, Vector3.zero).transform;
        m_Marker.gameObject.SetActive(false);
        arrow.SetActive(false);
    }

    void LateUpdate()
    {
        if (m_Camera == null)
            return;
        m_Time += Time.deltaTime;
        var over = GameSession.IsOver;

        // Intro: until the player has moved a bit (and had time to read), or has done a task.
        if (!m_IntroDone && m_Time >= k_MinReadTime && (Vector3.Distance(m_Rig.position, m_RigStart) >= k_MoveToLearn || AnyDone()))
            m_IntroDone = true;
        var introAlpha = !m_IntroDone && !over ? 1f : 0f;
        foreach (var line in m_IntroLines)
            line.alpha = Mathf.MoveTowards(line.alpha, introAlpha, Time.deltaTime * 2f);

        UpdateArrow(over);
        RecordData();
    }

    // Game data: how far the player flies in space, and when they first reach a task (finding it vs doing it).
    void RecordData()
    {
        GameLog.RepairMoved(Vector3.Distance(m_Rig.position, m_RigLast));
        m_RigLast = m_Rig.position;
        if (m_Found)
            return;
        var head = m_Camera.transform.position;
        foreach (var task in m_Tasks)
            if (task != null && !task.isCompleted && Vector3.Distance(task.transform.position, head) <= k_FoundDistance)
            {
                m_Found = true;
                GameLog.RepairFound();
                return;
            }
    }

    bool AnyDone()
    {
        foreach (var task in m_Tasks)
            if (task != null && task.isCompleted)
                return true;
        return false;
    }

    void UpdateArrow(bool over)
    {
        // The nearest task left to do.
        var head = m_Camera.transform.position;
        Transform target = null;
        var best = float.MaxValue;
        foreach (var task in m_Tasks)
        {
            if (task == null || task.isCompleted)
                continue;
            var d = (task.transform.position - head).sqrMagnitude;
            if (d < best)
            {
                best = d;
                target = task.transform;
            }
        }

        var show = false;
        var showMarker = false;
        if (target != null && !over)
        {
            // In sight (well inside the view): no arrow at the edge, but one above it while still far.
            var view = m_Camera.WorldToViewportPoint(target.position);
            var inSight = view.z > 0f && view.x > 0.2f && view.x < 0.8f && view.y > 0.2f && view.y < 0.8f;
            var distance = Vector3.Distance(target.position, head);
            if (inSight && distance > k_MarkerUntil)
            {
                showMarker = true;
                // The same size in the view at any distance (bigger than the edge arrow), bobbing up and down.
                var size = distance / k_Distance * 1.6f;
                var up = m_Camera.transform.up;
                var bob = 0.5f + 0.5f * Mathf.Sin(m_Time * Mathf.PI * 2f);
                var position = target.position + up * (0.05f * size * (1.2f + 0.4f * bob) + 0.1f);
                // Facing the player, its tip (+x) pointing down at the task.
                var rotation = Quaternion.LookRotation(position - head, up) * Quaternion.Euler(0f, 0f, -90f);
                m_Marker.SetPositionAndRotation(position, rotation);
                m_Marker.localScale = Vector3.one * size;
            }
            if (!inSight)
            {
                show = true;
                // Its direction across the view; behind the player: to the side to turn toward.
                var local = m_Camera.transform.InverseTransformPoint(target.position);
                var direction = new Vector2(local.x, local.y);
                if (local.z < 0f)
                    direction.x = (local.x >= 0f ? 1f : -1f) * (Mathf.Abs(local.x) - local.z);
                if (direction.sqrMagnitude < 1e-6f)
                    direction = Vector2.right;
                var angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
                m_ArrowAngle = m_ArrowPlaced ? Mathf.LerpAngle(m_ArrowAngle, angle, 1f - Mathf.Exp(-Time.deltaTime * 8f)) : angle;
                m_ArrowPlaced = true;
                var radians = m_ArrowAngle * Mathf.Deg2Rad;
                m_Arrow.SetLocalPositionAndRotation(
                    new Vector3(Mathf.Cos(radians) * k_ArrowRing.x, Mathf.Sin(radians) * k_ArrowRing.y, k_Distance),
                    Quaternion.Euler(0f, 0f, m_ArrowAngle));
            }
        }

        // Fades in and out, and pulses like the other tutorial glows.
        m_ArrowAlpha = Mathf.MoveTowards(m_ArrowAlpha, show ? 1f : 0f, Time.deltaTime * 3f);
        m_Arrow.gameObject.SetActive(m_ArrowAlpha > 0f);
        if (m_ArrowAlpha <= 0f)
            m_ArrowPlaced = false;
        var pulse = Mathf.Lerp(0.6f, 1f, 0.5f + 0.5f * Mathf.Sin(m_Time * Mathf.PI * 2f));
        var color = RepairFx.Yellow;
        color.a = m_ArrowAlpha * pulse;
        m_ArrowMaterial.SetColor("_Color", color);

        m_MarkerAlpha = Mathf.MoveTowards(m_MarkerAlpha, showMarker ? 1f : 0f, Time.deltaTime * 3f);
        m_Marker.gameObject.SetActive(m_MarkerAlpha > 0f);
        color.a = m_MarkerAlpha * pulse;
        m_MarkerMaterial.SetColor("_Color", color);
    }

    void OnDestroy()
    {
        if (m_MarkerMaterial != null)
            Destroy(m_MarkerMaterial);
        if (m_ArrowMaterial != null)
            Destroy(m_ArrowMaterial);
    }
}
