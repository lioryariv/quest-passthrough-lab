# Beginner step-by-step

This is the current safest path for getting from "fresh Unity project" to "first working Quest passthrough frame on the laptop."

## Verified local state on 2026-06-07

- Unity editor installed: `/Applications/Unity/Hub/Editor/6000.4.10f1/Unity.app/Contents/MacOS/Unity`
- Unity-bundled `adb` exists at:
  - `/Applications/Unity/Hub/Editor/6000.4.10f1/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb`
- `adb devices` now shows an attached authorized headset:
  - `2G97C5ZHB504BD    device`
- The Unity project is still near-template state.
- `unity/TRI_Project/Packages/manifest.json` already includes:
  - `com.unity.xr.openxr` `1.16.1`
  - `com.unity.xr.meta-openxr` `2.5.0`
- A `Meta Quest` build profile asset and generated XR settings are already present in the project.
- The remaining Unity work is configuration verification, not first-time XR package installation.

## Recommended beginner stack

- Headset app: Unity + C#
- Laptop service: Python + OpenCV
- First transport: local Wi-Fi TCP with length-prefixed JPEG frames
- First return path: overlays / debug annotations, not full-frame video

Why this stack:

- Unity stays focused on headset I/O and rendering.
- Python/OpenCV is much faster for CV iteration than writing everything in Unity first.
- One-way streaming is the easiest place to debug timing and permissions before round-trip rendering.

## Phase 0: Pair the headset with this Mac

1. Enable developer mode for the headset in Meta's developer flow.
2. Connect the Quest to the Mac with a USB-C data cable.
3. Put the headset on and accept the USB debugging / RSA prompt.
4. Run:

```bash
/Applications/Unity/Hub/Editor/6000.4.10f1/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb devices
```

5. Expected result:
   - a serial number followed by `device`
6. If you still get an empty list:
   - confirm the cable supports data, not charging only
   - unlock the headset and check again
   - replug the cable
   - revoke USB debugging authorizations on the headset, then reconnect and accept the prompt again

This phase is complete on this Mac.

## Phase 1: Open and prepare the Unity project

1. Open `unity/TRI_Project` in Unity `6000.4.10f1`.
2. Add and switch to the `Meta Quest` build profile:
   - `File > Build Profiles`
   - choose `Meta Quest` in the XR section
   - do not use generic mobile `Android` as the primary profile for this setup
   - if needed, click `Add Build Profile`
   - switch the active profile to `Meta Quest`
3. Verify the Quest XR packages are already installed:
   - `OpenXR`
   - `Unity Meta OpenXR`
4. In Project Settings, verify OpenXR and Meta Quest support are enabled for the active `Meta Quest` / Android profile.
5. Keep using Android-specific player settings inside that profile:
   - package id
   - SDK levels
   - permissions
6. Add the passthrough camera permission path required by the Meta camera API.
7. Use `Build And Run` to deploy to the connected headset.

Exit criterion for Phase 1:

- A minimal app installs and launches on the headset from Unity.

Detailed click-by-click guide:

- `docs/unity-phase-1-quest-setup.md`

## Phase 2: Camera smoke test on the headset

Goal:

- prove that the app can access passthrough camera frames on the device itself

Rules:

- build directly to the headset
- do not depend on Quest Link for passthrough camera testing
- choose an explicit camera resolution instead of auto-selecting the largest one

Suggested first target:

- display one passthrough camera feed in a simple debug texture / quad inside the app
- use a fixed tested resolution such as `1280x960`

Exit criterion for Phase 2:

- the headset app shows a live camera frame and requests permission correctly

## Phase 3: One-way stream to the laptop

Start with the simplest useful transport:

- Quest client captures a frame
- Quest encodes JPEG
- Quest sends `length + timestamp + jpeg bytes` over TCP
- Laptop Python server receives and decodes with OpenCV

Keep the first version small:

- lower FPS is acceptable
- one camera is enough
- one-way streaming only

Exit criterion for Phase 3:

- laptop receives live frames and can display them

## Phase 4: Deterministic laptop processing

First processing tasks should be cheap and obvious:

- grayscale
- Canny edges
- color thresholding
- ArUco / marker detection if useful

Track:

- capture timestamp
- receive timestamp
- per-frame processing time
- dropped frames

## Phase 5: Return path to the headset

Do this only after one-way streaming is stable.

Recommended first return path:

- send back lightweight analysis results
- draw overlay boxes / labels / status text in Unity

Only move to full-frame return if overlays are not enough for the experiment.

## Immediate next action

The next concrete task is:

1. open `unity/TRI_Project` in Unity
2. follow `docs/unity-phase-1-quest-setup.md`
3. stop after `Build And Run` succeeds with a trivial scene on the headset
