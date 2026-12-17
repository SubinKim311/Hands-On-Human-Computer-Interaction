using UnityEngine;
// Task: the player has to swing a lever far enough.
// Needs a Hinge Joint on the handle (the part the player grabs).
public class LeverTask : RepairTask
{
    public HingeJoint hinge;
    public float targetAngle = 70f;

    void Update()
    {
        if (Mathf.Abs(hinge.angle) >= targetAngle)
            Complete();
    }
}