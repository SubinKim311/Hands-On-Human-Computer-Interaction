using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;

/// <summary>
/// Flies the spaceship with the cockpit levers. The ship only does what the joystick says (no automatic leveling):
/// - joystick left/right: the ship turns left/right;
/// - joystick pulled toward the pilot: the nose goes up; pushed forward: the nose goes down (loops allowed);
/// - throttle pulled back: more thrust, the ship speeds up; pushed forward: less thrust, it slows down.
/// The ship steers fully only when it flies fast enough: engines off, it barely turns.
/// Put it on the ship root. The XR rig is attached to the ship at startup so the player travels with it;
/// the pilot stays seated (stick locomotion disabled) and their head can't leave the cockpit.
/// If a hull is set, asteroids are solid: the ship slides along them and can never get stuck inside.
/// Speed over time: the longer the ship flies without breaking down, the faster the same throttle goes (up to a max);
/// a breakdown brings it back to the start.
/// Game feel: each coin gives a burst of speed (coins in a row add up), hitting an asteroid kills the momentum,
/// and the controllers vibrate on both events.
/// </summary>
public class SpaceshipController : MonoBehaviour
{
    [Header("Cockpit")]
    [SerializeField] CockpitLever m_Joystick;
    [SerializeField] CockpitLever m_Throttle;
    [Tooltip("Root of the XR rig, attached to the ship at startup. Its stick locomotion (move, turn, teleport, gravity) is disabled.")]
    [SerializeField] Transform m_XROrigin;
    [Tooltip("Inside of the cockpit: the pilot's head can't leave this volume (it is gently pushed back in). Optional.")]
    [SerializeField] Renderer m_CockpitInterior;
    [Tooltip("Distance kept between the head and the cockpit walls, in meters.")]
    [SerializeField] float m_HeadMargin = 0.15f;
    [Tooltip("Height of the pilot's eyes above the rig's seat position, in meters. At startup the rig is raised or lowered " +
             "so the player's head is at this height, whatever their chair or the headset's floor setting.")]
    [SerializeField] float m_SeatedEyeHeight = 1.2f;

    [Header("Flight")]
    [Tooltip("Speed at full throttle, in m/s.")]
    [SerializeField] float m_MaxSpeed = 150f;
    [Tooltip("Acceleration and deceleration, in m/s².")]
    [SerializeField] float m_Acceleration = 30f;
    [Tooltip("Turn rate (left/right) with the joystick fully tilted, in degrees per second.")]
    [SerializeField] float m_TurnSpeed = 55f;
    [Tooltip("Nose up/down rate with the joystick fully tilted, in degrees per second.")]
    [SerializeField] float m_PitchSpeed = 45f;
    [Tooltip("How quickly the ship follows the joystick (higher = snappier, lower = heavier).")]
    [SerializeField] float m_Responsiveness = 4f;
    [Tooltip("Steering power with the engines off, compared to full power (0 = no steering, 1 = same as full power).")]
    [Range(0f, 1f)]
    [SerializeField] float m_MinAgility = 0.15f;
    [Tooltip("Speed from which the ship steers at full power, compared to the max speed.")]
    [Range(0.05f, 1f)]
    [SerializeField] float m_FullAgilitySpeed = 0.5f;
    [Tooltip("Joystick dead zone (0 to 1).")]
    [SerializeField] float m_JoystickDeadZone = 0.05f;

    [Header("Speed over time")]
    [Tooltip("The throttle's range grows while flying, up to this many times its start (e.g. 4: full throttle goes from " +
             "Max Speed up to 4 x Max Speed). A breakdown brings it back to the start.")]
    [SerializeField] float m_MaxSpeedMultiplier = 4f;
    [Tooltip("Flying time to reach that maximum (engines on, ship not broken), in seconds.")]
    [SerializeField] float m_SpeedGrowthTime = 120f;

    [Header("Collisions")]
    [Tooltip("Trigger box around the ship: collects coins and touches asteroids. Optional.")]
    [SerializeField] BoxCollider m_Hull;

    [Header("Game feel")]
    [Tooltip("Extra speed given by each coin, in m/s. Coins collected in a row add up.")]
    [SerializeField] float m_BoostPerCoin = 20f;
    [Tooltip("Maximum extra speed from coins, in m/s.")]
    [SerializeField] float m_MaxBoost = 60f;
    [Tooltip("How fast the extra speed fades, in m/s per second.")]
    [SerializeField] float m_BoostDecay = 8f;
    [Tooltip("Part of the speed lost when hitting an asteroid (0 = nothing, 1 = full stop).")]
    [Range(0f, 1f)]
    [SerializeField] float m_ImpactSpeedLoss = 0.7f;

    [Header("Damage")]
    [Tooltip("Ship health. At 0, the engines stop until the pilot repairs the ship. Optional.")]
    [SerializeField] ShipHealth m_Health;
    [Tooltip("Damage of a head-on hit at full throttle speed, in % of health (100 = destroyed in one hit). Faster (coin boost) hurts at least as much.")]
    [SerializeField] float m_FullSpeedDamage = 150f;
    [Tooltip("How damage grows with speed: 1 = proportional, 2 = like real impact energy (half speed = quarter damage).")]
    [SerializeField] float m_DamageCurve = 1.5f;
    [Tooltip("Part of the damage taken when the asteroid hits the side of the ship (sliding along it) instead of the nose.")]
    [Range(0f, 1f)]
    [SerializeField] float m_SideDamage = 0.4f;
    [Tooltip("Smallest damage of any hit, in % of health.")]
    [SerializeField] float m_MinImpactDamage = 3f;
    [Tooltip("Below this speed (compared to the max speed), hitting an asteroid does no damage: the ship is only pushed away.")]
    [Range(0f, 0.5f)]
    [SerializeField] float m_NoDamageSpeed = 0.1f;

    /// <summary>Current speed of the ship given by the throttle, in m/s (without the coin boost).</summary>
    public float CurrentSpeed { get; private set; }

    /// <summary>Engine power asked by the throttle, from 0 to 1 (0 when the ship is broken).</summary>
    public float Thrust { get; private set; }

    /// <summary>How much the throttle's range has grown while flying: 1 at the start and after a breakdown (see Speed over time).</summary>
    public float SpeedMultiplier { get; private set; } = 1f;

    /// <summary>Coin boost, from 0 (none) to 1 (maximum).</summary>
    public float BoostRatio => m_MaxBoost > 0f ? m_Boost / m_MaxBoost : 0f;

    public bool IsBroken => m_Health != null && m_Health.IsBroken;

    /// <summary>Actual flying speed, coin boost included, in m/s.</summary>
    public float Speed => CurrentSpeed + m_Boost;

    /// <summary>Trigger box around the ship (may be null).</summary>
    public BoxCollider Hull => m_Hull;

    /// <summary>The XR rig of the pilot seated in the cockpit.</summary>
    public Transform CockpitRig => m_XROrigin;

    /// <summary>True once the player has been placed in the seat (height, facing), after the headset started tracking.</summary>
    public bool Calibrated => m_HeightCalibrated;

    /// <summary>
    /// Where the pilot's eyes are meant to be when seated (in the world), whatever the real head does: menus are placed
    /// from here, so they are always in front of the seat, never somewhere random in the cockpit.
    /// </summary>
    public Vector3 SeatedHead => transform.TransformPoint(new Vector3(m_SeatOrigin.x, m_SeatHeight + m_SeatedEyeHeight, m_SeatOrigin.z));

    /// <summary>
    /// While parked (pilot outside, repairing, or a menu open), the ship doesn't move or turn at all, and its levers
    /// can't be grabbed (a hand holding one lets go).
    /// </summary>
    public bool Parked
    {
        get => m_Parked;
        set
        {
            m_Parked = value;
            // A disabled lever drops the hand holding it and ignores hands until enabled again.
            if (m_Throttle != null)
                m_Throttle.enabled = !value;
            if (m_Joystick != null)
                m_Joystick.enabled = !value;
        }
    }
    bool m_Parked;

    /// <summary>Where the last asteroid touched the ship, in the ship's space (null if never hit).</summary>
    public Vector3? LastHitPoint { get; private set; }

    /// <summary>Called every frame the ship's body touches an asteroid (whatever the speed or the damage).</summary>
    public event System.Action<Asteroid> TouchingAsteroid;

    /// <summary>Puts the levers back to their start position: engine at 0% (throttle forward), joystick centered.</summary>
    public void ResetControls()
    {
        m_Throttle.ResetToStart();
        m_Joystick.ResetToStart();
    }

    // A frame that took long (headset hiccup, loading) must not turn or move the ship in one jump:
    // the ship moves at most one 30 fps step per frame (the game just slows down a bit during a hiccup).
    const float k_MaxStepTime = 1f / 30f;
    static float DeltaTime => Mathf.Min(Time.deltaTime, k_MaxStepTime);

    readonly Collider[] m_Overlaps = new Collider[32]; // Reused every frame: no memory garbage, no hiccups

    BoxCollider m_Body; // Solid part of the ship, a bit smaller than the hull
    float m_Boost;
    int m_LastCoinCount;
    bool m_WasTouchingAsteroid;
    HapticImpulsePlayer[] m_Haptics;
    Transform m_Head;
    Bounds m_HeadArea;     // In the ship's local space
    Vector3 m_SeatPosition; // Rig position in the ship when the game starts (the pilot seat), raised by the calibration
    float m_SeatHeight;     // Rig height in the ship before the calibration
    Vector3 m_SeatOrigin;   // Rig position in the ship when the game starts: the pilot's head goes right above it
    bool m_HeightCalibrated;
    float m_TrackingTime;   // How long the headset has been giving a real head position
    float m_TurnRate;       // Current turn rate, in degrees per second (positive = right)
    float m_PitchRate;      // Current nose rate, in degrees per second (positive = nose down)

    void Start()
    {

        if (m_XROrigin != null)
        {
            m_XROrigin.SetParent(transform, true);
            m_SeatPosition = m_XROrigin.localPosition;
            m_SeatHeight = m_SeatPosition.y;
            m_SeatOrigin = m_SeatPosition;
            m_Haptics = m_XROrigin.GetComponentsInChildren<HapticImpulsePlayer>(true);
            m_Head = m_XROrigin.GetComponentInChildren<Camera>(true).transform;

            // The pilot stays seated: no stick movement, no turning, no teleport, no gravity (which made them fall).
            foreach (var provider in m_XROrigin.GetComponentsInChildren<LocomotionProvider>(true))
                provider.enabled = false;

            // No controller models in the cockpit (immersion): the pilot only sees their hands.
            ControllerModels.Hide(m_XROrigin);
        }

        // Volume the head may move in: the cockpit interior, minus a margin from its walls.
        if (m_CockpitInterior != null)
        {
            var local = m_CockpitInterior.localBounds;
            m_HeadArea = new Bounds(transform.InverseTransformPoint(m_CockpitInterior.transform.TransformPoint(local.center)), Vector3.zero);
            for (var i = 0; i < 8; i++)
            {
                var corner = local.center + Vector3.Scale(local.extents, new Vector3(i & 1, (i >> 1) & 1, (i >> 2) & 1) * 2f - Vector3.one);
                m_HeadArea.Encapsulate(transform.InverseTransformPoint(m_CockpitInterior.transform.TransformPoint(corner)));
            }
            m_HeadArea.Expand(-2f * m_HeadMargin);
        }

        // Slightly smaller than the hull, so the hull touches an asteroid (and counts the hit) before the ship is pushed back.
        if (m_Hull != null)
        {
            m_Body = m_Hull.gameObject.AddComponent<BoxCollider>();
            m_Body.isTrigger = true;
            m_Body.center = m_Hull.center;
            m_Body.size = m_Hull.size * 0.8f;
        }

        if (m_Health != null)
        {
            m_Health.Broken += () => { Vibrate(1f, 0.6f); SpeedMultiplier = 1f; };
            m_Health.Repaired += () => Vibrate(0.5f, 0.15f);
        }
    }

    void Update()
    {
        // Parked (the pilot is outside, repairing): the ship stays exactly where it is.
        if (Parked)
        {
            CurrentSpeed = 0f;
            m_Boost = 0f;
            Thrust = 0f;
            m_TurnRate = m_PitchRate = 0f;
            KeepAsteroidsAway();
            return;
        }

        // Throttle: +1 (forward) = 0% thrust, -1 (back) = 100% thrust. A broken ship has no thrust: it slows down to a stop.
        var broken = IsBroken;
        var thrust = broken ? 0f : (1f - m_Throttle.Forward) * 0.5f;
        Thrust = thrust;
        if (broken)
            m_Boost = 0f;
        // The longer the ship flies without breaking down, the faster the same throttle goes (the acceleration too).
        if (thrust > 0f && m_SpeedGrowthTime > 0f)
            SpeedMultiplier = Mathf.Min(SpeedMultiplier + (m_MaxSpeedMultiplier - 1f) / m_SpeedGrowthTime * DeltaTime, Mathf.Max(1f, m_MaxSpeedMultiplier));
        CurrentSpeed = Mathf.MoveTowards(CurrentSpeed, thrust * m_MaxSpeed * SpeedMultiplier, m_Acceleration * SpeedMultiplier * DeltaTime);

        Steer();

        // Each coin collected gives a burst of extra speed, which fades over time.
        if (ScoreManager.Coins > m_LastCoinCount)
        {
            m_Boost = Mathf.Min(m_Boost + m_BoostPerCoin, m_MaxBoost);
            Vibrate(0.4f, 0.1f);
        }
        m_LastCoinCount = ScoreManager.Coins;
        m_Boost = Mathf.MoveTowards(m_Boost, 0f, m_BoostDecay * DeltaTime);

        transform.position += transform.forward * ((CurrentSpeed + m_Boost) * DeltaTime);

        // Hitting an asteroid damages the ship (more when fast and head-on) and breaks the momentum:
        // the ship loses most of its speed and its boost.
        var touchingAsteroid = PushOutOfAsteroids(out var push, out var contact);
        if (touchingAsteroid && !m_WasTouchingAsteroid)
        {
            // Speed: 1 at full throttle (more with the coin boost). Almost still (just restarted, an asteroid spinning
            // against the ship...): no damage, the ship is only pushed away.
            var speed = (CurrentSpeed + m_Boost) / m_MaxSpeed;
            if (m_Health != null && speed >= m_NoDamageSpeed)
            {
                LastHitPoint = transform.InverseTransformPoint(contact);
                // Angle: 1 when hitting with the nose, 0 with the side.
                var headOn = push.sqrMagnitude > 0f ? Mathf.Clamp01(Vector3.Dot(transform.forward, -push.normalized)) : 1f;
                var damage = m_FullSpeedDamage * Mathf.Pow(speed, m_DamageCurve) * Mathf.Lerp(m_SideDamage, 1f, headOn);
                m_Health.TakeDamage(Mathf.Max(damage, m_MinImpactDamage));
            }

            CurrentSpeed *= 1f - m_ImpactSpeedLoss;
            m_Boost = 0f;
            Vibrate(1f, 0.3f);
        }
        m_WasTouchingAsteroid = touchingAsteroid;
    }

    /// <summary>
    /// Instinctive steering, loops allowed. The joystick sets turn and climb rates (with a soft curve for fine control);
    /// the ship eases toward them, so it feels heavy but never jerky. Turning and climbing are relative to the ship,
    /// as seen from the cockpit, so the nose can go all the way around (loops). Nothing else turns the ship:
    /// released, the joystick leaves the ship flying straight, in whatever orientation it is.
    /// </summary>
    void Steer()
    {
        var side = ApplyDeadZoneAndCurve(m_Joystick.Side);
        var forward = ApplyDeadZoneAndCurve(m_Joystick.Forward);

        // Steering needs speed: engines off, the ship barely turns; from Full Agility Speed it turns fully.
        var agility = Mathf.Lerp(m_MinAgility, 1f, Mathf.Clamp01(Speed / (m_MaxSpeed * m_FullAgilitySpeed)));

        // Ease toward the wanted rates (smooth start and stop of each turn).
        var ease = 1f - Mathf.Exp(-m_Responsiveness * DeltaTime);
        m_TurnRate = Mathf.Lerp(m_TurnRate, side * m_TurnSpeed * agility, ease);
        m_PitchRate = Mathf.Lerp(m_PitchRate, forward * m_PitchSpeed * agility, ease);

        transform.Rotate(Vector3.right, m_PitchRate * DeltaTime, Space.Self); // Positive = nose down
        transform.Rotate(Vector3.up, m_TurnRate * DeltaTime, Space.Self);     // Positive = right
    }

    /// <summary>Joystick value without the dead zone, with a soft curve: small moves are gentle, full tilt is full power.</summary>
    float ApplyDeadZoneAndCurve(float value)
    {
        var magnitude = Mathf.InverseLerp(m_JoystickDeadZone, 1f, Mathf.Abs(value));
        return Mathf.Sign(value) * Mathf.Pow(magnitude, 1.6f);
    }

    /// <summary>
    /// If the pilot leans or stands up out of the cockpit, the rig is shifted by just what is needed
    /// so the head stops at the cockpit walls and canopy, like against a real wall.
    /// The shift is always measured from the rig's original seat position, so it is never kept:
    /// as soon as the pilot is back inside, they are exactly at their seat again.
    /// </summary>
    void LateUpdate()
    {
        if (m_Head == null)
            return;

        CalibrateHeight();
        if (m_CockpitInterior == null)
        {
            m_XROrigin.localPosition = m_SeatPosition;
            return;
        }

        // Where the head would be if the rig were at its seat position (in the ship's space).
        var shift = m_XROrigin.localPosition - m_SeatPosition;
        var headAtSeat = transform.InverseTransformPoint(m_Head.position) - shift;

        // Shift needed to keep it inside the cockpit (zero when it already is).
        m_XROrigin.localPosition = m_SeatPosition + (m_HeadArea.ClosestPoint(headAtSeat) - headAtSeat);
    }

    void OnEnable()
    {
        // Recentering the headset (long press on the Meta button) also redoes the calibration (height, seat, facing).
        var subsystems = new List<XRInputSubsystem>();
        SubsystemManager.GetSubsystems(subsystems);
        foreach (var subsystem in subsystems)
            subsystem.trackingOriginUpdated += OnRecentered;
    }

    void OnDisable()
    {
        var subsystems = new List<XRInputSubsystem>();
        SubsystemManager.GetSubsystems(subsystems);
        foreach (var subsystem in subsystems)
            subsystem.trackingOriginUpdated -= OnRecentered;
    }

    void OnRecentered(XRInputSubsystem subsystem)
    {
        m_HeightCalibrated = false;
        m_TrackingTime = 0f;
    }

    /// <summary>
    /// Shortly after the headset starts tracking, and after each recenter: puts the player in the pilot seat, whatever
    /// their real place in the room. The rig is turned so the player faces the front of the ship (where they look at
    /// that moment), shifted so their head is right above the seat, and raised or lowered so their eyes are at
    /// Seated Eye Height, however high their real head is above the headset's floor (low chair, couch, floor not set...).
    /// </summary>
    void CalibrateHeight()
    {
        if (m_HeightCalibrated)
            return;

        // Head height above the rig's floor, as tracked by the headset (about 0 until the tracking starts).
        var headHeight = m_XROrigin.InverseTransformPoint(m_Head.position).y;
        m_TrackingTime = headHeight > 0.2f ? m_TrackingTime + Time.unscaledDeltaTime : 0f;
        if (m_TrackingTime < 0.5f) // Let the tracking settle
            return;

        // Facing: the head's flat direction (in the rig's space) is turned to the ship's front.
        var head = m_XROrigin.InverseTransformPoint(m_Head.position);
        var look = Vector3.ProjectOnPlane(m_XROrigin.InverseTransformDirection(m_Head.forward), Vector3.up);
        if (look.sqrMagnitude > 1e-4f)
            m_XROrigin.localRotation = Quaternion.Euler(0f, -Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg, 0f);

        // Seat: the head right above the seat origin, eyes at Seated Eye Height.
        var headInShip = m_XROrigin.localRotation * head;
        m_SeatPosition = new Vector3(m_SeatOrigin.x - headInShip.x, m_SeatHeight + m_SeatedEyeHeight - headHeight, m_SeatOrigin.z - headInShip.z);
        m_XROrigin.localPosition = m_SeatPosition;
        m_HeightCalibrated = true;
    }

    /// <summary>Vibrates both controllers (does nothing with hand tracking).</summary>
    void Vibrate(float amplitude, float duration)
    {
        if (m_Haptics == null)
            return;
        foreach (var haptics in m_Haptics)
            haptics.SendHapticImpulse(amplitude, duration);
    }

    /// <summary>
    /// If the ship body went into asteroids, move it back out by the shortest way.
    /// Head-on, the ship stops; at an angle, it slides along the asteroid; it can always steer away.
    /// Returns true if the ship was touching an asteroid; push is the total move applied to get out,
    /// contact the point of the (first) asteroid closest to the ship's center.
    /// </summary>
    bool PushOutOfAsteroids(out Vector3 push, out Vector3 contact)
    {
        push = Vector3.zero;
        contact = transform.position;
        if (m_Body == null)
            return false;

        var touched = false;

        // A few passes, in case the ship touches several asteroids at once.
        for (var pass = 0; pass < 3; pass++)
        {
            var bodyTransform = m_Body.transform;
            var center = bodyTransform.TransformPoint(m_Body.center);
            var halfSize = Vector3.Scale(m_Body.size * 0.5f, bodyTransform.lossyScale);
            var pushed = false;

            var count = Physics.OverlapBoxNonAlloc(center, halfSize, m_Overlaps, bodyTransform.rotation, ~0, QueryTriggerInteraction.Collide);
            for (var i = 0; i < count; i++)
            {
                var other = m_Overlaps[i];
                if (other.GetComponentInParent<Asteroid>() == null)
                    continue;

                if (Physics.ComputePenetration(
                        m_Body, bodyTransform.position, bodyTransform.rotation,
                        other, other.transform.position, other.transform.rotation,
                        out var direction, out var distance))
                {
                    TouchingAsteroid?.Invoke(other.GetComponentInParent<Asteroid>());
                    if (!touched)
                        contact = ClosestPoint(other, center);
                    transform.position += direction * distance;
                    push += direction * distance;
                    pushed = true;
                    touched = true;
                }
            }

            if (!pushed)
                break;
        }

        return touched;
    }

    /// <summary>
    /// While parked (repairing), the ship doesn't move: a spinning asteroid next to it would slowly swallow part of it
    /// (and the repair there). Instead, the asteroids are kept out of the ship's hull box (with its margin, room to work).
    /// </summary>
    void KeepAsteroidsAway()
    {
        var box = m_Hull != null ? m_Hull : m_Body;
        if (box == null)
            return;
        var boxTransform = box.transform;
        var center = boxTransform.TransformPoint(box.center);
        var halfSize = Vector3.Scale(box.size * 0.5f, boxTransform.lossyScale);
        var count = Physics.OverlapBoxNonAlloc(center, halfSize, m_Overlaps, boxTransform.rotation, ~0, QueryTriggerInteraction.Collide);
        for (var i = 0; i < count; i++)
        {
            var other = m_Overlaps[i];
            var asteroid = other.GetComponentInParent<Asteroid>();
            if (asteroid == null)
                continue;
            if (Physics.ComputePenetration(box, boxTransform.position, boxTransform.rotation,
                    other, other.transform.position, other.transform.rotation, out var direction, out var distance))
                asteroid.transform.position -= direction * distance; // The asteroid moves away, not the ship
        }
    }

    /// <summary>Point of the collider closest to the given point (its bounds' closest point for shapes Unity can't do).</summary>
    static Vector3 ClosestPoint(Collider collider, Vector3 point)
    {
        var exact = collider is BoxCollider || collider is SphereCollider || collider is CapsuleCollider ||
                    (collider is MeshCollider mesh && mesh.convex);
        return exact ? collider.ClosestPoint(point) : collider.ClosestPointOnBounds(point);
    }
}
