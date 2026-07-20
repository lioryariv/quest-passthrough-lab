# Diffusion Return-View POC

This POC stylizes Quest passthrough frames on the laptop or FarmShare, then
returns each completed image through the existing WebRTC return track. It is
not real-time video diffusion: each generated image is independent and will
flicker during motion.

## Design

```text
Quest -> existing Unity WebRTC -> laptop VideoProcessor
    -> latest-frame-wins diffusion worker -> existing WebRTC return track -> Quest
```

The worker has one pending-input slot. If a new Quest frame arrives while
diffusion is running, it replaces the older pending frame. This keeps motion
responsive instead of returning a long queue of stale stylizations.

Defaults are intentionally small and fixed:

- model: `SimianLuo/LCM_Dreamshaper_v7`
- image-to-image prompt: `watercolor illustration, clean expressive brushwork`
- output: `384x216`
- LCM steps: `4`
- strength: `0.35`
- target: `1` generated frame per second

## Local M1 Pro Gate

The local processor uses PyTorch MPS. It never silently falls back to CPU.

```bash
cd /Users/tyleryu/Repos/UnityGames/quest-passthrough-lab/laptop/QuestVisionStreamServer
/Users/tyleryu/miniconda3/envs/questvisionstream/bin/python tools/check_mps.py
```

Only continue locally when `mps_available=True` **in a normal macOS Terminal**.
Codex's macOS sandbox can report a false `mps_available=False`; an unsandboxed
smoke test on this MacBook confirmed that MPS is available and working.

When MPS is available, install the new dependencies once:

```bash
/Users/tyleryu/miniconda3/envs/questvisionstream/bin/python -m pip install -r requirements.txt
```

Then start the POC:

```bash
/Users/tyleryu/miniconda3/envs/questvisionstream/bin/python server.py \
  --processor diffusion \
  --diffusion-backend local-mps \
  --return-mode frames \
  --return-video-path webrtc \
  --return-max-width 384 \
  --webrtc-video-codec vp8
```

The first frame includes model download/load time. Judge latency only after the
second generated image. The headset overlay should show `Processor: diffusion`,
the backend, processing time, and dropped input-frame count.

## FarmShare Fallback

Keep the laptop server and ngrok tunnel as the only public Quest endpoint.
FarmShare runs a localhost-only worker on an allocated GPU. Forward that port
back to the laptop through SSH.

1. Request one interactive FarmShare GPU node and note `hostname`.
2. On the GPU node, clone or copy this repo, create an environment with the
   dependencies from `requirements.txt`, then run:

```bash
python farmshare_diffusion_worker.py --host 127.0.0.1 --port 8765
```

3. On the MacBook, forward the worker port through a FarmShare login host:

```bash
ssh -N -L 8765:<gpu-node-hostname>:8765 <SUNetID>@<farmshare-login-host>
```

4. On the MacBook, run the normal Quest server with the remote backend:

```bash
/Users/tyleryu/miniconda3/envs/questvisionstream/bin/python server.py \
  --processor diffusion \
  --diffusion-backend remote-farmshare \
  --diffusion-remote-url ws://127.0.0.1:8765 \
  --return-mode frames \
  --return-video-path webrtc \
  --return-max-width 384 \
  --webrtc-video-codec vp8
```

## POC Success Check

- A flat return frame visibly changes according to the prompt.
- The Quest remains responsive while processing.
- `Dropped` can increase during motion; that is expected and confirms stale
  input is being discarded.
- Compare only steady-state frames: backend processing time, frame age, dropped
  count, and visible stylization.
- Do not call it real-time diffusion until the remote backend returns at least
  two stylized frames per second with bounded frame age.
