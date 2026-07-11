# Decart-Style Streaming Setup

This is the current working Quest -> laptop -> Quest streaming setup.

It uses:

- Quest passthrough `WebCamTexture`
- a Unity camera/quad capture bridge
- Decart `SimpleWebRTC` / Unity WebRTC for the live send/return path
- the local `QuestVisionStreamServer`
- ngrok for the public `wss://...` signaling URL

The old Android-plugin send path still exists in the repo for comparison and legacy code, but the current returned-video path is the Decart-style WebRTC return track.

## Current working profile

Current Decart transport profile:

- requested stream resolution: `1920 x 1080`
- preserve passthrough aspect ratio: enabled
- min bitrate: `3 Mbps`
- max bitrate: `10 Mbps`
- max framerate: `30 FPS`

Current headset display modes:

- `normal view`
- `return view (flat)`
- `return view (camera-plane debug)`
- `return view (curved)`
- `depth map view`

## Startup sequence

Use this order at the start of a work session.

### 1. Start the laptop server

```bash
cd /Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/laptop/QuestVisionStreamServer
/Users/tyleryu/miniconda3/envs/questvisionstream/bin/python server.py --processor identity --return-mode frames --return-video-path webrtc --webrtc-video-codec vp8
```

Useful variants:

```bash
/Users/tyleryu/miniconda3/envs/questvisionstream/bin/python server.py --processor yolo --return-mode both --return-video-path webrtc --webrtc-video-codec vp8
/Users/tyleryu/miniconda3/envs/questvisionstream/bin/python server.py --processor edge --return-mode frames --return-video-path webrtc --webrtc-video-codec vp8
```

### 2. Start ngrok

```bash
ngrok http 3000
```

Copy the forwarded HTTPS host and use the matching `wss://...` URL in Unity.

Example:

```text
https://abcd-12-34-56-78.ngrok-free.app
```

becomes:

```text
wss://abcd-12-34-56-78.ngrok-free.app
```

### 3. Open Unity

Open:

- `/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project`

Open scene:

- `Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity`

### 4. Verify the signaling URL

In the active `PCAVideoStreamer` prefab instance / Decart-style streamer path, make sure the current live `wss://...` ngrok URL is assigned.

Important:

- ngrok URLs change
- if the URL changes, update Unity before rebuilding

### 5. Build and run

1. Save the scene.
2. Use `Build And Run`.
3. Put the headset on and keep the app focused.
4. Wait for passthrough permission and WebRTC connection.

### 6. Basic headset checks

- `normal view` should look like native passthrough
- `return view (flat)` should show the raw returned Decart frame
- `return view (camera-plane debug)` should use passthrough camera pose + FOV plane mapping
- `return view (curved)` should use the curved cylinder path and fill the view

## Unity scene notes

Open:

- `Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity`

Important runtime behavior:

- the Decart-style path now drives the returned frame through the WebRTC return texture
- `flat` is the raw returned frame reference
- `camera-plane` is the PI-style pose/FOV benchmark
- `curved` is the immersive wrapped-view benchmark

## If it fails

### No connection to laptop

Check:

- the `wss://...` URL is current
- ngrok is still running
- the laptop server is running on port `3000`

### Connection opens but no returned video

Check:

- laptop server logs show WebRTC offer/answer activity
- the headset app stayed foregrounded
- passthrough started successfully

### Quality looks unchanged after a settings bump

Remember:

- transport changes apply on a fresh connection
- quit the Quest app fully
- rebuild / relaunch so the new WebRTC session negotiates with the updated settings

## Shutdown / cleanup sequence

When you are done for the day:

1. Quit the app on the Quest.
2. Stop the laptop server terminal with `Ctrl+C`.
3. Stop the ngrok terminal with `Ctrl+C`.

Optional quick verification:

```bash
lsof -nP -iTCP:3000 -sTCP:LISTEN
```

If nothing prints, the laptop server is no longer listening.

The latest Codex cleanup verified that both of these were stopped:

- the local QuestVisionStream server on port `3000`
- the ngrok tunnel forwarding port `3000`

## Files involved

- Unity Decart bridge:
  - `/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/DecartStylePassthroughStreamer.cs`
- Returned-view logic:
  - `/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/QuestVisionStreamEvents.cs`
- Curved / camera-plane renderer:
  - `/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs`
- Decart WebRTC package:
  - `/Users/tyleryu/Repos/Decart-XR/DecartAI-Quest-Unity/LocalPackages/com.firedragongamestudio.simplewebrtc/Runtime/Scripts/Connections/WebRTCConnection.cs`
- Laptop launcher:
  - `/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/laptop/QuestVisionStreamServer/server.py`
