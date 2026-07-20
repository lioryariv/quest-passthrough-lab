import asyncio
import json
import argparse
from video_processor import VideoProcessor
from webrtc_server import WebRTCServer
from config import *
from processors import create_processor

def configure_return_h264_encoder(default_bitrate: int, min_bitrate: int, max_bitrate: int):
    try:
        from aiortc.codecs import h264 as h264_codec
    except Exception as e:
        print(f"[ReturnCodec] Failed to import aiortc H264 codec module: {e}")
        return

    h264_codec.DEFAULT_BITRATE = max(1, int(default_bitrate))
    h264_codec.MIN_BITRATE = max(1, int(min_bitrate))
    h264_codec.MAX_BITRATE = max(h264_codec.MIN_BITRATE, int(max_bitrate))
    print(
        "[ReturnCodec] H264 encoder configured "
        f"default={h264_codec.DEFAULT_BITRATE} "
        f"min={h264_codec.MIN_BITRATE} "
        f"max={h264_codec.MAX_BITRATE}"
    )

def parse_arguments():
    parser = argparse.ArgumentParser(description='QuestVisionStream Server')
    parser.add_argument(
        '--processor',
        choices=['identity', 'edge', 'yolo', 'florence2', 'owl2', 'grounding_dino', 'body'],
        default='identity',
        help='Frame processor to use (default: identity)',
    )
    parser.add_argument(
        '--return-mode',
        choices=['frames', 'labels', 'both'],
        default='frames',
        help='What to send back to the headset (default: frames)',
    )
    parser.add_argument(
        '--return-stride',
        type=int,
        default=1,
        help='Send every Nth processed frame back as a video frame (default: 1)',
    )
    parser.add_argument(
        '--return-max-width',
        type=int,
        default=1280,
        help='Maximum width for returned frames before encoding; benchmark default is 1280 (default: 1280)',
    )
    parser.add_argument(
        '--jpeg-quality',
        type=int,
        default=92,
        help='JPEG quality for returned frames (default: 92)',
    )
    parser.add_argument(
        '--return-format',
        choices=['auto', 'jpeg', 'png'],
        default='auto',
        help='Returned frame encoding. auto uses PNG for identity/edges and JPEG otherwise (default: auto)',
    )
    parser.add_argument(
        '--return-video-path',
        choices=['data', 'webrtc', 'both'],
        default='webrtc',
        help='How processed frames get back to Quest: data channel, WebRTC return track, or both (default: webrtc)',
    )
    parser.add_argument(
        '--data-channel-frame-transport',
        choices=['json-base64', 'binary'],
        default='json-base64',
        help='When return-video-path includes data, send frame payloads as base64 JSON or raw binary bytes (default: json-base64)',
    )
    parser.add_argument(
        '--return-h264-default-bitrate',
        type=int,
        default=6000000,
        help='Initial aiortc H264 bitrate for the returned WebRTC video track in bps (default: 6000000)',
    )
    parser.add_argument(
        '--return-h264-min-bitrate',
        type=int,
        default=4000000,
        help='Minimum aiortc H264 bitrate floor for the returned WebRTC video track in bps (default: 4000000)',
    )
    parser.add_argument(
        '--return-h264-max-bitrate',
        type=int,
        default=12000000,
        help='Maximum aiortc H264 bitrate ceiling for the returned WebRTC video track in bps (default: 12000000)',
    )
    parser.add_argument(
        '--webrtc-video-codec',
        choices=['h264', 'vp8'],
        default='vp8',
        help='Preferred WebRTC codec for returned video negotiation (default: vp8 for the Decart-style Unity path)',
    )
    return parser.parse_args()

async def main():
    args = parse_arguments()
    # The active Quest client requests VP8. H264 tuning only applies when H264
    # is deliberately selected for a separate compatibility experiment.
    if args.webrtc_video_codec == 'h264':
        configure_return_h264_encoder(
            default_bitrate=args.return_h264_default_bitrate,
            min_bitrate=args.return_h264_min_bitrate,
            max_bitrate=args.return_h264_max_bitrate,
        )

    processor = create_processor(args.processor)
    if processor is None:
        print(f"Error: Unknown processor '{args.processor}'")
        return

    print(f"WebSocket server: ws://{HOST}:{PORT}")
    print(f"Using processor: {args.processor}")
    print(f"Return mode: {args.return_mode}")
    print(f"Return video path: {args.return_video_path}")
    print(f"Data-channel frame transport: {args.data_channel_frame_transport}")
    print(f"Benchmark return max width: {args.return_max_width}")
    if args.webrtc_video_codec == 'h264':
        print(
            "Return H264 bitrate profile: "
            f"default={args.return_h264_default_bitrate} "
            f"min={args.return_h264_min_bitrate} "
            f"max={args.return_h264_max_bitrate}"
        )
    print(f"Preferred WebRTC codec: {args.webrtc_video_codec}")

    video_processor = VideoProcessor(
        processor=processor,
        enable_display=ENABLE_DISPLAY,
        flip_vertical=FLIP_VERTICAL,
        flip_horizontal=FLIP_HORIZONTAL,
        rotate_180=ROTATE_180,
        log_interval=LOG_INTERVAL,
        return_stride=args.return_stride,
        return_max_width=args.return_max_width,
        jpeg_quality=args.jpeg_quality,
        return_format=args.return_format,
        send_data_channel_frames=args.return_video_path in ('data', 'both'),
        send_webrtc_frames=args.return_video_path in ('webrtc', 'both'),
        data_channel_frame_transport=args.data_channel_frame_transport,
    )

    server = WebRTCServer(
        host=HOST,
        port=PORT,
        video_processor=video_processor,
        preferred_video_codec=args.webrtc_video_codec,
    )

    # Wire data channel sender so the processor can emit detections per frame
    def send_over_dc(payload: dict):
        try:
            if args.return_mode == 'labels' and payload.get("type") == "video_frame":
                return
            if args.return_mode == 'frames' and payload.get("type") == "detections":
                return
            if server.detections_channel and server.detections_channel.readyState == "open":
                server.detections_channel.send(json.dumps(payload))
        except Exception as e:
            print(f"[Server] Failed to send over DC: {e}")

    def send_binary_over_dc(payload: bytes):
        try:
            if server.detections_channel and server.detections_channel.readyState == "open":
                server.detections_channel.send(payload)
        except Exception as e:
            print(f"[Server] Failed to send binary over DC: {e}")

    video_processor.set_data_channel_sender(send_over_dc)
    video_processor.set_data_channel_binary_sender(send_binary_over_dc)
    
    try:
        await server.start()
    except KeyboardInterrupt:
        print("\nShutting down...")
    finally:
        server.cleanup()

if __name__ == "__main__":
    asyncio.run(main())
