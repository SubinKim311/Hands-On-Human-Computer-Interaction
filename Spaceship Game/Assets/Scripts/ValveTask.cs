using UnityEngine;

// Task: the player has to turn a valve wheel (one full turn by default).
// Needs a Hinge Joint on the wheel (the part the player grabs), with limits OFF.
public class ValveTask : RepairTask
{
    public HingeJoint hinge;
    public float targetDegrees = 360f; // 360 = one full turn

    float lastAngle;
    float turned; // total degrees turned so far

    void Start()
    {
        lastAngle = CurrentAngle();
    }

    void Update()
    {
        if (isCompleted) return;

        // the angle jumps from 359 to 0, so we add up small steps instead
        float angle = CurrentAngle();
        turned += Mathf.DeltaAngle(lastAngle, angle);
        lastAngle = angle;

        if (Mathf.Abs(turned) >= targetDegrees)
            Complete();
    }

    // How far the wheel is turned around its axis (local Y), 0..360.
    float CurrentAngle()
    {
        return hinge.transform.localEulerAngles.y;
    }
}