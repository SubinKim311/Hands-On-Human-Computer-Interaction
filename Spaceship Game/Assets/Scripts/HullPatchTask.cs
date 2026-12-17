using System.Collections;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Task: a piece of the hull was torn off by the impact. It floats next to the hole it left: the player grabs it and
/// puts it back. It snaps in place, and its outline glows while it welds back.
/// The piece is really cut out of the ship's model where the station is (see HullCut): same look as the hull there,
/// with some thickness; the hull gets a real hole, showing a compartment with cables under it (or nothing under glass:
/// the cockpit is seen through). The hull is whole again when the station goes away. Everything is built here.
/// </summary>
public class HullPatchTask : RepairTask
{
    [Tooltip("Size of the piece (and of the hole), its radius in meters.")]
    [SerializeField] float m_Radius = 0.15f;
    [SerializeField] float m_Thickness = 0.015f;
    [Tooltip("Where the piece floats at the start, from the hole (station space, y = away from the hull), in meters.")]
    [SerializeField] Vector3 m_FloatOffset = new Vector3(0.38f, 0.14f, 0f);
    [Tooltip("The outline glows this long while the piece welds back, in seconds.")]
    [SerializeField] float m_WeldTime = 1.8f;
    [SerializeField] string m_Hint = "Put the hull piece back";
    [Tooltip("Under the hint, smaller: how to do it.")]
    [SerializeField] string m_HintDetail = "Hold the grip button (or pinch) on the piece, bring it into the hole";

    Vector3[] m_Outline;
    Transform m_Piece;
    XRGrabInteractable m_Grab;
    XRSocketInteractor m_Socket;
    Material m_EdgeMaterial;
    RepairHalo m_Halo;
    RepairHint m_HintLabel;
    AudioSource m_Audio;
    Vector3 m_SpinAxis;
    IXRSelectInteractor m_LastHolder;
    HullCut m_Cut;
    Mesh m_Seam; // Along the piece's outline, on its surface: glows while it welds back

    // Built in Awake: the Repair Manager checks the station's size and colliders right after spawning it.
    void Awake()
    {
        m_Outline = RepairFx.JaggedOutline(11, m_Radius, 0.3f);
        var ship = transform.parent;

        // The piece is cut out of the ship's real surface here: a real hole in the hull, and a piece that looks
        // exactly like the hull it came from (same paint, same texture, same curve).
        if (ship != null)
            m_Cut = HullCut.Cut(ship, transform, m_Outline, 0.12f, t => RepairFx.IsInside(t, ship) || t.GetComponentInParent<RepairTask>() != null);
        var piece = m_Cut != null && m_Cut.Piece != null ? BuildFromCut() : BuildPlain();
        m_EdgeMaterial ??= RepairFx.GlowMaterial(Color.clear);

        // The socket: the piece snaps in the hole, in the right place and turn (the hole's shape).
        var socketGo = new GameObject("Socket");
        socketGo.transform.SetParent(transform, false);
        socketGo.transform.localPosition = new Vector3(0f, 0.001f, 0f);
        var trigger = socketGo.AddComponent<SphereCollider>();
        trigger.isTrigger = true;
        trigger.radius = m_Radius * 1.1f;
        m_Socket = socketGo.AddComponent<XRSocketInteractor>();
        m_Socket.selectEntered.AddListener(OnPlaced);

        // The piece, floating next to the hole, tilted.
        m_Piece = piece.transform;
        m_Piece.localPosition = m_FloatOffset;
        m_Piece.localRotation = Quaternion.Euler(Random.Range(8f, 18f), Random.Range(0f, 360f), Random.Range(-10f, 10f));
        var box = piece.AddComponent<BoxCollider>();
        var bounds = new Bounds(Vector3.zero, Vector3.zero);
        foreach (var filter in piece.GetComponentsInChildren<MeshFilter>())
            bounds.Encapsulate(filter.sharedMesh.bounds);
        box.center = bounds.center;
        box.size = Vector3.Max(bounds.size, new Vector3(0f, 0.04f, 0f)); // A bit thick: easy to grab
        var body = piece.AddComponent<Rigidbody>();
        body.isKinematic = true; // Stays where it is released (no drifting away in space)
        body.useGravity = false;
        m_Grab = piece.AddComponent<XRGrabInteractable>();
        m_Grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
        m_Grab.throwOnDetach = false;
        m_Grab.useDynamicAttach = true; // Held where the hand took it
        m_Grab.selectExited.AddListener(args => m_LastHolder = args.interactorObject);
        m_SpinAxis = Random.onUnitSphere;

        m_Halo = RepairHalo.Create(transform, new Vector3(m_FloatOffset.x * 0.5f, 0.1f, 0f), 0.95f);
        m_Audio = RepairFx.Sound(gameObject);
    }

    // The piece and the hole, from the cut: the piece gets its thickness (torn metal edges, or glass), the hole the
    // hull's inside (walls, cables) - or nothing for glass (the cockpit is seen through it).
    GameObject BuildFromCut()
    {
        var ring = RepairFx.Subdivide(m_Outline, 3);
        var top = new float[ring.Length];
        for (var i = 0; i < ring.Length; i++)
            top[i] = m_Cut.HeightAt(ring[i] * 0.995f);
        var center = m_Cut.HeightAt(Vector2.zero);
        var thickness = m_Cut.Glass ? 0.012f : m_Thickness;
        var below = new float[ring.Length];
        for (var i = 0; i < ring.Length; i++)
            below[i] = top[i] - thickness;

        var piece = new GameObject("Hull Piece");
        piece.transform.SetParent(transform, false);
        var surface = RepairFx.Part("Surface", piece.transform, m_Cut.Piece, null, Vector3.zero);
        surface.GetComponent<MeshRenderer>().sharedMaterials = m_Cut.Materials;
        var edgeMaterial = m_Cut.Glass ? m_Cut.Materials[0] : RepairFx.LitMaterial(new Color(0.32f, 0.32f, 0.34f), 0.35f, 0.8f);
        RepairFx.Part("Torn Edge", piece.transform, RepairFx.Combine(RepairFx.Walls(ring, top, below, true), RepairFx.Fan(ring, below, center - thickness, false)),
            edgeMaterial, Vector3.zero);

        m_Seam = RepairFx.BandOn(ring, top, 0.012f, 0.002f);
        if (m_Cut.Glass)
            return piece;

        // Under the hull: a small dark compartment with cables running across it, and the torn edge still glowing hot.
        const float depth = 0.1f;
        var low = float.MaxValue;
        var wallTop = new float[ring.Length];
        var wallBottom = new float[ring.Length];
        for (var i = 0; i < ring.Length; i++)
        {
            wallTop[i] = top[i] + 0.002f;
            low = Mathf.Min(low, top[i]);
        }
        for (var i = 0; i < ring.Length; i++)
            wallBottom[i] = low - depth;
        var inside = RepairFx.LitMaterial(new Color(0.09f, 0.09f, 0.1f), 0.3f, 0.6f);
        RepairFx.Part("Hole Walls", transform, RepairFx.Combine(RepairFx.Walls(ring, wallTop, wallBottom, false), RepairFx.Fan(ring, wallBottom, low - depth, true)),
            inside, Vector3.zero);

        var colors = new[] { new Color(0.75f, 0.1f, 0.08f), new Color(0.9f, 0.65f, 0.1f), new Color(0.05f, 0.05f, 0.05f), new Color(0.1f, 0.3f, 0.75f) };
        var cables = Random.Range(3, 5);
        for (var c = 0; c < cables; c++)
        {
            // From one wall to the other side, sagging a bit toward the opening.
            var from = ring[Random.Range(0, ring.Length)] * 1.1f;
            var to = -from.normalized * from.magnitude + Random.insideUnitCircle * 0.04f;
            var height = low - depth * Random.Range(0.45f, 0.8f);
            var path = new Vector3[12];
            for (var p = 0; p < path.Length; p++)
            {
                var t = p / (path.Length - 1f);
                var flat = Vector2.Lerp(from, to, t) + Vector2.Perpendicular(to - from).normalized * (Mathf.Sin(t * Mathf.PI) * 0.03f * (c % 2 == 0 ? 1f : -1f));
                path[p] = new Vector3(flat.x, height + Mathf.Sin(t * Mathf.PI) * depth * 0.25f, flat.y);
            }
            RepairFx.Part("Cable", transform, RepairFx.Tube(path, Random.Range(0.005f, 0.009f)), RepairFx.LitMaterial(colors[c % colors.Length], 0.5f), Vector3.zero);
        }

        m_EdgeMaterial = RepairFx.GlowMaterial(new Color(RepairFx.HotMetal.r, RepairFx.HotMetal.g, RepairFx.HotMetal.b, 0.55f));
        RepairFx.Part("Hot Edge", transform, RepairFx.BandOn(ring, top, 0.008f, 0.001f), m_EdgeMaterial, Vector3.zero);
        return piece;
    }

    // No hull to cut (a part of the ship without a readable model): a plain piece and a dark hole.
    GameObject BuildPlain()
    {
        var hull = RepairFx.HullMaterial(transform.parent, transform.position);
        if (hull == null)
            hull = RepairFx.LitMaterial(new Color(0.6f, 0.6f, 0.62f), 0.4f, 0.6f);
        RepairFx.Part("Hole", transform, RepairFx.Flat(m_Outline, 1.03f, 0.003f), RepairFx.LitMaterial(new Color(0.02f, 0.02f, 0.025f), 0.1f), Vector3.zero);
        m_EdgeMaterial = RepairFx.GlowMaterial(new Color(RepairFx.HotMetal.r, RepairFx.HotMetal.g, RepairFx.HotMetal.b, 0.55f));
        RepairFx.Part("Hot Edge", transform, RepairFx.Band(m_Outline, 1.03f, 0.008f, 0.004f), m_EdgeMaterial, Vector3.zero);
        m_Seam = RepairFx.Band(m_Outline, 1f, 0.012f, m_Thickness + 0.001f);
        return RepairFx.Part("Hull Piece", transform, RepairFx.Slab(m_Outline, m_Thickness), hull, Vector3.zero);
    }

    // The ship's hull is whole again once the repair is over (this station removed).
    void OnDestroy() => m_Cut?.Restore();

    void Start()
    {
        m_HintLabel = RepairHint.Show(transform, nameof(HullPatchTask), m_Hint, m_HintDetail, new Vector3(m_FloatOffset.x * 0.5f, 0.38f, 0f));
    }

    void Update()
    {
        // Floating piece: turns slowly on itself (it was blown off), until it is taken.
        if (!isCompleted && m_Grab != null && !m_Grab.isSelected && m_Piece.parent == transform)
            m_Piece.Rotate(m_SpinAxis, 12f * Time.deltaTime, Space.Self);
    }

    void OnPlaced(SelectEnterEventArgs args)
    {
        if (args.interactableObject.transform != m_Piece || isCompleted)
            return;
        RepairFx.Vibrate(m_LastHolder, 0.6f, 0.15f); // The hand that just put it there feels it click in
        StartCoroutine(Weld());
    }

    // In place: it stays there for good, and its outline glows white-hot, then cools down.
    IEnumerator Weld()
    {
        Complete();
        m_Audio.PlayOneShot(Tones.Chime, 0.6f);
        m_Halo.Hide();
        if (m_HintLabel != null)
            m_HintLabel.Done();
        yield return null; // Let the socket finish placing it

        Destroy(m_Grab);
        Destroy(m_Socket.gameObject);
        yield return null;
        Destroy(m_Piece.GetComponent<Rigidbody>());
        m_Piece.SetParent(transform, false);
        m_Piece.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

        var seam = RepairFx.GlowMaterial(Color.clear);
        RepairFx.Part("Weld Seam", transform, m_Seam, seam, Vector3.zero);
        for (var time = 0f; time < m_WeldTime; time += Time.deltaTime)
        {
            var t = time / m_WeldTime;
            // White-hot first, then orange, cooling down (with a little flicker, like a weld).
            var color = Color.Lerp(new Color(1f, 0.95f, 0.8f), RepairFx.HotMetal, Mathf.Clamp01(t * 1.6f));
            color.a = (1f - t * t) * (0.85f + 0.15f * Mathf.Sin(time * 40f));
            seam.SetColor("_Color", color);
            var edge = m_EdgeMaterial.GetColor("_Color");
            edge.a = Mathf.Max(0f, 0.55f * (1f - t * 3f));
            m_EdgeMaterial.SetColor("_Color", edge);
            yield return null;
        }
        seam.SetColor("_Color", Color.clear);
    }
}
