# Quest Passthrough Lab Code Learning Guide

## Current Reality

The active headset sender is `DecartStylePassthroughStreamer`. The older
`PCAVideoStreamer` Android-plugin sender was removed on 2026-07-19. There is
now one supported outbound path:

```text
Quest passthrough WebCamTexture
  -> Decart capture quad and private Unity Camera
  -> Unity WebRTC video track
  -> laptop server and chosen processor
  -> WebRTC return video track
  -> SimpleWebRTC RawImage texture
  -> QuestVisionStreamEvents display mode
```

This is still an app-rendered returned view, not Meta's native passthrough
compositor. Normal view remains the latency and image-quality reference.

## Part 1: Follow One Frame

Expected time: 20 minutes.

1. In Unity, open `Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity`.
2. Select `DecartPassthroughStreamer` in the Hierarchy.
3. In the Inspector, open `DecartStylePassthroughStreamer.cs`.
4. Read these methods in order:
   - `Start()` waits for the Meta `WebCamTexture` to provide real pixels.
   - `EnsureCaptureBridge()` creates an invisible capture-only quad and camera.
   - `ConfigureWebRtcConnection()` supplies signaling URL, resolution, bitrate, and FPS.
   - `BindReturnedFrameDisplay()` gives SimpleWebRTC the Unity `RawImage` it should update.
   - `Update()` notices a new returned texture and forwards it to the display coordinator.
5. Open `QuestVisionStreamEvents.cs` and read `NotifyExternalReturnedFrame()`.

The main idea: the Decart sender does **not** copy passthrough pixels into a
custom Android plugin. It lets Unity WebRTC capture a dedicated Unity camera.
That is simpler, supported by the active scene, and is the only path we should
optimize going forward.

### Part 1 Review Notes

- The current sender stays on the GPU through the capture camera and Unity WebRTC.
  It does not use the retired CPU/JNI byte-array path.
- The capture quad is not a user-visible display. It is two GPU triangles that
  give Unity WebRTC's camera-capture API a controlled, aspect-preserving source.
- Unity WebRTC also supports a direct `VideoStreamTrack(Texture)`, but that track
  uses the source texture's native dimensions. Replacing the camera bridge would
  require a separate GPU-blit benchmark to retain fixed output resolution safely.
- Reconnect cleanup now retires old WebRTC senders and capture tracks. Previously,
  the Decart package's `RemoveVideoTrack()` implementation was empty.
- The sender now times out with a clear camera-permission error instead of waiting
  forever for passthrough initialization.

## What Each Component Owns

| Component | Responsibility | Do not use it for |
| --- | --- | --- |
| `WebCamTextureManager` | Opens Meta's passthrough camera texture | Networking or returned-frame presentation |
| `DecartStylePassthroughStreamer` | Converts the camera texture into one outbound WebRTC stream | World-space reprojection |
| `WebRTCConnection` | Creates the WebRTC peer connection and captures the private streaming camera | Computer-vision processing |
| `server.py` | Starts signaling, selects processor, owns server settings | Unity display layout |
| `video_processor.py` | Runs identity, edge, YOLO, or another processor | WebRTC setup |
| `QuestVisionStreamEvents` | Shows the returned SimpleWebRTC texture and controls view modes | Camera capture |

## Key Files

- Headset sender: `unity/TRI_Project/Assets/QuestVisionStream/Scripts/DecartStylePassthroughStreamer.cs`
- Returned-frame coordinator: `unity/TRI_Project/Assets/QuestVisionStream/Scripts/QuestVisionStreamEvents.cs`
- Decart WebRTC implementation: `../Decart-XR/DecartAI-Quest-Unity/LocalPackages/com.firedragongamestudio.simplewebrtc/Runtime/Scripts/Connections/WebRTCConnection.cs`
- Laptop entry point: `laptop/QuestVisionStreamServer/server.py`
- Laptop processing: `laptop/QuestVisionStreamServer/video_processor.py`
- Pluggable processors: `laptop/QuestVisionStreamServer/processors/`

## Settings You Can Safely Tune

On `DecartPassthroughStreamer`:

- `streamResolution`: output size sent to the laptop. Higher values cost more bandwidth and encode work.
- `videoMinBitrateBps` and `videoMaxBitrateBps`: allowed encoder bitrate range.
- `videoMaxFramerate`: upper bound for outbound capture rate.
- `preservePassthroughAspect`: avoids stretching the camera feed to a mismatched shape.
- `flipReceivedVideoVertically`: only fixes an upside-down returned image.

Do not tune returned-view geometry while evaluating transport quality. Use Flat
return view for quality tests; it separates codec/transport loss from curved,
camera-correct, or depth-projection distortion.

## Part 2: Unity Scene Wiring

Expected time: 15 minutes.

1. Open `Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity`.
2. Find `WebCamTextureManagerPrefab`; it owns the live Meta camera texture.
3. Find `DecartPassthroughStreamer`; it owns the active sender, `WebRTCConnection`, and returned-frame coordinator.
4. Treat `WorldAwareReturnedFrameRenderer` and `StereoPassthroughRoot` as separate experiments, not transport dependencies.

Important current scene setting: `WebCamTextureManagerPrefab` explicitly requests
`1280x960` (4:3). This is a tested camera-source contract; the Decart sender then
applies its own explicit outbound cap. Do not use `0x0` for a benchmark: Meta's
current guidance says it selects the highest supported configuration, which can
change aspect ratio across Horizon OS versions. Treat `1280x1280` as a separate,
explicit wider-vertical-FOV experiment.

## Part 3: Read the Laptop Half

Expected time: 15 minutes.

1. Open `laptop/QuestVisionStreamServer/server.py`.
2. Find the argument parsing for `--processor`, `--return-mode`, and `--webrtc-video-codec`.
3. Open `video_processor.py` and find the inbound-frame loop.
4. Compare `processors/identity_processor.py` with `processors/edge_processor.py`.

The processor contract is intentionally separate from transport. A new CV model
should become a processor module, not another headset sender.

## Part 4: Follow the Return Track

Expected time: 15 minutes.

1. Open `WebRTCManager.cs` in the local `SimpleWebRTC` package and find
   `pc.OnTrack`.
2. Follow `video.OnVideoReceived` to see Unity WebRTC assign its decoded
   texture to the configured `RawImage`.
3. Open `DecartStylePassthroughStreamer.cs` and find
   `HandleRemoteVideoFrame()`.
4. Open `QuestVisionStreamEvents.cs` and find
   `NotifyExternalReturnedFrame()`.

The return video texture normally updates in place. It is not a newly allocated
`Texture2D` each frame. The active implementation forwards every decoded-frame
notification for accurate receive FPS and frame-age diagnostics, but only
updates Unity layout when texture dimensions actually change.

## Part 5: Separate Display Geometry From Transport

Expected time: 15 minutes.

Open `WorldAwareReturnedFrameRenderer.cs`. It uses the same returned texture as
Flat mode but maps it to a different Unity mesh:

- Flat: the `RawImage` is the visual surface.
- Camera-plane: camera intrinsics and extrinsics place the texture on a plane.
- Camera-curved: the same calibrated image rays are bent onto a fixed cylinder.
- Full-view shell: the experimental mode that can move mesh vertices toward
  environment-raycast hits.

The headset toggle now exposes the full-view shell as **depth-warped return**.
It appears after camera-curved return and before depth-map debug. This keeps the
fixed-cylinder and depth-warp experiments separate.

Important: camera-curved is **not** per-pixel depth reprojection. Its raycasts
currently provide diagnostics; they do not move the cylinder vertices. It can
provide a wider, more comfortable presentation, but it cannot reproduce native
passthrough or solve occlusion/parallax by itself.

## Checks Before Changing Code

1. Confirm the scene has exactly one `DecartPassthroughStreamer` component.
2. Confirm the server is launched with the codec configured in the `WebRTCConnection` prefab settings (currently VP8).
3. Test `identity` in Flat return view before blaming a new processor for a visual problem.
4. Record source size, return size, receive FPS, and frame age from the headset overlay.

## Questions You Should Now Be Able To Answer

- Which code captures the Quest passthrough texture? `WebCamTextureManager`.
- Which code sends it to the laptop? `DecartStylePassthroughStreamer` plus `WebRTCConnection`.
- Which code receives the return track? `SimpleWebRTC`, writing to the `RawImage` configured by `BindReturnedFrameDisplay()`.
- Which code chooses Flat, Curved, or other display modes? `QuestVisionStreamEvents` and the renderer components it enables.
- Why is normal view clearer? It stays inside Meta's native headset pipeline; return view pays for encode, Wi-Fi, decode, and Unity rendering.
