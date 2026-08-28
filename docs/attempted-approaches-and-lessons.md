# Attempted approaches, negative results, and retained lessons

**Last updated:** 2026-08-27

This document records experiments that were unsuccessful, inconclusive, or
not worth carrying into the current baseline. These are scope decisions based
on the implementations tested in this repository, not claims that the general
techniques can never work.

## Current retained baseline

The retained end-to-end path is the mono USB/ADB JPEG loop at `768x768`, JPEG
quality `95`, and a target of `15 FPS`. It is simple, stable, Mac-compatible,
and leaves full RGB frames available for laptop diffusion. The retained return
geometry is the flat view plus the empirically tuned flat-curved-wrap view.

## H.264 / hardware-codec rewrite: deferred no-go

### What we tried

- A native Quest Camera2 -> MediaCodec H.264 sender.
- Annex-B H.264 access units transported over an ADB-reversed WebSocket.
- macOS host decoding through FFmpeg, with both VideoToolbox and software
  decode variants.
- Stream recording and `ffprobe` validation to separate encoding/transport
  problems from live-decoder problems.

### What worked

- Quest hardware encoding and USB transport were fast: the sender sustained
  about `58-59` H.264 access units per second at roughly `10-12 Mbps`.
- The recorded stream was valid H.264 High profile, `1120x1120`, `yuv420p`,
  with no B-frames. This proved Camera2 could feed the Quest MediaCodec surface
  and that USB was not the failure.

### What did not work well enough

- The Mac live FFmpeg decode path initially emitted one frame and then stalled.
- After timestamp/input-rate fixes it decoded continuously, but the observed
  output ramped slowly and remained far behind the incoming ~59 FPS stream,
  with roughly `200 ms` host decode age in representative logs.
- Converting decoded `yuv420p` to CPU `bgr24` for arbitrary frame processing
  reintroduced copies and software color conversion.
- The spike never completed the required full loop: decode -> full-frame
  processing/diffusion -> hardware re-encode -> Quest hardware decode -> Unity
  external texture.

### Decision

Do not use this H.264 spike as the active project path. H.264 itself is not the
failure; the tested Mac live-decode/CPU-frame integration was not low-latency
or complete enough to justify replacing the working JPEG loop. The code is
preserved on `experiment/h264-camera2-usb` if a future effort can keep frames
on hardware surfaces through decode, processing, encode, and display.

## Environment-depth reconstruction: no-go for the current viewer

### What we tried

- Environment raycasts and coarse mesh depth warping.
- Different mesh densities, fallback depth, depth ranges, neighborhood
  filtering, and partial warp blending.
- A PassthroughCameraAccess POC that projected separate camera textures onto
  environment-aware geometry.

### Result

- The depth view produced unstable geometry, visible artifacts, gaps, and
  occasional pink-looking or stretched regions.
- Environment raycast hits are sparse/coarse and are not synchronized
  per-pixel depth for each returned RGB frame.
- Adjacent vertices could alternate between a scene hit and a fixed fallback
  plane, stretching triangles and causing popping during head movement.
- Filtering reduced isolated failures but did not make the result look more
  like native passthrough than the simpler curved-plane baseline.

### Decision

Do not use depth warping in the primary returned-frame viewer. Reconsider only
if a synchronized, dense depth map associated with each captured frame becomes
available. Environment depth remains useful for occlusion or coarse scene
interaction, but not for reconstructing the full transformed passthrough view.

## Stereo reconstruction: locally promising, deferred for the full pipeline

### What we tried

- Existing local left/right camera experiments.
- A PassthroughCameraAccess POC with one direct GPU camera texture per eye.
- A temporary paired USB/JPEG identity POC carrying two eye-tagged images and
  preserving pair sequence and capture metadata.

### Result

- Direct local PCA stereo looked smooth and close to normal passthrough because
  it bypassed laptop transport, JPEG, processing, and return latency.
- The paired identity return also looked visually reasonable in a short test,
  but there was no clear demonstrated advantage over the established mono
  returned view after accounting for coverage and comparison difficulty.
- A real stereo pipeline doubles capture/readback, JPEG work, bandwidth,
  server processing, return decode, and—most importantly—full-frame diffusion
  work. Both eyes must remain synchronized; displaying mismatched sequences can
  cause stereo discomfort.
- The PCA camera images still did not naturally cover the headset display FOV.
  Expanding them exposed the same zoom/stretch tradeoff as mono reconstruction.
- Entering PCA capture suspended the legacy mono camera path, making immediate
  in-app mono/stereo A/B testing awkward.

### Decision

Stereo is not part of the current baseline. The short POC was reverted because
the extra architecture and eventual 2x diffusion cost were not justified by a
clear visual win. This is a deferred research branch, not evidence that stereo
is fundamentally ineffective. Revisit only with a defined paired-frame
latency budget and a same-session mono-versus-stereo evaluation.

## Camera intrinsics and PassthroughCameraAccess: not a standalone solution

### What we tried

- Camera-plane geometry derived from camera intrinsics/extrinsics.
- Capture-time camera poses and `ViewportPointToRay(...)`.
- Direct per-eye PCA textures, timestamps, poses, and intrinsics.

### Result

- Correct intrinsics fixed an implementation error and provided a more honest
  camera-plane baseline.
- They did not make a returned image equivalent to native passthrough.
- The physical camera FOV and display-eye FOV differ. Calibration can place
  known pixels correctly, but it cannot create missing peripheral pixels.
- Capture-to-display latency still makes the frame represent an older head
  pose. Meta's native compositor has privileged reconstruction/timewarp that
  the application renderer does not reproduce.
- Direct PCA looked excellent locally, but that result excluded the transport,
  processing, and returned-frame stages required by this project.

### Decision

Keep intrinsics as the principled reference geometry, but do not treat them as
the fix for native-like reconstruction. The temporary PCA stereo/depth work
was reverted from `main`.

## Curvature and overfill: retained, but only as empirical display tuning

### What took time to establish

Horizontal/vertical curvature and horizontal/vertical overfill solve different
coverage problems and must be tuned separately:

- **Overfill** enlarges the returned surface. It covers broad edge gaps, but
  inherently changes apparent FOV and creates zoom/stretch.
- **Curvature** wraps the already-sized surface toward peripheral display rays.
  Strong curvature bends straight geometry and increasingly distorts the true
  image. It should remain subtle and be used to close residual side/top/bottom
  gaps that simple sizing does not handle gracefully.
- Neither operation reveals missing camera pixels or reproduces native
  compositor reconstruction.

The current `StaticObjectDetection` flat-curved-wrap preset is:

| Setting | Retained value | Interpretation |
| --- | ---: | --- |
| Horizontal cylinder radius | `5 m` | Gentle side curvature |
| Vertical cylinder radius | `5 m` | Gentle top/bottom curvature |
| Horizontal overfill | `2.1` | Empirical coverage; substantial horizontal zoom/stretch |
| Vertical overfill | `2.1` | Empirical coverage; substantial vertical zoom/stretch |
| Flat baseline distance | `1.05 m` | Shared with flat return view |
| Flat baseline width | `1.2 m` | Shared with flat return view |
| Vertical offset | `0 m` | Centered in the view |

These values are the selected visual preset, not a physically calibrated
claim. `overfill = 1.0` is the calibrated extent; values above `1.0` are an
intentional guard band. A radius approaching infinity is flat; reducing the
radius increases warp.

### Retained tuning rule

Start from the flat baseline. Add only enough overfill to cover the large FOV
mismatch, then use gentle horizontal/vertical curvature to close remaining
peripheral gaps. Change one axis and one parameter at a time. Stop when the
coverage improvement is smaller than the added zoom or geometric distortion.

## Overall conclusion

The central limitation is not USB throughput alone. An application receives
camera images and renders custom geometry after capture and processing; it
does not receive Meta's native passthrough compositor pipeline. H.264, stereo,
depth, and intrinsics each address one part of the problem, but none of the
tested implementations overcame the combined latency, missing-FOV,
reprojection, synchronization, and full-frame diffusion costs. The practical
baseline remains mono full-frame JPEG over wired ADB with empirically tuned
return-surface geometry.
