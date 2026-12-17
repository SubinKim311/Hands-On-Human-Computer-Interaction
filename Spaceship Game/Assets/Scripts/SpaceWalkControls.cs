using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Samples.StarterAssets;

/// <summary>
/// Controls of the space walk (RepairingVR), set on its XR rig. Made to be played seated, without moving the head:
/// - Moving, like a jetpack, where the head faces (flattened: the rig stays upright):
///   left stick forward/back = move forward/back, left stick left/right = slide sideways (as in most VR games);
///   right stick left/right = turn, right stick forward/back = go up/down.
///   No teleport; the rig's own movement and turning are switched off.
/// - Controllers: their models are shown where they lie (last place the headset saw them, even far away), so the
///   player can go and pick them up; from the first button, touch or stick move, the model is replaced by a virtual
///   hand holding the controller. Tracked hands (no controllers) are shown as before.
/// - Passthrough (on Quest): until both controllers are picked up, the real controllers are seen through a soft window
///   cut in the game's image around each of them; the rest stays in space.
/// Grabbing the repair tasks (valve, lever, fuse) is unchanged: the rig's interactors are not touched.
/// </summary>
public class SpaceWalkControls : MonoBehaviour
{
    [Tooltip("XR rig of the space walk.")]
    [SerializeField] GameObject m_Rig;
    [Tooltip("Speed forward/back and sideways, in meters per second.")]
    [SerializeField] float m_MoveSpeed = 2f;
    [Tooltip("Speed up/down, in meters per second.")]
    [SerializeField] float m_ClimbSpeed = 1.5f;
    [Tooltip("Turning speed, in degrees per second.")]
    [SerializeField] float m_TurnSpeed = 60f;
    [Tooltip("Time to reach the stick's speed, or to stop, in seconds (a little inertia, gentler on the stomach).")]
    [SerializeField] float m_Smoothing = 0.25f;
    [Tooltip("The player's size for collisions (a sphere around the head), in meters: they can't go through the ship, " +
             "the asteroids or the coins, they slide along them.")]
    [SerializeField] float m_BodyRadius = 0.25f;

    [Header("Hands")]
    [Tooltip("Left hand model (its bones named L_Wrist, L_IndexProximal...).")]
    [SerializeField] GameObject m_LeftHandModel;
    [Tooltip("Right hand model (its bones named R_Wrist, R_IndexProximal...).")]
    [SerializeField] GameObject m_RightHandModel;
    [Tooltip("Materials of the hands (same as the tracked hands).")]
    [SerializeField] Material[] m_HandMaterials;
    [Tooltip("Wrist position, relative to the left controller (the right one is mirrored), in meters.")]
    [SerializeField] Vector3 m_WristOffset = new Vector3(-0.02f, -0.04f, -0.13f);
    [Tooltip("Wrist rotation, relative to the left controller (the right one is mirrored), in degrees.")]
    [SerializeField] Vector3 m_WristRotation = new Vector3(15f, 0f, 70f);
    [Tooltip("How much each finger joint bends around the controller's grip, in degrees.")]
    [SerializeField] float m_FingerCurl = 55f;
    [Tooltip("How much each thumb joint bends (the thumb rests on top of the controller), in degrees.")]
    [SerializeField] float m_ThumbCurl = 20f;
    [Tooltip("Shown in front of the player while a controller hasn't been picked up and the game doesn't know where " +
             "it is (never held since the game started).")]
    [SerializeField] string m_PickUpHint = "Pick up your controllers";
    [Tooltip("Color of that message.")]
    [SerializeField] Color m_HintColor = new Color(1f, 0.8f, 0.2f);

    static readonly string[] k_Fingers = { "Index", "Middle", "Ring", "Little" };
    static readonly string[] k_FingerJoints = { "Proximal", "Intermediate", "Distal" };

    InputAction m_LeftStick;
    InputAction m_RightStick;
    Transform m_Head;
    Vector3 m_Velocity;  // Rig-relative: x sideways, y up, z forward (m/s)
    float m_TurnRate;    // Degrees per second

    // Awake: before the rig is switched on by the Repair Mission (its Start).
    void Awake()
    {
        if (m_Rig == null)
            return;
        SetUpMoving();
        SetUpHands();
        SetUpPassthrough();
        SetUpPickUpHint();
    }

    TMPro.TextMeshProUGUI m_PickUpLabel;

    // The message follows the head: a bit below the eyes, half a meter away.
    void SetUpPickUpHint()
    {
        if (m_Head == null)
            return;
        var canvas = new GameObject("Pick Up Hint", typeof(RectTransform), typeof(Canvas));
        canvas.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(300f, 40f); // Millimeters
        canvas.transform.SetParent(m_Head, false);
        canvas.transform.SetLocalPositionAndRotation(new Vector3(0f, -0.1f, 0.5f), Quaternion.identity);
        canvas.transform.localScale = Vector3.one * 0.001f;
        m_PickUpLabel = CockpitDisplay.AddHint(canvas.transform, 22f, new Vector2(300f, 40f), Vector2.zero);
        m_PickUpLabel.text = m_PickUpHint;
        m_PickUpLabel.color = m_HintColor;
        m_PickUpLabel.alpha = 0f;
        m_PickUpLabel.gameObject.SetActive(false);
    }

    void OnEnable()
    {
        m_LeftStick = Stick("<XRController>{LeftHand}/primary2DAxis");
        m_RightStick = Stick("<XRController>{RightHand}/primary2DAxis");
    }

    void OnDisable()
    {
        m_LeftStick.Dispose();
        m_RightStick.Dispose();
    }

    static InputAction Stick(string binding)
    {
        var action = new InputAction(binding, InputActionType.Value, binding, processors: "stickDeadzone");
        action.Enable();
        return action;
    }

    void SetUpMoving()
    {
        m_Head = m_Rig.GetComponentInChildren<Camera>(true).transform;

        // The rig's own stick movement, turning and teleport are replaced by this script's jetpack.
        // (Smooth motion on: the sticks no longer aim the teleport ray.)
        foreach (var controller in m_Rig.GetComponentsInChildren<ControllerInputActionManager>(true))
            controller.smoothMotionEnabled = true;
        foreach (var provider in m_Rig.GetComponentsInChildren<LocomotionProvider>(true))
            provider.enabled = false;
    }

    void Update()
    {
        if (m_Rig == null || !m_Rig.activeInHierarchy)
        {
            m_Velocity = Vector3.zero;
            m_TurnRate = 0f;
            m_HasSafeHead = false; // Placed anew when the rig comes back
            return;
        }

        UpdateHands();
        var rig = m_Rig.transform;
        KeepHeadOutside(rig);

        var left = m_LeftStick.ReadValue<Vector2>();
        var right = m_RightStick.ReadValue<Vector2>();
        // Like most VR games: left stick walks (forward/back, sideways), right stick turns (and goes up/down).
        var targetVelocity = new Vector3(left.x * m_MoveSpeed, right.y * m_ClimbSpeed, left.y * m_MoveSpeed);
        var targetTurn = right.x * m_TurnSpeed;

        // A little inertia: speeds up and slows down smoothly.
        var blend = m_Smoothing > 0f ? 1f - Mathf.Exp(-Time.deltaTime * 3f / m_Smoothing) : 1f;
        m_Velocity = Vector3.Lerp(m_Velocity, targetVelocity, blend);
        m_TurnRate = Mathf.Lerp(m_TurnRate, targetTurn, blend);

        // Forward/back and sideways: where the head looks (flattened, the rig staying upright), so the left stick always
        // goes where the player faces, even turned around in the real room. Up/down: along the rig's up.
        rig.position += BlockedMove((Heading(rig) * new Vector3(m_Velocity.x, 0f, m_Velocity.z) + rig.up * m_Velocity.y) * Time.deltaTime);
        if (m_Head != null)
        {
            rig.RotateAround(m_Head.position, rig.up, m_TurnRate * Time.deltaTime); // Turns around the head, not the rig's floor point
            m_SafeHead = m_Head.position;
            m_HasSafeHead = true;
        }
    }

    // The way the head faces, flat in the rig's horizontal plane (looking straight up or down: the head's top or chin
    // gives the way instead).
    Quaternion Heading(Transform rig)
    {
        if (m_Head == null)
            return rig.rotation;
        var forward = Vector3.ProjectOnPlane(m_Head.forward, rig.up);
        if (forward.sqrMagnitude < 0.01f)
            forward = Vector3.ProjectOnPlane(Vector3.Dot(m_Head.forward, rig.up) > 0f ? -m_Head.up : m_Head.up, rig.up);
        return forward.sqrMagnitude < 1e-6f ? rig.rotation : Quaternion.LookRotation(forward, rig.up);
    }

    Vector3 m_SafeHead;  // Where the head was at the end of the last frame: never inside an obstacle
    bool m_HasSafeHead;
    const float k_LeanRadius = 0.1f;

    // The real head moves too (the player leans): it can't go into the ship, an asteroid or a coin either. When it
    // would, the whole player is pushed back by the same amount (the head slides along what it touched).
    void KeepHeadOutside(Transform rig)
    {
        if (m_Head == null)
            return;
        var head = m_Head.position;
        if (m_HasSafeHead)
            rig.position += m_SafeHead + BlockedMove(m_SafeHead, head - m_SafeHead, k_LeanRadius) - head;
    }

    readonly RaycastHit[] m_Hits = new RaycastHit[16];

    /// <summary>
    /// The part of the move the player can do: a sphere around the head is swept along it and stops at the ship, an
    /// asteroid or a coin, then slides along it with the rest of the move (a few times, for corners).
    /// </summary>
    Vector3 BlockedMove(Vector3 move) => m_Head == null ? move : BlockedMove(m_Head.position, move, m_BodyRadius);

    Vector3 BlockedMove(Vector3 start, Vector3 move, float radius)
    {
        if (move.sqrMagnitude < 1e-8f)
            return move;

        const float skin = 0.01f; // Stays this far from what it touches
        var position = start;

        // Head already a bit inside the sphere's room (the player leaned toward something): a smaller sphere, which
        // fits where the head is, so the head can't go further in (a sweep that starts inside an obstacle doesn't see it).
        while (radius > k_MinBodyRadius && Touches(start, radius))
            radius *= 0.5f;
        if (Touches(start, radius))
            radius = 0f; // Even a tiny sphere touches (thin parts, like the canopy glass): a ray, which still sees what is ahead

        for (var i = 0; i < 3 && move.sqrMagnitude > 1e-8f; i++)
        {
            var distance = move.magnitude;
            var direction = move / distance;
            if (!NearestObstacle(position, radius, direction, distance + skin, out var hit))
            {
                position += move;
                break;
            }

            // Up to the obstacle, then slide along it with what is left of the move.
            var allowed = Mathf.Max(0f, hit.distance - skin);
            position += direction * allowed;
            move = Vector3.ProjectOnPlane(direction * (distance - allowed), hit.normal);
        }
        return position - start;
    }

    const float k_MinBodyRadius = 0.02f;
    readonly Collider[] m_Overlaps = new Collider[16];

    bool Touches(Vector3 center, float radius)
    {
        var count = Physics.OverlapSphereNonAlloc(center, radius, m_Overlaps, ~0, QueryTriggerInteraction.Collide);
        for (var i = 0; i < count; i++)
            if (IsObstacle(m_Overlaps[i]))
                return true;
        return false;
    }

    bool NearestObstacle(Vector3 from, float radius, Vector3 direction, float distance, out RaycastHit nearest)
    {
        nearest = default;
        var found = false;
        var count = radius > 0f
            ? Physics.SphereCastNonAlloc(from, radius, direction, m_Hits, distance, ~0, QueryTriggerInteraction.Collide)
            : Physics.RaycastNonAlloc(from, direction, m_Hits, distance, ~0, QueryTriggerInteraction.Collide);
        for (var i = 0; i < count; i++)
        {
            var hit = m_Hits[i];
            if (hit.distance <= 0f || !IsObstacle(hit.collider)) // 0: already touching at the start, let it get away
                continue;
            if (!found || hit.distance < nearest.distance)
            {
                nearest = hit;
                found = true;
            }
        }
        return found;
    }

    // The ship's surface (not the repair stations on it, which the hands must reach), asteroids and coins.
    static bool IsObstacle(Collider c)
    {
        if (c.GetComponentInParent<Asteroid>() != null || c.GetComponentInParent<Coin>() != null)
            return true;
        if (c.isTrigger || c.GetComponentInParent<SpaceshipController>() == null)
            return false;
        return c.GetComponentInParent<RepairPoint>() == null && c.GetComponentInParent<RepairTask>() == null &&
               c.GetComponentInParent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable>() == null;
    }

    // One per controller: its model shown where it lies until it's picked up, then the virtual hand holding it.
    class Side
    {
        public bool Left;
        public GameObject Marker;  // Copy of the controller model, placed at the controller's last known pose
        public Transform TrackingSpace;
        public GameObject Hand;    // Virtual hand, child of the rig's controller
        public GameObject Hole;    // Passthrough window around the real controller
        public bool PickedUp;
    }

    readonly System.Collections.Generic.List<Side> m_Sides = new System.Collections.Generic.List<Side>();

    void SetUpHands()
    {
        // The rig's controller models are hidden; a copy of each is made first, to show where the controller lies.
        var markers = new System.Collections.Generic.Dictionary<Transform, GameObject>();
        foreach (var t in m_Rig.GetComponentsInChildren<Transform>(true))
            if (t.name.Contains("Controller Visual"))
                markers[t] = null;
        ControllerModels.Hide(m_Rig.transform);

        foreach (var t in m_Rig.GetComponentsInChildren<Transform>(true))
        {
            var left = t.name == "Left Controller";
            if (!left && t.name != "Right Controller")
                continue;

            var side = new Side { Left = left, TrackingSpace = t.parent };
            foreach (var visual in markers.Keys)
                if (visual.IsChildOf(t))
                    side.Marker = MakeMarker(visual, t.parent, left);

            var model = left ? m_LeftHandModel : m_RightHandModel;
            if (model != null)
            {
                side.Hand = AddHand(model, t, left ? "L_" : "R_", left ? 1f : -1f);
                side.Hand.SetActive(false);
            }
            m_Sides.Add(side);
        }
    }

    static GameObject MakeMarker(Transform visual, Transform trackingSpace, bool left)
    {
        var marker = Instantiate(visual.gameObject, trackingSpace, false);
        marker.name = left ? "Left Controller (to pick up)" : "Right Controller (to pick up)";
        foreach (var t in marker.GetComponentsInChildren<Transform>(true))
            if (t != marker.transform && ControllerModels.IsVisual(t))
                Destroy(t.gameObject); // Button labels
        marker.SetActive(false);
        return marker;
    }

    // Controllers not picked up yet: shown where they lie. Picked up: the virtual hand instead.
    // With passthrough (on Quest), the real controller is seen through a window in the game's image;
    // otherwise (editor), a copy of its model.
    void UpdateHands()
    {
        // Passthrough until both controllers are picked up.
        SetPassthrough(m_Sides.Exists(side => !side.PickedUp));

        var lost = false; // A controller to pick up, but never seen: nothing to show where it is
        foreach (var side in m_Sides)
        {
            if (!side.PickedUp && IsUsed(ControllerModels.Find(side.Left)))
                side.PickedUp = true;

            var lies = false;
            if (!side.PickedUp && !ControllerModels.TryGetLastPose(side.Left, out _))
                lost = true;
            if (!side.PickedUp && ControllerModels.TryGetLastPose(side.Left, out var pose))
            {
                lies = true;
                if (side.Marker != null)
                    side.Marker.transform.SetLocalPositionAndRotation(pose.position, pose.rotation);
                if (side.Hole != null)
                    side.Hole.transform.SetLocalPositionAndRotation(pose.position + pose.rotation * k_HoleCenter, pose.rotation);
            }
            SetActive(side.Marker, lies && !m_PassthroughOn);
            SetActive(side.Hole, lies && m_PassthroughOn);
            SetActive(side.Hand, side.PickedUp);
        }
        SetActive(m_Opaque, m_PassthroughOn);

        if (m_PickUpLabel != null)
        {
            m_PickUpLabel.alpha = Mathf.MoveTowards(m_PickUpLabel.alpha, lost ? 1f : 0f, Time.deltaTime * 1.5f);
            m_PickUpLabel.gameObject.SetActive(m_PickUpLabel.alpha > 0f || lost);
        }
    }

    static void SetActive(GameObject go, bool active)
    {
        if (go != null && go.activeSelf != active)
            go.SetActive(active);
    }

    // Passthrough (Meta Quest): the headset's cameras show the real room wherever the game's image is transparent.
    // Here only through a soft window around each real controller (the hole); the rest of the image stays as it is.
    static readonly Vector3 k_HoleCenter = new Vector3(0f, -0.03f, -0.05f); // Controller body, from its aim pose
    static readonly Vector3 k_HoleSize = new Vector3(0.18f, 0.22f, 0.28f);  // A bit bigger than the controller
    ARCameraManager m_CameraManager;
    GameObject m_Opaque; // Makes the whole image opaque, before the holes are cut
    bool m_PassthroughOn;

    void SetUpPassthrough()
    {
        var camera = m_Rig.GetComponentInChildren<Camera>(true);
        if (camera == null)
            return;

        // AR session (this scene's own: it stops when the repair ends) and the camera's passthrough, off for now.
        var session = new GameObject("AR Session (passthrough)");
        session.transform.SetParent(transform, false);
        session.AddComponent<ARSession>();
        m_CameraManager = camera.gameObject.AddComponent<ARCameraManager>();
        m_CameraManager.enabled = false;

        // Whole view, just in front of the eyes (like the screen fade).
        m_Opaque = MeshObject("Passthrough Opaque", "Quad.fbx", "PassthroughOpaque", camera.transform);
        m_Opaque.transform.localPosition = new Vector3(0f, 0f, camera.nearClipPlane * 1.5f);
        m_Opaque.transform.localScale = Vector3.one * (camera.nearClipPlane * 40f);

        foreach (var side in m_Sides)
        {
            side.Hole = MeshObject(side.Left ? "Left Controller Window" : "Right Controller Window", "Sphere.fbx", "PassthroughHole", side.TrackingSpace);
            side.Hole.transform.localScale = k_HoleSize;
        }
    }

    static GameObject MeshObject(string name, string mesh, string shader, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>(mesh);
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = new Material(Resources.Load<Shader>(shader));
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        go.SetActive(false);
        return go;
    }

    void SetPassthrough(bool on)
    {
        if (m_CameraManager == null || on == m_PassthroughOn)
            return;
        m_CameraManager.enabled = on;
        if (on && m_CameraManager.subsystem == null)
        {
            // No passthrough here (editor, or a headset without it): the copies of the controller models are shown.
            m_CameraManager.enabled = false;
            Destroy(m_CameraManager);
            m_CameraManager = null;
            return;
        }
        m_PassthroughOn = on;
    }

    // True if a button or sensor of the controller is pressed or touched, or its stick is pushed.
    static bool IsUsed(UnityEngine.InputSystem.XR.XRController controller)
    {
        if (controller == null)
            return false;
        foreach (var control in controller.allControls)
        {
            if (control.synthetic || control.name == "isTracked")
                continue;
            if (control is UnityEngine.InputSystem.Controls.ButtonControl button && button.isPressed)
                return true;
            if (control is UnityEngine.InputSystem.Controls.StickControl stick && stick.ReadValue().magnitude > 0.5f)
                return true;
        }
        return false;
    }

    /// <summary>A hand closed around the controller: wrist at the offset from the controller, fingers bent.</summary>
    GameObject AddHand(GameObject model, Transform controller, string prefix, float side)
    {
        var hand = Instantiate(model, controller, false);
        hand.name = prefix == "L_" ? "Left Virtual Hand" : "Right Virtual Hand";
        foreach (var skin in hand.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (m_HandMaterials != null && m_HandMaterials.Length > 0)
                skin.sharedMaterials = m_HandMaterials;
            skin.updateWhenOffscreen = true; // Bent fingers go out of the mesh's original bounds
        }

        // Fingers: bones point to the fingertip (forward), the back of the hand is up: bending is around their X axis.
        foreach (var finger in k_Fingers)
        foreach (var joint in k_FingerJoints)
            Bend(hand.transform, prefix + finger + joint, m_FingerCurl);
        Bend(hand.transform, prefix + "ThumbProximal", m_ThumbCurl);
        Bend(hand.transform, prefix + "ThumbDistal", m_ThumbCurl);

        // Place the model so that its wrist is at the offset from the controller (mirrored for the right hand).
        var wrist = Find(hand.transform, prefix + "Wrist");
        if (wrist == null)
            return hand;
        var offset = new Vector3(m_WristOffset.x * side, m_WristOffset.y, m_WristOffset.z);
        var rotation = Quaternion.Euler(m_WristRotation.x, m_WristRotation.y * side, m_WristRotation.z * side);
        var wristInHand = Quaternion.Inverse(hand.transform.rotation) * wrist.rotation;
        var wristPositionInHand = hand.transform.InverseTransformPoint(wrist.position);
        hand.transform.localRotation = rotation * Quaternion.Inverse(wristInHand);
        hand.transform.localPosition = offset - hand.transform.localRotation * Vector3.Scale(wristPositionInHand, hand.transform.localScale);
        return hand;
    }

    static void Bend(Transform hand, string bone, float degrees)
    {
        var t = Find(hand, bone);
        if (t != null)
            t.localRotation *= Quaternion.Euler(degrees, 0f, 0f);
    }

    static Transform Find(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name)
                return t;
        return null;
    }
}
