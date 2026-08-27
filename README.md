# Quest Passthrough Lab

Working Quest 3 passthrough-camera -> laptop processing prototype.

## Start here

For the current working system, read these in order:

1. `docs/STATUS.md` — what is supported and what remains unproven.
2. `docs/attempted-approaches-and-lessons.md` — negative results and retained
   reconstruction lessons.
3. `docs/tri-questvisionstream-runbook.md` — the current operator test.
4. `docs/project-code-learning-guide.md` — how the active path is wired.

For first-time Unity or headset setup, use the historical guide:

- `docs/unity-phase-1-quest-setup.md`

The validated architecture is:

1. Quest passthrough camera frames in `unity/TRI_Project`
2. Decart-style Unity WebRTC bridge on-device
3. laptop-side Python server in `laptop/QuestVisionStreamServer`
4. secure `wss://` signaling via ngrok or another TLS tunnel
5. detections and/or returned frames sent back to Unity on the headset
6. preferred returned-frame path is the WebRTC return video track

Current working server configuration:

- Python environment: use a project environment with Python `3.10.x`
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

- `TRI_Project` references Decart's `SimpleWebRTC` and `NativeWebSocket` through
  local package paths. Update those paths in `Packages/manifest.json` to match
  the checkout on the host machine, or replace them with pinned package sources.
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

## Documentation map

See `docs/README.md` for the complete map. The two living trackers are:

- `docs/engineering-tracker.md` for implementation history and technical decisions.
- `docs/pi-objectives-tracker.md` for research questions and evidence.

## Notes

- All paths in this repo's docs are relative to the repo root. Run commands from
  the directory where you cloned this repo.
- A wiki tracker was historically kept outside this repo on the original
  operator's machine (`<knowledge-base>/projects/meta-quest-passthrough/quest-passthrough-project.md`);
  it is not part of this checkout.
- The latest local repository commit when this status was checked was
  `5553ad9` (`local diffusion wip`, 2026-07-20).
- `0666369` is retained as the historical external QuestVisionStream fix
  reference, not as the current TRI runtime source.
