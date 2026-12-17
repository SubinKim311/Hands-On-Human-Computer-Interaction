using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

// Task: the player has to pick up a part and put it into the socket.
// Needs an XR Socket Interactor (the slot) and a part with an XR Grab Interactable.
public class SocketTask : RepairTask
{
    public XRSocketInteractor socket;

    void OnEnable()
    {
        // start listening: "tell me when something is placed in the socket"
        socket.selectEntered.AddListener(OnPartPlaced);
    }

    void OnDisable()
    {
        // stop listening when this object is turned off or destroyed
        socket.selectEntered.RemoveListener(OnPartPlaced);
    }

    void OnPartPlaced(SelectEnterEventArgs args)
    {
        Complete();
    }
}