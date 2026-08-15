using System;
using System.Collections;
using System.Threading.Tasks;
using NativeWebSocket;
using PassthroughCameraSamples;
using QuestVisionStream.Utils;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace QuestVisionStream
{
    /// <summary>
    /// Optional wired alternative to DecartStylePassthroughStreamer.
    ///
    /// The Quest app connects to ws://127.0.0.1 on the headset. `adb reverse`
    /// carries that full-duplex TCP connection to a Mac server over USB, so this
    /// path intentionally avoids Wi-Fi, ngrok, WebRTC signaling, and ICE.
    /// Disable DecartStylePassthroughStreamer before enabling this component.
    /// </summary>
    public class UsbAdbPassthroughStreamer : MonoBehaviour
    {
        private const int CaptureOnlyLayer = 31;
        private const byte QuestFrameMessage = 1;
        private const byte ReturnFrameMessage = 2;
        private const int HeaderSize = 13;

        [Header("Quest passthrough")]
        [SerializeField] private WebCamTextureManager passthroughCameraManager;
        [SerializeField] private RawImage localPreviewRawImage;
        [SerializeField] private QuestVisionStreamEvents questVisionStreamEvents;

        [Header("USB ADB reverse")]
        [Tooltip("This is Quest-device localhost, not the Mac address. Run adb reverse for the matching port before Build And Run.")]
        [SerializeField] private string deviceWebSocketUrl = "ws://127.0.0.1:8765";
        [SerializeField] private Vector2Int streamResolution = new Vector2Int(640, 360);
        [SerializeField] private bool preservePassthroughAspect = true;
        [Range(1, 100)] [SerializeField] private int jpegQuality = 85;
        [Range(1, 60)] [SerializeField] private int maximumFramesPerSecond = 15;
        [SerializeField] private float passthroughStartupTimeoutSeconds = 15f;

        [Header("Capture bridge")]
        [SerializeField] private Camera streamingCamera;
        [SerializeField] private MeshRenderer captureRenderer;
        [SerializeField] private float capturePlaneDistance = 1f;
        [SerializeField] private Color captureBackgroundColor = Color.black;

        private WebCamTexture _webcamTexture;
        private Material _captureMaterial;
        private RenderTexture _captureTarget;
        private Texture2D _encodeTexture;
        private Texture2D _returnedTexture;
        private WebSocket _socket;
        private Vector2Int _effectiveStreamResolution;
        private bool _readbackInFlight;
        private bool _sendInFlight;
        private float _nextCaptureTime;
        private uint _frameSequence;

        public Vector2Int SourceResolution => _webcamTexture == null
            ? Vector2Int.zero
            : new Vector2Int(_webcamTexture.width, _webcamTexture.height);
        public Vector2Int EffectiveStreamResolution => _effectiveStreamResolution;
        public bool IsCaptureActive => _socket != null && _socket.State == WebSocketState.Open;
        public int MaximumFramesPerSecond => maximumFramesPerSecond;

        private IEnumerator Start()
        {
            if (GetComponent<DecartStylePassthroughStreamer>()?.enabled == true)
            {
                Debug.LogError("UsbAdbPassthroughStreamer: disable DecartStylePassthroughStreamer before enabling USB transport.");
                enabled = false;
                yield break;
            }

            passthroughCameraManager ??= FindFirstObjectByType<WebCamTextureManager>();
            questVisionStreamEvents ??= FindFirstObjectByType<QuestVisionStreamEvents>();
            if (passthroughCameraManager == null || questVisionStreamEvents == null)
            {
                Debug.LogError("UsbAdbPassthroughStreamer: missing WebCamTextureManager or QuestVisionStreamEvents.");
                yield break;
            }
            if (!Uri.TryCreate(deviceWebSocketUrl, UriKind.Absolute, out var endpoint) || endpoint.Scheme != "ws")
            {
                Debug.LogError("UsbAdbPassthroughStreamer: use ws://127.0.0.1:<port> and configure adb reverse for that port.");
                yield break;
            }

            var deadline = Time.realtimeSinceStartup + Mathf.Max(1f, passthroughStartupTimeoutSeconds);
            while (!HasReadyPassthroughFrame())
            {
                if (Time.realtimeSinceStartup >= deadline)
                {
                    Debug.LogError("UsbAdbPassthroughStreamer: passthrough camera did not produce a frame before timeout.");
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

            EnsureCaptureBridge();
            ApplyPassthroughTexture();
            CreateCaptureTarget();
            Connect();
        }

        private void Update()
        {
            _socket?.DispatchMessageQueue();
            if (!IsCaptureActive || _readbackInFlight || _sendInFlight || Time.unscaledTime < _nextCaptureTime)
            {
                return;
            }

            _nextCaptureTime = Time.unscaledTime + 1f / Mathf.Max(1, maximumFramesPerSecond);
            streamingCamera.Render();
            _readbackInFlight = true;
            AsyncGPUReadback.Request(_captureTarget, 0, TextureFormat.RGBA32, HandleReadback);
        }

        private async void Connect()
        {
            _socket = new WebSocket(deviceWebSocketUrl);
            _socket.OnOpen += () =>
            {
                Debug.Log("UsbAdbPassthroughStreamer: USB ADB WebSocket connected.");
                questVisionStreamEvents?.SetExternalRemoteTrackState("usb-connected", "USB ADB transport connected");
            };
            _socket.OnError += error =>
            {
                Debug.LogError($"UsbAdbPassthroughStreamer: socket error: {error}");
                questVisionStreamEvents?.SetExternalRemoteTrackState("usb-error", error);
            };
            _socket.OnClose += code =>
            {
                Debug.LogWarning($"UsbAdbPassthroughStreamer: socket closed: {code}");
                questVisionStreamEvents?.SetExternalRemoteTrackState("usb-closed", "USB ADB transport disconnected");
            };
            _socket.OnMessage += HandleServerMessage;
            try
            {
                await _socket.Connect();
            }
            catch (Exception error)
            {
                Debug.LogError($"UsbAdbPassthroughStreamer: could not connect. Run adb reverse first. {error}");
            }
        }

        private void HandleReadback(AsyncGPUReadbackRequest request)
        {
            _readbackInFlight = false;
            if (request.hasError || !IsCaptureActive)
            {
                if (request.hasError)
                {
                    Debug.LogWarning("UsbAdbPassthroughStreamer: GPU readback failed; dropping frame.");
                }
                return;
            }

            var pixels = request.GetData<byte>();
            _encodeTexture.LoadRawTextureData(pixels);
            _encodeTexture.Apply(false, false);
            var jpeg = _encodeTexture.EncodeToJPG(jpegQuality);
            var sequence = ++_frameSequence;
            var message = BuildFrameMessage(QuestFrameMessage, sequence, CurrentUnixMilliseconds(), jpeg);
            SendFrame(message);
        }

        private async void SendFrame(byte[] message)
        {
            _sendInFlight = true;
            try
            {
                await _socket.Send(message);
            }
            catch (Exception error)
            {
                Debug.LogWarning($"UsbAdbPassthroughStreamer: failed to send USB frame: {error.Message}");
            }
            finally
            {
                _sendInFlight = false;
            }
        }

        private void HandleServerMessage(byte[] message)
        {
            if (message == null || message.Length <= HeaderSize || message[0] != ReturnFrameMessage)
            {
                return;
            }

            var jpegLength = message.Length - HeaderSize;
            var jpeg = new byte[jpegLength];
            Buffer.BlockCopy(message, HeaderSize, jpeg, 0, jpegLength);
            if (_returnedTexture == null)
            {
                _returnedTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            }
            if (!ImageConversion.LoadImage(_returnedTexture, jpeg, false))
            {
                Debug.LogWarning("UsbAdbPassthroughStreamer: failed to decode returned JPEG.");
                return;
            }

            questVisionStreamEvents?.SetExternalRemoteTrackState("frames-active", "USB ADB returned frame active");
            questVisionStreamEvents?.NotifyExternalReturnedFrame(_returnedTexture);
        }

        private void CreateCaptureTarget()
        {
            _captureTarget = new RenderTexture(_effectiveStreamResolution.x, _effectiveStreamResolution.y, 0, RenderTextureFormat.ARGB32)
            {
                name = "UsbAdbPassthroughCapture",
                filterMode = FilterMode.Bilinear,
            };
            _captureTarget.Create();
            _encodeTexture = new Texture2D(_effectiveStreamResolution.x, _effectiveStreamResolution.y, TextureFormat.RGBA32, false);
            streamingCamera.targetTexture = _captureTarget;
        }

        private void EnsureCaptureBridge()
        {
            if (streamingCamera == null)
            {
                var cameraObject = new GameObject("UsbAdbStreamingCamera");
                cameraObject.transform.SetParent(transform, false);
                streamingCamera = cameraObject.AddComponent<Camera>();
            }
            if (captureRenderer == null)
            {
                var plane = GameObject.CreatePrimitive(PrimitiveType.Quad);
                plane.name = "UsbAdbCaptureQuad";
                plane.transform.SetParent(streamingCamera.transform, false);
                plane.transform.localPosition = new Vector3(0f, 0f, capturePlaneDistance);
                captureRenderer = plane.GetComponent<MeshRenderer>();
                Destroy(plane.GetComponent<Collider>());
            }
            SetLayerRecursively(streamingCamera.gameObject, CaptureOnlyLayer);
            if (_captureMaterial == null)
            {
                _captureMaterial = new Material(Shader.Find("Unlit/Texture") ?? Shader.Find("Sprites/Default"));
            }
            captureRenderer.sharedMaterial = _captureMaterial;

            var sourceAspect = Mathf.Max(0.1f, _webcamTexture.width / (float)_webcamTexture.height);
            var targetAspect = Mathf.Max(0.1f, _effectiveStreamResolution.x / (float)_effectiveStreamResolution.y);
            captureRenderer.transform.localScale = sourceAspect >= targetAspect
                ? new Vector3(sourceAspect, 1f, 1f)
                : new Vector3(targetAspect, targetAspect / sourceAspect, 1f);

            streamingCamera.clearFlags = CameraClearFlags.SolidColor;
            streamingCamera.backgroundColor = captureBackgroundColor;
            streamingCamera.orthographic = true;
            streamingCamera.orthographicSize = 0.5f;
            streamingCamera.aspect = targetAspect;
            streamingCamera.nearClipPlane = 0.01f;
            streamingCamera.farClipPlane = 5f;
            streamingCamera.cullingMask = 1 << CaptureOnlyLayer;
            streamingCamera.stereoTargetEye = StereoTargetEyeMask.None;
            HideCaptureLayerFromOtherCameras();
        }

        private void ApplyPassthroughTexture()
        {
            _captureMaterial.mainTexture = _webcamTexture;
        }

        private Vector2Int GetEffectiveStreamResolution()
        {
            var requestedWidth = Mathf.Max(2, streamResolution.x);
            var requestedHeight = Mathf.Max(2, streamResolution.y);
            return preservePassthroughAspect
                ? ResolutionUtils.ComputeStreamResolution(_webcamTexture.width, _webcamTexture.height, requestedWidth, requestedHeight)
                : new Vector2Int(requestedWidth, requestedHeight);
        }

        private bool HasReadyPassthroughFrame()
        {
            var texture = passthroughCameraManager == null ? null : passthroughCameraManager.WebCamTexture;
            return texture != null && texture.isPlaying && texture.didUpdateThisFrame && texture.width > 32 && texture.height > 32;
        }

        private static byte[] BuildFrameMessage(byte type, uint sequence, ulong timestampMilliseconds, byte[] jpeg)
        {
            var message = new byte[HeaderSize + jpeg.Length];
            message[0] = type;
            Buffer.BlockCopy(BitConverter.GetBytes(sequence), 0, message, 1, sizeof(uint));
            Buffer.BlockCopy(BitConverter.GetBytes(timestampMilliseconds), 0, message, 5, sizeof(ulong));
            Buffer.BlockCopy(jpeg, 0, message, HeaderSize, jpeg.Length);
            return message;
        }

        private static ulong CurrentUnixMilliseconds()
        {
            return (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }

        private void HideCaptureLayerFromOtherCameras()
        {
            foreach (var camera in FindObjectsByType<Camera>(FindObjectsSortMode.None))
            {
                if (camera != null && camera != streamingCamera)
                {
                    camera.cullingMask &= ~(1 << CaptureOnlyLayer);
                }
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

        private void OnDestroy()
        {
            if (_socket != null)
            {
                _socket.OnMessage -= HandleServerMessage;
                _ = _socket.Close();
            }
            if (_captureMaterial != null) Destroy(_captureMaterial);
            if (_captureTarget != null) Destroy(_captureTarget);
            if (_encodeTexture != null) Destroy(_encodeTexture);
            if (_returnedTexture != null) Destroy(_returnedTexture);
        }
    }
}
