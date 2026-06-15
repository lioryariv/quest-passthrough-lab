# TRI QuestVisionStream Runbook

This is the current working path for running the Quest passthrough -> laptop -> results-back loop from `unity/TRI_Project`.

## What is working

- `unity/TRI_Project` builds and runs on Quest
- passthrough camera access initializes on-device
- QuestVisionStream frame send path runs
- laptop-side QuestVisionStream server can receive/process frames
- result data can flow back into Unity
- returned JPEG video frames can be displayed in Unity when the server is run in `--return-mode frames` or `--return-mode both`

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
- ngrok or another public TLS tunnel that gives a `wss://...` URL

## Run the laptop side

The server must be running before the headset app tries to connect.

Validated launcher during bring-up:

```bash
cd /Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/external/Unity-QuestVisionStream
./QuestVisionStreamServer/run_server.sh --detector yolo
```

Equivalent local repo copy:

```bash
cd /Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/laptop/QuestVisionStreamServer
python3 server.py --processor yolo --return-mode both
```

Expected behavior:

- server listens on port `3000`
- WebSocket/WebRTC signaling is served from that port

Quick check:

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

## Build and run

1. Open `unity/TRI_Project` in Unity.
2. Wait for imports / script recompilation to finish.
3. Open:
   - `Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity`
4. Use `Build And Run`.
5. Put the headset on and keep the app focused.

## What to check if it looks broken

### 1. Only passthrough camera view, no stream behavior

Check:

- the signaling URL is the current live `wss://...` URL
- laptop server is running
- ngrok is still alive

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

Some earlier failures were false positives from Meta package-cache editor scripts even though the APK was already produced.

The actionable place to inspect is:

- `~/Library/Logs/Unity/Editor.log`

Look for the newest:

- `CommandInvokationFailure`
- `stderr[ ... ]`
- or explicit runtime/build script errors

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
