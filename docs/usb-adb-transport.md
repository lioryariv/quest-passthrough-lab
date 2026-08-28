# USB ADB Reverse Transport

This is the wired alternative to the normal Wi-Fi / ngrok / WebRTC path. The
Quest still runs the native Android app and owns passthrough-camera access. A
single full-duplex WebSocket carries JPEG frames over the USB debugging cable.

```text
Quest camera -> Unity private capture camera -> JPEG -> ws://127.0.0.1:8765
  -> adb reverse over USB -> Mac processor -> returned JPEG -> Quest Unity view
```

It is a reproducible development/research transport, not a replacement for a
shipping USB networking stack.

## Why this route

- removes Wi-Fi, ngrok, TLS tunnel management, ICE, and public signaling from
  the frame path;
- preserves the native Quest Android camera API that the project already uses;
- makes the transport cost measurable separately from the WebRTC baseline.

The deferred Windows/Horizon Link option is not the current implementation
path because it requires a physical Windows host, is developer-only, and the
public Unity documentation does not support GPU camera-image acquisition over
Quest Link. Revisit that comparison only when a compatible lab Windows PC is
available for a controlled raw-image and latency test.

## Select USB instead of Wi-Fi

1. In `StaticObjectDetection.unity`, select `DecartPassthroughStreamer`.
2. Disable `DecartStylePassthroughStreamer`.
3. Add `UsbAdbPassthroughStreamer` to the same GameObject.
4. Leave its endpoint as `ws://127.0.0.1:8765`. The scene's current controlled
   JPEG test is `768x768`, `15 FPS`, JPEG quality `95`.

To return to Wi-Fi, disable `UsbAdbPassthroughStreamer` and re-enable
`DecartStylePassthroughStreamer`. Do not enable both senders together.

## Start a wired test

1. Connect the Quest by a data-capable USB cable and confirm `adb devices`
   shows it as `device`.

2. Activate the project's Python environment, then from the repository root run
   the host-only server:

```bash
cd laptop/QuestVisionStreamServer
python usb_adb_server.py --processor identity --jpeg-quality 95
```

A local preview window opens once frames start arriving. By default it mirrors
the headset: it shows the returned frame the Quest is displaying, so a bad
return is visible without putting the headset on. Use `--preview-mode source`
for the raw camera frame or `--preview-mode both` to compare a processor
against its input side by side. The window follows `ENABLE_DISPLAY` in
`config.py` and can be overridden per run with `--display` / `--no-display`.
Press `q` to close it; streaming continues. Drawing happens after the frame is
sent, so it does not add return latency, but use `--no-display` when recording
the throughput numbers in the table below.

3. In a second terminal, create the device-to-Mac USB mapping:

```bash
adb reverse tcp:8765 tcp:8765
adb reverse --list
```

4. Build and run the native Quest Android app. Do not start ngrok or the normal
   WebRTC server for this test.

5. Test `return view (flat)` first. Record returned resolution, receive FPS,
   frame age, and visual orientation before testing curved or depth modes.

If the returned image is vertically inverted, restart the server with
`--flip-vertical`; do not add a second Unity-side flip before confirming the
baseline.

## Systematic quality search

The resolution fields are maximum dimensions, not an instruction to stretch the
camera image. With aspect preservation enabled, request a square size for a
square camera image. Do not maximize resolution, JPEG quality, and FPS at the
same time: that would not identify the limiting stage.

Keep JPEG quality at `95` in both Unity and the server, then find the highest
resolution that sustains the target cadence. Test each setting for two minutes,
record `rate`, `in`, `out`, and `dropped`, and accept it only if return rate is
at least 95% of target with no growing frame delay. If the high endpoint fails,
bisect the resolution range; after a stable resolution is found, use the same
method to find the highest comfortable FPS.

| Rung | Stream size | JPEG quality | FPS | Purpose |
| --- | --- | --- | --- | --- |
| Baseline | 360x360 | 85 | 15 | Previous successful wired baseline |
| JPEG diffusion baseline | 768x768 | 95 | 15 | Current test: reduce Quest JPEG/readback load while retaining a useful full frame |
| Quality 1 | 960x960 | 95 | 15 | Prior sharpness baseline; measured below 15 FPS |
| Quality 2 | 1120x1120 | 95 | 15 | Prior high-quality test; measured below 15 FPS |
| Quality 3 | stable resolution | 95 | 20 then 30 | FPS search after resolution is fixed |

Advance only when `dropped` stays near zero and returned motion remains
comfortable. USB bandwidth alone is not the only limit: Quest-side JPEG
encode/readback and returned-image decode can become the bottleneck. The
Passthrough Camera API itself also has its own available camera configurations;
do not request a size larger than the configuration actually reported by the
headset.

### Recorded results

- **2026-08-15 — Quality 1 passed:** USB ADB reverse, identity processor,
  `960x960`, target `15 FPS`, JPEG quality `95` on both Quest and host return.
  The measured return rate was about `11.0 FPS`, with `19.1–19.3 Mbps` in each
  direction and zero dropped frames. The returned view was qualitatively sharp
  and stable in-headset.
- **2026-08-15 — Quality 2 passed visually, missed cadence target:**
  `1280x1280`, target `15 FPS`, JPEG quality `95`. Measured return rate was
  `9.1–9.2 FPS`, with `29.7–30.7 Mbps` in each direction and zero drops. The
  returned view still looked good with no perceived lag, but it does not meet
  the 15-FPS target.
- **Transport conclusion:** the observed combined application payload at
  `1280x1280` is about `61 Mbps`, well below the currently negotiated
  `480 Mbps` USB link. The immediate limit is therefore upstream Quest capture
  / JPEG work or host return encoding, not raw USB capacity. Server logs now
  include `pipeline` time to distinguish host work from the Quest-side limit.
- **Next test:** `768x768`, target `15 FPS`, JPEG quality `95`. This changes
  only resolution from the earlier tests and is the current JPEG/diffusion
  baseline candidate.

## Limits of this first implementation

- JPEG encode/decode and TCP head-of-line blocking are deliberate baseline
  costs; this is not yet a zero-copy or hardware-video transport.
- The server currently rejects heavy processors such as diffusion so that a
  slow model cannot silently build stale USB-frame latency.
- ADB reverse mapping disappears when the cable/device connection resets; run
  it again before each session.
