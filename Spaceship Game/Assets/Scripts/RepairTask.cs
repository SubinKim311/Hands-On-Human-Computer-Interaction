using System;
using UnityEngine;
// Base class for every repair task (lever, button, wheel, ...).
// A new task type inherits from this and calls Complete() when the player solves it.
public abstract class RepairTask : MonoBehaviour
{
    public event Action onCompleted;
    public bool isCompleted { get; private set; }

    protected void Complete()
    {
        if (isCompleted) return;
        isCompleted = true;
        onCompleted?.Invoke();
    }
}