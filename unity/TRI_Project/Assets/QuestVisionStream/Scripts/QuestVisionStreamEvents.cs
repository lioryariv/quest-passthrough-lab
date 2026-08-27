using System;
using System.Collections;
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
            WorldAwareReturnedFrames,
            CameraCorrectPlaneReturnedFrames,
            DepthMapView,
            MetadataOnly,
            StereoPerEyePassthrough,
            StereoPerEyeCurvedPassthrough,
            CurvedFlatPanelReturnedFrames,
            // Appended to preserve serialized values of the existing modes.
            DepthWarpedReturnedFrames
        }

        // The depth-warped shell remains in the project for later experiments,
        // but it is intentionally unavailable in the current headset mode cycle.
        // This keeps return-view testing focused on the flat/curved camera modes.
        private const bool DepthWarpedReturnModeEnabled = false;

        public static string LastEventMessage { get; private set; } = "No QuestVisionStream events yet";
        public RawImage ReturnedFrameRawImage => returnedFrameRawImage;
        public Texture2D ReturnedFrameTexture => _returnedFrameTexture;
        public Texture ReturnedFrameDisplayTexture => _externalReturnedFrameTexture != null ? _externalReturnedFrameTexture : _returnedFrameTexture;
        public DisplayMode CurrentDisplayMode => displayMode;
        public float ReturnedFrameDistanceMeters => returnedFrameDistanceMeters;
        public float ReturnedFrameWidthMeters => returnedFrameWidthMeters;
        public float ReturnedFrameVerticalOffsetMeters => returnedFrameVerticalOffsetMeters;
        public string RemoteVideoTrackState => _remoteVideoTrackState;
        public bool HasLiveReturnedFrames => _hasDisplayedReturnedFrame;
        public bool IsPeerConnectionActive => _peerConnectionActive;
        public string ActiveProcessorName => _activeProcessorName;

        public UnityEvent onConnectionStarted;
        public UnityEvent onConnectionClosed;
        public UnityEvent onVideoStreamStarted;
        public UnityEvent onReturnedVideoReady;
        public UnityEvent<string> onDetectionsJson;
        [Header("Returned video")]
        [SerializeField] private DisplayMode displayMode = DisplayMode.PassthroughPreview;
        [SerializeField] private RawImage returnedFrameRawImage;
        [SerializeField] private bool autoCreateReturnedFrameCanvas = true;
        [SerializeField] private bool showStatsOverlay = false;
        [SerializeField] private bool allowKeyboardModeSwitching = true;
        [SerializeField] private bool allowQuestComparisonToggle = true;
        [SerializeField] private float returnedFrameDistanceMeters = 1.05f;
        [SerializeField] private float returnedFrameWidthMeters = 1.2f;
        [Tooltip("Vertical offset of the head-locked returned-frame panel. Zero centers it on the headset's forward direction.")]
        [SerializeField] private float returnedFrameVerticalOffsetMeters = 0f;
        [Range(0.05f, 1f)][SerializeField] private float returnedFrameOpacity = 1f;
        [SerializeField] private bool flipReturnedFrameVertically = false;
        [Tooltip("Hide a newly allocated external WebRTC texture briefly while Unity.WebRTC initializes it.")]
        [Min(0f)][SerializeField] private float externalReturnTrackWarmupSeconds = 0.15f;
        [SerializeField] private float remoteTrackStartupTimeoutSeconds = 2.5f;
        [SerializeField] private bool pointSampleFlatBenchmark = false;
        [SerializeField] private int maxRemoteFrameApplyFps = 30;
        [Header("Runtime Controls")]
        [SerializeField] private bool allowQuestProcessorCycling = false;
        [SerializeField] private bool requireLiveReturnedFramesBeforeProcessorCycling = true;
        [SerializeField] private string[] processorCycleOrder = { "identity", "edge", "yolo" };

        private Texture2D _returnedFrameTexture;
        private Texture _externalReturnedFrameTexture;
        private Canvas _createdCanvas;
        private Text _statsText;
        private Canvas _comparisonCanvas;
        private Text _comparisonText;
        private AspectRatioFitter _returnedFrameAspectFitter;
        private ServerMessage _lastVideoFrameMessage;
        private float _lastVideoFrameReceivedAt;
        private float _previousVideoFrameReceivedAt;
        private float _videoFramesPerSecond;
        private int _videoFramesSeen;
        private string _remoteVideoTrackState = "unknown";
        private string _returnedFrameSource = "none";
        private float _remoteVideoTrackStateChangedAt;
        private int _lastRemoteWidth;
        private int _lastRemoteHeight;
        private bool _hasDisplayedReturnedFrame;
        private int _externalReturnTrackGeneration;
        private bool _externalReturnTrackRevealPending;
        private bool _benchmarkUnstable;
        private string _benchmarkFailureReason = "none";
        private string _lastBenchmarkLogLine;
        private float _smoothedVideoFramesPerSecond;
        private bool _peerConnectionActive;
        private string _activeProcessorName = "unknown";
        private string[] _availableProcessors = Array.Empty<string>();

        public void OnPeerConnectionStarted(string _)
        {
            _peerConnectionActive = true;
            LastEventMessage = "Peer connection started";
            Debug.Log("QuestVisionStreamEvents: Peer connection started");
            onConnectionStarted?.Invoke();
            RequestProcessorState();
        }

        public void OnPeerConnectionClosed(string _)
        {
            _peerConnectionActive = false;
            LastEventMessage = "Peer connection closed";
            Debug.LogWarning("QuestVisionStreamEvents: Peer connection closed");
            onConnectionClosed?.Invoke();
        }

        public void OnVideoStarted(string _)
        {
            LastEventMessage = "Outbound video capture started";
            Debug.Log("QuestVisionStreamEvents: outbound video capture started");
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
            HandleQuestStereoModeShortcuts();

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
                    SetDisplayMode(DisplayMode.WorldAwareReturnedFrames);
                }
                else if (IsKeyPressed(KeyCode.Alpha4))
                {
                    SetDisplayMode(DisplayMode.CameraCorrectPlaneReturnedFrames);
                }
                else if (IsKeyPressed(KeyCode.Alpha5))
                {
                    SetDisplayMode(DisplayMode.DepthMapView);
                }
                else if (IsKeyPressed(KeyCode.Alpha6))
                {
                    SetDisplayMode(DisplayMode.MetadataOnly);
                }
                else if (IsKeyPressed(KeyCode.Alpha7))
                {
                    SetDisplayMode(DisplayMode.StereoPerEyePassthrough);
                }
                else if (IsKeyPressed(KeyCode.Alpha8))
                {
                    SetDisplayMode(DisplayMode.StereoPerEyeCurvedPassthrough);
                }
                else if (IsKeyPressed(KeyCode.Alpha9))
                {
                    SetDisplayMode(DisplayMode.CurvedFlatPanelReturnedFrames);
                }
                else if (IsKeyPressed(KeyCode.Alpha0))
                {
                    if (DepthWarpedReturnModeEnabled)
                    {
                        SetDisplayMode(DisplayMode.DepthWarpedReturnedFrames);
                    }
                }
            }

            HandleRuntimeProcessorCycling();

            UpdateRemoteTrackWatchdog();
            UpdateStatsText();
            UpdateComparisonText();
        }

        private void HandleQuestStereoModeShortcuts()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (OVRInput.GetDown(OVRInput.Button.Three))
            {
                SetDisplayMode(DisplayMode.StereoPerEyePassthrough);
                return;
            }

            if (OVRInput.GetDown(OVRInput.Button.Four))
            {
                SetDisplayMode(DisplayMode.StereoPerEyeCurvedPassthrough);
            }
#endif
        }

        public void SetDisplayMode(DisplayMode mode)
        {
            // Old scenes can still deserialize this enum value. Redirect it to
            // the camera-curved return mode until depth-warp testing resumes.
            if (!DepthWarpedReturnModeEnabled && mode == DisplayMode.DepthWarpedReturnedFrames)
            {
                mode = DisplayMode.WorldAwareReturnedFrames;
            }

            displayMode = mode;
            ApplyDisplayModeState();
            UpdateComparisonText();
        }

        public void ToggleNormalAndReturnView()
        {
            SetDisplayMode(
                displayMode == DisplayMode.CameraCorrectPlaneReturnedFrames ||
                displayMode == DisplayMode.WorldAwareReturnedFrames ||
                displayMode == DisplayMode.DepthWarpedReturnedFrames ||
                displayMode == DisplayMode.StereoPerEyePassthrough ||
                displayMode == DisplayMode.StereoPerEyeCurvedPassthrough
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
                    SetDisplayMode(DisplayMode.CurvedFlatPanelReturnedFrames);
                    break;
                case DisplayMode.CurvedFlatPanelReturnedFrames:
                    SetDisplayMode(DisplayMode.CameraCorrectPlaneReturnedFrames);
                    break;
                case DisplayMode.CameraCorrectPlaneReturnedFrames:
                    SetDisplayMode(DisplayMode.WorldAwareReturnedFrames);
                    break;
                case DisplayMode.WorldAwareReturnedFrames:
                    SetDisplayMode(DisplayMode.DepthMapView);
                    break;
                case DisplayMode.DepthWarpedReturnedFrames:
                    SetDisplayMode(DisplayMode.DepthMapView);
                    break;
                case DisplayMode.DepthMapView:
                    SetDisplayMode(DisplayMode.PassthroughPreview);
                    break;
                default:
                    SetDisplayMode(DisplayMode.PassthroughPreview);
                    break;
            }
        }

        public void RequestProcessorState()
        {
            // The Decart transport intentionally has no control data channel yet.
            // Processor selection remains a laptop-server launch setting for now.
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

        public RawImage EnsureAndGetReturnedFrameRawImage()
        {
            EnsureReturnedFrameTarget();
            return returnedFrameRawImage;
        }

        public void SetExternalRemoteTrackState(string state, string message = null)
        {
            var nextState = string.IsNullOrWhiteSpace(state) ? "unknown" : state;
            if (_remoteVideoTrackState != nextState)
            {
                _remoteVideoTrackState = nextState;
                _remoteVideoTrackStateChangedAt = Time.unscaledTime;
            }

            if (!string.IsNullOrWhiteSpace(message))
            {
                LastEventMessage = message;
            }
        }

        public void NotifyExternalReturnedFrame(Texture texture)
        {
            if (texture == null)
            {
                return;
            }

            EnsureReturnedFrameTarget();
            if (returnedFrameRawImage == null)
            {
                return;
            }

            var width = Mathf.Max(2, texture.width);
            var height = Mathf.Max(2, texture.height);
            var textureOrSizeChanged = _externalReturnedFrameTexture != texture ||
                                       _lastRemoteWidth != width ||
                                       _lastRemoteHeight != height;
            if (textureOrSizeChanged)
            {
                // A new decoder texture starts with a short initialization period.
                // Do not reuse a previous track's ready state for this new track.
                _hasDisplayedReturnedFrame = false;
                _externalReturnTrackRevealPending = true;
                // Record this immediately. Waiting until after the warm-up gate would
                // make every callback look like a new texture and keep the panel hidden.
                _lastRemoteWidth = width;
                _lastRemoteHeight = height;
            }
            _externalReturnedFrameTexture = texture;

            if (textureOrSizeChanged)
            {
                // On this package, OnVideoReceived can mean "a texture was allocated"
                // rather than "a new decoded frame arrived." Wait by time, not callback
                // count, so the panel cannot remain hidden forever.
                returnedFrameRawImage.texture = ReturnedFrameDisplayTexture;
                ApplyReturnedFrameUvRect();
                returnedFrameRawImage.color = new Color(1f, 1f, 1f, 0f);
                UpdateReturnedFrameLayout(width, height);
                _returnedFrameSource = "webrtc-track-external";
                var generation = ++_externalReturnTrackGeneration;
                StartCoroutine(RevealExternalReturnTextureAfterWarmup(texture, generation));
                LastEventMessage = "Warming return track";
                return;
            }

            if (_externalReturnTrackRevealPending)
            {
                return;
            }

            // The decoded WebRTC texture normally updates in place. Reconfigure
            // the Unity UI only when its reference or dimensions change, while
            // still recording every decoded frame below.
            if (textureOrSizeChanged || !_hasDisplayedReturnedFrame)
            {
                returnedFrameRawImage.texture = ReturnedFrameDisplayTexture;
                ApplyReturnedFrameUvRect();
                returnedFrameRawImage.color = new Color(1f, 1f, 1f, returnedFrameOpacity);
                _lastRemoteWidth = width;
                _lastRemoteHeight = height;
                UpdateReturnedFrameLayout(width, height);
                ApplyDisplayModeState();
            }

            _previousVideoFrameReceivedAt = _lastVideoFrameReceivedAt;
            _lastVideoFrameReceivedAt = Time.unscaledTime;
            _videoFramesSeen++;
            UpdateReceiveFps();
            _returnedFrameSource = "webrtc-track-external";
            _remoteVideoTrackState = "frames-active";
            MarkReturnedVideoReady();
        }

        private IEnumerator RevealExternalReturnTextureAfterWarmup(Texture texture, int generation)
        {
            if (externalReturnTrackWarmupSeconds > 0f)
            {
                yield return new WaitForSecondsRealtime(externalReturnTrackWarmupSeconds);
            }

            // Ignore a delayed reveal for an old track after reconnect/resolution change.
            if (generation != _externalReturnTrackGeneration || texture != _externalReturnedFrameTexture ||
                returnedFrameRawImage == null)
            {
                yield break;
            }

            returnedFrameRawImage.texture = ReturnedFrameDisplayTexture;
            ApplyReturnedFrameUvRect();
            returnedFrameRawImage.color = new Color(1f, 1f, 1f, returnedFrameOpacity);
            UpdateReturnedFrameLayout(texture.width, texture.height);
            _externalReturnTrackRevealPending = false;
            MarkReturnedVideoReady();
            ApplyDisplayModeState();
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
                    break;
                case "video_frame_binary_meta":
                    LastEventMessage = $"Binary video frame announced ({payload.width}x{payload.height})";
                    Debug.Log($"QuestVisionStreamEvents: binary returned frame metadata received ({payload.width}x{payload.height})");
                    _lastVideoFrameMessage = payload;
                    break;
                case "processor_metadata":
                    LastEventMessage = "Processor metadata received";
                    Debug.Log("QuestVisionStreamEvents: processor metadata received");
                    _lastVideoFrameMessage = payload;
                    break;
                case "remote_video_track":
                    var nextState = string.IsNullOrWhiteSpace(payload.state) ? "unknown" : payload.state;
                    if (_remoteVideoTrackState != nextState)
                    {
                        _remoteVideoTrackState = nextState;
                        _remoteVideoTrackStateChangedAt = Time.unscaledTime;
                    }
                    if (_remoteVideoTrackState == "present" ||
                        _remoteVideoTrackState == "requested" ||
                        _remoteVideoTrackState == "sink-attached")
                    {
                        _returnedFrameSource = "waiting-webrtc";
                        if (!_hasDisplayedReturnedFrame && returnedFrameRawImage != null)
                        {
                            returnedFrameRawImage.texture = null;
                            returnedFrameRawImage.color = new Color(1f, 1f, 1f, 0f);
                        }
                    }
                    LastEventMessage = $"Remote video track {_remoteVideoTrackState}";
                    Debug.Log($"QuestVisionStreamEvents: remote video track {_remoteVideoTrackState}");
                    break;
                case "ready":
                    LastEventMessage = "Server ready";
                    Debug.Log("QuestVisionStreamEvents: server ready");
                    break;
                case "processor_state":
                    ApplyProcessorState(payload);
                    break;
                default:
                    LastEventMessage = payload.type;
                    Debug.Log($"QuestVisionStreamEvents: server message type '{payload.type}'");
                    break;
            }
        }

        private void ApplyProcessorState(ServerMessage payload)
        {
            if (!string.IsNullOrWhiteSpace(payload.processor))
            {
                _activeProcessorName = payload.processor;
            }

            _availableProcessors = payload.available_processors ?? Array.Empty<string>();
            var stateMessage = string.IsNullOrWhiteSpace(payload.message) ? "processor state" : payload.message;
            var okLabel = payload.ok ? "ok" : "error";
            LastEventMessage = $"Processor {_activeProcessorName} ({okLabel})";
            Debug.Log(
                $"QuestVisionStreamEvents: processor state processor={_activeProcessorName} ok={payload.ok} message={stateMessage}");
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

            _externalReturnedFrameTexture = null;
            if (_returnedFrameTexture == null || _returnedFrameTexture.width != payload.width || _returnedFrameTexture.height != payload.height)
            {
                if (_returnedFrameTexture != null)
                {
                    Destroy(_returnedFrameTexture);
                }
                _returnedFrameTexture = new Texture2D(Mathf.Max(2, payload.width), Mathf.Max(2, payload.height), TextureFormat.RGBA32, false);
                _returnedFrameTexture.wrapMode = TextureWrapMode.Clamp;
                _returnedFrameTexture.filterMode = GetReturnedTextureFilterMode();
                _returnedFrameTexture.anisoLevel = 8;
            }

            if (!_returnedFrameTexture.LoadImage(frameBytes, false))
            {
                Debug.LogWarning("QuestVisionStreamEvents: frame image decode failed");
                return;
            }

            _returnedFrameTexture.wrapMode = TextureWrapMode.Clamp;
            _returnedFrameTexture.filterMode = GetReturnedTextureFilterMode();
            _returnedFrameTexture.anisoLevel = 8;

            returnedFrameRawImage.texture = _returnedFrameTexture;
            returnedFrameRawImage.uvRect = new Rect(0f, 0f, 1f, 1f);
            returnedFrameRawImage.color = new Color(1f, 1f, 1f, returnedFrameOpacity);
            MarkReturnedVideoReady();
            UpdateReturnedFrameLayout(payload.width, payload.height);
            ApplyDisplayModeState();
        }

        private void DisplayEncodedFrame(byte[] frameBytes, int width, int height)
        {
            if (displayMode == DisplayMode.MetadataOnly)
            {
                return;
            }

            if (frameBytes == null || frameBytes.Length == 0)
            {
                return;
            }

            EnsureReturnedFrameTarget();
            if (returnedFrameRawImage == null)
            {
                return;
            }

            _externalReturnedFrameTexture = null;
            EnsureReturnedFrameTexture(width, height);
            if (!_returnedFrameTexture.LoadImage(frameBytes, false))
            {
                Debug.LogWarning("QuestVisionStreamEvents: encoded frame image decode failed");
                return;
            }

            _returnedFrameTexture.wrapMode = TextureWrapMode.Clamp;
            _returnedFrameTexture.filterMode = GetReturnedTextureFilterMode();
            _returnedFrameTexture.anisoLevel = 8;
            returnedFrameRawImage.texture = _returnedFrameTexture;
            returnedFrameRawImage.uvRect = new Rect(0f, 0f, 1f, 1f);
            returnedFrameRawImage.color = new Color(1f, 1f, 1f, returnedFrameOpacity);
            MarkReturnedVideoReady();
            UpdateReturnedFrameLayout(width, height);
            ApplyDisplayModeState();
        }

        private void MarkReturnedVideoReady()
        {
            if (_hasDisplayedReturnedFrame)
            {
                return;
            }

            _hasDisplayedReturnedFrame = true;
            LastEventMessage = "Returned video ready";
            Debug.Log("QuestVisionStreamEvents: returned video ready");
            onReturnedVideoReady?.Invoke();
            RequestProcessorState();
        }

        #if LEGACY_QVS_TRANSPORT
        private bool ShouldUseRemoteVideoFrames()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (returnedFrameTransportMode == ReturnedFrameTransportMode.DataChannelOnly)
            {
                return false;
            }

            return preferRemoteWebRtcFrames &&
                   _remoteVideoTrackState == "frames-active";
#else
            return false;
#endif
        }

        private bool ShouldPollRemoteVideoFrames()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (returnedFrameTransportMode == ReturnedFrameTransportMode.DataChannelOnly)
            {
                return false;
            }

            if (!preferRemoteWebRtcFrames)
            {
                return false;
            }

            return _remoteVideoTrackState == "present" ||
                   _remoteVideoTrackState == "frames-active";
#else
            return false;
#endif
        }

        private bool ShouldPollDataChannelBinaryFrames()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (returnedFrameTransportMode == ReturnedFrameTransportMode.WebRtcOnly)
            {
                return false;
            }

            if (returnedFrameTransportMode == ReturnedFrameTransportMode.AutoPreferWebRtc &&
                ShouldUseRemoteVideoFrames())
            {
                return false;
            }

            return true;
#else
            return false;
#endif
        }

        private void TryUpdateRemoteVideoFrame()
        {
            if (!ShouldPollRemoteVideoFrames())
            {
                return;
            }

            if (maxRemoteFrameApplyFps > 0)
            {
                var minInterval = 1f / Mathf.Max(1, maxRemoteFrameApplyFps);
                if (_lastRemoteFrameAppliedAt > 0f && (Time.unscaledTime - _lastRemoteFrameAppliedAt) < minInterval)
                {
                    return;
                }
            }

            if (TryUpdateRemoteVideoFrameViaInfoJson())
            {
                return;
            }

            TryUpdateRemoteVideoFrameViaLegacyApi();
        }

        private bool TryUpdateRemoteVideoFrameViaInfoJson()
        {
            var infoJson = QuestVisionStreamBridge.GetLatestRemoteVideoFrameInfo();
            if (string.IsNullOrWhiteSpace(infoJson))
            {
                return false;
            }

            RemoteVideoFrameInfo info;
            try
            {
                info = JsonUtility.FromJson<RemoteVideoFrameInfo>(infoJson);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"QuestVisionStreamEvents: failed to parse remote frame info: {e.Message}");
                return false;
            }

            if (info == null || !info.hasFrame || info.frame <= _lastRemoteFrameIndex || info.width <= 0 || info.height <= 0)
            {
                return false;
            }

            if (_lastRemoteFrameIndex >= 0 && info.frame <= _lastRemoteFrameIndex)
            {
                MarkBenchmarkUnstable($"non-monotonic-frame-index {info.frame} <= {_lastRemoteFrameIndex}");
                Debug.LogError($"[QualityBenchmark] non-monotonic remote frame index current={info.frame} previous={_lastRemoteFrameIndex}");
                return false;
            }

            var rgba = QuestVisionStreamBridge.ConsumeLatestRemoteVideoFrameRgba();
            if (rgba == null || rgba.Length == 0)
            {
                return false;
            }

            var expectedByteCount = Mathf.Max(1, info.width * info.height * 4);
            if (rgba.Length < expectedByteCount)
            {
                MarkBenchmarkUnstable($"short-rgba-frame {rgba.Length}<{expectedByteCount}");
                Debug.LogWarning($"QuestVisionStreamEvents: remote RGBA frame too small ({rgba.Length} < {expectedByteCount})");
                return false;
            }

            if (rgba.Length != expectedByteCount)
            {
                MarkBenchmarkUnstable($"byte-mismatch {rgba.Length}!={expectedByteCount}");
                Debug.LogError($"[QualityBenchmark] remote RGBA byte mismatch actual={rgba.Length} expected={expectedByteCount} frame={info.frame}");
            }

            if ((_lastRemoteWidth > 0 && _lastRemoteHeight > 0) &&
                (_lastRemoteWidth != info.width || _lastRemoteHeight != info.height))
            {
                MarkBenchmarkUnstable($"remote-resolution-change {_lastRemoteWidth}x{_lastRemoteHeight}->{info.width}x{info.height}");
                Debug.LogError($"[QualityBenchmark] remote resolution changed from {_lastRemoteWidth}x{_lastRemoteHeight} to {info.width}x{info.height}");
            }

            _lastRemoteByteCount = rgba.Length;
            _remoteBadFrameCount = info.badFrameCount;
            _remoteResolutionChangeCount = info.resolutionChangeCount;
            _remoteTrackRestartCount = info.trackRestartCount;

            DisplayRemoteVideoFrame(rgba, info.width, info.height);
            _lastRemoteFrameIndex = info.frame;
            _lastLegacyRemoteFrameIndex = info.frame;
            _lastRemoteWidth = info.width;
            _lastRemoteHeight = info.height;
            _previousVideoFrameReceivedAt = _lastVideoFrameReceivedAt;
            _lastVideoFrameReceivedAt = Time.unscaledTime;
            _videoFramesSeen++;
            _lastRemoteFrameAppliedAt = _lastVideoFrameReceivedAt;
            _returnedFrameSource = "webrtc-track";
            _remoteVideoTrackState = "frames-active";
            LastEventMessage = $"Remote video frame received ({info.width}x{info.height})";
            return true;
        }

        private void TryUpdateDataChannelBinaryFrame()
        {
            if (!ShouldPollDataChannelBinaryFrames())
            {
                return;
            }

            var infoJson = QuestVisionStreamBridge.GetLatestDataChannelFrameInfo();
            if (string.IsNullOrWhiteSpace(infoJson))
            {
                return;
            }

            DataChannelFrameInfo info;
            try
            {
                info = JsonUtility.FromJson<DataChannelFrameInfo>(infoJson);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"QuestVisionStreamEvents: failed to parse data-channel frame info: {e.Message}");
                return;
            }

            if (info == null || !info.hasFrame || info.frame <= _lastBinaryFrameIndex || info.width <= 0 || info.height <= 0)
            {
                return;
            }

            var encodedBytes = QuestVisionStreamBridge.ConsumeLatestDataChannelFrameBytes();
            if (encodedBytes == null || encodedBytes.Length == 0)
            {
                return;
            }

            DisplayEncodedFrame(encodedBytes, info.width, info.height);
            _lastBinaryFrameIndex = info.frame;
            _lastRemoteByteCount = encodedBytes.Length;
            _previousVideoFrameReceivedAt = _lastVideoFrameReceivedAt;
            _lastVideoFrameReceivedAt = Time.unscaledTime;
            _videoFramesSeen++;
            _lastRemoteFrameAppliedAt = _lastVideoFrameReceivedAt;
            _returnedFrameSource = "data-channel-binary";
            LastEventMessage = $"Binary data-channel frame received ({info.width}x{info.height})";
        }

        private void TryUpdateRemoteVideoFrameViaLegacyApi()
        {
            if (!QuestVisionStreamBridge.HasRemoteVideoTrack())
            {
                return;
            }

            var frameCount = QuestVisionStreamBridge.GetRemoteVideoFrameCount();
            var width = QuestVisionStreamBridge.GetRemoteVideoFrameWidth();
            var height = QuestVisionStreamBridge.GetRemoteVideoFrameHeight();
            if (frameCount <= _lastLegacyRemoteFrameIndex || width <= 0 || height <= 0)
            {
                return;
            }

            var rgba = QuestVisionStreamBridge.GetLatestRemoteVideoFrameRgba();
            if (rgba == null || rgba.Length == 0)
            {
                return;
            }

            var expectedByteCount = Mathf.Max(1, width * height * 4);
            if (rgba.Length < expectedByteCount)
            {
                MarkBenchmarkUnstable($"legacy-short-rgba-frame {rgba.Length}<{expectedByteCount}");
                Debug.LogWarning($"QuestVisionStreamEvents: legacy remote RGBA frame too small ({rgba.Length} < {expectedByteCount})");
                return;
            }

            if (rgba.Length != expectedByteCount)
            {
                MarkBenchmarkUnstable($"legacy-byte-mismatch {rgba.Length}!={expectedByteCount}");
                Debug.LogError($"[QualityBenchmark] legacy RGBA byte mismatch actual={rgba.Length} expected={expectedByteCount} frame={frameCount}");
            }

            DisplayRemoteVideoFrame(rgba, width, height);
            _lastLegacyRemoteFrameIndex = frameCount;
            _lastRemoteFrameIndex = (int)Mathf.Clamp(frameCount, 0, int.MaxValue);
            _lastRemoteWidth = width;
            _lastRemoteHeight = height;
            _previousVideoFrameReceivedAt = _lastVideoFrameReceivedAt;
            _lastVideoFrameReceivedAt = Time.unscaledTime;
            _videoFramesSeen++;
            _lastRemoteFrameAppliedAt = _lastVideoFrameReceivedAt;
            _returnedFrameSource = "webrtc-track";
            _remoteVideoTrackState = "frames-active";
            LastEventMessage = $"Remote video frame received ({width}x{height})";
        }

        private void DisplayRemoteVideoFrame(byte[] rgba, int width, int height)
        {
            EnsureReturnedFrameTarget();
            if (returnedFrameRawImage == null)
            {
                return;
            }

            _externalReturnedFrameTexture = null;
            EnsureReturnedFrameTexture(width, height);
            _returnedFrameTexture.LoadRawTextureData(rgba);
            _returnedFrameTexture.Apply(false, false);
            returnedFrameRawImage.texture = ReturnedFrameDisplayTexture;
            ApplyReturnedFrameUvRect();
            returnedFrameRawImage.color = new Color(1f, 1f, 1f, returnedFrameOpacity);
            _hasDisplayedReturnedFrame = true;
            UpdateReturnedFrameLayout(width, height);
            ApplyDisplayModeState();
        }
        #endif

        private void ApplyReturnedFrameUvRect()
        {
            if (returnedFrameRawImage == null)
            {
                return;
            }

            // Flat return view is the transport benchmark and receives the decoder's
            // orientation directly. Curved projection can opt into a separate UV flip.
            var shouldFlipTexture = displayMode != DisplayMode.ReturnedFrames && flipReturnedFrameVertically;
            returnedFrameRawImage.uvRect = shouldFlipTexture
                ? new Rect(0f, 1f, 1f, -1f)
                : new Rect(0f, 0f, 1f, 1f);

            var rectTransform = returnedFrameRawImage.rectTransform;
            if (rectTransform != null)
            {
                rectTransform.localScale = Vector3.one;
                rectTransform.localRotation = Quaternion.identity;
            }
        }

        private void EnsureReturnedFrameTexture(int width, int height)
        {
            if (_returnedFrameTexture == null || _returnedFrameTexture.width != width || _returnedFrameTexture.height != height)
            {
                if (_returnedFrameTexture != null)
                {
                    Destroy(_returnedFrameTexture);
                }

                _returnedFrameTexture = new Texture2D(Mathf.Max(2, width), Mathf.Max(2, height), TextureFormat.RGBA32, false);
                _returnedFrameTexture.wrapMode = TextureWrapMode.Clamp;
                _returnedFrameTexture.filterMode = GetReturnedTextureFilterMode();
                _returnedFrameTexture.anisoLevel = 8;
            }
        }


        private void EnsureReturnedFrameTarget()
        {
            if (returnedFrameRawImage != null)
            {
                UpdateReturnedFrameLayout(
                    _lastRemoteWidth > 0 ? _lastRemoteWidth : _lastVideoFrameMessage?.width ?? 1280,
                    _lastRemoteHeight > 0 ? _lastRemoteHeight : _lastVideoFrameMessage?.height ?? 720);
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
            _returnedFrameAspectFitter = imageObject.AddComponent<AspectRatioFitter>();
            _returnedFrameAspectFitter.aspectMode = AspectRatioFitter.AspectMode.WidthControlsHeight;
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
            canvasObject.transform.localPosition = new Vector3(0f, -0.18f, 0.62f);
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
                DisplayMode.CurvedFlatPanelReturnedFrames => "return view (flat curved wrap)",
                DisplayMode.WorldAwareReturnedFrames => "return view (curved)",
                DisplayMode.DepthWarpedReturnedFrames => "return view (depth-warped shell)",
                DisplayMode.CameraCorrectPlaneReturnedFrames => "return view (camera-plane aligned)",
                DisplayMode.DepthMapView => "depth map view",
                DisplayMode.StereoPerEyePassthrough => "stereo passthrough (local debug)",
                DisplayMode.StereoPerEyeCurvedPassthrough => "stereo curved (local debug)",
                DisplayMode.MetadataOnly => "metadata only",
                _ => displayMode.ToString()
            };

            var controlHint = allowQuestComparisonToggle
                ? "Left or right thumbstick click: cycle normal -> flat -> flat-curved -> plane -> curved -> depth-warp -> depth"
                : "Toggle disabled";

            var processorHint = allowQuestProcessorCycling
                ? $"A/B: cycle processor | active={_activeProcessorName}"
                : $"Processor: {_activeProcessorName}";

            _comparisonText.text =
                $"View: {modeLabel}\n" +
                $"{controlHint}\n" +
                "9: flat curved wrap | X: stereo plane | Y: stereo curved\n" +
                processorHint;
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
            if (_returnedFrameAspectFitter == null && returnedFrameRawImage != null)
            {
                _returnedFrameAspectFitter = returnedFrameRawImage.GetComponent<AspectRatioFitter>();
            }
            if (_returnedFrameAspectFitter != null)
            {
                _returnedFrameAspectFitter.aspectRatio = aspect;
            }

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
                // Keep the receiver canvas alive even when flat view is hidden so the
                // WebRTC video sink continues updating for camera-plane / curved modes.
                _createdCanvas.gameObject.SetActive(true);
            }

            if (returnedFrameRawImage != null)
            {
                var shouldShowReturnedImage = displayMode == DisplayMode.ReturnedFrames && HasReturnedFrameToShow();
                var displayTexture = HasReturnedFrameToShow() ? ReturnedFrameDisplayTexture : null;
                returnedFrameRawImage.enabled = true;
                ApplyReturnedFrameUvRect();
                returnedFrameRawImage.color = shouldShowReturnedImage
                    ? new Color(1f, 1f, 1f, returnedFrameOpacity)
                    : new Color(1f, 1f, 1f, 0f);
                if (displayTexture != null)
                {
                    returnedFrameRawImage.texture = displayTexture;
                }
            }

            if (_returnedFrameTexture != null)
            {
                _returnedFrameTexture.wrapMode = TextureWrapMode.Clamp;
                _returnedFrameTexture.filterMode = GetReturnedTextureFilterMode();
                _returnedFrameTexture.anisoLevel = 8;
            }

            if (_statsText != null)
            {
                _statsText.enabled = showStatsOverlay && displayMode == DisplayMode.ReturnedFrames;
            }
        }

        private void UpdateStatsText()
        {
            if (!showStatsOverlay || _statsText == null)
            {
                return;
            }

            var payload = _lastVideoFrameMessage;
            var processor = string.IsNullOrWhiteSpace(payload?.processor) ? "unknown" : payload.processor;
            var processorKind = string.IsNullOrWhiteSpace(payload?.processor_kind) ? "n/a" : payload.processor_kind;
            var frameSize = _lastRemoteWidth > 0 && _lastRemoteHeight > 0
                ? $"{_lastRemoteWidth}x{_lastRemoteHeight}"
                : payload == null ? "no frame yet" : $"{payload.width}x{payload.height}";
            var sourceSize = payload == null ? "n/a" : $"{payload.source_width}x{payload.source_height}";
            var mime = string.IsNullOrWhiteSpace(payload?.mime) ? "n/a" : payload.mime;
            var payloadKb = payload == null ? 0f : payload.payload_bytes / 1024f;
            var processingMs = payload == null ? 0f : payload.processing_ms;
            var detections = payload == null ? 0 : payload.detections_count;
            var diffusionBackend = string.IsNullOrWhiteSpace(payload?.metadata?.backend) ? "n/a" : payload.metadata.backend;
            var droppedInputFrames = payload?.metadata?.dropped_input_frames ?? 0;
            var backendProcessingMs = payload?.metadata?.reported_backend_processing_ms ?? 0f;
            var frameAgeMs = _lastVideoFrameReceivedAt > 0f ? (Time.unscaledTime - _lastVideoFrameReceivedAt) * 1000f : 0f;
            var sender = DecartStylePassthroughStreamer.ActiveInstance;
            var usbSender = sender == null ? FindFirstObjectByType<UsbAdbPassthroughStreamer>() : null;
            var captureSize = sender != null
                ? sender.SourceResolution == Vector2Int.zero ? "n/a" : $"{sender.SourceResolution.x}x{sender.SourceResolution.y}"
                : usbSender == null || usbSender.SourceResolution == Vector2Int.zero
                ? "n/a"
                : $"{usbSender.SourceResolution.x}x{usbSender.SourceResolution.y}";
            var outboundSize = sender != null
                ? sender.EffectiveStreamResolution == Vector2Int.zero ? "n/a" : $"{sender.EffectiveStreamResolution.x}x{sender.EffectiveStreamResolution.y}"
                : usbSender == null || usbSender.EffectiveStreamResolution == Vector2Int.zero
                ? "n/a"
                : $"{usbSender.EffectiveStreamResolution.x}x{usbSender.EffectiveStreamResolution.y}";
            var senderLabel = sender != null ? "Decart Unity WebRTC" : usbSender != null ? "USB ADB JPEG" : "none";
            var targetFps = sender != null ? (int)sender.MaximumFramerate : usbSender != null ? usbSender.MaximumFramesPerSecond : 0;
            var bitrateLabel = sender != null
                ? $"{sender.MinimumBitrateBps / 1_000_000}-{sender.MaximumBitrateBps / 1_000_000} Mbps"
                : usbSender != null ? "JPEG (quality configured on Quest)" : "n/a";
            var captureActive = sender != null ? sender.IsCaptureActive : usbSender != null && usbSender.IsCaptureActive;
            var displayTexture = ReturnedFrameDisplayTexture;
            var displaySize = displayTexture == null
                ? "none"
                : $"{displayTexture.width}x{displayTexture.height}";
            var filterLabel = GetReturnedTextureFilterMode() == FilterMode.Point ? "point" : "bilinear";
            var benchmarkState = _benchmarkUnstable ? $"unstable ({_benchmarkFailureReason})" : "stable";
            _statsText.text =
                $"Mode: {displayMode}\n" +
                $"Processor: {processor} ({processorKind})\n" +
                $"Capture: {captureSize} | Outbound: {outboundSize}\n" +
                $"Returned: {frameSize} | Displayed: {displaySize}\n" +
                $"Server source: {sourceSize}\n" +
                $"Return path: {_returnedFrameSource}\n" +
                $"Format: {mime} | Payload: {payloadKb:F0} KB | Filter: {filterLabel}\n" +
                $"Remote track: {_remoteVideoTrackState} | Sender: {senderLabel}\n" +
                $"Target FPS: {targetFps} | Bitrate: {bitrateLabel}\n" +
                $"Capture active: {captureActive} | Benchmark: {benchmarkState}\n" +
                $"Processing: {processingMs:F1} ms | Backend: {diffusionBackend} ({backendProcessingMs:F1} ms) | Dropped: {droppedInputFrames}\n" +
                $"Detections: {detections}\n" +
                $"Receive FPS: {_videoFramesPerSecond:F1} | Frame age: {frameAgeMs:F0} ms\n" +
                $"Last event: {LastEventMessage}\n" +
                "Keys: 1 Preview  2 Flat  3 Curved  4 CameraPlane  5 DepthMap  6 Metadata  7 StereoPlane  8 StereoCurved  9 FlatCurvedWrap  0 DepthWarp | X StereoPlane | Y StereoCurved";

            LogCanonicalBenchmarkLine(senderLabel, captureSize, outboundSize, frameSize, displaySize, sourceSize);
        }

        private void LogCanonicalBenchmarkLine(string senderLabel, string captureSize, string outboundSize, string returnedSize, string displayedSize, string sourceSize)
        {
            var line =
                $"[QualityBenchmark] sender={senderLabel} quest-capture={captureSize} unity-outbound={outboundSize} laptop-in={sourceSize} return={returnedSize} displayed={displayedSize} unstable={_benchmarkUnstable}";
            if (line == _lastBenchmarkLogLine)
            {
                return;
            }

            _lastBenchmarkLogLine = line;
            Debug.Log(line);
        }

        private void MarkBenchmarkUnstable(string reason)
        {
            _benchmarkUnstable = true;
            _benchmarkFailureReason = reason;
        }

        private FilterMode GetReturnedTextureFilterMode()
        {
            return pointSampleFlatBenchmark && displayMode == DisplayMode.ReturnedFrames
                ? FilterMode.Point
                : FilterMode.Bilinear;
        }

        private void UpdateReceiveFps()
        {
            var delta = _lastVideoFrameReceivedAt - _previousVideoFrameReceivedAt;
            if (delta <= 0.0001f)
            {
                return;
            }

            var instantaneousFps = 1f / delta;
            _smoothedVideoFramesPerSecond = _smoothedVideoFramesPerSecond <= 0f
                ? instantaneousFps
                : Mathf.Lerp(_smoothedVideoFramesPerSecond, instantaneousFps, 0.2f);
            _videoFramesPerSecond = maxRemoteFrameApplyFps > 0
                ? Mathf.Min(_smoothedVideoFramesPerSecond, maxRemoteFrameApplyFps)
                : _smoothedVideoFramesPerSecond;
        }

        private void UpdateRemoteTrackWatchdog()
        {
            if (_remoteVideoTrackState != "present" &&
                _remoteVideoTrackState != "requested" &&
                _remoteVideoTrackState != "sink-attached")
            {
                return;
            }

            if (_hasDisplayedReturnedFrame)
            {
                return;
            }

            if (Time.unscaledTime - _remoteVideoTrackStateChangedAt < remoteTrackStartupTimeoutSeconds)
            {
                return;
            }

            _returnedFrameSource = "waiting-webrtc-timeout";
            LastEventMessage = "Remote track startup timeout";
        }

        private void HandleRuntimeProcessorCycling()
        {
            if (!allowQuestProcessorCycling || processorCycleOrder == null || processorCycleOrder.Length == 0)
            {
                return;
            }

            if (!_peerConnectionActive)
            {
                return;
            }

            if (requireLiveReturnedFramesBeforeProcessorCycling && !_hasDisplayedReturnedFrame)
            {
                return;
            }

            if (OVRInput.GetDown(OVRInput.Button.One))
            {
                CycleProcessor(+1);
            }
            else if (OVRInput.GetDown(OVRInput.Button.Two))
            {
                CycleProcessor(-1);
            }
        }

        private void CycleProcessor(int direction)
        {
            if (processorCycleOrder == null || processorCycleOrder.Length == 0)
            {
                return;
            }

            var currentIndex = Array.FindIndex(
                processorCycleOrder,
                processor => string.Equals(processor, _activeProcessorName, StringComparison.OrdinalIgnoreCase));
            if (currentIndex < 0)
            {
                currentIndex = 0;
            }

            var nextIndex = (currentIndex + direction + processorCycleOrder.Length) % processorCycleOrder.Length;
            var nextProcessor = processorCycleOrder[nextIndex];
            if (string.IsNullOrWhiteSpace(nextProcessor))
            {
                return;
            }

            SendSetProcessorControl(nextProcessor.Trim());
        }

        private void SendSetProcessorControl(string processorName)
        {
            LastEventMessage = $"Processor switch unavailable: restart server with {processorName}";
            Debug.LogWarning("QuestVisionStreamEvents: Decart transport has no processor control channel.");
        }

        private static string EscapeJsonString(string value)
        {
            return string.IsNullOrEmpty(value)
                ? string.Empty
                : value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private bool HasReturnedFrameToShow()
        {
            if (ReturnedFrameDisplayTexture == null)
            {
                return false;
            }

            return _returnedFrameSource == "webrtc-track-external";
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
            public bool ok;
            public string[] available_processors;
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
            public string backend;
            public int dropped_input_frames;
            public float reported_backend_processing_ms;
        }

        [Serializable]
        private class RemoteVideoFrameInfo
        {
            public int frame;
            public int width;
            public int height;
            public int rotation;
            public long timestampNs;
            public bool hasFrame;
            public int byteCount;
            public string bufferKind;
            public string bufferClass;
            public int textureId;
            public string textureType;
            public int badFrameCount;
            public int resolutionChangeCount;
            public int trackRestartCount;
            public bool firstFrameAfterReconnect;
            public bool firstFrameAfterTrackRestart;
            public bool firstFrameAfterResolutionChange;
        }

        [Serializable]
        private class DataChannelFrameInfo
        {
            public int frame;
            public int width;
            public int height;
            public string mime;
            public int byteCount;
            public bool hasFrame;
        }

        [Serializable]
        private class CaptureDiagnostics
        {
            public int expectedWidth;
            public int expectedHeight;
            public int lastAcceptedWidth;
            public int lastAcceptedHeight;
            public long rejectedFrameCount;
        }
    } 
}
