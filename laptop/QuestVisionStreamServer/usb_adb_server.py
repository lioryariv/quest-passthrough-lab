"""Wired Quest transport for an Android app connected through ``adb reverse``.

This deliberately does not use WebRTC.  The Quest opens one WebSocket to its
own ``127.0.0.1``; ADB carries that TCP connection over USB to this server.
Each direction uses a compact binary message:

    byte 0      message type (1 = Quest JPEG, 2 = returned JPEG)
    bytes 1..4  uint32 frame sequence, little-endian
    bytes 5..12 uint64 Quest capture timestamp in milliseconds, little-endian
    bytes 13..  JPEG payload

Keep only the newest received frame while a processor is busy.  This makes the
wired baseline useful for latency experiments instead of building a stale queue.
"""

import argparse
import asyncio
import struct
import time

import cv2
import numpy as np
import websockets

from config import ENABLE_DISPLAY
from processors import create_processor


QUEST_FRAME = 1
RETURN_FRAME = 2
HEADER = struct.Struct("<BIQ")
PREVIEW_WINDOW = "Quest Passthrough Lab (USB)"


def build_preview(source, processed, mode):
    """Mirror the headset locally.  ``return`` shows the frame the Quest is
    displaying, ``source`` shows the raw camera frame, and ``both`` puts them
    side by side to compare a processor against its input."""
    if mode == "return":
        return source if processed is None else processed
    if mode == "source":
        return source
    if processed is None:
        return source

    if source.ndim == 2:
        source = cv2.cvtColor(source, cv2.COLOR_GRAY2BGR)
    if processed.ndim == 2:
        processed = cv2.cvtColor(processed, cv2.COLOR_GRAY2BGR)

    if processed.shape[0] != source.shape[0]:
        scale = source.shape[0] / processed.shape[0]
        processed = cv2.resize(processed, (max(1, round(processed.shape[1] * scale)), source.shape[0]))

    return np.hstack((source, processed))


def parse_arguments():
    parser = argparse.ArgumentParser(description="Quest USB ADB reverse frame server")
    parser.add_argument(
        "--processor",
        choices=["identity", "edge", "yolo", "florence2", "owl2", "grounding_dino", "body", "diffusion"],
        default="identity",
        help="Frame processor to use (default: identity)",
    )
    parser.add_argument("--host", default="127.0.0.1", help="Host-only listener for adb reverse (default: 127.0.0.1)")
    parser.add_argument("--port", type=int, default=8765, help="Host port forwarded to Quest localhost (default: 8765)")
    parser.add_argument("--jpeg-quality", type=int, default=95, help="Returned JPEG quality, 1-100 (default: 95)")
    parser.add_argument("--flip-vertical", action="store_true", help="Flip incoming Quest images before processing")
    display_group = parser.add_mutually_exclusive_group()
    display_group.add_argument(
        "--display",
        dest="display",
        action="store_true",
        default=ENABLE_DISPLAY,
        help=f"Show the local source/return preview window (default: {ENABLE_DISPLAY}, from config.ENABLE_DISPLAY)",
    )
    display_group.add_argument(
        "--no-display", dest="display", action="store_false", help="Run headless; skips preview encode/draw cost"
    )
    parser.add_argument(
        "--preview-mode",
        choices=["return", "source", "both"],
        default="return",
        help="What the preview window shows: the returned frame the headset displays (default), "
        "the raw Quest frame, or both side by side",
    )
    return parser.parse_args()


async def run_session(websocket, processor, jpeg_quality: int, flip_vertical: bool, display: bool, preview_mode: str):
    pending_frames: asyncio.Queue[tuple[int, int, np.ndarray]] = asyncio.Queue(maxsize=1)
    stop_event = asyncio.Event()
    received = 0
    dropped = 0
    returned = 0
    incoming_bytes = 0
    outgoing_bytes = 0
    session_started = time.perf_counter()
    display_enabled = display

    async def worker():
        nonlocal returned, outgoing_bytes, display_enabled
        while not stop_event.is_set():
            sequence, capture_timestamp_ms, image = await pending_frames.get()
            started = time.perf_counter()
            result = await asyncio.to_thread(processor.process, image, None, sequence)
            processor_finished = time.perf_counter()
            if result is None or result.image is None:
                continue

            ok, encoded = cv2.imencode(
                ".jpg",
                result.image,
                [int(cv2.IMWRITE_JPEG_QUALITY), jpeg_quality],
            )
            if not ok:
                print(f"[UsbAdb] Failed to encode returned frame {sequence}")
                continue

            payload = HEADER.pack(RETURN_FRAME, sequence, capture_timestamp_ms) + encoded.tobytes()
            await websocket.send(payload)
            returned += 1
            outgoing_bytes += len(payload) - HEADER.size

            # After the send: the preview must never add latency to the return path.
            if display_enabled:
                cv2.imshow(PREVIEW_WINDOW, build_preview(image, result.image, preview_mode))
                if (cv2.waitKey(1) & 0xFF) == ord("q"):
                    display_enabled = False
                    cv2.destroyWindow(PREVIEW_WINDOW)
                    print("[UsbAdb] Preview closed; streaming continues")
            if returned == 1 or returned % 30 == 0:
                elapsed_seconds = max(0.001, time.perf_counter() - session_started)
                processing_ms = (processor_finished - started) * 1000.0
                pipeline_ms = (time.perf_counter() - started) * 1000.0
                print(
                    f"[UsbAdb] returned={returned} received={received} dropped={dropped} "
                    f"frame={sequence} processing={processing_ms:.1f}ms "
                    f"pipeline={pipeline_ms:.1f}ms "
                    f"output={result.image.shape[1]}x{result.image.shape[0]} "
                    f"rate={returned / elapsed_seconds:.1f}fps "
                    f"in={incoming_bytes * 8 / elapsed_seconds / 1_000_000:.1f}Mbps "
                    f"out={outgoing_bytes * 8 / elapsed_seconds / 1_000_000:.1f}Mbps"
                )

    worker_task = asyncio.create_task(worker())
    try:
        async for message in websocket:
            if not isinstance(message, bytes) or len(message) <= HEADER.size:
                continue

            message_type, sequence, capture_timestamp_ms = HEADER.unpack_from(message)
            if message_type != QUEST_FRAME:
                continue

            encoded = np.frombuffer(message, dtype=np.uint8, offset=HEADER.size)
            image = cv2.imdecode(encoded, cv2.IMREAD_COLOR)
            if image is None:
                print(f"[UsbAdb] Dropped undecodable Quest payload for frame {sequence}")
                continue
            if flip_vertical:
                image = cv2.flip(image, 0)

            received += 1
            incoming_bytes += len(message) - HEADER.size
            if pending_frames.full():
                pending_frames.get_nowait()
                dropped += 1
            pending_frames.put_nowait((sequence, capture_timestamp_ms, image))
    except websockets.ConnectionClosed:
        pass
    finally:
        stop_event.set()
        worker_task.cancel()
        try:
            await worker_task
        except asyncio.CancelledError:
            pass
        if display:
            cv2.destroyAllWindows()
        print(f"[UsbAdb] Quest disconnected: received={received} returned={returned} dropped={dropped}")


async def main():
    args = parse_arguments()
    processor = create_processor(args.processor)
    if processor is None:
        raise RuntimeError(f"Unknown processor: {args.processor}")
    if getattr(processor, "is_heavy", False):
        raise RuntimeError("USB ADB baseline currently supports lightweight processors only; use identity or edge first.")

    jpeg_quality = max(1, min(100, args.jpeg_quality))
    print(f"[UsbAdb] Listening only on ws://{args.host}:{args.port}")
    print(f"[UsbAdb] Processor={processor.name} JPEG quality={jpeg_quality} flip_vertical={args.flip_vertical}")
    preview_state = f"{args.preview_mode} (press q to close)" if args.display else "off"
    print(f"[UsbAdb] Local preview={preview_state}")
    print(f"[UsbAdb] Run: adb reverse tcp:{args.port} tcp:{args.port}")
    async with websockets.serve(
        lambda websocket: run_session(
            websocket, processor, jpeg_quality, args.flip_vertical, args.display, args.preview_mode
        ),
        args.host,
        args.port,
        max_size=32 * 1024 * 1024,
    ):
        await asyncio.Future()


if __name__ == "__main__":
    try:
        asyncio.run(main())
    except KeyboardInterrupt:
        print("\n[UsbAdb] Stopped")
