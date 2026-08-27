# Quest Passthrough Lab: Current Status

**Last verified against the repository:** 2026-08-27
**Supported runtime:** Decart-style Unity WebRTC sender  
**Primary test scene:** `Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity`

## What this project is now

This is a Quest 3 intercepted-passthrough research prototype. The headset
captures passthrough camera frames, sends them to a laptop for processing, and
renders the returned video or metadata back in Unity.

## PI project goals

1. Build a low-latency closed loop: capture Quest passthrough camera frames,
   process them off-device, and return frames or a compact intermediate
   representation to the headset. The first transport objective is to remove
   Wi-Fi and public-tunnel dependence with a wired USB path.
2. Determine whether returned transformed imagery, or an upstream
   representation plus calibrated rendering, can reconstruct a view that is
   perceptually close to native passthrough. The long-term target is a
   transformed-passthrough AR experience, including diffusion conditioned on
   passthrough camera frames and transformed outputs.

The second goal is an image-quality and geometry problem, not a claim that an
app can replace Meta's privileged native compositor. Native passthrough remains
the reference view; stereo capture, camera calibration, depth, reprojection,
and display latency are the main variables that can narrow the gap.

```text
Quest camera
  -> Unity private capture camera
  -> Unity WebRTC video track
  -> laptop Python processor
  -> WebRTC return video track and/or detections
  -> Unity display mode
```

The project is not an implementation of native passthrough replacement. The
native `Normal` view remains the reference. Returned views are custom research
views with additional transport, processing, latency, resolution, and display
geometry costs.

## Supported path

- Unity sender: `DecartStylePassthroughStreamer`
- Laptop server: `laptop/QuestVisionStreamServer/server.py`
- Signaling: secure `wss://` URL, normally supplied by an ngrok TLS tunnel
- Preferred return path: WebRTC return video track
- First benchmark view: `return view (flat)`
- Current tested send target: roughly `640x360 @ 15 FPS`
- Main exploratory display modes: flat, curved, camera-plane aligned,
  world-aware, and depth-warped returned views

Use `docs/tri-questvisionstream-runbook.md` for the shortest repeatable test.

## Transport options

- **Wi-Fi / WebRTC (existing default):** `DecartStylePassthroughStreamer` uses
  the secure signaling and WebRTC return-track workflow in
  `tri-questvisionstream-runbook.md`.
- **USB / ADB reverse (wired baseline):** `UsbAdbPassthroughStreamer` sends
  JPEG frames through a device-local WebSocket forwarded to the Mac over USB.
  Use `usb-adb-transport.md`; it removes Wi-Fi, ngrok, and WebRTC from the
  transport experiment while retaining the native Quest Android camera app.

### Deferred: Windows Passthrough over Link

Passthrough over Link is a useful future comparison, not the current path. It
requires a physical Windows host and is documented as a developer-only workflow
whose visual/performance behavior differs from a native Quest app. The current
Unity documentation also says GPU camera-image acquisition is unsupported over
Quest Link. Without a Windows host, the Mac-native USB ADB path gives us a
controlled wired baseline now. Revisit Link only for a focused raw-CPU-image
and end-to-end-latency comparison on lab hardware.

## What is demonstrated

- Quest pairing and Unity deployment work.
- Passthrough camera access works in the TRI project.
- Frames leave the headset and reach the laptop.
- Laptop processors work for identity, edge, and YOLO-style processing.
- Returned video reaches Unity and can be displayed in multiple modes.
- Runtime processor-control messages and returned-video readiness are exposed
  to the Unity overlay.
- The wired JPEG baseline is stable at `768x768`, JPEG quality `95`, target
  `15 FPS`: a recent identity run returned all frames at about `13.8–13.9 FPS`
  and `17 Mbps` in each direction. The next investigation is calibrated
  return-frame reconstruction, not transport throughput.

## What is not proven yet

- Returned view quality is not equivalent to native passthrough.
- A returned RGB frame has a smaller/different physical-camera view than the
  headset display and is mono, so edge coverage, stereo, and motion parallax
  remain open reconstruction problems. The curved-return mode now begins as a
  calibrated bend of the camera-correct plane; coverage expansion is an
  explicit, measurable tradeoff rather than a hidden default.
- The current research loop intentionally remains mono. Local PCA stereo looked
  smooth and a brief paired identity return looked reasonable, but no clear
  benefit justified doubling transport and eventual full-frame diffusion work.
- Depth-warped rendering used coarse raycast-driven geometry rather than a
  synchronized per-pixel depth map and produced unstable artifacts. It is not
  part of the primary viewer.
- A stable, low-latency diffusion backend is not yet a normal local runtime.
- The setup still depends on manually refreshing an ephemeral signaling URL.

## Current research direction

Keep the mono JPEG loop as the reproducible capture/transport baseline. H.264,
environment-depth reconstruction, stereo/PCA, and intrinsics-only projection
were explored and are deferred or rejected in their tested forms. Focus next
on the full-frame processing/diffusion objective and measure it against this
stable baseline. See `attempted-approaches-and-lessons.md` before reopening an
architecture experiment.

## Planned dependency review

Before changing package versions, conduct a separate, evidence-based review of
the current Unity 6, Meta OpenXR, Meta XR SDK, WebRTC, and NativeWebSocket
releases. For each candidate update, record Quest/Unity compatibility, the
specific capability or bug fix relevant to passthrough, wired transport, or
latency, required migration work, and a rollback plan. Do this only after the
Wi-Fi and USB baselines are measured; do not perform a broad upgrade merely
because a package is newer.

## Obstacles worth preserving

The implementation history contains useful failure modes, especially:

- disk pressure blocked Unity package installation during initial setup;
- Unity build success did not guarantee runtime success;
- a broken passthrough-manager script reference prevented camera startup;
- missing Android runtime artifacts caused plugin class-loading failures;
- stale builds, headset focus loss, and expired ngrok URLs produced misleading
  connection failures;
- returned views remain softer and less spatially faithful than native passthrough.

These belong in the engineering history, not in the operator runbook.

## Documentation map

- `README.md` — project entry point and doc map
- `attempted-approaches-and-lessons.md` — negative results, deferred branches,
  and retained reconstruction lessons
- `docs/tri-questvisionstream-runbook.md` — current five-minute operator test
- `docs/STATUS.md` — current architecture, verified state, and open questions
- `docs/engineering-tracker.md` — implementation attempts, decisions, and
  technical obstacles
- `docs/pi-objectives-tracker.md` — research/PI questions and evidence plan
- `docs/curved-return-view-tuning-guide.md` — tuning the experimental curved view
- `docs/decart-style-streaming-setup.md` — detailed current streaming setup
- `docs/wired-pipeline-options.md` — measured wired pipeline, bottlenecks, and
  replacement architecture options
- `docs/diffusion-poc.md` — diffusion experiment and GPU-worker details
- `docs/project-code-learning-guide.md` — guided tour of the current code
- `docs/questvisionstream-integration.md` — historical integration details
- `docs/unity-phase-1-quest-setup.md` — historical Unity/Quest bring-up
- `docs/beginner-step-by-step.md` — historical pre-working-stack onboarding
- `docs/pi-work-log-2026-07-07-to-2026-07-11.md` — dated work log
