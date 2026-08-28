# Engineering Tracker

Durable engineering log for implementation attempts, dead ends, and long-term fixes.

> **Current decision, 2026-08-27:** H.264 live decode, environment-depth
> reconstruction, stereo/PCA streaming, and intrinsics-only reconstruction
> have now been tested and deferred or rejected in their tested forms. Read
> `attempted-approaches-and-lessons.md` before acting on older TODOs below;
> those TODOs are retained as historical planning context.

Use this file to avoid repeating loops. If we try something significant, it should get one short entry here with:

- what we changed
- why we tried it
- what happened
- whether to keep, revisit later, or avoid

## Current Runtime Status: 2026-07-20

The supported sender is now `DecartStylePassthroughStreamer`. The old
`PCAVideoStreamer` Android-plugin path was removed.

Current send path:

```text
Quest WebCamTexture -> private quad + Unity camera -> Unity WebRTC video track
-> laptop processor -> WebRTC return track -> Unity returned-frame renderer
```

### Diffusion POC: implemented, awaiting GPU backend

**Status:** code complete; local MPS works in normal macOS Terminal.

- Added `diffusion` as a fixed-size (`384x216`), four-step LCM image-to-image
  processor with CLI prompt/configuration.
- Heavy processors now run through a one-slot latest-frame-wins worker; an
  in-memory stress check confirmed that stale inputs are dropped instead of
  accumulating latency.
- Added a localhost-only FarmShare GPU worker and SSH-forwarding runbook.
- The Quest overlay now shows diffusion backend, backend processing time, and
  dropped input frames.

Important validation caveat:

- PyTorch reports `mps_available=False` inside Codex's macOS sandbox, but an
  unsandboxed run on this M1 Pro returns `True` and successfully creates an MPS
  tensor. Run MPS checks and the diffusion server from a normal Terminal.

### TODO: GPU-blit sender benchmark

**Status:** planned benchmark, not active runtime code.

Unity WebRTC supports `VideoStreamTrack(Texture)`, but it uses the texture's
native dimensions. Evaluate this alternative only as a controlled benchmark:

1. Blit the passthrough `WebCamTexture` into a fixed-size GPU `RenderTexture`.
2. Create the outbound `VideoStreamTrack` from that `RenderTexture`.
3. Compare it with the current camera-bridge path at the same resolution,
   bitrate, and FPS.
4. Measure end-to-end latency, receive FPS, source/return dimensions, and image
   sharpness in Flat return view.

**Decision rule:** replace the camera bridge only if the benchmark preserves
aspect ratio and fixed resolution while showing a repeatable latency or quality
improvement. Do not switch on implementation simplicity alone.

### TODO: Fixed-resolution and aspect-ratio benchmark

**Status:** planned. Keep the current `640x360 @ 15 FPS` path as the responsive
baseline until this comparison is measured.

The passthrough `WebCamTexture` now requests the camera-supported source size.
The outbound stream still needs one explicit, fixed encode size. Verify that the
selected encode size matches the source aspect ratio before treating quality or
FOV differences as a codec problem.

1. Record the actual `WebCamTexture` width and height after startup.
2. Test a fixed output size with the same aspect ratio as that source.
3. Keep the same fixed size through laptop processing and the return track.
4. Compare flat return view against the `640x360 @ 15 FPS` baseline for frame
   age, receive FPS, sharpness, and FOV coverage.

**Guardrails:** no automatic resolution changes during a run; test one tier at
a time; do not claim a quality improvement from an upscaled source image.

### TODO: Latest-frame processing and conversion benchmarks

**Status:** planned before adding heavy laptop processors.

The current generic processor path is correct for OpenCV: decoded WebRTC frame
to CPU BGR pixels, processor, then BGR back to WebRTC YUV for encoding. It is a
valid baseline, but it is not a GPU-native diffusion pipeline.

`identity` must remain on this same conversion path. It is the control used to
measure transport and display quality without changing the processing contract.

1. Change heavy processor execution to a bounded latest-frame-wins worker so
   YOLO or diffusion drops stale input instead of increasing end-to-end latency.
2. Keep the current BGR/OpenCV path for identity, edge detection, and CPU
   models so every benchmark uses the same processing contract.
3. Treat real-time diffusion as a separate GPU architecture: hardware decode,
   GPU tensor processing, hardware encode, and GPU-backed display where
   available.

**Important:** BGR/YUV conversion is not normally the main reason for visible
pixelation. Resolution, codec bitrate, and return-display sampling are more
likely quality limits; the conversion chain is mainly a latency and CPU-cost
concern.

### Closed experiment: Depth-warp return validation

**Status:** tested and rejected for the primary viewer. Coarse environment
raycasts produced unstable geometry and did not outperform the curved-plane
baseline. See `attempted-approaches-and-lessons.md`.

`depth-warped return` moves a coarse mesh toward environment-raycast hits. It
does not use a synchronized per-pixel depth map and still displays one returned
RGB texture to both eyes.

The former validation checklist is closed. Reopen it only if synchronized,
dense per-frame depth replaces the current coarse raycast input.

## Retired baseline: July 9 Android-plugin path

> Historical only. The supported runtime is documented in `STATUS.md` and
> `tri-questvisionstream-runbook.md`.

As of July 9, 2026:

- Quest send path is locked to `640x360 @ 15 FPS`
- preferred benchmark mode is `flat return view`
- preferred active return path is `WebRTC return video track`
- current signaling tunnel in active testing has been `wss://d531-50-147-174-194.ngrok-free.app`
- current laptop server baseline is:
  - `python3 server.py --processor identity --return-mode frames --return-video-path webrtc --return-max-width 640`
- current expected headset overlay signs are:
  - `Remote track: frames-active`
  - `Return path: webrtc-track`
  - no white square on startup
  - normal/flat/world-aware toggle working again

Why this baseline exists:

- `640x360` has been noticeably more stable than `960x540`
- `960x540` has repeatedly increased lag and caused resolution drift / instability
- `flat return view` is the cleanest benchmark for image quality before reprojection

## Historical next priorities (superseded 2026-08-27)

Now that the connection path is working again, the next work should not be:

- repeated random codec tweaking
- repeated ngrok / stale-build debugging
- repeated world-aware tuning without a clearer project decision

These were the next steps before the later USB, H.264, PCA, stereo, depth, and
intrinsics experiments. They are retained as history, not current guidance:

1. keep this baseline documented and reproducible
2. decide whether to stay on the current Quest-heavy returned-view pipeline or pivot toward a more PC-heavy architecture
3. move to the next PI-facing technical objectives:
   - depth availability
   - stereo / two-view availability
   - camera-correct per-eye reprojection experiments

## Historical architecture decision framing

Right now we have a working "intercepted mode" baseline, but not a direct-mode match.

That means the next architecture question is:

- do we keep pushing this current pipeline for incremental quality gains,
- or do we treat it mainly as the transport/capture baseline and shift effort toward stereo + depth + camera-correct reprojection?

Historical recommendation (now superseded):

- keep the current pipeline as the reproducible baseline
- stop spending large chunks of time on blind image-quality tweaking for now
- spend the next implementation passes on:
  - confirming whether both passthrough RGB views can be accessed together
  - confirming what usable depth data is actually exposed
  - designing the smallest stereo/per-eye reprojection prototype

## Long-term guardrails

### Historical Android-plugin source-of-truth guardrail

> This section applies to the retired Android-plugin sender and is preserved
> only to explain the old build failures. It does not describe the supported
> runtime.

Keep exactly one source of truth for the Quest Android plugin:

- Kotlin source in `unity/TRI_Project/Assets/Plugins/Android/QuestVisionStreamPlugin.androidlib/src/main/java/`

Do not rely on a bundled prebuilt plugin JAR in normal development.

Reason:

- stale packaged JARs and staged Gradle outputs caused repeated confusion where headset builds did not reflect current Kotlin source edits

Current repo fix:

- old plugin JARs were removed from `QuestVisionStreamPlugin.androidlib/libs/`
- cleanup helper added:
  - `tools/clean_android_plugin_state.sh`

Use before a Unity Android rebuild after Kotlin changes:

```bash
zsh tools/clean_android_plugin_state.sh
```

### What counts as a trustworthy test

A test run is only trustworthy if all of the following are true:

- server is confirmed running on port `3000`
- ngrok tunnel is alive and Unity is using the current `wss://...` URL
- headset overlay reaches:
  - `Remote track: frames-active`
- displayed resolution does not drift mid-run unless intentionally changed

If the overlay shows:

- `Remote track: unknown`
- `Remote buffer: n/a`
- `Texture: n/a`

then that run should not be used to draw conclusions about the return pipeline.

### Headset focus / worn-state guardrail

If the Quest app is launched while the headset is off-head, or it loses focus right after launch, the test is invalid.

What this looks like:

- overlay appears frozen or disconnected
- `Remote track` stays empty / `unknown`
- thumbstick toggle appears dead
- laptop server sees no incoming connection
- Android logs show:
  - `HasFocus = 0`
  - `APP_CMD_TERM_WINDOW`
  - `APP_CMD_STOP`
  - mixed-reality services reporting screen / passthrough / depth as off or paused

Interpretation:

- this is not evidence that signaling is broken
- it means the Quest app never stayed foregrounded long enough to bring up passthrough + WebRTC

## Attempt log

### 1. World-aware shell / reprojection tuning

What we tried:

- built a world-aware returned-frame shell
- used passthrough camera intrinsics
- used environment raycasts / depth-warp blending
- tuned shell radius, FOV scale, and grid density

Why:

- to get closer to a camera-correct returned view instead of a simple front panel

What happened:

- it improved coverage compared with a flat panel
- but it still read like a custom rendered surface rather than true direct passthrough
- it often felt zoomed / cropped

Important finding:

- one real bug was found where the shell used passthrough intrinsics but replaced passthrough camera pose with `Camera.main` pose
- that was corrected, but the result still did not become equivalent to direct mode

Status:

- keep as a secondary experiment path
- do not use it as the primary quality benchmark

### 2. Data-channel JSON returned frames

What we tried:

- returned full frames through JSON messages with base64-encoded JPEG / PNG payloads

Why:

- simple bring-up path

What happened:

- worked functionally
- clearly inefficient due to:
  - base64 inflation
  - JSON parsing overhead
  - decode into Unity `Texture2D`

Status:

- useful only as an early functional path
- avoid as the main quality path

### 3. Data-channel binary returned frames

What we tried:

- returned raw PNG / JPEG bytes over the data channel without base64 wrapping

Why:

- isolate whether WebRTC return-track decode was the main reason for poor image quality

What happened:

- did not produce a meaningful quality improvement over the WebRTC return-track path

Important finding:

- this suggests the quality loss is not explained only by base64/JSON overhead or only by the WebRTC return-track decode path

Status:

- useful as a diagnostic result
- not the main return path

### 4. WebRTC return video track

What we tried:

- added a true returned WebRTC video track from laptop to Quest

Why:

- lower overhead and more natural video transport than per-frame JSON/data payloads

What happened:

- functional
- still not enough by itself to match direct passthrough quality

Important finding:

- the Quest-side receive path still does:
  - WebRTC decode
  - `toI420()`
  - Kotlin per-pixel RGBA conversion
  - Unity `Texture2D` upload

This is still a heavy CPU-copy path.

Status:

- keep as the main return path
- main future work is reducing / replacing the Quest-side CPU conversion path

### 5. Higher return resolutions

What we tried:

- pushed benchmark modes around `960x540`, `1280` return width, and higher bitrate settings

Why:

- expected sharper returned image

What happened:

- `960x540` often increased lag materially
- more quality pressure frequently produced worse overall usability
- stability and latency were usually better at `640x360`

Status:

- avoid using `960x540` as the default benchmark right now
- treat `640x360 @ 15 FPS` as the baseline until a deeper pipeline improvement lands

### 6. Decoder texture diagnostics

What we tried:

- added overlay diagnostics for:
  - remote buffer kind
  - buffer class
  - texture id / texture type

Why:

- determine whether Android WebRTC is already giving texture-backed frames internally

What happened:

- some runs showed `unknown` / `n/a`
- at least one of those runs was contaminated by stale Android plugin build outputs

Status:

- rerun only after plugin cleanup + fresh Unity Android rebuild
- do not draw conclusions from stale-build runs

### 7. July 9 connection audit

What we checked:

- laptop server was listening on port `3000`
- ngrok tunnel was alive at `https://d531-50-147-174-194.ngrok-free.app`
- scene override URL already pointed to that tunnel
- prefab URL was stale and has now been synced

What happened:

- a clean Android relaunch showed the Quest app losing focus immediately
- the log sequence included:
  - `HasFocus = 0`
  - `APP_CMD_TERM_WINDOW`
  - `APP_CMD_STOP`
- system MR logs reported screen / passthrough / depth as off or paused
- no QuestVisionStream connection ever reached the laptop server during that run

Conclusion:

- the latest "nothing connected / toggle does nothing" symptom is consistent with an invalid paused-app run, not a confirmed laptop-server outage

Status:

- keep server/tunnel as-is
- next trustworthy test must be done while wearing the headset and keeping the app foregrounded

### 8. July 9 bridge init retry hardening

What we changed:

- changed `QuestVisionStreamBridge` from one-shot static plugin construction to lazy initialization with retry
- added throttled diagnostics so bridge failures report the last init error instead of only repeating `plugin unavailable`

Why:

- logs showed the app could stay foregrounded and start streaming logic, but the Android bridge still remained null
- the old bridge only tried to create the plugin once; if `UnityPlayer.currentActivity` or plugin startup was not ready at that instant, the whole session stayed broken

What happened:

- this does not yet prove the runtime issue is solved
- it gives the next rebuild a real chance to recover after focus returns and should expose the actual init failure if it still cannot build the plugin object

Status:

- keep
- next rebuild/run should be judged by whether `QuestVisionStreamBridge initialized` appears and whether `plugin unavailable` disappears

### 9. July 9 Android runtime class packaging fix

What we found:

- the app stayed focused
- the bridge retry logic exposed the real failure:
  - `java.lang.ClassNotFoundException: com.questvisionstream.QuestVisionStreamManager`
- Unity's staged Gradle build did compile `QuestVisionStreamManager.class`
- but the final installed APK still did not contain that class at runtime

What we changed:

- restored a real runtime JAR to:
  - `unity/TRI_Project/Assets/Plugins/Android/QuestVisionStreamPlugin.androidlib/libs/questvisionstream-plugin.jar`
- source of that JAR:
  - extracted `classes.jar` from the staged built AAR:
    - `build/outputs/aar/questvisionstream-plugin-release.aar`

Why:

- the previous empty / missing runtime JAR state is consistent with the exact runtime `ClassNotFoundException`

Status:

- keep for the next rebuild test
- if the next build still reports class-not-found, the next step is to inspect Unity's final APK packaging path rather than the bridge logic

## Known loop-prevention notes

- Do not conclude anything from a run where the remote track never becomes active.
- Do not trust Android plugin behavior after Kotlin edits unless a fresh Android rebuild happened after `tools/clean_android_plugin_state.sh`.
- Do not switch multiple major variables at once when comparing quality.
- Use `flat return view` first, then only move to `world-aware` after flat behavior is understood.
- Treat “it still looks bad” as needing exact overlay state, not just a visual impression.

## Open issues

> Historical list. Stereo and depth were subsequently tested; see
> `attempted-approaches-and-lessons.md` for their disposition.

- We still need a trustworthy answer on whether the returned WebRTC frames can be exposed to Unity through a GPU-backed texture bridge.
- We still need one clean decoder-texture diagnostic run after the Android plugin stale-build issue is fully cleared.
- We still need to answer stereo availability and depth availability separately from image-quality tuning.

## Historical next recommended steps

1. Fresh Unity Android rebuild after plugin cleanup.
2. Clean flat return test with:
   - `640x360 @ 15 FPS`
   - `processor = identity`
   - `return-video-path = webrtc`
3. Record:
   - remote track state
   - remote buffer
   - buffer class
   - texture id / type
4. Only after that decide whether the next implementation step is:
   - GPU/external-texture bridge work
   - or a more efficient CPU fallback path
