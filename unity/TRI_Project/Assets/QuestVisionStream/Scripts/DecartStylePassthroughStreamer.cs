// Wi-Fi/WebRTC sender.
//
// The real implementation calls WebRTCConnection accessors (SetCustomWebSocketUrl,
// SetVideoResolution, SetEncodingProfile, SetStreamingCamera, SetVideoReceiver,
// SetAutoStartVideoTransmission, RemoteVideoFrameReceived) that were hand-added to a local
// SimpleWebRTC checkout and never committed, so it cannot compile against the published
// package. Define DECART_WEBRTC once those package edits are restored.
//
// The wired USB transport does not need this class, but QuestVisionStreamEvents' overlay and
// UsbAdbPassthroughStreamer's duplicate-sender guard both reference the type. The #else stub
// keeps ActiveInstance null so every one of those call sites falls through to the USB sender.
#if DECART_WEBRTC
using System.Collections;
using PassthroughCameraSamples;
using QuestVisionStream.Utils;
using SimpleWebRTC;
using UnityEngine;
using UnityEngine.UI;
using Unity.WebRTC;

namespace QuestVisionStream
{
    // Converts Meta's live camera texture into one configurable outbound WebRTC
    // video track. It deliberately does not render the user's XR view.
    public class DecartStylePassthroughStreamer : MonoBehaviour
    {
        private const int CaptureOnlyLayer = 31;

        // The active scene has one sender. Other components use this to report the
        // actual Decart capture settings instead of stale Android-plugin diagnostics.
        public static DecartStylePassthroughStreamer ActiveInstance { get; private set; }

        [Header("Quest passthrough")]
        [SerializeField] private WebCamTextureManager passthroughCameraManager;
        [SerializeField] private RawImage localPreviewRawImage;
        [SerializeField] private QuestVisionStreamEvents questVisionStreamEvents;

        [Header("Decart-style WebRTC")]
        [SerializeField] private WebRTCConnection webRtcConnection;
        [SerializeField] private string signalingServerUrl = "wss://your-signaling-server.example.com";
        [SerializeField] private Vector2Int streamResolution = new Vector2Int(1280, 960);
        [SerializeField] private bool preservePassthroughAspect = true;
        [SerializeField] private bool autoConnect = true;
        [Tooltip("The laptop return path applies the single vertical correction before encoding. Keep this false so Unity.WebRTC does not add a second flip.")]
        [SerializeField] private bool flipReceivedVideoVertically = false;
        [SerializeField] private ulong videoMinBitrateBps = 2000000UL;
        [SerializeField] private ulong videoMaxBitrateBps = 6000000UL;
        [SerializeField] private uint videoMaxFramerate = 24U;
        [Tooltip("Fail with a useful error instead of waiting forever when camera permission or passthrough initialization fails.")]
        [SerializeField] private float passthroughStartupTimeoutSeconds = 15f;

        [Header("Capture bridge")]
        [SerializeField] private Camera streamingCamera;
        [SerializeField] private MeshRenderer captureRenderer;
        [Tooltip("Physical depth of the capture quad. It must be beyond the near clip plane, but does not change image scale because capture is orthographic.")]
        [Min(0.02f)]
        [SerializeField] private float capturePlaneDistance = 1.0f;
        [Tooltip("Visible only if source and requested stream aspect ratios differ; black bars preserve pixels instead of cropping them.")]
        [SerializeField] private Color captureBackgroundColor = Color.black;

        private WebCamTexture _webcamTexture;
        private Material _captureMaterial;
        private RawImage _returnedFrameTarget;
        private Texture _lastObservedReturnedTexture;
        private Vector2Int _effectiveStreamResolution;

        public Vector2Int SourceResolution => _webcamTexture == null
            ? Vector2Int.zero
            : new Vector2Int(_webcamTexture.width, _webcamTexture.height);
        public Vector2Int EffectiveStreamResolution => _effectiveStreamResolution;
        public ulong MinimumBitrateBps => videoMinBitrateBps;
        public ulong MaximumBitrateBps => videoMaxBitrateBps;
        public uint MaximumFramerate => videoMaxFramerate;
        public bool IsCaptureActive => webRtcConnection != null && webRtcConnection.IsVideoTransmissionActive;

        private void Awake()
        {
            if (ActiveInstance != null && ActiveInstance != this)
            {
                Debug.LogError("DecartStylePassthroughStreamer: more than one sender is active. Disable the duplicate to avoid two competing WebRTC streams.");
                enabled = false;
                return;
            }

            ActiveInstance = this;

            // This is a static Unity.WebRTC setting. Apply it before any connection or
            // decoded texture can exist, rather than after passthrough-camera startup in
            // Start(). That prevents the first returned frame from using a different
            // orientation than later frames.
            ApplyReceivedVideoOrientation();
        }

        private IEnumerator Start()
        {
            if (passthroughCameraManager == null)
            {
                passthroughCameraManager = FindFirstObjectByType<WebCamTextureManager>();
            }

            if (webRtcConnection == null)
            {
                webRtcConnection = FindFirstObjectByType<WebRTCConnection>();
            }

            if (questVisionStreamEvents == null)
            {
                questVisionStreamEvents = FindFirstObjectByType<QuestVisionStreamEvents>();
            }

            if (passthroughCameraManager == null || webRtcConnection == null)
            {
                Debug.LogError("DecartStylePassthroughStreamer: missing passthrough camera manager or WebRTCConnection.");
                yield break;
            }

            if (!HasUsableSignalingUrl())
            {
                Debug.LogError(
                    "DecartStylePassthroughStreamer: set a current wss:// signaling URL before building. " +
                    "Start ngrok, then update this component's Signaling Server Url in the active scene.");
                yield break;
            }

            // Meta owns this texture. Wait until it has produced a real camera frame
            // before using its dimensions to size our WebRTC capture camera. A timeout
            // turns a missing permission/device issue into a visible error instead of an
            // app that appears to hang forever.
            var startupDeadline = Time.realtimeSinceStartup + Mathf.Max(1f, passthroughStartupTimeoutSeconds);
            while (!HasReadyPassthroughFrame())
            {
                if (Time.realtimeSinceStartup >= startupDeadline)
                {
                    Debug.LogError("DecartStylePassthroughStreamer: passthrough camera did not produce a frame before timeout. Check camera permission and WebCamTextureManager.");
                    yield break;
                }

                yield return null;
            }

            _webcamTexture = passthroughCameraManager.WebCamTexture;
            _effectiveStreamResolution = GetEffectiveStreamResolution();
            if (localPreviewRawImage != null)
            {
                localPreviewRawImage.texture = _webcamTexture;
            }

            // The private camera sees only a quad textured with the passthrough image.
            // Unity WebRTC captures this camera, avoiding the retired C# -> JNI byte path.
            EnsureCaptureBridge();
            ApplyPassthroughTexture();
            ConfigureWebRtcConnection();
            BindReturnedFrameDisplay();
            webRtcConnection.RemoteVideoFrameReceived += HandleRemoteVideoFrame;

            if (autoConnect)
            {
                questVisionStreamEvents?.SetExternalRemoteTrackState("requested", "Waiting for Decart-style remote video");
                webRtcConnection.Connect();
            }
        }

        private void Update()
        {
            if (questVisionStreamEvents == null || _returnedFrameTarget == null)
            {
                return;
            }

            // SimpleWebRTC assigns its decoded remote-track texture here. The texture may
            // then update in place every frame; this check only registers a new track or
            // texture allocation with the shared return-view coordinator.
            var receivedTexture = _returnedFrameTarget.texture;
            if (receivedTexture == null || receivedTexture == _lastObservedReturnedTexture)
            {
                return;
            }

            _lastObservedReturnedTexture = receivedTexture;
            HandleRemoteVideoFrame(receivedTexture);
        }

        private void OnDestroy()
        {
            if (ActiveInstance == this)
            {
                ActiveInstance = null;
            }

            if (_captureMaterial != null)
            {
                Destroy(_captureMaterial);
            }

            if (webRtcConnection != null)
            {
                webRtcConnection.RemoteVideoFrameReceived -= HandleRemoteVideoFrame;
            }
        }

        private void HandleRemoteVideoFrame(Texture texture)
        {
            if (texture == null || questVisionStreamEvents == null)
            {
                return;
            }

            _lastObservedReturnedTexture = texture;
            questVisionStreamEvents.SetExternalRemoteTrackState("frames-active", "Decart-style remote video active");
            questVisionStreamEvents.NotifyExternalReturnedFrame(texture);
        }

        private void EnsureCaptureBridge()
        {
            if (streamingCamera == null)
            {
                var cameraObject = new GameObject("DecartStyleStreamingCamera");
                cameraObject.transform.SetParent(transform, false);
                cameraObject.transform.localPosition = new Vector3(0f, 0f, 0f);
                cameraObject.transform.localRotation = Quaternion.identity;
                streamingCamera = cameraObject.AddComponent<Camera>();
            }

            if (captureRenderer == null)
            {
                // A Unity quad is the simplest rectangular mesh: two triangles. It is
                // a private GPU canvas for the camera image, not a panel the user sees.
                var plane = GameObject.CreatePrimitive(PrimitiveType.Quad);
                plane.name = "DecartStyleCaptureQuad";
                plane.transform.SetParent(streamingCamera.transform, false);
                plane.transform.localPosition = new Vector3(0f, 0f, capturePlaneDistance);
                plane.transform.localRotation = Quaternion.identity;
                captureRenderer = plane.GetComponent<MeshRenderer>();
                var colliderComponent = plane.GetComponent<Collider>();
                if (colliderComponent != null)
                {
                    Destroy(colliderComponent);
                }
            }

            // Layer 31 is visible only to the streaming camera. It prevents the capture
            // quad from appearing in the user's normal XR view or recursively capturing itself.
            SetLayerRecursively(streamingCamera.gameObject, CaptureOnlyLayer);

            if (_captureMaterial == null)
            {
                var shader = Shader.Find("Unlit/Texture");
                if (shader == null)
                {
                    shader = Shader.Find("Sprites/Default");
                }
                _captureMaterial = new Material(shader);
            }

            captureRenderer.sharedMaterial = _captureMaterial;

            // Scale the private canvas to match the desired capture camera aspect.
            // This preserves the camera image rather than stretching it. If the stream
            // shape differs, the configured background color fills unused pixels.
            var sourceAspect = Mathf.Max(0.1f, _webcamTexture.width / (float)_webcamTexture.height);
            var targetAspect = Mathf.Max(0.1f, _effectiveStreamResolution.x / (float)Mathf.Max(1, _effectiveStreamResolution.y));
            var quadWidth = sourceAspect >= targetAspect ? sourceAspect : targetAspect;
            var quadHeight = sourceAspect >= targetAspect ? 1f : targetAspect / sourceAspect;
            captureRenderer.transform.localScale = new Vector3(quadWidth, quadHeight, 1f);

            streamingCamera.clearFlags = CameraClearFlags.SolidColor;
            streamingCamera.backgroundColor = captureBackgroundColor;
            // Unity WebRTC's active API captures a Camera. This orthographic camera
            // produces a fixed-size GPU render target from the quad with no CPU readback.
            // It is transport input, not an attempt to reproject the view in 3D.
            streamingCamera.orthographic = true;
            streamingCamera.orthographicSize = 0.5f;
            streamingCamera.aspect = targetAspect;
            streamingCamera.nearClipPlane = 0.01f;
            streamingCamera.farClipPlane = 5f;
            streamingCamera.cullingMask = 1 << CaptureOnlyLayer;
            streamingCamera.stereoTargetEye = StereoTargetEyeMask.None;
            streamingCamera.depth = -100f;

            HideCaptureLayerFromOtherCameras();
        }

        private void ApplyPassthroughTexture()
        {
            if (_captureMaterial != null)
            {
                // WebCamTexture is a live texture: this assigns its GPU surface once.
                // Later camera frames update that same surface automatically.
                _captureMaterial.mainTexture = _webcamTexture;
            }
        }

        private void ConfigureWebRtcConnection()
        {
            // These are the only outbound video controls for this sender. The server must
            // use a compatible codec; the active prefab prefers VP8 with the Python server.
            // Orientation ownership is intentionally singular: the laptop produces upright
            // BGR pixels, and the laptop return path applies the one required vertical correction.
            // CaptureStreamTrack creates a WebRTC video track: a timed, compressed stream
            // of frames, not a saved video file and not a one-time image upload.
            ApplyReceivedVideoOrientation();
            webRtcConnection.SetCustomWebSocketUrl(signalingServerUrl);
            webRtcConnection.SetStreamingCamera(streamingCamera);
            webRtcConnection.SetVideoResolution(_effectiveStreamResolution.x, _effectiveStreamResolution.y);
            webRtcConnection.SetEncodingProfile(videoMinBitrateBps, videoMaxBitrateBps, videoMaxFramerate);
            webRtcConnection.SetAutoStartVideoTransmission(true);
        }

        private void ApplyReceivedVideoOrientation()
        {
            VideoStreamTrack.NeedReceivedVideoFlipVertically = flipReceivedVideoVertically;
        }

        private Vector2Int GetEffectiveStreamResolution()
        {
            var requestedWidth = Mathf.Max(2, streamResolution.x);
            var requestedHeight = Mathf.Max(2, streamResolution.y);
            if (!preservePassthroughAspect || _webcamTexture == null || _webcamTexture.width <= 0 || _webcamTexture.height <= 0)
            {
                return new Vector2Int(requestedWidth, requestedHeight);
            }

            return ResolutionUtils.ComputeStreamResolution(
                _webcamTexture.width,
                _webcamTexture.height,
                requestedWidth,
                requestedHeight);
        }

        private bool HasUsableSignalingUrl()
        {
            return !string.IsNullOrWhiteSpace(signalingServerUrl) &&
                   signalingServerUrl.StartsWith("wss://", System.StringComparison.OrdinalIgnoreCase) &&
                   !signalingServerUrl.Contains("REPLACE-WITH", System.StringComparison.OrdinalIgnoreCase);
        }

        private bool HasReadyPassthroughFrame()
        {
            var texture = passthroughCameraManager == null ? null : passthroughCameraManager.WebCamTexture;
            return texture != null &&
                   texture.isPlaying &&
                   texture.didUpdateThisFrame &&
                   texture.width > 32 &&
                   texture.height > 32;
        }

        private void BindReturnedFrameDisplay()
        {
            if (questVisionStreamEvents == null)
            {
                return;
            }

            _returnedFrameTarget = questVisionStreamEvents.EnsureAndGetReturnedFrameRawImage();
            if (_returnedFrameTarget == null)
            {
                Debug.LogWarning("DecartStylePassthroughStreamer: QuestVisionStreamEvents did not provide a returned frame target.");
                return;
            }

            // SimpleWebRTC writes decoded remote video straight into this RawImage. This
            // skips the retired Android plugin's I420 -> RGBA -> C# byte-array handoff.
            webRtcConnection.SetVideoReceiver(_returnedFrameTarget);
        }

        private void HideCaptureLayerFromOtherCameras()
        {
            foreach (var camera in FindObjectsByType<Camera>(FindObjectsSortMode.None))
            {
                if (camera == null || camera == streamingCamera)
                {
                    continue;
                }

                camera.cullingMask &= ~(1 << CaptureOnlyLayer);
            }
        }

        private static void SetLayerRecursively(GameObject root, int layer)
        {
            if (root == null)
            {
                return;
            }

            root.layer = layer;
            foreach (Transform child in root.transform)
            {
                if (child != null)
                {
                    SetLayerRecursively(child.gameObject, layer);
                }
            }
        }
    }
}
#else
using UnityEngine;

namespace QuestVisionStream
{
    public class DecartStylePassthroughStreamer : MonoBehaviour
    {
        public static DecartStylePassthroughStreamer ActiveInstance => null;

        public Vector2Int SourceResolution => Vector2Int.zero;
        public Vector2Int EffectiveStreamResolution => Vector2Int.zero;
        public ulong MinimumBitrateBps => 0;
        public ulong MaximumBitrateBps => 0;
        public uint MaximumFramerate => 0;
        public bool IsCaptureActive => false;
    }
}
#endif
