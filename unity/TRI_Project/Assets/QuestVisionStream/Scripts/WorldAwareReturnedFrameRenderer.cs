using PassthroughCameraSamples;
using PassthroughCameraSamples.MultiObjectDetection;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

namespace QuestVisionStream
{
    public class WorldAwareReturnedFrameRenderer : MonoBehaviour
    {
        // This component changes only how the returned video texture is drawn.
        // It does not change WebRTC transport or Meta's native passthrough view.
        // Every mode below is currently mono: one camera image is rendered to
        // both display eyes, unlike the future stereo per-eye experiment.
        private enum ProjectionStyle
        {
            // Legacy selection that chooses a shell/raycast strategy.
            Adaptive,
            // A user-facing UI-like curved panel that follows the head.
            HeadLockedCurvedPanel,
            // A plane placed using the physical passthrough camera calibration.
            CameraCorrectPlane,
            // The same calibrated image bent onto a fixed cylinder.
            CameraCylinder,
            // A spherical-ish shell that can blend toward scene-raycast depth.
            FullViewShell,
            // Places mesh vertices only where a scene raycast reports a hit.
            EnvironmentOnly
        }

        [Header("Dependencies")]
        [SerializeField] private QuestVisionStreamEvents questVisionStreamEvents;
        [SerializeField] private WebCamTextureManager webCamTextureManager;
        [SerializeField] private EnvironmentRayCastSampleManager environmentRaycast;

        [Header("Surface")]
        [SerializeField] private bool autoCreateSurface = true;
        [SerializeField] private ProjectionStyle projectionStyle = ProjectionStyle.FullViewShell;
        [Tooltip("Mesh detail. A 20x14 grid creates 315 vertices/raycast candidates; raising it improves local warp detail but costs more CPU.")]
        [SerializeField] private int gridColumns = 20;
        [SerializeField] private int gridRows = 14;
        [SerializeField] private float fallbackDepthMeters = 2.0f;
        [Tooltip("Radius used to bend the flat returned-frame panel. This preserves the flat panel's center distance and width.")]
        [SerializeField] private float flatCurvedCylinderRadiusMeters = 1.15f;
        [Tooltip("Vertical radius for the doubly-curved flat return panel. Use a very large value (for example 1000) for an effectively flat top/bottom.")]
        [SerializeField] private float flatCurvedVerticalRadiusMeters = 1000f;
        [Tooltip("Keep at 1.0 to bend the flat return view without enlarging its horizontal FOV.")]
        [SerializeField] private float flatCurvedHorizontalOverfill = 1.0f;
        [Tooltip("Keep at 1.0 to bend the flat return view without enlarging its vertical FOV.")]
        [SerializeField] private float flatCurvedVerticalOverfill = 1.0f;
        [SerializeField] private float cameraCorrectPlaneDistanceMeters = 1.0f;
        [HideInInspector]
        [FormerlySerializedAs("cameraPlaneHorizontalFovScale")]
        [SerializeField] private float cameraPlaneHorizontalOverfill = 1.0f;
        [HideInInspector]
        [FormerlySerializedAs("cameraPlaneVerticalFovScale")]
        [SerializeField] private float cameraPlaneVerticalOverfill = 1.0f;
        [Tooltip("Radius of the calibrated image plane after it is bent into a cylinder. Larger values approach the calibrated flat plane.")]
        [SerializeField] private float cameraCurvedCylinderRadiusMeters = 0.7f;
        [FormerlySerializedAs("cameraCurvedHorizontalFovScale")]
        [Tooltip("Keep at 1.0 for a calibrated bend of the camera-correct plane. Values above 1.0 deliberately expand the surface coverage and therefore change the apparent FOV.")]
        [SerializeField] private float cameraCurvedHorizontalOverfill = 1.0f;
        [FormerlySerializedAs("cameraCurvedVerticalFovScale")]
        [Tooltip("Keep at 1.0 for a calibrated bend of the camera-correct plane. Values above 1.0 deliberately expand the surface coverage and therefore change the apparent FOV.")]
        [SerializeField] private float cameraCurvedVerticalOverfill = 1.0f;
        [SerializeField] private bool forceOpaqueCurvedReplacement = true;
        [SerializeField] private float fullViewShellRadiusMeters = 0.85f;
        [SerializeField] private float fullViewFovScale = 1.55f;
        [SerializeField] private bool useEnvironmentRaycast = true;
        [SerializeField] private bool invertYAxisForCameraRay = true;
        [Tooltip("Rebuild cadence for camera/depth mesh geometry. Larger values reduce raycast CPU cost but make depth warp update less often.")]
        [SerializeField] private int rebuildEveryNFrames = 3;
        [Range(0.05f, 1f)][SerializeField] private float opacity = 0.95f;
        [SerializeField] private float shellDepthOffsetMeters = 0.15f;
        [Range(0f, 1f)][SerializeField] private float fullViewDepthWarpBlend = 0.65f;
        [SerializeField] private float maxFullViewDepthMeters = 3.5f;
        [SerializeField] private bool showStatusOverlay = false;
        [SerializeField] private int depthSampleColumns = 3;
        [SerializeField] private int depthSampleRows = 3;
        [SerializeField] private int minEnvironmentHits = 3;
        [SerializeField] private bool followHeadPose = false;
        [SerializeField] private bool usePerVertexEnvironmentRaycast = true;
        [SerializeField] private bool enableDepthWarpOnFullViewShell = true;
        [SerializeField] private bool hideNativePassthroughInReplacementMode = false;
        [Header("Depth Debug")]
        [SerializeField] private float depthDebugMaxMeters = 4.0f;
        [SerializeField] private Color depthDebugNearColor = new Color(1f, 1f, 1f, 1f);
        [SerializeField] private Color depthDebugFarColor = new Color(0f, 0f, 0f, 1f);
        [SerializeField] private Color depthDebugNoHitColor = new Color(0f, 0f, 0f, 1f);
        [Header("Debug")]
        [SerializeField] private bool showVertexDebug = false;
        [SerializeField] private bool showWireframeDebug = false;
        [SerializeField] private float debugVertexSizeMeters = 0.08f;
        [SerializeField] private float debugVertexOffsetMeters = 0.03f;
        [SerializeField] private bool dimSurfaceDuringVertexDebug = true;
        [Range(0.01f, 1f)][SerializeField] private float debugSurfaceOpacity = 0.15f;
        [SerializeField] private bool hideSurfaceDuringVertexDebug = true;
        [SerializeField] private Color debugHitColor = new Color(0.1f, 1f, 0.1f, 0.9f);
        [SerializeField] private Color debugFallbackColor = new Color(1f, 0.2f, 0.2f, 0.9f);
        [SerializeField] private Color debugWireColor = new Color(0.2f, 0.8f, 1f, 0.95f);
        [SerializeField] private float debugWireWidthMeters = 0.006f;

        public string LastProjectionMode { get; private set; } = "not-ready";
        public string LastPoseMode { get; private set; } = "not-ready";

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
        private float[] _lastVertexDepths;
        private int _lastEnvironmentHitCount;
        private Canvas _statusCanvas;
        private Text _statusText;
        private Camera _mainCamera;
        private OVRPassthroughLayer _passthroughLayer;
        private GameObject _debugRoot;
        private Transform[] _debugVertices;
        private bool[] _lastVertexHitFlags;
        private Material _debugHitMaterial;
        private Material _debugFallbackMaterial;
        private GameObject _wireframeRoot;
        private LineRenderer[] _wireframeRows;
        private LineRenderer[] _wireframeColumns;
        private Material _debugWireMaterial;
        private Texture2D _depthDebugTexture;

        private void Awake()
        {
            // Find scene dependencies once: camera calibration comes from the
            // WebCamTextureManager and optional scene intersections come from
            // Meta's environment-raycast sample.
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
            // Per Unity frame: decide visibility, assign the newest returned
            // texture, and occasionally rebuild the display mesh geometry.
            if (questVisionStreamEvents == null || webCamTextureManager == null)
            {
                return;
            }

            var displayMode = questVisionStreamEvents.CurrentDisplayMode;
            var shouldRender =
                               (displayMode == QuestVisionStreamEvents.DisplayMode.CurvedFlatPanelReturnedFrames ||
                                displayMode == QuestVisionStreamEvents.DisplayMode.WorldAwareReturnedFrames ||
                                displayMode == QuestVisionStreamEvents.DisplayMode.DepthWarpedReturnedFrames ||
                                displayMode == QuestVisionStreamEvents.DisplayMode.CameraCorrectPlaneReturnedFrames ||
                                displayMode == QuestVisionStreamEvents.DisplayMode.DepthMapView) &&
                               (displayMode == QuestVisionStreamEvents.DisplayMode.DepthMapView ||
                                (questVisionStreamEvents.ReturnedFrameDisplayTexture != null &&
                                 questVisionStreamEvents.HasLiveReturnedFrames));
            EnsureSurface();

            if (_surfaceObject != null)
            {
                _surfaceObject.SetActive(shouldRender);
            }

            var anyDebugActive = showVertexDebug || showWireframeDebug;

            if (_debugRoot != null)
            {
                _debugRoot.SetActive(shouldRender && showVertexDebug);
            }

            if (_wireframeRoot != null)
            {
                _wireframeRoot.SetActive(shouldRender && showWireframeDebug);
            }

            UpdatePassthroughVisibility(shouldRender);

            if (!shouldRender || _surfaceMaterial == null)
            {
                UpdateStatusOverlay(shouldRender);
                return;
            }

            var depthModeActive = displayMode == QuestVisionStreamEvents.DisplayMode.DepthMapView;
            _surfaceMaterial.mainTexture = depthModeActive
                ? GetDepthDebugTexture()
                : questVisionStreamEvents.ReturnedFrameDisplayTexture;
            _surfaceMaterial.mainTextureScale = Vector2.one;
            _surfaceMaterial.mainTextureOffset = Vector2.zero;
            var curvedReplacementActive = GetActiveProjectionStyle() == ProjectionStyle.CameraCylinder;
            var activeOpacity = anyDebugActive && hideSurfaceDuringVertexDebug
                ? 0f
                : anyDebugActive && dimSurfaceDuringVertexDebug
                    ? debugSurfaceOpacity
                    : curvedReplacementActive && forceOpaqueCurvedReplacement
                        ? 1f
                    : opacity;
            _surfaceMaterial.color = new Color(1f, 1f, 1f, activeOpacity);

            _frameCounter++;
            if (_frameCounter % Mathf.Max(1, rebuildEveryNFrames) == 0)
            {
                // Depth-warp modes can raycast once per mesh vertex here. Keep
                // this throttled; it is geometry work, not video decoding.
                RebuildSurfaceMesh();
            }

            UpdateStatusOverlay(true);
        }

        private void EnsureSurface()
        {
            // Create one reusable runtime mesh. Projection methods later move
            // its vertices instead of allocating a mesh for each video frame.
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
            EnsureDebugMarkers();
            EnsureWireframeDebug();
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
            // "Columns x rows" counts rectangular cells, not points. A 20 x 14
            // grid therefore needs 21 x 15 vertices so adjacent cells can share
            // their corner points instead of duplicating geometry.
            var columns = Mathf.Max(2, gridColumns);
            var rows = Mathf.Max(2, gridRows);
            var vertexColumns = columns + 1;
            var vertexRows = rows + 1;

            // These arrays have separate jobs:
            // - vertices: 3D positions, filled later by the active projection.
            // - uvs: which returned-video pixel belongs at each vertex.
            // - triangles: groups of three vertex indices for GPU rasterization.
            _vertices = new Vector3[vertexColumns * vertexRows];
            _uvs = new Vector2[vertexColumns * vertexRows];
            _triangles = new int[columns * rows * 6];
            _lastVertexHitFlags = new bool[vertexColumns * vertexRows];
            _lastVertexDepths = new float[vertexColumns * vertexRows];

            var triangleIndex = 0;
            for (var row = 0; row < vertexRows; row++)
            {
                for (var column = 0; column < vertexColumns; column++)
                {
                    // Flatten a 2D grid coordinate into one array index:
                    // row 0: 0, 1, 2, ...
                    // row 1: vertexColumns, vertexColumns + 1, ...
                    var vertexIndex = row * vertexColumns + column;
                    var u = column / (float)columns;
                    var v = row / (float)rows;
                    // UV coordinates select pixels from the returned video.
                    // Geometry changes vertex *position*; UVs keep the image
                    // correspondence from its upper-left source convention.
                    _uvs[vertexIndex] = new Vector2(u, 1f - v);

                    if (row == rows || column == columns)
                    {
                        // The final row/column supplies outer-edge vertices,
                        // but cannot be the lower-left corner of another cell.
                        continue;
                    }

                    // One rectangular cell is drawn as two triangles:
                    //
                    //   topLeft ----- topRight
                    //      | \          |
                    //      |   \        |
                    //      |     \      |
                    //   bottomLeft -- bottomRight
                    //
                    // The order below is the triangle winding order. It tells
                    // Unity which side is the mesh front face; the material also
                    // disables culling so the surface remains visible either way.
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

            EnsureDebugMarkers();
            EnsureWireframeDebug();
        }

        private Texture2D GetDepthDebugTexture()
        {
            // This is our diagnostic visualization of raycast distances, not a
            // per-pixel depth image provided by Meta's passthrough camera.
            var width = Mathf.Max(2, gridColumns + 1);
            var height = Mathf.Max(2, gridRows + 1);
            if (_depthDebugTexture != null &&
                _depthDebugTexture.width == width &&
                _depthDebugTexture.height == height)
            {
                return _depthDebugTexture;
            }

            if (_depthDebugTexture != null)
            {
                Destroy(_depthDebugTexture);
            }

            _depthDebugTexture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            _depthDebugTexture.wrapMode = TextureWrapMode.Clamp;
            _depthDebugTexture.filterMode = FilterMode.Bilinear;
            return _depthDebugTexture;
        }

        private void RebuildSurfaceMesh()
        {
            // All modes share UVs and triangle topology; only their 3D vertex
            // positions differ. This dispatcher selects that position math.
            if (_surfaceMesh == null || _vertices == null)
            {
                return;
            }

            var eye = webCamTextureManager.Eye;
            var activeProjectionStyle = GetActiveProjectionStyle();
            // Intrinsics describe the physical camera: resolution, focal length
            // and principal point. They let us turn image pixels into rays.
            var intrinsics = PassthroughCameraUtils.GetCameraIntrinsics(eye);
            var width = Mathf.Max(1, intrinsics.Resolution.x - 1);
            var height = Mathf.Max(1, intrinsics.Resolution.y - 1);
            var columns = Mathf.Max(2, gridColumns);
            var rows = Mathf.Max(2, gridRows);
            var vertexColumns = columns + 1;
            _lastEnvironmentHitCount = 0;

            if (activeProjectionStyle == ProjectionStyle.CameraCorrectPlane)
            {
                RebuildCameraCorrectPlane(eye, intrinsics, width, height, columns, rows, vertexColumns);
                return;
            }

            if (activeProjectionStyle == ProjectionStyle.HeadLockedCurvedPanel)
            {
                RebuildHeadLockedCurvedPanel(columns, rows, vertexColumns);
                return;
            }

            if (activeProjectionStyle == ProjectionStyle.CameraCylinder)
            {
                RebuildCameraCylinder(eye, intrinsics, width, height, columns, rows, vertexColumns);
                return;
            }

            if (activeProjectionStyle == ProjectionStyle.FullViewShell)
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
                        _lastVertexHitFlags[vertexIndex] = true;
                        _lastVertexDepths[vertexIndex] = Vector3.Distance(ray.origin, worldPoint);
                    }
                    else
                    {
                        var depth = SampleDepthAt(u, v);
                        _vertices[vertexIndex] = ray.origin + ray.direction.normalized * depth;
                        _lastVertexHitFlags[vertexIndex] = false;
                        _lastVertexDepths[vertexIndex] = depth;
                    }
                }
            }

            UpdateProjectionModeFromHits();

            _surfaceMesh.vertices = _vertices;
            _surfaceMesh.uv = _uvs;
            _surfaceMesh.triangles = _triangles;
            _surfaceMesh.RecalculateNormals();
            _surfaceMesh.RecalculateBounds();
            UpdateDepthDebugTexture();
            UpdateDebugMarkers();
            UpdateWireframeDebug();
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

            ResetSurfaceTransformToWorldSpace();

            var cameraCurvedMode = IsCameraCurvedMode();
            var depthWarpEnabled = !cameraCurvedMode && enableDepthWarpOnFullViewShell;
            // FOV scale spreads the same returned texture across wider/narrower
            // view rays. It improves coverage tuning but cannot reveal pixels
            // that were cropped before the frame reached this renderer.
            var fovScale = cameraCurvedMode ? 1f : fullViewFovScale;

            var shellPose = PassthroughCameraUtils.GetCameraPoseInWorld(eye);
            LastPoseMode = "passthrough-camera";

            // The passthrough camera pose already tracks the user's live head pose through
            // Meta's camera extrinsics. Replacing it with Camera.main breaks camera-correct
            // reprojection and makes the result read like a custom shell or zoomed panel.
            if (_mainCamera != null && followHeadPose)
            {
                LastPoseMode = "passthrough-camera-live";
            }

            var radius = Mathf.Max(0.2f, fullViewShellRadiusMeters);
            LastProjectionMode = cameraCurvedMode ? "camera-curved-shell" : "full-view-shell";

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

                    // Step 1: image pixel -> direction in the camera's own
                    // coordinate system. Step 2: rotate it into world space
                    // using the camera extrinsics (its pose in the room).
                    var cameraDirection = ImagePointToCameraDirection(intrinsics, pixel, fovScale);
                    var worldDirection = shellPose.rotation * cameraDirection;
                    // Without depth, every pixel is placed at one common
                    // radius: this is a conventional camera-image shell.
                    var shellPoint = shellPose.position + worldDirection * radius;

                    if (depthWarpEnabled &&
                        TryGetEnvironmentWorldPoint(
                            new Ray(shellPose.position, worldDirection.normalized),
                            out var warpedPoint))
                    {
                        var hitDistance = Vector3.Distance(shellPose.position, warpedPoint);
                        var clampedDistance = Mathf.Min(hitDistance, Mathf.Max(radius, maxFullViewDepthMeters));
                        var clampedWarpPoint = shellPose.position + worldDirection.normalized * clampedDistance;
                        // This is a blended, coarse geometry correction, not a
                        // native depth image. The single returned RGB texture
                        // is still shared by both eyes, so near-field parallax
                        // and occlusion cannot be fully correct.
                        _vertices[vertexIndex] = Vector3.Lerp(shellPoint, clampedWarpPoint, fullViewDepthWarpBlend);
                        _lastVertexHitFlags[vertexIndex] = true;
                        _lastVertexDepths[vertexIndex] = hitDistance;
                    }
                    else
                    {
                        _vertices[vertexIndex] = shellPoint;
                        _lastVertexHitFlags[vertexIndex] = false;
                        _lastVertexDepths[vertexIndex] = radius;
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
            UpdateDepthDebugTexture();
            UpdateDebugMarkers();
            UpdateWireframeDebug();
        }

        private static Vector3 ImagePointToCameraDirection(
            PassthroughCameraIntrinsics intrinsics,
            Vector2Int pixel,
            float horizontalFovScale = 1f,
            float verticalFovScale = 1f)
        {
            // fx/fy: focal length measured in pixels. Larger focal length means
            // a narrower camera FOV. cx/cy: principal point, the pixel where
            // the camera optical axis passes through the image.
            var fx = Mathf.Max(0.0001f, intrinsics.FocalLength.x);
            var fy = Mathf.Max(0.0001f, intrinsics.FocalLength.y);
            var cx = intrinsics.PrincipalPoint.x;
            var cy = intrinsics.PrincipalPoint.y;

            // Pinhole-camera model:
            // (pixel - principalPoint) / focalLength gives a point on the
            // normalized camera plane. Normalizing that point gives a ray.
            var x = ((pixel.x - cx) / fx) * Mathf.Max(0.5f, horizontalFovScale);
            var y = ((pixel.y - cy) / fy) * Mathf.Max(0.5f, verticalFovScale);
            return new Vector3(x, y, 1f).normalized;
        }

        private static Vector3 ImagePointToCameraPlanePoint(PassthroughCameraIntrinsics intrinsics, Vector2Int pixel, float planeDistanceMeters)
        {
            var fx = Mathf.Max(0.0001f, intrinsics.FocalLength.x);
            var fy = Mathf.Max(0.0001f, intrinsics.FocalLength.y);
            var cx = intrinsics.PrincipalPoint.x;
            var cy = intrinsics.PrincipalPoint.y;

            // This is the same pinhole model, but scaled to intersect the
            // camera-forward plane at exactly planeDistanceMeters.
            var x = (pixel.x - cx) / fx;
            var y = (pixel.y - cy) / fy;
            return new Vector3(x * planeDistanceMeters, y * planeDistanceMeters, planeDistanceMeters);
        }

        private static Vector3 IntersectCameraRayWithCylinder(Vector3 cameraDirection, float radius)
        {
            var horizontalMagnitude = Mathf.Sqrt(
                cameraDirection.x * cameraDirection.x +
                cameraDirection.z * cameraDirection.z);

            if (horizontalMagnitude < 0.0001f)
            {
                return new Vector3(0f, 0f, radius);
            }

            var t = radius / horizontalMagnitude;
            return cameraDirection * t;
        }

        private static Vector3 IntersectCameraRayWithOutwardCylinder(
            Vector3 cameraDirection,
            float radius,
            float tangentDistanceMeters)
        {
            var safeRadius = Mathf.Max(0.2f, radius);
            var tangentDistance = Mathf.Max(0.1f, tangentDistanceMeters);
            var cylinderCenterZ = tangentDistance + safeRadius;
            var a = cameraDirection.x * cameraDirection.x + cameraDirection.z * cameraDirection.z;

            if (a < 0.0001f)
            {
                return new Vector3(0f, 0f, tangentDistance);
            }

            var b = -2f * cylinderCenterZ * cameraDirection.z;
            var c = cylinderCenterZ * cylinderCenterZ - safeRadius * safeRadius;
            var discriminant = b * b - 4f * a * c;
            if (discriminant < 0f)
            {
                return IntersectCameraRayWithPlane(cameraDirection, tangentDistance);
            }

            var sqrtDiscriminant = Mathf.Sqrt(discriminant);
            var t0 = (-b - sqrtDiscriminant) / (2f * a);
            var t1 = (-b + sqrtDiscriminant) / (2f * a);
            var t = t0 > 0.0001f ? t0 : t1 > 0.0001f ? t1 : tangentDistance / Mathf.Max(0.0001f, cameraDirection.z);
            return cameraDirection * t;
        }

        private static Vector3 BendCameraPlanePointOntoViewerWrappedCylinder(
            Vector3 cameraPlanePoint,
            float radius,
            float tangentDistanceMeters,
            float horizontalOverfill,
            float verticalOverfill)
        {
            // Input: a point on the calibrated flat image plane at z=tangentDistance.
            // Output: the corresponding point on a cylinder touching that plane
            // at its center. At 1.0 overfill the texture UV stays the same and
            // only position bends. Larger values are an intentional, uncalibrated
            // coverage guard band that changes the apparent FOV.
            var safeRadius = Mathf.Max(0.2f, radius);
            var tangentDistance = Mathf.Max(0.1f, tangentDistanceMeters);
            var stretchedX = cameraPlanePoint.x * Mathf.Max(0.5f, horizontalOverfill);
            var stretchedY = cameraPlanePoint.y * Mathf.Max(0.5f, verticalOverfill);
            // Arc length = radius * angle, therefore angle = x / radius.
            // Sin/cos bend the flat camera plane into a cylindrical display.
            var horizontalAngle = stretchedX / safeRadius;
            var x = Mathf.Sin(horizontalAngle) * safeRadius;
            var z = tangentDistance + (Mathf.Cos(horizontalAngle) - 1f) * safeRadius;
            return new Vector3(x, stretchedY, z);
        }

        private static Vector3 IntersectCameraRayWithPlane(Vector3 cameraDirection, float distanceMeters)
        {
            var forward = Mathf.Abs(cameraDirection.z) > 0.0001f ? cameraDirection.z : 0.0001f;
            var scale = distanceMeters / forward;
            return cameraDirection * scale;
        }

        private Vector2Int GetOverfilledPixel(
            int width,
            int height,
            float u,
            float v,
            float horizontalOverfill,
            float verticalOverfill)
        {
            var safeHorizontalOverfill = Mathf.Max(0.5f, horizontalOverfill);
            var safeVerticalOverfill = Mathf.Max(0.5f, verticalOverfill);
            var rayU = 0.5f + (u - 0.5f) * safeHorizontalOverfill;
            var rayBaseV = invertYAxisForCameraRay ? 1f - v : v;
            var rayV = 0.5f + (rayBaseV - 0.5f) * safeVerticalOverfill;

            return new Vector2Int(
                Mathf.RoundToInt(rayU * width),
                Mathf.RoundToInt(rayV * height));
        }

        private void UpdatePassthroughVisibility(bool replacementActive)
        {
            // Normal view needs the native OVR passthrough layer visible. Return
            // modes may hide it so the Unity mesh is the only visible image.
            // The headset camera must still remain active because it is our
            // outbound source stream; this only toggles compositor visibility.
            if (_passthroughLayer == null)
            {
                _passthroughLayer = FindFirstObjectByType<OVRPassthroughLayer>();
            }

            if (_passthroughLayer == null)
            {
                return;
            }

            // Hiding changes what the user sees behind our Unity surface. It
            // does not grant access to, or replace, Meta's native compositor.
            _passthroughLayer.hidden = hideNativePassthroughInReplacementMode && replacementActive;
        }

        private void UpdateDepthSamples(PassthroughCameraEye eye, int width, int height)
        {
            var activeProjectionStyle = GetActiveProjectionStyle();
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

                    if (activeProjectionStyle != ProjectionStyle.FullViewShell &&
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

        private void UpdateDepthDebugTexture()
        {
            if (questVisionStreamEvents == null ||
                questVisionStreamEvents.CurrentDisplayMode != QuestVisionStreamEvents.DisplayMode.DepthMapView ||
                _lastVertexDepths == null)
            {
                return;
            }

            var texture = GetDepthDebugTexture();
            var pixels = new Color[texture.width * texture.height];
            var maxDepth = Mathf.Max(0.5f, depthDebugMaxMeters);
            var width = texture.width;
            var height = texture.height;

            for (var i = 0; i < pixels.Length && i < _lastVertexDepths.Length; i++)
            {
                var sourceRow = i / width;
                var column = i % width;
                var flippedIndex = (height - 1 - sourceRow) * width + column;

                if (_lastVertexHitFlags != null && i < _lastVertexHitFlags.Length && !_lastVertexHitFlags[i])
                {
                    pixels[flippedIndex] = depthDebugNoHitColor;
                    continue;
                }

                var normalized = Mathf.Clamp01(_lastVertexDepths[i] / maxDepth);
                pixels[flippedIndex] = Color.Lerp(depthDebugNearColor, depthDebugFarColor, normalized);
            }

            texture.SetPixels(pixels);
            texture.Apply(false, false);
        }

        private ProjectionStyle GetActiveProjectionStyle()
        {
            if (questVisionStreamEvents != null &&
                questVisionStreamEvents.CurrentDisplayMode == QuestVisionStreamEvents.DisplayMode.CurvedFlatPanelReturnedFrames)
            {
                return ProjectionStyle.HeadLockedCurvedPanel;
            }

            if (questVisionStreamEvents != null &&
                questVisionStreamEvents.CurrentDisplayMode == QuestVisionStreamEvents.DisplayMode.CameraCorrectPlaneReturnedFrames)
            {
                return ProjectionStyle.CameraCorrectPlane;
            }

            if (questVisionStreamEvents != null &&
                questVisionStreamEvents.CurrentDisplayMode == QuestVisionStreamEvents.DisplayMode.WorldAwareReturnedFrames)
            {
                return ProjectionStyle.CameraCylinder;
            }

            if (questVisionStreamEvents != null &&
                questVisionStreamEvents.CurrentDisplayMode == QuestVisionStreamEvents.DisplayMode.DepthWarpedReturnedFrames)
            {
                return ProjectionStyle.FullViewShell;
            }

            if (questVisionStreamEvents != null &&
                questVisionStreamEvents.CurrentDisplayMode == QuestVisionStreamEvents.DisplayMode.DepthMapView)
            {
                return ProjectionStyle.FullViewShell;
            }

            return projectionStyle;
        }

        private bool IsCameraCurvedMode()
        {
            return questVisionStreamEvents != null &&
                   questVisionStreamEvents.CurrentDisplayMode == QuestVisionStreamEvents.DisplayMode.WorldAwareReturnedFrames;
        }

        private void RebuildHeadLockedCurvedPanel(int columns, int rows, int vertexColumns)
        {
            // UI-like presentation: this follows the head and is deliberately
            // not aligned to the physical passthrough camera or room geometry.
            // At 1.0 H/V overfill it is exactly the flat returned-frame panel
            // bent around a horizontal cylinder, with the same center distance
            // and extent. A finite vertical radius adds independent top/bottom
            // curvature, turning the surface into a doubly-curved panel.
            var headAnchor = FindHeadAnchor();
            if (headAnchor == null)
            {
                headAnchor = _mainCamera != null ? _mainCamera.transform : null;
            }

            if (headAnchor == null)
            {
                return;
            }

            var texture = questVisionStreamEvents != null
                ? questVisionStreamEvents.ReturnedFrameDisplayTexture
                : null;
            var textureWidth = texture != null ? Mathf.Max(2, texture.width) : 1280;
            var textureHeight = texture != null ? Mathf.Max(2, texture.height) : 720;
            var aspect = textureHeight > 0 ? textureWidth / (float)textureHeight : 1f;
            var widthMeters = questVisionStreamEvents != null
                ? Mathf.Max(0.2f, questVisionStreamEvents.ReturnedFrameWidthMeters)
                : 1.2f;
            var heightMeters = widthMeters / Mathf.Max(0.1f, aspect);
            var distanceMeters = questVisionStreamEvents != null
                ? Mathf.Max(0.1f, questVisionStreamEvents.ReturnedFrameDistanceMeters)
                : 1.05f;
            var verticalOffsetMeters = questVisionStreamEvents != null
                ? questVisionStreamEvents.ReturnedFrameVerticalOffsetMeters
                : 0f;
            var horizontalRadius = Mathf.Max(0.2f, flatCurvedCylinderRadiusMeters);
            var verticalRadius = Mathf.Max(0.2f, flatCurvedVerticalRadiusMeters);

            _surfaceObject.transform.position = headAnchor.position + headAnchor.up * verticalOffsetMeters;
            _surfaceObject.transform.rotation = headAnchor.rotation;
            _surfaceObject.transform.localScale = Vector3.one;
            LastProjectionMode = "head-locked-curved-panel";
            LastPoseMode = "head";

            for (var row = 0; row <= rows; row++)
            {
                for (var column = 0; column <= columns; column++)
                {
                    var vertexIndex = row * vertexColumns + column;
                    var u = column / (float)columns;
                    var v = row / (float)rows;
                    var x = (u - 0.5f) * widthMeters;
                    var y = (0.5f - v) * heightMeters;
                    var stretchedX = x * Mathf.Max(0.5f, flatCurvedHorizontalOverfill);
                    var stretchedY = y * Mathf.Max(0.5f, flatCurvedVerticalOverfill);
                    var horizontalAngle = stretchedX / horizontalRadius;
                    var verticalAngle = stretchedY / verticalRadius;
                    var curvedX = Mathf.Sin(horizontalAngle) * horizontalRadius;
                    var curvedY = Mathf.Sin(verticalAngle) * verticalRadius;
                    var curvedZ = distanceMeters
                        + (Mathf.Cos(horizontalAngle) - 1f) * horizontalRadius
                        + (Mathf.Cos(verticalAngle) - 1f) * verticalRadius;

                    _vertices[vertexIndex] = new Vector3(curvedX, curvedY, curvedZ);
                    _lastVertexHitFlags[vertexIndex] = false;
                    _lastVertexDepths[vertexIndex] = curvedZ;
                }
            }

            _surfaceMesh.vertices = _vertices;
            _surfaceMesh.uv = _uvs;
            _surfaceMesh.triangles = _triangles;
            _surfaceMesh.RecalculateNormals();
            _surfaceMesh.RecalculateBounds();
            UpdateDepthDebugTexture();
            UpdateDebugMarkers();
            UpdateWireframeDebug();
        }

        private void RebuildCameraCorrectPlane(
            PassthroughCameraEye eye,
            PassthroughCameraIntrinsics intrinsics,
            int width,
            int height,
            int columns,
            int rows,
            int vertexColumns)
        {
            // Each image sample becomes a calibrated ray from the physical
            // passthrough camera, then intersects one fixed plane: correct FOV
            // and pose, but still no per-pixel scene depth.
            ResetSurfaceTransformToWorldSpace();

            var planePose = PassthroughCameraUtils.GetCameraPoseInWorld(eye);
            var distance = Mathf.Max(0.1f, cameraCorrectPlaneDistanceMeters);
            LastProjectionMode = "camera-plane";
            LastPoseMode = "passthrough-camera";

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

                    var cameraDirection = ImagePointToCameraDirection(intrinsics, pixel);
                    var cameraPoint = IntersectCameraRayWithPlane(cameraDirection, distance);
                    _vertices[vertexIndex] = planePose.position + planePose.rotation * cameraPoint;
                    var worldDirection = (planePose.rotation * cameraPoint).normalized;
                    if (TryGetEnvironmentWorldPoint(new Ray(planePose.position, worldDirection), out var worldPoint))
                    {
                        _lastVertexHitFlags[vertexIndex] = true;
                        _lastVertexDepths[vertexIndex] = Vector3.Distance(planePose.position, worldPoint);
                    }
                    else
                    {
                        _lastVertexHitFlags[vertexIndex] = false;
                        _lastVertexDepths[vertexIndex] = distance;
                    }
                }
            }

            _surfaceMesh.vertices = _vertices;
            _surfaceMesh.uv = _uvs;
            _surfaceMesh.triangles = _triangles;
            _surfaceMesh.RecalculateNormals();
            _surfaceMesh.RecalculateBounds();
            UpdateDepthDebugTexture();
            UpdateDebugMarkers();
            UpdateWireframeDebug();
        }

        private void RebuildCameraCylinder(
            PassthroughCameraEye eye,
            PassthroughCameraIntrinsics intrinsics,
            int width,
            int height,
            int columns,
            int rows,
            int vertexColumns)
        {
            ResetSurfaceTransformToWorldSpace();

            var cylinderPose = PassthroughCameraUtils.GetCameraPoseInWorld(eye);
            var radius = Mathf.Max(0.2f, cameraCurvedCylinderRadiusMeters);
            var tangentDistance = Mathf.Max(0.1f, cameraCorrectPlaneDistanceMeters);
            LastProjectionMode = "camera-cylinder-viewer-wrap";
            LastPoseMode = "passthrough-camera";

            // This mode uses the passthrough camera's intrinsics and extrinsics
            // to map image rays onto a fixed cylinder. Environment raycasts are
            // recorded below for diagnostics only; they do not deform these
            // vertices. Use FullViewShell for the experimental depth-warp path.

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

                    var cameraDirection = ImagePointToCameraDirection(intrinsics, pixel);
                    var cameraPlanePoint = ImagePointToCameraPlanePoint(
                        intrinsics,
                        pixel,
                        tangentDistance);
                    var cameraPoint = BendCameraPlanePointOntoViewerWrappedCylinder(
                        cameraPlanePoint,
                        radius,
                        tangentDistance,
                        cameraCurvedHorizontalOverfill,
                        cameraCurvedVerticalOverfill);
                    _vertices[vertexIndex] = cylinderPose.position + cylinderPose.rotation * cameraPoint;
                    var worldDirection = (cylinderPose.rotation * cameraDirection).normalized;
                    if (TryGetEnvironmentWorldPoint(new Ray(cylinderPose.position, worldDirection), out var worldPoint))
                    {
                        _lastVertexHitFlags[vertexIndex] = true;
                        _lastVertexDepths[vertexIndex] = Vector3.Distance(cylinderPose.position, worldPoint);
                    }
                    else
                    {
                        _lastVertexHitFlags[vertexIndex] = false;
                        _lastVertexDepths[vertexIndex] = cameraPoint.magnitude;
                    }
                }
            }

            _surfaceMesh.vertices = _vertices;
            _surfaceMesh.uv = _uvs;
            _surfaceMesh.triangles = _triangles;
            _surfaceMesh.RecalculateNormals();
            _surfaceMesh.RecalculateBounds();
            UpdateDepthDebugTexture();
            UpdateDebugMarkers();
            UpdateWireframeDebug();
        }

        private void ResetSurfaceTransformToWorldSpace()
        {
            if (_surfaceObject == null)
            {
                return;
            }

            _surfaceObject.transform.position = Vector3.zero;
            _surfaceObject.transform.rotation = Quaternion.identity;
            _surfaceObject.transform.localScale = Vector3.one;
        }

        private void UpdateProjectionModeFromHits()
        {
            // Human-readable status only; this does not change the mesh.
            var activeProjectionStyle = GetActiveProjectionStyle();

            if (activeProjectionStyle == ProjectionStyle.CameraCorrectPlane)
            {
                LastProjectionMode = "camera-plane";
                return;
            }

            if (activeProjectionStyle == ProjectionStyle.HeadLockedCurvedPanel)
            {
                LastProjectionMode = "head-locked-curved-panel";
                return;
            }

            if (activeProjectionStyle == ProjectionStyle.CameraCylinder)
            {
                LastProjectionMode = "camera-cylinder-viewer-wrap";
                return;
            }

            if (activeProjectionStyle == ProjectionStyle.FullViewShell)
            {
                LastProjectionMode = _lastEnvironmentHitCount >= minEnvironmentHits ? "full-view-depth-shell" : "full-view-shell";
                return;
            }

            if (activeProjectionStyle == ProjectionStyle.EnvironmentOnly)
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

            // The Meta sample returns scene-mesh intersections, not a synced
            // per-pixel passthrough depth map. A miss is expected.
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
            // Bilinear interpolation blends four coarse raycast samples so the
            // mesh depth changes smoothly between measured locations.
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
            var activeProjectionStyle = GetActiveProjectionStyle();
            var warpActive = activeProjectionStyle == ProjectionStyle.FullViewShell
                ? !IsCameraCurvedMode() && enableDepthWarpOnFullViewShell && _lastEnvironmentHitCount > 0
                : useEnvironmentRaycast && _lastEnvironmentHitCount > 0;
            var meshSize = $"{Mathf.Max(2, gridColumns)}x{Mathf.Max(2, gridRows)}";
            var projectionDetails = activeProjectionStyle == ProjectionStyle.HeadLockedCurvedPanel
                ? $"Panel distance: {(questVisionStreamEvents?.ReturnedFrameDistanceMeters ?? 1.05f):0.00}m, width: {(questVisionStreamEvents?.ReturnedFrameWidthMeters ?? 1.20f):0.00}m, radius: {flatCurvedCylinderRadiusMeters:0.00}m, H overfill: {flatCurvedHorizontalOverfill:0.00}, V overfill: {flatCurvedVerticalOverfill:0.00}\n"
                : activeProjectionStyle == ProjectionStyle.CameraCorrectPlane
                ? $"Plane distance: {cameraCorrectPlaneDistanceMeters:0.00}m, exact intrinsics/extrinsics plane\n"
                : activeProjectionStyle == ProjectionStyle.CameraCylinder
                ? $"Cylinder radius: {cameraCurvedCylinderRadiusMeters:0.00}m, H overfill: {cameraCurvedHorizontalOverfill:0.00}, V overfill: {cameraCurvedVerticalOverfill:0.00}, opaque: {forceOpaqueCurvedReplacement}\n"
                : activeProjectionStyle == ProjectionStyle.FullViewShell
                ? $"Shell radius: {fullViewShellRadiusMeters:0.00}m, FOV scale: {fullViewFovScale:0.00}, depth warp: {enableDepthWarpOnFullViewShell}\n"
                : usePerVertexEnvironmentRaycast
                    ? "Depth source: per-vertex depth raycast\n"
                    : "Depth source: sampled depth raycast\n";
            var remoteTrackState = questVisionStreamEvents != null
                ? questVisionStreamEvents.RemoteVideoTrackState
                : "unknown";
            _statusText.text =
                (activeProjectionStyle == ProjectionStyle.HeadLockedCurvedPanel
                    ? "Flat-curved panel mode\n"
                    : activeProjectionStyle == ProjectionStyle.CameraCorrectPlane
                    ? "Camera-plane mode\n"
                    : questVisionStreamEvents != null &&
                      questVisionStreamEvents.CurrentDisplayMode == QuestVisionStreamEvents.DisplayMode.DepthMapView
                        ? "Depth map mode\n"
                    : activeProjectionStyle == ProjectionStyle.CameraCylinder
                        ? "Camera-curved mode\n"
                        : questVisionStreamEvents != null &&
                          questVisionStreamEvents.CurrentDisplayMode == QuestVisionStreamEvents.DisplayMode.DepthWarpedReturnedFrames
                            ? "Depth-warped return mode\n"
                        : "World-aware mode\n") +
                $"Projection: {LastProjectionMode}\n" +
                $"Pose source: {LastPoseMode}\n" +
                projectionDetails +
                $"Depth debug max: {depthDebugMaxMeters:0.00}m\n" +
                $"Remote track: {remoteTrackState}\n" +
                $"Mesh grid: {meshSize}\n" +
                $"Warp active: {warpActive}\n" +
                $"Vertex debug: {showVertexDebug}\n" +
                $"Wireframe debug: {showWireframeDebug}\n" +
                $"Debug offset: {debugVertexOffsetMeters:0.00}m\n" +
                $"Hide surface in debug: {hideSurfaceDuringVertexDebug}\n" +
                $"Native passthrough hidden: {hideNativePassthroughInReplacementMode && active}\n" +
                $"Scene access: {scenePermission}\n" +
                $"Depth hits: {_lastEnvironmentHitCount}\n" +
                $"Surface active: {active}";
        }

        private static Transform FindHeadAnchor()
        {
            var centerEye = GameObject.Find("CenterEyeAnchor");
            if (centerEye != null)
            {
                return centerEye.transform;
            }

            return Camera.main != null ? Camera.main.transform : null;
        }

        private void EnsureDebugMarkers()
        {
            if (_vertices == null)
            {
                return;
            }

            if (_debugRoot == null)
            {
                _debugRoot = new GameObject("WorldAwareReturnedFrameDebug");
                _debugRoot.transform.SetParent(null, false);
            }

            if (_debugVertices != null && _debugVertices.Length == _vertices.Length)
            {
                return;
            }

            if (_debugRoot != null)
            {
                Destroy(_debugRoot);
                _debugRoot = new GameObject("WorldAwareReturnedFrameDebug");
                _debugRoot.transform.SetParent(null, false);
            }

            _debugVertices = new Transform[_vertices.Length];
            EnsureDebugMaterials();
            for (var i = 0; i < _vertices.Length; i++)
            {
                var marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
                marker.name = $"DebugVertex_{i}";
                marker.transform.SetParent(_debugRoot.transform, false);
                marker.transform.localScale = Vector3.one * debugVertexSizeMeters;

                var collider = marker.GetComponent<Collider>();
                if (collider != null)
                {
                    Destroy(collider);
                }

                var renderer = marker.GetComponent<Renderer>();
                if (renderer != null)
                {
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                    renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                    renderer.sharedMaterial = _debugFallbackMaterial;
                }

                _debugVertices[i] = marker.transform;
            }
        }

        private void UpdateDebugMarkers()
        {
            if (_debugVertices == null || _vertices == null)
            {
                return;
            }

            for (var i = 0; i < _debugVertices.Length && i < _vertices.Length; i++)
            {
                var marker = _debugVertices[i];
                if (marker == null)
                {
                    continue;
                }

                marker.position = OffsetDebugPoint(_vertices[i]);
                marker.localScale = Vector3.one * debugVertexSizeMeters;

                var renderer = marker.GetComponent<Renderer>();
                if (renderer != null)
                {
                    renderer.sharedMaterial = _lastVertexHitFlags != null && i < _lastVertexHitFlags.Length && _lastVertexHitFlags[i]
                        ? _debugHitMaterial
                        : _debugFallbackMaterial;
                }
            }
        }

        private void EnsureDebugMaterials()
        {
            if (_debugHitMaterial != null && _debugFallbackMaterial != null && _debugWireMaterial != null)
            {
                return;
            }

            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
            {
                shader = Shader.Find("Sprites/Default");
            }
            if (shader == null)
            {
                shader = Shader.Find("Unlit/Color");
            }
            if (shader == null)
            {
                shader = Shader.Find("Standard");
            }

            if (shader == null)
            {
                return;
            }

            _debugHitMaterial = new Material(shader)
            {
                color = debugHitColor
            };
            _debugFallbackMaterial = new Material(shader)
            {
                color = debugFallbackColor
            };
            _debugWireMaterial = new Material(shader)
            {
                color = debugWireColor
            };

            _debugHitMaterial.renderQueue = 4000;
            _debugFallbackMaterial.renderQueue = 4000;
            _debugWireMaterial.renderQueue = 4000;
        }

        private void EnsureWireframeDebug()
        {
            if (_vertices == null)
            {
                return;
            }

            var columns = Mathf.Max(2, gridColumns);
            var rows = Mathf.Max(2, gridRows);
            var vertexColumns = columns + 1;
            var vertexRows = rows + 1;

            EnsureDebugMaterials();

            if (_wireframeRoot == null)
            {
                _wireframeRoot = new GameObject("WorldAwareReturnedFrameWireframe");
                _wireframeRoot.transform.SetParent(null, false);
            }

            if (_wireframeRows != null &&
                _wireframeColumns != null &&
                _wireframeRows.Length == vertexRows &&
                _wireframeColumns.Length == vertexColumns)
            {
                return;
            }

            if (_wireframeRoot != null)
            {
                Destroy(_wireframeRoot);
                _wireframeRoot = new GameObject("WorldAwareReturnedFrameWireframe");
                _wireframeRoot.transform.SetParent(null, false);
            }

            _wireframeRows = new LineRenderer[vertexRows];
            _wireframeColumns = new LineRenderer[vertexColumns];

            for (var row = 0; row < vertexRows; row++)
            {
                _wireframeRows[row] = CreateWireLine($"WireRow_{row}", vertexColumns);
            }

            for (var column = 0; column < vertexColumns; column++)
            {
                _wireframeColumns[column] = CreateWireLine($"WireColumn_{column}", vertexRows);
            }
        }

        private LineRenderer CreateWireLine(string name, int pointCount)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(_wireframeRoot.transform, false);
            var lr = obj.AddComponent<LineRenderer>();
            lr.sharedMaterial = _debugWireMaterial;
            lr.useWorldSpace = true;
            lr.loop = false;
            lr.positionCount = pointCount;
            lr.startWidth = debugWireWidthMeters;
            lr.endWidth = debugWireWidthMeters;
            lr.numCapVertices = 0;
            lr.numCornerVertices = 0;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            lr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return lr;
        }

        private void UpdateWireframeDebug()
        {
            if (_wireframeRows == null || _wireframeColumns == null || _vertices == null)
            {
                return;
            }

            var columns = Mathf.Max(2, gridColumns);
            var rows = Mathf.Max(2, gridRows);
            var vertexColumns = columns + 1;

            for (var row = 0; row <= rows; row++)
            {
                var line = _wireframeRows[row];
                if (line == null)
                {
                    continue;
                }

                line.startWidth = debugWireWidthMeters;
                line.endWidth = debugWireWidthMeters;

                for (var column = 0; column <= columns; column++)
                {
                    var vertexIndex = row * vertexColumns + column;
                    line.SetPosition(column, OffsetDebugPoint(_vertices[vertexIndex]));
                }
            }

            for (var column = 0; column <= columns; column++)
            {
                var line = _wireframeColumns[column];
                if (line == null)
                {
                    continue;
                }

                line.startWidth = debugWireWidthMeters;
                line.endWidth = debugWireWidthMeters;

                for (var row = 0; row <= rows; row++)
                {
                    var vertexIndex = row * vertexColumns + column;
                    line.SetPosition(row, OffsetDebugPoint(_vertices[vertexIndex]));
                }
            }
        }

        private Vector3 OffsetDebugPoint(Vector3 point)
        {
            if (_mainCamera != null)
            {
                var towardCamera = (_mainCamera.transform.position - point).normalized;
                point += towardCamera * debugVertexOffsetMeters;
            }

            return point;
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

            if (_debugRoot != null)
            {
                Destroy(_debugRoot);
            }

            if (_debugHitMaterial != null)
            {
                Destroy(_debugHitMaterial);
            }

            if (_debugFallbackMaterial != null)
            {
                Destroy(_debugFallbackMaterial);
            }

            if (_debugWireMaterial != null)
            {
                Destroy(_debugWireMaterial);
            }

            if (_wireframeRoot != null)
            {
                Destroy(_wireframeRoot);
            }

            if (_statusCanvas != null)
            {
                Destroy(_statusCanvas.gameObject);
            }

            UpdatePassthroughVisibility(false);
        }
    }
}
