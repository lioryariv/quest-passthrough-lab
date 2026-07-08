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
            MetadataOnly,
            WorldAwareReturnedFrames
        }

        public static string LastEventMessage { get; private set; } = "No QuestVisionStream events yet";
        public RawImage ReturnedFrameRawImage => returnedFrameRawImage;
        public Texture2D ReturnedFrameTexture => _returnedFrameTexture;
        public DisplayMode CurrentDisplayMode => displayMode;
        public string RemoteVideoTrackState => _remoteVideoTrackState;

        public UnityEvent onConnectionStarted;
        public UnityEvent onConnectionClosed;
        public UnityEvent onVideoStreamStarted;
        public UnityEvent<string> onDetectionsJson;
        [Header("Returned video")]
        [SerializeField] private DisplayMode displayMode = DisplayMode.ReturnedFrames;
        [SerializeField] private RawImage returnedFrameRawImage;
        [SerializeField] private bool autoCreateReturnedFrameCanvas = true;
        [SerializeField] private bool showStatsOverlay = true;
        [SerializeField] private bool allowKeyboardModeSwitching = true;
        [SerializeField] private bool allowQuestComparisonToggle = true;
        [SerializeField] private float returnedFrameDistanceMeters = 1.4f;
        [SerializeField] private float returnedFrameWidthMeters = 1.2f;
        [SerializeField] private float returnedFrameVerticalOffsetMeters = 0f;
        [Range(0.05f, 1f)][SerializeField] private float returnedFrameOpacity = 1f;

        private Texture2D _returnedFrameTexture;
        private Canvas _createdCanvas;
        private Text _statsText;
        private Canvas _comparisonCanvas;
        private Text _comparisonText;
        private ServerMessage _lastVideoFrameMessage;
        private float _lastVideoFrameReceivedAt;
        private float _previousVideoFrameReceivedAt;
        private float _videoFramesPerSecond;
        private int _videoFramesSeen;
        private string _remoteVideoTrackState = "unknown";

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

        private void Start()
        {
            ApplyDisplayModeState();
            EnsureComparisonToggleUi();
        }

        private void Update()
        {
            if (allowQuestComparisonToggle && (
                OVRInput.GetDown(OVRInput.RawButton.RThumbstick) ||
                OVRInput.GetDown(OVRInput.RawButton.LThumbstick) ||
                OVRInput.GetDown(OVRInput.Button.SecondaryThumbstick) ||
                OVRInput.GetDown(OVRInput.Button.PrimaryThumbstick)))
            {
                CycleBaselineViews();
            }

            if (allowKeyboardModeSwitching)
            {
                if (IsKeyPressed(KeyCode.Alpha1))
                {
                    SetDisplayMode(DisplayMode.PassthroughPreview);
                }
                else if (IsKeyPressed(KeyCode.Alpha2))
                {
                    SetDisplayMode(DisplayMode.ReturnedFrames);
                }
                else if (IsKeyPressed(KeyCode.Alpha3))
                {
                    SetDisplayMode(DisplayMode.MetadataOnly);
                }
                else if (IsKeyPressed(KeyCode.Alpha4))
                {
                    SetDisplayMode(DisplayMode.WorldAwareReturnedFrames);
                }
            }

            UpdateStatsText();
            UpdateComparisonText();
        }

        public void SetDisplayMode(DisplayMode mode)
        {
            displayMode = mode;
            ApplyDisplayModeState();
            UpdateComparisonText();
        }

        public void ToggleNormalAndReturnView()
        {
            SetDisplayMode(
                displayMode == DisplayMode.WorldAwareReturnedFrames
                    ? DisplayMode.PassthroughPreview
                    : DisplayMode.WorldAwareReturnedFrames);
        }

        public void CycleBaselineViews()
        {
            switch (displayMode)
            {
                case DisplayMode.PassthroughPreview:
                    SetDisplayMode(DisplayMode.ReturnedFrames);
                    break;
                case DisplayMode.ReturnedFrames:
                    SetDisplayMode(DisplayMode.WorldAwareReturnedFrames);
                    break;
                default:
                    SetDisplayMode(DisplayMode.PassthroughPreview);
                    break;
            }
        }

        public bool TryGetReturnedFrameInfo(out ReturnedFrameInfo info)
        {
            var payload = _lastVideoFrameMessage;
            if (payload == null)
            {
                info = default;
                return false;
            }

            var frameAgeMs = _lastVideoFrameReceivedAt > 0f ? (Time.unscaledTime - _lastVideoFrameReceivedAt) * 1000f : 0f;
            info = new ReturnedFrameInfo
            {
                Processor = payload.processor ?? string.Empty,
                ProcessorKind = payload.processor_kind ?? string.Empty,
                Width = payload.width,
                Height = payload.height,
                Mime = payload.mime ?? string.Empty,
                PayloadBytes = payload.payload_bytes,
                SourceWidth = payload.source_width,
                SourceHeight = payload.source_height,
                OutputWidth = payload.output_width,
                OutputHeight = payload.output_height,
                DetectionsCount = payload.detections_count,
                ProcessingMs = payload.processing_ms,
                ServerReceivedMs = payload.server_received_ms,
                ServerSentMs = payload.server_sent_ms,
                FrameAgeMs = frameAgeMs,
                ReceiveFps = _videoFramesPerSecond,
                LastEventMessage = LastEventMessage ?? string.Empty
            };
            return true;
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
                    _lastVideoFrameMessage = payload;
                    _previousVideoFrameReceivedAt = _lastVideoFrameReceivedAt;
                    _lastVideoFrameReceivedAt = Time.unscaledTime;
                    _videoFramesSeen++;
                    if (displayMode == DisplayMode.ReturnedFrames || displayMode == DisplayMode.WorldAwareReturnedFrames)
                    {
                        DisplayVideoFrame(payload);
                    }
                    else
                    {
                        EnsureReturnedFrameTarget();
                    }
                    break;
                case "processor_metadata":
                    LastEventMessage = "Processor metadata received";
                    Debug.Log("QuestVisionStreamEvents: processor metadata received");
                    _lastVideoFrameMessage = payload;
                    break;
                case "remote_video_track":
                    _remoteVideoTrackState = string.IsNullOrWhiteSpace(payload.state) ? "unknown" : payload.state;
                    LastEventMessage = $"Remote video track {_remoteVideoTrackState}";
                    Debug.Log($"QuestVisionStreamEvents: remote video track {_remoteVideoTrackState}");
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
                _returnedFrameTexture.wrapMode = TextureWrapMode.Clamp;
                _returnedFrameTexture.filterMode = FilterMode.Bilinear;
                _returnedFrameTexture.anisoLevel = 8;
            }

            if (!_returnedFrameTexture.LoadImage(frameBytes, false))
            {
                Debug.LogWarning("QuestVisionStreamEvents: frame image decode failed");
                return;
            }

            _returnedFrameTexture.wrapMode = TextureWrapMode.Clamp;
            _returnedFrameTexture.filterMode = FilterMode.Bilinear;
            _returnedFrameTexture.anisoLevel = 8;

            returnedFrameRawImage.texture = _returnedFrameTexture;
            returnedFrameRawImage.color = new Color(1f, 1f, 1f, returnedFrameOpacity);
            UpdateReturnedFrameLayout(payload.width, payload.height);
            ApplyDisplayModeState();
        }

        private void EnsureReturnedFrameTarget()
        {
            if (returnedFrameRawImage != null)
            {
                UpdateReturnedFrameLayout(_lastVideoFrameMessage?.width ?? 1280, _lastVideoFrameMessage?.height ?? 720);
                EnsureStatsText();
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
                transform.localPosition = new Vector3(0f, returnedFrameVerticalOffsetMeters, returnedFrameDistanceMeters);
                transform.localRotation = Quaternion.identity;
                transform.localScale = Vector3.one * 0.001f;
            }
            else
            {
                transform.position = new Vector3(0f, 1.2f + returnedFrameVerticalOffsetMeters, returnedFrameDistanceMeters);
                transform.rotation = Quaternion.identity;
                transform.localScale = Vector3.one * 0.001f;
            }

            var imageObject = new GameObject("ReturnedFrame");
            imageObject.transform.SetParent(transform, false);
            returnedFrameRawImage = imageObject.AddComponent<RawImage>();
            var rect = returnedFrameRawImage.rectTransform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;

            EnsureStatsText();
            UpdateReturnedFrameLayout(_lastVideoFrameMessage?.width ?? 1280, _lastVideoFrameMessage?.height ?? 720);
            ApplyDisplayModeState();
        }

        private void EnsureStatsText()
        {
            if (_createdCanvas == null || _statsText != null)
            {
                return;
            }

            var statsObject = new GameObject("ReturnedFrameStats");
            statsObject.transform.SetParent(_createdCanvas.transform, false);
            _statsText = statsObject.AddComponent<Text>();
            _statsText.alignment = TextAnchor.UpperLeft;
            _statsText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _statsText.verticalOverflow = VerticalWrapMode.Overflow;
            _statsText.fontSize = 42;
            _statsText.lineSpacing = 1.1f;
            _statsText.color = new Color(1f, 1f, 1f, 0.95f);
            _statsText.font = Resources.GetBuiltinResource<Font>("Arial.ttf");

            var rect = _statsText.rectTransform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 1f);
        }

        private void EnsureComparisonToggleUi()
        {
            if (_comparisonCanvas != null)
            {
                return;
            }

            var camera = Camera.main;
            if (camera == null)
            {
                return;
            }

            var canvasObject = new GameObject("QuestViewComparisonCanvas");
            _comparisonCanvas = canvasObject.AddComponent<Canvas>();
            _comparisonCanvas.renderMode = RenderMode.WorldSpace;
            canvasObject.AddComponent<CanvasScaler>();
            canvasObject.AddComponent<GraphicRaycaster>();
            canvasObject.transform.SetParent(camera.transform, false);
            canvasObject.transform.localPosition = new Vector3(0f, -0.26f, 0.75f);
            canvasObject.transform.localRotation = Quaternion.identity;
            canvasObject.transform.localScale = Vector3.one * 0.001f;

            var textObject = new GameObject("ComparisonText");
            textObject.transform.SetParent(canvasObject.transform, false);
            _comparisonText = textObject.AddComponent<Text>();
            _comparisonText.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            _comparisonText.fontSize = 40;
            _comparisonText.alignment = TextAnchor.MiddleCenter;
            _comparisonText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _comparisonText.verticalOverflow = VerticalWrapMode.Overflow;
            _comparisonText.color = new Color(1f, 1f, 1f, 0.92f);

            var rect = _comparisonText.rectTransform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(920f, 150f);

            UpdateComparisonText();
        }

        private void UpdateComparisonText()
        {
            if (_comparisonCanvas == null)
            {
                EnsureComparisonToggleUi();
            }

            if (_comparisonText == null)
            {
                return;
            }

            var modeLabel = displayMode switch
            {
                DisplayMode.PassthroughPreview => "normal view",
                DisplayMode.ReturnedFrames => "return view (flat)",
                DisplayMode.WorldAwareReturnedFrames => "return view (world-aware)",
                DisplayMode.MetadataOnly => "metadata only",
                _ => displayMode.ToString()
            };

            var controlHint = allowQuestComparisonToggle
                ? "Left or right thumbstick click: cycle normal -> flat -> world-aware"
                : "Toggle disabled";

            _comparisonText.text =
                $"View: {modeLabel}\n" +
                controlHint;
        }

        private void UpdateReturnedFrameLayout(int width, int height)
        {
            if (_createdCanvas == null || returnedFrameRawImage == null)
            {
                return;
            }

            var safeWidth = Mathf.Max(2, width);
            var safeHeight = Mathf.Max(2, height);
            var aspect = safeWidth / (float)safeHeight;
            var panelWidthPixels = Mathf.Max(300f, returnedFrameWidthMeters * 1000f);
            var panelHeightPixels = panelWidthPixels / Mathf.Max(0.1f, aspect);
            var statsHeightPixels = showStatsOverlay ? 220f : 0f;

            var canvasRect = _createdCanvas.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(panelWidthPixels, panelHeightPixels + statsHeightPixels);

            var imageRect = returnedFrameRawImage.rectTransform;
            imageRect.sizeDelta = new Vector2(panelWidthPixels, panelHeightPixels);
            imageRect.anchoredPosition = new Vector2(0f, showStatsOverlay ? -statsHeightPixels * 0.5f : 0f);

            if (_statsText != null)
            {
                _statsText.rectTransform.sizeDelta = new Vector2(panelWidthPixels, statsHeightPixels);
                _statsText.rectTransform.anchoredPosition = new Vector2(0f, (panelHeightPixels + statsHeightPixels) * 0.5f);
            }
        }

        private void ApplyDisplayModeState()
        {
            EnsureReturnedFrameTarget();

            if (_createdCanvas != null)
            {
                _createdCanvas.gameObject.SetActive(displayMode != DisplayMode.WorldAwareReturnedFrames);
            }

            if (returnedFrameRawImage != null)
            {
                returnedFrameRawImage.enabled = displayMode == DisplayMode.ReturnedFrames;
                returnedFrameRawImage.color = new Color(1f, 1f, 1f, returnedFrameOpacity);
            }

            if (_statsText != null)
            {
                _statsText.enabled = showStatsOverlay;
            }
        }

        private void UpdateStatsText()
        {
            if (!showStatsOverlay || _statsText == null)
            {
                return;
            }

            if (_lastVideoFrameReceivedAt > 0f)
            {
                var delta = _lastVideoFrameReceivedAt - _previousVideoFrameReceivedAt;
                if (delta > 0.0001f)
                {
                    _videoFramesPerSecond = 1f / delta;
                }
            }

            var payload = _lastVideoFrameMessage;
            var processor = string.IsNullOrWhiteSpace(payload?.processor) ? "unknown" : payload.processor;
            var processorKind = string.IsNullOrWhiteSpace(payload?.processor_kind) ? "n/a" : payload.processor_kind;
            var frameSize = payload == null ? "no frame yet" : $"{payload.width}x{payload.height}";
            var sourceSize = payload == null ? "n/a" : $"{payload.source_width}x{payload.source_height}";
            var mime = string.IsNullOrWhiteSpace(payload?.mime) ? "n/a" : payload.mime;
            var payloadKb = payload == null ? 0f : payload.payload_bytes / 1024f;
            var processingMs = payload == null ? 0f : payload.processing_ms;
            var detections = payload == null ? 0 : payload.detections_count;
            var frameAgeMs = _lastVideoFrameReceivedAt > 0f ? (Time.unscaledTime - _lastVideoFrameReceivedAt) * 1000f : 0f;
            _statsText.text =
                $"Mode: {displayMode}\n" +
                $"Processor: {processor} ({processorKind})\n" +
                $"Returned: {frameSize} | Source: {sourceSize}\n" +
                $"Format: {mime} | Payload: {payloadKb:F0} KB\n" +
                $"Remote track: {_remoteVideoTrackState}\n" +
                $"Processing: {processingMs:F1} ms | Detections: {detections}\n" +
                $"Receive FPS: {_videoFramesPerSecond:F1} | Frame age: {frameAgeMs:F0} ms\n" +
                $"Last event: {LastEventMessage}\n" +
                "Keys: 1 Preview  2 Flat  3 Metadata  4 World";
        }

        private static bool IsKeyPressed(KeyCode keyCode)
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(keyCode);
#else
            return false;
#endif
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

            if (_comparisonCanvas != null)
            {
                Destroy(_comparisonCanvas.gameObject);
            }
        }

        [Serializable]
        public struct ReturnedFrameInfo
        {
            public string Processor;
            public string ProcessorKind;
            public int Width;
            public int Height;
            public string Mime;
            public int PayloadBytes;
            public int SourceWidth;
            public int SourceHeight;
            public int OutputWidth;
            public int OutputHeight;
            public int DetectionsCount;
            public float ProcessingMs;
            public float ServerReceivedMs;
            public float ServerSentMs;
            public float FrameAgeMs;
            public float ReceiveFps;
            public string LastEventMessage;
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
            public int payload_bytes;
            public string processor;
            public string processor_kind;
            public string data;
            public string message;
            public string state;
            public float processing_ms;
            public float server_received_ms;
            public float server_sent_ms;
            public int source_width;
            public int source_height;
            public int output_width;
            public int output_height;
            public int detections_count;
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
