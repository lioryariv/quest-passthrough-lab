# PI Objectives Tracker

> **Outcome update, 2026-08-27:** The stereo, depth, and camera-intrinsics
> experiments proposed in this tracker were subsequently attempted. None
> justified replacing the mono wired JPEG baseline in its tested form. The
> H.264 rewrite was also deferred after the Mac live-decode path failed to
> provide a complete low-latency loop. Read
> `attempted-approaches-and-lessons.md` for the current conclusions. Remaining
> future-looking stereo/depth sections below are preserved as the original
> experiment plan, not current recommendations.

> Current transport note (2026-07-19): the legacy `PCAVideoStreamer` path was
> removed. The active mono transport is `DecartStylePassthroughStreamer`.

Fresh project tracker for the current Quest passthrough objective set.

Engineering attempt history, dead ends, and build-hygiene notes now live in:

- `docs/engineering-tracker.md`

This file replaces the older planning doc that focused too heavily on "native passthrough replacement" as if that were already a realistic implementation target. The point of this tracker is to stay tightly aligned with the PI asks and verify each claim with the current repo, not with assumptions.

## Main Goal

Build and evaluate an "intercepted mode" where Quest passthrough frames go:

1. headset camera
2. laptop processing
3. back to headset
4. displayed as close as possible to "direct mode"

## Historical Technical Decision

At the time of this plan, the next high-value target was **stereo intercepted mode**, not more attempts to
inject pixels into Meta's native passthrough compositor.

Meta's public Passthrough Camera API exposes left and right forward-facing RGB
cameras, plus camera calibration data, for CV/ML use. It does not document a
public API for injecting arbitrary returned pixels into the headset's native
passthrough compositor. The target must therefore be stated honestly:

1. **Direct mode:** Meta's own normal passthrough view; this remains the quality
   and latency reference.
2. **Stereo intercepted mode:** left camera frame -> laptop -> left-eye Unity
   surface, and right camera frame -> laptop -> right-eye Unity surface, using
   the matching intrinsics/extrinsics.
3. **Depth-assisted stereo mode:** optional scene depth/raycast geometry reduces
   some reprojection error, but remains a custom Unity view.

Stereo should materially improve per-eye perspective and near-field parallax
over the current one-camera-to-both-eyes mode. It cannot make the result equal
to direct mode: returned camera images still have transport latency, public
camera coverage does not equal the full native user view, and the native
compositor remains outside the public API.

Source: [Meta Passthrough Camera API overview](https://developers.meta.com/horizon/documentation/unity/unity-pca-overview/).

Direct mode:
- Quest's normal passthrough view shown by the headset pipeline

Intercepted mode:
- passthrough frame leaves the headset,
- gets processed on the laptop,
- comes back into the Unity app,
- and is shown to the user

The working question is not "can we claim this is native passthrough?"

The working question is:
- how close can intercepted mode get to direct mode,
- and what is fundamentally blocked by public APIs?

## Repo Baseline Right Now

Current repo path:

- `WebCamTextureManager`
  - captures one selected Quest passthrough camera texture
- `DecartStylePassthroughStreamer`
  - maps that texture to a private Unity capture camera
  - sends one outbound Unity WebRTC video track to the laptop
- `QuestVisionStreamEvents`
  - receives the returned WebRTC texture through SimpleWebRTC
  - supports mode switching between:
    - direct normal view
    - flat return view
    - camera-curved return view
    - depth-warped return view
- `WorldAwareReturnedFrameRenderer`
  - maps the same returned texture to camera-calibrated Unity geometry
  - still renders Unity content, not Meta's internal passthrough compositor

Important current truth:

- the repo already supports a normal-vs-return toggle
- the repo currently streams one camera view, not a confirmed stereo pair
- the returned view is still a custom Unity rendering path
- that means the returned view may be useful and more aligned than a flat panel, but it is not proof of true native passthrough replacement

### Current mono reprojection baseline

What the current "return view" path is actually doing:

1. Quest captures one passthrough camera stream through `WebCamTextureManager`.
2. `DecartStylePassthroughStreamer` renders it to a private Unity camera and
   sends one WebRTC video track to the laptop.
3. The laptop processes the frame and returns one WebRTC video track.
4. SimpleWebRTC exposes the decoded return texture directly to a Unity `RawImage`.
5. `WorldAwareReturnedFrameRenderer` can apply that same texture to a
   Unity-generated mesh.
6. Mesh vertices are positioned using passthrough camera intrinsics plus either:
   - a fixed shell,
   - environment raycast hits,
   - or a blend of shell plus coarse depth-like warping.

Important limitation of this baseline:

- it is still one monocular image being mapped onto Unity geometry
- so even when the geometry is more camera-aware, the result is still a custom rendered approximation, not a true replacement of Quest's internal direct passthrough path

## PI Requests To Organize Around

### 1. Direct mode vs intercepted mode comparison

PI ask:
- user can toggle between direct mode and intercepted mode
- the two should look as similar as possible except for added intercepted-mode latency

Status:
- partially done

What still matters:
- verify the toggle is stable in the current scene
- verify return mode is really using the returned frame path, not accidentally falling back to something else
- document visual differences:
  - sharpness
  - latency
  - alignment during head motion
  - near-object distortion
 - track runtime stability issues such as return-view crashes
 - track the current quality gap between direct mode and returned modes

### 2. Confirm whether reprojection can get us off the "just a 2D plane" problem

PI ask:
- use camera extrinsics
- use correct field of view
- if possible, do camera-correct projection rather than an arbitrary front panel

Status:
- attempted, not yet proven satisfactory

Current implementation branch:
- add a separate `camera-plane` intercepted mode
- this mode is intentionally simpler than the world-aware shell:
  - one returned frame
  - projected onto a plane
  - plane pose taken from passthrough camera extrinsics
  - plane shape derived from passthrough camera intrinsics / FOV
- add a main `camera-curved` intercepted mode
  - one returned frame
  - projected onto a cylinder from passthrough camera rays
  - intended as the cleaner wide-FOV benchmark than the older shell-style reprojection
- this is the cleanest direct answer to the PI request:
  - "project them on a plane"
  - "make sure the plane has the correct field of view"

Core question to verify honestly:
- can the current public API path produce a result that is more than "just a flat panel" in practice?

What needs to be verified:
- whether the current world-aware renderer is actually using camera pose and calibration correctly
- whether the visual result is still fundamentally a mono image mapped onto geometry
- whether the remaining limitation is:
  - an implementation bug,
  - a calibration bug,
  - or a platform limitation

### 3. Confirm whether two different RGB images are available

PI ask:
- if two RGB images exist, use one only for the left eye and one only for the right eye

Current evidence:
- Meta sample code in the repo exposes left-eye and right-eye passthrough camera identities, intrinsics, and poses
- current app pipeline is built around one `WebCamTextureManager` eye at a time

Status:
- not yet verified end-to-end

What must be answered:
- can this project acquire both passthrough RGB views at once in practice?
- if yes, can both be streamed through the current architecture?
- if yes, can Unity render them per-eye with the correct calibration?
- if not, document clearly that the current intercepted mode is fundamentally mono

### 4. Depth map availability from Quest APIs

PI ask:
- determine whether Quest exposes a usable scene depth map
- if yes, stream it too so laptop-side editing can optionally use it

Status:
- open

Important distinction:
- scene depth / environment depth is not the same thing as "native passthrough compositor depth"
- even if depth is available, it may still not let us inject processed frames into Meta's own view pipeline

What must be verified:
- whether public APIs expose depth in the current app stack
- what form it takes:
  - per-pixel depth map
  - environment depth estimate
  - raycast-only world geometry access
- whether it is synchronized enough with RGB to be useful for editing
- what latency / resolution / stability limits it has

### 5. Shared, lab-runnable codebase

PI ask:
- another person in the lab should be able to run this on another Quest

Status:
- partially done

What still matters:
- simplify the setup story
- keep the runbook current
- avoid undocumented one-off local hacks

## What We Need To Prove or Disprove

### Claim A

"Intercepted mode can be made visually close to direct mode."

Need to measure:
- latency
- alignment
- stability during head motion
- sharpness

### Claim B

"We can get off the naive 2D panel."

Need to determine:
- whether camera-correct reprojection actually improves the returned view
- whether the result is still fundamentally a mono texture on geometry
- whether that is good enough for the PI's immediate intermediate target

### Claim C

"We can use left/right RGB separately."

Need to determine:
- whether both views are available simultaneously through the supported path
- whether they can be transmitted and rendered per-eye

### Claim D

"We can access usable depth."

Need to determine:
- whether the API exposes depth we can actually consume
- whether it is useful enough to help reprojection or downstream editing

### Claim E

"We can match direct mode exactly."

Default position until proven otherwise:
- probably not through public APIs

This is the one we should treat most cautiously.

## Priority Order

### Priority 1

Lock down the current baseline and comparison path.

Deliverables:
- direct/intercepted toggle verified
- identity return path verified
- brief notes on current quality, latency, and alignment gaps

Current status:
- baseline is working well enough to move on

Current verified baseline:
- direct/intercepted toggle is working again
- Quest send path is currently `640x360 @ 15 FPS`
- laptop benchmark path is:
  - `processor = identity`
  - `return-mode = frames`
  - `return-video-path = webrtc`
- current expected good headset overlay state is:
  - `Remote track: frames-active`
  - `Return path: webrtc-track`

Known remaining gap:
- intercepted mode is functional, but still visibly different from direct mode in image quality and world-aware rendering behavior
- for now that quality gap is recorded, not treated as the only blocking task

### Priority 2

Verify the stereo question.

Deliverables:
- clear answer on one-view vs two-view capture
- if two-view capture is possible, define the smallest stereo experiment

### Priority 3

Verify the depth question.

Deliverables:
- clear answer on what depth access exists in the public stack
- if usable, define how it should be included in the transport

### Priority 4

Re-try reprojection one more time, but in a tightly measured way.

Deliverables:
- clear pass/fail result on:
  - flat panel
  - camera-correct plane
  - world-aware reprojection shell
- written conclusion on whether we are still fundamentally stuck with a custom rendered approximation

## Concrete Work Chunks

### Chunk 1. Re-baseline the current repo

Goal:
- make sure the current app behavior is understood before changing architecture

Tasks:
- run `identity` processor
- verify normal view
- verify return view
- verify world-aware return view
- confirm the thumbstick toggle still works
- record exactly what the user sees in each mode
 - record whether world-aware mode still reads as a close-up plane with black borders
 - record whether the app crashes after entering return modes
 - record the quality gap between direct mode and returned modes

Success criteria:
- we can explain the current behavior without guessing

Current observed issues to carry forward:
- returned modes are visibly lower quality than direct mode
- world-aware mode may still appear as a close-up framed surface with black surrounding regions
- return-mode stability is not yet reliable because the app has crashed during testing

Screenshot-based Step 1 verdict:
- `normal view` appears full and natural
- `return view (flat)` clearly shows a framed returned image with visible surrounding borders
- `return view (world-aware)` still does not read like direct passthrough replacement
- the current world-aware result appears zoomed/cropped and still feels like a close rendered surface rather than a true scene-matched view
- returned modes are also noticeably softer than direct mode even in `identity`

Current engineering diagnosis after the latest implementation pass:
- the quality/latency gap is not one bug; it is the combined cost of:
  - Quest camera -> Unity texture capture
  - GPU readback from Unity
  - Quest-side conversion into WebRTC input
  - laptop receive/process/return
  - Quest-side decode into a Unity texture
  - Unity re-rendering of the returned result
- earlier builds were also doing both return paths at once:
  - data-channel image return
  - WebRTC return track
  - this adds unnecessary work and should not be the benchmark path
- Quest capture previously allowed repeated overlapping readback/send work, which is a likely source of visible backlog and extra latency
- world-aware zoom/crop is likely related to camera calibration / resolution alignment, because the passthrough sample code expects camera-resolution-aware setup when using camera intrinsics

Current cleanup actions now in repo:
- prefer WebRTC return track as the default returned-frame path
- prevent overlapping Quest readback/send work from piling up
- align passthrough `WebCamTexture` capture request to the camera intrinsics resolution when no explicit resolution is set

What remains unresolved after this pass:
- whether the remaining softness is mostly:
  - transport / codec loss,
  - Unity display sampling loss,
  - or simply the unavoidable difference between intercepted mode and direct mode
- whether the world-aware reprojection can be tuned enough to stop reading as a zoomed custom shell

### Chunk 2. Verify whether we are still mono

Goal:
- answer the PI's "two different RGB images?" question accurately

Tasks:
- inspect current passthrough camera setup in Unity
- inspect Meta sample utilities already in repo
- determine whether simultaneous left/right acquisition is supported in the current approach
- if possible, make a minimal dual-eye capture experiment

Success criteria:
- answer is one of:
  - yes, both views are available and capturable
  - partially, API exposes them but current path cannot acquire both simultaneously
  - no, current supported path is effectively single-view

Current repo-based answer:
- partially

What is already true in the repo:
- Meta's passthrough sample utilities expose distinct left and right passthrough cameras
- each eye has its own:
  - camera id
  - intrinsics
  - world pose / extrinsics
- this is visible in:
  - `PassthroughCameraUtils`
  - `PassthroughCameraEye.Left`
  - `PassthroughCameraEye.Right`

What is not true yet:
- the current `WebCamTextureManager` path is single-camera
- it explicitly asserts that only one `WebCamTextureManager` instance may exist at a time
- the current QuestVisionStream pipeline therefore remains mono today

Smallest stereo milestone now recommended:
- do not aim for full stereo world-aware reprojection first
- first aim for camera-correct per-eye plane rendering:
  - capture left RGB
  - capture right RGB
  - stream both views
  - return both views
  - render left image only to left eye
  - render right image only to right eye
  - size and place each plane using the matching camera intrinsics and pose

Why this milestone matters:
- it is exactly the intermediate result the PI asked for
- it is much easier to verify than full 3D reprojection
- it will tell us whether stereo alone closes a meaningful part of the gap versus the current mono returned mode

Current implementation started:
- `StereoPassthroughCameraManager`
  - attempts simultaneous left-eye and right-eye `WebCamTexture` capture
- `StereoPerEyeProjectionRenderer`
  - creates a left-eye plane and right-eye plane
  - places each plane using the matching passthrough camera pose and intrinsics-derived FOV
  - uses one texture only for the left eye and one only for the right eye
- `PerEyeTexture.shader`
  - hides each plane from the opposite eye in stereo rendering

### Chunk 3. Verify depth access

Goal:
- determine what depth data is actually accessible and useful

Tasks:
- inspect the public Quest APIs already present in the project
- identify whether available depth is:
  - texture-like depth
  - environment depth
  - scene mesh / raycast support
- if accessible, create a minimal logging or visualization test

Success criteria:
- depth availability is stated precisely, not loosely

### Chunk 4. Retry camera-correct reprojection

Goal:
- give the PI's reprojection idea one clean, final pass

Tasks:
- confirm current world-aware renderer math path
- verify it uses the same source camera intrinsics / extrinsics as the streamed frame
- test whether a camera-correct plane improves over the naive panel
- test whether geometry-aware or depth-aware warping improves over the plane

Success criteria:
- we can say either:
  - reprojection meaningfully improves intercepted mode
  - reprojection helps only a little
  - reprojection still cannot escape the custom-rendered mono limitation

### Chunk 5. Decide the next architecture branch

Goal:
- avoid drifting into a dead-end implementation

Possible outcomes:
- keep improving mono intercepted mode
- move to stereo intercepted mode if dual-view capture is possible
- add depth-assisted warping if usable depth is available
- conclude that exact direct-mode equivalence is blocked by public APIs

Current recommendation:
- do not spend the next chunk on more blind quality tweaking
- keep the current mono intercepted mode as the stable baseline
- move next to:
  - stereo / dual-view availability
  - depth availability
  - then a decision on whether the current architecture is too mono-limited for the PI goal

Decision rule:
- if only one usable RGB view is available and depth is limited, the current path is mainly a mono research baseline
- if dual-view capture is practical, the next serious branch should become stereo intercepted mode
- if usable synchronized depth is practical, test depth-assisted reprojection before any larger architecture pivot

## Notes For PI Communication

Safe way to describe the current state:

- direct mode is the headset's own passthrough path
- intercepted mode is a custom research path that leaves the headset, goes to the laptop, and comes back
- the current returned view is not yet equivalent to direct mode
- the next key questions are stereo availability, depth availability, and how far calibration-aware reprojection can go

## Source Files To Revisit First

- [`unity/TRI_Project/Assets/QuestVisionStream/Scripts/DecartStylePassthroughStreamer.cs`](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/DecartStylePassthroughStreamer.cs)
- [`unity/TRI_Project/Assets/QuestVisionStream/Scripts/QuestVisionStreamEvents.cs`](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/QuestVisionStreamEvents.cs)
- [`unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs`](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/QuestVisionStream/Scripts/WorldAwareReturnedFrameRenderer.cs)
- [`unity/TRI_Project/Assets/_ExternalAssets/PassthroughCameraApiSamples/PassthroughCamera/Scripts/PassthroughCameraUtils.cs`](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/_ExternalAssets/PassthroughCameraApiSamples/PassthroughCamera/Scripts/PassthroughCameraUtils.cs)
- [`unity/TRI_Project/Assets/_ExternalAssets/PassthroughCameraApiSamples/PassthroughCamera/Scripts/WebCamTextureManager.cs`](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/_ExternalAssets/PassthroughCameraApiSamples/PassthroughCamera/Scripts/WebCamTextureManager.cs)
- [`unity/TRI_Project/Assets/_ExternalAssets/PassthroughCameraApiSamples/CameraToWorld/CameraToWorld.unity`](/Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/unity/TRI_Project/Assets/_ExternalAssets/PassthroughCameraApiSamples/CameraToWorld/CameraToWorld.unity)
