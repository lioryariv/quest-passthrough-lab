import asyncio
import json
import argparse
from video_processor import VideoProcessor
from webrtc_server import WebRTCServer
from config import *
from processors import create_processor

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
        default=640,
        help='Maximum width for returned frames before encoding; benchmark default is 640 (default: 640)',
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
    return parser.parse_args()

async def main():
    args = parse_arguments()

    processor = create_processor(args.processor)
    if processor is None:
        print(f"Error: Unknown processor '{args.processor}'")
        return

    print(f"WebSocket server: ws://{HOST}:{PORT}")
    print(f"Using processor: {args.processor}")
    print(f"Return mode: {args.return_mode}")
    print(f"Return video path: {args.return_video_path}")
    print(f"Benchmark return max width: {args.return_max_width}")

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
    )

    server = WebRTCServer(
        host=HOST,
        port=PORT,
        video_processor=video_processor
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

    video_processor.set_data_channel_sender(send_over_dc)
    
    try:
        await server.start()
    except KeyboardInterrupt:
        print("\nShutting down...")
    finally:
        server.cleanup()

if __name__ == "__main__":
    asyncio.run(main())
