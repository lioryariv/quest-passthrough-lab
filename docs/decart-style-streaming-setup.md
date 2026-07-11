# Decart-Style Streaming Setup

This guide switches the Quest send path from the current Android plugin path to the new Decart-style Unity WebRTC path while keeping the same laptop server and ngrok flow you already use.

## What this changes

- Old path:
  - Quest passthrough `WebCamTexture`
  - QuestVisionStream Android plugin
  - laptop server
- New path:
  - Quest passthrough `WebCamTexture`
  - Unity camera renders that texture onto a quad
  - Decart `SimpleWebRTC` / Unity WebRTC captures that camera
  - laptop server

This is an alternate path for testing quality. It does not delete the old one.

## Before you open Unity

- Make sure `/Users/tyleryu/Repos/Decart-XR` still exists at that exact path.
- The TRI project now references Decart's local packages directly from that repo.
- Start from your existing working laptop + ngrok setup.

## Laptop server

Run the laptop server with VP8, since the Decart path prefers VP8:

```bash
cd /Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/laptop/QuestVisionStreamServer
python server.py --processor identity --return-mode frames --return-video-path webrtc --webrtc-video-codec vp8
```

If you want detections drawn into the returned stream:

```bash
python server.py --processor yolo --return-mode both --return-video-path webrtc --webrtc-video-codec vp8
```

Keep ngrok running exactly the same way you already do, and keep using the `wss://...` forwarding URL.

## Unity import

Open:

- `/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project`

Unity should re-import because the manifest changed.

Expected new packages:

- `com.unity.webrtc`
- `com.endel.nativewebsocket`
- `com.firedragongamestudio.simplewebrtc`

If Unity asks to restart after package import, let it restart.

## Scene to edit

Open:

- `Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity`

There is already a `PCAVideoStreamer` object in this scene. That is your old streaming path.

## Recommended testing setup

Do not delete the old setup yet.

Instead:

1. Duplicate the existing `PCAVideoStreamer` GameObject in the hierarchy.
2. Rename the duplicate to `DecartStyleStreamer`.
3. Disable the original `PCAVideoStreamer` GameObject.
4. On the duplicate, remove the `PCAVideoStreamer` component.
5. Leave the `QuestVisionStreamEvents` component alone if it is still attached. It will not hurt anything, but it is not the main returned-video path for this test.

## Add the Decart path components

On the `DecartStyleStreamer` GameObject:

1. Add component:
   - `SimpleWebRTC.WebRTCConnection`
2. Add component:
   - `QuestVisionStream.DecartStylePassthroughStreamer`

## Configure `DecartStylePassthroughStreamer`

Set these fields:

- `Passthrough Camera Manager`
  - drag the `WebCamTextureManagerPrefab` instance from the scene into this field
- `Web Rtc Connection`
  - drag the `WebRTCConnection` component on the same GameObject into this field
- `Signaling Server Url`
  - paste your live ngrok `wss://...` URL
- `Stream Resolution`
  - start with `1280 x 720`
- `Auto Connect`
  - enabled

You can leave `Local Preview Raw Image` empty for now.

You can leave `Streaming Camera` and `Capture Renderer` empty.
The script will create them automatically at runtime.

## Configure `WebRTCConnection`

Set these values on the `WebRTCConnection` component:

- `Use Custom Web Socket Endpoint`
  - enabled if Unity shows it
- `Custom Web Socket Endpoint`
  - same ngrok `wss://...` URL
- `Is Video Audio Sender`
  - enabled
- `Is Video Audio Receiver`
  - enabled
- `Show Logs`
  - enabled
- `Prefer VP8 Codec`
  - enabled
- `Video Min Bitrate Bps`
  - `1000000`
- `Video Max Bitrate Bps`
  - `4000000`
- `Video Max Framerate`
  - `30`
- `Video Resolution`
  - `1280 x 720`

Do not worry if some of these fields are already being set by `DecartStylePassthroughStreamer` at runtime.

## Important scene behavior

The Decart-style path does not use the QuestVisionStream Android plugin to receive returned video.

Instead:

- `WebRTCConnection` will auto-create a world-space receiving canvas if none is assigned
- the returned video should show up in front of the camera automatically

So for the first test:

- do not expect the old `QuestVisionStreamEvents` returned-frame surface to be the thing showing the returned video
- expect a new flat world-space canvas created by `SimpleWebRTC`

## Build and run

1. Save the scene.
2. Build and run to Quest.
3. Wait for passthrough permission and camera startup.
4. Watch the laptop server log for:
   - Quest connected
   - Offer
   - Answer
   - video track logs

## What success looks like

On the laptop:

- you see WebRTC offer/answer complete
- you see inbound video track logs
- processing starts

On the headset:

- passthrough starts
- a flat returned-video panel appears in front of you

## If it fails

### Unity compile errors after import

Likely cause:

- `com.unity.webrtc` did not import cleanly yet

Try:

- let Unity finish importing
- restart Unity once

### No connection to laptop

Check:

- the `wss://...` URL is current
- ngrok is still running
- the laptop server is running with `--webrtc-video-codec vp8`

### Connection opens but no returned video

Check:

- laptop server logs show `Track: video`
- laptop server logs show `Processing started`
- Unity inspector has both sender and receiver enabled on `WebRTCConnection`

### Bad performance

Back off to:

- `960 x 540`
- then `640 x 360`

before deciding the path is broken.

## A/B testing plan

To compare the old path vs the Decart path:

1. Test old `PCAVideoStreamer` with your current known-good setup.
2. Disable old object, enable `DecartStyleStreamer`.
3. Rebuild and compare:
   - clarity
   - latency
   - stability
   - frame rate

## Files involved

- Unity Decart bridge:
  - `/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/DecartStylePassthroughStreamer.cs`
- Decart WebRTC package:
  - `/Users/tyleryu/Repos/Decart-XR/DecartAI-Quest-Unity/LocalPackages/com.firedragongamestudio.simplewebrtc/Runtime/Scripts/Connections/WebRTCConnection.cs`
- Laptop signaling/server:
  - `/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/laptop/QuestVisionStreamServer/webrtc_server.py`
- Laptop launcher:
  - `/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/laptop/QuestVisionStreamServer/server.py`
