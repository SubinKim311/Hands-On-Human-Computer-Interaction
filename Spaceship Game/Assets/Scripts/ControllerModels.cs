using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.XR;

/// <summary>
/// The Quest controllers (not the tracked hands):
/// - Hide: hides the controller models of an XR rig (and their button labels): the player doesn't see them.
/// - Last known pose: where each controller was the last time the headset tracked it, in the headset's tracking space
///   (the rig's Camera Offset). Kept across scenes: a controller put down (no longer tracked once the hands are used)
///   can be shown where it lies, so the player can go and pick it up.
/// </summary>
public static class ControllerModels
{
    static readonly string[] k_Visuals = { "Controller Visual", "Affordance Callouts", "Poke Point Affordances" };

    static readonly Pose[] s_LastPose = new Pose[2];
    static readonly bool[] s_HasPose = new bool[2];

    /// <summary>Hides the controller models (and their labels) of the rig.</summary>
    public static void Hide(Transform rig)
    {
        foreach (var t in rig.GetComponentsInChildren<Transform>(true))
            if (IsVisual(t))
                t.gameObject.SetActive(false);
    }

    public static bool IsVisual(Transform t)
    {
        foreach (var visual in k_Visuals)
            if (t.name.Contains(visual))
                return true;
        return false;
    }

    /// <summary>Last pose of the controller tracked by the headset (left = true for the left one), in tracking space.</summary>
    public static bool TryGetLastPose(bool left, out Pose pose)
    {
        Remember();
        pose = s_LastPose[left ? 0 : 1];
        return s_HasPose[left ? 0 : 1];
    }

    /// <summary>The Quest controller of that hand (null if none; tracked hands don't count).</summary>
    public static XRController Find(bool left)
    {
        var usage = left ? CommonUsages.LeftHand : CommonUsages.RightHand;
        foreach (var device in InputSystem.devices)
            if (device is XRController controller && System.Linq.Enumerable.Contains(controller.usages, usage) && IsController(controller))
                return controller;
        return null;
    }

    /// <summary>True for a real controller, false for the tracked hands (which show up as controllers too).</summary>
    public static bool IsController(InputDevice device) =>
        device != null && device.layout.IndexOf("Hand", System.StringComparison.OrdinalIgnoreCase) < 0;

    static int s_LastFrame = -1;

    // Updates the last poses (once per frame, whoever asks).
    static void Remember()
    {
        if (s_LastFrame == Time.frameCount)
            return;
        s_LastFrame = Time.frameCount;

        for (var i = 0; i < 2; i++)
        {
            var controller = Find(i == 0);
            if (controller == null || !controller.isTracked.isPressed)
                continue;

            // The aim pose, like the XR rig's controllers (their models are placed for it).
            var position = controller.TryGetChildControl<Vector3Control>("pointerPosition") ?? controller.devicePosition;
            var rotation = controller.TryGetChildControl<QuaternionControl>("pointerRotation") ?? controller.deviceRotation;
            s_LastPose[i] = new Pose(position.ReadValue(), rotation.ReadValue());
            s_HasPose[i] = true;
        }
    }

    // Keeps the last poses up to date in every scene, even when nobody asks (cockpit).
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void StartRemembering()
    {
        var go = new GameObject("Controller Memory") { hideFlags = HideFlags.HideAndDontSave };
        Object.DontDestroyOnLoad(go);
        go.AddComponent<Updater>();
    }

    class Updater : MonoBehaviour
    {
        void Update() => Remember();
    }
}
