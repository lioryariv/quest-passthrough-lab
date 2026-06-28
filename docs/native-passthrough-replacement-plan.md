# Native Passthrough Replacement Plan

Design note for pursuing the PI request: process Quest passthrough frames off-headset, then return a transformed full-frame view that is as visually aligned with native Quest passthrough as possible.

This note is intentionally honest about what is already implemented, what public Meta APIs appear to support, and what is still a research risk.

## TLDR

- Current repo path:
  - Quest captures passthrough camera frames.
  - Frames go to the laptop for processing.
  - Processed frames come back to Unity and are displayed there.
- PI target:
  - full-frame effects like edge detection and eventually diffusion,
  - with the result visually aligned with the real world as if it were native passthrough.
- Main risk:
  - public Meta APIs appear to support camera access, calibration, pose, and aligned overlays,
  - but may not expose a supported path to replace the true native passthrough compositor with arbitrary processed pixels.

So the project should proceed in two tracks:

1. **Feasibility track**
   - answer whether public APIs can drive the user-facing passthrough view itself.
2. **Engineering track**
   - keep the laptop loop,
   - improve the current returned-frame display path,
   - measure alignment, latency, and distortion,
   - then make a hard go / no-go call.

## Current Repo Truth

### What the repo does now

- `PCAVideoStreamer` in [`unity/TRI_Project/Assets/QuestVisionStream/Scripts/PCAVideoStreamer.cs`](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/PCAVideoStreamer.cs)
  - reads passthrough camera frames through `WebCamTextureManager`,
  - downsamples / reformats them,
  - sends them through the QuestVisionStream bridge to the laptop.
- `QuestVisionStreamEvents` in [`unity/TRI_Project/Assets/QuestVisionStream/Scripts/QuestVisionStreamEvents.cs`](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/QuestVisionStreamEvents.cs)
  - receives returned JSON messages from the laptop,
  - decodes returned JPEG frames,
  - displays them using a Unity `RawImage` canvas in front of the user.
- The laptop processor path already supports full-frame transforms:
  - `identity`
  - `edge`
  - `yolo`
  - future processors can fit the same abstraction

### Why this is not native passthrough

- The current returned frame is rendered by Unity as app content.
- Native Quest passthrough is rendered by Meta's internal passthrough / compositor pipeline.
- Those are not the same thing:
  - the current path inherits Unity display latency,
  - it uses a returned monocular image,
  - it does not automatically inherit Meta's view-dependent reprojection,
  - it does not guarantee eye-correct alignment for near objects.

In short: the current path is a valid debug and research path, but it is not proof of native-view replacement.

## Existing Meta Assets Already in This Repo

These are the most relevant building blocks already present in `unity/TRI_Project`:

- `WebCamTextureManager`
  - current camera-access manager used by the repo
- `PassthroughCameraUtils`
  - exposes camera intrinsics, supported resolutions, camera ID lookup, world pose at a given time, and camera-to-world ray helpers
- `CameraToWorld` sample scene
  - shows how Meta intends developers to map image coordinates to 3D world coordinates
- `MRUK` support in project setup
  - already included as part of the Quest / mixed reality package stack

Relevant local assets:

- [`Assets/_ExternalAssets/PassthroughCameraApiSamples/PassthroughCamera/Scripts/PassthroughCameraUtils.cs`](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/_ExternalAssets/PassthroughCameraApiSamples/PassthroughCamera/Scripts/PassthroughCameraUtils.cs)
- [`Assets/_ExternalAssets/PassthroughCameraApiSamples/CameraToWorld/CameraToWorld.unity`](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/_ExternalAssets/PassthroughCameraApiSamples/CameraToWorld/CameraToWorld.unity)
- [`Assets/_ExternalAssets/PassthroughCameraApiSamples/PassthroughCamera/Scripts/WebCamTextureManager.cs`](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/_ExternalAssets/PassthroughCameraApiSamples/PassthroughCamera/Scripts/WebCamTextureManager.cs)

## Public API View

### APIs to use for the investigation

- **Passthrough Camera API**
  - purpose: frame access, timestamps, camera pose, intrinsics, extrinsics, supported resolutions
  - role in this project: the source of truth for the camera stream and calibration data
- **PassthroughCameraUtils / CameraToWorld**
  - purpose: convert image-space points into world rays and recover camera pose
  - role in this project: the measurement and alignment toolbox
- **MRUK**
  - purpose: scene understanding and world anchoring
  - role in this project: fallback plan if the platform only supports native passthrough plus aligned overlays

### Working assumption

Default assumption for planning:

- public APIs likely support:
  - camera frame access,
  - pose / intrinsics / extrinsics,
  - image-to-world alignment work,
  - native passthrough plus overlays,
- but **do not yet clearly guarantee** a supported path to inject arbitrary laptop-processed frames into the same proprietary native passthrough compositor used by Quest system passthrough.

This must be verified explicitly before promising the PI a true native-path processed view.

## Phase Plan

### Phase A - Feasibility Audit

Goal:
- determine whether public Meta APIs expose a supported path for replacing the user-facing passthrough view with processed pixels.

Outputs:
- a yes / no / unknown table with evidence,
- a list of public APIs actually available in the current Unity + Meta stack,
- a clear statement of whether the repo should pursue:
  - native-path replacement,
  - best-effort custom processed-view mode,
  - or native passthrough plus overlays.

Questions to answer:

1. Can a developer inject arbitrary processed frames into the true native passthrough compositor using public APIs?
2. If not, can a Unity app reproduce enough of the native behavior to be acceptable for research?
3. What alignment limitations remain even if the frame display looks visually close?

Decision rule:

- If native compositor injection is unsupported or undocumented in public APIs, treat it as a platform limitation, not an engineering bug.

### Phase B - Best-Achievable Prototype

Goal:
- preserve the laptop loop while improving the display path from "debug return canvas" toward the closest achievable processed-view mode.

Required work:

1. Baseline the current path with `identity`.
2. Measure current alignment error and latency.
3. Replace the most naive display assumptions with a more controlled display path:
   - head-locked placement experiments,
   - reprojection-aware experiments where possible,
   - measured rather than subjective tuning.
4. Re-run the same measurements with:
   - `edge`
   - `yolo`
   - a heavier placeholder processor if useful

Important constraint:

- Do not redesign transport until measurements show the current transport is the bottleneck.
- The current server abstraction should stay intact while the measurement work happens.

### Phase C - Decision Branch

If Phase A says **native replacement is publicly supported**:
- implement that path and document the exact supported API flow.

If Phase A says **native replacement is not publicly supported**:
- document the hard limitation,
- choose between:
  - **native passthrough + perfectly aligned 3D overlays**, or
  - **custom processed-view mode** that is explicitly not equivalent to native passthrough.

This branch must be written down clearly for the PI so the project goal does not drift into impossible expectations.

## Current Display Path vs Target Display Path

### Current display path

1. Quest passthrough camera frame is read through `WebCamTexture`.
2. Frame is sent to the laptop.
3. Laptop processes the image.
4. Laptop returns a JPEG-encoded frame over the existing message path.
5. Unity decodes the JPEG and displays it in a `RawImage`.

Benefits:
- already works,
- supports full-frame effects,
- easy to iterate on processors.

Limitations:
- additional compression,
- Unity decode and display overhead,
- unclear stereo correctness,
- likely mismatch between camera viewpoint and perceived eye viewpoint,
- no proof that this matches native passthrough behavior.

### Target display path

Desired outcome:
- user sees a full-frame processed view that behaves as close as possible to native passthrough during head motion and near-field interaction.

Research question:
- can this target be reached through public APIs,
- or only approximated through a custom Unity display mode?

## Measurement Plan

All experiments should record numbers, not only impressions.

### Metrics

- **Pixel/world alignment error**
  - compare visible transformed edges or landmarks against a physical calibration target
- **Motion-to-photon latency**
  - end-to-end latency from observed world motion to updated processed display
- **Head-motion drift**
  - does the processed image "swim" or shear during head turns?
- **Near-field distortion**
  - are close objects more misaligned than far objects?
- **Stereo consistency**
  - does the image feel binocularly correct, or does it behave like a mono layer?

### Recommended calibration procedure

1. Print or display a high-contrast calibration target.
2. Place it at several depths:
   - near
   - mid
   - far
3. Capture several fixed headset poses.
4. Run:
   - native passthrough only
   - `identity` returned frame
   - `edge` returned frame
5. Record:
   - visual offsets,
   - perceived lag during head motion,
   - any depth-dependent distortion.

### Go / no-go criteria

Proceed toward full processed-view research only if:

- `identity` mode is acceptably stable,
- head-motion drift is understood and measured,
- near-field mismatch is not catastrophically bad for the target experience,
- the team can explain where the remaining error comes from.

## Processor Roadmap

Order:

1. `identity`
   - transport and display baseline
2. `edge`
   - first full-frame visible transform
3. `yolo`
   - confirms the path can still support structured CV outputs
4. `diffusion`
   - placeholder only until latency and bandwidth feasibility are quantified

### Why diffusion is deferred

- diffusion is much slower than edge detection or YOLO,
- the round-trip Quest -> laptop -> Quest path already adds latency,
- full-frame diffusion may require a very different architecture or quality / frame-rate compromise.

Do not promise interactive diffusion-through-native-view until the simpler whole-frame modes are measured first.

## Risk Register

### Platform risk

- Public Meta APIs may not expose true native passthrough compositor injection.

### Viewpoint risk

- The passthrough camera source is not identical to the user's eye viewpoint.
- A monocular returned frame may always differ from the user's perceived natural view, especially at close range.

### Latency risk

- Quest capture -> laptop inference -> return path may be too slow for comfortable head-coupled full-view replacement.

### Stereo risk

- A single returned frame may not preserve convincing binocular geometry.

### Compression risk

- Current return path uses compressed JPEG frames, which may introduce artifacts and additional lag.

### Model risk

- Diffusion is likely too slow for a first interactive replacement-view prototype.

## Recommended Experiment Order

1. Baseline current repo behavior with `identity`.
2. Measure the current returned-frame display path using a physical target.
3. Try `edge` to verify a whole-frame transform in the same measurement setup.
4. Compare the returned-frame display path against native passthrough for head-motion drift.
5. If needed, adjust the Unity display path and re-measure.
6. Only then decide whether diffusion is worth prototyping.
7. Only after Phase A is resolved should the team claim that native-view replacement is feasible or not.

## Success Criteria for the PI Request

The work is successful when the team can provide all of the following:

- a processed full-frame effect visible to the user,
- quantitative alignment measurements during head motion,
- a documented statement saying one of:
  - "this uses a true native-path passthrough replacement supported by public APIs",
  - or "this is the closest achievable custom processed-view mode with current public APIs",
- a clear recommendation for whether to continue toward diffusion or pivot to native passthrough plus overlays.

## References to Consult

- Meta Passthrough Camera API overview
- Meta Passthrough Camera API getting started docs
- Meta CameraToWorld and sample scenes already vendored into this repo
- Meta MRUK documentation

This repo already contains the most relevant local starting points, so implementation should begin from the existing vendored sample assets before introducing new external architecture.
