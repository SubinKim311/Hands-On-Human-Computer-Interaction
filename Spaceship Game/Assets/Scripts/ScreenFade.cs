using System.Collections;
using UnityEngine;

/// <summary>
/// Fade to black and back, in front of a camera (both eyes in VR): a black quad just in front of the eyes, drawn over
/// everything. It runs on its own object (a child of the camera), so a fade keeps going even if the script or scene
/// that started it goes away, and removes itself once faded back in.
/// </summary>
public class ScreenFade : MonoBehaviour
{
    Material m_Material;
    float m_Alpha;

    /// <summary>Black in front of the camera's eyes, starting at the given opacity (0 = clear, 1 = black).</summary>
    public static ScreenFade On(Camera camera, float alpha)
    {
        var go = new GameObject("Screen Fade");
        go.transform.SetParent(camera.transform, false);
        // Just past the near clip plane, big enough to cover the whole view.
        go.transform.localPosition = new Vector3(0f, 0f, camera.nearClipPlane * 1.5f);
        go.transform.localScale = Vector3.one * (camera.nearClipPlane * 40f);

        go.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        var fade = go.AddComponent<ScreenFade>();
        fade.m_Material = new Material(Resources.Load<Shader>("ScreenFade"));
        renderer.sharedMaterial = fade.m_Material;
        fade.SetAlpha(alpha);
        return fade;
    }

    /// <summary>Fades to the given opacity in the given time (seconds).</summary>
    public IEnumerator FadeTo(float alpha, float duration)
    {
        var start = m_Alpha;
        for (var time = 0f; time < duration; time += Time.unscaledDeltaTime)
        {
            SetAlpha(Mathf.Lerp(start, alpha, Mathf.SmoothStep(0f, 1f, time / duration)));
            yield return null;
        }
        SetAlpha(alpha);
    }

    /// <summary>Fades back in (from black to clear), on its own, then goes away.</summary>
    public void FadeInAndRemove(float duration) => StartCoroutine(FadeInThenRemove(duration));

    IEnumerator FadeInThenRemove(float duration)
    {
        yield return FadeTo(0f, duration);
        Destroy(gameObject);
    }

    void SetAlpha(float alpha)
    {
        m_Alpha = alpha;
        m_Material.color = new Color(0f, 0f, 0f, alpha);
        GetComponent<MeshRenderer>().enabled = alpha > 0f;
    }

    void OnDestroy() => Destroy(m_Material);
}
