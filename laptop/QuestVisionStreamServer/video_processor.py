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
        return_max_width: int = 640,
        jpeg_quality: int = 70,
    ):
        self.processor = processor
        self.enable_display = enable_display
        self.flip_vertical = flip_vertical
        self.flip_horizontal = flip_horizontal
        self.rotate_180 = rotate_180
        self.log_interval = log_interval
        self.return_stride = max(1, return_stride)
        self.return_max_width = max(1, return_max_width)
        self.jpeg_quality = max(1, min(100, jpeg_quality))

        self.frame_count = 0
        self.last_fps_time = 0
        self.fps_frame_count = 0
        self.data_channel_sender: Optional[Callable[[Dict[str, Any]], None]] = None

    def set_data_channel_sender(self, sender: Callable[[Dict[str, Any]], None]):
        self.data_channel_sender = sender

    def process_frame(self, frame) -> Optional[Any]:
        try:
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
            print(f"[VideoProcessor] Frame {self.frame_count} | Size: {frame.width}x{frame.height} | FPS: {fps:.1f}")

    def _resize_for_return(self, img):
        height, width = img.shape[:2]
        if width <= self.return_max_width:
            return img

        scale = self.return_max_width / float(width)
        new_width = self.return_max_width
        new_height = max(1, int(round(height * scale)))
        return cv2.resize(img, (new_width, new_height), interpolation=cv2.INTER_AREA)

    def _encode_return_frame(self, img):
        resized = self._resize_for_return(img)
        success, encoded = cv2.imencode(
            ".jpg",
            resized,
            [int(cv2.IMWRITE_JPEG_QUALITY), self.jpeg_quality],
        )
        if not success:
            return None, None

        return resized, base64.b64encode(encoded.tobytes()).decode("ascii")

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

        payload = {
            "type": "detections",
            "frame": frame_index,
            "width": int(width),
            "height": int(height),
            "processor": result.metadata.get("processor", self.processor.name),
            "detections": result.detections,
        }
        self._send_payload(payload)

    def _send_video_frame(self, result: ProcessorResult, frame_index: int):
        if result.image is None or (frame_index % self.return_stride) != 0:
            return

        resized, encoded = self._encode_return_frame(result.image)
        if encoded is None or resized is None:
            return

        height, width = resized.shape[:2]
        payload = {
            "type": "video_frame",
            "frame": frame_index,
            "width": int(width),
            "height": int(height),
            "mime": "image/jpeg",
            "encoding": "base64",
            "processor": result.metadata.get("processor", self.processor.name),
            "metadata": result.metadata,
            "data": encoded,
        }
        self._send_payload(payload)

    async def process_video_stream(self, track):
        print("[VideoProcessor] Starting video processing...")

        try:
            while True:
                frame = await track.recv()
                self.frame_count += 1
                self.fps_frame_count += 1

                should_log = self.frame_count % self.log_interval == 0
                current_time = asyncio.get_running_loop().time() if should_log else 0

                if should_log:
                    fps = self.fps_frame_count / (current_time - self.last_fps_time) if (current_time - self.last_fps_time) > 0 else 0
                    self.log_frame_info(frame, fps)
                    self.last_fps_time = current_time
                    self.fps_frame_count = 0

                processed_img = self.process_frame(frame)
                if processed_img is None:
                    continue

                result = self.processor.process(processed_img, frame=frame, frame_index=self.frame_count)
                if result is None:
                    continue

                height, width = result.image.shape[:2] if result.image is not None else processed_img.shape[:2]
                self._send_detections(result, self.frame_count, width, height)
                self._send_video_frame(result, self.frame_count)

                if result.metadata:
                    self._send_payload({
                        "type": "processor_metadata",
                        "frame": self.frame_count,
                        "processor": result.metadata.get("processor", self.processor.name),
                        "metadata": result.metadata,
                    })

                if result.image is not None and not self.display_frame(result.image):
                    break

        except Exception as e:
            print(f"[VideoProcessor] Video processing ended: {e}")
        finally:
            cv2.destroyAllWindows()

    def cleanup(self):
        cv2.destroyAllWindows()
