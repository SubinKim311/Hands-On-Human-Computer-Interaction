using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Floating menu (start menu, end screen, repair messages): texts and buttons floating over the blurred game (no frame
/// around them), drawn over everything (see BlurOverlay), so they are never hidden inside the cockpit. The hands are
/// drawn over the blur too, to press the buttons with a fingertip (or a controller tip), like a touch screen.
/// Fonts (Resources/Fonts): Science and Fiction for titles and buttons, Xolonium for secondary texts. Sizes and positions are in meters, in the menu's plane (x right, y up,
/// from its center), before its scale.
/// </summary>
public class OverlayPanel : MonoBehaviour
{
    public static readonly Color Accent = new Color(1f, 0.8f, 0.2f);
    public static readonly Color ButtonColor = new Color(0.08f, 0.16f, 0.28f, 0.95f);
    public static readonly Color ButtonHoverColor = new Color(0.16f, 0.3f, 0.5f, 1f);
    public static readonly Color ButtonPressedColor = new Color(1f, 0.8f, 0.2f, 1f);

    const int k_ButtonQueue = 4075; // Over the blur (Overlay+60)
    const int k_TextQueue = 4080;   // Over the buttons
    const float k_PressDepth = 0.02f; // A fingertip this close to the button's plane (or past it) presses it, in meters
    const float k_Margin = 0.025f;    // Around each button, still counts as on it, in meters (easy to hit)
    const float k_PressCooldown = 0.15f; // No second press this soon after one, in seconds
    float m_LastPress = -1f;

    class Button
    {
        public Transform Transform;
        public Vector2 Size;
        public Material Material;
        public Action OnPressed;
        public bool Down = true; // Starts pressed: a finger already there (it just pressed the previous menu's button) must leave first
        public float Margin = k_Margin; // Around it, still counts as on it (easy to hit)
        public bool Hover, Touching; // This frame
    }

    class Slider
    {
        public Transform Track;
        public float Width;
        public float Min, Max, Value;
        public Transform Fill, Knob;
        public Material FillMaterial, KnobMaterial;
        public Action<float> OnChanged;
        public bool Ready; // False until no finger touches it (a finger already there must leave first)
    }

    const float k_TrackHeight = 0.012f;
    const float k_KnobSize = 0.036f;

    readonly List<Button> m_Buttons = new List<Button>();
    readonly List<Slider> m_Sliders = new List<Slider>();
    readonly List<Material> m_Materials = new List<Material>();
    XRPokeInteractor[] m_Fingers;

    /// <summary>
    /// A menu facing the given head, at the given distance in front of it (along the flat forward direction, so it
    /// stays upright), slightly below the eyes, within arm's reach. Parent: what it moves with (null: stays in the
    /// world). Scale: of everything on it.
    /// </summary>
    public static OverlayPanel Create(string name, Vector3 head, Vector3 forward, Vector3 up, float distance, Transform parent, float scale = 1f)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localScale = Vector3.one * scale;
        var panel = go.AddComponent<OverlayPanel>();
        panel.Place(head, forward, up, distance);
        return panel;
    }

    /// <summary>Moves the menu in front of the given head (see Create).</summary>
    public void Place(Vector3 head, Vector3 forward, Vector3 up, float distance)
    {
        var flatForward = Vector3.ProjectOnPlane(forward, up);
        if (flatForward.sqrMagnitude < 1e-4f)
            flatForward = Vector3.ProjectOnPlane(Vector3.forward, up);
        flatForward.Normalize();
        var position = head + flatForward * distance - up * (distance * 0.15f);
        transform.SetPositionAndRotation(position, Quaternion.LookRotation(position - head, up));
    }

    /// <summary>A text on the panel. Font size: about the height of the lowercase letters, in millimeters.</summary>
    public TextMeshPro AddText(string text, float fontSize, Vector2 position, Vector2 size, Color color,
        TextAlignmentOptions alignment = TextAlignmentOptions.Center, FontStyles style = FontStyles.Bold)
    {
        var go = new GameObject("Text");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(position.x, position.y, -0.002f);
        go.transform.localScale = Vector3.one * 0.01f; // 1 unit = 1 cm; TextMeshPro: font size 10 = 1 cm high

        var label = go.AddComponent<TextMeshPro>();
        // Bold: titles and buttons, in Science and Fiction (bold face). Otherwise: secondary texts (explanations, stats),
        // in Xolonium, easier to read in small sizes. Bold words in a text: <b>...</b>.
        var bold = (style & FontStyles.Bold) != 0;
        var font = Resources.Load<TMP_FontAsset>(bold ? "Fonts/ScienceAndFiction-Bold SDF" : "Fonts/Xolonium-Regular SDF");
        var material = Resources.Load<Material>(bold ? "Fonts/OverlayTextBold" : "Fonts/OverlayTextSecondary");
        if (font != null && material != null)
        {
            label.font = font;
            style &= ~FontStyles.Bold;
            var instance = new Material(material) { renderQueue = k_TextQueue };
            m_Materials.Add(instance);
            label.fontSharedMaterial = instance;
        }
        label.rectTransform.sizeDelta = size * 100f;
        label.fontSize = fontSize * 2.1f;
        label.fontStyle = style;
        label.alignment = alignment;
        label.color = color;
        label.textWrappingMode = TextWrappingModes.Normal;
        label.text = text;
        return label;
    }

    /// <summary>
    /// A button: pressed when a fingertip or a controller tip pushes it. Margin: around it, still counts as on it
    /// (negative: the default, generous; small for keys close together).
    /// </summary>
    public TextMeshPro AddButton(string text, Vector2 position, Vector2 size, Action onPressed, float fontSize = 14f, float margin = -1f)
    {
        var quad = AddQuad("Button", size, position, ButtonColor, Accent, -0.001f, Mathf.Min(0.015f, Mathf.Min(size.x, size.y) * 0.3f), 0.002f, k_ButtonQueue);
        m_Buttons.Add(new Button { Transform = quad.transform, Size = size, Material = quad.sharedMaterial, OnPressed = onPressed, Margin = margin >= 0f ? margin : k_Margin });
        return AddText(text, fontSize, position, size, Color.white);
    }

    /// <summary>
    /// A button with an arrow on it (pointing right, or left), e.g. next / previous. Returns the button (hide it with
    /// SetActive: a hidden button can't be pressed).
    /// </summary>
    public GameObject AddArrowButton(Vector2 position, Vector2 size, bool right, Action onPressed)
    {
        var quad = AddQuad("Arrow Button", size, position, ButtonColor, Accent, -0.001f, Mathf.Min(0.015f, Mathf.Min(size.x, size.y) * 0.3f), 0.002f, k_ButtonQueue);
        m_Buttons.Add(new Button { Transform = quad.transform, Size = size, Material = quad.sharedMaterial, OnPressed = onPressed, Margin = k_Margin });

        // A triangle in the button's own space (it is scaled to the button's size): the panel's shader, all inside.
        var side = right ? 1f : -1f;
        var height = 0.3f * Mathf.Min(1f, size.x / size.y);           // Half its height, as a part of the button's height
        var width = height * 1.2f * size.y / size.x;                   // Half its width, as a part of the button's width
        var mesh = new Mesh { name = "Arrow" };
        mesh.vertices = new[] { new Vector3(side * width, 0f, 0f), new Vector3(-side * width, height, 0f), new Vector3(-side * width, -height, 0f) };
        mesh.uv = new[] { Vector2.one * 0.5f, Vector2.one * 0.5f, Vector2.one * 0.5f };
        mesh.triangles = new[] { 0, 1, 2 };
        mesh.RecalculateBounds();
        var arrow = new GameObject("Arrow");
        arrow.transform.SetParent(quad.transform, false);
        arrow.transform.localPosition = new Vector3(0f, 0f, -0.001f);
        arrow.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = arrow.AddComponent<MeshRenderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var material = new Material(Resources.Load<Shader>("OverlayPanel")) { renderQueue = k_TextQueue };
        material.SetColor("_Color", Color.white);
        material.SetFloat("_Border", 0f);
        material.SetVector("_Size", new Vector4(1f, 1f, 0f, 0f));
        material.SetFloat("_Corner", 0f);
        m_Materials.Add(material);
        renderer.sharedMaterial = material;
        return quad.gameObject;
    }

    /// <summary>
    /// A progress ring: a dim full circle, and over it the part done, clockwise from the top (SetRing). Returns the
    /// ring (hide it with SetActive).
    /// </summary>
    public GameObject AddRing(Vector2 position, float diameter, float thickness)
    {
        var clear = new Color(0f, 0f, 0f, 0f);
        var track = AddQuad("Ring", Vector2.one * diameter, position, clear, ButtonColor, -0.001f, diameter * 0.5f, thickness, k_ButtonQueue);
        var fill = AddQuad("Ring Fill", Vector2.one * diameter, Vector2.zero, clear, Accent, -0.0005f, diameter * 0.5f, thickness, k_ButtonQueue + 1);
        fill.transform.SetParent(track.transform, false);
        fill.transform.localPosition = new Vector3(0f, 0f, -0.0005f);
        fill.transform.localScale = Vector3.one;
        fill.sharedMaterial.SetFloat("_Arc", 0f);
        return track.gameObject;
    }

    /// <summary>How much of a ring (AddRing) is done, from 0 to 1.</summary>
    public static void SetRing(GameObject ring, float done)
    {
        var fill = ring != null && ring.transform.childCount > 0 ? ring.transform.GetChild(0).GetComponent<MeshRenderer>() : null;
        if (fill != null)
            fill.sharedMaterial.SetFloat("_Arc", Mathf.Clamp01(done));
    }

    /// <summary>
    /// A line with a knob, from Min (left) to Max (right), in whole steps: a fingertip touching the line moves the knob
    /// there (drag along it to adjust). On Changed: called with the new value.
    /// </summary>
    public void AddSlider(Vector2 position, float width, float min, float max, float value, Action<float> onChanged)
    {
        var track = AddQuad("Slider", new Vector2(width, k_TrackHeight), position, ButtonColor, ButtonColor, -0.001f, k_TrackHeight * 0.5f, 0f, k_ButtonQueue - 3);
        var fill = AddQuad("Slider Fill", new Vector2(width, k_TrackHeight), position, Accent, Accent, -0.0015f, k_TrackHeight * 0.5f, 0f, k_ButtonQueue - 2);
        var knob = AddQuad("Slider Knob", Vector2.one * k_KnobSize, position, Color.white, Accent, -0.002f, k_KnobSize * 0.5f, 0.004f, k_ButtonQueue + 1);
        var slider = new Slider
        {
            Track = track.transform, Width = width, Min = min, Max = max,
            Fill = fill.transform, Knob = knob.transform,
            FillMaterial = fill.sharedMaterial, KnobMaterial = knob.sharedMaterial, OnChanged = onChanged,
        };
        m_Sliders.Add(slider);
        SetSlider(slider, value);
    }

    /// <summary>Changes the given slider's value (by its order of creation), e.g. from a keyboard key in the editor.</summary>
    public void SetSliderValue(int index, float value)
    {
        if (index < 0 || index >= m_Sliders.Count)
            return;
        var slider = m_Sliders[index];
        var previous = slider.Value;
        SetSlider(slider, value);
        if (slider.Value != previous)
            slider.OnChanged?.Invoke(slider.Value);
    }

    void SetSlider(Slider slider, float value)
    {
        slider.Value = Mathf.Clamp(Mathf.Round(value), slider.Min, slider.Max);
        var t = Mathf.InverseLerp(slider.Min, slider.Max, slider.Value);
        var start = slider.Track.localPosition.x - slider.Width * 0.5f;
        var fillWidth = Mathf.Max(slider.Width * t, k_TrackHeight); // Never thinner than round
        slider.Fill.localScale = new Vector3(fillWidth, k_TrackHeight, 1f);
        slider.Fill.localPosition = new Vector3(start + fillWidth * 0.5f, slider.Track.localPosition.y, slider.Fill.localPosition.z);
        slider.FillMaterial.SetVector("_Size", new Vector4(fillWidth, k_TrackHeight, 0f, 0f));
        slider.Knob.localPosition = new Vector3(start + slider.Width * t, slider.Track.localPosition.y, slider.Knob.localPosition.z);
    }

    /// <summary>
    /// A screen showing videos (rounded corners, under the texts): give the player a clip and play it. Its picture's
    /// opacity: SetVideoAlpha (starts hidden). Pixels: the size of the videos' picture.
    /// </summary>
    public UnityEngine.Video.VideoPlayer AddVideo(Vector2 position, Vector2 size, Vector2Int pixels)
    {
        var texture = new RenderTexture(pixels.x, pixels.y, 0) { name = "Video" };
        texture.Create();
        var previous = RenderTexture.active;
        RenderTexture.active = texture;
        GL.Clear(false, true, Color.black); // No garbage before the first frame
        RenderTexture.active = previous;
        m_VideoTexture = texture;

        var hidden = new Color(1f, 1f, 1f, 0f);
        var quad = AddQuad("Video", size, position, hidden, hidden, -0.001f, 0.012f, 0f, k_ButtonQueue);
        quad.sharedMaterial.SetTexture("_MainTex", texture);
        m_VideoMaterial = quad.sharedMaterial;

        var player = quad.gameObject.AddComponent<UnityEngine.Video.VideoPlayer>();
        player.playOnAwake = false;
        player.isLooping = false;
        player.renderMode = UnityEngine.Video.VideoRenderMode.RenderTexture;
        player.targetTexture = texture;
        player.audioOutputMode = UnityEngine.Video.VideoAudioOutputMode.None;
        player.skipOnDrop = true;
        return player;
    }

    /// <summary>Opacity of the video screen's picture (0: hidden, 1: fully shown).</summary>
    public void SetVideoAlpha(float alpha)
    {
        if (m_VideoMaterial == null)
            return;
        var color = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));
        m_VideoMaterial.SetColor("_Color", color);
        m_VideoMaterial.SetColor("_BorderColor", color);
    }

    RenderTexture m_VideoTexture;
    Material m_VideoMaterial;

    MeshRenderer AddQuad(string name, Vector2 size, Vector2 position, Color color, Color border, float depth, float corner, float borderWidth, int queue)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(position.x, position.y, depth);
        go.transform.localScale = new Vector3(size.x, size.y, 1f);
        go.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        var material = new Material(Resources.Load<Shader>("OverlayPanel"));
        material.SetColor("_Color", color);
        material.SetColor("_BorderColor", border);
        material.SetVector("_Size", new Vector4(size.x, size.y, 0f, 0f));
        material.SetFloat("_Corner", corner);
        material.SetFloat("_Border", borderWidth);
        if (queue > 0)
            material.renderQueue = queue;
        m_Materials.Add(material);
        renderer.sharedMaterial = material;
        return renderer;
    }

    void Update()
    {
        if (m_Buttons.Count == 0 && m_Sliders.Count == 0)
            return;
        if (m_Fingers == null || Time.frameCount % 30 == 0)
            m_Fingers = FindObjectsByType<XRPokeInteractor>(FindObjectsSortMode.None); // Hands and controllers come and go
        ReadControllers();

        UpdateSliders();

        // Each fingertip (or controller tip, or controller aimed at the panel) acts on one button only: the one under it
        // (the closest, when it is between two): close keys (the name keyboard) are never pressed together.
        foreach (var button in m_Buttons)
            button.Hover = button.Touching = false;
        foreach (var finger in m_Fingers)
            if (finger != null && finger.isActiveAndEnabled)
                Poke(finger.attachTransform != null ? finger.attachTransform.position : finger.transform.position);
        foreach (var pointer in m_Pointers)
        {
            Poke(pointer.Tip);
            if (Aimed(pointer, out var aimed))
            {
                var aimedButton = ButtonAt(aimed, false);
                if (aimedButton != null)
                {
                    aimedButton.Hover = true;
                    aimedButton.Touching |= pointer.Trigger;
                }
            }
        }

        // Copy: a button may close the panel (or open another one).
        foreach (var button in m_Buttons.ToArray())
        {
            if (button.Transform == null)
                continue;
            var hover = button.Hover;
            var touching = button.Touching;

            if (touching && !button.Down)
            {
                button.Down = true;
                // A finger sliding to the next key while still pushing doesn't type it too.
                if (Time.unscaledTime - m_LastPress < k_PressCooldown)
                    continue;
                m_LastPress = Time.unscaledTime;
                button.Material.SetColor("_Color", ButtonPressedColor);
                button.OnPressed?.Invoke();
                if (this == null)
                    return;
            }
            else if (!touching)
            {
                button.Down = false;
                button.Material.SetColor("_Color", hover ? ButtonHoverColor : ButtonColor);
            }
        }
    }

    // A tip (world) near the panel: the button under it shows it, and is pressed if the tip touches it.
    void Poke(Vector3 world)
    {
        // In the panel's plane: x right, y up, z away from the player (negative: in front of the panel).
        var local = transform.InverseTransformPoint(world);
        if (local.z > 0.1f) // Far behind: not on this panel
            return;
        var button = ButtonAt(local, true);
        if (button == null)
            return;
        button.Hover |= local.z > -0.12f;
        button.Touching |= local.z > -k_PressDepth;
    }

    // The button at this point of the panel (with its margin, if asked: the closest one when in several margins).
    Button ButtonAt(Vector2 point, bool withMargin)
    {
        Button best = null;
        var bestDistance = float.MaxValue;
        foreach (var button in m_Buttons)
        {
            if (button.Transform == null || !button.Transform.gameObject.activeInHierarchy)
                continue;
            var offset = point - (Vector2)button.Transform.localPosition;
            var margin = withMargin ? button.Margin : 0f;
            var outside = new Vector2(Mathf.Max(0f, Mathf.Abs(offset.x) - button.Size.x * 0.5f), Mathf.Max(0f, Mathf.Abs(offset.y) - button.Size.y * 0.5f));
            if (outside.x >= margin || outside.y >= margin)
                continue;
            var distance = outside.sqrMagnitude > 0f ? outside.magnitude : -Mathf.Min(button.Size.x * 0.5f - Mathf.Abs(offset.x), button.Size.y * 0.5f - Mathf.Abs(offset.y));
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = button;
            }
        }
        return best;
    }

    // A fingertip touching a slider's line (anywhere along it, a bit above or below) puts the knob under it.
    void UpdateSliders()
    {
        foreach (var slider in m_Sliders)
        {
            var hover = false;
            var touching = false;
            foreach (var finger in m_Fingers)
            {
                if (finger == null || !finger.isActiveAndEnabled)
                    continue;
                var tip = finger.attachTransform != null ? finger.attachTransform.position : finger.transform.position;
                var local = transform.InverseTransformPoint(tip) - slider.Track.localPosition;
                var inside = Mathf.Abs(local.x) < slider.Width * 0.5f + k_Margin && Mathf.Abs(local.y) < k_KnobSize * 0.5f + k_Margin;
                if (!inside || local.z > 0.1f)
                    continue;
                hover |= local.z > -0.12f;
                touching |= local.z > -k_PressDepth;
                if (local.z > -k_PressDepth && slider.Ready)
                {
                    var t = Mathf.InverseLerp(-slider.Width * 0.5f, slider.Width * 0.5f, local.x);
                    SetSliderValue(m_Sliders.IndexOf(slider), Mathf.Lerp(slider.Min, slider.Max, t));
                    if (this == null)
                        return;
                }
            }
            // Controllers: their tip like a fingertip, or aimed at the line with the trigger held (drag to adjust).
            foreach (var pointer in m_Pointers)
            {
                var tip = transform.InverseTransformPoint(pointer.Tip) - slider.Track.localPosition;
                var x = 0f;
                var on = false;
                if (Mathf.Abs(tip.x) < slider.Width * 0.5f + k_Margin && Mathf.Abs(tip.y) < k_KnobSize * 0.5f + k_Margin && tip.z < 0.1f)
                {
                    hover |= tip.z > -0.12f;
                    on = tip.z > -k_PressDepth;
                    x = tip.x;
                }
                if (!on && Aimed(pointer, out var aimed))
                {
                    var onLine = aimed - (Vector2)slider.Track.localPosition;
                    if (Mathf.Abs(onLine.x) < slider.Width * 0.5f + k_Margin && Mathf.Abs(onLine.y) < k_KnobSize * 0.5f + k_Margin)
                    {
                        hover = true;
                        on = pointer.Trigger;
                        x = onLine.x;
                    }
                }
                touching |= on;
                if (on && slider.Ready)
                {
                    var t = Mathf.InverseLerp(-slider.Width * 0.5f, slider.Width * 0.5f, x);
                    SetSliderValue(m_Sliders.IndexOf(slider), Mathf.Lerp(slider.Min, slider.Max, t));
                    if (this == null)
                        return;
                }
            }
            slider.Ready |= !touching;
            slider.KnobMaterial.SetColor("_Color", hover ? ButtonPressedColor : Color.white);
        }
    }

    // ---------------------------------------------------------------- Controllers

    // A Quest controller held by the player (read from the device itself: the cockpit's rig has no interactor for them):
    // its tip pokes like a fingertip, and aimed at a button with the trigger pulled, it clicks it.
    struct Pointer
    {
        public Vector3 Tip;  // Front of the controller (world)
        public Ray Ray;      // Where it points (world)
        public bool Trigger;
    }

    readonly List<Pointer> m_Pointers = new List<Pointer>();

    void ReadControllers()
    {
        m_Pointers.Clear();
        var camera = RepairFx.ViewCamera();
        var space = camera != null ? camera.transform.parent : null; // The rig's tracking space (Camera Offset)
        if (space == null)
            return;
        for (var i = 0; i < 2; i++)
        {
            var controller = ControllerModels.Find(i == 0);
            if (controller == null || !controller.isTracked.isPressed)
                continue;
            // The aim pose (front of the controller, pointing forward) when the device has one, else its grip pose.
            var position = controller.devicePosition.ReadValue();
            var rotation = controller.deviceRotation.ReadValue();
            var aimPosition = controller.TryGetChildControl<UnityEngine.InputSystem.Controls.Vector3Control>("pointerPosition");
            var aimRotation = controller.TryGetChildControl<UnityEngine.InputSystem.Controls.QuaternionControl>("pointerRotation");
            if (aimPosition != null && aimRotation != null)
            {
                position = aimPosition.ReadValue();
                rotation = aimRotation.ReadValue();
            }
            else
                position += rotation * new Vector3(0f, 0f, 0.05f);
            var trigger = controller.TryGetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("trigger");
            var worldPosition = space.TransformPoint(position);
            m_Pointers.Add(new Pointer
            {
                Tip = worldPosition,
                Ray = new Ray(worldPosition, space.rotation * rotation * Vector3.forward),
                Trigger = trigger != null && trigger.ReadValue() > 0.6f,
            });
        }
    }

    // Where the controller points on the panel (its plane, before its scale), if it points at it, within a few meters.
    bool Aimed(Pointer pointer, out Vector2 point)
    {
        point = default;
        var plane = new Plane(transform.forward, transform.position);
        if (Vector3.Dot(pointer.Ray.direction, transform.forward) <= 0f || !plane.Raycast(pointer.Ray, out var distance) || distance > 3f)
            return false;
        point = transform.InverseTransformPoint(pointer.Ray.GetPoint(distance));
        return true;
    }

    /// <summary>Presses the given button (by its order of creation), e.g. from a keyboard key in the editor.</summary>
    public void Press(int index)
    {
        if (index >= 0 && index < m_Buttons.Count)
            m_Buttons[index].OnPressed?.Invoke();
    }

    void OnDestroy()
    {
        foreach (var material in m_Materials)
            Destroy(material);
        if (m_VideoTexture != null)
        {
            m_VideoTexture.Release();
            Destroy(m_VideoTexture);
        }
    }
}
