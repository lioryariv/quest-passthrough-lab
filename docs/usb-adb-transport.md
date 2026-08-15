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
4. Leave its endpoint as `ws://127.0.0.1:8765`. The scene's current quality
   test is `960x960`, `15 FPS`, JPEG quality `95`.

To return to Wi-Fi, disable `UsbAdbPassthroughStreamer` and re-enable
`DecartStylePassthroughStreamer`. Do not enable both senders together.

## Start a wired test

1. Connect the Quest by a data-capable USB cable and confirm `adb devices`
   shows it as `device`.

2. Activate the project's Python environment, then from the repository root run
   the host-only server:

```bash
cd laptop/QuestVisionStreamServer
python usb_adb_server.py --processor identity
```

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

## Quality ladder

The resolution fields are maximum dimensions, not an instruction to stretch the
camera image. With aspect preservation enabled, request a square size for a
square camera image. Change one rung at a time, rebuild, and record the server
`rate`, `in`, `out`, and `dropped` fields for at least one minute.

| Rung | Stream size | JPEG quality | FPS | Purpose |
| --- | --- | --- | --- | --- |
| Baseline | 360x360 | 85 | 15 | Previous successful wired baseline |
| Quality 1 | 960x960 | 95 | 15 | Current test: improve visible detail while retaining realtime cadence |
| Quality 2 | 1280x1280 | 95 | 10 | Test native-camera-scale detail at a conservative cadence |

Advance only when `dropped` stays near zero and returned motion remains
comfortable. USB bandwidth alone is not the only limit: Quest-side JPEG
encode/readback and returned-image decode can become the bottleneck.

## Limits of this first implementation

- JPEG encode/decode and TCP head-of-line blocking are deliberate baseline
  costs; this is not yet a zero-copy or hardware-video transport.
- The server currently rejects heavy processors such as diffusion so that a
  slow model cannot silently build stale USB-frame latency.
- ADB reverse mapping disappears when the cable/device connection resets; run
  it again before each session.
