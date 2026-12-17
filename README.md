# Hands-On Human-Computer Interaction

**Subin Kim · TU Darmstadt · Team coursework · In progress**

C# · Unity 6 · XR Interaction Toolkit · OpenXR · Meta Quest

How do you know when a player has finished a repair in VR? Our team is building a spaceship game in which players collect coins, dodge asteroids and repair damage. I implemented flight collisions and two repair tasks. Turning a valve requires tracking motion over time, while inserting a fuse takes a single socket event.

## Project guide

### 01 · [Flight and scoring](Spaceship%20Game/Assets/Scenes/SpaceFlightScene.unity)

I built the [initial asteroid and coin interactions](https://github.com/okavur/HCI---Group-3---Create-Your-Own/commit/7d249120a16c273856b3288ea2048b47a60428e8). In the team version, [Coin](Spaceship%20Game/Assets/Scripts/Coin.cs) adds points when the ship enters its trigger. [Asteroid](Spaceship%20Game/Assets/Scripts/Asteroid.cs) records a hit through the same Unity callback.

### 02 · [Valve repair](Spaceship%20Game/Assets/Scripts/ValveTask.cs)

I used Unity’s `Mathf.DeltaAngle` to accumulate signed rotation. Moving from 359° to 1° adds 2°. Reversing direction cancels progress, so rocking the wheel back and forth cannot complete a full turn. The default target is **360° in either direction**.

### 03 · [Fuse replacement](Spaceship%20Game/Assets/Scripts/SocketTask.cs)

I connected the fuse station to an XR socket. When the socket accepts a part, its `selectEntered` event completes the repair. The component removes its listener when disabled so reactivating the station keeps a single subscription.

## How to run

1. Install Unity **6000.3.28f1** with Android Build Support, the SDK, NDK and OpenJDK.
2. Add [Spaceship Game](Spaceship%20Game/) in Unity Hub. Open **File → Build Profiles**, select **Meta Quest** and switch platforms.
3. Connect a developer-enabled Quest over USB, accept the debugging prompt and select **Build and Run**.

**Tutorial.** This edition omits four live-action clips. [HeadsetRepair](Spaceship%20Game/Assets/Scripts/HeadsetRepair.cs) keeps each written instruction on screen for four extra seconds when its clip is missing.

## Credits

This snapshot tracks work in progress on [Group 3’s team project](https://github.com/okavur/HCI---Group-3---Create-Your-Own/tree/7121dfe3d2837f0922501cadbc49efd7420d0679). See [asset, audio and font credits](CREDITS.md).
