using System;
using System.Collections;
using PassthroughCameraSamples;
using QuestVisionStream.Utils;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace QuestVisionStream
{
    public class PCAVideoStreamer : MonoBehaviour
    {
        [Header("WebRTC Config")]
        [Tooltip("Must use a secure WebSocket URL (wss://...) for Quest/Android WebRTC signaling.")]
        [SerializeField] private string signalingServerUrl = "wss://your-signaling-server.example.com";
        [SerializeField] private string[] iceServers = {
            "stun:stun.l.google.com:19302",
            "stun:stun1.l.google.com:19302"
        };
        [SerializeField] private bool enableTurnServer = false;
        [Tooltip("Optional TURN server URL, e.g., turn:openrelay.metered.ca:443?transport=tcp")] 
        [SerializeField] private string turnServerUrl = "turn:openrelay.metered.ca:443?transport=tcp";
        [Tooltip("TURN username (if required)")]
        [SerializeField] private string turnUsername = "openrelayproject";
        [Tooltip("TURN credential (if required)")]
        [SerializeField] private string turnCredential = "openrelayproject";
        [SerializeField] private QuestVisionStreamEvents eventsProxy;
        
        [Header("Passthrough Camera")]
        [SerializeField] private WebCamTextureManager passthroughCameraManager;
        [SerializeField] private RawImage previewRawImage;

        [Header("Advanced Options")]
        [SerializeField] private bool useGPUCompute = true;
        [SerializeField] private bool usePixelDataMethod = true;
        [Range(1,30)][SerializeField] private int targetFps = 30;
        [Range(1,4)][SerializeField] private int sendEveryNFrame = 1;
        [Header("Quality Benchmark")]
        [SerializeField] private bool lockBenchmarkResolution = true;
        [SerializeField] private int benchmarkMaxWidth = 960;
        [SerializeField] private int benchmarkMaxHeight = 540;
        [SerializeField] private bool forceExactBenchmarkResolution = true;
        [SerializeField] private float resolutionRecheckDelaySeconds = 4f;
        [SerializeField] private ComputeShader rgbToYuvShader;
        [SerializeField] private bool showDebugOverlay = true;

        public static Vector2Int CurrentSourceResolution { get; private set; }
        public static Vector2Int CurrentStreamResolution { get; private set; }
        public static int CurrentSendEveryNFrame { get; private set; }
        public static int CurrentTargetFps { get; private set; }
        public static bool BenchmarkResolutionChangedAfterStart { get; private set; }

        private WebCamTexture _webcamTexture;
        private RenderTexture _blitTexture;
        private Texture2D _readbackTexture;
        private byte[] _pixelData;
        private bool _isStreaming = false;
        private int _frameCount = 0;
        private bool _readbackInFlight = false;
    
        // GPU Compute Shader variables
        private RenderTexture _yTexture, _uTexture, _vTexture;
        private ComputeBuffer _yuvDataBuffer;
        private int _computeKernel;
        private FrameSender _frameSender;
        private string _statusMessage = "Booting";
        private float _startTime;

        private IEnumerator Start()
        {
            _startTime = Time.realtimeSinceStartup;
            SetStatus("Start: waiting for passthrough camera");
            yield return new WaitUntil(IsPassthroughReady);
            yield return new WaitUntil(HasValidCameraFrame);
            SetStatus("Passthrough camera ready");
            var res = InitializeSourceAndPreview();
            SetupCapture(res.x, res.y);
            ConfigureSignalingAndTargets(res.x, res.y);
        }

        private bool IsPassthroughReady()
        {
            return passthroughCameraManager != null &&
                   passthroughCameraManager.WebCamTexture != null &&
                   passthroughCameraManager.WebCamTexture.isPlaying;
        }

        private bool HasValidCameraFrame()
        {
            if (_webcamTexture == null)
            {
                _webcamTexture = passthroughCameraManager != null ? passthroughCameraManager.WebCamTexture : null;
            }

            return _webcamTexture != null &&
                   _webcamTexture.didUpdateThisFrame &&
                   _webcamTexture.width > 32 &&
                   _webcamTexture.height > 32;
        }

        private Vector2Int InitializeSourceAndPreview()
        {
            SetStatus("Initializing passthrough source");
            _webcamTexture = passthroughCameraManager.WebCamTexture;
            if (previewRawImage != null) previewRawImage.texture = _webcamTexture;
            CurrentSourceResolution = new Vector2Int(_webcamTexture.width, _webcamTexture.height);
            Vector2Int res;
            if (lockBenchmarkResolution && forceExactBenchmarkResolution)
            {
                res = new Vector2Int(Mathf.Max(2, benchmarkMaxWidth), Mathf.Max(2, benchmarkMaxHeight));
            }
            else
            {
                var maxWidth = lockBenchmarkResolution ? benchmarkMaxWidth : 0;
                var maxHeight = lockBenchmarkResolution ? benchmarkMaxHeight : 0;
                res = ResolutionUtils.ComputeStreamResolution(_webcamTexture.width, _webcamTexture.height, maxWidth, maxHeight);
            }
            CurrentStreamResolution = res;
            CurrentSendEveryNFrame = sendEveryNFrame;
            CurrentTargetFps = targetFps;
            BenchmarkResolutionChangedAfterStart = false;
            
            Debug.Log($"[QualityBenchmark] Source={_webcamTexture.width}x{_webcamTexture.height} Stream={res.x}x{res.y} Locked={lockBenchmarkResolution} Exact={forceExactBenchmarkResolution} Max={benchmarkMaxWidth}x{benchmarkMaxHeight} sendEveryNFrame={sendEveryNFrame} targetFps={targetFps}");
            
            _blitTexture = new RenderTexture(res.x, res.y, 0, RenderTextureFormat.ARGB32);
            _blitTexture.Create();
            StartCoroutine(LogResolutionStability());
            return res;
        }

        private void SetupCapture(int streamWidth, int streamHeight)
        {
            SetStatus($"Preparing capture path ({streamWidth}x{streamHeight})");
            if (!usePixelDataMethod) return;
            if (useGPUCompute && rgbToYuvShader != null)
            {
                SetupGPUComputeShader(streamWidth, streamHeight);
                _frameSender = new FrameSender(rgbToYuvShader);
                _frameSender.SetupYuvTargets(_yTexture, _uTexture, _vTexture);
                Debug.Log("PCAVideoStreamer: using GPU YUV path");
            }
            else
            {
                _readbackTexture = new Texture2D(streamWidth, streamHeight, TextureFormat.RGB24, false);
                _pixelData = new byte[streamWidth * streamHeight * 3];
                Debug.Log("PCAVideoStreamer: using CPU readback path");
            }
        }

        private void ConfigureSignalingAndTargets(int streamWidth, int streamHeight)
        {
            SetStatus($"Configuring signaling: {signalingServerUrl}");
            if (!signalingServerUrl.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogWarning($"QuestVisionStream signaling URL should use wss://. Current value: {signalingServerUrl}");
            }

            QuestVisionStreamBridge.SetIceServers(iceServers);
            if (enableTurnServer && !string.IsNullOrEmpty(turnServerUrl))
            {
                SetStatus("Adding TURN server");
                QuestVisionStreamBridge.AddTurnServer(turnServerUrl, turnUsername, turnCredential);
            }
            else
            {
                Debug.Log("PCAVideoStreamer: TURN disabled");
            }

            SetStatus("Pushing FPS and resolution into Android plugin");
            QuestVisionStreamBridge.SetTargetFps(targetFps);
            QuestVisionStreamBridge.SetDesiredResolution(streamWidth, streamHeight);

            SetStatus("Connecting to signaling server");
            QuestVisionStreamBridge.ConnectToSignalingServer(signalingServerUrl);

            if (eventsProxy == null) eventsProxy = FindFirstObjectByType<QuestVisionStreamEvents>();
            if (eventsProxy != null)
            {
                SetStatus($"Unity message target: {eventsProxy.gameObject.name}.OnServerMessage");
                QuestVisionStreamBridge.SetUnityMessageTarget(eventsProxy.gameObject.name, "OnServerMessage");
            }
            else
            {
                Debug.LogWarning("No events proxy or receiver in scene; detections will be dropped.");
                SetStatus("No events proxy found");
            }

            if (usePixelDataMethod)
            {
                SetStatus("Configuring pixel-data texture path");
                QuestVisionStreamBridge.SetExternalTexture(IntPtr.Zero, streamWidth, streamHeight);
            }
            else
            {
                var texPtr = _blitTexture.GetNativeTexturePtr();
                SetStatus("Configuring external texture path");
                QuestVisionStreamBridge.SetExternalTexture(texPtr, _blitTexture.width, _blitTexture.height);
            }

            SetStatus("Creating WebRTC offer");
            QuestVisionStreamBridge.CreateOffer();
            _isStreaming = true;
            SetStatus("Streaming active in Unity; waiting for peer connection");
            eventsProxy?.OnVideoStarted("");
        }

        private void Update()
        {
            if (!_webcamTexture || !_webcamTexture.isPlaying || !_isStreaming) return;
            Graphics.Blit(_webcamTexture, _blitTexture);
            
            if (usePixelDataMethod)
            {
                var divisor = Mathf.Clamp(sendEveryNFrame, 1, 4);
                if (_frameCount % divisor == 0 && !_readbackInFlight)
                {
                    if (useGPUCompute && rgbToYuvShader)
                    {
                        ProcessFrameGPU();
                    }
                    else
                    {
                        StartCoroutine(ReadPixelsAndSend());
                    }
                }
            }
            
            _frameCount++;
            if (_frameCount % 30 == 0)
            {
                Debug.Log($"Frame {_frameCount} [{(usePixelDataMethod ? "pixel" : "texture")}] ");
                SetStatus($"Streaming frames: {_frameCount} | Last event: {QuestVisionStreamEvents.LastEventMessage}");
            }
        }

        private IEnumerator ReadPixelsAndSend()
        {
            _readbackInFlight = true;
            // AsyncGPUReadback for better performance (Unity 2018.2+)
            var request = AsyncGPUReadback.Request(_blitTexture, 0, TextureFormat.RGB24);
            yield return new WaitUntil(() => request.done);

            if (request.hasError)
            {
                Debug.LogError("GPU readback failed");
                SetStatus("GPU readback failed");
                _readbackInFlight = false;
                yield break;
            }

            var data = request.GetData<byte>();
            if (data.Length <= 0)
            {
                _readbackInFlight = false;
                yield break;
            }
            
            QuestVisionStreamBridge.UpdateFrameData(data.ToArray(), _blitTexture.width, _blitTexture.height);
            if (_frameCount % 60 == 0)
            {
                Debug.Log($"Sent frame: {data.Length} bytes ({_blitTexture.width}x{_blitTexture.height})");
                SetStatus($"Sent RGB frames | Last event: {QuestVisionStreamEvents.LastEventMessage}");
            }
            _readbackInFlight = false;
        }

        private IEnumerator LogResolutionStability()
        {
            yield return null;
            LogCurrentResolution("startup");
            if (resolutionRecheckDelaySeconds > 0f)
            {
                yield return new WaitForSecondsRealtime(resolutionRecheckDelaySeconds);
                LogCurrentResolution("recheck");
            }
        }

        private void LogCurrentResolution(string phase)
        {
            if (_webcamTexture == null || _blitTexture == null)
            {
                return;
            }

            var webcamWidth = _webcamTexture.width;
            var webcamHeight = _webcamTexture.height;
            var blitWidth = _blitTexture.width;
            var blitHeight = _blitTexture.height;
            if (CurrentStreamResolution.x > 0 && CurrentStreamResolution.y > 0 &&
                (CurrentStreamResolution.x != blitWidth || CurrentStreamResolution.y != blitHeight))
            {
                BenchmarkResolutionChangedAfterStart = true;
                Debug.LogError($"[QualityBenchmark] stream-resolution-drift expected={CurrentStreamResolution.x}x{CurrentStreamResolution.y} actual={blitWidth}x{blitHeight}");
            }
            CurrentSourceResolution = new Vector2Int(webcamWidth, webcamHeight);
            CurrentStreamResolution = new Vector2Int(blitWidth, blitHeight);
            Debug.Log($"[QualityBenchmark] phase={phase} webcam={webcamWidth}x{webcamHeight} stream={blitWidth}x{blitHeight} sendEveryNFrame={sendEveryNFrame} targetFps={targetFps}");
        }

        private void SetupGPUComputeShader(int width, int height)
        {
            if (rgbToYuvShader == null) return;
        
            _computeKernel = rgbToYuvShader.FindKernel("CSMain");
        
            _yTexture = new RenderTexture(width, height, 0, RenderTextureFormat.R8);
            _uTexture = new RenderTexture(width / 2, height / 2, 0, RenderTextureFormat.R8);
            _vTexture = new RenderTexture(width / 2, height / 2, 0, RenderTextureFormat.R8);
        
            _yTexture.enableRandomWrite = true;
            _uTexture.enableRandomWrite = true;
            _vTexture.enableRandomWrite = true;
        
            _yTexture.Create();
            _uTexture.Create();
            _vTexture.Create();
        }
    
        private void ProcessFrameGPU()
        {
            if (!rgbToYuvShader || !_yTexture) return;
            _readbackInFlight = true;
            _frameSender.DispatchYuv(_blitTexture, _yTexture, _uTexture, _vTexture);
            StartCoroutine(_frameSender.ReadYuvAndSend(
                _yTexture,
                _uTexture,
                _vTexture,
                QuestVisionStreamBridge.UpdateFrameDataYuv,
                _frameCount,
                () => _readbackInFlight = false));
            if (_frameCount > 0 && _frameCount % 60 == 0)
            {
                SetStatus($"Sent YUV frames | Last event: {QuestVisionStreamEvents.LastEventMessage}");
            }
        }

        private void SetStatus(string message)
        {
            _statusMessage = message;
            Debug.Log($"PCAVideoStreamer status: {message}");
        }

        private void OnGUI()
        {
            if (!showDebugOverlay) return;

            var style = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.UpperLeft,
                fontSize = 28,
                wordWrap = true
            };
            style.normal.textColor = Color.white;

            var elapsed = Time.realtimeSinceStartup - _startTime;
            var text =
                "QuestVisionStream Debug\n" +
                $"Status: {_statusMessage}\n" +
                $"Last event: {QuestVisionStreamEvents.LastEventMessage}\n" +
                $"URL: {signalingServerUrl}\n" +
                $"Frames: {_frameCount}\n" +
                $"Elapsed: {elapsed:F1}s";

            GUI.Box(new Rect(20, 20, 1100, 220), text, style);
        }
    
        private void OnDestroy()
        {
            _isStreaming = false;
        
            if (_readbackTexture != null)
            {
                Destroy(_readbackTexture);
            }
        
            if (_yTexture != null) _yTexture.Release();
            if (_uTexture != null) _uTexture.Release();
            if (_vTexture != null) _vTexture.Release();
            _yuvDataBuffer?.Release();
        }
    }
}
