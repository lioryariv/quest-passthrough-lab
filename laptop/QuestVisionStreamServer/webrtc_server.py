import asyncio
import json
import websockets
from aiortc import (
    RTCPeerConnection,
    RTCSessionDescription,
    RTCConfiguration,
    RTCIceServer,
    RTCDataChannel,
    RTCRtpSender,
)
from aiortc.sdp import candidate_from_sdp, candidate_to_sdp
from processors.factory import create_processor, list_available_processors
from return_video_track import ProcessedReturnVideoTrack
from video_processor import VideoProcessor

class WebRTCServer:
    def __init__(
        self,
        host: str = "0.0.0.0",
        port: int = 3000,
        video_processor: VideoProcessor = None,
        preferred_video_codec: str = "h264",
    ):
        self.host = host
        self.port = port
        self.video_processor = video_processor or VideoProcessor()
        self.pcs = set()
        from typing import Optional
        self.detections_channel: Optional[RTCDataChannel] = None
        self.available_processors = list_available_processors()
        self.preferred_video_codec = (preferred_video_codec or "h264").lower()
    
    def set_video_processor(self, video_processor: VideoProcessor):
        self.video_processor = video_processor

    def _build_processor_state_payload(self, *, ok: bool = True, message: str = ""):
        return {
            "type": "processor_state",
            "ok": ok,
            "message": message,
            "processor": self.video_processor.get_processor_name(),
            "available_processors": self.available_processors,
        }

    def _send_processor_state(self, channel: RTCDataChannel, *, ok: bool = True, message: str = ""):
        if channel is None or channel.readyState != "open":
            return
        try:
            channel.send(json.dumps(self._build_processor_state_payload(ok=ok, message=message)))
        except Exception as e:
            print(f"[Control] Failed to send processor state: {e}")

    def _try_handle_control_message(self, channel: RTCDataChannel, message: str) -> bool:
        try:
            payload = json.loads(message)
        except Exception:
            return False

        if not isinstance(payload, dict) or payload.get("type") != "control":
            return False

        action = str(payload.get("action", "")).strip().lower()
        if action == "get_processor_state":
            self._send_processor_state(channel, ok=True, message="state")
            return True

        if action == "set_processor":
            requested = str(payload.get("processor", "")).strip().lower()
            if not requested:
                self._send_processor_state(channel, ok=False, message="missing processor")
                return True

            processor = create_processor(requested)
            if processor is None:
                self._send_processor_state(channel, ok=False, message=f"unknown processor: {requested}")
                return True

            self.video_processor.set_processor(processor)
            self._send_processor_state(channel, ok=True, message=f"processor set to {requested}")
            return True

        self._send_processor_state(channel, ok=False, message=f"unknown action: {action}")
        return True

    @staticmethod
    def _prefer_codec_for_video(pc: RTCPeerConnection, preferred_video_codec: str):
        try:
            video_codecs = RTCRtpSender.getCapabilities("video").codecs
            preferred_mime = "video/vp8" if preferred_video_codec == "vp8" else "video/h264"
            preferred = [codec for codec in video_codecs if codec.mimeType.lower() == preferred_mime]
            fallback = [codec for codec in video_codecs if codec.mimeType.lower() != preferred_mime]
            ordered = preferred + fallback
            if not preferred:
                print(f"[WebRTC] No {preferred_mime.upper()} codecs available in aiortc capabilities")
                return

            for transceiver in pc.getTransceivers():
                kind = getattr(transceiver, "kind", None)
                if kind == "video":
                    transceiver.setCodecPreferences(ordered)
            print(
                f"[WebRTC] Preferred {preferred_mime.upper()} for "
                f"{len([t for t in pc.getTransceivers() if getattr(t, 'kind', None) == 'video'])} video transceivers")
        except Exception as e:
            print(f"[WebRTC] Failed to prefer {preferred_video_codec}: {e}")
    
    async def handle_signaling(self, websocket):
        print("[WebRTC] Quest connected")
        
        # Configure WebRTC with STUN server
        config = RTCConfiguration(
            iceServers=[
                RTCIceServer(urls=["stun:stun.l.google.com:19302"]),
                RTCIceServer(
                    urls=["turn:openrelay.metered.ca:443?transport=tcp"],
                    username="openrelayproject",
                    credential="openrelayproject",
                ),
            ]
        )
        pc = RTCPeerConnection(configuration=config)
        self.pcs.add(pc)
        return_video_track = None
        if self.video_processor.send_webrtc_frames:
            return_video_track = ProcessedReturnVideoTrack()
            self.video_processor.set_return_video_track(return_video_track)
            pc.addTrack(return_video_track)
            print("[WebRTC] Added processed return video track")
        else:
            self.video_processor.set_return_video_track(None)
            print("[WebRTC] Return video track disabled for this run")
        
        offer_received = False
        video_task = None
        stats_task = None
        
        @pc.on("iceconnectionstatechange")
        async def on_ice_state_change():
            print(f"[WebRTC] ICE: {pc.iceConnectionState}")
        
        @pc.on("connectionstatechange")
        async def on_connection_state_change():
            print(f"[WebRTC] PC: {pc.connectionState}")

        async def log_connection_stats():
            while True:
                await asyncio.sleep(5)
                try:
                    stats = await pc.getStats()
                except Exception as e:
                    print(f"[QualityBenchmark] stats-error={e}")
                    continue

                inbound_line = None
                outbound_line = None
                remote_inbound_line = None
                selected_pair_line = None
                local_candidates = {}
                remote_candidates = {}

                for stat in stats.values():
                    stat_type = getattr(stat, "type", "")
                    stat_id = getattr(stat, "id", None)
                    if stat_type == "local-candidate" and stat_id:
                        local_candidates[stat_id] = stat
                    elif stat_type == "remote-candidate" and stat_id:
                        remote_candidates[stat_id] = stat

                for stat in stats.values():
                    stat_type = getattr(stat, "type", "")
                    kind = getattr(stat, "kind", "")
                    if stat_type == "inbound-rtp" and kind == "video":
                        packets_lost = getattr(stat, "packetsLost", 0)
                        jitter = getattr(stat, "jitter", 0.0)
                        bytes_received = getattr(stat, "bytesReceived", 0)
                        inbound_line = f"[QualityBenchmark] webrtc-inbound lost={packets_lost} jitter={jitter} bytes={bytes_received}"
                    elif stat_type == "outbound-rtp" and kind == "video":
                        packets_sent = getattr(stat, "packetsSent", 0)
                        bytes_sent = getattr(stat, "bytesSent", 0)
                        outbound_line = f"[QualityBenchmark] webrtc-outbound sent={packets_sent} bytes={bytes_sent}"
                    elif stat_type == "remote-inbound-rtp" and kind == "video":
                        packets_lost = getattr(stat, "packetsLost", 0)
                        jitter = getattr(stat, "jitter", 0.0)
                        rtt = getattr(stat, "roundTripTime", None)
                        fraction_lost = getattr(stat, "fractionLost", None)
                        remote_inbound_line = (
                            "[QualityBenchmark] webrtc-remote-inbound "
                            f"lost={packets_lost} jitter={jitter} "
                            f"rtt={rtt} fractionLost={fraction_lost}"
                        )
                    elif stat_type == "candidate-pair":
                        nominated = getattr(stat, "nominated", False)
                        state = getattr(stat, "state", "")
                        selected = getattr(stat, "selected", False)
                        if state == "succeeded" and (nominated or selected):
                            local_id = getattr(stat, "localCandidateId", None)
                            remote_id = getattr(stat, "remoteCandidateId", None)
                            local = local_candidates.get(local_id)
                            remote = remote_candidates.get(remote_id)
                            local_type = getattr(local, "candidateType", "unknown") if local else "unknown"
                            remote_type = getattr(remote, "candidateType", "unknown") if remote else "unknown"
                            local_protocol = getattr(local, "protocol", "unknown") if local else "unknown"
                            remote_protocol = getattr(remote, "protocol", "unknown") if remote else "unknown"
                            current_rtt = getattr(stat, "currentRoundTripTime", None)
                            available_outgoing = getattr(stat, "availableOutgoingBitrate", None)
                            selected_pair_line = (
                                "[QualityBenchmark] candidate-pair "
                                f"local={local_type}/{local_protocol} "
                                f"remote={remote_type}/{remote_protocol} "
                                f"rtt={current_rtt} "
                                f"availableOut={available_outgoing}"
                            )

                if inbound_line:
                    print(inbound_line)
                if outbound_line:
                    print(outbound_line)
                if remote_inbound_line:
                    print(remote_inbound_line)
                if selected_pair_line:
                    print(selected_pair_line)
        
        @pc.on("track")
        async def on_track(track):
            print(f"[WebRTC] Track: {track.kind}")
            if track.kind == "video":
                print(f"[WebRTC] Video: {track.id}")
                # Start video processing in separate task
                nonlocal video_task
                video_task = asyncio.create_task(
                    self.video_processor.process_video_stream(track)
                )
                print("[WebRTC] Processing started")

        @pc.on("datachannel")
        def on_datachannel(channel: RTCDataChannel):
            print(f"[WebRTC] DC: {channel.label}")
            if channel.label == "detections":
                self.detections_channel = channel
                @channel.on("open")
                def _on_open():
                    try:
                        channel.send(json.dumps({"type": "ready"}))
                        self._send_processor_state(channel, ok=True, message="channel-open")
                    except Exception:
                        pass
                @channel.on("message")
                def _on_message(message):
                    if isinstance(message, bytes):
                        return
                    if self._try_handle_control_message(channel, message):
                        return
                    return

        @pc.on("icecandidate")
        async def on_icecandidate(cand):
            if cand is None:
                return
            payload = {
                "type": "candidate",
                "candidate": candidate_to_sdp(cand),
                "sdpMid": cand.sdpMid,
                "sdpMLineIndex": cand.sdpMLineIndex,
            }
            try:
                await websocket.send(json.dumps(payload))
                await websocket.send(json.dumps({
                    "type": "ice-candidate",
                    "candidate": {
                        "candidate": candidate_to_sdp(cand),
                        "sdpMid": cand.sdpMid,
                        "sdpMLineIndex": cand.sdpMLineIndex,
                    },
                }))
            except Exception:
                pass
        
        try:
            async for message in websocket:
                data = json.loads(message)
                # messages: offer | candidate
                
                if data["type"] == "offer":
                    if offer_received:
                        # ignore duplicate
                        continue
                    
                    offer_received = True
                    print("[WebRTC] Offer")
                    
                    offer = RTCSessionDescription(sdp=data["sdp"], type="offer")
                    await pc.setRemoteDescription(offer)
                    self._prefer_codec_for_video(pc, self.preferred_video_codec)
                    print(f"[WebRTC] Remote offer transceivers: {len(pc.getTransceivers())}")
                    for index, transceiver in enumerate(pc.getTransceivers()):
                        direction = getattr(transceiver, "direction", "unknown")
                        current_direction = getattr(transceiver, "currentDirection", None)
                        kind_name = "unknown"
                        receiver = getattr(transceiver, "receiver", None)
                        receiver_track = getattr(receiver, "track", None)
                        if receiver_track is not None:
                            kind_name = getattr(receiver_track, "kind", "unknown")
                        print(
                            f"[WebRTC] Offer m-line {index}: kind={kind_name} direction={direction} current={current_direction}"
                        )
                    
                    answer = await pc.createAnswer()
                    await pc.setLocalDescription(answer)
                    print(f"[WebRTC] Local answer transceivers: {len(pc.getTransceivers())}")
                    
                    response = {"type": "answer", "sdp": pc.localDescription.sdp}
                    await websocket.send(json.dumps(response))
                    print("[WebRTC] Answer")
                    if stats_task is None:
                        stats_task = asyncio.create_task(log_connection_stats())
                
                elif data["type"] == "candidate":
                    # add remote candidate
                    cand = candidate_from_sdp(data["candidate"])
                    cand.sdpMid = data["sdpMid"]
                    cand.sdpMLineIndex = int(data["sdpMLineIndex"])
                    await pc.addIceCandidate(cand)
                elif data["type"] == "ice-candidate":
                    nested = data.get("candidate") or {}
                    candidate_sdp = nested.get("candidate", "")
                    if not candidate_sdp:
                        continue
                    cand = candidate_from_sdp(candidate_sdp)
                    cand.sdpMid = nested.get("sdpMid")
                    cand.sdpMLineIndex = int(nested.get("sdpMLineIndex", 0))
                    await pc.addIceCandidate(cand)
                elif data["type"] == "prompt":
                    print(f"[Control] Decart-style prompt received: {data.get('prompt', '')[:120]}")
        
        except websockets.ConnectionClosed:
            print("[WebRTC] Quest disconnected")
        except Exception as e:
            print(f"[WebRTC] Error: {e}")
        finally:
            # Clean up video processing task
            if video_task and not video_task.done():
                video_task.cancel()
                try:
                    await video_task
                except asyncio.CancelledError:
                    pass
            if stats_task and not stats_task.done():
                stats_task.cancel()
                try:
                    await stats_task
                except asyncio.CancelledError:
                    pass
            
            if self.video_processor.return_video_track is return_video_track:
                self.video_processor.set_return_video_track(None)
            await pc.close()
            self.pcs.discard(pc)
            self.video_processor.cleanup()
    
    async def start(self):
        print(f"[WebRTC] Starting server on {self.host}:{self.port}")
        
        async with websockets.serve(
            self.handle_signaling, 
            self.host, 
            self.port, 
            ping_interval=20, 
            ping_timeout=20
        ):
            await asyncio.Future()
    
    def cleanup(self):
        for pc in self.pcs:
            asyncio.create_task(pc.close())
        self.pcs.clear()
        self.video_processor.cleanup() 
