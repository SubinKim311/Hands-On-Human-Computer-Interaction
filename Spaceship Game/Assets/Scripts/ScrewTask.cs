using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Task: a big screw came loose, it sticks out of the hull. The player grabs its head and twists the wrist to the right
/// (clockwise), like with a screwdriver: it turns and goes down into the hull, with a click and a small vibration
/// every bit of turn. Twisting back does nothing (let go, turn the hand back, grab again: like a ratchet).
/// Everything but the head's model is built here.
/// </summary>
public class ScrewTask : RepairTask
{
    [Tooltip("Model of the screw's head (its material below).")]
    [SerializeField] GameObject m_HeadModel;
    [SerializeField] Material m_HeadMaterial;
    [Tooltip("Turn of the model so its head faces up (away from the hull).")]
    [SerializeField] Vector3 m_HeadRotation;
    [Tooltip("Width of the head, in meters (big enough to be seen and grabbed).")]
    [SerializeField] float m_HeadDiameter = 0.1f;
    [Tooltip("How far the screw sticks out of the hull at the start, in meters.")]
    [SerializeField] float m_Rise = 0.06f;
    [Tooltip("Turns to screw it all the way in.")]
    [SerializeField] float m_Turns = 2f;
    [SerializeField] string m_Hint = "Grab the screw, twist right";
    [Tooltip("Under the hint, smaller: how to do it.")]
    [SerializeField] string m_HintDetail = "Hold the grip button (or pinch) on its head, turn your wrist to the right";

    Transform m_Screw;          // Turns and goes down
    XRSimpleInteractable m_Interactable;
    Quaternion m_LastHand;
    float m_Turned;             // Degrees screwed in so far
    float m_NextClick;
    RepairHalo m_Halo;
    RepairHint m_HintLabel;
    AudioSource m_Audio;

    const float k_ClickEvery = 30f; // Degrees

    // Built in Awake: the Repair Manager checks the station's size and colliders right after spawning it.
    void Awake()
    {
        var metal = m_HeadMaterial != null ? m_HeadMaterial : RepairFx.LitMaterial(new Color(0.7f, 0.72f, 0.75f), 0.6f, 1f);
        var shaftRadius = m_HeadDiameter * 0.22f;

        // The hole it goes into: a dark ring on the hull.
        RepairFx.Part("Screw Hole", transform, RepairFx.Flat(RepairFx.JaggedOutline(16, shaftRadius * 1.9f, 0.05f), 1f, 0.002f),
            RepairFx.LitMaterial(new Color(0.03f, 0.03f, 0.035f), 0.2f), Vector3.zero);

        m_Screw = new GameObject("Screw").transform;
        m_Screw.SetParent(transform, false);
        m_Screw.localPosition = new Vector3(0f, m_Rise, 0f);

        // The thread, from under the head down into the hull (the part out of the hull gets shorter as it goes in).
        RepairFx.Part("Thread", m_Screw, RepairFx.Thread(shaftRadius, m_Rise + 0.03f, shaftRadius * 0.9f), metal, Vector3.zero);

        // The head, fitted to its size, sitting on top of the thread.
        if (m_HeadModel != null)
        {
            var head = Instantiate(m_HeadModel, m_Screw);
            head.name = "Head";
            head.transform.localRotation = Quaternion.Euler(m_HeadRotation) * head.transform.localRotation;
            foreach (var r in head.GetComponentsInChildren<Renderer>())
                r.sharedMaterial = metal;
            head.transform.localPosition = Vector3.zero;
            head.transform.localScale = Vector3.one;
            var bounds = LocalBounds(head);
            var scale = m_HeadDiameter / Mathf.Max(1e-4f, Mathf.Max(bounds.size.x, bounds.size.z));
            head.transform.localScale = Vector3.one * scale;
            head.transform.localPosition = new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z) * scale;
        }

        // Grabbed by its head (a generous ball around it, easy to take).
        var grab = new GameObject("Grab");
        grab.transform.SetParent(m_Screw, false);
        grab.transform.localPosition = new Vector3(0f, m_HeadDiameter * 0.15f, 0f);
        grab.AddComponent<SphereCollider>().radius = m_HeadDiameter * 0.8f;
        m_Interactable = m_Screw.gameObject.AddComponent<XRSimpleInteractable>(); // Finds the ball (its child)
        m_Interactable.selectEntered.AddListener(args => m_LastHand = HandRotation());

        m_Halo = RepairHalo.Create(transform, new Vector3(0f, m_Rise, 0f), 0.6f);
        m_Audio = RepairFx.Sound(gameObject);
    }

    void Start()
    {
        m_HintLabel = RepairHint.Show(transform, nameof(ScrewTask), m_Hint, m_HintDetail, new Vector3(0f, m_Rise + 0.25f, 0f));
    }

    // Size of the model in the screw's space.
    Bounds LocalBounds(GameObject model)
    {
        var bounds = new Bounds();
        var first = true;
        foreach (var filter in model.GetComponentsInChildren<MeshFilter>())
        {
            var mesh = filter.sharedMesh;
            if (mesh == null)
                continue;
            var toScrew = m_Screw.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            foreach (var corner in Corners(mesh.bounds))
            {
                var p = toScrew.MultiplyPoint3x4(corner);
                if (first) { bounds = new Bounds(p, Vector3.zero); first = false; }
                else bounds.Encapsulate(p);
            }
        }
        return bounds;
    }

    static System.Collections.Generic.IEnumerable<Vector3> Corners(Bounds b)
    {
        for (var i = 0; i < 8; i++)
            yield return new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
    }

    Quaternion HandRotation()
    {
        var interactor = m_Interactable.interactorsSelecting.Count > 0 ? m_Interactable.interactorsSelecting[0] : null;
        return interactor != null ? interactor.GetAttachTransform(m_Interactable).rotation : Quaternion.identity;
    }

    void Update()
    {
        if (isCompleted || !m_Interactable.isSelected)
            return;

        // How much the hand turned around the screw's axis since the last frame (twist only, not the swing).
        var hand = HandRotation();
        var delta = hand * Quaternion.Inverse(m_LastHand);
        m_LastHand = hand;
        if (delta.w < 0f)
            delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
        var axis = transform.up;
        var twist = 2f * Mathf.Atan2(Vector3.Dot(new Vector3(delta.x, delta.y, delta.z), axis), delta.w) * Mathf.Rad2Deg;
        if (twist <= 0f) // Clockwise (seen from above) only
            return;

        m_Turned = Mathf.Min(m_Turned + twist, m_Turns * 360f);
        var progress = m_Turned / (m_Turns * 360f);
        m_Screw.localPosition = new Vector3(0f, m_Rise * (1f - progress), 0f);
        m_Screw.localRotation = Quaternion.Euler(0f, m_Turned, 0f);

        // Feel it go in: a click and a small vibration every bit of turn, harder near the end (it tightens).
        if (m_Turned >= m_NextClick)
        {
            m_NextClick += k_ClickEvery;
            m_Audio.pitch = Mathf.Lerp(0.8f, 1.3f, progress);
            m_Audio.PlayOneShot(Tones.Tick, 0.7f);
            RepairFx.Vibrate(m_Interactable.interactorsSelecting[0], Mathf.Lerp(0.25f, 0.6f, progress), 0.03f);
        }

        if (progress >= 1f)
            Done();
    }

    // Screwed in: tight, nothing more to do.
    void Done()
    {
        var hand = m_Interactable.interactorsSelecting.Count > 0 ? m_Interactable.interactorsSelecting[0] : null;
        Complete();
        RepairFx.Vibrate(hand, 0.8f, 0.15f);
        m_Audio.pitch = 1f;
        m_Audio.PlayOneShot(Tones.Chime, 0.6f);
        m_Halo.Hide();
        if (m_HintLabel != null)
            m_HintLabel.Done();
        if (m_Interactable.interactionManager != null)
            m_Interactable.interactionManager.CancelInteractableSelection((IXRSelectInteractable)m_Interactable);
        m_Interactable.enabled = false;
    }
}
