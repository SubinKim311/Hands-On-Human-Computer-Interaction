using System.Collections;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Task: a bit of the asteroid got stuck in the hull. The player grabs it and yanks it out with a sharp pull back
/// (away from the hull): it resists and shakes while pulled, then pops out and tumbles away into space. A slow, long
/// pull works too (for those who don't manage the jerk). Everything but the rock's models is built here.
/// </summary>
public class ShardTask : RepairTask
{
    [Tooltip("Rock models (one is picked at random), from the asteroids.")]
    [SerializeField] Mesh[] m_RockMeshes;
    [SerializeField] Material m_RockMaterial;
    [Tooltip("Size of the rock, in meters.")]
    [SerializeField] float m_Size = 0.2f;
    [Tooltip("A pull back of at least this distance (meters)...")]
    [SerializeField] float m_YankDistance = 0.08f;
    [Tooltip("...at this speed or faster (m/s) pulls it out.")]
    [SerializeField] float m_YankSpeed = 0.7f;
    [Tooltip("A slow pull this long (meters) pulls it out too.")]
    [SerializeField] float m_LongPull = 0.3f;
    [SerializeField] string m_Hint = "Grab the rock, yank it out";
    [Tooltip("Under the hint, smaller: how to do it.")]
    [SerializeField] string m_HintDetail = "Hold the grip button (or pinch) on the rock, pull it back quickly";

    Transform m_Rock;
    Vector3 m_RockRest;          // Its place, stuck in the hull (station space)
    Quaternion m_RockRestRotation;
    XRSimpleInteractable m_Interactable;
    Vector3 m_HandStart;         // Where the hand grabbed it (world)
    float m_LastPull;
    float m_PullSpeed;           // Smoothed, along the hull's normal, m/s
    float m_NextTension;
    RepairHalo m_Halo;
    RepairHint m_HintLabel;
    AudioSource m_Audio;

    // Built in Awake: the Repair Manager checks the station's size and colliders right after spawning it.
    void Awake()
    {
        // The rock, half sunk in the hull (nothing drawn around it: just the ship), at a random angle.
        var mesh = m_RockMeshes != null && m_RockMeshes.Length > 0 ? m_RockMeshes[Random.Range(0, m_RockMeshes.Length)] : Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
        var material = m_RockMaterial != null ? m_RockMaterial : RepairFx.LitMaterial(new Color(0.35f, 0.3f, 0.27f));
        var rock = RepairFx.Part("Rock", transform, mesh, material, Vector3.zero);
        m_Rock = rock.transform;
        var scale = m_Size / Mathf.Max(1e-4f, mesh.bounds.size.magnitude / Mathf.Sqrt(3f));
        m_Rock.localScale = Vector3.one * scale;
        m_RockRestRotation = Random.rotation;
        m_RockRest = new Vector3(0f, m_Size * 0.12f, 0f) - m_RockRestRotation * mesh.bounds.center * scale;
        m_Rock.SetLocalPositionAndRotation(m_RockRest, m_RockRestRotation);

        // Grabbed anywhere on it (a ball a bit bigger than the rock, easy to take).
        var grab = new GameObject("Grab");
        grab.transform.SetParent(m_Rock, false);
        grab.transform.localPosition = mesh.bounds.center;
        grab.AddComponent<SphereCollider>().radius = mesh.bounds.extents.magnitude * 0.75f;
        m_Interactable = rock.AddComponent<XRSimpleInteractable>(); // Finds the ball (its child)
        m_Interactable.selectEntered.AddListener(args =>
        {
            m_HandStart = HandPosition();
            m_LastPull = 0f;
            m_PullSpeed = 0f;
        });
        m_Interactable.selectExited.AddListener(args =>
        {
            if (!isCompleted)
                m_Rock.SetLocalPositionAndRotation(m_RockRest, m_RockRestRotation); // Let go: back in its place
        });

        m_Halo = RepairHalo.Create(transform, new Vector3(0f, m_Size * 0.4f, 0f), 0.6f);
        m_Audio = RepairFx.Sound(gameObject);
    }

    void Start()
    {
        m_HintLabel = RepairHint.Show(transform, nameof(ShardTask), m_Hint, m_HintDetail, new Vector3(0f, m_Size + 0.25f, 0f));
    }

    Vector3 HandPosition()
    {
        var interactor = m_Interactable.interactorsSelecting.Count > 0 ? m_Interactable.interactorsSelecting[0] : null;
        return interactor != null ? interactor.GetAttachTransform(m_Interactable).position : m_Rock.position;
    }

    void Update()
    {
        if (isCompleted || !m_Interactable.isSelected || Time.deltaTime <= 0f)
            return;

        // How far the hand pulled away from the hull since it grabbed the rock, and how fast.
        var pull = Mathf.Max(0f, Vector3.Dot(HandPosition() - m_HandStart, transform.up));
        m_PullSpeed = Mathf.Lerp(m_PullSpeed, (pull - m_LastPull) / Time.deltaTime, 0.5f);
        m_LastPull = pull;

        // It resists: it only comes out a little, and shakes more the harder it is pulled.
        var tension = Mathf.Clamp01(pull / m_LongPull);
        var shake = Random.insideUnitSphere * (0.004f * tension);
        m_Rock.localPosition = m_RockRest + Vector3.up * (Mathf.Min(pull, 0.1f) * 0.25f) + shake;
        m_Rock.localRotation = Quaternion.Euler(Random.insideUnitSphere * (4f * tension)) * m_RockRestRotation;
        if (Time.time >= m_NextTension && tension > 0.05f)
        {
            m_NextTension = Time.time + 0.06f;
            RepairFx.Vibrate(m_Interactable.interactorsSelecting[0], Mathf.Lerp(0.1f, 0.5f, tension), 0.05f);
        }

        if ((pull >= m_YankDistance && m_PullSpeed >= m_YankSpeed) || pull >= m_LongPull)
            StartCoroutine(PopOut(Mathf.Max(m_PullSpeed, 1.2f)));
    }

    // Out: it flies away from the hull, tumbling, and disappears in the distance.
    IEnumerator PopOut(float speed)
    {
        var hand = m_Interactable.interactorsSelecting[0];
        Complete();
        RepairFx.Vibrate(hand, 1f, 0.2f);
        m_Audio.PlayOneShot(Tones.Click, 1f);
        m_Audio.PlayOneShot(Tones.Chime, 0.6f);
        m_Halo.Hide();
        if (m_HintLabel != null)
            m_HintLabel.Done();
        if (m_Interactable.interactionManager != null)
            m_Interactable.interactionManager.CancelInteractableSelection((IXRSelectInteractable)m_Interactable);
        m_Interactable.enabled = false;

        var velocity = (transform.up + Random.insideUnitSphere * 0.3f).normalized * speed;
        var spin = Random.onUnitSphere * 360f;
        var startScale = m_Rock.localScale;
        const float life = 2.5f;
        for (var time = 0f; time < life; time += Time.deltaTime)
        {
            m_Rock.position += velocity * Time.deltaTime;
            m_Rock.Rotate(spin * Time.deltaTime, Space.World);
            m_Rock.localScale = startScale * Mathf.Clamp01((life - time) / 0.6f); // Shrinks away at the end
            yield return null;
        }
        Destroy(m_Rock.gameObject);
    }
}
