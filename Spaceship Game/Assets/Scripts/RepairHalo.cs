using System.Collections;
using UnityEngine;

/// <summary>
/// Soft yellow ring pulsing around a repair task (its middle stays clear: the task is seen through it) (like the cockpit tutorial's glows), so it is seen from far away:
/// it always faces the player and never looks smaller than a few degrees. Hidden (faded out) once the task is done.
/// </summary>
public class RepairHalo : MonoBehaviour
{
    float m_Size;
    Vector3 m_Center; // Around this point of the station (local)
    float m_Strength = 1f;
    Material m_Material;

    const float k_MinAngularSize = 0.12f; // Never smaller than this part of its distance (seen from far away)

    /// <summary>A halo around the given point of the station (local), at least the given size (meters).</summary>
    public static RepairHalo Create(Transform station, Vector3 localCenter, float size)
    {
        var go = RepairFx.Part("Halo", station, Resources.GetBuiltinResource<Mesh>("Quad.fbx"), null, localCenter);
        var halo = go.AddComponent<RepairHalo>();
        halo.m_Size = size;
        halo.m_Center = localCenter;
        halo.m_Material = RepairFx.GlowMaterial(Color.clear, RepairFx.Ring);
        var renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = halo.m_Material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        halo.LateUpdate();
        return halo;
    }

    void LateUpdate()
    {
        var camera = RepairFx.ViewCamera();
        if (camera != null)
        {
            var center = transform.parent.TransformPoint(m_Center);
            var toCamera = camera.transform.position - center;
            var size = Mathf.Max(m_Size, toCamera.magnitude * k_MinAngularSize);
            // Moved toward the player a bit: a flat glow, it would else cut through the hull (half hidden).
            transform.position = center + toCamera.normalized * Mathf.Min(size * 0.3f, toCamera.magnitude * 0.5f);
            transform.rotation = Quaternion.LookRotation(-toCamera, camera.transform.up);
            transform.localScale = Vector3.one * size / Mathf.Max(1e-4f, transform.parent.lossyScale.x);
        }
        // Pulses like the tutorial glows (about once per second).
        var pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * Mathf.PI * 2f * 0.9f);
        var color = RepairFx.Yellow;
        color.a = Mathf.Lerp(0.35f, 0.9f, pulse) * m_Strength;
        m_Material.SetColor("_Color", color);
    }

    /// <summary>The task is done: the halo fades out and goes away.</summary>
    public void Hide()
    {
        if (isActiveAndEnabled)
            StartCoroutine(FadeOut());
    }

    IEnumerator FadeOut()
    {
        for (var time = 0f; time < 0.6f; time += Time.deltaTime)
        {
            m_Strength = 1f - time / 0.6f;
            yield return null;
        }
        Destroy(gameObject);
    }

    void OnDestroy() => Destroy(m_Material);
}
