import asyncio
from fractions import Fraction
from typing import Optional

from aiortc import VideoStreamTrack
from av import VideoFrame


class ProcessedReturnVideoTrack(VideoStreamTrack):
    """
    Carries the latest processed frame back to the Quest as a WebRTC media track.
    Keeps only the newest frame to minimize queueing latency.
    """

    def __init__(self) -> None:
        super().__init__()
        self._queue: asyncio.Queue[VideoFrame] = asyncio.Queue(maxsize=1)
        self._last_frame: Optional[VideoFrame] = None
        self._recv_count = 0
        self._push_count = 0

    async def recv(self) -> VideoFrame:
        pts, time_base = await self.next_timestamp()

        frame = self._last_frame
        if frame is None:
            frame = await self._queue.get()
            self._last_frame = frame
        else:
            try:
                while True:
                    newest = self._queue.get_nowait()
                    frame = newest
                    self._last_frame = newest
            except asyncio.QueueEmpty:
                pass

        # WebRTC encoders expect YUV. This is the second unavoidable CPU-side
        # color conversion in the current laptop identity path: BGR -> YUV.
        out = frame.reformat(format="yuv420p")
        out.pts = pts
        out.time_base = time_base if time_base is not None else Fraction(1, 90000)
        self._recv_count += 1
        if self._recv_count % 30 == 0:
            print(f"[ReturnTrack] recv #{self._recv_count} -> {out.width}x{out.height}")
        return out

    def push_bgr_frame(self, image_bgr) -> None:
        # The processor contract returns OpenCV BGR pixels. aiortc owns the
        # resulting VideoFrame after this conversion.
        frame = VideoFrame.from_ndarray(image_bgr, format="bgr24")
        self._last_frame = frame
        self._push_count += 1
        if self._push_count % 30 == 0:
            print(f"[ReturnTrack] push #{self._push_count} <- {frame.width}x{frame.height}")

        if self._queue.full():
            try:
                self._queue.get_nowait()
            except asyncio.QueueEmpty:
                pass

        try:
            self._queue.put_nowait(frame)
        except asyncio.QueueFull:
            pass
