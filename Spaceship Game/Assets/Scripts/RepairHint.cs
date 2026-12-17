using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// The first time the player meets a kind of repair task (hull piece, screw, asteroid shard): a small hint above it,
/// like the cockpit tutorial's ("Tilt to steer"), facing the player, until that task is done. Not shown again for that
/// kind of task during the game (starting a new game shows them again).
/// </summary>
public class RepairHint : MonoBehaviour
{
    static readonly HashSet<string> s_Learned = new HashSet<string>();

    string m_Kind;
    TextMeshProUGUI m_Label, m_Detail;
    bool m_Leaving;

    const float k_ShowDistance = 3f; // Shown when the player is this close, in meters

    /// <summary>Forgets every learned task (new game).</summary>
    public static void ResetAll() => s_Learned.Clear();

    /// <summary>
    /// The hint above the station (local position), if this kind of task is new to the player (else null). Detail: under
    /// it, smaller (how to do it: which button...).
    /// </summary>
    public static RepairHint Show(Transform station, string kind, string text, string detail, Vector3 localPosition)
    {
        if (s_Learned.Contains(kind))
            return null;

        var canvas = new GameObject("Repair Hint", typeof(RectTransform), typeof(Canvas));
        canvas.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(400f, 50f); // Millimeters
        canvas.transform.SetParent(station, false);
        canvas.transform.localPosition = localPosition;
        canvas.transform.localScale = Vector3.one * 0.001f / Mathf.Max(1e-4f, station.lossyScale.x);

        var hint = canvas.AddComponent<RepairHint>();
        hint.m_Kind = kind;
        hint.m_Label = CockpitDisplay.AddHint(canvas.transform, 30f, new Vector2(400f, 50f), Vector2.zero);
        hint.m_Label.text = text;
        hint.m_Label.color = RepairFx.Yellow;
        hint.m_Label.alpha = 0f;
        if (!string.IsNullOrEmpty(detail))
        {
            hint.m_Detail = CockpitDisplay.AddHint(canvas.transform, 17f, new Vector2(420f, 50f), new Vector2(0f, -45f));
            hint.m_Detail.enableAutoSizing = false;
            hint.m_Detail.textWrappingMode = TextWrappingModes.Normal; // Two lines if needed
            hint.m_Detail.fontStyle = FontStyles.Normal;
            hint.m_Detail.text = detail;
            hint.m_Detail.color = new Color(1f, 0.93f, 0.75f); // Like the space walk intro's details
            hint.m_Detail.alpha = 0f;
        }
        return hint;
    }

    /// <summary>The task is done: learned, the hint fades out and goes away.</summary>
    public void Done()
    {
        s_Learned.Add(m_Kind);
        m_Leaving = true;
    }

    void LateUpdate()
    {
        var camera = RepairFx.ViewCamera();
        var visible = !m_Leaving;
        if (camera != null)
        {
            var toCamera = camera.transform.position - transform.position;
            transform.rotation = Quaternion.LookRotation(-toCamera, camera.transform.up);
            visible &= toCamera.magnitude < k_ShowDistance;
        }
        m_Label.alpha = Mathf.MoveTowards(m_Label.alpha, visible ? 1f : 0f, Time.deltaTime * 2f);
        if (m_Detail != null)
            m_Detail.alpha = m_Label.alpha;
        if (m_Leaving && m_Label.alpha <= 0f)
            Destroy(gameObject);
    }
}
