using System.Collections;
using PassthroughCameraSamples;
using QuestVisionStream.Utils;
using SimpleWebRTC;
using UnityEngine;
using UnityEngine.UI;
using Unity.WebRTC;

namespace QuestVisionStream
{
    public class DecartStylePassthroughStreamer : MonoBehaviour
    {
        private const int CaptureOnlyLayer = 31;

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
        [SerializeField] private bool flipReceivedVideoVertically = true;
        [SerializeField] private ulong videoMinBitrateBps = 2000000UL;
        [SerializeField] private ulong videoMaxBitrateBps = 6000000UL;
        [SerializeField] private uint videoMaxFramerate = 24U;

        [Header("Capture bridge")]
        [SerializeField] private Camera streamingCamera;
        [SerializeField] private MeshRenderer captureRenderer;
        [SerializeField] private float capturePlaneDistance = 1.0f;
        [SerializeField] private Color captureBackgroundColor = Color.black;

        private WebCamTexture _webcamTexture;
        private Material _captureMaterial;
        private RawImage _returnedFrameTarget;
        private Texture _lastObservedReturnedTexture;
        private Vector2Int _effectiveStreamResolution;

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

            yield return new WaitUntil(() =>
                passthroughCameraManager.WebCamTexture != null &&
                passthroughCameraManager.WebCamTexture.isPlaying &&
                passthroughCameraManager.WebCamTexture.didUpdateThisFrame &&
                passthroughCameraManager.WebCamTexture.width > 32 &&
                passthroughCameraManager.WebCamTexture.height > 32);

            _webcamTexture = passthroughCameraManager.WebCamTexture;
            _effectiveStreamResolution = GetEffectiveStreamResolution();
            if (localPreviewRawImage != null)
            {
                localPreviewRawImage.texture = _webcamTexture;
            }

            EnsureCaptureBridge();
            ApplyPassthroughTexture();
            ConfigureWebRtcConnection();
            BindReturnedFrameDisplay();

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

            var receivedTexture = _returnedFrameTarget.texture;
            if (receivedTexture == null || receivedTexture == _lastObservedReturnedTexture)
            {
                return;
            }

            _lastObservedReturnedTexture = receivedTexture;
            questVisionStreamEvents.SetExternalRemoteTrackState("frames-active", "Decart-style remote video active");
            questVisionStreamEvents.NotifyExternalReturnedFrame(receivedTexture);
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

            var sourceAspect = Mathf.Max(0.1f, _webcamTexture.width / (float)_webcamTexture.height);
            var targetAspect = Mathf.Max(0.1f, _effectiveStreamResolution.x / (float)Mathf.Max(1, _effectiveStreamResolution.y));
            var quadWidth = sourceAspect >= targetAspect ? sourceAspect : targetAspect;
            var quadHeight = sourceAspect >= targetAspect ? 1f : targetAspect / sourceAspect;
            captureRenderer.transform.localScale = new Vector3(quadWidth, quadHeight, 1f);

            streamingCamera.clearFlags = CameraClearFlags.SolidColor;
            streamingCamera.backgroundColor = captureBackgroundColor;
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
                _captureMaterial.mainTexture = _webcamTexture;
            }
        }

        private void ConfigureWebRtcConnection()
        {
            VideoStreamTrack.NeedReceivedVideoFlipVertically = flipReceivedVideoVertically;
            webRtcConnection.SetCustomWebSocketUrl(signalingServerUrl);
            webRtcConnection.SetStreamingCamera(streamingCamera);
            webRtcConnection.SetVideoResolution(_effectiveStreamResolution.x, _effectiveStreamResolution.y);
            webRtcConnection.SetEncodingProfile(videoMinBitrateBps, videoMaxBitrateBps, videoMaxFramerate);
            webRtcConnection.SetAutoStartVideoTransmission(true);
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
