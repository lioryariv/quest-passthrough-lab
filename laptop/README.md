# Laptop service

The active laptop service is `QuestVisionStreamServer/`.

Start with the repo-level runbook:

- `../docs/STATUS.md` — current architecture and limitations
- `../docs/tri-questvisionstream-runbook.md` — five-minute test
- `QuestVisionStreamServer/server.py` — server entry point

The server receives the Quest WebRTC video track, runs the selected processor,
and returns a WebRTC video track and/or detection metadata.
