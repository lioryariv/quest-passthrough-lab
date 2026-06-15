using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace QuestVisionStream
{
    public class QuestVisionStreamEvents : MonoBehaviour
    {
        public enum DisplayMode
        {
            PassthroughPreview,
            ReturnedFrames,
            MetadataOnly
        }

        public static string LastEventMessage { get; private set; } = "No QuestVisionStream events yet";

        public UnityEvent onConnectionStarted;
        public UnityEvent onConnectionClosed;
        public UnityEvent onVideoStreamStarted;
        public UnityEvent<string> onDetectionsJson;
        [Header("Returned video")]
        [SerializeField] private DisplayMode displayMode = DisplayMode.ReturnedFrames;
        [SerializeField] private RawImage returnedFrameRawImage;
        [SerializeField] private bool autoCreateReturnedFrameCanvas = true;

        private Texture2D _returnedFrameTexture;
        private Canvas _createdCanvas;

        public void OnPeerConnectionStarted(string _)
        {
            LastEventMessage = "Peer connection started";
            Debug.Log("QuestVisionStreamEvents: Peer connection started");
            onConnectionStarted?.Invoke();
        }

        public void OnPeerConnectionClosed(string _)
        {
            LastEventMessage = "Peer connection closed";
            Debug.LogWarning("QuestVisionStreamEvents: Peer connection closed");
            onConnectionClosed?.Invoke();
        }

        public void OnVideoStarted(string _)
        {
            LastEventMessage = "Video stream started";
            Debug.Log("QuestVisionStreamEvents: Video stream started");
            onVideoStreamStarted?.Invoke();
        }

        public void OnDetections(string json)
        {
            HandleServerMessage(json);
        }

        public void OnServerMessage(string json)
        {
            HandleServerMessage(json);
        }

        private void HandleServerMessage(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return;
            }

            ServerMessage payload;
            try
            {
                payload = JsonUtility.FromJson<ServerMessage>(json);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"QuestVisionStreamEvents: failed to parse server message: {e.Message}");
                return;
            }

            if (payload == null || string.IsNullOrWhiteSpace(payload.type))
            {
                LastEventMessage = $"Legacy server message ({json.Length} chars)";
                onDetectionsJson?.Invoke(json);
                return;
            }

            switch (payload.type)
            {
                case "detections":
                    LastEventMessage = $"Detections received ({payload.detections?.Length ?? 0})";
                    Debug.Log($"QuestVisionStreamEvents: detections payload received ({payload.detections?.Length ?? 0} detections)");
                    onDetectionsJson?.Invoke(json);
                    break;
                case "video_frame":
                    LastEventMessage = $"Video frame received ({payload.width}x{payload.height})";
                    Debug.Log($"QuestVisionStreamEvents: returned frame received ({payload.width}x{payload.height})");
                    if (displayMode == DisplayMode.ReturnedFrames)
                    {
                        DisplayVideoFrame(payload);
                    }
                    break;
                case "processor_metadata":
                    LastEventMessage = "Processor metadata received";
                    Debug.Log("QuestVisionStreamEvents: processor metadata received");
                    break;
                case "ready":
                    LastEventMessage = "Server ready";
                    Debug.Log("QuestVisionStreamEvents: server ready");
                    break;
                default:
                    LastEventMessage = payload.type;
                    Debug.Log($"QuestVisionStreamEvents: server message type '{payload.type}'");
                    break;
            }
        }

        private void DisplayVideoFrame(ServerMessage payload)
        {
            if (displayMode == DisplayMode.MetadataOnly)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(payload.data))
            {
                return;
            }

            byte[] frameBytes;
            try
            {
                frameBytes = Convert.FromBase64String(payload.data);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"QuestVisionStreamEvents: invalid frame data: {e.Message}");
                return;
            }

            EnsureReturnedFrameTarget();
            if (returnedFrameRawImage == null)
            {
                return;
            }

            if (_returnedFrameTexture == null || _returnedFrameTexture.width != payload.width || _returnedFrameTexture.height != payload.height)
            {
                if (_returnedFrameTexture != null)
                {
                    Destroy(_returnedFrameTexture);
                }
                _returnedFrameTexture = new Texture2D(Mathf.Max(2, payload.width), Mathf.Max(2, payload.height), TextureFormat.RGBA32, false);
            }

            if (!_returnedFrameTexture.LoadImage(frameBytes, false))
            {
                Debug.LogWarning("QuestVisionStreamEvents: frame image decode failed");
                return;
            }

            returnedFrameRawImage.texture = _returnedFrameTexture;
        }

        private void EnsureReturnedFrameTarget()
        {
            if (returnedFrameRawImage != null)
            {
                return;
            }

            if (!autoCreateReturnedFrameCanvas)
            {
                return;
            }

            var camera = Camera.main;
            var canvasObject = new GameObject("QuestReturnedFrameCanvas");
            _createdCanvas = canvasObject.AddComponent<Canvas>();
            _createdCanvas.renderMode = RenderMode.WorldSpace;
            canvasObject.AddComponent<CanvasScaler>();
            canvasObject.AddComponent<GraphicRaycaster>();

            var transform = canvasObject.transform;
            if (camera != null)
            {
                transform.SetParent(camera.transform, false);
                transform.localPosition = new Vector3(0f, 0f, 1.6f);
                transform.localRotation = Quaternion.identity;
                transform.localScale = Vector3.one * 0.0025f;
            }
            else
            {
                transform.position = new Vector3(0f, 1.2f, 2f);
                transform.rotation = Quaternion.identity;
                transform.localScale = Vector3.one * 0.0025f;
            }

            var imageObject = new GameObject("ReturnedFrame");
            imageObject.transform.SetParent(transform, false);
            returnedFrameRawImage = imageObject.AddComponent<RawImage>();
            var rect = returnedFrameRawImage.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.sizeDelta = new Vector2(800, 600);
        }

        private void OnDestroy()
        {
            if (_returnedFrameTexture != null)
            {
                Destroy(_returnedFrameTexture);
            }

            if (_createdCanvas != null)
            {
                Destroy(_createdCanvas.gameObject);
            }
        }

        [Serializable]
        private class ServerMessage
        {
            public string type;
            public int frame;
            public int width;
            public int height;
            public string mime;
            public string encoding;
            public string processor;
            public string data;
            public string message;
            public Detection[] detections;
            public SerializableDictionary metadata;
        }

        [Serializable]
        private class Detection
        {
            public string label;
            public float conf;
            public float[] bbox;
        }

        [Serializable]
        private class SerializableDictionary
        {
            public string processor;
            public int frame_index;
        }
    } 
}
