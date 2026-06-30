using System;
using System.Collections.Generic;
using System.IO;
using PassthroughCameraSamples;
using PassthroughCameraSamples.MultiObjectDetection;
using UnityEngine;
using UnityEngine.UI;

namespace QuestVisionStream
{
    public class ReturnedFrameCalibrationManager : MonoBehaviour
    {
        [Serializable]
        private struct SamplePoint
        {
            public string label;
            public Vector2 normalizedViewportPoint;
            public Color color;
        }

        [Serializable]
        private struct SerializableVector2
        {
            public float x;
            public float y;

            public static SerializableVector2 From(Vector2 value)
            {
                return new SerializableVector2 { x = value.x, y = value.y };
            }
        }

        [Serializable]
        private struct SerializableVector3
        {
            public float x;
            public float y;
            public float z;

            public static SerializableVector3 From(Vector3 value)
            {
                return new SerializableVector3 { x = value.x, y = value.y, z = value.z };
            }
        }

        [Serializable]
        private struct SerializableQuaternion
        {
            public float x;
            public float y;
            public float z;
            public float w;

            public static SerializableQuaternion From(Quaternion value)
            {
                return new SerializableQuaternion { x = value.x, y = value.y, z = value.z, w = value.w };
            }
        }

        [Serializable]
        private class CalibrationPointMeasurement
        {
            public string label;
            public SerializableVector2 normalizedViewportPoint;
            public int cameraPixelX;
            public int cameraPixelY;
            public string placementMode;
            public bool hitSurface;
            public SerializableVector3 rayOrigin;
            public SerializableVector3 rayDirection;
            public SerializableVector3 worldPosition;
        }

        [Serializable]
        private class CalibrationSnapshot
        {
            public string snapshotId;
            public string createdUtc;
            public bool frozen;
            public string displayMode;
            public string processor;
            public string processorKind;
            public int returnedWidth;
            public int returnedHeight;
            public int sourceWidth;
            public int sourceHeight;
            public float processingMs;
            public float frameAgeMs;
            public float receiveFps;
            public SerializableVector3 headPosition;
            public SerializableQuaternion headRotation;
            public SerializableVector3 cameraPosition;
            public SerializableQuaternion cameraRotation;
            public List<CalibrationPointMeasurement> samplePoints;
        }

        [Header("Dependencies")]
        [SerializeField] private QuestVisionStreamEvents questVisionStreamEvents;
        [SerializeField] private WebCamTextureManager webCamTextureManager;
        [SerializeField] private EnvironmentRayCastSampleManager environmentRaycast;

        [Header("Calibration")]
        [SerializeField] private bool autoCreateOverlay = true;
        [SerializeField] private bool showOverlayLabels = false;
        [SerializeField] private bool showWorldMarkers = false;
        [SerializeField] private bool invertYAxisForCameraRay = true;
        [SerializeField] private float fallbackDepthMeters = 2.0f;
        [SerializeField] private float worldMarkerScale = 0.03f;
        [SerializeField] private bool liveUpdateWhenNotFrozen = true;
        [SerializeField] private SamplePoint[] samplePoints =
        {
            new SamplePoint { label = "TL", color = new Color(1f, 0.35f, 0.35f, 1f), normalizedViewportPoint = new Vector2(0.2f, 0.8f) },
            new SamplePoint { label = "TC", color = new Color(1f, 0.8f, 0.2f, 1f), normalizedViewportPoint = new Vector2(0.5f, 0.8f) },
            new SamplePoint { label = "TR", color = new Color(0.35f, 1f, 0.35f, 1f), normalizedViewportPoint = new Vector2(0.8f, 0.8f) },
            new SamplePoint { label = "C", color = new Color(0.3f, 0.9f, 1f, 1f), normalizedViewportPoint = new Vector2(0.5f, 0.5f) },
            new SamplePoint { label = "BL", color = new Color(0.8f, 0.5f, 1f, 1f), normalizedViewportPoint = new Vector2(0.2f, 0.2f) },
            new SamplePoint { label = "BR", color = new Color(1f, 0.45f, 0.75f, 1f), normalizedViewportPoint = new Vector2(0.8f, 0.2f) }
        };

        private readonly List<GameObject> _worldMarkers = new();
        private readonly List<Text> _overlayLabels = new();
        private readonly List<CalibrationPointMeasurement> _currentMeasurements = new();
        private RectTransform _overlayRoot;
        private Text _statusText;
        private bool _isFrozen;
        private string _sessionLogPath;

        private void Awake()
        {
            if (questVisionStreamEvents == null)
            {
                questVisionStreamEvents = FindFirstObjectByType<QuestVisionStreamEvents>();
            }

            if (webCamTextureManager == null)
            {
                webCamTextureManager = FindFirstObjectByType<WebCamTextureManager>();
            }

            if (environmentRaycast == null)
            {
                environmentRaycast = FindFirstObjectByType<EnvironmentRayCastSampleManager>();
            }

            EnsureLogPath();
        }

        private void Update()
        {
            HandleControls();
            EnsureOverlay();
            EnsureWorldMarkers();

            if (!_isFrozen && liveUpdateWhenNotFrozen)
            {
                RefreshMeasurements();
            }

            UpdateOverlay();
        }

        private void HandleControls()
        {
            if (OVRInput.GetDown(OVRInput.Button.One) || IsKeyPressed(KeyCode.F))
            {
                _isFrozen = !_isFrozen;
                if (_isFrozen)
                {
                    RefreshMeasurements();
                    AppendSnapshotToLog();
                }
            }

            if (OVRInput.GetDown(OVRInput.Button.Two) || IsKeyPressed(KeyCode.L))
            {
                RefreshMeasurements();
                AppendSnapshotToLog();
            }
        }

        private static bool IsKeyPressed(KeyCode keyCode)
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(keyCode);
#else
            return false;
#endif
        }

        private void EnsureOverlay()
        {
            if (!autoCreateOverlay || questVisionStreamEvents == null)
            {
                return;
            }

            var target = questVisionStreamEvents.ReturnedFrameRawImage;
            if (target == null)
            {
                return;
            }

            if (_overlayRoot != null && _overlayRoot.parent == target.transform)
            {
                _overlayRoot.gameObject.SetActive(showOverlayLabels);
                return;
            }

            _overlayLabels.Clear();
            _statusText = null;

            var overlayObject = new GameObject("ReturnedFrameCalibrationOverlay");
            _overlayRoot = overlayObject.AddComponent<RectTransform>();
            _overlayRoot.SetParent(target.transform, false);
            _overlayRoot.anchorMin = Vector2.zero;
            _overlayRoot.anchorMax = Vector2.one;
            _overlayRoot.offsetMin = Vector2.zero;
            _overlayRoot.offsetMax = Vector2.zero;
            _overlayRoot.gameObject.SetActive(showOverlayLabels);

            for (var i = 0; i < samplePoints.Length; i++)
            {
                var labelObject = new GameObject($"CalibrationLabel_{samplePoints[i].label}");
                labelObject.transform.SetParent(_overlayRoot, false);
                var text = labelObject.AddComponent<Text>();
                text.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
                text.fontSize = 30;
                text.alignment = TextAnchor.MiddleCenter;
                text.horizontalOverflow = HorizontalWrapMode.Overflow;
                text.verticalOverflow = VerticalWrapMode.Overflow;
                text.color = samplePoints[i].color;
                text.text = samplePoints[i].label;
                _overlayLabels.Add(text);
            }

            var statusObject = new GameObject("CalibrationStatus");
            statusObject.transform.SetParent(_overlayRoot, false);
            _statusText = statusObject.AddComponent<Text>();
            _statusText.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            _statusText.fontSize = 26;
            _statusText.alignment = TextAnchor.UpperLeft;
            _statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _statusText.verticalOverflow = VerticalWrapMode.Overflow;
            _statusText.color = new Color(1f, 1f, 1f, 0.95f);

            var statusRect = _statusText.rectTransform;
            statusRect.anchorMin = new Vector2(0f, 1f);
            statusRect.anchorMax = new Vector2(1f, 1f);
            statusRect.pivot = new Vector2(0f, 1f);
            statusRect.anchoredPosition = new Vector2(20f, -20f);
            statusRect.sizeDelta = new Vector2(-40f, 160f);
        }

        private void EnsureWorldMarkers()
        {
            while (_worldMarkers.Count < samplePoints.Length)
            {
                var markerObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                markerObject.name = $"CalibrationMarker_{_worldMarkers.Count}";
                markerObject.transform.localScale = Vector3.one * worldMarkerScale;

                var colliderComponent = markerObject.GetComponent<Collider>();
                if (colliderComponent != null)
                {
                    Destroy(colliderComponent);
                }

                var rendererComponent = markerObject.GetComponent<Renderer>();
                if (rendererComponent != null)
                {
                    var shader = Shader.Find("Standard");
                    if (shader != null)
                    {
                        var material = new Material(shader);
                        material.color = samplePoints[_worldMarkers.Count].color;
                        rendererComponent.material = material;
                    }
                    else if (rendererComponent.material != null)
                    {
                        rendererComponent.material.color = samplePoints[_worldMarkers.Count].color;
                    }
                }

                var textObject = new GameObject("Label");
                textObject.transform.SetParent(markerObject.transform, false);
                textObject.transform.localPosition = new Vector3(0f, worldMarkerScale * 1.5f, 0f);
                var textMesh = textObject.AddComponent<TextMesh>();
                textMesh.text = samplePoints[_worldMarkers.Count].label;
                textMesh.characterSize = worldMarkerScale * 0.4f;
                textMesh.anchor = TextAnchor.MiddleCenter;
                textMesh.alignment = TextAlignment.Center;
                textMesh.color = samplePoints[_worldMarkers.Count].color;

                _worldMarkers.Add(markerObject);
            }

            for (var i = 0; i < _worldMarkers.Count; i++)
            {
                if (_worldMarkers[i] != null)
                {
                    _worldMarkers[i].SetActive(showWorldMarkers);
                }
            }
        }

        private void RefreshMeasurements()
        {
            _currentMeasurements.Clear();

            if (webCamTextureManager == null)
            {
                return;
            }

            var eye = webCamTextureManager.Eye;
            var cameraResolution = PassthroughCameraUtils.GetCameraIntrinsics(eye).Resolution;

            for (var i = 0; i < samplePoints.Length; i++)
            {
                var sample = samplePoints[i];
                var normalized = sample.normalizedViewportPoint;
                var pixelX = Mathf.RoundToInt(Mathf.Clamp01(normalized.x) * cameraResolution.x);
                var rayY = invertYAxisForCameraRay ? 1f - Mathf.Clamp01(normalized.y) : Mathf.Clamp01(normalized.y);
                var pixelY = Mathf.RoundToInt(rayY * cameraResolution.y);

                var ray = PassthroughCameraUtils.ScreenPointToRayInWorld(eye, new Vector2Int(pixelX, pixelY));
                var measurement = new CalibrationPointMeasurement
                {
                    label = sample.label,
                    normalizedViewportPoint = SerializableVector2.From(normalized),
                    cameraPixelX = pixelX,
                    cameraPixelY = pixelY,
                    rayOrigin = SerializableVector3.From(ray.origin),
                    rayDirection = SerializableVector3.From(ray.direction)
                };

                var placed = TryPlaceWorldMarker(ray, out var worldPosition, out var placementMode, out var hitSurface);
                if (!placed)
                {
                    worldPosition = ray.origin + ray.direction.normalized * fallbackDepthMeters;
                    placementMode = "fallback";
                    hitSurface = false;
                }

                measurement.placementMode = placementMode;
                measurement.hitSurface = hitSurface;
                measurement.worldPosition = SerializableVector3.From(worldPosition);
                _currentMeasurements.Add(measurement);

                if (i < _worldMarkers.Count && _worldMarkers[i] != null)
                {
                    _worldMarkers[i].transform.position = worldPosition;
                    _worldMarkers[i].transform.localScale = Vector3.one * worldMarkerScale;
                    _worldMarkers[i].SetActive(showWorldMarkers);
                }
            }
        }

        private bool TryPlaceWorldMarker(Ray ray, out Vector3 worldPosition, out string placementMode, out bool hitSurface)
        {
            if (environmentRaycast != null && environmentRaycast.HasScenePermission())
            {
                var placed = environmentRaycast.PlaceGameObjectByScreenPos(ray);
                if (placed.HasValue)
                {
                    worldPosition = placed.Value;
                    placementMode = "environment_raycast";
                    hitSurface = true;
                    return true;
                }
            }

            worldPosition = default;
            placementMode = "fallback";
            hitSurface = false;
            return false;
        }

        private void UpdateOverlay()
        {
            if (_overlayRoot == null)
            {
                return;
            }

            for (var i = 0; i < _overlayLabels.Count && i < samplePoints.Length; i++)
            {
                var label = _overlayLabels[i];
                var sample = samplePoints[i];
                var rect = label.rectTransform;
                rect.anchorMin = sample.normalizedViewportPoint;
                rect.anchorMax = sample.normalizedViewportPoint;
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = new Vector2(80f, 36f);
                rect.anchoredPosition = Vector2.zero;
                label.text = $"+ {sample.label}";
                label.color = sample.color;
            }

            if (_statusText == null)
            {
                return;
            }

            var displayMode = questVisionStreamEvents != null ? questVisionStreamEvents.CurrentDisplayMode.ToString() : "unknown";
            var frameInfoText = "No returned frame info yet";
            if (questVisionStreamEvents != null && questVisionStreamEvents.TryGetReturnedFrameInfo(out var info))
            {
                frameInfoText =
                    $"Mode: {displayMode} | Processor: {info.Processor} ({info.ProcessorKind})\n" +
                    $"Returned: {info.Width}x{info.Height} | Source: {info.SourceWidth}x{info.SourceHeight}\n" +
                    $"Processing: {info.ProcessingMs:F1} ms | Age: {info.FrameAgeMs:F0} ms | FPS: {info.ReceiveFps:F1}";
            }

            _statusText.text =
                "Calibration overlay\n" +
                $"{frameInfoText}\n" +
                $"Frozen: {_isFrozen}\n" +
                "Controls: A/F freeze+log, B/L log snapshot";
        }

        private void EnsureLogPath()
        {
            var logDirectory = Path.Combine(Application.persistentDataPath, "CalibrationLogs");
            Directory.CreateDirectory(logDirectory);
            var sessionName = $"returned-frame-alignment-{DateTime.UtcNow:yyyyMMdd-HHmmss}.jsonl";
            _sessionLogPath = Path.Combine(logDirectory, sessionName);
        }

        private void AppendSnapshotToLog()
        {
            if (webCamTextureManager == null)
            {
                return;
            }

            var headTransform = Camera.main != null ? Camera.main.transform : transform;
            var cameraPose = PassthroughCameraUtils.GetCameraPoseInWorld(webCamTextureManager.Eye);
            var snapshot = new CalibrationSnapshot
            {
                snapshotId = Guid.NewGuid().ToString("N"),
                createdUtc = DateTime.UtcNow.ToString("o"),
                frozen = _isFrozen,
                displayMode = questVisionStreamEvents != null ? questVisionStreamEvents.CurrentDisplayMode.ToString() : "unknown",
                headPosition = SerializableVector3.From(headTransform.position),
                headRotation = SerializableQuaternion.From(headTransform.rotation),
                cameraPosition = SerializableVector3.From(cameraPose.position),
                cameraRotation = SerializableQuaternion.From(cameraPose.rotation),
                samplePoints = new List<CalibrationPointMeasurement>(_currentMeasurements)
            };

            if (questVisionStreamEvents != null && questVisionStreamEvents.TryGetReturnedFrameInfo(out var info))
            {
                snapshot.processor = info.Processor;
                snapshot.processorKind = info.ProcessorKind;
                snapshot.returnedWidth = info.Width;
                snapshot.returnedHeight = info.Height;
                snapshot.sourceWidth = info.SourceWidth;
                snapshot.sourceHeight = info.SourceHeight;
                snapshot.processingMs = info.ProcessingMs;
                snapshot.frameAgeMs = info.FrameAgeMs;
                snapshot.receiveFps = info.ReceiveFps;
            }

            File.AppendAllText(_sessionLogPath, JsonUtility.ToJson(snapshot) + Environment.NewLine);
            Debug.Log($"ReturnedFrameCalibrationManager: wrote snapshot to {_sessionLogPath}");
        }

        private void OnDestroy()
        {
            for (var i = 0; i < _worldMarkers.Count; i++)
            {
                if (_worldMarkers[i] != null)
                {
                    Destroy(_worldMarkers[i]);
                }
            }
        }
    }
}
