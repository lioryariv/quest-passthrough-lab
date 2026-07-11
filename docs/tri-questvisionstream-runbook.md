# TRI QuestVisionStream Runbook

This is the current working path for running the Quest passthrough -> laptop -> results-back loop from `unity/TRI_Project`.

## What is working

- `unity/TRI_Project` builds and runs on Quest
- passthrough camera access initializes on-device
- QuestVisionStream frame send path runs
- laptop-side QuestVisionStream server can receive/process frames
- result data can flow back into Unity
- returned JPEG video frames can be displayed in Unity when the server is run in `--return-mode frames` or `--return-mode both`
- current stable baseline uses:
  - Quest send path at `640x360 @ 15 FPS`
  - laptop return path via `WebRTC return video track`
  - laptop benchmark server command:
    - `python3 server.py --processor identity --return-mode frames --return-video-path webrtc --return-max-width 640`

## Repo locations

- Unity project:
  - `unity/TRI_Project`
- Laptop server source:
  - `laptop/QuestVisionStreamServer`
- Validated external reference:
  - `external/Unity-QuestVisionStream`

## Current prerequisites

- Unity `6000.4.10f1`
- Quest connected and visible in `adb devices`
- Python environment with QuestVisionStream server dependencies
- Recommended laptop Python env: `/Users/tyleryu/miniconda3/envs/questvisionstream`
- Recommended Python version: `3.10.x`
- ngrok or another public TLS tunnel that gives a `wss://...` URL

## Daily session flow

Recommended order:

1. Start the laptop server.
2. Start ngrok on port `3000`.
3. Copy the current live `wss://...` URL into Unity if it changed.
4. Open `unity/TRI_Project`.
5. Open `Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity`.
6. Build and run.
7. When done, quit the Quest app, stop the laptop server, and stop ngrok.

## Run the laptop side

The server must be running before the headset app tries to connect.

Validated launcher during bring-up (only if the `external/` reference is present in your checkout):

```bash
# from the repo root
cd external/Unity-QuestVisionStream
./QuestVisionStreamServer/run_server.sh --detector yolo
```

Equivalent local repo copy (this is the supported path):

```bash
# from the repo root, with the conda env active:
#   conda activate quest-passthrough-lab
cd laptop/QuestVisionStreamServer
python3 server.py --processor yolo --return-mode both --return-max-width 1280 --jpeg-quality 85
```

Useful first-pass test variants:

```bash
python3 server.py --processor identity --return-mode frames --return-video-path webrtc --return-max-width 640
python3 server.py --processor edge --return-mode frames --return-video-path webrtc --return-max-width 640
python3 server.py --processor yolo --return-mode both --return-video-path webrtc --return-max-width 640
```

Expected behavior:

- server listens on port `3000` (set by `PORT` in `laptop/QuestVisionStreamServer/config.py`)
- WebSocket/WebRTC signaling is served from that port
- YOLO-drawn boxes are burned into the returned video frame
- `--return-mode frames` returns only video frames, not separate detections JSON
- `--return-mode both` returns video frames plus detections JSON
- `--return-mode labels` returns detections JSON without returned video frames
- `--data-channel-frame-transport binary` sends PNG/JPEG bytes directly over the data channel rather than wrapping them in base64 JSON

Important Unity-side detail:

- `QuestVisionStreamEvents.OnServerMessage` displays returned frames when `DisplayMode.ReturnedFrames` is selected
- it does not draw bounding boxes from detections JSON
- if you want boxes visible on the headset, they must already be present in the returned frame
- the returned-frame canvas now also shows simple in-headset stats:
  - processor name
  - returned frame size
  - server-side processing time
  - receive FPS
  - frame age since last update
- quick mode switch keys are available for debugging with a connected keyboard:
  - `1` = passthrough preview
  - `2` = returned frames
  - `3` = metadata only
  - `4` = world-aware returned frames
- `WorldAwareReturnedFrameRenderer` is the first pass at a non-flat display path:
  - `full-view-shell` now wraps the returned image onto a head-centered, inward-facing shell
  - when depth hits are available, the shell can locally warp toward real geometry while still staying view-filling
  - this is the closest app-rendered approximation to a processed passthrough replacement mode
  - `adaptive` and `environment-only` use passthrough camera rays plus Meta depth raycasts / sampled depth
  - those comparison modes are useful for alignment experiments, but they can still look like one projected surface
  - the new default is meant to feel more like "my whole view is filtered" than "I am looking at a panel"
- the sample scene now includes `ReturnedFrameCalibrationManager`
  - it places colored sample markers onto the returned frame
  - it casts those same sample points into world space with `PassthroughCameraUtils`
  - when scene raycast is available, it places markers on real surfaces
  - otherwise it falls back to a fixed depth in front of the user
- calibration controls:
  - `A` or `F` = freeze current calibration sample set and write a snapshot log
  - `B` or `L` = write a snapshot log without freezing
- calibration logs are written on-device under:
  - `Application.persistentDataPath/CalibrationLogs/`

If port `3000` is already taken on your machine (e.g. by a VS Code helper / another
dev server), the server fails to bind. Change `PORT` in `config.py` to a free port and
point `ngrok` at the same port (`ngrok http <PORT>`). The Quest only ever sees the
public `wss://` host, so the internal port is transparent to the headset.

Quick check (substitute your `PORT`):

```bash
lsof -nP -iTCP:3000 -sTCP:LISTEN
```

## Run the public tunnel

Quest-side signaling must use `wss://`, not plain `ws://`.

Example:

```bash
ngrok http 3000
```

Use the forwarded HTTPS host as:

```text
wss://<your-ngrok-host>.ngrok-free.app
```

## Update the Unity signaling URL

The active scene and prefab must point at the current live tunnel URL.

Relevant files:

- `unity/TRI_Project/Assets/QuestVisionStream/Prefabs/PCAVideoStreamer.prefab`
- `unity/TRI_Project/Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity`

If ngrok changes, rebuild after updating the URL.

Do not rely on older stored ngrok URLs in docs or screenshots. Always use the current live `wss://...` host from the ngrok session you started today.

## Build and run

1. Open `unity/TRI_Project` in Unity.
2. Wait for imports / script recompilation to finish.
3. Open:
   - `Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity`
4. Use `Build And Run`.
5. Put the headset on and keep the app focused.

## Shutdown / cleanup

When you stop for the day:

1. Quit the app on the Quest.
2. Stop the laptop server terminal with `Ctrl+C`.
3. Stop the ngrok terminal with `Ctrl+C`.
4. Optional check:

```bash
lsof -nP -iTCP:3000 -sTCP:LISTEN
```

If nothing prints, the local server is fully stopped.

## Stereo per-eye prototype

This is a new local prototype for the PI's stereo request. It does not yet route both eyes through the laptop pipeline. Its purpose is to verify:

- whether both passthrough RGB views can be captured at once
- whether they can be projected on camera-correct planes
- whether left-eye image can be shown only to the left eye and right-eye image only to the right eye

Current new components:

- `Assets/QuestVisionStream/Scripts/StereoPassthroughCameraManager.cs`
- `Assets/QuestVisionStream/Scripts/StereoPerEyeProjectionRenderer.cs`
- `Assets/QuestVisionStream/Shaders/PerEyeTexture.shader`

Minimal setup:

1. In the active Quest scene, add a GameObject such as `StereoPassthroughRoot`.
2. Add:
   - `PassthroughCameraPermissions`
   - `StereoPassthroughCameraManager`
   - `StereoPerEyeProjectionRenderer`
3. Make sure an `OVRPassthroughLayer` is present and passthrough is enabled in the scene.
4. Build and run on Quest.

Expected result:

- one camera-correct plane per passthrough eye
- left image visible only to the left eye
- right image visible only to the right eye
- plane placement based on the matching passthrough camera extrinsics and FOV

What this prototype is for:

- verifying stereo access and per-eye reprojection feasibility first

What it is not yet:

- not yet the full laptop round-trip stereo pipeline
- not yet a world-aware mesh reprojection path

Important:

- if the headset is off-head, or the app immediately loses focus, the Quest app can pause before passthrough / WebRTC starts
- in that state the overlay can look disconnected, `Remote track` can stay empty, and the thumbstick toggle can appear non-responsive even though the laptop server is fine

## What to check if it looks broken

### 1. Only passthrough camera view, no stream behavior

Check:

- the signaling URL is the current live `wss://...` URL
- laptop server is running
- ngrok is still alive
- the headset is being worn and the app is still foregrounded

### 2. Stuck waiting for passthrough camera

This was previously caused by a broken script reference on:

- `Assets/_ExternalAssets/PassthroughCameraApiSamples/PassthroughCamera/Prefabs/WebCamTextureManagerPrefab.prefab`

If this regresses, inspect Unity logs for:

- `PCAVideoStreamer status: Start: waiting for passthrough camera`
- missing script warnings on `WebCamTextureManagerPrefab`

### 3. `plugin unavailable` from `QuestVisionStreamBridge`

This means the Android runtime plugin classes are not present in the app.

Critical runtime jar:

- `unity/TRI_Project/Assets/Plugins/Android/QuestVisionStreamPlugin.androidlib/libs/questvisionstream-plugin.jar`

If this goes missing, TRI will build but the bridge will fail at runtime.

### 4. Build fails with confusing Unity/Meta manifest errors

The actionable place to inspect is:

- `~/Library/Logs/Unity/Editor.log`

Look for the newest:

- `CommandInvokationFailure`
- `stderr[ ... ]`
- `Error building Player: N errors`
- or explicit runtime/build script errors

A confirmed concrete cause is the next item.

### 5. Build fails with `Could not find manifest/application tag in android manifest`

`Build And Run` reports `Error building Player: N errors` and the log shows
`Could not find manifest/application tag in android manifest` from Meta's
`UpdateManifestWithCodeSample`. The APK may even be produced, but the build is marked
failed so it never installs to the headset.

Cause and fix are documented in `docs/questvisionstream-integration.md` (runtime fix #4):
every `AndroidManifest.xml` in the Gradle tree must have an `<application>` tag. The
QuestVisionStream `*.androidlib` source manifest needs an empty `<application />`. If the
error persists, delete `unity/TRI_Project/Library/Bee/Android` and rebuild clean.

Workaround to unblock without fixing the editor-side gate: the APK at
`unity/TRI_Project/tri_quest.apk` is complete, so you can install it directly:

```bash
adb install -r -g unity/TRI_Project/tri_quest.apk
adb shell monkey -p com.UnityTechnologies.com.unity.template.urpblank -c android.intent.category.LAUNCHER 1
```

### 6. App runs on headset but nothing streams (no server connection)

Symptoms: passthrough YUV is captured on-device (logcat shows
`QuestVisionStreamBridge: calling updateFrameDataYUV` / `Received YUV data`), but the
laptop server never gets a connection and no detections come back.

Most common cause: the Quest has Wi-Fi but **no real internet** — typically a captive
portal that the headset has not passed. Check from the laptop:

```bash
adb shell dumpsys connectivity | grep -oE 'SSID="[^"]*"|VALIDATED|CAPTIVE_PORTAL'
adb shell ping -c 3 8.8.8.8
adb shell ping -c 3 <your-ngrok-host>.ngrok-free.dev
```

If the network shows `CAPTIVE_PORTAL` (not `VALIDATED`) or pings get 100% loss, the
headset cannot reach the `wss://` tunnel. Fix by signing the Quest in to the network
(Settings > Wi-Fi > network > Sign in) or, fastest, put the Quest on a phone hotspot
(no captive portal, no client isolation, clean UDP for WebRTC). No rebuild is needed
afterward — just relaunch the app.

Confirmed-working end-to-end logcat looks like:

- `QuestVisionStreamEvents: returned frame received (480x480)`
- `QuestVisionStreamEvents: detections payload received (N detections)`
- `PCAVideoStreamer status: Streaming frames: NNNN | Last event: Detections received (N)`

## Useful debug commands

Quest device:

```bash
$HOME/Library/Android/sdk/platform-tools/adb devices
$HOME/Library/Android/sdk/platform-tools/adb logcat -d Unity:D AndroidRuntime:E '*:S'
```

Tunnel / server:

```bash
lsof -nP -iTCP:3000 -sTCP:LISTEN
```

## Known fragile points

- ngrok URLs expire and must be refreshed in-scene before rebuild
- app package / company naming is still template-default and should be cleaned up
- the external repo contains the most battle-tested launcher/setup scripts from bring-up
- returned video uses compressed JPEG frames over the existing data channel for now, so keep the first frame-return resolution modest if you see lag

## Source of truth

For current repo-specific usage, use this runbook first.

For integration details and why certain files were copied into TRI, see:

- `docs/questvisionstream-integration.md`
