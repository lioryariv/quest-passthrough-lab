# Wired Pipeline: Measured Baseline and Rewrite Options

This document records the wired Quest-to-host pipeline and the options for
replacing its slow stages rather than only tuning them.

## Measured current pipeline

```text
Quest passthrough camera
  -> Unity WebCamTexture
  -> private Unity capture camera and RenderTexture
  -> AsyncGPUReadback (GPU memory -> Quest CPU memory)
  -> CPU JPEG encode
  -> WebSocket -> adb reverse -> USB
  -> host JPEG decode -> processor -> JPEG encode
  -> USB -> adb reverse -> WebSocket
  -> Quest CPU JPEG decode -> Unity texture -> returned-frame renderer
```

At `1120x1120`, JPEG quality `95`, and a requested `15 FPS`, the identity
processor run measured:

| Stage | Measured time / rate | Interpretation |
| --- | ---: | --- |
| Camera updates | `~22.2 FPS` | Source camera is faster than returned stream. |
| Unity private-camera render | `~0.7 ms` | Not material. |
| GPU readback | `~38.5 ms` | Largest outbound Quest cost. |
| Quest JPEG encode | `~24.3 ms` before native-array change | Large outbound CPU cost. |
| Quest WebSocket send | `~1.0 ms` | USB send is not the immediate limit. |
| Host identity work | `~0.3–1.1 ms` | Not material. |
| Host full pipeline | `~4.7–14.7 ms` | Not material for identity. |
| Quest returned-JPEG decode | `~17.2 ms` | Large inbound CPU cost. |
| Return rate | `~11.3 FPS`, zero drops | Stable but below 15 FPS target. |
| Arrival age | `~148 ms` | Capture start through return JPEG decode. |

The negotiated Quest USB link is `480 Mbps` (USB 2.0 High-Speed). This test
used about `25 Mbps` each direction, so the measured loop is not saturating the
link. The costly stages are Quest GPU-to-CPU readback and JPEG work.

The original capture target had no depth attachment and produced a URP
render-pass error repeatedly. The depth attachment was corrected before the
stage measurements above.

## Why raw RGB is not the default answer

Raw pixels avoid JPEG encode/decode but use much more bandwidth. At
`1120x1120 @ 15 FPS`, two-way traffic would be approximately:

| Representation | Bytes per frame | Two-way payload at 15 FPS | Consequence on current USB link |
| --- | ---: | ---: | --- |
| RGBA8 | `5.02 MB` | `~1.20 Gbps` | Impossible on observed 480 Mbps link. |
| YUV420 | `1.88 MB` | `~452 Mbps` | Theoretical limit before ADB/TCP overhead; not reliable. |
| JPEG quality 95 | `~0.28 MB` observed each way at 11.3 FPS | `~50 Mbps` observed combined | Comfortable transport headroom, but CPU codec cost. |

Raw YUV can be a lower-resolution experiment. At `960x960 @ 15 FPS`, two-way
YUV420 is about `332 Mbps` before framing/transport overhead. It needs a custom
binary protocol and native image path, and would still not remove Unity's
current GPU readback or returned-texture upload.

## Rewrite plans

### Plan 1 — Keep the architecture; remove avoidable copies

Replace `Texture2D.LoadRawTextureData -> Apply -> EncodeToJPG` with Unity's
`EncodeNativeArrayToJPG` directly on `AsyncGPUReadback` data. This is now
implemented and awaiting the same-setting measurement.

- Removes one Quest CPU texture upload and `Apply` call.
- Keeps GPU readback and CPU JPEG encode/decode.
- Expected value: incremental improvement only.
- Decision gate: retain only if outbound encode time or returned FPS improves
  at unchanged `1120x1120 @ 15` settings.

### Plan 2 — Raw YUV experimental transport

Use a native Android Camera2 `ImageReader` output in YUV420, send framed raw
buffers over ADB-reversed TCP, and reconstruct on the host. Use the same format
in reverse only for a limited-resolution return image.

- Removes JPEG encode/decode artifacts and CPU codec cost.
- Keeps camera-to-CPU delivery and texture upload/display work.
- Risk: high-resolution two-way raw video leaves little USB 2 headroom and TCP
  head-of-line blocking becomes visible.
- Best use: a bounded `960x960` or lower-resolution benchmark.
- Decision gate: continue only if raw YUV materially reduces arrival age without
  a transfer backlog.

### Plan 3 — Hardware video codec over ADB (tested and deferred)

The later H.264 spike proved fast Quest hardware encoding and valid USB
transport, but the Mac FFmpeg/VideoToolbox live path did not provide a complete
low-latency decode/process/return loop. Do not treat this as the current
recommendation; see `attempted-approaches-and-lessons.md`.

Write a native Android plugin that uses `MediaCodec` hardware encode/decode.

```text
Quest Camera2 / GPU surface -> MediaCodec H.264 or H.265 encoder
  -> framed encoded video over adb-reversed TCP
  -> host hardware decode -> processor -> host hardware encode
  -> TCP return -> Quest MediaCodec decoder surface -> Unity external texture
```

- Removes or greatly reduces CPU JPEG encode/decode.
- Can remove Unity `AsyncGPUReadback` if camera output can target an encoder
  surface directly, and decoder output can be imported as a Unity texture.
- Keeps wired TCP and the normal native Quest app model.
- Risk: this is a plugin/transport project. Do not assume Quest passthrough
  accepts an encoder surface until tested.
- Decision gate: first enumerate Quest Camera2 formats and verify that a
  `MediaCodec.createInputSurface()` can be configured as a passthrough-camera
  output. Only then implement packetization and return decode.

Android documents Camera2 capture sessions as output surfaces and lists
MediaCodec surfaces as camera targets. Meta documents Quest passthrough camera
access as an Android Camera2 implementation. This supports the experiment, not
a guarantee for Quest's vendor camera configuration.

### Plan 4 — Hybrid: full video upstream, compact return representation

**Not a candidate for the primary full-frame diffusion path.** It remains a
possible auxiliary experiment for overlays or controls, but it cannot satisfy
the requirement to return a newly generated full image on every diffusion
update.

Send camera video to the host, but return compact information rather than full
RGB every time: masks, depth, camera-relative geometry, sparse patches,
transform parameters, or temporally spaced diffusion keyframes. Reconstruct or
composite it on Quest.

- Removes most returned-image bandwidth and decode cost.
- Best fit: overlays, semantic transformations, and parts of the eventual
  diffusion-conditioned AR goal.
- Tradeoff: cannot reproduce arbitrary full-frame transformation without a
  strong on-Quest reconstruction/compositing method.
- Decision gate: demonstrate that native passthrough plus one representation is
  perceptually sufficient for one target task.

### Plan 5 — On-device transform or selective offload

**Not a candidate for the primary full-frame diffusion path.** It is useful
only for lightweight auxiliary functions; it cannot replace off-device,
full-frame diffusion generation.

Run lightweight CV, warping, compositing, or a small neural model on Quest and
offload only expensive model stages or sparse requests to the host.

- Removes round-trip delay for local operations.
- Best fit: tracking, segmentation, geometric warp, and interaction feedback.
- Tradeoff: Quest compute/power limits and deployment work.

## Recommended sequence

1. Measure Plan 1 at unchanged settings.
2. If it does not approach 15 FPS, stop spending time on JPEG micro-tuning.
3. Run the narrow Plan 3 feasibility spike: direct Quest Camera2 output to a
   MediaCodec encoder surface, with no host processing or return path yet.
4. If successful, implement a one-way hardware-video benchmark over ADB TCP.
5. Add host return encode and Quest decoder surface.
6. Do not pursue Plans 4 or 5 as substitutes for the full-frame diffusion
   return path; retain them only as optional auxiliary experiments.

## Sources

- Meta Passthrough Camera API overview:
  <https://developers.meta.com/horizon/documentation/unity/unity-pca-overview/>
- Android Camera2 capture surfaces:
  <https://developer.android.com/media/camera/camera2/capture-sessions-requests>
- Android Camera2 / MediaCodec output support:
  <https://developer.android.com/reference/android/hardware/camera2/params/StreamConfigurationMap>
- Android `adb reverse` port forwarding:
  <https://developer.android.com/develop/ui/views/layout/webapps/access-local-server>
