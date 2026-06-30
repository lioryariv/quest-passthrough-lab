using PassthroughCameraSamples;
using PassthroughCameraSamples.MultiObjectDetection;
using UnityEngine;
using UnityEngine.UI;

namespace QuestVisionStream
{
    public class WorldAwareReturnedFrameRenderer : MonoBehaviour
    {
        private enum ProjectionStyle
        {
            Adaptive,
            FullViewShell,
            EnvironmentOnly
        }

        [Header("Dependencies")]
        [SerializeField] private QuestVisionStreamEvents questVisionStreamEvents;
        [SerializeField] private WebCamTextureManager webCamTextureManager;
        [SerializeField] private EnvironmentRayCastSampleManager environmentRaycast;

        [Header("Surface")]
        [SerializeField] private bool autoCreateSurface = true;
        [SerializeField] private ProjectionStyle projectionStyle = ProjectionStyle.FullViewShell;
        [SerializeField] private int gridColumns = 20;
        [SerializeField] private int gridRows = 14;
        [SerializeField] private float fallbackDepthMeters = 2.0f;
        [SerializeField] private float fullViewShellRadiusMeters = 0.85f;
        [SerializeField] private float fullViewFovScale = 1.35f;
        [SerializeField] private bool useEnvironmentRaycast = true;
        [SerializeField] private bool invertYAxisForCameraRay = true;
        [SerializeField] private int rebuildEveryNFrames = 3;
        [Range(0.05f, 1f)][SerializeField] private float opacity = 0.95f;
        [SerializeField] private float shellDepthOffsetMeters = 0.15f;
        [Range(0f, 1f)][SerializeField] private float fullViewDepthWarpBlend = 0.65f;
        [SerializeField] private float maxFullViewDepthMeters = 3.5f;
        [SerializeField] private bool showStatusOverlay = true;
        [SerializeField] private int depthSampleColumns = 3;
        [SerializeField] private int depthSampleRows = 3;
        [SerializeField] private int minEnvironmentHits = 3;
        [SerializeField] private bool followHeadPose = true;
        [SerializeField] private bool usePerVertexEnvironmentRaycast = true;
        [SerializeField] private bool enableDepthWarpOnFullViewShell = true;
        [SerializeField] private bool hideNativePassthroughInReplacementMode = true;

        public string LastProjectionMode { get; private set; } = "not-ready";

        private GameObject _surfaceObject;
        private Mesh _surfaceMesh;
        private MeshFilter _meshFilter;
        private MeshRenderer _meshRenderer;
        private Material _surfaceMaterial;
        private Vector3[] _vertices;
        private Vector2[] _uvs;
        private int[] _triangles;
        private int _frameCounter;
        private float[] _sampleDepths;
        private int _lastEnvironmentHitCount;
        private Canvas _statusCanvas;
        private Text _statusText;
        private Camera _mainCamera;
        private OVRPassthroughLayer _passthroughLayer;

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

            _mainCamera = Camera.main;
            _passthroughLayer = FindFirstObjectByType<OVRPassthroughLayer>();
        }

        private void Update()
        {
            if (questVisionStreamEvents == null || webCamTextureManager == null)
            {
                return;
            }

            var shouldRender = questVisionStreamEvents.CurrentDisplayMode == QuestVisionStreamEvents.DisplayMode.WorldAwareReturnedFrames &&
                               questVisionStreamEvents.ReturnedFrameTexture != null;
            EnsureSurface();

            if (_surfaceObject != null)
            {
                _surfaceObject.SetActive(shouldRender);
            }

            UpdatePassthroughVisibility(shouldRender);

            if (!shouldRender || _surfaceMaterial == null)
            {
                UpdateStatusOverlay(shouldRender);
                return;
            }

            _surfaceMaterial.mainTexture = questVisionStreamEvents.ReturnedFrameTexture;
            _surfaceMaterial.color = new Color(1f, 1f, 1f, opacity);

            _frameCounter++;
            if (_frameCounter % Mathf.Max(1, rebuildEveryNFrames) == 0)
            {
                RebuildSurfaceMesh();
            }

            UpdateStatusOverlay(true);
        }

        private void EnsureSurface()
        {
            if (!autoCreateSurface || _surfaceObject != null)
            {
                return;
            }

            _surfaceObject = new GameObject("WorldAwareReturnedFrameSurface");
            _surfaceObject.transform.SetParent(null, false);

            _meshFilter = _surfaceObject.AddComponent<MeshFilter>();
            _meshRenderer = _surfaceObject.AddComponent<MeshRenderer>();

            _surfaceMesh = new Mesh
            {
                name = "WorldAwareReturnedFrameMesh"
            };
            _surfaceMesh.MarkDynamic();
            _meshFilter.sharedMesh = _surfaceMesh;

            var shader = Shader.Find("Unlit/Transparent");
            if (shader == null)
            {
                shader = Shader.Find("Unlit/Texture");
            }
            if (shader == null)
            {
                shader = Shader.Find("Sprites/Default");
            }

            _surfaceMaterial = shader != null ? new Material(shader) : null;
            if (_surfaceMaterial != null)
            {
                _surfaceMaterial.color = new Color(1f, 1f, 1f, opacity);
                _surfaceMaterial.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                _meshRenderer.sharedMaterial = _surfaceMaterial;
            }

            BuildMeshTopology();
            EnsureStatusOverlay();
        }

        private void EnsureStatusOverlay()
        {
            if (!showStatusOverlay || _statusCanvas != null)
            {
                return;
            }

            var camera = Camera.main;
            if (camera == null)
            {
                return;
            }

            var canvasObject = new GameObject("WorldAwareReturnedFrameStatus");
            _statusCanvas = canvasObject.AddComponent<Canvas>();
            _statusCanvas.renderMode = RenderMode.WorldSpace;
            canvasObject.AddComponent<CanvasScaler>();
            canvasObject.AddComponent<GraphicRaycaster>();
            canvasObject.transform.SetParent(camera.transform, false);
            canvasObject.transform.localPosition = new Vector3(0f, 0.35f, 1.1f);
            canvasObject.transform.localRotation = Quaternion.identity;
            canvasObject.transform.localScale = Vector3.one * 0.001f;

            var textObject = new GameObject("StatusText");
            textObject.transform.SetParent(canvasObject.transform, false);
            _statusText = textObject.AddComponent<Text>();
            _statusText.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            _statusText.fontSize = 42;
            _statusText.alignment = TextAnchor.MiddleCenter;
            _statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _statusText.verticalOverflow = VerticalWrapMode.Overflow;
            _statusText.color = new Color(1f, 1f, 1f, 0.95f);

            var rect = _statusText.rectTransform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(900f, 220f);
            rect.anchoredPosition = Vector2.zero;
        }

        private void BuildMeshTopology()
        {
            var columns = Mathf.Max(2, gridColumns);
            var rows = Mathf.Max(2, gridRows);
            var vertexColumns = columns + 1;
            var vertexRows = rows + 1;

            _vertices = new Vector3[vertexColumns * vertexRows];
            _uvs = new Vector2[vertexColumns * vertexRows];
            _triangles = new int[columns * rows * 6];

            var triangleIndex = 0;
            for (var row = 0; row < vertexRows; row++)
            {
                for (var column = 0; column < vertexColumns; column++)
                {
                    var vertexIndex = row * vertexColumns + column;
                    var u = column / (float)columns;
                    var v = row / (float)rows;
                    _uvs[vertexIndex] = new Vector2(u, 1f - v);

                    if (row == rows || column == columns)
                    {
                        continue;
                    }

                    var bottomLeft = vertexIndex;
                    var bottomRight = vertexIndex + 1;
                    var topLeft = vertexIndex + vertexColumns;
                    var topRight = topLeft + 1;

                    _triangles[triangleIndex++] = bottomLeft;
                    _triangles[triangleIndex++] = topLeft;
                    _triangles[triangleIndex++] = topRight;
                    _triangles[triangleIndex++] = bottomLeft;
                    _triangles[triangleIndex++] = topRight;
                    _triangles[triangleIndex++] = bottomRight;
                }
            }

            _surfaceMesh.Clear();
            _surfaceMesh.vertices = _vertices;
            _surfaceMesh.uv = _uvs;
            _surfaceMesh.triangles = _triangles;
            _surfaceMesh.RecalculateNormals();
            _surfaceMesh.RecalculateBounds();
        }

        private void RebuildSurfaceMesh()
        {
            if (_surfaceMesh == null || _vertices == null)
            {
                return;
            }

            var eye = webCamTextureManager.Eye;
            var intrinsics = PassthroughCameraUtils.GetCameraIntrinsics(eye);
            var width = Mathf.Max(1, intrinsics.Resolution.x - 1);
            var height = Mathf.Max(1, intrinsics.Resolution.y - 1);
            var columns = Mathf.Max(2, gridColumns);
            var rows = Mathf.Max(2, gridRows);
            var vertexColumns = columns + 1;
            _lastEnvironmentHitCount = 0;

            if (projectionStyle == ProjectionStyle.FullViewShell)
            {
                RebuildFullViewShell(eye, intrinsics, width, height, columns, rows, vertexColumns);
                return;
            }

            UpdateDepthSamples(eye, width, height);

            for (var row = 0; row <= rows; row++)
            {
                for (var column = 0; column <= columns; column++)
                {
                    var vertexIndex = row * vertexColumns + column;
                    var u = column / (float)columns;
                    var v = row / (float)rows;
                    var rayV = invertYAxisForCameraRay ? 1f - v : v;
                    var pixel = new Vector2Int(
                        Mathf.RoundToInt(u * width),
                        Mathf.RoundToInt(rayV * height));
                    var ray = PassthroughCameraUtils.ScreenPointToRayInWorld(eye, pixel);
                    if (TryGetEnvironmentWorldPoint(ray, out var worldPoint))
                    {
                        _vertices[vertexIndex] = worldPoint;
                    }
                    else
                    {
                        var depth = SampleDepthAt(u, v);
                        _vertices[vertexIndex] = ray.origin + ray.direction.normalized * depth;
                    }
                }
            }

            UpdateProjectionModeFromHits();

            _surfaceMesh.vertices = _vertices;
            _surfaceMesh.uv = _uvs;
            _surfaceMesh.triangles = _triangles;
            _surfaceMesh.RecalculateNormals();
            _surfaceMesh.RecalculateBounds();
        }

        private void RebuildFullViewShell(
            PassthroughCameraEye eye,
            PassthroughCameraIntrinsics intrinsics,
            int width,
            int height,
            int columns,
            int rows,
            int vertexColumns)
        {
            if (_mainCamera == null)
            {
                _mainCamera = Camera.main;
            }

            var shellPose = PassthroughCameraUtils.GetCameraPoseInWorld(eye);
            if (_mainCamera != null && followHeadPose)
            {
                shellPose.position = _mainCamera.transform.position;
                shellPose.rotation = _mainCamera.transform.rotation;
            }

            var radius = Mathf.Max(0.2f, fullViewShellRadiusMeters);
            LastProjectionMode = "full-view-shell";

            for (var row = 0; row <= rows; row++)
            {
                for (var column = 0; column <= columns; column++)
                {
                    var vertexIndex = row * vertexColumns + column;
                    var u = column / (float)columns;
                    var v = row / (float)rows;
                    var rayV = invertYAxisForCameraRay ? 1f - v : v;
                    var pixel = new Vector2Int(
                        Mathf.RoundToInt(u * width),
                        Mathf.RoundToInt(rayV * height));

                    var cameraDirection = ImagePointToCameraDirection(intrinsics, pixel, fullViewFovScale);
                    var worldDirection = shellPose.rotation * cameraDirection;
                    var shellPoint = shellPose.position + worldDirection * radius;

                    if (enableDepthWarpOnFullViewShell &&
                        TryGetEnvironmentWorldPoint(
                            new Ray(shellPose.position, worldDirection.normalized),
                            out var warpedPoint))
                    {
                        var hitDistance = Vector3.Distance(shellPose.position, warpedPoint);
                        var clampedDistance = Mathf.Min(hitDistance, Mathf.Max(radius, maxFullViewDepthMeters));
                        var clampedWarpPoint = shellPose.position + worldDirection.normalized * clampedDistance;
                        _vertices[vertexIndex] = Vector3.Lerp(shellPoint, clampedWarpPoint, fullViewDepthWarpBlend);
                    }
                    else
                    {
                        _vertices[vertexIndex] = shellPoint;
                    }
                }
            }

            if (_lastEnvironmentHitCount >= minEnvironmentHits)
            {
                LastProjectionMode = "full-view-depth-shell";
            }

            _surfaceMesh.vertices = _vertices;
            _surfaceMesh.uv = _uvs;
            _surfaceMesh.triangles = _triangles;
            _surfaceMesh.RecalculateNormals();
            _surfaceMesh.RecalculateBounds();
        }

        private static Vector3 ImagePointToCameraDirection(PassthroughCameraIntrinsics intrinsics, Vector2Int pixel, float fovScale = 1f)
        {
            var fx = Mathf.Max(0.0001f, intrinsics.FocalLength.x);
            var fy = Mathf.Max(0.0001f, intrinsics.FocalLength.y);
            var cx = intrinsics.PrincipalPoint.x;
            var cy = intrinsics.PrincipalPoint.y;

            var x = ((pixel.x - cx) / fx) * Mathf.Max(0.5f, fovScale);
            var y = ((pixel.y - cy) / fy) * Mathf.Max(0.5f, fovScale);
            return new Vector3(x, y, 1f).normalized;
        }

        private void UpdatePassthroughVisibility(bool replacementActive)
        {
            if (_passthroughLayer == null)
            {
                _passthroughLayer = FindFirstObjectByType<OVRPassthroughLayer>();
            }

            if (_passthroughLayer == null)
            {
                return;
            }

            _passthroughLayer.hidden = hideNativePassthroughInReplacementMode && replacementActive;
        }

        private void UpdateDepthSamples(PassthroughCameraEye eye, int width, int height)
        {
            var sampleColumns = Mathf.Max(2, depthSampleColumns);
            var sampleRows = Mathf.Max(2, depthSampleRows);
            var sampleCount = sampleColumns * sampleRows;
            _sampleDepths ??= new float[sampleCount];
            if (_sampleDepths.Length != sampleCount)
            {
                _sampleDepths = new float[sampleCount];
            }

            for (var row = 0; row < sampleRows; row++)
            {
                for (var column = 0; column < sampleColumns; column++)
                {
                    var u = sampleColumns == 1 ? 0.5f : column / (float)(sampleColumns - 1);
                    var v = sampleRows == 1 ? 0.5f : row / (float)(sampleRows - 1);
                    var rayV = invertYAxisForCameraRay ? 1f - v : v;
                    var pixel = new Vector2Int(
                        Mathf.RoundToInt(u * width),
                        Mathf.RoundToInt(rayV * height));
                    var ray = PassthroughCameraUtils.ScreenPointToRayInWorld(eye, pixel);
                    var sampleIndex = row * sampleColumns + column;
                    _sampleDepths[sampleIndex] = fallbackDepthMeters + shellDepthOffsetMeters;

                    if (projectionStyle != ProjectionStyle.FullViewShell &&
                        !usePerVertexEnvironmentRaycast &&
                        TryGetEnvironmentWorldPoint(ray, out var worldPoint))
                    {
                        _sampleDepths[sampleIndex] = Vector3.Distance(ray.origin, worldPoint);
                    }
                }
            }

            if (!usePerVertexEnvironmentRaycast)
            {
                UpdateProjectionModeFromHits();
            }
        }

        private void UpdateProjectionModeFromHits()
        {
            if (projectionStyle == ProjectionStyle.FullViewShell)
            {
                LastProjectionMode = _lastEnvironmentHitCount >= minEnvironmentHits ? "full-view-depth-shell" : "full-view-shell";
                return;
            }

            if (projectionStyle == ProjectionStyle.EnvironmentOnly)
            {
                LastProjectionMode = _lastEnvironmentHitCount > 0 ? "depth-raycast" : "depth-miss";
                return;
            }

            LastProjectionMode = _lastEnvironmentHitCount >= minEnvironmentHits ? "depth-raycast" : "camera-shell";
        }

        private bool TryGetEnvironmentWorldPoint(Ray ray, out Vector3 worldPoint)
        {
            worldPoint = default;

            if (!useEnvironmentRaycast ||
                environmentRaycast == null ||
                !environmentRaycast.HasScenePermission())
            {
                return false;
            }

            var placed = environmentRaycast.PlaceGameObjectByScreenPos(ray);
            if (!placed.HasValue)
            {
                return false;
            }

            worldPoint = placed.Value;
            _lastEnvironmentHitCount++;
            return true;
        }

        private float SampleDepthAt(float u, float v)
        {
            if (_sampleDepths == null || _sampleDepths.Length == 0)
            {
                return fallbackDepthMeters + shellDepthOffsetMeters;
            }

            var sampleColumns = Mathf.Max(2, depthSampleColumns);
            var sampleRows = Mathf.Max(2, depthSampleRows);
            var scaledX = Mathf.Clamp01(u) * (sampleColumns - 1);
            var scaledY = Mathf.Clamp01(v) * (sampleRows - 1);

            var x0 = Mathf.Clamp(Mathf.FloorToInt(scaledX), 0, sampleColumns - 1);
            var y0 = Mathf.Clamp(Mathf.FloorToInt(scaledY), 0, sampleRows - 1);
            var x1 = Mathf.Clamp(x0 + 1, 0, sampleColumns - 1);
            var y1 = Mathf.Clamp(y0 + 1, 0, sampleRows - 1);

            var tx = scaledX - x0;
            var ty = scaledY - y0;

            var d00 = _sampleDepths[y0 * sampleColumns + x0];
            var d10 = _sampleDepths[y0 * sampleColumns + x1];
            var d01 = _sampleDepths[y1 * sampleColumns + x0];
            var d11 = _sampleDepths[y1 * sampleColumns + x1];

            var top = Mathf.Lerp(d00, d10, tx);
            var bottom = Mathf.Lerp(d01, d11, tx);
            return Mathf.Lerp(top, bottom, ty);
        }

        private void UpdateStatusOverlay(bool active)
        {
            if (_statusCanvas == null)
            {
                EnsureStatusOverlay();
            }

            if (_statusCanvas != null)
            {
                _statusCanvas.gameObject.SetActive(active && showStatusOverlay);
            }

            if (_statusText == null)
            {
                return;
            }

            var scenePermission = environmentRaycast != null && environmentRaycast.HasScenePermission();
            var projectionDetails = projectionStyle == ProjectionStyle.FullViewShell
                ? $"Shell radius: {fullViewShellRadiusMeters:0.00}m, FOV scale: {fullViewFovScale:0.00}, depth warp: {enableDepthWarpOnFullViewShell}\n"
                : usePerVertexEnvironmentRaycast
                    ? "Depth source: per-vertex depth raycast\n"
                    : "Depth source: sampled depth raycast\n";
            _statusText.text =
                "World-aware mode\n" +
                $"Projection: {LastProjectionMode}\n" +
                projectionDetails +
                $"Native passthrough hidden: {hideNativePassthroughInReplacementMode && active}\n" +
                $"Scene access: {scenePermission}\n" +
                $"Depth hits: {_lastEnvironmentHitCount}\n" +
                $"Surface active: {active}";
        }

        private void OnDestroy()
        {
            if (_surfaceMaterial != null)
            {
                Destroy(_surfaceMaterial);
            }

            if (_surfaceMesh != null)
            {
                Destroy(_surfaceMesh);
            }

            if (_surfaceObject != null)
            {
                Destroy(_surfaceObject);
            }

            if (_statusCanvas != null)
            {
                Destroy(_statusCanvas.gameObject);
            }

            UpdatePassthroughVisibility(false);
        }
    }
}
