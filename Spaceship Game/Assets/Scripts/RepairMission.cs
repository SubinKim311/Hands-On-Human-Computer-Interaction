using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Gravity;

/// <summary>
/// Space walk to repair the ship. This scene (RepairingVR) is loaded on top of the flight scene when the pilot of a
/// broken ship asks for the repair (see ShipHealth), so the ship, asteroids, coins and sky are the flight scene's own.
/// - The ship is parked (it doesn't move) and the pilot leaves the cockpit: the cockpit rig is switched off and the
///   space walk rig (free head, flying movement, no gravity) appears just above the cockpit, upright like the ship.
/// - The Repair Manager spawns its repair stations on the ship's real outer surface.
/// - When every task is done: the stations are removed, the pilot is back in their seat, the ship is at 100%,
///   and this scene is unloaded.
/// Opened alone in the editor (to test), this scene first loads the flight scene by itself.
/// </summary>
public class RepairMission : MonoBehaviour
{
    [Tooltip("The flight scene, loaded by this scene when it is opened alone.")]
    [SerializeField] string m_FlightScene = "SpaceFlightScene";
    [Tooltip("XR rig of the space walk. Inactive in the scene: switched on once the pilot has left the cockpit.")]
    [SerializeField] GameObject m_SpaceWalkRig;
    [Tooltip("Spawns the repair stations. Inactive in the scene: switched on once it knows the ship's surface.")]
    [SerializeField] RepairManager m_RepairManager;
    [Tooltip("How high above the pilot's seated head the space walk starts, in meters (just above the cockpit).")]
    [SerializeField] float m_ExitHeight = 2f;
    [Tooltip("Fade to black, and back, when leaving the cockpit and when coming back, in seconds (each way).")]
    [SerializeField] float m_FadeTime = 0.4f;

    SpaceshipController m_Ship;
    ShipHealth m_Health;
    GameObject m_ShipSurface;
    readonly HashSet<Transform> m_ShipParts = new HashSet<Transform>(); // Ship children before the stations were added
    readonly HashSet<GameObject> m_StationObjects = new HashSet<GameObject>(); // Every piece of the stations, wherever it goes
    readonly List<Collider> m_DisabledColliders = new List<Collider>(); // Ship collision boxes switched off during the repair
    bool m_Finished;
    SpaceWalkGuide m_Guide;
    const float k_BlackTime = 0.15f; // Fully black for a moment, while the player is moved

    IEnumerator Start()
    {
        m_Ship = FindAnyObjectByType<SpaceshipController>();
        if (m_Ship == null)
        {
            // Opened alone: load the flight scene, make it the active one (its sky and lighting), and let it start.
            yield return SceneManager.LoadSceneAsync(m_FlightScene, LoadSceneMode.Additive);
            SceneManager.SetActiveScene(SceneManager.GetSceneByName(m_FlightScene));
            yield return null;
            m_Ship = FindAnyObjectByType<SpaceshipController>();
        }
        m_Health = m_Ship.GetComponent<ShipHealth>();

        // Leave the cockpit: the ship stays still, the view fades to black, the seated rig is switched off.
        m_Ship.Parked = true;
        var cockpitRig = m_Ship.CockpitRig;
        var cockpitCamera = cockpitRig.GetComponentInChildren<Camera>();
        var fadeOut = ScreenFade.On(cockpitCamera, 0f);
        yield return fadeOut.FadeTo(1f, m_FadeTime);
        var seatedHead = cockpitCamera.transform.position;
        var headAboveRig = cockpitRig.InverseTransformPoint(seatedHead).y;
        cockpitRig.gameObject.SetActive(false);

        // Space walk rig: upright like the ship, its head just above the cockpit, floating (no gravity in space).
        var up = m_Ship.transform.up;
        m_SpaceWalkRig.transform.SetPositionAndRotation(seatedHead + up * (m_ExitHeight - headAboveRig), m_Ship.transform.rotation);
        foreach (var gravity in m_SpaceWalkRig.GetComponentsInChildren<GravityProvider>(true))
            gravity.enabled = false;
        m_SpaceWalkRig.SetActive(true);
        var camera = m_SpaceWalkRig.GetComponentInChildren<Camera>();
        var fadeIn = camera != null ? ScreenFade.On(camera, 1f) : null; // Still black on this side
        Destroy(fadeOut.gameObject);
        if (camera != null)
            camera.farClipPlane = cockpitCamera.farClipPlane; // See the far asteroids like from the cockpit

        // Repair stations on the ship's real surface.
        foreach (Transform child in m_Ship.transform)
            m_ShipParts.Add(child);
        m_ShipSurface = CreateShipSurface(m_Ship.transform);
        m_RepairManager.shipCollider = m_ShipSurface.GetComponent<Collider>();
        if (m_Ship.LastHitPoint.HasValue)
            m_RepairManager.preferredPoint = m_Ship.transform.TransformPoint(m_Ship.LastHitPoint.Value); // Where the asteroid hit

        // The ship's collision boxes (rougher than its shape) would block the stations' moving parts: off while parked.
        foreach (var c in m_Ship.GetComponentsInChildren<Collider>())
            if (c != m_RepairManager.shipCollider && c.enabled && !c.isTrigger && c.GetComponentInParent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable>() == null)
            {
                c.enabled = false;
                m_DisabledColliders.Add(c);
            }

        m_RepairManager.onAllRepaired.AddListener(Finish);
        m_RepairManager.gameObject.SetActive(true); // Spawns the stations (its Start)

        // Everything is in place: the view fades back in, outside the ship.
        yield return new WaitForSeconds(k_BlackTime);
        RecordStationObjects(); // The stations are spawned now
        foreach (var task in m_RepairManager.Tasks)
            GameLog.RepairTask(GameLog.TaskName(task));
        if (camera != null && m_RepairManager.TotalCount > 0)
            m_Guide = SpaceWalkGuide.Create(camera, m_SpaceWalkRig.transform, m_RepairManager.Tasks); // Why they're out here, how to move, where to go
        if (fadeIn != null)
            fadeIn.FadeInAndRemove(m_FadeTime);

        // No station could be placed: nothing to do, back to the seat.
        yield return null;
        if (m_RepairManager.TotalCount == 0)
        {
            Debug.LogWarning("Repair: no repair station could be placed on the ship.");
            Finish();
        }
    }

    /// <summary>Every task is done: fade to black, back in the seat, ship at 100%, fade back in; this scene goes away.</summary>
    void Finish()
    {
        if (m_Finished)
            return;
        m_Finished = true;
        GameLog.RepairTaskDone(); // Every task done: now back to the seat
        StartCoroutine(BackToSeat());
    }

    IEnumerator BackToSeat()
    {
        if (m_Guide != null)
            Destroy(m_Guide.gameObject);
        var spaceWalkCamera = m_SpaceWalkRig.GetComponentInChildren<Camera>();
        if (spaceWalkCamera != null)
            yield return ScreenFade.On(spaceWalkCamera, 0f).FadeTo(1f, m_FadeTime);

        // Remove the stations (they were added to the ship, which lives in the flight scene) and the surface collider,
        // with every piece of them, even the ones taken out of their station (a grabbed part leaves the ship's hierarchy
        // and would stay in the flight scene, floating in the cockpit).
        RecordStationObjects();
        foreach (var go in m_StationObjects)
            if (go != null)
                Destroy(go);
        m_StationObjects.Clear();
        foreach (var c in m_DisabledColliders)
            if (c != null)
                c.enabled = true;

        m_SpaceWalkRig.SetActive(false);
        m_Ship.CockpitRig.gameObject.SetActive(true); // Back in the seat (the ship keeps the rig at the seat)
        var cockpitCamera = m_Ship.CockpitRig.GetComponentInChildren<Camera>();
        var fadeIn = cockpitCamera != null ? ScreenFade.On(cockpitCamera, 1f) : null; // Still black on this side
        m_Ship.ResetControls(); // Engine at 0% and joystick centered: the pilot restarts calmly
        m_Ship.Parked = false;
        if (m_Health != null)
            m_Health.Repair();

        // The fade back in belongs to the cockpit camera: it goes on after this scene is unloaded.
        yield return new WaitForSeconds(k_BlackTime);
        if (fadeIn != null)
            fadeIn.FadeInAndRemove(m_FadeTime);

        SceneManager.UnloadSceneAsync(gameObject.scene);
    }

    // Everything added to the ship since the repair started (stations, surface collider), down to each of their pieces.
    void RecordStationObjects()
    {
        foreach (Transform child in m_Ship.transform)
            if (!m_ShipParts.Contains(child))
                foreach (var part in child.GetComponentsInChildren<Transform>(true))
                    m_StationObjects.Add(part.gameObject);
    }

    /// <summary>
    /// Invisible collider with the shape of the ship's outside (hull, wings, engines, canopy glass; not the cockpit's
    /// inside), for the Repair Manager to find places on the ship's surface.
    /// </summary>
    static GameObject CreateShipSurface(Transform ship)
    {
        var parts = new List<CombineInstance>();
        var toShip = ship.worldToLocalMatrix;
        foreach (var filter in ship.GetComponentsInChildren<MeshFilter>())
        {
            var renderer = filter.GetComponent<MeshRenderer>();
            if (renderer == null || !renderer.enabled || filter.sharedMesh == null || !filter.sharedMesh.isReadable || IsInsideCockpit(filter.transform, ship))
                continue;
            for (var i = 0; i < filter.sharedMesh.subMeshCount; i++)
                parts.Add(new CombineInstance { mesh = filter.sharedMesh, subMeshIndex = i, transform = toShip * filter.transform.localToWorldMatrix });
        }

        var mesh = new Mesh { name = "Ship Surface", indexFormat = IndexFormat.UInt32 };
        mesh.CombineMeshes(parts.ToArray(), true, true);

        var surface = new GameObject("Ship Surface (repair)");
        surface.transform.SetParent(ship, false);
        surface.AddComponent<MeshCollider>().sharedMesh = mesh;
        return surface;
    }

    // Parts of the cockpit's inside (Cockpit3_Interior, Cockpit3_InteriorDetails: seat, dashboard, levers...), and things
    // added at runtime (glows, displays). Not the whole cockpit (Cockpit3_WithInterior): its body and glass are outside.
    static bool IsInsideCockpit(Transform part, Transform ship)
    {
        for (var t = part; t != null && t != ship; t = t.parent)
            if (t.name.Contains("_Interior") || t.name.Contains("Glow") || t.name.Contains("Halo"))
                return true;
        return false;
    }
}
