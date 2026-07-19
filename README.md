# Quest Passthrough Lab

Working Quest 3 passthrough-camera -> laptop processing prototype.

## Start from zero

If someone is brand new, teach it in this order:

1. Install the Meta Horizon app on their phone.
2. Turn on Developer Mode for the Quest in that app.
3. Install Unity Hub on the Mac.
4. Install Unity `6000.4.10f1` with Android Build Support, Android SDK/NDK, and OpenJDK.
5. Install Meta Quest Developer Hub on the Mac if available.
6. Plug the headset into the Mac with USB-C and accept the USB debugging prompt in-headset.
7. Open `unity/TRI_Project` in Unity and wait for imports to finish.
8. Switch to the `Meta Quest` build profile.
9. Open `Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity`.
10. Start the laptop server in `laptop/QuestVisionStreamServer`.
11. Start ngrok and copy the `https://...` forwarding URL as `wss://...` into Unity.
12. Use `Build And Run` to install the app onto the Quest.
13. First smoke test: `python server.py --processor identity --return-mode frames --return-video-path webrtc`.
14. Then try `edge`, then `yolo --return-mode both --return-video-path webrtc`.

If the person gets stuck, the usual failure points are:

- headset not authorized in `adb devices`
- wrong or stale `wss://` URL
- laptop server not running before the headset app connects
- Unity still waiting for passthrough camera permission or initialization

The current validated path is:

1. Quest passthrough camera frames in `unity/TRI_Project`
2. Decart-style Unity WebRTC bridge on-device
3. laptop-side Python server in `laptop/QuestVisionStreamServer`
4. secure `wss://` signaling via ngrok or another TLS tunnel
5. detections and/or returned frames sent back to Unity on the headset
6. preferred returned-frame path is the WebRTC return video track

Current working server configuration:

- Python env: `/Users/tyleryu/miniconda3/envs/questvisionstream`
- Python version: `3.10.x`
- Laptop server launch for identity return-view testing: `python server.py --processor identity --return-mode frames --return-video-path webrtc`
- Current stable benchmark target on Quest send path: `640x360 @ 15 FPS`
- Laptop server launch for high-fidelity flat benchmark testing: `python server.py --processor identity --return-mode frames --return-video-path data --data-channel-frame-transport binary --return-format png --return-max-width 1280`
- Laptop server launch for boxed frames: `python server.py --processor yolo --return-mode frames --return-video-path webrtc --return-max-width 1280 --jpeg-quality 85`
- Laptop server launch for labels plus frames: `python server.py --processor yolo --return-mode both --return-video-path webrtc --return-max-width 1280 --jpeg-quality 85`
- Unity receives returned video frames through `QuestVisionStreamEvents.OnServerMessage`
- Bounding boxes only appear in the returned video when the server is running YOLO or another detector that draws onto the frame
- `--return-mode frames` suppresses the separate detections JSON payload
- `--return-mode both` sends both the returned frame and the detections JSON payload
- `--data-channel-frame-transport binary` sends returned frame bytes directly over the data channel instead of base64 JSON, which is useful for flat-view quality benchmarking
- The Quest app now distinguishes between outbound capture starting and returned-video actually becoming ready
- The laptop server now supports runtime processor switching over the existing data channel
- `QuestVisionStreamEvents` can optionally emulate the Decart-style A/B runtime cycling flow once returned video is live

Active Decart-style path:

- `TRI_Project` now references Decart's `SimpleWebRTC` and `NativeWebSocket` packages directly from `/Users/tyleryu/Repos/Decart-XR`
- `DecartStylePassthroughStreamer` is the active and only supported sender; the Android QuestVisionStream plugin path was retired on 2026-07-19
- For this path, start the laptop server with `--webrtc-video-codec vp8` to better match Decart's codec preference

If you only see passthrough video in Unity, verify:

- the `DecartPassthroughStreamer` signaling URL is the current `wss://...` ngrok host
- the headset scene is using `DisplayMode.ReturnedFrames`
- the server is running from the `questvisionstream` conda env, not the system `python3`

## Decart-inspired upgrades in TRI

- Returned-video readiness is now a first-class Quest event through `QuestVisionStreamEvents.onReturnedVideoReady`
- The Quest overlay can show the active laptop processor, and the Quest can request processor state at runtime
- The laptop server can switch processors without restarting when it receives a control payload such as:
  - `{"type":"control","action":"set_processor","processor":"edge"}`
  - `{"type":"control","action":"get_processor_state"}`
- Optional Quest-side A/B processor cycling is available in `QuestVisionStreamEvents` by enabling `allowQuestProcessorCycling`
- The laptop server now accepts both QuestVisionStream-style `candidate` signaling messages and Decart-style `ice-candidate` signaling messages

## Workspace

- `unity/` -> headset Unity project (`TRI_Project`)
- `laptop/` -> laptop-side QuestVisionStream server copy
- `docs/` -> setup notes and current runbooks
- `external/` -> validated upstream/fork references used during bring-up

## Current status

- `external/Unity-QuestVisionStream` was fixed and validated first
- the working QuestVisionStream integration was then synced into `unity/TRI_Project`
- TRI now works end-to-end after fixing:
  - Android build/export issues
  - broken `WebCamTextureManagerPrefab` script reference
  - missing runtime Android plugin jar in TRI

## Start here

- Code learning guide:
  - `docs/project-code-learning-guide.md`
- Current operator runbook:
  - `docs/tri-questvisionstream-runbook.md`
- Current PI tracker:
  - `docs/pi-objectives-tracker.md`
- Current engineering tracker:
  - `docs/engineering-tracker.md`
- Curved return-view tuning guide:
  - `docs/curved-return-view-tuning-guide.md`
- Integration / architecture notes:
  - `docs/questvisionstream-integration.md`
- Historical Quest setup doc:
  - `docs/unity-phase-1-quest-setup.md`
- Frame-return upgrade notes:
  - `docs/beginner-step-by-step.md`

## Notes

- All paths in this repo's docs are relative to the repo root. Run commands from
  the directory where you cloned this repo.
- A wiki tracker was historically kept outside this repo on the original
  operator's machine (`<knowledge-base>/projects/meta-quest-passthrough/quest-passthrough-project.md`);
  it is not part of this checkout.
- Main repo pushed state: `3bb18c0`
- External working QuestVisionStream commit: `0666369`
