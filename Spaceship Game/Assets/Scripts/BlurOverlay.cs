using System.Collections;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Strong blur of the whole view, in front of a camera (both eyes in VR), for menus: the game stays visible behind,
/// soft and a bit darker, so going back to the game is a gentle transition. Like ScreenFade, it lives on its own
/// object (a child of the camera) and fades with unscaled time (it works while the game is frozen).
/// </summary>
public class BlurOverlay : MonoBehaviour
{
    Material m_Material;
    MeshRenderer m_Renderer;
    UniversalAdditionalCameraData m_CameraData;
    // The camera image (opaque texture) stays on while any blur of that camera is there: two blurs may overlap (Game 2's
    // repair ending right when the end screen opens). The last one gone puts the camera back as it was; before, a blur
    // going away switched it off under the other one, which then only showed gray.
    static readonly System.Collections.Generic.Dictionary<UniversalAdditionalCameraData, (int count, CameraOverrideOption original)> s_ColorUsers =
        new System.Collections.Generic.Dictionary<UniversalAdditionalCameraData, (int, CameraOverrideOption)>();
    float m_Strength;
    Coroutine m_Fade;

    // The hands would be hidden behind the blur: while it is there, the hands of this camera's rig are drawn after it
    // (copies of their materials, later in the drawing order), so the player sees them to press the menu's buttons.
    const int k_HandsQueue = 4090; // After the blur (Overlay+60) and the menus (Overlay+75..80)
    readonly System.Collections.Generic.Dictionary<Renderer, (Material[] original, Material[] raised)> m_HandMaterials =
        new System.Collections.Generic.Dictionary<Renderer, (Material[], Material[])>();
    Transform m_Rig;
    float m_NextHandsCheck;

    void Update()
    {
        if (Time.unscaledTime >= m_NextHandsCheck) // Hand models may appear later (when the hands are first seen)
            RaiseHands();
    }

    void RaiseHands()
    {
        m_NextHandsCheck = Time.unscaledTime + 0.5f;
        if (m_Rig == null)
            return;
        foreach (var hand in m_Rig.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (m_HandMaterials.ContainsKey(hand))
                continue;
            var original = hand.sharedMaterials;
            if (System.Array.Exists(original, m => m != null && m.renderQueue >= k_HandsQueue))
                continue; // Already drawn over another blur
            var raised = new Material[original.Length];
            for (var i = 0; i < original.Length; i++)
            {
                if (original[i] == null)
                    continue;
                // Keeps their order: depth first (opaque queues), then the visible hand (transparent queues).
                var order = original[i].renderQueue >= 3000 ? 2 : original[i].renderQueue >= 2450 ? 1 : 0;
                raised[i] = new Material(original[i]) { renderQueue = k_HandsQueue + order };
            }
            m_HandMaterials[hand] = (original, raised);
            hand.sharedMaterials = raised;
        }
    }

    /// <summary>Current blur, from 0 (none) to 1 (full).</summary>
    public float Strength => m_Strength;

    /// <summary>Blur in front of the camera's eyes, starting at the given strength (0 = none, 1 = full).</summary>
    public static BlurOverlay On(Camera camera, float strength)
    {
        var go = new GameObject("Blur Overlay");
        go.transform.SetParent(camera.transform, false);
        // Just past the near clip plane, big enough to cover the whole view (like ScreenFade, a bit closer to it).
        go.transform.localPosition = new Vector3(0f, 0f, camera.nearClipPlane * 1.4f);
        go.transform.localScale = Vector3.one * (camera.nearClipPlane * 40f);
        go.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");

        var blur = go.AddComponent<BlurOverlay>();
        blur.m_Renderer = go.AddComponent<MeshRenderer>();
        blur.m_Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        blur.m_Renderer.receiveShadows = false;
        blur.m_Material = new Material(Resources.Load<Shader>("BlurOverlay"));
        blur.m_Renderer.sharedMaterial = blur.m_Material;

        // The blur reads the camera's image (its opaque texture): switched on for this camera only, while blurred.
        blur.m_CameraData = camera.GetUniversalAdditionalCameraData();
        if (blur.m_CameraData != null)
        {
            var users = s_ColorUsers.TryGetValue(blur.m_CameraData, out var entry) ? entry : (0, blur.m_CameraData.requiresColorOption);
            s_ColorUsers[blur.m_CameraData] = (users.Item1 + 1, users.Item2);
            blur.m_CameraData.requiresColorOption = CameraOverrideOption.On;
        }

        var origin = camera.GetComponentInParent<Unity.XR.CoreUtils.XROrigin>();
        blur.m_Rig = origin != null ? origin.transform : camera.transform.root;
        blur.SetStrength(strength);
        blur.RaiseHands();
        return blur;
    }

    /// <summary>Changes the blur to the given strength in the given time (seconds). Replaces a fade in progress.</summary>
    public Coroutine FadeTo(float strength, float duration)
    {
        if (m_Fade != null)
            StopCoroutine(m_Fade);
        m_Fade = StartCoroutine(Fade(strength, duration, false));
        return m_Fade;
    }

    /// <summary>Fades the blur out, on its own, then goes away.</summary>
    public void FadeOutAndRemove(float duration)
    {
        if (m_Fade != null)
            StopCoroutine(m_Fade);
        m_Fade = StartCoroutine(Fade(0f, duration, true));
    }

    IEnumerator Fade(float strength, float duration, bool remove)
    {
        var start = m_Strength;
        for (var time = 0f; time < duration; time += Time.unscaledDeltaTime)
        {
            SetStrength(Mathf.Lerp(start, strength, Mathf.SmoothStep(0f, 1f, time / duration)));
            yield return null;
        }
        SetStrength(strength);
        m_Fade = null;
        if (remove)
            Destroy(gameObject);
    }

    void SetStrength(float strength)
    {
        m_Strength = strength;
        m_Material.SetFloat("_Strength", strength);
        m_Renderer.enabled = strength > 0f;
    }

    void OnDestroy()
    {
        foreach (var pair in m_HandMaterials)
        {
            foreach (var raised in pair.Value.raised)
                if (raised != null)
                    Destroy(raised);
            if (pair.Key != null)
                pair.Key.sharedMaterials = pair.Value.original;
        }
        if (m_CameraData != null && s_ColorUsers.TryGetValue(m_CameraData, out var users))
        {
            if (users.count <= 1)
            {
                s_ColorUsers.Remove(m_CameraData);
                m_CameraData.requiresColorOption = users.original;
            }
            else
                s_ColorUsers[m_CameraData] = (users.count - 1, users.original);
        }
        Destroy(m_Material);
    }
}
