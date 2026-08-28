import asyncio
import base64
import json
from typing import Any, Callable, Dict, Optional

import cv2

from processors.base import FrameProcessor, ProcessorResult


class VideoProcessor:
    def __init__(
        self,
        processor: FrameProcessor,
        enable_display: bool = True,
        flip_vertical: bool = True,
        flip_horizontal: bool = False,
        rotate_180: bool = False,
        log_interval: int = 30,
        return_stride: int = 1,
        return_max_width: int = 0,
        jpeg_quality: int = 92,
        return_format: str = "auto",
        send_data_channel_frames: bool = True,
        send_webrtc_frames: bool = True,
        data_channel_frame_transport: str = "json-base64",
        flip_webrtc_return_vertically: bool = False,
    ):
        self.processor = processor
        self.enable_display = enable_display
        self.flip_vertical = flip_vertical
        self.flip_horizontal = flip_horizontal
        self.rotate_180 = rotate_180
        self.log_interval = log_interval
        self.return_stride = max(1, return_stride)
        self.return_max_width = 0 if return_max_width <= 0 else return_max_width
        self.jpeg_quality = max(1, min(100, jpeg_quality))
        self.return_format = return_format
        self.send_data_channel_frames = send_data_channel_frames
        self.send_webrtc_frames = send_webrtc_frames
        self.data_channel_frame_transport = data_channel_frame_transport
        # This applies only to the WebRTC return track. Data-channel images use
        # Unity's normal Texture2D orientation and must not inherit this transform.
        self.flip_webrtc_return_vertically = flip_webrtc_return_vertically

        self.frame_count = 0
        self.last_fps_time = 0
        self.fps_frame_count = 0
        self.data_channel_sender: Optional[Callable[[Dict[str, Any]], None]] = None
        self.data_channel_binary_sender: Optional[Callable[[bytes], None]] = None
        self.return_video_track = None
        self._last_inbound_resolution = None
        self._last_return_resolution = None
        self._return_frames_pushed = 0
        self._last_return_fps_time = 0.0
        self._last_canonical_line = None
        self._dropped_heavy_input_frames = 0

    def get_processor_name(self) -> str:
        return getattr(self.processor, "name", "unknown")

    def set_processor(self, processor: FrameProcessor) -> None:
        self.processor = processor
        print(f"[Control] Active processor set to {self.get_processor_name()}")

    def set_data_channel_sender(self, sender: Callable[[Dict[str, Any]], None]):
        self.data_channel_sender = sender

    def set_data_channel_binary_sender(self, sender: Callable[[bytes], None]):
        self.data_channel_binary_sender = sender

    def set_return_video_track(self, track):
        self.return_video_track = track

    def process_frame(self, frame) -> Optional[Any]:
        try:
            # aiortc/FFmpeg hands us a decoded video frame. BGR24 is the
            # OpenCV-friendly CPU representation used by every processor.
            # This conversion is a real cost; a future zero-copy GPU path
            # would replace it, but it is not silently happening today.
            img = frame.to_ndarray(format="bgr24")
            if img is None or img.size == 0:
                return None

            if self.rotate_180:
                img = cv2.rotate(img, cv2.ROTATE_180)
            else:
                if self.flip_vertical:
                    img = cv2.flip(img, 0)
                if self.flip_horizontal:
                    img = cv2.flip(img, 1)

            return img
        except Exception as e:
            print(f"[VideoProcessor] Error processing frame: {e}")
            return None

    def display_frame(self, img) -> bool:
        if not self.enable_display:
            return True

        cv2.imshow("Quest Passthrough Lab", img)
        key = cv2.waitKey(1) & 0xFF
        return key != ord("q")

    def log_frame_info(self, frame, fps: float):
        if self.frame_count % self.log_interval == 0:
            print(f"[QualityBenchmark] inbound frame={self.frame_count} source={frame.width}x{frame.height} recv_fps={fps:.1f}")

    def _resize_for_return(self, img):
        height, width = img.shape[:2]
        if self.return_max_width <= 0 or width <= self.return_max_width:
            return img

        # One explicit return cap keeps encoder dimensions stable. Do not let
        # individual processors choose their own output size during a run.
        scale = self.return_max_width / float(width)
        new_width = self.return_max_width
        new_height = max(1, int(round(height * scale)))
        return cv2.resize(img, (new_width, new_height), interpolation=cv2.INTER_AREA)

    def _encode_return_frame(self, img, result: ProcessorResult):
        resized = self._resize_for_return(img)
        if self.return_format == "png":
            use_png = True
        elif self.return_format == "jpeg":
            use_png = False
        else:
            use_png = result.kind in ("edges", "identity")
        extension = ".png" if use_png else ".jpg"
        params = (
            [int(cv2.IMWRITE_PNG_COMPRESSION), 2]
            if use_png
            else [int(cv2.IMWRITE_JPEG_QUALITY), self.jpeg_quality]
        )
        mime = "image/png" if use_png else "image/jpeg"
        success, encoded = cv2.imencode(extension, resized, params)
        if not success:
            return None, None, None, None

        encoded_bytes = encoded.tobytes()
        encoded_base64 = base64.b64encode(encoded_bytes).decode("ascii")
        return resized, encoded_bytes, encoded_base64, mime

    def _prepare_return_image(self, img):
        prepared = self._resize_for_return(img)
        if self.flip_webrtc_return_vertically:
            # Correct once at the laptop/video-frame boundary. The Quest decoder is
            # deliberately configured not to add a second, timing-dependent flip.
            prepared = cv2.flip(prepared, 0)
        return prepared

    def _send_payload(self, payload: Dict[str, Any]):
        if self.data_channel_sender is None:
            return
        try:
            self.data_channel_sender(payload)
        except Exception as e:
            print(f"[VideoProcessor] Failed to send payload: {e}")

    def _send_detections(self, result: ProcessorResult, frame_index: int, width: int, height: int):
        if not result.detections:
            return

        metadata = result.metadata or {}
        payload = {
            "type": "detections",
            "frame": frame_index,
            "width": int(width),
            "height": int(height),
            "processor": metadata.get("processor", self.processor.name),
            "processor_kind": metadata.get("kind", result.kind),
            "processing_ms": metadata.get("processing_ms", 0.0),
            "server_received_ms": metadata.get("server_received_ms", 0.0),
            "source_width": metadata.get("source_width", int(width)),
            "source_height": metadata.get("source_height", int(height)),
            "detections_count": metadata.get("detections_count", len(result.detections)),
            "detections": result.detections,
        }
        self._send_payload(payload)

    def _send_video_frame(self, result: ProcessorResult, frame_index: int):
        if (
            not self.send_data_channel_frames or
            result.image is None or
            (frame_index % self.return_stride) != 0
        ):
            return

        resized, encoded_bytes, encoded_base64, mime = self._encode_return_frame(result.image, result)
        if encoded_base64 is None or encoded_bytes is None or resized is None or mime is None:
            return

        height, width = resized.shape[:2]
        metadata = result.metadata or {}
        if self.data_channel_frame_transport == "binary":
            payload = {
                "type": "video_frame_binary_meta",
                "frame": frame_index,
                "width": int(width),
                "height": int(height),
                "mime": mime,
                "encoding": "binary",
                "payload_bytes": len(encoded_bytes),
                "processor": metadata.get("processor", self.processor.name),
                "processor_kind": metadata.get("kind", result.kind),
                "processing_ms": metadata.get("processing_ms", 0.0),
                "server_received_ms": metadata.get("server_received_ms", 0.0),
                "server_sent_ms": metadata.get("server_sent_ms", 0.0),
                "source_width": metadata.get("source_width", int(width)),
                "source_height": metadata.get("source_height", int(height)),
                "output_width": metadata.get("output_width", int(width)),
                "output_height": metadata.get("output_height", int(height)),
                "detections_count": metadata.get("detections_count", len(result.detections)),
                "metadata": metadata,
            }
            self._send_payload(payload)
            if self.data_channel_binary_sender is not None:
                try:
                    self.data_channel_binary_sender(encoded_bytes)
                except Exception as e:
                    print(f"[VideoProcessor] Failed to send binary frame payload: {e}")
            return

        payload = {
            "type": "video_frame",
            "frame": frame_index,
            "width": int(width),
            "height": int(height),
            "mime": mime,
            "encoding": "base64",
            "payload_bytes": len(encoded_base64),
            "processor": metadata.get("processor", self.processor.name),
            "processor_kind": metadata.get("kind", result.kind),
            "processing_ms": metadata.get("processing_ms", 0.0),
            "server_received_ms": metadata.get("server_received_ms", 0.0),
            "server_sent_ms": metadata.get("server_sent_ms", 0.0),
            "source_width": metadata.get("source_width", int(width)),
            "source_height": metadata.get("source_height", int(height)),
            "output_width": metadata.get("output_width", int(width)),
            "output_height": metadata.get("output_height", int(height)),
            "detections_count": metadata.get("detections_count", len(result.detections)),
            "metadata": metadata,
            "data": encoded_base64,
        }
        self._send_payload(payload)

    def _log_resolution_changes(self, inbound_width: int, inbound_height: int, output_width: int, output_height: int):
        inbound_resolution = (int(inbound_width), int(inbound_height))
        if self._last_inbound_resolution != inbound_resolution:
            self._last_inbound_resolution = inbound_resolution
            print(f"[QualityBenchmark] inbound-resolution={inbound_resolution[0]}x{inbound_resolution[1]}")

        return_resolution = (int(output_width), int(output_height))
        if self._last_return_resolution != return_resolution:
            self._last_return_resolution = return_resolution
            print(f"[QualityBenchmark] return-resolution={return_resolution[0]}x{return_resolution[1]}")

    def _log_canonical_sizes(self, source_width: int, source_height: int, processed_width: int, processed_height: int, return_width: int, return_height: int):
        line = (
            f"[QualityBenchmark] chain "
            f"laptop-in={source_width}x{source_height} "
            f"processed={processed_width}x{processed_height} "
            f"return-track={return_width}x{return_height}"
        )
        if line != self._last_canonical_line:
            self._last_canonical_line = line
            print(line)

    def _log_return_push_stats(self):
        self._return_frames_pushed += 1
        if self._return_frames_pushed == 1:
            self._last_return_fps_time = asyncio.get_running_loop().time()
            return

        if self._return_frames_pushed % self.log_interval != 0:
            return

        now = asyncio.get_running_loop().time()
        elapsed = max(0.0001, now - self._last_return_fps_time)
        fps = self.log_interval / elapsed
        self._last_return_fps_time = now
        resolution = self._last_return_resolution or (0, 0)
        print(f"[QualityBenchmark] return-push-fps={fps:.1f} resolution={resolution[0]}x{resolution[1]}")

    def _build_metadata(self, result: ProcessorResult, frame_index: int, source_width: int, source_height: int, server_received_ms: float, processing_started_ms: float, processing_finished_ms: float) -> Dict[str, Any]:
        metadata = dict(result.metadata or {})
        output_height, output_width = result.image.shape[:2] if result.image is not None else (source_height, source_width)
        metadata.setdefault("processor", self.processor.name)
        metadata["frame_index"] = frame_index
        metadata["kind"] = result.kind
        metadata["source_width"] = int(source_width)
        metadata["source_height"] = int(source_height)
        metadata["output_width"] = int(output_width)
        metadata["output_height"] = int(output_height)
        metadata["detections_count"] = int(len(result.detections))
        metadata["server_received_ms"] = round(float(server_received_ms), 3)
        metadata["processing_started_ms"] = round(float(processing_started_ms), 3)
        metadata["processing_finished_ms"] = round(float(processing_finished_ms), 3)
        metadata["processing_ms"] = round(float(processing_finished_ms - processing_started_ms), 3)
        metadata["server_sent_ms"] = round(float(asyncio.get_running_loop().time() * 1000.0), 3)
        if self.processor.is_heavy:
            metadata["dropped_input_frames"] = self._dropped_heavy_input_frames
        return metadata

    def _record_received_frame(self, frame) -> int:
        self.frame_count += 1
        self.fps_frame_count += 1

        should_log = self.frame_count % self.log_interval == 0
        current_time = asyncio.get_running_loop().time() if should_log else 0
        if should_log:
            fps = self.fps_frame_count / (current_time - self.last_fps_time) if (current_time - self.last_fps_time) > 0 else 0
            self.log_frame_info(frame, fps)
            self.last_fps_time = current_time
            self.fps_frame_count = 0
        return self.frame_count

    async def _publish_processor_result(
        self,
        result: ProcessorResult,
        processed_img,
        frame_index: int,
        server_received_ms: float,
        processing_started_ms: float,
        processing_finished_ms: float,
    ) -> bool:
        """Package a completed processor image for the existing data/WebRTC paths."""
        source_height, source_width = processed_img.shape[:2]
        result.metadata = self._build_metadata(
            result=result,
            frame_index=frame_index,
            source_width=source_width,
            source_height=source_height,
            server_received_ms=server_received_ms,
            processing_started_ms=processing_started_ms,
            processing_finished_ms=processing_finished_ms,
        )

        processed_height, processed_width = result.image.shape[:2] if result.image is not None else processed_img.shape[:2]
        return_image = self._prepare_return_image(result.image) if result.image is not None else None
        return_height, return_width = return_image.shape[:2] if return_image is not None else (processed_height, processed_width)
        self._log_resolution_changes(source_width, source_height, return_width, return_height)
        self._log_canonical_sizes(source_width, source_height, processed_width, processed_height, return_width, return_height)
        self._send_detections(result, frame_index, processed_width, processed_height)
        self._send_video_frame(result, frame_index)
        if self.send_webrtc_frames and return_image is not None and self.return_video_track is not None:
            # The media track keeps only its newest frame, preventing processed
            # output from queueing behind an old return frame.
            self.return_video_track.push_bgr_frame(return_image)
            self._log_return_push_stats()

        if result.metadata:
            self._send_payload({
                "type": "processor_metadata",
                "frame": frame_index,
                "processor": result.metadata.get("processor", self.processor.name),
                "processor_kind": result.metadata.get("kind", result.kind),
                "source_width": result.metadata.get("source_width", int(source_width)),
                "source_height": result.metadata.get("source_height", int(source_height)),
                "output_width": result.metadata.get("output_width", int(return_width)),
                "output_height": result.metadata.get("output_height", int(return_height)),
                "processing_ms": result.metadata.get("processing_ms", 0.0),
                "detections_count": result.metadata.get("detections_count", len(result.detections)),
                "metadata": result.metadata,
            })

        return result.image is None or self.display_frame(result.image)

    async def _run_processor(self, processed_img, frame, frame_index: int, run_in_thread: bool) -> bool:
        server_received_ms = asyncio.get_running_loop().time() * 1000.0
        processing_started_ms = asyncio.get_running_loop().time() * 1000.0
        if run_in_thread:
            result = await asyncio.to_thread(self.processor.process, processed_img, frame, frame_index)
        else:
            result = self.processor.process(processed_img, frame=frame, frame_index=frame_index)
        if result is None:
            return True
        processing_finished_ms = asyncio.get_running_loop().time() * 1000.0
        return await self._publish_processor_result(
            result,
            processed_img,
            frame_index,
            server_received_ms,
            processing_started_ms,
            processing_finished_ms,
        )

    async def _process_heavy_video_stream(self, track):
        """Decode continuously while one slow inference worker keeps only newest input."""
        pending_frames = asyncio.Queue(maxsize=1)
        stop_event = asyncio.Event()
        self._dropped_heavy_input_frames = 0

        async def worker():
            last_started_at = 0.0
            while not stop_event.is_set():
                processed_img, frame_index = await pending_frames.get()
                interval = max(0.0, self.processor.min_process_interval_seconds)
                wait_seconds = interval - (asyncio.get_running_loop().time() - last_started_at)
                if wait_seconds > 0:
                    await asyncio.sleep(wait_seconds)
                last_started_at = asyncio.get_running_loop().time()
                should_continue = await self._run_processor(
                    processed_img,
                    frame=None,
                    frame_index=frame_index,
                    run_in_thread=True,
                )
                if not should_continue:
                    stop_event.set()

        worker_task = asyncio.create_task(worker())
        try:
            while not stop_event.is_set():
                frame = await track.recv()
                frame_index = self._record_received_frame(frame)
                processed_img = self.process_frame(frame)
                if processed_img is None:
                    continue

                if pending_frames.full():
                    pending_frames.get_nowait()
                    self._dropped_heavy_input_frames += 1
                pending_frames.put_nowait((processed_img, frame_index))
        finally:
            stop_event.set()
            worker_task.cancel()
            try:
                await worker_task
            except asyncio.CancelledError:
                pass

    async def process_video_stream(self, track):
        print("[VideoProcessor] Starting video processing...")

        try:
            if self.processor.is_heavy:
                print("[VideoProcessor] Heavy processor enabled: latest-frame-wins worker active")
                await self._process_heavy_video_stream(track)
                return

            while True:
                # Waiting here is backpressure: this loop only advances when
                # aiortc gives us the next decoded Quest frame. A slow CPU
                # processor can therefore reduce FPS and create latency.
                frame = await track.recv()
                frame_index = self._record_received_frame(frame)

                processed_img = self.process_frame(frame)
                if processed_img is None:
                    continue
                should_continue = await self._run_processor(
                    processed_img,
                    frame,
                    frame_index,
                    run_in_thread=False,
                )
                if not should_continue:
                    break

        except Exception as e:
            print(f"[VideoProcessor] Video processing ended: {e}")
        finally:
            cv2.destroyAllWindows()

    def cleanup(self):
        cv2.destroyAllWindows()
