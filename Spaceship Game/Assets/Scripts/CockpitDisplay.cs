using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Helpers to draw small displays on the cockpit's round gauges (coin counter, health).
/// A display is a world-space canvas lying flat just in front of a gauge's screen,
/// attached to the gauge so it travels with the ship. Canvas units are millimeters.
/// </summary>
public static class CockpitDisplay
{
    public static readonly Color Background = new Color(0.01f, 0.03f, 0.06f, 1f);

    static Texture2D s_Disk;
    static Texture2D s_SoftGlow;

    /// <summary>A white soft round glow, brightest in the center and fading to the edge (tint it with the image color).</summary>
    public static Texture2D SoftGlow
    {
        get
        {
            if (s_SoftGlow == null)
            {
                const int size = 128;
                s_SoftGlow = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var distance = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size / 2f, size / 2f)) / (size / 2f);
                    var glow = Mathf.Clamp01(1f - distance);
                    s_SoftGlow.SetPixel(x, y, new Color(1f, 1f, 1f, glow * glow));
                }
                s_SoftGlow.Apply();
            }
            return s_SoftGlow;
        }
    }

    /// <summary>A white disk with soft edges (tint it with the image color).</summary>
    public static Texture2D Disk
    {
        get
        {
            if (s_Disk == null)
            {
                const int size = 128;
                s_Disk = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var distance = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size / 2f, size / 2f));
                    s_Disk.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(size / 2f - distance)));
                }
                s_Disk.Apply();
            }
            return s_Disk;
        }
    }

    /// <summary>
    /// Creates the canvas lying flat on the gauge's screen (same plane and center as the screen mesh, so it stays
    /// aligned from every point of view), just in front of it, upright for the pilot sitting on the seat.
    /// </summary>
    public static Transform CreateCanvas(string name, Transform gauge, Transform seat, float sizeInMillimeters, float distanceFromGauge)
    {
        var pilotHead = PilotHead(seat);

        // The screen's plane, from its mesh: center of the mesh, and the mean direction of the faces seen by the pilot.
        var meshFilter = gauge.GetComponentInChildren<MeshFilter>();
        var mesh = meshFilter.sharedMesh;
        var meshTransform = meshFilter.transform;
        var center = meshTransform.TransformPoint(mesh.bounds.center);
        var toPilot = pilotHead - center;
        var normal = Vector3.zero;
        foreach (var n in mesh.normals)
        {
            var worldNormal = meshTransform.TransformDirection(n);
            if (Vector3.Dot(worldNormal, toPilot) > 0f)
                normal += worldNormal;
        }
        normal = normal.sqrMagnitude > 0f ? normal.normalized : toPilot.normalized;

        // In front of the screen's front surface (the screen may have some thickness).
        var front = 0f;
        foreach (var v in mesh.vertices)
            front = Mathf.Max(front, Vector3.Dot(meshTransform.TransformPoint(v) - center, normal));

        var canvas = new GameObject(name, typeof(RectTransform), typeof(Canvas));
        canvas.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        canvas.GetComponent<RectTransform>().sizeDelta = Vector2.one * sizeInMillimeters;
        canvas.transform.SetPositionAndRotation(
            center + normal * (front + distanceFromGauge),
            Quaternion.LookRotation(-normal, Vector3.ProjectOnPlane(seat.up, normal)));
        canvas.transform.localScale = Vector3.one * (0.001f * gauge.lossyScale.x); // Grows with the gauge if it is scaled
        canvas.transform.SetParent(gauge, true);
        return canvas.transform;
    }

    public static RawImage AddImage(Transform parent, Texture texture, Vector2 size, Vector2 position, float angle = 0f)
    {
        var go = new GameObject("Image", typeof(RectTransform), typeof(RawImage));
        go.transform.SetParent(parent, false);
        var image = go.GetComponent<RawImage>();
        image.texture = texture;
        image.rectTransform.sizeDelta = size;
        image.rectTransform.anchoredPosition = position;
        image.rectTransform.localRotation = Quaternion.Euler(0f, 0f, angle);
        return image;
    }

    public static TextMeshProUGUI AddText(Transform parent, float fontSize, Vector2 size, Vector2 position)
    {
        var go = new GameObject("Text", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var text = go.AddComponent<TextMeshProUGUI>();
        text.fontSize = fontSize;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.Center;
        text.rectTransform.sizeDelta = size;
        text.rectTransform.anchoredPosition = position;
        return text;
    }

    /// <summary>A small hint (tutorial): in the secondary font (Xolonium, Resources/Fonts), easy to read in small sizes.</summary>
    public static TextMeshProUGUI AddHint(Transform parent, float fontSize, Vector2 size, Vector2 position)
    {
        var text = AddText(parent, fontSize, size, position);
        var font = Resources.Load<TMP_FontAsset>("Fonts/Xolonium-Regular SDF");
        if (font != null)
            text.font = font; // Bold: Xolonium's own bold face (set in the font asset)
        // Xolonium is wide: a long hint gets a bit smaller to stay on its line.
        text.enableAutoSizing = true;
        text.fontSizeMax = fontSize;
        text.fontSizeMin = fontSize * 0.6f;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        return text;
    }

    /// <summary>
    /// The text is drawn over everything around it (never hidden by a part of the ship), but still under the menus' blur.
    /// </summary>
    public static void DrawOnTop(TextMeshProUGUI text)
    {
        var overlay = Resources.Load<Material>("Fonts/OverlayText"); // Its shader: TextMeshPro's overlay one (no depth test)
        if (overlay == null)
            return;
        text.fontSharedMaterial = new Material(text.fontSharedMaterial) { shader = overlay.shader, renderQueue = 4000 };
    }

    /// <summary>Where the head of the pilot sitting on the seat is, roughly (world space).</summary>
    public static Vector3 PilotHead(Transform seat)
    {
        var seatBounds = RendererBounds(seat);
        return new Vector3(seatBounds.center.x, seatBounds.max.y - 0.08f, seatBounds.center.z + 0.05f);
    }

    public static Bounds RendererBounds(Transform target)
    {
        var renderers = target.GetComponentsInChildren<Renderer>();
        var bounds = renderers[0].bounds;
        foreach (var r in renderers)
            bounds.Encapsulate(r.bounds);
        return bounds;
    }
}
