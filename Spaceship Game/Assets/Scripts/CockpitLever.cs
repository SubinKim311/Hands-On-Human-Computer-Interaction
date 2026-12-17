using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;

/// <summary>
/// A cockpit lever that can be grabbed in VR. Its handles tilt to follow the hand:
/// forward/backward, and also left/right if Can Move Sideways is enabled (joystick).
/// Forward goes from -1 (pulled toward the pilot) to +1 (pushed forward).
/// Side goes from -1 (left) to +1 (right).
/// </summary>
public class CockpitLever : XRBaseInteractable
{
    [SerializeField] List<Transform> m_Handles = new List<Transform>();
    [SerializeField] float m_MaxAngle = 25f;
    [Tooltip("Can also tilt left/right (joystick).")]
    [SerializeField] bool m_CanMoveSideways;
    [Tooltip("Springs back to the center when released (joystick).")]
    [SerializeField] bool m_ReturnToCenter = true;
    [Range(-1f, 1f)]
    [SerializeField] float m_StartValue;

    public float Forward => m_Tilt.y / m_MaxAngle;
    public float Side => m_Tilt.x / m_MaxAngle;
    public IReadOnlyList<Transform> Handles => m_Handles;

    Vector2 m_Tilt;       // x = left/right angle, y = forward/backward angle, in degrees
    Vector2 m_GrabOffset; // Difference between the lever and the hand when grabbed, so the lever doesn't jump
    readonly List<Quaternion> m_RestRotations = new List<Quaternion>();

    protected override void Awake()
    {
        // Give each handle a collider so the hand can grab it (must be done before base.Awake()).
        foreach (var handle in m_Handles)
        {
            var bounds = handle.GetComponent<MeshFilter>().sharedMesh.bounds;
            var box = handle.gameObject.AddComponent<BoxCollider>();
            box.center = bounds.center;
            box.size = bounds.size;

            m_RestRotations.Add(handle.localRotation);
        }

        base.Awake();
        m_Tilt = new Vector2(0f, m_StartValue * m_MaxAngle);
    }

    /// <summary>Puts the lever back to its start position (if a hand holds it, the hand takes over again).</summary>
    public void ResetToStart()
    {
        m_Tilt = new Vector2(0f, m_StartValue * m_MaxAngle);
        if (isSelected)
            m_GrabOffset = m_Tilt - GetHandTilt();
    }

    // Only hands close to a handle can highlight or grab the lever (this also disables grabbing with the far ray).
    public override bool IsHoverableBy(IXRHoverInteractor interactor) =>
        base.IsHoverableBy(interactor) && IsClose(interactor);

    // Once grabbed, the lever stays grabbed even if the hand moves away.
    public override bool IsSelectableBy(IXRSelectInteractor interactor) =>
        base.IsSelectableBy(interactor) && (interactorsSelecting.Contains(interactor) || IsClose(interactor));

    // True if a handle is inside the hand's near (touch) sphere, the same one XRI uses to grab objects by hand.
    bool IsClose(IXRInteractor interactor)
    {
        if (interactor is not NearFarInteractor nearFar || nearFar.nearInteractionCaster is not SphereInteractionCaster sphere)
            return true;

        var hand = sphere.effectiveCastOrigin.position;
        foreach (var handleCollider in colliders)
        {
            if (Vector3.Distance(hand, handleCollider.ClosestPoint(hand)) <= sphere.castRadius)
                return true;
        }
        return false;
    }

    protected override void OnSelectEntered(SelectEnterEventArgs args)
    {
        base.OnSelectEntered(args);
        m_GrabOffset = m_Tilt - GetHandTilt();
    }

    public override void ProcessInteractable(XRInteractionUpdateOrder.UpdatePhase updatePhase)
    {
        base.ProcessInteractable(updatePhase);
        if (updatePhase != XRInteractionUpdateOrder.UpdatePhase.Dynamic)
            return;

        if (isSelected)
        {
            var tilt = GetHandTilt() + m_GrabOffset;
            m_Tilt.x = m_CanMoveSideways ? Mathf.Clamp(tilt.x, -m_MaxAngle, m_MaxAngle) : 0f;
            m_Tilt.y = Mathf.Clamp(tilt.y, -m_MaxAngle, m_MaxAngle);
        }
        else if (m_ReturnToCenter)
        {
            m_Tilt = Vector2.MoveTowards(m_Tilt, Vector2.zero, 180f * Time.deltaTime);
        }

        // Tilt every handle toward the current direction.
        var direction = new Vector3(Mathf.Tan(m_Tilt.x * Mathf.Deg2Rad), 1f, Mathf.Tan(m_Tilt.y * Mathf.Deg2Rad));
        var rotation = Quaternion.FromToRotation(Vector3.up, direction);
        for (var i = 0; i < m_Handles.Count; i++)
            m_Handles[i].localRotation = rotation * m_RestRotations[i];
    }

    /// <summary>Left/right and forward/backward angles of the hand around the lever pivot, in degrees.</summary>
    Vector2 GetHandTilt()
    {
        var hand = interactorsSelecting[0].GetAttachTransform(this).position;
        var local = transform.InverseTransformDirection(hand - m_Handles[0].position);
        return new Vector2(Mathf.Atan2(local.x, local.y), Mathf.Atan2(local.z, local.y)) * Mathf.Rad2Deg;
    }
}
