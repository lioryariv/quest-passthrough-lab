# TRI Quest Passthrough Runbook

## Supported Runtime Path

`DecartPassthroughStreamer` is the single supported Quest sender. It captures
Meta's passthrough `WebCamTexture` through a private Unity camera and sends that
camera over Unity WebRTC. The old `PCAVideoStreamer` Android plugin is retired.

```text
Quest camera -> Decart private capture camera -> WebRTC -> laptop processor
-> WebRTC return track -> SimpleWebRTC RawImage -> Unity display mode
```

## Prerequisites

- Unity `6000.4.10f1`
- Quest visible in `adb devices`
- Python environment with the laptop server dependencies
- ngrok or another public TLS tunnel
- Current tunnel URL entered in the `DecartPassthroughStreamer` Inspector

## Start a Clean Test

Expected time: 5 minutes.

1. In a terminal:

```bash
cd /Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/laptop/QuestVisionStreamServer
python3 server.py --processor identity --return-mode frames --return-video-path webrtc --webrtc-video-codec vp8
```

2. In a second terminal:

```bash
ngrok http 3000
```

3. Copy the forwarding host into Unity as `wss://<host>.ngrok-free.app`.
4. In Unity, open `Assets/QuestVisionStreamSamples/StaticObjectDetection/StaticObjectDetection.unity`.
5. Select `DecartPassthroughStreamer` and confirm its signaling URL is current.
6. Use `Build And Run`.
7. On the headset, click either thumbstick to cycle Normal, Flat, Curved, Camera-correct, World-aware, and Depth views.

Use **Flat return view** to benchmark sharpness and latency. Other returned views
add geometry or projection effects and cannot diagnose transport quality by themselves.

## Active Decart Settings

The active prefab is:

`unity/TRI_Project/Assets/QuestVisionStream/Prefabs/DecartPassthroughStreamer.prefab`

Current defaults:

- requested stream size: `1280x960`
- preserve passthrough aspect: enabled
- bitrate range: `2-6 Mbps`
- maximum framerate: `24 FPS`
- preferred outbound codec: VP8

The actual output can be smaller than the requested size when aspect preservation
is enabled. Read the in-headset overlay to verify source, return, and display sizes.

## Common Checks

| Symptom | Check first |
| --- | --- |
| No returned frame | Server is already running, ngrok URL is current, and Unity uses the same `wss://` URL |
| Connection timeout | Headset has Wi-Fi, ngrok is running, and port `3000` is listening |
| Upside-down return image | Toggle `flipReceivedVideoVertically` on `DecartPassthroughStreamer` |
| Return image is soft or slow | Test `identity` in Flat view, record return size / receive FPS / frame age |
| Normal view is clearer | Expected: it uses Meta's internal passthrough pipeline instead of the network round trip |

## Stop the Session

1. Quit the Quest app.
2. Press `Ctrl+C` in the server terminal.
3. Press `Ctrl+C` in the ngrok terminal.

## Historical Note

Older screenshots and documents may mention `PCAVideoStreamer`, the
QuestVisionStream Android bridge, or data-channel image return. Those are not
part of the supported runtime path after the 2026-07-19 cleanup.
